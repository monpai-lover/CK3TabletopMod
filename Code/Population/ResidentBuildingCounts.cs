using System.Collections.Generic;
using HarmonyLib;

namespace CK3TabletopMod
{
    // MapStats.recalcCounters walks all buildings every 0.1 seconds. Track
    // changes to the same two categories, including ownership and upgrades.
    // The actor counters still follow the normal panel refresh interval.
    internal static class ResidentBuildingCounts
    {
        static readonly Dictionary<Building,byte> category = new Dictionary<Building,byte>();
        static readonly HashSet<Building> changed = new HashSet<Building>();
        static int houses, vegetation;
        static bool initialized;

        internal static void Clear()
        {
            initialized = false;
            category.Clear();
            changed.Clear();
            houses = vegetation = 0;
        }

        static void Record(Building b, bool remove = false)
        {
            byte prior;
            category.TryGetValue(b, out prior);
            int next = remove ? 0 : b.isCiv() ? 1 : b.asset != null && b.asset.is_vegetation ? 2 : 0;
            if (remove) category.Remove(b);
            else category[b] = (byte)next;
            if (prior == next) return;
            if (prior == 1) houses--;
            if (prior == 2) vegetation--;
            if (next == 1) houses++;
            if (next == 2) vegetation++;
        }

        [HarmonyPatch(typeof(Building), "setTemplate")]
        internal static class SetAsset
        {
            static void Postfix(Building __instance)
            {
                if (initialized) changed.Add(__instance);
            }
        }

        [HarmonyPatch(typeof(Building), nameof(Building.setOwnershipState))]
        internal static class Ownership
        {
            static void Postfix(Building __instance)
            {
                if (initialized) changed.Add(__instance);
            }
        }

        [HarmonyPatch(typeof(BuildingManager), "destroyObject")]
        internal static class Destroy
        {
            static void Prefix(Building pBuilding)
            {
                ResidentWildBuildings.Mark(pBuilding);
                if (initialized) changed.Add(pBuilding);
            }
        }

        [HarmonyPatch(typeof(MapStats), "recalcCounters")]
        internal static class Counters
        {
            static bool Prefix(MapStats __instance)
            {
                if (!ResidentWorld.Enabled || Config.worldLoading || CK3NativeEngine.IsActive) return true;
                var w = World.world;
                // An object may have its template already but only be queued
                // for insertion. Count the same *committed* set as the game.
                // Asking for getSimpleList here would also rebuild a 36k+
                // element list after every change just to get its Count.
                var container = w.buildings._container;
                foreach (var b in changed) Record(b,!container.Contains(b,false));
                changed.Clear();
                if (!initialized || category.Count != container.Count)
                {
                    Clear();
                    var buildings = w.buildings.getSimpleList();
                    for (int i = 0; i < buildings.Count; i++) Record(buildings[i]);
                    initialized = true;
                }
                foreach (var b in container._to_add) changed.Add(b);
                foreach (var b in container._to_remove) changed.Add(b);
                __instance.current_houses = houses;
                __instance.current_vegetation = vegetation;
                int plague = 0, infected = 0, mobs = 0;
                var active = w.units.getSimpleList();
                for (int i = 0; i < active.Count; i++)
                {
                    var a = active[i];
                    bool sick = a.isSick();
                    if (sick) infected++;
                    // calculateIsSick includes plague. Only a dirty actor can
                    // have acquired it since that value was calculated.
                    if ((sick || a.isStatsDirty()) && a.hasTrait("plague")) plague++;
                    if (a.asset.count_as_unit && !a.isSapient()) mobs++;
                }
                __instance.current_infected_plague = plague;
                __instance.current_infected = infected;
                __instance.current_mobs = mobs;
                return false;
            }
        }
    }
}
