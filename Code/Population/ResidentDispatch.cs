using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading.Tasks;
using HarmonyLib;

namespace CK3TabletopMod
{
    [HarmonyPatch]
    internal static class ResidentDispatch
    {
        static ResidentWorkers workers;
        // Large periodic reads are limited by how quickly the map can be
        // copied. Keep the much smaller simulation batches on their own
        // normal pool and respect the game's configured parallel limit.
        static ResidentWorkers readers;
        static int readerCount;
        internal static bool Sleeping { get; private set; }
        internal static void EndCapture(bool keep)
        {
            // Run has joined every callback, including exceptions. Do
            // not join a thread at this point merely to recreate it for
            // the next periodic save. The gate holds no save delegate.
            Sleeping=keep && readers!=null;
            if(!Sleeping)ReleaseReaders();
        }
        internal static bool SameWidth
        {
            get { return readers!=null && readerCount==ReaderWidth(World.world?.parallel_options); }
        }
        static int width;
        internal static bool WideGrid { get { return width >= 4; } }

        static readonly int lanes = Math.Min(5,Math.Max(1,Environment.ProcessorCount / 2));

        internal static void Clear()
        {
            ReleaseReaders();
            workers?.Dispose();
            workers = null;
            width = 0;
            Simulation<BatchActors,Actor>.fastPost = null;
            Simulation<BatchBuildings,Building>.fastPost = null;
            Simulation<BatchBuildings,Building>.buffers = null;
            Simulation<BatchActors,Actor>.buffers = null;
            Simulation<BatchActors,Actor>.prepared=Array.Empty<JobUpdater>();
            Simulation<BatchBuildings,Building>.prepared=Array.Empty<JobUpdater>();
        }

        static bool Available(ParallelOptions options)
        {
            return ResidentWorld.Enabled && !Config.worldLoading && !CK3NativeEngine.IsActive &&
                !Bench.bench_enabled && (options.TaskScheduler == null || options.TaskScheduler == TaskScheduler.Default);
        }

        static void Submit(int n, Action<int> operation, ParallelOptions options, bool actors=false)
        {
            var token = options.CancellationToken;
            token.ThrowIfCancellationRequested();
            int degree = options.MaxDegreeOfParallelism <= 0 ? lanes : Math.Min(lanes,options.MaxDegreeOfParallelism);
            if (n <= 2 || degree == 1)
            {
                for (int i = 0; i < n; i++) operation(i);
                return;
            }
            if (width != degree)
            {
                Clear();
                workers = new ResidentWorkers(degree - 1);
                width = degree;
            }
            // Long unit updates benefit from a fifth lane. The many tiny
            // building jobs and list refreshes finish sooner with fewer joins.
            int helpers=actors && n>=9 ? 4 : 3;
            workers.Run(n,operation,token,null,helpers);
        }

        // Two independent list writers share the dispatcher's existing
        // workers. All game callbacks remain on the owner thread.
        internal static bool RunGrid(Action<int> index, Action owner)
        {
            return RunBlocks(2,index,owner);
        }

        internal static bool RunBlocks(int count, Action<int> index, Action owner)
        {
            var options = World.world.parallel_options;
            if (!Config.parallel_jobs_updater || !Available(options) || workers == null || width < 3 ||
                (options.MaxDegreeOfParallelism > 0 && options.MaxDegreeOfParallelism < 3))
                return false;
            var cancel = options.CancellationToken;
            cancel.ThrowIfCancellationRequested();
            workers.Run(count,index,cancel,owner);
            return true;
        }

        internal static void ReleaseReaders()
        {
            Sleeping=false;
            readers?.Dispose();
            readers = null;
            readerCount = 0;
        }

        internal static int ReadyReaders { get { return readers?.Started ?? 0; } }

        static int ReaderWidth(ParallelOptions options)
        {
            if (options==null || workers==null || width<3 ||
                !Config.parallel_jobs_updater || !Available(options)) return 0;
            int n = Math.Min(12,Environment.ProcessorCount/2);
            if (options.MaxDegreeOfParallelism>0) n=Math.Min(n,options.MaxDegreeOfParallelism);
            return n>lanes ? n : 0;
        }

        internal static void PrepareReader()
        {
            int n=ReaderWidth(World.world?.parallel_options);
            if (readerCount!=n) ReleaseReaders();
            if (n==0) return;
            try
            {
                if(readers==null)
                {
                    readers=new ResidentWorkers(n-1,true);
                    readerCount=n;
                }
                readers.PrepareNext();
            }
            catch(Exception e)
            {
                ReleaseReaders();
                if (!(e is System.Threading.ThreadStateException) && !(e is OutOfMemoryException)) throw;
            }
        }

