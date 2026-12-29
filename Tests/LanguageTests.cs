#if CK3_RULE_TESTS
using System;
using System.Collections.Generic;
using Ledger = CK3TabletopMod.CK3LanguageSchoolLedger;

namespace CK3TabletopMod
{
    internal static class LanguageTests
    {
        internal static void Run()
        {
            Readings();
            Examinations();
            AnnualLessons();
            ReciprocalSupport();
            StudyPlans();
            RoleChanges();
            TeacherReplacement();
            LanguageAdoption();
            RepeatedMigration();
            PrimaryLanguageIndex();
            CivicRecruitment();
            EnrollmentLimits();
            SaveSafety();
        }

        private static void Readings()
        {
            string[] order = { "SVO", "SOV", "SVO", "VSO", "SOV", "SOV", "SOV", "SVO" };
            string[] translation = { "国王守护城池", "商人运送谷物", "使者携来书信", "僧人分发食物", "骑兵追赶敌人" };
            Check.Equal(translation.Length, CK3LanguageExamples.TopicCount, "All five subjects appear in a lesson");
            var distinct = new HashSet<string>();
            var annotations = new HashSet<string>();
            for (int style = 0; style < order.Length; ++style)
            {
                Check.Equal(order[style], CK3LanguageExamples.Model(style).Order, "Grammar exemplar order");
                for (int topic = 0; topic < translation.Length; ++topic)
                {
                    var sentence = CK3LanguageExamples.Get(style, topic);
                    Check.True(!string.IsNullOrEmpty(sentence.Note) && annotations.Add(sentence.Note),
                        "Each topic has its own explanation");
                    Check.True(distinct.Add(sentence.Text) && sentence.Roman.Length > 0 &&
                        sentence.Text == string.Join(style == 0 || style == 4 || style == 7 ? "" : " ", sentence.Words),
                        "Every example has a distinct reading in its own orthography");
                    Check.True(sentence.Roman == string.Join(" ", sentence.Readings) &&
                        !Array.Exists(sentence.Readings, string.IsNullOrWhiteSpace) &&
                        !Array.Exists(sentence.Roman.ToCharArray(), ch => ch < ' ' || ch > '~'),
                        "All three word groups have a basic Latin transcription for the text fallback");
                    string chinese = "";
                    foreach (char role in "SVO") chinese += sentence.Glosses[sentence.Order.IndexOf(role)];
                    Check.True(translation[topic] == chinese && sentence.Translation == chinese,
                        "Subject, verb and object retain their meanings when reordered");
                }
            }
            Check.Equal("国王守护城池", CK3LanguageExamples.Get(-1, 99).Text, "Invalid selection falls back safely");
            Check.True(CK3LanguageExamples.Get(5, 4).Words[1].Contains("\u202f") &&
                CK3LanguageExamples.Get(5, 4).Words[2].Contains("\u180e"), "Mongolian suffix and final vowel keep their joining controls");
            var merchant = CK3LanguageExamples.Get(5, 1);
            Check.True(merchant.Words[2].Contains("ᠭᠡᠭᠡ") && merchant.Readings[2] == "tegege-ne" &&
                merchant.Note.Contains(merchant.Readings[2]) && merchant.Note.Contains(merchant.Readings[1]),
                "The two repeated ge groups survive in both the Mongolian reading and its annotation");
            for (int topic = 0; topic < CK3LanguageExamples.TopicCount; ++topic)
            {
                var verb = CK3LanguageExamples.Get(5, topic).Readings[2];
                Check.True(verb.EndsWith("-na", StringComparison.Ordinal) || verb.EndsWith("-ne", StringComparison.Ordinal),
                    "Mongolian verb endings use the same boundary in every transcription");
            }
            Check.True(CK3LanguageExamples.Get(3, 3).Words[0].Contains("\u0651") &&
                CK3LanguageExamples.Get(3, 4).Words[2].Contains("\u0651"), "Double consonants retain their Arabic shadda marks");
        }

