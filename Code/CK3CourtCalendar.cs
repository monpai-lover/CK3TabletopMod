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
        public int Year;
        public string SummaryZh;
    }

    /// <summary>Separate from the scholar pool. Appointing every scholar must
    /// not erase the last examination date when the player saves and reloads.</summary>
    internal static class CK3CourtCalendar
    {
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
                    .Append(Encode(ch.PuppetEmperorName)).Append('|').Append(Encode(ch.SummaryZh));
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
                if (f[0] != "H" || f.Length != 10 || !long.TryParse(f[2], out puppet) ||
                    puppet <= 0 || puppet == kingdom || !long.TryParse(f[3], out actor) || actor < 0 ||
                    !long.TryParse(f[4], out war) || !int.TryParse(f[5], out year) || year < 0) continue;
                try
                {
                    ch = new EmperorHostageChoice
                    {
                        HolderKingdomId = kingdom, PuppetKingdomId = puppet, EmperorId = actor,
                        WarId = war, Year = year, HolderKingdomName = Decode(f[6]), PuppetKingdomName = Decode(f[7]),
                        PuppetEmperorName = Decode(f[8]), SummaryZh = Decode(f[9])
                    };
                }
                catch (FormatException) { /* An unreadable choice must not reset valid dates. */ }
            }
            return ch;
        }
    }
}
