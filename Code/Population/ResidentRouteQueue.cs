using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using EpPathFinding.cs;
using Step = EpPathFinding.cs.Node;
using Queue = EpPathFinding.cs.IntervalHeap<EpPathFinding.cs.Node>;

namespace CK3TabletopMod
{
    // Leave the search, heuristic, path locking, budgets, tile checks and
    // path reconstruction in the game. Only specialize its private queue.
    [HarmonyPatch(typeof(AStarFinder),nameof(AStarFinder.FindPath))]
    internal static class ResidentRouteQueue
    {
        static bool active;
        static bool? plain;
        internal static int Searches { get; private set; }

        internal static void Reset()
        {
            ResidentFrontier.Clear();
            ResidentEndpoints.Reset();
            ResidentStraightPaths.Reset();
            ResidentJourney.Reset();
            active=false;
            plain=null;
            Searches=0;
        }

        static bool Vanilla()
        {
            foreach (var m in Harmony.GetAllPatchedMethods())
            {
                var t=m.DeclaringType;
                if (t==typeof(AStarFinder) || t==typeof(Step) ||
                    (t!=null && t.IsGenericType && t.GetGenericTypeDefinition()==typeof(IntervalHeap<>)))
                {
                    var patches=Harmony.GetPatchInfo(m);
                    if (patches!=null)
                        foreach(var owner in patches.Owners)
                            if (owner!=Main.ModGuid) return false;
                }
            }
            return true;
        }

        static void Begin(Queue q)
        {
            if (active) ResidentFrontier.Clear();
            active=false;
            if (ResidentWorld.Enabled && !Config.worldLoading && !Bench.bench_enabled &&
                !CK3NativeEngine.IsActive && q.GetType()==typeof(Queue) && q.ActiveEvents==C5.EventTypeEnum.None)
            {
                if (!plain.HasValue) plain=Vanilla();
                active=plain.Value;
            }
            q.Clear();
            if (active) Searches++;
        }

        static int Length(Queue q) { return active ? ResidentFrontier.Count : q.Count; }
        static Step Next(Queue q) { return active ? ResidentFrontier.Pop() : q.DeleteMin(); }
        static bool Add(Queue q,Step tile)
        {
            if (!active) return q.Add(tile);
            ResidentFrontier.Push(tile);
            return true;
        }

        [HarmonyPriority(Priority.Last)]
        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var body=new List<CodeInstruction>(instructions);
            var field=AccessTools.Field(typeof(AStarFinder),"_open_list");
            if (field==null || field.FieldType!=typeof(Queue)) return body;
            var sites=new List<CodeInstruction>();
            var replacements=new List<MethodInfo>();
            var pattern=new[]{"Clear","Add","get_Count","DeleteMin","Add","get_Count"};
            var helpers=new[]{nameof(Begin),nameof(Add),nameof(Length),nameof(Next),nameof(Add),nameof(Length)};
            int n=0;
            for (int i=0;i<body.Count;i++)
            {
                if (!body[i].LoadsField(field)) continue;
                if (n==pattern.Length) return body;
                int k=i+(pattern[n]=="Add" ? 2 : 1);
                if (k>=body.Count || body[k].opcode!=OpCodes.Callvirt ||
                    !(body[k].operand is MethodInfo m) || m.Name!=pattern[n] ||
                    (m.DeclaringType!=typeof(Queue) && m.DeclaringType!=typeof(C5.CollectionValueBase<Step>)) ||
                    m.GetParameters().Length!=k-i-1) return body;
                var replacement=AccessTools.Method(typeof(ResidentRouteQueue),helpers[n]);
                if (replacement==null || replacement.ReturnType!=m.ReturnType) return body;
                sites.Add(body[k]);
                replacements.Add(replacement);
                n++;
            }
            if (n!=pattern.Length) return body;
            for (int i=0;i<n;i++)
            {
                sites[i].opcode=OpCodes.Call;
                sites[i].operand=replacements[i];
            }
            return body;
        }
    }
}
