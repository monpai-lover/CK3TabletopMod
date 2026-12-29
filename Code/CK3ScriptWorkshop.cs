using System;
using System.Collections.Generic;
using System.Text;

namespace CK3TabletopMod
{
    /// <summary>
    /// Three civic readers, one set of woodblocks in progress per language.
    /// The save contains only numeric IDs, work counters and years. Reading
    /// a sample never starts a project or allocates a row in the save.
    /// </summary>
    internal static partial class CK3ScriptWorkshop
    {
        private const string SaveKey = "ck3_script_workshop_v1";
        private const int Capacity = 512;
        private static readonly string[] Titles = { "城防榜", "行商簿", "驿传书" };
        private static readonly string[] Benefits = { "城邑动荡 -1", "税收 +2%", "异语外交好感 +2" };
        private static readonly Dictionary<long, ScriptEdition> Presses = new Dictionary<long, ScriptEdition>();
        private static readonly Dictionary<string, int> EditionsByScript = new Dictionary<string, int>(StringComparer.Ordinal);
        private static readonly List<long> Extinct = new List<long>();
        private static MapStats loadedStats;

        internal static void OnWorldCleared()
        {
            loadedStats = null;
            Presses.Clear();
            EditionsByScript.Clear();
            Extinct.Clear();
            ClearReader();
        }

        internal static void EnsureLoaded()
        {
            if (World.world == null || World.world.map_stats == null || SmoothLoader.isLoading()) return;
            MapStats stats = World.world.map_stats;
            if (ReferenceEquals(stats, loadedStats)) return;
            if (loadedStats != null) OnWorldCleared();
            // Do not bind an empty ledger while the map's year is unavailable.
            int year = Date.getCurrentYear();
            if (year < 0) return;
            loadedStats = stats;
            if (stats.custom_data == null) return;
            string raw;
            stats.custom_data.get(SaveKey, out raw, string.Empty);
            if (string.IsNullOrEmpty(raw) || raw.Length > Capacity * 97) return;
            foreach (string row in raw.Split(';'))
            {
                ScriptEdition book = ScriptEdition.Read(row, year);
                if (book != null) Presses[book.LanguageId] = book;
                if (Presses.Count == Capacity) break;
            }
        }

        internal static void FlushToMapStats()
        {
            if (World.world == null || loadedStats == null || !ReferenceEquals(World.world.map_stats, loadedStats)) return;
            if (loadedStats.custom_data == null) loadedStats.custom_data = new SaveCustomData();
            StringBuilder buffer = new StringBuilder();
            foreach (ScriptEdition edition in Presses.Values)
            {
                if (buffer.Length != 0) buffer.Append(';');
                buffer.Append(edition.Save());
            }
            loadedStats.custom_data.set(SaveKey, buffer.ToString());
        }

        private static ScriptEdition Find(long languageId)
        {
            if (languageId <= 0 || World.world == null || World.world.map_stats == null) return null;
            if (!ReferenceEquals(loadedStats, World.world.map_stats))
            {
                EnsureLoaded();
                if (!ReferenceEquals(loadedStats, World.world.map_stats)) return null;
            }
            ScriptEdition edition;
            return Presses.TryGetValue(languageId, out edition) ? edition : null;
        }

        private static ScriptEdition OpenPress(Language language)
        {
            ScriptEdition existing = Find(language.id);
            if (existing != null) return existing;
            if (World.world == null || loadedStats == null || !ReferenceEquals(World.world.map_stats, loadedStats) ||
                language.id <= 0 || Presses.Count >= Capacity) return null;
            return Presses[language.id] = new ScriptEdition(language.id);
        }

        internal static int PublishedCount(long languageId)
        {
            ScriptEdition edition = Find(languageId);
            return edition != null ? edition.PublishedCount : 0;
        }

        internal static int LiteracyBonus(long languageId)
        {
            return PublishedCount(languageId) * ScriptEdition.LiteracyPerBook;
        }

        internal static bool HasEdition(Language language, int topic)
        {
            if (!Live(language)) return false;
            ScriptEdition edition = Find(language.id);
            return edition != null && edition.Progress(topic) == 100;
        }

