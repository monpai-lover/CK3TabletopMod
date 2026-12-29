using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    // One index per SavedMap, in the exact order the native RLE encoder
    // encounters labels. A literal ':' inside a mod-defined ID is valid.
    internal sealed class ResidentPalette
    {
        const int MaxPairs = 4096;
        readonly List<string> ids;
        readonly Dictionary<string,int> indexes = new Dictionary<string,int>(StringComparer.Ordinal);
        readonly Dictionary<string,Dictionary<string,string>> pairs =
            new Dictionary<string,Dictionary<string,string>>(StringComparer.Ordinal);
        int missing = -1;
        string lastBase, lastTop, lastValue;
        internal int Created { get; private set; }

        internal ResidentPalette(List<string> target)
        {
            if (target.Count != 0) throw new ArgumentException("Expected empty tile palette");
            ids = target;
        }

        // Local to one stripe of this save. Mod assets may reuse a
        // numeric index or supply null and compound labels. Use the index
        // only as a hint, and check the exact source strings on every hit.
        struct Lookup
        {
            internal string Base, Top;
            internal int Slot;
            internal bool Overlay;
        }
        Lookup[] cache;
        internal int Hits { get; private set; }

        internal int Resolve(int key,string bottom,bool overlay,string top)
        {
            if (cache==null) cache=new Lookup[256];
            ref var entry=ref cache[key & 255];
            if (entry.Slot!=0 && ReferenceEquals(bottom,entry.Base) && overlay==entry.Overlay &&
                (!overlay || ReferenceEquals(top,entry.Top)))
            {
                Hits++;
                return entry.Slot-1;
            }
            int index=ID(overlay ? Pair(bottom,top) : bottom);
            entry=new Lookup { Base=bottom, Top=top, Overlay=overlay, Slot=index+1 };
            return index;
        }

        internal string Pair(string bottom,string top)
        {
            bottom = bottom ?? string.Empty;
            top = top ?? string.Empty;
            if (bottom == lastBase && top == lastTop) return lastValue;
            if (!pairs.TryGetValue(bottom,out var row))
            {
                if (Created == MaxPairs) return bottom+":"+top;
                pairs.Add(bottom,row = new Dictionary<string,string>(StringComparer.Ordinal));
            }
            if (!row.TryGetValue(top,out string value))
            {
                value = bottom+":"+top;
                if (Created < MaxPairs) { row.Add(top,value); Created++; }
            }
            lastBase = bottom;
            lastTop = top;
            return lastValue = value;
        }

        internal int ID(string label)
        {
            if (label == null)
            {
                if (missing == -1) { missing = ids.Count; ids.Add(null); }
                return missing;
            }
            if (indexes.TryGetValue(label,out var id)) return id;
            id = ids.Count;
            ids.Add(label);
            indexes.Add(label,id);
            return id;
        }
    }
}
