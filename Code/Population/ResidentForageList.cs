using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    // A list can change before a second search. A short history by
    // chunk avoids allocating a position table for the one-off reads.
    internal struct ResidentForageDemand
    {
        object list;
        int version;
        byte reads;

        internal bool Repeated(object candidate,int stamp)
        {
            if(!ReferenceEquals(list,candidate) || version!=stamp)
            {
                list=candidate;
                version=stamp;
                reads=1;
                return false;
            }
            if(reads<8)reads++;
            return reads==8;
        }
    }

    // Collect only stable slot numbers. Changes to ripeness, health, claims
    // and island connectivity must take effect at the instant of selection.
    internal sealed class ResidentForageList
    {
        object source;
        int revision;
        readonly List<int> fruits = new List<int>();
        readonly List<int> plants = new List<int>();

        internal void Reset()
        {
            source = null;
            fruits.Clear();
            plants.Clear();
        }

        internal void Stamp(object list,int version)
        {
            source = list;
            revision = version;
        }

        internal bool Matches(object list,int version)
        {
            return source != null && ReferenceEquals(source,list) && revision == version;
        }

        internal void Add(int kind,int slot)
        {
            (kind == 1 ? fruits : plants).Add(slot);
        }

        internal Cursor Read(int kind,int start)
        {
            return new Cursor(kind == 1 ? fruits : plants,start);
        }

        internal struct Cursor
        {
            readonly List<int> slots;
            int position,left;

            internal Cursor(List<int> list,int start)
            {
                slots = list;
                left = list.Count;
                // Find the first matching slot at or past the native draw.
                int lo = 0,hi = left;
                while (lo < hi)
                {
                    int mid = (lo + hi) >> 1;
                    if (list[mid] < start) lo = mid + 1;
                    else hi = mid;
                }
                position = lo;
            }

            internal int Next()
            {
                if (left <= 0) return -1;
                left--;
                if (position == slots.Count) position = 0;
                return slots[position++];
            }
        }
    }
}
