using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using ai;
using ai.behaviours;
using HarmonyLib;

namespace CK3TabletopMod
{
    // The automatic hooks refine native destinations. Only explicit player
    // orders may start a task, and movement always uses native pathfinding.
    internal static class CK3BattleTactics
    {
        internal const string StanceKey="ck3_army_stance";
        internal const string RealmKey="ck3_army_stance_realm";
        static bool? compatible;
        internal static bool CombatHook { get; private set; }
        internal static int Posts, Wings, Shots, Refits, MarchChecks, FightChecks;
        internal static int Formed, MeleeChases, BowChases, RangedPosts, FlankPosts;

        internal readonly struct Member
        {
            internal readonly int Index, Rank;
            internal readonly bool Ranged;
            internal Member(int index,int rank,bool ranged)
            {
                Index=index;
                Rank=rank;
                Ranged=ranged;
            }
        }

        internal sealed class Division
        {
            internal Army Army;
            internal Actor Captain;
            internal long ArmyId, CaptainId, RealmId;
            internal int Close, Ranged;
            internal BattleShape Shape;
            internal double LastOrder=double.NegativeInfinity;
            internal Actor Bearer;
            internal long BearerId;
            internal WorldTile Assigned,Rally;
            internal BattleStations Stations;
            internal long RallyCity;
            internal BattleShape RallyShape;
            internal int RallyDx,RallyDy;
            internal double RallyAt;
            internal BattleAssembly Assembly;
            internal int FacingX, FacingY;
            int size;
            double review, updated;
            readonly Dictionary<long,Member> roster=new Dictionary<long,Member>();

            internal bool Valid(Army army,Actor captain,Kingdom realm)
            {
                return Army==army && Captain==captain && army?.data!=null &&
                    captain?.data!=null && realm?.data!=null && ArmyId==army.id &&
                    CaptainId==captain.id && RealmId==realm.id;
            }

            internal void Update(Army army,Actor captain,Kingdom realm,double now)
            {
                if(!Valid(army,captain,realm))
                {
                    Army=army;
                    ArmyId=army.id;
                    Captain=captain;
                    CaptainId=captain.id;
                    RealmId=realm.id;
                    LastOrder=double.NegativeInfinity;
                    Bearer=null;
                    Assigned=Rally=null;
                    Stations?.Clear();
                    FacingX=FacingY=0;
                }
                else if(size==army.units.Count && now>=updated && now<review)return;
                Refit(now);
            }

            // Use the native membership order, but give each weapon group a
            // compact rank of its own. No changes to Army.units or its order.
            void Refit(double now)
            {
                Refits++;
                updated=now;
                review=now+1.0;
                roster.Clear();
                Close=Ranged=0;
                var members=Army.units;
                size=members.Count;
                for(int i=0;i<size;i++)
                {
                    var a=members[i];
                    if(a==Captain || !Alive(a) || a.army!=Army || a.kingdom!=Captain.kingdom ||
                        a.profession_asset==null || !a.isWarrior() || a._attack_asset==null)continue;
                    bool ranged=a.hasRangeAttack();
                    roster[a.id]=new Member(i,ranged?Ranged++:Close++,ranged);
                }
            }

            internal bool Find(Actor a,double now,out Member rank)
            {
                if(!roster.TryGetValue(a.id,out rank))return false;
                // Even when two swaps leave the army size unchanged, never
                // apply a previous member's seat or the wrong weapon role.
                if(rank.Index>=Army.units.Count || Army.units[rank.Index]!=a || rank.Ranged!=a.hasRangeAttack())
                {
                    Refit(now);
                    return roster.TryGetValue(a.id,out rank);
                }
                return true;
            }

            internal void Issue(Actor a,WorldTile tile,BattleRanks plan,double now,bool march)
            {
                Bearer=a;
                BearerId=a.id;
                Assigned=tile;
                if(march)
                {
                    // A private pursuit must never rotate the entire column.
                    FacingX=plan.Dx;
                    FacingY=plan.Dy;
                }
                LastOrder=now;
                Shape=BattleRanks.Standard(RallyShape,plan.Shape,!march && RallyCurrent(this,now));
            }
        }

        // Created on an actual order; no update
        // loop over the map, population, cities or troops.
        internal static readonly Dictionary<long,Division> Active=new Dictionary<long,Division>();

