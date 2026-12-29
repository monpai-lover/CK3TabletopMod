using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using ai.behaviours;

namespace CK3TabletopMod
{
    // Each iteration assigns one round of jobs, then retries up to twice
    // the adult population even if all capacities have already been filled.
    // A complete round without assignments is a fixed point: all task
    // limits are constant for this call, including the army and farm limits.
    [HarmonyPatch(typeof(CityBehCheckCitizenTasks), nameof(CityBehCheckCitizenTasks.execute))]
    internal static class ResidentJobs
    {
        // City.update would allocate an IEnumerator<Actor> per city per
        // frame. Keep the game's live non-boat predicate on the native list.
        // Subclasses, custom enumerables or patched checks use the game path.
        static bool useList;
        internal static bool CityHasResidents(City city)
        {
            if (!ResidentWorld.Enabled || !useList || city.GetType() != typeof(City)) return city.hasUnits();
            var actors = city.getUnits() as List<Actor>;
            if (actors == null) return city.hasUnits();
            for (int i = 0; i < actors.Count; i++)
            {
                var a = actors[i];
                if (!a.isRekt() && !a.asset.is_boat) return true;
            }
            return false;
        }

        [HarmonyPatch(typeof(City), nameof(City.update))]
        internal static class Presence
        {
            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                // The IL references the generic declaration directly. A
                // MethodInfo reflected from City has a different ReflectedType
                // on Mono, and CodeInstruction.Calls will not match it.
                var from = AccessTools.DeclaredMethod(typeof(MetaObject<CityData>),nameof(City.hasUnits));
                var to = AccessTools.Method(typeof(ResidentJobs),nameof(CityHasResidents));
                useList = from != null && AccessTools.DeclaredMethod(typeof(City),nameof(City.hasUnits)) == null &&
                    Harmony.GetPatchInfo(from) == null;
                foreach (var op in instructions)
                {
                    if (useList && op.Calls(from))
                    {
                        op.opcode = OpCodes.Call;
                        op.operand = to;
                    }
                    yield return op;
                }
            }
        }

        struct Progress
        {
            internal int RemainingPlusOne, Attackers;
        }

        static int CheckRound(int remaining, ref Progress previous, int limit, CityBehCheckCitizenTasks task, City city)
        {
            if (!ResidentWorld.Enabled || remaining < 0) return remaining;
            // Local starts at zero. Keep the first round even with zero
            // workers, as vanilla also writes zero-valued job dictionary keys.
            if (remaining + 1 == previous.RemainingPlusOne) return -1;
            if (limit > 0)
            {
                var jobs = city.jobs;
                var attacker = CitizenJobLibrary.attacker;
                int n = jobs.countCurrentJobs(attacker);
                // After an entire round in which only military posts grew,
                // no other post can grow in later rounds. Keep the native
                // two-at-a-time rule, including its rounding of odd limits.
                if (n < limit && remaining > 0 && n - previous.Attackers == 2 &&
                    previous.RemainingPlusOne - 1 - remaining == 2)
                {
                    int add = System.Math.Min(remaining, (limit - n + 1) & ~1);
                    jobs.addToJob(attacker,add);
                    task._citizens_left = remaining - add;
                    return -1;
                }
                previous.Attackers = n;
            }
            previous.RemainingPlusOne = remaining + 1;
            return remaining;
        }

        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            var ops = new List<CodeInstruction>(instructions);
            var remaining = AccessTools.Field(typeof(CityBehCheckCitizenTasks), "_citizens_left");
            var quota = AccessTools.Method(typeof(CityBehCheckCitizenTasks), "getPossibleWarriors");
            var limit = generator.DeclareLocal(typeof(int));
            for (int i = 0; i < ops.Count; i++)
                if (ops[i].Calls(quota))
                {
                    ops.Insert(i+1,new CodeInstruction(OpCodes.Dup));
                    ops.Insert(i+2,new CodeInstruction(OpCodes.Stloc,limit));
                    break;
                }
            for (int i = ops.Count - 3; i >= 0; i--)
            {
                if (!ops[i].LoadsField(remaining) || !ops[i + 1].LoadsConstant(0)) continue;
                var op = ops[i + 2].opcode;
                if (op != OpCodes.Bge && op != OpCodes.Bge_S) continue;
                var previous = generator.DeclareLocal(typeof(Progress));
                ops.Insert(i + 1, new CodeInstruction(OpCodes.Ldloca, previous));
                ops.Insert(i + 2, new CodeInstruction(OpCodes.Ldloc, limit));
                ops.Insert(i + 3, new CodeInstruction(OpCodes.Ldarg_0));
                ops.Insert(i + 4, new CodeInstruction(OpCodes.Ldarg_1));
                ops.Insert(i + 5, new CodeInstruction(OpCodes.Call,
                    AccessTools.Method(typeof(ResidentJobs), nameof(CheckRound))));
                break;
            }
            return ops;
        }
    }
}