        internal static bool RunCapture(int count,Action<int> index,Action owner)
        {
            var options = World.world.parallel_options;
            int n=ReaderWidth(options);
            if (n==0 || count<8) return RunBlocks(count,index,owner);
            var token=options.CancellationToken;
            token.ThrowIfCancellationRequested();
            if (readerCount!=n)
            {
                ReleaseReaders();
                readers = new ResidentWorkers(n-1);
                readerCount = n;
            }
            readers.Run(count,index,token,owner);
            return true;
        }

        static void Render(int begin, int end, ParallelOptions options, Action<int> operation)
        {
            if (begin == 0 && Available(options)) Submit(end,operation,options);
            else Parallel.For(begin,end,options,operation);
        }

        static List<BaseSystemManager> meta;
        static Action<BaseSystemManager> rebuild;
        static readonly Action<int> refresh = i => {
            var system = meta[i];
            if (system is FamilyManager family) ResidentFamilies.Refresh(family);
            else rebuild(system);
        };

        // Use the same barrier for the game's parallel dirty-unit pass.
        // The small serial path and each manager's native callback are intact.
        static void RefreshLists(IEnumerable<BaseSystemManager> managers, ParallelOptions options,
            Action<BaseSystemManager> operation)
        {
            var list = managers as List<BaseSystemManager>;
            if (list == null || meta != null || !Available(options) || !Config.parallel_jobs_updater)
            {
                Parallel.ForEach(managers,options,operation);
                return;
            }
            meta = list;
            rebuild = operation;
            try { Submit(list.Count,refresh,options); }
            finally { meta = null; rebuild = null; }
        }

        static class Simulation<TBatch,T> where TBatch : Batch<T>, new()
        {
            static List<TBatch> active;
            static float dt;
            static readonly Action<int> one = Update;
            internal static bool? buffers, fastPost;
            internal static JobUpdater[] prepared=Array.Empty<JobUpdater>();

            static bool UsePost()
            {
                if (!fastPost.HasValue)
                    fastPost = ResidentGrid.Unmodified(typeof(JobManagerBase<TBatch,T>),"updateBaseJobsPost") &&
                        ResidentGrid.Unmodified(typeof(Batch<T>),"updateJobsPost") &&
                        ResidentGrid.Unmodified(typeof(Batch<T>),"runUpdater");
                return fastPost.Value;
            }

            static void PlainPreparation()
            {
                if (!buffers.HasValue)
                    buffers = AccessTools.DeclaredMethod(typeof(TBatch),"prepare") == null &&
                        ResidentGrid.Unmodified(typeof(Batch<T>),"prepare") &&
                        ResidentGrid.Unmodified(typeof(Batch<T>),"updateJobsParallel") &&
                        ResidentGrid.Unmodified(typeof(ObjectContainer<T>),"doChecks") &&
                        ResidentGrid.Unmodified(typeof(ObjectContainer<T>),"checkSimpleListDirty") &&
                        ResidentGrid.Unmodified(typeof(ObjectContainer<T>),"checkAddRemove");
            }

            static void Update(int i)
            {
                var batch = active[i];
                // Only replace the single, unchanged base preparation delegate.
                // Preserve custom callbacks, job context, elapsed and order.
                var jobs=batch.jobs_parallel;
                if (buffers!=true || i>=prepared.Length || jobs.Count==0 || batch.GetType()!=typeof(TBatch))
                {
                    batch.updateJobsParallel(dt);
                    return;
                }
                var job=jobs[0];
                var action=job.job_updater;
                if (job.id!="prepare" || action==null || !ReferenceEquals(action.Target,batch))
                {
                    batch.updateJobsParallel(dt);
                    return;
                }
                if (!ReferenceEquals(prepared[i],action))
                {
                    if (action.Method.DeclaringType!=typeof(Batch<T>) || action.Method.Name!="prepare" ||
                        action.GetInvocationList().Length!=1)
                    {
                        batch.updateJobsParallel(dt);
                        return;
                    }
                    prepared[i]=action;
                }
                int count=jobs.Count;
                batch._cur_container=job.container;
                var sets=batch.containers;
                for (int j=0;j<sets.Count;j++) ResidentBuffers.Prepare(sets[j]);
                for (int j=1;j<count;j++)
                {
                    job=jobs[j];
                    batch._cur_container=job.container;
                    job.job_updater();
                }
            }

