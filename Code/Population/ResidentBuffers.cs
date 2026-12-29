namespace CK3TabletopMod
{
    // Concrete HashSet enumerators stay on the stack. Native preparation
    // will still refresh the list and invalidate the fast array as usual.
    internal static class ResidentBuffers
    {
        // Fold pending-set application and list refresh into one visit.
        // A clean container never needs to be written to. Check the actual
        // queues too so an unflagged addition cannot disappear.
        internal static void Prepare<T>(ObjectContainer<T> set)
        {
            if (set._dirty_container || set._to_add.Count!=0 || set._to_remove.Count!=0)
            {
                set._dirty_container=true;
                Apply(set);
            }
            if (set._dirty_list) set.checkSimpleListDirty();
        }

        internal static void Apply<T>(ObjectContainer<T> set)
        {
            if (!set._dirty_container) return;
            var current = set._hashSet;
            var add = set._to_add;
            if (add.Count != 0)
            {
                if (current.Count == 0)
                {
                    set._to_add = current;
                    current = set._hashSet = add;
                }
                else
                {
                    foreach (var item in add) current.Add(item);
                    add.Clear();
                }
                set._dirty_array = set._dirty_list = true;
            }
            var remove = set._to_remove;
            if (remove.Count != 0)
            {
                if (current.Count != 0)
                    foreach (var item in remove) current.Remove(item);
                remove.Clear();
                set._dirty_array = set._dirty_list = true;
            }
            set._dirty_container = false;
        }
    }
}
