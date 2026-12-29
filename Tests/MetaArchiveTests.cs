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
            RuntimeRetention();
            ReservedCultures();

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

        private static void ReservedCultures()
        {
            var live = new HashSet<long>(Enumerable.Range(1, 500).Select(i => (long)i));
            long[] families = { 501, 502, 502, 10001 };
            var archive = Enumerable.Range(1, 900).Select(i => (long)i).ToArray();
            var styles = Enumerable.Range(1, 3000).Select(i => (long)i).ToArray();
            var ethnicities = new[] { 8L, 4000L, long.MaxValue };
            var keep = CK3MetaArchive.CultureIds(live, families, archive, styles, ethnicities);
            Check.True(live.IsSubsetOf(keep) && families.All(keep.Contains),
                "Every active culture and every house reference is protected");
            Check.Equal(live.Count + 3 + CK3MetaArchive.HistoryLimit, keep.Count,
                "Repeated references and protected historical houses consume no history slots");
            Check.True(keep.Contains(837) && keep.Contains(900) && !keep.Contains(836) && !keep.Contains(3000),
                "Short-lived higher IDs never displace visible history");
            live.Add(837);
            var restored = CK3MetaArchive.CultureIds(live, families, archive.Reverse(), styles, ethnicities);
            Check.True(restored.Contains(836) && restored.Contains(837), "A restored culture frees a history slot");

            var sparse = CK3MetaArchive.CultureIds(live, families, new long[] { 501, 600 }, styles, ethnicities);
            Check.Equal(live.Count + 3 + CK3MetaArchive.HistoryLimit, sparse.Count,
                "The two naming caches share spare history slots");
            Check.True(sparse.Contains(600) && sparse.Contains(3000) && sparse.Contains(long.MaxValue),
                "Fill unused history with both style-only and ethnicity-only entries");
            var pending = CK3MetaArchive.CultureIds(null, families, archive, styles, ethnicities);
            Check.True(styles.Concat(ethnicities).Concat(families).All(pending.Contains),
                "A missing manager cannot retire names");
        }

        private static void RuntimeRetention()
        {
            const int live = 2048, total = 4096;
            int limit = CK3MetaArchive.HistoryLimit;
            Check.True(!CK3MetaArchive.OverBudget(live + limit, live, live + limit),
                "Stable worlds at the history limit do not rebuild every year");
            Check.True(CK3MetaArchive.OverBudget(live + limit + 1, live),
                "One more retirement starts compaction");
            Check.True(CK3MetaArchive.OverBudget(1, 1, total),
                "Name reservations cannot accumulate forever without a record");

            var rows = Enumerable.Range(1, total).ToDictionary(i => (long)i, i => new[] { "row" + i });
            rows[live + 1][0] = "ROW1";
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "native-only" };
            var kept = CK3MetaArchive.Retained(rows, 0, id => id <= live, row => names.Add(row[0]));
            Check.Equal(live + limit, kept.Count, "A stale empty display list never displaces registered records");
            Check.True(Enumerable.Range(1, live).All(id => ReferenceEquals(rows[id], kept[id])),
                "Open pages and interrupted stages retain their live objects");
            Check.True(kept.ContainsKey(total - limit + 1) && !kept.ContainsKey(total - limit),
                "Memory and disk retain the same retired IDs");
            Check.True(names.Contains("NATIVE-ONLY") && names.Contains("row1") && names.Contains("row4096") &&
                !names.Contains("row3000"), "Release expired names without freeing a live duplicate or a pending name");
            Check.Equal(total, CK3MetaArchive.Retained(rows, 0, null).Count,
                "An unavailable registry cannot erase valid records");

            for (long id = total + 1; id <= total + limit; id++) kept.Add(id, new[] { "new" + id });
            var revived = CK3MetaArchive.Retained(kept, live + 1, id => id <= live || id == total);
            Check.Equal(live + 1 + limit, revived.Count, "A returned ID no longer consumes a retired slot");
            Check.True(ReferenceEquals(rows[total], revived[total]) && revived.ContainsKey(total + 1) &&
                !revived.ContainsKey(total - 1), "Restored metadata survives later generations");
        }
    }
}
#endif
