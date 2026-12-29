using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CK3TabletopMod
{
    // No Unity or game references here. The yearly census and the previews use the same rules.
    internal static partial class CK3FaithSystem
    {
        internal const int Capacity = 60, CourtGift = 12, CourtPeace = 4;
        internal const int Heal = 15, Patients = 4, Pilgrims = 3, Renown = 2, PreacherXp = 3;
        internal enum Shrine { Missing, Occupied, Empty, Shared, Home }
        internal enum Rite { Pilgrimage, Alms, Sermon }

        internal static int Treatment(int health, int maximum)
        {
            return health > 0 && health < maximum ? Math.Min(Heal, maximum - health) : 0;
        }

        internal static Shrine ShrineState(bool living, bool occupied, bool congregation, bool stateFaith)
        {
            if (!living) return Shrine.Missing;
            if (occupied) return Shrine.Occupied;
            if (!congregation) return Shrine.Empty;
            return stateFaith ? Shrine.Home : Shrine.Shared;
        }

        internal struct Customs
        {
            internal readonly int Offerings, ShrineGift, HeadGift, Tithe;
            internal readonly bool Charitable, PilgrimFaith, Inclusive, KinOnly;
            internal readonly string Teaching;
            internal readonly int Listeners, Friction;

            internal Customs(string[] doctrines, string[] rules, int tolerance, int zeal,
                int freeAdults, bool hasHead, Shrine shrine)
            {
                string text = Slot(doctrines, 2), worship = Slot(doctrines, 3), spread = Slot(rules, 6);
                Offerings = freeAdults < 1 ? 0 : freeAdults >= 100 ? 3 : freeAdults >= 20 ? 2 : 1;
                ShrineGift = shrine == Shrine.Home ? 2 : shrine == Shrine.Shared ? 1 : 0;
                HeadGift = freeAdults > 0 && hasHead ? 1 : 0;
                Tithe = freeAdults > 0 && Slot(doctrines, 6) == "什一税" ? 1 : 0;
                Teaching = text == "译经" ? text : worship == "礼乐教化" || worship == "冥想" ? worship :
                    spread == "典籍教化" ? spread : null;
                Charitable = worship == "行善济世";
                PilgrimFaith = worship == "朝圣";
                Inclusive = tolerance >= 70;
                KinOnly = spread == "唯限本族";
                Listeners = 1 + (zeal >= 70 ? 1 : 0) + (spread == "积极宣教" ? 1 : 0)
                    + (Slot(doctrines, 4) == "传教热忱" ? 1 : 0);
                Friction = tolerance <= 30 ? 2 : 0;
            }

            private static string Slot(string[] values, int index)
            {
                return values != null && values.Length > index ? values[index] : null;
            }

            internal int Income { get { return Offerings == 0 ? 0 : Offerings + ShrineGift + HeadGift + Tithe; } }
            internal int AnnualXp { get { return Teaching != null ? 4 : 2; } }
            internal int AnnualPeace { get { return Charitable ? 2 : 1; } }
            internal int PilgrimXp { get { return Teaching != null ? 9 : 6; } }
            internal int Relief { get { return Charitable ? 9 : 6; } }

            internal int UnrestAfter(Rite rite, int unrest, int converts)
            {
                if (rite == Rite.Alms) return Math.Max(0, unrest - Relief);
                if (rite == Rite.Sermon && converts > 0) return Math.Min(100, unrest + Friction);
                return unrest;
            }

            internal int Cost(Rite rite)
            {
                switch (rite)
                {
                    case Rite.Pilgrimage: return PilgrimFaith ? 12 : 16;
                    case Rite.Alms: return Charitable ? 9 : 12;
                    case Rite.Sermon: return 10;
                    default: throw new ArgumentOutOfRangeException(nameof(rite));
                }
            }

            internal bool AcceptListener(bool adult, bool sameSpecies, bool sameCulture,
                bool hasReligion, bool protectedPerson)
            {
                return adult && sameSpecies && (!KinOnly || sameCulture) && !hasReligion && !protectedPerson;
            }
        }

        // A faith shares offerings and an assembly across all its cities and realms.
        internal sealed class Treasury
        {
            internal int Incense = 16, LastYear = -1, LastRite = -1;
            internal long HolyCity, Celebrant;
            internal Shrine State;

            internal bool Advance(int year, Customs customs, long seat, Shrine shrine, long celebrant)
            {
                if (year <= LastYear) return false;
                LastYear = year;
                State = shrine;
                HolyCity = seat;
                Celebrant = celebrant;
                // Only the current congregation is known. Never replay years of grants
                // to someone who may have arrived just before this census.
                Incense = Math.Min(Capacity, Incense + customs.Income);
                return true;
            }

            internal bool CanSpend(int year, int cost)
            {
                return year >= LastYear && year > LastRite && cost > 0 && Incense >= cost;
            }

            internal bool Spend(int year, int cost)
            {
                if (!CanSpend(year, cost)) return false;
                Incense -= cost;
                LastRite = year;
                return true;
            }
        }

        internal sealed class Ledger
        {
            internal readonly Dictionary<long, Treasury> Accounts = new Dictionary<long, Treasury>();
            internal readonly Dictionary<long, int> Patrons = new Dictionary<long, int>();

            internal Treasury Get(long id)
            {
                Treasury fund;
                if (!Accounts.TryGetValue(id, out fund)) Accounts[id] = fund = new Treasury();
                return fund;
            }

            internal bool CanDonateThisYear(long realm, int year)
            {
                int last;
                return realm > 0 && year >= 0 &&
                    (!Patrons.TryGetValue(realm, out last) || last < year);
            }

            internal bool CanGive(long realm, int year, Treasury fund, int unrest)
            {
                return CanDonateThisYear(realm, year) && year >= fund.LastYear &&
                    (fund.Incense < Capacity || unrest > 0);
            }

            internal bool Give(long realm, int year, Treasury fund, int unrest)
            {
                if (!CanGive(realm, year, fund, unrest)) return false;
                Patrons[realm] = year;
                fund.Incense = Math.Min(Capacity, fund.Incense + CourtGift);
                return true;
            }

            internal string Save()
            {
                var buffer = new StringBuilder();
                foreach (var pair in Accounts)
                {
                    Treasury f = pair.Value;
                    buffer.AppendFormat(CultureInfo.InvariantCulture, "F|{0}|{1}|{2}|{3}|{4}|{5}|{6}\n",
                        pair.Key, f.Incense, f.LastYear, f.LastRite, f.HolyCity, (int)f.State, f.Celebrant);
                }
                foreach (var pair in Patrons)
                    buffer.AppendFormat(CultureInfo.InvariantCulture, "G|{0}|{1}\n", pair.Key, pair.Value);
                return buffer.ToString();
            }

            internal static Ledger Read(string raw, int year)
            {
                var result = new Ledger();
                if (string.IsNullOrEmpty(raw)) return result;
                foreach (string line in raw.Split('\n'))
                {
                    string[] p = line.Split('|');
                    long id;
                    int when, status;
                    if (p.Length < 3 || !long.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out id)
                        || id <= 0) continue;
                    if (p[0] == "G" && p.Length == 3 && Number(p[2], 0, year, out when) && when == year)
                        result.Patrons[id] = when;
                    if (p[0] != "F" || p.Length != 8) continue;
                    var f = new Treasury();
                    if (!Number(p[2], 0, Capacity, out f.Incense) || !Number(p[3], -1, year, out f.LastYear)
                        || !Number(p[4], -1, year, out f.LastRite)
                        || !long.TryParse(p[5], NumberStyles.None, CultureInfo.InvariantCulture, out f.HolyCity)
                        || !Number(p[6], 0, (int)Shrine.Home, out status)
                        || !long.TryParse(p[7], NumberStyles.None, CultureInfo.InvariantCulture, out f.Celebrant)
                        || (f.HolyCity == 0) != (status == (int)Shrine.Missing)) continue;
                    f.State = (Shrine)status;
                    result.Accounts[id] = f;
                }
                return result;
            }

            private static bool Number(string value, int low, int high, out int number)
            {
                return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out number)
                    && number >= low && number <= high;
            }
        }
    }
}
