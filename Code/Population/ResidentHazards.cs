using System;
using System.Collections.Generic;
using HarmonyLib;

namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        internal sealed partial class Town
        {
            internal double SampledAt = -1;
            internal bool FireOnly;
            internal int FixedShelters;
            internal ShelterTable Shelters;
            internal int TableUses;
            internal readonly Dictionary<int,Resident> Occupants = new Dictionary<int,Resident>();
            internal readonly Dictionary<int,Resident> Addresses = new Dictionary<int,Resident>();
            internal readonly HashSet<int> Invalid = new HashSet<int>();
        }

        // Store the linked list directly on residents, so there is neither a
        // collection per tile nor a linear search on an admission or death.
        // -1 holds people whose location depends on the current house state.
        internal readonly partial struct Resident
        {
            internal int CurrentPlace()
            {
                if (House >= 0) return -1;
                var tile = Full != null ? World.world.GetTile(Full.x,Full.y) :
                    World.world.GetTile(Packed.X,Packed.Y);
                return tile != null ? tile.tile_id : -1;
            }

            internal void Address()
            {
                int location = CurrentPlace();
                if (location!=PlaceId) ChangeAddress(location);
            }

            void ChangeAddress(int location)
            {
                if (PlaceId != -2) LeaveAddress();
                var book = Home.Addresses;
                Home.SampledAt = -1;
                PlaceId = location;
                if (book.TryGetValue(location,out NextAt)) NextAt.PrevAt = this;
                book[location] = this;
            }

            internal void LeaveAddress()
            {
                ref var row=ref Row;
                var prev=row.PrevAt;
                var next=row.NextAt;
                if (!prev.Empty) prev.NextAt=next;
                else if (!next.Empty) Home.Addresses[row.PlaceId]=next;
                else Home.Addresses.Remove(row.PlaceId);
                if (!next.Empty) next.PrevAt=prev;
                row.NextAt=row.PrevAt=default(Resident);
                row.PlaceId=-2;
            }
        }

        static bool ValidHome(WorldTile tile, City c)
        {
            if (tile == null || tile.zone.city != c) return false;
            var type = tile.Type;
            return type != null && type.ground && !type.liquid && !type.block && !type.lava;
        }

        // Resolve one location per ID. A pedestrian cannot be hit a second
        // time at home by the same blast. Only an affected town takes this
        // snapshot, once per simulation step, no matter how many tiles burn.
        static WorldTile HomeTile(Resident r)
        {
            var a = r.Full;
            var c = r.Home.City;
            var w = World.world;
            if (r.House >= 0)
            {
                var b = w.buildings.get(r.House);
                if (b != null && b.current_tile != null && b.city == c && b.isUsable()) return b.current_tile;
            }
            var tile = a != null ? w.GetTile(a.x,a.y) : w.GetTile(r.Packed.X,r.Packed.Y);
            if (r.Home.Unsettled) return tile;
            if (ValidHome(tile,c)) return tile;
            return Shelter(c,Mix(a != null ? a.id : r.Packed.Id));
        }

        static WorldTile Shelter(City c,uint seed)
        {
            if (c.zones.Count == 0) return c.getTile();
            for (int i = 0; i < 8; i++)
            {
                var z = c.zones[(int)(seed % (uint)c.zones.Count)];
                var candidate = z.tiles[(seed >> 16) % (uint)z.tiles.Length];
                if (Walkable(candidate,c)) return candidate;
                seed = Mix(seed + 31);
            }
            return c.getTile();
        }

        internal readonly partial struct Resident
        {
            // A lost fixed address has already failed the tile test. Its
            // packed household has no building and stores the same Mix(id)
            // used by HomeTile. Keep full records on the ordinary path.
            internal Resident PlaceDisplaced(Town town)
            {
                var page=Checked;
                int at=Offset;
                ref var row=ref page.Rows[at];
                var next=row.NextAt;
                var trip=page.Route(at);
                if(trip!=null && trip.Away) return next;
                WorldTile tile;
                if(page.Person(at)!=null)tile=HomeTile(this);
                else
                {
                    ref readonly var person=ref town.Book.Read(row.Index);
                    if(town.Count>=2048)
                    {
                        tile=town.Shelters.Resolve(town.City,person.Seed);
                        town.TableUses++;
                    }
                    else tile=Shelter(town.City,person.Seed);
                    town.FixedShelters++;
                }
                if(tile!=null)
                {
                    int key=tile.tile_id;
                    town.Occupants.TryGetValue(key,out row.NextHere);
                    town.Occupants[key]=this;
                }
                return next;
            }
        }

        static void LocatePeople(Town town, double now, bool fireOnly=false,bool useIndex=true)
        {
            if (town.SampledAt==now && (!town.FireOnly || fireOnly)) return;
            town.SampledAt=now;
            town.FireOnly=fireOnly;
            town.Occupants.Clear();
            town.Invalid.Clear();
            town.Shelters.Begin();
            for (int i = 0; i < town.Streets.Count; i++)
            {
                Trip route = town.Streets[i];
                var p = route.Person;
                route.Away = p.Journey == route && p.Home == town && route.Sample(now,true);
                if (route.Away) Locate(town,route.Tile,p);
            }
            // Test terrain and ownership once per occupied coordinate.
            // Homes that no longer stand are resolved individually, with the
            // same deterministic fallback as the unindexed version.
            var tiles = World.world.tiles_list;
            foreach (var entry in town.Addresses)
            {
                if (entry.Key >= 0 && ValidHome(tiles[entry.Key],town.City)) continue;
                town.Invalid.Add(entry.Key);
                // An invalid fixed address can only fall back to a walkable,
                // non-burning tile or to City.getTile(). Do not walk all its
                // occupants for a fire away from the latter. Keep the -1
                // list: an actual house can stand on a burning tile.
                if (fireOnly && entry.Key>=0) continue;
                if(useIndex && directFire && entry.Key>=0 && !town.Unsettled && town.City!=null)
                {
                    var person=entry.Value;
                    while(!person.Empty)person=person.PlaceDisplaced(town);
                    continue;
                }
                for (var p = entry.Value; !p.Empty; p = p.NextAt)
                    if (p.Journey == null || !p.Journey.Away) Locate(town,HomeTile(p),p);
            }
        }

        static void Locate(Town town, WorldTile tile, Resident r)
        {
            if (tile == null) return;
            town.Occupants.TryGetValue(tile.tile_id,out r.NextHere);
            town.Occupants[tile.tile_id] = r;
        }

        internal static void Hit(WorldTile tile, int damage, AttackType cause)
        {
            if (!Enabled || Config.worldLoading || tile == null || tile.zone == null) return;
            var town = Get(tile.zone.city);
            double now = World.world.getCurWorldTime();
            if(town!=null)town.Council.Alert(now);
            if (town != null && town.Count > 0) HitTown(town,tile,damage,cause,now);
            foreach (var camp in camps)
            {
                if (camp.Count == 0) continue;
                if (!camp.Addresses.ContainsKey(tile.tile_id) && (camp.Streets.Count == 0 ||
                    tile.x < camp.MinX || tile.y < camp.MinY || tile.x > camp.MaxX || tile.y > camp.MaxY)) continue;
                HitTown(camp,tile,damage,cause,now);
            }
        }

        static bool directFire;

        internal static void BeginFireQueries()
        {
            canGroupBlasts=NativeLossCounters();
            directFire = ResidentGrid.Unmodified(typeof(WorldTile),nameof(WorldTile.isOnFire)) &&
                ResidentGrid.Unmodified(typeof(WorldTile),"get_Type") &&
                ResidentGrid.Unmodified(typeof(MapBox),nameof(MapBox.GetTile)) &&
                ResidentGrid.Unmodified(typeof(City),nameof(City.getTile));
        }

        static void LocateForHit(Town town, WorldTile tile, AttackType cause, double now)
        {
            // Check the cached fallback, never recalculate it just for this
            // shortcut. Recalculation may consume RNG. A later explosion, fire
            // at the center or a non-fire hit expands the same-tick snapshot.
            bool fire = directFire && cause==AttackType.Fire && !town.Unsettled &&
                town.City!=null && town.City._city_tile!=null &&
                town.City._city_tile.tile_id!=tile.tile_id && tile.isOnFire();
            LocatePeople(town,now,fire);
        }

        static void HitTown(Town town, WorldTile tile, int damage, AttackType cause, double now)
        {
            LocateForHit(town,tile,cause,now);
            bool combine=canGroupBlasts && cause==AttackType.Explosion && town.Count>=1024;
            var pending=default(BlastLosses);
            try
            {
                Resident r;
                if (!town.Invalid.Contains(tile.tile_id) && town.Addresses.TryGetValue(tile.tile_id,out r))
                {
                    while (!r.Empty)
                    {
                        var next=r.NextAt;
                        if (r.Journey==null || !r.Journey.Away)
                            HitOne(r,tile,damage,cause,now,combine,ref pending);
                        r=next;
                    }
                }
                if(!town.Occupants.TryGetValue(tile.tile_id,out r))return;
                for(; !r.Empty; r=r.NextHere)
                    if(r.Index>=0 && r.Home==town) HitOne(r,tile,damage,cause,now,combine,ref pending);
            }
            finally { pending.Flush(); }
        }

        static void HitOne(Resident r,WorldTile tile,int damage,AttackType cause,double now,
            bool combine,ref BlastLosses pending)
        {
            if(combine && r.TryExposedBlast(damage,true,ref pending))return;
            pending.Flush();
            Hurt(r,tile,damage,cause,now);
        }

        static void Hurt(Resident r, WorldTile tile, int amount, AttackType cause, double now)
        {
            if(cause==AttackType.Explosion && r.TryExposedBlast(amount))return;
            var a = r.Full;
            ref readonly var p = ref r.Packed;
            if (cause == AttackType.Fire)
            {
                if (r.FireAfter > now || (a != null ? a.saved_traits?.Contains("fire_proof") == true :
                    p.History?.FireProof == true)) return;
                var sub = World.world.subspecies.get(a != null ? a.subspecies : p.Group.Subspecies);
                if (sub == null || sub.hasMetaTag("immunity_fire")) return;
                r.FireAfter = now + 2;
                amount = Math.Max(1,(int)(sub.base_stats["health"] * .1f));
            }
            else if (cause == AttackType.Divine)
            {
                var asset = AssetManager.actor_library.get(a != null ? a.asset_id : p.Group.Asset);
                if (asset == null || !asset.can_be_killed_by_life_eraser) return;
                amount = a != null ? a.health : r.Body.Health;
            }
            // An intact home offers partial cover to its actual occupants.
            if (cause != AttackType.Divine && r.House >= 0 &&
                tile.building != null && tile.building.id == r.House && tile.building.isUsable())
                amount = Math.Max(1,amount / 2);
            int remaining = a != null ? (a.health -= amount) : (r.Body.Health -= amount);
            if (remaining <= 0) Die(r,cause);
        }
    }

    [HarmonyPatch(typeof(MapAction), nameof(MapAction.explodeTile))]
    internal static class ResidentBlast
    {
        static void Prefix(WorldTile pTile, TerraformOptions pOptions)
        {
            if (ResidentWorld.Enabled && pOptions.damage > 0)
                ResidentWorld.Hit(pTile,pOptions.damage,AttackType.Explosion);
        }
    }

    [HarmonyPatch(typeof(WorldBehaviourActionFire), nameof(WorldBehaviourActionFire.updateFire))]
    internal static class ResidentFire
    {
        static void Prefix()
        {
            if (!ResidentWorld.Enabled || Config.worldLoading) return;
            foreach (var tile in WorldBehaviourActionFire._tiles) ResidentWorld.Hit(tile,0,AttackType.Fire);
        }
    }

    [HarmonyPatch(typeof(MapAction), nameof(MapAction.removeLifeFromTile))]
    internal static class ResidentEraser
    {
        static void Prefix(WorldTile pTile)
        {
            if (ResidentWorld.Enabled) ResidentWorld.Hit(pTile,0,AttackType.Divine);
        }
    }
}
