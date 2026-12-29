#if CK3_RULE_TESTS
using Rules = CK3TabletopMod.CK3CavalryRules;
using Clip = CK3TabletopMod.CK3CavalryRules.Clip;

namespace CK3TabletopMod
{
    internal static class CavalryTests
    {
        internal static void Run()
        {
            Check.Equal(0, Rules.Allowance(3, true, true), "A tiny formation does not create mounts");
            Check.Equal(1, Rules.Allowance(4, false, false), "First ordinary squad");
            Check.Equal(2, Rules.Allowance(20, false, false), "One ordinary mount per ten");
            Check.Equal(4, Rules.Allowance(20, true, false), "Steppe riders");
            Check.Equal(5, Rules.Allowance(20, true, true), "A steppe army with the armored tradition");
            Check.Equal(3, Rules.Allowance(int.MaxValue, false, false), "Ordinary formation limit");
            Check.Equal(4, Rules.Allowance(int.MaxValue, false, true), "Armored formation limit");
            Check.Equal(6, Rules.Allowance(int.MaxValue, true, true), "Elite formation limit");
            Check.True(Rules.AutoLimit < Rules.WorldLimit, "Automatic musters leave room for player orders");

            Check.True(Rules.Matches(long.MaxValue, 42, long.MaxValue, 42), "Reciprocal 64-bit actor IDs survive saves");
            Check.True(!Rules.Matches(710, 7, 711, 7), "Two horses cannot restore the same owner");
            Check.True(!Rules.Matches(710, 8, 710, 7), "A cloned rider cannot take another rider's horse");
            Check.True(!Rules.Matches(710, 710, 710, 710), "An actor cannot mount itself");
            Check.True(!Rules.Matches(0, 7, 0, 7), "Missing save data does not create a mount");

            Rules.Run run = new Rules.Run();
            run.Travel(1, 0, .2f, .2);
            run.Travel(1, 0, .2f, .4);
            Check.True(!run.Ready(.4), "Short rushes have no impulse");
            run.Travel(1, 0, .2f, .6);
            Check.True(run.InLine(2, .15f, .6), "Three real tiles of run-up arm the charge");
            Check.True(!run.InLine(-1, 0, .6), "No backwards hits");
            Check.True(!run.InLine(.1f, 1, .6), "No side hits");
            Check.True(!run.InLine(4, 0, .6), "Long-reach weapons do not launch distant targets");
            Check.True(run.InLine(0, 0, .6), "Overlapping targets use the last travel direction");
            Check.True(run.Ready(.8), "A brief AI stop allows the next attack check");
            Check.True(!run.Ready(1.1), "Stopping cannot store a charge");
            run.Travel(1, 0, .2f, 1.4);
            Check.Equal(1f, run.Distance, "Restart from a stop");
            run.Travel(0, 1, .2f, 1.6);
            Check.Equal(1f, run.Distance, "Sharp turns reset the run");
            run.Travel(0, -1, .2f, 1.8);
            Check.Equal(1f, run.Distance, "Direction reversals cannot bank distance");
            run.Travel(0, -10, .1f, 1.9);
            Check.Equal(0f, run.Distance, "Teleporting cannot charge");
            run.Travel(0, -.15f, .2f, 2.1);
            Check.Equal(0f, run.Distance, "Idle movement is too slow");
            run.Travel(0, -3, .2f, 2.3);
            Check.True(run.InLine(0, -1, 2.3), "North and south movement is independent of sprite facing");
            run.Spend(2.3);
            Check.True(!run.Ready(2.3), "One impact per charge");
            run.Travel(3, 0, .2f, 4.0);
            Check.Equal(0f, run.Distance, "No run-up while recovering");
            run.Interrupt();
            Check.True(run.ReadyAt > 7, "Dismounting preserves the cooldown");
            run.Travel(2, 2.5f, .2f, 7.6);
            Check.True(run.InLine(1, 1, 7.6), "A fresh diagonal charge works after recovery");
            run.Interrupt();
            Check.True(!run.Ready(7.6), "External force cancels momentum");
            run.Travel(1, 0, .15f, 8);
            run.Travel(.8f, .6f, .15f, 8.15);
            run.Travel(.28f, .96f, .15f, 8.30);
            Check.True(!run.Ready(8.30), "Gentle steps around a tight curve do not form a straight charge");
            run.Travel(float.NaN, 0, .15f, 8.45);
            Check.Equal(0f, run.Distance, "An invalid position cannot transfer momentum");
            run.Travel(1, 0, 0, 8.45);
            Check.Equal(0f, run.Distance, "Zero-duration updates do not add momentum");

            // Every atlas row must actually visit every column, then either
            // loop cleanly or hold its last pose, independent of render speed.
            for (int row = 0; row < Rules.Rows; row++)
            {
                Clip clip = (Clip)row;
                int seen = 0;
                for (int ms = 0; ms < 2400; ms += 5)
                {
                    int col = Rules.Frame(clip, ms / 1000.0) - row * Rules.Columns;
                    if (col < 0 || col >= Rules.Columns) { seen = -1; break; }
                    seen |= 1 << col;
                }
                Check.Equal(255, seen, "All eight distinct frame indices for " + clip);
                int last = Rules.Frame(clip, 24.0) - row * Rules.Columns;
                Check.Equal(clip <= Clip.Charge ? 0 : 7, last, "Loop or clamp " + clip);
            }
            int mount = (int)Clip.Mount * Rules.Columns;
            Check.Equal(mount + 7, Rules.Frame(Clip.Mount, 0, true), "Dismount starts in the saddle");
            Check.Equal(mount, Rules.Frame(Clip.Mount, Rules.MountTime, true), "Dismount ends on foot");
            Check.Equal(95, Rules.Frame(Clip.Fall, 1), "The death pose is the last frame of the sheet");
            Check.Equal(0, Rules.Frame(Clip.Idle, -.1), "Clock correction stays within the atlas");
        }
    }
}
#endif
