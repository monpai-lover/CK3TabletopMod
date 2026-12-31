using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Rules = CK3TabletopMod.CK3CavalryRules;

namespace CK3TabletopMod
{
    /// <summary>
    /// A warhorse is a separate WorldBox actor. While mounted, the rider keeps
    /// control of pathfinding, orders, equipment, experience and faction.
    /// </summary>
    public static partial class CK3Cavalry
    {
        private const string HorseId = "ck3_warhorse";
        private const string HorseKey = "ck3_cavalry_horse", OwnerKey = "ck3_cavalry_owner";
        private const string MountedKey = "ck3_cavalry_riding", ReadyKey = "ck3_cavalry_ready";
        private const string RemountedKey = "ck3_cavalry_remounted";
        private const string InsetKey = "ck3_cavalry_inset";
        private const string AutoKey = "ck3_cavalry_issued", FootKey = "ck3_cavalry_stay_on_foot";
        private static readonly Dictionary<long, Mount> Horses = new Dictionary<long, Mount>();
        private static readonly Dictionary<long, Mount> Owners = new Dictionary<long, Mount>();
        private static readonly List<Mount> Stable = new List<Mount>();
        private static readonly string[] NamesZh =
            { "长风", "飞霜", "踏雪", "惊鸿", "映月", "朝雾", "流星", "落霞", "轻尘", "逐日", "追云", "铜铃" };
        private static readonly string[] NamesEn =
            { "Gale", "Frost", "Snowstep", "Heron", "Moonlight", "Mist", "Comet", "Dusk", "Dust", "Sunrise", "Cirrus", "Bell" };
        private static MapStats world;
        private static ActorManager units;
        private static int armyIndex, armySweep;
        private static double nextIssue;

        private sealed class Mount
        {
            internal Actor Horse, Owner;
            internal ActorData HorseData, OwnerData;
            internal long HorseId, OwnerId, Stud, Brand;
            internal bool Riding, Issued, Pursuing;
            internal int HorseHealth, OwnerHealth;
            internal int DrawIndex;
            internal long ModelPass;
            internal SaddleView View;
            internal Vector3 Torso;
            internal int DrawFrame;
            internal Vector2 Position;
            internal Rules.Run Run;
            internal Rules.Stride Motion;
            internal double ChangedAt = -100, HitAt = -100, StrikeAt = -100, ImpactAt = -100, DeathAt = -1;
            internal double DrawAt = -1, LooseAt = -100;
            internal double FollowAt, AgeAt;
            internal CavalryReunion Reunion;
            internal long FailedOwner, RetryAt;
            internal double SampleAt;
            internal float FollowScale = 1;
            internal WorldTile FollowTarget, InsetTile;
            internal double DamageAt = -100, HighlightAt = -100;

            // ActorManager pools actor objects. A reused reference with a new
            // ActorData record must never inherit orders or lose its save keys.
            internal bool SameHorse
            {
                get { return IsHorse(Horse) && ReferenceEquals(Horse.data, HorseData) && Horse.id == HorseId; }
            }
            internal bool SameOwner
            {
                get { return Owner != null && OwnerData != null && ReferenceEquals(Owner.data, OwnerData) && Owner.id == OwnerId; }
            }
            internal bool Alive
            {
                get { return CurrentWorld && SameHorse && Horse.isAlive() && Horse.hasHealth() && units.get(HorseId) == Horse; }
            }
            internal bool HasOwner
            {
                get { return CurrentWorld && SameOwner && Living(Owner) && units.get(OwnerId) == Owner; }
            }

            internal bool Charging(double now)
            {
                return Riding && Pursuing && Run.Ready(now);
            }

        }

        private static string L(string zh, string en) { return CK3InstitutionSystem.L(zh, en); }
        private static double Now { get { return world != null ? world.world_time : 0; } }
        private static bool CurrentWorld
        {
            get
            {
                MapBox map = World.world;
                return world != null && !ReferenceEquals(map, null) && ReferenceEquals(world, map.map_stats) &&
                    ReferenceEquals(units, map.units);
            }
        }
        private static bool Living(Actor a)
        {
            return a != null && a.data != null && a.asset != null && a.isAlive() && a.hasHealth();
        }

        private static bool Land(WorldTile tile)
        {
            if (tile == null || tile.region == null || tile.Type == null) return false;
            TileTypeBase type = tile.Type;
            return type.ground && !type.liquid && !type.ocean && !type.block && !type.lava;
        }

