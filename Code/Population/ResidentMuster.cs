using System;
using System.Collections.Generic;
using ai.behaviours;
using HarmonyLib;
using UnityEngine;

namespace CK3TabletopMod
{
    // Soldiers stay in the army and in the native battle/vision pipeline.
    // Share only the idle muster and the rally point for a follow order.
    // No actor is removed, frozen, teleported, or assigned a new health pool.
    internal static class ResidentMuster
    {
        internal const string Follow="warrior_army_follow_leader";
        internal const string Walk="city_idle_walking";
        internal static int Watches,Orders,ShortWalks,OnPatrol;
        internal static double SavedTiles;
        internal static int Holds,Reviews,Alarms,Near,Planned,Seats,Shared;
        static bool? supported;
        static MusterWait<Actor> waits=new MusterWait<Actor>();
        internal static int LateDecisions { get { return waits.Expired; } }
        internal static int ChangedArmies { get { return waits.ChangedOrders; } }

        sealed class Column
        {
            internal int Frame=-1;
            internal Actor Captain;
            internal long CaptainId,ArmyId;
            internal Kingdom Realm;
            internal MapChunk Chunk;
            internal WorldTile Goal;
            internal ResidentFormation Formation;
            internal bool Contact;
        }
        static readonly Dictionary<Army,Column> columns=new Dictionary<Army,Column>();

        internal static void Clear()
        {
            columns.Clear();
            waits=new MusterWait<Actor>();
            Holds=Reviews=Alarms=Near=Planned=Seats=Shared=Watches=Orders=ShortWalks=OnPatrol=0;
            SavedTiles=0;
            supported=null;
        }

        static bool Ready(Actor a)
        {
            if(!ResidentWorld.Enabled || ResidentWorld.Registered<90000 || Config.worldLoading ||
                a?.army==null || a.city==null || a.kingdom==null || !a.isWarrior() ||
                a.data==null || !a.isAlive() || Config.time_scale_asset?.multiplier!=5 ||
                SimGlobals.m.unit_chunk_sight_range!=1 || CK3NativeEngine.IsActive)return false;
            if(!supported.HasValue)
                supported=ResidentGrid.Unmodified(typeof(BehMakeDecision),"execute") &&
                    ResidentGrid.Unmodified(typeof(BehGoToTileTarget),"execute") &&
                    ResidentGrid.Unmodified(typeof(BehFindTileNearbyGroupLeader),"execute") &&
                    ResidentGrid.Unmodified(typeof(BehCityActorGetRandomIdleTile),"execute") &&
                    ResidentGrid.Unmodified(typeof(Actor),"isArmyGroupWarrior") &&
                    ResidentGrid.Unmodified(typeof(Kingdom),"isEnemy");
            return supported.Value;
        }

        static bool InView(Actor actor)
        {
            return actor.is_visible || actor.id==CK3LordPlaySystem.PlayerActorId || actor.isFavorite() ||
                actor.current_tile?.zone==null || actor.current_tile.zone.visible ||
                SelectedUnit.isSelected(actor) || MoveCamera.isCameraFollowingUnit(actor) ||
                ControllableUnit.isControllingUnit(actor) || UnitSelectionEffect.last_actor==actor;
        }

        static bool InAction(Actor actor)
        {
            return CK3Cavalry.HorseAlert(actor) || actor.has_attack_target || actor.attackedBy!=null || actor.ai?.task?.in_combat==true ||
                actor._aggression_targets.Count!=0 || actor.under_forces || actor.is_unconscious ||
                actor.is_inside_boat || actor.is_inside_building || actor.isInMagnet() ||
                actor._has_status_possessed || actor._has_status_strange_urge ||
                actor.current_tile==null || actor.current_tile.isOnFire();
        }

        // This is an extra conservative wake test. It never populates,
        // replaces or clears EnemiesFinder, and consumes no random numbers.
        static bool Threat(MapChunk chunk,Kingdom own)
        {
            if(chunk==null)return true;
            var ids=chunk.objects.kingdoms;
            for(int i=0;i<ids.Count;i++)
            {
                if(ids[i]==own.id)continue;
                var realm=World.world.kingdoms.getCivOrWildViaID(ids[i]);
                if(realm==null || realm.asset==null || own.isEnemy(realm))return true;
            }
            return false;
        }

        static bool Contact(WorldTile tile,Kingdom own)
        {
            var chunk=tile?.chunk;
            if(chunk?.neighbours_all==null || Threat(chunk,own))return true;
            var next=chunk.neighbours_all;
            for(int i=0;i<next.Length;i++)if(Threat(next[i],own))return true;
            return false;
        }

