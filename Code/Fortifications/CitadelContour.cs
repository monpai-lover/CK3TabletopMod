using System;
namespace CK3TabletopMod.Fortifications
{
    internal sealed partial class CitadelPlan
    {
        sealed partial class Outline
        {
            // A gate-first search may choose four individually good positions
            // that cannot be connected. In that case find a loop first. Cutting
            // a ray from the district to the edge turns a loop around the
            // district into a path between opposite banks of the cut.
            readonly int[] anchors=new int[10];
            readonly int[] scores=new int[4];
            readonly byte[] wetAxis=new byte[Count];
            const int Invalid=10000;
            static int Dist(int a,int b){return Math.Abs(a%W-b%W)+Math.Abs(a/W-b/W);}
            bool Across(int k,int step)
            {
                int a=k,b=k;
                while(b-a<4*step && (m[a-step]&Water)!=0){a-=step;if(bias[a]>=Invalid)return false;}
                while(b-a<4*step && (m[b+step]&Water)!=0){b+=step;if(bias[b]>=Invalid)return false;}
                return b-a<4*step && bias[a-step]<Invalid && bias[b+step]<Invalid;
            }
            void Banks()
            {
                for(int k=0;k<Count;k++)
                {
                    if(bias[k]>=Invalid || (m[k]&Water)==0)continue;
                    if(Across(k,1))wetAxis[k]|=1;
                    if(Across(k,W))wetAxis[k]|=2;
                }
            }
            void Cost(int core,int radius,int margin)
            {
                for(int i=0;i<Count;i++)
                {
                    if(i==core || bias[i]>=Invalid || shell!=null && distance[i]<=18 ||
                       (m[i]&Water)!=0 && wetAxis[i]==0)
                    {price[i]=Invalid;continue;}
                    int a=Math.Abs(i%W-core%W),b=Math.Abs(i/W-core/W);
                    int radius10=Math.Max(a,b)*10+Math.Min(a,b)*4;
                    int inner=Math.Max(radius*10-radius10,margin-distance[i]);
                    int pressure=Math.Max(0,inner);
                    int spare=Math.Max(0,-inner);
                    price[i]=Math.Max(5,16+bias[i]+pressure*2+spare/4+
                        Math.Max(0,radius*6-radius10)*6);
                }
            }
            bool Wind(int anchor,int core,int bend)
            {
                int start=anchor+1,end=anchor;
                if(price[start]>=Invalid || price[end]>=Invalid || ((m[start]&Water)!=0 && (wetAxis[start]&1)==0))return false;
                Array.Clear(slot,0,Count);heapSize=0;
                total[start]=price[start];parent[start]=end;Push(start);
                int count=0;
                while(heapSize!=0)
                {
                    int k=Pop();if(k==end)break;
                    int last=k-parent[k];
                    foreach(int step in Steps)
                    {
                        int v=k+step;
                        if(slot[v]<0 || price[v]>=Invalid)continue;
                        bool alongRow=step==1 || step==-1;
                        if(alongRow && k/W>=core/W && Math.Min(k,v)%W==core%W)continue;
                        bool turn=last!=step;
                        if(turn && (m[k]&Water)!=0)continue;
                        if((m[v]&Water)!=0 && ((wetAxis[v]&(alongRow?1:2))==0 || v==end && step!=1))continue;
                        int cost=total[k]+price[v]+(turn?bend:0);
                        if(slot[v]!=0 && total[v]<=cost)continue;
                        total[v]=cost;parent[v]=k;Push(v);
                    }
                    if(++count>Count)return false;
                }
                if(slot[end]!=-1)return false;
                ring.Clear();
                int at=end;
                do
                {
                    if(ring.Count>=320)return false;
                    ring.Add(at);at=parent[at];
                }while(at!=end);
                if(ring.Count<32)return false;
                ring.Reverse();
                return true;
            }

