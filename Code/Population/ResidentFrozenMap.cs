using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        interface ISection
        {
            ResidentSection Value { get; }
        }

        [JsonConverter(typeof(SectionConverter))]
        sealed class Slot<T> : List<T>, ISection
        {
            public ResidentSection Value { get; }
            internal Slot(ResidentSection data) { Value = data; }
        }

        // Use an ordinary empty array only as a private two-byte insertion
        // point. The background writer substitutes the dictionary object.
        [JsonConverter(typeof(SectionConverter))]
        sealed class HistorySlot : CustomDataContainer<string>, ISection
        {
            public ResidentSection Value { get; }
            internal HistorySlot(ResidentSection section) { Value=section; }
        }

        sealed class SectionConverter : JsonConverter
        {
            public SectionConverter() { }
            public override bool CanRead { get { return false; } }
            public override bool CanConvert(Type type) { return typeof(ISection).IsAssignableFrom(type); }
            public override object ReadJson(JsonReader r,Type t,object prior,JsonSerializer serializer)
            { throw new NotSupportedException(); }

            public override void WriteJson(JsonWriter writer,object value,JsonSerializer serializer)
            {
                if (!(writer is FrameWriter frame)) throw new InvalidDataException("Unexpected section writer");
                frame.Reserve(((ISection)value).Value);
            }
        }

        // All offsets refer to value positions in this private, temporary
        // buffer. Only the owner may serialize objects with mutable children.
        sealed class FrameWriter : JsonTextWriter
        {
            readonly MemoryStream data;
            readonly AutoList expected;
            internal int Offset { get; private set; }

            internal FrameWriter(StreamWriter text, MemoryStream data, AutoList expected) : base(text)
            {
                this.data = data;
                this.expected = expected;
            }

            internal readonly List<ResidentSection> Sections = new List<ResidentSection>(22);
            internal readonly List<ResidentSection> Grids = new List<ResidentSection>(2);
            ResidentSection tiles, amounts;

            // Long map and history strings are immutable. Store the complete
            // value, including control characters, for the background writer.
            // Strings with custom quoting stay on the game serializer.
            public override void WriteValue(string value)
            {
                if (value==null || value.Length<4096 || QuoteChar!='"' ||
                    StringEscapeHandling!=StringEscapeHandling.Default || Formatting!=Formatting.None)
                {
                    base.WriteValue(value);
                    return;
                }
                base.WriteValue(string.Empty);
                Flush();
                var part=ResidentSection.Text(value,checked((int)data.Length)-2);
                (Offset==0 ? Grids : Sections).Add(part);
            }

            // Only inspect native top-level array properties. Never search
            // the resulting JSON for text or modify the global serializer.
            public override void WriteStartArray()
            {
                ResidentSection section = null;
                if (Top == 1 && (tiles != null || amounts != null))
                {
                    if (Path == nameof(SavedMap.tileArray)) section = tiles;
                    else if (Path == nameof(SavedMap.tileAmounts)) section = amounts;
                }
                base.WriteStartArray();
                if (section == null) return;
                if (Offset != 0 || section.Offset != 0) throw new InvalidDataException("Unexpected tile array");
                Flush();
                section.Offset = checked((int)data.Length)-1;
                Grids.Add(section);
            }

            internal void Reserve(ResidentSection section)
            {
                if (section.Offset != 0) throw new InvalidDataException("Invalid section order");
                WriteStartArray();
                Flush();
                section.Offset = checked((int)data.Length)-1;
                // Cities appear before the actor roster in the vanilla map.
                (Offset == 0 ? Grids : Sections).Add(section);
                WriteEndArray();
            }

            ResidentSection housesCopy, familyCopy, itemCopy;
            ResidentSection relationsCopy,alliancesCopy,warsCopy,plotsCopy;
            ResidentSection booksCopy,languagesCopy,subspeciesCopy;
            ResidentSection citiesCopy, kingdomsCopy, clansCopy, armiesCopy, culturesCopy, religionsCopy;
            internal int SplitCivic { get { return (citiesCopy?.ScalarRows??0)+(kingdomsCopy?.ScalarRows??0)+(clansCopy?.ScalarRows??0)+
                (armiesCopy?.ScalarRows??0)+(culturesCopy?.ScalarRows??0)+(religionsCopy?.ScalarRows??0)+
                (relationsCopy?.ScalarRows??0)+(alliancesCopy?.ScalarRows??0)+
                (warsCopy?.ScalarRows??0)+(plotsCopy?.ScalarRows??0)+
                (booksCopy?.ScalarRows??0)+(languagesCopy?.ScalarRows??0)+(subspeciesCopy?.ScalarRows??0); } }
            internal bool AllowActorRows { get; private set; }
            internal int SplitItems { get { return itemCopy?.ScalarRows ?? 0; } }
            internal int PackedBuildings { get { return housesCopy?.PackedRows ?? 0; } }
            internal int PackedItems { get { return itemCopy?.PackedRows ?? 0; } }

            // Ordinary item rows only use simple data accessors and the
            // thread-safe shared array pool. Keep patched access on the owner.
            static bool PlainAccess()
            {
                foreach (var method in HarmonyLib.Harmony.GetAllPatchedMethods())
                {
                    var t=method.DeclaringType;
                    if (t==typeof(ActorData) || t==typeof(ActorBag) || t==typeof(CustomDataContainerConverter) ||
                        t==typeof(CityData) || t==typeof(KingdomData) || t==typeof(ClanData) ||
                        t==typeof(ArmyData) || t==typeof(CultureData) || t==typeof(ReligionData) ||
                        t==typeof(DiplomacyRelationData) ||
                        t==typeof(AllianceData) ||
                        t==typeof(WarData) ||
                        t==typeof(PlotData) || t==typeof(BookData) || t==typeof(SubspeciesData) || t==typeof(ChromosomeData) ||
                        t==typeof(LanguageData) || t==typeof(LanguageStructure) || t==typeof(StructureSettings) ||
                        t==typeof(ArticleSettings) || t==typeof(PrefixesSettings) || t==typeof(SuffixesSettings) ||
                        t==typeof(CityEquipment) || t==typeof(LeaderEntry) || t==typeof(ZoneData) ||
                        (t!=null && t.IsGenericType && t.GetGenericTypeDefinition()==typeof(CustomDataContainer<>)) ||
                        t==typeof(ItemData) || t==typeof(BaseSystemData) || t==typeof(BaseObjectData) ||
                        t==typeof(BuildingData) ||
                        (t!=null && t.IsGenericType && t.GetGenericTypeDefinition()==typeof(ListPool<>)))
                        return false;
                }
                return true;
            }
            internal int SplitRows { get { return (housesCopy?.ScalarRows ?? 0) + (familyCopy?.ScalarRows ?? 0); } }

            // Called before the roster workers claim the capture pool.
            internal ResidentSection.CaptureGroup PrepareRows(SavedMap map)
            {
                var group=new ResidentSection.CaptureGroup();
                bool plain=PlainAccess();
                AllowActorRows=plain;
                if(plain)
                {
                    if(map.cities!=null && map.cities.Count>=8)
                        citiesCopy=ResidentSection.Prepare(map.cities,group);
                    if(map.kingdoms!=null && map.kingdoms.Count>=8)
                        kingdomsCopy=ResidentSection.Prepare(map.kingdoms,group);
                    if(map.clans!=null && map.clans.Count>=8)
                        clansCopy=ResidentSection.Prepare(map.clans,group);
                    if(map.armies!=null && map.armies.Count>=8)
                        armiesCopy=ResidentSection.Prepare(map.armies,group);
                    if(map.relations!=null && map.relations.Count!=0)
                        relationsCopy=ResidentSection.Prepare(map.relations,group);
                    if(map.alliances!=null && map.alliances.Count!=0)
                        alliancesCopy=ResidentSection.Prepare(map.alliances,group);
                    if(map.wars!=null && map.wars.Count!=0)
                        warsCopy=ResidentSection.Prepare(map.wars,group);
                    if(map.plots!=null && map.plots.Count!=0)
                        plotsCopy=ResidentSection.Prepare(map.plots,group);
                    if(map.books!=null && map.books.Count!=0)
                        booksCopy=ResidentSection.Prepare(map.books,group);
                    if(map.languages!=null && map.languages.Count!=0)
                        languagesCopy=ResidentSection.Prepare(map.languages,group);
                    if(map.subspecies!=null && map.subspecies.Count!=0)
                        subspeciesCopy=ResidentSection.Prepare(map.subspecies,group);
                    if(map.cultures!=null && map.cultures.Count>=8)
                        culturesCopy=ResidentSection.Prepare(map.cultures,group);
                    if(map.religions!=null && map.religions.Count>=8)
                        religionsCopy=ResidentSection.Prepare(map.religions,group);
                }
                if (plain && map.buildings!=null && map.buildings.Count>=256)
                    housesCopy=ResidentSection.Prepare(map.buildings,group);
                if (map.families!=null && map.families.Count>=256)
                    familyCopy=ResidentSection.Prepare(map.families,group);
                if (plain && map.items!=null && map.items.Count>=256)
                    itemCopy=ResidentSection.Prepare(map.items,group);
                return group;
            }

            internal ResidentHistoryStrings.Pending Pending;
            internal int HistoryRows { get; private set; }
            internal void Frame(SavedMap map)
            {
                var ids = map.tileArray;
                var sizes = map.tileAmounts;
                tiles = ResidentSection.Grid(ids);
                amounts = ResidentSection.Grid(sizes);
                var oldFire=map.fire;
                var oldEaters=map.conwayEater;
                var oldCreators=map.conwayCreator;
                var oldIce=map.frozen_tiles;
                var fire=ResidentSection.Indices(oldFire);
                var eaters=ResidentSection.Indices(oldEaters);
                var creators=ResidentSection.Indices(oldCreators);
                var ice=ResidentSection.Indices(oldIce);
                var houses = map.buildings;
                var lines = map.families;
                var equipment = map.items;
                var oldcities = map.cities;
                var cities = citiesCopy ?? ResidentSection.Capture(oldcities);
                var oldkingdoms = map.kingdoms;
                var kingdoms = kingdomsCopy ?? ResidentSection.Capture(oldkingdoms);
                var oldclans = map.clans;
                var clans = clansCopy ?? ResidentSection.Capture(oldclans);
                var oldarmies = map.armies;
                var oldrelations=map.relations;
                var oldalliances=map.alliances;
                var oldwars=map.wars;
                var oldplots=map.plots;
                var oldbooks=map.books;
                var oldlanguages=map.languages;
                var oldsubspecies=map.subspecies;
                var armies = armiesCopy ?? ResidentSection.Capture(oldarmies);
                var oldcultures = map.cultures;
                var cultures = culturesCopy ?? ResidentSection.Capture(oldcultures);
                var oldreligions = map.religions;
                var religions = religionsCopy ?? ResidentSection.Capture(oldreligions);
                var items = itemCopy ?? ResidentSection.Capture(equipment);
                var buildings = housesCopy ?? ResidentSection.Capture(houses);
                var families = familyCopy ?? ResidentSection.Capture(lines);
                var stats=map.mapStats;
                var copy=ResidentSection.WithHistory(stats,out var history,Pending);
                HistorySlot slot=null;
                try
                {
                    if(history!=null)
                    {
                        slot=new HistorySlot(history);
                        copy.custom_data.custom_data_string=slot;
                        map.mapStats=copy;
                        HistoryRows=history.Copied;
                    }
                    if (tiles != null) map.tileArray = Array.Empty<int[]>();
                    if (amounts != null) map.tileAmounts = Array.Empty<int[]>();
                    if(fire!=null)map.fire=new Slot<int>(fire);
                    if(eaters!=null)map.conwayEater=new Slot<int>(eaters);
                    if(creators!=null)map.conwayCreator=new Slot<int>(creators);
                    if(ice!=null)map.frozen_tiles=new Slot<int>(ice);
                    if (buildings != null) map.buildings = new Slot<BuildingData>(buildings);
                    if (families != null) map.families = new Slot<FamilyData>(families);
                    if (cities != null) map.cities = new Slot<CityData>(cities);
                    if (kingdoms != null) map.kingdoms = new Slot<KingdomData>(kingdoms);
                    if (clans != null) map.clans = new Slot<ClanData>(clans);
                    if (armies != null) map.armies = new Slot<ArmyData>(armies);
                    if(relationsCopy!=null)map.relations=new Slot<DiplomacyRelationData>(relationsCopy);
                    if(alliancesCopy!=null)map.alliances=new Slot<AllianceData>(alliancesCopy);
                    if(warsCopy!=null)map.wars=new Slot<WarData>(warsCopy);
                    if(plotsCopy!=null)map.plots=new Slot<PlotData>(plotsCopy);
                    if(booksCopy!=null)map.books=new Slot<BookData>(booksCopy);
                    if(languagesCopy!=null)map.languages=new Slot<LanguageData>(languagesCopy);
                    if(subspeciesCopy!=null)map.subspecies=new Slot<SubspeciesData>(subspeciesCopy);
                    if (cultures != null) map.cultures = new Slot<CultureData>(cultures);
                    if (religions != null) map.religions = new Slot<ReligionData>(religions);
                    if (items != null) map.items = new Slot<ItemData>(items);
                    JsonHelper.writer.Serialize(this,map);
                    Flush();
                    if (tiles != null && tiles.Offset == 0 || amounts != null && amounts.Offset == 0 ||
                        fire!=null && fire.Offset==0 || eaters!=null && eaters.Offset==0 ||
                        creators!=null && creators.Offset==0 || ice!=null && ice.Offset==0 ||
                        buildings != null && buildings.Offset == 0 || families != null && families.Offset == 0 ||
                        cities != null && cities.Offset == 0 ||
                        kingdoms != null && kingdoms.Offset == 0 ||
                        clans != null && clans.Offset == 0 ||
                        armies != null && armies.Offset == 0 ||
                        relationsCopy!=null && relationsCopy.Offset==0 ||
                        alliancesCopy!=null && alliancesCopy.Offset==0 ||
                        warsCopy!=null && warsCopy.Offset==0 ||
                        plotsCopy!=null && plotsCopy.Offset==0 ||
                        booksCopy!=null && booksCopy.Offset==0 ||
                        languagesCopy!=null && languagesCopy.Offset==0 ||
                        subspeciesCopy!=null && subspeciesCopy.Offset==0 ||
                        cultures != null && cultures.Offset == 0 ||
                        religions != null && religions.Offset == 0 ||
                        items != null && items.Offset == 0 || history != null && history.Offset == 0)
                        throw new InvalidDataException("Native section not captured");
                }
                finally
                {
                    map.mapStats=stats;
                    map.tileArray = ids;
                    map.tileAmounts = sizes;
                    map.fire=oldFire;
                    map.conwayEater=oldEaters;
                    map.conwayCreator=oldCreators;
                    map.frozen_tiles=oldIce;
                    map.buildings = houses;
                    map.families = lines;
                    map.cities = oldcities;
                    map.kingdoms = oldkingdoms;
                    map.clans = oldclans;
                    map.armies = oldarmies;
                    map.relations=oldrelations;
                    map.alliances=oldalliances;
                    map.wars=oldwars;
                    map.plots=oldplots;
                    map.books=oldbooks;
                    map.languages=oldlanguages;
                    map.subspecies=oldsubspecies;
                    map.cultures = oldcultures;
                    map.religions = oldreligions;
                    map.items = equipment;
                    slot?.Dispose();
                }
            }

            internal void Reserve(AutoList list)
            {
                if (list != expected || Offset != 0) throw new InvalidDataException("Unexpected roster");
                WriteStartArray();
                Flush();
                Offset = checked((int)data.Length);
                WriteEndArray();
            }
        }

        internal sealed class FrozenMap
        {
            // These references point only at a private copy of the vitals
            // and read-only pages of immutable names and packed values.
            // Clone only recognized native rows. Unknown layouts use owner-side JSON.
            sealed class Batch
            {
                internal readonly ReadLease Lease = new ReadLease();
                internal long City, Realm;
                internal Compact[][] Pages;
                internal SavedVitals[] Bodies;
                internal int First,Length;
                internal HashSet<int> Single;
                internal int[] Exceptions;
                internal object[] Records;
            }

            SavedVitals.Arena borrowed;
            internal bool Reused { get { return CachedRows>0; } }
            internal int CachedRows { get; private set; }
            volatile bool released;
            readonly Batch[] batches;
            readonly ResidentIndex<Resident>.Presence partners;
            readonly object[] native;
            ResidentSection.ActorPage[] pages;
            internal int Detached { get; private set; }
            internal int SplitActors { get; private set; }
            internal int SplitRows { get; private set; }
            internal int SplitCivic { get; private set; }
            internal int SplitItems { get; private set; }
            internal int PackedBuildings { get; private set; }
            internal int PackedItems { get; private set; }
            internal bool Released { get { return released; } }
            internal void Release()
            {
                if (released) return;
                // Capture, file preparation or encoding may have failed partway.
                foreach (var snap in batches) snap?.Lease.Close();
                System.Threading.Interlocked.Exchange(ref borrowed,null)?.Return();
                released = true;
            }
            readonly byte[] world;
            readonly int offset, length;
            readonly List<ResidentSection> grids, sections;
            internal int HistoryRows { get; private set; }
            internal int SectionRows
            {
                get { int rows=0; foreach (var s in sections) rows+=s.Copied;
                    foreach (var g in grids) rows+=g.Copied; return rows; }
            }
            readonly ResidentJsonWriter.Buffer buffer;
            readonly ActorData scratch;
            readonly ActorBag bag;
            readonly List<long> gear;
            readonly List<string> traits;
            readonly Notes.Scratch notes;
            internal readonly int Count;
            internal int Direct { get; private set; }

            internal int Filled { get; private set; }
            internal int Partitions { get; private set; }

            object FormatActor(StringWriter output, ActorData entry)
            {
                var copy=ResidentSection.ActorCopy(entry);
                if(copy!=null)
                {
                    Detached++;
                    return copy;
                }
                output.GetStringBuilder().Clear();
                using (var json = new JsonTextWriter(output) { CloseOutput=false })
                    JsonHelper.writer.Serialize(json,entry);
                return output.ToString();
            }

            void CaptureRoster(AutoList list,SavedMap map,FrameWriter frame)
            {
                // Publish only disjoint, aligned ranges. The owner establishes
                // each lease before a worker gets access to changing vitals.
                for (int i=0; i<batches.Length; i++)
                {
                    var b = list.Parts[i];
                    if (b.Offset!=Filled || b.Start+b.Count>b.Source.Count)
                        throw new InvalidDataException("Lost a town during capture");
                    var snap = batches[i] = new Batch {
                        City=b.City, Realm=b.Realm,
                        Single=b.Missing==null ? null : new HashSet<int>(b.Missing),
                        Exceptions=b.Exceptional==null ? Array.Empty<int>() : b.Exceptional.ToArray()
                    };
                    // Keep the lease reachable from Release even if sharing
                    // or any subsequent snapshot allocation throws.
                    snap.Pages=b.Source.Book.Share(snap.Lease,b.Count,b.Start);
                    snap.Records=snap.Exceptions.Length==0 ? Array.Empty<object>() : new object[snap.Exceptions.Length];
                    Filled+=b.Count;
                    Direct+=b.Count-snap.Exceptions.Length;
                }
                Filled+=native.Length;
                if (Filled!=Count || Direct>list.Deferred) throw new InvalidDataException("Partial snapshot");

                var cache=readyVitals;
                if(cache!=null && cache.TryRent(Math.Min(Count-native.Length,cache.Data.Length)))
                {
                    borrowed=cache;
                }
                var group=frame.PrepareRows(map);
                Action<int> copy = i =>
                {
                    var b = list.Parts[i];
                    // Allocate on the same lane as the copy. Zeroing every
                    // block on the owner used to delay both the page copies
                    // and the serializer. No writer sees a block before join.
                    var snap=batches[i];
                    if(borrowed==null)
                        snap.Bodies=SavedVitals.Capture(b.Source.Conditions,b.Start,b.Count);
                    else
                    {
                        snap.Bodies=borrowed.Store(b.Source.Conditions,b.Start,b.Count,b.Offset,out snap.First);
                    }
                    snap.Length=b.Count;
                };
                using (var output = new StringWriter(CultureInfo.InvariantCulture))
                {
                    bool split=frame.AllowActorRows && native.Length>=512;
                    if(split)
                    {
                        const int width=ResidentSection.ActorPage.Size;
                        int count=(native.Length+width-1)/width;
                        pages=new ResidentSection.ActorPage[count];
                        group.Add(count,part=>
                        {
                            var page=pages[part]=new ResidentSection.ActorPage();
                            int begin=part*width,end=Math.Min(begin+width,native.Length);
                            for(int i=begin;i<end;i++)
                                native[i]=page.Store(i-begin,list[i]);
                        },ran=>{ if(!ran)pages=null; });
                    }
                    Action finishPeople=()=>
                    {
                        // The worker path leaves every unknown object for
                        // the original serializer, in the original order.
                        for(int i=0;i<native.Length;i++)
                        {
                            if(native[i]==null)native[i]=FormatActor(output,list[i]);
                            else {Detached++;SplitActors++;}
                        }
                        for(int i=0;i<batches.Length;i++)
                        {
                            var snap=batches[i];
                            int offset=native.Length+list.Parts[i].Offset;
                            for(int j=0;j<snap.Records.Length;j++)
                                snap.Records[j]=FormatActor(output,list.Read(offset+snap.Exceptions[j],null,null));
                        }
                    };
                    Action serialize=()=>
                    {
                        frame.Frame(map);
                        if(!split)finishPeople();
                    };
                    // Frame only reserves table offsets and serializes the
                    // independent owner records. A section's entries remain
                    // private until Execute has joined and detached exceptions.
                    bool joined=group.Execute(batches.Length,copy,serialize,ResidentDispatch.RunCapture);
                    if(split)finishPeople();
                    HistoryRows=frame.HistoryRows;
                    SplitRows=frame.SplitRows;
                    SplitCivic=frame.SplitCivic;
                    SplitItems=frame.SplitItems;
                    PackedBuildings=frame.PackedBuildings;
                    PackedItems=frame.PackedItems;
                    for (int i=0;i<batches.Length;i++)
                        if (batches[i].Bodies==null || batches[i].Length!=list.Parts[i].Count ||
                            batches[i].First+batches[i].Length>batches[i].Bodies.Length)
                            throw new InvalidDataException("Incomplete resident vitals");
                    if(borrowed!=null)
                        foreach(var snap in batches)
                            if(ReferenceEquals(snap.Bodies,borrowed.Data))CachedRows+=snap.Length;
                    Partitions = joined ? batches.Length : 1;
                }
            }

            FrozenMap(AutoList list, SavedMap map, FrameWriter writer, MemoryStream stream)
            {
                Count = list.Total;
                batches = new Batch[list.Parts.Count];
                partners = list.Partners;
                native = new object[list.NativeCount];
                try
                {
                    CaptureRoster(list,map,writer);
                    var source = stream.GetBuffer();
                    int split = writer.Offset, size = checked((int)stream.Length);
                    if (split <= 0 || split >= size || source[split-1]!='[' || source[split]!=']')
                        throw new InvalidDataException("Missing actors array boundary");
                    world = source;
                    sections = writer.Sections;
                    grids = writer.Grids;
                    int prior = 0;
                    foreach (var g in grids)
                    {
                        int start = g.Offset;
                        if (start < prior || !g.ValidSlot(source,split))
                            throw new InvalidDataException("Invalid tile boundary");
                        prior = start+2;
                    }
                    prior = split+1;
                    foreach (var s in sections)
                    {
                        int start = s.Offset;
                        if (start < prior || !s.ValidSlot(source,size))
                            throw new InvalidDataException("Invalid section boundary");
                        prior = start+2;
                    }
                    offset = split;
                    length = size;
                    // The native constructors can take storage from Unity pools.
                    // All scratch state is constructed on the owner thread.
                    scratch = new ActorData();
                    bag = Compact.NewBag();
                    gear = new List<long>(16);
                    traits = new List<string>(16);
                    if (list.WithNotes || pages!=null) notes = new Notes.Scratch();
                    buffer = new ResidentJsonWriter.Buffer();
                }
                catch { Release(); throw; }
            }

            internal static FrozenMap Capture(SavedMap map, AutoList list,ResidentHistoryStrings.Pending history=null)
            {
                if (list == null || map.actors_data != list || !list.Metadata || map.mapStats.population != list.Total)
                    throw new InvalidDataException("Incomplete population metadata");
                using (var stream = new MemoryStream())
                using (var text = new StreamWriter(stream,new UTF8Encoding(false,true),65536,true))
                using (var writer = new FrameWriter(text,stream,list))
                {
                    writer.Pending=history;
                    return new FrozenMap(list,map,writer,stream);
                }
            }

            // No access to the world, Unity API, file paths or shared JSON
            // serializer. This instance is transferred to one writer exactly once.
            internal void Encode(Stream stream)
            {
                if (Released) throw new InvalidOperationException("Already encoded");
                try { Write(stream); }
                finally { Release(); }
            }

            void WriteActor(JsonSerializer serializer,object entry)
            {
                if(entry is string raw) buffer.Write(raw);
                else
                    using(var json=new JsonTextWriter(buffer){CloseOutput=false})
                        serializer.Serialize(json,(ActorData)entry);
            }

            void FlushBlock(StreamWriter output)
            {
                if (buffer.Used<262144) return;
                output.Write(buffer.Text,0,buffer.Used);
                buffer.Used=0;
            }

            void Write(Stream stream)
            {
                using (var output = new ResidentSection.Encoder(stream,65536))
                {
                    int begin = 0;
                    foreach (var g in grids)
                    {
                        stream.Write(world,begin,g.Offset-begin);
                        g.WriteTo(output);
                        begin = g.Offset+2;
                    }
                    stream.Write(world,begin,offset-begin);
                    int emitted = 0;
                    var serializer=new JsonSerializer { DefaultValueHandling=DefaultValueHandling.IgnoreAndPopulate };
                    for(int i=0;i<native.Length;i++)
                    {
                        if (emitted++>0) buffer.Write(',');
                        const int width=ResidentSection.ActorPage.Size;
                        var entry=native[i];
                        if(pages!=null && entry is ActorData data && pages[i/width].Fill(i%width,data,notes))
                        {
                            try { WriteActor(serializer,entry); }
                            finally { ResidentSection.ActorPage.Clear(data); }
                        }
                        else WriteActor(serializer,entry);
                        FlushBlock(output);
                    }
                    pages=null;
                    foreach (var snap in batches)
                    {
                        int cursor=0;
                        for (int i=0; i<snap.Length; i++)
                        {
                            if (emitted++>0) buffer.Write(',');
                            if (cursor<snap.Exceptions.Length && snap.Exceptions[cursor]==i)
                                WriteActor(serializer,snap.Records[cursor++]);
                            else
                            {
                                ref readonly var cell = ref snap.Pages[i/RegisterBook.Size][i%RegisterBook.Size];
                                cell.Fill(scratch,snap.City,snap.Realm,snap.Bodies[snap.First+i].Expand(),traits,bag,gear,notes,true);
                                if (scratch.lover>=0 && (partners!=null ? !partners.Contains(scratch.lover) :
                                    snap.Single!=null && snap.Single.Contains(i))) scratch.lover=-1;
                                buffer.RecordNamed(scratch,cell.Label);
                            }
                            FlushBlock(output);
                        }
                        if (cursor!=snap.Records.Length) throw new InvalidDataException("Unwritten exceptional record");
                        // Once formatted, output owns only characters. Live
                        // changes to this batch no longer need private pages.
                        snap.Lease.Close();
                        snap.Pages=null;
                        snap.Bodies=null;
                        snap.Records=null;
                    }
                    output.Write(buffer.Text,0,buffer.Used);
                    buffer.Used = 0;
                    // The intervening map fragments already contain UTF-8.
                    // Finish the actor bytes before copying the next fragment.
                    output.Flush();
                    if (emitted != Count) throw new InvalidDataException("Wrong number of residents");
                    int next = offset;
                    foreach (var s in sections)
                    {
                        stream.Write(world,next,s.Offset-next);
                        s.WriteTo(output);
                        next = s.Offset+2;
                    }
                    stream.Write(world,next,length-next);
                }
            }
        }
    }
}
