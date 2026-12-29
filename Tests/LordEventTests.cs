#if CK3_RULE_TESTS
using Rules = CK3TabletopMod.CK3LordEventRules;

namespace CK3TabletopMod
{
    internal static class LordEventTests
    {
        internal static void Run()
        {
            Check.Equal(16, Rules.Count, "all existing narrative IDs remain available");
            Check.True(Rules.Offer(0, -1) == null && Rules.Offer(1, 2) == null, "dismissal and bad indices are not paid choices");
            Check.True(Rules.Offer(-1, 0) == null && Rules.Offer(Rules.Count, 1) == null, "no fallback maritime story for a corrupt ID");
            for (int id = 0; id < Rules.Count; id++)
            {
                Check.Equal(0, Rules.Weight(id, id, true, true, true, true, 80, 15), "context cannot immediately redraw " + id);
                Check.True(Rules.Weight(id, -1, true, true, true, true, 80, 15) > 0, "eligible story " + id);
                for (int choice = 0; choice < 2; choice++)
                {
                    LordEventEffect offer = Rules.Offer(id, choice);
                    Check.True(offer != null && offer.Cost >= 0, "choice terms exist " + id + "/" + choice);
                    LordEventDelta normal = offer.Project(500, 500, 40, 40, 60, 100);
                    Check.True(normal.BenefitsRuler || offer.Recruits > 0, "choice has a benefit " + id + "/" + choice);
                    Check.True(normal.Gold >= 0 ? offer.Cost == 0 : offer.Cost == -normal.Gold, "one quoted price " + id + "/" + choice);
                    LordEventDelta full = offer.Project(99999, 99999, 100, 100, 100, 100);
                    Check.True(full.Gold <= 0 && full.Prestige <= 0 && full.Stress <= 0 && full.Mandate == 0 &&
                        full.Health == 0, "all ceilings respected " + id + "/" + choice);
                }
            }

            Check.Equal(0, Rules.Weight(0, -1, false, false, true, true, 30, 65), "no orders for a nonexistent front");
            Check.Equal(0, Rules.Weight(8, -1, true, false, true, true, 60, 30), "no blizzard during warm weather");
            Check.Equal(0, Rules.Weight(15, -1, true, true, false, true, 30, 65), "no fleet offer without boats");
            Check.Equal(0, Rules.Weight(9, -1, true, true, true, false, 30, 65), "no guard commission without a capital");
            Check.Equal(0, Rules.Weight(12, -1, true, true, true, false, 30, 65), "war weight cannot bypass absent capital");
            Check.Equal(6, Rules.Offer(9, 1).Recruits, "armory enlistment limit");
            Check.Equal(8, Rules.Offer(12, 0).Recruits, "captain enlistment limit");
            Check.Equal(45, Rules.Offer(12, 0).Cost, "captain contract fee");
            Check.Equal(5, Rules.Offer(2, 1).Mandate, "late decrees grant mandate");
            Check.Equal(-3, Rules.Offer(8, 1).Project(0, 3, 0, 50, 10, 10).Prestige, "winter loss cannot overdraw");
            Check.Equal(2, Rules.Offer(11, 1).Project(99997, 0, 0, 50, 10, 10).Gold, "gift fits the purse");
            Check.Equal(3, Rules.Offer(13, 0).Project(30, 0, 4, 50, 7, 10).Health, "restoration uses missing HP");
            Check.True(!Rules.Offer(13, 0).Project(30, 0, 0, 50, 10, 10).BenefitsRuler, "no fee for an ineffective tonic");
            Check.True(!Rules.Offer(10, 0).Project(30, 0, 0, 100, 10, 10).BenefitsRuler, "no fee at mandate ceiling");

            string draft = Rules.WriteEvent(2, long.MaxValue, 12, 0, 671);
            Check.True(Rules.ReadEvent(draft, 2, long.MaxValue, 12, 93, out int year, out long city), "year zero is valid");
            Check.Equal(0, year, "original year retained");
            Check.Equal(671L, city, "original target retained");
            Check.True(!Rules.ReadEvent(draft, 3, long.MaxValue, 12, 93, out _, out _), "foreign kingdom");
            Check.True(!Rules.ReadEvent(draft, 2, 8, 12, 93, out _, out _), "new ruler");
            Check.True(!Rules.ReadEvent(draft, 2, long.MaxValue, 9, 93, out _, out _), "different case");
            Check.True(!Rules.ReadEvent("2|3|0|4|20", 2, 3, 0, 5, out _, out _), "unrelated capital rejected");
            Check.True(!Rules.ReadEvent("2|3|9|6|22", 2, 3, 9, 5, out _, out _), "future case rejected");
            Check.True(!Rules.ReadEvent("2|3|9|2|-1", 2, 3, 9, 5, out _, out _), "negative city rejected");

            var original = new LordSuccessionCard
            {
                OldRulerName = "太|宗\n春", NewRulerName = "𠮷;月", ReignYears = 17, OldKills = 2,
                RealmTitle = "东海|王国", GovLabel = "共和;政体"
            };
            string data = Rules.WriteSuccession(long.MaxValue, 17, original);
            LordSuccessionCard saved = Rules.ReadSuccession(data, long.MaxValue, 17);
            Check.True(saved != null, "succession notice restored");
            Check.Equal(original.OldRulerName, saved.OldRulerName, "predecessor unicode and punctuation");
            Check.Equal(original.NewRulerName, saved.NewRulerName, "successor unicode and punctuation");
            Check.Equal(original.RealmTitle, saved.RealmTitle, "title");
            Check.Equal(original.GovLabel, saved.GovLabel, "government");
            Check.Equal(17, saved.ReignYears, "reign");
            Check.Equal(2, saved.OldKills, "kills");
            Check.True(Rules.ReadSuccession(data, 18, 17) == null && Rules.ReadSuccession(data, long.MaxValue, 18) == null,
                "notice is personal to a single ruler and realm");
            Check.True(Rules.ReadSuccession(Rules.WriteSuccession(1, 2, null), 1, 2) == null, "dismissed means dismissed");
            Check.True(Rules.ReadSuccession(null, 1, 2) == null && Rules.ReadSuccession("1|2|1|0|!|!|!|!", 1, 2) == null,
                "legacy and damaged notices are isolated");
            Check.True(!Rules.ReadEvent("2|3|9|+2|1", 2, 3, 9, 5, out _, out _), "signed date rejected");
            Check.True(!Rules.ReadEvent(new string('|', 2048), 2, 3, 9, 5, out _, out _), "oversized event rejected");
            Check.True(Rules.ReadSuccession("1|2|1|0|/w==|YQ==|YQ==|", 1, 2) == null, "invalid UTF-8 rejected");
            Check.True(Rules.ReadSuccession("1|2|0|0||||", 1, 2) == null, "zero reign rejected");
            Check.True(Rules.ReadSuccession("1|2|1|-1||||", 1, 2) == null, "negative kills rejected");
            Check.True(Rules.ReadSuccession(new string('|', 70000), 1, 2) == null, "oversized card rejected");
        }
    }
}
#endif
