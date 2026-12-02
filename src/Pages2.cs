// Pages2.cs - the Settings page and the About tab. Both scroll with the mouse wheel; only visible rows can be clicked.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text;

public sealed class SRow
{
    public string T, Text, Key, Id, Btn;   // T: section, toggle, choice, theme, action, exit
    public object[] V; public string[] L; public string[] Dep;
    public SRow(string t, string text) { T = t; Text = text; }
}

public static class SettingsPage
{
    private static float P(double v) { return Draw.P(v); }

    private static SRow Sec(string t) { return new SRow("section", t); }
    private static SRow Tog(string t, string k, params string[] dep) { SRow r = new SRow("toggle", t); r.Key = k; r.Dep = dep; return r; }
    private static SRow Ch(string t, string k, object[] v, string[] l, params string[] dep) { SRow r = new SRow("choice", t); r.Key = k; r.V = v; r.L = l; r.Dep = dep; return r; }
    private static SRow Act(string t, string id, string btn, params string[] dep) { SRow r = new SRow("action", t); r.Id = id; r.Btn = btn; r.Dep = dep; return r; }
    private static object[] D(params double[] v) { object[] o = new object[v.Length]; for (int i = 0; i < v.Length; i++) o[i] = v[i]; return o; }

    public static readonly List<SRow> Spec = new List<SRow>
    {
        Sec("Appearance"),
        new SRow("theme", "Background colour"),
        Ch("Size", "UiScale", D(0.85, 1.0, 1.2, 1.4), new[] { "Small", "Normal", "Large", "Extra large" }),
        Ch("Refresh rate", "RefreshMs", D(500, 1000, 2000, 5000), new[] { "0.5 s", "1 s", "2 s", "5 s" }),
        Tog("GPU temperature and power (NVIDIA)", "GpuDetails"),
        Sec("Alerts"),
        Tog("Alerts enabled", "AlertsEnabled"),
        Tog("Show alert popups", "AlertPopups", "AlertsEnabled"),
        Ch("Popup sound", "AlertSound", new object[] { "Off", "Soft", "Red louder" }, new[] { "Off", "Soft", "Red louder" }, "AlertsEnabled", "AlertPopups"),
        Act("Hear the sounds", "sound_test", "Play"),
        Tog("High CPU usage", "AlertCpu", "AlertsEnabled"),
        Tog("High GPU usage", "AlertGpu", "AlertsEnabled"),
        Tog("High memory (RAM) usage", "AlertRam", "AlertsEnabled"),
        Tog("Low disk space", "AlertDisk", "AlertsEnabled"),
        Tog("Low battery", "AlertBattery", "AlertsEnabled"),
        Tog("Internet is back after an outage", "AlertOutage", "AlertsEnabled"),
        Tog("Slow internet", "AlertSpeed", "AlertsEnabled"),
        Tog("New device on the network", "DeviceAlerts", "AlertsEnabled"),
        Tog("DNS not answering", "AlertDns", "AlertsEnabled"),
        Tog("Monthly data limit (80% and 100%)", "AlertData", "AlertsEnabled"),
        Ch("CPU threshold", "CpuThreshold", D(70, 80, 85, 90, 95), new[] { "70%", "80%", "85%", "90%", "95%" }, "AlertsEnabled"),
        Ch("GPU threshold", "GpuThreshold", D(70, 80, 85, 90, 95), new[] { "70%", "80%", "85%", "90%", "95%" }, "AlertsEnabled"),
        Ch("RAM threshold", "MemThreshold", D(70, 80, 85, 90, 95), new[] { "70%", "80%", "85%", "90%", "95%" }, "AlertsEnabled"),
        Ch("Sustained for", "SustainedSec", D(5, 10, 30, 60), new[] { "5 s", "10 s", "30 s", "1 min" }, "AlertsEnabled"),
        Ch("Cooldown per metric", "CooldownSec", D(60, 120, 300, 600), new[] { "1 min", "2 min", "5 min", "10 min" }, "AlertsEnabled"),
        Ch("Low disk space below", "DiskFreePct", D(5, 10, 15, 20), new[] { "5%", "10%", "15%", "20%" }, "AlertsEnabled"),
        Ch("Low battery at", "BatteryLowPct", D(10, 15, 20, 30), new[] { "10%", "15%", "20%", "30%" }, "AlertsEnabled"),
        Ch("Slow internet below", "SlowLimit", D(5, 10, 25, 50, 100), new[] { "5 Mbps", "10 Mbps", "25 Mbps", "50 Mbps", "100 Mbps" }, "AlertsEnabled"),
        Act("Show a test popup", "test_popup", "Show"),
        Sec("Network"),
        Tog("Network monitoring", "WifiEnabled"),
        Tog("Automatic speed test (every 30 min)", "AutoSpeedTest", "WifiEnabled"),
        Act("Run a speed test now", "speed_now", "Run"),
        Ch("Monthly data limit", "DataLimitGB", D(0, 50, 100, 200, 500, 1000), new[] { "Off", "50 GB", "100 GB", "200 GB", "500 GB", "1 TB" }),
        Ch("Data period starts on day", "DataResetDay", D(1, 5, 10, 15, 20, 25), new[] { "1", "5", "10", "15", "20", "25" }),
        Sec("Desktop widget"),
        Tog("Desktop widget", "DesktopWidget"),
        Ch("Style", "DeskStyle", new object[] { "Panel", "Transparent" }, new[] { "Panel", "Transparent" }, "DesktopWidget"),
        Tog("Date and time", "DeskClock", "DesktopWidget"),
        Tog("Start with only the desktop widget", "DeskStartHidden", "DesktopWidget"),
        Act("Position", "desk_reset", "Reset", "DesktopWidget"),
        Sec("Window"),
        Tog("Always on top of other windows", "AlwaysOnTop"),
        Tog("Snap to screen corners", "SnapToCorner"),
        Tog("Hide when a full-screen app runs", "AutoHideFullscreen"),
        Tog("Click-through (mouse passes through)", "ClickThrough"),
        Tog("Pause when the PC is idle", "PauseWhenIdle"),
        Ch("Idle after", "IdleMinutes", D(2, 5, 10, 15), new[] { "2 min", "5 min", "10 min", "15 min" }, "PauseWhenIdle"),
        Act("Window size", "size_reset", "Reset"),
        Tog("Start with Windows", "_StartWithWindows"),
        Tog("Taskbar mini widget", "ShowTaskbarBadge"),
        Ch("Mini widget position", "BadgeSide", new object[] { "Left", "Right" }, new[] { "Left", "Right" }, "ShowTaskbarBadge"),
        Tog("Keep running when closed (x)", "CloseToBackground"),
        Sec("History and data"),
        Tog("Save history (every 5 s)", "HistoryEnabled"),
        Ch("Keep history for", "HistoryKeepMonths", D(0, 3, 6, 12, 24), new[] { "Always", "3 months", "6 months", "1 year", "2 years" }),
        Ch("Older history", "HistoryCleanupMode", new object[] { "Compress", "Delete" }, new[] { "Compress", "Delete" }),
        Ch("Log detail", "LogLevel", new object[] { "Normal", "Quiet" }, new[] { "Normal", "Quiet" }),
        Act("View history", "page_over", "Open"),
        Act("Network dashboard", "page_net", "Open"),
        Act("Provider report", "page_report", "Open"),
        Act("Alerts log", "page_alerts", "Open"),
        Act("Data folder", "data_folder", "Open"),
        new SRow("exit", "Exit dashboard")
    };

