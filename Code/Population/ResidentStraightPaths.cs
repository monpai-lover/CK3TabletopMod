using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace CK3TabletopMod
{
    // Only the actor's simple path check uses this specialization. The
    // original code still applies all boat, wall, heat and terrain checks
    // and observes the complete ray even when movement fails part way.
    [HarmonyPatch(typeof(PathfinderTools),nameof(PathfinderTools.tryToGetSimplePath))]
    internal static class ResidentStraightPaths
    {
        static readonly MethodInfo original=AccessTools.Method(typeof(PathfinderTools),"raycast",
            new[]{typeof(WorldTile),typeof(WorldTile),typeof(float)});
        static bool? plain;
        internal static int Uses { get; private set; }

        internal static void Reset() { plain=null;Uses=0; }

        static bool Compatible()
        {
            if(!plain.HasValue)
                plain=original!=null && (Harmony.GetPatchInfo(original)?.Owners.Count??0)==0 &&
                    ResidentGrid.Unmodified(typeof(MapBox),nameof(MapBox.GetTile)) &&
                    ResidentGrid.Unmodified(typeof(PathfinderTools),nameof(PathfinderTools.getLastRaycastResult));
            return plain.Value;
        }

        internal static List<WorldTile> Sample(WorldTile from,WorldTile target,float mod)
        {
            if(!ResidentWorld.Enabled || Config.worldLoading || CK3NativeEngine.IsActive ||
                from==null || target==null || from==target || !Compatible())
                return PathfinderTools.raycast(from,target,mod);
            var p=from.posV3;
            var q=target.posV3;
            float steps=Toolbox.DistTile(from,target)*mod;
            if(!(steps>0 && steps<1000000 && p.x>=0 && p.y>=0 && q.x>=0 && q.y>=0 &&
                p.x<1000000 && p.y<1000000 && q.x<1000000 && q.y<1000000))
                return PathfinderTools.raycast(from,target,mod);
            var list=PathfinderTools.getLastRaycastResult();
            list.Clear();
            Uses++;
            if(ResidentLookout.Project(p.x,p.y,q.x,q.y,steps,target,list))return list;
            var scan=new ResidentRay(p.x,p.y,q.x,q.y,steps);
            var map=World.world;
            WorldTile last=null;
            while(scan.Take(out int x,out int y))
            {
                var tile=map.GetTile(x,y);
                if(tile==null || tile==last)continue;
                list.Add(tile);
                last=tile;
            }
            if(last!=target)list.Add(target);
            return list;
        }

        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> input)
        {
            var method=AccessTools.Method(typeof(ResidentStraightPaths),nameof(Sample));
            foreach(var item in input)
            {
                if(original!=null && item.opcode==OpCodes.Call && item.Calls(original))
                    item.operand=method;
                yield return item;
            }
        }
    }
}
