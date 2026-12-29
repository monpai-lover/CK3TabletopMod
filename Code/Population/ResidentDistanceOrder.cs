using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    // Distance ties do not make List.Sort stable. Record the permutation
    // produced by the game's own list sort, including every tie. Reuse it
    // only for an identical sequence of input distances. New tiles at the
    // same rank take part by their current slot, never by a saved tile ID.
    internal sealed class ResidentDistanceOrder
    {
        struct Rank
        {
            internal int Key, From;
        }
        sealed class Identity : IEqualityComparer<TileZone>
        {
            public bool Equals(TileZone a,TileZone b) { return ReferenceEquals(a,b); }
            public int GetHashCode(TileZone z) { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(z); }
        }
        // Shared only by the world owner. No references survive a sort.
        static TileZone[] scratch=Array.Empty<TileZone>();
        static readonly Dictionary<TileZone,int> input=new Dictionary<TileZone,int>(new Identity());
        readonly Comparison<TileZone> byDistance;
        Rank[] ranks=Array.Empty<Rank>();
        int count=-1,x,y;

        internal ResidentDistanceOrder() { byDistance=Compare; }
        int Key(TileZone zone)
        {
            var p=zone.centerTile.pos;
            int dx=p.x-x, dy=p.y-y;
            return unchecked(dx*dx+dy*dy);
        }
        int Compare(TileZone a,TileZone b) { return Key(a).CompareTo(Key(b)); }

        internal bool Sort(List<TileZone> zones,int cx,int cy)
        {
            int n=zones.Count;
            x=cx;
            y=cy;
            if (n<6 || n>4096)
            {
                count=-1;
                zones.Sort(byDistance);
                return false;
            }
            if (scratch.Length<n) scratch=new TileZone[Math.Max(n,scratch.Length*2)];
            if (ranks.Length<n) ranks=new Rank[Math.Max(n,ranks.Length*2)];
            bool same=count==n;
            count=-1;
            zones.CopyTo(scratch,0);
            try
            {
                for(int i=0;i<n;i++)
                {
                    int d=Key(scratch[i]);
                    if(ranks[i].Key!=d) { same=false; ranks[i].Key=d; }
                }
                if (same)
                {
                    // One write also invalidates list enumerators when the
                    // result was already ordered, as the original sort does.
                    zones[0]=scratch[ranks[0].From];
                    for(int i=1;i<n;i++)
                        if(ranks[i].From!=i) zones[i]=scratch[ranks[i].From];
                    count=n;
                    return true;
                }

                zones.Sort(byDistance);
                for(int i=0;i<n;i++) input[scratch[i]]=i;
                // Aliased input slots have no unique inverse mapping.
                if (input.Count!=n) return false;
                for(int i=0;i<n;i++) ranks[i].From=input[zones[i]];
                count=n;
                return false;
            }
            finally
            {
                if(input.Count!=0)input.Clear();
                Array.Clear(scratch,0,n);
            }
        }
    }
}