        private static void Examinations()
        {
            for (int style = 0; style < CK3LanguageExamples.StyleCount; ++style)
            {
                for (int topic = 0; topic < CK3LanguageExamples.TopicCount; ++topic)
                {
                    var phrase = CK3LanguageExamples.Get(style, topic);
                    int year = 3 * topic;
                    var syntax = CK3LanguageExamples.Ask(style, 3, 6, year);
                    var order = CK3LanguageExamples.Ask(style, 3, 6, year + 1);
                    var vocabulary = CK3LanguageExamples.Ask(style, 3, 6, year + 2);
                    int word = vocabulary.Answer;
                    Check.True(syntax.Topic == topic && order.Topic == topic && vocabulary.Topic == topic,
                        "Every exam links back to the exact reading used for its prompt");
                    Check.True(syntax.Prompt.Contains(phrase.Readings[word]) &&
                        syntax.Choices[syntax.Answer] == CK3LanguageExamples.Role(phrase.Order[word]),
                        "Syntax quiz uses the source-language role");
                    Check.Equal(string.Join(" · ", phrase.Glosses), order.Choices[order.Answer],
                        "Translating the word order uses this construction");
                    Check.True(order.Explanation.Contains(order.Choices[order.Answer]) && order.Explanation.Contains(phrase.Roman),
                        "Word order feedback pairs the correct choice with the actual teacher's reading");
                    Check.True(vocabulary.Prompt.Contains(phrase.Glosses[word]) &&
                        vocabulary.Choices[word] == phrase.Readings[word] && new HashSet<string>(vocabulary.Choices).Count == 3,
                        "Vocabulary quiz uses the source-language reading and three distinct choices");
                }
            }
            var a = CK3LanguageExamples.Ask(5, long.MaxValue, long.MaxValue - 7, int.MaxValue);
            var b = CK3LanguageExamples.Ask(5, long.MaxValue, long.MaxValue - 7, int.MaxValue);
            Check.True(a.Topic == b.Topic && a.Prompt == b.Prompt && a.Answer == b.Answer &&
                new HashSet<string>(a.Choices).Count == 3, "Exercise is deterministic with distinct choices");

            var ledger = new Ledger();
            ledger.Begin(1, 11, 2, 22, 10, false, false, out _);
            ledger.Advance(11, id => id * 11, id => true, row => 97, null);
            var lesson = ledger.Current(1);
            var before = CK3LanguageExamples.Ask(3, lesson.Student, lesson.Target, 11);
            Check.True(ledger.Practice(lesson, 11, false) && ledger.ReplaceTutor(lesson, 3, 11),
                "A pupil who needs a new teacher keeps the attempt just made");
            ledger = Ledger.Decode(ledger.Encode(), 11);
            lesson = ledger.Current(1);
            var after = CK3LanguageExamples.Ask(3, lesson.Student, lesson.Target, 11);
            Check.True(before.Topic == after.Topic && before.Prompt == after.Prompt && before.Answer == after.Answer &&
                !ledger.Practice(lesson, 11, true) && lesson.Score == 97,
                "Replacing a teacher and reloading cannot reroll the annual exam or retry an incorrect answer");
            Check.True(ledger.Practice(lesson, 12, true) && lesson.Score == 100 && !lesson.Active,
                "Next year's correct answer only credits the three points needed to graduate");
        }

        private static void StudyPlans()
        {
            int[] scores = { 0, 1, 24, 25, 26, 58, 59, 60, 61, 88, 98, 99, 100 };
            int[] rates = { 8, 13, 21, 29 };
            foreach (int first in scores)
            foreach (int second in scores)
            foreach (int a in rates)
            {
                int b = 37 - a;
                var ledger = new Ledger();
                ledger.Begin(1, 10, 2, 20, 0, true, false, out _);
                var left = ledger.Current(1);
                var right = ledger.Current(2);
                left.Score = first;
                right.Score = second;
                if (first == 100) left.Tutor = 0;
                if (second == 100) right.Tutor = 0;
                Ledger.ProjectExchange(first, second, a, b, out var planA, out var planB);
                int interpretA = 0, interpretB = 0, finishA = 0, finishB = 0;
                for (int year = 1; year <= 13; ++year)
                {
                    int oldLeft = left.Score, oldRight = right.Score;
                    ledger.Advance(year, id => id * 10, id => true,
                        row => (row.Student == 1 ? a : b) + ledger.TutorSupport(row.Tutor, row.Native), null);
                    if (year == 1)
                        Check.True(planA.Next == left.Score && planB.Next == right.Score,
                            "Reciprocal plan projects both next-year scores before either partner advances");
                    if (oldLeft < 60 && left.Score >= 60) interpretA = year;
                    if (oldRight < 60 && right.Score >= 60) interpretB = year;
                    if (oldLeft < 100 && left.Score == 100) finishA = year;
                    if (oldRight < 100 && right.Score == 100) finishB = year;
                    if (left.Score == 100 && right.Score == 100) break;
                }
                Check.True(left.Score == 100 && right.Score == 100 &&
                    planA.InterpreterIn == interpretA && planB.InterpreterIn == interpretB &&
                    planA.FluentIn == finishA && planB.FluentIn == finishB,
                    "The displayed milestones match annual settlement even when one partner graduates early");
            }
        }

