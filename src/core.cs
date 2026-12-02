// Core.cs - paths, log, JSON, settings and Windows API helpers.
// C# 5 on purpose: it builds with the compiler that ships with Windows (no install needed).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

public static class Paths
{
    public static string AppDir;
    public static string DataDir;

    public static void Init()
    {
        AppDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
        DataDir = Path.Combine(AppDir, "MonitorData");   // the same folder the PowerShell version uses
        try { Directory.CreateDirectory(DataDir); } catch (Exception) { }
    }
}

// MonitorData\widget.log, shared with the PowerShell version; keeps itself under 256 KB
public static class Log
{
    private static readonly object gate = new object();

    public static void Write(string msg) { Write(msg, "INFO"); }
    public static bool Quiet;

    public static void Write(string msg, string level)
    {
        if (level == "INFO" && Quiet) return;     // Settings > Log detail: Quiet keeps only warnings and errors
        try
        {
            lock (gate)
            {
                string path = Path.Combine(Paths.DataDir, "widget.log");
                FileInfo fi = new FileInfo(path);
                if (fi.Exists && fi.Length > 256 * 1024)
                {
                    string old = path + ".1";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(path, old);
                }
                File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " [" + level + "] [exe] " + msg + Environment.NewLine);
            }
        }
        catch (Exception) { }
    }

    private static readonly HashSet<string> once = new HashSet<string>();

    // the same problem is written only once per run
    public static void Once(string key, Exception ex)
    {
        lock (gate) { if (once.Contains(key)) return; once.Add(key); }
        Write(key + ": " + ex.Message, "WARN");
    }
}

// A small JSON reader and writer: objects become Dictionary<string, object>, arrays List<object>,
// numbers double, true/false bool, null null. Enough for settings.json, and no extra library is needed.
public static class Json
{
    public static object Parse(string s)
    {
        int i = 0;
        object v = Value(s, ref i);
        return v;
    }

