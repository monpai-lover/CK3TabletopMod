#if CK3_RULE_TESTS
using static CK3TabletopMod.CK3FaithSystem;

namespace CK3TabletopMod
{
    internal static class FaithTests
    {
        private static void Hearings()
        {
            string[][] codes =
            {
                new[] { "一夫一妻", "纳妾制", "一夫多妻", "贵族联姻优先" },
                new[] { "严禁离婚", "教廷准许", "七出休妻", "合意和离" },
                new[] { "神职独身", "允许娶妻", "世袭祭司", "科举任官" },
                new[] { "男主外女主内", "男女平等", "女祭司尊崇", "严格闺训" },
                new[] { "禁绝近亲", "表亲可婚", "宗室通婚", "同姓不婚" },
                new[] { "无特别戒律", "严禁酒肉", "素食净口", "斋月禁食" }
            };
            var names = new System.Collections.Generic.HashSet<string>();
            for (int slot = 0; slot < codes.Length; slot++)
            {
                foreach (string code in codes[slot])
                {
                    var rules = new string[7];
                    rules[slot] = code;
                    Hearing issue = Hearing.For(6, slot, rules);
                    Check.True(issue != null && issue.Rule == code && names.Add(issue.Title), "Distinct hearing for " + code);
                    Check.True(issue == Hearing.For(6, slot + 6, rules), "Repeat the subject after six years");
                    string caption = CouncilEffect(code);
                    Check.True(caption.Contains(issue.Title) && caption.Contains(issue.First.Label) &&
                        caption.Contains(issue.Second.Label) && caption.Length <= 30, "Short reform preview for " + code);
                    var a = new Verdict(issue, default(Precedent), false, 16, 50, true);
                    var b = new Verdict(issue, default(Precedent), true, 16, 50, true);
                    Check.True(a.Available && b.Available && a.Label != b.Label, "Two useful resolutions for " + code);
                    Check.True(a.Balance < b.Balance && a.After < b.After, "Spend for peace or preserve offerings");
                    Check.True(b.Balance <= 18 && a.Balance >= 12 && a.After >= 44 && b.After <= 53,
                        "Moderate annual changes for " + code);
                }
            }

            string[] precedents = { "天命", "预定", "宇宙循环", "神谕", "自然之道", "末日审判", "轮回", "祖灵",
                "冥界", "寂灭", "口传", "唯读圣语", "封经", "祈祷", "斋戒", "圣像艺术", "神授君权",
                "教阶制", "会众自治", "神职世袭", "萨满" };
            var first = Hearing.For(6, 0, new[] { "一夫一妻" });
            var none = default(Precedent);
            var baseA = new Verdict(first, none, false, 16, 50, true);
            var baseB = new Verdict(first, none, true, 16, 50, true);
            foreach (string doctrine in precedents)
            {
                Precedent p = Precedent.For(long.MaxValue, int.MaxValue, new[] { doctrine });
                Check.True(p.Doctrine == doctrine && p.Effect != Counsel.None && p.Maxim.Length > 0,
                    "An actual teaching can be invoked for " + doctrine);
                var a = new Verdict(first, p, false, 16, 50, true);
                var b = new Verdict(first, p, true, 16, 50, true);
                Check.True(CouncilEffect(doctrine).Contains(p.EffectText) && CouncilEffect(doctrine).Length <= 30,
                    "Short reform preview for " + doctrine);
                Check.True(a.Balance - baseA.Balance == (p.Effect == Counsel.Thrift ? 1 : 0) &&
                    baseA.After - a.After == (p.Effect == Counsel.Peace ? 1 : 0) &&
                    baseB.After - b.After == (p.Effect == Counsel.Restraint ? 1 : 0) &&
                    b.Experience - baseB.Experience == (p.Effect == Counsel.Practice ? 1 : 0),
                    "Exactly the advertised adjustment for " + doctrine);
            }
            var doctrineSet = new[] { "天命", "祖灵", "译经", "行善济世", "宽容共存", "神授君权", "什一税" };
            Check.Equal("天命", Precedent.For(7, 0, doctrineSet).Doctrine, "Opening reading");
            Check.Equal("祖灵", Precedent.For(7, 1, doctrineSet).Doctrine, "Rotate the reading");
            Check.Equal("神授君权", Precedent.For(7, 2, doctrineSet).Doctrine, "Pass over passive bonuses");
            Check.True(Hearing.For(6, 0, new[] { "严禁离婚" }) == null && Hearing.For(1, 2, null) == null &&
                Hearing.For(0, 2, new string[7]) == null, "Do not invent a damaged or missing law");
            Check.True(Hearing.For(long.MaxValue, int.MaxValue,
                new[] { "一夫一妻", "严禁离婚", "神职独身", "男女平等", "同姓不婚", "素食净口" }) != null,
                "Valid topic even with large native identifiers");
            Check.True(CouncilEffect(null) == "" && CouncilEffect("传教热忱") == "" && CouncilEffect("缺失") == "",
                "Do not attribute case effects to an unknown or unrelated reform");
            var insufficient = new Verdict(first, none, false, 1, 1, true);
            Check.True(!insufficient.Available && insufficient.Shortfall == 2, "No partial charge");
            var waste = new Verdict(first, none, true, Capacity, 10, false);
            Check.True(!waste.Available, "A capped gift with no benefit cannot add unrest");
            var poor = new Verdict(first, none, false, 4, 0, false);
            Check.True(!poor.Available, "No useless payment from a peaceful congregation");
            var covered = new Verdict(first, none, false, 3, 1, false);
            Check.True(covered.Available && covered.Balance == 0 && covered.After == 0, "Bounded peace, exact price");
            var collection = new Verdict(first, none, true, 59, 99, true);
            Check.True(collection.Available && collection.Balance == Capacity && collection.After == 100,
                "Partial donation and bounded unrest");

            var book = Ledger.Read("F|7|16|8|-1|0|0|0\n", 8);
            var fund = book.Get(7);
            var aid = new Verdict(first, none, false, 16, 20, true);
            Check.True(fund.LastCouncil < 0 && !fund.Decide(7, aid), "Legacy records and old years");
            Check.True(!fund.Decide(8, collection) && !fund.Decide(8, default(Verdict)), "Reject stale or empty previews");
            Check.True(fund.Decide(8, aid) && fund.Incense == 13, "One hearing debits once");
            Check.True(!fund.Decide(8, new Verdict(first, none, true, 13, 20, true)), "No alternative after deciding");
            Check.True(fund.Spend(8, 12), "The rite has a separate annual limit");
            var restored = Ledger.Read(book.Save() + "J|7|9\nJ|7|x\nJ|7|2\nJ|55|8\n", 8);
            Check.Equal(1, restored.Accounts.Count, "Orphan or invalid hearings cannot create funds");
            fund = restored.Get(7);
            var ask = new Verdict(first, none, true, 1, 20, true);
            Check.True(!fund.Decide(8, ask) && fund.LastRite == 8, "Both limits persist across reloading");
            Check.True(fund.Decide(9, ask) && fund.Incense == 3, "A new year unlocks its own case");
        }

        internal static void Run()
        {
            Hearings();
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