    public static Func<bool> StartsWithWindows = delegate { return false; };

    private static bool Dimmed(SRow r)
    {
        if (r.Dep == null) return false;
        foreach (string k in r.Dep) if (!AppSettings.Bool(k)) return true;
        return false;
    }

    public static bool IsOn(SRow r) { return r.Key == "_StartWithWindows" ? StartsWithWindows() : AppSettings.Bool(r.Key); }

    public static string ChoiceLabel(SRow r)
    {
        string cur = AppSettings.Str(r.Key); double cn = AppSettings.Num(r.Key);
        for (int i = 0; i < r.V.Length; i++)
            if ((r.V[i] is string && (string)r.V[i] == cur) || (r.V[i] is double && Math.Abs((double)r.V[i] - cn) < 0.001)) return r.L[i];
        return r.V[0] is double ? Fmt.N(cn, "0.##") : cur;
    }

    // the next or previous value of a choice
    public static object Step(SRow r, int dir)
    {
        int at = -1; string cur = AppSettings.Str(r.Key); double cn = AppSettings.Num(r.Key);
        for (int i = 0; i < r.V.Length; i++)
            if ((r.V[i] is string && (string)r.V[i] == cur) || (r.V[i] is double && Math.Abs((double)r.V[i] - cn) < 0.001)) at = i;
        if (at < 0) at = 0; else at = (at + dir + r.V.Length) % r.V.Length;
        return r.V[at];
    }

    private static float Height(SRow r) { return r.T == "section" ? P(34) : (r.T == "theme" ? P(62) : (r.T == "exit" ? P(44) : P(32))); }

    public static void Paint(Graphics g, int w, int h, Fonts f, PaintState st)
    {
        float top = P(246), x = P(12), cw = w - 2 * P(12);
        // page header: back and title
        Rectangle back = new Rectangle((int)x, (int)P(210), (int)P(80), (int)P(28));
        st.Hit["set_back"] = back;
        Draw.Text(g, "\u2039  Back", f.PanelTitle, st.Hover == "set_back" ? Theme.Text : Theme.Muted, back.X, back.Y, back.Width, back.Height, 'L');
        Draw.Text(g, "Settings", f.Title, Theme.Text, x, P(210), cw, P(28), 'C');
        Draw.Text(g, "C# version", f.Muted, Theme.Muted, x, P(210), cw, P(28), 'R');
        Draw.Hair(g, x, P(240), x + cw);

        float total = 0; foreach (SRow r in Spec) total += Height(r);
        st.ContentH = total + P(16); st.ViewH = h - top - P(8);
        st.Scroll = Math.Max(0, Math.Min(st.Scroll, Math.Max(0, st.ContentH - st.ViewH)));
        GraphicsState saved = g.Save();
        g.SetClip(new RectangleF(0, top, w, st.ViewH));
        float y = top - st.Scroll;
        foreach (SRow r in Spec)
        {
            float rh = Height(r);
            if (y + rh >= top && y <= top + st.ViewH) Row(g, f, st, r, x, y, cw, rh, top);
            y += rh;
        }
        g.Restore(saved);
        Scrollbar(g, w, top, st);
    }

