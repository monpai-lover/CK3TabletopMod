using System;
using System.Collections.Generic;
using System.Threading;
using HarmonyLib;
using UnityEngine;
using P=CK3TabletopMod.Fortifications.CitadelPlan;

namespace CK3TabletopMod.Fortifications
{
    internal static partial class Citadels
    {
        const string SaveKey="ck3_four_gates_v1",OutKey="ck3_four_gates_outer_v1";
        static readonly Dictionary<long,Fort> byCity=new Dictionary<long,Fort>();
        static readonly List<Fort> forts=new List<Fort>();
        static readonly List<int> path=new List<int>(160);
        static byte[] walls;
        static int width,townCursor;
        static MapStats world;
        static bool auto=true;
        static double nextPlan;
        static bool Present {get{return walls!=null && forts.Count!=0 && !Config.worldLoading && !CK3NativeEngine.IsActive;}}
        static int Index(WorldTile t){return t.tile_id;}
        static bool Live(City c){return c?.data!=null && c.isAlive() && !c.isRekt() && c.kingdom?.data!=null && !c.isNeutral();}
        static bool Living(Actor a){return a?.data!=null && a.isAlive() && !a.isRekt() && a.current_tile!=null && a.kingdom?.data!=null;}
        static string L(string zh,string en){return CK3InstitutionSystem.L(zh,en);}
        static void Tell(string s){WorldTip.showNow(s,false,"top",3.6f);}
        static int Local(P p,WorldTile t){return t==null?-1:p.Local(t.x,t.y);}
        static WorldTile Tile(P p,int i){return i<0?null:World.world.GetTile(p.MapX(i),p.MapY(i));}
        static bool Deck(WorldTile t)
        {
            return walls!=null && t!=null && (uint)t.tile_id<walls.Length && walls[t.tile_id]==3 &&
                t.Type.ocean && t.Type.liquid && !t.Type.block && !t.Type.lava;
        }
        static bool Blocked(WorldTile t)
        {
            int id=t==null?-1:t.tile_id;
            return walls!=null && (uint)id<(uint)walls.Length && walls[id]==2;
        }
        static byte Sample(WorldTile tile,City c)
        {
            var type=tile?.Type;
            if(type!=null && (tile.main_type?.ocean==true || type.ocean) && !type.lava)return WaterSample(tile,c);
            if(type==null || type.block || !type.ground || type.liquid || type.lava ||
               type.damage_units || type.damaged_when_walked || tile.isOnFire())return 0;
            var b=tile.building;
            if(b?.asset?.type=="type_bonfire" && b.city==c)return P.Walk|P.Hearth;
            if(b?.asset!=null && (b.asset.city_building || b.asset.type=="type_house"))
                return b.current_tile==tile && b.asset.type=="type_house" && b.city==c?P.Home:(byte)0;
            byte flags=P.Walk;
            if(b!=null || tile.zone?.city!=c)flags|=P.Hearth;
            if(b==null && !type.road && tile.zone?.city!=null && tile.zone.city!=c &&
               tile.zone.city.kingdom==c.kingdom && (walls==null || walls[tile.tile_id]==0))
                return P.Frontier;
            if(type.road)flags|=P.Road;
            bool clear=b==null || b.asset!=null && b.asset.flora && (b.asset.id=="flower" ||
                b.asset.id=="green_herb" || b.asset.id.StartsWith("mushroom_",StringComparison.Ordinal));
            if(tile.zone?.city==c && clear && (walls==null || walls[tile.tile_id]==0))flags|=P.Site;
            return flags;
        }
        static byte[] Snapshot(City c,int x,int y)
        {
            var w=World.world;
            if((uint)x>=MapBox.width || (uint)y>=MapBox.height || !Live(c))return null;
            var map=new byte[P.Count];
            for(int i=0;i<map.Length;i++)
            {
                var t=w.GetTile(x+i%P.W-P.Radius,y+i/P.W-P.Radius);
                map[i]=Sample(t,c);
                if(map[i]!=P.Frontier)continue;
                bool near=false;
                for(int d=0;d<4 && !near;d++)for(int n=1;n<=2;n++)
                    if(w.GetTile(t.x+n*P.DX[d],t.y+n*P.DY[d])?.zone?.city==c){near=true;break;}
                if(!near)map[i]=P.Walk|P.Hearth;
            }
            return map;
        }
        sealed class Survey
        {
            internal int X,Y;
            internal bool Manual;
            internal City City;
            internal long Id;
            internal byte[] Map;
            internal int[] Shell;
            internal Fort Inner;
            internal volatile bool Ready;
            internal P Plan;
            internal void Run(object ignored)
            {
                try{Plan=P.Design(X,Y,Map,Shell);}
                catch(Exception){Plan=null;}
                finally{Ready=true;}
            }
        }
        static Survey job;
        static bool Request(City c,bool manual,Fort inner=null)
        {
            if(!Live(c) || c.isInDanger() || c.isGettingCaptured() || c.isCityUnderDangerFire() || inner==null && byCity.ContainsKey(c.id) || job!=null || c.getTile()==null || c.buildings.Count<3)return false;
            // Focus the densest cluster of actual homes. A large agricultural
            // district can have a centre far from every residential block.
            int best=0,x=0,y=0;
            int tried=0;
            for(int i=0;i<c.buildings.Count && tried<64;i++)
            {
                var seed=c.buildings[i];
                if(seed?.asset?.type!="type_house" || seed.current_tile==null || !seed.isUsable())continue;
                tried++;
                int sx=0,sy=0,n=0;
                for(int m=0;m<c.buildings.Count;m++)
                {
                    var b=c.buildings[m];
                    if(b?.asset?.type!="type_house" || b.current_tile==null || !b.isUsable())continue;
                    if(Math.Abs(seed.current_tile.x-b.current_tile.x)>14 || Math.Abs(seed.current_tile.y-b.current_tile.y)>14)continue;
                    sx+=b.current_tile.x;sy+=b.current_tile.y;n++;
                }
                if(n<=best)continue;
                best=n;x=sx/n;y=sy/n;
            }
            if(best<2)return false;
            int[] shell=null;
            if(inner!=null)
            {
                if(!CanGrow(inner))return false;
                var prior=inner.Plan;
                int left=prior.MapX(prior.L),right=prior.MapX(prior.R);
                int bottom=prior.Y+prior.B-P.Radius,top=prior.Y+prior.T-P.Radius;
                x=(left+right)/2;y=(bottom+top)/2;
                shell=new[]{left-x+P.Radius,right-x+P.Radius,bottom-y+P.Radius,top-y+P.Radius,
                    prior.MapX(prior.Gates[0])-x+P.Radius,prior.MapY(prior.Gates[1])-y+P.Radius,
                    prior.MapX(prior.Gates[2])-x+P.Radius,prior.MapY(prior.Gates[3])-y+P.Radius};
            }
            var j=new Survey{X=x,Y=y,City=c,Id=c.id,Map=Snapshot(c,x,y),Manual=manual,Inner=inner,Shell=shell};
            if(j.Map==null || Array.IndexOf(j.Map,P.Home)<0)return false;
            if(inner!=null)
            {
                var prior=inner.Plan;
                foreach(var seg in prior.Parts)for(int n=0;n<seg.Length;n++)
                {
                    int k=seg.At(n);
                    int v=prior.MapX(k)-x+P.Radius+(prior.MapY(k)-y+P.Radius)*P.W;
                    if((uint)v>=P.Count)return false;
                    j.Map[v]=prior.WaterGate(k)?(byte)(P.Water|P.Site):(byte)(P.Walk|P.Site|(seg.Gate?P.Road:0));
                }
            }
            // No Unity access from the worker. Only this immutable grid and
            // integers are consumed by Design, one outstanding plan globally.
            job=j;
            if(!ThreadPool.QueueUserWorkItem(j.Run)){job=null;return false;}
            return true;
        }
        static void CollectSurvey()
        {
            var pending=job;
            if(pending==null || !pending.Ready)return;
            job=null;
            bool applied=Live(pending.City) && pending.City.id==pending.Id && Install(pending.City,pending.Plan,false,pending.Inner);
            if(pending.Manual)
                Tell(applied?L("已提出城防方案，等待居民到场勘测放线。","A route is proposed. Waiting for a resident to stake the line."):
                    L("没有连通的四门方案，请预留道路和城郊空地。","No connected perimeter. Leave more space around the town."));
        }
        static bool Install(City c,P p,bool loading,Fort inner=null)
        {
            if(p==null || !Live(c) || (inner==null && byCity.ContainsKey(c.id)))return false;
            if(!loading && (c.isInDanger() || c.isGettingCaptured() || c.isCityUnderDangerFire()))return false;
            if(inner!=null && (!byCity.TryGetValue(c.id,out var existing) || existing!=inner ||
                inner.Outer!=null || !loading && !CanGrow(inner)))return false;
            if(inner!=null)
            {
                var old=inner.Plan;
                int dl=old.MapX(old.L)-p.MapX(p.L),dr=p.MapX(p.R)-old.MapX(old.R);
                int db=old.Y+old.B-p.Y-p.B,dt=p.Y+p.T-old.Y-old.T;
                if(dl<0 || dr<0 || db<0 || dt<0 || dl+dr+db+dt<3)return false;
                p.Reused=new bool[P.Count];
            }
            for(int k=0;k<P.Count;k++)if(p.PartOf[k]>0)
            {
                var tile=Tile(p,k);
                if(tile==null)return false;
                if(inner!=null)
                {
                    int prior=Local(inner.Plan,tile);
                    if(prior>=0 && inner.Plan.PartOf[prior]>0)
                    {
                        p.Reused[k]=true;
                        if(inner.Plan.WaterGate(prior))p.Land[k]=P.Water|P.Site;
                        continue;
                    }
                }
                if(walls!=null && walls[Index(tile)]!=0)return false;
                if(!loading && (Sample(tile,c)&P.Site)==0)
                {
                    if(Sample(tile,c)!=P.Frontier || p.PartOf[k]<=4 ||
                       (p.Land[k]&(P.Hearth|P.Site))!=(P.Hearth|P.Site))return false;
                    bool near=false;
                    foreach(int delta in P.Steps)for(int v=1;v<=2;v++)
                        if(Tile(p,k+v*delta)?.zone?.city==c)near=true;
                    if(!near)return false;
                }
                if(!loading && ((Sample(tile,c)&P.Water)!=0)!=p.WaterGate(k))return false;
                if(loading && tile.building?.asset?.city_building==true)return false;
            }
            // During a reload the active inner ring already owns these
            // grid entries. Re-evaluate the crossing count after restoring
            // the shared water cells, before rebuilding roads or posting guards.
            if(loading && inner!=null)CitadelStreets.Layout(p);
            if(inner!=null)for(int k=0;k<p.Parts.Count;k++)
            {
                var seg=p.Parts[k];bool all=true;
                for(int j=0;j<seg.Length;j++)if(!p.Retained(seg.At(j))){all=false;break;}
                if(all)p.Build(k,seg.Cost);
            }
            if(!Arm())return false;
            if(walls==null){width=MapBox.width;walls=new byte[checked(width*MapBox.height)];}
            var f=new Fort(c,p){Inner=inner};
            if(p.Square<0 && !loading || (loading || p.SurveyDone) && !TownPlan(f,loading)){if(forts.Count==0)walls=null;return false;}
            BindPixels();
            if(p.Bridges==0 || inner!=null && p.Bridges==inner.Plan.Bridges)p.SpansReady=true;
            if(p.SpansReady)foreach(int k in p.Streets)if((p.Land[k]&P.Bridge)!=0)
            {
                var span=Tile(p,k);
                if(span!=null && span.Type.ocean && walls[span.tile_id]==0)
                {
                    walls[span.tile_id]=3;p.Land[k]|=P.Walk|P.Road;
                }
            }
            if(inner==null)byCity.Add(c.id,f);else inner.Outer=f;
            forts.Add(f);Register(f);
            for(int i=0;i<p.Parts.Count;i++)f.Sync(i);
            f.Dirty=!loading;
            return true;
        }
        static void Drop(int at,bool release)
        {
            var f=forts[at];Unregister(f);f.Release();
            if(release)
            {
                var p=f.Plan;
                for(int k=0;k<P.Count;k++)if(p.PartOf[k]>0)
                {
                    var t=Tile(p,k);if(t!=null && Index(t)<walls.Length)walls[Index(t)]=0;
                }
                foreach(int j in p.Streets)if((p.Land[j]&P.Bridge)!=0 && f.Outer==null)
                {
                    var t=Tile(p,j);if(t!=null && walls[t.tile_id]==3)walls[t.tile_id]=0;
                }
                f.Stale();
            }
            if(f.Inner!=null)f.Inner.Outer=null;
            if(byCity.TryGetValue(f.Id,out var primary) && primary==f)byCity.Remove(f.Id);
            forts.RemoveAt(at);
            if(forts.Count==0)walls=null;
        }
        static void Reset()
        {
            job=null;auto=true;world=null;nextPlan=0;townCursor=0;
            while(forts.Count>0)Drop(forts.Count-1,false);
            deck.Clear();posted.Clear();workers.Clear();walls=null;path.Clear();
            movingBars.Clear();structures.Clear();bars.Clear();sailor=null;
            CleanArt();
        }
        static void Restore()
        {
            Reset();
            if(World.world?.cities?.list==null || CK3NativeEngine.IsActive)return;
            world=World.world.map_stats;
            foreach(var c in World.world.cities.list)
            {
                if(!Live(c))continue;
                c.data.get(SaveKey,out string text,null);
                if(string.IsNullOrEmpty(text))continue;
                P p=P.Decode(text,(x,y)=>Snapshot(c,x,y));
                if(!Install(c,p,true)){Debug.LogWarning("[CK3] Invalid or overlapping citadel in city "+c.id);continue;}
                c.data.get(OutKey,out string more,null);
                if(!string.IsNullOrEmpty(more))
                    Install(c,P.Decode(more,(x,y)=>Snapshot(c,x,y)),true,byCity[c.id]);
            }
        }
        static void Save()
        {
            if(world==null || world!=World.world?.map_stats)return;
            foreach(var f in forts)
            {
                if(!f.Dirty || !f.Alive)continue;
                f.City.data.set(f.Inner==null?SaveKey:OutKey,f.Plan.Encode());
                f.Dirty=false;
            }
        }
        static void Keys()
        {
            if(!(Input.GetKey(KeyCode.LeftControl) && Input.GetKey(KeyCode.LeftAlt)))return;
            if(Input.GetKeyDown(KeyCode.U))
            {
                auto=!auto;
                Tell(auto?L("城防 · 自动选址开启","City walls · automatic surveys on"):
                    L("城防 · 暂停新工程","City walls · new surveys off"));return;
            }
            if(Input.GetKeyDown(KeyCode.E)){Expand(World.world.getMouseTilePos()?.zone?.city);return;}
            bool build=Input.GetKeyDown(KeyCode.W),gate=Input.GetKeyDown(KeyCode.G);
            if(!build && !gate)return;
            Command(World.world.getMouseTilePos()?.zone?.city,build,gate);
        }
        static void Command(City c,bool build,bool gate)
        {
            if(!Live(c)){Tell(L("请指向一座城市","Point at a city"));return;}
            if(byCity.TryGetValue(c.id,out var f))
            {
                if(f.Outer!=null){Tell(L("外城 · ","Outer · ")+f.Outer.Status());return;}
                if(gate)
                {
                    if(!f.Plan.Finalized){Tell(L("请先完成城防工程","Complete the walls first"));return;}
                    if(f.Alert){Tell(L("交战中，城门由守军接管。","Garrison controls the gates during a siege."));return;}
                    f.Manual=!f.Manual;f.Gates(f.Manual);
                }
                Tell(f.Status());return;
            }
            if(job!=null && job.City==c){Tell(L("正在比选沿河、沿街和避障路线。","Comparing paths along roads and banks."));return;}
            if(build && Request(c,true))Tell(L("勘测城界和道路…","Surveying streets and town limits…"));
            else Tell(L("请等候上次勘测结束，城内至少需要三座建筑。","Wait for the survey. At least three buildings are needed."));
        }
        static void Frame()
        {
            if(Config.worldLoading || CK3NativeEngine.IsActive || CK3MapReplaySystem.IsReplaying ||
                World.world?.map_stats==null || World.world.cities?.list==null || MapBox.width<=0 || MapBox.height<=0)return;
            if(world!=World.world.map_stats)Restore();
            Keys();CollectSurvey();
            if(forts.Count!=0)Draw();
        }
        static void Sim()
        {
            var w=World.world;
            if((forts.Count==0 && !auto) || Config.worldLoading || w==null || world!=w.map_stats ||
                CK3NativeEngine.IsActive || w.isPaused())return;
            double now=w.getCurWorldTime();
            if(movingBars.Count>0)UpdateLocks(now);
            if(auto && job==null && now>=nextPlan && w.cities.list.Count>0)
            {
                nextPlan=now+8;
                var c=w.cities.list[townCursor++%w.cities.list.Count];
                if(Live(c) && c.buildings.Count>=9 && c.getPopulationPeople()>=250 && c.amount_stone>=5 && c.amount_wood>=4 && !c.isInDanger() && !c.isGettingCaptured())
                {
                    if(!byCity.TryGetValue(c.id,out var inner))Request(c,false);
                    else if(CanGrow(inner) && Crowded(inner))Request(c,false,inner);
                }
            }
            int paving=3;
            // Work in world time. A cold fort has no unit loop and no field updates.
            for(int i=forts.Count-1;i>=0;i--)
            {
                var f=forts[i];
                if(now<f.Next && !f.HasStreetWork)continue;
                if(!f.Alive){Drop(i,true);continue;}
                if(f.Inner!=null && f.Plan.Finalized && f.Plan.Destroyed==0 && !f.Alert && !f.Inner.Alert){FinishExpansion(f);return;}
                if(paving>0 && f.Plan.SurveyDone && f.HasStreetWork && !f.City.isInDanger())Pave(f,ref paving);
                if(now>=f.Next)f.Step(now);
            }
        }
        [HarmonyPatch(typeof(MapBox),"clearWorld")]
        internal static class ClearPatch{static void Prefix(){Reset();}}
        [HarmonyPatch(typeof(MapBox),"finishingUpLoading")]
        internal static class LoadPatch{static void Postfix(){Restore();}}
        [HarmonyPatch(typeof(SaveManager),nameof(SaveManager.currentWorldToSavedMap))]
        internal static class SavePatch{[HarmonyPriority(Priority.First)]static void Prefix(){Save();}}
        [HarmonyPatch(typeof(MapBox),"updateSimulation")]
        internal static class TickPatch{static void Postfix(){Sim();}}
        [HarmonyPatch(typeof(CK3Warfare3DRenderer),"LateUpdate")]
        internal static class RenderPatch{static void Postfix(){Frame();}}
    }
}
