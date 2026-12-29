using System;
using System.IO;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Newtonsoft.Json;

namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        // Only the disposable return value of the game's automatic save can
        // use this writer. A manual save, export or mod requesting a SavedMap
        // must still receive all ActorData objects, even on a million map.
        [HarmonyPatch(typeof(AutoSaveManager),nameof(AutoSaveManager.autoSave))]
        internal static class AutoScope
        {
            [ThreadStatic] internal static bool request;
            static bool canPrune;
            static readonly MethodBase[] calls = {
                AccessTools.Method(typeof(SaveManager),nameof(SaveManager.saveWorldToDirectory)),
                AccessTools.Method(typeof(SaveManager),nameof(SaveManager.saveMapData)),
                AccessTools.Method(typeof(SaveManager),nameof(SaveManager.saveImagePreview)),
                AccessTools.Method(typeof(PreviewHelper),nameof(PreviewHelper.convertMapToTexture)),
                AccessTools.Method(typeof(TextureScale),nameof(TextureScale.Point)),
                AccessTools.Method(typeof(SaveManager),nameof(SaveManager.saveMetaData)),
                AccessTools.Method(typeof(SaveManager),nameof(SaveManager.saveStatsIn)),
                AccessTools.Method(typeof(AutoSaveManager),nameof(AutoSaveManager.update)),
                AccessTools.Method(typeof(AutoSaveManager),nameof(AutoSaveManager.autoSave)),
                AccessTools.Method(typeof(AutoSaveManager),nameof(AutoSaveManager.checkClearSaves)),
                AccessTools.Method(typeof(SaveManager),nameof(SaveManager.currentWorldToSavedMap)),
                AccessTools.Method(typeof(SavedMap),nameof(SavedMap.create)),
                AccessTools.Method(typeof(SavedMap),nameof(SavedMap.getWholeTileIDForSave)),
                AccessTools.Method(typeof(SavedMap),nameof(SavedMap.getTileMapID)),
                AccessTools.Method(typeof(SavedMap),nameof(SavedMap.getMeta)),
                AccessTools.Method(typeof(SavedMap),nameof(SavedMap.toJson),new[] {typeof(string)})
            };

            internal static bool CanStream()
            {
                if (!Enabled || Compressed < 50000 || !TabletopConfig.Current.PopulationFastSave) return false;
                try
                {
                    var writer = JsonHelper.writer;
                    if (!StandardContract(writer) ||
                        !(writer.ContractResolver.ResolveContract(typeof(AutoList)).Converter is AutoConverter)) return false;
                    foreach (var call in calls)
                    {
                        if (call == null) return false;
                        var info = Harmony.GetPatchInfo(call);
                        if (info == null) continue;
                        foreach (var patch in info.Prefixes) if (!Local(patch)) return false;
                        foreach (var patch in info.Postfixes) if (!Local(patch)) return false;
                        foreach (var patch in info.Transpilers) if (!Local(patch)) return false;
                        foreach (var patch in info.Finalizers) if (!Local(patch)) return false;
                    }
                    // A displaced group has neither a city nor a kingdom.
                    // Its asset and species are counted separately in getMeta.
                    foreach (var t in order)
                    {
                        if (t.Count == 0) continue;
                        if (t.Unsettled)
                        {
                            if (t.City!=null || t.Realm!=-1) return false;
                            continue;
                        }
                        if (t.City == null || t.City.kingdom == null || t.City.isNeutral()) return false;
                        foreach (var g in t.Origins) if (!AssetManager.actor_library.has(g.Asset)) return false;
                    }
                    return true;
                }
                catch { return false; }
            }

            static bool Local(Patch patch)
            {
                return patch.PatchMethod?.DeclaringType?.Assembly == typeof(AutoScope).Assembly;
            }

            static SavedMap Write(string folder,bool zip,bool check)
            {
                bool before = request;
                request = !before && !zip && CanStream();
                try
                {
                    if (pendingSave != null) FinishSnapshot(true);
                    if (request && canPrune && timerScope)
                    {
                        if (TrySnapshot(folder)) return null;
                        // A failed capture may have consumed the original request.
                        request = true;
                    }
                    return SaveManager.saveWorldToDirectory(folder,zip,check);
                }
                finally
                {
                    request = before;
                    if (!before)
                        ResidentDispatch.EndCapture(pendingSave!=null && CanKeepReaders(true));
                }
            }

            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var ops = new List<CodeInstruction>(instructions);
                var original = AccessTools.Method(typeof(SaveManager),nameof(SaveManager.saveWorldToDirectory),
                    new[] {typeof(string),typeof(bool),typeof(bool)});
                if (original == null || original.ReturnType != typeof(SavedMap)) return ops;
                canPrune = false;
                var clear = AccessTools.Method(typeof(AutoSaveManager),nameof(AutoSaveManager.checkClearSaves));
                if (clear != null && clear.ReturnType == typeof(void) && clear.GetParameters().Length == 0)
                {
                    foreach (var op in ops)
                    {
                        if (!op.Calls(clear)) continue;
                        op.operand = AccessTools.Method(typeof(ResidentWorld),nameof(PruneOrWait));
                        canPrune = true;
                    }
                }
                for (int i=0;i+1<ops.Count;i++)
                    if (ops[i].Calls(original) && ops[i+1].opcode == OpCodes.Pop)
                        ops[i].operand = AccessTools.Method(typeof(AutoScope),nameof(Write));
                return ops;
            }
        }

        // The owner keeps the live register exclusively for the save call.
        // A timer may detach its values into a private immutable copy.
        [JsonConverter(typeof(AutoConverter))]
        internal sealed class AutoList : List<ActorData>
        {
            readonly int native;
            internal int NativeCount { get { return native; } }
            internal readonly int Deferred, Total;
            internal bool Written, Fast, Metadata, WithNotes;
            internal readonly ResidentIndex<Resident>.Presence Partners;

            // Blocks refer to live towns only inside the owner-thread save.
            // Index work can run in parallel, but commits and exceptional
            // records stay in the game's stable traversal order.
            internal sealed class Block
            {
                internal Town Source;
                internal long City, Realm;
                internal int Start, Count, Offset;
                internal bool Extras;
                internal List<int> Exceptional;
                internal HashSet<int> Missing;
                internal Dictionary<Identity,int> Displaced;

                internal void Index(HashSet<long> active,bool detached)
                {
                    var book = Source.Book;
                    var members = Source.Members;
                    Extras = book.MayHaveNotes;
                    // Count the actual identities. After an evacuation some
                    // identities still belong to the original city's table.
                    // Full records are already present in getMeta's own list.
                    if (Source.Unsettled)
                    {
                        Displaced=new Dictionary<Identity,int>();
                        for(int i=Start;i<Start+Count;i++)
                        {
                            var group=book.Read(i).Group;
                            if(group==null) continue;
                            Displaced.TryGetValue(group,out int previous);
                            Displaced[group]=previous+1;
                        }
                    }
                    uint ordinary = 0;
                    for (int k=0; k<Count; k++)
                    {
                        int slot = Start+k;
                        // Blocks begin on a register page boundary. For a dense
                        // map validate ordinary rows against the saved presence
                        // bitmap when emitting them, outside the capture frame.
                        if (detached)
                        {
                            if (slot%RegisterBook.Size==0)
                            {
                                ordinary=book.PlainMask(slot/RegisterBook.Size);
                                if (ordinary==uint.MaxValue)
                                {
                                    k+=RegisterBook.Size-1;
                                    continue;
                                }
                            }
                            if ((ordinary&(1U<<(slot%RegisterBook.Size)))!=0) continue;
                        }
                        ref readonly var packed = ref book.Read(slot);
                        bool plain = packed.Group!=null;
                        long partner;
                        if (plain)
                        {
                            partner = packed.Lover;
                            if (packed.Extras!=null) Extras = true;
                        }
                        else
                        {
                            var full = members[slot].Full;
                            if (full==null) throw new InvalidDataException("Missing resident data");
                            partner = full.lover;
                        }
                        if (partner>=0 && !people.ContainsKey(partner) && !active.Contains(partner))
                        {
                            if (Missing==null) Missing = new HashSet<int>();
                            Missing.Add(k);
                        }
                        if (!plain || packed.NameLength>512 || packed.Group.Asset?.Length>256 ||
                            double.IsNaN(packed.Born) || double.IsInfinity(packed.Born))
                        {
                            if (Exceptional==null) Exceptional = new List<int>();
                            Exceptional.Add(k);
                        }
                    }
                }
            }

            internal readonly List<Block> Parts = new List<Block>();
            readonly int[] first;
            internal int IndexTasks { get; private set; }

            internal AutoList(List<ActorData> actors,HashSet<long> active)
                : base(actors.Count + Registered - Compressed)
            {
                native = actors.Count;
                AddRange(actors);
                int slot = 0;
                foreach (var t in order)
                {
                    if (t.Count==0) continue;
                    Transfer(t.City);
                    for (int pos=0; pos<t.Count; pos+=8192)
                    {
                        int n = Math.Min(8192,t.Count-pos);
                        Parts.Add(new Block { Source=t, City=t.Unsettled ? -1 : t.City.id, Realm=t.Realm,
                            Start=pos, Count=n, Offset=slot });
                        slot+=n;
                    }
                }
                if (slot!=Registered) throw new InvalidDataException("Changed resident count");
                // One coarse lookup per 128 rows replaces a large per-person
                // array of live references, addresses and partner IDs.
                first = new int[(slot+127)/128];
                int group = 0;
                for (int i=0; i<first.Length; i++)
                {
                    while (i*128>=Parts[group].Offset+Parts[group].Count) group++;
                    first[i]=group;
                }
                Partners=people.Freeze(active);
                bool joined = Parts.Count>=8 && ResidentDispatch.RunCapture(Parts.Count,
                    i=>Parts[i].Index(active,Partners!=null),null);
                if (!joined)
                    foreach (var b in Parts) b.Index(active,Partners!=null);
                IndexTasks = joined ? Parts.Count : 1;
                foreach (var b in Parts)
                {
                    if (b.Extras) WithNotes = true;
                    if (b.Exceptional==null) continue;
                    foreach (int k in b.Exceptional)
                    {
                        var full = b.Source.Members[b.Start+k].Full;
                        if (full==null) continue;
                        full.cityID = b.City;
                        full.civ_kingdom_id = b.Realm;
                        if (b.Missing!=null && b.Missing.Contains(k)) full.lover=-1;
                        Add(full);
                    }
                }
                Total = native+slot;
                Deferred = Total-Count;
                if (Deferred!=Compressed) throw new InvalidDataException("Inconsistent resident snapshot");
            }

            internal ActorData Read(int index,ActorData scratch,List<string> traits,ActorBag bag=null,
                List<long> gear=null,Notes.Scratch notes=null)
            {
                return ReadForBuffer(index,scratch,traits,bag,gear,notes,false,out _);
            }

            internal ActorData ReadForBuffer(int index,ActorData scratch,List<string> traits,ActorBag bag,
                List<long> gear,Notes.Scratch notes,bool direct,out NameRange label)
            {
                label=default(NameRange);
                if (index<native) return this[index];
                int slot = index-native;
                int pos = first[slot/128];
                var b = Parts[pos];
                while (slot>=b.Offset+b.Count) b=Parts[++pos];
                int k = slot-b.Offset;
                var r = b.Source.Members[b.Start+k];
                if (r.Full!=null) return r.Full;
                var a = scratch ?? new ActorData();
                ref readonly var packed=ref r.Packed;
                if (direct) label=packed.Label;
                packed.Fill(a,b.City,b.Realm,r.Body,traits,bag,gear,notes,direct);
                if (a.lover>=0 && (Partners!=null ? !Partners.Contains(a.lover) :
                    b.Missing!=null && b.Missing.Contains(k))) a.lover=-1;
                return a;
            }

            internal List<ActorData> Expand()
            {
                var actors = new List<ActorData>(Total);
                for (int i=0; i<Total; i++) actors.Add(Read(i,null,null));
                return actors;
            }
        }

        internal sealed class AutoConverter : JsonConverter
        {
            public AutoConverter() { }
            public override bool CanRead { get { return false; } }
            public override bool CanConvert(Type type) { return type == typeof(AutoList); }
            public override object ReadJson(JsonReader reader,Type type,object prior,JsonSerializer serializer)
            {
                throw new NotSupportedException();
            }
            public override void WriteJson(JsonWriter writer,object value,JsonSerializer serializer)
            {
                var list = (AutoList)value;
                if (writer is FrameWriter frame)
                {
                    frame.Reserve(list);
                    return;
                }
                list.Written = false;
                list.Fast = false;
                WritePeople(writer,list);
                list.Written = true;
            }
        }

        [HarmonyPatch(typeof(SavedMap),nameof(SavedMap.getMeta))]
        internal static class AutoPopulation
        {
            static void Postfix(SavedMap __instance,MapMetaData __result)
            {
                if (!(__instance.actors_data is AutoList data)) return;
                __result.units += data.Deferred;
                int citizens=data.Deferred;
                CampClasses rules=null;
                foreach(var part in data.Parts)
                {
                    if(part.Displaced==null) continue;
                    if(rules==null) rules=new CampClasses(__instance);
                    foreach(var pair in part.Displaced)
                    {
                        int kind=rules.Kind(pair.Key);
                        if(kind!=1) citizens-=pair.Value;
                        if(kind==0) __result.mobs+=pair.Value;
                    }
                }
                __result.population += citizens;
                data.Metadata = __result.units == data.Total;
            }
        }

        [HarmonyPatch(typeof(SavedMap),nameof(SavedMap.toJson),new[] {typeof(string)})]
        internal static class AutoComplete
        {
            // Before SaveManager's normal temporary-file commit, fail closed
            // if a serializer bypassed the roster converter or metadata hook.
            static void Postfix(SavedMap __instance)
            {
                if (__instance.actors_data is AutoList data && (!data.Written || !data.Metadata))
                    throw new InvalidDataException("Incomplete auto-save transaction");
            }
        }
    }
}
