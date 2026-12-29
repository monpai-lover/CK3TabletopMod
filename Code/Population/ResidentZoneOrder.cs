using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    // WorldBox shuffles its zone list. The id is stable but is not the order
    // in which the game processes buildings. Remember the actual list order.
    internal sealed class ResidentZoneOrder
    {
        List<TileZone> layout;
        readonly List<int> changed = new List<int>();
        readonly List<TileZone> snapshot = new List<TileZone>();
        int[] position;
        bool[] marked;
        bool invalid;

        internal void Clear()
        {
            layout = null;
            position = null;
            marked = null;
            changed.Clear();
            snapshot.Clear();
            invalid = false;
        }

        void Reset(List<TileZone> zones)
        {
            Clear();
            int n = zones.Count;
            position = new int[n];
            marked = new bool[n];
            for (int i=0; i<n; i++)
            {
                var z = zones[i];
                if (z == null || (uint)z.id >= (uint)n || position[z.id] != 0)
                {
                    Clear();
                    return;
                }
                position[z.id] = i+1;
            }
            layout = zones;
        }

        internal void Mark(TileZone zone)
        {
            if (layout == null || invalid) return;
            int id = zone.id;
            if ((uint)id >= (uint)position.Length || layout.Count != position.Length ||
                layout[position[id]-1] != zone)
            {
                invalid = true;
                return;
            }
            int i = position[id]-1;
            if (marked[i]) return;
            marked[i] = true;
            changed.Add(i);
        }

        internal List<TileZone> Take(List<TileZone> zones)
        {
            if (invalid || zones != layout || zones.Count != position.Length)
            {
                Reset(zones);
                return zones;
            }
            snapshot.Clear();
            if (changed.Count == 0 || changed.Count > zones.Count/8)
            {
                // External rebuilds and terrain-wide events use the native scan.
                if (changed.Count != 0) Array.Clear(marked,0,marked.Length);
                changed.Clear();
                return zones;
            }
            if (changed.Count > 1) changed.Sort();
            foreach (int i in changed)
            {
                var z = layout[i];
                if (z == null || (uint)z.id >= (uint)position.Length || position[z.id] != i+1)
                {
                    Reset(zones);
                    return zones;
                }
                snapshot.Add(z);
                marked[i] = false;
            }
            changed.Clear();
            return snapshot;
        }
    }
}