        private static void ReciprocalSupport()
        {
            var ledger = new Ledger();
            ledger.Begin(1, 10, 2, 20, 1, true, false, out _);
            var jump = Ledger.Decode(ledger.Encode(), 1);
            Func<long, long> native = id => id * 10;
            Func<Ledger.Lesson, int> rate = row => 25 + ledger.TutorSupport(row.Tutor, row.Native);
            ledger.Advance(2, native, id => true, rate, null);
            Check.True(ledger.Current(1).Score == 25 && ledger.Current(2).Score == 25,
                "Neither partner can use the other's new skill before the next year");
            ledger.Advance(3, native, id => true, rate, null);
            Check.True(ledger.Current(1).Score == 52 && ledger.Current(2).Score == 52,
                "Conversational tutors teach two extra points per year");
            ledger.Advance(4, native, id => true, rate, null);
            Check.Equal(3, ledger.TutorSupport(1, 20), "Qualified tutors teach three additional points");
            jump.Advance(4, native, id => true, row => 25 + jump.TutorSupport(row.Tutor, row.Native), null);
            Check.Equal(ledger.Encode(), jump.Encode(), "Skipped years and annual callbacks produce identical exchanges");
            ledger.Pause(ledger.Current(1));
            Check.True(ledger.TutorSupport(1, 20) == 3 && ledger.TutorSupport(1, 30) == 0,
                "Teachers retain the languages they actually learned");
        }

