// Net.cs - the network assistant: connection details, router and internet pings, outages, Wi-Fi, speed tests.
// Files are the same as the PowerShell version: MonitorData\outages.csv and MonitorData\speedtests.csv.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;

public sealed class SpeedResult { public DateTime At; public double DownMbps = -1, UpMbps = -1, PingMs = -1; public string Error = ""; public string Source = ""; }

public sealed class NetState
{
    public string AdapterType = "", Adapter = "", Ip = "", Gateway = "", Ssid = "", Band = "", Radio = "";
    public int Signal = -1, Channel = -1;
    public long LinkMbps;
    public bool LinkUp, RouterOk, InetOk;
    public IPAddress IpAddr, Mask; public IPAddressCollection DnsServers;
    public double RouterMs = -1, InetMs = -1;
    public string InetVia = "ping";
    public double[] HistRouter = new double[0], HistInet = new double[0];
    public bool InOutage; public DateTime OutageSince; public string OutageCause = "";
    public int OutagesToday; public string LastOutageText = "";
    public SpeedResult LastSpeed; public bool SpeedRunning; public DateTime NextAuto;
    public bool Off;               // Settings > Network monitoring is off
}

public sealed class NetMonitor
{
    public const int HistLen = 120;            // 120 rounds of 3 s = the last 6 minutes
    private volatile NetState current = new NetState();
    private volatile bool stop;
    private readonly Queue<double> hR = new Queue<double>(), hI = new Queue<double>();
    private readonly CsvAppender outCsv = new CsvAppender("Start,End,DurationSec,Cause,AdapterType,Adapter");
    private readonly CsvAppender speedCsv = new CsvAppender("Timestamp,Result,Mbps,Source,AdapterType,Adapter,Ssid,Bytes,Seconds");
    private int badRounds, goodRounds; private DateTime firstBad, lastRound = DateTime.MinValue;
    private bool inOutage; private DateTime outageSince; private string outageCause = "";
    private DateTime wifiAt = DateTime.MinValue; private string ssid = "", band = "", radio = ""; private int signal = -1, channel = -1;
    private int outagesToday; private DateTime outageDay = DateTime.Today; private string lastOutageText = "";
    private SpeedResult lastSpeed; private volatile bool speedRunning; private DateTime nextAuto = DateTime.Now.AddMinutes(5);

    // raised on the network thread; the window passes it on to the alerts
    public event Action<TimeSpan, string> OutageEnded;
    public event Action<SpeedResult> SpeedDone;
    public Func<Snapshot> Traffic;          // the download / upload speed comes from the sampler
    private readonly CsvAppender netCsv = new CsvAppender("Timestamp,AdapterType,Adapter,Ssid,SignalPercent,Channel,Band,LinkSpeedMbps,DownMbps,UpMbps,RouterPingMs,InternetPingMs");
    private DateTime lastNetRow = DateTime.MinValue;

    public NetState Current { get { return current; } }

    public void Start()
    {
        LoadLastSpeed();      // before the thread starts, so its first round already carries the last result
        Thread t = new Thread(Run); t.IsBackground = true; t.Name = "Network"; t.Priority = ThreadPriority.BelowNormal; t.Start();
    }

    public void Stop() { stop = true; }

