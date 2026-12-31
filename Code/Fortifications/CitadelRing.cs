using System;
using System.Collections.Generic;
using System.Threading;

namespace CK3TabletopMod.Fortifications
{
    internal sealed partial class CitadelPlan
    {
        internal int[] Ring,Trail;
        internal int Surveyed,First=-1;
        internal bool SurveyDone {get{return Surveyed==Parts.Count;}}
        internal bool SpansReady;
        internal int BridgeWork;
        internal byte[] Lift;
        internal int Opening(int k){return Lift==null?0:Lift[k];}
        internal void Raise(int k,byte stage)
        {
            if(Lift==null)Lift=new byte[Count];
            Lift[k]=stage;
        }
        internal bool Visible(Part p){return p.Staked || p.Work>0 || p.Done;}
        // 0 outside, 1 interior, 2 edge. A broken wall is still the legal
        // limit of the city. It changes passability, never parcel ownership.
        readonly byte[] region=new byte[Count];
        int[] faces;
        internal bool Inside(int i){return (uint)i<Count && region[i]==1;}
        internal bool Edge(int i){return (uint)i<Count && region[i]==2;}
        internal bool Corner(int i){return Edge(i) && (Edge(i+1)||Edge(i-1)) && (Edge(i+W)||Edge(i-W));}
        // Opposite runs squeeze an empty gutter into the wall when
        // both runs shadow one another across a one-tile strip.
        internal bool Pinched()
        {
            foreach(int k in Ring)
            {
                for(int d=0;d<2;d++)
                {
                    int across=Steps[d],along=Steps[1-d];
                    if(Edge(k+across) || !Edge(k+across*2) || !Edge(k+along))continue;
                    if(Edge(k+along+across*2) && !Edge(k+along+across))return true;
                }
            }
            return false;
        }
        internal bool Tower(int i)
        {
            if(!Corner(i))return false;
            foreach(int step in Steps)
            {
                if(Edge(i+step) && (WaterGate(i+step) || WaterGate(i+2*step)))return false;
            }
            foreach(int g in Gates)if(Math.Abs(i%W-g%W)+Math.Abs(i/W-g/W)<4)return false;
            int h=Edge(i+1)?1:-1,v=Edge(i+W)?W:-W;
            // Convex elbows with generous clearance carry a tower. Tight
            // or inward turns get a smaller joint in the parapet.
            return Inside(i+h+v) && Edge(i+2*h) && Edge(i+2*v) && !Corner(i+h) && !Corner(i+v) && !Corner(i+2*v);
        }
        internal int StairOffset(int side,int sign)
        {
            int step=sign*(side%2==0?1:W);
            for(int i=3;i>=2;i--)
            {
                int at=Gates[side]+i*step;
                if(!Edge(at) || Corner(at) || WaterGate(at))continue;
                bool clear=true;
                for(int j=1;j<=3;j++)
                {
                    int v=at-Steps[side]*j;
                    if(!Inside(v) || !CitadelStreets.Dry(Land[v]))clear=false;
                }
                if(clear)return i;
            }
            return 3;
        }
        internal bool StairClear(int anchor,int side)
        {
            if(!Edge(anchor) || Corner(anchor) || WaterGate(anchor) || !Blocks(anchor))return false;
            int from=Gates[side],step=Math.Sign(anchor-from)*((side&1)==0?1:W);
            if(step==0 || anchor!=from+3*step && anchor!=from+2*step || !Blocks(from+2*step))return false;
            for(int n=1;n<=3;n++)if(!Inside(anchor-n*Steps[side]))return false;
            return Parts[PartOf[anchor]-1].Side==side;
        }
        static int Face(int step)
        {
            return step==1?North:step==-W?East:step==-1?South:West;
        }
        internal static int[] Rectangle(int l,int r,int b,int t)
        {
            var line=new List<int>();
            for(int i=l;i<r;i++)line.Add(t*W+i);
            for(int i=t;i>b;i--)line.Add(i*W+r);
            for(int i=r;i>l;i--)line.Add(b*W+i);
            for(int i=b;i<t;i++)line.Add(i*W+l);
            return line.ToArray();
        }
        void InitRing(int[] line)
        {
            Ring=line;
            if(Parts.Capacity<line.Length-8)Parts.Capacity=line.Length-8;
            for(int i=0;i<line.Length;i++)region[line[i]]=2;
            for(int i=0;i<Count;i++)if(!Edge(i))region[i]=1;
            int n=1;fifo[0]=0;region[0]=0;
            for(int i=0;i<n;i++)
            {
                int k=fifo[i];
                foreach(int step in Steps)
                {
                    int q=k+step;
                    if((uint)q>=Count || region[q]!=1 || Math.Abs(q%W-k%W)>1)continue;
                    region[q]=0;fifo[n++]=q;
                }
            }
            for(int d=0;d<4;d++)AddPart(d,Gates[d]-((d&1)==0?1:W),3,true);
            Trail=new int[line.Length-8];
            int cursor=0;
            for(int i=0;i<line.Length;i++)
            {
                int k=line[i];
                if(PartOf[k]==0)AddPart(Face(line[(i+1)%line.Length]-k),k,1,false);
                int index=PartOf[k]-1;
                if(Parts[index].Mid==k)Trail[cursor++]=index;
            }
        }
        // Only reuse unpublished rejected candidates. A published plan,
        // including one the caller later abandons, is never returned here.
        static CitadelPlan rejected;
        static CitadelPlan Reject(CitadelPlan candidate)
        {
            candidate.Land=null;candidate.Gates=null;candidate.Ring=null;
            candidate.Parts.Clear();Array.Clear(candidate.PartOf,0,Count);Array.Clear(candidate.region,0,Count);
            Interlocked.CompareExchange(ref rejected,candidate,null);
            return null;
        }
        internal static CitadelPlan Create(int x,int y,byte[] map,int[] gates,int[] line,bool strict)
        {
            if(line==null || line.Length<32 || line.Length>320 || gates==null || gates.Length!=4)return null;
            int l=W,r=0,b=W,t=0,area=0;
            var seen=new bool[Count];
            int prev=line[line.Length-1];
            foreach(int k in line)
            {
                if((uint)k>=Count || seen[k] || Math.Abs(prev%W-k%W)+Math.Abs(prev/W-k/W)!=1)return null;
                seen[k]=true;
                int i=k%W,j=k/W;
                if(i<3 || i>W-4 || j<3 || j>W-4 || strict && !Available(map,k))return null;
                l=Math.Min(l,i);r=Math.Max(r,i);b=Math.Min(b,j);t=Math.Max(t,j);
                area+=prev%W*j-i*(prev/W);prev=k;
            }
            if(area>=0)return null;
            foreach(int k in line)
            {
                int hits=0;foreach(int d in Steps)if(seen[k+d])hits++;
                if(hits!=2)return null;
            }
            for(int d=0;d<4;d++)
            {
                int k=gates[d],step=d%2==0?1:W;
                if((uint)k>=Count || !seen[k])return null;
                if(!seen[k-step] || !seen[k+step] || !seen[k-2*step] && !seen[k+2*step])return null;
                if(strict && ((map[k-step]|map[k+step])&Water)!=0)return null;
                for(int j=0;j<d;j++)if(Math.Abs(k%W-gates[j]%W)+Math.Abs(k/W-gates[j]/W)<=3)return null;
            }
            var p=Interlocked.Exchange(ref rejected,null);
            if(p==null)p=new CitadelPlan(x,y,l,r,b,t,gates,map,line);
            else {p.Setup(x,y,l,r,b,t,gates,map);p.InitRing(line);}
            if(!p.Inside(Centre))return Reject(p);
            for(int d=0;d<4;d++)
            {
                int k=gates[d];
                if(!p.Inside(k-Steps[d]) || p.Inside(k+Steps[d]))return Reject(p);
                if(strict)
                {
                    if((map[k]&Water)!=0 || !p.Inside(k-2*Steps[d]) || p.Inside(k+2*Steps[d]) ||
                       p.Edge(k+2*Steps[d]))return Reject(p);
                    for(int j=-2;j<=2;j++)if(!CitadelStreets.Dry(map[k+j*Steps[d]]))return Reject(p);
                }
            }
            if(strict && p.Pinched() || !p.WorkFaces(strict))return Reject(p);
            return p;
        }

