using System.Collections.Generic;

namespace CK3TabletopMod
{
    internal static class ResidentPost
    {
        // The stock post pass takes two Unity clock readings per job even
        // with Bench off. Invoke every registered callback, including empty
        // containers, in order and keep the RNG stream and counters intact.
        internal static void Run<TBatch,T>(List<TBatch> batches, float elapsed) where TBatch : Batch<T>
        {
            for (int i = 0; i < batches.Count; i++)
            {
                var batch = batches[i];
                batch._elapsed = elapsed;
                var list = batch.jobs_post;
                int count = list.Count;
                for (int j = 0; j < count; j++)
                {
                    var job = list[j];
                    batch._cur_container = job.container;
                    if (job.current_skips > 0)
                    {
                        job.current_skips--;
                        continue;
                    }
                    job.job_updater();
                    if (job.random_tick_skips > 0)
                        job.current_skips = Randy.randomInt(0,job.random_tick_skips);
                    job.counter += batch._cur_container.Count;
                }
            }
        }
    }
}
