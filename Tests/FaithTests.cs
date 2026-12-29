#if CK3_RULE_TESTS
using static CK3TabletopMod.CK3FaithSystem;

namespace CK3TabletopMod
{
    internal static class FaithTests
    {
        internal static void Run()
        {
            Check.Equal(Shrine.Missing, ShrineState(false, true, true, true), "A ruined seat cannot collect offerings");
            Check.Equal(Shrine.Occupied, ShrineState(true, true, true, true), "Occupation suspends pilgrimage");
            Check.Equal(Shrine.Empty, ShrineState(true, false, false, true), "A nominal state faith needs worshippers");
            Check.Equal(Shrine.Shared, ShrineState(true, false, true, false), "Minority congregations preserve the seat");
            Check.Equal(Shrine.Home, ShrineState(true, false, true, true), "The state faith supports a holy city");

            var doctrine = new[] { "天命", "祖灵", "译经", "行善济世", "宽容共存", "政教分离", "什一税" };
            var rules = new[] { "", "", "", "", "", "", "唯限本族" };
            var empty = new Customs(doctrine, rules, 70, 20, 0, true, Shrine.Empty);
            Check.Equal(0, empty.Income, "No adult congregation, no income from the head or tithe");
            var small = new Customs(null, null, 50, 50, 1, false, Shrine.Missing);
            Check.Equal(1, small.Income, "A surviving household can rebuild without a seat");
            Check.Equal(1, new Customs(null, null, 50, 50, 19, false, Shrine.Occupied).Income, "Closed seat gives nothing");
            Check.Equal(3, new Customs(null, null, 50, 50, 20, false, Shrine.Shared).Income, "A shared seat adds one");
            var charity = new Customs(doctrine, rules, 70, 20, 100, true, Shrine.Home);
            Check.Equal(7, charity.Income, "Bound the annual tithe even for a large community");
            Check.Equal(7, new Customs(doctrine, rules, 70, 20, int.MaxValue, true, Shrine.Home).Income, "Income cap");
            Check.Equal(4, charity.AnnualXp, "Translation improves annual teaching");
            Check.Equal("译经", charity.Teaching, "The preview names the actual doctrine");
            Check.Equal(9, charity.PilgrimXp, "A scholarly creed also improves pilgrimage");
            Check.Equal(2, charity.AnnualPeace, "Charity improves yearly relief");
            Check.Equal(9, charity.Cost(Rite.Alms), "Charity discounts alms");
            Check.Equal(9, charity.Relief, "Charity calms unrest");
            Check.True(charity.Inclusive && !small.Inclusive, "Tolerance extends aid to other residents");
            Check.True(!charity.AcceptListener(true, true, false, false, false), "Kin-only preaching rejects non-kin");
            Check.True(charity.AcceptListener(true, true, true, false, false), "Kin-only preaching allows kin");

            doctrine[2] = "封经";
            doctrine[3] = "朝圣";
            doctrine[4] = "传教热忱";
            rules[6] = "积极宣教";
            var mission = new Customs(doctrine, rules, 30, 70, 99, false, Shrine.Home);
            Check.Equal(12, mission.Cost(Rite.Pilgrimage), "Pilgrim creed makes a journey cheaper");
            Check.Equal(6, mission.PilgrimXp, "Ordinary pilgrim lessons");
            Check.True(mission.Teaching == null, "Changing doctrine also removes the obsolete bonus text");
            Check.Equal(4, mission.Listeners, "Zeal, doctrine, and preaching rule combine");
            Check.Equal(2, mission.Friction, "Intolerant conversions have a cost");
            Check.Equal(0, charity.Friction, "Tolerance prevents unrest");
            Check.True(mission.AcceptListener(true, true, false, false, false), "Open preaching reaches other cultures");
            Check.True(!mission.AcceptListener(false, true, true, false, false), "No children");
            Check.True(!mission.AcceptListener(true, false, true, false, false), "No cross-species conversion");
            Check.True(!mission.AcceptListener(true, true, true, true, false), "No forced change of faith");
            Check.True(!mission.AcceptListener(true, true, true, false, true), "No rulers or favorite actors");
            Check.Equal(0, Treatment(0, 100), "Alms never revive the dead");
            Check.Equal(0, Treatment(110, 100), "Alms never damage someone beyond their health cap");
            Check.Equal(3, Treatment(97, 100), "A minor wound is healed exactly");
            Check.Equal(15, Treatment(1, int.MaxValue), "A patient never receives more than the advertised dose");
            Check.Equal(0, charity.UnrestAfter(Rite.Alms, 6, 0), "The alms preview respects the unrest floor");
            Check.Equal(11, charity.UnrestAfter(Rite.Alms, 20, 0), "Charity can relieve unrest without a patient");
            Check.Equal(99, mission.UnrestAfter(Rite.Sermon, 99, 0), "No unrest from a failed sermon");
            Check.Equal(100, mission.UnrestAfter(Rite.Sermon, 99, 3), "Sermon preview respects the unrest cap");
            Check.Equal(42, mission.UnrestAfter(Rite.Sermon, 40, 4), "Friction applies once per sermon");
            Check.Equal(40, mission.UnrestAfter(Rite.Pilgrimage, 40, 3), "Pilgrimage leaves unrest unchanged");

            var ledger = new Ledger();
            var fund = ledger.Get(long.MaxValue);
            Check.True(fund.Spend(0, small.Cost(Rite.Pilgrimage)), "A newly founded faith can immediately act");
            Check.Equal(0, fund.Incense, "Debit the actual price");
            Check.True(!fund.Spend(1, 1), "No debt");
            Check.True(fund.Advance(1, charity, long.MaxValue, Shrine.Home, long.MaxValue), "First census");
            Check.True(!fund.Advance(1, mission, 22, Shrine.Shared, 4), "Do not repeat this year's reward");
            Check.Equal(long.MaxValue, fund.Celebrant, "Ignore duplicate changes of officiant");
            Check.Equal(7, fund.Incense, "Only one year's donations");
            Check.True(!ledger.CanGive(88, 0, fund, 1), "A stale court quote cannot predate the last census");
            Check.True(!ledger.CanDonateThisYear(0, 1) && !ledger.CanDonateThisYear(88, -1),
                "Invalid realms and years cannot contribute");
            Check.True(ledger.Give(88, 1, fund, 0), "A court may donate to a peaceful city");
            Check.Equal(19, fund.Incense, "Gift adds twelve offerings");
            Check.True(!ledger.Give(88, 1, ledger.Get(7), 8), "Switching state faith does not refresh a court grant");
            Check.True(fund.Spend(1, charity.Cost(Rite.Alms)), "Sponsor enables a rite");
            Check.True(!fund.Spend(1, mission.Cost(Rite.Sermon)), "Shared annual limit across rites");
            Check.Equal(10, fund.Incense, "Failed action leaves funds intact");
            Check.True(!fund.Spend(2, -1), "Invalid prices never credit the account");

            string saved = ledger.Save();
            var restored = Ledger.Read(saved, 1);
            Check.Equal(saved, restored.Save(), "Save preserves ritual, yearly and patron state, including 64-bit IDs");
            fund = restored.Get(long.MaxValue);
            Check.True(!restored.CanGive(88, 1, fund, 9) && !fund.CanSpend(1, 1), "Reload never grants another turn");
            Check.True(!fund.Advance(1, empty, 0, Shrine.Missing, 0), "Reload never repeats the annual benefit");
            Check.True(fund.Advance(100, small, 0, Shrine.Missing, 0), "A later year can settle once");
            Check.Equal(11, fund.Incense, "No retroactive credit to a new congregation");
            Check.Equal(0L, fund.HolyCity, "Ruined seat recorded");
            for (long realm = 1; realm < 7; realm++) restored.Give(realm, 100, fund, 0);
            Check.Equal(Capacity, fund.Incense, "Court grants cannot overfill a treasury");
            Check.True(!restored.Give(88, 100, fund, 0), "No payment if neither benefit applies");
            Check.True(restored.Give(88, 100, fund, 1), "A failed grant leaves the year's relief available");
            Check.True(fund.Advance(101, charity, 22, Shrine.Home, 11), "Rebuilt shrine can be recognized");
            Check.Equal(Capacity, fund.Incense, "Yearly income cannot overfill a treasury");
            var damaged = Ledger.Read(restored.Save() + "F|0|8|0|-1|0|0|0\nF|44|61|1|-1|0|0|0\n" +
                "F|31|8|102|-1|0|0|0\nF|30|8|0|-1|3|0|0\nG|9|102\nF|broken", 101);
            Check.Equal(2, damaged.Accounts.Count, "Invalid rows do not discard valid faiths");
            Check.Equal(0, damaged.Patrons.Count, "Retire expired grants and reject future grants");
            Check.Equal(0, Ledger.Read(null, 0).Accounts.Count, "Legacy worlds start with an empty ledger");
        }
    }
}
#endif
