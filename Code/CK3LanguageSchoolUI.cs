using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using Ui = CK3TabletopMod.CK3FolioUI;
using Native = CK3TabletopMod.CK3DeJureNativeWindow;
using Theme = CK3TabletopMod.CK3WanguoTheme;
using Ledger = CK3TabletopMod.CK3LanguageSchoolLedger;
using Lesson = CK3TabletopMod.CK3LanguageSchoolLedger.Lesson;

namespace CK3TabletopMod
{
    internal static partial class CK3LanguageSchool
    {
        // Transient selection only. Never retain a WorldBox actor across a load.
        private static long sourceId, studentId, targetId, tutorId;
        private static int topic, registerPage;
        private const int PageSize = 4;

        private static void ResetView()
        {
            sourceId = studentId = targetId = tutorId = 0;
            topic = registerPage = 0;
        }

        internal static bool SelectLearner(Actor actor)
        {
            if (!Ready() || !Speaker(actor)) return false;
            EnsureLoaded();
            if (sourceId != actor.language.id) ResetView();
            sourceId = actor.language.id;
            studentId = actor.id;
            Follow(school.Current(actor.id));
            return true;
        }

        private static void Follow(Lesson row)
        {
            if (row == null) return;
            studentId = row.Student;
            targetId = row.Target;
            tutorId = row.Tutor;
        }

        private static Actor ForLanguage(Language language, long preferred, int direction)
        {
            if (!Living(language)) return null;
            Actor current = FindSpeaker(preferred);
            if (current != null && current.language == language && direction == 0) return current;
            // Offer known pupils and rulers first, while keeping every adult reachable.
            if (direction == 0)
            {
                if (language.kingdoms != null)
                {
                    for (int i = 0; i < language.kingdoms.Count; ++i)
                    {
                        Kingdom k = language.kingdoms[i];
                        if (k != null && k.isAlive() && k.hasKing() && Speaker(k.king) && k.king.language == language)
                            return k.king;
                    }
                }
                direction = 1;
            }
            if (language.units == null || language.units.Count == 0) return null;
            int count = language.units.Count;
            int index = direction > 0 ? -1 : 0;
            for (int i = 0; preferred > 0 && i < count; ++i)
            {
                Actor candidate = language.units[i];
                if (candidate != null && candidate.id == preferred) { index = i; break; }
            }
            for (int i = 0; i < count; ++i)
            {
                index = (index + direction + count) % count;
                Actor person = language.units[index];
                if (Speaker(person) && person.language == language) return person;
            }
            return null;
        }

        private static Language ForeignLanguage(long native, int direction)
        {
            List<Language> list = World.world.languages.list;
            if (list == null) return null;
            int start = -1;
            for (int i = 0; i < list.Count; ++i)
                if (Living(list[i]) && list[i].id == targetId) { start = i; break; }
            if (start >= 0 && direction == 0 && targetId != native) return list[start];
            // Default to a living language with speakers. An extinct language is
            // never a valid target, but we can still read one with no adults.
            if (direction == 0) direction = 1;
            Language fallback = null;
            for (int i = 0; i < list.Count; ++i)
            {
                start = (start + direction + list.Count) % list.Count;
                Language language = list[start];
                if (!Living(language) || language.id == native) continue;
                if (language.units != null && language.units.Count > 0) return language;
                if (fallback == null) fallback = language;
            }
            return fallback;
        }

        private static void StepTarget(int direction, UnityAction refresh)
        {
            if (!Ready()) return;
            Language next = ForeignLanguage(sourceId, direction);
            if (next != null && next.id != targetId)
            {
                targetId = next.id;
                tutorId = 0;
                refresh();
            }
            else Ui.Toast("目前没有其他可选语言。");
        }

        private static void StepPerson(long languageId, bool learner, int direction, UnityAction refresh)
        {
            if (!Ready()) return;
            long previous = learner ? studentId : tutorId;
            Actor next = ForLanguage(FindLanguage(languageId), previous, direction);
            if (next == null || next.id == previous) { Ui.Toast("暂无其他成年使用者。"); return; }
            if (learner) SelectLearner(next);
            else tutorId = next.id;
            refresh();
        }

