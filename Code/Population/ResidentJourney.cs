using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace CK3TabletopMod
{
    // Leave the native cache, path selection, lock flags, tie breaks,
    // random tile choices and the A* search unchanged. The two helpers
    // apply only to the known RegionPathFinder implementation.
    internal static class ResidentJourney
    {
        static bool? supported;
        internal static int Searches,Visited,Reached;
        internal static void Reset()
        {
            ResidentTrails.Reset();
            Searches=Visited=Reached=0;
            supported=null;
        }

        static bool Plain(string method,int length)
        {
            var t=typeof(RegionPathFinder);
            return AccessTools.DeclaredMethod(t,method)?.GetMethodBody()?.GetILAsByteArray()?.Length==length &&
                ResidentGrid.Unmodified(t,method);
        }
        static bool Ready()
        {
            if(!ResidentWorld.Enabled || Config.worldLoading || CK3NativeEngine.IsActive ||
                Bench.bench_enabled || ResidentWorld.Registered<90000)return false;
            if(!supported.HasValue)
            {
                try
                {
                    supported=Plain("newWave",191) && Plain("addToNext",69) && Plain("startWave",56) &&
                        Plain("finalPath",237) && Plain("clearRegions",66) && Plain("getGlobalPath",240) &&
                        AccessTools.DeclaredMethod(typeof(MapRegion),"op_Equality")==null;
                }
                catch(Exception){supported=false;}
            }
            return supported.Value;
        }

        [HarmonyPatch(typeof(RegionPathFinder),"newWave")]
        static class Waves
        {
            [HarmonyPriority(Priority.Last)]
            static bool Prefix(RegionPathFinder __instance)
            {
                var f=__instance;
                if(f.currentWave!=0 || !Ready() || f._temp_regions_checked.Count!=1 ||
                    f._temp_regions_cur_wave.Count!=0 || f._temp_regions_next_wave.Count!=1 ||
                    f._temp_regions_next_wave[0]!=f._temp_regions_checked[0] ||
                    f.tileStart?.region==null || f.tileTarget?.region!=f._temp_regions_checked[0] ||
                    f.last_globalPath==null || f.last_globalPath.Count!=0)return true;
                var start=f.tileStart.region;
                bool hit=ResidentTrails.Expand(f._temp_regions_checked,f._temp_regions_cur_wave,
                    f._temp_regions_next_wave,start,f.last_globalPath,ref f.simplePath,out f.currentWave);
                Searches++;
                Visited+=f._temp_regions_checked.Count;
                if(hit)
                {
                    Reached++;
                    f.finalPath(start);
                }
                return false;
            }
        }

        static string Name(int a,int b)
        {
            return Ready()?ResidentTrails.Key(a,b):a+"_"+b;
        }

        [HarmonyPatch(typeof(RegionPathFinder),nameof(RegionPathFinder.getGlobalPath))]
        static class Names
        {
            [HarmonyPriority(Priority.Last)]
            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var body=new List<CodeInstruction>(instructions);
                var id=AccessTools.Field(typeof(MapRegion),"id");
                var region=AccessTools.Field(typeof(WorldTile),"region");
                var text=typeof(int).GetMethod("ToString",Type.EmptyTypes);
                var concat=typeof(string).GetMethod("Concat",new[]{typeof(string),typeof(string),typeof(string)});
                if(id?.FieldType!=typeof(int) || region?.FieldType!=typeof(MapRegion) || text==null || concat==null)return body;
                int n=body.FindIndex(v=>v.opcode==OpCodes.Ldstr && Equals(v.operand,"_"));
                if(n<4 || n+5>=body.Count || body[n-4].opcode!=OpCodes.Ldarg_1 || body[n+1].opcode!=OpCodes.Ldarg_2 ||
                    !body[n-3].LoadsField(region) || !body[n+2].LoadsField(region) ||
                    !body[n-2].LoadsField(id,true) || !body[n+3].LoadsField(id,true) ||
                    !body[n-1].Calls(text) || !body[n+4].Calls(text) || !body[n+5].Calls(concat))return body;
                for(int i=n-3;i<=n+5;i++)if(body[i].labels.Count!=0 || body[i].blocks.Count!=0)return body;
                body[n-2].opcode=body[n+3].opcode=OpCodes.Ldfld;
                body[n+5].operand=AccessTools.Method(typeof(ResidentJourney),nameof(Name));
                body.RemoveAt(n+4);
                body.RemoveRange(n-1,2);
                return body;
            }
        }
    }
}
