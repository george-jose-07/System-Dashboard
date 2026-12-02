// Ported.cs - C# classes taken unchanged from SystemDashboard.ps1 and DesktopWidget.ps1 (they were already C# 5).
using System;
using System.Threading;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

// Reads the "GPU Engine" counters in one pass (fast). Usage = max over engine types of the summed utilization.
public class GpuReader
{
    private PerformanceCounterCategory cat;
    private PerformanceCounterCategory memCat;
    private Dictionary<string, CounterSample> prev = new Dictionary<string, CounterSample>();
    public bool Available;
    public double Usage = -1;
    public int TopPid = -1;
    public double TopPidValue = 0;
    public double VramUsedBytes = -1;

    public GpuReader()
    {
        try
        {
            if (PerformanceCounterCategory.Exists("GPU Engine"))
            {
                cat = new PerformanceCounterCategory("GPU Engine");
                Available = true;
            }
        }
        catch (Exception) { Available = false; }
        try
        {
            if (PerformanceCounterCategory.Exists("GPU Adapter Memory"))
                memCat = new PerformanceCounterCategory("GPU Adapter Memory");
        }
        catch (Exception) { memCat = null; }
    }

    private static int ParsePid(string key)
    {
        if (!key.StartsWith("pid_", StringComparison.Ordinal)) return -1;
        int e = key.IndexOf('_', 4);
        if (e < 0) return -1;
        int pid;
        if (int.TryParse(key.Substring(4, e - 4), out pid)) return pid;
        return -1;
    }

    public void Sample()
    {
        if (!Available) { Usage = -1; return; }
        InstanceDataCollectionCollection data = cat.ReadCategory();
        InstanceDataCollection coll = data["Utilization Percentage"];
        if (coll == null) { Usage = -1; return; }

        Dictionary<string, CounterSample> now = new Dictionary<string, CounterSample>();
        Dictionary<string, double> byType = new Dictionary<string, double>();
        Dictionary<int, double> byPid = new Dictionary<int, double>();
        foreach (string key in coll.Keys)
        {
            CounterSample cur = coll[key].Sample;
            now[key] = cur;
            CounterSample p;
            if (!prev.TryGetValue(key, out p)) continue;
            float v = CounterSample.Calculate(p, cur);
            if (float.IsNaN(v) || v <= 0f) continue;
            string type = "x";
            int ei = key.IndexOf("engtype_", StringComparison.Ordinal);
            if (ei >= 0) type = key.Substring(ei + 8);
            double acc;
            byType.TryGetValue(type, out acc);
            byType[type] = acc + v;
            int pid = ParsePid(key);
            if (pid >= 0)
            {
                double pa;
                byPid.TryGetValue(pid, out pa);
                byPid[pid] = pa + v;
            }
        }
        prev = now;

        double max = 0;
        foreach (KeyValuePair<string, double> kv in byType) { if (kv.Value > max) max = kv.Value; }
        Usage = Math.Min(100.0, max);

        int top = -1; double topv = 0;
        foreach (KeyValuePair<int, double> kv in byPid) { if (kv.Value > topv) { topv = kv.Value; top = kv.Key; } }
        TopPid = top; TopPidValue = topv;

        VramUsedBytes = -1;
        if (memCat != null)
        {
            try
            {
                InstanceDataCollectionCollection md = memCat.ReadCategory();
                InstanceDataCollection dc = md["Dedicated Usage"];
                if (dc != null)
                {
                    double sum = 0; bool any = false;
                    foreach (string k in dc.Keys) { sum += dc[k].RawValue; any = true; }
                    if (any) VramUsedBytes = sum;
                }
            }
            catch (Exception) { VramUsedBytes = -1; }
        }
    }
}

// Live readings of the NVIDIA graphics card. Everything is optional: with no NVIDIA driver (or another vendor) Ok stays false.
public class GpuSensors
{
    public bool Ok;
    public string Name = "";
    public int TempC = -1, TempSlowdownC = -1, CoreMHz = -1, CoreMaxMHz = -1, MemMHz = -1, MemMaxMHz = -1, FanPct = -1, UtilPct = -1;
    public double PowerW = -1, PowerLimitW = -1, MemUsedBytes = -1, MemTotalBytes = -1;
    public string Throttle = "";
}

