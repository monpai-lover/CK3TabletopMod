using System;
using HarmonyLib;
using Newtonsoft.Json;

namespace CK3TabletopMod
{
    // A map can repeat the same mod-defined dictionary keys millions of
    // times. Json.NET already shares contract member names, but it does not
    // know custom keys. Keep the cache bounded and local to this reader.
    // Values, ordinal equality, converters and token rules stay unchanged.
    internal sealed class ResidentKeys : JsonNameTable
    {
        DefaultJsonNameTable names = new DefaultJsonNameTable();
        int count;
        [ThreadStatic] internal static int Reused;
        [ThreadStatic] internal static long Omitted;
        internal object Free;
        internal bool CheckedDefaults;
        internal Newtonsoft.Json.Serialization.JsonPropertyCollection Source;
        internal Newtonsoft.Json.Serialization.JsonProperty[] Required;
        internal readonly ResidentVocabulary Labels=new ResidentVocabulary();

        public override string Get(char[] chars, int offset, int length)
        {
            if (length > 128) return null;
            string known = names.Get(chars,offset,length);
            if (known != null) return known;
            if (count == 4096)
            {
                names = new DefaultJsonNameTable();
                count = 0;
            }
            count++;
            return names.Add(new string(chars,offset,length));
        }
    }

    // Limit key sharing to the game's own SavedMap reader. Patching the file
    // loader itself can alter the nested using/leave paths in Unity Mono.
    // A caller's explicitly configured table always has precedence.
    [HarmonyPatch]
    internal static class ResidentMapReader
    {
        static System.Reflection.MethodBase TargetMethod()
        {
            return AccessTools.Method(typeof(JsonSerializer),"DeserializeInternal",
                new[] { typeof(JsonReader),typeof(Type) });
        }

        static bool Prepare()
        {
            return TargetMethod() != null;
        }

        static void Prefix(JsonSerializer __instance, JsonReader __0, Type __1, out ResidentKeys __state)
        {
            __state = null;
            if (__1 != typeof(SavedMap) || !ReferenceEquals(__instance,JsonHelper._reader) ||
                !(__0 is JsonTextReader reader) || reader.PropertyNameTable != null ||
                !TabletopConfig.Current.PopulationLod || !TabletopConfig.Current.PopulationFastSave ||
                CK3NativeEngine.IsActive) return;
            reader.PropertyNameTable = __state = new ResidentKeys();
        }

        static void Finalizer(JsonReader __0, ResidentKeys __state)
        {
            if (__state != null && __0 is JsonTextReader reader && ReferenceEquals(reader.PropertyNameTable,__state))
                reader.PropertyNameTable = null;
        }
    }
}