        [HarmonyPatch(typeof(Army),nameof(Army.Dispose))]
        static class Disband
        {
            static void Prefix(Army __instance)
            {
                if(__instance.data!=null)Active.Remove(__instance.id);
            }
        }

        [HarmonyPatch(typeof(MapBox),nameof(MapBox.clearWorld))]
        static class Unload
        {
            static void Postfix()
            {
                Active.Clear();
                if(CK3LordPlayUI.Instance!=null)CK3LordPlayUI.Instance.ClearBattlePreview();
                compatible=null;
                Posts=Wings=Shots=Refits=MarchChecks=FightChecks=0;
                Formed=MeleeChases=BowChases=RangedPosts=FlankPosts=0;
            }
        }

        internal static BattleStance Preference(Army army,long owner) => ReadStance(army?.data,owner);

        internal static BattleStance ReadStance(ArmyData data,long owner)
        {
            var ints=data?.custom_data_int?.dict;
            var longs=data?.custom_data_long?.dict;
            if(ints==null || longs==null || !ints.TryGetValue(StanceKey,out int code) ||
                !longs.TryGetValue(RealmKey,out long issuer))return BattleStance.Auto;
            return BattleRanks.Preference(code,issuer,owner);
        }

        internal static bool Command(Army army,BattleStance stance)
        {
            if(!Enabled || !CK3LordPlaySystem.IsActive || army?.data==null ||
                army.id!=CK3LordPlaySystem.SelectedArmyId || !CK3LordPlaySystem.IsPlayerArmy(army))return false;
            return Store(army.data,CK3LordPlaySystem.PlayerKingdomId,stance);
        }

        internal static bool Store(ArmyData data,long owner,BattleStance stance)
        {
            if(data==null || owner<=0 || stance>BattleStance.Screen)return false;
            // Missing fields are valid. An explicit JSON null can leave a
            // non-null native wrapper with no backing dictionary. Decline
            // both changes before touching either shared container.
            var ints=data.custom_data_int;
            var longs=data.custom_data_long;
            if(ints!=null && ints.dict==null || longs!=null && longs.dict==null)return false;
            if(stance==BattleStance.Auto)
            {
                if(ints!=null && ints.dict.ContainsKey(StanceKey))data.removeInt(StanceKey);
                if(longs!=null && longs.dict.ContainsKey(RealmKey))data.removeLong(RealmKey);
            }
            else
            {
                data.set(StanceKey,(int)stance);
                data.set(RealmKey,owner);
            }
            return true;
        }

        internal static bool OrdersEnabled => TabletopConfig.Enabled && !Config.worldLoading &&
            !CK3NativeEngine.IsActive && World.world!=null;
        internal static bool Enabled => TabletopConfig.BattleTactics && OrdersEnabled;

        internal static bool Alive(Actor a)
        {
            return a?.data!=null && a.asset!=null && a.isAlive() && !a.isRekt();
        }

        static bool Compatible()
        {
            if(!compatible.HasValue)
                compatible=ResidentGrid.Unmodified(typeof(BehGoToActorTarget),nameof(BehGoToActorTarget.execute)) &&
                    ResidentGrid.Unmodified(typeof(BehGoToTileTarget),nameof(BehGoToTileTarget.execute)) &&
                    ResidentGrid.Unmodified(typeof(BehFindTileNearbyGroupLeader),nameof(BehFindTileNearbyGroupLeader.execute)) &&
                    ResidentGrid.Unmodified(typeof(Actor),nameof(Actor.goTo)) &&
                    ResidentGrid.Unmodified(typeof(ActorMove),nameof(ActorMove.goTo));
            return compatible.Value;
        }

        static bool Free(Actor a)
        {
            return Alive(a) && a.current_tile?.region?.island!=null && a.current_tile.zone!=null &&
                !a.isInsideSomething() && !a.isInMagnet() && !a.under_forces && !a.is_unconscious &&
                !a._has_status_possessed && !a._has_status_strange_urge &&
                !a.isFlying() && !a.isInLiquid() && !a.current_tile.isOnFire() &&
                !ControllableUnit.isControllingUnit(a);
        }

