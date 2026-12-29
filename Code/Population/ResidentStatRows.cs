using System;
using System.Runtime.CompilerServices;

namespace CK3TabletopMod
{
    // Scratch storage lives only across the native recalculation of one
    // actor. A stat cannot be reassigned to a different owner, ID or slot.
    // No changes to the game's merge, normalization, or multiplier code.
    internal static class ResidentStatRows
    {
        sealed class Scratch
        {
            internal readonly BaseStatsContainer[] Items=new BaseStatsContainer[256];
            internal BaseStats Owner;
            internal int Count,Next;
        }
        [ThreadStatic] static Scratch frame;
        static readonly ConditionalWeakTable<BaseStats,object> observed =
            new ConditionalWeakTable<BaseStats,object>();
        static readonly object marker=new object();
        static readonly ConditionalWeakTable<BaseStats,object>.CreateValueCallback mark = _=>marker;

        // Code using a public container getter can retain an old result.
        // Never recycle that owner's entries, including on future ticks.
        internal static void Publish(BaseStats stats)
        {
            if (stats==null) return;
            observed.GetValue(stats,mark);
            if (frame?.Owner==stats) Finish();
        }

        internal static void Reset(BaseStats stats,bool enabled)
        {
            Finish();
            if (enabled && stats._stats_list.Count>0 && stats._stats_list.Count<=256 &&
                !observed.TryGetValue(stats,out _))
            {
                if (frame==null) frame=new Scratch();
                frame.Owner=stats;
                frame.Count=stats._stats_list.Count;
                stats._stats_list.CopyTo(frame.Items);
            }
            stats.clear();
        }

        internal static BaseStatsContainer Create(BaseStats stats,string key)
        {
            var source=frame;
            if (source!=null && source.Owner==stats && source.Next<source.Count)
            {
                var entry=source.Items[source.Next++];
                if (entry!=null && entry.GetType()==typeof(BaseStatsContainer) && entry.id==key)
                    return entry;
            }
            return new BaseStatsContainer();
        }

        internal static void Finish()
        {
            var source=frame;
            if (source==null || source.Count==0) return;
            Array.Clear(source.Items,0,source.Count);
            source.Owner=null;
            source.Count=source.Next=0;
        }
    }
}
