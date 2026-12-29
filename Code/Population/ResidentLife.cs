using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        internal sealed partial class Town
        {
            internal int Review;
            internal int FarmCursor;
            internal readonly Queue<WorldTile> Fields = new Queue<WorldTile>();
            internal double NextAlarm;
        }

        static bool allowGrowth, plainCensus;
        static int simulationEpoch, decayInterval, settlementMonth;
        // Full records with rare backgrounds still share the current species'
        // metabolic and lifetime values. Resolve collisions by refreshing the
        // slot. No reference to this cache ever enters a packed identity.
        static readonly Origin[] fullSpecies = new Origin[1024];

        static Origin FullStats(long species)
        {
            int slot = (int)(species & (fullSpecies.Length-1));
            var entry = fullSpecies[slot];
            if (entry == null) fullSpecies[slot] = entry = new Origin { Epoch = -1 };
            if (entry.Subspecies != species)
            {
                entry.Subspecies = species;
                entry.Epoch = -1;
            }
            return entry;
        }
        static bool ageLaw, hungerLaw;
        static int reviewTown, checkGrowth, lastRestFrame;
        static double nextReview, lastWorldTime, nextExpiry;
        static readonly List<long> expired = new List<long>();
        internal static long Settled { get; private set; }
        internal static long Meals { get; private set; }
        internal static long Births { get; private set; }
        internal static long Deaths { get; private set; }
        internal static long BagMeals { get; private set; }
        internal static long Starved { get; private set; }
        internal static long Aged { get; private set; }
        internal static long Harvests { get; private set; }

        static partial void ResetSimulation()
        {
            Array.Clear(fullSpecies,0,fullSpecies.Length);
            nextPlan.Clear();
            DelayedPlans = 0;
            allowGrowth = plainCensus = plainMeals = false;
            reviewTown = checkGrowth = 0;
            lastRestFrame = -1;
            nextReview = lastWorldTime = nextExpiry = 0;
            ClearCalendar();
            expired.Clear();
            Settled = Meals = Births = Deaths = Harvests = BagMeals = Starved = Aged = 0;
        }

        internal static void BeginLife()
        {
            allowGrowth = TabletopConfig.Current.PopulationLod && !CK3NativeEngine.IsActive;
            lastWorldTime = World.world.getCurWorldTime();
            int month = Date.getMonthsSince(0);
            BeginCalendar(month);
            if (Enabled)
            {
                StartLod();
                PrepareCommonEffects();
                PrepareAnnual();
                PreparePersistence();
                PrepareVitals();
            }
        }

        static void StartLod()
        {
            Enabled = true;
            plainCensus=ResidentGrid.Unmodified(typeof(City),nameof(City.getPopulationPeople));
            plainMeals=AssetManager.resources?.GetType()==typeof(ResourceLibrary) &&
                ResidentGrid.Unmodified(typeof(Subspecies),nameof(Subspecies.getAllowedFoodByDiet)) &&
                ResidentGrid.Unmodified(typeof(ResourceLibrary),"get");
            LinkChildren();
            ResidentSpatialUpdates.SpreadInitialTimers();
            ResidentItems.AnyFavorite();
            ResidentViewport.Prepare(World.world.zone_calculator, World.world.map_chunk_manager?.chunks);
            checkGrowth = 0;
            nextReview = lastWorldTime;
            nextExpiry = lastWorldTime + 5;
        }

        static void Grow()
        {
            var w = World.world;
            if (!allowGrowth || w.units.Count < Threshold || (++checkGrowth & 63) != 0) return;
            var cities = w.cities.list;
            int total = 0;
            for (int i = 0; i < cities.Count; i++)
                if (cities[i].isAlive()) total += cities[i].units.Count;
            if (total < Threshold) return;
            StartLod();
            Debug.Log("[CK3 LOD] activating for a growing world of " + total + " citizens.");
        }

        // A city with no surviving native citizen must not become an empty
        // shell. Mobilise local residents when danger reaches their own city.
        static void Review(Town town, double now)
        {
            City city = town.City;
            if (town.Unsettled) { ReviewCamp(town,now); return; }
            if (city == null || city.data == null || !city.isAlive()) return;
            Transfer(city);
            int count = city.units.Count + Pending(city);
            if (town.Count > 0 && town.Realm < 0)
            {
                ReleaseTown(city);
                return;
            }
            bool alert = city.isInDanger() || city.isGettingCaptured();
            int reserve = alert ? town.Target + Math.Min(32, (int)Math.Sqrt(town.Count)) : town.Target;
            if (count < reserve && town.Count > 0 && now >= town.NextAlarm)
            {
                town.NextAlarm = now + .5;
                var person = town.Members[(int)(Mix(city.id + (long)(now * 10)) % (uint)town.Count)];
                var tile = World.world.GetTile(person.Data.x, person.Data.y);
                if (!Walkable(tile,city)) tile = city.getTile();
                if (tile != null) Admit(person,tile,tile.pos,alert ? 15 : 45);
                return;
            }
            if (alert || count <= reserve + 2 || city.units.Count == 0 || lastRestFrame == Time.frameCount) return;
            int checks = Math.Min(5,city.units.Count);
            for (int k = 0; k < checks; k++)
            {
                if (town.Review >= city.units.Count) town.Review = 0;
                Actor actor = city.units[town.Review++];
                if (!TryRest(actor,now)) continue;
                lastRestFrame = Time.frameCount;
                break;
            }
        }

        internal static void Tick()
        {
            var w = World.world;
            if (w == null || Config.worldLoading || CK3NativeEngine.IsActive || w.isPaused()) return;
            double now = w.getCurWorldTime();
            if (now <= lastWorldTime) return;
            double elapsed = now - lastWorldTime;
            lastWorldTime = now;
            Resident.Advance();
            if(RegisterBook.PendingPages>0 && WaitingForDisk==0)RegisterBook.Reclaim();
            if (!Enabled)
            {
                Grow();
                if (!Enabled) return;
            }
            ResidentFavorites.Step(w.items);
            int month = Date.getMonthsSince(0);
            var cities = w.cities.list;
            if (cities.Count > 0)
            {
                // Track newly founded cities without traversing the entire
                // population every tick.
                if (checkGrowth >= cities.Count) checkGrowth = 0;
                City fresh = cities[checkGrowth++];
                if (fresh != null && fresh.isAlive() && fresh.kingdom != null && !fresh.isNeutral() &&
                    fresh.units.Count > 12 && Get(fresh) == null)
                {
                    var t = Enroll(fresh);
                    t.LastMonth = month;
                    t.Target = Target(fresh.units.Count, Registered + w.units.Count,cities.Count);
                }
            }
            if (order.Count == 0) return;
            MaintainStreets(now);
            if (now >= nextExpiry)
            {
                nextExpiry = now + 5;
                ExpirePlans(now);
                expired.Clear();
                foreach (var pair in visits)
                    if (pair.Value <= now || w.units.get(pair.Key) == null) expired.Add(pair.Key);
                foreach (long id in expired) { visits.Remove(id); hoverVisits.Remove(id); }
            }

            if (now >= nextReview)
            {
                nextReview = now + .02;
                for (int i = 0; i < Math.Min(3,order.Count); i++)
                {
                    if (reviewTown >= order.Count) reviewTown = 0;
                    Review(order[reviewTown++],now);
                }
            }
            RunCalendar(month,elapsed);
        }

        static void PrepareSettlement()
        {
            simulationEpoch++;
            settlementMonth = (int)Math.Floor(World.world.getCurWorldTime()/5.0);
            decayInterval = Math.Max(1, (int)Math.Round(SimGlobals.m.interval_nutrition_decay / 5f));
            ageLaw = WorldLawLibrary.world_law_old_age.isEnabled();
            hungerLaw = WorldLawLibrary.world_law_hunger.isEnabled();
        }

        static void Produce(Town t)
        {
            City c = t.City;
            if (c.isInDanger() || !c.hasStorages()) return;
            int workers = Math.Max(0, t.Count - t.Children - t.Hungry / 2);
            if (workers == 0) return;
            // Only take real ripe, unreserved crops. Native workers retain
            // priority. Bread is made from wheat in the same city's stockpile.
            int harvest = Math.Min(8, 1 + workers / 180);
            int plantCount = Math.Min(harvest,t.Fields.Count);
            for (int i = 0; i < plantCount; i++)
            {
                var field = t.Fields.Dequeue();
                if (field.zone.city != c || field.Type != TopTileLibrary.field || field.isOnFire() ||
                    field.hasBuilding() || field.isTargeted()) continue;
                World.world.buildings.addBuilding("wheat",field);
            }
            // The vanilla calculated_grown_wheat cache only covers tiles near
            // the mill. Existing fields elsewhere inside the town still grow.
            var wheat = AssetManager.resources.get("wheat");
            if (wheat != null && c.hasSpaceForResourceInStockpile(wheat))
            {
                int zones = Math.Min(12,c.zones.Count);
                for (int i = 0; i < zones && harvest > 0; i++)
                {
                    if (t.FarmCursor >= c.zones.Count) t.FarmCursor = 0;
                    var zone = c.zones[t.FarmCursor++];
                    foreach (var plant in zone.buildings_all)
                    {
                        if (plant.asset == null || !plant.asset.wheat || !plant.isUsable() || plant.isOnRemove() ||
                            plant.component_wheat == null || !plant.component_wheat.isMaxLevel()) continue;
                        var tile = plant.current_tile;
                        if (tile == null || tile.zone != zone || tile.building != plant || tile.isTargeted() ||
                            tile.isOnFire() || !c.hasSpaceForResourceInStockpile(wheat)) continue;
                        if (c.addResourcesToRandomStockpile("wheat",1) <= 0) continue;
                        plant.extractResources(null);
                        if (tile.Type == TopTileLibrary.field) t.Fields.Enqueue(tile);
                        Harvests++;
                        if (--harvest == 0) break;
                    }
                }
            }
            int flour = Math.Min(1 + workers / 60,c.getResourcesAmount("wheat"));
            if (flour <= 0) return;
            int stock = c.getResourcesAmount("bread");
            c.addResourcesToRandomStockpile("bread",flour);
            int baked = c.getResourcesAmount("bread") - stock;
            if (baked > 0) c.takeResource("wheat",baked);
        }

        // Never generate provisions. A resident with actual food in their
        // ActorBag can eat it before asking a city for a unit of food. Apply
        // the live diet and item values. Ineligible goods stay in the bag.
        static int EatFromBag(Resident person, Subspecies species)
        {
            var data = person.Full;
            string item = null;
            if (data == null)
            {
                if (person.Body.StockCount <= 0) return 0;
                item = person.Packed.StockId;
            }
            else if (data.inventory?.dict == null || data.inventory.dict.Count == 0) return 0;

            var allowed = species.getAllowedFoodByDiet();
            if (allowed == null || allowed.Count == 0) return 0;
            if (data != null)
            {
                foreach (var entry in data.inventory.dict)
                {
                    if (entry.Key != entry.Value.id || entry.Value.amount <= 0 || !allowed.Contains(entry.Key)) continue;
                    var resource = AssetManager.resources.get(entry.Key);
                    if (resource == null || !resource.food || resource.restore_nutrition <= 0) continue;
                    item = entry.Key;
                    break;
                }
            }
            if (item == null || !allowed.Contains(item)) return 0;
            var meal = AssetManager.resources.get(item);
            if (meal == null || !meal.food || meal.restore_nutrition <= 0) return 0;
            if (data == null)
            {
                person.Body.ConsumeOne();
            }
            else
            {
                data.inventory = data.inventory.remove(item,1);
                data.food_consumed++;
            }
            BagMeals++;
            Meals++;
            return meal.restore_nutrition;
        }

        static void Settle(Resident r, int month)
        {
            var t = r.Home;
            var a = r.Full;
            ref readonly var p = ref r.Packed;
            ref var body = ref r.Body;
            var identity = p.Group;
            var group = a != null ? FullStats(a.subspecies) :
                identity.Slot < t.Origins.Count && ReferenceEquals(t.Origins[identity.Slot].Identity,identity) ?
                t.Origins[identity.Slot] : FullStats(identity.Subspecies);
            if (group.Epoch != simulationEpoch) group.Refresh();
            var w = World.world;
            var sub = group.Species;
            if (sub == null) return;
            long id = a != null ? a.id : p.Id;
            uint seed = a != null ? Mix(id) : p.Seed;
            bool year = ageLaw && (month + seed % 12) % 12 == 0;
            bool family = (month + seed) % 96 == 0 && (a != null
                ? a.sex == ActorSex.Female && a.lover >= 0
                : p.Sex == ActorSex.Female && p.Lover >= 0);
            int age = year || r.Child || family
                ? (a != null ? a.getAge() : Date.getYearsSince(p.Born) + p.Years) : 0;
            if (r.Child && age >= group.Adult)
            {
                r.Child = false;
                if (a == null) body.FastFlags &= 0xfb;
                t.Children--;
            }
            if (year && OldAge(id,month,age,group.Life))
            {
                Die(r,AttackType.Age);
                return;
            }

            if ((month + seed) % decayInterval == 0 && sub.needs_food)
            {
                int capacity = group.Capacity;
                if (capacity > 0)
                {
                    int rate = group.Metabolism;
                    int nutrition = Math.Max(0,(a != null ? a.nutrition : body.Nutrition) - rate);
                    float hungryAt = group.HungryAt;
                    string favorite = a != null ? a.favorite_food : p.History?.Food;
                    int carried = nutrition <= hungryAt ? EatFromBag(r,sub) : 0;
                    if (carried > 0) nutrition = (int)Math.Min((long)capacity,(long)nutrition+carried);
                    else if (!t.Unsettled && nutrition <= hungryAt &&
                        (group.EmptyAt != t || !string.IsNullOrEmpty(favorite)) && t.City.hasStorages())
                    {
                        var food = t.City.getFoodItem(sub,favorite);
                        if (food != null && food.restore_nutrition > 0 && t.City.getResourcesAmount(food.id) > 0)
                        {
                            t.City.eatFoodItem(food.id);
                            nutrition = Math.Min(capacity,nutrition + food.restore_nutrition);
                            if (a != null) a.food_consumed++;
                            else body.Meals++;
                            Meals++;
                        }
                        else if (food == null && string.IsNullOrEmpty(favorite)) group.EmptyAt = t;
                    }
                    if (a != null) a.nutrition = nutrition;
                    else body.Nutrition = nutrition;
                    bool hungry = nutrition <= hungryAt;
                    if (r.Hungry != hungry)
                    {
                        t.Hungry += hungry ? 1 : -1;
                        r.Hungry = hungry;
                        if (a == null) body.FastFlags = (byte)((body.FastFlags & 0xfe) | (hungry ? 1 : 0));
                    }
                    if (nutrition == 0 && hungerLaw)
                    {
                        int damage = group.Damage;
                        int remaining = a != null ? (a.health -= damage) : (body.Health -= damage);
                        if (remaining <= 0) { Die(r,AttackType.Starvation); return; }
                    }
                }
            }

            long home = r.House;
            if (home >= 0)
            {
                var house = w.buildings.get(home);
                if (house == null || !house.isUsable() || house.isAbandoned() || house.city != t.City)
                {
                    Change(homes,home,-1);
                    r.House = -1;
                    r.Address();
                    t.Housed--;
                }
            }
            if (family && !r.Child && !r.Hungry && age >= sub.age_breeding && age <= sub.age_breeding + 38)
                FamilyEvent(r,sub);
        }

        static void FamilyEvent(Resident r, Subspecies sub)
        {
            var town = r.Home;
            var city = town.City;
            if (town.Unsettled || !WorldLawLibrary.world_law_civ_babies.isEnabled() || city.hasReachedWorldLawLimit() ||
                city.isInDanger() || city.getPopulationPeople() >= city.status.housing_total ||
                sub.hasReachedPopulationLimit()) return;
            var a = r.Data;
            Resident partner;
            if (!people.TryGetValue(a.lover,out partner) || partner.Home != town || partner.Child ||
                partner.Hungry || partner.Data.lover != a.id || partner.Data.subspecies != a.subspecies ||
                partner.Data.getAge() < sub.age_breeding) return;
            var b = partner.Data;
            int cost = SimGlobals.m.nutrition_cost_new_baby;
            if (a.nutrition <= cost || b.nutrition <= cost) return;
            var w = World.world;
            long id = w.map_stats.getNextId("unit");
            while (people.ContainsKey(id) || w.units.get(id) != null) id = w.map_stats.getNextId("unit");
            var baby = new ActorData
            {
                id = id, created_time = w.getCurWorldTime(), age_overgrowth = 0, asset_id = a.asset_id,
                x = a.x, y = a.y, cityID = city.id, civ_kingdom_id = town.Realm, subspecies = a.subspecies,
                culture = a.culture, language = a.language, religion = a.religion, family = a.family, ancestor_family = a.family,
                sex = (Mix(id) & 1) == 0 ? ActorSex.Female : ActorSex.Male,
                parent_id_1 = a.id, parent_id_2 = b.id, generation = Math.Max(a.generation,b.generation) + 1,
                phenotype_index = a.phenotype_index, phenotype_shade = a.phenotype_shade,
                health = Math.Max(1,(int)sub.base_stats["health"]), nutrition = SimGlobals.m.nutrition_start_level_baby,
                happiness = 80, profession = UnitProfession.Unit, saved_traits = new List<string>()
            };
            foreach (var trait in sub.getActorBirthTraits().getTraits()) baby.saved_traits.Add(trait.id);
            a.nutrition -= cost;
            b.nutrition -= cost;
            a.births++;
            b.births++;
            CK3KinRegister.RecordBirth(baby,city.id,city.name);
            CK3DynastySystem.NameResidentBaby(baby);
            Add(town,baby);
            w.map_stats.creaturesBorn++;
            w.game_stats.data.creaturesBorn++;
            city.increaseBirths();
            city.kingdom.increaseBirths();
            sub.increaseBirths();
            w.families.get(a.family)?.increaseBirths();
            Births++;
        }

        static long PlainDeaths;

        static void EndPartnership(long id,long lover)
        {
            if (lover>=0 && people.TryGetValue(lover,out var partner))
                partner.ForgetPartner(id);
        }

        internal readonly partial struct Resident
        {
            internal void ForgetPartner(long id)
            {
                var page=Checked;
                int at=Offset;
                var data=page.Person(at);
                if(data!=null)
                {
                    if(data.lover==id)data.lover=-1;
                    return;
                }
                var town=page.Owners==null ? page.Primary : page.Owners[at];
                int index=page.Rows[at].Index;
                if(town.Book.Read(index).Lover!=id)return;
                town.Book.Touch(index).Lover=-1;
                // Clear the partner flag and its eight-year phase.
                town.Conditions[index].FastFlags&=0x17;
            }
        }

        static void Die(Resident r, AttackType cause)
        {
            if (!r.TryPlainDeath(cause)) DieDetailed(r,cause);
        }

        static void DieDetailed(Resident r, AttackType cause)
        {
            var a = r.Full;
            long id = a != null ? a.id : r.Packed.Id;
            long lover = a != null ? a.lover : r.Packed.Lover;
            long sub = a != null ? a.subspecies : r.Packed.Group.Subspecies;
            long religion = a != null ? a.religion : r.Packed.Group.Religion;
            var t = r.Home;
            var w = World.world;
            KinLoss(r,cause);
            EndPartnership(id,lover);
            long family = r.FamilyId;
            var gear = a == null ? r.Packed.Gear : null;
            Remove(r);
            if (a?.saved_items != null && a.saved_items.Count > 0) ResidentItems.Release(w.items,a.saved_items);
            else if (gear != null) ResidentItems.Release(w.items,gear);
            if (family >= 0 && !families.ContainsKey(family)) w.families.setDirtyUnits(w.families.get(family));
            RecordDeath(t,sub,religion,cause);
        }

        static void RecordDeath(Town t,long sub,long religion,AttackType cause)
        {
            var w=World.world;
            t.City?.increaseDeaths(cause);
            t.City?.kingdom?.increaseDeaths(cause);
            w.subspecies.get(sub)?.increaseDeaths(cause);
            w.religions.get(religion)?.increaseDeaths(cause);
            w.game_stats.data.creaturesDied++;
            w.map_stats.deaths++;
            if (cause == AttackType.Age) w.map_stats.deaths_age++;
            else if (cause == AttackType.Starvation) w.map_stats.deaths_hunger++;
            else if (cause == AttackType.Fire) w.map_stats.deaths_fire++;
            else if (cause == AttackType.Explosion) w.map_stats.deaths_explosion++;
            else if (cause == AttackType.Divine) w.map_stats.deaths_divine++;
            else w.map_stats.deaths_other++;
            Deaths++;
            if (cause == AttackType.Starvation) Starved++;
            if (cause == AttackType.Age) Aged++;
        }

        // City.update considers only the native unit list. If the last
        // active representative dies between reviews, replenish immediately
        // before the city could be declared uninhabited.
        internal static bool Refill(City city)
        {
            var t = Get(city);
            if (t == null || t.Count == 0 || !city.isAlive() || city.isNeutral() ||
                !city.hasZones() || city.kingdom == null) return false;
            if (Pending(city) > 0) return true;
            for (int i = t.Count - 1; i >= 0; i--)
            {
                var person = t.Members[i];
                var tile = HomeTile(person);
                if (tile != null && Admit(person,tile,tile.pos,45) != null) return true;
            }
            return false;
        }

        // All global species, family, inventory and partner indices key off
        // the same people after a change of city. Preserve those references,
        // including the compressed entries, and move only the local indices.
        static void Relocate(Town source, Town target)
        {
            Transfer(target.City);
            if (source.Realm != target.Realm)
            {
                Change(realms,source.Realm,-source.Count);
                Change(realms,target.Realm,source.Count);
            }
            int count = source.Count;
            if (target.Members.Capacity < target.Count+count)
                target.Members.Capacity = target.Count+count+32;
            target.ReserveConditions(target.Count+count);
            Array.Copy(source.Conditions,0,target.Conditions,target.Count,count);
            target.Males += source.Males;
            target.Children += source.Children;
            target.Hungry += source.Hungry;
            var centre = target.City.getTile();
            var paths = target.Streets;
            for (int i = 0; i < count; i++)
            {
                var r = source.Members[i];
                // Arrivals use existing public entrances instead of stacking
                // the entire population on one tile in the new city.
                var place = centre;
                if (paths.Count > 0)
                {
                    var start = paths[(int)(r.Seed % (uint)paths.Count)].Path[0];
                    if (Walkable(start,target.City)) place = start;
                }
                r.Journey = null;
                r.NextHere = r.PrevAt = r.NextAt = default(Resident);
                r.PlaceId = -2;
                target.Book.Set(target.Count,r.Packed);
                r.Home = target;
                r.Index = target.Count;
                // The packed origin still belongs to the old city's table.
                // Leave it intact, but never index the new table with its slot.
                target.Conditions[r.Index].Slot = byte.MaxValue;
                target.Members.Add(r);
                if (r.House >= 0) Change(homes,r.House,-1);
                r.House = -1;
                if (r.Full != null)
                {
                    var a = r.Full;
                    a.cityID = target.City.id;
                    a.civ_kingdom_id = target.Realm;
                }
                r.PositionAt(place);
            }
            MergeCalendar(source,target,target.Count-count,Date.getMonthsSince(0));
            source.Addresses.Clear();
            source.Occupants.Clear();
            source.Members.Clear();
            source.Book.Reset();
            source.Conditions = Array.Empty<Vitals>();
            source.Males = source.Hungry = source.Children = source.Housed = 0;
            target.Stale = true;
            target.City.setStatusDirty();
            source.City.setStatusDirty();
        }

        // Retain same-realm civilians when a settlement is destroyed. If no
        // settlement remains, let the native AI seek a new home in waves.
        internal static void ReleaseTown(City city)
        {
            var t = Get(city);
            if (t == null) return;
            City destination = null;
            long realm = t.Realm >= 0 ? t.Realm : city.data.last_kingdom_id;
            foreach (var other in World.world.cities.list)
                if (other != city && other.isAlive() && other.kingdom != null && other.kingdom.id == realm &&
                    other.hasZones() && other.getTile() != null)
                {
                    destination = other;
                    break;
                }
            Town target = destination == null ? null : Enroll(destination);
            if (target != null && target.LastMonth < 0)
            {
                target.LastMonth = Date.getMonthsSince(0);
                target.Target = 2;
            }
            if (target != null) Relocate(t,target);
            towns.Remove(city.id);
            if (t.Count == 0) order.Remove(t);
            else Displace(t);
            t.Streets.Clear();
        }
    }

    [HarmonyPatch(typeof(MapBox), "updateSimulation")]
    internal static class ResidentSimulation
    {
        static void Postfix() { ResidentWorld.Tick(); }
    }

    [HarmonyPatch(typeof(City), "turnCityToNeutral")]
    internal static class ResidentReserve
    {
        static bool Prefix(City __instance)
        {
            return !ResidentWorld.Enabled || Config.worldLoading || !ResidentWorld.Refill(__instance);
        }
    }

    [HarmonyPatch(typeof(City), nameof(City.destroyCity))]
    internal static class ResidentEvacuation
    {
        static void Prefix(City __instance)
        {
            if (ResidentWorld.Enabled && !Config.worldLoading) ResidentWorld.ReleaseTown(__instance);
        }
    }
}
