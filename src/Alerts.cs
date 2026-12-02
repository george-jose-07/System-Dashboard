// Alerts.cs - alert rules, MonitorData\alerts.csv, popups and their sound. Same settings as the PowerShell version:
// AlertsEnabled (master), AlertPopups, AlertSound (Off / Soft / Red louder), AlertCpu/Gpu/Ram/Disk/Outage/Speed,
// CpuThreshold, GpuThreshold, MemThreshold, SustainedSec, CooldownSec, DiskFreePct, SlowLimit.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Media;
using System.Windows.Forms;

public sealed class AlertItem
{
    public string Title = "", Value = "", Line = "";
    public bool Red;
}

public sealed class AlertEngine : IDisposable
{
    private readonly CsvAppender csv = new CsvAppender("Timestamp,Metric,Value,Threshold,TopProcess");
    private readonly Dictionary<string, DateTime> since = new Dictionary<string, DateTime>();
    private readonly Dictionary<string, DateTime> last = new Dictionary<string, DateTime>();
    private readonly Queue<AlertItem> queue = new Queue<AlertItem>();
    private readonly DateTime started = DateTime.Now;
    private DateTime lastPopup = DateTime.MinValue;
    private Toast toast;
    private readonly Action openDashboard;
    private readonly Dictionary<int, SoundPlayer> players = new Dictionary<int, SoundPlayer>();

    public AlertEngine(Action openDashboard) { this.openDashboard = openDashboard; }

    private static double Setting(string k, double def) { double v = AppSettings.Num(k); return v > 0 ? v : def; }

    // called once per refresh on the window's thread
    public void Evaluate(Snapshot d)
    {
        if (!AppSettings.Bool("AlertsEnabled") || d == null) { queue.Clear(); return; }
        Metric("CPU", "AlertCpu", d.Cpu, Setting("CpuThreshold", 90), d.TopCpuName);
        if (d.Gpu >= 0) Metric("GPU", "AlertGpu", d.Gpu, Setting("GpuThreshold", 90), "");
        Metric("RAM", "AlertRam", d.MemPct, Setting("MemThreshold", 90), d.TopRam.Count > 0 ? d.TopRam[0].Name : "");
        if (AppSettings.Bool("AlertDisk"))
            foreach (DriveRow r in d.Drives)
            {
                double free = r.Total > 0 ? 100.0 * r.Free / r.Total : 100;
                string key = "DISK " + r.Name;
                DateTime prev;
                if (free < Setting("DiskFreePct", 10) && (!last.TryGetValue(key, out prev) || (DateTime.Now - prev).TotalHours >= 6))
                {
                    last[key] = DateTime.Now;
                    Save("DISK", free, Setting("DiskFreePct", 10), r.Name);
                    AlertItem a = new AlertItem(); a.Title = "Low disk space " + r.Name; a.Value = Fmt.N(free, "0") + "% free";
                    a.Line = Fmt.Size(r.Free) + " free of " + Fmt.Size(r.Total); a.Red = free < 5;
                    Add(a);
                }
            }
        // monthly data limit: once at 80% and once at 100% per billing period
        double lim = AppSettings.Num("DataLimitGB");
        if (AppSettings.Bool("AlertData") && lim > 0)
        {
            double pd, pu, td, tu; Usage.Totals(out pd, out pu, out td, out tu);
            double pct = 100.0 * (pd + pu) / 1073741824.0 / lim;
            string period = Usage.PeriodStart().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            int level = pct >= 100 ? 100 : (pct >= 80 ? 80 : 0);
            string done = AppSettings.Str("DataAlerted");
            if (level > 0 && done != period + "|" + level && !(level == 80 && done == period + "|100"))
            {
                AppSettings.Set("DataAlerted", period + "|" + level);
                AlertItem a = new AlertItem(); a.Title = level == 100 ? "Data limit reached" : "80% of your data limit used";
                a.Value = Fmt.Size(pd + pu); a.Line = "of " + Fmt.N(lim, "0") + " GB since " + Usage.PeriodStart().ToString("d MMM"); a.Red = level == 100;
                Add(a);
            }
        }
        // low battery: once per discharge (it resets when the charger is plugged in)
        if (d.HasBattery && d.Charging) batteryAlerted = false;
        if (AppSettings.Bool("AlertBattery") && d.HasBattery && !d.Charging && !batteryAlerted && d.BatteryPct >= 0 && d.BatteryPct <= Math.Max(5, AppSettings.Num("BatteryLowPct")))
        {
            batteryAlerted = true;
            AlertItem a = new AlertItem(); a.Title = "Battery low"; a.Value = Fmt.N(d.BatteryPct, "0") + "%"; a.Line = "Plug in the charger"; a.Red = d.BatteryPct <= 10;
            Add(a);
        }
        Pump();
    }
    private bool batteryAlerted;

