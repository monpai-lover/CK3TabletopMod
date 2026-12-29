using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    /// <summary>
    /// Identity across a fresh survey is a property of land, independent of
    /// list positions. The proposed register must be detached and rebuilt.
    /// </summary>
    internal sealed class CK3DeJureContinuity
    {
        // As with the zone map, zero means absent and positive IDs are one-based.
        private readonly ushort[][] _successors = new ushort[CK3DeJureRegister.Tiers][];

        internal int NewIndex(int tier, int previousIndex)
        {
            if (tier < 0 || tier >= _successors.Length || previousIndex < 0) return -1;
            ushort[] row = _successors[tier];
            return row == null || previousIndex >= row.Length ? -1 : row[previousIndex] - 1;
        }

        internal static CK3DeJureContinuity Match(CK3DeJureRegister previous, CK3DeJureRegister next)
        {
            var matches = new CK3DeJureContinuity();
            if (previous == null || next == null || previous.Width != next.Width || previous.Height != next.Height ||
                previous.County == null || next.County == null || previous.County.Length != next.County.Length)
                return matches;

            // A player's name may survive even an exact split. Award each lock
            // once by largest overlap, before assigning automatic names.
            next.InheritManualNames(previous);
            var overlaps = new Dictionary<int, int>();
            for (int tier = 0; tier < CK3DeJureRegister.Tiers; tier++)
            {
                var oldTitles = previous.Titles[tier];
                var newTitles = next.Titles[tier];
                if (oldTitles.Count == 0 || newTitles.Count == 0) continue;
                var row = matches._successors[tier] = new ushort[oldTitles.Count];
                overlaps.Clear();
                for (int z = 0; z < previous.County.Length; z++)
                {
                    int before = previous.At(tier, z);
                    int after = next.At(tier, z);
                    if (before < 0 || after < 0) continue;
                    // Rebuild limits each list to 65535 entries. Packing both
                    // indices in one int also avoids identical hashes for i -> i.
                    int pair = (before << 16) | after;
                    int count;
                    overlaps.TryGetValue(pair, out count);
                    overlaps[pair] = count + 1;
                }
                foreach (var overlap in overlaps)
                {
                    int before = (int)((uint)overlap.Key >> 16);
                    int after = overlap.Key & ushort.MaxValue;
                    DeJureTitle origin = oldTitles[before], target = newTitles[after];
                    // A strict majority on BOTH sides makes successors unique
                    // in each direction, even when part of the land disappeared.
                    if (overlap.Value <= Math.Max(origin.ZoneCount, target.ZoneCount) / 2) continue;
                    row[before] = (ushort)(after + 1);
                    if (!ReferenceEquals(origin, target)) Inherit(origin, target);
                }
            }
            return matches;
        }

        private static void Inherit(DeJureTitle origin, DeJureTitle target)
        {
            if (target.ToponymStyle != -2 && origin.ToponymStyle != -2 && !string.IsNullOrEmpty(origin.Name))
            {
                target.Name = origin.Name;
                target.Named = true;
                target.ToponymStyle = origin.ToponymStyle;
            }
            // Geometry, local pronunciation and territorial control all come
            // from the proposal and its first survey. Preserve the old holder
            // so the survey can record a genuine conquest or vacancy exactly once.
            target.HolderId = origin.HolderId;
            target.HolderName = origin.HolderName;
            target.HolderRulerName = origin.HolderRulerName;
            target.HolderSinceYear = origin.HolderSinceYear;
            target.HoldYears = origin.HoldYears;
            target.ExplicitHolder = origin.ExplicitHolder;
            target.Destroyed = origin.Destroyed;
            target.IsEmergentReady = origin.IsEmergentReady;
            target.History = new List<TitleHistoryEntry>(origin.History.Count);
            foreach (TitleHistoryEntry entry in origin.History)
                target.History.Add(new TitleHistoryEntry
                {
                    Year = entry.Year, RealmId = entry.RealmId, RealmName = entry.RealmName,
                    RulerName = entry.RulerName, ReasonZh = entry.ReasonZh, ReasonEn = entry.ReasonEn
                });
        }
    }
}
