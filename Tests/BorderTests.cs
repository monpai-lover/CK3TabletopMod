#if CK3_RULE_TESTS
using System;
using System.Collections.Generic;
using System.Text;
using static CK3TabletopMod.CK3ToponymRules;

namespace CK3TabletopMod
{
    internal static class BorderTests
    {
        private static CK3DeJureRegister Map(int width, int height, params ushort[] cells)
        {
            var data = new CK3DeJureRegister(width, height, cells);
            int count = 0;
            foreach (ushort c in cells) count = Math.Max(count, c);
            for (int t = 0; t < 6; t++)
            {
                for (int j = 0; j < count; j++)
                    data.Titles[t].Add(new DeJureTitle { Parent = t == 5 ? -1 : j / 2, Name = t + "-" + j,
                        Named = true, ToponymStyle = t, HolderId = 100 + j, HoldYears = 12 });
                count = (count + 1) / 2;
            }
            Check.True(data.Rebuild(), "valid map");
            return data;
        }

        private static CK3BorderPlan Plan(CK3DeJureRegister map, BorderTool op, int selected, int cell,
            int tier = 0, int radius = 0, bool ok = true, Func<int, bool> land = null)
        {
            var edit = CK3BorderPlan.Prepare(map, op, tier, selected, cell, radius, land ?? (z => true), out string why);
            Check.True(ok == (edit != null), "unexpected " + op + " result " + why);
            Check.Equal(ok, string.IsNullOrEmpty(why), "failure feedback");
            if (edit == null) return null;
            Check.True(edit.Cells.Count > 0, "nonempty preview");
            Check.True(edit.After.Rebuild(edit.After.Duchy), "all child-parent references and IDs valid");
            return edit;
        }

        private static CK3DeJureRegister Reload(CK3DeJureRegister data)
        {
            var write = new StringBuilder();
            data.WriteTitles(write);
            var read = new CK3DeJureRegister(data.Width, data.Height);
            Check.True(read.ReadTitles(write.ToString(), false, new List<string[]>(), new List<string[]>()), "read titles");
            read.County = CK3DeJureRegister.Unpack(CK3DeJureRegister.Pack(data.County), data.County.Length);
            Check.True(read.Rebuild(CK3DeJureRegister.Unpack(CK3DeJureRegister.Pack(data.Duchy), data.Duchy.Length)),
                "county map agrees with duchy map");
            Check.True(read.County.AsSpan().SequenceEqual(data.County), "no missing land");
            Check.True(read.March.AsSpan().SequenceEqual(data.March), "no missing vassals");
            var again = new StringBuilder();
            read.WriteTitles(again);
            Check.Equal(write.ToString(), again.ToString(), "title and parent round-trip");
            return read;
        }

        private static void Projection()
        {
            var full = new List<int>();
            for (int z = 0; z < 192 * 96; z++) full.Add(z);
            var rectangle = new CK3BorderShape(192, full);
            Check.Equal(96, rectangle.Fill.Count, "one strip per row");
            Check.Equal(4, rectangle.Edges.Count, "no internal borders");
            var random = new Random(7991);
            for (int i = 0; i < 28; i++)
            {
                int w = random.Next(1,36), h = random.Next(1,21);
                var cells = new HashSet<int>();
                for (int z = 0; z < w*h; z++)
                    if (random.Next(3) > 0) cells.Add(z);
                var shape = new CK3BorderShape(w, cells);
                var painted = new HashSet<int>();
                int area = 0, outline = 0, expected = 0;
                foreach (var r in shape.Fill)
                    for (int x = r.X; x < r.EndX; x++)
                    {
                        area++;
                        painted.Add(r.Y*w+x);
                    }
                foreach (var edge in shape.Edges)
                    outline += edge.EndX-edge.X+edge.EndY-edge.Y;
                foreach (int z in cells)
                {
                    if (z % w == 0 || !cells.Contains(z-1)) expected++;
                    if (z % w == w-1 || !cells.Contains(z+1)) expected++;
                    if (!cells.Contains(z+w)) expected++;
                    if (!cells.Contains(z-w)) expected++;
                }
                Check.True(area == cells.Count && painted.SetEquals(cells), "projection never paints a hole");
                Check.Equal(expected, outline, "island and lake perimeter with row wrapping");
            }
        }

        private static void ConfirmShape(CK3DeJureRegister expected, CK3DeJureRegister value)
        {
            Check.True(value != null && value.Rebuild(), "history yields a valid map");
            Check.True(value.County.AsSpan().SequenceEqual(expected.County), "history restores all county cells");
            for (int tier = 0; tier < CK3DeJureRegister.Tiers; tier++)
            {
                var a = expected.Titles[tier];
                var b = value.Titles[tier];
                Check.True(a.Count <= b.Count, "title IDs never shift");
                for (int i = 0; i < b.Count; i++)
                {
                    if (i >= a.Count)
                        Check.True(b[i].ZoneCount == 0 && b[i].Destroyed && b[i].Parent == -1,
                            "unwound foundation stays retired");
                    else
                        Check.True(a[i].ZoneCount == b[i].ZoneCount && a[i].Parent == b[i].Parent,
                            "history preserves the six-tier tree");
                }
            }
        }

