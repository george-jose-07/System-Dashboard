// NetExtras.cs - data usage, devices on the network, nearby Wi-Fi, DNS check and the speed test history.
// Files shared with the PowerShell version: usage.json, devices.json, speedtests.csv.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

// ------------------------------------------------------------- data usage: bytes per day, the billing period
public static class Usage
{
    private static readonly object gate = new object();
    private static Dictionary<string, double[]> days;
    private static DateTime savedAt = DateTime.Now;
    private static string FilePath { get { return Path.Combine(Paths.DataDir, "usage.json"); } }

    private static void Ensure()
    {
        if (days != null) return;
        days = new Dictionary<string, double[]>();
        try
        {
            if (!File.Exists(FilePath)) return;
            Dictionary<string, object> d = Json.Parse(File.ReadAllText(FilePath)) as Dictionary<string, object>;
            if (d == null) return;
            foreach (KeyValuePair<string, object> kv in d)
            {
                List<object> a = kv.Value as List<object>;
                if (a != null && a.Count >= 2) days[kv.Key] = new[] { Convert.ToDouble(a[0], CultureInfo.InvariantCulture), Convert.ToDouble(a[1], CultureInfo.InvariantCulture) };
            }
        }
        catch (Exception ex) { Log.Once("usage.json", ex); }
    }

    // called by the sampler with the bytes moved since the last sample
    public static void Add(double down, double up)
    {
        lock (gate)
        {
            Ensure();
            string k = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            double[] v; if (!days.TryGetValue(k, out v)) { v = new double[2]; days[k] = v; }
            v[0] += down; v[1] += up;
            if ((DateTime.Now - savedAt).TotalSeconds >= 60) Save();
        }
    }

    public static void Save()
    {
        lock (gate)
        {
            if (days == null) return;
            savedAt = DateTime.Now;
            try
            {
                Dictionary<string, object> d = new Dictionary<string, object>();
                string oldest = DateTime.Today.AddDays(-62).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                foreach (KeyValuePair<string, double[]> kv in days) if (string.CompareOrdinal(kv.Key, oldest) >= 0) d[kv.Key] = new List<object> { kv.Value[0], kv.Value[1] };
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, Json.Write(d));
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(tmp, FilePath);
            }
            catch (Exception ex) { Log.Once("usage.json save", ex); }
        }
    }

    // the first day of the current billing period (DataResetDay)
    public static DateTime PeriodStart()
    {
        int rd = Math.Max(1, Math.Min(28, (int)AppSettings.Num("DataResetDay")));
        DateTime t = DateTime.Today;
        DateTime s = new DateTime(t.Year, t.Month, rd);
        return s > t ? s.AddMonths(-1) : s;
    }

    public static void Totals(out double periodDown, out double periodUp, out double todayDown, out double todayUp)
    {
        periodDown = periodUp = todayDown = todayUp = 0;
        lock (gate)
        {
            Ensure();
            string from = PeriodStart().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), today = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            foreach (KeyValuePair<string, double[]> kv in days)
            {
                if (string.CompareOrdinal(kv.Key, from) >= 0) { periodDown += kv.Value[0]; periodUp += kv.Value[1]; }
                if (kv.Key == today) { todayDown = kv.Value[0]; todayUp = kv.Value[1]; }
            }
        }
    }
}

// ------------------------------------------------------------- devices on the network
public sealed class Device { public string Mac = "", Ip = "", Name = "", Hostname = "", Vendor = "", Guess = ""; public DateTime FirstSeen, LastSeen; }

