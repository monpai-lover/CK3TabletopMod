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
            HistoricalLocations();
            HistoricalSaveBounds();
            CustomReadings();
            SaveReadings();
            HistoricalOverrides();
            NativeSeatNames();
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

        private static CK3DeJureRegister CountiesAt(params ushort[] cells)
        {
            var map = new CK3DeJureRegister(cells.Length, 1, cells);
            foreach (ushort id in cells)
                while (map.Titles[0].Count < id)
                    map.Titles[0].Add(new DeJureTitle { Parent = 0 });
            for (int t = 1; t < CK3DeJureRegister.Tiers; t++)
                map.Titles[t].Add(new DeJureTitle { Parent = t == 5 ? -1 : 0 });
            Check.True(map.Rebuild(), "historical sites have a valid hierarchy");
            return map;
        }

        private static void CustomReadings()
        {
            var title = new DeJureTitle { Name = "白泉", Named = true, ZoneCount = 5 };
            Check.True(!title.HasReadings && !title.HasManualName && title.ReadingCount == 0 &&
                Custom(null, 0) == "" && Custom(title, -1) == "" && Custom(title, StyleCount) == "",
                "unassigned readings have no storage");
            Check.True(!SetReading(null, 1, "Lake") && !SetReading(title, -1, "Lake") &&
                !SetReading(title, StyleCount, "Lake") && SetReading(title, 1, "") && !title.HasReadings,
                "invalid styles are rejected, clearing an absent name is safe");
            Check.True(SetReading(title, 1, "  White Spring  ") && title.HasReadings &&
                title.HasManualName && title.ReadingCount == 1 && title.ToponymStyle == Unsettled,
                "a foreign reading on bare ground does not choose its founder");
            foreach (string name in new[] { null, "   ", "\tAB", "A|B", "A<B", "A>B", "A\nB", "A\rB",
                "A\0B", "A\u2028B", "\u2029", "\ud800", "X\udfff", new string('京', 33) })
                Check.True(!SetReading(title, 1, name) && Custom(title, 1) == "White Spring",
                    "bad edits cannot replace or delete a saved reading");
            Check.Equal("白泉", SettlementName(title, Unsettled), "an unknown founder uses the base");
            Check.Equal("White Spring", SettlementName(title, 1), "an override applies even to the first town");
            Check.True(title.ToponymStyle == 1 && title.Name == "白泉" &&
                SettlementName(title, 4) == "Shiraizumi", "other cultures still use automatic rules");
            UpdateLocal(title, 1, false);
            title.Display = "County of White Spring";
            Check.True(SetReading(title, 1, "New Well") && SettlementName(title, 1) == "New Well" &&
                UpdateLocal(title, 1, false) && title.LocalStem == "New Well" && title.Display == "County of White Spring",
                "editing a cached reading is immediate while the host can still compare the prior display");
            Check.True(SetReading(title, 4, "泉の町") && !UpdateLocal(title, 1, false) &&
                SettlementName(title, 4) == "泉の町", "a second town can use a different custom reading");
            UpdateLocal(title, Unsettled, false);
            Check.True(title.LocalStem == "白泉" && title.ReadingCount == 2 &&
                SettlementName(title, 4) == "泉の町", "abandonment and rebuilding preserve both spellings");
            title.ToponymStyle = Locked;
            title.Name = "新泉";
            UpdateLocal(title, 1, false, true);
            Check.True(title.LocalStem == "New Well" && Reading(title, 4, true) == "泉の町" &&
                Reading(title, 3, false) == "新泉", "locking a base preserves only the specified exceptions");
            Check.True(SetReading(title, 1, "") && SettlementName(title, 1) == "新泉" &&
                title.ReadingCount == 1 && Custom(title, 4) == "泉の町", "clear one exception independently");
            Check.True(SetReading(title, 4, "") && !title.HasReadings && title.HasManualName,
                "clearing all exceptions leaves a locked base intact");
            title.ToponymStyle = 0;
            Check.True(SetReading(title, 2, "Λευκή Πηγή") && SetReading(title, 2, "") &&
                !title.HasManualName && Reading(title, 2, true) == Local("新泉", 0, 2, true),
                "the last regional override returns to its unlocked regional rule");
        }

        private static void SaveReadings()
        {
            var map = CountiesAt(1, 2);
            var a = map.Titles[0][0];
            a.Name = "长安";
            a.Named = true;
            a.ToponymStyle = 0;
            var originals = new[] { new string('城', 32), "Saint-Étienne", "Ἀθήνα", "القدس", "泉の里", "Хөх хот", "काशी", "Tây Đô" };
            for (int i = 0; i < StyleCount; i++)
                Check.True(SetReading(a, i, originals[i]) && Reading(a, i, false) == originals[i],
                    "can set and display each tradition, including the original");
            var b = map.Titles[0][1];
            Check.True(SetReading(b, 0, "南\ud840\udc00"), "preserve paired surrogates");
            var text = new StringBuilder();
            map.WriteTitles(text);
            string saved = text.ToString();
            string[] lines = saved.Split('\n');
            Check.True(lines[0].StartsWith("C|长安|0|1|0|0|0|0|") && lines[0].Split('|').Length == 16 &&
                lines[1].EndsWith("|||||||") && lines[2].Split('|').Length == 8,
                "extensions keep the eight-column prefix, empty trailing styles and untouched titles");
            var reloaded = ReadNames(map, saved.Replace("\n", "\r\n"));
            Check.True(reloaded.Titles[0][0].ReadingCount == StyleCount && reloaded.Titles[0][0].Name == "长安" &&
                reloaded.Titles[0][1].ReadingCount == 1 && Custom(reloaded.Titles[0][1], 0) == "南\ud840\udc00",
                "all styles survive a save with mixed record lengths");
            for (int i = 0; i < StyleCount; i++)
                Check.Equal(originals[i], Custom(reloaded.Titles[0][0], i), "saved culture slot " + i);
            var copy = map.Copy();
            SetReading(copy.Titles[0][0], 1, "南门");
            Check.Equal(originals[1], Custom(a, 1), "a detached copy cannot edit live readings");
            var invalid = ReadNames(map, saved.Replace(originals[1], "<color>").Replace(originals[6], new string('井', 33)));
            var damaged = invalid.Titles[0][0];
            Check.True(damaged.ReadingCount == 6 && Reading(damaged, 1, false) == Local("长安", 0, 1, false) &&
                Custom(damaged, 7) == originals[7], "bad fields fall back independently");
            var shifted = ReadNames(map, saved.Replace(originals[2], "A|B"));
            Check.True(!shifted.Titles[0][0].HasReadings && shifted.Titles[0][0].Name == "长安" &&
                shifted.Titles[0][1].ReadingCount == 1, "misaligned extensions cannot shift culture slots or corrupt other titles");
        }

        private static CK3DeJureRegister ReadNames(CK3DeJureRegister map, string saved)
        {
            var read = new CK3DeJureRegister(map.Width, map.Height, map.County);
            Check.True(read.ReadTitles(saved, false, new List<string[]>(), new List<string[]>()) && read.Rebuild(),
                "name extensions preserve a valid legal hierarchy");
            return read;
        }

        private static void HistoricalOverrides()
        {
            var map = CountiesAt(1,1,1,1,1,1,1,1);
            var county = map.Titles[0][0];
            var sites = new CK3ToponymSites(8, 1);
            sites.Add(2, "长安", Unsettled);
            sites.Add(6, "洛阳", 0);
            SetReading(county, 1, "Twin Seats");
            sites.Apply(map);
            Check.True(county.Name == "长安" && county.HasReadings &&
                sites.SettlementAt(2, 1, county, out bool learned) == "Twin Seats" && learned && county.ToponymStyle == 1,
                "even a masked historical seat records its first culture");
            Check.True(sites.SettlementAt(6, 1, county, out _) == "Twin Seats" &&
                sites.SettlementAt(6, 3, county, out _) == Local("洛阳", 0, 3, false),
                "a custom form overrides a secondary seat in its specified culture only");
            SetReading(county, 1, "");
            Check.True(sites.SettlementAt(2, 1, county, out _) == "长安" &&
                sites.SettlementAt(6, 1, county, out _) == Local("洛阳", 0, 1, false),
                "clearing a shared override reveals each site's own root");
            SetReading(county, 1, "West Reach");
            var split = CountiesAt(1,1,2,1,1,1,1,1);
            var links = CK3DeJureContinuity.Match(map, split);
            sites.Apply(split);
            var west = split.Titles[0][0];
            var seat = split.Titles[0][1];
            Check.True(west.Name == "洛阳" && Reading(west, 1, false) == "West Reach" &&
                seat.Name == "长安" && !seat.HasReadings && Reading(seat, 1, false) == "长安",
                "the legal reading follows overlap once, while the old root stays at its own site");
            var view = new CK3DeJureForecast(map, split, links.NewIndex, links.ManualSuccessor);
            Check.True(view.KeptNames.Count == 1 && view.LostNames.Count == 0 &&
                view.KeptNames[0].Name == "长安" && view.KeptNames[0].NewName == "洛阳" &&
                view.KeptNames[0].Matches("West Reach") && view.KeptNames[0].Overlap == 7,
                "survey distinguishes retention of a reading from retention of a historical root");
            west.Name = "东都";
            west.ToponymStyle = Locked;
            sites.Apply(split);
            Check.True(west.Name == "东都" && sites.SettlementAt(6, 1, west, out _) == "West Reach" &&
                sites.SettlementAt(6, 2, west, out _) == null && SettlementName(west, 2) == "东都",
                "a local exception overrides the base lock, which takes priority over a historical site");
        }

        private static void HistoricalLocations()
        {
            Check.True(HistoricalReading("长安", "长安") && HistoricalReading("耶路撒冷", "Al-Quds") &&
                !HistoricalReading("长安", "洛阳") && !HistoricalReading("自定地名", "自定地名"),
                "old cities need both a known county and a matching reading");
            Check.True(Local("赤涧", 0, 5, false) != Local("红河", 0, 5, false), "brook differs from the Red River");
            var sites = new CK3ToponymSites(8, 1);
            Check.True(sites.Add(3, "长安", 0), "remember the actual seat zone");
            var old = CountiesAt(1,1,1,1,2,2,2,2);
            sites.Apply(old);
            old.Titles[0][0].HolderId = 12;
            old.Titles[0][0].History.Add(new TitleHistoryEntry { Year = 894, RealmId = 12 });
            old.Titles[0][1].HolderId = 17;
            old.Titles[0][1].HoldYears = 34;
            var next = CountiesAt(1,1,1,2,2,2,2,2);
            var links = CK3DeJureContinuity.Match(old, next);
            var before = next.Copy();
            var restored = CK3ToponymSites.Read(8, 1, sites.Encode());
            restored.Apply(next);
            Check.True(links.NewIndex(0, 0) == 0 && links.NewIndex(0, 1) == 1, "both grants survived a small boundary change");
            var a = next.Titles[0][0];
            var b = next.Titles[0][1];
            Check.True(!a.Named && a.Name == "" && a.ToponymStyle == Unsettled && a.HolderId == 12 &&
                a.History.Count == 1 && a.History[0].Year == 894, "grant retained without duplicating the lost seat");
            Check.True(b.Name == "长安" && b.ToponymStyle == 0 && b.HolderId == 17 && b.HoldYears == 34 &&
                b.History.Count == 0, "the historical name does not carry the old title");
            Check.True(!CK3DeJureForecast.SameDesign(before, next) && old.Titles[0][0].Name == "长安",
                "the preview sees local names without rewriting the original");
            AssignNames(next.Titles[0], 0, 317, t => Land.Plain);
            Check.True(a.Name != b.Name && a.Named, "the other land gets its own new name");
            var vacancy = CountiesAt(1,1,1,0,2,2,2,2);
            CK3DeJureContinuity.Match(next, vacancy);
            restored.Apply(vacancy);
            Check.True(!vacancy.Titles[0].Exists(t => t.Name == "长安"), "a submerged seat cannot move inland");
            var raised = CountiesAt(2,2,2,1,2,2,2,2);
            restored.Apply(raised);
            var recovered = raised.Titles[0][0];
            Check.True(recovered.Name == "长安" && recovered.ToponymStyle == 0, "land raised again recovers its name");
            UpdateLocal(recovered, Unsettled, false);
            Check.Equal("长安", SettlementName(recovered, 0), "rebuild at a deserted site");
            Check.Equal(Local("长安", 0, 1, false), SettlementName(recovered, 1), "rebuild under another culture");
            recovered.Name = "凤都";
            recovered.ToponymStyle = Locked;
            restored.Apply(raised);
            Check.True(recovered.Name == "凤都" && recovered.ToponymStyle == Locked, "a locked county wins at the seat");
            Check.True(restored.SettlementAt(3, 0, recovered, out bool learned) == null && !learned,
                "an exact historical anchor still defers to a player lock");
            Check.Equal("长安", restored.SettlementAt(3, 0, null, out _), "unchartered island retains the old site");
            Check.True(restored.SettlementAt(2, 0, null, out _) == null, "nearby free land cannot borrow a seat");
            var conflict = CountiesAt(2,2,2,1,2,2,2,2);
            conflict.Titles[0][1].Name = "长安";
            conflict.Titles[0][1].ToponymStyle = Locked;
            restored.Apply(conflict);
            Check.True(!conflict.Titles[0][0].Named, "an existing lock cannot be duplicated at a historical seat");
            Check.True(restored.Add(5, "洛阳", Unsettled), "second seat may lack a culture at foundation");
            var merged = CountiesAt(1,1,1,1,1,1,1,1);
            restored.Apply(merged);
            Check.Equal("长安", merged.Titles[0][0].Name, "first recorded seat wins an otherwise unnamed merger");
            var split = CountiesAt(2,2,2,2,1,1,1,1);
            restored.Apply(split);
            var second = split.Titles[0][0];
            Check.True(second.Name == "洛阳" && split.Titles[0][1].Name == "长安", "both sites return after a split");
            SettlementName(second, 3);
            Check.True(restored.LearnStyles(split), "recognise a late founding culture");
            UpdateLocal(second, 7, false);
            Check.True(!restored.LearnStyles(split), "a new culture cannot replace the founding one");
            var rebuilt = CountiesAt(1,1,1,1,2,2,2,2);
            CK3ToponymSites.Read(8, 1, restored.Encode()).Apply(rebuilt);
            Check.Equal(3, rebuilt.Titles[0][1].ToponymStyle, "late culture survives a reload and renumbering");
            var secondSurvey = CK3ToponymSites.Read(8, 1, restored.Encode());
            Check.Equal("洛阳", secondSurvey.SettlementAt(5, 3, merged.Titles[0][0], out _),
                "rebuild on the second site within a merged county");
            Check.Equal(Local("洛阳", 3, 7, false), secondSurvey.SettlementAt(5, 7, merged.Titles[0][0], out learned),
                "secondary city follows its own founding language");
            Check.True(!learned && merged.Titles[0][0].Name == "长安" && merged.Titles[0][0].ToponymStyle == 0,
                "a secondary seat cannot overwrite the primary site's language");
            var unknown = new CK3ToponymSites(8, 1);
            unknown.Add(3, "长安", Unsettled);
            Check.Equal(Local("长安", 0, 5, false), unknown.SettlementAt(3, 5, merged.Titles[0][0], out learned),
                "recover an unknown founding culture from the original county");
            Check.True(learned && unknown.SettlementAt(3, 0, null, out _) == "长安",
                "the first known culture is recorded once");
        }

        private static void HistoricalSaveBounds()
        {
            var registry = new CK3ToponymSites(512, 1);
            Check.True(!registry.Add(-1, "长安", 0) && !registry.Add(512, "长安", 0) && !registry.Add(4, "长安", Locked) &&
                !registry.Add(4, "长安", 8) && !registry.Add(4, "魏|城", 2) && !registry.Add(4, new string('田', 33), 0),
                "invalid cells, traditions, separators and oversized UTF-8 names rejected");
            bool accepted = true;
            for (int i = 0; i < CK3ToponymSites.MaxSites; i++)
                accepted &= registry.Add(i, new string('城', 31) + i, i % 8);
            Check.True(accepted && !registry.Add(300, "多余", 0), "registry has a fixed capacity");
            string saved = registry.Encode();
            Check.True(Encoding.UTF8.GetByteCount(saved) <= CK3ToponymSites.MaxBytes &&
                CK3ToponymSites.Read(512, 1, saved).Encode() == saved, "bounded site data round trips");
            Check.Equal(0, CK3ToponymSites.Read(256, 2, saved).Count, "equal area with different dimensions is a different world");
            foreach (string corrupt in new[] { null, "", "bad", "8x1\n0|1|A\n1", "8x1\n0|1|A\n0|2|B",
                "8x1\n0|1|A\n1|2|a", "8x1\n9|2|B", "8x1\n1|-2|B", "8x1\n1|3|B|more", "8x1\n2|7|\t",
                new string('X', CK3ToponymSites.MaxBytes + 1), new string('山', CK3ToponymSites.MaxBytes / 2) })
                Check.Equal(0, CK3ToponymSites.Read(8, 1, corrupt).Count, "discard malformed site data as a unit");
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

        private static void NativeSeatNames()
        {
            var old = CountiesAt(1,1,1,1,1,1,1,1);
            var source = old.Titles[0][0];
            source.Name = "白泉";
            source.Named = true;
            source.ToponymStyle = 0;
            SetReading(source, 4, "富山");
            var split = CountiesAt(1,1,1,1,2,2,2,2);
            var links = CK3DeJureContinuity.Match(old, split);
            var edited = split.Titles[0][0];
            var other = split.Titles[0][1];
            AdoptSeat(edited, "独家城", true, recoverOldSeats: false);
            AdoptSeat(other, "另一城", true, recoverOldSeats: false);
            AdoptSeat(other, "旧县城", false, recoverOldSeats: false);
            Check.True(!edited.Named && !other.Named && edited.ToponymStyle == Unsettled &&
                other.ToponymStyle == Unsettled, "new counties never borrow a private or automatic town name");
            AdoptSeat(edited, "富山", false, recoverOldSeats: true);
            Check.True(!edited.Named && Custom(edited, 4) == "富山",
                "a saved reading is not promoted to a missing county root");
            AssignNames(split.Titles[0], 0, 1087, t => Land.Plain);
            var preview = new CK3DeJureForecast(old, split, links.NewIndex, links.ManualSuccessor);
            Check.True(preview.KeptNames.Count == 1 && preview.LostNames.Count == 0 &&
                preview.AfterLocks == 1 && preview.KeptNames[0].Target == 0,
                "private town names cannot create new locks or hide a transferred reading in a survey");
            string root = edited.Name;
            Check.True(SettlementName(edited, 0) == root && root != "独家城" && SettlementName(edited, 4) == "富山" &&
                SettlementName(edited, 1) == Local(root, 0, 1, false),
                "a second settlement and later founders use the legal root and their own readings");
            AdoptSeat(edited, "手改城", true, recoverOldSeats: true);
            Check.True(edited.Name == root && edited.ToponymStyle == 0 && Custom(edited, 4) == "富山",
                "reloading cannot promote an individual town over a saved name or reading");
        }

        private static void RoundTripLocations()
        {
            var map = new CK3DeJureRegister(3, 1, new ushort[] { 1, 2, 3 });
            var counties = map.Titles[0];
            for (int i = 0; i < 4; i++) counties.Add(new DeJureTitle { Parent = 0 });
            for (int tier = 1; tier < CK3DeJureRegister.Tiers; tier++)
                map.Titles[tier].Add(new DeJureTitle { Parent = tier == 5 ? -1 : 0 });
            Check.True(map.Rebuild(), "Valid six-tier map");
            AdoptSeat(counties[1], "Old York", false, recoverOldSeats: true);
            AdoptSeat(counties[2], "杭州", true, recoverOldSeats: true);
            AdoptSeat(counties[3], "Lost city", true, recoverOldSeats: true);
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
            AdoptSeat(county, "Random city name", false, recoverOldSeats: true);
            AdoptSeat(county, "Personal name", true, recoverOldSeats: true);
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
