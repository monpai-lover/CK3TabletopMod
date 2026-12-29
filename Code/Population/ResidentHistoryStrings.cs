using System;
using System.Collections.Generic;
namespace CK3TabletopMod
{
    internal static class ResidentHistoryStrings
    {
        internal static Dictionary<string,string> Capture(Dictionary<string,string> strings)
        {
            if(strings==null || strings.Count<64 || !strings.ContainsKey("ck3_lives_2") &&
                !strings.ContainsKey("ck3_events_2") && !strings.ContainsKey("ck3_pedigree_1"))return null;
            // Preserve the enumerator order even when the source has free
            // slots. Neither the live table nor its comparer is transferred.
            // All keys and values are strings, so no character copy is needed.
            var frozen=new Dictionary<string,string>(strings.Count,StringComparer.Ordinal);
            foreach(var row in strings)frozen.Add(row.Key,row.Value);
            return frozen;
        }
    }
}
