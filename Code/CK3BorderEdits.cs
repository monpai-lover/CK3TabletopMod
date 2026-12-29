using System;
using System.Collections.Generic;
using UnityEngine;

namespace CK3TabletopMod
{
    public static partial class CK3InstitutionSystem
    {
        // Only the current world and year participate. The history is transient,
        // unlike the result of each change which is written to MapStats at once.
        private const int HistoryLimit = 24;
        private const long HistoryBudget = 8L * 1024 * 1024;
        private static ushort[] _mapAfterEdit;
        private static MapStats _worldAfterEdit;
        private static int _editYear;

        private struct LostPrimary
        {
            internal Kingdom Realm;
            internal int Tier, Index;
        }

        // An unchartered city has no county from which to reconstruct its old
        // name. Weak identities also cover cities that die or are pooled in-year.
        private struct FreeCityName
        {
            internal WeakReference<City> City;
            internal WeakReference<CityData> Data;
            internal long Id;
            internal double Founded;
            internal int Cell;
            internal string Name;
        }

        private sealed class BorderEdit
        {
            internal CK3BorderStep Step;
            internal readonly List<LostPrimary> Primaries = new List<LostPrimary>();
            internal List<FreeCityName> FreeNames;
            internal long NameBytes;
            internal long EstimatedBytes => Step.EstimatedBytes + 16L * Primaries.Capacity + NameBytes;
        }

        private static readonly List<BorderEdit> Undos = new List<BorderEdit>();
        private static readonly List<BorderEdit> Redos = new List<BorderEdit>();

        private static void CaptureFreeNames(BorderEdit edit, CK3DeJureRegister before, CK3DeJureRegister after)
        {
            if (!edit.Step.ClaimsFreeLand || World.world.cities == null || World.world.cities.list == null) return;
            foreach (City city in World.world.cities.list)
            {
                if (city == null || !city.isAlive() || city.data == null || city.data.custom_name ||
                    string.IsNullOrEmpty(city.name)) continue;
                int cell = ZoneIndex(SettlementZone(city));
                if (cell < 0 || before.County[cell] != 0 || after.County[cell] == 0) continue;
                if (edit.FreeNames == null) edit.FreeNames = new List<FreeCityName>(1);
                edit.FreeNames.Add(new FreeCityName
                {
                    City = new WeakReference<City>(city), Data = new WeakReference<CityData>(city.data),
                    Id = city.id, Founded = city.data.created_time, Cell = cell, Name = city.name
                });
                // Include the list slots, weak handles and retained string in the history limit.
                edit.NameBytes += 256L + 2L * city.name.Length;
            }
        }

        private static void RestoreFreeNames(BorderEdit edit)
        {
            if (edit.FreeNames == null || World.world.cities == null) return;
            foreach (FreeCityName saved in edit.FreeNames)
            {
                City city;
                CityData data;
                if (!saved.City.TryGetTarget(out city) || !saved.Data.TryGetTarget(out data) ||
                    !ReferenceEquals(World.world.cities.get(saved.Id), city) || !ReferenceEquals(city.data, data) ||
                    !city.isAlive() || city.id != saved.Id || data.created_time != saved.Founded || data.custom_name ||
                    _zoneCounty[saved.Cell] != 0 || ZoneIndex(SettlementZone(city)) != saved.Cell) continue;
                if (city.name != saved.Name) city.setName(saved.Name, pTrack: false);
            }
        }