        private static void EditHistory()
        {
            var initial = Map(8, 2, 1,1,2,2,3,3,4,4, 1,1,2,2,3,3,4,4);
            var chain = new List<CK3DeJureRegister> { initial };
            var split = Plan(initial, BorderTool.Found, -1, 0).After;
            split.Titles[0][4].Name = "清河";
            split.Titles[0][4].ToponymStyle = -2;
            split.Titles[0][4].History.Add(new TitleHistoryEntry { Year = 870 });
            chain.Add(split);
            var extend = Plan(split, BorderTool.Extend, 4, 1).After;
            chain.Add(extend);
            var sublease = Plan(extend, BorderTool.Extend, 0, 4, 1).After;
            chain.Add(sublease);
            var merge = Plan(sublease, BorderTool.Merge, 0, 0).After;
            chain.Add(merge);
            var blank = Plan(merge, BorderTool.Erase, 0, 0, 5).After;
            chain.Add(blank);
            chain.Add(Plan(blank, BorderTool.Found, -1, 1).After);
            var back = new Stack<CK3BorderStep>();
            var ahead = new Stack<CK3BorderStep>();
            for (int i = 1; i < chain.Count; i++)
                back.Push(CK3BorderStep.Capture(chain[i - 1], chain[i]));
            var live = chain[chain.Count - 1];
            for (int pass = 0; pass < 3; pass++)
            {
                for (int i = chain.Count - 2; i >= 0; i--)
                {
                    var restored = back.Pop().Restore(live);
                    ConfirmShape(chain[i], restored);
                    if (i == 1)
                    {
                        Check.Equal("清河", restored.Titles[0][4].Name, "manual toponym on restored charter");
                        Check.Equal(870, restored.Titles[0][4].History[0].Year, "restored title chronicle");
                    }
                    if (i == 3)
                    {
                        restored.Titles[0][1].Name = "临河县";
                        restored.Titles[0][1].HolderId = 509;
                        restored.Titles[0][1].History.Add(new TitleHistoryEntry { Year = 910 + pass });
                    }
                    ahead.Push(CK3BorderStep.Capture(live, restored));
                    live = restored;
                }
                Check.Equal("临河县", live.Titles[0][1].Name, "preserve a renamed surviving title");
                Check.Equal(509L, live.Titles[0][1].HolderId, "never replace a new holder");
                Check.Equal(pass + 1, live.Titles[0][1].History.Count, "chronicle grows once per succession");
                for (int i = 1; i < chain.Count; i++)
                {
                    var restored = ahead.Pop().Restore(live);
                    ConfirmShape(chain[i], restored);
                    if (i == 1) Check.Equal("清河", restored.Titles[0][4].Name, "redo keeps manual name");
                    back.Push(CK3BorderStep.Capture(live, restored));
                    live = restored;
                }
            }
            var bad = extend.Copy();
            bad.County[1] = 0;
            Check.True(CK3BorderStep.Capture(split, extend).Restore(bad) == null, "reject changed cell");
            bad = sublease.Copy();
            bad.Titles[0][2].Parent = 1;
            Check.True(CK3BorderStep.Capture(extend, sublease).Restore(bad) == null, "reject changed parent");
            var longCoast = new ushort[512 * 512];
            longCoast[1] = 1;
            var coast = Map(512, 512, longCoast);
            var take = Plan(coast, BorderTool.Extend, 0, 0);
            var step = CK3BorderStep.Capture(coast, take.After);
            Check.True(step.EstimatedBytes <= 512, "single-cell edits store no copy of the giant map");
            ConfirmShape(coast, step.Restore(take.After));
        }

        private static void UncharteredSettlements()
        {
            var free = Map(5, 1, 1, 1, 0, 2, 2);
            foreach (var tool in new[] { BorderTool.Extend, BorderTool.Found })
            {
                var claimed = Plan(free, tool, tool == BorderTool.Found ? -1 : 0, 2).After;
                var undo = CK3BorderStep.Capture(free, claimed);
                Check.True(undo.ClaimsFreeLand, "remember an unchartered city's prior name on " + tool);
                var restored = undo.Restore(claimed);
                Check.Equal((ushort)0, restored.County[2], "undo makes the city unchartered");
                var redo = CK3BorderStep.Capture(claimed, restored);
                Check.True(!redo.ClaimsFreeLand, "an assigned city can recover its name from the county");
                Check.True(CK3BorderStep.Capture(restored, redo.Restore(restored)).ClaimsFreeLand,
                    "redo can capture a newly arrived city's name for the next undo");
            }
            var split = Plan(free, BorderTool.Found, -1, 1).After;
            Check.True(!CK3BorderStep.Capture(free, split).ClaimsFreeLand,
                "a split between two counties leaves unrelated free settlements alone");
        }


        // Deliberately independent hierarchies let a single county reorder all six tiers.
        private static CK3DeJureRegister Survey(params ushort[] cells)
        {
            var register = new CK3DeJureRegister(cells.Length, 1, cells);
            int count = 0;
            foreach (ushort cell in cells) count = Math.Max(count, cell);
            for (int tier = 0; tier < CK3DeJureRegister.Tiers; tier++)
                for (int i = 0; i < count; i++)
                    register.Titles[tier].Add(new DeJureTitle { Parent = tier == 5 ? -1 : i });
            Check.True(register.Rebuild(), "valid detached survey");
            return register;
        }

