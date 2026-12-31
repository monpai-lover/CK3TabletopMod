using System;
using System.Collections.Generic;
using UnityEngine;

namespace CK3TabletopMod
{
    // Adaptation of Cultiway-Reborn's PopulationRegister for the native WorldBox
    // simulation. The save is the interchange format. No generated population
    // multiplier, fake Actor, or dependency on a separate database.
    internal static partial class ResidentWorld
    {
        internal const int Threshold = 3000;
        internal static int Registered { get { return people.Count; } }
        internal static int Drawn { get; private set; }
        internal static bool Enabled { get; private set; }

        internal sealed partial class Town
        {
            internal City City;
            internal bool Unsettled;
            internal long Realm;
            internal int Males, Children, Hungry, Housed;
            internal int Target;
            internal readonly List<Resident> Members = new List<Resident>();
            internal int Count { get { return Members.Count; } }
        }

        static ResidentIndex<Resident> people = new ResidentIndex<Resident>();
        static readonly Dictionary<long, Town> towns = new Dictionary<long, Town>();
        static readonly List<Town> order = new List<Town>();
        static readonly HashSet<long> equipment = new HashSet<long>();
        static readonly Dictionary<long, int> realms = new Dictionary<long, int>();
        static readonly Dictionary<long, int> homes = new Dictionary<long, int>();
        static readonly Dictionary<long, int> families = new Dictionary<long, int>();
        static readonly Dictionary<long, int> cultures = new Dictionary<long, int>();
        static readonly Dictionary<long, int> languages = new Dictionary<long, int>();
        static readonly Dictionary<long, int> religions = new Dictionary<long, int>();
        static readonly Dictionary<long, int> species = new Dictionary<long, int>();
        static readonly HashSet<long> protectedIds = new HashSet<long>();

        internal static void Clear()
        {
            try { FinishSnapshot(true); }
            finally { ReleaseWriter(); }
            PreviousPreviews.Clear();
            readyVitals=null;
            RegisterBook.ConfigureReserve(0);
            Enabled = false;
            Drawn = 0;
            Compressed = 0;
            PlainDeaths = 0;
            DirectBlasts = GroupedVictims = BlastRuns = 0;
            canGroupBlasts=false;
            Resident.ResetPages();
            Details.Reset();
            Notes.Reset();
            // Clear() would keep an index sized for millions of people alive
            // after loading a small map. Drop the backing arrays as well.
            people = new ResidentIndex<Resident>();
            towns.Clear();
            order.Clear();
            equipment.Clear();
            realms.Clear();
            homes.Clear();
            families.Clear();
            residentChildren.Clear();
            childrenLinked = false;
            cultures.Clear();
            languages.Clear();
            religions.Clear();
            species.Clear();
            protectedIds.Clear();
            camps.Clear();
            nextScout = 0;
            ClearTransfers();
            ResidentPacing.Release();
            ResidentDispatch.Clear();
            ResidentRouteQueue.Reset();
            ResidentBuildingVisibility.Clear();
            ResidentViewport.Clear();
            ResidentItems.Clear();
            ResidentFamilies.Clear();
            ResidentSpatialUpdates.Clear();
            ResidentBorders.Clear();
            ResidentHousing.Clear();
            ResidentVegetation.Clear();
            ResidentWildBuildings.Clear();
            ResetSimulation();
            ResetView();
        }

        static partial void ResetView();
        static partial void ResetSimulation();

        static int CountOf(Dictionary<long, int> counts, long id)
        {
            int n;
            return counts.TryGetValue(id, out n) ? n : 0;
        }

        static void Change(Dictionary<long, int> counts, long id, int delta)
        {
            if (id < 0) return;
            int n = CountOf(counts, id) + delta;
            if (n > 0) counts[id] = n;
            else counts.Remove(id);
        }

        internal static Town Get(City city)
        {
            Town t;
            return city != null && city.data != null && towns.TryGetValue(city.id, out t) &&
                t.City == city ? t : null;
        }

        static Town Enroll(City city)
        {
            Town t = Get(city);
            if (t != null) return t;
            t = new Town { City = city, Realm = city.kingdom.id };
            towns.Add(city.id, t);
            order.Add(t);
            return t;
        }

        internal static void Transfer(City city)
        {
            var t = Get(city);
            if (t == null || city.kingdom == null) return;
            long newKingdom = city.isNeutral() ? -1 : city.kingdom.id;
            if (t.Realm == newKingdom) return;
            Change(realms, t.Realm, -t.Count);
            t.Realm = newKingdom;
            Change(realms, t.Realm, t.Count);
        }

