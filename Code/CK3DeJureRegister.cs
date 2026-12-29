using System;
using System.Collections.Generic;
using System.Text;

namespace CK3TabletopMod
{
    /// <summary>
    /// One chronological record in a De Jure title's holder history (former & current holders).
    /// </summary>
    public sealed class TitleHistoryEntry
    {
        public int Year;
        public long RealmId;
        public string RealmName = string.Empty;
        public string RulerName = string.Empty;
        public string ReasonZh = string.Empty;
        public string ReasonEn = string.Empty;
    }

    /// <summary>
    /// One de jure title (county / duchy / kingdom / empire / hegemony) in the emergent CK3-style legal hierarchy.
    /// </summary>
    public sealed class DeJureTitle
    {
        public string Name = string.Empty;      // raw base name (never touches NanoObject.name!)
        public int ToponymStyle = -1;           // -1 unset, -2 locked by the player, otherwise the original style.
        // Only allocate the eight overrides when at least one is in use.
        internal string[] Readings;
        internal bool HasReadings => Readings != null;
        internal bool HasManualName => ToponymStyle == -2 || HasReadings;
        internal int ReadingCount
        {
            get
            {
                if (Readings == null) return 0;
                int count = 0;
                foreach (string name in Readings) if (!string.IsNullOrEmpty(name)) count++;
                return count;
            }
        }
        public int LocalStyle = -1;             // Live rendering only. Local forms never replace Name.
        public string LocalStem = string.Empty;
        public bool Named;                      // named even before settlement
        public int Parent = -1;                 // county -> marquessate -> duchy, duchy -> kingdom, kingdom -> empire, empire -> hegemony
        public int ZoneCount;                   // land zones (aggregated for upper tiers)
        public float Cx;                        // centroid in zone coordinates
        public float Cy;
        public long HolderId;                   // WorldBox Kingdom.id that currently holds this De Jure title
        public int HoldYears;                   // consecutive years held by HolderId (duchy drift at 60)
        public int HolderSinceYear;             // world year when current holder took the title
        public string HolderName = string.Empty;
        public string HolderRulerName = string.Empty;
        public int ControlPercent;              // 0..100% of this De Jure title controlled by top realm
        public long TopControllerId;            // leading realm (even if below holding threshold)
        public string TopControllerName = string.Empty;
        public bool ExplicitHolder;             // true when explicitly Created / Usurped (sticky until usurped or holder falls to 0%)
        public bool Destroyed;                  // true when explicitly Destroyed (vacant until Created again)
        public string Display = string.Empty;   // cached composed display name
        public int BuiltChildCount;             // For TierMarquessate: settled subordinate county count
        public int TotalChildCount;             // For TierMarquessate: total subordinate county count
        public bool IsEmergentReady;            // For TierMarquessate: true once TotalChildCount > 0 && BuiltChildCount >= TotalChildCount
        public List<TitleHistoryEntry> History = new List<TitleHistoryEntry>(8);

        internal DeJureTitle Copy()
        {
            DeJureTitle title = (DeJureTitle)MemberwiseClone();
            if (HasReadings) title.Readings = (string[])Readings.Clone();
            title.History = new List<TitleHistoryEntry>(History);
            return title;
        }

        internal bool SameReadings(DeJureTitle other)
        {
            return SameReadings(Readings, other.Readings);
        }

        internal bool SameManualName(DeJureTitle other)
        {
            bool locked = ToponymStyle == -2;
            return locked == (other.ToponymStyle == -2) && (!locked || Name == other.Name) && SameReadings(other);
        }

        internal static bool SameReadings(string[] first, string[] second)
        {
            if (ReferenceEquals(first, second)) return true;
            if (first == null || second == null || first.Length != second.Length) return false;
            for (int i = 0; i < first.Length; i++)
                if (first[i] != second[i]) return false;
            return true;
        }
    }

    /// <summary>
    /// County ownership is the single source of truth. Higher maps, areas and centroids
    /// are derived from the parent tree, never from current city or state borders.
    /// Array values are one-based, with 0 meaning unchartered. List IDs stay zero-based.
    /// </summary>
    internal sealed class CK3DeJureRegister
    {
        internal const int Tiers = 6;
        internal const int MaxTitles = ushort.MaxValue;
        private const string Codes = "CMDKEH";
        internal readonly int Width;
        internal readonly int Height;
        internal readonly List<DeJureTitle>[] Titles;
        internal ushort[] County;
        internal ushort[] March;
        internal ushort[] Duchy;

        internal CK3DeJureRegister(int width, int height, ushort[] county = null, params List<DeJureTitle>[] titles)
        {
            Width = width;
            Height = height;
            County = county;
            if (titles.Length == 0)
            {
                titles = new List<DeJureTitle>[Tiers];
                for (int i = 0; i < Tiers; i++) titles[i] = new List<DeJureTitle>();
            }
            if (titles.Length != Tiers) throw new ArgumentException("Expected six title tiers.");
            Titles = titles;
        }

