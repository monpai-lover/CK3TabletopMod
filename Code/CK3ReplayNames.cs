using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CK3TabletopMod
{
    // Palette indices represent identities. Changing a display name must not
    // recolour a border or change what an earlier map calls its holder.
    internal sealed class CK3ReplayNames
    {
        private struct Change
        {
            internal int Year;
            internal string Before;
        }

        // Only allocate a timeline for a realm or culture which actually changed.
        private readonly List<Change> changes = new List<Change>(2);
        private int cachedYear;
        private string cachedLabel;
        internal int Count => changes.Count;

        internal void Rename(int year, string before, string after)
        {
            if (string.IsNullOrEmpty(after) || before == after) return;
            cachedLabel = null;
            int last = changes.Count - 1;
            // Forced captures can replace a snapshot several times in one year.
            if (last >= 0 && changes[last].Year == year)
            {
                if (changes[last].Before == after) changes.RemoveAt(last);
                return;
            }
            changes.Add(new Change { Year = year, Before = before });
        }

        internal string At(int year, string current)
        {
            if (cachedLabel != null && year == cachedYear) return cachedLabel;
            cachedYear = year;
            int i = FirstAfter(year);
            cachedLabel = i < changes.Count ? changes[i].Before : current;
            return cachedLabel;
        }

        private int FirstAfter(int year)
        {
            int lo = 0, hi = changes.Count;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (changes[mid].Year <= year) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }

        // Thinning the replay removes an interior sample. If this sample
        // introduced a name, either carry the change forward or drop the
        // intermediate spelling that no surviving sample can display.
        internal void Forget(int year, int nextYear)
        {
            int i = FirstAfter(year) - 1;
            if (i < 0 || changes[i].Year != year) return;
            cachedLabel = null;
            if (i + 1 < changes.Count && changes[i + 1].Year == nextYear)
                changes.RemoveAt(i + 1);
            changes[i] = new Change { Year = nextYear, Before = changes[i].Before };
        }

        // Optional fourth palette column. Older builds can still read the
        // first three fields. Names may contain all the replay separators.
        internal static void Append(StringBuilder output, string name, CK3ReplayNames history)
        {
            output.Append("|N1:").Append(Encode(name));
            if (history == null) return;
            foreach (Change change in history.changes)
                output.Append(',').Append(change.Year.ToString(CultureInfo.InvariantCulture))
                    .Append(':').Append(Encode(change.Before));
        }

        private static string Encode(string value)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(value ?? string.Empty));
        }

        internal static CK3ReplayNames Read(string raw, int capacity, ref string current)
        {
            if (string.IsNullOrEmpty(raw) || !raw.StartsWith("N1:", StringComparison.Ordinal)) return null;
            string[] fields = raw.Split(new[] { ',' }, capacity + 1);
            if (fields.Length > capacity) return null;
            try
            {
                string name = Decode(fields[0], 3);
                var result = fields.Length > 1 ? new CK3ReplayNames() : null;
                int last = -1;
                for (int i = 1; i < fields.Length; ++i)
                {
                    int sep = fields[i].IndexOf(':');
                    if (sep < 1 || !int.TryParse(fields[i].Substring(0, sep), NumberStyles.None,
                        CultureInfo.InvariantCulture, out int year) || year <= last) return null;
                    result.changes.Add(new Change { Year = year, Before = Decode(fields[i], sep + 1) });
                    last = year;
                }
                current = name;
                return result;
            }
            catch (FormatException) { return null; }
        }

        private static string Decode(string field, int start)
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(field.Substring(start)));
        }
    }
}
