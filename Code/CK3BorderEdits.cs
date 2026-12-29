using System;
using UnityEngine;

namespace CK3TabletopMod
{
    public static partial class CK3InstitutionSystem
    {
        // A single undo is tied to the world's actual map array, and expires at
        // year end. It is never serialized and cannot cross world swaps or drift.
        private static CK3DeJureRegister _beforeEdit;
        private static ushort[] _mapAfterEdit;
        private static int _editYear;

        internal static void ClearBorderHistory()
        {
            _beforeEdit = null;
            _mapAfterEdit = null;
            _editYear = -1;
        }

        internal static bool CanUndoBorder
        {
            get
            {
                return _ready && _beforeEdit != null && ReferenceEquals(_mapAfterEdit, _zoneCounty) &&
                    World.world != null && World.world.map_stats != null && Date.getCurrentYear() == _editYear;
            }
        }

        private static void RefreshTerritoryCounts()
        {
            var register = CurrentRegister();
            if (register.Rebuild(_zoneDuchy))
            {
                _zoneMarquessate = register.March;
                _zoneDuchy = register.Duchy;
                _slowTickDirty = true;
            }
        }

        private static bool UsableLand(int cell)
        {
            var zc = World.world.zone_calculator;
            TileZone z = zc.map[cell % _zw, cell / _zw];
            if (z == null || z.tiles == null) return false;
            foreach (WorldTile tile in z.tiles)
            {
                TileTypeBase t = tile == null ? null : tile.Type;
                if (t != null && !t.ocean && !t.liquid && !t.lava &&
                    (t.ground || t.summit || t.mountains || t.rocks || t.sand)) return true;
            }
            return false;
        }

        private static bool EditableNow()
        {
            if (!_ready || !TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions ||
                SmoothLoader.isLoading() || CK3MapReplaySystem.IsReplaying || CK3NativeEngine.IsActive ||
                World.world == null || World.world.map_stats == null) return false;
            var zc = World.world.zone_calculator;
            return zc != null && zc.map != null && zc.zones_total_x == _zw && zc.zones_total_y == _zh;
        }

        internal static CK3BorderPlan PreviewBorders(BorderTool tool, int tier, int selected,
            int center, int radius, out string error)
        {
            error = "请等待地图载入并退出历史回放。";
            if (!EditableNow()) return null;
            return CK3BorderPlan.Prepare(CurrentRegister(), tool, tier, selected, center, radius, UsableLand, out error);
        }

        private static void RefreshEditedMap()
        {
            _slowTickDirty = true;
            _lastNamingCityCount = _lastNamingCultureCount = _lastNamingYear = -1;
            StateVersion++;
            RefreshToponyms();
            SlowTick();
            var stats = World.world.map_stats;
            if (stats.custom_data == null) stats.custom_data = new SaveCustomData();
            WriteDeJure(stats.custom_data);
            MapModeBridge.ClearHover();
            if (PaperMapRenderer.Instance != null) PaperMapRenderer.Instance.ForcePoliticalRefresh();
            if (CK3MapNameRenderer.Instance != null) CK3MapNameRenderer.Instance.MarkDirty();
        }

        internal static bool ApplyBorders(CK3BorderPlan preview, out string message)
        {
            message = "法理或地形有变，请重新选择。";
            if (preview == null || !EditableNow()) return false;
            // Apply against the current titles. A court event, conquest or birth since
            // the preview must not be rolled back by approving a stale copy.
            string error;
            var edit = PreviewBorders(preview.Tool, preview.Tier, preview.Previous,
                preview.Center, preview.Radius, out error);
            if (edit == null) { message = error; return false; }
            if (edit.Selected != preview.Selected || edit.Recipient != preview.Recipient ||
                edit.Clicked != preview.Clicked || edit.AreaBefore != preview.AreaBefore ||
                edit.AreaAfter != preview.AreaAfter || edit.Created != preview.Created ||
                edit.Retired != preview.Retired || edit.Cells.Count != preview.Cells.Count) return false;
            for (int i = 0; i < edit.Cells.Count; i++)
                if (edit.Cells[i] != preview.Cells[i]) return false;

            var before = CurrentRegister().Copy();
            PublishRegister(edit.After);
            _beforeEdit = before;
            _mapAfterEdit = _zoneCounty;
            _editYear = Date.getCurrentYear();
            RefreshEditedMap();
            message = "已修订 " + edit.Cells.Count + " 格法理，城市与疆域归属不变。";
            return true;
        }

        internal static bool UndoBorders(out string message)
        {
            message = "只能撤回本年在这张地图上的上一次修界。";
            if (!EditableNow() || !CanUndoBorder) return false;
            var undo = _beforeEdit;
            // Restore boundaries, not a historic snapshot of the population. Keep
            // fresh names and holder histories on titles that have not been retired.
            for (int tier = 0; tier < CK3DeJureRegister.Tiers; tier++)
            {
                var live = GetListForTier(tier);
                var original = undo.Titles[tier];
                for (int i = 0; i < original.Count; i++)
                {
                    if (live[i].ZoneCount == 0) continue;
                    int parent = original[i].Parent;
                    original[i] = live[i].Copy();
                    original[i].Parent = parent;
                }
            }
            if (!undo.Rebuild()) return false;
            PublishRegister(undo);
            ClearBorderHistory();
            RefreshEditedMap();
            message = "已恢复上一次修界前的法理范围。";
            return true;
        }
    }
}