        internal CK3DeJureRegister Copy()
        {
            var copy = new CK3DeJureRegister(Width, Height, (ushort[])County.Clone());
            for (int t = 0; t < Tiers; t++)
                for (int i = 0; i < Titles[t].Count; i++)
                    copy.Titles[t].Add(Titles[t][i].Copy());
            return copy;
        }

        internal int At(int tier, int cell)
        {
            if (cell < 0 || cell >= County.Length || tier < 0 || tier >= Tiers) return -1;
            int index = County[cell] - 1;
            for (int t = 0; t < tier && index >= 0; t++) index = Titles[t][index].Parent;
            return index;
        }

        internal bool Active(int tier, int id)
        {
            return tier >= 0 && tier < Tiers && id >= 0 && id < Titles[tier].Count && Titles[tier][id].ZoneCount > 0;
        }

        // Move the player's base lock and local readings together to one successor.
        // The largest shared area wins, with stable old/new IDs breaking ties.
        // An unlocked root follows the separate identity and historical site rules.
        internal void InheritManualNames(CK3DeJureRegister old)
        {
            if (old == null || Width != old.Width || Height != old.Height) return;
            for (int tier = 0; tier < Tiers; tier++)
            {
                var previous = old.Titles[tier];
                if (!previous.Exists(t => t.HasManualName && t.ZoneCount > 0)) continue;
                // Both indices fit in 16 bits. A 64-bit pair would hash every
                // unchanged i -> i into the same bucket on large island maps.
                var counts = new Dictionary<uint, int>();
                for (int z = 0; z < County.Length; z++)
                {
                    int prev = old.At(tier, z);
                    if (prev < 0 || !previous[prev].HasManualName) continue;
                    int next = At(tier, z);
                    if (next < 0) continue;
                    uint pair = ((uint)prev << 16) | (uint)next;
                    int count;
                    counts.TryGetValue(pair, out count);
                    counts[pair] = count + 1;
                }
                var pairs = new List<KeyValuePair<uint, int>>(counts);
                pairs.Sort((a, b) => a.Value != b.Value ? b.Value.CompareTo(a.Value) : a.Key.CompareTo(b.Key));
                var used = new HashSet<int>();
                var claimed = new HashSet<int>();
                foreach (KeyValuePair<uint, int> pair in pairs)
                {
                    int prev = (int)(pair.Key >> 16), next = (int)(pair.Key & ushort.MaxValue);
                    if (used.Contains(prev) || claimed.Contains(next)) continue;
                    DeJureTitle origin = previous[prev], target = Titles[tier][next];
                    // Rechecking a proposal or copying unchanged upper tiers:
                    // never duplicate an already inherited name after a split.
                    if (target.HasManualName && !target.SameManualName(origin)) continue;
                    used.Add(prev);
                    claimed.Add(next);
                    if (target.HasManualName) continue;
                    if (origin.ToponymStyle == -2)
                    {
                        target.Name = origin.Name;
                        target.ToponymStyle = -2;
                        target.Named = true;
                    }
                    if (origin.HasReadings) target.Readings = (string[])origin.Readings.Clone();
                    target.LocalStem = target.Display = string.Empty;
                }
            }
        }

        // Reject partial maps, invalid links, and conflicting saved county/duchy ownership.
        // Call on a detached register before publishing the data to the world.
        internal bool Rebuild(ushort[] expectedDuchy = null)
        {
            if (Width <= 0 || Height <= 0 || County == null || (long)Width * Height != County.Length ||
                (expectedDuchy != null && expectedDuchy.Length != County.Length)) return false;
            for (int tier = 0; tier < Tiers; tier++)
            {
                if (Titles[tier].Count > MaxTitles) return false;
                int parents = tier < Tiers - 1 ? Titles[tier + 1].Count : 0;
                foreach (DeJureTitle title in Titles[tier])
                {
                    if (title.Parent < -1 || title.Parent >= parents) return false;
                    title.ZoneCount = 0;
                    title.Cx = title.Cy = 0;
                    title.TotalChildCount = title.BuiltChildCount = 0;
                }
            }
            March = new ushort[County.Length];
            Duchy = new ushort[County.Length];
            for (int z = 0; z < County.Length; z++)
            {
                int id = County[z] - 1;
                if (id >= Titles[0].Count) return false;
                for (int tier = 0; tier < Tiers && id >= 0; tier++)
                {
                    DeJureTitle t = Titles[tier][id];
                    t.ZoneCount++;
                    t.Cx += z % Width;
                    t.Cy += z / Width;
                    if (tier == 1) March[z] = (ushort)(id + 1);
                    if (tier == 2) Duchy[z] = (ushort)(id + 1);
                    if (tier < 2 && t.Parent < 0) return false;
                    id = t.Parent;
                }
                if (expectedDuchy != null && expectedDuchy[z] != Duchy[z]) return false;
            }
            for (int tier = 0; tier < Tiers; tier++)
            {
                foreach (DeJureTitle title in Titles[tier])
                {
                    if (title.ZoneCount == 0) continue;
                    title.Cx /= title.ZoneCount;
                    title.Cy /= title.ZoneCount;
                    if (title.Parent >= 0) Titles[tier + 1][title.Parent].TotalChildCount++;
                }
            }
            return true;
        }