        private static void AnnualLessons()
        {
            Check.Equal(8, Ledger.Rate(-5, -7, 0, 3, false, -1), "Distant unfamiliar syntax");
            Check.Equal(10, Ledger.Rate(0, 0, 0, 2, false, 0), "Same word order across traditions");
            Check.Equal(29, Ledger.Rate(int.MaxValue, int.MaxValue, 1, 1, true, 7), "Bounded aptitude, city and reader bonuses");
            for (int editions = 0; editions <= CK3LanguageExamples.TopicCount; ++editions)
                Check.Equal(8 + editions, Ledger.Rate(0, 0, 0, 1, false, editions), "Each published title aids study exactly once");
            string reason;
            var ledger = new Ledger();
            Check.True(!ledger.Begin(1, 11, 2, 11, 10, false, false, out reason), "Not a foreign language");
            Check.True(!ledger.Begin(1, 11, 1, 22, 10, false, false, out reason), "Cannot be one's own teacher");
            Check.True(ledger.Begin(1, 11, 2, 22, 10, true, false, out reason), "Reciprocal lessons open");
            Check.Equal(2, ledger.Lessons.Count, "Both people now learn");
            Check.True(!ledger.Begin(3, 33, 1, 11, 10, true, false, out reason) && ledger.Current(3) == null,
                "An occupied seat cannot start half a reciprocal pair");
            Check.True(!ledger.Begin(1, 11, 3, 33, 10, false, false, out reason), "Only one active course per student");
            Func<long, long> native = actor => actor * 11;
            ledger.Advance(10, native, id => true, lesson => 20, null);
            Ledger.Lesson a = ledger.Current(1);
            Ledger.Lesson b = ledger.Current(2);
            Check.Equal(0, a.Score, "No automatic credit on enrollment");
            Check.True(ledger.Practice(a, 10, false) && !ledger.Practice(a, 10, true) && a.Score == 0,
                "Wrong answer uses the year's attempt, no extra points");
            Check.True(ledger.Practice(b, 10, true) && b.Score == Ledger.PracticeGain, "Independent exercise bonus");
            Check.True(ledger.Sponsor(b, 10) && b.Score == 20, "Court support adds 15");
            var saved = ledger.Encode();
            ledger = Ledger.Decode(saved, 10);
            Check.Equal(saved, ledger.Encode(), "Lossless proficiency, enrollment and cooldown save");
            a = ledger.Current(1);
            b = ledger.Current(2);
            Check.True(!ledger.Practice(a, 10, true) && !ledger.Sponsor(b, 10), "Cooldowns survive reload");
            ledger.Advance(12, native, id => true, lesson => 20, null);
            ledger.Advance(12, native, id => true, lesson => 20, null);
            Check.True(a.Score == 40 && b.Score == 60, "Skipped years and duplicate callbacks");
            Check.True(ledger.Interpreters(11, 22) == null && ledger.Interpreters(22, 11)[0] == b,
                "Only qualified students appear in the spoken-language index");
            Check.True(ledger.Interpreters(22, 33) == null, "Unrelated languages skip the interpreter list");
            Check.True(ledger.Sponsor(a, 12) && ledger.Practice(a, 12, true) &&
                ledger.Interpreters(11, 22)[0] == a, "Exercise crosses the interpreter threshold immediately");
            string label = "同文书契";
            Check.True(Ledger.Communication(100, 60, ref label) == 100 && label == "同文书契",
                "A stronger written channel stays intact");
            Check.True(Ledger.Communication(40, 59, ref label) == 40 &&
                Ledger.Communication(40, 60, ref label) == 60 && label == "通事传译", "Oral interpretation opens a new route");
            Check.True(Ledger.Opinion(59) == 0 && Ledger.Opinion(60) == 3 &&
                Ledger.Opinion(99) == 3 && Ledger.Opinion(100) == 6, "Diplomacy tiers");
            ledger.Pause(b);
            Check.True(!ledger.Practice(b, 13, true) && !ledger.Sponsor(b, 13), "No instant gains during a pause");
            ledger.Advance(85, native, id => true, lesson => 20, null);
            Check.True(a.Score == 100 && !a.Active && b.Score == 60, "Graduation frees a seat, pause keeps progress");
            Check.True(!ledger.Begin(1, 11, 2, 22, 85, false, false, out reason), "No duplicate certificate");
            Check.True(ledger.Begin(2, 22, 1, 11, 85, false, false, out reason), "Resumption preserves skill");
            ledger.Advance(86, native, id => true, lesson => 20, null);
            Check.Equal(80, b.Score, "No credit for the paused interval");
            ledger.Advance(int.MaxValue, native, id => true, lesson => int.MaxValue, null);
            Check.Equal(100, b.Score, "Large year jumps cannot overflow");
        }

        private static void RoleChanges()
        {
            string reason;
            var ledger = new Ledger();
            ledger.Begin(1, 10, 2, 20, 0, false, false, out reason);
            var row = ledger.Current(1);
            ledger.Advance(3, id => id * 10, id => true, r => 25, null);
            ledger.Advance(4, id => id == 1 ? 10 : 0, id => true, r => 25, null);
            Check.True(!row.Active && row.Score == 75, "Death of a tutor pauses training without erasing learning");
            Check.True(ledger.Begin(1, 10, 3, 20, 4, false, false, out reason), "A new tutor can take over");
            ledger.Advance(5, id => id == 1 ? 40 : 20, id => true, r => 10, null);
            Check.True(row.Native == 40 && ledger.Interpreters(10, 20) == null && ledger.Interpreters(40, 20)[0] == row,
                "Primary language changes migrate the interpreter index");
            ledger.Advance(6, id => 0, id => true, r => 10, null);
            Check.True(ledger.Lessons.Count == 0 && ledger.Interpreters(40, 20) == null, "Deceased students no longer give bonuses");
            ledger.Begin(1, 10, 3, 20, 6, false, false, out reason);
            ledger.Advance(7, id => id == 1 ? 10 : 20, id => id != 20, r => 10, null);
            Check.Equal(0, ledger.Lessons.Count, "No lessons in a vanished language");
            ledger.Begin(1, 10, 3, 20, 7, false, false, out reason);
            ledger.Sponsor(ledger.Current(1), 7);
            ledger.Pause(ledger.Current(1));
            ledger.Begin(1, 10, 5, 30, 7, false, false, out reason);
            Check.True(!ledger.Sponsor(ledger.Current(1), 7), "Changing subject does not reset a person's grant");
        }

