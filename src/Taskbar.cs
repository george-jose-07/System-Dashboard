// Taskbar.cs - the taskbar mini widget (status dot, CPU, RAM) and its hover card. Settings: ShowTaskbarBadge,
// BadgeSide (Left = between the Widgets and Start buttons when there is room, Right = next to the clock area).
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

// a see-through, always-on-top window that never takes the focus and has no taskbar button
public class LayeredTopForm : Form
{
    [StructLayout(LayoutKind.Sequential)] private struct PT { public int x, y; }
    [StructLayout(LayoutKind.Sequential)] private struct SZ { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct BLEND { public byte Op, Flags, Alpha, Format; }
    [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref PT pDst, ref SZ size, IntPtr src, ref PT pSrc, int key, ref BLEND b, int flags);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr o);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr h, uint cmd);
    private delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint evMin, uint evMax, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    private WinEventProc hookProc;      // kept in a field so it is not garbage-collected while Windows calls it
    private IntPtr hook = IntPtr.Zero;

    public LayeredTopForm() { FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; TopMost = true; }
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {
        get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x00000080 | 0x00080000 | 0x00000008; return cp; }   // NOACTIVATE, TOOLWINDOW, LAYERED, TOPMOST
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0021) { m.Result = new IntPtr(3); return; }   // WM_MOUSEACTIVATE: MA_NOACTIVATE
        base.WndProc(ref m);
    }

    // the taskbar can cover it after it is clicked: put it on top again (without taking the focus)
    public void Raise() { if (IsHandleCreated) SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); }

    // cheap check: act only when another window (the taskbar itself, the Start menu) has come in front of this one
    public void RaiseIfBuried() { if (IsHandleCreated && GetWindow(Handle, 3) != IntPtr.Zero) Raise(); }   // GW_HWNDPREV

    // Windows tells us whenever another window becomes the active one (a click on the taskbar, the Start menu, a
    // flyout, an app): put the widget back on top at that moment, not up to a couple of seconds later
    public void WatchForeground()
    {
        if (hook != IntPtr.Zero) return;
        hookProc = delegate(IntPtr h, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time) { try { RaiseIfBuried(); } catch (Exception) { } };
        hook = SetWinEventHook(0x0003, 0x0003, IntPtr.Zero, hookProc, 0, 0, 0);   // EVENT_SYSTEM_FOREGROUND
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        if (hook != IntPtr.Zero) { UnhookWinEvent(hook); hook = IntPtr.Zero; }
        base.OnHandleDestroyed(e);
    }

    public void SetBitmap(Bitmap bmp, int x, int y)
    {
        if (!IsHandleCreated) return;
        IntPtr sdc = GetDC(IntPtr.Zero), mdc = CreateCompatibleDC(sdc), hb = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            hb = bmp.GetHbitmap(Color.FromArgb(0)); old = SelectObject(mdc, hb);
            SZ s; s.cx = bmp.Width; s.cy = bmp.Height; PT src = new PT(); PT dst; dst.x = x; dst.y = y;
            BLEND b; b.Op = 0; b.Flags = 0; b.Alpha = 255; b.Format = 1;
            UpdateLayeredWindow(Handle, sdc, ref dst, ref s, mdc, ref src, 0, ref b, 2);
        }
        finally { ReleaseDC(IntPtr.Zero, sdc); if (hb != IntPtr.Zero) { SelectObject(mdc, old); DeleteObject(hb); } DeleteDC(mdc); }
    }
}

