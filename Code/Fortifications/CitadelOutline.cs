using System;
using System.Collections.Generic;
using System.Threading;
namespace CK3TabletopMod.Fortifications
{
    internal sealed partial class CitadelPlan
    {
        // Inputs are snapshots, never Unity objects. Distances approximate
        // walking around the residential cluster, not a random silhouette.
        static Outline idleSearch;
        // The Core bit is scratch until street layout. Only the main-thread
        // sampler can confirm a vacant, same-realm frontier. A bare Walk
        // or Hearth byte never implies permission to extend the wall.
        internal const byte Frontier=Walk|Hearth|Core;
        static int HomesIn(CitadelPlan p,int x,int y,byte[] grid)
        {
            int kept=0;
            for(int i=0;i<Count;i++)if((grid[i]&Home)!=0 && p.Inside(p.Local(x+i%W-Radius,y+i/W-Radius)))kept++;
            return kept;
        }
        static bool CanJoin(byte[] grid,int x,int y,CitadelPlan original)
        {
            bool changed=false;
            for(int k=0;k<Count;k++)
            {
                if((grid[k]&Home)==0 || k%W<5 || k%W>W-6 || k/W<5 || k/W>W-6 ||
                   original!=null && original.Inside(original.Local(x+k%W-Radius,y+k/W-Radius)))continue;
                for(int d=0;d<4;d++)
                {
                    int step=Steps[d],across=Steps[(d+1)%4];
                    // The house itself must touch this administrative seam.
                    int border=0;
                    for(int i=1;i<=4;i++)if((grid[k+step*i]&~Site)==Frontier){border=i;break;}
                    if(border==0)continue;
                    for(int i=border;i<=border+1;i++)
                    for(int tail=-6;tail<=6;tail++)
                    {
                        int v=k+i*step+tail*across;
                        if((uint)v>=Count || Math.Abs(k%W-v%W)>6 || grid[v]!=Frontier)continue;
                        grid[v]|=Site;changed=true;
                    }
                }
            }
            return changed;
        }
        internal static CitadelPlan Design(int x,int y,byte[] map,int[] shell=null)
        {
            if(map==null || map.Length!=Count)return null;
            bool existing=false;
            for(int i=0;i<Count;i++)if((map[i]&Bridge)!=0){existing=true;break;}
            if(!existing)CitadelStreets.Crossing(map);
            // Reuse a single workspace across jobs without sharing it between
            // concurrent worlds. A completed plan owns its own arrays.
            var search=Interlocked.Exchange(ref idleSearch,null)??new Outline();
            try
            {
                bool border=shell==null && Array.IndexOf(map,Frontier)>=0;
                byte[] initial=border?(byte[])map.Clone():map;
                search.Start(map,shell);
                var candidate=search.Find(x,y)??search.FindBelt(x,y);
                if(border && CanJoin(initial,x,y,candidate))
                {
                    search.Start(initial,null);
                    var shared=search.Find(x,y)??search.FindBelt(x,y);
                    if(shared!=null && (candidate==null || HomesIn(shared,x,y,initial)>HomesIn(candidate,x,y,initial)))
                        candidate=shared;
                }
                if(candidate!=null)CitadelStreets.Layout(candidate);
                return candidate;
            }
            finally
            {
                search.Release();
                Interlocked.CompareExchange(ref idleSearch,search,null);
            }
        }
        sealed partial class Outline
        {
            byte[] m;
            int[] shell;
            readonly int[] distance=new int[Count],bias=new int[Count],price=new int[Count];
            readonly int[] total=new int[Count],parent=new int[Count],heap=new int[Count+1],slot=new int[Count];
            readonly int[] portals=new int[4];
            readonly List<int> ring=new List<int>(180),back=new List<int>(90);
            readonly bool[] used=new bool[Count];
            int homes,heapSize;
            static readonly int[] along={1,-W,-1,W};
            static int Project(int k,int d){return (k%W-Radius)*DX[d]+(k/W-Radius)*DY[d];}
            internal void Release(){m=null;shell=null;}
            internal void Start(byte[] grid,int[] limits)
            {
                m=grid;shell=limits;homes=0;fixedDeck=false;heapSize=0;
                Array.Clear(exterior,0,Count);Array.Clear(wetAxis,0,Count);
                for(int k=0;k<Count;k++)
                {
                    int dx=Math.Abs(k%W-Radius),dy=Math.Abs(k/W-Radius);
                    bool seed=(grid[k]&Home)!=0 && dx<=16 && dy<=16;
                    if(seed)homes++;
                    distance[k]=seed?0:1000;
                    if(shell!=null && k%W>=shell[0] && k%W<=shell[1] && k/W>=shell[2] && k/W<=shell[3])
                        distance[k]=-1;
                    if(k%W<3 || k%W>W-4 || k/W<3 || k/W>W-4 || !Available(grid,k))
                    {bias[k]=10000;continue;}
                    int penalty=0;
                    foreach(int delta in Steps)
                    {
                        byte b=grid[k+delta];
                        if((b&Water)!=0)penalty-=3;
                        else if((b&Walk)==0)penalty+=5;
                        if((b&Home)!=0)penalty+=26;
                    }
                    if((grid[k]&Road)!=0)penalty+=24;
                    if((grid[k]&Water)!=0)penalty+=23;
                    bias[k]=penalty;
                }
                // Two linear passes of a 10/14 chamfer distance transform.
                for(int i=W+1;i<Count-W-1;i++)Relax(i,-1);
                for(int i=Count-W-2;i>=W+1;i--)Relax(i,1);
            }
            void Relax(int i,int sign)
            {
                if(i%W==0 || i%W==W-1)return;
                int v=Math.Min(distance[i+sign],distance[i+W*sign])+10;
                v=Math.Min(v,Math.Min(distance[i+W*sign-1],distance[i+W*sign+1])+14);
                distance[i]=Math.Min(distance[i],v);
            }
            int Deviation(int k,int margin)
            {
                int a=Math.Abs(k%W-Radius),b=Math.Abs(k/W-Radius);
                int hub=10*Math.Max(a,b)+4*Math.Min(a,b)-Math.Max(72,margin+33);
                return Math.Min(hub,distance[k]-margin);
            }
            bool Door(int d,int attempt,int margin)
            {
                int step=along[d],outward=Steps[d],winner=-1,best=int.MaxValue;
                int half=attempt<3?5:attempt<7?4:attempt<10?3:2;
                for(int depth=attempt<4?7:5;depth<=20;depth++)
                for(int offset=-Math.Max(half,attempt>=10?7:4);offset<=Math.Max(half,attempt>=10?7:4);offset++)
                {
                    int k=Centre+depth*outward+offset*step;
                    if(price[k]>=10000 || ((m[k]|m[k-step]|m[k+step])&Core)!=0)continue;
                    int value=0;bool ok=true;
                    for(int n=-half;n<=half;n++)
                    {
                        int i=k+n*step;
                        if(price[i]>=10000 || (m[i]&Water)!=0){ok=false;break;}
                        value+=Math.Abs(Deviation(i,margin));
                    }
                    if(!ok)continue;
                    for(int a=-2;a<=2 && ok;a++)for(int b=-1;b<=1;b++)
                    {
                        int i=k+a*outward+b*step;
                        if(!CitadelStreets.Dry(m[i]))
                        {
                            if(attempt>=10 && b!=0 && a!=0){value+=18;continue;}
                            ok=false;break;
                        }
                        if((m[i]&Road)!=0)value-=b==0?44:6;
                        if((m[i]&Hearth)!=0)value+=8;
                    }
                    if(!ok)continue;
                    int access=0;
                    for(int sign=-1;sign<=1;sign+=2)
                    {
                        int foot=k+3*sign*step;
                        if(CitadelStreets.Dry(m[foot-outward]) && CitadelStreets.Dry(m[foot-2*outward]) &&
                            CitadelStreets.Dry(m[foot-3*outward]))access++;
                    }
                    if(access==0 && attempt<4)continue;
                    if(access==0)
                    {
                        bool shortAccess=false;
                        for(int s=-1;s<=1;s+=2)
                        {
                            int foot=k+2*s*step;
                            if(CitadelStreets.Dry(m[foot-outward]) && CitadelStreets.Dry(m[foot-2*outward]) &&
                               CitadelStreets.Dry(m[foot-3*outward]))shortAccess=true;
                        }
                        if(!shortAccess && attempt<13)continue;
                    }
                    value+=(2-access)*39+Math.Abs(offset)*7;
                    if(value<best){best=value;winner=k;}
                }
                portals[d]=winner;return winner>=0;
            }
            void Push(int k)
            {
                int i=slot[k];if(i==0)i=++heapSize;
                while(i>1 && total[heap[i/2]]>total[k])
                {heap[i]=heap[i/2];slot[heap[i]]=i;i/=2;}
                heap[i]=k;slot[k]=i;
            }
            int Pop()
            {
                int k=heap[1],other=heap[heapSize--],i=1;slot[k]=-1;
                while(i*2<=heapSize)
                {
                    int c=i*2;if(c<heapSize && total[heap[c+1]]<total[heap[c]])c++;
                    if(total[heap[c]]>=total[other])break;
                    heap[i]=heap[c];slot[heap[i]]=i;i=c;
                }
                if(heapSize>0){heap[i]=other;slot[other]=i;}
                return k;
            }
            bool Link(int d,int half)
            {
                int next=(d+1)&3;
                int start=portals[d]+half*along[d],end=portals[next]-half*along[next];
                Array.Clear(slot,0,Count);heapSize=0;
                total[start]=0;parent[start]=start-along[d];Push(start);
                // A gate occupies a straight run. Route between its shoulders
                // within the intervening quadrant. A toll on turns discourages
                // noisy one-cell teeth without forcing a fixed corner cut.
                while(heapSize>0)
                {
                    int k=Pop();if(k==end)break;
                    foreach(int delta in Steps)
                    {
                        int v=k+delta;
                        if(slot[v]<0 || price[v]>=10000 || used[v] && v!=end ||
                           Project(v,d)<Math.Min(0,Project(end,d)) || Project(v,next)<Math.Min(0,Project(start,next)))continue;
                        if(v!=end && v!=start)
                        {
                            int forbidden=0;
                            foreach(int z in Steps)if(used[v+z] && v+z!=start && v+z!=end)forbidden++;
                            if(forbidden!=0)continue;
                        }
                        bool turn=delta!=k-parent[k];
                        if(turn && (m[k]&Water)!=0)continue;
                        int val=total[k]+price[v]+(turn?22:0);
                        if(v==end && delta!=along[next])val+=32;
                        if(slot[v]!=0 && total[v]<=val)continue;
                        total[v]=val;parent[v]=k;Push(v);
                    }
                }
                if(slot[end]!=-1)return false;
                back.Clear();
                for(int i=parent[end];i!=start;i=parent[i])back.Add(i);
                for(int j=back.Count-1;j>=0;j--){ring.Add(back[j]);used[back[j]]=true;}
                return true;
            }
            bool TryLoop(int attempt,int margin)
            {
                ring.Clear();Array.Clear(used,0,Count);
                for(int i=0;i<Count;i++)
                {
                    if(bias[i]>=10000 || shell!=null && distance[i]<=18){price[i]=10000;continue;}
                    int gap=Deviation(i,margin);
                    price[i]=Math.Max(4,12+bias[i]+Math.Abs(gap)*(gap<0?3:2)/3);
                }
                int half=attempt<3?5:attempt<7?4:attempt<10?3:2;
                for(int d=0;d<4;d++)
                {
                    if(!Door(d,attempt,margin))return false;
                    for(int i=-half;i<=half;i++)
                    {
                        int k=portals[d]+i*along[d];if(used[k])return false;used[k]=true;
                    }
                }
                int outlets=0;
                for(int d=0;d<4;d++)
                {
                    for(int i=-half;i<=half;i++)ring.Add(portals[d]+i*along[d]);
                    if(!Link(d,half))return false;
                }
                int run=0;
                foreach(int k in ring)
                {
                    if((m[k]&Water)==0){run=0;continue;}
                    if(++run>4)return false;
                    if(run==1 && ++outlets>4)return false;
                }
                return outlets!=1;
            }
            static readonly int[] FirstMargins={50,40,60,32,45,70,36,55,80,27,52,30,70,42,63,27,82};
            static readonly int[] OuterMargins={34,40,52,30,29,35,44,56};
            internal CitadelPlan Find(int x,int y)
            {
                var margins=shell==null?FirstMargins:OuterMargins;
                for(int k=0;k<4;k++)
                    if(shell!=null && (shell[k]<6 || shell[k]>W-7))return null;
                for(int i=0;i<margins.Length;i++)
                {
                    if(!TryLoop(i,margins[i]))continue;
                    // A later detour can run across an earlier door's
                    // approach. Move that entrance along the same line if
                    // possible, otherwise reject this contour and keep trying.
                    bool clear=true;
                    for(int d=0;d<4;d++)
                    {
                        int g=portals[d],step=Steps[d];
                        if(used[g-2*step] || used[g+2*step]){clear=false;break;}
                    }
                    if(!clear)
                    {
                        if(shell!=null)continue;
                        fixedDeck=true;
                        bool moved=Portals(Centre);
                        fixedDeck=false;
                        if(!moved)continue;
                    }
                    var p=Create(x,y,m,(int[])portals.Clone(),ring.ToArray(),true);
                    if(p==null && shell==null && TrimReturn(Centre))
                    {
                        fixedDeck=true;
                        if(Portals(Centre))p=Create(x,y,m,(int[])portals.Clone(),ring.ToArray(),true);
                        fixedDeck=false;
                    }
                    if(p==null)continue;
                    int inside=0;
                    for(int a=0;a<Count;a++)if((m[a]&Home)!=0 && p.Inside(a))inside++;
                    if(inside<Math.Min(3,homes))continue;
                    if(shell!=null && (!p.Inside(shell[0]+shell[2]*W) || !p.Inside(shell[1]+shell[3]*W)))continue;
                    return p;
                }
                return null;
            }
        }
    }
}
