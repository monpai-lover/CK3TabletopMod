using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    // Each tile owns a private list. Retain the allocated backing buffers
    // of vacated tiles by swapping two empty lists, after the parallel clear
    // and before the game's first addition. Never move a unit, share a list,
    // change the native pool count or change the order of addUnit callbacks.
    internal sealed class ResidentTileLists
    {
        WorldTile[] empty = Array.Empty<WorldTile>();
        int left, used;
        List<WorldTile> next;
        internal int Exchanges { get; private set; }

        internal void Reset()
        {
            empty=Array.Empty<WorldTile>();
            left=used=Exchanges=0;
            next=null;
        }

        internal void Begin(List<WorldTile> source)
        {
            if (used!=0) Reset();
            int n=left+source.Count;
            if (n>empty.Length) Array.Resize(ref empty,n+256);
            source.CopyTo(empty,left);
            left=used=n;
            next=source;
        }

        // One writer owns all tile lists and the next clear queue. As in
        // SimObjectsZones.addUnit, enqueue the first occupant before appending.
        internal void Fill(List<Actor> source, List<WorldTile> dirty)
        {
            for(int i=0;i<source.Count;i++)
            {
                var actor=source[i];
                if(!actor.isAlive()) continue;
                var tile=actor.current_tile;
                Assign(tile);
                var list=tile._units;
                if (list.Count==0) dirty.Add(tile);
                list.Add(actor);
            }
        }

        internal void Assign(WorldTile tile)
        {
            if (used==0) return;
            var target=tile._units;
            if (target==null || target.Capacity!=0) return;
            while (left>0)
            {
                var donor=empty[--left];
                var available=donor._units;
                if (available==null || available.Count!=0 || available.Capacity==0) continue;
                donor._units=target;
                tile._units=available;
                Exchanges++;
                break;
            }
        }

        internal void End()
        {
            if (used==0) return;
            // When a crowd converges on a few tiles, the buffers it leaves
            // behind will be needed again. The dirty queue now holds the new
            // set of occupied tiles. Only search for the expected surplus.
            // Bound retained references even after a large army disappears.
            int limit=Math.Min(8192,used-next.Count);
            next=null;
            int keep=0;
            for (int i=0; i<left && keep<limit; i++)
            {
                var tile=empty[i];
                var list=tile._units;
                if (list!=null && list.Count==0 && list.Capacity!=0) empty[keep++]=tile;
            }
            Array.Clear(empty,keep,used-keep);
            used=0;
            left=keep;
        }
    }
}