        static bool Soldier(Actor a,bool assembled=false)
        {
            return Free(a) && a.army?.data!=null && a.army.isAlive() &&
                a.army.units!=null && a.army.units.Count>=3 && a.kingdom?.data!=null &&
                a.kingdom.asset!=null && a.kingdom.isAlive() &&
                a.city?.data!=null && a.city.isAlive() && a.city.kingdom==a.kingdom &&
                (assembled || a.army.getCity()==a.city) && a.profession_asset!=null && a.isWarrior() &&
                a._attack_asset!=null && !a.isStatsDirty() &&
                a.ai!=null && a.ai._scheduled_task_id==null && !a.isStarving() &&
                !a.isImportantPerson() && a.id!=CK3LordPlaySystem.PlayerActorId &&
                !SelectedUnit.isSelected(a) && !MoveCamera.isCameraFollowingUnit(a) &&
                UnitSelectionEffect.last_actor!=a;
        }

        static Division Refresh(Army army,Actor captain,Kingdom realm,double now)
        {
            if(!Active.TryGetValue(army.id,out var plan))
            {
                plan=new Division();
                Active.Add(army.id,plan);
            }
            plan.Update(army,captain,realm,now);
            return plan;
        }

        internal static Division Inspect(Army army,Division preview)
        {
            var captain=army?.getCaptain();
            if(army?.data==null || !army.isAlive() || army.units==null || !Alive(captain) ||
                captain.army!=army || captain.kingdom?.data==null || captain.kingdom!=army.getKingdom())return null;
            if(Active.TryGetValue(army.id,out var current) && current.Valid(army,captain,captain.kingdom))
                return current;
            // Looking at an idle army cannot prime its tactical state.
            preview.Update(army,captain,captain.kingdom,World.world.getCurWorldTime());
            return preview;
        }

        static Division Prepare(Actor a,double now,out Member rank)
        {
            rank=default;
            if(!Soldier(a) || !Compatible())return null;
            var captain=a.army.getCaptain();
            if(captain==a || !Free(captain) || captain.army!=a.army || captain.kingdom!=a.kingdom ||
                !a.current_tile.isSameIsland(captain.current_tile))return null;
            var plan=Refresh(a.army,captain,a.kingdom,now);
            return plan.Find(a,now,out rank)?plan:null;
        }

        internal static bool Ground(WorldTile tile,WorldTile anchor)
        {
            // MapRegion boundaries cut straight through passable fields.
            // Require one island and check every crossed cell, including
            // both neighbours of diagonal steps, instead of clipping ranks.
            if(tile?.region?.island==null || anchor?.region?.island==null ||
                !tile.isSameIsland(anchor) || tile.zone==null ||
                tile.building!=null || tile.isOnFire())return false;
            var kind=tile.Type;
            return kind!=null && kind.ground && !kind.liquid && !kind.block && !kind.lava &&
                !kind.ocean && !kind.damaged_when_walked && !kind.damage_units;
        }

        static bool Open(WorldTile tile,WorldTile anchor,Actor a)
        {
            return tile!=a.current_tile && Ground(tile,anchor) &&
                (!tile.isTargeted() || tile.isTargetedBy(a)) && !tile.hasUnits();
        }

        // Short local clearance check. Avoid the game's shared raycast buffer
        // and preserve all original path and collision checks at goTo.
        internal static bool ClearWay(WorldTile from,WorldTile to)
        {
            int x=from.x,y=from.y;
            int dx=Math.Abs(to.x-x),dy=Math.Abs(to.y-y);
            if(dx>10 || dy>10)return false;
            int sx=Math.Sign(to.x-x),sy=Math.Sign(to.y-y),e=dx-dy;
            while(x!=to.x || y!=to.y)
            {
                int decision=e*2;
                bool crossX=decision>-dy;
                bool crossY=decision<dx;
                if(crossX && crossY && (!Ground(World.world.GetTile(x+sx,y),from) ||
                    !Ground(World.world.GetTile(x,y+sy),from)))return false;
                if(crossX){e-=dy;x+=sx;}
                if(crossY){e+=dx;y+=sy;}
                if(!Ground(World.world.GetTile(x,y),from))return false;
            }
            return true;
        }

        internal static bool Wide(WorldTile anchor,int dx,int dy)
        {
            for(int i=1;i<=2;i++)
                if(!Ground(World.world.GetTile(anchor.x-i*dy,anchor.y+i*dx),anchor) ||
                    !Ground(World.world.GetTile(anchor.x+i*dy,anchor.y-i*dx),anchor))return false;
            return true;
        }