        private static bool OnLand(Actor a)
        {
            return !a.isInsideSomething() && !a.isInAir() && !a.is_immovable &&
                !a.is_unconscious && !a.is_ai_frozen && Land(a.current_tile);
        }

        private static bool Grounded(Actor a)
        {
            return !a.under_forces && a.position_height <= 0 && OnLand(a);
        }

        internal static bool Eligible(Actor a)
        {
            return Living(a) && !a.asset.is_boat && !a.asset.has_avatar_prefab && a.isAdult() &&
                a.isSapient() && !IsHorse(a);
        }

        public static bool IsHorse(Actor a)
        {
            return a != null && a.data != null && a.asset != null && a.asset.id == HorseId;
        }

        private static Mount Assignment(Actor rider)
        {
            Mount m;
            return rider != null && rider.data != null && Owners.TryGetValue(rider.id, out m) &&
                m.Owner == rider && m.Alive && m.HasOwner ? m : null;
        }

        public static bool IsMounted(Actor rider)
        {
            Mount m = Assignment(rider);
            return m != null && m.Riding;
        }

        public static Actor GetHorse(Actor rider)
        {
            Mount m = Assignment(rider);
            return m != null ? m.Horse : null;
        }

        public static Actor GetRider(Actor horse)
        {
            Mount m;
            return IsHorse(horse) && Horses.TryGetValue(horse.id, out m) && m.Horse == horse &&
                m.Alive && m.HasOwner && m.Riding ? m.Owner : null;
        }

        // A mounted horse and its rider share a tile. Whichever actor the
        // picker hit, a single click should expose the same dismount button.
        [HarmonyPatch(typeof(SelectedUnit), nameof(SelectedUnit.select))]
        private static class SelectRider
        {
            private static void Prefix(ref Actor pActor, bool pSetMainUnit)
            {
                if (pSetMainUnit && IsHorse(pActor)) pActor = GetRider(pActor) ?? pActor;
            }
        }

        public static int CountMounted(Kingdom kingdom)
        {
            if (kingdom == null) return 0;
            int total = 0;
            foreach (Mount m in Stable)
                if (m.Riding && m.Alive && m.HasOwner && m.Owner.kingdom == kingdom) total++;
            return total;
        }

        public static string Describe(Actor actor)
        {
            Mount m;
            if (IsHorse(actor))
            {
                if (!Horses.TryGetValue(actor.id, out m) || m.Horse != actor || !m.Alive || !m.HasOwner)
                    return L("无主战马", "Free warhorse");
                return (m.Riding ? L("骑手 · ", "Rider · ") : L("马主 · ", "Owner · ")) + m.Owner.getName();
            }
            m = Assignment(actor);
            if (m == null) return L("未配马", "No mount");
            Rules.Armament arms = ArmamentOf(actor);
            string state = !m.Riding ? L("已下马", "On foot") :
                arms == Rules.Armament.Bow ? (m.DrawAt >= 0 ? L("引弓", "Drawing bow") : L("弓骑", "Horse archer")) :
                arms == Rules.Armament.OtherRanged ? L("骑乘远射", "Mounted ranged") :
                m.Charging(Now) ? L("冲锋", "Charging") :
                m.Pursuing ? L("伏枪", "Lowering lance") :
                m.Run.ReadyAt > Now ? L("回气", "Recovering") : L("骑乘", "Mounted");
            return state + " · " + m.Horse.getName() + " " + m.Horse.getHealth() + "/" + m.Horse.getMaxHealth();
        }

        public static void OnWorldCleared()
        {
            world = null;
            units = null;
            Horses.Clear();
            Owners.Clear();
            Stable.Clear();
            ClearStuds();
            ClearMountedLod();
            Launches.Clear();
            QuotaRows.Clear();
            nextIssue = armyIndex = armySweep = 0;
        }

