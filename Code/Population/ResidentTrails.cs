using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    // The native wave search visits each region once. The list the engine
    // already keeps for clearing flags is also its breadth-first order.
    // A pair of indices delimits a complete wave without copying each
    // neighbour twice. Only the two final frontiers need publishing.
    internal static class ResidentTrails
    {
        struct Pair { internal int A,B; internal string Key; }
        static readonly Pair[] keys=new Pair[2048];
        internal static int Hits,Misses;
        internal static void Reset()
        {
            Hits=Misses=0;
            Array.Clear(keys,0,keys.Length);
        }

        // Only share nonnegative keys. A mod may change the negative sign
        // of the current culture without changing the culture object.
        internal static string Key(int from,int to)
        {
            if((from|to)<0)return from+"_"+to;
            int hash=unchecked(from*16777619^to);
            ref Pair slot=ref keys[(hash^(hash>>16))&(keys.Length-1)];
            if(slot.A==from && slot.B==to && slot.Key!=null)
            {
                Hits++;
                return slot.Key;
            }
            string name=from+"_"+to;
            slot=new Pair{A=from,B=to,Key=name};
            Misses++;
            return name;
        }

        static void Copy(List<MapRegion> target,List<MapRegion> order,int first,int end)
        {
            target.Clear();
            for(int i=first;i<end;i++)target.Add(order[i]);
        }

        internal static bool Expand(List<MapRegion> order,List<MapRegion> prior,List<MapRegion> next,
            MapRegion goal,List<MapRegion> result,ref bool simple,out int wave)
        {
            int first=0,end=1;
            wave=0;
            bool hit=false;
            while(true)
            {
                wave++;
                for(int i=first;i<end;i++)
                {
                    var links=order[i].neighbours;
                    for(int j=0;j<links.Count;j++)
                    {
                        var child=links[j];
                        if(child.is_checked_path)continue;
                        if(child.tiles.Count!=256)simple=false;
                        child.is_checked_path=true;
                        order.Add(child);
                        child.path_wave_id=wave;
                        if(ReferenceEquals(child,goal))
                        {
                            hit=true;
                            goto publish;
                        }
                    }
                }
                if(order.Count==end)break;
                first=end;
                end=order.Count;
            }
        publish:
            Copy(prior,order,first,end);
            Copy(next,order,end,order.Count);
            // The actor and the game cache keep this very list. A later
            // request can shorten it, so never pool or substitute the list.
            if(hit && result.Capacity<=wave)result.Capacity=wave+1;
            return hit;
        }
    }
}
