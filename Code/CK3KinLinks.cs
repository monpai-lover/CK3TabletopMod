using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    // Append-only reverse links. Positive entries store a first child + 1.
    // Negative entries address small groups of three, in insertion order.
    // Large families and wide IDs retain the original long-width list.
    // No live game objects, array sized to max ID, or per-frame rebuilds.
    internal sealed class KinLinks
    {
        const int Shift=10, Size=1<<Shift, Mask=Size-1, Wide=int.MinValue, Limit=24;
        struct Trio
        {
            internal int A,B,C,Next;
        }

        sealed class More
        {
            internal readonly List<long> All;
            HashSet<long> seen;
            internal More(IReadOnlyList<long> current,long child)
            {
                All=new List<long>(current.Count+1);
                for(int i=0;i<current.Count;i++)All.Add(current[i]);
                All.Add(child);
            }
            internal void Add(long child)
            {
                if(All.Count<Limit)
                {
                    if(!All.Contains(child))All.Add(child);
                    return;
                }
                if(seen==null)seen=new HashSet<long>(All);
                if(seen.Add(child))All.Add(child);
            }
        }

        readonly KinIndex rows=new KinIndex();
        readonly List<Trio[]> pages=new List<Trio[]>();
        readonly Dictionary<long,More> extra=new Dictionary<long,More>();
        int used;

        ref Trio Entry(int address)
        {
            int i=address-1;
            return ref pages[i>>Shift][i&Mask];
        }
        int Append(int first,int second=0)
        {
            if((used&Mask)==0)pages.Add(new Trio[Size]);
            int key=++used;
            Entry(key)=new Trio{A=first,B=second};
            return key;
        }

        internal bool HasChildren(long parent){return rows.Get(parent)!=0;}

        internal IReadOnlyList<long> Children(long parent)
        {
            int head=rows.Get(parent);
            if(head==0)return Array.Empty<long>();
            if(head>0)return new long[]{head-1};
            if(head==Wide)return extra[parent].All;
            int n=0;
            for(int i=-head;i!=0;)
            {
                ref var r=ref Entry(i);
                n+=r.B==0?1:r.C==0?2:3;
                i=r.Next;
            }
            var result=new long[n];
            int at=0;
            for(int i=-head;i!=0;)
            {
                ref var r=ref Entry(i);
                result[at++]=r.A-1;
                if(r.B!=0)result[at++]=r.B-1;
                if(r.C!=0)result[at++]=r.C-1;
                i=r.Next;
            }
            return result;
        }

        internal void Link(long child,long a,long b)
        {
            if(child<0)return;
            Connect(child,a);
            if(a!=b)Connect(child,b);
        }
        void Expand(long parent,long child)
        {
            extra.Add(parent,new More(Children(parent),child));
            rows.Put(parent,Wide);
        }
        void Connect(long child,long parent)
        {
            if(parent<0 || parent==child)return;
            int head=rows.Get(parent);
            if(head==Wide){extra[parent].Add(child);return;}
            if(child>=int.MaxValue){Expand(parent,child);return;}
            int id=1+(int)child;
            if(head==0){rows.Put(parent,id);return;}
            if(head>0)
            {
                if(head!=id)rows.Put(parent,-Append(head,id));
                return;
            }
            int group=0;
            for(int i=-head;i!=0;)
            {
                ref var row=ref Entry(i);
                if(row.A==id || row.B==id || row.C==id)return;
                if(row.B==0){row.B=id;return;}
                if(row.C==0){row.C=id;return;}
                group++;
                if(row.Next!=0){i=row.Next;continue;}
                if(group>=Limit/3)Expand(parent,child);
                else row.Next=Append(id);
                return;
            }
        }
    }
}
