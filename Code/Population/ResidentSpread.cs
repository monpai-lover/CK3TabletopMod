namespace CK3TabletopMod
{
    internal static class ResidentSpread
    {
        // The fastest native tree interval is 10 world seconds. At x5 the
        // simulation advances 0.1 per frame. Co-prime steps separate adjacent
        // batches across 100 ticks and only offset the first timer.
        internal static float First(int batch)
        {
            return ((batch%100)*37%100+.5f)*.1f;
        }

        // Phase the initial two-second loyalty check over all twenty x5
        // ticks. The game keeps its own reset and any immediate recheck.
        internal static float Loyalty(int index, float due)
        {
            return System.Math.Min(due, ((index%20)*7%20+.5f)*.1f);
        }

        // Native town construction retries after five world seconds.
        // Interleave neighbouring entries even if the roster is sorted
        // by creation time or has fewer than 50 towns.
        internal static float Town(int index)
        {
            int phase = (index%50)*19%50;
            return (phase+.5f)*.1f;
        }
    }
}