public static class TaskbarProbe
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string c, string t);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string t);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out Native.RECT r);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder sb, int n);

    private static readonly object gate = new object();
    public static Rectangle Bar, Tray, Start, Widgets, ScreenBounds;     // screen pixels; Empty when not found
    private static volatile bool busy;
    public static DateTime At = DateTime.MinValue;

    private static Rectangle Rect(IntPtr h) { Native.RECT r; return h != IntPtr.Zero && GetWindowRect(h, out r) ? Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom) : Rectangle.Empty; }

    // window rectangles are quick; the Start and Widgets buttons need UI Automation, done on a background thread
    public static void Refresh()
    {
        IntPtr tb = FindWindow("Shell_TrayWnd", null);
        lock (gate) { Bar = Rect(tb); Tray = Rect(FindWindowEx(tb, IntPtr.Zero, "TrayNotifyWnd", null)); ScreenBounds = Bar.IsEmpty ? Rectangle.Empty : Screen.FromRectangle(Bar).Bounds; }
        if (busy || tb == IntPtr.Zero) return;
        busy = true;
        Thread t = new Thread(delegate()
        {
            try
            {
                AutomationElement bar = AutomationElement.FromHandle(tb);
                Rectangle s = Find(bar, "StartButton"), w = Find(bar, "WidgetsButton");
                lock (gate) { Start = s; Widgets = w; }
            }
            catch (Exception ex) { Log.Once("Taskbar buttons", ex); }
            finally { busy = false; At = DateTime.Now; }
        });
        t.IsBackground = true; t.SetApartmentState(ApartmentState.MTA); t.Start();
    }

    private static Rectangle Find(AutomationElement root, string id)
    {
        AutomationElement e = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id));
        if (e == null) return Rectangle.Empty;
        System.Windows.Rect r = e.Current.BoundingRectangle;
        return r.IsEmpty ? Rectangle.Empty : new Rectangle((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height);
    }

    // where the widget of size w x h goes
    public static Point Place(int w, int h, string side, int gap)
    {
        Rectangle bar, tray, start, wid;
        lock (gate) { bar = Bar; tray = Tray; start = Start; wid = Widgets; }
        if (bar.IsEmpty) { Rectangle wa = Screen.PrimaryScreen.Bounds; return new Point(wa.Right - w - 200, wa.Bottom - h - 4); }
        if (bar.Width < bar.Height)
        {
            // a taskbar on the left or right edge is narrower than the widget: let it reach into the screen, never off it
            Rectangle sc = ScreenBounds.IsEmpty ? bar : ScreenBounds;
            int vx = w <= bar.Width ? bar.Left + (bar.Width - w) / 2 : (bar.Left <= sc.Left ? bar.Left + 2 : bar.Right - w - 2);
            return new Point(vx, (tray.IsEmpty ? bar.Bottom - 200 : tray.Top) - h - gap);
        }
        int y = bar.Top + (bar.Height - h) / 2;
        if (side == "Left" && !start.IsEmpty)
        {
            int left = wid.IsEmpty || wid.Left > start.Left ? bar.Left + gap : wid.Right + gap;
            if (start.Left - left >= w + gap) return new Point(left, y);
        }
        int right = tray.IsEmpty ? bar.Right - 260 : tray.Left;
        return new Point(right - w - gap, y);
    }

    // a program or game covers the whole screen: hide the widget (and do not draw)
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);

    // true while a full-screen game or video, or a presentation, is running. Windows answers this itself (the same
    // answer it uses to hold back notifications), so a maximized window or an auto-hidden taskbar is not mistaken for it.
    public static bool FullscreenApp()
    {
        try
        {
            int st;
            if (SHQueryUserNotificationState(out st) == 0) return st == 2 || st == 3 || st == 4;   // busy / Direct3D full screen / presentation
        }
        catch (Exception) { }
        return FullscreenByShape();
    }

    private static bool FullscreenByShape()
    {
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;
        StringBuilder sb = new StringBuilder(64); GetClassName(fg, sb, 64);
        string c = sb.ToString();
        if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd") return false;
        Rectangle r = Rect(fg), s = Screen.FromHandle(fg).Bounds;
        return r.Left <= s.Left && r.Top <= s.Top && r.Right >= s.Right && r.Bottom >= s.Bottom;
    }

    public static bool TaskbarLight()
    {
        try { object v = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0); return v is int && (int)v == 1; }
        catch (Exception) { return false; }
    }
}

public sealed class TaskbarBadge : IDisposable
{
    private readonly Func<Snapshot> data; private readonly Func<NetState> netData;
    private readonly Action toggle, openSettings, speedTest, toggleDesk, exit;
    private readonly Func<bool> dashboardOnScreen;
    private LayeredTopForm form;
    private HoverCard card;
    private System.Windows.Forms.Timer tick, hoverTimer, raiseTimer;
    private ContextMenuStrip menu;
    private double scale = 1; private bool hover; private int ticks;

    public TaskbarBadge(Func<Snapshot> data, Func<NetState> netData, Func<bool> dashboardOnScreen, Action toggle, Action openSettings, Action speedTest, Action toggleDesk, Action exit)
    {
        this.data = data; this.netData = netData; this.dashboardOnScreen = dashboardOnScreen; this.toggle = toggle;
        this.openSettings = openSettings; this.speedTest = speedTest; this.toggleDesk = toggleDesk; this.exit = exit;
    }

