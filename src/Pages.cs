// Pages.cs - the web pages (history, network dashboard, provider report, alerts log), built by the same
// HistoryPage class and HTML template as the PowerShell version, in the theme's colours.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

public static class Pages
{
    private static string template;
    private static Timer poll;
    private static string pending = "";

    private static string Template()
    {
        if (template != null) return template;
        using (Stream st = Assembly.GetExecutingAssembly().GetManifestResourceStream("history-template.html"))
        using (StreamReader r = new StreamReader(st, Encoding.UTF8)) template = r.ReadToEnd();
        return template;
    }

    private static string Hex(Color c) { return "#" + c.R.ToString("x2") + c.G.ToString("x2") + c.B.ToString("x2"); }

    public static string ThemeCss()
    {
        return ":root{--bg:" + Hex(Theme.Bg) + ";--header:" + Hex(Theme.Header) + ";--border:" + Hex(Theme.Border) + ";--hover:" + Hex(Theme.Hover) +
            ";--chip:" + Hex(Theme.Chip) + ";--track:" + Hex(Theme.Track) + ";--panel:" + Hex(Theme.Panel) + ";--panelline:" + Hex(Theme.PanelLine) +
            ";--text:" + Hex(Theme.Text) + ";--muted:" + Hex(Theme.Muted) + ";--teal:" + Hex(Theme.Teal) + ";--blue:" + Hex(Theme.Blue) +
            ";--amber:" + Hex(Theme.Amber) + ";--red:" + Hex(Theme.Red) + ";}";
    }

    // tab: "over" (history.html), "net" (network.html), "report" (provider-report.html), "alerts" (alerts.html)
    public static void Open(string tab)
    {
        if (HistoryPage.Status == "running") return;
        string file = tab == "net" ? "network.html" : tab == "report" ? "provider-report.html" : tab == "alerts" ? "alerts.html" : "history.html";
        pending = Path.Combine(Paths.DataDir, file);
        HistoryPage.SlowLimit = (int)AppSettings.Num("SlowLimit");
        HistoryPage.DataLimitGB = (int)AppSettings.Num("DataLimitGB");
        HistoryPage.DataResetDay = Math.Max(1, (int)AppSettings.Num("DataResetDay"));
        try { HistoryPage.BuildAsync(Paths.DataDir, pending, Template(), ThemeCss(), tab); }
        catch (Exception ex) { Log.Write("Web page could not be built: " + ex.Message, "WARN"); return; }
        Log.Write("Building " + file);
        if (poll == null)
        {
            poll = new Timer(); poll.Interval = 200;
            poll.Tick += delegate
            {
                string st = HistoryPage.Status;
                if (st == "running") return;
                poll.Stop();
                if (st == "done") { try { Process.Start(pending); } catch (Exception ex) { Log.Write("Open web page failed: " + ex.Message, "WARN"); } }
                else Log.Write("Web page failed: " + st, "WARN");
            };
        }
        poll.Stop(); poll.Start();
    }
}
