using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;

namespace CK3TabletopMod
{
    // If the city disbands its last soldiers, the army's membership list
    // may not be reconciled until after the town is disposed. Sever the
    // reciprocal reference before the city clears its data or is recycled.
    [HarmonyPatch(typeof(City),nameof(City.Dispose))]
    internal static class ResidentArmyLinks
    {
        static void Prefix(City __instance)
        {
            if(!ResidentWorld.Enabled || Config.worldLoading || CK3NativeEngine.IsActive)return;
            var army=__instance.army;
            if(army?.data!=null && ReferenceEquals(army.getCity(),__instance))army.clearCity();
        }

        // A displaced army can outlive both its old capital and its realm.
        // Treat missing records exactly like absent references at the three
        // native reads, preserving the city's priority over the cached realm,
        // the captain, the base serializer and all other save callbacks.
        [HarmonyPatch(typeof(Army),nameof(Army.save))]
        internal static class Saving
        {
            static City Town(City city)
            {
                if(!ResidentWorld.Enabled || city==null || CK3NativeEngine.IsActive)return city;
                return city.data!=null && city.isAlive() ? city : null;
            }

            static Kingdom Realm(Kingdom kingdom)
            {
                if(!ResidentWorld.Enabled || kingdom==null || CK3NativeEngine.IsActive)return kingdom;
                return kingdom.data!=null && kingdom.isAlive() ? kingdom : null;
            }

            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var city=AccessTools.Field(typeof(Army),"_city");
                var current=AccessTools.Field(typeof(City),nameof(City.kingdom));
                var fallback=AccessTools.Field(typeof(Army),"_kingdom");
                var town=AccessTools.Method(typeof(Saving),nameof(Town));
                var realm=AccessTools.Method(typeof(Saving),nameof(Realm));
                foreach(var op in instructions)
                {
                    yield return op;
                    if(op.opcode!=OpCodes.Ldfld) continue;
                    if(Equals(op.operand,city))yield return new CodeInstruction(OpCodes.Call,town);
                    else if(Equals(op.operand,current) || Equals(op.operand,fallback))
                        yield return new CodeInstruction(OpCodes.Call,realm);
                }
            }
        }
    }
}
