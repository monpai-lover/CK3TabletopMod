using System;
using System.Collections.Generic;
using P=CK3TabletopMod.Fortifications.CitadelPlan;
namespace CK3TabletopMod.Fortifications
{
    internal static partial class Citadels
    {
        // AStarParam has a boat flag but no kingdom. Carry the submitting
        // actor only for the synchronous native search (including nested calls).
        [ThreadStatic] static Actor sailor;
        static readonly Dictionary<int,Sluice> bars=new Dictionary<int,Sluice>();
        static readonly List<Sluice> movingBars=new List<Sluice>();
        static readonly Dictionary<int,Fort> structures=new Dictionary<int,Fort>();
        sealed class Sluice
        {
            internal Fort Fort;
            internal int Start,Last,Step;
            internal byte Lift;
            internal bool Active;
            internal double Change,Hold;
            internal bool Near(int k)
            {
                if(k<0)return false;
                int x=k%P.W,y=k/P.W;
                for(int i=Start;i<=Last;i+=Step)
                    if(Math.Abs(x-i%P.W)+Math.Abs(y-i/P.W)<=3 && Fort.Plan.Blocks(i))return true;
                return false;
            }
            internal void Set(byte amount)
            {
                if(Lift==amount)return;
                Lift=amount;
                var p=Fort.Plan;
                for(int i=Start;i<=Last;i+=Step)
                {
                    p.Raise(i,amount);
                    Fort.Rebuild|=1<<p.Parts[p.PartOf[i]-1].Side;
                }
            }
            internal void Signal(double now,bool entering)
            {
                if(!Active){movingBars.Add(this);Active=true;Change=now+.14;}
                Hold=now+1.10;
                if(entering)Set(3);
                else if(Lift==0)Set(1);
            }
        }
        static void Register(Fort f)
        {
            var p=f.Plan;
            foreach(int k in p.Ring)
            {
                if(p.Retained(k))continue;
                var t=Tile(p,k);if(t==null)continue;
                structures[t.tile_id]=f;
                if(!p.WaterGate(k))continue;
                int stride=p.Parts[p.PartOf[k]-1].Delta;
                int start=k,last=k;
                while(p.WaterGate(start-stride))start-=stride;
                while(p.WaterGate(last+stride))last+=stride;
                if(k!=start)continue;
                var port=new Sluice{Fort=f,Start=start,Last=last,Step=stride};
                for(int j=start;j<=last;j+=stride)
                {
                    var tile=Tile(p,j);if(tile!=null)bars[tile.tile_id]=port;
                }
            }
        }
        static void Unregister(Fort f)
        {
            foreach(int i in f.Plan.Ring)
            {
                var t=Tile(f.Plan,i);if(t==null)continue;
                int k=t.tile_id;
                if(structures.TryGetValue(k,out var owner) && owner==f)structures.Remove(k);
                if(bars.TryGetValue(k,out var port) && port.Fort==f)bars.Remove(k);
            }
            for(int i=movingBars.Count-1;i>=0;i--)if(movingBars[i].Fort==f)movingBars.RemoveAt(i);
        }
        static bool Friendly(Actor a,Fort f)
        {
            if(!Living(a) || !a.asset.is_boat || !f.Alive)return false;
            var boat=a.kingdom;
            var owner=CK3WarSystem.GetOccupier(f.City)??f.City.kingdom;
            if(owner==null || !owner.isAlive() || !boat.isAlive())return false;
            if(owner==boat)return true;
            if(!owner.isCiv() || !boat.isCiv() || owner.isEnemy(boat) || boat.isEnemy(owner))return false;
            if(owner.hasAlliance() && owner.getAlliance()==boat.getAlliance())return true;
            if(CK3InstitutionSystem.Ready)
            {
                if(!CK3TributarySystem.IsRebellingAgainstLiege(boat) && !CK3TributarySystem.IsRebellingAgainstLiege(owner) &&
                    CK3TributarySystem.GetTopSovereign(boat)==CK3TributarySystem.GetTopSovereign(owner))return true;
                if(CK3PersonalDiplomacySystem.ArePersonallyAllied(owner,boat))return true;
            }
            // A score of zero is neutral. War overrides every permission.
            return World.world.diplomacy?.getOpinion(owner,boat)?.total>0;
        }
        static bool Denied(Actor a,int id)
        {
            return walls!=null && (uint)id<walls.Length && walls[id]==2 && bars.TryGetValue(id,out var port) &&
                !Friendly(a,port.Fort);
        }
        // No diplomatic lookup for open sea. The actual decision is per
        // vessel even if another ship has just lifted the bars.
        static bool NavalRay(Actor a,WorldTile from,WorldTile to)
        {
            if(from==null || to==null || from==to || bars.Count==0 || walls==null)return false;
            int x=from.x,y=from.y,dx=Math.Abs(to.x-x),dy=Math.Abs(to.y-y);
            int sx=x<to.x?1:-1,sy=y<to.y?width:-width;
            int id=from.tile_id,error=dy-dx;
            for(int i=0,j=0;i<dx || j<dy;)
            {
                if(error<0){id+=sx;i++;error+=dy*2;}
                else if(error>0){id+=sy;j++;error-=dx*2;}
                else
                {
                    if(Denied(a,id+sx) || Denied(a,id+sy))return true;
                    id+=sx+sy;i++;j++;error+=dy*2-dx*2;
                }
                if(Denied(a,id))return true;
            }
            return false;
        }
        static void ApproachLock(Actor a,WorldTile tile,double now)
        {
            if(bars.Count==0 || tile==null || !Living(a))return;
            for(int dx=-3;dx<=3;dx++)for(int dy=-3+Math.Abs(dx);dy<=3-Math.Abs(dx);dy++)
            {
                int x=tile.x+dx,y=tile.y+dy;
                if((uint)x>=MapBox.width || (uint)y>=MapBox.height)continue;
                int id=x+y*width;
                if(walls[id]!=2 || !bars.TryGetValue(id,out var port) || !Friendly(a,port.Fort))continue;
                port.Signal(now,Math.Abs(dx)+Math.Abs(dy)<=1);
            }
        }
        static void UpdateLocks(double now)
        {
            for(int i=movingBars.Count-1;i>=0;i--)
            {
                var port=movingBars[i];
                if(now<port.Change)continue;
                port.Change=now+.14;
                if(now<port.Hold)
                {
                    if(port.Lift<3)port.Set((byte)(port.Lift+1));
                    continue;
                }
                // Never lower the grille on a stationary or newly hostile
                // ship. No entry permission derives from this safety hold.
                bool occupied=false;
                for(int k=port.Start;k<=port.Last;k+=port.Step)
                    if(Tile(port.Fort.Plan,k)?.hasUnits()==true){occupied=true;break;}
                if(occupied){port.Hold=now+.55;continue;}
                if(port.Lift>0)port.Set((byte)(port.Lift-1));
                if(port.Lift==0){port.Active=false;movingBars.RemoveAt(i);}
            }
        }
    }
}