        static BattleRanks Design(Division d,WorldTile anchor,int x,int y,bool deploy)
        {
            var stance=Preference(d.Army,d.RealmId);
            if(x==0 && y==0){x=d.FacingX;y=d.FacingY;}
            BattleRanks.Face(x,y,out int dx,out int dy);
            bool wide=(!deploy && stance==BattleStance.Auto) || Wide(anchor,dx,dy);
            var shape=BattleRanks.Choose(stance,d.Close,d.Ranged,deploy,wide);
            return new BattleRanks(shape,d.Close,d.Ranged,dx,dy);
        }

        // Only an explicit ground order starts an immediate rally. Enemy
        // sieges, autonomous marches and any soldier in contact stay native.
        internal static bool ReadyToMarch(Actor a)
        {
            if(!Free(a) || a.ai==null || a.ai._scheduled_task_id!=null || a.ai.task?.in_combat==true ||
                a.has_attack_target || a.attackedBy!=null || a._aggression_targets.Count!=0 ||
                a.isUnderDamageCooldown() || a.isStarving() || a.id==CK3LordPlaySystem.PlayerActorId ||
                SelectedUnit.isSelected(a) || MoveCamera.isCameraFollowingUnit(a) || UnitSelectionEffect.last_actor==a)
                return false;
            string job=a.ai.task?.id;
            return job==null || job==RallyWait || job==ResidentMuster.Follow || job=="city_idle_walking" ||
                job=="nothing" || job=="wait" || job=="wait5" || job=="wait10" || job=="random_move" ||
                job=="warrior_random_move" || job=="warrior_army_captain_idle_walking_city" ||
                job=="warrior_army_captain_waiting" || job=="warrior_army_leader_move_random" ||
                job=="warrior_army_leader_move_to_attack_target" || job=="warrior_train_with_dummy";
        }

        internal static bool CanFollow(Actor a,Actor captain)
        {
            return a!=captain && Soldier(a,true) && a.army==captain.army && a.kingdom==captain.kingdom &&
                ReadyToMarch(a) && a.current_tile.isSameIsland(captain.current_tile);
        }

        internal static bool CanRally(Army army,WorldTile goal)
        {
            if(!OrdersEnabled || army?.data==null || !army.isAlive() || army.units==null || !Compatible() ||
                goal?.region?.island==null || !Ground(goal,goal) || goal.zone==null)return false;
            var captain=army.getCaptain();
            return ReadyToMarch(captain) && captain.army==army && captain.kingdom?.data!=null &&
                captain.kingdom.isAlive() && captain.city?.data!=null && captain.city==army.getCity() &&
                captain.city.isAlive() && captain.city.kingdom==captain.kingdom &&
                captain.current_tile!=goal && captain.current_tile.isSameIsland(goal) &&
                (!goal.isTargeted() || goal.isTargetedBy(captain)) &&
                (goal.zone.city?.kingdom==null || !captain.kingdom.isEnemy(goal.zone.city.kingdom));
        }

        internal static void CancelRally(long armyId)
        {
            if(Active.TryGetValue(armyId,out var d))
            {
                d.Rally=null;
                d.Stations?.Clear();
            }
        }

        // Release only the task we installed. A subsequent engagement,
        // queued decision or direct player control always takes precedence.
        internal static void StopPost(Actor a)
        {
            a.stopMovement();
            a.clearWait();
            a.ai.setTaskBehFinished();
        }

        internal static void ReleaseRanks(Army army,bool includeCaptain)
        {
            CancelRally(army.id);
            var captain=army.getCaptain();
            var realm=army.getKingdom();
            var members=army.units;
            for(int i=0;i<members.Count;i++)
            {
                var a=members[i];
                if(a?.ai?.task?.id!=RallyWait || !includeCaptain && a==captain ||
                    a.army!=army || a.kingdom!=realm || !ReadyToMarch(a))continue;
                StopPost(a);
            }
        }