public static class NvmlReader
{
    [StructLayout(LayoutKind.Sequential)] private struct NvmlUtil { public uint gpu; public uint memory; }
    [StructLayout(LayoutKind.Sequential)] private struct NvmlMem { public ulong total; public ulong free; public ulong used; }
    [DllImport("nvml.dll", EntryPoint = "nvmlInit_v2")] private static extern int NvInit();
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetCount_v2")] private static extern int NvCount(out uint count);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByIndex_v2")] private static extern int NvHandle(uint index, out IntPtr dev);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetName")] private static extern int NvName(IntPtr dev, StringBuilder name, uint len);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetTemperature")] private static extern int NvTemp(IntPtr dev, int sensor, out uint t);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetTemperatureThreshold")] private static extern int NvTempLimit(IntPtr dev, int type, out uint t);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetClockInfo")] private static extern int NvClock(IntPtr dev, int type, out uint mhz);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetMaxClockInfo")] private static extern int NvMaxClock(IntPtr dev, int type, out uint mhz);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetPowerUsage")] private static extern int NvPower(IntPtr dev, out uint mw);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetEnforcedPowerLimit")] private static extern int NvPowerLimit(IntPtr dev, out uint mw);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetFanSpeed")] private static extern int NvFan(IntPtr dev, out uint pct);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetUtilizationRates")] private static extern int NvUtil(IntPtr dev, out NvmlUtil u);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetMemoryInfo")] private static extern int NvMem(IntPtr dev, out NvmlMem m);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetCurrentClocksThrottleReasons")] private static extern int NvThrottle(IntPtr dev, out ulong reasons);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr LoadLibrary(string path);

    private static readonly object gate = new object();
    private static bool ready;
    private static IntPtr dev = IntPtr.Zero;
    private static string name = "";
    private static DateTime lastTry = DateTime.MinValue;

    public static string ThrottleText(ulong r)
    {
        List<string> l = new List<string>();
        if ((r & 0x4UL) != 0) l.Add("power limit");
        if ((r & (0x8UL | 0x20UL | 0x40UL)) != 0) l.Add("temperature limit");
        if ((r & 0x80UL) != 0) l.Add("power brake");
        return string.Join(", ", l.ToArray());
    }

    private static bool EnsureReady()
    {
        if (ready) return true;
        if ((DateTime.UtcNow - lastTry).TotalSeconds < 120) return false;   // not there: look again in two minutes (a driver may get installed)
        lastTry = DateTime.UtcNow;
        try
        {
            int r;
            try { r = NvInit(); }
            catch (DllNotFoundException)
            {
                LoadLibrary(@"C:\Program Files\NVIDIA Corporation\NVSMI\nvml.dll");
                r = NvInit();
            }
            if (r != 0) return false;
            uint count;
            if (NvCount(out count) != 0 || count == 0) return false;
            // with two graphics chips (laptops) the one with more memory is the discrete card
            ulong best = 0; IntPtr bestDev = IntPtr.Zero;
            for (uint i = 0; i < count; i++)
            {
                IntPtr d;
                if (NvHandle(i, out d) != 0) continue;
                NvmlMem m; ulong tot = 0;
                if (NvMem(d, out m) == 0) tot = m.total;
                if (bestDev == IntPtr.Zero || tot > best) { best = tot; bestDev = d; }
            }
            if (bestDev == IntPtr.Zero) return false;
            dev = bestDev;
            StringBuilder sb = new StringBuilder(96);
            if (NvName(dev, sb, 96) == 0) name = sb.ToString();
            ready = true;
            return true;
        }
        catch (Exception) { return false; }
    }

    public static GpuSensors Read()
    {
        GpuSensors s = new GpuSensors();
        lock (gate)
        {
            try
            {
                if (!EnsureReady()) return s;
                s.Name = name;
                uint v;
                if (NvTemp(dev, 0, out v) == 0) { s.TempC = (int)v; s.Ok = true; }
                if (NvTempLimit(dev, 1, out v) == 0) s.TempSlowdownC = (int)v;
                if (NvClock(dev, 0, out v) == 0) { s.CoreMHz = (int)v; s.Ok = true; }
                if (NvMaxClock(dev, 0, out v) == 0) s.CoreMaxMHz = (int)v;
                if (NvClock(dev, 2, out v) == 0) s.MemMHz = (int)v;
                if (NvMaxClock(dev, 2, out v) == 0) s.MemMaxMHz = (int)v;
                if (NvPower(dev, out v) == 0) { s.PowerW = v / 1000.0; s.Ok = true; }
                if (NvPowerLimit(dev, out v) == 0) s.PowerLimitW = v / 1000.0;
                if (NvFan(dev, out v) == 0) s.FanPct = (int)v;
                NvmlUtil u; if (NvUtil(dev, out u) == 0) s.UtilPct = (int)u.gpu;
                NvmlMem m; if (NvMem(dev, out m) == 0) { s.MemUsedBytes = m.used; s.MemTotalBytes = m.total; }
                ulong tr; if (NvThrottle(dev, out tr) == 0) s.Throttle = ThrottleText(tr);
            }
            catch (Exception) { ready = false; lastTry = DateTime.UtcNow; s.Ok = false; }   // the driver went away (an update, for example)
        }
        return s;
    }
}

