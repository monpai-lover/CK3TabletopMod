using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Rules = CK3TabletopMod.CK3CavalryRules;

namespace CK3TabletopMod
{
    public static partial class CK3Cavalry
    {
        [HarmonyPatch(typeof(ActorManager), nameof(ActorManager.update))]
        private static class AdvanceHorses
        {
            private static void Postfix(ActorManager __instance, float pElapsed)
            {
                if (World.world == null || World.world.units != __instance || World.world.map_stats == null ||
                    CK3NativeEngine.IsActive || CK3MapReplaySystem.IsReplaying || SmoothLoader.isLoading()) return;
                if (!CurrentWorld) OnWorldReady();
                if (world == null || pElapsed <= 0 || World.world.isPaused()) return;
                double now = Now;
                unchecked { ++horsePass; }
                if (Launches.Count > 0 && launchTime != now) Launches.Clear();
                // Only the stable needs simulation work. Do this after WorldBox's
                // movement workers have finished and before the next visible list.
                for (int i = Stable.Count - 1; i >= 0; i--)
                {
                    Mount m = Stable[i];
                    if (!m.Alive)
                    {
                        if (m.DeathAt < 0)
                        {
                            ClearInset(m);
                            Unbind(m);
                            m.DeathAt = now;
                        }
                        // Let the native death fade retain the last pose.
                        if (m.SameHorse && now - m.DeathAt < 3) continue;
                        Horses.Remove(m.HorseId);
                        Stable.RemoveAt(i);
                        continue;
                    }
                    if (m.DeathAt >= 0)
                    {
                        // A resurrection during the fade returns a free horse.
                        m.DeathAt = -1;
                        m.Position = m.Horse.current_position;
                        m.Motion = new Rules.Stride { Right = m.Horse.flip };
                        m.HorseHealth = m.Horse.getHealth();
                    }
                    UpdateHorse(m, pElapsed, now);
                }

                if (!AtlasReady || !TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions) return;
                TickStuds(now);
                if (now < nextIssue) return;
                nextIssue = now + 1.5;
                IssueHorses();
            }
        }