public static class Devices
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MIB_IPNETROW { public uint Index; public uint PhysLen; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] public byte[] Phys; public uint Addr; public uint Type; }
    [DllImport("iphlpapi.dll")] private static extern int GetIpNetTable(IntPtr table, ref int size, bool sort);

    private static readonly object gate = new object();
    private static List<Device> list;
    private static Dictionary<string, string> oui;
    public static volatile bool Busy;
    public static DateTime ScannedAt = DateTime.MinValue;
    private static string FilePath { get { return Path.Combine(Paths.DataDir, "devices.json"); } }
    private static readonly CsvAppender events = new CsvAppender("Timestamp,Event,Mac,Ip,Name,Hostname,Vendor");
    public static event Action<Device> NewDevice;     // raised on the scan thread

    public static List<Device> All()
    {
        lock (gate) { Ensure(); return new List<Device>(list); }
    }

    private static void Ensure()
    {
        if (list != null) return;
        list = new List<Device>();
        try
        {
            if (!File.Exists(FilePath)) return;
            List<object> a = Json.Parse(File.ReadAllText(FilePath)) as List<object>;
            if (a == null) return;
            foreach (object o in a)
            {
                Dictionary<string, object> d = o as Dictionary<string, object>;
                if (d == null) continue;
                Device v = new Device();
                v.Mac = HwInfo.Str(d, "Mac"); v.Ip = HwInfo.Str(d, "Ip"); v.Name = HwInfo.Str(d, "Name"); v.Hostname = HwInfo.Str(d, "Hostname");
                v.Vendor = HwInfo.Str(d, "Vendor"); v.Guess = HwInfo.Str(d, "Guess");
                // saved as UTC ("...Z"); compared with DateTime.Now everywhere, so turn them back into local time
                v.FirstSeen = LocalTime(HwInfo.Str(d, "FirstSeen"));
                v.LastSeen = LocalTime(HwInfo.Str(d, "LastSeen"));
                if (v.Mac != "") list.Add(v);
            }
        }
        catch (Exception ex) { Log.Once("devices.json", ex); }
    }

    private static DateTime LocalTime(string s)
    {
        DateTime t;
        if (!DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out t)) return DateTime.MinValue;
        return t.Kind == DateTimeKind.Utc ? t.ToLocalTime() : t;
    }

    private static void Save()
    {
        try
        {
            List<object> a = new List<object>();
            foreach (Device v in list)
            {
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["Mac"] = v.Mac; d["Ip"] = v.Ip; d["Name"] = v.Name; d["Hostname"] = v.Hostname; d["Vendor"] = v.Vendor;
                d["FirstSeen"] = v.FirstSeen.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);
                d["LastSeen"] = v.LastSeen.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);
                d["Guess"] = v.Guess;
                a.Add(d);
            }
            File.WriteAllText(FilePath, Json.Write(a));
        }
        catch (Exception ex) { Log.Once("devices.json save", ex); }
    }

    public static void Rename(string mac, string name)
    {
        lock (gate) { Ensure(); foreach (Device v in list) if (v.Mac == mac) v.Name = name.Trim(); Save(); }
        Log.Write("Device " + mac + " named '" + name.Trim() + "'");
    }

    // the maker from the first half of the address; "private address" when the device makes up its own (phones do)
    public static string Maker(string mac)
    {
        if (oui == null)
        {
            oui = new Dictionary<string, string>();
            try
            {
                using (Stream st = Assembly.GetExecutingAssembly().GetManifestResourceStream("oui.txt"))
                using (StreamReader r = new StreamReader(st))
                {
                    string line;
                    while ((line = r.ReadLine()) != null)
                    {
                        int i = line.IndexOf('|'); if (i < 0) continue;
                        foreach (string p in line.Substring(i + 1).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) oui[p.ToUpperInvariant()] = line.Substring(0, i);
                    }
                }
            }
            catch (Exception ex) { Log.Once("oui.txt", ex); }
        }
        if (mac.Length < 8) return "";
        string v; if (oui.TryGetValue(mac.Substring(0, 8).ToUpperInvariant(), out v)) return v;
        int b0; if (int.TryParse(mac.Substring(0, 2), NumberStyles.HexNumber, null, out b0) && (b0 & 2) != 0) return "private address (phone or tablet?)";
        return "";
    }

    // ping every address of this network (so that they answer), then read Windows' table of who answered
    public static void Scan(IPAddress myIp, IPAddress mask)
    {
        if (Busy || myIp == null) return;
        Busy = true;
        Thread t = new Thread(delegate()
        {
            try
            {
                byte[] ip = myIp.GetAddressBytes(), m = mask != null ? mask.GetAddressBytes() : new byte[] { 255, 255, 255, 0 };
                uint ipU = (uint)(ip[0] << 24 | ip[1] << 16 | ip[2] << 8 | ip[3]), maskU = (uint)(m[0] << 24 | m[1] << 16 | m[2] << 8 | m[3]);
                uint hostBits = ~maskU, net, hosts;
                // at most a /24 worth: on a bigger network, the /24 this PC is in (not the first 254 addresses of it)
                if (hostBits > 255) { net = ipU & 0xFFFFFF00u; hosts = 254; }
                else { net = ipU & maskU; hosts = hostBits > 1 ? hostBits - 1 : 0; }
                List<Ping> pings = new List<Ping>();
                using (CountdownEvent left = new CountdownEvent(1))
                {
                    for (uint h = 1; h <= hosts; h++)
                    {
                        uint a = net + h;
                        IPAddress target = new IPAddress(new[] { (byte)(a >> 24), (byte)(a >> 16), (byte)(a >> 8), (byte)a });
                        Ping p = new Ping(); pings.Add(p);
                        left.AddCount();
                        p.PingCompleted += delegate { left.Signal(); };
                        try { p.SendAsync(target, 400, null); } catch (Exception) { left.Signal(); }
                    }
                    left.Signal();
                    left.Wait(5000);
                }
                foreach (Ping p in pings) p.Dispose();
                Merge(ReadArp(net, hosts));
                ScannedAt = DateTime.Now;
            }
            catch (Exception ex) { Log.Once("Device scan", ex); }
            finally { Busy = false; }
        });
        t.IsBackground = true; t.Name = "Device scan"; t.Start();
    }

    private static Dictionary<string, string> ReadArp(uint net, uint hosts)
    {
        Dictionary<string, string> r = new Dictionary<string, string>();
        int size = 0;
        GetIpNetTable(IntPtr.Zero, ref size, true);
        IntPtr buf = Marshal.AllocHGlobal(size);
        try
        {
            if (GetIpNetTable(buf, ref size, true) != 0) return r;
            int n = Marshal.ReadInt32(buf);
            int rowSize = Marshal.SizeOf(typeof(MIB_IPNETROW));
            for (int i = 0; i < n; i++)
            {
                MIB_IPNETROW row = (MIB_IPNETROW)Marshal.PtrToStructure(new IntPtr(buf.ToInt64() + 4 + i * rowSize), typeof(MIB_IPNETROW));
                if (row.Type != 3 && row.Type != 4) continue;                    // dynamic or static only
                if (row.PhysLen != 6) continue;
                byte[] a = BitConverter.GetBytes(row.Addr);                      // network order
                uint hostOrder = (uint)(a[0] << 24 | a[1] << 16 | a[2] << 8 | a[3]);
                if (hostOrder <= net || hostOrder > net + hosts) continue;      // only this network
                if ((row.Phys[0] & 1) != 0) continue;                           // multicast
                string mac = string.Format("{0:X2}:{1:X2}:{2:X2}:{3:X2}:{4:X2}:{5:X2}", row.Phys[0], row.Phys[1], row.Phys[2], row.Phys[3], row.Phys[4], row.Phys[5]);
                r[mac] = new IPAddress(a).ToString();
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
        return r;
    }

    private static void Merge(Dictionary<string, string> seen)
    {
        // the names of new devices are looked up first, outside the lock: each lookup can take up to 600 ms, and the
        // window reads the list (Devices.All) on every repaint, so holding the lock here would freeze it
        HashSet<string> known = new HashSet<string>();
        lock (gate) { Ensure(); foreach (Device x in list) known.Add(x.Mac); }
        Dictionary<string, string> names = new Dictionary<string, string>();
        foreach (KeyValuePair<string, string> kv in seen)
        {
            if (known.Contains(kv.Key)) continue;
            string hn = "";
            try
            {
                IAsyncResult ar = Dns.BeginGetHostEntry(kv.Value, null, null);
                if (ar.AsyncWaitHandle.WaitOne(600)) hn = Dns.EndGetHostEntry(ar).HostName.Split('.')[0];
            }
            catch (Exception) { }
            names[kv.Key] = hn;
        }
        List<Device> added = new List<Device>();
        bool firstEver;
        lock (gate)
        {
            Ensure();
            DateTime now = DateTime.Now;
            firstEver = list.Count == 0;       // the very first scan finds everything: no alerts for that one
            foreach (KeyValuePair<string, string> kv in seen)
            {
                Device v = list.Find(delegate(Device x) { return x.Mac == kv.Key; });
                if (v == null)
                {
                    string hn;
                    v = new Device(); v.Mac = kv.Key; v.FirstSeen = now; v.Guess = Maker(kv.Key); v.Ip = kv.Value;
                    v.Hostname = names.TryGetValue(kv.Key, out hn) ? hn : "";
                    list.Add(v);
                    Log.Write("New device on the network: " + kv.Key + " " + kv.Value);
                    events.Write(Path.Combine(Paths.DataDir, "device-events.csv"), now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + ",new," + v.Mac + "," + v.Ip + ",," + v.Hostname.Replace(",", " ") + "," + v.Guess.Replace(",", " "));
                    added.Add(v);
                }
                v.Ip = kv.Value; v.LastSeen = now;
            }
            Save();
        }
        Action<Device> h = NewDevice;
        if (!firstEver && h != null) foreach (Device v in added) h(v);
    }
}

// ------------------------------------------------------------- nearby Wi-Fi networks and channel advice
public sealed class WifiNet { public string Ssid = ""; public int Signal, Channel; public string Band = ""; }

public static class WifiScan
{
    public static volatile bool Busy;
    public static List<WifiNet> Nets = new List<WifiNet>();
    public static DateTime At = DateTime.MinValue;
    public static string Advice = "";

    public static void Start()
    {
        if (Busy) return;
        Busy = true;
        Thread t = new Thread(delegate()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("netsh", "wlan show networks mode=bssid");
                psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.RedirectStandardOutput = true;
                string text;
                using (Process p = Process.Start(psi)) { text = p.StandardOutput.ReadToEnd(); p.WaitForExit(8000); }
                List<WifiNet> l = Parse(text);
                Nets = l; At = DateTime.Now; Advice = AdviceFor(l);
            }
            catch (Exception ex) { Log.Once("Wi-Fi scan", ex); }
            finally { Busy = false; }
        });
        t.IsBackground = true; t.Start();
    }

    // one entry per network name: the strongest access point it has
    public static List<WifiNet> Parse(string text)
    {
        List<WifiNet> l = new List<WifiNet>();
        WifiNet cur = null; string ssid = "";
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim(); int i = line.IndexOf(':'); if (i < 0) continue;
            string k = line.Substring(0, i).Trim(), v = line.Substring(i + 1).Trim();
            if (k.StartsWith("SSID ")) { ssid = v; cur = null; }
            else if (k.StartsWith("BSSID ")) { cur = new WifiNet(); cur.Ssid = ssid == "" ? "(hidden)" : ssid; l.Add(cur); }
            else if (cur != null && k == "Signal") int.TryParse(v.TrimEnd('%'), out cur.Signal);
            else if (cur != null && k == "Channel") { int.TryParse(v, out cur.Channel); if (cur.Band == "") cur.Band = cur.Channel <= 14 ? "2.4 GHz" : "5 GHz"; }
            else if (cur != null && k == "Band") cur.Band = v;
        }
        Dictionary<string, WifiNet> best = new Dictionary<string, WifiNet>();
        foreach (WifiNet n in l) { string key = n.Ssid + "|" + n.Band; WifiNet b; if (!best.TryGetValue(key, out b) || n.Signal > b.Signal) best[key] = n; }
        List<WifiNet> r = new List<WifiNet>(best.Values);
        r.Sort(delegate(WifiNet a, WifiNet b) { return b.Signal.CompareTo(a.Signal); });
        return r;
    }

    // 2.4 GHz: the quietest of 1, 6 and 11 (neighbouring channels overlap); 5 GHz: the least used common channel
    public static string AdviceFor(List<WifiNet> l)
    {
        int best24 = 1; double low = double.MaxValue;
        foreach (int c in new[] { 1, 6, 11 })
        {
            double score = 0;
            foreach (WifiNet n in l) if (n.Channel > 0 && n.Channel <= 14 && Math.Abs(n.Channel - c) <= 4) score += n.Signal * (1.0 - Math.Abs(n.Channel - c) / 5.0);
            if (score < low) { low = score; best24 = c; }
        }
        int best5 = 36, fewest = int.MaxValue;
        foreach (int c in new[] { 36, 40, 44, 48, 149, 153, 157, 161 })
        {
            int used = 0; foreach (WifiNet n in l) if (n.Channel == c) used++;
            if (used < fewest) { fewest = used; best5 = c; }
        }
        return "Quietest channels: 2.4 GHz " + best24 + ", 5 GHz " + best5;
    }
}

