using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace CK3TabletopMod
{
    public enum CustomMapMode
    {
        None = 0,
        DeJureCounty = 1,
        DeJureDuchy = 2,
        DeJureKingdom = 3,
        DeJureEmpire = 4,
        DeJureHegemony = 5,
        Government = 6,
        VassalProvince = 7,
        SuccessionPreview = 8,
        SilkRoadWonders = 9,
        Replay = 10,
        Ethnicity = 11,
        CultureSphere = 12,
        Script = 13,
        DeJureMarquessate = 14
    }

    /// <summary>
    /// Per-WorldBox-Kingdom derived institution state (title tier, government, de jure holdings).
    /// Mirrored into Kingdom.data custom data (ck3_tier / ck3_gov) so it persists inside the native .wbox save.
    /// </summary>
    public sealed class KingdomInstitution
    {
        public long Id;
        public int Stamp;
        public int Tier = -1;       // 0 County .. 5 Hegemony
        public int Gov = -1;        // CK3InstitutionSystem.Gov*
        public int CrownAuth = 0;   // 0..3
        public int SuccLaw = 0;     // CK3InstitutionSystem.Succ*
        public int Mandate = 65;    // 0..100 Legitimacy / Mandate of Heaven
        public int ArchStyle = -1;  // CK3InstitutionSystem.Arch*
        public bool GovManual;
        public int Cities;
        public int Pop;
        public int DomainCount;
        public int VassalCount;
        public int ProvinceCount;
        public int CivicCount;
        public int MilitaryCount;
        public int MetroCount;
        public int HeldMarquessates;
        public int HeldDuchies;
        public int HeldKingdoms;
        public int HeldEmpires;
        public int HeldHegemonies;
        public int CoreKingdom = -1;
        public int CoreEmpire = -1;
        public int CoreHegemony = -1;
        public int PrimaryTitleTier = -1;       // -1 = auto; 0..5 = explicit CK3 Primary Title
        public int PrimaryTitleIdx = -1;
        public string PrimaryTitleDisplay = string.Empty;
        public string Name = string.Empty;
        public string MapLabel = string.Empty;
        public int CachedCityCapBonus;
    }

    /// <summary>
    /// Tier 1 M1 (#78): CK3 Institutions — 6-tier titles (Barony..Hegemony), emergent De Jure hierarchy, early government classification,
    /// native LoyaltyLibrary factors, custom map modes and .wbox persistence.
    /// Everything runs on a 1.5s slow tick + low-frequency events; NanoObject.name is NEVER modified (display-layer composition only).
    /// </summary>
    public static class CK3InstitutionSystem
    {
        public const int TierBarony = 0;        // legacy alias
        public const int TierCounty = 0;
        public const int TierMarquessate = 1;
        public const int TierDuchy = 2;
        public const int TierKingdom = 3;
        public const int TierEmpire = 4;
        public const int TierHegemony = 5;

        public const int GovTribal = 0;
        public const int GovNomad = 1;
        public const int GovFeudal = 2;
        public const int GovClan = 3;
        public const int GovRepublic = 4;
        public const int GovAdministrative = 5;
        public const int GovCelestial = 6;

        // M2 Succession Laws
        public const int SuccTribalElective = 0;
        public const int SuccPartition = 1;
        public const int SuccPrimogeniture = 2;
        public const int SuccClanMerit = 3;
        public const int SuccRepublicanElective = 4;
        public const int SuccKurultai = 5;
        public const int SuccImperialAppointment = 6;
        public const int SuccFeudalElective = 7;
        public const int SuccLawCount = 8;

        // M2 City Province Specializations & Fief Modes
        public const int ProvStandard = 0;
        public const int ProvMetropolitan = 1;
        public const int ProvCivic = 2;
        public const int ProvMilitary = 3;
        public const int ProvTypeCount = 4;

        public const int FiefDomain = 0;
        public const int FiefFeudalVassal = 1;
        public const int FiefAdminProvince = 2;

        // Tier 3 Architectural Styles (Plan C multi-civ buildings)
        public const int ArchEastAsia = 0;
        public const int ArchJapanese = 1;
        public const int ArchSEAsia = 2;
        public const int ArchWestern = 3;
        public const int ArchByzantine = 4;
        public const int ArchMENA = 5;
        public const int ArchIndian = 6;
        public const int ArchSteppe = 7;
        public const int ArchStyleCount = 8;

        // Owner-key MetaType slots (5 bits: 0..31; native MetaType values are 0..17)
        public const int KeyTypeMarquessate = 31;
        public const int KeyTypeCounty = 30;
        public const int KeyTypeDuchy = 29;
        public const int KeyTypeKingdom = 28;
        public const int KeyTypeEmpire = 27;
        public const int KeyTypeGovernment = 26;
        public const int KeyTypeVassalProvince = 25;
        public const int KeyTypeHegemony = 24;
        public const int KeyTypeSuccession = 23;
        public const int KeyTypeSilkRoad = 22;
        public const int KeyTypeReplay = 21;
        public const int KeyTypeEthnicity = 20;
        public const int KeyTypeCultureSphere = 19;
        public const int KeyTypeScript = 18;

        private const int ContentVersion = 5;
        private const string KeyVer = "ck3_inst_ver";
        private const string KeyDim = "ck3_dejure_dim";
        private const string KeyZones = "ck3_dejure_zones";
        private const string KeyTitles = "ck3_dejure_titles";
        private const string KeyYear = "ck3_drift_year";
        private const int DriftYears = 60;
        private const long IdMask = 0xFFFFFFFFFFL;

        private static readonly string[] TierZh = { "伯国", "侯国", "公国", "王国", "帝国", "霸权" };
        private static readonly string[] TierEn = { "County", "Marquessate", "Duchy", "Kingdom", "Empire", "Hegemony" };
        private static readonly string[] GovZh = { "部落制", "游牧制", "封建制", "氏族制", "共和制", "行政官僚制", "天朝科举制" };
        private static readonly string[] GovEn = { "Tribal", "Nomad", "Feudal", "Clan", "Republic", "Administrative", "Celestial" };
        private static readonly string[] SuccZh = { "部落推选", "均分继承", "长子继承", "氏族择贤", "共和选举", "库里台推举", "帝国举荐", "选帝侯制" };
        private static readonly string[] SuccEn = { "Tribal Elective", "Partition", "Primogeniture", "Clan Merit", "Republican", "Kurultai", "Imperial Appt.", "Feudal Elective" };
        private static readonly string[] ProvZh = { "普通郡县", "京畿重地", "农工商省", "边防军区" };
        private static readonly string[] ProvEn = { "Standard", "Metropolitan", "Civic", "Military" };
        private static readonly string[] FiefZh = { "直辖领", "世袭采邑", "中央行省" };
        private static readonly string[] FiefEn = { "Domain", "Feudal Fief", "Admin Province" };
        private static readonly string[] ArchZh = { "华夏东亚", "日式和风", "东南亚高棉", "西欧中世纪", "拜占庭地中海", "波斯中东", "印度南亚", "草原毡房" };
        private static readonly string[] ArchEn = { "EastAsia", "Japanese", "SEAsia", "Western", "Byzantine", "MENA", "Indian", "Steppe" };
        private static readonly string[] CjkMultiSuffixes =
        {
            "联合王国", "苏维埃共和国", "社会主义共和国", "人民共和国", "大公国", "伯爵领", "公爵领", "侯爵领", "男爵领",
            "共和国", "合众国", "共同体", "联盟", "联邦", "汗国", "幕府", "天朝", "帝国", "王国", "公国", "伯国", "侯国",
            "伯爵", "公爵", "侯爵", "男爵", "部落", "王朝", "领地", "行省", "总督府"
        };
        private static readonly string[] CjkSingleSuffixes = { "国", "朝", "州", "郡", "邑" };
        private static readonly string[] LatinPrefixes =
        {
            "United Kingdom of ", "Grand Duchy of ", "Principality of ", "Republic of ", "Commonwealth of ",
            "Federation of ", "Khanate of ", "Sultanate of ", "Tsardom of ", "Hegemony of ",
            "Empire of ", "Kingdom of ", "Duchy of ", "County of ", "Barony of ", "Chiefdom of "
        };
        private static readonly string[] LatinTails =
        {
            " United Kingdom", " Grand Duchy", " Principality", " Republic", " Federation",
            " Khanate", " Sultanate", " Tsardom", " Hegemony", " Empire", " Kingdom", " Duchy", " County", " Barony", " Chiefdom"
        };
        private static readonly string[] LatinWords =
        {
            "kingdom", "empire", "duchy", "county", "hegemony", "chiefdom", "republic", "khanate", "sultanate", "principality", "federation"
        };

        private static readonly Color32[] GovColors =
        {
            new Color32(140, 97, 56, 255),   // Tribal   - warm brown
            new Color32(224, 179, 56, 255),  // Nomad    - steppe gold
            new Color32(51, 82, 158, 255),   // Feudal   - deep blue
            new Color32(51, 148, 92, 255),   // Clan     - jade green
            new Color32(199, 51, 66, 255),   // Republic - crimson
            new Color32(117, 61, 158, 255),  // Admin    - imperial purple
            new Color32(173, 36, 31, 255)    // Celestial- vermilion
        };

        // ---- layout state ----
        private static int _zw;
        private static int _zh;
        private static ushort[] _zoneCounty;
        private static ushort[] _zoneMarquessate;
        private static ushort[] _zoneDuchy;
        private static readonly List<DeJureTitle> Counties = new List<DeJureTitle>();
        private static readonly List<DeJureTitle> Marquessates = new List<DeJureTitle>();
        private static readonly List<DeJureTitle> Duchies = new List<DeJureTitle>();
        private static readonly List<DeJureTitle> Kingdoms = new List<DeJureTitle>();
        private static readonly List<DeJureTitle> Empires = new List<DeJureTitle>();
        private static readonly List<DeJureTitle> Hegemonies = new List<DeJureTitle>();
        private static bool _ready;
        private static int _lastYear = -1;
        private static string _lastLang = string.Empty;

        // ---- runtime state ----
        private static readonly Dictionary<long, KingdomInstitution> Infos = new Dictionary<long, KingdomInstitution>(64);
        private static readonly List<long> StaleScratch = new List<long>(16);
        private static readonly Dictionary<long, int> CountyKingdomZones = new Dictionary<long, int>(512);
        private static readonly Dictionary<long, int> MarquessateKingdomZones = new Dictionary<long, int>(384);
        private static readonly Dictionary<long, int> DuchyKingdomZones = new Dictionary<long, int>(256);
        private static readonly Dictionary<long, int> HeldDuchyPerKingdom = new Dictionary<long, int>(128);
        private static readonly Dictionary<long, int> HeldKingdomPerEmpire = new Dictionary<long, int>(64);
        private static readonly Dictionary<long, int> HeldEmpirePerHegemony = new Dictionary<long, int>(32);
        private static int[] _bestCountyCount = new int[0];
        private static long[] _bestCountyKid = new long[0];
        private static int[] _bestMarqCount = new int[0];
        private static long[] _bestMarqKid = new long[0];
        private static int[] _bestCount = new int[0];
        private static long[] _bestKid = new long[0];
        private static int[] _bestKChild = new int[0];
        private static long[] _bestKKid = new long[0];
        private static int[] _bestEChild = new int[0];
        private static long[] _bestEKid = new long[0];
        private static int[] _bestHChild = new int[0];
        private static long[] _bestHKid = new long[0];
        private static int[] _kingdomChildren = new int[0];
        private static int[] _empireChildren = new int[0];
        private static int[] _hegemonyChildren = new int[0];
        private static readonly HashSet<long> CreditScratch = new HashSet<long>();
        private static readonly HashSet<int> CountyHasCityScratch = new HashSet<int>();
        private static readonly Dictionary<int, City> PrimaryByCountyScratch = new Dictionary<int, City>(128);

        // SlowTick pause-skip, naming-gate & 6-stage staggered yearly state machine
        private static bool _slowTickDirty = true;
        private static bool _hasCompletedInitialSlowTick;
        private static int _lastSlowTickStateVersion = -1;
        private static int _lastSlowTickCityCount = -1;
        private static int _lastSlowTickKingdomCount = -1;
        private static int _lastNamingCityCount = -1;
        private static int _lastNamingCultureCount = -1;
        private static int _lastNamingYear = -1;
        private static int _pendingYearlyStage;
        private static int _pendingYearlyDelta;

        private static CustomMapMode _customMode = CustomMapMode.None;
        private static int _nativeSig;
        private static bool _hasWorldInit;

        public static int CultureSphereSubMode { get; private set; }
        public static int StateVersion { get; private set; }
        public static bool Ready { get { return _ready; } }

        public static CustomMapMode ActiveCustomMode
        {
            get
            {
                if (_customMode == CustomMapMode.None) return CustomMapMode.None;
                if (!_ready || !TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions) return CustomMapMode.None;
                return _customMode;
            }
        }

        public static bool UseHanzi
        {
            get
            {
                GameLanguageAsset lang = LocalizedTextManager.current_language;
                return lang != null && lang.is_hanzi;
            }
        }

        public static string L(string zh, string en)
        {
            return UseHanzi ? zh : en;
        }

        // =====================================================================
        // Lifecycle
        // =====================================================================

        public static void OnWorldCleared()
        {
            _ready = false;
            _hasWorldInit = false;
            _zoneCounty = null;
            _zoneMarquessate = null;
            _zoneDuchy = null;
            CK3SuccessionPatches.ClearPreviewCache();
            _zw = 0;
            _zh = 0;
            Counties.Clear();
            Marquessates.Clear();
            Duchies.Clear();
            Kingdoms.Clear();
            Empires.Clear();
            Hegemonies.Clear();
            Infos.Clear();
            CountyKingdomZones.Clear();
            MarquessateKingdomZones.Clear();
            DuchyKingdomZones.Clear();
            CreditScratch.Clear();
            CountyHasCityScratch.Clear();
            PrimaryByCountyScratch.Clear();
            _lastYear = -1;
            _slowTickDirty = true;
            _hasCompletedInitialSlowTick = false;
            _lastSlowTickStateVersion = -1;
            _lastSlowTickCityCount = -1;
            _lastSlowTickKingdomCount = -1;
            _lastNamingCityCount = -1;
            _lastNamingCultureCount = -1;
            _lastNamingYear = -1;
            _pendingYearlyStage = 0;
            _pendingYearlyDelta = 0;
            _customMode = CustomMapMode.None;
            CultureSphereSubMode = 0;
            CK3TributarySystem.OnWorldCleared();
            CK3PersonalDiplomacySystem.OnWorldCleared();
            CK3UprisingEventSystem.OnWorldCleared();
            CK3WarSystem.OnWorldCleared();
            CK3DecreeSystem.OnWorldCleared();
            CK3CourtDramaSystem.OnWorldCleared();
            CK3GrandStrategyExtras.OnWorldCleared();
            CK3HistoryBookSystem.OnWorldCleared();
            CK3MapReplaySystem.OnWorldCleared();
            CK3NationWikiSystem.OnWorldCleared();
            CK3KingdomArchive.OnWorldCleared();
            CK3Cavalry.OnWorldCleared();
            CK3DynastySystem.OnWorldCleared();
            CK3WanguoMetaSystem.OnWorldCleared();
            CK3NationalFlagSystem.OnWorldCleared();
            CK3PixelPortraitHelper.ClearCache();
            StateVersion++;
        }

        public static void OnWorldReady()
        {
            _ready = false;
            _hasWorldInit = false; // runtime picks this up next frame (never heavy work inside Harmony postfix)
            _slowTickDirty = true;
            _hasCompletedInitialSlowTick = false;
            _lastNamingCityCount = -1;
            _lastNamingCultureCount = -1;
            _lastNamingYear = -1;
            _pendingYearlyStage = 0;
            _pendingYearlyDelta = 0;
        }

        public static bool NeedsInit
        {
            get { return !_hasWorldInit; }
        }

        public static void EnsureInitialized()
        {
            if (_hasWorldInit) return;
            if (SmoothLoader.isLoading() || World.world == null || World.world.zone_calculator == null) return;
            ZoneCalculator zc = World.world.zone_calculator;
            if (zc.map == null || zc.zones == null || zc.zones.Count == 0 || zc.zones_total_x <= 0) return;
            if (World.world.map_stats == null) return;

            _hasWorldInit = true;
            _zw = zc.zones_total_x;
            CK3TributarySystem.LoadWarKindsFromMapStats();
            _zh = zc.zones_total_y;

            bool loaded = TryLoadFromMapStats();
            if (!loaded)
            {
                GenerateFresh(zc);
            }

            _ready = _zoneDuchy != null && Duchies.Count > 0;
            CK3Cavalry.OnWorldReady();
            CK3DynastySystem.OnWorldReadySync();
            CK3WanguoMetaSystem.OnWorldReadySync();
            CK3NationalFlagSystem.EnsureLoaded();
            SmoothAsciiDeJureNamesOnLoad();
            RefreshDisplayNames();
            StateVersion++;
            if (_ready)
            {
                Debug.Log(string.Format("[CK3TabletopMod] CK3 Institutions ready (loaded={0}): zones={1}x{2}, duchies={3}, kingdoms={4}, empires={5}",
                    loaded, _zw, _zh, Duchies.Count, Kingdoms.Count, Empires.Count));
            }
        }

        // =====================================================================
        // Generation
        // =====================================================================

        private static void GenerateFresh(ZoneCalculator zc)
        {
            Duchies.Clear();
            Kingdoms.Clear();
            Empires.Clear();
            Hegemonies.Clear();
            _zoneDuchy = null;
            CK3SuccessionPatches.ClearPreviewCache();

            // Existing realms act as seeds: capitals first (sorted by realm population desc), then largest non-capital regional hubs
            List<int> citySeeds = new List<int>(128);
            if (World.world.cities != null && World.world.cities.list != null)
            {
                List<City> sorted = new List<City>(World.world.cities.list.Count);
                List<City> cities = World.world.cities.list;
                for (int i = 0; i < cities.Count; i++)
                {
                    City c = cities[i];
                    if (c == null || !c.isAlive()) continue;
                    Kingdom k = c.kingdom;
                    if (k == null || !k.isAlive() || !k.isCiv() || k.wild) continue;
                    sorted.Add(c);
                }
                sorted.Sort((a, b) =>
                {
                    int ca = a.isCapitalCity() ? 1 : 0;
                    int cb = b.isCapitalCity() ? 1 : 0;
                    if (ca != cb) return cb.CompareTo(ca);
                    return b.getPopulationPeople().CompareTo(a.getPopulationPeople());
                });
                for (int i = 0; i < sorted.Count; i++)
                {
                    WorldTile t = sorted[i].getTile();
                    if (t == null || t.zone == null) continue;
                    citySeeds.Add(t.zone.y * _zw + t.zone.x);
                }
            }

            ushort[] zd;
            List<DeJureTitle> d, k2, e, h2;
            bool ok = CK3DeJureGenerator.Generate(zc, citySeeds, MapBox.current_world_seed_id, out zd, out d, out k2, out e, out h2);
            if (!ok) return;

            _zoneDuchy = zd;
            Duchies.AddRange(d);
            Kingdoms.AddRange(k2);
            Empires.AddRange(e);
            Hegemonies.AddRange(h2);
            Counties.Clear();
            Marquessates.Clear();
            List<DeJureTitle> marqs, counties;
            CK3DeJureGenerator.BuildMarquessatesAndCountiesFromDuchies(zc, _zw, _zh, _zoneDuchy, Duchies, out marqs, out _zoneMarquessate, out counties, out _zoneCounty);
            Marquessates.AddRange(marqs);
            Counties.AddRange(counties);
        }

        // =====================================================================
        // Persistence (.wbox via MapStats.custom_data)
        // =====================================================================

        private static string SanitizeName(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace('|', ' ').Replace('\n', ' ').Replace('\r', ' ').Trim();
        }

        public static void FlushToMapStats()
        {
            if (!_ready || !TabletopConfig.EnableInstitutions || World.world == null || World.world.map_stats == null) return;
            try
            {
                MapStats ms = World.world.map_stats;
                if (ms.custom_data == null) ms.custom_data = new SaveCustomData();
                SaveCustomData cd = ms.custom_data;
                CK3TributarySystem.FlushWarKindsToMapStats();
                CK3TributarySystem.FlushTributesToMapStats();
                CK3PersonalDiplomacySystem.FlushToMapStats();
                CK3UprisingEventSystem.FlushToMapStats();
                CK3WarSystem.FlushToMapStats();
                CK3DecreeSystem.FlushToMapStats();
                CK3CourtDramaSystem.FlushToMapStats();
                CK3GrandStrategyExtras.FlushToMapStats();
                CK3HistoryBookSystem.FlushToMapStats();
                CK3MapReplaySystem.FlushToMapStats();
                CK3NationWikiSystem.FlushToMapStats();
                CK3KingdomArchive.SnapshotAllRealms();
                CK3KingdomArchive.FlushToMapStats();
                CK3DynastySystem.FlushToMapStats();
                CK3WanguoMetaSystem.FlushToMapStats();
                CK3NationalFlagSystem.FlushToMapStats();

                // RLE zone map -> base64 (4 bytes per run)
                List<byte> bytes = new List<byte>(8192);
                int total = _zoneDuchy.Length;
                int i = 0;
                while (i < total)
                {
                    ushort v = _zoneDuchy[i];
                    int run = 1;
                    while (i + run < total && _zoneDuchy[i + run] == v && run < 65535) run++;
                    bytes.Add((byte)(v & 0xFF));
                    bytes.Add((byte)(v >> 8));
                    bytes.Add((byte)(run & 0xFF));
                    bytes.Add((byte)(run >> 8));
                    i += run;
                }

                StringBuilder sb = new StringBuilder(4096);
                for (int d = 0; d < Duchies.Count; d++)
                {
                    DeJureTitle t = Duchies[d];
                    sb.Append("D|").Append(SanitizeName(t.Name)).Append('|').Append(t.Parent).Append('|').Append(t.Named ? 1 : 0)
                      .Append('|').Append(t.HolderId).Append('|').Append(t.HoldYears).Append('\n');
                }
                for (int k = 0; k < Kingdoms.Count; k++)
                {
                    DeJureTitle t = Kingdoms[k];
                    sb.Append("K|").Append(SanitizeName(t.Name)).Append('|').Append(t.Parent).Append('|').Append(t.Named ? 1 : 0).Append('\n');
                }
                for (int e = 0; e < Empires.Count; e++)
                {
                    DeJureTitle t = Empires[e];
                    sb.Append("E|").Append(SanitizeName(t.Name)).Append('|').Append(t.Parent).Append('|').Append(t.Named ? 1 : 0).Append('\n');
                }
                for (int h = 0; h < Hegemonies.Count; h++)
                {
                    DeJureTitle t = Hegemonies[h];
                    sb.Append("H|").Append(SanitizeName(t.Name)).Append("|-1|").Append(t.Named ? 1 : 0).Append('\n');
                }
                for (int m = 0; m < Marquessates.Count; m++)
                {
                    DeJureTitle t = Marquessates[m];
                    sb.Append("M|").Append(SanitizeName(t.Name)).Append('|').Append(t.Parent).Append('|').Append(t.Named ? 1 : 0)
                      .Append('|').Append(t.HolderId).Append('|').Append(t.HoldYears).Append('|').Append(t.IsEmergentReady ? 1 : 0).Append('\n');
                }
                // Persist explicit Created/Usurped/Destroyed flags & title holder histories across all 6 tiers
                AppendTitleStateLines(sb, TierCounty, Counties);
                AppendTitleStateLines(sb, TierMarquessate, Marquessates);
                AppendTitleStateLines(sb, TierDuchy, Duchies);
                AppendTitleStateLines(sb, TierKingdom, Kingdoms);
                AppendTitleStateLines(sb, TierEmpire, Empires);
                AppendTitleStateLines(sb, TierHegemony, Hegemonies);
                AppendHistoryLines(sb, TierDuchy, Duchies);
                AppendHistoryLines(sb, TierKingdom, Kingdoms);
                AppendHistoryLines(sb, TierEmpire, Empires);
                AppendHistoryLines(sb, TierHegemony, Hegemonies);
                AppendHistoryLines(sb, TierMarquessate, Marquessates);
                AppendHistoryLines(sb, TierCounty, Counties);

                cd.set(KeyVer, ContentVersion);
                cd.set(KeyDim, _zw + "x" + _zh);
                cd.set(KeyZones, Convert.ToBase64String(bytes.ToArray()));
                cd.set(KeyTitles, sb.ToString());
                cd.set(KeyYear, _lastYear);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3TabletopMod] Failed to flush institutions into map_stats: " + ex.Message);
            }
        }

        public static void RegenerateDeJureNow()
        {
            if (World.world == null || World.world.zone_calculator == null) return;
            ZoneCalculator zc = World.world.zone_calculator;
            if (zc.map == null || zc.zones_total_x <= 0) return;
            _zw = zc.zones_total_x;
            _zh = zc.zones_total_y;
            GenerateFresh(zc);
            _ready = _zoneDuchy != null && Duchies.Count > 0;
            _lastYear = -1;
            _slowTickDirty = true;
            _lastNamingCityCount = -1;
            _lastNamingYear = -1;
            if (_ready)
            {
                RefreshDisplayNames();
                FlushToMapStats();
            }
            StateVersion++;
        }

        private static bool TryLoadFromMapStats()
        {
            try
            {
                SaveCustomData cd = World.world.map_stats.custom_data;
                if (cd == null) return false;

                int ver;
                cd.get(KeyVer, out ver, 0);
                // Upgrade v2/v3/v4 saves to v5 (with Hegemony Tier 5 & realm-aware v4 clustering) automatically!
                if (ver < 5 || ver > ContentVersion) return false;

                string dim;
                cd.get(KeyDim, out dim, null);
                if (dim != _zw + "x" + _zh) return false;

                string zonesB64;
                string titles;
                cd.get(KeyZones, out zonesB64, null);
                cd.get(KeyTitles, out titles, null);
                if (string.IsNullOrEmpty(zonesB64) || string.IsNullOrEmpty(titles)) return false;

                byte[] raw = Convert.FromBase64String(zonesB64);
                ushort[] zd = new ushort[_zw * _zh];
                int pos = 0;
                for (int i = 0; i + 3 < raw.Length; i += 4)
                {
                    ushort v = (ushort)(raw[i] | (raw[i + 1] << 8));
                    int run = raw[i + 2] | (raw[i + 3] << 8);
                    for (int r = 0; r < run && pos < zd.Length; r++) zd[pos++] = v;
                }
                if (pos != zd.Length) return false;

                List<DeJureTitle> savedM = new List<DeJureTitle>();
                List<DeJureTitle> d = new List<DeJureTitle>();
                List<DeJureTitle> k = new List<DeJureTitle>();
                List<DeJureTitle> e = new List<DeJureTitle>();
                List<DeJureTitle> h = new List<DeJureTitle>();
                List<string[]> pendingHist = new List<string[]>(64);
                List<string[]> pendingState = new List<string[]>(32);
                string[] lines = titles.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (line.Length < 3) continue;
                    string[] p = line.Split('|');
                    if (p.Length < 4) continue;
                    if (p[0] == "TH") { if (p.Length >= 8) pendingHist.Add(p); continue; }
                    if (p[0] == "TX") { if (p.Length >= 6) pendingState.Add(p); continue; }

                    DeJureTitle t = new DeJureTitle();
                    t.Name = p[1];
                    t.Parent = int.Parse(p[2]);
                    t.Named = p[3] == "1";
                    if (p[0] == "M")
                    {
                        if (p.Length >= 6)
                        {
                            t.HolderId = long.Parse(p[4]);
                            t.HoldYears = int.Parse(p[5]);
                        }
                        if (p.Length >= 7) t.IsEmergentReady = p[6] == "1";
                        savedM.Add(t);
                    }
                    else if (p[0] == "D")
                    {
                        if (p.Length >= 6)
                        {
                            t.HolderId = long.Parse(p[4]);
                            t.HoldYears = int.Parse(p[5]);
                        }
                        d.Add(t);
                    }
                    else if (p[0] == "K") k.Add(t);
                    else if (p[0] == "E") e.Add(t);
                    else if (p[0] == "H") h.Add(t);
                }
                if (d.Count == 0) return false;

                // Validate cross references & recompute zone aggregates
                for (int i = 0; i < zd.Length; i++)
                {
                    if (zd[i] > d.Count) return false;
                }
                for (int i = 0; i < d.Count; i++) if (d[i].Parent >= k.Count) return false;
                for (int i = 0; i < k.Count; i++) if (k[i].Parent >= e.Count) return false;
                if (h.Count == 0 && e.Count > 0) h = CK3DeJureGenerator.BuildHegemoniesFromEmpires(e);
                for (int i = 0; i < e.Count; i++) if (e[i].Parent >= h.Count) e[i].Parent = h.Count > 0 ? 0 : -1;

                double[] sx = new double[d.Count];
                double[] sy = new double[d.Count];
                for (int i = 0; i < zd.Length; i++)
                {
                    int di = zd[i] - 1;
                    if (di < 0) continue;
                    d[di].ZoneCount++;
                    sx[di] += i % _zw;
                    sy[di] += i / _zw;
                }
                for (int i = 0; i < d.Count; i++)
                {
                    int zc = Math.Max(1, d[i].ZoneCount);
                    d[i].Cx = (float)(sx[i] / zc);
                    d[i].Cy = (float)(sy[i] / zc);
                }
                for (int i = 0; i < d.Count; i++)
                {
                    if (d[i].Parent >= 0) k[d[i].Parent].ZoneCount += d[i].ZoneCount;
                }
                for (int i = 0; i < k.Count; i++)
                {
                    if (k[i].Parent >= 0) e[k[i].Parent].ZoneCount += k[i].ZoneCount;
                }
                for (int i = 0; i < e.Count; i++)
                {
                    if (e[i].Parent >= 0 && e[i].Parent < h.Count) h[e[i].Parent].ZoneCount += e[i].ZoneCount;
                }

                int yr;
                cd.get(KeyYear, out yr, -1);
                _lastYear = yr;

                _zoneDuchy = zd;
                Duchies.Clear(); Duchies.AddRange(d);
                Kingdoms.Clear(); Kingdoms.AddRange(k);
                Empires.Clear(); Empires.AddRange(e);
                Hegemonies.Clear(); Hegemonies.AddRange(h);
                Counties.Clear();
                Marquessates.Clear();
                List<DeJureTitle> builtMarqs, builtCounties;
                CK3DeJureGenerator.BuildMarquessatesAndCountiesFromDuchies(World.world != null ? World.world.zone_calculator : null, _zw, _zh, _zoneDuchy, Duchies, out builtMarqs, out _zoneMarquessate, out builtCounties, out _zoneCounty);
                Marquessates.AddRange(builtMarqs);
                Counties.AddRange(builtCounties);
                bool hasMarqData = savedM.Count > 0;
                if (savedM.Count == Marquessates.Count)
                {
                    for (int mi = 0; mi < Marquessates.Count; mi++)
                    {
                        Marquessates[mi].Name = savedM[mi].Name;
                        Marquessates[mi].Named = savedM[mi].Named;
                        Marquessates[mi].HolderId = savedM[mi].HolderId;
                        Marquessates[mi].HoldYears = savedM[mi].HoldYears;
                        Marquessates[mi].IsEmergentReady = savedM[mi].IsEmergentReady;
                    }
                }
                RestoreTitleStateLines(pendingState, hasMarqData);
                RestoreHistoryLines(pendingHist, hasMarqData);
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3TabletopMod] Failed to load saved institutions (regenerating): " + ex.Message);
                return false;
            }
        }

        // =====================================================================
        // Naming & display
        // =====================================================================

        public static bool ContainsCjk(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] >= 0x2E80) return true;
            }
            return false;
        }

        private static string StripTitleSuffix(string name)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;
            string n = name.Trim();
            if (ContainsCjk(n))
            {
                bool changed = true;
                while (changed && n.Length > 1)
                {
                    changed = false;
                    for (int i = 0; i < CjkMultiSuffixes.Length; i++)
                    {
                        string suf = CjkMultiSuffixes[i];
                        if (n.Length > suf.Length && n.EndsWith(suf, StringComparison.Ordinal))
                        {
                            n = n.Substring(0, n.Length - suf.Length).Trim();
                            changed = true;
                            break;
                        }
                    }
                    if (changed) continue;
                    // Strip single-char political tails (国/朝/州/郡/邑) when stem remains valid
                    for (int i = 0; i < CjkSingleSuffixes.Length; i++)
                    {
                        string suf = CjkSingleSuffixes[i];
                        if (n.Length >= 2 && n.EndsWith(suf, StringComparison.Ordinal))
                        {
                            n = n.Substring(0, n.Length - 1).Trim();
                            changed = true;
                            break;
                        }
                    }
                }
                return n;
            }

            bool latinChanged = true;
            while (latinChanged && n.Length > 2)
            {
                latinChanged = false;
                for (int i = 0; i < LatinPrefixes.Length; i++)
                {
                    if (n.Length > LatinPrefixes[i].Length && n.StartsWith(LatinPrefixes[i], StringComparison.OrdinalIgnoreCase))
                    {
                        n = n.Substring(LatinPrefixes[i].Length).Trim();
                        latinChanged = true;
                        break;
                    }
                }
                if (latinChanged) continue;
                for (int i = 0; i < LatinTails.Length; i++)
                {
                    if (n.Length > LatinTails[i].Length && n.EndsWith(LatinTails[i], StringComparison.OrdinalIgnoreCase))
                    {
                        n = n.Substring(0, n.Length - LatinTails[i].Length).Trim();
                        latinChanged = true;
                        break;
                    }
                }
            }
            return n;
        }

        public static string TierLabel(int tier)
        {
            if (tier < 0) tier = 0;
            if (tier > 5) tier = 5;
            return UseHanzi ? TierZh[tier] : TierEn[tier];
        }

        public static string GovLabel(int gov)
        {
            if (gov < 0 || gov >= GovZh.Length) return L("未定", "Undetermined");
            return UseHanzi ? GovZh[gov] : GovEn[gov];
        }

        public static string SuccLabel(int law)
        {
            if (law < 0 || law >= SuccZh.Length) return L("未定", "Unknown");
            return UseHanzi ? SuccZh[law] : SuccEn[law];
        }

        public static string ProvLabel(int provType)
        {
            if (provType < 0 || provType >= ProvZh.Length) return L("普通郡县", "Standard");
            return UseHanzi ? ProvZh[provType] : ProvEn[provType];
        }

        public static string FiefLabel(int fiefMode)
        {
            if (fiefMode < 0 || fiefMode >= FiefZh.Length) return L("直辖领", "Domain");
            return UseHanzi ? FiefZh[fiefMode] : FiefEn[fiefMode];
        }

        public static string ArchLabel(int arch)
        {
            if (arch < 0 || arch >= ArchZh.Length) return L("自动", "Auto");
            return UseHanzi ? ArchZh[arch] : ArchEn[arch];
        }

        public static int ParseArchStyle(string name)
        {
            if (string.IsNullOrEmpty(name)) return -1;
            for (int i = 0; i < ArchEn.Length; i++)
            {
                if (string.Equals(ArchEn[i], name, StringComparison.OrdinalIgnoreCase)) return i;
            }
            string low = name.ToLowerInvariant();
            if (low.IndexOf("china") >= 0 || low.IndexOf("tgp") >= 0 || low.IndexOf("east") >= 0) return ArchEastAsia;
            if (low.IndexOf("japan") >= 0) return ArchJapanese;
            if (low.IndexOf("seasia") >= 0 || low.IndexOf("khmer") >= 0) return ArchSEAsia;
            if (low.IndexOf("byz") >= 0 || low.IndexOf("med") >= 0) return ArchByzantine;
            if (low.IndexOf("mena") >= 0 || low.IndexOf("persia") >= 0 || low.IndexOf("arab") >= 0) return ArchMENA;
            if (low.IndexOf("india") >= 0) return ArchIndian;
            if (low.IndexOf("steppe") >= 0 || low.IndexOf("nomad") >= 0 || low.IndexOf("yurt") >= 0) return ArchSteppe;
            return ArchWestern;
        }

        public static int ParseGovName(string name)
        {
            if (string.IsNullOrEmpty(name)) return -1;
            for (int i = 0; i < GovEn.Length; i++)
            {
                if (string.Equals(GovEn[i], name, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        public static int GetKingdomArchStyle(Kingdom k)
        {
            if (k == null || k.isRekt()) return ArchEastAsia;
            if (k.data != null)
            {
                bool archManual;
                k.data.get("ck3_arch_manual", out archManual, false);
                if (archManual)
                {
                    int manualArch;
                    k.data.get("ck3_arch_style", out manualArch, -1);
                    if (manualArch >= 0 && manualArch < ArchStyleCount) return manualArch;
                }
            }
            Culture cult = k.getCulture();
            if (cult != null && cult.data != null)
            {
                return CK3DynastySystem.NamingStyleToArchStyle(CK3DynastySystem.GetOrAssignCultureNamingStyle(cult, null));
            }
            KingdomInstitution info = GetInfo(k);
            if (info != null && info.ArchStyle >= 0 && info.ArchStyle < ArchStyleCount) return info.ArchStyle;
            if (k.data != null)
            {
                int saved;
                k.data.get("ck3_arch_style", out saved, -1);
                if (saved >= 0 && saved < ArchStyleCount) return saved;
            }
            return ComputeDefaultArchStyle(k, info);
        }

        public static int ComputeDefaultArchStyle(Kingdom k, KingdomInstitution info)
        {
            if (k == null) return ArchEastAsia;
            Culture cult = k.getCulture();
            if (cult != null && cult.data != null)
            {
                return CK3DynastySystem.NamingStyleToArchStyle(CK3DynastySystem.GetOrAssignCultureNamingStyle(cult, null));
            }
            // A newly founded realm may acquire a building style before its
            // first culture. Keep geographic preferences within the same pool.
            int preferred = PreferredArchStyle(k, info);
            string species = k.data?.original_actor_asset;
            if (!CK3CultureBinding.HumanLine(species)) return preferred;
            int style = CK3DynastySystem.ArchStyleToNamingStyle(preferred);
            k.data.get(CK3DynastySystem.BookmarkStyleKey, out int bookmark, -1);
            if (CK3CultureBinding.Allows(species, bookmark)) style = bookmark;
            return CK3DynastySystem.NamingStyleToArchStyle(
                CK3CultureBinding.ForFounder(species, style, HashGovSeed(k.id, 0L)));
        }

        private static int PreferredArchStyle(Kingdom k, KingdomInstitution info)
        {
            int gov = info != null ? info.Gov : -1;
            if (gov == GovNomad) return ArchSteppe;

            City cap = k.capital;
            WorldTile ct = cap != null ? cap.getTile() : null;
            TileTypeBase tt = ct != null ? ct.Type : null;
            if (tt != null)
            {
                string tid = tt.id ?? string.Empty;
                if (tt.sand || tid.IndexOf("desert", StringComparison.Ordinal) >= 0) return ArchMENA;
                if (tid.IndexOf("savanna", StringComparison.Ordinal) >= 0) return ArchIndian;
                if (tid.IndexOf("jungle", StringComparison.Ordinal) >= 0) return ArchSEAsia;
            }

            return (int)(HashGovSeed(k.id, 0L) % (uint)ArchStyleCount);
        }

        public static void GodSetArchStyle(Kingdom k, int archStyle)
        {
            if (k == null || k.data == null) return;
            archStyle = Mathf.Clamp(archStyle, 0, ArchStyleCount - 1);
            k.data.set("ck3_arch_style", archStyle);
            k.data.set("ck3_arch_manual", true);
            KingdomInstitution info = GetInfo(k);
            if (info != null) info.ArchStyle = archStyle;
            StateVersion++;
            if (CK3Props3DRenderer.Instance != null) CK3Props3DRenderer.Instance.MarkAllChunksForRebuild();
        }

        public static void NotifyExternalStateChanged()
        {
            _slowTickDirty = true;
            StateVersion++;
            if (PaperMapRenderer.Instance != null) PaperMapRenderer.Instance.ForcePoliticalRefresh();
            if (CK3MapNameRenderer.Instance != null) CK3MapNameRenderer.Instance.MarkInstitutionsDirty();
        }

        /// <summary>
        /// Directly loads an official pre-baked CK3 historical de jure layout (called by CK3WorldMapLoader)
        /// and immediately persists it into map_stats.custom_data so it survives .wbox save/load!
        /// </summary>
        public static void LoadHistoricalDeJure(
            int zonesX, int zonesY, ushort[] zoneDuchy,
            List<DeJureTitle> duchies, List<DeJureTitle> kingdoms, List<DeJureTitle> empires)
        {
            if (zoneDuchy == null || duchies == null || duchies.Count == 0) return;
            _zw = zonesX;
            _zh = zonesY;
            _zoneDuchy = zoneDuchy;
            Duchies.Clear(); Duchies.AddRange(duchies);
            Kingdoms.Clear(); Kingdoms.AddRange(kingdoms);
            Empires.Clear(); Empires.AddRange(empires);
            Hegemonies.Clear(); Hegemonies.AddRange(CK3DeJureGenerator.BuildHegemoniesFromEmpires(Empires));
            Counties.Clear();
            Marquessates.Clear();
            List<DeJureTitle> histMarqs, histCounties;
            CK3DeJureGenerator.BuildMarquessatesAndCountiesFromDuchies(World.world != null ? World.world.zone_calculator : null, _zw, _zh, _zoneDuchy, Duchies, out histMarqs, out _zoneMarquessate, out histCounties, out _zoneCounty);
            Marquessates.AddRange(histMarqs);
            Counties.AddRange(histCounties);
            Infos.Clear();
            _lastYear = Date.getCurrentYear();
            _slowTickDirty = true;
            _hasCompletedInitialSlowTick = false;
            _lastNamingCityCount = -1;
            _lastNamingYear = -1;
            _pendingYearlyStage = 0;
            _pendingYearlyDelta = 0;
            _hasWorldInit = true;
            _ready = true;
            RefreshDisplayNames();
            FlushToMapStats();
            StateVersion++;
        }

        public static bool IsBureaucraticGov(int gov)
        {
            return gov == GovAdministrative || gov == GovCelestial;
        }

        public static bool IsFeudalLikeGov(int gov)
        {
            return gov == GovFeudal || gov == GovClan;
        }

        /// <summary>
        /// Single source of truth for a realm's City / Domain Limit:
        /// Uses WorldBox's native Kingdom.getMaxCities() (species base + live King Stewardship/traits),
        /// which our Harmony Postfix enriches with CK3 Crown Authority, Government & Title Tier bonuses!
        /// </summary>
        public static int GetDomainLimit(Kingdom k, KingdomInstitution info = null)
        {
            if (k != null && k.isAlive()) return Math.Max(1, k.getMaxCities());
            if (info == null) return 3;
            return Math.Max(1, 2 + info.CrownAuth + (IsBureaucraticGov(info.Gov) ? 2 : 0));
        }

        public static int GetDomainLimit(KingdomInstitution info)
        {
            if (info == null) return 3;
            if (World.world != null && World.world.kingdoms != null && info.Id > 0L)
            {
                Kingdom k = World.world.kingdoms.get(info.Id);
                if (k != null && k.isAlive()) return Math.Max(1, k.getMaxCities());
            }
            return Math.Max(1, 2 + info.CrownAuth + (IsBureaucraticGov(info.Gov) ? 2 : 0));
        }

        /// <summary>
        /// Refreshes the cached O(1) City Cap bonus on KingdomInstitution (called in SlowTick &amp; on gov/crown-auth/council-seat changes).
        /// </summary>
        public static void RefreshCityCapBonus(Kingdom k, KingdomInstitution info = null)
        {
            if (k == null) return;
            if (info == null && !Infos.TryGetValue(k.id, out info)) return;
            if (info == null || info.Tier < 0)
            {
                if (info != null) info.CachedCityCapBonus = 0;
                return;
            }
            int bonus = 3 + info.CrownAuth; // +3 base county cap (each city is capped to 24-zone county) + CrownAuth 0..3
            if (IsBureaucraticGov(info.Gov)) bonus += 2; // Admin/Celestial hold more direct provinces
            else if (info.Gov == GovTribal || info.Gov == GovNomad) bonus -= 1;
            if (info.Tier >= TierMarquessate) bonus += 1;
            if (info.Tier >= TierKingdom) bonus += 1;
            if (info.Tier >= TierEmpire) bonus += 1;
            if (info.Tier >= TierHegemony) bonus += 2;
            if (CK3TributarySystem.HasCouncilSeat(k)) bonus += 1;
            if (info.SuccLaw == SuccImperialAppointment || info.SuccLaw == SuccFeudalElective) bonus += 1;
            bonus += CK3WanguoMetaSystem.GetCultureCityCapBonus(k);
            bonus += CK3GrandStrategyExtras.GetWonderCityCapBonus(k);
            info.CachedCityCapBonus = bonus;
        }

        /// <summary>
        /// Pure O(1) cached bonus added onto WorldBox's native Kingdom.getMaxCities() via Harmony Postfix.
        /// Keeps LoyaltyLibrary, KingdomStatsElement, SelectedKingdom, TooltipLibrary &amp; Rebellion 100% synced with zero per-frame work!
        /// </summary>
        public static int GetCK3CityCapBonus(Kingdom k)
        {
            if (k == null || !_ready) return 0;
            KingdomInstitution info;
            if (!Infos.TryGetValue(k.id, out info) || info == null || info.Tier < 0) return 0;
            return info.CachedCityCapBonus;
        }

        public static int DefaultSuccLawForGov(int gov, int crownAuth)
        {
            switch (gov)
            {
                case GovTribal: return SuccTribalElective;
                case GovNomad: return SuccKurultai;
                case GovClan: return SuccClanMerit;
                case GovRepublic: return SuccRepublicanElective;
                case GovAdministrative:
                case GovCelestial: return SuccImperialAppointment;
                case GovFeudal:
                default: return crownAuth >= 2 ? SuccPrimogeniture : SuccPartition;
            }
        }

        // City-level M2 custom_data accessors (.wbox persisted automatically!)
        public static int GetCityProvType(City c)
        {
            if (c == null || c.data == null) return ProvStandard;
            int v;
            c.data.get("ck3_prov_type", out v, -1);
            if (v >= 0 && v < ProvTypeCount) return v;
            return c.isCapitalCity() ? ProvMetropolitan : ProvStandard;
        }

        public static int GetCityFiefMode(City c)
        {
            if (c == null || c.data == null) return FiefDomain;
            int v;
            c.data.get("ck3_fief_mode", out v, -1);
            if (v >= 0 && v <= FiefAdminProvince) return v;
            if (c.isCapitalCity()) return FiefDomain;
            KingdomInstitution info = GetInfo(c.kingdom);
            if (info != null && IsBureaucraticGov(info.Gov)) return FiefAdminProvince;
            if (info != null && IsFeudalLikeGov(info.Gov)) return FiefFeudalVassal;
            return FiefDomain;
        }

        public static long GetCityVassalClanId(City c)
        {
            if (c == null || c.data == null) return -1L;
            long id;
            c.data.get("ck3_vassal_clan_id", out id, -1L);
            return id;
        }

        public static long GetCityLastGovClanId(City c)
        {
            if (c == null || c.data == null) return -1L;
            long id;
            c.data.get("ck3_last_gov_clan_id", out id, -1L);
            return id;
        }

        public static void SetCityLastGovClanId(City c, long clanId)
        {
            if (c == null || c.data == null) return;
            c.data.set("ck3_last_gov_clan_id", clanId);
        }

        /// <summary>Composes a clean stylistic title name with zero duplicated suffixes (display layer only; never touches NanoObject.name).</summary>
        public static string ComposeTitle(string baseName, int tier)
        {
            if (string.IsNullOrEmpty(baseName)) return string.Empty;
            if (tier < 0) tier = 0;
            if (tier > 5) tier = 5;

            string stem = StripTitleSuffix(baseName);
            if (string.IsNullOrEmpty(stem)) stem = baseName.Trim();

            if (ContainsCjk(stem) || UseHanzi)
            {
                return stem + TierZh[tier];
            }

            string lower = stem.ToLowerInvariant();
            for (int i = 0; i < LatinWords.Length; i++)
            {
                if (lower.IndexOf(LatinWords[i], StringComparison.Ordinal) >= 0) return stem;
            }
            return TierEn[tier] + " of " + stem;
        }

        private static void RefreshDisplayNames()
        {
            _lastLang = UseHanzi ? "zh" : "en";
            for (int i = 0; i < Counties.Count; i++) Counties[i].Display = DisplayFor(Counties[i], TierCounty);
            for (int i = 0; i < Marquessates.Count; i++) Marquessates[i].Display = DisplayFor(Marquessates[i], TierMarquessate);
            for (int i = 0; i < Duchies.Count; i++) Duchies[i].Display = DisplayFor(Duchies[i], TierDuchy);
            for (int i = 0; i < Kingdoms.Count; i++) Kingdoms[i].Display = DisplayFor(Kingdoms[i], TierKingdom);
            for (int i = 0; i < Empires.Count; i++) Empires[i].Display = DisplayFor(Empires[i], TierEmpire);
            for (int i = 0; i < Hegemonies.Count; i++) Hegemonies[i].Display = DisplayFor(Hegemonies[i], TierHegemony);
            foreach (KeyValuePair<long, KingdomInstitution> kv in Infos)
            {
                KingdomInstitution inf = kv.Value;
                if (inf.PrimaryTitleTier >= TierCounty && inf.PrimaryTitleIdx >= 0)
                {
                    DeJureTitle pt = GetDeJureTitle(inf.PrimaryTitleTier, inf.PrimaryTitleIdx);
                    inf.PrimaryTitleDisplay = (pt != null && pt.Named && !string.IsNullOrEmpty(pt.Display)) ? pt.Display : string.Empty;
                }
                else
                {
                    inf.PrimaryTitleDisplay = string.Empty;
                }
                string baseNm = !string.IsNullOrEmpty(inf.PrimaryTitleDisplay) ? inf.PrimaryTitleDisplay : inf.Name;
                inf.MapLabel = baseNm + " · " + GovLabel(inf.Gov);
            }
        }

        private static string DisplayFor(DeJureTitle t, int tier)
        {
            if (t == null || !t.Named || string.IsNullOrEmpty(t.Name)) return string.Empty;
            return ComposeTitle(t.Name, tier);
        }

        public static string WildernessLabel()
        {
            return L("未开化荒野", "Wilderness");
        }

        // =====================================================================
        // Lookups
        // =====================================================================

        private static int ZoneIndex(TileZone z)
        {
            if (z == null || z.x < 0 || z.y < 0 || z.x >= _zw || z.y >= _zh) return -1;
            return z.y * _zw + z.x;
        }

        public static int CountyIndexOfZone(TileZone z)
        {
            if (!_ready || _zoneCounty == null) return -1;
            int idx = ZoneIndex(z);
            if (idx < 0 || idx >= _zoneCounty.Length) return -1;
            return _zoneCounty[idx] - 1;
        }

        public static int MarquessateIndexOfZone(TileZone z)
        {
            if (!_ready || _zoneMarquessate == null) return -1;
            int idx = ZoneIndex(z);
            if (idx < 0 || idx >= _zoneMarquessate.Length) return -1;
            return _zoneMarquessate[idx] - 1;
        }

        public static int DuchyIndexOfZone(TileZone z)
        {
            if (!_ready || _zoneDuchy == null) return -1;
            int idx = ZoneIndex(z);
            if (idx < 0) return -1;
            return _zoneDuchy[idx] - 1;
        }

        public static DeJureTitle GetDeJureCounty(int idx) { return (idx >= 0 && idx < Counties.Count) ? Counties[idx] : null; }
        public static DeJureTitle GetDeJureMarquessate(int idx) { return (idx >= 0 && idx < Marquessates.Count) ? Marquessates[idx] : null; }
        public static DeJureTitle GetDuchy(int idx) { return (idx >= 0 && idx < Duchies.Count) ? Duchies[idx] : null; }
        public static DeJureTitle GetDeJureKingdom(int idx) { return (idx >= 0 && idx < Kingdoms.Count) ? Kingdoms[idx] : null; }
        public static DeJureTitle GetDeJureEmpire(int idx) { return (idx >= 0 && idx < Empires.Count) ? Empires[idx] : null; }
        public static DeJureTitle GetDeJureHegemony(int idx) { return (idx >= 0 && idx < Hegemonies.Count) ? Hegemonies[idx] : null; }

        public static bool IsCityInEmergentMarquessate(City c, out DeJureTitle marq)
        {
            marq = null;
            if (!_ready || c == null || !c.isAlive()) return false;
            WorldTile t = c.getTile();
            TileZone z = (t != null && t.zone != null) ? t.zone : ((c.zones != null && c.zones.Count > 0) ? c.zones[0] : null);
            int mi = MarquessateIndexOfZone(z);
            marq = GetDeJureMarquessate(mi);
            return marq != null && marq.IsEmergentReady;
        }

        public static bool IsDeJureMapMode(CustomMapMode m)
        {
            return m == CustomMapMode.DeJureCounty || m == CustomMapMode.DeJureMarquessate
                || m == CustomMapMode.DeJureDuchy
                || m == CustomMapMode.DeJureKingdom || m == CustomMapMode.DeJureEmpire
                || m == CustomMapMode.DeJureHegemony;
        }

        public static int KeyTypeForTier(int tier)
        {
            if (tier == TierCounty) return KeyTypeCounty;
            if (tier == TierMarquessate) return KeyTypeMarquessate;
            if (tier == TierDuchy) return KeyTypeDuchy;
            if (tier == TierKingdom) return KeyTypeKingdom;
            if (tier == TierEmpire) return KeyTypeEmpire;
            if (tier == TierHegemony) return KeyTypeHegemony;
            return 0;
        }

        public static CustomMapMode MapModeForTier(int tier)
        {
            if (tier == TierCounty) return CustomMapMode.DeJureCounty;
            if (tier == TierMarquessate) return CustomMapMode.DeJureMarquessate;
            if (tier == TierDuchy) return CustomMapMode.DeJureDuchy;
            if (tier == TierKingdom) return CustomMapMode.DeJureKingdom;
            if (tier == TierEmpire) return CustomMapMode.DeJureEmpire;
            if (tier == TierHegemony) return CustomMapMode.DeJureHegemony;
            return CustomMapMode.None;
        }

        public static int GetDeJureTitleCount(int tier)
        {
            if (tier == TierCounty) return Counties.Count;
            if (tier == TierMarquessate) return Marquessates.Count;
            if (tier == TierDuchy) return Duchies.Count;
            if (tier == TierKingdom) return Kingdoms.Count;
            if (tier == TierEmpire) return Empires.Count;
            if (tier == TierHegemony) return Hegemonies.Count;
            return 0;
        }

        public static bool ForceSyncRealmNameToPrimary(Kingdom k, out string msg)
        {
            msg = string.Empty;
            if (k == null || !k.isAlive()) return false;
            KingdomInstitution info = GetInfo(k);
            if (info == null) return false;
            int pTier, pIdx;
            if (TryResolveBestPrimaryForRealm(k, out pTier, out pIdx))
            {
                DeJureTitle pt = GetDeJureTitle(pTier, pIdx);
                if (pt != null && pt.Named && !pt.Destroyed)
                {
                    if (pt.HolderId != k.id && pTier == TierCounty)
                    {
                        pt.HolderId = k.id;
                        pt.HolderName = pt.Display;
                    }
                    ApplyPrimaryTitleInternal(k, info, pTier, pIdx, pt);
                    StateVersion++;
                    FlushToMapStats();
                    if (CK3MapNameRenderer.Instance != null) CK3MapNameRenderer.Instance.MarkInstitutionsDirty();
                    if (PaperMapRenderer.Instance != null) PaperMapRenderer.Instance.ForcePoliticalRefresh();
                    msg = L(string.Format("✓ 国名已同步为主头衔：{0}", pt.Display), string.Format("Synced realm name to {0}", pt.Display));
                    return true;
                }
            }
            msg = L("未找到可用的法理主头衔", "No valid De Jure title found.");
            return false;
        }

        private static bool TryResolveBestPrimaryForRealm(Kingdom k, out int bestTier, out int bestIdx)
        {
            bestTier = -1;
            bestIdx = -1;
            if (k == null || !_ready) return false;

            // 1. Prefer highest held De Jure title (Hegemony -> Empire -> Kingdom -> Duchy -> Marquessate -> County)
            int[] tiers = { TierHegemony, TierEmpire, TierKingdom, TierDuchy, TierMarquessate, TierCounty };
            for (int ti = 0; ti < tiers.Length; ti++)
            {
                int tr = tiers[ti];
                int cnt = GetDeJureTitleCount(tr);
                for (int i = 0; i < cnt; i++)
                {
                    DeJureTitle t = GetDeJureTitle(tr, i);
                    if (t != null && t.Named && !t.Destroyed && t.HolderId == k.id)
                    {
                        bestTier = tr;
                        bestIdx = i;
                        return true;
                    }
                }
            }

            // 2. Fallback: capital city's De Jure County! (Ensures 1-city realms like Pomerania get the RIGHT name!)
            City cap = k.capital;
            if (cap == null && k.cities != null && k.cities.Count > 0) cap = k.cities[0];
            if (cap != null && cap.isAlive() && cap.zones != null && cap.zones.Count > 0)
            {
                int cIdx = CountyIndexOfZone(cap.zones[0]);
                DeJureTitle ct = GetDeJureCounty(cIdx);
                if (ct != null && ct.Named && !ct.Destroyed)
                {
                    bestTier = TierCounty;
                    bestIdx = cIdx;
                    return true;
                }
            }
            return false;
        }

        public static DeJureTitle GetDeJureTitle(int tier, int idx)
        {
            if (tier == TierCounty) return GetDeJureCounty(idx);
            if (tier == TierMarquessate) return GetDeJureMarquessate(idx);
            if (tier == TierDuchy) return GetDuchy(idx);
            if (tier == TierKingdom) return GetDeJureKingdom(idx);
            if (tier == TierEmpire) return GetDeJureEmpire(idx);
            if (tier == TierHegemony) return GetDeJureHegemony(idx);
            return null;
        }

        public static bool ResolveDeJureAtZone(TileZone z, CustomMapMode mode, out int tier, out int idx, out int keyType)
        {
            tier = -1; idx = -1; keyType = 0;
            if (!_ready || z == null || !IsDeJureMapMode(mode)) return false;

            if (mode == CustomMapMode.DeJureCounty)
            {
                int ci = CountyIndexOfZone(z);
                if (ci < 0 || ci >= Counties.Count) return false;
                tier = TierCounty; idx = ci; keyType = KeyTypeCounty;
                return true;
            }
            if (mode == CustomMapMode.DeJureMarquessate)
            {
                int mi = MarquessateIndexOfZone(z);
                if (mi < 0 || mi >= Marquessates.Count) return false;
                tier = TierMarquessate; idx = mi; keyType = KeyTypeMarquessate;
                return true;
            }
            int di = DuchyIndexOfZone(z);
            if (di < 0 || di >= Duchies.Count) return false;
            if (mode == CustomMapMode.DeJureDuchy) { tier = TierDuchy; idx = di; keyType = KeyTypeDuchy; return true; }

            int ki = Duchies[di].Parent;
            if (ki < 0 || ki >= Kingdoms.Count) return false;
            if (mode == CustomMapMode.DeJureKingdom) { tier = TierKingdom; idx = ki; keyType = KeyTypeKingdom; return true; }

            int ei = Kingdoms[ki].Parent;
            if (ei < 0 || ei >= Empires.Count) return false;
            if (mode == CustomMapMode.DeJureEmpire) { tier = TierEmpire; idx = ei; keyType = KeyTypeEmpire; return true; }

            int hi = Empires[ei].Parent;
            if (hi < 0 || hi >= Hegemonies.Count) return false;
            tier = TierHegemony; idx = hi; keyType = KeyTypeHegemony;
            return true;
        }

        public static List<int> GetChildDeJureIndices(int tier, int idx)
        {
            List<int> res = new List<int>(8);
            if (!_ready || idx < 0) return res;
            List<DeJureTitle> children = tier == TierMarquessate ? Counties
                : (tier == TierDuchy ? Marquessates
                : (tier == TierKingdom ? Duchies
                : (tier == TierEmpire ? Kingdoms
                : (tier == TierHegemony ? Empires : null))));
            if (children == null) return res;
            for (int i = 0; i < children.Count; i++)
            {
                if (children[i].Parent == idx) res.Add(i);
            }
            return res;
        }

        public static List<City> GetCitiesInDeJureTitle(int tier, int idx)
        {
            List<City> res = new List<City>(8);
            if (!_ready || idx < 0 || World.world == null || World.world.cities == null || World.world.cities.list == null) return res;
            List<City> all = World.world.cities.list;
            for (int i = 0; i < all.Count; i++)
            {
                City c = all[i];
                if (c == null || !c.isAlive()) continue;
                WorldTile t = c.getTile();
                if (t == null || t.zone == null) continue;
                int matchedIdx = -1;
                if (tier == TierCounty) matchedIdx = CountyIndexOfZone(t.zone);
                else if (tier == TierMarquessate) matchedIdx = MarquessateIndexOfZone(t.zone);
                else
                {
                    int di, ki, ei, hi;
                    GetCityDeJure(c, out di, out ki, out ei, out hi);
                    if (tier == TierDuchy) matchedIdx = di;
                    else if (tier == TierKingdom) matchedIdx = ki;
                    else if (tier == TierEmpire) matchedIdx = ei;
                    else if (tier == TierHegemony) matchedIdx = hi;
                }
                if (matchedIdx == idx) res.Add(c);
            }
            return res;
        }

        public static bool RenameDeJureTitle(int tier, int idx, string newName)
        {
            DeJureTitle t = GetDeJureTitle(tier, idx);
            if (t == null || string.IsNullOrWhiteSpace(newName)) return false;
            string clean = SanitizeName(newName);
            if (string.IsNullOrEmpty(clean)) return false;
            t.Name = StripTitleSuffix(clean);
            if (string.IsNullOrEmpty(t.Name)) t.Name = clean;
            t.Named = true;
            t.Display = DisplayFor(t, tier);
            // If this title is a County, immediately sync its primary City's name to match the County!
            if (tier == TierCounty)
            {
                City capC = GetDeJureCapitalCity(TierCounty, idx);
                if (capC != null && capC.isAlive() && !string.IsNullOrEmpty(t.Name) && !string.Equals(capC.name, t.Name, StringComparison.Ordinal))
                {
                    capC.setName(t.Name, pTrack: false);
                }
            }

            // If this title is currently the holder's Primary Title, sync Kingdom.data.name immediately too!
            if (t.HolderId != 0L && World.world != null && World.world.kingdoms != null)
            {
                Kingdom hk = World.world.kingdoms.get(t.HolderId);
                if (hk != null && hk.isAlive() && IsPrimaryTitle(hk, tier, idx))
                {
                    hk.setName(t.Display, pTrack: true);
                    KingdomInstitution hi = GetInfo(hk);
                    if (hi != null) { hi.PrimaryTitleDisplay = t.Display; hi.Name = t.Display; hi.MapLabel = t.Display + " · " + GovLabel(hi.Gov); }
                    t.HolderName = t.Display;
                }
            }
            StateVersion++;
            FlushToMapStats();
            if (CK3MapNameRenderer.Instance != null) CK3MapNameRenderer.Instance.MarkInstitutionsDirty();
            return true;
        }

        public static Vector3 GetTitleWorldCenter(int tier, int idx)
        {
            DeJureTitle t = GetDeJureTitle(tier, idx);
            if (t == null) return Vector3.zero;
            return new Vector3((t.Cx + 0.5f) * 8.0f, (t.Cy + 0.5f) * 8.0f, 0f);
        }

        private static void AppendTitleStateLines(StringBuilder sb, int tier, List<DeJureTitle> list)
        {
            for (int i = 0; i < list.Count; i++)
            {
                DeJureTitle t = list[i];
                if (!t.ExplicitHolder && !t.Destroyed) continue;
                int flags = (t.ExplicitHolder ? 1 : 0) | (t.Destroyed ? 2 : 0);
                sb.Append("TX|").Append(tier).Append('|').Append(i).Append('|').Append(t.HolderId)
                  .Append('|').Append(t.HoldYears).Append('|').Append(flags).Append('\n');
            }
        }

        private static void RestoreTitleStateLines(List<string[]> rows, bool hasMarqData = true)
        {
            if (rows == null || rows.Count == 0) return;
            for (int i = 0; i < rows.Count; i++)
            {
                string[] p = rows[i];
                int tier, idx, yrs, flags;
                long hid;
                if (!int.TryParse(p[1], out tier) || !int.TryParse(p[2], out idx) ||
                    !long.TryParse(p[3], out hid) || !int.TryParse(p[4], out yrs) || !int.TryParse(p[5], out flags)) continue;
                if (!hasMarqData && tier == TierMarquessate) tier = TierCounty;
                DeJureTitle t = GetDeJureTitle(tier, idx);
                if (t == null) continue;
                t.ExplicitHolder = (flags & 1) != 0;
                t.Destroyed = (flags & 2) != 0;
                if (t.Destroyed) { t.HolderId = 0L; t.HoldYears = 0; }
                else if (t.ExplicitHolder) { t.HolderId = hid; t.HoldYears = yrs; }
            }
        }

        // =====================================================================
        // CK3 NTitle Actions: Primary Title Switch, Create, Usurp, Destroy,
        // De Jure Capital Move, Claimants (aligned with CK3 00_defines & window_title.gui)
        // =====================================================================

        // Mirrors NTitle.CREATE_TITLE_LEGITIMACY_GAIN / DESTROY_TITLE_LEGITIMACY_LOSS scaled to 0..100 Mandate
        private static readonly int[] CreateMandateGainByTier = { 2, 5, 8, 14, 20, 28 };
        private static readonly int[] DestroyMandateLossByTier = { 2, 5, 8, 14, 20, 25 };

        public static string GetRealmEffectiveTitleDisplay(Kingdom k)
        {
            if (k == null) return string.Empty;
            KingdomInstitution info = GetInfo(k);
            if (info != null && !string.IsNullOrEmpty(info.PrimaryTitleDisplay))
                return info.PrimaryTitleDisplay;
            if (info != null && info.Tier >= 0)
                return ComposeTitle(k.name, info.Tier);
            return k.name ?? string.Empty;
        }

        public static bool IsPrimaryTitle(Kingdom k, int tier, int idx)
        {
            if (k == null) return false;
            KingdomInstitution info = GetInfo(k);
            return info != null && info.PrimaryTitleTier == tier && info.PrimaryTitleIdx == idx;
        }

        /// <summary>Collects a realm's own ID plus all recursive sworn vassal IDs underneath it.</summary>
        private static HashSet<long> CollectRealmAndVassalIds(long rootKid)
        {
            HashSet<long> set = new HashSet<long>();
            if (rootKid <= 0L) return set;
            set.Add(rootKid);
            if (World.world == null || World.world.kingdoms == null || World.world.kingdoms.list == null) return set;
            Kingdom rootK = World.world.kingdoms.get(rootKid);
            if (rootK == null || !rootK.isAlive()) return set;
            List<Kingdom> all = World.world.kingdoms.list;
            for (int i = 0; i < all.Count; i++)
            {
                Kingdom k = all[i];
                if (k == null || !k.isAlive() || k.id == rootKid) continue;
                if (CK3TributarySystem.IsInRealmOf(k, rootK)) set.Add(k.id);
            }
            return set;
        }

        private static void CreditRealmChain(Dictionary<long, int> map, int parentIdx, long holderId)
        {
            if (parentIdx < 0 || holderId <= 0L) return;
            CreditScratch.Clear();
            long curId = holderId;
            for (int depth = 0; depth < 8 && curId > 0L; depth++)
            {
                if (!CreditScratch.Add(curId)) break;
                long key = ((long)parentIdx << 40) | (curId & IdMask);
                int cnt;
                map.TryGetValue(key, out cnt);
                map[key] = cnt + 1;
                if (World.world == null || World.world.kingdoms == null) break;
                Kingdom curK = World.world.kingdoms.get(curId);
                Kingdom liege = curK != null ? CK3TributarySystem.GetHegemon(curK) : null;
                if (liege == null || !liege.isAlive() || liege.id == curId) break;
                curId = liege.id;
            }
        }

        /// <summary>Locks all currently held Kingdom/Empire/Hegemony &amp; Primary titles as ExplicitHolder before enfeoffing vassals!</summary>
        public static void LockHeldHigherTitlesBeforeEnfeoff(Kingdom k)
        {
            if (k == null || !k.isAlive() || !_ready) return;
            long kid = k.id;
            int[] tiers = { TierHegemony, TierEmpire, TierKingdom, TierDuchy, TierMarquessate };
            for (int ti = 0; ti < tiers.Length; ti++)
            {
                int tr = tiers[ti];
                int cnt = GetDeJureTitleCount(tr);
                for (int i = 0; i < cnt; i++)
                {
                    DeJureTitle t = GetDeJureTitle(tr, i);
                    if (t != null && !t.Destroyed && t.HolderId == kid)
                    {
                        if (tr >= TierKingdom || IsPrimaryTitle(k, tr, i))
                        {
                            t.ExplicitHolder = true;
                        }
                    }
                }
            }
        }

        public static int GetKingdomControlInTitle(long kid, int tier, int idx, out int heldUnits, out int totalUnits)
        {
            heldUnits = 0; totalUnits = 0;
            if (!_ready || kid <= 0L || idx < 0) return 0;

            HashSet<long> realmIds = CollectRealmAndVassalIds(kid);

            if (tier == TierCounty)
            {
                DeJureTitle ct = GetDeJureCounty(idx);
                if (ct == null || ct.ZoneCount <= 0) return 0;
                totalUnits = ct.ZoneCount;
                foreach (long rid in realmIds)
                {
                    int add;
                    if (CountyKingdomZones.TryGetValue(((long)idx << 40) | (rid & IdMask), out add)) heldUnits += add;
                }
                return Mathf.Clamp(Mathf.RoundToInt(100f * heldUnits / totalUnits), 0, 100);
            }
            if (tier == TierMarquessate)
            {
                DeJureTitle mt = GetDeJureMarquessate(idx);
                if (mt == null || mt.ZoneCount <= 0) return 0;
                totalUnits = mt.ZoneCount;
                foreach (long rid in realmIds)
                {
                    int add;
                    if (MarquessateKingdomZones.TryGetValue(((long)idx << 40) | (rid & IdMask), out add)) heldUnits += add;
                }
                return Mathf.Clamp(Mathf.RoundToInt(100f * heldUnits / totalUnits), 0, 100);
            }
            if (tier == TierDuchy)
            {
                DeJureTitle dt = GetDuchy(idx);
                if (dt == null || dt.ZoneCount <= 0) return 0;
                totalUnits = dt.ZoneCount;
                foreach (long rid in realmIds)
                {
                    int add;
                    if (DuchyKingdomZones.TryGetValue(((long)idx << 40) | (rid & IdMask), out add)) heldUnits += add;
                }
                return Mathf.Clamp(Mathf.RoundToInt(100f * heldUnits / totalUnits), 0, 100);
            }

            // For Kingdom / Empire / Hegemony, measure real child-zone fraction controlled by self + ALL vassals!
            ZoneCalculator zc = World.world != null ? World.world.zone_calculator : null;
            if (zc == null || _zoneDuchy == null) return 0;
            for (int zy = 0; zy < _zh; zy++)
            {
                int row = zy * _zw;
                for (int zx = 0; zx < _zw; zx++)
                {
                    int di = _zoneDuchy[row + zx] - 1;
                    if (di < 0 || di >= Duchies.Count) continue;
                    int ki = Duchies[di].Parent;
                    if (tier == TierKingdom) { if (ki != idx) continue; }
                    else if (tier == TierEmpire)
                    {
                        if (ki < 0 || ki >= Kingdoms.Count || Kingdoms[ki].Parent != idx) continue;
                    }
                    else if (tier == TierHegemony)
                    {
                        if (ki < 0 || ki >= Kingdoms.Count) continue;
                        int ei = Kingdoms[ki].Parent;
                        if (ei < 0 || ei >= Empires.Count || Empires[ei].Parent != idx) continue;
                    }
                    totalUnits++;
                    TileZone z = zc.getZone(zx, zy);
                    if (z != null && z.city != null && z.city.kingdom != null && realmIds.Contains(z.city.kingdom.id))
                        heldUnits++;
                }
            }
            return totalUnits > 0 ? Mathf.Clamp(Mathf.RoundToInt(100f * heldUnits / totalUnits), 0, 100) : 0;
        }

        public static int CountHeldChildTitles(long kid, int parentTier, int parentIdx, out int totalChildren)
        {
            totalChildren = 0;
            int held = 0;
            if (!_ready || kid <= 0L || parentTier <= TierCounty) return 0;
            HashSet<long> realmIds = CollectRealmAndVassalIds(kid);
            int cTier = parentTier - 1;
            List<int> children = GetChildDeJureIndices(parentTier, parentIdx);
            totalChildren = children.Count;
            for (int i = 0; i < children.Count; i++)
            {
                DeJureTitle ct = GetDeJureTitle(cTier, children[i]);
                if (ct == null) continue;
                // Count as controlled if held directly OR by a vassal, OR if combined self+vassals control >= threshold of that child title!
                if (!ct.Destroyed && ct.HolderId != 0L && realmIds.Contains(ct.HolderId))
                {
                    held++;
                }
                else
                {
                    int hu, tu;
                    int subPct = GetKingdomControlInTitle(kid, cTier, children[i], out hu, out tu);
                    if (subPct >= (cTier <= TierDuchy ? 40 : 50)) held++;
                }
            }
            return held;
        }

        /// <summary>
        /// Keeps each De Jure County's primary living WorldBox City name strictly synced with the County stem!
        /// e.g. County "柏林郡" (Name="柏林") -> City name "柏林" (never mismatched random city names).
        /// </summary>
        private static void SyncAllCityNamesWithCounties()
        {
            if (!_ready || World.world == null || World.world.cities == null || World.world.cities.list == null || Counties.Count == 0)
                return;
            List<City> cities = World.world.cities.list;
            PrimaryByCountyScratch.Clear();
            for (int i = 0; i < cities.Count; i++)
            {
                City c = cities[i];
                if (c == null || !c.isAlive() || c.zones == null || c.zones.Count == 0) continue;
                WorldTile ct = c.getTile();
                TileZone z = (ct != null && ct.zone != null) ? ct.zone : c.zones[0];
                int cIdx = CountyIndexOfZone(z);
                if (cIdx < 0 || cIdx >= Counties.Count) continue;
                City prev;
                if (!PrimaryByCountyScratch.TryGetValue(cIdx, out prev) || c.getPopulationPeople() > prev.getPopulationPeople())
                {
                    PrimaryByCountyScratch[cIdx] = c;
                }
            }
            foreach (KeyValuePair<int, City> kv in PrimaryByCountyScratch)
            {
                DeJureTitle county = Counties[kv.Key];
                City c = kv.Value;
                if (county == null || !county.Named || string.IsNullOrEmpty(county.Name) || c == null || !c.isAlive()) continue;
                if (!string.Equals(c.name, county.Name, StringComparison.Ordinal))
                {
                    c.setName(county.Name, pTrack: false);
                }
            }
        }

        public static City GetDeJureCapitalCity(int tier, int idx)
        {
            List<City> cities = GetCitiesInDeJureTitle(tier, idx);
            City best = null;
            int bestScore = -1;
            for (int i = 0; i < cities.Count; i++)
            {
                City c = cities[i];
                if (c == null || !c.isAlive()) continue;
                int score = c.getPopulationPeople() + (c.isCapitalCity() ? 250 : 0);
                if (score > bestScore) { bestScore = score; best = c; }
            }
            return best;
        }

        public static bool MoveCapitalToDeJureCapital(Kingdom k, int tier, int idx, out string msg)
        {
            msg = string.Empty;
            if (k == null || !k.isAlive()) { msg = L("国家无效", "Invalid realm"); return false; }
            City cap = GetDeJureCapitalCity(tier, idx);
            if (cap == null || !cap.isAlive()) { msg = L("该法理内尚无城邑", "No city in title"); return false; }
            if (cap.kingdom != k) { msg = L("需本国实际拥有法理首都方可迁都", "Must own De Jure capital city"); return false; }
            if (k.capital == cap) { msg = L("已定都于此", "Already capital"); return false; }

            k.setCapital(cap);
            StateVersion++;
            msg = L("★ 已迁都至法理首都：" + cap.name, "★ Moved capital to " + cap.name);
            return true;
        }

        public static List<TitleClaimantInfo> GetTitleClaimants(int tier, int idx)
        {
            List<TitleClaimantInfo> res = new List<TitleClaimantInfo>(4);
            DeJureTitle t = GetDeJureTitle(tier, idx);
            if (t == null || World.world == null || World.world.kingdoms == null) return res;

            HashSet<long> added = new HashSet<long>();
            // 1. Strong historical claimants: any living realm that formerly held this title
            if (t.History != null)
            {
                for (int i = t.History.Count - 1; i >= 0; i--)
                {
                    long rid = t.History[i].RealmId;
                    if (rid == 0L || rid == t.HolderId || added.Contains(rid)) continue;
                    Kingdom rk = World.world.kingdoms.get(rid);
                    if (rk == null || !rk.isAlive() || !rk.isCiv() || rk.wild) continue;
                    int hu, tu;
                    int pct = GetKingdomControlInTitle(rid, tier, idx, out hu, out tu);
                    res.Add(new TitleClaimantInfo { RealmId = rid, RealmName = rk.name, ControlPercent = pct, IsStrongFormerHolder = true });
                    added.Add(rid);
                }
            }

            // 2. Active de jure claimants: any rival realm controlling >= 20% of the title's land
            List<Kingdom> list = World.world.kingdoms.list;
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    Kingdom rk = list[i];
                    if (rk == null || !rk.isAlive() || !rk.isCiv() || rk.wild || rk.id == t.HolderId || added.Contains(rk.id)) continue;
                    int hu, tu;
                    int pct = GetKingdomControlInTitle(rk.id, tier, idx, out hu, out tu);
                    if (pct >= 20)
                    {
                        res.Add(new TitleClaimantInfo { RealmId = rk.id, RealmName = rk.name, ControlPercent = pct, IsStrongFormerHolder = false });
                        added.Add(rk.id);
                    }
                }
            }
            res.Sort((a, b) =>
            {
                int sc = b.IsStrongFormerHolder.CompareTo(a.IsStrongFormerHolder);
                return sc != 0 ? sc : b.ControlPercent.CompareTo(a.ControlPercent);
            });
            return res;
        }

        public static void EvaluateTitleAction(
            Kingdom k, int tier, int idx,
            out bool canCreate, out bool canUsurp, out bool canMakePrimary, out bool canDestroy,
            out int myPct, out int myLowerHeld, out int needLower,
            out int rewardMandate, out int destroyCostMandate, out string statusMsg)
        {
            canCreate = false; canUsurp = false; canMakePrimary = false; canDestroy = false;
            myPct = 0; myLowerHeld = 0; needLower = 0;
            int ct = Mathf.Clamp(tier, 0, 5);
            rewardMandate = CreateMandateGainByTier[ct];
            destroyCostMandate = DestroyMandateLossByTier[ct];
            statusMsg = string.Empty;

            DeJureTitle t = GetDeJureTitle(tier, idx);
            if (t == null || k == null || !k.isAlive()) { statusMsg = L("无有效国家", "No valid realm"); return; }

            int heldU, totalU;
            myPct = GetKingdomControlInTitle(k.id, tier, idx, out heldU, out totalU);
            int totalLower;
            myLowerHeld = CountHeldChildTitles(k.id, tier, idx, out totalLower);
            int needPct = tier <= TierDuchy ? 40 : 50;
            needLower = tier >= TierKingdom ? Math.Min(2, Math.Max(1, totalLower)) : 0;
            bool lowerOk = (tier < TierKingdom) || (myLowerHeld >= needLower) || (totalLower > 0 && myLowerHeld * 2 >= totalLower) || (myPct >= 60);
            bool pctOk = (myPct >= needPct);

            KingdomInstitution info = GetInfo(k);
            bool isHolder = (t.HolderId == k.id && !t.Destroyed);
            bool isPrimary = isHolder && info != null && info.PrimaryTitleTier == tier && info.PrimaryTitleIdx == idx;

            if (isHolder)
            {
                if (isPrimary)
                {
                    statusMsg = L("此头衔已是本国主要头衔", "Already your Primary Title");
                }
                else
                {
                    int curHighest = GetHighestHeldTier(k.id, info != null ? info.Tier : 0);
                    if (tier >= curHighest || (info != null && info.PrimaryTitleTier < 0 && tier >= info.Tier))
                    {
                        canMakePrimary = true;
                    }
                    else
                    {
                        statusMsg = L("须为同级或更高位阶头衔方可设为主头衔 (CK3 规则)", "Must be equal or higher tier to make primary");
                    }
                    if (tier >= TierMarquessate) canDestroy = true;
                }
                return;
            }

            bool isVacant = (t.HolderId == 0L || t.Destroyed);
            if (isVacant)
            {
                if (tier == TierMarquessate && !t.IsEmergentReady)
                {
                    canCreate = false;
                    statusMsg = L(
                        string.Format("尚需建成法理内全部伯国 ({0}/{1})", t.BuiltChildCount, t.TotalChildCount),
                        string.Format("Must build all subordinate Counties ({0}/{1})", t.BuiltChildCount, t.TotalChildCount));
                }
                else
                {
                    canCreate = pctOk && lowerOk;
                    if (!pctOk) statusMsg = string.Format(L("法理实控不足 ({0}% / 需≥{1}%)", "Need >={1}% control ({0}%)"), myPct, needPct);
                    else if (!lowerOk) statusMsg = string.Format(L("下级法理持有不足 ({0} / 需≥{1})", "Need >={1} sub-titles ({0})"), myLowerHeld, needLower);
                }
            }
            else
            {
                Kingdom curH = World.world != null && World.world.kingdoms != null ? World.world.kingdoms.get(t.HolderId) : null;
                bool atWar = curH != null && curH.isAlive() && k.isEnemy(curH);
                canUsurp = pctOk && lowerOk && !atWar;
                if (atWar) statusMsg = L("与现任持有国交战中，暂无法篡夺", "Cannot usurp while at war with holder");
                else if (!pctOk) statusMsg = string.Format(L("篡夺需实控≥{1}% (当前 {0}%)", "Need >={1}% to usurp ({0}%)"), myPct, needPct);
                else if (!lowerOk) statusMsg = string.Format(L("下级法理持有不足 ({0} / 需≥{1})", "Need >={1} sub-titles ({0})"), myLowerHeld, needLower);
            }
        }

        private static int GetHighestHeldTier(long kid, int fallbackTier)
        {
            int best = -1;
            for (int tier = TierHegemony; tier >= TierCounty; tier--)
            {
                List<DeJureTitle> list = GetListForTier(tier);
                if (list == null) continue;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i].HolderId == kid && !list[i].Destroyed) { best = tier; break; }
                }
                if (best >= 0) break;
            }
            return best >= 0 ? best : fallbackTier;
        }

        private static List<DeJureTitle> GetListForTier(int tier)
        {
            if (tier == TierCounty) return Counties;
            if (tier == TierMarquessate) return Marquessates;
            if (tier == TierDuchy) return Duchies;
            if (tier == TierKingdom) return Kingdoms;
            if (tier == TierEmpire) return Empires;
            if (tier == TierHegemony) return Hegemonies;
            return null;
        }

        public static bool CreateDeJureTitle(Kingdom k, int tier, int idx, out string msg)
        {
            bool canCreate, canUsurp, canPrimary, canDestroy;
            int myPct, myLow, needLow, rewardM, lossM;
            string status;
            EvaluateTitleAction(k, tier, idx, out canCreate, out canUsurp, out canPrimary, out canDestroy,
                out myPct, out myLow, out needLow, out rewardM, out lossM, out status);
            if (!canCreate) { msg = string.IsNullOrEmpty(status) ? L("不满足创立条件", "Cannot create title") : status; return false; }

            DeJureTitle t = GetDeJureTitle(tier, idx);
            KingdomInstitution info = GetInfo(k);
            int yr = Date.getCurrentYear();
            string ruler = (k.hasKing() && k.king != null && !k.king.isRekt()) ? k.king.getName() : L("摄政议会", "Regency");

            t.Destroyed = false;
            t.ExplicitHolder = true;
            t.HolderId = k.id;
            t.HoldYears = 0;
            t.HolderSinceYear = yr;
            t.HolderName = k.name ?? string.Empty;
            t.HolderRulerName = ruler;
            PushHistoryEntry(t, yr, k.id, k.name, ruler, "创立头衔", "Created");

            if (info != null)
            {
                info.Mandate = Mathf.Clamp(info.Mandate + rewardM, 0, 100);
                if (k.data != null) k.data.set("ck3_mandate", info.Mandate);
                if (info.PrimaryTitleTier < tier || info.PrimaryTitleTier < 0)
                {
                    ApplyPrimaryTitleInternal(k, info, tier, idx, t);
                }
            }

            if (tier >= TierKingdom)
            {
                string mk = tier >= TierEmpire ? "称帝" : "立号";
                CK3KingdomArchive.RecordMilestone(k.id, mk,
                    string.Format("君主 {0} 正式创立【{1}】，威加海内！", ruler, t.Display));
            }

            StateVersion++;
            FlushToMapStats();
            if (CK3MapNameRenderer.Instance != null) CK3MapNameRenderer.Instance.MarkInstitutionsDirty();
            msg = L(string.Format("★ {0} 成功创立【{1}】！（天命 +{2}）", k.name, t.Display, rewardM),
                    string.Format("★ {0} created {1}! (+{2} Mandate)", k.name, t.Display, rewardM));
            return true;
        }

        public static bool UsurpDeJureTitle(Kingdom k, int tier, int idx, out string msg)
        {
            bool canCreate, canUsurp, canPrimary, canDestroy;
            int myPct, myLow, needLow, rewardM, lossM;
            string status;
            EvaluateTitleAction(k, tier, idx, out canCreate, out canUsurp, out canPrimary, out canDestroy,
                out myPct, out myLow, out needLow, out rewardM, out lossM, out status);
            if (!canUsurp) { msg = string.IsNullOrEmpty(status) ? L("不满足篡夺条件", "Cannot usurp title") : status; return false; }

            DeJureTitle t = GetDeJureTitle(tier, idx);
            long oldHolderId = t.HolderId;
            Kingdom oldK = (oldHolderId != 0L && World.world != null && World.world.kingdoms != null)
                ? World.world.kingdoms.get(oldHolderId) : null;
            if (oldK != null && oldK.isAlive())
            {
                KingdomInstitution oldInfo = GetInfo(oldK);
                if (oldInfo != null)
                {
                    oldInfo.Mandate = Mathf.Clamp(oldInfo.Mandate - 15, 0, 100);
                    if (oldK.data != null) oldK.data.set("ck3_mandate", oldInfo.Mandate);
                    if (oldInfo.PrimaryTitleTier == tier && oldInfo.PrimaryTitleIdx == idx)
                    {
                        oldInfo.PrimaryTitleTier = -1;
                        oldInfo.PrimaryTitleIdx = -1;
                        oldInfo.PrimaryTitleDisplay = string.Empty;
                        if (oldK.data != null) { oldK.data.set("ck3_primary_tier", -1); oldK.data.set("ck3_primary_idx", -1); }
                    }
                }
            }

            KingdomInstitution info = GetInfo(k);
            int yr = Date.getCurrentYear();
            string ruler = (k.hasKing() && k.king != null && !k.king.isRekt()) ? k.king.getName() : L("摄政议会", "Regency");
            t.Destroyed = false;
            t.ExplicitHolder = true;
            t.HolderId = k.id;
            t.HoldYears = 0;
            t.HolderSinceYear = yr;
            t.HolderName = k.name ?? string.Empty;
            t.HolderRulerName = ruler;
            PushHistoryEntry(t, yr, k.id, k.name, ruler, "篡夺头衔", "Usurped");

            if (info != null)
            {
                info.Mandate = Mathf.Clamp(info.Mandate + rewardM, 0, 100);
                if (k.data != null) k.data.set("ck3_mandate", info.Mandate);
                if (info.PrimaryTitleTier < tier || info.PrimaryTitleTier < 0)
                    ApplyPrimaryTitleInternal(k, info, tier, idx, t);
            }

            if (tier >= TierKingdom)
            {
                string mk = tier >= TierEmpire ? "称帝" : "立号";
                CK3KingdomArchive.RecordMilestone(k.id, mk,
                    string.Format("君主 {0} 强势篡夺【{1}】法理正统！", ruler, t.Display),
                    oldK != null ? oldK.id : -1L, oldK != null ? oldK.name : string.Empty);
            }

            StateVersion++;
            FlushToMapStats();
            if (CK3MapNameRenderer.Instance != null) CK3MapNameRenderer.Instance.MarkInstitutionsDirty();
            msg = L(string.Format("⚔ {0} 篡夺了【{1}】！（天命 +{2}，原主 -15）", k.name, t.Display, rewardM),
                    string.Format("⚔ {0} usurped {1}! (+{2} Mandate)", k.name, t.Display, rewardM));
            return true;
        }

        public static bool SetPrimaryTitle(Kingdom k, int tier, int idx, out string msg)
        {
            msg = string.Empty;
            DeJureTitle t = GetDeJureTitle(tier, idx);
            if (t == null || k == null || !k.isAlive()) { msg = L("头衔或国家无效", "Invalid title/realm"); return false; }
            if (t.HolderId != k.id || t.Destroyed) { msg = L("本国未持有此头衔", "Realm does not hold this title"); return false; }
            KingdomInstitution info = GetInfo(k);
            if (info == null) { msg = L("体制未就绪", "Not ready"); return false; }

            int highest = GetHighestHeldTier(k.id, info.Tier);
            if (tier < highest)
            {
                msg = L(string.Format("主头衔须与本国最高头衔同级或更高（当前最高：{0}）", TierLabel(highest)),
                        string.Format("Primary title must be at least {0} tier", TierLabel(highest)));
                return false;
            }

            ApplyPrimaryTitleInternal(k, info, tier, idx, t);
            StateVersion++;
            FlushToMapStats();
            if (CK3MapNameRenderer.Instance != null) CK3MapNameRenderer.Instance.MarkInstitutionsDirty();
            if (PaperMapRenderer.Instance != null) PaperMapRenderer.Instance.ForcePoliticalRefresh();
            msg = L(string.Format("★ {0} 已切换主要头衔为【{1}】！", k.name, t.Display),
                    string.Format("★ Switched Primary Title to {0}!", t.Display));
            return true;
        }

        private static void ApplyPrimaryTitleInternal(Kingdom k, KingdomInstitution info, int tier, int idx, DeJureTitle t)
        {
            info.PrimaryTitleTier = tier;
            info.PrimaryTitleIdx = idx;
            info.PrimaryTitleDisplay = (t != null && t.Named && !string.IsNullOrEmpty(t.Display)) ? t.Display : ComposeTitle(k.name, tier);
            if (tier > info.Tier) info.Tier = tier;
            if (!string.IsNullOrEmpty(info.PrimaryTitleDisplay) && !string.Equals(k.name, info.PrimaryTitleDisplay, StringComparison.Ordinal))
            {
                k.setName(info.PrimaryTitleDisplay, pTrack: true);
                info.Name = info.PrimaryTitleDisplay;
                if (t != null) t.HolderName = info.PrimaryTitleDisplay;
            }
            info.MapLabel = info.PrimaryTitleDisplay + " · " + GovLabel(info.Gov);
            if (k.data != null)
            {
                k.data.set("ck3_primary_tier", tier);
                k.data.set("ck3_primary_idx", idx);
                k.data.set("ck3_tier", info.Tier);
            }
            SyncCoreLineageFromPrimary(info);
            RefreshCityCapBonus(k, info);
        }

        private static void SyncCoreLineageFromPrimary(KingdomInstitution info)
        {
            if (info == null || info.PrimaryTitleTier < TierCounty || info.PrimaryTitleIdx < 0) return;
            if (info.PrimaryTitleTier == TierCounty)
            {
                DeJureTitle ct = GetDeJureCounty(info.PrimaryTitleIdx);
                DeJureTitle mt = ct != null ? GetDeJureMarquessate(ct.Parent) : null;
                DeJureTitle d = mt != null ? GetDuchy(mt.Parent) : null;
                if (d != null && d.Parent >= 0) info.CoreKingdom = d.Parent;
            }
            else if (info.PrimaryTitleTier == TierMarquessate)
            {
                DeJureTitle mt = GetDeJureMarquessate(info.PrimaryTitleIdx);
                DeJureTitle d = mt != null ? GetDuchy(mt.Parent) : null;
                if (d != null && d.Parent >= 0) info.CoreKingdom = d.Parent;
            }
            else if (info.PrimaryTitleTier == TierDuchy)
            {
                DeJureTitle d = GetDuchy(info.PrimaryTitleIdx);
                if (d != null && d.Parent >= 0) info.CoreKingdom = d.Parent;
            }
            else if (info.PrimaryTitleTier == TierKingdom)
            {
                info.CoreKingdom = info.PrimaryTitleIdx;
                DeJureTitle dk = GetDeJureKingdom(info.CoreKingdom);
                if (dk != null && dk.Parent >= 0) info.CoreEmpire = dk.Parent;
            }
            else if (info.PrimaryTitleTier == TierEmpire)
            {
                info.CoreEmpire = info.PrimaryTitleIdx;
                DeJureTitle de = GetDeJureEmpire(info.CoreEmpire);
                if (de != null && de.Parent >= 0) info.CoreHegemony = de.Parent;
            }
            else if (info.PrimaryTitleTier == TierHegemony)
            {
                info.CoreHegemony = info.PrimaryTitleIdx;
            }
        }

        public static bool DestroyDeJureTitle(Kingdom k, int tier, int idx, out string msg)
        {
            DeJureTitle t = GetDeJureTitle(tier, idx);
            if (t == null || k == null || !k.isAlive() || t.HolderId != k.id || t.Destroyed)
            {
                msg = L("无法销毁未持有的头衔", "Cannot destroy unheld title");
                return false;
            }
            KingdomInstitution info = GetInfo(k);
            if (info != null && info.PrimaryTitleTier == tier && info.PrimaryTitleIdx == idx)
            {
                msg = L("无法销毁当前主要头衔（请先切换其他主头衔）", "Cannot destroy your Primary Title");
                return false;
            }
            if (tier <= TierCounty)
            {
                msg = L("伯国头衔不可销毁 (CK3 规则)", "Counties cannot be destroyed");
                return false;
            }

            int loss = DestroyMandateLossByTier[Mathf.Clamp(tier, 0, 5)];
            int yr = Date.getCurrentYear();
            t.Destroyed = true;
            t.ExplicitHolder = false;
            t.HolderId = 0L;
            t.HoldYears = 0;
            t.HolderName = string.Empty;
            t.HolderRulerName = string.Empty;
            PushHistoryEntry(t, yr, 0L, L("头衔销毁", "Destroyed"), "-", "销毁头衔", "Destroyed");

            if (info != null)
            {
                info.Mandate = Mathf.Clamp(info.Mandate - loss, 0, 100);
                if (k.data != null) k.data.set("ck3_mandate", info.Mandate);
            }

            StateVersion++;
            FlushToMapStats();
            msg = L(string.Format("已销毁头衔【{0}】（天命 -{1}）", t.Display, loss),
                    string.Format("Destroyed {0} (-{1} Mandate)", t.Display, loss));
            return true;
        }

        public static List<TitleListItem> GetHeldTitlesForKingdom(Kingdom k)
        {
            List<TitleListItem> res = new List<TitleListItem>(12);
            if (!_ready || k == null || !k.isAlive()) return res;
            KingdomInstitution info = GetInfo(k);
            int highest = GetHighestHeldTier(k.id, info != null ? info.Tier : 0);

            for (int tier = TierHegemony; tier >= TierMarquessate; tier--)
            {
                List<DeJureTitle> list = GetListForTier(tier);
                if (list == null) continue;
                for (int i = 0; i < list.Count; i++)
                {
                    DeJureTitle t = list[i];
                    if (t.HolderId != k.id || t.Destroyed) continue;
                    bool isPri = info != null && info.PrimaryTitleTier == tier && info.PrimaryTitleIdx == i;
                    res.Add(new TitleListItem
                    {
                        Tier = tier,
                        Index = i,
                        Display = (t.Named && !string.IsNullOrEmpty(t.Display)) ? t.Display : (TierLabel(tier) + " #" + (i + 1)),
                        ControlPercent = t.ControlPercent,
                        IsPrimary = isPri,
                        CanMakePrimary = !isPri && tier >= highest,
                        CurrentHolderId = k.id,
                        CurrentHolderName = k.name
                    });
                }
            }
            return res;
        }

        public static List<TitleListItem> GetCreatableOrUsurpableTitlesForKingdom(Kingdom k)
        {
            List<TitleListItem> res = new List<TitleListItem>(8);
            if (!_ready || k == null || !k.isAlive()) return res;
            for (int tier = TierHegemony; tier >= TierMarquessate; tier--)
            {
                List<DeJureTitle> list = GetListForTier(tier);
                if (list == null) continue;
                for (int i = 0; i < list.Count; i++)
                {
                    DeJureTitle t = list[i];
                    if (t.HolderId == k.id && !t.Destroyed) continue;
                    bool canC, canU, canP, canD;
                    int pct, low, needLow, rM, lM;
                    string st;
                    EvaluateTitleAction(k, tier, i, out canC, out canU, out canP, out canD,
                        out pct, out low, out needLow, out rM, out lM, out st);
                    if (!canC && !canU) continue;
                    res.Add(new TitleListItem
                    {
                        Tier = tier,
                        Index = i,
                        Display = (t.Named && !string.IsNullOrEmpty(t.Display)) ? t.Display : (TierLabel(tier) + " #" + (i + 1)),
                        ControlPercent = pct,
                        CanCreate = canC,
                        CanUsurp = canU,
                        CurrentHolderId = t.HolderId,
                        CurrentHolderName = t.HolderName
                    });
                }
            }
            return res;
        }

        private static long ResolveEffectiveHolder(DeJureTitle t, long autoHolderId, int myUnitsOfCurrentHolder, bool stickyHigherTitle = false)
        {
            if (t.Destroyed) return 0L;
            if ((t.ExplicitHolder || stickyHigherTitle) && t.HolderId != 0L)
            {
                Kingdom hk = World.world != null && World.world.kingdoms != null ? World.world.kingdoms.get(t.HolderId) : null;
                if (hk != null && hk.isAlive() && (myUnitsOfCurrentHolder > 0 || (stickyHigherTitle && (hk.countCities() > 0 || CK3TributarySystem.CountTributaries(hk) > 0))))
                {
                    return t.HolderId;
                }
                t.ExplicitHolder = false;
            }
            return autoHolderId;
        }

        private static void AppendHistoryLines(StringBuilder sb, int tier, List<DeJureTitle> list)
        {
            for (int i = 0; i < list.Count; i++)
            {
                List<TitleHistoryEntry> hist = list[i].History;
                if (hist == null || hist.Count == 0) continue;
                int start = Math.Max(0, hist.Count - 12);
                for (int j = start; j < hist.Count; j++)
                {
                    TitleHistoryEntry e = hist[j];
                    sb.Append("TH|").Append(tier).Append('|').Append(i).Append('|').Append(e.Year).Append('|')
                      .Append(e.RealmId).Append('|').Append(SanitizeName(e.RealmName)).Append('|')
                      .Append(SanitizeName(e.RulerName)).Append('|').Append(SanitizeName(e.ReasonZh)).Append('\n');
                }
            }
        }

        private static void RestoreHistoryLines(List<string[]> rows, bool hasMarqData = true)
        {
            if (rows == null || rows.Count == 0) return;
            for (int i = 0; i < rows.Count; i++)
            {
                string[] p = rows[i];
                int tier, idx, yr;
                long rid;
                if (!int.TryParse(p[1], out tier) || !int.TryParse(p[2], out idx) || !int.TryParse(p[3], out yr) || !long.TryParse(p[4], out rid)) continue;
                if (!hasMarqData && tier == TierMarquessate) tier = TierCounty;
                DeJureTitle t = GetDeJureTitle(tier, idx);
                if (t == null) continue;
                t.History.Add(new TitleHistoryEntry
                {
                    Year = yr,
                    RealmId = rid,
                    RealmName = p[5],
                    RulerName = p[6],
                    ReasonZh = p[7],
                    ReasonEn = p[7]
                });
                t.HolderSinceYear = yr;
                if (rid != 0L)
                {
                    t.HolderName = p[5];
                    t.HolderRulerName = p[6];
                }
            }
        }

        private static void UpdateTitleHolderAndHistory(DeJureTitle title, long newHolderId, int controlPct, long topCtrlId, int year, string preferredRuler = null)
        {
            if (title == null) return;
            title.ControlPercent = Mathf.Clamp(controlPct, 0, 100);
            title.TopControllerId = topCtrlId;
            if (topCtrlId != 0L && World.world != null && World.world.kingdoms != null)
            {
                Kingdom tk = World.world.kingdoms.get(topCtrlId);
                title.TopControllerName = (tk != null && tk.isAlive()) ? tk.name : string.Empty;
            }
            else
            {
                title.TopControllerName = string.Empty;
            }

            string newRealmName = string.Empty;
            string newRulerName = preferredRuler ?? string.Empty;
            if (newHolderId != 0L && World.world != null && World.world.kingdoms != null)
            {
                Kingdom hk = World.world.kingdoms.get(newHolderId);
                if (hk != null && hk.isAlive())
                {
                    newRealmName = hk.name ?? string.Empty;
                    if (string.IsNullOrEmpty(newRulerName))
                    {
                        newRulerName = (hk.hasKing() && hk.king != null && !hk.king.isRekt()) ? hk.king.getName() : L("摄政议会", "Regency");
                    }
                }
            }

            bool holderChanged = (newHolderId != title.HolderId);
            bool initialSeed = (title.History.Count == 0 && newHolderId != 0L);
            bool rulerChanged = (!holderChanged && newHolderId != 0L && !string.IsNullOrEmpty(newRulerName)
                              && !string.IsNullOrEmpty(title.HolderRulerName)
                              && !string.Equals(newRulerName, title.HolderRulerName, StringComparison.Ordinal));

            if (holderChanged)
            {
                long prevId = title.HolderId;
                title.HolderId = newHolderId;
                title.HoldYears = 0;
                title.HolderSinceYear = year;
                title.HolderName = newRealmName;
                title.HolderRulerName = newRulerName;

                if (newHolderId != 0L)
                {
                    bool firstEver = title.History.Count == 0 && prevId == 0L;
                    PushHistoryEntry(title, year, newHolderId, newRealmName, newRulerName,
                        firstEver ? "肇基立号" : (prevId == 0L ? "重建法理" : "攻伐易主"),
                        firstEver ? "Founded" : (prevId == 0L ? "Restored" : "Conquered"));
                }
                else if (prevId != 0L)
                {
                    PushHistoryEntry(title, year, 0L, L("无人持有", "Vacant"), "-", "头衔空悬", "Vacated");
                }
            }
            else if (initialSeed)
            {
                title.HolderSinceYear = year;
                title.HolderName = newRealmName;
                title.HolderRulerName = newRulerName;
                PushHistoryEntry(title, year, newHolderId, newRealmName, newRulerName, "肇基立号", "Founded");
            }
            else if (rulerChanged)
            {
                title.HolderName = newRealmName;
                title.HolderRulerName = newRulerName;
                PushHistoryEntry(title, year, newHolderId, newRealmName, newRulerName, "君统承袭", "Inherited");
            }
            else if (newHolderId != 0L)
            {
                if (!string.IsNullOrEmpty(newRealmName)) title.HolderName = newRealmName;
                if (!string.IsNullOrEmpty(newRulerName)) title.HolderRulerName = newRulerName;
            }
        }

        private static void PushHistoryEntry(DeJureTitle title, int year, long realmId, string realmName, string rulerName, string reasonZh, string reasonEn)
        {
            if (title.History.Count > 0)
            {
                TitleHistoryEntry last = title.History[title.History.Count - 1];
                if (last.RealmId == realmId && string.Equals(last.RulerName, rulerName, StringComparison.Ordinal) && last.Year == year)
                    return;
            }
            title.History.Add(new TitleHistoryEntry
            {
                Year = year,
                RealmId = realmId,
                RealmName = realmName ?? string.Empty,
                RulerName = rulerName ?? string.Empty,
                ReasonZh = reasonZh,
                ReasonEn = reasonEn
            });
            if (title.History.Count > 32) title.History.RemoveAt(0);
        }

        /// <summary>
        /// Checks whether suzerain legitimately holds the De Jure Duchy, Kingdom, Empire, or Hegemony
        /// containing target's capital (gives CK3 Rightful Liege +45 vassalization bonus & higher tribute!).
        /// </summary>
        public static bool IsRightfulDeJureLiege(Kingdom suzerain, Kingdom target, out string matchedTitleDisplay)
        {
            matchedTitleDisplay = string.Empty;
            if (!_ready || suzerain == null || target == null || suzerain == target) return false;
            KingdomInstitution sInfo = GetInfo(suzerain);
            if (sInfo == null) return false;
            City tCap = target.capital ?? ((target.cities != null && target.cities.Count > 0) ? target.cities[0] : null);
            if (tCap == null) return false;

            int td, tk, te, th;
            GetCityDeJure(tCap, out td, out tk, out te, out th);

            WorldTile capTile = tCap.getTile();
            int tm = capTile != null ? MarquessateIndexOfZone(capTile.zone) : -1;
            if (tm >= 0 && tm < Marquessates.Count && Marquessates[tm].HolderId == suzerain.id && sInfo.Tier >= TierMarquessate)
            {
                matchedTitleDisplay = Marquessates[tm].Named ? Marquessates[tm].Display : L("本侯国法理", "De Jure Marquessate");
                return true;
            }
            if (td >= 0 && td < Duchies.Count && Duchies[td].HolderId == suzerain.id && sInfo.Tier >= TierDuchy)
            {
                matchedTitleDisplay = Duchies[td].Named ? Duchies[td].Display : L("本公国法理", "De Jure Duchy");
                return true;
            }
            if (tk >= 0 && tk < Kingdoms.Count && sInfo.Tier >= TierKingdom &&
                (sInfo.CoreKingdom == tk || KingdomHoldsDeJureKingdom(suzerain.id, tk)))
            {
                matchedTitleDisplay = Kingdoms[tk].Named ? Kingdoms[tk].Display : L("本王国法理", "De Jure Kingdom");
                return true;
            }
            if (te >= 0 && te < Empires.Count && sInfo.Tier >= TierEmpire &&
                (sInfo.CoreEmpire == te || KingdomHoldsDeJureEmpire(suzerain.id, te)))
            {
                matchedTitleDisplay = Empires[te].Named ? Empires[te].Display : L("本帝国法理", "De Jure Empire");
                return true;
            }
            if (th >= 0 && th < Hegemonies.Count && sInfo.Tier >= TierHegemony &&
                (sInfo.CoreHegemony == th || sInfo.HeldHegemonies > 0))
            {
                matchedTitleDisplay = Hegemonies[th].Named ? Hegemonies[th].Display : L("本霸权法理", "De Jure Hegemony");
                return true;
            }
            return false;
        }

        private static bool KingdomHoldsDeJureKingdom(long kid, int kIdx)
        {
            if (kIdx < 0 || kIdx >= _kingdomChildren.Length) return false;
            long hk = ((long)kIdx << 40) | (kid & IdMask);
            int cnt;
            return HeldDuchyPerKingdom.TryGetValue(hk, out cnt) && cnt >= Math.Max(1, (int)Math.Ceiling(_kingdomChildren[kIdx] * 0.5));
        }

        private static bool KingdomHoldsDeJureEmpire(long kid, int eIdx)
        {
            if (eIdx < 0 || eIdx >= _empireChildren.Length) return false;
            long ek = ((long)eIdx << 40) | (kid & IdMask);
            int cnt;
            return HeldKingdomPerEmpire.TryGetValue(ek, out cnt) && cnt >= Math.Max(1, (int)Math.Ceiling(_empireChildren[eIdx] * 0.5));
        }

        public static KingdomInstitution GetInfo(Kingdom k)
        {
            if (k == null) return null;
            KingdomInstitution info;
            return Infos.TryGetValue(k.id, out info) ? info : null;
        }

        public static int CityTier(City c)
        {
            return TierCounty;
        }

        /// <summary>Returns the de jure duchy / kingdom / empire indices containing a city (-1 when unknown).</summary>
        public static void GetCityDeJure(City c, out int duchy, out int kingdom, out int empire)
        {
            int heg;
            GetCityDeJure(c, out duchy, out kingdom, out empire, out heg);
        }

        public static void GetCityDeJure(City c, out int duchy, out int kingdom, out int empire, out int hegemony)
        {
            duchy = -1; kingdom = -1; empire = -1; hegemony = -1;
            if (!_ready || c == null) return;
            WorldTile t = c.getTile();
            if (t == null) return;
            duchy = DuchyIndexOfZone(t.zone);
            if (duchy < 0) return;
            kingdom = Duchies[duchy].Parent;
            if (kingdom >= 0 && kingdom < Kingdoms.Count) empire = Kingdoms[kingdom].Parent;
            if (empire >= 0 && empire < Empires.Count) hegemony = Empires[empire].Parent;
        }

        // =====================================================================
        // Custom map modes
        // =====================================================================

        public static void SetCustomMode(CustomMapMode mode)
        {
            if (mode != CustomMapMode.None && (!_ready || !TabletopConfig.EnableInstitutions)) mode = CustomMapMode.None;
            if (_customMode == mode) return;
            _customMode = mode;
            _nativeSig = mode != CustomMapMode.None ? NativeModeSignature() : 0;
            StateVersion++;
            MapModeBridge.ClearHover();
            if (PaperMapRenderer.Instance != null) PaperMapRenderer.Instance.ForcePoliticalRefresh();
            if (CK3MapNameRenderer.Instance != null) CK3MapNameRenderer.Instance.MarkInstitutionsDirty();
        }

        public static void CycleDeJureMode()
        {
            CustomMapMode cur = ActiveCustomMode;
            if (cur == CustomMapMode.DeJureCounty) SetCustomMode(CustomMapMode.DeJureMarquessate);
            else if (cur == CustomMapMode.DeJureMarquessate) SetCustomMode(CustomMapMode.DeJureDuchy);
            else if (cur == CustomMapMode.DeJureDuchy) SetCustomMode(CustomMapMode.DeJureKingdom);
            else if (cur == CustomMapMode.DeJureKingdom) SetCustomMode(CustomMapMode.DeJureEmpire);
            else if (cur == CustomMapMode.DeJureEmpire) SetCustomMode(CustomMapMode.DeJureHegemony);
            else SetCustomMode(CustomMapMode.DeJureCounty);
        }

        public static void ToggleScriptMode()
        {
            SetCustomMode(ActiveCustomMode == CustomMapMode.Script ? CustomMapMode.None : CustomMapMode.Script);
        }

        public static void ToggleGovernmentMode()
        {
            SetCustomMode(ActiveCustomMode == CustomMapMode.Government ? CustomMapMode.None : CustomMapMode.Government);
        }

        public static void ToggleVassalProvinceMode()
        {
            SetCustomMode(ActiveCustomMode == CustomMapMode.VassalProvince ? CustomMapMode.None : CustomMapMode.VassalProvince);
        }

        public static void ToggleSuccessionPreviewMode()
        {
            SetCustomMode(ActiveCustomMode == CustomMapMode.SuccessionPreview ? CustomMapMode.None : CustomMapMode.SuccessionPreview);
        }

        public static void ToggleSilkRoadMode()
        {
            SetCustomMode(ActiveCustomMode == CustomMapMode.SilkRoadWonders ? CustomMapMode.None : CustomMapMode.SilkRoadWonders);
        }

        public static void ToggleEthnicityMode()
        {
            SetCustomMode(ActiveCustomMode == CustomMapMode.Ethnicity ? CustomMapMode.None : CustomMapMode.Ethnicity);
        }

        public static void CycleCultureSphereMode()
        {
            if (ActiveCustomMode != CustomMapMode.CultureSphere)
            {
                CultureSphereSubMode = 0;
                SetCustomMode(CustomMapMode.CultureSphere);
            }
            else if (CultureSphereSubMode == 0)
            {
                CultureSphereSubMode = 1;
                NotifyExternalStateChanged();
            }
            else
            {
                CultureSphereSubMode = 0;
                SetCustomMode(CustomMapMode.None);
            }
        }

        public static void ToggleCultureSphereSubMode()
        {
            CultureSphereSubMode = (CultureSphereSubMode == 0) ? 1 : 0;
            if (ActiveCustomMode != CustomMapMode.CultureSphere)
            {
                SetCustomMode(CustomMapMode.CultureSphere);
            }
            else
            {
                NotifyExternalStateChanged();
            }
        }

        private static int NativeModeSignature()
        {
            int sig = Zones.showMapBorders() ? 1 : 0;
            sig |= ((int)Zones.getCurrentMapBorderMode()) << 1;
            return sig;
        }

        public static void CheckNativeModeChanged()
        {
            if (_customMode == CustomMapMode.None) return;
            if (NativeModeSignature() != _nativeSig)
            {
                SetCustomMode(CustomMapMode.None);
            }
        }

        private static Color32 HsvColor(float h, float s, float v)
        {
            h -= Mathf.Floor(h);
            return (Color32)Color.HSVToRGB(h, Mathf.Clamp01(s), Mathf.Clamp01(v));
        }

        public static Color32 GovColor(int gov)
        {
            if (gov < 0 || gov >= GovColors.Length) return new Color32(150, 140, 120, 255);
            return GovColors[gov];
        }

        /// <summary>
        /// Resolves a TileZone under a custom map mode into the same (id &lt;&lt; 5 | type) owner key scheme used by PaperMapRenderer/_HighlightTex.
        /// </summary>
        public static bool TryResolveZone(TileZone z, CustomMapMode mode, out long ownerKey, out string name, out Color32 color)
        {
            ownerKey = 0L;
            name = string.Empty;
            color = new Color32(180, 150, 110, 255);
            if (!_ready || z == null || mode == CustomMapMode.None) return false;

            if (mode == CustomMapMode.Replay)
            {
                return CK3MapReplaySystem.TryResolveReplayZone(z, out ownerKey, out name, out color);
            }

            if (mode == CustomMapMode.SuccessionPreview)
            {
                return CK3GrandStrategyExtras.TryResolveSuccessionPreviewZone(z, out ownerKey, out name, out color);
            }

            if (mode == CustomMapMode.SilkRoadWonders)
            {
                return CK3GrandStrategyExtras.TryResolveSilkRoadWonderZone(z, out ownerKey, out name, out color);
            }

            if (mode == CustomMapMode.Ethnicity)
            {
                City c = z.city;
                if (c == null || !c.isAlive()) return false;
                long domCid;
                string ethName;
                int domStyle;
                float domShare;
                string bd;
                CK3DynastySystem.GetCityEthnicityStats(c, out domCid, out ethName, out domStyle, out domShare, out bd);
                ownerKey = ((domCid > 0L ? domCid : (long)(domStyle + 1)) << 5) | (long)KeyTypeEthnicity;
                name = ethName;
                Color baseCol = (Color)CK3DynastySystem.GetEthnicityColor(domCid > 0L ? domCid : (domStyle + 1L), domStyle);
                // Wanguo eth purity shading: dense pure homeland = saturated vivid color; mixed frontier = paler parchment tint
                float purity = Mathf.Clamp01((domShare - 0.30f) / 0.65f);
                color = (Color32)Color.Lerp(new Color(0.70f, 0.68f, 0.62f, 1f), baseCol, 0.42f + 0.58f * purity);
                return true;
            }

            if (mode == CustomMapMode.CultureSphere)
            {
                City c = z.city;
                if (c == null || !c.isAlive()) return false;
                Culture cityCult = c.getCulture();
                Kingdom k = c.kingdom;
                int localStyle = CK3DynastySystem.GetOrAssignCultureNamingStyle(cityCult, k);
                if (CultureSphereSubMode == 0)
                {
                    ownerKey = ((long)(localStyle + 1) << 5) | (long)KeyTypeCultureSphere;
                    name = CK3DynastySystem.GetCultureCircleName(localStyle);
                    Color baseCol = (Color)CK3DynastySystem.GetCultureSphereColor(localStyle);
                    if (k != null && k.isAlive() && k.isCiv() && k.getCulture() != null)
                    {
                        int rulerStyle = CK3DynastySystem.GetOrAssignCultureNamingStyle(k.getCulture(), k);
                        if (rulerStyle != localStyle)
                        {
                            baseCol = Color.Lerp(baseCol, new Color(0.88f, 0.36f, 0.24f, 1f), 0.26f);
                        }
                    }
                    color = (Color32)baseCol;
                    return true;
                }
                else
                {
                    long cid = cityCult != null ? cityCult.id : (long)(localStyle + 1);
                    ownerKey = (cid << 5) | (long)KeyTypeCultureSphere;
                    name = (cityCult != null && !string.IsNullOrEmpty(cityCult.name))
                        ? cityCult.name
                        : CK3DynastySystem.GetCultureCircleName(localStyle);
                    color = CK3DynastySystem.GetEthnicityColor(cid, localStyle);
                    return true;
                }
            }

            if (mode == CustomMapMode.Script)
            {
                City c = z.city;
                if (c == null || !c.isAlive()) return false;
                string sName, sType, sEff, lName;
                Color32 sCol;
                int sKeyId;
                if (!CK3WanguoMetaSystem.TryGetCityScriptInfo(c, out sName, out sType, out sEff, out lName, out sCol, out sKeyId))
                    return false;
                ownerKey = ((long)sKeyId << 5) | (long)KeyTypeScript;
                name = sName;
                color = sCol;
                return true;
            }

            if (mode == CustomMapMode.Government)
            {
                City c = z.city;
                if (c == null) return false;
                Kingdom k = c.kingdom;
                if (k == null || !k.isAlive() || !k.isCiv() || k.wild) return false;
                KingdomInstitution info;
                if (!Infos.TryGetValue(k.id, out info) || info.Gov < 0) return false;
                ownerKey = (k.id << 5) | (long)KeyTypeGovernment;
                name = info.MapLabel;
                color = GovColor(info.Gov);
                return true;
            }

            if (mode == CustomMapMode.VassalProvince)
            {
                City c = z.city;
                if (c == null || !c.isAlive()) return false;
                Kingdom k = c.kingdom;
                if (k == null || !k.isAlive() || !k.isCiv() || k.wild) return false;

                ownerKey = (c.id << 5) | (long)KeyTypeVassalProvince;
                if (CK3TributarySystem.IsTributary(k))
                {
                    name = k.name + " · " + L("藩属", "Tributary");
                    color = new Color32(158, 198, 184, 255); // Pale jade-silver tributary ring
                    return true;
                }

                int fief = GetCityFiefMode(c);
                int prov = GetCityProvType(c);
                if (fief == FiefDomain)
                {
                    name = c.name + " · " + L("直辖", "Domain");
                    color = new Color32(216, 174, 62, 255); // Royal gold
                }
                else if (fief == FiefFeudalVassal)
                {
                    name = c.name + " · " + L("采邑", "Fief");
                    color = new Color32(62, 114, 186, 255); // Noble cobalt
                }
                else
                {
                    name = c.name + " · " + ProvLabel(prov);
                    if (prov == ProvMetropolitan) color = new Color32(142, 68, 173, 255);     // Imperial purple
                    else if (prov == ProvCivic) color = new Color32(56, 162, 104, 255);       // Jade emerald
                    else if (prov == ProvMilitary) color = new Color32(196, 58, 52, 255);     // Frontier crimson
                    else color = new Color32(74, 148, 156, 255);                               // Standard teal
                }
                return true;
            }

            if (mode == CustomMapMode.DeJureCounty)
            {
                int ci = CountyIndexOfZone(z);
                if (ci < 0 || ci >= Counties.Count) return false;
                DeJureTitle county = Counties[ci];
                int pMarq = county.Parent;
                int pDuchy = (pMarq >= 0 && pMarq < Marquessates.Count) ? Marquessates[pMarq].Parent : 0;
                float baseHue = (pDuchy * 0.61803f + 0.07f) + ((ci % 5) - 2) * 0.032f;
                ownerKey = ((long)(ci + 1) << 5) | (long)KeyTypeCounty;
                name = county.Display;
                color = county.Named ? HsvColor(baseHue, 0.38f + (ci % 3) * 0.06f, 0.84f - (ci % 2) * 0.06f) : HsvColor(baseHue, 0.13f, 0.68f);
                return true;
            }

            if (mode == CustomMapMode.DeJureMarquessate)
            {
                int mi = MarquessateIndexOfZone(z);
                if (mi < 0 || mi >= Marquessates.Count) return false;
                DeJureTitle marq = Marquessates[mi];
                int pDuchy = marq.Parent >= 0 ? marq.Parent : 0;
                float baseHue = (pDuchy * 0.61803f + 0.19f) + ((mi % 4) - 1.5f) * 0.05f;
                ownerKey = ((long)(mi + 1) << 5) | (long)KeyTypeMarquessate;
                name = marq.Display;
                if (!marq.Named) color = HsvColor(baseHue, 0.14f, 0.67f);
                else if (marq.IsEmergentReady) color = HsvColor(baseHue, 0.56f, 0.84f);
                else color = HsvColor(baseHue, 0.34f, 0.78f);
                return true;
            }

            int di = DuchyIndexOfZone(z);
            if (di < 0) return false;
            DeJureTitle duchy = Duchies[di];

            if (mode == CustomMapMode.DeJureDuchy)
            {
                ownerKey = ((long)(di + 1) << 5) | (long)KeyTypeDuchy;
                name = duchy.Display;
                color = duchy.Named ? HsvColor(di * 0.61803f + 0.07f, 0.46f, 0.80f) : HsvColor(di * 0.61803f + 0.07f, 0.14f, 0.66f);
                return true;
            }

            int ki = duchy.Parent;
            if (ki < 0 || ki >= Kingdoms.Count) return false;
            DeJureTitle kingdom = Kingdoms[ki];

            if (mode == CustomMapMode.DeJureKingdom)
            {
                ownerKey = ((long)(ki + 1) << 5) | (long)KeyTypeKingdom;
                name = kingdom.Display;
                color = kingdom.Named ? HsvColor(ki * 0.381966f + 0.31f, 0.56f, 0.76f) : HsvColor(ki * 0.381966f + 0.31f, 0.16f, 0.64f);
                return true;
            }

            int ei = kingdom.Parent;
            if (ei < 0 || ei >= Empires.Count) return false;
            DeJureTitle empire = Empires[ei];

            if (mode == CustomMapMode.DeJureEmpire)
            {
                ownerKey = ((long)(ei + 1) << 5) | (long)KeyTypeEmpire;
                name = empire.Display;
                color = empire.Named ? HsvColor(ei * 0.7071f + 0.11f, 0.62f, 0.72f) : HsvColor(ei * 0.7071f + 0.11f, 0.18f, 0.62f);
                return true;
            }

            int hi = empire.Parent;
            if (hi < 0 || hi >= Hegemonies.Count) return false;
            DeJureTitle hegemony = Hegemonies[hi];
            ownerKey = ((long)(hi + 1) << 5) | (long)KeyTypeHegemony;
            name = hegemony.Display;
            color = hegemony.Named ? HsvColor(hi * 0.2718f + 0.04f, 0.68f, 0.68f) : HsvColor(hi * 0.2718f + 0.04f, 0.18f, 0.60f);
            return true;
        }

        public static int InkColorId(Color32 c)
        {
            return (c.r << 16) | (c.g << 8) | c.b;
        }

        public static bool TryGetCustomZoneHoverDetail(TileZone z, CustomMapMode mode, out string title, out string subtitle, out string line1, out string line2, out string line3)
        {
            title = string.Empty;
            subtitle = string.Empty;
            line1 = string.Empty;
            line2 = string.Empty;
            line3 = string.Empty;
            if (z == null || z.city == null || !z.city.isAlive()) return false;

            City c = z.city;
            Kingdom k = c.kingdom;

            if (mode == CustomMapMode.Ethnicity)
            {
                long domCid;
                string ethName;
                int domStyle;
                float domShare;
                string bd;
                CK3DynastySystem.GetCityEthnicityStats(c, out domCid, out ethName, out domStyle, out domShare, out bd);
                title = ethName;
                subtitle = CK3DynastySystem.GetCultureCircleName(domStyle) + " · " + c.name;
                line1 = "本地构成：" + bd;

                if (k != null && k.isAlive() && k.isCiv())
                {
                    Culture rulerCult = k.getCulture();
                    int rulerStyle = CK3DynastySystem.GetOrAssignCultureNamingStyle(rulerCult, k);
                    if (rulerCult != null && domCid > 0L && rulerCult.id == domCid)
                        line2 = "统治关系：主体民族直辖（" + k.name + "）";
                    else if (rulerStyle == domStyle)
                        line2 = "统治关系：同文化圈共治（" + k.name + "）";
                    else
                        line2 = string.Format("统治关系：异族统治（{0} · {1}）", k.name, CK3DynastySystem.GetCultureCircleName(rulerStyle));
                }
                else
                {
                    line2 = "统治关系：自由城邑";
                }
                line3 = string.Format("主导纯度：{0:P0} · 城邑人口：{1}", domShare, c.getPopulationPeople());
                return true;
            }

            if (mode == CustomMapMode.CultureSphere)
            {
                Culture cityCult = c.getCulture();
                int localStyle = CK3DynastySystem.GetOrAssignCultureNamingStyle(cityCult, k);
                string circleName = CK3DynastySystem.GetCultureCircleName(localStyle);
                string cultName = (cityCult != null && !string.IsNullOrEmpty(cityCult.name)) ? cityCult.name : circleName;

                title = (CultureSphereSubMode == 0) ? circleName : cultName;
                subtitle = ((CultureSphereSubMode == 0) ? cultName : circleName) + " · " + c.name;

                if (k != null && k.isAlive() && k.isCiv())
                {
                    Culture rulerCult = k.getCulture();
                    int rulerStyle = CK3DynastySystem.GetOrAssignCultureNamingStyle(rulerCult, k);
                    if (rulerStyle == localStyle)
                        line1 = "统治状态：本文明圈统治（" + k.name + "）";
                    else
                        line1 = string.Format("统治状态：异文明统治（统治国属 {0}）", CK3DynastySystem.GetCultureCircleName(rulerStyle));
                }
                else
                {
                    line1 = "统治状态：独立文化聚落";
                }

                Language langObj = c.getLanguage();
                string langName = (langObj != null && !string.IsNullOrEmpty(langObj.name))
                    ? langObj.name
                    : (CK3DynastySystem.GetNamingStyleLabelZh(localStyle) + "语");
                int cultCities = (cityCult != null && cityCult.cities != null) ? cityCult.cities.Count : 1;
                line2 = string.Format("地域文化：{0} · 主导语言：{1}", cultName, langName);
                line3 = string.Format("同文化聚落：{0} 城 · 本城人口：{1}", cultCities, c.getPopulationPeople());
                return true;
            }

            if (mode == CustomMapMode.Script)
            {
                string sName, sType, sEff, lName;
                Color32 sCol;
                int sKeyId;
                if (!CK3WanguoMetaSystem.TryGetCityScriptInfo(c, out sName, out sType, out sEff, out lName, out sCol, out sKeyId))
                    return false;
                Language langObj = c.getLanguage() ?? (k != null && k.isAlive() ? k.getLanguage() : null);
                WanguoLanguageRecord lrec = langObj != null ? CK3WanguoMetaSystem.GetOrCreateLanguage(langObj) : null;

                title = sName;
                subtitle = sType + " · " + c.name;
                line1 = lrec != null
                    ? string.Format("通行语言：{0}（{1}）· 识字率 {2}%", lName, lrec.FamilyZh, lrec.LiteracyPct)
                    : string.Format("通行语系：{0}", lName);
                line2 = !string.IsNullOrEmpty(sEff) ? ("文字特质：" + sEff) : "文字特质：经典传承";
                if (lrec != null && !string.IsNullOrEmpty(lrec.ParentScript))
                    line3 = string.Format("母体文字：{0}（互懂 70%）· 改革 {1} 次", lrec.ParentScript, lrec.ReformCount);
                else
                    line3 = string.Format("同文圈互懂 100% · 城邑人口：{0}", c.getPopulationPeople());
                return true;
            }

            return false;
        }

        public static string DiagSummary()
        {
            int namedD = 0, namedK = 0, namedE = 0;
            for (int i = 0; i < Duchies.Count; i++) if (Duchies[i].Named) namedD++;
            for (int i = 0; i < Kingdoms.Count; i++) if (Kingdoms[i].Named) namedK++;
            for (int i = 0; i < Empires.Count; i++) if (Empires[i].Named) namedE++;
            int tiersMax = -1;
            int[] govCounts = new int[GovZh.Length];
            int authSum = 0;
            int mandateSum = 0;
            foreach (KeyValuePair<long, KingdomInstitution> kv in Infos)
            {
                if (kv.Value.Tier > tiersMax) tiersMax = kv.Value.Tier;
                if (kv.Value.Gov >= 0 && kv.Value.Gov < govCounts.Length) govCounts[kv.Value.Gov]++;
                authSum += kv.Value.CrownAuth;
                mandateSum += kv.Value.Mandate;
            }
            float avgAuth = Infos.Count > 0 ? ((float)authSum / Infos.Count) : 0.0f;
            float avgMandate = Infos.Count > 0 ? ((float)mandateSum / Infos.Count) : 0.0f;
            CK3EraAtmosphereController era = CK3EraAtmosphereController.Instance;
            CK3Ship3DRenderer ships = CK3Ship3DRenderer.Instance;
            return string.Format(
                "[CK3TabletopMod][DIAG-T1] institutions={0} ready={1} duchies={2}({3} named) deJureKingdoms={4}({5} named) deJureEmpires={6}({7} named) realms={8} maxTier={9} govs=T{15}/N{16}/F{17}/C{18}/R{19}/A{20}/Cel{21} avgAuth={22:F1} avgMandate={23:F0} ships3D={24}({25} protos) customMode={10} stateVersion={11} era={12} snow={13:F2} night={14:F2}",
                TabletopConfig.EnableInstitutions, _ready, Duchies.Count, namedD, Kingdoms.Count, namedK, Empires.Count, namedE,
                Infos.Count, tiersMax, ActiveCustomMode, StateVersion,
                era != null ? era.CurrentAgeId : "n/a", era != null ? era.SnowAmount : 0.0f, era != null ? era.NightAmount : 0.0f,
                govCounts[GovTribal], govCounts[GovNomad], govCounts[GovFeudal], govCounts[GovClan],
                govCounts[GovRepublic], govCounts[GovAdministrative], govCounts[GovCelestial],
                avgAuth, avgMandate,
                ships != null ? ships.LastRenderedShipCount : 0,
                ships != null ? ships.LoadedShipProtoCount : 0);
        }

        // =====================================================================
        // Slow tick
        // =====================================================================

        public static void SlowTick()
        {
            if (!_ready || !TabletopConfig.EnableInstitutions) return;
            if (SmoothLoader.isLoading() || World.world == null || World.world.zone_calculator == null) return;
            ZoneCalculator zc = World.world.zone_calculator;
            if (zc.map == null || zc.zones_total_x != _zw || zc.zones_total_y != _zh) return;

            bool changed = false;

            string lang = UseHanzi ? "zh" : "en";
            bool langChanged = lang != _lastLang;

            int curCityCount = (World.world.cities != null && World.world.cities.list != null) ? World.world.cities.list.Count : 0;
            int curKingdomCount = (World.world.kingdoms != null && World.world.kingdoms.list != null) ? World.world.kingdoms.list.Count : 0;
            if (Config.paused && _hasCompletedInitialSlowTick && !_slowTickDirty && !langChanged &&
                _lastSlowTickStateVersion == StateVersion &&
                curCityCount == _lastSlowTickCityCount && curKingdomCount == _lastSlowTickKingdomCount)
            {
                return;
            }
            _slowTickDirty = false;
            _hasCompletedInitialSlowTick = true;
            _lastSlowTickCityCount = curCityCount;
            _lastSlowTickKingdomCount = curKingdomCount;

            EnsureArraySizes();

            // 1. Zone ownership pass -> (county/marquessate/duchy, kingdom) zone counts
            CountyKingdomZones.Clear();
            MarquessateKingdomZones.Clear();
            DuchyKingdomZones.Clear();
            for (int zy = 0; zy < _zh; zy++)
            {
                int row = zy * _zw;
                for (int zx = 0; zx < _zw; zx++)
                {
                    int d = _zoneDuchy[row + zx];
                    if (d == 0) continue;
                    TileZone z = zc.getZone(zx, zy);
                    if (z == null) continue;
                    City c = z.city;
                    if (c == null) continue;
                    Kingdom k = c.kingdom;
                    if (k == null || !k.isAlive() || !k.isCiv() || k.wild) continue;

                    long key = ((long)(d - 1) << 40) | (k.id & IdMask);
                    int cnt;
                    DuchyKingdomZones.TryGetValue(key, out cnt);
                    DuchyKingdomZones[key] = cnt + 1;

                    if (_zoneMarquessate != null && row + zx < _zoneMarquessate.Length)
                    {
                        int mi = _zoneMarquessate[row + zx];
                        if (mi > 0)
                        {
                            long mkey = ((long)(mi - 1) << 40) | (k.id & IdMask);
                            int mcnt;
                            MarquessateKingdomZones.TryGetValue(mkey, out mcnt);
                            MarquessateKingdomZones[mkey] = mcnt + 1;
                        }
                    }

                    if (_zoneCounty != null && row + zx < _zoneCounty.Length)
                    {
                        int ci = _zoneCounty[row + zx];
                        if (ci > 0)
                        {
                            long ckey = ((long)(ci - 1) << 40) | (k.id & IdMask);
                            int ccnt;
                            CountyKingdomZones.TryGetValue(ckey, out ccnt);
                            CountyKingdomZones[ckey] = ccnt + 1;
                        }
                    }
                }
            }

            // 2. Per-kingdom info refresh
            int stamp = StateVersion + Environment.TickCount;
            List<Kingdom> kingdomList = World.world.kingdoms != null ? World.world.kingdoms.list : null;
            if (kingdomList != null)
            {
                for (int i = 0; i < kingdomList.Count; i++)
                {
                    Kingdom k = kingdomList[i];
                    if (k == null || !k.isAlive() || !k.isCiv() || k.wild) continue;
                    KingdomInstitution info;
                    if (!Infos.TryGetValue(k.id, out info))
                    {
                        info = new KingdomInstitution();
                        info.Id = k.id;
                        Infos[k.id] = info;
                    }
                    info.Stamp = stamp;
                    info.Cities = k.countCities();
                    int pop = 0;
                    for (int c = 0; c < k.cities.Count; c++)
                    {
                        City city = k.cities[c];
                        if (city != null && city.isAlive()) pop += city.getPopulationPeople();
                    }
                    info.Pop = pop;
                    if (info.Name != k.name)
                    {
                        info.Name = k.name;
                        info.MapLabel = k.name + " · " + GovLabel(info.Gov);
                    }
                    info.HeldMarquessates = 0;
                    info.HeldDuchies = 0;
                    info.HeldKingdoms = 0;
                    info.HeldEmpires = 0;
                    info.HeldHegemonies = 0;

                    // Core de jure lineage containing the capital (or overridden by explicit Primary Title!)
                    int savedPTier, savedPIdx;
                    k.data.get("ck3_primary_tier", out savedPTier, -1);
                    k.data.get("ck3_primary_idx", out savedPIdx, -1);
                    info.PrimaryTitleTier = savedPTier;
                    info.PrimaryTitleIdx = savedPIdx;
                    if (savedPTier >= TierCounty && savedPIdx >= 0)
                    {
                        DeJureTitle pt = GetDeJureTitle(savedPTier, savedPIdx);
                        if (pt != null && pt.HolderId == k.id && !pt.Destroyed)
                        {
                            info.PrimaryTitleDisplay = pt.Named ? pt.Display : ComposeTitle(k.name, savedPTier);
                            // Keep Kingdom.data.name synced with explicit Primary Title (even on previously saved games!)
                            if (!string.IsNullOrEmpty(info.PrimaryTitleDisplay) && !string.Equals(k.name, info.PrimaryTitleDisplay, StringComparison.Ordinal))
                            {
                                k.setName(info.PrimaryTitleDisplay, pTrack: true);
                                info.Name = info.PrimaryTitleDisplay;
                                pt.HolderName = info.PrimaryTitleDisplay;
                            }
                        }
                        else
                        {
                            info.PrimaryTitleTier = -1; info.PrimaryTitleIdx = -1; info.PrimaryTitleDisplay = string.Empty;
                            k.data.set("ck3_primary_tier", -1); k.data.set("ck3_primary_idx", -1);
                        }
                    }
                    else
                    {
                        // Auto-bind to highest held De Jure title OR capital De Jure County so Kingdom.name ALWAYS matches!
                        int autoTier, autoIdx;
                        if (TryResolveBestPrimaryForRealm(k, out autoTier, out autoIdx))
                        {
                            DeJureTitle apt = GetDeJureTitle(autoTier, autoIdx);
                            if (apt != null && apt.Named && !apt.Destroyed)
                            {
                                info.PrimaryTitleTier = autoTier;
                                info.PrimaryTitleIdx = autoIdx;
                                info.PrimaryTitleDisplay = apt.Display;
                                k.data.set("ck3_primary_tier", autoTier);
                                k.data.set("ck3_primary_idx", autoIdx);
                                if (!string.Equals(k.name, apt.Display, StringComparison.Ordinal))
                                {
                                    k.setName(apt.Display, pTrack: true);
                                    info.Name = apt.Display;
                                    if (apt.HolderId == k.id) apt.HolderName = apt.Display;
                                }
                            }
                            else info.PrimaryTitleDisplay = string.Empty;
                        }
                        else
                        {
                            info.PrimaryTitleDisplay = string.Empty;
                        }
                    }

                    // Auto-heal legacy save realm names ending in 「公爵领 / 侯爵领 / 伯爵领」 -> 「公国 / 侯国 / 伯国」
                    if (!string.IsNullOrEmpty(k.name))
                    {
                        string healedNm = null;
                        if (k.name.EndsWith("公爵领", StringComparison.Ordinal) && k.name.Length > 3)
                            healedNm = k.name.Substring(0, k.name.Length - 3) + "公国";
                        else if (k.name.EndsWith("侯爵领", StringComparison.Ordinal) && k.name.Length > 3)
                            healedNm = k.name.Substring(0, k.name.Length - 3) + "侯国";
                        else if (k.name.EndsWith("伯爵领", StringComparison.Ordinal) && k.name.Length > 3)
                            healedNm = k.name.Substring(0, k.name.Length - 3) + "伯国";
                        if (!string.IsNullOrEmpty(healedNm))
                        {
                            k.setName(healedNm, pTrack: true);
                            info.Name = healedNm;
                        }
                    }

                    int cd, ck, ce, ch;
                    City cap = k.capital;
                    if (cap == null && k.cities.Count > 0) cap = k.cities[0];
                    GetCityDeJure(cap, out cd, out ck, out ce, out ch);
                    info.CoreKingdom = ck;
                    info.CoreEmpire = ce;
                    info.CoreHegemony = ch;
                    SyncCoreLineageFromPrimary(info);
                }
            }
            StaleScratch.Clear();
            foreach (KeyValuePair<long, KingdomInstitution> kv in Infos)
            {
                if (kv.Value.Stamp != stamp) StaleScratch.Add(kv.Key);
            }
            for (int i = 0; i < StaleScratch.Count; i++) Infos.Remove(StaleScratch[i]);

            // 3. All 6 Tiers: Holders, Emergent Marquessates, Control %, and Automatic Chronological Title History!
            int curYear = Date.getCurrentYear();
            CountyHasCityScratch.Clear();
            if (World.world.cities != null && World.world.cities.list != null)
            {
                List<City> allC = World.world.cities.list;
                for (int i = 0; i < allC.Count; i++)
                {
                    City c = allC[i];
                    if (c == null || !c.isAlive()) continue;
                    WorldTile t = c.getTile();
                    TileZone z = (t != null && t.zone != null) ? t.zone : ((c.zones != null && c.zones.Count > 0) ? c.zones[0] : null);
                    int cIdx = CountyIndexOfZone(z);
                    if (cIdx >= 0 && cIdx < Counties.Count) CountyHasCityScratch.Add(cIdx);
                }
            }
            for (int ci = 0; ci < Counties.Count; ci++) { _bestCountyCount[ci] = 0; _bestCountyKid[ci] = 0L; }
            foreach (KeyValuePair<long, int> kv in CountyKingdomZones)
            {
                int ci = (int)(kv.Key >> 40);
                long kid = kv.Key & IdMask;
                if (ci >= 0 && ci < Counties.Count && kv.Value > _bestCountyCount[ci])
                {
                    _bestCountyCount[ci] = kv.Value;
                    _bestCountyKid[ci] = kid;
                }
            }
            for (int mi = 0; mi < Marquessates.Count; mi++)
            {
                Marquessates[mi].TotalChildCount = 0;
                Marquessates[mi].BuiltChildCount = 0;
                _bestMarqCount[mi] = 0;
                _bestMarqKid[mi] = 0L;
            }
            for (int ci = 0; ci < Counties.Count; ci++)
            {
                DeJureTitle ct = Counties[ci];
                int pct = ct.ZoneCount > 0 ? Mathf.RoundToInt(100f * _bestCountyCount[ci] / ct.ZoneCount) : 0;
                long holder = (_bestCountyKid[ci] != 0L && _bestCountyCount[ci] >= Math.Max(1, (int)Math.Ceiling(ct.ZoneCount * 0.4))) ? _bestCountyKid[ci] : 0L;
                UpdateTitleHolderAndHistory(ct, holder, pct, _bestCountyKid[ci], curYear);

                int pMarq = ct.Parent;
                if (pMarq >= 0 && pMarq < Marquessates.Count)
                {
                    Marquessates[pMarq].TotalChildCount++;
                    if (CountyHasCityScratch.Contains(ci) || holder != 0L)
                        Marquessates[pMarq].BuiltChildCount++;
                }
            }

            foreach (KeyValuePair<long, int> kv in MarquessateKingdomZones)
            {
                int mi = (int)(kv.Key >> 40);
                long kid = kv.Key & IdMask;
                if (mi >= 0 && mi < Marquessates.Count && kv.Value > _bestMarqCount[mi])
                {
                    _bestMarqCount[mi] = kv.Value;
                    _bestMarqKid[mi] = kid;
                }
            }
            for (int mi = 0; mi < Marquessates.Count; mi++)
            {
                DeJureTitle mt = Marquessates[mi];
                bool wasReady = mt.IsEmergentReady;
                bool nowReady = mt.TotalChildCount > 0 && mt.BuiltChildCount >= mt.TotalChildCount;
                mt.IsEmergentReady = nowReady;
                int pct = mt.ZoneCount > 0 ? Mathf.RoundToInt(100f * _bestMarqCount[mi] / mt.ZoneCount) : 0;
                long autoHolder = (nowReady && _bestMarqKid[mi] != 0L && _bestMarqCount[mi] >= Math.Max(1, (int)Math.Ceiling(mt.ZoneCount * 0.4))) ? _bestMarqKid[mi] : 0L;
                int curHolderZones = 0;
                if (mt.ExplicitHolder && mt.HolderId != 0L)
                    MarquessateKingdomZones.TryGetValue(((long)mi << 40) | (mt.HolderId & IdMask), out curHolderZones);
                long holder = ResolveEffectiveHolder(mt, autoHolder, curHolderZones);
                UpdateTitleHolderAndHistory(mt, holder, pct, _bestMarqKid[mi], curYear);
                if (!wasReady && nowReady && holder != 0L)
                {
                    string mLabel = (mt.Named && !string.IsNullOrEmpty(mt.Display)) ? mt.Display : ("侯国 #" + (mi + 1));
                    CK3KingdomArchive.RecordMilestone(holder, "大城确立",
                        string.Format("法理内全部 {0} 座伯国已建成，大城【{1}】正式涌现确立！", mt.TotalChildCount, mLabel));
                    changed = true;
                }
                if (holder == 0L) continue;
                KingdomInstitution hi;
                if (Infos.TryGetValue(holder, out hi)) hi.HeldMarquessates++;
            }

            for (int d = 0; d < Duchies.Count; d++) { _bestCount[d] = 0; _bestKid[d] = 0L; }
            foreach (KeyValuePair<long, int> kv in DuchyKingdomZones)
            {
                int d = (int)(kv.Key >> 40);
                long kid = kv.Key & IdMask;
                if (d >= 0 && d < Duchies.Count && kv.Value > _bestCount[d])
                {
                    _bestCount[d] = kv.Value;
                    _bestKid[d] = kid;
                }
            }

            for (int i = 0; i < _kingdomChildren.Length; i++) _kingdomChildren[i] = 0;
            for (int i = 0; i < _empireChildren.Length; i++) _empireChildren[i] = 0;
            for (int i = 0; i < _hegemonyChildren.Length; i++) _hegemonyChildren[i] = 0;
            for (int d = 0; d < Duchies.Count; d++)
            {
                int p = Duchies[d].Parent;
                if (p >= 0 && p < _kingdomChildren.Length) _kingdomChildren[p]++;
            }
            for (int k = 0; k < Kingdoms.Count; k++)
            {
                int p = Kingdoms[k].Parent;
                if (p >= 0 && p < _empireChildren.Length) _empireChildren[p]++;
            }
            for (int e = 0; e < Empires.Count; e++)
            {
                int p = Empires[e].Parent;
                if (p >= 0 && p < _hegemonyChildren.Length) _hegemonyChildren[p]++;
            }

            HeldDuchyPerKingdom.Clear();
            HeldKingdomPerEmpire.Clear();
            HeldEmpirePerHegemony.Clear();
            for (int d = 0; d < Duchies.Count; d++)
            {
                DeJureTitle duchy = Duchies[d];
                int pct = duchy.ZoneCount > 0 ? Mathf.RoundToInt(100f * _bestCount[d] / duchy.ZoneCount) : 0;
                long autoHolder = 0L;
                if (_bestKid[d] != 0L && _bestCount[d] >= Math.Max(1, (int)Math.Ceiling(duchy.ZoneCount * 0.4)))
                {
                    autoHolder = _bestKid[d];
                }
                int curHolderZones = 0;
                if (duchy.ExplicitHolder && duchy.HolderId != 0L)
                    DuchyKingdomZones.TryGetValue(((long)d << 40) | (duchy.HolderId & IdMask), out curHolderZones);
                long holder = ResolveEffectiveHolder(duchy, autoHolder, curHolderZones);
                UpdateTitleHolderAndHistory(duchy, holder, pct, _bestKid[d], curYear);
                if (holder == 0L) continue;

                KingdomInstitution hi;
                if (Infos.TryGetValue(holder, out hi)) hi.HeldDuchies++;
                if (duchy.Parent >= 0)
                {
                    // Credit both the Duchy holder AND its entire Liege chain so enfeoffing duchies NEVER drops a Kingdom/Empire title!
                    CreditRealmChain(HeldDuchyPerKingdom, duchy.Parent, holder);
                }
            }

            if (_bestKChild.Length > 0)
            {
                Array.Clear(_bestKChild, 0, _bestKChild.Length);
                Array.Clear(_bestKKid, 0, _bestKKid.Length);
            }
            foreach (KeyValuePair<long, int> kv in HeldDuchyPerKingdom)
            {
                int ki = (int)(kv.Key >> 40);
                long kid = kv.Key & IdMask;
                if (ki < 0 || ki >= Kingdoms.Count) continue;
                if (kv.Value > _bestKChild[ki]) { _bestKChild[ki] = kv.Value; _bestKKid[ki] = kid; }
            }
            for (int ki = 0; ki < Kingdoms.Count; ki++)
            {
                int totalC = Math.Max(1, _kingdomChildren[ki]);
                int pct = Mathf.RoundToInt(100f * _bestKChild[ki] / totalC);
                int need = Math.Max(1, (int)Math.Ceiling(totalC * 0.55));
                long autoHolder = (_bestKKid[ki] != 0L && _bestKChild[ki] >= need) ? _bestKKid[ki] : 0L;
                int curZ = 0;
                if (Kingdoms[ki].HolderId != 0L)
                    HeldDuchyPerKingdom.TryGetValue(((long)ki << 40) | (Kingdoms[ki].HolderId & IdMask), out curZ);
                long holder = ResolveEffectiveHolder(Kingdoms[ki], autoHolder, curZ, stickyHigherTitle: true);
                UpdateTitleHolderAndHistory(Kingdoms[ki], holder, pct, _bestKKid[ki], curYear);
                if (holder == 0L) continue;

                KingdomInstitution hi;
                if (Infos.TryGetValue(holder, out hi)) hi.HeldKingdoms++;
                int ei = Kingdoms[ki].Parent;
                if (ei >= 0) CreditRealmChain(HeldKingdomPerEmpire, ei, holder);
            }

            if (_bestEChild.Length > 0)
            {
                Array.Clear(_bestEChild, 0, _bestEChild.Length);
                Array.Clear(_bestEKid, 0, _bestEKid.Length);
            }
            foreach (KeyValuePair<long, int> kv in HeldKingdomPerEmpire)
            {
                int ei = (int)(kv.Key >> 40);
                long kid = kv.Key & IdMask;
                if (ei < 0 || ei >= Empires.Count) continue;
                if (kv.Value > _bestEChild[ei]) { _bestEChild[ei] = kv.Value; _bestEKid[ei] = kid; }
            }
            for (int ei = 0; ei < Empires.Count; ei++)
            {
                int totalC = Math.Max(1, _empireChildren[ei]);
                int pct = Mathf.RoundToInt(100f * _bestEChild[ei] / totalC);
                int need = Math.Max(1, (int)Math.Ceiling(totalC * 0.55));
                long autoHolder = (_bestEKid[ei] != 0L && _bestEChild[ei] >= need) ? _bestEKid[ei] : 0L;
                int curZ = 0;
                if (Empires[ei].HolderId != 0L)
                    HeldKingdomPerEmpire.TryGetValue(((long)ei << 40) | (Empires[ei].HolderId & IdMask), out curZ);
                long holder = ResolveEffectiveHolder(Empires[ei], autoHolder, curZ, stickyHigherTitle: true);
                UpdateTitleHolderAndHistory(Empires[ei], holder, pct, _bestEKid[ei], curYear);
                if (holder == 0L) continue;

                KingdomInstitution hi;
                if (Infos.TryGetValue(holder, out hi)) hi.HeldEmpires++;
                int hegIdx = Empires[ei].Parent;
                if (hegIdx >= 0 && hegIdx < Hegemonies.Count) CreditRealmChain(HeldEmpirePerHegemony, hegIdx, holder);
            }

            if (_bestHChild.Length > 0)
            {
                Array.Clear(_bestHChild, 0, _bestHChild.Length);
                Array.Clear(_bestHKid, 0, _bestHKid.Length);
            }
            foreach (KeyValuePair<long, int> kv in HeldEmpirePerHegemony)
            {
                int hi = (int)(kv.Key >> 40);
                long kid = kv.Key & IdMask;
                if (hi < 0 || hi >= Hegemonies.Count) continue;
                if (kv.Value > _bestHChild[hi]) { _bestHChild[hi] = kv.Value; _bestHKid[hi] = kid; }
            }
            for (int hi = 0; hi < Hegemonies.Count; hi++)
            {
                int totalC = Math.Max(1, _hegemonyChildren[hi]);
                int pct = Mathf.RoundToInt(100f * _bestHChild[hi] / totalC);
                int need = Math.Max(1, (int)Math.Ceiling(totalC * 0.55));
                long autoHolder = (_bestHKid[hi] != 0L && _bestHChild[hi] >= need) ? _bestHKid[hi] : 0L;
                int curZ = 0;
                if (Hegemonies[hi].HolderId != 0L)
                    HeldEmpirePerHegemony.TryGetValue(((long)hi << 40) | (Hegemonies[hi].HolderId & IdMask), out curZ);
                long holder = ResolveEffectiveHolder(Hegemonies[hi], autoHolder, curZ, stickyHigherTitle: true);
                UpdateTitleHolderAndHistory(Hegemonies[hi], holder, pct, _bestHKid[hi], curYear);
                if (holder == 0L) continue;

                KingdomInstitution ki2;
                if (Infos.TryGetValue(holder, out ki2)) ki2.HeldHegemonies++;
            }

            // 4. Emergent naming & City <-> County Name Sync (runs whenever city/culture count or year changes!)
            int curCultureCount = (World.world.cultures != null && World.world.cultures.list != null) ? World.world.cultures.list.Count : 0;
            if (curCityCount != _lastNamingCityCount || curCultureCount != _lastNamingCultureCount || curYear != _lastNamingYear)
            {
                _lastNamingCityCount = curCityCount;
                _lastNamingCultureCount = curCultureCount;
                _lastNamingYear = curYear;
                changed |= EmergentNaming();
                SyncAllCityNamesWithCounties();
            }

            // 5. Yearly de jure drift and staggered yearly subsystem ticks.
            int year = curYear;
            int dy = 0;
            if (_lastYear < 0) _lastYear = year;
            if (year > _lastYear)
            {
                dy = year - _lastYear;
                _lastYear = year;
                _pendingYearlyDelta += dy;
                if (_pendingYearlyStage == 0) _pendingYearlyStage = 1;
            }

            // 6. Tier + From-0 Government Evolution + Crown Authority + Succession Law + Mandate + City Cap Cache + City Fiefs/Provinces
            foreach (KeyValuePair<long, KingdomInstitution> kv in Infos)
            {
                KingdomInstitution info = kv.Value;
                Kingdom k = World.world.kingdoms.get(info.Id);
                if (k == null || k.data == null) continue;

                int tier = ComputeTier(info);
                changed |= EvaluateRealmInstitutionM2(k, info, tier, dy);
                RefreshCityCapBonus(k, info);
                SyncKingdomCitiesM2(k, info);
            }

            if (langChanged)
            {
                RefreshDisplayNames();
                changed = true;
            }
            else if (changed)
            {
                RefreshDisplayNames();
            }

            if (changed) StateVersion++;
            _lastSlowTickStateVersion = StateVersion;
        }

        // Preserve the six existing stage boundaries on small maps. On large
        // maps, process one subsystem at a time in the very same order.
        internal static bool YearInProgress { get { return _pendingYearlyStage > 0; } }
        public static void StepPendingYearlyStage()
        {
            if (_pendingYearlyStage <= 0 || !_ready || !TabletopConfig.EnableInstitutions) return;
            if (SmoothLoader.isLoading() || World.world == null || World.world.kingdoms == null) return;

            do
            {
                int stage = _pendingYearlyStage++;
                try { AdvanceYear(stage); }
                catch (Exception ex)
                {
                    Debug.LogWarning("[CK3TabletopMod] Yearly stage " + stage + " warning: " + ex.Message);
                }
                if (stage == 15)
                {
                    _pendingYearlyStage = _pendingYearlyDelta > 0 ? 1 : 0;
                    break;
                }
                if (ResidentWorld.Enabled || stage == 2 || stage == 4 || stage == 6 || stage == 8 || stage == 13)
                    break;
            } while (true);
        }

        private static void AdvanceYear(int stage)
        {
            switch (stage)
            {
                case 1:
                {
                    int dy = _pendingYearlyDelta > 0 ? _pendingYearlyDelta : 1;
                    _pendingYearlyDelta = 0;
                    for (int i = 0; i < Counties.Count; i++) if (Counties[i].HolderId != 0L) Counties[i].HoldYears += dy;
                    for (int i = 0; i < Marquessates.Count; i++) if (Marquessates[i].HolderId != 0L) Marquessates[i].HoldYears += dy;
                    for (int i = 0; i < Kingdoms.Count; i++) if (Kingdoms[i].HolderId != 0L) Kingdoms[i].HoldYears += dy;
                    for (int i = 0; i < Empires.Count; i++) if (Empires[i].HolderId != 0L) Empires[i].HoldYears += dy;
                    for (int i = 0; i < Hegemonies.Count; i++) if (Hegemonies[i].HolderId != 0L) Hegemonies[i].HoldYears += dy;
                    if (AdvanceDrift(dy))
                    {
                        RefreshDisplayNames();
                        StateVersion++;
                    }
                    break;
                }
                case 2: CK3TributarySystem.YearlyTick(); break;
                case 3: CK3PersonalDiplomacySystem.YearlyTick(); break;
                case 4: CK3UprisingEventSystem.YearlyTick(); break;
                case 5: CK3WarSystem.YearlyTick(); break;
                case 6: CK3DecreeSystem.YearlyTick(); break;
                case 7: CK3CourtDramaSystem.YearlyTick(); break;
                case 8: CK3GrandStrategyExtras.YearlyTick(); break;
                case 9: CK3KingdomArchive.SnapshotAllRealms(); break;
                case 10: CK3HistoryBookSystem.SampleCurrentYear(false); break;
                case 11: CK3DynastySystem.YearlyTick(); break;
                case 12: CK3WanguoMetaSystem.YearlyTick(); break;
                case 13: CK3NationalFlagSystem.YearlySyncFlagHistory(); break;
                case 14: CK3MapReplaySystem.CaptureSnapshotNow(false); break;
                case 15: CK3NationWikiSystem.SnapshotActiveWars(); break;
            }
        }

        private static void EnsureArraySizes()
        {
            if (_bestCountyCount.Length != Counties.Count)
            {
                _bestCountyCount = new int[Counties.Count];
                _bestCountyKid = new long[Counties.Count];
            }
            if (_bestMarqCount.Length != Marquessates.Count)
            {
                _bestMarqCount = new int[Marquessates.Count];
                _bestMarqKid = new long[Marquessates.Count];
            }
            if (_bestCount.Length != Duchies.Count)
            {
                _bestCount = new int[Duchies.Count];
                _bestKid = new long[Duchies.Count];
            }
            if (_bestKChild.Length != Kingdoms.Count)
            {
                _bestKChild = new int[Kingdoms.Count];
                _bestKKid = new long[Kingdoms.Count];
            }
            if (_bestEChild.Length != Empires.Count)
            {
                _bestEChild = new int[Empires.Count];
                _bestEKid = new long[Empires.Count];
            }
            if (_bestHChild.Length != Hegemonies.Count)
            {
                _bestHChild = new int[Hegemonies.Count];
                _bestHKid = new long[Hegemonies.Count];
            }
            if (_kingdomChildren.Length != Kingdoms.Count) _kingdomChildren = new int[Kingdoms.Count];
            if (_empireChildren.Length != Empires.Count) _empireChildren = new int[Empires.Count];
            if (_hegemonyChildren.Length != Hegemonies.Count) _hegemonyChildren = new int[Hegemonies.Count];
        }

        private static string DisambiguateWithDirection(string stem, float cx, float cy, HashSet<string> used)
        {
            if (string.IsNullOrEmpty(stem)) return string.Empty;
            if (!used.Contains(stem)) return stem;

            bool cjk = ContainsCjk(stem);
            float dx = cx - (_zw * 0.5f);
            float dy = cy - (_zh * 0.5f);
            string[] dirs = cjk
                ? (Mathf.Abs(dx) >= Mathf.Abs(dy)
                    ? (dx >= 0f ? new[] { "东", "北", "南", "西", "外" } : new[] { "西", "北", "南", "东", "外" })
                    : (dy >= 0f ? new[] { "北", "东", "西", "南", "外" } : new[] { "南", "东", "西", "北", "外" }))
                : (Mathf.Abs(dx) >= Mathf.Abs(dy)
                    ? (dx >= 0f ? new[] { "East ", "North ", "South ", "West ", "Outer " } : new[] { "West ", "North ", "South ", "East ", "Outer " })
                    : (dy >= 0f ? new[] { "North ", "East ", "West ", "South ", "Outer " } : new[] { "South ", "East ", "West ", "North ", "Outer " }));

            for (int i = 0; i < dirs.Length; i++)
            {
                string cand = dirs[i] + stem;
                if (!used.Contains(cand)) return cand;
            }
            return stem;
        }

        private static bool EmergentNaming()
        {
            bool changed = false;
            List<City> cities = World.world.cities != null ? World.world.cities.list : null;
            if (cities == null || cities.Count == 0) return false;

            // Quick exit if all six tiers are already fully named
            bool anyUnnamed = false;
            for (int i = 0; i < Counties.Count; i++) if (!Counties[i].Named) { anyUnnamed = true; break; }
            if (!anyUnnamed) for (int i = 0; i < Marquessates.Count; i++) if (!Marquessates[i].Named) { anyUnnamed = true; break; }
            if (!anyUnnamed) for (int i = 0; i < Duchies.Count; i++) if (!Duchies[i].Named) { anyUnnamed = true; break; }
            if (!anyUnnamed) for (int i = 0; i < Kingdoms.Count; i++) if (!Kingdoms[i].Named) { anyUnnamed = true; break; }
            if (!anyUnnamed) for (int i = 0; i < Empires.Count; i++) if (!Empires[i].Named) { anyUnnamed = true; break; }
            if (!anyUnnamed) for (int i = 0; i < Hegemonies.Count; i++) if (!Hegemonies[i].Named) { anyUnnamed = true; break; }
            if (!anyUnnamed) return false;

            HashSet<string> usedCounty = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> usedMarq = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> usedDuchy = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> usedKingdom = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> usedEmpire = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < Counties.Count; i++) if (Counties[i].Named) usedCounty.Add(Counties[i].Name);
            for (int i = 0; i < Marquessates.Count; i++) if (Marquessates[i].Named) usedMarq.Add(Marquessates[i].Name);
            for (int i = 0; i < Duchies.Count; i++) if (Duchies[i].Named) usedDuchy.Add(Duchies[i].Name);
            for (int i = 0; i < Kingdoms.Count; i++) if (Kingdoms[i].Named) usedKingdom.Add(Kingdoms[i].Name);
            for (int i = 0; i < Empires.Count; i++) if (Empires[i].Named) usedEmpire.Add(Empires[i].Name);

            // Bucket living civilized cities by de jure county / marquessate / duchy / kingdom / empire, sorted by population desc
            Dictionary<int, List<City>> countyCities = new Dictionary<int, List<City>>(128);
            Dictionary<int, List<City>> marqCities = new Dictionary<int, List<City>>(96);
            Dictionary<int, List<City>> duchyCities = new Dictionary<int, List<City>>(64);
            Dictionary<int, List<City>> kingdomCities = new Dictionary<int, List<City>>(32);
            Dictionary<int, List<City>> empireCities = new Dictionary<int, List<City>>(16);
            Dictionary<int, City> kingdomBestCapital = new Dictionary<int, City>(32);
            Dictionary<int, City> empireBestCapital = new Dictionary<int, City>(16);

            for (int i = 0; i < cities.Count; i++)
            {
                City c = cities[i];
                if (c == null || !c.isAlive()) continue;
                Kingdom k = c.kingdom;
                if (k == null || !k.isAlive() || !k.isCiv() || k.wild) continue;

                WorldTile ct = c.getTile();
                int ci = ct != null ? CountyIndexOfZone(ct.zone) : -1;
                if (ci >= 0 && ci < Counties.Count && !Counties[ci].Named)
                {
                    List<City> clist;
                    if (!countyCities.TryGetValue(ci, out clist)) { clist = new List<City>(2); countyCities[ci] = clist; }
                    clist.Add(c);
                }

                int mi = ct != null ? MarquessateIndexOfZone(ct.zone) : -1;
                if (mi >= 0 && mi < Marquessates.Count && !Marquessates[mi].Named)
                {
                    List<City> mlist;
                    if (!marqCities.TryGetValue(mi, out mlist)) { mlist = new List<City>(3); marqCities[mi] = mlist; }
                    mlist.Add(c);
                }

                int di, ki, ei;
                GetCityDeJure(c, out di, out ki, out ei);
                if (di < 0) continue;

                if (!Duchies[di].Named)
                {
                    List<City> list;
                    if (!duchyCities.TryGetValue(di, out list)) { list = new List<City>(4); duchyCities[di] = list; }
                    list.Add(c);
                }

                if (ki >= 0 && !Kingdoms[ki].Named)
                {
                    List<City> list;
                    if (!kingdomCities.TryGetValue(ki, out list)) { list = new List<City>(8); kingdomCities[ki] = list; }
                    list.Add(c);

                    if (c.isCapitalCity())
                    {
                        City prev;
                        if (!kingdomBestCapital.TryGetValue(ki, out prev) || k.countCities() > prev.kingdom.countCities() ||
                            (k.countCities() == prev.kingdom.countCities() && c.getPopulationPeople() > prev.getPopulationPeople()))
                        {
                            kingdomBestCapital[ki] = c;
                        }
                    }
                }

                if (ei >= 0 && !Empires[ei].Named)
                {
                    List<City> list;
                    if (!empireCities.TryGetValue(ei, out list)) { list = new List<City>(16); empireCities[ei] = list; }
                    list.Add(c);

                    if (c.isCapitalCity() && k.countCities() >= 3)
                    {
                        City prev;
                        if (!empireBestCapital.TryGetValue(ei, out prev) || k.countCities() > prev.kingdom.countCities() ||
                            (k.countCities() == prev.kingdom.countCities() && c.getPopulationPeople() > prev.getPopulationPeople()))
                        {
                            empireBestCapital[ei] = c;
                        }
                    }
                }
            }

            Comparison<City> byPopDesc = (a, b) => b.getPopulationPeople().CompareTo(a.getPopulationPeople());

            // 0. Counties (Tier 1 伯爵领/郡): keep valid Chinese city name, else Wanguo cultural wordlist!
            foreach (KeyValuePair<int, List<City>> kv in countyCities)
            {
                DeJureTitle ctTitle = Counties[kv.Key];
                if (ctTitle.Named) continue;
                kv.Value.Sort(byPopDesc);
                string chosen = PickCulturalTitleStem(kv.Value, TierCounty, kv.Key + 101L, usedCounty, ctTitle.Cx, ctTitle.Cy);
                if (!string.IsNullOrEmpty(chosen))
                {
                    ctTitle.Name = chosen;
                    ctTitle.Named = true;
                    usedCounty.Add(chosen);
                    changed = true;
                }
            }

            // 0B. Marquessates (Tier 1 侯爵领/大城): cultural march/city wordlist!
            foreach (KeyValuePair<int, List<City>> kv in marqCities)
            {
                DeJureTitle mTitle = Marquessates[kv.Key];
                if (mTitle.Named) continue;
                kv.Value.Sort(byPopDesc);
                string chosen = PickCulturalTitleStem(kv.Value, TierMarquessate, kv.Key + 211L, usedMarq, mTitle.Cx, mTitle.Cy);
                if (!string.IsNullOrEmpty(chosen))
                {
                    mTitle.Name = chosen;
                    mTitle.Named = true;
                    usedMarq.Add(chosen);
                    changed = true;
                }
            }

            // 1. Duchies: valid Chinese city stem or Wanguo cultural regional duchy wordlist!
            foreach (KeyValuePair<int, List<City>> kv in duchyCities)
            {
                DeJureTitle duchy = Duchies[kv.Key];
                if (duchy.Named) continue;
                kv.Value.Sort(byPopDesc);
                string chosen = PickCulturalTitleStem(kv.Value, TierDuchy, kv.Key + 307L, usedDuchy, duchy.Cx, duchy.Cy);
                if (!string.IsNullOrEmpty(chosen))
                {
                    duchy.Name = chosen;
                    duchy.Named = true;
                    usedDuchy.Add(chosen);
                    changed = true;
                }
            }

            // Fill any still-unnamed Marquessates whose parent Duchy is already named
            string[] dirZh = { "东", "西", "南", "北" };
            string[] dirEn = { "East ", "West ", "South ", "North " };
            for (int i = 0; i < Marquessates.Count; i++)
            {
                DeJureTitle mTitle = Marquessates[i];
                if (mTitle.Named || mTitle.Parent < 0 || mTitle.Parent >= Duchies.Count) continue;
                DeJureTitle pDuchy = Duchies[mTitle.Parent];
                if (!pDuchy.Named || string.IsNullOrEmpty(pDuchy.Name)) continue;
                float dx = mTitle.Cx - pDuchy.Cx, dy = mTitle.Cy - pDuchy.Cy;
                int dirIdx = Mathf.Abs(dx) >= Mathf.Abs(dy) ? (dx >= 0 ? 0 : 1) : (dy >= 0 ? 3 : 2);
                string cand = (ContainsCjk(pDuchy.Name) ? dirZh[dirIdx] : dirEn[dirIdx]) + pDuchy.Name;
                if (usedMarq.Contains(cand)) cand = pDuchy.Name + (ContainsCjk(pDuchy.Name) ? ("·" + (i % 9 + 1)) : (" " + (i % 9 + 1)));
                mTitle.Name = cand;
                mTitle.Named = true;
                usedMarq.Add(cand);
                changed = true;
            }

            // Fill any still-unnamed sub-counties whose parent Marquessate (or grandparent Duchy) is already named
            for (int i = 0; i < Counties.Count; i++)
            {
                DeJureTitle ctTitle = Counties[i];
                if (ctTitle.Named || ctTitle.Parent < 0 || ctTitle.Parent >= Marquessates.Count) continue;
                DeJureTitle pMarq = Marquessates[ctTitle.Parent];
                DeJureTitle pBase = (pMarq != null && pMarq.Named && !string.IsNullOrEmpty(pMarq.Name))
                    ? pMarq
                    : ((pMarq != null && pMarq.Parent >= 0 && pMarq.Parent < Duchies.Count) ? Duchies[pMarq.Parent] : null);
                if (pBase == null || !pBase.Named || string.IsNullOrEmpty(pBase.Name)) continue;
                float dx = ctTitle.Cx - pBase.Cx, dy = ctTitle.Cy - pBase.Cy;
                int dirIdx = Mathf.Abs(dx) >= Mathf.Abs(dy) ? (dx >= 0 ? 0 : 1) : (dy >= 0 ? 3 : 2);
                string cand = (ContainsCjk(pBase.Name) ? dirZh[dirIdx] : dirEn[dirIdx]) + pBase.Name;
                if (usedCounty.Contains(cand)) cand = pBase.Name + (ContainsCjk(pBase.Name) ? ("·" + (i % 9 + 1)) : (" " + (i % 9 + 1)));
                ctTitle.Name = cand;
                ctTitle.Named = true;
                usedCounty.Add(cand);
                changed = true;
            }

            // 2. De Jure Kingdoms: capital realm Chinese name first (once!), else Wanguo cultural kingdom stem!
            foreach (KeyValuePair<int, City> kv in kingdomBestCapital)
            {
                DeJureTitle dk = Kingdoms[kv.Key];
                if (dk.Named) continue;
                Kingdom k = kv.Value.kingdom;
                if (k == null || string.IsNullOrEmpty(k.name)) continue;
                string stem = StripTitleSuffix(k.name);
                if (!string.IsNullOrEmpty(stem) && ContainsCjk(stem) && !usedKingdom.Contains(stem))
                {
                    dk.Name = stem;
                    dk.Named = true;
                    usedKingdom.Add(stem);
                    changed = true;
                }
            }
            foreach (KeyValuePair<int, List<City>> kv in kingdomCities)
            {
                DeJureTitle dk = Kingdoms[kv.Key];
                if (dk.Named) continue;
                kv.Value.Sort(byPopDesc);
                string chosen = PickCulturalTitleStem(kv.Value, TierKingdom, kv.Key + 701L, usedKingdom, dk.Cx, dk.Cy);
                if (!string.IsNullOrEmpty(chosen))
                {
                    dk.Name = chosen;
                    dk.Named = true;
                    usedKingdom.Add(chosen);
                    changed = true;
                }
            }

            // 3. De Jure Empires (settled with >= 3 cities): capital Chinese name or Wanguo cultural empire stem!
            foreach (KeyValuePair<int, City> kv in empireBestCapital)
            {
                DeJureTitle de = Empires[kv.Key];
                if (de.Named) continue;
                List<City> ec;
                if (!empireCities.TryGetValue(kv.Key, out ec) || ec.Count < 3) continue;
                Kingdom k = kv.Value.kingdom;
                if (k == null || string.IsNullOrEmpty(k.name)) continue;
                string stem = StripTitleSuffix(k.name);
                if (!string.IsNullOrEmpty(stem) && ContainsCjk(stem) && !usedEmpire.Contains(stem))
                {
                    de.Name = stem;
                    de.Named = true;
                    usedEmpire.Add(stem);
                    changed = true;
                }
            }
            foreach (KeyValuePair<int, List<City>> kv in empireCities)
            {
                DeJureTitle de = Empires[kv.Key];
                if (de.Named || kv.Value.Count < 3) continue;
                kv.Value.Sort(byPopDesc);
                string chosen = PickCulturalTitleStem(kv.Value, TierEmpire, kv.Key + 1103L, usedEmpire, de.Cx, de.Cy);
                if (!string.IsNullOrEmpty(chosen))
                {
                    de.Name = chosen;
                    de.Named = true;
                    usedEmpire.Add(chosen);
                    changed = true;
                }
            }

            // 4. De Jure Hegemonies: named via cultural hegemony wordlist or strongest settled Empire inside each Hegemony!
            HashSet<string> usedHeg = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int h = 0; h < Hegemonies.Count; h++) if (Hegemonies[h].Named) usedHeg.Add(Hegemonies[h].Name);
            for (int h = 0; h < Hegemonies.Count; h++)
            {
                DeJureTitle dh = Hegemonies[h];
                if (dh.Named) continue;
                int bestE = -1, bestZ = 0;
                for (int e = 0; e < Empires.Count; e++)
                {
                    if (Empires[e].Parent == h && Empires[e].Named && Empires[e].ZoneCount > bestZ)
                    {
                        bestZ = Empires[e].ZoneCount;
                        bestE = e;
                    }
                }
                if (bestE >= 0)
                {
                    string stem = ContainsCjk(Empires[bestE].Name)
                        ? DisambiguateWithDirection(Empires[bestE].Name, dh.Cx, dh.Cy, usedHeg)
                        : CK3DynastySystem.GenerateCulturalDeJureStem(ResolveStyleForTitle(TierHegemony, h), TierHegemony, h + 1901L, usedHeg);
                    if (!string.IsNullOrEmpty(stem))
                    {
                        dh.Name = stem;
                        dh.Named = true;
                        usedHeg.Add(stem);
                        changed = true;
                    }
                }
            }

            return changed;
        }

        private static int ResolveStyleForCityList(List<City> sortedCities)
        {
            if (sortedCities != null)
            {
                for (int i = 0; i < sortedCities.Count; i++)
                {
                    City c = sortedCities[i];
                    if (c == null || !c.isAlive()) continue;
                    return CK3DynastySystem.GetOrAssignCultureNamingStyle(c.getCulture(), c.kingdom);
                }
            }
            return CK3DynastySystem.StyleWestern;
        }

        private static int ResolveStyleForTitle(int tier, int idx)
        {
            List<City> cs = GetCitiesInDeJureTitle(tier, idx);
            return ResolveStyleForCityList(cs);
        }

        private static string PickCulturalTitleStem(List<City> sortedCities, int tier, long seed, HashSet<string> used, float cx, float cy)
        {
            // Keep existing non-ASCII Chinese/custom city name for County/Duchy when unique
            if (tier <= TierDuchy && sortedCities != null)
            {
                for (int i = 0; i < sortedCities.Count; i++)
                {
                    City c = sortedCities[i];
                    if (c == null || string.IsNullOrEmpty(c.name)) continue;
                    string stem = StripTitleSuffix(c.name);
                    if (!string.IsNullOrEmpty(stem) && ContainsCjk(stem) && !used.Contains(stem))
                        return stem;
                }
            }

            // Otherwise generate an authentic Wanguo cultural stem matching the dominant culture of the region!
            int style = ResolveStyleForCityList(sortedCities);
            return CK3DynastySystem.GenerateCulturalDeJureStem(style, tier, seed, used);
        }

        /// <summary>
        /// Smoothly upgrades any legacy ASCII-gibberish De Jure titles on loaded random worlds using Wanguo cultural wordlists.
        /// Preserves all existing valid Chinese / custom historical names untouched.
        /// </summary>
        private static void SmoothAsciiDeJureNamesOnLoad()
        {
            if (!_ready || !TabletopConfig.Enabled) return;
            try
            {
                SmoothAsciiTierList(Counties, TierCounty, 101L);
                SmoothAsciiTierList(Marquessates, TierMarquessate, 211L);
                SmoothAsciiTierList(Duchies, TierDuchy, 307L);
                SmoothAsciiTierList(Kingdoms, TierKingdom, 701L);
                SmoothAsciiTierList(Empires, TierEmpire, 1103L);
                SmoothAsciiTierList(Hegemonies, TierHegemony, 1901L);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3TabletopMod] SmoothAsciiDeJureNamesOnLoad warning: " + ex.Message);
            }
        }

        private static void SmoothAsciiTierList(List<DeJureTitle> list, int tier, long seedBase)
        {
            if (list == null || list.Count == 0) return;
            bool anyAscii = false;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Named && !string.IsNullOrEmpty(list[i].Name) && !ContainsCjk(list[i].Name))
                {
                    anyAscii = true;
                    break;
                }
            }
            if (!anyAscii) return;

            HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Named && ContainsCjk(list[i].Name)) used.Add(list[i].Name);
            }
            for (int i = 0; i < list.Count; i++)
            {
                DeJureTitle t = list[i];
                if (!t.Named || string.IsNullOrEmpty(t.Name) || ContainsCjk(t.Name)) continue;
                int style = ResolveStyleForTitle(tier, i);
                string nm = CK3DynastySystem.GenerateCulturalDeJureStem(style, tier, seedBase + i, used);
                if (!string.IsNullOrEmpty(nm)) t.Name = nm;
            }
        }

        private static string PickUniqueCityStem(List<City> sortedCities, HashSet<string> used, float cx, float cy)
        {
            string fallback = string.Empty;
            for (int i = 0; i < sortedCities.Count; i++)
            {
                City c = sortedCities[i];
                if (c == null || string.IsNullOrEmpty(c.name)) continue;
                string stem = StripTitleSuffix(c.name);
                if (string.IsNullOrEmpty(stem)) continue;
                if (string.IsNullOrEmpty(fallback)) fallback = stem;
                if (!used.Contains(stem)) return stem;
            }
            return string.IsNullOrEmpty(fallback) ? string.Empty : DisambiguateWithDirection(fallback, cx, cy, used);
        }

        private static bool AdvanceDrift(int years)
        {
            bool changed = false;
            for (int d = 0; d < Duchies.Count; d++)
            {
                DeJureTitle duchy = Duchies[d];
                if (duchy.HolderId == 0L) continue;
                duchy.HoldYears += years;
                if (duchy.HoldYears < DriftYears) continue;

                KingdomInstitution hi;
                if (!Infos.TryGetValue(duchy.HolderId, out hi)) continue;
                int core = hi.CoreKingdom;
                if (core < 0 || core >= Kingdoms.Count || core == duchy.Parent) continue;

                duchy.Parent = core;
                duchy.HoldYears = 0;
                changed = true;
                LogDrift(duchy, Kingdoms[core], hi.Name);
            }
            return changed;
        }

        private static void LogDrift(DeJureTitle duchy, DeJureTitle newKingdom, string holderName)
        {
            try
            {
                WorldLogAsset asset = AssetManager.world_log_library != null ? AssetManager.world_log_library.get("ck3_dejure_drift") : null;
                if (asset == null) return;
                string duchyName = duchy.Named ? ComposeTitle(duchy.Name, TierDuchy) : WildernessLabel();
                string kingName = newKingdom.Named ? ComposeTitle(newKingdom.Name, TierKingdom) : WildernessLabel();
                new WorldLogMessage(asset, duchyName, kingName, holderName).add();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3TabletopMod] De jure drift log failed: " + ex.Message);
            }
        }

        // =====================================================================
        // Tier & government rules
        // =====================================================================

        private static int ComputeTier(KingdomInstitution info)
        {
            // Strict authentic CK3 6-tier rule:
            // Realm Rank comes EXCLUSIVELY from actually held De Jure Titles (or explicit Primary Title)!
            // 0 County -> 1 Marquessate -> 2 Duchy -> 3 Kingdom -> 4 Empire -> 5 Hegemony
            if (info == null) return TierCounty;
            int tier = TierCounty;
            if (info.HeldMarquessates >= 1) tier = TierMarquessate;
            if (info.HeldDuchies >= 1) tier = TierDuchy;
            if (info.HeldKingdoms >= 1) tier = TierKingdom;
            if (info.HeldEmpires >= 1) tier = TierEmpire;
            if (info.HeldHegemonies >= 1) tier = TierHegemony;
            if (info.PrimaryTitleTier >= TierCounty) tier = info.PrimaryTitleTier;
            return tier;
        }

        private static bool HasCultureTrait(Kingdom k, string trait)
        {
            Culture c = k.getCulture();
            return c != null && c.hasTrait(trait);
        }

        private static uint HashGovSeed(long kingdomId, long cultureId)
        {
            unchecked
            {
                ulong v = (ulong)(kingdomId * 2654435761L) ^ ((ulong)cultureId * 2246822519UL) ^ 0x9E3779B97F4A7C15UL;
                v ^= v >> 33;
                v *= 0xff51afd7ed558ccdUL;
                v ^= v >> 33;
                return (uint)v;
            }
        }

        private static bool IsSteppeOrDesertTile(TileTypeBase tt)
        {
            if (tt == null) return false;
            if (tt.sand) return true;
            string id = tt.id;
            if (string.IsNullOrEmpty(id)) return false;
            return id.IndexOf("desert", StringComparison.Ordinal) >= 0 ||
                   id.IndexOf("savanna", StringComparison.Ordinal) >= 0;
        }

        private static float ComputeCoastalCityRatio(Kingdom k)
        {
            if (k == null || k.cities == null || k.cities.Count == 0) return 0.0f;
            int total = 0;
            int coastal = 0;
            for (int i = 0; i < k.cities.Count; i++)
            {
                City c = k.cities[i];
                if (c == null || !c.isAlive()) continue;
                total++;
                bool hasCoast = false;
                List<TileZone> zs = c.zones;
                if (zs != null)
                {
                    for (int j = 0; j < zs.Count; j++)
                    {
                        if (zs[j] != null && zs[j].tiles_with_liquid > 8) { hasCoast = true; break; }
                    }
                }
                if (hasCoast) coastal++;
            }
            return total > 0 ? ((float)coastal / total) : 0.0f;
        }

        /// <summary>
        /// Phase 7.5 (#85): Multi-factor diverse government classifier (NEVER judges Celestial solely from localized CJK text!).
        /// Combines tier development, culture traits, coastal maritime share, steppe/desert ecology, royal clan presence,
        /// and deterministic realm/culture hashing so every map exhibits rich CK3 political diversity!
        /// </summary>
        private static int ComputeGov(Kingdom k, KingdomInstitution info, int tier)
        {
            Culture cult = k.getCulture();
            long cultId = cult != null ? cult.id : 0L;
            uint roll = HashGovSeed(k.id, cultId) % 100u;

            bool roads = HasCultureTrait(k, "roads");
            bool diplomatic = HasCultureTrait(k, "diplomatic_ascension");
            bool golden = HasCultureTrait(k, "golden_rule");
            bool warrior = HasCultureTrait(k, "warriors_ascension");
            bool fames = HasCultureTrait(k, "fames_crown");

            City cap = k.capital;
            WorldTile capTile = cap != null ? cap.getTile() : null;
            bool steppeCap = IsSteppeOrDesertTile(capTile != null ? capTile.Type : null);
            float coastalRatio = ComputeCoastalCityRatio(k);

            // 1. Early realms (Barony / County)
            if (tier <= TierCounty)
            {
                if (steppeCap) return GovNomad;
                if (diplomatic && coastalRatio >= 0.5f) return GovRepublic;
                return GovTribal;
            }

            // 2. Steppe/Desert horse-lords
            if (steppeCap && info.Cities <= 18)
            {
                return roll < 70u ? GovNomad : GovClan;
            }

            // 3. Maritime / Merchant Republics
            if (diplomatic || (golden && coastalRatio >= 0.45f) ||
                (info.Cities <= 14 && coastalRatio >= 0.65f && roll < 38u))
            {
                return GovRepublic;
            }

            // 4. Clan / Dynastic warrior states
            if (warrior || fames || (k.data.royal_clan_id > 0L && info.Cities <= 16 && roll >= 38u && roll < 60u))
            {
                if (tier >= TierEmpire && roads && roll >= 52u) return GovAdministrative;
                return GovClan;
            }

            // 5. Mature Marquessates, Duchies, Kingdoms, Empires & Hegemonies: diverse split across Feudal / Administrative / Celestial
            int cultStyle = cult != null ? CK3DynastySystem.GetOrAssignCultureNamingStyle(cult, null) : -1;
            bool eastAsianDesk = cultStyle >= 0
                ? (cultStyle == CK3DynastySystem.StyleHuaxia || cultStyle == CK3DynastySystem.StyleJapanese || cultStyle == CK3DynastySystem.StyleSeAsia)
                : (TabletopConfig.Theme == TabletopTheme.EastAsianTGP);

            if (tier == TierMarquessate || tier == TierDuchy)
            {
                if (roads && roll < 22u) return GovAdministrative;
                if (roll >= 85u && eastAsianDesk) return GovCelestial;
                return GovFeudal;
            }

            if (tier == TierKingdom)
            {
                uint adminCut = roads ? 34u : 22u;
                uint celCut = adminCut + (eastAsianDesk ? 18u : 10u);
                if (roll < adminCut) return GovAdministrative;
                if (roll < celCut) return GovCelestial;
                return GovFeudal;
            }

            // TierEmpire & TierHegemony: grand bureaucratic / feudal / celestial empires coexist!
            uint empAdminCut = roads ? 42u : 32u;
            uint empCelCut = empAdminCut + (eastAsianDesk ? 34u : 22u);
            if (roll < empAdminCut) return GovAdministrative;
            if (roll < empCelCut) return GovCelestial;
            return GovFeudal;
        }

        // =====================================================================
        // M2: From-0 Evolution, Authority, Mandate, Provinces & God Interventions
        // =====================================================================

        private static bool EvaluateRealmInstitutionM2(Kingdom k, KingdomInstitution info, int tier, int yearsElapsed)
        {
            bool changed = false;
            int ageYears = Date.getYearsSince(k.data.created_time);

            bool govManual;
            k.data.get("ck3_gov_manual", out govManual, false);
            int savedGov;
            k.data.get("ck3_gov", out savedGov, -1);
            int savedAuth;
            k.data.get("ck3_crown_auth", out savedAuth, -1);
            int savedLaw;
            k.data.get("ck3_succ_law", out savedLaw, -1);
            int savedMandate;
            k.data.get("ck3_mandate", out savedMandate, -1);

            bool firstInit = (savedGov < 0 || savedAuth < 0 || savedMandate < 0);
            int gov;
            int auth;
            int law;
            int mandate;

            if (firstInit)
            {
                // Newly founded 1-city civs strictly begin as Tribal (or Nomad in desert/savanna) with CrownAuth=0!
                if (info.Cities <= 1 && ageYears < 8)
                {
                    City cap = k.capital;
                    WorldTile capT = cap != null ? cap.getTile() : null;
                    gov = IsSteppeOrDesertTile(capT != null ? capT.Type : null) ? GovNomad : GovTribal;
                    auth = 0;
                    mandate = 65;
                }
                else
                {
                    gov = savedGov >= 0 ? savedGov : ComputeGov(k, info, tier);
                    auth = savedAuth >= 0 ? Mathf.Clamp(savedAuth, 0, 3) : ComputeInitialCrownAuth(gov, info, ageYears);
                    mandate = savedMandate >= 0 ? Mathf.Clamp(savedMandate, 0, 100) : ComputeInitialMandate(k, info);
                }
                law = (savedLaw >= 0 && savedLaw < SuccLawCount) ? savedLaw : DefaultSuccLawForGov(gov, auth);
                changed = true;
            }
            else
            {
                gov = savedGov;
                auth = Mathf.Clamp(savedAuth, 0, 3);
                law = (savedLaw >= 0 && savedLaw < SuccLawCount) ? savedLaw : DefaultSuccLawForGov(gov, auth);
                mandate = Mathf.Clamp(savedMandate, 0, 100);

                // Yearly evolution & mandate drift
                if (yearsElapsed > 0)
                {
                    int deltaMandate = 0;
                    if (k.hasKing() && k.king != null && k.king.isAlive()) deltaMandate += 1;
                    else deltaMandate -= 3;

                    if (k.hasEnemies()) deltaMandate -= 2;
                    else deltaMandate += 1;

                    if (IsFeudalLikeGov(gov) && info.DomainCount > GetDomainLimit(info))
                    {
                        deltaMandate -= 2;
                    }
                    if (info.Cities >= 4 && info.HeldDuchies > 0) deltaMandate += 1;
                    if (law == SuccPrimogeniture) deltaMandate += 1;

                    int nextMandate = Mathf.Clamp(mandate + deltaMandate * Math.Min(yearsElapsed, 5), 0, 100);
                    if (nextMandate != mandate) { mandate = nextMandate; changed = true; }

                    // Natural Crown Authority maturation (respecting manual lock)
                    if (!govManual)
                    {
                        int desiredAuth = ComputeNaturalCrownAuth(gov, info, ageYears, mandate);
                        if (desiredAuth > auth && mandate >= 55 && ageYears >= 15)
                        {
                            auth++;
                            if (gov == GovFeudal && auth >= 2 && law == SuccPartition) law = SuccPrimogeniture;
                            changed = true;
                        }
                        else if (mandate < 22 && auth > 0)
                        {
                            auth--;
                            changed = true;
                        }

                        // From-0 Government Evolution: Tribal -> Feudal/Clan/Republic/Nomad -> Admin/Celestial!
                        int evolvedGov = TryEvolveGovernment(k, info, tier, gov, auth, ageYears, mandate);
                        if (evolvedGov != gov)
                        {
                            int oldGov = gov;
                            gov = evolvedGov;
                            law = DefaultSuccLawForGov(gov, auth);
                            LogGovReform(k.name, oldGov, gov);
                            changed = true;
                        }
                    }
                }
            }

            if (tier != info.Tier || gov != info.Gov || auth != info.CrownAuth || law != info.SuccLaw ||
                mandate != info.Mandate || govManual != info.GovManual)
            {
                info.Tier = tier;
                info.Gov = gov;
                info.CrownAuth = auth;
                info.SuccLaw = law;
                info.Mandate = mandate;
                info.GovManual = govManual;
                info.MapLabel = info.Name + " · " + GovLabel(gov);

                k.data.set("ck3_tier", tier);
                k.data.set("ck3_gov", gov);
                k.data.set("ck3_crown_auth", auth);
                k.data.set("ck3_succ_law", law);
                k.data.set("ck3_mandate", mandate);
                k.data.set("ck3_gov_manual", govManual);
                changed = true;
            }

            // Keep architectural style strictly unified with Culture NamingStyle (respecting manual / bookmark override!)
            bool archManual;
            k.data.get("ck3_arch_manual", out archManual, false);
            int savedArch;
            k.data.get("ck3_arch_style", out savedArch, -1);
            int arch;
            if (archManual && savedArch >= 0 && savedArch < ArchStyleCount)
            {
                arch = savedArch;
            }
            else if (k.getCulture() != null && k.getCulture().data != null)
            {
                arch = CK3DynastySystem.NamingStyleToArchStyle(CK3DynastySystem.GetOrAssignCultureNamingStyle(k.getCulture(), null));
            }
            else
            {
                arch = (savedArch >= 0 && savedArch < ArchStyleCount) ? savedArch : ComputeDefaultArchStyle(k, info);
            }
            if (arch != info.ArchStyle)
            {
                info.ArchStyle = arch;
                k.data.set("ck3_arch_style", arch);
            }
            return changed;
        }

        private static int ComputeInitialCrownAuth(int gov, KingdomInstitution info, int ageYears)
        {
            if (gov == GovTribal) return info.Cities >= 3 ? 1 : 0;
            if (IsBureaucraticGov(gov)) return info.Cities >= 14 ? 3 : 2;
            if (info.Cities >= 12 && ageYears >= 40) return 2;
            if (info.Cities >= 4) return 1;
            return 0;
        }

        private static int ComputeInitialMandate(Kingdom k, KingdomInstitution info)
        {
            int m = 66;
            if (k.hasKing()) m += 6;
            if (info.Cities >= 6) m += 6;
            if (k.hasEnemies()) m -= 8;
            return Mathf.Clamp(m, 35, 92);
        }

        private static int ComputeNaturalCrownAuth(int gov, KingdomInstitution info, int ageYears, int mandate)
        {
            if (mandate < 30) return 0;
            if (gov == GovTribal) return info.Cities >= 3 ? 1 : 0;
            if (info.Cities >= 16 && ageYears >= 70 && mandate >= 70) return 3;
            if (info.Cities >= 8 && ageYears >= 35 && mandate >= 58) return 2;
            if (info.Cities >= 4 && ageYears >= 15) return 1;
            return 0;
        }

        private static int TryEvolveGovernment(Kingdom k, KingdomInstitution info, int tier, int curGov, int auth, int ageYears, int mandate)
        {
            if (curGov == GovTribal)
            {
                if (info.Cities >= 3 || info.Pop >= 120 || ageYears >= 25)
                {
                    int next = ComputeGov(k, info, Math.Max(tier, TierDuchy));
                    if (next != GovTribal) return next;
                    return GovFeudal;
                }
                return GovTribal;
            }

            if ((curGov == GovFeudal || curGov == GovClan) &&
                info.Cities >= 8 && auth >= 2 && mandate >= 60 &&
                (HasCultureTrait(k, "roads") || ageYears >= 60))
            {
                Culture kc = k.getCulture();
                uint r = HashGovSeed(k.id, kc != null ? kc.id : 0L) % 100u;
                int cs = kc != null ? CK3DynastySystem.GetOrAssignCultureNamingStyle(kc, null) : -1;
                bool eastAsian = cs >= 0
                    ? (cs == CK3DynastySystem.StyleHuaxia || cs == CK3DynastySystem.StyleJapanese || cs == CK3DynastySystem.StyleSeAsia)
                    : (TabletopConfig.Theme == TabletopTheme.EastAsianTGP);
                if (r < (eastAsian ? 52u : 35u)) return GovCelestial;
                return GovAdministrative;
            }

            return curGov;
        }

        private static void SyncKingdomCitiesM2(Kingdom k, KingdomInstitution info)
        {
            info.DomainCount = 0;
            info.VassalCount = 0;
            info.ProvinceCount = 0;
            info.CivicCount = 0;
            info.MilitaryCount = 0;
            info.MetroCount = 0;

            List<City> cities = k.cities;
            if (cities == null || cities.Count == 0) return;

            int domainLimit = GetDomainLimit(info);
            bool bureau = IsBureaucraticGov(info.Gov);
            bool feudal = IsFeudalLikeGov(info.Gov);

            // Count existing domain cities so automatic assignment stays within limit
            int domainSoFar = 0;
            for (int i = 0; i < cities.Count; i++)
            {
                City c = cities[i];
                if (c == null || !c.isAlive() || c.data == null) continue;
                bool isCap = c.isCapitalCity();
                bool manualFief;
                c.data.get("ck3_fief_manual", out manualFief, false);
                bool manualProv;
                c.data.get("ck3_prov_manual", out manualProv, false);

                int oldFief;
                c.data.get("ck3_fief_mode", out oldFief, -1);
                int fief = oldFief;
                if (!manualFief)
                {
                    if (isCap) fief = FiefDomain;
                    else if (bureau) fief = FiefAdminProvince;
                    else if (feudal) fief = (domainSoFar < domainLimit) ? FiefDomain : FiefFeudalVassal;
                    else fief = FiefDomain;
                    if (fief != oldFief) c.data.set("ck3_fief_mode", fief);
                }
                if (fief == FiefDomain) domainSoFar++;

                // Bind hereditary vassal clan when a feudal vassal city has a leader with a clan
                if (fief == FiefFeudalVassal && c.hasLeader() && c.leader != null && c.leader.hasClan() && c.leader.clan != null)
                {
                    long vClan;
                    c.data.get("ck3_vassal_clan_id", out vClan, -1L);
                    if (vClan <= 0L)
                    {
                        c.data.set("ck3_vassal_clan_id", c.leader.clan.id);
                    }
                }
                // Track last governor clan for non-hereditary bureaucracy enforcement
                if (fief == FiefAdminProvince && c.hasLeader() && c.leader != null && c.leader.hasClan() && c.leader.clan != null)
                {
                    long oldGovClan;
                    c.data.get("ck3_last_gov_clan_id", out oldGovClan, -1L);
                    if (oldGovClan != c.leader.clan.id) c.data.set("ck3_last_gov_clan_id", c.leader.clan.id);
                }

                int oldProv;
                c.data.get("ck3_prov_type", out oldProv, -1);
                int prov = oldProv;
                if (!manualProv || prov < 0 || prov >= ProvTypeCount)
                {
                    if (isCap) prov = ProvMetropolitan;
                    else if (IsBorderCity(c, k)) prov = ProvMilitary;
                    else if (c.getPopulationPeople() >= 35) prov = ProvCivic;
                    else prov = ProvStandard;
                    if (prov != oldProv) c.data.set("ck3_prov_type", prov);
                }

                if (fief == FiefDomain) info.DomainCount++;
                else if (fief == FiefFeudalVassal) info.VassalCount++;
                else if (fief == FiefAdminProvince) info.ProvinceCount++;

                if (prov == ProvMetropolitan) info.MetroCount++;
                else if (prov == ProvCivic) info.CivicCount++;
                else if (prov == ProvMilitary) info.MilitaryCount++;
            }
        }

        private static bool IsBorderCity(City c, Kingdom owner)
        {
            if (c == null || c.neighbour_zones == null) return false;
            foreach (TileZone nz in c.neighbour_zones)
            {
                if (nz != null && nz.city != null && nz.city.kingdom != null && nz.city.kingdom != owner)
                {
                    return true;
                }
            }
            return false;
        }

        public static void LogGovReform(string kingdomName, int oldGov, int newGov)
        {
            try
            {
                WorldLogAsset asset = AssetManager.world_log_library != null ? AssetManager.world_log_library.get("ck3_gov_reform") : null;
                if (asset == null) return;
                new WorldLogMessage(asset, kingdomName, GovLabel(oldGov), GovLabel(newGov)).add();
            }
            catch (Exception ex) { Debug.LogWarning("[CK3TabletopMod] Gov reform log failed: " + ex.Message); }
        }

        public static void LogPartitionSplit(string parentKingdom, string newKingdom, string heirName)
        {
            try
            {
                WorldLogAsset asset = AssetManager.world_log_library != null ? AssetManager.world_log_library.get("ck3_partition_split") : null;
                if (asset == null) return;
                new WorldLogMessage(asset, parentKingdom, newKingdom, heirName).add();
            }
            catch (Exception ex) { Debug.LogWarning("[CK3TabletopMod] Partition split log failed: " + ex.Message); }
        }

        // ---- God Intervention APIs (used by CK3InstitutionPanelUI) ----

        public static void GodSetGovernment(Kingdom k, int gov, bool manual)
        {
            if (k == null || k.data == null) return;
            gov = Mathf.Clamp(gov, 0, GovZh.Length - 1);
            KingdomInstitution info = GetInfo(k);
            int oldGov = info != null ? info.Gov : gov;
            k.data.set("ck3_gov_manual", manual);
            k.data.set("ck3_gov", gov);
            int auth = info != null ? info.CrownAuth : 1;
            int law = DefaultSuccLawForGov(gov, auth);
            k.data.set("ck3_succ_law", law);
            if (info != null)
            {
                info.GovManual = manual;
                info.Gov = gov;
                info.SuccLaw = law;
                info.MapLabel = info.Name + " · " + GovLabel(gov);
                RefreshCityCapBonus(k, info);
                SyncKingdomCitiesM2(k, info);
            }
            if (oldGov >= 0 && oldGov != gov) LogGovReform(k.name, oldGov, gov);
            StateVersion++;
            if (PaperMapRenderer.Instance != null) PaperMapRenderer.Instance.ForcePoliticalRefresh();
            if (CK3MapNameRenderer.Instance != null) CK3MapNameRenderer.Instance.MarkInstitutionsDirty();
        }

        public static void GodRestoreAutoGov(Kingdom k)
        {
            if (k == null || k.data == null) return;
            k.data.set("ck3_gov_manual", false);
            KingdomInstitution info = GetInfo(k);
            if (info != null)
            {
                info.GovManual = false;
                int autoGov = ComputeGov(k, info, info.Tier >= 0 ? info.Tier : ComputeTier(info));
                info.Gov = autoGov;
                k.data.set("ck3_gov", autoGov);
                info.MapLabel = info.Name + " · " + GovLabel(autoGov);
                RefreshCityCapBonus(k, info);
                SyncKingdomCitiesM2(k, info);
            }
            StateVersion++;
            if (PaperMapRenderer.Instance != null) PaperMapRenderer.Instance.ForcePoliticalRefresh();
            if (CK3MapNameRenderer.Instance != null) CK3MapNameRenderer.Instance.MarkInstitutionsDirty();
        }

        public static void GodSetCrownAuthority(Kingdom k, int auth)
        {
            if (k == null || k.data == null) return;
            auth = Mathf.Clamp(auth, 0, 3);
            k.data.set("ck3_crown_auth", auth);
            KingdomInstitution info = GetInfo(k);
            if (info != null)
            {
                info.CrownAuth = auth;
                RefreshCityCapBonus(k, info);
                SyncKingdomCitiesM2(k, info);
            }
            StateVersion++;
        }

        public static void GodSetSuccessionLaw(Kingdom k, int law)
        {
            if (k == null || k.data == null) return;
            law = Mathf.Clamp(law, 0, SuccLawCount - 1);
            k.data.set("ck3_succ_law", law);
            KingdomInstitution info = GetInfo(k);
            if (info != null)
            {
                info.SuccLaw = law;
                RefreshCityCapBonus(k, info);
            }
            CK3SuccessionPatches.ClearPreviewCache();
            StateVersion++;
        }

        public static void GodSetCityProvType(City c, int provType)
        {
            if (c == null || c.data == null) return;
            provType = Mathf.Clamp(provType, 0, ProvTypeCount - 1);
            c.data.set("ck3_prov_type", provType);
            c.data.set("ck3_prov_manual", true);
            KingdomInstitution info = GetInfo(c.kingdom);
            if (info != null) SyncKingdomCitiesM2(c.kingdom, info);
            StateVersion++;
        }

        public static bool GodAppointNewGovernor(City c)
        {
            if (c == null || c.isRekt() || c.kingdom == null || !c.kingdom.isCiv()) return false;
            long prevClan = (c.hasLeader() && c.leader != null && c.leader.hasClan() && c.leader.clan != null)
                ? c.leader.clan.id
                : GetCityLastGovClanId(c);
            Actor oldLeader = c.leader;
            if (c.hasLeader()) c.removeLeader();

            Actor best = FindBestMeritocraticOfficial(c.kingdom, prevClan, oldLeader);
            if (best == null) best = FindBestMeritocraticOfficial(c.kingdom, -1L, oldLeader);
            if (best == null) return false;

            if (best.city != c) best.stopBeingWarrior();
            best.joinCity(c);
            c.setLeader(best, true);
            c.data.set("ck3_fief_mode", FiefAdminProvince);
            c.data.set("ck3_fief_manual", true);
            if (best.hasClan() && best.clan != null) SetCityLastGovClanId(c, best.clan.id);
            StateVersion++;
            return true;
        }

        public static bool GodEnfeoffHereditaryVassal(City c)
        {
            if (c == null || c.isRekt() || c.kingdom == null || !c.kingdom.isCiv() || c.isCapitalCity()) return false;
            c.data.set("ck3_fief_mode", FiefFeudalVassal);
            c.data.set("ck3_fief_manual", true);
            if (c.hasLeader() && c.leader != null)
            {
                if (!c.leader.hasClan() && World.world.clans != null)
                {
                    World.world.clans.newClan(c.leader, true);
                }
                if (c.leader.hasClan() && c.leader.clan != null)
                {
                    c.data.set("ck3_vassal_clan_id", c.leader.clan.id);
                }
            }
            KingdomInstitution info = GetInfo(c.kingdom);
            if (info != null) SyncKingdomCitiesM2(c.kingdom, info);
            StateVersion++;
            return true;
        }

        public static Actor FindBestMeritocraticOfficial(Kingdom k, long forbiddenClanId, Actor excludeActor)
        {
            if (k == null || k.cities == null) return null;
            Actor best = null;
            float bestScore = -1.0f;
            for (int ci = 0; ci < k.cities.Count; ci++)
            {
                City city = k.cities[ci];
                if (city == null || !city.isAlive() || city.units == null) continue;
                for (int ui = 0; ui < city.units.Count; ui++)
                {
                    Actor u = city.units[ui];
                    if (u == null || !u.isAlive() || u == excludeActor) continue;
                    if (u.isKing() || u.isCityLeader() || !u.is_profession_citizen) continue;
                    if (forbiddenClanId > 0L && u.hasClan() && u.clan != null && u.clan.id == forbiddenClanId) continue;

                    float score = u.diplomacy * 2.2f + u.intelligence * 2.2f + u.stewardship * 1.4f + u.warfare * 0.6f + Mathf.Min(u.getAge(), 60) * 0.12f;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = u;
                    }
                }
            }
            return best;
        }

        // =====================================================================
        // Native LoyaltyLibrary integration
        // =====================================================================

        public static int CalcLoyalty(City c, bool rightful)
        {
            if (!_ready || !TabletopConfig.EnableInstitutions || c == null) return 0;
            Kingdom k = c.kingdom;
            if (k == null || !k.isCiv()) return 0;

            KingdomInstitution info;
            if (!Infos.TryGetValue(k.id, out info) || info.CoreKingdom < 0) return 0;

            int di, ki, ei;
            GetCityDeJure(c, out di, out ki, out ei);
            if (di < 0 || ki < 0) return 0;

            bool sameKingdom = ki == info.CoreKingdom;
            if (rightful) return sameKingdom ? 15 : 0;
            if (sameKingdom) return 0;

            bool sameEmpire = ei >= 0 && ei == info.CoreEmpire;
            if (info.Tier >= TierEmpire && sameEmpire) return 0;

            // Drift progress: the longer a realm holds foreign de jure land, the weaker the unrest (linear 0..60 years)
            DeJureTitle duchy = Duchies[di];
            float progress = duchy.HolderId == k.id ? Mathf.Clamp01(duchy.HoldYears / (float)DriftYears) : 0.0f;
            float penalty = 20.0f * (1.0f - progress);
            if (info.Tier >= TierEmpire) penalty *= 0.5f;
            if (sameEmpire) penalty *= 0.4f;
            return -Mathf.RoundToInt(penalty);
        }

        public static int CalcGovAuthorityLoyalty(City c)
        {
            if (!_ready || !TabletopConfig.EnableInstitutions || c == null || c.isCapitalCity()) return 0;
            KingdomInstitution info = GetInfo(c.kingdom);
            if (info == null || info.Gov < 0) return 0;

            if (IsFeudalLikeGov(info.Gov))
            {
                if (info.CrownAuth >= 3) return -16;
                if (info.CrownAuth == 2) return -8;
                return 0;
            }
            if (IsBureaucraticGov(info.Gov))
            {
                if (info.CrownAuth >= 3) return 12;
                if (info.CrownAuth == 2) return 6;
                return 0;
            }
            return 0;
        }

        public static int CalcDomainOverLoyalty(City c)
        {
            if (!_ready || !TabletopConfig.EnableInstitutions || c == null || c.isCapitalCity()) return 0;
            KingdomInstitution info = GetInfo(c.kingdom);
            if (info == null || !IsFeudalLikeGov(info.Gov)) return 0;
            int excess = info.DomainCount - GetDomainLimit(info);
            if (excess <= 0) return 0;
            return -Math.Min(24, excess * 8);
        }

        public static int CalcMandateCrisisLoyalty(City c)
        {
            if (!_ready || !TabletopConfig.EnableInstitutions || c == null || c.isCapitalCity()) return 0;
            KingdomInstitution info = GetInfo(c.kingdom);
            if (info == null || !IsBureaucraticGov(info.Gov)) return 0;
            if (info.Mandate >= 30) return 0;
            int prov = GetCityProvType(c);
            return prov == ProvMilitary ? -35 : -20;
        }

        private static bool _loyaltyRegistered;
        private static bool _logRegistered;

        public static void TryRegisterNativeHooks()
        {
            if (!_loyaltyRegistered && AssetManager.loyalty_library != null && AssetManager.loyalty_library.list != null)
            {
                try
                {
                    AssetManager.loyalty_library.add(new LoyaltyAsset
                    {
                        id = "ck3_dejure_rightful",
                        translation_key = "ck3_loyalty_dejure_rightful",
                        calc = delegate (City pCity) { return CalcLoyalty(pCity, true); }
                    });
                    AssetManager.loyalty_library.add(new LoyaltyAsset
                    {
                        id = "ck3_dejure_foreign",
                        translation_key = "ck3_loyalty_dejure_foreign",
                        translation_key_negative = "ck3_loyalty_dejure_foreign",
                        calc = delegate (City pCity) { return CalcLoyalty(pCity, false); }
                    });
                    AssetManager.loyalty_library.add(new LoyaltyAsset
                    {
                        id = "ck3_gov_authority",
                        translation_key = "ck3_loyalty_gov_authority_pos",
                        translation_key_negative = "ck3_loyalty_gov_authority_neg",
                        calc = delegate (City pCity) { return CalcGovAuthorityLoyalty(pCity); }
                    });
                    AssetManager.loyalty_library.add(new LoyaltyAsset
                    {
                        id = "ck3_domain_over",
                        translation_key = "ck3_loyalty_domain_over",
                        translation_key_negative = "ck3_loyalty_domain_over",
                        calc = delegate (City pCity) { return CalcDomainOverLoyalty(pCity); }
                    });
                    AssetManager.loyalty_library.add(new LoyaltyAsset
                    {
                        id = "ck3_mandate_crisis",
                        translation_key = "ck3_loyalty_mandate_crisis",
                        translation_key_negative = "ck3_loyalty_mandate_crisis",
                        calc = delegate (City pCity) { return CalcMandateCrisisLoyalty(pCity); }
                    });
                    _loyaltyRegistered = true;
                }
                catch (Exception ex)
                {
                    _loyaltyRegistered = true;
                    Debug.LogWarning("[CK3TabletopMod] Failed to register loyalty factors: " + ex.Message);
                }
            }

            if (!_logRegistered && AssetManager.world_log_library != null && AssetManager.world_log_library.list != null)
            {
                try
                {
                    AssetManager.world_log_library.add(new WorldLogAsset
                    {
                        id = "ck3_dejure_drift",
                        group = "kingdoms",
                        path_icon = "ui/Icons/iconKingdom",
                        color = Toolbox.color_log_neutral,
                        text_replacer = delegate (WorldLogMessage pMessage, ref string pText)
                        {
                            pText = pText.Replace("$duchy$", pMessage.special1 ?? string.Empty)
                                         .Replace("$kingdom$", pMessage.special2 ?? string.Empty)
                                         .Replace("$holder$", pMessage.special3 ?? string.Empty);
                        }
                    });
                    AssetManager.world_log_library.add(new WorldLogAsset
                    {
                        id = "ck3_gov_reform",
                        group = "kingdoms",
                        path_icon = "ui/Icons/iconKings",
                        color = Toolbox.color_log_good,
                        text_replacer = delegate (WorldLogMessage pMessage, ref string pText)
                        {
                            pText = pText.Replace("$kingdom$", pMessage.special1 ?? string.Empty)
                                         .Replace("$oldgov$", pMessage.special2 ?? string.Empty)
                                         .Replace("$newgov$", pMessage.special3 ?? string.Empty);
                        }
                    });
                    AssetManager.world_log_library.add(new WorldLogAsset
                    {
                        id = "ck3_partition_split",
                        group = "kingdoms",
                        path_icon = "ui/Icons/iconKingdom",
                        color = Toolbox.color_log_warning,
                        text_replacer = delegate (WorldLogMessage pMessage, ref string pText)
                        {
                            pText = pText.Replace("$parent$", pMessage.special1 ?? string.Empty)
                                         .Replace("$child$", pMessage.special2 ?? string.Empty)
                                         .Replace("$heir$", pMessage.special3 ?? string.Empty);
                        }
                    });
                    _logRegistered = true;
                }
                catch (Exception ex)
                {
                    _logRegistered = true;
                    Debug.LogWarning("[CK3TabletopMod] Failed to register world log: " + ex.Message);
                }
            }
        }

        private static string _localizedLangApplied = string.Empty;

        /// <summary>Re-injects our locale keys whenever the game language changes (cheap string-exists guard).</summary>
        public static void EnsureLocalization()
        {
            string lang = UseHanzi ? "zh" : "en";
            if (_localizedLangApplied == lang && LocalizedTextManager.stringExists("ck3_loyalty_mandate_crisis")) return;
            _localizedLangApplied = lang;

            LocalizedTextManager.add("ck3_loyalty_dejure_rightful",
                L("法理正统领地", "Rightful de jure land"), true, string.Empty, false);
            LocalizedTextManager.add("ck3_loyalty_dejure_foreign",
                L("非法理征服领地", "Foreign de jure conquest"), true, string.Empty, false);
            LocalizedTextManager.add("ck3_loyalty_gov_authority_pos",
                L("中央集权秩序", "Central imperial authority"), true, string.Empty, false);
            LocalizedTextManager.add("ck3_loyalty_gov_authority_neg",
                L("高王权压制封臣", "High crown authority unrest"), true, string.Empty, false);
            LocalizedTextManager.add("ck3_loyalty_domain_over",
                L("封建直辖领超限", "Feudal domain over limit"), true, string.Empty, false);
            LocalizedTextManager.add("ck3_loyalty_mandate_crisis",
                L("天命动摇·藩镇离心", "Mandate crisis / frontier unrest"), true, string.Empty, false);
            LocalizedTextManager.add("ck3_dejure_drift",
                L("$holder$ 长期统治 $duchy$，其法理正式并入 $kingdom$。",
                  "After long rule by $holder$, $duchy$ now belongs de jure to $kingdom$."), true, string.Empty, false);
            LocalizedTextManager.add("ck3_gov_reform",
                L("$kingdom$ 推行改制：由 $oldgov$ 演化为 $newgov$。",
                  "$kingdom$ reformed its realm from $oldgov$ into $newgov$."), true, string.Empty, false);
            LocalizedTextManager.add("ck3_partition_split",
                L("$parent$ 触发分割继承：次子 $heir$ 分封析出 $child$。",
                  "Partition succession in $parent$: $heir$ carved out $child$."), true, string.Empty, false);
            CK3TributarySystem.EnsureLogsAndLocalization();
        }
    }

    /// <summary>
    /// Runtime host for world init, the 2.5s slow tick, yearly execution and native hooks.
    /// </summary>
    public class CK3InstitutionRuntime : MonoBehaviour
    {
        public static CK3InstitutionRuntime Instance { get; private set; }

        private const float SlowTickInterval = 2.5f;
        private float _timer;
        private float _hookRetry;
        private int _annualWait, _periodicWait;

        private void Awake()
        {
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            _hookRetry -= Time.unscaledDeltaTime;
            if (_hookRetry <= 0.0f)
            {
                _hookRetry = 2.0f;
                CK3InstitutionSystem.TryRegisterNativeHooks();
                CK3InstitutionSystem.EnsureLocalization();
            }

            if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions) return;
            if (SmoothLoader.isLoading() || World.world == null || MapBox.width <= 0) return;

            CK3InstitutionSystem.EnsureInitialized();
            if (!CK3InstitutionSystem.Ready) return;

            CK3InstitutionSystem.CheckNativeModeChanged();

            if (CK3MapReplaySystem.IsReplaying)
            {
                CK3MapReplaySystem.UpdateReplayTick(Time.unscaledDeltaTime);
            }

            if (CK3InstitutionSystem.YearInProgress && ResidentSchedule.Take(ref _annualWait, 2))
                CK3InstitutionSystem.StepPendingYearlyStage();

            _timer += Time.unscaledDeltaTime;
            if (_timer >= SlowTickInterval && ResidentSchedule.Take(ref _periodicWait, 4))
            {
                _timer = 0.0f;
                CK3InstitutionSystem.SlowTick();
            }
        }
    }
}