        private static void UpdateHorse(Mount m, float elapsed, double now)
        {
            Actor horse = m.Horse;
            // Warhorses have no breeding or autonomous animal jobs. Preserve the
            // world's old-age law using the same age check as the vanilla AI.
            if (now >= m.AgeAt)
            {
                m.AgeAt = now + 8;
                if (horse.checkNaturalDeath()) return;
            }
            if (m.Owner != null && (!m.HasOwner || !Eligible(m.Owner)))
            {
                Unbind(m);
                if (horse.is_moving) horse.stopMovement();
            }
            if (WrongRealm(m)) ReturnStock(m);
            if (m.RetryAt != 0 && (m.RetryAt <= Millis || m.RetryAt - Millis > RetryMs)) ForgetRetry(m);
            bool recoil = m.Riding && m.Owner.under_forces && m.Owner.velocity_speed <= 1.25f &&
                m.Owner.position_height <= 1.5f && OnLand(m.Owner);
            if (m.Riding && ((!recoil && !Grounded(m.Owner)) || !Grounded(horse) || Separated(m, elapsed)))
            {
                // A boat, magnet, building or heavy blow separates the pair.
                // An ordinary melee hit interrupts a run but keeps the saddle.
                SetMounted(m, false);
                m.ChangedAt = -100;
            }

            bool wounded = horse.getHealth() < m.HorseHealth;
            m.HorseHealth = horse.getHealth();
            if (m.Owner != null)
            {
                wounded |= m.Owner.getHealth() < m.OwnerHealth;
                m.OwnerHealth = m.Owner.getHealth();
            }
            if (wounded) m.HitAt = now;

            bool thin=CanThinPose(m,now,wounded,recoil);
            if(thin)
            {
                ThinHorseTicks++;
                if(m.Owner==null){m.Position=horse.current_position;return;}
                if(m.Owner.current_tile==horse.current_tile && m.Position==m.Owner.current_position &&
                    horse.current_position==m.Position && m.Run.Distance==0)
                {
                    m.SampleAt=now;
                    return;
                }
            }
            else FullHorseTicks++;

            Actor moving = m.Riding ? m.Owner : horse;
            Vector2 delta = moving.current_position - m.Position;
            // Reuse the stride sample. Resting horses never need a position
            // rewrite or save-data access after their initial placement.
            if (m.InsetTile != null && (delta.x != 0 || delta.y != 0 ||
                horse.current_tile != m.InsetTile || horse.is_moving)) ClearInset(m);
            bool attacking = now - m.ImpactAt < Rules.ImpactTime || now - m.StrikeAt < Rules.StrikeTime;
            if (m.Riding) UpdateBow(m, now);
            if (recoil || moving.under_forces) delta = default(Vector2);
            bool aiming = m.DrawAt >= 0 || now - m.LooseAt < Rules.LooseTime;
            if(!thin)m.Motion.Advance(delta.x, delta.y, elapsed, aiming || attacking || now - m.ChangedAt < Rules.MountTime);
            if (m.Riding)
            {
                if (recoil || attacking || now - m.HitAt < Rules.HurtTime ||
                    now - m.ChangedAt < Rules.MountTime || !Melee(m.Owner))
                    m.Run.Interrupt();
                else m.Run.Travel(delta.x, delta.y, elapsed, now);
                m.Pursuing = m.Run.Distance >= Rules.LowerAt && PursuingInfantry(m);
                Seat(m);
                return;
            }
            m.Position = horse.current_position;
            if (m.Owner == null) return;
            Actor owner = m.Owner;
            float separation = (owner.current_position - horse.current_position).sqrMagnitude;
            if (CancelStrandedOrder(m, now, separation)) return;
            // The native horse walks at 12 * .4 * .5 = 2.4 tiles/s on level
            // ground, slower than a human foot soldier. Only sprint to catch up.
            m.FollowScale = separation > 5 * 5 ? 2.5f : Math.Max(1, .5f * (float)Math.Sqrt(separation));
            if (now < m.FollowAt) return;
            m.FollowAt = now + .85 + (m.HorseId % 11) * .04;
            m.FollowTarget = null;
            if (!Grounded(owner) || !Grounded(horse) || !horse.current_tile.isSameIsland(owner.current_tile)) return;
            if (AtlasReady && TabletopConfig.EnableInstitutions && m.Issued && CanMeet(m, owner) &&
                owner.army != null && owner.army.isAlive() && !owner.has_attack_target &&
                owner.is_profession_warrior && Melee(owner))
            {
                SetMounted(m, true);
                return;
            }

            if (separation > 2.5f * 2.5f && separation <= 40 * 40)
            {
                // No direct interpolation across cliffs or water. Use the game's
                // route planner, and do not restart an unchanged path every tick.
                if (!horse.is_moving || horse.tile_target != owner.current_tile)
                    horse.goTo(owner.current_tile, false, false, false, 6);
                m.FollowTarget = horse.tile_target;
            }
            else if (separation < .65f * .65f && !horse.is_moving)
            {
                WorldTile aside = Beside(owner);
                if (aside != horse.current_tile) horse.moveTo(aside);
            }
            else if (separation <= 1.8f * 1.8f && horse.is_moving)
                horse.stopMovement();
        }

        private static bool Separated(Mount m, float elapsed)
        {
            // Seat follows native rider movement. An independently dragged
            // horse or a teleport across water must not be pulled back to it.
            float reach = Math.Max(Rules.Reach, .2f + 24 * elapsed);
            return !m.Horse.current_tile.isSameIsland(m.Owner.current_tile) ||
                (m.Horse.current_position - m.Position).sqrMagnitude > .25f ||
                (m.Owner.current_position - m.Position).sqrMagnitude > reach * reach;
        }

        private static bool Melee(Actor actor)
        {
            // hasMeleeAttack reads the cached attack asset. Between an equipment
            // change and updateStats, check the actual equipped weapon as well.
            if (actor._attack_asset == null || !actor.hasMeleeAttack()) return false;
            if (!actor._stats_dirty) return true;
            EquipmentAsset weapon = actor.getWeaponAsset();
            return weapon != null && weapon.attack_type == WeaponType.Melee;
        }

        private static EquipmentAsset CurrentWeapon(Actor rider)
        {
            return rider._stats_dirty || rider._attack_asset == null ? rider.getWeaponAsset() : rider._attack_asset;
        }

        private static Rules.Armament ArmamentOf(Actor rider)
        {
            EquipmentAsset w = CurrentWeapon(rider);
            return w == null ? Rules.Armament.Lance :
                Rules.Weapon(w.attack_type == WeaponType.Range, w.group_id, w.equipment_subtype, w.projectile);
        }

