// DeskWidget.cs - the desktop strip: CPU, GPU, RAM, download, upload and (optionally) the date and time, on the
// desktop above the wallpaper and below every program, with no taskbar button. A port of DesktopWidget.ps1.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;

public sealed class DeskWidget : IDisposable
{
    private sealed class Slot { public string K; public float Icon, LabX, ValX, ValW, Right, DateX, DateW; }

    private readonly Func<Snapshot> data;
    private readonly Action openDashboard;
    private readonly Action closeRequest;
    private DesktopWidgetForm form;
    private Timer tick, hold, anim;
    private ContextMenuStrip menu;
    private IntPtr host = IntPtr.Zero;
    private double scale = 1.0;

    // layout, measured once per scale / clock setting / language
    private string layKey = "";
    private List<Slot> slots = new List<Slot>();
    private int W, H; private float pad, grip, icon;
    private Font valFont, labFont;

    // mouse
    private bool down, onGrip, moved, lifted, hover;
    private Point downCursor, lastCursor, fromLoc;
    private string hint = ""; private DateTime hintUntil = DateTime.MinValue;
    private Point animFrom, animTo; private int animStep;

    public DeskWidget(Func<Snapshot> data, Action openDashboard, Action closeRequest) { this.data = data; this.openDashboard = openDashboard; this.closeRequest = closeRequest; }

    public bool Shown { get { return form != null && !form.IsDisposed && form.Visible; } }

    private float P(double v) { return (float)(v * scale); }

    // ------------------------------------------------------------- layout
    private void Layout()
    {
        string key = scale + "|" + AppSettings.Bool("DeskClock") + "|" + System.Globalization.CultureInfo.CurrentCulture.Name;
        if (key == layKey && valFont != null) return;
        layKey = key;
        if (valFont != null) valFont.Dispose();
        if (labFont != null) labFont.Dispose();
        using (Fonts f = new Fonts(scale))
        {
            valFont = new Font(f.Num.FontFamily, f.Num.Size * 1.18f, f.Num.Style, GraphicsUnit.Pixel);
            labFont = new Font(f.Chip.FontFamily, f.Chip.Size, f.Chip.Style, GraphicsUnit.Pixel);
        }
        float wPct, wSpd, wTime = 0, wDate = 0;
        Dictionary<string, float> wLab = new Dictionary<string, float>();
        using (Bitmap tmp = new Bitmap(4, 4)) using (Graphics g = Graphics.FromImage(tmp))
        {
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            StringFormat fmt = StringFormat.GenericTypographic;
            wPct = (float)Math.Ceiling(g.MeasureString("100%", valFont, 1000, fmt).Width) + 2;
            wSpd = (float)Math.Ceiling(g.MeasureString("999.9 MB/s", valFont, 1000, fmt).Width) + 2;
            foreach (string t in new[] { "CPU", "GPU", "RAM" }) wLab[t] = (float)Math.Ceiling(g.MeasureString(t, labFont, 1000, fmt).Width) + 1;
            foreach (int hh in new[] { 0, 10, 12, 22 }) wTime = Math.Max(wTime, g.MeasureString(new DateTime(2000, 1, 1, hh, 58, 0).ToString("t"), valFont, 1000, fmt).Width);
            for (int mo = 1; mo <= 12; mo++) for (int dy = 22; dy <= 28; dy++)
                wDate = Math.Max(wDate, g.MeasureString(new DateTime(2026, mo, dy).ToString("ddd d MMM"), labFont, 1000, fmt).Width);
            wTime = (float)Math.Ceiling(wTime) + 2; wDate = (float)Math.Ceiling(wDate) + 2;
        }
        icon = (int)P(14); float gap = (int)P(5), sep = (int)P(16); pad = (int)P(12); grip = (int)P(18);
        slots = new List<Slot>();
        float x = pad + grip;
        foreach (string t in new[] { "CPU", "GPU", "RAM" })
        {
            Slot s = new Slot(); s.K = t; s.Icon = x; s.LabX = x + icon + gap; s.ValX = s.LabX + wLab[t] + gap; s.ValW = wPct; slots.Add(s);
            x = s.ValX + wPct + sep;
        }
        foreach (string t in new[] { "Down", "Up" })
        {
            Slot s = new Slot(); s.K = t; s.Icon = x; s.ValX = x + icon + gap; s.ValW = wSpd; s.Right = s.ValX + wSpd; slots.Add(s);
            x = s.Right + sep;
        }
        if (AppSettings.Bool("DeskClock"))
        {
            Slot s = new Slot(); s.K = "Clock"; s.Icon = x; s.ValX = x + icon + gap; s.ValW = wTime; s.DateX = s.ValX + wTime + gap; s.DateW = wDate; slots.Add(s);
            x = s.DateX + wDate + sep;
        }
        W = (int)(x - sep + pad); H = (int)P(38);
    }

