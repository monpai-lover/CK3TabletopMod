using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using ai.behaviours;
using Rules = CK3TabletopMod.CK3CavalryRules;

namespace CK3TabletopMod
{
    public static partial class CK3Cavalry
    {
        // In a combined checkout ResidentPlanning already owns the warrior
        // decision prefix. Never install a second decision scheduler there.
        static readonly bool residentMuster =
            typeof(Main).Assembly.GetType("CK3TabletopMod.ResidentMuster", false) != null;
        static partial void ReadCensusMode(ref bool enabled);

        internal static bool ProtectFromCensus(ActorData a)
        {
            if (a==null) return false;
            if (a.asset_id==HorseId || a.army>=0) return true;
            a.get(HorseKey,out long mount,0L);
            if(mount>0)return true;
            // Newly spawned animals may not have serialized their asset_id yet.
            // Use the matching live record, never a pooled actor from another map.
            return Horses.Count!=0 && Horses.TryGetValue(a.id,out var horse) &&
                ReferenceEquals(horse.HorseData,a) && horse.SameHorse;
        }

        // Cleared with the map. No pooled Actor is used as an identity key.
        sealed class Watch
        {
            internal int Frame, Pass, Size;
            internal long Captain,Realm;
            internal bool Alert;
        }
        // One rendered frame can contain multiple native simulation updates.
        // Share quiet results only across the same completed actor pass.
        static int horsePass;
        static readonly Dictionary<long,Watch> columns=new Dictionary<long,Watch>();
        static readonly Dictionary<long,int> waitingDecisions=new Dictionary<long,int>();
        internal static int ThinHorseTicks, ArmyWaits, ColumnChecks, FullHorseTicks;
        static void ClearMountedLod()
        {
            columns.Clear();
            waitingDecisions.Clear();
            ThinHorseTicks=ArmyWaits=ColumnChecks=FullHorseTicks=0;
        }

        static bool LodActive()
        {
            if(!CurrentWorld || Config.worldLoading || !TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions ||
               CK3NativeEngine.IsActive || CK3MapReplaySystem.IsReplaying || World.world.isPaused()) return false;
            bool active=Config.time_scale_asset?.multiplier>=5 || units.Count>=3000;
            ReadCensusMode(ref active);
            return active;
        }

        static bool Alert(Actor a)
        {
            return a==null || a.data==null || !a.isAlive() || a.has_attack_target ||
                a.attackedBy!=null || a.ai?.task?.in_combat==true ||
                (a._aggression_targets!=null && a._aggression_targets.Count>0) ||
                a.isUnderDamageCooldown() || a.under_forces || a.is_unconscious ||
                a.is_inside_boat || a.is_inside_building || a._has_status_possessed ||
                a.current_tile?.zone==null || a.current_tile.isOnFire();
        }
        static bool Watched(Actor a)
        {
            return a.is_visible || a.current_tile?.zone==null || a.current_tile.zone.visible ||
                a.isFavorite() || PlayerControlled(a) || SelectedUnit.isSelected(a) ||
                ControllableUnit.isControllingUnit(a) || MoveCamera.isCameraFollowingUnit(a) ||
                UnitSelectionEffect.last_actor==a;
        }
        static bool Danger(MapChunk chunk, Kingdom realm, ref PatrolSight<MapChunk> seen)
        {
            if (chunk==null || chunk.objects.kingdoms==null) return true;
            var ids=chunk.objects.kingdoms;
            for(int i=0;i<ids.Count;i++)
            {
                long id=ids[i];
                if(id==realm.id || seen.Friendly(id))continue;
                var other=World.world.kingdoms.getCivOrWildViaID(id);
                if(other==null || other.asset==null || realm.isEnemy(other))return true;
                seen.Friend(id);
            }
            return false;
        }
        static bool NearEnemy(MapChunk chunk, Kingdom realm, ref PatrolSight<MapChunk> seen)
        {
            if (chunk==null || chunk.neighbours_all==null || Danger(chunk,realm,ref seen))return true;
            foreach(var n in chunk.neighbours_all)if(Danger(n,realm,ref seen))return true;
            seen.Remember(chunk);
            return false;
        }