    public static void Scrollbar(Graphics g, int w, float top, PaintState st)
    {
        if (st.ContentH <= st.ViewH) return;
        float th = Math.Max(P(30), st.ViewH * st.ViewH / st.ContentH);
        float ty = top + (st.ViewH - th) * st.Scroll / (st.ContentH - st.ViewH);
        Draw.FillRound(g, Theme.A(Theme.Muted, 90), w - P(8), ty, P(3), th, P(1.5));   // vertical, so not a Pill
    }

    private static void Hit(PaintState st, string id, RectangleF r, float top)
    {
        if (r.Bottom < top || r.Top > top + st.ViewH) return;
        st.Hit[id] = Rectangle.Round(r);
    }

    private static void Row(Graphics g, Fonts f, PaintState st, SRow r, float x, float y, float w, float rh, float top)
    {
        bool dim = Dimmed(r);
        Color txt = dim ? Theme.A(Theme.Text, 110) : Theme.Text, mut = dim ? Theme.A(Theme.Muted, 110) : Theme.Muted;
        if (r.T == "section") { Draw.Text(g, r.Text, f.PanelTitle, Theme.Muted, x + P(2), y + P(10), w, P(22), 'L'); return; }
        if (r.T == "exit")
        {
            RectangleF b = new RectangleF(x, y + P(8), w, P(30));
            Hit(st, "set_act:exit", b, top);
            Draw.FillRound(g, Theme.A(Theme.Red, st.Hover == "set_act:exit" ? 70 : 40), b.X, b.Y, b.Width, b.Height, P(8));
            Draw.Text(g, r.Text, f.PanelTitle, Theme.Red, b.X, b.Y, b.Width, b.Height, 'C');
            return;
        }
        Draw.Hair(g, x + P(8), y + rh, x + w - P(8));
        if (r.T == "theme")
        {
            Draw.Text(g, r.Text, f.Chip, txt, x + P(8), y + P(4), w * 0.6, P(24), 'L');
            string cur = AppSettings.Str("Theme");
            Draw.Text(g, cur == "Auto" ? "Auto: follows Windows (now " + Theme.Applied + ")" : cur, f.Muted, Theme.Muted, x + w * 0.4, y + P(4), w * 0.6 - P(8), P(24), 'R');
            List<string> names = new List<string>(Theme.Names); names.Add("Auto");
            float d = P(22), sx = x + P(10), sy = y + P(32);
            foreach (string n in names)
            {
                RectangleF rr = new RectangleF(sx, sy, d, d);
                Hit(st, "set_th:" + n, rr, top);
                if (n == "Auto")
                {
                    using (SolidBrush a = new SolidBrush(Color.FromArgb(21, 28, 38))) g.FillPie(a, rr.X, rr.Y, d, d, 90, 180);
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(243, 245, 248))) g.FillPie(b, rr.X, rr.Y, d, d, 270, 180);
                }
                else { Color c = ThemeColor(n); using (SolidBrush b = new SolidBrush(c)) g.FillEllipse(b, rr); }
                bool sel = cur == n;
                using (Pen p = new Pen(sel || st.Hover == "set_th:" + n ? Theme.Text : Theme.Muted, sel ? P(2) : P(1))) g.DrawEllipse(p, rr);
                sx += d + P(9);
            }
            return;
        }
        Draw.Text(g, r.Text, f.Chip, txt, x + P(8), y, w * 0.62, rh, 'L');
        if (r.T == "toggle")
        {
            bool on = IsOn(r);
            float tw = P(34), th = P(18), tx = x + w - tw - P(8), ty = y + (rh - th) / 2;
            Hit(st, "set_tog:" + r.Key, new RectangleF(x, y, w, rh), top);
            if (dim) return;
            Draw.Pill(g, on ? Theme.Teal : Theme.Track, tx, ty, tw, th);
            float k = th - P(4);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(240, 245, 250))) g.FillEllipse(b, on ? tx + tw - k - P(2) : tx + P(2), ty + P(2), k, k);
        }
        else if (r.T == "choice")
        {
            float cwid = P(140), cx = x + w - cwid - P(4);
            RectangleF prev = new RectangleF(cx, y, P(24), rh), next = new RectangleF(cx + cwid - P(24), y, P(24), rh);
            if (!dim) { Hit(st, "set_prev:" + r.Key, prev, top); Hit(st, "set_next:" + r.Key, next, top); }
            Draw.Text(g, "\u2039", f.Title, st.Hover == "set_prev:" + r.Key ? Theme.Text : mut, prev.X, prev.Y, prev.Width, prev.Height, 'C');
            Draw.Text(g, ChoiceLabel(r), f.Chip, txt, cx + P(24), y, cwid - P(48), rh, 'C');
            Draw.Text(g, "\u203A", f.Title, st.Hover == "set_next:" + r.Key ? Theme.Text : mut, next.X, next.Y, next.Width, next.Height, 'C');
        }
        else if (r.T == "action")
        {
            RectangleF b = new RectangleF(x + w - P(110), y, P(106), rh);
            if (!dim) Hit(st, "set_act:" + r.Id, b, top);
            Draw.Text(g, r.Btn + "  \u203A", f.Chip, dim ? mut : (st.Hover == "set_act:" + r.Id ? Theme.Teal : Theme.Text), b.X, b.Y, b.Width - P(4), b.Height, 'R');
        }
    }

    private static Color ThemeColor(string n)
    {
        int[][] rgb = { new[] { 21, 28, 38 }, new[] { 14, 34, 60 }, new[] { 16, 42, 34 }, new[] { 40, 26, 58 }, new[] { 56, 22, 30 }, new[] { 30, 30, 32 }, new[] { 243, 245, 248 } };
        int i = Array.IndexOf(Theme.Names, n); if (i < 0) i = 0;
        return Color.FromArgb(rgb[i][0], rgb[i][1], rgb[i][2]);
    }
}