    // above the threshold for SustainedSec seconds, then at most once per CooldownSec
    private void Metric(string metric, string switchKey, double value, double threshold, string top)
    {
        if (!AppSettings.Bool(switchKey) || value < threshold) { since.Remove(metric); return; }
        DateTime now = DateTime.Now, s, prev;
        if (!since.TryGetValue(metric, out s)) { since[metric] = now; s = now; }
        if ((now - s).TotalSeconds < AppSettings.Num("SustainedSec")) return;
        if (last.TryGetValue(metric, out prev) && (now - prev).TotalSeconds < AppSettings.Num("CooldownSec")) return;
        last[metric] = now;
        Save(metric, value, threshold, top);
        AlertItem a = new AlertItem();
        a.Title = metric == "RAM" ? "High memory usage" : "High " + metric + " usage";
        a.Value = Fmt.N(value, "0") + "%";
        a.Line = "Above " + Fmt.N(threshold, "0") + "% for " + (int)(now - s).TotalSeconds + " s" + (top != "" ? "   top: " + top : "");
        a.Red = value >= 95;
        Add(a);
    }

    private void Save(string metric, double value, double threshold, string top)
    {
        string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "," + metric + "," +
            value.ToString("0", CultureInfo.InvariantCulture) + "," + threshold.ToString("0", CultureInfo.InvariantCulture) + "," + (top ?? "").Replace(",", " ");
        csv.Write(Path.Combine(Paths.DataDir, "alerts.csv"), line);
        Log.Write("ALERT " + metric + " " + value.ToString("0", CultureInfo.InvariantCulture) + "%");
    }

    // network events (they come from the network thread; the window hands them over on its own thread)
    public void OutageEnded(TimeSpan dur, string cause)
    {
        if (!AppSettings.Bool("AlertsEnabled") || !AppSettings.Bool("AlertOutage")) return;
        AlertItem a = new AlertItem();
        a.Title = cause == "no link" ? "Connection is back" : (cause == "router" ? "Network is back" : "Internet is back");
        a.Value = NetMonitor.Dur(dur); a.Line = "It was down (" + cause + ")";
        Add(a); Pump();
    }

    public void NewDevice(Device v)
    {
        if (!AppSettings.Bool("AlertsEnabled") || !AppSettings.Bool("DeviceAlerts")) return;
        AlertItem a = new AlertItem(); a.Title = "New device on the network"; a.Value = Painter.Label(v);
        a.Line = v.Ip + (v.Guess != "" ? "   " + v.Guess : "") + "   (name it in Network > Devices)";
        Add(a); Pump();
    }

    public void DnsDone(List<DnsServer> l)
    {
        if (!AppSettings.Bool("AlertsEnabled") || !AppSettings.Bool("AlertDns") || l.Count == 0) return;
        foreach (DnsServer s in l) if (s.Ms >= 0) return;
        AlertItem a = new AlertItem(); a.Title = "DNS is not answering"; a.Value = l.Count + (l.Count == 1 ? " server" : " servers");
        a.Line = "Websites will not open even though the connection is up"; a.Red = true;
        Add(a); Pump();
    }

    public void SpeedDone(SpeedResult r)
    {
        if (r.Error != "" || r.Source != "auto") return;
        double limit = AppSettings.Num("SlowLimit");
        if (!AppSettings.Bool("AlertsEnabled") || !AppSettings.Bool("AlertSpeed") || limit <= 0 || r.DownMbps >= limit) return;
        AlertItem a = new AlertItem(); a.Title = "Slow internet"; a.Value = Fmt.N(r.DownMbps, "0.0") + " Mbps";
        a.Line = "Below your limit of " + Fmt.N(limit, "0") + " Mbps"; a.Red = true;
        Add(a); Pump();
    }

    // with popups off the alert is still saved above; only the popup is skipped
    private void Add(AlertItem a) { if (AppSettings.Bool("AlertPopups")) queue.Enqueue(a); }

    private void Pump()
    {
        if (queue.Count == 0) return;
        if (!AppSettings.Bool("AlertPopups")) { queue.Clear(); return; }
        if ((DateTime.Now - started).TotalSeconds < 45) return;             // let the PC settle after start-up
        if ((DateTime.Now - lastPopup).TotalSeconds < 10) return;           // one popup at a time
        if (toast != null && toast.Visible) return;
        Show(queue.Dequeue());
    }