        private static void TeacherReplacement()
        {
            var ledger = new Ledger();
            ledger.Begin(1, 10, 2, 20, 2, false, false, out _);
            var row = ledger.Current(1);
            ledger.Advance(4, actor => actor == 1 ? 10 : 20, id => true, r => 10, null);
            ledger.Practice(row, 4, true);
            ledger.Sponsor(row, 4);
            Check.True(!ledger.ReplaceTutor(row, 1, 4) && !ledger.ReplaceTutor(row, 2, 4) &&
                !ledger.ReplaceTutor(row, 3, 3), "A replacement must be a different person in the current year");
            Check.True(ledger.ReplaceTutor(row, 3, 4) && row.Tutor == 3 && row.Score == 40,
                "A new teacher keeps the entire record");
            ledger = Ledger.Decode(ledger.Encode(), 4);
            Check.True(!ledger.ReplaceTutor(row, 5, 4), "An old-world course cannot be reassigned");
            row = ledger.Current(1);
            Check.True(!ledger.Practice(row, 4, true) && !ledger.Sponsor(row, 4),
                "Changing teachers and reloading do not reset either annual action");
            ledger.Advance(5, actor => actor == 1 ? 10 : -1, id => true, r => 20, null);
            Check.True(row.Active && row.Score == 40, "A temporary missing teacher language suspends credit");
            ledger.Advance(6, actor => actor == 1 ? 10 : 20, id => true, r => 20, null);
            Check.True(row.Score == 60 && ledger.Qualified(20)[1] == row, "Only the valid year is credited");
            ledger.Pause(row);
            Check.True(!ledger.ReplaceTutor(row, 4, 6), "A replacement cannot silently reopen a paused lesson");
        }

        private static void LanguageAdoption()
        {
            var ledger = new Ledger();
            ledger.Begin(1, 10, 2, 20, 1, false, false, out _);
            ledger.Advance(5, id => id * 10, id => true, row => 16, null);
            ledger.Sponsor(ledger.Current(1), 5);
            var fromSave = Ledger.Decode(ledger.Encode(), 5);
            ledger.SyncPrimary(1, 20, 5, id => true);
            fromSave.Advance(5, id => 20, id => true, row => 20, null);
            Check.Equal(ledger.Encode(), fromSave.Encode(), "Opening the actor before the annual stage has the same effect");
            Check.True(ledger.Lessons.Count == 1 && ledger.Current(1) == null && ledger.Find(1, 20) == null,
                "Adopting the studied language frees the student without creating another record");
            var old = ledger.Find(1, 10);
            Check.True(old.FormerNative && old.Score == 100 && old.Native == 20 &&
                ledger.Interpreters(20, 10)[0] == old && ledger.Qualified(20) == null,
                "A former native speaker still interprets in the opposite direction");
            Check.True(ledger.Begin(1, 20, 3, 30, 5, false, false, out _) && !ledger.Sponsor(ledger.Current(1), 5),
                "A new primary language does not reset this year's personal grant");
            string saved = ledger.Encode();
            ledger = Ledger.Decode(saved, 5);
            Check.Equal(saved, ledger.Encode(), "Stored old native and ongoing courses round-trip together");
            ledger.Advance(7, id => id == 1 ? 20 : 30, id => true, row => 20, null);
            ledger.SyncPrimary(1, 10, 7, id => true);
            var active = ledger.Current(1);
            Check.True(ledger.Lessons.Count == 2 && active.Target == 30 && active.Native == 10 &&
                active.Score == 40 && active.Tutor == 3 && ledger.Find(1, 20).Score == 100,
                "A second assimilation reverses the pair while preserving an unrelated course");
            ledger.Advance(9, id => id == 1 ? -1 : 30, id => true, row => 20, null);
            Check.True(active.Score == 40 && active.LastYear == 9 && ledger.Lessons.Count == 2,
                "Missing primary language is distinct from death and earns no progress");
            ledger.Advance(10, id => id == 1 ? 40 : 30, id => true, row => 20, null);
            ledger.Advance(10, id => id == 1 ? 40 : 30, id => true, row => 20, null);
            Check.True(active.Score == 60 && ledger.Qualified(30)[1] == active && ledger.Qualified(20)[1].Score == 100,
                "One graduate can qualify for two languages without double yearly growth");
            ledger.Advance(11, id => 0, id => true, row => 20, null);
            Check.True(ledger.Lessons.Count == 0 && ledger.Qualified(20) == null && ledger.Qualified(30) == null,
                "Death removes both secondary-language index entries");

            ledger.Begin(1, 10, 2, 20, 12, false, false, out _);
            ledger.Sponsor(ledger.Current(1), 12);
            ledger.Advance(12, id => 20, id => id != 10, row => 0, null);
            ledger = Ledger.Decode(ledger.Encode(), 12);
            ledger.Advance(12, id => 20, id => id != 10, row => 0, null);
            Check.True(ledger.Begin(1, 20, 3, 30, 12, false, false, out _) && !ledger.CanSponsor(ledger.Current(1), 12),
                "Losing the last speaker of an old language does not reopen this year's grant");
            ledger.Advance(13, id => id == 1 ? 20 : 30, id => id != 10, row => 10, null);
            Check.True(ledger.Lessons.Count == 1 && ledger.CanSponsor(ledger.Current(1), 13),
                "The expired receipt no longer occupies a place next year");
        }