        internal static int RealmPopulation(Kingdom realm)
        {
            return realm != null && realm.data != null ? CountOf(realms, realm.id) : 0;
        }

        static void Track(Resident r, int delta)
        {
            var t = r.Home;
            var a = r.Full;
            var g = r.Packed.Group;
            Change(realms, t.Realm, delta);
            Change(families, r.FamilyId, delta);
            if (a != null || r.Packed.Kin != null)
            {
                ChildChanged(a != null ? a.parent_id_1 : r.Packed.Kin.first,delta);
                ChildChanged(a != null ? a.parent_id_2 : r.Packed.Kin.second,delta);
            }
            Change(cultures, a != null ? a.culture : g.Culture, delta);
            Change(languages, a != null ? a.language : g.Language, delta);
            Change(religions, a != null ? a.religion : g.Religion, delta);
            Change(species, a != null ? a.subspecies : g.Subspecies, delta);
            long house = r.House;
            if (house >= 0)
            {
                Change(homes, house, delta);
                t.Housed += delta;
            }
            if (a != null)
            {
                if (a.saved_items != null) foreach (long id in a.saved_items)
                {
                    if (delta > 0) equipment.Add(id);
                    else equipment.Remove(id);
                }
            }
            else if (r.Packed.Gear != null)
            {
                foreach (long id in r.Packed.Gear)
                {
                    if (delta > 0) equipment.Add(id);
                    else equipment.Remove(id);
                }
            }
            if ((a != null ? a.sex : r.Packed.Sex) == ActorSex.Male) t.Males += delta;
            if (r.Child) t.Children += delta;
            if (r.Hungry) t.Hungry += delta;
        }

        static void Add(Town t, ActorData a)
        {
            var sub = World.world.subspecies.get(a.subspecies);
            var r = Resident.Create(t,t.Count,a,
                sub != null && a.getAge() < sub.age_adult,a.nutrition < 30);
            people.Add(a.id, r);
            if(a.parent_id_1>=0 || a.parent_id_2>=0)
                CK3KinRegister.Link(a.id,a.parent_id_1,a.parent_id_2);
            t.Members.Add(r);
            if (r.Index>=t.Conditions.Length) t.ReserveConditions(t.Count);
            else if (r.Index%RegisterBook.Size==0 && r.Index/RegisterBook.Size>=t.Book.OpenPages)
                t.Book.Reserve(t.Count);
            JoinCalendar(t,r.Index,Enabled && !Config.worldLoading ? Date.getMonthsSince(0) : -1);
            r.Address();
            Track(r, 1);
            r.Pack();
        }

        static void Remove(Resident r)
        {
            var t = r.Home;
            r.LeaveAddress();
            Track(r, -1);
            int last = t.Count - 1;
            var moved = t.Members[last];
            people.Remove(r.Full != null ? r.Full.id : r.Packed.Id);
            t.Book.ReplaceWithLast(r.Index,last);
            t.Conditions[r.Index] = t.Conditions[last];
            moved.Index = r.Index;
            t.Members[r.Index] = moved;
            t.Members.RemoveAt(last);
            if (r.Full == null) Compressed--;
            if (r.Journey != null) t.Vacancies = true;
            r.Retire();
            t.City?.setStatusDirty();
        }

        static int Target(int size, int total, int cities)
        {
            int budget = total <= 10000 ? 200 : total <= 100000 ? 300 :
                         total <= 1000000 ? 400 : total <= 10000000 ? 500 : 600;
            return Math.Max(2, (int)Math.Round(budget * (.4 / Math.Max(1, cities) +
                .6 * size / Math.Max(1, total))));
        }

        static bool Special(ActorData a)
        {
            if(CK3Cavalry.ProtectFromCensus(a))return true;
            if (a.favorite || a.custom_name || a.profession != UnitProfession.Unit ||
                a.clan >= 0 || a.army >= 0 || a.plot >= 0 || a.transportID >= 0 ||
                a.id == CK3LordPlaySystem.PlayerActorId || a.kills > 0 || a.level >= 5) return true;
            if (a.saved_traits != null)
                foreach (var trait in a.saved_traits)
                    switch (trait)
                    {
                        case "immortal": case "chosen_one": case "miracle": case "super_health":
                        case "blessed": case "infected": case "plague": case "tumor":
                        case "mush_spores": case "tumor_infection": case "mushSpores": case "madness": case "cursed": case "burning":
                        case "zombie": case "evil": case "voices_in_my_head": return true;
                    }
            return false;
        }

