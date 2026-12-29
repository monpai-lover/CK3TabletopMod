using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    // Temporary membership while reading the save. The first pass has
    // already found the inclusive bounds. Avoid a second hash table with
    // millions of entries for dense maps, including near Int64.MaxValue.
    internal sealed class ResidentLoadIds
    {
        readonly long first;
        readonly uint[] bits;
        readonly HashSet<long> sparse;

        internal ResidentLoadIds(int count,long low,long high)
        {
            first=low;
            ulong span=unchecked((ulong)(high-low));
            if(high>=low && span<(ulong)count*8 && span<int.MaxValue)
                bits=new uint[1+((int)span>>5)];
            else
                sparse=new HashSet<long>(count);
        }

        internal bool Add(long id)
        {
            if(sparse!=null)return sparse.Add(id);
            int offset=(int)(id-first);
            ref uint word=ref bits[offset>>5];
            uint mask=1U<<(offset&31);
            if((word&mask)!=0)return false;
            word|=mask;
            return true;
        }

        internal bool Contains(long id)
        {
            if(sparse!=null)return sparse.Contains(id);
            ulong offset=unchecked((ulong)(id-first));
            return (offset>>5)<(ulong)bits.Length &&
                (bits[(int)offset>>5]&(1U<<((int)offset&31)))!=0;
        }
    }

    // Densely allocated WorldBox IDs need one entry per slot. Do not
    // size storage from an untrusted maximum ID alone. Use a dictionary for
    // sparse worlds and for later admissions outside the original range.
    internal sealed class ResidentIndex<T> 
    {
        readonly long first;
        readonly T[] slots;
        readonly uint[] occupied;
        readonly Dictionary<long,T> extra;
        internal int Count { get; private set; }
        internal int Capacity { get { return slots.Length; } }

        internal ResidentIndex(int count=0, long low=0, long high=-1)
        {
            int room = Math.Min(count/16,8192);
            long span = high>=low && low>=0 ? high-low : long.MaxValue;
            first = low;
            if (count>=1024 && span<2L*count && span<int.MaxValue-room)
            {
                slots = new T[(int)span+1+room];
                occupied = new uint[1+(slots.Length-1)/32];
                extra = new Dictionary<long,T>();
            }
            else
            {
                slots = Array.Empty<T>();
                extra = new Dictionary<long,T>(count);
            }
        }

        bool Used(int i) { return (occupied[i>>5] & (1U<<(i&31)))!=0; }

        internal void Add(long id,T value)
        {
            if (EqualityComparer<T>.Default.Equals(value,default(T))) throw new ArgumentNullException(nameof(value));
            ulong i = unchecked((ulong)(id-first));
            if (i < (ulong)slots.Length)
            {
                if (Used((int)i)) throw new ArgumentException("Duplicate resident ID",nameof(id));
                slots[(int)i] = value;
                occupied[(int)i>>5] |= 1U<<((int)i&31);
            }
            else extra.Add(id,value);
            Count++;
        }

        internal bool Remove(long id)
        {
            ulong i = unchecked((ulong)(id-first));
            if (i < (ulong)slots.Length)
            {
                if (!Used((int)i)) return false;
                slots[(int)i] = default(T);
                occupied[(int)i>>5] &= ~(1U<<((int)i&31));
            }
            else if (!extra.Remove(id)) return false;
            Count--;
            return true;
        }

        // Only the presence of an ID is needed to validate marriages. The
        // writer may run several seconds behind subsequent deaths or births.
        // Never leave it a live slot, actor, town or resizable dictionary.
        internal sealed class Presence
        {
            readonly long first;
            readonly int count;
            readonly uint[] bits;
            readonly HashSet<long> outside;

            internal Presence(ResidentIndex<T> source,HashSet<long> active)
            {
                first=source.first;
                count=source.slots.Length;
                bits=(uint[])source.occupied.Clone();
                outside=new HashSet<long>(source.extra.Keys);
                foreach(long id in active)
                {
                    ulong i=unchecked((ulong)(id-first));
                    if(i<(ulong)count)bits[(int)i>>5] |= 1U<<((int)i&31);
                    else outside.Add(id);
                }
            }

            internal bool Contains(long id)
            {
                ulong i=unchecked((ulong)(id-first));
                return i<(ulong)count ? (bits[(int)i>>5]&(1U<<((int)i&31)))!=0 :
                    outside.Contains(id);
            }
        }

        internal Presence Freeze(HashSet<long> active)
        {
            if(occupied==null || extra.Count>32768 || active.Count>32768)return null;
            return new Presence(this,active);
        }

        internal bool ContainsKey(long id)
        {
            ulong i = unchecked((ulong)(id-first));
            return i < (ulong)slots.Length ? Used((int)i) : extra.ContainsKey(id);
        }

        internal bool TryGetValue(long id, out T value)
        {
            ulong i = unchecked((ulong)(id-first));
            if (i >= (ulong)slots.Length) return extra.TryGetValue(id,out value);
            value = slots[(int)i];
            return Used((int)i);
        }

        internal T this[long id]
        {
            get
            {
                if (TryGetValue(id,out var value)) return value;
                throw new KeyNotFoundException();
            }
        }

        // Validation walks this independently of the ordered city register.
        internal IEnumerable<T> Values
        {
            get
            {
                for (int i=0; i<slots.Length; i++) if (Used(i)) yield return slots[i];
                foreach (var value in extra.Values) yield return value;
            }
        }
    }
}
