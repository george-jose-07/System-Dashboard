// MainForm.cs - the dashboard window, and Program (start-up, single instance).
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

public sealed class MainForm : Form
{
    private readonly Sampler sampler = new Sampler();
    private readonly NetMonitor net = new NetMonitor();
    private AlertEngine alerts;
    private readonly PaintState state = new PaintState();
    private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    private readonly EventWaitHandle showEvent;
    private Fonts fonts;
    private double scale = 1.0;
    private DeskWidget desk;
    private TaskbarBadge badge;
    private bool startHidden, exiting;
    private int ticks;

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "SystemDashboard";

    public MainForm(EventWaitHandle showEvent)
    {
        this.showEvent = showEvent;
        Text = "System Dashboard";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }
        Theme.Build();
        state.Expanded = AppSettings.Bool("Expanded");
        TopMost = AppSettings.Bool("AlwaysOnTop");
        // with the desktop widget on, start with only the widget (the dashboard opens with a click on it)
        startHidden = AppSettings.Bool("DesktopWidget") && AppSettings.Bool("DeskStartHidden");
        string tab0 = AppSettings.Str("ExpandedTab");
        state.Tab = tab0 == "Network" || tab0 == "About" ? tab0 : "System";
        if (state.Tab == "About") HwInfo.Start(false);
        string nv = AppSettings.Str("NetView").ToLowerInvariant();
        state.NetView = nv.StartsWith("wi") ? "Wi-Fi" : (nv == "dns" ? "DNS" : (nv == "speed" ? "Speed" : "Devices"));
        SettingsPage.StartsWithWindows = StartsWithWindows;
        sampler.Start();
        alerts = new AlertEngine(RestoreWindow);
        net.OutageEnded += delegate(TimeSpan dur, string cause) { if (IsHandleCreated) BeginInvoke((MethodInvoker)delegate { alerts.OutageEnded(dur, cause); }); };
        net.SpeedDone += delegate(SpeedResult r) { if (IsHandleCreated) BeginInvoke((MethodInvoker)delegate { OnSpeedDone(r); }); };
        net.Traffic = delegate { return sampler.Current; };
        Devices.NewDevice += delegate(Device v) { if (IsHandleCreated) BeginInvoke((MethodInvoker)delegate { alerts.NewDevice(v); }); };
        DnsCheck.Finished += delegate(System.Collections.Generic.List<DnsServer> l) { if (IsHandleCreated) BeginInvoke((MethodInvoker)delegate { alerts.DnsDone(l); }); };
        net.Start();
        timer.Interval = Math.Max(500, (int)AppSettings.Num("RefreshMs"));
        timer.Tick += delegate { OnTick(); };
    }

    protected override CreateParams CreateParams
    {
        get { CreateParams cp = base.CreateParams; cp.ClassStyle |= 0x00020000; return cp; }   // CS_DROPSHADOW
    }

    // starting hidden: the handle is created (so the widget can call back), but the window is not shown
    protected override void SetVisibleCore(bool value)
    {
        if (startHidden && !IsHandleCreated) { CreateHandle(); value = false; }
        base.SetVisibleCore(value);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyScale(Native.Dpi(Handle) / 96.0);
        PlaceWindow();
        timer.Start();
        Thread t = new Thread(WatchShowEvent); t.IsBackground = true; t.Start();
        if (AppSettings.Bool("DesktopWidget")) SetDesktopWidget(true);
        if (AppSettings.Bool("ShowTaskbarBadge")) SetBadge(true);
        startHidden = false;
        Log.Write("Started (exe), " + (state.Expanded ? "expanded" : "small") + " view, scale " + scale);
    }

    private double dpiScale = 1.0;

    // the screen's scale times Settings > Size (Small 0.85, Normal 1, Large 1.2, Extra large 1.4)
    private void ApplyScale(double dpi)
    {
        dpiScale = Math.Max(0.5, dpi);
        double u = AppSettings.Num("UiScale"); if (u < 0.8 || u > 1.5) u = 1.0;
        scale = dpiScale * u;
        Draw.S = scale;
        if (fonts != null) fonts.Dispose();
        fonts = new Fonts(scale);
        ApplySize();
    }

    // each view keeps its own size (dragged at the edges, stored in units of the UI scale like the PowerShell
    // version). The normal sizes are 380 x 206 (small) and 380 x 900 (expanded). The top-left corner stays where it
    // is when the view changes size, unless that would put part of the window off the screen: then it moves back in.
    private bool sizing;
    private void ApplySize()
    {
        Rectangle wa = Screen.FromPoint(new Point(Left + Width / 2, Top + Height / 2)).WorkingArea;
        Size min = WindowFit.Min(state.Expanded, scale), max = WindowFit.Max(state.Expanded, wa, scale);
        Size want = WindowFit.Normal(state.Expanded, AppSettings.Num(state.Expanded ? "SizeW" : "SizeCW"), AppSettings.Num(state.Expanded ? "SizeH" : "SizeCH"), scale, wa);
        sizing = true;
        MinimumSize = min;
        MaximumSize = max;
        Size = want;
        sizing = false;
        ClampToScreen();
        UpdateRegion();
    }

    // keeps the whole window inside the working area (the screen without the taskbar)
    private void ClampToScreen()
    {
        Rectangle wa = Screen.FromRectangle(Bounds).WorkingArea;
        Rectangle fit = WindowFit.Clamp(Bounds, wa);
        if (fit.Location != Location) Location = fit.Location;
    }

    private void UpdateRegion()
    {
        Region old = Region;   // a new region on every size change while dragging an edge: free the old one
        using (GraphicsPath p = Draw.Round(0, 0, Width, Height, Draw.P(12))) Region = new Region(p);
        if (old != null) old.Dispose();
        Invalidate();
    }

    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); if (!sizing && fonts != null) UpdateRegion(); }

    // after a move or a resize: remember the size and place, and snap to the nearest corner when that is on
    private Size sizeAtStart;
    private void EndMoveOrSize()
    {
        ClampToScreen();
        // only a real resize changes the remembered size (moving the window does not)
        if (Size != sizeAtStart)
        {
            AppSettings.Set(state.Expanded ? "SizeW" : "SizeCW", Math.Round(Width / scale));
            AppSettings.Set(state.Expanded ? "SizeH" : "SizeCH", Math.Round(Height / scale));
        }
        if (AppSettings.Bool("SnapToCorner"))
        {
            Rectangle wa = Screen.FromControl(this).WorkingArea;
            int m = (int)Draw.P(12);
            int tx = Left + Width / 2 < wa.Left + wa.Width / 2 ? wa.Left + m : wa.Right - Width - m;
            int ty = Top + Height / 2 < wa.Top + wa.Height / 2 ? wa.Top + m : wa.Bottom - Height - m;
            snapFrom = Location; snapTo = new Point(tx, ty); snapStep = 0;
            if (snapTimer == null) { snapTimer = new System.Windows.Forms.Timer(); snapTimer.Interval = 15; snapTimer.Tick += delegate { StepSnap(); }; }
            snapTimer.Start();
        }
        AppSettings.Set("PosX", (double)Left);
        AppSettings.Set("PosY", (double)Top);
    }

    private System.Windows.Forms.Timer snapTimer; private Point snapFrom, snapTo; private int snapStep;
    private void StepSnap()
    {
        snapStep++;
        double t = Math.Min(1.0, snapStep / 12.0), e = 1 - Math.Pow(1 - t, 3);
        Location = new Point((int)Math.Round(snapFrom.X + (snapTo.X - snapFrom.X) * e), (int)Math.Round(snapFrom.Y + (snapTo.Y - snapFrom.Y) * e));
        if (t >= 1.0) { snapTimer.Stop(); AppSettings.Set("PosX", (double)Left); AppSettings.Set("PosY", (double)Top); }
    }

    // ------------------------------------------------------------- click-through, full-screen, idle
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int i);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int i, int v);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO i);
    private bool autoHidden, clickThroughOn;

    // the mouse passes through the window; never while the Settings page is open (that is how you switch it off)
    private void ApplyClickThrough()
    {
        bool want = AppSettings.Bool("ClickThrough") && !state.SettingsOpen;
        if (want == clickThroughOn || !IsHandleCreated) return;
        clickThroughOn = want;
        Opacity = want ? 0.999 : 1.0;                       // makes the window layered
        int ex = GetWindowLong(Handle, -20);
        SetWindowLong(Handle, -20, want ? ex | 0x20 : ex & ~0x20);   // WS_EX_TRANSPARENT
        Log.Write("Click-through " + (want ? "on" : "off"));
    }

    private static double IdleMinutes()
    {
        LASTINPUTINFO li = new LASTINPUTINFO(); li.cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(LASTINPUTINFO));
        if (!GetLastInputInfo(ref li)) return 0;
        return ((uint)Environment.TickCount - li.dwTime) / 60000.0;
    }

    private void PlaceWindow()
    {
        int x = (int)AppSettings.Num("PosX"), y = (int)AppSettings.Num("PosY");
        Rectangle r = new Rectangle(x, y, Width, Height);
        bool onScreen = false;
        foreach (Screen sc in Screen.AllScreens) if (sc.WorkingArea.IntersectsWith(r)) onScreen = true;
        if (x < -99000 || !onScreen)
        {
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            x = wa.Right - Width - (int)Draw.P(24); y = wa.Top + (int)Draw.P(24);
        }
        Location = new Point(x, y);
        ClampToScreen();
    }

    private void OnTick()
    {
        ticks++;
        timer.Interval = Math.Max(500, (int)AppSettings.Num("RefreshMs"));
        // nobody at the PC: measure and draw less
        bool idle = AppSettings.Bool("PauseWhenIdle") && IdleMinutes() >= Math.Max(1, AppSettings.Num("IdleMinutes"));
        if (idle != sampler.Idle) { sampler.Idle = idle; Log.Write(idle ? "Idle: measuring every 5 seconds" : "Back from idle"); }
        if (idle) timer.Interval = 5000;
        // a full-screen program or game: step aside, and come back afterwards (without taking the focus)
        if (AppSettings.Bool("AutoHideFullscreen") && ticks % 2 == 0)
        {
            bool fs = TaskbarProbe.FullscreenApp() && !ContainsFocus;
            if (fs && Visible && !autoHidden) { autoHidden = true; Hide(); }
            else if (!fs && autoHidden) { autoHidden = false; ShowWindow(Handle, 4); }   // SW_SHOWNOACTIVATE
        }
        ApplyClickThrough();
        if (ticks % 3600 == 60) Cleanup.Run();   // a minute after start, then every hour
        if (ticks % 5 == 0 && AppSettings.Str("Theme") == "Auto" && Theme.Effective() != Theme.Applied)
        {
            Theme.Build(); Log.Write("Windows theme changed: now " + Theme.Applied);
            if (desk != null) desk.Refresh(false);
        }
        try { alerts.Evaluate(sampler.Current); } catch (Exception ex) { Log.Once("Alerts", ex); }
        // the Network panels: each check runs only while its panel is on screen (the device scan pings the whole network)
        if (Visible && WindowState != FormWindowState.Minimized && state.Expanded && !state.SettingsOpen && state.Tab == "Network" && !net.Current.Off)
        {
            NetState ns = net.Current;
            if (state.NetView == "Devices" && !Devices.Busy && (DateTime.Now - Devices.ScannedAt).TotalSeconds > 60 && ns.IpAddr != null) Devices.Scan(ns.IpAddr, ns.Mask);
            else if (state.NetView == "Wi-Fi" && !WifiScan.Busy && (DateTime.Now - WifiScan.At).TotalSeconds > 120) WifiScan.Start();
            else if (state.NetView == "DNS" && !DnsCheck.Busy && (DateTime.Now - DnsCheck.At).TotalMinutes > 5) DnsCheck.Start(ns.DnsServers, ns.Gateway);
        }
        if (Visible && WindowState != FormWindowState.Minimized && !idle) Invalidate();
    }

    // a test you started yourself always shows its result; automatic ones only raise the slow-internet alert
    private void OnSpeedDone(SpeedResult r)
    {
        alerts.SpeedDone(r);
        if (r.Source == "manual")
        {
            AlertItem a = new AlertItem();
            a.Title = r.Error == "" ? "Speed test" : "Speed test failed";
            a.Value = r.Error == "" ? Fmt.N(r.DownMbps, "0.0") + " Mbps" : "";
            a.Line = r.Error == "" ? "Upload " + Fmt.N(r.UpMbps, "0.0") + " Mbps" : r.Error;
            alerts.Show(a);
        }
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        state.Net = net.Current;
        Painter.Paint(e.Graphics, ClientSize.Width, ClientSize.Height, fonts, sampler.Current, state);
    }

    // ------------------------------------------------------------- mouse
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0084)   // WM_NCHITTEST: the title bar (outside the buttons) moves the window
        {
            Point p = PointToClient(new Point((short)(m.LParam.ToInt64() & 0xFFFF), (short)((m.LParam.ToInt64() >> 16) & 0xFFFF)));
            // the edges resize the window (the small view only in height up to a limit)
            int b = (int)Draw.P(6);
            bool l = p.X < b, r = p.X >= Width - b, t = p.Y < b, bo = p.Y >= Height - b;
            int hit = t && l ? 13 : t && r ? 14 : bo && l ? 16 : bo && r ? 17 : l ? 10 : r ? 11 : t ? 12 : bo ? 15 : 0;
            if (hit != 0) { m.Result = (IntPtr)hit; return; }
            if (p.Y >= 0 && p.Y < Draw.P(40) && HitAt(p) == "") { m.Result = (IntPtr)2; return; }   // HTCAPTION
        }
        if (m.Msg == 0x0216)   // WM_MOVING: the rectangle may not leave the working area of the screen the mouse is on
        {
            Native.RECT r = (Native.RECT)System.Runtime.InteropServices.Marshal.PtrToStructure(m.LParam, typeof(Native.RECT));
            Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            Rectangle fit = WindowFit.Clamp(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom), wa);
            r.Left = fit.Left; r.Top = fit.Top; r.Right = fit.Right; r.Bottom = fit.Bottom;
            System.Runtime.InteropServices.Marshal.StructureToPtr(r, m.LParam, false);
            m.Result = (IntPtr)1;
            return;
        }
        if (m.Msg == 0x0231) sizeAtStart = Size;   // WM_ENTERSIZEMOVE
        if (m.Msg == 0x0232) EndMoveOrSize();   // WM_EXITSIZEMOVE
        if (m.Msg == 0x02E0)   // WM_DPICHANGED: moved to a screen with another scale
        {
            ApplyScale((m.WParam.ToInt64() & 0xFFFF) / 96.0);
            if (desk != null) { SetDesktopWidget(false); SetDesktopWidget(true); }
            if (badge != null) { SetBadge(false); SetBadge(true); }
        }
        base.WndProc(ref m);
    }

    private string HitAt(Point p)
    {
        foreach (var kv in state.Hit) if (kv.Value.Contains(p)) return kv.Key;
        return "";
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        string h = HitAt(e.Location);
        if (h != state.Hover) { state.Hover = h; Invalidate(); }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        if (state.Hover != "") { state.Hover = ""; Invalidate(); }
        base.OnMouseLeave(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) { base.OnMouseUp(e); return; }   // everything is on the page and in Settings
        string h = HitAt(e.Location);
        if (h == "expand") { state.Expanded = !state.Expanded; AppSettings.Set("Expanded", state.Expanded); ApplySize(); }
        else if (h == "min") WindowState = FormWindowState.Minimized;
        else if (h == "close") CloseOrHide();
        else if (h == "settings")
        {
            if (!state.Expanded) { state.Expanded = true; AppSettings.Set("Expanded", true); ApplySize(); }
            state.SettingsOpen = !state.SettingsOpen; state.Scroll = 0; ApplyClickThrough(); Invalidate();
        }
        else if (h == "set_back") { state.SettingsOpen = false; state.Scroll = 0; ApplyClickThrough(); Invalidate(); }
        else if (h.StartsWith("set_")) { SettingsClick(h); Invalidate(); }
        else if (h == "ab_scan") { HwInfo.Start(true); Invalidate(); }
        else if (h == "ab_copy" && HwInfo.Data != null) { try { Clipboard.SetText(AboutPage.CopyText(sampler.Current)); state.CopiedUntil = DateTime.Now.AddSeconds(2); } catch (Exception ex) { Log.Once("Copy", ex); } Invalidate(); }
        else if (h.StartsWith("nv_") && h != "nv_scan" && h != "nv_wscan" && h != "nv_dns") { state.NetView = h.Substring(3); state.Scroll = 0; AppSettings.Set("NetView", state.NetView); Invalidate(); }
        else if (h == "nv_scan") { Devices.Scan(net.Current.IpAddr, net.Current.Mask); Invalidate(); }
        else if (h == "nv_wscan") { WifiScan.Start(); Invalidate(); }
        else if (h == "nv_dns") { DnsCheck.Start(net.Current.DnsServers, net.Current.Gateway); Invalidate(); }
        else if (h.StartsWith("pg_")) Pages.Open(h.Substring(3));
        else if (h.StartsWith("dev:")) NameDevice(h.Substring(4));
        else if (h.StartsWith("tab_")) { state.Tab = h.Substring(4); state.Scroll = 0; state.PageScroll = 0; AppSettings.Set("ExpandedTab", state.Tab); if (state.Tab == "About") HwInfo.Start(false); Invalidate(); }
        else if (h == "speed" && !net.Current.SpeedRunning) { net.RunSpeedTest("manual"); Invalidate(); }
        base.OnMouseUp(e);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (state.Expanded && (state.SettingsOpen || state.Tab == "About"))
        {
            state.Scroll = Math.Max(0, Math.Min(state.Scroll - e.Delta / 120f * Draw.P(48), Math.Max(0, state.ContentH - state.ViewH)));
            Invalidate();
        }
        else if (state.Expanded)
        {
            // System and Network pages scroll as a whole; a Network list under the pointer scrolls first
            float step = e.Delta / 120f * Draw.P(48);
            float listMax = Math.Max(0, state.ContentH - state.ViewH);
            bool list = state.Tab == "Network" && state.ListRect.Contains(e.Location) && listMax > 0
                && ((step > 0 && state.Scroll > 0) || (step < 0 && state.Scroll < listMax));
            if (list) state.Scroll = Math.Max(0, Math.Min(state.Scroll - step, listMax));
            else state.PageScroll = Math.Max(0, Math.Min(state.PageScroll - step, Math.Max(0, state.PageContentH - state.PageViewH)));
            Invalidate();
        }
        base.OnMouseWheel(e);
    }

    // ------------------------------------------------------------- the Settings page
    private System.Windows.Forms.Timer soundTimer;

    private void SettingsClick(string h)
    {
        int c = h.IndexOf(':'); string kind = c > 0 ? h.Substring(0, c) : h, arg = c > 0 ? h.Substring(c + 1) : "";
        if (kind == "set_tog")
        {
            if (arg == "_StartWithWindows") { SetStartWithWindows(!StartsWithWindows()); return; }
            bool v = !AppSettings.Bool(arg);
            if (arg == "DesktopWidget") { SetDesktopWidget(v); return; }
            if (arg == "ShowTaskbarBadge") { SetBadge(v); return; }
            AppSettings.Set(arg, v);
            Applied(arg);
        }
        else if (kind == "set_prev" || kind == "set_next")
        {
            foreach (SRow r in SettingsPage.Spec)
                if (r.Key == arg && r.T == "choice")
                {
                    AppSettings.Set(arg, SettingsPage.Step(r, kind == "set_next" ? 1 : -1));
                    Applied(arg);
                    if (arg == "AlertSound") { string m = AppSettings.Str(arg); if (m == "Soft") alerts.Play(0); else if (m == "Red louder") alerts.Play(1); }
                }
        }
        else if (kind == "set_th") { Theme.Set(arg); if (desk != null) desk.Refresh(false); }
        else if (kind == "set_act")
        {
            if (arg == "exit") ExitApp();
            else if (arg == "sound_test")
            {
                alerts.Play(0);
                if (soundTimer == null) { soundTimer = new System.Windows.Forms.Timer(); soundTimer.Interval = 900; soundTimer.Tick += delegate { soundTimer.Stop(); alerts.Play(1); }; }
                soundTimer.Stop(); soundTimer.Start();
            }
            else if (arg == "test_popup") alerts.Test();
            else if (arg == "speed_now") net.RunSpeedTest("manual");
            else if (arg == "desk_reset") { if (desk != null) desk.ResetPosition(); }
            else if (arg == "size_reset") { foreach (string k in new[] { "SizeW", "SizeH", "SizeCW", "SizeCH" }) AppSettings.Set(k, 0.0); ApplySize(); }
            else if (arg.StartsWith("page_")) Pages.Open(arg.Substring(5));
            else if (arg == "data_folder") { try { System.Diagnostics.Process.Start(Paths.DataDir); } catch (Exception) { } }
        }
    }

    // what a changed setting has to do right away
    private void Applied(string key)
    {
        if (key == "AlwaysOnTop") TopMost = AppSettings.Bool(key);
        else if (key == "DeskStyle" && desk != null) desk.Refresh(false);
        else if (key == "DeskClock" && desk != null) desk.Refresh(true);
        else if (key == "RefreshMs") timer.Interval = Math.Max(500, (int)AppSettings.Num(key));
        else if (key == "UiScale") { ApplyScale(dpiScale); if (desk != null) { SetDesktopWidget(false); SetDesktopWidget(true); } if (badge != null) { SetBadge(false); SetBadge(true); } }
        else if (key == "ClickThrough") ApplyClickThrough();
        else if (key == "AutoHideFullscreen" && autoHidden) { autoHidden = false; ShowWindow(Handle, 4); }
    }

    // click on a device: give it a name (an empty name goes back to the automatic one)
    private void NameDevice(string mac)
    {
        Device v = Devices.All().Find(delegate(Device x) { return x.Mac == mac; });
        if (v == null) return;
        using (Form dlg = new Form())
        {
            dlg.Text = "Name this device"; dlg.FormBorderStyle = FormBorderStyle.FixedDialog; dlg.MinimizeBox = false; dlg.MaximizeBox = false;
            dlg.StartPosition = FormStartPosition.CenterParent; dlg.ClientSize = new Size((int)Draw.P(340), (int)Draw.P(118)); dlg.ShowInTaskbar = false;
            Label l = new Label(); l.Text = v.Ip + "   " + v.Mac + (v.Guess != "" ? "   " + v.Guess : ""); l.SetBounds((int)Draw.P(12), (int)Draw.P(12), (int)Draw.P(316), (int)Draw.P(20));
            TextBox t = new TextBox(); t.Text = v.Name; t.SetBounds((int)Draw.P(12), (int)Draw.P(38), (int)Draw.P(316), (int)Draw.P(24));
            Button ok = new Button(); ok.Text = "Save"; ok.DialogResult = DialogResult.OK; ok.SetBounds((int)Draw.P(152), (int)Draw.P(78), (int)Draw.P(84), (int)Draw.P(28));
            Button no = new Button(); no.Text = "Cancel"; no.DialogResult = DialogResult.Cancel; no.SetBounds((int)Draw.P(244), (int)Draw.P(78), (int)Draw.P(84), (int)Draw.P(28));
            dlg.Controls.AddRange(new Control[] { l, t, ok, no }); dlg.AcceptButton = ok; dlg.CancelButton = no;
            if (dlg.ShowDialog(this) == DialogResult.OK) { Devices.Rename(mac, t.Text); Invalidate(); }
        }
    }

    private void CloseOrHide()
    {
        if (((desk != null && desk.Shown) || (badge != null && badge.Shown)) && AppSettings.Bool("CloseToBackground")) { Hide(); Log.Write("Hidden to the background (the desktop widget brings it back)"); }
        else ExitApp();
    }

    // ------------------------------------------------------------- start with Windows
    private static bool StartsWithWindows()
    {
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue(RunName) != null;
    }

    private static void SetStartWithWindows(bool on)
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) k.SetValue(RunName, "\"" + Application.ExecutablePath + "\"");
                else k.DeleteValue(RunName, false);
            }
            Log.Write("Start with Windows: " + on);
        }
        catch (Exception ex) { Log.Write("Start with Windows could not be changed: " + ex.Message, "WARN"); }
    }

    // ------------------------------------------------------------- desktop widget
    private void SetDesktopWidget(bool on)
    {
        if (on)
        {
            if (desk == null)
            {
                desk = new DeskWidget(delegate { return sampler.Current; }, RestoreWindow,
                    delegate { BeginInvoke((MethodInvoker)delegate { SetDesktopWidget(false); }); });
                try { desk.Show(scale); }
                catch (Exception ex) { Log.Write("Desktop widget could not start: " + ex.Message, "ERROR"); desk.Dispose(); desk = null; on = false; }
            }
        }
        else if (desk != null) { desk.Dispose(); desk = null; Log.Write("Desktop widget closed"); }
        if (AppSettings.Bool("DesktopWidget") != on) AppSettings.Set("DesktopWidget", on);
        if (!on && !Visible && (badge == null || !badge.Shown)) RestoreWindow();      // never leave the app with nothing on screen
    }

    // ------------------------------------------------------------- taskbar mini widget
    private void SetBadge(bool on)
    {
        if (on && badge == null)
        {
            badge = new TaskbarBadge(delegate { return sampler.Current; }, delegate { return net.Current; },
                delegate { return Visible && WindowState != FormWindowState.Minimized; },
                ToggleFromBadge,
                delegate { RestoreWindow(); if (!state.Expanded) { state.Expanded = true; AppSettings.Set("Expanded", true); ApplySize(); } state.SettingsOpen = true; state.Scroll = 0; Invalidate(); },
                delegate { net.RunSpeedTest("manual"); },
                delegate { SetDesktopWidget(!AppSettings.Bool("DesktopWidget")); },
                ExitApp);
            try { badge.Show(scale); }
            catch (Exception ex) { Log.Write("Taskbar mini widget could not start: " + ex.Message, "ERROR"); badge.Dispose(); badge = null; on = false; }
        }
        else if (!on && badge != null) { badge.Dispose(); badge = null; Log.Write("Taskbar mini widget closed"); }
        if (AppSettings.Bool("ShowTaskbarBadge") != on) AppSettings.Set("ShowTaskbarBadge", on);
        if (!on && !Visible && (desk == null || !desk.Shown)) RestoreWindow();
    }

    // a click on the mini widget: open it, bring it forward when it is behind other programs, or minimize it
    private void ToggleFromBadge()
    {
        if (!Visible || WindowState == FormWindowState.Minimized) { RestoreWindow(); return; }
        if (Form.ActiveForm == this) WindowState = FormWindowState.Minimized;
        else RestoreWindow();
    }

    // ------------------------------------------------------------- show / exit
    private void WatchShowEvent()
    {
        while (!exiting)
        {
            try { if (showEvent.WaitOne(1000) && !exiting) BeginInvoke((MethodInvoker)RestoreWindow); }
            catch (Exception) { return; }
        }
    }

    private void RestoreWindow()
    {
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        Invalidate();
    }

    private void ExitApp()
    {
        exiting = true;
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing && !exiting) { e.Cancel = true; CloseOrHide(); return; }
        exiting = true;
        timer.Stop();
        sampler.Stop();
        net.Stop();
        Usage.Save();
        if (alerts != null) alerts.Dispose();
        if (desk != null) { desk.Dispose(); desk = null; }
        if (badge != null) { badge.Dispose(); badge = null; }
        if (WindowState == FormWindowState.Normal) { AppSettings.Set("PosX", (double)Left); AppSettings.Set("PosY", (double)Top); }
        Log.Write("Exited (exe)");
        base.OnFormClosing(e);
    }
}

