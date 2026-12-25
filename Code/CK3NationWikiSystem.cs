using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace CK3TabletopMod
{
    // =========================================================================
    // 共享契约数据结构（严格对齐 #203，namespace CK3TabletopMod）
    // =========================================================================

    public sealed class WarArchiveRecord
    {
        public long WarId;
        public string WarName = string.Empty;
        public int StartYear;
        public int EndYear; // 0 = 进行中
        public long AttackerId;
        public string AttackerName = string.Empty;
        public long DefenderId;
        public string DefenderName = string.Empty;
        public string ReasonZh = string.Empty;
        public int WinnerSide; // 1=攻方胜, -1=守方胜, 0=白和/进行中
        public int AttackerDeaths;
        public int DefenderDeaths;
        public string TermsSummaryZh = string.Empty;
    }

    public sealed class WikiPeriodEntry
    {
        public string PhaseTitle = string.Empty;
        public string Subtitle = string.Empty;
        public int StartYear;
        public int EndYear;
        public string BodyZh = string.Empty;
    }

    public sealed class WikiLinkEntry
    {
        public string Label = string.Empty;
        public string Tag = string.Empty;
        public long TargetRealmId;
        public int TitleTier = -1;
        public int TitleIdx = -1;
    }

    public sealed class WikiCityEntry
    {
        public long CityId;
        public string Name = string.Empty;
        public bool IsCapital;
        public int Pop;
        public int Unrest;
        public float WorldX;
        public float WorldY;
    }

    public sealed class WikiGeneralEntry
    {
        public string Name = string.Empty;
        public string Role = string.Empty;
        public int Kills;
        public int Age;
        public bool Alive;
    }

    public sealed class NationWikiData
    {
        public long RealmId;
        public bool IsAlive;
        public string Name = string.Empty;
        public string SubtitleZh = string.Empty;
        public string ColorHex = "C8B080";
        public int ArchStyle;
        public string CivCircleZh = string.Empty;

        public int Tier;
        public string TierLabelZh = string.Empty;
        public int Gov;
        public string GovLabelZh = string.Empty;
        public string SuccessionZh = string.Empty;
        public string PolicingLawZh = string.Empty;
        public string DynastyName = string.Empty;
        public long DynastyHouseId;

        public string CapitalName = string.Empty;
        public float CapitalX;
        public float CapitalY;
        public bool HasCapitalPos;
        public string CultureName = string.Empty;
        public string EthnicityName = string.Empty;
        public string CultureCircleZh = string.Empty;
        public string ScriptName = string.Empty;
        public string ReligionName = string.Empty;
        public string LanguageName = string.Empty;

        public int FoundedYear;
        public int FallenYear;
        public int LifespanYears;
        public string EndCauseZh = string.Empty;

        public int CurrentCities;
        public int MaxCities;
        public int PeakCities;
        public int PeakYear;
        public int PeakWorldRank;
        public int CurrentPop;
        public int PeakPop;
        public int CurrentArmy;
        public int TreasuryGold;
        public int Mandate;
        public int CrownAuth;

        public int WarsTotal;
        public int WarsWon;
        public int WarsLost;
        public int TotalCasualties;

        public string FirstRulerSummary = string.Empty;
        public string PeakRulerSummary = string.Empty;
        public string CurrentOrLastRulerSummary = string.Empty;

        public List<KeyValuePair<int, string>> KeyDates = new List<KeyValuePair<int, string>>();
        public List<string> LeadParagraphs = new List<string>();
        public List<WikiPeriodEntry> Periods = new List<WikiPeriodEntry>();
        public List<WarArchiveRecord> Wars = new List<WarArchiveRecord>();
        public List<RulerReignRecord> Rulers = new List<RulerReignRecord>();

        public string TerritoryProseZh = string.Empty;
        public string PoliticsProseZh = string.Empty;
        public string DiplomacyProseZh = string.Empty;
        public string MilitaryProseZh = string.Empty;
        public string PopEconProseZh = string.Empty;
        public string CultureReligionProseZh = string.Empty;

        public List<WikiCityEntry> TopCities = new List<WikiCityEntry>();
        public List<WikiGeneralEntry> NotableGenerals = new List<WikiGeneralEntry>();
        public List<string> ActiveDecreesZh = new List<string>();
        public List<string> ControlledWondersZh = new List<string>();
        public List<string> SilkRoadNodesZh = new List<string>();

        public List<WikiLinkEntry> HeldTitles = new List<WikiLinkEntry>();
        public List<WikiLinkEntry> DiplomacyLinks = new List<WikiLinkEntry>();
        public List<WikiLinkEntry> SeeAlsoLinks = new List<WikiLinkEntry>();
        public List<ChronicleMilestone> Milestones = new List<ChronicleMilestone>();
    }

    public sealed class WikiHomeRecordEntry
    {
        public string LabelZh = string.Empty;
        public string ValueZh = string.Empty;
        public long TargetRealmId;
    }

    public sealed class WikiDirectoryItem
    {
        public long RealmId;
        public string Name = string.Empty;
        public string DynastyName = string.Empty;
        public string CivCircleZh = string.Empty;
        public int ArchStyle;
        public int Tier;
        public string TierLabelZh = string.Empty;
        public string GovLabelZh = string.Empty;
        public string ColorHex = "C8B080";
        public bool IsAlive;
        public int FoundedYear;
        public int FallenYear;
        public int CurrentCities;
        public int PeakCities;
        public int CurrentPop;
        public int PeakPop;
    }

    public sealed class WikiHomeSummary
    {
        public int CurrentYear;
        public string EraNameZh = string.Empty;
        public int AliveRealmCount;
        public int FallenRealmCount;
        public int TotalWorldPop;
        public List<WikiHomeRecordEntry> WorldRecords = new List<WikiHomeRecordEntry>();
        public List<WikiDirectoryItem> Directory = new List<WikiDirectoryItem>();
    }

    /// <summary>
    /// 交互式国家百科疆域图数据包（支持拖拽平移、滚轮缩放、悬停反算国名 Tooltip 与点击跳转 Wiki）。
    /// FullWorldTex 为全图高对比古舆图（不含硬烘焙右上角小地图），LocatorInsetTex 为等比全球定位底图。
    /// </summary>
    public sealed class InteractiveWikiMapBundle
    {
        public long FocusRealmId;
        public int MapMode; // 0=现今, 1=极盛, 2=区划, 3=世界历史版图
        public int SnapshotYear;
        public Texture2D FullWorldTex;
        public Sprite FullWorldSprite;
        public Texture2D LocatorInsetTex;
        public Sprite LocatorInsetSprite;
        public int Zw;
        public int Zh;
        public byte[] ZoneState;
        public long[] ZoneOwner;
        public long[] ZoneCityId;
        public Dictionary<long, string> OwnerNames = new Dictionary<long, string>(32);
        public float FocusCenterU = 0.5f;
        public float FocusCenterV = 0.5f;
        public float DefaultZoom = 1.6f;
        public bool IsPeakSnapshot;
        public int BuildYear;
        public int InstVersion;
    }

    public sealed class WikiHistoryEpochEntry
    {
        public int FrameIndex; // -1 = live current world
        public int Year;
        public string LabelZh = string.Empty;
        public string Headline = string.Empty;
    }

    // =========================================================================
    // 「一国一 Wiki」国家历史百科数据引擎 + 战史档案 + 320x190 疆域缩略图生成器
    // =========================================================================

    public static class CK3NationWikiSystem
    {
        private const string KeyWarArchive = "ck3_war_archive";
        private const int MaxWarArchiveEntries = 240;

        public const int MapModeCurrent = 0;
        public const int MapModePeak = 1;
        public const int MapModeDistricts = 2;
        public const int MapModeWorldHistory = 3;

        private const int WikiMapW = 440;
        private const int WikiMapH = 260;
        private const int MaxWikiMapCache = 32;
        private const int MaxInteractiveMapCache = 12;
        private const int MaxWorldHistMapCache = 8;
        private const int MaxNationDataCache = 16;

        // 像素级水文分类：0=陆地, 1=开阔海洋/海峡, 2=内陆河流/支流, 3=宽阔江河核心/内陆湖泊
        private const byte HydroLand = 0;
        private const byte HydroOcean = 1;
        private const byte HydroRiver = 2;
        private const byte HydroLake = 3;

        private sealed class CachedMapEntry
        {
            public Texture2D Tex;
            public Sprite Sprite;
            public int BuildYear;
            public int InstVersion;
        }

        private sealed class CachedNationWikiEntry
        {
            public NationWikiData Data;
            public int Year;
            public int InstVersion;
            public int DynastyVersion;
            public int WarCount;
        }

        private static readonly Dictionary<long, WarArchiveRecord> WarArchive = new Dictionary<long, WarArchiveRecord>(128);
        private static bool _loaded;

        private static readonly Dictionary<long, CachedMapEntry> MapCache = new Dictionary<long, CachedMapEntry>(MaxWikiMapCache);
        private static readonly Queue<long> MapCacheOrder = new Queue<long>(MaxWikiMapCache);

        private static readonly Dictionary<long, InteractiveWikiMapBundle> InteractiveMapCache = new Dictionary<long, InteractiveWikiMapBundle>(MaxInteractiveMapCache);
        private static readonly Queue<long> InteractiveMapCacheOrder = new Queue<long>(MaxInteractiveMapCache);

        private static readonly Dictionary<int, InteractiveWikiMapBundle> WorldHistoryMapCache = new Dictionary<int, InteractiveWikiMapBundle>(MaxWorldHistMapCache);
        private static readonly Queue<int> WorldHistoryMapCacheOrder = new Queue<int>(MaxWorldHistMapCache);

        private static readonly Dictionary<long, CachedNationWikiEntry> NationDataCache = new Dictionary<long, CachedNationWikiEntry>(MaxNationDataCache);
        private static readonly Queue<long> NationDataCacheOrder = new Queue<long>(MaxNationDataCache);
        private static WikiHomeSummary _cachedHomeSummary;
        private static int _cachedHomeYear = -1;
        private static int _cachedHomeInstVer = -1;
        private static int _cachedHomeWarCount = -1;

        // Static reusable pixel buffers (eliminates LOH allocations when building Wiki maps)
        private static Color32[] _fullPxScratch;
        private static Color32[] _insetPxScratch;
        private static int[] _pixZoneIdxScratch;

        // Cached tile-accurate world hydrology raster (separates open ocean vs continuous rivers & lakes)
        private static byte[] _hydroMask;
        private static byte[] _hydroWaterDist;
        private static byte[] _hydroRawScratch;
        private static byte[] _hydroBudgetScratch;
        private static bool[] _insetOceanScratch;
        private static int _hydroW;
        private static int _hydroH;
        private static int _hydroMapW;
        private static int _hydroMapH;
        private static float _hydroBuildRealtime = -999f;

        // 反射只读访问 CK3MapReplaySystem 历史帧与调色板，用于渲染已亡古国/极盛疆域缩略图
        private static readonly FieldInfo ReplayFramesField = AccessTools.Field(typeof(CK3MapReplaySystem), "Frames");
        private static readonly FieldInfo ReplayPolPaletteField = AccessTools.Field(typeof(CK3MapReplaySystem), "PolPalette");
        private static readonly FieldInfo ReplayZwField = AccessTools.Field(typeof(CK3MapReplaySystem), "_zw");
        private static readonly FieldInfo ReplayZhField = AccessTools.Field(typeof(CK3MapReplaySystem), "_zh");

        // =====================================================================
        // 1. 生命周期与战史持久化 (map_stats["ck3_war_archive"])
        // =====================================================================

        public static void OnWorldCleared()
        {
            WarArchive.Clear();
            _loaded = false;
            NationDataCache.Clear();
            NationDataCacheOrder.Clear();
            _cachedHomeSummary = null;
            _cachedHomeYear = -1;
            _cachedHomeInstVer = -1;
            _cachedHomeWarCount = -1;
            _hydroW = 0;
            _hydroH = 0;
            _hydroMapW = 0;
            _hydroMapH = 0;
            _hydroBuildRealtime = -999f;
            ClearMapCache();
        }

        public static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;
            WarArchive.Clear();

            if (World.world == null || World.world.map_stats == null || World.world.map_stats.custom_data == null) return;
            string raw;
            World.world.map_stats.custom_data.get(KeyWarArchive, out raw, string.Empty);
            if (string.IsNullOrEmpty(raw)) return;

            string[] rows = raw.Split(';');
            for (int i = 0; i < rows.Length; i++)
            {
                if (string.IsNullOrEmpty(rows[i])) continue;
                string[] f = rows[i].Split('|');
                if (f.Length < 13) continue;
                long wid;
                if (!long.TryParse(f[0], out wid) || wid <= 0L) continue;

                WarArchiveRecord r = new WarArchiveRecord
                {
                    WarId = wid,
                    WarName = Unesc(f[1]),
                    AttackerName = Unesc(f[5]),
                    DefenderName = Unesc(f[7]),
                    ReasonZh = Unesc(f[8]),
                    TermsSummaryZh = Unesc(f[12])
                };
                int.TryParse(f[2], out r.StartYear);
                int.TryParse(f[3], out r.EndYear);
                long.TryParse(f[4], out r.AttackerId);
                long.TryParse(f[6], out r.DefenderId);
                int.TryParse(f[9], out r.WinnerSide);
                int.TryParse(f[10], out r.AttackerDeaths);
                int.TryParse(f[11], out r.DefenderDeaths);
                WarArchive[wid] = r;
            }
        }

        public static void FlushToMapStats()
        {
            if (World.world == null || World.world.map_stats == null) return;
            if (World.world.map_stats.custom_data == null) World.world.map_stats.custom_data = new SaveCustomData();
            if (WarArchive.Count == 0)
            {
                World.world.map_stats.custom_data.set(KeyWarArchive, string.Empty);
                return;
            }

            List<WarArchiveRecord> list = new List<WarArchiveRecord>(WarArchive.Values);
            list.Sort((a, b) => b.StartYear.CompareTo(a.StartYear));

            StringBuilder sb = new StringBuilder(1024);
            int max = Math.Min(list.Count, MaxWarArchiveEntries);
            for (int i = 0; i < max; i++)
            {
                WarArchiveRecord r = list[i];
                if (r == null || r.WarId <= 0L) continue;
                if (sb.Length > 0) sb.Append(';');
                sb.Append(r.WarId).Append('|')
                  .Append(Esc(r.WarName)).Append('|')
                  .Append(r.StartYear).Append('|')
                  .Append(r.EndYear).Append('|')
                  .Append(r.AttackerId).Append('|')
                  .Append(Esc(r.AttackerName)).Append('|')
                  .Append(r.DefenderId).Append('|')
                  .Append(Esc(r.DefenderName)).Append('|')
                  .Append(Esc(r.ReasonZh)).Append('|')
                  .Append(r.WinnerSide).Append('|')
                  .Append(r.AttackerDeaths).Append('|')
                  .Append(r.DefenderDeaths).Append('|')
                  .Append(Esc(r.TermsSummaryZh));
            }
            World.world.map_stats.custom_data.set(KeyWarArchive, sb.ToString());
        }

        public static void ClearMapCache()
        {
            foreach (KeyValuePair<long, CachedMapEntry> kv in MapCache)
            {
                DestroyMapEntry(kv.Value);
            }
            MapCache.Clear();
            MapCacheOrder.Clear();

            foreach (KeyValuePair<long, InteractiveWikiMapBundle> kv in InteractiveMapCache)
            {
                DestroyInteractiveBundle(kv.Value);
            }
            InteractiveMapCache.Clear();
            InteractiveMapCacheOrder.Clear();

            foreach (KeyValuePair<int, InteractiveWikiMapBundle> kv in WorldHistoryMapCache)
            {
                DestroyInteractiveBundle(kv.Value);
            }
            WorldHistoryMapCache.Clear();
            WorldHistoryMapCacheOrder.Clear();
        }

        public static void RecordCompletedWar(War w, WarWinner winner, string termsSummaryZh)
        {
            if (w == null) return;
            EnsureLoaded();

            int curYear = Date.getCurrentYear();
            int startYr = Math.Max(1, curYear - Math.Max(0, w.getAge()));
            Kingdom atk = w.main_attacker;
            Kingdom def = w.main_defender;

            WarArchiveRecord rec;
            if (!WarArchive.TryGetValue(w.id, out rec) || rec == null)
            {
                rec = new WarArchiveRecord { WarId = w.id };
                WarArchive[w.id] = rec;
            }

            string atkName = atk != null ? atk.name : (string.IsNullOrEmpty(rec.AttackerName) ? "攻方" : rec.AttackerName);
            string defName = def != null ? def.name : (string.IsNullOrEmpty(rec.DefenderName) ? "守方" : rec.DefenderName);

            rec.WarName = !string.IsNullOrEmpty(w.name) ? w.name : string.Format("{0}伐{1}之战", atkName, defName);
            if (rec.StartYear <= 0) rec.StartYear = startYr;
            rec.EndYear = curYear;
            if (atk != null) rec.AttackerId = atk.id;
            rec.AttackerName = atkName;
            if (def != null) rec.DefenderId = def.id;
            rec.DefenderName = defName;
            if (string.IsNullOrEmpty(rec.ReasonZh)) rec.ReasonZh = ResolveWarReasonZh(w);

            if (winner == WarWinner.Attackers) rec.WinnerSide = 1;
            else if (winner == WarWinner.Defenders) rec.WinnerSide = -1;
            else rec.WinnerSide = 0;

            if (w.data != null)
            {
                rec.AttackerDeaths = Math.Max(rec.AttackerDeaths, (int)w.data.dead_attackers);
                rec.DefenderDeaths = Math.Max(rec.DefenderDeaths, (int)w.data.dead_defenders);
            }
            rec.TermsSummaryZh = string.IsNullOrEmpty(termsSummaryZh)
                ? (rec.WinnerSide == 1 ? (atkName + "胜和") : (rec.WinnerSide == -1 ? (defName + "守胜") : "白和停战"))
                : termsSummaryZh;
        }

        public static void SnapshotActiveWars()
        {
            if (World.world == null || World.world.wars == null || World.world.wars.list == null) return;
            EnsureLoaded();

            int curYear = Date.getCurrentYear();
            List<War> wars = World.world.wars.list;
            HashSet<long> activeIds = new HashSet<long>();

            for (int i = 0; i < wars.Count; i++)
            {
                War w = wars[i];
                if (w == null || !w.isAlive()) continue;
                if (w.hasEnded())
                {
                    WarArchiveRecord ended;
                    if (WarArchive.TryGetValue(w.id, out ended) && ended != null && ended.EndYear == 0)
                    {
                        RecordCompletedWar(w, w.data != null ? w.data.winner : WarWinner.Peace, ended.TermsSummaryZh);
                    }
                    continue;
                }

                activeIds.Add(w.id);
                Kingdom atk = w.main_attacker;
                Kingdom def = w.main_defender;
                if (atk == null || def == null) continue;

                WarArchiveRecord rec;
                if (!WarArchive.TryGetValue(w.id, out rec) || rec == null)
                {
                    rec = new WarArchiveRecord
                    {
                        WarId = w.id,
                        StartYear = Math.Max(1, curYear - Math.Max(0, w.getAge())),
                        EndYear = 0,
                        WinnerSide = 0
                    };
                    WarArchive[w.id] = rec;
                }

                rec.WarName = !string.IsNullOrEmpty(w.name) ? w.name : string.Format("{0}伐{1}之战", atk.name, def.name);
                rec.AttackerId = atk.id;
                rec.AttackerName = atk.name;
                rec.DefenderId = def.id;
                rec.DefenderName = def.name;
                rec.ReasonZh = ResolveWarReasonZh(w);
                if (w.data != null)
                {
                    rec.AttackerDeaths = Math.Max(rec.AttackerDeaths, (int)w.data.dead_attackers);
                    rec.DefenderDeaths = Math.Max(rec.DefenderDeaths, (int)w.data.dead_defenders);
                }
                if (string.IsNullOrEmpty(rec.TermsSummaryZh)) rec.TermsSummaryZh = "交战进行中";
            }

            // 标记已从内存消失但尚未封存结束年的旧战事
            foreach (KeyValuePair<long, WarArchiveRecord> kv in WarArchive)
            {
                WarArchiveRecord r = kv.Value;
                if (r != null && r.EndYear == 0 && !activeIds.Contains(r.WarId))
                {
                    r.EndYear = curYear;
                    if (r.TermsSummaryZh == "交战进行中") r.TermsSummaryZh = "战事终结";
                }
            }
        }

        public static List<WarArchiveRecord> GetWarsForRealm(long realmId)
        {
            EnsureLoaded();
            SnapshotActiveWars();
            List<WarArchiveRecord> result = new List<WarArchiveRecord>(16);
            if (realmId <= 0L) return result;

            foreach (KeyValuePair<long, WarArchiveRecord> kv in WarArchive)
            {
                WarArchiveRecord r = kv.Value;
                if (r != null && (r.AttackerId == realmId || r.DefenderId == realmId))
                {
                    result.Add(r);
                }
            }
            result.Sort((a, b) => b.StartYear.CompareTo(a.StartYear));
            return result;
        }

        public static string CivCircleLabel(int archStyle)
        {
            switch (archStyle)
            {
                case CK3InstitutionSystem.ArchEastAsia: return "华夏儒家文明圈";
                case CK3InstitutionSystem.ArchJapanese: return "东瀛和风文明圈";
                case CK3InstitutionSystem.ArchSEAsia: return "中南半岛佛国圈";
                case CK3InstitutionSystem.ArchWestern: return "西欧封建基督圈";
                case CK3InstitutionSystem.ArchByzantine: return "拜占庭东正文明圈";
                case CK3InstitutionSystem.ArchMENA: return "波斯大食绿洲圈";
                case CK3InstitutionSystem.ArchIndian: return "南亚婆罗门文明圈";
                case CK3InstitutionSystem.ArchSteppe: return "欧亚草原游牧圈";
                default: return "古典文明圈";
            }
        }

        // =====================================================================
        // 2. 百科首页数据构建 (BuildWikiHomeSummary)
        // =====================================================================

        public static WikiHomeSummary BuildWikiHomeSummary()
        {
            EnsureLoaded();
            int curYr = Date.getCurrentYear();
            int instVer = CK3InstitutionSystem.StateVersion;
            int warCnt = WarArchive.Count;
            if (_cachedHomeSummary != null && _cachedHomeYear == curYr && _cachedHomeInstVer == instVer && _cachedHomeWarCount == warCnt)
            {
                return _cachedHomeSummary;
            }

            SnapshotActiveWars();
            CK3KingdomArchive.SnapshotAllRealms();

            WikiHomeSummary home = new WikiHomeSummary
            {
                CurrentYear = curYr,
                EraNameZh = ResolveEraNameZh()
            };

            List<FallenRealmRecord> all = CK3KingdomArchive.GetAllNotableRealms();
            if (all == null) all = new List<FallenRealmRecord>(0);

            WikiDirectoryItem largestAlive = null;
            WikiDirectoryItem largestAlivePop = null;
            WikiDirectoryItem oldestAlive = null;
            WikiDirectoryItem longestFallen = null;
            WikiDirectoryItem peakTerritory = null;
            int longestFallenSpan = -1;

            // Scan live rulers & top city for 《萬國沙盤》 6 World Records
            string longestRulerText = string.Empty;
            long longestRulerRealmId = -1L;
            int bestRulerAge = -1;

            string topCityText = string.Empty;
            long topCityRealmId = -1L;
            int bestCityPop = -1;

            if (World.world != null && World.world.kingdoms != null && World.world.kingdoms.list != null)
            {
                List<Kingdom> ks = World.world.kingdoms.list;
                for (int i = 0; i < ks.Count; i++)
                {
                    Kingdom lk = ks[i];
                    if (lk == null || !lk.isAlive() || !lk.isCiv() || lk.wild) continue;
                    if (lk.hasKing() && lk.king != null && lk.king.isAlive())
                    {
                        int rAge = lk.king.getAge();
                        if (rAge > bestRulerAge)
                        {
                            bestRulerAge = rAge;
                            longestRulerRealmId = lk.id;
                            longestRulerText = string.Format("{0}（{1} · 龄 {2} 岁）", lk.king.getName(), lk.name, rAge);
                        }
                    }
                    if (lk.cities != null)
                    {
                        for (int c = 0; c < lk.cities.Count; c++)
                        {
                            City ct = lk.cities[c];
                            if (ct == null || !ct.isAlive()) continue;
                            int cp = ct.getPopulationPeople();
                            if (cp > bestCityPop)
                            {
                                bestCityPop = cp;
                                topCityRealmId = lk.id;
                                topCityText = string.Format("{0}（{1} · {2} 人）", ct.name, lk.name, cp);
                            }
                        }
                    }
                }
            }

            for (int i = 0; i < all.Count; i++)
            {
                FallenRealmRecord r = all[i];
                if (r == null || r.Id <= 0L) continue;

                Kingdom live = GetLiveKingdom(r.Id);
                bool alive = live != null;
                int arch = live != null
                    ? CK3InstitutionSystem.GetKingdomArchStyle(live)
                    : ResolveFallbackArchStyle(r.Id, r.Gov);

                int curCities = alive ? live.countCities() : 0;
                int curPop = alive ? live.getPopulationPeople() : 0;
                int peakCities = Math.Max(r.PeakCities, curCities);
                int peakPop = Math.Max(r.PeakPop, curPop);
                int endYear = (!alive && r.FallenYear > 0) ? r.FallenYear : home.CurrentYear;
                int span = Math.Max(0, endYear - r.FoundedYear);

                string dynasty = r.LastClan ?? string.Empty;
                if (alive && live.hasKing() && live.king != null && live.king.hasClan() && live.king.clan != null)
                {
                    dynasty = live.king.clan.name ?? dynasty;
                }

                int dirStyle = (alive && live.getCulture() != null)
                    ? CK3DynastySystem.GetOrAssignCultureNamingStyle(live.getCulture(), live)
                    : ResolveStyleFromArch(arch);
                string dirCircleZh = CK3DynastySystem.GetCultureCircleName(dirStyle);

                WikiDirectoryItem item = new WikiDirectoryItem
                {
                    RealmId = r.Id,
                    Name = string.IsNullOrEmpty(r.Name) ? ("古国#" + r.Id) : r.Name,
                    DynastyName = string.IsNullOrEmpty(dynasty) ? "诸侯世系" : dynasty,
                    CivCircleZh = dirCircleZh,
                    ArchStyle = arch,
                    Tier = r.Tier,
                    TierLabelZh = CK3InstitutionSystem.TierLabel(r.Tier),
                    GovLabelZh = CK3InstitutionSystem.GovLabel(r.Gov),
                    ColorHex = string.IsNullOrEmpty(r.ColorHex) ? "C8B080" : r.ColorHex,
                    IsAlive = alive,
                    FoundedYear = r.FoundedYear,
                    FallenYear = alive ? 0 : r.FallenYear,
                    CurrentCities = curCities,
                    PeakCities = peakCities,
                    CurrentPop = curPop,
                    PeakPop = peakPop
                };
                home.Directory.Add(item);

                if (alive)
                {
                    home.AliveRealmCount++;
                    home.TotalWorldPop += curPop;
                    if (largestAlive == null || curCities > largestAlive.CurrentCities ||
                        (curCities == largestAlive.CurrentCities && curPop > largestAlive.CurrentPop))
                    {
                        largestAlive = item;
                    }
                    if (largestAlivePop == null || curPop > largestAlivePop.CurrentPop)
                    {
                        largestAlivePop = item;
                    }
                    if (oldestAlive == null || item.FoundedYear < oldestAlive.FoundedYear ||
                        (item.FoundedYear == oldestAlive.FoundedYear && curCities > oldestAlive.CurrentCities))
                    {
                        oldestAlive = item;
                    }
                }
                else
                {
                    home.FallenRealmCount++;
                    if (span > longestFallenSpan)
                    {
                        longestFallenSpan = span;
                        longestFallen = item;
                    }
                }

                if (peakTerritory == null || peakCities > peakTerritory.PeakCities) peakTerritory = item;
            }

            // 6 项《萬國沙盤》世界之最（全部可点击直达对应国家 Wiki）
            if (largestAlive != null)
            {
                home.WorldRecords.Add(new WikiHomeRecordEntry
                {
                    LabelZh = "疆域最大国",
                    ValueZh = string.Format("{0}（{1} 城 · {2} 人）", largestAlive.Name, largestAlive.CurrentCities, largestAlive.CurrentPop),
                    TargetRealmId = largestAlive.RealmId
                });
            }
            if (largestAlivePop != null)
            {
                home.WorldRecords.Add(new WikiHomeRecordEntry
                {
                    LabelZh = "人口第一国",
                    ValueZh = string.Format("{0}（{1} 人）", largestAlivePop.Name, largestAlivePop.CurrentPop),
                    TargetRealmId = largestAlivePop.RealmId
                });
            }
            if (longestRulerRealmId > 0L)
            {
                home.WorldRecords.Add(new WikiHomeRecordEntry
                {
                    LabelZh = "在位最久在世君主",
                    ValueZh = longestRulerText,
                    TargetRealmId = longestRulerRealmId
                });
            }
            if (topCityRealmId > 0L)
            {
                home.WorldRecords.Add(new WikiHomeRecordEntry
                {
                    LabelZh = "人口最多名城",
                    ValueZh = topCityText,
                    TargetRealmId = topCityRealmId
                });
            }
            if (oldestAlive != null)
            {
                home.WorldRecords.Add(new WikiHomeRecordEntry
                {
                    LabelZh = "最古老存续国",
                    ValueZh = string.Format("{0}（始第 {1} 年 · 存 {2} 载）", oldestAlive.Name, oldestAlive.FoundedYear, Math.Max(0, curYr - oldestAlive.FoundedYear)),
                    TargetRealmId = oldestAlive.RealmId
                });
            }
            if (longestFallen != null)
            {
                home.WorldRecords.Add(new WikiHomeRecordEntry
                {
                    LabelZh = "享国最久已亡帝国",
                    ValueZh = string.Format("{0}（享国 {1} 载 · 峰 {2} 城）", longestFallen.Name, longestFallenSpan, longestFallen.PeakCities),
                    TargetRealmId = longestFallen.RealmId
                });
            }
            else if (peakTerritory != null)
            {
                home.WorldRecords.Add(new WikiHomeRecordEntry
                {
                    LabelZh = "历代极盛疆域",
                    ValueZh = string.Format("{0}（巅峰 {1} 城邑）", peakTerritory.Name, peakTerritory.PeakCities),
                    TargetRealmId = peakTerritory.RealmId
                });
            }

            _cachedHomeSummary = home;
            _cachedHomeYear = curYr;
            _cachedHomeInstVer = instVer;
            _cachedHomeWarCount = WarArchive.Count;
            return home;
        }

        // =====================================================================
        // 3. 「一国一 Wiki」完整国家百科构建 (BuildNationWiki，带轻量 LRU 缓存)
        // =====================================================================

        public static NationWikiData BuildNationWiki(long realmId)
        {
            EnsureLoaded();
            CK3DynastySystem.EnsureLoaded();
            int curYear = Date.getCurrentYear();
            int instVer = CK3InstitutionSystem.StateVersion;
            int dynVer = CK3DynastySystem.StateVersion;
            int warCnt = WarArchive.Count;

            CachedNationWikiEntry cached;
            if (NationDataCache.TryGetValue(realmId, out cached) && cached != null && cached.Data != null &&
                cached.Year == curYear && cached.InstVersion == instVer && cached.DynastyVersion == dynVer && cached.WarCount == warCnt)
            {
                return cached.Data;
            }

            SnapshotActiveWars();
            CK3KingdomArchive.SnapshotAllRealms();

            FallenRealmRecord rec;
            CK3KingdomArchive.TryGetRecord(realmId, out rec);
            Kingdom live = GetLiveKingdom(realmId);

            NationWikiData w = new NationWikiData
            {
                RealmId = realmId,
                IsAlive = live != null
            };

            if (live != null)
            {
                KingdomInstitution info = CK3InstitutionSystem.GetInfo(live);
                w.Name = live.name;
                w.ArchStyle = CK3InstitutionSystem.GetKingdomArchStyle(live);
                w.Tier = info != null ? Math.Max(info.Tier, info.PrimaryTitleTier) : (rec != null ? rec.Tier : CK3InstitutionSystem.TierKingdom);
                w.Gov = info != null ? info.Gov : (rec != null ? rec.Gov : CK3InstitutionSystem.GovFeudal);
                w.CrownAuth = info != null ? info.CrownAuth : 1;
                w.Mandate = info != null ? info.Mandate : 65;
                w.SuccessionZh = CK3InstitutionSystem.SuccLabel(info != null ? info.SuccLaw : 0);
                w.PolicingLawZh = CK3UprisingEventSystem.PolicingLawLabel(CK3UprisingEventSystem.GetPolicingLaw(live));
                ColorAsset ca = live.getColor();
                w.ColorHex = ca != null ? ColorUtility.ToHtmlStringRGB(ca.getColorMain32()) : (rec != null ? rec.ColorHex : "C8B080");

                w.CurrentCities = live.countCities();
                w.MaxCities = live.getMaxCities();
                w.CurrentPop = live.getPopulationPeople();
                w.CurrentArmy = live.countTotalWarriors();
                w.TreasuryGold = (live.hasKing() && live.king != null) ? live.king.data.money : 0;
                w.FoundedYear = rec != null && rec.FoundedYear > 0 ? rec.FoundedYear : Math.Max(1, curYear - live.getAge());
                w.FallenYear = 0;
                w.LifespanYears = Math.Max(0, curYear - w.FoundedYear);
                w.PeakCities = Math.Max(w.CurrentCities, rec != null ? rec.PeakCities : 0);
                w.PeakPop = Math.Max(w.CurrentPop, rec != null ? rec.PeakPop : 0);

                if (live.capital != null && live.capital.isAlive())
                {
                    w.CapitalName = live.capital.name;
                    w.CapitalX = live.capital.city_center.x;
                    w.CapitalY = live.capital.city_center.y;
                    w.HasCapitalPos = true;
                }

                Culture cult = live.getCulture();
                w.CultureName = (cult != null && !string.IsNullOrEmpty(cult.name)) ? cult.name : "本土风俗";
                int namingStyle = CK3DynastySystem.GetOrAssignCultureNamingStyle(cult, live);
                w.EthnicityName = CK3DynastySystem.GetOrAssignEthnicityName(cult, live);
                w.CultureCircleZh = CK3DynastySystem.GetCultureCircleName(namingStyle);
                Religion rel = live.getReligion();
                w.ReligionName = (rel != null && !string.IsNullOrEmpty(rel.name)) ? rel.name : "古礼宗祀";
                Language lang = live.getLanguage();
                w.LanguageName = (lang != null && !string.IsNullOrEmpty(lang.name)) ? lang.name : w.CultureName + "语";
                if (lang != null && lang.isAlive())
                {
                    WanguoLanguageRecord lrec = CK3WanguoMetaSystem.GetOrCreateLanguage(lang);
                    if (lrec != null && !string.IsNullOrEmpty(lrec.ScriptName)) w.ScriptName = lrec.ScriptName;
                }

                if (live.hasKing() && live.king != null && live.king.hasClan() && live.king.clan != null)
                {
                    w.DynastyName = live.king.clan.name;
                }
                else
                {
                    w.DynastyName = (rec != null && !string.IsNullOrEmpty(rec.LastClan)) ? rec.LastClan : "王室宗系";
                }
            }
            else if (rec != null)
            {
                w.Name = string.IsNullOrEmpty(rec.Name) ? ("古国#" + realmId) : rec.Name;
                w.ArchStyle = ResolveFallbackArchStyle(realmId, rec.Gov);
                w.Tier = rec.Tier;
                w.Gov = rec.Gov;
                w.CrownAuth = 1;
                w.Mandate = 0;
                w.SuccessionZh = CK3InstitutionSystem.SuccLabel(CK3InstitutionSystem.DefaultSuccLawForGov(rec.Gov, 1));
                w.PolicingLawZh = "古制";
                w.ColorHex = string.IsNullOrEmpty(rec.ColorHex) ? "C8B080" : rec.ColorHex;
                w.FoundedYear = Math.Max(1, rec.FoundedYear);
                w.FallenYear = rec.FallenYear > 0 ? rec.FallenYear : curYear;
                w.LifespanYears = Math.Max(0, w.FallenYear - w.FoundedYear);
                w.EndCauseZh = string.IsNullOrEmpty(rec.CauseZh) ? "国祚断绝" : rec.CauseZh;
                w.PeakCities = rec.PeakCities;
                w.PeakPop = rec.PeakPop;
                w.DynastyName = string.IsNullOrEmpty(rec.LastClan) ? "古室遗系" : rec.LastClan;
                w.CapitalName = "故都遗址";
                w.CultureName = "史载古俗";
                w.ReligionName = "古礼祭祀";
                w.LanguageName = "雅言古语";
            }
            else
            {
                w.Name = "未载古国 #" + realmId;
                w.FoundedYear = 1;
                w.EndCauseZh = "史料散佚";
                w.CapitalName = "无考";
            }

            w.TierLabelZh = CK3InstitutionSystem.TierLabel(w.Tier);
            w.GovLabelZh = CK3InstitutionSystem.GovLabel(w.Gov);

            // 绑定宗室家族 ID（优先按王国归属，兜底按氏族名检索），供国家 Wiki 直跳家族百科
            w.DynastyHouseId = CK3DynastySystem.FindHouseIdForRealm(realmId);
            if (w.DynastyHouseId <= 0L && !string.IsNullOrEmpty(w.DynastyName))
            {
                DynastyHouseRecord byName = CK3DynastySystem.FindHouseByName(w.DynastyName);
                if (byName != null) w.DynastyHouseId = byName.HouseId;
            }
            if (w.DynastyHouseId > 0L)
            {
                DynastyHouseRecord dh = CK3DynastySystem.GetHouse(w.DynastyHouseId);
                if (dh != null && !string.IsNullOrEmpty(dh.Name) &&
                    (string.IsNullOrEmpty(w.DynastyName) || w.DynastyName == "王室宗系" || w.DynastyName == "古室遗系"))
                {
                    w.DynastyName = dh.Name;
                }
                if (dh != null && string.IsNullOrEmpty(w.CultureCircleZh))
                {
                    w.CultureCircleZh = CK3DynastySystem.GetCultureCircleName(dh.NamingStyle);
                }
                if (dh != null && string.IsNullOrEmpty(w.EthnicityName))
                {
                    w.EthnicityName = CK3DynastySystem.GetNamingStyleLabelZh(dh.NamingStyle) + "人";
                }
            }
            if (string.IsNullOrEmpty(w.CultureCircleZh))
            {
                w.CultureCircleZh = CK3DynastySystem.GetCultureCircleName(ResolveStyleFromArch(w.ArchStyle));
            }
            // 统一 CivCircleZh 与 CultureCircleZh 为同一真源，彻底根绝「西欧文化圈（华夏儒家文明圈）」冲突！
            w.CivCircleZh = w.CultureCircleZh;
            if (string.IsNullOrEmpty(w.EthnicityName))
            {
                w.EthnicityName = CK3DynastySystem.GetNamingStyleLabelZh(ResolveStyleFromArch(w.ArchStyle)) + "人";
            }
            w.SubtitleZh = w.IsAlive
                ? string.Format("{0} · {1}{2}（第 {3} 年至今）", w.CivCircleZh, w.GovLabelZh, w.TierLabelZh, w.FoundedYear)
                : string.Format("{0} · 历史政权（第 {1} 年 — 第 {2} 年，享国 {3} 载）", w.CivCircleZh, w.FoundedYear, w.FallenYear, w.LifespanYears);

            // 1) 峰年与历史排名
            w.PeakYear = w.IsAlive ? curYear : Math.Max(w.FoundedYear, (w.FoundedYear + w.FallenYear) / 2);
            w.PeakWorldRank = ComputeRealmRank(realmId);

            // 2) 历代君主、编年大事、战争档案
            List<RulerReignRecord> rulers = CK3HistoryBookSystem.GetRulerHistory(realmId);
            if (rulers != null) w.Rulers.AddRange(rulers);

            List<ChronicleMilestone> ms = CK3KingdomArchive.GetMilestonesForRealm(realmId);
            if (ms != null)
            {
                w.Milestones.AddRange(ms);
                w.Milestones.Sort((a, b) => b.Year.CompareTo(a.Year));
            }

            w.Wars = GetWarsForRealm(realmId);
            for (int i = 0; i < w.Wars.Count; i++)
            {
                WarArchiveRecord wr = w.Wars[i];
                w.WarsTotal++;
                w.TotalCasualties += Math.Max(0, wr.AttackerDeaths) + Math.Max(0, wr.DefenderDeaths);
                bool isAtk = wr.AttackerId == realmId;
                if ((isAtk && wr.WinnerSide == 1) || (!isAtk && wr.WinnerSide == -1)) w.WarsWon++;
                else if ((isAtk && wr.WinnerSide == -1) || (!isAtk && wr.WinnerSide == 1)) w.WarsLost++;
            }

            PopulateRulerSummaries(w, live, rec);
            PopulateKeyDates(w);
            PopulateCitiesAndGenerals(w, live);
            PopulateDecreesWondersSilkRoad(w, live);
            PopulateTitlesAndLinks(w, live);
            PopulateLeadAndPeriods(w);
            PopulateFactProseSections(w, live);

            if (NationDataCache.Count >= MaxNationDataCache && !NationDataCache.ContainsKey(realmId))
            {
                while (NationDataCacheOrder.Count > 0)
                {
                    long oldKey = NationDataCacheOrder.Dequeue();
                    if (NationDataCache.Remove(oldKey)) break;
                }
            }
            NationDataCache[realmId] = new CachedNationWikiEntry
            {
                Data = w,
                Year = curYear,
                InstVersion = instVer,
                DynastyVersion = dynVer,
                WarCount = WarArchive.Count
            };
            NationDataCacheOrder.Enqueue(realmId);

            return w;
        }

        private static void PopulateRulerSummaries(NationWikiData w, Kingdom live, FallenRealmRecord rec)
        {
            if (w.Rulers.Count > 0)
            {
                RulerReignRecord first = w.Rulers[0];
                w.FirstRulerSummary = string.Format("{0}（第{1}年即位）", first.RulerName, first.StartYear);

                RulerReignRecord best = first;
                for (int i = 1; i < w.Rulers.Count; i++)
                {
                    if (w.Rulers[i].Kills > best.Kills) best = w.Rulers[i];
                }
                w.PeakRulerSummary = string.Format("{0}（斩获 {1}）", best.RulerName, best.Kills);

                RulerReignRecord last = w.Rulers[w.Rulers.Count - 1];
                w.CurrentOrLastRulerSummary = string.Format("{0}{1}",
                    last.RulerName,
                    string.IsNullOrEmpty(last.ClanName) ? string.Empty : (" · " + last.ClanName + "氏"));
            }
            else if (live != null && live.hasKing() && live.king != null)
            {
                string nm = live.king.getName();
                w.FirstRulerSummary = nm;
                w.PeakRulerSummary = nm;
                w.CurrentOrLastRulerSummary = nm + (string.IsNullOrEmpty(w.DynastyName) ? string.Empty : (" · " + w.DynastyName + "氏"));
            }
            else if (rec != null && !string.IsNullOrEmpty(rec.LastRulerName))
            {
                w.FirstRulerSummary = rec.LastRulerName;
                w.PeakRulerSummary = rec.LastRulerName;
                w.CurrentOrLastRulerSummary = rec.LastRulerName;
            }
            else
            {
                w.FirstRulerSummary = "史无详载";
                w.PeakRulerSummary = "史无详载";
                w.CurrentOrLastRulerSummary = "摄政议会";
            }
        }

        private static void PopulateKeyDates(NationWikiData w)
        {
            w.KeyDates.Add(new KeyValuePair<int, string>(w.FoundedYear, "立国建号"));
            for (int i = w.Milestones.Count - 1; i >= 0 && w.KeyDates.Count < 7; i--)
            {
                ChronicleMilestone m = w.Milestones[i];
                if (m == null) continue;
                if (m.Kind == "立国" && m.Year == w.FoundedYear) continue;
                w.KeyDates.Add(new KeyValuePair<int, string>(m.Year, string.Format("[{0}] {1}", m.Kind, Truncate(m.SummaryZh, 22))));
            }
            if (!w.IsAlive && w.FallenYear > 0)
            {
                w.KeyDates.Add(new KeyValuePair<int, string>(w.FallenYear, "国祚覆灭：" + w.EndCauseZh));
            }
        }

        private static void PopulateCitiesAndGenerals(NationWikiData w, Kingdom live)
        {
            if (live == null || live.cities == null) return;

            for (int i = 0; i < live.cities.Count; i++)
            {
                City c = live.cities[i];
                if (c == null || !c.isAlive()) continue;
                w.TopCities.Add(new WikiCityEntry
                {
                    CityId = c.id,
                    Name = c.name,
                    IsCapital = (c == live.capital || c.isCapitalCity()),
                    Pop = c.getPopulationPeople(),
                    Unrest = CK3UprisingEventSystem.GetCityUnrest(c),
                    WorldX = c.city_center.x,
                    WorldY = c.city_center.y
                });

                if (c.army != null && c.army.isAlive())
                {
                    Actor cap = c.army.getCaptain();
                    if (cap != null && cap.isAlive())
                    {
                        w.NotableGenerals.Add(new WikiGeneralEntry
                        {
                            Name = cap.getName(),
                            Role = c.name + "军统帅",
                            Kills = cap.data.kills,
                            Age = cap.getAge(),
                            Alive = true
                        });
                    }
                }
            }

            if (live.hasKing() && live.king != null && live.king.isAlive())
            {
                w.NotableGenerals.Insert(0, new WikiGeneralEntry
                {
                    Name = live.king.getName(),
                    Role = "当朝君主",
                    Kills = live.king.data.kills,
                    Age = live.king.getAge(),
                    Alive = true
                });
            }

            w.TopCities.Sort((a, b) =>
            {
                if (a.IsCapital != b.IsCapital) return a.IsCapital ? -1 : 1;
                return b.Pop.CompareTo(a.Pop);
            });
            w.NotableGenerals.Sort((a, b) => b.Kills.CompareTo(a.Kills));
            if (w.NotableGenerals.Count > 8) w.NotableGenerals.RemoveRange(8, w.NotableGenerals.Count - 8);
        }

        private static void PopulateDecreesWondersSilkRoad(NationWikiData w, Kingdom live)
        {
            if (live != null)
            {
                List<ActiveDecreeRecord> decrees = CK3DecreeSystem.GetActiveDecrees(live);
                if (decrees != null)
                {
                    for (int i = 0; i < decrees.Count; i++)
                    {
                        w.ActiveDecreesZh.Add(string.Format("{0}（至第{1}年）",
                            CK3DecreeSystem.DecreeLabel(decrees[i].Type), decrees[i].EndYear));
                    }
                }
            }

            List<WonderControlInfo> wonders = CK3GrandStrategyExtras.GetAllWondersWithControllers();
            if (wonders != null)
            {
                for (int i = 0; i < wonders.Count; i++)
                {
                    if (wonders[i].ControllerKingdomId == w.RealmId)
                    {
                        w.ControlledWondersZh.Add(string.Format("{0}（{1}）", wonders[i].NameZh, wonders[i].EffectZh));
                    }
                }
            }

            List<SilkRoadNode> nodes = CK3GrandStrategyExtras.GetSilkRoadNodes();
            if (nodes != null)
            {
                for (int i = 0; i < nodes.Count; i++)
                {
                    if (nodes[i].ControllerKingdomId == w.RealmId)
                    {
                        w.SilkRoadNodesZh.Add(string.Format("{0}（繁荣{1}% · +{2}金/年）",
                            nodes[i].NameZh, nodes[i].Prosperity, nodes[i].GoldPerYear));
                    }
                }
            }
        }

        private static void PopulateTitlesAndLinks(NationWikiData w, Kingdom live)
        {
            int[] tiers =
            {
                CK3InstitutionSystem.TierHegemony,
                CK3InstitutionSystem.TierEmpire,
                CK3InstitutionSystem.TierKingdom,
                CK3InstitutionSystem.TierDuchy,
                CK3InstitutionSystem.TierMarquessate
            };

            for (int ti = 0; ti < tiers.Length; ti++)
            {
                int tr = tiers[ti];
                int cnt = CK3InstitutionSystem.GetDeJureTitleCount(tr);
                for (int i = 0; i < cnt && w.HeldTitles.Count < 8; i++)
                {
                    DeJureTitle t = CK3InstitutionSystem.GetDeJureTitle(tr, i);
                    if (t != null && t.Named && !t.Destroyed && t.HolderId == w.RealmId)
                    {
                        w.HeldTitles.Add(new WikiLinkEntry
                        {
                            Label = t.Display,
                            Tag = CK3InstitutionSystem.TierLabel(tr),
                            TargetRealmId = w.RealmId,
                            TitleTier = tr,
                            TitleIdx = i
                        });
                    }
                }
            }

            HashSet<long> seeAlsoIds = new HashSet<long>();
            seeAlsoIds.Add(w.RealmId);

            if (live != null)
            {
                Kingdom heg = CK3TributarySystem.GetHegemon(live);
                if (heg != null && heg.isAlive())
                {
                    w.DiplomacyLinks.Add(new WikiLinkEntry { Label = heg.name, Tag = "上国宗主", TargetRealmId = heg.id });
                    seeAlsoIds.Add(heg.id);
                    w.SeeAlsoLinks.Add(new WikiLinkEntry { Label = heg.name, Tag = "宗主国", TargetRealmId = heg.id });
                }

                List<Kingdom> vassals = CK3TributarySystem.GetVassals(live);
                if (vassals != null)
                {
                    for (int i = 0; i < vassals.Count && i < 8; i++)
                    {
                        Kingdom v = vassals[i];
                        if (v == null || !v.isAlive()) continue;
                        w.DiplomacyLinks.Add(new WikiLinkEntry { Label = v.name, Tag = "效忠封臣", TargetRealmId = v.id });
                        if (seeAlsoIds.Add(v.id))
                        {
                            w.SeeAlsoLinks.Add(new WikiLinkEntry { Label = v.name, Tag = "封臣", TargetRealmId = v.id });
                        }
                    }
                }

                AllianceBlocRecord bloc = CK3GrandStrategyExtras.GetBlocOf(live);
                if (bloc != null && bloc.MemberIds != null)
                {
                    for (int i = 0; i < bloc.MemberIds.Count; i++)
                    {
                        long mid = bloc.MemberIds[i];
                        if (mid == w.RealmId || !seeAlsoIds.Add(mid)) continue;
                        string mName = CK3HistoryBookSystem.GetRealmDisplayName(mid);
                        w.DiplomacyLinks.Add(new WikiLinkEntry { Label = mName, Tag = bloc.Name, TargetRealmId = mid });
                        w.SeeAlsoLinks.Add(new WikiLinkEntry { Label = mName, Tag = "同盟", TargetRealmId = mid });
                    }
                }
            }

            // 补充同文明圈同期列强（确保「参见条目」丰富丰满）
            if (World.world != null && World.world.kingdoms != null && World.world.kingdoms.list != null)
            {
                List<Kingdom> allKs = World.world.kingdoms.list;
                for (int i = 0; i < allKs.Count && w.SeeAlsoLinks.Count < 14; i++)
                {
                    Kingdom ok = allKs[i];
                    if (ok == null || !ok.isAlive() || !ok.isCiv() || ok.wild) continue;
                    if (CK3InstitutionSystem.GetKingdomArchStyle(ok) != w.ArchStyle) continue;
                    if (!seeAlsoIds.Add(ok.id)) continue;
                    w.SeeAlsoLinks.Add(new WikiLinkEntry { Label = ok.name, Tag = "同文明圈", TargetRealmId = ok.id });
                }
            }

            // 从战争对手与编年关联国补充「参见」超链接
            for (int i = 0; i < w.Wars.Count && w.SeeAlsoLinks.Count < 16; i++)
            {
                long oppId = w.Wars[i].AttackerId == w.RealmId ? w.Wars[i].DefenderId : w.Wars[i].AttackerId;
                string oppName = w.Wars[i].AttackerId == w.RealmId ? w.Wars[i].DefenderName : w.Wars[i].AttackerName;
                if (oppId > 0L && seeAlsoIds.Add(oppId))
                {
                    w.SeeAlsoLinks.Add(new WikiLinkEntry { Label = oppName, Tag = "宿敌/交战国", TargetRealmId = oppId });
                }
            }
            for (int i = 0; i < w.Milestones.Count && w.SeeAlsoLinks.Count < 12; i++)
            {
                long rid = w.Milestones[i].RelatedRealmId;
                if (rid > 0L && seeAlsoIds.Add(rid))
                {
                    string rname = !string.IsNullOrEmpty(w.Milestones[i].RelatedRealmName)
                        ? w.Milestones[i].RelatedRealmName
                        : CK3HistoryBookSystem.GetRealmDisplayName(rid);
                    w.SeeAlsoLinks.Add(new WikiLinkEntry { Label = rname, Tag = w.Milestones[i].Kind, TargetRealmId = rid });
                }
            }
        }

        private static void PopulateLeadAndPeriods(NationWikiData w)
        {
            // 两段标准维基百科导语
            if (w.IsAlive)
            {
                w.LeadParagraphs.Add(string.Format(
                    "{0}（{1}）是立国于第 {2} 年的{3}，奉行{4}与{5}，定都{6}，现由{7}主政。",
                    w.Name, w.CivCircleZh, w.FoundedYear, w.TierLabelZh, w.GovLabelZh, w.SuccessionZh,
                    string.IsNullOrEmpty(w.CapitalName) ? "王都" : w.CapitalName,
                    w.CurrentOrLastRulerSummary));
                w.LeadParagraphs.Add(string.Format(
                    "建国以来已历 {0} 载，现统辖 {1} 座城邑、治下生民 {2} 口、常备军力 {3} 人（历史上巅峰曾达 {4} 城、{5} 人口，综合位列天下第 {6}）。",
                    w.LifespanYears, w.CurrentCities, w.CurrentPop, w.CurrentArmy, w.PeakCities, w.PeakPop, Math.Max(1, w.PeakWorldRank)));
            }
            else
            {
                w.LeadParagraphs.Add(string.Format(
                    "{0}（{1}）是历史上存在于第 {2} 年至第 {3} 年的{4}，享国 {5} 载，奉行{6}，终因「{7}」而国祚断绝。",
                    w.Name, w.CivCircleZh, w.FoundedYear, w.FallenYear, w.TierLabelZh, w.LifespanYears, w.GovLabelZh, w.EndCauseZh));
                w.LeadParagraphs.Add(string.Format(
                    "该国鼎盛时期曾拥疆 {0} 座城邑、户口 {1} 人，史载共历战 {2} 役（胜 {3} 负 {4}），末代执政为{5}。",
                    w.PeakCities, w.PeakPop, w.WarsTotal, w.WarsWon, w.WarsLost, w.CurrentOrLastRulerSummary));
            }

            // 历史分期叙事（肇基初立 / 鼎盛拓土 / 中兴或衰落）
            int endYr = w.IsAlive ? Date.getCurrentYear() : w.FallenYear;
            int mid1 = w.FoundedYear + Math.Max(1, (endYr - w.FoundedYear) / 3);
            int mid2 = w.FoundedYear + Math.Max(2, ((endYr - w.FoundedYear) * 2) / 3);

            w.Periods.Add(new WikiPeriodEntry
            {
                PhaseTitle = "第一期 · 肇基立国",
                Subtitle = string.Format("第 {0} 年 — 第 {1} 年", w.FoundedYear, Math.Min(mid1, endYr)),
                StartYear = w.FoundedYear,
                EndYear = Math.Min(mid1, endYr),
                BodyZh = string.Format("第 {0} 年，{1}于{2}奠基建号，确立{3}体制与{4}秩序，开启{5}宗系在{6}的基业。",
                    w.FoundedYear, w.Name, string.IsNullOrEmpty(w.CapitalName) ? "本土" : w.CapitalName,
                    w.GovLabelZh, w.SuccessionZh, w.DynastyName, w.CivCircleZh)
            });

            if (endYr > w.FoundedYear + 4)
            {
                w.Periods.Add(new WikiPeriodEntry
                {
                    PhaseTitle = "第二期 · 拓土争雄",
                    Subtitle = string.Format("第 {0} 年 — 第 {1} 年", Math.Min(mid1, endYr), Math.Min(mid2, endYr)),
                    StartYear = Math.Min(mid1, endYr),
                    EndYear = Math.Min(mid2, endYr),
                    BodyZh = string.Format("国势渐张，历代君主南征北战（载录战事 {0} 役，胜 {1} 役），疆域极盛时达 {2} 座城邑、{3} 人口。",
                        w.WarsTotal, w.WarsWon, w.PeakCities, w.PeakPop)
                });
            }

            if (!w.IsAlive)
            {
                w.Periods.Add(new WikiPeriodEntry
                {
                    PhaseTitle = "第三期 · 倾颓覆灭",
                    Subtitle = string.Format("第 {0} 年 — 第 {1} 年", Math.Min(mid2, endYr), w.FallenYear),
                    StartYear = Math.Min(mid2, endYr),
                    EndYear = w.FallenYear,
                    BodyZh = string.Format("至第 {0} 年，{1}终因「{2}」失守宗庙，历代伟业尽归青史。", w.FallenYear, w.Name, w.EndCauseZh)
                });
            }
            else if (endYr > w.FoundedYear + 10)
            {
                w.Periods.Add(new WikiPeriodEntry
                {
                    PhaseTitle = "第三期 · 当世经略",
                    Subtitle = string.Format("第 {0} 年至今", Math.Min(mid2, endYr)),
                    StartYear = Math.Min(mid2, endYr),
                    EndYear = endYr,
                    BodyZh = string.Format("今朝由{0}主政，天命 {1}、常备军 {2} 人，正纵横于当世列强之间。",
                        w.CurrentOrLastRulerSummary, w.Mandate, w.CurrentArmy)
                });
            }
        }

        private static void PopulateFactProseSections(NationWikiData w, Kingdom live)
        {
            w.TerritoryProseZh = w.IsAlive
                ? string.Format("现统辖 {0} 座城邑（直辖上限 {1}），都城位于{2}；历史极盛疆域达 {3} 城。",
                    w.CurrentCities, w.MaxCities, string.IsNullOrEmpty(w.CapitalName) ? "王都" : w.CapitalName, w.PeakCities)
                : string.Format("历史上极盛时期统辖 {0} 座城邑，今疆土已并入他国或荒芜。", w.PeakCities);

            w.PoliticsProseZh = string.Format("实行{0}（王权 {1} 级），继承法为{2}，地方治安推行{3}；现行朝廷诏令 {4} 道。",
                w.GovLabelZh, w.CrownAuth + 1, w.SuccessionZh, w.PolicingLawZh, w.ActiveDecreesZh.Count);

            string dipExtra = w.DiplomacyLinks.Count > 0
                ? string.Format("现有关联宗藩/同盟 {0} 国。", w.DiplomacyLinks.Count)
                : "目前以独立自主外交为主，尚无固定宗藩绑定。";
            w.DiplomacyProseZh = dipExtra;

            w.MilitaryProseZh = w.IsAlive
                ? string.Format("现役常备战士 {0} 人，载录名将 {1} 位；建国以来历战 {2} 役（胜 {3} 负 {4}，累计伤亡 {5} 人）。",
                    w.CurrentArmy, w.NotableGenerals.Count, w.WarsTotal, w.WarsWon, w.WarsLost, w.TotalCasualties)
                : string.Format("史载历战 {0} 役（胜 {1} 负 {2}，累计双方伤亡 {3} 人）。",
                    w.WarsTotal, w.WarsWon, w.WarsLost, w.TotalCasualties);

            w.PopEconProseZh = w.IsAlive
                ? string.Format("治下现存人口 {0}（历史巅峰 {1}），君主私库积蓄 {2} 金；掌控丝路商道重镇 {3} 处。",
                    w.CurrentPop, w.PeakPop, w.TreasuryGold, w.SilkRoadNodesZh.Count)
                : string.Format("历史巅峰人口曾达 {0} 口。", w.PeakPop);

            string scriptPart = string.IsNullOrEmpty(w.ScriptName) ? string.Empty : ("（" + w.ScriptName + "）");
            w.CultureReligionProseZh = string.Format("隶属{0}，主体民族为「{1}」，主体文化为「{2}」，奉行「{3}」，通用「{4}」{5}；境内掌控世界奇观 {6} 座。",
                w.CivCircleZh,
                string.IsNullOrEmpty(w.EthnicityName) ? "本土民系" : w.EthnicityName,
                w.CultureName, w.ReligionName, w.LanguageName, scriptPart, w.ControlledWondersZh.Count);
        }

        private static int ResolveStyleFromArch(int archStyle)
        {
            switch (archStyle)
            {
                case CK3InstitutionSystem.ArchEastAsia: return 0;
                case CK3InstitutionSystem.ArchWestern: return 1;
                case CK3InstitutionSystem.ArchByzantine: return 2;
                case CK3InstitutionSystem.ArchMENA: return 3;
                case CK3InstitutionSystem.ArchJapanese: return 4;
                case CK3InstitutionSystem.ArchSteppe: return 5;
                case CK3InstitutionSystem.ArchIndian: return 6;
                case CK3InstitutionSystem.ArchSEAsia: return 7;
                default: return 0;
            }
        }

        // =====================================================================
        // 4. 高清 320x190 维基百科风疆域缩略图生成器 (GetWikiMapSprite)
        // =====================================================================

        public static Sprite GetWikiMapSprite(long realmId, bool preferHistoricalPeak)
        {
            if (World.world == null || World.world.zone_calculator == null) return null;

            long cacheKey = (realmId << 1) | (preferHistoricalPeak ? 1L : 0L);
            int curYear = Date.getCurrentYear();
            int instVer = CK3InstitutionSystem.StateVersion;

            CachedMapEntry cached;
            if (MapCache.TryGetValue(cacheKey, out cached) &&
                cached != null &&
                cached.Tex != null &&
                cached.Sprite != null &&
                cached.BuildYear == curYear &&
                cached.InstVersion == instVer)
            {
                return cached.Sprite;
            }

            if (MapCache.Count >= MaxWikiMapCache)
            {
                EvictOldestMap();
            }

            Texture2D tex = BuildWikiMapTexture(realmId, preferHistoricalPeak);
            if (tex == null) return null;

            Sprite sp = Sprite.Create(
                tex,
                new Rect(0f, 0f, tex.width, tex.height),
                new Vector2(0.5f, 0.5f),
                1f,
                0u,
                SpriteMeshType.FullRect);
            sp.hideFlags = HideFlags.HideAndDontSave;

            if (MapCache.TryGetValue(cacheKey, out cached))
            {
                DestroyMapEntry(cached);
            }

            MapCache[cacheKey] = new CachedMapEntry
            {
                Tex = tex,
                Sprite = sp,
                BuildYear = curYear,
                InstVersion = instVer
            };
            MapCacheOrder.Enqueue(cacheKey);
            return sp;
        }

        /// <summary>
        /// 获取或构建交互式国家历史百科疆域图数据包（向后兼容重载）。
        /// </summary>
        public static InteractiveWikiMapBundle GetOrBuildInteractiveMap(long realmId, bool peakMode)
        {
            return GetOrBuildInteractiveMap(realmId, peakMode ? MapModePeak : MapModeCurrent);
        }

        /// <summary>
        /// 获取或构建交互式国家历史百科疆域图数据包（支持 0=现今 / 1=极盛 / 2=区划；按 realmId + mapMode + Year/StateVersion 缓存复用，缩放拖拽零重建）。
        /// </summary>
        public static InteractiveWikiMapBundle GetOrBuildInteractiveMap(long realmId, int mapMode)
        {
            if (World.world == null || World.world.zone_calculator == null) return null;
            if (mapMode < MapModeCurrent || mapMode > MapModeDistricts) mapMode = MapModeCurrent;

            int curYear = Date.getCurrentYear();
            int instVer = CK3InstitutionSystem.StateVersion;
            long cacheKey = (realmId << 2) | (long)(mapMode & 3);

            InteractiveWikiMapBundle cached;
            if (InteractiveMapCache.TryGetValue(cacheKey, out cached) && cached != null && cached.FullWorldTex != null)
            {
                if (cached.BuildYear == curYear && cached.InstVersion == instVer)
                {
                    return cached;
                }
            }

            if (InteractiveMapCache.Count >= MaxInteractiveMapCache)
            {
                EvictOldestInteractiveMap();
            }

            InteractiveWikiMapBundle built = BuildInteractiveMapBundle(realmId, mapMode, curYear, instVer);
            if (built == null) return null;

            if (InteractiveMapCache.TryGetValue(cacheKey, out cached))
            {
                DestroyInteractiveBundle(cached);
            }

            InteractiveMapCache[cacheKey] = built;
            InteractiveMapCacheOrder.Enqueue(cacheKey);
            return built;
        }

        /// <summary>
        /// 获取百科首页「重要年代与世界历史地图」可选年代列表（全部历史回放帧 + 现今实时世界）。
        /// </summary>
        public static List<WikiHistoryEpochEntry> GetWorldHistoryEpochs()
        {
            List<WikiHistoryEpochEntry> list = new List<WikiHistoryEpochEntry>(16);
            int curYear = Date.getCurrentYear();
            try
            {
                CK3MapReplaySystem.EnsureLoaded();
                IList frames = ReplayFramesField != null ? ReplayFramesField.GetValue(null) as IList : null;
                if (frames != null && frames.Count > 0)
                {
                    FieldInfo yrF = null;
                    FieldInfo hlF = null;
                    for (int i = 0; i < frames.Count; i++)
                    {
                        object fr = frames[i];
                        if (fr == null) continue;
                        if (yrF == null)
                        {
                            yrF = AccessTools.Field(fr.GetType(), "Year");
                            hlF = AccessTools.Field(fr.GetType(), "Headline");
                        }
                        int fy = yrF != null ? (int)yrF.GetValue(fr) : (i + 1);
                        string hl = hlF != null ? (hlF.GetValue(fr) as string ?? string.Empty) : string.Empty;
                        list.Add(new WikiHistoryEpochEntry
                        {
                            FrameIndex = i,
                            Year = fy,
                            LabelZh = string.Format("第{0}年", fy),
                            Headline = hl
                        });
                    }
                }
            }
            catch { }

            // 末尾始终追加现今实时世界
            if (list.Count == 0 || list[list.Count - 1].Year < curYear)
            {
                list.Add(new WikiHistoryEpochEntry
                {
                    FrameIndex = -1,
                    Year = curYear,
                    LabelZh = string.Format("现今(第{0}年)", curYear),
                    Headline = "当代列国格局"
                });
            }
            else
            {
                list[list.Count - 1].FrameIndex = -1;
                list[list.Count - 1].LabelZh = string.Format("现今(第{0}年)", curYear);
            }
            return list;
        }

        /// <summary>
        /// 构建百科首页「世界历史地图」交互数据包（frameIndex &lt; 0 为现今全彩列国图，否则渲染对应历史帧）。
        /// </summary>
        public static InteractiveWikiMapBundle GetOrBuildWorldHistoryMap(int frameIndex)
        {
            if (World.world == null || World.world.zone_calculator == null) return null;

            int curYear = Date.getCurrentYear();
            int instVer = CK3InstitutionSystem.StateVersion;
            InteractiveWikiMapBundle cached;
            if (WorldHistoryMapCache.TryGetValue(frameIndex, out cached) && cached != null && cached.FullWorldTex != null)
            {
                if (frameIndex >= 0 || (cached.BuildYear == curYear && cached.InstVersion == instVer))
                {
                    return cached;
                }
            }

            if (WorldHistoryMapCache.Count >= MaxWorldHistMapCache)
            {
                while (WorldHistoryMapCacheOrder.Count > 0)
                {
                    int oldK = WorldHistoryMapCacheOrder.Dequeue();
                    InteractiveWikiMapBundle oldB;
                    if (WorldHistoryMapCache.TryGetValue(oldK, out oldB))
                    {
                        WorldHistoryMapCache.Remove(oldK);
                        DestroyInteractiveBundle(oldB);
                        break;
                    }
                }
            }

            InteractiveWikiMapBundle built = BuildWorldHistoryMapBundle(frameIndex, curYear, instVer);
            if (built == null) return null;

            if (WorldHistoryMapCache.TryGetValue(frameIndex, out cached)) DestroyInteractiveBundle(cached);
            WorldHistoryMapCache[frameIndex] = built;
            WorldHistoryMapCacheOrder.Enqueue(frameIndex);
            return built;
        }

        private static Color32[] RentFullPx(int count)
        {
            if (_fullPxScratch == null || _fullPxScratch.Length != count) _fullPxScratch = new Color32[count];
            return _fullPxScratch;
        }

        private static Color32[] RentInsetPx(int count)
        {
            if (_insetPxScratch == null || _insetPxScratch.Length != count) _insetPxScratch = new Color32[count];
            return _insetPxScratch;
        }

        private static int[] RentPixZoneIdx(int count)
        {
            if (_pixZoneIdxScratch == null || _pixZoneIdxScratch.Length != count) _pixZoneIdxScratch = new int[count];
            return _pixZoneIdxScratch;
        }

        private static bool[] RentInsetOcean(int count)
        {
            if (_insetOceanScratch == null || _insetOceanScratch.Length != count) _insetOceanScratch = new bool[count];
            return _insetOceanScratch;
        }

        /// <summary>
        /// 构建/复用全图像素级真实水文掩码（1:1 采样 WorldTile，完整保留 1 格细河流并分离海洋与内陆河湖）。
        /// 采用数学形态学开运算（8邻域切比雪夫距离 + 等步长 geodesic 扩张），使海岸线精确贴岸且河流从源头到入海口连续不断裂。
        /// </summary>
        private static void EnsureWorldHydrology(int zw, int zh, out int texW, out int texH, out byte[] hydro, out byte[] waterDist)
        {
            int mapW = MapBox.width > 0 ? MapBox.width : Math.Max(8, zw * 8);
            int mapH = MapBox.height > 0 ? MapBox.height : Math.Max(8, zh * 8);
            int maxMap = Math.Max(mapW, mapH);
            int longSide = Mathf.Clamp(maxMap, 512, 1024);

            if (mapW >= mapH)
            {
                texW = longSide;
                texH = Mathf.Clamp(Mathf.RoundToInt((float)longSide * mapH / Math.Max(1, mapW)), 256, 1024);
            }
            else
            {
                texH = longSide;
                texW = Mathf.Clamp(Mathf.RoundToInt((float)longSide * mapW / Math.Max(1, mapH)), 256, 1024);
            }

            float nowRt = Time.realtimeSinceStartup;
            if (_hydroMask != null && _hydroWaterDist != null &&
                _hydroW == texW && _hydroH == texH &&
                _hydroMapW == mapW && _hydroMapH == mapH &&
                (nowRt - _hydroBuildRealtime) < 12f)
            {
                hydro = _hydroMask;
                waterDist = _hydroWaterDist;
                return;
            }

            int pixTotal = texW * texH;
            if (_hydroMask == null || _hydroMask.Length != pixTotal) _hydroMask = new byte[pixTotal];
            if (_hydroWaterDist == null || _hydroWaterDist.Length != pixTotal) _hydroWaterDist = new byte[pixTotal];
            if (_hydroRawScratch == null || _hydroRawScratch.Length != pixTotal) _hydroRawScratch = new byte[pixTotal];
            if (_hydroBudgetScratch == null || _hydroBudgetScratch.Length != pixTotal) _hydroBudgetScratch = new byte[pixTotal];

            byte[] raw = _hydroRawScratch;
            byte[] dist = _hydroWaterDist;
            byte[] budget = _hydroBudgetScratch;
            hydro = _hydroMask;

            TileType deepType = TileLibrary.deep_ocean;
            TileType closeType = TileLibrary.close_ocean;
            bool canSampleTiles = (World.world != null && MapBox.width > 0 && MapBox.height > 0 && World.world.GetTile(0, 0) != null);
            int tileW = canSampleTiles ? MapBox.width : mapW;
            int tileH = canSampleTiles ? MapBox.height : mapH;
            float tileScale = Math.Max(1f, (float)texW / Math.Max(1, tileW));
            int minDeepDist = Mathf.Max(2, Mathf.RoundToInt(2f * tileScale));
            int minCloseDist = Mathf.Max(3, Mathf.RoundToInt(3f * tileScale));
            int minFallbackDist = Mathf.Max(4, Mathf.RoundToInt(4f * tileScale));
            int maxBudget = Mathf.Clamp(Mathf.RoundToInt(6f * tileScale), 6, 12);
            byte initDistCap = (byte)Math.Min(32, maxBudget + 6);

            // 1) 真实 WorldTile 采样（raw: 0=陆地, 1=浅水/河流, 2=近海, 3=深海），大地图下采样时优先保留细河流不丢像素
            for (int py = 0; py < texH; py++)
            {
                int ty0 = (int)((long)py * tileH / texH);
                int ty1 = Math.Max(ty0 + 1, (int)((long)(py + 1) * tileH / texH));
                if (ty1 > tileH) ty1 = tileH;
                int rowOff = py * texW;

                for (int px = 0; px < texW; px++)
                {
                    int tx0 = (int)((long)px * tileW / texW);
                    int tx1 = Math.Max(tx0 + 1, (int)((long)(px + 1) * tileW / texW));
                    if (tx1 > tileW) tx1 = tileW;

                    int total = 0;
                    int waterCnt = 0;
                    int deepCnt = 0;
                    int closeCnt = 0;

                    if (canSampleTiles)
                    {
                        for (int ty = ty0; ty < ty1; ty++)
                        {
                            for (int tx = tx0; tx < tx1; tx++)
                            {
                                WorldTile t = World.world.GetTileSimple(tx, ty);
                                if (t == null) continue;
                                TileType mt = t.main_type;
                                if (mt == null) continue;
                                total++;
                                if (mt.ocean || (mt.liquid && !mt.lava))
                                {
                                    waterCnt++;
                                    if (mt == deepType) deepCnt++;
                                    else if (mt == closeType) closeCnt++;
                                }
                            }
                        }
                    }

                    int pIdx = rowOff + px;
                    byte rc;
                    if (waterCnt == 0)
                    {
                        rc = 0;
                    }
                    else if (deepCnt * 2 >= total)
                    {
                        rc = 3;
                    }
                    else if ((deepCnt + closeCnt) * 2 >= total)
                    {
                        rc = 2;
                    }
                    else if (waterCnt * 2 >= total || deepCnt == 0)
                    {
                        // 细小河道（1格浅水/近海河道）在 2x2 下采样块内始终保留为连续水道
                        rc = 1;
                    }
                    else
                    {
                        rc = 0;
                    }

                    raw[pIdx] = rc;
                    dist[pIdx] = rc == 0 ? (byte)0 : initDistCap;
                    hydro[pIdx] = HydroLand;
                    budget[pIdx] = 0;
                }
            }

            // 2) 两遍精确 8 邻域切比雪夫距离变换（按真实瓦片比例缩放，各尺寸世界河宽判定完全一致）
            for (int py = 0; py < texH; py++)
            {
                int rowOff = py * texW;
                int prevRow = rowOff - texW;
                for (int px = 0; px < texW; px++)
                {
                    int pIdx = rowOff + px;
                    byte d = dist[pIdx];
                    if (d == 0) continue;
                    int best = d;
                    if (px > 0) { int v = dist[pIdx - 1] + 1; if (v < best) best = v; }
                    if (py > 0)
                    {
                        int v = dist[prevRow + px] + 1; if (v < best) best = v;
                        if (px > 0) { int v2 = dist[prevRow + px - 1] + 1; if (v2 < best) best = v2; }
                        if (px + 1 < texW) { int v3 = dist[prevRow + px + 1] + 1; if (v3 < best) best = v3; }
                    }
                    dist[pIdx] = (byte)best;
                }
            }

            for (int py = texH - 1; py >= 0; py--)
            {
                int rowOff = py * texW;
                int nextRow = rowOff + texW;
                for (int px = texW - 1; px >= 0; px--)
                {
                    int pIdx = rowOff + px;
                    byte d = dist[pIdx];
                    if (d == 0) continue;
                    int best = d;
                    if (px + 1 < texW) { int v = dist[pIdx + 1] + 1; if (v < best) best = v; }
                    if (py + 1 < texH)
                    {
                        int v = dist[nextRow + px] + 1; if (v < best) best = v;
                        if (px + 1 < texW) { int v2 = dist[nextRow + px + 1] + 1; if (v2 < best) best = v2; }
                        if (px > 0) { int v3 = dist[nextRow + px - 1] + 1; if (v3 < best) best = v3; }
                    }
                    dist[pIdx] = (byte)best;
                }
            }

            // 3) 标记开阔海域种子（深海海峡 >=2 瓦片宽，近海/深海海域 >=3 瓦片宽；纯浅水自定义图兜底 >=4 瓦片宽）
            int oceanSeedCount = 0;
            for (int i = 0; i < pixTotal; i++)
            {
                byte rc = raw[i];
                if (rc == 0) continue;
                byte d = dist[i];
                if ((rc == 3 && d >= minDeepDist) || (rc >= 2 && d >= minCloseDist))
                {
                    hydro[i] = HydroOcean;
                    budget[i] = (byte)(d > maxBudget ? maxBudget : d);
                    oceanSeedCount++;
                }
            }

            if (oceanSeedCount == 0)
            {
                for (int i = 0; i < pixTotal; i++)
                {
                    if (raw[i] > 0 && dist[i] >= minFallbackDist)
                    {
                        hydro[i] = HydroOcean;
                        byte d = dist[i];
                        budget[i] = (byte)(d > maxBudget ? maxBudget : d);
                    }
                }
            }

            // 4) 零队列无分配等步长 8 邻域扩张：把海域边缘浅水带准确还原至真实海岸线，同时在河口精确止步不吞噬河流
            for (int b = maxBudget; b >= 2; b--)
            {
                byte nb = (byte)(b - 1);
                for (int py = 0; py < texH; py++)
                {
                    int rowOff = py * texW;
                    for (int px = 0; px < texW; px++)
                    {
                        int pIdx = rowOff + px;
                        if (budget[pIdx] != b) continue;

                        int y0 = py > 0 ? py - 1 : 0;
                        int y1 = py + 1 < texH ? py + 1 : texH - 1;
                        int x0 = px > 0 ? px - 1 : 0;
                        int x1 = px + 1 < texW ? px + 1 : texW - 1;

                        for (int ny = y0; ny <= y1; ny++)
                        {
                            int nRow = ny * texW;
                            for (int nx = x0; nx <= x1; nx++)
                            {
                                int nIdx = nRow + nx;
                                if (raw[nIdx] > 0 && budget[nIdx] < nb)
                                {
                                    budget[nIdx] = nb;
                                    hydro[nIdx] = HydroOcean;
                                }
                            }
                        }
                    }
                }
            }

            // 5) 其余全部内陆水体归类为连续河道 (HydroRiver) 与宽江/湖泊核心 (HydroLake)
            int lakeDistThresh = Mathf.Max(2, Mathf.RoundToInt(2f * tileScale));
            for (int i = 0; i < pixTotal; i++)
            {
                if (raw[i] > 0 && hydro[i] != HydroOcean)
                {
                    hydro[i] = dist[i] >= lakeDistThresh ? HydroLake : HydroRiver;
                }
            }

            _hydroW = texW;
            _hydroH = texH;
            _hydroMapW = mapW;
            _hydroMapH = mapH;
            _hydroBuildRealtime = nowRt;
            waterDist = _hydroWaterDist;
        }

        private static Color32 Blend32(Color32 a, Color32 b, int weightB256)
        {
            int inv = 256 - weightB256;
            return new Color32(
                (byte)((a.r * inv + b.r * weightB256) >> 8),
                (byte)((a.g * inv + b.g * weightB256) >> 8),
                (byte)((a.b * inv + b.b * weightB256) >> 8),
                255);
        }

        private static InteractiveWikiMapBundle BuildInteractiveMapBundle(long realmId, int mapMode, int curYear, int instVer)
        {
            ZoneCalculator zc = World.world.zone_calculator;
            int zw = zc.zones_total_x;
            int zh = zc.zones_total_y;
            if (zw <= 0 || zh <= 0) return null;

            int total = zw * zh;
            byte[] zoneState = new byte[total];
            long[] zoneOwner = new long[total];
            long[] zoneCityId = (mapMode == MapModeDistricts) ? new long[total] : null;
            Dictionary<long, string> ownerNames = new Dictionary<long, string>(32);

            bool usedReplay = false;
            if (mapMode == MapModePeak)
            {
                usedReplay = TryFillFromPeakReplayFrame(realmId, zw, zh, zoneState, zoneOwner, ownerNames);
            }

            Kingdom live = GetLiveKingdom(realmId);
            HashSet<long> vassalIds = new HashSet<long>();
            if (live != null)
            {
                List<Kingdom> vs = CK3TributarySystem.GetVassals(live);
                if (vs != null)
                {
                    for (int i = 0; i < vs.Count; i++)
                    {
                        if (vs[i] != null && vs[i].isAlive()) vassalIds.Add(vs[i].id);
                    }
                }
            }

            if (!usedReplay)
            {
                for (int zy = 0; zy < zh; zy++)
                {
                    for (int zx = 0; zx < zw; zx++)
                    {
                        TileZone z = zc.getZone(zx, zy);
                        int idx = zy * zw + zx;
                        if (z == null) continue;

                        // 先判断城市与王国归属（杜绝穿境河流把中心瓦片判为海洋而在国内挖出黑洞！）
                        if (z.city != null && z.city.isAlive() && z.city.kingdom != null && z.city.kingdom.isAlive())
                        {
                            long kid = z.city.kingdom.id;
                            zoneOwner[idx] = kid;
                            if (zoneCityId != null) zoneCityId[idx] = z.city.id;
                            if (!ownerNames.ContainsKey(kid)) ownerNames[kid] = z.city.kingdom.name ?? ("王国#" + kid);
                            if (kid == realmId) zoneState[idx] = 4;
                            else if (vassalIds.Contains(kid)) zoneState[idx] = 3;
                            else zoneState[idx] = 2;
                        }
                        else if (z.tiles_with_ground > 0)
                        {
                            zoneState[idx] = 1;
                        }
                        else
                        {
                            zoneState[idx] = 0;
                        }
                    }
                }
            }
            else
            {
                for (int zy = 0; zy < zh; zy++)
                {
                    for (int zx = 0; zx < zw; zx++)
                    {
                        int idx = zy * zw + zx;
                        if (zoneState[idx] == 2 && vassalIds.Contains(zoneOwner[idx]))
                        {
                            zoneState[idx] = 3;
                        }
                        if (zoneState[idx] != 0) continue;
                        TileZone z = zc.getZone(zx, zy);
                        if (z != null && z.tiles_with_ground > 0)
                        {
                            zoneState[idx] = 1;
                        }
                    }
                }
            }

            PopulateOwnerNames(ownerNames);

            // 计算本国重心与默认居中缩放比
            int minZx = zw, maxZx = -1, minZy = zh, maxZy = -1;
            double sumCoreX = 0.0, sumCoreY = 0.0;
            int coreCount = 0;
            for (int zy = 0; zy < zh; zy++)
            {
                for (int zx = 0; zx < zw; zx++)
                {
                    byte st = zoneState[zy * zw + zx];
                    if (st == 3 || st == 4)
                    {
                        if (zx < minZx) minZx = zx;
                        if (zx > maxZx) maxZx = zx;
                        if (zy < minZy) minZy = zy;
                        if (zy > maxZy) maxZy = zy;
                    }
                    if (st == 4)
                    {
                        sumCoreX += zx + 0.5;
                        sumCoreY += zy + 0.5;
                        coreCount++;
                    }
                }
            }

            float focusU = 0.5f;
            float focusV = 0.5f;
            float defZoom = 1.0f;
            if (coreCount > 0 && maxZx >= minZx && maxZy >= minZy)
            {
                focusU = Mathf.Clamp01((float)(sumCoreX / coreCount) / zw);
                focusV = Mathf.Clamp01((float)(sumCoreY / coreCount) / zh);
                float spanU = (maxZx - minZx + 1f) / zw;
                float spanV = (maxZy - minZy + 1f) / zh;
                float maxSpan = Math.Max(0.08f, Math.Max(spanU, spanV));
                defZoom = Mathf.Clamp(0.46f / maxSpan, 1.2f, 3.6f);
            }

            // 1) 渲染高分辨率全图古舆图（真实瓦片级海岸线与连续水系河流 + 像素级 1px 矢量国界 + 零 LOH 复用）
            int texW, texH;
            byte[] hydro, waterDist;
            EnsureWorldHydrology(zw, zh, out texW, out texH, out hydro, out waterDist);
            int pixTotal = texW * texH;
            Color32[] fullPx = RentFullPx(pixTotal);
            int[] pixZone = RentPixZoneIdx(pixTotal);

            for (int y = 0; y < texH; y++)
            {
                int zy = Mathf.Clamp((int)((y + 0.5f) / texH * zh), 0, zh - 1);
                int rowOff = y * texW;
                int zRow = zy * zw;
                for (int x = 0; x < texW; x++)
                {
                    int zx = Mathf.Clamp((int)((x + 0.5f) / texW * zw), 0, zw - 1);
                    pixZone[rowOff + x] = zRow + zx;
                }
            }

            // 古籍手绘设色舆图色板（Antique Hand-Tinted Parchment Atlas）
            Color32 colOcean = new Color32(184, 205, 208, 255);          // #B8CDD0 复古淡矿青水彩海域
            Color32 colGrid = new Color32(159, 183, 188, 255);           // #9FB7BC 远岸淡褐青经纬线
            Color32 colWildLand = new Color32(231, 218, 192, 255);       // #E7DAC0 温润旧宣纸无主荒野
            Color32[] colForeignShades =
            {
                new Color32(217, 199, 163, 255), // #D9C7A3 淡赭水彩
                new Color32(207, 188, 149, 255), // #CFBC95 古麦水彩
                new Color32(224, 206, 170, 255), // #E0CEAA 浅宣水彩
                new Color32(211, 192, 154, 255)  // #D3C09A 暖褐水彩
            };
            Color32[] colDistrictShades =
            {
                new Color32(77, 147, 107, 255),
                new Color32(92, 162, 118, 255),
                new Color32(62, 134, 108, 255),
                new Color32(104, 156, 98, 255),
                new Color32(68, 144, 128, 255),
                new Color32(86, 168, 114, 255)
            };
            Color32 colBorder = new Color32(91, 71, 50, 255);            // #5B4732 墨褐 1px 国界线
            Color32 colCityBorder = new Color32(35, 90, 61, 255);        // #235A3D 浓翠城邑区划界线
            Color32 colCoast = new Color32(91, 72, 52, 255);             // #5B4834 古墨褐雕版海岸线
            Color32 colEmerald = new Color32(77, 147, 107, 255);         // #4D936B 典雅石绿矿彩核心领土
            Color32 colEmeraldEdge = new Color32(31, 86, 56, 255);       // #1F5638 浓翠实边
            Color32 colVassalLight = new Color32(121, 179, 141, 255);    // #79B38D 附庸淡翠斜纹
            Color32 colVassalDark = new Color32(228, 209, 155, 255);     // #E4D19B 附庸宣黄斜纹

            // 古舆图花青矿蓝水系：温润宣纸上清晰花青河道 + 本国石绿境内浓靛蓝水脉
            Color32 colRiverLand = new Color32(51, 111, 148, 255);       // #336F94 花青矿蓝河道
            Color32 colRiverLandDeep = new Color32(33, 83, 116, 255);    // #215374 深水花青
            Color32 colRiverFocus = new Color32(23, 71, 105, 255);       // #174769 本国浓靛蓝水脉
            Color32 colRiverFocusDeep = new Color32(16, 52, 82, 255);    // #103452 本国深靛湖泊

            for (int y = 0; y < texH; y++)
            {
                int rowOff = y * texW;
                for (int x = 0; x < texW; x++)
                {
                    int pIdx = rowOff + x;
                    byte hy = hydro[pIdx];
                    int zIdx = pixZone[pIdx];
                    byte st = zoneState[zIdx];

                    // 1) 真实开阔海洋/海峡（仅离岸海域绘经纬网，海岸与小湖清爽无杂线）
                    if (hy == HydroOcean)
                    {
                        bool grid = (waterDist[pIdx] >= 3) && (((x & 31) == 0) || ((y & 31) == 0));
                        fullPx[pIdx] = grid ? colGrid : colOcean;
                        continue;
                    }

                    // 2) 真实连续内陆河流与湖泊（始终不断裂，不被国界/高亮框切碎！）
                    if (hy == HydroRiver || hy == HydroLake)
                    {
                        bool isDeep = (hy == HydroLake);
                        if (st == 4 || st == 3)
                        {
                            fullPx[pIdx] = isDeep ? colRiverFocusDeep : colRiverFocus;
                        }
                        else
                        {
                            fullPx[pIdx] = isDeep ? colRiverLandDeep : colRiverLand;
                        }
                        continue;
                    }

                    // 3) 真实陆地像素：仅贴靠开阔海域处绘海岸线（内陆河道绝不包黑边/绿边！）
                    bool coastPx =
                        (x > 0 && hydro[pIdx - 1] == HydroOcean) ||
                        (x + 1 < texW && hydro[pIdx + 1] == HydroOcean) ||
                        (y > 0 && hydro[pIdx - texW] == HydroOcean) ||
                        (y + 1 < texH && hydro[pIdx + texW] == HydroOcean);

                    if (st <= 1)
                    {
                        fullPx[pIdx] = coastPx ? colCoast : colWildLand;
                        continue;
                    }

                    long oid = zoneOwner[zIdx];
                    bool borderPx =
                        (x > 0 && hydro[pIdx - 1] != HydroOcean && zoneOwner[pixZone[pIdx - 1]] != oid) ||
                        (y > 0 && hydro[pIdx - texW] != HydroOcean && zoneOwner[pixZone[pIdx - texW]] != oid);

                    if (st == 2)
                    {
                        fullPx[pIdx] = coastPx ? colCoast : (borderPx ? colBorder : colForeignShades[(int)(Math.Abs(oid) & 3L)]);
                    }
                    else if (st == 3)
                    {
                        if (coastPx) fullPx[pIdx] = colCoast;
                        else if (borderPx) fullPx[pIdx] = colBorder;
                        else fullPx[pIdx] = ((((x + y) >> 2) & 1) == 0) ? colVassalLight : colVassalDark;
                    }
                    else
                    {
                        bool rimPx = coastPx || borderPx ||
                            (x + 1 < texW && hydro[pIdx + 1] != HydroOcean && zoneOwner[pixZone[pIdx + 1]] != oid) ||
                            (y + 1 < texH && hydro[pIdx + texW] != HydroOcean && zoneOwner[pixZone[pIdx + texW]] != oid);
                        if (rimPx)
                        {
                            fullPx[pIdx] = colEmeraldEdge;
                        }
                        else if (zoneCityId != null)
                        {
                            long cid = zoneCityId[zIdx];
                            bool cityBorderPx =
                                (x > 0 && hydro[pIdx - 1] != HydroOcean && zoneCityId[pixZone[pIdx - 1]] != cid) ||
                                (y > 0 && hydro[pIdx - texW] != HydroOcean && zoneCityId[pixZone[pIdx - texW]] != cid);
                            fullPx[pIdx] = cityBorderPx ? colCityBorder : colDistrictShades[(int)(Math.Abs(cid) % colDistrictShades.Length)];
                        }
                        else
                        {
                            fullPx[pIdx] = colEmerald;
                        }
                    }
                }
            }

            float markerScale = Mathf.Clamp(texW / 512f, 1f, 1.85f);

            // 若本国在全图投影很小，加清晰金环辅助辨识
            if (coreCount > 0 && maxZx >= minZx && maxZy >= minZy)
            {
                float fullSpanX = ((maxZx - minZx + 1f) / zw) * texW;
                float fullSpanY = ((maxZy - minZy + 1f) / zh) * texH;
                if (fullSpanX < 24f * markerScale && fullSpanY < 24f * markerScale)
                {
                    DrawGoldLocatorRing32(fullPx, texW, texH, focusU * texW, focusV * texH, 13f * markerScale);
                }
            }

            // 首都金色五角星（按高分辨率等比缩放，大小保持一致）
            if (live != null && live.capital != null && live.capital.isAlive() && MapBox.width > 0 && MapBox.height > 0)
            {
                float capU = Mathf.Clamp01(live.capital.city_center.x / MapBox.width);
                float capV = Mathf.Clamp01(live.capital.city_center.y / MapBox.height);
                DrawGoldenCapitalStar32(fullPx, texW, texH, capU * texW, capV * texH, markerScale);
            }

            Texture2D fullTex = new Texture2D(texW, texH, TextureFormat.RGBA32, true);
            fullTex.hideFlags = HideFlags.HideAndDontSave;
            fullTex.filterMode = FilterMode.Bilinear;
            fullTex.anisoLevel = 4;
            fullTex.mipMapBias = -0.35f;
            fullTex.wrapMode = TextureWrapMode.Clamp;
            fullTex.SetPixels32(fullPx);
            fullTex.Apply(true, false);

            Sprite fullSp = Sprite.Create(fullTex, new Rect(0f, 0f, texW, texH), new Vector2(0.5f, 0.5f), 1f, 0u, SpriteMeshType.FullRect);
            fullSp.hideFlags = HideFlags.HideAndDontSave;

            // 2) 渲染独立等比全球定位底图纹理（同步真实海岸线与纤细河流水系，告别黑斑噪点！）
            Texture2D locTex;
            Sprite locSp;
            BuildLocatorInsetTexture(zw, zh, zoneState, hydro, texW, texH, coreCount, minZx, maxZx, minZy, maxZy, focusU, focusV, out locTex, out locSp);

            return new InteractiveWikiMapBundle
            {
                FocusRealmId = realmId,
                MapMode = mapMode,
                SnapshotYear = curYear,
                FullWorldTex = fullTex,
                FullWorldSprite = fullSp,
                LocatorInsetTex = locTex,
                LocatorInsetSprite = locSp,
                Zw = zw,
                Zh = zh,
                ZoneState = zoneState,
                ZoneOwner = zoneOwner,
                ZoneCityId = zoneCityId,
                OwnerNames = ownerNames,
                FocusCenterU = focusU,
                FocusCenterV = focusV,
                DefaultZoom = defZoom,
                IsPeakSnapshot = usedReplay,
                BuildYear = curYear,
                InstVersion = instVer
            };
        }

        private static InteractiveWikiMapBundle BuildWorldHistoryMapBundle(int frameIndex, int curYear, int instVer)
        {
            ZoneCalculator zc = World.world.zone_calculator;
            int zw = zc.zones_total_x;
            int zh = zc.zones_total_y;
            if (zw <= 0 || zh <= 0) return null;

            int total = zw * zh;
            byte[] zoneState = new byte[total];
            long[] zoneOwner = new long[total];
            Dictionary<long, string> ownerNames = new Dictionary<long, string>(32);
            Dictionary<long, Color32> ownerColors = new Dictionary<long, Color32>(32);
            int snapYear = curYear;

            bool filled = false;
            if (frameIndex >= 0)
            {
                filled = TryFillFromSpecificReplayFrame(frameIndex, zw, zh, zoneState, zoneOwner, ownerNames, ownerColors, out snapYear);
            }

            if (!filled)
            {
                snapYear = curYear;
                for (int zy = 0; zy < zh; zy++)
                {
                    for (int zx = 0; zx < zw; zx++)
                    {
                        TileZone z = zc.getZone(zx, zy);
                        int idx = zy * zw + zx;
                        if (z == null) continue;
                        if (z.city != null && z.city.isAlive() && z.city.kingdom != null && z.city.kingdom.isAlive())
                        {
                            Kingdom k = z.city.kingdom;
                            zoneState[idx] = 2;
                            zoneOwner[idx] = k.id;
                            if (!ownerNames.ContainsKey(k.id)) ownerNames[k.id] = k.name ?? ("王国#" + k.id);
                            if (!ownerColors.ContainsKey(k.id))
                            {
                                ColorAsset ca = k.getColor();
                                ownerColors[k.id] = ca != null ? ca.getColorMain32() : new Color32(156, 134, 88, 255);
                            }
                        }
                        else if (z.tiles_with_ground > 0) zoneState[idx] = 1;
                        else zoneState[idx] = 0;
                    }
                }
            }
            else
            {
                for (int zy = 0; zy < zh; zy++)
                {
                    for (int zx = 0; zx < zw; zx++)
                    {
                        int idx = zy * zw + zx;
                        if (zoneState[idx] != 0) continue;
                        TileZone z = zc.getZone(zx, zy);
                        if (z != null && z.tiles_with_ground > 0)
                            zoneState[idx] = 1;
                    }
                }
            }

            PopulateOwnerNames(ownerNames);

            int texW, texH;
            byte[] hydro, waterDist;
            EnsureWorldHydrology(zw, zh, out texW, out texH, out hydro, out waterDist);
            int pixTotal = texW * texH;
            Color32[] fullPx = RentFullPx(pixTotal);
            int[] pixZone = RentPixZoneIdx(pixTotal);

            for (int y = 0; y < texH; y++)
            {
                int zy = Mathf.Clamp((int)((y + 0.5f) / texH * zh), 0, zh - 1);
                int rowOff = y * texW;
                int zRow = zy * zw;
                for (int x = 0; x < texW; x++)
                {
                    int zx = Mathf.Clamp((int)((x + 0.5f) / texW * zw), 0, zw - 1);
                    pixZone[rowOff + x] = zRow + zx;
                }
            }

            // 世界历史全彩古宣设色舆图（68% 矿彩国色 + 32% 暖宣纸底 + 智能对比花青水系）
            Color32 colOcean = new Color32(184, 205, 208, 255);
            Color32 colGrid = new Color32(159, 183, 188, 255);
            Color32 colWildLand = new Color32(231, 218, 192, 255);
            Color32 colBorder = new Color32(91, 71, 50, 255);
            Color32 colCoast = new Color32(91, 72, 52, 255);
            Color32 colRiverStd = new Color32(51, 111, 148, 255);
            Color32 colRiverDeep = new Color32(33, 83, 116, 255);
            Color32 colRiverAltDark = new Color32(18, 52, 82, 255);
            Color32 colRiverAltBright = new Color32(110, 168, 202, 255);

            for (int y = 0; y < texH; y++)
            {
                int rowOff = y * texW;
                for (int x = 0; x < texW; x++)
                {
                    int pIdx = rowOff + x;
                    byte hy = hydro[pIdx];
                    int zIdx = pixZone[pIdx];
                    byte st = zoneState[zIdx];

                    if (hy == HydroOcean)
                    {
                        bool grid = (waterDist[pIdx] >= 3) && (((x & 31) == 0) || ((y & 31) == 0));
                        fullPx[pIdx] = grid ? colGrid : colOcean;
                        continue;
                    }

                    if (hy == HydroRiver || hy == HydroLake)
                    {
                        Color32 rc = (hy == HydroLake) ? colRiverDeep : colRiverStd;
                        if (st >= 2)
                        {
                            long roid = zoneOwner[zIdx];
                            Color32 kc;
                            if (ownerColors.TryGetValue(roid, out kc))
                            {
                                int kr = (kc.r * 174 + 239 * 82) >> 8;
                                int kg = (kc.g * 174 + 228 * 82) >> 8;
                                int kb = (kc.b * 174 + 202 * 82) >> 8;
                                int dr = kr - rc.r, dg = kg - rc.g, db = kb - rc.b;
                                if (dr * dr + dg * dg + db * db < 4200)
                                {
                                    // 若某王国叠宣底色接近花青水色，自动拉开明度对比确保水脉清晰
                                    rc = (kg + kb > 260) ? colRiverAltDark : colRiverAltBright;
                                }
                            }
                        }
                        fullPx[pIdx] = rc;
                        continue;
                    }

                    bool coastPx =
                        (x > 0 && hydro[pIdx - 1] == HydroOcean) ||
                        (x + 1 < texW && hydro[pIdx + 1] == HydroOcean) ||
                        (y > 0 && hydro[pIdx - texW] == HydroOcean) ||
                        (y + 1 < texH && hydro[pIdx + texW] == HydroOcean);

                    if (st <= 1)
                    {
                        fullPx[pIdx] = coastPx ? colCoast : colWildLand;
                        continue;
                    }

                    long oid = zoneOwner[zIdx];
                    bool borderPx =
                        (x > 0 && hydro[pIdx - 1] != HydroOcean && zoneOwner[pixZone[pIdx - 1]] != oid) ||
                        (y > 0 && hydro[pIdx - texW] != HydroOcean && zoneOwner[pixZone[pIdx - texW]] != oid);
                    if (coastPx) fullPx[pIdx] = colCoast;
                    else if (borderPx) fullPx[pIdx] = colBorder;
                    else
                    {
                        Color32 kc;
                        if (!ownerColors.TryGetValue(oid, out kc))
                            kc = new Color32((byte)(118 + (Math.Abs(oid * 37) % 90)), (byte)(108 + (Math.Abs(oid * 73) % 85)), (byte)(86 + (Math.Abs(oid * 53) % 85)), 255);
                        // 古宣设色叠印：68% 矿彩国色 + 32% 暖宣纸底 (#EFE4CA)
                        fullPx[pIdx] = new Color32(
                            (byte)((kc.r * 174 + 239 * 82) >> 8),
                            (byte)((kc.g * 174 + 228 * 82) >> 8),
                            (byte)((kc.b * 174 + 202 * 82) >> 8),
                            255);
                    }
                }
            }

            Texture2D fullTex = new Texture2D(texW, texH, TextureFormat.RGBA32, true);
            fullTex.hideFlags = HideFlags.HideAndDontSave;
            fullTex.filterMode = FilterMode.Bilinear;
            fullTex.anisoLevel = 4;
            fullTex.mipMapBias = -0.35f;
            fullTex.wrapMode = TextureWrapMode.Clamp;
            fullTex.SetPixels32(fullPx);
            fullTex.Apply(true, false);

            Sprite fullSp = Sprite.Create(fullTex, new Rect(0f, 0f, texW, texH), new Vector2(0.5f, 0.5f), 1f, 0u, SpriteMeshType.FullRect);
            fullSp.hideFlags = HideFlags.HideAndDontSave;

            Texture2D locTex;
            Sprite locSp;
            BuildLocatorInsetTexture(zw, zh, zoneState, hydro, texW, texH, 0, 0, -1, 0, -1, 0.5f, 0.5f, out locTex, out locSp);

            return new InteractiveWikiMapBundle
            {
                FocusRealmId = -1L,
                MapMode = MapModeWorldHistory,
                SnapshotYear = snapYear,
                FullWorldTex = fullTex,
                FullWorldSprite = fullSp,
                LocatorInsetTex = locTex,
                LocatorInsetSprite = locSp,
                Zw = zw,
                Zh = zh,
                ZoneState = zoneState,
                ZoneOwner = zoneOwner,
                OwnerNames = ownerNames,
                FocusCenterU = 0.5f,
                FocusCenterV = 0.5f,
                DefaultZoom = 1.0f,
                IsPeakSnapshot = frameIndex >= 0,
                BuildYear = curYear,
                InstVersion = instVer
            };
        }

        private static void PopulateOwnerNames(Dictionary<long, string> ownerNames)
        {
            if (World.world != null && World.world.kingdoms != null && World.world.kingdoms.list != null)
            {
                List<Kingdom> ks = World.world.kingdoms.list;
                for (int i = 0; i < ks.Count; i++)
                {
                    Kingdom k = ks[i];
                    if (k != null && !string.IsNullOrEmpty(k.name)) ownerNames[k.id] = k.name;
                }
            }
            List<FallenRealmRecord> archive = CK3KingdomArchive.GetAllNotableRealms();
            if (archive != null)
            {
                for (int i = 0; i < archive.Count; i++)
                {
                    FallenRealmRecord r = archive[i];
                    if (r != null && r.Id > 0L && !string.IsNullOrEmpty(r.Name) && !ownerNames.ContainsKey(r.Id))
                        ownerNames[r.Id] = r.Name;
                }
            }
        }

        private static void BuildLocatorInsetTexture(
            int zw, int zh, byte[] zoneState, byte[] hydro, int hydroW, int hydroH, int coreCount,
            int minZx, int maxZx, int minZy, int maxZy, float focusU, float focusV,
            out Texture2D locTex, out Sprite locSp)
        {
            int iw, ih;
            ComputeLocatorInsetSize(zw, zh, out iw, out ih);
            int insTotal = iw * ih;
            Color32[] insPx = RentInsetPx(insTotal);
            bool[] insOcean = RentInsetOcean(insTotal);

            // 定位小地图同步古宣海陆配色 + 鲜明朱砂红/鎏金高亮
            Color32 bgOcean = new Color32(184, 205, 208, 255);     // #B8CDD0 淡矿青海域
            Color32 bgLand = new Color32(228, 213, 182, 255);      // #E4D5B6 古宣陆地
            Color32 bgCoast = new Color32(91, 72, 52, 255);        // #5B4834 墨褐岸线
            Color32 bgRiverTint = new Color32(51, 111, 148, 255);  // #336F94 花青河道
            Color32 hlGold = new Color32(184, 46, 34, 255);        // #B82E22 朱砂红本国高亮
            Color32 hlVassal = new Color32(214, 152, 62, 255);     // #D6983E 鎏金附庸高亮
            Color32 shadowCol = new Color32(40, 24, 12, 255);      // #28180C 浓墨描边

            // 先基于真实水文掩码计算小地图海陆分布，杜绝陆地黑斑
            for (int iy = 0; iy < ih; iy++)
            {
                int hy0 = (int)((long)iy * hydroH / ih);
                int hy1 = Math.Max(hy0 + 1, (int)((long)(iy + 1) * hydroH / ih));
                if (hy1 > hydroH) hy1 = hydroH;
                int rowOff = iy * iw;

                for (int ix = 0; ix < iw; ix++)
                {
                    int hx0 = (int)((long)ix * hydroW / iw);
                    int hx1 = Math.Max(hx0 + 1, (int)((long)(ix + 1) * hydroW / iw));
                    if (hx1 > hydroW) hx1 = hydroW;

                    int tot = 0, oc = 0;
                    for (int hy = hy0; hy < hy1; hy++)
                    {
                        int hRow = hy * hydroW;
                        for (int hx = hx0; hx < hx1; hx++)
                        {
                            tot++;
                            if (hydro[hRow + hx] == HydroOcean) oc++;
                        }
                    }
                    insOcean[rowOff + ix] = (oc * 2 >= tot);
                }
            }

            for (int iy = 0; iy < ih; iy++)
            {
                int zy = Mathf.Clamp((int)((iy + 0.5f) / ih * zh), 0, zh - 1);
                int hy0 = (int)((long)iy * hydroH / ih);
                int hy1 = Math.Max(hy0 + 1, (int)((long)(iy + 1) * hydroH / ih));
                if (hy1 > hydroH) hy1 = hydroH;
                int rowOff = iy * iw;

                for (int ix = 0; ix < iw; ix++)
                {
                    int idx = rowOff + ix;
                    if (insOcean[idx])
                    {
                        insPx[idx] = bgOcean;
                        continue;
                    }

                    int zx = Mathf.Clamp((int)((ix + 0.5f) / iw * zw), 0, zw - 1);
                    byte st = zoneState[zy * zw + zx];

                    bool coast =
                        (ix > 0 && insOcean[idx - 1]) ||
                        (ix + 1 < iw && insOcean[idx + 1]) ||
                        (iy > 0 && insOcean[idx - iw]) ||
                        (iy + 1 < ih && insOcean[idx + iw]);

                    Color32 c;
                    if (st == 4) c = hlGold;
                    else if (st == 3) c = hlVassal;
                    else c = coast ? bgCoast : bgLand;

                    // 统计对应水文块内河流/湖泊占比，在小地图上柔绘清晰蓝色水脉
                    int hx0 = (int)((long)ix * hydroW / iw);
                    int hx1 = Math.Max(hx0 + 1, (int)((long)(ix + 1) * hydroW / iw));
                    if (hx1 > hydroW) hx1 = hydroW;
                    int tot = 0, riv = 0;
                    for (int hy = hy0; hy < hy1; hy++)
                    {
                        int hRow = hy * hydroW;
                        for (int hx = hx0; hx < hx1; hx++)
                        {
                            tot++;
                            byte hv = hydro[hRow + hx];
                            if (hv == HydroRiver || hv == HydroLake) riv++;
                        }
                    }
                    if (riv > 0 && tot > 0)
                    {
                        int frac256 = Math.Min(256, (riv * 512) / tot);
                        int wgt = (st == 4) ? ((frac256 * 64) >> 8) : Math.Max(52, (frac256 * 164) >> 8);
                        c = Blend32(c, bgRiverTint, wgt);
                    }

                    insPx[idx] = c;
                }
            }

            if (coreCount > 0 && maxZx >= minZx && maxZy >= minZy)
            {
                float insetSpanX = ((maxZx - minZx + 1f) / zw) * iw;
                float insetSpanY = ((maxZy - minZy + 1f) / zh) * ih;
                if (insetSpanX < 10f || insetSpanY < 10f)
                {
                    float dotX = focusU * iw;
                    float dotY = focusV * ih;
                    for (int dy = -5; dy <= 5; dy++)
                    {
                        for (int dx = -5; dx <= 5; dx++)
                        {
                            int tx = Mathf.RoundToInt(dotX) + dx;
                            int ty = Mathf.RoundToInt(dotY) + dy;
                            if (tx < 0 || tx >= iw || ty < 0 || ty >= ih) continue;
                            float d = Mathf.Sqrt((tx - dotX) * (tx - dotX) + (ty - dotY) * (ty - dotY));
                            if (d <= 3.2f) insPx[ty * iw + tx] = hlGold;
                            else if (d <= 4.3f) insPx[ty * iw + tx] = shadowCol;
                        }
                    }
                }
            }

            locTex = new Texture2D(iw, ih, TextureFormat.RGBA32, false);
            locTex.hideFlags = HideFlags.HideAndDontSave;
            locTex.filterMode = FilterMode.Bilinear;
            locTex.wrapMode = TextureWrapMode.Clamp;
            locTex.SetPixels32(insPx);
            locTex.Apply(false, false);

            locSp = Sprite.Create(locTex, new Rect(0f, 0f, iw, ih), new Vector2(0.5f, 0.5f), 1f, 0u, SpriteMeshType.FullRect);
            locSp.hideFlags = HideFlags.HideAndDontSave;
        }

        private static bool TryFillFromSpecificReplayFrame(
            int frameIndex, int zw, int zh, byte[] zoneState, long[] zoneOwner,
            Dictionary<long, string> ownerNames, Dictionary<long, Color32> ownerColors, out int outYear)
        {
            outYear = Date.getCurrentYear();
            try
            {
                CK3MapReplaySystem.EnsureLoaded();
                if (ReplayFramesField == null || ReplayPolPaletteField == null) return false;
                IList frames = ReplayFramesField.GetValue(null) as IList;
                IList palette = ReplayPolPaletteField.GetValue(null) as IList;
                int rzw = ReplayZwField != null ? (int)ReplayZwField.GetValue(null) : 0;
                int rzh = ReplayZhField != null ? (int)ReplayZhField.GetValue(null) : 0;
                if (frames == null || palette == null || frameIndex < 0 || frameIndex >= frames.Count || rzw != zw || rzh != zh) return false;

                object fr = frames[frameIndex];
                if (fr == null) return false;
                FieldInfo yrF = AccessTools.Field(fr.GetType(), "Year");
                FieldInfo polRleF = AccessTools.Field(fr.GetType(), "PoliticalRle");
                if (yrF != null) outYear = (int)yrF.GetValue(fr);
                byte[] rle = polRleF != null ? polRleF.GetValue(fr) as byte[] : null;
                if (rle == null || rle.Length < 4) return false;

                long[] palToOrig = new long[palette.Count];
                FieldInfo origIdF = null, nameF = null, colF = null;
                for (int i = 0; i < palette.Count; i++)
                {
                    object pe = palette[i];
                    if (pe == null) continue;
                    if (origIdF == null)
                    {
                        origIdF = AccessTools.Field(pe.GetType(), "OrigId");
                        nameF = AccessTools.Field(pe.GetType(), "Name");
                        colF = AccessTools.Field(pe.GetType(), "Color");
                    }
                    long oid = origIdF != null ? (long)origIdF.GetValue(pe) : 0L;
                    palToOrig[i] = oid;
                    if (oid > 0L)
                    {
                        if (nameF != null)
                        {
                            string nm = nameF.GetValue(pe) as string;
                            if (!string.IsNullOrEmpty(nm) && !ownerNames.ContainsKey(oid)) ownerNames[oid] = nm;
                        }
                        if (colF != null && !ownerColors.ContainsKey(oid))
                        {
                            object cv = colF.GetValue(pe);
                            if (cv is Color32) ownerColors[oid] = (Color32)cv;
                        }
                    }
                }

                int total = zw * zh;
                int cursor = 0;
                for (int p = 0; p + 3 < rle.Length && cursor < total; p += 4)
                {
                    ushort pidx = (ushort)(rle[p] | (rle[p + 1] << 8));
                    ushort rlen = (ushort)(rle[p + 2] | (rle[p + 3] << 8));
                    long oid = pidx < palToOrig.Length ? palToOrig[pidx] : 0L;
                    byte st = pidx == 0 ? (byte)0 : (byte)2;
                    int end = Math.Min(total, cursor + rlen);
                    for (; cursor < end; cursor++)
                    {
                        zoneState[cursor] = st;
                        zoneOwner[cursor] = oid;
                    }
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void DrawGoldenCapitalStar32(Color32[] px, int w, int h, float cx, float cy, float scale = 1f)
        {
            // 古舆图首都五角星：朱砂红芯 (#B82E22) + 鎏金光晕 (#F2CA5C) + 墨线描边 (#28180C)
            Color32 starCore = new Color32(184, 46, 34, 255);
            Color32 starHalo = new Color32(242, 202, 92, 255);
            Color32 starInk = new Color32(40, 24, 12, 255);
            float sc = Mathf.Clamp(scale, 0.8f, 2.2f);
            int r = Mathf.CeilToInt(8f * sc) + 1;
            int minX = Math.Max(2, (int)cx - r);
            int maxX = Math.Min(w - 3, (int)cx + r);
            int minY = Math.Max(2, (int)cy - r);
            int maxY = Math.Min(h - 3, (int)cy + r);

            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    float dx = x - cx;
                    float dy = y - cy;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float ang = Mathf.Atan2(dy, dx);
                    float starR = (4.2f + Mathf.Cos(ang * 5f - 1.5708f) * 2.1f) * sc;
                    if (dist <= starR * 0.72f) px[y * w + x] = starCore;
                    else if (dist <= starR + 0.6f * sc) px[y * w + x] = starHalo;
                    else if (dist <= starR + 1.65f * sc) px[y * w + x] = starInk;
                }
            }
        }

        private static void DrawGoldLocatorRing32(Color32[] px, int w, int h, float cx, float cy, float radius)
        {
            Color32 crimson = new Color32(184, 46, 34, 255);
            Color32 gold = new Color32(242, 202, 92, 255);
            int pad = (int)radius + 3;
            int minX = Math.Max(2, (int)cx - pad);
            int maxX = Math.Min(w - 3, (int)cx + pad);
            int minY = Math.Max(2, (int)cy - pad);
            int maxY = Math.Min(h - 3, (int)cy + pad);

            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    float d = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                    float diff = Mathf.Abs(d - radius);
                    if (diff <= 1.15f) px[y * w + x] = crimson;
                    else if (diff <= 2.15f) px[y * w + x] = gold;
                }
            }
        }

        private static Texture2D BuildWikiMapTexture(long realmId, bool preferHistoricalPeak)
        {
            ZoneCalculator zc = World.world.zone_calculator;
            int zw = zc.zones_total_x;
            int zh = zc.zones_total_y;
            if (zw <= 0 || zh <= 0) return null;

            int total = zw * zh;
            // 状态编码：0=海洋, 1=无主陆地, 2=他国领土, 3=本国附庸(斜纹), 4=本国核心(翡翠绿)
            byte[] zoneState = new byte[total];
            long[] zoneOwner = new long[total];

            bool usedReplay = false;
            if (preferHistoricalPeak)
            {
                usedReplay = TryFillFromPeakReplayFrame(realmId, zw, zh, zoneState, zoneOwner);
            }

            Kingdom live = GetLiveKingdom(realmId);
            HashSet<long> vassalIds = new HashSet<long>();
            if (live != null)
            {
                List<Kingdom> vs = CK3TributarySystem.GetVassals(live);
                if (vs != null)
                {
                    for (int i = 0; i < vs.Count; i++)
                    {
                        if (vs[i] != null && vs[i].isAlive()) vassalIds.Add(vs[i].id);
                    }
                }
            }

            if (!usedReplay)
            {
                for (int zy = 0; zy < zh; zy++)
                {
                    for (int zx = 0; zx < zw; zx++)
                    {
                        TileZone z = zc.getZone(zx, zy);
                        int idx = zy * zw + zx;
                        if (z == null) continue;

                        if (z.city != null && z.city.isAlive() && z.city.kingdom != null && z.city.kingdom.isAlive())
                        {
                            long kid = z.city.kingdom.id;
                            zoneOwner[idx] = kid;
                            if (kid == realmId) zoneState[idx] = 4;
                            else if (vassalIds.Contains(kid)) zoneState[idx] = 3;
                            else zoneState[idx] = 2;
                        }
                        else if (z.tiles_with_ground > 0)
                        {
                            zoneState[idx] = 1;
                        }
                        else
                        {
                            zoneState[idx] = 0;
                        }
                    }
                }
            }
            else
            {
                // 用真实地形补全海洋/陆地底图
                for (int zy = 0; zy < zh; zy++)
                {
                    for (int zx = 0; zx < zw; zx++)
                    {
                        int idx = zy * zw + zx;
                        if (zoneState[idx] != 0) continue;
                        TileZone z = zc.getZone(zx, zy);
                        if (z != null && z.tiles_with_ground > 0)
                        {
                            zoneState[idx] = 1;
                        }
                    }
                }
            }

            // 计算本国（含封臣）包围盒与质心以自动聚焦缩放
            int minZx = zw, maxZx = -1, minZy = zh, maxZy = -1;
            double sumCoreX = 0.0, sumCoreY = 0.0;
            int coreCount = 0;
            for (int zy = 0; zy < zh; zy++)
            {
                for (int zx = 0; zx < zw; zx++)
                {
                    byte st = zoneState[zy * zw + zx];
                    if (st == 3 || st == 4)
                    {
                        if (zx < minZx) minZx = zx;
                        if (zx > maxZx) maxZx = zx;
                        if (zy < minZy) minZy = zy;
                        if (zy > maxZy) maxZy = zy;
                    }
                    if (st == 4)
                    {
                        sumCoreX += zx + 0.5;
                        sumCoreY += zy + 0.5;
                        coreCount++;
                    }
                }
            }

            // 先计算右上角全球缩略图等比尺寸（最大 108x84，杜绝正方形世界被压扁）
            int insetW, insetH;
            ComputeLocatorInsetSize(zw, zh, out insetW, out insetH);

            float viewMinX = 0f, viewMaxX = zw, viewMinY = 0f, viewMaxY = zh;
            if (maxZx >= minZx && maxZy >= minZy)
            {
                float spanX = Math.Max(10f, (maxZx - minZx + 1) * 2.20f);
                float spanY = Math.Max(6f, (maxZy - minZy + 1) * 2.20f);
                float targetAspect = (float)WikiMapW / WikiMapH;
                if (spanX / spanY < targetAspect) spanX = spanY * targetAspect;
                else spanY = spanX / targetAspect;

                spanX = Math.Min(spanX, zw);
                spanY = Math.Min(spanY, zh);

                float cx = (minZx + maxZx + 1) * 0.5f;
                float cy = (minZy + maxZy + 1) * 0.5f;
                viewMinX = Mathf.Clamp(cx - spanX * 0.5f, 0f, Math.Max(0f, zw - spanX));
                viewMaxX = Math.Min(zw, viewMinX + spanX);
                viewMinY = Mathf.Clamp(cy - spanY * 0.5f, 0f, Math.Max(0f, zh - spanY));
                viewMaxY = Math.Min(zh, viewMinY + spanY);

                // 避让检查：若本国领土落在右上角定位框区域，自动微调视口使定位框绝不遮挡本国
                float insetLeftNorm = 1f - (insetW + 16f) / WikiMapW;
                float insetBotNorm = 1f - (insetH + 16f) / WikiMapH;
                float realmRightNorm = (maxZx + 1f - viewMinX) / Math.Max(0.01f, viewMaxX - viewMinX);
                float realmTopNorm = (maxZy + 1f - viewMinY) / Math.Max(0.01f, viewMaxY - viewMinY);
                if (realmRightNorm > insetLeftNorm && realmTopNorm > insetBotNorm)
                {
                    float shiftX = (realmRightNorm - insetLeftNorm + 0.05f) * (viewMaxX - viewMinX);
                    float shiftY = (realmTopNorm - insetBotNorm + 0.05f) * (viewMaxY - viewMinY);
                    viewMaxX = Math.Min(zw, viewMaxX + shiftX);
                    viewMinX = Math.Max(0f, viewMaxX - spanX);
                    viewMaxY = Math.Min(zh, viewMaxY + shiftY);
                    viewMinY = Math.Max(0f, viewMaxY - spanY);
                }
            }

            // 古籍手绘设色舆图色板（与交互舆图 100% 统一）
            Color colOcean = new Color(184f / 255f, 205f / 255f, 208f / 255f, 1f);
            Color colGrid = new Color(159f / 255f, 183f / 255f, 188f / 255f, 1f);
            Color colWildLand = new Color(231f / 255f, 218f / 255f, 192f / 255f, 1f);
            Color[] colForeignShades =
            {
                new Color(217f / 255f, 199f / 255f, 163f / 255f, 1f),
                new Color(207f / 255f, 188f / 255f, 149f / 255f, 1f),
                new Color(224f / 255f, 206f / 255f, 170f / 255f, 1f),
                new Color(211f / 255f, 192f / 255f, 154f / 255f, 1f)
            };
            Color colBorder = new Color(91f / 255f, 71f / 255f, 50f / 255f, 1f);
            Color colCoast = new Color(91f / 255f, 72f / 255f, 52f / 255f, 1f);
            Color colEmerald = new Color(77f / 255f, 147f / 255f, 107f / 255f, 1f);
            Color colEmeraldEdge = new Color(31f / 255f, 86f / 255f, 56f / 255f, 1f);
            Color colVassalDark = new Color(228f / 255f, 209f / 255f, 155f / 255f, 1f);
            Color colBrass = CK3WanguoTheme.ColBookLineStrong;

            int hydroW, hydroH;
            byte[] hydro, hydroDist;
            EnsureWorldHydrology(zw, zh, out hydroW, out hydroH, out hydro, out hydroDist);

            Color colRiverLand = new Color(51f / 255f, 111f / 255f, 148f / 255f, 1f);
            Color colRiverLandDeep = new Color(33f / 255f, 83f / 255f, 116f / 255f, 1f);
            Color colRiverFocus = new Color(23f / 255f, 71f / 255f, 105f / 255f, 1f);
            Color colRiverFocusDeep = new Color(16f / 255f, 52f / 255f, 82f / 255f, 1f);

            Color[] px = new Color[WikiMapW * WikiMapH];

            for (int y = 0; y < WikiMapH; y++)
            {
                float fzy = Mathf.Lerp(viewMinY, viewMaxY, (y + 0.5f) / WikiMapH);
                int zy = Mathf.Clamp((int)fzy, 0, zh - 1);
                int hy = Mathf.Clamp((int)((fzy / zh) * hydroH), 0, hydroH - 1);
                int hRow = hy * hydroW;
                for (int x = 0; x < WikiMapW; x++)
                {
                    if (x == 0 || y == 0 || x == WikiMapW - 1 || y == WikiMapH - 1)
                    {
                        px[y * WikiMapW + x] = colBrass;
                        continue;
                    }

                    float fzx = Mathf.Lerp(viewMinX, viewMaxX, (x + 0.5f) / WikiMapW);
                    int zx = Mathf.Clamp((int)fzx, 0, zw - 1);
                    int hx = Mathf.Clamp((int)((fzx / zw) * hydroW), 0, hydroW - 1);
                    int hIdx = hRow + hx;
                    byte hType = hydro[hIdx];
                    int idx = zy * zw + zx;
                    byte st = zoneState[idx];

                    Color c;
                    if (hType == HydroOcean)
                    {
                        bool grid = (hydroDist[hIdx] >= 3) && ((x % 36 == 0) || (y % 36 == 0));
                        c = grid ? colGrid : colOcean;
                    }
                    else if (hType == HydroRiver || hType == HydroLake)
                    {
                        bool isDeep = (hType == HydroLake);
                        if (st == 4 || st == 3) c = isDeep ? colRiverFocusDeep : colRiverFocus;
                        else c = isDeep ? colRiverLandDeep : colRiverLand;
                    }
                    else
                    {
                        bool coast =
                            (hx > 0 && hydro[hIdx - 1] == HydroOcean) ||
                            (hx + 1 < hydroW && hydro[hIdx + 1] == HydroOcean) ||
                            (hy > 0 && hydro[hIdx - hydroW] == HydroOcean) ||
                            (hy + 1 < hydroH && hydro[hIdx + hydroW] == HydroOcean);
                        if (st <= 1)
                        {
                            c = coast ? colCoast : colWildLand;
                        }
                        else if (st == 2)
                        {
                            long oid = zoneOwner[idx];
                            Color baseF = colForeignShades[(int)(Math.Abs(oid) % 4L)];
                            c = coast ? colCoast : (IsZoneBorder(zx, zy, zw, zh, zoneOwner) ? colBorder : baseF);
                        }
                        else if (st == 3)
                        {
                            bool stripe = (((x + y) / 4) & 1) == 0;
                            c = stripe ? colEmerald : colVassalDark;
                            if (coast) c = colCoast;
                            else if (IsZoneBorder(zx, zy, zw, zh, zoneOwner)) c = colBorder;
                        }
                        else
                        {
                            c = (coast || IsZoneBorder(zx, zy, zw, zh, zoneOwner)) ? colEmeraldEdge : colEmerald;
                        }
                    }
                    px[y * WikiMapW + x] = c;
                }
            }

            // 小国主图定位金圈（参考 ewDraw：疆域投影跨度 < 26px 时加清晰金环）
            if (coreCount > 0)
            {
                float projSpanX = ((maxZx - minZx + 1f) / Math.Max(0.01f, viewMaxX - viewMinX)) * WikiMapW;
                float projSpanY = ((maxZy - minZy + 1f) / Math.Max(0.01f, viewMaxY - viewMinY)) * WikiMapH;
                if (projSpanX < 26f && projSpanY < 26f)
                {
                    float rcx = (((float)(sumCoreX / coreCount) - viewMinX) / Math.Max(0.01f, viewMaxX - viewMinX)) * WikiMapW;
                    float rcy = (((float)(sumCoreY / coreCount) - viewMinY) / Math.Max(0.01f, viewMaxY - viewMinY)) * WikiMapH;
                    DrawGoldLocatorRing(px, WikiMapW, WikiMapH, rcx, rcy, 14f);
                }
            }

            // 金色五角星首都标
            if (live != null && live.capital != null && live.capital.isAlive() && MapBox.width > 0 && MapBox.height > 0)
            {
                float capZx = (live.capital.city_center.x / MapBox.width) * zw;
                float capZy = (live.capital.city_center.y / MapBox.height) * zh;
                float sx = ((capZx - viewMinX) / Math.Max(0.01f, viewMaxX - viewMinX)) * WikiMapW;
                float sy = ((capZy - viewMinY) / Math.Max(0.01f, viewMaxY - viewMinY)) * WikiMapH;
                DrawGoldenCapitalStar(px, WikiMapW, WikiMapH, sx, sy);
            }

            // 右上角等比全球定位缩略图（最大 108x84，高对比陆海 + 鎏金本国 + 2px 朱红视口框 + 小国金点）
            float coreCenterX = coreCount > 0 ? (float)(sumCoreX / coreCount) : -1f;
            float coreCenterY = coreCount > 0 ? (float)(sumCoreY / coreCount) : -1f;
            DrawWorldLocatorInset(
                px, WikiMapW, WikiMapH, zw, zh, zoneState,
                viewMinX, viewMaxX, viewMinY, viewMaxY,
                insetW, insetH, minZx, maxZx, minZy, maxZy, coreCenterX, coreCenterY);

            Texture2D tex = new Texture2D(WikiMapW, WikiMapH, TextureFormat.RGBA32, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.filterMode = FilterMode.Bilinear;
            tex.anisoLevel = 4;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.SetPixels(px);
            tex.Apply(false, false);
            return tex;
        }

        private static bool TryFillFromPeakReplayFrame(long realmId, int zw, int zh, byte[] zoneState, long[] zoneOwner, Dictionary<long, string> ownerNames = null)
        {
            try
            {
                CK3MapReplaySystem.EnsureLoaded();
                if (ReplayFramesField == null || ReplayPolPaletteField == null) return false;
                IList frames = ReplayFramesField.GetValue(null) as IList;
                IList palette = ReplayPolPaletteField.GetValue(null) as IList;
                int rzw = ReplayZwField != null ? (int)ReplayZwField.GetValue(null) : 0;
                int rzh = ReplayZhField != null ? (int)ReplayZhField.GetValue(null) : 0;
                if (frames == null || palette == null || frames.Count == 0 || rzw != zw || rzh != zh) return false;

                // 寻找该国在回放调色板中的索引，并收集调色板历史国名
                ushort targetIdx = 0;
                FieldInfo origIdF = null;
                FieldInfo nameF = null;
                long[] palToOrig = new long[palette.Count];
                for (int i = 0; i < palette.Count; i++)
                {
                    object pe = palette[i];
                    if (pe == null) continue;
                    if (origIdF == null)
                    {
                        origIdF = AccessTools.Field(pe.GetType(), "OrigId");
                        nameF = AccessTools.Field(pe.GetType(), "Name");
                    }
                    long oid = origIdF != null ? (long)origIdF.GetValue(pe) : 0L;
                    palToOrig[i] = oid;
                    if (ownerNames != null && oid > 0L && nameF != null)
                    {
                        string nm = nameF.GetValue(pe) as string;
                        if (!string.IsNullOrEmpty(nm) && !ownerNames.ContainsKey(oid)) ownerNames[oid] = nm;
                    }
                    if (oid == realmId) targetIdx = (ushort)i;
                }
                if (targetIdx == 0) return false;

                // 扫描全部历史帧寻找该国疆域最大的极盛帧
                FieldInfo polRleF = null;
                byte[] bestRle = null;
                int bestCount = 0;

                for (int fi = 0; fi < frames.Count; fi++)
                {
                    object fr = frames[fi];
                    if (fr == null) continue;
                    if (polRleF == null) polRleF = AccessTools.Field(fr.GetType(), "PoliticalRle");
                    byte[] rle = polRleF != null ? polRleF.GetValue(fr) as byte[] : null;
                    if (rle == null || rle.Length < 4) continue;

                    int cnt = 0;
                    for (int p = 0; p + 3 < rle.Length; p += 4)
                    {
                        ushort pidx = (ushort)(rle[p] | (rle[p + 1] << 8));
                        ushort rlen = (ushort)(rle[p + 2] | (rle[p + 3] << 8));
                        if (pidx == targetIdx) cnt += rlen;
                    }
                    if (cnt > bestCount)
                    {
                        bestCount = cnt;
                        bestRle = rle;
                    }
                }

                if (bestRle == null || bestCount <= 0) return false;

                int total = zw * zh;
                int cursor = 0;
                for (int p = 0; p + 3 < bestRle.Length && cursor < total; p += 4)
                {
                    ushort pidx = (ushort)(bestRle[p] | (bestRle[p + 1] << 8));
                    ushort rlen = (ushort)(bestRle[p + 2] | (bestRle[p + 3] << 8));
                    long oid = pidx < palToOrig.Length ? palToOrig[pidx] : 0L;
                    byte st = pidx == 0 ? (byte)0 : (pidx == targetIdx ? (byte)4 : (byte)2);
                    int end = Math.Min(total, cursor + rlen);
                    for (; cursor < end; cursor++)
                    {
                        zoneState[cursor] = st;
                        zoneOwner[cursor] = oid;
                    }
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsZoneBorder(int zx, int zy, int zw, int zh, long[] zoneOwner)
        {
            long cur = zoneOwner[zy * zw + zx];
            if (zx > 0 && zoneOwner[zy * zw + (zx - 1)] != cur) return true;
            if (zx + 1 < zw && zoneOwner[zy * zw + (zx + 1)] != cur) return true;
            if (zy > 0 && zoneOwner[(zy - 1) * zw + zx] != cur) return true;
            if (zy + 1 < zh && zoneOwner[(zy + 1) * zw + zx] != cur) return true;
            return false;
        }

        private static void DrawGoldenCapitalStar(Color[] px, int w, int h, float cx, float cy)
        {
            Color starCore = new Color(184f / 255f, 46f / 255f, 34f / 255f, 1f);
            Color starHalo = new Color(242f / 255f, 202f / 255f, 92f / 255f, 1f);
            Color starInk = new Color(40f / 255f, 24f / 255f, 12f / 255f, 1f);
            int r = 8;
            int minX = Math.Max(2, (int)cx - r);
            int maxX = Math.Min(w - 3, (int)cx + r);
            int minY = Math.Max(2, (int)cy - r);
            int maxY = Math.Min(h - 3, (int)cy + r);

            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    float dx = x - cx;
                    float dy = y - cy;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float ang = Mathf.Atan2(dy, dx);
                    float starR = 4.2f + Mathf.Cos(ang * 5f - 1.5708f) * 2.1f;
                    if (dist <= starR * 0.72f)
                    {
                        px[y * w + x] = starCore;
                    }
                    else if (dist <= starR + 0.6f)
                    {
                        px[y * w + x] = starHalo;
                    }
                    else if (dist <= starR + 1.65f)
                    {
                        px[y * w + x] = starInk;
                    }
                }
            }
        }

        private static bool IsCoastlineZone(int zx, int zy, int zw, int zh, byte[] zoneState)
        {
            if (zx > 0 && zoneState[zy * zw + (zx - 1)] == 0) return true;
            if (zx + 1 < zw && zoneState[zy * zw + (zx + 1)] == 0) return true;
            if (zy > 0 && zoneState[(zy - 1) * zw + zx] == 0) return true;
            if (zy + 1 < zh && zoneState[(zy + 1) * zw + zx] == 0) return true;
            return false;
        }

        private static void ComputeLocatorInsetSize(int zw, int zh, out int iw, out int ih)
        {
            float aspect = (float)zw / Math.Max(1, zh);
            if (aspect >= 108f / 84f)
            {
                iw = 108;
                ih = Mathf.Clamp(Mathf.RoundToInt(108f / aspect), 38, 84);
            }
            else
            {
                ih = 84;
                iw = Mathf.Clamp(Mathf.RoundToInt(84f * aspect), 48, 108);
            }
        }

        private static void DrawGoldLocatorRing(Color[] px, int w, int h, float cx, float cy, float radius)
        {
            Color gold = new Color(0.957f, 0.808f, 0.337f, 1f);
            Color dark = new Color(0.06f, 0.08f, 0.09f, 1f);
            int pad = (int)radius + 3;
            int minX = Math.Max(2, (int)cx - pad);
            int maxX = Math.Min(w - 3, (int)cx + pad);
            int minY = Math.Max(2, (int)cy - pad);
            int maxY = Math.Min(h - 3, (int)cy + pad);

            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    float d = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                    float diff = Mathf.Abs(d - radius);
                    if (diff <= 1.15f) px[y * w + x] = gold;
                    else if (diff <= 2.15f) px[y * w + x] = Color.Lerp(px[y * w + x], dark, 0.72f);
                }
            }
        }

        private static void DrawWorldLocatorInset(
            Color[] px, int w, int h, int zw, int zh, byte[] zoneState,
            float vMinX, float vMaxX, float vMinY, float vMaxY,
            int iw, int ih, int minZx, int maxZx, int minZy, int maxZy, float coreCenterX, float coreCenterY)
        {
            int x0 = w - iw - 8;
            int y0 = h - ih - 8;

            // 高对比度全球定位色板
            Color bgOcean = new Color(18f / 255f, 30f / 255f, 44f / 255f, 1f);
            Color bgLand = new Color(108f / 255f, 118f / 255f, 124f / 255f, 1f);
            Color bgCoast = new Color(56f / 255f, 66f / 255f, 74f / 255f, 1f);
            Color hlGold = new Color(244f / 255f, 206f / 255f, 86f / 255f, 1f);     // #F2C94C 明亮鎏金
            Color hlVassal = new Color(192f / 255f, 174f / 255f, 108f / 255f, 1f);  // 柔和淡金
            Color redBox = new Color(255f / 255f, 106f / 255f, 92f / 255f, 1f);     // #FF6A5C 2px 朱红框
            Color frameGold = CK3WanguoTheme.ColGold;
            Color shadowCol = new Color(0.03f, 0.05f, 0.07f, 1f);

            // 2px 底部与左侧暗阴影
            for (int sy = y0 - 2; sy < y0 + ih; sy++)
            {
                for (int sx = x0 - 2; sx < x0 + iw; sx++)
                {
                    if (sx >= 1 && sx < w - 1 && sy >= 1 && sy < h - 1)
                    {
                        bool inBox = sx >= x0 && sx < x0 + iw && sy >= y0 && sy < y0 + ih;
                        if (!inBox) px[sy * w + sx] = Color.Lerp(px[sy * w + sx], shadowCol, 0.72f);
                    }
                }
            }

            bool showViewportBox = (vMaxX - vMinX) < zw * 0.92f || (vMaxY - vMinY) < zh * 0.92f;
            int bx0 = x0 + Mathf.Clamp((int)((vMinX / zw) * iw), 1, iw - 3);
            int bx1 = x0 + Mathf.Clamp((int)((vMaxX / zw) * iw), 2, iw - 2);
            int by0 = y0 + Mathf.Clamp((int)((vMinY / zh) * ih), 1, ih - 3);
            int by1 = y0 + Mathf.Clamp((int)((vMaxY / zh) * ih), 2, ih - 2);

            for (int iy = 0; iy < ih; iy++)
            {
                int zy = Mathf.Clamp((int)((iy + 0.5f) / ih * zh), 0, zh - 1);
                for (int ix = 0; ix < iw; ix++)
                {
                    int pxX = x0 + ix;
                    int pxY = y0 + iy;
                    if (ix == 0 || iy == 0 || ix == iw - 1 || iy == ih - 1)
                    {
                        px[pxY * w + pxX] = frameGold;
                        continue;
                    }

                    int zx = Mathf.Clamp((int)((ix + 0.5f) / iw * zw), 0, zw - 1);
                    byte st = zoneState[zy * zw + zx];

                    Color c;
                    if (st == 0) c = bgOcean;
                    else if (st == 4) c = hlGold;
                    else if (st == 3) c = hlVassal;
                    else c = IsCoastlineZone(zx, zy, zw, zh, zoneState) ? bgCoast : bgLand;

                    if (showViewportBox)
                    {
                        bool onRed = ((pxX >= bx0 && pxX <= bx0 + 1 || pxX >= bx1 - 1 && pxX <= bx1) && pxY >= by0 && pxY <= by1) ||
                                     ((pxY >= by0 && pxY <= by0 + 1 || pxY >= by1 - 1 && pxY <= by1) && pxX >= bx0 && pxX <= bx1);
                        if (onRed) c = redBox;
                    }

                    px[pxY * w + pxX] = c;
                }
            }

            // 若本国在全球缩略图上跨度 < 10px，在重心绘带深色描边的亮金定位圆点（半径 3.5px）
            if (coreCenterX >= 0f && coreCenterY >= 0f && maxZx >= minZx && maxZy >= minZy)
            {
                float insetSpanX = ((maxZx - minZx + 1f) / zw) * iw;
                float insetSpanY = ((maxZy - minZy + 1f) / zh) * ih;
                if (insetSpanX < 10f || insetSpanY < 10f)
                {
                    float dotX = x0 + (coreCenterX / zw) * iw;
                    float dotY = y0 + (coreCenterY / zh) * ih;
                    for (int dy = -5; dy <= 5; dy++)
                    {
                        for (int dx = -5; dx <= 5; dx++)
                        {
                            int tx = Mathf.RoundToInt(dotX) + dx;
                            int ty = Mathf.RoundToInt(dotY) + dy;
                            if (tx <= x0 || tx >= x0 + iw - 1 || ty <= y0 || ty >= y0 + ih - 1) continue;
                            float d = Mathf.Sqrt((tx - dotX) * (tx - dotX) + (ty - dotY) * (ty - dotY));
                            if (d <= 3.5f) px[ty * w + tx] = hlGold;
                            else if (d <= 4.7f) px[ty * w + tx] = shadowCol;
                        }
                    }
                }
            }
        }

        // =====================================================================
        // 5. 内部辅助
        // =====================================================================

        private static Kingdom GetLiveKingdom(long id)
        {
            if (id <= 0L || World.world == null || World.world.kingdoms == null) return null;
            Kingdom k = World.world.kingdoms.get(id);
            return (k != null && k.isAlive()) ? k : null;
        }

        private static int ResolveFallbackArchStyle(long realmId, int gov)
        {
            if (gov == CK3InstitutionSystem.GovCelestial) return CK3InstitutionSystem.ArchEastAsia;
            if (gov == CK3InstitutionSystem.GovNomad) return CK3InstitutionSystem.ArchSteppe;
            if (gov == CK3InstitutionSystem.GovAdministrative) return CK3InstitutionSystem.ArchByzantine;
            if (gov == CK3InstitutionSystem.GovClan) return CK3InstitutionSystem.ArchMENA;
            return (int)(Math.Abs(realmId) % CK3InstitutionSystem.ArchStyleCount);
        }

        private static int ComputeRealmRank(long realmId)
        {
            List<long> top = CK3HistoryBookSystem.GetTopRealmIdsForMetric(CK3HistoryBookSystem.MetricCities, 32);
            if (top != null)
            {
                for (int i = 0; i < top.Count; i++)
                {
                    if (top[i] == realmId) return i + 1;
                }
            }
            return 1;
        }

        private static int CountArchivedWars(long realmId)
        {
            int c = 0;
            foreach (KeyValuePair<long, WarArchiveRecord> kv in WarArchive)
            {
                WarArchiveRecord r = kv.Value;
                if (r != null && (r.AttackerId == realmId || r.DefenderId == realmId)) c++;
            }
            return c;
        }

        private static string ResolveWarReasonZh(War w)
        {
            if (w == null || w.data == null) return "疆域争霸";
            string wt = w.data.war_type ?? string.Empty;
            if (wt.IndexOf("rebel", StringComparison.OrdinalIgnoreCase) >= 0) return "藩镇叛乱";
            if (wt.IndexOf("spite", StringComparison.OrdinalIgnoreCase) >= 0) return "宿怨复仇";
            if (wt.IndexOf("whisper", StringComparison.OrdinalIgnoreCase) >= 0) return "天意征伐";
            return "拓土争霸";
        }

        private static string ResolveEraNameZh()
        {
            try
            {
                if (World.world != null && World.world.era_manager != null)
                {
                    WorldAgeAsset age = World.world.era_manager.getCurrentAge();
                    if (age != null)
                    {
                        string loc = LocalizedTextManager.getText(age.getLocaleID());
                        if (!string.IsNullOrEmpty(loc)) return loc;
                        return age.id ?? "纪元流转";
                    }
                }
            }
            catch { }
            return "纪元流转";
        }

        private static void EvictOldestMap()
        {
            while (MapCacheOrder.Count > 0)
            {
                long k = MapCacheOrder.Dequeue();
                CachedMapEntry old;
                if (MapCache.TryGetValue(k, out old))
                {
                    MapCache.Remove(k);
                    DestroyMapEntry(old);
                    return;
                }
            }
        }

        private static void DestroyMapEntry(CachedMapEntry e)
        {
            if (e == null) return;
            if (e.Sprite != null) UnityEngine.Object.Destroy(e.Sprite);
            if (e.Tex != null) UnityEngine.Object.Destroy(e.Tex);
            e.Sprite = null;
            e.Tex = null;
        }

        private static void EvictOldestInteractiveMap()
        {
            while (InteractiveMapCacheOrder.Count > 0)
            {
                long k = InteractiveMapCacheOrder.Dequeue();
                InteractiveWikiMapBundle old;
                if (InteractiveMapCache.TryGetValue(k, out old))
                {
                    InteractiveMapCache.Remove(k);
                    DestroyInteractiveBundle(old);
                    return;
                }
            }
        }

        private static void DestroyInteractiveBundle(InteractiveWikiMapBundle b)
        {
            if (b == null) return;
            if (b.FullWorldSprite != null) UnityEngine.Object.Destroy(b.FullWorldSprite);
            if (b.FullWorldTex != null) UnityEngine.Object.Destroy(b.FullWorldTex);
            if (b.LocatorInsetSprite != null) UnityEngine.Object.Destroy(b.LocatorInsetSprite);
            if (b.LocatorInsetTex != null) UnityEngine.Object.Destroy(b.LocatorInsetTex);
            b.FullWorldSprite = null;
            b.FullWorldTex = null;
            b.LocatorInsetSprite = null;
            b.LocatorInsetTex = null;
        }

        private static string Truncate(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Length <= maxLen ? s : (s.Substring(0, maxLen) + "...");
        }

        private static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace(";", " ").Replace("|", " ").Trim();
        }

        private static string Unesc(string s)
        {
            return s ?? string.Empty;
        }
    }
}
