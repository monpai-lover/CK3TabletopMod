using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    internal static partial class CK3CultureExchange
    {
        private const string SaveKey = "ck3_culture_exchange_v1";
        private static Ledger ledger;
        private static MapStats loaded;
        private static Network yearlyNetwork;
        private static Dictionary<long, Lesson> spare;

        internal static void OnWorldCleared()
        {
            ledger = null;
            loaded = null;
            yearlyNetwork = null;
            spare = null;
            ResetView();
        }

        internal static void EnsureLoaded()
        {
            if (World.world == null || World.world.map_stats == null || ReferenceEquals(loaded, World.world.map_stats)) return;
            OnWorldCleared();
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
                World.world == null || World.world.map_stats == null || World.world.kingdoms == null || World.world.cities == null ||
                World.world.cities.list == null || World.world.units == null) return false;
            EnsureLoaded();
            return ledger != null;
        }

        private static bool ValidCity(City city)
        {
            return city != null && city.data != null && city.id > 0 && city.isAlive() && !city.isRekt() &&
                World.world.cities.get(city.id) == city && CK3CourtAuthority.Live(city.kingdom);
        }

        private static bool Resident(Actor actor, City city)
        {
            return actor != null && actor.data != null && actor.id > 0 && actor.asset != null &&
                actor.city == city && actor.kingdom == city.kingdom && CK3DynastySystem.TryFindLiveActor(actor.id) == actor;
        }

        private static bool Inhabited(City city)
        {
            if (city.units != null)
                for (int i = 0; i < city.units.Count; i++)
                    if (Resident(city.units[i], city)) return true;
            return false;
        }

        private static bool CanOrder(City target)
        {
            return ValidCity(target) && !CK3WarSystem.IsCityOccupied(target) &&
                CK3CourtAuthority.MayRule(target.kingdom);
        }

        // Compatibility entry for the original culture API. The folio lets the
        // player select both the graduate town and the tradition to retire.
        internal static bool TryHybridize(Culture culture, out string msg)
        {
            msg = "请在本国主文化中选择传统。";
            if (!Ready() || culture == null || culture.data == null || !CK3WanguoMetaSystem.CanReformCulture(culture)) return false;
            WanguoCultureRecord rec = CK3WanguoMetaSystem.GetCultureForExchange(culture);
            if (rec == null || rec.CultureId != culture.id || rec.Traditions == null || rec.Traditions.Length != 3) return false;
            if (rec.HybridCount >= HybridLimit) { msg = "本文化已完成三次融合。"; return false; }

            City chosen = null;
            Reform best = default(Reform);
            foreach (Lesson study in ledger.Studies.Values)
            {
                if (!study.Learned || study.Host != culture.id || !study.EarlierThan(best.Study) ||
                    Array.IndexOf(CK3WanguoMetaSystem.CultureTraditionOptions, study.Tradition) < 0) continue;
                City town = World.world.cities.get(study.Town);
                if (!CanOrder(town) || town.getCulture() != culture || !Inhabited(town)) continue;
                var option = new Reform(study, town.kingdom.id, 2, rec.Traditions[2], rec.HybridCount);
                if (!option.Matches(ledger, town.kingdom.id, culture.id, rec.Traditions, rec.HybridCount, Date.getCurrentYear())) continue;
                chosen = town;
                best = option;
            }
            if (chosen == null) { msg = "请先让本地城邑学成一项外来技艺。"; return false; }
            return Adopt(culture, chosen, best, out msg);
        }

        private static bool Adopt(Culture culture, City town, Reform proposal, out string msg)
        {
            msg = "城邑归属、传习或本地传统已变，请重新核对。";
            if (!Ready() || !CanOrder(town) || town.id != proposal.Study.Town || town.getCulture() != culture ||
                !Inhabited(town) || !CK3WanguoMetaSystem.CanReformCulture(culture)) return false;
            WanguoCultureRecord rec = CK3WanguoMetaSystem.GetCultureForExchange(culture);
            if (rec == null || rec.CultureId != culture.id || !proposal.Matches(ledger, town.kingdom.id, culture.id,
                rec.Traditions, rec.HybridCount, Date.getCurrentYear())) return false;
            if (!CK3WanguoMetaSystem.CompleteHybridization(culture, proposal.Slot, proposal.Study.Tradition,
                CK3FolioUI.Short(town.name), out msg)) return false;
            ledger.Integrate(proposal.Study);
            return true;
        }

        internal static int PolicyAdjustment(int policy)
        {
            return policy == CK3WanguoMetaSystem.EthnicPolicyAutonomy ? 2 :
                policy == CK3WanguoMetaSystem.EthnicPolicyForceAssim ? -2 : 0;
        }

        // Evaluate real borders, the capital, and local residents once per town.
        // Reuse the yearly graph's buffers, never its observations.
        private sealed class Network
        {
            private readonly Dictionary<long, Town> towns = new Dictionary<long, Town>();
            // Each language pair can have different interpreters at different borders.
            private readonly Dictionary<(long, long, long, long), (int, long, string)> mutual =
                new Dictionary<(long, long, long, long), (int, long, string)>();
            private readonly Dictionary<long, Actor> residents = new Dictionary<long, Actor>();
            private List<SilkRoadNode> silk;

            internal Network() { Refresh(); }

            internal int StationProsperity(long city)
            {
                foreach (SilkRoadNode stop in silk)
                    if (stop.CityId == city && !stop.Disrupted) return Math.Min(100, Math.Max(0, stop.Prosperity));
                return -1;
            }

            internal void Refresh()
            {
                towns.Clear();
                mutual.Clear();
                residents.Clear();
                silk = CK3GrandStrategyExtras.GetSilkRoadNodes();
                silk.Sort((a, b) => a.WorldX != b.WorldX ? a.WorldX.CompareTo(b.WorldX) : a.CityId.CompareTo(b.CityId));
            }

            private bool TryTown(City city, out Town town)
            {
                town = default(Town);
                if (city == null || city.data == null || World.world.cities.get(city.id) != city) return false;
                if (towns.TryGetValue(city.id, out town)) return true;
                if (!ValidCity(city) || !Inhabited(city)) return false;
                Culture culture = city.getCulture();
                if (culture == null || culture.data == null || !culture.isAlive() || culture.isRekt() || culture.id <= 0) return false;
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
                    PolicyBonus = PolicyAdjustment(policy)
                };
                towns[city.id] = town;
                return true;
            }

            private (int Percent, long Interpreter, string Channel) Comprehension(
                Language a, Language b, Kingdom left, Kingdom right)
            {
                if (a == null || b == null || a.data == null || b.data == null || !a.isAlive() || !b.isAlive() ||
                    left == null || right == null) return (0, 0, null);
                if (a == b) return (100, 0, "同语同文");
                var key = (Math.Min(a.id, b.id), Math.Max(a.id, b.id), Math.Min(left.id, right.id), Math.Max(left.id, right.id));
                if (!mutual.TryGetValue(key, out var value))
                {
                    int pct = CK3LanguageSchool.RegionalComprehension(a, b, left, right, out Actor speaker, out string reason);
                    mutual[key] = value = (pct, speaker?.id ?? 0, reason);
                }
                return value;
            }

            private void Connect(ref Planner planner, City target, City source, Road road, int prosperity = 0)
            {
                Town from;
                if (source == target || !TryTown(source, out from) || !planner.CanTeach(from)) return;
                bool hostile = target.kingdom != source.kingdom && target.kingdom.isEnemy(source.kingdom);
                if (hostile) return;
                var link = Comprehension(source.getLanguage(), target.getLanguage(), source.kingdom, target.kingdom);
                planner.Offer(from, road, false, link.Percent, prosperity, link.Interpreter, link.Channel);
            }

            // Migrants can teach their own traditions even when the city has no
            // foreign neighbors. One adult represents each origin, independent of unit order.
            private void LocalTeachers(ref Planner planner, City city, Town town)
            {
                List<Actor> people = city.units;
                Culture host = city.getCulture();
                bool localStudents = false;
                for (int i = 0; i < people.Count; i++)
                {
                    Actor person = people[i];
                    if (person == null || person.culture == null) continue;
                    Culture origin = person.culture;
                    if (origin == host)
                    {
                        if (!localStudents && Resident(person, city)) localStudents = true;
                        continue;
                    }
                    Actor prior;
                    if (origin.data != null && origin.id > 0 && origin.isAlive() && !origin.isRekt() &&
                        (!residents.TryGetValue(origin.id, out prior) || (person.data != null && person.id < prior.id)) &&
                        Resident(person, city) && person.isAdult())
                        residents[origin.id] = person;
                }
                if (!localStudents) { residents.Clear(); return; }
                foreach (Actor person in residents.Values)
                {
                    var rec = CK3WanguoMetaSystem.GetCultureForExchange(person.culture);
                    if (rec == null || rec.Traditions == null) continue;
                    var teacher = new Town { Id = person.id, Culture = person.culture.id, Realm = town.Realm,
                        Traditions = rec.Traditions };
                    var link = Comprehension(person.language, city.getLanguage(), city.kingdom, city.kingdom);
                    planner.Offer(teacher, Road.Residents, false, link.Percent, 0, link.Interpreter, link.Channel);
                }
                residents.Clear();
            }

            internal Route Find(City city, List<Route> choices = null)
            {
                Town target;
                if (!TryTown(city, out target)) return default(Route);
                var planner = new Planner(ledger, target, choices);
                if (!planner.NeedsTeachers) return planner.Current;
                bool enrolledElsewhere = planner.Current.Study.Town != 0 && planner.Current.Study.Road != Road.Residents;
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
                // Keep a live intercity course on its chosen road. Only search
                // the city's population for new courses, interruptions and the alternatives menu.
                Route intercity = planner.Current;
                bool continuing = enrolledElsewhere && intercity.Open;
                if (!continuing || choices != null) LocalTeachers(ref planner, city, target);
                return continuing ? intercity : planner.Current;
            }
        }

        internal static void YearlyTick(int year)
        {
            if (!Ready() || year <= ledger.Year) return;
            if (yearlyNetwork == null) yearlyNetwork = new Network();
            else yearlyNetwork.Refresh();
            var next = spare ?? new Dictionary<long, Lesson>(ledger.Studies.Count);
            next.Clear();
            List<City> cities = World.world.cities.list;
            for (int i = 0; i < cities.Count; i++)
            {
                Route route = yearlyNetwork.Find(cities[i]);
                if (route.Study.Town <= 0) continue;
                Lesson study = ledger.Settle(route, year);
                if (study.Progress > 0 || route.Occupied) next[study.Town] = study;
            }

            Dictionary<long, Lesson> previous = ledger.Studies;
            ledger.Studies = next;
            spare = previous;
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

        private static string TeacherName(Lesson study, int length = 10)
        {
            if (study.Road == Road.Residents)
            {
                Actor instructor = CK3DynastySystem.TryFindLiveActor(study.Teacher);
                return instructor != null && instructor.data != null ? CK3FolioUI.Short(instructor.getName(), length) : "故师";
            }
            City teacher = World.world.cities.get(study.Teacher);
            return ValidCity(teacher) ? CK3FolioUI.Short(teacher.name, length) : "故城";
        }

        private static void RecordArrival(City city, Lesson study)
        {
            WanguoCultureRecord rec = CK3WanguoMetaSystem.GetCultureForExchange(city.getCulture());
            if (rec == null || rec.Events == null) return;
            string from = TeacherName(study);
            CK3WanguoMetaSystem.AddMetaEvent(rec.Events, study.LearnedYear, "传习",
                CK3FolioUI.Short(city.name) + "从" + from + "习得「" + study.Tradition + "」，立坊授徒。", city.kingdom.id);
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
                    if (Resident(city.leader, city) && city.leader.money < 99999) city.leader.addMoney(1);
                    break;
                case Gift.School:
                    if (Resident(city.leader, city)) city.leader.addExperience(3);
                    break;
                case Gift.Drill:
                    if (city.army == null || !city.army.isAlive() || city.army.units == null) break;
                    for (int i = 0; i < Math.Min(3, city.army.units.Count); i++)
                    {
                        Actor actor = city.army.units[i];
                        if (Resident(actor, city)) actor.addExperience(2);
                    }
                    break;
            }
        }

        private static Route CourtChoice(Kingdom realm)
        {
            Route best = default(Route);
            if (!Ready() || !CK3CourtAuthority.MayRule(realm) || realm.cities == null ||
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
            return CanSponsor(realm, out preview, out key, out _, out _);
        }

        internal static bool CanSponsor(Kingdom realm, out string preview, out string key,
            out long subject, out long target)
        {
            subject = target = 0;
            key = null;
            preview = "本年已聘师，或暂无通畅的传习路线。可在文化页查验受业城。";
            Route route = CourtChoice(realm);
            if (!route.Open) return false;
            Lesson study = route.Study;
            City city = World.world.cities.get(study.Town);
            if (!ValidCity(city) || city.kingdom != realm) return false;
            subject = study.Host;
            target = study.Town;
            Lesson after = study.Advance(CourtProgress, Date.getCurrentYear());
            preview = CK3FolioUI.Short(city.name, 7) + " 向" + TeacherName(study, 7) + "习「" +
                study.Tradition + "」　" + study.Progress + "% → " + after.Progress + "%";
            key = route.QuoteKey();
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
