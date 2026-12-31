using System;

namespace CK3TabletopMod
{
    // Only explicit player choices are persisted. Shape, membership and the
    // route are derived from the current army every time the world is loaded.
    internal enum BattleStance : byte { Auto, Line, Pincer, Screen }
    internal enum BattleShape : byte { Column, Line, Pincer, Screen }

    // Accepted map orders only. Store values instead of retaining the army's
    // actors or terrain objects after the player moves on to a different unit.
    internal readonly struct BattlePost
    {
        internal readonly long Unit;
        internal readonly int X,Y;
        internal readonly bool Bow;
        internal BattlePost(long unit,int x,int y,bool bow)
        { Unit=unit; X=x; Y=y; Bow=bow; }

        // -1 inactive, 0 still following the accepted path, 1 in place.
        internal int Check(bool tasked,bool here,bool following,bool changed)
        {
            if(!tasked || changed)return -1;
            return here?1:following?0:-1;
        }

        // Screen-space north, then clockwise. Compare to tan(22.5°)
        // to select the nearest of the eight available headings.
        internal static int Direction(float dx,float dy)
        {
            float x=Math.Abs(dx), y=Math.Abs(dy);
            if(x<=y*.41421356f)return dy<0?4:0;
            if(y<x*.41421356f)return dx>0?2:6;
            return dx>0?(dy>0?1:3):(dy>0?7:5);
        }

        // Cell sizes are in pixels. The close view needs only a short
        // underline at the displayed foot, not a second marker a tile away.
        internal static float Underfoot(float cell)
        {
            return cell>0 ? Math.Max(2f,Math.Min(5f,cell*.12f)) : 0f;
        }

        internal static float Detail(float cell)
        {
            if(!(cell>15f))return 0;
            return cell>=36f?1f:(cell-15f)/21f;
        }

        internal static int Size(float cell)
        {
            if(!(cell>=12f && cell<4096f))return 0;
            return Math.Min(27,(int)(cell*.67f));
        }
    }

    // The army roster may be reordered during a march. Look up accepted
    // positions by actor ID, while retaining command order for rendering.
    // Only a player rally with followers needs this index.
    internal sealed class BattleStations
    {
        readonly System.Collections.Generic.List<BattlePost> ordered;
        readonly System.Collections.Generic.Dictionary<long,int> index;

        internal BattleStations(int capacity)
        {
            ordered=new System.Collections.Generic.List<BattlePost>(capacity);
            index=new System.Collections.Generic.Dictionary<long,int>(capacity);
        }

        internal int Count => ordered.Count;
        public System.Collections.Generic.List<BattlePost>.Enumerator GetEnumerator() => ordered.GetEnumerator();
        internal BattlePost this[int i] => ordered[i];

        internal void Clear()
        {
            ordered.Clear();
            index.Clear();
        }

        internal void Add(BattlePost post)
        {
            if(index.TryGetValue(post.Unit,out int old))ordered[old]=post;
            else
            {
                index.Add(post.Unit,ordered.Count);
                ordered.Add(post);
            }
        }

        internal bool At(long unit,int x,int y)
        {
            if(!index.TryGetValue(unit,out int i))return false;
            var p=ordered[i];
            return p.X==x && p.Y==y;
        }
    }

    // A station is fixed for the duration of a manual order. Reserve its
    // projected space even before a late archer reaches it, so that army
    // buttons do not bob as each new row of soldiers arrives.
    internal readonly struct BattleClearance
    {
        readonly float left,top,right,bottom;
        internal BattleClearance(float x,float y,float cell)
        {
            float radius=Math.Max(10f,cell*.72f);
            left=x-radius;right=x+radius;
            top=y-Math.Max(18f,cell*1.82f);
            bottom=y+Math.Max(11f,cell*.41f);
        }

        internal bool Overlaps(float x,float y,float width,float height)
        {
            return x<right && x+width>left && y<bottom && y+height>top;
        }

        // Widen the occupied horizontal span on a single screen row.
        internal void Extend(ref float lo,ref float hi,float y,float height)
        {
            if(y>=bottom || y+height<=top)return;
            lo=Math.Min(left,lo);
            hi=Math.Max(right,hi);
        }

        internal static int Row(int pass)
        {
            return (pass&1)!=0?-(pass+1)/2:pass/2;
        }
    }

    // One small rendezvous window per explicit order. All members
    // share a single observation of the group's remaining routes.
    internal struct BattleAssembly
    {
        internal const double Limit=36;
        double next,until;

        internal bool Review(double age)
        {
            return age>=next && age<Limit;
        }

        internal bool Hold(double age,bool incoming)
        {
            if(!(age>=0 && age<Limit))return false;
            if(age>=next)
            {
                next=age+.45;
                if(incoming)until=age+2.6;
            }
            return age<until;
        }
    }

