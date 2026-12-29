#if CK3_RULE_TESTS
using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    internal static class Check
    {
        internal static int Count { get; private set; }

        internal static void True(bool value, string message)
        {
            if (!value) throw new InvalidOperationException(message);
            Count++;
        }

        internal static void Equal<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new InvalidOperationException($"{message} (expected {expected}, got {actual})");
            Count++;
        }
    }

    internal static class RulesRunner
    {
        private static void Run(string name, Action test)
        {
            int before = Check.Count;
            test();
            if (Check.Count <= before) throw new InvalidOperationException("No checks in " + name);
            Console.WriteLine($"PASS {name} ({Check.Count - before} checks)");
        }

        private static void Main()
        {
            Run("Writing", ScriptTests.Run);
            Run("Language", LanguageTests.Run);
            Run("Culture", CultureTests.Run);
            Run("Faith", FaithTests.Run);
            Run("Toponyms", ToponymTests.Run);
            Run("Cavalry", CavalryTests.Run);
            Run("Mounted exercises", ExerciseTests.Run);
            Run("De jure register and border tools", BorderTests.Run);
            Run("Court petitions", CourtTests.Run);
            Run("Treasury transactions", CourtFundsTests.Run);
            Run("Court decrees, funding and succession", DecreeTests.Run);
            Run("Urgent cases and cooldowns", DispatchTests.Run);
            Run("Court calendar and treasury", CourtCalendarTests.Run);
            Run("Personal events and succession", LordEventTests.Run);
            Run("Terrain and historical maps", TerrainTests.Run);
            Run("Custom name survey", SurveyNameTests.Run);
            Run("Civilization saves", MetaArchiveTests.Run);
            Run("Annual stage recovery", AnnualCycleTests.Run);
            Run("Historical map names", ReplayNameTests.Run);
            Console.WriteLine($"All {Check.Count} checks passed.");
        }
    }
}
#endif