        static bool CanStore(ActorData a)
        {
            if (a == null || a.id < 0 || a.health <= 0 || a.died_time > 0 ||
                a.cityID < 0 || a.civ_kingdom_id < 0 || a.subspecies < 0 ||
                string.IsNullOrEmpty(a.asset_id) || Special(a)) return false;
            var w = World.world;
            var c = w.cities.get(a.cityID);
            if (c == null || c.kingdom == null || c.isNeutral() || c.kingdom.id != a.civ_kingdom_id ||
                c.data.leaderID == a.id || c.kingdom.data.kingID == a.id ||
                CK3SuccessionPatches.GetDesignatedHeirId(c.kingdom) == a.id) return false;
            var sub = w.subspecies.get(a.subspecies);
            var asset = AssetManager.actor_library.get(a.asset_id);
            return sub != null && sub.isSapient() && asset != null && !asset.is_boat && !asset.skip_save &&
                !asset.has_override_sprite && !asset.very_high_flyer &&
                w.GetTile(a.x, a.y) != null;
        }

        static void Protect(long id)
        {
            if (id >= 0) protectedIds.Add(id);
        }

        // Partition before ActorManager allocates its job batches. Stay with the
        // original list if the source is malformed or not a large civ map.
        internal static void Load(List<ActorData> list)
        {
            if (list == null || list.Count < Threshold || !TabletopConfig.Current.PopulationLod ||
                CK3NativeEngine.IsActive || Registered != 0) return;
            var w = World.world;
            long low=long.MaxValue,high=long.MinValue,relations=0;
            var sizes = new Dictionary<long, int>();
            int total = 0, homeless = 0;
            foreach (var a in list)
            {
                if (a == null) return;
                low=Math.Min(low,a.id);
                high=Math.Max(high,a.id);
                // An absent partner can be cleared below. Retain that ID
                // without enlarging the dense range of living residents.
                relations=KinPersonIds.Relatives(relations,a.parent_id_1,a.parent_id_2,a.lover);
                if (a.cityID >= 0 && a.civ_kingdom_id >= 0)
                {
                    Change(sizes, a.cityID, 1);
                    total++;
                }
                else if (UnsettledCitizen(a)) homeless++;
            }
            // A fresh save can contain a large number of independent survivors
            // without a city. Keep small groups entirely in the original AI.
            if (homeless >= 256)
            {
                sizes[-1] = homeless;
                total += homeless;
            }
            if (total < Threshold) return;

            var ids=new ResidentLoadIds(list.Count,low,high);
            foreach (var a in list) if(!ids.Add(a.id))return;

            CK3KinRegister.Reserve(KinPersonIds.Include(relations,high));
            var keep = new HashSet<long>();
            var quota = new Dictionary<long, int>();
            var royals = new HashSet<long>();
            foreach (var a in list)
            {
                // A quicksave can omit a just-deceased spouse before the
                // following simulation tick has cleared the survivor's ID.
                if (a.lover >= 0 && !ids.Contains(a.lover)) a.lover = -1;
                if (a.clan >= 0 || a.profession == UnitProfession.King ||
                    a.profession == UnitProfession.Leader || a.favorite)
                {
                    royals.Add(a.id);
                    Protect(a.parent_id_1);
                    Protect(a.parent_id_2);
                    Protect(a.lover);
                }
            }
            foreach (var a in list)
            {
                if (royals.Contains(a.parent_id_1) || royals.Contains(a.parent_id_2))
                    Protect(a.id);
                bool free = homeless >= 256 && a.cityID == -1 && UnsettledCitizen(a);
                if (protectedIds.Contains(a.id) || (!free && !CanStore(a)))
                {
                    keep.Add(a.id);
                    if (a.lover >= 0) keep.Add(a.lover);
                    continue;
                }
                if (total >= 100000) continue;
                int n = CountOf(sizes, a.cityID);
                if (n <= 12 || CountOf(quota, a.cityID) < (free ? ScoutLimit/2 : Target(n, total, sizes.Count)))
                {
                    // -1 is a valid bucket here. Change() intentionally
                    // ignores negative IDs in the affiliation ledgers.
                    quota[a.cityID] = CountOf(quota, a.cityID) + 1;
                    keep.Add(a.id);
                    if (a.lover >= 0) keep.Add(a.lover);
                }
            }
            if (total >= 100000) CompleteRoster(list,sizes,keep,total);
            // Keep partners together, including one-sided links from older saves.
            foreach (var a in list)
                if (a.lover >= 0 && keep.Contains(a.lover)) keep.Add(a.id);

            // Store in city order even when the source alternates between
            // distant cities. Monthly reviews then walk neighbouring memory.
            var byCity = new Dictionary<long,List<ActorData>>();
            var orderedCities = new List<long>();
            long firstId=long.MaxValue, lastId=long.MinValue;
            int nativeCount=0;
            for(int i=0;i<list.Count;i++)
            {
                var a=list[i];
                if (keep.Contains(a.id))
                {
                    if(nativeCount!=i)list[nativeCount]=a;
                    nativeCount++;
                    continue;
                }
                firstId=Math.Min(firstId,a.id);
                lastId=Math.Max(lastId,a.id);
                List<ActorData> members;
                if (!byCity.TryGetValue(a.cityID,out members))
                {
                    members = new List<ActorData>(sizes[a.cityID]);
                    byCity.Add(a.cityID,members);
                    orderedCities.Add(a.cityID);
                }
                members.Add(a);
            }
            // Keep the original native order. Release the old references
            // here and then each town list after packing it, so the native
            // rows need not survive the entire load alongside the register.
            int incoming=list.Count-nativeCount;
            KeepNative(list,nativeCount);
            people = new ResidentIndex<Resident>(incoming,firstId,lastId);
            foreach (long cityId in orderedCities)
            {
                var t = cityId == -1 ? NewCamp() : Enroll(w.cities.get(cityId));
                t.Target = Target(sizes[cityId], total, sizes.Count);
                var records = byCity[cityId];
                t.Members.Capacity = records.Count + 32;
                t.ReserveConditions(records.Count);
                for (int i = 0; i < records.Count; i++) Add(t,records[i]);
                byCity.Remove(cityId);
            }
            Enabled = true;
            Debug.Log("[CK3 LOD] loaded " + list.Count + " actors, " + Registered +
                      " individual residents in " + towns.Count + " cities.");
        }

