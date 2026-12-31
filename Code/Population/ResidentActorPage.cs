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
                    return StoreValues(source?.dict);
                }

                internal Span StoreValues(Dictionary<string,T> values)
                {
                    if(values==null)return new Span{ Count=-1 };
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
                    ReadValues(row,scratch.dict);
                    return scratch;
                }

                internal Dictionary<string,T> ReadValues(Span row,Dictionary<string,T> map)
                {
                    if(row.Count<0)return null;
                    map.Clear();
                    for(int i=row.Start,end=i+row.Count;i<end;i++)
                    {
                        var pair=pairs[i];
                        map.Add(pair.Key,pair.Value);
                    }
                    return map;
                }
            }

            // Histories and equipment are copied as values. Each worker owns
            // exactly one page until join. Lists for JSON.NET are created on
            // the writer and reused for successive rows of that page.
            struct Values<T>
            {
                T[] items;
                int next;

                internal Span Store(List<T> source)
                {
                    if(source==null)return new Span { Count=-1 };
                    int n=source.Count;
                    var range=new Span { Start=next,Count=n };
                    if(n==0)return range;
                    if(items==null || items.Length<next+n)
                        Array.Resize(ref items,Math.Max(next+n,items==null ? Size : items.Length*2));
                    source.CopyTo(items,next);
                    next+=n;
                    return range;
                }

                internal List<T> Read(Span range,List<T> scratch)
                {
                    if(range.Count<0)return null;
                    scratch.Clear();
                    for(int i=range.Start,end=i+range.Count;i<end;i++)scratch.Add(items[i]);
                    return scratch;
                }
            }

            sealed class Contents
            {
                internal readonly List<NameEntry> Names=new List<NameEntry>();
                internal readonly List<string> Traits=new List<string>();
                internal readonly List<long> Equipment=new List<long>();
                internal readonly ActorBag Bag=new ActorBag();
                internal readonly Dictionary<string,ResourceContainer> Stock=new Dictionary<string,ResourceContainer>();
            }

            struct Row
            {
                internal bool Stored;
                internal Span Numbers, Ids, Fractions, Switches, Labels;
                internal Span Equipment,Traits,Names,Stock;
                internal bool HasInventory;
                internal string LastItem;
            }

            Row[] rows;
            Column<int> numbers;
            Column<long> ids;
            Column<float> fractions;
            Column<bool> switches;
            Column<string> labels;
            Column<ResourceContainer> stock;
            Values<long> equipment;
            Values<string> traits;
            Values<NameEntry> names;
            Contents contents;

            // Compile the same closed copy loops as the save workers. Use only
            // local BCL collections. No actors, resource objects or pools are
            // needed, and no buffers survive the large-map loading phase.
            internal static int PrepareColumns()
            {
                return PrepareColumn<int>()+PrepareColumn<long>()+PrepareColumn<float>()+
                    PrepareColumn<bool>()+PrepareColumn<string>()+PrepareColumn<ResourceContainer>()+
                    PrepareList<long>()+PrepareList<string>()+PrepareList<NameEntry>();
            }

            static int PrepareColumn<T>()
            {
                var column=new Column<T>();
                column.Store(null);
                return column.StoreValues(new Dictionary<string,T> { { string.Empty,default(T) } }).Count;
            }

            static int PrepareList<T>()
            {
                var column=new Values<T>();
                return column.Store(new List<T> { default(T) }).Count;
            }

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
                   a.saved_items?.Count>64 || a.saved_traits?.Count>64 || a.past_names?.Count>64 || a.inventory?.dict?.Count>64 ||
                   i?.dict.Count>64 || l?.dict.Count>64 || f?.dict.Count>64 || b?.dict.Count>64 || s?.dict.Count>64)
                    return DetachedActor(a,false);
                var copyRow=DetachedActor(a,false,true);
                if(copyRow==null)return null;
                if(rows==null)rows=new Row[Size];
                if(rows[index].Stored)throw new InvalidOperationException("Duplicate frozen actor");
                rows[index]=new Row {
                    Numbers=numbers.Store(i), Ids=ids.Store(l), Fractions=fractions.Store(f),
                    Switches=switches.Store(b), Labels=labels.Store(s),
                    Equipment=equipment.Store(a.saved_items),Traits=traits.Store(a.saved_traits),
                    Names=names.Store(a.past_names),Stock=stock.StoreValues(a.inventory?.dict),
                    HasInventory=a.inventory!=null,LastItem=a.inventory?.last_item_to_render,Stored=true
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
                if(contents==null)contents=new Contents();
                data.saved_items=equipment.Read(row.Equipment,contents.Equipment);
                data.saved_traits=traits.Read(row.Traits,contents.Traits);
                data.past_names=names.Read(row.Names,contents.Names);
                data.inventory=null;
                if(row.HasInventory)
                {
                    data.inventory=contents.Bag;
                    contents.Bag.dict=stock.ReadValues(row.Stock,contents.Stock);
                    contents.Bag.last_item_to_render=row.LastItem;
                }
                return true;
            }

            internal static void Clear(ActorData a)
            {
                a.custom_data_int=null;
                a.custom_data_long=null;
                a.custom_data_float=null;
                a.custom_data_bool=null;
                a.custom_data_string=null;
                a.saved_traits=null;
                a.saved_items=null;
                a.past_names=null;
                a.inventory=null;
            }
        }
    }
}
