using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    internal sealed partial class ResidentSection
    {
        // The native actors have many small dictionaries. Capture just the
        // ordered pairs in each worker's private page. A single writer fills
        // its own dictionaries immediately before serializing each actor.
        internal sealed class ActorPage
        {
            internal const int Size=128;

            struct Span
            {
                internal int Start, Count;
            }

            struct Column<T>
            {
                KeyValuePair<string,T>[] pairs;
                int next;

                internal Span Store(CustomDataContainer<T> source)
                {
                    if(source==null)return new Span{ Count=-1 };
                    var values=source.dict;
                    int n=values.Count;
                    var row=new Span { Start=next, Count=n };
                    if(n==0)return row;
                    if(pairs==null || next+n>pairs.Length)
                    {
                        int room=pairs==null ? Size*Math.Min(n,8) : pairs.Length*2;
                        Array.Resize(ref pairs,Math.Max(next+n,room));
                    }
                    // The exact type and comparer are checked by PlainActor.
                    // CopyTo skips deleted slots in dictionary iteration order.
                    ((ICollection<KeyValuePair<string,T>>)values).CopyTo(pairs,next);
                    next+=n;
                    return row;
                }

                internal CustomDataContainer<T> Read(Span row,CustomDataContainer<T> scratch)
                {
                    if(row.Count<0)return null;
                    var map=scratch.dict;
                    map.Clear();
                    for(int i=row.Start,end=i+row.Count;i<end;i++)
                    {
                        var pair=pairs[i];
                        map.Add(pair.Key,pair.Value);
                    }
                    return scratch;
                }
            }

            struct Row
            {
                internal bool Stored;
                internal Span Numbers, Ids, Fractions, Switches, Labels;
            }

            Row[] rows;
            Column<int> numbers;
            Column<long> ids;
            Column<float> fractions;
            Column<bool> switches;
            Column<string> labels;

            // Each index is assigned once by the worker that owns this page.
            // Null results and exceptional rows still follow the original path.
            internal ActorData Store(int index, ActorData a)
            {
                if(!PlainActor(a))return null;
                var i=a.custom_data_int;
                var l=a.custom_data_long;
                var f=a.custom_data_float;
                var b=a.custom_data_bool;
                var s=a.custom_data_string;
                if(i==null && l==null && f==null && b==null && s==null ||
                   i?.dict.Count>64 || l?.dict.Count>64 || f?.dict.Count>64 || b?.dict.Count>64 || s?.dict.Count>64)
                    return DetachedActor(a,false);
                var copyRow=DetachedActor(a,false,true);
                if(copyRow==null)return null;
                if(rows==null)rows=new Row[Size];
                if(rows[index].Stored)throw new InvalidOperationException("Duplicate frozen actor");
                rows[index]=new Row {
                    Numbers=numbers.Store(i), Ids=ids.Store(l), Fractions=fractions.Store(f),
                    Switches=switches.Store(b), Labels=labels.Store(s), Stored=true
                };
                return copyRow;
            }

            // The scratch containers come from the owner, before any write.
            // Do not rent or dispose Unity pools on the serializer thread.
            internal bool Fill(int index,ActorData data,ResidentWorld.Notes.Scratch scratch)
            {
                if(rows==null || !rows[index].Stored)return false;
                var row=rows[index];
                data.custom_data_int=numbers.Read(row.Numbers,scratch.Integers);
                data.custom_data_long=ids.Read(row.Ids,scratch.Ids);
                data.custom_data_float=fractions.Read(row.Fractions,scratch.Fractions);
                data.custom_data_bool=switches.Read(row.Switches,scratch.Toggles);
                data.custom_data_string=labels.Read(row.Labels,scratch.Labels);
                return true;
            }

            internal static void Clear(ActorData a)
            {
                a.custom_data_int=null;
                a.custom_data_long=null;
                a.custom_data_float=null;
                a.custom_data_bool=null;
                a.custom_data_string=null;
            }
        }
    }
}
