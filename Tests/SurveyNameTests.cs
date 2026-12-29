#if CK3_RULE_TESTS
using System;
using static CK3TabletopMod.CK3ToponymRules;
using Forecast = CK3TabletopMod.CK3DeJureForecast;

namespace CK3TabletopMod
{
    internal static class SurveyNameTests
    {
        private static CK3DeJureRegister Register(int width, params ushort[] cells)
        {
            var map = new CK3DeJureRegister(width, cells.Length / width, cells);
            int total = 0;
            foreach (ushort id in cells) total = Math.Max(id, total);
            for (int tier = 0; tier < CK3DeJureRegister.Tiers; tier++)
                for (int i = 0; i < total; i++)
                    map.Titles[tier].Add(new DeJureTitle
                    {
                        Name = "旧地" + i, Named = true, Parent = tier == 5 ? -1 : i
                    });
            Check.True(map.Rebuild(), "legal source for the map close-up");
            return map;
        }

        private static Forecast Propose(CK3DeJureRegister old, CK3DeJureRegister next)
        {
            var match = CK3DeJureContinuity.Match(old, next);
            return new Forecast(old, next, match.NewIndex, match.ManualSuccessor);
        }

        private static int CountInk(Forecast.Miniature chart, int rgb)
        {
            int count = 0;
            for (int i = 0; i < chart.RGB.Length; i += 3)
                if (((chart.RGB[i] << 16) | (chart.RGB[i + 1] << 8) | chart.RGB[i + 2]) == rgb) count++;
            return count;
        }

        internal static void Run()
        {
            var old = Register(4, 1, 1, 1, 0, 2, 2, 3, 3);
            var next = Register(4, 1, 1, 0, 0, 1, 1, 2, 2);
            for (int tier = 0; tier < 6; tier++)
            {
                var a = old.Titles[tier][0];
                a.ToponymStyle = Locked;
                a.Name = "长安";
                SetReading(a, 5, "永安汗庭");
                SetReading(old.Titles[tier][1], 4, "东海");
            }

            var report = Propose(old, next);
            Check.Equal(12, report.BeforeLocks, "base and local readings count once per title");
            Check.Equal(6, report.LostNames.Count, "unmatched places include all six tiers");
            Check.Equal(6, report.KeptNames.Count, "the larger of two competing places wins");
            for (int i = 0; i < 6; i++)
            {
                var lost = report.LostNames[i];
                var kept = report.KeptNames[i];
                Check.True(lost.Tier == i && lost.Index == 1 && lost.Target == -1 &&
                    !lost.Locked && lost.Readings[4] == "东海", "identify the exact lost reading");
                Check.True(kept.Tier == i && kept.Index == 0 && kept.Target == 0 && kept.Locked &&
                    kept.Name == "长安" && kept.NewName == "长安", "retained base points to the named destination");
                Check.True(kept.Original.Count == 3 && kept.Proposed.Count == 4 && kept.Overlap == 2,
                    "original, proposed and common ground are distinct");
                Check.True(lost.Original.Count == 2 && lost.Proposed.Count == 0 && lost.Overlap == 0,
                    "do not show a false successor for a dropped name");
            }
            var item = report.KeptNames[0];
            Check.True(item.Matches("安") && item.Matches("汗庭") && !item.Matches("东海"),
                "search both the original and the cultural reading");
            var oldOnly = new Forecast.ManualName(0, 1, new DeJureTitle { Name = "North" }, 1,
                new DeJureTitle { Name = "South" });
            Check.True(oldOnly.Matches("NOR") && oldOnly.Matches("south") && !oldOnly.Matches("east"),
                "case-insensitive search includes a newly drawn base name");
            var chart = new Forecast.Miniature(report, item);
            Check.True(chart.Width == 640 && chart.Height == 320, "bounded local canvas");
            Check.True(CountInk(chart, 0xFF8265) > 0 && CountInk(chart, 0xEAC584) > 0 &&
                CountInk(chart, 0x62E2C1) > 0, "colored old, common and new cells");
            chart = new Forecast.Miniature(report, report.LostNames[0]);
            Check.True(CountInk(chart, 0xFF8265) > 0 && CountInk(chart, 0xEAC584) == 0 &&
                CountInk(chart, 0x62E2C1) == 0, "lost title has red footprint alone");
            SetReading(old.Titles[0][1], 4, "海岸");
            next.Titles[0][0].Name = "北都";
            Check.True(report.LostNames[0].Readings[4] == "东海" && report.KeptNames[0].NewName == "长安",
                "the ledger is a snapshot, independent of later edits");

            var single = Register(1, 1);
            single.Titles[0][0].ToponymStyle = Locked;
            var unchanged = Propose(single, single.Copy());
            chart = new Forecast.Miniature(unchanged, unchanged.KeptNames[0]);
            Check.True(!unchanged.Changed && CountInk(chart, 0xEAC584) > 0,
                "one-cell island centered with no reassignment");
        }
    }
}
#endif
