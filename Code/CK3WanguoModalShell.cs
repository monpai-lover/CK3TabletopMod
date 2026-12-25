using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CK3TabletopMod
{
    /// <summary>
    /// Fullscreen centered 「金碧輿圖」 native UGUI Modal Shell replacing all legacy narrow green-stone ScrollWindows.
    /// Houses 5 spacious dual-column modules:
    ///   0 = 萬國百科 / 一國一 Wiki (Home / Nation Wiki [ewPage 2-col] / 760x320 Stats Chart / World Annals / Great Houses + Replay)
    ///   1 = 体制 · 法理 · 头衔 · 宗藩拓扑
    ///   2 = 君主外交与和约（含双国 120x80 高清旗、和约价码、岁币质子、天牢俘虏）
    ///   3 = 内政 · 朝廷 · 起义（含国旗定制、3槽诏令、科举朝会、3档治安、城邑动荡表）
    ///   4 = 天下大势（外交危机 / 联盟集团联统瓜分 / 8大世界奇观 / 丝路商道）
    /// Strictly C# 7.3 (net48), zero Unicode Emoji, zero per-frame allocations, never auto-assumes control on inspection!
    /// </summary>
    public class CK3WanguoModalShell : MonoBehaviour
    {
        public static CK3WanguoModalShell Instance { get; private set; }

        public const int ModWiki = 0;
        public const int ModGovernance = 1;
        public const int ModDiplomacy = 2;
        public const int ModInternal = 3;
        public const int ModGrandStrategy = 4;
        public const int ModScenarios = 5;

        private const int WikiSubHome = 0;
        private const int WikiSubNation = 1;
        private const int WikiSubStats = 2;
        private const int WikiSubAnnals = 3;
        private const int WikiSubHouses = 4;

        private const int GovSubReform = 0;
        private const int GovSubDeJure = 1;
        private const int GovSubTitles = 2;
        private const int GovSubTopology = 3;

        private struct NavSnapshot
        {
            public int Module;
            public int SubTab;
            public long RealmId;
            public long TargetId;
            public int TitleTier;
            public int TitleIdx;
            public long HouseId;
        }

        private Canvas _canvas;
        private CanvasScaler _scaler;
        private GameObject _rootBackdrop;
        private RectTransform _windowRect;
        private GameObject _headerFlagGo;
        private Image _headerFlagImg;
        private GameObject _headerTierGo;
        private Image _headerTierBg;
        private Text _headerTierTxt;
        private Text _headerTitle;
        private Text _headerSubtitle;
        private readonly Button[] _moduleBtns = new Button[6];
        private RectTransform _subTabRow;
        private RectTransform _bodyHost;
        private Button _backBtn;

        private bool _isOpen;
        private int _module = ModWiki;
        private int _subTab;
        private long _focusRealmId = -1L;
        private long _targetRealmId = -1L;
        private int _titleTier = CK3InstitutionSystem.TierKingdom;
        private int _titleIdx = -1;

        // Wiki Home filters & state
        private string _wikiSearch = string.Empty;
        private int _wikiStatusFilter; // 0=All, 1=Alive, 2=Fallen
        private int _wikiCircleFilter = -1; // -1=All, else ArchStyle
        private int _wikiMapMode = CK3NationWikiSystem.MapModeCurrent; // 0=Current, 1=Peak, 2=Districts
        private int _wikiInlineMetric = CK3HistoryBookSystem.MetricPop;

        // Chart & Annals state
        private int _chartMetric = CK3HistoryBookSystem.MetricPop;
        private long _chartHighlightId = -1L;
        private int _annalsFilter; // 0=All, 1=War, 2=RiseFall, 3=Imperial, 4=Treaty, 5=Current

        // Dynasty / House Encyclopedia state (#231)
        private long _focusHouseId = -1L;
        private int _houseDetailTab;        // 0=Family Tree (Default), 1=Living Members, 2=Monarchs & Ancestors
        private int _houseStyleFilter = -1; // -1=All, 0..7
        private int _houseStatusFilter;     // 0=All, 1=Alive, 2=Royal, 3=Extinct
        private int _houseSortMode;         // 0=Renown, 1=FoundedYear, 2=MemberCount
        private string _houseSearchQuery = string.Empty;

        // Diplomacy peace options
        private bool _peaceDisarm10y;
        private bool _peaceReparations;

        // History stack for ‹ 返回上页
        private readonly List<NavSnapshot> _backStack = new List<NavSnapshot>(16);
        private int _lastScreenH;
        private ScrollRect _wikiLeftScroll;
        private readonly List<ScrollRect> _activeScrolls = new List<ScrollRect>(4);
        private readonly Dictionary<string, RectTransform> _wikiAnchors = new Dictionary<string, RectTransform>(16);

        public static bool IsOpen
        {
            get { return Instance != null && Instance._isOpen && Instance._rootBackdrop != null && Instance._rootBackdrop.activeSelf; }
        }

        public static bool IsPointerOverUI()
        {
            return IsOpen;
        }

        private static CK3WanguoModalShell EnsureInstance()
        {
            if (Instance != null) return Instance;
            GameObject go = new GameObject("CK3WanguoModalShell");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<CK3WanguoModalShell>();
            return Instance;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            BuildShellCanvas();
            SetVisible(false);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            if (!_isOpen) return;

            if (Screen.height != _lastScreenH && _scaler != null)
            {
                _lastScreenH = Screen.height;
                ApplyResponsiveScale();
            }

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                Close();
            }
        }

        // =====================================================================
        // Public Static Open/Close APIs (exact #203 contract)
        // =====================================================================

        public static void Close()
        {
            if (Instance == null) return;
            Instance._isOpen = false;
            Instance.SetVisible(false);
        }

        public static void OpenWikiHome()
        {
            CK3WanguoModalShell s = EnsureInstance();
            s.NavigateTo(ModWiki, WikiSubHome, s._focusRealmId, -1L, -1, -1, pushHistory: s._isOpen);
        }

        public static void OpenNationWiki(long realmId)
        {
            CK3WanguoModalShell s = EnsureInstance();
            long rid = realmId > 0L ? realmId : ResolveFallbackRealmId();
            s.NavigateTo(ModWiki, WikiSubNation, rid, -1L, -1, -1, pushHistory: s._isOpen);
        }

        public static void OpenHistoryStats(long focusRealmId = -1L)
        {
            CK3WanguoModalShell s = EnsureInstance();
            long rid = focusRealmId > 0L ? focusRealmId : (s._focusRealmId > 0L ? s._focusRealmId : ResolveFallbackRealmId());
            s._chartHighlightId = rid;
            s.NavigateTo(ModWiki, WikiSubStats, rid, -1L, -1, -1, pushHistory: s._isOpen);
        }

        public static void OpenGlobalAnnals()
        {
            CK3WanguoModalShell s = EnsureInstance();
            s.NavigateTo(ModWiki, WikiSubAnnals, s._focusRealmId, -1L, -1, -1, pushHistory: s._isOpen);
        }

        public static void OpenDynasties(long focusRealmId = -1L)
        {
            CK3WanguoModalShell s = EnsureInstance();
            long rid = focusRealmId > 0L ? focusRealmId : s._focusRealmId;
            long hid = focusRealmId > 0L ? CK3DynastySystem.FindHouseIdForRealm(focusRealmId) : -1L;
            s.NavigateTo(ModWiki, WikiSubHouses, rid, -1L, -1, -1, pushHistory: s._isOpen, houseId: hid);
        }

        public static void OpenHouseWiki(long houseId)
        {
            CK3WanguoModalShell s = EnsureInstance();
            s.NavigateTo(ModWiki, WikiSubHouses, s._focusRealmId, -1L, -1, -1, pushHistory: s._isOpen, houseId: houseId);
        }

        public static void OpenGovernance(Kingdom k, City c = null)
        {
            Close();
            CK3GovernanceNativeWindow.Open(k, c);
        }

        public static void OpenDeJureTitle(int tier, int idx, Kingdom actingKingdom = null)
        {
            Close();
            CK3DeJureNativeWindow.Open(tier, idx, actingKingdom);
        }

        public static void OpenTitleManager(Kingdom k)
        {
            Close();
            CK3TitleManagerNativeWindow.Open(k);
        }

        public static void OpenTopology(Kingdom centerK)
        {
            Close();
            CK3TopologyNativeWindow.Open(centerK);
        }

        public static void OpenDiplomacy(Kingdom source, Kingdom target = null)
        {
            Close();
            if (target != null && target.isAlive() && target != source)
                CK3DiplomacyNativeWindow.Open(source, target);
            else
                CK3DiplomacyNativeWindow.OpenForKingdomWindow(source);
        }

        public static void OpenInternalAffairs(Kingdom k)
        {
            Close();
            CK3InternalAffairsNativeWindow.Open(k);
        }

        public static void OpenGrandStrategy(Kingdom focus = null, int initialTab = 0)
        {
            Close();
            CK3GrandStrategyNativeWindow.Open(focus, initialTab);
        }

        // =====================================================================
        // Navigation & Shell Construction
        // =====================================================================

        private void NavigateTo(int mod, int sub, long realmId, long targetId, int titleTier, int titleIdx, bool pushHistory, long houseId = -2L)
        {
            if (pushHistory && _isOpen)
            {
                _backStack.Add(new NavSnapshot
                {
                    Module = _module,
                    SubTab = _subTab,
                    RealmId = _focusRealmId,
                    TargetId = _targetRealmId,
                    TitleTier = _titleTier,
                    TitleIdx = _titleIdx,
                    HouseId = _focusHouseId
                });
                if (_backStack.Count > 24) _backStack.RemoveAt(0);
            }
            else if (!_isOpen)
            {
                _backStack.Clear();
            }

            _module = mod;
            _subTab = sub;
            if (realmId > 0L) _focusRealmId = realmId;
            if (targetId > 0L) _targetRealmId = targetId;
            if (titleTier >= 0) _titleTier = titleTier;
            if (titleIdx >= 0) _titleIdx = titleIdx;
            if (houseId != -2L) _focusHouseId = houseId;

            _isOpen = true;
            SetVisible(true);
            ApplyResponsiveScale();
            RebuildModal(resetScroll: true);
        }

        private void GoBack()
        {
            if (_backStack.Count == 0) return;
            NavSnapshot prev = _backStack[_backStack.Count - 1];
            _backStack.RemoveAt(_backStack.Count - 1);
            _module = prev.Module;
            _subTab = prev.SubTab;
            _focusRealmId = prev.RealmId;
            _targetRealmId = prev.TargetId;
            _titleTier = prev.TitleTier;
            _titleIdx = prev.TitleIdx;
            _focusHouseId = prev.HouseId;
            RebuildModal(resetScroll: true);
        }

        private void SetVisible(bool visible)
        {
            if (_rootBackdrop != null) _rootBackdrop.SetActive(visible);
        }

        private void BuildShellCanvas()
        {
            CK3WanguoTheme.EnsureTextures();

            GameObject cvGo = new GameObject("CK3ModalCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            cvGo.transform.SetParent(transform, false);
            _canvas = cvGo.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 25;
            _canvas.referencePixelsPerUnit = 1f;

            _scaler = cvGo.GetComponent<CanvasScaler>();
            _scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            _scaler.referencePixelsPerUnit = 1f;

            // Fullscreen ModalRoot container (NO Button on parent -> zero click bubbling from ModalWindow!)
            _rootBackdrop = new GameObject("ModalRoot", typeof(RectTransform));
            _rootBackdrop.transform.SetParent(cvGo.transform, false);
            RectTransform bdRt = _rootBackdrop.GetComponent<RectTransform>();
            bdRt.anchorMin = Vector2.zero;
            bdRt.anchorMax = Vector2.one;
            bdRt.offsetMin = Vector2.zero;
            bdRt.offsetMax = Vector2.zero;

            // Sibling 0: ScrimButton (warm dark mahogany veil; click outside codex closes cleanly)
            GameObject scrimGo = new GameObject("ScrimButton", typeof(RectTransform), typeof(Image), typeof(Button));
            scrimGo.transform.SetParent(_rootBackdrop.transform, false);
            RectTransform scRt = scrimGo.GetComponent<RectTransform>();
            scRt.anchorMin = Vector2.zero;
            scRt.anchorMax = Vector2.one;
            scRt.offsetMin = Vector2.zero;
            scRt.offsetMax = Vector2.zero;
            Image scImg = scrimGo.GetComponent<Image>();
            scImg.sprite = CK3WanguoTheme.SpriteWhite;
            scImg.color = new Color(0.06f, 0.035f, 0.02f, 0.72f);
            scImg.raycastTarget = true;
            Button scBtn = scrimGo.GetComponent<Button>();
            scBtn.targetGraphic = scImg;
            scBtn.transition = Selectable.Transition.None;
            scBtn.onClick.AddListener(Close);

            // Sibling 1: Centered Antique Bound Codex Frame (1188x756 — leather cover + brass corners + layered page edges!)
            GameObject winGo = new GameObject("ModalWindow", typeof(RectTransform), typeof(Image), typeof(Outline), typeof(VerticalLayoutGroup));
            winGo.transform.SetParent(_rootBackdrop.transform, false);
            _windowRect = winGo.GetComponent<RectTransform>();
            _windowRect.anchorMin = new Vector2(0.5f, 0.5f);
            _windowRect.anchorMax = new Vector2(0.5f, 0.5f);
            _windowRect.pivot = new Vector2(0.5f, 0.5f);
            _windowRect.sizeDelta = new Vector2(1188f, 756f);

            Image winBg = winGo.GetComponent<Image>();
            winBg.sprite = CK3WanguoTheme.SpriteBookCover;
            winBg.type = Image.Type.Sliced;
            winBg.color = Color.white;
            winBg.raycastTarget = true;

            // Inner parchment backing sheet inside the leather cover rim (inset 14px)
            GameObject paperGo = new GameObject("BookPaperSheet", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            paperGo.transform.SetParent(winGo.transform, false);
            RectTransform pRt = paperGo.GetComponent<RectTransform>();
            pRt.anchorMin = Vector2.zero;
            pRt.anchorMax = Vector2.one;
            pRt.offsetMin = new Vector2(14f, 14f);
            pRt.offsetMax = new Vector2(-14f, -14f);
            Image pImg = paperGo.GetComponent<Image>();
            pImg.sprite = CK3WanguoTheme.SpriteWhite;
            pImg.color = CK3WanguoTheme.ColBookPaper;
            pImg.raycastTarget = false;
            paperGo.GetComponent<LayoutElement>().ignoreLayout = true;

            // Subtle aged xuan-paper / parchment fiber grain overlay
            GameObject grainGo = new GameObject("BookPaperGrain", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            grainGo.transform.SetParent(winGo.transform, false);
            RectTransform gRt = grainGo.GetComponent<RectTransform>();
            gRt.anchorMin = Vector2.zero;
            gRt.anchorMax = Vector2.one;
            gRt.offsetMin = new Vector2(14f, 14f);
            gRt.offsetMax = new Vector2(-14f, -14f);
            Image gImg = grainGo.GetComponent<Image>();
            gImg.sprite = CK3WanguoTheme.SpriteBookPaperGrain;
            gImg.type = Image.Type.Tiled;
            gImg.color = new Color(1f, 1f, 1f, 0.34f);
            gImg.raycastTarget = false;
            grainGo.GetComponent<LayoutElement>().ignoreLayout = true;

            // Left & Right 12px layered book page-edge stacks inside the leather cover
            GameObject stackLGo = new GameObject("BookPageStackL", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            stackLGo.transform.SetParent(winGo.transform, false);
            RectTransform slRt = stackLGo.GetComponent<RectTransform>();
            slRt.anchorMin = new Vector2(0f, 0f);
            slRt.anchorMax = new Vector2(0f, 1f);
            slRt.offsetMin = new Vector2(14f, 14f);
            slRt.offsetMax = new Vector2(26f, -14f);
            Image slImg = stackLGo.GetComponent<Image>();
            slImg.sprite = CK3WanguoTheme.SpriteBookPageStackL;
            slImg.color = Color.white;
            slImg.raycastTarget = false;
            stackLGo.GetComponent<LayoutElement>().ignoreLayout = true;

            GameObject stackRGo = new GameObject("BookPageStackR", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            stackRGo.transform.SetParent(winGo.transform, false);
            RectTransform srRt = stackRGo.GetComponent<RectTransform>();
            srRt.anchorMin = new Vector2(1f, 0f);
            srRt.anchorMax = new Vector2(1f, 1f);
            srRt.offsetMin = new Vector2(-26f, 14f);
            srRt.offsetMax = new Vector2(-14f, -14f);
            Image srImg = stackRGo.GetComponent<Image>();
            srImg.sprite = CK3WanguoTheme.SpriteBookPageStackR;
            srImg.color = Color.white;
            srImg.raycastTarget = false;
            stackRGo.GetComponent<LayoutElement>().ignoreLayout = true;

            Outline outline = winGo.GetComponent<Outline>();
            outline.effectColor = new Color(0.11f, 0.06f, 0.03f, 0.90f);
            outline.effectDistance = new Vector2(2f, -2f);

            VerticalLayoutGroup winVlg = winGo.GetComponent<VerticalLayoutGroup>();
            winVlg.padding = new RectOffset(26, 26, 14, 14);
            winVlg.spacing = 0f;
            winVlg.childAlignment = TextAnchor.UpperLeft;
            winVlg.childControlWidth = true;
            winVlg.childControlHeight = true;
            winVlg.childForceExpandWidth = true;
            winVlg.childForceExpandHeight = false;

            // Book Header Bar (书眉 — 54px warm parchment band with crimson woodblock seal + focus flag + title + close seal)
            GameObject hdrGo = new GameObject("Header", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            hdrGo.transform.SetParent(winGo.transform, false);
            Image hdrBg = hdrGo.GetComponent<Image>();
            hdrBg.sprite = CK3WanguoTheme.SpriteWhite;
            hdrBg.color = CK3WanguoTheme.ColBookPaperWarm;
            LayoutElement hdrLe = hdrGo.GetComponent<LayoutElement>();
            hdrLe.minHeight = 54f;
            hdrLe.preferredHeight = 54f;
            hdrLe.flexibleHeight = 0f;
            HorizontalLayoutGroup hdrHlg = hdrGo.GetComponent<HorizontalLayoutGroup>();
            hdrHlg.padding = new RectOffset(12, 12, 6, 6);
            hdrHlg.spacing = 8f;
            hdrHlg.childAlignment = TextAnchor.MiddleLeft;
            hdrHlg.childControlWidth = true;
            hdrHlg.childControlHeight = true;
            hdrHlg.childForceExpandWidth = false;
            hdrHlg.childForceExpandHeight = false;

            // Leftmost Crimson Woodblock Seal 「史館」
            CK3WanguoTheme.CreateBookSealBadge(hdrGo.transform, "史館", CK3WanguoTheme.ColBookSealBg, CK3WanguoTheme.ColBookSealInk, 12);

            _backBtn = CreateBtn(hdrGo.transform, "‹ 翻回上页", 84f, 30f, false, false, GoBack);

            // Persistent Focus Realm HD Flag (48x32 antique-framed)
            _headerFlagGo = new GameObject("HdrFlag", typeof(RectTransform), typeof(Image), typeof(Outline), typeof(LayoutElement));
            _headerFlagGo.transform.SetParent(hdrGo.transform, false);
            _headerFlagImg = _headerFlagGo.GetComponent<Image>();
            _headerFlagImg.sprite = CK3WanguoTheme.SpriteWhite;
            _headerFlagImg.color = Color.white;
            _headerFlagImg.preserveAspect = true;
            _headerFlagImg.raycastTarget = false;
            Outline hfOl = _headerFlagGo.GetComponent<Outline>();
            hfOl.effectColor = CK3WanguoTheme.ColBookLineStrong;
            hfOl.effectDistance = new Vector2(1f, -1f);
            LayoutElement hfLe = _headerFlagGo.GetComponent<LayoutElement>();
            hfLe.minWidth = 48f; hfLe.preferredWidth = 48f;
            hfLe.minHeight = 32f; hfLe.preferredHeight = 32f;
            hfLe.flexibleWidth = 0f; hfLe.flexibleHeight = 0f;

            // Persistent Tier Badge next to Flag
            _headerTierGo = new GameObject("HdrTierBadge", typeof(RectTransform), typeof(Image), typeof(Outline), typeof(LayoutElement));
            _headerTierGo.transform.SetParent(hdrGo.transform, false);
            _headerTierBg = _headerTierGo.GetComponent<Image>();
            _headerTierBg.sprite = CK3WanguoTheme.SpriteWhite;
            _headerTierBg.color = CK3WanguoTheme.ColBookPaperLight;
            _headerTierBg.raycastTarget = false;
            Outline htOl = _headerTierGo.GetComponent<Outline>();
            htOl.effectColor = CK3WanguoTheme.ColBookLineStrong;
            htOl.effectDistance = new Vector2(1f, -1f);
            LayoutElement htLe = _headerTierGo.GetComponent<LayoutElement>();
            htLe.minWidth = 46f; htLe.preferredWidth = 46f;
            htLe.minHeight = 22f; htLe.preferredHeight = 22f;
            htLe.flexibleWidth = 0f; htLe.flexibleHeight = 0f;
            _headerTierTxt = CreateText(_headerTierGo.transform, "王国", 11, CK3WanguoTheme.ColBookRubric, TextAnchor.MiddleCenter, bold: true);
            RectTransform htRt = _headerTierTxt.GetComponent<RectTransform>();
            htRt.anchorMin = Vector2.zero; htRt.anchorMax = Vector2.one;
            htRt.offsetMin = new Vector2(3f, 1f); htRt.offsetMax = new Vector2(-3f, -1f);

            // Title + Live Telemetry Sub-line column (pine-soot ink on parchment)
            RectTransform titleCol = CreateVCol(hdrGo.transform, 1f, flexW: 1f);
            _headerTitle = CreateText(titleCol, "萬國史館 · 帝國通鑑", 18, CK3WanguoTheme.ColBookInk, TextAnchor.MiddleLeft, useDisplayFont: true, bold: true);
            _headerSubtitle = CreateText(titleCol, string.Empty, 11, CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleLeft);

            // Close seal button (合卷 ×)
            CreateBtn(hdrGo.transform, "合卷 ×", 64f, 30f, false, true, Close);

            CK3WanguoTheme.CreateBookRule(winGo.transform);

            // Bookmark Sub-tab bar (38px)
            GameObject subGo = new GameObject("SubTabBar", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            subGo.transform.SetParent(winGo.transform, false);
            Image subBg = subGo.GetComponent<Image>();
            subBg.sprite = CK3WanguoTheme.SpriteWhite;
            subBg.color = CK3WanguoTheme.ColBookPaperAlt;
            LayoutElement subLe = subGo.GetComponent<LayoutElement>();
            subLe.minHeight = 38f;
            subLe.preferredHeight = 38f;
            subLe.flexibleHeight = 0f;
            HorizontalLayoutGroup subHlg = subGo.GetComponent<HorizontalLayoutGroup>();
            subHlg.padding = new RectOffset(12, 12, 4, 4);
            subHlg.spacing = 6f;
            subHlg.childAlignment = TextAnchor.MiddleLeft;
            subHlg.childControlWidth = true;
            subHlg.childControlHeight = true;
            subHlg.childForceExpandWidth = false;
            subHlg.childForceExpandHeight = false;
            _subTabRow = subGo.GetComponent<RectTransform>();

            CK3WanguoTheme.CreateBookRule(winGo.transform);

            // Body Host (fills remaining height; hosts single parchment folio or Left Page | 26px Center Spine | Right Page spread)
            GameObject bodyGo = new GameObject("BodyHost", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            bodyGo.transform.SetParent(winGo.transform, false);
            HorizontalLayoutGroup bHlg = bodyGo.GetComponent<HorizontalLayoutGroup>();
            bHlg.padding = new RectOffset(8, 8, 8, 10);
            bHlg.spacing = 4f;
            bHlg.childControlWidth = true;
            bHlg.childControlHeight = true;
            bHlg.childForceExpandWidth = false;
            bHlg.childForceExpandHeight = true;
            LayoutElement bLe = bodyGo.GetComponent<LayoutElement>();
            bLe.flexibleHeight = 1f;
            bLe.flexibleWidth = 1f;
            _bodyHost = bodyGo.GetComponent<RectTransform>();

            // Decorative crimson silk bookmark ribbon hanging from top cover rim (non-blocking, clear of buttons)
            GameObject ribbonGo = new GameObject("BookBookmarkRibbon", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            ribbonGo.transform.SetParent(winGo.transform, false);
            RectTransform ribRt = ribbonGo.GetComponent<RectTransform>();
            ribRt.anchorMin = new Vector2(1f, 1f);
            ribRt.anchorMax = new Vector2(1f, 1f);
            ribRt.pivot = new Vector2(1f, 1f);
            ribRt.anchoredPosition = new Vector2(-108f, -10f);
            ribRt.sizeDelta = new Vector2(24f, 52f);
            Image ribImg = ribbonGo.GetComponent<Image>();
            ribImg.sprite = CK3WanguoTheme.SpriteBookBookmarkRibbon;
            ribImg.color = Color.white;
            ribImg.raycastTarget = false;
            ribbonGo.GetComponent<LayoutElement>().ignoreLayout = true;

            ApplyResponsiveScale();
        }

        private void ApplyResponsiveScale()
        {
            if (_scaler == null || _windowRect == null) return;
            float sc = Mathf.Clamp(Screen.height / 1080f, 0.80f, 1.35f);
            _scaler.scaleFactor = sc;
            float maxW = Mathf.Max(820f, (Screen.width / sc) - 48f);
            float maxH = Mathf.Max(540f, (Screen.height / sc) - 48f);
            _windowRect.sizeDelta = new Vector2(Mathf.Min(1188f, maxW), Mathf.Min(756f, maxH));
        }

        private void RebuildModal(bool resetScroll = false)
        {
            if (_bodyHost == null || _subTabRow == null) return;
            CK3WanguoTheme.EnsureTextures();

            List<float> savedScrollY = null;
            if (!resetScroll && _activeScrolls.Count > 0)
            {
                savedScrollY = new List<float>(_activeScrolls.Count);
                for (int i = 0; i < _activeScrolls.Count; i++)
                {
                    ScrollRect sr = _activeScrolls[i];
                    float sy = (sr != null && sr.content != null) ? sr.content.anchoredPosition.y : 0f;
                    savedScrollY.Add(sy);
                }
            }

            ClearChildren(_subTabRow);
            ClearChildren(_bodyHost);
            _wikiAnchors.Clear();
            _activeScrolls.Clear();
            _wikiLeftScroll = null;

            if (_backBtn != null) _backBtn.gameObject.SetActive(_backStack.Count > 0);

            // Dedicated Nation Historical Wiki Modal (all Governance/Diplomacy/Internal/GrandStrategy stay in WorldBox native ScrollWindows)
            _module = ModWiki;
            BuildWikiModule();

            UpdateHeaderFocusStrip();

            // 2-pass layout rebuild so wrapped Text inside flex-width HRow cards settles to exact height!
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(_windowRect);
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(_windowRect);
            for (int i = 0; i < _activeScrolls.Count; i++)
            {
                ScrollRect sr = _activeScrolls[i];
                if (sr == null || sr.content == null) continue;
                sr.StopMovement();
                if (!resetScroll && savedScrollY != null && i < savedScrollY.Count)
                {
                    float contentH = sr.content.rect.height;
                    float viewH = sr.viewport != null ? sr.viewport.rect.height : 0f;
                    float maxY = Math.Max(0f, contentH - viewH);
                    float clampedY = Mathf.Clamp(savedScrollY[i], 0f, maxY);
                    sr.content.anchoredPosition = new Vector2(0f, clampedY);
                }
                else
                {
                    sr.content.anchoredPosition = Vector2.zero;
                    sr.verticalNormalizedPosition = 1f;
                }
            }
        }

        // =====================================================================
        // MODULE 0: 萬國百科 / 一國一 Wiki (Home / Nation Wiki / Stats / Annals / Houses)
        // =====================================================================

        private void BuildWikiModule()
        {
            _headerTitle.text = "萬國史館 · 帝國通鑑大典";

            CreateSubTab(_subTabRow, "百科首卷", _subTab == WikiSubHome, () => { _subTab = WikiSubHome; RebuildModal(resetScroll: true); });
            CreateSubTab(_subTabRow, "國史本紀", _subTab == WikiSubNation, () =>
            {
                if (_focusRealmId <= 0L) _focusRealmId = ResolveFallbackRealmId();
                _subTab = WikiSubNation;
                RebuildModal(resetScroll: true);
            });
            CreateSubTab(_subTabRow, "國勢圖表", _subTab == WikiSubStats, () => { _subTab = WikiSubStats; RebuildModal(resetScroll: true); });
            CreateSubTab(_subTabRow, "編年大事", _subTab == WikiSubAnnals, () => { _subTab = WikiSubAnnals; RebuildModal(resetScroll: true); });
            CreateSubTab(_subTabRow, "世家宗譜", _subTab == WikiSubHouses, () => { _focusHouseId = -1L; _subTab = WikiSubHouses; RebuildModal(resetScroll: true); });

            CreateFlexSpacer(_subTabRow);

            CreateBtn(_subTabRow, "◆ 地图选国", 92f, 28f, false, false, () =>
            {
                Close();
                CK3MapPickerSystem.BeginPickKingdom("点选地图上的王国以查阅专属 Wiki",
                    (picked) => { if (picked != null) OpenNationWiki(picked.id); },
                    () => OpenWikiHome());
            });
            CreateBtn(_subTabRow, "▸ 疆域回放", 98f, 28f, true, false, () =>
            {
                string msg;
                bool ok = CK3MapReplaySystem.StartReplay(CK3MapReplaySystem.LayerPolitical, out msg);
                ShowToast(msg);
                if (ok) Close();
            });

            switch (_subTab)
            {
                case WikiSubHome:
                    BuildWikiHomeBody();
                    break;
                case WikiSubNation:
                    BuildNationWikiBody();
                    break;
                case WikiSubStats:
                    BuildWikiStatsBody();
                    break;
                case WikiSubAnnals:
                    BuildWikiAnnalsBody();
                    break;
                case WikiSubHouses:
                default:
                    BuildWikiHousesBody();
                    break;
            }
        }

        private void BuildWikiHomeBody()
        {
            WikiHomeSummary home = CK3NationWikiSystem.BuildWikiHomeSummary();
            RectTransform col = CreateScrollColumn(_bodyHost, 1f, 0f, 10f);

            // 1) Top Overview Cards (3 KPI cards, compact fixed height 72px)
            RectTransform kpiRow = CreateHRow(col, 10f);
            LayoutElement kpiLe = kpiRow.GetComponent<LayoutElement>();
            kpiLe.minHeight = 72f;
            kpiLe.preferredHeight = 72f;
            kpiLe.flexibleHeight = 0f;
            CreateKpiCard(kpiRow, "当前纪年", string.Format("第 {0} 年", home.CurrentYear), home.EraNameZh ?? "列国并立", CK3WanguoTheme.ColBookRubric);
            CreateKpiCard(kpiRow, "古今诸国", string.Format("存续 {0} · 古国 {1}", home.AliveRealmCount, home.FallenRealmCount), "一国一典 · 活国与亡国全录", CK3WanguoTheme.ColBookAzureInk);
            CreateKpiCard(kpiRow, "天下总民数", home.TotalWorldPop.ToString("N0"), "点击世界地图或国旗墙直达专属 Wiki", CK3WanguoTheme.ColBookJadeInk);

            // 2) 《萬國沙盤》「重要年代与世界历史地图」（交互世界版图 + 年代滑条 + 悬停高亮跳国 + 全图动态回放）
            List<WikiHistoryEpochEntry> epochs = CK3NationWikiSystem.GetWorldHistoryEpochs();
            int curEpochIdx = Math.Max(0, epochs.Count - 1);
            RectTransform histSec = CreateSectionPanel(col, "■ 重要年代与世界历史舆图（悬停高亮国家 · 左键直达 Wiki）");
            RectTransform histTop = CreateHRow(histSec, 6f);
            Text epochLabel = CreateText(histTop, epochs.Count > 0
                ? string.Format("当前版图：{0}  {1}", epochs[curEpochIdx].LabelZh, epochs[curEpochIdx].Headline)
                : string.Format("当前版图：第 {0} 年", home.CurrentYear),
                12, CK3WanguoTheme.ColBookInk, TextAnchor.MiddleLeft, bold: true);
            epochLabel.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            Button hmZoomIn = CreateBtn(histTop, "+", 24f, 22f, false, false, null);
            Button hmZoomOut = CreateBtn(histTop, "-", 24f, 22f, false, false, null);
            Button hmFull = CreateBtn(histTop, "全图", 44f, 22f, false, false, null);
            CreateBtn(histTop, "▸ 全图动态回放", 112f, 24f, true, false, () =>
            {
                string msg;
                bool ok = CK3MapReplaySystem.StartReplay(CK3MapReplaySystem.LayerPolitical, out msg);
                ShowToast(msg);
                if (ok) Close();
            });

            InteractiveWikiMapBundle worldBundle = CK3NationWikiSystem.GetOrBuildWorldHistoryMap(epochs.Count > 0 ? epochs[curEpochIdx].FrameIndex : -1);
            WikiInteractiveMapView histMapView = null;
            if (worldBundle != null && worldBundle.FullWorldSprite != null)
            {
                GameObject hvpGo = new GameObject("WikiHomeWorldMap", typeof(RectTransform), typeof(Image), typeof(Outline), typeof(RectMask2D), typeof(LayoutElement), typeof(WikiInteractiveMapView));
                hvpGo.transform.SetParent(histSec, false);
                Image hvpBg = hvpGo.GetComponent<Image>();
                hvpBg.sprite = CK3WanguoTheme.SpriteWhite;
                hvpBg.color = new Color(184f / 255f, 205f / 255f, 208f / 255f, 1f);
                hvpBg.raycastTarget = true;
                Outline hvpOl = hvpGo.GetComponent<Outline>();
                hvpOl.effectColor = CK3WanguoTheme.ColBookLineStrong;
                hvpOl.effectDistance = new Vector2(1.2f, -1.2f);
                LayoutElement hvpLe = hvpGo.GetComponent<LayoutElement>();
                hvpLe.minHeight = 252f;
                hvpLe.preferredHeight = 252f;
                hvpLe.flexibleWidth = 1f;
                hvpLe.flexibleHeight = 0f;

                histMapView = hvpGo.GetComponent<WikiInteractiveMapView>();
                histMapView.Initialize(worldBundle, _windowRect, (clickedRid) =>
                {
                    if (clickedRid > 0L) OpenNationWiki(clickedRid);
                });
                WikiInteractiveMapView capHmv = histMapView;
                hmZoomIn.onClick.AddListener(() => capHmv.ZoomBy(1.30f));
                hmZoomOut.onClick.AddListener(() => capHmv.ZoomBy(1f / 1.30f));
                hmFull.onClick.AddListener(() => capHmv.ShowFullWorld());
            }

            if (epochs.Count > 1 && histMapView != null)
            {
                // Epoch milestone quick buttons + smooth year slider (zero RebuildModal, <1ms in-place swap!)
                RectTransform epRow = CreateHRow(histSec, 5f);
                List<Button> epBtns = new List<Button>(6);
                List<int> epBtnIndices = new List<int>(6);
                int pickCnt = Math.Min(6, epochs.Count);
                for (int p = 0; p < pickCnt; p++)
                {
                    int ei = pickCnt <= 1 ? 0 : (int)Math.Round(p * (epochs.Count - 1) / (double)(pickCnt - 1));
                    if (epBtnIndices.Contains(ei)) continue;
                    epBtnIndices.Add(ei);
                    epBtns.Add(null);
                }

                Slider yrSlider = CreateCompactSlider(epRow, 0, epochs.Count - 1, curEpochIdx);
                Action<int, bool> selectEpoch = (idx, syncSlider) =>
                {
                    idx = Mathf.Clamp(idx, 0, epochs.Count - 1);
                    WikiHistoryEpochEntry ep = epochs[idx];
                    InteractiveWikiMapBundle nb = CK3NationWikiSystem.GetOrBuildWorldHistoryMap(ep.FrameIndex);
                    if (nb != null) histMapView.SwitchBundle(nb, preserveView: true);
                    epochLabel.text = string.Format("当前版图：{0}  {1}", ep.LabelZh, ep.Headline);
                    for (int bi = 0; bi < epBtns.Count; bi++)
                        if (epBtns[bi] != null) SetBtnActiveStyle(epBtns[bi], epBtnIndices[bi] == idx);
                    if (syncSlider && yrSlider != null && Mathf.RoundToInt(yrSlider.value) != idx)
                        yrSlider.SetValueWithoutNotify(idx);
                };

                for (int bi = 0; bi < epBtnIndices.Count; bi++)
                {
                    int capIdx = epBtnIndices[bi];
                    WikiHistoryEpochEntry ep = epochs[capIdx];
                    epBtns[bi] = CreateBtn(epRow, ep.LabelZh, 0f, 22f, capIdx == curEpochIdx, false, () => selectEpoch(capIdx, true), flexW: 0.45f);
                }
                if (yrSlider != null)
                {
                    yrSlider.onValueChanged.AddListener((val) => selectEpoch(Mathf.RoundToInt(val), false));
                }
            }

            // 3) 《萬國沙盤》世界之最（6 项事实条，2×3 紧凑网格，每项带高清旗直达 Wiki）
            if (home.WorldRecords != null && home.WorldRecords.Count > 0)
            {
                RectTransform recBox = CreateSectionPanel(col, "■ 世界之最（点击直达该国 Wiki）");
                int lim = Math.Min(6, home.WorldRecords.Count);
                for (int rIdx = 0; rIdx < lim; rIdx += 3)
                {
                    RectTransform recRow = CreateHRow(recBox, 6f);
                    LayoutElement recLe = recRow.GetComponent<LayoutElement>();
                    recLe.minHeight = 56f;
                    recLe.preferredHeight = 56f;
                    recLe.flexibleHeight = 0f;
                    for (int k = 0; k < 3; k++)
                    {
                        if (rIdx + k >= lim) { CreateFlexSpacer(recRow); continue; }
                        WikiHomeRecordEntry r = home.WorldRecords[rIdx + k];
                        if (r == null) { CreateFlexSpacer(recRow); continue; }
                        long tid = r.TargetRealmId;
                        RectTransform card = CreateClickableCard(recRow, CK3WanguoTheme.ColBookPaperCard, () =>
                        {
                            if (tid > 0L) OpenNationWiki(tid);
                        }, flexW: 1f);
                        LayoutElement cle = card.GetComponent<LayoutElement>();
                        cle.minHeight = 54f;
                        cle.preferredHeight = 54f;
                        cle.flexibleHeight = 0f;
                        RectTransform recInner = CreateHRow(card, 6f);
                        Sprite recFlag = tid > 0L ? GetRealmFlagSprite(tid) : null;
                        if (recFlag != null) CreateFramedFlag(recInner, recFlag, 30f, 20f);
                        RectTransform recTxtCol = CreateVCol(recInner, 1f, flexW: 1f);
                        CreateText(recTxtCol, r.LabelZh ?? string.Empty, 10, CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleLeft);
                        CreateText(recTxtCol, r.ValueZh ?? string.Empty, 12, CK3WanguoTheme.ColBookRubric, TextAnchor.MiddleLeft, bold: true);
                    }
                }
            }

            // 4) Real-Time Zero-Rebuild Search & Filter Bar (searches BOTH Countries & Dynasty Houses!)
            RectTransform filterBox = CreateSectionPanel(col, "■ 检索与筛选（实时检索国家与世家 · 零重置不失焦）");
            RectTransform searchRow = CreateHRow(filterBox, 8f);
            InputField searchField = CreateSearchInput(searchRow, _wikiSearch, "输入国名、氏族世家、始祖或文明圈即时检索...", null);
            Button btnAll = CreateBtn(searchRow, "全部", 56f, 28f, _wikiStatusFilter == 0, false, null);
            Button btnAlive = CreateBtn(searchRow, "存续", 56f, 28f, _wikiStatusFilter == 1, false, null);
            Button btnFallen = CreateBtn(searchRow, "已亡", 56f, 28f, _wikiStatusFilter == 2, false, null);

            RectTransform circRow = CreateHRow(filterBox, 5f);
            int[] circles = { -1, CK3InstitutionSystem.ArchEastAsia, CK3InstitutionSystem.ArchWestern, CK3InstitutionSystem.ArchByzantine, CK3InstitutionSystem.ArchMENA, CK3InstitutionSystem.ArchJapanese, CK3InstitutionSystem.ArchSteppe, CK3InstitutionSystem.ArchSEAsia, CK3InstitutionSystem.ArchIndian };
            Button[] circBtns = new Button[circles.Length];
            for (int i = 0; i < circles.Length; i++)
            {
                int arch = circles[i];
                circBtns[i] = CreateBtn(circRow, arch < 0 ? "全部文明" : CK3NationWikiSystem.CivCircleLabel(arch), arch < 0 ? 74f : 76f, 24f, _wikiCircleFilter == arch, false, null);
            }

            // Dynamic matched Dynasty Houses strip (shown when searching on Wiki Home, clicking opens House Wiki!)
            CK3DynastySystem.EnsureLoaded();
            List<DynastyHouseRecord> allHousesForSearch = CK3DynastySystem.GetAllHouses(-1, 0, 0, null);
            RectTransform houseMatchHost = CreateInnerCard(filterBox, CK3WanguoTheme.ColBookPaperCard);
            Text houseMatchLbl = CreateText(houseMatchHost, "■ 匹配世家词条（点击直达家族 Wiki）：", 11, CK3WanguoTheme.ColBookRubric, TextAnchor.MiddleLeft, bold: true);
            RectTransform houseMatchRow = CreateHRow(houseMatchHost, 6f);
            houseMatchHost.gameObject.SetActive(false);

            RectTransform wallBox = CreateSectionPanel(col, "■ 诸国国旗百科墙（点击任意卡进入专属 Wiki）");
            Text wallHdrTxt = wallBox.GetComponentInChildren<Text>();
            Text emptyHint = CreateText(wallBox, "未检索到符合条件的国家记录。", 13, CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleLeft);
            emptyHint.gameObject.SetActive(false);

            // Build 3-column GridLayoutGroup host so in-place SetActive(matched) reflows cleanly with 0 Destroy / 0 RebuildModal!
            GameObject gridGo = new GameObject("FlagWallGrid", typeof(RectTransform), typeof(GridLayoutGroup), typeof(LayoutElement));
            gridGo.transform.SetParent(wallBox, false);
            GridLayoutGroup grid = gridGo.GetComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(342f, 66f);
            grid.spacing = new Vector2(8f, 8f);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 3;
            grid.childAlignment = TextAnchor.UpperLeft;
            LayoutElement gLe = gridGo.GetComponent<LayoutElement>();
            gLe.flexibleWidth = 1f;
            gLe.flexibleHeight = 0f;

            List<WikiDirectoryItem> allDir = home.Directory ?? new List<WikiDirectoryItem>(0);
            List<GameObject> wallCards = new List<GameObject>(allDir.Count);
            for (int i = 0; i < allDir.Count; i++)
            {
                WikiDirectoryItem it = allDir[i];
                if (it == null) { wallCards.Add(null); continue; }
                RectTransform cRt = BuildWikiFlagWallCard(gridGo.transform, it);
                wallCards.Add(cRt.gameObject);
            }

            Action applyFilterInPlace = () =>
            {
                string q = (_wikiSearch ?? string.Empty).Trim();
                int shown = 0;
                for (int i = 0; i < allDir.Count; i++)
                {
                    WikiDirectoryItem item = allDir[i];
                    GameObject cardGo = wallCards[i];
                    if (item == null || cardGo == null) continue;
                    bool ok = true;
                    if (_wikiStatusFilter == 1 && !item.IsAlive) ok = false;
                    else if (_wikiStatusFilter == 2 && item.IsAlive) ok = false;
                    if (ok && _wikiCircleFilter >= 0 && item.ArchStyle != _wikiCircleFilter) ok = false;
                    if (ok && q.Length > 0 &&
                        (item.Name == null || item.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) &&
                        (item.DynastyName == null || item.DynastyName.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) &&
                        (item.CivCircleZh == null || item.CivCircleZh.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0))
                        ok = false;
                    if (cardGo.activeSelf != ok) cardGo.SetActive(ok);
                    if (ok) shown++;
                }

                // Refresh matching [世家] chips when query is non-empty
                ClearChildren(houseMatchRow);
                int hMatched = 0;
                if (q.Length > 0 && allHousesForSearch != null)
                {
                    for (int i = 0; i < allHousesForSearch.Count && hMatched < 5; i++)
                    {
                        DynastyHouseRecord hr = allHousesForSearch[i];
                        if (hr == null) continue;
                        bool hm = (hr.Name != null && hr.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                                  (hr.Surname != null && hr.Surname.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                                  (hr.FounderName != null && hr.FounderName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                                  (hr.CurrentRealmName != null && hr.CurrentRealmName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
                        if (!hm) continue;
                        long capHid = hr.HouseId;
                        string lbl = string.Format("[世家] {0} · {1}", hr.Name, CK3DynastySystem.GetNamingStyleLabelZh(hr.NamingStyle));
                        CreateBtn(houseMatchRow, lbl, 0f, 24f, hr.IsRoyal, false, () => OpenHouseWiki(capHid), flexW: 1f);
                        hMatched++;
                    }
                }
                houseMatchHost.gameObject.SetActive(hMatched > 0);
                if (hMatched > 0) houseMatchLbl.text = string.Format("■ 匹配世家词条（{0} 项 · 点击直达家族 Wiki）：", hMatched);

                if (wallHdrTxt != null) wallHdrTxt.text = string.Format("■ 诸国国旗百科墙（匹配 {0} 国 · 点击任意卡进入专属 Wiki）", shown);
                emptyHint.gameObject.SetActive(shown == 0 && hMatched == 0);
                SetBtnActiveStyle(btnAll, _wikiStatusFilter == 0);
                SetBtnActiveStyle(btnAlive, _wikiStatusFilter == 1);
                SetBtnActiveStyle(btnFallen, _wikiStatusFilter == 2);
                for (int i = 0; i < circles.Length; i++) SetBtnActiveStyle(circBtns[i], _wikiCircleFilter == circles[i]);
                LayoutRebuilder.ForceRebuildLayoutImmediate(filterBox);
                LayoutRebuilder.ForceRebuildLayoutImmediate(wallBox);
            };

            if (searchField != null)
            {
                searchField.onValueChanged.AddListener((val) => { _wikiSearch = val ?? string.Empty; applyFilterInPlace(); });
            }
            btnAll.onClick.AddListener(() => { _wikiStatusFilter = 0; applyFilterInPlace(); });
            btnAlive.onClick.AddListener(() => { _wikiStatusFilter = 1; applyFilterInPlace(); });
            btnFallen.onClick.AddListener(() => { _wikiStatusFilter = 2; applyFilterInPlace(); });
            for (int i = 0; i < circles.Length; i++)
            {
                int capArch = circles[i];
                circBtns[i].onClick.AddListener(() => { _wikiCircleFilter = capArch; applyFilterInPlace(); });
            }
            applyFilterInPlace();
        }

        private RectTransform BuildWikiFlagWallCard(Transform parent, WikiDirectoryItem item)
        {
            long rid = item.RealmId;
            Kingdom live = GetLiveKingdom(rid);
            Sprite flagSp = live != null
                ? CK3NationalFlagSystem.GetFlagSprite(live)
                : CK3NationalFlagSystem.GetFlagSpriteForRecord(rid, item.Name, item.ColorHex, item.ArchStyle, item.Tier);

            RectTransform card = CreateClickableCard(parent, CK3WanguoTheme.ColBookPaperCard, () => OpenNationWiki(rid), flexW: 1f);
            LayoutElement cLe = card.GetComponent<LayoutElement>();
            cLe.minHeight = 66f;
            cLe.preferredHeight = 66f;
            cLe.flexibleHeight = 0f;
            RectTransform h = CreateHRow(card, 8f);
            CreateFramedFlag(h, flagSp, 72f, 48f);

            RectTransform info = CreateVCol(h, 2f, flexW: 1f);
            string badge = item.IsAlive ? "<color=#1E6040>[存续]</color>" : string.Format("<color=#982A1E>[灭于{0}年]</color>", item.FallenYear);
            CreateText(info, string.Format("{0}  {1}", item.Name ?? "无名国", badge), 14, CK3WanguoTheme.ColBookInk, TextAnchor.MiddleLeft, useDisplayFont: true, bold: true);
            CreateText(info, string.Format("{0} · {1} · {2}", item.TierLabelZh, item.GovLabelZh, item.CivCircleZh), 11, CK3WanguoTheme.ColBookInkBody, TextAnchor.MiddleLeft);
            CreateText(info, string.Format("立国第{0}年 · 峰{1}城 · {2}人", item.FoundedYear, item.PeakCities, item.IsAlive ? item.CurrentPop : item.PeakPop), 11, CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleLeft);
            return card;
        }

        /// <summary>
        /// Museum-Grade 《萬國沙盤》 ewPage Two-Column Nation History Wiki!
        /// Left ~64%: Breadcrumb + Quick-Switch Bar, 26px Calligraphy Title + Status Badge, Airy 1.32f Prose Lead,
        ///   2-Col Numbered TOC Box, Proportional Colored Phase Ribbon + Periods + 560x180 Metric-Switchable Chart,
        ///   Structured War Table, 7-Col Monarch Reigns Table, 6 Accented Encyclopedia Volumes, Annals, See Also &amp; Series Footer.
        /// Right 360px Gold-Framed Infobox (ewbox): Gold Title Strip, 174x116 HD Flag + 90x90 Crest with Captions,
        ///   [极盛疆域]/[现今疆域] + 332x196 Territory &amp; World Locator Map + Legend, Zebra Facts, Brass Sub-Headers, Explicit Actions.
        /// </summary>
        private void BuildNationWikiBody()
        {
            long rid = _focusRealmId > 0L ? _focusRealmId : ResolveFallbackRealmId();
            NationWikiData w = CK3NationWikiSystem.BuildNationWiki(rid);
            if (w == null)
            {
                RectTransform emptyCol = CreateScrollColumn(_bodyHost, 1f, 0f, 10f);
                CreateText(emptyCol, "暂无可展示的国家百科条目，请先在地图上生成文明或选择已记录国家。", 14, CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleCenter);
                return;
            }
            _focusRealmId = w.RealmId;
            Kingdom live = GetLiveKingdom(w.RealmId);

            // LEFT PAGE (~64% flex, open-codex narrative folio)
            ScrollRect leftSr;
            RectTransform left = CreateScrollColumnWithRef(_bodyHost, 1f, 0f, 11f, out leftSr);
            _wikiLeftScroll = leftSr;

            // Top Breadcrumb & Quick-Switch Strip
            RectTransform crumbRow = CreateHRow(left, 6f);
            CreateBtn(crumbRow, "‹ 百科首卷", 82f, 24f, false, false, () => { _subTab = WikiSubHome; RebuildModal(resetScroll: true); });
            if (_backStack.Count > 0) CreateBtn(crumbRow, "‹ 翻回上页", 82f, 24f, false, false, GoBack);
            List<FallenRealmRecord> quickList = CK3KingdomArchive.GetAllNotableRealms();
            int qShown = 0;
            for (int i = 0; i < quickList.Count && qShown < 5; i++)
            {
                FallenRealmRecord qr = quickList[i];
                if (qr == null || qr.Id == w.RealmId) continue;
                long qid = qr.Id;
                CreateBtn(crumbRow, qr.Name ?? "国", 0f, 24f, false, false, () => OpenNationWiki(qid), flexW: 1f);
                qShown++;
            }

            // Wiki Big Title Block (pine-soot ink calligraphy + cinnabar/jade seal)
            RectTransform titleRow = CreateHRow(left, 10f);
            CreateText(titleRow, w.Name ?? "无名古国", 26, CK3WanguoTheme.ColBookInk, TextAnchor.MiddleLeft, useDisplayFont: true, bold: true);
            CreateStatusBadge(titleRow, w.IsAlive ? "存续中" : "已覆灭", w.IsAlive ? CK3WanguoTheme.ColBookJadeInk : CK3WanguoTheme.ColBookRubric);
            CreateFlexSpacer(titleRow);
            CreateText(titleRow, w.CivCircleZh ?? "列国", 12, CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleRight);

            string spanStr = w.IsAlive
                ? string.Format("第 {0} 年 — 今（存续 {1} 载）", w.FoundedYear, w.LifespanYears)
                : string.Format("第 {0} 年 — 第 {1} 年（享国 {2} 载）", w.FoundedYear, w.FallenYear, w.LifespanYears);
            CreateText(left, string.Format("出自萬國史館 · {0}國史 · {1}{2}",
                w.CivCircleZh ?? "列国", spanStr, string.IsNullOrEmpty(w.SubtitleZh) ? string.Empty : (" · " + w.SubtitleZh)),
                12, CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleLeft);
            CK3WanguoTheme.CreateBookRule(left);

            // Airy Multi-Paragraph Historical Lead (dark ink on xuan paper)
            if (w.LeadParagraphs != null)
            {
                for (int i = 0; i < w.LeadParagraphs.Count; i++)
                {
                    if (!string.IsNullOrEmpty(w.LeadParagraphs[i]))
                        CreateProseText(left, w.LeadParagraphs[i], 13, CK3WanguoTheme.ColBookInkBody);
                }
            }

            // 2-Column Numbered 「目錄」 Wiki TOC Box with Left Cinnabar Rubric Bar
            RectTransform tocOuter = CreateAccentedCard(left, CK3WanguoTheme.ColBookPaperCard, CK3WanguoTheme.ColBookRubric);
            CreateText(tocOuter, "目 錄（点击章节速跳）", 13, CK3WanguoTheme.ColBookRubric, TextAnchor.MiddleLeft, useDisplayFont: true, bold: true);
            string[,] tocPairs =
            {
                { "1. 历史分期与国运走势", "sec_periods", "2. 重大战争与战史", "sec_wars" },
                { "3. 历代君主世系全表", "sec_rulers", "4. 疆域与城邑区划", "sec_territory" },
                { "5. 政治体制与朝廷法度", "sec_politics", "6. 外交格局与宗藩关系", "sec_diplo" },
                { "7. 军事武备与当世名将", "sec_military", "8. 人口经济与商贸丝路", "sec_econ" },
                { "9. 文化宗教与世界奇观", "sec_culture", "10. 本国大事编年", "sec_annals" },
                { "11. 法理头衔与参见条目", "sec_seealso", "", "" }
            };
            for (int r = 0; r < tocPairs.GetLength(0); r++)
            {
                RectTransform tr = CreateHRow(tocOuter, 6f);
                CreateTocBtn(tr, tocPairs[r, 0], tocPairs[r, 1]);
                if (!string.IsNullOrEmpty(tocPairs[r, 2])) CreateTocBtn(tr, tocPairs[r, 2], tocPairs[r, 3]);
                else CreateFlexSpacer(tr);
            }

            // 1. 历史分期与国势走势（彩色分期彩带 + 叙事卡 + 560x180 指标可切换本国走势图）
            RectTransform pSec = CreateAnchoredSection(left, "sec_periods", "一、历史分期与国运走势");
            if (w.Periods != null && w.Periods.Count > 0)
            {
                BuildPhaseRibbonBar(pSec, w.Periods);
                for (int i = 0; i < w.Periods.Count; i++)
                {
                    WikiPeriodEntry pe = w.Periods[i];
                    if (pe == null) continue;
                    RectTransform pc = CreateAccentedCard(pSec, CK3WanguoTheme.ColBookPaperCard, PhaseRibbonColor(i));
                    CreateText(pc, string.Format("◆ {0}（第{1}—{2}年）  <color=#614E37>{3}</color>",
                        pe.PhaseTitle, pe.StartYear, pe.EndYear, pe.Subtitle ?? string.Empty), 13, CK3WanguoTheme.ColBookInk, TextAnchor.MiddleLeft, bold: true);
                    CreateProseText(pc, pe.BodyZh ?? string.Empty, 12, CK3WanguoTheme.ColBookInkBody);
                }
            }

            // Inline Metric-Switchable Trend Chart (560x180 Antique Paper Chart — Zero-Rebuild <1ms In-Place Swap!)
            RectTransform chHdr = CreateHRow(pSec, 5f);
            CreateText(chHdr, "本国国势走势：", 12, CK3WanguoTheme.ColBookRubric, TextAnchor.MiddleLeft, bold: true);
            int[] inlineMetrics = { CK3HistoryBookSystem.MetricCities, CK3HistoryBookSystem.MetricPop, CK3HistoryBookSystem.MetricWarriors, CK3HistoryBookSystem.MetricMandate, CK3HistoryBookSystem.MetricGold };
            Button[] inlineBtns = new Button[inlineMetrics.Length];
            for (int i = 0; i < inlineMetrics.Length; i++)
            {
                int im = inlineMetrics[i];
                inlineBtns[i] = CreateBtn(chHdr, CK3HistoryBookSystem.MetricLabel(im), 66f, 22f, _wikiInlineMetric == im, false, null);
            }
            CreateFlexSpacer(chHdr);
            Sprite nationChart = CK3HistoryBookSystem.RenderSingleRealmChartSprite(w.RealmId, _wikiInlineMetric, 560, 180, paperBookStyle: true);
            Image inlineChartImg = nationChart != null ? CreateChartImage(pSec, nationChart, 184f) : null;
            long chartRid = w.RealmId;
            for (int i = 0; i < inlineMetrics.Length; i++)
            {
                int capM = inlineMetrics[i];
                inlineBtns[i].onClick.AddListener(() =>
                {
                    _wikiInlineMetric = capM;
                    if (inlineChartImg != null)
                    {
                        Sprite nextSp = CK3HistoryBookSystem.RenderSingleRealmChartSprite(chartRid, capM, 560, 180, paperBookStyle: true);
                        if (nextSp != null) inlineChartImg.sprite = nextSp;
                    }
                    for (int j = 0; j < inlineBtns.Length; j++) SetBtnActiveStyle(inlineBtns[j], inlineMetrics[j] == capM);
                });
            }

            // 2. 重大战争与战史（带清晰表头 + 彩色胜负徽标 + 点敌国直跳 Wiki）
            RectTransform wSec = CreateAnchoredSection(left, "sec_wars", string.Format("二、重大战争与战史（共 {0} 战 · {1} 胜 {2} 负 · 总阵亡 {3}）", w.WarsTotal, w.WarsWon, w.WarsLost, w.TotalCasualties));
            if (w.Wars == null || w.Wars.Count == 0)
            {
                CreateText(wSec, "史册暂未录得大规模交战档案。", 12, CK3WanguoTheme.ColBookInkDim, TextAnchor.MiddleLeft);
            }
            else
            {
                RectTransform wh = CreateTableRow(wSec, 0, CK3WanguoTheme.ColBookPaperDeep);
                CreateFixedCell(wh, "纪年", 76f, CK3WanguoTheme.ColBookInk, TextAnchor.MiddleLeft, true);
                CreateFlexCell(wh, "战役与缘由", CK3WanguoTheme.ColBookInk, TextAnchor.MiddleLeft, true);
                CreateFixedCell(wh, "结局", 54f, CK3WanguoTheme.ColBookInk, TextAnchor.MiddleCenter, true);
                CreateFixedCell(wh, "伤亡", 66f, CK3WanguoTheme.ColBookInk, TextAnchor.MiddleCenter, true);
                CreateFixedCell(wh, "交战对手", 96f, CK3WanguoTheme.ColBookInk, TextAnchor.MiddleRight, true);

                int wLim = Math.Min(w.Wars.Count, 16);
                for (int i = 0; i < wLim; i++)
                {
                    WarArchiveRecord wr = w.Wars[i];
                    if (wr == null) continue;
                    bool weAtk = wr.AttackerId == w.RealmId;
                    long foeId = weAtk ? wr.DefenderId : wr.AttackerId;
                    string foeName = weAtk ? wr.DefenderName : wr.AttackerName;
                    bool won = wr.WinnerSide != 0 && (weAtk ? wr.WinnerSide > 0 : wr.WinnerSide < 0);
                    string resLbl = wr.WinnerSide == 0 ? "白和" : (won ? "大胜" : "战败");
                    Color resCol = wr.WinnerSide == 0 ? CK3WanguoTheme.ColBookGoldInk : (won ? CK3WanguoTheme.ColBookJadeInk : CK3WanguoTheme.ColBookRubric);

                    RectTransform wrRow = CreateTableRow(wSec, i);
                    CreateFixedCell(wrRow, string.Format("{0}-{1}", wr.StartYear, wr.EndYear > 0 ? wr.EndYear : Date.getCurrentYear()), 76f, CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleLeft, false);
                    CreateFlexCell(wrRow, string.Format("{0}  <color=#614E37>{1}</color>", wr.WarName ?? "战事", wr.TermsSummaryZh ?? wr.ReasonZh ?? string.Empty), CK3WanguoTheme.ColBookInkBody, TextAnchor.MiddleLeft, false);
                    CreateFixedCell(wrRow, resLbl, 54f, resCol, TextAnchor.MiddleCenter, true);
                    CreateFixedCell(wrRow, string.Format("{0}/{1}", wr.AttackerDeaths, wr.DefenderDeaths), 66f, CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleCenter, false);
                    if (foeId > 0L)
                    {
                        long capFoe = foeId;
                        Sprite foeFlag = GetRealmFlagSprite(foeId);
                        if (foeFlag != null) CreateFramedFlag(wrRow, foeFlag, 20f, 14f);
                        CreateBtn(wrRow, "▸ " + (foeName ?? "敌国"), 90f, 22f, false, false, () => OpenNationWiki(capFoe));
                    }
                    else
                    {
                        CreateFixedCell(wrRow, foeName ?? "-", 96f, CK3WanguoTheme.ColBookInkDim, TextAnchor.MiddleRight, false);
                    }
                }
            }

            // 3. 历代君主世系全表（7 列斑马纹表）
            RectTransform rSec = CreateAnchoredSection(left, "sec_rulers", string.Format("三、历代君主世系全表（共 {0} 任）", w.Rulers != null ? w.Rulers.Count : 0));
            if (w.Rulers == null || w.Rulers.Count == 0)
            {
                CreateText(rSec, "暂未录得历代君主世系。", 12, CK3WanguoTheme.ColBookInkDim, TextAnchor.MiddleLeft);
            }
            else
            {
                RectTransform rh = CreateTableRow(rSec, 0, CK3WanguoTheme.ColBookPaperDeep);
                CreateFixedCell(rh, "像", 32f, CK3WanguoTheme.ColBookInk, TextAnchor.MiddleCenter, true);
                CreateFixedCell(rh, "#", 26f, CK3WanguoTheme.ColBookInk, TextAnchor.MiddleCenter, true);
                CreateFlexCell(rh, "君主名号", CK3WanguoTheme.ColBookInk, TextAnchor.MiddleLeft, true);
                CreateFixedCell(rh, "氏族", 78f, CK3WanguoTheme.ColBookInk, TextAnchor.MiddleLeft, true);
                CreateFixedCell(rh, "在位纪年", 84f, CK3WanguoTheme.ColBookInk, TextAnchor.MiddleCenter, true);
                CreateFixedCell(rh, "年数", 42f, CK3WanguoTheme.ColBookInk, TextAnchor.MiddleCenter, true);
                CreateFixedCell(rh, "斩敌", 44f, CK3WanguoTheme.ColBookInk, TextAnchor.MiddleCenter, true);
                CreateFixedCell(rh, "结局", 50f, CK3WanguoTheme.ColBookInk, TextAnchor.MiddleRight, true);

                int curY = Date.getCurrentYear();
                for (int i = 0; i < Math.Min(w.Rulers.Count, 24); i++)
                {
                    RulerReignRecord rr = w.Rulers[i];
                    if (rr == null) continue;
                    int endY = rr.EndYear > 0 ? rr.EndYear : curY;
                    int yrs = Math.Max(1, endY - rr.StartYear);
                    RectTransform row = CreateTableRow(rSec, i);
                    Actor liveRuler = rr.ActorId > 0L ? CK3DynastySystem.TryFindLiveActor(rr.ActorId) : null;
                    DynastyMemberRecord mRec = rr.ActorId > 0L ? CK3DynastySystem.GetMemberRecord(rr.ActorId) : null;
                    CreateActorPortraitBox(row, liveRuler, mRec, rr.ActorId, 30f, clickableInspect: true);
                    CreateFixedCell(row, (i + 1).ToString(), 26f, CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleCenter, false);
                    CreateFlexCell(row, rr.RulerName ?? "君主", rr.EndYear == 0 ? CK3WanguoTheme.ColBookRubric : CK3WanguoTheme.ColBookInk, TextAnchor.MiddleLeft, rr.EndYear == 0);
                    string clanDisp = string.IsNullOrEmpty(rr.ClanName) ? "-" : (rr.ClanName.EndsWith("氏", StringComparison.Ordinal) ? rr.ClanName : (rr.ClanName + "氏"));
                    CreateFixedCell(row, clanDisp, 78f, CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleLeft, false);
                    CreateFixedCell(row, rr.EndYear > 0 ? string.Format("{0}-{1}", rr.StartYear, rr.EndYear) : string.Format("{0}-今", rr.StartYear), 84f, CK3WanguoTheme.ColBookInkBody, TextAnchor.MiddleCenter, false);
                    CreateFixedCell(row, yrs + "年", 42f, CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleCenter, false);
                    CreateFixedCell(row, rr.Kills.ToString(), 44f, rr.Kills > 0 ? CK3WanguoTheme.ColBookGoldInk : CK3WanguoTheme.ColBookInkDim, TextAnchor.MiddleCenter, false);
                    CreateFixedCell(row, rr.EndYear == 0 ? "在位" : "驾崩", 50f, rr.EndYear == 0 ? CK3WanguoTheme.ColBookJadeInk : CK3WanguoTheme.ColBookInkDim, TextAnchor.MiddleRight, false);
                }
            }

            // 4-9. 国情百科六大卷（每卷配古铜左饰线 + 百科正文 + 交互组件）
            RectTransform tSec = CreateAnchoredSection(left, "sec_territory", "四、疆域与城邑区划");
            RectTransform tCard = CreateAccentedCard(tSec, CK3WanguoTheme.ColBookPaperCard, CK3WanguoTheme.ColBookLineStrong);
            CreateProseText(tCard, w.TerritoryProseZh ?? string.Empty, 12, CK3WanguoTheme.ColBookInkBody);
            if (w.TopCities != null && w.TopCities.Count > 0)
            {
                for (int i = 0; i < Math.Min(w.TopCities.Count, 8); i++)
                {
                    WikiCityEntry ce = w.TopCities[i];
                    if (ce == null) continue;
                    RectTransform cr = CreateTableRow(tSec, i);
                    CreateFlexCell(cr, string.Format("{0}{1}  <color=#614E37>人口 {2} · 动荡 {3}%</color>",
                        ce.IsCapital ? "★ [都] " : string.Empty, ce.Name, ce.Pop, ce.Unrest),
                        ce.IsCapital ? CK3WanguoTheme.ColBookRubric : CK3WanguoTheme.ColBookInk, TextAnchor.MiddleLeft, ce.IsCapital);
                    float cx = ce.WorldX, cy = ce.WorldY;
                    CreateBtn(cr, "定位", 52f, 22f, false, false, () => { FocusCameraAt(cx, cy); Close(); });
                }
            }

            RectTransform polSec = CreateAnchoredSection(left, "sec_politics", "五、政治体制与朝廷法度");
            RectTransform polCard = CreateAccentedCard(polSec, CK3WanguoTheme.ColBookPaperCard, CK3WanguoTheme.ColBookLineStrong);
            CreateProseText(polCard, w.PoliticsProseZh ?? string.Empty, 12, CK3WanguoTheme.ColBookInkBody);
            if (w.ActiveDecreesZh != null && w.ActiveDecreesZh.Count > 0)
            {
                RectTransform dr = CreateHRow(polSec, 6f);
                for (int i = 0; i < w.ActiveDecreesZh.Count; i++)
                    CreateStatusBadge(dr, "诏令 · " + w.ActiveDecreesZh[i], CK3WanguoTheme.ColBookGoldInk);
                CreateFlexSpacer(dr);
            }

            RectTransform dipSec = CreateAnchoredSection(left, "sec_diplo", "六、外交格局与宗藩关系");
            RectTransform dipCard = CreateAccentedCard(dipSec, CK3WanguoTheme.ColBookPaperCard, CK3WanguoTheme.ColBookLineStrong);
            CreateProseText(dipCard, w.DiplomacyProseZh ?? string.Empty, 12, CK3WanguoTheme.ColBookInkBody);
            BuildWikiLinkChipStrip(dipSec, w.DiplomacyLinks);

            RectTransform milSec = CreateAnchoredSection(left, "sec_military", "七、军事武备与当世名将");
            RectTransform milCard = CreateAccentedCard(milSec, CK3WanguoTheme.ColBookPaperCard, CK3WanguoTheme.ColBookLineStrong);
            CreateProseText(milCard, w.MilitaryProseZh ?? string.Empty, 12, CK3WanguoTheme.ColBookInkBody);
            if (w.NotableGenerals != null && w.NotableGenerals.Count > 0)
            {
                // 2-Column General Medal Cards
                int gLim = Math.Min(w.NotableGenerals.Count, 8);
                for (int i = 0; i < gLim; i += 2)
                {
                    RectTransform gRow = CreateHRow(milSec, 8f);
                    BuildGeneralMedalCard(gRow, w.NotableGenerals[i]);
                    if (i + 1 < gLim) BuildGeneralMedalCard(gRow, w.NotableGenerals[i + 1]);
                    else CreateFlexSpacer(gRow);
                }
            }

            RectTransform ecSec = CreateAnchoredSection(left, "sec_econ", "八、人口经济与商贸丝路");
            RectTransform ecCard = CreateAccentedCard(ecSec, CK3WanguoTheme.ColBookPaperCard, CK3WanguoTheme.ColBookLineStrong);
            CreateProseText(ecCard, w.PopEconProseZh ?? string.Empty, 12, CK3WanguoTheme.ColBookInkBody);
            if (w.SilkRoadNodesZh != null && w.SilkRoadNodesZh.Count > 0)
            {
                RectTransform sr = CreateHRow(ecSec, 6f);
                for (int i = 0; i < Math.Min(w.SilkRoadNodesZh.Count, 4); i++)
                    CreateStatusBadge(sr, "丝路 · " + w.SilkRoadNodesZh[i], CK3WanguoTheme.ColBookJadeInk);
                CreateFlexSpacer(sr);
            }

            RectTransform culSec = CreateAnchoredSection(left, "sec_culture", "九、民族、文化宗教与世界奇观");
            RectTransform culBadges = CreateHRow(culSec, 6f);
            if (!string.IsNullOrEmpty(w.EthnicityName)) CreateStatusBadge(culBadges, "主体民族 · " + w.EthnicityName, CK3WanguoTheme.ColBookGoldInk);
            if (!string.IsNullOrEmpty(w.CultureCircleZh)) CreateStatusBadge(culBadges, w.CultureCircleZh, CK3WanguoTheme.ColBookAzureInk);
            if (!string.IsNullOrEmpty(w.CultureName)) CreateStatusBadge(culBadges, "文化 · " + w.CultureName, CK3WanguoTheme.ColBookJadeInk);
            if (!string.IsNullOrEmpty(w.ReligionName)) CreateStatusBadge(culBadges, "宗教 · " + w.ReligionName, CK3WanguoTheme.ColBookInkMuted);
            CreateFlexSpacer(culBadges);
            RectTransform culCard = CreateAccentedCard(culSec, CK3WanguoTheme.ColBookPaperCard, CK3WanguoTheme.ColBookLineStrong);
            CreateProseText(culCard, w.CultureReligionProseZh ?? string.Empty, 12, CK3WanguoTheme.ColBookInkBody);
            if (w.ControlledWondersZh != null && w.ControlledWondersZh.Count > 0)
            {
                RectTransform wr = CreateHRow(culSec, 6f);
                for (int i = 0; i < Math.Min(w.ControlledWondersZh.Count, 4); i++)
                    CreateStatusBadge(wr, "奇观 · " + w.ControlledWondersZh[i], CK3WanguoTheme.ColBookRubric);
                CreateFlexSpacer(wr);
            }

            // 10. 本国大事编年
            RectTransform anSec = CreateAnchoredSection(left, "sec_annals", "十、本国大事编年");
            if (w.Milestones == null || w.Milestones.Count == 0)
                CreateText(anSec, "暂未录得编年大事。", 12, CK3WanguoTheme.ColBookInkDim, TextAnchor.MiddleLeft);
            else
            {
                for (int i = 0; i < Math.Min(w.Milestones.Count, 24); i++)
                {
                    ChronicleMilestone m = w.Milestones[i];
                    if (m == null) continue;
                    RectTransform mr = CreateTableRow(anSec, i);
                    CreateFlexCell(mr, string.Format("<color=#8C2B1F>第{0}年</color> <color=#1E526E>[{1}]</color> {2}", m.Year, m.Kind, m.SummaryZh), CK3WanguoTheme.ColBookInkBody, TextAnchor.MiddleLeft, false);
                    if (m.RelatedRealmId > 0L && m.RelatedRealmId != w.RealmId)
                    {
                        long targetId = m.RelatedRealmId;
                        CreateBtn(mr, "▸ " + (string.IsNullOrEmpty(m.RelatedRealmName) ? "查阅" : m.RelatedRealmName), 88f, 22f, false, false, () => OpenNationWiki(targetId));
                    }
                }
            }

            // 11. 参见与关联条目（含本国宗室家族入口 + 高清迷你国旗芯片） + 《萬國沙盤》三栏承继条 (.ewsb) + 系列导航
            RectTransform seeSec = CreateAnchoredSection(left, "sec_seealso", "十一、法理头衔与参见条目");
            if (w.DynastyHouseId > 0L)
            {
                long capHouseId = w.DynastyHouseId;
                RectTransform dynLinkRow = CreateHRow(seeSec, 6f);
                CreateBtn(dynLinkRow, string.Format("◆ [本国宗室] {0} · 查阅家族百科 ▸", string.IsNullOrEmpty(w.DynastyName) ? "王室世家" : w.DynastyName),
                    0f, 26f, true, false, () => OpenHouseWiki(capHouseId), flexW: 1f);
            }
            if (w.HeldTitles != null && w.HeldTitles.Count > 0)
            {
                CreateText(seeSec, "持有法理头衔：", 11, CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleLeft);
                BuildWikiLinkChipStrip(seeSec, w.HeldTitles);
            }
            if (w.SeeAlsoLinks != null && w.SeeAlsoLinks.Count > 0)
            {
                CreateText(seeSec, "相关列国与文明圈参见（点击直达专属 Wiki）：", 11, CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleLeft);
                BuildWikiLinkChipStrip(seeSec, w.SeeAlsoLinks);
            }
            else
            {
                CreateText(seeSec, "暂无其他关联条目。", 12, CK3WanguoTheme.ColBookInkDim, TextAnchor.MiddleLeft);
            }

            // Classic 《萬國沙盤》 3-Column Succession Bar (.ewsb)
            WikiLinkEntry leftPeer = null, rightPeer = null;
            if (w.SeeAlsoLinks != null)
            {
                for (int i = 0; i < w.SeeAlsoLinks.Count; i++)
                {
                    WikiLinkEntry lk = w.SeeAlsoLinks[i];
                    if (lk == null || lk.TargetRealmId <= 0L || lk.TargetRealmId == w.RealmId) continue;
                    if (leftPeer == null && (lk.Tag == "宗主国" || lk.Tag == "同文明圈" || lk.Tag == "同盟")) leftPeer = lk;
                    else if (rightPeer == null && (lk.Tag == "宿敌/交战国" || lk.Tag == "封臣")) rightPeer = lk;
                }
                for (int i = 0; i < w.SeeAlsoLinks.Count; i++)
                {
                    WikiLinkEntry lk = w.SeeAlsoLinks[i];
                    if (lk == null || lk.TargetRealmId <= 0L || lk.TargetRealmId == w.RealmId) continue;
                    if (leftPeer == null && lk != rightPeer) leftPeer = lk;
                    else if (rightPeer == null && lk != leftPeer) rightPeer = lk;
                }
            }
            RectTransform ewsbCard = CreateInnerCard(left, CK3WanguoTheme.ColBookPaperWarm);
            RectTransform ewsbRow = CreateHRow(ewsbCard, 8f);
            if (leftPeer != null)
            {
                long lId = leftPeer.TargetRealmId;
                Sprite lf = GetRealmFlagSprite(lId);
                if (lf != null) CreateFramedFlag(ewsbRow, lf, 24f, 16f);
                CreateBtn(ewsbRow, string.Format("‹ {0}（{1}）", leftPeer.Label, leftPeer.Tag), 0f, 26f, false, false, () => OpenNationWiki(lId), flexW: 1f);
            }
            else
            {
                CreateText(ewsbRow, "‹ 源流初兴", 11, CK3WanguoTheme.ColBookInkDim, TextAnchor.MiddleLeft).gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            }

            RectTransform midCell = CreateVCol(ewsbRow, 1f, flexW: 1.15f);
            CreateText(midCell, w.Name ?? "本国", 13, CK3WanguoTheme.ColBookRubric, TextAnchor.MiddleCenter, useDisplayFont: true, bold: true);
            CreateText(midCell, string.Format("{0} · {1}", w.CivCircleZh ?? "列国",
                w.IsAlive ? string.Format("第{0}年—今", w.FoundedYear) : string.Format("第{0}—{1}年", w.FoundedYear, w.FallenYear)),
                10, CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleCenter);

            if (rightPeer != null)
            {
                long rId = rightPeer.TargetRealmId;
                CreateBtn(ewsbRow, string.Format("{0}（{1}） ›", rightPeer.Label, rightPeer.Tag), 0f, 26f, false, false, () => OpenNationWiki(rId), flexW: 1f);
                Sprite rf = GetRealmFlagSprite(rId);
                if (rf != null) CreateFramedFlag(ewsbRow, rf, 24f, 16f);
            }
            else
            {
                CreateText(ewsbRow, "薪火绵延 ›", 11, CK3WanguoTheme.ColBookInkDim, TextAnchor.MiddleRight).gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            }

            RectTransform footNav = CreateInnerCard(left, CK3WanguoTheme.ColBookPaperCard);
            RectTransform fnRow = CreateHRow(footNav, 6f);
            CreateText(fnRow, "萬國史館典籍：", 11, CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleLeft);
            CreateBtn(fnRow, "百科首卷", 74f, 22f, false, false, () => { _subTab = WikiSubHome; RebuildModal(resetScroll: true); });
            CreateBtn(fnRow, "國勢圖表", 74f, 22f, false, false, () => OpenHistoryStats(w.RealmId));
            CreateBtn(fnRow, "編年大事", 74f, 22f, false, false, () => OpenGlobalAnnals());
            CreateBtn(fnRow, "世家宗譜", 74f, 22f, false, false, () => OpenDynasties(w.RealmId));
            CreateFlexSpacer(fnRow);

            // Center Open-Book Spine Divider (26px stitched gutter + classical 魚尾)
            CreateBookSpineDivider(_bodyHost, "本\n紀");

            // =================================================================
            // RIGHT PAGE (356px Antique Paper Infobox `ewbox`)
            // =================================================================
            RectTransform right = CreateScrollColumn(_bodyHost, 0f, 356f, 8f, goldBorder: true);

            // Antique Centered Title Strip
            RectTransform infHdr = CreateInnerCard(right, CK3WanguoTheme.ColBookPaperDeep);
            CreateText(infHdr, w.Name ?? "无名古国", 20, CK3WanguoTheme.ColBookRubric, TextAnchor.MiddleCenter, useDisplayFont: true, bold: true);
            CreateText(infHdr, string.Format("{0} · {1} · {2}", w.TierLabelZh, w.GovLabelZh, w.IsAlive ? "存续中" : "已覆灭"), 11, CK3WanguoTheme.ColBookInkBody, TextAnchor.MiddleCenter);

            // Side-by-side 「国旗 + 国徽」 Showcase Box (174x116 Flag + 90x90 Crest + Captions!)
            Sprite hdFlag = live != null
                ? CK3NationalFlagSystem.GetFlagSprite(live)
                : CK3NationalFlagSystem.GetFlagSpriteForRecord(w.RealmId, w.Name, w.ColorHex, w.ArchStyle, w.Tier);
            RectTransform heraldBox = CreateInnerCard(right, CK3WanguoTheme.ColBookPaperCard);
            RectTransform heraldRow = CreateHRow(heraldBox, 12f);
            heraldRow.GetComponent<HorizontalLayoutGroup>().childAlignment = TextAnchor.MiddleCenter;

            RectTransform flCol = CreateVCol(heraldRow, 3f, flexW: 0f);
            flCol.GetComponent<LayoutElement>().minWidth = 176f;
            flCol.GetComponent<LayoutElement>().preferredWidth = 176f;
            CreateFlagImage(flCol, hdFlag, 174f, 116f);
            CreateText(flCol, "国 旗", 11, CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleCenter);

            if (live != null)
            {
                Sprite crestSp = CK3HeraldryBannerAssets.GetKingdomCrestSprite(live);
                if (crestSp != null)
                {
                    RectTransform crCol = CreateVCol(heraldRow, 3f, flexW: 0f);
                    crCol.GetComponent<LayoutElement>().minWidth = 94f;
                    crCol.GetComponent<LayoutElement>().preferredWidth = 94f;
                    CreateFlagImage(crCol, crestSp, 90f, 90f);
                    CreateText(crCol, "国 徽", 11, CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleCenter);
                }
                string flagDescZh = CK3NationalFlagSystem.GetFlagDescriptionZh(live);
                if (!string.IsNullOrEmpty(flagDescZh))
                {
                    CreateText(heraldBox, "旗制：" + flagDescZh, 10, CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleCenter);
                }
            }

            // 《萬國沙盤》历代国旗演变画廊 (flhist)
            List<FlagHistoryEntry> flagHistory = CK3NationalFlagSystem.GetFlagHistory(w.RealmId);
            if (flagHistory != null && flagHistory.Count > 0)
            {
                RectTransform flHistBox = CreateInnerCard(right, CK3WanguoTheme.ColBookPaperCard);
                CreateText(flHistBox, string.Format("■ 历代国旗演变（共 {0} 帧）", flagHistory.Count), 11, CK3WanguoTheme.ColBookRubric, TextAnchor.MiddleLeft, bold: true);
                int startIdx = Math.Max(0, flagHistory.Count - 6);
                int countShow = flagHistory.Count - startIdx;
                for (int r = 0; r < countShow; r += 3)
                {
                    RectTransform gRow = CreateHRow(flHistBox, 6f);
                    gRow.GetComponent<HorizontalLayoutGroup>().childAlignment = TextAnchor.UpperCenter;
                    for (int c = 0; c < 3; c++)
                    {
                        int fi = startIdx + r + c;
                        if (fi >= flagHistory.Count)
                        {
                            CreateFlexSpacer(gRow);
                            continue;
                        }
                        FlagHistoryEntry fe = flagHistory[fi];
                        if (fe == null) { CreateFlexSpacer(gRow); continue; }
                        RectTransform cell = CreateVCol(gRow, 2f, flexW: 1f);
                        cell.GetComponent<VerticalLayoutGroup>().childAlignment = TextAnchor.UpperCenter;
                        Sprite hSp = CK3NationalFlagSystem.GetFlagSpriteForHistoryEntry(w.RealmId, fe);
                        if (hSp != null) CreateFramedFlag(cell, hSp, 48f, 32f);
                        CreateText(cell, string.Format("第 {0} 年", fe.Year), 10, CK3WanguoTheme.ColBookInk, TextAnchor.MiddleCenter, bold: true);
                        CreateText(cell, string.IsNullOrEmpty(fe.ReasonZh) ? "国旗" : fe.ReasonZh, 9, CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleCenter);
                    }
                }
            }

            // Interactive Wiki Territory & World Locator Map Module (332x214 Antique Parchment Atlas)
            RectTransform mapBox = CreateInnerCard(right, CK3WanguoTheme.ColBookPaperCard);
            InteractiveWikiMapBundle mapBundle = CK3NationWikiSystem.GetOrBuildInteractiveMap(w.RealmId, _wikiMapMode);

            // Top Controls Row: [现今][极盛][区划] + [+][-][居中][全图]
            RectTransform mapCtrlRow = CreateHRow(mapBox, 3f);
            Button btnModeCur = CreateBtn(mapCtrlRow, "现今", 38f, 22f, _wikiMapMode == CK3NationWikiSystem.MapModeCurrent, false, null);
            Button btnModePeak = CreateBtn(mapCtrlRow, "极盛", 38f, 22f, _wikiMapMode == CK3NationWikiSystem.MapModePeak, false, null);
            Button btnModeDist = CreateBtn(mapCtrlRow, "区划", 38f, 22f, _wikiMapMode == CK3NationWikiSystem.MapModeDistricts, false, null);
            CreateFlexSpacer(mapCtrlRow);

            WikiInteractiveMapView mapView = null;
            Button btnZoomIn = CreateBtn(mapCtrlRow, "+", 22f, 22f, false, false, null);
            Button btnZoomOut = CreateBtn(mapCtrlRow, "-", 22f, 22f, false, false, null);
            Button btnCenter = CreateBtn(mapCtrlRow, "居中", 38f, 22f, false, false, null);
            Button btnWorld = CreateBtn(mapCtrlRow, "全图", 38f, 22f, false, false, null);

            if (mapBundle != null && mapBundle.FullWorldSprite != null)
            {
                GameObject vpGo = new GameObject("WikiInteractiveMapViewport", typeof(RectTransform), typeof(Image), typeof(Outline), typeof(RectMask2D), typeof(LayoutElement), typeof(WikiInteractiveMapView));
                vpGo.transform.SetParent(mapBox, false);
                Image vpBg = vpGo.GetComponent<Image>();
                vpBg.sprite = CK3WanguoTheme.SpriteWhite;
                vpBg.color = new Color(184f / 255f, 205f / 255f, 208f / 255f, 1f);
                vpBg.raycastTarget = true;

                Outline vpOl = vpGo.GetComponent<Outline>();
                vpOl.effectColor = CK3WanguoTheme.ColBookLineStrong;
                vpOl.effectDistance = new Vector2(1.2f, -1.2f);

                LayoutElement vpLe = vpGo.GetComponent<LayoutElement>();
                vpLe.minWidth = 316f;
                vpLe.preferredWidth = 324f;
                vpLe.minHeight = 214f;
                vpLe.preferredHeight = 214f;
                vpLe.flexibleWidth = 1f;
                vpLe.flexibleHeight = 0f;

                mapView = vpGo.GetComponent<WikiInteractiveMapView>();
                mapView.Initialize(mapBundle, _windowRect, (clickedRealmId) =>
                {
                    if (clickedRealmId > 0L) OpenNationWiki(clickedRealmId);
                });

                WikiInteractiveMapView capView = mapView;
                long capRealmId = w.RealmId;
                Action<int> switchMapModeInPlace = (mode) =>
                {
                    _wikiMapMode = mode;
                    InteractiveWikiMapBundle nb = CK3NationWikiSystem.GetOrBuildInteractiveMap(capRealmId, mode);
                    if (nb != null) capView.SwitchBundle(nb, preserveView: true);
                    SetBtnActiveStyle(btnModeCur, mode == CK3NationWikiSystem.MapModeCurrent);
                    SetBtnActiveStyle(btnModePeak, mode == CK3NationWikiSystem.MapModePeak);
                    SetBtnActiveStyle(btnModeDist, mode == CK3NationWikiSystem.MapModeDistricts);
                };
                btnModeCur.onClick.AddListener(() => switchMapModeInPlace(CK3NationWikiSystem.MapModeCurrent));
                btnModePeak.onClick.AddListener(() => switchMapModeInPlace(CK3NationWikiSystem.MapModePeak));
                btnModeDist.onClick.AddListener(() => switchMapModeInPlace(CK3NationWikiSystem.MapModeDistricts));
                btnZoomIn.onClick.AddListener(() => capView.ZoomBy(1.30f));
                btnZoomOut.onClick.AddListener(() => capView.ZoomBy(1f / 1.30f));
                btnCenter.onClick.AddListener(() => capView.ResetToFocus());
                btnWorld.onClick.AddListener(() => capView.ShowFullWorld());
            }

            Text mapLegend = CreateText(mapBox,
                "<color=#1E6040>■</color>本国  <color=#8C6820>■</color>附庸  <color=#8E7A58>■</color>他国  <color=#B82E22>★</color>都城\n拖拽平移 · 滚轮缩放 · 悬停朱染 · 点击跳国",
                10, CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleCenter);
            LayoutElement mlLe = mapLegend.gameObject.AddComponent<LayoutElement>();
            mlLe.minHeight = 28f;
            mlLe.preferredHeight = 28f;
            mlLe.flexibleWidth = 1f;
            mlLe.flexibleHeight = 0f;

            // Zebra Basic Info Table
            CreateInfoboxSubHeader(right, "基本资料");
            CreateKeyValueRow(right, 0, "文化圈", string.IsNullOrEmpty(w.CultureCircleZh) ? (w.CivCircleZh ?? "-") : w.CultureCircleZh, CK3WanguoTheme.ColBookAzureInk);
            CreateKeyValueRow(right, 1, "主体民族", string.IsNullOrEmpty(w.EthnicityName) ? "-" : w.EthnicityName, CK3WanguoTheme.ColBookGoldInk);
            if (w.DynastyHouseId > 0L)
            {
                long capHouseId = w.DynastyHouseId;
                RectTransform dynRow = CreateTableRow(right, 0);
                Text dk = CreateText(dynRow, "宗室王朝", 12, CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleLeft);
                LayoutElement dkle = dk.gameObject.AddComponent<LayoutElement>();
                dkle.minWidth = 86f; dkle.flexibleWidth = 0.42f;
                CreateBtn(dynRow, "▸ " + (string.IsNullOrEmpty(w.DynastyName) ? "查阅世家" : w.DynastyName), 0f, 22f, true, false, () => OpenHouseWiki(capHouseId), flexW: 0.58f);
            }
            else
            {
                CreateKeyValueRow(right, 0, "宗室王朝", string.IsNullOrEmpty(w.DynastyName) ? "-" : w.DynastyName, CK3WanguoTheme.ColBookGoldInk);
            }
            CreateKeyValueRow(right, 1, "首都", string.IsNullOrEmpty(w.CapitalName) ? "-" : w.CapitalName, CK3WanguoTheme.ColBookInk);
            CreateKeyValueRow(right, 0, "政体 / 继承", string.Format("{0} · {1}", w.GovLabelZh, w.SuccessionZh), CK3WanguoTheme.ColBookInkBody);
            CreateKeyValueRow(right, 1, "治安律法", w.PolicingLawZh ?? "-", CK3WanguoTheme.ColBookInkMuted);
            CreateKeyValueRow(right, 0, "文化 / 宗教", string.Format("{0} / {1}", w.CultureName ?? "-", w.ReligionName ?? "-"), CK3WanguoTheme.ColBookInkBody);
            CreateKeyValueRow(right, 1, "国祚纪年", w.IsAlive ? string.Format("第{0}年—今（{1}载）", w.FoundedYear, w.LifespanYears) : string.Format("第{0}—{1}年（{2}载）", w.FoundedYear, w.FallenYear, w.LifespanYears), CK3WanguoTheme.ColBookAzureInk);

            // Antique Sub-Header: 历代君主
            CreateInfoboxSubHeader(right, "历代君主");
            if (!string.IsNullOrEmpty(w.FirstRulerSummary)) CreateKeyValueRow(right, 0, "开国君主", w.FirstRulerSummary, CK3WanguoTheme.ColBookInkBody);
            if (!string.IsNullOrEmpty(w.PeakRulerSummary)) CreateKeyValueRow(right, 1, "鼎盛名主", w.PeakRulerSummary, CK3WanguoTheme.ColBookGoldInk);
            if (!string.IsNullOrEmpty(w.CurrentOrLastRulerSummary)) CreateKeyValueRow(right, 0, w.IsAlive ? "现任君主" : "末代君主", w.CurrentOrLastRulerSummary, CK3WanguoTheme.ColBookInk);

            // Antique Sub-Header: 历史关键节点
            if (w.KeyDates != null && w.KeyDates.Count > 0)
            {
                CreateInfoboxSubHeader(right, "历史关键节点");
                for (int i = 0; i < Math.Min(w.KeyDates.Count, 6); i++)
                    CreateKeyValueRow(right, i, string.Format("第{0}年", w.KeyDates[i].Key), w.KeyDates[i].Value, CK3WanguoTheme.ColBookInkBody);
            }

            // Antique Sub-Header: 国力统计
            CreateInfoboxSubHeader(right, "国力统计");
            CreateKeyValueRow(right, 0, "城邑（现/峰）", string.Format("{0}/{1} 城（上限 {2}）", w.CurrentCities, w.PeakCities, w.MaxCities), CK3WanguoTheme.ColBookGoldInk);
            CreateKeyValueRow(right, 1, "人口（现/峰）", string.Format("{0} / {1}", w.CurrentPop, w.PeakPop), CK3WanguoTheme.ColBookJadeInk);
            CreateKeyValueRow(right, 0, "常备军 / 国库", string.Format("{0} 兵 · {1} 金", w.CurrentArmy, w.TreasuryGold), CK3WanguoTheme.ColBookInkBody);
            CreateKeyValueRow(right, 1, "天命 / 王权", string.Format("{0}/100 · Lv.{1}", w.Mandate, w.CrownAuth), CK3WanguoTheme.ColBookAzureInk);
            CreateKeyValueRow(right, 0, "战绩", string.Format("{0} 战（{1}胜 {2}负）", w.WarsTotal, w.WarsWon, w.WarsLost), CK3WanguoTheme.ColBookInkBody);

            // Bottom Explicit Actions (NEVER auto-assume control on view!)
            CK3WanguoTheme.CreateBookRule(right);
            RectTransform actRow = CreateHRow(right, 5f);
            if (w.HasCapitalPos)
            {
                float cx = w.CapitalX, cy = w.CapitalY;
                CreateBtn(actRow, "定位首都", 0f, 28f, false, false, () => { FocusCameraAt(cx, cy); Close(); }, flexW: 1f);
            }
            if (live != null)
            {
                Kingdom capLive = live;
                CreateBtn(actRow, "王国窗口", 0f, 28f, false, false, () =>
                {
                    Close();
                    SelectedMetas.selected_kingdom = capLive;
                    SelectedObjects.setNanoObject(capLive);
                    ScrollWindow.showWindow("kingdom");
                }, flexW: 1f);
                CreateBtn(actRow, "扮演此国", 0f, 28f, true, false, () =>
                {
                    CK3LordPlaySystem.AssumeControlOfKingdom(capLive);
                    Close();
                }, flexW: 1f);
            }
        }

        private void BuildWikiStatsBody()
        {
            CK3HistoryBookSystem.SampleCurrentYear(false);
            RectTransform left = CreateScrollColumn(_bodyHost, 1f, 0f, 10f);
            CreateBookSpineDivider(_bodyHost, "圖\n表");
            RectTransform right = CreateScrollColumn(_bodyHost, 0f, 320f, 6f, goldBorder: true);

            int minY, maxY;
            CK3HistoryBookSystem.GetSampledYearSpan(out minY, out maxY);
            Text statsTitle = CreateText(left, string.Format("国势兴衰曲线 · {0}（第 {1} — {2} 年）", CK3HistoryBookSystem.MetricLabel(_chartMetric), minY, maxY),
                17, CK3WanguoTheme.ColBookRubric, TextAnchor.MiddleLeft, useDisplayFont: true, bold: true);

            RectTransform mRow = CreateHRow(left, 6f);
            int[] metrics = { CK3HistoryBookSystem.MetricCities, CK3HistoryBookSystem.MetricPop, CK3HistoryBookSystem.MetricWarriors, CK3HistoryBookSystem.MetricMandate, CK3HistoryBookSystem.MetricGold };
            Button[] metricBtns = new Button[metrics.Length];
            for (int i = 0; i < metrics.Length; i++)
            {
                int m = metrics[i];
                metricBtns[i] = CreateBtn(mRow, CK3HistoryBookSystem.MetricLabel(m), 92f, 28f, _chartMetric == m, false, null);
            }

            Sprite bigChart = CK3HistoryBookSystem.RenderChartSprite(_chartMetric, _chartHighlightId, _focusRealmId, 760, 320, paperBookStyle: true);
            Image chartImg = CreateChartImage(left, bigChart, 340f);
            CreateText(left, "点击右侧列强图例可原地高亮单国曲线（零重建秒切）；点击「Wiki」直达该国专属历史百科。", 12, CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleCenter);

            // Right Legend Table (in-place highlight update without RebuildModal!)
            CreateText(right, "■ 列强图例（点击高亮曲线）", 13, CK3WanguoTheme.ColBookRubric, TextAnchor.MiddleLeft, bold: true);
            CK3WanguoTheme.CreateBookRule(right);

            List<long> topIds = CK3HistoryBookSystem.GetTopRealmIdsForMetric(_chartMetric, 12);
            if (_focusRealmId > 0L && !topIds.Contains(_focusRealmId)) topIds.Add(_focusRealmId);

            List<Button> legendBtns = new List<Button>(topIds.Count);
            List<Image> legendRowBgs = new List<Image>(topIds.Count);
            List<string> legendBaseNames = new List<string>(topIds.Count);

            Action refreshStatsInPlace = () =>
            {
                statsTitle.text = string.Format("国势兴衰曲线 · {0}（第 {1} — {2} 年）", CK3HistoryBookSystem.MetricLabel(_chartMetric), minY, maxY);
                Sprite sp = CK3HistoryBookSystem.RenderChartSprite(_chartMetric, _chartHighlightId, _focusRealmId, 760, 320, paperBookStyle: true);
                if (chartImg != null && sp != null) chartImg.sprite = sp;
                for (int mi = 0; mi < metrics.Length; mi++) SetBtnActiveStyle(metricBtns[mi], metrics[mi] == _chartMetric);
                for (int li = 0; li < topIds.Count; li++)
                {
                    bool hl = _chartHighlightId == topIds[li];
                    SetBtnActiveStyle(legendBtns[li], hl);
                    Text bt = legendBtns[li].GetComponentInChildren<Text>();
                    if (bt != null) bt.text = (hl ? "★ " : string.Empty) + legendBaseNames[li];
                    if (legendRowBgs[li] != null)
                        legendRowBgs[li].color = hl ? CK3WanguoTheme.ColBookPaperDeep : (li % 2 == 0 ? CK3WanguoTheme.ColBookPaperLight : CK3WanguoTheme.ColBookPaperAlt);
                }
            };

            for (int i = 0; i < metrics.Length; i++)
            {
                int capM = metrics[i];
                metricBtns[i].onClick.AddListener(() => { _chartMetric = capM; refreshStatsInPlace(); });
            }

            for (int i = 0; i < topIds.Count; i++)
            {
                long rid = topIds[i];
                bool isHl = _chartHighlightId == rid;
                string dispName = CK3HistoryBookSystem.GetRealmDisplayName(rid);
                Sprite fSp = GetRealmFlagSprite(rid);

                RectTransform row = CreateTableRow(right, i, isHl ? CK3WanguoTheme.ColBookPaperDeep : (Color?)null);
                CreateColorBar(row, CK3HistoryBookSystem.GetRealmChartColor(rid), 4f, 20f);
                CreateFramedFlag(row, fSp, 30f, 20f);

                long capId = rid;
                Button lBtn = CreateBtn(row, (isHl ? "★ " : string.Empty) + dispName, 0f, 24f, isHl, false, () =>
                {
                    _chartHighlightId = (_chartHighlightId == capId) ? -1L : capId;
                    refreshStatsInPlace();
                }, flexW: 1f);
                CreateBtn(row, "Wiki", 46f, 24f, false, false, () => OpenNationWiki(capId));

                legendBtns.Add(lBtn);
                legendRowBgs.Add(row.GetComponent<Image>());
                legendBaseNames.Add(dispName);
            }
        }

        private void BuildWikiAnnalsBody()
        {
            RectTransform col = CreateScrollColumn(_bodyHost, 1f, 0f, 8f);
            RectTransform fRow = CreateHRow(col, 6f);
            string[] fl = { "全部", "战争", "兴亡", "称帝", "和约", "仅看当前国" };
            for (int i = 0; i < fl.Length; i++)
            {
                int idx = i;
                CreateBtn(fRow, fl[i], 88f, 28f, _annalsFilter == idx, false, () => { _annalsFilter = idx; RebuildModal(); });
            }

            List<ChronicleMilestone> list = _annalsFilter == 5 && _focusRealmId > 0L
                ? CK3KingdomArchive.GetMilestonesForRealm(_focusRealmId)
                : CK3KingdomArchive.GetGlobalAnnals(80);
            list.Sort((a, b) => b.Year.CompareTo(a.Year));

            int shown = 0;
            for (int i = 0; i < list.Count; i++)
            {
                ChronicleMilestone m = list[i];
                if (m == null || !MatchAnnalsFilter(m, _annalsFilter)) continue;
                RectTransform r = CreateTableRow(col, shown);
                if (m.RelatedRealmId > 0L)
                {
                    Sprite mf = GetRealmFlagSprite(m.RelatedRealmId);
                    if (mf != null) CreateFramedFlag(r, mf, 24f, 16f);
                }
                CreateText(r, string.Format("<color=#8C2B1F>第 {0} 年</color>  <color=#1E526E>[{1}]</color>  {2}", m.Year, m.Kind, m.SummaryZh), 13, CK3WanguoTheme.ColBookInkBody, TextAnchor.MiddleLeft)
                    .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                if (m.RelatedRealmId > 0L)
                {
                    long tid = m.RelatedRealmId;
                    CreateBtn(r, "▸ " + (string.IsNullOrEmpty(m.RelatedRealmName) ? "查阅 Wiki" : m.RelatedRealmName), 110f, 24f, false, false, () => OpenNationWiki(tid));
                }
                shown++;
            }
            if (shown == 0) CreateText(col, "该筛选条件下暂无编年大事记录。", 13, CK3WanguoTheme.ColBookInkDim, TextAnchor.MiddleLeft);
        }

        private void BuildWikiHousesBody()
        {
            CK3DynastySystem.EnsureLoaded();
            if (_focusHouseId > 0L)
            {
                DynastyHouseRecord house = CK3DynastySystem.GetHouse(_focusHouseId);
                if (house != null)
                {
                    BuildHouseWikiDetailBody(house);
                    return;
                }
                _focusHouseId = -1L;
            }
            BuildWikiHousesDirectoryBody();
        }

        private void BuildWikiHousesDirectoryBody()
        {
            RectTransform col = CreateScrollColumn(_bodyHost, 1f, 0f, 8f);
            List<DynastyHouseRecord> houses = CK3DynastySystem.GetAllHouses(_houseStyleFilter, _houseStatusFilter, _houseSortMode, _houseSearchQuery);

            CreateText(col, string.Format("■ 萬國世家譜系與王室宗譜（匹配 {0} 氏 · 活人彩色 / 故人黑白像素小人像）", houses != null ? houses.Count : 0),
                16, CK3WanguoTheme.ColBookRubric, TextAnchor.MiddleLeft, useDisplayFont: true, bold: true);
            CK3WanguoTheme.CreateBookRule(col);

            // Filter & Sort Bar (uses RebuildModal(resetScroll: false) so scroll never jumps!)
            RectTransform fBox = CreateInnerCard(col, CK3WanguoTheme.ColBookPaperCard);
            RectTransform row1 = CreateHRow(fBox, 6f);
            InputField hSearch = CreateSearchInput(row1, _houseSearchQuery, "输入氏族名、始祖或统治国名检索（回车确认）...", (val) =>
            {
                _houseSearchQuery = val ?? string.Empty;
                RebuildModal(resetScroll: false);
            });
            CreateBtn(row1, "检索", 48f, 28f, false, false, () =>
            {
                _houseSearchQuery = hSearch != null ? (hSearch.text ?? string.Empty) : string.Empty;
                RebuildModal(resetScroll: false);
            });
            if (!string.IsNullOrEmpty(_houseSearchQuery))
            {
                CreateBtn(row1, "清空", 46f, 28f, false, false, () => { _houseSearchQuery = string.Empty; RebuildModal(resetScroll: false); });
            }

            string[] stLabels = { "全部", "存续", "在位王室", "已绝嗣" };
            for (int i = 0; i < stLabels.Length; i++)
            {
                int capSt = i;
                CreateBtn(row1, stLabels[i], i == 2 ? 68f : 50f, 28f, _houseStatusFilter == i, false, () => { _houseStatusFilter = capSt; RebuildModal(resetScroll: false); });
            }

            string[] sortLabels = { "按声望", "按年代", "按成员" };
            for (int i = 0; i < sortLabels.Length; i++)
            {
                int capSo = i;
                CreateBtn(row1, sortLabels[i], 56f, 28f, _houseSortMode == i, false, () => { _houseSortMode = capSo; RebuildModal(resetScroll: false); });
            }

            // 8 Cultural Naming Style Filter Row
            RectTransform row2 = CreateHRow(fBox, 5f);
            CreateBtn(row2, "全部文化", 72f, 24f, _houseStyleFilter == -1, false, () => { _houseStyleFilter = -1; RebuildModal(resetScroll: false); });
            for (int s = 0; s < 8; s++)
            {
                int capS = s;
                CreateBtn(row2, CK3DynastySystem.GetNamingStyleLabelZh(s), 0f, 24f, _houseStyleFilter == s, false, () => { _houseStyleFilter = capS; RebuildModal(resetScroll: false); }, flexW: 1f);
            }

            if (houses == null || houses.Count == 0)
            {
                CreateText(col, "当前筛选条件下暂无录得世家大族。", 13, CK3WanguoTheme.ColBookInkDim, TextAnchor.MiddleLeft);
                return;
            }

            int curYear = Date.getCurrentYear();
            int limit = Math.Min(houses.Count, 80);
            for (int i = 0; i < limit; i++)
            {
                DynastyHouseRecord h = houses[i];
                if (h == null) continue;
                long capHid = h.HouseId;
                Color hCol = ParseHexColorOrFallback(h.ColorHex, CK3WanguoTheme.ColBookRubric);
                string styleLbl = CK3DynastySystem.GetNamingStyleLabelZh(h.NamingStyle);
                string renownTier = CK3DynastySystem.GetRenownTierZh(h.Renown, h.IsRoyal);

                RectTransform card = CreateAccentedCard(col, i % 2 == 0 ? CK3WanguoTheme.ColBookPaperLight : CK3WanguoTheme.ColBookPaperAlt, h.IsAlive ? hCol : CK3WanguoTheme.ColBookInkDim);
                RectTransform hRow = CreateHRow(card, 8f);

                // Lead Representative 38x38 WorldBox Pixel Actor Portrait Frame (Color if alive, Grayscale + 殁 if dead!)
                bool leadDead;
                Sprite leadSp = CK3PixelPortraitHelper.GetHouseLeadPortraitSprite(h, out leadDead);
                Actor liveLead = (h.HeadActorId > 0L ? CK3DynastySystem.TryFindLiveActor(h.HeadActorId) : null)
                    ?? (h.FounderActorId > 0L ? CK3DynastySystem.TryFindLiveActor(h.FounderActorId) : null);
                CreateActorPortraitBoxDirect(hRow, leadSp, leadDead, h.IsRoyal ? CK3DynastySystem.RoleKing : 0, liveLead, 38f, clickableInspect: false);

                // Middle Info Column
                RectTransform meta = CreateVCol(hRow, 2f, flexW: 1f);
                RectTransform topLine = CreateHRow(meta, 6f);
                CreateText(topLine, string.Format("{0}. {1}", i + 1, h.Name ?? "世家"), 15, h.IsAlive ? CK3WanguoTheme.ColBookInk : CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleLeft, useDisplayFont: true, bold: true);
                CreateStatusBadge(topLine, styleLbl, CK3WanguoTheme.ColBookAzureInk);
                CreateStatusBadge(topLine, renownTier, h.IsRoyal ? CK3WanguoTheme.ColBookGoldInk : CK3WanguoTheme.ColBookJadeInk);
                if (!h.IsAlive) CreateStatusBadge(topLine, "已绝嗣", CK3WanguoTheme.ColBookRubric);
                CreateFlexSpacer(topLine);

                string spanStr = h.IsAlive
                    ? string.Format("始第{0}年（存{1}载）", h.FoundedYear, Math.Max(0, curYear - h.FoundedYear))
                    : string.Format("第{0}—{1}年（绝嗣）", h.FoundedYear, h.ExtinctYear > 0 ? h.ExtinctYear : curYear);
                CreateText(meta, string.Format("{0} · 始祖：{1} · 在世 {2} / 共录 {3} 人 · 声望 {4}{5}",
                    spanStr, string.IsNullOrEmpty(h.FounderName) ? "-" : h.FounderName,
                    h.AliveMemberCount, h.TotalRecordedMembers, h.Renown,
                    string.IsNullOrEmpty(h.MottoZh) ? string.Empty : ("  ·  「" + h.MottoZh + "」")),
                    11, CK3WanguoTheme.ColBookInkBody, TextAnchor.MiddleLeft);

                // Right Realm Flag + Open House Wiki CTA
                if (h.CurrentRealmId > 0L)
                {
                    Sprite rf = GetRealmFlagSprite(h.CurrentRealmId);
                    if (rf != null) CreateFramedFlag(hRow, rf, 28f, 18f);
                    long capRid = h.CurrentRealmId;
                    CreateBtn(hRow, string.IsNullOrEmpty(h.CurrentRealmName) ? "领国" : h.CurrentRealmName, 84f, 24f, false, false, () => OpenNationWiki(capRid));
                }
                CreateBtn(hRow, "查阅家族 Wiki ▸", 110f, 26f, h.IsRoyal, false, () => OpenHouseWiki(capHid));
            }
        }

        /// <summary>
        /// 《萬國沙盤》古籍双页式家族历史百科详情页（左页 68% 人物与族谱 | 中缝书脊 | 右页 32% 统治国/联姻/大事记）。
        /// 全部人物头像均为真实 WorldBox 像素小人框（活人彩色可点入 UnitWindow、故人黑白带朱砂「殁」印）。
        /// </summary>
        private void BuildHouseWikiDetailBody(DynastyHouseRecord h)
        {
            int curYear = Date.getCurrentYear();
            Color hCol = ParseHexColorOrFallback(h.ColorHex, CK3WanguoTheme.ColBookRubric);
            string styleLbl = CK3DynastySystem.GetNamingStyleLabelZh(h.NamingStyle);
            string renownTier = CK3DynastySystem.GetRenownTierZh(h.Renown, h.IsRoyal);

            RectTransform left = CreateScrollColumn(_bodyHost, 0.68f, 0f, 10f);
            CreateBookSpineDivider(_bodyHost, "宗\n譜");
            RectTransform right = CreateScrollColumn(_bodyHost, 0.32f, 0f, 10f, goldBorder: true);

            // Top Breadcrumb Row
            RectTransform crumb = CreateHRow(left, 6f);
            CreateBtn(crumb, "‹ 返回世家宗谱", 104f, 24f, false, false, () => { _focusHouseId = -1L; RebuildModal(resetScroll: true); });
            if (_backStack.Count > 0) CreateBtn(crumb, "‹ 翻回上页", 82f, 24f, false, false, GoBack);
            CreateFlexSpacer(crumb);
            if (h.CurrentRealmId > 0L)
            {
                long capRid = h.CurrentRealmId;
                Sprite rf = GetRealmFlagSprite(capRid);
                if (rf != null) CreateFramedFlag(crumb, rf, 28f, 18f);
                CreateBtn(crumb, "统治国：" + (h.CurrentRealmName ?? "查阅 Wiki") + " ▸", 148f, 24f, true, false, () => OpenNationWiki(capRid));
            }

            // House Hero Banner (Antique parchment hero box + 56x56 Lead Actor Portrait + Calligraphy Name + Motto)
            RectTransform hero = CreateAccentedCard(left, CK3WanguoTheme.ColBookPaperWarm, h.IsAlive ? hCol : CK3WanguoTheme.ColBookInkDim);
            RectTransform heroRow = CreateHRow(hero, 12f);
            bool leadDead;
            Sprite leadSp = CK3PixelPortraitHelper.GetHouseLeadPortraitSprite(h, out leadDead);
            Actor liveLead = (h.HeadActorId > 0L ? CK3DynastySystem.TryFindLiveActor(h.HeadActorId) : null)
                ?? (h.FounderActorId > 0L ? CK3DynastySystem.TryFindLiveActor(h.FounderActorId) : null);
            CreateActorPortraitBoxDirect(heroRow, leadSp, leadDead, h.IsRoyal ? CK3DynastySystem.RoleKing : 0, liveLead, 56f, clickableInspect: true);

            RectTransform hMeta = CreateVCol(heroRow, 3f, flexW: 1f);
            RectTransform hNameRow = CreateHRow(hMeta, 8f);
            CreateText(hNameRow, h.Name ?? "名门世家", 24, CK3WanguoTheme.ColBookInk, TextAnchor.MiddleLeft, useDisplayFont: true, bold: true);
            CreateStatusBadge(hNameRow, styleLbl + (string.IsNullOrEmpty(h.CultureName) ? string.Empty : (" · " + h.CultureName)), CK3WanguoTheme.ColBookAzureInk);
            CreateStatusBadge(hNameRow, renownTier, h.IsRoyal ? CK3WanguoTheme.ColBookGoldInk : CK3WanguoTheme.ColBookJadeInk);
            CreateStatusBadge(hNameRow, h.IsAlive ? "存续中" : "已绝嗣", h.IsAlive ? CK3WanguoTheme.ColBookJadeInk : CK3WanguoTheme.ColBookRubric);
            CreateFlexSpacer(hNameRow);

            string lifeSpan = h.IsAlive
                ? string.Format("始立第 {0} 年 — 今（存续 {1} 载）", h.FoundedYear, Math.Max(0, curYear - h.FoundedYear))
                : string.Format("第 {0} 年 — 第 {1} 年（绝嗣 · 享祚 {2} 载）", h.FoundedYear, h.ExtinctYear > 0 ? h.ExtinctYear : curYear, Math.Max(0, (h.ExtinctYear > 0 ? h.ExtinctYear : curYear) - h.FoundedYear));
            CreateText(hMeta, string.Format("{0}  ·  始祖：{1}  ·  声望 {2}  ·  在世 {3} / 史载 {4} 人",
                lifeSpan, string.IsNullOrEmpty(h.FounderName) ? "-" : h.FounderName, h.Renown, h.AliveMemberCount, h.TotalRecordedMembers),
                12, CK3WanguoTheme.ColBookInkBody, TextAnchor.MiddleLeft);
            if (!string.IsNullOrEmpty(h.MottoZh))
            {
                CreateProseText(hMeta, "家训：「" + h.MottoZh + "」", 12, CK3WanguoTheme.ColBookRubric);
            }

            // Partition members into Monarchs / Living / Deceased
            List<DynastyMemberRecord> members = h.Members ?? new List<DynastyMemberRecord>(0);
            List<DynastyMemberRecord> monarchs = new List<DynastyMemberRecord>(12);
            List<DynastyMemberRecord> living = new List<DynastyMemberRecord>(24);
            List<DynastyMemberRecord> deceased = new List<DynastyMemberRecord>(24);
            for (int i = 0; i < members.Count; i++)
            {
                DynastyMemberRecord m = members[i];
                if (m == null) continue;
                bool isKing = ((m.RoleFlags & CK3DynastySystem.RoleKing) != 0) || m.ReignFromYear > 0;
                if (isKing) monarchs.Add(m);
                if (m.IsDead) deceased.Add(m);
                else living.Add(m);
            }
            monarchs.Sort((a, b) => a.ReignFromYear.CompareTo(b.ReignFromYear));
            living.Sort((a, b) =>
            {
                int ra = (a.ActorId == h.HeadActorId ? 1000 : 0) + ((a.RoleFlags & CK3DynastySystem.RoleKing) != 0 ? 500 : 0) + a.Kills;
                int rb = (b.ActorId == h.HeadActorId ? 1000 : 0) + ((b.RoleFlags & CK3DynastySystem.RoleKing) != 0 ? 500 : 0) + b.Kills;
                return rb.CompareTo(ra);
            });
            deceased.Sort((a, b) => b.DeathYear.CompareTo(a.DeathYear));

            // Clean Segmented 3-Tab View: [世系族谱 (默认)] | [在世族人] | [君主与先祖] — zero endless scrolling!
            RectTransform tabRow = CreateHRow(left, 6f);
            CreateBtn(tabRow, string.Format("世系族谱 ({0})", members.Count), 0f, 26f, _houseDetailTab == 0, false,
                () => { _houseDetailTab = 0; RebuildModal(resetScroll: true); }, flexW: 1f);
            CreateBtn(tabRow, string.Format("在世族人 ({0})", living.Count), 0f, 26f, _houseDetailTab == 1, false,
                () => { _houseDetailTab = 1; RebuildModal(resetScroll: true); }, flexW: 1f);
            CreateBtn(tabRow, string.Format("君主 ({0}) · 先祖 ({1})", monarchs.Count, deceased.Count), 0f, 26f, _houseDetailTab == 2, false,
                () => { _houseDetailTab = 2; RebuildModal(resetScroll: true); }, flexW: 1f);

            if (_houseDetailTab == 0)
            {
                RectTransform treeSec = CreateSectionPanel(left, string.Format("■ 世系族谱（共 {0} 人 · 拖拽平移 / 滚轮缩放 / 点击在世卡片定位本人）", members.Count));
                if (members.Count == 0)
                {
                    CreateText(treeSec, "暂未录得族谱脉络。", 12, CK3WanguoTheme.ColBookInkDim, TextAnchor.MiddleLeft);
                }
                else
                {
                    CK3FamilyTreeGraphBuilder.BuildFamilyTreeSection(treeSec, h, 660f, 388f, nativeStoneStyle: false, InspectActorFromWiki, paperBookStyle: true);
                }
            }
            else if (_houseDetailTab == 1)
            {
                RectTransform lSec = CreateSectionPanel(left, string.Format("■ 在世族人（共 {0} 位 · 点击头像直跳游戏内观察）", living.Count));
                if (living.Count == 0)
                {
                    CreateText(lSec, "本族当前已无在世族人。", 12, CK3WanguoTheme.ColBookInkDim, TextAnchor.MiddleLeft);
                }
                else
                {
                    int lLim = Math.Min(living.Count, 24);
                    for (int i = 0; i < lLim; i += 2)
                    {
                        RectTransform row = CreateHRow(lSec, 8f);
                        BuildHouseMemberCard(row, h, living[i], 44f, showReign: false);
                        if (i + 1 < lLim) BuildHouseMemberCard(row, h, living[i + 1], 44f, showReign: false);
                        else CreateFlexSpacer(row);
                    }
                }
            }
            else
            {
                if (monarchs.Count > 0)
                {
                    RectTransform mSec = CreateSectionPanel(left, string.Format("■ 历代君主（共 {0} 位）", monarchs.Count));
                    for (int i = 0; i < monarchs.Count; i += 2)
                    {
                        RectTransform row = CreateHRow(mSec, 8f);
                        BuildHouseMemberCard(row, h, monarchs[i], 46f, showReign: true);
                        if (i + 1 < monarchs.Count) BuildHouseMemberCard(row, h, monarchs[i + 1], 46f, showReign: true);
                        else CreateFlexSpacer(row);
                    }
                }
                RectTransform dSec = CreateSectionPanel(left, string.Format("■ 已故先祖（共 {0} 位 · 黑白留影）", deceased.Count));
                if (deceased.Count == 0)
                {
                    CreateText(dSec, "本族尚无已故先祖记录。", 12, CK3WanguoTheme.ColBookInkDim, TextAnchor.MiddleLeft);
                }
                else
                {
                    int dLim = Math.Min(deceased.Count, 24);
                    for (int i = 0; i < dLim; i += 2)
                    {
                        RectTransform row = CreateHRow(dSec, 8f);
                        BuildHouseMemberCard(row, h, deceased[i], 44f, showReign: false);
                        if (i + 1 < dLim) BuildHouseMemberCard(row, h, deceased[i + 1], 44f, showReign: false);
                        else CreateFlexSpacer(row);
                    }
                }
            }

            // =================================================================
            // RIGHT PAGE (32%): 统治过的国家 / 家族联姻 / 家族大事记
            // =================================================================
            RectTransform rRealms = CreateSectionPanel(right, string.Format("■ 统治过的国家（{0} 国）", h.RuledRealms != null ? h.RuledRealms.Count : 0));
            if (h.RuledRealms == null || h.RuledRealms.Count == 0)
            {
                CreateText(rRealms, "本族暂未入主国祚。", 12, CK3WanguoTheme.ColBookInkDim, TextAnchor.MiddleLeft);
            }
            else
            {
                for (int i = 0; i < h.RuledRealms.Count; i++)
                {
                    DynastyRealmTenure rt = h.RuledRealms[i];
                    if (rt == null) continue;
                    long capRid = rt.RealmId;
                    RectTransform rr = CreateTableRow(rRealms, i);
                    Sprite rf = GetRealmFlagSprite(rt.RealmId);
                    if (rf != null) CreateFramedFlag(rr, rf, 28f, 18f);
                    string rSpan = rt.ToYear > 0 ? string.Format("第{0}—{1}年", rt.FromYear, rt.ToYear) : string.Format("第{0}年—今", rt.FromYear);
                    CreateText(rr, string.Format("{0}\n<color=#614E37>{1} · {2} · 峰{3}城</color>",
                        rt.RealmName ?? "王国", CK3InstitutionSystem.TierLabel(rt.MaxTier), rSpan, rt.PeakCities),
                        11, rt.ToYear == 0 ? CK3WanguoTheme.ColBookRubric : CK3WanguoTheme.ColBookInk, TextAnchor.MiddleLeft)
                        .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                    if (capRid > 0L) CreateBtn(rr, "Wiki", 42f, 22f, false, false, () => OpenNationWiki(capRid));
                }
            }

            RectTransform rMar = CreateSectionPanel(right, string.Format("■ 家族联姻（{0} 宗）", h.Marriages != null ? h.Marriages.Count : 0));
            if (h.Marriages == null || h.Marriages.Count == 0)
            {
                CreateText(rMar, "暂未录得跨族联姻记录。", 12, CK3WanguoTheme.ColBookInkDim, TextAnchor.MiddleLeft);
            }
            else
            {
                for (int i = h.Marriages.Count - 1; i >= 0; i--)
                {
                    DynastyMarriageRecord mr = h.Marriages[i];
                    if (mr == null) continue;
                    RectTransform row = CreateTableRow(rMar, i);
                    CreateText(row, string.Format("<color=#8C2B1F>第{0}年</color> {1}", mr.Year, mr.SummaryZh ?? string.Empty), 11, CK3WanguoTheme.ColBookInkBody, TextAnchor.MiddleLeft)
                        .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                    if (mr.OtherHouseId > 0L)
                    {
                        long capOhid = mr.OtherHouseId;
                        CreateBtn(row, "▸ " + (string.IsNullOrEmpty(mr.OtherHouseName) ? "联姻族" : mr.OtherHouseName), 76f, 22f, false, false, () => OpenHouseWiki(capOhid));
                    }
                }
            }

            RectTransform rEv = CreateSectionPanel(right, string.Format("■ 家族大事记（{0} 条）", h.Events != null ? h.Events.Count : 0));
            if (h.Events == null || h.Events.Count == 0)
            {
                CreateText(rEv, "暂未录得家族大事。", 12, CK3WanguoTheme.ColBookInkDim, TextAnchor.MiddleLeft);
            }
            else
            {
                int evShown = 0;
                for (int i = h.Events.Count - 1; i >= 0 && evShown < 20; i--, evShown++)
                {
                    DynastyEventRecord ev = h.Events[i];
                    if (ev == null) continue;
                    RectTransform er = CreateTableRow(rEv, evShown);
                    CreateText(er, string.Format("<color=#8C2B1F>第{0}年</color> <color=#1E526E>[{1}]</color> {2}", ev.Year, ev.Kind ?? "记事", ev.SummaryZh ?? string.Empty),
                        11, CK3WanguoTheme.ColBookInkBody, TextAnchor.MiddleLeft).gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                    if (ev.RelatedRealmId > 0L)
                    {
                        long capRid = ev.RelatedRealmId;
                        CreateBtn(er, "国", 28f, 20f, false, false, () => OpenNationWiki(capRid));
                    }
                }
            }
        }

        private void BuildHouseMemberCard(Transform parent, DynastyHouseRecord house, DynastyMemberRecord m, float portraitSize, bool showReign)
        {
            if (m == null) return;
            Actor live = !m.IsDead ? CK3DynastySystem.TryFindLiveActor(m.ActorId) : null;
            bool dead = m.IsDead || live == null || !live.isAlive();
            bool isHead = !dead && house != null && m.ActorId == house.HeadActorId;
            string roleLbl = FormatDynastyRoleLabel(m.RoleFlags, isHead);

            Color accent = dead
                ? CK3WanguoTheme.ColBookInkDim
                : (((m.RoleFlags & CK3DynastySystem.RoleKing) != 0) ? CK3WanguoTheme.ColBookRubric : CK3WanguoTheme.ColBookJadeInk);
            RectTransform card = CreateAccentedCard(parent, dead ? CK3WanguoTheme.ColBookPaperAlt : CK3WanguoTheme.ColBookPaperLight, accent, flexW: 1f);
            RectTransform row = CreateHRow(card, 8f);
            CreateActorPortraitBox(row, live, m, m.ActorId, portraitSize, clickableInspect: true);

            RectTransform info = CreateVCol(row, 2f, flexW: 1f);
            RectTransform nameRow = CreateHRow(info, 5f);
            CreateText(nameRow, m.Name ?? "族人", 13, dead ? CK3WanguoTheme.ColBookInkMuted : CK3WanguoTheme.ColBookInk, TextAnchor.MiddleLeft, bold: true);
            if (!string.IsNullOrEmpty(roleLbl)) CreateStatusBadge(nameRow, roleLbl, dead ? CK3WanguoTheme.ColBookInkDim : CK3WanguoTheme.ColBookRubric);
            CreateFlexSpacer(nameRow);

            if (showReign && m.ReignFromYear > 0)
            {
                string reignStr = m.ReignToYear > 0
                    ? string.Format("在位：第{0}—{1}年", m.ReignFromYear, m.ReignToYear)
                    : string.Format("在位：第{0}年—今", m.ReignFromYear);
                CreateText(info, string.Format("{0} · {1}", string.IsNullOrEmpty(m.RealmName) ? "领国" : m.RealmName, reignStr),
                    11, CK3WanguoTheme.ColBookInkBody, TextAnchor.MiddleLeft);
            }

            if (dead)
            {
                string dCause = string.IsNullOrEmpty(m.DeathCauseZh) ? "卒" : m.DeathCauseZh;
                CreateText(info, string.Format("第{0}—{1}年 · 享年 {2} 岁 · {3}{4}",
                    m.BirthYear, m.DeathYear > 0 ? m.DeathYear : Date.getCurrentYear(), m.FinalAge, dCause,
                    m.Kills > 0 ? (" · 斩敌 " + m.Kills) : string.Empty),
                    10, CK3WanguoTheme.ColBookInkDim, TextAnchor.MiddleLeft);
            }
            else
            {
                int age = live != null ? live.getAge() : m.FinalAge;
                int kills = live != null ? live.data.kills : m.Kills;
                CreateText(info, string.Format("龄 {0} 岁{1} · 点击头像可游戏内定位观察",
                    age, kills > 0 ? (" · 斩敌 " + kills) : string.Empty),
                    10, CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleLeft);
            }

            if (showReign && m.RealmId > 0L)
            {
                long capRid = m.RealmId;
                CreateBtn(info, "▸ " + (string.IsNullOrEmpty(m.RealmName) ? "查阅国家 Wiki" : m.RealmName), 116f, 20f, false, false, () => OpenNationWiki(capRid));
            }
        }

        private void InspectActorFromWiki(Actor actor)
        {
            if (actor == null || !actor.isAlive() || actor.isRekt()) return;
            Close();
            FocusCameraAt(actor.current_position.x, actor.current_position.y);
            SelectedUnit.select(actor);
            ScrollWindow.showWindow("unit");
        }

        private static string FormatDynastyRoleLabel(int roleFlags, bool isHead)
        {
            if ((roleFlags & CK3DynastySystem.RoleFounder) != 0) return "始祖";
            if ((roleFlags & CK3DynastySystem.RoleKing) != 0) return "君主";
            if (isHead) return "家主";
            if ((roleFlags & CK3DynastySystem.RoleLeader) != 0) return "城主";
            if ((roleFlags & CK3DynastySystem.RoleWarrior) != 0) return "统帅";
            if ((roleFlags & CK3DynastySystem.RoleWise) != 0) return "贤者";
            if ((roleFlags & CK3DynastySystem.RoleChief) != 0) return "族老";
            return "族人";
        }

        private static Color ParseHexColorOrFallback(string hex, Color fallback)
        {
            if (string.IsNullOrEmpty(hex)) return fallback;
            Color parsed;
            string s = hex.StartsWith("#", StringComparison.Ordinal) ? hex : ("#" + hex);
            return ColorUtility.TryParseHtmlString(s, out parsed) ? parsed : fallback;
        }

        /// <summary>
        /// 通用 WorldBox 像素小人 Actor 头像框助手：
        /// 活人彩色（君主金框/城主统帅翠框/普通铜金框，点击可关窗定位并打开 WorldBox 原版 UnitWindow），
        /// 已故黑白灰度（冷灰石框 #5A6064 + 暗灰底 #171A1C + 右下角「殁」角标）。
        /// </summary>
        private RectTransform CreateActorPortraitBox(Transform parent, Actor liveActor, DynastyMemberRecord rec, long fallbackActorId, float size, bool clickableInspect)
        {
            Actor resolvedLive = liveActor;
            long aid = resolvedLive != null ? resolvedLive.id : (rec != null && rec.ActorId > 0L ? rec.ActorId : fallbackActorId);
            if (resolvedLive == null && aid > 0L) resolvedLive = CK3DynastySystem.TryFindLiveActor(aid);
            if (resolvedLive != null && (!resolvedLive.isAlive() || resolvedLive.isRekt())) resolvedLive = null;

            bool isDead;
            Sprite sp;
            if (resolvedLive != null || rec != null)
                sp = CK3PixelPortraitHelper.GetActorPortraitSprite(resolvedLive, rec, out isDead);
            else if (aid > 0L)
                sp = CK3PixelPortraitHelper.GetActorPortraitByActorId(aid, out isDead);
            else
            {
                sp = null;
                isDead = true;
            }

            int roleFlags = rec != null ? rec.RoleFlags : 0;
            if (resolvedLive != null)
            {
                if (resolvedLive.isKing()) roleFlags |= CK3DynastySystem.RoleKing;
                else if (resolvedLive.isCityLeader()) roleFlags |= CK3DynastySystem.RoleLeader;
            }
            return CreateActorPortraitBoxDirect(parent, sp, isDead, roleFlags, resolvedLive, size, clickableInspect);
        }

        private RectTransform CreateActorPortraitBoxDirect(Transform parent, Sprite portraitSp, bool isDead, int roleFlags, Actor liveActor, float size, bool clickableInspect)
        {
            bool canClick = clickableInspect && !isDead && liveActor != null && liveActor.isAlive() && !liveActor.isRekt();
            GameObject go = canClick
                ? new GameObject("ActorPortraitBox", typeof(RectTransform), typeof(Image), typeof(Outline), typeof(Button), typeof(LayoutElement))
                : new GameObject("ActorPortraitBox", typeof(RectTransform), typeof(Image), typeof(Outline), typeof(LayoutElement));
            go.transform.SetParent(parent, false);

            Color bgCol;
            Color rimCol;
            if (isDead)
            {
                bgCol = new Color(0.84f, 0.80f, 0.71f, 0.98f);  // aged sepia paper
                rimCol = new Color(0.48f, 0.43f, 0.36f, 1f);    // weathered stone-brown border
            }
            else if ((roleFlags & CK3DynastySystem.RoleKing) != 0)
            {
                bgCol = CK3WanguoTheme.ColBookPaperWarm;
                rimCol = CK3WanguoTheme.ColBookGoldInk;
            }
            else if ((roleFlags & (CK3DynastySystem.RoleLeader | CK3DynastySystem.RoleWarrior | CK3DynastySystem.RoleChief)) != 0)
            {
                bgCol = CK3WanguoTheme.ColBookPaperLight;
                rimCol = CK3WanguoTheme.ColBookJadeInk;
            }
            else
            {
                bgCol = CK3WanguoTheme.ColBookPaperLight;
                rimCol = CK3WanguoTheme.ColBookLineStrong;
            }

            Image bg = go.GetComponent<Image>();
            bg.sprite = CK3WanguoTheme.SpriteWhite;
            bg.color = bgCol;
            bg.raycastTarget = canClick;

            Outline ol = go.GetComponent<Outline>();
            ol.effectColor = rimCol;
            ol.effectDistance = new Vector2(1.2f, -1.2f);

            LayoutElement le = go.GetComponent<LayoutElement>();
            le.minWidth = size; le.preferredWidth = size;
            le.minHeight = size; le.preferredHeight = size;
            le.flexibleWidth = 0f; le.flexibleHeight = 0f;

            if (portraitSp != null)
            {
                GameObject imgGo = new GameObject("Sprite", typeof(RectTransform), typeof(Image));
                imgGo.transform.SetParent(go.transform, false);
                RectTransform irt = imgGo.GetComponent<RectTransform>();
                irt.anchorMin = Vector2.zero; irt.anchorMax = Vector2.one;
                irt.offsetMin = new Vector2(2f, 2f); irt.offsetMax = new Vector2(-2f, -2f);
                Image pImg = imgGo.GetComponent<Image>();
                pImg.sprite = portraitSp;
                pImg.color = isDead ? new Color(0.82f, 0.78f, 0.72f, 0.94f) : Color.white;
                pImg.preserveAspect = true;
                pImg.raycastTarget = false;
            }
            else
            {
                Text ph = CreateText(go.transform, isDead ? "故" : "像", size >= 40f ? 12 : 10, isDead ? CK3WanguoTheme.ColBookInkDim : CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleCenter);
                RectTransform prt = ph.GetComponent<RectTransform>();
                prt.anchorMin = Vector2.zero; prt.anchorMax = Vector2.one;
                prt.offsetMin = Vector2.zero; prt.offsetMax = Vector2.zero;
            }

            // Dead corner cinnabar seal 「殁」
            if (isDead)
            {
                GameObject tagGo = new GameObject("DeadTag", typeof(RectTransform), typeof(Image));
                tagGo.transform.SetParent(go.transform, false);
                RectTransform trt = tagGo.GetComponent<RectTransform>();
                trt.anchorMin = new Vector2(1f, 0f);
                trt.anchorMax = new Vector2(1f, 0f);
                trt.pivot = new Vector2(1f, 0f);
                float tagSz = size >= 40f ? 15f : 13f;
                trt.anchoredPosition = new Vector2(-1f, 1f);
                trt.sizeDelta = new Vector2(tagSz, tagSz);
                Image tBg = tagGo.GetComponent<Image>();
                tBg.sprite = CK3WanguoTheme.SpriteBookSeal;
                tBg.type = Image.Type.Sliced;
                tBg.color = Color.white;
                tBg.raycastTarget = false;
                Text tt = CreateText(tagGo.transform, "殁", size >= 40f ? 9 : 8, CK3WanguoTheme.ColBookSealInk, TextAnchor.MiddleCenter, bold: true);
                RectTransform ttRt = tt.GetComponent<RectTransform>();
                ttRt.anchorMin = Vector2.zero; ttRt.anchorMax = Vector2.one;
                ttRt.offsetMin = Vector2.zero; ttRt.offsetMax = Vector2.zero;
            }

            if (canClick)
            {
                Actor capActor = liveActor;
                Button btn = go.GetComponent<Button>();
                btn.targetGraphic = bg;
                ColorBlock cb = btn.colors;
                cb.normalColor = Color.white;
                cb.highlightedColor = new Color(1.07f, 1.05f, 1.01f, 1f);
                cb.pressedColor = new Color(0.88f, 0.85f, 0.78f, 1f);
                btn.colors = cb;
                btn.onClick.AddListener(() =>
                {
                    if (capActor == null || !capActor.isAlive() || capActor.isRekt()) return;
                    Close();
                    FocusCameraAt(capActor.current_position.x, capActor.current_position.y);
                    SelectedUnit.select(capActor);
                    ScrollWindow.showWindow("unit");
                });
            }

            return go.GetComponent<RectTransform>();
        }

        // =====================================================================
        // MODULE 1: 体制 · 法理 · 头衔 · 宗藩拓扑 大窗
        // =====================================================================

        private void BuildGovernanceModule()
        {
            Kingdom k = GetFocusLiveKingdom() ?? ResolveFallbackKingdom();
            if (k != null) _focusRealmId = k.id;
            _headerTitle.text = k != null ? ("体制 · 法理 · 头衔 · 拓扑 — " + k.name) : "体制与法理总览";

            CreateSubTab(_subTabRow, "体制改革", _subTab == GovSubReform, () => { _subTab = GovSubReform; RebuildModal(); });
            CreateSubTab(_subTabRow, "法理头衔", _subTab == GovSubDeJure, () => { _subTab = GovSubDeJure; RebuildModal(); });
            CreateSubTab(_subTabRow, "创立与篡夺", _subTab == GovSubTitles, () => { _subTab = GovSubTitles; RebuildModal(); });
            CreateSubTab(_subTabRow, "宗藩拓扑", _subTab == GovSubTopology, () => { _subTab = GovSubTopology; RebuildModal(); });
            CreateFlexSpacer(_subTabRow);
            if (k != null)
            {
                Kingdom capK = k;
                CreateBtn(_subTabRow, "◆ 地图选国", 92f, 28f, false, false, () =>
                {
                    Close();
                    CK3MapPickerSystem.BeginPickKingdom("选择要查看体制的王国", (p) => OpenGovernance(p), () => OpenGovernance(capK));
                });
                CreateBtn(_subTabRow, "国家 Wiki", 84f, 28f, false, false, () => OpenNationWiki(capK.id));
                CreateBtn(_subTabRow, "扮演此国", 84f, 28f, true, false, () => { CK3LordPlaySystem.AssumeControlOfKingdom(capK); Close(); });
            }

            if (k == null)
            {
                RectTransform eCol = CreateScrollColumn(_bodyHost, 1f, 0f, 8f);
                CreateText(eCol, "当前地图暂无存活文明王国。", 14, CK3WanguoTheme.ColMuted, TextAnchor.MiddleCenter);
                return;
            }

            if (_subTab == GovSubReform) BuildGovReformBody(k);
            else if (_subTab == GovSubDeJure) BuildGovDeJureBody(k);
            else if (_subTab == GovSubTitles) BuildGovTitlesBody(k);
            else BuildGovTopologyBody(k);
        }

        private void BuildGovReformBody(Kingdom k)
        {
            KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
            int curGov = info != null ? info.Gov : CK3InstitutionSystem.GovFeudal;
            int curAuth = info != null ? info.CrownAuth : 1;
            int curSucc = info != null ? info.SuccLaw : CK3InstitutionSystem.SuccPartition;
            int curArch = CK3InstitutionSystem.GetKingdomArchStyle(k);
            int curTier = info != null ? info.Tier : CK3InstitutionSystem.TierKingdom;
            int gold = (k.hasKing() && k.king != null) ? k.king.data.money : 0;
            Actor ruler = CK3PersonalDiplomacySystem.GetRulerOf(k);
            string rulerStr = ruler != null ? ruler.getName() : "摄政议会";

            RectTransform left = CreateScrollColumn(_bodyHost, 0.58f, 0f, 10f);
            RectTransform right = CreateScrollColumn(_bodyHost, 0.42f, 0f, 10f, goldBorder: true);

            // Top Hero Overview Card with 60x40 HD Flag + 42x42 Crest + Ruler & Core Effects
            RectTransform hero = CreateAccentedCard(left, CK3WanguoTheme.ColPanel2, CK3WanguoTheme.ColGold);
            RectTransform hdr = CreateHRow(hero, 10f);
            CreateFramedFlag(hdr, CK3NationalFlagSystem.GetFlagSprite(k), 60f, 40f);
            Sprite crest = CK3HeraldryBannerAssets.GetKingdomCrestSprite(k);
            if (crest != null) CreateFlagImage(hdr, crest, 42f, 42f);
            RectTransform hMeta = CreateVCol(hdr, 2f, flexW: 1f);
            RectTransform hTitleRow = CreateHRow(hMeta, 6f);
            CreateText(hTitleRow, CK3InstitutionSystem.GetRealmEffectiveTitleDisplay(k), 16, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, useDisplayFont: true, bold: true);
            CreateStatusBadge(hTitleRow, CK3InstitutionSystem.TierLabel(curTier), TierBadgeColor(curTier));
            CreateStatusBadge(hTitleRow, CK3InstitutionSystem.GovLabel(curGov), CK3WanguoTheme.ColAzure);
            CreateFlexSpacer(hTitleRow);
            CreateText(hMeta, string.Format("当朝君主：{0}  ·  王权 Lv.{1}  ·  继承：{2}  ·  文明：{3}",
                rulerStr, curAuth, CK3InstitutionSystem.SuccLabel(curSucc), CK3NationWikiSystem.CivCircleLabel(curArch)), 12, CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft);
            CreateText(hMeta, string.Format("天命 {0}/100  ·  直辖 {1}/{2} 城  ·  封臣 {3} 国  ·  王室私库 {4} 金  ·  常备兵 {5}",
                info != null ? info.Mandate : 65, k.countCities(), k.getMaxCities(), CK3TributarySystem.CountTributaries(k), gold, k.countTotalWarriors()),
                11, CK3WanguoTheme.ColMuted, TextAnchor.MiddleLeft);

            // 7 Governments — High-Density 2-Column Comparison Cards
            RectTransform gBox = CreateSectionPanel(left, "■ 政体改革（7 大政体核心直辖 · 税收 · 兵役 · 天命特性）");
            for (int r = 0; r < 7; r += 2)
            {
                RectTransform row = CreateHRow(gBox, 6f);
                for (int g = r; g < Math.Min(7, r + 2); g++)
                {
                    int capG = g;
                    bool isCur = curGov == g;
                    RectTransform gc = CreateAccentedCard(row, isCur ? new Color(0.18f, 0.16f, 0.09f, 0.96f) : CK3WanguoTheme.ColPanel2,
                        isCur ? CK3WanguoTheme.ColGold : CK3WanguoTheme.ColLineBrass, flexW: 1f);
                    RectTransform gh = CreateHRow(gc, 6f);
                    CreateText(gh, CK3InstitutionSystem.GovLabel(g), 13, isCur ? CK3WanguoTheme.ColGold : CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft, bold: true)
                        .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                    CreateBtn(gh, isCur ? "当前政体" : "改制", 62f, 22f, isCur, false, () =>
                    {
                        CK3InstitutionSystem.GodSetGovernment(k, capG, true);
                        ShowToast("政体已改制为：" + CK3InstitutionSystem.GovLabel(capG));
                        RebuildModal();
                    });
                    CreateText(gc, GovCardSummary(g), 11, CK3WanguoTheme.ColMuted, TextAnchor.UpperLeft);
                }
                if (r + 1 >= 7) CreateFlexSpacer(row);
            }

            // Crown Authority Lv 0..3
            RectTransform aBox = CreateSectionPanel(left, "■ 王权等级（Lv.0 自治 — Lv.3 绝对集权）");
            RectTransform aRow = CreateHRow(aBox, 6f);
            string[] authNames = { "Lv.0 封臣自治", "Lv.1 有限王权", "Lv.2 高度集权", "Lv.3 绝对王权" };
            for (int lv = 0; lv <= 3; lv++)
            {
                int capLv = lv;
                CreateBtn(aRow, authNames[lv], 0f, 28f, curAuth == lv, false, () =>
                {
                    CK3InstitutionSystem.GodSetCrownAuthority(k, capLv);
                    ShowToast("王权等级已调整为 " + authNames[capLv]);
                    RebuildModal();
                }, flexW: 1f);
            }

            // 8 Succession Laws + Live Heir Lineup & Partition Preview!
            RectTransform sBox = CreateSectionPanel(left, "■ 继承法度（8 大法度 · 法定储君与裂土预览）");
            for (int r = 0; r < CK3InstitutionSystem.SuccLawCount; r += 4)
            {
                RectTransform row = CreateHRow(sBox, 6f);
                for (int s = r; s < Math.Min(CK3InstitutionSystem.SuccLawCount, r + 4); s++)
                {
                    int capS = s;
                    CreateBtn(row, CK3InstitutionSystem.SuccLabel(s), 0f, 26f, curSucc == s, false, () =>
                    {
                        CK3InstitutionSystem.GodSetSuccessionLaw(k, capS);
                        ShowToast("继承法已调整为：" + CK3InstitutionSystem.SuccLabel(capS));
                        RebuildModal();
                    }, flexW: 1f);
                }
            }
            SuccessionPreviewResult sPrev = CK3SuccessionPatches.ComputeSuccessionPreview(k, 3);
            if (sPrev != null)
            {
                CreateText(sBox, string.Format("规则：{0}  ·  实效：{1}", sPrev.RuleDescZh, sPrev.EffectBuffZh),
                    11, CK3WanguoTheme.ColMuted, TextAnchor.MiddleLeft);
                if (sPrev.WillPartition)
                {
                    CreateText(sBox, string.Format("⚠ 裂土预警：新君即位时将有 {0} 座外围城邑按法度分封/裂出（提升王权或改行长子/举荐可避免）", sPrev.PartitionCityCount),
                        11, CK3WanguoTheme.ColWarn, TextAnchor.MiddleLeft, bold: true);
                }
                for (int hi = 0; hi < sPrev.Candidates.Count; hi++)
                {
                    HeirCandidateInfo hc = sPrev.Candidates[hi];
                    if (hc == null) continue;
                    RectTransform hr = CreateTableRow(sBox, hi);
                    string rankTag = hc.IsDesignated ? "★储" : ("#" + hc.Rank);
                    string cityTag = hc.InheritedCities != null && hc.InheritedCities.Count > 0
                        ? string.Format(" · 承{0}城", hc.InheritedCities.Count)
                        : string.Empty;
                    CreateText(hr, string.Format("<color=#D3B26A>[{0}]</color> {1}  <color=#A3AEA6>{2}{3}</color>",
                        rankTag, hc.Name, hc.ReasonZh, cityTag),
                        11, hi == 0 ? CK3WanguoTheme.ColGold : CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft)
                        .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                    if (hc.Actor != null && hc.Actor.isAlive())
                    {
                        Actor capActor = hc.Actor;
                        bool isDes = hc.IsDesignated;
                        CreateBtn(hr, isDes ? "取消钦定" : "钦定储君", 64f, 22f, isDes, false, () =>
                        {
                            string dm;
                            CK3SuccessionPatches.TrySetDesignatedHeir(k, isDes ? null : capActor, out dm);
                            ShowToast(dm);
                            RebuildModal();
                        });
                        CreateBtn(hr, "定位", 40f, 22f, false, false, () =>
                        {
                            if (capActor != null && capActor.isAlive())
                            {
                                Close();
                                ActionLibrary.openUnitWindow(capActor);
                            }
                        });
                    }
                }
                CreateBtn(sBox, "◆ 切换至继承分割预览地图图层", 0f, 24f, CK3InstitutionSystem.ActiveCustomMode == CustomMapMode.SuccessionPreview, false, () =>
                {
                    if (CK3InstitutionSystem.ActiveCustomMode != CustomMapMode.SuccessionPreview)
                        CK3InstitutionSystem.ToggleSuccessionPreviewMode();
                    Close();
                });
            }

            // 8 Arch Styles
            RectTransform arBox = CreateSectionPanel(left, "■ 建筑文明体系（同步 3D 城建与国旗制式）");
            for (int r = 0; r < CK3InstitutionSystem.ArchStyleCount; r += 4)
            {
                RectTransform row = CreateHRow(arBox, 6f);
                for (int a = r; a < Math.Min(CK3InstitutionSystem.ArchStyleCount, r + 4); a++)
                {
                    int capA = a;
                    CreateBtn(row, CK3NationWikiSystem.CivCircleLabel(a), 0f, 26f, curArch == a, false, () =>
                    {
                        CK3InstitutionSystem.GodSetArchStyle(k, capA);
                        CK3NationalFlagSystem.InvalidateFlag(k);
                        ShowToast("文明体系已切换为：" + CK3NationWikiSystem.CivCircleLabel(capA));
                        RebuildModal();
                    }, flexW: 1f);
                }
            }

            // Right Column: Breakdowns & Domain Actions
            CreateText(right, "■ 天命年度变动拆解", 13, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, bold: true);
            RenderBreakdownList(right, CK3LordPlaySystem.GetMandateBreakdown(k));
            CK3WanguoTheme.CreateFadingRule(right);

            CreateText(right, "■ 直辖城邑上限拆解", 13, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, bold: true);
            RenderBreakdownList(right, CK3LordPlaySystem.GetCityCapBreakdown(k));
            CK3WanguoTheme.CreateFadingRule(right);

            CreateText(right, "■ 王室财政收支拆解", 13, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, bold: true);
            RenderBreakdownList(right, CK3LordPlaySystem.GetTreasuryBreakdown(k));
            CK3WanguoTheme.CreateFadingRule(right);

            RectTransform dBtns = CreateHRow(right, 6f);
            CreateBtn(dBtns, "分封超额直辖", 0f, 28f, k.countCities() > k.getMaxCities(), false, () =>
            {
                string m; CK3TributarySystem.ReleaseExcessDomainAsVassals(k, 16, out m); ShowToast(m); RebuildModal();
            }, flexW: 1f);
            CreateBtn(dBtns, "收回封臣领地", 0f, 28f, false, false, () =>
            {
                string m; CK3TributarySystem.TryReclaimVassalLand(k, null, out m); ShowToast(m); RebuildModal();
            }, flexW: 1f);
        }

        private void BuildGovDeJureBody(Kingdom k)
        {
            if (_titleTier < CK3InstitutionSystem.TierCounty || _titleTier > CK3InstitutionSystem.TierHegemony)
                _titleTier = CK3InstitutionSystem.TierKingdom;
            int cnt = CK3InstitutionSystem.GetDeJureTitleCount(_titleTier);
            if (_titleIdx < 0 || _titleIdx >= cnt)
            {
                KingdomInstitution ki = CK3InstitutionSystem.GetInfo(k);
                _titleIdx = (ki != null && _titleTier == CK3InstitutionSystem.TierKingdom && ki.CoreKingdom >= 0) ? ki.CoreKingdom : (cnt > 0 ? 0 : -1);
            }
            DeJureTitle title = CK3InstitutionSystem.GetDeJureTitle(_titleTier, _titleIdx);

            RectTransform left = CreateScrollColumn(_bodyHost, 0.56f, 0f, 8f);
            RectTransform right = CreateScrollColumn(_bodyHost, 0.44f, 0f, 8f, goldBorder: true);

            // Tier selector row (Marquessate / Duchy / Kingdom / Empire / Hegemony)
            RectTransform tRow = CreateHRow(left, 5f);
            for (int t = CK3InstitutionSystem.TierMarquessate; t <= CK3InstitutionSystem.TierHegemony; t++)
            {
                int capT = t;
                int tCnt = CK3InstitutionSystem.GetDeJureTitleCount(t);
                CreateBtn(tRow, string.Format("{0} ({1})", CK3InstitutionSystem.TierLabel(t), tCnt), 0f, 26f, _titleTier == t, false, () => { _titleTier = capT; _titleIdx = 0; RebuildModal(); }, flexW: 1f);
            }

            if (title == null)
            {
                CreateText(left, "当前阶位暂无法理头衔。", 13, CK3WanguoTheme.ColMuted, TextAnchor.MiddleLeft);
            }
            else
            {
                bool canCreate, canUsurp, canPrimary, canDestroy;
                int myPct, myLow, needLow, rewardM, lossM;
                string status;
                CK3InstitutionSystem.EvaluateTitleAction(k, _titleTier, _titleIdx, out canCreate, out canUsurp, out canPrimary, out canDestroy,
                    out myPct, out myLow, out needLow, out rewardM, out lossM, out status);

                Kingdom holderK = (!title.Destroyed && title.HolderId > 0L) ? GetLiveKingdom(title.HolderId) : null;
                Sprite holderFlag = (!title.Destroyed && title.HolderId > 0L) ? GetRealmFlagSprite(title.HolderId, holderK) : null;
                Sprite holderCrest = holderK != null ? CK3HeraldryBannerAssets.GetKingdomCrestSprite(holderK) : null;
                int dirC, vasC, totC;
                CountTitleDirectAndVassalCities(k, _titleTier, _titleIdx, out dirC, out vasC, out totC);
                int needPct = _titleTier <= CK3InstitutionSystem.TierDuchy ? 40 : 50;

                // Title Hero Card with 72x48 Holder HD Flag + Crest + Lineage + Progress
                RectTransform hero = CreateAccentedCard(left, CK3WanguoTheme.ColPanel2, TierBadgeColor(_titleTier));
                RectTransform heroRow = CreateHRow(hero, 10f);
                if (holderFlag != null) CreateFramedFlag(heroRow, holderFlag, 72f, 48f);
                else CreateVacantEmblemBox(heroRow, 72f, 48f, "虚位");
                if (holderCrest != null) CreateFlagImage(heroRow, holderCrest, 48f, 48f);

                RectTransform heroMeta = CreateVCol(heroRow, 3f, flexW: 1f);
                RectTransform htRow = CreateHRow(heroMeta, 6f);
                CreateText(htRow, title.Display ?? "法理头衔", 19, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, useDisplayFont: true, bold: true);
                CreateStatusBadge(htRow, CK3InstitutionSystem.TierLabel(_titleTier), TierBadgeColor(_titleTier));
                CreateFlexSpacer(htRow);
                if (holderK != null)
                {
                    long hid = holderK.id;
                    CreateBtn(htRow, "持有国 Wiki", 84f, 22f, false, false, () => OpenNationWiki(hid));
                }
                CreateText(heroMeta, string.Format("现任持有者：{0}  ·  在位君主：{1}  ·  始第 {2} 年",
                    (!title.Destroyed && !string.IsNullOrEmpty(title.HolderName)) ? title.HolderName : "虚位以待",
                    (!title.Destroyed && !string.IsNullOrEmpty(title.HolderRulerName)) ? title.HolderRulerName : "-",
                    title.HolderSinceYear > 0 ? title.HolderSinceYear : 1), 12, CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft);

                string lineage = BuildDeJureLineageText(_titleTier, _titleIdx);
                CreateText(heroMeta, "法理层级链：" + lineage, 11, CK3WanguoTheme.ColMuted, TextAnchor.MiddleLeft);

                CreateText(hero, string.Format("{0} 实控进度：{1}%（需 ≥{2}% · 辖城 {3}/{4}，直辖 {5} + 封臣 {6} · 下级头衔 {7}/{8}）",
                    k.name, myPct, needPct, dirC + vasC, totC, dirC, vasC, myLow, needLow),
                    12, myPct >= needPct ? CK3WanguoTheme.ColGood : CK3WanguoTheme.ColWarn, TextAnchor.MiddleLeft, bold: true);
                CreateProgressBar(hero, Mathf.Clamp01(myPct / 100f), myPct >= needPct ? CK3WanguoTheme.ColGood : CK3WanguoTheme.ColGold, 7f);
                if (_titleTier == CK3InstitutionSystem.TierMarquessate && title.TotalChildCount > 0)
                {
                    Color emCol = title.IsEmergentReady ? CK3WanguoTheme.ColGood : CK3WanguoTheme.ColWarn;
                    CreateText(hero, string.Format("大城/侯国筹建进度：已建伯国 {0}/{1}（{2}）",
                        title.BuiltChildCount, title.TotalChildCount, title.IsEmergentReady ? "已正式涌现确立" : "筹建中，建齐全部伯国后确立"),
                        12, emCol, TextAnchor.MiddleLeft, bold: true);
                    CreateProgressBar(hero, Mathf.Clamp01((float)title.BuiltChildCount / Math.Max(1, title.TotalChildCount)), emCol, 6f);
                }
                if (!string.IsNullOrEmpty(status)) CreateText(hero, status, 11, CK3WanguoTheme.ColMuted, TextAnchor.MiddleLeft);

                // Superior jump + Action Buttons
                RectTransform act = CreateHRow(left, 6f);
                if (title.Parent >= 0 && _titleTier < CK3InstitutionSystem.TierHegemony)
                {
                    int pTier = _titleTier + 1, pIdx = title.Parent;
                    DeJureTitle pt = CK3InstitutionSystem.GetDeJureTitle(pTier, pIdx);
                    if (pt != null && pt.Named)
                        CreateBtn(act, "↑ 上级：" + pt.Display, 0f, 26f, false, false, () => { _titleTier = pTier; _titleIdx = pIdx; RebuildModal(); }, flexW: 1f);
                }
                if (canCreate)
                    CreateBtn(act, string.Format("创立头衔(+{0}天命)", rewardM), 0f, 26f, true, false, () => { string m; CK3InstitutionSystem.CreateDeJureTitle(k, _titleTier, _titleIdx, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
                if (canUsurp)
                    CreateBtn(act, string.Format("篡夺头衔(+{0}天命)", rewardM), 0f, 26f, false, true, () => { string m; CK3InstitutionSystem.UsurpDeJureTitle(k, _titleTier, _titleIdx, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
                if (canPrimary)
                    CreateBtn(act, "设为主头衔", 0f, 26f, true, false, () => { string m; CK3InstitutionSystem.SetPrimaryTitle(k, _titleTier, _titleIdx, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
                if (canDestroy)
                    CreateBtn(act, string.Format("销毁(-{0}天命)", lossM), 0f, 26f, false, true, () => { string m; CK3InstitutionSystem.DestroyDeJureTitle(k, _titleTier, _titleIdx, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);

                // Subordinate De Jure Titles (with holder mini flags 24x16)
                if (_titleTier > CK3InstitutionSystem.TierCounty)
                {
                    List<int> subIds = CK3InstitutionSystem.GetChildDeJureIndices(_titleTier, _titleIdx);
                    if (subIds != null && subIds.Count > 0)
                    {
                        int childTier = _titleTier - 1;
                        RectTransform subSec = CreateSectionPanel(left, string.Format("■ 下辖法理{0}（共 {1} 项）", CK3InstitutionSystem.TierLabel(childTier), subIds.Count));
                        for (int i = 0; i < Math.Min(subIds.Count, 12); i++)
                        {
                            int sIdx = subIds[i];
                            DeJureTitle st = CK3InstitutionSystem.GetDeJureTitle(childTier, sIdx);
                            if (st == null || !st.Named) continue;
                            RectTransform sr = CreateTableRow(subSec, i);
                            Sprite sf = (!st.Destroyed && st.HolderId > 0L) ? GetRealmFlagSprite(st.HolderId) : null;
                            if (sf != null) CreateFramedFlag(sr, sf, 24f, 16f);
                            else CreateVacantEmblemBox(sr, 24f, 16f, "虚");
                            int capCT = childTier, capCI = sIdx;
                            CreateBtn(sr, st.Display, 0f, 22f, false, false, () => { _titleTier = capCT; _titleIdx = capCI; RebuildModal(); }, flexW: 1f);
                            CreateText(sr, (!st.Destroyed && !string.IsNullOrEmpty(st.HolderName)) ? st.HolderName : "虚位", 11, CK3WanguoTheme.ColMuted, TextAnchor.MiddleRight);
                        }
                    }
                }

                // De Jure Cities (each with controlling kingdom mini flag 24x16!)
                List<City> cities = CK3InstitutionSystem.GetCitiesInDeJureTitle(_titleTier, _titleIdx);
                RectTransform citySec = CreateSectionPanel(left, string.Format("■ 法理辖城实控清单（共 {0} 城）", cities != null ? cities.Count : 0));
                if (cities == null || cities.Count == 0)
                {
                    CreateText(citySec, "该法理区内暂未建城。", 12, CK3WanguoTheme.ColDim, TextAnchor.MiddleLeft);
                }
                else
                {
                    for (int i = 0; i < Math.Min(cities.Count, 18); i++)
                    {
                        City c = cities[i];
                        if (c == null || !c.isAlive()) continue;
                        RectTransform cr = CreateTableRow(citySec, i);
                        if (c.kingdom != null && c.kingdom.isAlive())
                            CreateFramedFlag(cr, CK3NationalFlagSystem.GetFlagSprite(c.kingdom), 24f, 16f);
                        else
                            CreateVacantEmblemBox(cr, 24f, 16f, "荒");
                        int cArmy = (c.army != null && c.army.isAlive() && c.army.units != null) ? c.army.units.Count : 0;
                        CreateText(cr, string.Format("{0}{1}  <color=#A3AEA6>{2} · 民{3} · 兵{4}</color>",
                            c.isCapitalCity() ? "★ " : string.Empty, c.name, c.kingdom != null ? c.kingdom.name : "无主", c.getPopulationPeople(), cArmy),
                            12, c.kingdom == k ? CK3WanguoTheme.ColGold : CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft)
                            .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                        Vector2 pos = c.city_center;
                        CreateBtn(cr, "定位", 46f, 22f, false, false, () => { FocusCameraAt(pos.x, pos.y); Close(); });
                    }
                }

                // Title Holder History Timeline
                RectTransform histSec = CreateSectionPanel(left, string.Format("■ 历任持有者史册（共 {0} 条记录）", title.History != null ? title.History.Count : 0));
                if (title.History == null || title.History.Count == 0)
                {
                    CreateText(histSec, "尚未录得头衔传承记录。", 12, CK3WanguoTheme.ColDim, TextAnchor.MiddleLeft);
                }
                else
                {
                    int shownH = 0;
                    for (int i = title.History.Count - 1; i >= 0 && shownH < 12; i--, shownH++)
                    {
                        TitleHistoryEntry he = title.History[i];
                        if (he == null) continue;
                        RectTransform hr = CreateTableRow(histSec, shownH);
                        Sprite hf = he.RealmId > 0L ? GetRealmFlagSprite(he.RealmId) : null;
                        if (hf != null) CreateFramedFlag(hr, hf, 24f, 16f);
                        CreateText(hr, string.Format("<color=#D3B26A>第{0}年</color> [{1}] {2}（{3}）",
                            he.Year, he.ReasonZh ?? "更替", he.RealmName ?? "-", he.RulerName ?? "-"),
                            12, CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft).gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                        if (he.RealmId > 0L)
                        {
                            long hrid = he.RealmId;
                            CreateBtn(hr, "Wiki", 44f, 20f, false, false, () => OpenNationWiki(hrid));
                        }
                    }
                }
            }

            // Right Column: World De Jure Directory (every row with 24x16 Holder Mini Flag + Control %)
            CreateText(right, string.Format("■ 世界{0}法理总览（共 {1} 项）", CK3InstitutionSystem.TierLabel(_titleTier), cnt), 13, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, bold: true);
            CK3WanguoTheme.CreateFadingRule(right);
            int dirShown = 0;
            for (int i = 0; i < cnt && dirShown < 48; i++)
            {
                DeJureTitle dt = CK3InstitutionSystem.GetDeJureTitle(_titleTier, i);
                if (dt == null || !dt.Named) continue;
                int capI = i;
                bool sel = i == _titleIdx;
                RectTransform tr = CreateTableRow(right, dirShown++, sel ? new Color(0.24f, 0.20f, 0.10f, 0.96f) : (Color?)null);
                Sprite df = (!dt.Destroyed && dt.HolderId > 0L) ? GetRealmFlagSprite(dt.HolderId) : null;
                if (df != null) CreateFramedFlag(tr, df, 24f, 16f);
                else CreateVacantEmblemBox(tr, 24f, 16f, "虚");
                CreateBtn(tr, (sel ? "▸ " : string.Empty) + dt.Display, 0f, 24f, sel, false, () => { _titleIdx = capI; RebuildModal(); }, flexW: 1f);
                string hStr = (!dt.Destroyed && !string.IsNullOrEmpty(dt.HolderName))
                    ? string.Format("{0} ({1}%)", dt.HolderName, dt.ControlPercent)
                    : "虚位以待";
                CreateText(tr, hStr, 11, dt.HolderId == k.id ? CK3WanguoTheme.ColGold : CK3WanguoTheme.ColMuted, TextAnchor.MiddleRight);
            }
        }

        private void BuildGovTitlesBody(Kingdom k)
        {
            KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
            int curTier = info != null ? info.Tier : CK3InstitutionSystem.TierKingdom;
            int curGov = info != null ? info.Gov : CK3InstitutionSystem.GovFeudal;
            int gold = (k.hasKing() && k.king != null) ? k.king.data.money : 0;
            int prestige = (CK3LordPlaySystem.IsActive && CK3LordPlaySystem.GetPlayerKingdom() == k)
                ? CK3LordPlaySystem.Prestige
                : ((info != null ? info.Mandate : 65) * 4);
            List<Kingdom> vassals = CK3TributarySystem.GetVassals(k);
            int vassalCities = 0;
            for (int i = 0; i < vassals.Count; i++)
                if (vassals[i] != null && vassals[i].isAlive()) vassalCities += vassals[i].countCities();

            List<TitleListItem> heldList = CK3InstitutionSystem.GetHeldTitlesForKingdom(k);
            List<TitleListItem> avail = CK3InstitutionSystem.GetCreatableOrUsurpableTitlesForKingdom(k);

            RectTransform left = CreateScrollColumn(_bodyHost, 0.50f, 0f, 8f);
            RectTransform right = CreateScrollColumn(_bodyHost, 0.50f, 0f, 8f, goldBorder: true);

            // =================================================================
            // LEFT COLUMN: Realm Title Overview + Held Titles + Direct County Cities
            // =================================================================
            RectTransform ovCard = CreateAccentedCard(left, CK3WanguoTheme.ColPanel2, CK3WanguoTheme.ColGold);
            RectTransform ovRow = CreateHRow(ovCard, 10f);
            CreateFramedFlag(ovRow, CK3NationalFlagSystem.GetFlagSprite(k), 64f, 42f);
            Sprite crest = CK3HeraldryBannerAssets.GetKingdomCrestSprite(k);
            if (crest != null) CreateFlagImage(ovRow, crest, 42f, 42f);
            RectTransform ovMeta = CreateVCol(ovRow, 2f, flexW: 1f);
            RectTransform ovTitleRow = CreateHRow(ovMeta, 6f);
            CreateText(ovTitleRow, CK3InstitutionSystem.GetRealmEffectiveTitleDisplay(k), 16, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, useDisplayFont: true, bold: true);
            CreateStatusBadge(ovTitleRow, CK3InstitutionSystem.TierLabel(curTier), TierBadgeColor(curTier));
            CreateStatusBadge(ovTitleRow, CK3InstitutionSystem.GovLabel(curGov), CK3WanguoTheme.ColAzure);
            CreateFlexSpacer(ovTitleRow);
            CreateText(ovMeta, string.Format("直辖 {0}/{1} 城 (+封臣 {2} 城 · 宗藩共 {3} 城)  ·  已持公以上头衔 {4} 项",
                k.countCities(), k.getMaxCities(), vassalCities, k.countCities() + vassalCities, heldList.Count),
                11, CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft);
            CreateText(ovMeta, string.Format("王室私库 {0} 金  ·  天命 {1}/100  ·  威望 {2}  ·  常备兵 {3}",
                gold, info != null ? info.Mandate : 65, prestige, k.countTotalWarriors()),
                11, CK3WanguoTheme.ColMuted, TextAnchor.MiddleLeft);

            // Held De Jure Titles (rich cards with 36x24 HD Flag + Lineage + Control Bar + History count)
            CreateText(left, string.Format("■ {0} 已持有法理头衔（共 {1} 项）", k.name, heldList.Count), 14, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, bold: true);
            CK3WanguoTheme.CreateFadingRule(left);
            if (heldList.Count == 0)
            {
                CreateText(left, "尚未正式创立公国及以上法理头衔；请于右栏创立或扩张实控领土。", 12, CK3WanguoTheme.ColDim, TextAnchor.MiddleLeft);
            }
            else
            {
                Sprite myFlag = CK3NationalFlagSystem.GetFlagSprite(k);
                for (int i = 0; i < heldList.Count; i++)
                {
                    TitleListItem item = heldList[i];
                    DeJureTitle dt = CK3InstitutionSystem.GetDeJureTitle(item.Tier, item.Index);
                    if (dt == null) continue;
                    int capT = item.Tier, capI = item.Index;
                    int dirC, vasC, totC;
                    CountTitleDirectAndVassalCities(k, item.Tier, item.Index, out dirC, out vasC, out totC);
                    int heldUnits, totalUnits;
                    int exactPct = CK3InstitutionSystem.GetKingdomControlInTitle(k.id, item.Tier, item.Index, out heldUnits, out totalUnits);
                    string lineage = BuildDeJureLineageText(item.Tier, item.Index);
                    int histCnt = dt.History != null ? dt.History.Count : 0;

                    RectTransform hc = CreateAccentedCard(left, item.IsPrimary ? new Color(0.18f, 0.16f, 0.09f, 0.96f) : CK3WanguoTheme.ColPanel2,
                        item.IsPrimary ? CK3WanguoTheme.ColGold : TierBadgeColor(item.Tier));
                    RectTransform hh = CreateHRow(hc, 6f);
                    CreateFramedFlag(hh, myFlag, 36f, 24f);
                    if (item.IsPrimary) CreateStatusBadge(hh, "主头衔", CK3WanguoTheme.ColGold);
                    CreateStatusBadge(hh, CK3InstitutionSystem.TierLabel(item.Tier), TierBadgeColor(item.Tier));
                    CreateText(hh, item.Display, 14, item.IsPrimary ? CK3WanguoTheme.ColGold : CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft, useDisplayFont: true, bold: true)
                        .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                    if (!item.IsPrimary && item.CanMakePrimary)
                        CreateBtn(hh, "设为主", 54f, 22f, true, false, () => { string m; CK3InstitutionSystem.SetPrimaryTitle(k, capT, capI, out m); ShowToast(m); RebuildModal(); });
                    CreateBtn(hh, "详情", 44f, 22f, false, false, () => { _titleTier = capT; _titleIdx = capI; _subTab = GovSubDeJure; RebuildModal(); });

                    CreateText(hc, string.Format("隶属：{0}  ·  历任持主 {1} 位", lineage, Math.Max(1, histCnt)), 11, CK3WanguoTheme.ColMuted, TextAnchor.MiddleLeft);
                    CreateText(hc, string.Format("掌控 {0}/{1} 城 · {2}%（含直辖 {3} + 封臣 {4}）", dirC + vasC, Math.Max(1, totC), exactPct, dirC, vasC),
                        11, exactPct >= 50 ? CK3WanguoTheme.ColGood : CK3WanguoTheme.ColWarn, TextAnchor.MiddleLeft);
                    CreateProgressBar(hc, Mathf.Clamp01(exactPct / 100f), item.IsPrimary ? CK3WanguoTheme.ColGold : CK3WanguoTheme.ColGood, 5f);
                }
            }

            // Direct Cities (Counties) Compact Table
            RectTransform countySec = CreateSectionPanel(left, string.Format("■ 直辖城邑对应伯国（共 {0} 城 · 上限 {1}）", k.countCities(), k.getMaxCities()));
            if (k.cities == null || k.cities.Count == 0)
            {
                CreateText(countySec, "当前无直辖城邑。", 12, CK3WanguoTheme.ColDim, TextAnchor.MiddleLeft);
            }
            else
            {
                int cShown = 0;
                for (int i = 0; i < k.cities.Count && cShown < 16; i++)
                {
                    City c = k.cities[i];
                    if (c == null || !c.isAlive()) continue;
                    int di, ki, ei, hi;
                    CK3InstitutionSystem.GetCityDeJure(c, out di, out ki, out ei, out hi);
                    DeJureTitle dTitle = di >= 0 ? CK3InstitutionSystem.GetDuchy(di) : null;
                    string duchyNm = (dTitle != null && dTitle.Named) ? dTitle.Display : "未划公国";
                    int cArmy = (c.army != null && c.army.isAlive() && c.army.units != null) ? c.army.units.Count : 0;
                    int unrest = CK3UprisingEventSystem.GetCityUnrest(c);

                    RectTransform cr = CreateTableRow(countySec, cShown++);
                    CreateText(cr, string.Format("{0}{1}  <color=#A3AEA6>隶属 {2} · 民{3} · 驻兵{4} · 动荡{5}%</color>",
                        c.isCapitalCity() ? "★ " : string.Empty, c.name, duchyNm, c.getPopulationPeople(), cArmy, unrest),
                        11, c.isCapitalCity() ? CK3WanguoTheme.ColGold : CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft)
                        .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                    Vector2 pos = c.city_center;
                    CreateBtn(cr, "定位", 44f, 20f, false, false, () => { FocusCameraAt(pos.x, pos.y); Close(); });
                }
            }

            // =================================================================
            // RIGHT COLUMN: Rule Strip + Ready to Create/Usurp + Contested Roadmap
            // =================================================================
            RectTransform ruleBox = CreateAccentedCard(right, CK3WanguoTheme.ColBgDeep, CK3WanguoTheme.ColBrass);
            CreateText(ruleBox, "◆ 创立与篡夺法理规则", 12, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, bold: true);
            CreateProseText(ruleBox, "掌控 ≥50% 法理城邑（公国 ≥40%，含本国直辖与封臣领地）且未与现任持有国交战即可创立或篡夺头衔；升阶将提升直辖上限、增加天命（公+6 / 王+12 / 帝+20 / 霸+30）并解锁全境法理宣称。", 11, CK3WanguoTheme.ColMuted);

            CreateText(right, string.Format("■ 可创立 / 可篡夺头衔（共 {0} 项满足门槛）", avail != null ? avail.Count : 0), 14, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, bold: true);
            CK3WanguoTheme.CreateFadingRule(right);

            HashSet<long> readyKeys = new HashSet<long>();
            if (avail == null || avail.Count == 0)
            {
                CreateText(right, "当前暂无立即可创立或篡夺的新头衔，请查看下方临近法理进度扩张领土。", 12, CK3WanguoTheme.ColDim, TextAnchor.MiddleLeft);
            }
            else
            {
                for (int i = 0; i < avail.Count; i++)
                {
                    TitleListItem item = avail[i];
                    readyKeys.Add(((long)item.Tier << 32) | (uint)item.Index);
                    DeJureTitle dt = CK3InstitutionSystem.GetDeJureTitle(item.Tier, item.Index);
                    int capT = item.Tier, capI = item.Index;
                    int dirC, vasC, totC;
                    CountTitleDirectAndVassalCities(k, item.Tier, item.Index, out dirC, out vasC, out totC);
                    bool canC, canU, canP, canD;
                    int myPct, myLow, needLow, rewardM, lossM;
                    string st;
                    CK3InstitutionSystem.EvaluateTitleAction(k, item.Tier, item.Index, out canC, out canU, out canP, out canD,
                        out myPct, out myLow, out needLow, out rewardM, out lossM, out st);

                    Sprite curHFlag = item.CurrentHolderId > 0L ? GetRealmFlagSprite(item.CurrentHolderId) : null;
                    RectTransform ac = CreateAccentedCard(right, CK3WanguoTheme.ColPanel2, item.CanUsurp ? CK3WanguoTheme.ColCinnabarBright : CK3WanguoTheme.ColGold);
                    RectTransform ah = CreateHRow(ac, 6f);
                    if (curHFlag != null) CreateFramedFlag(ah, curHFlag, 36f, 24f);
                    else if (crest != null) CreateFlagImage(ah, crest, 28f, 28f);
                    else CreateVacantEmblemBox(ah, 36f, 24f, "虚位");
                    CreateStatusBadge(ah, CK3InstitutionSystem.TierLabel(item.Tier), TierBadgeColor(item.Tier));
                    CreateText(ah, item.Display ?? string.Empty, 14, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, useDisplayFont: true, bold: true)
                        .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                    if (item.CanCreate)
                        CreateBtn(ah, "创立", 52f, 24f, true, false, () => { string m; CK3InstitutionSystem.CreateDeJureTitle(k, capT, capI, out m); ShowToast(m); RebuildModal(); });
                    else if (item.CanUsurp)
                        CreateBtn(ah, "篡夺", 52f, 24f, false, true, () => { string m; CK3InstitutionSystem.UsurpDeJureTitle(k, capT, capI, out m); ShowToast(m); RebuildModal(); });
                    CreateBtn(ah, "详情", 44f, 24f, false, false, () => { _titleTier = capT; _titleIdx = capI; _subTab = GovSubDeJure; RebuildModal(); });

                    CreateText(ac, string.Format("掌控 {0}% · 已控 {1}/{2} 城（直辖 {3} + 封臣 {4}） · 现任持主：{5}",
                        item.ControlPercent, dirC + vasC, Math.Max(1, totC), dirC, vasC,
                        !string.IsNullOrEmpty(item.CurrentHolderName) ? item.CurrentHolderName : "虚位以待"),
                        11, CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft);
                    CreateProgressBar(ac, Mathf.Clamp01(item.ControlPercent / 100f), item.CanUsurp ? CK3WanguoTheme.ColWarn : CK3WanguoTheme.ColGood, 6f);
                    CreateText(ac, string.Format("收益：天命 +{0} · 解锁法理宣称与阶位直辖上限加成{1}",
                        rewardM, item.CanUsurp ? "（并使原持有国天命 -15）" : string.Empty),
                        11, CK3WanguoTheme.ColMuted, TextAnchor.MiddleLeft);
                }
            }

            // Contested / Nearby De Jure Titles (< threshold, >=1 city held by k or vassals)
            List<ContestedTitleEntry> nearby = new List<ContestedTitleEntry>(16);
            for (int tier = CK3InstitutionSystem.TierHegemony; tier >= CK3InstitutionSystem.TierMarquessate; tier--)
            {
                int cnt = CK3InstitutionSystem.GetDeJureTitleCount(tier);
                for (int idx = 0; idx < cnt; idx++)
                {
                    if (readyKeys.Contains(((long)tier << 32) | (uint)idx)) continue;
                    DeJureTitle dt = CK3InstitutionSystem.GetDeJureTitle(tier, idx);
                    if (dt == null || !dt.Named) continue;
                    if (!dt.Destroyed && dt.HolderId == k.id) continue;

                    int dirC, vasC, totC;
                    CountTitleDirectAndVassalCities(k, tier, idx, out dirC, out vasC, out totC);
                    int heldU, totalU;
                    int pct = CK3InstitutionSystem.GetKingdomControlInTitle(k.id, tier, idx, out heldU, out totalU);
                    if (dirC + vasC <= 0 && pct <= 0) continue;

                    int needPct = tier <= CK3InstitutionSystem.TierDuchy ? 40 : 50;
                    int needCities = Math.Max(1, (int)Math.Ceiling(Math.Max(1, totC) * (needPct / 100.0)));
                    int missingCities = Math.Max(0, needCities - (dirC + vasC));
                    nearby.Add(new ContestedTitleEntry
                    {
                        Tier = tier,
                        Index = idx,
                        Title = dt,
                        Pct = pct,
                        NeedPct = needPct,
                        HeldCities = dirC + vasC,
                        TotalCities = Math.Max(1, totC),
                        MissingCities = missingCities
                    });
                }
            }
            nearby.Sort((a, b) =>
            {
                int cmp = b.Pct.CompareTo(a.Pct);
                return cmp != 0 ? cmp : b.Tier.CompareTo(a.Tier);
            });

            RectTransform nearSec = CreateSectionPanel(right, string.Format("■ 临近可角逐法理头衔（未达门槛进度 · 共 {0} 项）", nearby.Count));
            if (nearby.Count == 0)
            {
                CreateText(nearSec, "本国领土暂未涉足其他未持法理区，向外拓土即可解锁可角逐头衔。", 12, CK3WanguoTheme.ColDim, TextAnchor.MiddleLeft);
            }
            else
            {
                for (int i = 0; i < Math.Min(nearby.Count, 12); i++)
                {
                    ContestedTitleEntry ne = nearby[i];
                    int capT = ne.Tier, capI = ne.Index;
                    Sprite hf = (!ne.Title.Destroyed && ne.Title.HolderId > 0L) ? GetRealmFlagSprite(ne.Title.HolderId) : null;
                    RectTransform nc = CreateInnerCard(nearSec, i % 2 == 0 ? CK3WanguoTheme.ColPanel2 : CK3WanguoTheme.ColBgDeep);
                    RectTransform nh = CreateHRow(nc, 6f);
                    if (hf != null) CreateFramedFlag(nh, hf, 28f, 18f);
                    else CreateVacantEmblemBox(nh, 28f, 18f, "虚位");
                    CreateStatusBadge(nh, CK3InstitutionSystem.TierLabel(ne.Tier), TierBadgeColor(ne.Tier));
                    CreateText(nh, ne.Title.Display, 12, CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft, bold: true)
                        .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                    CreateText(nh, (!ne.Title.Destroyed && !string.IsNullOrEmpty(ne.Title.HolderName)) ? ("持：" + ne.Title.HolderName) : "虚位",
                        11, CK3WanguoTheme.ColMuted, TextAnchor.MiddleRight);
                    CreateBtn(nh, "详情", 42f, 20f, false, false, () => { _titleTier = capT; _titleIdx = capI; _subTab = GovSubDeJure; RebuildModal(); });

                    string gapStr = ne.MissingCities > 0 ? string.Format("还差约 {0} 城达标(≥{1}%)", ne.MissingCities, ne.NeedPct) : string.Format("需下级头衔或停战后达标(≥{0}%)", ne.NeedPct);
                    CreateText(nc, string.Format("已控 {0}/{1} 城 ({2}%)  ·  {3}", ne.HeldCities, ne.TotalCities, ne.Pct, gapStr),
                        11, CK3WanguoTheme.ColMuted, TextAnchor.MiddleLeft);
                    CreateProgressBar(nc, Mathf.Clamp01(ne.Pct / (float)Math.Max(1, ne.NeedPct)), CK3WanguoTheme.ColAzure, 5f);
                }
            }
        }

        private struct ContestedTitleEntry
        {
            public int Tier;
            public int Index;
            public DeJureTitle Title;
            public int Pct;
            public int NeedPct;
            public int HeldCities;
            public int TotalCities;
            public int MissingCities;
        }

        private void BuildGovTopologyBody(Kingdom k)
        {
            Kingdom top = CK3TributarySystem.GetTopSovereign(k) ?? k;
            Kingdom liege = CK3TributarySystem.GetHegemon(k);
            List<Kingdom> vassals = CK3TributarySystem.GetVassals(k);
            List<FeudalFactionInfo> factions = CK3TributarySystem.EvaluateFactionsForLiege(k);
            HashSet<long> factionMemberIds = new HashSet<long>();
            if (factions != null)
            {
                for (int i = 0; i < factions.Count; i++)
                {
                    if (factions[i] != null && factions[i].MemberIds != null)
                        for (int m = 0; m < factions[i].MemberIds.Count; m++) factionMemberIds.Add(factions[i].MemberIds[m]);
                }
            }
            int myArmy = Math.Max(1, k.countTotalWarriors());

            RectTransform left = CreateScrollColumn(_bodyHost, 0.56f, 0f, 8f);
            RectTransform right = CreateScrollColumn(_bodyHost, 0.44f, 0f, 8f, goldBorder: true);

            CreateText(left, string.Format("■ 宗藩层级拓扑（最高宗主：{0} · 直属封臣 {1} 国）", top.name, vassals.Count), 14, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, bold: true);
            CK3WanguoTheme.CreateFadingRule(left);

            // Top Sovereign / Direct Liege Card (36x24 HD Flag)
            if (liege != null && liege.isAlive())
            {
                Kingdom capL = liege;
                KingdomInstitution li = CK3InstitutionSystem.GetInfo(liege);
                int lTier = li != null ? li.Tier : CK3InstitutionSystem.TierKingdom;
                int lGov = li != null ? li.Gov : CK3InstitutionSystem.GovFeudal;
                List<OpinionModifier> lm;
                int lop = CK3PersonalDiplomacySystem.EvaluateOpinion(k, liege, out lm);
                RectTransform lc = CreateAccentedCard(left, new Color(0.16f, 0.14f, 0.08f, 0.96f), CK3WanguoTheme.ColGold);
                RectTransform lh = CreateHRow(lc, 6f);
                CreateFramedFlag(lh, CK3NationalFlagSystem.GetFlagSprite(liege), 36f, 24f);
                CreateStatusBadge(lh, "直属宗主", CK3WanguoTheme.ColGold);
                CreateStatusBadge(lh, CK3InstitutionSystem.TierLabel(lTier), TierBadgeColor(lTier));
                CreateText(lh, liege.name, 13, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, bold: true)
                    .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                CreateBtn(lh, "外交", 44f, 22f, false, false, () => OpenDiplomacy(k, capL));
                CreateBtn(lh, "百科", 44f, 22f, false, false, () => OpenNationWiki(capL.id));
                CreateText(lc, string.Format("{0} · {1}城 · 兵{2} · 本国契约：{3} · 好感 {4:+#;-#;0}",
                    CK3InstitutionSystem.GovLabel(lGov), liege.countCities(), liege.countTotalWarriors(),
                    CK3TributarySystem.GetObligationLabel(CK3TributarySystem.GetObligation(k)), lop),
                    11, CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft);
            }

            // Focus Realm Self Node (36x24 HD Flag)
            {
                KingdomInstitution ki = CK3InstitutionSystem.GetInfo(k);
                int kTier = ki != null ? ki.Tier : CK3InstitutionSystem.TierKingdom;
                int kGov = ki != null ? ki.Gov : CK3InstitutionSystem.GovFeudal;
                RectTransform sc = CreateAccentedCard(left, CK3WanguoTheme.ColPanel2, CK3WanguoTheme.ColAzure);
                RectTransform sh = CreateHRow(sc, 6f);
                CreateFramedFlag(sh, CK3NationalFlagSystem.GetFlagSprite(k), 36f, 24f);
                CreateStatusBadge(sh, "本国", CK3WanguoTheme.ColAzure);
                CreateStatusBadge(sh, CK3InstitutionSystem.TierLabel(kTier), TierBadgeColor(kTier));
                CreateText(sh, k.name, 13, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, bold: true)
                    .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                CreateText(sh, string.Format("{0} · 直辖 {1}/{2} 城 · 兵 {3}", CK3InstitutionSystem.GovLabel(kGov), k.countCities(), k.getMaxCities(), k.countTotalWarriors()),
                    11, CK3WanguoTheme.ColMuted, TextAnchor.MiddleRight);
            }

            if (vassals.Count == 0)
            {
                CreateText(left, k.name + " 当前暂无直属封臣。", 12, CK3WanguoTheme.ColDim, TextAnchor.MiddleLeft);
            }
            else
            {
                for (int i = 0; i < vassals.Count; i++)
                {
                    Kingdom v = vassals[i];
                    if (v == null || !v.isAlive()) continue;
                    Kingdom capV = v;
                    KingdomInstitution vi = CK3InstitutionSystem.GetInfo(v);
                    int vTier = vi != null ? vi.Tier : CK3InstitutionSystem.TierDuchy;
                    int vGov = vi != null ? vi.Gov : CK3InstitutionSystem.GovFeudal;
                    List<OpinionModifier> opM;
                    int op = CK3PersonalDiplomacySystem.EvaluateOpinion(k, v, out opM);
                    int ob = CK3TributarySystem.GetObligation(v);
                    bool seat = CK3TributarySystem.HasCouncilSeat(v);
                    bool inFaction = factionMemberIds.Contains(v.id);
                    float powerPct = (v.countTotalWarriors() / (float)myArmy) * 100f;
                    List<Kingdom> subVassals = CK3TributarySystem.GetVassals(v);

                    RectTransform vc = CreateAccentedCard(left, CK3WanguoTheme.ColPanel2, inFaction ? CK3WanguoTheme.ColWarRed : (op >= 20 ? CK3WanguoTheme.ColGood : CK3WanguoTheme.ColWarn));
                    RectTransform vh = CreateHRow(vc, 6f);
                    CreateFramedFlag(vh, CK3NationalFlagSystem.GetFlagSprite(v), 36f, 24f);
                    CreateStatusBadge(vh, CK3InstitutionSystem.TierLabel(vTier), TierBadgeColor(vTier));
                    CreateText(vh, v.name, 13, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, bold: true)
                        .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                    if (inFaction) CreateStatusBadge(vh, "派系风险", CK3WanguoTheme.ColBad);
                    else if (seat) CreateStatusBadge(vh, "御前议席", CK3WanguoTheme.ColGood);

                    CreateText(vc, string.Format("{0} · {1} · {2}城 · 兵{3}（占宗主 {4:0}%） · 好感 {5:+#;-#;0}",
                        CK3InstitutionSystem.GovLabel(vGov), CK3TributarySystem.GetObligationLabel(ob),
                        v.countCities(), v.countTotalWarriors(), powerPct, op),
                        11, CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft);
                    float loyalty01 = Mathf.Clamp01((op + 100f) / 200f);
                    CreateProgressBar(vc, loyalty01, op >= 20 ? CK3WanguoTheme.ColGood : (op >= -20 ? CK3WanguoTheme.ColWarn : CK3WanguoTheme.ColBad), 5f);

                    RectTransform vb = CreateHRow(vc, 4f);
                    CreateBtn(vb, "拨款30金", 66f, 22f, false, false, () => { string m; CK3TributarySystem.TrySubsidizeVassal(k, capV, 30, out m); ShowToast(m); RebuildModal(); });
                    CreateBtn(vb, "切税档", 54f, 22f, false, false, () => { string m; CK3TributarySystem.TrySetObligationByLiege(k, capV, (ob + 1) % 3, out m); ShowToast(m); RebuildModal(); });
                    CreateBtn(vb, seat ? "撤议席" : "授议席", 56f, 22f, seat, false, () => { string m; CK3TributarySystem.TryToggleCouncilSeatByLiege(k, capV, out m); ShowToast(m); RebuildModal(); });
                    CreateFlexSpacer(vb);
                    CreateBtn(vb, "外交", 44f, 22f, false, false, () => OpenDiplomacy(k, capV));
                    CreateBtn(vb, "百科", 44f, 22f, false, false, () => OpenNationWiki(capV.id));

                    // Indirect Sub-Vassals (indented mini rows with 24x16 HD Flag)
                    if (subVassals != null && subVassals.Count > 0)
                    {
                        for (int sv = 0; sv < Math.Min(subVassals.Count, 6); sv++)
                        {
                            Kingdom sub = subVassals[sv];
                            if (sub == null || !sub.isAlive()) continue;
                            Kingdom capSub = sub;
                            RectTransform sr = CreateTableRow(vc, sv, CK3WanguoTheme.ColBgDeep);
                            CreateText(sr, "  └ 陪臣", 10, CK3WanguoTheme.ColDim, TextAnchor.MiddleLeft);
                            CreateFramedFlag(sr, CK3NationalFlagSystem.GetFlagSprite(sub), 24f, 16f);
                            CreateText(sr, string.Format("{0}（{1}城 · 兵{2}）", sub.name, sub.countCities(), sub.countTotalWarriors()), 11, CK3WanguoTheme.ColMuted, TextAnchor.MiddleLeft)
                                .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                            CreateBtn(sr, "百科", 42f, 20f, false, false, () => OpenNationWiki(capSub.id));
                        }
                    }
                }
            }

            // Right Column: Feudal Factions & Ultimatum (with Leader & Member HD Flags!)
            CreateText(right, "■ 封建派系与最后通牒（警戒线 80%）", 14, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, bold: true);
            CK3WanguoTheme.CreateFadingRule(right);

            PendingFactionUltimatum fUlt = CK3TributarySystem.ActivePlayerFactionUltimatum;
            if (fUlt != null && fUlt.LiegeId == k.id)
            {
                RectTransform uBox = CreateInnerCard(right, new Color(0.28f, 0.12f, 0.09f, 0.96f));
                CreateText(uBox, string.Format("紧急通牒：{0}（军力比 {1:P0}）", fUlt.FactionName, fUlt.PowerRatio), 13, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, bold: true);
                CreateText(uBox, fUlt.DemandSummaryZh, 12, CK3WanguoTheme.ColFg, TextAnchor.UpperLeft);
                RectTransform ur1 = CreateHRow(uBox, 4f);
                CreateBtn(ur1, "让步妥协", 0f, 26f, false, false, () => { string m; CK3TributarySystem.ResolvePlayerFactionUltimatum(0, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
                CreateBtn(ur1, "赐银50拉拢", 0f, 26f, true, false, () => { string m; CK3TributarySystem.ResolvePlayerFactionUltimatum(1, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
                RectTransform ur2 = CreateHRow(uBox, 4f);
                CreateBtn(ur2, "逮捕震慑", 0f, 26f, false, false, () => { string m; CK3TributarySystem.ResolvePlayerFactionUltimatum(2, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
                CreateBtn(ur2, "严词开战", 0f, 26f, false, true, () => { string m; CK3TributarySystem.ResolvePlayerFactionUltimatum(3, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
            }

            if (factions == null || factions.Count == 0)
            {
                CreateText(right, "境内封臣恭顺，当前无活跃敌对派系。", 12, CK3WanguoTheme.ColGood, TextAnchor.MiddleLeft);
            }
            else
            {
                for (int i = 0; i < factions.Count; i++)
                {
                    FeudalFactionInfo f = factions[i];
                    RectTransform fc = CreateAccentedCard(right, CK3WanguoTheme.ColPanel2, f.PowerRatio >= 0.8f ? CK3WanguoTheme.ColWarRed : CK3WanguoTheme.ColWarn);
                    RectTransform fh = CreateHRow(fc, 6f);
                    Sprite lf = f.LeaderId > 0L ? GetRealmFlagSprite(f.LeaderId) : null;
                    if (lf != null) CreateFramedFlag(fh, lf, 28f, 18f);
                    CreateText(fh, string.Format("{0}（首领：{1} · {2} 国 · 军力比 {3:P0}）", f.NameZh, f.LeaderName, f.MemberIds.Count, f.PowerRatio),
                        12, f.PowerRatio >= 0.8f ? CK3WanguoTheme.ColWarRed : CK3WanguoTheme.ColWarn, TextAnchor.MiddleLeft, bold: true)
                        .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                    CreateProgressBar(fc, Mathf.Clamp01(f.PowerRatio), f.PowerRatio >= 0.8f ? CK3WanguoTheme.ColWarRed : CK3WanguoTheme.ColWarn, 7f);
                    if (f.MemberIds != null && f.MemberIds.Count > 0)
                    {
                        RectTransform mRow = CreateHRow(fc, 4f);
                        for (int m = 0; m < Math.Min(f.MemberIds.Count, 5); m++)
                        {
                            long mid = f.MemberIds[m];
                            Sprite mf = GetRealmFlagSprite(mid);
                            if (mf != null) CreateFramedFlag(mRow, mf, 24f, 16f);
                            CreateBtn(mRow, CK3HistoryBookSystem.GetRealmDisplayName(mid), 72f, 20f, false, false, () => OpenNationWiki(mid));
                        }
                        CreateFlexSpacer(mRow);
                    }
                }
            }
        }

        // =====================================================================
        // MODULE 2: 君主外交与和约大窗
        // =====================================================================

        private void BuildDiplomacyModule()
        {
            Kingdom ka = GetFocusLiveKingdom() ?? ResolveFallbackKingdom();
            Kingdom kb = (_targetRealmId > 0L && World.world != null && World.world.kingdoms != null) ? World.world.kingdoms.get(_targetRealmId) : null;
            if (kb == null || !kb.isAlive() || kb == ka) kb = PickDefaultDiploTarget(ka);
            if (ka != null) _focusRealmId = ka.id;
            if (kb != null) _targetRealmId = kb.id;

            _headerTitle.text = (ka != null && kb != null) ? string.Format("君主外交与和约 — {0} 与 {1}", ka.name, kb.name) : "君主外交与和约";

            if (ka != null)
            {
                Kingdom capA = ka;
                Kingdom capB = kb;
                CreateBtn(_subTabRow, "◆ 地图选目标国", 112f, 28f, true, false, () =>
                {
                    Close();
                    CK3MapPickerSystem.BeginPickKingdom("选择外交目标国",
                        (picked) => OpenDiplomacy(capA, picked != capA ? picked : capB),
                        () => OpenDiplomacy(capA, capB));
                });
                if (kb != null)
                {
                    CreateBtn(_subTabRow, "⇄ 互换主客视角", 112f, 28f, false, false, () => OpenDiplomacy(capB, capA));
                    CreateBtn(_subTabRow, kb.name + " Wiki", 110f, 28f, false, false, () => OpenNationWiki(capB.id));
                }
            }

            if (ka == null || kb == null)
            {
                RectTransform eCol = CreateScrollColumn(_bodyHost, 1f, 0f, 8f);
                CreateText(eCol, "当前地图暂无足够存活文明可开展双边外交。", 14, CK3WanguoTheme.ColMuted, TextAnchor.MiddleCenter);
                return;
            }

            RectTransform left = CreateScrollColumn(_bodyHost, 0.54f, 0f, 8f);
            RectTransform right = CreateScrollColumn(_bodyHost, 0.46f, 0f, 8f, goldBorder: true);

            // Left: Dual 120x80 HD Flags + Rulers + Posture + Opinion + Actions
            RectTransform duoRow = CreateHRow(left, 10f);
            BuildDiploRealmCard(duoRow, ka, "己方");
            BuildDiploRealmCard(duoRow, kb, "目标");

            string posLbl, posRsn;
            int posture = CK3PersonalDiplomacySystem.EvaluatePosture(kb, ka, out posLbl, out posRsn);
            List<OpinionModifier> opMods;
            int op = CK3PersonalDiplomacySystem.EvaluateOpinion(ka, kb, out opMods);
            RectTransform opHdr = CreateInnerCard(left, CK3WanguoTheme.ColPanel2);
            CreateText(opHdr, string.Format("对方战略姿态：[{0}]  ·  君主好感：{1:+#;-#;0}", posLbl, op), 14, CK3PersonalDiplomacySystem.PostureColor(posture), TextAnchor.MiddleLeft, bold: true);
            CreateText(opHdr, posRsn, 12, CK3WanguoTheme.ColMuted, TextAnchor.MiddleLeft);
            RenderBreakdownList(opHdr, opMods);

            // Personal Diplomacy Actions
            RectTransform actBox = CreateSectionPanel(left, "■ 君主外交行动");
            RectTransform r1 = CreateHRow(actBox, 5f);
            CreateBtn(r1, "拉拢交好", 0f, 26f, false, false, () => { string m; CK3PersonalDiplomacySystem.TrySway(ka, kb, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
            CreateBtn(r1, "厚礼赠金", 0f, 26f, false, false, () => { string m; CK3PersonalDiplomacySystem.TrySendGift(ka, kb, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
            CreateBtn(r1, "王室联姻", 0f, 26f, false, false, () => { string m; CK3PersonalDiplomacySystem.TryArrangeMarriage(ka, kb, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
            bool allied = CK3PersonalDiplomacySystem.ArePersonallyAllied(ka, kb);
            CreateBtn(r1, allied ? "撕毁同盟" : "结为同盟", 0f, 26f, allied, allied, () =>
            {
                string m;
                if (allied) CK3PersonalDiplomacySystem.TryBreakPersonalAlliance(ka, kb, out m);
                else CK3PersonalDiplomacySystem.TryFormPersonalAlliance(ka, kb, out m);
                ShowToast(m); RebuildModal();
            }, flexW: 1f);

            RectTransform r2 = CreateHRow(actBox, 5f);
            CreateBtn(r2, "制造宣称(35金)", 0f, 26f, false, false, () => { string m; CK3PersonalDiplomacySystem.TryFabricateClaimOnTarget(ka, kb, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
            CreateBtn(r2, "下达战书", 0f, 26f, false, true, () => { string m; CK3WarSystem.TrySendWarUltimatum(ka, kb, CK3PersonalDiplomacySystem.CbDeJureClaim, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
            CreateBtn(r2, "直接宣战", 0f, 26f, false, true, () => { string m; CK3PersonalDiplomacySystem.TryDeclareWarWithCB(ka, kb, CK3PersonalDiplomacySystem.CbConquest, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
            CreateBtn(r2, "公开谴责", 0f, 26f, false, false, () => { string m; CK3PersonalDiplomacySystem.TryDenounce(ka, kb, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);

            RectTransform r3 = CreateHRow(actBox, 5f);
            CreateBtn(r3, "澶渊岁币(15金/年)", 0f, 26f, false, false, () => { string m; CK3TributarySystem.TrySignAnnualTribute(ka, kb, 15, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
            CreateBtn(r3, "互派王室质子", 0f, 26f, false, false, () => { string m; CK3GrandStrategyExtras.TryExchangeHostage(ka, kb, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
            CreateBtn(r3, "挑起外交危机", 0f, 26f, false, true, () => { string m; CK3GrandStrategyExtras.TryTriggerDiplomaticCrisis(ka, kb, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
            CreateBtn(r3, "暗杀密谋(55金)", 0f, 26f, false, true, () => { string m; CK3PersonalDiplomacySystem.TryMurderScheme(ka, kb, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);

            // Right Column: Active War Peace Terms + Treaties + Dungeon Captives
            War war = CK3WarSystem.FindActiveWar(ka, kb);
            if (war != null)
            {
                RectTransform wBox = CreateSectionPanel(right, "■ 战局与和约议和");
                CK3WarScoreBreakdown ws = CK3WarSystem.ComputeWarscore(war);
                bool kaAtk = war.isAttacker(ka);
                int myScore = kaAtk ? ws.Total : -ws.Total;
                CreateText(wBox, string.Format("战分：{0:+#;-#;0}%（占领 {1:+#;-#;0} · 首都 {2:+#;-#;0} · 会战 {3:+#;-#;0}）", myScore, ws.Occupation, ws.Capital, ws.Battles), 13, myScore >= 0 ? CK3WanguoTheme.ColGood : CK3WanguoTheme.ColBad, TextAnchor.MiddleLeft, bold: true);
                CreateProgressBar(wBox, Mathf.Clamp01((myScore + 100f) / 200f), myScore >= 0 ? CK3WanguoTheme.ColGood : CK3WanguoTheme.ColWarRed, 10f);

                WarWinner myWin = kaAtk ? WarWinner.Attackers : WarWinner.Defenders;
                PeaceTermsPreview prev = CK3WarSystem.BuildPeaceTermsPreview(war, myWin, _peaceDisarm10y, _peaceReparations);
                CreateText(wBox, prev.SummaryZh, 12, CK3WanguoTheme.ColGold, TextAnchor.UpperLeft);

                RectTransform optRow = CreateHRow(wBox, 5f);
                CreateBtn(optRow, (_peaceDisarm10y ? "[✓] " : "[ ] ") + "10年裁军停战", 0f, 24f, _peaceDisarm10y, false, () => { _peaceDisarm10y = !_peaceDisarm10y; RebuildModal(); }, flexW: 1f);
                CreateBtn(optRow, (_peaceReparations ? "[✓] " : "[ ] ") + "10年战争赔款", 0f, 24f, _peaceReparations, false, () => { _peaceReparations = !_peaceReparations; RebuildModal(); }, flexW: 1f);

                RectTransform pRow = CreateHRow(wBox, 5f);
                CreateBtn(pRow, "强制胜和签条约", 0f, 28f, true, false, () => { string m; CK3WarSystem.TryEnforcePeaceWithTerms(war, myWin, _peaceDisarm10y, _peaceReparations, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
                CreateBtn(pRow, "白和平停战", 0f, 28f, false, false, () => { string m; CK3WarSystem.TryEnforcePeaceWithTerms(war, WarWinner.Peace, false, false, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
            }

            // Incoming player war ultimatum if any
            WarUltimatum ult = CK3WarSystem.PendingPlayerUltimatum;
            if (ult != null && ult.TargetId == ka.id)
            {
                RectTransform uBox = CreateInnerCard(right, new Color(0.28f, 0.12f, 0.09f, 0.96f));
                CreateText(uBox, string.Format("收到 {0} 战书：{1}", ult.SenderName, ult.DemandSummaryZh), 13, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, bold: true);
                RectTransform ur = CreateHRow(uBox, 6f);
                CreateBtn(ur, "忍辱接受战书", 0f, 26f, false, false, () => { string m; CK3WarSystem.AcceptPlayerUltimatum(out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
                CreateBtn(ur, "拔剑迎战", 0f, 26f, false, true, () => { string m; CK3WarSystem.RejectPlayerUltimatum(out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
            }

            // Active Annual Tributes & Hostages (with 28x18 HD Flags!)
            List<AnnualTributePact> tribs = CK3TributarySystem.GetAnnualTributePacts(ka);
            List<HostageExchangeRecord> hosts = CK3GrandStrategyExtras.GetHostagesInvolving(ka);
            RectTransform trBox = CreateSectionPanel(right, string.Format("■ 岁币与王室质子（岁币 {0} · 质子 {1}）", tribs.Count, hosts.Count));
            if (tribs.Count == 0 && hosts.Count == 0) CreateText(trBox, "当前暂无生效中的澶渊岁币或王室质子。", 12, CK3WanguoTheme.ColDim, TextAnchor.MiddleLeft);
            for (int i = 0; i < tribs.Count; i++)
            {
                AnnualTributePact p = tribs[i];
                long otherId = p.PayerId == ka.id ? p.ReceiverId : p.PayerId;
                Kingdom other = GetLiveKingdom(otherId);
                string dir = p.PayerId == ka.id ? ("向 " + (other != null ? other.name : "他国") + " 纳岁币 ") : ("收 " + (other != null ? other.name : "他国") + " 岁币 ");
                RectTransform tRow = CreateTableRow(trBox, i);
                Sprite of = GetRealmFlagSprite(otherId, other);
                if (of != null) CreateFramedFlag(tRow, of, 28f, 18f);
                CreateText(tRow, dir + p.GoldPerYear + "金/年", 12, CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft)
                    .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                CreateText(tRow, "余 " + p.YearsLeft(Date.getCurrentYear()) + " 年", 12, CK3WanguoTheme.ColGold, TextAnchor.MiddleRight);
            }
            for (int i = 0; i < hosts.Count; i++)
            {
                HostageExchangeRecord hr = hosts[i];
                long hid = hr.Id;
                long otherId = hr.SenderKingdomId == ka.id ? hr.HostKingdomId : hr.SenderKingdomId;
                RectTransform hRow = CreateTableRow(trBox, i);
                Sprite hf = GetRealmFlagSprite(otherId);
                if (hf != null) CreateFramedFlag(hRow, hf, 28f, 18f);
                CreateText(hRow, string.Format("质子 {0}（{1} ▸ {2}）", hr.HostageName, hr.SenderKingdomName, hr.HostKingdomName), 12, CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft)
                    .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                CreateBtn(hRow, "召回", 48f, 22f, false, false, () => { string m; CK3GrandStrategyExtras.TryRecallHostage(ka, hid, out m); ShowToast(m); RebuildModal(); });
            }

            // Active Wars, Personal Allies & Vassals Quick Roster (with 28x18 HD Flags!)
            RectTransform relBox = CreateSectionPanel(right, "■ 本国战事 · 同盟 · 封臣与周边诸国速览");
            List<Kingdom> allLive = new List<Kingdom>(16);
            if (World.world != null && World.world.kingdoms != null && World.world.kingdoms.list != null)
            {
                for (int i = 0; i < World.world.kingdoms.list.Count; i++)
                {
                    Kingdom ok = World.world.kingdoms.list[i];
                    if (ok != null && ok != ka && ok.isAlive() && ok.isCiv() && !ok.wild) allLive.Add(ok);
                }
            }
            allLive.Sort((a, b) =>
            {
                int ra = (ka.isEnemy(a) ? 300 : 0) + (CK3PersonalDiplomacySystem.ArePersonallyAllied(ka, a) ? 200 : 0) + (CK3TributarySystem.GetHegemon(a) == ka ? 150 : 0) + a.countCities();
                int rb = (ka.isEnemy(b) ? 300 : 0) + (CK3PersonalDiplomacySystem.ArePersonallyAllied(ka, b) ? 200 : 0) + (CK3TributarySystem.GetHegemon(b) == ka ? 150 : 0) + b.countCities();
                return rb.CompareTo(ra);
            });
            int rLim = Math.Min(allLive.Count, 8);
            for (int i = 0; i < rLim; i++)
            {
                Kingdom ok = allLive[i];
                Kingdom capOk = ok;
                bool isWar = ka.isEnemy(ok);
                bool isAlly = CK3PersonalDiplomacySystem.ArePersonallyAllied(ka, ok);
                bool isVas = CK3TributarySystem.GetHegemon(ok) == ka;
                string tag = isWar ? "交战" : (isAlly ? "同盟" : (isVas ? "封臣" : "列国"));
                Color tagC = isWar ? CK3WanguoTheme.ColBad : (isAlly ? CK3WanguoTheme.ColGood : (isVas ? CK3WanguoTheme.ColGold : CK3WanguoTheme.ColMuted));
                List<OpinionModifier> om;
                int rop = CK3PersonalDiplomacySystem.EvaluateOpinion(ka, ok, out om);

                RectTransform rr = CreateTableRow(relBox, i, ok == kb ? new Color(0.24f, 0.20f, 0.10f, 0.96f) : (Color?)null);
                CreateFramedFlag(rr, CK3NationalFlagSystem.GetFlagSprite(ok), 28f, 18f);
                CreateStatusBadge(rr, tag, tagC);
                CreateText(rr, string.Format("{0}  <color=#A3AEA6>{1}城·兵{2}·好感{3:+#;-#;0}</color>", ok.name, ok.countCities(), ok.countTotalWarriors(), rop),
                    11, ok == kb ? CK3WanguoTheme.ColGold : CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft)
                    .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                CreateBtn(rr, "外交", 42f, 20f, ok == kb, false, () => OpenDiplomacy(ka, capOk));
                CreateBtn(rr, "Wiki", 42f, 20f, false, false, () => OpenNationWiki(capOk.id));
            }

            // Royal Dungeon Captives (with 28x18 Origin Kingdom HD Flags!)
            List<CaptiveRecord> caps = CK3CourtDramaSystem.GetCaptivesOf(ka);
            RectTransform dBox = CreateSectionPanel(right, string.Format("■ 天牢俘虏（共 {0} 人）", caps.Count));
            if (caps.Count == 0)
            {
                CreateText(dBox, "天牢空置。攻破敌国城邑或都城时有概率擒获敌方君主、宗室与名将。", 12, CK3WanguoTheme.ColDim, TextAnchor.MiddleLeft);
            }
            else
            {
                for (int i = 0; i < caps.Count; i++)
                {
                    CaptiveRecord c = caps[i];
                    long cid = c.Id;
                    RectTransform cc = CreateInnerCard(dBox, CK3WanguoTheme.ColPanel2);
                    RectTransform ch = CreateHRow(cc, 6f);
                    Sprite of = c.OriginKingdomId > 0L ? GetRealmFlagSprite(c.OriginKingdomId) : null;
                    if (of != null) CreateFramedFlag(ch, of, 28f, 18f);
                    CreateText(ch, string.Format("[{0}] {1} · 原属 {2}（赎金 {3} 金）", c.RoleTag, c.ActorName, c.OriginKingdomName, c.RansomGold), 12, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, bold: true)
                        .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                    RectTransform cb = CreateHRow(cc, 4f);
                    CreateBtn(cb, "勒索赎金", 0f, 22f, true, false, () => { string m; CK3CourtDramaSystem.TryRansomCaptive(ka, cid, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
                    CreateBtn(cb, "招降", 0f, 22f, false, false, () => { string m; CK3CourtDramaSystem.TryRecruitCaptive(ka, cid, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
                    CreateBtn(cb, "仁德释还", 0f, 22f, false, false, () => { string m; CK3CourtDramaSystem.TryReleaseCaptive(ka, cid, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
                    CreateBtn(cb, "处决", 0f, 22f, false, true, () => { string m; CK3CourtDramaSystem.TryExecuteCaptive(ka, cid, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
                }
            }
        }

        private void BuildDiploRealmCard(Transform parent, Kingdom k, string side)
        {
            Actor ruler = CK3PersonalDiplomacySystem.GetRulerOf(k);
            KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
            RectTransform c = CreateInnerCard(parent, CK3WanguoTheme.ColPanel2, flexW: 1f);
            RectTransform h = CreateHRow(c, 8f);
            CreateFlagImage(h, CK3NationalFlagSystem.GetFlagSprite(k), 120f, 80f);
            RectTransform m = CreateVCol(h, 2f, flexW: 1f);
            CreateText(m, side + " · " + k.name, 15, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, useDisplayFont: true, bold: true);
            CreateText(m, "君主：" + (ruler != null ? ruler.getName() : "摄政"), 12, CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft);
            CreateText(m, string.Format("{0} · {1}城 · 兵{2}", info != null ? CK3InstitutionSystem.TierLabel(info.Tier) : "王国", k.countCities(), k.countTotalWarriors()), 11, CK3WanguoTheme.ColMuted, TextAnchor.MiddleLeft);
        }

        // =====================================================================
        // MODULE 3: 内政 · 朝廷 · 起义 大窗
        // =====================================================================

        private void BuildInternalModule()
        {
            Kingdom k = GetFocusLiveKingdom() ?? ResolveFallbackKingdom();
            if (k != null) _focusRealmId = k.id;
            _headerTitle.text = k != null ? ("内政 · 朝廷 · 起义 — " + k.name) : "内政总览";

            if (k != null)
            {
                Kingdom capK = k;
                CreateBtn(_subTabRow, "◆ 地图选国", 92f, 28f, false, false, () =>
                {
                    Close();
                    CK3MapPickerSystem.BeginPickKingdom("选择要管理内政的王国", (p) => OpenInternalAffairs(p), () => OpenInternalAffairs(capK));
                });
                CreateBtn(_subTabRow, "国家 Wiki", 84f, 28f, false, false, () => OpenNationWiki(capK.id));
                CreateBtn(_subTabRow, "查探起义", 84f, 28f, false, true, () =>
                {
                    string m; CK3UprisingEventSystem.TriggerCheckNow(capK, out m); ShowToast(m); RebuildModal();
                });
                CreateFlexSpacer(_subTabRow);
                CreateBtn(_subTabRow, "扮演此国", 84f, 28f, true, false, () => { CK3LordPlaySystem.AssumeControlOfKingdom(capK); Close(); });
            }

            if (k == null)
            {
                RectTransform eCol = CreateScrollColumn(_bodyHost, 1f, 0f, 8f);
                CreateText(eCol, "当前地图暂无存活文明王国。", 14, CK3WanguoTheme.ColMuted, TextAnchor.MiddleCenter);
                return;
            }

            RectTransform left = CreateScrollColumn(_bodyHost, 0.52f, 0f, 10f);
            RectTransform right = CreateScrollColumn(_bodyHost, 0.48f, 0f, 10f, goldBorder: true);

            // Flag Customization Bar
            RectTransform flBox = CreateSectionPanel(left, "■ 国旗形制与定制");
            RectTransform flRow = CreateHRow(flBox, 8f);
            CreateFlagImage(flRow, CK3NationalFlagSystem.GetFlagSprite(k), 90f, 60f);
            RectTransform flMeta = CreateVCol(flRow, 4f, flexW: 1f);
            CreateText(flMeta, CK3NationalFlagSystem.GetFlagDescriptionZh(k), 12, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, bold: true);
            RectTransform flBtns = CreateHRow(flMeta, 5f);
            CreateBtn(flBtns, "随机换旗", 0f, 24f, false, false, () => { string m; CK3NationalFlagSystem.TryRandomizeFlag(k, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
            CreateBtn(flBtns, "换分割", 0f, 24f, false, false, () => { string m; CK3NationalFlagSystem.TryCycleFlagDivision(k, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
            CreateBtn(flBtns, "换徽记", 0f, 24f, false, false, () => { string m; CK3NationalFlagSystem.TryCycleFlagEmblem(k, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);

            // Pending Uprising Event decision card (replaces legacy green-stone uprising ScrollWindow!)
            CK3UprisingEventData upEv = CK3UprisingEventSystem.PendingEvent;
            if (upEv != null && upEv.KingdomId == k.id)
            {
                RectTransform uc = CreateInnerCard(left, new Color(0.30f, 0.11f, 0.08f, 0.97f));
                CreateText(uc, "■ 待裁决起义事件：" + upEv.TitleZh + "（" + upEv.KindTag + "）", 13, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, bold: true);
                CreateText(uc, string.Format("涉事城邑：{0} · 动荡首领：{1} · 动荡度：{2}", upEv.CityName, upEv.LeaderName, upEv.UnrestScore), 11, CK3WanguoTheme.ColWarn, TextAnchor.MiddleLeft);
                CreateText(uc, upEv.BodyZh, 12, CK3WanguoTheme.ColFg, TextAnchor.UpperLeft);
                RectTransform ur1 = CreateHRow(uc, 4f);
                CreateBtn(ur1, "铁血镇压(+12天命)", 0f, 24f, false, true, () => { string m; CK3UprisingEventSystem.ResolveChoice(0, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
                CreateBtn(ur1, "怀柔减税(-35金)", 0f, 24f, false, false, () => { string m; CK3UprisingEventSystem.ResolveChoice(1, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
                RectTransform ur2 = CreateHRow(uc, 4f);
                CreateBtn(ur2, "准许自治分封", 0f, 24f, false, false, () => { string m; CK3UprisingEventSystem.ResolveChoice(2, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
                CreateBtn(ur2, "暗杀/收买首领", 0f, 24f, true, false, () => { string m; CK3UprisingEventSystem.ResolveChoice(3, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
            }

            // Pending Court Crisis / Hostage Emperor if active
            CourtCrisisEvent crisis = CK3CourtDramaSystem.PendingPlayerCourtCrisis;
            if (crisis != null && crisis.KingdomId == k.id)
            {
                RectTransform cc = CreateInnerCard(left, new Color(0.28f, 0.12f, 0.09f, 0.96f));
                CreateText(cc, "朝局危机：权臣「" + crisis.PlotterName + "」图谋政变", 13, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, bold: true);
                CreateText(cc, crisis.SummaryZh, 12, CK3WanguoTheme.ColFg, TextAnchor.UpperLeft);
                RectTransform cr = CreateHRow(cc, 4f);
                CreateBtn(cr, "封赏拉拢(-40金)", 0f, 24f, false, false, () => { string m; CK3CourtDramaSystem.ResolvePlayerCourtCrisis(0, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
                CreateBtn(cr, "削夺兵权", 0f, 24f, true, false, () => { string m; CK3CourtDramaSystem.ResolvePlayerCourtCrisis(1, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
                CreateBtn(cr, "先下手处决", 0f, 24f, false, true, () => { string m; CK3CourtDramaSystem.ResolvePlayerCourtCrisis(2, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
            }

            string puppetName;
            if (CK3CourtDramaSystem.IsHoldingPuppetEmperor(k, out puppetName))
            {
                RectTransform ph = CreateInnerCard(left, new Color(0.24f, 0.20f, 0.10f, 0.96f));
                RectTransform pr = CreateHRow(ph, 6f);
                CreateText(pr, "挟天子以令诸侯：奉迎「" + puppetName + "」（每年威望 +3）", 12, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, bold: true)
                    .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                CreateBtn(pr, "归政释放", 74f, 24f, false, false, () => { string m; CK3CourtDramaSystem.ReleasePuppetEmperor(k, out m); ShowToast(m); RebuildModal(); });
            }

            // 3-Slot Royal Decrees
            List<ActiveDecreeRecord> decs = CK3DecreeSystem.GetActiveDecrees(k);
            RectTransform decBox = CreateSectionPanel(left, string.Format("■ 朝廷诏令（已颁行 {0}/{1} 槽 · 5 年国策）", decs.Count, CK3DecreeSystem.MaxDecrees));
            int curYear = Date.getCurrentYear();
            for (int i = 0; i < decs.Count; i++)
            {
                int slot = i;
                RectTransform dr = CreateTableRow(decBox, i);
                CreateText(dr, string.Format("◆ {0}（余 {1} 年）", CK3DecreeSystem.DecreeLabel(decs[i].Type), decs[i].YearsLeft(curYear)), 12, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft)
                    .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                CreateBtn(dr, "撤回", 48f, 22f, false, true, () => { string m; CK3DecreeSystem.TryCancelDecree(k, slot, out m); ShowToast(m); RebuildModal(); });
            }
            RectTransform dIssueRow = CreateHRow(decBox, 4f);
            for (int dt = 0; dt < CK3DecreeSystem.DecreeTypeCount; dt++)
            {
                int capDt = dt;
                bool active = CK3DecreeSystem.HasDecree(k, dt);
                CreateBtn(dIssueRow, CK3DecreeSystem.DecreeLabel(dt), 0f, 26f, active, false, () =>
                {
                    string m; CK3DecreeSystem.TryIssueDecree(k, capDt, out m); ShowToast(m); RebuildModal();
                }, flexW: 1f);
            }

            // Spring Court & Imperial Exams
            RectTransform exBox = CreateSectionPanel(left, "■ 春季朝会与科举人才池");
            RectTransform scRow = CreateHRow(exBox, 5f);
            bool canCourt = CK3CourtDramaSystem.CanHoldSpringCourtThisYear(k);
            CreateBtn(scRow, "户部减税(-10动荡)", 0f, 26f, canCourt, false, () => { string m; CK3CourtDramaSystem.TryHoldSpringCourt(k, 0, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
            CreateBtn(scRow, "兵部募精兵", 0f, 26f, canCourt, false, () => { string m; CK3CourtDramaSystem.TryHoldSpringCourt(k, 1, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
            CreateBtn(scRow, "礼部修史(+6天命)", 0f, 26f, canCourt, false, () => { string m; CK3CourtDramaSystem.TryHoldSpringCourt(k, 2, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);

            List<ExamScholar> scholars = CK3CourtDramaSystem.GetExamScholars(k);
            RectTransform exHdr = CreateHRow(exBox, 6f);
            CreateText(exHdr, string.Format("科举进士池（{0}/6 人）", scholars.Count), 12, CK3WanguoTheme.ColMuted, TextAnchor.MiddleLeft)
                .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            CreateBtn(exHdr, "手动开科取士(-30金)", 136f, 24f, false, false, () => { string m; CK3CourtDramaSystem.TryHoldExamNow(k, out m); ShowToast(m); RebuildModal(); });
            for (int i = 0; i < scholars.Count; i++)
            {
                int capIdx = i;
                ExamScholar sc = scholars[i];
                RectTransform sr = CreateTableRow(exBox, i);
                CreateText(sr, string.Format("{0}「{1}」· {2}（第{3}年榜）", sc.RankTitle, sc.Name, sc.Specialty, sc.Year), 12, CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft)
                    .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                CreateBtn(sr, "外放安民", 68f, 22f, true, false, () => { string m; CK3CourtDramaSystem.TryAppointScholarToCity(k, capIdx, null, out m); ShowToast(m); RebuildModal(); });
            }

            // 3 Policing Laws
            int curPol = CK3UprisingEventSystem.GetPolicingLaw(k);
            RectTransform polBox = CreateSectionPanel(left, "■ 治安律法（3 档）");
            RectTransform polRow = CreateHRow(polBox, 5f);
            for (int pl = 0; pl <= 2; pl++)
            {
                int capPl = pl;
                CreateBtn(polRow, CK3UprisingEventSystem.PolicingLawLabel(pl), 0f, 26f, curPol == pl, false, () =>
                {
                    string m; CK3UprisingEventSystem.SetPolicingLaw(k, capPl, out m); ShowToast(m); RebuildModal();
                }, flexW: 1f);
            }
            CreateText(polBox, CK3UprisingEventSystem.PolicingLawDesc(curPol), 11, CK3WanguoTheme.ColMuted, TextAnchor.MiddleLeft);

            // 3 Ethnic Policies (怀柔融汇 / 羁縻自治 / 迁民同化) + Active Culture/Script Buff Summary!
            int curEthPol = CK3WanguoMetaSystem.GetEthnicPolicy(k);
            RectTransform ethBox = CreateSectionPanel(left, "■ 民族国策与文教实效（3 档）");
            RectTransform ethRow = CreateHRow(ethBox, 5f);
            for (int ep = 0; ep <= 2; ep++)
            {
                int capEp = ep;
                CreateBtn(ethRow, CK3WanguoMetaSystem.GetEthnicPolicyLabelZh(ep), 0f, 26f, curEthPol == ep, false, () =>
                {
                    string m; CK3WanguoMetaSystem.SetEthnicPolicy(k, capEp, out m); ShowToast(m); RebuildModal();
                }, flexW: 1f);
            }
            CreateText(ethBox, CK3WanguoMetaSystem.GetEthnicPolicyEffectZh(curEthPol), 11, CK3WanguoTheme.ColMuted, TextAnchor.MiddleLeft);
            string cultSum = CK3WanguoMetaSystem.GetRealmCulturalBuffSummaryZh(k);
            if (!string.IsNullOrEmpty(cultSum))
            {
                CreateText(ethBox, "◆ 当前文化/文字/民族综合加成：" + cultSum, 11, CK3WanguoTheme.ColGood, TextAnchor.MiddleLeft);
            }

            // Right Column: Vassal Loyalty/Faction Snapshot (with 28x18 HD Flags) + Domestic City Unrest Monitor
            List<Kingdom> intVassals = CK3TributarySystem.GetVassals(k);
            List<FeudalFactionInfo> intFactions = CK3TributarySystem.EvaluateFactionsForLiege(k);
            if ((intVassals != null && intVassals.Count > 0) || (intFactions != null && intFactions.Count > 0))
            {
                RectTransform vSnap = CreateSectionPanel(right, string.Format("■ 封臣满意度与派系警报（封臣 {0} 国 · 派系 {1} 个）",
                    intVassals != null ? intVassals.Count : 0, intFactions != null ? intFactions.Count : 0));
                if (intVassals != null)
                {
                    for (int i = 0; i < Math.Min(intVassals.Count, 5); i++)
                    {
                        Kingdom v = intVassals[i];
                        if (v == null || !v.isAlive()) continue;
                        Kingdom capV = v;
                        List<OpinionModifier> om;
                        int vop = CK3PersonalDiplomacySystem.EvaluateOpinion(k, v, out om);
                        RectTransform vr = CreateTableRow(vSnap, i);
                        CreateFramedFlag(vr, CK3NationalFlagSystem.GetFlagSprite(v), 28f, 18f);
                        CreateText(vr, string.Format("{0}  <color=#A3AEA6>{1}城 · 兵{2}</color>", v.name, v.countCities(), v.countTotalWarriors()),
                            11, CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft).gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                        CreateText(vr, string.Format("好感 {0:+#;-#;0}", vop), 11, vop >= 20 ? CK3WanguoTheme.ColGood : (vop >= -20 ? CK3WanguoTheme.ColWarn : CK3WanguoTheme.ColBad), TextAnchor.MiddleRight, bold: true);
                        CreateBtn(vr, "外交", 42f, 20f, false, false, () => OpenDiplomacy(k, capV));
                    }
                }
                if (intFactions != null && intFactions.Count > 0)
                {
                    for (int i = 0; i < Math.Min(intFactions.Count, 3); i++)
                    {
                        FeudalFactionInfo f = intFactions[i];
                        RectTransform fr = CreateTableRow(vSnap, i, new Color(0.24f, 0.11f, 0.08f, 0.92f));
                        Sprite lf = f.LeaderId > 0L ? GetRealmFlagSprite(f.LeaderId) : null;
                        if (lf != null) CreateFramedFlag(fr, lf, 24f, 16f);
                        CreateText(fr, string.Format("◆ {0}（{1} · 军力比 {2:P0}）", f.NameZh, f.LeaderName, f.PowerRatio), 11, CK3WanguoTheme.ColWarn, TextAnchor.MiddleLeft, bold: true)
                            .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                    }
                }
            }

            int boil, tot;
            if (CK3UprisingEventSystem.IsRealmInGrandChaos(k, out boil, out tot))
            {
                RectTransform chBox = CreateInnerCard(right, new Color(0.32f, 0.12f, 0.09f, 0.96f));
                CreateText(chBox, string.Format("【天下大乱】全境 {0}/{1} 城动荡沸腾（每年天命 -4）！", boil, tot), 13, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, bold: true);
            }

            CreateText(right, string.Format("■ 全境城邑动荡监控（共 {0} 城）", k.countCities()), 14, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, bold: true);
            CK3WanguoTheme.CreateFadingRule(right);

            List<City> cities = new List<City>(k.cities != null ? k.cities.Count : 0);
            if (k.cities != null)
            {
                for (int i = 0; i < k.cities.Count; i++)
                    if (k.cities[i] != null && k.cities[i].isAlive()) cities.Add(k.cities[i]);
            }
            cities.Sort((a, b) => CK3UprisingEventSystem.GetCityUnrest(b).CompareTo(CK3UprisingEventSystem.GetCityUnrest(a)));

            for (int i = 0; i < cities.Count; i++)
            {
                City c = cities[i];
                int u = CK3UprisingEventSystem.GetCityUnrest(c);
                RectTransform cc = CreateInnerCard(right, i % 2 == 0 ? CK3WanguoTheme.ColPanel2 : CK3WanguoTheme.ColBgDeep);
                RectTransform ch = CreateHRow(cc, 6f);
                Color uCol = u >= 65 ? CK3WanguoTheme.ColWarRed : (u >= 35 ? CK3WanguoTheme.ColWarn : CK3WanguoTheme.ColGood);
                CreateText(ch, string.Format("{0}{1}  <color=#A3AEA6>人口 {2}</color>", c.isCapitalCity() ? "★ " : string.Empty, c.name, c.getPopulationPeople()), 12, CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft)
                    .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                CreateText(ch, "动荡 " + u + "%", 12, uCol, TextAnchor.MiddleRight, bold: true);
                Vector2 pos = c.city_center;
                CreateBtn(ch, "定位", 46f, 22f, false, false, () => { FocusCameraAt(pos.x, pos.y); Close(); });
                CreateProgressBar(cc, Mathf.Clamp01(u / 100f), uCol, 5f);
            }
        }

        // =====================================================================
        // MODULE 4: 天下大势 大窗（外交危机 / 联盟集团 / 世界奇观 / 丝路商道）
        // =====================================================================

        private void BuildGrandStrategyModule()
        {
            Kingdom focus = GetFocusLiveKingdom() ?? ResolveFallbackKingdom();
            if (focus != null) _focusRealmId = focus.id;
            _headerTitle.text = focus != null ? ("天下大势 — " + focus.name) : "天下大势 · 纵横捭阖";

            CreateSubTab(_subTabRow, "外交危机", _subTab == 0, () => { _subTab = 0; RebuildModal(); });
            CreateSubTab(_subTabRow, "联盟集团", _subTab == 1, () => { _subTab = 1; RebuildModal(); });
            CreateSubTab(_subTabRow, "世界奇观", _subTab == 2, () => { _subTab = 2; RebuildModal(); });
            CreateSubTab(_subTabRow, "丝路商道", _subTab == 3, () => { _subTab = 3; RebuildModal(); });
            CreateFlexSpacer(_subTabRow);
            if (focus != null)
            {
                Kingdom capF = focus;
                int capTab = _subTab;
                CreateBtn(_subTabRow, "◆ 地图选国", 92f, 28f, false, false, () =>
                {
                    Close();
                    CK3MapPickerSystem.BeginPickKingdom("选择执掌大战略的王国", (p) => OpenGrandStrategy(p, capTab), () => OpenGrandStrategy(capF, capTab));
                });
                CreateBtn(_subTabRow, "国势曲线", 84f, 28f, false, false, () => OpenHistoryStats(capF.id));
            }

            if (_subTab == 0) BuildGrandCrisisBody(focus);
            else if (_subTab == 1) BuildGrandBlocsBody(focus);
            else if (_subTab == 2) BuildGrandWondersBody(focus);
            else BuildGrandSilkBody(focus);
        }

        private void BuildGrandCrisisBody(Kingdom focus)
        {
            RectTransform col = CreateScrollColumn(_bodyHost, 1f, 0f, 10f);
            DiplomaticCrisisEvent cr = CK3GrandStrategyExtras.ActiveCrisis;
            if (cr == null)
            {
                RectTransform idle = CreateSectionPanel(col, "■ 四海暂安 · 当前无活跃国际外交危机");
                CreateText(idle, "挑起外交危机后，天下诸强将按战略态度自动站队攻守双方；升级至顶或届期爆发多国联军大战或和平折中。", 13, CK3WanguoTheme.ColMuted, TextAnchor.UpperLeft);
                if (focus != null)
                {
                    Kingdom capF = focus;
                    CreateBtn(idle, "◆ 地图选目标国挑起外交危机", 220f, 32f, true, false, () =>
                    {
                        Close();
                        CK3MapPickerSystem.BeginPickKingdom("为 " + capF.name + " 选择外交危机目标",
                            (t) => { string m; CK3GrandStrategyExtras.TryTriggerDiplomaticCrisis(capF, t, out m); ShowToast(m); OpenGrandStrategy(capF, 0); },
                            () => OpenGrandStrategy(capF, 0));
                    });
                }

                // Great Powers Leaderboard (Top 10 Live Kingdoms with 28x18 HD Flags + Core Stats!)
                List<Kingdom> powers = new List<Kingdom>(16);
                if (World.world != null && World.world.kingdoms != null && World.world.kingdoms.list != null)
                {
                    for (int i = 0; i < World.world.kingdoms.list.Count; i++)
                    {
                        Kingdom pk = World.world.kingdoms.list[i];
                        if (pk != null && pk.isAlive() && pk.isCiv() && !pk.wild) powers.Add(pk);
                    }
                }
                powers.Sort((a, b) =>
                {
                    int sa = a.countCities() * 200 + a.countTotalWarriors() * 8 + a.getPopulationPeople();
                    int sb = b.countCities() * 200 + b.countTotalWarriors() * 8 + b.getPopulationPeople();
                    return sb.CompareTo(sa);
                });
                RectTransform gpBox = CreateSectionPanel(col, string.Format("■ 当世列强国力榜（共 {0} 存续文明 · 展示前 10 强）", powers.Count));
                for (int i = 0; i < Math.Min(powers.Count, 10); i++)
                {
                    Kingdom pk = powers[i];
                    Kingdom capPk = pk;
                    KingdomInstitution pi = CK3InstitutionSystem.GetInfo(pk);
                    int pTier = pi != null ? pi.Tier : CK3InstitutionSystem.TierKingdom;
                    int pGov = pi != null ? pi.Gov : CK3InstitutionSystem.GovFeudal;
                    RectTransform pr = CreateTableRow(gpBox, i, pk == focus ? new Color(0.22f, 0.19f, 0.10f, 0.96f) : (Color?)null);
                    CreateFixedCell(pr, "#" + (i + 1), 28f, i < 3 ? CK3WanguoTheme.ColGold : CK3WanguoTheme.ColMuted, TextAnchor.MiddleCenter, i < 3);
                    CreateFramedFlag(pr, CK3NationalFlagSystem.GetFlagSprite(pk), 28f, 18f);
                    CreateStatusBadge(pr, CK3InstitutionSystem.TierLabel(pTier), TierBadgeColor(pTier));
                    CreateText(pr, string.Format("{0}  <color=#A3AEA6>{1} · {2}城 · 兵{3} · 民{4} · 天命{5}</color>",
                        pk.name, CK3InstitutionSystem.GovLabel(pGov), pk.countCities(), pk.countTotalWarriors(), pk.getPopulationPeople(), pi != null ? pi.Mandate : 65),
                        12, pk == focus ? CK3WanguoTheme.ColGold : CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft)
                        .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                    if (focus != null && pk != focus)
                    {
                        Kingdom capF = focus;
                        CreateBtn(pr, "挑起危机", 66f, 22f, false, true, () =>
                        {
                            string m; CK3GrandStrategyExtras.TryTriggerDiplomaticCrisis(capF, capPk, out m); ShowToast(m); RebuildModal();
                        });
                    }
                    CreateBtn(pr, "Wiki", 44f, 22f, false, false, () => OpenNationWiki(capPk.id));
                }
                return;
            }

            RectTransform box = CreateSectionPanel(col, string.Format("■ 国际外交危机 · 导火索：{0}（第{1}—{2}年）", cr.FlashpointCityName, cr.StartYear, cr.DeadlineYear));
            Kingdom aggK = GetLiveKingdom(cr.AggressorId);
            Kingdom defK = GetLiveKingdom(cr.DefenderId);

            RectTransform vs = CreateHRow(box, 12f);
            CreateFramedFlag(vs, aggK != null ? CK3NationalFlagSystem.GetFlagSprite(aggK) : GetRealmFlagSprite(cr.AggressorId), 90f, 60f);
            CreateText(vs, cr.AggressorName + "（" + cr.AggressorBackers.Count + "国）", 16, CK3WanguoTheme.ColBad, TextAnchor.MiddleLeft, useDisplayFont: true, bold: true)
                .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            CreateText(vs, "VS", 18, CK3WanguoTheme.ColGold, TextAnchor.MiddleCenter, useDisplayFont: true, bold: true);
            CreateText(vs, cr.DefenderName + "（" + cr.DefenderBackers.Count + "国）", 16, CK3WanguoTheme.ColAzure, TextAnchor.MiddleRight, useDisplayFont: true, bold: true)
                .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            CreateFramedFlag(vs, defK != null ? CK3NationalFlagSystem.GetFlagSprite(defK) : GetRealmFlagSprite(cr.DefenderId), 90f, 60f);

            CreateProgressBar(box, Mathf.Clamp01(cr.Escalation / 100f), cr.Escalation >= 75 ? CK3WanguoTheme.ColWarRed : CK3WanguoTheme.ColWarn, 10f);
            CreateText(box, cr.SummaryZh, 13, CK3WanguoTheme.ColFg, TextAnchor.UpperLeft);

            // Backer Rosters on both sides with 28x18 HD Flags
            RectTransform sidesRow = CreateHRow(box, 10f);
            RectTransform atkCol = CreateInnerCard(sidesRow, CK3WanguoTheme.ColBgDeep, flexW: 1f);
            CreateText(atkCol, "■ 攻方阵营支持国", 12, CK3WanguoTheme.ColBad, TextAnchor.MiddleLeft, bold: true);
            for (int i = 0; i < cr.AggressorBackers.Count; i++)
            {
                long bid = cr.AggressorBackers[i];
                RectTransform br = CreateTableRow(atkCol, i);
                Sprite bf = GetRealmFlagSprite(bid);
                if (bf != null) CreateFramedFlag(br, bf, 24f, 16f);
                CreateText(br, CK3HistoryBookSystem.GetRealmDisplayName(bid), 11, CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft)
                    .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                CreateBtn(br, "Wiki", 42f, 20f, false, false, () => OpenNationWiki(bid));
            }
            RectTransform defCol = CreateInnerCard(sidesRow, CK3WanguoTheme.ColBgDeep, flexW: 1f);
            CreateText(defCol, "■ 守方阵营支持国", 12, CK3WanguoTheme.ColAzure, TextAnchor.MiddleLeft, bold: true);
            for (int i = 0; i < cr.DefenderBackers.Count; i++)
            {
                long bid = cr.DefenderBackers[i];
                RectTransform br = CreateTableRow(defCol, i);
                Sprite bf = GetRealmFlagSprite(bid);
                if (bf != null) CreateFramedFlag(br, bf, 24f, 16f);
                CreateText(br, CK3HistoryBookSystem.GetRealmDisplayName(bid), 11, CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft)
                    .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                CreateBtn(br, "Wiki", 42f, 20f, false, false, () => OpenNationWiki(bid));
            }

            if (focus != null)
            {
                RectTransform bRow = CreateHRow(box, 6f);
                CreateBtn(bRow, "支持攻方", 0f, 28f, false, false, () => { string m; CK3GrandStrategyExtras.TryTakeSideInCrisis(focus, 1, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
                CreateBtn(bRow, "支持守方", 0f, 28f, false, false, () => { string m; CK3GrandStrategyExtras.TryTakeSideInCrisis(focus, -1, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
                CreateBtn(bRow, "保持中立", 0f, 28f, false, false, () => { string m; CK3GrandStrategyExtras.TryTakeSideInCrisis(focus, 0, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
                CreateBtn(bRow, "强硬开战", 0f, 28f, false, true, () => { string m; CK3GrandStrategyExtras.TryResolveCrisisNow(focus, true, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
                CreateBtn(bRow, "和平折中", 0f, 28f, true, false, () => { string m; CK3GrandStrategyExtras.TryResolveCrisisNow(focus, false, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
            }
        }

        private void BuildGrandBlocsBody(Kingdom focus)
        {
            RectTransform left = CreateScrollColumn(_bodyHost, 0.44f, 0f, 10f);
            RectTransform right = CreateScrollColumn(_bodyHost, 0.56f, 0f, 10f, goldBorder: true);

            AllianceBlocRecord myBloc = focus != null ? CK3GrandStrategyExtras.GetBlocOf(focus) : null;
            RectTransform aBox = CreateSectionPanel(left, "■ 集团与列强博弈行动");
            if (focus != null)
            {
                Kingdom capF = focus;
                if (myBloc == null)
                    CreateBtn(aBox, "组建命名联盟集团", 0f, 30f, true, false, () => { string m; CK3GrandStrategyExtras.TryFoundBloc(capF, string.Empty, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
                else
                {
                    RectTransform br = CreateHRow(aBox, 6f);
                    CreateBtn(br, "邀邻国入盟(地图选)", 0f, 28f, true, false, () =>
                    {
                        Close();
                        CK3MapPickerSystem.BeginPickKingdom("邀请邻国加入 " + myBloc.Name,
                            (t) => { string m; CK3GrandStrategyExtras.TryInviteToBloc(capF, t, out m); ShowToast(m); OpenGrandStrategy(capF, 1); },
                            () => OpenGrandStrategy(capF, 1));
                    }, flexW: 1f);
                    CreateBtn(br, "退出集团", 0f, 28f, false, true, () => { string m; CK3GrandStrategyExtras.TryLeaveBloc(capF, out m); ShowToast(m); RebuildModal(); }, flexW: 1f);
                }

                CreateBtn(aBox, "和平联统合并友好同文国（地图选）", 0f, 28f, false, false, () =>
                {
                    Close();
                    CK3MapPickerSystem.BeginPickKingdom("选择联统合并伙伴",
                        (t) => { string m; CK3GrandStrategyExtras.TryConfederateWithPartner(capF, t, out m); ShowToast(m); OpenGrandStrategy(capF, 1); },
                        () => OpenGrandStrategy(capF, 1));
                }, flexW: 1f);
                CreateBtn(aBox, "牵头列强瓜分弱国（地图选）", 0f, 28f, false, true, () =>
                {
                    Close();
                    CK3MapPickerSystem.BeginPickKingdom("选择列强瓜分目标弱国",
                        (t) => { string m; CK3GrandStrategyExtras.TryPartitionWeakRealm(capF, t, out m); ShowToast(m); OpenGrandStrategy(capF, 1); },
                        () => OpenGrandStrategy(capF, 1));
                }, flexW: 1f);
                CreateBtn(aBox, "互派王室质子留学（地图选）", 0f, 28f, false, false, () =>
                {
                    Close();
                    CK3MapPickerSystem.BeginPickKingdom("选择互换质子的王国",
                        (t) => { string m; CK3GrandStrategyExtras.TryExchangeHostage(capF, t, out m); ShowToast(m); OpenGrandStrategy(capF, 1); },
                        () => OpenGrandStrategy(capF, 1));
                }, flexW: 1f);
            }

            List<AllianceBlocRecord> blocs = CK3GrandStrategyExtras.GetAllBlocs();
            CreateText(right, string.Format("■ 当世命名联盟集团（共 {0} 盟）", blocs.Count), 14, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, bold: true);
            CK3WanguoTheme.CreateFadingRule(right);
            if (blocs.Count == 0) CreateText(right, "当前天下尚无正式联盟集团。", 12, CK3WanguoTheme.ColDim, TextAnchor.MiddleLeft);
            for (int i = 0; i < blocs.Count; i++)
            {
                AllianceBlocRecord b = blocs[i];
                Kingdom lk = GetLiveKingdom(b.LeaderKingdomId);
                RectTransform bc = CreateAccentedCard(right, CK3WanguoTheme.ColPanel2, CK3WanguoTheme.ColGold);
                RectTransform bh = CreateHRow(bc, 8f);
                CreateFramedFlag(bh, lk != null ? CK3NationalFlagSystem.GetFlagSprite(lk) : GetRealmFlagSprite(b.LeaderKingdomId), 42f, 28f);
                int blocCities = 0, blocArmy = 0;
                for (int m = 0; m < b.MemberIds.Count; m++)
                {
                    Kingdom mk = GetLiveKingdom(b.MemberIds[m]);
                    if (mk != null) { blocCities += mk.countCities(); blocArmy += mk.countTotalWarriors(); }
                }
                CreateText(bh, string.Format("{0}  <color=#A3AEA6>盟主：{1} · {2}国 · {3}城 · 兵{4} · 凝聚力 {5}%</color>",
                    b.Name, b.LeaderName, b.MemberIds.Count, blocCities, blocArmy, b.Cohesion), 12, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, bold: true)
                    .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                CreateProgressBar(bc, Mathf.Clamp01(b.Cohesion / 100f), CK3WanguoTheme.ColGood, 6f);
                // Member rows with 24x16 HD Flags!
                for (int m = 0; m < Math.Min(b.MemberIds.Count, 6); m += 2)
                {
                    RectTransform mRow = CreateHRow(bc, 6f);
                    for (int k2 = 0; k2 < 2 && (m + k2) < Math.Min(b.MemberIds.Count, 6); k2++)
                    {
                        long mid = b.MemberIds[m + k2];
                        Kingdom mk = GetLiveKingdom(mid);
                        RectTransform chip = CreateTableRow(mRow, m + k2, CK3WanguoTheme.ColBgDeep);
                        Sprite mf = GetRealmFlagSprite(mid, mk);
                        if (mf != null) CreateFramedFlag(chip, mf, 24f, 16f);
                        CreateText(chip, CK3HistoryBookSystem.GetRealmDisplayName(mid) + (mk != null ? string.Format(" ({0}城)", mk.countCities()) : string.Empty),
                            11, CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft).gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                        CreateBtn(chip, "Wiki", 42f, 20f, false, false, () => OpenNationWiki(mid));
                    }
                    if (m + 1 >= Math.Min(b.MemberIds.Count, 6)) CreateFlexSpacer(mRow);
                }
            }
        }

        private void BuildGrandWondersBody(Kingdom focus)
        {
            RectTransform col = CreateScrollColumn(_bodyHost, 1f, 0f, 8f);
            List<WonderControlInfo> wonders = CK3GrandStrategyExtras.GetAllWondersWithControllers();
            CreateText(col, string.Format("■ 8 大 3D 世界奇观与全局实效（共 {0} 处）", wonders.Count), 15, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, useDisplayFont: true, bold: true);
            CK3WanguoTheme.CreateFadingRule(col);

            for (int i = 0; i < wonders.Count; i += 2)
            {
                RectTransform row = CreateHRow(col, 10f);
                for (int k = 0; k < 2; k++)
                {
                    if (i + k < wonders.Count) BuildWonderCard(row, wonders[i + k]);
                    else CreateFlexSpacer(row);
                }
            }
        }

        private void BuildWonderCard(Transform parent, WonderControlInfo w)
        {
            Kingdom ctrl = GetLiveKingdom(w.ControllerKingdomId);
            RectTransform card = CreateInnerCard(parent, CK3WanguoTheme.ColPanel2, flexW: 1f);
            RectTransform h = CreateHRow(card, 8f);
            if (ctrl != null) CreateFlagImage(h, CK3NationalFlagSystem.GetFlagSprite(ctrl), 48f, 32f);
            RectTransform m = CreateVCol(h, 2f, flexW: 1f);
            CreateText(m, "★ " + w.NameZh, 14, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, useDisplayFont: true, bold: true);
            CreateText(m, string.Format("归属：{0}（{1}）", w.ControllerName, w.CityName), 12, ctrl != null ? CK3WanguoTheme.ColFg : CK3WanguoTheme.ColDim, TextAnchor.MiddleLeft);
            CreateText(m, "实效：" + w.EffectZh, 11, CK3WanguoTheme.ColGood, TextAnchor.MiddleLeft);
            RectTransform btns = CreateHRow(card, 6f);
            float wx = w.WorldX, wy = w.WorldY;
            CreateBtn(btns, "定位奇观", 84f, 24f, false, false, () => { FocusCameraAt(wx, wy); Close(); });
            if (w.ControllerKingdomId > 0L)
            {
                long cid = w.ControllerKingdomId;
                CreateBtn(btns, "控国 Wiki", 84f, 24f, false, false, () => OpenNationWiki(cid));
            }
        }

        private void BuildGrandSilkBody(Kingdom focus)
        {
            RectTransform col = CreateScrollColumn(_bodyHost, 1f, 0f, 8f);
            List<SilkRoadNode> nodes = CK3GrandStrategyExtras.GetSilkRoadNodes();

            RectTransform topBar = CreateHRow(col, 8f);
            CreateText(topBar, string.Format("■ 欧亚丝绸之路商道重镇（共 {0} 站）", nodes.Count), 15, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, useDisplayFont: true, bold: true)
                .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            CreateBtn(topBar, "丝路/奇观地图模式", 136f, 28f, CK3InstitutionSystem.ActiveCustomMode == CustomMapMode.SilkRoadWonders, false, () =>
            {
                CK3InstitutionSystem.ToggleSilkRoadMode(); Close();
            });
            CreateBtn(topBar, "继承分割预览", 112f, 28f, CK3InstitutionSystem.ActiveCustomMode == CustomMapMode.SuccessionPreview, false, () =>
            {
                CK3InstitutionSystem.ToggleSuccessionPreviewMode(); Close();
            });

            CK3WanguoTheme.CreateFadingRule(col);
            for (int i = 0; i < nodes.Count; i++)
            {
                SilkRoadNode n = nodes[i];
                Kingdom ctrl = GetLiveKingdom(n.ControllerKingdomId);
                RectTransform nc = CreateInnerCard(col, i % 2 == 0 ? CK3WanguoTheme.ColPanel2 : CK3WanguoTheme.ColBgDeep);
                RectTransform nh = CreateHRow(nc, 8f);
                if (ctrl != null) CreateFramedFlag(nh, CK3NationalFlagSystem.GetFlagSprite(ctrl), 36f, 24f);
                else CreateVacantEmblemBox(nh, 36f, 24f, "无主");
                CreateText(nh, string.Format("{0}（{1}） · 控国：{2} · 年岁入 +{3} 金 {4}",
                    n.NameZh, n.CityName, n.ControllerName, n.GoldPerYear, n.Disrupted ? "<color=#E59A86>[战乱中断]</color>" : "<color=#94C49A>[通畅]</color>"),
                    12, CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft).gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                float wx = n.WorldX, wy = n.WorldY;
                long cityId = n.CityId;
                if (focus != null && n.ControllerKingdomId == focus.id)
                {
                    CreateBtn(nh, "护商(-25金)", 84f, 24f, true, false, () =>
                    {
                        string m; CK3GrandStrategyExtras.TryInvestSilkRoadNode(focus, cityId, out m); ShowToast(m); RebuildModal();
                    });
                }
                if (n.ControllerKingdomId > 0L)
                {
                    long ctrlId = n.ControllerKingdomId;
                    CreateBtn(nh, "Wiki", 44f, 24f, false, false, () => OpenNationWiki(ctrlId));
                }
                CreateBtn(nh, "定位", 52f, 24f, false, false, () => { FocusCameraAt(wx, wy); Close(); });
                CreateProgressBar(nc, Mathf.Clamp01(n.Prosperity / 100f), n.Disrupted ? CK3WanguoTheme.ColWarRed : CK3WanguoTheme.ColGold, 6f);
            }
        }

        // =====================================================================
        // Museum-Grade Wiki Helpers (Phase Ribbon, Accented Cards, Table Cells, Badges)
        // =====================================================================

        private static Color PhaseRibbonColor(int idx)
        {
            switch (idx % 5)
            {
                case 0: return CK3WanguoTheme.ColBookJadeInk;
                case 1: return CK3WanguoTheme.ColBookAzureInk;
                case 2: return CK3WanguoTheme.ColBookGoldInk;
                case 3: return new Color(0.55f, 0.31f, 0.14f, 1f);
                default: return CK3WanguoTheme.ColBookRubric;
            }
        }

        private static void BuildPhaseRibbonBar(Transform parent, List<WikiPeriodEntry> periods)
        {
            if (periods == null || periods.Count == 0) return;
            RectTransform row = CreateHRow(parent, 2f);
            LayoutElement rLe = row.GetComponent<LayoutElement>();
            rLe.minHeight = 22f;
            rLe.preferredHeight = 22f;
            rLe.flexibleHeight = 0f;

            for (int i = 0; i < periods.Count; i++)
            {
                WikiPeriodEntry p = periods[i];
                if (p == null) continue;
                float weight = Math.Max(1f, p.EndYear - p.StartYear + 1f);
                GameObject seg = new GameObject("PhaseSeg", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
                seg.transform.SetParent(row, false);
                Image img = seg.GetComponent<Image>();
                img.sprite = CK3WanguoTheme.SpriteWhite;
                Color baseC = PhaseRibbonColor(i);
                img.color = Color.Lerp(baseC, CK3WanguoTheme.ColBookInk, 0.12f);
                img.raycastTarget = false;
                LayoutElement sle = seg.GetComponent<LayoutElement>();
                sle.flexibleWidth = weight;
                sle.minWidth = 44f;
                sle.minHeight = 22f;
                sle.preferredHeight = 22f;

                Text t = CreateText(seg.transform, p.PhaseTitle ?? string.Empty, 11, CK3WanguoTheme.ColBookBtnActiveFg, TextAnchor.MiddleCenter, bold: true);
                RectTransform tRt = t.GetComponent<RectTransform>();
                tRt.anchorMin = Vector2.zero; tRt.anchorMax = Vector2.one;
                tRt.offsetMin = new Vector2(2f, 1f); tRt.offsetMax = new Vector2(-2f, -1f);
            }
        }

        private static void BuildGeneralMedalCard(Transform parent, WikiGeneralEntry g)
        {
            if (g == null) return;
            RectTransform card = CreateAccentedCard(parent, CK3WanguoTheme.ColBookPaperLight, g.Alive ? CK3WanguoTheme.ColBookRubric : CK3WanguoTheme.ColBookInkDim, flexW: 1f);
            CreateText(card, string.Format("★ {0}（{1}）", g.Name ?? "名将", g.Role ?? "统帅"), 12, g.Alive ? CK3WanguoTheme.ColBookInk : CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleLeft, bold: true);
            CreateText(card, string.Format("龄 {0} · 战功斩敌 {1} · {2}", g.Age, g.Kills, g.Alive ? "在世效力" : "留名青史"), 11, CK3WanguoTheme.ColBookInkBody, TextAnchor.MiddleLeft);
        }

        private static RectTransform CreateAccentedCard(Transform parent, Color bgCol, Color accentCol, float flexW = 1f)
        {
            GameObject wrap = new GameObject("AccentCard", typeof(RectTransform), typeof(Image), typeof(Outline), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            wrap.transform.SetParent(parent, false);
            Image bg = wrap.GetComponent<Image>();
            bg.sprite = CK3WanguoTheme.SpriteWhite;
            bg.color = bgCol;
            bg.raycastTarget = false;

            Outline ol = wrap.GetComponent<Outline>();
            ol.effectColor = CK3WanguoTheme.ColBookLine;
            ol.effectDistance = new Vector2(1f, -1f);

            HorizontalLayoutGroup hlg = wrap.GetComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(0, 8, 6, 6);
            hlg.spacing = 8f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;

            LayoutElement wLe = wrap.GetComponent<LayoutElement>();
            wLe.minWidth = 120f;
            wLe.flexibleWidth = flexW;
            wLe.flexibleHeight = 0f;

            // Left vertical accent stripe (3px)
            GameObject bar = new GameObject("AccentBar", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            bar.transform.SetParent(wrap.transform, false);
            Image bImg = bar.GetComponent<Image>();
            bImg.sprite = CK3WanguoTheme.SpriteWhite;
            bImg.color = accentCol;
            bImg.raycastTarget = false;
            LayoutElement bLe = bar.GetComponent<LayoutElement>();
            bLe.minWidth = 3f;
            bLe.preferredWidth = 3f;
            bLe.flexibleWidth = 0f;
            bLe.minHeight = 0f;
            bLe.preferredHeight = 0f;
            bLe.flexibleHeight = 1f;

            RectTransform inner = CreateVCol(wrap.transform, 4f, flexW: 1f);
            return inner;
        }

        private static void CreateInfoboxSubHeader(Transform parent, string title)
        {
            GameObject go = new GameObject("InfSubHdr", typeof(RectTransform), typeof(Image), typeof(Outline), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.sprite = CK3WanguoTheme.SpriteWhite;
            img.color = CK3WanguoTheme.ColBookPaperDeep;
            img.raycastTarget = false;
            Outline ol = go.GetComponent<Outline>();
            ol.effectColor = CK3WanguoTheme.ColBookLineStrong;
            ol.effectDistance = new Vector2(1f, -1f);
            LayoutElement le = go.GetComponent<LayoutElement>();
            le.minHeight = 24f;
            le.preferredHeight = 24f;
            le.flexibleWidth = 1f;
            le.flexibleHeight = 0f;

            Text t = CreateText(go.transform, "■ " + title, 12, CK3WanguoTheme.ColBookRubric, TextAnchor.MiddleCenter, useDisplayFont: true, bold: true);
            RectTransform rt = t.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(6f, 2f); rt.offsetMax = new Vector2(-6f, -2f);
        }

        private static void CreateStatusBadge(Transform parent, string text, Color col)
        {
            GameObject go = new GameObject("Badge", typeof(RectTransform), typeof(Image), typeof(Outline), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.sprite = CK3WanguoTheme.SpriteWhite;
            img.color = Color.Lerp(CK3WanguoTheme.ColBookPaperLight, col, 0.14f);
            img.raycastTarget = false;
            Outline ol = go.GetComponent<Outline>();
            ol.effectColor = new Color(col.r, col.g, col.b, 0.75f);
            ol.effectDistance = new Vector2(1f, -1f);
            LayoutElement le = go.GetComponent<LayoutElement>();
            le.minHeight = 22f;
            le.preferredHeight = 22f;
            le.minWidth = Mathf.Clamp(text.Length * 11f + 16f, 52f, 170f);
            le.preferredWidth = le.minWidth;

            Text t = CreateText(go.transform, text, 11, col, TextAnchor.MiddleCenter, bold: true);
            RectTransform rt = t.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(4f, 1f); rt.offsetMax = new Vector2(-4f, -1f);
        }

        private static Text CreateProseText(Transform parent, string content, int fontSize, Color color)
        {
            Text t = CreateText(parent, content, fontSize, color, TextAnchor.UpperLeft);
            t.lineSpacing = 1.32f;
            return t;
        }

        private static void CreateFixedCell(Transform parent, string text, float width, Color col, TextAnchor align, bool bold)
        {
            Text t = CreateText(parent, text, 11, col, align, bold: bold);
            LayoutElement le = t.gameObject.AddComponent<LayoutElement>();
            le.minWidth = width;
            le.preferredWidth = width;
            le.flexibleWidth = 0f;
        }

        private static void CreateFlexCell(Transform parent, string text, Color col, TextAnchor align, bool bold)
        {
            Text t = CreateText(parent, text, 12, col, align, bold: bold);
            LayoutElement le = t.gameObject.AddComponent<LayoutElement>();
            le.minWidth = 60f;
            le.flexibleWidth = 1f;
        }

        // =====================================================================
        // UGUI Clean Component Builders (0px sharp corners, zero Emoji, cached fonts)
        // =====================================================================

        private RectTransform CreateScrollColumn(Transform parent, float flexW, float fixedW, float spacing, bool goldBorder = false)
        {
            ScrollRect unused;
            return CreateScrollColumnWithRef(parent, flexW, fixedW, spacing, out unused, goldBorder);
        }

        private RectTransform CreateScrollColumnWithRef(Transform parent, float flexW, float fixedW, float spacing, out ScrollRect outSr, bool goldBorder = false)
        {
            GameObject go = new GameObject("ScrollCol", typeof(RectTransform), typeof(Image), typeof(ScrollRect), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            Image bg = go.GetComponent<Image>();
            bg.sprite = CK3WanguoTheme.SpriteWhite;
            bg.color = goldBorder ? CK3WanguoTheme.ColBookPaperWarm : CK3WanguoTheme.ColBookPaper;

            // Song/Ming woodblock double-line black ink rule border (双边乌丝栏)
            GameObject frameGo = new GameObject("BookDoubleFrame", typeof(RectTransform), typeof(Image));
            frameGo.transform.SetParent(go.transform, false);
            RectTransform fRt = frameGo.GetComponent<RectTransform>();
            fRt.anchorMin = Vector2.zero;
            fRt.anchorMax = Vector2.one;
            fRt.offsetMin = Vector2.zero;
            fRt.offsetMax = Vector2.zero;
            Image fImg = frameGo.GetComponent<Image>();
            fImg.sprite = CK3WanguoTheme.SpriteBookDoubleFrame;
            fImg.type = Image.Type.Sliced;
            fImg.color = Color.white;
            fImg.raycastTarget = false;

            LayoutElement le = go.GetComponent<LayoutElement>();
            if (fixedW > 0f) { le.minWidth = fixedW; le.preferredWidth = fixedW; le.flexibleWidth = 0f; }
            else { le.flexibleWidth = Math.Max(0.1f, flexW); }
            le.flexibleHeight = 1f;

            GameObject vp = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
            vp.transform.SetParent(go.transform, false);
            RectTransform vpRt = vp.GetComponent<RectTransform>();
            vpRt.anchorMin = Vector2.zero;
            vpRt.anchorMax = Vector2.one;
            vpRt.offsetMin = new Vector2(9f, 9f);
            vpRt.offsetMax = new Vector2(-9f, -9f);

            GameObject content = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            content.transform.SetParent(vp.transform, false);
            RectTransform cRt = content.GetComponent<RectTransform>();
            cRt.anchorMin = new Vector2(0f, 1f);
            cRt.anchorMax = new Vector2(1f, 1f);
            cRt.pivot = new Vector2(0.5f, 1f);
            cRt.offsetMin = Vector2.zero;
            cRt.offsetMax = Vector2.zero;

            VerticalLayoutGroup vlg = content.GetComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(6, 6, 6, 12);
            vlg.spacing = spacing;
            vlg.childAlignment = TextAnchor.UpperLeft;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            ContentSizeFitter csf = content.GetComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            ScrollRect sr = go.GetComponent<ScrollRect>();
            sr.viewport = vpRt;
            sr.content = cRt;
            sr.horizontal = false;
            sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Clamped;
            sr.scrollSensitivity = 36f;
            _activeScrolls.Add(sr);
            outSr = sr;
            return cRt;
        }

        private static void CreateBookSpineDivider(Transform parent, string volLabel)
        {
            GameObject go = new GameObject("BookSpineDivider", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.sprite = CK3WanguoTheme.SpriteBookSpine;
            img.color = Color.white;
            img.raycastTarget = false;

            LayoutElement le = go.GetComponent<LayoutElement>();
            le.minWidth = 26f;
            le.preferredWidth = 26f;
            le.flexibleWidth = 0f;
            le.flexibleHeight = 1f;

            if (!string.IsNullOrEmpty(volLabel))
            {
                Text t = CreateText(go.transform, "魚\n尾\n·\n" + volLabel, 10, CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleCenter, useDisplayFont: true, bold: false);
                t.lineSpacing = 1.15f;
                RectTransform tRt = t.GetComponent<RectTransform>();
                tRt.anchorMin = Vector2.zero;
                tRt.anchorMax = Vector2.one;
                tRt.offsetMin = new Vector2(2f, 20f);
                tRt.offsetMax = new Vector2(-2f, -20f);
            }
        }

        private RectTransform CreateAnchoredSection(Transform parent, string key, string heading)
        {
            RectTransform panel = CreateSectionPanel(parent, heading);
            _wikiAnchors[key] = panel;
            return panel;
        }

        private void CreateTocBtn(Transform parent, string label, string key)
        {
            CreateBtn(parent, label, 0f, 24f, false, false, () => ScrollWikiToAnchor(key), flexW: 1f);
        }

        private void ScrollWikiToAnchor(string key)
        {
            RectTransform target;
            if (_wikiLeftScroll == null || !_wikiAnchors.TryGetValue(key, out target) || target == null) return;
            RectTransform content = _wikiLeftScroll.content;
            if (content == null) return;
            Canvas.ForceUpdateCanvases();
            _wikiLeftScroll.StopMovement();
            float contentH = content.rect.height;
            float viewH = _wikiLeftScroll.viewport != null ? _wikiLeftScroll.viewport.rect.height : 400f;
            float maxScroll = Math.Max(0f, contentH - viewH);
            float targetTopY = Math.Max(0f, -(target.localPosition.y + target.rect.yMax) - 6f);
            content.anchoredPosition = new Vector2(0f, Mathf.Clamp(targetTopY, 0f, maxScroll));
        }

        private void BuildWikiLinkChipStrip(Transform parent, List<WikiLinkEntry> links)
        {
            if (links == null || links.Count == 0) return;
            for (int i = 0; i < links.Count; i += 3)
            {
                RectTransform row = CreateHRow(parent, 6f);
                for (int k = 0; k < 3; k++)
                {
                    if (i + k >= links.Count) { CreateFlexSpacer(row); continue; }
                    WikiLinkEntry lk = links[i + k];
                    if (lk == null) { CreateFlexSpacer(row); continue; }
                    string txt = string.IsNullOrEmpty(lk.Tag) ? lk.Label : string.Format("[{0}] {1}", lk.Tag, lk.Label);
                    long trid = lk.TargetRealmId;
                    int tt = lk.TitleTier, ti = lk.TitleIdx;
                    bool isRealmJump = trid > 0L && tt < 0;
                    if (isRealmJump)
                    {
                        RectTransform chip = CreateTableRow(row, i + k, CK3WanguoTheme.ColBookPaperCard);
                        chip.GetComponent<LayoutElement>().flexibleWidth = 1f;
                        Sprite rf = GetRealmFlagSprite(trid);
                        if (rf != null) CreateFramedFlag(chip, rf, 24f, 16f);
                        CreateBtn(chip, txt, 0f, 22f, false, false, () => OpenNationWiki(trid), flexW: 1f);
                    }
                    else
                    {
                        CreateBtn(row, txt, 0f, 24f, false, false, () =>
                        {
                            if (trid > 0L) OpenNationWiki(trid);
                            else if (tt >= 0 && ti >= 0) OpenDeJureTitle(tt, ti, GetFocusLiveKingdom());
                        }, flexW: 1f);
                    }
                }
            }
        }

        private void RenderBreakdownList(Transform parent, List<OpinionModifier> mods)
        {
            if (mods == null || mods.Count == 0)
            {
                CreateText(parent, "无额外修正项。", 11, CK3WanguoTheme.ColBookInkDim, TextAnchor.MiddleLeft);
                return;
            }
            for (int i = 0; i < mods.Count; i++)
            {
                Color c = mods[i].Value > 0 ? CK3WanguoTheme.ColBookJadeInk : (mods[i].Value < 0 ? CK3WanguoTheme.ColBookRubric : CK3WanguoTheme.ColBookInkMuted);
                CreateKeyValueRow(parent, i, mods[i].Label, mods[i].Value.ToString("+#;-#;0"), c);
            }
        }

        private static RectTransform CreateSectionPanel(Transform parent, string title)
        {
            GameObject go = new GameObject("SecPanel", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            VerticalLayoutGroup vlg = go.GetComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(2, 2, 4, 4);
            vlg.spacing = 6f;
            vlg.childAlignment = TextAnchor.UpperLeft;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            LayoutElement le = go.GetComponent<LayoutElement>();
            le.flexibleWidth = 1f;
            le.flexibleHeight = 0f;

            CreateText(go.transform, title, 14, CK3WanguoTheme.ColBookRubric, TextAnchor.MiddleLeft, useDisplayFont: true, bold: true);
            CK3WanguoTheme.CreateBookRule(go.transform);
            return go.GetComponent<RectTransform>();
        }

        private static RectTransform CreateInnerCard(Transform parent, Color bgCol, float flexW = 0f)
        {
            GameObject go = new GameObject("InnerCard", typeof(RectTransform), typeof(Image), typeof(Outline), typeof(VerticalLayoutGroup), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.sprite = CK3WanguoTheme.SpriteWhite;
            img.color = bgCol;
            img.raycastTarget = false;

            Outline ol = go.GetComponent<Outline>();
            ol.effectColor = CK3WanguoTheme.ColBookLine;
            ol.effectDistance = new Vector2(1f, -1f);

            VerticalLayoutGroup vlg = go.GetComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(8, 8, 6, 6);
            vlg.spacing = 4f;
            vlg.childAlignment = TextAnchor.UpperLeft;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            LayoutElement le = go.GetComponent<LayoutElement>();
            if (flexW > 0f) le.minWidth = 120f;
            le.flexibleWidth = flexW > 0f ? flexW : 1f;
            le.flexibleHeight = 0f;
            return go.GetComponent<RectTransform>();
        }

        private static RectTransform CreateClickableCard(Transform parent, Color bgCol, UnityAction onClick, float flexW = 1f)
        {
            GameObject go = new GameObject("ClickCard", typeof(RectTransform), typeof(Image), typeof(Button), typeof(Outline), typeof(VerticalLayoutGroup), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.sprite = CK3WanguoTheme.SpriteWhite;
            img.color = bgCol;

            Outline ol = go.GetComponent<Outline>();
            ol.effectColor = CK3WanguoTheme.ColBookLineStrong;
            ol.effectDistance = new Vector2(1f, -1f);

            Button btn = go.GetComponent<Button>();
            btn.targetGraphic = img;
            ColorBlock cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.07f, 1.05f, 1.01f, 1f);
            cb.pressedColor = new Color(0.88f, 0.85f, 0.78f, 1f);
            btn.colors = cb;
            if (onClick != null) btn.onClick.AddListener(onClick);

            VerticalLayoutGroup vlg = go.GetComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(8, 8, 6, 6);
            vlg.spacing = 3f;
            vlg.childAlignment = TextAnchor.UpperLeft;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            LayoutElement le = go.GetComponent<LayoutElement>();
            le.minWidth = 120f;
            le.flexibleWidth = flexW;
            le.flexibleHeight = 0f;
            return go.GetComponent<RectTransform>();
        }

        private static void CreateKpiCard(Transform parent, string label, string val, string sub, Color valCol)
        {
            RectTransform c = CreateInnerCard(parent, CK3WanguoTheme.ColBookPaperCard, flexW: 1f);
            LayoutElement le = c.GetComponent<LayoutElement>();
            le.minWidth = 180f;
            le.minHeight = 74f;
            le.preferredHeight = 74f;
            le.flexibleHeight = 0f;

            // Classic double-line book border around KPI card
            GameObject frGo = new GameObject("KpiDoubleFrame", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            frGo.transform.SetParent(c, false);
            RectTransform fRt = frGo.GetComponent<RectTransform>();
            fRt.anchorMin = Vector2.zero; fRt.anchorMax = Vector2.one;
            fRt.offsetMin = Vector2.zero; fRt.offsetMax = Vector2.zero;
            Image fImg = frGo.GetComponent<Image>();
            fImg.sprite = CK3WanguoTheme.SpriteBookDoubleFrame;
            fImg.type = Image.Type.Sliced;
            fImg.color = Color.white;
            fImg.raycastTarget = false;
            frGo.GetComponent<LayoutElement>().ignoreLayout = true;

            CreateText(c, label, 11, CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleLeft);
            CreateText(c, val, 18, valCol, TextAnchor.MiddleLeft, useDisplayFont: true, bold: true);
            CreateText(c, sub, 11, CK3WanguoTheme.ColBookInkDim, TextAnchor.MiddleLeft);
        }

        private static InputField CreateSearchInput(Transform parent, string curVal, string placeholder, Action<string> onEndEdit)
        {
            GameObject go = new GameObject("SearchInput", typeof(RectTransform), typeof(Image), typeof(Outline), typeof(InputField), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            Image bg = go.GetComponent<Image>();
            bg.sprite = CK3WanguoTheme.SpriteWhite;
            bg.color = CK3WanguoTheme.ColBookPaperLight;
            Outline ol = go.GetComponent<Outline>();
            ol.effectColor = CK3WanguoTheme.ColBookLineStrong;
            ol.effectDistance = new Vector2(1f, -1f);

            LayoutElement le = go.GetComponent<LayoutElement>();
            le.flexibleWidth = 1f;
            le.minHeight = 28f;
            le.preferredHeight = 28f;

            Text ph = CreateText(go.transform, placeholder, 12, CK3WanguoTheme.ColBookInkDim, TextAnchor.MiddleLeft);
            RectTransform phRt = ph.GetComponent<RectTransform>();
            phRt.anchorMin = Vector2.zero; phRt.anchorMax = Vector2.one;
            phRt.offsetMin = new Vector2(8f, 2f); phRt.offsetMax = new Vector2(-8f, -2f);

            Text txt = CreateText(go.transform, curVal ?? string.Empty, 12, CK3WanguoTheme.ColBookInk, TextAnchor.MiddleLeft);
            txt.supportRichText = false;
            RectTransform tRt = txt.GetComponent<RectTransform>();
            tRt.anchorMin = Vector2.zero; tRt.anchorMax = Vector2.one;
            tRt.offsetMin = new Vector2(8f, 2f); tRt.offsetMax = new Vector2(-8f, -2f);

            InputField inp = go.GetComponent<InputField>();
            inp.textComponent = txt;
            inp.placeholder = ph;
            inp.text = curVal ?? string.Empty;
            inp.caretColor = CK3WanguoTheme.ColBookRubric;
            if (onEndEdit != null) inp.onEndEdit.AddListener((s) => onEndEdit(s));
            return inp;
        }

        private static Slider CreateCompactSlider(Transform parent, int minVal, int maxVal, int curVal)
        {
            GameObject go = new GameObject("EpochSlider", typeof(RectTransform), typeof(Slider), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            LayoutElement le = go.GetComponent<LayoutElement>();
            le.minWidth = 140f;
            le.flexibleWidth = 1.4f;
            le.minHeight = 22f;
            le.preferredHeight = 22f;
            le.flexibleHeight = 0f;

            // Track background
            GameObject bgGo = new GameObject("Bg", typeof(RectTransform), typeof(Image));
            bgGo.transform.SetParent(go.transform, false);
            RectTransform bgRt = bgGo.GetComponent<RectTransform>();
            bgRt.anchorMin = new Vector2(0f, 0.5f);
            bgRt.anchorMax = new Vector2(1f, 0.5f);
            bgRt.sizeDelta = new Vector2(0f, 6f);
            Image bgImg = bgGo.GetComponent<Image>();
            bgImg.sprite = CK3WanguoTheme.SpriteWhite;
            bgImg.color = CK3WanguoTheme.ColBookPaperDeep;

            // Fill area
            GameObject fillArea = new GameObject("FillArea", typeof(RectTransform));
            fillArea.transform.SetParent(go.transform, false);
            RectTransform faRt = fillArea.GetComponent<RectTransform>();
            faRt.anchorMin = new Vector2(0f, 0.5f);
            faRt.anchorMax = new Vector2(1f, 0.5f);
            faRt.sizeDelta = new Vector2(-10f, 6f);
            GameObject fillGo = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            fillGo.transform.SetParent(fillArea.transform, false);
            RectTransform fRt = fillGo.GetComponent<RectTransform>();
            fRt.anchorMin = Vector2.zero; fRt.anchorMax = Vector2.one;
            fRt.offsetMin = Vector2.zero; fRt.offsetMax = Vector2.zero;
            Image fImg = fillGo.GetComponent<Image>();
            fImg.sprite = CK3WanguoTheme.SpriteWhite;
            fImg.color = CK3WanguoTheme.ColBookRubric;

            // Handle slide area
            GameObject handleArea = new GameObject("HandleArea", typeof(RectTransform));
            handleArea.transform.SetParent(go.transform, false);
            RectTransform haRt = handleArea.GetComponent<RectTransform>();
            haRt.anchorMin = Vector2.zero; haRt.anchorMax = Vector2.one;
            haRt.offsetMin = new Vector2(6f, 0f); haRt.offsetMax = new Vector2(-6f, 0f);
            GameObject handleGo = new GameObject("Handle", typeof(RectTransform), typeof(Image), typeof(Outline));
            handleGo.transform.SetParent(handleArea.transform, false);
            RectTransform hRt = handleGo.GetComponent<RectTransform>();
            hRt.sizeDelta = new Vector2(12f, 18f);
            Image hImg = handleGo.GetComponent<Image>();
            hImg.sprite = CK3WanguoTheme.SpriteWhite;
            hImg.color = CK3WanguoTheme.ColBookSealBg;
            Outline hOl = handleGo.GetComponent<Outline>();
            hOl.effectColor = CK3WanguoTheme.ColBookInk;
            hOl.effectDistance = new Vector2(1f, -1f);

            Slider sl = go.GetComponent<Slider>();
            sl.targetGraphic = hImg;
            sl.fillRect = fRt;
            sl.handleRect = hRt;
            sl.direction = Slider.Direction.LeftToRight;
            sl.wholeNumbers = true;
            sl.minValue = minVal;
            sl.maxValue = Math.Max(minVal, maxVal);
            sl.SetValueWithoutNotify(Mathf.Clamp(curVal, minVal, Math.Max(minVal, maxVal)));
            return sl;
        }

        private static void SetBtnActiveStyle(Button btn, bool active)
        {
            if (btn == null) return;
            Image bg = btn.GetComponent<Image>();
            if (bg != null)
                bg.color = active ? CK3WanguoTheme.ColBookBtnActiveBg : CK3WanguoTheme.ColBookBtnBg;
            Outline ol = btn.GetComponent<Outline>();
            if (ol != null)
                ol.effectColor = active ? CK3WanguoTheme.ColBookRubric : CK3WanguoTheme.ColBookLineStrong;
            Text t = btn.GetComponentInChildren<Text>();
            if (t != null)
            {
                t.color = active ? CK3WanguoTheme.ColBookBtnActiveFg : CK3WanguoTheme.ColBookInk;
                t.fontStyle = active ? FontStyle.Bold : FontStyle.Normal;
            }
        }

        private static RectTransform CreateHRow(Transform parent, float spacing)
        {
            GameObject go = new GameObject("HRow", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            HorizontalLayoutGroup hlg = go.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = spacing;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;
            LayoutElement hLe = go.GetComponent<LayoutElement>();
            hLe.flexibleWidth = 1f;
            hLe.flexibleHeight = 0f;
            return go.GetComponent<RectTransform>();
        }

        private static RectTransform CreateVCol(Transform parent, float spacing, float flexW = 1f)
        {
            GameObject go = new GameObject("VCol", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            VerticalLayoutGroup vlg = go.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = spacing;
            vlg.childAlignment = TextAnchor.UpperLeft;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            LayoutElement vLe = go.GetComponent<LayoutElement>();
            vLe.minWidth = 80f;
            vLe.flexibleWidth = flexW;
            vLe.flexibleHeight = 0f;
            return go.GetComponent<RectTransform>();
        }

        private static RectTransform CreateTableRow(Transform parent, int idx, Color? overrideBg = null)
        {
            GameObject go = new GameObject("TableRow", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            Image bg = go.GetComponent<Image>();
            bg.sprite = CK3WanguoTheme.SpriteWhite;
            bg.color = overrideBg.HasValue ? overrideBg.Value : (idx % 2 == 0 ? CK3WanguoTheme.ColBookPaperLight : CK3WanguoTheme.ColBookPaperAlt);
            bg.raycastTarget = false;

            HorizontalLayoutGroup hlg = go.GetComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(8, 8, 4, 4);
            hlg.spacing = 6f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            LayoutElement le = go.GetComponent<LayoutElement>();
            le.minHeight = 26f;
            le.flexibleWidth = 1f;
            le.flexibleHeight = 0f;
            return go.GetComponent<RectTransform>();
        }

        private static void CreateKeyValueRow(Transform parent, int idx, string k, string v, Color vCol)
        {
            RectTransform r = CreateTableRow(parent, idx);
            Text kt = CreateText(r, k, 12, CK3WanguoTheme.ColBookInkMuted, TextAnchor.MiddleLeft);
            LayoutElement kle = kt.gameObject.AddComponent<LayoutElement>();
            kle.minWidth = 86f;
            kle.flexibleWidth = 0.42f;
            Text vt = CreateText(r, v, 12, vCol, TextAnchor.MiddleRight);
            vt.gameObject.AddComponent<LayoutElement>().flexibleWidth = 0.58f;
        }

        private static void CreateSubTab(Transform parent, string label, bool active, UnityAction onClick)
        {
            CreateBtn(parent, label, 92f, 28f, active, false, onClick);
        }

        private static Button CreateBtn(Transform parent, string label, float width, float height, bool active, bool danger, UnityAction onClick, float flexW = 0f)
        {
            GameObject go = new GameObject("Btn_" + label, typeof(RectTransform), typeof(Image), typeof(Outline), typeof(Button), typeof(LayoutElement));
            go.transform.SetParent(parent, false);

            Image bg = go.GetComponent<Image>();
            if (danger)
            {
                bg.sprite = CK3WanguoTheme.SpriteBookSeal;
                bg.type = Image.Type.Sliced;
                bg.color = Color.white;
            }
            else
            {
                bg.sprite = CK3WanguoTheme.SpriteWhite;
                bg.color = active ? CK3WanguoTheme.ColBookBtnActiveBg : CK3WanguoTheme.ColBookBtnBg;
            }

            Outline ol = go.GetComponent<Outline>();
            ol.effectColor = danger ? CK3WanguoTheme.ColBookRubric : (active ? CK3WanguoTheme.ColBookRubric : CK3WanguoTheme.ColBookLineStrong);
            ol.effectDistance = new Vector2(1f, -1f);

            Button btn = go.GetComponent<Button>();
            btn.targetGraphic = bg;
            ColorBlock cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = (active || danger) ? new Color(1.14f, 1.08f, 1.02f, 1f) : new Color(1.07f, 1.05f, 1.01f, 1f);
            cb.pressedColor = new Color(0.86f, 0.82f, 0.74f, 1f);
            btn.colors = cb;
            if (onClick != null) btn.onClick.AddListener(onClick);

            LayoutElement le = go.GetComponent<LayoutElement>();
            if (width > 0f) { le.minWidth = width; le.preferredWidth = width; }
            if (flexW > 0f) le.flexibleWidth = flexW;
            le.minHeight = height;
            le.preferredHeight = height;

            Text t = CreateText(go.transform, label, 12, danger ? CK3WanguoTheme.ColBookSealInk : (active ? CK3WanguoTheme.ColBookBtnActiveFg : CK3WanguoTheme.ColBookInk), TextAnchor.MiddleCenter, bold: active || danger);
            RectTransform tRt = t.GetComponent<RectTransform>();
            tRt.anchorMin = Vector2.zero; tRt.anchorMax = Vector2.one;
            tRt.offsetMin = new Vector2(4f, 1f); tRt.offsetMax = new Vector2(-4f, -1f);
            return btn;
        }

        private static Text CreateText(Transform parent, string content, int fontSize, Color color, TextAnchor align, bool useDisplayFont = false, bool bold = false)
        {
            GameObject go = new GameObject("Txt", typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            Text t = go.GetComponent<Text>();
            t.font = useDisplayFont ? CK3WanguoTheme.ResolveDisplayFont() : CK3WanguoTheme.ResolveUiFont();
            t.text = content ?? string.Empty;
            t.fontSize = fontSize;
            t.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            t.color = color;
            t.alignment = align;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.supportRichText = true;
            t.raycastTarget = false;
            return t;
        }

        private static void CreateFlagImage(Transform parent, Sprite flagSp, float width, float height)
        {
            GameObject go = new GameObject("Flag", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.sprite = flagSp != null ? flagSp : CK3WanguoTheme.SpriteWhite;
            img.color = flagSp != null ? Color.white : CK3WanguoTheme.ColBookPaperDeep;
            img.preserveAspect = true;
            img.raycastTarget = false;
            LayoutElement le = go.GetComponent<LayoutElement>();
            le.minWidth = width; le.preferredWidth = width;
            le.minHeight = height; le.preferredHeight = height;
            le.flexibleWidth = 0f; le.flexibleHeight = 0f;
        }

        private static void CreateFramedFlag(Transform parent, Sprite flagSp, float width, float height)
        {
            GameObject go = new GameObject("FramedFlag", typeof(RectTransform), typeof(Image), typeof(Outline), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.sprite = flagSp != null ? flagSp : CK3WanguoTheme.SpriteWhite;
            img.color = flagSp != null ? Color.white : CK3WanguoTheme.ColBookPaperDeep;
            img.preserveAspect = true;
            img.raycastTarget = false;
            Outline ol = go.GetComponent<Outline>();
            ol.effectColor = CK3WanguoTheme.ColBookLineStrong;
            ol.effectDistance = new Vector2(1f, -1f);
            LayoutElement le = go.GetComponent<LayoutElement>();
            le.minWidth = width; le.preferredWidth = width;
            le.minHeight = height; le.preferredHeight = height;
            le.flexibleWidth = 0f; le.flexibleHeight = 0f;
        }

        private static void CreateVacantEmblemBox(Transform parent, float width, float height, string label)
        {
            GameObject go = new GameObject("VacantFlag", typeof(RectTransform), typeof(Image), typeof(Outline), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.sprite = CK3WanguoTheme.SpriteWhite;
            img.color = CK3WanguoTheme.ColBookPaperAlt;
            img.raycastTarget = false;
            Outline ol = go.GetComponent<Outline>();
            ol.effectColor = CK3WanguoTheme.ColBookLineStrong;
            ol.effectDistance = new Vector2(1f, -1f);
            LayoutElement le = go.GetComponent<LayoutElement>();
            le.minWidth = width; le.preferredWidth = width;
            le.minHeight = height; le.preferredHeight = height;
            le.flexibleWidth = 0f; le.flexibleHeight = 0f;
            Text t = CreateText(go.transform, label, width >= 36f ? 10 : 9, CK3WanguoTheme.ColBookInkDim, TextAnchor.MiddleCenter);
            RectTransform rt = t.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
        }

        private Sprite GetRealmFlagSprite(long realmId, Kingdom liveHint = null)
        {
            if (liveHint != null && liveHint.isAlive()) return CK3NationalFlagSystem.GetFlagSprite(liveHint);
            if (realmId <= 0L) return null;
            Kingdom live = GetLiveKingdom(realmId);
            if (live != null) return CK3NationalFlagSystem.GetFlagSprite(live);
            FallenRealmRecord rec;
            if (CK3KingdomArchive.TryGetRecord(realmId, out rec) && rec != null)
                return CK3NationalFlagSystem.GetFlagSpriteForRecord(rec.Id, rec.Name, rec.ColorHex, CK3InstitutionSystem.ArchWestern, rec.Tier);
            return null;
        }

        private void UpdateHeaderFocusStrip()
        {
            // Highlight active module quick-switcher button
            for (int i = 0; i < _moduleBtns.Length; i++)
            {
                Button b = _moduleBtns[i];
                if (b == null) continue;
                bool active = (_module == i);
                SetBtnActiveStyle(b, active);
            }

            if (_module == ModWiki && _subTab == WikiSubHouses && _focusHouseId > 0L)
            {
                DynastyHouseRecord fh = CK3DynastySystem.GetHouse(_focusHouseId);
                if (fh != null)
                {
                    if (_headerTitle != null) _headerTitle.text = "世家宗譜 · " + (fh.Name ?? "名门世家");
                    bool hasRealmFlag = fh.CurrentRealmId > 0L;
                    if (_headerFlagGo != null) _headerFlagGo.SetActive(hasRealmFlag);
                    if (hasRealmFlag && _headerFlagImg != null) _headerFlagImg.sprite = GetRealmFlagSprite(fh.CurrentRealmId);
                    if (_headerTierGo != null) _headerTierGo.SetActive(true);
                    Color hc = CK3WanguoTheme.ColBookRubric;
                    if (_headerTierBg != null) _headerTierBg.color = Color.Lerp(CK3WanguoTheme.ColBookPaperLight, hc, 0.16f);
                    if (_headerTierTxt != null) { _headerTierTxt.text = CK3DynastySystem.GetNamingStyleLabelZh(fh.NamingStyle); _headerTierTxt.color = hc; }
                    if (_headerSubtitle != null)
                    {
                        _headerSubtitle.gameObject.SetActive(true);
                        _headerSubtitle.text = string.Format("{0} · 声望 {1} · 在世 {2}/{3} 人 · {4}",
                            CK3DynastySystem.GetRenownTierZh(fh.Renown, fh.IsRoyal), fh.Renown, fh.AliveMemberCount, fh.TotalRecordedMembers,
                            fh.IsAlive ? "存续中" : "已绝嗣");
                    }
                    return;
                }
            }

            Kingdom focus = GetFocusLiveKingdom() ?? ResolveFallbackKingdom();
            bool showRealm = focus != null && _module != ModScenarios && !(_module == ModWiki && (_subTab == WikiSubHome || _subTab == WikiSubHouses));
            if (!showRealm && _module == ModWiki && _subTab == WikiSubNation && _focusRealmId > 0L)
            {
                // Fallen realm Wiki: show archived flag + fallen summary
                FallenRealmRecord rec;
                if (CK3KingdomArchive.TryGetRecord(_focusRealmId, out rec) && rec != null)
                {
                    if (_headerFlagGo != null) _headerFlagGo.SetActive(true);
                    if (_headerFlagImg != null) _headerFlagImg.sprite = GetRealmFlagSprite(_focusRealmId);
                    if (_headerTierGo != null) _headerTierGo.SetActive(true);
                    Color tc = TierBadgeColor(rec.Tier);
                    if (_headerTierBg != null) _headerTierBg.color = Color.Lerp(CK3WanguoTheme.ColBookPaperLight, tc, 0.16f);
                    if (_headerTierTxt != null) { _headerTierTxt.text = CK3InstitutionSystem.TierLabel(rec.Tier); _headerTierTxt.color = tc; }
                    if (_headerSubtitle != null)
                    {
                        _headerSubtitle.gameObject.SetActive(true);
                        _headerSubtitle.text = string.Format("历史古国 · 第{0}—{1}年 · 峰{2}城 · 峰民{3}", rec.FoundedYear, rec.FallenYear, rec.PeakCities, rec.PeakPop);
                    }
                    return;
                }
            }

            if (_headerFlagGo != null) _headerFlagGo.SetActive(showRealm);
            if (_headerTierGo != null) _headerTierGo.SetActive(showRealm);
            if (!showRealm)
            {
                if (_headerSubtitle != null)
                {
                    _headerSubtitle.gameObject.SetActive(true);
                    _headerSubtitle.text = _module == ModScenarios
                        ? "7 大万国地貌版型与 7 大经典历史剧本 · 启动一律保持纯观察模式"
                        : string.Format("第 {0} 年 · 万国史册与帝国通鉴全览", Date.getCurrentYear());
                }
                return;
            }

            KingdomInstitution info = CK3InstitutionSystem.GetInfo(focus);
            int tier = info != null ? info.Tier : CK3InstitutionSystem.TierKingdom;
            int gov = info != null ? info.Gov : CK3InstitutionSystem.GovFeudal;
            int mandate = info != null ? info.Mandate : 65;
            Actor ruler = CK3PersonalDiplomacySystem.GetRulerOf(focus);
            string rName = ruler != null ? ruler.getName() : "摄政";

            if (_headerFlagImg != null) _headerFlagImg.sprite = CK3NationalFlagSystem.GetFlagSprite(focus);
            Color tierCol = TierBadgeColor(tier);
            if (_headerTierBg != null) _headerTierBg.color = Color.Lerp(CK3WanguoTheme.ColBookPaperLight, tierCol, 0.16f);
            if (_headerTierTxt != null) { _headerTierTxt.text = CK3InstitutionSystem.TierLabel(tier); _headerTierTxt.color = tierCol; }
            if (_headerSubtitle != null)
            {
                _headerSubtitle.gameObject.SetActive(true);
                _headerSubtitle.text = string.Format("{0} · 君主：{1} · 天命 {2} · 直辖 {3}/{4} · 城邑 {5} · 兵力 {6} · 人口 {7}",
                    CK3InstitutionSystem.GovLabel(gov), rName, mandate, focus.countCities(), focus.getMaxCities(),
                    focus.countCities(), focus.countTotalWarriors(), focus.getPopulationPeople());
            }
        }

        private static Color TierBadgeColor(int tier)
        {
            switch (tier)
            {
                case CK3InstitutionSystem.TierHegemony: return CK3WanguoTheme.ColBookRubric;
                case CK3InstitutionSystem.TierEmpire: return new Color(0.46f, 0.18f, 0.44f, 1f);
                case CK3InstitutionSystem.TierKingdom: return CK3WanguoTheme.ColBookGoldInk;
                case CK3InstitutionSystem.TierDuchy: return CK3WanguoTheme.ColBookAzureInk;
                case CK3InstitutionSystem.TierMarquessate: return CK3WanguoTheme.ColBookJadeInk;
                default: return CK3WanguoTheme.ColBookInkMuted;
            }
        }

        private static string BuildDeJureLineageText(int tier, int idx)
        {
            List<string> parts = new List<string>(4);
            int curT = tier, curI = idx;
            while (curT >= CK3InstitutionSystem.TierCounty && curT < CK3InstitutionSystem.TierHegemony && curI >= 0)
            {
                DeJureTitle dt = CK3InstitutionSystem.GetDeJureTitle(curT, curI);
                if (dt == null || dt.Parent < 0) break;
                curT++;
                curI = dt.Parent;
                DeJureTitle pt = CK3InstitutionSystem.GetDeJureTitle(curT, curI);
                if (pt != null && pt.Named && !string.IsNullOrEmpty(pt.Display)) parts.Add(pt.Display);
            }
            return parts.Count > 0 ? string.Join(" → ", parts.ToArray()) : "最高层级法理头衔";
        }

        private static void CountTitleDirectAndVassalCities(Kingdom k, int tier, int idx, out int directCount, out int vassalCount, out int totalCount)
        {
            directCount = 0; vassalCount = 0; totalCount = 0;
            List<City> cities = CK3InstitutionSystem.GetCitiesInDeJureTitle(tier, idx);
            if (cities == null) return;
            for (int i = 0; i < cities.Count; i++)
            {
                City c = cities[i];
                if (c == null || !c.isAlive()) continue;
                totalCount++;
                if (k == null || c.kingdom == null || !c.kingdom.isAlive()) continue;
                if (c.kingdom == k) directCount++;
                else if (CK3TributarySystem.GetTopSovereign(c.kingdom) == k) vassalCount++;
            }
        }

        private static string GovCardSummary(int gov)
        {
            switch (gov)
            {
                case CK3InstitutionSystem.GovCelestial: return "直辖上限最高(+4) · 科举选贤 · 天命主导治乱 · 中央行省低叛乱";
                case CK3InstitutionSystem.GovAdministrative: return "直辖上限高(+3) · 官僚行省制 · 高税收稳定 · 抑制封臣割据";
                case CK3InstitutionSystem.GovFeudal: return "直辖均衡(+1) · 世袭采邑分封 · 封臣征召兵源厚 · 契约灵活动态";
                case CK3InstitutionSystem.GovClan: return "直辖稳健(+1) · 宗族团结加成 · 威望驱动扩张 · 宗室好感稳固";
                case CK3InstitutionSystem.GovRepublic: return "商业税收拔群 · 丝路港埠红利 · 选举任期稳健 · 雇佣兵力充沛";
                case CK3InstitutionSystem.GovNomad: return "骑兵战力飙升 · 机动劫掠高收益 · 游牧汗庭速扩 · 易裂难守久";
                default: return "原始部族集结 · 兵员征发迅猛 · 直辖较狭 · 亟待封建或集权改制";
            }
        }

        private static Image CreateChartImage(Transform parent, Sprite sp, float height)
        {
            GameObject go = new GameObject("Chart", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.sprite = sp;
            img.color = Color.white;
            img.preserveAspect = true;
            img.raycastTarget = false;
            LayoutElement le = go.GetComponent<LayoutElement>();
            le.minHeight = height; le.preferredHeight = height; le.flexibleWidth = 1f; le.flexibleHeight = 0f;
            return img;
        }

        private static void CreateProgressBar(Transform parent, float ratio01, Color fillCol, float height)
        {
            GameObject bgGo = new GameObject("BarBg", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            bgGo.transform.SetParent(parent, false);
            Image bg = bgGo.GetComponent<Image>();
            bg.sprite = CK3WanguoTheme.SpriteWhite;
            bg.color = CK3WanguoTheme.ColBookPaperDeep;
            bg.raycastTarget = false;
            LayoutElement le = bgGo.GetComponent<LayoutElement>();
            le.minHeight = height; le.preferredHeight = height; le.flexibleWidth = 1f;

            GameObject fillGo = new GameObject("BarFill", typeof(RectTransform), typeof(Image));
            fillGo.transform.SetParent(bgGo.transform, false);
            RectTransform fr = fillGo.GetComponent<RectTransform>();
            fr.anchorMin = Vector2.zero;
            fr.anchorMax = new Vector2(Mathf.Clamp01(ratio01), 1f);
            fr.offsetMin = Vector2.zero;
            fr.offsetMax = Vector2.zero;
            Image fi = fillGo.GetComponent<Image>();
            fi.sprite = CK3WanguoTheme.SpriteWhite;
            fi.color = fillCol;
            fi.raycastTarget = false;
        }

        private static void CreateColorBar(Transform parent, Color col, float w, float h)
        {
            GameObject go = new GameObject("Swatch", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.sprite = CK3WanguoTheme.SpriteWhite;
            img.color = col;
            img.raycastTarget = false;
            LayoutElement le = go.GetComponent<LayoutElement>();
            le.minWidth = w; le.preferredWidth = w; le.minHeight = h; le.preferredHeight = h;
        }

        private static void CreateFlexSpacer(Transform parent)
        {
            GameObject go = new GameObject("Spacer", typeof(RectTransform), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            go.GetComponent<LayoutElement>().flexibleWidth = 1f;
        }

        private static void ClearChildren(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--)
            {
                GameObject child = t.GetChild(i).gameObject;
                child.SetActive(false);
                child.transform.SetParent(null, false);
                Destroy(child);
            }
        }

        // =====================================================================
        // Helpers
        // =====================================================================

        private Kingdom GetFocusLiveKingdom()
        {
            return GetLiveKingdom(_focusRealmId);
        }

        private static Kingdom GetLiveKingdom(long id)
        {
            if (id <= 0L || World.world == null || World.world.kingdoms == null) return null;
            Kingdom k = World.world.kingdoms.get(id);
            return (k != null && k.isAlive() && !k.isRekt()) ? k : null;
        }

        private static Kingdom ResolveFallbackKingdom()
        {
            if (CK3LordPlaySystem.IsActive)
            {
                Kingdom pk = CK3LordPlaySystem.GetPlayerKingdom();
                if (pk != null && pk.isAlive()) return pk;
            }
            if (SelectedMetas.selected_kingdom != null && SelectedMetas.selected_kingdom.isAlive())
                return SelectedMetas.selected_kingdom;
            if (World.world != null && World.world.kingdoms != null && World.world.kingdoms.list != null)
            {
                Kingdom best = null;
                int bestC = -1;
                List<Kingdom> list = World.world.kingdoms.list;
                for (int i = 0; i < list.Count; i++)
                {
                    Kingdom k = list[i];
                    if (k == null || !k.isAlive() || !k.isCiv() || k.wild) continue;
                    if (k.countCities() > bestC) { bestC = k.countCities(); best = k; }
                }
                return best;
            }
            return null;
        }

        private static long ResolveFallbackRealmId()
        {
            Kingdom k = ResolveFallbackKingdom();
            if (k != null) return k.id;
            List<FallenRealmRecord> all = CK3KingdomArchive.GetAllNotableRealms();
            return (all != null && all.Count > 0) ? all[0].Id : -1L;
        }

        private static Kingdom PickDefaultDiploTarget(Kingdom src)
        {
            if (src == null || World.world == null || World.world.kingdoms == null || World.world.kingdoms.list == null) return null;
            Kingdom liege = CK3TributarySystem.GetHegemon(src);
            if (liege != null && liege.isAlive()) return liege;
            List<Kingdom> list = World.world.kingdoms.list;
            for (int i = 0; i < list.Count; i++)
            {
                Kingdom k = list[i];
                if (k != null && k != src && k.isAlive() && k.isCiv() && !k.wild) return k;
            }
            return null;
        }

        private static bool MatchAnnalsFilter(ChronicleMilestone m, int filter)
        {
            if (filter == 0 || filter == 5) return true;
            string k = m.Kind ?? string.Empty;
            if (filter == 1) return k.IndexOf("战", StringComparison.Ordinal) >= 0 || k.IndexOf("攻陷", StringComparison.Ordinal) >= 0 || k.IndexOf("政变", StringComparison.Ordinal) >= 0 || k.IndexOf("瓜分", StringComparison.Ordinal) >= 0;
            if (filter == 2) return k.IndexOf("立国", StringComparison.Ordinal) >= 0 || k.IndexOf("国灭", StringComparison.Ordinal) >= 0 || k.IndexOf("联统", StringComparison.Ordinal) >= 0;
            if (filter == 3) return k.IndexOf("称帝", StringComparison.Ordinal) >= 0 || k.IndexOf("立号", StringComparison.Ordinal) >= 0 || k.IndexOf("天子", StringComparison.Ordinal) >= 0;
            if (filter == 4) return k.IndexOf("和约", StringComparison.Ordinal) >= 0 || k.IndexOf("盟", StringComparison.Ordinal) >= 0 || k.IndexOf("和解", StringComparison.Ordinal) >= 0;
            return true;
        }

        private static void FocusCameraAt(float wx, float wy)
        {
            if (World.world != null && World.world.move_camera != null)
                World.world.move_camera.focusOn(new Vector2(wx, wy));
        }

        private static void ShowToast(string msg)
        {
            if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(msg))
                TabletopControlUI.Instance.ShowToast(msg);
        }
    }

    /// <summary>
    /// 《萬國沙盤》式交互国家百科疆域图组件：
    ///   - 左键拖拽 60 FPS 平移（边界严格限幅）
    ///   - 滚轮以光标为中心 1.0x–5.0x 缩放 + 快捷按钮（+/- / 居中 / 全图）
    ///   - 右上角实时等比全球定位缩略图 + 2px 朱红 (#FF6A5C) UGUI 视口框（点击/拖动可直跳视口）
    ///   - 悬停实时反算 (zx, zy) 显示带高清国旗与国力的深碧金框 Tooltip
    ///   - 左键轻点他国领土直达该国历史 Wiki
    /// </summary>
    public sealed class WikiInteractiveMapView : MonoBehaviour,
        IBeginDragHandler, IDragHandler, IEndDragHandler,
        IScrollHandler, IPointerMoveHandler, IPointerExitHandler, IPointerClickHandler
    {
        private const float MinZoom = 1.0f;
        private const float MaxZoom = 5.0f;
        private const float DefaultVpW = 332f;
        private const float DefaultVpH = 220f;

        private InteractiveWikiMapBundle _bundle;
        private RectTransform _viewportRect;
        private RectTransform _windowRect;
        private RectTransform _mapContentRect;
        private Image _mapContentImg;
        private Text _zoomLabel;
        private Action<long> _onSelectRealm;

        // Top-right live locator inset & 2px vermilion viewport overlay
        private RectTransform _locatorRect;
        private Image _locatorImg;
        private GameObject _redBoxRoot;
        private RectTransform _redTop;
        private RectTransform _redBot;
        private RectTransform _redLeft;
        private RectTransform _redRight;

        // Real-time dual hover territory highlight (tiny zw*zh Point Texture2D shared by main map + locator inset!)
        private Texture2D _highlightTex;
        private Color32[] _hlBuf;
        private RawImage _mainHlRaw;
        private RawImage _locHlRaw;
        private long _hlRealmId = -1L;
        private long _hlCityId = -1L;

        // Floating hover tooltip (parented to _windowRect with ignoreLayout=true so it never clips!)
        private GameObject _tooltipGo;
        private RectTransform _tooltipRect;
        private GameObject _tipFlagGo;
        private Image _tipFlagImg;
        private Text _tipTitle;
        private Text _tipSub;
        private Text _tipHint;

        private float _centerU = 0.5f;
        private float _centerV = 0.5f;
        private float _zoom = 1.5f;

        private bool _isDragging;
        private bool _dragMoved;
        private Vector2 _dragStartScreen;
        private Vector2 _lastDragLocal;

        private byte _lastHoverState = 255;
        private long _lastHoverOwner = -999L;
        private long _lastHoverCity = -999L;

        public void Initialize(InteractiveWikiMapBundle bundle, RectTransform windowRect, Action<long> onSelectRealm)
        {
            _bundle = bundle;
            _viewportRect = GetComponent<RectTransform>();
            _windowRect = windowRect;
            _onSelectRealm = onSelectRealm;

            _centerU = bundle.FocusCenterU;
            _centerV = bundle.FocusCenterV;
            _zoom = Mathf.Clamp(bundle.DefaultZoom, MinZoom, MaxZoom);

            // Child 0: Full-world map image
            GameObject mapGo = new GameObject("MapContent", typeof(RectTransform), typeof(Image));
            mapGo.transform.SetParent(transform, false);
            _mapContentRect = mapGo.GetComponent<RectTransform>();
            _mapContentRect.anchorMin = new Vector2(0.5f, 0.5f);
            _mapContentRect.anchorMax = new Vector2(0.5f, 0.5f);
            _mapContentRect.pivot = new Vector2(0.5f, 0.5f);
            _mapContentImg = mapGo.GetComponent<Image>();
            _mapContentImg.sprite = bundle.FullWorldSprite;
            _mapContentImg.color = Color.white;
            _mapContentImg.raycastTarget = false;

            // Hover highlight RawImage stretched directly over MapContent (zero offset, 60 FPS!)
            EnsureHighlightTexture(bundle.Zw, bundle.Zh);
            GameObject mhGo = new GameObject("HoverHighlight", typeof(RectTransform), typeof(RawImage));
            mhGo.transform.SetParent(mapGo.transform, false);
            StretchFull(mhGo.GetComponent<RectTransform>(), 0f, 0f);
            _mainHlRaw = mhGo.GetComponent<RawImage>();
            _mainHlRaw.texture = _highlightTex;
            _mainHlRaw.color = Color.white;
            _mainHlRaw.raycastTarget = false;
            _mainHlRaw.enabled = false;

            // Bottom-left subtle parchment zoom indicator badge (non-blocking)
            GameObject zbGo = new GameObject("ZoomBadge", typeof(RectTransform), typeof(Image), typeof(Outline));
            zbGo.transform.SetParent(transform, false);
            RectTransform zbRt = zbGo.GetComponent<RectTransform>();
            zbRt.anchorMin = new Vector2(0f, 0f);
            zbRt.anchorMax = new Vector2(0f, 0f);
            zbRt.pivot = new Vector2(0f, 0f);
            zbRt.anchoredPosition = new Vector2(6f, 6f);
            zbRt.sizeDelta = new Vector2(40f, 18f);
            Image zbBg = zbGo.GetComponent<Image>();
            zbBg.sprite = CK3WanguoTheme.SpriteWhite;
            zbBg.color = new Color(CK3WanguoTheme.ColBookPaperLight.r, CK3WanguoTheme.ColBookPaperLight.g, CK3WanguoTheme.ColBookPaperLight.b, 0.92f);
            zbBg.raycastTarget = false;
            Outline zbOl = zbGo.GetComponent<Outline>();
            zbOl.effectColor = CK3WanguoTheme.ColBookLineStrong;
            zbOl.effectDistance = new Vector2(1f, -1f);
            _zoomLabel = CreateOverlayText(zbGo.transform, "1.0x", 10, CK3WanguoTheme.ColBookInk, TextAnchor.MiddleCenter, true);
            StretchFull(_zoomLabel.GetComponent<RectTransform>(), 2f, 1f);

            // Top-right proportional live locator inset
            if (bundle.LocatorInsetSprite != null && bundle.LocatorInsetTex != null)
            {
                BuildLocatorInset(bundle.LocatorInsetSprite, bundle.LocatorInsetTex.width, bundle.LocatorInsetTex.height);
            }

            // Floating hover tooltip on _windowRect
            BuildTooltip();
            ApplyTransform();
        }

        /// <summary>
        /// 零重建原地切换地图模式（现今 / 极盛 / 区划）或历史年代帧（&lt;1ms），保持当前平移与缩放视口！
        /// </summary>
        public void SwitchBundle(InteractiveWikiMapBundle newBundle, bool preserveView)
        {
            if (newBundle == null || newBundle.FullWorldSprite == null) return;
            _bundle = newBundle;
            if (_mapContentImg != null) _mapContentImg.sprite = newBundle.FullWorldSprite;
            if (_locatorImg != null && newBundle.LocatorInsetSprite != null) _locatorImg.sprite = newBundle.LocatorInsetSprite;

            EnsureHighlightTexture(newBundle.Zw, newBundle.Zh);
            if (_mainHlRaw != null) _mainHlRaw.texture = _highlightTex;
            if (_locHlRaw != null) _locHlRaw.texture = _highlightTex;

            ClearHoverHighlight();
            _lastHoverState = 255;
            _lastHoverOwner = -999L;
            _lastHoverCity = -999L;

            if (!preserveView)
            {
                _centerU = newBundle.FocusCenterU;
                _centerV = newBundle.FocusCenterV;
                _zoom = Mathf.Clamp(newBundle.DefaultZoom, MinZoom, MaxZoom);
            }
            ApplyTransform();
        }

        private void EnsureHighlightTexture(int zw, int zh)
        {
            if (zw <= 0 || zh <= 0) return;
            if (_highlightTex != null && _highlightTex.width == zw && _highlightTex.height == zh) return;
            if (_highlightTex != null) Destroy(_highlightTex);
            _highlightTex = new Texture2D(zw, zh, TextureFormat.RGBA32, false);
            _highlightTex.hideFlags = HideFlags.HideAndDontSave;
            _highlightTex.filterMode = FilterMode.Point;
            _highlightTex.wrapMode = TextureWrapMode.Clamp;
            _hlBuf = new Color32[zw * zh];
            _highlightTex.SetPixels32(_hlBuf);
            _highlightTex.Apply(false, false);
        }

        private void BuildLocatorInset(Sprite locSp, int rawW, int rawH)
        {
            float scale = Math.Min(88f / Math.Max(1, rawW), 66f / Math.Max(1, rawH));
            scale = Math.Min(1f, scale);
            float lw = Mathf.Round(rawW * scale);
            float lh = Mathf.Round(rawH * scale);

            GameObject locGo = new GameObject("LocatorInset", typeof(RectTransform), typeof(Image), typeof(Outline), typeof(WikiLocatorClickCatcher));
            locGo.transform.SetParent(transform, false);
            _locatorRect = locGo.GetComponent<RectTransform>();
            _locatorRect.anchorMin = new Vector2(1f, 1f);
            _locatorRect.anchorMax = new Vector2(1f, 1f);
            _locatorRect.pivot = new Vector2(1f, 1f);
            _locatorRect.anchoredPosition = new Vector2(-6f, -6f);
            _locatorRect.sizeDelta = new Vector2(lw, lh);

            _locatorImg = locGo.GetComponent<Image>();
            _locatorImg.sprite = locSp;
            _locatorImg.color = Color.white;
            _locatorImg.raycastTarget = true;

            Outline locOl = locGo.GetComponent<Outline>();
            locOl.effectColor = CK3WanguoTheme.ColBookLineStrong;
            locOl.effectDistance = new Vector2(1.2f, -1.2f);

            // Synced hover highlight overlay on locator inset (shares the exact same tiny _highlightTex!)
            GameObject lhGo = new GameObject("LocHoverHighlight", typeof(RectTransform), typeof(RawImage));
            lhGo.transform.SetParent(locGo.transform, false);
            StretchFull(lhGo.GetComponent<RectTransform>(), 0f, 0f);
            _locHlRaw = lhGo.GetComponent<RawImage>();
            _locHlRaw.texture = _highlightTex;
            _locHlRaw.color = Color.white;
            _locHlRaw.raycastTarget = false;
            _locHlRaw.enabled = false;

            WikiLocatorClickCatcher catcher = locGo.GetComponent<WikiLocatorClickCatcher>();
            catcher.Bind(this, _locatorRect);

            // 2px Cinnabar (#B33225) hollow viewport rectangle overlay
            _redBoxRoot = new GameObject("ViewportRedBox", typeof(RectTransform));
            _redBoxRoot.transform.SetParent(locGo.transform, false);
            RectTransform rbRt = _redBoxRoot.GetComponent<RectTransform>();
            rbRt.anchorMin = Vector2.zero;
            rbRt.anchorMax = Vector2.one;
            rbRt.offsetMin = Vector2.zero;
            rbRt.offsetMax = Vector2.zero;

            Color redCol = CK3WanguoTheme.ColBookSealBg;
            _redTop = CreateRedEdge(_redBoxRoot.transform, "Top", redCol);
            _redBot = CreateRedEdge(_redBoxRoot.transform, "Bot", redCol);
            _redLeft = CreateRedEdge(_redBoxRoot.transform, "Left", redCol);
            _redRight = CreateRedEdge(_redBoxRoot.transform, "Right", redCol);
        }

        private static RectTransform CreateRedEdge(Transform parent, string name, Color col)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.zero;
            rt.pivot = Vector2.zero;
            Image img = go.GetComponent<Image>();
            img.sprite = CK3WanguoTheme.SpriteWhite;
            img.color = col;
            img.raycastTarget = false;
            return rt;
        }

        private void BuildTooltip()
        {
            Transform tipParent = _windowRect != null ? (Transform)_windowRect : transform;
            _tooltipGo = new GameObject("WikiMapTooltip", typeof(RectTransform), typeof(Image), typeof(Outline), typeof(HorizontalLayoutGroup), typeof(ContentSizeFitter), typeof(LayoutElement));
            _tooltipGo.transform.SetParent(tipParent, false);
            _tooltipGo.transform.SetAsLastSibling();

            _tooltipRect = _tooltipGo.GetComponent<RectTransform>();
            _tooltipRect.anchorMin = new Vector2(0.5f, 0.5f);
            _tooltipRect.anchorMax = new Vector2(0.5f, 0.5f);
            _tooltipRect.pivot = new Vector2(0f, 1f);

            LayoutElement ignoreLe = _tooltipGo.GetComponent<LayoutElement>();
            ignoreLe.ignoreLayout = true;

            Image bg = _tooltipGo.GetComponent<Image>();
            bg.sprite = CK3WanguoTheme.SpriteWhite;
            bg.color = new Color(CK3WanguoTheme.ColBookPaperLight.r, CK3WanguoTheme.ColBookPaperLight.g, CK3WanguoTheme.ColBookPaperLight.b, 0.98f);
            bg.raycastTarget = false;

            Outline ol = _tooltipGo.GetComponent<Outline>();
            ol.effectColor = CK3WanguoTheme.ColBookLineStrong;
            ol.effectDistance = new Vector2(1.2f, -1.2f);

            HorizontalLayoutGroup hlg = _tooltipGo.GetComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(8, 10, 6, 6);
            hlg.spacing = 8f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            ContentSizeFitter csf = _tooltipGo.GetComponent<ContentSizeFitter>();
            csf.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // Left: 28x18 Antique-Framed HD Flag
            _tipFlagGo = new GameObject("TipFlag", typeof(RectTransform), typeof(Image), typeof(Outline), typeof(LayoutElement));
            _tipFlagGo.transform.SetParent(_tooltipGo.transform, false);
            _tipFlagImg = _tipFlagGo.GetComponent<Image>();
            _tipFlagImg.sprite = CK3WanguoTheme.SpriteWhite;
            _tipFlagImg.color = Color.white;
            _tipFlagImg.preserveAspect = true;
            _tipFlagImg.raycastTarget = false;
            Outline flOl = _tipFlagGo.GetComponent<Outline>();
            flOl.effectColor = CK3WanguoTheme.ColBookLineStrong;
            flOl.effectDistance = new Vector2(1f, -1f);
            LayoutElement flLe = _tipFlagGo.GetComponent<LayoutElement>();
            flLe.minWidth = 28f; flLe.preferredWidth = 28f;
            flLe.minHeight = 18f; flLe.preferredHeight = 18f;
            flLe.flexibleWidth = 0f; flLe.flexibleHeight = 0f;

            // Right: 3-line Text Stack (pine-soot ink & cinnabar rubric on parchment note)
            GameObject colGo = new GameObject("TipTexts", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
            colGo.transform.SetParent(_tooltipGo.transform, false);
            VerticalLayoutGroup vlg = colGo.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 2f;
            vlg.childAlignment = TextAnchor.UpperLeft;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = false;
            vlg.childForceExpandHeight = false;
            LayoutElement colLe = colGo.GetComponent<LayoutElement>();
            colLe.flexibleHeight = 0f;

            _tipTitle = CreateOverlayText(colGo.transform, string.Empty, 12, CK3WanguoTheme.ColBookInk, TextAnchor.MiddleLeft, true);
            _tipSub = CreateOverlayText(colGo.transform, string.Empty, 10, CK3WanguoTheme.ColBookInkBody, TextAnchor.MiddleLeft, false);
            _tipHint = CreateOverlayText(colGo.transform, string.Empty, 10, CK3WanguoTheme.ColBookRubric, TextAnchor.MiddleLeft, true);

            _tooltipGo.SetActive(false);
        }

        private static Text CreateOverlayText(Transform parent, string txt, int fontSize, Color col, TextAnchor align, bool bold)
        {
            GameObject go = new GameObject("Txt", typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            Text t = go.GetComponent<Text>();
            t.font = CK3WanguoTheme.ResolveUiFont();
            t.text = txt;
            t.fontSize = fontSize;
            t.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            t.color = col;
            t.alignment = align;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.supportRichText = true;
            t.raycastTarget = false;
            return t;
        }

        private static void StretchFull(RectTransform rt, float px, float py)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(px, py);
            rt.offsetMax = new Vector2(-px, -py);
        }

        private void GetViewportAndMapDims(out float vpW, out float vpH, out float mapW, out float mapH)
        {
            vpW = (_viewportRect != null && _viewportRect.rect.width > 10f) ? _viewportRect.rect.width : DefaultVpW;
            vpH = (_viewportRect != null && _viewportRect.rect.height > 10f) ? _viewportRect.rect.height : DefaultVpH;
            float aspect = (_bundle != null && _bundle.Zh > 0) ? ((float)_bundle.Zw / _bundle.Zh) : (vpW / vpH);

            // At zoom = 1.0x, the entire world fits cleanly inside the viewport preserving exact Zw/Zh aspect ratio
            float baseW, baseH;
            if (vpW / vpH >= aspect)
            {
                baseH = vpH;
                baseW = vpH * aspect;
            }
            else
            {
                baseW = vpW;
                baseH = vpW / aspect;
            }
            mapW = baseW * _zoom;
            mapH = baseH * _zoom;
        }

        private void ClampCenter()
        {
            float vpW, vpH, mapW, mapH;
            GetViewportAndMapDims(out vpW, out vpH, out mapW, out mapH);

            if (mapW <= vpW + 0.5f) _centerU = 0.5f;
            else
            {
                float halfU = (vpW * 0.5f) / mapW;
                _centerU = Mathf.Clamp(_centerU, halfU, 1f - halfU);
            }

            if (mapH <= vpH + 0.5f) _centerV = 0.5f;
            else
            {
                float halfV = (vpH * 0.5f) / mapH;
                _centerV = Mathf.Clamp(_centerV, halfV, 1f - halfV);
            }
        }

        private void ApplyTransform()
        {
            if (_bundle == null || _mapContentRect == null) return;
            ClampCenter();

            float vpW, vpH, mapW, mapH;
            GetViewportAndMapDims(out vpW, out vpH, out mapW, out mapH);

            _mapContentRect.sizeDelta = new Vector2(mapW, mapH);
            _mapContentRect.anchoredPosition = new Vector2((0.5f - _centerU) * mapW, (0.5f - _centerV) * mapH);

            if (_zoomLabel != null)
            {
                _zoomLabel.text = string.Format("{0:0.0}x", _zoom);
            }

            UpdateLocatorRedBox(vpW, vpH, mapW, mapH);
        }

        private void UpdateLocatorRedBox(float vpW, float vpH, float mapW, float mapH)
        {
            if (_redBoxRoot == null || _locatorRect == null) return;

            float halfU = (vpW * 0.5f) / Math.Max(1f, mapW);
            float halfV = (vpH * 0.5f) / Math.Max(1f, mapH);
            float u0 = Mathf.Clamp01(_centerU - halfU);
            float u1 = Mathf.Clamp01(_centerU + halfU);
            float v0 = Mathf.Clamp01(_centerV - halfV);
            float v1 = Mathf.Clamp01(_centerV + halfV);

            bool show = (u1 - u0) < 0.96f || (v1 - v0) < 0.96f;
            _redBoxRoot.SetActive(show);
            if (!show) return;

            float lw = _locatorRect.sizeDelta.x;
            float lh = _locatorRect.sizeDelta.y;
            float x0 = Mathf.Clamp(u0 * lw, 0f, Math.Max(0f, lw - 4f));
            float x1 = Mathf.Clamp(u1 * lw, x0 + 4f, lw);
            float y0 = Mathf.Clamp(v0 * lh, 0f, Math.Max(0f, lh - 4f));
            float y1 = Mathf.Clamp(v1 * lh, y0 + 4f, lh);
            float bw = x1 - x0;
            float bh = y1 - y0;
            const float t = 2f;

            _redBot.anchoredPosition = new Vector2(x0, y0);
            _redBot.sizeDelta = new Vector2(bw, t);
            _redTop.anchoredPosition = new Vector2(x0, Math.Max(0f, y1 - t));
            _redTop.sizeDelta = new Vector2(bw, t);
            _redLeft.anchoredPosition = new Vector2(x0, y0);
            _redLeft.sizeDelta = new Vector2(t, bh);
            _redRight.anchoredPosition = new Vector2(Math.Max(0f, x1 - t), y0);
            _redRight.sizeDelta = new Vector2(t, bh);
        }

        public void ZoomBy(float factor)
        {
            _zoom = Mathf.Clamp(_zoom * factor, MinZoom, MaxZoom);
            ApplyTransform();
        }

        public void ResetToFocus()
        {
            if (_bundle == null) return;
            _centerU = _bundle.FocusCenterU;
            _centerV = _bundle.FocusCenterV;
            _zoom = Mathf.Clamp(_bundle.DefaultZoom, MinZoom, MaxZoom);
            ApplyTransform();
        }

        public void ShowFullWorld()
        {
            _centerU = 0.5f;
            _centerV = 0.5f;
            _zoom = MinZoom;
            ApplyTransform();
        }

        public void PanToNormalized(float u, float v)
        {
            _centerU = Mathf.Clamp01(u);
            _centerV = Mathf.Clamp01(v);
            HideTooltip();
            ApplyTransform();
        }

        private bool TryScreenToMapUV(Vector2 screenPos, Camera cam, out float u, out float v, out Vector2 vpLocal)
        {
            u = 0f; v = 0f; vpLocal = Vector2.zero;
            if (_viewportRect == null || _bundle == null) return false;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_viewportRect, screenPos, cam, out vpLocal)) return false;

            float vpW, vpH, mapW, mapH;
            GetViewportAndMapDims(out vpW, out vpH, out mapW, out mapH);
            float ax = (0.5f - _centerU) * mapW;
            float ay = (0.5f - _centerV) * mapH;
            u = (vpLocal.x - ax) / Math.Max(1f, mapW) + 0.5f;
            v = (vpLocal.y - ay) / Math.Max(1f, mapH) + 0.5f;
            return u >= 0f && u <= 1f && v >= 0f && v <= 1f;
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left) return;
            _isDragging = true;
            _dragMoved = false;
            _dragStartScreen = eventData.position;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_viewportRect, eventData.position, eventData.pressEventCamera, out _lastDragLocal);
            HideTooltip();
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (!_isDragging || eventData.button != PointerEventData.InputButton.Left) return;
            Vector2 curLocal;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_viewportRect, eventData.position, eventData.pressEventCamera, out curLocal)) return;
            Vector2 delta = curLocal - _lastDragLocal;
            _lastDragLocal = curLocal;

            if (Vector2.Distance(_dragStartScreen, eventData.position) >= 5f) _dragMoved = true;

            float vpW, vpH, mapW, mapH;
            GetViewportAndMapDims(out vpW, out vpH, out mapW, out mapH);
            _centerU -= delta.x / Math.Max(1f, mapW);
            _centerV -= delta.y / Math.Max(1f, mapH);
            ApplyTransform();
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            _isDragging = false;
        }

        public void OnScroll(PointerEventData eventData)
        {
            if (_bundle == null) return;
            float dy = eventData.scrollDelta.y;
            if (Mathf.Abs(dy) < 0.001f) return;

            float uBefore, vBefore;
            Vector2 vpLocal;
            bool inside = TryScreenToMapUV(eventData.position, eventData.pressEventCamera, out uBefore, out vBefore, out vpLocal);

            float factor = dy > 0f ? 1.22f : (1f / 1.22f);
            float newZoom = Mathf.Clamp(_zoom * factor, MinZoom, MaxZoom);
            if (Mathf.Abs(newZoom - _zoom) < 0.0005f) return;
            _zoom = newZoom;

            if (inside)
            {
                float vpW, vpH, newMapW, newMapH;
                GetViewportAndMapDims(out vpW, out vpH, out newMapW, out newMapH);
                _centerU = uBefore - (vpLocal.x / Math.Max(1f, newMapW));
                _centerV = vBefore - (vpLocal.y / Math.Max(1f, newMapH));
            }
            ApplyTransform();
            UpdateHoverAt(eventData.position, eventData.pressEventCamera);
        }

        public void OnPointerMove(PointerEventData eventData)
        {
            if (_isDragging) return;
            UpdateHoverAt(eventData.position, eventData.enterEventCamera);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            HideTooltip();
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || _bundle == null) return;
            if (_dragMoved)
            {
                _dragMoved = false;
                return;
            }
            if (Vector2.Distance(_dragStartScreen, eventData.position) >= 5f && _isDragging) return;

            float u, v;
            Vector2 vpLocal;
            if (!TryScreenToMapUV(eventData.position, eventData.pressEventCamera, out u, out v, out vpLocal)) return;

            int zx = Mathf.Clamp((int)(u * _bundle.Zw), 0, _bundle.Zw - 1);
            int zy = Mathf.Clamp((int)(v * _bundle.Zh), 0, _bundle.Zh - 1);
            int idx = zy * _bundle.Zw + zx;
            byte st = _bundle.ZoneState[idx];
            long oid = _bundle.ZoneOwner[idx];

            if (st >= 2 && oid > 0L && oid != _bundle.FocusRealmId && _onSelectRealm != null)
            {
                HideTooltip();
                _onSelectRealm(oid);
            }
        }

        private void UpdateHoverAt(Vector2 screenPos, Camera cam)
        {
            if (_bundle == null || _tooltipGo == null) return;

            // If cursor is inside the top-right locator box, let locator own pointer without map tooltip
            if (_locatorRect != null && RectTransformUtility.RectangleContainsScreenPoint(_locatorRect, screenPos, cam))
            {
                HideTooltip();
                return;
            }

            float u, v;
            Vector2 vpLocal;
            if (!TryScreenToMapUV(screenPos, cam, out u, out v, out vpLocal))
            {
                HideTooltip();
                return;
            }

            int zx = Mathf.Clamp((int)(u * _bundle.Zw), 0, _bundle.Zw - 1);
            int zy = Mathf.Clamp((int)(v * _bundle.Zh), 0, _bundle.Zh - 1);
            int idx = zy * _bundle.Zw + zx;
            byte st = _bundle.ZoneState[idx];
            long oid = _bundle.ZoneOwner[idx];
            long cid = (_bundle.ZoneCityId != null && st == 4) ? _bundle.ZoneCityId[idx] : 0L;

            if (st != _lastHoverState || oid != _lastHoverOwner || cid != _lastHoverCity || !_tooltipGo.activeSelf)
            {
                _lastHoverState = st;
                _lastHoverOwner = oid;
                _lastHoverCity = cid;
                RefreshTooltipContent(st, oid, cid);
                UpdateHoverHighlight(st >= 2 ? oid : -1L, cid);
            }

            if (!_tooltipGo.activeSelf) _tooltipGo.SetActive(true);
            PositionTooltip(screenPos, cam);
        }

        private void UpdateHoverHighlight(long realmId, long cityId)
        {
            if (_bundle == null || _highlightTex == null || _hlBuf == null) return;
            if (realmId <= 0L)
            {
                ClearHoverHighlight();
                return;
            }
            if (realmId == _hlRealmId && cityId == _hlCityId && _mainHlRaw != null && _mainHlRaw.enabled) return;

            _hlRealmId = realmId;
            _hlCityId = cityId;

            int zw = _bundle.Zw;
            int zh = _bundle.Zh;
            long[] owners = _bundle.ZoneOwner;
            long[] cities = _bundle.ZoneCityId;
            bool cityHighlightMode = (_bundle.MapMode == CK3NationWikiSystem.MapModeDistricts && cityId > 0L && cities != null);

            Color32 transparent = new Color32(0, 0, 0, 0);
            Color32 fillCinnabar = new Color32(186, 56, 36, 86);    // translucent cinnabar watercolor wash
            Color32 edgeCinnabar = new Color32(152, 42, 30, 238);   // crisp #982A1E vermilion ink border

            for (int zy = 0; zy < zh; zy++)
            {
                int rowOff = zy * zw;
                for (int zx = 0; zx < zw; zx++)
                {
                    int i = rowOff + zx;
                    bool match = cityHighlightMode ? (cities[i] == cityId) : (owners[i] == realmId);
                    if (!match)
                    {
                        _hlBuf[i] = transparent;
                        continue;
                    }

                    bool isEdge;
                    if (cityHighlightMode)
                    {
                        isEdge = (zx == 0 || cities[i - 1] != cityId) ||
                                 (zx + 1 >= zw || cities[i + 1] != cityId) ||
                                 (zy == 0 || cities[i - zw] != cityId) ||
                                 (zy + 1 >= zh || cities[i + zw] != cityId);
                    }
                    else
                    {
                        isEdge = (zx == 0 || owners[i - 1] != realmId) ||
                                 (zx + 1 >= zw || owners[i + 1] != realmId) ||
                                 (zy == 0 || owners[i - zw] != realmId) ||
                                 (zy + 1 >= zh || owners[i + zw] != realmId);
                    }
                    _hlBuf[i] = isEdge ? edgeCinnabar : fillCinnabar;
                }
            }

            _highlightTex.SetPixels32(_hlBuf);
            _highlightTex.Apply(false, false);
            if (_mainHlRaw != null) _mainHlRaw.enabled = true;
            if (_locHlRaw != null) _locHlRaw.enabled = true;
        }

        private void ClearHoverHighlight()
        {
            _hlRealmId = -1L;
            _hlCityId = -1L;
            if (_mainHlRaw != null && _mainHlRaw.enabled) _mainHlRaw.enabled = false;
            if (_locHlRaw != null && _locHlRaw.enabled) _locHlRaw.enabled = false;
        }

        private void RefreshTooltipContent(byte st, long oid, long cityId)
        {
            if (st >= 2 && oid > 0L)
            {
                Kingdom live = (World.world != null && World.world.kingdoms != null) ? World.world.kingdoms.get(oid) : null;
                if (live != null && (!live.isAlive() || live.isRekt())) live = null;

                // District (区划) mode: hovering a direct city of the focus realm shows rich City + De Jure Duchy telemetry!
                if (_bundle.MapMode == CK3NationWikiSystem.MapModeDistricts && st == 4 && cityId > 0L && World.world != null && World.world.cities != null)
                {
                    City city = World.world.cities.get(cityId);
                    if (city != null && city.isAlive())
                    {
                        int di, ki, ei, hi;
                        CK3InstitutionSystem.GetCityDeJure(city, out di, out ki, out ei, out hi);
                        DeJureTitle dTitle = di >= 0 ? CK3InstitutionSystem.GetDuchy(di) : null;
                        string duchyNm = (dTitle != null && dTitle.Named) ? dTitle.Display : "直属郡邑";
                        int army = (city.army != null && city.army.isAlive() && city.army.units != null) ? city.army.units.Count : 0;
                        int unrest = CK3UprisingEventSystem.GetCityUnrest(city);

                        _tipTitle.text = string.Format("{0}{1}  <color=#1E6040>[{2}]</color>",
                            city.isCapitalCity() ? "★ " : string.Empty, city.name, city.isCapitalCity() ? "都城" : "直辖城邑");
                        _tipSub.text = string.Format("人口 {0} · 驻军 {1} · 动荡 {2}% · {3}", city.getPopulationPeople(), army, unrest, duchyNm);
                        _tipHint.gameObject.SetActive(false);
                        _tipFlagImg.sprite = live != null ? CK3NationalFlagSystem.GetFlagSprite(live) : null;
                        _tipFlagGo.SetActive(_tipFlagImg.sprite != null);
                        LayoutRebuilder.ForceRebuildLayoutImmediate(_tooltipRect);
                        return;
                    }
                }

                FallenRealmRecord rec;
                CK3KingdomArchive.TryGetRecord(oid, out rec);

                string rName;
                if (live != null && !string.IsNullOrEmpty(live.name)) rName = live.name;
                else if (!_bundle.OwnerNames.TryGetValue(oid, out rName) || string.IsNullOrEmpty(rName))
                    rName = (rec != null && !string.IsNullOrEmpty(rec.Name)) ? rec.Name : CK3HistoryBookSystem.GetRealmDisplayName(oid);

                string roleTag;
                string roleHex;
                if (st == 4 || oid == _bundle.FocusRealmId) { roleTag = "本国"; roleHex = "#1E6040"; }
                else if (st == 3) { roleTag = "附庸"; roleHex = "#7C5616"; }
                else if (live == null) { roleTag = "已灭亡古国"; roleHex = "#982A1E"; }
                else { roleTag = "他国"; roleHex = "#614E37"; }

                _tipTitle.text = string.Format("{0}  <color={1}>[{2}]</color>", rName, roleHex, roleTag);

                if (live != null)
                {
                    KingdomInstitution info = CK3InstitutionSystem.GetInfo(live);
                    int tier = info != null ? info.Tier : CK3InstitutionSystem.TierKingdom;
                    int gov = info != null ? info.Gov : CK3InstitutionSystem.GovFeudal;
                    _tipSub.text = string.Format("{0} · {1} · {2}城 · 兵{3}",
                        CK3InstitutionSystem.TierLabel(tier), CK3InstitutionSystem.GovLabel(gov),
                        live.countCities(), live.countTotalWarriors());
                    _tipFlagImg.sprite = CK3NationalFlagSystem.GetFlagSprite(live);
                    _tipFlagGo.SetActive(_tipFlagImg.sprite != null);
                }
                else if (rec != null)
                {
                    int span = Math.Max(0, (rec.FallenYear > 0 ? rec.FallenYear : Date.getCurrentYear()) - rec.FoundedYear);
                    _tipSub.text = string.Format("{0} · 峰{1}城 · 享国{2}载",
                        CK3InstitutionSystem.TierLabel(rec.Tier), rec.PeakCities, span);
                    _tipFlagImg.sprite = CK3NationalFlagSystem.GetFlagSpriteForRecord(rec.Id, rec.Name, rec.ColorHex, CK3InstitutionSystem.ArchWestern, rec.Tier);
                    _tipFlagGo.SetActive(_tipFlagImg.sprite != null);
                }
                else
                {
                    _tipSub.text = "历史古国疆域";
                    _tipFlagGo.SetActive(false);
                }

                bool canJump = oid != _bundle.FocusRealmId;
                _tipHint.gameObject.SetActive(canJump);
                if (canJump) _tipHint.text = "▸ 左键点击直达该国 Wiki";
            }
            else if (st == 1)
            {
                _tipFlagGo.SetActive(false);
                _tipTitle.text = "无主荒地";
                _tipSub.text = "尚未建城开化的自然疆土";
                _tipHint.gameObject.SetActive(false);
            }
            else
            {
                _tipFlagGo.SetActive(false);
                _tipTitle.text = "公海 / 海域";
                _tipSub.text = "滚轮缩放 · 拖拽平移 · 点击列国直达百科";
                _tipHint.gameObject.SetActive(false);
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(_tooltipRect);
        }

        private void PositionTooltip(Vector2 screenPos, Camera cam)
        {
            if (_windowRect == null || _tooltipRect == null) return;
            Vector2 localInWin;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_windowRect, screenPos, cam, out localInWin)) return;

            float winHalfW = _windowRect.rect.width * 0.5f;
            float winHalfH = _windowRect.rect.height * 0.5f;
            float tipW = Math.Max(140f, _tooltipRect.rect.width);
            float tipH = Math.Max(42f, _tooltipRect.rect.height);

            // Prefer right of cursor; flip cleanly to left of cursor if close to right modal edge
            float x = localInWin.x + 14f;
            if (x + tipW > winHalfW - 8f) x = localInWin.x - tipW - 14f;
            x = Mathf.Clamp(x, -winHalfW + 8f, winHalfW - tipW - 8f);

            // Pivot is (0, 1) -> top-left of tooltip
            float y = localInWin.y + 12f;
            if (y > winHalfH - 8f) y = winHalfH - 8f;
            if (y - tipH < -winHalfH + 8f) y = -winHalfH + tipH + 8f;

            _tooltipRect.anchoredPosition = new Vector2(x, y);
            _tooltipRect.SetAsLastSibling();
        }

        public void HideTooltip()
        {
            if (_tooltipGo != null && _tooltipGo.activeSelf) _tooltipGo.SetActive(false);
            ClearHoverHighlight();
            _lastHoverState = 255;
            _lastHoverOwner = -999L;
            _lastHoverCity = -999L;
        }

        private void OnRectTransformDimensionsChange()
        {
            if (_bundle != null && _mapContentRect != null) ApplyTransform();
        }

        private void OnDisable()
        {
            HideTooltip();
        }

        private void OnDestroy()
        {
            if (_tooltipGo != null) Destroy(_tooltipGo);
            if (_highlightTex != null) Destroy(_highlightTex);
        }
    }

    /// <summary>
    /// 右上角全球定位小地图点击/拖动跳转捕捉器：点击或拖动缩略图任意位置立即平移主视口。
    /// </summary>
    public sealed class WikiLocatorClickCatcher : MonoBehaviour, IPointerDownHandler, IDragHandler
    {
        private WikiInteractiveMapView _owner;
        private RectTransform _rect;

        public void Bind(WikiInteractiveMapView owner, RectTransform rect)
        {
            _owner = owner;
            _rect = rect;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left) Jump(eventData);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left) Jump(eventData);
        }

        private void Jump(PointerEventData eventData)
        {
            if (_owner == null || _rect == null) return;
            Vector2 local;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_rect, eventData.position, eventData.pressEventCamera, out local)) return;
            Rect r = _rect.rect;
            if (r.width <= 1f || r.height <= 1f) return;
            float u = Mathf.Clamp01((local.x - r.xMin) / r.width);
            float v = Mathf.Clamp01((local.y - r.yMin) / r.height);
            _owner.PanToNormalized(u, v);
        }
    }
}