        public static void OnWorldReady()
        {
            OnWorldCleared();
            if (World.world == null || World.world.units == null || World.world.map_stats == null) return;
            RegisterStud();
            ActorAsset asset = EnsureHorseAsset();
            if (asset == null) return;
            world = World.world.map_stats;
            units = World.world.units;
            nextIssue = Now + 2;
            // The game's per-asset index is already populated after loading actors.
            // This avoids scanning every person's custom data, even on a huge map.
            foreach (Actor horse in asset.units)
            {
                if (!Living(horse) || !IsHorse(horse) || Horses.ContainsKey(horse.id) ||
                    World.world.units.get(horse.id) != horse) continue;
                Mount m = Track(horse);
                RestoreInset(m);
                long ownerId, horseId;
                horse.data.get(OwnerKey, out ownerId, 0L);
                Actor owner = ownerId > 0 ? World.world.units.get(ownerId) : null;
                if (Eligible(owner))
                {
                    owner.data.get(HorseKey, out horseId, 0L);
                    if (Rules.Matches(horse.id, owner.id, horseId, ownerId) && !Owners.ContainsKey(ownerId))
                    {
                        Bind(m, owner);
                        bool riding, stayOnFoot;
                        horse.data.get(MountedKey, out riding, false);
                        owner.data.get(FootKey, out stayOnFoot, false);
                        if (stayOnFoot) ManualOrder(m);
                        if (WrongRealm(m))
                        {
                            ReturnStock(m);
                            continue;
                        }
                        // Missing artwork disables riding for this session. It
                        // must not turn a valid save into a dismount order.
                        bool keepSaddle = riding && !stayOnFoot && CanMeet(m, owner);
                        m.Riding = keepSaddle && AtlasReady;
                        if (m.Riding)
                        {
                            ClearInset(m);
                            m.Motion.Right = owner.flip;
                            if (m.Run.ReadyAt > Now)
                            {
                                bool remounted;
                                horse.data.get(RemountedKey, out remounted, false);
                                if (!remounted) m.ImpactAt = m.Run.ReadyAt - Rules.Recovery;
                            }
                            Seat(m);
                        }
                        else if (keepSaddle) StandAside(m);
                        else horse.data.removeBool(MountedKey);
                        continue;
                    }
                }
                Unbind(m);
            }
        }

        private static Mount Track(Actor horse)
        {
            Mount previous;
            if (Horses.TryGetValue(horse.id, out previous))
            {
                // A new spawn may reuse an ID while the old death pose fades.
                if (previous.Horse == horse && previous.SameHorse) return previous;
                Unbind(previous);
                Stable.Remove(previous);
                Horses.Remove(previous.HorseId);
            }
            Mount m = new Mount
            {
                Horse = horse, HorseData = horse.data, HorseId = horse.id, HorseHealth = horse.getHealth(),
                Position = horse.current_position, SampleAt = Now, AgeAt = Now + 1 + horse.id % 8
            };
            m.Motion.Right = horse.flip;
            long ready;
            horse.data.get(ReadyKey, out ready, 0L);
            horse.data.get(AutoKey, out m.Issued, false);
            horse.data.get(BirthKey, out m.Stud, 0L);
            horse.data.get(BrandKey, out m.Brand, 0L);
            RestoreRetry(m);
            m.Run.ReadyAt = Math.Min(Now + Rules.Recovery, ready / 1000.0);
            Stable.Add(m);
            Horses.Add(horse.id, m);
            return m;
        }

        private static void Bind(Mount m, Actor rider)
        {
            m.Reunion.Clear();
            m.Owner = rider;
            m.OwnerData = rider.data;
            m.OwnerId = rider.id;
            m.OwnerHealth = rider.getHealth();
            Owners[rider.id] = m;
            rider.data.set(HorseKey, m.HorseId);
            m.Horse.data.set(OwnerKey, m.OwnerId);
        }

        private static void Unbind(Mount m)
        {
            Mount current;
            if (Owners.TryGetValue(m.OwnerId, out current) && current == m)
            {
                Owners.Remove(m.OwnerId);
                if (m.SameOwner) m.OwnerData.removeLong(HorseKey);
            }
            if (m.SameHorse)
            {
                m.Horse.data.removeLong(OwnerKey);
                m.Horse.data.removeBool(MountedKey);
            }
            m.Reunion.Clear();
            m.Owner = null;
            m.OwnerData = null;
            m.OwnerId = 0;
            m.Riding = m.Pursuing = false;
            m.FollowScale = 1;
            m.FollowTarget = null;
            m.ChangedAt = -100;
            m.DrawAt = -1;
            m.LooseAt = -100;
            m.Run.Interrupt();
        }

        private static bool CanMeet(Mount m, Actor rider)
        {
            return m.Alive && Grounded(m.Horse) && Grounded(rider) &&
                (m.Horse.current_position - rider.current_position).sqrMagnitude <= Rules.Reach * Rules.Reach &&
                (rider.current_tile == m.Horse.current_tile || rider.current_tile.isSameIsland(m.Horse.current_tile));
        }