        static bool TakePost(Actor a,WorldTile goal)
        {
            // setTask(clean) erases movement. goTo reserves the destination
            // even when it fails. Do not strand the actor in an arrival wait.
            var previous=a.ai.task?.id==RallyWait?a.tile_target:null;
            a.setTask(RallyWait,true,false,true);
            if(a.goTo(goal)==ExecuteEvent.True)return true;
            if(a.ai?.task?.id!=RallyWait || a.has_attack_target)return false;
            a.stopMovement();
            if(previous!=null && previous!=goal && Ground(previous,a.current_tile) && !previous.isTargeted() &&
                a.goTo(previous)==ExecuteEvent.True)return false;
            StopPost(a);
            return false;
        }

        internal static bool RallyCurrent(Division d,double now)
        {
            var tile=d.Rally;
            var captain=d.Captain;
            if(tile==null || now<d.RallyAt || now-d.RallyAt>=BattleAssembly.Limit || tile.zone==null ||
                !Alive(captain) || captain.has_attack_target || captain.attackedBy!=null ||
                captain.current_tile==null || captain.city==null || captain.army!=d.Army ||
                captain.ai?.task?.id!=RallyWait)return false;
            return captain.tile_target==tile || captain.current_tile==tile;
        }

        internal const string RallyWait="ck3_tabletop_stand_in_rank";
        static BehaviourTaskActor onStation;

        // Only the task installed by an explicit rally may wait here. Keep
        // the native random arrival delay first, then allow slower soldiers
        // to catch up. Never reassign a unit or restart a cancelled path.
        sealed class GatherRanks : BehaviourActionActor
        {
            public override BehResult execute(Actor a)
            {
                if(!Enabled || !OrdersEnabled || !ReadyToMarch(a) || a.army?.data==null ||
                    a.kingdom?.data==null || a.army.getCaptain()?.data==null ||
                    !Active.TryGetValue(a.army.id,out var d) || d.Stations==null ||
                    d.Stations.Count==0 || !CK3LordPlaySystem.IsPlayerArmy(a.army) ||
                    !d.Valid(a.army,a.army.getCaptain(),a.kingdom) ||
                    d.RallyCity!=a.army.getCity()?.id)return BehResult.Stop;
                double now=World.world.getCurWorldTime();
                if(!RallyCurrent(d,now) || !ReadyToMarch(d.Captain) || d.Rally.isOnFire() ||
                    !AtAssignedPost(a,d))return BehResult.Stop;
                var authority=d.Rally.zone.city?.kingdom;
                if(authority!=null && d.Captain.kingdom.isEnemy(authority))return BehResult.Stop;
                double age=now-d.RallyAt;
                bool review=d.Assembly.Review(age);
                if(!d.Assembly.Hold(age,review && Incoming(d)))return BehResult.Stop;
                a.timer_action=.45f;
                return BehResult.RepeatStep;
            }

            static bool AtAssignedPost(Actor a,Division d)
            {
                if(a==d.Captain)return a.current_tile==d.Rally;
                return d.Stations.At(a.id,a.current_tile.x,a.current_tile.y);
            }

            static bool Incoming(Division d)
            {
                if(d.Captain.current_tile!=d.Rally && d.Captain.tile_target==d.Rally)return true;
                for(int i=0;i<d.Stations.Count;i++)
                {
                    var p=d.Stations[i];
                    var a=World.world.units.get(p.Unit);
                    if(!Alive(a) || a.id!=p.Unit || a.army!=d.Army || a.kingdom!=d.Captain.kingdom ||
                        a.ai?.task?.id!=RallyWait || !ReadyToMarch(a))continue;
                    var tile=World.world.GetTile(p.X,p.Y);
                    if(a.current_tile==tile || !Ground(tile,d.Rally))continue;
                    var path=a.current_path;
                    if(a.tile_target==tile || path!=null && path.Count>0 && path[path.Count-1]==tile)
                        return true;
                }
                return false;
            }
        }

        // Register an interruptible native arrival task only on the first
        // ground command. There is no global patch on idle or combat AI.
        static bool EnsureArrivalTask()
        {
            var tasks=AssetManager.tasks_actor;
            if(tasks==null)return false;
            if(tasks.has(RallyWait))return onStation!=null && tasks.get(RallyWait)==onStation;
            onStation=tasks.add(new BehaviourTaskActor{id=RallyWait,locale_key="task_unit_wait"});
            onStation.setIcon("ui/Icons/iconLoyalty");
            onStation.addBeh(new BehRandomWait(12f,15f));
            onStation.addBeh(new GatherRanks());
            return true;
        }

