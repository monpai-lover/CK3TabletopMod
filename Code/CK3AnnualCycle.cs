namespace CK3TabletopMod
{
    // The world is serializable between any two frame updates. Save the next
    // stage alongside the observed year so an interrupted year can finish once.
    internal sealed class CK3AnnualCycle
    {
        internal const int LastStage = 12;
        internal int LastYear { get; private set; } = -1;
        internal int NextStage { get; private set; }
        internal int QueuedYears { get; private set; }

        internal void Reset(int year = -1)
        {
            LastYear = year;
            NextStage = QueuedYears = 0;
        }

        internal void Restore(int savedYear, int next, int queued, int now)
        {
            if (savedYear < 0 || savedYear > now)
            {
                Reset(now);
                return;
            }
            Reset(savedYear);
            // Old saves have the year only. Never replay earlier payments on
            // the strength of a missing, corrupt or unknown stage number.
            if (next < 1 || next > LastStage || queued < 0 || queued > savedYear ||
                (next == 1 && queued == 0)) return;
            NextStage = next;
            QueuedYears = queued;
        }

        internal int Observe(int year)
        {
            if (LastYear < 0) LastYear = year;
            if (year <= LastYear) return 0;
            int delta = year - LastYear;
            LastYear = year;
            QueuedYears += delta;
            if (NextStage == 0) NextStage = 1;
            return delta;
        }

        // Claim before dispatch. Some stages can themselves flush map data
        // or trigger another survey. New time belongs to the following cycle.
        internal int Take(out int year, out int driftYears)
        {
            int stage = NextStage;
            driftYears = 0;
            if (stage == 1)
            {
                driftYears = QueuedYears;
                QueuedYears = 0;
            }
            year = LastYear - QueuedYears;
            if (stage != 0)
                NextStage = stage < LastStage ? stage + 1 : (QueuedYears > 0 ? 1 : 0);
            return stage;
        }
    }
}
