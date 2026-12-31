using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;

namespace CK3TabletopMod
{
    // In a dense forest the native seed walk follows eleven pointers through
    // the tile graph. Share only the observed order of adjacent tiles. Issue
    // the same random draws and process each complete growth attempt in order.
    [HarmonyPatch(typeof(BatchBuildings),"updateSpreadTrees")]
    internal static class ResidentSeeder
    {
        static WorldTile[] tiles;
        static ResidentSeedWalk layout;
        static int stride;
        static bool? compatible;

        internal static void Clear()
        {
            layout=null;
            tiles=null;
            compatible=null;
        }

        static bool Plain()
        {
            if(!ResidentGrid.Unmodified(typeof(BatchBuildings),"updateSpreadTrees") ||
                !ResidentGrid.Unmodified(typeof(Building),"checkVegetationSpread") ||
                !ResidentGrid.Unmodified(typeof(GeneratorTool),nameof(GeneratorTool.generateTileNeighbours)) ||
                !ResidentGrid.Unmodified(typeof(WorldTile),"addNeighbour") ||
                !ResidentGrid.Unmodified(typeof(WorldTile),nameof(WorldTile.resetNeighbourLists)))return false;
            foreach(var method in AccessTools.GetDeclaredMethods(typeof(global::ArrayExtensions)))
                if(method.Name=="GetRandom" && Harmony.GetPatchInfo(method)!=null)return false;
            return true;
        }

        internal static bool Ready()
        {
            if(!ResidentWorld.Enabled || ResidentWorld.Registered<90000 || Config.worldLoading ||
                Config.time_scale_asset?.multiplier!=5 || CK3NativeEngine.IsActive)return false;
            if(!compatible.HasValue)compatible=Plain();
            if(compatible!=true)return false;
            var array=World.world.tiles_list;
            if(array==null || array.Length>16777216 || MapBox.width<3 ||
                (long)MapBox.width*MapBox.height!=array.Length)return false;
            if(!ReferenceEquals(array,tiles) || stride!=MapBox.width)
            {
                stride=MapBox.width;
                layout=new ResidentSeedWalk(array.Length,stride);
                tiles=array;
            }
            return true;
        }

        internal static WorldTile Destination(WorldTile start,int count,System.Random random)
        {
            int at=start.tile_id;
            var map=tiles;
            var steps=layout;
            if((uint)at<(uint)map.Length && ReferenceEquals(map[at],start))
            {
                while(count>0)
                {
                    int shape=steps.State(at);
                    if(shape==2 || shape==0 && !steps.Learn(at,map,map[at].neighboursAll))break;
                    at=steps.Pick(at,random);
                    count--;
                }
                start=map[at];
            }
            // Boundary or non-standard order. Continue at the very next
            // draw, without replaying or discarding any prior choice.
            for(int i=0;i<count;i++)
            {
                var adjacent=start.neighboursAll;
                start=adjacent[random.Next(0,adjacent.Length)];
            }
            return start;
        }

        static void Attempt(Building plant,float elapsed)
        {
            var asset=plant.asset;
            float steps=asset.spread_steps;
            if(!(steps>=2 && steps<=64) || !Ready())
            {
                plant.checkVegetationSpread(elapsed);
                return;
            }
            if(!Randy.randomChance(asset.spread_chance))return;
            int count=1+(int)System.Math.Ceiling(steps);
            var where=Destination(plant.current_tile,count,Randy.rnd);
            string id=asset.spread_ids.GetRandom();
            plant.tryToGrowOnTile(where,AssetManager.buildings.get(id));
        }

        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> input)
        {
            var ops=new List<CodeInstruction>(input);
            var site=AccessTools.Method(typeof(Building),nameof(Building.checkVegetationSpread));
            int found=-1;
            for(int i=0;i<ops.Count;i++)
            {
                if(site==null || !ops[i].Calls(site))continue;
                if(found!=-1 || ops[i].blocks.Count!=0)return ops;
                found=i;
            }
            if(found>=0)
            {
                ops[found].opcode=OpCodes.Call;
                ops[found].operand=AccessTools.Method(typeof(ResidentSeeder),nameof(Attempt));
            }
            return ops;
        }
    }
}