        internal static void Build(Transform parent, Language language, WanguoLanguageRecord rec, UnityAction refresh)
        {
            if (parent == null || refresh == null) return;
            if (!Ready() || !Living(language) || rec == null)
            {
                Ui.Body(parent, "请在世界就绪后开启制度系统，查看译馆。");
                return;
            }
            EnsureLoaded();
            if (sourceId != language.id)
            {
                ResetView();
                sourceId = language.id;
            }
            Actor student = ForLanguage(language, studentId, 0);
            if (student != null && student.id != studentId) SelectLearner(student);
            Language target = ForeignLanguage(language.id, 0);
            WanguoLanguageRecord other = target != null ? CK3WanguoMetaSystem.GetOrCreateLanguage(target) : null;
            Readings(parent, rec, target, other, refresh);
            if (target == null || other == null)
            {
                Ui.Body(parent, "世界中尚无第二种语言。另一种语言出现后，可在这里为两地居民安排互教。");
                return;
            }
            targetId = target.id;
            Lesson row = student != null ? school.Find(student.id, target.id) : null;
            Actor tutor = row != null && row.Active ? FindSpeaker(row.Tutor) : ForLanguage(target, tutorId, 0);
            if (tutor != null && tutor.language != target) tutor = null;
            tutorId = tutor != null ? tutor.id : 0;
            PairPanel(parent, student, tutor, row, target, other, refresh);
            Register(parent, language, refresh);
        }

        // Three colour-coded word tiles, same semantic colours in each reading.
        // The script atlas handles vertical Mongolian and contextual Arabic forms.
        private static void Reading(Transform parent, WanguoLanguageRecord rec, string prefix)
        {
            int style = rec.NamingStyle;
            CK3LanguageExamples.Phrase phrase = CK3LanguageExamples.Get(style, topic);
            CK3LanguageExamples.Grammar model = CK3LanguageExamples.Model(style);
            Ui.Body(parent, prefix + "  " + Ui.Short(rec.Name) + "   ·   " + model.Model + "示例  " + model.Order,
                Ui.Language, 9).fontStyle = FontStyle.Bold;
            RectTransform line = Native.CreateHRow(parent, 3f);
            for (int column = 0; column < 3; ++column)
            {
                int i = style == 3 ? 2 - column : column;
                char role = phrase.Order[i];
                string label = role == 'S' ? "主语" : role == 'V' ? "动词" : "宾语";
                Color ink = role == 'S' ? Ui.Language : role == 'V' ? Ui.Script : Ui.Culture;
                RectTransform tile = Native.CreateVCol(line, 1f, true);
                var width = tile.GetComponent<UnityEngine.UI.LayoutElement>();
                width.minWidth = width.preferredWidth = 0;
                var background = tile.gameObject.AddComponent<UnityEngine.UI.Image>();
                background.raycastTarget = false;
                background.color = Color.Lerp(Theme.ColBgDeep, ink, 0.09f);
                tile.GetComponent<UnityEngine.UI.VerticalLayoutGroup>().padding = new RectOffset(2, 2, 3, 3);
                Ui.Body(tile, role + "  " + label + "  ·  " + phrase.Glosses[i], ink).alignment = TextAnchor.MiddleCenter;
                CK3ScriptWorkshop.Inscription(tile, style, topic, i, ink, style == 5 ? 52f : 20f);
                Ui.Body(tile, phrase.Readings[i], Theme.ColFg).alignment = TextAnchor.MiddleCenter;
            }
            Ui.Body(parent, model.Rule, Theme.ColMuted);
        }

        private static void Readings(Transform parent, WanguoLanguageRecord rec, Language target,
            WanguoLanguageRecord other, UnityAction refresh)
        {
            RectTransform box = Ui.Panel(parent, Ui.Language, "同句对读   /   " + CK3LanguageExamples.Get(0, topic).Translation);
            RectTransform examples = Native.CreateHRow(box, 3f);
            for (int i = 0; i < CK3LanguageExamples.TopicCount; ++i)
            {
                int index = i;
                Ui.Choice(examples, CK3LanguageExamples.Get(0, i).Translation, Ui.Language,
                    () => { topic = index; refresh(); }, topic == i);
            }
            Reading(box, rec, "母语");
            if (target == null || other == null) return;
            RectTransform pick = Native.CreateHRow(box, 4f);
            Ui.Choice(pick, "上一种外语", Ui.Language, () => StepTarget(-1, refresh));
            Ui.Choice(pick, "下一种外语", Ui.Language, () => StepTarget(1, refresh));
            Reading(box, other, "外语");
            int spoken = BestBetween(FindLanguage(rec.LanguageId), target);
            string relation;
            int written = CK3WanguoMetaSystem.GetBaseLanguageComprehension(FindLanguage(rec.LanguageId), target, out relation);
            Ui.Body(box, "书面互懂 " + written + "%  ·  " + (spoken > 0 ? "最佳口译 " + spoken + "%" : "尚无通事") +
                "  ·  改用同文不改变口语熟练度。", Ui.Language);
        }

