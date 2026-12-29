using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using static CK3TabletopMod.CK3ToponymRules;

namespace CK3TabletopMod
{
    public static partial class CK3InstitutionSystem
    {
        // One pass through the settlements supplies a seat for every tier. Abandonment
        // clears only the displayed form. Neither a change of ruler nor a new city ID
        // can replace a saved name or its founding culture.
        internal static void RefreshToponyms(bool recoverOldSeats = false)
        {
            if (!_ready) return;
            SyncToponyms(true, recoverOldSeats);
            RefreshDisplayNames();
        }

        private static TileZone SettlementZone(City city)
        {
            WorldTile tile = city.getTile();
            if (tile != null && tile.zone != null) return tile.zone;
            return city.zones != null && city.zones.Count > 0 ? city.zones[0] : null;
        }

        private static int ToponymStyleOf(City city)
        {
            Culture culture = city != null ? city.getCulture() : null;
            return culture != null && culture.data != null
                ? CK3DynastySystem.GetOrAssignCultureNamingStyle(culture, city.kingdom) : Unsettled;
        }

        private static bool SyncToponyms(bool initialize, bool recoverOldSeats = false)
        {
            List<City> cities = World.world != null && World.world.cities != null ? World.world.cities.list : null;
            bool changed = false;
            ToponymSeats.Clear();
            try
            {
                for (int i = 0; cities != null && i < cities.Count; i++)
                {
                    City city = cities[i];
                    if (city == null || !city.isAlive()) continue;
                    int index = CountyIndexOfZone(SettlementZone(city));
                    for (int tier = TierCounty; index >= 0 && tier <= TierHegemony; tier++)
                    {
                        DeJureTitle title = GetDeJureTitle(tier, index);
                        if (title == null || title.ZoneCount <= 0) break;
                        City previous;
                        if (!ToponymSeats.TryGetValue(title, out previous) ||
                            city.getPopulationPeople() > previous.getPopulationPeople() ||
                            (city.getPopulationPeople() == previous.getPopulationPeople() && city.id < previous.id))
                            ToponymSeats[title] = city;
                        index = title.Parent;
                    }
                }

                // v5 stored no county names. Only recover automatic names at load.
                // After a split those would duplicate the old county's name.
                if (initialize)
                {
                    foreach (DeJureTitle county in Counties)
                    {
                        City seat;
                        if (!ToponymSeats.TryGetValue(county, out seat)) continue;
                        bool custom = seat.data != null && seat.data.custom_name;
                        if (recoverOldSeats || custom) AdoptSeat(county, seat.name, custom);
                    }
                }

                for (int tier = TierCounty; tier <= TierHegemony; tier++)
                {
                    List<DeJureTitle> titles = GetListForTier(tier);
                    if (initialize) AssignNames(titles, tier, MapBox.current_world_seed_id, TerrainAt);
                    for (int i = 0; i < titles.Count; i++)
                    {
                        DeJureTitle title = titles[i];
                        City seat;
                        ToponymSeats.TryGetValue(title, out seat);
                        changed |= UpdateLocal(title, ToponymStyleOf(seat), tier > TierCounty, initialize);
                    }
                }
                changed |= SyncSettlementNames();
            }
            finally
            {
                ToponymSeats.Clear();
            }
            return changed;
        }

        // A tiny county on a mainland is not necessarily an island. Follow at
        // most four connected land zones, independently of ownership or borders.
        private static readonly int[] IslandCells = new int[4];

        private static bool IsSmallIsland(ZoneCalculator zones, int x, int y)
        {
            int width = zones.zones_total_x;
            TileZone start = zones.map[x, y];
            if (start.tiles_with_ground <= 0) return false;
            bool water = start.tiles_with_liquid > 8;
            IslandCells[0] = y * width + x;
            int count = 1;
            for (int i = 0; i < count; i++)
            {
                int cx = IslandCells[i] % width, cy = IslandCells[i] / width;
                for (int direction = 0; direction < 4; direction++)
                {
                    int nx = cx + (direction == 0 ? 1 : direction == 1 ? -1 : 0);
                    int ny = cy + (direction == 2 ? 1 : direction == 3 ? -1 : 0);
                    if (nx < 0 || ny < 0 || nx >= width || ny >= zones.zones_total_y) continue;
                    TileZone zone = zones.map[nx, ny];
                    if (zone == null) continue;
                    if (zone.tiles_with_ground < CK3TerrainSurvey.MinimumLand)
                    {
                        water |= zone.tiles_with_liquid > 8;
                        continue;
                    }
                    int cell = ny * width + nx;
                    if (Array.IndexOf(IslandCells, cell, 0, count) >= 0) continue;
                    if (count == IslandCells.Length) return false;
                    IslandCells[count++] = cell;
                }
            }
            return water;
        }

