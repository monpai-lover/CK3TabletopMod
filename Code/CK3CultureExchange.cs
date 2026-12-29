using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    internal static partial class CK3CultureExchange
    {
        private const string SaveKey = "ck3_culture_exchange_v1";
        private static Ledger ledger;
        private static MapStats loaded;

        internal static void OnWorldCleared()
        {
            ledger = null;
            loaded = null;
            ResetView();
        }

        internal static void EnsureLoaded()
        {
            if (World.world == null || World.world.map_stats == null || ReferenceEquals(loaded, World.world.map_stats)) return;
            ResetView();
            string data = string.Empty;
            var store = World.world.map_stats.custom_data;
            if (store != null) store.get(SaveKey, out data, string.Empty);
            ledger = Ledger.Read(data, CK3WanguoMetaSystem.CultureTraditionOptions, Date.getCurrentYear());
            loaded = World.world.map_stats;
        }

        internal static void FlushToMapStats()
        {
            if (ledger == null || World.world == null || !ReferenceEquals(loaded, World.world.map_stats)) return;
            if (World.world.map_stats.custom_data == null) World.world.map_stats.custom_data = new SaveCustomData();
            World.world.map_stats.custom_data.set(SaveKey, ledger.Save());
        }

        private static bool Ready()
        {
            if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || SmoothLoader.isLoading() ||
                World.world == null || World.world.map_stats == null || World.world.cities == null ||
                World.world.cities.list == null) return false;
            EnsureLoaded();
            return ledger != null;
        }

        private static bool ValidRealm(Kingdom realm)
        {
            return realm != null && realm.isAlive() && realm.isCiv() && !realm.wild && realm.data != null;
        }

        private static bool ValidCity(City city)
        {
            return city != null && city.isAlive() && !city.isRekt() && city.data != null && ValidRealm(city.kingdom);
        }

        // Ephemeral graph, evaluated only on world years and discrete UI actions.
        // Work is proportional to towns + real borders, rather than all city pairs.
        private sealed class Network
        {
            private readonly Dictionary<long, Town> towns = new Dictionary<long, Town>();
            private readonly Dictionary<(long, long), int> mutual = new Dictionary<(long, long), int>();
            private readonly List<SilkRoadNode> silk = CK3GrandStrategyExtras.GetSilkRoadNodes();

            internal Network()
            {
                silk.Sort((a, b) => a.WorldX != b.WorldX ? a.WorldX.CompareTo(b.WorldX) : a.CityId.CompareTo(b.CityId));
            }

            private bool TryTown(City city, out Town town)
            {
                town = default(Town);
                if (!ValidCity(city)) return false;
                if (towns.TryGetValue(city.id, out town)) return true;
                Culture culture = city.getCulture();
                if (culture == null || !culture.isAlive() || culture.data == null) return false;
                var record = CK3WanguoMetaSystem.GetCultureForExchange(culture);
                if (record == null || record.Traditions == null) return false;
                int policy = CK3WanguoMetaSystem.GetEthnicPolicy(city.kingdom);
                town = new Town
                {
                    Id = city.id, Realm = city.kingdom.id, Culture = culture.id, Traditions = record.Traditions,
                    Occupied = CK3WarSystem.IsCityOccupied(city),
                    Merchant = record.EthosIdx == 2 || Array.IndexOf(record.Traditions, "丝路行商") >= 0,
                    Academy = Array.IndexOf(record.Traditions, "书院兴学") >= 0 || Array.IndexOf(record.Traditions, "万国译馆") >= 0,
                    Restless = CK3UprisingEventSystem.GetCityUnrest(city) >= 50,
                    PolicyBonus = policy == CK3WanguoMetaSystem.EthnicPolicyAutonomy ? 2 :
                        policy == CK3WanguoMetaSystem.EthnicPolicyForceAssim ? -2 : 0
                };
                towns[city.id] = town;
                return true;
            }

            private int Comprehension(Language a, Language b)
            {
                if (a == null || b == null || !a.isAlive() || !b.isAlive()) return 0;
                if (a.id == b.id) return 100;
                var pair = a.id < b.id ? (a.id, b.id) : (b.id, a.id);
                int pct;
                string reason;
                if (!mutual.TryGetValue(pair, out pct))
                    mutual[pair] = pct = CK3WanguoMetaSystem.GetLanguageComprehension(a, b, out reason);
                return pct;
            }

            private void Connect(ref Planner planner, City target, City source, Road road, int prosperity = 0)
            {
                Town from;
                if (source == target || !TryTown(source, out from) || !planner.CanTeach(from)) return;
                bool hostile = target.kingdom != source.kingdom && target.kingdom.isEnemy(source.kingdom);
                int comprehension = hostile ? 0 : Comprehension(source.getLanguage(), target.getLanguage());
                planner.Offer(from, road, hostile, comprehension, prosperity);
            }

            internal Route Find(City city, List<Route> choices = null)
            {
                Town target;
                if (!TryTown(city, out target)) return default(Route);
                var planner = new Planner(ledger, target, choices);
                if (!planner.NeedsTeachers) return planner.Current;
                if (city.neighbours_cities != null)
                    foreach (City neighbour in city.neighbours_cities)
                        Connect(ref planner, city, neighbour, Road.Border);
                Connect(ref planner, city, city.kingdom.capital, Road.Capital);
                // Only consecutive hubs connect. A blockade cannot be silently bypassed.
                for (int i = 0; i < silk.Count; i++)
                {
                    if (silk[i].CityId != city.id || silk[i].Disrupted) continue;
                    for (int j = i - 1; j <= i + 1; j += 2)
                    {
                        if (j >= 0 && j < silk.Count && !silk[j].Disrupted)
                            Connect(ref planner, city, World.world.cities.get(silk[j].CityId), Road.Silk,
                                Math.Min(silk[i].Prosperity, silk[j].Prosperity));
                    }
                    break;
                }
                return planner.Current;
            }
        }

        internal static void YearlyTick(int year)
        {
            if (!Ready() || year <= ledger.Year) return;
            var network = new Network();
            var next = new Dictionary<long, Lesson>(ledger.Studies.Count);
            List<City> cities = World.world.cities.list;
            for (int i = 0; i < cities.Count; i++)
            {
                Route route = network.Find(cities[i]);
                if (route.Study.Town <= 0) continue;
                Lesson study = ledger.Settle(route, year);
                if (study.Progress > 0 || route.Occupied) next[study.Town] = study;
            }

            Dictionary<long, Lesson> previous = ledger.Studies;
            ledger.Studies = next;
            ledger.Year = year;
            var retired = new List<long>();
            foreach (var f in ledger.Focus)
            {
                Lesson study;
                City town = World.world.cities.get(f.Value);
                if (!next.TryGetValue(f.Value, out study) || study.Learned || !ValidCity(town) || town.kingdom.id != f.Key)
                    retired.Add(f.Key);
            }
            foreach (long id in retired) ledger.Focus.Remove(id);
            retired.Clear();
            foreach (var grant in ledger.Sponsored)
                if (grant.Value < year) retired.Add(grant.Key);
            foreach (long id in retired) ledger.Sponsored.Remove(id);

            var announced = new HashSet<long>();
            foreach (Lesson study in next.Values)
            {
                if (!study.Learned) continue;
                City city = World.world.cities.get(study.Town);
                if (!ValidCity(city)) continue;
                Lesson old;
                if ((!previous.TryGetValue(study.Town, out old) || !old.Learned || !old.SamePractice(study))
                    && announced.Add(study.Host)) RecordArrival(city, study);
                if (!CK3WarSystem.IsCityOccupied(city)) ApplyGift(city, LocalGift(study.Tradition));
            }
        }

        private static void RecordArrival(City city, Lesson study)
        {
            WanguoCultureRecord rec = CK3WanguoMetaSystem.GetCultureForExchange(city.getCulture());
            if (rec == null || rec.Events == null) return;
            City source = World.world.cities.get(study.Teacher);
            string from = ValidCity(source) ? CK3FolioUI.Short(source.name) : "异乡";
            rec.Events.Add(new WanguoMetaEvent
            {
                Year = study.LearnedYear, Kind = "传习", RelatedId = city.kingdom.id,
                SummaryZh = CK3FolioUI.Short(city.name) + "从" + from + "习得「" + study.Tradition + "」，立坊授徒。"
            });
            if (rec.Events.Count > 16) rec.Events.RemoveAt(0);
        }

        private static void ApplyGift(City city, Gift gift)
        {
            switch (gift)
            {
                case Gift.Wheat: city.addResourcesToRandomStockpile("wheat", 3); break;
                case Gift.Bread: city.addResourcesToRandomStockpile("bread", 2); break;
                case Gift.Peace: CK3UprisingEventSystem.AdjustCityUnrest(city, -2); break;
                case Gift.Interpreter: CK3UprisingEventSystem.AdjustCityUnrest(city, -1); break;
                case Gift.Coin:
                    if (city.leader != null && city.leader.isAlive()) city.leader.addLoot(1);
                    break;
                case Gift.School:
                    if (city.leader != null && city.leader.isAlive()) city.leader.addExperience(3);
                    break;
                case Gift.Drill:
                    if (city.army == null || !city.army.isAlive() || city.army.units == null) break;
                    for (int i = 0; i < Math.Min(3, city.army.units.Count); i++)
                    {
                        Actor actor = city.army.units[i];
                        if (actor != null && actor.isAlive()) actor.addExperience(2);
                    }
                    break;
            }
        }

        private static Route CourtChoice(Kingdom realm)
        {
            Route best = default(Route);
            if (!Ready() || !ValidRealm(realm) || realm.cities == null || World.world.kingdoms == null ||
                World.world.kingdoms.get(realm.id) != realm ||
                (CK3LordPlaySystem.IsActive && CK3LordPlaySystem.GetPlayerKingdom() != realm) ||
                !ledger.CanSponsor(realm.id, Date.getCurrentYear())) return best;
            var network = new Network();
            for (int i = 0; i < realm.cities.Count; i++)
            {
                City city = realm.cities[i];
                if (!ValidCity(city) || city.kingdom != realm) continue;
                Route route = network.Find(city);
                if (route.Open && (!best.Open || route.FirstForCourt(best))) best = route;
            }
            return best;
        }

        internal static bool CanSponsor(Kingdom realm)
        {
            return CanSponsor(realm, out _, out _);
        }

        internal static bool CanSponsor(Kingdom realm, out string preview, out string key)
        {
            key = null;
            preview = "本年已聘师，或暂无通畅的传习路线。可在文化页查验受业城。";
            Route route = CourtChoice(realm);
            if (!route.Open) return false;
            Lesson study = route.Study;
            City city = World.world.cities.get(study.Town);
            if (!ValidCity(city) || city.kingdom != realm) return false;
            Lesson after = study.Advance(CourtProgress, Date.getCurrentYear());
            preview = CK3FolioUI.Short(city.name, 8) + " 习「" + study.Tradition + "」　" +
                study.Progress + "% → " + after.Progress + "%";
            key = study.Town + "|" + study.Teacher + "|" + study.Host + "|" + study.Origin + "|" + study.Tradition;
            return true;
        }

        // The court handles its own price. Re-select a live route before consuming the yearly grant.
        internal static bool TrySponsor(Kingdom realm, out string msg)
        {
            Route route = CourtChoice(realm);
            if (!route.Open)
            {
                msg = "本年已聘师，或境内没有通畅的传习路线。";
                return false;
            }
            int year = Date.getCurrentYear();
            Lesson s;
            City city = World.world.cities.get(route.Study.Town);
            if (!ValidCity(city) || city.kingdom != realm || !ledger.TryFund(realm.id, year, route, out s))
            {
                msg = "受业城已易主。";
                return false;
            }
            if (s.Learned) RecordArrival(city, s);
            CK3InstitutionSystem.NotifyExternalStateChanged();
            msg = CK3FolioUI.Short(city.name) + "延师传授「" + s.Tradition + "」，" +
                (s.Learned ? "已立坊授徒。" : "传习进度升至 " + s.Progress + "%。");
            return true;
        }
    }
}