public static class GraphFast
{
    public static PointF[] Line(double[] d, float x, float y, float w, float h, double maxV, int n)
    {
        int cnt = d.Length;
        PointF[] pts = new PointF[cnt];
        if (maxV <= 0) maxV = 1;
        for (int i = 0; i < cnt; i++)
        {
            double px = x + w * ((n - cnt + i) / (n - 1.0));
            double v = d[i];
            if (double.IsNaN(v) || v < 0) v = 0;
            if (v > maxV) v = maxV;
            pts[i] = new PointF((float)px, (float)(y + h - h * v / maxV));
        }
        return pts;
    }
    public static PointF[] Area(PointF[] pts, float baseY)
    {
        int c = pts.Length;
        PointF[] poly = new PointF[c + 2];
        Array.Copy(pts, poly, c);
        poly[c] = new PointF(pts[c - 1].X, baseY);
        poly[c + 1] = new PointF(pts[0].X, baseY);
        return poly;
    }
}

// A see-through window that belongs to the desktop: it stays at the bottom of the window order (just above the
// desktop it is owned by), never takes the focus, and has no taskbar button.
public class DesktopWidgetForm : Form
{
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int x; public int y; }
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx; public int cy; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct BLENDFUNCTION { public byte BlendOp; public byte BlendFlags; public byte SourceConstantAlpha; public byte AlphaFormat; }
    [StructLayout(LayoutKind.Sequential)] private struct WINDOWPOS { public IntPtr hwnd; public IntPtr hwndInsertAfter; public int x; public int y; public int cx; public int cy; public uint flags; }

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pprSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr h, uint cmd);

    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int idx);
    private delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint evMin, uint evMax, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);

    // The desktop window (the one with the icons). The widget always sits DIRECTLY ABOVE it: above the wallpaper and
    // the icons, below every program. It is deliberately not "owned" by the desktop: Windows brings owned windows to
    // the front whenever their owner is activated, and the desktop is activated by every click on it.
    public IntPtr Host = IntPtr.Zero;
    private WinEventProc hookProc;    // kept in a field so it is not garbage-collected while Windows calls it
    private IntPtr hook = IntPtr.Zero;

    public DesktopWidgetForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Text = "System Dashboard desktop widget";
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE: clicking it never brings it in front of other programs
            cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW: no taskbar button, not in Alt+Tab
            cp.ExStyle |= 0x00080000; // WS_EX_LAYERED: per-pixel transparency
            return cp;
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0046) // WM_WINDOWPOSCHANGING: moving is fine; any change of the window order is redirected
        {
            WINDOWPOS wp = (WINDOWPOS)Marshal.PtrToStructure(m.LParam, typeof(WINDOWPOS));
            if ((wp.flags & 0x0004u) == 0)        // someone (Windows, a click, Show) wants to change our place in the order
            {
                IntPtr above = (Host != IntPtr.Zero) ? GetWindow(Host, 3) : IntPtr.Zero; // GW_HWNDPREV: just above the desktop
                bool aboveTop = (above != IntPtr.Zero) && (GetWindowLong(above, -20) & 0x8) != 0;  // WS_EX_TOPMOST
                IntPtr after;
                if (PlaceAboveDesktop(Handle, Host, above, aboveTop, out after)) wp.hwndInsertAfter = after;
                else wp.flags |= 0x0004u;          // already right above the desktop: keep the place
                Marshal.StructureToPtr(wp, m.LParam, false);
            }
        }
        else if (m.Msg == 0x0021) // WM_MOUSEACTIVATE: do not activate on a click
        {
            m.Result = new IntPtr(3); // MA_NOACTIVATE
            return;
        }
        base.WndProc(ref m);
    }

    // The rule, kept apart so it can be tested: returns false to keep the current place, or true with the window to go
    // right below ('after'; Zero = the top of the normal windows, used when no program sits above the desktop).
    public static bool PlaceAboveDesktop(IntPtr self, IntPtr host, IntPtr above, bool aboveIsTopmost, out IntPtr after)
    {
        after = IntPtr.Zero;
        if (host == IntPtr.Zero || above == self) return false;
        if (above == IntPtr.Zero || aboveIsTopmost) return true;
        after = above;
        return true;
    }

    // put it back directly above the desktop (the redirection above decides the exact place); cheap when it is already there
    public void SendToDesktop()
    {
        if (!IsHandleCreated || Host == IntPtr.Zero) return;
        if (GetWindow(Host, 3) == Handle) return;
        SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0200); // NOSIZE NOMOVE NOACTIVATE NOOWNERZORDER
    }

    // re-check the moment another window comes to the front, or the desktop is clicked, or a window is restored
    public void WatchForeground()
    {
        if (hook != IntPtr.Zero) return;
        hookProc = new WinEventProc(OnWinEvent);
        hook = SetWinEventHook(0x0003, 0x0003, IntPtr.Zero, hookProc, 0, 0, 0); // EVENT_SYSTEM_FOREGROUND, out of context
    }

    private void OnWinEvent(IntPtr h, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        try { SendToDesktop(); } catch (Exception) { }
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        if (hook != IntPtr.Zero) { UnhookWinEvent(hook); hook = IntPtr.Zero; }
        base.OnHandleDestroyed(e);
    }

    // bmp must be 32 bits per pixel with alpha; x, y = where the window goes on the screen
    public void SetBitmap(Bitmap bmp, int x, int y)
    {
        if (!IsHandleCreated) return;
        IntPtr screenDc = GetDC(IntPtr.Zero);
        IntPtr memDc = CreateCompatibleDC(screenDc);
        IntPtr hBmp = IntPtr.Zero;
        IntPtr old = IntPtr.Zero;
        try
        {
            hBmp = bmp.GetHbitmap(Color.FromArgb(0));
            old = SelectObject(memDc, hBmp);
            SIZE size = new SIZE(); size.cx = bmp.Width; size.cy = bmp.Height;
            POINT src = new POINT();
            POINT dst = new POINT(); dst.x = x; dst.y = y;
            BLENDFUNCTION bf = new BLENDFUNCTION();
            bf.BlendOp = 0; bf.BlendFlags = 0; bf.SourceConstantAlpha = 255; bf.AlphaFormat = 1; // AC_SRC_ALPHA
            UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref bf, 2); // ULW_ALPHA
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, screenDc);
            if (hBmp != IntPtr.Zero) { SelectObject(memDc, old); DeleteObject(hBmp); }
            DeleteDC(memDc);
        }
    }
}