        private static Land TerrainAt(DeJureTitle title)
        {
            ZoneCalculator zones = World.world != null ? World.world.zone_calculator : null;
            if (zones == null || zones.map == null) return Land.Plain;
            int x = Mathf.RoundToInt(title.Cx), y = Mathf.RoundToInt(title.Cy);
            if (x < 0 || y < 0 || x >= zones.zones_total_x || y >= zones.zones_total_y) return Land.Plain;
            TileZone zone = zones.map[x, y];
            if (zone == null || zone.tiles == null) return Land.Plain;
            if (title.ZoneCount <= IslandCells.Length && IsSmallIsland(zones, x, y)) return Land.Island;
            if (zone.tiles_with_liquid > 8) return Land.Coast;
            int mountains = 0, sand = 0, trees = 0;
            foreach (WorldTile tile in zone.tiles)
            {
                TileTypeBase type = tile != null ? tile.Type : null;
                if (type == null) continue;
                if (type.summit || type.mountains || type.rocks) mountains++;
                else if (type.sand) sand++;
                else if (type.id != null && type.id.IndexOf("forest", StringComparison.OrdinalIgnoreCase) >= 0) trees++;
            }
            if (mountains >= 10) return Land.Highland;
            if (sand >= 20) return Land.Desert;
            if (trees >= 16) return Land.Forest;
            return Land.Plain;
        }

        // Even the second settlement can have its own culture or a player-assigned name.
        private static bool SyncSettlementNames(int onlyCounty = -1)
        {
            List<City> cities = World.world != null && World.world.cities != null ? World.world.cities.list : null;
            bool changed = false;
            for (int i = 0; cities != null && i < cities.Count; i++)
            {
                City city = cities[i];
                if (city == null || !city.isAlive()) continue;
                int county = CountyIndexOfZone(SettlementZone(city));
                if (onlyCounty < 0 || county == onlyCounty)
                    changed |= ApplySettlementName(city, county);
            }
            return changed;
        }

        private static string ResolveSettlementName(City city, int countyIndex)
        {
            if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || city.data == null) return null;
            DeJureTitle county = GetDeJureCounty(countyIndex);
            if (county == null || county.ZoneCount <= 0 || !county.Named) return null;
            return city.data.custom_name ? city.name : SettlementName(county, ToponymStyleOf(city));
        }

        private static bool ApplySettlementName(City city, int countyIndex)
        {
            string local = ResolveSettlementName(city, countyIndex);
            if (string.IsNullOrEmpty(local) || local == city.name) return false;
            city.setName(local, pTrack: false);
            return true;
        }

        // The bookmark name has to be available inside buildFirstCivilizationCity,
        // before WorldBox creates the founding log. Scope it to this founder only.
        private static Actor _historicalFounder;
        private static string _historicalCapitalName;

        internal static City BuildHistoricalCapital(CityManager cities, Actor founder, string name)
        {
            Actor previousFounder = _historicalFounder;
            string previousName = _historicalCapitalName;
            _historicalFounder = founder;
            _historicalCapitalName = name;
            try
            {
                return cities.buildFirstCivilizationCity(founder);
            }
            finally
            {
                _historicalFounder = previousFounder;
                _historicalCapitalName = previousName;
            }
        }

        // Bookmarks create their cities *after* importing the legal map. The first
        // named settlement supplies its county's history. Preserve a second, distinct
        // site as a custom city instead of replacing the first site's name.
        internal static void RegisterHistoricalToponym(City city, HashSet<int> occupied)
        {
            if (city == null || city.data == null || string.IsNullOrWhiteSpace(city.name)) return;
            int index = CountyIndexOfZone(SettlementZone(city));
            DeJureTitle county = GetDeJureCounty(index);
            if (county == null || county.ZoneCount <= 0 || county.ToponymStyle == Locked || !occupied.Add(index))
            {
                city.data.custom_name = true;
                return;
            }
            county.Name = SanitizeName(city.name);
            county.Named = true;
            county.ToponymStyle = county.LocalStyle = ToponymStyleOf(city);
            county.LocalStem = county.Name;
            county.Display = DisplayFor(county, TierCounty);
        }

