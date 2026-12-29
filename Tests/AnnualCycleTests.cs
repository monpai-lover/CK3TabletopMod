#if CK3_RULE_TESTS
using System;

namespace CK3TabletopMod
{
    internal static class AnnualCycleTests
    {
        private static CK3AnnualCycle Reload(CK3AnnualCycle saved, int now)
        {
            var restored = new CK3AnnualCycle();
            restored.Restore(saved.LastYear, saved.NextStage, saved.QueuedYears, now);
            return restored;
        }

        internal static void Run()
        {
            var cycle = new CK3AnnualCycle();
            Check.Equal(0, cycle.Observe(1066), "Fresh bookmarks owe no past revenue");
            Check.Equal(0, cycle.NextStage, "Idle until time changes");
            Check.Equal(0, cycle.Observe(1065), "A replay cannot take the calendar backwards");

            // Save immediately after a year changes, between every pair of
            // frames and after the last payment. Include several consecutive reloads.
            for (int stop = 0; stop <= CK3AnnualCycle.LastStage; stop++)
            {
                cycle.Reset(1066);
                Check.Equal(1, cycle.Observe(1067), "One new year");
                var calls = new int[CK3AnnualCycle.LastStage + 1];
                int drift = 0;
                for (int frame = 0; frame <= CK3AnnualCycle.LastStage; frame++)
                {
                    if (frame == stop)
                    {
                        cycle = Reload(Reload(cycle, 1067), 1067);
                        Check.Equal(0, cycle.Observe(1067), "Loading is not a new year");
                    }
                    int stage = cycle.Take(out int year, out int dy);
                    if (stage > 0) calls[stage]++;
                    if (year != 1067 || (stage != 1 && dy != 0)) throw new Exception("Bad year after load");
                    drift += dy;
                }
                Check.Equal(1, drift, "Annual drift consumed once");
                Check.True(Array.TrueForAll(calls, count => count <= 1) &&
                    Array.IndexOf(calls, 0, 1) < 0, "No duplicate or omitted stages on reload at " + stop);
            }

            // A high-speed survey can notice a second year halfway through
            // the first. Its drift and learning must stay in the next cycle.
            cycle.Reset(0);
            cycle.Observe(1);
            for (int i = 0; i < 7; i++) cycle.Take(out _, out _);
            cycle.Observe(2);
            cycle.Observe(3);
            cycle = Reload(cycle, 4);
            Check.Equal(1, cycle.Observe(4), "Year boundary crossed before saving");
            for (int expected = 8; expected <= CK3AnnualCycle.LastStage; expected++)
            {
                Check.Equal(expected, cycle.Take(out int year, out int elapsed), "Recover the unfinished cycle");
                Check.True(year == 1 && elapsed == 0, "Tutor, culture and religious ledgers use the same original year");
                cycle = Reload(cycle, 4);
            }
            Check.Equal(1, cycle.Take(out int next, out int years), "Start queued cycle");
            Check.True(years == 3 && next == 4, "Skipped time affects drift once");
            Check.Equal(0, cycle.QueuedYears, "Queue drained");

            cycle.Restore(970, 0, 0, 971);
            Check.Equal(1, cycle.Observe(971), "An older save can still advance from its drift year");
            cycle.Restore(1090, 11, 0, 1089);
            Check.True(cycle.NextStage == 0 && cycle.LastYear == 1089, "Future records cannot freeze advancement");
            cycle.Restore(-1, 2, 0, 1234);
            Check.Equal(0, cycle.NextStage, "Missing year cannot authorize a partial cycle");
            cycle.Restore(4, 99, 0, 4);
            Check.Equal(0, cycle.NextStage, "Unknown stage ignored");
            cycle.Restore(4, 1, 0, 4);
            Check.Equal(0, cycle.NextStage, "Zero drift cannot restart the cycle");
            cycle.Restore(4, 6, 5, 4);
            Check.Equal(0, cycle.NextStage, "Invalid backlog ignored");

            var rng = new Random(1851);
            cycle.Reset(0);
            int world = 0, advanced = 0, phase = 0;
            for (int frame = 0; frame < 6000 || cycle.NextStage != 0; frame++)
            {
                if (frame < 6000 && rng.Next(6) == 0) world += rng.Next(1, 4);
                if (rng.Next(3) == 0) cycle = Reload(cycle, world);
                cycle.Observe(world);
                int stage = cycle.Take(out int account, out int yearsDue);
                if (stage == 0) continue;
                advanced += yearsDue;
                if (account != advanced || stage != phase + 1 || (stage == 1) != (yearsDue > 0))
                    throw new Exception("Lost or duplicated a year at frame " + frame);
                phase = stage == CK3AnnualCycle.LastStage ? 0 : stage;
            }
            Check.True(phase == 0 && advanced == world, "All drift delivered over high-speed saves");
        }
    }
}
#endif
