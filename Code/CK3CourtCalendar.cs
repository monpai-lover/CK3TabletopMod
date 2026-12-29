using System;
using System.Collections.Generic;
using System.Text;

namespace CK3TabletopMod
{
    public sealed class EmperorHostageChoice
    {
        public long HolderKingdomId;
        public string HolderKingdomName;
        public long PuppetKingdomId;
        public string PuppetKingdomName;
        public string PuppetEmperorName;
        public long WarId;
        public long EmperorId;
        public long CityId;
        public int Year;
        public string SummaryZh;
    }

    public sealed class ExamScholar
    {
        public string Name;
        public string RankTitle;
        public string Specialty;
        public int Year;
    }

    // A school official serves alongside the native city leader. The year
    // stamp keeps an appointment from paying twice on the same annual tick.
    internal sealed class CourtPosting
    {
        internal long KingdomId;
        internal ExamScholar Scholar;
        internal int Start;
        internal int LastYear;
        internal int ThroughYear { get { return Start + 3; } }

        internal bool Advance(int year)
        {
            if (year <= Start || year <= LastYear || year > ThroughYear) return false;
            LastYear = year;
            return true;
        }
    }

    /// <summary>Separate from the scholar pool. Appointing every scholar must
    /// not erase the last examination date when the player saves and reloads.</summary>
    internal static class CK3CourtCalendar
    {
        internal const int PoolLimit = 6;

        internal static int ExamSeats(int current)
        {
            return current < 0 || current >= PoolLimit ? 0 : Math.Min(3, PoolLimit - current);
        }

        internal static int Ransom(int demand, int treasury, int received)
        {
            return Math.Min(Math.Max(0, demand), Math.Min(Math.Max(0, treasury), 99999 - Math.Min(99999, Math.Max(0, received))));
        }

        private static string Encode(string value)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(value ?? string.Empty));
        }

        private static string Decode(string value)
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(value));
        }

        internal static string WritePostings(Dictionary<long, CourtPosting> posts)
        {
            var result = new StringBuilder();
            foreach (var pair in posts)
            {
                CourtPosting post = pair.Value;
                ExamScholar scholar = post.Scholar;
                result.Append(pair.Key).Append('|').Append(post.KingdomId).Append('|')
                    .Append(post.Start).Append('|').Append(post.LastYear).Append('|').Append(scholar.Year).Append('|')
                    .Append(Encode(scholar.Name)).Append('|').Append(Encode(scholar.RankTitle)).Append('|')
                    .Append(Encode(scholar.Specialty)).Append('\n');
            }
            return result.ToString();
        }

        internal static void ReadPostings(string value, Dictionary<long, CourtPosting> posts)
        {
            posts.Clear();
            if (string.IsNullOrEmpty(value)) return;
            foreach (string line in value.Split('\n'))
            {
                string[] f = line.Split('|');
                if (f.Length != 8 || !long.TryParse(f[0], out long city) || city <= 0 ||
                    !long.TryParse(f[1], out long realm) || realm <= 0 || !int.TryParse(f[2], out int start) ||
                    start < 0 || start > int.MaxValue - 3 || !int.TryParse(f[3], out int last) ||
                    last < start || last > start + 3 || !int.TryParse(f[4], out int exam) || exam < 0 || exam > start) continue;
                try
                {
                    var scholar = new ExamScholar { Name = Decode(f[5]), RankTitle = Decode(f[6]), Specialty = Decode(f[7]), Year = exam };
                    if (string.IsNullOrEmpty(scholar.Name) || string.IsNullOrEmpty(scholar.RankTitle) ||
                        (scholar.Specialty != "治世" && scholar.Specialty != "理政" && scholar.Specialty != "统兵")) continue;
                    posts[city] = new CourtPosting { KingdomId = realm, Start = start, LastYear = last, Scholar = scholar };
                }
                catch (FormatException) { /* Isolate damaged entries from the rest of the register. */ }
            }
        }

        private static void Dates(StringBuilder output, char mark, Dictionary<long, int> dates)
        {
            foreach (var pair in dates)
                if (pair.Key > 0 && pair.Value >= 0)
                    output.Append(mark).Append('|').Append(pair.Key).Append('|').Append(pair.Value).Append('\n');
        }

        internal static string Write(EmperorHostageChoice ch, Dictionary<long, int> exams,
            Dictionary<long, int> spring, Dictionary<long, int> crises)
        {
            var output = new StringBuilder();
            Dates(output, 'E', exams);
            Dates(output, 'S', spring);
            Dates(output, 'C', crises);
            if (ch != null)
                output.Append("H|").Append(ch.HolderKingdomId).Append('|').Append(ch.PuppetKingdomId).Append('|')
                    .Append(ch.EmperorId).Append('|').Append(ch.WarId).Append('|').Append(ch.Year).Append('|')
                    .Append(Encode(ch.HolderKingdomName)).Append('|').Append(Encode(ch.PuppetKingdomName)).Append('|')
                    .Append(Encode(ch.PuppetEmperorName)).Append('|').Append(Encode(ch.SummaryZh)).Append('|').Append(ch.CityId);
            return output.ToString();
        }

        internal static EmperorHostageChoice Read(string input, Dictionary<long, int> exams,
            Dictionary<long, int> spring, Dictionary<long, int> crises)
        {
            exams.Clear();
            spring.Clear();
            crises.Clear();
            if (string.IsNullOrEmpty(input)) return null;
            EmperorHostageChoice ch = null;
            foreach (string line in input.Split('\n'))
            {
                string[] f = line.Split('|');
                long kingdom;
                if (f.Length < 3 || !long.TryParse(f[1], out kingdom) || kingdom <= 0) continue;
                int year;
                if (f.Length == 3 && int.TryParse(f[2], out year) && year >= 0)
                {
                    if (f[0] == "E") exams[kingdom] = year;
                    if (f[0] == "S") spring[kingdom] = year;
                    if (f[0] == "C") crises[kingdom] = year;
                }
                long puppet, actor, war;
                long cityId = 0;
                if (f[0] != "H" || (f.Length != 10 && f.Length != 11) || !long.TryParse(f[2], out puppet) ||
                    puppet <= 0 || puppet == kingdom || !long.TryParse(f[3], out actor) || actor < 0 ||
                    !long.TryParse(f[4], out war) || !int.TryParse(f[5], out year) || year < 0 ||
                    (f.Length == 11 && (!long.TryParse(f[10], out cityId) || cityId < 0))) continue;
                try
                {
                    ch = new EmperorHostageChoice
                    {
                        HolderKingdomId = kingdom, PuppetKingdomId = puppet, EmperorId = actor,
                        WarId = war, CityId = cityId, Year = year, HolderKingdomName = Decode(f[6]), PuppetKingdomName = Decode(f[7]),
                        PuppetEmperorName = Decode(f[8]), SummaryZh = Decode(f[9])
                    };
                }
                catch (FormatException) { /* An unreadable choice must not reset valid dates. */ }
            }
            return ch;
        }
    }
}
