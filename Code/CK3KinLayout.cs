using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    // Pure layout in card widths. The root is always (0,0). Reused ancestors
    // have one card with all the known connections. The shortest chosen path
    // owns their position even when the graph is not a tree.
    internal sealed class CK3KinLayout
    {
        // At a wide zoom use the height of each generation independently of
        // its width. The nearest peer bounds a label, so the lower generations
        // can keep names while dense rows switch to clickable markers.
        internal sealed class Overview
        {
            internal sealed class Mark
            {
                internal long Id;
                internal float X,Y,W,H;
            }
            internal readonly Dictionary<long,Mark> Marks=new Dictionary<long,Mark>();
            internal readonly List<Connection> Links;
            internal readonly bool Compressed;
            internal Overview(CK3KinLayout layout,long root,long focus,long mate,List<long> children,float width,float height)
            {
                var order=new List<Mark>();
                float left=0,right=0,top=0;
                void Add(long id,float x,float y)
                {
                    var p=new Mark{Id=id,X=x,Y=y};
                    Marks.Add(id,p);
                    order.Add(p);
                    left=Math.Min(x,left);
                    right=Math.Max(x,right);
                    top=Math.Min(y,top);
                }
                // A graph above the budget consists of the protected direct
                // path alone. Draw its entire span, with evenly spaced stops
                // instead of thousands of overlapping GameObjects.
                Compressed=layout.Nodes.Count>220 && layout.Nodes.Count==layout.Path.Count;
                int stride=Compressed?(int)Math.Ceiling(layout.Nodes.Count*12.0/(height-85)):1;
                foreach(var p in layout.Nodes.Values)
                {
                    if(Compressed && p.Id!=root && p.Id!=focus &&
                        (p.Row%stride!=0 || -p.Row<2*stride || p.Row-layout.Nodes[focus].Row<stride))continue;
                    Add(p.Id,(float)p.X,p.Row);
                }
                if(mate>=0)Add(mate,1,0);
                for(int i=0;i<children.Count;i++)Add(children[i],i-(children.Count-1)*.5f,1);
                order.Sort((a,b)=>a.Y==b.Y?a.X.CompareTo(b.X):a.Y.CompareTo(b.Y));
                Links=Compressed?new List<Connection>():layout.Lines;
                float dx=Math.Min(182,(width-28)/(right-left+1)),cx=(left+right)*.5f;
                float bottom=children.Count==0?0:1;
                float dy=Math.Min(100,(height-28)/(bottom-top+1)),cy=(top+bottom)*.5f;
                // A partner and the subject's own children share neither the
                // crowded ancestor row nor its width constraint.
                float step=Math.Min(182,(width-28)/Math.Max(1,children.Count));
                foreach(var p in order)
                    p.X=width*.5f+(p.Y>=0?(p.Y==0?(p.Id==root?0:182):p.X*step):(p.X-cx)*dx);
                for(int i=0;i<order.Count;i++)
                {
                    var p=order[i];
                    float x=p.X;
                    float gap=2*Math.Min(x-7,width-7-x);
                    if(i>0 && order[i-1].Y==p.Y)gap=Math.Min(gap,p.X-order[i-1].X);
                    if(i+1<order.Count && order[i+1].Y==p.Y)gap=Math.Min(gap,order[i+1].X-p.X);
                    p.W=Math.Min(152,gap*.83f);
                    p.H=Math.Min(42,dy*.62f);
                    if(Compressed)
                    {
                        if((p.Y<0 || p.Id==root) && i>0)Links.Add(new Connection{Parent=order[i-1].Id,Child=p.Id,Active=true});
                        p.H=p.Y>=0?22:8;
                    }
                }
                foreach(var p in order)
                {
                    p.Y=Compressed ? (p.Y>0?height-21:height-56+(height-85)*p.Y/-top) : height*.5f+(p.Y-cy)*dy;
                    if(p.W<61 || p.H<22)
                    {
                        p.W=Math.Min(p.W,Math.Min(p.H*1.35f,22));
                        p.H=Math.Min(p.H,p.W*1.13f);
                    }
                }
            }
            // In a wide family the two outside branches can be too close
            // for a side caption. Use the empty margin above the first row.
            internal bool TryHeader(long id,float width,float w,float h,out float x,out float y)
            {
                x=y=0;
                if(width<w+8 || !Marks.TryGetValue(id,out var m))return false;
                x=Math.Max(4,Math.Min(width-4-w,m.X-w*.5f));
                y=m.Y-m.H*.5f-4-h;
                if(y<4 || m.X<=x || m.X>=x+w)return false;
                foreach(var n in Marks.Values)
                {
                    if(n.Y<m.Y)return false;
                    if(n.X+n.W*.5f>x-3 && n.X-n.W*.5f<x+w+3 && n.Y-n.H*.5f<y+h+3)return false;
                }
                return true;
            }
            internal struct PathLabel
            {
                internal long Id;
                internal int Depth;
                internal float X,Y,W,H,AnchorY;
            }
            // A long direct path has only one person in each row. Make the
            // unused space on either side into a sparse, clickable index.
            // Keep the exact generation even if the tiny mark is decimated.
            internal List<PathLabel> PathLabels(CK3KinLayout layout,long famous,long nearby,float width,float height)
            {
                const float w=252,h=33,arm=52;
                var result=new List<PathLabel>();
                if(!Compressed || width<2*(w+arm+8) || height<210)return result;
                float center=width*.5f;
                int depth=layout.Path.Count-1;
                bool left=true;
                void Add(long id,bool key)
                {
                    if(id<0 || !layout.Path.Contains(id) || !layout.Nodes.TryGetValue(id,out var p) || p.Row>=0)return;
                    float anchor=height-56+(height-85)*p.Row/depth;
                    float y=Math.Min(anchor,height-104)-h*.5f;
                    foreach(var earlier in result)
                        if(earlier.Id==id || (!key && Math.Abs(earlier.Y-y)<27))return;
                    for(int pass=0;pass<2;pass++)
                    {
                        bool side=pass==0?left:!left;
                        float x=side?center-arm-w:center+arm;
                        bool space=true;
                        foreach(var earlier in result)
                            if(earlier.X==x && Math.Abs(earlier.Y-y)<h+8){space=false;break;}
                        if(!space)continue;
                        result.Add(new PathLabel{Id=id,Depth=-p.Row,X=x,Y=y,W=w,H=h,AnchorY=anchor});
                        left=!side;
                        break;
                    }
                }
                long end=-1;
                var sorted=new List<Mark>(Marks.Values);
                sorted.Sort((a,b)=>a.Y.CompareTo(b.Y));
                if(sorted.Count!=0)end=sorted[0].Id;
                Add(end,true);
                Add(nearby,true);
                Add(famous,true);
                foreach(var p in sorted)Add(p.Id,false);
                return result;
            }

            internal long Nearest(float x,float y)
            {
                long id=-1;
                float best=float.MaxValue;
                foreach(var p in Marks.Values)
                {
                    float dx=x-p.X,dy=y-p.Y;
                    float d=dx*dx+dy*dy;
                    if(d<best){id=p.Id;best=d;}
                }
                return id;
            }
        }

        // Distances are in unscaled tree units from the current viewport
        // center. Include a whole cell past the card edge to prepare for a
        // drag. A jump can cross any number of cells in a single event.
        internal static bool ShowCard(double dx,double dy,double scale,bool path)
        {
            return path || Math.Abs(dx*scale)<=432+(84+186)*scale &&
                Math.Abs(dy*scale)<=268+(43+125)*scale;
        }

        internal sealed class Place
        {
            internal long Id;
            internal int Row;
            internal double X,LocalX;
            internal int Span=1;
            internal long A=-1,B=-1;
            internal bool OnPath;
        }
        internal struct Connection
        {
            internal long Child,Parent;
            internal bool Active;
        }
        internal readonly Dictionary<long,Place> Nodes=new Dictionary<long,Place>();
        internal readonly List<Connection> Lines=new List<Connection>();
        internal readonly HashSet<long> Path;
        internal CK3KinLayout(CK3Pedigree family,long selected,int budget)
        {
            var pick=family.Path(selected);
            Path=new HashSet<long>(pick);
            var wanted=new HashSet<long>(family.FocusSet(selected,budget));
            if(!wanted.Contains(family.Self))return;
            var ordered=new List<Place>();
            var root=new Place{Id=family.Self,OnPath=true};
            Nodes.Add(root.Id,root);
            ordered.Add(root);
            var preferred=new Dictionary<long,long>();
            for(int i=1;i<pick.Count;i++)preferred.Add(pick[i],pick[i-1]);
            for(int i=0;i<ordered.Count;i++)
            {
                var node=ordered[i];
                for(int k=0;k<2;k++)
                {
                    long parent=family.Parent(node.Id,k==1);
                    if(parent<0 || !wanted.Contains(parent))continue;
                    bool chosen=preferred.TryGetValue(parent,out long child);
                    bool active=chosen && node.Id==child;
                    Lines.Add(new Connection{Child=node.Id,Parent=parent,Active=active});
                    if(Nodes.ContainsKey(parent) || chosen && !active)continue;
                    var p=new Place{Id=parent,Row=node.Row-1,OnPath=active};
                    Nodes.Add(parent,p);
                    ordered.Add(p);
                    if(k==0)node.A=parent;
                    else node.B=parent;
                }
            }
            for(int i=ordered.Count-1;i>=0;i--)
            {
                var t=ordered[i];
                int a=t.A<0?0:Nodes[t.A].Span;
                int b=t.B<0?0:Nodes[t.B].Span;
                t.Span=Math.Max(1,a+b);
            }
            foreach(var node in ordered)
            {
                if(node.A>=0)Nodes[node.A].X=node.X-(node.Span-Nodes[node.A].Span)*.5;
                if(node.B>=0)Nodes[node.B].X=node.X+(node.Span-Nodes[node.B].Span)*.5;
            }
            PlaceLocalRows(ordered);
        }

        // Whole-tree coordinates reserve the full width of every ancestor's
        // branch. Using those coordinates at reading scale pushes the parents
        // outside the viewport. Keep a second, row-ordered layout for the
        // cards. The overview continues to use the full branch spans.
        internal bool Folded {get;private set;}
        void PlaceLocalRows(List<Place> ordered)
        {
            if(ordered[0].Span<=4)
            {
                foreach(var p in ordered)p.LocalX=p.X;
                return;
            }
            Folded=true;
            int first=0;
            var row=new List<Place>();
            Place previous=null;
            while(first<ordered.Count)
            {
                int depth=ordered[first].Row;
                row.Clear();
                do row.Add(ordered[first++]);
                while(first<ordered.Count && ordered[first].Row==depth);
                row.Sort((a,b)=>a.X.CompareTo(b.X));

                // Allow the first two generations a complete pair of slots
                // on each side. Deeper rows follow the selected branch.
                double step=depth==-1?2:1.06;
                double pivot=(row.Count-1)*.5,origin=0;
                if(depth<-2 && previous!=null)
                {
                    int at=-1,last=-1;
                    for(int i=0;i<row.Count;i++)
                    {
                        if(previous.A!=row[i].Id && previous.B!=row[i].Id)continue;
                        if(at<0)at=i;
                        last=i;
                    }
                    if(at>=0)
                    {
                        pivot=(at+last)*.5;
                        origin=Math.Max(-.8,Math.Min(.8,previous.LocalX));
                    }
                }
                previous=null;
                foreach(var p in row)
                {
                    p.LocalX=origin-pivot*step;
                    pivot--;
                    if(p.OnPath)previous=p;
                    else if((p.A>=0 || p.B>=0) && (previous==null ||
                        !previous.OnPath && Math.Abs(p.LocalX)<Math.Abs(previous.LocalX)))previous=p;
                }
            }
        }
    }
}
