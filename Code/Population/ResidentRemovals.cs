using System;
using System.Reflection;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    // A pure removal preserves the slot order of the desktop runtime's
    // HashSet. Observe its mutation counter and the list's own counter in
    // addition to the manager version. On an unknown runtime, a new entry,
    // bulk changes or a public list edit, let checkLists rebuild normally.
    internal sealed class ResidentRemovals<T> where T:class
    {
        const BindingFlags fields=BindingFlags.Instance|BindingFlags.NonPublic;
        static readonly FieldInfo setVersion=typeof(HashSet<T>).GetField("_version",fields);
        static readonly FieldInfo listVersion=typeof(List<T>).GetField("_version",fields);
        static readonly int step=RemovalIncrement();
        readonly T[] removed=new T[2];
        readonly int[] slots=new int[2];
        HashSet<T> original;
        List<T> order;
        int changes, at, stamp, revision;

        static int RemovalIncrement()
        {
            if(setVersion?.FieldType!=typeof(int) || listVersion?.FieldType!=typeof(int))return -1;
            try
            {
                var test=new HashSet<T> { null };
                var list=new List<T>();
                int initial=(int)listVersion.GetValue(list);
                list.Add(null);
                if((int)listVersion.GetValue(list)==initial)return -1;
                int before=(int)setVersion.GetValue(test);
                test.Remove(null);
                int delta=(int)setVersion.GetValue(test)-before;
                return delta==0 || delta==1 ? delta : -1;
            }
            catch(Exception) { return -1; }
        }

        internal void Clear()
        {
            removed[0]=removed[1]=null;
            changes=0;
            original=null;
            order=null;
        }

        // Remember only after the native list has been rebuilt or our own
        // previous change has committed at that very same synchronization point.
        internal void Remember(List<T> list,HashSet<T> set,int version)
        {
            Clear();
            if(step<0 || set.Count!=list.Count || set.Comparer!=EqualityComparer<T>.Default) return;
            original=set;
            order=list;
            at=version;
            stamp=(int)setVersion.GetValue(set);
            revision=(int)listVersion.GetValue(list);
        }

        internal void Removed(T item)
        {
            if(original==null)return;
            if(changes==removed.Length || item==null) {Clear(); return;}
            removed[changes++]=item;
        }

        internal bool TryApply(List<T> list,HashSet<T> set,int version)
        {
            if(changes==0 || !ReferenceEquals(list,order) || !ReferenceEquals(original,set) ||
                list.Count-set.Count!=changes || version!=unchecked(at+changes) ||
                (int)setVersion.GetValue(set)!=unchecked(stamp+changes*step) ||
                (int)listVersion.GetValue(list)!=revision)return false;

            for(int n=0;n<changes;n++)
            {
                var item=removed[n];
                if(set.Contains(item)) return false;
                int i=0;
                while(i<list.Count && !ReferenceEquals(list[i],item))i++;
                if(i==list.Count || n>0 && i==slots[0])return false;
                slots[n]=i;
            }
            if(changes==2)list.RemoveAt(Math.Max(slots[0],slots[1]));
            list.RemoveAt(changes==2 ? Math.Min(slots[0],slots[1]) : slots[0]);
            return true;
        }
    }
}
