using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    // Partition whole rows. A stripe uses a private local palette, so no
    // worker writes to the save object, touches a pool or updates Unity.
    // Remapping local IDs in source order preserves the first appearance
    // of each label as well as the native order of the four flag lists.
    internal static class ResidentGround
    {
        sealed class Stripe
        {
            internal readonly List<int> Frozen = new List<int>(), Fires = new List<int>(),
                Creators = new List<int>(), Eaters = new List<int>();
            internal readonly List<string> Names = new List<string>();
            internal int Start, End;
            internal bool Valid;

            internal void Fill(WorldTile[] tiles,bool[] burn,int width,int[][] ids,int[][] lengths,ResidentPreview.Stripe image)
            {
                var local = new ResidentPalette(Names);
                int[] keys = new int[width], sizes = new int[width];
                for (int y=Start; y<End; y++)
                {
                    int runs = 0;
                    int previous = -1;
                    int index = y*width;
                    for (int x=0; x<width; x++,index++)
                    {
                        var t = tiles[index];
                        if (t == null || t.data.tile_id!=index || t.pos.y!=y || t.pos.x!=x) return;
                        image?.Draw(t,index);
                        var bottom = t.main_type;
                        var top = t.top_type;
                        int key=bottom.index_id;
                        int id=top==null ? local.Resolve(key,bottom.id,false,null) :
                            local.Resolve(unchecked(key+37*(1+top.index_id)),bottom.id,true,top.id);
                        if (id==previous) sizes[runs-1]++;
                        else
                        {
                            keys[runs] = id;
                            sizes[runs++] = 1;
                            previous = id;
                        }
                        if (burn[index]) Fires.Add(index);
                        var data = t.data;
                        if (data.conwayType==ConwayType.Eater) Eaters.Add(index);
                        if (data.conwayType==ConwayType.Creator) Creators.Add(index);
                        if (data.frozen) Frozen.Add(index);
                    }
                    ids[y] = new int[runs];
                    lengths[y] = new int[runs];
                    Array.Copy(keys,ids[y],runs);
                    Array.Copy(sizes,lengths[y],runs);
                }
                Valid = true;
            }
        }

        internal static bool Fill(SavedMap map,Action actors=null)
        {
            if (map.width<=0 || map.height<=0 || map.width>512 || map.height>512 ||
                map.tileMap.Count!=0 || map.fire.Count!=0 || map.conwayEater.Count!=0 ||
                map.conwayCreator.Count!=0 || map.frozen_tiles.Count!=0 ||
                !ResidentGrid.Unmodified(typeof(WorldTile),nameof(WorldTile.isOnFire))) return false;
            int width = map.width*64, height = map.height*64;
            var tiles = World.world.tiles_list;
            var burn = World.world.tile_manager.fires;
            if (tiles==null || burn==null || tiles.Length<65536 || tiles.Length!=width*height ||
                burn.Length<tiles.Length) return false;
            var ids = new int[height][];
            var sizes = new int[height][];
            const int parts = 24;
            var tasks = new Stripe[parts];
            var image = ResidentPreview.Share(tiles,parts);
            Action<int> fill = i =>
            {
                var s = tasks[i] = new Stripe { Start=height*i/parts, End=height*(i+1)/parts };
                s.Fill(tiles,burn,width,ids,sizes,image?.Stripes[i]);
            };
            if (!ResidentDispatch.RunCapture(parts,fill,actors)) return false;
            foreach (var s in tasks) if (s==null || !s.Valid) return false;

            var palette = new ResidentPalette(map.tileMap);
            foreach (var s in tasks)
            {
                var remap = new int[s.Names.Count];
                for (int i=0; i<remap.Length; i++) remap[i] = palette.ID(s.Names[i]);
                for (int y=s.Start; y<s.End; y++)
                {
                    var row = ids[y];
                    for (int i=0; i<row.Length; i++) row[i] = remap[row[i]];
                }
                map.fire.AddRange(s.Fires);
                map.conwayEater.AddRange(s.Eaters);
                map.conwayCreator.AddRange(s.Creators);
                map.frozen_tiles.AddRange(s.Frozen);
            }
            image?.Publish(map);
            map.tileArray = ids;
            map.tileAmounts = sizes;
            return true;
        }
    }
}