    public void Show(AlertItem a)
    {
        lastPopup = DateTime.Now;
        if (toast == null || toast.IsDisposed) toast = new Toast(openDashboard);
        toast.ShowItem(a);
        PlaySound(a.Red);
    }

    public void Test()
    {
        AlertItem a = new AlertItem(); a.Title = "High CPU usage"; a.Value = "93%"; a.Line = "This is a test popup";
        Show(a);
    }

    private void PlaySound(bool red)
    {
        string mode = AppSettings.Str("AlertSound");
        if (mode == "Soft") Play(0);
        else if (mode == "Red louder") Play(red ? 1 : 0);
    }

    public void Play(int kind)
    {
        try
        {
            SoundPlayer p;
            if (!players.TryGetValue(kind, out p)) { p = new SoundPlayer(new MemoryStream(Tones.Make(kind))); p.Load(); players[kind] = p; }
            p.Play();
        }
        catch (Exception ex) { Log.Once("Sound", ex); }
    }

    public void Dispose()
    {
        if (toast != null) toast.Dispose();
        foreach (SoundPlayer p in players.Values) p.Dispose();
    }
}

// the popup: bottom right above the taskbar, never takes the focus, hides itself after 20 seconds
public sealed class Toast : Form
{
    private AlertItem item;
    private readonly Timer hide = new Timer();
    private readonly Action open;
    private bool hoverClose;
    private double s = 1.0;

    public Toast(Action open)
    {
        this.open = open;
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; TopMost = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        hide.Interval = 20000; hide.Tick += delegate { hide.Stop(); Hide(); };
    }

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {
        get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x00000080; cp.ClassStyle |= 0x00020000; return cp; }  // NOACTIVATE, TOOLWINDOW, drop shadow
    }

    private float P(double v) { return (float)(v * s); }
    private RectangleF CloseRect { get { return new RectangleF(Width - P(34), P(8), P(26), P(26)); } }

    public void ShowItem(AlertItem a)
    {
        item = a;
        if (!IsHandleCreated) CreateHandle();
        s = Native.Dpi(Handle) / 96.0;
        Size = new Size((int)P(340), (int)P(98));
        Rectangle wa = Screen.PrimaryScreen.WorkingArea;
        Location = new Point(wa.Right - Width - (int)P(16), wa.Bottom - Height - (int)P(16));
        Region old = Region;
        using (GraphicsPath p = Draw.Round(0, 0, Width, Height, P(12))) Region = new Region(p);
        if (old != null) old.Dispose();
        if (!Visible) Show();
        Invalidate();
        hide.Stop(); hide.Start();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.Clear(Theme.Bg);
        if (item == null) return;
        Color acc = item.Red ? Theme.Red : Theme.Amber;
        using (SolidBrush b = new SolidBrush(acc)) g.FillRectangle(b, 0, 0, P(4), Height);
        using (Fonts f = new Fonts(s))
        {
            Draw.Text(g, item.Title, f.Title, Theme.Text, P(18), P(10), Width - P(60), P(24), 'L');
            Draw.Text(g, item.Value, f.Gauge, acc, P(18), P(34), Width - P(36), P(32), 'L');
            Draw.Text(g, item.Line, f.Muted, Theme.Muted, P(18), P(68), Width - P(36), P(20), 'L');
        }
        RectangleF c = CloseRect;
        if (hoverClose) Draw.FillRound(g, Theme.Hover, c.X, c.Y, c.Width, c.Height, P(6));
        using (Pen pn = Draw.Pen(Theme.Muted, P(1.5), true))
        {
            float cx = c.X + c.Width / 2, cy = c.Y + c.Height / 2, k = P(4.5);
            g.DrawLine(pn, cx - k, cy - k, cx + k, cy + k); g.DrawLine(pn, cx + k, cy - k, cx - k, cy + k);
        }
        using (Pen bp = new Pen(Theme.Border, 1f)) using (GraphicsPath p = Draw.Round(0.5, 0.5, Width - 1, Height - 1, P(12))) g.DrawPath(bp, p);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        bool h = CloseRect.Contains(e.Location);
        if (h != hoverClose) { hoverClose = h; Invalidate(); }
        hide.Stop(); hide.Start();                // reading it: keep it a little longer
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        Hide();
        if (!CloseRect.Contains(e.Location) && e.Button == MouseButtons.Left) open();   // a click on the text opens the dashboard
    }
}
