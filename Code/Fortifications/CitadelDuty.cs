using System;
using System.Collections.Generic;
using UnityEngine;
using P=CK3TabletopMod.Fortifications.CitadelPlan;

namespace CK3TabletopMod.Fortifications
{
    internal static partial class Citadels
    {
        // Hold the identity as well as the reference. WorldBox recycles Actor
        // objects when a person dies or returns to the population register.
        sealed class Duty
        {
            internal Actor Unit;
            internal long Id;
            internal int Side,Station,Stair,Section,Landing;
            internal double Until,NextOrder,Climb;
            internal float Height;
            internal Vector2 Offset;
            internal bool Valid {get{return Living(Unit) && Unit.id==Id;}}
            internal void Bind(Actor a,double until)
            {
                Unit=a;Id=a.id;Until=until;Climb=NextOrder=0;Height=0;Offset=Vector2.zero;
            }
            internal void Clear()
            {
                if(Unit!=null && deck.TryGetValue(Unit,out var hold) && hold==this)deck.Remove(Unit);
                if(Unit!=null && posted.TryGetValue(Unit,out var route) && route==this)posted.Remove(Unit);
                if(Unit!=null && workers.TryGetValue(Unit,out var builder) && builder==this)workers.Remove(Unit);
                Unit=null;Height=0;Climb=0;Offset=Vector2.zero;
            }
        }
        static readonly Dictionary<Actor,Duty> workers=new Dictionary<Actor,Duty>();
        static readonly Dictionary<Actor,Duty> posted=new Dictionary<Actor,Duty>();
        static readonly Dictionary<Actor,Duty> deck=new Dictionary<Actor,Duty>();
        static bool OnDeck(Actor a,out Duty slot)
        {
            slot=null;
            return deck.Count!=0 && a!=null && deck.TryGetValue(a,out slot) && slot.Valid && slot.Height>.035f;
        }
        static bool Free(Actor a)
        {
            return Living(a) && a.asset!=null && a.profession_asset!=null && !a.asset.is_boat && !a.isBaby() &&
                !a.isFlying() && !a.isInsideSomething() && !a.under_forces && !a.is_unconscious &&
                !a._has_status_possessed && !a._has_status_strange_urge && !a.isInMagnet() &&
                !ControllableUnit.isControllingUnit(a) && !a.current_tile.isOnFire() && !a.isInLiquid() &&
                !a.isStarving() && !a.hasStatusStunned();
        }
        static bool Reached(Actor a,WorldTile b)
        {
            return b!=null && (a.current_position-(Vector2)b.posV3).sqrMagnitude<.48f;
        }
        static bool Order(Duty d,WorldTile goal,double now)
        {
            if(goal==null || d.NextOrder>now || !d.Valid)return false;
            var a=d.Unit;d.NextOrder=now+1.4;
            if(a.is_moving && a.tile_target==goal)return true;
            if(a.has_attack_target || a.isUnderDamageCooldown())return false;
            a.stopMovement();
            if(a.goTo(goal)==ai.ExecuteEvent.False)return false;
            a.timer_action=0;
            return true;
        }
        sealed class Fort
        {
            internal Fort Inner,Outer;
            internal int StreetWork;
            internal bool HasStreetWork {get{return Plan.SpansReady && Plan.SurveyDone && StreetWork<Plan.Streets.Count;}}
            internal readonly City City;
            internal readonly long Id;
            internal readonly P Plan;
            internal Kingdom Owner;
            internal double Next;
            internal bool Alert,Dirty;
            internal bool Manual {get{return Plan.ManualSeal;}set{Plan.ManualSeal=value;Dirty=true;}}
            bool repairs;
            internal int Ram=-1;
            double nextImpact;
            readonly MapChunk[] watch=new MapChunk[4];
            internal int Rebuild=15;
            internal readonly Mesh[] Batches=new Mesh[4];
            internal float GroundScale;
            internal int Color;
            internal bool East;
            readonly Duty worker=new Duty();
            readonly Duty[] archers=new Duty[8];
            readonly Duty[] contacts=new Duty[24];
            readonly double[] gateBlows=new double[12];
            int head,hire,armyCursor,partCursor,active=-1;
            int rosterOffset;
            double nextHire;
            internal bool Assigned(Actor a){return worker.Unit==a && worker.Id==a.id;}
            internal int JobIndex {get{return active;}}
            internal int JobSite {get{return workingAt;}}
            double alertUntil,ordinaryReview;
            internal Fort(City city,P p)
            {
                City=city;Id=city.id;Plan=p;Owner=CK3WarSystem.GetOccupier(city)??city.kingdom;
                for(int d=0;d<4;d++)watch[d]=Tile(p,p.Gates[d]+P.Steps[d]*3)?.chunk;
                repairs=DirtyHealth();
                for(int i=0;i<archers.Length;i++)archers[i]=new Duty();
                for(int i=0;i<contacts.Length;i++)contacts[i]=new Duty();
                Style();
            }
            internal bool Alive {get{return Live(City) && City.id==Id;}}
            internal void Style()
            {
                int arch=CK3InstitutionSystem.GetKingdomArchStyle(Owner);
                East=arch==CK3InstitutionSystem.ArchEastAsia || arch==CK3InstitutionSystem.ArchJapanese || arch==CK3InstitutionSystem.ArchSEAsia;
                var palette=CK3OccupationFront.Heraldry(Owner);
                Color32 c=palette!=null?(Color32)palette.getColorMain():new Color32(196,62,42,255);
                Color=c.r<<16|c.g<<8|c.b;
                Rebuild=15;
            }
            internal string Status()
            {
                if(!Plan.SurveyDone || !Plan.SpansReady)
                {
                    string job=!Plan.SpansReady?L("架桥","Building bridge"):L("勘测放线","Surveying");
                    return City.name+" · "+job+" "+(!Plan.SpansReady?Plan.BridgeWork+"/"+(6*Plan.Bridges):Plan.Surveyed+"/"+Plan.Parts.Count)
                        +(worker.Valid?L("  居民 #","  Worker #")+worker.Id:L("  等待工匠","  Awaiting a builder"));
                }
                string state=!Plan.Finalized?L("营造","Building"):Plan.Destroyed>0?L("缺口","Breach"):
                    Alert?L("围城","Siege"):Manual?L("闭门","Sealed"):L("通行","Open");
                int stationed=0;foreach(var d in archers)if(d.Height>0)stationed++;
                string cost="";
                if(active>=0 && !Plan.Finalized)
                {
                    var p=Plan.Parts[active];
                    cost=p.Work==0?L("  木","  Wood ")+p.Wood+L(" 石"," Stone ")+p.Stone:
                        L("  工程 ","  Progress ")+p.Work+"/"+p.Cost;
                }
                return City.name+" · "+state+"   "+Plan.Completed+"/"+Plan.Parts.Count+
                    L(" 段  驻防 "," sections  Archers ")+stationed+cost;
            }
            internal void Release()
            {
                foreach(var d in archers)d.Clear();worker.Clear();
                for(int d=0;d<4;d++)if(Batches[d]!=null)UnityEngine.Object.Destroy(Batches[d]);
            }
            internal void Stale()
            {
                var town=ResidentWorld.Get(City);
                if(town!=null)town.Stale=true;
            }
            internal void Sync(int index)
            {
                var part=Plan.Parts[index];
                for(int j=0;j<part.Length;j++)
                {
                    int k=part.At(j);
                    if(Plan.Retained(k))continue;
                    var t=Tile(Plan,k);
                    if(t!=null)walls[Index(t)]=(byte)(Plan.Blocks(k)?2:1);
                }
                Rebuild|=1<<part.Side;Dirty=true;Stale();
            }
            bool ClearSite(int part)
            {
                var section=Plan.Parts[part];
                for(int i=0;i<section.Length;i++)
                {
                    if(Plan.Retained(section.At(i)))continue;
                    var t=Tile(Plan,section.At(i));
                    if(Plan.WaterGate(section.At(i)))
                    {
                        if(t==null || !t.Type.ocean || t.hasUnits())return false;
                        continue;
                    }
                    if(t==null || t.isOnFire() || t.hasUnits() || t.Type.block || !t.Type.ground ||
                       t.building?.asset?.city_building==true)return false;
                }
                return true;
            }
            internal void Gates(bool close)
            {
                for(int s=0;s<4;s++)
                {
                    if(!Plan.Parts[s].Done || Plan.Parts[s].Broken || Plan.Closed[s]==close || close && !ClearSite(s))continue;
                    if(Plan.SetGate(s,close))Sync(s);
                }
            }
            internal readonly int[] Blasts=new int[4];
            int NextJob()
            {
                for(int i=0;i<Plan.Parts.Count;i++)
                {
                    int k=Plan.From(partCursor+i);
                    var p=Plan.Parts[k];
                    if(!p.Staked || p.Done && p.Health==p.Max || Plan.Approach(k,true)<0)continue;
                    return k;
                }
                return -1;
            }
            static bool Available(Actor a,City c)
            {
                return Free(a) && a.city==c && !a.has_attack_target && !a.isHungry() && !a.isWarrior() &&
                    !a.isImportantPerson() && !a.isUnderDamageCooldown();
            }
            bool Hire(WorldTile goal,double now)
            {
                if(worker.Unit!=null && (!worker.Valid || !Available(worker.Unit,City) || now>worker.Until))
                {worker.Clear();return false;}
                if(worker.Unit==null)
                {
                    var people=City.units;
                    Actor best=null;float min=float.MaxValue;
                    int n=Math.Min(24,people.Count);
                    for(int j=0;j<n;j++)
                    {
                        if(hire>=people.Count)hire=0;
                        var a=people[hire++];
                        if(workers.ContainsKey(a) || !Free(a) || a.city!=City || a.isWarrior() || a.isImportantPerson() || a.has_attack_target ||
                            a.isHungry() || a.isUnderDamageCooldown() || a.is_moving)continue;
                        if(a.citizen_job!=null && a.citizen_job.id!="builder")continue;
                        string task=a.ai?.task?.id;
                        if(task!=null && task!="city_idle_walking" && task!="idle" && task!="nothing" &&
                           task!="wait" && task!="wait5" && task!="wait10" && task!="random_move")continue;
                        float dist=(a.current_position-(Vector2)goal.posV3).sqrMagnitude;
                        if(dist<min){best=a;min=dist;}
                    }
                    if(best==null && now>=nextHire)
                    {
                        nextHire=now+8;
                        best=ResidentWorld.CallFortBuilder(City,ref rosterOffset);
                        if(best!=null && (!Free(best) || best.city!=City || best.isHungry() || best.isWarrior()))return false;
                    }
                    if(best==null)return false;
                    worker.Bind(best,now+36);workers[best]=worker;
                }
                return worker.Valid;
            }
            int siteId=-1,workingAt=-1,retries;
            double changeAt;
            WorldTile WorkSite(int id,Actor mason,double now)
            {
                var p=Plan;var part=p.Parts[id];
                if(siteId!=id)
                {
                    siteId=id;workingAt=p.Approach(id,true);changeAt=now+9;retries=0;
                }
                var t=Tile(p,workingAt);
                if(t!=null && !t.isOnFire() && !Blocked(t) && t.Type.ground && !t.Type.block &&
                   (Reached(mason,t) || now<changeAt) && t.building?.asset?.city_building!=true)return t;
                // A building can grow or a path can close between survey and
                // construction. Re-evaluate a local work face instead of
                // ordering the same unreachable tile forever.
                int best=int.MaxValue,pick=-1,center=part.Mid,r=p.WaterGate(center)?3:2;
                for(int dx=-r;dx<=r;dx++)for(int dy=-r;dy<=r;dy++)
                {
                    int v=center+dx+dy*P.W,dist=dx*dx+dy*dy;
                    if(v==workingAt || !p.OnMap(v) || p.Edge(v) || dist>(r==3?10:5))continue;
                    var candidate=Tile(p,v);
                    if(candidate==null || candidate.isOnFire() || !candidate.Type.ground || candidate.Type.block ||
                       candidate.Type.liquid || Blocked(candidate) || candidate.building?.asset?.city_building==true)continue;
                    int score=10*dist+Math.Abs(candidate.x-mason.current_tile.x)+Math.Abs(candidate.y-mason.current_tile.y);
                    if(p.Inside(v)!=p.Inside(Local(p,mason.current_tile)))score+=25;
                    if(Reached(mason,candidate))score-=80;
                    if(score<best){best=score;pick=v;}
                }
                workingAt=pick;changeAt=now+6;worker.NextOrder=0;
                if(++retries>4){worker.Clear();siteId=-1;return null;}
                return Tile(p,pick);
            }
            bool Planning(double now)
            {
                var p=Plan;
                if(p.SurveyDone && p.SpansReady)return false;
                if(!Hire(City.getTile(),now))return true;
                var actor=worker.Unit;
                int origin=Local(p,actor.current_tile);
                p.StartNear(origin<0?P.Centre:origin);
                if(!p.SpansReady)
                {
                    int shore=-1,distance=int.MaxValue;
                    foreach(int k in p.Streets)
                    {
                        if((p.Land[k]&P.Bridge)==0)continue;
                        foreach(int step in P.Steps)
                        {
                            int i=k+step;
                            if(!p.Inside(i) || !CitadelStreets.Dry(p.Land[i]))continue;
                            var bank=Tile(p,i);if(bank==null || !bank.isSameIsland(actor.current_tile))continue;
                            int d=Math.Abs(bank.x-actor.current_tile.x)+Math.Abs(bank.y-actor.current_tile.y);
                            if(d<distance){distance=d;shore=i;}
                        }
                    }
                    if(shore<0){worker.Clear();Next=now+2;return true;}
                    var site=Tile(p,shore);
                    if(!Reached(actor,site)){Order(worker,site,now);return true;}
                    if(p.BridgeWork==0)
                    {
                        if(City.amount_wood<p.Bridges){worker.Clear();Next=now+3;return true;}
                        City.takeResource("wood",p.Bridges);
                    }
                    actor.makeWait(.40f);actor.punchTargetAnimation(site.posV3,true,false,19f);
                    p.BridgeWork+=Math.Max(1,Math.Min(3,actor.getConstructionSpeed()));Dirty=true;
                    if(p.BridgeWork>=6*p.Bridges)
                    {
                        foreach(int k in p.Streets)if((p.Land[k]&P.Bridge)!=0)
                        {
                            var t=Tile(p,k);
                            if(t==null || !t.Type.ocean || t.isOnFire())return true;
                        }
                        foreach(int k in p.Streets)if((p.Land[k]&P.Bridge)!=0)
                        {
                            walls[Tile(p,k).tile_id]=3;p.Land[k]|=P.Road|P.Walk;
                        }
                        p.SpansReady=true;Rebuild=15;p.Dirty();Stale();
                    }
                    return true;
                }
                int at=p.Plot();if(at<0)return false;
                var dest=WorkSite(at,actor,now);
                if(dest==null || dest.isOnFire()){worker.Clear();return true;}
                if(!Reached(actor,dest)){Order(worker,dest,now);return true;}
                var stake=Tile(p,p.Parts[at].Mid);
                if(stake==null || stake.isOnFire()){worker.Clear();return true;}
                actor.makeWait(.55f);actor.punchTargetAnimation(stake.posV3,true,false,15f);
                Rebuild|=p.Measure(at);Dirty=true;worker.Until=now+36;
                if(p.SurveyDone)
                {
                    siteId=-1;
                    partCursor=0;
                    if(Inner==null)TownPlan(this,false);
                    Rebuild=15;
                }
                return true;
            }
            void Construct(double now)
            {
                if(Owner!=City.kingdom || City.isInDanger() || City.isGettingCaptured() || City.isCityUnderDangerFire())
                {worker.Clear();return;}
                if(Planning(now))return;
                if(active<0)active=NextJob();
                if(active<0){repairs=false;worker.Clear();return;}
                var p=Plan.Parts[active];
                bool repair=p.Done;
                int stone=repair?1:p.Stone,wood=repair?1:p.Wood;
                bool pay=repair?p.Patch==0:p.Work==0;
                if(pay && (City.amount_stone<stone || City.amount_wood<wood)){worker.Clear();Next=now+3;return;}
                var goal=Tile(Plan,Plan.Approach(active,true));
                if(goal==null || goal.isOnFire()){Skip();return;}
                if(!Hire(goal,now))return;
                Actor builder=worker.Unit;
                goal=WorkSite(active,builder,now);
                if(goal==null){Skip();return;}
                if(!Reached(builder,goal)){Order(worker,goal,now);return;}
                if(!ClearSite(active)){Skip(false);return;}
                if(pay)
                {
                    if(wood>0)City.takeResource("wood",wood);
                    if(stone>0)City.takeResource("stone",stone);
                }
                worker.Until=now+36;builder.makeWait(.40f);
                builder.punchTargetAnimation(Tile(Plan,p.Mid).posV3,true,false,19f);
                int work=Math.Max(1,builder.getConstructionSpeed());
                if(repair)Plan.Repair(active,Math.Min(p.Max,Math.Max(40,work*22)));
                else Plan.Build(active,Math.Min(work,3));
                var next=Plan.Parts[active];
                Dirty=true;
                if(next.Done!=p.Done || p.Broken!=next.Broken)Sync(active);
                else if(!p.Done || repair)Rebuild|=1<<p.Side;
                if(next.Done && next.Health>=next.Max)Skip(false);
            }
            void Skip(bool release=true)
            {
                siteId=-1;if(release)worker.Clear();
                partCursor=(Array.IndexOf(Plan.Trail,active)+1-Math.Max(0,Plan.First)+Plan.Trail.Length)%Plan.Trail.Length;
                active=-1;
                if(Plan.Finalized && !DirtyHealth()){worker.Clear();repairs=false;}
            }