// Finds the desktop (the window that holds the desktop icons) and the other windows that sit on it.
public static class DesktopHost
{
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct PT { public int x; public int y; }
    private delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(PT p);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);

    // the top-level window that holds the desktop icons: Progman, or a WorkerW window on some setups
    public static IntPtr IconHost(out IntPtr listView)
    {
        IntPtr progman = FindWindow("Progman", null);
        IntPtr hostWin = progman;
        IntPtr defView = (progman != IntPtr.Zero) ? FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null) : IntPtr.Zero;
        if (defView == IntPtr.Zero)
        {
            IntPtr foundHost = IntPtr.Zero, foundView = IntPtr.Zero;
            EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                IntPtr dv = FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (dv != IntPtr.Zero) { foundHost = h; foundView = dv; return false; }
                return true;
            }, IntPtr.Zero);
            if (foundView != IntPtr.Zero) { hostWin = foundHost; defView = foundView; }
        }
        listView = (defView != IntPtr.Zero) ? FindWindowEx(defView, IntPtr.Zero, "SysListView32", null) : IntPtr.Zero;
        return hostWin;
    }


    // other visible windows owned by the desktop (other desktop widgets), except 'self'
    public static Rectangle[] OtherWidgets(IntPtr self, IntPtr host)
    {
        List<Rectangle> list = new List<Rectangle>();
        IntPtr progman = FindWindow("Progman", null);
        EnumWindows(delegate(IntPtr h, IntPtr l)
        {
            if (h == self || !IsWindowVisible(h)) return true;
            IntPtr own = GetWindow(h, 4); // GW_OWNER
            if (own != IntPtr.Zero && (own == host || own == progman))
            {
                RECT r;
                if (GetWindowRect(h, out r) && r.Right > r.Left && r.Bottom > r.Top) list.Add(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom));
            }
            return true;
        }, IntPtr.Zero);
        return list.ToArray();
    }

    // true when the widget cannot be seen at all (every probe point belongs to another window): no need to redraw
    public static bool IsCovered(IntPtr self, Rectangle r)
    {
        int inset = 8;
        Point[] pts = new Point[] {
            new Point(r.Left + r.Width / 2, r.Top + r.Height / 2),
            new Point(r.Left + inset, r.Top + inset), new Point(r.Right - inset, r.Top + inset),
            new Point(r.Left + inset, r.Bottom - inset), new Point(r.Right - inset, r.Bottom - inset) };
        foreach (Point p in pts)
        {
            PT q; q.x = p.X; q.y = p.Y;
            IntPtr w = WindowFromPoint(q);
            if (w == IntPtr.Zero) continue;
            IntPtr root = GetAncestor(w, 2); // GA_ROOT
            if (root == self || w == self) return false;
        }
        return true;
    }
}