public static class AboutPage
{
    private static float P(double v) { return Draw.P(v); }

    // the spec sheet as (section, label, value) lines; also used for "Copy details"
    public static List<string[]> Lines(Snapshot snap)
    {
        List<string[]> l = new List<string[]>();
        Dictionary<string, object> d = HwInfo.Data;
        if (d == null) return l;
        Dictionary<string, object> pc = HwInfo.O(d, "Pc"), os = HwInfo.O(d, "Os"), cpu = HwInfo.O(d, "Cpu"), ram = HwInfo.O(d, "Ram"), board = HwInfo.O(d, "Board"), bios = HwInfo.O(d, "Bios");
        l.Add(new[] { "hero", (HwInfo.Str(pc, "Maker") + " " + HwInfo.Str(pc, "Model")).Trim(), HwInfo.Str(pc, "Name") + "   " + HwInfo.Str(os, "Caption") + "   build " + HwInfo.Str(os, "Build") + "   " + HwInfo.Str(os, "Arch") });
        if (cpu != null)
        {
            l.Add(new[] { "sec", "Processor", "" });
            l.Add(new[] { "name", HwInfo.Str(cpu, "Name"), "" });
            l.Add(new[] { "row", "Cores / threads", HwInfo.Num(cpu, "Cores") + " / " + HwInfo.Num(cpu, "Threads") });
            if (HwInfo.Num(cpu, "BaseMHz") > 0) l.Add(new[] { "row", "Base clock", Fmt.Mhz(HwInfo.Num(cpu, "BaseMHz")) });
            l.Add(new[] { "row", "Maker, socket", HwInfo.Str(cpu, "Maker") + ", " + HwInfo.Str(cpu, "Socket") });
            if (HwInfo.Num(cpu, "L3KB") > 0) l.Add(new[] { "row", "Cache L2 / L3", Fmt.N(HwInfo.Num(cpu, "L2KB") / 1024, "0.#") + " MB / " + Fmt.N(HwInfo.Num(cpu, "L3KB") / 1024, "0.#") + " MB" });
            string v = HwInfo.Str(cpu, "Virtualization");
            l.Add(new[] { "row", "Virtualization", v == "True" ? "On" : (v == "False" ? "Off in the BIOS" : "Unknown") });
        }
        foreach (object go in HwInfo.L(d, "Gpus"))
        {
            Dictionary<string, object> gp = go as Dictionary<string, object>;
            l.Add(new[] { "sec", "Graphics", "" });
            l.Add(new[] { "name", HwInfo.Str(gp, "Name"), "" });
            if (HwInfo.Num(gp, "VramBytes") > 0) l.Add(new[] { "row", "Video memory", Fmt.Size(HwInfo.Num(gp, "VramBytes")) + (HwInfo.Str(gp, "VramApprox") == "True" ? " (approximate)" : "") });
            l.Add(new[] { "row", "Driver", HwInfo.Str(gp, "Driver") + (HwInfo.Str(gp, "DriverDate") != "" ? ", " + HwInfo.Str(gp, "DriverDate") : "") });
            if (HwInfo.Str(gp, "Resolution") != "") l.Add(new[] { "row", "Display", HwInfo.Str(gp, "Resolution") });
        }
        if (ram != null)
        {
            l.Add(new[] { "sec", "Memory", "" });
            l.Add(new[] { "row", "Installed", Fmt.Size(HwInfo.Num(ram, "InstalledBytes")) + "  " + HwInfo.Str(ram, "Type") + (HwInfo.Num(ram, "SpeedMHz") > 0 ? "  " + HwInfo.Num(ram, "SpeedMHz") + " MT/s" : "") });
            if (HwInfo.Num(ram, "Slots") > 0) l.Add(new[] { "row", "Slots used", HwInfo.Num(ram, "Used") + " of " + HwInfo.Num(ram, "Slots") });
            if (snap != null && snap.MemTotal > 0) l.Add(new[] { "meter", "In use now", Fmt.Size(snap.MemUsed) + " of " + Fmt.Size(snap.MemTotal), Fmt.N(snap.MemPct, "0") });
            foreach (object mo in HwInfo.L(ram, "Modules"))
            {
                Dictionary<string, object> m = mo as Dictionary<string, object>;
                l.Add(new[] { "row", HwInfo.Str(m, "Slot"), Fmt.Size(HwInfo.Num(m, "Bytes")) + "  " + HwInfo.Str(m, "Maker") + "  " + HwInfo.Str(m, "Part") });
            }
        }
        List<object> disks = HwInfo.L(d, "Disks");
        if (disks.Count > 0)
        {
            l.Add(new[] { "sec", "Storage", "" });
            foreach (object dob in disks)
            {
                Dictionary<string, object> k = dob as Dictionary<string, object>;
                l.Add(new[] { "name", HwInfo.Str(k, "Name"), "" });
                l.Add(new[] { "row", "Size, kind", Fmt.Size(HwInfo.Num(k, "Bytes")) + "  " + HwInfo.Str(k, "Kind") + (HwInfo.Str(k, "Health") != "" ? "  " + HwInfo.Str(k, "Health") : "") });
            }
        }
        l.Add(new[] { "sec", "System", "" });
        l.Add(new[] { "row", "Windows", HwInfo.Str(os, "Caption") + "  " + HwInfo.Str(os, "Version") });
        if (HwInfo.Str(os, "Installed") != "") l.Add(new[] { "row", "Installed", HwInfo.Str(os, "Installed") });
        l.Add(new[] { "row", "Motherboard", (HwInfo.Str(board, "Maker") + " " + HwInfo.Str(board, "Product")).Trim() });
        l.Add(new[] { "row", "BIOS", (HwInfo.Str(bios, "Maker") + " " + HwInfo.Str(bios, "Version") + " " + HwInfo.Str(bios, "Date")).Trim() });
        l.Add(new[] { "row", "Domain", HwInfo.Str(pc, "Domain") });
        return l;
    }

