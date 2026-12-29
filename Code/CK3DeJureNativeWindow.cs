using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace CK3TabletopMod
{
    /// <summary>
    /// Native WorldBox ScrollWindow ("ck3_dejure_title") reusing authentic WorldBox prefabs,
    /// 9-slice sprites, KingdomBanner, UiUnitAvatarElement, pixel icons, and KingdomWindow proportions.
    /// </summary>
    public static class CK3DeJureNativeWindow
    {
        public const string WindowId = "ck3_dejure_title";

        private static ScrollWindow _window;
        private static RectTransform _contentRoot;
        private static Font _nativeFont;

        // Official sprites extracted directly from WorldBox's native windows/kingdom prefab & Resources
        private static Sprite _btnSprite;
        private static Sprite _panelBoxSprite;
        private static Sprite _pillBarSprite;
        private static Sprite _emblemBgSprite;
        private static Sprite _statCellSprite;
        private static Sprite _whiteSprite;

        // Official WorldBox UI prefabs reused directly
        private static KingdomBanner _kingdomBannerPrefab;
        private static UiUnitAvatarElement _unitAvatarPrefab;

        private static readonly Dictionary<int, Sprite> CrownSprites = new Dictionary<int, Sprite>(6);

        private static int _activeTier = -1;
        private static int _activeIdx = -1;
        private static long _actorKingdomId = -1L;
        private static ToponymCard _nameCard;

        // Unified 「金碧輿圖」 palette (stone-teal #121D1F, parchment #E9E1CC, brass-gold #D3B26A, cinnabar #B04A33)
        internal static readonly Color ColCardBg = CK3WanguoTheme.ColPanel;
        internal static readonly Color ColStatCell = CK3WanguoTheme.ColPanel2;
        internal static readonly Color ColPillBg = CK3WanguoTheme.ColBgDeep;
        internal static readonly Color ColRowEven = new Color(0.095f, 0.153f, 0.165f, 0.94f);
        internal static readonly Color ColRowOdd = new Color(0.071f, 0.114f, 0.122f, 0.94f);
        internal static readonly Color ColInputBg = CK3WanguoTheme.ColBgDeep;
        internal static readonly Color ColBtnTint = new Color(0.92f, 0.92f, 0.88f, 1.0f);
        internal static readonly Color ColBtnActiveTint = CK3WanguoTheme.ColGold;
        internal static readonly Color ColGold = CK3WanguoTheme.ColGold;
        internal static readonly Color ColOrange = CK3WanguoTheme.ColWarn;
        internal static readonly Color ColCream = CK3WanguoTheme.ColFg;
        internal static readonly Color ColMuted = CK3WanguoTheme.ColMuted;
        internal static readonly Color ColGreen = CK3WanguoTheme.ColGood;
        internal static readonly Color ColAmber = CK3WanguoTheme.ColWarn;
        internal static readonly Color ColRed = CK3WanguoTheme.ColBad;
        internal static readonly Color ColBarBg = CK3WanguoTheme.ColBgDeep;

        public static bool IsOpen
        {
            get { return _window != null && ScrollWindow.isCurrentWindow(WindowId); }
        }

        public static void Open(int tier, int idx)
        {
            Open(tier, idx, null);
        }

        public static void Open(int tier, int idx, Kingdom actingKingdom)
        {
            if (actingKingdom != null && actingKingdom.isAlive())
            {
                _actorKingdomId = actingKingdom.id;
            }
            else if (SelectedMetas.selected_kingdom != null && SelectedMetas.selected_kingdom.isAlive())
            {
                _actorKingdomId = SelectedMetas.selected_kingdom.id;
            }

            DeJureTitle title = CK3InstitutionSystem.GetDeJureTitle(tier, idx);
            if (title == null || title.ZoneCount == 0) return;

            _activeTier = tier;
            _activeIdx = idx;

            CustomMapMode wantMode = CK3InstitutionSystem.MapModeForTier(tier);
            if (wantMode != CustomMapMode.None && CK3InstitutionSystem.ActiveCustomMode != wantMode)
            {
                CK3InstitutionSystem.SetCustomMode(wantMode);
            }
            MapModeBridge.SetCustomSelectionHighlight(idx + 1, CK3InstitutionSystem.KeyTypeForTier(tier));

            if (!EnsureWindowCreated()) return;
            RebuildContent(tier, idx);
            ShowWindowReliable(_window, WindowId);
            EnsureScrollHierarchyActive(_window, _contentRoot);
            if (_contentRoot != null)
            {
                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate(_contentRoot);
            }
            if (_window != null) _window.resetScroll();
        }

        public static void Close()
        {
            if (_window != null && ScrollWindow.isCurrentWindow(WindowId))
            {
                _window.clickHide();
            }
        }

        internal static void OnWorldCleared()
        {
            _nameCard = null;
            _activeTier = _activeIdx = -1;
            _actorKingdomId = -1;
            Close();
        }

        internal static void RefreshToponymCard(bool force = false)
        {
            if (_nameCard == null || !IsOpen) return;
            DeJureTitle title = CK3InstitutionSystem.GetDeJureTitle(_activeTier, _activeIdx);
            if (title == null || title.ZoneCount == 0 || title != _nameCard.Title)
            {
                _nameCard = null;
                Close();
                return;
            }
            _nameCard.Refresh(title, force);
        }

        internal static void ShowWindowReliable(ScrollWindow win, string windowId)
        {
            if (win == null || string.IsNullOrEmpty(windowId)) return;
            if (!ScrollWindow.isCurrentWindow(windowId))
            {
                if (ScrollWindow.isAnimationActive())
                {
                    ScrollWindow.moveAllToLeftAndRemove(false);
                    win.forceShow();
                }
                else
                {
                    ScrollWindow.showWindow(windowId);
                }
            }
        }

        private static bool EnsureWindowCreated()
        {
            if (_window != null && _contentRoot != null) return true;
            _window = CreateNativeWindowShell(WindowId, "iconKingdomList", out _contentRoot);
            if (_window != null) CK3MetaWideWindowPatches.WidenMetaScrollWindow(_window);
            return _window != null && _contentRoot != null;
        }

        internal static ScrollWindow CreateNativeWindowShell(string windowId, string iconPath, out RectTransform contentRoot)
        {
            contentRoot = null;
            if (CanvasMain.instance == null || CanvasMain.instance.transformWindows == null) return null;

            try
            {
                if (AssetManager.window_library != null && !AssetManager.window_library.has(windowId))
                {
                    AssetManager.window_library.add(new WindowAsset
                    {
                        id = windowId,
                        icon_path = string.IsNullOrEmpty(iconPath) ? "iconKingdomList" : iconPath,
                        window_toolbar_enabled = false,
                        is_testable = false
                    });
                }

                ScrollWindow prefab = Resources.Load<ScrollWindow>("windows/empty");
                if (prefab == null)
                {
                    Debug.LogError("[CK3TabletopMod] Failed to load native prefab windows/empty!");
                    return null;
                }

                ScrollWindow kingdomRef = Resources.Load<ScrollWindow>("windows/kingdom");
                ExtractNativeAssetsFromKingdomPrefab(kingdomRef);

                var disabledTabs = ScrollWindow.disableTabsInPrefab(prefab);
                ScrollWindow inst = UnityEngine.Object.Instantiate(prefab, CanvasMain.instance.transformWindows);
                ScrollWindow.enableTabsInPrefab(disabledTabs);

                inst.screen_id = windowId;
                inst.name = windowId;

                var allWinField = AccessTools.Field(typeof(ScrollWindow), "_all_windows");
                Dictionary<string, ScrollWindow> allWindows = allWinField != null
                    ? allWinField.GetValue(null) as Dictionary<string, ScrollWindow>
                    : null;
                if (allWindows != null)
                {
                    allWindows[windowId] = inst;
                }

                if (inst.titleText != null)
                {
                    if (_nativeFont == null) _nativeFont = inst.titleText.font;
                    LocalizedText loc = inst.titleText.GetComponent<LocalizedText>();
                    if (loc != null) loc.enabled = false;
                    inst.titleText.supportRichText = true;
                    inst.titleText.resizeTextForBestFit = true;
                    inst.titleText.resizeTextMinSize = 7;
                    inst.titleText.resizeTextMaxSize = 14;
                }

                inst.init();
                var createMethod = AccessTools.Method(typeof(ScrollWindow), "create", new Type[] { typeof(bool) });
                // CRITICAL: Pass pHide = false! Calling create(true) fires hide() which adds a 0.12s DOTween
                // into ScrollWindow._animations_list, silently causing the VERY FIRST showWindow() click to fail!
                if (createMethod != null) createMethod.Invoke(inst, new object[] { false });
                inst.gameObject.SetActive(false);

                HideChildIfExists(inst.transform, "Tabs Right");
                HideChildIfExists(inst.transform, "Tabs");

                if (kingdomRef != null)
                {
                    CopyRectLayout(kingdomRef.transform_scrollRect, inst.transform_scrollRect);
                    CopyRectLayout(kingdomRef.transform_viewport, inst.transform_viewport);
                }
                else if (inst.transform_scrollRect != null)
                {
                    inst.transform_scrollRect.sizeDelta = new Vector2(216f, 276f);
                    inst.transform_scrollRect.anchoredPosition = new Vector2(0f, -6f);
                }

                if (_nativeFont == null)
                {
                    _nativeFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
                }

                EnsureWhiteSprite();

                RectTransform content = inst.transform_content;
                if (content == null) return null;

                for (int i = content.childCount - 1; i >= 0; i--)
                {
                    UnityEngine.Object.Destroy(content.GetChild(i).gameObject);
                }

                content.anchorMin = new Vector2(0f, 1f);
                content.anchorMax = new Vector2(1f, 1f);
                content.pivot = new Vector2(0.5f, 1f);
                content.anchoredPosition = Vector2.zero;
                content.offsetMin = new Vector2(0f, content.offsetMin.y);
                content.offsetMax = new Vector2(0f, content.offsetMax.y);

                VerticalLayoutGroup vlg = content.GetComponent<VerticalLayoutGroup>() ?? content.gameObject.AddComponent<VerticalLayoutGroup>();
                vlg.padding = new RectOffset(8, 8, 6, 12);
                vlg.spacing = 5f;
                vlg.childAlignment = TextAnchor.UpperCenter;
                vlg.childControlWidth = true;
                vlg.childControlHeight = true;
                vlg.childForceExpandWidth = true;
                vlg.childForceExpandHeight = false;

                ContentSizeFitter csf = content.GetComponent<ContentSizeFitter>() ?? content.gameObject.AddComponent<ContentSizeFitter>();
                csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
                csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

                inst.gameObject.SetActive(false);

                contentRoot = content;
                EnsureScrollHierarchyActive(inst, content);
                return inst;
            }
            catch (Exception ex)
            {
                Debug.LogError("[CK3TabletopMod] Failed to create native ScrollWindow " + windowId + ": " + ex);
                return null;
            }
        }

        internal static void ExtractNativeAssetsFromKingdomPrefab(ScrollWindow kingdomRef)
        {
            _btnSprite = Resources.Load<Sprite>("ui/buttonMedium")
                      ?? Resources.Load<Sprite>("ui/button")
                      ?? SpriteTextureLoader.getSprite("ui/button");
            _kingdomBannerPrefab = Resources.Load<KingdomBanner>("ui/PrefabBannerKingdom");
            _unitAvatarPrefab = Resources.Load<UiUnitAvatarElement>("ui/UnitAvatarElement");

            if (kingdomRef == null) return;
            Transform root = kingdomRef.transform;

            _emblemBgSprite = FindSpriteOnChild(root, "BannerBackground");
            _pillBarSprite = FindSpriteOnChild(root, "title_tab");
            _panelBoxSprite = FindSpriteOnChild(root, "content_meta")
                           ?? FindSpriteOnChild(root, "content_relations")
                           ?? FindSpriteOnChild(root, "content_motto");

            Transform leftStats = root.FindRecursive("content_info_left");
            if (leftStats != null)
            {
                Image[] imgs = leftStats.GetComponentsInChildren<Image>(true);
                for (int i = 0; i < imgs.Length; i++)
                {
                    if (imgs[i] != null && imgs[i].sprite != null && imgs[i].type == Image.Type.Sliced)
                    {
                        _statCellSprite = imgs[i].sprite;
                        break;
                    }
                }
            }
        }

        private static Sprite FindSpriteOnChild(Transform root, string name)
        {
            if (root == null) return null;
            Transform t = root.FindRecursive(name);
            if (t == null) return null;
            Image img = t.GetComponent<Image>();
            if (img != null && img.sprite != null) return img.sprite;
            Image childImg = t.GetComponentInChildren<Image>(true);
            return (childImg != null && childImg.sprite != null && childImg.type == Image.Type.Sliced) ? childImg.sprite : null;
        }

        private static void CopyRectLayout(RectTransform src, RectTransform dst)
        {
            if (src == null || dst == null) return;
            dst.anchorMin = src.anchorMin;
            dst.anchorMax = src.anchorMax;
            dst.pivot = src.pivot;
            dst.anchoredPosition = src.anchoredPosition;
            dst.sizeDelta = src.sizeDelta;
        }

        private static void EnsureScrollHierarchyActive()
        {
            EnsureScrollHierarchyActive(_window, _contentRoot);
        }

        internal static void EnsureScrollHierarchyActive(ScrollWindow win, RectTransform contentRoot)
        {
            if (win == null || contentRoot == null) return;
            if (win.transform_scrollRect != null) win.transform_scrollRect.gameObject.SetActive(true);
            if (win.transform_viewport != null) win.transform_viewport.gameObject.SetActive(true);
            Transform cur = contentRoot;
            while (cur != null && cur != win.transform)
            {
                if (!cur.gameObject.activeSelf) cur.gameObject.SetActive(true);
                cur = cur.parent;
            }
            if (win.scrollRect != null)
            {
                win.scrollRect.enabled = true;
                win.scrollRect.vertical = true;
                win.scrollRect.horizontal = false;
            }
        }

        private static void HideChildIfExists(Transform root, string childName)
        {
            if (root == null) return;
            Transform t = root.FindRecursive(childName);
            if (t != null) t.gameObject.SetActive(false);
        }

        internal static Sprite WhiteSprite
        {
            get { EnsureWhiteSprite(); return _whiteSprite; }
        }

        internal static Sprite PanelBoxSprite
        {
            get { EnsureSharedNativeAssets(null); return _panelBoxSprite; }
        }

        internal static Sprite StatCellSprite
        {
            get { EnsureSharedNativeAssets(null); return _statCellSprite; }
        }

        internal static Font NativeFont
        {
            get { EnsureSharedNativeAssets(null); return _nativeFont; }
        }

        internal static void EnsureSharedNativeAssets(ScrollWindow sourceWin = null)
        {
            EnsureWhiteSprite();
            if (_btnSprite == null || _panelBoxSprite == null)
            {
                ScrollWindow kingdomRef = Resources.Load<ScrollWindow>("windows/kingdom");
                ExtractNativeAssetsFromKingdomPrefab(kingdomRef);
            }
            if (_nativeFont == null && sourceWin != null && sourceWin.titleText != null && sourceWin.titleText.font != null)
            {
                _nativeFont = sourceWin.titleText.font;
            }
            if (_nativeFont == null)
            {
                _nativeFont = CK3WanguoTheme.ResolveUiFont();
            }
            if (_nativeFont == null)
            {
                _nativeFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
            }
        }

        internal static void ClearChildrenImmediate(Transform parent)
        {
            if (parent == null) return;
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                Transform child = parent.GetChild(i);
                if (child == null) continue;
                child.gameObject.SetActive(false);
                child.SetParent(null, false);
                UnityEngine.Object.Destroy(child.gameObject);
            }
        }

        private static void EnsureWhiteSprite()
        {
            if (_whiteSprite != null) return;
            Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Point;
            Color32 w = new Color32(255, 255, 255, 255);
            tex.SetPixels32(new Color32[] { w, w, w, w });
            tex.Apply(false, false);
            _whiteSprite = Sprite.Create(tex, new Rect(0f, 0f, 2f, 2f), new Vector2(0.5f, 0.5f), 1f);
        }

        internal static Sprite LoadIcon(string iconName)
        {
            if (string.IsNullOrEmpty(iconName)) return null;
            return SpriteTextureLoader.getSprite("ui/Icons/" + iconName)
                ?? SpriteTextureLoader.getSprite("ui/icons/" + iconName);
        }

        private static Sprite GetTierCrownSprite(int tier)
        {
            Sprite cached;
            if (CrownSprites.TryGetValue(tier, out cached) && cached != null) return cached;
            Texture2D tex = TabletopAssets.CrownIcon(tier);
            if (tex != null)
            {
                Sprite sp = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
                CrownSprites[tier] = sp;
                return sp;
            }
            return LoadIcon("iconCrown");
        }

        private static void ClearContent()
        {
            if (_contentRoot == null) return;
            for (int i = _contentRoot.childCount - 1; i >= 0; i--)
            {
                UnityEngine.Object.Destroy(_contentRoot.GetChild(i).gameObject);
            }
        }

        private static void RebuildContent(int tier, int idx)
        {
            DeJureTitle t = CK3InstitutionSystem.GetDeJureTitle(tier, idx);
            if (t == null || _window == null || _contentRoot == null) return;

            ClearContent();

            List<City> citiesInside = CK3InstitutionSystem.GetCitiesInDeJureTitle(tier, idx);
            int totalPop = 0;
            for (int i = 0; i < citiesInside.Count; i++) totalPop += citiesInside[i].getPopulationPeople();

            Kingdom holderK = (t.HolderId != 0L && World.world != null && World.world.kingdoms != null)
                ? World.world.kingdoms.get(t.HolderId) : null;
            bool aliveHolder = holderK != null && holderK.isAlive();

            // =================================================================
            // 1. Vanilla KingdomWindow-Style 3-Column Hero Header
            //    [ Left 3 Stat Cells ]  [ Center Heraldic Banner + Crown ]  [ Right 3 Stat Cells ]
            // =================================================================
            RectTransform heroRow = CreateHRow(_contentRoot, 4f);
            heroRow.gameObject.AddComponent<LayoutElement>().minHeight = 50f;

            // Left column: Zones / Cities / Population
            RectTransform leftCol = CreateVCol(heroRow, 3f, flexibleWidth: true);
            CreateCompactStatCell(leftCol, "iconZones", t.ZoneCount.ToString(), ColOrange);
            CreateCompactStatCell(leftCol, "iconCity", citiesInside.Count.ToString(), ColCream);
            CreateCompactStatCell(leftCol, "iconPopulation", totalPop.ToString(), ColCream);

            // Center Emblem Box (official BannerBackground + real KingdomBanner OR Tier Crown!)
            BuildCenterEmblemBox(heroRow, tier, aliveHolder ? holderK : null);

            // Right column: Control % / Hold Years / History Count
            RectTransform rightCol = CreateVCol(heroRow, 3f, flexibleWidth: true);
            CreateCompactStatCell(rightCol, "iconKingdomList", t.ControlPercent + "%", aliveHolder ? ColGreen : ColAmber);
            CreateCompactStatCell(rightCol, "iconClock", aliveHolder ? (t.HoldYears + CK3InstitutionSystem.L("年", "y")) : CK3InstitutionSystem.L("空悬", "-"), ColGold);
            CreateCompactStatCell(rightCol, "iconCrown", (t.History != null ? t.History.Count : 0) + CK3InstitutionSystem.L("任", ""), ColCream);

            // =================================================================
            // 2. Authentic Native Pill Tier Bar (like "王国" bar in KingdomWindow!)
            // =================================================================
            string tierFull = string.Format("{0} · {1}", CK3InstitutionSystem.L("法理头衔", "De Jure Title"), CK3InstitutionSystem.TierLabel(tier));
            CreatePillBanner(_contentRoot, tierFull, "iconCrown", "iconKingdomList", ColOrange);

            // =================================================================
            // 2B. Emergent Marquessate / Great City Construction Progress Card
            // =================================================================
            if (tier == CK3InstitutionSystem.TierMarquessate && t.TotalChildCount > 0)
            {
                RectTransform emCard = CreateNativeBox(_contentRoot, 4, 2);
                Color emCol = t.IsEmergentReady ? ColGreen : ColAmber;
                CreateStatRow(emCard, 0,
                    CK3InstitutionSystem.L("大城/侯国筹建", "Great City Progress"),
                    string.Format("已建伯国 {0}/{1} · {2}", t.BuiltChildCount, t.TotalChildCount,
                        t.IsEmergentReady ? "已正式确立！" : "筹建中"),
                    emCol, "iconCity");
                CreateProgressBar(emCard, Mathf.Clamp01((float)t.BuiltChildCount / Math.Max(1, t.TotalChildCount)), emCol);
                if (!t.IsEmergentReady)
                {
                    CreateText(emCard,
                        CK3InstitutionSystem.L("法理内全部下属伯国（县）建齐后，此大城/侯国将正式涌现并开放创立！",
                            "Build all subordinate Counties to formally establish this Marquessate."),
                        6, ColMuted, TextAnchor.MiddleLeft);
                }
            }

            // =================================================================
            // 3. Name Customization & Map Focus Strip
            // =================================================================
            _nameCard = new ToponymCard(tier, idx, t);

            // =================================================================
            // 3B. CK3 Title Actions (Primary Title / Create / Usurp / Destroy)
            //     + De Jure Capital & Drift Progress + Claimants (window_title.gui!)
            // =================================================================
            Kingdom actorK = ResolveActorKingdom(aliveHolder ? holderK : null, t.TopControllerId);
            if (actorK != null)
            {
                CreateFlankedSectionTitle(_contentRoot, CK3InstitutionSystem.L("头衔操作 (CK3 法理)", "Title Actions"), "iconCrown");
                RectTransform actCard = CreateNativeBox(_contentRoot, 4, 3);

                // Active Realm Switcher Row
                RectTransform whoRow = CreateHRow(actCard, 3f);
                CreateText(whoRow, CK3InstitutionSystem.L("操作国: ", "As: ") + actorK.name, 7, ColGold, TextAnchor.MiddleLeft, FontStyle.Bold)
                    .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                CreateButton(whoRow, CK3InstitutionSystem.L("地图选国", "Pick"), 48f, 14f, () =>
                {
                    int savedTier = tier;
                    int savedIdx = idx;
                    long prevId = actorK.id;
                    CK3MapPickerSystem.BeginPickKingdom(
                        CK3InstitutionSystem.L("选择头衔操作国", "Pick Acting Realm"),
                        (picked) =>
                        {
                            _actorKingdomId = picked.id;
                            Open(savedTier, savedIdx);
                        },
                        () =>
                        {
                            _actorKingdomId = prevId;
                            Open(savedTier, savedIdx);
                        });
                });

                bool canCreate, canUsurp, canPrimary, canDestroy;
                int myPct, myLow, needLow, rewardM, lossM;
                string statusMsg;
                CK3InstitutionSystem.EvaluateTitleAction(actorK, tier, idx,
                    out canCreate, out canUsurp, out canPrimary, out canDestroy,
                    out myPct, out myLow, out needLow, out rewardM, out lossM, out statusMsg);

                bool isPri = CK3InstitutionSystem.IsPrimaryTitle(actorK, tier, idx);
                int needPct = tier <= CK3InstitutionSystem.TierDuchy ? 40 : 50;

                // CK3 Creation/Usurpation Checkmark Checklist
                if (!aliveHolder || holderK != actorK)
                {
                    CreateStatRow(actCard, 0, CK3InstitutionSystem.L("法理实控", "De Jure Land"),
                        string.Format("{0} {1}% / 需≥{2}%", myPct >= needPct ? "✓" : "✗", myPct, needPct),
                        myPct >= needPct ? ColGreen : ColRed, "iconZones");
                    if (tier >= CK3InstitutionSystem.TierKingdom && needLow > 0)
                    {
                        bool lowOk = myLow >= needLow;
                        CreateStatRow(actCard, 1, CK3InstitutionSystem.L("下级头衔", "Sub-Titles"),
                            string.Format("{0} {1} / 需≥{2}", lowOk ? "✓" : "✗", myLow, needLow),
                            lowOk ? ColGreen : ColRed, "iconKingdomList");
                    }
                    CreateStatRow(actCard, 2, CK3InstitutionSystem.L("创立收益", "Gain"),
                        string.Format("天命 +{0} · 解锁法理劝降 +45", rewardM), ColGold, "iconAge");
                }
                else
                {
                    CreateStatRow(actCard, 0, CK3InstitutionSystem.L("持有状态", "Status"),
                        isPri ? CK3InstitutionSystem.L("★ 当前主要头衔", "★ Primary Title") : CK3InstitutionSystem.L("本国兼领头衔", "Held Secondary Title"),
                        isPri ? ColGold : ColCream, "iconCrown");
                }

                // Action Buttons Row
                RectTransform btnRow = CreateHRow(actCard, 3f);
                if (canPrimary)
                {
                    CreateToggleButton(btnRow, CK3InstitutionSystem.L("设为主头衔", "Make Primary"), true, 17f, () =>
                    {
                        string msg;
                        CK3InstitutionSystem.SetPrimaryTitle(actorK, tier, idx, out msg);
                        if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(msg);
                        RebuildContent(tier, idx);
                    });
                }
                if (canCreate)
                {
                    CreateToggleButton(btnRow, CK3InstitutionSystem.L("创立头衔", "Create Title"), true, 17f, () =>
                    {
                        string msg;
                        CK3InstitutionSystem.CreateDeJureTitle(actorK, tier, idx, out msg);
                        if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(msg);
                        RebuildContent(tier, idx);
                    });
                }
                if (canUsurp)
                {
                    CreateToggleButton(btnRow, CK3InstitutionSystem.L("篡夺头衔", "Usurp Title"), true, 17f, () =>
                    {
                        string msg;
                        CK3InstitutionSystem.UsurpDeJureTitle(actorK, tier, idx, out msg);
                        if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(msg);
                        RebuildContent(tier, idx);
                    });
                }
                if (canDestroy)
                {
                    CreateButton(btnRow, string.Format(CK3InstitutionSystem.L("销毁 (-{0}天命)", "Destroy (-{0})"), lossM), 0f, 17f, () =>
                    {
                        string msg;
                        CK3InstitutionSystem.DestroyDeJureTitle(actorK, tier, idx, out msg);
                        if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(msg);
                        RebuildContent(tier, idx);
                    }, flexibleWidth: true);
                }
                if (!canPrimary && !canCreate && !canUsurp && !canDestroy && !string.IsNullOrEmpty(statusMsg))
                {
                    CreateText(actCard, statusMsg, 7, ColMuted, TextAnchor.MiddleCenter);
                }

                // De Jure Capital Row (aligned with CK3 TITLE_VIEW_DE_JURE_CAPITAL)
                City djCap = CK3InstitutionSystem.GetDeJureCapitalCity(tier, idx);
                if (djCap != null && djCap.isAlive())
                {
                    RectTransform capRow = CreateHRow(actCard, 3f);
                    bool ownCap = djCap.kingdom == actorK;
                    bool isAlreadyCap = ownCap && actorK.capital == djCap;
                    CreateText(capRow, CK3InstitutionSystem.L("法理首都: ", "De Jure Cap: ") + djCap.name,
                        7, ownCap ? ColCream : ColMuted, TextAnchor.MiddleLeft)
                        .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                    CreateButton(capRow, CK3InstitutionSystem.L("定位", "Find"), 28f, 14f, () =>
                    {
                        if (World.world != null && World.world.move_camera != null)
                            World.world.move_camera.focusOn(djCap.city_center);
                    });
                    if (ownCap && !isAlreadyCap)
                    {
                        CreateToggleButton(capRow, CK3InstitutionSystem.L("迁都", "Move Cap"), true, 14f, () =>
                        {
                            string msg;
                            CK3InstitutionSystem.MoveCapitalToDeJureCapital(actorK, tier, idx, out msg);
                            if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(msg);
                            RebuildContent(tier, idx);
                        }, width: 32f, flexibleWidth: false);
                    }
                }

                // De Jure Drift Progress Bar (on Duchies held outside holder's Primary/Core Kingdom!)
                if (tier == CK3InstitutionSystem.TierDuchy && aliveHolder)
                {
                    KingdomInstitution hInst = CK3InstitutionSystem.GetInfo(holderK);
                    if (hInst != null && hInst.CoreKingdom >= 0 && hInst.CoreKingdom != t.Parent)
                    {
                        DeJureTitle targetK = CK3InstitutionSystem.GetDeJureKingdom(hInst.CoreKingdom);
                        string targetName = targetK != null && targetK.Named ? targetK.Display : CK3InstitutionSystem.L("核心王国", "Core Kingdom");
                        CreateStatRow(actCard, 1, CK3InstitutionSystem.L("法理漂移", "De Jure Drift"),
                            string.Format("→ {0} ({1}/60年)", targetName, t.HoldYears), ColAmber, "iconClock");
                        CreateProgressBar(actCard, Mathf.Clamp01(t.HoldYears / 60f), ColAmber);
                    }
                }
            }

            // =================================================================
            // 4. Current Holder & Monarch Section (with real UnitAvatarElement + KingdomBanner!)
            // =================================================================
            CreateFlankedSectionTitle(_contentRoot, CK3InstitutionSystem.L("现任拥有者", "Current Holder"), "iconKings");
            RectTransform holderCard = CreateNativeBox(_contentRoot, 5, 4);

            if (aliveHolder)
            {
                KingdomInstitution hInfo = CK3InstitutionSystem.GetInfo(holderK);
                Actor king = (holderK.hasKing() && holderK.king != null && !holderK.king.isRekt()) ? holderK.king : null;
                string rulerName = king != null
                    ? king.getName()
                    : (!string.IsNullOrEmpty(t.HolderRulerName) ? t.HolderRulerName : CK3InstitutionSystem.L("摄政议会", "Regency"));
                Color realmColor = ColCream;
                if (holderK.getColor() != null)
                {
                    realmColor = Color.Lerp(holderK.getColor().getColorText(), Color.white, 0.25f);
                }

                // Visual Portrait + Holder Details Row (reuses real UiUnitAvatarElement if King exists!)
                RectTransform topHolderRow = CreateHRow(holderCard, 5f);
                BuildHolderVisualAvatar(topHolderRow, holderK, king);

                RectTransform detCol = CreateVCol(topHolderRow, 2f, flexibleWidth: true);
                CreateText(detCol,
                    holderK.name + (hInfo != null ? ("  [" + CK3InstitutionSystem.TierLabel(hInfo.Tier) + "]") : string.Empty),
                    8, realmColor, TextAnchor.MiddleLeft, FontStyle.Bold);
                CreateText(detCol,
                    CK3InstitutionSystem.L("君主: ", "Ruler: ") + rulerName,
                    7, ColGold, TextAnchor.MiddleLeft);
                CreateText(detCol,
                    string.Format("{0} {1}{2} · {3} {4}%",
                        CK3InstitutionSystem.L("执掌", "Held"), t.HoldYears, CK3InstitutionSystem.L("年", "y"),
                        CK3InstitutionSystem.L("实控", "Ctrl"), t.ControlPercent),
                    7, ColMuted, TextAnchor.MiddleLeft);

                CreateProgressBar(holderCard, t.ControlPercent / 100f, ColGreen);

                RectTransform actRow = CreateHRow(holderCard, 4f);
                CreateIconTextButton(actRow, "iconKingdom", CK3InstitutionSystem.L("查看持有国", "Kingdom"), 0f, 17f, () =>
                {
                    SelectedMetas.selected_kingdom = holderK;
                    SelectedObjects.setNanoObject(holderK);
                    ScrollWindow.showWindow("kingdom");
                }, flexibleWidth: true);

                CreateIconTextButton(actRow, "iconKings", CK3InstitutionSystem.L("体制面板 [F6]", "Gov [F6]"), 0f, 17f, () =>
                {
                    CK3GovernanceNativeWindow.Open(holderK, holderK.capital);
                }, flexibleWidth: true);
            }
            else
            {
                CreateStatRow(holderCard, 0, CK3InstitutionSystem.L("头衔状态", "Status"),
                    CK3InstitutionSystem.L("空悬（无人创立/持有）", "Vacant"), ColAmber, "iconKingdom");
                if (!string.IsNullOrEmpty(t.TopControllerName) && t.ControlPercent > 0)
                {
                    int needPct = tier <= CK3InstitutionSystem.TierDuchy ? 40 : 55;
                    CreateStatRow(holderCard, 1, CK3InstitutionSystem.L("最大实控国", "Leading"),
                        string.Format("{0} ({1}% / 需≥{2}%)", t.TopControllerName, t.ControlPercent, needPct), ColCream, "iconLeaders");
                    CreateProgressBar(holderCard, t.ControlPercent / 100f, ColAmber);
                }
                else
                {
                    CreateText(holderCard, CK3InstitutionSystem.L("尚无文明在此法理疆域立国。", "Unsettled wilderness."),
                        7, ColMuted, TextAnchor.MiddleCenter);
                }
            }

            // =================================================================
            // 5. Parent De Jure Lineage (上级法理隶属 — using native iconArrowUP!)
            // =================================================================
            int pTier = tier + 1;
            int pIdx = t.Parent;
            if (pTier <= CK3InstitutionSystem.TierHegemony && pIdx >= 0)
            {
                CreateFlankedSectionTitle(_contentRoot, CK3InstitutionSystem.L("上级法理隶属", "De Jure Liege"), "iconArrowUP");
                RectTransform parCard = CreateNativeBox(_contentRoot, 4, 2);

                int curT = pTier;
                int curI = pIdx;
                int rowIdx = 0;
                while (curT <= CK3InstitutionSystem.TierHegemony && curI >= 0)
                {
                    DeJureTitle pt = CK3InstitutionSystem.GetDeJureTitle(curT, curI);
                    if (pt == null) break;
                    string pTitle = (pt.Named && !string.IsNullOrEmpty(pt.Display)) ? pt.Display : CK3InstitutionSystem.WildernessLabel();
                    string pHolder = !string.IsNullOrEmpty(pt.HolderName) ? pt.HolderName : CK3InstitutionSystem.L("空悬", "Vacant");
                    int jumpT = curT;
                    int jumpI = curI;
                    CreateClickableRow(parCard, rowIdx++, "iconArrowUP",
                        CK3InstitutionSystem.TierLabel(curT),
                        pTitle + " (" + pHolder + ")",
                        ColGold, !string.IsNullOrEmpty(pt.HolderName) ? ColCream : ColMuted,
                        () => Open(jumpT, jumpI));
                    curI = pt.Parent;
                    curT++;
                }
            }

            // =================================================================
            // 6. Past / Former Holders History (曾经的拥有者 · 历代头衔史)
            // =================================================================
            int histCnt = t.History != null ? t.History.Count : 0;
            CreateFlankedSectionTitle(_contentRoot,
                string.Format("{0} ({1})", CK3InstitutionSystem.L("历任拥有者 · 头衔史", "Title History"), histCnt),
                "iconClock");
            RectTransform histCard = CreateNativeBox(_contentRoot, 4, 2);

            if (histCnt == 0)
            {
                CreateText(histCard, CK3InstitutionSystem.L("尚无历代持有记录。", "No recorded history yet."),
                    7, ColMuted, TextAnchor.MiddleCenter);
            }
            else
            {
                int rIdx = 0;
                for (int hi = histCnt - 1; hi >= 0; hi--)
                {
                    TitleHistoryEntry he = t.History[hi];
                    bool isCur = (hi == histCnt - 1 && he.RealmId != 0L && he.RealmId == t.HolderId);
                    bool extinct = !isCur && he.RealmId > 0L && CK3KingdomArchive.IsExtinct(he.RealmId);
                    string badge = isCur
                        ? CK3InstitutionSystem.L("现任", "Now")
                        : (extinct ? CK3InstitutionSystem.L("已灭", "Fallen") : CK3InstitutionSystem.L("曾任", "Past"));
                    string reason = CK3InstitutionSystem.UseHanzi ? he.ReasonZh : he.ReasonEn;
                    string rulerPart = (!string.IsNullOrEmpty(he.RulerName) && he.RulerName != "-") ? (" · " + he.RulerName) : string.Empty;

                    string leftTxt = string.Format("第{0}年 [{1}]", he.Year, badge);
                    string rightTxt = string.Format("{0}{1} ({2})", he.RealmName, rulerPart, reason);
                    long histRid = he.RealmId;
                    if (histRid > 0L)
                    {
                        CreateClickableRow(histCard, rIdx++, isCur ? "iconCrown" : (extinct ? "iconClock" : "iconCrownSilver"),
                            leftTxt, rightTxt + (extinct ? " ↗档案" : ""),
                            isCur ? ColGold : ColMuted,
                            isCur ? ColGold : (extinct ? ColOrange : ColCream),
                            () =>
                            {
                                Kingdom liveK = World.world != null && World.world.kingdoms != null ? World.world.kingdoms.get(histRid) : null;
                                if (liveK != null && liveK.isAlive())
                                {
                                    SelectedMetas.selected_kingdom = liveK;
                                    ScrollWindow.showWindow("kingdom");
                                }
                                else
                                {
                                    CK3KingdomArchive.OpenArchiveWindow(histRid);
                                }
                            });
                    }
                    else
                    {
                        CreateStatRow(histCard, rIdx++, leftTxt, rightTxt, ColMuted, "iconCrownSilver", ColMuted);
                    }
                }
            }

            // =================================================================
            // 6B. Title Claimants (aligned with CK3 TITLE_VIEW_CLAIMANTS!)
            // =================================================================
            List<TitleClaimantInfo> claimants = CK3InstitutionSystem.GetTitleClaimants(tier, idx);
            if (claimants.Count > 0)
            {
                CreateFlankedSectionTitle(_contentRoot,
                    string.Format("{0} ({1})", CK3InstitutionSystem.L("头衔声索者", "Claimants"), claimants.Count),
                    "iconLeaders");
                RectTransform clmCard = CreateNativeBox(_contentRoot, 4, 2);
                int showClm = Mathf.Min(claimants.Count, 6);
                for (int ci = 0; ci < showClm; ci++)
                {
                    TitleClaimantInfo cl = claimants[ci];
                    long rid = cl.RealmId;
                    string tag = cl.IsStrongFormerHolder ? CK3InstitutionSystem.L("旧主·强声索", "Strong Claim") : CK3InstitutionSystem.L("法理声索", "De Jure Claim");
                    CreateClickableRow(clmCard, ci, cl.IsStrongFormerHolder ? "iconCrownSilver" : "iconLeaders",
                        cl.RealmName, string.Format("{0} ({1}%)", tag, cl.ControlPercent),
                        cl.IsStrongFormerHolder ? ColOrange : ColCream, ColMuted,
                        () =>
                        {
                            Kingdom ck = World.world != null && World.world.kingdoms != null ? World.world.kingdoms.get(rid) : null;
                            if (ck != null && ck.isAlive())
                            {
                                SelectedMetas.selected_kingdom = ck;
                                SelectedObjects.setNanoObject(ck);
                                ScrollWindow.showWindow("kingdom");
                            }
                        });
                }
            }

            // =================================================================
            // 7. Sub-Titles / Cities (下属法理 / 境内城邑 — using native iconArrowMetaRight!)
            // =================================================================
            if (tier > CK3InstitutionSystem.TierCounty)
            {
                List<int> children = CK3InstitutionSystem.GetChildDeJureIndices(tier, idx);
                int cTier = tier - 1;
                CreateFlankedSectionTitle(_contentRoot,
                    string.Format("{0} · {1} ({2})", CK3InstitutionSystem.L("下属法理", "Sub-Titles"), CK3InstitutionSystem.TierLabel(cTier), children.Count),
                    "iconCity");
                RectTransform subCard = CreateNativeBox(_contentRoot, 4, 2);

                if (children.Count == 0)
                {
                    CreateText(subCard, CK3InstitutionSystem.L("无下属法理区域", "No sub-titles"), 7, ColMuted, TextAnchor.MiddleCenter);
                }
                else
                {
                    for (int i = 0; i < children.Count; i++)
                    {
                        int cIdx = children[i];
                        DeJureTitle ct = CK3InstitutionSystem.GetDeJureTitle(cTier, cIdx);
                        if (ct == null) continue;
                        string cTitle = (ct.Named && !string.IsNullOrEmpty(ct.Display)) ? ct.Display : (CK3InstitutionSystem.TierLabel(cTier) + " #" + (cIdx + 1));
                        string cHolder;
                        if (cTier == CK3InstitutionSystem.TierCounty)
                        {
                            List<City> subCities = CK3InstitutionSystem.GetCitiesInDeJureTitle(cTier, cIdx);
                            cHolder = (subCities != null && subCities.Count > 0)
                                ? string.Format("[已建] {0}", !string.IsNullOrEmpty(ct.HolderName) ? ct.HolderName : subCities[0].name)
                                : CK3InstitutionSystem.L("[未建·荒地]", "[Unbuilt]");
                        }
                        else if (cTier == CK3InstitutionSystem.TierMarquessate && ct.TotalChildCount > 0)
                        {
                            string bTag = ct.IsEmergentReady
                                ? string.Format("{0}/{1}齐", ct.BuiltChildCount, ct.TotalChildCount)
                                : string.Format("筹{0}/{1}", ct.BuiltChildCount, ct.TotalChildCount);
                            cHolder = !string.IsNullOrEmpty(ct.HolderName) ? (ct.HolderName + " · " + bTag) : bTag;
                        }
                        else
                        {
                            cHolder = !string.IsNullOrEmpty(ct.HolderName) ? ct.HolderName : CK3InstitutionSystem.L("空悬", "Vacant");
                        }
                        int jumpC = cIdx;
                        CreateClickableRow(subCard, i, "iconArrowMetaRight", cTitle, cHolder,
                            ColGold, !string.IsNullOrEmpty(ct.HolderName) ? ColCream : ColMuted,
                            () => Open(cTier, jumpC));
                    }
                }
            }
            else
            {
                RectTransform list = CreateVCol(_contentRoot, 3f, false);
                ShowSettlements(list, citiesInside);
                _nameCard.RefreshCities = () =>
                {
                    for (int i = list.childCount - 1; i >= 0; i--)
                    {
                        GameObject old = list.GetChild(i).gameObject;
                        old.SetActive(false);
                        UnityEngine.Object.Destroy(old);
                    }
                    ShowSettlements(list, CK3InstitutionSystem.GetCitiesInDeJureTitle(tier, idx));
                };
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(_contentRoot);
            if (_window != null) _window.resetScroll();
        }

        private static void ShowSettlements(RectTransform parent, List<City> cities)
        {
            CreateFlankedSectionTitle(parent, CK3InstitutionSystem.L("境内城邑", "Cities") + " (" + cities.Count + ")", "iconCity");
            RectTransform box = CreateNativeBox(parent, 4, 2);
            if (cities.Count == 0)
                CreateText(box, CK3InstitutionSystem.L("境内暂无城邑定居", "No settled cities"), 7, ColMuted, TextAnchor.MiddleCenter);
            for (int i = 0; i < cities.Count; i++)
            {
                City city = cities[i];
                string owner = city.kingdom != null ? city.kingdom.name : "-";
                CreateClickableRow(box, i, "iconCity", CK3FolioUI.Short(city.name, 28),
                    CK3FolioUI.Short(owner, 24) + " (" + city.getPopulationPeople() + ")", ColCream, ColMuted, () =>
                    {
                        if (city == null || !city.isAlive()) return;
                        SelectedMetas.selected_city = city;
                        SelectedObjects.setNanoObject(city);
                        ScrollWindow.showWindow("city");
                    });
            }
        }

        // Keep this portion live while a city is founded, abandoned or changes culture.
        // Rebuilding the entire scroll window here would discard an in-progress rename.
        private sealed class ToponymCard
        {
            internal Action RefreshCities;
            private readonly int tier, index;
            private readonly MapStats map = World.world.map_stats;
            internal readonly DeJureTitle Title;
            private readonly Text heading, tradition, prompt, baseCaption, restoreCaption;
            private readonly Text powerCaption, saveCaption, focusCaption;
            private readonly Text[] forms = new Text[CK3ToponymRules.StyleCount];
            // Zero is the base. Preserve each unfinished input while comparing
            // the eight local forms or when the annual census changes the seat.
            private readonly string[] drafts = new string[CK3ToponymRules.StyleCount + 1];
            private readonly InputField edit;
            private readonly Button save, restore, basis;
            private string baseName, display, initial;
            private int original, local, area, selected = -1;
            private long holder;
            private bool chinese;

            internal ToponymCard(int tier, int index, DeJureTitle title)
            {
                this.tier = tier;
                this.index = index;
                Title = title;
                RectTransform card = CreateNativeBox(_contentRoot, 4, 3);
                heading = CK3FolioUI.Body(card, "", ColGold, 9);
                heading.fontStyle = FontStyle.Bold;
                tradition = CK3FolioUI.Body(card, "", ColCream, 7);
                for (int i = 0; i < forms.Length; i += 2)
                {
                    RectTransform row = CreateHRow(card, 3f);
                    for (int j = i; j < i + 2; j++)
                    {
                        int style = j;
                        Button b = CK3FolioUI.Choice(row, "", CK3FolioUI.Language, () => Choose(style));
                        forms[j] = b.GetComponentInChildren<Text>(true);
                    }
                }
                prompt = CK3FolioUI.Body(card, "", CK3FolioUI.Language, 7);
                RectTransform rename = CreateHRow(card, 3f);
                edit = CreateInputField(rename, title.Name, 18f);
                save = CreateButton(rename, "", 47f, 18f, Commit);
                saveCaption = save.GetComponentInChildren<Text>(true);
                RectTransform tools = CreateHRow(card, 3f);
                basis = CK3FolioUI.Choice(tools, "", ColCream, () => Choose(-1));
                baseCaption = basis.GetComponentInChildren<Text>(true);
                restore = CK3FolioUI.Choice(tools, "", CK3FolioUI.Script, Restore);
                restoreCaption = restore.GetComponentInChildren<Text>(true);
                edit.onValueChanged.AddListener(Validate);
                RectTransform controls = CreateHRow(card, 3f);
                Button power = CreateIconTextButton(controls, "iconZones", "", 0, 18f,
                    () => { if (Current()) CK3GodPowers.Open(tier, index); }, true);
                powerCaption = power.GetComponentInChildren<Text>(true);
                Button focus = CreateIconTextButton(controls, "iconInspect", "", 46f, 18f, () =>
                {
                    if (Current() && World.world.move_camera != null)
                        World.world.move_camera.focusOn(CK3InstitutionSystem.GetTitleWorldCenter(tier, index));
                });
                focusCaption = focus.GetComponentInChildren<Text>(true);
                Refresh(title, true);
            }

            private bool Current()
            {
                return _nameCard == this && IsOpen && World.world != null && map != null &&
                    ReferenceEquals(map, World.world.map_stats) && Title.ZoneCount > 0 &&
                    CK3InstitutionSystem.GetDeJureTitle(tier, index) == Title;
            }

            private void Choose(int style)
            {
                if (!Current() || style == selected) return;
                drafts[selected + 1] = edit.text == initial ? null : edit.text;
                selected = style;
                ShowEditor();
            }

            private void Validate(string draft)
            {
                string value = draft == null ? "" : draft.Trim();
                bool dirty = draft != initial;
                bool custom = selected >= 0 && CK3ToponymRules.Custom(Title, selected).Length != 0;
                save.interactable = value.Length != 0 && value != initial && value.IndexOf('<') < 0 &&
                    value.IndexOf('>') < 0 && value.IndexOf('|') < 0 && (selected < 0 || value.Length <= 32);
                restore.interactable = dirty || custom;
                restoreCaption.text = dirty || selected == -1 ? (chinese ? "撤销输入" : "Discard draft") :
                    (chinese ? "还原此称呼" : "Use default");
            }

            private void ShowEditor()
            {
                for (int i = 0; i < forms.Length; i++)
                {
                    string form = CK3ToponymRules.Reading(Title, i, tier > CK3InstitutionSystem.TierCounty);
                    bool custom = CK3ToponymRules.Custom(Title, i).Length > 0;
                    forms[i].text = (i == selected ? "▶ " : "") + CK3InstitutionSystem.ToponymStyleLabel(i) +
                        (custom ? " ◆ " : "  ") + CK3FolioUI.Short(form, 21);
                    forms[i].color = i == selected ? ColGold : i == local ? CK3FolioUI.Culture : ColCream;
                    forms[i].fontStyle = i == selected || i == local ? FontStyle.Bold : FontStyle.Normal;
                }
                bool baseEdit = selected < 0;
                basis.interactable = !baseEdit;
                baseCaption.text = baseEdit ? (chinese ? "正在编辑本名" : "Editing base") :
                    (chinese ? "返回本名" : "Edit base");
                prompt.text = baseEdit ?
                    (chinese ? "点选文化可改单一称呼。锁定本名时保留 ◆ 手定称呼。" :
                        "Pick a culture to edit. A locked base keeps ◆ custom names.") :
                    CK3InstitutionSystem.ToponymStyleLabel(selected) +
                        (chinese ? "  ·  仅修改此文化的叫法，重建沿用。" :
                            "  ·  Only this culture, including rebuilt towns.");
                saveCaption.text = baseEdit ? (chinese ? "改名锁定" : "Set base") :
                    (chinese ? "保存称呼" : "Set name");
                initial = baseEdit ? baseName :
                    CK3ToponymRules.Reading(Title, selected, tier > CK3InstitutionSystem.TierCounty);
                edit.characterLimit = Math.Max(baseEdit ? 28 : 32, initial.Length);
                edit.text = drafts[selected + 1] ?? initial;
                Validate(edit.text);
            }

            private void Restore()
            {
                if (!Current()) return;
                if (edit.text != initial)
                {
                    drafts[selected + 1] = null;
                    ShowEditor();
                    return;
                }
                if (selected < 0 || CK3ToponymRules.Custom(Title, selected).Length == 0) return;
                if (CK3InstitutionSystem.SetTitleReading(tier, index, selected, string.Empty))
                    CK3FolioUI.Toast(CK3InstitutionSystem.L("已还原此文化的称呼。", "Local name restored."));
            }

            private void Commit()
            {
                if (!Current() || !save.interactable) return;
                bool applied = selected < 0 ? CK3InstitutionSystem.RenameDeJureTitle(tier, index, edit.text) :
                    CK3InstitutionSystem.SetTitleReading(tier, index, selected, edit.text.Trim());
                if (!applied)
                {
                    CK3FolioUI.Toast(CK3InstitutionSystem.L("地名未更改，请核对输入和当前地图。",
                        "No changes. Check the name and active map."));
                    return;
                }
                drafts[selected + 1] = null;
                ShowEditor();
                string note = selected < 0 ? CK3InstitutionSystem.L("已锁定本名 ", "Base name set to ") :
                    CK3InstitutionSystem.ToponymStyleLabel(selected) + "  ·  ";
                CK3FolioUI.Toast(note + initial);
            }

            internal void Refresh(DeJureTitle title, bool force = false)
            {
                if (!force && area == title.ZoneCount && holder == title.HolderId &&
                    original == title.ToponymStyle && local == title.LocalStyle && baseName == title.Name &&
                    display == title.Display && chinese == CK3InstitutionSystem.UseHanzi) return;
                if (initial != null)
                    drafts[selected + 1] = edit.text == initial ? null : edit.text;
                area = title.ZoneCount;
                holder = title.HolderId;
                baseName = title.Name;
                display = title.Display;
                original = title.ToponymStyle;
                local = title.LocalStyle;
                chinese = CK3InstitutionSystem.UseHanzi;
                if (_window.titleText != null)
                {
                    _window.titleText.supportRichText = false;
                    _window.titleText.text = string.IsNullOrEmpty(display) ? CK3InstitutionSystem.WildernessLabel() : display;
                }
                heading.text = (chinese ? "本名   " : "Base name   ") + baseName;
                tradition.text = CK3InstitutionSystem.DescribeToponyms(tier, index);
                ShowEditor();
                focusCaption.text = chinese ? "定位" : "Focus";
                powerCaption.text = chinese ? "修界神力  ·  " + area + " 格" : "Edit borders  ·  " + area + " zones";
                if (RefreshCities != null) RefreshCities();
                LayoutRebuilder.MarkLayoutForRebuild(_contentRoot);
            }
        }

        // =====================================================================
        // Active Actor Kingdom Selector (allows God Mode to act as ANY realm!)
        // =====================================================================
        private static Kingdom ResolveActorKingdom(Kingdom holderK, long topControllerId)
        {
            if (World.world == null || World.world.kingdoms == null) return null;
            if (_actorKingdomId > 0L)
            {
                Kingdom saved = World.world.kingdoms.get(_actorKingdomId);
                if (saved != null && saved.isAlive() && saved.isCiv() && !saved.wild) return saved;
            }
            NanoObject sel = SelectedObjects.getSelectedNanoObject();
            Kingdom sk = sel as Kingdom;
            if (sk == null && sel is City sc && sc.isAlive()) sk = sc.kingdom;
            if (sk != null && sk.isAlive() && sk.isCiv() && !sk.wild)
            {
                _actorKingdomId = sk.id;
                return sk;
            }
            if (holderK != null && holderK.isAlive()) { _actorKingdomId = holderK.id; return holderK; }
            if (topControllerId > 0L)
            {
                Kingdom tk = World.world.kingdoms.get(topControllerId);
                if (tk != null && tk.isAlive() && tk.isCiv() && !tk.wild) { _actorKingdomId = tk.id; return tk; }
            }
            List<Kingdom> list = World.world.kingdoms.list;
            Kingdom best = null; int bestC = -1;
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    Kingdom cand = list[i];
                    if (cand == null || !cand.isAlive() || !cand.isCiv() || cand.wild) continue;
                    int cc = cand.countCities();
                    if (cc > bestC) { bestC = cc; best = cand; }
                }
            }
            if (best != null) _actorKingdomId = best.id;
            return best;
        }

        private static void CycleActorKingdom(long currentId)
        {
            if (World.world == null || World.world.kingdoms == null || World.world.kingdoms.list == null) return;
            List<Kingdom> civs = new List<Kingdom>(16);
            List<Kingdom> all = World.world.kingdoms.list;
            for (int i = 0; i < all.Count; i++)
            {
                Kingdom k = all[i];
                if (k != null && k.isAlive() && k.isCiv() && !k.wild) civs.Add(k);
            }
            if (civs.Count == 0) return;
            int idx = civs.FindIndex(k => k.id == currentId);
            _actorKingdomId = civs[(idx + 1) % civs.Count].id;
        }

        // =====================================================================
        // Authentic Native WorldBox Prefab Compositors
        // =====================================================================

        internal static void BuildCenterEmblemBox(Transform parent, int tier, Kingdom holderK)
        {
            GameObject box = new GameObject("EmblemFrame", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            box.transform.SetParent(parent, false);
            Image bg = box.GetComponent<Image>();
            bg.sprite = _emblemBgSprite != null ? _emblemBgSprite : (_panelBoxSprite != null ? _panelBoxSprite : _whiteSprite);
            bg.type = (bg.sprite != _whiteSprite) ? Image.Type.Sliced : Image.Type.Simple;
            bg.color = (_emblemBgSprite != null) ? Color.white : ColPillBg;

            LayoutElement le = box.GetComponent<LayoutElement>();
            le.minWidth = 46f; le.preferredWidth = 46f;
            le.minHeight = 48f; le.preferredHeight = 48f;

            // If held by a living Kingdom, instantiate WorldBox's REAL KingdomBanner inside the emblem frame!
            bool placedBanner = false;
            if (holderK != null && _kingdomBannerPrefab != null)
            {
                try
                {
                    KingdomBanner b = UnityEngine.Object.Instantiate(_kingdomBannerPrefab, box.transform, false);
                    RectTransform brt = b.GetComponent<RectTransform>();
                    brt.anchorMin = new Vector2(0.5f, 0.5f);
                    brt.anchorMax = new Vector2(0.5f, 0.5f);
                    brt.pivot = new Vector2(0.5f, 0.5f);
                    brt.anchoredPosition = new Vector2(0f, -2f);
                    brt.localScale = new Vector3(0.95f, 0.95f, 1f);
                    b.load(holderK);
                    placedBanner = true;
                }
                catch { placedBanner = false; }
            }

            // Tier Crown icon: perched on top of the heraldic banner (like KingdomWindow!) or centered if vacant
            Sprite crownSp = GetTierCrownSprite(tier);
            if (crownSp != null)
            {
                GameObject cr = new GameObject("TierCrown", typeof(RectTransform), typeof(Image));
                cr.transform.SetParent(box.transform, false);
                Image cImg = cr.GetComponent<Image>();
                cImg.sprite = crownSp;
                cImg.preserveAspect = true;
                RectTransform crt = cr.GetComponent<RectTransform>();
                crt.anchorMin = new Vector2(0.5f, placedBanner ? 1f : 0.5f);
                crt.anchorMax = new Vector2(0.5f, placedBanner ? 1f : 0.5f);
                crt.pivot = new Vector2(0.5f, 0.5f);
                crt.anchoredPosition = placedBanner ? new Vector2(0f, -2f) : Vector2.zero;
                crt.sizeDelta = placedBanner ? new Vector2(18f, 14f) : new Vector2(28f, 24f);
            }
        }

        internal static void BuildHolderVisualAvatar(Transform parent, Kingdom holderK, Actor king)
        {
            // Reuse WorldBox's genuine UnitAvatarElement (golden king portrait with live pixel sprite & tooltip!)
            if (king != null && _unitAvatarPrefab != null)
            {
                try
                {
                    GameObject slot = new GameObject("KingAvatarSlot", typeof(RectTransform), typeof(LayoutElement));
                    slot.transform.SetParent(parent, false);
                    LayoutElement le = slot.GetComponent<LayoutElement>();
                    le.minWidth = 34f; le.preferredWidth = 34f;
                    le.minHeight = 34f; le.preferredHeight = 34f;

                    UiUnitAvatarElement av = UnityEngine.Object.Instantiate(_unitAvatarPrefab, slot.transform, false);
                    RectTransform art = av.GetComponent<RectTransform>();
                    art.anchorMin = new Vector2(0.5f, 0.5f);
                    art.anchorMax = new Vector2(0.5f, 0.5f);
                    art.pivot = new Vector2(0.5f, 0.5f);
                    art.anchoredPosition = Vector2.zero;
                    art.localScale = new Vector3(0.85f, 0.85f, 1f);
                    av.load(king);
                    return;
                }
                catch { }
            }

            // Fallback: real KingdomBanner
            if (holderK != null && _kingdomBannerPrefab != null)
            {
                try
                {
                    GameObject slot = new GameObject("RealmBannerSlot", typeof(RectTransform), typeof(LayoutElement));
                    slot.transform.SetParent(parent, false);
                    LayoutElement le = slot.GetComponent<LayoutElement>();
                    le.minWidth = 32f; le.preferredWidth = 32f;
                    le.minHeight = 32f; le.preferredHeight = 32f;

                    KingdomBanner b = UnityEngine.Object.Instantiate(_kingdomBannerPrefab, slot.transform, false);
                    RectTransform brt = b.GetComponent<RectTransform>();
                    brt.anchorMin = new Vector2(0.5f, 0.5f);
                    brt.anchorMax = new Vector2(0.5f, 0.5f);
                    brt.pivot = new Vector2(0.5f, 0.5f);
                    brt.anchoredPosition = Vector2.zero;
                    brt.localScale = new Vector3(0.82f, 0.82f, 1f);
                    b.load(holderK);
                    return;
                }
                catch { }
            }

            Sprite sp = LoadIcon("iconKings");
            if (sp != null) CreateIcon(parent, sp, 22f, 22f);
        }

        // =====================================================================
        // Lightweight Native uGUI Builders (Zero black rounded holes, crisp pixel fit)
        // =====================================================================

        internal static RectTransform CreateNativeBox(Transform parent, int pad, float spacing)
        {
            GameObject go = new GameObject("WanguoNativeBox", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            Sprite ornate = CK3WanguoTheme.SpriteOrnateFrame;
            if (ornate != null)
            {
                img.sprite = ornate;
                img.type = Image.Type.Sliced;
                img.color = Color.white;
            }
            else
            {
                img.sprite = _panelBoxSprite != null ? _panelBoxSprite : _whiteSprite;
                img.type = (_panelBoxSprite != null) ? Image.Type.Sliced : Image.Type.Simple;
                img.color = ColCardBg;
            }

            VerticalLayoutGroup vlg = go.GetComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(pad + 2, pad + 2, pad + 1, pad + 1);
            vlg.spacing = spacing;
            vlg.childAlignment = TextAnchor.UpperLeft;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            return go.GetComponent<RectTransform>();
        }

        internal static void CreateCompactStatCell(Transform parent, string iconName, string value, Color valColor)
        {
            GameObject cell = new GameObject("StatCell", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            cell.transform.SetParent(parent, false);
            Image img = cell.GetComponent<Image>();
            img.sprite = _statCellSprite != null ? _statCellSprite : _whiteSprite;
            img.type = (_statCellSprite != null) ? Image.Type.Sliced : Image.Type.Simple;
            img.color = (_statCellSprite != null) ? Color.white : ColStatCell;

            LayoutElement le = cell.GetComponent<LayoutElement>();
            le.minHeight = 14f;
            le.preferredHeight = 14f;

            HorizontalLayoutGroup hlg = cell.GetComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(4, 5, 1, 1);
            hlg.spacing = 3f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            Sprite sp = LoadIcon(iconName);
            if (sp != null) CreateIcon(cell.transform, sp, 10f, 10f);

            Text txt = CreateText(cell.transform, value, 7, valColor, TextAnchor.MiddleRight, FontStyle.Bold);
            txt.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
        }

        internal static void CreatePillBanner(Transform parent, string text, string leftIcon, string rightIcon, Color textColor)
        {
            GameObject pill = new GameObject("PillBanner", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            pill.transform.SetParent(parent, false);
            Image img = pill.GetComponent<Image>();
            img.sprite = _pillBarSprite != null ? _pillBarSprite : _whiteSprite;
            img.type = (_pillBarSprite != null) ? Image.Type.Sliced : Image.Type.Simple;
            img.color = (_pillBarSprite != null) ? Color.white : ColPillBg;

            LayoutElement le = pill.GetComponent<LayoutElement>();
            le.minHeight = 16f;
            le.preferredHeight = 16f;

            HorizontalLayoutGroup hlg = pill.GetComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(6, 6, 1, 1);
            hlg.spacing = 4f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            Sprite ls = LoadIcon(leftIcon);
            if (ls != null) CreateIcon(pill.transform, ls, 11f, 11f);
            Text t = CreateText(pill.transform, text, 8, textColor, TextAnchor.MiddleCenter, FontStyle.Bold);
            t.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            Sprite rs = LoadIcon(rightIcon);
            if (rs != null) CreateIcon(pill.transform, rs, 11f, 11f);
        }

        internal static void CreateFlankedSectionTitle(Transform parent, string title, string iconName)
        {
            RectTransform row = CreateHRow(parent, 4f);
            HorizontalLayoutGroup hlg = row.GetComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(4, 4, 2, 0);
            hlg.childAlignment = TextAnchor.MiddleCenter;

            Sprite sp = LoadIcon(iconName);
            if (sp != null) CreateIcon(row, sp, 11f, 11f);
            Text t = CreateText(row, title, 8, ColGold, TextAnchor.MiddleCenter, FontStyle.Bold);
            t.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            if (sp != null) CreateIcon(row, sp, 11f, 11f);
            CK3WanguoTheme.CreateFadingRule(parent);
        }

        internal static RectTransform CreateHRow(Transform parent, float spacing)
        {
            GameObject go = new GameObject("Row", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            go.transform.SetParent(parent, false);
            HorizontalLayoutGroup hlg = go.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = spacing;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;
            return go.GetComponent<RectTransform>();
        }

        internal static RectTransform CreateVCol(Transform parent, float spacing, bool flexibleWidth)
        {
            GameObject go = new GameObject("Col", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            VerticalLayoutGroup vlg = go.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = spacing;
            vlg.childAlignment = TextAnchor.MiddleLeft;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            if (flexibleWidth) go.GetComponent<LayoutElement>().flexibleWidth = 1f;
            return go.GetComponent<RectTransform>();
        }

        internal static void CreateIcon(Transform parent, Sprite sp, float w, float h)
        {
            GameObject go = new GameObject("Icon", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.sprite = sp;
            img.preserveAspect = true;
            LayoutElement le = go.GetComponent<LayoutElement>();
            le.minWidth = w; le.preferredWidth = w;
            le.minHeight = h; le.preferredHeight = h;
        }

        internal static Text CreateText(Transform parent, string text, int fontSize, Color color, TextAnchor align, FontStyle style = FontStyle.Normal, float fixedWidth = 0f)
        {
            GameObject go = new GameObject("Text", typeof(RectTransform), typeof(Text), typeof(Shadow));
            go.transform.SetParent(parent, false);
            Text t = go.GetComponent<Text>();
            t.font = _nativeFont;
            t.fontSize = fontSize;
            t.fontStyle = style;
            t.color = color;
            t.alignment = align;
            t.text = text ?? string.Empty;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.supportRichText = true;

            Shadow sh = go.GetComponent<Shadow>();
            sh.effectColor = new Color(0f, 0f, 0f, 0.72f);
            sh.effectDistance = new Vector2(0.8f, -0.8f);

            if (fixedWidth > 0f)
            {
                LayoutElement le = go.AddComponent<LayoutElement>();
                le.minWidth = fixedWidth;
                le.preferredWidth = fixedWidth;
            }
            return t;
        }

        internal static void CreateStatRow(Transform parent, int rowIndex, string label, string value, Color valCol, string iconName, Color? labelCol = null)
        {
            GameObject bg = new GameObject("StatRow", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            bg.transform.SetParent(parent, false);
            Image img = bg.GetComponent<Image>();
            img.sprite = _whiteSprite;
            img.color = (rowIndex % 2 == 0) ? ColRowEven : ColRowOdd;
            bg.GetComponent<LayoutElement>().minHeight = 14f;

            HorizontalLayoutGroup hlg = bg.GetComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(4, 4, 2, 2);
            hlg.spacing = 4f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            Sprite sp = LoadIcon(iconName);
            if (sp != null) CreateIcon(bg.transform, sp, 10f, 10f);

            Text lbl = CreateText(bg.transform, label, 7, labelCol ?? ColMuted, TextAnchor.MiddleLeft);
            LayoutElement lblLe = lbl.gameObject.AddComponent<LayoutElement>();
            lblLe.minWidth = 44f;
            lblLe.flexibleWidth = 0.40f;

            Text val = CreateText(bg.transform, value, 7, valCol, TextAnchor.MiddleRight);
            LayoutElement valLe = val.gameObject.AddComponent<LayoutElement>();
            valLe.flexibleWidth = 0.60f;
        }

        internal static void CreateClickableRow(Transform parent, int rowIndex, string iconName, string leftText, string rightText, Color leftCol, Color rightCol, UnityAction onClick)
        {
            GameObject bg = new GameObject("ClickRow", typeof(RectTransform), typeof(Image), typeof(Button), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            bg.transform.SetParent(parent, false);
            Image img = bg.GetComponent<Image>();
            img.sprite = _whiteSprite;
            img.color = (rowIndex % 2 == 0) ? ColRowEven : ColRowOdd;
            bg.GetComponent<LayoutElement>().minHeight = 15f;

            Button btn = bg.GetComponent<Button>();
            btn.targetGraphic = img;
            ColorBlock cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.26f, 1.24f, 1.12f, 1f);
            cb.pressedColor = new Color(0.85f, 0.85f, 0.80f, 1f);
            btn.colors = cb;
            if (onClick != null) btn.onClick.AddListener(onClick);

            HorizontalLayoutGroup hlg = bg.GetComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(4, 4, 2, 2);
            hlg.spacing = 4f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            Sprite sp = LoadIcon(iconName);
            if (sp != null) CreateIcon(bg.transform, sp, 10f, 10f);

            Text l = CreateText(bg.transform, leftText, 7, leftCol, TextAnchor.MiddleLeft);
            LayoutElement lLe = l.gameObject.AddComponent<LayoutElement>();
            lLe.flexibleWidth = 0.50f;

            Text r = CreateText(bg.transform, rightText, 7, rightCol, TextAnchor.MiddleRight);
            LayoutElement rLe = r.gameObject.AddComponent<LayoutElement>();
            rLe.flexibleWidth = 0.50f;
        }

        internal static void CreateProgressBar(Transform parent, float fill01, Color fillColor)
        {
            GameObject bg = new GameObject("BarBg", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            bg.transform.SetParent(parent, false);
            Image bgImg = bg.GetComponent<Image>();
            bgImg.sprite = _whiteSprite;
            bgImg.color = ColBarBg;
            LayoutElement le = bg.GetComponent<LayoutElement>();
            le.minHeight = 5f;
            le.preferredHeight = 5f;

            GameObject fill = new GameObject("BarFill", typeof(RectTransform), typeof(Image));
            fill.transform.SetParent(bg.transform, false);
            RectTransform frt = fill.GetComponent<RectTransform>();
            frt.anchorMin = new Vector2(0f, 0f);
            frt.anchorMax = new Vector2(Mathf.Clamp01(fill01), 1f);
            frt.offsetMin = new Vector2(1f, 1f);
            frt.offsetMax = new Vector2(-1f, -1f);
            Image fImg = fill.GetComponent<Image>();
            fImg.sprite = _whiteSprite;
            fImg.color = fillColor;
        }

        internal static Button CreateButton(Transform parent, string label, float width, float height, UnityAction onClick, bool flexibleWidth = false)
        {
            return CreateIconTextButton(parent, null, label, width, height, onClick, flexibleWidth, false);
        }

        internal static Button CreateToggleButton(Transform parent, string label, bool active, float height, UnityAction onClick, float width = 0f, bool flexibleWidth = true)
        {
            return CreateIconTextButton(parent, null, label, width, height, onClick, flexibleWidth, active);
        }

        internal static Button CreateIconTextButton(Transform parent, string iconName, string label, float width, float height, UnityAction onClick, bool flexibleWidth = false, bool activeHighlight = false)
        {
            GameObject go = new GameObject("Btn", typeof(RectTransform), typeof(Image), typeof(Button), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.sprite = _btnSprite != null ? _btnSprite : _whiteSprite;
            img.type = (_btnSprite != null) ? Image.Type.Sliced : Image.Type.Simple;
            img.color = activeHighlight ? ColBtnActiveTint : ColBtnTint;

            LayoutElement le = go.GetComponent<LayoutElement>();
            if (width > 0f) { le.minWidth = width; le.preferredWidth = width; }
            if (flexibleWidth) le.flexibleWidth = 1f;
            le.minHeight = height;
            le.preferredHeight = height;

            HorizontalLayoutGroup hlg = go.GetComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(4, 4, 1, 1);
            hlg.spacing = 3f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            Button btn = go.GetComponent<Button>();
            btn.targetGraphic = img;
            ColorBlock cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.16f, 1.12f, 0.96f, 1f);
            cb.pressedColor = new Color(0.78f, 0.78f, 0.78f, 1f);
            btn.colors = cb;
            if (onClick != null) btn.onClick.AddListener(onClick);

            Sprite sp = LoadIcon(iconName);
            if (sp != null) CreateIcon(go.transform, sp, 10f, 10f);
            Text bTxt = CreateText(go.transform, label, 7, ColCream, TextAnchor.MiddleCenter, FontStyle.Bold);
            bTxt.horizontalOverflow = HorizontalWrapMode.Overflow;
            bTxt.resizeTextForBestFit = true;
            bTxt.resizeTextMinSize = 5;
            bTxt.resizeTextMaxSize = 7;
            return btn;
        }

        internal static InputField CreateInputField(Transform parent, string initialText, float height)
        {
            GameObject go = new GameObject("NameInput", typeof(RectTransform), typeof(Image), typeof(InputField), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.sprite = _pillBarSprite != null ? _pillBarSprite : _whiteSprite;
            img.type = (_pillBarSprite != null) ? Image.Type.Sliced : Image.Type.Simple;
            img.color = (_pillBarSprite != null) ? new Color(0.85f, 0.85f, 0.85f, 1f) : ColInputBg;

            LayoutElement le = go.GetComponent<LayoutElement>();
            le.flexibleWidth = 1f;
            le.minHeight = height;
            le.preferredHeight = height;

            Text txt = CreateText(go.transform, initialText, 7, ColCream, TextAnchor.MiddleLeft);
            RectTransform trt = txt.GetComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = new Vector2(5f, 1f);
            trt.offsetMax = new Vector2(-5f, -1f);
            txt.supportRichText = false;

            InputField field = go.GetComponent<InputField>();
            field.textComponent = txt;
            field.lineType = InputField.LineType.SingleLine;
            field.characterLimit = Math.Max(28, initialText == null ? 0 : initialText.Length);
            field.onValidateInput = (value, index, ch) =>
                ch == '|' || ch == '<' || ch == '>' || char.IsControl(ch) ? '\0' : ch;
            field.text = initialText ?? string.Empty;
            field.caretColor = ColGold;
            field.selectionColor = new Color(0.85f, 0.68f, 0.25f, 0.40f);
            return field;
        }
    }
}