        private static void SurveyContinuity()
        {
            var old = Survey(1,1,1,2,2,2,4,4,0);
            for (int t = 0; t < CK3DeJureRegister.Tiers; t++)
            {
                DeJureTitle title = old.Titles[t][0];
                title.Name = "清泉" + t;
                title.Named = true;
                title.ToponymStyle = t - 1;
                title.LocalStyle = 7;
                title.LocalStem = "旧读法";
                title.Display = "旧称";
                title.HolderId = 602;
                title.HoldYears = 42;
                title.HolderSinceYear = 820;
                title.HolderName = "赤海王国";
                title.HolderRulerName = "伊凡";
                title.ExplicitHolder = true;
                title.IsEmergentReady = t == 1;
                title.ControlPercent = 84;
                title.TopControllerId = 89;
                title.History.Add(new TitleHistoryEntry { Year = 820, RealmId = 602, RealmName = title.HolderName,
                    RulerName = title.HolderRulerName, ReasonZh = "授予", ReasonEn = "Granted" });
            }
            old.Titles[2][1].Destroyed = true;
            old.Titles[0][1].Name = "故都";
            old.Titles[0][1].ToponymStyle = -2;
            old.Titles[0][1].Named = true;
            var next = Survey(2,2,2,1,1,1,0,0,4);
            var links = CK3DeJureContinuity.Match(old, next);
            var preview = new CK3DeJureForecast(old, next, links.NewIndex);
            Check.True(preview.Changed && preview.AddedLand == 1 && preview.RemovedLand == 2, "changed survey coverage");
            Check.True(links.NewIndex(-1, 0) == -1 && links.NewIndex(6, 0) == -1 &&
                links.NewIndex(0, -1) == -1 && links.NewIndex(0, 4) == -1, "invalid saved primary has no successor");
            for (int t = 0; t < CK3DeJureRegister.Tiers; t++)
            {
                Check.True(links.NewIndex(t, 0) == 1 && links.NewIndex(t, 1) == 0, "same land, swapped IDs");
                Check.True(links.NewIndex(t, 2) == -1 && links.NewIndex(t, 3) == -1, "retired and reused IDs rejected");
                Check.True(preview.Layers[t].Retained == 2 && preview.Layers[t].ChangedArea == 3,
                    "the preview excludes a renumbering from changed area");
                DeJureTitle title = next.Titles[t][1];
                Check.True(title.Name == "清泉" + t && title.Named && title.ToponymStyle == t - 1,
                    "unsettled and settled names keep their founding style");
                Check.True(title.Parent == (t == 5 ? -1 : 1) && title.ZoneCount == 3 && title.Cx == 1,
                    "proposal keeps its new geometry and parent");
                Check.True(title.HolderId == 602 && title.HoldYears == 42 && title.HolderSinceYear == 820 &&
                    title.HolderName == "赤海王国" && title.HolderRulerName == "伊凡" && title.ExplicitHolder &&
                    title.IsEmergentReady == (t == 1), "holder, age and emergence retained");
                Check.True(title.LocalStyle == -1 && title.LocalStem == "" && title.Display == "" &&
                    title.ControlPercent == 0 && title.TopControllerId == 0, "fresh survey does its own localisation and control");
                Check.True(title.History.Count == 1 && title.History[0].Year == 820 &&
                    title.History[0].ReasonEn == "Granted" && title.History[0].ReasonZh == "授予", "chronicle follows the grant");
            }
            Check.True(next.Titles[2][0].Destroyed, "vacant titles do not spontaneously reappear");
            Check.True(next.Titles[0][0].Name == "故都" && next.Titles[0][0].ToponymStyle == -2, "manual lock follows swap");
            var again = Survey(1,1,1,2,2,2,0,0,4);
            var reverse = CK3DeJureContinuity.Match(next, again);
            Check.True(!new CK3DeJureForecast(next, again, reverse.NewIndex).Changed, "ID-only survey leaves borders unchanged");
            Check.True(again.Titles[0][0].History.Count == 1 && again.Titles[0][0].HoldYears == 42, "repetition does not age a grant");
            next.Titles[0][1].History[0].Year++;
            next.Titles[0][1].History.Clear();
            Check.True(old.Titles[0][0].History[0].Year == 820 && old.Titles[0][0].Display == "旧称" &&
                old.County[0] == 1 && old.Titles[0][1].Name == "故都", "preview never changes the old register");
            var elsewhere = Survey(1,1);
            Check.True(CK3DeJureContinuity.Match(old, elsewhere).NewIndex(0, 0) < 0 &&
                !elsewhere.Titles[0][0].Named, "different map dimensions never transfer identity");
        }

        private static void SurveySplitsAndMergers()
        {
            var old = Survey(1,1,1,1,2,2);
            var left = old.Titles[0][0];
            var right = old.Titles[0][1];
            left.Name = "平原";
            left.Named = true;
            left.HolderId = 7;
            left.HoldYears = 51;
            right.Name = "海岬";
            right.Named = true;
            right.ToponymStyle = -2;
            right.HolderId = 8;
            var split = Survey(1,1,2,2,2,2);
            var links = CK3DeJureContinuity.Match(old, split);
            Check.True(links.NewIndex(0, 0) < 0 && links.NewIndex(0, 1) < 0, "exactly half on either side is insufficient");
            Check.True(!split.Titles[0][0].Named && split.Titles[0][1].Name == "海岬" &&
                split.Titles[0][1].HolderId == 0, "manual name alone can survive a tie");
            var view = new CK3DeJureForecast(old, split, links.NewIndex);
            Check.True(view.Layers[0].AddedEdges == 1 && view.Layers[0].RemovedEdges == 1 &&
                view.Layers[0].Retained == 0, "one internal boundary moved");
            var merged = Survey(1,1,1,1,1,1);
            links = CK3DeJureContinuity.Match(old, merged);
            Check.True(links.NewIndex(0, 0) == 0 && links.NewIndex(0, 1) < 0, "only one title can survive the merger");
            Check.True(merged.Titles[0][0].Name == "海岬" && merged.Titles[0][0].ToponymStyle == -2 &&
                merged.Titles[0][0].HolderId == 7 && merged.Titles[0][0].HoldYears == 51,
                "a minority manual name takes priority without moving its former grant");
            Check.True(CK3DeJureForecast.SameDesign(merged, merged.Copy()), "unchanged survey confirmation");
            left.ToponymStyle = -2;
            var revised = Survey(1,1,1,1,1,1);
            CK3DeJureContinuity.Match(old, revised);
            Check.True(revised.Titles[0][0].Name == "平原" && !CK3DeJureForecast.SameDesign(merged, revised),
                "stronger lock wins and invalidates the previous preview");
            var divided = Survey(1,1,2,2,3,3);
            links = CK3DeJureContinuity.Match(old, divided);
            Check.True(links.NewIndex(0, 0) == -1 && divided.Titles[0][0].Name == "平原" &&
                !divided.Titles[0][1].Named && divided.Titles[0][2].Name == "海岬", "a split can never duplicate a lock");
            var majority = Survey(2,2,2,1,1,1);
            links = CK3DeJureContinuity.Match(old, majority);
            Check.True(links.NewIndex(0, 0) == 1 && links.NewIndex(0, 1) == 0 &&
                majority.Titles[0][1].ZoneCount == 3 && majority.Titles[0][1].HolderId == 7, "two unequal majorities transfer once each");
        }

