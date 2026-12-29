#if CK3_RULE_TESTS
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace CK3TabletopMod
{
    internal static class MetaArchiveTests
    {
        internal static void Run()
        {
            var ids = new List<long>(Enumerable.Range(1, 300).Select(i => (long)i));
            ids.AddRange(new long[] { 0, -1, long.MaxValue });
            var saved = CK3MetaArchive.SavedIds(ids, id => id > 150 || id == 1).ToList();
            Check.Equal(152 + CK3MetaArchive.HistoryLimit, saved.Count, "Active records do not share the history budget");
            Check.True(saved.Contains(1) && saved.Contains(long.MaxValue), "Old and new active IDs both survive");
            Check.True(saved.Contains(87) && !saved.Contains(86), "Only recent retired IDs consume history space");
            Check.Equal(301, CK3MetaArchive.SavedIds(ids, null).Count(), "Manager not ready, keep all valid IDs");
            ids.Reverse();
            Check.True(saved.SequenceEqual(CK3MetaArchive.SavedIds(ids, id => id > 150 || id == 1)),
                "Order is independent of dictionary insertion");

            Check.Equal("100%0A%7C", CK3MetaArchive.Rows("LNG|5|100%0A%7C|2\r\n").Single()[2],
                "Legacy saves never unescape percent signs");
            Check.Equal(0, CK3MetaArchive.Rows(null).Count(), "Clean start");
            Check.Equal(1, CK3MetaArchive.Rows("\nLE|4|10|a|b|17\ntruncated\n\n").Count(), "Ignore incomplete lines");
            string value = "  祈祷 | %0A 100%\r\n长安\n%257C| %25\r  ";
            var archive = new StringBuilder(CK3MetaArchive.Header + "\n");
            foreach (long id in saved)
            {
                archive.Append("CE|").Append(id).Append("|1086|教案|")
                    .Append(CK3MetaArchive.Escape(value)).Append("|9\n");
            }
            var rows = CK3MetaArchive.Rows(archive.ToString()).ToList();
            Check.Equal(saved.Count, rows.Count, "Special names cannot inject rows");
            Check.True(rows.All(row => row.Length == 6 && row[4] == value && row[5] == "9"),
                "Pipes, percent signs, newlines and Unicode survive exactly");
            Check.True(saved.SequenceEqual(rows.Select(row => long.Parse(row[1]))), "64-bit IDs survive serialization");
        }
    }
}
#endif
