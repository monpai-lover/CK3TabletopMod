#if CK3_RULE_TESTS
using System;
using System.Collections.Generic;
using System.Text;
using static CK3TabletopMod.CK3ToponymRules;

namespace CK3TabletopMod
{
    internal static class ToponymTests
    {
        internal static void Run()
        {
            RoundTripLocations();
            Check.Equal(Unsettled, Anchor(Unsettled, 80), "Unknown culture cannot claim a name");
            Check.Equal(5, Anchor(91, 5), "Invalid old style falls back to a known tradition");
            Check.Equal("白泉", Local("白泉", Unsettled, Unsettled, false), "Bare land has a base name");
            Check.Equal("Whitewell", Local("白泉", 0, 1, false), "Western name preserves the spring");
            Check.Equal("Shiraizumi", Local("白泉", 0, 4, false), "Japanese name preserves the spring");
            Check.Equal("Ak Bulak", Local("白泉", 0, 5, false), "Steppe name preserves the spring");
            Check.Equal("Al-Quds", Local("耶路撒冷", 2, 3, false), "Historical exonym");
            Check.Equal("York", Local("York", 1, 1, false), "Latin names survive");
            Check.Equal("York", Local("York", 1, -1, false), "Abandonment restores the base");
            Check.Equal(Locked, Anchor(Locked, 3), "Player lock survives migration");
            Check.Equal("新杭州", Local("新杭州", Locked, 2, false), "Player spelling prevails");

            bool allRebuilt = true;
            for (int first = 0; first < StyleCount; first++)
            {
                string name = "北鹿湾";
                int original = Anchor(Unsettled, first);
                var aliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                allRebuilt &= Local(name, original, first, false) == name;
                for (int replacement = 0; replacement < StyleCount; replacement++)
                {
                    int abandoned = Anchor(original, Unsettled);
                    int rebuilt = Anchor(abandoned, replacement);
                    string local = Local(name, rebuilt, replacement, false);
                    allRebuilt &= rebuilt == first && aliases.Add(local);
                    allRebuilt &= Local(name, rebuilt, first, false) == name;
                }
            }
            Check.True(allRebuilt, "All 64 culture transitions preserve the first spelling and distinct aliases");

            foreach (Land land in Enum.GetValues(typeof(Land)))
            {
                var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "白泉", "古松林" };
                var replay = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "古松林", "白泉" };
                var separators = new[] { '|', '\n', '\r' };
                bool stable = true;
                for (int i = 0; i < 2400; i++)
                {
                    string name = Draw(int.MinValue, i % 6, i, land, reserved);
                    stable &= !string.IsNullOrWhiteSpace(name) && name == Draw(int.MinValue, i % 6, i, land, replay);
                    stable &= name.IndexOfAny(separators) == -1;
                    for (int style = 0; style < StyleCount; style++)
                        stable &= !string.IsNullOrWhiteSpace(Local(name, 3, style, false));
                }
                Check.True(stable, "Deterministic and save-safe across tiers on " + land);
                Check.Equal(2402, reserved.Count, "No clashes with old or generated names on " + land);
            }
        }

        private static void RoundTripLocations()
        {
            var map = new CK3DeJureRegister(3, 1, new ushort[] { 1, 2, 3 });
            var counties = map.Titles[0];
            for (int i = 0; i < 4; i++) counties.Add(new DeJureTitle { Parent = 0 });
            for (int tier = 1; tier < CK3DeJureRegister.Tiers; tier++)
                map.Titles[tier].Add(new DeJureTitle { Parent = tier == 5 ? -1 : 0 });
            Check.True(map.Rebuild(), "Valid six-tier map");
            AdoptSeat(counties[1], "Old York", false);
            AdoptSeat(counties[2], "杭州", true);
            AdoptSeat(counties[3], "Lost city", true);
            for (int tier = 0; tier < CK3DeJureRegister.Tiers; tier++)
            {
                AssignNames(map.Titles[tier], tier, 998, t => Land.Coast);
                DeJureTitle first = map.Titles[tier][0];
                Check.True(first.Named && first.Name.Length > 0, "Empty land named at tier " + tier);
            }
            Check.True(!counties[3].Named && counties[3].Name.Length == 0, "Deleted parcels stay unnamed");
            Check.Equal("Old York", counties[1].Name, "Recover missing county name from v5 seat");
            Check.Equal(Locked, counties[2].ToponymStyle, "Custom v5 seat is protected");
            var county = counties[0];
            string original = county.Name;
            Check.True("湾港津滩".IndexOf(original[original.Length - 1]) >= 0, "Landmark fits the coast");
            AdoptSeat(county, "Random city name", false);
            UpdateLocal(county, 5, false);
            Check.Equal(original, county.LocalStem, "First city takes the preassigned name");
            Check.True(!UpdateLocal(county, 5, false), "Unchanged style reuses cached name");
            UpdateLocal(county, 2, false);
            string foreign = county.LocalStem;
            Check.True(original != foreign, "Local form changes with language");
            county.Destroyed = true;
            UpdateLocal(county, Unsettled, false);
            Check.Equal(original, county.LocalStem, "Empty land and a vacant title retain the name");
            AssignNames(counties, 0, -7, t => throw new InvalidOperationException("Already named"));
            Check.Equal(original, county.Name, "Editing geography never redraws a name");

            var saved = new StringBuilder();
            map.WriteTitles(saved);
            Check.True(!saved.ToString().Contains(foreign), "Derived alias never written as the base");
            var loaded = new CK3DeJureRegister(3, 1, map.County);
            Check.True(loaded.ReadTitles(saved.ToString(), false, new List<string[]>(), new List<string[]>()) &&
                       loaded.Rebuild(), "Reload title names and founding traditions");
            var rebuilt = loaded.Titles[0][0];
            UpdateLocal(rebuilt, 2, false);
            Check.Equal(foreign, rebuilt.LocalStem, "Rebuild with the same exonym after loading");
            UpdateLocal(rebuilt, 5, false);
            Check.Equal(original, rebuilt.LocalStem, "Founders return after loading");
            var fixedCity = loaded.Titles[0][2];
            UpdateLocal(fixedCity, 4, false);
            Check.Equal("杭州", fixedCity.LocalStem, "Player-spelled city survives loading and a new culture");
        }
    }
}
#endif