// ------------------------------------------------------------- DNS: does each server answer, and how fast
public sealed class DnsServer { public string Ip = "", Kind = ""; public double Ms = -1; public bool Done; }

public static class DnsCheck
{
    public static volatile bool Busy;
    public static List<DnsServer> Servers = new List<DnsServer>();
    public static event Action<List<DnsServer>> Finished;     // raised on the check thread
    public static DateTime At = DateTime.MinValue;

    public static string KindOf(string ip, string gateway)
    {
        if (ip == gateway) return "your router";
        switch (ip)
        {
            case "1.1.1.1": case "1.0.0.1": return "Cloudflare";
            case "1.1.1.2": case "1.0.0.2": return "Cloudflare (blocks malware)";
            case "8.8.8.8": case "8.8.4.4": return "Google";
            case "9.9.9.9": case "149.112.112.112": return "Quad9 (blocks malware)";
            case "208.67.222.222": case "208.67.220.220": return "OpenDNS";
        }
        if (ip.StartsWith("10.") || ip.StartsWith("192.168.") || IsPrivate172(ip)) return "on your network";
        return "your provider or company";
    }

    // only 172.16.0.0 - 172.31.255.255 is private; the rest of 172.x is ordinary internet
    private static bool IsPrivate172(string ip)
    {
        string[] p = ip.Split('.'); int b;
        return p.Length == 4 && p[0] == "172" && int.TryParse(p[1], out b) && b >= 16 && b <= 31;
    }