        private static bool Available(Mount m)
        {
            // Death can precede the next update indefinitely while paused.
            // Wait for actual death, never detach a living or pooled actor.
            return m.Owner == null || (m.SameOwner && !m.Owner.isAlive());
        }

        private static Mount ClaimNearby(Actor rider)
        {
            Mount nearest = null;
            float best = Rules.Reach * Rules.Reach;
            foreach (Mount m in Stable)
            {
                if (!Available(m) || !CanMeet(m, rider)) continue;
                if (m.Issued && m.Stud > 0 && (rider.kingdom == null || rider.kingdom.id != m.Brand)) continue;
                float squared = (rider.current_position - m.Horse.current_position).sqrMagnitude;
                if (squared > best) continue;
                best = squared;
                nearest = m;
            }
            if (nearest != null && nearest.Owner != null)
            {
                if (!Available(nearest) || !CanMeet(nearest, rider)) return null;
                Unbind(nearest);
            }
            return nearest;
        }

        private static bool Ready(out string message)
        {
            if (CK3MapReplaySystem.IsReplaying)
            {
                message = L("请先结束疆域回放。", "End the map replay before issuing orders.");
                return false;
            }
            message = L("请等待世界载入。", "Wait for the world to load.");
            if (World.world == null || World.world.units == null || World.world.map_stats == null ||
                CK3NativeEngine.IsActive || SmoothLoader.isLoading()) return false;
            if (!CurrentWorld) OnWorldReady();
            if (world != null && AtlasReady) return true;
            message = L("战马图集未载入。", "Warhorse sprites are unavailable.");
            return false;
        }

        private static bool CanOrder(Actor rider, bool dismount, out string message)
        {
            if (!Ready(out message)) return false;
            if (!dismount && !TabletopConfig.EnableInstitutions)
            {
                message = L("请先启用制度系统。", "Enable institutions first.");
                return false;
            }
            if (!Living(rider) || World.world.units.get(rider.id) != rider ||
                (!dismount && (!Eligible(rider) || !Grounded(rider))))
            {
                message = L("请选择在陆地上行动自如的成年人物。", "Choose a mobile adult standing on land.");
                return false;
            }
            if (!Controls(rider.kingdom))
            {
                message = L("须由在位君主指挥本国骑手。", "Only the reigning ruler can command riders in their realm.");
                return false;
            }
            return true;
        }

        private static bool Controls(Kingdom realm)
        {
            // Overview mode can still direct unaffiliated actors. During a
            // succession the old ruler must not issue the new ruler's orders.
            return !CK3LordPlaySystem.IsActive || CK3CourtAuthority.MayRule(realm);
        }

        private static WorldTile Beside(Actor rider)
        {
            WorldTile origin = rider.current_tile;
            WorldTile[] tiles = origin.neighbours;
            if (tiles != null)
            {
                foreach (WorldTile tile in tiles)
                    if (SafeBeside(origin, tile)) return tile;
            }
            return origin;
        }

        private static bool SafeBeside(WorldTile origin, WorldTile tile)
        {
            return Land(tile) && !tile.isOnFire() && !tile.hasBuilding() && origin.isSameIsland(tile);
        }

        // Actor.saveCoordinates records only the tile. On a one-tile island
        // remember the side as the sign of (tile ID + 1), including tile zero.
        private static void RestoreInset(Mount m)
        {
            long saved;
            m.HorseData.get(InsetKey, out saved, 0L);
            if (saved == 0) return;
            WorldTile tile = m.Horse.current_tile;
            if (Grounded(m.Horse) && !m.Horse.is_moving && !tile.hasBuilding() && !tile.isOnFire() &&
                (saved == tile.tile_id + 1L || saved == -(tile.tile_id + 1L)))
            {
                Vector3 centre = tile.posV3;
                Vector2 rest = new Vector2(centre.x + (saved > 0 ? .4f : -.4f), centre.y);
                if (m.Position.x == centre.x && m.Position.y == centre.y)
                    m.Position = m.Horse.current_position = rest;
                if ((rest - m.Position).sqrMagnitude == 0)
                {
                    m.InsetTile = tile;
                    return;
                }
            }
            m.HorseData.removeLong(InsetKey);
        }

        private static void ClearInset(Mount m)
        {
            if (m.InsetTile == null) return;
            m.InsetTile = null;
            if (m.SameHorse) m.HorseData.removeLong(InsetKey);
        }