        private static void RepeatedMigration()
        {
            // The first or the last course in the save may be the one
            // becoming primary. Both orders must retain the same skills.
            foreach (bool reverse in new[] { false, true })
            {
                var ledger = new Ledger();
                ledger.Begin(1, 10, 2, reverse ? 30 : 20, 1, false, false, out _);
                ledger.Advance(2, id => id == 1 ? 10 : reverse ? 30 : 20, id => true, r => 100, null);
                ledger.Begin(1, 10, 3, reverse ? 20 : 30, 2, false, false, out _);
                ledger.Advance(3, id => id == 1 ? 10 : reverse ? 20 : 30, id => true, r => 100, null);
                ledger.Advance(4, id => 20, id => true, r => 0, null);
                ledger = Ledger.Decode(ledger.Encode(), 4);
                ledger.SyncPrimary(1, 30, 4, id => true);
                Check.True(ledger.Lessons.Count == 2 && ledger.Find(1, 10).FormerNative &&
                    ledger.Find(1, 20).Score == 100 && ledger.Find(1, 30) == null,
                    "Adopting a second learned language retains the first and uses one spare seat");
                ledger = Ledger.Decode(ledger.Encode(), 4);
                ledger.Advance(5, id => 40, id => true, r => 0, null);
                Check.True(ledger.Lessons.Count == 2 && ledger.Find(1, 10) == null &&
                    ledger.Find(1, 20)?.Score == 100 && ledger.Find(1, 30)?.Score == 100,
                    "On moving to a third language both trained skills take precedence over the temporary old native");
                ledger.SyncPrimary(1, 50, 5, id => true);
                Check.True(ledger.Interpreters(50, 20)?.Count == 1 && ledger.Interpreters(50, 30)?.Count == 1,
                    "Repeated moves do not manufacture languages or erase trained skills");
            }
        }

