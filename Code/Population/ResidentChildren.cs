using System.Collections.Generic;
using HarmonyLib;

namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        // Actors normally count their own living children. A child can be
        // loaded before its parents, can live in another city, and can cross
        // the LOD boundary independently. Count both real parent IDs.
        static readonly Dictionary<long,int> residentChildren = new Dictionary<long,int>();
        static bool childrenLinked;

        static void LinkChildren()
        {
            if (childrenLinked) return;
            var units = World.world.units;
            foreach (var a in units.dict.Values)
            {
                if (a.data == null || !a.isAlive()) continue;
                int added = CountOf(residentChildren,a.id);
                if (added > 0) a._current_children += added;
            }
            childrenLinked = true;
        }

        static void ChildChanged(long parent, int delta)
        {
            if (parent < 0) return;
            Change(residentChildren,parent,delta);
            if (!childrenLinked) return;
            var a = World.world.units.get(parent);
            if (a == null || !a.isAlive()) return;
            // The native child joins/leaves its parents during load/retire.
            // This mirrors the resident half, including death and birth.
            if (delta > 0) a.increaseChildren();
            else a.decreaseChildren();
        }

        static void BindChildren(Actor parent)
        {
            int count = CountOf(residentChildren,parent.id);
            foreach (var a in World.world.units.dict.Values)
            {
                if (!a.isAlive() || a.data == null || a == parent) continue;
                if (a.data.parent_id_1 == parent.id) count++;
                if (a.data.parent_id_2 == parent.id) count++;
            }
            parent._current_children = count;
        }

        [HarmonyPatch(typeof(Subspecies),nameof(Subspecies.hasReachedPopulationLimit))]
        internal static class SpeciesQuota
        {
            static void Postfix(Subspecies __instance, ref bool __result)
            {
                if (__result || !Enabled || __instance.data == null || Config.worldLoading) return;
                int limit = (int)__instance.base_stats_meta["limit_population"];
                if (limit > 0 && __instance.countUnits()+CountOf(species,__instance.id) >= limit) __result = true;
            }
        }
    }
}
