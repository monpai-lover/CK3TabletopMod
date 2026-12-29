using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;

namespace CK3TabletopMod
{
    [HarmonyPatch(typeof(BuildingManager),"canBuildFrom")]
    internal static class ResidentDocks
    {
        static bool Possible(WorldTile tile,BuildingAsset asset,BuildPlacingType type)
        {
            return type!=BuildPlacingType.New || !ResidentWorld.Enabled ||
                Config.worldLoading || CK3NativeEngine.IsActive || asset.flora ||
                ResidentCoast.Possible(World.world,tile,asset.fundament);
        }

        // Only cut off impossible footprints, after the native city/biome
        // validation and random draw. Keep load, flora and non-dock paths.
        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions,ILGenerator generator)
        {
            var random = AccessTools.Method(typeof(Randy),nameof(Randy.randomChance),new[]{typeof(float)});
            var docks = AccessTools.Field(typeof(BuildingAsset),nameof(BuildingAsset.docks));
            var code = new List<CodeInstruction>(instructions);
            int draw = code.FindIndex(i=>i.Calls(random));
            if (draw<0 || draw+2>=code.Count || code.FindLastIndex(i=>i.Calls(random))!=draw || docks==null)
                return code;
            // Release builds lower "New && randomChance" to a branch
            // over ldc.i4.0. Both paths converge on the same local.
            int result = draw+1;
            if ((code[result].opcode == OpCodes.Br || code[result].opcode == OpCodes.Br_S)
                && result+3 < code.Count && code[result+1].opcode == OpCodes.Ldc_I4_0 &&
                code[result].operand is Label join && code[result+2].labels.Contains(join))
                result += 2;
            var store = code[result].opcode;
            if (store!=OpCodes.Stloc && store!=OpCodes.Stloc_S && store!=OpCodes.Stloc_0 &&
                store!=OpCodes.Stloc_1 && store!=OpCodes.Stloc_2 && store!=OpCodes.Stloc_3)
                return code;
            Label onward=generator.DefineLabel();
            code[result+1].labels.Add(onward);
            code.InsertRange(result+1,new[]
            {
                new CodeInstruction(OpCodes.Ldarg_2),
                new CodeInstruction(OpCodes.Ldfld,docks),
                new CodeInstruction(OpCodes.Brfalse,onward),
                new CodeInstruction(OpCodes.Ldarg_1),
                new CodeInstruction(OpCodes.Ldarg_2),
                new CodeInstruction(OpCodes.Ldarg_S,(byte)4),
                new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(ResidentDocks),nameof(Possible))),
                new CodeInstruction(OpCodes.Brtrue,onward),
                new CodeInstruction(OpCodes.Ldc_I4_0),
                new CodeInstruction(OpCodes.Ret)
            });
            return code;
        }
    }
}
