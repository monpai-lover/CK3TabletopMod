using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace CK3TabletopMod
{
    internal static class ResidentActorStats
    {
        [ThreadStatic] static BaseStats multiplying;
        internal static bool Compatible { get; private set; }

        internal static void Begin()
        {
            const BindingFlags fields=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
            var t=typeof(BaseStatsContainer);
            Compatible=t.GetFields(fields).Length==2 && t.GetField("id",fields)?.FieldType==typeof(string) &&
                t.GetField("value",fields)?.FieldType==typeof(float) &&
                ResidentGrid.Unmodified(typeof(Actor),"updateStats") &&
                ResidentGrid.Unmodified(typeof(BaseStats),"set") &&
                ResidentGrid.Unmodified(typeof(BaseStats),"clear") &&
                ResidentGrid.Unmodified(typeof(BaseStats),"getList") &&
                ResidentGrid.Unmodified(typeof(BaseStats),"getContainer") &&
                ResidentGrid.Unmodified(typeof(BaseStats),"checkMultipliers");
        }

        internal static void Reset(BaseStats stats)
        {
            ResidentStatRows.Reset(stats,Compatible && ResidentQueries.Ready && !Bench.bench_enabled &&
                stats.GetType()==typeof(BaseStats));
        }

        // The game's multiplier routine reads a row for adjustment and
        // never exports its reference. Treat all other readers as external.
        internal static void Multiply(BaseStats stats)
        {
            var prior=multiplying;
            multiplying=stats;
            try { stats.checkMultipliers(); }
            finally { multiplying=prior; }
        }

        [HarmonyPatch(typeof(BaseStats),"getContainer")]
        internal static class ObservedStat
        {
            static void Postfix(BaseStats __instance, BaseStatsContainer __result)
            {
                if (__result!=null && __instance!=multiplying) ResidentStatRows.Publish(__instance);
            }
        }

        [HarmonyPatch(typeof(BaseStats),"getList")]
        internal static class ObservedList
        {
            static void Postfix(BaseStats __instance) { ResidentStatRows.Publish(__instance); }
        }

        [HarmonyPatch(typeof(Actor),"updateStats")]
        internal static class Rebuild
        {
            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> source)
            {
                var clear=AccessTools.Method(typeof(BaseStats),"clear");
                var apply=AccessTools.Method(typeof(BaseStats),"checkMultipliers");
                var reset=AccessTools.Method(typeof(ResidentActorStats),nameof(Reset));
                var multiply=AccessTools.Method(typeof(ResidentActorStats),nameof(Multiply));
                foreach (var op in source)
                {
                    if (op.Calls(clear)) { op.opcode=OpCodes.Call; op.operand=reset; }
                    else if (op.Calls(apply)) { op.opcode=OpCodes.Call; op.operand=multiply; }
                    yield return op;
                }
            }

            static void Finalizer() { ResidentStatRows.Finish(); }
        }

        [HarmonyPatch(typeof(BaseStats),"set",new[] { typeof(string),typeof(float) })]
        internal static class Row
        {
            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> source)
            {
                var code=new List<CodeInstruction>(source);
                var ctor=AccessTools.Constructor(typeof(BaseStatsContainer));
                var value=AccessTools.Field(typeof(BaseStatsContainer),"value");
                int i=code.FindIndex(op=>op.opcode==OpCodes.Newobj && Equals(op.operand,ctor));
                if (i<0 || i+4>=code.Count || !code[i+4].StoresField(value) ||
                    code[i].blocks.Count!=0 || i!=code.FindLastIndex(op=>op.opcode==OpCodes.Newobj &&
                        Equals(op.operand,ctor))) return code;
                var load=new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(code[i]);
                code[i].opcode=OpCodes.Call;
                code[i].operand=AccessTools.Method(typeof(ResidentStatRows),nameof(ResidentStatRows.Create));
                code.Insert(i,new CodeInstruction(OpCodes.Ldarg_1));
                code.Insert(i,load);
                return code;
            }
        }
    }
}
