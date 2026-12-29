using System.Collections.Generic;

namespace CK3TabletopMod
{
    // This index answers only the toolbar's yes/no question. The ownership
    // graph, save data and list in the actual window remain native.
    internal static class ResidentFavorites
    {
        static readonly HashSet<Item> marked = new HashSet<Item>();
        static int at;
        static bool initialized;
        internal static int Scans { get; private set; }

        internal static void Clear()
        {
            initialized = false;
            Scans = at = 0;
            marked.Clear();
        }

        internal static void Invalidate() { initialized = false; }

        internal static void Changed(Item item)
        {
            if (!initialized || item == null) return;
            if (item.data != null && item.isFavorite()) marked.Add(item);
            else marked.Remove(item);
        }

        internal static void Removed(Item item) { if (initialized) marked.Remove(item); }

        internal static bool Any(ItemManager items)
        {
            if (!initialized)
            {
                Scans++;
                marked.Clear();
                foreach (var it in items._hashset)
                    if (it.data != null && it.isFavorite()) marked.Add(it);
                at = 0;
                initialized = true;
            }
            if (marked.Count == 0) return false;
            // An external mod can also change an item without the API.
            foreach (var it in marked)
                if (it.data != null && it.isFavorite() && items._hashset.Contains(it)) return true;
            marked.Clear();
            return false;
        }

        // Reconcile direct writes in approximately 96 ticks. This list is
        // refreshed by the game. Entries pending disposal can still be in it,
        // so membership is checked before accepting a new positive result.
        internal static int Step(ItemManager items)
        {
            if (!initialized || marked.Count != 0) return 0;
            var list = items.list;
            int n = list.Count;
            if (at >= n) at = 0;
            int amount = System.Math.Min(4096,1+n/96);
            int start = at, end = System.Math.Min(n,start+amount);
            while (at < end)
            {
                var item = list[at++];
                if (item != null && item.data != null && item.isFavorite() && items._hashset.Contains(item))
                {
                    marked.Add(item);
                    break;
                }
            }
            return at-start;
        }
    }
}
