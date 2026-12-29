using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace CK3TabletopMod
{
    public sealed class FlagHistoryEntry
    {
        public int Year;
        public string Spec = string.Empty;
        public string ReasonZh = string.Empty;
        public int ArchStyle;
        public int Tier;
        public int Gov;
        public string ColorHex = "C8B080";
        public long HegemonId;
    }

    /// <summary>
    /// 《萬國沙盤》5 层 3:2 高清布面国旗引擎（300x200，织布细纹 + 垂坠波浪光影褶皱 + 金属铜金边框）：
    /// 1) 8 大文明深化形制与地形纹章（含西欧多国四分合徽 Quartering）
    /// 2) 国教圣徽联动（读取 CK3WanguoMetaSystem 宗派大类，神权国主位/虔诚国旗角）
    /// 3) 政体与阶位动态换旗（部落破边 / 封建王冠金框 / 共和星环麦穗 / 军政府黑斜带军星 / 天朝龙旗流苏）
    /// 4) 文明专属宗主—封臣附庸记号（华夏旗杆金带 / 西欧左上盾徽 / 大食草原旗杆楔 / 南亚伞盖金框）
    /// 5) 历代国旗演变史持久化（map_stats["ck3_flag_hist_v1"]，每国最多 12 面）与零 GC 缓存。
    /// </summary>
    public static partial class CK3NationalFlagSystem
    {
        public static bool Enabled = true;
        public const int FlagWidth = 300;
        public const int FlagHeight = 200;

        private const string FlagSpecKey = "ck3_flag_spec";
        private const string FlagHistMapStatsKey = "ck3_flag_hist_v1";
        private const int MaxHistoryPerRealm = 12;
        private const int MaxSavedHistoryRealms = 120;
        private const int MaxCacheEntries = 512;
        private const int MaxRecordCacheEntries = 256;
        private const int CantonThumbW = 108;
        private const int CantonThumbH = 76;

        // 6 大文明旗帜大类
        private const int CivEastAsia = 0;
        private const int CivWestern = 1;
        private const int CivMENA = 2;
        private const int CivJapanese = 3;
        private const int CivSteppe = 4;
        private const int CivSouthAsia = 5;

        private sealed class CachedFlag
        {
            public Texture2D Tex;
            public Sprite Sprite;
            public int HierarchyVersion;
            public string RenderedDesign;
            public string Spec;
            public int ArchStyle;
            public int Tier;
            public int Gov;
            public string RelSig;
            public bool IsJunta;
            public int ColorIndex;
            public long HegemonId;
            public int HeldKingdoms;
            public Color32[] CantonThumb; // 108x76 轻量宗主缩略像素（仅 ~32KB，替代 960KB 全幅缓存）
        }

        private struct FlagSpec
        {
            public int Seed;
            public int Division;
            public int Emblem;
        }

        private static readonly Dictionary<long, CachedFlag> LiveCache = new Dictionary<long, CachedFlag>(MaxCacheEntries);
        private static readonly Queue<long> LiveOrder = new Queue<long>(MaxCacheEntries);

        private static readonly Dictionary<long, CachedFlag> RecordCache = new Dictionary<long, CachedFlag>(MaxRecordCacheEntries);
        private static readonly Queue<long> RecordOrder = new Queue<long>(MaxRecordCacheEntries);

        private static readonly Dictionary<long, List<FlagHistoryEntry>> HistoryByRealm = new Dictionary<long, List<FlagHistoryEntry>>(64);
        private static readonly Dictionary<long, string> LastRelSigByRealm = new Dictionary<long, string>(64);
        private static bool _histLoaded;

        public static int HistoryVersion { get; private set; }

        // 零 LOH GC 复用像素缓冲 + 预计算布面褶皱查表（消除每面旗 120,000 次 Sin/Pow 与 1.9MB LOH 分配！）
        private static readonly Color[][] RawScratchByDepth = new Color[3][];
        private static Color32[] _finalScratch32;
        private static float[] _clothShadeLut;

        private static readonly System.Reflection.FieldInfo BannerMetaObjectField =
            AccessTools.Field(typeof(KingdomBanner), "meta_object");

        // =========================================================================
        // 1. 公开核心接口（严格对齐阶段 1 共享契约）
        // =========================================================================

        public static Texture2D GetFlagTexture(Kingdom k)
        {
            CachedFlag entry = GetOrBuildLiveFlag(k, 0);
            return entry != null ? entry.Tex : null;
        }

        public static Sprite GetFlagSprite(Kingdom k)
        {
            CachedFlag entry = GetOrBuildLiveFlag(k, 0);
            return entry != null ? entry.Sprite : null;
        }

        public static Sprite GetFlagSpriteForRecord(long realmId, string name, string colorHex, int archStyle, int tier)
        {
            if (realmId > 0L && World.world != null && World.world.kingdoms != null)
            {
                Kingdom live = World.world.kingdoms.get(realmId);
                if (live != null && live.isAlive())
                {
                    return GetFlagSprite(live);
                }
            }

            long key = (realmId * 1315423911L) ^ ((long)archStyle << 4) ^ (long)tier;
            CachedFlag cached;
            if (RecordCache.TryGetValue(key, out cached) && cached != null && cached.Tex != null && cached.Sprite != null)
            {
                return cached.Sprite;
            }

            if (RecordCache.Count >= MaxRecordCacheEntries)
            {
                EvictOldest(RecordCache, RecordOrder, preserveLivingRealms: false);
            }

            Color primary;
            if (!ColorUtility.TryParseHtmlString("#" + (colorHex ?? "C8B080"), out primary))
            {
                primary = CK3WanguoTheme.ColBrass;
            }
            Color secondary = ComputeSecondaryColor(primary, realmId);

            int civ = MapArchToCiv(archStyle);
            FlagSpec spec = DeriveDefaultSpec(realmId, civ, archStyle, tier, false, false, false, false);
            Color[] raw = RenderRawFlagPixels(civ, archStyle, tier, CK3InstitutionSystem.GovFeudal, false, string.Empty, false, false, spec, primary, secondary, 1, null, 0, 0);
            Color32[] finalPx = ApplyClothAndFrameTo32(raw);

            Texture2D tex = UploadFlagTexture32(finalPx);
            Sprite sp = CreateFlagSprite(tex);

            cached = new CachedFlag { Tex = tex, Sprite = sp, ArchStyle = archStyle, Tier = tier };
            RecordCache[key] = cached;
            RecordOrder.Enqueue(key);
            return sp;
        }

        public static void OnWorldCleared()
        {
            ClearCache();
            HistoryByRealm.Clear();
            LastRelSigByRealm.Clear();
            _histLoaded = false;
            HistoryVersion++;
        }

        public static void EnsureLoaded()
        {
            if (_histLoaded) return;
            _histLoaded = true;
            HistoryByRealm.Clear();
            LastRelSigByRealm.Clear();

            if (World.world == null || World.world.map_stats == null || World.world.map_stats.custom_data == null)
                return;

            string raw;
            World.world.map_stats.custom_data.get(FlagHistMapStatsKey, out raw, string.Empty);
            if (string.IsNullOrEmpty(raw)) return;

            try
            {
                string[] lines = raw.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (string.IsNullOrEmpty(line) || line.Length < 6) continue;
                    string[] p = line.Split(';');
                    if (p.Length < 9 || p[0] != "FH") continue;

                    long rid;
                    int yr, arch, tier, gov;
                    long heg;
                    if (!long.TryParse(p[1], out rid) || rid <= 0L) continue;
                    if (!int.TryParse(p[2], out yr)) yr = 1;
                    if (!int.TryParse(p[5], out arch)) arch = 0;
                    if (!int.TryParse(p[6], out tier)) tier = 0;
                    if (!int.TryParse(p[7], out gov)) gov = CK3InstitutionSystem.GovFeudal;
                    // Format: FH;rid;year;spec;reason;arch;tier;gov;colorHex;hegemonId
                    string colHex = p.Length >= 9 ? p[8] : "C8B080";
                    if (p.Length < 10 || !long.TryParse(p[9], out heg)) heg = -1L;

                    List<FlagHistoryEntry> list;
                    if (!HistoryByRealm.TryGetValue(rid, out list))
                    {
                        list = new List<FlagHistoryEntry>(4);
                        HistoryByRealm[rid] = list;
                    }
                    if (list.Count < MaxHistoryPerRealm)
                    {
                        list.Add(new FlagHistoryEntry
                        {
                            Year = yr,
                            Spec = p[3] ?? string.Empty,
                            ReasonZh = p[4] ?? string.Empty,
                            ArchStyle = arch,
                            Tier = tier,
                            Gov = gov,
                            ColorHex = string.IsNullOrEmpty(colHex) ? "C8B080" : colHex,
                            HegemonId = heg
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3TabletopMod] Failed loading ck3_flag_hist_v1: " + ex.Message);
            }
            HistoryVersion++;
        }

        public static void FlushToMapStats()
        {
            if (World.world == null || World.world.map_stats == null) return;
            if (World.world.map_stats.custom_data == null) World.world.map_stats.custom_data = new SaveCustomData();
            SaveCustomData cd = World.world.map_stats.custom_data;

            if (HistoryByRealm.Count == 0)
            {
                cd.set(FlagHistMapStatsKey, string.Empty);
                return;
            }

            try
            {
                StringBuilder sb = new StringBuilder(2048);
                int savedRealms = 0;
                foreach (KeyValuePair<long, List<FlagHistoryEntry>> kv in HistoryByRealm)
                {
                    if (savedRealms++ >= MaxSavedHistoryRealms) break;
                    List<FlagHistoryEntry> list = kv.Value;
                    if (list == null || list.Count == 0) continue;
                    int count = Math.Min(list.Count, MaxHistoryPerRealm);
                    for (int i = 0; i < count; i++)
                    {
                        FlagHistoryEntry e = list[i];
                        if (e == null) continue;
                        sb.Append("FH;").Append(kv.Key)
                          .Append(';').Append(e.Year)
                          .Append(';').Append(CleanField(e.Spec))
                          .Append(';').Append(CleanField(e.ReasonZh))
                          .Append(';').Append(e.ArchStyle)
                          .Append(';').Append(e.Tier)
                          .Append(';').Append(e.Gov)
                          .Append(';').Append(CleanField(e.ColorHex))
                          .Append(';').Append(e.HegemonId)
                          .Append('\n');
                    }
                }
                cd.set(FlagHistMapStatsKey, sb.ToString());
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3TabletopMod] Failed flushing ck3_flag_hist_v1: " + ex.Message);
            }
        }

        public static void YearlySyncFlagHistory()
        {
            if (!Enabled || World.world == null || World.world.kingdoms == null || World.world.kingdoms.list == null)
                return;
            EnsureLoaded();

            int curYear = Date.getCurrentYear();
            List<Kingdom> ks = World.world.kingdoms.list;
            bool anyChange = false;
            for (int i = 0; i < ks.Count; i++)
            {
                Kingdom k = ks[i];
                if (k == null || !k.isAlive() || !k.isCiv() || k.wild) continue;
                anyChange |= RecordRealmFlagSnapshotIfChanged(k, curYear, null);
            }
            if (anyChange) HistoryVersion++;
        }

        public static List<FlagHistoryEntry> GetFlagHistory(long realmId)
        {
            EnsureLoaded();
            List<FlagHistoryEntry> list;
            if (HistoryByRealm.TryGetValue(realmId, out list) && list != null && list.Count > 0)
            {
                return list;
            }
            // If living realm has no snapshot yet, seed its initial flag entry immediately on query
            if (realmId > 0L && World.world != null && World.world.kingdoms != null)
            {
                Kingdom live = World.world.kingdoms.get(realmId);
                if (live != null && live.isAlive() && live.isCiv() && !live.wild)
                {
                    RecordRealmFlagSnapshotIfChanged(live, Date.getCurrentYear(), "建国初旗");
                    if (HistoryByRealm.TryGetValue(realmId, out list) && list != null)
                        return list;
                }
            }
            return new List<FlagHistoryEntry>(0);
        }

        public static Sprite GetFlagSpriteForHistoryEntry(long realmId, FlagHistoryEntry entry)
        {
            if (entry == null) return null;
            long key = (realmId * 2654435761L)
                ^ ((long)entry.ArchStyle << 40)
                ^ ((long)entry.Tier << 32)
                ^ ((long)entry.Gov << 24)
                ^ ((long)(entry.Spec != null ? entry.Spec.GetHashCode() : 0) << 8)
                ^ (entry.HegemonId & 0xFFL)
                ^ ((entry.ColorHex != null ? (long)entry.ColorHex.GetHashCode() : 0L) << 16);

            CachedFlag cached;
            if (RecordCache.TryGetValue(key, out cached) && cached != null && cached.Tex != null && cached.Sprite != null)
            {
                return cached.Sprite;
            }
            if (RecordCache.Count >= MaxRecordCacheEntries)
            {
                EvictOldest(RecordCache, RecordOrder, preserveLivingRealms: false);
            }

            Color primary;
            if (!ColorUtility.TryParseHtmlString("#" + (string.IsNullOrEmpty(entry.ColorHex) ? "C8B080" : entry.ColorHex), out primary))
                primary = CK3WanguoTheme.ColBrass;
            Color secondary = ComputeSecondaryColor(primary, realmId);

            int civ = MapArchToCiv(entry.ArchStyle);
            FlagSpec spec;
            if (!TryParseFlagSpec(entry.Spec, civ, out spec))
            {
                spec = DeriveDefaultSpec(realmId, civ, entry.ArchStyle, entry.Tier, false, false, entry.Gov == CK3InstitutionSystem.GovRepublic, false);
            }

            Color32[] hegThumb = null;
            int hegCiv = CivEastAsia;
            if (entry.HegemonId > 0L && World.world != null && World.world.kingdoms != null)
            {
                Kingdom hk = World.world.kingdoms.get(entry.HegemonId);
                if (hk != null && hk.isAlive())
                {
                    CachedFlag hf = GetOrBuildLiveFlag(hk, 1);
                    if (hf != null && hf.CantonThumb != null)
                    {
                        hegThumb = hf.CantonThumb;
                        hegCiv = MapArchToCiv(hf.ArchStyle);
                    }
                }
            }

            Color[] raw = RenderRawFlagPixels(civ, entry.ArchStyle, entry.Tier, entry.Gov, false, string.Empty, false, false, spec, primary, secondary, 1, hegThumb, hegCiv, 0);
            Color32[] finalPx = ApplyClothAndFrameTo32(raw);

            Texture2D tex = UploadFlagTexture32(finalPx);
            Sprite sp = CreateFlagSprite(tex);

            cached = new CachedFlag { Tex = tex, Sprite = sp, ArchStyle = entry.ArchStyle, Tier = entry.Tier, Gov = entry.Gov, Spec = entry.Spec };
            RecordCache[key] = cached;
            RecordOrder.Enqueue(key);
            return sp;
        }

        public static bool TryResetFlagToDefault(Kingdom k, out string msg)
        {
            msg = string.Empty;
            if (k == null || !k.isAlive() || k.data == null)
            {
                msg = "无有效王国可复原国旗。";
                return false;
            }
            k.data.set(FlagSpecKey, string.Empty);
            InvalidateFlag(k);
            RecordRealmFlagSnapshotIfChanged(k, Date.getCurrentYear(), "复原默认旗", forceRecord: true);
            HistoryVersion++;
            RefreshVisibleKingdomBanners(k);
            msg = string.Format("已复原 {0} 默认形制国旗：{1}", k.name, GetFlagDescriptionZh(k));
            return true;
        }

        public static void InvalidateFlag(Kingdom k)
        {
            if (k == null) return;
            RemoveEntry(LiveCache, k.id);

            // 若该国是宗主，其封臣旗面左上角 Canton 也需联动失效
            List<Kingdom> vassals = CK3TributarySystem.GetVassals(k);
            if (vassals != null)
            {
                for (int i = 0; i < vassals.Count; i++)
                {
                    if (vassals[i] != null) RemoveEntry(LiveCache, vassals[i].id);
                }
            }
        }

        public static void ClearCache()
        {
            DestroyDictionary(LiveCache, LiveOrder);
            DestroyDictionary(RecordCache, RecordOrder);
            ClearMemorials();
        }

        public static string GetFlagDescriptionZh(Kingdom k)
        {
            if (k == null) return "古风仪仗旗";
            int arch = CK3InstitutionSystem.GetKingdomArchStyle(k);
            int civ = MapArchToCiv(arch);
            int tier = ResolveTier(k);
            int gov = ResolveGov(k);
            bool isJunta = IsJuntaFlagState(k, gov);
            string relTypeKey;
            bool isTheo, isDevout;
            ResolveReligionSealInfo(k, out relTypeKey, out isTheo, out isDevout);
            FlagSpec spec = ResolveFlagSpec(k, civ, arch, tier);
            Kingdom hegemon = ResolveNonRebelHegemon(k);

            string baseDesc;
            switch (civ)
            {
                case CivEastAsia:
                    baseDesc = string.Format("华夏五德{0}·{1}",
                        EastAsiaEmblemName(spec.Emblem),
                        EastAsiaDivisionName(spec.Division));
                    break;
                case CivWestern:
                {
                    int heldK = CountHeldKingdomTitles(k);
                    string divName = heldK >= 2 ? "多国四分合徽" : WesternDivisionName(spec.Division);
                    baseDesc = string.Format("{0}{1}·{2}",
                        arch == CK3InstitutionSystem.ArchByzantine ? "拜占庭" : "西欧",
                        WesternEmblemName(spec.Emblem),
                        divName);
                    break;
                }
                case CivMENA:
                    baseDesc = string.Format("大食{0}·{1}",
                        MenaEmblemName(spec.Emblem),
                        MenaDivisionName(spec.Division));
                    break;
                case CivJapanese:
                    baseDesc = string.Format("东瀛{0}·{1}",
                        JapaneseEmblemName(spec.Emblem),
                        JapaneseDivisionName(spec.Division));
                    break;
                case CivSteppe:
                    baseDesc = string.Format("草原{0}·{1}",
                        SteppeEmblemName(spec.Emblem),
                        SteppeDivisionName(spec.Division));
                    break;
                default:
                    baseDesc = string.Format("南亚{0}·{1}",
                        SouthAsiaEmblemName(spec.Emblem),
                        SouthAsiaDivisionName(spec.Division));
                    break;
            }

            // Layer 3: Gov / Tier form tags
            string govTag;
            if (isJunta) govTag = "军政战旗";
            else if (gov == CK3InstitutionSystem.GovTribal) govTag = "部落破边";
            else if (gov == CK3InstitutionSystem.GovRepublic) govTag = "共和星环";
            else if (isTheo) govTag = "神权圣旗";
            else if (tier >= CK3InstitutionSystem.TierEmpire) govTag = (civ == CivEastAsia ? "天命龙边" : "帝国金框");
            else if (tier >= CK3InstitutionSystem.TierKingdom) govTag = "王国金冠";
            else govTag = CK3InstitutionSystem.GovLabel(gov);

            baseDesc += " · " + govTag;

            // Layer 2: State Religion sacred seal tag
            if (!string.IsNullOrEmpty(relTypeKey) && (isTheo || isDevout))
            {
                baseDesc += " · " + ReligionSealLabelZh(relTypeKey);
            }

            // Layer 4: Vassal / Tributary overlay tag
            if (hegemon != null)
            {
                baseDesc += string.Format("（{0}藩属）", hegemon.name);
            }
            return baseDesc;
        }

        public static bool TryRandomizeFlag(Kingdom k, out string msg)
        {
            msg = string.Empty;
            if (k == null || !k.isAlive() || k.data == null)
            {
                msg = "无有效王国可更换国旗。";
                return false;
            }

            int arch = CK3InstitutionSystem.GetKingdomArchStyle(k);
            int civ = MapArchToCiv(arch);
            int tier = ResolveTier(k);
            FlagSpec cur = ResolveFlagSpec(k, civ, arch, tier);

            int nextSeed = (cur.Seed * 1103515245 + 12345 + Time.frameCount) & 0x7FFF;
            int divCount = GetDivisionCount(civ);
            int embCount = GetEmblemCount(civ);
            FlagSpec next = new FlagSpec
            {
                Seed = nextSeed,
                Division = (nextSeed / 7) % divCount,
                Emblem = (nextSeed / 23) % embCount
            };

            SaveFlagSpec(k, next);
            InvalidateFlag(k);
            RecordRealmFlagSnapshotIfChanged(k, Date.getCurrentYear(), "自订新旗", forceRecord: true);
            HistoryVersion++;
            RefreshVisibleKingdomBanners(k);
            msg = string.Format("已重绘 {0} 国旗：{1}", k.name, GetFlagDescriptionZh(k));
            return true;
        }

        public static bool TryCycleFlagDivision(Kingdom k, out string msg)
        {
            msg = string.Empty;
            if (k == null || !k.isAlive() || k.data == null)
            {
                msg = "无有效王国可切换旗面形制。";
                return false;
            }

            int arch = CK3InstitutionSystem.GetKingdomArchStyle(k);
            int civ = MapArchToCiv(arch);
            int tier = ResolveTier(k);
            FlagSpec cur = ResolveFlagSpec(k, civ, arch, tier);
            cur.Division = (cur.Division + 1) % GetDivisionCount(civ);

            SaveFlagSpec(k, cur);
            InvalidateFlag(k);
            RecordRealmFlagSnapshotIfChanged(k, Date.getCurrentYear(), "自订新旗", forceRecord: true);
            HistoryVersion++;
            RefreshVisibleKingdomBanners(k);
            msg = string.Format("{0} 旗面形制已切换为：{1}", k.name, GetFlagDescriptionZh(k));
            return true;
        }

        public static bool TryCycleFlagEmblem(Kingdom k, out string msg)
        {
            msg = string.Empty;
            if (k == null || !k.isAlive() || k.data == null)
            {
                msg = "无有效王国可切换旗帜纹章。";
                return false;
            }

            int arch = CK3InstitutionSystem.GetKingdomArchStyle(k);
            int civ = MapArchToCiv(arch);
            int tier = ResolveTier(k);
            FlagSpec cur = ResolveFlagSpec(k, civ, arch, tier);
            cur.Emblem = (cur.Emblem + 1) % GetEmblemCount(civ);

            SaveFlagSpec(k, cur);
            InvalidateFlag(k);
            RecordRealmFlagSnapshotIfChanged(k, Date.getCurrentYear(), "自订新旗", forceRecord: true);
            HistoryVersion++;
            RefreshVisibleKingdomBanners(k);
            msg = string.Format("{0} 旗帜纹章已切换为：{1}", k.name, GetFlagDescriptionZh(k));
            return true;
        }

        public static void DrawFlagIMGUI(Rect rect, Kingdom k, bool drawFrame = true)
        {
            if (rect.width <= 1f || rect.height <= 1f) return;
            Texture2D tex = GetFlagTexture(k);
            if (tex == null) return;

            if (drawFrame)
            {
                Color prev = GUI.color;
                GUI.color = CK3WanguoTheme.ColBrass;
                GUI.DrawTexture(new Rect(rect.x - 1f, rect.y - 1f, rect.width + 2f, rect.height + 2f), CK3WanguoTheme.TexWhite);
                GUI.color = prev;
            }

            GUI.DrawTexture(rect, tex, ScaleMode.StretchToFill, true);
        }

        // =========================================================================
        // 2. 缓存管理与宗主—封臣联动构建
        // =========================================================================

        private static CachedFlag GetOrBuildLiveFlag(Kingdom k, int recursionDepth)
        {
            if (k == null) return null;

            int arch = CK3InstitutionSystem.GetKingdomArchStyle(k);
            int tier = ResolveTier(k);
            int gov = ResolveGov(k);
            bool isJunta = IsJuntaFlagState(k, gov);
            string relTypeKey;
            bool isTheo, isDevout;
            ResolveReligionSealInfo(k, out relTypeKey, out isTheo, out isDevout);
            string relSig = relTypeKey + (isTheo ? "T" : (isDevout ? "D" : "N"));

            int colorIdx = (k.getColor() != null) ? k.getColor().index_id : 0;
            int hVer = CK3TributarySystem.HierarchyVersion;
            string rawSpec = ReadRawSpecString(k);

            CachedFlag cached;
            if (LiveCache.TryGetValue(k.id, out cached) &&
                cached != null &&
                cached.Tex != null &&
                cached.Sprite != null &&
                cached.HierarchyVersion == hVer &&
                cached.ArchStyle == arch &&
                cached.Tier == tier &&
                cached.Gov == gov &&
                cached.IsJunta == isJunta &&
                cached.ColorIndex == colorIdx &&
                string.Equals(cached.RelSig, relSig, StringComparison.Ordinal) &&
                string.Equals(cached.Spec, rawSpec, StringComparison.Ordinal))
            {
                return cached;
            }

            Kingdom hegemon = (recursionDepth < 2) ? ResolveNonRebelHegemon(k) : null;
            long hegemonId = hegemon != null ? hegemon.id : -1L;
            int heldKingdoms = (MapArchToCiv(arch) == CivWestern) ? CountHeldKingdomTitles(k) : 0;

            Color primary;
            Color secondary;
            ResolveKingdomColors(k, out primary, out secondary);

            int civ = MapArchToCiv(arch);
            FlagSpec spec = ResolveFlagSpec(k, civ, arch, tier);

            Color32[] hegemonThumb = null;
            int hegemonCiv = CivEastAsia;
            if (hegemon != null && hegemon != k)
            {
                CachedFlag hFlag = GetOrBuildLiveFlag(hegemon, recursionDepth + 1);
                if (hFlag != null && hFlag.CantonThumb != null)
                {
                    hegemonThumb = hFlag.CantonThumb;
                    hegemonCiv = MapArchToCiv(hFlag.ArchStyle);
                }
            }

            Color[] raw = RenderRawFlagPixels(civ, arch, tier, gov, isJunta, relTypeKey, isTheo, isDevout, spec, primary, secondary, heldKingdoms, hegemonThumb, hegemonCiv, recursionDepth);
            Color32[] cantonThumb = DownsampleCantonThumb(raw);
            Color32[] finalPx = ApplyClothAndFrameTo32(raw);

            RemoveEntry(LiveCache, k.id);
            if (LiveCache.Count >= MaxCacheEntries)
            {
                EvictOldest(LiveCache, LiveOrder, preserveLivingRealms: true);
            }

            Texture2D tex = UploadFlagTexture32(finalPx);
            Sprite sp = CreateFlagSprite(tex);

            CachedFlag entry = new CachedFlag
            {
                Tex = tex,
                Sprite = sp,
                HierarchyVersion = hVer,
                Spec = rawSpec,
                ArchStyle = arch,
                Tier = tier,
                Gov = gov,
                RelSig = relSig,
                IsJunta = isJunta,
                ColorIndex = colorIdx,
                HegemonId = hegemonId,
                HeldKingdoms = heldKingdoms,
                CantonThumb = cantonThumb
            };
            // Remember the inputs only when a flag has genuinely been drawn.
            // Family archives can borrow it on an exact match across designs.
            try { entry.RenderedDesign=KinBanner.Design(ArchiveFlag(k,null)); }
            catch (Exception) { /* Unfamiliar flag settings still render normally. */ }
            LiveCache[k.id] = entry;
            LiveOrder.Enqueue(k.id);
            return entry;
        }

        private static Kingdom ResolveNonRebelHegemon(Kingdom k)
        {
            if (k == null || !k.isAlive()) return null;
            Kingdom hegemon = CK3TributarySystem.GetHegemon(k);
            if (hegemon == null || !hegemon.isAlive() || hegemon == k) return null;
            if (k.isEnemy(hegemon)) return null; // 叛乱开战即脱离宗主徽记，恢复自主国旗
            return hegemon;
        }

        private static void RefreshVisibleKingdomBanners(Kingdom target)
        {
            if (target == null) return;
            try
            {
                KingdomBanner[] banners = UnityEngine.Object.FindObjectsOfType<KingdomBanner>();
                if (banners == null) return;
                for (int i = 0; i < banners.Length; i++)
                {
                    KingdomBanner b = banners[i];
                    if (b == null) continue;
                    Kingdom bk = BannerMetaObjectField != null ? (BannerMetaObjectField.GetValue(b) as Kingdom) : null;
                    if (bk == target || (bk != null && CK3TributarySystem.GetHegemon(bk) == target))
                    {
                        b.load(bk);
                    }
                }
            }
            catch
            {
                // 静默保护
            }
        }

        // =========================================================================
        // 3. 6 大文明旗面光栅化核心 (150 x 100)
        // =========================================================================

        private static Color[] RenderRawFlagPixels(
            int civ,
            int archStyle,
            int tier,
            int gov,
            bool isJunta,
            string relTypeKey,
            bool isTheocratic,
            bool isDevout,
            FlagSpec spec,
            Color primary,
            Color secondary,
            int heldKingdoms,
            Color32[] hegemonThumb,
            int hegemonCiv,
            int recursionDepth)
        {
            const int w = FlagWidth;
            const int h = FlagHeight;
            int slot = Mathf.Clamp(recursionDepth, 0, RawScratchByDepth.Length - 1);
            Color[] px = RawScratchByDepth[slot];
            if (px == null || px.Length != w * h)
            {
                px = new Color[w * h];
                RawScratchByDepth[slot] = px;
            }

            Color c1 = primary;
            Color c2 = secondary;
            Color gold = CK3WanguoTheme.ColGold;
            Color ivory = new Color(0.95f, 0.91f, 0.80f, 1f);
            Color deepInk = new Color(0.08f, 0.11f, 0.12f, 1f);

            // 调和各文明专属色调（保留王国识别色同时符合文明审美）
            if (civ == CivEastAsia)
            {
                Color wuDe = PickEastAsiaFiveElementColor(spec.Seed, primary);
                c1 = Color.Lerp(primary, wuDe, 0.42f);
                c2 = Color.Lerp(gold, ivory, 0.22f);
            }
            else if (civ == CivMENA)
            {
                Color menaBase = isTheocratic ? new Color(0.09f, 0.10f, 0.12f, 1f) : PickMenaPalette(spec.Seed);
                c1 = Color.Lerp(primary, menaBase, isTheocratic ? 0.65f : 0.46f);
                c2 = isTheocratic ? gold : ivory;
            }
            else if (civ == CivJapanese)
            {
                c1 = Color.Lerp(primary * 0.85f, new Color(0.10f, 0.14f, 0.18f, 1f), 0.25f);
                c2 = Color.Lerp(ivory, gold, 0.30f);
            }
            else if (civ == CivSteppe)
            {
                Color steppeBase = PickSteppePalette(spec.Seed);
                c1 = Color.Lerp(primary, steppeBase, 0.48f);
                c2 = gold;
            }
            else if (civ == CivSouthAsia)
            {
                Color saBase = PickSouthAsiaPalette(spec.Seed);
                c1 = Color.Lerp(primary, saBase, 0.42f);
                c2 = gold;
            }
            else if (archStyle == CK3InstitutionSystem.ArchByzantine)
            {
                c1 = Color.Lerp(primary, new Color(0.46f, 0.11f, 0.24f, 1f), 0.40f);
                c2 = gold;
            }

            // Layer 3A: 部落粗染暗浊底色
            if (gov == CK3InstitutionSystem.GovTribal)
            {
                c1 = Color.Lerp(c1, new Color(0.24f, 0.19f, 0.14f, 1f), 0.32f);
            }

            Color c3 = ComputeContrastAccent(c1, c2, spec.Seed);

            // 1) 旗面底色分割（含共和现代三色、西欧多国合徽与 6 大文明古风形制）
            bool quartered = (civ == CivWestern && heldKingdoms >= 2 && gov != CK3InstitutionSystem.GovRepublic);
            if (quartered)
            {
                FillWesternQuarteredField(px, w, h, c1, c2, c3, spec);
            }
            else if (gov == CK3InstitutionSystem.GovRepublic && !isJunta)
            {
                FillRepublicModernField(px, w, h, spec.Division, c1, c3, ivory, gold);
            }
            else
            {
                FillCivilizationField(px, w, h, civ, spec.Division, c1, c2, c3, gold, ivory, deepInk);
            }

            // Layer 3B: 部落破边锯齿 / 军政府黑斜带+顶条（对齐《萬國沙盤》JN_EL）
            if (gov == CK3InstitutionSystem.GovTribal)
            {
                DrawTribalTatteredFlyBorder(px, w, h, deepInk, c3);
            }
            else if (isJunta)
            {
                DrawJuntaMartialOverlay(px, w, h, deepInk, gold);
            }

            // 2) 中心（或偏右）文明主徽记
            bool hasCanton = hegemonThumb != null && civ != CivEastAsia && civ != CivMENA && civ != CivSteppe;
            float cx = hasCanton ? 0.62f : 0.50f;
            float cy = 0.50f;
            float emblemScale = hasCanton ? 0.31f : 0.36f;

            // Layer 3C: 阶位与政体礼仪框饰
            if (civ == CivEastAsia && (tier >= CK3InstitutionSystem.TierEmpire || gov == CK3InstitutionSystem.GovCelestial))
            {
                DrawImperialHaloDisc(px, w, h, cx, cy, emblemScale * 1.18f, deepInk, gold);
                DrawRightTasselFringe(px, w, h, gold, c1);
            }
            else if (civ == CivJapanese && tier >= CK3InstitutionSystem.TierEmpire)
            {
                DrawImperialGoldDoubleFrame(px, w, h, gold, deepInk);
            }
            else if (civ == CivSouthAsia && tier >= CK3InstitutionSystem.TierKingdom)
            {
                DrawSouthAsiaRoyalCanopy(px, w, h, cx, tier >= CK3InstitutionSystem.TierEmpire ? 5 : 3, gold, deepInk);
            }
            else if (tier >= CK3InstitutionSystem.TierEmpire)
            {
                DrawImperialGoldDoubleFrame(px, w, h, gold, deepInk);
            }

            if (gov == CK3InstitutionSystem.GovRepublic && !isJunta)
            {
                DrawRepublicStarRing(px, w, h, cx, cy, emblemScale * 1.14f, gold, deepInk);
            }
            else if (isTheocratic)
            {
                DrawImperialHaloDisc(px, w, h, cx, cy, emblemScale * 1.12f, Color.Lerp(c1, deepInk, 0.35f), gold);
            }

            if (quartered)
            {
                Color embColA = PickReadableEmblemColor(c1, gold, ivory, deepInk);
                Color embColB = PickReadableEmblemColor(c3, gold, ivory, deepInk);
                StampCivilizationEmblem(px, w, h, CivWestern, spec.Emblem, 0.26f, 0.74f, 0.18f, embColA, deepInk);
                StampCivilizationEmblem(px, w, h, CivWestern, spec.Emblem, 0.74f, 0.26f, 0.18f, embColA, deepInk);
                StampCivilizationEmblem(px, w, h, CivWestern, (spec.Emblem + 3) % 9, 0.74f, 0.74f, 0.18f, embColB, deepInk);
                StampCivilizationEmblem(px, w, h, CivWestern, (spec.Emblem + 3) % 9, 0.26f, 0.26f, 0.18f, embColB, deepInk);
            }
            else if (isTheocratic && !string.IsNullOrEmpty(relTypeKey))
            {
                // Layer 2A: 神权政体 — 国教圣徽升格为中心主徽
                StampReligionSacredSeal(px, w, h, relTypeKey, civ, cx, cy, emblemScale * 0.92f, gold, deepInk);
            }
            else
            {
                Color sampleBg = px[Mathf.Clamp((int)(cy * h), 0, h - 1) * w + Mathf.Clamp((int)(cx * w), 0, w - 1)];
                Color embCol = PickReadableEmblemColor(sampleBg, gold, ivory, deepInk);
                StampCivilizationEmblem(px, w, h, civ, spec.Emblem, cx, cy, emblemScale, embCol, deepInk);
            }

            // Layer 3D: 顶部阶位王冠 / 军政五角星
            if (isJunta)
            {
                StampStar5(px, w, h, 0.14f, 0.84f, 0.085f, gold, deepInk);
            }
            else if (gov != CK3InstitutionSystem.GovTribal && gov != CK3InstitutionSystem.GovRepublic && tier >= CK3InstitutionSystem.TierKingdom && !quartered)
            {
                DrawTopTierCrown(px, w, h, cx, tier >= CK3InstitutionSystem.TierEmpire ? 5 : 3, gold, deepInk);
            }

            // Layer 2B: 虔诚国（非神权）在右上旗角镌刻国教圣徽
            if (!isTheocratic && isDevout && !string.IsNullOrEmpty(relTypeKey))
            {
                StampReligionSacredSeal(px, w, h, relTypeKey, civ, 0.88f, 0.82f, 0.11f, gold, deepInk);
            }

            // Layer 4: 文明专属宗主—封臣附庸记号
            if (hegemonThumb != null)
            {
                if (civ == CivEastAsia)
                {
                    DrawEastAsiaVassalHoistBand(px, w, h, hegemonThumb, gold);
                }
                else if (civ == CivMENA || civ == CivSteppe)
                {
                    DrawMenaSteppeVassalHoist(px, w, h, hegemonThumb, gold);
                }
                else
                {
                    BlitHegemonCanton(px, w, h, hegemonThumb, gold);
                }
            }

            return px;
        }

        private static void FillCivilizationField(
            Color[] px, int w, int h, int civ, int division,
            Color c1, Color c2, Color c3, Color gold, Color ivory, Color deepInk)
        {
            DrawRows(0,h,y =>
            {
                float v = (y + 0.5f) / h; // 0=bottom .. 1=top
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w; // 0=left .. 1=right
                    Color col = c1;

                    switch (civ)
                    {
                        case CivEastAsia:
                            col = EvalEastAsiaField(division, x, y, w, h, u, v, c1, c2, c3, gold, deepInk);
                            break;
                        case CivWestern:
                            col = EvalWesternField(division, x, y, w, h, u, v, c1, c2, c3, gold, ivory);
                            break;
                        case CivMENA:
                            col = EvalMenaField(division, x, y, w, h, u, v, c1, c2, c3, gold, deepInk);
                            break;
                        case CivJapanese:
                            col = EvalJapaneseField(division, x, y, w, h, u, v, c1, c2, gold, ivory);
                            break;
                        case CivSteppe:
                            col = EvalSteppeField(division, x, y, w, h, u, v, c1, c2, c3, gold);
                            break;
                        default:
                            col = EvalSouthAsiaField(division, x, y, w, h, u, v, c1, c2, c3, gold);
                            break;
                    }

                    px[y * w + x] = col;
                }
            });
        }

        private static Color EvalEastAsiaField(int div, int x, int y, int w, int h, float u, float v, Color c1, Color c2, Color c3, Color gold, Color deepInk)
        {
            int dx = Math.Min(x, w - 1 - x);
            int dy = Math.Min(y, h - 1 - y);
            int dEdge = Math.Min(dx, dy);

            switch (div % 6)
            {
                case 0: // 牙旗锯齿边 (2x HD)
                {
                    int tooth = ((x + y) / 14) % 2;
                    if (dEdge < 12 || (dEdge < 20 && tooth == 0)) return Color.Lerp(gold, c3, 0.25f);
                    if (dEdge >= 20 && dEdge <= 21) return deepInk;
                    return c1;
                }
                case 1: // 云纹回字边 (2x HD)
                {
                    if (dEdge < 6) return gold;
                    if (dEdge >= 10 && dEdge <= 16)
                    {
                        bool fret = ((x / 12 + y / 12) & 1) == 0;
                        return fret ? gold : Color.Lerp(c1, deepInk, 0.35f);
                    }
                    if (dEdge >= 20 && dEdge <= 21) return gold;
                    return c1;
                }
                case 2: // 火焰锯齿边（右侧与上下缘火舌, 2x HD）
                {
                    float flame = 14f + Mathf.Sin(v * 26f) * 8f;
                    if (w - 1 - x < flame || y < 10 || h - 1 - y < 10) return Color.Lerp(c3, gold, 0.45f);
                    return c1;
                }
                case 3: // 双金边正旗 (2x HD)
                {
                    if (dEdge < 8 || (dEdge >= 14 && dEdge <= 16)) return gold;
                    return c1;
                }
                case 4: // 斜旌五德双色 (2x HD)
                {
                    if (dEdge < 8) return gold;
                    return (u * 0.7f + v * 0.6f < 0.65f) ? c1 : Color.Lerp(c1, c3, 0.62f);
                }
                default: // 四角如意金框 (2x HD)
                {
                    if (dEdge < 6) return gold;
                    if (dx < 36 && dy < 28 && (dx >= 34 || dy >= 26 || (dx < 20 && dy < 16))) return gold;
                    return c1;
                }
            }
        }

        private static Color EvalWesternField(int div, int x, int y, int w, int h, float u, float v, Color c1, Color c2, Color c3, Color gold, Color ivory)
        {
            switch (div % 12)
            {
                case 0: // 竖三色
                    return u < 0.333f ? c1 : (u < 0.666f ? ivory : c3);
                case 1: // 横三色
                    return v > 0.666f ? c1 : (v > 0.333f ? ivory : c3);
                case 2: // 四分盾面
                    return ((u < 0.5f) == (v > 0.5f)) ? c1 : c3;
                case 3: // 斜带
                    return Mathf.Abs((u - 0.5f) * 1.15f + (v - 0.5f)) < 0.18f ? c2 : c1;
                case 4: // 人字纹 Chevron
                    return Mathf.Abs(v - (0.62f - Mathf.Abs(u - 0.5f) * 0.95f)) < 0.14f ? c2 : c1;
                case 5: // 圣安德鲁叉 Saltire
                {
                    float d1 = Mathf.Abs((u - 0.5f) * 1.15f - (v - 0.5f));
                    float d2 = Mathf.Abs((u - 0.5f) * 1.15f + (v - 0.5f));
                    if (Mathf.Min(d1, d2) < 0.11f) return c2;
                    return c1;
                }
                case 6: // 北欧十字 Nordic Cross
                {
                    bool barV = Mathf.Abs(u - 0.36f) < 0.085f;
                    bool barH = Mathf.Abs(v - 0.50f) < 0.125f;
                    if (barV || barH) return c2;
                    bool trimV = Mathf.Abs(u - 0.36f) < 0.105f;
                    bool trimH = Mathf.Abs(v - 0.50f) < 0.150f;
                    if (trimV || trimH) return ivory;
                    return c1;
                }
                case 7: // 棋盘格 Chequy (2x HD)
                    return (((x / 36) + (y / 32)) & 1) == 0 ? c1 : Color.Lerp(c2, ivory, 0.35f);
                case 8: // 波纹水带 Barry Wavy
                {
                    float wave = Mathf.Sin(u * 18f) * 0.045f;
                    int band = (int)Mathf.Floor((v + wave) * 6f);
                    return (band & 1) == 0 ? c1 : ivory;
                }
                case 9: // 厚金边框 Bordure (2x HD)
                {
                    int dEdge = Math.Min(Math.Min(x, w - 1 - x), Math.Min(y, h - 1 - y));
                    return dEdge < 22 ? gold : c1;
                }
                case 10: // 左侧三角楔
                    return u < (0.46f - Mathf.Abs(v - 0.5f) * 0.92f) ? c3 : (v > 0.5f ? c1 : ivory);
                default: // 素底精纹
                    return c1;
            }
        }

        private static void FillWesternQuarteredField(Color[] px, int w, int h, Color c1, Color c2, Color c3, FlagSpec spec)
        {
            Color alt = Color.Lerp(c3, c2, 0.25f);
            Color borderGold=CK3WanguoTheme.ColGold;
            DrawRows(0,h,y =>
            {
                bool top = y >= h / 2;
                for (int x = 0; x < w; x++)
                {
                    bool left = x < w / 2;
                    bool qPrimary = (top == left);
                    Color baseCol = qPrimary ? c1 : alt;
                    if (Math.Abs(x - w / 2) <= 2 || Math.Abs(y - h / 2) <= 2)
                    {
                        baseCol = borderGold;
                    }
                    px[y * w + x] = baseCol;
                }
            });
        }

        private static Color EvalMenaField(int div, int x, int y, int w, int h, float u, float v, Color c1, Color c2, Color c3, Color gold, Color deepInk)
        {
            int dEdge = Math.Min(Math.Min(x, w - 1 - x), Math.Min(y, h - 1 - y));
            switch (div % 5)
            {
                case 0: // 菱纹几何边 (2x HD)
                {
                    if (dEdge < 18)
                    {
                        int dMod = ((x + y) % 20);
                        int dMod2 = ((x - y + 400) % 20);
                        bool diamond = dMod <= 2 || dMod2 <= 2;
                        return diamond ? gold : Color.Lerp(c1, deepInk, 0.42f);
                    }
                    return c1;
                }
                case 1: // 左侧几何锯齿白带
                {
                    float zig = 0.22f + Mathf.Abs(((v * 9f) % 1f) - 0.5f) * 0.14f;
                    return u < zig ? c2 : c1;
                }
                case 2: // 横三色条
                    return v > 0.666f ? c1 : (v > 0.333f ? c2 : deepInk);
                case 3: // 左侧朱红三角楔 + 三色横条
                {
                    if (u < (0.42f - Mathf.Abs(v - 0.5f) * 0.84f)) return new Color(0.68f, 0.16f, 0.14f, 1f);
                    return v > 0.666f ? c1 : (v > 0.333f ? c2 : deepInk);
                }
                default: // 八角星徽框 (2x HD)
                {
                    if (dEdge < 8 || (dEdge >= 14 && dEdge <= 16)) return gold;
                    return c1;
                }
            }
        }

        private static Color EvalJapaneseField(int div, int x, int y, int w, int h, float u, float v, Color c1, Color c2, Color gold, Color ivory)
        {
            switch (div % 5)
            {
                case 0: // 大日轮底
                {
                    float dx = (u - 0.5f) * 1.5f;
                    float dy = v - 0.5f;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    if (dist < 0.36f) return Color.Lerp(c2, ivory, 0.35f);
                    if (dist < 0.39f) return gold;
                    return c1;
                }
                case 1: // 二引两（经典双横条）
                {
                    if ((v > 0.20f && v < 0.32f) || (v > 0.68f && v < 0.80f)) return c2;
                    return c1;
                }
                case 2: // 青海波底纹 (2x HD)
                {
                    int row = y / 24;
                    int cellX = (x + ((row & 1) * 24)) % 48 - 24;
                    int cellY = y % 24;
                    float rr = Mathf.Sqrt(cellX * cellX + cellY * cellY);
                    bool arc = Mathf.Abs(rr - 22f) < 1.8f || Mathf.Abs(rr - 14f) < 1.6f;
                    return arc ? Color.Lerp(c1, gold, 0.42f) : c1;
                }
                case 3: // 市松格纹 (2x HD)
                {
                    bool chk = (((x / 32) + (y / 32)) & 1) == 0;
                    return chk ? c1 : Color.Lerp(c1, c2, 0.26f);
                }
                default: // 素绢家纹旗（上下细金边, 2x HD）
                {
                    if (y < 8 || y >= h - 8) return gold;
                    return c1;
                }
            }
        }

        private static Color EvalSteppeField(int div, int x, int y, int w, int h, float u, float v, Color c1, Color c2, Color c3, Color gold)
        {
            switch (div % 4)
            {
                case 0: // 飞端流苏汗旗边 (2x HD)
                {
                    if (x >= w - 20) return ((y / 8) & 1) == 0 ? gold : c3;
                    if (x < 12) return gold;
                    return c1;
                }
                case 1: // 上下双金带 + 燕尾尖纹 (2x HD)
                {
                    if (y < 14 || y >= h - 14) return gold;
                    if (u > 0.82f && Mathf.Abs(v - 0.5f) < (u - 0.82f) * 2.2f) return c3;
                    return c1;
                }
                case 2: // 汗庭三环边饰 (2x HD)
                {
                    if (x < 24)
                    {
                        float cy = ((y % 60) - 30) / 20f;
                        float cx = (x - 12) / 12f;
                        return (cx * cx + cy * cy < 0.55f) ? gold : c3;
                    }
                    return c1;
                }
                default: // 苍天斜带
                    return Mathf.Abs((u - 0.5f) - (v - 0.5f) * 0.8f) < 0.14f ? Color.Lerp(c1, gold, 0.42f) : c1;
            }
        }

        private static Color EvalSouthAsiaField(int div, int x, int y, int w, int h, float u, float v, Color c1, Color c2, Color c3, Color gold)
        {
            int dEdge = Math.Min(Math.Min(x, w - 1 - x), Math.Min(y, h - 1 - y));
            switch (div % 4)
            {
                case 0: // 金边华框 (2x HD)
                {
                    if (dEdge < 10) return gold;
                    if (dEdge >= 16 && dEdge <= 18) return c3;
                    return c1;
                }
                case 1: // 浪纹双边 (2x HD)
                {
                    float wave = 16f + Mathf.Sin(u * 22f) * 6f;
                    if (y < wave || h - 1 - y < wave) return Color.Lerp(gold, c3, 0.35f);
                    return c1;
                }
                case 2: // 左侧三角楔
                    return u < (0.36f - Mathf.Abs(v - 0.5f) * 0.72f) ? gold : c1;
                default: // 仪式双色横带
                    return (v < 0.22f || v > 0.78f) ? c3 : c1;
            }
        }

        // =========================================================================
        // 4. 6 大文明专属纹章光栅化器
        // =========================================================================

        private static void StampCivilizationEmblem(
            Color[] px, int w, int h, int civ, int emblem,
            float cxNorm, float cyNorm, float radiusNorm, Color fg, Color outline)
        {
            float cxPx = cxNorm * w;
            float cyPx = cyNorm * h;
            float radPx = radiusNorm * h;

            int minX = Math.Max(4, (int)(cxPx - radPx * 1.25f));
            int maxX = Math.Min(w - 5, (int)(cxPx + radPx * 1.25f));
            int minY = Math.Max(4, (int)(cyPx - radPx * 1.25f));
            int maxY = Math.Min(h - 5, (int)(cyPx + radPx * 1.25f));

            // 精确 1.5px 深墨细描边（杜绝旧版 3.5px 糊灰光晕）
            float outlineStep = 1.6f / Math.Max(1f, radPx);

            DrawRows(minY,maxY+1,y =>
            {
                float ny = (y - cyPx) / radPx;
                for (int x = minX; x <= maxX; x++)
                {
                    float nx = (x - cxPx) / radPx;
                    float m = EvaluateCivEmblemMask(civ, emblem, nx, ny);

                    if (m >= 0.98f)
                    {
                        px[y * w + x] = fg;
                        continue;
                    }

                    // 4 邻域采样判定清晰细描边
                    float mOut = m;
                    float n1 = EvaluateCivEmblemMask(civ, emblem, nx + outlineStep, ny);
                    if (n1 > mOut) mOut = n1;
                    float n2 = EvaluateCivEmblemMask(civ, emblem, nx - outlineStep, ny);
                    if (n2 > mOut) mOut = n2;
                    float n3 = EvaluateCivEmblemMask(civ, emblem, nx, ny + outlineStep);
                    if (n3 > mOut) mOut = n3;
                    float n4 = EvaluateCivEmblemMask(civ, emblem, nx, ny - outlineStep);
                    if (n4 > mOut) mOut = n4;

                    if (mOut <= 0.02f) continue;

                    Color dst = px[y * w + x];
                    if (mOut > 0.15f)
                    {
                        dst = Color.Lerp(dst, outline, Mathf.Clamp01(mOut) * 0.72f);
                    }
                    if (m > 0.01f)
                    {
                        dst = Color.Lerp(dst, fg, Mathf.Clamp01(m));
                    }
                    px[y * w + x] = dst;
                }
            });
        }

        private static float EvaluateCivEmblemMask(int civ, int emblem, float x, float y)
        {
            float ax = Mathf.Abs(x);
            float r = Mathf.Sqrt(x * x + y * y);

            switch (civ)
            {
                case CivEastAsia:
                    switch (emblem % 5)
                    {
                        case 0: // 龙珠金环（盘龙绕珠）
                        {
                            float ring = Band(Mathf.Abs(r - 0.72f), 0.14f) * (1f - Disc(x - 0.55f, y + 0.45f, 0.25f));
                            float head = Disc(x - 0.52f, y - 0.46f, 0.20f);
                            float pearl = Disc(x, y, 0.24f);
                            float spikes = Band(Mathf.Abs(r - 0.88f), 0.06f) * (Mathf.Sin(Mathf.Atan2(y, x) * 14f) > 0.2f ? 1f : 0f);
                            return Mathf.Max(Mathf.Max(ring, head), Mathf.Max(pearl, spikes));
                        }
                        case 1: // 太极双鱼
                        {
                            if (r > 0.88f) return 0f;
                            float border = Band(Mathf.Abs(r - 0.84f), 0.05f);
                            float sEdge = (y > 0f)
                                ? (Disc(x, y - 0.42f, 0.42f) > 0.5f ? 1f : (x > 0f ? 1f : 0f))
                                : (Disc(x, y + 0.42f, 0.42f) > 0.5f ? 0f : (x > 0f ? 1f : 0f));
                            float dotTop = Disc(x, y - 0.42f, 0.13f);
                            float dotBot = Disc(x, y + 0.42f, 0.13f);
                            float yang = Mathf.Clamp01(sEdge - dotTop + dotBot);
                            return Mathf.Max(border, yang);
                        }
                        case 2: // 玉璧玄环
                        {
                            float outer = Disc(x, y, 0.84f);
                            float hole = Disc(x, y, 0.30f);
                            float groove = Band(Mathf.Abs(r - 0.56f), 0.04f);
                            return Mathf.Clamp01(outer - hole - groove * 0.55f);
                        }
                        case 3: // 青铜三足鼎
                        {
                            float bowl = Disc(x * 1.05f, (y - 0.04f) * 1.35f, 0.58f) * SharpLe(0.24f, y);
                            float rim = Box(x, y - 0.26f, 0.62f, 0.09f);
                            float earL = Band(Mathf.Abs(Mathf.Sqrt((ax - 0.52f) * (ax - 0.52f) + (y - 0.42f) * (y - 0.42f)) - 0.14f), 0.06f);
                            float legSide = Box(ax - 0.38f, y + 0.54f, 0.09f, 0.28f);
                            float legMid = Box(x, y + 0.56f, 0.08f, 0.26f);
                            return Mathf.Max(Mathf.Max(bowl, rim), Mathf.Max(earL, Mathf.Max(legSide, legMid)));
                        }
                        default: // 先天三爻圆徽
                        {
                            float ring = Band(Mathf.Abs(r - 0.84f), 0.08f);
                            float barTop = Box(x, y - 0.38f, 0.52f, 0.09f);
                            float barMid = Box(x, y, 0.52f, 0.09f) * (1f - Box(x, y, 0.11f, 0.12f));
                            float barBot = Box(x, y + 0.38f, 0.52f, 0.09f);
                            return Mathf.Max(ring, Mathf.Max(barTop, Mathf.Max(barMid, barBot)));
                        }
                    }

                case CivWestern:
                    switch (emblem % 9)
                    {
                        case 0: // 双头鹰
                        {
                            float wing = SharpLe(0.83f, ax) * SharpLe(0.19f, Mathf.Abs(y - 0.10f - ax * 0.20f));
                            float torso = Disc(x * 1.4f, y + 0.06f, 0.30f);
                            float heads = Disc(ax - 0.24f, y - 0.48f, 0.15f);
                            float crown = Box(x, y - 0.70f, 0.20f, 0.07f);
                            float tail = Box(x, y + 0.52f, 0.22f, 0.22f);
                            return Mathf.Max(Mathf.Max(wing, torso), Mathf.Max(heads, Mathf.Max(crown, tail)));
                        }
                        case 1: // 沿海船锚
                        {
                            float shaft = Box(x, y, 0.09f, 0.74f);
                            float stock = Box(x, y - 0.46f, 0.42f, 0.08f);
                            float ring = Band(Mathf.Abs(Mathf.Sqrt(x * x + (y - 0.68f) * (y - 0.68f)) - 0.14f), 0.05f);
                            float fluke = Band(Mathf.Abs(Mathf.Sqrt(x * x + (y + 0.22f) * (y + 0.22f)) - 0.56f), 0.09f) * SharpLe(-0.22f, y);
                            return Mathf.Max(Mathf.Max(shaft, stock), Mathf.Max(ring, fluke));
                        }
                        case 2: // 山地城门堡垒
                        {
                            float tower = Box(x, y + 0.08f, 0.46f, 0.52f);
                            float merlon = Box(x, y - 0.48f, 0.54f, 0.14f) * (1f - Box(ax - 0.24f, y - 0.58f, 0.09f, 0.09f));
                            float gate = Disc(x, y + 0.36f, 0.18f) + Box(x, y + 0.48f, 0.18f, 0.18f);
                            return Mathf.Clamp01(Mathf.Max(tower, merlon) - gate);
                        }
                        case 3: // 平原战马/马蹄铁
                        {
                            float shoe = Band(Mathf.Abs(r - 0.56f), 0.14f) * SharpGe(-0.42f, y);
                            float spear = Box(x, y, 0.07f, 0.80f);
                            float tip = SharpLe(0.20f, ax + (y - 0.55f) * 0.7f) * SharpGe(0.50f, y) * SharpLe(0.87f, y);
                            return Mathf.Max(shoe, Mathf.Max(spear, tip));
                        }
                        case 4: // 商贸金币天平
                        {
                            float coin = Band(Mathf.Abs(r - 0.66f), 0.10f);
                            float beam = Box(x, y - 0.28f, 0.54f, 0.06f);
                            float pillar = Box(x, y + 0.04f, 0.07f, 0.44f);
                            float pans = Disc(ax - 0.42f, y + 0.14f, 0.16f);
                            return Mathf.Max(Mathf.Max(coin, beam), Mathf.Max(pillar, pans));
                        }
                        case 5: // 双剑盾
                        {
                            float d1 = Mathf.Abs(x - y) * 0.7071f;
                            float d2 = Mathf.Abs(x + y) * 0.7071f;
                            float b1 = Band(d1, 0.08f) * SharpLe(0.80f, Mathf.Abs(x + y) * 0.7071f);
                            float b2 = Band(d2, 0.08f) * SharpLe(0.80f, Mathf.Abs(x - y) * 0.7071f);
                            float centerShield = Disc(x * 1.15f, y, 0.34f);
                            return Mathf.Max(Mathf.Max(b1, b2), centerShield);
                        }
                        case 6: // 鸢尾花
                        {
                            float center = Disc(x * 2.1f, y - 0.12f, 0.62f) * SharpGe(-0.15f, y);
                            float side = Disc((ax - 0.38f) * 1.5f, (y - 0.04f) * 1.25f, 0.38f) * (1f - Disc((ax - 0.52f) * 1.8f, y + 0.06f, 0.24f));
                            float tie = Box(x, y + 0.24f, 0.46f, 0.09f);
                            float baseFan = Disc(x * 1.4f, y + 0.52f, 0.26f);
                            return Mathf.Max(Mathf.Max(center, side), Mathf.Max(tie, baseFan));
                        }
                        case 7: // 雄狮
                        {
                            float ang = Mathf.Atan2(y + 0.05f, x);
                            float maneR = 0.58f + Mathf.Sin(ang * 10f) * 0.11f;
                            float mane = SharpLe(maneR, Mathf.Sqrt(x * x + (y + 0.05f) * (y + 0.05f)));
                            float eyes = Disc(ax - 0.18f, y - 0.04f, 0.075f);
                            float crown = Box(x, y - 0.66f, 0.32f, 0.12f);
                            return Mathf.Clamp01(Mathf.Max(mane - eyes * 0.8f, crown));
                        }
                        default: // 铁十字
                        {
                            float fh = 0.12f + ax * 0.28f;
                            float fv = 0.12f + Mathf.Abs(y) * 0.28f;
                            float ah = SharpLe(fh, Mathf.Abs(y)) * SharpLe(0.76f, ax);
                            float av = SharpLe(fv, ax) * SharpLe(0.76f, Mathf.Abs(y));
                            return Mathf.Max(ah, av);
                        }
                    }

                case CivMENA: // 严格无生灵偶像几何与器物
                    switch (emblem % 4)
                    {
                        case 0: // 八角星新月
                        {
                            float cres = Mathf.Clamp01(Disc(x + 0.14f, y, 0.66f) - Disc(x - 0.12f, y - 0.03f, 0.54f));
                            float sx = x - 0.32f;
                            float sy = y;
                            float sr = Mathf.Sqrt(sx * sx + sy * sy);
                            float sang = Mathf.Atan2(sy, sx);
                            float starR = 0.22f + Mathf.Cos(sang * 8f) * 0.08f;
                            float star = SharpLe(starR, sr);
                            return Mathf.Max(cres, star);
                        }
                        case 1: // 双弯刀新月
                        {
                            float cres = Mathf.Clamp01(Disc(x, y - 0.18f, 0.44f) - Disc(x, y - 0.30f, 0.38f));
                            float saberL = Band(Mathf.Abs(Mathf.Sqrt((x + 0.34f) * (x + 0.34f) + (y + 0.16f) * (y + 0.16f)) - 0.56f), 0.07f) * SharpLe(0.20f, y);
                            float saberR = Band(Mathf.Abs(Mathf.Sqrt((x - 0.34f) * (x - 0.34f) + (y + 0.16f) * (y + 0.16f)) - 0.56f), 0.07f) * SharpLe(0.20f, y);
                            return Mathf.Max(cres, Mathf.Max(saberL, saberR));
                        }
                        case 2: // 尖拱门伊万 + 顶星
                        {
                            float frame = Box(x, y + 0.04f, 0.64f, 0.72f);
                            float innerArch = Box(x, y + 0.22f, 0.36f, 0.42f) + Disc((ax - 0.14f) * 1.1f, y - 0.14f, 0.42f) * SharpLe(0.38f, ax);
                            float archOutline = Mathf.Clamp01(frame - innerArch * 0.92f);
                            float lantern = Disc(x, y + 0.06f, 0.14f);
                            return Mathf.Max(archOutline, lantern);
                        }
                        default: // 交错八角星轮（Rub el Hizb）
                        {
                            float sq1 = Box(x, y, 0.56f, 0.56f);
                            float rx = (x - y) * 0.7071f;
                            float ry = (x + y) * 0.7071f;
                            float sq2 = Box(rx, ry, 0.56f, 0.56f);
                            float hole = Disc(x, y, 0.24f);
                            float dot = Disc(x, y, 0.10f);
                            return Mathf.Max(Mathf.Clamp01(Mathf.Max(sq1, sq2) - hole), dot);
                        }
                    }

                case CivJapanese: // 圆形家纹 Kamon
                {
                    float ring = Band(Mathf.Abs(r - 0.82f), 0.07f);
                    float inner = 0f;
                    switch (emblem % 7)
                    {
                        case 0: // 三巴纹（Mitsudomoe）
                        {
                            for (int i = 0; i < 3; i++)
                            {
                                float a = i * 2.0944f + 0.4f;
                                float bx = Mathf.Cos(a) * 0.32f;
                                float by = Mathf.Sin(a) * 0.32f;
                                inner = Mathf.Max(inner, Disc(x - bx, y - by, 0.24f));
                                float tx = Mathf.Cos(a + 0.95f) * 0.46f;
                                float ty = Mathf.Sin(a + 0.95f) * 0.46f;
                                inner = Mathf.Max(inner, Disc(x - tx, y - ty, 0.13f));
                            }
                            break;
                        }
                        case 1: // 十六瓣菊纹
                        {
                            float ang = Mathf.Atan2(y, x);
                            float pr = 0.58f + Mathf.Abs(Mathf.Cos(ang * 8f)) * 0.16f;
                            inner = SharpLe(pr, r);
                            float core = Band(Mathf.Abs(r - 0.18f), 0.04f);
                            inner = Mathf.Clamp01(inner - core * 0.65f);
                            break;
                        }
                        case 2: // 三叶葵纹
                        {
                            for (int i = 0; i < 3; i++)
                            {
                                float a = i * 2.0944f - 1.5708f;
                                float lx = Mathf.Cos(a) * 0.34f;
                                float ly = Mathf.Sin(a) * 0.34f;
                                inner = Mathf.Max(inner, Disc(x - lx, y - ly, 0.26f));
                            }
                            inner = Mathf.Clamp01(inner - Disc(x, y, 0.12f));
                            break;
                        }
                        case 3: // 丸内波涛
                        {
                            float wave1 = Band(Mathf.Abs(y + 0.12f - Mathf.Sin(x * 5.2f) * 0.18f), 0.11f) * Disc(x, y, 0.68f);
                            float wave2 = Band(Mathf.Abs(y - 0.24f - Mathf.Sin(x * 5.2f + 1.2f) * 0.14f), 0.09f) * Disc(x, y, 0.68f);
                            inner = Mathf.Max(wave1, wave2);
                            break;
                        }
                        case 4: // 折扇纹
                        {
                            float ang = Mathf.Atan2(y + 0.38f, x);
                            float fr = Mathf.Sqrt(x * x + (y + 0.38f) * (y + 0.38f));
                            if (ang > 0.65f && ang < 2.49f && fr > 0.22f && fr < 0.96f)
                            {
                                inner = 1f;
                            }
                            break;
                        }
                        case 5: // 神道鸟居
                        {
                            float col = Box(ax - 0.30f, y + 0.08f, 0.08f, 0.50f);
                            float topBar = Box(x, y - 0.44f, 0.62f, 0.09f);
                            float subBar = Box(x, y - 0.22f, 0.48f, 0.07f);
                            inner = Mathf.Max(col, Mathf.Max(topBar, subBar));
                            break;
                        }
                        default: // 五瓣梅纹
                        {
                            for (int i = 0; i < 5; i++)
                            {
                                float a = i * 1.2566f + 0.314f;
                                inner = Mathf.Max(inner, Disc(x - Mathf.Cos(a) * 0.36f, y - Mathf.Sin(a) * 0.36f, 0.22f));
                            }
                            inner = Mathf.Max(inner, Disc(x, y, 0.16f));
                            break;
                        }
                    }
                    return Mathf.Max(ring, inner);
                }

                case CivSteppe:
                    switch (emblem % 4)
                    {
                        case 0: // 苏鲁锭三叉戟
                        {
                            float shaft = Box(x, y + 0.08f, 0.08f, 0.72f);
                            float midProng = Box(x, y - 0.36f, 0.10f, 0.42f);
                            float sideProng = Box(ax - 0.38f, y - 0.32f, 0.08f, 0.34f);
                            float cross = Box(x, y - 0.02f, 0.44f, 0.09f);
                            return Mathf.Max(Mathf.Max(shaft, midProng), Mathf.Max(sideProng, cross));
                        }
                        case 1: // 苍狼首
                        {
                            float head = Disc(x * 1.1f, y - 0.04f, 0.38f);
                            float snout = Box(x - 0.30f, y + 0.06f, 0.28f, 0.16f);
                            float earL = Box((x + 0.26f) + (y - 0.44f) * 0.3f, y - 0.44f, 0.12f, 0.22f);
                            float earR = Box((x - 0.06f) - (y - 0.46f) * 0.3f, y - 0.46f, 0.12f, 0.22f);
                            float eye = Disc(x - 0.10f, y - 0.08f, 0.07f);
                            return Mathf.Clamp01(Mathf.Max(Mathf.Max(head, snout), Mathf.Max(earL, earR)) - eye);
                        }
                        case 2: // 金鹰展翼
                        {
                            float wing = SharpLe(0.86f, ax) * SharpLe(0.16f, Mathf.Abs(y - 0.12f - ax * 0.24f));
                            float body = Disc(x * 1.5f, y + 0.04f, 0.28f);
                            float head = Disc(x, y - 0.50f, 0.15f);
                            return Mathf.Max(wing, Mathf.Max(body, head));
                        }
                        default: // 烈日苍穹（太阳+仰月）
                        {
                            float sun = Disc(x, y - 0.24f, 0.28f);
                            float cres = Mathf.Clamp01(Disc(x, y + 0.12f, 0.54f) - Disc(x, y - 0.04f, 0.46f));
                            float flame = Disc(x, y - 0.64f, 0.14f);
                            return Mathf.Max(sun, Mathf.Max(cres, flame));
                        }
                    }

                default: // 高棉/印度南亚
                    switch (emblem % 5)
                    {
                        case 0: // 八瓣莲花
                        {
                            float ang = Mathf.Atan2(y, x);
                            float petalR = 0.52f + Mathf.Abs(Mathf.Sin(ang * 4f)) * 0.30f;
                            float lotus = SharpLe(petalR, r);
                            float core = Band(Mathf.Abs(r - 0.22f), 0.04f);
                            return Mathf.Clamp01(lotus - core * 0.6f);
                        }
                        case 1: // 八辐法轮 Dharmachakra
                        {
                            float rim = Band(Mathf.Abs(r - 0.72f), 0.09f);
                            float hub = Disc(x, y, 0.20f);
                            float ang = Mathf.Atan2(y, x);
                            float spoke = SharpLe(0.07f, Mathf.Abs(Mathf.Sin(ang * 4f)) * r) * SharpLe(0.71f, r);
                            return Mathf.Max(rim, Mathf.Max(hub, spoke));
                        }
                        case 2: // 佛塔宝刹
                        {
                            float baseTier = Box(x, y + 0.52f, 0.64f, 0.16f);
                            float midTier = Box(x, y + 0.24f, 0.46f, 0.18f);
                            float dome = Disc(x * 1.1f, y - 0.04f, 0.36f) * SharpGe(-0.03f, y);
                            float spire = SharpLe(0.14f, ax + (y - 0.28f) * 0.30f) * SharpGe(0.28f, y) * SharpLe(0.83f, y);
                            return Mathf.Max(Mathf.Max(baseTier, midTier), Mathf.Max(dome, spire));
                        }
                        case 3: // 白象剪影
                        {
                            float body = Disc((x + 0.12f) * 0.88f, y + 0.02f, 0.42f);
                            float head = Disc(x - 0.40f, y - 0.14f, 0.24f);
                            float trunk = Box(x - 0.58f, y + 0.14f, 0.09f, 0.32f);
                            float legF = Box(x - 0.26f, y + 0.44f, 0.10f, 0.24f);
                            float legB = Box(x + 0.26f, y + 0.44f, 0.10f, 0.24f);
                            return Mathf.Max(Mathf.Max(body, head), Mathf.Max(trunk, Mathf.Max(legF, legB)));
                        }
                        default: // 圣山朝日
                        {
                            float mtn = SharpLe(0.68f, ax + (y + 0.55f) * 0.72f) * SharpGe(-0.57f, y) * SharpLe(0.27f, y);
                            float sun = Disc(x, y - 0.44f, 0.24f);
                            return Mathf.Max(mtn, sun);
                        }
                    }
            }
        }

        // =========================================================================
        // 5. 帝王装饰、宗主 Canton 缩略与布面织纹褶皱后期
        // =========================================================================

        private static void DrawImperialHaloDisc(Color[] px, int w, int h, float cxNorm, float cyNorm, float radNorm, Color fill, Color gold)
        {
            float cx = cxNorm * w;
            float cy = cyNorm * h;
            float rad = radNorm * h;
            for (int y = 4; y < h - 4; y++)
            {
                for (int x = 4; x < w - 4; x++)
                {
                    float d = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                    if (d <= rad)
                    {
                        px[y * w + x] = (d >= rad - 5.2f) ? gold : Color.Lerp(px[y * w + x], fill, 0.45f);
                    }
                }
            }
        }

        private static void DrawRightTasselFringe(Color[] px, int w, int h, Color gold, Color baseCol)
        {
            for (int y = 4; y < h - 4; y++)
            {
                bool strand = ((y % 8) < 4);
                for (int x = w - 12; x < w - 2; x++)
                {
                    px[y * w + x] = strand ? gold : Color.Lerp(baseCol, gold, 0.35f);
                }
            }
        }

        private static Color32[] DownsampleCantonThumb(Color[] raw)
        {
            Color32[] thumb = new Color32[CantonThumbW * CantonThumbH];
            for (int cy = 0; cy < CantonThumbH; cy++)
            {
                int sy = Mathf.Clamp((int)((float)cy / CantonThumbH * FlagHeight), 0, FlagHeight - 1);
                int srcRow = sy * FlagWidth;
                int dstRow = cy * CantonThumbW;
                for (int cx = 0; cx < CantonThumbW; cx++)
                {
                    int sx = Mathf.Clamp((int)((float)cx / CantonThumbW * FlagWidth), 0, FlagWidth - 1);
                    thumb[dstRow + cx] = (Color32)raw[srcRow + sx];
                }
            }
            return thumb;
        }

        private static void BlitHegemonCanton(Color[] dst, int w, int h, Color32[] hegemonThumb, Color gold)
        {
            const int cw = CantonThumbW;
            const int ch = CantonThumbH;
            int y0 = h - ch - 4;
            int x0 = 4;

            for (int cy = 0; cy < ch; cy++)
            {
                int srcRow = cy * cw;
                int dstRow = (y0 + cy) * w + x0;
                for (int cx = 0; cx < cw; cx++)
                {
                    bool border = cx <= 1 || cy <= 1 || cx >= cw - 2 || cy >= ch - 2;
                    dst[dstRow + cx] = border ? gold : (Color)hegemonThumb[srcRow + cx];
                }
            }
        }

        private static void DrawEastAsiaVassalHoistBand(Color[] dst, int w, int h, Color32[] hegemonThumb, Color gold)
        {
            // 华夏藩属 (2x HD)：旗杆侧 28px 宗主色竖带 + 金边 + 左上角 64x44 宗主旗印
            Color hegemonTint = (Color)hegemonThumb[(CantonThumbH / 2) * CantonThumbW + (CantonThumbW / 2)];
            for (int y = 4; y < h - 4; y++)
            {
                for (int x = 4; x < 32; x++)
                {
                    bool isGoldTrim = x >= 29 || x <= 5;
                    dst[y * w + x] = isGoldTrim ? gold : hegemonTint;
                }
            }
            const int mw = 64;
            const int mh = 44;
            int y0 = h - mh - 6;
            for (int cy = 0; cy < mh; cy++)
            {
                int sy = Mathf.Clamp((int)((float)cy / mh * CantonThumbH), 0, CantonThumbH - 1);
                int srcRow = sy * CantonThumbW;
                int dstRow = (y0 + cy) * w + 6;
                for (int cx = 0; cx < mw; cx++)
                {
                    int sx = Mathf.Clamp((int)((float)cx / mw * CantonThumbW), 0, CantonThumbW - 1);
                    bool b = cx <= 1 || cy <= 1 || cx >= mw - 2 || cy >= mh - 2;
                    dst[dstRow + cx] = b ? gold : (Color)hegemonThumb[srcRow + sx];
                }
            }
        }

        private static void DrawMenaSteppeVassalHoist(Color[] dst, int w, int h, Color32[] hegemonThumb, Color gold)
        {
            // 大食/草原藩属：旗杆侧宗主三角楔 + 鎏金镶边
            Color hegTint = (Color)hegemonThumb[(CantonThumbH / 2) * CantonThumbW + (CantonThumbW / 2)];
            for (int y = 4; y < h - 4; y++)
            {
                float v = (float)y / h;
                float edge = 0.28f - Mathf.Abs(v - 0.5f) * 0.54f;
                int xMax = Mathf.Clamp((int)(edge * w), 0, w - 5);
                for (int x = 4; x < xMax; x++)
                {
                    bool trim = x >= xMax - 3 || x <= 6;
                    dst[y * w + x] = trim ? gold : hegTint;
                }
            }
        }

        private static void FillRepublicModernField(Color[] px, int w, int h, int division, Color c1, Color c3, Color ivory, Color gold)
        {
            int mode = ((division % 3) + 3) % 3;
            DrawRows(0,h,y =>
            {
                float v = (y + 0.5f) / h;
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w;
                    if (mode == 0)
                        px[row + x] = u < 0.333f ? c1 : (u < 0.666f ? ivory : c3);
                    else if (mode == 1)
                        px[row + x] = v > 0.666f ? c1 : (v > 0.333f ? ivory : c3);
                    else
                        px[row + x] = (u < 0.38f && v > 0.45f) ? c1 : (((int)(v * 7f) & 1) == 0 ? c3 : ivory);
                }
            });
            // Subtle civic gold hem
            for (int x = 4; x < w - 4; x++)
            {
                px[4 * w + x] = gold;
                px[(h - 5) * w + x] = gold;
            }
        }

        private static void DrawTribalTatteredFlyBorder(Color[] px, int w, int h, Color deepInk, Color accent)
        {
            // 部落粗麻破边燕尾战旗感（飞端暗褐锯齿 + 粗绳边）
            for (int y = 4; y < h - 4; y++)
            {
                float notch = 16f + Mathf.Abs(((y % 28) - 14f)) * 1.1f;
                int xCut = w - 4 - (int)notch;
                for (int x = Math.Max(4, xCut); x < w - 4; x++)
                {
                    px[y * w + x] = (x <= xCut + 3) ? accent : Color.Lerp(px[y * w + x], deepInk, 0.78f);
                }
            }
        }

        private static void DrawJuntaMartialOverlay(Color[] px, int w, int h, Color deepInk, Color gold)
        {
            // 对齐《萬國沙盤》JN_EL 军政府：黑顶条 + 黑斜带金边
            for (int y = 4; y < h - 4; y++)
            {
                float v = (float)y / h;
                int row = y * w;
                for (int x = 4; x < w - 4; x++)
                {
                    float u = (float)x / w;
                    if (v > 0.86f)
                    {
                        px[row + x] = (v < 0.88f) ? gold : deepInk;
                        continue;
                    }
                    float diag = Mathf.Abs((u - 0.5f) * 1.15f - (v - 0.5f));
                    if (diag < 0.085f)
                    {
                        px[row + x] = (diag > 0.068f) ? gold : deepInk;
                    }
                }
            }
        }

        private static void DrawImperialGoldDoubleFrame(Color[] px, int w, int h, Color gold, Color deepInk)
        {
            for (int y = 4; y < h - 4; y++)
            {
                int dy = Math.Min(y, h - 1 - y);
                int row = y * w;
                for (int x = 4; x < w - 4; x++)
                {
                    int dx = Math.Min(x, w - 1 - x);
                    int d = Math.Min(dx, dy);
                    if (d == 6 || d == 7 || d == 12) px[row + x] = gold;
                    else if (d == 9 || d == 10) px[row + x] = Color.Lerp(px[row + x], deepInk, 0.45f);
                }
            }
        }

        private static void DrawSouthAsiaRoyalCanopy(Color[] px, int w, int h, float cxNorm, int tiers, Color gold, Color deepInk)
        {
            // 南亚王权多层级华盖（顶中位置）
            float cx = cxNorm * w;
            for (int t = 0; t < tiers; t++)
            {
                int yBase = h - 14 - t * 6;
                int halfW = 10 + t * 6;
                for (int x = Math.Max(6, (int)(cx - halfW)); x <= Math.Min(w - 7, (int)(cx + halfW)); x++)
                {
                    if (yBase >= 4 && yBase < h - 4) px[yBase * w + x] = gold;
                    if (yBase - 1 >= 4 && yBase - 1 < h - 4) px[(yBase - 1) * w + x] = gold;
                    if (yBase - 2 >= 4 && yBase - 2 < h - 4) px[(yBase - 2) * w + x] = deepInk;
                }
            }
        }

        private static void DrawRepublicStarRing(Color[] px, int w, int h, float cxNorm, float cyNorm, float radNorm, Color gold, Color deepInk)
        {
            // 共和星环（8 颗金色五角小星环绕中心徽）
            const int starCount = 8;
            for (int i = 0; i < starCount; i++)
            {
                float a = i * (Mathf.PI * 2f / starCount) + Mathf.PI * 0.5f;
                float sx = cxNorm + Mathf.Cos(a) * radNorm * ((float)h / w);
                float sy = cyNorm + Mathf.Sin(a) * radNorm;
                StampStar5(px, w, h, sx, sy, 0.048f, gold, deepInk);
            }
        }

        private static void DrawTopTierCrown(Color[] px, int w, int h, float cxNorm, int spikes, Color gold, Color deepInk)
        {
            float cx = cxNorm * w;
            float cy = h * 0.87f;
            float hw = spikes >= 5 ? 24f : 18f;
            float hh = 10f;
            int x0 = Math.Max(6, (int)(cx - hw - 2));
            int x1 = Math.Min(w - 7, (int)(cx + hw + 2));
            int y0 = Math.Max(6, (int)(cy - hh - 2));
            int y1 = Math.Min(h - 7, (int)(cy + hh + 2));
            for (int y = y0; y <= y1; y++)
            {
                float ny = (y - cy) / hh;
                for (int x = x0; x <= x1; x++)
                {
                    float nx = (x - cx) / hw;
                    if (Mathf.Abs(nx) > 1.05f || ny < -0.95f || ny > 1.05f) continue;
                    bool baseBand = ny >= -0.75f && ny <= -0.15f && Mathf.Abs(nx) <= 0.92f;
                    float wave = Mathf.Abs(Mathf.Sin((nx * 0.5f + 0.5f) * Mathf.PI * spikes));
                    bool prong = ny > -0.15f && ny <= (0.15f + wave * 0.78f) && Mathf.Abs(nx) <= 0.92f;
                    if (baseBand || prong)
                    {
                        bool edge = ny <= -0.62f || Mathf.Abs(nx) >= 0.84f;
                        px[y * w + x] = edge ? deepInk : gold;
                    }
                }
            }
        }

        private static void StampStar5(Color[] px, int w, int h, float cxNorm, float cyNorm, float radNorm, Color fg, Color outline)
        {
            float cx = cxNorm * w;
            float cy = cyNorm * h;
            float rad = radNorm * h;
            int minX = Math.Max(4, (int)(cx - rad * 1.25f));
            int maxX = Math.Min(w - 5, (int)(cx + rad * 1.25f));
            int minY = Math.Max(4, (int)(cy - rad * 1.25f));
            int maxY = Math.Min(h - 5, (int)(cy + rad * 1.25f));
            for (int y = minY; y <= maxY; y++)
            {
                float ny = (y - cy) / rad;
                for (int x = minX; x <= maxX; x++)
                {
                    float nx = (x - cx) / rad;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float ang = Mathf.Atan2(ny, nx) - Mathf.PI * 0.5f;
                    float starR = 0.62f + 0.36f * Mathf.Cos(ang * 5f);
                    if (r <= starR) px[y * w + x] = fg;
                    else if (r <= starR + 0.14f) px[y * w + x] = Color.Lerp(px[y * w + x], outline, 0.70f);
                }
            }
        }

        private static void StampReligionSacredSeal(Color[] px, int w, int h, string relTypeKey, int civ, float cxNorm, float cyNorm, float radNorm, Color fg, Color outline)
        {
            float cx = cxNorm * w;
            float cy = cyNorm * h;
            float rad = radNorm * h;
            int minX = Math.Max(4, (int)(cx - rad * 1.25f));
            int maxX = Math.Min(w - 5, (int)(cx + rad * 1.25f));
            int minY = Math.Max(4, (int)(cy - rad * 1.25f));
            int maxY = Math.Min(h - 5, (int)(cy + rad * 1.25f));
            float step = 1.5f / Math.Max(1f, rad);

            DrawRows(minY,maxY+1,y =>
            {
                float ny = (y - cy) / rad;
                for (int x = minX; x <= maxX; x++)
                {
                    float nx = (x - cx) / rad;
                    float m = EvalReligionSealMask(relTypeKey, civ, nx, ny);
                    if (m >= 0.95f) { px[y * w + x] = fg; continue; }
                    float mOut = Mathf.Max(m,
                        Mathf.Max(
                            Mathf.Max(EvalReligionSealMask(relTypeKey, civ, nx + step, ny), EvalReligionSealMask(relTypeKey, civ, nx - step, ny)),
                            Mathf.Max(EvalReligionSealMask(relTypeKey, civ, nx, ny + step), EvalReligionSealMask(relTypeKey, civ, nx, ny - step))));
                    if (mOut <= 0.04f) continue;
                    Color dst = px[y * w + x];
                    if (mOut > 0.15f) dst = Color.Lerp(dst, outline, Mathf.Clamp01(mOut) * 0.72f);
                    if (m > 0.02f) dst = Color.Lerp(dst, fg, Mathf.Clamp01(m));
                    px[y * w + x] = dst;
                }
            });
        }

        private static float EvalReligionSealMask(string relTypeKey, int civ, float x, float y)
        {
            float r = Mathf.Sqrt(x * x + y * y);
            if (relTypeKey == "mono")
            {
                if (civ == CivMENA)
                {
                    float cres = Mathf.Clamp01(Disc(x + 0.14f, y, 0.70f) - Disc(x - 0.12f, y, 0.56f));
                    float star = Disc(x - 0.34f, y, 0.18f);
                    return Mathf.Max(cres, star);
                }
                float vBar = Box(x, y, 0.16f, 0.78f);
                float hBar = Box(x, y - 0.18f, 0.58f, 0.16f);
                return Mathf.Max(vBar, hBar);
            }
            if (relTypeKey == "poly")
            {
                float ang = Mathf.Atan2(y, x);
                float sr = 0.52f + 0.28f * Mathf.Abs(Mathf.Cos(ang * 4f));
                return SharpLe(sr, r);
            }
            if (relTypeKey == "ances")
            {
                float outer = Disc(x, y, 0.80f);
                float inner = Disc(x, y, 0.34f);
                return Mathf.Clamp01(outer - inner);
            }
            if (relTypeKey == "phil")
            {
                float rim = Band(Mathf.Abs(r - 0.70f), 0.10f);
                float hub = Disc(x, y, 0.22f);
                float ang = Mathf.Atan2(y, x);
                float spoke = SharpLe(0.08f, Mathf.Abs(Mathf.Sin(ang * 4f)) * r) * SharpLe(0.70f, r);
                return Mathf.Max(rim, Mathf.Max(hub, spoke));
            }
            // anim: 螺旋图腾环
            float angA = Mathf.Atan2(y, x);
            float sp = Band(Mathf.Abs(r - (0.20f + ((angA + Mathf.PI) / (2f * Mathf.PI)) * 0.58f)), 0.11f);
            return Mathf.Max(sp, Disc(x, y, 0.18f));
        }

        private static int ResolveGov(Kingdom k)
        {
            if (k == null) return CK3InstitutionSystem.GovFeudal;
            KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
            if (info != null && info.Gov >= 0) return info.Gov;
            return CK3InstitutionSystem.GovFeudal;
        }

        private static bool IsJuntaFlagState(Kingdom k, int gov)
        {
            if (k == null || !k.isAlive()) return false;
            KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
            if (info == null) return false;
            if (info.Mandate < 32 && info.CrownAuth >= 2 && info.MilitaryCount > 0) return true;
            if (gov == CK3InstitutionSystem.GovAdministrative && info.MilitaryCount >= 2 && info.MilitaryCount > info.CivicCount + 1) return true;
            return false;
        }

        private static void ResolveReligionSealInfo(Kingdom k, out string relTypeKey, out bool isTheocratic, out bool isDevout)
        {
            relTypeKey = string.Empty;
            isTheocratic = false;
            isDevout = false;
            if (k == null || !k.isAlive()) return;
            Religion rel = k.getReligion();
            if (rel == null || !rel.isAlive()) return;
            WanguoReligionRecord rec = CK3WanguoMetaSystem.GetOrCreateReligion(rel);
            if (rec == null) return;
            relTypeKey = rec.RelTypeKey ?? string.Empty;
            string pol = (rec.Doctrines != null && rec.Doctrines.Length > 5) ? rec.Doctrines[5] : string.Empty;
            isTheocratic = pol == "教权至上" || pol == "政教合一";
            isDevout = rec.ZealScore >= 65;
        }

        private static string ReligionSealLabelZh(string relTypeKey)
        {
            if (relTypeKey == "mono") return "一神圣徽";
            if (relTypeKey == "poly") return "日轮多神徽";
            if (relTypeKey == "ances") return "礼教玉璧徽";
            if (relTypeKey == "phil") return "莲华法轮徽";
            if (relTypeKey == "anim") return "祖灵萨满徽";
            return "国教圣徽";
        }

        private static bool TryParseFlagSpec(string raw, int civ, out FlagSpec spec)
        {
            spec = default(FlagSpec);
            if (string.IsNullOrEmpty(raw)) return false;
            string[] parts = raw.Split('|');
            int s, d, e;
            if (parts.Length >= 3 &&
                int.TryParse(parts[0], out s) &&
                int.TryParse(parts[1], out d) &&
                int.TryParse(parts[2], out e))
            {
                spec = new FlagSpec
                {
                    Seed = Math.Abs(s),
                    Division = ((d % GetDivisionCount(civ)) + GetDivisionCount(civ)) % GetDivisionCount(civ),
                    Emblem = ((e % GetEmblemCount(civ)) + GetEmblemCount(civ)) % GetEmblemCount(civ)
                };
                return true;
            }
            return false;
        }

        private static bool RecordRealmFlagSnapshotIfChanged(Kingdom k, int curYear, string explicitReason, bool forceRecord = false)
        {
            if (k == null || !k.isAlive() || !k.isCiv() || k.wild) return false;
            EnsureLoaded();

            int arch = CK3InstitutionSystem.GetKingdomArchStyle(k);
            int tier = ResolveTier(k);
            int gov = ResolveGov(k);
            int civ = MapArchToCiv(arch);
            FlagSpec sp = ResolveFlagSpec(k, civ, arch, tier);
            string specStr = string.Format("{0}|{1}|{2}", sp.Seed, sp.Division, sp.Emblem);

            Color primary, secondary;
            ResolveKingdomColors(k, out primary, out secondary);
            string colHex = ColorUtility.ToHtmlStringRGB(primary);

            Kingdom heg = ResolveNonRebelHegemon(k);
            long hegId = heg != null ? heg.id : -1L;

            string relKey;
            bool isTheo, isDev;
            ResolveReligionSealInfo(k, out relKey, out isTheo, out isDev);
            string relSig = relKey + (isTheo ? "T" : (isDev ? "D" : "N"));

            List<FlagHistoryEntry> list;
            if (!HistoryByRealm.TryGetValue(k.id, out list))
            {
                list = new List<FlagHistoryEntry>(4);
                HistoryByRealm[k.id] = list;
            }

            if (list.Count == 0)
            {
                list.Add(new FlagHistoryEntry
                {
                    Year = Math.Max(1, curYear),
                    Spec = specStr,
                    ReasonZh = !string.IsNullOrEmpty(explicitReason) ? explicitReason : "建国初旗",
                    ArchStyle = arch,
                    Tier = tier,
                    Gov = gov,
                    ColorHex = colHex,
                    HegemonId = hegId
                });
                LastRelSigByRealm[k.id] = relSig;
                return true;
            }

            FlagHistoryEntry last = list[list.Count - 1];
            string prevRel;
            LastRelSigByRealm.TryGetValue(k.id, out prevRel);
            bool relChanged = !string.IsNullOrEmpty(prevRel) && !string.Equals(prevRel, relSig, StringComparison.Ordinal);

            bool changed = forceRecord
                || !string.Equals(last.Spec, specStr, StringComparison.Ordinal)
                || last.ArchStyle != arch
                || last.Tier != tier
                || last.Gov != gov
                || last.HegemonId != hegId
                || relChanged;

            if (!changed) return false;

            string reason = explicitReason;
            if (string.IsNullOrEmpty(reason))
            {
                if (hegId > 0L && last.HegemonId <= 0L) reason = "沦为附庸";
                else if (hegId <= 0L && last.HegemonId > 0L) reason = "重获独立";
                else if (gov != last.Gov) reason = "政体改制";
                else if (tier >= CK3InstitutionSystem.TierEmpire && last.Tier < CK3InstitutionSystem.TierEmpire) reason = "登基称帝";
                else if (tier >= CK3InstitutionSystem.TierKingdom && last.Tier < CK3InstitutionSystem.TierKingdom) reason = "晋升称王";
                else if (tier != last.Tier) reason = "晋阶易帜";
                else if (relChanged) reason = "国教易帜";
                else reason = "自订新旗";
            }

            list.Add(new FlagHistoryEntry
            {
                Year = Math.Max(1, curYear),
                Spec = specStr,
                ReasonZh = reason,
                ArchStyle = arch,
                Tier = tier,
                Gov = gov,
                ColorHex = colHex,
                HegemonId = hegId
            });
            LastRelSigByRealm[k.id] = relSig;

            // Keep initial founding flag (index 0) + newest 11 entries (max 12 per realm)
            while (list.Count > MaxHistoryPerRealm)
            {
                list.RemoveAt(1);
            }
            return true;
        }

        private static string CleanField(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace(";", " ").Replace("\n", " ").Replace("\r", " ").Trim();
        }

        private static void EnsureClothShadeLut()
        {
            if (_clothShadeLut != null && _clothShadeLut.Length == FlagWidth * FlagHeight) return;
            const int w = FlagWidth;
            const int h = FlagHeight;
            _clothShadeLut = new float[w * h];
            for (int y = 0; y < h; y++)
            {
                float v = (float)y / (h - 1);
                float vy = (v - 0.5f) * 2f;
                float vy2 = vy * vy;
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    float u = (float)x / (w - 1);
                    float waveAmp = Mathf.Lerp(0.025f, 0.095f, u);
                    float fold = Mathf.Sin(u * 9.8f + 0.4f) * waveAmp +
                                 Mathf.Sin(u * 19.5f - v * 2.2f) * (waveAmp * 0.34f);
                    float weave = (((x + y) & 1) == 0 ? 0.011f : -0.011f) + (((y & 3) == 0) ? 0.008f : 0f);
                    float hoistShadow = (x < 12) ? -0.09f * (1f - x / 12f) : 0f;
                    float ux = (u - 0.5f) * 2f;
                    float edgeVignette = -0.015f * (ux * ux + vy2);
                    _clothShadeLut[row + x] = 1f + fold + weave + hoistShadow + edgeVignette;
                }
            }
        }

        /// <summary>
        /// 零 GC 查表叠加丝绸经纬纹、垂坠波浪光影褶皱、旗杆微阴影与 2px 金属铜金边框。
        /// </summary>
        private static Color32[] ApplyClothAndFrameTo32(Color[] raw)
        {
            EnsureClothShadeLut();
            const int w = FlagWidth;
            const int h = FlagHeight;
            if (_finalScratch32 == null || _finalScratch32.Length != w * h)
                _finalScratch32 = new Color32[w * h];

            Color32[] outPx = _finalScratch32;
            Color32 frameOuter = (Color32)CK3WanguoTheme.ColLineBrass;
            Color32 frameInner = (Color32)CK3WanguoTheme.ColBrass;
            Color32 frameCorner = (Color32)CK3WanguoTheme.ColGold;

            for (int y = 0; y < h; y++)
            {
                bool yOuter = (y == 0 || y == h - 1);
                bool yInner = (y == 1 || y == h - 2);
                bool yCornerBand = (y < 8 || y >= h - 8);
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    bool isOuter = yOuter || x == 0 || x == w - 1;
                    bool isInner = yInner || x == 1 || x == w - 2;
                    if (isOuter || isInner)
                    {
                        bool isCorner = yCornerBand && (x < 8 || x >= w - 8);
                        outPx[row + x] = isCorner ? frameCorner : (isOuter ? frameOuter : frameInner);
                        continue;
                    }

                    int idx = row + x;
                    Color c = raw[idx];
                    float shade = _clothShadeLut[idx] * 255f;
                    int r = (int)(c.r * shade + 0.5f);
                    int g = (int)(c.g * shade + 0.5f);
                    int b = (int)(c.b * shade + 0.5f);
                    if (r < 0) r = 0; else if (r > 255) r = 255;
                    if (g < 0) g = 0; else if (g > 255) g = 255;
                    if (b < 0) b = 0; else if (b > 255) b = 255;
                    outPx[idx] = new Color32((byte)r, (byte)g, (byte)b, 255);
                }
            }

            return outPx;
        }

        // =========================================================================
        // 6. 形制配置读写与文明配色辅助
        // =========================================================================

        private static int MapArchToCiv(int archStyle)
        {
            if (archStyle == CK3InstitutionSystem.ArchEastAsia) return CivEastAsia;
            if (archStyle == CK3InstitutionSystem.ArchJapanese) return CivJapanese;
            if (archStyle == CK3InstitutionSystem.ArchMENA) return CivMENA;
            if (archStyle == CK3InstitutionSystem.ArchSteppe) return CivSteppe;
            if (archStyle == CK3InstitutionSystem.ArchSEAsia || archStyle == CK3InstitutionSystem.ArchIndian) return CivSouthAsia;
            return CivWestern; // ArchWestern & ArchByzantine
        }

        private static int GetDivisionCount(int civ)
        {
            switch (civ)
            {
                case CivEastAsia: return 6;
                case CivWestern: return 12;
                case CivMENA: return 5;
                case CivJapanese: return 5;
                case CivSteppe: return 4;
                default: return 4;
            }
        }

        private static int GetEmblemCount(int civ)
        {
            switch (civ)
            {
                case CivEastAsia: return 5;
                case CivWestern: return 9;
                case CivMENA: return 4;
                case CivJapanese: return 7;
                case CivSteppe: return 4;
                default: return 5;
            }
        }

        private static string ReadRawSpecString(Kingdom k)
        {
            if (k == null || k.data == null) return string.Empty;
            string s;
            k.data.get(FlagSpecKey, out s, string.Empty);
            return s ?? string.Empty;
        }

        private static void SaveFlagSpec(Kingdom k, FlagSpec spec)
        {
            if (k == null || k.data == null) return;
            k.data.set(FlagSpecKey, string.Format("{0}|{1}|{2}", spec.Seed, spec.Division, spec.Emblem));
        }

        private static FlagSpec ResolveFlagSpec(Kingdom k, int civ, int archStyle, int tier)
        {
            string raw = ReadRawSpecString(k);
            if (!string.IsNullOrEmpty(raw))
            {
                string[] parts = raw.Split('|');
                int s, d, e;
                if (parts.Length >= 3 &&
                    int.TryParse(parts[0], out s) &&
                    int.TryParse(parts[1], out d) &&
                    int.TryParse(parts[2], out e))
                {
                    return new FlagSpec
                    {
                        Seed = Math.Abs(s),
                        Division = ((d % GetDivisionCount(civ)) + GetDivisionCount(civ)) % GetDivisionCount(civ),
                        Emblem = ((e % GetEmblemCount(civ)) + GetEmblemCount(civ)) % GetEmblemCount(civ)
                    };
                }
            }

            bool isCoastal = false;
            bool isMountain = false;
            bool isRepublic = false;
            bool isPlains = false;

            if (k != null)
            {
                KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
                if (info != null && info.Gov == CK3InstitutionSystem.GovRepublic) isRepublic = true;

                if (k.capital != null && k.capital.isAlive() && k.capital.zones != null)
                {
                    int waterHits = 0;
                    int hillHits = 0;
                    int checkMax = Math.Min(k.capital.zones.Count, 10);
                    for (int i = 0; i < checkMax; i++)
                    {
                        TileZone z = k.capital.zones[i];
                        if (z == null || z.centerTile == null) continue;
                        if (z.centerTile.Type.ocean || z.centerTile.Type.liquid) waterHits++;
                        if (z.centerTile.Type.mountains || z.centerTile.Type.rocks) hillHits++;
                    }
                    isCoastal = waterHits > 0;
                    isMountain = hillHits > 0;
                    isPlains = !isCoastal && !isMountain;
                }
            }

            return DeriveDefaultSpec(k != null ? k.id : 1L, civ, archStyle, tier, isCoastal, isMountain, isRepublic, isPlains);
        }

        private static FlagSpec DeriveDefaultSpec(
            long realmId, int civ, int archStyle, int tier,
            bool isCoastal, bool isMountain, bool isRepublic, bool isPlains)
        {
            long h = Math.Abs(realmId * 2654435761L + 17L);
            int seed = (int)(h & 0x7FFF);
            int div = (int)((h >> 4) % GetDivisionCount(civ));
            int emb = (int)((h >> 9) % GetEmblemCount(civ));

            if (civ == CivWestern)
            {
                if (tier >= CK3InstitutionSystem.TierEmpire || archStyle == CK3InstitutionSystem.ArchByzantine)
                {
                    emb = 0; // 帝国/拜占庭双头鹰
                }
                else if (isRepublic)
                {
                    emb = 4; // 商贸金币
                }
                else if (isCoastal && (seed % 3 == 0))
                {
                    emb = 1; // 船锚
                }
                else if (isMountain && (seed % 3 == 0))
                {
                    emb = 2; // 山地城门
                }
                else if (isPlains && (seed % 4 == 0))
                {
                    emb = 3; // 平原战马
                }
            }
            else if (civ == CivEastAsia && tier >= CK3InstitutionSystem.TierEmpire)
            {
                emb = 0; // 天朝/帝国龙旗
            }

            return new FlagSpec { Seed = seed, Division = div, Emblem = emb };
        }

        private static int ResolveTier(Kingdom k)
        {
            if (k == null) return CK3InstitutionSystem.TierDuchy;
            KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
            if (info == null) return CK3InstitutionSystem.TierKingdom;
            return Math.Max(info.Tier, info.PrimaryTitleTier);
        }

        private static int CountHeldKingdomTitles(Kingdom k)
        {
            if (k == null || !k.isAlive()) return 0;
            int cnt = 0;
            int total = CK3InstitutionSystem.GetDeJureTitleCount(CK3InstitutionSystem.TierKingdom);
            for (int i = 0; i < total; i++)
            {
                DeJureTitle t = CK3InstitutionSystem.GetDeJureTitle(CK3InstitutionSystem.TierKingdom, i);
                if (t != null && t.Named && !t.Destroyed && t.HolderId == k.id)
                {
                    cnt++;
                }
            }
            return cnt;
        }

        private static void ResolveKingdomColors(Kingdom k, out Color primary, out Color secondary)
        {
            primary = new Color(0.28f, 0.36f, 0.42f, 1f);
            secondary = CK3WanguoTheme.ColGold;
            if (k != null && !k.isRekt())
            {
                ColorAsset ca = k.getColor();
                if (ca != null)
                {
                    primary = ca.getColorMain();
                    secondary = Color.Lerp(ca.getColorText(), CK3WanguoTheme.ColGold, 0.35f);
                }
            }
        }

        private static Color ComputeSecondaryColor(Color primary, long seed)
        {
            float lum = primary.r * 0.299f + primary.g * 0.587f + primary.b * 0.114f;
            return lum > 0.55f ? new Color(0.14f, 0.12f, 0.08f, 1f) : CK3WanguoTheme.ColGold;
        }

        private static Color ComputeContrastAccent(Color c1, Color c2, int seed)
        {
            Color[] accents =
            {
                new Color(0.56f, 0.14f, 0.13f, 1f), // 朱红
                new Color(0.13f, 0.28f, 0.44f, 1f), // 靛蓝
                new Color(0.15f, 0.36f, 0.26f, 1f), // 翠墨
                new Color(0.42f, 0.16f, 0.34f, 1f), // 紫绶
                new Color(0.72f, 0.55f, 0.22f, 1f)  // 鎏金
            };
            Color pick = accents[Math.Abs(seed) % accents.Length];
            return Color.Lerp(pick, c2, 0.18f);
        }

        private static Color PickReadableEmblemColor(Color bg, Color gold, Color ivory, Color deepInk)
        {
            float lum = bg.r * 0.299f + bg.g * 0.587f + bg.b * 0.114f;
            if (lum > 0.62f) return deepInk;
            return (lum < 0.28f) ? gold : ivory;
        }

        private static Color PickEastAsiaFiveElementColor(int seed, Color fallback)
        {
            switch (Math.Abs(seed) % 5)
            {
                case 0: return new Color(0.68f, 0.17f, 0.14f, 1f); // 火德朱赤
                case 1: return new Color(0.76f, 0.58f, 0.18f, 1f); // 土德明黄
                case 2: return new Color(0.14f, 0.22f, 0.26f, 1f); // 水德玄墨
                case 3: return new Color(0.18f, 0.42f, 0.34f, 1f); // 木德青苍
                default: return Color.Lerp(fallback, new Color(0.82f, 0.78f, 0.68f, 1f), 0.5f); // 金德素白
            }
        }

        private static Color PickMenaPalette(int seed)
        {
            switch (Math.Abs(seed) % 5)
            {
                case 0: return new Color(0.11f, 0.42f, 0.24f, 1f); // 绿旗
                case 1: return new Color(0.11f, 0.12f, 0.14f, 1f); // 黑旗
                case 2: return new Color(0.62f, 0.15f, 0.14f, 1f); // 红旗
                case 3: return new Color(0.14f, 0.30f, 0.52f, 1f); // 蓝旗
                default: return new Color(0.12f, 0.46f, 0.48f, 1f); // 孔雀青
            }
        }

        private static Color PickSteppePalette(int seed)
        {
            switch (Math.Abs(seed) % 3)
            {
                case 0: return new Color(0.15f, 0.36f, 0.56f, 1f); // 苍天蓝
                case 1: return new Color(0.56f, 0.14f, 0.14f, 1f); // 汗庭深红
                default: return new Color(0.12f, 0.13f, 0.15f, 1f); // 玄黑汗旗
            }
        }

        private static Color PickSouthAsiaPalette(int seed)
        {
            switch (Math.Abs(seed) % 4)
            {
                case 0: return new Color(0.76f, 0.42f, 0.12f, 1f); // 藏红花金
                case 1: return new Color(0.58f, 0.14f, 0.18f, 1f); // 佛刹朱红
                case 2: return new Color(0.16f, 0.38f, 0.32f, 1f); // 莲叶翠绿
                default: return new Color(0.20f, 0.24f, 0.50f, 1f); // 孔雀靛蓝
            }
        }

        // =========================================================================
        // 7. 贴图上传、释放与中文形制描述词表
        // =========================================================================

        private static Texture2D UploadFlagTexture32(Color32[] pixels)
        {
            Texture2D tex = new Texture2D(FlagWidth, FlagHeight, TextureFormat.RGBA32, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.filterMode = FilterMode.Bilinear;
            tex.anisoLevel = 4;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        private static Sprite CreateFlagSprite(Texture2D tex)
        {
            if (tex == null) return null;
            // 关键修复：pixelsPerUnit = FlagHeight / 22f，令 Image 原生 preferredSize = 33x22（与原版 28x28 旗槽 1:1 匹配），
            // 彻底杜绝在 WorldBox 原版 HorizontalLayoutGroup（如底部王国条）里被撑爆为 300px 宽或挤压邻旗！
            Sprite sp = Sprite.Create(
                tex,
                new Rect(0f, 0f, tex.width, tex.height),
                new Vector2(0.5f, 0.5f),
                FlagHeight / 22f,
                0u,
                SpriteMeshType.FullRect);
            sp.hideFlags = HideFlags.HideAndDontSave;
            return sp;
        }

        private static void RemoveEntry(Dictionary<long, CachedFlag> dict, long key)
        {
            CachedFlag old;
            if (dict.TryGetValue(key, out old))
            {
                dict.Remove(key);
                DestroyCachedFlag(old);
            }
        }

        private static void EvictOldest(Dictionary<long, CachedFlag> dict, Queue<long> order, bool preserveLivingRealms)
        {
            int attempts = order.Count;
            while (attempts-- > 0 && order.Count > 0)
            {
                long k = order.Dequeue();
                CachedFlag old;
                if (!dict.TryGetValue(k, out old)) continue;

                // 绝不销毁在世王国的在线 Texture2D/Sprite（彻底杜绝同屏国旗被淘汰变成实心白块！）
                if (preserveLivingRealms && World.world != null && World.world.kingdoms != null)
                {
                    Kingdom live = World.world.kingdoms.get(k);
                    if (live != null && live.isAlive())
                    {
                        order.Enqueue(k);
                        continue;
                    }
                }

                dict.Remove(k);
                DestroyCachedFlag(old);
                return;
            }
        }

        private static void DestroyDictionary(Dictionary<long, CachedFlag> dict, Queue<long> order)
        {
            foreach (KeyValuePair<long, CachedFlag> kv in dict)
            {
                DestroyCachedFlag(kv.Value);
            }
            dict.Clear();
            order.Clear();
        }

        private static void DestroyCachedFlag(CachedFlag entry)
        {
            if (entry == null) return;
            if (entry.Sprite != null) UnityEngine.Object.Destroy(entry.Sprite);
            if (entry.Tex != null) UnityEngine.Object.Destroy(entry.Tex);
            entry.Sprite = null;
            entry.Tex = null;
            entry.CantonThumb = null;
        }

        private static float Step(float edge0, float edge1, float x)
        {
            float d = edge1 - edge0;
            if (Mathf.Abs(d) < 1e-5f) return x >= edge1 ? 1f : 0f;
            float t = Mathf.Clamp01((x - edge0) / d);
            return t * t * (3f - 2f * t);
        }

        private static float SharpLe(float edge, float val)
        {
            return Step(edge + 0.014f, edge - 0.014f, val);
        }

        private static float SharpGe(float edge, float val)
        {
            return Step(edge - 0.014f, edge + 0.014f, val);
        }

        private static float Disc(float x, float y, float radius)
        {
            float d = Mathf.Sqrt(x * x + y * y);
            return Step(radius + 0.014f, radius - 0.014f, d);
        }

        private static float Band(float dist, float halfWidth)
        {
            return Step(halfWidth + 0.014f, halfWidth - 0.014f, dist);
        }

        private static float Box(float x, float y, float halfW, float halfH)
        {
            float d = Mathf.Max(Mathf.Abs(x) - halfW, Mathf.Abs(y) - halfH);
            return Step(0.014f, -0.014f, d);
        }

        private static string EastAsiaEmblemName(int i)
        {
            string[] names = { "龙旗", "太极旗", "玉璧旗", "金鼎旗", "八卦旗" };
            return names[((i % names.Length) + names.Length) % names.Length];
        }

        private static string EastAsiaDivisionName(int i)
        {
            string[] names = { "牙旗锯齿边", "云纹回字边", "火焰锯齿边", "双金正框", "斜旌双色", "如意金角" };
            return names[((i % names.Length) + names.Length) % names.Length];
        }

        private static string WesternEmblemName(int i)
        {
            string[] names = { "双头鹰旗", "船锚海旗", "堡垒城门旗", "战马纹旗", "商贸金徽旗", "剑盾纹旗", "鸢尾花旗", "雄狮纹旗", "铁十字旗" };
            return names[((i % names.Length) + names.Length) % names.Length];
        }

        private static string WesternDivisionName(int i)
        {
            string[] names = { "竖三色", "横三色", "四分盾面", "斜带", "人字纹", "圣安德鲁叉", "北欧十字", "棋盘格", "波纹水带", "金边框", "左三角楔", "素底精纹" };
            return names[((i % names.Length) + names.Length) % names.Length];
        }

        private static string MenaEmblemName(int i)
        {
            string[] names = { "八角星新月旗", "双弯刀新月旗", "尖拱门旗", "八角星轮旗" };
            return names[((i % names.Length) + names.Length) % names.Length];
        }

        private static string MenaDivisionName(int i)
        {
            string[] names = { "菱纹边", "几何锯齿带", "三色条", "红三角楔", "八角金框" };
            return names[((i % names.Length) + names.Length) % names.Length];
        }

        private static string JapaneseEmblemName(int i)
        {
            string[] names = { "三巴家纹旗", "十六菊纹旗", "三叶葵纹旗", "波涛纹旗", "折扇纹旗", "鸟居纹旗", "五瓣梅纹旗" };
            return names[((i % names.Length) + names.Length) % names.Length];
        }

        private static string JapaneseDivisionName(int i)
        {
            string[] names = { "大日轮底", "二引两", "青海波底", "市松格底", "素绢金边" };
            return names[((i % names.Length) + names.Length) % names.Length];
        }

        private static string SteppeEmblemName(int i)
        {
            string[] names = { "苏鲁锭汗旗", "苍狼首旗", "金鹰汗旗", "烈日苍穹旗" };
            return names[((i % names.Length) + names.Length) % names.Length];
        }

        private static string SteppeDivisionName(int i)
        {
            string[] names = { "流苏飞边", "燕尾双金带", "三环边饰", "苍天斜带" };
            return names[((i % names.Length) + names.Length) % names.Length];
        }

        private static string SouthAsiaEmblemName(int i)
        {
            string[] names = { "八瓣莲花旗", "法轮纹旗", "佛塔宝刹旗", "白象王旗", "圣山朝日旗" };
            return names[((i % names.Length) + names.Length) % names.Length];
        }

        private static string SouthAsiaDivisionName(int i)
        {
            string[] names = { "金边华框", "浪纹双边", "左三角楔", "双色礼带" };
            return names[((i % names.Length) + names.Length) % names.Length];
        }
    }
}
