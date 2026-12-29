using System;
using System.Collections.Generic;
using Lesson = CK3TabletopMod.CK3LanguageSchoolLedger.Lesson;
using Ledger = CK3TabletopMod.CK3LanguageSchoolLedger;

namespace CK3TabletopMod
{
    /// <summary>
    /// The spoken-language layer uses living speakers. It never replaces the
    /// game's primary language and does not equate a shared script with speech.
    /// </summary>
    internal static partial class CK3LanguageSchool
    {
        private const string SaveKey = "ck3_language_school_v1";
        private static Ledger school = new Ledger();
        private static MapStats loaded;

        internal static void OnWorldCleared()
        {
            loaded = null;
            school = new Ledger();
            ResetView();
        }

        internal static void EnsureLoaded()
        {
            if (World.world == null || World.world.map_stats == null) return;
            MapStats stats = World.world.map_stats;
            if (ReferenceEquals(stats, loaded)) return;
            ResetView();
            string raw = string.Empty;
            if (stats.custom_data != null) stats.custom_data.get(SaveKey, out raw, string.Empty);
            school = Ledger.Decode(raw, Date.getCurrentYear());
            loaded = stats;
        }

        internal static void FlushToMapStats()
        {
            if (loaded == null || World.world == null || !ReferenceEquals(loaded, World.world.map_stats)) return;
            if (loaded.custom_data == null) loaded.custom_data = new SaveCustomData();
            loaded.custom_data.set(SaveKey, school.Encode());
        }

        private static bool Ready()
        {
            return TabletopConfig.Enabled && TabletopConfig.EnableInstitutions &&
                CK3InstitutionSystem.Ready && !CK3MapReplaySystem.IsReplaying &&
                World.world != null && World.world.map_stats != null &&
                World.world.units != null && World.world.languages != null && !SmoothLoader.isLoading();
        }

        private static bool Living(Language language)
        {
            return language != null && language.isAlive() && !language.isRekt() && language.id > 0;
        }

        private static Language FindLanguage(long id)
        {
            if (id <= 0 || World.world == null || World.world.languages == null) return null;
            Language language = World.world.languages.get(id);
            return Living(language) ? language : null;
        }

        private static bool Speaker(Actor person)
        {
            return person != null && person.isAlive() && !person.isRekt() && person.id > 0 &&
                person.isAdult() && Living(person.language);
        }

        private static Actor FindSpeaker(long id)
        {
            Actor person = CK3DynastySystem.TryFindLiveActor(id);
            return Speaker(person) && FindLanguage(person.language.id) == person.language ? person : null;
        }

        private static bool LiveRealm(Kingdom realm)
        {
            return realm != null && realm.data != null && realm.id > 0 && realm.isAlive() &&
                !realm.isRekt() && !realm.wild && realm.isCiv() && World.world.kingdoms != null &&
                World.world.kingdoms.get(realm.id) == realm;
        }

        private static bool CanDirect(Actor person)
        {
            if (person == null || FindSpeaker(person.id) != person) return false;
            return !CK3LordPlaySystem.IsActive || (LiveRealm(person.kingdom) &&
                person.kingdom == CK3LordPlaySystem.GetPlayerKingdom());
        }

        private static long NativeOf(long id)
        {
            Actor person = CK3DynastySystem.TryFindLiveActor(id);
            if (person == null) return 0;
            return Speaker(person) && FindLanguage(person.language.id) == person.language ? person.language.id : -1;
        }

        private static void SyncPrimary(Actor person)
        {
            school.SyncPrimary(person.id, person.language.id, Date.getCurrentYear(), id => FindLanguage(id) != null);
        }

        private static int Rate(Actor student, Actor tutor)
        {
            if (!Speaker(student) || !Speaker(tutor)) return 0;
            WanguoLanguageRecord a = CK3WanguoMetaSystem.GetOrCreateLanguage(student.language);
            WanguoLanguageRecord b = CK3WanguoMetaSystem.GetOrCreateLanguage(tutor.language);
            if (a == null || b == null) return 0;
            return Ledger.Rate(student.intelligence, tutor.diplomacy, a.NamingStyle, b.NamingStyle,
                student.city != null && student.city == tutor.city, CK3ScriptWorkshop.PublishedCount(tutor.language.id))
                + school.TutorSupport(tutor.id, student.language.id);
        }