// Where may the widget go? The nearest spot to where it was dropped that stays inside the work area and touches
// none of the obstacles (desktop icons, other widgets). Pure arithmetic, so it can be tested anywhere.
public static class DeskLayout
{
    public static bool IsFree(Rectangle c, Rectangle[] obstacles)
    {
        for (int i = 0; i < obstacles.Length; i++) if (c.IntersectsWith(obstacles[i])) return false;
        return true;
    }

    public static Rectangle ClampInto(Rectangle r, Rectangle area)
    {
        int x = Math.Max(area.Left, Math.Min(r.X, area.Right - r.Width));
        int y = Math.Max(area.Top, Math.Min(r.Y, area.Bottom - r.Height));
        return new Rectangle(x, y, r.Width, r.Height);
    }

    public static Point FindFree(Rectangle want, Rectangle area, Rectangle[] obstacles, int step)
    {
        Rectangle r = ClampInto(want, area);
        if (IsFree(r, obstacles)) return r.Location;
        if (step < 1) step = 8;
        int maxR = Math.Max(area.Width, area.Height);
        for (int rad = step; rad <= maxR; rad += step)
        {
            bool found = false; long bestD = long.MaxValue; Point best = r.Location;
            for (int dx = -rad; dx <= rad; dx += step)
            {
                for (int side = 0; side < 2; side++)
                {
                    int dy = (side == 0) ? -rad : rad;
                    Try(r, dx, dy, area, obstacles, ref found, ref bestD, ref best);
                }
            }
            for (int dy = -rad + step; dy <= rad - step; dy += step)
            {
                for (int side = 0; side < 2; side++)
                {
                    int dx = (side == 0) ? -rad : rad;
                    Try(r, dx, dy, area, obstacles, ref found, ref bestD, ref best);
                }
            }
            if (found) return best;
        }
        return r.Location; // no free spot anywhere: stay where it was dropped
    }

    private static void Try(Rectangle r, int dx, int dy, Rectangle area, Rectangle[] obstacles, ref bool found, ref long bestD, ref Point best)
    {
        Rectangle c = new Rectangle(r.X + dx, r.Y + dy, r.Width, r.Height);
        if (!area.Contains(c)) return;
        if (!IsFree(c, obstacles)) return;
        long d = (long)dx * dx + (long)dy * dy;
        if (d < bestD) { bestD = d; best = c.Location; found = true; }
    }
}

// CSV appender that keeps rows in memory while the file is locked (for example open in Excel).
public class CsvAppender
{
    private readonly string header;
    private readonly List<string> pending = new List<string>();
    private string lastError = "";

    public CsvAppender(string headerLine) { header = headerLine; }
    public int PendingCount { get { return pending.Count; } }
    public string LastError { get { return lastError; } }

    public bool Write(string filePath, string line)
    {
        if (line != null)
        {
            pending.Add(line);
            if (pending.Count > 5000) pending.RemoveRange(0, pending.Count - 5000);
        }
        return Flush(filePath);
    }

    public bool Flush(string filePath)
    {
        if (pending.Count == 0) return true;
        try
        {
            bool needHeader = !File.Exists(filePath) || new FileInfo(filePath).Length == 0;
            using (FileStream fs = new FileStream(filePath, FileMode.Append, FileAccess.Write, FileShare.Read))
            using (StreamWriter sw = new StreamWriter(fs, new UTF8Encoding(false)))
            {
                if (needHeader) sw.WriteLine(header);
                for (int i = 0; i < pending.Count; i++) sw.WriteLine(pending[i]);
            }
            pending.Clear();
            lastError = "";
            return true;
        }
        catch (Exception ex)
        {
            lastError = ex.Message;
            return false;
        }
    }
}