        private static void PersonCard(Transform column, Actor person, bool learner, bool locked, UnityAction refresh)
        {
            string title = learner ? "学员" : "先生";
            if (person == null)
            {
                Ui.Body(column, title + "空缺", Theme.ColMuted);
                return;
            }
            long language = person.language.id;
            RectTransform row = Native.CreateHRow(column, 4f);
            CK3MetaWideWindowPatches.CreateNativeActorPortraitBox(row, person, null, person.id, 26f);
            RectTransform details = Native.CreateVCol(row, 1f, true);
            Ui.Body(details, title + "  " + Ui.Short(person.getName(), 10), Ui.Language);
            Ui.Body(details, (learner ? "智识 " + person.intelligence : "外交 " + person.diplomacy) +
                "  ·  " + (person.kingdom != null ? Ui.Short(person.kingdom.name, 7) : "旅人"), Theme.ColMuted);
            if (locked) return;
            RectTransform nav = Native.CreateHRow(column, 3f);
            Ui.Choice(nav, "上一位", Ui.Language, () => StepPerson(language, learner, -1, refresh));
            Ui.Choice(nav, "下一位", Ui.Language, () => StepPerson(language, learner, 1, refresh));
        }

        private static void PairPanel(Transform parent, Actor student, Actor tutor, Lesson row, Language target,
            WanguoLanguageRecord other, UnityAction refresh)
        {
            bool studying = row != null && row.Active;
            int score = row == null ? 0 : row.Score;
            RectTransform box = Ui.Panel(parent, Ui.Language, "师承   /   " + Ui.Short(target.name),
                "两人保留母语，每人同时修一门外语。同城居民有机会自发互教。");
            RectTransform left, right;
            CK3MetaWideWindowPatches.CreateTwoColRow(box, 6f, out left, out right);
            PersonCard(left, student, true, false, refresh);
            PersonCard(right, tutor, false, studying, refresh);
            if (student == null) { Ui.Body(box, "母语尚无成年使用者。", Theme.ColWarn); return; }
            Lesson active = school.Current(student.id);
            if (active != null && active != row)
            {
                Language current = FindLanguage(active.Target);
                Ui.Choice(box, "回到在读课程  ·  " + Ui.Short(current != null ? current.name : null) +
                    "  " + active.Score + "%", Ui.Language, () => { Follow(active); refresh(); });
                Ui.Body(box, "如要改学其他语言，请先暂停在读课程。", Theme.ColMuted);
                return;
            }
            if (row != null)
            {
                string state = score == 100 ? "结业" : studying ? row.Local ? "民间互教" : "在读" : "已停课";
                Ui.Body(box, state + "   ·   " + Ledger.Rank(score) + " " + score + "%", Ui.Language);
                Native.CreateProgressBar(box, score / 100f, score >= Ledger.InterpreterLevel ? Ui.Culture : Ui.Language);
            }
            if (studying)
            {
                Ui.Choice(box, "暂停本人的课程  ·  保留进度", Theme.ColWarn, () =>
                {
                    if (school.Find(row.Student, row.Target) == row) school.Pause(row);
                    refresh();
                });
            }
            if (score == 100) { Ui.Body(box, "已可担任两语通事。选择其他外语即可继续修习。", Ui.Culture); return; }
            if (tutor == null)
            {
                Ui.Body(box, studying ? "先生已离任，请暂停课程后另择先生。" : "这种语言暂无成年先生。", Theme.ColWarn);
                return;
            }
            int pace = Rate(student, tutor);
            if (pace > 0)
            {
                int editions = CK3ScriptWorkshop.PublishedCount(target.id);
                Ui.Body(box, "进度 +" + pace + " / 年  ·  约 " + ((100 - score + pace - 1) / pace) +
                    " 年结业  ·  外语刊本 +" + editions + " / 年", Ui.Language);
                Ui.Body(box, "学员智识、先生外交、相近语序、同城授课和外语刊本都会加快学习。", Theme.ColMuted);
            }
            if (!studying)
            {
                bool mutual = school.Current(tutor.id) == null;
                Lesson reverse = school.Find(tutor.id, student.language.id);
                mutual &= reverse == null || reverse.Score < 100;
                RectTransform options = Native.CreateHRow(box, 4f);
                long sid = student.id;
                long tid = tutor.id;
                long from = student.language.id;
                long to = target.id;
                Ui.Choice(options, row == null ? "拜师习语" : "继续修习", Ui.Language,
                    () => Begin(sid, from, tid, to, false, refresh), true);
                Ui.Choice(options, mutual ? "结伴互教  ·  双向" : "先生已有课业或已精通", Ui.Culture,
                    () => Begin(sid, from, tid, to, true, refresh), false, mutual);
            }
            else Exercise(box, row, other.NamingStyle, refresh);
        }

