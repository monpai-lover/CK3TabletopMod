using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    // Built once during load and extended on births, deaths and readmission.
    // Most parents need no child list or backing array. Only expand a small
    // household when the UI asks for it. The index holds no game objects.
    internal sealed class KinLinks
    {
        struct Row
        {
            internal long First,Second,Third;
        }

        sealed class More
        {
            internal readonly List<long> All;
            HashSet<long> seen;
            internal More(Row row,long fourth)
            {
                All=new List<long>(4){row.First,row.Second,row.Third,fourth};
            }
            internal void Add(long child)
            {
                if(All.Count<24)
                {
                    if(!All.Contains(child))All.Add(child);
                    return;
                }
                if(seen==null)seen=new HashSet<long>(All);
                if(seen.Add(child))All.Add(child);
            }
        }

        readonly Dictionary<long,Row> rows=new Dictionary<long,Row>();
        readonly Dictionary<long,More> extra=new Dictionary<long,More>();

        internal bool HasChildren(long parent)
        {
            return rows.Count!=0 && rows.ContainsKey(parent);
        }
        internal IReadOnlyList<long> Children(long parent)
        {
            if(!rows.TryGetValue(parent,out var row))return Array.Empty<long>();
            if(row.Second<0)return new[]{row.First};
            if(row.Third<0)return new[]{row.First,row.Second};
            if(extra.TryGetValue(parent,out var more))return more.All;
            return new[]{row.First,row.Second,row.Third};
        }

        internal void Link(long child,long a,long b)
        {
            if(child<0)return;
            Connect(child,a);
            if(a!=b)Connect(child,b);
        }

        void Connect(long child,long parent)
        {
            if(parent<0 || parent==child)return;
            if(!rows.TryGetValue(parent,out var row))
            {
                rows.Add(parent,new Row{First=child,Second=-1,Third=-1});
                return;
            }
            if(child==row.First || child==row.Second || child==row.Third)return;
            if(row.Second<0)row.Second=child;
            else if(row.Third<0)row.Third=child;
            else
            {
                if(extra.TryGetValue(parent,out var more))more.Add(child);
                else extra.Add(parent,new More(row,child));
                return;
            }
            rows[parent]=row;
        }
    }
}
