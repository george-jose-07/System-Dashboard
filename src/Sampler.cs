// Sampler.cs - measures the PC on a background thread and publishes a finished Snapshot for the window to draw.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Threading;

public sealed class DriveRow { public string Name; public double Free; public double Total; }
public sealed class ProcRow { public string Name; public double Value; }

public sealed class Snapshot
{
    public int Seq;
    public double Cpu, Gpu = -1, GpuVram = -1, MemPct, MemUsed, MemTotal, DiskPct, DiskRead, DiskWrite, Down, Up;
    public GpuSensors GpuHw;
    public string NetName = "", TopCpuName = "";
    public long LinkBps;
    public bool HasBattery, Charging; public double BatteryPct = -1;
    public double[] Cores = new double[0];
    public TimeSpan Uptime;
    public List<DriveRow> Drives = new List<DriveRow>();
    public List<ProcRow> TopCpu = new List<ProcRow>(), TopRam = new List<ProcRow>();
    public double[] HistCpu = new double[0], HistGpu = new double[0], HistMem = new double[0], HistDown = new double[0], HistUp = new double[0];
}

public sealed class Sampler
{
    public const int HistLen = 120;
    private volatile Snapshot current = new Snapshot();
    private Thread thread;
    private volatile bool stop;

    public Snapshot Current { get { return current; } }
    public volatile bool Idle;     // nobody at the PC: measure every 5 seconds

    public void Start()
    {
        thread = new Thread(Run);
        thread.IsBackground = true;
        thread.Name = "Sampler";
        thread.Priority = ThreadPriority.BelowNormal;
        thread.Start();
    }

    public void Stop() { stop = true; }