        private static bool Live(Language language)
        {
            return TabletopConfig.Enabled && TabletopConfig.EnableInstitutions && !SmoothLoader.isLoading() &&
                World.world != null && World.world.map_stats != null && World.world.languages != null &&
                language != null && language.data != null && language.id > 0 && language.isAlive() &&
                !language.isRekt() && World.world.languages.get(language.id) == language;
        }

        private static bool LiveRealm(Kingdom realm)
        {
            return World.world != null && World.world.kingdoms != null && realm != null &&
                realm.data != null && realm.id > 0 && realm.isAlive() && !realm.isRekt() &&
                realm.isCiv() && !realm.wild && World.world.kingdoms.get(realm.id) == realm;
        }

        private static Actor Ruler(Kingdom realm)
        {
            if (!LiveRealm(realm) || World.world.units == null || !realm.hasKing()) return null;
            Actor king = realm.king;
            return king != null && king.data != null && king.id > 0 && king.isAlive() && !king.isRekt() &&
                king.kingdom == realm && World.world.units.get(king.id) == king ? king : null;
        }

        // Only player commands go through this gate. Existing projects keep
        // printing during a succession, including those of other countries.
        private static string Restriction(Language language, out Kingdom court, out Actor ruler)
        {
            court = null;
            ruler = null;
            if (CK3MapReplaySystem.IsReplaying) return "地图回放中，仅可对读字帖。";
            if (!CK3InstitutionSystem.Ready || SmoothLoader.isLoading()) return "刊坊尚未就绪，暂可对读字帖。";
            if (!Live(language)) return "当前语言无法刊印。";
            if (Date.getCurrentYear() < 0) return "尚未开年，暂缓刊印。";
            if (!CK3LordPlaySystem.IsActive) return null;
            court = CK3LordPlaySystem.GetPlayerKingdom();
            ruler = Ruler(court);
            if (ruler == null || ruler.id != CK3LordPlaySystem.PlayerActorId) return "王位空悬或正值交接，请待新君就位。";
            return court.getLanguage() == language ? null : "领主只能为本国官语改字、开版或校勘。";
        }

        internal static string PublishRestriction(Language language)
        {
            return Restriction(language, out _, out _);
        }

        internal static bool CanPublish(Language language)
        {
            return PublishRestriction(language) == null;
        }

        internal static bool CanSponsor(Kingdom realm)
        {
            string preview, key;
            return CanSponsor(realm, out preview, out key);
        }

        private struct Order
        {
            internal Language Language;
            internal WanguoLanguageRecord Record;
            internal ScriptEdition Press;
            internal int Topic;
        }

        private static bool CheckOrder(Kingdom realm, out Order order, out string reason)
        {
            order = new Order();
            reason = "尚无可委印的官方语言。";
            if (SmoothLoader.isLoading() || !LiveRealm(realm)) return false;
            order.Language = realm.getLanguage();
            if (order.Language == null) return false;
            Kingdom court;
            reason = Restriction(order.Language, out court, out _);
            if (reason != null) return false;
            if (court != null && court != realm) { reason = "领主只能动用本国私库。"; return false; }
            if (court == null && Ruler(realm) == null) { reason = "王位空悬，暂缓委印。"; return false; }
            order.Press = Find(order.Language.id);
            if (order.Press == null && Presses.Count >= Capacity)
            {
                reason = "刊坊已满，无法开设新坊。";
                return false;
            }
            order.Topic = order.Press != null ? order.Press.SponsorTopic : 0;
            if (order.Topic < 0) { reason = "本语三册均已刊行。"; return false; }
            if (order.Press != null && !order.Press.CanSponsor(Date.getCurrentYear()))
            {
                reason = "本语刊坊今年已受资助。";
                return false;
            }
            order.Record = CK3WanguoMetaSystem.GetOrCreateLanguage(order.Language);
            if (order.Record == null || order.Record.LanguageId != order.Language.id)
            {
                reason = "官语字样尚未核定。";
                return false;
            }
            return true;
        }

        internal static bool CanSponsor(Kingdom realm, out string preview, out string key)
        {
            key = null;
            Order order;
            if (!CheckOrder(realm, out order, out preview)) return false;
            int prior = order.Press != null ? order.Press.Progress(order.Topic) : 0;
            int next = Math.Min(100, prior + ScriptEdition.PatronPoints);
            preview = "《" + Titles[order.Topic] + "》" + prior + "% → " + next + "%  ·  " +
                CK3FolioUI.Short(order.Record.ScriptName, 10);
            key = order.Language.id + "|" + order.Topic + "|" + (order.Press != null ? order.Press.Revision : -1) +
                "|" + order.Record.ScriptVersion + "|" + order.Record.ScriptName;
            return true;
        }

