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
        private static int topic, registerPage, generation;
        private static bool studyFirst;
        private static string rosterQuery;
        private const int PageSize = 4;

        private static void ResetView()
        {
            ++generation;
            sourceId = studentId = targetId = tutorId = 0;
            topic = registerPage = 0;
            rosterQuery = string.Empty;
            studyFirst = false;
        }

        // A person window opens directly on the selected student's course.
        // The language window starts with the parallel readings instead.
        internal static bool SelectLearner(Actor actor)
        {
            if (!ChooseLearner(actor)) return false;
            studyFirst = true;
            return true;
        }

        private static bool ChooseLearner(Actor actor)
        {
            if (!Ready() || actor == null || FindSpeaker(actor.id) != actor) return false;
            EnsureLoaded();
            if (sourceId != actor.language.id) ResetView();
            sourceId = actor.language.id;
            studentId = actor.id;
            ++generation;
            Follow(PreferredCourse(actor, out _));
            return true;
        }

        private static void Follow(Lesson row)
        {
            if (row == null) return;
            studentId = row.Student;
            targetId = row.Target;
            tutorId = row.Tutor;
        }

        // WorldBox windows are pooled. An old listener must not enroll the same
        // numeric IDs in a later world, interrupt a new teacher or answer twice.
        private sealed class Session
        {
            private readonly int issue = ++generation;
            private readonly int year = Date.getCurrentYear();
            private readonly bool lord = CK3LordPlaySystem.IsActive;
            private readonly Kingdom realm = CK3LordPlaySystem.GetPlayerKingdom();
            private readonly long player = CK3LordPlaySystem.PlayerActorId;
            private readonly Actor ruler;
            private readonly long rulerId;
            private readonly Language source;
            private readonly Transform page;
            private readonly Actor student;
            private readonly long personId;
            private readonly UnityAction refresh;
            private readonly Lesson current;
            private readonly long teacher;
            private readonly int score;

            internal Session(Transform page, Language source, Actor student, UnityAction refresh)
            {
                this.page = page;
                this.source = source;
                this.student = student;
                this.refresh = refresh;
                ruler = CK3CourtAuthority.Ruler(realm);
                rulerId = ruler == null ? 0 : ruler.id;
                if (student == null) return;
                personId = student.id;
                current = school.Current(personId);
                if (current == null) return;
                teacher = current.Tutor;
                score = current.Score;
            }

            internal UnityAction Bind(UnityAction action, bool edit = false, bool returnToTop = false)
            {
                return () =>
                {
                    if (issue != generation || page == null || !page.gameObject.activeInHierarchy ||
                        !ScrollWindow.isCurrentWindow("language") || !Ready() || !ReferenceEquals(loaded, World.world.map_stats) ||
                        SelectedMetas.selected_language != source || FindLanguage(source.id) != source) return;
                    if (edit && (year != Date.getCurrentYear() || lord != CK3LordPlaySystem.IsActive ||
                        (lord && (realm != CK3LordPlaySystem.GetPlayerKingdom() || player != CK3LordPlaySystem.PlayerActorId ||
                            ruler != CK3CourtAuthority.Ruler(realm) || (ruler != null && ruler.id != rulerId))) || !CanDirect(student) ||
                        student.id != personId || student.language != source || school.Current(personId) != current ||
                        (current != null && (current.Tutor != teacher || current.Score != score))))
                        Ui.Toast("学员、课业或领主已有变动，请核对后再操作。");
                    else
                        action();
                    // Viewing the other seat opens its native language in this
                    // pooled window. Never redraw the old language over it.
                    if (SelectedMetas.selected_language != source) return;
                    refresh();
                    // The outer window preserves scroll position on refresh.
                    // A link from the exam needs to reveal the readings above it.
                    if (returnToTop && ScrollWindow.isCurrentWindow("language"))
                        ScrollWindow.getCurrentWindow()?.resetScroll();
                };
            }
        }

        private static Actor LocalSpeaker(Language language)
        {
            Kingdom realm = CK3LordPlaySystem.GetPlayerKingdom();
            if (realm == null || !Living(language)) return null;
            if (Speaker(realm.king) && realm.king.language == language && CanDirect(realm.king)) return realm.king;
            if (language.units != null)
            {
                for (int i = 0; i < language.units.Count; ++i)
                {
                    Actor person = language.units[i];
                    if (person != null && person.kingdom == realm && person.language == language && CanDirect(person))
                        return person;
                }
            }
            return null;
        }

        private static Actor ForLanguage(Language language, long preferred, int direction, bool learner = false)
        {
            if (!Living(language)) return null;
            Actor current = preferred > 0 ? FindSpeaker(preferred) : null;
            if (current != null && current.language == language && direction == 0) return current;
            // Offer known pupils and rulers first, while keeping every adult reachable.
            if (direction == 0)
            {
                if (learner && CK3LordPlaySystem.IsActive)
                {
                    Actor home = LocalSpeaker(language);
                    if (home != null) return home;
                }
                if (language.kingdoms != null)
                {
                    for (int i = 0; i < language.kingdoms.Count; ++i)
                    {
                        Kingdom k = language.kingdoms[i];
                        if (k != null && k.isAlive() && k.hasKing() && Speaker(k.king) && k.king.language == language &&
                            FindSpeaker(k.king.id) == k.king)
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
                if (Speaker(person) && person.language == language && FindSpeaker(person.id) == person) return person;
            }
            return null;
        }

        // Resolve one candidate only on a manual search. A query for a name,
        // town or realm includes people who are busy, so a particular student
        // remains reachable. The quick selectors look for a free seat instead.
        private static void SearchPeople(Language source, Language target, bool learner, string query = null)
        {
            if (FindLanguage(sourceId) != source || FindLanguage(targetId) != target) return;
            bool availableOnly = query == null;
            if (!availableOnly)
            {
                rosterQuery = query.Trim();
                if (rosterQuery.Length == 0) { Ui.Toast("请输入姓名、居城或国名。"); return; }
            }
            Language spoken = learner ? source : target;
            long wanted = learner ? target.id : source.id;
            long current = learner ? studentId : tutorId;
            // Index the bounded register once, not once per resident.
            var unavailable = new HashSet<long>();
            var existing = new HashSet<long>();
            if (availableOnly)
            {
                for (int i = 0; i < school.Lessons.Count; ++i)
                {
                    Lesson lesson = school.Lessons[i];
                    if (lesson.Target == wanted)
                    {
                        existing.Add(lesson.Student);
                        if (lesson.Score == 100) unavailable.Add(lesson.Student);
                    }
                    if (lesson.Active && (learner || lesson.Tutor != studentId || lesson.Target != wanted))
                        unavailable.Add(lesson.Student);
                }
            }
            int places = Ledger.Capacity - school.Lessons.Count;
            if (!learner && school.Find(studentId, targetId) == null) --places;
            Kingdom home = CK3LordPlaySystem.IsActive ? CK3LordPlaySystem.GetPlayerKingdom() : null;
            bool pastCurrent = current <= 0;
            Actor wrap = null, found = null, single = null;
            int count = spoken.units?.Count ?? 0;
            for (int i = 0; i < count; ++i)
            {
                Actor actor = spoken.units[i];
                if (actor == null) continue;
                if (actor.id == current) { pastCurrent = true; continue; }
                if (actor.language != spoken || !Speaker(actor)) continue;
                if (availableOnly)
                {
                    if (home != null && actor.kingdom != home) continue;
                    bool free = !unavailable.Contains(actor.id) && (places > 0 || places == 0 && existing.Contains(actor.id));
                    if (!free && (learner || single != null)) continue;
                    if (!CanDirect(actor)) continue;
                    if (!free) { single = actor; continue; }
                }
                else if ((!Matches(actor.getName()) && !Matches(actor.kingdom?.name) && !Matches(Residence(actor)?.name)) ||
                    FindSpeaker(actor.id) != actor) continue;
                if (pastCurrent) { found = actor; break; }
                if (wrap == null) wrap = actor;
            }
            found = found ?? wrap;
            if (found == null)
            {
                if (!availableOnly) Ui.Toast("没有其他匹配的成年使用者。");
                else if (learner) Ui.Toast("没有其他可以修习这门外语的学员。");
                else if (single != null && !CanDirect(FindSpeaker(current)))
                {
                    tutorId = single.id;
                    Ui.Toast("暂无空闲的互教人选，已选一位可单向授课的本国先生。");
                }
                else Ui.Toast("暂无其他可互教的先生，仍可单向拜师。");
                return;
            }
            if (learner)
            {
                // Do not follow PreferredCourse: keep the language pair the
                // player specifically asked to study, including paused courses.
                SyncPrimary(found);
                studentId = found.id;
            }
            else tutorId = found.id;
        }

        private static bool Matches(string value)
        {
            return value != null && value.IndexOf(rosterQuery, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static Language ForeignLanguage(long native, int direction, bool teachersOnly = false)
        {
            List<Language> list = World.world.languages.list;
            if (list == null) return null;
            int start = -1;
            for (int i = 0; i < list.Count; ++i)
                if (Living(list[i]) && list[i].id == targetId) { start = i; break; }
            if (start >= 0 && direction == 0 && targetId != native) return list[start];
            // Default to a living language with speakers. An extinct language is
            // never a valid target, but we can still read one with no adults.
            bool choosingDefault = direction == 0;
            if (choosingDefault) direction = 1;
            Language fallback = null;
            for (int i = 0; i < list.Count; ++i)
            {
                start = (start + direction + list.Count) % list.Count;
                Language language = list[start];
                if (!Living(language) || language.id == native) continue;
                if (!choosingDefault && !teachersOnly) return language;
                if (ForLanguage(language, 0, 0) != null) return language;
                if (!teachersOnly && fallback == null) fallback = language;
            }
            return fallback;
        }

        private static void StepTarget(int direction, bool teachersOnly = false)
        {
            if (!Ready()) return;
            Language next = ForeignLanguage(sourceId, direction, teachersOnly);
            if (next != null && next.id != targetId)
            {
                targetId = next.id;
                tutorId = 0;
            }
            else Ui.Toast(teachersOnly ? "没有其他可拜师的外语。" : "目前没有其他可选语言。");
        }

        private static void StepPerson(long languageId, bool learner, int direction)
        {
            if (!Ready()) return;
            long previous = learner ? studentId : tutorId;
            Actor next = ForLanguage(FindLanguage(languageId), previous, direction);
            if (next == null || next.id == previous) { Ui.Toast("暂无其他成年使用者。"); return; }
            if (learner) ChooseLearner(next);
            else tutorId = next.id;
        }

        internal static void Build(Transform parent, Language language, WanguoLanguageRecord rec, UnityAction refresh)
        {
            if (parent == null || refresh == null) return;
            if (!Ready() || !Living(language) || FindLanguage(language.id) != language ||
                rec == null || rec.LanguageId != language.id)
            {
                Ui.Body(parent, CK3MapReplaySystem.IsReplaying ? "请先退出疆域回放，再查看译馆。" :
                    "请在世界就绪后开启制度系统，查看译馆。");
                return;
            }
            EnsureLoaded();
            if (sourceId != language.id)
            {
                ResetView();
                sourceId = language.id;
            }
            Actor student = ForLanguage(language, studentId, 0, true);
            if (student != null && student.id != studentId) ChooseLearner(student);
            Language target = ForeignLanguage(language.id, 0);
            WanguoLanguageRecord other = target != null ? CK3WanguoMetaSystem.GetOrCreateLanguage(target) : null;
            if (target == null || other == null) studyFirst = false;
            string title = studyFirst ? "母语  " + Ui.Short(language.name, 10) + "    /    外语  " + Ui.Short(target.name, 10)
                : "同句对读   /   " + CK3LanguageExamples.Get(0, topic).Translation +
                    "  《" + CK3ScriptWorkshop.TopicTitle(topic) + "》";
            RectTransform box = Ui.Panel(parent, Ui.Language, title);
            Session view = new Session(box, language, student, refresh);
            if (studyFirst) LanguagePicker(box, view);
            else Readings(box, rec, target, other, view);
            if (target == null || other == null)
            {
                Ui.Body(parent, "世界中尚无第二种语言。另一种语言出现后，可在这里为两地居民安排互教。");
                return;
            }
            targetId = target.id;
            Interpreters(box, language, target, student);
            Lesson row = student != null ? school.Find(student.id, target.id) : null;
            Actor tutor = row != null && row.Active ? FindSpeaker(row.Tutor) : null;
            if (tutor == null || tutor.language != target) tutor = ForLanguage(target, tutorId, 0);
            if (tutor != null) SyncPrimary(tutor);
            tutorId = tutor != null ? tutor.id : 0;
            PairPanel(parent, student, tutor, row, target, other, view);
            Register(parent, language, view);
        }

        // Three colour-coded word tiles, same semantic colours in each reading.
        // The script atlas handles vertical Mongolian and contextual Arabic forms.
        private static void Reading(Transform parent, WanguoLanguageRecord rec, string prefix, bool hasAtlas)
        {
            int style = rec.NamingStyle;
            CK3LanguageExamples.Phrase phrase = CK3LanguageExamples.Get(style, topic);
            CK3LanguageExamples.Grammar model = CK3LanguageExamples.Model(style);
            Ui.Body(parent, prefix + "  " + Ui.Short(rec.Name) + "   ·   " + model.Model + "示例  " + model.Order,
                Ui.Language, 9).fontStyle = FontStyle.Bold;
            RectTransform line = Native.CreateHRow(parent, 3f);
            for (int column = 0; column < 3; ++column)
            {
                int i = hasAtlas && style == 3 ? 2 - column : column;
                char role = phrase.Order[i];
                string label = CK3LanguageExamples.Role(role);
                Color ink = role == 'S' ? Ui.Language : role == 'V' ? Ui.Script : Ui.Culture;
                RectTransform tile = Native.CreateVCol(line, 1f, true);
                var width = tile.GetComponent<UnityEngine.UI.LayoutElement>();
                width.minWidth = width.preferredWidth = 0;
                var background = tile.gameObject.AddComponent<UnityEngine.UI.Image>();
                background.raycastTarget = false;
                background.color = Color.Lerp(Theme.ColBgDeep, ink, 0.09f);
                tile.GetComponent<UnityEngine.UI.VerticalLayoutGroup>().padding = new RectOffset(2, 2, 3, 3);
                Ui.Body(tile, role + "  " + label + "  ·  " + phrase.Glosses[i], ink).alignment = TextAnchor.MiddleCenter;
                if (hasAtlas)
                    CK3ScriptWorkshop.Inscription(tile, style, topic, i, ink, style == 5 ? 52f : 20f);
                Ui.Body(tile, phrase.Readings[i], Theme.ColFg).alignment = TextAnchor.MiddleCenter;
            }
            Ui.Body(parent, model.Rule, Theme.ColMuted);
            Ui.Body(parent, phrase.Note);
        }

        private static void LanguagePicker(Transform box, Session view)
        {
            RectTransform pick = Native.CreateHRow(box, 4f);
            Ui.Choice(pick, "上一种外语", Ui.Language, view.Bind(() => StepTarget(-1)));
            if (studyFirst)
                Ui.Choice(pick, "展开语法对读", Ui.Script, view.Bind(() => studyFirst = false, returnToTop: true));
            Ui.Choice(pick, "下一种外语", Ui.Language, view.Bind(() => StepTarget(1)));
            if (World.world.languages.list.Count > 2)
                Ui.Choice(pick, "下一门有先生的外语", Ui.Culture, view.Bind(() => StepTarget(1, true)));
        }

        private static void Readings(Transform box, WanguoLanguageRecord rec, Language target,
            WanguoLanguageRecord other, Session view)
        {
            RectTransform examples = Native.CreateHRow(box, 3f);
            for (int i = 0; i < CK3LanguageExamples.TopicCount; ++i)
            {
                if (i > 0 && i % 3 == 0) examples = Native.CreateHRow(box, 3f);
                int index = i;
                Ui.Choice(examples, CK3LanguageExamples.Get(0, i).Translation, Ui.Language,
                    view.Bind(() => topic = index), topic == i);
            }
            if (target != null && other != null)
                Ui.Choice(examples, "直达师承", Ui.Script, view.Bind(() => studyFirst = true));
            bool hasAtlas = CK3ScriptWorkshop.HasInscriptions();
            Ui.Body(box, "多种语言可共用同一语法范本。" + (hasAtlas ? "词组下附简式转写。" : "") +
                "借入的文字见刊坊。", Theme.ColMuted);
            if (!hasAtlas)
                Ui.Body(box, "原文字帖未载入，简式转写从左向右读。", Ui.Script);
            Reading(box, rec, "母语", hasAtlas);
            if (target == null || other == null) return;
            LanguagePicker(box, view);
            int syntax = Ledger.SyntaxBonus(rec.NamingStyle, other.NamingStyle);
            if (rec.NamingStyle == other.NamingStyle)
                Ui.Body(box, "外语  " + Ui.Short(other.Name) + "  ·  共用上面的示范句式，每年 +" + syntax + " 点。", Ui.Language);
            else
            {
                Reading(box, other, "外语", hasAtlas);
                if (syntax > 0)
                    Ui.Body(box, "两种范句的语序相近，每年 +" + syntax + " 点。", Ui.Culture);
            }
        }

        private static void Interpreters(Transform box, Language source, Language target, Actor student)
        {
            int written = CK3WanguoMetaSystem.GetBaseLanguageComprehension(source, target, out _);
            // A fully shared script can make oral translation unnecessary for
            // a contract. It doesn't make an actual interpreter disappear.
            int best = FindInterpreter(source, target, null, null, out Actor world);
            Ui.Body(box, "书面互懂 " + written + "%  ·  " + (best > 0 ? "世界最佳口译 " + best + "%" : "尚无通事") +
                "  ·  改用同文不改变口语熟练度。", Ui.Language);
            if (world == null) return;
            Kingdom realm = CK3LordPlaySystem.IsActive ? CK3LordPlaySystem.GetPlayerKingdom() : student?.kingdom;
            if (!CK3CourtAuthority.Live(realm)) realm = null;
            if (realm == null || world.kingdom == realm)
                InterpreterCard(box, world, source, target, best, realm == null ? "世界最佳" : "境内通事  ·  世界最佳");
            else
            {
                int localScore = FindInterpreter(source, target, realm, realm, out Actor local);
                CK3MetaWideWindowPatches.CreateTwoColRow(box, 6f, out var home, out var abroad);
                if (local != null) InterpreterCard(home, local, source, target, localScore, "境内通事");
                else Ui.Body(home, Ui.Short(realm.name, 8) + "境内暂无两语通事。", Theme.ColMuted);
                InterpreterCard(abroad, world, source, target, best, "世界最佳");
            }
            Ui.Body(box, "点头像查人。传习和外交只计双方境内的通事，听讼只计本国。", Theme.ColMuted);
        }

        private static void InterpreterCard(Transform box, Actor actor, Language source, Language target,
            int score, string label)
        {
            RectTransform row = Native.CreateHRow(box, 4f);
            CK3MetaWideWindowPatches.CreateNativeActorPortraitBox(row, actor, null, actor.id, 25f);
            RectTransform info = Native.CreateVCol(row, 1f, true);
            Ui.Body(info, label + "  " + score + "%", Ui.Culture).fontStyle = FontStyle.Bold;
            Ui.Body(info, Ui.Short(actor.getName(), 7) + "  ·  " +
                (actor.kingdom != null ? Ui.Short(actor.kingdom.name, 7) : "旅人"));
            if (actor.language != source && actor.language != target)
                Ui.Body(info, "两门外语互译，取较低值。", Theme.ColMuted);
        }

        private static void PersonCard(Transform column, Actor person, bool learner, bool locked, Session view)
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
            City home = Residence(person);
            if (home != null)
            {
                bool occupied = CK3WarSystem.IsCityOccupied(home);
                Ui.Body(details, "居于 " + Ui.Short(home.name, 8) + (occupied ? " · 失守" : ""),
                    occupied ? Theme.ColWarn : Theme.ColFg);
            }
            if (locked) return;
            RectTransform nav = Native.CreateHRow(column, 3f);
            Ui.Choice(nav, "上一位", Ui.Language, view.Bind(() => StepPerson(language, learner, -1)));
            Ui.Choice(nav, "下一位", Ui.Language, view.Bind(() => StepPerson(language, learner, 1)));
        }

        private static string ExchangeName(Actor student, Actor tutor)
        {
            City from = Residence(student);
            City to = Residence(tutor);
            if (from == null || to == null) return "民间";
            return from == to ? "民间同城" : "民间异地";
        }

        private static void OtherCourses(Transform parent, Actor student, Lesson shown, Session view)
        {
            int learned = 0;
            Lesson next = null;
            bool after = shown == null;
            for (int i = 0; i < school.Lessons.Count; ++i)
            {
                Lesson row = school.Lessons[i];
                if (row.Student != student.id || FindLanguage(row.Target) == null) continue;
                if (row.Score >= Ledger.InterpreterLevel) ++learned;
                if (row == shown) { after = true; continue; }
                if (row.Active) continue; // Has its own "back to current lesson" button.
                if (next == null || after) { next = row; after = false; }
            }
            if (learned > 1)
                Ui.Body(parent, "已掌握 " + learned + " 门外语。两门外语之间互译，按较低的熟练度计算。", Ui.Culture);
            if (next == null) return;
            Ui.Choice(parent, "切换课业  ·  " + Ui.Short(FindLanguage(next.Target).name) +
                "   " + next.Score + "%", Ui.Language, view.Bind(() => Follow(next)));
        }

        private static void ShowSeat(Transform column, Actor pupil, Language target, int score,
            Ledger.StudyPlan plan, Color ink)
        {
            Ui.Body(column, Ui.Short(pupil.getName(), 7) + "  学  " + Ui.Short(target.name, 7), ink).fontStyle = FontStyle.Bold;
            Ui.Body(column, score >= 100 ? "已精通" : "来年  " + score + "% → " + plan.Next + "%", ink);
            Native.CreateProgressBar(column, score / 100f, ink);
            if (score < 100)
                Ui.Body(column, (plan.InterpreterIn == 0 ? "已可口译" : plan.InterpreterIn + " 年可口译") +
                    "  ·  " + plan.FluentIn + " 年精通");
        }

        private static void ExchangePlan(Transform parent, Actor student, Actor tutor, int score,
            int partnerScore, int rate, bool ongoing)
        {
            int otherRate = BaseRate(tutor, student);
            if (rate <= 0 || otherRate <= 0) return;
            Ledger.ProjectExchange(score, partnerScore, rate, otherRate, out var first, out var second);
            RectTransform plan = Ui.Panel(parent, Ui.Culture, ongoing ? "互教课表" : "若结伴互教",
                "按两人目前的资质与刊本推演，计入相互讲解，不计未来口试和助学。");
            CK3MetaWideWindowPatches.CreateTwoColRow(plan, 6f, out var left, out var right);
            ShowSeat(left, student, tutor.language, score, first, Ui.Language);
            ShowSeat(right, tutor, student.language, partnerScore, second, Ui.Culture);
        }

        private static void ViewPeer(Actor student, Actor tutor, Language target)
        {
            if (FindSpeaker(studentId) != student || FindSpeaker(tutorId) != tutor ||
                student.id != studentId || tutor.id != tutorId || student.language.id != sourceId ||
                tutor.language != target || target.id != targetId)
            {
                Ui.Toast("两人的母语或身份已有变化，请重新核对。");
                return;
            }
            // Preserve the phrase and this exact pair even if a course has just
            // ended and the graduate now has another preferred course.
            int previousTopic = topic;
            ResetView();
            topic = previousTopic;
            studyFirst = true;
            studentId = tutor.id;
            sourceId = target.id;
            tutorId = student.id;
            targetId = student.language.id;
            CK3MetaWideWindowPatches.OpenLanguage(target, false);
        }

        private static void ClassRoster(Transform box, Actor student, Actor tutor, Language target,
            Session view, bool edit, bool locked)
        {
            Language native = student.language;
            bool canSeek = edit && tutor != null && !locked && school.Current(student.id) == null &&
                (!CanDirect(tutor) || target.units?.Count > 1);
            if (!edit || native.units?.Count > 1 || canSeek)
            {
                RectTransform quick = Native.CreateHRow(box, 4f);
                if (!edit || native.units?.Count > 1)
                    Ui.Choice(quick, !edit ? "查找本国学员" : "找可学此语的学员", Ui.Language,
                        view.Bind(() => SearchPeople(native, target, true)));
                if (canSeek)
                    Ui.Choice(quick, CanDirect(tutor) ? "找可互教的先生" : "互教需本国先生  ·  查找", Ui.Culture,
                        view.Bind(() => SearchPeople(native, target, false)));
            }
            if ((native.units?.Count ?? 0) <= 8 && (locked || (target.units?.Count ?? 0) <= 8)) return;
            Ui.Body(box, "按姓名、居城或国名查找。再次查找可换下一人。", Theme.ColMuted);
            RectTransform search = Native.CreateHRow(box, 4f);
            var field = Native.CreateInputField(search, rosterQuery ?? string.Empty, 18f);
            Ui.Choice(search, "查学员", Ui.Language, view.Bind(() => SearchPeople(native, target, true, field.text ?? "")));
            if (!locked && tutor != null)
                Ui.Choice(search, "查先生", Ui.Culture, view.Bind(() => SearchPeople(native, target, false, field.text ?? "")));
        }

        private static void PairPanel(Transform parent, Actor student, Actor tutor, Lesson row, Language target,
            WanguoLanguageRecord other, Session view)
        {
            bool studying = row != null && row.Active;
            bool replace = studying && (tutor == null || tutor.id != row.Tutor);
            int score = row == null ? 0 : row.Score;
            RectTransform box = Ui.Panel(parent, Ui.Language, "师承   /   " + Ui.Short(target.name),
                "保留母语，每人同时修一门外语。民间互教同城优先，怀柔融汇时也可向本国首都等地求学。");
            RectTransform left, right;
            CK3MetaWideWindowPatches.CreateTwoColRow(box, 6f, out left, out right);
            PersonCard(left, student, true, false, view);
            PersonCard(right, tutor, false, studying && !replace, view);
            if (student == null) { Ui.Body(box, "母语尚无成年使用者。", Theme.ColWarn); return; }
            bool edit = CanDirect(student);
            ClassRoster(box, student, tutor, target, view, edit, studying && !replace);
            if (!edit) Ui.Body(box, "领主只能为本国学员安排课业。外籍先生可以受聘授课。", Theme.ColWarn);
            OtherCourses(box, student, row, view);
            if (row != null)
            {
                string state = row.FormerNative ? "旧母语" : score == 100 ? "结业" :
                    replace ? "待换师" : studying ? row.Local ? ExchangeName(student, tutor) + "互教" : "在读" : "已停课";
                Ui.Body(box, state + "   ·   " + Ledger.Rank(score) + " " + score + "%", Ui.Language);
                Native.CreateProgressBar(box, score / 100f, score >= Ledger.InterpreterLevel ? Ui.Culture : Ui.Language);
                if (row.FormerNative) Ui.Body(box, "所学语言已成为母语。旧母语仍可用于口译，再次改语时优先保留学过的外语。", Ui.Culture);
            }
            Lesson active = school.Current(student.id);
            if (active != null && active != row)
            {
                Language current = FindLanguage(active.Target);
                if (current == null || current == student.language)
                {
                    Ui.Body(box, "原有课业已失去外语对象。先停课即可另选课程。", Theme.ColWarn);
                    if (edit) Ui.Choice(box, "暂停失效课程", Theme.ColWarn, view.Bind(() => school.Pause(active), true));
                }
                else
                {
                    Ui.Choice(box, "回到在读课程  ·  " + Ui.Short(current.name) +
                        "  " + active.Score + "%", Ui.Language, view.Bind(() => Follow(active)));
                    if (edit) Ui.Body(box, "如要改学其他语言，请先暂停在读课程。", Theme.ColMuted);
                }
                return;
            }
            Lesson reverse = tutor != null ? school.Find(tutor.id, student.language.id) : null;
            bool opposite = reverse != null && reverse.Active && reverse.Tutor == student.id;
            bool canTeachBoth = edit && tutor != null && CanDirect(tutor);
            bool available = canTeachBoth && school.Current(tutor.id) == null && (reverse == null || reverse.Score < 100);
            bool ongoing = !replace && opposite && (studying || score == 100);
            int free = Ledger.Capacity - school.Lessons.Count;
            bool mutual = available && free >= (row == null ? 1 : 0) + (reverse == null ? 1 : 0);
            bool preview = !studying && score < 100 && edit && (mutual || opposite && (row != null || free > 0));
            int rate = BaseRate(student, tutor);
            if (ongoing || preview)
                ExchangePlan(box, student, tutor, score, reverse?.Score ?? 0, rate, ongoing);
            if (opposite && !ongoing)
                Ui.Body(box, Ui.Short(tutor.getName()) + " 正向 " + Ui.Short(student.getName()) + " 学" +
                    Ui.Short(student.language.name) + "，熟练度 " + reverse.Score + "%。", Ui.Culture);
            if (opposite || !replace && studying && (available || reverse?.Score == 100))
                Ui.Choice(box, "换到 " + Ui.Short(tutor.getName(), 9) + " 一侧  ·  " +
                    (opposite || reverse?.Score == 100 ? "查看课业" : "安排互教"), Ui.Culture,
                    view.Bind(() => ViewPeer(student, tutor, target)));
            if (studying && edit)
                Ui.Choice(box, "暂停本人的课程  ·  保留进度", Theme.ColWarn, view.Bind(() => school.Pause(row), true));
            if (score == 100)
            {
                Ui.Body(box, "已可担任两语通事。", Ui.Culture);
                // A final correct answer may itself graduate the learner.
                // Keep its explanation available for the remainder of this year.
                if (edit && !row.FormerNative && row.PracticeYear == Date.getCurrentYear())
                    Exercise(box, row, other, view);
                return;
            }
            if (tutor == null)
            {
                Ui.Body(box, studying ? "原先生已离任，暂无其他成年先生。进度会保留。" : "这种语言暂无成年先生。", Theme.ColWarn);
                return;
            }
            if (replace) Ui.Body(box, "原先生已离任。可另聘上方先生，保留进度与本年的口试、资助记录。", Theme.ColWarn);
            if (rate > 0)
            {
                int editions = CK3ScriptWorkshop.PublishedCount(target.id);
                int explanation = school.TutorSupport(tutor.id, student.language.id);
                int pace = rate + explanation;
                string when = replace ? "换师后" : studying ? "" : preview && !opposite ? "单向拜师后" : row == null ? "拜师后" : "复课后";
                string timing = ongoing || preview && opposite ? "下次授课 +" + Math.Min(100 - score, pace) + " 点，" :
                    pace >= 100 - score ? "下次授课 +" + (100 - score) + " 点即可结业。通常每年 +" + pace + " 点，"
                    : "每年 +" + pace + " 点，约 " + ((100 - score + pace - 1) / pace) + " 年结业。";
                Ui.Body(box, when + timing + "已含刊本 +" + editions + "、母语讲解 +" + explanation + "。", Ui.Language);
                Ui.Body(box, "智识、外交、相近语序和同城授课都有帮助。先生学会学员的母语后，熟练度达 25% 可多教 2 点，达 60% 多教 3 点。", Theme.ColMuted);
            }
            if (!edit) return;
            if (replace)
            {
                Ui.Choice(box, "换师续学  ·  " + Ui.Short(tutor.getName()), Ui.Language, view.Bind(() =>
                {
                    if (NativeOf(row.Tutor) == row.Target || FindSpeaker(tutorId) != tutor ||
                        tutor.language != target || target.id != row.Target || !school.ReplaceTutor(row, tutor.id, Date.getCurrentYear()))
                        Ui.Toast("授课人已有变化，请重新选择。");
                    else Ui.Toast("新先生已接任，学习进度保留。");
                }, true));
            }
            else if (!studying)
            {
                RectTransform options = Native.CreateHRow(box, 4f);
                bool seat = row != null || free > 0;
                Ui.Choice(options, !seat ? "译馆名册已满" : opposite ? "拜师习语  ·  结成互教" :
                    row == null ? "拜师习语" : "继续修习", Ui.Language,
                    view.Bind(() => Begin(student, tutor, target, false), true), true, seat);
                if (canTeachBoth && !opposite)
                    Ui.Choice(options, mutual ? "结伴互教  ·  双向" : available ? "互教名额不足" : "先生已有课业或已精通", Ui.Culture,
                        view.Bind(() => Begin(student, tutor, target, true), true), false, mutual);
            }
            else Exercise(box, row, other, view);
        }

        private static void Begin(Actor student, Actor tutor, Language target, bool mutual)
        {
            if (!CanDirect(student) || FindSpeaker(tutorId) != tutor || tutor.language != target ||
                target.id != targetId || student.language.id != sourceId || (mutual && !CanDirect(tutor)))
                Ui.Toast("师生已离任、改换母语或不再属于本国，请重新选择。");
            else
            {
                string result;
                school.Begin(student.id, student.language.id, tutor.id, target.id, Date.getCurrentYear(),
                    mutual, false, out result);
                Ui.Toast(result);
            }
        }

        private static void Exercise(Transform parent, Lesson row, WanguoLanguageRecord target, Session view)
        {
            int year = Date.getCurrentYear();
            int style = target.NamingStyle;
            var question = CK3LanguageExamples.Ask(style, row.Student, row.Target, year);
            string model = CK3LanguageExamples.Model(style).Model;
            Ui.Body(parent, "第 " + year + " 年口试  ·  " + Ui.Short(target.Name, 10) + "  ·  " +
                "《" + CK3ScriptWorkshop.TopicTitle(question.Topic) + "》" + model + "范句", Ui.Script, 9).fontStyle = FontStyle.Bold;
            Ui.Choice(parent, "对读本年范句  ·  " + CK3LanguageExamples.Get(style, question.Topic).Translation, Ui.Script,
                view.Bind(() =>
                {
                    topic = question.Topic;
                    studyFirst = false;
                }, edit: true, returnToTop: true));
            if (row.PracticeYear >= year)
            {
                Ui.Body(parent, "本年已答  ·  " + question.Explanation, Theme.ColMuted);
                return;
            }
            int gain = Math.Min(Ledger.PracticeGain, 100 - row.Score);
            Ui.Body(parent, "本课每年限答一次，答对 +" + gain + " 点。切换读本不换题。", Ui.Script);
            Ui.Body(parent, question.Prompt);
            RectTransform choices = Native.CreateHRow(parent, 3f);
            for (int i = 0; i < 3; ++i)
            {
                bool correct = i == question.Answer;
                Ui.Choice(choices, question.Choices[i], Ui.Script, view.Bind(() =>
                {
                    int before = row.Score;
                    if (NativeOf(row.Student) != row.Native || NativeOf(row.Tutor) != row.Target ||
                        !school.Practice(row, year, correct))
                        Ui.Toast("课业已经更新，请重新查看。");
                    else
                    {
                        RecordMilestone(row, before, year);
                        Ui.Toast(correct ? "答对了，熟练度 +" + (row.Score - before) + " 点。" +
                            (row.Score == 100 ? "已结业。" : "") : "答错了，本课明年再试。");
                    }
                }, true));
            }
        }

        private static void Register(Transform parent, Language language, Session view)
        {
            var rows = new List<Lesson>();
            for (int i = 0; i < school.Lessons.Count; ++i)
            {
                Lesson row = school.Lessons[i];
                if (row.Native == language.id && NativeOf(row.Student) == language.id && FindLanguage(row.Target) != null)
                    rows.Add(row);
            }
            RectTransform panel = Ui.Panel(parent, Ui.Language, "同乡名册   /   " + rows.Count + " 门课",
                "熟练度 60% 可任通事，100% 精通。两国官语不同时，通事使好感 +3 或 +6，取最高值。");
            if (rows.Count == 0) return;
            int pages = (rows.Count + PageSize - 1) / PageSize;
            registerPage = Math.Min(registerPage, pages - 1);
            for (int i = registerPage * PageSize; i < Math.Min((registerPage + 1) * PageSize, rows.Count); ++i)
            {
                Lesson row = rows[i];
                Actor actor = FindSpeaker(row.Student);
                Language target = FindLanguage(row.Target);
                Actor tutor = row.Active ? FindSpeaker(row.Tutor) : null;
                string status = row.FormerNative ? "旧母语" : row.Score == 100 ? "精通" :
                    !row.Active ? "停课" : tutor == null || tutor.language != target ? "待换师" :
                    row.Local ? ExchangeName(actor, tutor) : "在读";
                string label = Ui.Short(actor.getName(), 9) + "    /    " + Ui.Short(target.name, 9) +
                    "    ·    " + status + "   " + row.Score + "%";
                Ui.Choice(panel, label, Ui.Language, view.Bind(() =>
                {
                    if (FindSpeaker(row.Student) != actor || actor.language != language || row.Native != language.id ||
                        FindLanguage(row.Target) != target || school.Find(actor.id, target.id) != row)
                    {
                        Ui.Toast("名册已有变动，请重新选择学员。");
                        return;
                    }
                    Follow(row);
                    studyFirst = true;
                }, returnToTop: true), row.Student == studentId && row.Target == targetId);
            }
            if (pages <= 1) return;
            RectTransform nav = Native.CreateHRow(panel, 3f);
            Ui.Choice(nav, "上一页", Ui.Language, view.Bind(() => --registerPage), false, registerPage > 0);
            Ui.Choice(nav, "下一页  " + (registerPage + 1) + "/" + pages, Ui.Language,
                view.Bind(() => ++registerPage), false, registerPage < pages - 1);
        }
    }
}
