using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CK3TabletopMod
{
    // A town can learn one local practice without replacing its people's identity or language.
    internal static partial class CK3CultureExchange
    {
        internal const int CourtProgress = 25;
        internal const int HybridLimit = 3;

        // Append-only save values. Teacher is a city ID, except for Residents (actor ID).
        internal enum Road { Border, Capital, Silk, Residents }
        internal enum Gift { Wheat, Bread, Peace, Coin, School, Drill, Interpreter }

        // Only the weaker station determines the learning pace. The same cutoffs
        // drive the annual simulation and the two endpoints shown on the route.
        internal static int SilkRate(int prosperity)
        {
            return prosperity < 40 ? 6 : prosperity < 80 ? 7 : 8;
        }

        internal static int SilkGoal(int first, int second)
        {
            int rate = SilkRate(Math.Min(first, second));
            return rate == 8 ? 0 : rate == 7 ? 80 : 40;
        }

        internal static Gift LocalGift(string tradition)
        {
            switch (tradition)
            {
                case "水利农耕": return Gift.Wheat;
                case "府兵寓农":
                case "海防船政": return Gift.Bread;
                case "丝路行商":
                case "世家门阀": return Gift.Coin;
                case "科举取士":
                case "书院兴学": return Gift.School;
                case "铁甲重骑": return Gift.Drill;
                case "万国译馆": return Gift.Interpreter;
                default: return Gift.Peace;
            }
        }

        internal struct Lesson
        {
            internal long Town, Host, Origin, Teacher;
            internal string Tradition;
            internal Road Road;
            internal int Progress, LearnedYear;
            internal bool Relay;
            internal bool Learned { get { return Progress == 100; } }

            internal bool SamePractice(Lesson other)
            {
                return Town == other.Town && Host == other.Host && Origin == other.Origin && Tradition == other.Tradition;
            }

            internal bool EarlierThan(Lesson other)
            {
                return other.Town == 0 || LearnedYear < other.LearnedYear ||
                    (LearnedYear == other.LearnedYear && Town < other.Town);
            }

            internal bool Applies(long host, string[] native)
            {
                return Host == host && Origin != host && native != null && !string.IsNullOrEmpty(Tradition) &&
                    Array.IndexOf(native, Tradition) < 0;
            }

            internal Lesson Advance(int delta, int year)
            {
                Lesson changed = this;
                if (!Learned)
                {
                    changed.Progress = Math.Max(0, Math.Min(100, Progress + delta));
                    if (changed.Learned) changed.LearnedYear = year;
                }
                return changed;
            }
        }

        // A confirmation belongs to a particular graduate, owner and traditional slot.
        // The original teacher need not be alive once the town has mastered the craft.
        internal struct Reform
        {
            internal readonly Lesson Study;
            internal readonly long Realm;
            internal readonly int Slot, Count;
            internal readonly string Former;

            internal Reform(Lesson study, long realm, int slot, string former, int count)
            {
                Study = study;
                Realm = realm;
                Slot = slot;
                Former = former;
                Count = count;
            }

            internal bool Matches(Ledger book, long owner, long host, string[] traditions, int count, int year)
            {
                Lesson now;
                return Realm > 0 && Realm == owner && host > 0 && Count == count && count >= 0 && count < HybridLimit &&
                    traditions != null && traditions.Length == 3 && Slot >= 0 && Slot < traditions.Length &&
                    !string.IsNullOrEmpty(Former) && traditions[Slot] == Former && Study.Learned &&
                    Study.Town > 0 && Study.Teacher > 0 && Study.Origin > 0 &&
                    Study.LearnedYear >= 0 && Study.LearnedYear <= year && Study.Applies(host, traditions) &&
                    book.Studies.TryGetValue(Study.Town, out now) && now.Learned && now.SamePractice(Study) &&
                    now.LearnedYear == Study.LearnedYear && now.Teacher == Study.Teacher &&
                    now.Road == Study.Road && now.Relay == Study.Relay;
            }
        }

        internal struct Route
        {
            internal Lesson Study;
            internal long TeacherRealm, TeacherCulture, Interpreter;
            internal int Comprehension;
            internal string Channel;
            internal int Base, Speech, Policy;
            internal bool Merchant, Academy, Unrest, Focused, Occupied;
            internal bool Open { get { return !Study.Learned && !Occupied && Base > 0; } }
            internal int Annual
            {
                get
                {
                    if (Occupied || Study.Learned) return 0;
                    if (!Open) return -5;
                    return Math.Max(1, Base + Speech + Policy + (Merchant ? 2 : 0) + (Academy ? 2 : 0)
                        + (Focused ? 4 : 0) - (Study.Relay ? 2 : 0) - (Unrest ? 2 : 0));
                }
            }

            // A route can transfer progress to a new teacher. A displayed order
            // must not transfer consent to pay or replace a workshop with it.
            internal bool Matches(Route shown)
            {
                return Study.SamePractice(shown.Study) && Study.Road == shown.Study.Road &&
                    Study.Teacher == shown.Study.Teacher && Study.Relay == shown.Study.Relay &&
                    TeacherRealm == shown.TeacherRealm && TeacherCulture == shown.TeacherCulture &&
                    Study.Progress == shown.Study.Progress && Focused == shown.Focused &&
                    Interpreter == shown.Interpreter && Comprehension == shown.Comprehension &&
                    Occupied == shown.Occupied && Annual == shown.Annual;
            }

            internal string QuoteKey()
            {
                return Study.Town + "|" + Study.Host + "|" + Study.Origin + "|" + Study.Tradition +
                    "|" + (int)Study.Road + "|" + Study.Teacher + "|" + TeacherRealm + "|" +
                    TeacherCulture + "|" + Study.Relay + "|" + Study.Progress + "|" + Interpreter + "|" + Comprehension;
            }

            // Preserve the subject of an existing apprenticeship. A second teacher of
            // that same tradition can keep it alive if the first border closes.
            internal bool BetterThan(Route other)
            {
                if (Annual != other.Annual) return Annual > other.Annual;
                if (Study.Relay != other.Study.Relay) return !Study.Relay;
                if (Study.Teacher != other.Study.Teacher) return Study.Teacher < other.Study.Teacher;
                return Study.Road < other.Study.Road;
            }

            internal bool FirstForCourt(Route other)
            {
                if (Focused != other.Focused) return Focused;
                if (Study.Progress != other.Study.Progress) return Study.Progress > other.Study.Progress;
                return Study.Town < other.Study.Town;
            }
        }

        internal struct Town
        {
            internal long Id, Realm, Culture;
            internal string[] Traditions;
            internal int PolicyBonus;
            internal bool Merchant, Academy, Occupied, Restless;
        }

        // All towns in a year read the same ledger. New graduates cannot teach until
        // the next year, regardless of the order in World.world.cities.list.
        internal struct Planner
        {
            private readonly Ledger ledger;
            private readonly Town target;
            private readonly bool continuing;
            private readonly List<Route> choices;
            internal Route Current;

            internal Planner(Ledger ledger, Town target, List<Route> choices)
            {
                this.ledger = ledger;
                this.target = target;
                this.choices = choices;
                Lesson previous;
                continuing = ledger.Studies.TryGetValue(target.Id, out previous)
                    && previous.Applies(target.Culture, target.Traditions);
                Current = new Route
                {
                    Study = continuing ? previous : default(Lesson),
                    Focused = ledger.IsFocused(target.Realm, target.Id),
                    Occupied = target.Occupied
                };
            }

            internal bool NeedsTeachers
            {
                get { return !target.Occupied && (!Current.Study.Learned || choices != null); }
            }

            internal bool CanTeach(Town teacher)
            {
                if (!NeedsTeachers || teacher.Occupied || teacher.Id == target.Id) return false;
                Lesson prior;
                return teacher.Culture != target.Culture ||
                    (ledger.Studies.TryGetValue(teacher.Id, out prior) && prior.Learned);
            }

            internal void Offer(Town teacher, Road road, bool hostile, int comprehension, int prosperity,
                long interpreter = 0, string channel = null)
            {
                if (hostile || teacher.Occupied || teacher.Id <= 0 || teacher.Culture <= 0 || teacher.Traditions == null) return;
                bool resident = road == Road.Residents;
                if ((resident || road == Road.Capital) && teacher.Realm != target.Realm) return;
                if (resident)
                {
                    if (!NeedsTeachers || teacher.Culture == target.Culture) return;
                }
                else if (!CanTeach(teacher)) return;
                var offer = new Route
                {
                    TeacherRealm = teacher.Realm, TeacherCulture = teacher.Culture,
                    Interpreter = interpreter, Comprehension = comprehension, Channel = channel,
                    Base = road == Road.Capital ? 4 : road == Road.Silk ? SilkRate(prosperity) : 5,
                    Speech = comprehension >= 65 ? 2 : comprehension >= 35 ? 1 : 0,
                    Merchant = teacher.Merchant, Academy = target.Academy, Unrest = target.Restless,
                    Focused = Current.Focused, Policy = target.PolicyBonus,
                    Study = new Lesson { Teacher = teacher.Id, Town = target.Id, Host = target.Culture, Road = road }
                };
                if (teacher.Culture != target.Culture)
                {
                    offer.Study.Origin = teacher.Culture;
                    string[] native = teacher.Traditions;
                    for (int i = 0; i < native.Length; i++)
                    {
                        // Cities along one border need not all adopt the same first skill.
                        offer.Study.Tradition = native[(int)((target.Id % native.Length + i) % native.Length)];
                        Consider(offer);
                    }
                }
                if (resident) return;
                // A neighboring apprentice keeps the original attribution when the
                // teaching town's workshop becomes one of its culture's native skills.
                if (continuing && Current.Study.Relay && Current.Study.Teacher == teacher.Id &&
                    Array.IndexOf(teacher.Traditions, Current.Study.Tradition) >= 0)
                {
                    offer.Study.Origin = Current.Study.Origin;
                    offer.Study.Tradition = Current.Study.Tradition;
                    offer.Study.Relay = true;
                    Consider(offer);
                }
                Lesson prior;
                if (ledger.Studies.TryGetValue(teacher.Id, out prior) && prior.Learned &&
                    prior.Applies(teacher.Culture, teacher.Traditions))
                {
                    offer.Study.Origin = prior.Origin;
                    offer.Study.Tradition = prior.Tradition;
                    offer.Study.Relay = true;
                    Consider(offer);
                }
            }

            private void Consider(Route candidate)
            {
                if (!candidate.Study.Applies(target.Culture, target.Traditions)) return;
                if (choices != null)
                {
                    int i = 0;
                    while (i < choices.Count && choices[i].Study.Tradition != candidate.Study.Tradition) i++;
                    if (i == choices.Count) choices.Add(candidate);
                    else if (candidate.BetterThan(choices[i])) choices[i] = candidate;
                }
                if (continuing && (!candidate.Study.SamePractice(Current.Study) || Current.Study.Learned)) return;
                if (!Current.Open || candidate.BetterThan(Current))
                {
                    candidate.Study.Progress = Current.Study.Progress;
                    Current = candidate;
                }
            }
        }

        // Wire format contains only ids, known tradition keys and integers. City names
        // are resolved live, so renaming a settlement can never break a save.
        internal sealed class Ledger
        {
            internal int Year = -1;
            internal Dictionary<long, Lesson> Studies = new Dictionary<long, Lesson>();
            internal readonly Dictionary<long, long> Focus = new Dictionary<long, long>();
            internal readonly Dictionary<long, int> Sponsored = new Dictionary<long, int>();

            internal bool CanSponsor(long realm, int year)
            {
                int last;
                return !Sponsored.TryGetValue(realm, out last) || last < year;
            }

            internal bool TryFund(long realm, int year, Route route, out Lesson funded)
            {
                funded = route.Study;
                if (!route.Open || !CanSponsor(realm, year)) return false;
                funded = funded.Advance(CourtProgress, year);
                Sponsored[realm] = year;
                Studies[funded.Town] = funded;
                if (funded.Learned && IsFocused(realm, funded.Town)) Focus.Remove(realm);
                return true;
            }

            // Catch up a running study at high simulation speeds. Never credit
            // newly discovered routes for time before we first saw the contact.
            internal Lesson Settle(Route route, int year)
            {
                if (year <= Year) return route.Study;
                int ticks = Year < 0 || route.Study.Progress == 0 ? 1 : Math.Min(100, year - Year);
                return route.Study.Advance(route.Annual * ticks, year);
            }

            internal bool IsFocused(long realm, long town)
            {
                long id;
                return Focus.TryGetValue(realm, out id) && id == town;
            }

            // A culture-wide tradition supersedes the local grant only where it
            // became native. Preserve all other courses and the year's grant limit.
            internal void Integrate(Lesson adopted)
            {
                var retired = new List<long>();
                foreach (var pair in Focus)
                {
                    Lesson local;
                    if (Studies.TryGetValue(pair.Value, out local) && local.Host == adopted.Host &&
                        local.Tradition == adopted.Tradition) retired.Add(pair.Key);
                }
                foreach (long realm in retired) Focus.Remove(realm);
                retired.Clear();
                foreach (Lesson local in Studies.Values)
                    if (local.Host == adopted.Host && local.Tradition == adopted.Tradition) retired.Add(local.Town);
                foreach (long town in retired) Studies.Remove(town);
            }

            internal string Save()
            {
                var buffer = new StringBuilder(64 + 48 * Studies.Count);
                buffer.Append(Year.ToString(CultureInfo.InvariantCulture));
                foreach (var s in Studies.Values)
                    buffer.AppendFormat(CultureInfo.InvariantCulture, "\nT|{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}|{8}",
                        s.Town, s.Host, s.Origin, s.Teacher, s.Tradition, (int)s.Road, s.Progress, s.LearnedYear, s.Relay ? 1 : 0);
                foreach (var pair in Focus)
                    buffer.AppendFormat(CultureInfo.InvariantCulture, "\nF|{0}|{1}", pair.Key, pair.Value);
                foreach (var pair in Sponsored)
                    buffer.AppendFormat(CultureInfo.InvariantCulture, "\nG|{0}|{1}", pair.Key, pair.Value);
                return buffer.ToString();
            }

            private static bool Id(string value, out long id)
            {
                return long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0;
            }

            internal static Ledger Read(string data, string[] traditions, int currentYear)
            {
                var ledger = new Ledger();
                if (string.IsNullOrEmpty(data)) return ledger;
                string[] lines = data.Split('\n');
                int year;
                if (int.TryParse(lines[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out year) &&
                    year >= 0 && year <= currentYear) ledger.Year = year;
                for (int i = 1; i < lines.Length; i++)
                {
                    string[] p = lines[i].Split('|');
                    long id, target;
                    if (p.Length < 3 || !Id(p[1], out id)) continue;
                    if (p[0] == "F" && p.Length == 3 && Id(p[2], out target)) ledger.Focus[id] = target;
                    if (p[0] == "G" && p.Length == 3 && int.TryParse(p[2], out year) && year == currentYear)
                        ledger.Sponsored[id] = year;
                    if (p[0] != "T" || p.Length != 10 || Array.IndexOf(traditions, p[5]) < 0) continue;
                    Lesson s = new Lesson { Town = id, Tradition = p[5], Relay = p[9] == "1" };
                    int road;
                    if (!Id(p[2], out s.Host) || !Id(p[3], out s.Origin) || s.Host == s.Origin ||
                        !Id(p[4], out s.Teacher) ||
                        !int.TryParse(p[6], out road) || road < 0 || road > (int)Road.Residents ||
                        (road == (int)Road.Residents ? s.Relay : s.Teacher == id) ||
                        !int.TryParse(p[7], out s.Progress) || s.Progress < 0 || s.Progress > 100 ||
                        !int.TryParse(p[8], out s.LearnedYear) || s.LearnedYear < 0 || s.LearnedYear > currentYear ||
                        (!s.Learned && s.LearnedYear != 0) || (p[9] != "0" && p[9] != "1")) continue;
                    s.Road = (Road)road;
                    ledger.Studies[id] = s;
                }
                return ledger;
            }
        }
    }
}
