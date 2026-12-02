// Theme.cs - colours, fonts, number formatting and the status line; the same rules as the PowerShell version.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using Microsoft.Win32;

public static class Theme
{
    public static readonly string[] Names = { "Midnight", "Ocean", "Forest", "Plum", "Crimson", "Graphite", "Light" };
    private static readonly int[][] Rgb = {
        new[] { 21, 28, 38 }, new[] { 14, 34, 60 }, new[] { 16, 42, 34 }, new[] { 40, 26, 58 },
        new[] { 56, 22, 30 }, new[] { 30, 30, 32 }, new[] { 243, 245, 248 } };

    public static bool Light;          // a light theme is in use (dark text, colours mixed towards black)
    public static string Applied = "";
    public static Color Bg, Header, Border, Hover, Chip, Track, Panel, PanelLine, Text, Muted, Teal, Blue, Amber, Red, Off;

    public static bool IsKnown(string n) { return n == "Auto" || n == "Custom" || Array.IndexOf(Names, n) >= 0; }

    private static DateTime winAt = DateTime.MinValue; private static bool winLight;
    public static bool WindowsAppsLight()
    {
        if ((DateTime.Now - winAt).TotalSeconds < 4) return winLight;
        winAt = DateTime.Now;
        try
        {
            object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0);
            winLight = (v is int) && (int)v == 1;
        }
        catch (Exception) { winLight = false; }
        return winLight;
    }

    public static string Effective()
    {
        string n = AppSettings.Str("Theme");
        if (n == "Auto")
        {
            if (WindowsAppsLight()) return "Light";
            string d = AppSettings.Str("LastDarkTheme");
            return (Array.IndexOf(Names, d) >= 0 && d != "Light") || d == "Custom" ? d : "Midnight";
        }
        return n;
    }

    private static int[] ThemeRgb(string n)
    {
        if (n == "Custom")
        {
            try
            {
                string[] p = AppSettings.Str("CustomColor").Split(',');
                // clamped: a value above 255 (the file is shared and can be edited by hand) would make Color.FromArgb throw at start-up
                return new[] { Math.Max(0, Math.Min(255, int.Parse(p[0].Trim()))), Math.Max(0, Math.Min(255, int.Parse(p[1].Trim()))), Math.Max(0, Math.Min(255, int.Parse(p[2].Trim()))) };
            }
            catch (Exception) { }
        }
        int i = Array.IndexOf(Names, n);
        return Rgb[i < 0 ? 0 : i];
    }

    private static Color Mix(int[] bg, double amt)
    {
        if (Light)
        {
            double k = Math.Min(1.0, amt * 1.35);
            return Color.FromArgb((int)Math.Round(bg[0] * (1 - k)), (int)Math.Round(bg[1] * (1 - k)), (int)Math.Round(bg[2] * (1 - k)));
        }
        return Color.FromArgb((int)Math.Round(bg[0] + (255 - bg[0]) * amt), (int)Math.Round(bg[1] + (255 - bg[1]) * amt), (int)Math.Round(bg[2] + (255 - bg[2]) * amt));
    }

    public static void Build()
    {
        Applied = Effective();
        int[] rgb = ThemeRgb(Applied);
        Light = (0.299 * rgb[0] + 0.587 * rgb[1] + 0.114 * rgb[2]) > 150;
        Bg = Color.FromArgb(rgb[0], rgb[1], rgb[2]);
        Header = Mix(rgb, 0.045); Border = Mix(rgb, 0.11); Hover = Mix(rgb, 0.13); Chip = Mix(rgb, 0.07);
        Track = Mix(rgb, 0.13); Panel = Mix(rgb, 0.03); PanelLine = Mix(rgb, 0.075);
        if (Light)
        {
            Text = Color.FromArgb(22, 28, 38); Muted = Color.FromArgb(94, 106, 124); Teal = Color.FromArgb(16, 150, 100);
            Blue = Color.FromArgb(37, 99, 235); Amber = Color.FromArgb(190, 105, 0); Red = Color.FromArgb(210, 40, 40); Off = Color.FromArgb(128, 140, 156);
        }
        else
        {
            Text = Color.FromArgb(236, 241, 247); Muted = Color.FromArgb(140, 156, 176); Teal = Color.FromArgb(104, 214, 160);
            Blue = Color.FromArgb(116, 172, 250); Amber = Color.FromArgb(245, 178, 70); Red = Color.FromArgb(244, 100, 92); Off = Color.FromArgb(100, 116, 139);
        }
    }

    public static void Set(string name)
    {
        AppSettings.Set("Theme", name);
        if (name != "Auto" && name != "Light") AppSettings.Set("LastDarkTheme", name);
        Build();
    }

    public static Color A(Color c, int alpha) { return Color.FromArgb(Math.Max(0, Math.Min(255, alpha)), c.R, c.G, c.B); }
    public static Color Load(double pct) { return pct < 60 ? Teal : (pct <= 85 ? Amber : Red); }
    public static Color Value(double pct) { return pct < 60 ? Text : (pct <= 85 ? Amber : Red); }
    public static Color Health(string level) { return level == "bad" ? Red : (level == "warn" ? Amber : Teal); }
}

// fonts in pixels so they follow the window's own scale (the same sizes as the PowerShell version)
public sealed class Fonts : IDisposable
{
    public Font Title, PanelTitle, Tile, Gauge, Muted, Chip, Num;
    public readonly double Scale;

    private static string Pick(string want, string fallback)
    {
        foreach (FontFamily f in FontFamily.Families) if (string.Equals(f.Name, want, StringComparison.OrdinalIgnoreCase)) return want;
        return fallback;
    }