        private static void Begin(long student, long native, long tutor, long target, bool mutual, UnityAction refresh)
        {
            if (!Ready()) return;
            EnsureLoaded();
            if (NativeOf(student) != native || NativeOf(tutor) != target)
                Ui.Toast("师生已离任或改换母语，请重新选择。");
            else
            {
                string result;
                school.Begin(student, native, tutor, target, Date.getCurrentYear(), mutual, false, out result);
                Ui.Toast(result);
            }
            refresh();
        }

        private static void Exercise(Transform parent, Lesson row, int style, UnityAction refresh)
        {
            int year = Date.getCurrentYear();
            int subject = (int)((row.Target % 3 + year) % 3);
            int word = (int)((row.Student % 3 + year / 3) % 3);
            var example = CK3LanguageExamples.Get(style, subject);
            char answer = example.Order[word];
            string role = answer == 'S' ? "主语" : answer == 'V' ? "动词" : "宾语";
            string hint = "「" + example.Readings[word] + "」是" + role + "，意为“" + example.Glosses[word] + "”。";
            if (row.PracticeYear >= year)
            {
                Ui.Body(parent, "本年已答  ·  " + hint, Theme.ColMuted);
                return;
            }
            Ui.Body(parent, "第 " + year + " 年口试  ·  本课每年一次，答对 +" + Ledger.PracticeGain, Ui.Script);
            Ui.Body(parent, example.Roman + "   /   「" + example.Readings[word] + "」在句中是什么？");
            RectTransform choices = Native.CreateHRow(parent, 3f);
            for (int i = 0; i < 3; ++i)
            {
                bool correct = "SVO"[i] == answer;
                Ui.Choice(choices, i == 0 ? "主语" : i == 1 ? "动词" : "宾语", Ui.Script, () =>
                {
                    if (!Ready()) return;
                    int before = row.Score;
                    if (school.Find(row.Student, row.Target) != row || year != Date.getCurrentYear() ||
                        NativeOf(row.Student) != row.Native || NativeOf(row.Tutor) != row.Target ||
                        !school.Practice(row, year, correct))
                        Ui.Toast("课业已经更新，请重新查看。");
                    else
                    {
                        RecordMilestone(row, before);
                        Ui.Toast((correct ? "答对了。" : "再想一想。") + hint);
                    }
                    refresh();
                });
            }
        }

        private static void Register(Transform parent, Language language, UnityAction refresh)
        {
            var rows = new List<Lesson>();
            for (int i = 0; i < school.Lessons.Count; ++i)
            {
                Lesson row = school.Lessons[i];
                if (row.Native == language.id && NativeOf(row.Student) == language.id && FindLanguage(row.Target) != null)
                    rows.Add(row);
            }
            RectTransform panel = Ui.Panel(parent, Ui.Language, "同乡名册   /   " + rows.Count + " 门课",
                "60% 可任通事，100% 精通。两国公用语不同且一方拥有相应通事时，外交好感 +3 或 +6，取最高值。");
            if (rows.Count == 0) return;
            int pages = (rows.Count + PageSize - 1) / PageSize;
            registerPage = Math.Min(registerPage, pages - 1);
            for (int i = registerPage * PageSize; i < Math.Min((registerPage + 1) * PageSize, rows.Count); ++i)
            {
                Lesson row = rows[i];
                Actor actor = FindSpeaker(row.Student);
                Language target = FindLanguage(row.Target);
                string status = row.Score == 100 ? "精通" : !row.Active ? "停课" : row.Local ? "民间" : "在读";
                string label = Ui.Short(actor.getName(), 9) + "    /    " + Ui.Short(target.name, 9) +
                    "    ·    " + status + "   " + row.Score + "%";
                Ui.Choice(panel, label, Ui.Language, () => { Follow(row); refresh(); },
                    row.Student == studentId && row.Target == targetId);
            }
            if (pages <= 1) return;
            RectTransform nav = Native.CreateHRow(panel, 3f);
            Ui.Choice(nav, "上一页", Ui.Language, () => { --registerPage; refresh(); }, false, registerPage > 0);
            Ui.Choice(nav, "下一页  " + (registerPage + 1) + "/" + pages, Ui.Language,
                () => { ++registerPage; refresh(); }, false, registerPage < pages - 1);
        }
    }
}