        private static void PrimaryLanguageIndex()
        {
            var ledger = new Ledger();
            ledger.Begin(1, 10, 2, 20, 8, false, false, out _);
            Check.True(!ledger.NeedsPrimarySync(1, 0) && !ledger.NeedsPrimarySync(1, 10) &&
                !ledger.NeedsPrimarySync(2, 30) && ledger.NeedsPrimarySync(1, 30),
                "Ignore temporarily empty, unchanged and untracked assignments");
            ledger.Practice(ledger.Current(1), 8, true);
            ledger.Sponsor(ledger.Current(1), 8);
            ledger.SyncPrimary(1, 30, 8, id => true);
            string saved = ledger.Encode();
            ledger.SyncPrimary(1, 30, 8, id => throw new InvalidOperationException("Unexpected second update"));
            Check.True(saved == ledger.Encode() && !ledger.NeedsPrimarySync(1, 30) &&
                ledger.Current(1).Score == 20 && !ledger.Sponsor(ledger.Current(1), 8),
                "A repeated assignment preserves progress and the personal grant");
            ledger.Pause(ledger.Current(1));
            ledger = Ledger.Decode(ledger.Encode(), 8);
            Check.True(ledger.NeedsPrimarySync(1, 20) && !ledger.NeedsPrimarySync(1, 30),
                "The index includes paused pupils after a reload");
            ledger.SyncPrimary(1, 20, 8, id => true);
            Check.True(!ledger.NeedsPrimarySync(1, 20) && ledger.NeedsPrimarySync(1, 40) &&
                ledger.Interpreters(20, 30)?[0].Student == 1,
                "A former native is immediately available to interpret");
            ledger.Advance(9, id => 0, id => true, row => 10, null);
            ledger.Begin(3, 30, 4, 40, 9, true, false, out _);
            Check.True(!ledger.NeedsPrimarySync(1, 40) && ledger.NeedsPrimarySync(3, 10) &&
                ledger.NeedsPrimarySync(4, 10), "Death removes the old pupil and both new partners are tracked");

            var mixed = Ledger.Decode("-1\n1|10|20|0|60|8|-1|8|0\n1|20|10|0|90|8|-1|-1|0\n5|50|60|0|95|8|-1|-1|0", 8);
            Check.True(mixed.NeedsPrimarySync(1, 10) && mixed.NeedsPrimarySync(1, 20),
                "Inconsistent older records trigger a repair regardless of their order");
            var last = mixed.Lessons[2];
            mixed.SyncPrimary(1, 20, 8, id => true);
            Check.True(mixed.Lessons.Count == 2 && mixed.Lessons[1] == last && !mixed.NeedsPrimarySync(1, 20) &&
                mixed.Find(1, 10).SponsorYear == 8 && mixed.Interpreters(20, 10).Count == 1,
                "A merge updates lookup and grant even when the last record did not move");
            mixed.SyncPrimary(1, 40, 8, id => true);
            Check.True(mixed.Lessons.Count == 2 && mixed.Lessons[1] == last && !mixed.NeedsPrimarySync(1, 40) &&
                mixed.NeedsPrimarySync(1, 20), "Same-length in-place migration refreshes the recorded primary");

            var shared = Ledger.Decode("-1\n1|10|20|0|80|8|-1|-1|0\n2|10|20|0|60|8|-1|-1|0\n1|10|30|0|90|8|-1|-1|0", 8);
            shared.SyncPrimary(1, 40, 8, id => true);
            Check.True(shared.Interpreters(10, 20)?.Count == 1 && shared.Interpreters(10, 20)[0].Student == 2 &&
                shared.Interpreters(10, 30) == null && shared.Interpreters(40, 20)?.Count == 1 &&
                shared.Interpreters(40, 30)?.Count == 1 && shared.Qualified(20)?.Count == 2,
                "Moving a polyglot updates both credentials without removing the other interpreter");
            bool interrupted = false;
            try { shared.SyncPrimary(2, 20, 8, id => throw new InvalidOperationException()); }
            catch (InvalidOperationException) { interrupted = true; }
            Check.True(interrupted && shared.NeedsPrimarySync(2, 20) && shared.Interpreters(10, 20)?.Count == 1 &&
                shared.Qualified(20)?.Count == 2, "An interrupted lookup leaves the credential available for retry");
            shared.SyncPrimary(2, 20, 8, id => false);
            Check.True(!shared.NeedsPrimarySync(2, 40) && shared.Interpreters(10, 20) == null &&
                shared.Qualified(20)?.Count == 1 && shared.Qualified(20)[1] == shared.Find(1, 20),
                "Losing the last course removes the student and the empty language pair");
        }

