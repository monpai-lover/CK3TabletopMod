using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CK3TabletopMod
{
    // All dates, petition priorities, prices and consequences are shared by the
    // court, its previews, and the headless rules tests. Enum values are saved.
    internal static partial class CK3CourtDocket
    {
        internal enum Cause { Hunger, Canal, Muster, Testimony, Market, Apprentices }
        internal enum Seal { Assent, Alternative, Defer, Expire, Withdraw, Patron }
        internal enum Office { Printing, Translation, Exchange, Worship }

        internal const int MaxPending = 3, MaxHistory = 8, MaxGold = 99999;
        private const int Subjects = 6, Offices = 4, RepeatYears = 3;
        private static readonly int[] Prices = { 16, 10, 14, 12 };

        internal static int Places(Cause cause)
        {
            return cause == Cause.Hunger ? 6 : cause == Cause.Muster ? 5 : 4;
        }

        // Food goes to the least nourished, stipends to the poorest and a
        // tax to the wealthiest. Stable IDs break ties across saves.
        internal static bool Precedes(Cause cause, float score, long id, float otherScore, long otherId)
        {
            if (score == otherScore) return id < otherId;
            return cause == Cause.Market ? score > otherScore : score < otherScore;
        }

        internal struct District
        {
            internal long City, Neighbour, HomeSpeech, CourtSpeech, Interpreter;
            internal bool RoyalInterpreter, PurseFull;
            internal int Unrest, OtherUnrest, Hungry, Soldiers, Traders, Pupils, Comprehension;
            internal bool War;

            // Select by need. A capital does not automatically outrank its provinces.
            internal int Priority(Cause cause)
            {
                if (City <= 0) return 0;
                switch (cause)
                {
                    case Cause.Hunger: return Hungry > 0 ? 100 + Math.Min(20, Hungry) : 0;
                    case Cause.Canal:
                        return Neighbour > 0 && Neighbour != City && Unrest >= 15 && Unrest - OtherUnrest >= 10
                            ? 70 + (Unrest - OtherUnrest) / 4 : 0;
                    case Cause.Muster: return War && Soldiers > 0 ? 60 + Math.Min(9, Soldiers) : 0;
                    case Cause.Testimony:
                        return HomeSpeech > 0 && CourtSpeech > 0 && HomeSpeech != CourtSpeech &&
                            Comprehension >= 0 && Comprehension < 70 && Unrest > 0 ? 50 + Unrest / 10 : 0;
                    case Cause.Market: return Traders > 0 ? 30 + Math.Min(9, Traders) : 0;
                    case Cause.Apprentices: return Pupils > 0 ? 20 + Math.Min(9, Pupils) : 0;
                    default: return 0;
                }
            }

            internal long Partner(Cause cause)
            {
                return cause == Cause.Canal ? Neighbour : cause == Cause.Testimony ? HomeSpeech : 0;
            }
        }

        internal sealed class Petition
        {
            internal readonly Cause Cause;
            internal readonly long City, Partner, Official;
            internal readonly int Filed;
            internal bool Deferred;
            internal long Due { get { return (long)Filed + (Deferred ? 2 : 1); } }

            internal Petition(Cause cause, District city, int year)
            {
                Cause = cause;
                City = city.City;
                Partner = city.Partner(cause);
                Official = cause == Cause.Testimony ? city.CourtSpeech : 0;
                Filed = year;
            }

            // Do not substitute a new neighbour or a new language community after a conquest.
            internal bool StillApplies(District now)
            {
                return City == now.City && Partner == now.Partner(Cause) &&
                    (Cause != Cause.Testimony || Official == now.CourtSpeech) && now.Priority(Cause) > 0;
            }
        }

        internal struct Decision
        {
            internal int Gold, Mandate, Unrest, OtherUnrest;
            internal int People, PayEach, FoodPct, XpEach;
            internal long Interpreter;
            internal string Block;

            private static int Limited(int current, int change)
            {
                return Math.Max(-current, Math.Min(100 - current, change));
            }

            internal static Decision Quote(Cause cause, Seal seal, District town, int mandate, int purse)
            {
                var d = new Decision();
                bool grant = seal == Seal.Assent;
                if (seal == Seal.Defer) d.Mandate = -1;
                else if (seal == Seal.Expire)
                {
                    d.Unrest = cause == Cause.Hunger ? 10 : cause == Cause.Market || cause == Cause.Apprentices ? 4 : 7;
                    d.OtherUnrest = cause == Cause.Canal ? 4 : 0;
                    d.Mandate = cause == Cause.Hunger ? -3 : -1;
                }
                else if (grant || seal == Seal.Alternative)
                {
                    switch (cause)
                    {
                        case Cause.Hunger:
                            d.People = Math.Min(town.Hungry, grant ? Places(cause) : 4);
                            d.FoodPct = grant ? 50 : 25;
                            d.Gold = grant ? -3 * d.People : 0;
                            d.Mandate = grant ? 1 : -2;
                            d.Unrest = grant ? -8 : 3;
                            break;
                        case Cause.Canal:
                            d.Gold = grant ? -14 : 0;
                            d.Unrest = grant ? -12 : -8;
                            d.OtherUnrest = grant ? -4 : 5;
                            break;
                        case Cause.Muster:
                            d.People = Math.Min(town.Soldiers, Places(cause));
                            d.PayEach = grant ? 3 : 0;
                            d.XpEach = grant ? 0 : 8;
                            d.Unrest = grant ? -6 : 5;
                            d.Mandate = grant ? 1 : 0;
                            break;
                        case Cause.Testimony:
                            if (grant)
                            {
                                d.Interpreter = town.Interpreter;
                                if (town.Interpreter == 0)
                                    d.Gold = town.Comprehension >= 40 ? -8 : -14;
                                else if (!town.RoyalInterpreter)
                                {
                                    if (town.PurseFull) d.Block = "通事无法收下全部酬金。";
                                    d.People = 1;
                                    d.PayEach = 8;
                                }
                            }
                            d.Unrest = grant ? -10 : -6;
                            d.Mandate = grant ? 2 : -2;
                            break;
                        case Cause.Market:
                            d.People = grant ? 0 : Math.Min(town.Traders, Places(cause));
                            d.PayEach = grant ? 0 : -3;
                            d.Unrest = grant ? -4 : 6;
                            d.Mandate = grant ? 2 : -1;
                            break;
                        case Cause.Apprentices:
                            d.People = Math.Min(town.Pupils, Places(cause));
                            d.PayEach = grant ? 3 : 0;
                            d.XpEach = grant ? 6 : 3;
                            d.Unrest = grant ? -2 : 2;
                            d.Mandate = grant ? 1 : 0;
                            break;
                    }
                }
                else d.Block = "无此批示。";

                // A grant or a tax is a transfer, never newly minted money.
                d.Gold -= d.People * d.PayEach;
                if (d.Gold < 0 && purse < -d.Gold) d.Block = "私库尚缺 " + (-d.Gold - purse) + " 金。";
                if (d.Gold > 0 && purse > MaxGold - d.Gold) d.Block = "私库已无余地收取这笔税金。";
                if (seal != Seal.Expire && mandate < -d.Mandate) d.Block = "尚缺 " + (-d.Mandate - mandate) + " 点天命。";
                else d.Mandate = Limited(mandate, d.Mandate);
                d.Unrest = Limited(town.Unrest, d.Unrest);
                d.OtherUnrest = Limited(town.OtherUnrest, d.OtherUnrest);
                return d;
            }
        }

        internal struct Minute
        {
            internal int Year;
            internal Seal Seal;
            internal string Text;
        }

        internal struct Destination
        {
            // The two IDs are scoped by office. Printing uses a one-based book number.
            internal long Subject, Target;
            internal bool Valid(Office office)
            {
                return Subject > 0 && Target > 0 && (office != Office.Printing || Target <= ScriptEdition.Count);
            }
        }

        // Names alone cannot distinguish two pupils or towns. A changed benefit,
        // even for the same recipient, deserves another look before any debit.
        internal struct Offer
        {
            internal string Key, Preview;
            internal Destination Visit;
            internal bool Open { get { return !string.IsNullOrEmpty(Key) && !string.IsNullOrEmpty(Preview); } }
            internal bool SameAs(Offer now)
            {
                return Open && now.Key == Key && now.Preview == Preview &&
                    now.Visit.Subject == Visit.Subject && now.Visit.Target == Visit.Target;
            }
        }

        internal sealed class Book
        {
            internal readonly List<Petition> Pending = new List<Petition>(MaxPending);
            internal readonly List<Minute> History = new List<Minute>(MaxHistory);
            internal readonly int[] Filed = { -1, -1, -1, -1, -1, -1 };
            internal int FundYear = -1, FundMask;
            internal readonly Destination[] Visits = new Destination[Offices];
            private bool funding;

            internal bool CanFile(int year)
            {
                if (year < 0 || Pending.Count >= MaxPending) return false;
                foreach (int date in Filed) if (date >= year) return false;
                return true;
            }

            internal void Consider(District town, int year, ref District best, ref Cause cause)
            {
                int priority = best.Priority(cause);
                for (int i = 0; i < Subjects; i++)
                {
                    if (Filed[i] >= 0 && year - Filed[i] < RepeatYears) continue;
                    int next = town.Priority((Cause)i);
                    if (next <= 0 || next < priority || (next == priority && town.City >= best.City)) continue;
                    bool duplicate = false;
                    foreach (Petition item in Pending) if ((int)item.Cause == i) duplicate = true;
                    if (duplicate) continue;
                    best = town;
                    cause = (Cause)i;
                    priority = next;
                }
            }

            internal Petition File(District town, Cause cause, int year)
            {
                if (!CanFile(year) || town.Priority(cause) <= 0) return null;
                int last = Filed[(int)cause];
                if (last >= 0 && year - last < RepeatYears) return null;
                foreach (Petition item in Pending) if (item.Cause == cause) return null;
                var petition = new Petition(cause, town, year);
                Pending.Add(petition);
                Filed[(int)cause] = year;
                return petition;
            }

            internal bool Rule(Petition p, int year, Seal seal)
            {
                if (p == null || !Pending.Contains(p) || year < p.Filed) return false;
                if (seal == Seal.Withdraw) return Pending.Remove(p);
                if (seal == Seal.Expire) return year > p.Due && Pending.Remove(p);
                if (year > p.Due) return false;
                if (seal == Seal.Assent || seal == Seal.Alternative) return Pending.Remove(p);
                if (seal != Seal.Defer || p.Deferred) return false;
                p.Deferred = true;
                return true;
            }

            internal bool Available(Office office, int year)
            {
                return year >= 0 && (uint)office < Offices &&
                    (year > FundYear || (year == FundYear && (FundMask & (1 << (int)office)) == 0));
            }

            // Reserve the slot while the payment and beneficiary are checked
            // together. Reentrant UI callbacks cannot promise the same grant.
            internal bool Fund(Office office, int year, int purse, Func<int, bool> settle)
            {
                if (funding || settle == null || !Available(office, year)) return false;
                int price = Prices[(int)office];
                if (purse < price) return false;
                funding = true;
                try
                {
                    if (!settle(price)) return false;
                    if (FundYear != year)
                    {
                        FundMask = 0;
                        Array.Clear(Visits, 0, Visits.Length);
                    }
                    FundYear = year;
                    FundMask |= 1 << (int)office;
                    return true;
                }
                finally { funding = false; }
            }

            internal void Note(int year, Seal seal, string summary)
            {
                if (History.Count >= MaxHistory) History.RemoveAt(0);
                History.Add(new Minute { Year = year, Seal = seal, Text = summary });
            }
        }

        internal sealed class Ledger
        {
            internal readonly Dictionary<long, Book> Courts = new Dictionary<long, Book>();

            internal Book Get(long id)
            {
                Book book;
                if (!Courts.TryGetValue(id, out book)) Courts.Add(id, book = new Book());
                return book;
            }

            // Only the minutes contain player-controlled text. Encode them independently
            // so renamed towns and malformed entries cannot break pending petitions.
            internal string Save()
            {
                var output = new StringBuilder();
                foreach (var pair in Courts)
                {
                    string id = pair.Key.ToString(CultureInfo.InvariantCulture);
                    Book b = pair.Value;
                    output.AppendFormat(CultureInfo.InvariantCulture, "K|{0}|{1}|{2}", id, b.FundYear, b.FundMask);
                    foreach (int year in b.Filed) output.Append('|').Append(year.ToString(CultureInfo.InvariantCulture));
                    output.Append('\n');
                    // Optional rows let old ledgers retain the same annual limits.
                    for (int i = 0; i < Offices; ++i)
                    {
                        Destination d = b.Visits[i];
                        if ((b.FundMask & (1 << i)) != 0 && d.Valid((Office)i))
                            output.AppendFormat(CultureInfo.InvariantCulture, "V|{0}|{1}|{2}|{3}|{4}\n",
                                id, b.FundYear, i, d.Subject, d.Target);
                    }
                    foreach (Petition p in b.Pending)
                        output.AppendFormat(CultureInfo.InvariantCulture, "P|{0}|{1}|{2}|{3}|{4}|{5}|{6}\n",
                            id, (int)p.Cause, p.City, p.Partner, p.Official, p.Filed, p.Deferred ? 1 : 0);
                    foreach (Minute m in b.History)
                        output.AppendFormat(CultureInfo.InvariantCulture, "H|{0}|{1}|{2}|{3}\n", id,
                            m.Year, (int)m.Seal, Convert.ToBase64String(Encoding.UTF8.GetBytes(m.Text)));
                }
                return output.ToString();
            }

            private static bool Number(string text, int min, int max, out int value)
            {
                return int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value)
                    && value >= min && value <= max;
            }

            private static bool Id(string text, out long value)
            {
                return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
            }

            internal static Ledger Read(string raw, int year)
            {
                var result = new Ledger();
                if (string.IsNullOrEmpty(raw)) return result;
                foreach (string line in raw.Split('\n'))
                {
                    if (line.Length < 5 || line.Length > 1024) continue;
                    string[] f = line.Split('|');
                    long id;
                    int when, kind;
                    if (f.Length < 4 || !Id(f[1], out id) || id <= 0) continue;
                    Book b;
                    if (f[0] == "K" && f.Length == Subjects + 4 && !result.Courts.ContainsKey(id))
                    {
                        b = new Book();
                        if (!Number(f[2], -1, year, out b.FundYear) || !Number(f[3], 0, (1 << Offices) - 1, out b.FundMask)
                            || (b.FundYear < 0) != (b.FundMask == 0)) continue;
                        bool valid = true;
                        for (int i = 0; i < Subjects; i++) valid &= Number(f[4 + i], -1, year, out b.Filed[i]);
                        if (valid) result.Courts.Add(id, b);
                    }
                    else if (result.Courts.TryGetValue(id, out b))
                    {
                        if (f[0] == "V" && f.Length == 6 && Number(f[2], 0, year, out when) && when == b.FundYear &&
                            Number(f[3], 0, Offices - 1, out kind) && (b.FundMask & (1 << kind)) != 0)
                        {
                            var d = new Destination();
                            if (Id(f[4], out d.Subject) && Id(f[5], out d.Target) && d.Valid((Office)kind) &&
                                b.Visits[kind].Subject == 0) b.Visits[kind] = d;
                        }
                        else if (f[0] == "P" && f.Length == 8 && b.Pending.Count < MaxPending)
                        {
                            var town = new District();
                            if (!Number(f[2], 0, Subjects - 1, out kind) || !Id(f[3], out town.City) || town.City <= 0 ||
                                !Id(f[4], out town.Neighbour) || !Id(f[5], out town.CourtSpeech) ||
                                !Number(f[6], 0, year, out when) || when != b.Filed[kind] ||
                                (f[7] != "0" && f[7] != "1")) continue;
                            Cause cause = (Cause)kind;
                            town.HomeSpeech = town.Neighbour;
                            if ((cause == Cause.Canal || cause == Cause.Testimony) != (town.Neighbour > 0) ||
                                (cause == Cause.Testimony) != (town.CourtSpeech > 0) ||
                                (cause == Cause.Canal && town.Neighbour == town.City) ||
                                (cause == Cause.Testimony && town.HomeSpeech == town.CourtSpeech)) continue;
                            bool duplicate = false;
                            foreach (Petition p in b.Pending) if (p.Filed == when || p.Cause == cause) duplicate = true;
                            if (!duplicate) b.Pending.Add(new Petition(cause, town, when) { Deferred = f[7] == "1" });
                        }
                        else if (f[0] == "H" && f.Length == 5 && Number(f[2], 0, year, out when) &&
                            Number(f[3], 0, (int)Seal.Patron, out kind))
                        {
                            string text;
                            try { text = Encoding.UTF8.GetString(Convert.FromBase64String(f[4])); }
                            catch (FormatException) { continue; }
                            if (text.Length > 0 && text.Length <= 200) b.Note(when, (Seal)kind, text);
                        }
                    }
                }
                return result;
            }
        }
    }
}
