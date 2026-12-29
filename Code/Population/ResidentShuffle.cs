using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ai.behaviours;

namespace CK3TabletopMod
{
    // LoopRandom returns a struct through IEnumerable, then boxes a second
    // copy when foreach asks it for an iterator. Keep the original draw and
    // traversal. Only replace consecutive calls at verified local foreach
    // sites, never an iterator returned by a public API.
    [HarmonyPatch]
    internal static class ResidentShuffle
    {
        static bool available;
        internal static long Hits { get; private set; }

        internal static void Setup()
        {
            available=false;
            Hits=0;
            foreach (var method in AccessTools.GetDeclaredMethods(typeof(Randy)))
                if (method.Name=="LoopRandom" && Harmony.GetPatchInfo(method)!=null) return;
            foreach (var method in TargetMethods())
            {
                if (method==null) return;
                var patches=Harmony.GetPatchInfo(method);
                if (patches!=null)
                    foreach (var id in patches.Owners)
                        if (id!=Main.ModGuid) return;
            }
            available=true;
        }

        sealed class Cursor<T,V> : IEnumerator<T> where V:struct,IEnumerator<T>
        {
            [ThreadStatic] static Cursor<T,V> spare;
            V value;
            internal static Cursor<T,V> Open(V ready)
            {
                var next=spare ?? new Cursor<T,V>();
                spare=null;
                next.value=ready;
                Hits++;
                return next;
            }
            public bool MoveNext() { return value.MoveNext(); }
            public T Current { get { return value.Current; } }
            object IEnumerator.Current { get { return Current; } }
            public void Reset() { value.Reset(); }
            public void Dispose()
            {
                value.Dispose();
                value=default;
                spare=this;
            }
        }

        static IEnumerator<T> FromList<T>(List<T> source)
        {
            if (!available || !ResidentQueries.Ready) return source.LoopRandom().GetEnumerator();
            return Cursor<T,RandomListEnumerator<T>>.Open(new RandomListEnumerator<T>(source));
        }
        static IEnumerator<WorldTile> FromTiles(WorldTile[] source)
        {
            if (!available || !ResidentQueries.Ready) return source.LoopRandom().GetEnumerator();
            return Cursor<WorldTile,RandomArrayEnumerator<WorldTile>>.Open(new RandomArrayEnumerator<WorldTile>(source));
        }

        static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(City),nameof(City.getRandomStockpile));
            yield return AccessTools.DeclaredMethod(typeof(City),nameof(City.recalculateCityTile));
            yield return AccessTools.DeclaredMethod(typeof(CityBehBuild),nameof(CityBehBuild.getDockTile));
            yield return AccessTools.DeclaredMethod(typeof(CityBehBuild),"tryToBuildInZoneRandomly");
        }

        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> input)
        {
            var code=new List<CodeInstruction>(input);
            for (int i=0; i+1<code.Count; i++)
            {
                var method=code[i].operand as MethodInfo;
                if (code[i].opcode!=OpCodes.Call || method==null ||
                    method.DeclaringType!=typeof(Randy) || method.Name!="LoopRandom" ||
                    !method.IsGenericMethod || method.GetGenericArguments().Length!=1 ||
                    method.GetParameters().Length!=1) continue;
                var element=method.GetGenericArguments()[0];
                var enumerable=typeof(IEnumerable<>).MakeGenericType(element);
                var next=code[i+1];
                if (method.ReturnType!=enumerable || next.labels.Count!=0 || next.blocks.Count!=0 ||
                    !next.Calls(AccessTools.DeclaredMethod(enumerable,"GetEnumerator"))) continue;
                Type source=method.GetParameters()[0].ParameterType;
                if (element==typeof(WorldTile) && source==typeof(WorldTile[]))
                    code[i].operand=AccessTools.Method(typeof(ResidentShuffle),nameof(FromTiles));
                else if ((element==typeof(TileZone) || element==typeof(Building)) &&
                         source==typeof(List<>).MakeGenericType(element))
                    code[i].operand=AccessTools.DeclaredMethod(typeof(ResidentShuffle),nameof(FromList)).MakeGenericMethod(element);
                else continue;
                next.opcode=OpCodes.Nop;
                next.operand=null;
            }
            return code;
        }
    }
}