// Which window edge / corner is under a point (client coordinates)? Returns the Windows hit-test code
// (HTLEFT 10, HTRIGHT 11, HTTOP 12, HTTOPLEFT 13, HTTOPRIGHT 14, HTBOTTOM 15, HTBOTTOMLEFT 16, HTBOTTOMRIGHT 17) or 0.
// mode 0 = not resizable, 1 = width only (left / right edges), 2 = width and height.
// The two alert sounds, generated in memory as a complete 16-bit mono WAV file.
// kind 0 = soft chime (two gentle bell-like notes); kind 1 = strong alert (four brighter, louder notes).
public static class Tones
{
    public static byte[] Make(int kind)
    {
        const int rate = 22050;
        double[] freq; double[] len; double amp; double harm; double decay;
        if (kind == 0)
        {
            freq = new double[] { 659.25, 880.00 };                     // E5, A5
            len = new double[] { 0.15, 0.30 };
            amp = 0.20; harm = 0.0; decay = 9.0;
        }
        else
        {
            freq = new double[] { 880.00, 1318.51, 880.00, 1318.51 };  // A5, E6, A5, E6
            len = new double[] { 0.11, 0.11, 0.11, 0.26 };
            amp = 0.55; harm = 0.45; decay = 4.0;
        }
        int total = 0;
        for (int i = 0; i < len.Length; i++) total += (int)(len[i] * rate);
        short[] pcm = new short[total];
        int pos = 0;
        for (int n = 0; n < freq.Length; n++)
        {
            int count = (int)(len[n] * rate);
            int attack = (int)(0.006 * rate);       // no clicks: a short fade in ...
            int release = (int)(0.012 * rate);      // ... and out
            for (int i = 0; i < count; i++)
            {
                double t = (double)i / rate;
                double env = Math.Exp(-t * decay);
                if (i < attack) env *= (double)i / attack;
                if (count - i < release) env *= (double)(count - i) / release;
                double v = Math.Sin(2 * Math.PI * freq[n] * t) + harm * Math.Sin(2 * Math.PI * freq[n] * 2 * t);
                v /= (1.0 + harm);
                pcm[pos++] = (short)Math.Round(v * env * amp * 32767.0);
            }
        }
        MemoryStream ms = new MemoryStream();
        BinaryWriter w = new BinaryWriter(ms);
        int dataBytes = total * 2;
        w.Write(new char[] { 'R', 'I', 'F', 'F' }); w.Write(36 + dataBytes); w.Write(new char[] { 'W', 'A', 'V', 'E' });
        w.Write(new char[] { 'f', 'm', 't', ' ' }); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write(new char[] { 'd', 'a', 't', 'a' }); w.Write(dataBytes);
        for (int i = 0; i < pcm.Length; i++) w.Write(pcm[i]);
        w.Flush();
        return ms.ToArray();
    }
}

// Builds MonitorData\history.html / alerts.html / network.html (system history, alerts, network history, log) on a background thread.
public static class HistoryPage
{
    public static volatile string Status = "idle";
    private static readonly string[] Cols = new string[] { "cpu", "gpu", "mem", "down", "up", "disk" };
    private static readonly int[] Idx = new int[] { 1, 2, 3, 5, 6, 7 };
    private static readonly string[] NetCols = new string[] { "sig", "ndown", "nup", "rping", "iping" };
    private static readonly int[] NetIdx = new int[] { 4, 8, 9, 10, 11 };
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public static int SlowLimit = 10;
    public static int DataLimitGB = 0;
    public static int DataResetDay = 1;

    public static void BuildAsync(string dataDir, string outPath, string template, string themeCss, string startTab)
    {
        Status = "running";
        Thread th = new Thread(delegate ()
        {
            try
            {
                string json = BuildJson(dataDir);
                string html = template.Replace("/*THEME*/", themeCss).Replace("__TAB__", startTab).Replace("__DATA__", json);
                File.WriteAllText(outPath, html, new UTF8Encoding(false));
                Status = "done";
            }
            catch (Exception ex) { Status = "error: " + ex.Message; }
        });
        th.IsBackground = true;
        th.Start();
    }

    // Local time written as if it were UTC, so the page can show the same clock time as the widget.
    private static double Epoch(DateTime d) { return (d - new DateTime(1970, 1, 1)).TotalSeconds; }

    public static string BuildJson(string dir)
    {
        DateTime now = DateTime.Now;
        StringBuilder sb = new StringBuilder(1 << 17);
        sb.Append("{\"now\":").Append(Epoch(now).ToString("0", Inv));
        sb.Append(",\"fine\":");
        AppendSeries(sb, dir, now, 1, 1440, "history", Cols, Idx, 8, false);
        sb.Append(",\"coarse\":");
        AppendSeries(sb, dir, now, 30, 2000, "history", Cols, Idx, 8, false);
        sb.Append(",\"net\":{\"fine\":");
        AppendSeries(sb, dir, now, 1, 1440, "network", NetCols, NetIdx, 12, true);
        sb.Append(",\"coarse\":");
        AppendSeries(sb, dir, now, 30, 2000, "network", NetCols, NetIdx, 12, true);
        sb.Append("}");
        sb.Append(",\"alerts\":");
        AppendCsvRows(sb, dir, "alerts.csv", 300, 5);
        sb.Append(",\"speed\":");
        AppendCsvRows(sb, dir, "speedtests.csv", 1000, 9);
        sb.Append(",\"fulls\":");
        AppendCsvRows(sb, dir, "fulltests.csv", 60, 15);
        sb.Append(",\"devEvents\":");
        AppendCsvRows(sb, dir, "device-events.csv", 150, 7);
        sb.Append(",\"fullLatest\":");
        AppendLatestFull(sb, dir);
        sb.Append(",\"outages\":");
        AppendCsvRows(sb, dir, "outages.csv", 600, 6);
        sb.Append(",\"usage\":");
        AppendRawJson(sb, Path.Combine(dir, "usage.json"), "{}");
        sb.Append(",\"scan\":");
        AppendRawJson(sb, Path.Combine(dir, "wifi-scan.json"), "null");
        sb.Append(",\"limit\":").Append(SlowLimit).Append(",\"dataLimit\":").Append(DataLimitGB).Append(",\"resetDay\":").Append(DataResetDay);
        sb.Append(",\"devices\":");
        AppendRawJson(sb, Path.Combine(dir, "devices.json"), "[]");
        sb.Append(",\"log\":");
        AppendLog(sb, dir);
        sb.Append("}");
        return sb.ToString();
    }