        private static void ReadingContinuity()
        {
            var old = Survey(1,1,1,1,2,2,3,3);
            var left = old.Titles[0][0];
            left.Name = "白泉";
            left.Named = true;
            left.ToponymStyle = 0;
            left.HolderId = 409;
            SetReading(left, 1, "White Spring");
            SetReading(left, 2, "Λευκή Πηγή");
            var right = old.Titles[0][1];
            right.Name = "渡口";
            right.Named = true;
            right.ToponymStyle = Locked;
            SetReading(right, 2, "Πέρασμα");
            SetReading(old.Titles[0][2], 3, "الثغر");

            var split = Survey(2,2,1,1,3,3,0,0);
            var matches = CK3DeJureContinuity.Match(old, split);
            var view = new CK3DeJureForecast(old, split, matches.NewIndex);
            var winner = split.Titles[0][0];
            Check.True(view.BeforeLocks == 3 && view.AfterLocks == 2 && matches.NewIndex(0, 0) < 0 &&
                !winner.Named && winner.ToponymStyle == Unsettled && winner.HolderId == 0 && winner.SameReadings(left),
                "an equal split preserves one set of exceptions without moving its old root or holder");
            Check.True(matches.ManualSuccessor(0, 0) == 0 && matches.ManualSuccessor(0, 1) == 2 &&
                matches.ManualSuccessor(0, 2) == -1 && matches.ManualSuccessor(1, 0) == -1 &&
                matches.ManualSuccessor(-1, 0) == -1 && matches.ManualSuccessor(6, 0) == -1 &&
                matches.ManualSuccessor(0, -1) == -1 && matches.ManualSuccessor(0, 3) == -1,
                "only a transferred manual name has a destination, independent of identity");
            Check.True(!split.Titles[0][1].HasReadings && split.Titles[0][2].SameManualName(right),
                "a base lock and its local readings count once and follow one successor");
            CK3DeJureContinuity.Match(old, split);
            Check.True(!split.Titles[0][1].HasReadings, "rechecking a split cannot multiply a name");
            AssignNames(split.Titles[0], 0, 423, t => Land.Plain);
            Check.True(winner.Named && winner.ToponymStyle == Unsettled && SettlementName(winner, 1) == "White Spring",
                "a new title can draw its own root beneath a surviving override");

            var merged = Survey(1,1,1,1,1,1,0,0);
            matches = CK3DeJureContinuity.Match(old, merged);
            var forecast = new CK3DeJureForecast(old, merged, matches.NewIndex);
            var inherited = merged.Titles[0][0];
            Check.True(inherited.Name == left.Name && inherited.ToponymStyle == 0 &&
                inherited.HolderId == 409 && inherited.SameReadings(left) && forecast.AfterLocks == 1,
                "the largest shared area wins a contested title without mixing other readings");
            Check.True(forecast.SameManualNames(view) && !forecast.SameManualNames(null),
                "manual source snapshots compare independently of the proposed borders");
            var revised = merged.Copy();
            SetReading(revised.Titles[0][0], 1, "Well");
            Check.True(!CK3DeJureForecast.SameDesign(merged, revised) && Custom(inherited, 1) == "White Spring",
                "changing a reading invalidates the proposal without mutating the original map");
            SetReading(old.Titles[0][2], 3, "الساحل");
            var newer = Survey(1,1,1,1,1,1,0,0);
            var fresh = CK3DeJureContinuity.Match(old, newer);
            Check.True(CK3DeJureForecast.SameDesign(merged, newer) &&
                !forecast.SameManualNames(new CK3DeJureForecast(old, newer, fresh.NewIndex)),
                "edits on a disappearing title still invalidate the preview");
            SetReading(inherited, 1, "New Well");
            Check.Equal("White Spring", Custom(left, 1), "an inherited array is detached from its source");

            // Same spelling does not imply the same place. The smaller overlap
            // of title 2 remains available if title 1 already took its first choice.
            var same = Survey(1,1,1,2,2,2,2);
            var next = Survey(1,1,1,1,1,2,2);
            SetReading(same.Titles[2][0], 1, "Bali");
            SetReading(same.Titles[2][1], 1, "Bali");
            CK3DeJureContinuity.Match(same, next);
            CK3DeJureContinuity.Match(same, next);
            SetReading(next.Titles[2][0], 1, "Bali (Bale)");
            Check.True(Custom(next.Titles[2][1], 1) == "Bali" && Custom(same.Titles[2][0], 1) == "Bali",
                "homonymous duchies keep independent names and copies after overlap matching");
            var swap = Survey(2,2,2,1,1,1,1);
            for (int t = 0; t < CK3DeJureRegister.Tiers; t++)
                SetReading(same.Titles[t][0], 6, "मण्डल " + t);
            var swapped = CK3DeJureContinuity.Match(same, swap);
            var saved = Reload(swap);
            for (int t = 0; t < CK3DeJureRegister.Tiers; t++)
                Check.True(swapped.ManualSuccessor(t, 0) == 1 &&
                    Custom(saved.Titles[t][1], 6) == "मण्डल " + t && Custom(saved.Titles[t][0], 6) == "",
                    "reading follows geography across a renumbering on layer " + t);
        }

