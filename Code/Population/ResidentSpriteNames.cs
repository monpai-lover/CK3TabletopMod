using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace CK3TabletopMod
{
    // Reading Sprite.name from Unity returns another managed string. Many
    // residents in a crowd share the exact same animation sprite. Cache the
    // name only for the duration of the native visible-actor loop, leaving
    // the game's own frame-data lookup and recoloring intact.
    internal static class ResidentSpriteNames
    {
        sealed class ByReference : IEqualityComparer<Sprite>
        {
            public bool Equals(Sprite a, Sprite b) { return ReferenceEquals(a,b); }
            public int GetHashCode(Sprite v) { return RuntimeHelpers.GetHashCode(v); }
        }

        [ThreadStatic] static bool collecting;
        [ThreadStatic] static Dictionary<Sprite,string> names;
        internal static long Hits, Misses;

        [HarmonyPatch(typeof(ActorManager),"precalculateRenderDataNormal")]
        static class Visible
        {
            static void Prefix(out bool __state)
            {
                __state = !collecting && ResidentWorld.Enabled && !Config.worldLoading && !CK3NativeEngine.IsActive;
                if (!__state) return;
                if (names == null) names = new Dictionary<Sprite,string>(64,new ByReference());
                collecting = true;
            }

            static void Finalizer(bool __state)
            {
                if (!__state) return;
                collecting = false;
                names?.Clear();
            }
        }

        static string Read(UnityEngine.Object source)
        {
            if (!collecting || !(source is Sprite sprite)) return source.name;
            string value;
            if (names.TryGetValue(sprite,out value))
            {
                Hits++;
                return value;
            }
            Misses++;
            value = sprite.name;
            if (names.Count < 512) names.Add(sprite,value);
            return value;
        }

        [HarmonyPatch(typeof(Actor),nameof(Actor.calculateColoredSprite))]
        static class Color
        {
            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var get = AccessTools.PropertyGetter(typeof(UnityEngine.Object),"name");
                var read = AccessTools.Method(typeof(ResidentSpriteNames),nameof(Read));
                var ops = new List<CodeInstruction>(instructions);
                for (int i = 1; i < ops.Count; i++)
                {
                    // Only replace the read of pMainSprite.name.
                    if (ops[i-1].opcode != OpCodes.Ldarg_1 || !ops[i].Calls(get)) continue;
                    ops[i].opcode = OpCodes.Call;
                    ops[i].operand = read;
                }
                return ops;
            }
        }
    }
}
