using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;

namespace CK3TabletopMod
{
    // Keep the native dirty check, side effects, lists and building order.
    // Only narrow the first search, never the game's loop that applies it.
    internal static class ResidentDirtyZones
    {
        static readonly ResidentZoneOrder index = new ResidentZoneOrder();

        internal static readonly ResidentClaims Claims = new ResidentClaims();

        [HarmonyPatch(typeof(TileZone),nameof(TileZone.setCity))]
        internal static class Claimed
        {
            static void Postfix(TileZone __instance) { Claims.Update(__instance); }
        }

        [HarmonyPatch(typeof(TileZone),nameof(TileZone.clear))]
        internal static class Vacated
        {
            static void Postfix(TileZone __instance) { Claims.Update(__instance); }
        }

        internal static void Clear()
        {
            Claims.Clear();
            lock (index) index.Clear();
        }

        [HarmonyPatch(typeof(TileZone),nameof(TileZone.setDirty))]
        internal static class Change
        {
            static void Postfix(TileZone __instance,bool pValue)
            {
                if (!pValue || !ResidentWorld.Enabled) return;
                lock (index) index.Mark(__instance);
            }
        }

        internal static List<TileZone> Candidates(ZoneCalculator source)
        {
            var zones = source.zones;
            if (!ResidentWorld.Enabled || Config.worldLoading || CK3NativeEngine.IsActive || Bench.bench_enabled)
            {
                Clear();
                return zones;
            }
            lock (index) return index.Take(zones);
        }

        [HarmonyPatch(typeof(BuildingZonesSystem),nameof(BuildingZonesSystem.update))]
        internal static class Rebuild
        {
            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var field = AccessTools.Field(typeof(ZoneCalculator),nameof(ZoneCalculator.zones));
                var code = new List<CodeInstruction>(instructions);
                // Unknown implementations continue to receive the whole list.
                if (field == null || field.FieldType != typeof(List<TileZone>)) return code;
                int site = -1;
                for (int i=0; i<code.Count; i++)
                {
                    if (code[i].opcode != OpCodes.Ldfld || !Equals(code[i].operand,field)) continue;
                    if (site != -1) return code;
                    site = i;
                }
                if (site != -1)
                {
                    code[site].opcode = OpCodes.Call;
                    code[site].operand = AccessTools.Method(typeof(ResidentDirtyZones),nameof(Candidates));
                }
                return code;
            }
        }
    }
}
