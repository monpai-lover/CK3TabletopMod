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

        // Both indices fit in 16 bits. A 64-bit pair would hash every unchanged
        // i -> i into the same bucket on large island maps. Share this pass with
        // identity matching so names never require a second walk of the map.
        internal void CountOverlaps(CK3DeJureRegister old, int tier, Dictionary<uint, int> counts)
        {
            counts.Clear();
            for (int z = 0; z < County.Length; z++)
            {
                int before = old.At(tier, z), after = At(tier, z);
                if (before < 0 || after < 0) continue;
                uint key = ((uint)before << 16) | (uint)after;
                int area;
                counts.TryGetValue(key, out area);
                counts[key] = area + 1;
            }
        }

        internal void InheritManualNames(CK3DeJureRegister old)
        {
            if (old == null || Width != old.Width || Height != old.Height || County == null ||
                old.County == null || County.Length != old.County.Length) return;
            var counts = new Dictionary<uint, int>();
            for (int tier = 0; tier < Tiers; tier++)
            {
                if (!old.Titles[tier].Exists(t => t.HasManualName && t.ZoneCount > 0)) continue;
                CountOverlaps(old, tier, counts);
                InheritManualNames(old, tier, counts);
            }
        }

        private struct NameClaim
        {
            internal int From, To, Area;
        }

        // Move the base lock and all custom readings together. Rank only real
        // intersections. Unlocked roots follow the separate identity/site rules.
        internal ushort[] InheritManualNames(CK3DeJureRegister old, int tier, Dictionary<uint, int> counts)
        {
            var previous = old.Titles[tier];
            var proposed = Titles[tier];
            var claims = new List<NameClaim>();
            foreach (var pair in counts)
            {
                int from = (int)(pair.Key >> 16), to = (int)(pair.Key & ushort.MaxValue);
                if (!previous[from].HasManualName) continue;
                claims.Add(new NameClaim { From = from, To = to, Area = pair.Value });
            }
            if (claims.Count == 0) return null;
            claims.Sort((a, b) => a.Area != b.Area ? b.Area.CompareTo(a.Area) :
                a.From != b.From ? a.From.CompareTo(b.From) : a.To.CompareTo(b.To));

            // First reconstruct the same awards on repeated previews, even if
            // several old places have identical spellings. Only an independent
            // pre-existing edit requires excluding conflicting destinations.
            var successor = AwardNames(claims, previous, proposed);
            for (int from = 0; from < successor.Length; from++)
            {
                int to = successor[from] - 1;
                if (to < 0 || !proposed[to].HasManualName || proposed[to].SameManualName(previous[from])) continue;
                claims.RemoveAll(c => proposed[c.To].HasManualName && !proposed[c.To].SameManualName(previous[c.From]));
                successor = AwardNames(claims, previous, proposed);
                break;
            }

            for (int from = 0; from < successor.Length; from++)
            {
                int to = successor[from] - 1;
                if (to < 0 || proposed[to].HasManualName) continue;
                DeJureTitle origin = previous[from], target = proposed[to];
                if (origin.ToponymStyle == -2)
                {
                    target.Name = origin.Name;
                    target.ToponymStyle = -2;
                    target.Named = true;
                }
                if (origin.HasReadings) target.Readings = (string[])origin.Readings.Clone();
                target.LocalStem = target.Display = string.Empty;
            }
            return successor;
        }

        private static ushort[] AwardNames(List<NameClaim> claims, List<DeJureTitle> previous, List<DeJureTitle> proposed)
        {
            // A mutual majority is necessarily the largest incident overlap on
            // both sides. It is selected here and protected during reassignment.
            var successor = new ushort[previous.Count];
            var owner = new ushort[proposed.Count];
            foreach (var claim in claims)
            {
                if (successor[claim.From] != 0 || owner[claim.To] != 0) continue;
                successor[claim.From] = (ushort)(claim.To + 1);
                owner[claim.To] = (ushort)(claim.From + 1);
            }
            if (claims.Exists(c => successor[c.From] == 0) && claims.Exists(c => owner[c.To] == 0))
                RecoverContestedNames(claims, previous, proposed, successor, owner);
            return successor;
        }

        // A blocked name can displace a tentative winner if a chain of real
        // intersections reaches an unused title. Each reassigned name keeps at
        // least half its best awarded area, and total covered area cannot drop.
        private static void RecoverContestedNames(List<NameClaim> claims, List<DeJureTitle> previous,
            List<DeJureTitle> proposed, ushort[] successor, ushort[] owner)
        {
            int count = previous.Count;
            var first = new int[count];
            var next = new int[claims.Count];
            var area = new int[count];
            var minimum = new int[count];
            // One-based links keep candidates in the same area/ID order as the
            // initial awards, without allocating a separate list for each island.
            for (int i = claims.Count - 1; i >= 0; i--)
            {
                NameClaim c = claims[i];
                next[i] = first[c.From];
                first[c.From] = i + 1;
                if (successor[c.From] != c.To + 1) continue;
                area[c.From] = c.Area;
                bool fixedName = c.Area > Math.Max(previous[c.From].ZoneCount, proposed[c.To].ZoneCount) / 2;
                minimum[c.From] = fixedName ? int.MaxValue : c.Area - c.Area / 2;
            }

            var queue = new int[count];
            var position = new int[count];
            var seen = new int[count];
            var via = new int[count];
            var gain = new int[count];
            var rejected = new int[owner.Length];
            int revision = 1;
            // A dense web of overlapping claims must not stall the preview.
            // On exhaustion keep all awards from completed paths.
            long visits = Math.Max(4096L, 32L * claims.Count);
            for (int i = 0; i < claims.Count; i++)
            {
                int root = claims[i].From;
                if (first[root] != i + 1 || successor[root] != 0) continue;
                // A merger can produce hundreds of claims for the same single
                // destination. Later, smaller ones cannot do better until an
                // owner has moved. Leave search time for unrelated islands.
                int only = next[i] == 0 ? claims[i].To : -1;
                if (only >= 0 && rejected[only] == revision) continue;
                int mark = root + 1;
                queue[0] = root;
                position[root] = 0;
                seen[root] = mark;
                int finish = 0, bestGain = -1;
                // Iterative breadth first search favours the fewest disruptions,
                // then the greatest gain in shared land and the stable claim order.
                for (int head = 0, tail = 1; head < tail && finish == 0;)
                {
                    int limit = tail;
                    while (head < limit)
                    {
                        int from = queue[head++];
                        for (int edge = first[from]; edge != 0; edge = next[edge - 1])
                        {
                            if (--visits < 0) return;
                            NameClaim c = claims[edge - 1];
                            if (c.Area < minimum[from]) break;
                            int displaced = owner[c.To] - 1;
                            int delta = gain[from] + c.Area - area[from];
                            if (displaced < 0)
                            {
                                if (delta >= 0 && (delta > bestGain || delta == bestGain && edge < finish))
                                {
                                    finish = edge;
                                    bestGain = delta;
                                }
                                continue;
                            }
                            if (minimum[displaced] == int.MaxValue) continue;
                            if (seen[displaced] != mark)
                            {
                                seen[displaced] = mark;
                                position[displaced] = tail;
                                queue[tail++] = displaced;
                            }
                            // A second route of equal length can reach the
                            // same owner with better coverage before its turn.
                            else if (position[displaced] < limit || delta <= gain[displaced]) continue;
                            via[displaced] = edge;
                            gain[displaced] = delta;
                        }
                    }
                }
                if (finish == 0)
                {
                    if (only >= 0) rejected[only] = revision;
                    continue;
                }
                revision++;
                while (finish != 0)
                {
                    NameClaim c = claims[finish - 1];
                    successor[c.From] = (ushort)(c.To + 1);
                    owner[c.To] = (ushort)(c.From + 1);
                    area[c.From] = c.Area;
                    minimum[c.From] = Math.Max(minimum[c.From], c.Area - c.Area / 2);
                    finish = via[c.From];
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