    private static void AppendSeries(StringBuilder sb, string dir, DateTime now, int days, int maxPoints, string prefix, string[] cols, int[] idx, int minFields, bool emitMissing)
    {
        DateTime cutoff = now.AddDays(-days);
        double start = Epoch(cutoff);
        double step = Math.Max(1.0, Math.Ceiling(days * 86400.0 / maxPoints));
        int n = (int)Math.Ceiling(days * 86400.0 / step) + 1;
        int c = cols.Length;
        double[][] sum = new double[c][];
        double[][] max = new double[c][];
        int[][] cnt = new int[c][];
        int[][] miss = new int[c][];
        for (int i = 0; i < c; i++) { sum[i] = new double[n]; max[i] = new double[n]; cnt[i] = new int[n]; miss[i] = new int[n]; }
        string[] files = Directory.GetFiles(dir, prefix + "-*.csv*");
        Array.Sort(files, StringComparer.Ordinal);
        DateTime cutMonth = new DateTime(cutoff.Year, cutoff.Month, 1);
        int rows = 0;
        foreach (string f in files)
        {
            string name = Path.GetFileName(f);
            if (name.Length < 19) continue;
            int y, m;
            if (!int.TryParse(name.Substring(8, 4), out y) || !int.TryParse(name.Substring(13, 2), out m)) continue;
            if (m < 1 || m > 12 || new DateTime(y, m, 1) < cutMonth) continue;
            try { rows += ReadFile(f, cutoff, start, step, n, sum, max, cnt, miss, idx, minFields); } catch (Exception) { }
        }
        sb.Append("{\"start\":").Append(start.ToString("0", Inv));
        sb.Append(",\"step\":").Append(step.ToString("0", Inv));
        sb.Append(",\"n\":").Append(n).Append(",\"rows\":").Append(rows);
        for (int k = 0; k < c; k++)
        {
            AppendArr(sb, cols[k], sum[k], cnt[k], false);
            AppendArr(sb, cols[k] + "M", max[k], cnt[k], true);
            if (emitMissing) { AppendMissing(sb, cols[k] + "X", miss[k]); AppendMissing(sb, cols[k] + "N", cnt[k]); }
        }
        sb.Append("}");
    }

    private static void AppendArr(StringBuilder sb, string key, double[] vals, int[] cnt, bool isMax)
    {
        sb.Append(",\"").Append(key).Append("\":[");
        for (int i = 0; i < vals.Length; i++)
        {
            if (i > 0) sb.Append(',');
            if (cnt[i] == 0) sb.Append("null");
            else sb.Append((isMax ? vals[i] : vals[i] / cnt[i]).ToString("0.##", Inv));
        }
        sb.Append(']');
    }

    // number of samples per bucket where the value was empty (for the ping columns: the ping got no answer)
    private static void AppendMissing(StringBuilder sb, string key, int[] miss)
    {
        sb.Append(",\"").Append(key).Append("\":[");
        for (int i = 0; i < miss.Length; i++) { if (i > 0) sb.Append(','); sb.Append(miss[i]); }
        sb.Append(']');
    }