        private static BorderEdit CaptureEdit(CK3DeJureRegister before, CK3DeJureRegister after)
        {
            var edit = new BorderEdit { Step = CK3BorderStep.Capture(before, after) };
            if (edit.Step == null) return null;
            CaptureFreeNames(edit, before, after);
            // SlowTick unbinds a primary when it loses all land. Record the
            // binding for this transition only, never a copy of the whole realm.
            if (World.world.kingdoms == null) return edit;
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
                        edit.Primaries.Add(new LostPrimary { Realm = realm, Tier = tier, Index = i });
                }
            }
            return edit;
        }

        private static void ForgetPrimary(Kingdom realm)
        {
            // A later grant by the player supersedes every older binding.
            ForgetPrimary(Undos, realm);
            ForgetPrimary(Redos, realm);
        }

        private static void ForgetPrimary(List<BorderEdit> edits, Kingdom realm)
        {
            foreach (var edit in edits)
                for (int i = edit.Primaries.Count - 1; i >= 0; i--)
                    if (ReferenceEquals(realm, edit.Primaries[i].Realm)) edit.Primaries.RemoveAt(i);
        }

        private static void RestorePrimaries(BorderEdit edit)
        {
            foreach (LostPrimary saved in edit.Primaries)
            {
                Kingdom k = saved.Realm;
                if (k == null || k.data == null || !k.isAlive() || World.world.kingdoms == null ||
                    !ReferenceEquals(World.world.kingdoms.get(k.id), k)) continue;
                var title = GetDeJureTitle(saved.Tier, saved.Index);
                var info = GetInfo(k);
                if (info == null || title == null || title.Destroyed || title.ZoneCount <= 0 ||
                    title.HolderId != k.id || GetHighestHeldTier(k.id, TierCounty) > saved.Tier) continue;
                ApplyPrimaryTitleInternal(k, info, saved.Tier, saved.Index, title, true);
            }
        }

        internal static void ClearBorderHistory()
        {
            Undos.Clear();
            Redos.Clear();
            _mapAfterEdit = null;
            _worldAfterEdit = null;
            _editYear = -1;
        }

        private static bool IsCurrentHistory
        {
            get
            {
                return _ready && _mapAfterEdit != null && ReferenceEquals(_mapAfterEdit, _zoneCounty) &&
                    World.world != null && _worldAfterEdit != null && ReferenceEquals(World.world.map_stats, _worldAfterEdit) &&
                    Date.getCurrentYear() == _editYear;
            }
        }

        internal static int BorderUndoCount { get { return IsCurrentHistory ? Undos.Count : 0; } }
        internal static int BorderRedoCount { get { return IsCurrentHistory ? Redos.Count : 0; } }

        private static void RecordEdit(List<BorderEdit> destination, BorderEdit edit)
        {
            destination.Add(edit);
            _mapAfterEdit = _zoneCounty;
            _worldAfterEdit = World.world.map_stats;
            _editYear = Date.getCurrentYear();
            long bytes = 0;
            foreach (var entry in Undos) bytes += entry.EstimatedBytes;
            foreach (var entry in Redos) bytes += entry.EstimatedBytes;
            // Drop the most distant steps first. Always allow reversal of the
            // latest action, even if it erased an exceptionally large empire.
            while (Undos.Count + Redos.Count > HistoryLimit ||
                (bytes > HistoryBudget && Undos.Count + Redos.Count > 1))
            {
                bool dropUndo = Undos.Count > Redos.Count ||
                    (Undos.Count == Redos.Count && destination == Redos);
                var oldest = dropUndo ? Undos : Redos;
                bytes -= oldest[0].EstimatedBytes;
                oldest.RemoveAt(0);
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

        private static void RefreshEditedMap(BorderEdit restore = null, Action afterClaims = null)
        {
            _slowTickDirty = true;
            _lastNamingCityCount = _lastNamingCultureCount = _lastNamingYear = -1;
            StateVersion++;
            if (restore != null) RestoreFreeNames(restore);
            RefreshToponyms();
            SlowTick();
            if (restore != null) RestorePrimaries(restore);
            afterClaims?.Invoke();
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

            BorderEdit undo = CaptureEdit(CurrentRegister(), edit.After);
            if (undo == null) return false;
            if (!IsCurrentHistory) ClearBorderHistory();
            Redos.Clear();
            PublishRegister(edit.After);
            RecordEdit(Undos, undo);
            RefreshEditedMap();
            message = "已修订 " + edit.Cells.Count + " 格法理，城市与疆域归属不变。";
            return true;
        }

        internal static bool RestoreBorders(bool redo, out string message)
        {
            message = "只能在当前地图和年份内撤回或重做修界。";
            List<BorderEdit> source = redo ? Redos : Undos;
            if (!EditableNow() || !IsCurrentHistory || source.Count == 0) return false;
            BorderEdit edit = source[source.Count - 1];
            var live = CurrentRegister();
            CK3DeJureRegister next = edit.Step.Restore(live);
            BorderEdit inverse = next != null ? CaptureEdit(live, next) : null;
            if (inverse == null)
            {
                ClearBorderHistory();
                message = "法理格局已改变，修界记录已重置。";
                return false;
            }
            source.RemoveAt(source.Count - 1);
            PublishRegister(next);
            RecordEdit(redo ? Undos : Redos, inverse);
            RefreshEditedMap(edit);
            message = redo ? "已重做一次修界。" : "已撤回一次修界。";
            return true;
        }
    }
}
