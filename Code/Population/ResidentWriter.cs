using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        // Bypass reflection only for the subset already represented losslessly
        // by Compact. The normal serializer retains ownership of every other
        // actor, all custom data, metadata, file format, compression and I/O.
        static int WritePeople(JsonWriter writer, List<ActorData> actors)
        {
            var file = writer as ResidentJsonWriter;
            var data = actors as AutoList;
            if (file == null || (data?.Total ?? actors.Count) < 8192 || file.Formatting != Formatting.None ||
                !file.QuoteName || file.QuoteChar != '"' ||
                file.StringEscapeHandling != StringEscapeHandling.Default ||
                file.FloatFormatHandling != FloatFormatHandling.String)
            {
                JsonHelper.writer.Serialize(writer,data == null ? actors : data.Expand());
                return 0;
            }
            if (data != null) data.Fast = true;
            writer.WriteStartArray();
            int direct = ResidentJsonWriter.Encode(file,actors);
            writer.WriteEndArray();
            return direct;
        }

        sealed class PeopleConverter : JsonConverter
        {
            readonly List<ActorData> records;
            internal PeopleConverter(List<ActorData> actors) { records = actors; }
            public override bool CanConvert(Type type) { return type == typeof(List<ActorData>); }
            public override bool CanRead { get { return false; } }

            public override object ReadJson(JsonReader r, Type t, object existing, JsonSerializer s)
            {
                throw new NotSupportedException();
            }

            public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
            {
                if (ReferenceEquals(records,value)) WritePeople(writer,records);
                else JsonHelper.writer.Serialize(writer,value);
            }
        }

        static bool StandardTable<T>(JsonSerializer s)
        {
            var map = s.ContractResolver.ResolveContract(typeof(CustomDataContainer<T>));
            var dict = s.ContractResolver.ResolveContract(typeof(Dictionary<string,T>)) as JsonDictionaryContract;
            return map.Converter?.GetType() == typeof(CustomDataContainerConverter) &&
                dict != null && dict.Converter == null && dict.ItemConverter == null &&
                dict.DictionaryKeyType == typeof(string) && dict.DictionaryValueType == typeof(T);
        }

        static bool StandardContract(JsonSerializer s)
        {
            if (s.GetType() != typeof(JsonSerializer) || s.Converters.Count != 0 ||
                s.ContractResolver.GetType() != typeof(DefaultContractResolver) ||
                s.DefaultValueHandling != DefaultValueHandling.IgnoreAndPopulate ||
                s.Formatting != Formatting.None || s.TypeNameHandling != TypeNameHandling.None ||
                s.PreserveReferencesHandling != PreserveReferencesHandling.None ||
                s.NullValueHandling != NullValueHandling.Include ||
                s.StringEscapeHandling != StringEscapeHandling.Default) return false;
            var contract = s.ContractResolver.ResolveContract(typeof(ActorData)) as JsonObjectContract;
            if (contract == null || contract.Converter != null || contract.ExtensionDataGetter != null ||
                contract.OnSerializingCallbacks.Count != 0 || contract.OnSerializedCallbacks.Count != 0) return false;
            if (!StandardTable<int>(s) || !StandardTable<long>(s) || !StandardTable<float>(s) ||
                !StandardTable<bool>(s) || !StandardTable<string>(s)) return false;
            var items = s.ContractResolver.ResolveContract(typeof(List<long>)) as JsonArrayContract;
            if (items == null || items.Converter != null || items.ItemConverter != null ||
                items.CollectionItemType != typeof(long)) return false;
            var bag = s.ContractResolver.ResolveContract(typeof(ActorBag)) as JsonObjectContract;
            if (bag == null || bag.Converter != null || bag.ExtensionDataGetter != null ||
                bag.OnSerializingCallbacks.Count != 0 || bag.OnSerializedCallbacks.Count != 0 ||
                bag.Properties.Count != 2 || bag.Properties["dict"] == null ||
                bag.Properties["last_item_to_render"] == null) return false;
            foreach (var p in bag.Properties)
                if (!p.Readable || p.Ignored || p.Converter != null || p.ShouldSerialize != null ||
                    p.DefaultValueHandling != null || p.DefaultValue != null) return false;
            var stacks = s.ContractResolver.ResolveContract(typeof(Dictionary<string,ResourceContainer>)) as JsonDictionaryContract;
            var resource = s.ContractResolver.ResolveContract(typeof(ResourceContainer)) as JsonObjectContract;
            if (stacks == null || stacks.Converter != null || stacks.ItemConverter != null ||
                stacks.DictionaryKeyType != typeof(string) || stacks.DictionaryValueType != typeof(ResourceContainer) ||
                resource == null || resource.Converter != null || resource.ExtensionDataGetter != null ||
                resource.OnSerializingCallbacks.Count != 0 || resource.OnSerializedCallbacks.Count != 0) return false;
            int count = 0;
            foreach (var field in resource.Properties)
            {
                if (field.Ignored || !field.Readable) continue;
                if (field.Converter != null || field.ShouldSerialize != null || field.DefaultValueHandling != null ||
                    field.DefaultValue != null || field.PropertyName != (count == 0 ? "id" : "amount")) return false;
                count++;
            }
            if (count != 2) return false;
            // An unrecognised game schema must take the standard path.
            var fields = new HashSet<string>((
                "saved_items inventory x y transportID homeBuildingID profession saved_traits cityID civ_kingdom_id " +
                "favorite_food sex head culture clan subspecies language plot religion family army lover best_friend_id " +
                "renown asset_id kills food_consumed age_overgrowth births parent_id_1 parent_id_2 ancestor_family " +
                "generation pollen loot money nutrition happiness stamina mana level experience phenotype_shade " +
                "phenotype_index health past_names custom_data_int custom_data_long custom_data_float custom_data_bool " +
                "custom_data_string custom_data_flags id name custom_name name_culture_id created_time died_time favorite").Split(' '));
            foreach (var prop in contract.Properties)
            {
                if (!prop.Readable || prop.Ignored) continue;
                if (!fields.Remove(prop.PropertyName) || prop.Converter != null || prop.ShouldSerialize != null) return false;
            }
            return fields.Count == 0;
        }

        // Only change the serialization call inside the native file writers.
        // Never replace the process-wide JsonHelper, mutate its converters,
        // retain a save after the call or touch a file outside SaveManager.
        [HarmonyPatch]
        internal static class SaveActors
        {
            static IEnumerable<MethodBase> TargetMethods()
            {
                yield return AccessTools.Method(typeof(SavedMap),"toJson",new[] {typeof(string)});
                yield return AccessTools.Method(typeof(SavedMap),"toZip",new[] {typeof(string)});
            }

            static void Serialize(JsonSerializer original, JsonWriter writer, object value)
            {
                var map = value as SavedMap;
                if (!Fast || map == null || map.actors_data == null || map.actors_data is AutoList || map.actors_data.Count < 50000 ||
                    !ReferenceEquals(original,JsonHelper.writer) || !StandardContract(original))
                {
                    original.Serialize(writer,value);
                    return;
                }
                var scoped = JsonSerializer.Create(new JsonSerializerSettings {
                    DefaultValueHandling = original.DefaultValueHandling,
                    ContractResolver = original.ContractResolver,
                    Culture = original.Culture
                });
                scoped.Converters.Add(new PeopleConverter(map.actors_data));
                scoped.Serialize(writer,value);
            }

            static bool Fast
            {
                get { return Enabled && Registered >= 50000 && TabletopConfig.Current.PopulationFastSave; }
            }

            // Use the game's own zlib implementation with the same stream
            // framing and checksum. Only the compressor effort changes.
            static int Compression(int original)
            {
                return original == 9 && Fast ? 3 : original;
            }

            // Preserve StreamWriter's BOM-free strict UTF-8 encoding, but
            // feed the original file or compression stream in larger blocks.
            static StreamWriter OpenText(Stream stream)
            {
                if (Fast && stream is FileStream) return new ResidentUtf8Writer(stream,false);
                return Fast ? new StreamWriter(stream,new System.Text.UTF8Encoding(false,true),65536)
                    : new StreamWriter(stream);
            }

            static JsonTextWriter Open(TextWriter stream)
            {
                return Fast ? new ResidentJsonWriter(stream) : new JsonTextWriter(stream);
            }

            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var from = AccessTools.Method(typeof(JsonSerializer),nameof(JsonSerializer.Serialize),
                    new[]{ typeof(JsonWriter),typeof(object) });
                var to = AccessTools.Method(typeof(SaveActors),nameof(Serialize));
                var text = AccessTools.Constructor(typeof(JsonTextWriter),new[]{ typeof(TextWriter) });
                var fast = AccessTools.Method(typeof(SaveActors),nameof(Open));
                var stream = AccessTools.Constructor(typeof(StreamWriter),new[] {typeof(Stream)});
                var bigger = AccessTools.Method(typeof(SaveActors),nameof(OpenText));
                foreach (var op in instructions)
                {
                    var ctor = op.operand as ConstructorInfo;
                    if (op.opcode == OpCodes.Newobj && ctor?.DeclaringType?.FullName == "Ionic.Zlib.ZlibStream")
                    {
                        var args = ctor.GetParameters();
                        if (args.Length == 3 && args[2].ParameterType.FullName == "Ionic.Zlib.CompressionLevel" &&
                            args[2].ParameterType.IsEnum && Enum.GetUnderlyingType(args[2].ParameterType) == typeof(int))
                            yield return new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(SaveActors),nameof(Compression)));
                    }
                    if (op.opcode == OpCodes.Newobj && Equals(op.operand,stream))
                    {
                        op.opcode = OpCodes.Call;
                        op.operand = bigger;
                    }
                    if (op.opcode == OpCodes.Newobj && Equals(op.operand,text))
                    {
                        op.opcode = OpCodes.Call;
                        op.operand = fast;
                    }
                    if (op.Calls(from))
                    {
                        op.opcode = OpCodes.Call;
                        op.operand = to;
                    }
                    yield return op;
                }
            }
        }
    }
}