    public static string CopyText(Snapshot snap)
    {
        StringBuilder sb = new StringBuilder();
        foreach (string[] r in Lines(snap))
        {
            if (r[0] == "hero") sb.AppendLine(r[1]).AppendLine(r[2]);
            else if (r[0] == "sec") sb.AppendLine().AppendLine(r[1].ToUpperInvariant());
            else if (r[0] == "name") sb.AppendLine(r[1]);
            else sb.AppendLine("  " + r[1] + ": " + r[2]);
        }
        sb.AppendLine().AppendLine("Read " + HwInfo.Str(HwInfo.Data, "ReadAt") + " by System Dashboard");
        return sb.ToString();
    }

    // ------------------------------------------------------------------------------------------------------
    // The page is a stack of blocks: a title block, then one panel for each part of the PC. Every block knows its
    // height and paints itself, so scrolling only has to place them one under the other.
    private sealed class Item
    {
        public float H;
        public Action<Graphics, Fonts, float, float, float> Render;   // graphics, fonts, left, top, width
        public Item(float h, Action<Graphics, Fonts, float, float, float> render) { H = h; Render = render; }
    }

    private static Color DotColor(string kind) { return kind == "ok" ? Theme.Teal : (kind == "warn" ? Theme.Amber : Theme.Red); }

    private static void Dot(Graphics g, Color c, float x, float y, float d)
    {
        using (SolidBrush b = new SolidBrush(c)) g.FillEllipse(b, x, y, d, d);
    }

    private static void Outline(Graphics g, Color c, float x, float y, float w, float h, float r, bool dash)
    {
        using (GraphicsPath p = Draw.Round(x, y, w, h, r))
        using (Pen pen = new Pen(c, 1f))
        {
            if (dash) pen.DashStyle = DashStyle.Dash;
            g.DrawPath(pen, p);
        }
    }

    private static string[] F(string label, string value) { return new[] { label, value, "", "" }; }
    private static string[] FW(string label, string value) { return new[] { label, value, "wide", "" }; }
    private static string[] FD(string label, string value, string dot) { return new[] { label, value, "", dot }; }

    // the machine's name and system line
    private static Item Hero(string title, string sub)
    {
        return new Item(P(56), delegate(Graphics g, Fonts f, float x, float y, float w)
        {
            Draw.Text(g, title, f.Title, Theme.Text, x, y + P(2), w, P(26), 'L');
            Draw.Text(g, sub, f.Muted, Theme.Muted, x, y + P(30), w, P(18), 'L');
        });
    }

    // the product name inside a panel
    private static Item NameLine(string text)
    {
        return new Item(P(22), delegate(Graphics g, Fonts f, float x, float y, float w)
        {
            Draw.Text(g, text, f.PanelTitle, Theme.Text, x, y, w, P(22), 'L');
        });
    }

    // a part of the PC: its kind at the top left, a short summary at the top right, then its items
    private static Item MakePanel(string title, string summary, List<Item> items)
    {
        float pad = P(12), titleH = P(16), gap = P(8);
        float h = pad + titleH + P(6);
        foreach (Item it in items) h += it.H + gap;
        h += pad - gap;
        return new Item(h, delegate(Graphics g, Fonts f, float x, float y, float w)
        {
            using (GraphicsPath p = Draw.Round(x, y, w, h, P(10)))
            {
                using (SolidBrush b = new SolidBrush(Theme.Panel)) g.FillPath(b, p);
                using (Pen pen = new Pen(Theme.PanelLine, 1f)) g.DrawPath(pen, p);
            }
            Draw.Text(g, title, f.Muted, Theme.Muted, x + pad, y + pad, w - 2 * pad, titleH, 'L');
            if (summary != "") Draw.Text(g, summary, f.Muted, Theme.Muted, x + pad, y + pad, w - 2 * pad, titleH, 'R');
            float cy = y + pad + titleH + P(6);
            foreach (Item it in items) { it.Render(g, f, x + pad, cy, w - 2 * pad); cy += it.H + gap; }
        });
    }