        // Each row is an old county, each column is a proposed county. Extra
        // rows without expected destinations supply land without player names.
        private static void Contest(int[,] overlaps, int[] expected, string reason, string[] labels = null)
        {
            var before = new List<ushort>();
            var after = new List<ushort>();
            for (int i = 0; i < overlaps.GetLength(0); i++)
            for (int j = 0; j < overlaps.GetLength(1); j++)
            for (int z = 0; z < overlaps[i, j]; z++)
            {
                before.Add((ushort)(i + 1));
                after.Add((ushort)(j + 1));
            }
            for (int direction = 0; direction < 2; direction++)
            {
                var old = Survey(before.ToArray());
                var next = Survey(after.ToArray());
                for (int i = 0; i < expected.Length; i++)
                {
                    var from = old.Titles[0][i];
                    from.Name = "原名" + i;
                    from.Named = true;
                    from.ToponymStyle = labels != null || i % 2 == 0 ? 0 : Locked;
                    SetReading(from, 3, labels == null ? "别称" + i : labels[i]);
                }
                for (int pass = 0; pass < 2; pass++)
                {
                    var links = CK3DeJureContinuity.Match(old, next);
                    var preview = new CK3DeJureForecast(old, next, links.NewIndex, links.ManualSuccessor);
                    int awards = 0;
                    for (int i = 0; i < expected.Length; i++)
                    {
                        int j = links.ManualSuccessor(0, i);
                        Check.Equal(expected[i], j, reason + " for source " + i);
                        if (j < 0) continue;
                        awards++;
                        Check.True(overlaps[i, j] > 0 && old.Titles[0][i].SameManualName(next.Titles[0][j]),
                            "a successful claim moves the whole set to a real overlap");
                    }
                    Check.True(preview.BeforeLocks == expected.Length && preview.AfterLocks == awards &&
                        preview.KeptNames.Count == awards && preview.LostNames.Count == expected.Length - awards,
                        "forecast and individual destinations agree");
                    foreach (var entry in preview.KeptNames)
                        Check.True(entry.Target == expected[entry.Index] &&
                            entry.Overlap == overlaps[entry.Index, entry.Target],
                            "the review lists the final assignment and its exact shared area");
                }
                before.Reverse();
                after.Reverse();
            }
        }

        private static void ContestedNames()
        {
            Contest(new[,] { { 4, 3 }, { 4, 0 } }, new[] { 1, 0 },
                "redirect the first winner to preserve both names");
            Contest(new[,] { { 4, 3 }, { 4, 0 } }, new[] { 1, 0 },
                "a repeated proposal with equal labels still represents both places", new[] { "同名", "同名" });
            Contest(new[,] { { 2, 0, 0 }, { 3, 0, 2 }, { 3, 1, 1 } }, new[] { 0, 2, 1 },
                "existing homonyms do not change a repeated contest", new[] { "海湾", "林地", "海湾" });
            Contest(new[,] { { 5, 3 }, { 4, 0 } }, new[] { 0, -1 },
                "a majority of both regions protects the original winner");
            Contest(new[,] { { 5, 2 }, { 5, 0 } }, new[] { 0, -1 },
                "an odd area rounds its half-area requirement up");
            Contest(new[,] { { 90, 1 }, { 1, 0 }, { 100, 0 } }, new[] { 0, -1 },
                "never trade ninety shared cells for a single distant cell");
            Contest(new[,] { { 6, 3 }, { 2, 0 }, { 4, 0 } }, new[] { 0, -1 },
                "even half-area moves cannot shrink total coverage");
            Contest(new[,] { { 4, 3, 3 }, { 4, 0, 0 } }, new[] { 1, 0 },
                "equal coverage uses the stable destination ID");
            Contest(new[,] { { 8, 0, 4, 0 }, { 0, 7, 6, 0 }, { 0, 0, 7, 6 },
                { 3, 2, 0, 0 }, { 5, 5, 0, 0 } }, new[] { 0, 2, 3, 1 },
                "a second route of the same length can preserve more land than the first");

            var source = Survey(1,1,1);
            var targetMap = Survey(1,1,2);
            SetReading(source.Titles[0][0], 1, "Elm");
            SetReading(targetMap.Titles[0][0], 1, "Birch");
            var independent = CK3DeJureContinuity.Match(source, targetMap);
            Check.True(independent.ManualSuccessor(0, 0) == 1 &&
                Custom(targetMap.Titles[0][0], 1) == "Birch" && Custom(targetMap.Titles[0][1], 1) == "Elm",
                "respect a pre-existing edit and use another real overlap");

            // A long chain must not depend on recursive stack depth.
            const int count = 2048;
            var a = new ushort[2 * count - 1];
            var b = new ushort[a.Length];
            for (int i = 0; i < count - 1; i++)
            {
                a[2 * i] = a[2 * i + 1] = b[2 * i] = (ushort)(i + 1);
                b[2 * i + 1] = (ushort)(i + 2);
            }
            a[a.Length - 1] = count;
            b[b.Length - 1] = 1;
            var old = Survey(a);
            var next = Survey(b);
            for (int i = 0; i < count; i++) SetReading(old.Titles[0][i], 1, "Port " + i);
            var match = CK3DeJureContinuity.Match(old, next);
            bool intact = true;
            for (int i = 0; i < count; i++)
            {
                int target = (i + 1) % count;
                intact &= match.ManualSuccessor(0, i) == target &&
                    Custom(next.Titles[0][target], 1) == "Port " + i;
            }
            Check.True(intact, "a long non-recursive path transfers every island name once");
        }

