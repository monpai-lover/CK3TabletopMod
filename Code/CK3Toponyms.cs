using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using static CK3TabletopMod.CK3ToponymRules;

namespace CK3TabletopMod
{
    public static partial class CK3InstitutionSystem
    {
        private const string HistoricalSitesKey = "ck3_historical_sites_v1";

        // A new world can reuse a MapStats instance. Clear only after a fresh
        // generation or complete historical import has been validated.
        private static void ClearHistoricalSites()
        {
            var stats = World.world != null ? World.world.map_stats : null;
            if (stats != null && stats.custom_data != null)
                stats.custom_data.set(HistoricalSitesKey, string.Empty);
        }

        private static CK3ToponymSites ReadHistoricalSites()
        {
            var stats = World.world != null ? World.world.map_stats : null;
            if (stats == null || stats.custom_data == null) return null;
            string text;
            try { stats.custom_data.get(HistoricalSitesKey, out text, null); }
            catch (InvalidCastException) { return null; }
            if (string.IsNullOrEmpty(text)) return null;
            var sites = CK3ToponymSites.Read(_zw, _zh, text);
            return sites.Count > 0 ? sites : null;
        }

        private static void SaveHistoricalSites(CK3ToponymSites sites)
        {
            var stats = World.world != null ? World.world.map_stats : null;
            if (stats == null || sites.Count == 0) return;
            if (stats.custom_data == null) stats.custom_data = new SaveCustomData();
            stats.custom_data.set(HistoricalSitesKey, sites.Encode());
        }

        // Older saves did not record founding coordinates. Only recover a site
        // if a surviving automatic city and its county attest the same place.
        // A vacant old county has no reliable city location to infer.
        private static CK3ToponymSites RecoverHistoricalSites(List<City> cities)
        {
            CK3ToponymSites sites = null;
            Dictionary<DeJureTitle, City> candidates = null;
            if (cities == null) return null;
            foreach (City city in cities)
            {
                if (city == null || !city.isAlive() || city.data == null || city.data.custom_name) continue;
                TileZone zone = SettlementZone(city);
                var county = GetDeJureCounty(CountyIndexOfZone(zone));
                if (county == null || county.ToponymStyle == Locked) continue;
                if (!HistoricalReading(county.Name, city.name))
                {
                    // A missing site key may leave only the county's custom
                    // spelling on a surviving town. Never guess between two
                    // such towns or turn an arbitrary user label into a root.
                    if (!county.HasReadings || string.IsNullOrEmpty(city.name) ||
                        !HistoricalReading(county.Name, county.Name) ||
                        Custom(county, ToponymStyleOf(city)) != city.name) continue;
                    if (candidates == null) candidates = new Dictionary<DeJureTitle, City>();
                    candidates[county] = candidates.ContainsKey(county) ? null : city;
                    continue;
                }
                if (sites == null) sites = new CK3ToponymSites(_zw, _zh);
                sites.Add(ZoneIndex(zone), county.Name, county.ToponymStyle);
            }
            if (candidates != null)
                foreach (var candidate in candidates)
                {
                    if (candidate.Value == null) continue;
                    if (sites == null) sites = new CK3ToponymSites(_zw, _zh);
                    // An attested default spelling added above wins.
                    sites.Add(ZoneIndex(SettlementZone(candidate.Value)), candidate.Key.Name, candidate.Key.ToponymStyle);
                }
            if (sites != null) SaveHistoricalSites(sites);
            return sites;
        }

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

        private static void GatherSeats(CK3DeJureRegister map, List<City> cities)
        {
            for (int i = 0; cities != null && i < cities.Count; i++)
            {
                City city = cities[i];
                if (city == null || !city.isAlive()) continue;
                TileZone zone = SettlementZone(city);
                if (zone == null || zone.x < 0 || zone.y < 0 || zone.x >= map.Width || zone.y >= map.Height) continue;
                int index = map.County[zone.y * map.Width + zone.x] - 1;
                for (int tier = TierCounty; index >= 0 && tier <= TierHegemony; tier++)
                {
                    if (index >= map.Titles[tier].Count) break;
                    DeJureTitle title = map.Titles[tier][index];
                    if (title == null || title.ZoneCount <= 0) break;
                    City previous;
                    if (!ToponymSeats.TryGetValue(title, out previous) ||
                        city.getPopulationPeople() > previous.getPopulationPeople() ||
                        (city.getPopulationPeople() == previous.getPopulationPeople() && city.id < previous.id))
                        ToponymSeats[title] = city;
                    index = title.Parent;
                }
            }
        }

        private static void AssignBaseNames(CK3DeJureRegister map, bool recoverOldSeats)
        {
            foreach (DeJureTitle county in map.Titles[TierCounty])
            {
                City seat;
                if (!ToponymSeats.TryGetValue(county, out seat)) continue;
                bool custom = seat.data != null && seat.data.custom_name;
                if (recoverOldSeats || custom) AdoptSeat(county, seat.name, custom);
            }
            for (int tier = TierCounty; tier <= TierHegemony; tier++)
                AssignNames(map.Titles[tier], tier, MapBox.current_world_seed_id, TerrainAt);
        }