        private static void UpdateBow(Mount m, double now)
        {
            Actor rider = m.Owner;
            if (ArmamentOf(rider) != Rules.Armament.Bow)
            {
                m.DrawAt = -1;
                m.LooseAt = -100;
                return;
            }
            BaseSimObject target = rider.attack_target;
            if (now - m.ChangedAt < Rules.MountTime || now - m.LooseAt < Rules.LooseTime ||
                now - m.HitAt < Rules.HurtTime || rider.under_forces || rider.attack_timer > Rules.DrawTime ||
                !rider.has_attack_target || target == null || !target.isAlive())
            {
                m.DrawAt = -1;
                return;
            }
            // Anticipate the last two tiles of approach or the end of native
            // cooldown. Never alter attack_timer, ammo, range or pathfinding.
            Vector2 aim = target.current_position - rider.current_position;
            float reach = rider.getAttackRange() + 2;
            if (aim.sqrMagnitude > reach * reach)
            {
                m.DrawAt = -1;
                return;
            }
            if (m.DrawAt < 0) m.DrawAt = now;
            m.Motion.Aim(aim.x);
        }

        // Both normal AI volleys and manually aimed shots arrive here from
        // CombatActionLibrary.attackRangeAction. Observe completed spawns only.
        [HarmonyPatch(typeof(ProjectileManager), nameof(ProjectileManager.spawn))]
        private static class BowShot
        {
            private static void Postfix(BaseSimObject pInitiator, string pAssetID, Vector3 pTargetPosition, Projectile __result)
            {
                if (__result == null || Owners.Count == 0 || CK3MapReplaySystem.IsReplaying ||
                    CK3NativeEngine.IsActive || string.IsNullOrEmpty(pAssetID)) return;
                Actor rider = pInitiator as Actor;
                Mount m = Assignment(rider);
                if (m == null || !m.Riding || World.world.isPaused() || m.LooseAt == Now) return;
                EquipmentAsset w = CurrentWeapon(rider);
                if (w == null || w.projectile != pAssetID ||
                    Rules.Weapon(w.attack_type == WeaponType.Range, w.group_id, w.equipment_subtype, w.projectile) != Rules.Armament.Bow)
                    return;
                m.LooseAt = Now;
                m.DrawAt = -1;
                m.Motion.Aim(pTargetPosition.x - rider.current_position.x);
                m.Run.Interrupt();
                m.Pursuing = false;
            }
        }

        private static bool EnemyInfantry(Actor rider, Actor target)
        {
            return Eligible(target) && Grounded(target) && target.asset.can_be_moved_by_powers &&
                !IsMounted(target) && (target.is_profession_warrior ||
                    (target.is_army_captain && !target.is_profession_citizen && target.army.isAlive())) &&
                target.kingdom != null && rider.kingdom != null && target.kingdom != rider.kingdom &&
                rider.kingdom.isEnemy(target.kingdom);
        }

        private static bool PursuingInfantry(Mount m)
        {
            Actor rider = m.Owner;
            // Possessed actors can aim and attack without an AI attack_target.
            if (!rider.has_attack_target) return rider._has_status_possessed;
            Actor target = rider.attack_target as Actor;
            if (!EnemyInfantry(rider, target)) return false;
            Vector2 aim = target.current_position - rider.current_position;
            return m.Run.Forward(aim.x, aim.y);
        }

        private static bool PlayerControlled(Actor actor)
        {
            return actor._has_status_possessed ||
                (CK3LordPlaySystem.IsActive && CK3LordPlaySystem.PlayerActorId == actor.id);
        }

        private static bool CanReceive(Actor a, Army army, Kingdom kingdom)
        {
            // setArmy marks the roster dirty. A soldier listed in it may
            // already have retired or transferred to another kingdom.
            if (!Living(a) || a.army != army || a.kingdom != kingdom || !a.is_profession_warrior ||
                Busy(a) || !Melee(a) || !Eligible(a) || !Grounded(a) ||
                Assignment(a) != null || units.get(a.id) != a) return false;
            bool stayOnFoot;
            a.data.get(FootKey, out stayOnFoot, false);
            return !stayOnFoot;
        }