    // value over label, two to a row (a "wide" fact takes the whole row); an optional status dot before the value
    private static Item Facts(List<string[]> facts)
    {
        int n = facts.Count, r = 0, c = 0;
        int[] col = new int[n], row = new int[n];
        bool[] wide = new bool[n];
        for (int i = 0; i < n; i++)
        {
            bool isWide = facts[i][2] == "wide";
            wide[i] = isWide;
            if (isWide)
            {
                if (c != 0) { r++; c = 0; }
                col[i] = 0; row[i] = r; r++;
            }
            else
            {
                col[i] = c; row[i] = r; c++;
                if (c == 2) { c = 0; r++; }
            }
        }
        int rows = c != 0 ? r + 1 : r;
        float rowH = P(38);
        return new Item(rows * rowH, delegate(Graphics g, Fonts f, float x, float y, float w)
        {
            float colGap = P(10), colW = (w - colGap) / 2;
            for (int i = 0; i < facts.Count; i++)
            {
                float cx = x + (wide[i] ? 0f : col[i] * (colW + colGap)), cw = wide[i] ? w : colW, cy = y + row[i] * rowH, tx = cx;
                if (facts[i][3] != "") { Dot(g, DotColor(facts[i][3]), cx, cy + P(6.5), P(7)); tx += P(13); }
                Draw.Text(g, facts[i][1], f.Chip, Theme.Text, tx, cy, cw - (tx - cx), P(20), 'L');
                Draw.Text(g, facts[i][0], f.Muted, Theme.Muted, cx, cy + P(19), cw, P(16), 'L');
            }
        });
    }

    // one cell per core; a cell split in two is a core that runs two threads
    private static Item CoreCells(int cores, int threads, float iw)
    {
        float cellW = P(20), cellH = P(16), gap = P(4);
        int cols = Math.Max(1, (int)((iw + gap) / (cellW + gap)));
        int rows = (cores + cols - 1) / cols;
        int extra = Math.Max(0, Math.Min(cores, threads - cores));
        return new Item(rows * cellH + (rows - 1) * gap, delegate(Graphics g, Fonts f, float x, float y, float w)
        {
            Color fill = Theme.A(Theme.Teal, 190);
            for (int k = 0; k < cores; k++)
            {
                float cx = x + (k % cols) * (cellW + gap), cy = y + (k / cols) * (cellH + gap);
                if (k < extra)
                {
                    float half = (cellW - P(2)) / 2;
                    Draw.FillRound(g, fill, cx, cy, half, cellH, P(3));
                    Draw.FillRound(g, fill, cx + half + P(2), cy, half, cellH, P(3));
                }
                else Draw.FillRound(g, fill, cx, cy, cellW, cellH, P(3));
            }
        });
    }

    // the memory slots: a filled block per module (with its size), a dashed outline per empty slot
    private static Item MemSlots(List<string> sizes, int total)
    {
        return new Item(P(36), delegate(Graphics g, Fonts f, float x, float y, float w)
        {
            float gap = P(6), sw = (w - (total - 1) * gap) / total, sh = P(36);
            for (int i = 0; i < total; i++)
            {
                float sx = x + i * (sw + gap);
                if (i < sizes.Count)
                {
                    Draw.FillRound(g, Theme.A(Theme.Teal, 55), sx, y, sw, sh, P(6));
                    Outline(g, Theme.A(Theme.Teal, 170), sx, y, sw, sh, P(6), false);
                    Draw.Text(g, sizes[i], f.Chip, Theme.Text, sx, y, sw, sh, 'C');
                }
                else
                {
                    Outline(g, Theme.Track, sx, y, sw, sh, P(6), true);
                    Draw.Text(g, "Empty", f.Muted, Theme.Muted, sx, y, sw, sh, 'C');
                }
            }
        });
    }

    private static Item MemMeter(Snapshot snap)
    {
        double pct = Math.Max(0, Math.Min(100, snap.MemPct));
        string text = Fmt.Size(snap.MemUsed) + " of " + Fmt.Size(snap.MemTotal);
        return new Item(P(34), delegate(Graphics g, Fonts f, float x, float y, float w)
        {
            Draw.Text(g, "In use now", f.Muted, Theme.Muted, x, y, w, P(18), 'L');
            Draw.Text(g, text, f.Chip, Theme.Text, x, y, w, P(18), 'R');
            Draw.Pill(g, Theme.Track, x, y + P(24), w, P(6));
            Draw.Pill(g, Theme.Load(pct), x, y + P(24), Math.Max(P(6), (float)(w * pct / 100.0)), P(6));
        });
    }