    internal readonly struct BattleRanks
    {
        internal readonly BattleShape Shape;
        internal readonly int Dx, Dy;
        readonly int melee, bows, files, frontRows, rearRows;

        internal static BattleStance Preference(int code,long issuedBy,long owner)
        {
            return owner>0 && owner==issuedBy && code>0 && code<=(int)BattleStance.Screen
                ? (BattleStance)code : BattleStance.Auto;
        }

        // Close combat can redirect an individual without replacing
        // the standing order of the captain and the rest of the column.
        internal static BattleShape Standard(BattleShape rally,BattleShape action,bool assembling)
        {
            return assembling?rally:action;
        }

        internal static BattleShape Choose(BattleStance stance,int close,int ranged,bool deploy,bool wide)
        {
            if(!wide || (!deploy && stance==BattleStance.Auto))return BattleShape.Column;
            if(stance==BattleStance.Line)return BattleShape.Line;
            if(stance==BattleStance.Pincer)return close>=7 ? BattleShape.Pincer : BattleShape.Line;
            if(stance==BattleStance.Screen)return ranged>0 ? BattleShape.Screen : BattleShape.Line;
            if(ranged>=2 && ranged*3>=close+ranged)return BattleShape.Screen;
            return close>=10 ? BattleShape.Pincer : BattleShape.Line;
        }

        // Use a discrete basis rather than rounding individual offsets after
        // rotation. Even on diagonals, distinct files always have distinct posts.
        internal static void Face(int x,int y,out int dx,out int dy)
        {
            dx=Math.Abs(x)*2<Math.Abs(y)?0:Math.Sign(x);
            dy=Math.Abs(y)*2<Math.Abs(x)?0:Math.Sign(y);
            if(dx==0 && dy==0)dy=1;
        }

        internal BattleRanks(BattleShape shape,int close,int ranged,int dx,int dy)
        {
            Shape=shape;
            Dx=dx; Dy=dy;
            melee=close; bows=ranged;
            int total=close+ranged;
            files=shape==BattleShape.Column ? (total>27?5:3) :
                total>=45 ? 11 : total>=21 ? 9 : total>=7 ? 7 : 5;
            frontRows=(close+files-1)/files;
            rearRows=(ranged+files-1)/files;
        }

        static int File(int column)
        {
            return (column&1)==0 ? column/2 : -(column+1)/2;
        }

        // Front rank numbers are distinct from archer rank numbers. Spare
        // posts start behind ALL primary ranks. Large armies keep their own
        // route for overflow instead of wrapping onto a smaller unit's post.
        internal bool Seat(bool ranged,int rank,int alternate,out int x,out int y)
        {
            x=y=0;
            if(rank<0 || rank>=(ranged?bows:melee) || (uint)alternate>1u)return false;
            int across=File(rank%files);
            int row=rank/files;
            int forward;
            if(alternate!=0)
            {
                forward=-(frontRows+rearRows+3+row+(ranged?frontRows:0));
            }
            else if(ranged)
            {
                forward=-(frontRows+row+(Shape==BattleShape.Column?1:2));
            }
            else if(Shape==BattleShape.Column)
            {
                forward=-1-row;
            }
            else
            {
                // Pin the centre and advance both wings, or fold the ends
                // back to cover the missile line. Reserve (0,0) for the flag.
                int edge=Math.Abs(across);
                int sweep=Shape==BattleShape.Pincer ? Math.Min(2,edge/2) :
                    Shape==BattleShape.Screen && edge>=files/2 ? -1 : 0;
                forward=1+sweep-row;
                if(across==0 && forward<=0)forward--;
            }
            x=Dx*forward-Dy*across;
            y=Dy*forward+Dx*across;
            return Math.Abs(x)<=10 && Math.Abs(y)<=10;
        }

        // Input and output are offsets from the existing hostile target.
        // Only the lateral files of the pincer peel away. Keep melee inside
        // one cardinal tile so vanilla's two-tile moving-target calibration
        // still works. Bow users stop on the near side of their actual range.
        internal bool Approach(bool ranged,int rank,int x,int y,float reach,out int u,out int v)
        {
            u=v=0;
            if(!(reach>1.05f && reach<=50f) || rank<0 || rank>=(ranged?bows:melee))return false;
            int distance=x*x+y*y;
            if(distance<=reach*reach || distance>2500)return false;
            int file=File(rank%files);
            if(!ranged)
            {
                if(Shape!=BattleShape.Pincer || Math.Abs(file)<2 || distance<9)return false;
                int side=Math.Sign(file);
                u=-Dy*side;
                v=Dx*side;
                if(u!=0 && v!=0)
                {
                    if(u*x>=v*y)v=0;
                    else u=0;
                }
                return u*x+v*y>=0;
            }
            if(reach<4f)return false;
            double back=Math.Min(8.0,reach*(Shape==BattleShape.Screen ? .82 : .70));
            double lateral=Math.Sign(file)*Math.Min(2,Math.Abs(file));
            double scale=1.0/Math.Sqrt(distance);
            u=(int)Math.Round((x*back-y*lateral)*scale);
            v=(int)Math.Round((y*back+x*lateral)*scale);
            int post=u*u+v*v;
            int travel=(x-u)*(x-u)+(y-v)*(y-v);
            return post>=9 && post<reach*reach && travel>0 && travel<distance;
        }
    }
}