        private static Actor NextRider(Army army, Kingdom kingdom, int slots)
        {
            if (slots <= 0) return null;
            // Count assigned horses in the small stable, including dismounted
            // owners. Limiting the candidate search must never bypass a quota.
            foreach (Mount m in Stable)
                if (m.Owner != null && m.Owner.army == army && m.Owner.kingdom == kingdom &&
                    m.HasOwner && m.Alive && --slots == 0)
                    return null;
            const int batch = 64, front = 8;
            List<Actor> soldiers = army.units;
            int count = soldiers.Count;
            // Keep the front of the formation eligible on every pass while
            // rotating the rest. Large formations can still fill their first
            // few slots quickly when soldiers are grouped by weapon.
            int index = count <= batch ? front :
                front + (int)((long)armySweep * (batch - front) % (count - front));
            for (int i = 0; i < Math.Min(count, batch); i++)
            {
                if (index == count) index = front;
                Actor a = soldiers[i < front ? i : index++];
                if (CanReceive(a, army, kingdom)) return a;
            }
            return null;
        }

        // A retired soldier can keep an issued horse until the same realm
        // actually needs it nearby. A manual order has already cleared Issued.
        private static bool CanHandOver(Mount m, Actor rider, Kingdom kingdom, double now)
        {
            Actor prior = m.Owner, horse = m.Horse;
            if (!m.Issued || prior == null || prior.army != null || prior.kingdom != kingdom ||
                !prior.is_profession_citizen || Busy(prior) || Busy(horse) || Assignment(prior) != m || !Eligible(prior) ||
                prior == kingdom.king || prior.isCityLeader() || prior.isFavorite() || horse.isFavorite() ||
                PlayerControlled(prior) || PlayerControlled(horse)) return false;
            if (prior.has_attack_target || horse.has_attack_target || prior.is_moving || horse.is_moving ||
                now - m.ChangedAt < Rules.MountTime || now - m.HitAt < Rules.HurtTime ||
                now - m.StrikeAt < Rules.StrikeTime || now - m.ImpactAt < Rules.ImpactTime ||
                m.DrawAt >= 0 || now - m.LooseAt < Rules.LooseTime) return false;
            return CanMeet(m, prior) && !rider.current_tile.isOnFire() && !rider.current_tile.hasBuilding() &&
                SafeBeside(rider.current_tile, prior.current_tile) && SafeBeside(rider.current_tile, horse.current_tile) &&
                (horse.current_position - rider.current_position).sqrMagnitude <= Rules.ReserveReach * Rules.ReserveReach;
        }

        private static void IssueHorses()
        {
            if (World.world.armies == null || Stable.Count == 0) return;
            List<Army> armies = World.world.armies.list;
            if (armies == null || armies.Count == 0) return;
            // Round-robin, at most four formations examined and one new animal
            // issued per interval. A dismounted soldier still owns their slot.
            for (int i = 0; i < Math.Min(4, armies.Count); i++)
            {
                if (armyIndex >= armies.Count)
                {
                    armyIndex = 0;
                    armySweep = armySweep == int.MaxValue ? 0 : armySweep + 1;
                }
                Army army = armies[armyIndex++];
                if (army == null || !army.isAlive() || army.units == null || army.units.Count < 4) continue;
                Kingdom kingdom = army.getKingdom();
                if (kingdom == null || !kingdom.isAlive() || !kingdom.isCiv()) continue;
                ArmyQuota quota = QuotaPolicy(kingdom);
                quota.Soldiers = army.units.Count;
                Actor rider = NextRider(army, kingdom, quota.Limit);
                if (rider == null) continue;
                if (TryStudIssue(army, kingdom, rider)) return;
                // No new horses appear at the rider's feet. Reuse detached
                // army animals from older saves and retired soldiers only.
                Mount m = null;
                float closest = float.PositiveInfinity;
                double now = Now;
                foreach (Mount candidate in Stable)
                {
                    if (!candidate.Issued || !candidate.Alive || candidate.Horse.isFavorite() ||
                        PlayerControlled(candidate.Horse)) continue;
                    bool free = candidate.Owner == null;
                    if (!CanRetry(candidate, rider) || (candidate.Brand > 0 && candidate.Brand != kingdom.id)) continue;
                    if (free && candidate.Stud > 0) continue;
                    float squared = (candidate.Horse.current_position - rider.current_position).sqrMagnitude;
                    if (!Rules.PreferReserve(squared, free, closest, m != null && m.Owner == null)) continue;
                    if (free)
                    {
                        if (!StockReady(candidate, now) || !rider.current_tile.isSameIsland(candidate.Horse.current_tile)) continue;
                    }
                    else if (!CanHandOver(candidate, rider, kingdom, now)) continue;
                    closest = squared;
                    m = candidate;
                }
                if (m == null) continue;
                // Measure reach before dismounting. A step to one side must
                // neither teleport a distant horse nor strand a close one.
                bool mountNow = CanMeet(m, rider);
                if (m.Owner != null)
                {
                    // Check both parties immediately before releasing the old
                    // assignment. Leave army membership and horse recovery alone.
                    if (!army.isAlive() || army.getKingdom() != kingdom || !CanReceive(rider, army, kingdom) ||
                        !CanHandOver(m, rider, kingdom, Now)) continue;
                    if (m.Riding) SetMounted(m, false);
                    if (!mountNow) StandAside(m);
                    Unbind(m);
                }
                Bind(m, rider);
                // A remount from a nearby battlefield walks to its new rider.
                if (mountNow) SetMounted(m, true);
                else m.FollowAt = Now;
                return;
            }
        }

