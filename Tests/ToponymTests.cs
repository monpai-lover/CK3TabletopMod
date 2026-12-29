#if CK3_RULE_TESTS
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using static CK3TabletopMod.CK3ToponymRules;

namespace CK3TabletopMod
{
    internal static class ToponymTests
    {
        internal static void Run()
        {
            RoundTripLocations();
            FoundingOrder();
            BookmarkReadings();
            Check.Equal(Unsettled, Anchor(Unsettled, 80), "Unknown culture cannot claim a name");
            Check.Equal(5, Anchor(91, 5), "Invalid old style falls back to a known tradition");
            Check.Equal("白泉", Local("白泉", Unsettled, Unsettled, false), "Bare land has a base name");
            Check.Equal("Whitewell", Local("白泉", 0, 1, false), "Western name preserves the spring");
            Check.Equal("Shiraizumi", Local("白泉", 0, 4, false), "Japanese name preserves the spring");
            Check.Equal("Ak Bulak", Local("白泉", 0, 5, false), "Steppe name preserves the spring");
            Check.Equal("Ayn al-Bayda", Local("白泉", 0, 3, false), "Arabic spring uses a feminine modifier");
            Check.Equal("Jabal al-Abyad", Local("白山", 0, 3, false), "Arabic mountain uses a masculine modifier");
            Check.Equal("Jabal ash-Shams", Local("日山", 0, 3, false), "The spoken article follows a sun letter");
            Check.Equal("Gull Island", Local("鸥岛", 0, 1, false), "Island is a named feature");
            Check.Equal("Kamomeshima", Local("鸥岛", 0, 4, false), "Island changes reading across traditions");
            Check.Equal("Quinsai", Local("杭州", 0, 1, false), "Bookmark exonym takes precedence over a generic suffix");
            Check.Equal("Khansa", Local("Hangzhou", 0, 3, false), "Province database spelling recognizes the same city");
            Check.Equal("Dimashq", Local("大马士革", 1, 3, false), "Arabic reading of Damascus");
            Check.Equal("Hammaburg", Local("汉堡", 0, 1, false), "Recognize historical Hamburg");
            Check.True(!Local("Wolfsburg", 0, 1, false).Contains("burgburg"), "Imported stems avoid doubled suffixes");
            Check.True(!Local("丹麦兰", 0, 1, true).EndsWith("兰兰"), "Regional names avoid doubled endings");
            Check.Equal("Al-Quds", Local("耶路撒冷", 2, 3, false), "Historical exonym");
            Check.Equal("Al-Bunduqiyya", Local("威尼斯", 1, 3, false), "Venice under Arabic speakers");
            Check.Equal("Al-Bunduqiyya", Local("Venezia", 1, 3, false), "Province and bookmark refer to Venice");
            Check.Equal("Khai Phong", Local("开封", 0, 7, false), "Vietnamese reading of Kaifeng");
            Check.Equal("Trapezous", Local("特拉比松", 5, 2, false), "Greek reading of Trebizond");
            Check.Equal("Kashi", Local("瓦拉纳西", 3, 6, false), "Indic reading of Varanasi");
            Check.Equal("Munich", Local("München", 0, 1, false), "Accented province key resolves");
            Check.Equal("Ofen", Local("布达", 5, 1, false), "The placement region is not the city's name");
            Check.Equal("Kaikyo", Local("Gaeseong", 0, 4, false), "Korean province and historical capital share readings");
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
                var readings = new HashSet<string>[StyleCount];
                for (int style = 0; style < readings.Length; style++)
                    readings[style] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int numbered = 0;
                for (int i = 0; i < 2400; i++)
                {
                    string name = Draw(int.MinValue, i % 6, i, land, reserved);
                    stable &= !string.IsNullOrWhiteSpace(name) && name == Draw(int.MinValue, i % 6, i, land, replay);
                    stable &= name.IndexOfAny(separators) == -1;
                    if (name.IndexOf('·') >= 0) numbered++;
                    for (int style = 0; style < StyleCount; style++)
                    {
                        string local = Local(name, i % StyleCount, style, false);
                        stable &= !string.IsNullOrWhiteSpace(local);
                        readings[style].Add(local);
                    }
                }
                Check.True(stable, "Deterministic and save-safe across tiers on " + land);
                Check.Equal(2402, reserved.Count, "No clashes with old or generated names on " + land);
                Check.Equal(0, numbered, "Large homogeneous map needs no numerical suffixes on " + land);
                for (int style = 0; style < StyleCount; style++)
                    Check.Equal(2400, readings[style].Count, $"Unique readings on {land} in style {style}");
            }
        }

        private static void BookmarkReadings()
        {
            const string file = "ck3_world_bookmarks.json";
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Data", file))) dir = dir.Parent;
            if (dir == null) throw new FileNotFoundException(file);
            using (var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(dir.FullName, "Data", file))))
            {
                foreach (var bookmark in doc.RootElement.GetProperty("bookmarks").EnumerateObject())
                {
                    var readings = new HashSet<string>[StyleCount];
                    for (int style = 0; style < StyleCount; style++)
                        readings[style] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var realm in bookmark.Value.GetProperty("realms").EnumerateArray())
                    foreach (var city in realm.GetProperty("cities").EnumerateArray())
                    {
                        string name = city.GetProperty("nameZh").GetString();
                        var forms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        for (int style = 0; style < StyleCount; style++)
                        {
                            // Ask as a different culture so the original spelling cannot hide an omitted entry.
                            string form = Local(name, (style + 1) % StyleCount, style, false);
                            Check.True(!string.IsNullOrWhiteSpace(form) && forms.Add(form) && readings[style].Add(form)
                                       && (style == 0 || form[0] < 0x2e80),
                                bookmark.Name + " missing or duplicate reading of " + name + " in style " + style);
                        }
                    }
                }
            }
        }

        private static void FoundingOrder()
        {
            var site = new DeJureTitle { Name = "白泉", Named = true, ZoneCount = 2 };
            UpdateLocal(site, Unsettled, false);
            Check.Equal("白泉", SettlementName(site, Unsettled), "Early city creation uses the preassigned name");
            Check.Equal(Unsettled, site.ToponymStyle, "Missing culture cannot claim the first settlement");
            Check.Equal("白泉", SettlementName(site, 5), "Founding city keeps the site name");
            Check.Equal(5, site.ToponymStyle, "Founder recorded before first census");
            Check.Equal("Whitewell", SettlementName(site, 1), "Second city gets a separate local form immediately");
            UpdateLocal(site, 1, false);
            Check.Equal(5, site.ToponymStyle, "Larger second city cannot replace founding culture");
            Check.Equal("Whitewell", site.LocalStem, "Larger city supplies the map reading");
            Check.Equal("白泉", SettlementName(site, 5), "Map reading does not overwrite the smaller city");
            Check.Equal("Shiraizumi", SettlementName(site, 4), "Rebuild before the next census can change local form");
            Check.Equal("白泉", site.Name, "Rebuilding does not change the geographic name");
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
            Check.True("湾港津滩浦岸汀岬澳洲".IndexOf(original[original.Length - 1]) >= 0, "Landmark fits the coast");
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