        // Show the eventual destination of every custom reading. Work on
        // the detached proposal only. Never assign a culture, change a city,
        // publish a register or write map data while inspecting a survey.
        private static void AssignSurveyNames(CK3DeJureRegister proposal)
        {
            ToponymSeats.Clear();
            try
            {
                GatherSeats(proposal, World.world?.cities?.list);
                AssignBaseNames(proposal, false);
            }
            finally { ToponymSeats.Clear(); }
        }

        private static bool SyncToponyms(bool initialize, bool recoverOldSeats = false)
        {
            List<City> cities = World.world != null && World.world.cities != null ? World.world.cities.list : null;
            bool changed = false;
            ToponymSeats.Clear();
            try
            {
                var map = CurrentRegister();
                GatherSeats(map, cities);

                CK3ToponymSites sites = null;
                // v5 stored no county names. Only recover automatic names at load.
                // After a split those would duplicate the old county's name.
                if (initialize)
                {
                    sites = ReadHistoricalSites();
                    if (sites == null && recoverOldSeats) sites = RecoverHistoricalSites(cities);
                    if (sites != null) sites.Apply(map);
                    AssignBaseNames(map, recoverOldSeats);
                }

                for (int tier = TierCounty; tier <= TierHegemony; tier++)
                {
                    List<DeJureTitle> titles = GetListForTier(tier);
                    for (int i = 0; i < titles.Count; i++)
                    {
                        DeJureTitle title = titles[i];
                        City seat;
                        ToponymSeats.TryGetValue(title, out seat);
                        changed |= UpdateLocal(title, ToponymStyleOf(seat), tier > TierCounty, initialize);
                    }
                }
                changed |= SyncSettlementNames(sites: sites);
                if (sites != null && sites.LearnStyles(map)) SaveHistoricalSites(sites);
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
        private static bool SyncSettlementNames(int onlyCounty = -1, CK3ToponymSites sites = null)
        {
            List<City> cities = World.world != null && World.world.cities != null ? World.world.cities.list : null;
            if (sites == null && cities != null && cities.Count > 0) sites = ReadHistoricalSites();
            bool changed = false;
            for (int i = 0; cities != null && i < cities.Count; i++)
            {
                City city = cities[i];
                if (city == null || !city.isAlive()) continue;
                TileZone zone = SettlementZone(city);
                if (onlyCounty < 0 || CountyIndexOfZone(zone) == onlyCounty)
                    changed |= ApplySettlementName(city, zone, sites);
            }
            return changed;
        }

        private static string ResolveSettlementName(City city, TileZone zone, CK3ToponymSites sites)
        {
            if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || city.data == null) return null;
            if (city.data.custom_name) return city.name;
            DeJureTitle county = GetDeJureCounty(CountyIndexOfZone(zone));
            if (sites == null && county == null) return null;
            int style = ToponymStyleOf(city);
            if (sites != null)
            {
                bool learned;
                string name = sites.SettlementAt(ZoneIndex(zone), style, county, out learned);
                if (learned) SaveHistoricalSites(sites);
                if (name != null) return name;
            }
            if (county == null || county.ZoneCount <= 0 || !county.Named) return null;
            return SettlementName(county, style);
        }

        private static bool ApplySettlementName(City city, TileZone zone, CK3ToponymSites sites)
        {
            string local = ResolveSettlementName(city, zone, sites);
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
        // named settlement supplies the county name. Each additional site can
        // still change language independently without setting a player lock.
        internal static void RegisterHistoricalToponym(City city, HashSet<int> occupied)
        {
            if (city == null || city.data == null || string.IsNullOrWhiteSpace(city.name)) return;
            TileZone zone = SettlementZone(city);
            int index = CountyIndexOfZone(zone);
            string name = SanitizeName(city.name);
            int style = ToponymStyleOf(city);
            var sites = ReadHistoricalSites() ?? new CK3ToponymSites(_zw, _zh);
            bool added = sites.Add(ZoneIndex(zone), name, style);
            if (added) SaveHistoricalSites(sites);
            DeJureTitle county = GetDeJureCounty(index);
            if (county == null || county.ZoneCount <= 0 || county.ToponymStyle == Locked || !occupied.Add(index))
            {
                if (!added) city.data.custom_name = true;
                return;
            }
            county.Name = name;
            county.Named = true;
            county.ToponymStyle = county.LocalStyle = style;
            county.LocalStem = Reading(county, style, false);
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
            if (title.HasReadings)
            {
                bool locked = title.ToponymStyle == Locked;
                if (title.LocalStyle < 0)
                    return zh ? "荒地 · 落户优先用手定称呼，其余" + (locked ? "沿用本名。" : "照常定名。")
                              : "Unsettled. Custom names take priority, then " + (locked ? "your base." : "local rules.");
                string local = Reading(title, title.LocalStyle, tier > TierCounty);
                bool custom = Custom(title, title.LocalStyle).Length > 0;
                return zh ? "当地称 " + local + (custom ? "（手定）" : locked ? "（本名）" : "（默认）")
                          : "Local name " + local + (custom ? " (custom)" : locked ? " (base)" : " (default)");
            }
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
                ApplySettlementName(__result, __1, ReadHistoricalSites());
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
                    local = ResolveSettlementName(__instance, SettlementZone(__instance), ReadHistoricalSites());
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