    public bool Shown { get { return form != null && !form.IsDisposed && form.Visible; } }
    private float P(double v) { return (float)(v * scale); }

    public void Show(double s)
    {
        if (form != null) return;
        scale = s;
        form = new LayeredTopForm();
        form.MouseUp += delegate(object o, MouseEventArgs e) { HideCard(); if (e.Button == MouseButtons.Right) ShowMenu(); else if (e.Button == MouseButtons.Left) toggle(); };
        form.MouseEnter += delegate { hover = true; Repaint(); hoverTimer.Stop(); hoverTimer.Start(); };
        form.MouseLeave += delegate { hover = false; hoverTimer.Stop(); Repaint(); HideCard(); };
        TaskbarProbe.Refresh();
        form.Size = new Size((int)P(104), (int)P(44));
        form.Show();
        form.Raise();
        form.WatchForeground();
        raiseTimer = new System.Windows.Forms.Timer(); raiseTimer.Interval = 250;       // a cheap check, four times a second
        raiseTimer.Tick += delegate { if (form != null && form.Visible) form.RaiseIfBuried(); };
        raiseTimer.Start();
        hoverTimer = new System.Windows.Forms.Timer(); hoverTimer.Interval = 450;
        hoverTimer.Tick += delegate { hoverTimer.Stop(); if (hover && !dashboardOnScreen()) ShowCard(); };
        tick = new System.Windows.Forms.Timer(); tick.Interval = 1000; tick.Tick += delegate { Tick(); };
        tick.Start();
        Tick();
        Log.Write("Taskbar mini widget shown");
    }

    private void Tick()
    {
        if (form == null) return;
        ticks++;
        // the taskbar's buttons move (Windows 11 centres the icons, so Start shifts as programs open): measure again often
        if (ticks % 5 == 1) TaskbarProbe.Refresh();
        if (TaskbarProbe.FullscreenApp()) { if (form.Visible) form.Hide(); HideCard(); return; }
        if (!form.Visible) { form.Show(); form.Raise(); }
        form.RaiseIfBuried();
        Repaint();
        if (card != null && card.Visible) card.Refresh2(data(), netData());
    }

    private void Repaint()
    {
        if (form == null || !form.Visible) return;
        int w = (int)P(104), h = (int)P(44);
        Point at = TaskbarProbe.Place(w, h, AppSettings.Str("BadgeSide") == "Right" ? "Right" : "Left", (int)P(8));
        using (Bitmap b = Render(w, h)) form.SetBitmap(b, at.X, at.Y);
        form.Bounds = new Rectangle(at, new Size(w, h));
    }