    private static int ReadFile(string f, DateTime cutoff, double start, double step, int n, double[][] sum, double[][] max, int[][] cnt, int[][] miss, int[] idx, int minFields)
    {
        int rows = 0;
        using (FileStream fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            Stream s = fs;
            if (f.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)) s = new GZipStream(fs, CompressionMode.Decompress);
            using (StreamReader sr = new StreamReader(s, Encoding.UTF8))
            {
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    if (line.Length < 20 || line[0] == 'T') continue;
                    string[] p = line.Split(',');
                    if (p.Length < minFields) continue;
                    DateTime t;
                    if (!DateTime.TryParseExact(p[0], "yyyy-MM-dd HH:mm:ss", Inv, DateTimeStyles.None, out t)) continue;
                    if (t < cutoff) continue;
                    int b = (int)((Epoch(t) - start) / step);
                    if (b < 0 || b >= n) continue;
                    for (int k = 0; k < idx.Length; k++)
                    {
                        double v;
                        string cell = p[idx[k]];
                        if (cell.Length == 0) { miss[k][b]++; continue; }
                        if (!double.TryParse(cell, NumberStyles.Float, Inv, out v)) continue;
                        sum[k][b] += v;
                        if (cnt[k][b] == 0 || v > max[k][b]) max[k][b] = v;
                        cnt[k][b]++;
                    }
                    rows++;
                }
            }
        }
        return rows;
    }

    private static List<string> ReadLines(string path)
    {
        List<string> lines = new List<string>();
        if (!File.Exists(path)) return lines;
        using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (StreamReader sr = new StreamReader(fs, Encoding.UTF8))
        {
            string line;
            while ((line = sr.ReadLine()) != null) lines.Add(line);
        }
        return lines;
    }

    private static List<string> SplitCsv(string line)
    {
        List<string> res = new List<string>();
        StringBuilder cur = new StringBuilder();
        bool q = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (q)
            {
                if (c == '"') { if (i + 1 < line.Length && line[i + 1] == '"') { cur.Append('"'); i++; } else q = false; }
                else cur.Append(c);
            }
            else if (c == '"') q = true;
            else if (c == ',') { res.Add(cur.ToString()); cur.Length = 0; }
            else cur.Append(c);
        }
        res.Add(cur.ToString());
        return res;
    }

    private static void AppendStr(StringBuilder sb, string s)
    {
        sb.Append('"');
        foreach (char c in s)
        {
            if (c == '"') sb.Append("\\\"");
            else if (c == '\\') sb.Append("\\\\");
            else if (c == '<') sb.Append("\\u003c");
            else if (c < 32 || c == '\u2028' || c == '\u2029') sb.Append("\\u").Append(((int)c).ToString("x4"));
            else sb.Append(c);
        }
        sb.Append('"');
    }

    // last maxRows data rows of a CSV file, as arrays of nCols strings (the header row is skipped)
    private static void AppendCsvRows(StringBuilder sb, string dir, string file, int maxRows, int nCols)
    {
        sb.Append('[');
        List<string> lines = ReadLines(Path.Combine(dir, file));
        bool first = true;
        for (int i = Math.Max(1, lines.Count - maxRows); i < lines.Count; i++)
        {
            List<string> f = SplitCsv(lines[i]);
            if (f.Count < 2) continue;
            if (!first) sb.Append(',');
            first = false;
            sb.Append('[');
            for (int j = 0; j < nCols; j++) { if (j > 0) sb.Append(','); AppendStr(sb, j < f.Count ? f[j] : ""); }
            sb.Append(']');
        }
        sb.Append(']');
    }

    // a JSON file copied into the page as is (only if it looks complete)
    private static void AppendRawJson(StringBuilder sb, string path, string fallback)
    {
        string text = fallback;
        try
        {
            if (File.Exists(path) && new FileInfo(path).Length < 600000)
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (StreamReader sr = new StreamReader(fs, Encoding.UTF8))
                {
                    string t = sr.ReadToEnd().Trim();
                    bool ok = t.Length > 1 && ((t[0] == '{' && t[t.Length - 1] == '}') || (t[0] == '[' && t[t.Length - 1] == ']'));
                    if (ok) text = t;
                }
            }
        }
        catch (Exception) { text = fallback; }
        sb.Append(text.Replace("<", "\\u003c"));
    }

    private static void AppendLatestFull(StringBuilder sb, string dir)
    {
        string d = Path.Combine(dir, "fulltests");
        string path = "";
        try
        {
            if (Directory.Exists(d))
            {
                string[] files = Directory.GetFiles(d, "fulltest-*.json");
                Array.Sort(files, StringComparer.Ordinal);
                if (files.Length > 0) path = files[files.Length - 1];
            }
        }
        catch (Exception) { path = ""; }
        if (path.Length == 0) sb.Append("null");
        else AppendRawJson(sb, path, "null");
    }

    private static void AppendLog(StringBuilder sb, string dir)
    {
        sb.Append('[');
        List<string> lines = ReadLines(Path.Combine(dir, "widget.log"));
        bool first = true;
        for (int i = Math.Max(0, lines.Count - 600); i < lines.Count; i++)
        {
            if (!first) sb.Append(',');
            first = false;
            AppendStr(sb, lines[i]);
        }
        sb.Append(']');
    }
}