    private PerformanceCounter cpuCounter, diskIdle, diskRead, diskWrite;
    private GpuReader gpu;
    private PerformanceCounter[] coreCounters = new PerformanceCounter[0];
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern ulong GetTickCount64();
    private readonly Queue<double> hCpu = new Queue<double>(), hGpu = new Queue<double>(), hMem = new Queue<double>(), hDown = new Queue<double>(), hUp = new Queue<double>();
    private Dictionary<int, TimeSpan> lastCpu = new Dictionary<int, TimeSpan>();
    private DateTime lastProcAt = DateTime.MinValue, lastDriveAt = DateTime.MinValue, lastNvmlAt = DateTime.MinValue;
    private Dictionary<string, long[]> lastIf; private DateTime lastNetAt;   // bytes received / sent per adapter at the last sample
    private List<ProcRow> topCpu = new List<ProcRow>(), topRam = new List<ProcRow>();
    private List<DriveRow> drives = new List<DriveRow>();
    private string topCpuName = "";
    private GpuSensors gpuHw;
    private readonly CsvAppender histCsv = new CsvAppender("Timestamp,CpuPercent,GpuPercent,MemPercent,MemUsedGB,NetDownKBps,NetUpKBps,DiskActivityPercent,DiskReadKBps,DiskWriteKBps");
    private DateTime lastHist = DateTime.MinValue;
    private static string F1(double v) { return v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture); }

    private static PerformanceCounter Counter(string cat, string name, string inst)
    {
        try { PerformanceCounter c = new PerformanceCounter(cat, name, inst, true); c.NextValue(); return c; }
        catch (Exception ex) { Log.Once("Counter " + cat + "\\" + name, ex); return null; }
    }

    private static double Read(PerformanceCounter c) { if (c == null) return 0; try { return c.NextValue(); } catch (Exception) { return 0; } }

    private void Run()
    {
        // the same counter Task Manager uses, with the classic one as a fallback
        cpuCounter = Counter("Processor Information", "% Processor Utility", "_Total") ?? Counter("Processor", "% Processor Time", "_Total");
        diskIdle = Counter("PhysicalDisk", "% Idle Time", "_Total");
        diskRead = Counter("PhysicalDisk", "Disk Read Bytes/sec", "_Total");
        diskWrite = Counter("PhysicalDisk", "Disk Write Bytes/sec", "_Total");
        try { gpu = new GpuReader(); } catch (Exception ex) { Log.Once("GPU reader", ex); }
        // one counter per logical processor ("0,0", "0,1", ...), in order
        try
        {
            string cat = "Processor Information", ctr = "% Processor Utility";
            List<string> names = new List<string>();
            foreach (string n in new PerformanceCounterCategory(cat).GetInstanceNames()) if (!n.Contains("_Total") && n.Contains(",")) names.Add(n);
            names.Sort(delegate(string a, string b)
            {
                string[] x = a.Split(','), y = b.Split(',');
                int c = int.Parse(x[0]).CompareTo(int.Parse(y[0])); return c != 0 ? c : int.Parse(x[1]).CompareTo(int.Parse(y[1]));
            });
            List<PerformanceCounter> l = new List<PerformanceCounter>();
            foreach (string n in names) { PerformanceCounter c = Counter(cat, ctr, n); if (c != null) l.Add(c); }
            coreCounters = l.ToArray();
        }
        catch (Exception ex) { Log.Once("Core counters", ex); }
        int seq = 0;
        while (!stop)
        {
            DateTime t0 = DateTime.Now;
            try { Publish(++seq); } catch (Exception ex) { Log.Once("Sampler", ex); }
            int ms = Idle ? 5000 : Math.Max(500, (int)AppSettings.Num("RefreshMs"));
            int wait = ms - (int)(DateTime.Now - t0).TotalMilliseconds;
            if (wait > 0) Thread.Sleep(wait);
        }
    }

    private static double[] Push(Queue<double> q, double v)
    {
        q.Enqueue(v);
        while (q.Count > HistLen) q.Dequeue();
        return q.ToArray();
    }

    private void Publish(int seq)
    {
        Snapshot s = new Snapshot();
        s.Seq = seq;
        s.Cpu = Math.Min(100.0, Math.Max(0.0, Read(cpuCounter)));

        Native.MEMORYSTATUSEX m = new Native.MEMORYSTATUSEX();
        m.dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.MEMORYSTATUSEX));
        if (Native.GlobalMemoryStatusEx(ref m))
        {
            s.MemTotal = m.ullTotalPhys; s.MemUsed = m.ullTotalPhys - m.ullAvailPhys;
            s.MemPct = s.MemTotal > 0 ? 100.0 * s.MemUsed / s.MemTotal : 0;
        }

        if (diskIdle != null) s.DiskPct = Math.Max(0.0, Math.Min(100.0, 100.0 - Read(diskIdle)));
        s.DiskRead = Read(diskRead); s.DiskWrite = Read(diskWrite);

        if (gpu != null)
        {
            try { gpu.Sample(); s.Gpu = gpu.Usage; s.GpuVram = gpu.VramUsedBytes; } catch (Exception ex) { Log.Once("GPU usage", ex); }
        }
        if ((DateTime.Now - lastNvmlAt).TotalSeconds >= 2)
        {
            lastNvmlAt = DateTime.Now;
            gpuHw = AppSettings.Bool("GpuDetails") ? NvmlReader.Read() : null;
        }
        s.GpuHw = gpuHw;

        SampleNetwork(s);
        double[] cores = new double[coreCounters.Length];
        for (int i = 0; i < cores.Length; i++) cores[i] = Math.Min(100.0, Math.Max(0.0, Read(coreCounters[i])));
        s.Cores = cores;
        try { s.Uptime = TimeSpan.FromMilliseconds(GetTickCount64()); } catch (Exception) { s.Uptime = TimeSpan.FromMilliseconds(Environment.TickCount & int.MaxValue); }

        if ((DateTime.Now - lastProcAt).TotalSeconds >= 4) SampleProcesses();
        if ((DateTime.Now - lastDriveAt).TotalSeconds >= 10) SampleDrives();
        s.TopCpu = topCpu; s.TopRam = topRam; s.Drives = drives; s.TopCpuName = topCpuName;

        try
        {
            System.Windows.Forms.PowerStatus ps = System.Windows.Forms.SystemInformation.PowerStatus;
            s.HasBattery = (ps.BatteryChargeStatus & System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) == 0 && ps.BatteryChargeStatus != System.Windows.Forms.BatteryChargeStatus.Unknown;
            if (s.HasBattery) { s.BatteryPct = Math.Round(ps.BatteryLifePercent * 100); s.Charging = ps.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online; }
        }
        catch (Exception ex) { Log.Once("Battery", ex); }

        // MonitorData\history-YYYY-MM.csv: the same columns and cadence as the PowerShell version
        if (AppSettings.Bool("HistoryEnabled") && (DateTime.Now - lastHist).TotalSeconds >= Math.Max(1, AppSettings.Num("HistoryIntervalSec")))
        {
            lastHist = DateTime.Now;
            string row = lastHist.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) + "," + F1(s.Cpu) + "," + (s.Gpu >= 0 ? F1(s.Gpu) : "") + "," +
                F1(s.MemPct) + "," + F1(s.MemUsed / 1073741824.0) + "," + F1(s.Down / 1024.0) + "," + F1(s.Up / 1024.0) + "," + F1(s.DiskPct) + "," + F1(s.DiskRead / 1024.0) + "," + F1(s.DiskWrite / 1024.0);
            histCsv.Write(Path.Combine(Paths.DataDir, "history-" + lastHist.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture) + ".csv"), row);
        }

        s.HistCpu = Push(hCpu, s.Cpu);
        s.HistGpu = Push(hGpu, Math.Max(0.0, s.Gpu));
        s.HistMem = Push(hMem, s.MemPct);
        s.HistDown = Push(hDown, s.Down);
        s.HistUp = Push(hUp, s.Up);
        current = s;
    }

    // the busiest connected adapter (Ethernet or Wi-Fi) and the speed over all of them
    private void SampleNetwork(Snapshot s)
    {
        // counted per adapter: an adapter that just came up (Wi-Fi reconnect, VPN, virtual switch) brings its whole
        // lifetime byte count with it, which must not show up as a speed spike or as gigabytes of data usage
        long rx = 0, tx = 0; long bestTraffic = -1;
        Dictionary<string, long[]> nowIf = new Dictionary<string, long[]>();
        try
        {
            foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                IPInterfaceStatistics st = ni.GetIPStatistics();
                long r = st.BytesReceived, t = st.BytesSent;
                nowIf[ni.Id] = new[] { r, t };
                long[] prev;
                if (lastIf != null && lastIf.TryGetValue(ni.Id, out prev)) { rx += Math.Max(0, r - prev[0]); tx += Math.Max(0, t - prev[1]); }
                long traffic = r + t;
                if (traffic > bestTraffic)
                {
                    bestTraffic = traffic;
                    s.NetName = ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Wi-Fi" : (ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? "Ethernet" : ni.Name);
                    s.LinkBps = ni.Speed;
                }
            }
        }
        catch (Exception ex) { Log.Once("Network", ex); }
        DateTime now = DateTime.Now;
        if (lastIf != null)
        {
            double sec = Math.Max(0.2, (now - lastNetAt).TotalSeconds);
            s.Down = rx / sec;
            s.Up = tx / sec;
            Usage.Add(rx, tx);   // data usage per day (usage.json)
        }
        lastIf = nowIf; lastNetAt = now;
    }

    // top processes by CPU (since the last check) and by memory; processes with the same name are added up
    private void SampleProcesses()
    {
        double sec = lastProcAt == DateTime.MinValue ? 0 : (DateTime.Now - lastProcAt).TotalSeconds;
        lastProcAt = DateTime.Now;
        Dictionary<int, TimeSpan> now = new Dictionary<int, TimeSpan>();
        Dictionary<string, double> cpuBy = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, double> ramBy = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        int cores = Environment.ProcessorCount;
        foreach (Process p in Process.GetProcesses())
        {
            try
            {
                string name = p.ProcessName;
                if (p.Id == 0 || name == "Idle") continue;
                double ws = p.WorkingSet64;
                double v; ramBy.TryGetValue(name, out v); ramBy[name] = v + ws;
                TimeSpan t = p.TotalProcessorTime;
                now[p.Id] = t;
                TimeSpan prev;
                if (sec > 0 && lastCpu.TryGetValue(p.Id, out prev))
                {
                    double pct = 100.0 * (t - prev).TotalSeconds / (sec * cores);
                    double c; cpuBy.TryGetValue(name, out c); cpuBy[name] = c + Math.Max(0, pct);
                }
            }
            catch (Exception) { }   // processes of other users or that just ended
            finally { p.Dispose(); }
        }
        lastCpu = now;
        topCpu = Top(cpuBy, 6); topRam = Top(ramBy, 6);
        topCpuName = topCpu.Count > 0 && topCpu[0].Value >= 5 ? topCpu[0].Name : "";
    }

    private static List<ProcRow> Top(Dictionary<string, double> d, int n)
    {
        List<ProcRow> l = new List<ProcRow>();
        foreach (KeyValuePair<string, double> kv in d) { ProcRow r = new ProcRow(); r.Name = kv.Key; r.Value = kv.Value; l.Add(r); }
        l.Sort(delegate(ProcRow a, ProcRow b) { return b.Value.CompareTo(a.Value); });
        if (l.Count > n) l.RemoveRange(n, l.Count - n);
        return l;
    }

    private void SampleDrives()
    {
        lastDriveAt = DateTime.Now;
        List<DriveRow> l = new List<DriveRow>();
        try
        {
            foreach (DriveInfo di in DriveInfo.GetDrives())
            {
                try
                {
                    if (di.DriveType != DriveType.Fixed || !di.IsReady) continue;
                    DriveRow r = new DriveRow(); r.Name = di.Name.TrimEnd('\\'); r.Free = di.AvailableFreeSpace; r.Total = di.TotalSize; l.Add(r);
                }
                catch (Exception) { }
            }
        }
        catch (Exception ex) { Log.Once("Drives", ex); }
        drives = l;
    }
}
