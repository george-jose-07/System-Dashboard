// Cleanup.cs - old monthly history files: keep HistoryKeepMonths months (0 = keep everything); older ones are
// compressed (history-YYYY-MM.csv.gz, still shown by the web pages) or deleted, as HistoryCleanupMode says.
using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Threading;

public static class Cleanup
{
    private static volatile bool busy;

    public static void Run()
    {
        int keep = (int)AppSettings.Num("HistoryKeepMonths");
        if (keep <= 0 || busy) return;
        busy = true;
        string mode = AppSettings.Str("HistoryCleanupMode");
        Thread t = new Thread(delegate()
        {
            try
            {
                DateTime cutoff = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-(keep - 1));
                foreach (string pattern in new[] { "history-*.csv", "network-*.csv", "history-*.csv.gz", "network-*.csv.gz" })
                    foreach (string f in Directory.GetFiles(Paths.DataDir, pattern))
                    {
                        string name = Path.GetFileName(f);
                        int dash = name.IndexOf('-');
                        DateTime month;
                        if (dash < 0 || name.Length < dash + 8 || !DateTime.TryParseExact(name.Substring(dash + 1, 7), "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out month)) continue;
                        if (month >= cutoff) continue;
                        if (mode == "Delete") { File.Delete(f); Log.Write("Deleted old history " + name); }
                        else if (!f.EndsWith(".gz"))
                        {
                            using (FileStream src = File.OpenRead(f))
                            using (FileStream dst = File.Create(f + ".gz"))
                            using (GZipStream gz = new GZipStream(dst, CompressionMode.Compress)) src.CopyTo(gz);
                            File.Delete(f);
                            Log.Write("Compressed old history " + name);
                        }
                    }
            }
            catch (Exception ex) { Log.Once("History cleanup", ex); }
            finally { busy = false; }
        });
        t.IsBackground = true; t.Start();
    }
}