    private Bitmap Render(int w, int h)
    {
        Snapshot d = data() ?? new Snapshot(); NetState n = netData();
        bool light = TaskbarProbe.TaskbarLight();
        Color ink = light ? Color.FromArgb(28, 32, 40) : Color.FromArgb(240, 244, 250), dim = light ? Color.FromArgb(90, 98, 110) : Color.FromArgb(160, 172, 188);
        Bitmap b = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(b))
        using (Fonts f = new Fonts(scale))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.Clear(Color.Transparent);
            using (GraphicsPath p = Draw.Round(0, 0, w, h, P(6)))
            using (SolidBrush bg = new SolidBrush(hover ? (light ? Color.FromArgb(40, 0, 0, 0) : Color.FromArgb(34, 255, 255, 255)) : Color.FromArgb(1, 0, 0, 0)))
                g.FillPath(bg, p);
            string lvl, txt; Health.Line(d, out lvl, out txt);
            bool down = n != null && (n.InOutage || (n.LinkUp && !n.InetOk));
            if (down) lvl = "bad";
            Color dc = lvl == "bad" ? Color.FromArgb(232, 72, 72) : (lvl == "warn" ? Color.FromArgb(230, 160, 40) : Color.FromArgb(70, 190, 130));
            float dd = P(7);
            if (lvl != "ok") using (SolidBrush halo = new SolidBrush(Color.FromArgb(70, dc))) g.FillEllipse(halo, P(8) - dd / 2, h / 2f - dd, dd * 2, dd * 2);
            using (SolidBrush db = new SolidBrush(dc)) g.FillEllipse(db, P(8), h / 2f - dd / 2, dd, dd);
            Line(g, f, w, P(4), "CPU", d.Cpu, ink, dim, false);
            if (down) Line(g, f, w, P(23), "NET", -2, ink, dim, true);
            else Line(g, f, w, P(23), "RAM", d.MemPct, ink, dim, false);
        }
        return b;
    }

    private void Line(Graphics g, Fonts f, int w, float y, string label, double v, Color ink, Color dim, bool down)
    {
        float x = P(22), lw = w - x - P(6);
        Draw.Text(g, label, f.Muted, dim, x, y, P(30), P(14), 'L');
        Color vc = down ? Color.FromArgb(232, 72, 72) : (v > 85 ? Color.FromArgb(232, 72, 72) : (v >= 60 ? Color.FromArgb(230, 160, 40) : ink));
        Draw.Text(g, down ? "down" : Fmt.N(v, "0") + "%", f.Num, vc, x, y - P(1), lw, P(16), 'R');
        if (!down)
        {
            using (SolidBrush tb = new SolidBrush(Color.FromArgb(50, dim))) g.FillRectangle(tb, x, y + P(15), lw, Math.Max(1f, P(1.5)));
            using (SolidBrush vb = new SolidBrush(vc)) g.FillRectangle(vb, x, y + P(15), (float)(lw * Math.Min(100, Math.Max(0, v)) / 100), Math.Max(1f, P(1.5)));
        }
    }

    private void ShowMenu()
    {
        if (menu != null) menu.Dispose();
        menu = new ContextMenuStrip();
        menu.Items.Add("Open dashboard", null, delegate { toggle(); });
        menu.Items.Add("Settings", null, delegate { openSettings(); });
        menu.Items.Add("Run speed test", null, delegate { speedTest(); });
        ToolStripMenuItem dw = new ToolStripMenuItem("Desktop widget"); dw.Checked = AppSettings.Bool("DesktopWidget");
        dw.Click += delegate { toggleDesk(); };
        menu.Items.Add(dw);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, delegate { exit(); });
        menu.Show(Cursor.Position);
    }

    private void ShowCard()
    {
        if (card == null || card.IsDisposed) card = new HoverCard();
        card.ShowAt(form.Bounds, scale, data(), netData());
    }

    private void HideCard() { if (card != null && card.Visible) card.Hide(); }

    public void Dispose()
    {
        foreach (System.Windows.Forms.Timer t in new[] { tick, hoverTimer, raiseTimer }) if (t != null) { t.Stop(); t.Dispose(); }
        if (menu != null) menu.Dispose();
        if (card != null) card.Dispose();
        if (form != null) { form.Close(); form.Dispose(); }
        form = null; card = null; menu = null;
    }
}