            // Filled by the game's own periodic territory pass. A city
            // does not search the world or its roster for incoming units.
            internal void Notice(Actor a,double now)
            {
                if(Plan.Completed==0 || Owner==null || !Living(a) || a.kingdom==Owner ||
                   !a.kingdom.isEnemy(Owner) || !a.isWarrior() || a.isFlying())return;
                int i=Local(Plan,a.current_tile);
                if(i<0 || Plan.Inside(i))return;
                int x=i%P.W,y=i/P.W;
                int dx=Math.Max(Plan.L-x,x-Plan.R),dy=Math.Max(Plan.B-y,y-Plan.T);
                if(Math.Max(dx,dy)>10)return;
                int side=0,min=int.MaxValue;
                for(int direction=0;direction<4;direction++)
                {
                    int g=Plan.Gates[direction],v=Math.Abs(x-g%P.W)+Math.Abs(y-g/P.W);
                    if(v<min){side=direction;min=v;}
                }
                for(int direction=0;direction<4;direction++)
                {
                    int near=i+P.Steps[direction];
                    if(!Plan.Edge(near))continue;
                    side=Plan.Parts[Plan.PartOf[near]-1].Side;break;
                }
                alertUntil=now+2.4;if(!Alert)Next=Math.Min(Next,now);
                Duty found=null;
                for(int k=0;k<contacts.Length;k++)
                {
                    var slot=contacts[k];
                    if(slot.Unit==a && slot.Id==a.id){found=slot;break;}
                    if(found==null && (slot.Unit==null || slot.Until<now))found=slot;
                }
                if(found==null){found=contacts[head];head=(head+1)%contacts.Length;}
                if(found.Unit!=a || found.Id!=a.id)found.Bind(a,now+2.4);
                found.Side=side;found.Until=now+2.4;
            }
            bool Enemy(Duty e,double now)
            {
                return e.Until>now && e.Valid && e.Unit.kingdom!=Owner && e.Unit.kingdom.isEnemy(Owner) &&
                    !e.Unit.isInsideSomething() && !e.Unit.isFlying() && e.Unit.isWarrior();
            }
            int WeakPoint(int i,int side)
            {
                int x=i%P.W,y=i/P.W;
                int nearest=-1;int best=int.MaxValue;
                for(int k=0;k<Plan.Parts.Count;k++)
                {
                    var p=Plan.Parts[k];
                    if(p.Side!=side || !p.Done)continue;
                    if(Plan.Retained(p.Mid))continue;
                    int offset=Math.Abs(x-p.Mid%P.W)+Math.Abs(y-p.Mid/P.W);
                    if(!p.Broken && Plan.Approach(k,false)<0)continue;
                    int value=offset*7+p.Health/9+(p.Gate?-28:0)-(p.Broken?60:0);
                    if(offset==1 && Plan.Blocks(p.Mid))value-=55;
                    if(value<best){best=value;nearest=k;}
                }
                return nearest;
            }
            void Assault(Duty e,double now)
            {
                if(!Enemy(e,now)){e.Clear();return;}
                Actor a=e.Unit;int pos=Local(Plan,a.current_tile);
                if(pos<0 || Plan.Inside(pos) || !Free(a) || a.hasRangeAttack())return;
                int k=WeakPoint(pos,e.Side);if(k<0)return;
                var p=Plan.Parts[k];
                var goal=Tile(Plan,Plan.Approach(k,p.Broken));
                if(p.Broken || !Plan.Blocks(p.Mid))
                {
                    if(!a.has_attack_target || a.attack_target==null || !a.isInAttackRange(a.attack_target))
                    {
                        if(a.has_attack_target)a.clearAttackTarget();
                        Order(e,Tile(Plan,Plan.Approach(k,true)),now);
                    }
                    return;
                }
                if(goal==null)return;
                if(a.has_attack_target && a.attack_target!=null)
                {
                    if(!Crosses(a.current_tile,a.attack_target.current_tile))return;
                    a.clearAttackTarget();
                }
                if(!Reached(a,goal)){Order(e,goal,now);return;}
                if(!a.isAttackPossible())return;
                if(p.Gate)
                {
                    int lane=p.Side*3;
                    while(lane<p.Side*3+3 && gateBlows[lane]>now)lane++;
                    if(lane==p.Side*3+3)return;
                    gateBlows[lane]=now+1.25;
                }
                a.startAttackCooldown();
                a.punchTargetAnimation(Tile(Plan,p.Mid).posV3);
                int hit=Math.Max(2,Math.Min(12,(int)(a.stats["damage"]*(p.Gate?.20f:.35f))));
                Hit(k,hit,a);
            }
            internal void Hit(int k,int hit,Actor a)
            {
                var before=Plan.Parts[k];
                if(hit<=0 || before.Broken || before.Work==0)return;
                bool breach=Plan.Damage(k,hit);Dirty=true;repairs=true;
                Rebuild|=1<<before.Side;
                if(!breach)return;
                Sync(k);
                foreach(var arch in archers)if(arch.Section==k && arch.Valid)
                {
                    var guard=arch.Unit;bool fall=arch.Height>1;
                    arch.Clear();
                    if(fall)guard.getHit(5f,true,AttackType.Gravity,a,false);
                }
            }