        private static void CrowdedMerger()
        {
            var before = new List<ushort>();
            var after = new List<ushort>();
            void Share(int old, int next, int area)
            {
                for (int i = 0; i < area; i++)
                {
                    before.Add((ushort)old);
                    after.Add((ushort)next);
                }
            }
            // The 120 one-destination claims cannot pay for shifting all 64
            // winners. They must leave the separate two-name contest unaffected.
            for (int i = 1; i <= 64; i++)
            {
                Share(i, i, 4);
                Share(i, i + 1, 3);
                Share(0, i, 1);
            }
            for (int i = 65; i <= 184; i++) Share(i, 1, 3);
            Share(185, 66, 2);
            Share(185, 67, 1);
            Share(186, 66, 2);
            var previous = Survey(before.ToArray());
            var proposed = Survey(after.ToArray());
            for (int i = 0; i < 186; i++) SetReading(previous.Titles[0][i], 1, "Town " + i);
            var matches = CK3DeJureContinuity.Match(previous, proposed);
            Check.True(matches.ManualSuccessor(0, 0) == 0 && matches.ManualSuccessor(0, 64) == -1 &&
                matches.ManualSuccessor(0, 184) == 66 && matches.ManualSuccessor(0, 185) == 65,
                "a crowded merger leaves useful alternatives on an unrelated island");
        }

        private static void ReadingEditHistory()
        {
            var map = Map(4, 1, 1,1,2,2);
            var plain = Plan(map, BorderTool.Erase, 0, 1);
            long bytes = CK3BorderStep.Capture(map, plain.After).EstimatedBytes;
            SetReading(map.Titles[0][0], 1, "Harbour");
            SetReading(map.Titles[0][0], 4, "湊");
            var edit = Plan(map, BorderTool.Erase, 0, 1);
            Check.True(!plain.SameChange(edit), "a newly customized area requires a new deletion preview");
            SetReading(map.Titles[0][1], 1, "Mill");
            var live = Plan(map, BorderTool.Erase, 0, 1);
            Check.True(edit.SameChange(live), "unrelated titles keep their latest reading at confirmation");
            var undo = CK3BorderStep.Capture(map, live.After);
            Check.True(undo.EstimatedBytes > bytes + 96, "lost custom readings count against the undo budget");
            SetReading(map.Titles[0][0], 1, "Outside");
            SetReading(live.After.Titles[0][1], 1, "King's Mill");
            var restored = undo.Restore(live.After);
            Check.True(Custom(restored.Titles[0][0], 1) == "Harbour" && Custom(restored.Titles[0][0], 4) == "湊" &&
                Custom(restored.Titles[0][1], 1) == "King's Mill", "undo restores lost names and respects later edits");
            var redo = CK3BorderStep.Capture(live.After, restored);
            SetReading(restored.Titles[0][0], 1, "West Port");
            var erased = redo.Restore(restored);
            var recovered = CK3BorderStep.Capture(restored, erased).Restore(erased);
            Check.True(!erased.Active(0, 0) && Custom(recovered.Titles[0][0], 1) == "West Port" &&
                Custom(undo.Restore(live.After).Titles[0][0], 1) == "Harbour",
                "a later undo restores the newest name without mutating the first snapshot");
            var charter = Plan(erased, BorderTool.Found, -1, 0);
            var town = charter.After.Titles[0][charter.Selected];
            Check.True(!town.HasReadings, "a fresh legal grant never reuses an erased title's exceptions");
            SetReading(town, 7, "Vân Đồn");
            var withdrawn = CK3BorderStep.Capture(erased, charter.After).Restore(charter.After);
            var reissued = CK3BorderStep.Capture(charter.After, withdrawn).Restore(withdrawn);
            Check.Equal("Vân Đồn", Custom(Reload(reissued).Titles[0][charter.Selected], 7),
                "redo of a foundation preserves its independently edited reading");
        }