// the window size and screen rules, kept apart from the window so they can be tested
public static class WindowFit
{
    public const int NormalW = 380, SmallH = 206, ExpandedH = 900, SmallMaxH = 346, MinW = 360, ExpandedMinH = 400;

    public static Size Min(bool expanded, double scale) { return new Size((int)(MinW * scale), (int)((expanded ? ExpandedMinH : SmallH) * scale)); }

    // A maximum of 0 in one direction does NOT mean "no limit" to Windows: it squeezes the window to its narrowest.
    // So the small view gets the screen's width as its maximum, and the expanded view no maximum at all.
    public static Size Max(bool expanded, Rectangle wa, double scale)
    {
        if (expanded) return Size.Empty;
        return new Size(Math.Max(wa.Width, (int)(MinW * scale)), (int)(SmallMaxH * scale));
    }

    // the size to use: the remembered one, or the normal one when nothing (or something unusable) was saved
    public static Size Normal(bool expanded, double savedW, double savedH, double scale, Rectangle wa)
    {
        double lw = savedW < MinW ? NormalW : savedW;
        double lh = expanded ? (savedH < ExpandedMinH ? ExpandedH : savedH) : (savedH < SmallH ? SmallH : Math.Min(savedH, SmallMaxH));
        int w = Math.Min((int)(lw * scale), wa.Width), h = Math.Min((int)(lh * scale), wa.Height);
        return new Size(Math.Max(w, 1), Math.Max(h, 1));
    }

    // moves the rectangle (never resizes it) so that it lies inside the working area
    public static Rectangle Clamp(Rectangle r, Rectangle wa)
    {
        int x = Math.Max(wa.Left, Math.Min(r.Left, wa.Right - r.Width));
        int y = Math.Max(wa.Top, Math.Min(r.Top, wa.Bottom - r.Height));
        return new Rectangle(x, y, r.Width, r.Height);
    }
}

public static class Program
{
    [STAThread]
    public static void Main()
    {
        bool created;
        Mutex mutex = new Mutex(true, @"Local\SystemDashboardWidget_v1", out created);   // the same lock as the PowerShell version
        if (!created)
        {
            try { using (EventWaitHandle ev = EventWaitHandle.OpenExisting(@"Local\SystemDashboardShow")) ev.Set(); } catch (Exception) { }
            return;
        }
        Paths.Init();
        AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e) { Log.Write("Unhandled: " + e.ExceptionObject, "ERROR"); };
        Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e) { Log.Write("UI error: " + e.Exception, "ERROR"); };
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        AppSettings.Load();
        using (EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\SystemDashboardShow"))
        using (MainForm f = new MainForm(show))
            Application.Run(f);
        GC.KeepAlive(mutex);
    }
}
