using System.Collections.Generic;
using HarmonyLib;

namespace CK3TabletopMod
{
    // The wild kingdom list includes every tree and crop. One new plant
    // normally clears and re-inserts all of them. Keep its existing per-realm
    // lists, updating only buildings that switched owners, appeared or died.
    internal static class ResidentWildBuildings
    {
        struct Slot
        {
            internal Kingdom Owner;
            internal int Index;
        }

        static readonly Dictionary<Building,Slot> slots = new Dictionary<Building,Slot>();
        static readonly HashSet<Building> changed = new HashSet<Building>();
        static bool ready;

        internal static void Clear()
        {
            slots.Clear();
            changed.Clear();
            ready = false;
        }

        internal static void Mark(Building b)
        {
            if (!ResidentWorld.Enabled || Config.worldLoading) return;
            // The native kill/dispose path does not call setKingdom. Flush
            // the removal before the pooled Building can be reused.
            if (ready) changed.Add(b);
            World.world.kingdoms_wild.setDirtyBuildings();
        }

        [HarmonyPatch(typeof(Building), nameof(Building.setKingdom))]
        internal static class OwnerChanged
        {
            static void Prefix(Building __instance, Kingdom pKingdom)
            {
                if (__instance.kingdom != pKingdom) Mark(__instance);
            }
        }

        [HarmonyPatch(typeof(Building), "kill")]
        internal static class Killed
        {
            static void Prefix(Building __instance) { Mark(__instance); }
        }

        static bool Apply(Building b)
        {
            Kingdom owner = b.data != null && b.isAlive() && b.kingdom != null && b.kingdom.wild ? b.kingdom : null;
            Slot slot;
            if (slots.TryGetValue(b,out slot))
            {
                var list = slot.Owner.buildings;
                if (slot.Index >= list.Count || list[slot.Index] != b) return false;
                if (owner == slot.Owner) return true;
                int last = list.Count - 1;
                var moved = list[last];
                list[slot.Index] = moved;
                slots[moved] = slot;
                list.RemoveAt(last);
                slots.Remove(b);
            }
            if (owner != null)
            {
                slots[b] = new Slot { Owner = owner, Index = owner.buildings.Count };
                owner.listBuilding(b);
            }
            return true;
        }

        [HarmonyPatch(typeof(WildKingdomsManager), "updateDirtyBuildings")]
        internal static class Update
        {
            static bool Prefix()
            {
                if (!ResidentWorld.Enabled || Config.worldLoading || CK3NativeEngine.IsActive)
                {
                    if (ready) Clear();
                    return true;
                }
                if (!ready || changed.Count > 2048)
                {
                    Clear();
                    return true;
                }
                bool ok = true;
                foreach (var b in changed)
                    if (!Apply(b)) { ok = false; break; }
                if (!ok) { Clear(); return true; }
                changed.Clear();
                return false;
            }

            static void Postfix(WildKingdomsManager __instance)
            {
                if (ready || !ResidentWorld.Enabled || Config.worldLoading || CK3NativeEngine.IsActive) return;
                foreach (var kingdom in __instance)
                {
                    var list = kingdom.buildings;
                    for (int i = 0; i < list.Count; i++)
                        slots[list[i]] = new Slot { Owner = kingdom, Index = i };
                }
                ready = true;
            }
        }
    }
}