        internal static void Run()
        {
            Projection();
            EditHistory();
            UncharteredSettlements();
            SurveyContinuity();
            SurveySplitsAndMergers();
            ReadingContinuity();
            ContestedNames();
            CrowdedMerger();
            ReadingEditHistory();
            var virgin = Reload(Map(2, 1, 0, 0));
            Check.Equal(0, virgin.Titles[2].Count, "untouched ocean stays distinct from retired land");
            Check.Equal(6, Plan(virgin, BorderTool.Found, -1, 1).Created, "new island in a virgin ocean");
            Check.True(!virgin.ReadTitles("", false, new List<string[]>(), new List<string[]>()),
                "a truncated save is never treated as an ocean");
            var r = Map(6, 2, 1,1,1,2,2,2, 1,1,1,2,2,2);
            r.Titles[0][0].ToponymStyle = -2;
            r.Titles[0][0].Name = "白|水\n城";
            var saved = Reload(r);
            Check.Equal("白 水 城", saved.Titles[0][0].Name, "safe text");
            Check.Equal(-2, saved.Titles[0][0].ToponymStyle, "manual lock saved");
            Check.Equal(12, saved.Titles[5][0].ZoneCount, "upper areas");
            Check.Equal(2.5f, saved.Titles[5][0].Cx, "upper centroid X");
            Check.Equal(.5f, saved.Titles[1][0].Cy, "march centroid Y");
            Check.Equal(2, saved.Titles[1][0].TotalChildCount, "built children");
            var e = Plan(r, BorderTool.Extend, 0, 3);
            Check.True(e.SameChange(Plan(r, BorderTool.Extend, 0, 3)), "fresh confirmation");
            Check.True(!e.SameChange(Plan(Reload(r), BorderTool.Extend, 0, 3)), "reject identical new world");
            var changed = Plan(r, BorderTool.Extend, 0, 3);
            changed.After.Titles[2][0].Parent = -1;
            Check.True(!e.SameChange(changed), "parent drift invalidates a preview");
            Check.Equal(7, e.AreaAfter, "land expands");
            Check.Equal(5, e.After.Titles[0][1].ZoneCount, "neighbor shrinks");
            Check.True(e.SingleSource == 1 && e.Sources == 1 && e.FreeLand == 0, "donor and preview");
            Func<int, int, bool> canal = (a,b) => (a%6 < 3) == (b%6 < 3);
            Check.True(CK3BorderPlan.Prepare(r, BorderTool.Extend, 0, 0, 3, 0, z => true, out _, canal) == null,
                "a canal blocks annexation even with adjacent shore zones");
            var banks = Map(6,2, 1,1,1,0,0,0, 1,1,1,0,0,0);
            var dry = CK3BorderPlan.Prepare(banks, BorderTool.Found, 0, -1, 3, 2, z => true, out _, canal);
            Check.True(dry != null && dry.Created == 6 && dry.FreeLand == dry.Cells.Count && dry.Sources == 0,
                "independent new shore hierarchy");
            Check.True(dry.After.At(5, 3) != dry.After.At(5, 2), "new shore not attached across the canal");
            Check.Equal(6, r.Titles[0][0].ZoneCount, "preview does not edit live data");
            Check.Equal(2, (int)r.County[3], "preview does not mutate map");
            e.After.Titles[0][0].History.Add(new TitleHistoryEntry { Year = 1111 });
            Check.Equal(0, r.Titles[0][0].History.Count, "independent history");
            Plan(r, BorderTool.Extend, 0, 5, ok:false);
            Plan(r, BorderTool.Extend, 0, 0, ok:false);
            Plan(r, BorderTool.Extend, 48, 3, ok:false);
            Plan(r, BorderTool.Extend, 0, 3, ok:false, land: z => false);
            Plan(r, BorderTool.Trim, 0, 5, ok:false);
            Plan(r, BorderTool.Found, -1, -1, ok:false);
            Plan(r, BorderTool.Found, -1, 1, radius:6, ok:false);
            Plan(r, BorderTool.Inspect, 0, 0, ok:false);
            var trimmed = Plan(r, BorderTool.Trim, 0, 2).After;
            Check.Equal(-1, trimmed.At(5, 2), "trim releases whole ancestry");
            Check.Equal(5, trimmed.Titles[0][0].ZoneCount, "trim");
            var split = Plan(r, BorderTool.Found, -1, 0);
            Check.Equal(2, split.Selected, "new ID");
            Check.Equal(1, split.Created, "no duplicate hierarchy");
            Check.Equal(0, split.After.Titles[0][2].Parent, "sibling keeps parent");
            Check.Equal(3, split.After.Titles[1][0].TotalChildCount, "new direct vassal");
            Plan(split.After, BorderTool.Trim, 2, 0, ok:false);
            Plan(split.After, BorderTool.Extend, 0, 0, ok:false);
            var combined = Plan(split.After, BorderTool.Merge, 0, 0);
            Check.True(combined.After.County.AsSpan().SequenceEqual(r.County), "recover original ownership");
            Check.True(!combined.After.Active(0,2), "no ghost territory");
            Check.Equal(0L, combined.After.Titles[0][2].HolderId, "retired titles have no holder");
            Check.Equal(1, combined.Retired, "one retired ID");
            var interim = split.After.Copy();
            Check.True(interim.Rebuild(), "live interim map");
            interim.Titles[0][0].Name = "西澜";
            interim.Titles[0][1].HolderId = 810;
            interim.Titles[0][1].History.Add(new TitleHistoryEntry { Year = 1071 });
            var restored = CK3BorderStep.Capture(r, interim).Restore(interim);
            Check.True(restored.County.AsSpan().SequenceEqual(r.County), "undo restores geography");
            Check.Equal("西澜", restored.Titles[0][0].Name, "undo preserves rename");
            Check.Equal(810L,restored.Titles[0][1].HolderId, "undo preserves new ruler");
            Check.Equal(1,restored.Titles[0][1].History.Count, "undo preserves succession");
            Check.True(!restored.Active(0,2) && restored.Titles[0][2].Destroyed, "undone new grant retired");
            Check.Equal(3,Plan(Reload(restored), BorderTool.Found, -1, 0).Selected, "no reuse even after undo");
            Check.True(CK3BorderStep.Capture(interim, r) == null, "unsafe title truncation rejected");
            var undoCombine = CK3BorderStep.Capture(split.After, combined.After).Restore(combined.After);
            Check.True(undoCombine.Active(0,2), "undo merge brings back the original title");
            Check.True(undoCombine.County.AsSpan().SequenceEqual(split.After.County), "undo merged borders");
            var removed = Plan(r, BorderTool.Erase, 0, 1);
            Check.Equal(-1, removed.Selected, "erased deselects");
            Check.Equal(1, removed.After.At(0,3), "unaffected ID never shifts");
            Check.Equal(6, removed.After.Titles[5][0].ZoneCount, "areas propagate");
            var replacement = Plan(Reload(removed.After), BorderTool.Found, -1, 2);
            Check.Equal(2, replacement.Selected, "retired IDs never reused");

            var islands = Map(6, 1, 1,1,0,0,0,0);
            var founded = Plan(islands, BorderTool.Found, -1, 5, radius:3, land:z => z != 3);
            Check.Equal(6, founded.Created, "new island has a full chain");
            Check.Equal(2, founded.Cells.Count, "brush stops at water");
            Check.True(founded.After.At(5,5) != islands.At(5,0), "no cross-sea attachment");
            Plan(founded.After, BorderTool.Merge, 0, 5, ok:false);
            Plan(islands, BorderTool.Found, -1, 4, 1, ok:false);
            Plan(islands, BorderTool.Trim, 0, 1, 1, ok:false);
            var narrow = Map(5,1, 1,1,1,1,1);
            Plan(narrow, BorderTool.Trim, 0, 2, ok:false);
            Plan(narrow, BorderTool.Found, -1, 2, ok:false);
            var higher = Map(8,1, 1,1,2,2,3,3,4,4);
            var take = Plan(higher, BorderTool.Extend, 0, 4, 1);
            Check.Equal(2, take.Cells.Count, "higher adjustments transfer an entire subordinate");
            Check.Equal(0, take.After.At(1, 5), "march transfer");
            Check.Equal(2, take.After.At(0, 5), "county ID retained");
            Check.Equal(6, take.After.Titles[1][0].ZoneCount, "new march area");
            var give = Plan(take.After, BorderTool.Trim, 0, 5, 1);
            Check.True(give.After.March.AsSpan().SequenceEqual(higher.March), "trim cedes to touching neighbor");
            Check.Equal(1, give.Recipient, "recipient named");
            var divided = Plan(higher, BorderTool.Found, -1, 3, 1);
            Check.Equal(2, divided.After.At(1, 2), "march split");
            var merged = Plan(higher, BorderTool.Merge, 0, 7, 1);
            Check.Equal(0, merged.After.At(1, 7), "merge children");
            Check.Equal(4, merged.After.Titles[1][0].TotalChildCount, "merge child count");
            var voided = Plan(higher, BorderTool.Erase, 0, 0, 5);
            Check.Equal(10, voided.Retired, "all descendants retired");
            Check.Equal(0, Reload(voided.After).Titles[5][0].ZoneCount, "blank map survives reload");
            Check.Equal(6, Plan(voided.After, BorderTool.Found, -1, 3).Created, "can recolonize blank map");

            var thirtyTwo = new ushort[64];
            for (int i = 0; i < 64; i++) thirtyTwo[i] = (ushort)(i/2+1);
            var wide = Map(64,1, thirtyTwo);
            for (int tier = 0; tier < 6; tier++)
            {
                var splitLevel = Plan(wide, BorderTool.Found, -1, 0, tier);
                Check.Equal(1 << tier, splitLevel.AreaAfter, "correct transfer size at tier " + tier);
                Reload(splitLevel.After);
            }
            var moved = Map(6,2, 2,2,2,1,1,1, 2,2,2,1,1,1);
            moved.InheritManualNames(saved);
            Check.Equal(-2, moved.Titles[0][1].ToponymStyle, "manual name follows overlap");
            Check.Equal("白 水 城", moved.Titles[0][1].Name, "manual base kept");
            Check.Equal(0, moved.Titles[0][0].ToponymStyle, "unrelated title unchanged");

            var big = new ushort[150000];
            big[0] = big[big.Length-1] = ushort.MaxValue;
            Check.True(CK3DeJureRegister.Unpack(CK3DeJureRegister.Pack(big), big.Length).AsSpan().SequenceEqual(big), "long RLE runs");
            Check.True(CK3DeJureRegister.Unpack("garbage", 1) == null, "invalid base64");
            Check.True(CK3DeJureRegister.Unpack("AQAAAA==", 1) == null, "zero-length run");
            Check.True(CK3DeJureRegister.Unpack("AQACAA==", 1) == null, "run overflow");
            Check.True(CK3DeJureRegister.Unpack("AQABAA==", 2) == null, "truncated map");
            Check.True(CK3DeJureRegister.Unpack("AQABAAE=", 1) == null, "trailing byte");
            Check.True(!saved.Copy().Rebuild(new ushort[12]), "conflicting maps");
            var bad = saved.Copy();
            bad.Titles[0][0].Parent = 9;
            Check.True(!bad.Rebuild(), "invalid parent");
            bad = saved.Copy();
            bad.County[0] = 300;
            Check.True(!bad.Rebuild(), "invalid ID");
            var legacy = new CK3DeJureRegister(1,1);
            var history = new List<string[]>();
            var flags = new List<string[]>();
            Check.True(legacy.ReadTitles("D|旧公|0|1|9|20\nK|旧王|0|1\nE|旧帝|0|1\nH|霸|-1|1\n" +
                "M|旧侯|0|1|9|11|1\nTX|1|0|9|11|1\nTH|2|0|15|9|国|王|立\n",true,history,flags),"v5 titles");
            Check.Equal(1, history.Count,"v5 histories");
            Check.Equal(1, flags.Count,"v5 flags");
            Check.Equal(20,legacy.Titles[2][0].HoldYears,"legacy holder years");
            Check.True(legacy.Titles[1][0].IsEmergentReady,"legacy march status");
        }
    }
}
#endif
