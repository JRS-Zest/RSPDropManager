using System.Collections.Generic;
using System.IO;
using System.Text;
using RSPDropManagerApp.Models;
using System.Linq;
using System;

namespace RSPDropManagerApp.Services
{
    public static class FileService
    {
        public class LoadResult
        {
            public List<ItemEntry> Items { get; set; } = new List<ItemEntry>();
            public List<string> RawLines { get; set; } = new List<string>();
            public int SkippedCount { get; set; }
        }

        // LoadResult contains all raw lines and UI items (skipping ignored IDs)
        public static LoadResult LoadLines(string path)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var result = new LoadResult();
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan);
                using var sr = new StreamReader(fs, Encoding.Default);
                string? line;
                int index = 0;
                while ((line = sr.ReadLine()) != null)
                {
                    // always keep raw line
                    result.RawLines.Add(line);
                    var parsed = Parser.ParseLine(line, index);
                    if (parsed != null)
                    {
                        // skip entries with ID 65535 for UI list
                        if (parsed.Id == "65535")
                        {
                            result.SkippedCount++;
                        }
                        else
                        {
                            result.Items.Add(parsed);
                        }
                    }
                    index++;
                }

                try
                {
                    var logdir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RSPDropManagerApp");
                    Directory.CreateDirectory(logdir);
                    var msg = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\tRead encoding chosen: default\tRawLines=" + result.RawLines.Count + "\tItems=" + result.Items.Count + "\tSkipped=" + result.SkippedCount + "\tElapsed(ms)=" + sw.ElapsedMilliseconds + "\n";
                    File.AppendAllText(Path.Combine(logdir, "error.log"), msg);
                }
                catch { }
            }
            catch (Exception ex)
            {
                try
                {
                    var logdir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RSPDropManagerApp");
                    Directory.CreateDirectory(logdir);
                    File.AppendAllText(Path.Combine(logdir, "error.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\tLoadLines error: " + ex.Message + "\n");
                }
                catch { }
            }
            return result;
        }

        

        // SaveLines: take original raw lines and apply state changes from editable items
        public static void SaveLines(string path, List<string> rawLines, List<ItemEntry> items)
        {
            // Map items by LineIndex for quick lookup
            var map = items.ToDictionary(x => x.LineIndex, x => x);
            var outLines = new List<string>(rawLines.Count);
            for (int i = 0; i < rawLines.Count; i++)
            {
                var raw = rawLines[i] ?? string.Empty;
                if (map.TryGetValue(i, out var e))
                {
                    if (raw.Length >= 1)
                    {
                        outLines.Add(e.State + raw.Substring(1));
                    }
                    else
                    {
                        outLines.Add(e.State.ToString());
                    }
                }
                else
                {
                    // untouched line (including skipped IDs)
                    outLines.Add(raw);
                }
            }
            File.WriteAllLines(path, outLines, Encoding.Default);
        }
    }
}
