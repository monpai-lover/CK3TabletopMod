using System;
using System.Collections.Generic;
using System.Text;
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

        private static Land TerrainAt(DeJureTitle title)
        {
            ZoneCalculator zones = World.world != null ? World.world.zone_calculator : null;
            if (zones == null || zones.map == null) return Land.Plain;
            int x = Mathf.RoundToInt(title.Cx), y = Mathf.RoundToInt(title.Cy);
            if (x < 0 || y < 0 || x >= zones.zones_total_x || y >= zones.zones_total_y) return Land.Plain;
            TileZone zone = zones.map[x, y];
            if (zone == null || zone.tiles == null) return Land.Plain;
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

        private static bool ApplySettlementName(City city, int countyIndex)
        {
            if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || city.data == null || city.data.custom_name)
                return false;
            DeJureTitle county = GetDeJureCounty(countyIndex);
            if (county == null || county.ZoneCount <= 0 || !county.Named) return false;
            int style = ToponymStyleOf(city);
            county.ToponymStyle = Anchor(county.ToponymStyle, style);
            string local = style == county.LocalStyle && !string.IsNullOrEmpty(county.LocalStem)
                ? county.LocalStem : Local(county.Name, county.ToponymStyle, style, false);
            if (string.IsNullOrEmpty(local) || local == city.name) return false;
            city.setName(local, pTrack: false);
            return true;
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

        internal static string DescribeToponyms(int tier, int index)
        {
            DeJureTitle title = GetDeJureTitle(tier, index);
            if (title == null || title.ZoneCount <= 0 || !title.Named) return string.Empty;
            bool zh = UseHanzi;
            if (title.ToponymStyle == Locked)
                return zh ? "手定地名  " + title.Name + "\n各文化沿用此名，重建时保留。"
                          : "Fixed name  " + title.Name + "\nAll cultures keep this name when rebuilding.";
            var text = new StringBuilder(184);
            text.Append(zh ? "本名 " : "Base ").Append(title.Name).Append("　");
            if (title.ToponymStyle == Unsettled) text.Append(zh ? "首城沿用本名" : "First settlers keep this name");
            else if (title.LocalStyle < 0) text.Append(zh ? "未定居" : "Unsettled");
            else text.Append(zh ? "当地 " : "Local ").Append(title.LocalStem);
            for (int style = 0; style < StyleCount; style++)
            {
                text.Append(style % 2 == 0 ? "\n" : "　");
                text.Append(zh ? CK3DynastySystem.GetNamingStyleLabelZh(style) : ToponymStyleLabelsEn[style]).Append(' ')
                    .Append(Local(title.Name, title.ToponymStyle, style, tier > TierCounty));
            }
            return text.ToString();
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