        static bool QuietColumn(Actor a, int frame)
        {
            if(Alert(a) || Watched(a) || a.army==null || !a.army.isAlive() || a.army.units==null ||
                a.kingdom==null || a.army.getKingdom()!=a.kingdom || !a.isWarrior() ||
                a.city==null || a.city.isGettingCaptured() || a.city.isInDanger() ||
                a.city.isCityUnderDangerFire() || SimGlobals.m.unit_chunk_sight_range!=1)return false;
            var army=a.army;
            var captain=army.getCaptain();
            if(Alert(captain) || captain.army!=army || captain.kingdom!=a.kingdom || Watched(captain))return false;
            if(!columns.TryGetValue(army.id,out var w))
            {
                if(columns.Count>=2048)columns.Clear();
                columns.Add(army.id,w=new Watch {Frame=-1});
            }
            // Local even when the army has a watch from earlier in this pass.
            // Member activity, a new tile and any new danger are still checked.
            var seen=new PatrolSight<MapChunk>();
            if(w.Frame!=frame || w.Pass!=horsePass || w.Size!=army.units.Count || w.Captain!=captain.id || w.Realm!=a.kingdom.id)
            {
                ColumnChecks++;
                w.Frame=frame;w.Captain=captain.id;w.Realm=a.kingdom.id;
                w.Pass=horsePass;w.Size=army.units.Count;
                w.Alert=NearEnemy(captain.current_tile.chunk,a.kingdom,ref seen);
                if(!w.Alert)
                {
                    var group=army.units;
                    for(int i=0;i<group.Count;i++)
                    {
                        var member=group[i];
                        if(Alert(member) || member.army!=army || member.kingdom!=a.kingdom || Watched(member) ||
                            (Owners.TryGetValue(member.id,out var m) && (m.Owner!=member ||
                             !m.SameHorse || Alert(m.Horse) || Watched(m.Horse))))
                        { w.Alert=true; break; }
                        var chunk=member.current_tile.chunk;
                        if(chunk!=captain.current_tile.chunk && !seen.Clear(chunk) && NearEnemy(chunk,a.kingdom,ref seen))
                        { w.Alert=true; break; }
                    }
                }
            }
            return !w.Alert && (a.current_tile.chunk==captain.current_tile.chunk ||
                seen.Clear(a.current_tile.chunk) || !NearEnemy(a.current_tile.chunk,a.kingdom,ref seen));
        }

        // Never delay a path, attack, meal, new order, movement or charge.
        // This only coalesces repeated idle decision requests while stationed.
        internal static bool HoldArmyDecision(Actor a)
        {
            if(a?.army==null || !LodActive() || a.data==null || a.city==null ||
                a.city.kingdom!=a.kingdom || a.city.hasAttackZoneOrder() ||
                a.current_tile?.zone?.city!=a.city || a.is_moving || a.isUsingPath() ||
                a.army.getCaptain()==a || a.hasClan() || a.hasPlot() || a.isImportantPerson() ||
                a.ai?._scheduled_task_id!=null || a.isHungry() || a.isStarving() ||
                a.isStatsDirty() || a.getHealthRatio()<.95f ||
                a.id==CK3SuccessionPatches.GetDesignatedHeirId(a.kingdom))return false;
            int frame=Time.frameCount;
            if(!Rules.Defer(a.army.id,a.id,frame,true) || !QuietColumn(a,frame))
            {
                waitingDecisions.Remove(a.id);
                return false;
            }
            var chief=a.army.getCaptain();
            if(chief.is_moving || chief.isUsingPath() || chief.current_tile.zone.city!=a.city ||
                (chief.current_position-a.current_position).sqrMagnitude>144)return false;
            if(waitingDecisions.TryGetValue(a.id,out int since))
            {
                // Even a native AI batch revisited only every fourth frame
                // must receive a decision; do not wait on the phase forever.
                if(unchecked((uint)(frame-since))>=3u){waitingDecisions.Remove(a.id);return false;}
            }
            else
            {
                if(waitingDecisions.Count>=4096)waitingDecisions.Clear();
                waitingDecisions[a.id]=frame;
            }
            ArmyWaits++;
            return true;
        }

        [HarmonyPatch(typeof(BehMakeDecision),nameof(BehMakeDecision.execute))]
        private static class IdleArmy
        {
            static bool Prepare() { return !residentMuster; }
            static bool Prefix(Actor pActor,ref BehResult __result)
            {
                if(!HoldArmyDecision(pActor))return true;
                __result=BehResult.RepeatStep;
                return false;
            }
        }

        // Only off-camera pose work is phased for moving riders. A charge
        // accumulates real distance every tick and the horse keeps its real
        // position, health, identity, island checks and native targetability.
        static bool CanThinPose(Mount m,double now,bool wounded,bool recoil)
        {
            if(wounded || recoil || m.Pursuing || m.DrawAt>=0 || now-m.ChangedAt<Rules.MountTime ||
                now-m.HitAt<Rules.HurtTime || now-m.StrikeAt<Rules.StrikeTime ||
                now-m.ImpactAt<Rules.ImpactTime || now-m.LooseAt<Rules.LooseTime ||
                !m.Issued || !LodActive() || Alert(m.Horse) || Watched(m.Horse))return false;
            int frame=Time.frameCount;
            if(m.Owner==null)
                return !m.Horse.is_moving && m.InsetTile==null && Rules.Defer(m.Stud,m.HorseId,frame,true);
            return m.Riding && m.Owner.army!=null && Rules.Defer(m.Owner.army.id,m.OwnerId,frame,true)
                && QuietColumn(m.Owner,frame);
        }
    }
}
