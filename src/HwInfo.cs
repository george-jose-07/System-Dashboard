// HwInfo.cs - the About tab's spec sheet. Read once through WMI on a background thread, saved to
// MonitorData\device-info.json in the same layout as the PowerShell version (both versions share it), and read
// again only when Rescan is pressed. Serial numbers are deliberately not read.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Management;
using System.Text;
using System.Threading;
using Microsoft.Win32;

public static class HwInfo
{
    public static volatile string State = "idle";      // idle, running, done, error
    public static volatile string Error = "";
    public static Dictionary<string, object> Data;     // { ReadAt, Pc, Os, Board, Bios, Cpu, Gpus[], Ram{Modules[]}, Disks[] }
    private static string FilePath { get { return Path.Combine(Paths.DataDir, "device-info.json"); } }

    // the saved details, or one scan when there are none; force = the Rescan button
    public static void Start(bool force)
    {
        if (State == "running") return;
        if (!force)
        {
            if (State == "done") return;
            if (Load()) return;
        }
        State = "running"; Error = "";
        Thread t = new Thread(Scan); t.IsBackground = true; t.Name = "Hardware"; t.Start();
    }

    private static bool Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return false;
            Dictionary<string, object> j = Json.Parse(File.ReadAllText(FilePath, Encoding.UTF8)) as Dictionary<string, object>;
            Dictionary<string, object> d = j != null && j.ContainsKey("Data") ? j["Data"] as Dictionary<string, object> : null;
            if (d == null) return false;
            Data = d; State = "done";
            return true;
        }
        catch (Exception ex) { Log.Write("device-info.json could not be read: " + ex.Message, "WARN"); return false; }
    }

    private static List<ManagementBaseObject> Query(string scope, string wql)
    {
        List<ManagementBaseObject> l = new List<ManagementBaseObject>();
        using (ManagementObjectSearcher s = new ManagementObjectSearcher(scope, wql))
            foreach (ManagementBaseObject o in s.Get()) l.Add(o);
        return l;
    }

    private static object V(ManagementBaseObject o, string k) { try { return o[k]; } catch (Exception) { return null; } }
    private static string S(ManagementBaseObject o, string k) { object v = V(o, k); return v == null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture).Trim(); }
    private static double N(ManagementBaseObject o, string k) { object v = V(o, k); double d; return v != null && double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : 0; }
    private static string Date(string wmi) { return wmi.Length >= 8 ? wmi.Substring(0, 4) + "-" + wmi.Substring(4, 2) + "-" + wmi.Substring(6, 2) : ""; }

    private delegate void Part();
    // one failing part leaves the rest
    private static void Try(string name, Part p, List<string> errors)
    {
        try { p(); } catch (Exception ex) { errors.Add(name + ": " + ex.Message); }
    }

    private static void Scan()
    {
        Dictionary<string, object> d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        List<string> errors = new List<string>();
        const string cim = @"root\cimv2";
        Try("computer", delegate
        {
            foreach (ManagementBaseObject o in Query(cim, "SELECT Manufacturer, Model, Name, Domain FROM Win32_ComputerSystem"))
                d["Pc"] = Obj("Maker", S(o, "Manufacturer"), "Model", S(o, "Model"), "Name", S(o, "Name"), "Domain", S(o, "Domain"));
        }, errors);
        Try("windows", delegate
        {
            foreach (ManagementBaseObject o in Query(cim, "SELECT Caption, Version, BuildNumber, OSArchitecture, InstallDate FROM Win32_OperatingSystem"))
                d["Os"] = Obj("Caption", S(o, "Caption"), "Version", S(o, "Version"), "Build", S(o, "BuildNumber"), "Arch", S(o, "OSArchitecture"), "Installed", Date(S(o, "InstallDate")));
        }, errors);
        Try("board", delegate
        {
            foreach (ManagementBaseObject o in Query(cim, "SELECT Manufacturer, Product FROM Win32_BaseBoard")) d["Board"] = Obj("Maker", S(o, "Manufacturer"), "Product", S(o, "Product"));
            foreach (ManagementBaseObject o in Query(cim, "SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS")) d["Bios"] = Obj("Maker", S(o, "Manufacturer"), "Version", S(o, "SMBIOSBIOSVersion"), "Date", Date(S(o, "ReleaseDate")));
        }, errors);
        Try("processor", delegate
        {
            List<ManagementBaseObject> cpus = Query(cim, "SELECT * FROM Win32_Processor");
            if (cpus.Count == 0) return;
            ManagementBaseObject o = cpus[0];
            double cores = 0, threads = 0;
            foreach (ManagementBaseObject c in cpus) { cores += N(c, "NumberOfCores"); threads += N(c, "NumberOfLogicalProcessors"); }
            object virt = V(o, "VirtualizationFirmwareEnabled");
            d["Cpu"] = Obj("Name", S(o, "Name"), "Maker", S(o, "Manufacturer"), "Cores", cores, "Threads", threads, "Sockets", (double)cpus.Count,
                "BaseMHz", N(o, "MaxClockSpeed"), "L2KB", N(o, "L2CacheSize"), "L3KB", N(o, "L3CacheSize"), "Socket", S(o, "SocketDesignation"),
                "Arch", Environment.Is64BitOperatingSystem ? "x64" : "x86", "Virtualization", virt is bool ? (object)(bool)virt : null);
        }, errors);
        Try("graphics", delegate
        {
            List<object> gpus = new List<object>();
            Dictionary<string, double> vram = RegistryVram();
            foreach (ManagementBaseObject o in Query(cim, "SELECT Name, AdapterRAM, DriverVersion, DriverDate, CurrentHorizontalResolution, CurrentVerticalResolution, CurrentRefreshRate, VideoProcessor FROM Win32_VideoController"))
            {
                string name = S(o, "Name");
                double bytes; bool approx = false;
                if (!vram.TryGetValue(name, out bytes)) { bytes = N(o, "AdapterRAM"); approx = bytes >= 4294967295.0 * 0.99 || bytes <= 0; }   // Windows' own value stops at 4 GB
                string res = N(o, "CurrentHorizontalResolution") > 0 ? N(o, "CurrentHorizontalResolution") + " x " + N(o, "CurrentVerticalResolution") + " at " + N(o, "CurrentRefreshRate") + " Hz" : "";
                gpus.Add(Obj("Name", name, "VramBytes", bytes, "VramApprox", approx, "Driver", S(o, "DriverVersion"), "DriverDate", Date(S(o, "DriverDate")),
                    "Resolution", res, "Processor", S(o, "VideoProcessor"), "MaxClockMHz", 0.0, "PcieGen", "", "PowerW", 0.0));
            }
            d["Gpus"] = gpus;
        }, errors);
        Try("memory", delegate
        {
            List<object> mods = new List<object>();
            double total = 0, speed = 0; int type = 0; string form = "";
            foreach (ManagementBaseObject o in Query(cim, "SELECT * FROM Win32_PhysicalMemory"))
            {
                double cap = N(o, "Capacity"); total += cap;
                double sp = N(o, "ConfiguredClockSpeed"); if (sp <= 0) sp = N(o, "Speed"); speed = Math.Max(speed, sp);
                type = Math.Max(type, (int)N(o, "SMBIOSMemoryType"));
                int ff = (int)N(o, "FormFactor"); form = ff == 8 ? "DIMM" : (ff == 12 ? "SO-DIMM" : form);
                mods.Add(Obj("Slot", S(o, "DeviceLocator"), "Bytes", cap, "SpeedMHz", sp, "Maker", S(o, "Manufacturer"), "Part", S(o, "PartNumber")));
            }
            double slots = 0, max = 0;
            foreach (ManagementBaseObject o in Query(cim, "SELECT MemoryDevices, MaxCapacityEx FROM Win32_PhysicalMemoryArray")) { slots += N(o, "MemoryDevices"); max += N(o, "MaxCapacityEx") * 1024; }
            Native.MEMORYSTATUSEX m = new Native.MEMORYSTATUSEX(); m.dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.MEMORYSTATUSEX));
            Native.GlobalMemoryStatusEx(ref m);
            string t = type == 34 ? "DDR5" : type == 35 ? "LPDDR5" : type == 26 ? "DDR4" : type == 30 ? "LPDDR4" : type == 24 ? "DDR3" : "";
            d["Ram"] = Obj("InstalledBytes", total, "UsableBytes", (double)m.ullTotalPhys, "Type", t, "SpeedMHz", speed, "FormFactor", form,
                "Slots", slots, "Used", (double)mods.Count, "MaxBytes", max, "Modules", mods);
        }, errors);
        Try("storage", delegate
        {
            List<object> disks = new List<object>();
            try
            {
                foreach (ManagementBaseObject o in Query(@"root\Microsoft\Windows\Storage", "SELECT FriendlyName, Size, MediaType, BusType, HealthStatus, FirmwareVersion FROM MSFT_PhysicalDisk"))
                {
                    int media = (int)N(o, "MediaType"), bus = (int)N(o, "BusType"), health = (int)N(o, "HealthStatus");
                    string kind = bus == 17 ? "NVMe SSD" : media == 4 ? (bus == 11 ? "SATA SSD" : "SSD") : media == 3 ? "Hard disk" : (bus == 7 ? "USB drive" : "Disk");
                    disks.Add(Obj("Name", S(o, "FriendlyName"), "Bytes", N(o, "Size"), "Kind", kind, "Health", health == 0 ? "Healthy" : health == 1 ? "Warning" : health == 2 ? "Unhealthy" : "", "Firmware", S(o, "FirmwareVersion")));
                }
            }
            catch (Exception)
            {
                foreach (ManagementBaseObject o in Query(cim, "SELECT Model, Size, MediaType, FirmwareRevision FROM Win32_DiskDrive"))
                    disks.Add(Obj("Name", S(o, "Model"), "Bytes", N(o, "Size"), "Kind", S(o, "MediaType"), "Health", "", "Firmware", S(o, "FirmwareRevision")));
            }
            d["Disks"] = disks;
        }, errors);
        d["ReadAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        Error = string.Join("; ", errors.ToArray());
        if (d.ContainsKey("Cpu") || d.ContainsKey("Ram") || d.ContainsKey("Os"))
        {
            Data = d; State = "done";
            try
            {
                Dictionary<string, object> file = new Dictionary<string, object>(); file["Version"] = 1.0; file["Data"] = d;
                File.WriteAllText(FilePath, Json.Write(file), new UTF8Encoding(false));
            }
            catch (Exception ex) { Log.Write("device-info.json could not be saved: " + ex.Message, "WARN"); }
        }
        else State = "error";
        Log.Write("Hardware scan finished: " + State + (Error != "" ? " (" + Error + ")" : ""));
    }

    // the real video memory from the display driver's registry key (WMI stops at 4 GB)
    private static Dictionary<string, double> RegistryVram()
    {
        Dictionary<string, double> r = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using (RegistryKey cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
            {
                if (cls == null) return r;
                foreach (string sub in cls.GetSubKeyNames())
                {
                    try
                    {
                        using (RegistryKey k = cls.OpenSubKey(sub))
                        {
                            if (k == null) continue;
                            object q = k.GetValue("HardwareInformation.qwMemorySize"), desc = k.GetValue("DriverDesc");
                            if (q is long && desc != null) r[desc.ToString()] = (long)q;
                        }
                    }
                    catch (Exception) { }
                }
            }
        }
        catch (Exception) { }
        return r;
    }

    private static Dictionary<string, object> Obj(params object[] kv)
    {
        Dictionary<string, object> d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i + 1 < kv.Length; i += 2)
        {
            object v = kv[i + 1];
            if (v is int) v = (double)(int)v;
            d[(string)kv[i]] = v;
        }
        return d;
    }

    // ---------- small readers for the painter (the data may come from either version)
    public static Dictionary<string, object> O(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) ? v as Dictionary<string, object> : null; }
    public static List<object> L(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v is List<object> ? (List<object>)v : new List<object>(); }
    public static string Str(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : ""; }
    public static double Num(Dictionary<string, object> d, string k) { object v; double r; return d != null && d.TryGetValue(k, out v) && v != null && double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out r) ? r : 0; }
}
