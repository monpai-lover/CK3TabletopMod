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
        internal const int ProofPoints = 25;
        internal const int PatronPoints = 30;
        internal const int LiteracyPerBook = 3;

        internal readonly long LanguageId;
        internal int Active { get; private set; } = -1;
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
            if (year < 0 || topic < 0 || topic >= Count || topic == Active || progress[topic] == 100)
                return false;
            // No banking time while idle or applying the previous title's work twice.
            lastYear = Math.Max(year, lastYear);
            Active = topic;
            return true;
        }

        internal bool Advance(int year, int points)
        {
            if (Active < 0 || year <= lastYear || points <= 0) return false;
            long elapsed = (long)year - lastYear;
            lastYear = year;
            AddPoints(elapsed * points);
            return true;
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

        internal bool CanSponsor(int year)
        {
            return year >= 0 && year > patronYear && PublishedMask != (1 << Count) - 1;
        }

        internal bool Sponsor(int year, out int topic)
        {
            topic = -1;
            if (!CanSponsor(year)) return false;
            if (Active == -1)
            {
                for (int i = 0; i < Count; i++)
                    if (Begin(i, year)) break;
            }
            topic = Active;
            patronYear = year;
            AddPoints(PatronPoints);
            return true;
        }

        private void AddPoints(long amount)
        {
            progress[Active] = (int)Math.Min(100L, progress[Active] + amount);
            if (progress[Active] == 100) Active = -1;
        }

        internal string Save()
        {
            return string.Format(CultureInfo.InvariantCulture, "{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}",
                LanguageId, Active, progress[0], progress[1], progress[2], proofs, lastYear, patronYear);
        }

        internal static ScriptEdition Read(string row, int year)
        {
            if (string.IsNullOrEmpty(row) || row.Length > 96) return null;
            string[] fields = row.Split('|');
            long id;
            if (fields.Length != 8 || !long.TryParse(fields[0], NumberStyles.None,
                CultureInfo.InvariantCulture, out id) || id <= 0) return null;

            int[] n = new int[8];
            for (int i = 1; i < n.Length; i++)
                if (!int.TryParse(fields[i], NumberStyles.AllowLeadingSign,
                    CultureInfo.InvariantCulture, out n[i])) return null;
            if (n[1] < -1 || n[1] >= Count || n[5] < 0 || n[5] >= (1 << Count) ||
                n[6] < 0 || n[6] > year || n[7] < -1 || n[7] > year) return null;

            ScriptEdition result = new ScriptEdition(id)
            {
                Active = n[1], proofs = n[5], lastYear = n[6], patronYear = n[7]
            };
            for (int i = 0; i < Count; i++)
            {
                int value = n[2 + i];
                if (value < 0 || value > 100 || (i == result.Active && value == 100)) return null;
                result.progress[i] = value;
            }
            return result;
        }
    }
}