        // Reserve ranks only for soldiers actually responding to a manual
        // order. Engaged, exhausted, protected or detached members leave no
        // holes. Geometry is evaluated once from the same captain heading.
        internal static void Muster(Army army,Actor captain,List<Actor> squad,out int melee,out int bows)
        {
            squad.Clear();
            melee=bows=0;
            var members=army.units;
            for(int i=0;i<members.Count;i++)
            {
                var a=members[i];
                if(!CanFollow(a,captain))continue;
                squad.Add(a);
                if(a.hasRangeAttack())bows++;else melee++;
            }
        }

        internal static bool Rally(Army army,WorldTile goal,out int followers)
        {
            followers=0;
            if(!CanRally(army,goal) || !EnsureArrivalTask())return false;
            var captain=army.getCaptain();
            if(!Enabled)
            {
                // The formation toggle must not disable the lord's map orders.
                if(!TakePost(captain,goal))return false;
                ReleaseRanks(army,false);
                return true;
            }
            var start=captain.current_tile;
            var squad=new List<Actor>(army.units.Count);
            Muster(army,captain,squad,out int melee,out int bows);
            BattleRanks.Face(goal.x-start.x,goal.y-start.y,out int dx,out int dy);
            var stance=Preference(army,captain.kingdom.id);
            var shape=BattleRanks.Choose(stance,melee,bows,false,Wide(goal,dx,dy));
            var design=new BattleRanks(shape,melee,bows,dx,dy);

            // setTask(pClean:true) clears pending movement. Request each
            // real route AFTER the task change. Native b5_checkPathMovement
            // precedes task execution, so the wait only begins upon arrival.
            if(!TakePost(captain,goal))return false;
            double now=World.world.getCurWorldTime();
            var d=Refresh(army,captain,captain.kingdom,now);
            d.Stations?.Clear();
            d.Rally=goal;
            d.RallyAt=now;
            d.Assembly=default;
            d.RallyCity=army.getCity().id;
            d.RallyShape=shape;
            d.RallyDx=dx;
            d.RallyDy=dy;
            var city=army.getCity();
            city.target_attack_zone=goal.zone;
            city.target_attack_city=null;
            int front=0,rear=0;
            for(int i=0;i<squad.Count;i++)
            {
                var a=squad[i];
                bool ranged=a.hasRangeAttack();
                int rank=ranged?rear++:front++;
                if(!CanFollow(a,captain))continue;
                for(int attempt=0;attempt<2;attempt++)
                {
                    if(!design.Seat(ranged,rank,attempt,out int u,out int v))continue;
                    var post=World.world.GetTile(goal.x+u,goal.y+v);
                    if(!Open(post,goal,a) || !ClearWay(goal,post))continue;
                    if(TakePost(a,post))
                    {
                        // Keep the actual alternate position too. A blocked,
                        // engaged or unassigned unit gets no marker.
                        if(d.Stations==null)d.Stations=new BattleStations(Math.Min(64,squad.Count));
                        d.Stations.Add(new BattlePost(a.id,post.x,post.y,ranged));
                        d.Issue(a,post,design,now,true);
                        Posts++;
                        followers++;
                    }
                    break;
                }
            }
            return true;
        }

        // Native captain, target region and manual army orders have priority.
        // Existing off-screen LOD remains the fallback, including on blocked
        // approaches, for sleeping formations and on other mods' orders.
        internal static WorldTile March(Actor a,WorldTile fallback)
        {
            if(!Enabled || fallback?.region==null || !Alive(a) || a.ai?.task?.id!=ResidentMuster.Follow ||
                a.city==null || a.has_attack_target || a.attackedBy!=null ||
                a._aggression_targets.Count!=0 || a.isUnderDamageCooldown())return fallback;
            MarchChecks++;
            double now=World.world.getCurWorldTime();
            var d=Prepare(a,now,out var member);
            if(d==null)return fallback;
            var leader=d.Captain;
            if(RallyCurrent(d,now))return fallback;
            var path=leader.current_path;
            var goal=path==null || path.Count==0?leader.current_tile:path[path.Count-1];
            if(goal?.region?.island==null || goal.region!=fallback.region || goal.zone==null ||
                !goal.isSameIsland(a.current_tile) || goal.isOnFire())return fallback;
            var objective=a.city.target_attack_zone?.centerTile;
            if(objective==null)return fallback;
            int x=goal.x-leader.current_tile.x;
            int y=goal.y-leader.current_tile.y;
            if(x==0 && y==0){x=objective.x-goal.x;y=objective.y-goal.y;}
            bool contact=leader.has_attack_target || leader.attackedBy!=null ||
                Toolbox.SquaredDistTile(leader.current_tile,objective)<=256;
            var design=Design(d,goal,x,y,contact);
            Formed++;
            for(int attempt=0;attempt<2;attempt++)
            {
                if(!design.Seat(member.Ranged,member.Rank,attempt,out int u,out int v))continue;
                var tile=World.world.GetTile(goal.x+u,goal.y+v);
                if(!Open(tile,goal,a) || !ClearWay(goal,tile))continue;
                d.Issue(a,tile,design,now,true);
                Posts++;
                return tile;
            }
            return fallback;
        }

