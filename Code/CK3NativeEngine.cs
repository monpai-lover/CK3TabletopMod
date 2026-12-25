using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CK3TabletopMod
{
    public enum NativeMapMode
    {
        Realms = 0,
        DirectVassals = 1,
        Counties = 2,
        DeJureDuchy = 3,
        DeJureKingdom = 4,
        DeJureEmpire = 5,
        DeJureHegemony = 6,
        Government = 7,
        Culture = 8,
        Faith = 9,
        Terrain = 10
    }

    public sealed class NativeCountyState
    {
        public int CountyId;
        public int OwnerRealmId = -1;
        public int VassalRealmId = -1;
        public int HolderRealmId = -1;
        public int CultureId = -1;
        public int FaithId = -1;
        public int DuchyId = -1;
        public int Development = 10;
        public int Control = 90;
        public int OccupiedByRealmId = -1;
        public float SiegeProgress; // 0..100
        public int SiegingArmyId = -1;
        public int SiegingRealmId = -1;
        public bool IsBeingLiberated;
    }

    public sealed class NativeRealm
    {
        public int Id;
        public string TitleKey = string.Empty;
        public string NameZh = string.Empty;
        public string NameEn = string.Empty;
        public string RulerName = string.Empty;
        public string DynastyName = string.Empty;
        public int RulerAge = 28;
        public int Tier = 2;      // 0..5
        public int Gov = 2;       // CK3InstitutionSystem.Gov*
        public int ArchStyle = 3; // CK3InstitutionSystem.Arch*
        public Color32 Color = new Color32(175, 130, 75, 255);
        public int CapitalProvId = -1;
        public int CapitalCountyId = -1;
        public int LiegeRealmId = -1;
        public float Gold = 180f;
        public float Prestige = 200f;
        public int Mandate = 75;
        public int CrownAuth = 1;
        public int CountyCount;
        public int MaxLevies = 600;
        public float MonthlyIncome = 4f;
        public bool Alive = true;
        public int HeirCount = 1;
        public bool HasSpouse = true;
        public readonly List<int> Allies = new List<int>(4);
        public readonly List<string> HeldTitleKeys = new List<string>(8);

        public string DisplayName
        {
            get
            {
                if (CK3InstitutionSystem.UseHanzi)
                    return !string.IsNullOrEmpty(NameZh) ? NameZh : NameEn;
                return !string.IsNullOrEmpty(NameEn) ? NameEn : NameZh;
            }
        }
    }

    public sealed class NativeArmy
    {
        public int Id;
        public int OwnerRealmId;
        public int CurrentProvId;
        public int NextProvId = -1;
        public float MoveProgress; // 0..1 between CurrentProvId and NextProvId
        public int Troops;
        public int MaxTroops;
        public float Morale = 100f; // 0..100
        public bool IsAtSea;
        public bool InBattle;
        public bool IsSieging;
        public bool IsLiberating;
        public bool IsRetreating;
        public int RetreatDays;
        public readonly List<int> Path = new List<int>(32);
        public int PathIndex;
    }

    public sealed class NativeWar
    {
        public int Id;
        public int AttackerRealmId;
        public int DefenderRealmId;
        public int TargetCountyId = -1;
        public int TargetDuchyId = -1;
        public bool IsDuchyConquest;
        public int BattleScore;      // -50..+50 (+ attacker winning)
        public int OccupationScore;  // -100..+100 (live from actual occupied counties)
        public int TickingScore;     // -50..+50 (war goal control over time)
        public int WarScore;         // -100 (defender winning) .. +100 (attacker winning)
        public int StartYear;
        public bool Active = true;
    }

    public sealed class NativeBattle
    {
        public int Id;
        public int ProvId;
        public int AttackerArmyId;
        public int DefenderArmyId;
        public int DaysActive;
    }

    public sealed class NativeEventChoice
    {
        public string LabelZh;
        public string LabelEn;
        public Action<NativeRealm> Apply;
    }

    public sealed class NativeNarrativeEvent
    {
        public int EventId;
        public string TitleZh;
        public string TitleEn;
        public string BodyZh;
        public string BodyEn;
        public readonly List<NativeEventChoice> Choices = new List<NativeEventChoice>(3);
    }

    /// <summary>
    /// Tier 5 (#118): 100% Standalone Pure CK3 13,269-Province Simulation Engine.
    /// Completely decoupled from WorldBox WorldTile / TileZone / City / Actor!
    /// WorldBox serves strictly as the Unity host + 3D antique tabletop + perspective camera shell.
    /// </summary>
    public static class CK3NativeEngine
    {
        public static readonly CK3NativeWorldData Data = new CK3NativeWorldData();

        public static bool IsActive { get; private set; }
        public static string ActiveScenario { get; private set; } = "1066";
        public static NativeMapMode ActiveMapMode { get; private set; } = NativeMapMode.Realms;

        // CK3 Real Calendar & Speed
        public static int Year { get; private set; } = 1066;
        public static int Month { get; private set; } = 9;
        public static int Day { get; private set; } = 15;
        public static bool Paused { get; set; } = true;
        public static int Speed { get; set; } = 3; // 1..5
        private static float _dayAccum;

        // Core World State
        public static NativeCountyState[] Counties;
        public static int[] ActiveDuchyKing;
        public static int[] ActiveKingEmp;
        public static readonly List<NativeRealm> Realms = new List<NativeRealm>(512);
        public static readonly Dictionary<int, NativeRealm> RealmById = new Dictionary<int, NativeRealm>(512);
        public static readonly List<NativeArmy> Armies = new List<NativeArmy>(64);
        public static readonly List<NativeWar> Wars = new List<NativeWar>(32);
        public static readonly List<NativeBattle> Battles = new List<NativeBattle>(16);
        private static int _nextArmyId = 1;
        private static int _nextWarId = 1;
        private static int _nextBattleId = 1;

        // CK3-style Multi-Tier Realm & De Jure Hierarchy Expansion (Double-Click, Ctrl+Left-Click, or Inspector Button!)
        //   Realms / DirectVassals:
        //     Level 1 (ExpandedRealmIds):  Empire/Kingdom -> Direct Vassals (e.g. Song -> 18 Circuits, France -> 37 Vassals, HRE -> 92 Princes)
        //     Level 2 (ExpandedVassalIds): King-tier Vassal -> De Jure Duchies; Duke/Count Vassal -> Counties
        //     Level 3 (ExpandedDuchyIds):  Duchy -> Counties
        //   De Jure modes (Hegemony/Empire/Kingdom/Duchy):
        //     ExpandedDeJureKeys (encoded as (tier << 20) | titleIdx) drills ANY Hegemony->Empires->Kingdoms->Duchies->Counties in place!
        public static readonly HashSet<int> ExpandedRealmIds = new HashSet<int>();
        public static readonly HashSet<int> ExpandedVassalIds = new HashSet<int>();
        public static readonly HashSet<int> ExpandedDuchyIds = new HashSet<int>();
        public static readonly HashSet<int> ExpandedDeJureKeys = new HashSet<int>();

        public static int EncodeDeJureKey(int tier, int titleIdx) { return (tier << 20) | (titleIdx & 0xFFFFF); }
        public static bool HasAnyHierarchyExpansion
        {
            get { return ExpandedRealmIds.Count > 0 || ExpandedVassalIds.Count > 0 || ExpandedDuchyIds.Count > 0 || ExpandedDeJureKeys.Count > 0; }
        }
        public static int TotalHierarchyExpansions
        {
            get { return ExpandedRealmIds.Count + ExpandedVassalIds.Count + ExpandedDuchyIds.Count + ExpandedDeJureKeys.Count; }
        }

        // Player Ruler State
        public static int PlayerRealmId { get; private set; } = -1;
        public static LordLifestyle PlayerLifestyle { get; private set; } = LordLifestyle.Stewardship;
        public static int PlayerStress { get; private set; } = 10;
        public static int SelectedProvId { get; set; } = -1;
        public static int HoveredProvId { get; set; } = -1;
        public static int SelectedArmyId { get; set; } = -1;
        public static int MapVisualVersion { get; private set; }
        public static int HighlightVersion { get; private set; }

        // Decisions & Modals
        private static readonly int[] DecisionCooldownYear = new int[6];
        private static int _nextEventYear = 1069;
        private static int _lastEventId = -1;
        public static NativeNarrativeEvent ActiveEvent { get; private set; }
        public static LordSuccessionCard ActiveSuccessionCard { get; private set; }
        public static readonly List<string> Chronicle = new List<string>(16);

        // WorldBox pause/visibility backup for lossless exit
        private static bool _savedWbPaused;
        private static bool _savedWbTilemapActive = true;

        // Reusable zero-GC A* buffers over all 13,270 provinces
        private static int[] _astarStamp;
        private static int[] _astarParent;
        private static float[] _astarG;
        private static int _astarGen;
        private static int[] _heapNodes;
        private static float[] _heapF;
        private static int _heapCount;

        private static readonly int[] DaysInMonth = new int[] { 0, 31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31 };
        private static readonly float[] SecondsPerDayBySpeed = new float[] { 999f, 1.0f, 0.48f, 0.20f, 0.08f, 0.025f };

        public static string FormattedDate
        {
            get
            {
                return CK3InstitutionSystem.UseHanzi
                    ? string.Format("{0}年{1}月{2}日", Year, Month, Day)
                    : string.Format("{0:D4}-{1:D2}-{2:D2}", Year, Month, Day);
            }
        }

        // =====================================================================
        // Enter / Exit Native 13,269-Province CK3 World
        // =====================================================================

        public static void ToggleNativeMode()
        {
            if (IsActive) ExitNativeMode();
            else EnterNativeMode("1066");
        }

        public static bool EnterNativeMode(string scenario = "1066")
        {
            if (!CK3NativeWorldData.IsNativeDataInstalled())
            {
                ShowToast(CK3InstitutionSystem.L(
                    "未找到 Data/CK3Native 全省份数据，请先部署！",
                    "Missing Data/CK3Native province database!"));
                return false;
            }

            if (!Data.IsLoaded && !Data.LoadAll())
            {
                ShowToast("CK3Native Load Error: " + Data.LastError);
                return false;
            }

            if (!IsActive)
            {
                // Cleanly suspend WorldBox without destroying the player's WB world
                if (World.world != null)
                {
                    _savedWbPaused = Config.paused;
                    Config.paused = true;
                    if (World.world.tilemap != null)
                    {
                        _savedWbTilemapActive = World.world.tilemap.gameObject.activeSelf;
                        World.world.tilemap.gameObject.SetActive(false);
                    }
                }
                IsActive = true;
                TabletopConfig.Enabled = true;
            }

            LoadScenario(scenario);

            // Re-align the 3D Antique Tabletop & Camera seamlessly to exact 2:1 (1536 x 768)
            if (TabletopStageManager.Instance != null)
            {
                TabletopStageManager.Instance.AlignToCurrentMap();
            }
            if (TabletopCameraController.Instance != null)
            {
                TabletopCameraController.Instance.FocusNativeCK3Overview();
            }
            if (CK3NativeRenderer.Instance != null)
            {
                CK3NativeRenderer.Instance.MarkAllDirty();
            }

            ShowToast(CK3InstitutionSystem.L(
                "已进入纯正 CK3 原生世界（13,269 省份 · 脱离 WB 架构）！",
                "Entered Pure Native CK3 World (13,269 Provinces)!"));
            return true;
        }

        public static void ExitNativeMode()
        {
            if (!IsActive) return;
            IsActive = false;
            Paused = true;
            ActiveEvent = null;
            ActiveSuccessionCard = null;
            SelectedProvId = -1;
            HoveredProvId = -1;
            SelectedArmyId = -1;
            ExpandedRealmIds.Clear();
            ExpandedVassalIds.Clear();
            ExpandedDuchyIds.Clear();
            ExpandedDeJureKeys.Clear();

            if (World.world != null)
            {
                if (World.world.tilemap != null) World.world.tilemap.gameObject.SetActive(_savedWbTilemapActive);
                Config.paused = _savedWbPaused;
            }

            if (TabletopStageManager.Instance != null)
            {
                TabletopStageManager.Instance.AlignToCurrentMap();
            }
            if (TabletopCameraController.Instance != null)
            {
                TabletopCameraController.Instance.OnWorldReady(preserveCameraPosition: false);
            }
            ShowToast(CK3InstitutionSystem.L("已退出原生 CK3 世界，无损恢复 WorldBox！", "Returned to WorldBox!"));
        }

        public static void SetMapMode(NativeMapMode mode)
        {
            if (ActiveMapMode == mode) return;
            ActiveMapMode = mode;
            ExpandedRealmIds.Clear();
            ExpandedVassalIds.Clear();
            ExpandedDuchyIds.Clear();
            ExpandedDeJureKeys.Clear();
            MapVisualVersion++;
        }

        public static int CountDirectVassals(int liegeRealmId)
        {
            if (liegeRealmId < 0) return 0;
            int count = 0;
            for (int i = 0; i < Realms.Count; i++)
            {
                NativeRealm r = Realms[i];
                if (r.LiegeRealmId == liegeRealmId && r.CountyCount > 0) count++;
            }
            return count;
        }

        public static List<NativeRealm> GetDirectVassals(int liegeRealmId)
        {
            List<NativeRealm> list = new List<NativeRealm>(16);
            if (liegeRealmId < 0) return list;
            for (int i = 0; i < Realms.Count; i++)
            {
                NativeRealm r = Realms[i];
                if (r.LiegeRealmId == liegeRealmId && r.CountyCount > 0) list.Add(r);
            }
            list.Sort((a, b) => b.CountyCount.CompareTo(a.CountyCount));
            return list;
        }

        /// <summary>
        /// Walks the REAL CK3 feudal liege chain [topLiege -> directVassal -> subVassal -> ... -> holder]
        /// and returns the exact realm currently visible on the map given ExpandedRealmIds & ActiveMapMode!
        /// </summary>
        public static int ResolveDisplayedRealmId(NativeCountyState cs, NativeMapMode mode)
        {
            if (cs == null || cs.OwnerRealmId < 0) return -1;
            int holder = cs.HolderRealmId >= 0 ? cs.HolderRealmId : (cs.VassalRealmId >= 0 ? cs.VassalRealmId : cs.OwnerRealmId);
            if (holder == cs.OwnerRealmId) return cs.OwnerRealmId;

            // Build top-down chain from OwnerRealmId down to HolderRealmId (max depth 6)
            int[] chain = new int[8];
            int count = 0;
            int cur = holder;
            int guard = 8;
            while (cur >= 0 && guard-- > 0)
            {
                chain[count++] = cur;
                if (cur == cs.OwnerRealmId) break;
                NativeRealm r = GetRealm(cur);
                if (r == null || r.LiegeRealmId < 0 || r.LiegeRealmId == cur) break;
                cur = r.LiegeRealmId;
            }
            // Reverse to top-down order: chain[0] = topLiege, chain[count-1] = immediate holder
            for (int a = 0, b = count - 1; a < b; a++, b--)
            {
                int tmp = chain[a]; chain[a] = chain[b]; chain[b] = tmp;
            }

            int idx = 0;
            // In DirectVassals mode, always show 1 tier below top liege automatically
            if (mode == NativeMapMode.DirectVassals && idx + 1 < count)
            {
                idx = 1;
            }
            // Walk down the true feudal tree one tier per expanded ancestor!
            while (idx + 1 < count && ExpandedRealmIds.Contains(chain[idx]))
            {
                idx++;
            }
            return chain[idx];
        }

        private static void CollapseRealmSubtree(int realmId)
        {
            ExpandedRealmIds.Remove(realmId);
            ExpandedVassalIds.Remove(realmId);
            // Recursively collapse any expanded vassals underneath realmId
            for (int i = 0; i < Realms.Count; i++)
            {
                NativeRealm r = Realms[i];
                if (r.LiegeRealmId == realmId && (ExpandedRealmIds.Contains(r.Id) || ExpandedVassalIds.Contains(r.Id)))
                {
                    CollapseRealmSubtree(r.Id);
                }
            }
        }

        public static bool ToggleExpandRealm(int realmId)
        {
            NativeRealm realm = GetRealm(realmId);
            if (realm == null) return false;
            if (ActiveMapMode != NativeMapMode.Realms && ActiveMapMode != NativeMapMode.DirectVassals)
            {
                ActiveMapMode = NativeMapMode.Realms;
            }

            if (ExpandedRealmIds.Contains(realmId))
            {
                CollapseRealmSubtree(realmId);
                MarkMapDirty();
                ShowToast(CK3InstitutionSystem.L(
                    string.Format("🔼 已收起 {0} 的封臣层级", realm.DisplayName),
                    string.Format("Collapsed vassals of {0}", realm.DisplayName)));
                return false;
            }

            int vCount = CountDirectVassals(realmId);
            if (vCount > 0)
            {
                // Ensure all lieges above realmId are expanded so this expansion is immediately visible
                int p = realm.LiegeRealmId;
                int guard = 8;
                while (p >= 0 && guard-- > 0)
                {
                    ExpandedRealmIds.Add(p);
                    NativeRealm pr = GetRealm(p);
                    p = pr != null ? pr.LiegeRealmId : -1;
                }
                ExpandedRealmIds.Add(realmId);
                ExpandedVassalIds.Remove(realmId);
                MarkMapDirty();
                ShowToast(CK3InstitutionSystem.L(
                    string.Format("📂 已展开 {0} 的 {1} 个直属封臣（Ctrl+左键继续下钻，Ctrl+右键收起一级，Esc 全收）", realm.DisplayName, vCount),
                    string.Format("Expanded {1} vassals of {0} (Ctrl+LClick drill deeper, Ctrl+RClick step up)", realm.DisplayName, vCount)));
                return true;
            }

            // Leaf realm with 0 feudal vassals: if it holds >= 2 counties directly, toggle county-level view; if 1 county, inform cleanly!
            if (ExpandedVassalIds.Contains(realmId))
            {
                ExpandedVassalIds.Remove(realmId);
                MarkMapDirty();
                ShowToast(CK3InstitutionSystem.L(string.Format("🔼 已收起 {0} 的直辖伯爵领", realm.DisplayName), "Collapsed counties"));
                return false;
            }
            if (realm.CountyCount >= 2)
            {
                ExpandedVassalIds.Add(realmId);
                MarkMapDirty();
                ShowToast(CK3InstitutionSystem.L(
                    string.Format("📂 {0} 无下级封臣，已展开其直辖 {1} 处伯爵领（Ctrl+右键收起一级）", realm.DisplayName, realm.CountyCount),
                    string.Format("Expanded {1} direct counties of {0}", realm.DisplayName, realm.CountyCount)));
                return true;
            }

            ShowToast(CK3InstitutionSystem.L(
                string.Format("ℹ {0} 为单伯爵领领地，已达最底层（Ctrl+右键收起上级，Esc 全收）", realm.DisplayName),
                string.Format("{0} is a single county (Ctrl+RClick to step up)", realm.DisplayName)));
            return false;
        }

        public static bool ToggleExpandVassal(int vassalRealmId)
        {
            return ToggleExpandRealm(vassalRealmId);
        }

        public static void HandleCtrlClickProvince(int provId)
        {
            if (provId <= 0 || provId >= Data.ProvCount || Counties == null) return;
            int cid = Data.CountyOfProv[provId];
            if (cid < 0 || cid >= Counties.Length)
            {
                if (HasAnyHierarchyExpansion) CollapseAllExpandedRealms();
                return;
            }

            // De Jure MapModes (Hegemony / Empire / Kingdom / Duchy): drill down IN PLACE!
            if (ActiveMapMode == NativeMapMode.DeJureHegemony ||
                ActiveMapMode == NativeMapMode.DeJureEmpire ||
                ActiveMapMode == NativeMapMode.DeJureKingdom ||
                ActiveMapMode == NativeMapMode.DeJureDuchy)
            {
                HandleDeJureDrillDown(cid);
                return;
            }

            NativeCountyState cs = Counties[cid];
            if (cs.OwnerRealmId < 0) return;

            if (ActiveMapMode != NativeMapMode.Realms && ActiveMapMode != NativeMapMode.DirectVassals)
            {
                ActiveMapMode = NativeMapMode.Realms;
            }

            // Exact CK3 rule: act on whichever realm is CURRENTLY visible at the clicked province!
            int visRealmId = ResolveDisplayedRealmId(cs, ActiveMapMode);
            if (visRealmId < 0) return;
            ToggleExpandRealm(visRealmId);
        }

        /// <summary>
        /// Exact CK3 Ctrl+Right-Click: collapses ONE hierarchy tier back up along the clicked province's feudal/DeJure chain!
        /// </summary>
        public static void HandleCtrlRightClickProvince(int provId)
        {
            if (!HasAnyHierarchyExpansion) return;
            if (provId <= 0 || provId >= Data.ProvCount || Counties == null)
            {
                CollapseAllExpandedRealms();
                return;
            }
            int cid = Data.CountyOfProv[provId];
            if (cid < 0 || cid >= Counties.Length)
            {
                CollapseAllExpandedRealms();
                return;
            }

            if (ActiveMapMode == NativeMapMode.DeJureHegemony ||
                ActiveMapMode == NativeMapMode.DeJureEmpire ||
                ActiveMapMode == NativeMapMode.DeJureKingdom ||
                ActiveMapMode == NativeMapMode.DeJureDuchy)
            {
                int startTier = ActiveMapMode == NativeMapMode.DeJureHegemony ? 5
                              : (ActiveMapMode == NativeMapMode.DeJureEmpire ? 4
                              : (ActiveMapMode == NativeMapMode.DeJureKingdom ? 3 : 2));
                for (int tier = 2; tier <= startTier; tier++)
                {
                    int idx = GetCountyAncestorTitleIdx(cid, tier);
                    if (idx >= 0 && ExpandedDeJureKeys.Remove(EncodeDeJureKey(tier, idx)))
                    {
                        MarkMapDirty();
                        ShowToast(CK3InstitutionSystem.L("🔼 已向上收起一层法理层级", "Stepped up one De Jure tier"));
                        return;
                    }
                }
                CollapseAllExpandedRealms();
                return;
            }

            NativeCountyState cs = Counties[cid];
            int cur = cs.HolderRealmId >= 0 ? cs.HolderRealmId : (cs.VassalRealmId >= 0 ? cs.VassalRealmId : cs.OwnerRealmId);
            int guard = 8;
            while (cur >= 0 && guard-- > 0)
            {
                if (ExpandedVassalIds.Remove(cur))
                {
                    NativeRealm r = GetRealm(cur);
                    MarkMapDirty();
                    ShowToast(CK3InstitutionSystem.L(
                        string.Format("🔼 已收起 {0} 的伯爵领视图", r != null ? r.DisplayName : ""),
                        "Stepped up one tier"));
                    return;
                }
                if (ExpandedRealmIds.Contains(cur))
                {
                    NativeRealm r = GetRealm(cur);
                    CollapseRealmSubtree(cur);
                    MarkMapDirty();
                    ShowToast(CK3InstitutionSystem.L(
                        string.Format("🔼 已向上收起 {0} 的封臣层级", r != null ? r.DisplayName : ""),
                        "Stepped up one feudal tier"));
                    return;
                }
                NativeRealm nr = GetRealm(cur);
                cur = nr != null ? nr.LiegeRealmId : -1;
            }
            CollapseAllExpandedRealms();
        }

        private static void HandleDeJureDrillDown(int cid)
        {
            int startTier = ActiveMapMode == NativeMapMode.DeJureHegemony ? 5
                          : (ActiveMapMode == NativeMapMode.DeJureEmpire ? 4
                          : (ActiveMapMode == NativeMapMode.DeJureKingdom ? 3 : 2));

            for (int tier = startTier; tier >= 2; tier--)
            {
                int idx = GetCountyAncestorTitleIdx(cid, tier);
                if (idx < 0) continue;
                int key = EncodeDeJureKey(tier, idx);
                if (!ExpandedDeJureKeys.Contains(key))
                {
                    ExpandedDeJureKeys.Add(key);
                    MarkMapDirty();
                    string tName = GetDeJureTitleName(tier, idx);
                    string childLbl = tier == 5 ? "帝国" : (tier == 4 ? "王国" : (tier == 3 ? "公国" : "伯爵领"));
                    ShowToast(CK3InstitutionSystem.L(
                        string.Format("已展开 {0} → 显示下辖{1}（双击/Ctrl+点击可继续下钻，Esc 收起）", tName, childLbl),
                        string.Format("Expanded {0} into {1}", tName, childLbl)));
                    return;
                }
            }

            for (int tier = 2; tier <= startTier; tier++)
            {
                int idx = GetCountyAncestorTitleIdx(cid, tier);
                if (idx >= 0) ExpandedDeJureKeys.Remove(EncodeDeJureKey(tier, idx));
            }
            MarkMapDirty();
            ShowToast(CK3InstitutionSystem.L("已收起该法理层级", "Collapsed De Jure hierarchy"));
        }

        public static string GetDeJureTitleName(int tier, int idx)
        {
            if (idx < 0) return "";
            if (tier == 5 && idx < Data.Hegemonies.Count) return Data.Hegemonies[idx].DisplayName;
            if (tier == 4 && idx < Data.Empires.Count) return Data.Empires[idx].DisplayName;
            if (tier == 3 && idx < Data.Kingdoms.Count) return Data.Kingdoms[idx].DisplayName;
            if (tier == 2 && idx < Data.Duchies.Count) return Data.Duchies[idx].DisplayName;
            if (tier == 1 && idx < Data.Counties.Count) return Data.Counties[idx].DisplayName;
            return "";
        }

        public static void CollapseAllExpandedRealms()
        {
            if (!HasAnyHierarchyExpansion) return;
            ExpandedRealmIds.Clear();
            ExpandedVassalIds.Clear();
            ExpandedDuchyIds.Clear();
            ExpandedDeJureKeys.Clear();
            MarkMapDirty();
            ShowToast(CK3InstitutionSystem.L("已收起全部展开的附庸/法理层级", "Collapsed all expanded hierarchies"));
        }

        public static void NotifyHighlightChanged()
        {
            HighlightVersion++;
        }

        public static void MarkMapDirty()
        {
            MapVisualVersion++;
            HighlightVersion++;
        }

        // =====================================================================
        // Scenario Loader (1066 / 867 / Shattered 4,415 Counties)
        // =====================================================================

        public static void LoadScenario(string scenario)
        {
            if (!Data.IsLoaded) return;
            ActiveScenario = string.IsNullOrEmpty(scenario) ? "1066" : scenario;

            Realms.Clear();
            RealmById.Clear();
            Armies.Clear();
            Wars.Clear();
            Battles.Clear();
            Chronicle.Clear();
            ActiveEvent = null;
            ActiveSuccessionCard = null;
            SelectedProvId = -1;
            SelectedArmyId = -1;
            ExpandedRealmIds.Clear();
            ExpandedVassalIds.Clear();
            ExpandedDuchyIds.Clear();
            ExpandedDeJureKeys.Clear();
            _nextArmyId = 1;
            _nextWarId = 1;
            _nextBattleId = 1;
            Paused = true;
            _dayAccum = 0f;
            PlayerStress = 10;
            for (int i = 0; i < DecisionCooldownYear.Length; i++) DecisionCooldownYear[i] = -999;

            int cCount = Data.Counties.Count;
            Counties = new NativeCountyState[cCount];
            for (int c = 0; c < cCount; c++)
            {
                NativeTitleDef cd = Data.Counties[c];
                Counties[c] = new NativeCountyState
                {
                    CountyId = c,
                    OwnerRealmId = -1,
                    VassalRealmId = -1,
                    CultureId = cd.CultureId,
                    FaithId = cd.FaithId,
                    DuchyId = cd.ParentId,
                    Development = 10 + (c % 14),
                    Control = 92
                };
            }

            ActiveDuchyKing = new int[Data.Duchies.Count];
            for (int d = 0; d < Data.Duchies.Count; d++) ActiveDuchyKing[d] = Data.Duchies[d].ParentId;
            ActiveKingEmp = new int[Data.Kingdoms.Count];
            for (int k = 0; k < Data.Kingdoms.Count; k++) ActiveKingEmp[k] = Data.Kingdoms[k].ParentId;

            if (string.Equals(ActiveScenario, "shattered", StringComparison.OrdinalIgnoreCase))
            {
                Year = 867; Month = 1; Day = 1;
                BuildShatteredWorld();
            }
            else
            {
                NativeHistorySnapshot snap = string.Equals(ActiveScenario, "867", StringComparison.OrdinalIgnoreCase)
                    ? (Data.History867 ?? Data.History1066)
                    : (Data.History1066 ?? Data.History867);

                if (snap != null)
                {
                    Year = snap.Year;
                    Month = snap.Month;
                    Day = snap.Day;
                    BuildFromHistorySnapshot(snap);
                }
                else
                {
                    Year = 1066; Month = 9; Day = 15;
                    BuildShatteredWorld();
                }
            }

            RecalculateAllRealmStats();

            // Pick iconic starting realm for player (Song / Tang / largest Empire)
            PlayerRealmId = PickDefaultPlayerRealm();
            _nextEventYear = Year + 2;

            NativeRealm pr = GetRealm(PlayerRealmId);
            if (pr != null)
            {
                AddChronicle(CK3InstitutionSystem.L(
                    string.Format("开启剧本 {0}：执掌 {1}（共 {2} 伯爵领，全图 {3} 省份）。",
                        ActiveScenario, pr.DisplayName, pr.CountyCount, Data.MaxProvId),
                    string.Format("Started {0} as {1} ({2} counties, {3} total provinces).",
                        ActiveScenario, pr.DisplayName, pr.CountyCount, Data.MaxProvId)));
            }

            MarkMapDirty();
        }

        private static void BuildFromHistorySnapshot(NativeHistorySnapshot snap)
        {
            for (int i = 0; i < snap.Realms.Count; i++)
            {
                NativeHistoryRealmDef src = snap.Realms[i];
                string rName = !string.IsNullOrEmpty(src.RulerZh) ? src.RulerZh : (src.NameZh + "之主");
                if ((src.ArchStyle == 0 || src.ArchStyle == 1) && !string.IsNullOrEmpty(src.DynastyZh) &&
                    src.DynastyZh.Length <= 2 && !string.IsNullOrEmpty(src.RulerZh) &&
                    !src.RulerZh.StartsWith(src.DynastyZh, StringComparison.Ordinal))
                {
                    rName = src.DynastyZh + src.RulerZh;
                }
                NativeRealm r = new NativeRealm
                {
                    Id = src.Id,
                    TitleKey = src.TitleKey,
                    NameZh = src.NameZh,
                    NameEn = src.NameEn,
                    RulerName = rName,
                    DynastyName = !string.IsNullOrEmpty(src.DynastyZh) ? src.DynastyZh : src.NameZh,
                    RulerAge = 24 + (src.Id * 7 % 26),
                    Tier = Mathf.Clamp(src.Tier, 0, 5),
                    Gov = Mathf.Clamp(src.Gov, 0, 6),
                    ArchStyle = Mathf.Clamp(src.ArchStyle, 0, 7),
                    Color = src.Color,
                    CapitalProvId = src.CapProv,
                    CapitalCountyId = src.CapCounty,
                    LiegeRealmId = src.LiegeRealmId,
                    Gold = 120f + src.Tier * 65f,
                    Prestige = 120f + src.Tier * 90f,
                    Mandate = src.Gov == CK3InstitutionSystem.GovCelestial ? 82 : 74,
                    CrownAuth = src.Tier >= 4 ? 2 : 1,
                    Alive = true
                };
                Realms.Add(r);
                RealmById[r.Id] = r;
            }

            int m = Mathf.Min(Counties.Length, snap.CountyRealm != null ? snap.CountyRealm.Length : 0);
            for (int c = 0; c < m; c++)
            {
                int rid = snap.CountyRealm[c];
                int vid = (snap.CountyVassal != null && c < snap.CountyVassal.Length) ? snap.CountyVassal[c] : rid;
                int hid = (snap.CountyHolder != null && c < snap.CountyHolder.Length) ? snap.CountyHolder[c] : vid;
                Counties[c].OwnerRealmId = rid;
                Counties[c].VassalRealmId = vid >= 0 ? vid : rid;
                Counties[c].HolderRealmId = hid >= 0 ? hid : Counties[c].VassalRealmId;
                if (snap.CountyCulture != null && c < snap.CountyCulture.Length && snap.CountyCulture[c] >= 0)
                    Counties[c].CultureId = snap.CountyCulture[c];
                if (snap.CountyFaith != null && c < snap.CountyFaith.Length && snap.CountyFaith[c] >= 0)
                    Counties[c].FaithId = snap.CountyFaith[c];
                if (snap.CountyDuchy != null && c < snap.CountyDuchy.Length && snap.CountyDuchy[c] >= 0)
                    Counties[c].DuchyId = snap.CountyDuchy[c];
            }
            if (snap.DuchyKing != null && ActiveDuchyKing != null)
            {
                int dm = Mathf.Min(ActiveDuchyKing.Length, snap.DuchyKing.Length);
                for (int d = 0; d < dm; d++) ActiveDuchyKing[d] = snap.DuchyKing[d];
            }
            if (snap.KingEmp != null && ActiveKingEmp != null)
            {
                int km = Mathf.Min(ActiveKingEmp.Length, snap.KingEmp.Length);
                for (int k = 0; k < km; k++) ActiveKingEmp[k] = snap.KingEmp[k];
            }
        }

        private static void BuildShatteredWorld()
        {
            for (int c = 0; c < Data.Counties.Count; c++)
            {
                NativeTitleDef cd = Data.Counties[c];
                int arch = 3;
                if (cd.CultureId >= 0 && cd.CultureId < Data.Cultures.Count)
                    arch = Data.Cultures[cd.CultureId].ArchStyle;
                NativeRealm r = new NativeRealm
                {
                    Id = c + 1,
                    TitleKey = cd.Key,
                    NameZh = cd.NameZh,
                    NameEn = cd.NameEn,
                    RulerName = cd.NameZh + "伯爵",
                    DynastyName = cd.NameZh,
                    RulerAge = 22 + (c * 5 % 24),
                    Tier = CK3InstitutionSystem.TierCounty,
                    Gov = arch == CK3InstitutionSystem.ArchSteppe ? CK3InstitutionSystem.GovNomad : CK3InstitutionSystem.GovFeudal,
                    ArchStyle = arch,
                    Color = cd.Color,
                    CapitalProvId = cd.CapitalId,
                    CapitalCountyId = c,
                    LiegeRealmId = -1,
                    Gold = 120f,
                    Prestige = 100f,
                    Mandate = 70,
                    CrownAuth = 1,
                    Alive = true
                };
                Realms.Add(r);
                RealmById[r.Id] = r;
                Counties[c].OwnerRealmId = r.Id;
                Counties[c].VassalRealmId = r.Id;
                Counties[c].HolderRealmId = r.Id;
            }
        }

        private static int PickDefaultPlayerRealm()
        {
            // Prefer China hegemony (Song / Tang), else largest independent realm
            int bestId = -1;
            int bestScore = -1;
            for (int i = 0; i < Realms.Count; i++)
            {
                NativeRealm r = Realms[i];
                if (!r.Alive || r.CountyCount <= 0 || r.LiegeRealmId >= 0) continue;
                int bonus = (r.TitleKey == "h_china" || r.TitleKey == "e_china" ||
                             r.NameZh.Contains("宋") || r.NameZh.Contains("唐")) ? 10000 : 0;
                int sc = r.CountyCount + r.Tier * 50 + bonus;
                if (sc > bestScore)
                {
                    bestScore = sc;
                    bestId = r.Id;
                }
            }
            return bestId;
        }

        public static NativeRealm GetRealm(int realmId)
        {
            if (realmId < 0) return null;
            NativeRealm r;
            return RealmById.TryGetValue(realmId, out r) ? r : null;
        }

        public static void RecalculateAllRealmStats()
        {
            for (int i = 0; i < Realms.Count; i++)
            {
                Realms[i].CountyCount = 0;
                Realms[i].MaxLevies = 0;
                Realms[i].MonthlyIncome = 0f;
            }

            if (Counties != null)
            {
                for (int c = 0; c < Counties.Length; c++)
                {
                    NativeCountyState cs = Counties[c];
                    NativeRealm owner = GetRealm(cs.OwnerRealmId);
                    if (owner == null) continue;
                    // Walk the FULL feudal liege chain from HolderRealmId up to OwnerRealmId so EVERY tier
                    // (King vassal, Duke sub-vassal, Count leaf vassal) has exact CountyCount, Levies, Income & Capital!
                    float ctrl = Mathf.Clamp01(cs.Control / 100f);
                    float occ = cs.OccupiedByRealmId >= 0 ? 0.15f : 1.0f;
                    int levyAdd = Mathf.RoundToInt((180 + cs.Development * 14) * ctrl * occ);
                    float incAdd = (0.55f + cs.Development * 0.06f) * ctrl * occ;
                    int curId = cs.HolderRealmId >= 0 ? cs.HolderRealmId : (cs.VassalRealmId >= 0 ? cs.VassalRealmId : cs.OwnerRealmId);
                    int guard = 8;
                    bool countedOwner = false;
                    while (curId >= 0 && guard-- > 0)
                    {
                        NativeRealm rNode = GetRealm(curId);
                        if (rNode == null) break;
                        rNode.CountyCount++;
                        rNode.MaxLevies += levyAdd;
                        rNode.MonthlyIncome += incAdd;
                        if (rNode.CapitalProvId <= 0 && c < Data.Counties.Count)
                        {
                            rNode.CapitalProvId = Data.Counties[c].CapitalId;
                            rNode.CapitalCountyId = c;
                        }
                        if (curId == cs.OwnerRealmId) { countedOwner = true; break; }
                        if (rNode.LiegeRealmId == curId) break;
                        curId = rNode.LiegeRealmId;
                    }
                    if (!countedOwner)
                    {
                        owner.CountyCount++;
                        owner.MaxLevies += levyAdd;
                        owner.MonthlyIncome += incAdd;
                        if (owner.CapitalProvId <= 0 && c < Data.Counties.Count)
                        {
                            owner.CapitalProvId = Data.Counties[c].CapitalId;
                            owner.CapitalCountyId = c;
                        }
                    }
                }
            }

            for (int i = 0; i < Realms.Count; i++)
            {
                NativeRealm r = Realms[i];
                r.Alive = r.CountyCount > 0;
                if (r.MaxLevies < 250 && r.Alive) r.MaxLevies = 250;
            }
        }

        // =====================================================================
        // Simulation Tick (Daily / Monthly / Yearly)
        // =====================================================================

        public static void UpdateSimulation(float unscaledDt)
        {
            if (!IsActive || !Data.IsLoaded || Paused || ActiveEvent != null || ActiveSuccessionCard != null) return;

            int sp = Mathf.Clamp(Speed, 1, 5);
            float secPerDay = SecondsPerDayBySpeed[sp];
            _dayAccum += Mathf.Min(unscaledDt, 0.1f);

            int maxSteps = 3;
            while (_dayAccum >= secPerDay && maxSteps-- > 0)
            {
                _dayAccum -= secPerDay;
                StepOneDay();
            }

            // Smooth sub-day army visual interpolation (read-only visual nudge only when moving)
            float frac = Mathf.Clamp01(_dayAccum / secPerDay);
            for (int i = 0; i < Armies.Count; i++)
            {
                NativeArmy a = Armies[i];
                if (a.Troops <= 0 || a.InBattle || a.IsSieging) continue;
                if (a.PathIndex < a.Path.Count)
                {
                    a.NextProvId = a.Path[a.PathIndex];
                }
            }
        }

        private static void StepOneDay()
        {
            Day++;
            bool newMonth = false;
            bool newYear = false;
            int maxD = DaysInMonth[Mathf.Clamp(Month, 1, 12)];
            if (Day > maxD)
            {
                Day = 1;
                Month++;
                newMonth = true;
                if (Month > 12)
                {
                    Month = 1;
                    Year++;
                    newYear = true;
                }
            }

            StepDailyArmiesBattlesSieges();
            if ((Day % 3) == 0) StepReactiveAiWarCommands();
            if (newMonth) StepMonthlyEconomyAndAI();
            if (newYear) StepYearlySuccessionAndEvents();
        }

        private static void StepDailyArmiesBattlesSieges()
        {
            bool mapChanged = false;

            // 0. Clear per-day transient combat/siege flags and drop dead armies
            for (int i = Armies.Count - 1; i >= 0; i--)
            {
                NativeArmy a = Armies[i];
                NativeRealm owner = GetRealm(a.OwnerRealmId);
                if (a.Troops <= 0 || owner == null || !owner.Alive)
                {
                    if (SelectedArmyId == a.Id) SelectedArmyId = -1;
                    Armies.RemoveAt(i);
                    continue;
                }
                a.InBattle = false;
                a.IsSieging = false;
                a.IsLiberating = false;
                if (a.RetreatDays > 0) a.RetreatDays--;
                if (a.IsRetreating && a.PathIndex >= a.Path.Count && a.RetreatDays <= 0)
                {
                    a.IsRetreating = false;
                }
            }

            // 1. Field Battles FIRST (locks engaged armies in place so armies never walk past each other!)
            Battles.Clear();
            for (int i = 0; i < Armies.Count; i++)
            {
                NativeArmy a = Armies[i];
                if (a.Troops <= 0 || a.IsRetreating) continue;
                for (int j = i + 1; j < Armies.Count; j++)
                {
                    NativeArmy b = Armies[j];
                    if (b.Troops <= 0 || b.IsRetreating || a.CurrentProvId != b.CurrentProvId) continue;
                    NativeWar w = FindActiveWarBetween(a.OwnerRealmId, b.OwnerRealmId);
                    if (w == null) continue;

                    a.InBattle = true;
                    b.InBattle = true;
                    a.Path.Clear(); a.PathIndex = 0; a.NextProvId = -1; a.MoveProgress = 0f;
                    b.Path.Clear(); b.PathIndex = 0; b.NextProvId = -1; b.MoveProgress = 0f;

                    Battles.Add(new NativeBattle
                    {
                        Id = _nextBattleId++,
                        ProvId = a.CurrentProvId,
                        AttackerArmyId = a.Id,
                        DefenderArmyId = b.Id,
                        DaysActive = 1
                    });

                    // Realistic CK3 combat: terrain defense + Martial lifestyle + strength ratio + morale!
                    int cid = (a.CurrentProvId > 0 && a.CurrentProvId < Data.ProvCount) ? Data.CountyOfProv[a.CurrentProvId] : -1;
                    byte terr = (a.CurrentProvId > 0 && a.CurrentProvId < Data.ProvTerrain.Length) ? Data.ProvTerrain[a.CurrentProvId] : (byte)1;
                    float defTerrBonus = (terr == 3 || terr == 4 || terr == 12) ? 1.28f : ((terr == 2 || terr == 5 || terr == 7 || terr == 10) ? 1.14f : 1.0f);
                    float atkMulA = (a.OwnerRealmId == PlayerRealmId && PlayerLifestyle == LordLifestyle.Martial) ? 1.22f : 1.0f;
                    float atkMulB = (b.OwnerRealmId == PlayerRealmId && PlayerLifestyle == LordLifestyle.Martial) ? 1.22f : 1.0f;
                    if (cid >= 0 && cid < Counties.Length)
                    {
                        if (Counties[cid].OwnerRealmId == a.OwnerRealmId) atkMulA *= defTerrBonus;
                        else if (Counties[cid].OwnerRealmId == b.OwnerRealmId) atkMulB *= defTerrBonus;
                    }

                    float effA = Mathf.Max(40f, a.Troops) * atkMulA;
                    float effB = Mathf.Max(40f, b.Troops) * atkMulB;
                    int dmgA = Mathf.Max(10, Mathf.RoundToInt(effB * 0.038f * UnityEngine.Random.Range(0.85f, 1.15f)));
                    int dmgB = Mathf.Max(10, Mathf.RoundToInt(effA * 0.038f * UnityEngine.Random.Range(0.85f, 1.15f)));
                    a.Troops = Mathf.Max(0, a.Troops - dmgA);
                    b.Troops = Mathf.Max(0, b.Troops - dmgB);

                    float morDropA = 5.5f + (effB / Mathf.Max(1f, effA)) * 8.5f;
                    float morDropB = 5.5f + (effA / Mathf.Max(1f, effB)) * 8.5f;
                    a.Morale = Mathf.Max(0f, a.Morale - morDropA);
                    b.Morale = Mathf.Max(0f, b.Morale - morDropB);

                    bool aBroken = a.Troops <= 0 || a.Morale <= 0.1f;
                    bool bBroken = b.Troops <= 0 || b.Morale <= 0.1f;
                    if (aBroken || bBroken)
                    {
                        NativeArmy winnerArmy = (!aBroken) ? a : ((!bBroken) ? b : (a.Troops >= b.Troops ? a : b));
                        NativeArmy loserArmy = (winnerArmy == a) ? b : a;

                        // Decisive 3:1 overwhelm or tiny remnant -> Stackwipe; otherwise CK3 Shattered Retreat!
                        bool stackwipe = loserArmy.Troops <= 60 || winnerArmy.Troops >= loserArmy.Troops * 3;
                        if (stackwipe)
                        {
                            loserArmy.Troops = 0;
                        }
                        else
                        {
                            loserArmy.IsRetreating = true;
                            loserArmy.RetreatDays = 10;
                            loserArmy.Morale = 35f;
                            NativeRealm lr = GetRealm(loserArmy.OwnerRealmId);
                            if (lr != null && lr.CapitalProvId > 0 && lr.CapitalProvId != loserArmy.CurrentProvId)
                            {
                                IssueArmyMoveOrder(loserArmy.Id, lr.CapitalProvId, silent: true);
                            }
                        }

                        int battlePts = stackwipe ? 25 : 14;
                        AdjustBattleScore(w, winnerArmy.OwnerRealmId, battlePts);
                        if (a.OwnerRealmId == PlayerRealmId || b.OwnerRealmId == PlayerRealmId)
                        {
                            bool playerWon = winnerArmy.OwnerRealmId == PlayerRealmId;
                            string msg = playerWon
                                ? (stackwipe ? "全歼敌军！会战大捷，会战分数 +" + battlePts + "%！" : "会战胜利！敌军溃退，会战分数 +" + battlePts + "%！")
                                : (stackwipe ? "我军覆没！会战惨败！" : "野战失利，王师向后方撤退重整！");
                            AddChronicle(msg);
                            ShowToast(msg);
                        }
                    }
                }
            }

            // 2. Advance marching armies (only those NOT locked in battle!)
            for (int i = 0; i < Armies.Count; i++)
            {
                NativeArmy a = Armies[i];
                if (a.Troops <= 0 || a.InBattle) continue;

                // Recover morale peacefully out of combat
                if (!a.IsRetreating && a.Morale < 100f)
                {
                    a.Morale = Mathf.Min(100f, a.Morale + 4.0f);
                }

                if (a.PathIndex < a.Path.Count)
                {
                    int nextP = a.Path[a.PathIndex];
                    a.NextProvId = nextP;
                    float stepPerDay = a.IsRetreating ? 0.55f : (a.IsAtSea ? 0.45f : 0.36f);
                    a.MoveProgress += stepPerDay;
                    if (a.MoveProgress >= 1.0f)
                    {
                        a.MoveProgress = 0.0f;
                        a.CurrentProvId = nextP;
                        a.PathIndex++;
                        a.IsAtSea = Data.IsSeaProvince(a.CurrentProvId);
                        a.NextProvId = a.PathIndex < a.Path.Count ? a.Path[a.PathIndex] : -1;

                        // If arriving in a province with a hostile army, halt to engage in battle!
                        if (!a.IsRetreating && HasHostileArmyAtProv(a.OwnerRealmId, a.CurrentProvId))
                        {
                            a.Path.Clear();
                            a.PathIndex = 0;
                            a.NextProvId = -1;
                        }
                    }
                }
                else
                {
                    a.MoveProgress = 0.0f;
                    a.NextProvId = -1;
                }
            }

            // 3. County Sieges AND Liberation / Recapture (收复失地!)
            for (int c = 0; c < Counties.Length; c++)
            {
                Counties[c].SiegingArmyId = -1;
                Counties[c].IsBeingLiberated = false;

                // Clean up any orphan occupation whose war no longer exists
                if (Counties[c].OccupiedByRealmId >= 0)
                {
                    if (Counties[c].OwnerRealmId < 0 ||
                        Counties[c].OccupiedByRealmId == Counties[c].OwnerRealmId ||
                        FindActiveWarBetween(Counties[c].OwnerRealmId, Counties[c].OccupiedByRealmId) == null)
                    {
                        Counties[c].OccupiedByRealmId = -1;
                        Counties[c].SiegeProgress = 0f;
                        Counties[c].SiegingRealmId = -1;
                        mapChanged = true;
                    }
                }
            }

            for (int i = 0; i < Armies.Count; i++)
            {
                NativeArmy a = Armies[i];
                // Only stationary, healthy, non-retreating land armies conduct sieges/liberations!
                if (a.Troops <= 0 || a.InBattle || a.IsAtSea || a.IsRetreating || a.PathIndex < a.Path.Count) continue;
                int cid = (a.CurrentProvId > 0 && a.CurrentProvId < Data.ProvCount) ? Data.CountyOfProv[a.CurrentProvId] : -1;
                if (cid < 0 || cid >= Counties.Length) continue;

                NativeCountyState cs = Counties[cid];
                if (cs.OwnerRealmId < 0) continue;

                // Case A: LIBERATING / RECAPTURING own (or allied) enemy-occupied county!
                bool isFriendlyToOwner = (cs.OwnerRealmId == a.OwnerRealmId) || AreRealmsAllied(a.OwnerRealmId, cs.OwnerRealmId);
                if (isFriendlyToOwner && cs.OccupiedByRealmId >= 0 && cs.OccupiedByRealmId != a.OwnerRealmId)
                {
                    if (cs.SiegingRealmId != a.OwnerRealmId)
                    {
                        cs.SiegingRealmId = a.OwnerRealmId;
                        cs.SiegeProgress = 0f;
                    }
                    a.IsSieging = true;
                    a.IsLiberating = true;
                    cs.SiegingArmyId = a.Id;
                    cs.IsBeingLiberated = true;

                    float libSpeed = Mathf.Clamp(6.0f + a.Troops / 360.0f, 6.5f, 20.0f);
                    cs.SiegeProgress += libSpeed;
                    if (cs.SiegeProgress >= 100.0f)
                    {
                        cs.OccupiedByRealmId = -1;
                        cs.SiegeProgress = 0.0f;
                        cs.SiegingRealmId = -1;
                        cs.SiegingArmyId = -1;
                        cs.IsBeingLiberated = false;
                        a.IsSieging = false;
                        a.IsLiberating = false;
                        mapChanged = true;

                        if (a.OwnerRealmId == PlayerRealmId || cs.OwnerRealmId == PlayerRealmId)
                        {
                            string msg = CK3InstitutionSystem.L(
                                "🛡 收复失地：" + Data.Counties[cid].DisplayName + " 已光复！",
                                "🛡 Liberated: " + Data.Counties[cid].DisplayName + " recaptured!");
                            AddChronicle(msg);
                            ShowToast(msg);
                        }
                    }
                    continue;
                }

                // Case B: OFFENSIVE SIEGE against an enemy's county!
                if (cs.OwnerRealmId != a.OwnerRealmId && cs.OccupiedByRealmId != a.OwnerRealmId)
                {
                    NativeWar w = FindActiveWarBetween(a.OwnerRealmId, cs.OwnerRealmId);
                    if (w == null) continue;

                    if (cs.SiegingRealmId != a.OwnerRealmId)
                    {
                        cs.SiegingRealmId = a.OwnerRealmId;
                        cs.SiegeProgress = 0f;
                    }
                    a.IsSieging = true;
                    a.IsLiberating = false;
                    cs.SiegingArmyId = a.Id;
                    cs.IsBeingLiberated = false;

                    // Higher county development acts as stronger castle fort level
                    float fortDiv = 1.0f + Mathf.Clamp(cs.Development, 0, 40) * 0.015f;
                    float siegeSpeed = Mathf.Clamp((4.2f + a.Troops / 460.0f) / fortDiv, 3.5f, 15.0f);
                    cs.SiegeProgress += siegeSpeed;

                    if (cs.SiegeProgress >= 100.0f)
                    {
                        cs.OccupiedByRealmId = a.OwnerRealmId;
                        cs.SiegeProgress = 0.0f;
                        cs.SiegingRealmId = -1;
                        cs.SiegingArmyId = -1;
                        a.IsSieging = false;
                        mapChanged = true;

                        if (a.OwnerRealmId == PlayerRealmId || cs.OwnerRealmId == PlayerRealmId)
                        {
                            string msg = a.OwnerRealmId == PlayerRealmId
                                ? CK3InstitutionSystem.L("🔥 攻克城池：" + Data.Counties[cid].DisplayName + " 陷落！", "Siege Won: " + Data.Counties[cid].DisplayName + " occupied!")
                                : CK3InstitutionSystem.L("⚠ 城池失守：" + Data.Counties[cid].DisplayName + " 遭敌占领！派兵前往可收复！", Data.Counties[cid].DisplayName + " fell to the enemy!");
                            AddChronicle(msg);
                            ShowToast(msg);
                        }
                    }
                }
            }

            // 4. Decay abandoned sieges cleanly so no stale progress ever lingers
            for (int c = 0; c < Counties.Length; c++)
            {
                if (Counties[c].SiegingArmyId < 0 && Counties[c].SiegeProgress > 0f)
                {
                    Counties[c].SiegeProgress = Mathf.Max(0f, Counties[c].SiegeProgress - 12.0f);
                    if (Counties[c].SiegeProgress <= 0.01f) Counties[c].SiegingRealmId = -1;
                }
            }

            // 5. Recompute REAL dynamic WarScore for all active wars from live occupations + battles + ticking war goal!
            RecalculateAllWarScores();

            if (mapChanged) HighlightVersion++;
        }

        private static bool HasHostileArmyAtProv(int myRealmId, int provId)
        {
            for (int i = 0; i < Armies.Count; i++)
            {
                NativeArmy o = Armies[i];
                if (o.Troops <= 0 || o.IsRetreating || o.CurrentProvId != provId) continue;
                if (FindActiveWarBetween(myRealmId, o.OwnerRealmId) != null) return true;
            }
            return false;
        }

        private static bool AreRealmsAllied(int aId, int bId)
        {
            NativeRealm a = GetRealm(aId);
            return a != null && a.Allies.Contains(bId);
        }

        private static void RecalculateAllWarScores()
        {
            for (int i = Wars.Count - 1; i >= 0; i--)
            {
                NativeWar w = Wars[i];
                if (!w.Active) { Wars.RemoveAt(i); continue; }
                NativeRealm atk = GetRealm(w.AttackerRealmId);
                NativeRealm def = GetRealm(w.DefenderRealmId);
                if (atk == null || !atk.Alive || def == null || !def.Alive)
                {
                    WhitePeace(w, silent: true);
                    continue;
                }

                int atkTotal = 0, defTotal = 0;
                int defOccByAtk = 0, atkOccByDef = 0;
                bool defCapOcc = false, atkCapOcc = false;

                for (int c = 0; c < Counties.Length; c++)
                {
                    NativeCountyState cs = Counties[c];
                    if (cs.OwnerRealmId == w.DefenderRealmId)
                    {
                        defTotal++;
                        if (cs.OccupiedByRealmId == w.AttackerRealmId)
                        {
                            defOccByAtk++;
                            if (c == def.CapitalCountyId) defCapOcc = true;
                        }
                    }
                    else if (cs.OwnerRealmId == w.AttackerRealmId)
                    {
                        atkTotal++;
                        if (cs.OccupiedByRealmId == w.DefenderRealmId)
                        {
                            atkOccByDef++;
                            if (c == atk.CapitalCountyId) atkCapOcc = true;
                        }
                    }
                }

                if (defTotal > 0 && defOccByAtk >= defTotal)
                {
                    w.OccupationScore = 100;
                    w.WarScore = 100;
                }
                else if (atkTotal > 0 && atkOccByDef >= atkTotal)
                {
                    w.OccupationScore = -100;
                    w.WarScore = -100;
                }
                else
                {
                    int atkPts = defTotal > 0 ? Mathf.RoundToInt(75f * defOccByAtk / defTotal) + (defCapOcc ? 30 : 0) : 0;
                    int defPts = atkTotal > 0 ? Mathf.RoundToInt(75f * atkOccByDef / atkTotal) + (atkCapOcc ? 30 : 0) : 0;
                    w.OccupationScore = Mathf.Clamp(atkPts - defPts, -100, 100);
                    w.WarScore = Mathf.Clamp(w.BattleScore + w.OccupationScore + w.TickingScore, -100, 100);
                }
            }
        }

        private static void StepReactiveAiWarCommands()
        {
            for (int i = Wars.Count - 1; i >= 0; i--)
            {
                NativeWar w = Wars[i];
                if (!w.Active) continue;
                if (w.AttackerRealmId != PlayerRealmId) CommandAiArmyForWar(w.AttackerRealmId, w.DefenderRealmId, w);
                if (w.DefenderRealmId != PlayerRealmId) CommandAiArmyForWar(w.DefenderRealmId, w.AttackerRealmId, w);
            }
        }

        private static void StepMonthlyEconomyAndAI()
        {
            for (int i = 0; i < Realms.Count; i++)
            {
                NativeRealm r = Realms[i];
                if (!r.Alive) continue;
                float lsGoldMul = (r.Id == PlayerRealmId && PlayerLifestyle == LordLifestyle.Stewardship) ? 1.35f : 1.0f;
                r.Gold = Mathf.Clamp(r.Gold + r.MonthlyIncome * lsGoldMul, -500f, 999999f);
                r.Prestige += 1.5f + r.Tier * 1.2f + ((r.Id == PlayerRealmId && PlayerLifestyle == LordLifestyle.Diplomacy) ? 3.5f : 0f);
            }

            // Reinforce stationary non-fighting armies in friendly territory
            for (int i = 0; i < Armies.Count; i++)
            {
                NativeArmy a = Armies[i];
                if (a.Troops > 0 && a.Troops < a.MaxTroops && !a.InBattle && !a.IsRetreating)
                {
                    int cid = (a.CurrentProvId > 0 && a.CurrentProvId < Data.ProvCount) ? Data.CountyOfProv[a.CurrentProvId] : -1;
                    bool onFriendly = cid >= 0 && cid < Counties.Length && Counties[cid].OwnerRealmId == a.OwnerRealmId && Counties[cid].OccupiedByRealmId < 0;
                    int rate = onFriendly ? Mathf.Max(28, a.MaxTroops / 18) : Mathf.Max(8, a.MaxTroops / 55);
                    a.Troops = Mathf.Min(a.MaxTroops, a.Troops + rate);
                }
            }

            // Update CK3 Ticking War Goal Score monthly
            for (int i = 0; i < Wars.Count; i++)
            {
                NativeWar w = Wars[i];
                if (!w.Active) continue;
                if (IsWarGoalControlledByAttacker(w))
                    w.TickingScore = Mathf.Min(50, w.TickingScore + 3);
                else if (Year > w.StartYear || Month > 3)
                    w.TickingScore = Mathf.Max(-50, w.TickingScore - 2);
            }
            RecalculateAllWarScores();

            // Lightweight Eurasia-Africa-East-Asia AI (0 FPS impact!)
            StepLightweightWorldAI();
        }

        public static bool IsWarGoalControlledByAttacker(NativeWar w)
        {
            if (w == null || Counties == null) return false;
            if (w.IsDuchyConquest && w.TargetDuchyId >= 0)
            {
                int found = 0;
                for (int c = 0; c < Counties.Length; c++)
                {
                    if (GetCountyAncestorTitleIdx(c, 2) == w.TargetDuchyId && Counties[c].OwnerRealmId == w.DefenderRealmId)
                    {
                        found++;
                        if (Counties[c].OccupiedByRealmId != w.AttackerRealmId) return false;
                    }
                }
                return found > 0;
            }
            if (w.TargetCountyId >= 0 && w.TargetCountyId < Counties.Length)
            {
                NativeCountyState cs = Counties[w.TargetCountyId];
                return cs.OwnerRealmId == w.AttackerRealmId || cs.OccupiedByRealmId == w.AttackerRealmId;
            }
            return false;
        }

        private static void StepLightweightWorldAI()
        {
            if (Realms.Count == 0) return;

            // 1. Resolve active AI wars cleanly
            for (int i = Wars.Count - 1; i >= 0; i--)
            {
                NativeWar w = Wars[i];
                if (!w.Active) { Wars.RemoveAt(i); continue; }
                bool involvesPlayer = (w.AttackerRealmId == PlayerRealmId || w.DefenderRealmId == PlayerRealmId);

                if (!involvesPlayer)
                {
                    if (Mathf.Abs(w.WarScore) >= 90)
                    {
                        int winner = w.WarScore > 0 ? w.AttackerRealmId : w.DefenderRealmId;
                        EnforcePeace(w, winner, bypassScoreCheck: true);
                    }
                    else if (Year - w.StartYear >= 6 && Mathf.Abs(w.WarScore) < 35)
                    {
                        WhitePeace(w, silent: true);
                    }
                }
            }

            // 2. Occasionally start 1 border war between AI realms if total active wars < 6
            if (Wars.Count < 6 && UnityEngine.Random.value < 0.28f)
            {
                int tries = 6;
                while (tries-- > 0)
                {
                    NativeRealm atk = Realms[UnityEngine.Random.Range(0, Realms.Count)];
                    if (!atk.Alive || atk.Id == PlayerRealmId || atk.LiegeRealmId >= 0 || atk.CountyCount < 2) continue;
                    if (HasAnyActiveWar(atk.Id)) continue;
                    int neighborId = FindBorderNeighborRealm(atk.Id);
                    if (neighborId >= 0 && neighborId != PlayerRealmId && !HasAnyActiveWar(neighborId))
                    {
                        DeclareWar(atk.Id, neighborId, targetCountyId: -1, duchyConquest: false, silent: true);
                        break;
                    }
                }
            }
        }

        private static void CommandAiArmyForWar(int myRealmId, int enemyRealmId, NativeWar war)
        {
            NativeRealm me = GetRealm(myRealmId);
            if (me == null || !me.Alive || me.CapitalProvId <= 0) return;

            NativeArmy army = FindArmyOfRealm(myRealmId);
            if (army == null)
            {
                army = SpawnArmyForRealm(me);
            }
            if (army == null || army.InBattle || army.IsSieging || army.IsRetreating || army.PathIndex < army.Path.Count) return;

            // Priority 1: LIBERATE own occupied counties!
            int ownOccProv = FindClosestOwnOccupiedCountyProv(army.CurrentProvId, myRealmId);
            if (ownOccProv > 0 && ownOccProv != army.CurrentProvId)
            {
                if (IssueArmyMoveOrder(army.Id, ownOccProv, silent: true)) return;
            }

            // Priority 2: If attacker and war goal county is unoccupied, prioritize War Goal!
            if (war != null && war.AttackerRealmId == myRealmId && war.TargetCountyId >= 0 && war.TargetCountyId < Counties.Length)
            {
                NativeCountyState goalCs = Counties[war.TargetCountyId];
                if (goalCs.OwnerRealmId == enemyRealmId && goalCs.OccupiedByRealmId != myRealmId)
                {
                    int gp = Data.Counties[war.TargetCountyId].CapitalId;
                    if (gp > 0 && gp != army.CurrentProvId && IssueArmyMoveOrder(army.Id, gp, silent: true)) return;
                }
            }

            // Priority 3: Siege closest unoccupied enemy county capital
            int targetProv = FindClosestEnemyCountyProv(army.CurrentProvId, enemyRealmId);
            if (targetProv > 0 && targetProv != army.CurrentProvId)
            {
                IssueArmyMoveOrder(army.Id, targetProv, silent: true);
            }
        }

        private static void StepYearlySuccessionAndEvents()
        {
            for (int i = 0; i < Realms.Count; i++)
            {
                NativeRealm r = Realms[i];
                if (!r.Alive) continue;
                r.RulerAge++;
                if (r.RulerAge >= 62 && UnityEngine.Random.value < (r.RulerAge - 58) * 0.055f)
                {
                    string oldName = r.RulerName;
                    int oldAge = r.RulerAge;
                    string heirName = GenerateHeirName(r);
                    r.RulerName = heirName;
                    r.RulerAge = 20 + (r.Id % 14);
                    r.Prestige = Mathf.Max(80f, r.Prestige * 0.55f);

                    if (r.Id == PlayerRealmId)
                    {
                        PlayerStress = Mathf.Clamp(PlayerStress - 20, 0, 100);
                        ActiveSuccessionCard = new LordSuccessionCard
                        {
                            OldRulerName = oldName,
                            ReignYears = Mathf.Max(1, oldAge - 24),
                            OldKills = 0,
                            NewRulerName = heirName,
                            RealmTitle = r.DisplayName,
                            GovLabel = CK3InstitutionSystem.GovLabel(r.Gov)
                        };
                        AddChronicle(CK3InstitutionSystem.L(
                            "先君 " + oldName + " 驾崩，新君 " + heirName + " 继位执掌 " + r.DisplayName + "。",
                            oldName + " passed away; " + heirName + " ascended the throne of " + r.DisplayName + "."));
                    }
                }
            }

            NativeRealm pr = GetRealm(PlayerRealmId);
            if (pr != null && pr.Alive)
            {
                if (PlayerLifestyle == LordLifestyle.Learning) PlayerStress = Mathf.Clamp(PlayerStress - 5, 0, 100);
                else if (HasAnyActiveWar(PlayerRealmId)) PlayerStress = Mathf.Clamp(PlayerStress + 5, 0, 100);

                if (Year >= _nextEventYear && ActiveEvent == null && ActiveSuccessionCard == null)
                {
                    _nextEventYear = Year + UnityEngine.Random.Range(2, 5);
                    TriggerPlayerNarrativeEvent(pr);
                }
            }
        }

        // =====================================================================
        // Player Commands: Play Realm, Armies, A* Pathing, Diplomacy, Titles, Decisions
        // =====================================================================

        public static void PlayAsRealm(int realmId)
        {
            NativeRealm r = GetRealm(realmId);
            if (r == null || !r.Alive) return;
            PlayerRealmId = r.Id;
            SelectedArmyId = -1;
            PlayerStress = 12;
            AddChronicle(CK3InstitutionSystem.L("切换扮演领主：" + r.DisplayName + "（" + r.RulerName + "）。",
                "Now playing as " + r.DisplayName + " (" + r.RulerName + ")."));
            HighlightVersion++;
            ShowToast(CK3InstitutionSystem.L("正在扮演：" + r.DisplayName, "Playing as: " + r.DisplayName));
        }

        public static NativeArmy RaiseOrRallyPlayerArmy()
        {
            NativeRealm pr = GetRealm(PlayerRealmId);
            if (pr == null || !pr.Alive || pr.CapitalProvId <= 0) return null;

            NativeArmy existing = FindArmyOfRealm(pr.Id);
            if (existing != null && existing.Troops > 0)
            {
                SelectedArmyId = existing.Id;
                ShowToast(CK3InstitutionSystem.L("已选中王师（" + existing.Troops + " 兵）— 右键全图任意省份行军！",
                    "Army Selected (" + existing.Troops + ") — Right-click any province to march!"));
                return existing;
            }

            NativeArmy created = SpawnArmyForRealm(pr);
            if (created != null)
            {
                SelectedArmyId = created.Id;
                AddChronicle(CK3InstitutionSystem.L("于首都集结王师 " + created.Troops + " 人，旌旗蔽日！",
                    "Raised Royal Host of " + created.Troops + " troops at capital!"));
                ShowToast(CK3InstitutionSystem.L("已集结王师（" + created.Troops + " 兵）— 右键任意省份行军！",
                    "Raised Army (" + created.Troops + ") — Right-click any province to march!"));
            }
            return created;
        }

        public static bool IssueArmyMoveOrder(int armyId, int targetProvId, bool silent = false)
        {
            if (targetProvId <= 0 || targetProvId >= Data.ProvCount || Data.IsImpassableProvince(targetProvId)) return false;
            NativeArmy army = GetArmy(armyId);
            if (army == null || army.Troops <= 0) return false;
            if (army.CurrentProvId == targetProvId) return false;

            List<int> path = FindProvincePathAStar(army.CurrentProvId, targetProvId);
            if (path == null || path.Count == 0)
            {
                if (!silent) ShowToast(CK3InstitutionSystem.L("目标省份无法抵达（请检查陆路或海域连通）", "Target province unreachable"));
                return false;
            }

            army.Path.Clear();
            army.Path.AddRange(path);
            army.PathIndex = 0;
            army.MoveProgress = 0.0f;
            army.NextProvId = army.Path[0];

            if (!silent)
            {
                int cid = Data.CountyOfProv[targetProvId];
                string dest = (cid >= 0 && cid < Data.Counties.Count)
                    ? Data.Counties[cid].DisplayName
                    : ("#" + targetProvId);
                ShowToast(CK3InstitutionSystem.L(
                    string.Format("王师开拔 → {0}（途径 {1} 省）", dest, path.Count),
                    string.Format("Army Marching → {0} ({1} provinces)", dest, path.Count)));
            }
            return true;
        }

        public static bool DisbandArmy(int armyId)
        {
            NativeArmy a = GetArmy(armyId);
            if (a == null) return false;
            if (a.InBattle)
            {
                ShowToast(CK3InstitutionSystem.L("交战中无法解散军团！", "Cannot disband while in battle!"));
                return false;
            }
            Armies.Remove(a);
            if (SelectedArmyId == armyId) SelectedArmyId = -1;
            ShowToast(CK3InstitutionSystem.L("已解散王师，将士归田。", "Army disbanded."));
            return true;
        }

        public static bool DispatchPlayerArmyToCounty(int countyId)
        {
            if (countyId < 0 || countyId >= Data.Counties.Count) return false;
            int targetProv = Data.Counties[countyId].CapitalId;
            if (targetProv <= 0) return false;
            NativeArmy army = SelectedArmyId > 0 ? GetArmy(SelectedArmyId) : null;
            if (army == null || army.OwnerRealmId != PlayerRealmId || army.Troops <= 0)
                army = RaiseOrRallyPlayerArmy();
            if (army == null) return false;
            SelectedArmyId = army.Id;
            if (army.CurrentProvId == targetProv)
            {
                army.Path.Clear(); army.PathIndex = 0; army.NextProvId = -1;
                ShowToast(CK3InstitutionSystem.L("王师已驻扎于 " + Data.Counties[countyId].DisplayName + "，正在执行围城/收复！", "Army already stationed at " + Data.Counties[countyId].DisplayName));
                return true;
            }
            return IssueArmyMoveOrder(army.Id, targetProv);
        }

        public static NativeWar DeclareWar(int attackerId, int defenderId, int targetCountyId = -1, bool duchyConquest = false, bool silent = false)
        {
            if (attackerId == defenderId || attackerId < 0 || defenderId < 0) return null;
            NativeRealm atk = GetRealm(attackerId);
            NativeRealm def = GetRealm(defenderId);
            if (atk == null || def == null || !atk.Alive || !def.Alive) return null;
            if (FindActiveWarBetween(attackerId, defenderId) != null) return null;

            // Resolve War Goal county & duchy (CK3 Casus Belli!)
            if (targetCountyId < 0 || targetCountyId >= Counties.Length || Counties[targetCountyId].OwnerRealmId != defenderId)
            {
                int closestProv = FindClosestEnemyCountyProv(atk.CapitalProvId, defenderId);
                targetCountyId = (closestProv > 0 && closestProv < Data.ProvCount) ? Data.CountyOfProv[closestProv] : def.CapitalCountyId;
            }
            int targetDuchyId = (targetCountyId >= 0) ? GetCountyAncestorTitleIdx(targetCountyId, 2) : -1;

            NativeWar w = new NativeWar
            {
                Id = _nextWarId++,
                AttackerRealmId = attackerId,
                DefenderRealmId = defenderId,
                TargetCountyId = targetCountyId,
                TargetDuchyId = targetDuchyId,
                IsDuchyConquest = duchyConquest && targetDuchyId >= 0,
                BattleScore = 0,
                OccupationScore = 0,
                TickingScore = 0,
                WarScore = 0,
                StartYear = Year,
                Active = true
            };
            Wars.Add(w);

            if (!silent || attackerId == PlayerRealmId || defenderId == PlayerRealmId)
            {
                string wName = GetWarDisplayName(w);
                AddChronicle(CK3InstitutionSystem.L(
                    atk.DisplayName + " 正式发动「" + wName + "」！",
                    atk.DisplayName + " declared war on " + def.DisplayName + "!"));
                if (!silent) ShowToast(CK3InstitutionSystem.L(
                    "已宣战：" + wName + "（占领目标或积满 100% 战分即可强制要求！）",
                    "War declared: " + wName));
            }
            return w;
        }

        public static string GetWarDisplayName(NativeWar w)
        {
            if (w == null) return "战争";
            NativeRealm atk = GetRealm(w.AttackerRealmId);
            NativeRealm def = GetRealm(w.DefenderRealmId);
            string aNm = atk != null ? atk.DisplayName : "攻方";
            string dNm = def != null ? def.DisplayName : "守方";
            if (w.IsDuchyConquest && w.TargetDuchyId >= 0 && w.TargetDuchyId < Data.Duchies.Count)
                return string.Format("{0}征服{1}公国战", aNm, Data.Duchies[w.TargetDuchyId].DisplayName);
            if (w.TargetCountyId >= 0 && w.TargetCountyId < Data.Counties.Count)
                return string.Format("{0}征服{1}战争", aNm, Data.Counties[w.TargetCountyId].DisplayName);
            return string.Format("{0}-{1}战争", aNm, dNm);
        }

        public static void EnforcePeace(NativeWar war, int winnerRealmId, bool bypassScoreCheck = false)
        {
            if (war == null || !war.Active) return;
            int winnerScore = (winnerRealmId == war.AttackerRealmId) ? war.WarScore : -war.WarScore;
            if (!bypassScoreCheck && winnerRealmId == PlayerRealmId && winnerScore < 100)
            {
                ShowToast(CK3InstitutionSystem.L(
                    string.Format("强制要求需战分达到 100%（当前 {0}%；达 50% 可谈判割地，或继续围城/会战！）", winnerScore),
                    string.Format("Need 100% Warscore to Enforce Demands (current {0}%)", winnerScore)));
                return;
            }

            war.Active = false;
            int loserRealmId = winnerRealmId == war.AttackerRealmId ? war.DefenderRealmId : war.AttackerRealmId;
            NativeRealm winner = GetRealm(winnerRealmId);
            NativeRealm loser = GetRealm(loserRealmId);

            int ceded = 0;
            bool attackerWon = (winnerRealmId == war.AttackerRealmId);

            if (attackerWon)
            {
                // Attacker wins: transfer War Goal (County or entire target Duchy) + any occupied counties!
                for (int c = 0; c < Counties.Length; c++)
                {
                    NativeCountyState cs = Counties[c];
                    if (cs.OwnerRealmId != loserRealmId) continue;
                    bool inGoal = (war.IsDuchyConquest && war.TargetDuchyId >= 0 && GetCountyAncestorTitleIdx(c, 2) == war.TargetDuchyId)
                               || (!war.IsDuchyConquest && c == war.TargetCountyId);
                    bool occupied = (cs.OccupiedByRealmId == winnerRealmId);
                    if (inGoal || occupied)
                    {
                        cs.OwnerRealmId = winnerRealmId;
                        cs.VassalRealmId = winnerRealmId;
                        cs.HolderRealmId = winnerRealmId;
                        cs.OccupiedByRealmId = -1;
                        cs.SiegeProgress = 0f;
                        cs.SiegingRealmId = -1;
                        cs.SiegingArmyId = -1;
                        cs.Control = 65;
                        ceded++;
                    }
                }
            }
            else if (winner != null && loser != null)
            {
                // Defender wins: keeps all territory + collects war reparations & prestige (authentic CK3!)
                float rep = Mathf.Clamp(loser.Gold * 0.45f, 40f, 350f);
                loser.Gold -= rep;
                winner.Gold += rep;
                winner.Prestige += 220f;
            }

            ClearWarOccupations(war);
            RecalculateAllRealmStats();
            CleanupDefeatedRealmArmiesAndWars(loserRealmId);
            MarkMapDirty();

            if (winner != null && loser != null && (winnerRealmId == PlayerRealmId || loserRealmId == PlayerRealmId))
            {
                string msg = attackerWon
                    ? CK3InstitutionSystem.L(
                        string.Format("🏆 凯旋签约：{0} 战胜 {1}，收归 {2} 处伯爵领！", winner.DisplayName, loser.DisplayName, ceded),
                        string.Format("Victory: {0} took {2} counties from {1}!", winner.DisplayName, loser.DisplayName, ceded))
                    : CK3InstitutionSystem.L(
                        string.Format("🛡 防卫胜利：{0} 击退 {1}，获赔军费并保境安民！", winner.DisplayName, loser.DisplayName),
                        string.Format("Defense Won: {0} repelled {1}!", winner.DisplayName, loser.DisplayName));
                AddChronicle(msg);
                ShowToast(msg);
            }
        }

        public static void NegotiatedPeace(NativeWar war, int proposerRealmId)
        {
            if (war == null || !war.Active) return;
            int myScore = (proposerRealmId == war.AttackerRealmId) ? war.WarScore : -war.WarScore;
            if (myScore < 50)
            {
                ShowToast(CK3InstitutionSystem.L(
                    string.Format("谈判割地需己方战分 ≥ 50% 且已占领敌方伯爵领（当前 {0}%）", myScore),
                    string.Format("Need >=50% Warscore for Negotiated Peace (current {0}%)", myScore)));
                return;
            }
            int enemyId = proposerRealmId == war.AttackerRealmId ? war.DefenderRealmId : war.AttackerRealmId;
            int ceded = 0;
            for (int c = 0; c < Counties.Length; c++)
            {
                NativeCountyState cs = Counties[c];
                if (cs.OwnerRealmId == enemyId && cs.OccupiedByRealmId == proposerRealmId)
                {
                    cs.OwnerRealmId = proposerRealmId;
                    cs.VassalRealmId = proposerRealmId;
                    cs.HolderRealmId = proposerRealmId;
                    cs.OccupiedByRealmId = -1;
                    cs.SiegeProgress = 0f;
                    cs.SiegingRealmId = -1;
                    cs.SiegingArmyId = -1;
                    cs.Control = 60;
                    ceded++;
                }
            }
            if (ceded == 0)
            {
                ShowToast(CK3InstitutionSystem.L("当前尚未实际占领任何敌方伯爵领，请先攻克城池或选择白和！", "Occupy at least one enemy county first!"));
                return;
            }
            war.Active = false;
            ClearWarOccupations(war);
            RecalculateAllRealmStats();
            CleanupDefeatedRealmArmiesAndWars(enemyId);
            MarkMapDirty();

            NativeRealm me = GetRealm(proposerRealmId);
            NativeRealm en = GetRealm(enemyId);
            string msg = CK3InstitutionSystem.L(
                string.Format("📜 谈判割地：{0} 与 {1} 议和，实际割占 {2} 处已占伯爵领！", me != null ? me.DisplayName : "", en != null ? en.DisplayName : "", ceded),
                string.Format("Negotiated Peace: annexed {0} occupied counties!", ceded));
            AddChronicle(msg);
            ShowToast(msg);
        }

        public static void SurrenderWar(NativeWar war, int loserRealmId)
        {
            if (war == null || !war.Active) return;
            int winnerId = (loserRealmId == war.AttackerRealmId) ? war.DefenderRealmId : war.AttackerRealmId;
            EnforcePeace(war, winnerId, bypassScoreCheck: true);
        }

        public static void WhitePeace(NativeWar war, bool silent = false)
        {
            if (war == null || !war.Active) return;
            war.Active = false;
            ClearWarOccupations(war);
            MarkMapDirty();
            if (!silent)
            {
                AddChronicle(CK3InstitutionSystem.L("🕊 签署无条件白和停战，各自归还占领地。", "Signed White Peace."));
                ShowToast(CK3InstitutionSystem.L("双方签署无条件白和停战，全部占领地已归还！", "White Peace signed!"));
            }
        }

        private static void ClearWarOccupations(NativeWar war)
        {
            if (war == null) return;
            int aId = war.AttackerRealmId;
            int dId = war.DefenderRealmId;

            if (Counties != null)
            {
                for (int c = 0; c < Counties.Length; c++)
                {
                    NativeCountyState cs = Counties[c];
                    bool occBetween = (cs.OwnerRealmId == aId && cs.OccupiedByRealmId == dId)
                                   || (cs.OwnerRealmId == dId && cs.OccupiedByRealmId == aId);
                    bool siegeInvolvesWar = (cs.SiegingRealmId == aId || cs.SiegingRealmId == dId)
                                         && (cs.OwnerRealmId == aId || cs.OwnerRealmId == dId);
                    // Also check if the currently attached sieging army belongs to either belligerent and is no longer at war with owner
                    if (!siegeInvolvesWar && cs.SiegingArmyId >= 0)
                    {
                        NativeArmy sa = GetArmy(cs.SiegingArmyId);
                        if (sa == null || ((sa.OwnerRealmId == aId || sa.OwnerRealmId == dId) &&
                            FindActiveWarBetween(sa.OwnerRealmId, cs.OwnerRealmId) == null))
                        {
                            siegeInvolvesWar = true;
                        }
                    }

                    if (occBetween)
                    {
                        cs.OccupiedByRealmId = -1;
                    }
                    if (occBetween || siegeInvolvesWar)
                    {
                        cs.SiegeProgress = 0f;
                        cs.SiegingRealmId = -1;
                        cs.SiegingArmyId = -1;
                        cs.IsBeingLiberated = false;
                    }
                }
            }

            // Immediately break any active field battles between the two belligerents (works even while PAUSED!)
            for (int i = Battles.Count - 1; i >= 0; i--)
            {
                NativeArmy aa = GetArmy(Battles[i].AttackerArmyId);
                NativeArmy ba = GetArmy(Battles[i].DefenderArmyId);
                bool batBetween = aa == null || ba == null
                    || (aa.OwnerRealmId == aId && ba.OwnerRealmId == dId)
                    || (aa.OwnerRealmId == dId && ba.OwnerRealmId == aId);
                if (batBetween) Battles.RemoveAt(i);
            }

            // Immediately clear frozen siege/liberation/battle flags on both sides' armies (even while PAUSED!)
            for (int i = Armies.Count - 1; i >= 0; i--)
            {
                NativeArmy a = Armies[i];
                if (a.OwnerRealmId != aId && a.OwnerRealmId != dId) continue;
                a.InBattle = false;
                a.IsSieging = false;
                a.IsLiberating = false;
                a.IsRetreating = false;
                a.RetreatDays = 0;

                // If an AI realm has NO remaining active wars after peace, disband its levies cleanly like CK3!
                if (a.OwnerRealmId != PlayerRealmId && !HasAnyActiveWar(a.OwnerRealmId))
                {
                    Armies.RemoveAt(i);
                }
            }

            RecalculateAllWarScores();
        }

        private static void CleanupDefeatedRealmArmiesAndWars(int realmId)
        {
            NativeRealm r = GetRealm(realmId);
            if (r != null && r.Alive) return;
            for (int i = Armies.Count - 1; i >= 0; i--)
            {
                if (Armies[i].OwnerRealmId == realmId)
                {
                    if (SelectedArmyId == Armies[i].Id) SelectedArmyId = -1;
                    Armies.RemoveAt(i);
                }
            }
            for (int i = Wars.Count - 1; i >= 0; i--)
            {
                NativeWar ow = Wars[i];
                if (ow.Active && (ow.AttackerRealmId == realmId || ow.DefenderRealmId == realmId))
                {
                    WhitePeace(ow, silent: true);
                }
            }
        }

        public static bool FormAlliance(int realmA, int realmB)
        {
            NativeRealm a = GetRealm(realmA);
            NativeRealm b = GetRealm(realmB);
            if (a == null || b == null || a == b || FindActiveWarBetween(realmA, realmB) != null) return false;
            if (!a.Allies.Contains(realmB)) a.Allies.Add(realmB);
            if (!b.Allies.Contains(realmA)) b.Allies.Add(realmA);
            if (realmA == PlayerRealmId) ShowToast(CK3InstitutionSystem.L("已与 " + b.DisplayName + " 缔结同盟！", "Allied with " + b.DisplayName));
            return true;
        }

        // =====================================================================
        // Meaningful De Jure & Title Tier Vassalization (Diplomatic + War Subjugation!)
        // =====================================================================

        /// <summary>
        /// Checks whether suzerainId is the Rightful De Jure Liege of targetRealmId (holds the target capital's
        /// De Jure Duchy/Kingdom/Empire/Hegemony either directly as primary title or >=50% county control).
        /// </summary>
        public static bool IsRightfulDeJureLiege(int suzerainId, int targetRealmId, out string matchedTitleName)
        {
            matchedTitleName = string.Empty;
            NativeRealm suz = GetRealm(suzerainId);
            NativeRealm tg = GetRealm(targetRealmId);
            if (suz == null || tg == null || Data == null || Counties == null) return false;
            if (suz.Tier <= tg.Tier || tg.CapitalCountyId < 0 || tg.CapitalCountyId >= Counties.Length) return false;

            for (int tier = Math.Max(2, tg.Tier + 1); tier <= suz.Tier && tier <= 5; tier++)
            {
                int tid = GetCountyAncestorTitleIdx(tg.CapitalCountyId, tier);
                if (tid < 0) continue;
                List<NativeTitleDef> list = tier == 2 ? Data.Duchies : (tier == 3 ? Data.Kingdoms : (tier == 4 ? Data.Empires : Data.Hegemonies));
                if (list == null || tid >= list.Count) continue;
                NativeTitleDef td = list[tid];
                if (td == null) continue;

                // 1. Direct primary title match (e.g., Song Dynasty Hegemony / Byzantine Empire / Kingdom of France!)
                if (!string.IsNullOrEmpty(suz.TitleKey) && string.Equals(suz.TitleKey, td.Key, StringComparison.Ordinal))
                {
                    matchedTitleName = td.DisplayName;
                    return true;
                }

                // 2. Controls >= 50% of counties in that De Jure tier title
                int total = 0, held = 0;
                for (int c = 0; c < Counties.Length; c++)
                {
                    if (GetCountyAncestorTitleIdx(c, tier) == tid)
                    {
                        total++;
                        if (Counties[c].OwnerRealmId == suzerainId) held++;
                    }
                }
                if (total > 0 && held * 2 >= total)
                {
                    matchedTitleName = td.DisplayName;
                    return true;
                }
            }
            return false;
        }

        public static int EvaluateVassalization(int suzerainId, int targetRealmId, out string reasonZh)
        {
            reasonZh = string.Empty;
            NativeRealm suz = GetRealm(suzerainId);
            NativeRealm tg = GetRealm(targetRealmId);
            if (suz == null || tg == null || !suz.Alive || !tg.Alive || suzerainId == targetRealmId)
            {
                reasonZh = "目标无效";
                return -999;
            }
            if (tg.LiegeRealmId >= 0)
            {
                reasonZh = "对方已有封君";
                return -999;
            }
            if (suz.Tier <= tg.Tier)
            {
                reasonZh = string.Format("头衔不足：我方[{0}]须高于对方[{1}]",
                    CK3InstitutionSystem.TierLabel(suz.Tier), CK3InstitutionSystem.TierLabel(tg.Tier));
                return -999;
            }
            if (FindActiveWarBetween(suzerainId, targetRealmId) != null)
            {
                reasonZh = "交战中请使用「迫使称臣」";
                return -999;
            }

            int score = -32;
            List<string> parts = new List<string>(6);
            parts.Add("基础 -32");

            string djTitle;
            if (IsRightfulDeJureLiege(suzerainId, targetRealmId, out djTitle))
            {
                score += 45;
                parts.Add("法理宗主(" + djTitle + ") +45");
            }

            int tierGap = suz.Tier - tg.Tier - 1;
            if (tierGap > 0)
            {
                int tb = tierGap * 16;
                score += tb;
                parts.Add("头衔压制 +" + tb);
            }

            float ratio = (float)Math.Max(100, suz.MaxLevies) / Math.Max(100, tg.MaxLevies);
            int mil = ratio >= 4.0f ? 35 : (ratio >= 2.5f ? 22 : (ratio >= 1.5f ? 10 : (ratio < 0.9f ? -35 : -8)));
            score += mil;
            parts.Add(string.Format("兵力威慑 {0:+#;-#;0}", mil));

            // Culture & Faith affinity from capitals
            if (suz.CapitalCountyId >= 0 && tg.CapitalCountyId >= 0 && suz.CapitalCountyId < Counties.Length && tg.CapitalCountyId < Counties.Length)
            {
                if (Counties[suz.CapitalCountyId].CultureId >= 0 && Counties[suz.CapitalCountyId].CultureId == Counties[tg.CapitalCountyId].CultureId)
                {
                    score += 15;
                    parts.Add("同文化 +15");
                }
                if (Counties[suz.CapitalCountyId].FaithId >= 0 && Counties[suz.CapitalCountyId].FaithId == Counties[tg.CapitalCountyId].FaithId)
                {
                    score += 15;
                    parts.Add("同宗教 +15");
                }
            }

            if (suz.Allies.Contains(targetRealmId))
            {
                score += 22;
                parts.Add("同盟 +22");
            }
            if (suz.Prestige >= 400f)
            {
                score += 10;
                parts.Add("高威望 +10");
            }

            reasonZh = string.Join(" | ", parts.ToArray());
            return score;
        }

        private static void ApplyVassalizationInternal(int suzerainId, int targetRealmId)
        {
            NativeRealm suz = GetRealm(suzerainId);
            NativeRealm tg = GetRealm(targetRealmId);
            if (suz == null || tg == null) return;

            tg.LiegeRealmId = suzerainId;
            // Reparent all counties owned by target realm so suzerain becomes top-level liege,
            // while target becomes a genuine expandable Direct Vassal!
            for (int c = 0; c < Counties.Length; c++)
            {
                NativeCountyState cs = Counties[c];
                if (cs.OwnerRealmId == targetRealmId)
                {
                    cs.OwnerRealmId = suzerainId;
                    cs.VassalRealmId = targetRealmId;
                    if (cs.HolderRealmId < 0 || cs.HolderRealmId == suzerainId)
                        cs.HolderRealmId = targetRealmId;
                }
            }
            RecalculateAllRealmStats();
            MarkMapDirty();
        }

        public static bool OfferVassalization(int suzerainId, int targetRealmId)
        {
            NativeRealm suz = GetRealm(suzerainId);
            NativeRealm tg = GetRealm(targetRealmId);
            if (suz == null || tg == null) return false;

            string reason;
            int score = EvaluateVassalization(suzerainId, targetRealmId, out reason);
            if (score < 0)
            {
                if (suzerainId == PlayerRealmId)
                {
                    ShowToast(CK3InstitutionSystem.L(
                        string.Format("劝降被拒（意愿 {0}）：{1}", score > -900 ? score.ToString() : "不可", reason),
                        string.Format("Vassalage refused ({0}): {1}", score, reason)));
                }
                return false;
            }

            ApplyVassalizationInternal(suzerainId, targetRealmId);
            suz.Prestige += 80f;
            string msg = CK3InstitutionSystem.L(
                string.Format("👑 纳土称臣：{0} 接受我方头衔与法理权威，成为 {1} 的直属封臣！（Ctrl+左键可展开封臣版图）", tg.DisplayName, suz.DisplayName),
                string.Format("👑 {0} swore fealty as Direct Vassal of {1}!", tg.DisplayName, suz.DisplayName));
            AddChronicle(msg);
            if (suzerainId == PlayerRealmId) ShowToast(msg);
            return true;
        }

        public static bool SubjugateInWar(NativeWar war, int victorId)
        {
            if (war == null || !war.Active) return false;
            int loserId = victorId == war.AttackerRealmId ? war.DefenderRealmId : war.AttackerRealmId;
            NativeRealm victor = GetRealm(victorId);
            NativeRealm loser = GetRealm(loserId);
            if (victor == null || loser == null) return false;

            if (victor.Tier <= loser.Tier)
            {
                if (victorId == PlayerRealmId)
                    ShowToast(CK3InstitutionSystem.L(
                        string.Format("无法迫使称臣：我方[{0}]必须高于敌方[{1}]！", CK3InstitutionSystem.TierLabel(victor.Tier), CK3InstitutionSystem.TierLabel(loser.Tier)),
                        "Need strictly higher title tier to subjugate!"));
                return false;
            }
            int myScore = victorId == war.AttackerRealmId ? war.WarScore : -war.WarScore;
            if (myScore < 85)
            {
                if (victorId == PlayerRealmId)
                    ShowToast(CK3InstitutionSystem.L(
                        string.Format("迫使称臣需战分 ≥ 85%（当前 {0}%）", myScore),
                        string.Format("Need >=85% Warscore to subjugate (current {0}%)", myScore)));
                return false;
            }

            war.Active = false;
            ClearWarOccupations(war);
            ApplyVassalizationInternal(victorId, loserId);
            CleanupDefeatedRealmArmiesAndWars(loserId);
            victor.Prestige += 180f;

            string msg = CK3InstitutionSystem.L(
                string.Format("👑 武力臣服：{0} 城下之盟，举国向 {1} 称臣纳土为直属封臣！", loser.DisplayName, victor.DisplayName),
                string.Format("👑 Subjugated {0} as Direct Vassal of {1}!", loser.DisplayName, victor.DisplayName));
            AddChronicle(msg);
            if (victorId == PlayerRealmId) ShowToast(msg);
            return true;
        }

        public static bool TryCreateHigherTitle(int realmId)
        {
            NativeRealm r = GetRealm(realmId);
            if (r == null || !r.Alive || r.Tier >= 5) return false;
            int costGold = 120 + r.Tier * 100;
            if (r.Gold < costGold)
            {
                if (realmId == PlayerRealmId) ShowToast(CK3InstitutionSystem.L("金币不足（需 " + costGold + " 金）", "Need " + costGold + " Gold"));
                return false;
            }

            // Check De Jure holding >= 50% for the next tier above r.Tier
            int nextTier = r.Tier + 1;
            List<NativeTitleDef> titleList = nextTier == 2 ? Data.Duchies
                : (nextTier == 3 ? Data.Kingdoms : (nextTier == 4 ? Data.Empires : Data.Hegemonies));
            if (titleList == null || titleList.Count == 0) return false;

            int[] totalC = new int[titleList.Count];
            int[] heldC = new int[titleList.Count];
            for (int c = 0; c < Data.Counties.Count; c++)
            {
                int tid = GetCountyAncestorTitleIdx(c, nextTier);
                if (tid < 0 || tid >= titleList.Count) continue;
                totalC[tid]++;
                if (Counties[c].OwnerRealmId == realmId) heldC[tid]++;
            }

            int bestTid = -1;
            int bestHeld = 0;
            for (int t = 0; t < titleList.Count; t++)
            {
                if (totalC[t] > 0 && heldC[t] * 2 >= totalC[t] && heldC[t] > bestHeld)
                {
                    bestHeld = heldC[t];
                    bestTid = t;
                }
            }

            if (bestTid < 0)
            {
                if (realmId == PlayerRealmId)
                    ShowToast(CK3InstitutionSystem.L("需持有任意法理上级头衔 ≥50% 伯爵领方可创立！", "Need >=50% de jure counties to create title!"));
                return false;
            }

            NativeTitleDef td = titleList[bestTid];
            r.Gold -= costGold;
            r.Prestige += 200f;
            r.Tier = nextTier;
            r.TitleKey = td.Key;
            r.NameZh = td.NameZh;
            r.NameEn = td.NameEn;
            MarkMapDirty();

            AddChronicle(CK3InstitutionSystem.L(
                "创立尊号：晋升为 " + r.DisplayName + "（" + CK3InstitutionSystem.TierLabel(r.Tier) + "）！",
                "Title Created: " + r.DisplayName + "!"));
            if (realmId == PlayerRealmId)
                ShowToast(CK3InstitutionSystem.L("★ 创立头衔成功：" + r.DisplayName + "！", "★ Created Title: " + r.DisplayName + "!"));
            return true;
        }

        public struct NativeTitleOption
        {
            public string Key;
            public string DisplayName;
            public string NameZh;
            public string NameEn;
            public int Tier;
            public int Index;
            public int HeldCounties;
            public int TotalCounties;
            public int GoldCost;
            public bool IsPrimary;
            public bool CanCreate;
        }

        public static List<NativeTitleOption> GetNativeTitleOptions(int realmId)
        {
            List<NativeTitleOption> res = new List<NativeTitleOption>(16);
            NativeRealm r = GetRealm(realmId);
            if (r == null || !r.Alive || Data == null || Counties == null) return res;

            if (!string.IsNullOrEmpty(r.TitleKey) && !r.HeldTitleKeys.Contains(r.TitleKey))
                r.HeldTitleKeys.Add(r.TitleKey);

            // 1. All held titles (can switch Primary among equal-or-higher tier!)
            for (int i = 0; i < r.HeldTitleKeys.Count; i++)
            {
                string key = r.HeldTitleKeys[i];
                NativeTitleDef td; int tTier; int tIdx;
                if (!FindTitleDefByKey(key, out td, out tTier, out tIdx)) continue;
                res.Add(new NativeTitleOption
                {
                    Key = td.Key,
                    DisplayName = td.DisplayName,
                    NameZh = td.NameZh,
                    NameEn = td.NameEn,
                    Tier = tTier,
                    Index = tIdx,
                    IsPrimary = string.Equals(r.TitleKey, td.Key, StringComparison.Ordinal),
                    CanCreate = false
                });
            }

            // 2. Any De Jure Duchy/Kingdom/Empire/Hegemony where realm controls >= 50% counties (CK3 Create Title!)
            for (int tier = 5; tier >= 2; tier--)
            {
                List<NativeTitleDef> list = tier == 2 ? Data.Duchies : (tier == 3 ? Data.Kingdoms : (tier == 4 ? Data.Empires : Data.Hegemonies));
                if (list == null || list.Count == 0) continue;
                int[] tot = new int[list.Count];
                int[] held = new int[list.Count];
                for (int c = 0; c < Data.Counties.Count; c++)
                {
                    int tid = GetCountyAncestorTitleIdx(c, tier);
                    if (tid < 0 || tid >= list.Count) continue;
                    tot[tid]++;
                    if (Counties[c].OwnerRealmId == realmId) held[tid]++;
                }
                int costGold = tier == 2 ? 120 : (tier == 3 ? 250 : (tier == 4 ? 500 : 1000));
                for (int tid = 0; tid < list.Count; tid++)
                {
                    if (tot[tid] <= 0 || held[tid] * 2 < tot[tid]) continue;
                    NativeTitleDef td = list[tid];
                    if (r.HeldTitleKeys.Contains(td.Key)) continue;
                    res.Add(new NativeTitleOption
                    {
                        Key = td.Key,
                        DisplayName = td.DisplayName,
                        NameZh = td.NameZh,
                        NameEn = td.NameEn,
                        Tier = tier,
                        Index = tid,
                        HeldCounties = held[tid],
                        TotalCounties = tot[tid],
                        GoldCost = costGold,
                        IsPrimary = false,
                        CanCreate = true
                    });
                }
            }
            return res;
        }

        private static bool FindTitleDefByKey(string key, out NativeTitleDef td, out int tier, out int idx)
        {
            td = null; tier = 0; idx = -1;
            if (string.IsNullOrEmpty(key) || Data == null) return false;
            for (int t = 5; t >= 2; t--)
            {
                List<NativeTitleDef> list = t == 2 ? Data.Duchies : (t == 3 ? Data.Kingdoms : (t == 4 ? Data.Empires : Data.Hegemonies));
                if (list == null) continue;
                for (int i = 0; i < list.Count; i++)
                {
                    if (string.Equals(list[i].Key, key, StringComparison.Ordinal))
                    {
                        td = list[i]; tier = t; idx = i; return true;
                    }
                }
            }
            return false;
        }

        public static bool SwitchNativePrimaryTitle(int realmId, string titleKey)
        {
            NativeRealm r = GetRealm(realmId);
            if (r == null || !r.Alive) return false;
            if (!r.HeldTitleKeys.Contains(titleKey)) return false;
            NativeTitleDef td; int tTier; int tIdx;
            if (!FindTitleDefByKey(titleKey, out td, out tTier, out tIdx)) return false;
            if (tTier < r.Tier)
            {
                if (realmId == PlayerRealmId)
                    ShowToast(CK3InstitutionSystem.L("主头衔须与当前头衔同级或更高（CK3 规则）！", "Primary title must be equal or higher tier!"));
                return false;
            }
            r.TitleKey = td.Key;
            r.NameZh = td.NameZh;
            r.NameEn = td.NameEn;
            r.Tier = tTier;
            MarkMapDirty();
            string msg = CK3InstitutionSystem.L("★ 已切换主要头衔为：" + r.DisplayName + "！", "★ Switched Primary Title to: " + r.DisplayName);
            AddChronicle(msg);
            if (realmId == PlayerRealmId) ShowToast(msg);
            return true;
        }

        public static bool CreateNativeTitle(int realmId, int tier, int titleIdx)
        {
            NativeRealm r = GetRealm(realmId);
            if (r == null || !r.Alive || Data == null) return false;
            List<NativeTitleDef> list = tier == 2 ? Data.Duchies : (tier == 3 ? Data.Kingdoms : (tier == 4 ? Data.Empires : Data.Hegemonies));
            if (list == null || titleIdx < 0 || titleIdx >= list.Count) return false;
            NativeTitleDef td = list[titleIdx];
            int costGold = tier == 2 ? 120 : (tier == 3 ? 250 : (tier == 4 ? 500 : 1000));
            int gainPrestige = tier == 2 ? 300 : (tier == 3 ? 400 : (tier == 4 ? 500 : 600));
            if (r.Gold < costGold)
            {
                if (realmId == PlayerRealmId) ShowToast(CK3InstitutionSystem.L("金币不足（需 " + costGold + " 金）", "Need " + costGold + " Gold"));
                return false;
            }
            r.Gold -= costGold;
            r.Prestige += gainPrestige;
            if (!r.HeldTitleKeys.Contains(td.Key)) r.HeldTitleKeys.Add(td.Key);
            if (tier > r.Tier)
            {
                r.Tier = tier;
                r.TitleKey = td.Key;
                r.NameZh = td.NameZh;
                r.NameEn = td.NameEn;
            }
            MarkMapDirty();
            string msg = CK3InstitutionSystem.L(
                string.Format("★ 创立头衔【{0}】（声望 +{1}）！", td.DisplayName, gainPrestige),
                string.Format("★ Created {0} (+{1} Prestige)!", td.DisplayName, gainPrestige));
            AddChronicle(msg);
            if (realmId == PlayerRealmId) ShowToast(msg);
            return true;
        }

        // =====================================================================
        // Player Life Decisions (6) & Narrative Events (16)
        // =====================================================================

        public static void SetPlayerLifestyle(LordLifestyle ls) { PlayerLifestyle = ls; }

        public static int GetDecisionCooldown(int id)
        {
            if (id < 0 || id >= DecisionCooldownYear.Length) return 0;
            int cdYears = id == 4 ? 2 : (id <= 1 ? 3 : 5);
            return Mathf.Max(0, DecisionCooldownYear[id] + cdYears - Year);
        }

        public static bool ExecuteDecision(int id)
        {
            NativeRealm r = GetRealm(PlayerRealmId);
            if (r == null || !r.Alive) return false;
            if (GetDecisionCooldown(id) > 0) return false;

            switch (id)
            {
                case 0: // 盛大宴会
                    if (r.Gold < 50f) { ShowToast("需 50 金"); return false; }
                    r.Gold -= 50f; PlayerStress = Mathf.Clamp(PlayerStress - 28, 0, 100); r.Prestige += 60f; r.Mandate = Mathf.Clamp(r.Mandate + 5, 0, 100);
                    ShowToast(CK3InstitutionSystem.L("盛大宴会：压力 -28，威望 +60", "Grand Feast: Stress -28, Prestige +60"));
                    break;
                case 1: // 皇家围猎
                    if (r.Gold < 40f) { ShowToast("需 40 金"); return false; }
                    r.Gold -= 40f; PlayerStress = Mathf.Clamp(PlayerStress - 32, 0, 100); r.Prestige += 70f;
                    ShowToast(CK3InstitutionSystem.L("皇家围猎：压力 -32，威望 +70", "Royal Hunt: Stress -32, Prestige +70"));
                    break;
                case 2: // 巡幸疆域
                    if (r.Gold < 80f) { ShowToast("需 80 金"); return false; }
                    r.Gold -= 80f; r.Mandate = Mathf.Clamp(r.Mandate + 15, 0, 100); r.Prestige += 100f;
                    ShowToast(CK3InstitutionSystem.L("巡幸疆域：天命 +15，威望 +100", "Grand Tour: Mandate +15, Prestige +100"));
                    break;
                case 3: // 宫廷大婚/求嗣
                    r.HeirCount++; r.Prestige += 50f; PlayerStress = Mathf.Clamp(PlayerStress - 14, 0, 100);
                    ShowToast(CK3InstitutionSystem.L("喜得皇嗣：继承人 +" + r.HeirCount, "Heir Born! Total Heirs: " + r.HeirCount));
                    break;
                case 4: // 征召禁卫军团
                    if (r.Gold < 70f) { ShowToast("需 70 金"); return false; }
                    r.Gold -= 70f;
                    NativeArmy a = RaiseOrRallyPlayerArmy();
                    if (a != null) { a.Troops += 800; a.MaxTroops += 800; }
                    ShowToast(CK3InstitutionSystem.L("征召禁卫：王师增兵 +800！", "Mustered +800 Men-at-Arms!"));
                    break;
                case 5: // 王室法典改制
                    if (r.Prestige < 150f) { ShowToast("需 150 威望"); return false; }
                    r.Prestige -= 150f;
                    if (r.CrownAuth < 3) r.CrownAuth++;
                    else r.Mandate = Mathf.Clamp(r.Mandate + 18, 0, 100);
                    ShowToast(CK3InstitutionSystem.L("颁布王室法典：王权 Lv." + r.CrownAuth, "Royal Decree: Crown Authority Lv." + r.CrownAuth));
                    break;
            }
            DecisionCooldownYear[id] = Year;
            return true;
        }

        public static void ResolveEventChoice(int idx)
        {
            NativeNarrativeEvent ev = ActiveEvent;
            ActiveEvent = null;
            if (ev == null || idx < 0 || idx >= ev.Choices.Count) return;
            NativeRealm r = GetRealm(PlayerRealmId);
            if (r != null && ev.Choices[idx].Apply != null) ev.Choices[idx].Apply(r);
        }

        public static void DismissSuccessionCard() { ActiveSuccessionCard = null; }

        private static void TriggerPlayerNarrativeEvent(NativeRealm r)
        {
            int picked = UnityEngine.Random.Range(0, 16);
            if (picked == _lastEventId) picked = (picked + 3) % 16;
            _lastEventId = picked;

            string[] titlesZh = new string[]
            {
                "边关军报·请缨出征", "丝路商团·异域贡宝", "殿试放榜·寒门良才", "五谷丰登·嘉禾呈瑞",
                "藩镇上表·暗流涌动", "夜阑批奏·心神俱疲", "太史观星·祥瑞示警", "将作监造·神兵出炉",
                "大雪封道·开仓赈灾", "番邦使节·朝觐献马", "海港兴商·宝船启航", "名医入宫·养生良方",
                "修撰国史·铭刻功业", "宫廷暗影·刺客伏诛", "猛将投效·请领先锋", "盛世会盟·万邦来朝"
            };
            string[] bodiesZh = new string[]
            {
                r.DisplayName + " 边军大将奏请整饬甲胄，以待时机开疆拓土。",
                "满载香料与锦缎的商队抵达首都，请求御赐通关文牒。",
                "科举中寒门俊杰策论惊艳朝野，众臣请圣裁擢用。",
                "今年风调雨顺，粮仓充盈，地方官献表称颂圣明。",
                "数名封臣联名上疏请求减赋，暗中试探中枢威严。",
                "军国奏章堆积如山，近侍劝请陛下暂歇微服散心。",
                "太史令夜观星象，奏报天象异动，请旨定夺应对。",
                "大匠耗时数载铸就明光铠与百炼刀，呈献御前。",
                "北境暴雪封路，饥民聚集城下，地方急求赈济。",
                "远邦使团携骏马奇珍入觐，愿与 " + r.DisplayName + " 永结修好。",
                "沿海大港商贾云集，邀朝廷共资助远洋贸易船队。",
                "御医采得珍稀灵草进献安神汤剂，可解久病疲惫。",
                "翰林学士奏请编修本朝实录，将圣主伟业传之千秋。",
                "夜巡侍卫截获潜入宫禁的刺客，已押入天牢候审。",
                "四方游侠猛将慕名来投，愿率麾下亲兵效命王师。",
                "四海升平，周边诸邦遣使请盟，共襄盛举。"
            };

            NativeNarrativeEvent ev = new NativeNarrativeEvent
            {
                EventId = picked,
                TitleZh = titlesZh[picked],
                TitleEn = "Royal Court Event #" + (picked + 1),
                BodyZh = bodiesZh[picked],
                BodyEn = "An important matter requires your sovereign decision in " + r.DisplayName + "."
            };
            ev.Choices.Add(new NativeEventChoice
            {
                LabelZh = "恩威并施·厚赐安邦（金币-40，威望+85，天命+10）",
                LabelEn = "Generous Sovereign (-40 Gold, +85 Prestige, +10 Mandate)",
                Apply = rm => { rm.Gold -= 40f; rm.Prestige += 85f; rm.Mandate = Mathf.Clamp(rm.Mandate + 10, 0, 100); PlayerStress = Mathf.Clamp(PlayerStress - 10, 0, 100); }
            });
            ev.Choices.Add(new NativeEventChoice
            {
                LabelZh = "务实充库·开源节流（金币+85，威望+25）",
                LabelEn = "Pragmatic Treasury (+85 Gold, +25 Prestige)",
                Apply = rm => { rm.Gold += 85f; rm.Prestige += 25f; }
            });
            ActiveEvent = ev;
        }

        // =====================================================================
        // Standalone Quick Save / Load (CK3NativeSaves/quicksave.json.gz)
        // =====================================================================

        private static string GetSaveFilePath()
        {
            string dir = Path.Combine(Application.persistentDataPath, "CK3NativeSaves");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            return Path.Combine(dir, "quicksave.json.gz");
        }

        public static bool QuickSave()
        {
            if (!IsActive || Counties == null) return false;
            try
            {
                JObject root = new JObject();
                root["version"] = 1;
                root["scenario"] = ActiveScenario;
                root["year"] = Year;
                root["month"] = Month;
                root["day"] = Day;
                root["playerRealmId"] = PlayerRealmId;
                root["lifestyle"] = (int)PlayerLifestyle;
                root["stress"] = PlayerStress;

                JArray cOwner = new JArray();
                JArray cVassal = new JArray();
                JArray cOcc = new JArray();
                for (int i = 0; i < Counties.Length; i++)
                {
                    cOwner.Add(Counties[i].OwnerRealmId);
                    cVassal.Add(Counties[i].VassalRealmId);
                    cOcc.Add(Counties[i].OccupiedByRealmId);
                }
                root["cOwner"] = cOwner;
                root["cVassal"] = cVassal;
                root["cOcc"] = cOcc;

                JArray rArr = new JArray();
                for (int i = 0; i < Realms.Count; i++)
                {
                    NativeRealm r = Realms[i];
                    if (!r.Alive) continue;
                    JObject o = new JObject();
                    o["id"] = r.Id; o["nameZh"] = r.NameZh; o["ruler"] = r.RulerName; o["age"] = r.RulerAge;
                    o["tier"] = r.Tier; o["gov"] = r.Gov; o["gold"] = Mathf.RoundToInt(r.Gold);
                    o["prestige"] = Mathf.RoundToInt(r.Prestige); o["mandate"] = r.Mandate; o["auth"] = r.CrownAuth;
                    rArr.Add(o);
                }
                root["realms"] = rArr;

                using (FileStream fs = File.Create(GetSaveFilePath()))
                using (GZipStream gz = new GZipStream(fs, CompressionMode.Compress))
                using (StreamWriter sw = new StreamWriter(gz, Encoding.UTF8))
                {
                    sw.Write(root.ToString(Newtonsoft.Json.Formatting.None));
                }
                ShowToast(CK3InstitutionSystem.L("CK3 原生大世界快速存档完成！", "CK3 Native Quick-Saved!"));
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError("[CK3Native] Save failed: " + ex);
                return false;
            }
        }

        public static bool QuickLoad()
        {
            string path = GetSaveFilePath();
            if (!File.Exists(path)) { ShowToast(CK3InstitutionSystem.L("暂无原生快速存档", "No quick-save found")); return false; }
            try
            {
                string txt;
                using (FileStream fs = File.OpenRead(path))
                using (GZipStream gz = new GZipStream(fs, CompressionMode.Decompress))
                using (StreamReader sr = new StreamReader(gz, Encoding.UTF8))
                {
                    txt = sr.ReadToEnd();
                }
                JObject root = JObject.Parse(txt);
                string scen = root["scenario"] != null ? root["scenario"].Value<string>() : "1066";
                LoadScenario(scen);

                Year = root["year"].Value<int>();
                Month = root["month"].Value<int>();
                Day = root["day"].Value<int>();
                PlayerRealmId = root["playerRealmId"].Value<int>();
                PlayerLifestyle = (LordLifestyle)Mathf.Clamp(root["lifestyle"].Value<int>(), 0, 4);
                PlayerStress = root["stress"].Value<int>();

                JArray cOwner = root["cOwner"] as JArray;
                JArray cVassal = root["cVassal"] as JArray;
                JArray cOcc = root["cOcc"] as JArray;
                if (cOwner != null)
                {
                    int m = Mathf.Min(Counties.Length, cOwner.Count);
                    for (int i = 0; i < m; i++)
                    {
                        Counties[i].OwnerRealmId = cOwner[i].Value<int>();
                        if (cVassal != null && i < cVassal.Count) Counties[i].VassalRealmId = cVassal[i].Value<int>();
                        if (cOcc != null && i < cOcc.Count) Counties[i].OccupiedByRealmId = cOcc[i].Value<int>();
                    }
                }
                JArray rArr = root["realms"] as JArray;
                if (rArr != null)
                {
                    for (int i = 0; i < rArr.Count; i++)
                    {
                        JObject o = rArr[i] as JObject;
                        if (o == null) continue;
                        NativeRealm r = GetRealm(o["id"].Value<int>());
                        if (r == null) continue;
                        r.NameZh = o["nameZh"].Value<string>();
                        r.RulerName = o["ruler"].Value<string>();
                        r.RulerAge = o["age"].Value<int>();
                        r.Tier = o["tier"].Value<int>();
                        r.Gov = o["gov"].Value<int>();
                        r.Gold = o["gold"].Value<float>();
                        r.Prestige = o["prestige"].Value<float>();
                        r.Mandate = o["mandate"].Value<int>();
                        r.CrownAuth = o["auth"].Value<int>();
                    }
                }
                RecalculateAllRealmStats();
                MarkMapDirty();
                ShowToast(CK3InstitutionSystem.L("已载入 CK3 原生存档 (" + FormattedDate + ")", "Loaded CK3 Save (" + FormattedDate + ")"));
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError("[CK3Native] Load failed: " + ex);
                return false;
            }
        }

        // =====================================================================
        // Zero-GC 13,269-Province Graph A* Pathfinding
        // =====================================================================

        public static List<int> FindProvincePathAStar(int startProv, int goalProv)
        {
            int n = Data.ProvCount;
            if (startProv <= 0 || startProv >= n || goalProv <= 0 || goalProv >= n) return null;
            if (Data.AdjOff == null || Data.AdjNbr == null || Data.AdjOff.Length <= n) return null;

            if (_astarStamp == null || _astarStamp.Length < n)
            {
                _astarStamp = new int[n];
                _astarParent = new int[n];
                _astarG = new float[n];
                _heapNodes = new int[n];
                _heapF = new float[n];
            }

            _astarGen++;
            if (_astarGen <= 0)
            {
                Array.Clear(_astarStamp, 0, _astarStamp.Length);
                _astarGen = 1;
            }

            int gen = _astarGen;
            _heapCount = 0;
            float gx = Data.ProvCx[goalProv];
            float gy = Data.ProvCy[goalProv];

            _astarStamp[startProv] = gen;
            _astarParent[startProv] = -1;
            _astarG[startProv] = 0f;
            HeapPush(startProv, Heuristic(Data.ProvCx[startProv], Data.ProvCy[startProv], gx, gy));

            int expanded = 0;
            bool found = false;

            while (_heapCount > 0 && expanded < 8000)
            {
                int cur = HeapPop();
                if (cur == goalProv) { found = true; break; }
                expanded++;

                int off0 = Data.AdjOff[cur];
                int off1 = Data.AdjOff[cur + 1];
                float curG = _astarG[cur];
                float cx = Data.ProvCx[cur];
                float cy = Data.ProvCy[cur];

                for (int e = off0; e < off1; e++)
                {
                    int nb = Data.AdjNbr[e];
                    if (nb <= 0 || nb >= n || Data.IsImpassableProvince(nb)) continue;

                    float step = Heuristic(cx, cy, Data.ProvCx[nb], Data.ProvCy[nb]);
                    if (step < 0.002f) step = 0.002f;
                    // Mild sea penalty so armies prefer overland routes unless crossing straits/seas
                    if (Data.IsSeaProvince(nb)) step *= 1.45f;

                    float candG = curG + step;
                    if (_astarStamp[nb] != gen || candG < _astarG[nb])
                    {
                        _astarStamp[nb] = gen;
                        _astarParent[nb] = cur;
                        _astarG[nb] = candG;
                        float f = candG + Heuristic(Data.ProvCx[nb], Data.ProvCy[nb], gx, gy) * 1.15f;
                        HeapPush(nb, f);
                    }
                }
            }

            if (!found) return null;

            List<int> path = new List<int>(32);
            int p = goalProv;
            int guard = 512;
            while (p != startProv && p > 0 && guard-- > 0)
            {
                path.Add(p);
                p = _astarParent[p];
            }
            path.Reverse();
            return path;
        }

        private static float Heuristic(float x1, float y1, float x2, float y2)
        {
            float dx = (x2 - x1) * 2.0f; // 2:1 aspect ratio
            float dy = y2 - y1;
            return Mathf.Sqrt(dx * dx + dy * dy);
        }

        private static void HeapPush(int node, float f)
        {
            if (_heapCount >= _heapNodes.Length) return;
            int i = _heapCount++;
            _heapNodes[i] = node;
            _heapF[i] = f;
            while (i > 0)
            {
                int p = (i - 1) >> 1;
                if (_heapF[p] <= _heapF[i]) break;
                int tn = _heapNodes[p]; float tf = _heapF[p];
                _heapNodes[p] = _heapNodes[i]; _heapF[p] = _heapF[i];
                _heapNodes[i] = tn; _heapF[i] = tf;
                i = p;
            }
        }

        private static int HeapPop()
        {
            int top = _heapNodes[0];
            _heapCount--;
            if (_heapCount > 0)
            {
                _heapNodes[0] = _heapNodes[_heapCount];
                _heapF[0] = _heapF[_heapCount];
                int i = 0;
                while (true)
                {
                    int l = (i << 1) + 1;
                    int r = l + 1;
                    int best = i;
                    if (l < _heapCount && _heapF[l] < _heapF[best]) best = l;
                    if (r < _heapCount && _heapF[r] < _heapF[best]) best = r;
                    if (best == i) break;
                    int tn = _heapNodes[i]; float tf = _heapF[i];
                    _heapNodes[i] = _heapNodes[best]; _heapF[i] = _heapF[best];
                    _heapNodes[best] = tn; _heapF[best] = tf;
                    i = best;
                }
            }
            return top;
        }

        // =====================================================================
        // Query Helpers
        // =====================================================================

        public static int GetCountyAncestorTitleIdx(int countyId, int tier)
        {
            if (countyId < 0 || countyId >= Data.Counties.Count) return -1;
            if (tier <= 1) return countyId;
            int d = (Counties != null && countyId < Counties.Length && Counties[countyId].DuchyId >= 0)
                ? Counties[countyId].DuchyId
                : Data.Counties[countyId].ParentId;
            if (tier == 2 || d < 0 || d >= Data.Duchies.Count) return tier == 2 ? d : -1;
            int k = (ActiveDuchyKing != null && d < ActiveDuchyKing.Length)
                ? ActiveDuchyKing[d]
                : Data.Duchies[d].ParentId;
            if (tier == 3 || k < 0 || k >= Data.Kingdoms.Count) return tier == 3 ? k : -1;
            int e = (ActiveKingEmp != null && k < ActiveKingEmp.Length)
                ? ActiveKingEmp[k]
                : Data.Kingdoms[k].ParentId;
            if (tier == 4) return e;
            // Tier 5: Hegemony
            int h = Data.Kingdoms[k].SecondaryId;
            if (h >= 0) return h;
            if (e >= 0 && e < Data.Empires.Count) return Data.Empires[e].ParentId;
            return -1;
        }

        public static NativeArmy GetArmy(int armyId)
        {
            for (int i = 0; i < Armies.Count; i++) if (Armies[i].Id == armyId) return Armies[i];
            return null;
        }

        public static NativeArmy FindArmyOfRealm(int realmId)
        {
            for (int i = 0; i < Armies.Count; i++) if (Armies[i].OwnerRealmId == realmId && Armies[i].Troops > 0) return Armies[i];
            return null;
        }

        private static NativeArmy SpawnArmyForRealm(NativeRealm r)
        {
            if (r == null || r.CapitalProvId <= 0) return null;
            NativeArmy a = new NativeArmy
            {
                Id = _nextArmyId++,
                OwnerRealmId = r.Id,
                CurrentProvId = r.CapitalProvId,
                Troops = Mathf.Max(300, r.MaxLevies),
                MaxTroops = Mathf.Max(300, r.MaxLevies),
                IsAtSea = Data.IsSeaProvince(r.CapitalProvId)
            };
            Armies.Add(a);
            return a;
        }

        public static NativeWar FindActiveWarBetween(int r1, int r2)
        {
            for (int i = 0; i < Wars.Count; i++)
            {
                NativeWar w = Wars[i];
                if (!w.Active) continue;
                if ((w.AttackerRealmId == r1 && w.DefenderRealmId == r2) ||
                    (w.AttackerRealmId == r2 && w.DefenderRealmId == r1)) return w;
            }
            return null;
        }

        public static bool HasAnyActiveWar(int realmId)
        {
            for (int i = 0; i < Wars.Count; i++)
            {
                if (Wars[i].Active && (Wars[i].AttackerRealmId == realmId || Wars[i].DefenderRealmId == realmId)) return true;
            }
            return false;
        }

        private static void AdjustBattleScore(NativeWar w, int winnerRealmId, int delta)
        {
            int sign = (winnerRealmId == w.AttackerRealmId) ? 1 : -1;
            w.BattleScore = Mathf.Clamp(w.BattleScore + sign * delta, -50, 50);
            RecalculateAllWarScores();
        }

        private static int FindClosestOwnOccupiedCountyProv(int fromProv, int myRealmId)
        {
            if (fromProv <= 0 || fromProv >= Data.ProvCount || Counties == null) return -1;
            float fx = Data.ProvCx[fromProv];
            float fy = Data.ProvCy[fromProv];
            int bestP = -1;
            float bestD = float.MaxValue;
            for (int c = 0; c < Counties.Length; c++)
            {
                if (Counties[c].OwnerRealmId != myRealmId || Counties[c].OccupiedByRealmId < 0) continue;
                int cp = Data.Counties[c].CapitalId;
                if (cp <= 0 || cp >= Data.ProvCount) continue;
                float d = Heuristic(fx, fy, Data.ProvCx[cp], Data.ProvCy[cp]);
                if (d < bestD) { bestD = d; bestP = cp; }
            }
            return bestP;
        }

        private static int FindBorderNeighborRealm(int realmId)
        {
            if (Data.AdjOff == null || Data.AdjNbr == null) return -1;
            for (int c = 0; c < Counties.Length; c++)
            {
                if (Counties[c].OwnerRealmId != realmId) continue;
                int p = Data.Counties[c].CapitalId;
                if (p <= 0 || p >= Data.ProvCount) continue;
                int o0 = Data.AdjOff[p];
                int o1 = Data.AdjOff[p + 1];
                for (int e = o0; e < o1; e++)
                {
                    int nb = Data.AdjNbr[e];
                    if (nb <= 0 || nb >= Data.ProvCount) continue;
                    int nbc = Data.CountyOfProv[nb];
                    if (nbc >= 0 && nbc < Counties.Length)
                    {
                        int nr = Counties[nbc].OwnerRealmId;
                        if (nr >= 0 && nr != realmId) return nr;
                    }
                }
            }
            return -1;
        }

        private static int FindClosestEnemyCountyProv(int fromProv, int enemyRealmId)
        {
            if (fromProv <= 0 || fromProv >= Data.ProvCount) return -1;
            float fx = Data.ProvCx[fromProv];
            float fy = Data.ProvCy[fromProv];
            int bestP = -1;
            float bestD = float.MaxValue;
            for (int c = 0; c < Counties.Length; c++)
            {
                if (Counties[c].OwnerRealmId != enemyRealmId || Counties[c].OccupiedByRealmId >= 0) continue;
                int cp = Data.Counties[c].CapitalId;
                if (cp <= 0 || cp >= Data.ProvCount) continue;
                float d = Heuristic(fx, fy, Data.ProvCx[cp], Data.ProvCy[cp]);
                if (d < bestD) { bestD = d; bestP = cp; }
            }
            return bestP;
        }

        private static string GenerateHeirName(NativeRealm r)
        {
            string[] eastNames = new string[] { "承宗", "弘毅", "元祐", "昭明", "文景", "景泰", "永安" };
            string[] westNames = new string[] { "亨利", "腓特烈", "阿历克塞", "路易", "爱德华", "君士坦丁", "鲍德温" };
            bool east = r.ArchStyle == CK3InstitutionSystem.ArchEastAsia || r.ArchStyle == CK3InstitutionSystem.ArchJapanese;
            string[] pool = east ? eastNames : westNames;
            string prefix = !string.IsNullOrEmpty(r.DynastyName) && east ? r.DynastyName.Substring(0, 1) : string.Empty;
            return prefix + pool[(Year + r.Id) % pool.Length];
        }

        private static void AddChronicle(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return;
            Chronicle.Insert(0, string.Format("[{0}.{1}] {2}", Year, Month, msg));
            if (Chronicle.Count > 14) Chronicle.RemoveAt(Chronicle.Count - 1);
        }

        private static void ShowToast(string msg)
        {
            if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(msg, 2.8f);
        }
    }
}
