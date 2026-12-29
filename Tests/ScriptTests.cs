#if CK3_RULE_TESTS
using System;

namespace CK3TabletopMod
{
    internal static class ScriptTests
    {
        internal static void Run()
        {
            Check.Equal(10, ScriptEdition.AnnualPoints(-1, -1, false), "A community can print without a city");
            Check.Equal(17, ScriptEdition.AnnualPoints(2, 3, false), "Cities and books both contribute");
            Check.Equal(23, ScriptEdition.AnnualPoints(2, 3, true), "Copying compatible blocks saves work");
            Check.Equal(34, ScriptEdition.AnnualPoints(int.MaxValue, int.MaxValue, true), "Printing speed is bounded");

            ScriptEdition press = new ScriptEdition(long.MaxValue);
            Check.True(!press.Begin(-1, 10) && !press.Begin(3, 10), "Cannot start unlisted titles");
            Check.True(!press.Advance(10, 10), "Reading a title does not start printing");
            Check.True(press.Begin(2, 10), "Player commissions the third title first");
            Check.True(!press.Advance(10, 10), "No free work on opening day");
            Check.True(press.Advance(12, 10), "Catch up skipped years");
            Check.Equal(20, press.Progress(2), "Two years of base production");
            Check.True(!press.Advance(12, 10), "No duplicate year");
            int answer = press.MissingWord(2);
            Check.True(!press.Proof(2, (answer + 1) % 3), "Wrong proof has no reward");
            Check.True(press.Proof(2, answer), "Correct proof accepted");
            Check.True(!press.Proof(2, answer), "Correct proof cannot be farmed");
            Check.Equal(45, press.Progress(2), "Proof reward exactly once");
            Check.True(press.Begin(0, 12), "Another title pauses the current one");
            Check.True(!press.Proof(2, answer), "Stale interaction cannot affect another title");
            Check.True(press.Advance(13, 12), "New work progresses");
            Check.Equal(12, press.Progress(0), "Second order has its own progress");
            Check.Equal(45, press.Progress(2), "Paused work is retained");
            Check.True(press.Begin(2, 13), "Resume paused work");
            int topic;
            Check.True(press.Sponsor(13, out topic), "Court may help");
            Check.Equal(2, topic, "Court honors the selected order");
            ScriptEdition saved = ScriptEdition.Read(press.Save(), 13);
            Check.True(saved != null, "Workshop reload");
            Check.Equal(press.Save(), saved.Save(), "All state survives a save, including 64-bit IDs");
            Check.True(!saved.Sponsor(13, out topic) && !saved.CanProof(2), "Proof and court cooldown persist");
            Check.True(saved.Advance(14, 34), "Finish order");
            Check.Equal(100, saved.Progress(2), "Overproduction is capped");
            Check.Equal(1, saved.PublishedCount, "One reader can be used in lessons");
            Check.Equal(4, saved.PublishedMask, "Only the correct title is available to loan");
            Check.Equal(-1, saved.Active, "Completed jobs release their workshop");
            Check.True(!saved.Begin(2, 14), "Completed book cannot be reprinted for another bonus");
            Check.True(saved.Sponsor(14, out topic), "Idle court commissions first unfinished work");
            Check.Equal(0, topic, "Idle order starts with the defense reader");
            Check.Equal(42, saved.Progress(0), "Resumed with previous work intact");
            Check.True(saved.Advance(16, 30) && saved.Begin(1, 16), "Final title available");
            Check.True(saved.Advance(int.MaxValue, int.MaxValue), "Long time jumps do not overflow");
            Check.Equal(7, saved.PublishedMask, "All editions now lendable");
            Check.Equal(9, saved.PublishedCount * ScriptEdition.LiteracyPerBook, "All literacy bonuses earned");
            Check.True(!saved.CanSponsor(17), "Completed library receives no more grants");

            foreach (string bad in new[] { null, "", "bad|line", "-1|0|0|0|0|0|5|-1", "1|3|0|0|0|0|5|-1",
                "1|0|100|0|0|0|5|-1", "1|1|-1|0|0|0|5|-1", "1|2|0|101|0|0|5|-1", "1|2|0|0|0|8|5|-1",
                "1|0|0|0|0|0|999|-1", "1|0|0|0|0|0|5|999" })
                Check.True(ScriptEdition.Read(bad, 5) == null, "Bad work order rejected: " + bad);
        }
    }
}
#endif
