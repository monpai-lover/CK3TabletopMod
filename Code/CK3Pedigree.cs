using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    // Immutable values only. A query never owns a live actor, a page in the
    // population register, a Unity component or a reference to an old world.
    internal sealed class LineagePerson
    {
        internal const int King=1, Lord=2, Chief=16, Noble=64;
        internal readonly long Id, First, Second;
        internal readonly bool Founder;
        internal readonly int Renown, Offices, Kills;
        internal readonly string Ethnicity, House;

        internal LineagePerson(long id,long first,long second,string eth,string house,int fame,int roles,int kills,int generation=1)
        {
            Id=id; First=first; Second=second;
            // Only WorldBox's explicit first generation, with both original
            // parent slots empty, can supply its own ancestry. A lookup failure,
            // broken link, cycle or query budget never creates a founder.
            Founder=generation==1 && first==-1 && second==-1;
            Ethnicity=string.IsNullOrEmpty(eth)?null:eth;
            House=string.IsNullOrEmpty(house)?null:house;
            Renown=Math.Max(0,fame); Offices=roles; Kills=Math.Max(0,kills);
        }

        internal int Rank
        {
            get
            {
                if((Offices&King)!=0)return 4;
                if((Offices&Lord)!=0)return 3;
                if((Offices&Chief)!=0)return 2;
                return (Offices&Noble)!=0 ? 1 : 0;
            }
        }
    }

    internal sealed class LineageShare
    {
        internal readonly string Source;
        internal long Witness;
        internal double Fraction;
        internal double LargestPart;

        internal LineageShare(string key) { Source=key; Witness=-1; }
    }

    // Keep the unknown fraction present on every page. Other known sources
    // occupy a separate sector. Never rescale one page to a new denominator.
    internal readonly struct LineagePage
    {
        internal const int Rows=6;
        internal readonly int Pages,Count,Unknown;
        internal readonly double Others;
        readonly int start,knownHere;
        internal LineagePage(List<LineageShare> values,int page)
        {
            Unknown=values.FindIndex(s=>s.Source==null);
            int pinned=Unknown<0?0:1;
            int room=Rows-pinned;
            int known=values.Count-pinned;
            Pages=Math.Max(1,(known+room-1)/room);
            start=Math.Max(0,Math.Min(page,Pages-1))*room;
            knownHere=Math.Min(known-start,room);
            Count=knownHere+pinned;
            double hidden=0;
            // Sum small values directly. Subtraction from 1 loses tiny branches.
            if(Pages>1)
                for(int i=0,k=0;i<values.Count;i++)
                {
                    if(i==Unknown)continue;
                    if(k<start || k>=start+knownHere)hidden+=values[i].Fraction;
                    k++;
                }
            Others=hidden;
        }
        internal int Index(int row)
        {
            if((uint)row>=(uint)Count)throw new ArgumentOutOfRangeException(nameof(row));
            if(row==knownHere)return Unknown;
            int i=start+row;
            return Unknown>=0 && i>=Unknown ? i+1 : i;
        }
    }

    internal sealed class CK3Pedigree
    {
        internal readonly long Self;
        internal readonly Dictionary<long,LineagePerson> People=new Dictionary<long,LineagePerson>();
        internal readonly Dictionary<long,int> Depth=new Dictionary<long,int>();
        internal readonly List<LineageShare> Ethnicities=new List<LineageShare>();
        internal readonly List<LineageShare> Houses=new List<LineageShare>();
        internal long Famous=-1, Nearby=-1;
        internal int BadLinks, Missing, TopCount;
        internal bool Partial;
        readonly Dictionary<long,long> towardSelf=new Dictionary<long,long>();
        readonly List<long> order=new List<long>();

        sealed class Branch
        {
            internal long A=-1,B=-1;
            internal byte Visit;
            internal double Weight;
        }

        readonly Dictionary<long,Branch> links=new Dictionary<long,Branch>();
        CK3Pedigree(long root) { Self=root; }

        internal static CK3Pedigree Read(long root,Func<long,LineagePerson> query,int limit=32768)
        {
            if(query==null || limit<1 || root<0)throw new ArgumentException("Invalid lineage query");
            var report=new CK3Pedigree(root);
            report.Collect(query,limit);
            if(report.People.Count!=0)report.Measure();
            return report;
        }

        // Breadth first gives recent generations priority at the safety limit.
        // A repeated ancestor is looked up once. A missing ID is also cached.
        void Collect(Func<long,LineagePerson> query,int limit)
        {
            var absent=new HashSet<long>();
            var visit=new List<long>();
            long Resolve(long id)
            {
                if(id<0 || absent.Contains(id))return -1;
                if(People.ContainsKey(id))return id;
                if(People.Count>=limit){ Partial=true;return -1; }
                var record=query(id);
                if(record==null || record.Id!=id)
                {
                    absent.Add(id); Missing++;
                    return -1;
                }
                People.Add(id,record);
                links.Add(id,new Branch());
                visit.Add(id);
                return id;
            }
            Resolve(Self);
            for(int i=0;i<visit.Count;i++)
            {
                long id=visit[i];
                var p=People[id];
                var here=links[id];
                here.A=Resolve(p.First);
                if(p.First>=0 && p.First==p.Second)BadLinks++;
                else here.B=Resolve(p.Second);
            }
        }

        // Iterative depth first post-order. Cut only the edges that close
        // cycles. Keep all independent maternal and paternal paths to a
        // shared ancestor, including paths that have different lengths.
        void Measure()
        {
            var stack=new Stack<long>();
            var post=new List<long>(People.Count);
            stack.Push(Self);
            while(stack.Count>0)
            {
                long id=stack.Peek();
                var b=links[id];
                if(b.Visit>=2)
                {
                    b.Visit=3;
                    post.Add(id);
                    stack.Pop();
                    continue;
                }
                bool first=b.Visit++==0;
                long target=first?b.A:b.B;
                if(target<0)continue;
                int mark=links[target].Visit;
                if(mark==0)stack.Push(target);
                else if(mark!=3)
                {
                    if(first)b.A=-1; else b.B=-1;
                    BadLinks++;
                }
            }
            order.Add(Self);
            Depth.Add(Self,0);
            for(int i=0;i<order.Count;i++)
            {
                long id=order[i];
                var b=links[id];
                Link(id,b.A); Link(id,b.B);
                if(id==Self)continue;
                var p=People[id];
                // An ordinary family may have a recorded score of zero on
                // both sides. Keep its shortcut usable and identify ties.
                if(Famous<0 || p.Renown>People[Famous].Renown)TopCount=1;
                else if(p.Renown==People[Famous].Renown)TopCount++;
                if(Beats(id,Famous))Famous=id;
                if(p.Rank>0 && (Nearby<0 || Depth[id]<Depth[Nearby] ||
                    Depth[id]==Depth[Nearby] && Beats(id,Nearby)))Nearby=id;
            }
            links[Self].Weight=1;
            var nations=new Dictionary<string,LineageShare>(StringComparer.Ordinal);
            var houses=new Dictionary<string,LineageShare>(StringComparer.Ordinal);
            void Add(long target,double weight)
            {
                if(target>=0)links[target].Weight+=weight;
                else
                {
                    Accumulate(nations,null,weight,-1);
                    Accumulate(houses,null,weight,-1);
                }
            }
            for(int i=post.Count-1;i>=0;i--)
            {
                long id=post[i];
                var p=People[id];
                var b=links[id];
                if(p.Founder)
                {
                    Accumulate(nations,p.Ethnicity,b.Weight,id);
                    Accumulate(houses,p.House,b.Weight,id);
                }
                else
                {
                    Add(b.A,b.Weight*.5);
                    Add(b.B,b.Weight*.5);
                }
            }
            Ethnicities.AddRange(nations.Values);
            Houses.AddRange(houses.Values);
            Ethnicities.Sort(Compare);
            Houses.Sort(Compare);
        }

        static void Accumulate(Dictionary<string,LineageShare> totals,string key,double part,long witness)
        {
            if(part<=0)return;
            string bucket=key??string.Empty;
            if(!totals.TryGetValue(bucket,out var share))
                totals.Add(bucket,share=new LineageShare(key));
            share.Fraction+=part;
            if(key!=null && (part>share.LargestPart || part==share.LargestPart && witness<share.Witness))
            {
                share.Witness=witness;
                share.LargestPart=part;
            }
        }

        static int Compare(LineageShare a,LineageShare b)
        {
            int v=b.Fraction.CompareTo(a.Fraction);
            return v!=0 ? v : string.CompareOrdinal(a.Source,b.Source);
        }

        void Link(long child,long parent)
        {
            if(parent<0 || Depth.ContainsKey(parent))return;
            Depth.Add(parent,Depth[child]+1);
            towardSelf.Add(parent,child);
            order.Add(parent);
        }

        bool Beats(long id,long other)
        {
            if(other<0)return true;
            var a=People[id];
            var b=People[other];
            if(a.Renown!=b.Renown)return a.Renown>b.Renown;
            if(a.Rank!=b.Rank)return a.Rank>b.Rank;
            if(a.Kills!=b.Kills)return a.Kills>b.Kills;
            if(Depth[id]!=Depth[other])return Depth[id]<Depth[other];
            return id<other;
        }

        internal long Parent(long id,bool second)
        {
            if(!links.TryGetValue(id,out var b))return -1;
            return second ? b.B : b.A;
        }

        internal List<long> Path(long target)
        {
            var path=new List<long>();
            if(!Depth.ContainsKey(target))return path;
            for(;;)
            {
                path.Add(target);
                if(target==Self)break;
                target=towardSelf[target];
            }
            path.Reverse();
            return path;
        }

        // Protect the target and every link to the subject BEFORE spending
        // the normal display budget. Very long chains use a scrolling view.
        internal List<long> FocusSet(long target,int budget)
        {
            var result=Path(target);
            if(result.Count==0 && Depth.ContainsKey(Self))result.Add(Self);
            var seen=new HashSet<long>(result);
            // Keep both shortcut branches in the overview whenever the
            // complete route fits. The current selection always takes priority.
            void Include(long id)
            {
                if(id<0 || !Depth.TryGetValue(id,out int depth) || depth>=budget || seen.Contains(id))return;
                var path=Path(id);
                int need=0;
                foreach(long ancestor in path)if(!seen.Contains(ancestor))need++;
                if(need+result.Count>budget)return;
                foreach(long ancestor in path)if(seen.Add(ancestor))result.Add(ancestor);
            }
            Include(Famous);
            Include(Nearby);
            for(int i=result.Count-1;i>=0 && result.Count<budget;i--)
            {
                var b=links[result[i]];
                if(b.A>=0 && seen.Add(b.A))result.Add(b.A);
                if(result.Count<budget && b.B>=0 && seen.Add(b.B))result.Add(b.B);
            }
            for(int i=0;i<order.Count && result.Count<budget;i++)
                if(seen.Add(order[i]))result.Add(order[i]);
            return result;
        }
    }
}