    // the installed modules: slot name, then maker and part number
    private static Item ModuleRows(List<string[]> rows)
    {
        return new Item(rows.Count * P(18), delegate(Graphics g, Fonts f, float x, float y, float w)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                float ry = y + i * P(18);
                Draw.Text(g, rows[i][0], f.Muted, Theme.Muted, x, ry, P(92), P(18), 'L');
                Draw.Text(g, rows[i][1], f.Chip, Theme.Text, x + P(96), ry, w - P(96), P(18), 'L');
            }
        });
    }

    // one disk: name and size, kind and health; with several disks a bar shows their sizes side by side
    private static Item DiskRow(string name, double bytes, string kind, string health, double maxBytes, bool multi)
    {
        return new Item(P(44) + (multi ? P(10) : 0f), delegate(Graphics g, Fonts f, float x, float y, float w)
        {
            Draw.Text(g, name, f.Chip, Theme.Text, x, y, w - P(84), P(20), 'L');
            Draw.Text(g, Fmt.Size(bytes), f.Chip, Theme.Text, x, y, w, P(20), 'R');
            Draw.Text(g, kind, f.Muted, Theme.Muted, x, y + P(21), w - P(90), P(16), 'L');
            if (health != "")
            {
                Dot(g, DotColor(health == "Healthy" ? "ok" : (health == "Warning" ? "warn" : "bad")), x + w - P(76), y + P(25), P(7));
                Draw.Text(g, health, f.Muted, Theme.Muted, x + w - P(62), y + P(21), P(62), P(16), 'L');
            }
            if (multi)
            {
                float frac = maxBytes > 0 ? (float)(bytes / maxBytes) : 1f;
                Draw.Pill(g, Theme.Track, x, y + P(44), w, P(4));
                Draw.Pill(g, Theme.A(Theme.Blue, 200), x, y + P(44), Math.Max(P(4), w * frac), P(4));
            }
        });
    }

    private static List<Item> Blocks(Snapshot snap, float cw)
    {
        List<Item> list = new List<Item>();
        Dictionary<string, object> d = HwInfo.Data;
        float iw = cw - P(24);   // width inside a panel
        Dictionary<string, object> pc = HwInfo.O(d, "Pc"), os = HwInfo.O(d, "Os"), cpu = HwInfo.O(d, "Cpu"), ram = HwInfo.O(d, "Ram"), board = HwInfo.O(d, "Board"), bios = HwInfo.O(d, "Bios");

        string model = (HwInfo.Str(pc, "Maker") + " " + HwInfo.Str(pc, "Model")).Trim();
        if (model == "") model = HwInfo.Str(pc, "Name");
        list.Add(Hero(model, (HwInfo.Str(pc, "Name") + "   " + HwInfo.Str(os, "Caption") + "   build " + HwInfo.Str(os, "Build") + "   " + HwInfo.Str(os, "Arch")).Trim()));

        if (cpu != null)
        {
            int cores = (int)HwInfo.Num(cpu, "Cores"), threads = (int)HwInfo.Num(cpu, "Threads");
            List<Item> it = new List<Item>();
            it.Add(NameLine(HwInfo.Str(cpu, "Name")));
            if (cores > 0 && cores <= 64) it.Add(CoreCells(cores, threads, iw));
            List<string[]> fa = new List<string[]>();
            if (HwInfo.Num(cpu, "BaseMHz") > 0) fa.Add(F("Base clock", Fmt.Mhz(HwInfo.Num(cpu, "BaseMHz"))));
            if (HwInfo.Num(cpu, "L3KB") > 0) fa.Add(F("Cache L2 / L3", Fmt.N(HwInfo.Num(cpu, "L2KB") / 1024, "0.#") + " MB / " + Fmt.N(HwInfo.Num(cpu, "L3KB") / 1024, "0.#") + " MB"));
            fa.Add(F("Maker", HwInfo.Str(cpu, "Maker")));
            fa.Add(F("Socket", HwInfo.Str(cpu, "Socket")));
            string v = HwInfo.Str(cpu, "Virtualization");
            fa.Add(FD("Virtualization", v == "True" ? "On" : (v == "False" ? "Off in the BIOS" : "Unknown"), v == "True" ? "ok" : (v == "False" ? "warn" : "")));
            it.Add(Facts(fa));
            list.Add(MakePanel("Processor", cores > 0 ? cores + " cores   " + threads + " threads" : "", it));
        }

        foreach (object go in HwInfo.L(d, "Gpus"))
        {
            Dictionary<string, object> gp = go as Dictionary<string, object>;
            List<Item> it = new List<Item>();
            it.Add(NameLine(HwInfo.Str(gp, "Name")));
            List<string[]> fa = new List<string[]>();
            if (HwInfo.Num(gp, "VramBytes") > 0) fa.Add(F("Video memory", Fmt.Size(HwInfo.Num(gp, "VramBytes")) + (HwInfo.Str(gp, "VramApprox") == "True" ? " (approx.)" : "")));
            if (HwInfo.Str(gp, "Resolution") != "") fa.Add(F("Display", HwInfo.Str(gp, "Resolution")));
            fa.Add(FW("Driver", HwInfo.Str(gp, "Driver") + (HwInfo.Str(gp, "DriverDate") != "" ? ", " + HwInfo.Str(gp, "DriverDate") : "")));
            it.Add(Facts(fa));
            list.Add(MakePanel("Graphics", "", it));
        }

        if (ram != null)
        {
            List<object> mods = HwInfo.L(ram, "Modules");
            List<Item> it = new List<Item>();
            int slots = Math.Max((int)HwInfo.Num(ram, "Slots"), mods.Count);
            List<string> sizes = new List<string>();
            List<string[]> mrows = new List<string[]>();
            foreach (object mo in mods)
            {
                Dictionary<string, object> m = mo as Dictionary<string, object>;
                sizes.Add(Fmt.Size(HwInfo.Num(m, "Bytes")));
                mrows.Add(new[] { HwInfo.Str(m, "Slot"), (HwInfo.Str(m, "Maker") + "  " + HwInfo.Str(m, "Part")).Trim() });
            }
            if (slots >= 1 && slots <= 8) it.Add(MemSlots(sizes, slots));
            if (snap != null && snap.MemTotal > 0) it.Add(MemMeter(snap));
            if (mrows.Count > 0) it.Add(ModuleRows(mrows));
            string sum = Fmt.Size(HwInfo.Num(ram, "InstalledBytes")) + (HwInfo.Str(ram, "Type") != "" ? "   " + HwInfo.Str(ram, "Type") : "") + (HwInfo.Num(ram, "SpeedMHz") > 0 ? "   " + HwInfo.Num(ram, "SpeedMHz") + " MT/s" : "");
            list.Add(MakePanel("Memory", sum, it));
        }

        List<object> disks = HwInfo.L(d, "Disks");
        if (disks.Count > 0)
        {
            double max = 0;
            foreach (object dob in disks) max = Math.Max(max, HwInfo.Num(dob as Dictionary<string, object>, "Bytes"));
            List<Item> it = new List<Item>();
            foreach (object dob in disks)
            {
                Dictionary<string, object> k = dob as Dictionary<string, object>;
                it.Add(DiskRow(HwInfo.Str(k, "Name"), HwInfo.Num(k, "Bytes"), HwInfo.Str(k, "Kind"), HwInfo.Str(k, "Health"), max, disks.Count > 1));
            }
            list.Add(MakePanel("Storage", disks.Count > 1 ? disks.Count + " drives" : "", it));
        }

        List<Item> si = new List<Item>();
        List<string[]> sf = new List<string[]>();
        sf.Add(FW("Windows", (HwInfo.Str(os, "Caption") + "  " + HwInfo.Str(os, "Version")).Trim()));
        if (HwInfo.Str(os, "Installed") != "") sf.Add(F("Installed", HwInfo.Str(os, "Installed")));
        if (HwInfo.Str(pc, "Domain") != "") sf.Add(F("Domain", HwInfo.Str(pc, "Domain")));
        sf.Add(FW("Motherboard", (HwInfo.Str(board, "Maker") + " " + HwInfo.Str(board, "Product")).Trim()));
        sf.Add(FW("BIOS", (HwInfo.Str(bios, "Maker") + " " + HwInfo.Str(bios, "Version") + " " + HwInfo.Str(bios, "Date")).Trim()));
        si.Add(Facts(sf));
        list.Add(MakePanel("System", "", si));
        return list;
    }

    public static void Paint(Graphics g, int w, int h, Fonts f, Snapshot snap, PaintState st)
    {
        float top = P(246), x = P(12), cw = w - 2 * P(12), foot = P(40), space = P(10);
        st.ViewH = h - top - foot - P(4);
        if (HwInfo.Data == null)
        {
            Draw.Text(g, HwInfo.State == "running" ? "Reading the details of this PC..." : (HwInfo.State == "error" ? "The details could not be read. " + HwInfo.Error : "Opening..."), f.Chip, Theme.Muted, x, top + P(10), cw, P(40), 'L');
        }
        else
        {
            List<Item> blocks = Blocks(snap, cw);
            float total = 0; foreach (Item b in blocks) total += b.H + space;
            st.ContentH = total;
            st.Scroll = Math.Max(0, Math.Min(st.Scroll, Math.Max(0, st.ContentH - st.ViewH)));
            GraphicsState saved = g.Save();
            g.SetClip(new RectangleF(0, top, w, st.ViewH));
            float y = top - st.Scroll;
            foreach (Item b in blocks)
            {
                if (y + b.H >= top && y <= top + st.ViewH) b.Render(g, f, x, y, cw);
                y += b.H + space;
            }
            g.Restore(saved);
            SettingsPage.Scrollbar(g, w, top, st);
        }
        // footer: when it was read, Rescan and Copy details
        float fy = h - foot;
        Draw.Hair(g, x, fy, x + cw);
        string when = HwInfo.State == "running" ? "Reading..." : (HwInfo.Data != null ? "Read " + HwInfo.Str(HwInfo.Data, "ReadAt").Substring(0, Math.Min(16, HwInfo.Str(HwInfo.Data, "ReadAt").Length)) : "");
        Draw.Text(g, when, f.Muted, Theme.Muted, x, fy, cw * 0.45, foot, 'L');
        string[] ids = { "ab_scan", "ab_copy" }; string[] labels = { "Rescan", st.CopiedUntil > DateTime.Now ? "Copied" : "Copy details" };
        for (int i = 0; i < 2; i++)
        {
            Rectangle b = new Rectangle((int)(x + cw - P(212) + i * P(108)), (int)(fy + P(6)), (int)P(102), (int)P(28));
            st.Hit[ids[i]] = b;
            Draw.FillRound(g, st.Hover == ids[i] ? Theme.Hover : Theme.Chip, b.X, b.Y, b.Width, b.Height, P(8));
            Draw.Text(g, labels[i], f.Chip, Theme.Text, b.X, b.Y, b.Width, b.Height, 'C');
        }
    }
}