    // looked up once: the taskbar widget and the hover card make a new Fonts every second, and listing every installed
    // font each time is slow and leaves hundreds of FontFamily objects for the finalizer
    private static string semiName, numName;

    public Fonts(double scale)
    {
        Scale = scale;
        if (semiName == null) { string sm = Pick("Segoe UI Semibold", "Segoe UI"); numName = Pick("Bahnschrift", sm); semiName = sm; }
        string fam = "Segoe UI", semi = semiName, num = numName;
        Title = F(semi, 10.5, FontStyle.Regular); PanelTitle = F(semi, 9, FontStyle.Regular); Tile = F(num, 15.5, FontStyle.Regular);
        Gauge = F(num, 19, FontStyle.Regular); Muted = F(fam, 8, FontStyle.Regular); Chip = F(fam, 8.5, FontStyle.Regular); Num = F(num, 9.5, FontStyle.Regular);
    }

    private Font F(string fam, double pt, FontStyle st) { return new Font(fam, (float)(pt * 96.0 / 72.0 * Scale), st, GraphicsUnit.Pixel); }

    public void Dispose() { foreach (Font f in new[] { Title, PanelTitle, Tile, Gauge, Muted, Chip, Num }) if (f != null) f.Dispose(); }
}

public static class Fmt
{
    public static string N(double v, string f) { return v.ToString(f, CultureInfo.CurrentCulture); }

    public static string Speed(double bps)
    {
        double kb = bps / 1024.0;
        if (kb < 1) return "0 KB/s";
        if (kb < 10) return N(kb, "0.0") + " KB/s";
        if (kb < 1000) return N(kb, "0") + " KB/s";
        double mb = kb / 1024.0;
        if (mb < 10) return N(mb, "0.00") + " MB/s";
        if (mb < 1000) return N(mb, "0.0") + " MB/s";
        return N(mb / 1024.0, "0.00") + " GB/s";
    }

    public static string Size(double bytes)
    {
        double gb = bytes / 1073741824.0;
        if (gb >= 1000) return N(gb / 1024.0, "0.0") + " TB";
        if (gb >= 1) return N(gb, "0.0") + " GB";
        return N(bytes / 1048576.0, "0") + " MB";
    }

    public static string Mhz(double mhz) { return mhz >= 1000 ? N(mhz / 1000.0, "0.00") + " GHz" : N(mhz, "0") + " MHz"; }

    public static readonly string Deg = ((char)176).ToString() + "C";
}

// the status line: the worst problem wins, "+N more" for the rest
public static class Health
{
    public sealed class Issue { public string L; public string Text; public Issue(string l, string t) { L = l; Text = t; } }

    public static string GpuTempLevel(double t, double slow)
    {
        double bad = 92, warn = 85;
        if (slow > 0) { bad = slow - 2; warn = Math.Max(80.0, slow - 8); }
        return t >= bad ? "bad" : (t >= warn ? "warn" : "ok");
    }

    public static List<Issue> Issues(Snapshot d)
    {
        List<Issue> l = new List<Issue>();
        if (d == null) return l;
        double cpu = Avg(d.HistCpu, 5);
        if (cpu >= 90) l.Add(new Issue(cpu >= 97 ? "bad" : "warn", "High CPU " + Fmt.N(cpu, "0") + "%" + (d.TopCpuName != "" ? "  " + d.TopCpuName : "")));
        double mem = d.MemPct;
        if (mem >= 90) l.Add(new Issue(mem >= 95 ? "bad" : "warn", "High memory " + Fmt.N(mem, "0") + "%"));
        double gpu = Avg(d.HistGpu, 5);
        if (gpu >= 95) l.Add(new Issue("warn", "High GPU " + Fmt.N(gpu, "0") + "%"));
        if (d.GpuHw != null && d.GpuHw.Ok && d.GpuHw.TempC >= 0)
        {
            string tl = GpuTempLevel(d.GpuHw.TempC, d.GpuHw.TempSlowdownC);
            if (tl != "ok") l.Add(new Issue(tl, "GPU hot " + d.GpuHw.TempC + Fmt.Deg));
        }
        if (d.HasBattery && !d.Charging && d.BatteryPct >= 0 && d.BatteryPct <= Math.Max(5, AppSettings.Num("BatteryLowPct")))
            l.Add(new Issue(d.BatteryPct <= 10 ? "bad" : "warn", "Battery low " + Fmt.N(d.BatteryPct, "0") + "%"));
        foreach (DriveRow r in d.Drives)
            if (r.Total > 0 && r.Free / r.Total < 0.10) l.Add(new Issue(r.Free / r.Total < 0.05 ? "bad" : "warn", "Low disk space " + r.Name));
        // the most serious first; equally serious ones keep their order (CPU, memory, GPU, drives)
        List<Issue> sorted = new List<Issue>();
        foreach (string lv in new[] { "bad", "warn" }) foreach (Issue i in l) if (i.L == lv) sorted.Add(i);
        return sorted;
    }

    private static int Rank(string l) { return l == "bad" ? 2 : (l == "warn" ? 1 : 0); }

    private static double Avg(double[] h, int n)
    {
        if (h == null || h.Length == 0) return 0;
        int k = Math.Min(n, h.Length); double s = 0;
        for (int i = h.Length - k; i < h.Length; i++) s += h[i];
        return s / k;
    }

    public static void Line(Snapshot d, out string level, out string text)
    {
        List<Issue> l = Issues(d);
        if (l.Count == 0) { level = "ok"; text = "All systems normal"; return; }
        level = l[0].L;
        text = l[0].Text + (l.Count > 1 ? "  +" + (l.Count - 1) + " more" : "");
    }
}
