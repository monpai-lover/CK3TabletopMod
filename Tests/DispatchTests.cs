#if CK3_RULE_TESTS
using System;
using System.Collections.Generic;
using System.Globalization;

namespace CK3TabletopMod
{
    internal static class DispatchTests
    {
        internal static void Run()
        {
            const int now = 1042;
            var revolt = new CK3UprisingEventData
            {
                KingdomId = 5000000001, CityId = 5000000002, Id = 6,
                UnrestScore = 122, SpawnedYear = 1041, IntrigueFailed = true,
                LeaderName = "清川|左营\n首领", KindTag = "归义军", TitleZh = "城中争议", BodyZh = "请减税。\nشهد"
            };
            string save = CK3CourtDispatches.Write(revolt);
            var news = CK3CourtDispatches.Uprising(save, now);
            Check.True(news != null && news != revolt && news.IntrigueFailed, "intrigue failure survives load");
            Check.Equal(revolt.KingdomId, news.KingdomId, "large realm ID");
            Check.Equal(revolt.CityId, news.CityId, "large town ID");
            Check.Equal(122, news.UnrestScore, "computed risk can exceed the unrest meter");
            Check.Equal(revolt.BodyZh, news.BodyZh, "multiline report");
            Check.Equal(revolt.LeaderName, news.LeaderName, "delimiters in names");
            Check.True(CK3CourtDispatches.Uprising(save, 1040) == null, "reject a future uprising");
            Check.True(CK3CourtDispatches.Uprising(save + "!", now) == null, "reject invalid base64");
            Check.True(CK3CourtDispatches.Uprising("1|1|2|50|1010|1|/w==|QQ==|QQ==|QQ==", now) == null,
                "reject invalid UTF-8");
            Check.True(CK3CourtDispatches.Uprising(save.Replace("|1041|1|", "|1041|2|"), now) == null,
                "reject invalid status");
            var faction = new PendingFactionUltimatum
            {
                FactionType = 3, LiegeId = 7, LeaderId = 21, Year = now, PowerRatio = 1.121365f,
                MemberIds = new List<long> { 19, 21, 22 }, ArrestFailed = true
            };
            CultureInfo original = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
                save = CK3CourtDispatches.Write(faction);
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
                var request = CK3CourtDispatches.Faction(save, now);
                Check.True(request != null && request.ArrestFailed && request.LeaderId == 21, "no free arrest reroll");
                Check.Equal(19L, request.MemberIds[0], "faction order retained");
                Check.Equal(22L, request.MemberIds[2], "all members retained");
                Check.Equal(faction.PowerRatio, request.PowerRatio, "power ratio culture independent");
                Check.Equal(save, CK3CourtDispatches.Write(request), "faction roundtrip");
            }
            finally { CultureInfo.CurrentCulture = original; }
            foreach (var row in new[] { null, "", "1|2|0|1|1|0", "1|2|0|1|NaN|0|2", "1|2|0|1|-0.1|0|2",
                "1|2|0|1|1|0|3", "1|2|0|1|1|0|2|2", "1|2|0|1|1|0|2|1", "1|2|4|1|1|1|2",
                "1|2|2|1043|1|0|2", "1|2|2|1042|1|4|2", "1|2|2|1042|1|0|0" })
                Check.True(CK3CourtDispatches.Faction(row, now) == null, "invalid faction cannot resume: " + row);
            foreach (var row in new[] { "3|4|1|1042|99|0", "3|4|0|1041|-1|40", "3|4|2|1040|-1|0" })
            {
                var order = CK3CourtDispatches.Ultimatum(row, now);
                Check.True(order != null, "valid ultimatum");
                Check.Equal(row, CK3CourtDispatches.Write(order), "exact demand survives");
            }
            foreach (var row in new[] { null, "", "3|3|0|1|5|0", "3|4|1|1043|-1|40", "3|4|1|1042|5|40",
                "3|4|2|1042|5|0", "3|4|2|1042|-1|40", "3|4|0|1042|-1|41", "3|4|1|1042|-1|39",
                "3|4|1|1042|0|0", "3|4|0|1042|-1|0", "3|4|0|1042|-2|40", "3|4|3|1042|-1|0" })
                Check.True(CK3CourtDispatches.Ultimatum(row, now) == null, "bad ultimatum: " + row);
            var delays = new Dictionary<string, int> { ["42:2"] = 1047, ["9:1"] = 1041 };
            var calm = new Dictionary<long, int> { [7] = 1046, [3] = now };
            string dates = CK3CourtDispatches.WriteDelays(delays, calm, now);
            CK3CourtDispatches.ReadDelays(dates + "4:99:1046\n5:14\n5:1050\n5:2:9999\n", now, delays, calm);
            Check.Equal(1, delays.Count, "bad rows isolated, expired dates pruned");
            Check.Equal(1, calm.Count, "out-of-range subsidies ignored");
            Check.Equal(1047, delays["42:2"], "faction cooldown never renewed on load");
            Check.Equal(1046, calm[7], "subsidy duration exact");
            CK3CourtDispatches.ReadDelays(dates, 1046, delays, calm);
            Check.True(delays.Count == 1 && calm.Count == 0, "expire independently");
            CK3CourtDispatches.ReadDelays(null, now, delays, calm);
            Check.True(delays.Count == 0 && calm.Count == 0, "missing keys reset old state");
        }
    }
}
#endif
