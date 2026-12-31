using System;
using System.Collections.Generic;
namespace CK3TabletopMod
{
    internal static class ResidentHistoryStrings
    {
        // Owned by one invocation of the periodic map capture on the game
        // thread. Only the detached result of Merge may reach the writer.
        internal sealed class Pending
        {
            object owner;
            Dictionary<string,string> live;
            List<KeyValuePair<string,object>> delta;
            bool consumed;
            internal bool Changed { get { return delta!=null; } }

            internal bool Begin(object stats,Dictionary<string,string> current)
            {
                if(consumed || owner!=null || stats==null || current==null ||
                    current.GetType()!=typeof(Dictionary<string,string>) ||
                    !ReferenceEquals(current.Comparer,StringComparer.Ordinal) &&
                    !ReferenceEquals(current.Comparer,EqualityComparer<string>.Default))return false;
                owner=stats;
                live=current;
                return true;
            }

            internal void Put(string key,object value)
            {
                if(consumed || owner==null || string.IsNullOrEmpty(key) ||
                    !(value is byte[]) && !(value is string))
                    throw new InvalidOperationException("Invalid history snapshot");
                if(delta==null)delta=new List<KeyValuePair<string,object>>();
                delta.Add(new KeyValuePair<string,object>(key,value));
            }

            internal Dictionary<string,object> Merge(object stats,Dictionary<string,string> current)
            {
                if(consumed || delta==null || !ReferenceEquals(stats,owner) || !ReferenceEquals(current,live))
                    throw new InvalidOperationException("Mismatched history snapshot");
                var table=new Dictionary<string,object>(checked(current.Count+delta.Count),StringComparer.Ordinal);
                foreach(var pair in current)table.Add(pair.Key,pair.Value);
                foreach(var pair in delta)table[pair.Key]=pair.Value;
                consumed=true;
                owner=null;
                live=null;
                return table;
            }

            internal void Verify()
            {
                if(Changed && !consumed)throw new InvalidOperationException("Missing history snapshot");
            }
        }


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
