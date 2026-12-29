#if CK3_RULE_TESTS
using System.Collections.Generic;

namespace CK3TabletopMod
{
    internal static class CourtCalendarTests
    {
        internal static void Run()
        {
            var exams = new Dictionary<long, int> { { 2, 0 }, { long.MaxValue, 483 } };
            var spring = new Dictionary<long, int> { { 2, 483 } };
            var cooldown = new Dictionary<long, int> { { long.MaxValue, 490 } };
            var choice = new EmperorHostageChoice
            {
                HolderKingdomId = 2, PuppetKingdomId = long.MaxValue, EmperorId = 733, WarId = 1004, CityId = 9007, Year = 483,
                HolderKingdomName = "月|都\n春", PuppetKingdomName = "甲;乙", PuppetEmperorName = "春夏·𠮷",
                SummaryZh = "第一行\n第二行 | ; 《朝议》"
            };
            string text = CK3CourtCalendar.Write(choice, exams, spring, cooldown);
            var restored = CK3CourtCalendar.Read(text, exams, spring, cooldown);
            Check.Equal(choice.HolderKingdomId, restored.HolderKingdomId, "correct captor");
            Check.Equal(choice.PuppetKingdomId, restored.PuppetKingdomId, "correct subject");
            Check.Equal(choice.EmperorId, restored.EmperorId, "cannot abduct a successor");
            Check.Equal(choice.WarId, restored.WarId, "tie to original war");
            Check.Equal(choice.CityId, restored.CityId, "tie to original imperial capital");
            Check.Equal(choice.HolderKingdomName, restored.HolderKingdomName, "save delimiters");
            Check.Equal(choice.PuppetKingdomName, restored.PuppetKingdomName, "semicolon");
            Check.Equal(choice.PuppetEmperorName, restored.PuppetEmperorName, "unicode");
            Check.Equal(choice.SummaryZh, restored.SummaryZh, "full account");
            Check.Equal(483, restored.Year, "choice year");
            Check.Equal(0, exams[2], "a year-zero examination still counts");
            Check.Equal(483, exams[long.MaxValue], "examination eligibility saved");
            Check.Equal(483, spring[2], "spring court eligibility saved");
            Check.Equal(490, cooldown[long.MaxValue], "cooldown saved");
            string previous = text.Substring(0, text.LastIndexOf('|'));
            var legacy = CK3CourtCalendar.Read(previous, exams, spring, cooldown);
            Check.Equal(733L, legacy.EmperorId, "old choices retain personal identity");
            Check.Equal(0L, legacy.CityId, "old choices have no archived capital ID");
            Check.True(CK3CourtCalendar.Read(previous + "|-32", exams, spring, cooldown) == null, "reject corrupted capital ID");
            string noChoice = CK3CourtCalendar.Write(null, exams, spring, cooldown);
            Check.True(CK3CourtCalendar.Read(noChoice, exams, spring, cooldown) == null, "resolved choice not replayed");
            var bad = CK3CourtCalendar.Read("E|8|222\nE|9|-3\nH|1|2|123|123|123|!|!|!|!\nC|-4|1",
                exams, spring, cooldown);
            Check.True(bad == null, "bad text ignored");
            Check.Equal(222, exams[8], "retain valid dates");
            Check.Equal(1, exams.Count, "ignore invalid and old exams");
            Check.Equal(0, spring.Count + cooldown.Count, "old world not retained");
            Check.True(CK3CourtCalendar.Read(null, exams, spring, cooldown) == null, "v5 supported");
            Check.Equal(0, exams.Count, "blank save starts clean");
            Check.Equal(35, CK3CourtCalendar.Ransom(35, 42, 30), "full price");
            Check.Equal(3, CK3CourtCalendar.Ransom(35, 3, 30), "limited to available funds");
            Check.Equal(4, CK3CourtCalendar.Ransom(35, 42, 99995), "limited to treasury capacity");
            Check.Equal(0, CK3CourtCalendar.Ransom(35, 0, 0), "no money created out of nothing");
            Check.Equal(0, CK3CourtCalendar.Ransom(-22, 30, 3), "no negative payment");
            Check.Equal(0, CK3CourtCalendar.Ransom(100, 100, 99999), "full dungeon treasury");
            Check.Equal(3, CK3CourtCalendar.ExamSeats(0), "three honors per examination");
            Check.Equal(3, CK3CourtCalendar.ExamSeats(3), "room for all three");
            Check.Equal(2, CK3CourtCalendar.ExamSeats(4), "two remaining places");
            Check.Equal(1, CK3CourtCalendar.ExamSeats(5), "last remaining place");
            Check.Equal(0, CK3CourtCalendar.ExamSeats(6), "no admission at capacity");
            Check.Equal(0, CK3CourtCalendar.ExamSeats(int.MaxValue), "damaged pool count");
            var scholar = new ExamScholar { Name = "苏|𠮷\n修", RankTitle = "榜眼", Specialty = "统兵", Year = 480 };
            var post = new CourtPosting { KingdomId = 8, Start = 483, LastYear = 483, Scholar = scholar };
            var records = new Dictionary<long, CourtPosting> { { 74, post } };
            Check.True(!post.Advance(483), "no second benefit on appointment day");
            Check.True(post.Advance(484), "first annual benefit");
            string saved = CK3CourtCalendar.WritePostings(records);
            CK3CourtCalendar.ReadPostings("99|8|483|484|480|!|!|!\n" + saved, records);
            Check.Equal(1, records.Count, "bad record cannot erase a valid appointment");
            post = records[74];
            Check.Equal(8L, post.KingdomId, "original posting realm");
            Check.Equal(scholar.Name, post.Scholar.Name, "scholar name punctuation");
            Check.Equal("榜眼", post.Scholar.RankTitle, "rank title");
            Check.Equal("统兵", post.Scholar.Specialty, "specialty");
            Check.Equal(480, post.Scholar.Year, "original examination year");
            Check.Equal(486, post.ThroughYear, "three annual benefits after appointment");
            Check.True(!post.Advance(484), "no second benefit after loading");
            Check.True(post.Advance(485), "second year");
            Check.True(post.Advance(486), "last year inclusive");
            Check.True(!post.Advance(487), "expired posting does not pay");
            CK3CourtCalendar.ReadPostings(saved.Replace("|484|", "|490|"), records);
            Check.Equal(0, records.Count, "reject impossible payment date");
            CK3CourtCalendar.ReadPostings(saved.Replace("|480|", "|502|"), records);
            Check.Equal(0, records.Count, "exam cannot follow appointment");
            CK3CourtCalendar.ReadPostings(saved, records);
            CK3CourtCalendar.ReadPostings(null, records);
            Check.Equal(0, records.Count, "old saves contain no postings");
        }
    }
}
#endif
