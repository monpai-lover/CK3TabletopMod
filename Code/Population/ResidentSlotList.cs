using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    // The desktop game's HashSet enumerates live slots in ascending order.
    // Keep just the indices of an already synchronized list. Record bounded
    // edits, then validate the whole batch before touching the public list.
    // No private collection field is written. Never change the native set.
    internal sealed class ResidentSlotList<T> where T:class
    {
        struct Edit
        {
            internal T Before,After;
            internal int Slot,Position;
        }
        readonly Func<HashSet<T>,T,int> locate;
        readonly Func<HashSet<T>,int> stamp,limit;
        readonly Func<List<T>,int> revision;
        readonly List<int> slots=new List<int>();
        readonly Edit[] pending=new Edit[64];
        HashSet<T> original;
        List<T> order;
        int used,mutations,delta,version,listVersion;

        internal ResidentSlotList(Func<HashSet<T>,T,int> find,Func<HashSet<T>,int> changed,
            Func<List<T>,int> listChanged,Func<HashSet<T>,int> length)
        {
            locate=find;
            stamp=changed;
            revision=listChanged;
            limit=length;
        }

        void Forget()
        {
            Array.Clear(pending,0,used);
            delta=used=mutations=0;
        }

        internal void Clear()
        {
            original=null;
            order=null;
            slots.Clear();
            Forget();
        }

        // Called only immediately after checkLists. Reject changed iteration
        // order, null elements, custom equality or an unexpected slot layout.
        internal bool Remember(List<T> list,HashSet<T> source)
        {
            Clear();
            if(list.Count!=source.Count || list.Count==0 || source.Comparer!=EqualityComparer<T>.Default)return false;
            version=stamp(source);
            listVersion=revision(list);
            int n=limit(source),last=-1;
            if(n<source.Count || n>4194304)return false;
            if(slots.Capacity<source.Count)slots.Capacity=source.Count+64;
            for(int i=0;i<list.Count;i++)
            {
                var item=list[i];
                if(item==null)return false;
                int k=locate(source,item);
                if(k<=last || k>=n)return false;
                slots.Add(k);
                last=k;
            }
            if(stamp(source)!=version || revision(list)!=listVersion)return false;
            original=source;
            order=list;
            return true;
        }

        internal void Added(HashSet<T> source,T item){Record(source,item,true);}
        internal void Removing(HashSet<T> source,T item){Record(source,item,false);}

        void Record(HashSet<T> source,T item,bool insert)
        {
            if(original==null)return;
            // Additions are observed after insertion and removals immediately
            // before removal. A nested callback or an unobserved edit must
            // invalidate the batch even when the final count is unchanged.
            if(!ReferenceEquals(original,source) || item==null || mutations>=pending.Length ||
                stamp(source)!=unchecked(version+mutations+(insert?1:0)) ||
                source.Count!=slots.Count+delta+(insert?1:0))
            {Clear();return;}
            int slot=locate(source,item);
            if(slot<0){Clear();return;}
            int i=used;
            while(i>0 && pending[i-1].Slot>slot)i--;
            var before=insert?null:item;
            var after=insert?item:null;
            if(i>0 && pending[i-1].Slot==slot)
            {
                if(!ReferenceEquals(pending[i-1].After,before)){Clear();return;}
                pending[i-1].After=after;
            }
            else
            {
                if(i<used)Array.Copy(pending,i,pending,i+1,used-i);
                pending[i]=new Edit {Slot=slot,Before=before,After=after};
                used++;
            }
            delta+=insert?1:-1;
            mutations++;
        }

        internal bool TryApply(List<T> list,HashSet<T> source)
        {
            if(used==0 || !ReferenceEquals(order,list) || !ReferenceEquals(original,source) ||
                list.Count!=slots.Count || list.Count+delta!=source.Count || source.Count==0 ||
                stamp(source)!=unchecked(version+mutations) || revision(list)!=listVersion)return false;
            int n=limit(source);
            if(n<source.Count || n>4194304)return false;
            for(int i=0;i<used;i++)
            {
                ref var e=ref pending[i];
                int pos=slots.BinarySearch(e.Slot);
                if(e.Before==null ? pos>=0 : pos<0 || !ReferenceEquals(list[pos],e.Before))return false;
                if(e.After!=null && (e.Slot>=n || locate(source,e.After)!=e.Slot))return false;
                e.Position=pos<0?~pos:pos;
            }
            // Descending positions leave every lower insertion/removal point
            // valid. Reusing a vacated slot only replaces one reference.
            bool touched=false;
            for(int i=used-1;i>=0;i--)
            {
                ref var e=ref pending[i];
                int at=e.Position;
                if(e.Before==null)
                {
                    if(e.After==null)continue;
                    slots.Insert(at,e.Slot);
                    list.Insert(at,e.After);
                }
                else if(e.After==null)
                {
                    list.RemoveAt(at);
                    slots.RemoveAt(at);
                }
                else list[at]=e.After;
                touched=true;
            }
            if(!touched)list[0]=list[0]; // Invalidate existing enumerators as checkLists does.
            version=stamp(source);
            listVersion=revision(list);
            Forget();
            return true;
        }
    }
}
