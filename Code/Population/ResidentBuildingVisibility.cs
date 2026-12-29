using System.Collections.Generic;
using HarmonyLib;

namespace CK3TabletopMod
{
    // Buildings do not walk. In gameplay the native visibility predicate is
    // precisely current_tile.zone.visible. When the viewport moves only the
    // zones entering or leaving it and batches with new members need updates.
    internal static class ResidentBuildingVisibility
    {
        const int MaxZones = 1536;
        static readonly HashSet<TileZone> previous = new HashSet<TileZone>();
        static bool changed = true, small, indexed, reuse;
        static int current = -1, last = -1;
        static bool? direct;
        internal static int Merged { get; private set; }

        internal static bool Collect(BuildingManager manager)
        {
            if (!ResidentWorld.Enabled || Config.worldLoading || Bench.bench_enabled || CK3NativeEngine.IsActive ||
                !TabletopConfig.Enabled || manager == null || manager._array_visible_buildings == null ||
                manager != World.world.buildings) return false;
            if (!direct.HasValue)
                direct = ResidentGrid.Unmodified(typeof(BuildingManager),nameof(BuildingManager.fillVisibleObjects));
            if (direct != true) return false;
            if (PaperMapRenderer.ShouldHide2DEntitiesForPaperMap)
            {
                manager._visible_buildings_count = 0;
                return true;
            }
            var props = CK3Props3DRenderer.Instance;
            if (props == null) return false;
            bool natural = props.IsReplacingNaturalAssets, structures = props.IsReplacingBuildings;
            if (!natural && !structures) return false;
            manager._visible_buildings_count = props.CollectSprites(World.world.zone_camera.getVisibleZones(),
                manager._array_visible_buildings,natural,structures);
            Merged++;
            return true;
        }

        internal static void Clear()
        {
            direct = null;
            Merged = 0;
            last = -1;
            changed = true;
            reuse = indexed = false;
            previous.Clear();
        }

        [HarmonyPatch(typeof(ZoneCamera),"fillVisibleZones")]
        internal static class Fill
        {
            static bool Prefix(ZoneCamera __instance,int pStartX,int pStartY,int pWidth,int pHeight,int pMainX)
            {
                if (!ResidentWorld.Enabled || Config.worldLoading || CK3NativeEngine.IsActive ||
                    World.world.zone_camera != __instance || Bench.bench_enabled) return true;
                return !ResidentViewport.TryFill(__instance,pStartX,pStartY,pWidth,pHeight,pMainX,
                    World.world.move_camera.power_bar_position_y);
            }
        }

        [HarmonyPatch(typeof(ZoneCamera),nameof(ZoneCamera.clear))]
        internal static class CameraBounds
        {
            static void Postfix() { changed = true; }
        }

        internal static void Begin()
        {
            var w = World.world;
            current = MapBox.isRenderGameplay() ? 2 :
                DebugConfig.isOn(DebugOption.ScaleEffectEnabled) && w.quality_changer.shouldRenderBuildings() ? 1 : 0;
            small = current == 2 && w.zone_camera.countVisibleZones() <= MaxZones;
            reuse = last == current && (current != 2 || !changed || (small && indexed));
        }

        [HarmonyPatch(typeof(BatchBuildings),"updateVisibility")]
        internal static class Stable
        {
            static bool Prefix(BatchBuildings __instance)
            {
                // Called on native parallel jobs. Only read the frozen mode
                // and that worker's own container, never mutate shared state.
                var set = __instance.c_main;
                return !reuse || set._dirty_array || set.isDirtyContainer();
            }
        }

        static void Refresh(TileZone zone)
        {
            foreach (var b in zone.buildings_all)
                if (b.current_tile != null && b.current_tile.zone == zone) b.is_visible = zone.visible;
        }

        internal static void Finish()
        {
            // The parallel phase has joined, but no post jobs have started.
            if (changed || last != current)
            {
                var now = World.world.zone_camera.getVisibleZones();
                if (reuse && small)
                {
                    foreach (var zone in previous) if (!zone.visible) Refresh(zone);
                    for (int i = 0; i < now.Count; i++)
                        if (!previous.Contains(now[i])) Refresh(now[i]);
                }
                previous.Clear();
                if (small)
                    for (int i = 0; i < now.Count; i++) previous.Add(now[i]);
                indexed = small;
                changed = false;
            }
            last = current;
            reuse = false;
        }
    }
}