            internal static void Run(JobManagerBase<TBatch,T> manager, float elapsed)
            {
                var options = World.world.parallel_options;
                if (!Config.parallel_jobs_updater || !Available(options) || active != null)
                {
                    if (typeof(T) == typeof(Building)) ResidentBuildingVisibility.Clear();
                    manager.updateBase(elapsed);
                    return;
                }
                // Keep native preparation, dirty containers, per-job timers,
                // result application, and all nonparallel AI on the main thread.
                PlainPreparation();
                manager.updateBaseJobsPre(elapsed);
                manager.clearParallelResults();
                active = manager._batches_active;
                dt = elapsed;
                bool buildings = typeof(T) == typeof(Building);
                try
                {
                    if (buffers==true && active.Count!=prepared.Length) Array.Resize(ref prepared,active.Count);
                    if (buildings) ResidentBuildingVisibility.Begin();
                    Submit(active.Count,one,options,!buildings);
                    if (buildings) ResidentBuildingVisibility.Finish();
                }
                catch
                {
                    if (buildings) ResidentBuildingVisibility.Clear();
                    throw;
                }
                finally { active = null; }
                manager.applyParallelResults();
                if (!Bench.bench_enabled && UsePost())
                    ResidentPost.Run<TBatch,T>(manager._batches_active,elapsed);
                else manager.updateBaseJobsPost(elapsed);
            }
        }

        static void Actors(JobManagerBase<BatchActors,Actor> manager, float elapsed)
        {
            Simulation<BatchActors,Actor>.Run(manager,elapsed);
        }

        static void Buildings(JobManagerBase<BatchBuildings,Building> manager, float elapsed)
        {
            Simulation<BatchBuildings,Building>.Run(manager,elapsed);
        }

        static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(MapBox),"checkDirtyUnits");
            foreach (var type in new[] { typeof(ActorManager), typeof(BuildingManager) })
            {
                yield return AccessTools.DeclaredMethod(type,"update");
                yield return AccessTools.DeclaredMethod(type,"precalculateRenderDataParallel");
            }
        }

        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            if (__originalMethod.DeclaringType == typeof(MapBox))
            {
                var list = new List<CodeInstruction>(instructions);
                var sparse = AccessTools.Method(typeof(ResidentFamilies),nameof(ResidentFamilies.Refresh));
                for (int i = 0; i + 1 < list.Count; i++)
                {
                    var method = list[i].operand as MethodInfo;
                    if (method != null && method.DeclaringType == typeof(MetaSystemManager<Family,FamilyData>) &&
                        method.Name == "beginChecksUnits" && method.GetParameters().Length == 0 &&
                        method.ReturnType == typeof(void) && !method.IsStatic &&
                        (list[i].opcode == OpCodes.Call || list[i].opcode == OpCodes.Callvirt))
                    {
                        list[i].opcode = OpCodes.Call;
                        list[i].operand = sparse;
                        continue;
                    }
                    if (method == null || method.DeclaringType != typeof(Parallel) || method.Name != "ForEach" ||
                        !method.IsGenericMethod || list[i+1].opcode != OpCodes.Pop) continue;
                    var args = method.GetParameters();
                    if (args.Length != 3 || args[0].ParameterType != typeof(IEnumerable<BaseSystemManager>) ||
                        args[1].ParameterType != typeof(ParallelOptions) ||
                        args[2].ParameterType != typeof(Action<BaseSystemManager>)) continue;
                    list[i].operand = AccessTools.Method(typeof(ResidentDispatch),nameof(RefreshLists));
                    list[i+1].opcode = OpCodes.Nop;
                }
                return list;
            }
            bool render = __originalMethod.Name == "precalculateRenderDataParallel";
            bool units = __originalMethod.DeclaringType == typeof(ActorManager);
            var before = render ? AccessTools.Method(typeof(Parallel),"For",
                new[] { typeof(int),typeof(int),typeof(ParallelOptions),typeof(Action<int>) }) :
                AccessTools.Method(units ? typeof(JobManagerBase<BatchActors,Actor>) :
                    typeof(JobManagerBase<BatchBuildings,Building>),"updateBase");
            var after = AccessTools.Method(typeof(ResidentDispatch),render ? nameof(Render) :
                units ? nameof(Actors) : nameof(Buildings));
            var ops = new List<CodeInstruction>(instructions);
            for (int i = 0; i < ops.Count; i++)
            {
                if (!ops[i].Calls(before)) continue;
                // Only replace the original void usage of Parallel.For.
                if (render)
                {
                    if (i + 1 == ops.Count || ops[i + 1].opcode != OpCodes.Pop) continue;
                    ops[i + 1].opcode = OpCodes.Nop;
                }
                ops[i].opcode = OpCodes.Call;
                ops[i].operand = after;
            }
            return ops;
        }
    }
}