        // Same little-endian value/run format as v5. Reject trailing bytes and run overflows.
        internal static string Pack(ushort[] map)
        {
            if (map == null) throw new ArgumentNullException(nameof(map));
            var bytes = new List<byte>(Math.Min(8192, map.Length));
            int i = 0;
            while (i < map.Length)
            {
                ushort value = map[i];
                int end = i + Math.Min(ushort.MaxValue, map.Length - i);
                int j = i + 1;
                while (j < end && map[j] == value) j++;
                int run = j - i;
                bytes.Add((byte)(value & 255)); bytes.Add((byte)(value >> 8));
                bytes.Add((byte)(run & 255)); bytes.Add((byte)(run >> 8));
                i = j;
            }
            return Convert.ToBase64String(bytes.ToArray());
        }

        internal static ushort[] Unpack(string base64, int length)
        {
            if (string.IsNullOrEmpty(base64) || length <= 0 || base64.Length > 8L * length) return null;
            byte[] raw;
            try { raw = Convert.FromBase64String(base64); }
            catch (FormatException) { return null; }
            if (raw.Length % 4 != 0) return null;
            var result = new ushort[length];
            int next = 0;
            for (int i = 0; i < raw.Length; i += 4)
            {
                ushort id = (ushort)(raw[i] | (raw[i + 1] << 8));
                int run = raw[i + 2] | (raw[i + 3] << 8);
                if (run <= 0 || run > length - next) return null;
                for (int j = 0; j < run; j++) result[next++] = id;
            }
            return next == length ? result : null;
        }

        internal static string Sanitize(string name)
        {
            return string.IsNullOrEmpty(name) ? string.Empty :
                name.Replace('|', ' ').Replace('\n', ' ').Replace('\r', ' ').Trim();
        }

        internal void WriteTitles(StringBuilder output)
        {
            // Distinguish a virgin ocean from a truncated save payload.
            if (Titles[2].Count == 0) { output.Append("EMPTY\n"); return; }
            for (int tier = 0; tier < Tiers; tier++)
            {
                foreach (DeJureTitle t in Titles[tier])
                {
                    output.Append(Codes[tier]).Append('|').Append(Sanitize(t.Name)).Append('|')
                        .Append(t.Parent).Append('|').Append(t.Named ? 1 : 0).Append('|')
                        .Append(t.HolderId).Append('|').Append(t.HoldYears).Append('|')
                        .Append(t.IsEmergentReady ? 1 : 0).Append('|').Append(t.ToponymStyle);
                    if (t.HasReadings)
                        foreach (string reading in t.Readings) output.Append('|').Append(reading);
                    output.Append('\n');
                }
            }
        }

        internal bool ReadTitles(string input, bool legacy, List<string[]> history, List<string[]> flags)
        {
            if (string.IsNullOrEmpty(input)) return false;
            if (!legacy && input == "EMPTY\n") return true;
            foreach (string line in input.Split('\n'))
            {
                if (line.Length == 0) continue;
                string[] cols = (line[line.Length - 1] == '\r' ? line.Substring(0, line.Length - 1) : line).Split('|');
                if (cols[0] == "TH") { if (cols.Length >= 8) history.Add(cols); continue; }
                if (cols[0] == "TX") { if (cols.Length >= 6) flags.Add(cols); continue; }
                int tier = cols[0].Length == 1 ? Codes.IndexOf(cols[0][0]) : -1;
                if (tier < 0 || cols.Length < (legacy ? 4 : 8) || Titles[tier].Count >= MaxTitles) return false;
                var title = new DeJureTitle { Name = cols[1], Named = cols[3] == "1" };
                if (!int.TryParse(cols[2], out title.Parent)) return false;
                if (cols.Length >= 6 && (!long.TryParse(cols[4], out title.HolderId) ||
                    !int.TryParse(cols[5], out title.HoldYears))) return false;
                if (cols.Length >= 7) title.IsEmergentReady = cols[6] == "1";
                if (!legacy && (!int.TryParse(cols[7], out title.ToponymStyle) ||
                    title.ToponymStyle < -2 || title.ToponymStyle >= 8)) return false;
                // The first eight fields are unchanged. A damaged extension never
                // shifts names into another culture or invalidates the legal map.
                if (!legacy && cols.Length == 8 + CK3ToponymRules.StyleCount)
                    for (int i = 0; i < CK3ToponymRules.StyleCount; i++)
                        if (cols[8 + i].Length != 0) CK3ToponymRules.SetReading(title, i, cols[8 + i]);
                Titles[tier].Add(title);
            }
            return Titles[2].Count > 0;
        }
    }
}
