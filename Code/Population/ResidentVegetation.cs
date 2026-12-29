using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace CK3TabletopMod
{
    // The native wheat component only accumulates time until its next
    // sprite level. Keep all consequential calls on the crossing tick.
    [HarmonyPatch(typeof(BatchBuildings), "updateComponents")]
    internal static class ResidentVegetation
    {
        sealed class Timed
        {
            struct Slot
            {
                internal Building Plant;
                internal long Id;
                internal double Since, Due;
            }
            readonly List<Slot> slots = new List<Slot>();
            Dictionary<long,Slot> displaced;
            int cursor;
            double elapsed, next = double.PositiveInfinity;

            // Most changes to a batch append one plant or replace a single
            // slot. Preserve accrued time on survivors, with an ID check for
            // pooled objects and a lazy lookup for the reordered suffix.
            internal void Add(Building plant)
            {
                long id = plant.id;
                if (cursor < slots.Count)
                {
                    var prior = slots[cursor];
                    if (prior.Plant == plant && prior.Id == id) { cursor++; return; }
                    if (displaced == null) displaced = new Dictionary<long,Slot>();
                    if (displaced.Count == 0)
                        for (int i=cursor; i<slots.Count; i++) displaced[slots[i].Id] = slots[i];
                }
                Slot row;
                if (displaced == null || !displaced.TryGetValue(id,out row) || row.Plant != plant)
                {
                    row = new Slot { Plant=plant, Id=id, Since=elapsed };
                    row.Due = Schedule(plant);
                }
                if (cursor == slots.Count) slots.Add(row);
                else slots[cursor] = row;
                cursor++;
            }

            internal void Commit()
            {
                if (cursor < slots.Count) slots.RemoveRange(cursor,slots.Count-cursor);
                cursor = 0;
                if (displaced != null && displaced.Count != 0) displaced.Clear();
            }

            double Schedule(Building plant)
            {
                var wheat = plant.component_wheat;
                if (wheat == null || plant.data == null || wheat.isMaxLevel()) return double.PositiveInfinity;
                float threshold = plant.asset.growth_time * (wheat.getCurrentLevel()+1);
                double when = elapsed + (threshold-plant.data.grow_time);
                if (when < next) next = when;
                return when;
            }

            internal void Tick(float dt, bool refresh)
            {
                if (slots.Count == 0) return;
                elapsed += dt;
                if (!refresh && elapsed+0.00001 < next) return;
                Flush(null,refresh);
            }

            internal void Flush(BatchBuildings saving, bool all = true)
            {
                next = double.PositiveInfinity;
                for (int i=0; i<slots.Count; i++)
                {
                    var row = slots[i];
                    // A staggered field can have one threshold every tick.
                    // Leave the other crops' elapsed times on their own slots.
                    if (!all && elapsed+0.00001 < row.Due)
                    {
                        if (row.Due < next) next = row.Due;
                        continue;
                    }
                    var b = row.Plant;
                    float dt = (float)(elapsed-row.Since);
                    row.Since = elapsed;
                    row.Due = double.PositiveInfinity;
                    if (b.data != null && b.id == row.Id && b.isUsable() &&
                        (saving == null || (b.batch == saving && saving.c_components.Contains(b,true))))
                    {
                        if (dt > 0) b.updateComponents(dt);
                        row.Due = Schedule(b);
                    }
                    slots[i] = row;
                }
            }
        }

        sealed class Batch
        {
            internal readonly List<Building> Regular = new List<Building>();
            internal readonly Timed Crops = new Timed();
            internal int Count;
        }

        static readonly Dictionary<BatchBuildings,Batch> batches = new Dictionary<BatchBuildings,Batch>();
        internal static void Clear() { batches.Clear(); }

        static void Advance(List<Building> list, float elapsed)
        {
            for (int i = 0; i < list.Count; i++)
            {
                var plant = list[i];
                if (plant.isUsable()) plant.updateComponents(elapsed);
            }
        }

        internal static void Flush()
        {
            foreach (var entry in batches) entry.Value.Crops.Flush(entry.Key);
        }

        static bool Prefix(BatchBuildings __instance)
        {
            if (!ResidentWorld.Enabled || Config.worldLoading || CK3NativeEngine.IsActive) return true;
            var container = __instance.c_components;
            bool stale = container._dirty_array || container.isDirtyContainer();
            if (World.world.isPaused()) return false;
            if (!__instance.check(container))
            {
                if (stale) batches.Remove(__instance);
                return false;
            }
            if (!batches.TryGetValue(__instance,out var batch))
            {
                batches.Add(__instance,batch = new Batch());
                stale = true;
            }
            if (stale || batch.Count != __instance._count)
            {
                batch.Regular.Clear();
                batch.Count = __instance._count;
                for (int i = 0; i < batch.Count; i++)
                {
                    var b = __instance._array[i];
                    var components = b.components_list;
                    if (components.Count == 1 && components[0].GetType() == typeof(Wheat) && b.component_wheat != null)
                        batch.Crops.Add(b);
                    else batch.Regular.Add(b);
                }
                batch.Crops.Commit();
            }
            float dt = __instance._elapsed;
            Advance(batch.Regular,dt);
            batch.Crops.Tick(dt,((Time.frameCount+__instance.batch_id)&31) == 0);
            return false;
        }
    }
}
