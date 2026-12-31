namespace CK3TabletopMod
{
    // Use the founder stored by Culture.createCulture, not the current owner
    // of a town. A conquest or a migrant must never recategorize an entire culture.
    internal static class CK3CultureBinding
    {
        internal const string Human = "human";
        internal const string Xia = "Xia";
        internal static bool HumanLine(string species) => species == Human || species == Xia;

        internal static bool Eastern(int style)
        {
            return style == CK3DynastySystem.StyleHuaxia ||
                   style == CK3DynastySystem.StyleJapanese ||
                   style == CK3DynastySystem.StyleSeAsia;
        }

        internal static bool Allows(string species, int style)
        {
            if ((uint)style >= CK3DynastySystem.StyleCount) return false;
            if (species == Xia) return Eastern(style);
            return species != Human || !Eastern(style);
        }

        // Deterministic even before the first city/culture exists. The normal
        // assignment path still balances the eligible styles across cultures.
        internal static int ForFounder(string species, int preferred, ulong seed)
        {
            if (Allows(species, preferred)) return preferred;
            int count = 0;
            for (int i = 0; i < CK3DynastySystem.StyleCount; i++)
                if (Allows(species, i)) count++;
            int pick = (int)(seed % (ulong)count);
            for (int i = 0; i < CK3DynastySystem.StyleCount; i++)
                if (Allows(species, i) && pick-- == 0) return i;
            return CK3DynastySystem.StyleWestern;
        }

        internal static string ForStyle(int style) => Eastern(style) ? Xia : Human;
    }
}