        private static readonly string[] ToponymStyleLabelsEn = { "Han", "West", "Greek", "Arab", "Japan", "Steppe", "Indic", "Viet" };

        internal static string ToponymStyleLabel(int style)
        {
            if (style < 0 || style >= StyleCount) return "—";
            return UseHanzi ? CK3DynastySystem.GetNamingStyleLabelZh(style) : ToponymStyleLabelsEn[style];
        }

        internal static string DescribeToponyms(int tier, int index)
        {
            DeJureTitle title = GetDeJureTitle(tier, index);
            if (title == null || title.ZoneCount <= 0 || !title.Named) return string.Empty;
            bool zh = UseHanzi;
            if (title.ToponymStyle == Locked)
                return zh ? "手定名已锁定，易俗和重建都沿用此名。" : "All cultures keep your chosen name when rebuilding.";
            if (title.ToponymStyle == Unsettled)
            {
                if (tier > TierCounty)
                    return zh ? "定居后，境内最大城的文化决定当地叫法。" : "The largest settlement sets the local reading.";
                return zh ? "首城沿用本名，其他文化有各自的叫法。" : "The first settlement keeps the base name.";
            }
            string founding = ToponymStyleLabel(title.ToponymStyle);
            if (title.LocalStyle < 0)
                return zh ? founding + "旧名  ·  暂无城镇" : "Unsettled. The " + founding + " name is preserved.";
            if (title.LocalStyle == title.ToponymStyle)
                return zh ? founding + "定名  ·  当地沿用本名" : "The original " + founding + " name is still used locally.";
            return zh ? founding + "旧名  ·  当地称 " + title.LocalStem
                      : "Origin " + founding + "  ·  Local name " + title.LocalStem;
        }

        // A city can be destroyed and rebuilt during the same year without changing
        // either the city count or culture count used by SlowTick's normal gate.
        private static void InvalidateToponyms()
        {
            _lastNamingYear = -1;
            _slowTickDirty = true;
        }

        [HarmonyPatch(typeof(CityManager), "newCity", new Type[] { typeof(Kingdom), typeof(TileZone), typeof(Actor) })]
        private static class PatchToponymFounding
        {
            private static void Postfix(City __result, TileZone __1)
            {
                if (!_ready || __result == null || SmoothLoader.isLoading()) return;
                ApplySettlementName(__result, CountyIndexOfZone(__1));
                InvalidateToponyms();
            }
        }

        // buildNewCity assigns the culture and recalculates the centre *after*
        // newCity. The vanilla generator would overwrite the legal name just before
        // logNewCity. Keep its culture stamp without recording a temporary spelling.
        [HarmonyPatch(typeof(City), "generateName", new Type[] { typeof(Actor) })]
        private static class PatchToponymGeneration
        {
            private static bool Prefix(City __instance, Actor __0)
            {
                if (__instance == null || __instance.data == null) return true;
                string local = __0 != null && __0 == _historicalFounder ? _historicalCapitalName : null;
                if (string.IsNullOrWhiteSpace(local))
                {
                    if (!_ready || SmoothLoader.isLoading()) return true;
                    local = ResolveSettlementName(__instance, CountyIndexOfZone(SettlementZone(__instance)));
                }
                if (string.IsNullOrEmpty(local)) return true;
                if (__instance.data.custom_name) return false;
                if (local != __instance.name) __instance.setName(local, pTrack: false);
                if (__instance.culture != null) __instance.data.name_culture_id = __instance.culture.id;
                return false;
            }
        }

        [HarmonyPatch(typeof(City), "setCulture", new Type[] { typeof(Culture) })]
        private static class PatchToponymCulture
        {
            private static void Prefix(City __instance, Culture __0)
            {
                if (_ready && __instance.culture != __0 && !SmoothLoader.isLoading()) InvalidateToponyms();
            }
        }
    }
}
