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
            Check.Equal(2, press.SponsorTopic, "Court quote gives priority to active title");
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
            Check.Equal(0, saved.SponsorTopic, "An idle quote finds unfinished work, never a finished title");
            Check.True(saved.Sponsor(14, out topic), "Idle court commissions first unfinished work");
            Check.Equal(0, topic, "Idle order starts with the defense reader");
            Check.Equal(42, saved.Progress(0), "Resumed with previous work intact");
            Check.True(saved.Advance(16, 30) && saved.Begin(1, 16), "Final title available");
            Check.True(saved.Advance(int.MaxValue, int.MaxValue), "Long time jumps do not overflow");
            Check.Equal(7, saved.PublishedMask, "All editions now lendable");
            Check.Equal(9, saved.PublishedCount * ScriptEdition.LiteracyPerBook, "All literacy bonuses earned");
            Check.True(!saved.CanSponsor(17), "Completed library receives no more grants");
            Check.Equal(-1, saved.SponsorTopic, "No completed title is quoted");
            PausedManuscripts();

            Check.Equal(0, ScriptEdition.WordAt(3, 0, 2, false), "Arabic starts at the right edge");
            Check.Equal(0, ScriptEdition.WordAt(5, 0, 0, false), "Mongolian columns start at the left edge");
            Check.Equal(2, ScriptEdition.ParallelWord(3, 4, 0, 0), "VSO opening verb maps to the SOV final verb");
            for (int style = 0; style < CK3LanguageExamples.StyleCount; style++)
            {
                for (int title = 0; title < ScriptEdition.Count; title++)
                {
                    int mask = 0;
                    var sample = CK3LanguageExamples.Get(style, title);
                    for (int word = 0; word < 3; word++)
                    {
                        int shuffled = ScriptEdition.WordAt(style, title, word, true);
                        mask |= 1 << shuffled;
                        for (int local = 0; local < CK3LanguageExamples.StyleCount; local++)
                        {
                            int counterpart = ScriptEdition.ParallelWord(style, local, title, word);
                            var own = CK3LanguageExamples.Get(local, title);
                            Check.Equal(sample.Glosses[word], own.Glosses[counterpart],
                                "A borrowed script compares the same meaning across different word orders");
                        }
                    }
                    Check.Equal(7, mask, "All three word groups are selectable during proofing");
                }
            }

            foreach (string bad in new[] { null, "", "bad|line", "-1|0|0|0|0|0|5|-1", "1|3|0|0|0|0|5|-1",
                "1|0|100|0|0|0|5|-1", "1|1|-1|0|0|0|5|-1", "1|2|0|101|0|0|5|-1", "1|2|0|0|0|8|5|-1",
                "1|0|0|0|0|0|999|-1", "1|0|0|0|0|0|5|999", "1|0|25|24|0|3|5|-1" })
                Check.True(ScriptEdition.Read(bad, 5) == null, "Bad work order rejected: " + bad);
        }

        private static void PausedManuscripts()
        {
            // The original eight-field save format includes a proof mask for
            // all three manuscripts, including work paused before publication.
            const string row = "17|2|25|0|55|5|40|40";
            ScriptEdition press = ScriptEdition.Read(row, 40);
            Check.True(press != null && press.Save() == row, "Legacy unfinished manuscripts round-trip");
            Check.True(!press.CanProof(2) && !press.CanSponsor(40), "Both credits retained for active manuscript");
            int quote = press.Revision;
            Check.True(press.Begin(0, 40) && !press.CanProof(0), "Paused manuscript retains proof credit");
            Check.True(press.Begin(2, 40) && press.Revision != quote, "Switching back invalidates an old quote");
            Check.Equal(row, press.Save(), "Session revisions never affect save compatibility");
            Check.True(press.Begin(1, 40) && press.Proof(1, press.MissingWord(1)),
                "An unproofed title earns its own bonus in the same year");
            Check.True(!press.Advance(40, 34) && !press.CanSponsor(40), "Switching grants no annual work or second patron");
            Check.Equal(25, press.Progress(1), "Only proofreading applied to the newly started title");
            string before = press.Save();
            int topic;
            Check.True(!press.Begin(0, 39) && !press.Sponsor(39, out topic) && !press.Advance(39, 10),
                "Backdated orders and work are rejected");
            Check.Equal(before, press.Save(), "Rejected orders do not change saved state");

            // A grant may land just before the delayed annual stage. Reloading
            // then should apply annual production once, independently of aid.
            Check.True(press.Sponsor(41, out topic) && topic == 1, "Next year's grant applies before the annual tick");
            press = ScriptEdition.Read(press.Save(), 41);
            Check.True(!press.Begin(0, 40) && !press.CanSponsor(41), "Cannot backdate a switch after a grant");
            Check.True(press.Advance(41, 10) && !press.Advance(41, 10), "Pending annual work applied exactly once");
            Check.Equal(65, press.Progress(1), "Annual and proof points remain separate from patronage");
            Check.Equal(25, press.Progress(0), "First paused manuscript unchanged");
            Check.Equal(55, press.Progress(2), "Third paused manuscript unchanged");
            press = ScriptEdition.Read(press.Save(), 41);
            for (int i = 0; i < ScriptEdition.Count; i++)
            {
                Check.True(press.Begin(i, 41) && !press.CanProof(i), "Each proof remains claimed after reload");
                Check.True(!press.CanSponsor(41) && !press.Advance(41, 10), "No duplicated year after resuming");
            }
        }
    }
}
#endif
