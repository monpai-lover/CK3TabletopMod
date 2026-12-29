using System.Collections.Generic;
using HarmonyLib;

namespace CK3TabletopMod
{
    internal static class ResidentPatches
    {
        [HarmonyPatch(typeof(MapBox), nameof(MapBox.clearWorld))]
        internal static class Clear
        {
            static void Prefix() { ResidentWorld.Clear(); }
        }

        [HarmonyPatch(typeof(ActorManager), nameof(ActorManager.loadFromSave))]
        internal static class Load
        {
            static void Prefix(List<ActorData> pList) { ResidentWorld.Load(pList); }
        }

        [HarmonyPatch(typeof(SavedMap), nameof(SavedMap.create))]
        internal static class Save
        {
            static void Prefix() { ResidentWorld.BeforeSaving(); }
            static void Postfix(SavedMap __instance) { ResidentWorld.Save(__instance); }
        }

        [HarmonyPatch(typeof(MapBox), nameof(MapBox.getCivWorldPopulation))]
        internal static class Population
        {
            static void Postfix(ref int __result) { __result += ResidentWorld.Registered + ResidentWorld.Pending(); }
        }

        [HarmonyPatch(typeof(City), nameof(City.getPopulationPeople))]
        internal static class People
        {
            static void Postfix(City __instance, ref int __result)
            {
                if (!ResidentWorld.Enabled) return;
                var t = ResidentWorld.Get(__instance);
                if (t != null) __result += t.Count + ResidentWorld.Pending(__instance);
            }
        }

        [HarmonyPatch(typeof(City), nameof(City.countPopulationChildren))]
        internal static class Children
        {
            static void Postfix(City __instance, ref int __result)
            {
                if (!ResidentWorld.Enabled) return;
                var t = ResidentWorld.Get(__instance);
                if (t != null) __result += t.Children;
            }
        }

        [HarmonyPatch(typeof(City), "updateCityStatus")]
        internal static class Demographics
        {
            static void Postfix(City __instance)
            {
                if (!ResidentWorld.Enabled) return;
                var t = ResidentWorld.Get(__instance);
                if (t == null) return;
                var s = __instance.status;
                s.males += t.Males;
                s.females += t.Count - t.Males;
                s.hungry += t.Hungry;
                s.housed += t.Housed;
                s.homeless += t.Count - t.Housed;
            }
        }

        [HarmonyPatch(typeof(City), "setKingdom")]
        internal static class Transfer
        {
            static void Postfix(City __instance)
            {
                if (ResidentWorld.Enabled) ResidentWorld.Transfer(__instance);
            }
        }

        [HarmonyPatch(typeof(Kingdom), nameof(Kingdom.getPopulationPeople))]
        internal static class Realm
        {
            // The native boat path tries to sum city populations and then falls
            // back to the actor list. Count native members directly to avoid
            // accounting for the same city twice when a list update is pending.
            static bool Prefix(Kingdom __instance, ref int __result)
            {
                if (!ResidentWorld.Enabled) return true;
                int extra = ResidentWorld.RealmPopulation(__instance) + ResidentWorld.Pending(null, __instance);
                if (extra == 0) return true;
                var actors = __instance.units;
                int n = actors.Count;
                if (__instance._has_boats)
                    for (int i = 0; i < actors.Count; i++)
                        if (actors[i].asset.is_boat) n--;
                __result = n + extra;
                return false;
            }
        }

        [HarmonyPatch(typeof(Building), nameof(Building.countResidents))]
        internal static class Housing
        {
            static void Postfix(Building __instance, ref int __result)
            {
                if (ResidentWorld.Enabled) __result += ResidentWorld.InHouse(__instance);
            }
        }

        [HarmonyPatch(typeof(Item), nameof(Item.isReadyForRemoval))]
        internal static class Equipment
        {
            static bool Prefix(Item __instance, ref bool __result)
            {
                if (!ResidentWorld.Enabled || !ResidentWorld.HasItem(__instance.id)) return true;
                __result = false;
                return false;
            }
        }

        [HarmonyPatch(typeof(FamilyManager), "updateDirtyUnits")]
        internal static class FamilyMembers
        {
            static void Postfix() { if (ResidentWorld.Enabled) ResidentFamilies.Preserve(); }
        }

        [HarmonyPatch(typeof(CultureManager), "updateDirtyUnits")]
        internal static class CultureMembers
        {
            static void Postfix() { if (ResidentWorld.Enabled) ResidentWorld.KeepCultures(); }
        }

        [HarmonyPatch(typeof(SubspeciesManager), "updateDirtyUnits")]
        internal static class SpeciesMembers
        {
            static void Postfix() { if (ResidentWorld.Enabled) ResidentWorld.KeepSpecies(); }
        }

        [HarmonyPatch(typeof(LanguageManager), "updateDirtyUnits")]
        internal static class LanguageMembers
        {
            static void Postfix() { if (ResidentWorld.Enabled) ResidentWorld.KeepLanguages(); }
        }

        [HarmonyPatch(typeof(ReligionManager), "updateDirtyUnits")]
        internal static class ReligionMembers
        {
            static void Postfix() { if (ResidentWorld.Enabled) ResidentWorld.KeepReligions(); }
        }
    }
}