    public Size SizeNow { get { Layout(); return new Size(W, H); } }

    // ------------------------------------------------------------- drawing
    private static void Icon(Graphics g, string k, float x, float cy, float s, Pen pen)
    {
        if (k == "CPU")
        {
            float o = s * 0.22f, b = s - 2 * o, i = b * 0.36f;
            g.DrawRectangle(pen, x + o, cy - b / 2, b, b);
            g.DrawRectangle(pen, x + o + (b - i) / 2, cy - i / 2, i, i);
            foreach (float f in new[] { 0.3f, 0.7f })
            {
                float px = x + o + b * f, py = cy - b / 2 + b * f;
                g.DrawLine(pen, px, cy - b / 2 - o * 0.8f, px, cy - b / 2); g.DrawLine(pen, px, cy + b / 2, px, cy + b / 2 + o * 0.8f);
                g.DrawLine(pen, x + o * 0.2f, py, x + o, py); g.DrawLine(pen, x + o + b, py, x + o + b + o * 0.8f, py);
            }
        }
        else if (k == "GPU")
        {
            float hh = s * 0.62f, r = hh * 0.30f;
            g.DrawRectangle(pen, x, cy - hh / 2, s, hh);
            g.DrawEllipse(pen, x + s * 0.36f - r, cy - r, 2 * r, 2 * r);
            g.DrawLine(pen, x + s * 0.68f, cy - hh * 0.2f, x + s * 0.84f, cy - hh * 0.2f);
            g.DrawLine(pen, x + s * 0.68f, cy + hh * 0.2f, x + s * 0.84f, cy + hh * 0.2f);
        }
        else if (k == "RAM")
        {
            float hh = s * 0.5f;
            g.DrawRectangle(pen, x, cy - hh / 2 - s * 0.06f, s, hh);
            foreach (float f in new[] { 0.2f, 0.5f, 0.8f }) g.DrawLine(pen, x + s * f, cy + hh / 2 - s * 0.06f, x + s * f, cy + hh / 2 + s * 0.12f);
        }
        else if (k == "Clock")
        {
            float r = s * 0.44f, cx = x + s / 2;
            g.DrawEllipse(pen, cx - r, cy - r, 2 * r, 2 * r);
            g.DrawLine(pen, cx, cy, cx, cy - r * 0.6f); g.DrawLine(pen, cx, cy, cx + r * 0.45f, cy);
        }
        else
        {
            float cx = x + s / 2, dir = k == "Down" ? 1 : -1;
            g.DrawLine(pen, cx, cy - dir * s * 0.42f, cx, cy + dir * s * 0.38f);
            g.DrawLine(pen, cx - s * 0.3f, cy + dir * s * 0.08f, cx, cy + dir * s * 0.38f);
            g.DrawLine(pen, cx + s * 0.3f, cy + dir * s * 0.08f, cx, cy + dir * s * 0.38f);
        }
    }

    private static readonly int[][] Halo = { new[] { 1, 1 }, new[] { 1, 0 }, new[] { 0, 1 }, new[] { -1, 0 } };

    private static void Txt(Graphics g, string t, Font f, Color c, Color? shadow, float x, float y, float w, float h)
    {
        if (shadow.HasValue) foreach (int[] o in Halo) Draw.Text(g, t, f, shadow.Value, x + o[0], y + o[1], w, h, 'L');
        Draw.Text(g, t, f, c, x, y, w, h, 'L');
    }