        static Column Formation(Actor a,int frame,bool ordered=false,bool idleWalk=false)
        {
            Army army=a.army;
            var chief=army.getCaptain();
            if(chief==null || chief==a || chief.isRekt() || !chief.isAlive() || chief.kingdom!=a.kingdom ||
                chief.army!=army || a.isImportantPerson() || a.hasPlot() ||
                a.id==CK3SuccessionPatches.GetDesignatedHeirId(a.kingdom) ||
                a.clan!=null && a.clan.getChief()==a)return null;
            if(InView(a) || InView(chief)){Near++;return null;}
            if(!ResidentFormation.Allowed(ordered,idleWalk,a.isHungry(),a.hasClan(),a.isStarving(),
                    InAction(a) || InAction(chief)) || a.city.isInDanger() || a.city.isGettingCaptured() ||
                a.city.isCityUnderDangerFire() || a.isStatsDirty() ||
                a.getHealthRatio()<.95f || a.isUnderDamageCooldown() || a.isFlying() || a.isInLiquid() ||
                a.ai?._scheduled_task_id!=null || !a.current_tile.isSameIsland(chief.current_tile))
            {Alarms++;return null;}
            if(!columns.TryGetValue(army,out var column))
            {
                if(columns.Count>=2048)columns.Clear();
                columns.Add(army,column=new Column());
            }
            // Army/actor references can be reused by the native object pool.
            // A new captain may approach an unchanged destination from another side.
            bool changed=column.Captain!=chief || column.CaptainId!=chief.id ||
                column.ArmyId!=army.id || column.Realm!=a.kingdom;
            if(changed || column.Frame!=frame || column.Chunk!=chief.current_tile.chunk)
            {
                if(changed)column.Goal=null;
                column.Frame=frame;
                column.Captain=chief;
                column.CaptainId=chief.id;
                column.ArmyId=army.id;
                column.Realm=a.kingdom;
                column.Chunk=chief.current_tile.chunk;
                column.Contact=Contact(chief.current_tile,a.kingdom);
            }
            // Chunk occupancy is fixed for this update. Individual targets
            // can change between two members of the same column, though.
            if(!column.Contact)
            {
                var members=army.units;
                for(int i=0;i<members.Count;i++)
                {
                    var member=members[i];
                    if(member!=null && !CK3Cavalry.HorseAlert(member) && !member.has_attack_target && member.attackedBy==null &&
                        member.ai?.task?.in_combat!=true && member._aggression_targets.Count==0)continue;
                    Alarms++;
                    return null;
                }
            }
            if(column.Contact || a.current_tile.chunk!=chief.current_tile.chunk && Contact(a.current_tile,a.kingdom))
            {Alarms++;return null;}
            return column;
        }

        // Pure eligibility probes are also used by the in-game interaction
        // checks. Only an actual job request may start or consume a wait.
        internal static bool Defer(Actor actor)
        {
            if (actor==null) return false;
            bool hold=Hold(actor);
            bool result=waits.Wait(actor,hold ? actor.id : -1,hold ? actor.army.id : -1,Time.frameCount,hold);
            if (hold && !result) Holds--;
            return result;
        }

        internal static bool Hold(Actor actor)
        {
            if(!Ready(actor) || actor.is_moving || actor.isUsingPath() || actor.current_tile?.zone?.city!=actor.city ||
                actor.city.hasAttackZoneOrder() || actor.city.kingdom!=actor.kingdom)return false;
            int frame=Time.frameCount;
            if(!ResidentFormation.Hold(actor.army.id,actor.id,frame,true,true,true))return false;
            var column=Formation(actor,frame);
            if(column==null)return false;
            var leader=column.Captain;
            if(leader.is_moving || leader.isUsingPath() || leader.current_tile.zone.city!=actor.city ||
                Toolbox.SquaredDistVec2(leader.current_tile.pos,actor.current_tile.pos)>144)return false;
            // A repeat is reconsidered next update. Do not put the actor
            // on a wait timer, or a selection/attack would arrive too late.
            Holds++;
            return true;
        }

        static bool Usable(WorldTile t,WorldTile original,Actor a)
        {
            if(t==null || t==a.current_tile || t.region!=original.region || t.zone==null || t.zone.visible ||
                t.building!=null || t.isOnFire() || t.isTargeted())return false;
            var kind=t.Type;
            return kind.ground && !kind.block && !kind.damage_units && !kind.damaged_when_walked &&
                !kind.liquid && !kind.lava && !kind.ocean;
        }