        [HarmonyPatch(typeof(Actor), nameof(Actor.getMovementDelta))]
        private static class MountedSpeed
        {
            // Scale the time budget BEFORE the native method subtracts distance
            // already walked across recursive path segments. Includes possession.
            private static void Prefix(Actor __instance, ref float pElapsed)
            {
                if (Owners.Count == 0 || CK3MapReplaySystem.IsReplaying) return;
                if (IsHorse(__instance))
                {
                    Mount led;
                    if (Horses.TryGetValue(__instance.id, out led) && led.Horse == __instance && led.Alive && !led.Riding &&
                        led.HasOwner && led.FollowScale > 1 && led.FollowTarget != null &&
                        __instance.tile_target == led.FollowTarget &&
                        Grounded(__instance) && Grounded(led.Owner))
                        pElapsed *= led.FollowScale;
                    return;
                }
                Mount m = Assignment(__instance);
                if (m == null || !m.Riding || Now - m.ChangedAt < Rules.MountTime ||
                    !Grounded(__instance) || !Grounded(m.Horse)) return;
                double now = Now;
                pElapsed *= Rules.MovementScale(m.Pursuing ? m.Run.Preparation : 0,
                    now - m.StrikeAt, now - m.ImpactAt);
            }
        }

        // During a melee batch the victim is still at ground height. A later
        // weapon hit can overwrite the launch before the first velocity step.
        private static readonly Dictionary<long, Launch> Launches = new Dictionary<long, Launch>();
        private static double launchTime;

        private struct Launch
        {
            internal Actor Target;
            internal ActorData Data;
            internal WorldTile Tile;
            internal Vector2 Origin;
            internal Vector3 Velocity;

            internal bool AtOrigin(Actor a)
            {
                return ReferenceEquals(a, Target) && ReferenceEquals(a.data, Data) &&
                    a.current_tile == Tile && a.current_position.x == Origin.x && a.current_position.y == Origin.y &&
                    a.under_forces && a.position_height == 0 && Living(a) && OnLand(a) && units.get(a.id) == a;
            }

            internal bool Unchanged(Actor a)
            {
                return a.velocity_speed == Velocity.z && a.velocity.z == Velocity.z &&
                    a.velocity.x == Velocity.x && a.velocity.y == Velocity.y;
            }
        }

        [HarmonyPatch(typeof(MapBox), nameof(MapBox.applyAttack))]
        private static class ChargeImpact
        {
            private struct Impact
            {
                internal Mount Mount;
                internal ActorData Target;
                internal int Health;
                internal float X, Y, NativePush;
            }

