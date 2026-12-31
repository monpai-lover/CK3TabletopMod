using System;
using System.Collections.Generic;
using System.IO;

namespace CK3TabletopMod.Fortifications
{
    // Pure grid model. The game adapter snapshots a bounded area, never
    // stores Unity objects here and never converts terrain to a wall type.
    internal sealed partial class CitadelPlan
    {
        internal const int Radius=24, W=49, Count=W*W, Centre=Count/2;
        internal const byte Walk=1, Site=2, Road=4, Home=8, Core=16, Water=32, Bridge=64, Hearth=128;
        internal bool WaterGate(int k){return (uint)k<Count && (Land[k]&Water)!=0 && PartOf[k]!=0;}
        internal readonly List<int> Streets=new List<int>(120);
        internal int Square=-1;
        internal bool[] Reused;
        internal bool Retained(int k){return Reused!=null && Reused[k];}
        internal int Channels,Bridges;
        internal int Rehoused {get;set;}
        internal int FireMoved {get;set;}
        internal bool OnStreet(int k){return (uint)k<Count && (Land[k]&Core)!=0;}
        internal const int North=0, East=1, South=2, West=3;
        internal static readonly int[] DX={0,1,0,-1}, DY={1,0,-1,0}, Steps={W,1,-W,-1};
        internal int X {get;private set;}
        internal int Y {get;private set;}
        internal int L {get;private set;}
        internal int R {get;private set;}
        internal int B {get;private set;}
        internal int T {get;private set;}
        internal int[] Gates {get;private set;}
        internal readonly int[] PartOf=new int[Count]; // one-based
        internal readonly List<Part> Parts=new List<Part>(32);
        internal byte[] Land {get;private set;}
        internal readonly bool[] Closed=new bool[4];
        internal int Version, Completed,Destroyed;
        internal bool ManualSeal;
        internal bool Finalized {get{return Completed==Parts.Count;}}
        internal int Local(int x,int y)
        {
            int i=x-X+Radius,j=y-Y+Radius;
            return (uint)i<W && (uint)j<W?j*W+i:-1;
        }
        internal int MapX(int i){return X+i%W-Radius;}
        internal int MapY(int i){return Y+i/W-Radius;}
        internal bool OnMap(int i){return (uint)i<Count && i%W!=0 && i%W<W-1 && i/W!=0 && i/W<W-1;}
        internal struct Part
        {
            internal int Side,Start,Length;
            internal bool Gate,Done,Staked;
            internal int Patch;
            internal int Work,Health;
            internal int Delta { get { return (Side&1)==0?1:W; } }
            internal int At(int at){return Start+Delta*at;}
            internal int Mid { get{return At(Length/2);} }
            internal int Max { get{return Gate?125:215;} }
            internal int Cost { get{return Gate?28:Length==1?6:Length*4;} }
            internal int Wood { get{return Gate?3:Length>1 || Start%3==0?1:0;} }
            internal int Stone { get{return Gate?1:Math.Max(1,(Length+2)/3);} }
            internal bool Broken {get{return Done && Health==0;}}
        }
        internal bool Blocks(int i)
        {
            if((uint)i>=Count || PartOf[i]==0)return false;
            var p=Parts[PartOf[i]-1];
            return p.Done && p.Health>0 && (!p.Gate || Closed[p.Side]);
        }
        internal bool Pass(int i){return OnMap(i) && (Land[i]&Walk)!=0 && !Blocks(i);}
        internal bool SetGate(int s,bool close)
        {
            if(Closed[s]==close)return false;
            Closed[s]=close;Version++;return true;
        }
        internal bool Build(int k,int labor)
        {
            var p=Parts[k];
            if(labor<=0 || p.Done)return false;
            if(!p.Staked){p.Staked=true;Surveyed++;}
            p.Work=Math.Min(p.Cost,p.Work+labor);
            if(p.Work==p.Cost){p.Done=true;p.Health=p.Max;Completed++;Version++;}
            Parts[k]=p;return p.Done;
        }
        internal bool Damage(int k,int amount)
        {
            var p=Parts[k];
            if(amount<=0)return false;
            if(!p.Done)
            {
                if(p.Work==0)return false;
                p.Work=Math.Max(0,p.Work-Math.Max(1,amount/10));
                Parts[k]=p;return p.Work==0;
            }
            if(p.Health<=0)return false;
            p.Patch=0;
            p.Health=Math.Max(0,p.Health-amount);Parts[k]=p;
            if(p.Health!=0)return false;
            Destroyed++;Version++;return true;
        }
        internal void Repair(int k,int amount)
        {
            var p=Parts[k];
            if(!p.Done || p.Health>=p.Max || amount<=0)return;
            if(p.Health==0)
            {
                p.Patch=Math.Min(p.Max,p.Patch+amount);
                if(p.Patch<p.Max){Parts[k]=p;return;}
                p.Patch=0;Destroyed--;Version++;amount=p.Max;
            }
            p.Health=Math.Min(p.Max,p.Health+amount);Parts[k]=p;
        }
        void AddPart(int s,int start,int count,bool gate)
        {
            var p=new Part{Side=s,Start=start,Length=count,Gate=gate};
            Parts.Add(p);
            for(int j=0;j<count;j++)PartOf[p.At(j)]=Parts.Count;
        }
        void Span(int s,int i,int n,int step)
        {
            while(n>0)
            {
                int size=n>7?(n>=12?7:n/2):n;
                AddPart(s,i,size,false);
                i+=size*step;n-=size;
            }
        }
        CitadelPlan(int x,int y,int l,int r,int b,int t,int[] gates,byte[] land,int[] outline=null)
        {
            Setup(x,y,l,r,b,t,gates,land);
            if(outline!=null){InitRing(outline);return;}
            // Original ordering is only used to read old grouped spans.
            for(int d=0;d<4;d++)AddPart(d,Gates[d]-((d&1)==0?1:W),3,true);
            for(int d=0;d<4;d++)
            {
                bool horizontal=(d&1)==0;
                int start=horizontal?(d==0?T:B)*W+L:(B+1)*W+(d==1?R:L);
                int n=horizontal?R-L+1:T-B-1,step=horizontal?1:W;
                int off=(Gates[d]-start)/step;
                Span(d,start,off-1,step);
                Span(d,Gates[d]+2*step,n-off-2,step);
            }
        }
        void Setup(int x,int y,int l,int r,int b,int t,int[] gates,byte[] land)
        {
            X=x;Y=y;L=l;R=r;B=b;T=t;Gates=gates;Land=land;
        }
        static bool Available(byte[] map,int k)
        {
            return (map[k]&(Site|Walk))==(Walk|Site) || (map[k]&(Water|Site|Bridge))==(Water|Site);
        }
        // Four reusable reverse fields. A changed door invalidates directions,
        // not the city itself. Never build fields when there is no traffic.
        readonly short[][] flow=new short[5][];
        readonly int[] stamp={-1,-1,-1,-1,-1};
        readonly int[] fifo=new int[Count];
        internal int Rebuilds;
        internal void Dirty(){Version++;}
        short[] Distance(int d)
        {
            if(stamp[d]==Version)return flow[d];
            var field=flow[d]??(flow[d]=new short[Count]);
            Array.Clear(field,0,Count);stamp[d]=Version;Rebuilds++;
            int first=d==4?-1:Gates[d];
            if(d==4)foreach(int k in Streets)
            {
                if((Land[k]&Bridge)!=0){first=k;break;}
            }
            if(!Pass(first))return field;
            int end=1;fifo[0]=first;field[first]=1;
            for(int q=0;q<end;q++)
            {
                int i=fifo[q];
                for(int side=0;side<4;side++)
                {
                    int j=i+Steps[side];
                    if(field[j]!=0 || !Pass(j))continue;
                    fifo[end++]=j;field[j]=(short)(field[i]+1);
                }
            }
            return field;
        }
        int Down(short[] f,int k)
        {
            int best=-1;
            for(int d=0;d<4;d++)
            {
                int j=k+Steps[d];
                if(f[j]==f[k]-1 && Pass(j))
                {
                    if((Land[j]&Road)!=0)return j;
                    if(best<0)best=j;
                }
            }
            return best;
        }
        internal int BridgeRoute(int start,int end,List<int> route)
        {
            route.Clear();
            if(Bridges==0 || !Inside(start) || !Inside(end) || !Pass(start) || !Pass(end))return -1;
            return Via(4,start,end,route);
        }
        internal int Route(int start,int end,List<int> route)
        {
            route.Clear();
            if(!Finalized || Destroyed>0 || !Pass(start) || !Pass(end) || Inside(start)==Inside(end))return -1;
            int via=-1,best=int.MaxValue;
            for(int d=0;d<4;d++)
            {
                if(Closed[d])continue;
                var f=Distance(d);
                if(f[start]==0 || f[end]==0)continue;
                int score=f[start]+f[end];
                if(score<best){best=score;via=d;}
            }
            if(via<0)return -1;
            return Via(via,start,end,route);
        }
        int Via(int via,int start,int end,List<int> route)
        {
            var field=Distance(via);
            if(field[start]==0 || field[end]==0)return -1;
            int cursor=start,n=0;
            while(field[cursor]>1)
            {
                cursor=Down(field,cursor);
                if(cursor<0){route.Clear();return -1;}
                route.Add(cursor);
            }
            cursor=end;
            while(field[cursor]>1)
            {
                fifo[n++]=cursor;
                cursor=Down(field,cursor);
                if(cursor<0){route.Clear();return -1;}
            }
            while(n>0)route.Add(fifo[--n]);
            return via;
        }
    }
}
