using System.Collections.Generic;

namespace CK3TabletopMod
{
    // Run the original classification in native order on every pass. Avoid
    // clearing/rebuilding stable prefixes (two managed writes per live actor).
    internal static class ResidentMetaLists
    {
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        static void Put(List<Actor> list, Actor item, ref int cursor)
        {
            int slot = cursor++;
            if (slot == list.Count) list.Add(item);
            else if (!ReferenceEquals(list[slot],item)) list[slot] = item;
        }

        static void Trim(List<Actor> list, int size)
        {
            if (list.Count > size) list.RemoveRange(size,list.Count-size);
        }

        internal static void Refresh(ActorManager manager)
        {
            var source = manager.getSimpleList();
            var alive = manager.units_only_alive;
            var wild = manager.units_only_wild;
            var civ = manager.units_only_civ;
            var dying = manager.units_only_dying;
            int live = 0, animals = 0, people = 0, dead = 0;
            for (int i=0; i<source.Count; i++)
            {
                var a = source[i];
                if (a.isAlive())
                {
                    if (a.kingdom.wild) Put(wild,a,ref animals);
                    else Put(civ,a,ref people);
                    Put(alive,a,ref live);
                }
                else Put(dying,a,ref dead);
            }
            Trim(wild,animals);
            Trim(civ,people);
            Trim(alive,live);
            Trim(dying,dead);
            manager.have_dying_units = dead!=0;
        }
    }
}