    public static void Start(IPAddressCollection servers, string gateway)
    {
        if (Busy || servers == null) return;
        Busy = true;
        List<DnsServer> l = new List<DnsServer>();
        foreach (IPAddress a in servers) if (a.AddressFamily == AddressFamily.InterNetwork) { DnsServer s = new DnsServer(); s.Ip = a.ToString(); s.Kind = KindOf(s.Ip, gateway); l.Add(s); }
        Servers = l;
        Thread t = new Thread(delegate()
        {
            try
            {
                foreach (DnsServer s in l) { s.Ms = Query(s.Ip, "www.microsoft.com"); s.Done = true; }
                At = DateTime.Now;
                Action<List<DnsServer>> h = Finished; if (h != null) h(l);
            }
            catch (Exception ex) { Log.Once("DNS check", ex); }
            finally { Busy = false; }
        });
        t.IsBackground = true; t.Start();
    }

    // one plain DNS question (an A record) straight to that server; the time until a valid answer, or -1
    public static double Query(string server, string name)
    {
        try
        {
            List<byte> q = new List<byte> { 0x12, 0x34, 0x01, 0x00, 0, 1, 0, 0, 0, 0, 0, 0 };
            foreach (string part in name.Split('.')) { q.Add((byte)part.Length); q.AddRange(Encoding.ASCII.GetBytes(part)); }
            q.AddRange(new byte[] { 0, 0, 1, 0, 1 });
            using (UdpClient u = new UdpClient())
            {
                u.Client.ReceiveTimeout = 2000;
                Stopwatch sw = Stopwatch.StartNew();
                u.Send(q.ToArray(), q.Count, new IPEndPoint(IPAddress.Parse(server), 53));
                IPEndPoint from = null;
                byte[] r = u.Receive(ref from);
                if (r.Length >= 12 && r[0] == 0x12 && r[1] == 0x34 && (r[3] & 0x0F) == 0) return Math.Max(0.5, sw.Elapsed.TotalMilliseconds);
                return -1;
            }
        }
        catch (Exception) { return -1; }
    }
}

