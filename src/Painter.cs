// Painter.cs - everything the main window draws. Pure drawing on a Graphics, so it can also be drawn into an image.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

public sealed class PaintState
{
    public bool Expanded;
    public string Tab = "System";
    public bool SettingsOpen;
    public string NetView = "Devices";
    public float Scroll, ContentH, ViewH;
    public float PageScroll, PageContentH, PageViewH;   // whole-page scroll of the System and Network tabs
    public Rectangle ListRect = Rectangle.Empty;         // the inner list of the Network panels (own scroll)
    public DateTime CopiedUntil = DateTime.MinValue;
    public NetState Net;
    public string Hover = "";
    public readonly Dictionary<string, Rectangle> Hit = new Dictionary<string, Rectangle>();
}

public static class Draw
{
    public static double S = 1.0;
    public static float P(double v) { return (float)(v * S); }

    public static GraphicsPath Round(double x, double y, double w, double h, double r)
    {
        GraphicsPath p = new GraphicsPath();
        float d = (float)Math.Min(r * 2, Math.Min(w, h));
        if (d < 1) { p.AddRectangle(new RectangleF((float)x, (float)y, (float)w, (float)h)); return p; }
        float fx = (float)x, fy = (float)y, fw = (float)w, fh = (float)h;
        p.AddArc(fx, fy, d, d, 180, 90);
        p.AddArc(fx + fw - d, fy, d, d, 270, 90);
        p.AddArc(fx + fw - d, fy + fh - d, d, d, 0, 90);
        p.AddArc(fx, fy + fh - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static void FillRound(Graphics g, Color c, double x, double y, double w, double h, double r)
    {
        using (GraphicsPath p = Round(x, y, w, h, r)) using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
    }

    public static void Pill(Graphics g, Color c, double x, double y, double w, double h)
    {
        if (w <= 0 || h <= 0) return;
        FillRound(g, c, x, y, Math.Max(w, h), h, h / 2.0);
    }

    // align: L/C/R horizontally, the text is always centred vertically in the box
    public static void Text(Graphics g, string t, Font f, Color c, double x, double y, double w, double h, char align)
    {
        using (StringFormat sf = new StringFormat(StringFormatFlags.NoWrap))
        using (SolidBrush b = new SolidBrush(c))
        {
            sf.LineAlignment = StringAlignment.Center;
            sf.Alignment = align == 'R' ? StringAlignment.Far : (align == 'C' ? StringAlignment.Center : StringAlignment.Near);
            sf.Trimming = StringTrimming.EllipsisCharacter;
            g.DrawString(t ?? "", f, b, new RectangleF((float)x, (float)y, (float)w, (float)h), sf);
        }
    }

    public static Pen Pen(Color c, double w, bool round)
    {
        Pen p = new Pen(c, (float)w);
        if (round) { p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round; }
        return p;
    }

    public static void Hair(Graphics g, double x1, double y, double x2)
    {
        using (Pen p = new Pen(Theme.PanelLine, 1f)) g.DrawLine(p, (float)x1, (float)y, (float)x2, (float)y);
    }
}

public static class Painter
{
    private static float P(double v) { return Draw.P(v); }

    public static void Paint(Graphics g, int w, int h, Fonts f, Snapshot d, PaintState st)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.Clear(Theme.Bg);
        st.Hit.Clear();
        st.ListRect = Rectangle.Empty;
        cur = st;
        string lamp, lampText; Health.Line(d, out lamp, out lampText);
        if (lamp != "ok")
        {
            Color lc = Theme.Health(lamp);
            using (LinearGradientBrush band = new LinearGradientBrush(new RectangleF(0, 0, w, P(42)), Theme.A(lc, Theme.Light ? 34 : 40), Theme.A(lc, 0), LinearGradientMode.Vertical))
                g.FillRectangle(band, 0, 0, w, P(42));
            using (SolidBrush edge = new SolidBrush(lc)) g.FillRectangle(edge, 0, 0, w, P(3));
        }
        Header(g, w, f, d, st);
        Compact(g, w, f, d);
        if (st.Expanded)
        {
            if (st.SettingsOpen) SettingsPage.Paint(g, w, h, f, st);
            else
            {
                Tabs(g, w, f, st);
                if (st.Tab == "Network")
                {
                    Scrolled(g, w, h, st, delegate { return NetworkView(g, w, h, f, d, st); });
                    if (!(st.Net != null && st.Net.Off)) Footer(g, f, w, h, st, "speed", st.Net != null && st.Net.SpeedRunning ? "Testing..." : "Run speed test", "pg_net", "Dashboard");
                }
                else if (st.Tab == "About") AboutPage.Paint(g, w, h, f, d, st);
                else
                {
                    Scrolled(g, w, h, st, delegate { return SystemView(g, w, h, f, d); });
                    Footer(g, f, w, h, st, "pg_over", "View history", "pg_alerts", "Alerts log");
                }
            }
        }
        using (Pen bp = new Pen(Theme.Border, 1f)) using (GraphicsPath p = Draw.Round(0.5, 0.5, w - 1, h - 1, P(12))) g.DrawPath(bp, p);
    }

    // --- title bar: the status line and three buttons
    private static void Header(Graphics g, int w, Fonts f, Snapshot d, PaintState st)
    {
        string lvl, txt;
        Health.Line(d, out lvl, out txt);
        float dot = P(8), cy = P(20);
        if (lvl != "ok") using (SolidBrush halo = new SolidBrush(Theme.A(Theme.Health(lvl), 60))) g.FillEllipse(halo, P(14) - dot / 2, cy - dot, dot * 2, dot * 2);
        using (SolidBrush b = new SolidBrush(Theme.Health(lvl))) g.FillEllipse(b, P(14), cy - dot / 2, dot, dot);
        // "+N more" always stays readable; only the problem text itself is shortened when space runs out
        float avail = w - P(30) - P(148);
        int plus = txt.IndexOf("  +");
        if (plus > 0)
        {
            string more = txt.Substring(plus + 2);
            float mw = g.MeasureString(more, f.Title).Width;
            Draw.Text(g, more, f.Title, Theme.Muted, P(30) + avail - mw, P(6), mw + P(2), P(28), 'L');
            avail -= mw + P(6);
            txt = txt.Substring(0, plus);
        }
        Draw.Text(g, txt, f.Title, lvl == "ok" ? Theme.Text : Theme.Health(lvl), P(30), P(6), avail, P(28), 'L');
        string[] ids = { "settings", "expand", "min", "close" };
        for (int i = 0; i < 4; i++)
        {
            Rectangle r = new Rectangle((int)(w - P(8) - P(32) * (4 - i)), (int)P(6), (int)P(30), (int)P(28));
            st.Hit[ids[i]] = r;
            if (st.Hover == ids[i]) Draw.FillRound(g, ids[i] == "close" ? Color.FromArgb(220, 70, 80) : Theme.Hover, r.X, r.Y, r.Width, r.Height, P(7));
            Color ic = (st.Hover == "close" && ids[i] == "close") ? Color.White : (ids[i] == "settings" && st.SettingsOpen ? Theme.Teal : Theme.Muted);
            float cx = r.X + r.Width / 2f, my = r.Y + r.Height / 2f, k = P(5);
            using (Pen pn = Draw.Pen(ic, P(1.5), true))
            {
                if (ids[i] == "settings")
                {
                    // two sliders
                    g.DrawLine(pn, cx - k, my - k / 2, cx + k, my - k / 2); g.DrawLine(pn, cx - k, my + k / 2, cx + k, my + k / 2);
                    using (SolidBrush kb = new SolidBrush(ic)) { g.FillEllipse(kb, cx + k / 3 - P(2.5), my - k / 2 - P(2.5), P(5), P(5)); g.FillEllipse(kb, cx - k / 2 - P(2.5), my + k / 2 - P(2.5), P(5), P(5)); }
                }
                else if (ids[i] == "close") { g.DrawLine(pn, cx - k, my - k, cx + k, my + k); g.DrawLine(pn, cx + k, my - k, cx - k, my + k); }
                else if (ids[i] == "min") g.DrawLine(pn, cx - k, my, cx + k, my);
                else if (st.Expanded) { g.DrawLine(pn, cx - k, my + k / 2, cx, my - k / 2); g.DrawLine(pn, cx, my - k / 2, cx + k, my + k / 2); }
                else { g.DrawLine(pn, cx - k, my - k / 2, cx, my + k / 2); g.DrawLine(pn, cx, my + k / 2, cx + k, my - k / 2); }
            }
        }
    }

    // --- the small view: CPU ring, GPU / RAM / Disk rows, network strip. Every width is measured, so nothing runs
    //     into its neighbour or past the edge at any window width, screen scale or text length.
    private static void Compact(Graphics g, int w, Fonts f, Snapshot d)
    {
        // the ring
        float r = P(44), pw = P(8), cx = P(16) + r + pw / 2 + P(4), cy = P(108);
        RectangleF rr = new RectangleF(cx - r, cy - r, 2 * r, 2 * r);
        using (Pen tp = Draw.Pen(Theme.Track, pw, true)) g.DrawArc(tp, rr, 135, 270);
        if (d.Cpu > 0.4) using (Pen vp = Draw.Pen(Theme.Load(Avg(d.HistCpu, 5, d.Cpu)), pw, true)) g.DrawArc(vp, rr, 135, (float)(270 * Math.Min(100, d.Cpu) / 100));
        using (Pen tick = new Pen(Theme.A(Theme.Muted, 110), Math.Max(1f, P(1))))
            for (int i = 0; i <= 10; i++)
            {
                double ang = (135 + 27 * i) * Math.PI / 180;
                float r1 = r + pw / 2 + P(3), r2 = r1 + P(i % 5 == 0 ? 5 : 3);
                g.DrawLine(tick, cx + (float)Math.Cos(ang) * r1, cy + (float)Math.Sin(ang) * r1, cx + (float)Math.Cos(ang) * r2, cy + (float)Math.Sin(ang) * r2);
            }
        Draw.Text(g, Fmt.N(d.Cpu, "0") + "%", f.Gauge, Theme.Value(d.Cpu), cx - r, cy - P(20), 2 * r, P(30), 'C');
        Draw.Text(g, "CPU", f.Muted, Theme.Muted, cx - r, cy + P(10), 2 * r, P(14), 'C');
        // the busiest program under the ring, when one stands out
        if (d.TopCpuName != "") Draw.Text(g, d.TopCpuName, f.Muted, Theme.Muted, cx - r - P(8), cy + r + P(6), 2 * r + P(16), P(14), 'C');

        // three rows: name and detail, a meter under them, the value at the right across both lines
        float x = cx + r + pw / 2 + P(22), right = w - P(16), rw = right - x;
        float valW = g.MeasureString("100%", f.Tile).Width + P(2);
        float labW = Math.Max(g.MeasureString("Disk", f.PanelTitle).Width, g.MeasureString("GPU", f.PanelTitle).Width) + P(8);
        string gs = "";
        if (d.Gpu >= 0 && d.GpuVram >= 0) gs = "VRAM " + Fmt.Size(d.GpuVram);
        if (d.GpuHw != null && d.GpuHw.Ok && d.GpuHw.TempC >= 0) gs = (gs + "   " + d.GpuHw.TempC + Fmt.Deg).Trim();
        Row(g, f, x, P(50), rw, labW, valW, "GPU", gs, d.Gpu);
        Row(g, f, x, P(92), rw, labW, valW, "RAM", Fmt.Size(d.MemUsed) + " of " + Fmt.Size(d.MemTotal), d.MemPct);
        Row(g, f, x, P(134), rw, labW, valW, "Disk", "R " + Fmt.Speed(d.DiskRead) + "   W " + Fmt.Speed(d.DiskWrite), d.DiskPct);

        // the network strip: download and upload, and the connection at the right
        float ny = P(178);
        Draw.Hair(g, P(16), P(172), w - P(16));
        float nx = P(16);
        nx = Arrow(g, f, nx, ny, Theme.Teal, "\u2193", Fmt.Speed(d.Down)) + P(18);
        nx = Arrow(g, f, nx, ny, Theme.Blue, "\u2191", Fmt.Speed(d.Up)) + P(18);
        string link = d.NetName;
        if (d.LinkBps > 0) link += "  " + (d.LinkBps >= 1000000000 ? Fmt.N(d.LinkBps / 1e9, "0.#") + " Gbps" : Fmt.N(d.LinkBps / 1e6, "0") + " Mbps");
        if (link != "" && right - nx > P(40)) Draw.Text(g, link, f.Chip, Theme.Muted, nx, ny, right - nx, P(20), 'R');
    }

    private static void Row(Graphics g, Fonts f, float x, float y, float w, float labW, float valW, string label, string sub, double pct)
    {
        bool na = pct < 0;
        float textW = w - valW - P(10);
        Draw.Text(g, label, f.PanelTitle, Theme.Text, x, y, labW, P(20), 'L');
        Draw.Text(g, sub, f.Muted, Theme.Muted, x + labW, y, Math.Max(0, textW - labW), P(20), 'L');
        Draw.Text(g, na ? "n/a" : Fmt.N(pct, "0") + "%", f.Tile, na ? Theme.Muted : Theme.Value(pct), x + w - valW - P(4), y + P(2), valW + P(4), P(30), 'R');
        float my = y + P(24), mh = Math.Max(3f, P(4));
        Draw.Pill(g, Theme.Track, x, my, textW, mh);
        if (!na && pct > 0.4) Draw.Pill(g, Theme.Load(pct), x, my, Math.Max(mh, textW * Math.Min(100, pct) / 100.0), mh);
    }

    // a coloured arrow and its value; returns where the next item may start
    private static float Arrow(Graphics g, Fonts f, float x, float y, Color c, string arrow, string text)
    {
        float aw = g.MeasureString(arrow, f.Chip).Width, tw = g.MeasureString(text, f.Chip).Width;
        Draw.Text(g, arrow, f.Chip, c, x, y, aw + P(2), P(20), 'L');
        Draw.Text(g, text, f.Chip, Theme.Text, x + aw + P(3), y, tw + P(4), P(20), 'L');
        return x + aw + P(3) + tw;
    }

    private static double Avg(double[] h, int n, double fallback)
    {
        if (h == null || h.Length == 0) return fallback;
        int k = Math.Min(n, h.Length); double s = 0;
        for (int i = h.Length - k; i < h.Length; i++) s += h[i];
        return s / k;
    }

    // --- the expanded view: graphs, graphics card, drives, top processes
    // System and Network pages: drawn at full height inside the area between the tabs and the bottom buttons;
    // the mouse wheel moves them and a thin bar shows only when something is cut off
    private delegate float PageBody();
    private static void Scrolled(Graphics g, int w, int h, PaintState st, PageBody body)
    {
        float top = P(244), bottom = h - P(50), view = Math.Max(P(40), bottom - top);
        st.PageViewH = view;
        st.PageScroll = Math.Max(0, Math.Min(st.PageScroll, Math.Max(0, st.PageContentH - view)));
        float sc = (float)Math.Round(st.PageScroll);
        List<string> before = new List<string>(st.Hit.Keys);
        System.Drawing.Drawing2D.GraphicsState saved = g.Save();
        g.SetClip(new RectangleF(0, top, w, view));
        g.TranslateTransform(0, -sc);
        float end = body();
        g.Restore(saved);
        st.PageContentH = end - top;
        if (st.PageContentH <= view + P(8)) st.PageContentH = view;   // a few pixels over is not worth a scroll bar
        st.PageScroll = Math.Max(0, Math.Min(st.PageScroll, Math.Max(0, st.PageContentH - view)));
        Rectangle vr = new Rectangle(0, (int)top, w, (int)view);
        foreach (string k in new List<string>(st.Hit.Keys))
        {
            if (before.Contains(k)) continue;
            Rectangle r = st.Hit[k]; r.Y -= (int)sc; r.Intersect(vr);
            if (r.Width <= 0 || r.Height <= 0) st.Hit.Remove(k); else st.Hit[k] = r;
        }
        if (!st.ListRect.IsEmpty) { Rectangle lr = st.ListRect; lr.Y -= (int)sc; lr.Intersect(vr); st.ListRect = lr; }
        if (st.PageContentH > view + 1)
        {
            float tb = Math.Max(P(24), view * view / st.PageContentH), ty = top + (view - tb) * st.PageScroll / (st.PageContentH - view);
            Draw.FillRound(g, Theme.A(Theme.Muted, 90), w - P(6), ty, P(3), tb, P(1.5));
        }
    }

    private static float SystemView(Graphics g, int w, int h, Fonts f, Snapshot d)
    {
        float x = P(12), cw = w - 2 * P(12), y = P(246), gap = P(8);
        float limit = h - P(50);
        bool hasHw = d.GpuHw != null && d.GpuHw.Ok;
        int perRow = Math.Max(1, Math.Min(16, d.Cores.Length)), coreRows = d.Cores.Length == 0 ? 0 : (d.Cores.Length + perRow - 1) / perRow;
        float hUp = P(24), hCores = coreRows > 0 ? P(26) + coreRows * P(16) : 0;
        // the graphs give up height first when the window is short
        float hCpu = P(150), hMem = P(118), hHw = hasHw ? P(122) : 0;
        float hDrv = P(30) + P(20) * (Math.Max(1, d.Drives.Count) + (d.HasBattery ? 1 : 0)), hProc = P(30) + P(18) * 6;
        float need = hCpu + hMem + hHw + hUp + hCores + hDrv + hProc + gap * (hasHw ? 6 : 5);
        float extra = limit - y - need;
        if (extra < 0)
        {
            float take = Math.Min(-extra, (hCpu - P(108)) + (hMem - P(88)));
            float t1 = Math.Min(take * 0.55f, hCpu - P(108));
            hCpu -= t1; hMem -= Math.Min(take - t1, hMem - P(88));
        }
        GraphCard(g, f, x, y, cw, hCpu, "2 min", d.HistCpu, Theme.Load(Avg(d.HistCpu, 5, d.Cpu)), d.Gpu >= 0 ? d.HistGpu : null, "CPU " + Fmt.N(d.Cpu, "0") + "%", "GPU " + Fmt.N(Math.Max(0, d.Gpu), "0") + "%");
        y += hCpu + gap;
        if (hasHw) { GpuDetails(g, f, x, y, cw, d.GpuHw); y += hHw + gap; }
        GraphCard(g, f, x, y, cw, hMem, "Memory  " + Fmt.Size(d.MemUsed) + " of " + Fmt.Size(d.MemTotal), d.HistMem, Theme.Load(d.MemPct), null, "in use " + Fmt.N(d.MemPct, "0") + "%", null);
        y += hMem + gap;
        // uptime, then one small bar per logical processor
        Draw.Text(g, "Uptime", f.Chip, Theme.Muted, x + P(10), y, P(70), hUp, 'L');
        Draw.Text(g, Up(d.Uptime) + "   (since " + DateTime.Now.Subtract(d.Uptime).ToString("g") + ")", f.Chip, Theme.Text, x + P(80), y, cw - P(90), hUp, 'L');
        y += hUp + gap;
        if (hCores > 0)
        {
            Draw.Hair(g, x + P(10), y, x + cw - P(10));
            Draw.Text(g, "Cores", f.PanelTitle, Theme.Text, x + P(10), y + P(4), P(100), P(20), 'L');
            Draw.Text(g, d.Cores.Length + " logical processors", f.Muted, Theme.Muted, x + P(100), y + P(4), cw - P(110), P(20), 'R');
            float cwid = (cw - P(20)) / perRow;
            for (int i = 0; i < d.Cores.Length; i++)
            {
                float cx = x + P(10) + (i % perRow) * cwid, cy = y + P(26) + (i / perRow) * P(16), bw = cwid - P(3), bh = P(12);
                Draw.FillRound(g, Theme.Track, cx, cy, bw, bh, P(2));
                float fh = (float)(bh * Math.Min(100, d.Cores[i]) / 100.0);
                if (fh > 0.5f) using (SolidBrush b = new SolidBrush(Theme.Load(d.Cores[i]))) g.FillRectangle(b, cx, cy + bh - fh, bw, fh);
            }
            y += hCores + gap;
        }
        Drives(g, f, x, y, cw, d); y += hDrv + gap;
        Processes(g, f, x, y, cw, hProc, d);
        return y + hProc + P(4);
    }

    private static void GraphCard(Graphics g, Fonts f, float x, float y, float w, float h, string title, double[] a, Color ca, double[] b, string la, string lb)
    {
        Draw.FillRound(g, Theme.Panel, x, y, w, h, P(10));
        Draw.Text(g, title, f.PanelTitle, Theme.Text, x + P(10), y + P(4), w * 0.6, P(22), 'L');
        double mx = 0;
        foreach (double v in a) mx = Math.Max(mx, v);
        if (b != null) foreach (double v in b) mx = Math.Max(mx, v);
        double scale = mx <= 25 ? 25 : (mx <= 50 ? 50 : 100);
        Draw.Text(g, "max " + scale + "%", f.Muted, Theme.Muted, x + w - P(70), y + P(4), P(60), P(22), 'R');
        if (la != null)
        {
            List<object[]> items = new List<object[]>();
            items.Add(new object[] { ca, la });
            if (b != null) items.Add(new object[] { Theme.Blue, lb });
            LegendLive(g, f, x + w - P(78), y + P(4), items);
        }
        float px = x + P(10), py = y + P(30), pw = w - P(20), ph = h - P(38);
        using (Pen guide = new Pen(Theme.A(Theme.PanelLine, 160), 1f))
            for (int i = 1; i < 4; i++) g.DrawLine(guide, px, py + ph * i / 4f, px + pw, py + ph * i / 4f);
        Series(g, a, px, py, pw, ph, scale, ca, true);
        if (b != null) Series(g, b, px, py, pw, ph, scale, Theme.Blue, false);
    }

    // legend items drawn from the right: a dot, a name and the value now ("CPU 23%")
    private static void LegendLive(Graphics g, Fonts f, float right, float y, List<object[]> items)
    {
        float rx = right;
        for (int i = items.Count - 1; i >= 0; i--)
        {
            string t = (string)items[i][1];
            float tw = g.MeasureString(t, f.Muted).Width;
            rx -= tw;
            Draw.Text(g, t, f.Muted, Theme.Text, rx, y, tw + P(4), P(22), 'L');
            using (SolidBrush sb = new SolidBrush((Color)items[i][0])) g.FillEllipse(sb, rx - P(9), y + P(8), P(6), P(6));
            rx -= P(20);
        }
    }

    private static void Series(Graphics g, double[] d, float x, float y, float w, float h, double max, Color c, bool fill)
    {
        if (d == null || d.Length < 2) return;
        PointF[] pts = GraphFast.Line(d, x, y, w, h, max, Sampler.HistLen);
        if (fill)
        {
            PointF[] area = GraphFast.Area(pts, y + h);
            using (SolidBrush fb = new SolidBrush(Theme.A(c, 40))) g.FillPolygon(fb, area);
        }
        using (Pen pn = Draw.Pen(c, P(1.5), true)) g.DrawLines(pn, pts);
    }

    private static void GpuDetails(Graphics g, Fonts f, float x, float y, float w, GpuSensors hw)
    {
        Draw.Hair(g, x + P(10), y, x + w - P(10));
        Draw.Text(g, "Graphics card", f.PanelTitle, Theme.Text, x + P(10), y + P(4), P(110), P(18), 'L');
        string note = ""; Color nc = Theme.Muted;
        if (!string.IsNullOrEmpty(hw.Throttle)) { note = "throttled: " + hw.Throttle; nc = Theme.Amber; }
        else if (hw.FanPct >= 0) note = "fan " + hw.FanPct + "%";
        Draw.Text(g, note, f.Muted, nc, x + P(110), y + P(4), w - P(120), P(18), 'R');
        List<object[]> cells = new List<object[]>();
        if (hw.TempC >= 0)
        {
            string tl = Health.GpuTempLevel(hw.TempC, hw.TempSlowdownC);
            Color tc = tl == "bad" ? Theme.Red : (tl == "warn" ? Theme.Amber : Theme.Text);
            double tmax = hw.TempSlowdownC > 0 ? hw.TempSlowdownC : 100;
            cells.Add(new object[] { "Temperature", hw.TempC + Fmt.Deg, tc, 100.0 * hw.TempC / tmax, Theme.Health(tl), "" });
        }
        if (hw.PowerW >= 0)
            cells.Add(new object[] { hw.PowerLimitW > 0 ? "Power, max " + Fmt.N(hw.PowerLimitW, "0") + " W" : "Power", Fmt.N(hw.PowerW, "0") + " W", Theme.Text, hw.PowerLimitW > 0 ? 100.0 * hw.PowerW / hw.PowerLimitW : 0, Theme.Teal, "" });
        if (hw.CoreMHz >= 0)
            cells.Add(new object[] { "Core clock", Fmt.Mhz(hw.CoreMHz), Theme.Text, hw.CoreMaxMHz > 0 ? 100.0 * hw.CoreMHz / hw.CoreMaxMHz : 0, Theme.Teal, "" });
        if (hw.MemMHz >= 0)
            cells.Add(new object[] { "Memory clock", Fmt.Mhz(hw.MemMHz), Theme.Text, hw.MemMaxMHz > 0 ? 100.0 * hw.MemMHz / hw.MemMaxMHz : 0, Theme.Teal, "" });
        float cw2 = (w - P(20) - P(16)) / 2f;
        for (int i = 0; i < cells.Count; i++)
        {
            object[] c = cells[i];
            float cx = x + P(10) + (i % 2) * (cw2 + P(16)), cy = y + P(28) + (i / 2) * P(44);
            // the value keeps its room; the label gets what is left (shortened with "..." if it must)
            float vw = g.MeasureString((string)c[1], f.Tile).Width;
            Draw.Text(g, (string)c[0], f.Muted, Theme.Muted, cx, cy, Math.Max(P(20), cw2 - vw - P(4)), P(16), 'L');
            Draw.Text(g, (string)c[1], f.Tile, (Color)c[2], cx, cy - P(2), cw2, P(22), 'R');
            float mh = Math.Max(3f, P(4)), my = cy + P(24);
            Draw.Pill(g, Theme.Track, cx, my, cw2, mh);
            double pct = (double)c[3];
            if (pct > 0.4) Draw.Pill(g, (Color)c[4], cx, my, Math.Max(mh, cw2 * Math.Min(100, pct) / 100.0), mh);
        }
    }

    public static string Up(TimeSpan t) { return t.TotalDays >= 1 ? (int)t.TotalDays + "d " + t.Hours + "h" : (t.TotalHours >= 1 ? (int)t.TotalHours + "h " + t.Minutes + "m" : t.Minutes + "m"); }

    // two buttons at the bottom of a page
    private static void Footer(Graphics g, Fonts f, int w, int h, PaintState st0, string id1, string t1, string id2, string t2)
    {
        PaintState st = st0 ?? cur;
        float x = P(12), cw = w - 2 * P(12), y = h - P(42), bw = (cw - P(8)) / 2f;
        string[] ids = { id1, id2 }; string[] ts = { t1, t2 };
        for (int i = 0; i < 2; i++)
        {
            Rectangle b = new Rectangle((int)(x + i * (bw + P(8))), (int)y, (int)bw, (int)P(30));
            if (st != null) st.Hit[ids[i]] = b;
            bool hv = st != null && st.Hover == ids[i];
            Draw.FillRound(g, hv ? Theme.Hover : Theme.Chip, b.X, b.Y, b.Width, b.Height, P(8));
            float tw = g.MeasureString(ts[i], f.Chip).Width, ic = P(14), gx = b.X + (b.Width - tw - ic - P(6)) / 2f;
            using (Pen pn = Draw.Pen(Theme.Muted, P(1.3), true)) Icon(g, ids[i], gx, b.Y + b.Height / 2f, ic, pn);
            Draw.Text(g, ts[i], f.Chip, Theme.Text, gx + ic + P(6), b.Y, tw + P(4), b.Height, 'L');
        }
    }
    private static PaintState cur;

    // clock = history, list = alerts log, bolt = speed test, window = the web dashboard
    private static void Icon(Graphics g, string id, float x, float cy, float s, Pen p)
    {
        if (id == "pg_over")
        {
            float r = s * 0.45f, cx = x + s / 2; g.DrawEllipse(p, cx - r, cy - r, 2 * r, 2 * r);
            g.DrawLine(p, cx, cy, cx, cy - r * 0.6f); g.DrawLine(p, cx, cy, cx + r * 0.5f, cy);
        }
        else if (id == "pg_alerts") { for (int i = -1; i <= 1; i++) { g.DrawLine(p, x + s * 0.3f, cy + i * s * 0.3f, x + s, cy + i * s * 0.3f); g.DrawLine(p, x, cy + i * s * 0.3f, x + s * 0.08f, cy + i * s * 0.3f); } }
        else if (id == "speed") g.DrawLines(p, new[] { new PointF(x + s * 0.6f, cy - s * 0.5f), new PointF(x + s * 0.2f, cy + s * 0.05f), new PointF(x + s * 0.55f, cy + s * 0.05f), new PointF(x + s * 0.35f, cy + s * 0.5f) });
        else { g.DrawRectangle(p, x, cy - s * 0.4f, s * 0.8f, s * 0.8f); g.DrawLine(p, x + s * 0.45f, cy - s * 0.05f, x + s, cy - s * 0.55f); g.DrawLine(p, x + s * 0.65f, cy - s * 0.55f, x + s, cy - s * 0.55f); g.DrawLine(p, x + s, cy - s * 0.55f, x + s, cy - s * 0.2f); }
    }

    private static void Drives(Graphics g, Fonts f, float x, float y, float w, Snapshot d)
    {
        Draw.Hair(g, x + P(10), y, x + w - P(10));
        Draw.Text(g, "Drives", f.PanelTitle, Theme.Text, x + P(10), y + P(4), P(100), P(20), 'L');
        float ry = y + P(26);
        foreach (DriveRow r in d.Drives)
        {
            double used = r.Total > 0 ? 100.0 * (r.Total - r.Free) / r.Total : 0;
            Draw.Text(g, r.Name, f.Chip, Theme.Text, x + P(10), ry, P(40), P(14), 'L');
            Draw.Text(g, Fmt.Size(r.Free) + " free of " + Fmt.Size(r.Total), f.Muted, Theme.Muted, x + P(50), ry, w - P(60), P(14), 'R');
            float mh = Math.Max(3f, P(3));
            Draw.Pill(g, Theme.Track, x + P(10), ry + P(15), w - P(20), mh);
            Color c = r.Total > 0 && r.Free / r.Total < 0.10 ? (r.Free / r.Total < 0.05 ? Theme.Red : Theme.Amber) : Theme.Teal;
            Draw.Pill(g, c, x + P(10), ry + P(15), Math.Max(mh, (w - P(20)) * used / 100.0), mh);
            ry += P(20);
        }
        if (d.HasBattery && d.BatteryPct >= 0)
        {
            bool low = !d.Charging && d.BatteryPct <= Math.Max(5, AppSettings.Num("BatteryLowPct"));
            Draw.Text(g, "Battery", f.Chip, Theme.Text, x + P(10), ry, P(60), P(14), 'L');
            Draw.Text(g, Fmt.N(d.BatteryPct, "0") + "%" + (d.Charging ? ", charging" : ", on battery"), f.Muted, low ? Theme.Amber : Theme.Muted, x + P(60), ry, w - P(70), P(14), 'R');
            float mh = Math.Max(3f, P(3));
            Draw.Pill(g, Theme.Track, x + P(10), ry + P(15), w - P(20), mh);
            Draw.Pill(g, low ? (d.BatteryPct <= 10 ? Theme.Red : Theme.Amber) : Theme.Teal, x + P(10), ry + P(15), Math.Max(mh, (w - P(20)) * d.BatteryPct / 100.0), mh);
        }
    }

    private static void Processes(Graphics g, Fonts f, float x, float y, float w, float h, Snapshot d)
    {
        Draw.Hair(g, x + P(10), y, x + w - P(10));
        float half = (w - P(20)) / 2f;
        Draw.Text(g, "Top processes", f.PanelTitle, Theme.Text, x + P(10), y + P(4), half, P(20), 'L');
        Draw.Text(g, "by CPU", f.Muted, Theme.Muted, x + P(10), y + P(4), half - P(6), P(20), 'R');
        Draw.Text(g, "by RAM", f.Muted, Theme.Muted, x + P(10) + half, y + P(4), half, P(20), 'R');
        int rows = (int)Math.Max(0, Math.Min(6, (h - P(28)) / P(18)));
        for (int i = 0; i < rows; i++)
        {
            float ry = y + P(26) + i * P(18);
            if (i < d.TopCpu.Count)
            {
                Draw.Text(g, d.TopCpu[i].Name, f.Chip, Theme.Text, x + P(10), ry, half - P(56), P(18), 'L');
                Draw.Text(g, Fmt.N(d.TopCpu[i].Value, "0.0") + "%", f.Chip, Theme.Muted, x + P(10), ry, half - P(6), P(18), 'R');
            }
            if (i < d.TopRam.Count)
            {
                Draw.Text(g, d.TopRam[i].Name, f.Chip, Theme.Text, x + P(10) + half, ry, half - P(60), P(18), 'L');
                Draw.Text(g, Fmt.Size(d.TopRam[i].Value), f.Chip, Theme.Muted, x + P(10) + half, ry, half, P(18), 'R');
            }
        }
    }

    // --- System | Network, as text with a thin line under the open one; a dot when that page has a problem
    private static void Tabs(Graphics g, int w, Fonts f, PaintState st)
    {
        string[] tabs = { "System", "Network", "About" };
        float tw = (w - P(24)) / 3f, y = P(208);
        Draw.Hair(g, P(12), P(237), w - P(12));
        for (int i = 0; i < 3; i++)
        {
            float x = P(12) + i * tw;
            bool on = st.Tab == tabs[i];
            st.Hit["tab_" + tabs[i]] = new Rectangle((int)x, (int)y, (int)tw, (int)P(30));
            Color c = on ? Theme.Text : (st.Hover == "tab_" + tabs[i] ? Theme.Text : Theme.Muted);
            Draw.Text(g, tabs[i], f.PanelTitle, c, x, y, tw, P(28), 'C');
            if (on) using (SolidBrush b = new SolidBrush(Theme.Text)) g.FillRectangle(b, x + tw / 2 - P(26), P(235), P(52), P(2));
            if (tabs[i] == "Network" && st.Net != null && (st.Net.InOutage || !st.Net.InetOk))
                using (SolidBrush b = new SolidBrush(Theme.Red)) g.FillEllipse(b, x + tw / 2 + P(34), y + P(10), P(6), P(6));
        }
    }

    private static string Ms(double v) { return v < 0 ? "no answer" : (v < 10 ? Fmt.N(v, "0.0") : Fmt.N(v, "0")) + " ms"; }

    private static float NetworkView(Graphics g, int w, int h, Fonts f, Snapshot d, PaintState st)
    {
        st.ContentH = 0; st.ViewH = 0;
        NetState n = st.Net ?? new NetState();
        float x = P(12), cw = w - 2 * P(12), y = P(246), gap = P(8);
        if (n.Off)
        {
            Draw.Text(g, "Network monitoring is off", f.Title, Theme.Text, x, y + P(10), cw, P(24), 'L');
            Draw.Text(g, "Pings, devices, Wi-Fi, DNS and speed tests are paused. Switch them on in Settings > Network.", f.Chip, Theme.Muted, x, y + P(36), cw, P(40), 'L');
            return y + P(80);
        }

        // connection
        Draw.FillRound(g, Theme.Panel, x, y, cw, P(62), P(10));
        string name = !n.LinkUp ? "Not connected" : (n.AdapterType == "Wi-Fi" ? (n.Ssid != "" ? n.Ssid : "Wi-Fi") : n.AdapterType);
        Draw.Text(g, name, f.PanelTitle, n.LinkUp ? Theme.Text : Theme.Red, x + P(10), y + P(4), cw * 0.55, P(20), 'L');
        string right = "";
        if (n.AdapterType == "Wi-Fi" && n.Signal >= 0) right = "signal " + n.Signal + "%" + (n.Band != "" ? "   " + n.Band : "") + (n.Channel > 0 ? "   ch " + n.Channel : "");
        else if (n.LinkMbps > 0) right = n.LinkMbps >= 1000 ? Fmt.N(n.LinkMbps / 1000.0, "0.#") + " Gbps link" : n.LinkMbps + " Mbps link";
        Draw.Text(g, right, f.Muted, Theme.Muted, x + cw * 0.4, y + P(4), cw * 0.6 - P(10), P(20), 'R');
        Draw.Text(g, n.Adapter, f.Muted, Theme.Muted, x + P(10), y + P(22), cw - P(20), P(18), 'L');
        Draw.Text(g, n.LinkUp ? "IP " + n.Ip + "    gateway " + n.Gateway : "No network adapter with a connection", f.Muted, Theme.Muted, x + P(10), y + P(39), cw - P(20), P(18), 'L');
        y += P(62) + gap;

        // three readouts
        float tw = cw / 3f;
        string[] lab = { "Router ping", n.InetVia == "tcp" && n.InetOk ? "Internet (web check)" : "Internet ping", "Last speed test" };
        string speed = n.LastSpeed != null && n.LastSpeed.DownMbps >= 0 ? Fmt.N(n.LastSpeed.DownMbps, n.LastSpeed.DownMbps < 100 ? "0.0" : "0") + " Mbps" : "none yet";
        string[] val = { Ms(n.RouterMs), Ms(n.InetMs), speed };
        Color[] col = { n.RouterOk || !n.LinkUp ? Theme.Text : Theme.Red, n.InetOk ? Theme.Text : Theme.Red, Theme.Text };
        double slow = AppSettings.Num("SlowLimit");
        if (n.LastSpeed != null && n.LastSpeed.DownMbps >= 0 && slow > 0 && n.LastSpeed.DownMbps < slow) col[2] = Theme.Amber;
        for (int i = 0; i < 3; i++)
        {
            Draw.Text(g, lab[i], f.Muted, Theme.Muted, x + i * tw + P(4), y, tw - P(8), P(16), 'L');
            Draw.Text(g, val[i], f.Tile, col[i], x + i * tw + P(4), y + P(15), tw - P(8), P(26), 'L');
        }
        y += P(44) + P(2);
        if (n.InOutage)
        {
            Draw.FillRound(g, Theme.A(Theme.Red, 46), x, y, cw, P(22), P(8));
            Draw.Text(g, "Down for " + NetMonitor.Dur(DateTime.Now - n.OutageSince) + "  (" + n.OutageCause + ")", f.Chip, Theme.Red, x + P(10), y, cw - P(20), P(22), 'L');
        }
        else Draw.Text(g, n.OutagesToday == 0 ? "No outages today" : n.OutagesToday + (n.OutagesToday == 1 ? " outage" : " outages") + " today, last at " + n.LastOutageText, f.Muted, Theme.Muted, x + P(4), y, cw - P(8), P(22), 'L');
        y += P(22) + gap;

        // data used since the start of the billing period
        double pd, pu, td, tu; Usage.Totals(out pd, out pu, out td, out tu);
        double limGB = AppSettings.Num("DataLimitGB");
        float dh = limGB > 0 ? P(50) : P(40);
        Draw.FillRound(g, Theme.Panel, x, y, cw, dh, P(10));
        Draw.Text(g, "Data since " + Usage.PeriodStart().ToString("d MMM"), f.Muted, Theme.Muted, x + P(10), y + P(3), cw * 0.5, P(16), 'L');
        Draw.Text(g, "today \u2193 " + Fmt.Size(td) + "  \u2191 " + Fmt.Size(tu), f.Muted, Theme.Muted, x + cw * 0.45, y + P(3), cw * 0.55 - P(10), P(16), 'R');
        Draw.Text(g, "\u2193 " + Fmt.Size(pd) + "     \u2191 " + Fmt.Size(pu), f.PanelTitle, Theme.Text, x + P(10), y + P(18), cw * 0.6, P(20), 'L');
        if (limGB > 0)
        {
            double used = (pd + pu) / 1073741824.0, pct = 100.0 * used / limGB;
            Color lc = pct >= 100 ? Theme.Red : (pct >= 80 ? Theme.Amber : Theme.Teal);
            Draw.Text(g, Fmt.N(pct, "0") + "% of " + Fmt.N(limGB, "0") + " GB", f.Muted, pct >= 80 ? lc : Theme.Muted, x + cw * 0.5, y + P(18), cw * 0.5 - P(10), P(20), 'R');
            Draw.Pill(g, Theme.Track, x + P(10), y + P(40), cw - P(20), P(4));
            Draw.Pill(g, lc, x + P(10), y + P(40), Math.Max(P(4), (cw - P(20)) * Math.Min(100, pct) / 100.0), P(4));
        }
        y += dh + gap;

        // traffic of the last 2 minutes
        float th = P(84);
        Draw.FillRound(g, Theme.Panel, x, y, cw, th, P(10));
        Draw.Text(g, "Traffic", f.PanelTitle, Theme.Text, x + P(10), y + P(2), cw * 0.5, P(22), 'L');
        double tm = 1024; foreach (double v in d.HistDown) tm = Math.Max(tm, v); foreach (double v in d.HistUp) tm = Math.Max(tm, v);
        Draw.Text(g, "max " + Fmt.Speed(tm), f.Muted, Theme.Muted, x + cw - P(90), y + P(2), P(80), P(22), 'R');
        List<object[]> tl = new List<object[]>();
        tl.Add(new object[] { Theme.Teal, "\u2193 " + Fmt.Speed(d.Down) }); tl.Add(new object[] { Theme.Blue, "\u2191 " + Fmt.Speed(d.Up) });
        LegendLive(g, f, x + cw - P(96), y + P(2) - P(2), tl);
        float px = x + P(10), pw = cw - P(20), qy = y + P(26), qh = th - P(32);
        Series(g, d.HistDown, px, qy, pw, qh, tm * 1.1, Theme.Teal, true);
        Series(g, d.HistUp, px, qy, pw, qh, tm * 1.1, Theme.Blue, false);
        y += th + gap;

        // Devices | Wi-Fi | DNS | Speed
        string[] views = { "Devices", "Wi-Fi", "DNS", "Speed" };
        float vw = cw / 4f;
        for (int i = 0; i < 4; i++)
        {
            bool on = st.NetView == views[i];
            st.Hit["nv_" + views[i]] = new Rectangle((int)(x + i * vw), (int)y, (int)vw, (int)P(26));
            Draw.Text(g, views[i], f.Chip, on || st.Hover == "nv_" + views[i] ? Theme.Text : Theme.Muted, x + i * vw, y, vw, P(24), 'C');
            if (on) using (SolidBrush b = new SolidBrush(Theme.Text)) g.FillRectangle(b, x + i * vw + vw / 2 - P(20), y + P(24), P(40), P(2));
        }
        Draw.Hair(g, x, y + P(26), x + cw);
        y += P(30);
        float ph = Math.Max(P(150), h - P(50) - y);
        if (st.NetView == "Wi-Fi") WifiPanel(g, f, x, y, cw, ph, n, st);
        else if (st.NetView == "DNS") DnsPanel(g, f, x, y, cw, ph, st);
        else if (st.NetView == "Speed") SpeedPanel(g, f, x, y, cw, ph, n, st);
        else DevicesPanel(g, f, x, y, cw, ph, st);
        return y + ph + P(4);
    }


    // a header line with an action on the right, then a scrolling list of rows
    private static void PanelHead(Graphics g, Fonts f, float x, float y, float w, string text, string actId, string actText, PaintState st)
    {
        Draw.Text(g, text, f.Muted, Theme.Muted, x + P(4), y, w * 0.7, P(20), 'L');
        if (actId != null)
        {
            Rectangle r = new Rectangle((int)(x + w - P(100)), (int)y, (int)P(96), (int)P(20));
            st.Hit[actId] = r;
            Draw.Text(g, actText, f.Chip, st.Hover == actId ? Theme.Teal : Theme.Text, r.X, r.Y, r.Width, r.Height, 'R');
        }
    }

    private delegate void RowPainter(int i, float ry);

    private static void List(Graphics g, float x, float y, float w, float h, int count, float rowH, PaintState st, RowPainter row)
    {
        st.ContentH = count * rowH; st.ViewH = h;
        st.ListRect = new Rectangle((int)(x - P(4)), (int)y, (int)(w + P(8)), (int)h);
        st.Scroll = Math.Max(0, Math.Min(st.Scroll, Math.Max(0, st.ContentH - st.ViewH)));
        System.Drawing.Drawing2D.GraphicsState saved = g.Save();
        g.SetClip(new RectangleF(x - P(4), y, w + P(8), h), System.Drawing.Drawing2D.CombineMode.Intersect);
        for (int i = 0; i < count; i++)
        {
            float ry = y + i * rowH - st.Scroll;
            if (ry + rowH < y || ry > y + h) continue;
            row(i, ry);
        }
        g.Restore(saved);
        if (st.ContentH > st.ViewH)
        {
            float tb = Math.Max(P(24), h * h / st.ContentH), ty = y + (h - tb) * st.Scroll / (st.ContentH - st.ViewH);
            Draw.FillRound(g, Theme.A(Theme.Muted, 90), x + w + P(2), ty, P(3), tb, P(1.5));
        }
    }

    private static void DevicesPanel(Graphics g, Fonts f, float x, float y, float w, float h, PaintState st)
    {
        List<Device> all = Devices.All();
        DateTime fresh = Devices.ScannedAt == DateTime.MinValue ? DateTime.MinValue : Devices.ScannedAt.AddSeconds(-90);
        all.Sort(delegate(Device a, Device b)
        {
            bool oa = a.LastSeen >= fresh, ob = b.LastSeen >= fresh;
            if (oa != ob) return oa ? -1 : 1;
            return string.Compare(Label(a), Label(b), StringComparison.OrdinalIgnoreCase);
        });
        int online = 0; foreach (Device v in all) if (v.LastSeen >= fresh) online++;
        string head = Devices.Busy ? "Looking for devices..." : (Devices.ScannedAt == DateTime.MinValue ? all.Count + " known devices" : online + " of " + all.Count + " online, checked " + Devices.ScannedAt.ToString("t"));
        PanelHead(g, f, x, y, w, head, Devices.Busy ? null : "nv_scan", "Scan now", st);
        float ly = y + P(24);
        List(g, x, ly, w, h - P(24), all.Count, P(34), st, delegate(int i, float ry)
        {
            Device v = all[i];
            bool on = v.LastSeen >= fresh, isNew = (DateTime.Now - v.FirstSeen).TotalHours < 24;
            Rectangle r = new Rectangle((int)x, (int)ry, (int)w, (int)P(34));
            if (ry >= ly - 1 && ry + P(34) <= ly + h - P(24) + 1) st.Hit["dev:" + v.Mac] = r;
            if (st.Hover == "dev:" + v.Mac) Draw.FillRound(g, Theme.Hover, r.X, r.Y + P(1), r.Width, r.Height - P(2), P(6));
            using (SolidBrush b = new SolidBrush(on ? Theme.Teal : Theme.Off)) g.FillEllipse(b, x + P(6), ry + P(9), P(6), P(6));
            Draw.Text(g, Label(v), f.Chip, on ? Theme.Text : Theme.Muted, x + P(18), ry + P(2), w - P(90), P(16), 'L');
            string sub = v.Ip + (v.Guess != "" ? "   " + v.Guess : "") + (v.Name != "" && v.Hostname != "" ? "   " + v.Hostname : "");
            Draw.Text(g, sub, f.Muted, Theme.Muted, x + P(18), ry + P(17), w - P(26), P(14), 'L');
            if (st.Hover == "dev:" + v.Mac) Draw.Text(g, "Name it", f.Muted, Theme.Teal, x + w - P(70), ry + P(2), P(64), P(16), 'R');
            else if (isNew) Draw.Text(g, "new", f.Muted, Theme.Amber, x + w - P(70), ry + P(2), P(64), P(16), 'R');
            else if (!on && v.LastSeen > DateTime.MinValue) Draw.Text(g, "seen " + v.LastSeen.ToString("d MMM"), f.Muted, Theme.Muted, x + w - P(90), ry + P(2), P(84), P(16), 'R');
        });
        if (all.Count == 0 && !Devices.Busy) Draw.Text(g, "No devices yet: press Scan now", f.Chip, Theme.Muted, x + P(4), ly, w, P(20), 'L');
    }

    public static string Label(Device v) { return v.Name != "" ? v.Name : (v.Hostname != "" ? v.Hostname : (v.Guess != "" ? v.Guess + " device" : "Unknown device")); }

    private static void WifiPanel(Graphics g, Fonts f, float x, float y, float w, float h, NetState n, PaintState st)
    {
        List<WifiNet> nets = WifiScan.Nets;
        string head = WifiScan.Busy ? "Scanning..." : (WifiScan.At == DateTime.MinValue ? "Nearby networks" : nets.Count + " networks nearby, " + WifiScan.At.ToString("t"));
        PanelHead(g, f, x, y, w, head, WifiScan.Busy ? null : "nv_wscan", "Scan now", st);
        float ly = y + P(22);
        if (WifiScan.Advice != "" && nets.Count > 0) { Draw.Text(g, WifiScan.Advice, f.Chip, Theme.Teal, x + P(4), ly, w, P(18), 'L'); ly += P(22); }
        if (nets.Count == 0 && !WifiScan.Busy) { Draw.Text(g, WifiScan.At == DateTime.MinValue ? "Scanning shortly..." : "No Wi-Fi networks found (is Wi-Fi switched on?)", f.Chip, Theme.Muted, x + P(4), ly, w, P(20), 'L'); return; }
        List(g, x, ly, w, y + h - ly, nets.Count, P(22), st, delegate(int i, float ry)
        {
            WifiNet wn = nets[i];
            bool mine = n.Ssid != "" && wn.Ssid == n.Ssid;
            Draw.Text(g, wn.Ssid + (mine ? "  (connected)" : ""), f.Chip, mine ? Theme.Teal : Theme.Text, x + P(4), ry, w * 0.5, P(20), 'L');
            Draw.Text(g, wn.Band + "  ch " + wn.Channel, f.Muted, Theme.Muted, x + w * 0.48, ry, w * 0.25, P(20), 'L');
            Draw.Pill(g, Theme.Track, x + w - P(90), ry + P(8), P(54), P(4));
            Draw.Pill(g, wn.Signal >= 60 ? Theme.Teal : (wn.Signal >= 35 ? Theme.Amber : Theme.Red), x + w - P(90), ry + P(8), Math.Max(P(4), P(54) * wn.Signal / 100.0), P(4));
            Draw.Text(g, wn.Signal + "%", f.Muted, Theme.Muted, x + w - P(34), ry, P(32), P(20), 'R');
        });
    }

    private static void DnsPanel(Graphics g, Fonts f, float x, float y, float w, float h, PaintState st)
    {
        List<DnsServer> l = DnsCheck.Servers;
        string head = DnsCheck.Busy ? "Checking..." : (DnsCheck.At == DateTime.MinValue ? "DNS servers of this connection" : "DNS servers, checked " + DnsCheck.At.ToString("t"));
        PanelHead(g, f, x, y, w, head, DnsCheck.Busy ? null : "nv_dns", "Check now", st);
        float ly = y + P(24);
        int bad = 0; foreach (DnsServer s in l) if (s.Done && s.Ms < 0) bad++;
        List(g, x, ly, w, h - P(24) - P(40), l.Count, P(34), st, delegate(int i, float ry)
        {
            DnsServer s = l[i];
            Draw.Text(g, s.Ip, f.Chip, Theme.Text, x + P(4), ry + P(2), w * 0.6, P(16), 'L');
            Draw.Text(g, s.Kind, f.Muted, Theme.Muted, x + P(4), ry + P(17), w * 0.7, P(14), 'L');
            string r = !s.Done ? "checking..." : (s.Ms < 0 ? "no answer" : Fmt.N(s.Ms, "0") + " ms");
            Draw.Text(g, r, f.Chip, s.Done && s.Ms < 0 ? Theme.Red : Theme.Text, x + w - P(110), ry + P(2), P(106), P(16), 'R');
        });
        string note = l.Count == 0 ? "No DNS servers found for this connection." : (bad == l.Count && DnsCheck.At > DateTime.MinValue ? "No DNS server answers: websites will not open even if the connection is up." : (bad > 0 ? "One server does not answer; the others take over." : (DnsCheck.At > DateTime.MinValue ? "All servers answer." : "")));
        Draw.Text(g, note, f.Muted, bad > 0 ? Theme.Amber : Theme.Muted, x + P(4), y + h - P(36), w - P(8), P(32), 'L');
    }

    private static void SpeedPanel(Graphics g, Fonts f, float x, float y, float w, float h, NetState n, PaintState st)
    {
        SpeedResult r = n.LastSpeed;
        PanelHead(g, f, x, y, w, n.SpeedRunning ? "Testing..." : (AppSettings.Bool("AutoSpeedTest") ? "Next automatic test " + n.NextAuto.ToString("t") : "Automatic tests are off (Settings)"), n.SpeedRunning ? null : "speed", "Run now", st);
        float ly = y + P(24);
        if (r != null && r.DownMbps >= 0)
        {
            string up = r.UpMbps >= 0 ? "     \u2191 " + Fmt.N(r.UpMbps, "0.0") + " Mbps" : "";
            Draw.Text(g, "\u2193 " + Fmt.N(r.DownMbps, "0.0") + " Mbps" + up, f.Title, Theme.Text, x + P(4), ly, w, P(22), 'L');
            Draw.Text(g, "last test " + r.At.ToString("g") + (r.Source == "auto" ? ", automatic" : ""), f.Muted, Theme.Muted, x + P(4), ly + P(22), w, P(16), 'L');
        }
        else Draw.Text(g, r != null && r.Error != "" ? "The last test failed: " + r.Error : "No test yet", f.Chip, Theme.Muted, x + P(4), ly, w, P(36), 'L');
        ly += P(46);
        List<double[]> hist = SpeedHistory.Recent(16);
        if (hist.Count == 0) return;
        double slow = AppSettings.Num("SlowLimit"), mx = Math.Max(slow, 1);
        foreach (double[] v in hist) mx = Math.Max(mx, v[0]);
        float bh = y + h - ly - P(20), bw = Math.Min(P(18), (w - P(8)) / hist.Count - P(4));
        Draw.Text(g, "recent results (red: below your " + Fmt.N(slow, "0") + " Mbps limit)", f.Muted, Theme.Muted, x + P(4), y + h - P(18), w, P(16), 'L');
        for (int i = 0; i < hist.Count; i++)
        {
            float bx = x + P(4) + i * (bw + P(4)), hh = (float)(bh * hist[i][0] / mx);
            Draw.FillRound(g, slow > 0 && hist[i][0] < slow ? Theme.Red : Theme.Teal, bx, ly + bh - hh, bw, Math.Max(P(2), hh), P(2));
        }
        if (slow > 0)
        {
            float sy = ly + bh - (float)(bh * slow / mx);
            using (Pen dp = new Pen(Theme.A(Theme.Red, 160), 1f)) { dp.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash; g.DrawLine(dp, x, sy, x + w, sy); }
        }
    }

    private static void Legend(Graphics g, Fonts f, float lx, float y, Color a, string la, Color b, string lb)
    {
        using (SolidBrush sb = new SolidBrush(a)) g.FillEllipse(sb, lx, y + P(12), P(6), P(6));
        Draw.Text(g, la, f.Muted, Theme.Muted, lx + P(9), y + P(4), P(48), P(22), 'L');
        using (SolidBrush sb = new SolidBrush(b)) g.FillEllipse(sb, lx + P(58), y + P(12), P(6), P(6));
        Draw.Text(g, lb, f.Muted, Theme.Muted, lx + P(67), y + P(4), P(52), P(22), 'L');
    }

    private static void PingSeries(Graphics g, double[] d, float x, float y, float w, float h, double max, Color c)
    {
        if (d == null || d.Length < 2) return;
        double[] v = new double[d.Length];
        for (int i = 0; i < d.Length; i++) v[i] = Math.Min(max, Math.Max(0, d[i]));
        PointF[] pts = GraphFast.Line(v, x, y, w, h, max, NetMonitor.HistLen);
        using (Pen pn = Draw.Pen(c, P(1.5), true)) g.DrawLines(pn, pts);
        using (Pen red = new Pen(Theme.Red, Math.Max(1f, P(1.5))))
            for (int i = 0; i < d.Length; i++) if (d[i] < 0) g.DrawLine(red, pts[i].X, y + h - P(6), pts[i].X, y + h);
    }
}
