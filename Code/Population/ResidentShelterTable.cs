namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        // A tile can be picked by thousands of residents after a border
        // change or an explosion. Reuse its walkability only for the duration
        // of this location query. Keep the eight trials and the city's own
        // fallback in order for each resident.
        internal struct ShelterTable
        {
            struct Zone
            {
                internal ulong Seen,Clear;
                internal uint Epoch;
            }
            Zone[] zones;
            uint epoch;

            internal void Begin()
            {
                epoch=unchecked(epoch+1);
                if(epoch!=0)return;
                zones=null;
                epoch=1;
            }

            internal WorldTile Resolve(City city,uint seed)
            {
                var source=city.zones;
                int count=source.Count;
                if(count==0)return city.getTile();
                if(count<=2048 && (zones==null || count>zones.Length))
                    zones=new Zone[System.Math.Max(16,count+count/4)];
                for(int i=0;i<8;i++)
                {
                    int z=(int)(seed%(uint)count);
                    var tiles=source[z].tiles;
                    if(count>2048 || tiles.Length!=64)
                    {
                        var candidate=tiles[(seed>>16)%(uint)tiles.Length];
                        if(Walkable(candidate,city))return candidate;
                    }
                    else
                    {
                        ref var block=ref zones[z];
                        if(block.Epoch!=epoch)
                        {
                            block.Seen=block.Clear=0;
                            block.Epoch=epoch;
                        }
                        int k=(int)((seed>>16)&63);
                        ulong bit=1UL<<k;
                        if((block.Seen&bit)==0)
                        {
                            if(Walkable(tiles[k],city))block.Clear|=bit;
                            block.Seen|=bit;
                        }
                        if((block.Clear&bit)!=0)return tiles[k];
                    }
                    seed=Mix(seed+31);
                }
                return city.getTile();
            }
        }
    }
}