        // The calling court checks and pays the cost. This method only accepts
        // the order once per language per year, even across shared courts.
        internal static bool TrySponsor(Kingdom realm, out string msg)
        {
            Order order;
            if (!CheckOrder(realm, out order, out msg)) return false;
            int year = Date.getCurrentYear();
            ScriptEdition press = order.Press ?? OpenPress(order.Language);
            int topic;
            if (press == null || !press.Sponsor(year, out topic))
            {
                msg = "此语的刊坊今年已受资助，或已无可刊之书。";
                return false;
            }
            msg = Result(order.Language, press, topic, year);
            return true;
        }

        // Snapshot *last year's* editions before advancing any language. A
        // publication cannot grant another press a bonus based on tick order.
        private static void IndexEditions(bool prune)
        {
            EditionsByScript.Clear();
            Extinct.Clear();
            if (World.world == null || World.world.languages == null) return;
            foreach (ScriptEdition edition in Presses.Values)
            {
                Language language = World.world.languages.get(edition.LanguageId);
                if (language == null || language.data == null || !language.isAlive() || language.isRekt())
                {
                    if (prune) Extinct.Add(edition.LanguageId);
                    continue;
                }
                int mask = edition.PublishedMask;
                if (mask == 0) continue;
                WanguoLanguageRecord rec = CK3WanguoMetaSystem.GetOrCreateLanguage(language);
                if (rec == null || string.IsNullOrEmpty(rec.ScriptName)) continue;
                int prior;
                EditionsByScript.TryGetValue(rec.ScriptName, out prior);
                EditionsByScript[rec.ScriptName] = prior | mask;
            }
            foreach (long id in Extinct) Presses.Remove(id);
        }

        private static bool CanBorrow(WanguoLanguageRecord rec, int topic)
        {
            int mask;
            return rec != null && !string.IsNullOrEmpty(rec.ScriptName) &&
                EditionsByScript.TryGetValue(rec.ScriptName, out mask) && (mask & (1 << topic)) != 0;
        }

        private static int Pace(Language language, bool borrowed)
        {
            int cities = language.cities != null ? language.cities.Count : 0;
            int books = Math.Max(language.countWrittenBooks(), language.data != null ? language.data.books_written : 0);
            return ScriptEdition.AnnualPoints(cities, books, borrowed);
        }

        internal static void YearlyTick(int year)
        {
            if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || World.world == null ||
                World.world.map_stats == null || World.world.languages == null || SmoothLoader.isLoading()) return;
            EnsureLoaded();
            if (Presses.Count == 0) return;
            IndexEditions(true);
            foreach (ScriptEdition press in Presses.Values)
            {
                int topic = press.Active;
                if (topic < 0) continue;
                Language language = World.world.languages.get(press.LanguageId);
                if (language == null || !language.isAlive()) continue;
                WanguoLanguageRecord rec = CK3WanguoMetaSystem.GetOrCreateLanguage(language);
                if (press.Advance(year, Pace(language, CanBorrow(rec, topic))) && press.Progress(topic) == 100)
                    Result(language, press, topic, year);
            }
        }

        private static string Result(Language language, ScriptEdition press, int topic, int year)
        {
            int progress = press.Progress(topic);
            if (progress < 100) return "《" + Titles[topic] + "》已刊刻 " + progress + "%。";
            string news = "《" + Titles[topic] + "》刊行。识字率加成 +" + ScriptEdition.LiteracyPerBook +
                "%，" + Benefits[topic] + "。";
            WanguoLanguageRecord rec = CK3WanguoMetaSystem.GetOrCreateLanguage(language);
            if (rec != null)
            {
                rec.LiteracyPct = CK3WanguoMetaSystem.ComputeLanguageLiteracy(language, rec);
                CK3WanguoMetaSystem.AddMetaEvent(rec.Events, year, "刊本", news, language.id);
            }
            CK3InstitutionSystem.NotifyExternalStateChanged();
            return news;
        }
    }
}