            // Label the streets behind the candidate perimeter. A narrow
            // crossing may join two components. Test the four gates against
            // that same pair so a gate never serves an isolated bank.
            int ford,span,length;
            readonly int[] chosen=new int[4];
            bool ConnectedPortals(int core)
            {
                Array.Clear(slot,0,Count);
                int front=0,end=1,inside=0;heap[0]=core;slot[core]=-1;
                while(front<end)
                {
                    int k=heap[front++];
                    if((m[k]&Home)!=0)inside++;
                    foreach(int step in Steps)
                    {
                        int v=k+step;
                        if(!used[v] && slot[v]==0)
                        {
                            if(v%W==0 || v%W==W-1 || v/W==0 || v/W==W-1)return false;
                            slot[v]=-1;heap[end++]=v;
                        }
                    }
                }
                if(inside<Math.Min(3,homes))return false;
                if(core!=Centre && slot[Centre]!=-1)
                {
                    int protectedHomes=0;
                    for(int i=0;i<end;i++)
                    {
                        int k=heap[i];
                        if((m[k]&Home)!=0 && Math.Abs(k%W-Radius)<=16 && Math.Abs(k/W-Radius)<=16)protectedHomes++;
                    }
                    if(protectedHomes<Math.Max(3,(homes+3)/4))return false;
                }
                int components=0;
                for(int i=0;i<end;i++)
                {
                    int start=heap[i];
                    if(slot[start]!=-1 || (m[start]&Walk)==0)continue;
                    int head=0,n=1;parent[0]=start;
                    slot[start]=++components;
                    while(head<n)
                    {
                        int u=parent[head++];
                        foreach(int step in Steps)
                        {
                            int v=u+step;
                            if(slot[v]!=-1 || (m[v]&Walk)==0)continue;
                            slot[v]=components;parent[n++]=v;
                        }
                    }
                }
                // Gate-bearing components get four slots. Reuse the shortest
                // path buffers after the path has been reconstructed.
                int gates=0;
                Array.Clear(parent,0,components+1);
                for(int j=0;j<ring.Count;j++)
                {
                    int k=ring[j],score=doorScores[j];
                    if(score==int.MinValue)continue;
                    int d=Face(ring[(j+1)%ring.Count]-k),label=slot[k-Steps[d]];
                    if(label<=0)continue;
                    if(parent[label]==0)
                    {
                        parent[label]=gates+1;
                        for(int a=0;a<4;a++)total[gates++]=-1;
                    }
                    int location=parent[label]-1+d;
                    if(total[location]<0 || score>doorScores[total[location]])total[location]=j;
                }
                int winning=int.MinValue;
                ford=-1;span=length=0;
                void Compare(int left,int right,int k,int step,int len)
                {
                    if(left<=0 || right<=0 || parent[left]==0 || parent[right]==0)return;
                    int value=len==0?0:50-8*len-Dist(core,k);
                    for(int d=0;d<4;d++)
                    {
                        int a=total[parent[left]-1+d],b=total[parent[right]-1+d];
                        if(a<0 || b>=0 && doorScores[b]>doorScores[a])a=b;
                        if(a<0)return;
                        chosen[d]=ring[a];value+=doorScores[a];
                        for(int prev=0;prev<d;prev++)if(Dist(chosen[prev],chosen[d])<=3)return;
                    }
                    if(value<=winning)return;
                    winning=value;Array.Copy(chosen,portals,4);
                    ford=k;span=step;length=len;
                }
                for(int c=1;c<=components;c++)Compare(c,c,-1,0,0);
                if(components>1 && !fixedDeck)for(int j=0;j<end;j++)
                {
                    int k=heap[j];if((m[k]&(Site|Water))!=(Site|Water))continue;
                    for(int step=1;step<=W;step+=W-1)
                    {
                        if(slot[k-step]<=0 || slot[k-2*step]<=0)continue;
                        int len=0,v=k;
                        while(len<4 && slot[v]==-1 && (m[v]&(Site|Water))==(Site|Water)){len++;v+=step;}
                        if(len==0 || slot[v]<=0 || slot[v+step]<=0 || slot[k-step]==slot[v])continue;
                        Compare(slot[k-step],slot[v],k,step,len);
                    }
                }
                return winning!=int.MinValue;
            }
            readonly int[] doorScores=new int[320];
            bool fixedDeck;
            CitadelPlan Materialize(int x,int y,int core)
            {
                // Re-center only when the original geometric mean lies
                // outside the protected district. Preserve all world positions.
                int dx=0,dy=0;
                if(slot[Centre]==0 && core!=Centre)
                {
                    int lowX=-20,highX=20,lowY=-20,highY=20;
                    foreach(int k in ring)
                    {
                        lowX=Math.Max(lowX,k%W-45);highX=Math.Min(highX,k%W-3);
                        lowY=Math.Max(lowY,k/W-45);highY=Math.Min(highY,k/W-3);
                    }
                    int best=999;
                    for(int a=lowX;a<=highX;a++)for(int b=lowY;b<=highY;b++)
                    {
                        int loc=Centre+a+b*W;
                        if(slot[loc]==0 || used[loc] || slot[loc]<0 && (m[loc]&Home)==0)continue;
                        int cost=Dist(core,loc)+Math.Abs(a)+Math.Abs(b);
                        if(cost>=best)continue;
                        best=cost;dx=a;dy=b;
                    }
                    if(best==999)return null;
                }
                var grid=new byte[Count];
                for(int j=0;j<W;j++)for(int i=0;i<W;i++)
                    if((uint)(i+dx)<W && (uint)(j+dy)<W)grid[j*W+i]=m[(j+dy)*W+i+dx];
                int shift=dx+dy*W;
                for(int j=0;j<length;j++)grid[ford+j*span-shift]|=Bridge|Walk;
                var g=(int[])portals.Clone();var line=ring.ToArray();
                for(int i=0;i<4;i++)g[i]-=shift;
                for(int i=0;i<line.Length;i++)line[i]-=shift;
                if((dx!=0 || dy!=0) && !ServesTown())return null;
                return Create(x+dx,y+dy,grid,g,line,true);
            }
            // If the centroid falls outside the walls, only move to a
            // district connected to a majority of the original households.
            // Count access at street level, including the proposed bridge.
            bool ServesTown()
            {
                Array.Clear(parent,0,Count);
                int head=0,n=1;heap[0]=portals[0];parent[heap[0]]=1;
                while(head<n)
                {
                    int k=heap[head++];
                    foreach(int step in Steps)
                    {
                        int v=k+step;
                        if(parent[v]!=0 || v%W==0 || v%W==W-1 || v/W==0 || v/W==W-1)continue;
                        if(used[v] && v!=portals[0] && v!=portals[1] && v!=portals[2] && v!=portals[3])continue;
                        if((m[v]&Walk)==0 && (length==0 || v<ford || v>ford+(length-1)*span || (v-ford)%span!=0))continue;
                        parent[v]=1;heap[n++]=v;
                    }
                }
                int served=0;
                for(int i=0;i<Count;i++)
                {
                    if((m[i]&Home)==0 || Math.Abs(i%W-Radius)>16 || Math.Abs(i/W-Radius)>16)continue;
                    foreach(int d in Steps)if(parent[i+d]!=0){served++;break;}
                }
                return served*2>homes;
            }