        // Commit the landing now. The next simulation tick may be delayed by
        // pause, a save or an immediate release, so moveTo alone isn't enough.
        private static void StandAside(Mount m)
        {
            Actor owner = m.Owner, horse = m.Horse;
            if (horse.is_moving || horse.current_tile != owner.current_tile || !Grounded(owner) || !Grounded(horse) ||
                (horse.current_position - owner.current_position).sqrMagnitude > .01f) return;

            WorldTile here = owner.current_tile;
            WorldTile best = null;
            float score = -1;
            Vector2 feet = owner.current_position;
            // neighbours excludes diagonals, so this cannot cut across walls.
            if (here.neighbours != null)
            {
                foreach (WorldTile tile in here.neighbours)
                {
                    if (!SafeBeside(here, tile)) continue;
                    float candidate = Rules.DismountScore(tile.posV3.x - feet.x, tile.posV3.y - feet.y, m.Motion.Right);
                    if (candidate <= score) continue;
                    best = tile;
                    score = candidate;
                }
            }
            ClearInset(m);
            if (best != null) horse.setCurrentTilePosition(best);
            else if (!here.isOnFire() && !here.hasBuilding())
            {
                // Isolated tile. posV3 is its centre, so stay within its bounds.
                Vector3 centre = here.posV3;
                if (Math.Abs(centre.x - feet.x) > .5f || Math.Abs(centre.y - feet.y) > .5f) return;
                bool right = centre.x == feet.x ? m.Motion.Right : centre.x > feet.x;
                horse.current_position = new Vector2(centre.x + (right ? .4f : -.4f), centre.y);
                m.InsetTile = here;
                horse.data.set(InsetKey, right ? here.tile_id + 1L : -(here.tile_id + 1L));
            }
            m.Position = horse.current_position;
        }

        private static Mount Spawn(WorldTile tile, bool issued, out string message)
        {
            message = L("请选择安全的陆地。", "Choose safe ground.");
            if (!Land(tile) || tile.isOnFire()) return null;
            if (Stable.Count >= (issued ? Rules.AutoLimit : Rules.WorldLimit))
            {
                message = L("马厩已满，请选用附近的闲马。", "The stables are full. Choose a free horse nearby.");
                return null;
            }
            Actor horse = World.world.units.spawnNewUnit(HorseId, tile, false, false, 0f, null, false, true);
            if (!Living(horse))
            {
                message = L("无法牵出战马。", "Could not bring out a warhorse.");
                return null;
            }
            int name = (int)(horse.id % NamesZh.Length);
            horse.setName(L(NamesZh[name], NamesEn[name]), false);
            Mount m = Track(horse);
            m.Issued = issued;
            if (issued) horse.data.set(AutoKey, true);
            message = L("战马已到，附近人物可以上马。", "A nearby rider can now mount this horse.");
            return m;
        }

        public static bool TrySpawn(WorldTile tile, out string message)
        {
            if (!Ready(out message)) return false;
            if (tile == null || World.world.tiles_map == null || World.world.GetTile(tile.pos.x, tile.pos.y) != tile)
            {
                message = L("请在当前地图上选择陆地。", "Select land on the current map.");
                return false;
            }
            if (!TabletopConfig.EnableInstitutions)
            {
                message = L("请先启用制度系统。", "Enable institutions first.");
                return false;
            }
            if (!Controls(tile.zone?.city?.kingdom))
            {
                message = L("须由在位君主在本国领土召唤战马。", "As reigning ruler, choose land in your own realm.");
                return false;
            }
            return Spawn(tile, false, out message) != null;
        }

        public static bool TrySummon(Actor rider, out string message)
        {
            if (!CanOrder(rider, false, out message)) return false;
            Mount m = Assignment(rider);
            if (m != null)
            {
                message = L("此人已有坐骑。", "This rider already has a horse.");
                if (m.Riding || CanMeet(m, rider) || !Grounded(m.Horse)) return false;
                // Recall preserves the same animal, its health and its cooldown.
                if (rider.has_attack_target || m.Horse.has_attack_target)
                {
                    message = L("战斗中无法召回远处的战马。", "Cannot recall a distant horse in combat.");
                    return false;
                }
                m.Horse.stopMovement();
                ClearInset(m);
                m.Horse.setCurrentTilePosition(Beside(rider));
                m.Position = m.Horse.current_position;
                m.Motion = new Rules.Stride { Right = m.Horse.flip };
                ManualOrder(m);
                message = L("已召回坐骑。", "Your horse has returned.");
                return true;
            }
            m = ClaimNearby(rider);
            if (m == null && rider.has_attack_target)
            {
                message = L("交战时只能骑附近已有的战马。", "In combat, mount a horse already within reach.");
                return false;
            }
            if (m == null) m = Spawn(Beside(rider), false, out message);
            if (m == null) return false;
            ClearInset(m);
            Bind(m, rider);
            ManualOrder(m);
            message = L("战马已配给此人。", "The horse is assigned to this rider.");
            return true;
        }