    private static void Ws(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

    private static object Value(string s, ref int i)
    {
        Ws(s, ref i);
        if (i >= s.Length) throw new FormatException("end of text");
        char c = s[i];
        if (c == '{')
        {
            Dictionary<string, object> d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            i++; Ws(s, ref i);
            if (s[i] == '}') { i++; return d; }
            while (true)
            {
                Ws(s, ref i);
                string k = Str(s, ref i);
                Ws(s, ref i);
                if (s[i] != ':') throw new FormatException("':' expected");
                i++;
                d[k] = Value(s, ref i);
                Ws(s, ref i);
                if (s[i] == ',') { i++; continue; }
                if (s[i] == '}') { i++; return d; }
                throw new FormatException("',' or '}' expected");
            }
        }
        if (c == '[')
        {
            List<object> a = new List<object>();
            i++; Ws(s, ref i);
            if (s[i] == ']') { i++; return a; }
            while (true)
            {
                a.Add(Value(s, ref i));
                Ws(s, ref i);
                if (s[i] == ',') { i++; continue; }
                if (s[i] == ']') { i++; return a; }
                throw new FormatException("',' or ']' expected");
            }
        }
        if (c == '"') return Str(s, ref i);
        if (string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
        if (string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
        if (string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
        int st = i;
        while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
        return double.Parse(s.Substring(st, i - st), NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    private static string Str(string s, ref int i)
    {
        if (s[i] != '"') throw new FormatException("string expected");
        i++;
        StringBuilder sb = new StringBuilder();
        while (s[i] != '"')
        {
            if (s[i] == '\\')
            {
                i++;
                char e = s[i];
                if (e == 'n') sb.Append('\n');
                else if (e == 'r') sb.Append('\r');
                else if (e == 't') sb.Append('\t');
                else if (e == 'b') sb.Append('\b');
                else if (e == 'f') sb.Append('\f');
                else if (e == 'u') { sb.Append((char)int.Parse(s.Substring(i + 1, 4), NumberStyles.HexNumber)); i += 4; }
                else sb.Append(e);
                i++;
            }
            else { sb.Append(s[i]); i++; }
        }
        i++;
        return sb.ToString();
    }

    public static string Write(object v)
    {
        StringBuilder sb = new StringBuilder();
        Emit(sb, v, 0);
        return sb.ToString();
    }

    private static void Emit(StringBuilder sb, object v, int ind)
    {
        if (v == null) { sb.Append("null"); return; }
        if (v is bool) { sb.Append((bool)v ? "true" : "false"); return; }
        if (v is string) { Quote(sb, (string)v); return; }
        if (v is double || v is float || v is int || v is long || v is decimal)
        {
            sb.Append(Convert.ToDouble(v, CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture));
            return;
        }
        Dictionary<string, object> d = v as Dictionary<string, object>;
        if (d != null)
        {
            sb.Append("{");
            bool first = true;
            foreach (KeyValuePair<string, object> kv in d)
            {
                sb.Append(first ? "\r\n" : ",\r\n"); first = false;
                sb.Append(' ', (ind + 1) * 4);
                Quote(sb, kv.Key); sb.Append(": ");
                Emit(sb, kv.Value, ind + 1);
            }
            sb.Append("\r\n").Append(' ', ind * 4).Append("}");
            return;
        }
        System.Collections.IEnumerable list = v as System.Collections.IEnumerable;
        if (list != null)
        {
            sb.Append("[");
            bool first = true;
            foreach (object o in list) { if (!first) sb.Append(", "); first = false; Emit(sb, o, ind + 1); }
            sb.Append("]");
            return;
        }
        Quote(sb, Convert.ToString(v, CultureInfo.InvariantCulture));
    }

    private static void Quote(StringBuilder sb, string s)
    {
        sb.Append('"');
        foreach (char c in s)
        {
            if (c == '"') sb.Append("\\\"");
            else if (c == '\\') sb.Append("\\\\");
            else if (c == '\n') sb.Append("\\n");
            else if (c == '\r') sb.Append("\\r");
            else if (c == '\t') sb.Append("\\t");
            else if (c < 32 || c > 126) sb.Append("\\u").Append(((int)c).ToString("x4"));
            else sb.Append(c);
        }
        sb.Append('"');
    }
}

// MonitorData\settings.json, shared with the PowerShell version. Keys this version does not use yet are kept as they are.
public static class AppSettings
{
    private static Dictionary<string, object> data = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
    private static string FilePath { get { return Path.Combine(Paths.DataDir, "settings.json"); } }

    private static readonly Dictionary<string, object> defaults = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
    {
        { "Theme", "Midnight" }, { "LastDarkTheme", "Midnight" }, { "Expanded", false },
        { "PosX", -99999.0 }, { "PosY", -99999.0 }, { "AlwaysOnTop", false },
        { "GpuDetails", true }, { "Glass", true }, { "GlassOpacity", 0.85 }, { "RefreshMs", 1000.0 },
        { "DesktopWidget", false }, { "DeskStyle", "Panel" }, { "DeskClock", true }, { "DeskStartHidden", true },
        { "DeskX", -99999.0 }, { "DeskY", -99999.0 }, { "CloseToBackground", true }, { "ExpandedTab", "System" },
        { "AlertsEnabled", true }, { "AlertPopups", true }, { "AlertSound", "Off" }, { "AlertCpu", true }, { "AlertGpu", true },
        { "AlertRam", true }, { "AlertDisk", true }, { "AlertOutage", true }, { "AlertSpeed", true }, { "CpuThreshold", 90.0 },
        { "GpuThreshold", 90.0 }, { "MemThreshold", 90.0 }, { "SustainedSec", 10.0 }, { "CooldownSec", 120.0 }, { "DiskFreePct", 10.0 },
        { "SlowLimit", 10.0 }, { "AutoSpeedTest", true }, { "HistoryEnabled", true }, { "HistoryIntervalSec", 5.0 },
        { "AlertBattery", true }, { "BatteryLowPct", 20.0 }, { "DataLimitGB", 0.0 }, { "DataResetDay", 1.0 }, { "ShowTaskbarBadge", true }, { "BadgeSide", "Left" }, { "NetView", "Devices" },
        { "UiScale", 1.0 }, { "SnapToCorner", false }, { "AutoHideFullscreen", true }, { "ClickThrough", false }, { "PauseWhenIdle", true },
        { "IdleMinutes", 5.0 }, { "HistoryKeepMonths", 0.0 }, { "HistoryCleanupMode", "Compress" }, { "LogLevel", "Normal" },
        { "SizeW", 0.0 }, { "SizeH", 0.0 }, { "SizeCW", 0.0 }, { "SizeCH", 0.0 }, { "AlertData", true }, { "WifiEnabled", true },
        { "DeviceAlerts", true }, { "AlertDns", true }, { "DataAlerted", "" }
    };

    public static void Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                Dictionary<string, object> d = Json.Parse(File.ReadAllText(FilePath, Encoding.UTF8)) as Dictionary<string, object>;
                if (d != null) data = d;
            }
        }
        catch (Exception ex) { Log.Write("settings.json could not be read (" + ex.Message + "); using the defaults", "WARN"); }
        foreach (KeyValuePair<string, object> kv in defaults) if (!data.ContainsKey(kv.Key) || data[kv.Key] == null) data[kv.Key] = kv.Value;
        // the same limits as the PowerShell version
        if (!Theme.IsKnown(Str("Theme"))) data["Theme"] = "Midnight";
        if (Str("AlertSound") != "Off" && Str("AlertSound") != "Soft" && Str("AlertSound") != "Red louder") data["AlertSound"] = "Off";
        if (Str("DeskStyle") != "Panel" && Str("DeskStyle") != "Transparent") data["DeskStyle"] = "Panel";
        double op = Num("GlassOpacity"); if (op < 0.55 || op > 0.95) data["GlassOpacity"] = 0.85;
        double rm = Num("RefreshMs"); if (rm < 500 || rm > 5000) data["RefreshMs"] = 1000.0;
        double us = Num("UiScale"); if (us < 0.8 || us > 1.5) data["UiScale"] = 1.0;
        Log.Quiet = Str("LogLevel") == "Quiet";
    }

    public static void Save()
    {
        try
        {
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, Json.Write(data), new UTF8Encoding(false));
            if (File.Exists(FilePath)) File.Delete(FilePath);
            File.Move(tmp, FilePath);
        }
        catch (Exception ex) { Log.Write("settings.json could not be saved: " + ex.Message, "WARN"); }
    }

    public static bool Bool(string k)
    {
        object v; if (!data.TryGetValue(k, out v) || v == null) return false;
        if (v is bool) return (bool)v;
        if (v is double) return (double)v != 0;
        bool b; return bool.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), out b) && b;
    }

