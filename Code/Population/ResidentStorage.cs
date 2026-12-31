using System.Collections.Generic;

namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        // L3 shares only identical background data. Independent IDs, positions,
        // names, birth times and vitals are never inferred from a head count.
        // Family links are immutable IDs until an event needs a full record.
        // A personal equipment list stores only immutable IDs. Unusual or
        // mixed inventories, flags and unsupported tables keep the native L2 record.
        internal static int Compressed { get; private set; }

        // Common trait combinations occur many times on developed maps.
        // The lookup key borrows the input list only during TryGetValue.
        // The dictionary and packed records never keep a mutable game list.
        struct DetailsKey : System.IEquatable<DetailsKey>
        {
            internal int Experience, Loot, Money;
            internal string Food;
            internal List<string> Traits;

            public bool Equals(DetailsKey other)
            {
                if (Experience != other.Experience || Loot != other.Loot ||
                    Money != other.Money || Food != other.Food) return false;
                if (Traits == other.Traits) return true;
                if (Traits == null || other.Traits == null || Traits.Count != other.Traits.Count) return false;
                for (int i = 0; i < Traits.Count; i++)
                    if (Traits[i] != other.Traits[i]) return false;
                return true;
            }

            public override bool Equals(object value) { return value is DetailsKey other && Equals(other); }

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = ((Experience * 31 + Loot) * 31 + Money) * 31 + Food.GetHashCode();
                    if (Traits != null)
                        for (int i = 0; i < Traits.Count; i++) h = h * 31 + (Traits[i]?.GetHashCode() ?? 0);
                    return h;
                }
            }
        }

        internal sealed class Details
        {
            static readonly Dictionary<DetailsKey,Details> pool = new Dictionary<DetailsKey,Details>();
            readonly DetailsKey key;
            Details(DetailsKey value) { key=value; }
            internal static void Reset()
            {
                pool.Clear();
                Resident.supplies.Clear();
                NamePages.Reset();
                PersonalData.Reset();
            }
            internal string Food { get { return key.Food; } }
            internal bool FireProof { get { return key.Traits != null && key.Traits.Contains("fire_proof"); } }

            internal static bool Match(ActorData a, out Details details)
            {
                details = null;
                var traits = a.saved_traits != null && a.saved_traits.Count != 0 ? a.saved_traits : null;
                if (traits == null && a.experience == 0 && a.loot == 0 && a.money == 0 &&
                    a.favorite_food == "") return true;
                var match = new DetailsKey { Traits = traits, Experience = a.experience,
                    Food = a.favorite_food, Loot = a.loot, Money = a.money };
                if (pool.TryGetValue(match,out details)) return true;
                // High-cardinality custom histories stay in full records.
                if (pool.Count >= 8192) return false;
                if (traits != null) match.Traits = new List<string>(traits);
                details = new Details(match);
                pool.Add(match,details);
                return true;
            }

            internal void CopyTo(ActorData a,List<string> reuse)
            {
                a.experience = key.Experience;
                a.loot = key.Loot;
                a.money = key.Money;
                a.favorite_food = key.Food;
                if (key.Traits != null)
                {
                    if (reuse == null) a.saved_traits = new List<string>(key.Traits);
                    else { reuse.AddRange(key.Traits); a.saved_traits = reuse; }
                }
            }
        }

        // Preserve key order and the distinction between null and empty tables.
        // Only rows with the same five ordered key lists use the same page.
        // Pages are append-only on the game thread. A resident owns one row,
        // and never exposes the page to a game object or a mod.
        internal sealed class Notes
        {
            readonly Page page;
            readonly int row;
            internal int ReadInt(string key) { return page.Integers.Read(row,key); }
            internal string ReadLabel(string key) { return page.Labels.Read(row,key); }
            const int MaxLayouts = 256;
            static readonly Dictionary<int,List<Cursor>> layouts = new Dictionary<int,List<Cursor>>();
            static Cursor last;
            static int distinct;

            internal static void Reset()
            {
                layouts.Clear();
                distinct = 0;
                last = null;
            }

            Notes(Page page, int row) { this.page = page; this.row = row; }

            struct Column<T>
            {
                readonly string[] keys;
                readonly T[] values;

                internal Column(CustomDataContainer<T> source, int size, Column<T> prior)
                {
                    if (source == null) { keys = null; values = null; return; }
                    keys = prior.keys;
                    if (keys == null)
                    {
                        keys = new string[source.dict.Count];
                        int i = 0;
                        foreach (var pair in source.dict) keys[i++] = pair.Key;
                    }
                    values = new T[keys.Length*size];
                }

                internal bool Matches(CustomDataContainer<T> source)
                {
                    if (source == null) return keys == null;
                    if (keys == null || source.dict.Count != keys.Length) return false;
                    int i = 0;
                    foreach (var pair in source.dict)
                        if (keys[i++] != pair.Key) return false;
                    return true;
                }

                internal void Store(CustomDataContainer<T> source, int index)
                {
                    if (keys == null) return;
                    int i = index*keys.Length;
                    foreach (var pair in source.dict) values[i++] = pair.Value;
                }

                internal T Read(int index,string key)
                {
                    if(keys!=null)
                        for(int i=0;i<keys.Length;i++)
                            if(keys[i]==key)return values[index*keys.Length+i];
                    return default;
                }

                internal CustomDataContainer<T> Get(int index, CustomDataContainer<T> reuse)
                {
                    if (keys == null) return null;
                    var result = reuse ?? new CustomDataContainer<T>();
                    result.dict.Clear();
                    int start = index*keys.Length;
                    for (int i = 0; i < keys.Length; i++) result.dict.Add(keys[i],values[start+i]);
                    return result;
                }
            }

            sealed class Page
            {
                internal readonly Column<int> Integers;
                internal readonly Column<long> Ids;
                internal readonly Column<float> Fractions;
                internal readonly Column<bool> Toggles;
                internal readonly Column<string> Labels;
                internal readonly int Size;

                internal Page(ActorData a, int size, Page prior)
                {
                    Size = size;
                    Integers = new Column<int>(a.custom_data_int,size,prior == null ? default(Column<int>) : prior.Integers);
                    Ids = new Column<long>(a.custom_data_long,size,prior == null ? default(Column<long>) : prior.Ids);
                    Fractions = new Column<float>(a.custom_data_float,size,prior == null ? default(Column<float>) : prior.Fractions);
                    Toggles = new Column<bool>(a.custom_data_bool,size,prior == null ? default(Column<bool>) : prior.Toggles);
                    Labels = new Column<string>(a.custom_data_string,size,prior == null ? default(Column<string>) : prior.Labels);
                }

                internal bool Matches(ActorData a)
                {
                    return Integers.Matches(a.custom_data_int) && Ids.Matches(a.custom_data_long) &&
                        Fractions.Matches(a.custom_data_float) && Toggles.Matches(a.custom_data_bool) &&
                        Labels.Matches(a.custom_data_string);
                }

                internal Notes Save(ActorData a, int offset)
                {
                    Integers.Store(a.custom_data_int,offset);
                    Ids.Store(a.custom_data_long,offset);
                    Fractions.Store(a.custom_data_float,offset);
                    Toggles.Store(a.custom_data_bool,offset);
                    Labels.Store(a.custom_data_string,offset);
                    return new Notes(this,offset);
                }
            }

            // Only the tail remains in the index. No page holds a reference
            // to a previous one. Small and one-off layouts start with one row.
            sealed class Cursor
            {
                internal Page Current;
                int used;

                internal Notes Append(ActorData a)
                {
                    if (Current == null || used == Current.Size)
                    {
                        int size = Current == null ? 1 : System.Math.Min(64,Current.Size*4);
                        Current = new Page(a,size,Current);
                        used = 0;
                    }
                    return Current.Save(a,used++);
                }
            }

            static int MixKeys<T>(int hash, CustomDataContainer<T> map)
            {
                unchecked
                {
                    hash = hash*31 + (map == null ? -1 : map.dict.Count);
                    if (map != null)
                        foreach (var pair in map.dict) hash = hash*31 + pair.Key.GetHashCode();
                    return hash;
                }
            }

            static bool Valid<T>(CustomDataContainer<T> map)
            {
                if (map == null) return true;
                var d = map.dict;
                if (map.GetType() != typeof(CustomDataContainer<T>) || d == null ||
                    d.GetType() != typeof(Dictionary<string,T>) || d.Count > 32 ||
                    d.Comparer != EqualityComparer<string>.Default) return false;
                foreach (var pair in d)
                    if (pair.Key.Length > 128) return false;
                return true;
            }

            internal static bool Supported(ActorData a)
            {
                if (!Valid(a.custom_data_int) || !Valid(a.custom_data_long) || !Valid(a.custom_data_float) ||
                    !Valid(a.custom_data_bool) || !Valid(a.custom_data_string)) return false;
                if (a.custom_data_string != null)
                    foreach (var p in a.custom_data_string.dict) if (p.Value?.Length > 512) return false;
                if (a.custom_data_float != null)
                    foreach (var p in a.custom_data_float.dict)
                        if (float.IsInfinity(p.Value) || float.IsNaN(p.Value)) return false;
                return true;
            }

            internal static Notes Capture(ActorData a)
            {
                if (a.custom_data_int == null && a.custom_data_long == null && a.custom_data_float == null &&
                    a.custom_data_bool == null && a.custom_data_string == null) return null;
                if (last != null && last.Current.Matches(a)) return last.Append(a);
                int hash = MixKeys(17,a.custom_data_int);
                hash = MixKeys(hash,a.custom_data_long);
                hash = MixKeys(hash,a.custom_data_float);
                hash = MixKeys(hash,a.custom_data_bool);
                hash = MixKeys(hash,a.custom_data_string);
                List<Cursor> bucket;
                if (layouts.TryGetValue(hash,out bucket))
                    foreach (var cursor in bucket)
                        if (cursor.Current.Matches(a))
                        {
                            last = cursor;
                            return cursor.Append(a);
                        }
                if (distinct >= MaxLayouts) return new Page(a,1,null).Save(a,0);
                if (bucket == null) layouts.Add(hash,bucket = new List<Cursor>());
                last = new Cursor();
                bucket.Add(last);
                distinct++;
                return last.Append(a);
            }

            // The native constructor uses an unsynchronised Unity collection
            // pool. All scratch containers must be made on the owner thread.
            internal sealed class Scratch
            {
                internal readonly CustomDataContainer<int> Integers = new CustomDataContainer<int>();
                internal readonly CustomDataContainer<long> Ids = new CustomDataContainer<long>();
                internal readonly CustomDataContainer<float> Fractions = new CustomDataContainer<float>();
                internal readonly CustomDataContainer<bool> Toggles = new CustomDataContainer<bool>();
                internal readonly CustomDataContainer<string> Labels = new CustomDataContainer<string>();
            }

            internal static void Fill(ActorData a, Notes data, Scratch scratch)
            {
                if (data == null)
                {
                    a.custom_data_int = null;
                    a.custom_data_long = null;
                    a.custom_data_float = null;
                    a.custom_data_bool = null;
                    a.custom_data_string = null;
                    return;
                }
                var page = data.page;
                a.custom_data_int = page.Integers.Get(data.row,scratch?.Integers);
                a.custom_data_long = page.Ids.Get(data.row,scratch?.Ids);
                a.custom_data_float = page.Fractions.Get(data.row,scratch?.Fractions);
                a.custom_data_bool = page.Toggles.Get(data.row,scratch?.Toggles);
                a.custom_data_string = page.Labels.Get(data.row,scratch?.Labels);
            }
        }

        internal sealed class Identity
        {
            internal readonly string Asset;
            internal readonly long Subspecies, Culture, Language, Religion;
            internal readonly byte Slot;

            internal Identity(Origin o)
            {
                Asset=o.Asset; Subspecies=o.Subspecies; Culture=o.Culture;
                Language=o.Language; Religion=o.Religion; Slot=o.Slot;
            }
        }

        internal sealed class Origin
        {
            internal string Asset;
            internal long Subspecies, Culture, Language, Religion;
            internal Identity Identity;
            // Read the current stats once per origin and simulation tick.
            // Edits to species and the world laws are picked up next tick.
            internal int Epoch;
            internal byte Slot;
            internal Subspecies Species;
            internal int Capacity, Metabolism, Damage;
            internal float HungryAt, Life, Adult;

            internal void Refresh()
            {
                Epoch = simulationEpoch;
                Species = World.world.subspecies.get(Subspecies);
                if (Species == null) return;
                var sub = Species;
                Capacity = sub.needs_food
                    ? (int)(sub.getActorAsset().nutrition_max + sub.base_stats_meta["max_nutrition"]) : 0;
                Metabolism = sub.getMetabolicRate();
                HungryAt = SimGlobals.m.nutrition_level_hungry * Capacity;
                Damage = System.Math.Max(1,(int)(sub.base_stats["health"] * SimGlobals.m.starvation_damage_multiplier));
                Life = sub.base_stats["lifespan"];
                Adult = sub.age_adult;
                EmptyAt = null;
            }

            // A family can move with its origin intact. A food miss in the
            // previous city must never suppress a lookup in the destination.
            internal Town EmptyAt;
        }

        // Nutrition changes in large contiguous batches. Store these numbers
        // apart from objects with managed references, so a monthly update
        // doesn't write to the pages holding identities and street links.
        internal struct Vitals
        {
            internal int Health, Nutrition, Meals, Through, BirthMonth, ExtraYears, StockCount;
            // 0 for a full monthly check, 1..3 for packed people without
            // a house. Children are still reviewed for adulthood every month.
            // A partnered woman's high three flag bits identify which
            // of the eight annual checks also needs her family record.
            internal byte Cycle, Annual, Slot, FastFlags;

            // Checked against the current diet and resource asset by EatFromBag.
            // The mutable amount travels with nutrition, including on migration.
            internal void ConsumeOne()
            {
                if (StockCount <= 0) throw new System.InvalidOperationException("Empty resident inventory");
                if (--StockCount == 0) FastFlags &= 0xef;
                Meals++;
            }
        }

        // The age/meal schedule is private to this session. Native ActorData
        // saves only these four values. Copy all four at the same simulation
        // boundary, keeping the live conditions and the worker independent.
        internal struct SavedVitals
        {
            int health, nutrition, meals, stock;
            // A single private 16-byte row per registered inhabitant. Only
            // one outstanding save can borrow it. Other snapshots and growth
            // beyond capacity keep the independent per-batch copy path.
            internal sealed class Arena
            {
                internal readonly SavedVitals[] Data;
                int leased;
                internal Arena(int count){Data=new SavedVitals[count];}
                internal bool TryRent(int length)
                {
                    return (uint)length<=(uint)Data.Length &&
                        System.Threading.Interlocked.CompareExchange(ref leased,1,0)==0;
                }
                // A few more people may enter the register before the save.
                // Keep every fitting stripe and allocate only the overrun.
                internal SavedVitals[] Store(Vitals[] source,int first,int count,int offset,out int begin)
                {
                    if((uint)offset<=(uint)Data.Length && (uint)count<=(uint)(Data.Length-offset))
                    {
                        begin=offset;
                        Copy(source,first,count,Data,offset);
                        return Data;
                    }
                    begin=0;
                    return Capture(source,first,count);
                }
                internal void Return(){System.Threading.Interlocked.Exchange(ref leased,0);}
            }

            internal static SavedVitals[] Capture(Vitals[] live,int first,int count)
            {
                if(count==0)return System.Array.Empty<SavedVitals>();
                var rows=new SavedVitals[count];
                Copy(live,first,count,rows,0);
                return rows;
            }

            internal static void Copy(Vitals[] live,int first,int count,SavedVitals[] rows,int offset)
            {
                for(int i=0;i<count;i++)
                {
                    ref var src=ref live[first+i];
                    ref var dst=ref rows[offset+i];
                    dst.health=src.Health;
                    dst.nutrition=src.Nutrition;
                    dst.meals=src.Meals;
                    dst.stock=src.StockCount;
                }
            }

            internal Vitals Expand()
            {
                return new Vitals { Health=health, Nutrition=nutrition, Meals=meals, StockCount=stock };
            }
        }

        // floor(now/5) - floor(born/5) + 1 bounds the elapsed months
        // from above. Truncating toward zero before adding the age offset
        // also covers negative dates and future timestamps. Check the
        // original timestamp and current laws in Settle near the boundary.
        // Ordinary unhomed adults and children without a pending age event
        // can keep the whole meal on the vitals page. All resource validation
        // precedes the first write. A missed diet falls through to city stores.
        internal static bool plainMeals;

        // Reuse only a successful, read-only diet lookup within the current
        // uninterrupted stretch of one town's ledger. The individual bag,
        // hunger transition and nutrition limits are still applied per row.
        internal struct MealChoice
        {
            internal Origin Group;
            internal string Item;
            internal int Nutrition;
        }

        static void ChangeHunger(Town town,ref Vitals body,int index,bool hungry)
        {
            town.Members[index].Hungry=hungry;
            town.Hungry+=hungry ? 1 : -1;
            body.FastFlags^=1;
        }

        static bool TryStock(Town town,Origin group,ref Vitals body,int index,int next,ref MealChoice choice)
        {
            if (index<0 || body.StockCount<=0) return false;
            var item=town.Book.Read(index).StockId;
            int restore;
            if(plainMeals && ReferenceEquals(choice.Group,group) && ReferenceEquals(choice.Item,item))
                restore=choice.Nutrition;
            else
            {
                if (item==null || group.Species.getAllowedFoodByDiet()?.Contains(item)!=true) return false;
                var resource=AssetManager.resources.get(item);
                if (resource==null || !resource.food || resource.restore_nutrition<=0) return false;
                restore=resource.restore_nutrition;
                if(plainMeals)
                {
                    choice.Group=group;
                    choice.Item=item;
                    choice.Nutrition=restore;
                }
            }
            int value=(int)System.Math.Min((long)group.Capacity,(long)next+restore);
            bool hungry=value<=group.HungryAt;
            if (hungry!=((body.FastFlags&1)!=0)) ChangeHunger(town,ref body,index,hungry);
            body.ConsumeOne();
            body.Nutrition=value;
            BagMeals++;
            Meals++;
            return true;
        }

        // Do not mutate the body before all fallback decisions are complete.
        internal static bool TryQuiet(Town town, ref Vitals body, bool meal, bool annual, bool hunger, int index, ref MealChoice choice)
        {
            if (body.Slot >= town.Origins.Count) return false;
            var group = town.Origins[body.Slot];
            if (group.Epoch != simulationEpoch)
            {
                choice=default(MealChoice);
                group.Refresh();
            }
            if (group.Species == null) return true;
            // A fed adult with no age or family check may consume the
            // entire tick without touching a food bag or changing hunger.
            // At zero, equality, or a transition use the full rules below.
            if(meal && !annual && (body.FastFlags&5)==0 && group.Capacity>0 && group.Species.needs_food)
            {
                int pending=body.Nutrition-group.Metabolism;
                if(pending>0 && pending>group.HungryAt)
                {
                    body.Nutrition=pending;
                    return true;
                }
            }
            if ((body.FastFlags & 4) != 0 || annual)
            {
                long upper = ((long)settlementMonth - body.BirthMonth + 1)/12 + body.ExtraYears;
                if ((body.FastFlags & 4) != 0 && upper >= group.Adult) return false;
                if (annual)
                {
                    // A native count cannot be negative. Even if every
                    // pending handoff removed someone here, a town at this
                    // lower bound has nowhere to place another newborn.
                    if ((body.FastFlags & 8) != 0 && (body.FastFlags >> 5) == (body.Through / 12 & 7) &&
                        (index<0 || (!town.Unsettled && (!plainCensus ||
                         town.Members.Count-transfers.Count<town.City.status.housing_total)))) return false;
                    // Risk increases monotonically with age. A roll above
                    // the upper bound cannot cause death. Resolve any hit
                    // with the exact timestamp in Settle, including birthdays.
                    if (ageLaw && group.Life > 0 && upper > group.Life &&
                        (index<0 || upper>int.MaxValue ||
                         OldAge(town.Book.Read(index).Id,body.Through,(int)upper,group.Life))) return false;
                }
            }
            if (!meal || !group.Species.needs_food || group.Capacity <= 0) return true;
            int next = System.Math.Max(0,body.Nutrition - group.Metabolism);
            bool hungry = next <= group.HungryAt;
            if (hungry && (body.FastFlags & 16) != 0) return TryStock(town,group,ref body,index,next,ref choice);
            if (hungry && !town.Unsettled && (group.EmptyAt != town || (body.FastFlags & 2) != 0))
                return false;
            // With no meal to look up, a change in hunger only updates
            // the resident and the town count. Keep both untouched on
            // every fallback, especially a potentially fatal starvation.
            bool starving=next==0 && hunger;
            if (starving && body.Health<=group.Damage) return false;
            if (hungry!=((body.FastFlags&1)!=0))
            {
                if (index<0) return false;
                ChangeHunger(town,ref body,index,hungry);
            }
            if (starving) body.Health-=group.Damage;
            body.Nutrition = next;
            return true;
        }

        // A published page contains only packed values and immutable metadata.
        // Readers never walk a Town, Resident, Unity object or the live origin.
        // Only the owner can write a page, including a swap on removal. Make a
        // private copy on its first change while the background writer owns it.
        internal sealed class ReadLease
        {
            internal volatile bool Closed;
            internal void Close() { Closed = true; }
        }

        internal sealed class RegisterBook
        {
            // At <4 KiB per page, a scattered death or marriage no
            // longer copies tens of KiB of unrelated identities on save.
            internal const int Size = 32;
            Compact[][] pages = System.Array.Empty<Compact[]>();
            // An ordinary save leases 8,192 rows at once. Only one owner
            // and a bit for each 32-person page are needed per 1,024 rows.
            // Nested or unaligned readers can fall back to individual leases.
            struct Readers
            {
                ReadLease single;
                uint active;
                ReadLease[] split;

                [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
                internal ReadLease At(int page)
                {
                    if((active & (1U<<(page&31)))==0)return null;
                    return split==null ? single : split[page&31];
                }

                [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
                internal void Drop(int page)
                {
                    active&=~(1U<<(page&31));
                    if(split!=null)split[page&31]=null;
                }

                internal void Attach(ReadLease next,int first,int length,Compact[][] copy,int at)
                {
                    uint mask=(uint.MaxValue>>(32-length))<<first;
                    if(active==0)split=null;
                    if(split==null)
                    {
                        if(active==0 || single.Closed || single==next)
                        {
                            if(single!=next)active=0;
                            single=next;
                            active|=mask;
                            return;
                        }
                        // An earlier reader must keep its original page.
                        // A second reader of that page takes its own copy.
                        split=new ReadLease[32];
                        for(int i=0;i<32;i++)if((active&(1U<<i))!=0)split[i]=single;
                        single=null;
                    }
                    for(int i=0;i<length;i++)
                    {
                        var old=split[first+i];
                        if(old!=null && old!=next && !old.Closed)
                            copy[at+i]=(Compact[])copy[at+i].Clone();
                        else split[first+i]=next;
                    }
                    active|=mask;
                }
            }
            Readers[] shared = System.Array.Empty<Readers>();
            // Rows eligible for direct writing. Any general-purpose edit
            // invalidates its bit until a complete record is set again.
            uint[] plain=System.Array.Empty<uint>();
            internal bool MayHaveNotes { get; private set; }
            internal uint PlainMask(int page) { return plain[page]; }
            internal int Copies { get; private set; }

            // Owner-only. Recycle detached, cleared identity pages for the
            // next copy-on-write operation. No live page or open reader is
            // ever put into this stack. It never allocates whole spare pages.
            static Compact[][] spare=System.Array.Empty<Compact[]>();
            internal static int Reused { get; private set; }
            internal static int AvailablePages { get; private set; }

            // A reader owns the previous version after a write. Retain
            // a bounded number of those references, never an extra copy.
            // Only the owner touches this queue. The writer only publishes
            // Closed, after its final read of a whole batch.
            struct Retired
            {
                internal ReadLease Reader;
                internal Compact[] Rows;
            }
            static Retired[] retired=System.Array.Empty<Retired>();
            static int oldest,waiting;
            internal static int Returned { get; private set; }
            internal static int PendingPages { get { return waiting; } }

            static void Defer(ReadLease lease,Compact[] page)
            {
                if(waiting>=retired.Length)return;
                int tail=(oldest+waiting)%retired.Length;
                retired[tail].Rows=page;
                retired[tail].Reader=lease;
                waiting++;
            }

            static Compact[] TakeReleased()
            {
                // A city written late must not prevent reuse of an earlier
                // city. Bound work even when every outstanding lease is busy.
                int probes=System.Math.Min(waiting,8);
                while(probes-->0)
                {
                    var slot=retired[oldest];
                    retired[oldest]=default;
                    if(++oldest==retired.Length)oldest=0;
                    waiting--;
                    if(slot.Reader.Closed)return slot.Rows;
                    Defer(slot.Reader,slot.Rows);
                }
                return null;
            }

            internal static void Reclaim()
            {
                // Budget the clearing of disconnected references. Even a
                // cancelled job is safe because the lease is checked again.
                for(int i=0;i<32 && waiting>0;i++)
                {
                    var rows=TakeReleased();
                    if(rows==null)return;
                    if(AvailablePages==spare.Length)continue;
                    System.Array.Clear(rows,0,rows.Length);
                    spare[AvailablePages++]=rows;
                }
            }

            internal static void ConfigureReserve(int limit)
            {
                AvailablePages=Reused=Returned=oldest=waiting=0;
                spare=limit<=0 ? System.Array.Empty<Compact[]>() :
                    new Compact[System.Math.Min(4096,limit)][];
                retired=spare.Length==0 ? System.Array.Empty<Retired>() : new Retired[spare.Length];
            }


            internal void Reset()
            {
                pages=System.Array.Empty<Compact[]>();
                shared=System.Array.Empty<Readers>();
                plain=System.Array.Empty<uint>();
                MayHaveNotes=false;
                OpenPages=0;
            }

            internal void Reserve(int count)
            {
                int n = (count+Size-1)/Size;
                if (n>pages.Length)
                {
                    int capacity=System.Math.Max(n,pages.Length*2);
                    System.Array.Resize(ref pages,capacity);
                    System.Array.Resize(ref shared,(capacity+31)/32);
                    System.Array.Resize(ref plain,capacity);
                }
                while (OpenPages<n)
                {
                    pages[OpenPages]=new Compact[Size];
                    OpenPages++;
                }
            }

            // Max capacity is not a population count. Retain just one
            // spare page for alternating admissions and departures. Frozen
            // saves hold their own references to any retired pages.
            internal int OpenPages { get; private set; }
            internal int DroppedPages { get; private set; }

            // A swap does not change encoding eligibility. Move its bit
            // together with the record, including the conservative false
            // left by Edit. Touch still protects a concurrent save, even
            // when source and destination share a page.
            internal void ReplaceWithLast(int at,int last)
            {
                if(at!=last)
                {
                    int page=at/Size;
                    uint to=1u<<(at%Size);
                    bool normal=(plain[last/Size]&(1u<<(last%Size)))!=0;
                    plain[page]=normal ? plain[page]|to : plain[page]&~to;
                    Touch(at)=Read(last);
                }
                RemoveLast(last);
            }

            internal void RemoveLast(int index)
            {
                plain[index/Size]&=~(1u<<(index%Size));
                Touch(index)=default(Compact);
                if (index%Size!=0) return;
                int keep=index==0 ? 0 : index/Size+1;
                while (OpenPages>keep)
                {
                    int p=--OpenPages;
                    var reader=shared[p>>5].At(p);
                    if(AvailablePages<spare.Length && (reader==null || reader.Closed))
                    {
                        var retired=pages[p];
                        System.Array.Clear(retired,0,retired.Length);
                        spare[AvailablePages++]=retired;
                    }
                    shared[p>>5].Drop(p);
                    pages[p]=null;
                    plain[p]=0;
                    DroppedPages++;
                }
            }

            internal ref readonly Compact Read(int i)
            {
                return ref pages[i/Size][i%Size];
            }

            internal void Set(int i, in Compact value)
            {
                int page=i/Size;
                uint bit=1U<<(i%Size);
                bool normal=value.Group!=null && value.NameLength<=512 &&
                    !(value.Group.Asset?.Length>256) && !double.IsNaN(value.Born) && !double.IsInfinity(value.Born);
                if (value.Extras!=null) MayHaveNotes=true;
                plain[page]=normal ? plain[page]|bit : plain[page]&~bit;
                Touch(i)=value;
            }

            internal ref Compact Edit(int i)
            {
                plain[i/Size]&=~(1U<<(i%Size));
                return ref Touch(i);
            }

            // Position, partner and home updates never affect direct encoding.
            internal ref Compact Touch(int i)
            {
                int page = i/Size;
                var lease = shared[page>>5].At(page);
                if (lease!=null)
                {
                    if (!lease.Closed)
                    {
                        var prior=pages[page];
                        var replacement=waiting>0 ? TakeReleased() : null;
                        if(replacement!=null)Returned++;
                        else if(AvailablePages>0)
                        {
                            replacement=spare[--AvailablePages];
                            spare[AvailablePages]=null;
                        }
                        if(replacement!=null)
                        {
                            System.Array.Copy(prior,replacement,Size);
                            pages[page]=replacement;
                            Reused++;
                        }
                        else pages[page]=(Compact[])prior.Clone();
                        Defer(lease,prior);
                        Copies++;
                    }
                    shared[page>>5].Drop(page);
                }
                return ref pages[page][i%Size];
            }

            internal Compact[][] Share(ReadLease lease,int count,int offset=0)
            {
                if (lease==null || lease.Closed) throw new System.InvalidOperationException("Closed resident snapshot");
                int n = (count+Size-1)/Size;
                if (offset<0 || offset%Size!=0 || count<0 || offset/Size>OpenPages-n)
                    throw new System.ArgumentOutOfRangeException(nameof(offset));
                var result = new Compact[n][];
                int start=offset/Size;
                System.Array.Copy(pages,start,result,0,n);
                for(int slot=0;slot<n;)
                {
                    int page=start+slot;
                    int countHere=System.Math.Min(32-(page&31),n-slot);
                    shared[page>>5].Attach(lease,page&31,countHere,result,slot);
                    slot+=countHere;
                }
                return result;
            }
        }

        internal sealed partial class Town
        {
            internal readonly RegisterBook Book = new RegisterBook();
            internal readonly List<Origin> Origins = new List<Origin>();
            internal Vitals[] Conditions = System.Array.Empty<Vitals>();

            internal void ReserveConditions(int needed=-1)
            {
                Book.Reserve(needed<0 ? Members.Capacity : needed);
                if (Conditions.Length < Members.Capacity)
                    System.Array.Resize(ref Conditions,Members.Capacity);
            }

            internal Origin Group(ActorData a)
            {
                foreach (var group in Origins)
                    if (group.Asset == a.asset_id && group.Subspecies == a.subspecies &&
                        group.Culture == a.culture && group.Language == a.language &&
                        group.Religion == a.religion) return group;
                if (Origins.Count >= 32) return null;
                var origin = new Origin { Slot = (byte)Origins.Count, Asset = a.asset_id, Subspecies = a.subspecies,
                    Culture = a.culture, Language = a.language, Religion = a.religion };
                origin.Identity = new Identity(origin);
                Origins.Add(origin);
                return origin;
            }
        }

        // Keep the simple case small. No reference to an Actor or to a
        // mutable Family is retained across admission, migration or death.
        internal sealed class Lineage
        {
            internal readonly long Family;
            internal readonly long first, second;
            readonly long ancestor;
            internal long OriginFamily { get { return ancestor>=0 ? ancestor : Family; } }
            readonly int generation, births;
            internal int Generation { get { return generation; } }

            Lineage(ActorData a)
            {
                Family = a.family;
                first = a.parent_id_1;
                second = a.parent_id_2;
                ancestor = a.ancestor_family;
                generation = a.generation;
                births = a.births;
            }

            // Parents and siblings often share all six immutable fields.
            // Keep this lookup small. A collision costs one normal allocation.
            static readonly Lineage[] last=new Lineage[1024];
            internal static void Reset(){System.Array.Clear(last,0,last.Length);}

            internal static Lineage From(ActorData a)
            {
                if (a.family == -1 && a.parent_id_1 == -1 && a.parent_id_2 == -1 &&
                    a.ancestor_family == -1 && a.generation == 1 && a.births == 0) return null;
                int slot=unchecked((int)(a.family*31+a.parent_id_1*17+a.parent_id_2))&1023;
                var p=last[slot];
                if(p!=null && p.Family==a.family && p.first==a.parent_id_1 && p.second==a.parent_id_2 &&
                    p.ancestor==a.ancestor_family && p.generation==a.generation && p.births==a.births)return p;
                return last[slot]=new Lineage(a);
            }

            internal void CopyTo(ActorData a)
            {
                a.family = Family;
                a.parent_id_1 = first;
                a.parent_id_2 = second;
                a.ancestor_family = ancestor;
                a.generation = generation;
                a.births = births;
            }
        }

        // Ranges are immutable after publication. Appends can only use the
        // unused suffix. A frozen save keeps older pages alive across a reset.
        internal readonly struct NameRange
        {
            internal readonly char[] Chars;
            internal readonly int Offset,Length;
            internal NameRange(char[] page,int slot)
            {
                Chars=page;
                Offset=slot+1;
                Length=page[slot];
            }
        }

        static class NamePages
        {
            const int Capacity=4096;
            static char[] current;
            static int end;

            internal static void Reset() { current=null; end=0; }

            // Keep exceptional text in its original form for Json.NET.
            // Owner thread only. No interning, so the map can be released.
            internal static object Append(string name,out ushort start)
            {
                start=0;
                if (string.IsNullOrEmpty(name) || name.Length>512) return name;
                for (int i=0;i<name.Length;i++)
                {
                    char c=name[i];
                    if (c<32 || c=='"' || c=='\\' || c=='\u0085' || c=='\u2028' ||
                        c=='\u2029' || char.IsSurrogate(c)) return name;
                }
                if (current==null || end+1+name.Length>Capacity)
                {
                    current=new char[Capacity];
                    end=0;
                }
                start=(ushort)end;
                current[end++]=(char)name.Length;
                name.CopyTo(0,current,end,name.Length);
                end+=name.Length;
                return current;
            }
        }

        // One immutable reference per packed row. Names on the same page can
        // share the group's metadata but never the offset, id or body. The
        // bounded cache belongs to the owner, not to a snapshot. A miss
        // simply creates a new record. No global handles require reclamation.
        internal class PersonalData
        {
            internal readonly Details History;
            internal readonly Lineage Kin;
            internal readonly long[] Gear;
            internal readonly Notes Extras;
            internal readonly Identity Group;
            internal readonly object Text,Stock;
            static readonly PersonalData[] last=new PersonalData[256];
            internal static int Shared { get; private set; }
            internal static int Built { get; private set; }
            internal static void Reset()
            {
                System.Array.Clear(last,0,last.Length);
                Shared=Built=0;
                Lineage.Reset();
            }
            internal PersonalData(Details traits,Lineage family,long[] items,Notes notes,
                Identity group=null,object text=null,object stock=null)
            {
                Group=group;
                Text=text;
                Stock=stock;
                History=traits;
                Kin=family;
                Gear=items;
                Extras=notes;
            }

            internal static PersonalData Capture(Details history,ActorData a,Identity group,object text,object stock)
            {
                var kin=Lineage.From(a);
                var notes=Notes.Capture(a);
                long[] gear=a.saved_items==null ? null :
                    a.saved_items.Count==0 ? System.Array.Empty<long>() : a.saved_items.ToArray();
                Built++;
                if(gear?.Length>0 || notes!=null || text is string name && name.Length>0 ||
                    stock!=null && !(stock is string))
                    return new PersonalData(history,kin,gear,notes,group,text,stock);
                int slot=System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(group)&255;
                var p=last[slot];
                if(p!=null && p.Kin==kin && p.Group==group && p.Text==text && p.Stock==stock &&
                    p.History==history && p.Gear==gear)
                {
                    Shared++;
                    return p;
                }
                return last[slot]=new PersonalData(history,kin,gear,null,group,text,stock);
            }
        }

        // Read by reference during settlement, drawing and save capture.
        // Mark observers readonly so the compiler never clones a whole row.
        internal struct Compact
        {
            // Normal game IDs fit in a signed word. Keep a full-width
            // immutable copy only for values outside it, including the marker
            // itself. A frozen page can never see a change made after sharing.
            sealed class LongLinks : PersonalData
            {
                internal readonly long Id,Lover,Friend,House;
                internal readonly int X,Y;
                internal LongLinks(PersonalData p,long id,long lover,long friend,long house,int x,int y)
                    :base(p?.History,p?.Kin,p?.Gear,p?.Extras,p?.Group,p?.Text,p?.Stock)
                {
                    Id=id;
                    Lover=lover;
                    Friend=friend;
                    House=house;
                    X=x;Y=y;
                }
            }

            const int Large=int.MinValue;
            int id,lover,friend,house;
            PersonalData details;
            PersonalData data
            {
                readonly get { return details; }
                set
                {
                    details=id==Large || lover==Large || friend==Large || house==Large ||
                        x==Outside || y==Outside ?
                        new LongLinks(value,Id,Lover,Friend,House,X,Y) : value;
                }
            }
            internal Identity Group
            {
                readonly get { return data?.Group; }
                set { data=new PersonalData(History,Kin,Gear,Extras,value,text,stock); }
            }
            internal PersonalData More
            {
                readonly get { return data; }
                set { data=new PersonalData(value?.History,value?.Kin,value?.Gear,value?.Extras,Group,text,stock); }
            }
            internal readonly Details History { get { return More?.History; } }
            internal readonly Lineage Kin { get { return More?.Kin; } }
            internal readonly long[] Gear { get { return More?.Gear; } }
            internal readonly Notes Extras { get { return More?.Extras; } }
            readonly object text { get { return data?.Text; } }
            internal readonly NameRange Label
            {
                get { return text is char[] page ? new NameRange(page,textStart) : default(NameRange); }
            }
            internal readonly int NameLength
            {
                get { return text is char[] page ? page[textStart] : ((string)text)?.Length ?? 0; }
            }
            internal string Name
            {
                readonly get { return text is char[] page ? new string(page,textStart+1,page[textStart]) : (string)text; }
                set
                {
                    var page=NamePages.Append(value,out ushort start);
                    label=(ushort)((label&~NameMask)|start);
                    data=new PersonalData(History,Kin,Gear,Extras,Group,page,stock);
                }
            }
            internal long Id
            {
                readonly get { return id==Large ? ((LongLinks)details).Id : id; }
                set
                {
                    if(value>int.MinValue && value<=int.MaxValue)id=(int)value;
                    else
                    {
                        details=new LongLinks(details,value,Lover,Friend,House,X,Y);
                        id=Large;
                    }
                }
            }
            internal long Lover
            {
                readonly get { return lover==Large ? ((LongLinks)details).Lover : lover; }
                set
                {
                    if(value>int.MinValue && value<=int.MaxValue)lover=(int)value;
                    else
                    {
                        details=new LongLinks(details,Id,value,Friend,House,X,Y);
                        lover=Large;
                    }
                }
            }
            internal long Friend
            {
                readonly get { return friend==Large ? ((LongLinks)details).Friend : friend; }
                set
                {
                    if(value>int.MinValue && value<=int.MaxValue)friend=(int)value;
                    else
                    {
                        details=new LongLinks(details,Id,Lover,value,House,X,Y);
                        friend=Large;
                    }
                }
            }
            internal long House
            {
                readonly get { return house==Large ? ((LongLinks)details).House : house; }
                set
                {
                    if(value>int.MinValue && value<=int.MaxValue)house=(int)value;
                    else
                    {
                        details=new LongLinks(details,Id,Lover,Friend,value,X,Y);
                        house=Large;
                    }
                }
            }
            internal double Born;
            // A WorldBox coordinate normally fits in 15 positive bits.
            // Keep the exact signed value for unusual maps and invalid tiles.
            const short Outside=short.MinValue;
            short x,y;
            internal int X
            {
                readonly get { return x==Outside ? ((LongLinks)details).X : x; }
                set
                {
                    if(value>Outside && value<=short.MaxValue)x=(short)value;
                    else
                    {
                        details=new LongLinks(details,Id,Lover,Friend,House,value,Y);
                        x=Outside;
                    }
                }
            }
            internal int Y
            {
                readonly get { return y==Outside ? ((LongLinks)details).Y : y; }
                set
                {
                    if(value>Outside && value<=short.MaxValue)y=(short)value;
                    else
                    {
                        details=new LongLinks(details,Id,Lover,Friend,House,X,value);
                        y=Outside;
                    }
                }
            }
            internal readonly uint Seed { get { return Mix(Id); } }

            // A normal WorldBox appearance and energy record fits beside
            // the lossless identifiers and coordinates. Mods can use the
            // entire int range. Store those values unchanged in a separate
            // immutable object, sharing the provision reference slot.
            sealed class Wide
            {
                internal readonly int Years, Mana, Stamina, Happiness, Head, Skin, Shade;
                internal readonly ActorSex Sex;
                internal readonly string Food;

                internal Wide(ActorData a,string food)
                {
                    Years=a.age_overgrowth;
                    Mana=a.mana;
                    Stamina=a.stamina;
                    Happiness=a.happiness;
                    Head=a.head;
                    Skin=a.phenotype_index;
                    Shade=a.phenotype_shade;
                    Sex=a.sex;
                    Food=food;
                }
            }

            readonly object stock { get { return data?.Stock; } }
            // A 4096-character name page uses only 12 bits of its offset.
            // The high bits describe the two optional lists and three sexes.
            const int NameMask=4095, TraitsBit=4096, BagBit=8192, SexShift=14, Extended=3;
            ushort label;
            short years,mana,stamina;
            sbyte happiness;
            byte head,skin,shade;
            readonly ushort textStart { get { return (ushort)(label&NameMask); } }
            readonly int sex { get { return label>>SexShift; } }
            internal readonly int Years { get { return sex==Extended ? ((Wide)stock).Years : years; } }
            internal readonly int Skin { get { return sex==Extended ? ((Wide)stock).Skin : skin; } }
            internal readonly int Shade { get { return sex==Extended ? ((Wide)stock).Shade : shade; } }
            internal readonly int Head { get { return sex==Extended ? ((Wide)stock).Head : head==byte.MaxValue ? -1 : head; } }
            internal readonly ActorSex Sex { get { return sex==Extended ? ((Wide)stock).Sex : (ActorSex)sex; } }
            internal readonly string StockId { get { return sex==Extended ? ((Wide)stock).Food : (string)stock; } }
            internal readonly bool EmptyTraits { get { return (label&TraitsBit)!=0; } }
            internal readonly bool HasBag { get { return (label&BagBit)!=0; } }

            static bool Small(int v) { return v>=short.MinValue && v<=short.MaxValue; }

            internal void SetAttributes(ActorData a,string food,Identity group,Details history)
            {
                var page=NamePages.Append(a.name,out ushort start);
                label=(ushort)(start | (a.saved_traits!=null && a.saved_traits.Count==0 ? TraitsBit : 0) |
                    (a.inventory!=null ? BagBit : 0));
                if(!Small(a.age_overgrowth) || !Small(a.mana) || !Small(a.stamina) ||
                    a.happiness<sbyte.MinValue || a.happiness>sbyte.MaxValue ||
                    a.head < -1 || a.head>=byte.MaxValue || (uint)a.phenotype_index>255 ||
                    (uint)a.phenotype_shade>255 || (uint)a.sex>=Extended)
                {
                    label|=(ushort)(Extended<<SexShift);
                    data=PersonalData.Capture(history,a,group,page,new Wide(a,food));
                    return;
                }
                data=PersonalData.Capture(history,a,group,page,food);
                label|=(ushort)((int)a.sex<<SexShift);
                years=(short)a.age_overgrowth;
                mana=(short)a.mana;
                stamina=(short)a.stamina;
                happiness=(sbyte)a.happiness;
                head=unchecked((byte)a.head);
                skin=(byte)a.phenotype_index;
                shade=(byte)a.phenotype_shade;
            }

            internal readonly ActorData Restore(Town t, Vitals body)
            {
                var a = new ActorData();
                Fill(a,t.Unsettled ? -1 : t.City.id,t.Realm,body,null);
                return a;
            }

            internal static ActorBag NewBag()
            {
                return new ActorBag { dict = new Dictionary<string,ResourceContainer>() };
            }

            internal readonly void Fill(ActorData a,long city,long realm,Vitals body,List<string> reuse,ActorBag scratchBag = null,
                List<long> scratchItems = null, Notes.Scratch notes = null, bool directName = false)
            {
                a.id = Id; a.lover = Lover; a.name = directName ? text as string : Name;
                a.homeBuildingID = House;
                a.best_friend_id = Friend;
                if (Extras != null || notes != null) Notes.Fill(a,Extras,notes);
                // Export/activation receives fresh mutable storage. Only the
                // immediate writer may reuse the bag of its own block.
                a.inventory = HasBag ? (scratchBag ?? NewBag()) : null;
                if (HasBag)
                {
                    var bag = a.inventory.dict;
                    if (bag.Count != 0) bag.Clear();
                    if (body.StockCount > 0) bag.Add(StockId,new ResourceContainer(StockId,body.StockCount));
                }
                // Never lend a resident's storage to an Actor, a save caller
                // or a subsequent formatting block. Preserve null vs. [].
                if (Gear == null) a.saved_items = null;
                else if (scratchItems == null) a.saved_items = new List<long>(Gear);
                else
                {
                    scratchItems.Clear();
                    scratchItems.AddRange(Gear);
                    a.saved_items = scratchItems;
                }
                a.created_time = Born; a.age_overgrowth = Years;
                a.asset_id = Group.Asset; a.subspecies = Group.Subspecies;
                a.culture = Group.Culture; a.religion = Group.Religion; a.language = Group.Language;
                a.cityID = city; a.civ_kingdom_id = realm; a.profession = UnitProfession.Unit;
                a.x = X; a.y = Y; a.sex = Sex;
                a.health = body.Health; a.nutrition = body.Nutrition; a.food_consumed = body.Meals;
                if (sex==Extended)
                {
                    var wide=(Wide)stock;
                    a.mana=wide.Mana; a.stamina=wide.Stamina; a.happiness=wide.Happiness;
                }
                else { a.mana=mana; a.stamina=stamina; a.happiness=happiness; }
                a.head = Head; a.phenotype_index = Skin; a.phenotype_shade = Shade;
                reuse?.Clear();
                a.saved_traits = EmptyTraits ? (reuse ?? new List<string>()) : null;
                if (History != null) History.CopyTo(a,reuse);
                else { a.experience = a.loot = a.money = 0; a.favorite_food = ""; }
                if (Kin != null) Kin.CopyTo(a);
                else
                {
                    a.family = a.parent_id_1 = a.parent_id_2 = a.ancestor_family = -1;
                    a.generation = 1; a.births = 0;
                }
            }
        }

        internal readonly partial struct Resident
        {
            internal long House
            {
                get { return Full != null ? Full.homeBuildingID : Packed.House; }
                set
                {
                    if (Full != null) Full.homeBuildingID = value;
                    else
                    {
                        Home.Book.Touch(Index).House = value;
                        if (value >= 0) Body.Cycle = 0;
                    }
                }
            }
            internal long FamilyId { get { return Full != null ? Full.family : (Packed.Kin?.Family ?? -1); } }
            internal long Id { get { return Full != null ? Full.id : Packed.Id; } }
            internal long Culture { get { return Full != null ? Full.culture : Packed.Group.Culture; } }
            internal uint Seed { get { return Full != null ? Mix(Full.id) : Packed.Seed; } }

            // Transfer one registered address in native street order.
            // Resolve the handle once. Each adjacent occupant is still
            // generation-checked when its own forward/back link is changed.
            void ChangeAddress(int location)
            {
                var page=Checked;
                int at=Offset;
                ref var row=ref page.Rows[at];
                var town=page.Owners==null ? page.Primary : page.Owners[at];
                if (row.PlaceId!=-2) UnlinkAddress(town,ref row);
                town.SampledAt=-1;
                row.PlaceId=location;
                var book=town.Addresses;
                if (book.TryGetValue(location,out row.NextAt)) row.NextAt.PrevAt=this;
                book[location]=this;
            }

            internal void LeaveAddress()
            {
                var page=Checked;
                int at=Offset;
                UnlinkAddress(page.Owners==null ? page.Primary : page.Owners[at],ref page.Rows[at]);
            }

            static void UnlinkAddress(Town town,ref State row)
            {
                var prev=row.PrevAt;
                var next=row.NextAt;
                if (!prev.Empty) prev.NextAt=next;
                else if (!next.Empty) town.Addresses[row.PlaceId]=next;
                else town.Addresses.Remove(row.PlaceId);
                if (!next.Empty) next.PrevAt=prev;
                row.NextAt=row.PrevAt=default(Resident);
                row.PlaceId=-2;
            }

            internal void PositionAt(WorldTile tile)
            {
                // Resolve the generation and owner once for this position edit.
                // Keep the page lease, full record, shelter and native tile
                // lookup consistent with Address() during relocation and saves.
                var page=Checked;
                int at=Offset;
                ref var row=ref page.Rows[at];
                var full=page.Person(at);
                int x=tile.pos.x,y=tile.pos.y;
                long house;
                if (full==null)
                {
                    var town=page.Owners==null ? page.Primary : page.Owners[at];
                    ref var value=ref town.Book.Touch(row.Index);
                    value.X=x;
                    value.Y=y;
                    house=value.House;
                }
                else
                {
                    full.x=x;
                    full.y=y;
                    house=full.homeBuildingID;
                }
                var actual=house<0 ? World.world.GetTile(x,y) : null;
                int location=actual!=null ? actual.tile_id : -1;
                if (location!=row.PlaceId) ChangeAddress(location);
            }

            // Full == null identifies a packed citizen. A full record
            // always owns its own vitals, including during native admission.
            internal ref Vitals Body { get { return ref Home.Conditions[Index]; } }
            internal ref readonly Compact Packed { get { return ref Home.Book.Read(Index); } }
            internal ref Compact Edit() { return ref Home.Book.Edit(Index); }
            internal ActorData Data
            {
                get
                {
                    if (Full == null)
                    {
                        Full = Packed.Restore(Home,Body);
                        Body.Cycle = 0;
                        Home.Book.Set(Index,default(Compact));
                        Compressed--;
                    }
                    return Full;
                }
            }

            // Saving must not inflate the entire runtime register.
            internal ActorData Export() { return Full ?? Packed.Restore(Home,Body); }

            static readonly bool knownBag = HasKnownBagLayout();

            static bool HasKnownBagLayout()
            {
                const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Public |
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                var type = typeof(ActorBag);
                return type.GetFields(flags).Length == 2 &&
                    type.GetField("dict",flags)?.FieldType == typeof(Dictionary<string,ResourceContainer>) &&
                    type.GetField("last_item_to_render",flags)?.FieldType == typeof(string);
            }

            // Preserve absent/empty and exactly one well-formed resource stack.
            // Multi-stack or custom bags continue through the native data path.
            static bool PlainBag(ActorBag bag,out ResourceContainer stock)
            {
                stock = default(ResourceContainer);
                if (!knownBag || bag.GetType() != typeof(ActorBag) ||
                    bag.last_item_to_render != null || bag.dict == null ||
                    bag.dict.GetType() != typeof(Dictionary<string,ResourceContainer>)) return false;
                if (bag.dict.Count == 0) return true;
                if (bag.dict.Count != 1) return false;
                foreach (var pair in bag.dict)
                {
                    stock = pair.Value;
                    return pair.Key.Length > 0 && pair.Key.Length <= 128 && pair.Key == stock.id &&
                        stock.amount > 0;
                }
                return false;
            }

            // Bounded per-world deduplication of item names. Counts are
            // individual values. This is called only during owner-side packing.
            internal static readonly Dictionary<string,string> supplies = new Dictionary<string,string>();
            static string StockOf(string id)
            {
                if (id == null) return null;
                if (supplies.TryGetValue(id,out string name)) return name;
                if (supplies.Count < 1024) supplies.Add(id,id);
                return id;
            }

            internal static bool Simple(ActorData a)
            {
                return Simple(a,out _);
            }

            static bool Simple(ActorData a,out ResourceContainer stock)
            {
                stock = default(ResourceContainer);
                if (a == null || a.GetType() != typeof(ActorData) || a.profession != UnitProfession.Unit ||
                    a.name_culture_id != -1 || a.died_time != 0 || a.from_db || a.custom_name || a.favorite ||
                    a.army != -1 || a.plot != -1 || a.clan != -1 ||
                    a.transportID != -1 ||
                    a.favorite_food == null || a.favorite_food.Length > 128 ||
                    a.level != 1 || a.kills != 0 || a.renown != 0 ||
                    a.pollen != 0 || (a.inventory != null && !PlainBag(a.inventory,out stock)) ||
                    (a.saved_items != null && (a.saved_items.Count > 16 || a.saved_items.GetType() != typeof(List<long>))) ||
                    a.past_names != null || a.custom_data_flags != null || !Notes.Supported(a)) return false;
                if (a.saved_traits != null)
                {
                    if (a.saved_traits.Count > 16) return false;
                    for (int i = 0; i < a.saved_traits.Count; i++)
                        if (a.saved_traits[i]?.Length > 128) return false;
                }
                return true;
            }

            static bool Capture(ActorData a, Town town, out Compact result, out Vitals body)
            {
                result = default(Compact);
                body = default(Vitals);
                if (town == null || !Simple(a,out var stock)) return false;
                var origin = town.Group(a);
                Details history;
                if (origin == null || !Details.Match(a,out history)) return false;
                result = new Compact
                {
                    Id = a.id, Lover = a.lover, Born = a.created_time,
                    X = a.x, Y = a.y,
                    House = a.homeBuildingID, Friend = a.best_friend_id
                };
                result.SetAttributes(a,StockOf(stock.id),origin.Identity,history);
                body = new Vitals { Health = a.health, Nutrition = a.nutrition, Meals = a.food_consumed, StockCount = stock.amount };
                return true;
            }

            // Reuse the same lossless capture and expansion for the two
            // snapshots prepared before retiring a couple. In particular
            // neither snapshot refers into the native Actor object pool.
            internal static ActorData CopyForLedger(ActorData a, Town town)
            {
                Compact compact;
                if (!Capture(a,town,out compact,out var body)) return null;
                var copy = new ActorData();
                compact.Fill(copy,a.cityID,a.civ_kingdom_id,body,null);
                return copy;
            }

            internal void Pack()
            {
                Compact compact;
                if (Journey != null || !Capture(Full,Home,out compact,out var next)) return;
                Home.Book.Set(Index,compact);
                next.Through = Body.Through;
                double firstMonth = System.Math.Floor(compact.Born/5.0);
                if (compact.House < 0 && firstMonth >= int.MinValue && firstMonth <= int.MaxValue &&
                    compact.Years >= -1000000000 && compact.Years <= 1000000000)
                {
                    next.BirthMonth = (int)firstMonth;
                    next.ExtraYears = compact.Years;
                    uint seed = compact.Seed;
                    next.Cycle = (byte)(1+seed%3);
                    next.Annual = (byte)(seed%12);
                    next.Slot = compact.Group.Slot;
                    next.FastFlags = (byte)((Hungry ? 1 : 0) | (Child ? 4 : 0) |
                        (compact.Sex == ActorSex.Female && compact.Lover >= 0
                            ? 8 | (((96-(int)(seed%96))%96 / 12) << 5) : 0) |
                        (next.StockCount > 0 ? 16 : 0) |
                        (string.IsNullOrEmpty(compact.History?.Food) ? 0 : 2));
                }
                Body = next;
                Full = null;
                Compressed++;
            }
        }
    }
}
