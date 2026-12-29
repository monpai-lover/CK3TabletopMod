using System;
using System.Text;
using System.Globalization;

namespace CK3TabletopMod
{
    public sealed class LordSuccessionCard
    {
        public string OldRulerName;
        public int ReignYears;
        public int OldKills;
        public string NewRulerName;
        public string RealmTitle;
        public string GovLabel;
    }

    // Distinguish the published terms of an offer from the amounts the current
    // ruler can actually receive. All personal cases use the same limits.
    internal struct LordEventDelta
    {
        internal int Gold, Prestige, Stress, Mandate, Health;

        internal bool BenefitsRuler
        {
            get { return Gold > 0 || Prestige > 0 || Stress < 0 || Mandate > 0 || Health > 0; }
        }
    }

    internal sealed class LordEventEffect
    {
        internal readonly int Gold, Prestige, Stress, Mandate, Recruits;
        internal readonly bool Heal;
        internal readonly string Trait;
        internal int Cost { get { return Math.Max(0, -Gold); } }

        internal LordEventEffect(int gold = 0, int prestige = 0, int stress = 0, int mandate = 0,
            int recruits = 0, bool heal = false, string trait = null)
        {
            Gold = gold;
            Prestige = prestige;
            Stress = stress;
            Mandate = mandate;
            Recruits = recruits;
            Heal = heal;
            Trait = trait;
        }

        private static int Limit(int current, int delta, int ceiling)
        {
            int before = Math.Min(ceiling, Math.Max(0, current));
            return Math.Min(ceiling, Math.Max(0, before + delta)) - before;
        }

        internal LordEventDelta Project(int gold, int prestige, int stress, int mandate, int health, int maxHealth)
        {
            return new LordEventDelta
            {
                Gold = Gold < 0 ? Gold : Limit(gold, Gold, 99999),
                Prestige = Limit(prestige, Prestige, 99999),
                Stress = Limit(stress, Stress, 100),
                Mandate = Limit(mandate, Mandate, 100),
                Health = Heal && health > 0 && health < maxHealth ? maxHealth - health : 0
            };
        }
    }

    internal static class CK3LordEventRules
    {
        // The row index is the event ID in existing .wbox saves. Keep it stable.
        private static readonly LordEventEffect[,] Offers =
        {
            { new LordEventEffect(prestige:60, stress:10, trait:"brave"), new LordEventEffect(gold:-20, mandate:8) },
            { new LordEventEffect(prestige:80, mandate:6), new LordEventEffect(gold:75, stress:-5) },
            { new LordEventEffect(gold:-25, stress:-30), new LordEventEffect(prestige:45, stress:14, mandate:5) },
            { new LordEventEffect(gold:-45, mandate:12), new LordEventEffect(prestige:70, stress:12) },
            { new LordEventEffect(gold:90), new LordEventEffect(gold:-30, prestige:65, stress:-10, trait:"wise") },
            { new LordEventEffect(prestige:40, mandate:10), new LordEventEffect(gold:65) },
            { new LordEventEffect(stress:-12, mandate:12), new LordEventEffect(gold:80, prestige:25) },
            { new LordEventEffect(prestige:55, stress:10), new LordEventEffect(gold:-35, stress:-12) },
            { new LordEventEffect(gold:-50, prestige:50, mandate:16), new LordEventEffect(gold:20, prestige:-20) },
            { new LordEventEffect(gold:-35, prestige:90, heal:true), new LordEventEffect(gold:-45, recruits:6) },
            { new LordEventEffect(gold:-30, mandate:14), new LordEventEffect(prestige:55, stress:-8) },
            { new LordEventEffect(gold:-30, prestige:85, mandate:6), new LordEventEffect(gold:50, prestige:20) },
            { new LordEventEffect(gold:-45, recruits:8), new LordEventEffect(prestige:30, mandate:5) },
            { new LordEventEffect(gold:-25, stress:-28, heal:true), new LordEventEffect(prestige:55, mandate:6) },
            { new LordEventEffect(gold:-45, prestige:110), new LordEventEffect(stress:-10, mandate:10) },
            { new LordEventEffect(gold:110, stress:8), new LordEventEffect(gold:55, prestige:30) }
        };