        internal static void Save(SavedMap map)
        {
            if (Registered == 0) return;
            var all = map.actors_data;
            // A death in this frame is already omitted by SavedMap.create,
            // but vanilla clears the survivor's lover on the next cleanup.
            // Validate only the links whose target won't be serialized.
            var active = new HashSet<long>();
            foreach (var a in all) active.Add(a.id);
            foreach (var a in all)
                if (a.lover >= 0 && !active.Contains(a.lover) && !people.ContainsKey(a.lover))
                    a.lover = -1;
            if (AutoScope.request)
            {
                AutoScope.request = false;
                var stream = new AutoList(all,active);
                map.actors_data = stream;
                map.mapStats.population = stream.Total;
                return;
            }
            if (all.Capacity < all.Count + Registered) all.Capacity = all.Count + Registered;
            foreach (var t in order)
            {
                Transfer(t.City);
                foreach (var r in t.Members)
                {
                    var a = r.Export();
                    a.cityID = t.Unsettled ? -1 : t.City.id;
                    a.civ_kingdom_id = t.Realm;
                    if (a.lover >= 0 && !active.Contains(a.lover) && !people.ContainsKey(a.lover))
                        a.lover = -1;
                    all.Add(a);
                }
            }
            map.mapStats.population = all.Count;
        }

        internal static int InHouse(Building b)
        {
            return b.data != null ? CountOf(homes,b.id) : 0;
        }

        internal static bool HasItem(long id) { return equipment.Contains(id); }

        // Called at the end of each affected manager's rebuild. WorldBox may
        // rebuild these on parallel workers. Read only that manager's index.
        internal static void KeepFamilies()
        {
            foreach (long id in families.Keys) World.world.families.get(id)?.preserveAlive();
        }

        internal static void KeepCultures()
        {
            foreach (long id in cultures.Keys) World.world.cultures.get(id)?.preserveAlive();
        }

        internal static void KeepReligions()
        {
            foreach (long id in religions.Keys) World.world.religions.get(id)?.preserveAlive();
        }

        internal static void KeepLanguages()
        {
            foreach (long id in languages.Keys) World.world.languages.get(id)?.preserveAlive();
        }

        internal static void KeepSpecies()
        {
            foreach (long id in species.Keys) World.world.subspecies.get(id)?.preserveAlive();
        }
    }
}
