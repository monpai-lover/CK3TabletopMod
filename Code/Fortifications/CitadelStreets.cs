using System;
using System.Threading;
using P=CK3TabletopMod.Fortifications.CitadelPlan;
namespace CK3TabletopMod.Fortifications
{
    internal static class CitadelStreets
    {
        const int W=P.W,N=P.Count;
        internal static bool Dry(byte b){return (b&(P.Walk|P.Water))==P.Walk;}
        // Narrow channel, dry approaches on both banks. No ocean fill.
        internal static bool Crossing(byte[] map)
        {
            int best=int.MaxValue,begin=-1,step=0,len=0;
            bool wet=false;
            for(int i=0;i<N;i++)
            {
                if((map[i]&P.Water)==0)continue;
                wet=true;
                if(i%W<4 || i%W>W-5 || i/W<4 || i/W>W-5 || (map[i]&P.Bridge)!=0)continue;
                for(int t=1;t<=W;t+=W-1)
                {
                    if(!Dry(map[i-t]) || !Dry(map[i-2*t]))continue;
                    int n=0;
                    while(n<4 && i+n*t<N && (map[i+n*t]&(P.Water|P.Site|P.Bridge))==(P.Water|P.Site))n++;
                    if(n==0 || i+(n+1)*t>=N || (t==1 && i%W+n+1>=W) ||
                       !Dry(map[i+n*t]) || !Dry(map[i+(n+1)*t]))continue;
                    int cost=(Math.Abs(i%W-P.Radius)+Math.Abs(i/W-P.Radius))*2+n*4;
                    if((map[i-t]&P.Road)!=0 || (map[i+n*t]&P.Road)!=0)cost-=12;
                    if(cost>=best)continue;
                    best=cost;begin=i;step=t;len=n;
                }
            }
            for(int i=0;i<len;i++)map[begin+step*i]|=P.Bridge|P.Walk;
            return wet;
        }
        internal static int Outlets(byte[] m,int l,int r,int b,int t)
        {
            int total=0;
            for(int s=0;s<4;s++)
            {
                int first=(s&1)==0?(s==0?t:b)*W+l:b*W+(s==1?r:l);
                int stride=(s&1)==0?1:W,limit=(s&1)==0?r-l:t-b;
                int run=0;
                for(int i=0;i<=limit;i++)
                {
                    if((m[first+i*stride]&P.Water)==0){run=0;continue;}
                    if(i<2 || i>limit-2 || ++run>4)return -1;
                    if(run==1 && ++total>4)return -1;
                }
            }
            return total==1?-1:total;
        }
        static void Road(P p,int i)
        {
            if(p.OnStreet(i))return;
            p.Land[i]|=P.Core;p.Streets.Add(i);
        }
        static bool Pass(P p,int i){return p.Inside(i) && (p.Land[i]&P.Walk)!=0;}
        static bool Clear(P p,int i)
        {
            return p.Inside(i) && (p.Land[i]&(P.Walk|P.Hearth))==P.Walk;
        }
        // Walk outward from the central plaza once. Four gates, houses and
        // the bridge share the same predecessor tree. No per-frame planning.
        sealed class Scratch
        {
            internal readonly int[] Queue=new int[N],Parent=new int[N],Cost=new int[N],Order=new int[N];
            internal readonly bool[] Pending=new bool[N];
        }
        static Scratch spare;
        internal static void Layout(P p)
        {
            var work=Interlocked.Exchange(ref spare,null)??new Scratch();
            try { Layout(p,work); }
            finally { Interlocked.CompareExchange(ref spare,work,null); }
        }
        static void Layout(P p,Scratch work)
        {
            var m=p.Land;int wx=(p.L+p.R)/2,wy=(p.B+p.T)/2;
            p.Streets.Clear();p.Square=-1;p.Bridges=p.Channels=0;
            int[] queue=work.Queue,parent=work.Parent;
            Array.Clear(parent,0,N);
            for(int i=0;i<N;i++)
            {
                m[i]&=unchecked((byte)~P.Core);
                if(p.WaterGate(i))p.Channels++;
                if((m[i]&P.Bridge)!=0 && p.Inside(i)){Road(p,i);p.Bridges++;}
            }
            int anchor=p.Gates[0]-W;
            if(!Clear(p,anchor))for(int s=1;s<4;s++){int v=p.Gates[s]-P.Steps[s];if(Clear(p,v)){anchor=v;break;}}
            int n=1,best=int.MaxValue;
            parent[anchor]=-1;queue[0]=anchor;
            for(int i=0;i<n;i++)
            {
                int k=queue[i],x=k%W,y=k/W;
                if(Clear(p,k) && Dry(m[k]))
                {
                    int cost=4*(Math.Abs(x-wx)+Math.Abs(y-wy));
                    for(int a=-1;a<=1;a++)for(int b=-1;b<=1;b++)if(!Clear(p,k+a+W*b))cost+=7;
                    if(cost<best){best=cost;p.Square=k;}
                }
                for(int d=0;d<4;d++)
                {
                    int v=k+P.Steps[d];
                    if(parent[v]!=0 || !Pass(p,v))continue;
                    queue[n++]=v;parent[v]=k;
                }
            }
            if(p.Square<0)return;
            anchor=p.Square;wx=anchor%W;wy=anchor/W;
            Array.Clear(parent,0,N);queue[0]=anchor;n=1;parent[anchor]=-1;
            // Positive edge costs, with a penalty for unpavable vegetation.
            // Find the cheapest complete walk even if a crop occupies the only
            // passage. Only the safe, buildable part of this walk is surfaced.
            int[] distance=work.Cost,order=work.Order;
            bool[] pending=work.Pending;
            Array.Clear(pending,0,N);distance[anchor]=0;
            int head=0,tail=1,items=1;
            order[0]=anchor;pending[anchor]=true;
            while(items>0)
            {
                int k=order[head];head=(head+1)%N;items--;pending[k]=false;
                for(int j=0;j<4;j++)
                {
                    int d=(k%W==wx?j:j+1)&3,v=k+P.Steps[d];
                    if(v==anchor || !Pass(p,v))continue;
                    int sum=distance[k]+(!Clear(p,v)?38:(m[v]&P.Road)!=0?2:6);
                    if(k!=anchor && k-parent[k]!=P.Steps[d])sum+=3;
                    if(parent[v]!=0 && sum>=distance[v])continue;
                    if(parent[v]==0)queue[n++]=v;
                    parent[v]=k;distance[v]=sum;
                    if(!pending[v]){order[tail]=v;tail=(tail+1)%N;pending[v]=true;items++;}
                }
            }
            for(int a=-1;a<=1;a++)for(int b=-1;b<=1;b++)
            {
                int v=anchor+a+b*W;
                if(parent[v]!=0 && Clear(p,v) && Dry(m[v]))Road(p,v);
            }
            foreach(int g in p.Gates)Road(p,g);
            for(int d=0;d<4;d++)
            {
                int k=p.Gates[d]-P.Steps[d];
                for(;k>0 && parent[k]!=0;k=parent[k])if(Clear(p,k))Road(p,k);
            }
            // Branch roads follow the two main axes or an existing street.
            // Join only reachable frontages. Do not pave an isolated patch.
            for(int i=0;i<n;i++)
            {
                int k=queue[i],x=k%W,y=k/W;
                if((m[k]&P.Bridge)!=0)
                {
                    for(int v=k;v>0;v=parent[v])if(Clear(p,v))Road(p,v);
                    continue;
                }
                if(!Clear(p,k) || !Dry(m[k]) || x<=p.L+1 || x>=p.R-1 || y<=p.B+1 || y>=p.T-1)continue;
                if((x-wx)%7!=0 && (y-wy)%6!=0)continue;
                foreach(int step in P.Steps)if(p.OnStreet(k+step)){Road(p,k);break;}
            }
            // Give an existing home a short connection to the nearest
            // paved segment. No cuts through another foundation or a farm.
            int[] seen=work.Cost,toward=work.Order;Array.Clear(seen,0,N);
            for(int k=0;k<N;k++)
            {
                if(!p.Inside(k) || (m[k]&P.Home)==0)continue;
                int entry=k-W;
                if(!Clear(p,entry) || p.OnStreet(entry))continue;
                int end=1,hit=0;queue[0]=entry;seen[entry]=k;toward[entry]=0;
                for(int j=0;j<end && j<160 && hit==0;j++)
                {
                    int a=queue[j];
                    for(int q=0;q<4;q++)
                    {
                        int b=a+P.Steps[(q+2)&3];
                        if(seen[b]==k || !Clear(p,b))continue;
                        if(p.OnStreet(b)){hit=a;break;}
                        seen[b]=k;toward[b]=a;queue[end++]=b;
                    }
                }
                while(hit>0){Road(p,hit);hit=toward[hit];}
            }
        }
        // Parcel centres form stagger-free rows. Prioritize an unobstructed
        // front door, then frontage and proximity to the old home.
        internal static int LotCost(P p,int k,int old,bool office)
        {
            int x=k%W,y=k/W,x0=p.Square%W,y0=p.Square/W;
            int cost=Math.Abs(x-old%W)+Math.Abs(y-old/W);
            if(p.OnStreet(k-W))cost-=38;
            else if(p.OnStreet(k-2*W))cost-=20;
            cost+=Math.Abs((x-x0+70)%7-3)*9+Math.Abs((y-y0+60)%6-2)*8;
            if(office)cost+=Math.Abs(x-x0)*4+Math.Abs(y-y0-3)*4;
            return cost;
        }
    }
}