        private static void CivicRecruitment()
        {
            var ledger = new Ledger();
            ledger.Begin(1, 10, 2, 20, 9, false, false, out _);
            Check.True(!ledger.AvailableForExchange(1) && !ledger.AvailableForExchange(2),
                "Automatic teaching respects both people in a player-appointed pair");
            Check.True(!ledger.Begin(2, 20, 3, 30, 10, true, true, out _) &&
                !ledger.Begin(3, 30, 2, 20, 10, true, true, out _) && ledger.Current(1).Tutor == 2,
                "A manual teacher cannot be enrolled as either side of a civic exchange");
            ledger.Pause(ledger.Current(1));
            Check.True(!ledger.AvailableForExchange(1) && ledger.AvailableForExchange(2),
                "A released tutor can volunteer but a paused pupil stays on the register");
            Check.True(!ledger.Begin(2, 20, 3, 20, 10, true, true, out _) &&
                ledger.Begin(2, 20, 3, 30, 10, true, true, out _),
                "A failed local match leaves room for an exchange between towns");
            ledger = Ledger.Decode(ledger.Encode(), 10);
            Check.True(ledger.Current(2).Local && ledger.Current(3).Local && ledger.LastExchangeYear == 10 &&
                !ledger.Begin(4, 40, 5, 50, 10, true, true, out _),
                "Both civic routes share one annual pair after reload");
            Check.True(ledger.Begin(4, 40, 5, 50, 11, true, true, out _) &&
                !ledger.Begin(2, 20, 3, 30, 12, true, true, out _) && ledger.Lessons.Count == 5,
                "A fresh pair can meet next year without duplicating previous names");
            Check.Equal(2, Ledger.Rate(10, 10, 1, 3, true, 0) - Ledger.Rate(10, 10, 1, 3, false, 0),
                "Only people living in the same town receive the local teaching bonus");
        }

        private static void EnrollmentLimits()
        {
            var ledger = new Ledger();
            string message;
            ledger.Begin(1, 10, 2, 20, 1, true, true, out message);
            ledger = Ledger.Decode(ledger.Encode(), 1);
            Check.True(!ledger.Begin(3, 10, 4, 20, 1, true, true, out message), "At most one local pair per year");
            for (int i = 2; i <= Ledger.LocalLimit / 2; ++i)
                ledger.Begin(i * 2 - 1, 10, i * 2, 20, i, true, true, out message);
            Check.True(ledger.Lessons.Count == Ledger.LocalLimit && !ledger.HasLocalPlaces(), "Local exchanges remain bounded");
            Check.True(ledger.Begin(1001, 10, 1002, 20, 100, false, false, out message), "Manual places are reserved");
            for (int i = ledger.Lessons.Count; i < Ledger.Capacity - 1; ++i)
                ledger.Begin(2000 + i, 10, 1002, 20, 100, false, false, out message);
            Check.True(!ledger.Begin(5001, 10, 5002, 20, 100, true, false, out message), "Last seat cannot fit a pair");
            Check.True(ledger.Begin(5001, 10, 5002, 20, 100, false, false, out message), "Last seat fits one person");
            Check.Equal(Ledger.Capacity, Ledger.Decode(ledger.Encode(), 100).Lessons.Count, "Full ledger round-trips");
            ledger.Advance(100, actor => actor <= Ledger.LocalLimit && actor % 2 == 0 ? 10 : 20,
                id => true, row => 0, null);
            Check.True(ledger.Lessons.Count == Ledger.Capacity && ledger.Qualified(10).Count +
                ledger.Qualified(20).Count == Ledger.Capacity, "Mass assimilation reuses existing places even at full capacity");
            var reloaded = Ledger.Decode(ledger.Encode(), 100);
            Check.True(!reloaded.HasLocalPlaces() && reloaded.Lessons[0].Local && reloaded.Lessons[0].FormerNative,
                "Former native speakers retain the local recruitment limit when reloaded");
        }

        private static void SaveSafety()
        {
            var ledger = Ledger.Decode("999\n1|10|20|2|0|999|0|0|0\nnot a number\n1|10|20|2|105|3|0|0|0\n" +
                "1|10|20|2|62|3|0|0|0\n1|10|20|2|62|3|0|0|0\n1|10|30|3|11|3|0|0|0", 8);
            Check.True(ledger.LastExchangeYear == -1 && ledger.Lessons.Count == 2 &&
                ledger.Current(1).Score == 62 && !ledger.Find(1, 30).Active,
                "Corrupt, duplicate and future records cannot poison the remaining world data");
            Check.Equal(0, Ledger.Decode(null, 1).Lessons.Count, "Existing saves need no migration");
            Check.Equal(0, Ledger.Decode(new string('x', 70000), 1).Lessons.Count, "Reject oversized payloads");
            string message;
            var large = new Ledger();
            large.Begin(long.MaxValue, long.MaxValue - 1, long.MaxValue - 2, long.MaxValue - 3, 1, false, false, out message);
            Check.Equal(large.Encode(), Ledger.Decode(large.Encode(), 1).Encode(), "Actor and language ids use 64 bits");
        }
    }
}
#endif