            readonly bool[] exterior=new bool[Count];
            // A closed loop cannot use a dead end. Remove leaves recursively
            // once per failed survey, before considering alternative districts.
            void TrimBranches()
            {
                int end=0;
                for(int i=0;i<Count;i++)
                {
                    if((m[i]&Water)!=0 && wetAxis[i]==0)bias[i]=Invalid;
                    if(bias[i]>=Invalid){slot[i]=-1;continue;}
                    int count=0;
                    foreach(int step in Steps)if(bias[i+step]<Invalid &&
                        ((m[i+step]&Water)==0 || wetAxis[i+step]!=0))count++;
                    slot[i]=count;
                    if(count<2)heap[end++]=i;
                }
                for(int j=0;j<end;j++)
                {
                    int i=heap[j];bias[i]=Invalid;
                    foreach(int step in Steps)
                    {
                        int v=i+step;
                        if(slot[v]>1 && --slot[v]==1)heap[end++]=v;
                    }
                }
            }
            void RejectOpenGround()
            {
                int n=0;
                for(int i=0;i<Count;i++)
                {
                    if(i%W!=1 && i%W!=W-2 && i/W!=1 && i/W!=W-2)continue;
                    if(i%W==0 || i%W==W-1 || i/W==0 || i/W==W-1)continue;
                    exterior[i]=true;heap[n++]=i;
                }
                for(int pos=0;pos<n;pos++)
                {
                    int k=heap[pos];
                    for(int dx=-1;dx<=1;dx++)for(int dy=-1;dy<=1;dy++)
                    {
                        int v=k+dx+dy*W;
                        if(exterior[v] || v%W==0 || v%W==W-1 || v/W==0 || v/W==W-1)continue;
                        if(bias[v]<Invalid && ((m[v]&Water)==0 || wetAxis[v]!=0))continue;
                        exterior[v]=true;heap[n++]=v;
                    }
                }
            }
            // Join the two banks at the neck of a narrow return. Only
            // remove an unoccupied tip, never an occupied block or a water
            // crossing. Re-fit all gates on the new line before accepting it.
            bool TrimReturn(int core)
            {
                bool changed=false;
                for(int pass=0;pass<8 && ring.Count>=36;pass++)
                {
                    int n=ring.Count;bool merged=false;
                    for(int i=0;i<n && !merged;i++)
                    {
                        int a=ring[i],along=ring[(i+1)%n]-a;
                        if((m[a]&Water)!=0)continue;
                        for(int s=4;s<=Math.Min(24,n-30);s+=2)
                        {
                            int b=ring[(i+s)%n];
                            if(Dist(a,b)!=2 || ring[(i+s-1)%n]-b!=along)continue;
                            int step=(b-a)/2;
                            if(Math.Abs(step)!=1 && Math.Abs(step)!=W || Math.Abs(step)==Math.Abs(along))continue;
                            int seam=a+step;
                            if(used[seam] || bias[seam]>=Invalid || (m[seam]&Water)!=0 || seam==core)continue;
                            int cells=(s-2)/2;
                            bool safe=true;
                            for(int u=1;u<=cells;u++)
                            {
                                int left=a+u*along,right=b+u*along,mid=left+step;
                                if(ring[(i+u)%n]!=left || ring[(i+s-u)%n]!=right ||
                                   ((m[left]|m[mid]|m[right])&(Home|Water))!=0 || mid==core)
                                {safe=false;break;}
                            }
                            if(!safe || ring[(i+cells+1)%n]!=seam+cells*along)continue;
                            back.Clear();back.Add(a);back.Add(seam);
                            for(int j=s;j<n;j++)back.Add(ring[(i+j)%n]);
                            ring.Clear();ring.AddRange(back);
                            Array.Clear(used,0,Count);foreach(int v in ring)used[v]=true;
                            changed=merged=true;break;
                        }
                    }
                    if(!merged)break;
                }
                return changed;
            }
            bool Portals(int core)
            {
                Array.Clear(used,0,Count);
                int n=ring.Count;
                foreach(int k in ring)used[k]=true;
                for(int i=0;i<4;i++){scores[i]=int.MinValue;portals[i]=-1;}
                int turns=0,channels=0;
                for(int j=0;j<n;j++)
                {
                    int k=ring[j],step=ring[(j+1)%n]-k,prior=ring[(j+n-1)%n];
                    doorScores[j]=int.MinValue;
                    int adj=0;
                    foreach(int z in Steps)if(used[k+z])adj++;
                    if(adj!=2)return false;
                    if((m[k]&Water)!=0)
                    {
                        if((m[prior]&Water)==0 && ++channels>4)return false;
                        continue;
                    }
                    if(k-prior!=step){turns++;continue;}
                    bool shortLeft=ring[(j+n-2)%n]!=k-2*step,shortRight=ring[(j+2)%n]!=k+2*step;
                    if(shortLeft && shortRight)continue;
                    int dir=Face(step),outward=Steps[dir];
                    if((k%W-core%W)*DX[dir]+(k/W-core/W)*DY[dir]<1)continue;
                    if(((m[k-step]|m[k+step])&Water)!=0 || !shortLeft && (m[k-2*step]&Water)!=0 || !shortRight && (m[k+2*step]&Water)!=0)continue;
                    if(((m[k-step]|m[k]|m[k+step])&Core)!=0)continue;
                    bool clear=true;int score=0;
                    for(int a=-2;a<=2;a++)
                    {
                        int v=k+a*outward;
                        if(!CitadelStreets.Dry(m[v]) || a!=0 && used[v]){clear=false;break;}
                        if((m[v]&Road)!=0)score+=35;
                        if((m[v]&Hearth)!=0)score-=5;
                        if(CitadelStreets.Dry(m[v+step]))score++;
                        if(CitadelStreets.Dry(m[v-step]))score++;
                    }
                    if(!clear)continue;
                    for(int sign=-1;sign<=1;sign+=2)
                    {
                        int run=(sign<0?shortLeft:shortRight)?1:2;
                        while(run<6 && ring[(j+n+sign*(run+1))%n]==k+sign*(run+1)*step)run++;
                        score+=run<2?-55:4*run;
                        for(int a=3;a>=2;a--)
                        {
                            if(a>=run)continue;
                            int foot=k+sign*a*step;
                            bool stair=!used[foot-outward] && !used[foot-2*outward] && !used[foot-3*outward] &&
                                CitadelStreets.Dry(m[foot-outward]) && CitadelStreets.Dry(m[foot-2*outward]) &&
                                CitadelStreets.Dry(m[foot-3*outward]);
                            if(stair){score+=18+a;break;}
                        }
                    }
                    score-=2*Math.Abs((dir&1)==0?k%W-core%W:k/W-core/W);
                    doorScores[j]=score;
                    if(score>scores[dir]){scores[dir]=score;portals[dir]=k;}
                }
                return channels!=1 && turns>=4 && Array.IndexOf(portals,-1)<0 && ConnectedPortals(core);
            }
            CitadelPlan FindAround(int x,int y,int core,int district)
            {
                if(exterior[core])return null;
                int min=core/W+2,max=W-4;
                for(int mode=0;mode<(core==Centre?4:3);mode++)
                {
                    int radius=core!=Centre?(mode==0?11:mode==1?15:7):mode==0?district:mode==1?district+4:mode==2?9:6;
                    Cost(core,radius,mode<2 && core==Centre?34:15);
                    int tries=0;
                    for(int j=0;j<2*(max-min+radius+1);j++)
                    {
                        int h=core/W+radius+(j%2==0?j/2:-(j+1)/2);
                        if(h<min || h>max)continue;
                        int k=h*W+core%W;
                        if(price[k]>=Invalid || price[k+1]>=Invalid)continue;
                        if(++tries>(core==Centre?5:3))break;
                        if(!Wind(k,core,mode%2==0?50:126) || !Portals(core))continue;
                        var p=Materialize(x,y,core);
                        if(p==null && TrimReturn(core) && Portals(core))p=Materialize(x,y,core);
                        if(p==null)continue;
                        return p;
                    }
                }
                return null;
            }
            internal CitadelPlan FindBelt(int x,int y)
            {
                if(homes<2 || shell!=null)return null;
                for(int k=0;k<Count;k++)
                {
                    if((m[k]&Bridge)==0)continue;
                    if((m[k]&Road)!=0){fixedDeck=true;continue;}
                    // Reconsider the provisional, unbuilt bridge from the
                    // fast pass. Established road bridges remain untouched.
                    m[k]&=unchecked((byte)~(Bridge|Walk));bias[k]=22;
                }
                Banks();TrimBranches();RejectOpenGround();
                var first=FindAround(x,y,Centre,Math.Min(16,7+(int)Math.Sqrt(homes)*2));
                if(first!=null)return first;
                // The mean of several neighborhoods can lie in a bay or
                // outside city limits. Try a few distinct populated quarters.
                int count=0;
                for(int d=0;d<anchors.Length;d++)
                {
                    int best=int.MinValue,core=-1;
                    for(int k=9*W;k<Count-9*W;k++)
                    {
                        if(exterior[k] || (m[k]&Home)==0 || k%W<9 || k%W>39 || Dist(Centre,k)<3)continue;
                        bool distinct=true;
                        for(int j=0;j<count;j++)if(Dist(anchors[j],k)<6){distinct=false;break;}
                        if(!distinct)continue;
                        int value=-Dist(Centre,k)*2;
                        for(int row=-8;row<=8;row++)for(int col=-8;col<=8;col++)
                        {
                            int v=k+col+row*W;
                            if((m[v]&Home)!=0)value+=14;
                            if((m[v]&Road)!=0)value++;
                            if(bias[v]>=Invalid && (row==8 || row==-8 || col==8 || col==-8))value--;
                        }
                        if(value>best){best=value;core=k;}
                    }
                    if(core<0)break;
                    anchors[count++]=core;
                    var p=FindAround(x,y,core,10);
                    if(p!=null)return p;
                }
                return null;
            }
        }
    }
}