        internal static int Count { get { return Offers.GetLength(0); } }

        internal static LordEventEffect Offer(int id, int index)
        {
            return id >= 0 && id < Count && (uint)index < 2 ? Offers[id, index] : null;
        }

        internal static bool NeedsCapital(int id)
        {
            return Offer(id, 0)?.Recruits > 0 || Offer(id, 1)?.Recruits > 0;
        }

        internal static int Weight(int id, int last, bool atWar, bool cold, bool boats, bool canRecruit,
            int stress, int mandate)
        {
            if (id < 0 || id >= Count || id == last || (NeedsCapital(id) && !canRecruit)) return 0;
            if (id == 0 || id == 1) return atWar ? 2 : 0;
            if (id == 8) return cold ? 3 : 0;
            if (id == 15 && !boats) return 0;
            if ((id == 2 || id == 13) && stress >= 55) return 2;
            if ((id == 3 || id == 10) && mandate < 55) return 2;
            return id == 12 && atWar ? 2 : 1;
        }

        internal static string WriteEvent(long realm, long ruler, int id, int year, long capital)
        {
            return realm + "|" + ruler + "|" + id + "|" + year + "|" + capital;
        }

        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        private static bool ReadNumber(string token, out int value)
        {
            return int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        }

        private static bool ReadId(string token, out long value)
        {
            return long.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        }

        private static bool Owner(string[] fields, long realm, long ruler)
        {
            return realm > 0 && ruler > 0 && ReadId(fields[0], out long kingdom) && kingdom == realm &&
                ReadId(fields[1], out long actor) && actor == ruler;
        }

        internal static bool ReadEvent(string text, long realm, long ruler, int id, int now, out int year, out long capital)
        {
            year = 0;
            capital = 0;
            if (string.IsNullOrEmpty(text) || text.Length > 128 || id < 0 || id >= Count) return false;
            string[] fields = text.Split('|');
            if (fields.Length != 5 || !Owner(fields, realm, ruler) || !ReadNumber(fields[2], out int stored) ||
                stored != id || !ReadNumber(fields[3], out int issued) || issued > now ||
                !ReadId(fields[4], out long city) || (!NeedsCapital(id) && city != 0)) return false;
            year = issued;
            capital = city;
            return true;
        }

        private static string Encode(string text)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(text ?? string.Empty));
        }

        private static string Decode(string text)
        {
            return Utf8.GetString(Convert.FromBase64String(text));
        }

        internal static string WriteSuccession(long realm, long ruler, LordSuccessionCard card)
        {
            if (card == null) return string.Empty;
            return realm + "|" + ruler + "|" + card.ReignYears + "|" + card.OldKills + "|" +
                Encode(card.OldRulerName) + "|" + Encode(card.NewRulerName) + "|" +
                Encode(card.RealmTitle) + "|" + Encode(card.GovLabel);
        }

        internal static LordSuccessionCard ReadSuccession(string text, long realm, long ruler)
        {
            if (string.IsNullOrEmpty(text) || text.Length > 65536) return null;
            string[] fields = text.Split('|');
            if (fields.Length != 8 || !Owner(fields, realm, ruler) ||
                !ReadNumber(fields[2], out int years) || years == 0 ||
                !ReadNumber(fields[3], out int kills)) return null;
            try
            {
                return new LordSuccessionCard
                {
                    OldRulerName = Decode(fields[4]), NewRulerName = Decode(fields[5]),
                    RealmTitle = Decode(fields[6]), GovLabel = Decode(fields[7]),
                    ReignYears = years, OldKills = kills
                };
            }
            catch (FormatException) { return null; }
            catch (DecoderFallbackException) { return null; }
        }
    }
}
