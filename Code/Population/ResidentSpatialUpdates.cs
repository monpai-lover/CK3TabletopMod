using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace CK3TabletopMod
{
    // Keep the vanilla cadence for simulation and selection. Limit spatial
    // re-indexing to changed areas, and avoid uploads of fully hidden layers.
    internal static class ResidentSpatialUpdates
    {
        static readonly HashSet<City> dirty = new HashSet<City>();
        static readonly List<City> batch = new List<City>();
        static bool fullRefresh;
        static bool zonesHidden;

        internal static void Clear()
        {
            dirty.Clear();
            batch.Clear();
            ResidentBuildingCounts.Clear();
            ResidentDirtyZones.Clear();
            fullRefresh = zonesHidden = false;
            PanelIcons.Reset();
            ChangedActors.Reset();
            ResidentGrid.Reset();
            ResidentFlash.Reset();
            ClassifyActors.supported = null;
            ResidentSearch.Clear();
            ResidentErrands.Clear();
            ResidentQueries.Clear();
            ResidentLookout.Reset();
            ResidentWingSight.Reset();
            ResidentCitySteps.Clear();
            ResidentBuildingCosts.Clear();
            ResidentMuster.Clear();
            ResidentSeeder.Clear();
        }

        [HarmonyPatch(typeof(ActorManager),nameof(ActorManager.prepareForMetaChecks))]
        internal static class ClassifyActors
        {
            internal static bool? supported;
            static bool Prefix(ActorManager __instance)
            {
                if (!Active || Bench.bench_enabled || __instance != World.world.units) return true;
                if (!supported.HasValue)
                    supported = ResidentGrid.Unmodified(typeof(ActorManager),nameof(ActorManager.prepareForMetaChecks));
                if (!supported.Value) return true;
                ResidentMetaLists.Refresh(__instance);
                return false;
            }
        }

        internal static void SpreadInitialTimers()
        {
            ResidentGrid.PrepareSlots();
            ResidentQueries.Begin();
            ResidentSearch.Setup();
            ResidentLookout.Begin();
            ResidentWingSight.Begin();
            ResidentWorld.BeginFireQueries();
            ResidentShuffle.Setup();
            var cities = World.world.cities.list;
            for (int i = 0; i < cities.Count; i++)
            {
                var city = cities[i];
                float fraction = (float)i / cities.Count;
                if (city.timer_build == 0)
                    city.timer_build = ResidentWorld.Registered >= 100000 &&
                        !DebugConfig.isOn(DebugOption.CityFastUpgrades)
                        ? ResidentSpread.Town(i) : fraction * 1.5f;
                if (city.ai?._single_actions == null) continue;
                foreach (var task in city.ai._single_actions)
                    if (task.task.id == "check_loyalty" && task.timer > 0)
                        task.timer = ResidentWorld.Registered >= 100000 && task.interval == 2f && task.interval_random == 0f
                            ? ResidentSpread.Loyalty(i,task.timer) : task.timer * (.5f + .5f * fraction);
            }
            // Native vegetation batches all start at zero. Offset the first
            // sweep only, then let the game apply its own world-law intervals.
            var batches = World.world.buildings._job_manager._batches_active;
            for (int i = 0; i < batches.Count; i++)
            {
                var b = batches[i];
                float shift = ResidentWorld.Registered >= 100000
                    ? ResidentSpread.First(i) : (i % 40) * .025f;
                if (b._timer_spread_trees >= 0) b._timer_spread_trees += shift;
                if (b._timer_spread_plants >= 0) b._timer_spread_plants += shift;
                if (b._timer_spread_fungi >= 0) b._timer_spread_fungi += shift;
            }
        }

        static bool Active
        {
            get { return ResidentWorld.Enabled && !Config.worldLoading && !CK3NativeEngine.IsActive; }
        }

        static bool GroundCovered
        {
            get
            {
                var terrain = CK3Terrain3DRenderer.Instance;
                return Active && terrain != null && terrain.ShouldSuppressVanillaZoneLayer();
            }
        }

        // Coalesce only the automatic toolbar queries. Direct UI actions and
        // open windows still get immediate icon updates. Flush the last change
        // even if no further meta objects are created.
        [HarmonyPatch(typeof(MapBox), "checkAnyMetaAddedRemoved")]
        internal static class PanelIcons
        {
            static bool pending;
            static float next;
            internal static void Reset() { pending = false; next = 0; }

            static void Request()
            {
                if (Active && !ScrollWindow.isWindowActive()) pending = true;
                else { pending = false; SpriteSwitcher.checkAllStates(); }
            }

            static void Postfix()
            {
                if (!pending || Time.unscaledTime < next) return;
                pending = false;
                next = Time.unscaledTime + .10f;
                SpriteSwitcher.checkAllStates();
            }

            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var from = AccessTools.Method(typeof(SpriteSwitcher), "checkAllStates");
                var to = AccessTools.Method(typeof(PanelIcons), nameof(Request));
                foreach (var op in instructions)
                {
                    if (op.Calls(from)) op.operand = to;
                    yield return op;
                }
            }
        }

        [HarmonyPatch(typeof(ZoneCalculator), nameof(ZoneCalculator.draw))]
        internal static class ZoneTexture
        {
            static bool Prefix(ZoneCalculator __instance)
            {
                if (GroundCovered)
                {
                    zonesHidden = true;
                    return false;
                }
                if (zonesHidden) __instance.clearTimer();
                zonesHidden = false;
                return true;
            }
        }

        // Opening the save window forces a refresh, but autosave and direct
        // saves copy the cached texture without ever opening that window.
        [HarmonyPatch(typeof(PreviewHelper), nameof(PreviewHelper.convertMapToTexture))]
        internal static class SavePreview
        {
            static void Prefix()
            {
                if (Active && World.world.tiles_dirty.Count != 0)
                    World.world.redrawMiniMap(true);
            }
        }

        [HarmonyPatch(typeof(MapBox), nameof(MapBox.redrawMiniMap))]
        internal static class WorldTexture
        {
            static bool Prefix(bool pForce)
            {
                // Forced renders include previews and save thumbnails. Do not
                // consume dirty tiles here. The vanilla layer can catch up when
                // it becomes visible again.
                if (!pForce && GroundCovered && PaperMapRenderer.Instance != null &&
                    PaperMapRenderer.Instance.SmoothColorTex != null)
                {
                    return false;
                }
                return true;
            }
        }

        // Near the surface the native quality controller reactivates the
        // entire tile hierarchy, then CK3's postfix immediately deactivates it.
        // Suppress only that call while covered. Map initialization, explicit
        // restores and all other callers must still control the tilemap.
        [HarmonyPatch(typeof(QualityChanger), "update")]
        internal static class CoveredTiles
        {
            static void SetVisible(WorldTilemap tiles, bool value)
            {
                if (!value || !GroundCovered) tiles.enableTiles(value);
            }

            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var from = AccessTools.Method(typeof(WorldTilemap), "enableTiles");
                var to = AccessTools.Method(typeof(CoveredTiles), nameof(SetVisible));
                foreach (var op in instructions)
                {
                    if (op.Calls(from))
                    {
                        op.opcode = System.Reflection.Emit.OpCodes.Call;
                        op.operand = to;
                    }
                    yield return op;
                }
            }
        }

        [HarmonyPatch(typeof(WorldTilemap), "redrawTiles")]
        internal static class FlatTiles
        {
            static bool Prefix(bool pForceAll)
            {
                return pForceAll || !GroundCovered;
            }
        }

        [HarmonyPatch(typeof(CityManager), nameof(CityManager.setDirtyBuildings))]
        internal static class ChangedTown
        {
            static void Prefix(City pCity)
            {
                if (!ResidentWorld.Enabled) return;
                if (pCity == null || Config.worldLoading) fullRefresh = true;
                else dirty.Add(pCity);
            }
        }

        [HarmonyPatch(typeof(CityManager), "updateDirtyBuildings")]
        internal static class CityBuildings
        {
            static bool Prefix()
            {
                if (!Active || fullRefresh || dirty.Count == 0)
                {
                    dirty.Clear();
                    fullRefresh = false;
                    return true;
                }
                batch.Clear();
                batch.AddRange(dirty);
                dirty.Clear();
                for (int j = 0; j < batch.Count; j++)
                {
                    var city = batch[j];
                    if (city == null || city.data == null || !city.isAlive() || city.kingdom == null) continue;
                    city.clearBuildingList();
                    for (int i = 0; i < city.zones.Count; i++)
                        foreach (var building in city.zones[i].buildings_all)
                            if (building.asset.city_building && building.isUsable())
                            {
                                building.setKingdomCiv(city.kingdom);
                                city.listBuilding(building);
                            }
                }
                batch.Clear();
                return false;
            }
        }

        // Preserve an unchanged actor list, including its native order. A
        // kingdom change is significant even when the actor has not moved.
        // Tile occupancy, captures and danger zones still run at full cadence.
        [HarmonyPatch(typeof(SimObjectsZones), "checkUnits")]
        internal static class ChangedActors
        {
            sealed class Section
            {
                internal MapChunk Chunk;
                internal int Used;
                internal bool Listed;
                internal readonly List<long> Keys = new List<long>(2);
            }

            static Section[] byId;
            // A chunk and its lists always belong to the same lane. A
            // single-threaded pass uses both lanes in native source order.
            static readonly List<Section>[] active = {new List<Section>(), new List<Section>()};
            static readonly List<Actor>[] saved = {new List<Actor>(), new List<Actor>()};

            internal static void Reset()
            {
                byId = null;
                foreach (var sections in active) sections.Clear();
                foreach (var buffer in saved) buffer.Clear();
            }

            // This runs at the original chunk reset site, after tile clearing.
            internal static bool Prepare(SimObjectsZones zones, bool force)
            {
                if (!Active || force)
                {
                    if (byId != null) Reset();
                    return true;
                }
                var live=World.world.map_chunk_manager.chunks;
                int count = live.Length;
                if (byId == null || byId.Length != count)
                {
                    Reset();
                    byId = new Section[count];
                    return true;
                }
                foreach (var occupied in active)
                {
                    for (int i = 0; i < occupied.Count; i++)
                    {
                        var slot = occupied[i];
                        slot.Used = 0;
                        slot.Chunk._temp_tiles.Clear();
                        slot.Chunk._new_hashes.Clear();
                    }
                }
                // SimObjectsZones retains its finish-notification set across
                // some map switches. Only the current map owns the containers.
                // MapChunk.clearObjects(true) can set the flag directly, without
                // adding the chunk to that set. Match the game's live scan.
                for(int i=0;i<count;i++)
                {
                    var chunk=live[i];
                    if(chunk.buildings_dirty && !chunk.objects.isEmpty())chunk.clearObjects(false);
                }
                return false;
            }

            static void Truncate(Section slot)
            {
                // Reinsert only the prefix already seen in this pass. The
                // original container owns both the flat and per-realm lists.
                int keep = slot.Used;
                var chunk = slot.Chunk;
                var obj = chunk.objects;
                if (obj.units_all.Count > keep)
                {
                    var prefix = saved[chunk.id & 1];
                    for (int i = 0; i < keep; i++) prefix.Add(obj.units_all[i]);
                    chunk.clearObjects(false);
                    for (int i = 0; i < keep; i++) obj.addActor(prefix[i]);
                    prefix.Clear();
                }
                if (slot.Keys.Count > keep) slot.Keys.RemoveRange(keep,slot.Keys.Count - keep);
            }

            static bool Prefix(SimObjectsZones __instance)
            {
                if (!Active || byId == null) return true;
                Index(World.world.units.getSimpleList(),__instance);
                return false;
            }

            internal static bool Ready { get { return byId != null; } }

            internal static void Index(List<Actor> list, SimObjectsZones tiles)
            {
                IndexPart(list,tiles,-1);
            }

            internal static void IndexPart(List<Actor> list, SimObjectsZones tiles, int lane)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    var actor = list[i];
                    if (!actor.isAlive()) continue;
                    var tile = actor.current_tile;
                    if (tiles != null) tiles.addUnit(actor,tile);
                    var chunk = tile.chunk;
                    int part = chunk.id & 1;
                    if (lane >= 0 && lane != part) continue;
                    var slot = byId[chunk.id];
                    if (slot == null)
                        slot = byId[chunk.id] = new Section { Chunk = chunk };
                    if (!slot.Listed)
                    {
                        slot.Listed = true;
                        active[part].Add(slot);
                    }
                    int j = slot.Used;
                    var obj = chunk.objects;
                    long realm = actor.kingdom.id;
                    if (j >= obj.units_all.Count || obj.units_all[j] != actor ||
                        j >= slot.Keys.Count || slot.Keys[j] != realm)
                    {
                        Truncate(slot);
                        obj.addActor(actor);
                        slot.Keys.Add(realm);
                    }
                    slot.Used++;
                }
                if (lane != 1) Finish(active[0]);
                if (lane != 0) Finish(active[1]);
            }

            static void Finish(List<Section> occupied)
            {
                for (int i = occupied.Count - 1; i >= 0; i--)
                {
                    var slot = occupied[i];
                    if (slot.Used < slot.Keys.Count) Truncate(slot);
                    if (slot.Used != 0) continue;
                    slot.Listed = false;
                    occupied[i] = occupied[occupied.Count - 1];
                    occupied.RemoveAt(occupied.Count - 1);
                }
            }
        }

        // The native reset keeps the building affiliations when only actors
        // move. HashSet.UnionWith boxes an iterator for every such chunk.
        // Keep the original key order, including temporarily empty kingdoms.
        [HarmonyPatch(typeof(ChunkObjectContainer), nameof(ChunkObjectContainer.reset))]
        internal static class RealmKeys
        {
            static void Restore(HashSet<long> keys, IEnumerable<long> source)
            {
                var ids = source as List<long>;
                if (!Active || ids == null)
                {
                    keys.UnionWith(source);
                    return;
                }
                for (int i = 0; i < ids.Count; i++) keys.Add(ids[i]);
            }

            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var from = AccessTools.Method(typeof(HashSet<long>),nameof(HashSet<long>.UnionWith));
                var to = AccessTools.Method(typeof(RealmKeys),nameof(Restore));
                foreach (var op in instructions)
                {
                    if (op.Calls(from))
                    {
                        op.opcode = System.Reflection.Emit.OpCodes.Call;
                        op.operand = to;
                    }
                    yield return op;
                }
            }
        }

        [HarmonyPatch(typeof(SimObjectsZones), "clearChunkObjects")]
        internal static class ResetChangedBuildings
        {
            static bool Prefix(SimObjectsZones __instance, bool pForceClearBuildings)
            {
                return ChangedActors.Prepare(__instance,pForceClearBuildings);
            }
        }

        // Keep the index coherent while a populated register is handed
        // back to the engine. Never queue a chunk during a world reset.
        static bool TrackingBuildings
        {
            get { return (ResidentWorld.Enabled || ResidentWorld.Registered != 0) &&
                !Config.worldLoading && !CK3NativeEngine.IsActive; }
        }

        // Some vegetation (including harvested mushrooms) starts a removal
        // animation without changing BuildingState. isUsable() changes at
        // that point, before the eventual removal and its dirty notification.
        [HarmonyPatch(typeof(Building), "setAnimationState")]
        internal static class Removing
        {
            static void Postfix(Building __instance, BuildingAnimationState pState)
            {
                if (pState == BuildingAnimationState.OnRemove && TrackingBuildings && __instance.current_tile != null)
                    World.world.sim_object_zones.setBuildingsDirty(__instance.chunk);
            }
        }

        [HarmonyPatch(typeof(SimObjectsZones), "checkBuildings")]
        internal static class SpatialIndex
        {
            static bool Prefix(SimObjectsZones __instance)
            {
                if (!Active) return true;
                return !ResidentGrid.CommitBuildings(__instance);
            }

            // Native fallback, including worlds with parallel jobs disabled.
            // The exit check may have started demolition. Its dirty flag is
            // consumed at the end of this very pass, so check before insertion.
            static void AddUsable(ChunkObjectContainer index, Building building)
            {
                if (building.asset.docks && TrackingBuildings && !building.isUsable()) return;
                index.addBuilding(building);
            }

            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var list = new List<CodeInstruction>(instructions);
                var usable = AccessTools.DeclaredMethod(typeof(Building), nameof(Building.isUsable));
                var water = AccessTools.DeclaredMethod(typeof(Docks), nameof(Docks.hasOceanTiles));
                var insert = AccessTools.DeclaredMethod(typeof(ChunkObjectContainer),
                    nameof(ChunkObjectContainer.addBuilding), new[] { typeof(Building) });
                if (usable == null || water == null || insert == null) return list;
                int check = -1, exits = -1, add = -1;
                for (int i = 0; i < list.Count; ++i)
                {
                    var op = list[i];
                    if (op.Calls(usable)) { if (check >= 0) return list; check = i; }
                    if (op.Calls(water)) { if (exits >= 0) return list; exits = i; }
                    if (op.Calls(insert)) { if (add >= 0) return list; add = i; }
                }
                if (check < 0 || exits <= check || add <= exits) return list;
                list[add].opcode = System.Reflection.Emit.OpCodes.Call;
                list[add].operand = AccessTools.DeclaredMethod(typeof(SpatialIndex), nameof(AddUsable));
                return list;
            }
        }
    }
}
