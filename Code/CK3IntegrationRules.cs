using System;

namespace CK3TabletopMod
{
    // A local craft travels separately from changes of civic culture. Each city
    // earns progress towards a particular culture, never towards an empty slot
    // that can instantly convert a town to whichever conqueror arrives next.
    internal static class CK3IntegrationRules
    {
        internal const int Integrate = 0, Autonomy = 1, Resettle = 2;

        internal static int Progress(int saved, long from, long to, long local, long destination)
        {
            if (local <= 0 || destination <= 0 || local == destination) return 0;
            // A v1 city had a percentage only. Adopt that once on its next survey.
            if ((from != 0 || to != 0) && (from != local || to != destination)) return 0;
            return Math.Max(0, Math.Min(100, saved));
        }

        internal struct Rate
        {
            internal int Basis, Script, Academy, Literacy, Affinity, Capital;
            internal int Total { get { return Basis + Script + Academy + Literacy + Affinity + Capital; } }

            internal int YearsLeft(int progress)
            {
                return Total == 0 ? 0 : Math.Max(1, (100 - progress + Total - 1) / Total);
            }
        }

        internal static Rate Annual(int policy, bool occupied, bool phonetic, bool schools,
            int literacy, bool sharedCircle, bool capital)
        {
            if (occupied || (policy != Integrate && policy != Resettle)) return default(Rate);
            return new Rate
            {
                Basis = policy == Resettle ? 15 : 6,
                Script = phonetic ? 3 : 0,
                Academy = schools ? 3 : 0,
                Literacy = literacy >= 60 ? 2 : 0,
                Affinity = sharedCircle ? 4 : 0,
                Capital = capital ? 6 : 0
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
