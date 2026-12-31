using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    // Read the native zone lists while the main thread is waiting for the
    // workers. Only integer positions survive this barrier. No Unity calls,
    // model lookups or writes to native objects are made by the workers.
    internal sealed class ResidentSpriteBands
    {
        internal const int Span=32;
        const int Capacity=1024, MaxParts=256;
        readonly Action<int> read;
        int[] positions=Array.Empty<int>();
        int[] counts=Array.Empty<int>();
        int[] inputs=Array.Empty<int>();
        List<TileZone> view;
        bool trees,grass,bush;

        internal ResidentSpriteBands() { read=Read; }
        internal int Parts { get; private set; }
        internal long Items { get; private set; }
        internal int Count(int part) { return counts[part]; }
        internal Building Get(List<TileZone> zones,int part,int index)
        {
            int p=positions[part*Capacity+index];
            return zones[p>>16].buildings_render_list[p&65535];
        }

        internal bool TryRead(List<TileZone> zones,bool treeLoaded,bool grassLoaded,bool bushLoaded)
        {
            int n=zones.Count;
            if(view!=null || n<192 || n>Span*MaxParts)return false;
            int parts=(n+Span-1)/Span;
            if(counts.Length<parts)
            {
                int cap=8;
                while(cap<parts)cap*=2;
                positions=new int[cap*Capacity];
                inputs=new int[cap];
                counts=new int[cap];
            }
            trees=treeLoaded;
            grass=grassLoaded;
            bush=bushLoaded;
            view=zones;
            try
            {
                if(!ResidentDispatch.RunBlocks(parts,read,null))return false;
                int total=0;
                for(int i=0;i<parts;i++)
                {
                    if(counts[i]<0)return false;
                    total+=inputs[i];
                }
                Parts=parts;
                Items+=total;
                return true;
            }
            finally { view=null; }
        }

        void Read(int part)
        {
            var zones=view;
            int begin=part*Span,end=Math.Min(zones.Count,begin+Span);
            int first=part*Capacity,write=first,limit=first+Capacity,total=0;
            bool treeLoaded=trees,grassLoaded=grass,bushLoaded=bush;
            counts[part]=-1;
            for(int i=begin;i<end;i++)
            {
                var entries=zones[i].buildings_render_list;
                int n=entries.Count;
                if(n>65536)return;
                total+=n;
                for(int j=0;j<n;j++)
                {
                    var b=entries[j];
                    if(b==null)continue;
                    var a=b.asset;
                    if(a!=null)
                    {
                        var kind=a.building_type;
                        if(kind==BuildingType.Building_Tree)
                        {
                            if(treeLoaded && !b.chopped)continue;
                        }
                        else if(kind==BuildingType.Building_Wheat || kind==BuildingType.Building_Fruits ||
                            kind==BuildingType.Building_Plant)
                        {
                            if((kind==BuildingType.Building_Wheat ? grassLoaded : bushLoaded) &&
                                b.isAlive() && !b.isRemoved() && !b.isRuin())
                            {
                                if(kind!=BuildingType.Building_Plant)continue;
                                string id=a.id;
                                if(!string.IsNullOrEmpty(id) && id!="crystal_plant" && id!="candy_plant" &&
                                    !id.StartsWith("mushroom",StringComparison.Ordinal))continue;
                            }
                        }
                    }
                    if(write==limit)return;
                    positions[write++]=(i<<16)|j;
                }
            }
            inputs[part]=total;
            counts[part]=write-first;
        }
    }
}
