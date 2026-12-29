using System;
using System.Collections.Generic;
using System.IO;

namespace CK3TabletopMod
{
    // The game stores the three registers together as a single map custom string.
    // Keep the original fields and tags. Only new, explicitly marked saves unescape
    // text so e.g. an old city literally called "100%7C" keeps its name.
    internal static class CK3MetaArchive
    {
        internal const string Header = "CK3META|2";
        internal const int HistoryLimit = 64;

        internal static string Escape(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            return value.Replace("%", "%25").Replace("|", "%7C").Replace("\n", "%0A").Replace("\r", "%0D");
        }

        internal static IEnumerable<string[]> Rows(string raw)
        {
            if (string.IsNullOrEmpty(raw)) yield break;
            using (var reader = new StringReader(raw))
            {
                string row = reader.ReadLine();
                bool escaped = row == Header;
                if (escaped) row = reader.ReadLine();
                while (row != null)
                {
                    if (row.Length >= 4)
                    {
                        string[] columns = row.Split('|');
                        if (escaped)
                        {
                            for (int i = 2; i < columns.Length; i++)
                                if (columns[i].IndexOf('%') >= 0)
                                    columns[i] = columns[i].Replace("%0D", "\r").Replace("%0A", "\n")
                                        .Replace("%7C", "|").Replace("%25", "%");
                        }
                        if (columns.Length >= 4) yield return columns;
                    }
                    row = reader.ReadLine();
                }
            }
        }

        // All living entries are authoritative. Only retired IDs compete for
        // the history budget. If managers are still loading, keep every entry.
        internal static IEnumerable<long> SavedIds(IEnumerable<long> ids, Func<long, bool> alive)
        {
            var keys = new List<long>(ids);
            keys.Sort();
            int spare = HistoryLimit;
            for (int i = keys.Count - 1; i >= 0; i--)
            {
                long id = keys[i];
                if (id <= 0) continue;
                if (alive != null && !alive(id))
                {
                    if (spare == 0) continue;
                    spare--;
                }
                yield return id;
            }
        }
    }
}
