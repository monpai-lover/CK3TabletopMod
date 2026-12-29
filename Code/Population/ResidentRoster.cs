using System.Collections.Generic;

namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        // The loader retains this same list until after lastGC. Releasing
        // surplus reference slots here lets the game's own load-time GC
        // reclaim that large array without requesting another collection.
        internal static void KeepNative(List<ActorData> list,int count)
        {
            list.RemoveRange(count,list.Count-count);
            if(list.Capacity>=131072 && count<=list.Capacity/4)list.Capacity=count;
        }

        // Review() uses the city's entire native roster. Reserve the same
        // positions at load time, instead of assigning the whole target again
        // on top of the protected households. Always retain at least one
        // ordinary volunteer where possible. A spouse can exceed the target.
        internal static void CompleteRoster(List<ActorData> list, Dictionary<long,int> sizes,
            HashSet<long> keep, int total)
        {
            var free = new Dictionary<long,int>(sizes.Count);
            foreach (var pair in sizes)
                free.Add(pair.Key,pair.Value <= 12 ? pair.Value :
                    pair.Key < 0 ? ScoutLimit/2 : Target(pair.Value,total,sizes.Count));

            foreach (var a in list)
            {
                if (a.cityID < 0 || !keep.Contains(a.id) || a.health <= 0 || a.died_time > 0) continue;
                if (free.TryGetValue(a.cityID,out int places) && places > 1)
                    free[a.cityID] = places-1;
            }
            var partners = new HashSet<long>();
            foreach (var a in list)
            {
                if (keep.Contains(a.id) || !free.TryGetValue(a.cityID,out int places) || places <= 0) continue;
                keep.Add(a.id);
                free[a.cityID] = places-1;
                if (a.lover >= 0) partners.Add(a.lover);
            }
            keep.UnionWith(partners);
        }
    }
}