        internal static WorldTile Pursuit(Actor a,WorldTile native)
        {
            if(!Enabled || a?.army==null || a.ai?.task?.id!="fighting" || !a.has_attack_target ||
                a.ai.task.in_combat==false || a.beh_actor_target!=a.attack_target ||
                !(a.ai.action is BehGoToActorTarget action) || !action.calibrate_target_position ||
                action.check_actor_target_position_distance<1f)return native;
            FightChecks++;
            var enemy=a.attack_target?.a;
            if(!Alive(enemy) || enemy.current_tile!=native || native?.region?.island==null || native.isOnFire() ||
                enemy.isInsideSomething() || enemy.isFlying() || enemy.isInLiquid() ||
                enemy.kingdom?.data==null || enemy.kingdom.asset==null || !enemy.kingdom.isAlive())return native;
            double now=World.world.getCurWorldTime();
            var d=Prepare(a,now,out var member);
            if(d==null || !a.kingdom.isEnemy(enemy.kingdom) ||
                !a.current_tile.isSameIsland(native) || a.isInAttackRange(enemy))return native;
            if(member.Ranged)BowChases++;else MeleeChases++;
            var anchor=d.Captain.current_tile;
            var design=Design(d,native,native.x-anchor.x,native.y-anchor.y,true);
            float reach=a.getAttackRange()+enemy.stats["size"];
            if(!design.Approach(member.Ranged,member.Rank,a.current_tile.x-native.x,
                a.current_tile.y-native.y,reach,out int u,out int v))return native;
            if(member.Ranged)RangedPosts++;else FlankPosts++;
            var post=World.world.GetTile(native.x+u,native.y+v);
            if(!Open(post,native,a) || !ClearWay(native,post))return native;
            float x=post.x-enemy.current_position.x,y=post.y-enemy.current_position.y;
            if(x*x+y*y>=reach*reach)return native;
            d.Issue(a,post,design,now,false);
            if(member.Ranged)Shots++;else Wings++;
            return post;
        }

        // Preserve the native task's validation, return value and failure
        // branches. Hook only its single call site, never general navigation.
        [HarmonyPatch(typeof(BehGoToActorTarget),nameof(BehGoToActorTarget.execute))]
        static class Contact
        {
            static ExecuteEvent Go(Actor actor,WorldTile target,bool water,bool blocks,bool lava,int limit)
            {
                if(actor?.army!=null && actor.ai?.task?.id=="fighting" && !blocks && !lava && limit==0)
                    target=Pursuit(actor,target);
                return actor.goTo(target,water,blocks,lava,limit);
            }

            [HarmonyPriority(Priority.Last)]
            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                CombatHook=false;
                var body=new List<CodeInstruction>(instructions);
                var original=AccessTools.Method(typeof(Actor),nameof(Actor.goTo),
                    new[]{typeof(WorldTile),typeof(bool),typeof(bool),typeof(bool),typeof(int)});
                if(original==null || original.ReturnType!=typeof(ExecuteEvent))return body;
                int i=body.FindIndex(op=>op.Calls(original));
                if(i<0 || body.FindLastIndex(op=>op.Calls(original))!=i)return body;
                body[i].opcode=OpCodes.Call;
                body[i].operand=AccessTools.Method(typeof(Contact),nameof(Go));
                CombatHook=true;
                return body;
            }
        }
    }
}