    public static double Num(string k)
    {
        object v; if (!data.TryGetValue(k, out v) || v == null) return 0;
        if (v is double) return (double)v;
        if (v is bool) return (bool)v ? 1 : 0;
        double d; double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out d); return d;
    }

    public static string Str(string k)
    {
        object v; if (!data.TryGetValue(k, out v) || v == null) return "";
        return Convert.ToString(v, CultureInfo.InvariantCulture);
    }

    public static void Set(string k, object v)
    {
        if (v is int) v = (double)(int)v;
        data[k] = v;
        if (k == "LogLevel") Log.Quiet = Str("LogLevel") == "Quiet";
        Save();
        Log.Write("Setting " + k + " = " + Convert.ToString(v, CultureInfo.InvariantCulture));
    }
}

public static class Native
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    public struct MEMORYSTATUSEX
    {
        public uint dwLength; public uint dwMemoryLoad; public ulong ullTotalPhys; public ulong ullAvailPhys;
        public ulong ullTotalPageFile; public ulong ullAvailPageFile; public ulong ullTotalVirtual; public ulong ullAvailVirtual; public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")] public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [DllImport("user32.dll")] public static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    [DllImport("kernel32.dll")] public static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] public static extern IntPtr VirtualAllocEx(IntPtr hp, IntPtr addr, UIntPtr size, uint type, uint protect);
    [DllImport("kernel32.dll")] public static extern bool VirtualFreeEx(IntPtr hp, IntPtr addr, UIntPtr size, uint type);
    [DllImport("kernel32.dll")] public static extern bool ReadProcessMemory(IntPtr hp, IntPtr addr, byte[] buf, UIntPtr size, out UIntPtr read);
    [DllImport("kernel32.dll")] public static extern bool WriteProcessMemory(IntPtr hp, IntPtr addr, byte[] buf, UIntPtr size, out UIntPtr written);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);

    public static int Dpi(IntPtr hwnd)
    {
        try { uint d = GetDpiForWindow(hwnd); if (d > 0) return (int)d; } catch (Exception) { }
        using (Graphics g = Graphics.FromHwnd(hwnd)) return (int)g.DpiX;
    }

    // Rectangles of the desktop icons on the screen, read straight from the desktop's icon list (in Explorer's
    // memory, so the request and the answer go through a small buffer allocated there). Empty when icons are hidden.
    public static List<Rectangle> DesktopIconRects()
    {
        List<Rectangle> list = new List<Rectangle>();
        IntPtr lv;
        DesktopHost.IconHost(out lv);
        if (lv == IntPtr.Zero || !DesktopHost.IsWindowVisible(lv)) return list;
        uint pid; GetWindowThreadProcessId(lv, out pid);
        IntPtr hp = OpenProcess(0x0008 | 0x0010 | 0x0020 | 0x0400, false, pid);   // VM_OPERATION, VM_READ, VM_WRITE, QUERY_INFORMATION
        if (hp == IntPtr.Zero) return list;
        IntPtr mem = IntPtr.Zero;
        try
        {
            mem = VirtualAllocEx(hp, IntPtr.Zero, (UIntPtr)16, 0x3000, 0x04);           // MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE
            if (mem == IntPtr.Zero) return list;
            IntPtr res;
            SendMessageTimeout(lv, 0x1004, IntPtr.Zero, IntPtr.Zero, 2, 300, out res);  // LVM_GETITEMCOUNT
            int n = Math.Min(2000, res.ToInt32());
            byte[] buf = new byte[16];
            UIntPtr done;
            for (int i = 0; i < n; i++)
            {
                Array.Clear(buf, 0, 16);                                                 // left = LVIR_BOUNDS (0)
                WriteProcessMemory(hp, mem, buf, (UIntPtr)16, out done);
                IntPtr ok;
                if (SendMessageTimeout(lv, 0x100E, (IntPtr)i, mem, 2, 300, out ok) == IntPtr.Zero || ok == IntPtr.Zero) continue; // LVM_GETITEMRECT
                if (!ReadProcessMemory(hp, mem, buf, (UIntPtr)16, out done)) continue;
                POINT a; a.X = BitConverter.ToInt32(buf, 0); a.Y = BitConverter.ToInt32(buf, 4);
                POINT b; b.X = BitConverter.ToInt32(buf, 8); b.Y = BitConverter.ToInt32(buf, 12);
                ClientToScreen(lv, ref a); ClientToScreen(lv, ref b);
                if (b.X > a.X && b.Y > a.Y) list.Add(Rectangle.FromLTRB(a.X, a.Y, b.X, b.Y));
            }
        }
        catch (Exception ex) { Log.Once("Desktop icons", ex); }
        finally
        {
            if (mem != IntPtr.Zero) VirtualFreeEx(hp, mem, UIntPtr.Zero, 0x8000);    // MEM_RELEASE
            CloseHandle(hp);
        }
        return list;
    }
}