using System;
using System.Globalization;

namespace CK3TabletopMod
{
    /// <summary>
    /// One workshop per spoken language. Changing script preserves a community's
    /// editions, but a loan of printing blocks requires the *current* same script.
    /// </summary>
    internal sealed class ScriptEdition
    {
        internal const int Count = CK3LanguageExamples.TopicCount;
        private const int OriginalCount = 3;
        internal const int ProofPoints = 25;
        internal const int PatronPoints = 30;
        internal const int LiteracyPerBook = 3;

        internal readonly long LanguageId;
        internal int Active { get; private set; } = -1;
        // Session only. A paused title can be resumed with the same progress,
        // but a proof or a court quote from before the switch has expired.
        internal int Revision { get; private set; }
        private readonly int[] progress = new int[Count];
        private int proofs;
        private int lastYear = -1;
        private int patronYear = -1;

        internal ScriptEdition(long languageId)
        {
            LanguageId = languageId;
        }

        internal int Progress(int topic)
        {
            return topic >= 0 && topic < Count ? progress[topic] : 0;
        }

        internal int PublishedMask
        {
            get
            {
                int mask = 0;
                for (int i = 0; i < Count; i++)
                    if (progress[i] == 100) mask |= 1 << i;
                return mask;
            }
        }

        internal int PublishedCount
        {
            get
            {
                int result = 0;
                for (int i = 0; i < Count; i++)
                    if (progress[i] == 100) result++;
                return result;
            }
        }

        internal static int AnnualPoints(int cities, int books, bool borrowed)
        {
            return 10 + 2 * Math.Min(5, Math.Max(0, cities)) +
                Math.Min(8, Math.Max(0, books)) + (borrowed ? 6 : 0);
        }

        internal bool Begin(int topic, int year)
        {
            if (year < 0 || year < lastYear || year < patronYear ||
                topic < 0 || topic >= Count || topic == Active || progress[topic] == 100)
                return false;
            // No banking time while idle or applying the previous title's work twice.
            lastYear = year;
            Active = topic;
            Revision++;
            return true;
        }

        internal bool Advance(int year, int points)
        {
            if (Active < 0 || year <= lastYear || year < patronYear || points <= 0) return false;
            long elapsed = (long)year - lastYear;
            lastYear = year;
            AddPoints(elapsed * points);
            return true;
        }

        // The illustration is already shaped in writing order. The selectable
        // blocks occupy screen columns, so reverse Arabic only at this boundary.
        internal static int WordAt(int style, int topic, int column, bool shuffled)
        {
            int position = style == 3 ? 2 - column : column;
            return shuffled ? (position + 1 + topic % 2) % 3 : position;
        }

        // Borrowing a script never changes the local language's grammar.
        // Compare words by grammatical role, not by slot, across model texts.
        internal static int ParallelWord(int scriptStyle, int localStyle, int topic, int word)
        {
            char role = CK3LanguageExamples.Get(scriptStyle, topic).Order[word];
            return CK3LanguageExamples.Get(localStyle, topic).Order.IndexOf(role);
        }

        // Rotate the missing word across all three parts, stable across reloads.
        internal int MissingWord(int topic)
        {
            return (int)((LanguageId % 3 + topic) % 3);
        }

        internal bool CanProof(int topic)
        {
            return topic >= 0 && topic == Active && (proofs & (1 << topic)) == 0;
        }

        internal bool Proof(int topic, int word)
        {
            if (!CanProof(topic) || word != MissingWord(topic)) return false;
            proofs |= 1 << topic;
            AddPoints(ProofPoints);
            return true;
        }

        // The quote and the eventual order must choose the same title. In
        // particular an idle workshop may have older, partly completed work.
        internal int SponsorTopic
        {
            get
            {
                if (Active >= 0) return Active;
                for (int i = 0; i < Count; i++)
                    if (progress[i] < 100) return i;
                return -1;
            }
        }

        internal bool CanSponsor(int year)
        {
            return year >= 0 && year >= lastYear && year > patronYear && SponsorTopic >= 0;
        }

        internal bool Sponsor(int year, out int topic)
        {
            topic = -1;
            if (!CanSponsor(year)) return false;
            if (Active == -1 && !Begin(SponsorTopic, year)) return false;
            topic = Active;
            patronYear = year;
            AddPoints(PatronPoints);
            return true;
        }

        private void AddPoints(long amount)
        {
            progress[Active] = (int)Math.Min(100L, progress[Active] + amount);
            if (progress[Active] == 100) Active = -1;
            Revision++;
        }

        internal string Save()
        {
            // Keep the original row until an additional title has been started.
            // Its work can still be zero on opening day, so check Active too.
            int count = Active >= OriginalCount ? Count : OriginalCount;
            for (int i = OriginalCount; i < Count; ++i)
                if (progress[i] != 0) count = Count;

            var format = CultureInfo.InvariantCulture;
            var fields = new string[count + 5];
            fields[0] = LanguageId.ToString(format);
            fields[1] = Active.ToString(format);
            for (int i = 0; i < count; ++i) fields[2 + i] = progress[i].ToString(format);
            fields[count + 2] = proofs.ToString(format);
            fields[count + 3] = lastYear.ToString(format);
            fields[count + 4] = patronYear.ToString(format);
            return string.Join("|", fields);
        }

        internal static ScriptEdition Read(string row, int year)
        {
            if (string.IsNullOrEmpty(row) || row.Length > 96) return null;
            string[] fields = row.Split('|');
            // Both formats end in proof mask, last production year and grant year.
            int count = fields.Length - 5;
            long id;
            if ((count != OriginalCount && count != Count) || !long.TryParse(fields[0], NumberStyles.None,
                CultureInfo.InvariantCulture, out id) || id <= 0) return null;

            int[] n = new int[fields.Length];
            for (int i = 1; i < n.Length; i++)
                if (!int.TryParse(fields[i], NumberStyles.AllowLeadingSign,
                    CultureInfo.InvariantCulture, out n[i])) return null;
            int mask = n[count + 2], production = n[count + 3], grant = n[count + 4];
            if (n[1] < -1 || n[1] >= count || mask < 0 || mask >= (1 << count) ||
                production < 0 || production > year || grant < -1 || grant > year) return null;

            ScriptEdition result = new ScriptEdition(id)
            {
                Active = n[1], proofs = mask, lastYear = production, patronYear = grant
            };
            for (int i = 0; i < count; i++)
            {
                int value = n[2 + i];
                if (value < 0 || value > 100 || (i == result.Active && value == 100) ||
                    ((result.proofs & (1 << i)) != 0 && value < ProofPoints)) return null;
                result.progress[i] = value;
            }
            return result;
        }
    }
}
