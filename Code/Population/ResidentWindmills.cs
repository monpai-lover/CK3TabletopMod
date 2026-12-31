using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace CK3TabletopMod
{
    // Specialize just the array iteration in the game's checkZone. The
    // city test, exact distance guard and every collection update stay in
    // the native method, with no filtered copies or scans of the world.
    [HarmonyPatch(typeof(CityBehCheckFarms),"checkZone")]
    internal static class ResidentWindmills
    {
        internal static int Scans,Skipped,Full;
        static bool? allowed;
        internal static void Reset(){Scans=Skipped=Full=0;allowed=null;}

        static bool Compatible()
        {
            if(!allowed.HasValue)
                allowed=ResidentGrid.Unmodified(typeof(ZoneCalculator),"fillZone") &&
                    ResidentGrid.Unmodified(typeof(TileZone),"addTile") &&
                    ResidentGrid.Unmodified(typeof(CityBehCheckFarms),"checkZone") &&
                    ResidentGrid.Unmodified(typeof(Toolbox),nameof(Toolbox.SquaredDistTile));
            return allowed.Value;
        }

        static byte[] Select(TileZone zone,Building mill)
        {
            if(!ResidentWorld.Enabled || CK3NativeEngine.IsActive || Config.worldLoading ||
                Bench.bench_enabled || ResidentWorld.Registered<90000 ||
                MapBox.width>32000 || MapBox.height>32000 || ((MapBox.width|MapBox.height)&7)!=0 ||
                mill?.current_tile==null || !Compatible())return null;
            var center=mill.current_tile;
            var indices=ResidentAcres.Near(zone,center.x,center.y);
            if(indices==null)Full++;
            else {Scans++;Skipped+=zone.tiles.Length-indices.Length;}
            return indices;
        }

        [HarmonyPriority(Priority.Last)]
        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> input,ILGenerator generator)
        {
            var v=new List<CodeInstruction>(input);
            var tiles=AccessTools.Field(typeof(TileZone),"tiles");
            var within=AccessTools.Method(typeof(Toolbox),nameof(Toolbox.SquaredDistTile),new[]{typeof(WorldTile),typeof(WorldTile)});
            if(v.Count<28 || tiles==null || within==null || !v[6].LoadsField(tiles) ||
                v[7].opcode!=OpCodes.Stloc_0 || v[8].opcode!=OpCodes.Ldloc_0 ||
                v[9].opcode!=OpCodes.Ldlen || v[10].opcode!=OpCodes.Conv_I4 ||
                v[15].opcode!=OpCodes.Ldloc_0 || v[16].opcode!=OpCodes.Ldloc_2 ||
                v[17].opcode!=OpCodes.Ldelem_Ref || !v[22].Calls(within) ||
                v[24].opcode!=OpCodes.Ldc_R4 || !Equals(v[24].operand,81f) ||
                v.FindLastIndex(c=>c.opcode==OpCodes.Ldelem_Ref)!=17)return v;
            for(int i=7;i<=17;i++)if((i!=15 && v[i].labels.Count!=0) || v[i].blocks.Count!=0)return v;
            var set=generator.DeclareLocal(typeof(byte[]));
            v.Insert(17,new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(ResidentAcres),nameof(ResidentAcres.At))));
            v.Insert(16,new CodeInstruction(OpCodes.Ldloc,set));
            v[9]=new CodeInstruction(OpCodes.Ldloc,set);
            v[10]=new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(ResidentAcres),nameof(ResidentAcres.Length)));
            v.InsertRange(8,new[]{
                new CodeInstruction(OpCodes.Ldarg_0),new CodeInstruction(OpCodes.Ldarg_1),
                new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(ResidentWindmills),nameof(Select))),
                new CodeInstruction(OpCodes.Stloc,set)});
            return v;
        }
    }
}
