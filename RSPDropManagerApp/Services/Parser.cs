using System.Collections.Generic;
using System.Text.RegularExpressions;
using RSPDropManagerApp.Models;

namespace RSPDropManagerApp.Services
{
    public static class Parser
    {
        private static readonly Regex _lineRegex = new Regex("^\\s*(\\S+)\\s+(\\S+)\\s+(.*)$", RegexOptions.Compiled);

        public static ItemEntry? ParseLine(string line, int index)
        {
            if (string.IsNullOrEmpty(line)) return null;
            var entry = new ItemEntry();
            entry.RawLine = line;
            entry.LineIndex = index;
            entry.State = line.Length > 0 ? line[0] : '+';
            var rest = line.Length > 1 ? line.Substring(1) : string.Empty;
            var m = _lineRegex.Match(rest);
            if (m.Success)
            {
                entry.Id = m.Groups[1].Value.Trim();
                entry.Category = m.Groups[2].Value.Trim();
                entry.Name = m.Groups[3].Value.TrimEnd();
            }
            else
            {
                // fallback: try simple split
                var parts = rest.Trim().Split(new char[] {' '}, 3, System.StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 3)
                {
                    entry.Id = parts[0];
                    entry.Category = parts[1];
                    entry.Name = parts[2];
                }
                else if (parts.Length == 2)
                {
                    entry.Id = parts[0];
                    entry.Category = parts[1];
                    entry.Name = string.Empty;
                }
                else if (parts.Length == 1)
                {
                    entry.Id = parts[0];
                }
            }
            return entry;
        }
    }
}