    public Bitmap Render(bool isLifted)
    {
        Layout();
        Snapshot d = data() ?? new Snapshot();
        bool clear = AppSettings.Str("DeskStyle") == "Transparent";
        Bitmap bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.Clear(Color.Transparent);
            using (GraphicsPath path = Draw.Round(1, 1, W - 2, H - 2, P(12)))
            {
                if (clear)
                {
                    // nothing visible: an almost invisible fill only so that the whole strip can be clicked
                    using (SolidBrush b = new SolidBrush(isLifted ? Theme.A(Theme.Bg, 90) : Color.FromArgb(1, 0, 0, 0))) g.FillPath(b, path);
                }
                else
                {
                    int alpha = AppSettings.Bool("Glass") ? (int)(255 * AppSettings.Num("GlassOpacity")) : 242;
                    using (SolidBrush b = new SolidBrush(Theme.A(Theme.Bg, alpha))) g.FillPath(b, path);
                }
                if (isLifted) using (Pen bp = new Pen(Theme.A(Theme.Text, 170), P(1.5))) g.DrawPath(bp, path);
                else if (!clear) using (Pen bp = new Pen(Theme.Light ? Color.FromArgb(40, 0, 0, 0) : Color.FromArgb(34, 255, 255, 255), 1f)) g.DrawPath(bp, path);
            }
            float cy = H / 2f;
            Color? shadow = null; Color txt = Theme.Text, mut = Theme.Muted;
            if (clear && !isLifted) { shadow = Theme.A(Theme.Bg, 175); mut = Theme.A(Theme.Text, 205); }

            // the grip: two columns of dots at the left end
            Color gc = isLifted ? Theme.Teal : (hover ? txt : Theme.A(Theme.Muted, 170));
            float gx = pad + P(2), dot = P(2.4);
            for (int col = 0; col < 2; col++) for (int row = -1; row <= 1; row++)
            {
                float dx = gx + col * P(5), dy = cy + row * P(5);
                if (shadow.HasValue) using (SolidBrush sb = new SolidBrush(shadow.Value)) g.FillEllipse(sb, dx - dot / 2 + 1, dy - dot / 2 + 1, dot, dot);
                using (SolidBrush gb = new SolidBrush(gc)) g.FillEllipse(gb, dx - dot / 2, dy - dot / 2, dot, dot);
            }

            if (hint != "" && DateTime.Now < hintUntil && !isLifted)
            {
                using (Fonts f = new Fonts(scale)) Txt(g, hint, f.Chip, txt, shadow, pad + grip, 0, W - pad * 2 - grip, H);
                return bmp;
            }

            using (Pen ipen = Draw.Pen(mut, P(1.3), true))
            using (Pen spen = shadow.HasValue ? Draw.Pen(shadow.Value, P(1.3), true) : null)
            {
                foreach (Slot sl in slots)
                {
                    float ix = sl.Icon, vx = sl.ValX;
                    if (sl.K == "Clock")
                    {
                        DateTime now = DateTime.Now;
                        if (spen != null) foreach (int[] o in Halo) Icon(g, "Clock", ix + o[0], cy + o[1], icon, spen);
                        Icon(g, "Clock", ix, cy, icon, ipen);
                        Txt(g, now.ToString("t"), valFont, txt, shadow, sl.ValX, 0, sl.ValW + P(4), H);
                        Txt(g, now.ToString("ddd d MMM"), labFont, mut, shadow, sl.DateX, 0, sl.DateW + P(4), H);
                        continue;
                    }
                    double v = sl.K == "CPU" ? d.Cpu : sl.K == "GPU" ? d.Gpu : sl.K == "RAM" ? d.MemPct : sl.K == "Down" ? d.Down : d.Up;
                    string vt; Color vc;
                    if (sl.K == "Down" || sl.K == "Up") { vt = Fmt.Speed(v); vc = txt; }
                    else if (v < 0) { vt = "n/a"; vc = mut; }
                    else { vt = Fmt.N(v, "0") + "%"; vc = Theme.Value(v); }
                    if (sl.Right > 0)
                    {
                        // network: the arrow right next to the number, both against the right end of the slot
                        float tw = (float)Math.Ceiling(g.MeasureString(vt, valFont, 1000, StringFormat.GenericTypographic).Width) + 2;
                        vx = sl.Right - tw; ix = vx - P(5) - icon;
                    }
                    if (spen != null) foreach (int[] o in Halo) Icon(g, sl.K, ix + o[0], cy + o[1], icon, spen);
                    Icon(g, sl.K, ix, cy, icon, ipen);
                    if (sl.LabX > 0) Txt(g, sl.K, labFont, mut, shadow, sl.LabX, 0, P(40), H);
                    Txt(g, vt, valFont, vc, shadow, vx, 0, sl.ValW + P(4), H);
                }
            }
        }
        return bmp;
    }

    private void Repaint(bool force)
    {
        if (form == null || form.IsDisposed) return;
        Size sz = SizeNow;
        Rectangle r = new Rectangle(form.Left, form.Top, sz.Width, sz.Height);
        if (!force && !lifted && form.Width == sz.Width && form.Height == sz.Height)
        {
            try { if (DesktopHost.IsCovered(form.Handle, r)) return; } catch (Exception) { }   // the desktop is hidden: skip the work
        }
        using (Bitmap b = Render(lifted)) form.SetBitmap(b, form.Left, form.Top);
    }

    // ------------------------------------------------------------- placement
    private Rectangle[] Obstacles()
    {
        List<Rectangle> l = new List<Rectangle>();
        int m = (int)P(8);
        foreach (Rectangle r0 in Native.DesktopIconRects()) { Rectangle r = r0; r.Inflate(m, m); l.Add(r); }
        try { foreach (Rectangle r0 in DesktopHost.OtherWidgets(form != null ? form.Handle : IntPtr.Zero, host)) { Rectangle r = r0; r.Inflate(m, m); l.Add(r); } } catch (Exception) { }
        return l.ToArray();
    }

    private Point FreeSpot(Point want)
    {
        Size sz = SizeNow;
        Rectangle r = new Rectangle(want, sz);
        Rectangle wa = Screen.FromRectangle(r).WorkingArea;
        int m = (int)P(12);
        Rectangle area = new Rectangle(wa.Left + m, wa.Top + m, wa.Width - 2 * m, wa.Height - 2 * m);
        return DeskLayout.FindFree(r, area, Obstacles(), (int)P(8));
    }

    private Point DefaultPoint()
    {
        Rectangle wa = Screen.PrimaryScreen.WorkingArea;
        return new Point(wa.Right - SizeNow.Width - (int)P(28), wa.Top + (int)P(28));
    }

    private void FindDesktop()
    {
        IntPtr lv;
        IntPtr h = DesktopHost.IconHost(out lv);
        if (h == IntPtr.Zero) return;
        host = h; form.Host = h;          // it follows the desktop (it is not owned by it: see DesktopWidgetForm)
        form.SendToDesktop();
    }

    // ------------------------------------------------------------- on / off
    public void Show(double windowScale)
    {
        if (form != null && !form.IsDisposed) return;
        scale = windowScale;
        form = new DesktopWidgetForm();
        Size sz = SizeNow;
        form.Size = sz;
        Point want = DefaultPoint();
        int px = (int)AppSettings.Num("DeskX"), py = (int)AppSettings.Num("DeskY");
        if (px > -99000)
            foreach (Screen sc in Screen.AllScreens)
                if (sc.WorkingArea.IntersectsWith(new Rectangle(px, py, sz.Width, sz.Height))) { want = new Point(px, py); break; }
        form.Location = want;
        form.MouseDown += OnDown; form.MouseMove += OnMove; form.MouseUp += OnUp; form.MouseLeave += OnLeave;
        form.Show();
        FindDesktop();
        form.WatchForeground();
        form.Location = FreeSpot(want);
        Repaint(true);
        hold = new Timer(); hold.Interval = 350; hold.Tick += delegate { OnHold(); };
        anim = new Timer(); anim.Interval = 15; anim.Tick += delegate { StepAnim(); };
        tick = new Timer(); tick.Interval = 1000; tick.Tick += delegate { Tick(); };
        tick.Start();
        Log.Write("Desktop widget shown at " + form.Left + "," + form.Top);
    }

    private void Tick()
    {
        if (form == null || form.IsDisposed) return;
        if (host == IntPtr.Zero || !DesktopHost.IsWindow(host)) { FindDesktop(); if (!form.Visible) form.Show(); }   // Explorer restarted
        form.SendToDesktop();             // safety net: back under the programs if anything slipped past
        tick.Interval = Math.Max(1000, (int)AppSettings.Num("RefreshMs"));
        Repaint(false);
    }

    public void Refresh(bool layoutChanged)
    {
        if (layoutChanged) layKey = "";
        if (form == null) return;
        Repaint(true);
        if (layoutChanged) Settle();
    }

    public void ResetPosition()
    {
        AppSettings.Set("DeskX", -99999.0); AppSettings.Set("DeskY", -99999.0);
        if (form != null) { form.Location = FreeSpot(DefaultPoint()); Repaint(true); }
    }

    public void Dispose()
    {
        foreach (Timer t in new[] { tick, hold, anim }) if (t != null) { t.Stop(); t.Dispose(); }
        if (menu != null) menu.Dispose();
        if (form != null) { form.Close(); form.Dispose(); }
        form = null; tick = hold = anim = null; menu = null;
        if (valFont != null) { valFont.Dispose(); valFont = null; }
        if (labFont != null) { labFont.Dispose(); labFont = null; }
        layKey = "";
    }

    // ------------------------------------------------------------- mouse: click, right-click, hold the grip to move
    private bool OnGrip(Point cursor)
    {
        return new Rectangle(0, 0, (int)(pad + grip + P(2)), H).Contains(cursor.X - form.Left, cursor.Y - form.Top);
    }

    private void SetCursor(bool moving) { form.Cursor = moving ? Cursors.SizeAll : Cursors.Default; }

    private void OnDown(object s, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        Point c = Cursor.Position;
        down = true; moved = false; downCursor = c; lastCursor = c; fromLoc = form.Location;
        onGrip = OnGrip(c);
        if (onGrip) { form.Capture = true; hold.Stop(); hold.Start(); }
    }

    private void MoveWith(Point c) { form.Location = new Point(fromLoc.X + c.X - downCursor.X, fromLoc.Y + c.Y - downCursor.Y); }

    private void OnHold()
    {
        hold.Stop();
        if (!down || !onGrip) return;
        lifted = true;                    // picked up: it jumps to where the mouse already is and follows it
        SetCursor(true); form.Capture = true;
        Log.Write("Desktop widget picked up");
        MoveWith(lastCursor);
        Repaint(true);
    }

    private void OnMove(object s, MouseEventArgs e)
    {
        Point c = Cursor.Position;
        if (!down)
        {
            bool on = OnGrip(c);
            if (on != hover) { hover = on; SetCursor(on); Repaint(true); }
            return;
        }
        lastCursor = c;
        if (lifted) { MoveWith(c); return; }
        if (!onGrip && (Math.Abs(c.X - downCursor.X) > P(6) || Math.Abs(c.Y - downCursor.Y) > P(6))) moved = true;
    }

    private void OnLeave(object s, EventArgs e)
    {
        if (hover && !lifted) { hover = false; SetCursor(false); Repaint(true); }
    }

    private void OnUp(object s, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right) { ShowMenu(); return; }
        if (e.Button != MouseButtons.Left) return;
        hold.Stop();
        bool wasDown = down; down = false;
        form.Capture = false;
        if (!wasDown) return;
        if (lifted) { lifted = false; SetCursor(hover); Settle(); return; }
        if (onGrip) { hint = "Hold the dots, then drag to move"; hintUntil = DateTime.Now.AddSeconds(2.5); Repaint(true); return; }
        if (!moved) openDashboard();
    }

    // glide to the nearest free spot and remember it
    private void Settle()
    {
        Point to = FreeSpot(form.Location);
        AppSettings.Set("DeskX", (double)to.X); AppSettings.Set("DeskY", (double)to.Y);
        Log.Write("Desktop widget moved to " + to.X + "," + to.Y);
        if (to == form.Location) { Repaint(true); return; }
        animFrom = form.Location; animTo = to; animStep = 0;
        anim.Start();
    }

    private void StepAnim()
    {
        animStep++;
        double t = Math.Min(1.0, animStep / 10.0), e = 1 - Math.Pow(1 - t, 3);
        form.Location = new Point((int)Math.Round(animFrom.X + (animTo.X - animFrom.X) * e), (int)Math.Round(animFrom.Y + (animTo.Y - animFrom.Y) * e));
        if (t >= 1.0) { anim.Stop(); Repaint(true); }
    }

    private void ShowMenu()
    {
        if (menu != null) menu.Dispose();
        menu = new ContextMenuStrip();
        menu.Items.Add("Open dashboard", null, delegate { openDashboard(); });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Close widget", null, delegate { closeRequest(); });
        menu.Show(Cursor.Position);
    }
}