// ------------------------------------------------------------- the recent speed tests (from speedtests.csv)
public static class SpeedHistory
{
    // the Speed panel asks on every repaint: read the file again only when it has changed
    private static List<double[]> cached; private static DateTime cachedTime; private static long cachedLen = -1; private static int cachedN;

    public static List<double[]> Recent(int n)   // { Mbps } oldest first
    {
        List<double[]> l = new List<double[]>();
        try
        {
            FileInfo fi = new FileInfo(Path.Combine(Paths.DataDir, "speedtests.csv"));
            if (!fi.Exists) return l;
            if (cached != null && n == cachedN && fi.Length == cachedLen && fi.LastWriteTimeUtc == cachedTime) return new List<double[]>(cached);
            string[] lines;
            using (FileStream fs = new FileStream(fi.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (StreamReader sr = new StreamReader(fs, Encoding.UTF8))
                lines = sr.ReadToEnd().Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            for (int i = lines.Length - 1; i > 0 && l.Count < n; i--)
            {
                string[] f = lines[i].Split(','); double v;
                if (f.Length >= 3 && f[1] == "ok" && double.TryParse(f[2], NumberStyles.Float, CultureInfo.InvariantCulture, out v)) l.Insert(0, new[] { v });
            }
            cached = new List<double[]>(l); cachedN = n; cachedLen = fi.Length; cachedTime = fi.LastWriteTimeUtc;
        }
        catch (Exception ex) { Log.Once("speedtests.csv read", ex); }
        return l;
    }
}
