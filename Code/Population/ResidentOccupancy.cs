using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;

namespace CK3TabletopMod
{
    // City control and diplomacy still run on the simulation thread, in
    // native order. The tile writer only accesses the isolated occupancy
    // lists during this same join. No tile can have more than one writer.
    [HarmonyPatch(typeof(SimObjectsZones),"addUnit")]
    internal static class ResidentOccupancy
    {
        [ThreadStatic] internal static bool Separate;
        static bool matched;
        static bool? supported;
        internal static void Reset() { supported=null; Separate=false; }

        static bool Plain(Type owner,string name)
        {
            var method=AccessTools.Method(owner,name);
            return method!=null && (Harmony.GetPatchInfo(method)?.Owners.Count??0)==0;
        }

        internal static bool Available()
        {
            if(!matched) return false;
            if(!supported.HasValue)
            {
                bool capture=true;
                foreach(var method in AccessTools.GetDeclaredMethods(typeof(City)))
                    if(method.Name=="addCapturePoints" && (Harmony.GetPatchInfo(method)?.Owners.Count??0)!=0)
                        capture=false;
                supported=capture && ResidentGrid.Unmodified(typeof(SimObjectsZones),"addUnit") &&
                    Plain(typeof(WorldTile),"get_zone_city") && Plain(typeof(WorldTile),"hasUnits") &&
                    Plain(typeof(WorldTile),"addUnit") && Plain(typeof(Actor),"isInsideSomething") &&
                    Plain(typeof(BaseSimObject),"isKingdomCiv") && Plain(typeof(City),"updateConquest") &&
                    Plain(typeof(Kingdom),"isEnemy") && Plain(typeof(Kingdom),"isMobs") &&
                    Plain(typeof(Kingdom),"isCiv");
            }
            return supported.Value;
        }

        // Match just the enqueue and insertion. Skip them on the owner only
        // when Fill owns them. Keep every instruction after the insertion,
        // including all capture, danger, and enemy-cache side effects.
        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> source,ILGenerator generator)
        {
            matched=false;
            var code=new List<CodeInstruction>(source);
            if(code.Count<12 || code[0].opcode!=OpCodes.Ldarg_2 ||
                !code[1].Calls(AccessTools.Method(typeof(WorldTile),"hasUnits")) ||
                (code[2].opcode!=OpCodes.Brtrue_S && code[2].opcode!=OpCodes.Brtrue) ||
                !(code[2].operand is Label occupied) || !code[7].labels.Contains(occupied) ||
                code[3].opcode!=OpCodes.Ldarg_0 ||
                !code[4].LoadsField(AccessTools.Field(typeof(SimObjectsZones),"_to_clear_tiles")) ||
                code[5].opcode!=OpCodes.Ldarg_2 ||
                !code[6].Calls(AccessTools.Method(typeof(List<WorldTile>),"Add")) ||
                code[7].opcode!=OpCodes.Ldarg_2 || code[8].opcode!=OpCodes.Ldarg_1 ||
                !code[9].Calls(AccessTools.Method(typeof(WorldTile),"addUnit")) ||
                code[10].opcode!=OpCodes.Ldarg_2 ||
                !code[11].LoadsField(AccessTools.Field(typeof(WorldTile),"zone"))) return code;
            var simulation=generator.DefineLabel();
            code[10].labels.Add(simulation);
            code.Insert(0,new CodeInstruction(OpCodes.Brtrue,simulation));
            code.Insert(0,new CodeInstruction(OpCodes.Ldsfld,AccessTools.Field(typeof(ResidentOccupancy),nameof(Separate))));
            matched=true;
            return code;
        }
    }
}