        private static void RecordMilestone(Lesson course, int previous, int year)
        {
            if (course.Score < Ledger.InterpreterLevel || (previous >= Ledger.InterpreterLevel && course.Score < 100)) return;
            Actor student = FindSpeaker(course.Student);
            Language target = FindLanguage(course.Target);
            if (student == null || target == null) return;
            WanguoLanguageRecord source = CK3WanguoMetaSystem.GetOrCreateLanguage(student.language);
            if (source == null) return;
            string news = CK3FolioUI.Short(student.getName()) +
                (course.Score == 100 ? "已精通" : "已能口译") + "「" + CK3FolioUI.Short(target.name) + "」。";
            CK3WanguoMetaSystem.AddMetaEvent(source.Events, year, "译馆", news, student.id);
        }

        internal static void YearlyTick(int year)
        {
            if (!Ready() || year < 0) return;
            EnsureLoaded();
            school.Advance(year, NativeOf, id => FindLanguage(id) != null,
                row => Rate(FindSpeaker(row.Student), FindSpeaker(row.Tutor)),
                (row, old) => RecordMilestone(row, old, row.LastYear));
            PairResidents(year);
        }

        // A bounded rotating sample of mixed-language towns lets people learn
        // without a player order. Local exchanges never interrupt named pupils.
        private static void PairResidents(int year)
        {
            if (year <= school.LastExchangeYear || World.world.cities == null || !school.HasLocalPlaces()) return;
            List<City> towns = World.world.cities.list;
            if (towns == null || towns.Count == 0) return;
            for (int i = 0; i < Math.Min(8, towns.Count); ++i)
            {
                City town = towns[(int)((year * 8L + i) % towns.Count)];
                if (town == null || !town.isAlive() || town.units == null) continue;
                int count = town.units.Count;
                Actor first = null;
                for (int j = 0; j < Math.Min(32, count); ++j)
                {
                    Actor next = town.units[(int)((year * 31L + j) % count)];
                    if (!Speaker(next) || next.city != town || school.HasStudy(next.id) || FindSpeaker(next.id) != next) continue;
                    if (first == null) { first = next; continue; }
                    if (first.language.id == next.language.id) continue;
                    string message;
                    if (school.Begin(first.id, first.language.id, next.id, next.language.id,
                        year, true, true, out message)) return;
                }
            }
        }

        private static int Best(long source, long target, Kingdom a, Kingdom b)
        {
            IReadOnlyList<Lesson> list = school.Interpreters(source, target);
            int best = 0;
            if (list == null) return best;
            for (int i = 0; i < list.Count; ++i)
            {
                Lesson row = list[i];
                if (row.Score <= best) continue;
                Actor actor = FindSpeaker(row.Student);
                if (actor == null || actor.language.id != source) continue;
                if (a != null && actor.kingdom != a && actor.kingdom != b) continue;
                best = row.Score;
                if (best == 100) break;
            }
            return best;
        }

        private static int BestBetween(Language source, Language target, Kingdom a = null, Kingdom b = null)
        {
            if (!Ready() || !Living(source) || !Living(target) || source.id == target.id ||
                FindLanguage(source.id) != source || FindLanguage(target.id) != target) return 0;
            EnsureLoaded();
            if (school.Lessons.Count == 0) return 0;
            int best = Best(source.id, target.id, a, b);
            if (best < 100) best = Math.Max(best, Best(target.id, source.id, a, b));
            if (best == 100) return best;

            // A third-language speaker can bridge two learned tongues, but
            // separate people with one skill each cannot form a relay.
            var first = school.Qualified(source.id);
            var second = school.Qualified(target.id);
            if (first == null || second == null) return best;
            if (first.Count > second.Count)
            {
                var swap = first;
                first = second;
                second = swap;
            }
            foreach (var entry in first)
            {
                Lesson other;
                if (entry.Value.Score <= best || !second.TryGetValue(entry.Key, out other)) continue;
                int score = Math.Min(entry.Value.Score, other.Score);
                if (score <= best) continue;
                Actor actor = FindSpeaker(entry.Key);
                if (actor == null || (a != null && actor.kingdom != a && actor.kingdom != b)) continue;
                best = score;
                if (best == 100) break;
            }
            return best;
        }

        // Take the stronger communication channel. Shared writing cannot raise
        // a person's actual fluency. Court opinion only counts resident interpreters.
        internal static int WithInterpreters(Language a, Language b, int baseline, ref string reason)
        {
            if (baseline >= 100) return baseline;
            return Ledger.Communication(baseline, BestBetween(a, b), ref reason);
        }

