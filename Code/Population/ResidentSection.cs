using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace CK3TabletopMod
{
    // Snapshot only the native tables made mostly of scalars. Each record
    // has either an independent scalar copy or verbatim JSON made while the
    // game still owns it. Never share a building's resources, flags or books.
    internal sealed partial class ResidentSection
    {
        object[] entries;
        readonly bool pooled;
        internal int Offset;
        bool text, indices, grid, history;

        // Clone only the contiguous integer payload on the save tick.
        // Smaller lists stay inline. Preserve order including repeated IDs.
        internal static ResidentSection Indices(List<int> source)
        {
            if(source==null || source.Count<256 || source.GetType()!=typeof(List<int>))return null;
            var result=new ResidentSection(1,false){indices=true};
            result.entries[0]=source.ToArray();
            return result;
        }

        internal static ResidentSection Text(string value,int start)
        {
            var result = new ResidentSection(1,false) { text=true, Offset=start };
            result.entries[0]=value;
            return result;
        }

        internal bool ValidSlot(byte[] data,int limit)
        {
            return Offset>=0 && Offset<limit-1 && (text ?
                data[Offset]=='"' && data[Offset+1]=='"' :
                data[Offset]=='[' && data[Offset+1]==']');
        }
        internal int Copied, ScalarRows;

        ResidentSection(int count, bool pooled) { entries = new object[count]; this.pooled = pooled; }

        static bool NativeHistory(MapStats source)
        {
            var data=source?.custom_data;
            var container=data?.custom_data_string;
            return container!=null && copy!=null && source.GetType()==typeof(MapStats) &&
                data.GetType()==typeof(SaveCustomData) && container.GetType()==typeof(CustomDataContainer<string>) &&
                container.dict?.GetType()==typeof(Dictionary<string,string>) &&
                ResidentGrid.Unmodified(typeof(CustomDataContainerConverter),nameof(CustomDataContainerConverter.WriteJson));
        }

        internal static bool CanQueue(MapStats source)
        {
            if(!NativeHistory(source))return false;
            var method=typeof(BaseSystemData).GetMethod("set",new[]{typeof(string),typeof(string)});
            return method!=null && (HarmonyLib.Harmony.GetPatchInfo(method)?.Owners.Count??0)==0 &&
                ResidentGrid.Unmodified(typeof(CustomDataContainer<string>),"set_Item");
        }

        // Shallow copies are used only for the original serializer on the
        // main thread. The writer gets a detached table with immutable values.
        internal static MapStats WithHistory(MapStats source,out ResidentSection section,
            ResidentHistoryStrings.Pending pending)
        {
            section=null;
            if(!NativeHistory(source))return null;
            var data=source.custom_data;
            var live=data.custom_data_string.dict;
            object rows;
            int count;
            if(pending!=null && pending.Changed)
            {
                var table=pending.Merge(source,live);
                count=table.Count;
                rows=table;
            }
            else
            {
                var table=ResidentHistoryStrings.Capture(live);
                if(table==null)return null;
                count=table.Count;
                rows=table;
            }
            var detached=(MapStats)copy(source);
            detached.custom_data=(SaveCustomData)copy(data);
            section=new ResidentSection(1,false){history=true,Copied=count};
            section.entries[0]=rows;
            return detached;
        }

        static Func<object,object> CopyMethod()
        {
            var method = typeof(object).GetMethod("MemberwiseClone",BindingFlags.Instance|BindingFlags.NonPublic);
            if (method == null) return null;
            try { return (Func<object,object>)method.CreateDelegate(typeof(Func<object,object>)); }
            catch (ArgumentException) { return null; }
            catch (MemberAccessException) { return null; }
            catch (NotSupportedException) { return null; }
        }

        static readonly Func<object,object> copy = CopyMethod();

        // A new reference field in another game version must take the
        // original serializer until its ownership is explicitly reviewed.
        // Guard the field layout separately from the serializer contract.
        // A future reference field, even one ignored in JSON, must never
        // carry a live object into the background save.
        static bool CanCopyActors()
        {
            if (copy == null) return false;
            const BindingFlags flags = BindingFlags.Instance|BindingFlags.DeclaredOnly|BindingFlags.Public|BindingFlags.NonPublic;
            if (typeof(ActorBag).GetFields(flags).Length!=2 ||
                typeof(ActorBag).GetField("dict",flags)?.FieldType!=typeof(Dictionary<string,ResourceContainer>) ||
                typeof(ActorBag).GetField("last_item_to_render",flags)?.FieldType!=typeof(string) ||
                typeof(CustomDataContainer<>).GetFields(flags).Length!=1) return false;
            for (Type c=typeof(ActorData); c!=null; c=c.BaseType)
                foreach (var f in c.GetFields(flags))
                {
                    var t=f.FieldType;
                    if (t.IsPrimitive || t.IsEnum || t==typeof(string)) continue;
                    if (c==typeof(ActorData) &&
                       (f.Name=="saved_items" && t==typeof(List<long>) ||
                        f.Name=="saved_traits" && t==typeof(List<string>) ||
                        f.Name=="inventory" && t==typeof(ActorBag))) continue;
                    if (c!=typeof(BaseSystemData)) return false;
                    if (f.Name=="past_names" && t==typeof(List<NameEntry>) ||
                        f.Name=="custom_data_flags" && t==typeof(HashSet<string>) ||
                        f.Name=="custom_data_int" && t==typeof(CustomDataContainer<int>) ||
                        f.Name=="custom_data_long" && t==typeof(CustomDataContainer<long>) ||
                        f.Name=="custom_data_float" && t==typeof(CustomDataContainer<float>) ||
                        f.Name=="custom_data_bool" && t==typeof(CustomDataContainer<bool>) ||
                        f.Name=="custom_data_string" && t==typeof(CustomDataContainer<string>)) continue;
                    return false;
                }
            foreach(var t in new[]{typeof(ResourceContainer),typeof(NameEntry)})
            {
                if(!t.IsValueType) return false;
                foreach(var f in t.GetFields(flags))
                    if(!f.FieldType.IsPrimitive && f.FieldType!=typeof(string))return false;
            }
            return true;
        }

        static readonly bool actorShape = CanCopyActors();

        // The game rents custom data dictionaries from an owner-thread pool.
        // Copy the container without calling its constructor and substitute a
        // normal private dictionary. No background rent or return is needed.
        static CustomDataContainer<T> Notes<T>(CustomDataContainer<T> value)
        {
            if (value==null) return null;
            var clone=(CustomDataContainer<T>)copy(value);
            if(value.dict!=null) clone.dict=new Dictionary<string,T>(value.dict,value.dict.Comparer);
            return clone;
        }

        static bool Standard<T>(T value) where T:class { return value==null || value.GetType()==typeof(T); }

        // A resident may become a full actor again. Live custom fields and
        // flags must come from the game's own pools on this thread, while a
        // frozen file snapshot uses private, independent dictionaries.
        static bool Ordinary<T>(CustomDataContainer<T> data)
        {
            return data==null || data.dict!=null && Standard(data.dict) &&
                data.dict.Comparer==EqualityComparer<string>.Default;
        }

        static CustomDataContainer<T> LiveNotes<T>(CustomDataContainer<T> source)
        {
            if(source==null)return null;
            var target=new CustomDataContainer<T>();
            foreach(var entry in source.dict) target[entry.Key]=entry.Value;
            return target;
        }

        internal static ActorData ForLedger(ActorData a)
        {
            if(a==null || a.from_db ||
                a.custom_data_flags!=null && (a.custom_data_flags.Count==0 ||
                    a.custom_data_flags.Comparer!=EqualityComparer<string>.Default) ||
                !Ordinary(a.custom_data_int) || !Ordinary(a.custom_data_long) ||
                !Ordinary(a.custom_data_float) || !Ordinary(a.custom_data_bool) ||
                !Ordinary(a.custom_data_string)) return null;
            return DetachedActor(a,true);
        }

        // Read only plain DTOs whose collection operations use the runtime
        // default comparer. Custom code, constructors on the native pool and
        // serializer fallbacks must stay on the owner thread.
        static bool PlainActor(ActorData a)
        {
            if(!actorShape || a==null || a.GetType()!=typeof(ActorData) ||
                !Known(a) || !Standard(a.inventory) ||
                !Ordinary(a.custom_data_int) || !Ordinary(a.custom_data_long) ||
                !Ordinary(a.custom_data_float) || !Ordinary(a.custom_data_bool) ||
                !Ordinary(a.custom_data_string))return false;
            if(a.custom_data_flags!=null && a.custom_data_flags.Comparer!=EqualityComparer<string>.Default)
                return false;
            var bag=a.inventory?.dict;
            if(bag!=null && (!Standard(bag) || bag.Comparer!=EqualityComparer<string>.Default))return false;
            return true;
        }

        internal static ActorData WorkerActor(ActorData a)
        {
            return PlainActor(a) ? DetachedActor(a,false) : null;
        }

        internal static ActorData ActorCopy(ActorData a)
        {
            return DetachedActor(a,false);
        }

        static ActorData DetachedActor(ActorData a,bool live,bool paged=false)
        {
            if(!actorShape || a==null || a.GetType()!=typeof(ActorData) ||
                !Known(a) || !Standard(a.saved_items) || !Standard(a.saved_traits) ||
                !Standard(a.inventory) || !Standard(a.inventory?.dict))
                return null;
            var data=(ActorData)copy(a);
            if(live)
            {
                data.past_names=a.past_names==null ? null : new List<NameEntry>(a.past_names);
                data.custom_data_int=LiveNotes(a.custom_data_int);
                data.custom_data_long=LiveNotes(a.custom_data_long);
                data.custom_data_float=LiveNotes(a.custom_data_float);
                data.custom_data_bool=LiveNotes(a.custom_data_bool);
                data.custom_data_string=LiveNotes(a.custom_data_string);
                data.custom_data_flags=null;
                if(a.custom_data_flags!=null)
                    foreach(var flag in a.custom_data_flags) data.addFlag(flag);
            }
            else if(paged)
            {
                if(a.custom_data_flags!=null)
                    data.custom_data_flags=new HashSet<string>(a.custom_data_flags,a.custom_data_flags.Comparer);
                ActorPage.Clear(data);
                return data;
            }
            else CopyHistory(a,data);
            if(a.saved_items!=null) data.saved_items=new List<long>(a.saved_items);
            if(a.saved_traits!=null) data.saved_traits=new List<string>(a.saved_traits);
            if(a.inventory!=null)
            {
                var stock=a.inventory.dict;
                data.inventory=new ActorBag {last_item_to_render=a.inventory.last_item_to_render,
                    dict=stock==null ? null : new Dictionary<string,ResourceContainer>(stock,stock.Comparer)};
            }
            return data;
        }

        static bool ItemField(JsonProperty p)
        {
            if (p.Ignored || !p.Readable) return true;
            switch (p.UnderlyingName)
            {
                case "id": case "name": case "custom_name": case "favorite":
                case "name_culture_id": case "created_time": case "died_time":
                case "past_names": case "custom_data_flags": case "custom_data_int":
                case "custom_data_long": case "custom_data_float": case "custom_data_string":
                case "custom_data_bool": case "durability": case "created_by_player":
                case "creator_id": case "creator_kingdom_id": case "by": case "from":
                case "kills": case "asset_id": case "material": case "modifiers": return true;
                default: return false;
            }
        }

        static bool Compatible(Type type)
        {
            if (copy == null || type != typeof(BuildingData) && type != typeof(FamilyData) && type != typeof(ItemData) && !Civic(type)) return false;
            if (Civic(type) && !CivicContracts(type)) return false;
            var contract = JsonHelper.writer.ContractResolver.ResolveContract(type) as JsonObjectContract;
            if (contract == null || contract.Converter != null || contract.ExtensionDataGetter != null ||
                contract.OnSerializingCallbacks.Count != 0 || contract.OnSerializedCallbacks.Count != 0) return false;
            foreach (var p in contract.Properties)
            {
                if (type == typeof(ItemData) && !ItemField(p)) return false;
                if (p.Converter != null || p.GetIsSpecified != null ||
                    (p.ShouldSerialize != null && (type != typeof(ItemData) || p.UnderlyingName != "modifiers")))
                    return false;
            }
            const BindingFlags flags = BindingFlags.Instance|BindingFlags.DeclaredOnly|BindingFlags.Public|BindingFlags.NonPublic;
            for (Type c = type; c != null; c = c.BaseType)
            {
                foreach (var field in c.GetFields(flags))
                {
                    var t = field.FieldType;
                    if (t.IsPrimitive || t.IsEnum || t == typeof(string)) continue;
                    if (c == typeof(BuildingData) && (field.Name == "books" || field.Name == "resources")) continue;
                    if (c == typeof(ItemData) && field.Name == "modifiers" && t == typeof(ListPool<string>)) continue;
                    if (KnownCivicProperty(field)) continue;
                    if (c != typeof(BaseSystemData)) return false;
                    switch (field.Name)
                    {
                        case "past_names": case "custom_data_flags":
                        case "custom_data_int": case "custom_data_long": case "custom_data_float":
                        case "custom_data_string": case "custom_data_bool": break;
                        default: return false;
                    }
                }
            }
            return true;
        }

        // Hash-set and dictionary copies retain enumeration order. Copy the
        // members before the world is resumed, including uncommon history
        // and mod fields, so the writer never reads the live game's pools.
        static bool Known(BaseSystemData row)
        {
            return Standard(row.past_names) && Standard(row.custom_data_flags) &&
                Standard(row.custom_data_int) && Standard(row.custom_data_long) &&
                Standard(row.custom_data_float) && Standard(row.custom_data_bool) &&
                Standard(row.custom_data_string);
        }

        static void CopyNamesAndFlags(BaseSystemData row, BaseSystemData data)
        {
            if (row.past_names!=null) data.past_names=new List<NameEntry>(row.past_names);
            if (row.custom_data_flags!=null)
                data.custom_data_flags=new HashSet<string>(row.custom_data_flags,row.custom_data_flags.Comparer);
        }

        static void CopyHistory(BaseSystemData row, BaseSystemData data)
        {
            CopyNamesAndFlags(row,data);
            data.custom_data_int=Notes(row.custom_data_int);
            data.custom_data_long=Notes(row.custom_data_long);
            data.custom_data_float=Notes(row.custom_data_float);
            data.custom_data_bool=Notes(row.custom_data_bool);
            data.custom_data_string=Notes(row.custom_data_string);
        }

        static bool KnownFields(Type type, params string[] names)
        {
            var contract=JsonHelper.writer.ContractResolver.ResolveContract(type) as JsonObjectContract;
            if (contract==null || contract.Converter!=null || contract.ExtensionDataGetter!=null ||
                contract.OnSerializingCallbacks.Count!=0 || contract.OnSerializedCallbacks.Count!=0) return false;
            int count=0;
            foreach (var p in contract.Properties)
            {
                if (p.Ignored || !p.Readable) continue;
                if (p.Converter!=null || p.ShouldSerialize!=null || p.GetIsSpecified!=null ||
                    Array.IndexOf(names,p.UnderlyingName)<0) return false;
                count++;
            }
            return count==names.Length;
        }

        static bool KnownBuildings()
        {
            return KnownFields(typeof(StorageBooks),"list_books") &&
                KnownFields(typeof(CityResources),"saved_resources") &&
                KnownFields(typeof(CityStorageSlot),"id","amount");
        }

        static bool CopyStores(BuildingData source,BuildingData data)
        {
            var library=source.books;
            if (library!=null)
            {
                if (!Standard(library) || !Standard(library.list_books)) return false;
                data.books=new StorageBooks {
                    list_books=library.list_books==null ? null : new List<long>(library.list_books)
                };
            }
            var storage=source.resources;
            if (storage==null) return true;
            var records=storage.saved_resources;
            if (!Standard(storage) || !Standard(records)) return false;
            // Never copy the unrecorded live food indices or asset cache.
            data.resources=new CityResources();
            if (records==null) return true;
            var stocks=data.resources.saved_resources=new List<CityStorageSlot>(records.Count);
            foreach (var slot in records)
            {
                if (!Standard(slot)) return false;
                stocks.Add(slot==null ? null : new CityStorageSlot(slot.id) { amount=slot.amount });
            }
            return true;
        }

        static object Detach(BaseSystemData row, bool stores,ZonePoint[][] pages=null,int index=0)
        {
            if (!actorShape || !Known(row)) return null;
            BaseSystemData result;
            if (row is ItemData item)
            {
                if (item.modifiers==null) return null;
                var weapon=new ItemData {
                    id=item.id, name=item.name, custom_name=item.custom_name, favorite=item.favorite,
                    name_culture_id=item.name_culture_id, created_time=item.created_time, died_time=item.died_time,
                    durability=item.durability, created_by_player=item.created_by_player, by=item.by, from=item.from,
                    kills=item.kills, asset_id=item.asset_id, material=item.material,
                    creator_id=item.creator_id, creator_kingdom_id=item.creator_kingdom_id
                };
                for (int i=0;i<item.modifiers.Count;i++) weapon.modifiers.Add(item.modifiers[i]);
                result=weapon;
            }
            else
            {
                result=(BaseSystemData)copy(row);
                if (row is MetaObjectData && Civic(row.GetType()) && !CopyCivic(row,result,pages,index)) return null;
                if (row is BuildingData b && (b.resources!=null || b.books!=null) &&
                    (!stores || !CopyStores(b,(BuildingData)result))) return null;
            }
            CopyHistory(row,result);
            return result;
        }

        // Tile rows are populated by the game's run-length encoder. Copy the
        // values before returning so even a later edit to the SavedMap is safe.
        internal static ResidentSection Grid(int[][] source)
        {
            if (source == null || source.Length < 32) return null;
            var page=ResidentTerrain.Copy(source);
            if(page!=null)
            {
                var compact=new ResidentSection(1,false){grid=true};
                compact.entries[0]=page;
                return compact;
            }
            var result = new ResidentSection(source.Length,false) { grid=true };
            for (int i=0; i<source.Length; i++)
                if (source[i] != null)
                    result.entries[i] = source[i].Clone();
            return result;
        }

        internal static ResidentSection Capture<T>(List<T> source) where T : BaseSystemData
        {
            return Partition(source,null);
        }

        // Copy disjoint runs of vanilla scalar records first. A custom comparer,
        // pool, history list or mutable storage is always handled on the owner.
        // A single join for independent arrays in the same saved frame.
        // Complete custom rows on the owner only after all readers stop.
        internal sealed class CaptureGroup
        {
            struct Range
            {
                internal int Count;
                internal Action<int> Copy;
                internal Action<bool> Finish;
            }
            readonly List<Range> ranges=new List<Range>(3);
            bool started;
            int tables;
            internal void Add(int count,Action<int> copy,Action<bool> finish)
            {
                if(started)throw new InvalidOperationException("Late snapshot table");
                ranges.Add(new Range { Count=count,Copy=copy,Finish=finish });
                tables+=count;
            }

            internal bool Execute(int count,Action<int> vitals,Action owner,Func<int,Action<int>,Action,bool> submit)
            {
                if(started)throw new InvalidOperationException("Snapshot already submitted");
                started=true;
                bool ran=submit!=null && tables+count>0 && submit(count+tables,index=>
                {
                    if(index>=tables) { vitals(index-tables); return; }
                    for(int i=0;i<ranges.Count;i++)
                    {
                        var r=ranges[i];
                        if(index<r.Count) { r.Copy(index); return; }
                        index-=r.Count;
                    }
                    throw new InvalidDataException("Bad snapshot stripe");
                },owner);
                if(!ran)
                {
                    for(int i=0;i<count;i++)vitals(i);
                    owner?.Invoke();
                }
                for(int i=0;i<ranges.Count;i++)ranges[i].Finish(ran);
                ranges.Clear();
                return ran;
            }
        }

        internal static ResidentSection Partition<T>(List<T> source,
            Func<int,Action<int>,Action,bool> submit) where T : BaseSystemData
        {
            if(submit==null) return Prepare(source,null);
            var group=new CaptureGroup();
            var result=Prepare(source,group);
            group.Execute(0,null,null,submit);
            return result;
        }

        internal static ResidentSection Prepare<T>(List<T> source,CaptureGroup group) where T : BaseSystemData
        {
            // Detach small tables as well. A family record can carry a large
            // history even when there are fewer than 1024 families. Only the
            // stripe scheduler needs a minimum useful amount of work.
            if (source == null || source.Count == 0 || source.GetType() != typeof(List<T>) ||
                source.Count > 240000 || !Compatible(typeof(T))) return null;
            bool stores = typeof(T) == typeof(BuildingData) && KnownBuildings();
            var result = new ResidentSection(source.Count, typeof(T) == typeof(ItemData));
            if(group!=null && actorShape && source.Count>=8 && Civic(typeof(T)))
            {
                // The section is attached to the frame before dispatch. A worker
                // may fill only its private slots. The source is held until join.
                if(typeof(T)==typeof(CityData))result.zonePages=new ZonePoint[source.Count][];
                int parts=Math.Min(32,(source.Count+7)/8);
                var counts=new int[parts];
                group.Add(parts,p=>
                {
                    int n=0,stop=(p+1)*source.Count/parts;
                    for(int i=p*source.Count/parts;i<stop;i++)
                    {
                        var v=source[i];
                        if(v==null || v.GetType()!=typeof(T) || !Known(v) ||
                            v.custom_data_flags!=null && v.custom_data_flags.Comparer!=EqualityComparer<string>.Default ||
                            !Ordinary(v.custom_data_int) || !Ordinary(v.custom_data_long) ||
                            !Ordinary(v.custom_data_float) || !Ordinary(v.custom_data_bool) ||
                            !Ordinary(v.custom_data_string))continue;
                        var item=Detach(v,false,result.zonePages,i);
                        if(item==null)continue;
                        result.entries[i]=item;
                        n++;
                    }
                    counts[p]=n;
                },ran=>
                {
                    if(ran)
                    {
                        foreach(int n in counts)result.ScalarRows+=n;
                        result.Copied=result.ScalarRows;
                    }
                    if(result.Copied!=source.Count)result.Complete(source,false);
                });
            }
            else if (group!=null && actorShape && source.Count>=256 &&
                (typeof(T)==typeof(BuildingData) || typeof(T)==typeof(FamilyData) || typeof(T)==typeof(ItemData)))
            {
                int parts=Math.Min(Page.Stripes,(source.Count+511)/512);
                var counts=new int[parts];
                bool gear=typeof(T)==typeof(ItemData);
                bool pack=gear || (typeof(T)==typeof(BuildingData) && PlainHouses());
                if(pack)result.leases=new Page[parts];
                Action<int> run = p =>
                {
                    int n=0;
                    int end=(p+1)*source.Count/parts;
                    int begin=p*source.Count/parts;
                    Page page=pack ? (result.leases[p]=new Page(p,begin,end,gear)) : null;
                    for (int i=begin; i<end; i++)
                    {
                        var v=source[i];
                        if (v==null || v.GetType()!=typeof(T) || v.past_names!=null ||
                            v.custom_data_flags!=null || v.custom_data_int!=null || v.custom_data_long!=null ||
                            v.custom_data_float!=null || v.custom_data_bool!=null || v.custom_data_string!=null ||
                            (v is BuildingData b && (b.books!=null || b.resources!=null))) continue;
                        if (gear)
                        {
                            var weapon=(ItemData)(object)v;
                            if(weapon.modifiers==null)continue;
                            page.Gear[i-begin].Read(weapon);
                            result.entries[i]=page;
                        }
                        else if(pack)
                        {
                            page.Houses[i-begin].Read((BuildingData)(object)v);
                            result.entries[i]=page;
                        }
                        else result.entries[i]=copy(v);
                        n++;
                    }
                    counts[p]=n;
                };
                group.Add(parts,run,ran=>
                {
                    if(ran)
                    {
                        foreach(var n in counts) result.ScalarRows+=n;
                        result.Copied=result.ScalarRows;
                        if(pack) result.PackedRows=result.ScalarRows;
                    }
                    if(result.Copied!=source.Count) result.Complete(source,stores);
                });
            }
            else result.Complete(source,stores);
            return result;
        }

        void Complete<T>(List<T> source,bool stores) where T : BaseSystemData
        {
            using (var text = new StringWriter(CultureInfo.InvariantCulture))
            {
                for (int i=0; i<source.Count; i++)
                {
                    var row = source[i];
                    if (row == null || entries[i]!=null) continue;
                    if (row.GetType() == typeof(T) && (entries[i] = Detach(row,stores)) != null)
                    {
                        Copied++;
                    }
                    else
                    {
                        text.GetStringBuilder().Clear();
                        using (var json = new JsonTextWriter(text) { CloseOutput=false })
                            JsonHelper.writer.Serialize(json,row);
                        entries[i] = new JRaw(text.ToString());
                    }
                }
            }
        }

        // The UTF-8 encoder and JSON escape scratch belong to one map.
        // An unusually large value is allowed, but not retained. Json.NET
        // can rent a new slice before returning its previous one.
        internal sealed class Encoder : StreamWriter, IArrayPool<char>
        {
            char[] spare;
            internal Encoder(Stream stream,int size)
                : base(stream,new UTF8Encoding(false,true),size,true) { }

            public char[] Rent(int minimumLength)
            {
                var old=spare;
                if(old==null || old.Length<minimumLength)return new char[minimumLength];
                spare=null;
                return old;
            }

            public void Return(char[] data)
            {
                if(data!=null && data.Length<=131072 && (spare==null || data.Length>spare.Length))
                    spare=data;
            }

            internal JsonTextWriter BeginValue()
            {
                return new JsonTextWriter(this){CloseOutput=false,ArrayPool=this};
            }
        }

        internal void Write(Stream destination)
        {
            using(var writer=new Encoder(destination,4096))
                WriteTo(writer);
        }

        // The map writer enters at a byte boundary and may immediately
        // resume raw stream output. JSON state is still local to each field.
        internal void WriteTo(Encoder writer)
        {
            Emit(writer);
            writer.Flush();
        }

        void Emit(Encoder writer)
        {
            var destination=writer.BaseStream;
            // A second writer must not access arrays already returned to the pool.
            var rows = System.Threading.Interlocked.Exchange(ref entries, null);
            if (rows == null) throw new InvalidOperationException("Section already encoded");
            var coordinates=zonePages;
            zonePages=null;
            if(history)
            {
                // Same field order and default quoting as the
                // original CustomDataContainerConverter. No live serializer.
                using(var json=writer.BeginValue())
                {
                    if(rows[0] is Dictionary<string,object> table)
                    {
                        // Only byte[] is raw. Standard Base64 contains no JSON
                        // escapes. Full input chunks end on a three-byte boundary,
                        // leaving padding only in the last piece of each page.
                        const int chunk=3072;
                        char[] scratch=null;
                        json.WriteStartObject();
                        foreach(var pair in table)
                        {
                            json.WritePropertyName(pair.Key);
                            if(pair.Value is byte[] block)
                            {
                                if(scratch==null)scratch=new char[chunk/3*4];
                                // Let JSON.NET handle the object state and delimiter.
                                json.WriteRawValue("");
                                writer.Write('"');
                                for(int i=0;i<block.Length;i+=chunk)
                                {
                                    int n=Convert.ToBase64CharArray(block,i,Math.Min(chunk,block.Length-i),scratch,0);
                                    writer.Write(scratch,0,n);
                                }
                                writer.Write('"');
                            }
                            else json.WriteValue((string)pair.Value);
                        }
                        json.WriteEndObject();
                    }
                    else
                    {
                        var codec=new JsonSerializer { DefaultValueHandling=DefaultValueHandling.IgnoreAndPopulate };
                        codec.Serialize(json,rows[0],typeof(Dictionary<string,string>));
                    }
                }
                return;
            }
            // Preserve null and empty rows. Avoid an IEnumerable<object>
            // traversal and a boxed number for every terrain run.
            if(grid)
            {
                if(rows.Length==1 && rows[0] is ResidentTerrain page)
                {
                    page.Write(writer);
                    return;
                }
                using(var json=writer.BeginValue())
                {
                    json.WriteStartArray();
                    for(int i=0;i<rows.Length;i++)
                    {
                        var row=(int[])rows[i];
                        if(row==null) { json.WriteNull(); continue; }
                        json.WriteStartArray();
                        for(int j=0;j<row.Length;j++)json.WriteValue(row[j]);
                        json.WriteEndArray();
                    }
                    json.WriteEndArray();
                }
                return;
            }
            if(indices)
            {
                using(var json=writer.BeginValue())
                {
                    json.WriteStartArray();
                    foreach(int id in (int[])rows[0])json.WriteValue(id);
                    json.WriteEndArray();
                }
                return;
            }
            if (text)
            {
                if(ResidentLiteral.TryWrite(destination,(string)rows[0]))return;
                using(var json=writer.BeginValue())
                    json.WriteValue((string)rows[0]);
                return;
            }
            var serializer = new JsonSerializer { DefaultValueHandling = DefaultValueHandling.IgnoreAndPopulate };
            try
            {
                using(var json=writer.BeginValue())
                    if (coordinates!=null) WriteCities(serializer,json,rows,coordinates);
                    else if (PackedRows>0) WritePages(serializer,json,rows);
                    else serializer.Serialize(json,rows);
            }
            finally
            {
                var owned=leases;
                leases=null;
                if(owned!=null)
                    foreach(var page in owned)page?.Release();
                if (pooled)
                    for (int i=0; i<rows.Length; i++)
                        if (rows[i] is ItemData item) item.modifiers.Dispose();
            }
        }
    }
}