            // Four doorstep chunks supplement the territory pass when a
            // gate borders another city. Skip empty and friendly chunks.
            void Sentinels(double now)
            {
                for(int s=0;s<4;s++)
                {
                    var ch=watch[s];if(ch==null)continue;
                    var list=ch.objects.kingdoms;bool threat=false;
                    for(int j=0;j<list.Count;j++)
                    {
                        if(list[j]<=0 || list[j]==Owner.id)continue;
                        var realm=World.world.kingdoms.get(list[j]);
                        if(realm!=null && realm.isAlive() && realm.isEnemy(Owner)){threat=true;break;}
                    }
                    if(!threat)continue;
                    var units=ch.objects.units_all;
                    for(int j=0;j<units.Count;j++)
                    {
                        var a=units[j];
                        if(!Living(a) || a.kingdom==Owner)continue;
                        int i=Local(Plan,a.current_tile);
                        if(i>=0 && Math.Abs(i%P.W-Plan.Gates[s]%P.W)+Math.Abs(i/P.W-Plan.Gates[s]/P.W)<=7)Notice(a,now);
                    }
                }
            }
            // Only a squad actually adjacent to a sealed gate can crew a
            // ram. Contact records alone never deal damage.
            void BatteringRam(double now)
            {
                Ram=-1;
                for(int side=0;side<4;side++)
                {
                    int k=Plan.Gates[side];
                    if(!Plan.Blocks(k))continue;
                    int crew=0;Kingdom leader=null;
                    foreach(var e in contacts)
                    {
                        if(e.Side!=side || !Enemy(e,now) || !Free(e.Unit) || e.Unit.hasRangeAttack())continue;
                        int i=Local(Plan,e.Unit.current_tile);
                        if(i<0 || Plan.Inside(i) || Math.Abs(k%P.W-i%P.W)+Math.Abs(k/P.W-i/P.W)>3)continue;
                        if(leader==null)leader=e.Unit.kingdom;
                        if(leader==e.Unit.kingdom)crew++;
                    }
                    if(crew<3)continue;
                    Ram=side;
                    if(now>=nextImpact)
                    {
                        nextImpact=now+2.35;repairs=Dirty=true;
                        Hit(side,18,null);if(Plan.Parts[side].Broken)Ram=-1;
                    }
                    break;
                }
            }
            void Recruit(int slot,Duty d,double now,int side,int rank)
            {
                int dir=(slot&1)==0?-1:1;
                int at=Plan.Gates[side],step=(side&1)==0?1:P.W;
                int entrance=at+Plan.StairOffset(side,dir)*dir*step;
                if(!Plan.StairClear(entrance,side))return;
                int k=entrance+rank*2*dir*step;
                if((uint)k>=P.Count || (side%2==0?k%P.W<=Plan.L || k%P.W>=Plan.R:k/P.W<=Plan.B || k/P.W>=Plan.T))return;
                int section=Plan.PartOf[k]-1;
                if(section<0 || Plan.Parts[section].Side!=side || !Plan.Blocks(k))return;
                int stair=entrance-P.Steps[side]*3,landing=entrance-P.Steps[side];
                int station=k-P.Steps[side];
                if(!Plan.Pass(stair) || !Plan.Pass(entrance-2*P.Steps[side]))return;
                for(int stepNo=0;stepNo<=rank*2;stepNo++)
                {
                    int top=entrance+stepNo*dir*step;
                    if(!Plan.Blocks(top) || !Plan.Pass(top-P.Steps[side]))return;
                }
                var army=City.army;
                if(army?.units==null || army.getKingdom()!=Owner)return;
                var soldiers=army.units;
                for(int j=0;j<Math.Min(14,soldiers.Count);j++)
                {
                    if(armyCursor>=soldiers.Count)armyCursor=0;
                    Actor a=soldiers[armyCursor++];
                    if(!Free(a) || a.kingdom!=Owner || a.is_army_captain || !a.isWarrior() || a.isHungry() ||
                       !a.hasRangeAttack() || a._attack_asset==null || a.isUnderDamageCooldown() ||
                       !Plan.Inside(Local(Plan,a.current_tile)))continue;
                    bool busy=false;
                    foreach(var v in archers)if(v.Unit==a){busy=true;break;}
                    if(busy)continue;
                    if(a.has_attack_target)
                    {
                        if(a.attack_target==null || !Crosses(a.current_tile,a.attack_target.current_tile))continue;
                        a.clearAttackTarget();
                    }
                    d.Bind(a,now+20);posted[a]=d;d.Landing=landing;d.Station=station;d.Stair=stair;d.Side=side;d.Section=section;
                    return;
                }
            }
            void Guard(int slot,double now,int pressure)
            {
                var d=archers[slot];
                if(pressure==0){d.Clear();return;}
                int count=0;
                for(int i=0;i<4;i++)if((pressure&(1<<i))!=0)count++;
                int choose=(slot/2)%count,side=0;
                while(side<4 && ((pressure&(1<<side))==0 || choose-->0))side++;
                if(d.Unit!=null && d.Side!=side)d.Clear();
                if(d.Unit==null){Recruit(slot,d,now,side,slot/2/count);if(d.Unit==null)return;}
                Actor a=d.Unit;
                if(!d.Valid || !Free(a) || !a.isWarrior() || a.kingdom!=Owner || !a.hasRangeAttack() ||
                    a.isHungry() || Plan.Parts[d.Section].Broken || d.Climb==0 && now>d.Until)
                {d.Clear();return;}
                if(a.has_attack_target && a.attack_target!=null)
                {
                    if(!Crosses(a.current_tile,a.attack_target.current_tile)){d.Clear();return;}
                    a.clearAttackTarget();
                }
                var stair=Tile(Plan,d.Stair);var seat=Tile(Plan,d.Station);
                if(d.Climb==0)
                {
                    if(!Reached(a,stair)){Order(d,stair,now);return;}
                    d.Climb=now;d.NextOrder=0;deck[a]=d;
                }
                var landing=Tile(Plan,d.Landing);
                if(d.Height<1.79f && !Reached(a,landing))
                {
                    if(now-d.Climb>5 || a.has_attack_target || a.isUnderDamageCooldown()){d.Clear();return;}
                    Order(d,landing,now);
                    float distance=(a.current_position-(Vector2)stair.posV3).magnitude;
                    d.Height=Mathf.Clamp01(distance*.5f)*1.78f;
                    return;
                }
                if(d.Height<1.79f)d.NextOrder=0;
                d.Height=1.79f;d.Offset=new Vector2(P.DX[d.Side]*.69f,P.DY[d.Side]*.69f);
                if(!Reached(a,seat))
                {
                    if(now-d.Climb>10 || a.has_attack_target || a.isUnderDamageCooldown()){d.Clear();return;}
                    int here=Local(Plan,a.current_tile);
                    int delta=(side&1)==0?1:P.W;
                    int next=here+Math.Sign(d.Station-here)*delta;
                    if(here<0 || !Plan.Pass(next) || !Plan.Blocks(next+P.Steps[side])){d.Clear();return;}
                    Order(d,seat,now);
                    return;
                }
                a.makeWait(.34f);
                if(!a.isAttackPossible())return;
                Actor target=null;
                float best=float.MaxValue;
                foreach(var e in contacts)
                {
                    if(e.Side!=d.Side || !Enemy(e,now))continue;
                    var enemy=e.Unit;
                    if(!a.isInAttackRange(enemy) || !a.canAttackTarget(enemy,true))continue;
                    float dist=(a.current_position-enemy.current_position).sqrMagnitude;
                    if(dist<best){target=enemy;best=dist;}
                }
                if(target!=null)a.tryToAttack(target);
            }
            internal void Step(double now)
            {
                if(now>=ordinaryReview)
                {
                    ordinaryReview=now+2.5;
                    Kingdom owner=CK3WarSystem.GetOccupier(City)??City.kingdom;
                    if(Owner!=owner)
                    {
                        Owner=owner;Manual=false;alertUntil=0;
                        foreach(var c in contacts)c.Clear();
                        foreach(var d in archers)d.Clear();
                        Gates(false);Style();
                    }
                }
                if(Inner!=null && (Inner.Alert || Inner.Manual)){worker.Clear();Next=now+1;return;}
                if(Plan.Completed>0 && (!Alert || alertUntil-now<.6))Sentinels(now);
                bool fight=now<alertUntil;
                if(Alert!=fight)
                {
                    Alert=fight;worker.Clear();
                    if(!Alert)foreach(var d in archers)d.Clear();
                }
                Next=now+(fight ? .25 : Plan.Finalized && !repairs ? .85 : .38);
                Ram=-1;
                if(Plan.Completed>0)Gates(Manual || fight);
                if(fight)
                {
                    int pressure=0;
                    foreach(var enemy in contacts)if(enemy.Unit!=null)
                    {
                        Assault(enemy,now);
                        if(enemy.Unit!=null)pressure|=1<<enemy.Side;
                    }
                    BatteringRam(now);
                    for(int j=0;j<archers.Length;j++)Guard(j,now,pressure);
                }
                else if(!Plan.Finalized || repairs || active>=0)Construct(now);
            }
            bool DirtyHealth()
            {
                for(int j=0;j<Plan.Parts.Count;j++)if(Plan.Parts[j].Health<Plan.Parts[j].Max)return true;
                return false;
            }
        }
    }
}
