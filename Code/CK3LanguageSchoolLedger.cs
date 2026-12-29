using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CK3TabletopMod
{
    /// <summary>
    /// Secondary language skills belong to an individual. Changing teachers or
    /// stopping a course never changes a WorldBox unit's primary language.
    /// </summary>
    internal sealed class CK3LanguageSchoolLedger
    {
        internal const int InterpreterLevel = 60;
        internal const int PracticeGain = 5;
        internal const int SponsorGain = 15;
        internal const int Capacity = 384;
        internal const int LocalLimit = 96;

        internal sealed class Lesson
        {
            internal long Student, Native, Target, Tutor;
            internal int Score, LastYear, PracticeYear = -1, SponsorYear = -1;
            // Local is the original saved flag for civic recruitment. Both
            // same-town and cross-town exchanges use that shared allowance.
            internal bool Local, FormerNative;
            internal bool Active { get { return Tutor > 0 && Score < 100; } }
        }

        private readonly List<Lesson> lessons = new List<Lesson>();
        private readonly int[] gains = new int[Capacity];
        // Native language assignments also run for every new unit. Keep an
        // index only for people with an active, paused or completed course.
        private readonly Dictionary<long, long> primaryByStudent = new Dictionary<long, long>();
        // Hot diplomacy queries only visit interpreters for the relevant languages.
        private readonly Dictionary<long, Dictionary<long, List<Lesson>>> interpreters =
            new Dictionary<long, Dictionary<long, List<Lesson>>>();
        // For two learned tongues intersect the people who know both. Storing
        // every combination of a polyglot's languages would be quadratic.
        private readonly Dictionary<long, Dictionary<long, Lesson>> qualified =
            new Dictionary<long, Dictionary<long, Lesson>>();
        internal IReadOnlyList<Lesson> Lessons { get { return lessons; } }
        internal int LastExchangeYear = -1;

        internal static int SyntaxBonus(int nativeStyle, int targetStyle)
        {
            if (nativeStyle == targetStyle) return 4;
            return CK3LanguageExamples.Model(nativeStyle).Order == CK3LanguageExamples.Model(targetStyle).Order ? 2 : 0;
        }

        internal static int Rate(int intellect, int diplomacy, int nativeStyle, int targetStyle, bool sameCity, int editions)
        {
            return 8 + Math.Min(5, Math.Max(0, intellect / 4)) + Math.Min(5, Math.Max(0, diplomacy / 4))
                + SyntaxBonus(nativeStyle, targetStyle) + (sameCity ? 2 : 0)
                + Math.Min(CK3LanguageExamples.TopicCount, Math.Max(0, editions));
        }

        // Completed and paused skills still count towards teaching.
        internal static int SupportAt(int score)
        {
            return score >= InterpreterLevel ? 3 : score >= 25 ? 2 : 0;
        }

        internal int TutorSupport(long tutor, long pupilLanguage)
        {
            return SupportAt(Find(tutor, pupilLanguage)?.Score ?? 0);
        }

        internal struct StudyPlan
        {
            internal int Next, InterpreterIn, FluentIn;

            internal int Credit(int score, int gain, int year)
            {
                int total = Math.Min(100, score + gain);
                if (year == 1) Next = total;
                if (score < InterpreterLevel && total >= InterpreterLevel) InterpreterIn = year;
                if (score < 100 && total == 100) FluentIn = year;
                return total;
            }
        }

        // Project both seats from the same start-of-year scores as Advance.
        // Rates exclude each other's support. One partner can continue to
        // teach after graduating. No simulated lessons enter the register.
        internal static void ProjectExchange(int first, int second, int baseFirst, int baseSecond,
            out StudyPlan a, out StudyPlan b)
        {
            a = new StudyPlan { Next = first };
            b = new StudyPlan { Next = second };
            if (baseFirst <= 0 || baseSecond <= 0) return;
            for (int year = 1; year <= 100 && (first < 100 || second < 100); ++year)
            {
                int gainA = baseFirst + SupportAt(second);
                int gainB = baseSecond + SupportAt(first);
                first = a.Credit(first, gainA, year);
                second = b.Credit(second, gainB, year);
            }
        }

        internal static string Rank(int score)
        {
            return score >= 100 ? "精通" : score >= InterpreterLevel ? "通事" : score >= 25 ? "会话" : "入门";
        }

        internal static int Opinion(int score)
        {
            return score >= 100 ? 6 : score >= InterpreterLevel ? 3 : 0;
        }

        internal static int Communication(int baseline, int score, ref string reason)
        {
            if (score < InterpreterLevel || baseline >= score) return baseline;
            reason = score >= 100 ? "精通口译" : "通事传译";
            return score;
        }

        internal Lesson Find(long student, long target)
        {
            foreach (Lesson course in lessons)
                if (course.Student == student && course.Target == target) return course;
            return null;
        }

        internal Lesson Current(long student)
        {
            foreach (Lesson course in lessons)
                if (course.Student == student && course.Active) return course;
            return null;
        }

        // Automatic exchanges only recruit newcomers. A teacher appointed
        // by the player may have no course of their own yet.
        internal bool AvailableForExchange(long person)
        {
            if (person <= 0) return false;
            foreach (Lesson course in lessons)
                if (course.Student == person || course.Tutor == person) return false;
            return true;
        }

        internal bool HasLocalPlaces()
        {
            if (lessons.Count + 2 > Capacity) return false;
            int localCount = 0;
            foreach (Lesson course in lessons)
                if (course.Local) ++localCount;
            return localCount + 2 <= LocalLimit;
        }

        private bool CanLearn(long student, long target)
        {
            Lesson row = Find(student, target);
            return Current(student) == null && (row == null || row.Score < 100);
        }

        // Validate both seats before changing either one. Never evict a learner to
        // accommodate an automatic pairing. Local study only recruits newcomers.
        internal bool Begin(long student, long native, long tutor, long target, int year,
            bool mutual, bool local, out string message)
        {
            if (student <= 0 || tutor <= 0 || student == tutor || native <= 0 || target <= 0 || native == target || year < 0)
            {
                message = "请选择母语不同的两人。";
                return false;
            }
            if (local && (!mutual || year <= LastExchangeYear || !HasLocalPlaces() ||
                !AvailableForExchange(student) || !AvailableForExchange(tutor)))
            {
                message = "本年民间互教未能成班。";
                return false;
            }
            if (!CanLearn(student, target) || (mutual && !CanLearn(tutor, native)))
            {
                message = "学员正在修习另一门语言，或已精通该语。";
                return false;
            }
            int seats = (Find(student, target) == null ? 1 : 0) + (mutual && Find(tutor, native) == null ? 1 : 0);
            if (lessons.Count + seats > Capacity)
            {
                message = "译馆名册已满。";
                return false;
            }

            StartOne(student, native, tutor, target, year, local);
            if (mutual) StartOne(tutor, target, student, native, year, local);
            if (local) LastExchangeYear = year;
            message = mutual ? "两人已结伴互教，分别研习对方的母语。" : "已拜师，来年结算进度。";
            return true;
        }

        private void StartOne(long student, long native, long tutor, long target, int year, bool local)
        {
            Lesson course = Find(student, target);
            bool changed = course != null && course.Native != native;
            if (course == null)
            {
                course = new Lesson { Student = student, Target = target };
                lessons.Add(course);
            }
            course.Native = native;
            course.Tutor = tutor;
            course.LastYear = year;
            course.Local = local;
            if (changed) Reindex();
            else RememberPrimary(course);
        }

        internal void Pause(Lesson course)
        {
            if (course == null || !course.Active) return;
            course.Tutor = 0;
            course.Local = false;
        }

        // Replace an unavailable teacher in place. Retain this year's answer,
        // grant and score, and never credit the replacement for time off.
        internal bool ReplaceTutor(Lesson course, long tutor, int year)
        {
            if (course == null || !course.Active || year < course.LastYear || tutor <= 0 ||
                tutor == course.Tutor || tutor == course.Student || Current(course.Student) != course) return false;
            course.Tutor = tutor;
            course.LastYear = year;
            course.Local = false;
            return true;
        }

        internal bool Practice(Lesson course, int year, bool correct)
        {
            if (course == null || !course.Active || year < course.LastYear || year <= course.PracticeYear) return false;
            course.PracticeYear = year;
            if (correct) Add(course, PracticeGain);
            return true;
        }

        internal bool CanSponsor(Lesson course, int year)
        {
            if (course == null || !course.Active || year < course.LastYear) return false;
            foreach (Lesson other in lessons)
                if (other.Student == course.Student && other.SponsorYear >= year) return false;
            return true;
        }

        internal bool Sponsor(Lesson course, int year)
        {
            if (!CanSponsor(course, year)) return false;
            course.SponsorYear = year;
            Add(course, SponsorGain);
            return true;
        }

        private void Add(Lesson course, int amount)
        {
            int old = course.Score;
            course.Score = Math.Min(100, course.Score + amount);
            if (course.Score == 100) course.Tutor = 0;
            if (old < InterpreterLevel && course.Score >= InterpreterLevel) Index(course);
        }

        // Assimilation may make a course's target the speaker's new primary
        // language. Reuse that same seat for the old native tongue. A third
        // language keeps its score, teacher and source-independent cooldowns.
        private bool ChangePrimary(Lesson course, long native, int year, Func<long, bool> languageAlive)
        {
            // At most one seat stands in for a learned language that is now
            // primary. If the next primary is unstudied, restore that learned
            // language in place of the temporary former native. If it was
            // studied, rotate its own seat and leave the temporary one alone.
            long previous = course.Native;
            bool rotate = course.Target == native || (course.FormerNative && Find(course.Student, native) == null);
            // Finish the native lookup before mutating the seat so an
            // interrupted world update can be retried during the annual tick.
            bool keep = !rotate || course.SponsorYear >= year || languageAlive(previous);
            course.Native = native;
            if (!rotate) return true;
            bool hasFormer = false;
            foreach (Lesson known in lessons)
            {
                if (known.Student != course.Student || !known.FormerNative) continue;
                known.Native = native;
                hasFormer = true;
                break;
            }
            if (!keep) return false;
            Lesson retained = Find(course.Student, previous) ?? course;
            retained.Target = previous;
            retained.Tutor = 0;
            retained.Score = 100;
            retained.FormerNative = !hasFormer;
            retained.SponsorYear = Math.Max(retained.SponsorYear, course.SponsorYear);
            return retained == course;
        }

        private void RememberPrimary(Lesson row)
        {
            // Older saves may contain different primary languages for the
            // same pupil. A zero marker makes the next observation repair all.
            long existing;
            primaryByStudent[row.Student] = primaryByStudent.TryGetValue(row.Student, out existing) &&
                existing != row.Native ? 0 : row.Native;
        }

        internal bool NeedsPrimarySync(long student, long native)
        {
            long recorded;
            return native > 0 && primaryByStudent.TryGetValue(student, out recorded) && recorded != native;
        }

        // Reconcile the native setter and any later UI observations without
        // awarding time or consuming the year's exam or sponsorship.
        internal void SyncPrimary(long student, long native, int year, Func<long, bool> languageAlive)
        {
            if (!NeedsPrimarySync(student, native)) return;
            // A city's resettlement can change many residents at once. Avoid
            // rebuilding every other interpreter's records for each setter.
            // Detach all of this person's entries first, since ChangePrimary
            // can rotate or merge a second seat belonging to the same pupil.
            foreach (Lesson row in lessons)
                if (row.Student == student && row.Score >= InterpreterLevel) Unindex(row);
            try
            {
                for (int i = lessons.Count - 1; i >= 0; --i)
                {
                    Lesson row = lessons[i];
                    if (row.Student != student || row.Native == native) continue;
                    if (!ChangePrimary(row, native, year, languageAlive)) lessons.RemoveAt(i);
                }
            }
            finally
            {
                primaryByStudent.Remove(student);
                foreach (Lesson row in lessons)
                {
                    if (row.Student != student) continue;
                    RememberPrimary(row);
                    if (row.Score >= InterpreterLevel) Index(row);
                }
            }
        }

        /// <summary>Clean up dead speakers and lost languages before awarding any progress.</summary>
        internal void Advance(int year, Func<long, long> nativeOf, Func<long, bool> languageAlive,
            Func<Lesson, int> annualRate, Action<Lesson, int> onGain)
        {
            bool rebuild = false;
            int earliest = year;
            for (int i = lessons.Count - 1; i >= 0; --i)
            {
                Lesson course = lessons[i];
                long native = nativeOf(course.Student);
                if (native > 0 && native != course.Native)
                {
                    rebuild = true;
                    if (!ChangePrimary(course, native, year, languageAlive))
                    {
                        lessons.RemoveAt(i);
                        continue;
                    }
                }
                if (native == 0 || !languageAlive(course.Target))
                {
                    // A vanished language is unavailable in the UI. Keep
                    // this year's receipt until a migrant's grant expires.
                    if (native != 0 && course.SponsorYear >= year)
                    {
                        course.Tutor = 0;
                        continue;
                    }
                    lessons.RemoveAt(i);
                    rebuild = true;
                    continue;
                }
                // A living migrant may temporarily have no primary language.
                // Do not forget their education or backfill the missing year.
                if (native < 0)
                {
                    course.LastYear = Math.Max(year, course.LastYear);
                    continue;
                }
                if (!course.Active) continue;
                long spoken = nativeOf(course.Tutor);
                if (spoken != course.Target)
                {
                    if (spoken < 0) course.LastYear = Math.Max(year, course.LastYear);
                    else course.Tutor = 0;
                    continue;
                }
                earliest = Math.Min(earliest, course.LastYear);
            }
            if (rebuild) Reindex();

            // Assess both sides of an exchange before either receives credit.
            // Advance skipped years in order so newly conversational tutors help
            // from the following year. Even one point per year saturates by 100.
            for (int previous = Math.Max(year - 100, earliest); previous < year; ++previous)
            {
                for (int i = 0; i < lessons.Count; ++i)
                {
                    Lesson course = lessons[i];
                    if (!course.Active || course.LastYear > previous) continue;
                    gains[i] = Math.Max(0, Math.Min(100, annualRate(course)));
                }
                for (int i = 0; i < lessons.Count; ++i)
                {
                    Lesson course = lessons[i];
                    if (!course.Active || course.LastYear > previous) continue;
                    int old = course.Score;
                    course.LastYear = previous + 1;
                    Add(course, gains[i]);
                    if (onGain != null && course.Score > old) onGain(course, old);
                }
            }
        }

        internal IReadOnlyList<Lesson> Interpreters(long native, long target)
        {
            Dictionary<long, List<Lesson>> destinations;
            List<Lesson> list;
            return interpreters.TryGetValue(native, out destinations) &&
                destinations.TryGetValue(target, out list) ? list : null;
        }

        internal Dictionary<long, Lesson> Qualified(long target)
        {
            Dictionary<long, Lesson> people;
            return qualified.TryGetValue(target, out people) ? people : null;
        }

        private void Index(Lesson course)
        {
            Dictionary<long, List<Lesson>> destinations;
            if (!interpreters.TryGetValue(course.Native, out destinations))
                interpreters[course.Native] = destinations = new Dictionary<long, List<Lesson>>();
            List<Lesson> list;
            if (!destinations.TryGetValue(course.Target, out list))
                destinations[course.Target] = list = new List<Lesson>();
            list.Add(course);
            Dictionary<long, Lesson> people;
            if (!qualified.TryGetValue(course.Target, out people))
                qualified[course.Target] = people = new Dictionary<long, Lesson>();
            people[course.Student] = course;
        }

        private void Unindex(Lesson course)
        {
            Dictionary<long, List<Lesson>> destinations = interpreters[course.Native];
            List<Lesson> list = destinations[course.Target];
            list.Remove(course);
            if (list.Count == 0) destinations.Remove(course.Target);
            if (destinations.Count == 0) interpreters.Remove(course.Native);
            Dictionary<long, Lesson> people = qualified[course.Target];
            people.Remove(course.Student);
            if (people.Count == 0) qualified.Remove(course.Target);
        }

        private void Reindex()
        {
            primaryByStudent.Clear();
            interpreters.Clear();
            qualified.Clear();
            foreach (Lesson row in lessons)
            {
                RememberPrimary(row);
                if (row.Score >= InterpreterLevel) Index(row);
            }
        }

        // Only numeric IDs and counters cross the save boundary. Names and
        // portraits are always looked up live, including after a realm change.
        internal string Encode()
        {
            var text = new StringBuilder();
            text.Append(LastExchangeYear.ToString(CultureInfo.InvariantCulture));
            foreach (Lesson row in lessons)
            {
                text.AppendFormat(CultureInfo.InvariantCulture, "\n{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}|{8}",
                    row.Student, row.Native, row.Target, row.Tutor, row.Score, row.LastYear,
                    row.PracticeYear, row.SponsorYear, (row.Local ? 1 : 0) | (row.FormerNative ? 2 : 0));
            }
            return text.ToString();
        }

        internal static CK3LanguageSchoolLedger Decode(string raw, int worldYear)
        {
            var ledger = new CK3LanguageSchoolLedger();
            if (string.IsNullOrEmpty(raw) || raw.Length > 65536) return ledger;
            string[] rows = raw.Split(new[] { '\n' }, Capacity + 1);
            int year;
            if (int.TryParse(rows[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out year) && year >= -1 && year <= worldYear)
                ledger.LastExchangeYear = year;
            for (int i = 1; i < rows.Length; ++i)
            {
                string[] parts = rows[i].Split('|');
                if (parts.Length != 9) continue;
                long[] values = new long[9];
                int j = 0;
                for (; j < values.Length; ++j)
                    if (!long.TryParse(parts[j], NumberStyles.Integer, CultureInfo.InvariantCulture, out values[j])) break;
                if (j != values.Length || values[0] <= 0 || values[1] <= 0 || values[2] <= 0 || values[1] == values[2] ||
                    values[3] < 0 || values[3] == values[0] || values[4] < 0 || values[4] > 100 ||
                    values[5] < 0 || values[5] > worldYear || values[6] < -1 || values[6] > worldYear ||
                    values[7] < -1 || values[7] > worldYear || ledger.Find(values[0], values[2]) != null) continue;
                long tutor = values[4] >= 100 || ledger.Current(values[0]) != null ? 0L : values[3];
                ledger.lessons.Add(new Lesson
                {
                    Student = values[0], Native = values[1], Target = values[2], Tutor = tutor,
                    Score = (int)values[4], LastYear = (int)values[5], PracticeYear = (int)values[6],
                    SponsorYear = (int)values[7], Local = (values[8] & 1) != 0,
                    FormerNative = values[4] == 100 && (values[8] & 2) != 0
                });
            }
            ledger.Reindex();
            return ledger;
        }
    }
}