        // The native task already chose the captain's region and consumed
        // its usual random draw. Commit only immediately before native goTo.
        // Attack AI, path validation, travel, encounters and arrival stay native.
        internal static WorldTile Destination(Actor actor)
        {
            var original=actor.beh_tile_target;
            if(original==null || actor.ai?.task?.id!=Follow || !Ready(actor) ||
                !actor.city.hasAttackZoneOrder() || actor.has_attack_target)return original;
            Reviews++;
            var column=Formation(actor,Time.frameCount,true);
            if(column==null)return original;
            var captain=column.Captain;
            var path=captain.current_path;
            var goal=path!=null && path.Count!=0?path[path.Count-1]:captain.current_tile;
            if(goal?.region==null || goal.region!=original.region || goal.zone==null || goal.zone.visible ||
                original.zone==null || original.zone.visible || original.isOnFire() || goal.isOnFire() ||
                !actor.current_tile.isSameIsland(goal) || Contact(goal,actor.kingdom) ||
                original.chunk!=goal.chunk && Contact(original,actor.kingdom))return original;
            if(column.Goal!=goal)
            {
                column.Goal=goal;
                var start=captain.current_tile;
                column.Formation.Design(start.x,start.y,goal.x,goal.y);
                Planned++;
            }
            else Shared++;
            int index=actor.army.units.IndexOf(actor);
            if(index<0)return original;
            // Give each member its own file of alternatives. A blocked
            // primary location must not borrow another member's place.
            int size=actor.army.units.Count;
            for(int i=0;i<4 && index<ResidentFormation.Capacity;i++,index+=size)
            {
                column.Formation.Seat(index,out int x,out int y);
                var tile=World.world.GetTile(x,y);
                if(!Usable(tile,original,actor) ||
                    tile.chunk!=goal.chunk && Contact(tile,actor.kingdom))continue;
                if(actor.hasClan() || actor.isHungry())Orders++;
                Seats++;
                return tile;
            }
            return original;
        }

        // An offscreen garrison on the idle walking task may regroup in
        // its home town. Only shorten a long walk to an unreserved safe
        // post. Orders, encounters and individual jobs use the native path.
        internal static WorldTile Guard(Actor a)
        {
            var original=a.beh_tile_target;
            if(original?.zone==null || original.zone.visible || original.isOnFire() ||
                a.ai?.task?.id!=Walk || !Ready(a) || a.city.hasAttackZoneOrder() ||
                a.kingdom!=a.city.kingdom || a.current_tile?.zone?.city!=a.city ||
                original.zone.city!=a.city || a.is_moving || a.isUsingPath())return original;
            var home=a.current_tile;
            float distance=Toolbox.SquaredDistVec2(home.pos,original.pos);
            if(distance<100)return original;
            // Keep a single waypoint in the home town even when the guard
            // captain is on patrol. Do not chase the captain or reschedule AI.
            var column=Formation(a,Time.frameCount,idleWalk:true);
            if(column==null)return original;
            var captain=column.Captain;
            var baseTile=captain.current_tile;
            if(captain.city!=a.city || baseTile.zone.city!=a.city || baseTile.region!=home.region ||
                Contact(original,a.kingdom))return original;
            int size=a.army.units.Count,index=a.army.units.IndexOf(a);
            if(index<0)return original;
            for(int j=0;j<4 && index<ResidentFormation.Capacity;j++,index+=size)
            {
                ResidentFormation.Watch(index,out int dx,out int dy);
                var post=World.world.GetTile(baseTile.x+dx,baseTile.y+dy);
                if(!Usable(post,baseTile,a) || post.zone.city!=a.city ||
                    post.chunk!=baseTile.chunk && Contact(post,a.kingdom))continue;
                float next=Toolbox.SquaredDistVec2(home.pos,post.pos);
                if(!ResidentFormation.Shorter(distance,next))continue;
                if(a.isHungry() || a.hasClan())ShortWalks++;
                if(captain.is_moving || captain.isUsingPath())OnPatrol++;
                SavedTiles+=Math.Sqrt(distance)-Math.Sqrt(next);
                Watches++;
                return post;
            }
            return original;
        }

        [HarmonyPatch(typeof(BehGoToTileTarget), nameof(BehGoToTileTarget.execute))]
        internal static class March
        {
            static void Prefix(Actor pActor)
            {
                if(pActor?.army==null)return;
                var task=pActor.ai?.task?.id;
                if(task==Follow)pActor.beh_tile_target=CK3BattleTactics.March(pActor,Destination(pActor));
                else if(task==Walk)pActor.beh_tile_target=Guard(pActor);
            }
        }
    }
}