            // Capture the pre-hit state. Native melee applies its own small
            // knockback first, so checking under_forces only afterwards would
            // discard valid charges. Secondary area hits do not repeat the shove.
            private static void Prefix(AttackData pData, BaseSimObject pTargetToCheck, out Impact __state)
            {
                __state = default(Impact);
                if ((Owners.Count == 0 && Launches.Count == 0) || pData.attack_type != AttackType.Weapon ||
                    CK3MapReplaySystem.IsReplaying || CK3NativeEngine.IsActive) return;
                Actor target = pTargetToCheck as Actor;
                Launch launch;
                if (Launches.Count > 0 && launchTime == Now && pData.knockback > 0 && target != null &&
                    target.data != null && Launches.TryGetValue(target.id, out launch) && CurrentWorld &&
                    !World.world.isPaused() && launch.AtOrigin(target) && launch.Unchanged(target))
                {
                    __state.Target = target.data;
                    __state.NativePush = pData.knockback * .5f * SimGlobals.m.unit_force_multiplier;
                }
                if (pData.is_projectile || (pData.target != null && pData.target != pTargetToCheck)) return;
                Actor rider = pData.initiator as Actor;
                Mount m = Assignment(rider);
                if (m == null || !m.Riding) return;
                if (!Melee(rider) || !Grounded(rider) || !Grounded(m.Horse))
                {
                    m.Run.Interrupt();
                    m.Pursuing = false;
                    return;
                }
                double now = Now;
                if (now - m.ChangedAt < Rules.MountTime || now - m.ImpactAt < Rules.ImpactTime ||
                    now - m.StrikeAt < Rules.StrikeTime || World.world.isPaused()) return;
                Rules.Run run = m.Run;
                // A strike, including a parried one, ends this run. Keep a local
                // copy in case movement and attack fell in the same engine tick.
                m.Run.Interrupt();
                m.Pursuing = false;
                m.StrikeAt = now;
                if (target == null) return;
                Vector2 direction = target.current_position - rider.current_position;
                m.Motion.Aim(direction.x);
                if (!EnemyInfantry(rider, target) || units.get(target.id) != target || !rider.isInAttackRange(target) ||
                    rider.getHealth() < m.OwnerHealth || m.Horse.getHealth() < m.HorseHealth ||
                    now - m.HitAt < Rules.HurtTime) return;
                Vector2 last = rider.current_position - m.Position;
                if (Separated(m, (float)(now - m.SampleAt))) return;
                if (last.sqrMagnitude > 0)
                    run.Travel(last.x, last.y, (float)(now - m.SampleAt), now);
                if (!run.InLineAtImpact(direction.x, direction.y, now, m.SampleAt, World.world.elapsed)) return;
                __state.Mount = m;
                __state.Target = target.data;
                __state.Health = target.getHealth();
                __state.X = run.X;
                __state.Y = run.Y;
            }

            private static void Postfix(Impact __state, BaseSimObject pTargetToCheck, AttackDataResult __result)
            {
                if (__state.Target == null || __result.state != ApplyAttackState.Hit || !CurrentWorld ||
                    CK3MapReplaySystem.IsReplaying || CK3NativeEngine.IsActive || World.world.isPaused()) return;
                Actor target = pTargetToCheck as Actor;
                if (target == null || target.asset == null || !ReferenceEquals(target.data, __state.Target)) return;
                if (__state.NativePush > 0)
                {
                    // Only undo the ordinary half-strength shove applied by
                    // ActorTool to a survivor. Do not repeat damage or cooldown.
                    Launch launch;
                    if (launchTime != Now || !Launches.TryGetValue(target.id, out launch) || !launch.AtOrigin(target)) return;
                    Vector3 v = launch.Velocity, next = target.velocity;
                    if (target.velocity_speed == __state.NativePush && next.z == __state.NativePush &&
                        Rules.WeakerPush(v.x, v.y, v.z, next.x, next.y, next.z))
                        target.addForce(v.x, v.y, v.z, true, false);
                    return;
                }
                Mount m = __state.Mount;
                if (m == null || !m.Riding || !m.Alive || !m.HasOwner || Now < m.Run.ReadyAt ||
                    target.getHealth() >= __state.Health) return;
                Vector2 p = target.current_position;
                // WorldBox calculateForce pushes AWAY from the second point.
                // The native simulation handles global force scaling, gravity,
                // walls, landing callbacks and the target's post-impact behavior.
                float direction, height;
                Rules.Launch(target.asset.update_z, World.world.elapsed, World.world.fixed_delta_time,
                    Config.time_scale_asset.multiplier, out direction, out height);
                target.calculateForce(p.x, p.y, p.x - __state.X, p.y - __state.Y, direction, height, true);
                if (target.under_forces && target.position_height == 0 && Living(target))
                {
                    if (launchTime != Now) Launches.Clear();
                    launchTime = Now;
                    Launches[target.id] = new Launch { Target = target, Data = target.data,
                        Tile = target.current_tile, Origin = p, Velocity = target.velocity };
                }
                m.ImpactAt = Now;
                m.Motion.Aim(__state.X);
                m.Run.Spend(Now);
                m.Horse.data.removeBool(RemountedKey);
                m.Horse.data.set(ReadyKey, (long)Math.Ceiling(m.Run.ReadyAt * 1000));
            }
        }
    }
}