        bool WorkFaces(bool strict)
        {
            int[] q=fifo;int n=0;
            var reach=new bool[Count];
            int start=Gates[0]-W;
            if(Pass(start)){reach[start]=true;q[n++]=start;}
            for(int j=0;j<n;j++)
            {
                int i=q[j];
                foreach(int delta in Steps)
                {
                    int v=i+delta;
                    if(!reach[v] && Inside(v) && Pass(v)){reach[v]=true;q[n++]=v;}
                }
            }
            if(strict)for(int d=0;d<4;d++)if(!reach[Gates[d]-Steps[d]])return false;
            // Mark dry exterior banks that a mason can reach from an open
            // portal. This avoids rejecting an entire city just because one
            // turn backs onto an existing roof or a river bend.
            int outer=0;
            for(int d=0;d<4;d++)
            {
                int v=Gates[d]+Steps[d];
                if(!reach[v] && Pass(v)){reach[v]=true;q[outer++]=v;}
            }
            for(int j=0;j<outer;j++)
            {
                int i=q[j];
                foreach(int delta in Steps)
                {
                    int v=i+delta;
                    if(!reach[v] && !Inside(v) && !Edge(v) && Pass(v)){reach[v]=true;q[outer++]=v;}
                }
            }
            faces=new int[Parts.Count];
            for(int j=0;j<Parts.Count;j++)
            {
                var part=Parts[j];int k=part.Mid;
                int a=k-Steps[part.Side];
                bool Usable(int tile){return Inside(tile) && (Land[tile]&(Water|Walk))==Walk && (reach[tile] || !strict);}
                if(!Usable(a))
                {
                    a=-1;
                    // Work from a diagonally adjacent inside corner or from
                    // the nearest bank, never by walking on the water grate.
                    int best=999,radius=WaterGate(k)?3:2;
                    for(int dx=-radius;dx<=radius;dx++)for(int dy=-radius;dy<=radius;dy++)
                    {
                        int v=k+dx+dy*W,dist=dx*dx+dy*dy;
                        if(dist>best || dist>(radius==3?10:5) || !Usable(v))continue;
                        if((Math.Abs(dx)>1 || Math.Abs(dy)>1) && !WaterGate(k) &&
                           !Inside(k+Math.Sign(dx)+W*Math.Sign(dy)))continue;
                        best=dist;a=v;
                    }
                }
                if(a<0)
                {
                    int best=20;
                    for(int dx=-3;dx<=3;dx++)for(int dy=-3;dy<=3;dy++)
                    {
                        int v=k+dx+dy*W,dist=dx*dx+dy*dy;
                        if(dist>=best || dist>(WaterGate(k)?10:5) || !reach[v] || Edge(v) ||
                            (Land[v]&(Water|Walk))!=Walk)continue;
                        best=dist;a=v;
                    }
                }
                if(a<0 && strict)return false;
                faces[j]=a;
            }
            return true;
        }
        internal int Approach(int k,bool inside)
        {
            if(inside)return faces[k];
            var p=Parts[k];int i=p.Mid;
            int outward=i+Steps[p.Side];
            if(!Inside(outward) && !Edge(outward) && Pass(outward))return outward;
            int near=-1,best=99;
            int r=WaterGate(i)?3:1;
            for(int a=-r;a<=r;a++)for(int b=-r;b<=r;b++)
            {
                int v=i+a+b*W,cost=a*a+b*b;
                if(cost>=best || cost>10 || Inside(v) || Edge(v) || !Pass(v) || (Land[v]&Water)!=0)continue;
                best=cost;near=v;
            }
            return near;
        }
        internal void Stake(int index)
        {
            var p=Parts[index];if(p.Staked)return;
            p.Staked=true;Parts[index]=p;Surveyed++;
        }
        internal int From(int i){return Trail[(Math.Max(0,First)+i)%Trail.Length];}
        internal void StartNear(int tile)
        {
            if(First>=0)return;
            int best=int.MaxValue;
            for(int i=0;i<Trail.Length;i++)
            {
                int k=Trail[i];if(k>=4 || Parts[k].Staked)continue;
                int cost=Math.Abs(Gates[k]%W-tile%W)+Math.Abs(Gates[k]/W-tile/W);
                if(cost<best){best=cost;First=i;}
            }
            if(First<0)First=0;
        }
        internal int Plot()
        {
            for(int n=0;n<Trail.Length;n++)
            {
                int part=From(n);if(!Parts[part].Staked)return part;
            }
            return -1;
        }
        internal int Measure(int at)
        {
            int bits=0,first=Array.IndexOf(Trail,at);
            if(first<0)return 0;
            for(int i=0;i<4;i++)
            {
                int id=Trail[(first+i)%Trail.Length];var p=Parts[id];
                if(i!=0 && (p.Gate || Corner(p.Mid) || p.Side!=Parts[at].Side || p.Staked || WaterGate(p.Mid)!=WaterGate(Parts[at].Mid)))break;
                bits|=1<<p.Side;Stake(id);
                if(p.Gate || Corner(p.Mid))break;
            }
            return bits;
        }
    }
}
