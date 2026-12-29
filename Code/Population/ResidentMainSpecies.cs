using HarmonyLib;

namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        // During a siege or a handoff the last active citizen may leave while
        // the city still has a population. A positive head count then no longer
        // guarantees an entry at units[0]. Do not wake anyone for this query.
        [HarmonyPatch(typeof(City), nameof(City.getMainSubspecies))]
        internal static class MainSubspecies
        {
            static bool Prefix(City __instance, ref Subspecies __result)
            {
                if (!Enabled || __instance.units.Count != 0) return true;
                var town = Get(__instance);
                if (town == null || (town.Count == 0 && transfers.Count == 0)) return true;
                if (__instance.hasLeader())
                {
                    __result = __instance.leader.subspecies;
                    return false;
                }
                for (int i = 0; i < town.Count; ++i)
                {
                    var person = town.Members[i];
                    long id = person.Full != null ? person.Full.subspecies : person.Packed.Group.Subspecies;
                    __result = World.world.subspecies.get(id);
                    if (__result != null) return false;
                }
                for (int i = 0; i < transfers.Count; ++i)
                {
                    var f = transfers[i];
                    if (f.Town != town || !f.Incoming || f.Actor.data == null || f.Id != f.Actor.id) continue;
                    __result = f.Actor.subspecies;
                    if (__result != null) return false;
                }
                __result = null;
                return false;
            }
        }
    }
}