    private static string Csv(string s) { s = s ?? ""; return (s.IndexOfAny(new[] { ',', '"', '\n' }) >= 0) ? "\"" + s.Replace("\"", "\"\"") + "\"" : s; }
    private static string Stamp(DateTime t) { return t.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture); }

    private void Run()
    {
        while (!stop)
        {
            DateTime t0 = DateTime.Now;
            if (!AppSettings.Bool("WifiEnabled")) { NetState off = new NetState(); off.Off = true; off.LastSpeed = lastSpeed; current = off; Thread.Sleep(3000); continue; }
            try { Round(); } catch (Exception ex) { Log.Once("Network round", ex); }
            if (AppSettings.Bool("AutoSpeedTest") && !speedRunning && DateTime.Now >= nextAuto) RunSpeedTest("auto");
            int wait = 3000 - (int)(DateTime.Now - t0).TotalMilliseconds;
            if (wait > 0) Thread.Sleep(wait);
        }
    }

    private static double Ping(IPAddress ip, int timeout)
    {
        if (ip == null) return -1;
        try { using (Ping p = new Ping()) { PingReply r = p.Send(ip, timeout); return r.Status == IPStatus.Success ? Math.Max(0.5, r.RoundtripTime) : -1; } }
        catch (Exception) { return -1; }
    }

    // some networks block ping: a quick connection to port 443 shows whether the internet answers at all
    private static double Tcp(string host, int timeout)
    {
        try
        {
            using (TcpClient c = new TcpClient())
            {
                Stopwatch sw = Stopwatch.StartNew();
                IAsyncResult ar = c.BeginConnect(host, 443, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(timeout)) return -1;
                c.EndConnect(ar);
                return Math.Max(0.5, sw.Elapsed.TotalMilliseconds);
            }
        }
        catch (Exception) { return -1; }
    }

    private void Round()
    {
        NetState s = new NetState();
        NetworkInterface best = null; IPAddress gw = null;
        foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up) continue;
            if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
            IPInterfaceProperties props = ni.GetIPProperties();
            IPAddress g = null;
            foreach (GatewayIPAddressInformation ga in props.GatewayAddresses) if (ga.Address.AddressFamily == AddressFamily.InterNetwork && !ga.Address.Equals(IPAddress.Any)) { g = ga.Address; break; }
            if (g == null) continue;
            // prefer a cable over Wi-Fi when both are connected (Windows does the same)
            if (best == null || (best.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 && ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet)) { best = ni; gw = g; }
        }
        if (best != null)
        {
            s.LinkUp = true;
            s.AdapterType = best.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Wi-Fi" : (best.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? "Ethernet" : best.NetworkInterfaceType.ToString());
            s.Adapter = best.Description;
            s.LinkMbps = best.Speed / 1000000;
            s.Gateway = gw.ToString();
            foreach (UnicastIPAddressInformation u in best.GetIPProperties().UnicastAddresses) if (u.Address.AddressFamily == AddressFamily.InterNetwork) { s.Ip = u.Address.ToString(); s.IpAddr = u.Address; s.Mask = u.IPv4Mask; break; }
            s.DnsServers = best.GetIPProperties().DnsAddresses;
            // on a cable, forget every Wi-Fi detail (not only the name), and read them again at once when back on Wi-Fi
            if (s.AdapterType == "Wi-Fi") ReadWifi(); else { ssid = ""; signal = -1; channel = -1; band = ""; radio = ""; wifiAt = DateTime.MinValue; }
            s.Ssid = ssid; s.Signal = signal; s.Channel = channel; s.Band = band; s.Radio = radio;
        }
        s.RouterMs = s.LinkUp ? Ping(gw, 1000) : -1;
        s.RouterOk = s.RouterMs >= 0;
        s.InetMs = s.LinkUp ? Ping(IPAddress.Parse("1.1.1.1"), 1500) : -1;
        if (s.InetMs < 0 && s.LinkUp)
        {
            s.InetMs = Tcp("1.1.1.1", 1500);
            if (s.InetMs < 0) s.InetMs = Tcp("8.8.8.8", 1500);
            if (s.InetMs >= 0) s.InetVia = "tcp";
        }
        s.InetOk = s.InetMs >= 0;
        Outages(s);
        lock (hR)
        {
            hR.Enqueue(s.RouterMs); hI.Enqueue(s.InetMs);
            while (hR.Count > HistLen) hR.Dequeue();
            while (hI.Count > HistLen) hI.Dequeue();
            s.HistRouter = hR.ToArray(); s.HistInet = hI.ToArray();
        }
        s.LastSpeed = lastSpeed; s.SpeedRunning = speedRunning; s.NextAuto = nextAuto;
        current = s;
        // MonitorData\network-YYYY-MM.csv for the network page (the same columns as the PowerShell version)
        if (AppSettings.Bool("HistoryEnabled") && (DateTime.Now - lastNetRow).TotalSeconds >= Math.Max(1, AppSettings.Num("HistoryIntervalSec")))
        {
            lastNetRow = DateTime.Now;
            Snapshot t = Traffic != null ? Traffic() : null;
            CultureInfo inv = CultureInfo.InvariantCulture;
            string row = Stamp(lastNetRow) + "," + Csv(s.AdapterType) + "," + Csv(s.Adapter) + "," + Csv(s.Ssid) + "," + (s.Signal >= 0 ? s.Signal.ToString() : "") + "," +
                (s.Channel > 0 ? s.Channel.ToString() : "") + "," + Csv(s.Band) + "," + s.LinkMbps + "," + (t != null ? (t.Down * 8 / 1e6).ToString("0.00", inv) : "") + "," +
                (t != null ? (t.Up * 8 / 1e6).ToString("0.00", inv) : "") + "," + (s.RouterMs >= 0 ? s.RouterMs.ToString("0.0", inv) : "") + "," + (s.InetMs >= 0 ? s.InetMs.ToString("0.0", inv) : "");
            netCsv.Write(Path.Combine(Paths.DataDir, "network-" + lastNetRow.ToString("yyyy-MM", inv) + ".csv"), row);
        }
    }

    // two bad rounds start an outage, two good rounds end it; a gap of more than 30 s (sleep) starts over
    private void Outages(NetState s)
    {
        DateTime now = DateTime.Now;
        if (now.Date != outageDay) { outageDay = now.Date; outagesToday = 0; }
        if (lastRound != DateTime.MinValue && (now - lastRound).TotalSeconds > 30) { badRounds = 0; goodRounds = 0; }
        lastRound = now;
        if (!s.InetOk)
        {
            if (badRounds == 0) firstBad = now;
            badRounds++; goodRounds = 0;
            if (!inOutage && badRounds >= 2)
            {
                inOutage = true; outageSince = firstBad;
                outageCause = !s.LinkUp ? "no link" : (!s.RouterOk ? "router" : "internet");
                Log.Write("Outage started (" + outageCause + ")");
            }
        }
        else
        {
            goodRounds++; badRounds = 0;
            if (inOutage && goodRounds >= 2)
            {
                inOutage = false;
                TimeSpan dur = now - outageSince;
                outagesToday++;
                lastOutageText = outageSince.ToString("t") + " (" + Dur(dur) + ", " + outageCause + ")";
                outCsv.Write(Path.Combine(Paths.DataDir, "outages.csv"), Stamp(outageSince) + "," + Stamp(now) + "," + (int)dur.TotalSeconds + "," + Csv(outageCause) + "," + Csv(s.AdapterType) + "," + Csv(s.Adapter));
                Log.Write("Outage ended after " + Dur(dur));
                Action<TimeSpan, string> h = OutageEnded;
                if (h != null) h(dur, outageCause);
            }
        }
        s.InOutage = inOutage; s.OutageSince = outageSince; s.OutageCause = outageCause;
        s.OutagesToday = outagesToday; s.LastOutageText = lastOutageText;
    }

    public static string Dur(TimeSpan t)
    {
        if (t.TotalHours >= 1) return (int)t.TotalHours + " h " + t.Minutes + " min";
        if (t.TotalMinutes >= 1) return (int)t.TotalMinutes + " min " + t.Seconds + " s";
        return Math.Max(0, (int)t.TotalSeconds) + " s";
    }

    // Wi-Fi name, signal, channel and band from "netsh wlan show interfaces" (every 15 s)
    private void ReadWifi()
    {
        if ((DateTime.Now - wifiAt).TotalSeconds < 15) return;
        wifiAt = DateTime.Now;
        try
        {
            ProcessStartInfo psi = new ProcessStartInfo("netsh", "wlan show interfaces");
            psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.RedirectStandardOutput = true;
            string text;
            using (Process p = Process.Start(psi)) { text = p.StandardOutput.ReadToEnd(); p.WaitForExit(4000); }
            // read into fresh values: an old band must not survive a move to another channel, and a value that
            // cannot be read must not become 0
            string nSsid = "", nBand = "", nRadio = ""; int nSignal = -1, nChannel = -1, n;
            foreach (string raw in text.Split('\n'))
            {
                int i = raw.IndexOf(':'); if (i < 0) continue;
                string k = raw.Substring(0, i).Trim(), v = raw.Substring(i + 1).Trim();
                if (k == "SSID") nSsid = v;
                else if (k == "Signal") { if (int.TryParse(v.TrimEnd('%', ' '), out n)) nSignal = n; }
                else if (k == "Channel") { if (int.TryParse(v, out n)) nChannel = n; }
                else if (k == "Band") nBand = v;
                else if (k == "Radio type") nRadio = v;
            }
            if (nBand == "" && nChannel > 0) nBand = nChannel <= 14 ? "2.4 GHz" : "5 GHz";
            ssid = nSsid; signal = nSignal; channel = nChannel; band = nBand; radio = nRadio;
        }
        catch (Exception ex) { Log.Once("Wi-Fi details", ex); }
    }

    // ------------------------------------------------------------- speed test (Cloudflare, like the PowerShell version)
    public void RunSpeedTest(string source)
    {
        if (speedRunning) return;
        speedRunning = true;
        nextAuto = DateTime.Now.AddMinutes(30);
        Thread t = new Thread(delegate() { SpeedTest(source); });
        t.IsBackground = true; t.Name = "Speed test"; t.Start();
    }

    private void SpeedTest(string source)
    {
        SpeedResult r = new SpeedResult(); r.At = DateTime.Now; r.Source = source;
        long bytes = 0; double sec = 0;
        try
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            NetState ns = current;
            r.PingMs = ns.InetMs;
            // download: up to 25 MB or 12 seconds
            HttpWebRequest q = (HttpWebRequest)WebRequest.Create("https://speed.cloudflare.com/__down?bytes=25000000");
            q.Timeout = 15000; q.ReadWriteTimeout = 15000; q.UserAgent = "SystemDashboard";
            byte[] buf = new byte[65536];
            Stopwatch sw = Stopwatch.StartNew();
            using (WebResponse resp = q.GetResponse()) using (Stream st = resp.GetResponseStream())
            {
                int n;
                while ((n = st.Read(buf, 0, buf.Length)) > 0) { bytes += n; if (sw.Elapsed.TotalSeconds > 12) break; }
            }
            sec = Math.Max(0.05, sw.Elapsed.TotalSeconds);
            r.DownMbps = bytes * 8 / sec / 1e6;
            // upload: 8 MB
            byte[] body = new byte[8 * 1024 * 1024];
            HttpWebRequest u = (HttpWebRequest)WebRequest.Create("https://speed.cloudflare.com/__up");
            u.Method = "POST"; u.ContentType = "application/octet-stream"; u.Timeout = 20000; u.ReadWriteTimeout = 20000; u.UserAgent = "SystemDashboard";
            u.ContentLength = body.Length; u.AllowWriteStreamBuffering = false;
            Stopwatch su = Stopwatch.StartNew();
            using (Stream st = u.GetRequestStream()) { for (int off = 0; off < body.Length; off += 65536) st.Write(body, off, Math.Min(65536, body.Length - off)); }
            using (WebResponse resp = u.GetResponse()) { }
            r.UpMbps = body.Length * 8 / Math.Max(0.05, su.Elapsed.TotalSeconds) / 1e6;
        }
        catch (Exception ex) { r.Error = ex.Message; Log.Write("Speed test failed: " + ex.Message, "WARN"); }
        NetState s2 = current;
        speedCsv.Write(Path.Combine(Paths.DataDir, "speedtests.csv"),
            Stamp(r.At) + "," + (r.Error == "" ? "ok" : "error") + "," + (r.DownMbps >= 0 ? r.DownMbps.ToString("0.0", CultureInfo.InvariantCulture) : "") + "," + source + "," +
            Csv(s2.AdapterType) + "," + Csv(s2.Adapter) + "," + Csv(s2.Ssid) + "," + bytes + "," + sec.ToString("0.00", CultureInfo.InvariantCulture));
        if (r.Error == "") Log.Write("Speed test (" + source + "): down " + r.DownMbps.ToString("0.0") + " Mbps, up " + r.UpMbps.ToString("0.0") + " Mbps");
        lastSpeed = r;
        speedRunning = false;
        Action<SpeedResult> h = SpeedDone;
        if (h != null) h(r);
    }

    // the last successful result from speedtests.csv, so the card is filled right after start-up
    private void LoadLastSpeed()
    {
        try
        {
            string path = Path.Combine(Paths.DataDir, "speedtests.csv");
            if (!File.Exists(path)) return;
            string[] lines = File.ReadAllLines(path);
            for (int i = lines.Length - 1; i > 0; i--)
            {
                string[] f = lines[i].Split(',');
                if (f.Length < 3 || f[1] != "ok") continue;
                SpeedResult r = new SpeedResult();
                DateTime.TryParseExact(f[0], "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out r.At);
                double.TryParse(f[2], NumberStyles.Float, CultureInfo.InvariantCulture, out r.DownMbps);
                r.Source = f.Length > 3 ? f[3] : "";
                lastSpeed = r;
                return;
            }
        }
        catch (Exception ex) { Log.Once("speedtests.csv", ex); }
    }
}
