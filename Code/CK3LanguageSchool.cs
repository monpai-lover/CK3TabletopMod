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
            return language != null && language.data != null && language.isAlive() && !language.isRekt() && language.id > 0;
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

        private static bool CanDirect(Actor person)
        {
            if (person == null || FindSpeaker(person.id) != person) return false;
            return !CK3LordPlaySystem.IsActive || CK3CourtAuthority.MayRule(person.kingdom);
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
            int rate = BaseRate(student, tutor);
            return rate > 0 ? rate + school.TutorSupport(tutor.id, student.language.id) : 0;
        }

        private static int BaseRate(Actor student, Actor tutor)
        {
            if (!Speaker(student) || !Speaker(tutor)) return 0;
            WanguoLanguageRecord a = CK3WanguoMetaSystem.GetOrCreateLanguage(student.language);
            WanguoLanguageRecord b = CK3WanguoMetaSystem.GetOrCreateLanguage(tutor.language);
            if (a == null || b == null) return 0;
            City home = Residence(student);
            return Ledger.Rate(student.intelligence, tutor.diplomacy, a.NamingStyle, b.NamingStyle,
                home != null && home == Residence(tutor), CK3ScriptWorkshop.PublishedCount(tutor.language.id));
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

        private static bool LiveTown(City town)
        {
            return town != null && town.data != null && town.id > 0 && town.isAlive() && !town.isRekt() &&
                World.world.cities != null && World.world.cities.get(town.id) == town && CK3CourtAuthority.Live(town.kingdom);
        }

        private static City Residence(Actor person)
        {
            return person != null && LiveTown(person.city) && person.kingdom == person.city.kingdom ? person.city : null;
        }

        private static bool OpenTown(City town)
        {
            return LiveTown(town) && town.units != null && town.units.Count > 0 && !CK3WarSystem.IsCityOccupied(town);
        }

        private static bool StartExchange(Actor first, Actor second, int year)
        {
            if (first.kingdom != second.kingdom || first.language == second.language ||
                !school.Begin(first.id, first.language.id, second.id, second.language.id, year, true, true, out _))
                return false;
            if (first.city != second.city)
            {
                string report = CK3FolioUI.Short(first.city.name, 8) + "的" + CK3FolioUI.Short(first.getName(), 8) +
                    "与" + CK3FolioUI.Short(second.city.name, 8) + "的" + CK3FolioUI.Short(second.getName(), 8) +
                    "结伴，互教母语。";
                WanguoLanguageRecord a = CK3WanguoMetaSystem.GetOrCreateLanguage(first.language);
                WanguoLanguageRecord b = CK3WanguoMetaSystem.GetOrCreateLanguage(second.language);
                if (a != null) CK3WanguoMetaSystem.AddMetaEvent(a.Events, year, "异地互教", report, first.id);
                if (b != null) CK3WanguoMetaSystem.AddMetaEvent(b.Events, year, "异地互教", report, second.id);
            }
            return true;
        }

        // Search the resident list, not the town's official language. With
        // no visitor, remember the first volunteer if the town has no match.
        private static bool TryTown(City town, int year, ref Actor volunteer)
        {
            int count = town.units.Count;
            int sample = Math.Min(32, count);
            for (int i = 0; i < sample; ++i)
            {
                Actor person = town.units[(int)((year * (sample - 1L) + i) % count)];
                if (person == null || person.data == null || person.asset == null || person.city != town ||
                    person.kingdom != town.kingdom || (volunteer != null && person.language == volunteer.language) ||
                    FindSpeaker(person.id) != person || !person.isSapient() || !school.AvailableForExchange(person.id))
                    continue;
                if (volunteer == null) volunteer = person;
                else if (StartExchange(volunteer, person, year)) return true;
            }
            return false;
        }

        // Volunteers from the same realm and language would visit exactly
        // the same residents in the capital. One inquiry suffices for them.
        private static bool AlreadyRepresented(List<Actor> volunteers, int index, bool sameLanguage)
        {
            Actor current = volunteers[index];
            for (int i = 0; i < index; ++i)
                if (volunteers[i].kingdom == current.kingdom &&
                    (!sameLanguage || volunteers[i].language == current.language)) return true;
            return false;
        }

        // One successful pair per year. The local sample always gets first
        // choice, including towns under autonomy. Only integration opens up
        // other towns of the same realm, with preference for its capital.
        private static void PairResidents(int year)
        {
            if (year <= school.LastExchangeYear || World.world.cities == null || !school.HasLocalPlaces()) return;
            List<City> towns = World.world.cities.list;
            if (towns == null || towns.Count == 0) return;
            const int townLimit = 8;
            int sample = Math.Min(townLimit, towns.Count);
            var volunteers = new List<Actor>(sample);
            for (int i = 0; i < sample; ++i)
            {
                City town = towns[(int)((year * (sample - 1L) + i) % towns.Count)];
                if (!OpenTown(town)) continue;
                Actor first = null;
                if (TryTown(town, year, ref first)) return;
                if (first != null && CK3WanguoMetaSystem.GetEthnicPolicy(first.kingdom) ==
                    CK3WanguoMetaSystem.EthnicPolicyIntegrate) volunteers.Add(first);
            }
            for (int i = 0; i < volunteers.Count; ++i)
            {
                if (AlreadyRepresented(volunteers, i, true)) continue;
                Actor first = volunteers[i];
                City capital = first.kingdom.capital;
                if (capital != first.city && OpenTown(capital) && capital.kingdom == first.kingdom &&
                    TryTown(capital, year, ref first)) return;
            }
            // First reuse all sampled volunteers. If a realm had only one
            // language in the sample, visit at most one extra town there.
            for (int i = 0; i < volunteers.Count; ++i)
            {
                Actor first = volunteers[i];
                for (int j = 0; j < i; ++j)
                    if (StartExchange(first, volunteers[j], year)) return;
            }
            for (int i = 0; i < volunteers.Count; ++i)
            {
                Actor first = volunteers[i];
                Kingdom realm = first.kingdom;
                if (realm.cities == null || AlreadyRepresented(volunteers, i, false)) continue;
                int count = realm.cities.Count;
                for (int j = 0; j < Math.Min(townLimit, count); ++j)
                {
                    City other = realm.cities[(int)((year * (townLimit - 1L) + townLimit + j) % count)];
                    if (other == realm.capital || !OpenTown(other) || other.kingdom != realm) continue;
                    bool visited = false;
                    for (int k = i; k < volunteers.Count; ++k)
                        if (volunteers[k].city == other) { visited = true; break; }
                    if (visited) continue;
                    if (TryTown(other, year, ref first)) return;
                    break;
                }
            }
        }

        private static bool Serves(Actor speaker, Kingdom a, Kingdom b)
        {
            // The language atlas can show a world record. Local courts and
            // teaching routes only benefit from people of a participating realm.
            return speaker != null && (a == null || speaker.kingdom == a || (b != null && speaker.kingdom == b));
        }

        private static int Best(long source, long target, Kingdom a, Kingdom b, int best, ref Actor interpreter)
        {
            IReadOnlyList<Lesson> list = school.Interpreters(source, target);
            if (list == null) return best;
            for (int i = 0; i < list.Count; ++i)
            {
                Lesson row = list[i];
                if (row.Score <= best) continue;
                Actor actor = FindSpeaker(row.Student);
                if (!Serves(actor, a, b) || actor.language.id != source) continue;
                best = row.Score;
                interpreter = actor;
                if (best == 100) break;
            }
            return best;
        }

        private static int BestBetween(Language source, Language target, Kingdom a = null, Kingdom b = null)
        {
            return FindInterpreter(source, target, a, b, out _);
        }

        private static int FindInterpreter(Language source, Language target, Kingdom a, Kingdom b, out Actor interpreter)
        {
            interpreter = null;
            if (!Ready() || !Living(source) || !Living(target) || source.id == target.id ||
                FindLanguage(source.id) != source || FindLanguage(target.id) != target) return 0;
            EnsureLoaded();
            if (school.Lessons.Count == 0) return 0;
            int best = Best(source.id, target.id, a, b, 0, ref interpreter);
            if (best < 100) best = Best(target.id, source.id, a, b, best, ref interpreter);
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
                if (!Serves(actor, a, b)) continue;
                best = score;
                interpreter = actor;
                if (best == 100) break;
            }
            return best;
        }

        internal static int RegionalComprehension(Language a, Language b, Kingdom left, Kingdom right,
            out Actor interpreter, out string reason)
        {
            interpreter = null;
            int baseline = CK3WanguoMetaSystem.GetBaseLanguageComprehension(a, b, out reason);
            if (baseline >= 100 || !CK3CourtAuthority.Live(left) ||
                (left != right && !CK3CourtAuthority.Live(right))) return baseline;
            int score = FindInterpreter(a, b, left, right, out Actor best);
            int result = Ledger.Communication(baseline, score, ref reason);
            if (result > baseline) interpreter = best;
            return result;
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
            if (!Ready() || !CK3CourtAuthority.MayRule(realm)) return null;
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
            return CanSponsor(realm, out preview, out key, out _, out _);
        }

        internal static bool CanSponsor(Kingdom realm, out string preview, out string key,
            out long subject, out long target)
        {
            subject = target = 0;
            key = null;
            preview = "请先在语言页为本国学员拜师。每名学员每年仅受助一次。";
            Lesson course = SponsorCandidate(realm);
            if (course == null) return false;
            Actor pupil = FindSpeaker(course.Student);
            Language language = FindLanguage(course.Target);
            if (pupil == null || language == null) return false;
            subject = course.Native;
            target = course.Student;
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
            string lead = learned > 0 ? "可译 " + learned + " 语 · " : "";
            string state = selected.Active ? NativeOf(selected.Tutor) == selected.Target ? "在学 " : "待换师 " :
                learned == 0 ? "已停课 " : "";
            return lead + state + CK3FolioUI.Short(FindLanguage(selected.Target).name, 8) + " " + selected.Score + "%";
        }
    }
}