        internal static int InterpreterOpinion(Kingdom a, Kingdom b, Language la, Language lb, List<OpinionModifier> mods)
        {
            if (a == null || b == null || a == b) return 0;
            int bonus = Ledger.Opinion(BestBetween(la, lb, a, b));
            if (bonus > 0 && mods != null)
                mods.Add(new OpinionModifier(bonus == 6 ? "译馆通事精通两语" : "译馆通事斡旋", bonus));
            return bonus;
        }

        private static Lesson SponsorCandidate(Kingdom realm)
        {
            if (!Ready() || !LiveRealm(realm) ||
                (CK3LordPlaySystem.IsActive && CK3LordPlaySystem.GetPlayerKingdom() != realm)) return null;
            EnsureLoaded();
            int year = Date.getCurrentYear();
            Lesson candidate = null;
            for (int i = 0; i < school.Lessons.Count; ++i)
            {
                Lesson row = school.Lessons[i];
                if (!row.Active || (candidate != null && candidate.Score >= row.Score)) continue;
                Actor actor = FindSpeaker(row.Student);
                if (actor != null && actor.kingdom == realm && actor.language.id == row.Native &&
                    NativeOf(row.Tutor) == row.Target && school.CanSponsor(row, year)) candidate = row;
            }
            return candidate;
        }

        internal static bool CanSponsor(Kingdom realm)
        {
            return CanSponsor(realm, out _, out _);
        }

        internal static bool CanSponsor(Kingdom realm, out string preview, out string key)
        {
            key = null;
            preview = "请先在语言页为本国学员拜师。每名学员每年仅受助一次。";
            Lesson course = SponsorCandidate(realm);
            if (course == null) return false;
            Actor pupil = FindSpeaker(course.Student);
            Language language = FindLanguage(course.Target);
            if (pupil == null || language == null) return false;
            int after = Math.Min(100, course.Score + Ledger.SponsorGain);
            preview = CK3FolioUI.Short(pupil.getName(), 8) + " 学" + CK3FolioUI.Short(language.name, 8) +
                "　" + course.Score + "% → " + after + "%";
            key = course.Student + "|" + course.Tutor + "|" + course.Native + "|" + course.Target;
            return true;
        }

        // The court owns the payment. A student can receive support once per year.
        internal static bool TrySponsor(Kingdom realm, out string msg)
        {
            Lesson course = SponsorCandidate(realm);
            if (course == null)
            {
                msg = "本国尚无在读学员，或今年均已受资助。";
                return false;
            }
            int old = course.Score;
            if (!school.Sponsor(course, Date.getCurrentYear()))
            {
                msg = "本年无法重复资助同一学员。";
                return false;
            }
            RecordMilestone(course, old, Date.getCurrentYear());
            Actor person = FindSpeaker(course.Student);
            Language target = FindLanguage(course.Target);
            msg = CK3FolioUI.Short(person != null ? person.getName() : null) + " 研习" +
                CK3FolioUI.Short(target != null ? target.name : null) +
                "，熟练度 " + old + "% → " + course.Score + "%。";
            return true;
        }

        private static Lesson PreferredCourse(Actor actor, out int learned)
        {
            SyncPrimary(actor);
            learned = 0;
            Lesson selected = null;
            for (int i = 0; i < school.Lessons.Count; ++i)
            {
                Lesson row = school.Lessons[i];
                if (row.Student != actor.id || row.Target == actor.language.id || FindLanguage(row.Target) == null) continue;
                if (row.Score >= Ledger.InterpreterLevel) ++learned;
                if (row.Active || selected == null || (!selected.Active && row.Score > selected.Score)) selected = row;
            }
            return selected;
        }

        internal static string LearnerSummary(Actor actor)
        {
            if (!Ready() || actor == null || FindSpeaker(actor.id) != actor) return "暂无外语研习";
            EnsureLoaded();
            int learned;
            Lesson selected = PreferredCourse(actor, out learned);
            if (selected == null) return "暂无外语研习";
            string lead = learned > 0 ? "可译 " + learned + " 语" : !selected.Active ? "已停课" :
                NativeOf(selected.Tutor) == selected.Target ? "研习中" : "待换师";
            return lead + " · " + CK3FolioUI.Short(FindLanguage(selected.Target).name, 8) + " " + selected.Score + "%";
        }
    }
}