// the card shown above the mini widget while the mouse rests on it
public sealed class HoverCard : Form
{
    private Snapshot d; private NetState n; private double s = 1;
    public HoverCard()
    {
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; TopMost = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
    }
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {
        get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x00000080 | 0x00000020; cp.ClassStyle |= 0x00020000; return cp; }  // NOACTIVATE, TOOLWINDOW, TRANSPARENT (mouse passes through), shadow
    }
    private float P(double v) { return (float)(v * s); }

    public void ShowAt(Rectangle anchor, double scale, Snapshot data, NetState net)
    {
        s = scale; d = data ?? new Snapshot(); n = net;
        Size = new Size((int)P(272), (int)P(214));
        Rectangle wa = Screen.FromRectangle(anchor).Bounds;
        int x = Math.Max(wa.Left + 4, Math.Min(anchor.Left + anchor.Width / 2 - Width / 2, wa.Right - Width - 4));
        int y = anchor.Top - Height - (int)P(8);
        if (y < wa.Top) y = anchor.Bottom + (int)P(8);              // taskbar at the top
        Location = new Point(x, y);
        Region old = Region;
        using (GraphicsPath p = Draw.Round(0, 0, Width, Height, P(10))) Region = new Region(p);
        if (old != null) old.Dispose();
        if (!Visible) Show();
        Invalidate();
    }

    public void Refresh2(Snapshot data, NetState net) { d = data ?? d; n = net; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e) { PaintCard(e.Graphics, Width, Height, s, d, n); }

    public static void PaintCard(Graphics g, int Width, int Height, double s, Snapshot d, NetState n)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.Clear(Theme.Bg);
        if (d == null) return;
        double old = Draw.S; Draw.S = s;
        using (Fonts f = new Fonts(s))
        {
            string lvl, txt; Health.Line(d, out lvl, out txt);
            using (SolidBrush b = new SolidBrush(Theme.Health(lvl))) g.FillEllipse(b, Draw.P(12), Draw.P(16), Draw.P(7), Draw.P(7));
            Draw.Text(g, txt, f.PanelTitle, Theme.Text, Draw.P(26), Draw.P(8), Width - Draw.P(36), Draw.P(22), 'L');
            string[] lab = { "CPU", "GPU", "RAM", "Disk" }; double[] val = { d.Cpu, d.Gpu, d.MemPct, d.DiskPct };
            for (int i = 0; i < 4; i++)
            {
                float y = Draw.P(36) + i * Draw.P(22);
                Draw.Text(g, lab[i], f.Chip, Theme.Muted, Draw.P(12), y, Draw.P(40), Draw.P(16), 'L');
                bool na = val[i] < 0;
                Draw.Text(g, na ? "n/a" : Fmt.N(val[i], "0") + "%", f.Num, na ? Theme.Muted : Theme.Value(val[i]), Width - Draw.P(58), y, Draw.P(46), Draw.P(16), 'R');
                Draw.Pill(g, Theme.Track, Draw.P(52), y + Draw.P(6), Width - Draw.P(116), Draw.P(4));
                if (!na && val[i] > 0.4) Draw.Pill(g, Theme.Load(val[i]), Draw.P(52), y + Draw.P(6), Math.Max(Draw.P(4), (Width - Draw.P(116)) * Math.Min(100, val[i]) / 100.0), Draw.P(4));
            }
            float ny = Draw.P(128);
            Draw.Hair(g, Draw.P(12), ny, Width - Draw.P(12));
            string conn = n == null || !n.LinkUp ? "Not connected" : (n.AdapterType == "Wi-Fi" ? (n.Ssid != "" ? n.Ssid : "Wi-Fi") + (n.Signal >= 0 ? "   signal " + n.Signal + "%" : "") : n.AdapterType + (n.LinkMbps > 0 ? "   " + (n.LinkMbps >= 1000 ? Fmt.N(n.LinkMbps / 1000.0, "0.#") + " Gbps" : n.LinkMbps + " Mbps") : ""));
            Draw.Text(g, conn, f.Chip, Theme.Text, Draw.P(12), ny + Draw.P(4), Width - Draw.P(24), Draw.P(18), 'L');
            Draw.Text(g, "\u2193 " + Fmt.Speed(d.Down) + "     \u2191 " + Fmt.Speed(d.Up), f.Chip, Theme.Text, Draw.P(12), ny + Draw.P(22), Width - Draw.P(24), Draw.P(18), 'L');
            if (n != null)
            {
                string r = "router " + (n.RouterMs >= 0 ? Fmt.N(n.RouterMs, "0") + " ms" : "no answer"), i2 = "internet " + (n.InetMs >= 0 ? Fmt.N(n.InetMs, "0") + " ms" : "no answer");
                Draw.Text(g, r, f.Muted, n.RouterOk || !n.LinkUp ? Theme.Muted : Theme.Red, Draw.P(12), ny + Draw.P(40), Draw.P(120), Draw.P(16), 'L');
                Draw.Text(g, i2, f.Muted, n.InetOk ? Theme.Muted : Theme.Red, Draw.P(120), ny + Draw.P(40), Width - Draw.P(132), Draw.P(16), 'L');
                SpeedResult sr = n.LastSpeed;
                Draw.Text(g, sr != null && sr.DownMbps >= 0 ? "last speed test " + Fmt.N(sr.DownMbps, "0.0") + " Mbps, " + sr.At.ToString("t") : "no speed test yet", f.Muted, Theme.Muted, Draw.P(12), ny + Draw.P(58), Width - Draw.P(24), Draw.P(16), 'L');
            }
        }
        Draw.S = old;
        using (Pen bp = new Pen(Theme.Border, 1f)) using (GraphicsPath p = Draw.Round(0.5, 0.5, Width - 1, Height - 1, Draw.P(10))) g.DrawPath(bp, p);
    }
}
