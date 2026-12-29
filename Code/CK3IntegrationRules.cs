using System;

namespace CK3TabletopMod
{
    // A local craft travels separately from changes of civic culture. Each city
    // earns progress towards a particular culture, never towards an empty slot
    // that can instantly convert a town to whichever conqueror arrives next.
    internal static class CK3IntegrationRules
    {
        internal const int Integrate = 0, Autonomy = 1, Resettle = 2;
        internal const int MarriageBonus = 4;

        // Preview the next year. At settlement the year just ended, so the
        // start date earns nothing and the final year still gets its bonus.
        internal static int MarriageYears(int start, int end, int year, bool settling)
        {
            long from = (long)year - (settling ? 1 : 0);
            return from < start || from >= end ? 0 : (int)Math.Min(int.MaxValue, end - from);
        }

        internal static int Progress(int saved, long from, long to, long local, long destination)
        {
            if (local <= 0 || destination <= 0 || local == destination) return 0;
            // A v1 city had a percentage only. Adopt that once on its next survey.
            if ((from != 0 || to != 0) && (from != local || to != destination)) return 0;
            return Math.Max(0, Math.Min(100, saved));
        }

        internal static readonly int MaxSpeed = Annual(Resettle, false, true, true, 100, true, true, 1).Total;

        internal struct Rate
        {
            internal int Basis, Script, Academy, Literacy, Affinity, Capital, MarriageYears;
            internal int Marriage { get { return MarriageYears > 0 ? MarriageBonus : 0; } }
            internal int Total { get { return Basis + Script + Academy + Literacy + Affinity + Capital + Marriage; } }

            internal int YearsLeft(int progress)
            {
                int speed = Total;
                if (speed == 0) return 0;
                int remaining = Math.Max(1, 100 - Math.Max(0, progress));
                int years = (remaining + speed - 1) / speed;
                if (Marriage == 0 || years <= MarriageYears) return years;
                remaining -= MarriageYears * speed;
                int normal = speed - Marriage;
                return MarriageYears + (remaining + normal - 1) / normal;
            }
        }

        // Same-city comparison uses a single observation. Re-evaluate only
        // the proposed policy, including when the current one is autonomy.
        internal struct Factors
        {
            internal bool Occupied, Phonetic, Schools, SharedCircle, Capital, Lenient;
            internal int Literacy, MarriageYears;

            internal Rate Under(int policy)
            {
                return Annual(policy, Occupied, Phonetic, Schools, Literacy, SharedCircle, Capital, MarriageYears);
            }

            internal Projection Forecast(int policy, int progress, int residents, int members, int speakers, bool official)
            {
                Rate rate = Under(policy);
                return new Projection
                {
                    Speed = rate.Total,
                    Years = rate.YearsLeft(progress),
                    CulturalUnrest = ForeignUnrest(policy, SharedCircle, Lenient),
                    Residents = rate.Total > 0 ? Needed(residents, members) : 0,
                    Languages = rate.Total > 0 && policy == Resettle && official ? Needed(residents, speakers) : 0
                };
            }
        }

        internal struct Projection
        {
            internal int Speed, Years, CulturalUnrest, Residents, Languages;
        }

        // This is the cultural difference component of annual unrest. It is
        // independent of occupation, public order, religion and food supply.
        internal static int ForeignUnrest(int policy, bool sharedCircle, bool lenient)
        {
            int penalty = sharedCircle ? 3 : 7;
            if (policy == Autonomy) penalty = Math.Max(1, penalty / 2 - 1);
            else if (policy == Resettle) penalty += 5;
            return lenient ? Math.Max(0, penalty - 4) : penalty;
        }

        internal static Rate Annual(int policy, bool occupied, bool phonetic, bool schools,
            int literacy, bool sharedCircle, bool capital, int marriageYears = 0)
        {
            if (occupied || (policy != Integrate && policy != Resettle)) return default(Rate);
            return new Rate
            {
                Basis = policy == Resettle ? 15 : 6,
                Script = phonetic ? 3 : 0,
                Academy = schools ? 3 : 0,
                Literacy = literacy >= 60 ? 2 : 0,
                Affinity = sharedCircle ? 4 : 0,
                Capital = capital ? 6 : 0,
                MarriageYears = Math.Max(0, marriageYears)
            };
        }

        // Aim for a local majority of around 70% including people already in the
        // destination culture. A hamlet no longer converts eight people by default.
        internal static int Needed(int residents, int already)
        {
            if (residents <= 0) return 0;
            int target = Math.Max(residents / 2 + 1, (int)((7L * residents + 5) / 10));
            return Math.Max(0, target - Math.Max(0, already));
        }
    }
}
