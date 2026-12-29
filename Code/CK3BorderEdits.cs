using System;
using System.Collections.Generic;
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
        private struct LostPrimary
        {
            internal Kingdom Realm;
            internal int Tier, Index;
        }
        private static readonly List<LostPrimary> LostPrimaries = new List<LostPrimary>();

        // SlowTick clears an explicit primary when its title has lost all land.
        // Remember just those bindings. A new explicit grant supersedes the undo.
        private static void RememberPrimaries(CK3DeJureRegister before, CK3DeJureRegister after)
        {
            LostPrimaries.Clear();
            if (World.world.kingdoms == null) return;
            for (int tier = 0; tier < CK3DeJureRegister.Tiers; tier++)
            {
                var titles = before.Titles[tier];
                for (int i = 0; i < titles.Count; i++)
                {
                    if (titles[i].ZoneCount <= 0 || titles[i].HolderId == 0L || after.Active(tier, i)) continue;
                    Kingdom realm = World.world.kingdoms.get(titles[i].HolderId);
                    if (realm == null || realm.data == null || !realm.isAlive()) continue;
                    int oldTier, oldIndex;
                    realm.data.get("ck3_primary_tier", out oldTier, -1);
                    realm.data.get("ck3_primary_idx", out oldIndex, -1);
                    if (oldTier == tier && oldIndex == i)
                        LostPrimaries.Add(new LostPrimary { Realm = realm, Tier = tier, Index = i });
                }
            }
        }

        private static void ForgetPrimary(Kingdom realm)
        {
            for (int i = LostPrimaries.Count - 1; i >= 0; i--)
                if (ReferenceEquals(realm, LostPrimaries[i].Realm)) LostPrimaries.RemoveAt(i);
        }

        private static void RestorePrimaries()
        {
            // Use normal title binding only after current holders are recalculated.
            while (LostPrimaries.Count > 0)
            {
                int last = LostPrimaries.Count - 1;
                LostPrimary saved = LostPrimaries[last];
                LostPrimaries.RemoveAt(last);
                Kingdom k = saved.Realm;
                if (k == null || k.data == null || !k.isAlive() || World.world.kingdoms == null ||
                    !ReferenceEquals(World.world.kingdoms.get(k.id), k)) continue;
                var title = GetDeJureTitle(saved.Tier, saved.Index);
                var info = GetInfo(k);
                if (info == null || title == null || title.Destroyed || title.ZoneCount <= 0 ||
                    title.HolderId != k.id || GetHighestHeldTier(k.id, TierCounty) > saved.Tier) continue;
                ApplyPrimaryTitleInternal(k, info, saved.Tier, saved.Index, title);
            }
        }

        internal static void ClearBorderHistory()
        {
            LostPrimaries.Clear();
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
            Func<int, int, bool> passable = null;
            if (tier == TierCounty && tool != BorderTool.Erase)
                passable = new CK3LandReader.LocalSurvey(World.world.zone_calculator).CanCross;
            return CK3BorderPlan.Prepare(CurrentRegister(), tool, tier, selected, center, radius,
                UsableLand, out error, passable);
        }

        private static void RefreshEditedMap(bool restoring = false)
        {
            _slowTickDirty = true;
            _lastNamingCityCount = _lastNamingCultureCount = _lastNamingYear = -1;
            StateVersion++;
            RefreshToponyms();
            SlowTick();
            if (restoring) RestorePrimaries();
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
            if (!preview.SameChange(edit)) return false;

            var before = CurrentRegister().Copy();
            RememberPrimaries(before, edit.After);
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
            var undo = CK3BorderPlan.Undo(_beforeEdit, CurrentRegister());
            if (undo == null) return false;
            PublishRegister(undo);
            RefreshEditedMap(true);
            ClearBorderHistory();
            message = "已恢复上一次修界前的法理范围。";
            return true;
        }
    }
}
