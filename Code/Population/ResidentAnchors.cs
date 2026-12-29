using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    // Only setBuilding and Dispose change a building's anchor. Bump the
    // old chunk's generation before either call so a recycled reference
    // cannot keep its old address, even across skipped or serial passes.
    // Always scan the manager's current list in order. No candidate list
    // changes hands until all lanes have completed.
    internal sealed class ResidentAnchors
    {
        readonly MapChunk[] world;
        readonly int[] versions;
        readonly bool[] dirty;
        readonly Lane[] lanes = {new Lane(),new Lane()};

        internal ResidentAnchors(MapChunk[] chunks)
        {
            world = (MapChunk[])chunks.Clone();
            versions = new int[chunks.Length];
            dirty = new bool[chunks.Length];
        }

        internal bool[] Dirty { get { return dirty; } }
        internal long Scanned { get { return lanes[0].Scanned+lanes[1].Scanned; } }
        internal long Hits { get { return lanes[0].Hits+lanes[1].Hits; } }

        internal void Invalidate(Building b)
        {
            var old = b.current_tile?.chunk;
            if (old != null && (uint)old.id < (uint)versions.Length)
                versions[old.id]++;
        }

        internal bool Begin(MapChunk[] chunks)
        {
            if (chunks.Length != world.Length) return false;
            for (int i=0; i<chunks.Length; i++)
            {
                var c = chunks[i];
                if (c == null || c.id != i || !ReferenceEquals(c,world[i])) return false;
                dirty[i] = c._buildings_dirty;
            }
            return true;
        }

        struct Anchor
        {
            internal Building Value;
            internal int Chunk, Version;
        }

        sealed class Lane
        {
            internal Anchor[] Prior = Array.Empty<Anchor>(), Next = Array.Empty<Anchor>();
            internal int Used, Spare, Start;
            internal long Scanned, Hits;

            // Handle short insertions and erasures in the manager list.
            // On a larger reordering just fetch the live tile. Limit wider
            // realignment attempts to one per 32 misses.
            internal int Match(Building b,int cursor,int misses)
            {
                if (misses > 0 && (misses & 31) == 0)
                {
                    int end = Math.Min(Used,cursor+96);
                    for (int j=Math.Max(0,cursor-96); j<end; j++)
                        if (ReferenceEquals(Prior[j].Value,b)) return j;
                    return -1;
                }
                for (int i=1; i<=3; i++)
                {
                    if (cursor+i < Used && ReferenceEquals(Prior[cursor+i].Value,b)) return cursor+i;
                    if (cursor>=i && cursor-i<Used && ReferenceEquals(Prior[cursor-i].Value,b)) return cursor-i;
                }
                return -1;
            }
        }

        internal void Scan(int lane,List<Building> rows,List<Building> target)
        {
            var iterator=default(HashSet<Building>.Enumerator);
            ScanRange(lane,rows.Count,target,rows,ref iterator);
        }

        // ObjectContainer normally rebuilds its list with AddRange on the
        // committed hash set. Both use slot order on this Mono runtime.
        // Keep the public list lazy. The next native consumer still gets
        // the manager's own fresh list, with no changes to its dirty bit.
        internal void ScanSet(HashSet<Building> source,List<Building>[] targets)
        {
            var iterator=source.GetEnumerator();
            try
            {
                int n=source.Count;
                ScanRange(0,n,targets[0],null,ref iterator);
                ScanRange(1,n,targets[1],null,ref iterator);
                if(iterator.MoveNext())throw new InvalidOperationException("Building set grew during indexing");
            }
            finally { iterator.Dispose(); }
        }

        void ScanRange(int lane,int n,List<Building> target,List<Building> rows,
            ref HashSet<Building>.Enumerator iterator)
        {
            var cache = lanes[lane];
            int first = lane*n/2;
            int count = (lane+1)*n/2-first;
            if (cache.Next.Length<count) cache.Next = new Anchor[count+128];
            var prior = cache.Prior;
            var next = cache.Next;
            int used = cache.Used;
            int cursor = Math.Max(0,first-cache.Start), hits = 0, misses = 0;
            target.Clear();
            for (int i=0; i<count; i++)
            {
                Building b;
                if (rows!=null) b = rows[first+i];
                else
                {
                    if (!iterator.MoveNext()) throw new InvalidOperationException("Incomplete building set");
                    b = iterator.Current;
                }
                int slot = cursor<used && ReferenceEquals(prior[cursor].Value,b)
                    ? cursor : used == 0 ? -1 : cache.Match(b,cursor,misses);
                if (slot>=0)
                {
                    cursor = slot+1;
                    misses = 0;
                    ref var saved = ref prior[slot];
                    int key = saved.Chunk;
                    if (key>=0 && saved.Version==versions[key])
                    {
                        next[i] = saved;
                        if (dirty[key]) target.Add(b);
                        hits++;
                        continue;
                    }
                }
                else
                {
                    cursor++;
                    misses++;
                }
                var c = b.current_tile?.chunk;
                int id = c == null ? -1 : c.id;
                if (id<0 || id>=world.Length || !ReferenceEquals(c,world[id])) id = -1;
                next[i].Value = b;
                next[i].Chunk = id;
                next[i].Version = id<0 ? 0 : versions[id];
                if (id<0 || dirty[id]) target.Add(b);
            }
            if (count<cache.Spare) Array.Clear(next,count,cache.Spare-count);
            cache.Spare = used;
            cache.Start = first;
            cache.Prior = next;
            cache.Next = prior;
            cache.Scanned += count;
            cache.Hits += hits;
            cache.Used = count;
        }
    }
}