        public static bool TryToggle(Actor rider, out string message)
        {
            if (IsMounted(rider)) return TryDismount(rider, out message);
            if (!CanOrder(rider, false, out message)) return false;
            Mount m = Assignment(rider);
            if ((m == null || !CanMeet(m, rider)) && !TrySummon(rider, out message)) return false;
            return TryMount(rider, out message);
        }

        public static bool TryMount(Actor rider, out string message)
        {
            if (!CanOrder(rider, false, out message)) return false;
            Mount m = Assignment(rider) ?? ClaimNearby(rider);
            if (m == null || !CanMeet(m, rider))
            {
                message = L("附近没有可骑的战马。", "No available horse within reach.");
                return false;
            }
            if (m.Riding)
            {
                message = L("已在马背上。", "Already mounted.");
                return false;
            }
            if (m.Owner == null) Bind(m, rider);
            ManualOrder(m);
            rider.data.removeBool(FootKey);
            SetMounted(m, true);
            message = ArmamentOf(rider) == Rules.Armament.Lance
                ? L("已上马。直线助跑三格后，正面近战命中可击飞敌军步兵。", "Mounted. Ride forward three tiles and hit enemy infantry head-on to launch them.")
                : L("已上马。骑射沿用武器的射程与射速，换用近战武器后可冲锋。", "Mounted. Keep your weapon's range and rate of fire. Equip a melee weapon to charge.");
            return true;
        }

        public static bool TryDismount(Actor rider, out string message)
        {
            if (!CanOrder(rider, true, out message)) return false;
            Mount m = Assignment(rider);
            if (m == null || !m.Riding)
            {
                message = L("此人没有骑马。", "This person is on foot.");
                return false;
            }
            SetMounted(m, false);
            StandAside(m);
            ManualOrder(m);
            // Persist the order on the rider too. Losing the led horse must
            // not make a later army muster undo a player's explicit dismount.
            rider.data.set(FootKey, true);
            message = L("已下马，战马会跟随主人。", "Dismounted. The horse will follow its owner.");
            return true;
        }

        private static void ManualOrder(Mount m)
        {
            // A horse explicitly claimed by the player leaves the army reserve.
            if (!m.Issued) return;
            m.Reunion.Clear();
            ForgetRetry(m);
            m.Issued = false;
            m.Horse.data.removeBool(AutoKey);
        }

        private static void SetMounted(Mount m, bool ride)
        {
            m.Reunion.Clear();
            m.View = default(SaddleView);
            m.Riding = ride;
            m.Horse.data.set(MountedKey, ride);
            m.ChangedAt = m.SampleAt = Now;
            m.StrikeAt = m.HitAt = m.ImpactAt = m.LooseAt = -100;
            m.DrawAt = -1;
            m.Motion = new Rules.Stride { Right = ride ? m.Owner.flip : m.Motion.Right };
            m.Pursuing = false;
            m.FollowScale = 1;
            m.FollowTarget = null;
            m.Run.Interrupt();
            if (ride)
            {
                ClearInset(m);
                // A new saddle session inherits the horse's cooldown but must
                // never replay the previous charge on a quick save and reload.
                if (m.Run.ReadyAt > Now) m.Horse.data.set(RemountedKey, true);
                m.Horse.stopMovement();
                Seat(m);
            }
            else
            {
                m.Position = m.Horse.current_position;
                m.FollowAt = Now + Rules.MountTime;
            }
        }

        private static void Seat(Mount m)
        {
            Actor horse = m.Horse, rider = m.Owner;
            horse.setCurrentTile(rider.current_tile);
            horse.current_position = rider.current_position;
            horse.setFlip(m.Motion.Right);
            m.Position = rider.current_position;
            m.SampleAt = Now;
        }
    }
}
