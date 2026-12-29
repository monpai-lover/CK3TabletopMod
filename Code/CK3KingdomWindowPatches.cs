using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace CK3TabletopMod
{
    /// <summary>
    /// Direct Harmony redesign of WorldBox's native KingdomWindow (verified against AssetRipper export):
    ///   1. Rewrites top pill ("王国") to show real CK3 Primary Title Tier + Government + Mandate.
    ///   2. Updates KingdomStatsElement's i_cities counter to show real CK3 Domain/Limit (colored cleanly).
    ///   3. Cleans KingdomAlliesContainer so diplomacy bar stops squishing 30 neutral kingdoms together.
    ///   4. Injects native stone-framed CK3 sections right inside KingdomWindow's Content (between Diplomacy & King):
    ///        - CK3 Primary Title & Governance Bar (with 1-click Switch Title / Release Excess Vassals / [F6])
    ///        - Sovereign & Direct Vassals Banner Grid (real clickable KingdomBanners + Map Expand/Domain!)
    ///        - Live Interactive Relationship Topology Graph (clickable Liege/Vassals/Allies/Wars/Claimants web!)
    /// </summary>
    public static class CK3KingdomWindowPatches
    {
        private const string RootObjName = "ck3_kw_injected_root";
        private static bool _showTopologyInline = true;
        private static long _lastRenderedKingdomId = -1L;
        private static int _lastStateVer = -1;
        private static int _lastHierVer = -1;
        private static int _lastMetaVer = -1;
        private static KingdomBanner _bannerPrefab;

        [HarmonyPatch(typeof(KingdomWindow), "showTopPartInformation")]
        public static class Patch_KingdomWindow_ShowTopPartInformation
        {
            public static void Postfix(KingdomWindow __instance)
            {
                if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || !CK3InstitutionSystem.Ready)
                {
                    ToggleInjectedRoot(__instance, false);
                    return;
                }
                try
                {
                    Kingdom k = SelectedMetas.selected_kingdom;
                    if (k == null || !k.isAlive() || !k.isCiv() || k.wild)
                    {
                        ToggleInjectedRoot(__instance, false);
                        return;
                    }
                    KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
                    if (info == null || info.Tier < 0) return;

                    // 1. Replace generic "王国" pill bar text with CK3 Primary Title + Gov + Mandate!
                    UpdateTopTierPill(__instance, k, info);

                    // 2. Ensure & populate native CK3 Vassals + Topology sections inside KingdomWindow Content!
                    RefreshInjectedPanels(__instance, k, info, forceRebuild: true);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[CK3TabletopMod] KingdomWindow redesign patch failed: " + ex.Message);
                }
            }
        }

        [HarmonyPatch(typeof(KingdomStatsElement), "showContent")]
        public static class Patch_KingdomStatsElement_ShowContent
        {
            public static void Postfix(KingdomStatsElement __instance, ref IEnumerator __result)
            {
                if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || !CK3InstitutionSystem.Ready) return;
                __result = WrapStatsCoroutine(__instance, __result);
            }

            private static IEnumerator WrapStatsCoroutine(KingdomStatsElement elem, IEnumerator orig)
            {
                while (orig != null && orig.MoveNext())
                {
                    yield return orig.Current;
                }
                try
                {
                    Kingdom k = SelectedMetas.selected_kingdom;
                    if (k == null || !k.isAlive() || !k.isCiv() || k.wild) yield break;
                    KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
                    if (info == null || info.Tier < 0) yield break;
                    int curCities = k.countCities();
                    int domLimit = CK3InstitutionSystem.GetDomainLimit(info);
                    string col = curCities > domLimit ? "#FB2C21" : (curCities == domLimit ? "#F7CA57" : "#43FF43");
                    elem.setIconValue("i_cities", curCities, domLimit, col);
                }
                catch { }
            }
        }

        /// <summary>
        /// Replaces vanilla KingdomAlliesContainer's "dump all 30 neutral kingdoms" behavior with
        /// clean real non-vassal Allies (up to 6 readable banners), keeping Vassals & Topology inside our structured CK3 cards!
        /// </summary>
        [HarmonyPatch(typeof(KingdomAlliesContainer), "showContent")]
        public static class Patch_KingdomAlliesContainer_ShowContent
        {
            public static bool Prefix(KingdomAlliesContainer __instance, ref IEnumerator __result)
            {
                if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || !CK3InstitutionSystem.Ready) return true;
                __result = CleanAlliesCoroutine(__instance);
                return false;
            }

            private static IEnumerator CleanAlliesCoroutine(KingdomAlliesContainer container)
            {
                Kingdom self = SelectedMetas.selected_kingdom;
                if (self == null || !self.isAlive()) yield break;

                List<Kingdom> list = new List<Kingdom>(6);
                if (self.hasAlliance() && self.getAlliance() != null && self.getAlliance().kingdoms_list != null)
                {
                    Kingdom myLiege = CK3TributarySystem.GetHegemon(self);
                    List<Kingdom> allMembers = self.getAlliance().kingdoms_list;
                    for (int i = 0; i < allMembers.Count && list.Count < 6; i++)
                    {
                        Kingdom m = allMembers[i];
                        if (m == null || !m.isAlive() || m == self) continue;
                        // Skip own sworn vassals & liege here because they get their own spacious Vassals card + Topology graph!
                        if (CK3TributarySystem.GetHegemon(m) == self || m == myLiege) continue;
                        list.Add(m);
                    }
                }
                if (list.Count == 0) yield break;
                yield return new WaitForSecondsRealtime(0.025f);

                var poolField = AccessTools.Field(typeof(KingdomDiplomacyContainer<KingdomBanner, Kingdom, KingdomData>), "pool_elements");
                ObjectPoolGenericMono<KingdomBanner> pool = poolField != null
                    ? poolField.GetValue(container) as ObjectPoolGenericMono<KingdomBanner>
                    : null;
                if (pool == null) yield break;

                Vector3 sc = new Vector3(0.55f, 0.55f, 1f);
                for (int i = 0; i < list.Count; i++)
                {
                    Kingdom m = list[i];
                    if (m == null || m.isRekt()) continue;
                    KingdomBanner next = pool.getNext();
                    if (next == null) continue;
                    next.diplo_banner = true;
                    TipButton tb = next.GetComponent<TipButton>();
                    if (tb != null) { tb.showOnClick = true; tb.setDefaultScale(sc); }
                    next.load(m);
                    RectTransform rt = next.GetComponent<RectTransform>();
                    if (rt != null)
                    {
                        rt.SetAnchor(AnchorPresets.MiddleCenter);
                        rt.localScale = sc;
                        rt.anchoredPosition = Vector2.zero;
                    }
                }
            }
        }

        /// <summary>
        /// Mirrors Patch_KingdomAlliesContainer_ShowContent for the bottom SelectedKingdom tab:
        /// prevents WorldBox from cramming 70+ neutral kingdoms into a tiny horizontal bar (squishing flags into 2px slivers!).
        /// </summary>
        [HarmonyPatch(typeof(KingdomSelectedAlliesContainer), "update")]
        public static class Patch_KingdomSelectedAlliesContainer_Update
        {
            private static readonly System.Reflection.FieldInfo MetaObjField =
                AccessTools.Field(typeof(KingdomDiplomacyContainer<KingdomBanner, Kingdom, KingdomData>), "meta_object");
            private static readonly System.Reflection.FieldInfo PoolField =
                AccessTools.Field(typeof(KingdomDiplomacyContainer<KingdomBanner, Kingdom, KingdomData>), "pool_elements");
            private static readonly System.Reflection.FieldInfo TrackField =
                AccessTools.Field(typeof(KingdomDiplomacyContainer<KingdomBanner, Kingdom, KingdomData>), "track_objects");
            private static readonly System.Reflection.MethodInfo ClearMethod =
                AccessTools.Method(typeof(KingdomDiplomacyContainer<KingdomBanner, Kingdom, KingdomData>), "clear");

            public static bool Prefix(KingdomSelectedAlliesContainer __instance, Kingdom pKingdom)
            {
                if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || !CK3InstitutionSystem.Ready) return true;
                try
                {
                    if (MetaObjField != null) MetaObjField.SetValue(__instance, pKingdom);
                    if (ClearMethod != null) ClearMethod.Invoke(__instance, null);
                    if (pKingdom == null || !pKingdom.isAlive()) return false;

                    List<Kingdom> list = new List<Kingdom>(6);
                    if (pKingdom.hasAlliance() && pKingdom.getAlliance() != null && pKingdom.getAlliance().kingdoms_list != null)
                    {
                        Kingdom myLiege = CK3TributarySystem.GetHegemon(pKingdom);
                        List<Kingdom> allMembers = pKingdom.getAlliance().kingdoms_list;
                        for (int i = 0; i < allMembers.Count && list.Count < 6; i++)
                        {
                            Kingdom m = allMembers[i];
                            if (m == null || !m.isAlive() || m == pKingdom) continue;
                            if (CK3TributarySystem.GetHegemon(m) == pKingdom || m == myLiege) continue;
                            list.Add(m);
                        }
                    }

                    List<NanoObject> track = TrackField != null ? TrackField.GetValue(__instance) as List<NanoObject> : null;
                    if (track != null)
                    {
                        for (int i = 0; i < list.Count; i++) track.Add(list[i]);
                    }
                    if (list.Count == 0) return false;

                    ObjectPoolGenericMono<KingdomBanner> pool = PoolField != null
                        ? PoolField.GetValue(__instance) as ObjectPoolGenericMono<KingdomBanner>
                        : null;
                    if (pool == null) return false;

                    Vector3 sc = new Vector3(0.55f, 0.55f, 1f);
                    for (int i = 0; i < list.Count; i++)
                    {
                        Kingdom m = list[i];
                        if (m == null || m.isRekt()) continue;
                        KingdomBanner next = pool.getNext();
                        if (next == null) continue;
                        next.diplo_banner = true;
                        TipButton tb = next.GetComponent<TipButton>();
                        if (tb != null) { tb.showOnClick = true; tb.setDefaultScale(sc); }
                        RotateOnHover roh = next.GetComponentInChildren<RotateOnHover>();
                        if (roh != null) roh.enabled = true;
                        next.load(m);
                        RectTransform rt = next.GetComponent<RectTransform>();
                        if (rt != null)
                        {
                            rt.localScale = sc;
                        }
                    }
                    return false;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[CK3TabletopMod] KingdomSelectedAlliesContainer patch fallback: " + ex.Message);
                    return true;
                }
            }
        }

        private static void UpdateTopTierPill(KingdomWindow win, Kingdom k, KingdomInstitution info)
        {
            ScrollWindow sw = win.GetComponent<ScrollWindow>();
            if (sw == null || sw.transform_content == null) return;
            Transform tab = sw.transform_content.FindRecursive("title_tab");
            if (tab == null) return;
            Text txt = tab.GetComponentInChildren<Text>(true);
            if (txt == null) return;
            LocalizedText loc = txt.GetComponent<LocalizedText>();
            if (loc != null) loc.enabled = false;
            txt.resizeTextForBestFit = true;
            txt.resizeTextMinSize = 6;
            txt.resizeTextMaxSize = 10;
            int shownTier = (info.PrimaryTitleTier >= CK3InstitutionSystem.TierCounty) ? info.PrimaryTitleTier : info.Tier;
            txt.text = string.Format("{0} · {1} · 天命{2}",
                CK3InstitutionSystem.TierLabel(shownTier),
                CK3InstitutionSystem.GovLabel(info.Gov),
                info.Mandate);
        }

        private static void ToggleInjectedRoot(KingdomWindow win, bool active)
        {
            if (win == null) return;
            ScrollWindow sw = win.GetComponent<ScrollWindow>();
            if (sw == null || sw.transform_content == null) return;
            Transform existing = sw.transform_content.Find(RootObjName);
            if (existing != null && existing.gameObject.activeSelf != active)
                existing.gameObject.SetActive(active);
        }

        private static void RefreshInjectedPanels(KingdomWindow win, Kingdom k, KingdomInstitution info, bool forceRebuild)
        {
            ScrollWindow sw = win.GetComponent<ScrollWindow>();
            if (sw == null || sw.transform_content == null) return;
            RectTransform content = sw.transform_content;

            // Ensure shared native assets from CK3DeJureNativeWindow are initialized
            if (_bannerPrefab == null) _bannerPrefab = Resources.Load<KingdomBanner>("ui/PrefabBannerKingdom");

            // CRITICAL: WorldBox's KingdomWindow Content does NOT force-expand child widths!
            // Match the exact full stone cavity width (~206px, identical to the 战争/关系 bar right above!)
            float targetW = 206f;
            Transform relBar = content.Find("content_relations");
            if (relBar != null)
            {
                float rw = relBar.GetComponent<RectTransform>().rect.width;
                if (rw > 140f && rw < 280f) targetW = rw - 4f;
            }

            Transform existingT = content.Find(RootObjName);
            RectTransform root;
            if (existingT == null)
            {
                GameObject go = new GameObject(RootObjName, typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter), typeof(LayoutElement));
                go.transform.SetParent(content, false);
                root = go.GetComponent<RectTransform>();
                root.sizeDelta = new Vector2(targetW, 120f);
                LayoutElement rootLe = go.GetComponent<LayoutElement>();
                rootLe.minWidth = targetW;
                rootLe.preferredWidth = targetW;

                VerticalLayoutGroup vlg = go.GetComponent<VerticalLayoutGroup>();
                vlg.padding = new RectOffset(2, 2, 3, 4);
                vlg.spacing = 4f;
                vlg.childAlignment = TextAnchor.UpperCenter;
                vlg.childControlWidth = true;
                vlg.childControlHeight = true;
                vlg.childForceExpandWidth = true;
                vlg.childForceExpandHeight = false;

                ContentSizeFitter csf = go.GetComponent<ContentSizeFitter>();
                csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
                csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

                // Place cleanly between "content_relations" (外交) and "content_king" (国王)!
                if (relBar != null) go.transform.SetSiblingIndex(relBar.GetSiblingIndex() + 1);
            }
            else
            {
                root = existingT.GetComponent<RectTransform>();
                root.sizeDelta = new Vector2(targetW, root.sizeDelta.y);
                LayoutElement rootLe = root.GetComponent<LayoutElement>() ?? root.gameObject.AddComponent<LayoutElement>();
                rootLe.minWidth = targetW;
                rootLe.preferredWidth = targetW;
                root.gameObject.SetActive(true);
            }

            if (!forceRebuild && _lastRenderedKingdomId == k.id &&
                _lastStateVer == CK3InstitutionSystem.StateVersion &&
                _lastHierVer == CK3TributarySystem.HierarchyVersion &&
                _lastMetaVer == CK3WanguoMetaSystem.StateVersion)
            {
                return;
            }
            _lastRenderedKingdomId = k.id;
            _lastStateVer = CK3InstitutionSystem.StateVersion;
            _lastHierVer = CK3TributarySystem.HierarchyVersion;
            _lastMetaVer = CK3WanguoMetaSystem.StateVersion;

            // Make sure CK3DeJureNativeWindow's static font/sprites are ready (first KingdomWindow open before De Jure!)
            EnsureHelperFontInitialized(win);

            for (int i = root.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(root.GetChild(i).gameObject);

            // =================================================================
            // Section 1: CK3 Primary Title, Gov, Mandate & Over-Domain Strip
            //            (Full 206px width — crisp single-line rows, zero wrap!)
            // =================================================================
            RectTransform hdr = CK3DeJureNativeWindow.CreateNativeBox(root, 5, 3);
            string priTitle = CK3InstitutionSystem.GetRealmEffectiveTitleDisplay(k);
            int shownTier = (info.PrimaryTitleTier >= CK3InstitutionSystem.TierCounty) ? info.PrimaryTitleTier : info.Tier;
            CK3DeJureNativeWindow.CreateClickableRow(hdr, 0, "iconCrown",
                CK3InstitutionSystem.L("主头衔 (点此管理)", "Title (Manage)"),
                string.Format("{0} [{1}]", priTitle, CK3InstitutionSystem.TierLabel(shownTier)),
                CK3DeJureNativeWindow.ColCream, CK3DeJureNativeWindow.ColGold,
                () => CK3TitleManagerNativeWindow.Open(k));

            CK3DeJureNativeWindow.CreateClickableRow(hdr, 1, "iconKings",
                CK3InstitutionSystem.L("政体 / 继承 (点此调整)", "Gov / Law"),
                string.Format("{0} · {1} ▸", CK3InstitutionSystem.GovLabel(info.Gov), CK3InstitutionSystem.SuccLabel(info.SuccLaw)),
                CK3DeJureNativeWindow.ColMuted, CK3DeJureNativeWindow.ColCream,
                () => CK3GovernanceNativeWindow.Open(k, k.capital));

            // Compact Live Succession Heir & Partition Preview Strip!
            SuccessionPreviewResult succPrev = CK3SuccessionPatches.ComputeSuccessionPreview(k, 2);
            if (succPrev != null)
            {
                HeirCandidateInfo heir1 = succPrev.Candidates.Count > 0 ? succPrev.Candidates[0] : null;
                string heirTxt = heir1 != null
                    ? string.Format("{0}{1} · {2}", heir1.Name, heir1.IsDesignated ? "[储]" : string.Empty,
                        succPrev.WillPartition ? string.Format("⚠裂{0}城", succPrev.PartitionCityCount) : "无裂土")
                    : (succPrev.WillPartition ? string.Format("待选 · ⚠裂{0}城", succPrev.PartitionCityCount) : "宗室待选");
                Color heirCol = succPrev.WillPartition ? CK3DeJureNativeWindow.ColAmber : CK3DeJureNativeWindow.ColGreen;
                if (heir1 != null && heir1.Actor != null && heir1.Actor.isAlive())
                {
                    Actor capHeir = heir1.Actor;
                    CK3DeJureNativeWindow.CreateClickableRow(hdr, 0, "iconCrown",
                        CK3InstitutionSystem.L("第一顺位继承", "Primary Heir"), heirTxt + " ▸",
                        CK3DeJureNativeWindow.ColMuted, heirCol,
                        () =>
                        {
                            if (capHeir != null && capHeir.isAlive())
                            {
                                ActionLibrary.openUnitWindow(capHeir);
                            }
                        });
                }
                else
                {
                    CK3DeJureNativeWindow.CreateStatRow(hdr, 0,
                        CK3InstitutionSystem.L("第一顺位继承", "Primary Heir"), heirTxt, heirCol, "iconCrown");
                }
            }

            // Compact Culture / Script / Ethnic Policy Status & Quick-Cycle Row!
            Culture kCult = k.getCulture();
            Language kLang = k.getLanguage();
            string ethLbl = CK3DynastySystem.GetOrAssignEthnicityName(kCult, k);
            string scrLbl = (kLang != null && kLang.isAlive())
                ? (CK3WanguoMetaSystem.GetOrCreateLanguage(kLang)?.ScriptName ?? "古文")
                : "古文";
            int ethPol = CK3WanguoMetaSystem.GetEthnicPolicy(k);
            CK3DeJureNativeWindow.CreateClickableRow(hdr, 1, "iconCulture",
                string.Format("{0} · {1}", ethLbl, scrLbl),
                string.Format("民族策:{0} [切]", CK3WanguoMetaSystem.GetEthnicPolicyLabelZh(ethPol)),
                CK3DeJureNativeWindow.ColCream, new Color(0.56f, 0.84f, 0.88f, 1f),
                () =>
                {
                    string pm;
                    CK3WanguoMetaSystem.SetEthnicPolicy(k, (ethPol + 1) % 3, out pm);
                    if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(pm))
                        TabletopControlUI.Instance.ShowToast(pm);
                    RefreshInjectedPanels(win, k, info, forceRebuild: true);
                });
            CK3MetaWideWindowPatches.RealmLinks(hdr, k);
            string buffSum = CK3WanguoMetaSystem.GetRealmCulturalBuffSummaryZh(k);
            if (!string.IsNullOrEmpty(buffSum))
            {
                CK3DeJureNativeWindow.CreateText(hdr, "◆ 文教实效：" + buffSum, 6, new Color(0.62f, 0.86f, 0.72f, 1f), TextAnchor.MiddleLeft);
            }

            Color mandCol = info.Mandate >= 60 ? CK3DeJureNativeWindow.ColGreen : (info.Mandate >= 30 ? CK3DeJureNativeWindow.ColAmber : CK3DeJureNativeWindow.ColRed);
            CK3DeJureNativeWindow.CreateStatRow(hdr, 0,
                CK3InstitutionSystem.L("天命 / 实控", "Mandate"),
                string.Format("{0}/100  ({1}公{2}王{3}帝{4}霸)", info.Mandate, info.HeldDuchies, info.HeldKingdoms, info.HeldEmpires, info.HeldHegemonies),
                mandCol, "iconAge");
            CK3DeJureNativeWindow.CreateProgressBar(hdr, info.Mandate / 100f, mandCol);

            // Core De Jure Lineage shortcut row
            DeJureTitle coreK = CK3InstitutionSystem.GetDeJureKingdom(info.CoreKingdom);
            if (coreK != null && coreK.Named)
            {
                DeJureTitle coreE = CK3InstitutionSystem.GetDeJureEmpire(coreK.Parent);
                string chain = coreK.Display + (coreE != null && coreE.Named ? (" / " + coreE.Display) : string.Empty);
                CK3DeJureNativeWindow.CreateClickableRow(hdr, 1, "iconKingdomList",
                    CK3InstitutionSystem.L("法理归属", "De Jure"), chain,
                    CK3DeJureNativeWindow.ColMuted, CK3DeJureNativeWindow.ColCream,
                    () => CK3DeJureNativeWindow.Open(CK3InstitutionSystem.TierKingdom, info.CoreKingdom, k));
            }

            // Prominent dedicated Nation Historical Wiki entry directly inside vanilla KingdomWindow!
            CK3DeJureNativeWindow.CreateIconTextButton(hdr, "iconClock",
                CK3InstitutionSystem.L("◆ 查阅本国历史 Wiki 百科（疆域图 / 战史 / 君主 / 国势）", "◆ Nation Historical Wiki"),
                0f, 19f, () =>
                {
                    if (sw != null) sw.clickHide();
                    CK3WanguoModalShell.OpenNationWiki(k.id);
                }, flexibleWidth: true, activeHighlight: true);

            RectTransform topBtns1 = CK3DeJureNativeWindow.CreateHRow(hdr, 2f);
            CK3DeJureNativeWindow.CreateIconTextButton(topBtns1, "iconCity", CK3InstitutionSystem.L("内政", "Aff"), 0f, 18f,
                () => CK3InternalAffairsNativeWindow.Open(k), flexibleWidth: true, activeHighlight: true);
            CK3DeJureNativeWindow.CreateIconTextButton(topBtns1, "iconCrown", CK3InstitutionSystem.L("头衔", "Title"), 0f, 18f,
                () => CK3TitleManagerNativeWindow.Open(k), flexibleWidth: true, activeHighlight: true);
            CK3DeJureNativeWindow.CreateIconTextButton(topBtns1, "iconAlliance", CK3InstitutionSystem.L("外交", "Diplo"), 0f, 18f,
                () => CK3DiplomacyNativeWindow.OpenForKingdomWindow(k), flexibleWidth: true, activeHighlight: true);
            CK3DeJureNativeWindow.CreateIconTextButton(topBtns1, "iconClock", CK3InstitutionSystem.L("Wiki", "Wiki"), 0f, 18f,
                () =>
                {
                    if (sw != null) sw.clickHide();
                    CK3WanguoModalShell.OpenNationWiki(k.id);
                }, flexibleWidth: true, activeHighlight: true);
            CK3DeJureNativeWindow.CreateIconTextButton(topBtns1, "iconClan", CK3InstitutionSystem.L("世家", "House"), 0f, 18f,
                () =>
                {
                    if (sw != null) sw.clickHide();
                    long hid = CK3DynastySystem.FindHouseIdForRealm(k.id);
                    CK3WanguoModalShell.OpenHouseWiki(hid > 0L ? hid : -1L);
                }, flexibleWidth: true, activeHighlight: true);

            RectTransform topBtns2 = CK3DeJureNativeWindow.CreateHRow(hdr, 2f);
            CK3DeJureNativeWindow.CreateIconTextButton(topBtns2, "iconKings", CK3InstitutionSystem.L("体制", "Gov"), 0f, 17f,
                () => CK3GovernanceNativeWindow.Open(k, k.capital), flexibleWidth: true);
            CK3DeJureNativeWindow.CreateIconTextButton(topBtns2, "iconKingdomList", CK3InstitutionSystem.L("大势", "World"), 0f, 17f,
                () => CK3GrandStrategyNativeWindow.Open(k, 0), flexibleWidth: true, activeHighlight: true);
            CK3DeJureNativeWindow.CreateToggleButton(topBtns2, _showTopologyInline ? CK3InstitutionSystem.L("收拓扑", "Hide") : CK3InstitutionSystem.L("拓扑", "Web"),
                _showTopologyInline, 17f, () =>
                {
                    _showTopologyInline = !_showTopologyInline;
                    RefreshInjectedPanels(win, k, info, forceRebuild: true);
                });
            CK3DeJureNativeWindow.CreateButton(topBtns2, CK3InstitutionSystem.L("全图", "Full"), 34f, 17f,
                () => CK3TopologyNativeWindow.Open(k));

            // 《萬國沙盤》5-Layer National Flag Description + Compact DIY Flag Workshop
            RectTransform flagBox = CK3DeJureNativeWindow.CreateNativeBox(root, 4, 2);
            RectTransform flagTop = CK3DeJureNativeWindow.CreateHRow(flagBox, 4f);
            Sprite flagSp = CK3NationalFlagSystem.GetFlagSprite(k);
            if (flagSp != null)
            {
                GameObject fFrame = new GameObject("FlagPreview", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
                fFrame.transform.SetParent(flagTop, false);
                Image fbImg = fFrame.GetComponent<Image>();
                fbImg.sprite = CK3DeJureNativeWindow.WhiteSprite;
                fbImg.color = new Color(0.75f, 0.62f, 0.34f, 0.95f);
                LayoutElement fle = fFrame.GetComponent<LayoutElement>();
                fle.minWidth = 32f; fle.preferredWidth = 32f;
                fle.minHeight = 22f; fle.preferredHeight = 22f;

                GameObject fPic = new GameObject("Pic", typeof(RectTransform), typeof(Image));
                fPic.transform.SetParent(fFrame.transform, false);
                RectTransform fprt = fPic.GetComponent<RectTransform>();
                fprt.anchorMin = Vector2.zero;
                fprt.anchorMax = Vector2.one;
                fprt.offsetMin = new Vector2(1f, 1f);
                fprt.offsetMax = new Vector2(-1f, -1f);
                Image fpImg = fPic.GetComponent<Image>();
                fpImg.sprite = flagSp;
                fpImg.color = Color.white;
            }
            RectTransform flagTxtCol = CK3DeJureNativeWindow.CreateVCol(flagTop, 1f, flexibleWidth: true);
            CK3DeJureNativeWindow.CreateText(flagTxtCol, CK3InstitutionSystem.L("◆ 国旗形制（五层纹章）", "◆ National Flag"), 7, CK3DeJureNativeWindow.ColGold, TextAnchor.MiddleLeft, FontStyle.Bold);
            string flagDesc = CK3NationalFlagSystem.GetFlagDescriptionZh(k);
            CK3DeJureNativeWindow.CreateText(flagTxtCol, string.IsNullOrEmpty(flagDesc) ? "传统邦国旗帜" : flagDesc, 6, CK3DeJureNativeWindow.ColCream, TextAnchor.MiddleLeft);

            RectTransform flagBtns = CK3DeJureNativeWindow.CreateHRow(flagBox, 2f);
            CK3DeJureNativeWindow.CreateButton(flagBtns, CK3InstitutionSystem.L("改分割", "Div"), 0f, 15f, () =>
            {
                string fm;
                CK3NationalFlagSystem.TryCycleFlagDivision(k, out fm);
                if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(fm)) TabletopControlUI.Instance.ShowToast(fm);
                win.reloadBanner();
                RefreshInjectedPanels(win, k, info, forceRebuild: true);
            }, flexibleWidth: true);
            CK3DeJureNativeWindow.CreateButton(flagBtns, CK3InstitutionSystem.L("换纹章", "Emb"), 0f, 15f, () =>
            {
                string fm;
                CK3NationalFlagSystem.TryCycleFlagEmblem(k, out fm);
                if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(fm)) TabletopControlUI.Instance.ShowToast(fm);
                win.reloadBanner();
                RefreshInjectedPanels(win, k, info, forceRebuild: true);
            }, flexibleWidth: true);
            CK3DeJureNativeWindow.CreateButton(flagBtns, CK3InstitutionSystem.L("随机", "Rnd"), 0f, 15f, () =>
            {
                string fm;
                CK3NationalFlagSystem.TryRandomizeFlag(k, out fm);
                if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(fm)) TabletopControlUI.Instance.ShowToast(fm);
                win.reloadBanner();
                RefreshInjectedPanels(win, k, info, forceRebuild: true);
            }, flexibleWidth: true);
            CK3DeJureNativeWindow.CreateButton(flagBtns, CK3InstitutionSystem.L("复原", "Reset"), 0f, 15f, () =>
            {
                string fm;
                CK3NationalFlagSystem.TryResetFlagToDefault(k, out fm);
                if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(fm)) TabletopControlUI.Instance.ShowToast(fm);
                win.reloadBanner();
                RefreshInjectedPanels(win, k, info, forceRebuild: true);
            }, flexibleWidth: true);

            if (CK3UprisingEventSystem.PendingEvent != null && CK3UprisingEventSystem.PendingEvent.KingdomId == k.id)
            {
                CK3DeJureNativeWindow.CreateToggleButton(hdr,
                    string.Format("◆ 处理起义事件：{0}", CK3UprisingEventSystem.PendingEvent.KindTag),
                    true, 18f, () => CK3UprisingEventSystem.OpenEventWindow());
            }

            // Over-Domain Release <-> Under-Cap Reclaim right inside KingdomWindow!
            int domLimit = k.getMaxCities();
            int curCities = k.countCities();
            List<Kingdom> curVassals = CK3TributarySystem.GetVassals(k);
            if (curCities > domLimit)
            {
                CK3DeJureNativeWindow.CreateToggleButton(hdr,
                    string.Format(CK3InstitutionSystem.L("分封超额直辖 ({0}/{1} → 放封臣)", "Release Excess ({0}/{1})"), curCities, domLimit),
                    true, 18f, () =>
                    {
                        string msg;
                        CK3TributarySystem.ReleaseExcessDomainAsVassals(k, 32, out msg);
                        if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(msg))
                            TabletopControlUI.Instance.ShowToast(msg);
                        RefreshInjectedPanels(win, k, info, forceRebuild: true);
                    });
            }
            else if (curCities < domLimit && curVassals.Count > 0)
            {
                CK3DeJureNativeWindow.CreateToggleButton(hdr,
                    string.Format(CK3InstitutionSystem.L("收回封臣领地 ({0}/{1} · 空余{2}城)", "Reclaim Vassal ({0}/{1})"), curCities, domLimit, domLimit - curCities),
                    true, 18f, () =>
                    {
                        string msg;
                        CK3TributarySystem.TryReclaimVassalLand(k, null, out msg);
                        if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(msg))
                            TabletopControlUI.Instance.ShowToast(msg);
                        RefreshInjectedPanels(win, k, info, forceRebuild: true);
                    });
            }

            // =================================================================
            // Section 2: Sovereign Liege & Direct Vassals Banner Grid
            // =================================================================
            Kingdom liege = CK3TributarySystem.GetHegemon(k);
            List<Kingdom> vassals = CK3TributarySystem.GetVassals(k);

            CK3DeJureNativeWindow.CreateFlankedSectionTitle(root,
                liege != null
                    ? CK3InstitutionSystem.L("效忠宗主与封臣", "Liege & Vassals")
                    : string.Format("{0} ({1})", CK3InstitutionSystem.L("旗下封臣", "Direct Vassals"), vassals.Count),
                "iconCrown");

            RectTransform vBox = CK3DeJureNativeWindow.CreateNativeBox(root, 4, 3);
            if (liege != null)
            {
                string kindLbl = CK3TributarySystem.GetVassalKindLabel(k);
                bool reb = CK3TributarySystem.IsRebellingAgainstLiege(k);
                RectTransform lRow = CK3DeJureNativeWindow.CreateHRow(vBox, 3f);
                CreateClickableBannerChip(lRow, liege, reb ? "交战中" : (kindLbl + "宗主"), 0.56f, () => JumpToKingdom(win, liege));
                CK3DeJureNativeWindow.CreateButton(lRow, CK3InstitutionSystem.L("扮演", "Play"), 32f, 16f, () =>
                {
                    CK3LordPlaySystem.AssumeControlOfKingdom(k);
                });
                if (!reb)
                {
                    CK3DeJureNativeWindow.CreateButton(lRow, CK3InstitutionSystem.L("独立战", "Revolt"), 38f, 16f, () =>
                    {
                        string m;
                        CK3TributarySystem.TryStartVassalWar(k, CK3TributarySystem.FeudalWarIndependence, true, out m);
                        if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(m)) TabletopControlUI.Instance.ShowToast(m);
                        RefreshInjectedPanels(win, k, info, forceRebuild: true);
                    });
                }
            }

            if (vassals.Count > 0)
            {
                // Clean 4-per-row wrapped grid of authentic clickable KingdomBanners (zero overlapping!)
                const int perRow = 4;
                int maxShow = Math.Min(vassals.Count, 12);
                for (int i = 0; i < maxShow; i += perRow)
                {
                    RectTransform gRow = CK3DeJureNativeWindow.CreateHRow(vBox, 3f);
                    for (int j = 0; j < perRow && i + j < maxShow; j++)
                    {
                        Kingdom vk = vassals[i + j];
                        bool vReb = CK3TributarySystem.IsRebellingAgainstLiege(vk);
                        string vSub = vReb ? "叛乱!" : (CK3TributarySystem.HasCouncilSeat(vk) ? "议席" : CK3TributarySystem.GetVassalKindLabel(vk));
                        CreateClickableBannerChip(gRow, vk, vSub, 0.52f, () => JumpToKingdom(win, vk));
                    }
                }
                if (vassals.Count > maxShow)
                {
                    CK3DeJureNativeWindow.CreateText(vBox,
                        string.Format(CK3InstitutionSystem.L("… 另有 {0} 个封臣（点「全图拓扑」查看全部）", "... +{0} more vassals"), vassals.Count - maxShow),
                        6, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleCenter);
                }

                // Direct map expansion controls (NO Ctrl needed!)
                RectTransform expRow = CK3DeJureNativeWindow.CreateHRow(vBox, 3f);
                bool isVExp = CK3TributarySystem.ExpandedRealmIds.Contains(k.id);
                bool isDExp = CK3TributarySystem.ExpandedCityKingdomIds.Contains(k.id);
                CK3DeJureNativeWindow.CreateToggleButton(expRow,
                    isVExp ? CK3InstitutionSystem.L("收起地图封臣", "Fold Vassals") : CK3InstitutionSystem.L("展开地图封臣", "Expand Vassals"),
                    isVExp, 15f, () =>
                    {
                        if (isVExp) CK3TributarySystem.ExpandedRealmIds.Remove(k.id);
                        else CK3TributarySystem.ExpandedRealmIds.Add(k.id);
                        CK3InstitutionSystem.NotifyExternalStateChanged();
                        RefreshInjectedPanels(win, k, info, forceRebuild: true);
                    });
                CK3DeJureNativeWindow.CreateToggleButton(expRow,
                    isDExp ? CK3InstitutionSystem.L("收起直辖", "Fold Domain") : CK3InstitutionSystem.L("直辖领地", "Domain"),
                    isDExp, 15f, () =>
                    {
                        if (isDExp) CK3TributarySystem.ExpandedCityKingdomIds.Remove(k.id);
                        else CK3TributarySystem.ExpandedCityKingdomIds.Add(k.id);
                        CK3InstitutionSystem.NotifyExternalStateChanged();
                        RefreshInjectedPanels(win, k, info, forceRebuild: true);
                    });
            }
            else if (liege == null)
            {
                CK3DeJureNativeWindow.CreateText(vBox,
                    CK3InstitutionSystem.L("暂无旗下封臣（超额直辖自动分封，或前往体制面板劝降邻国）", "No vassals yet."),
                    6, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleCenter);
            }

            // =================================================================
            // Section 3: Live Interactive Relationship Topology Graph
            // =================================================================
            if (_showTopologyInline)
            {
                CK3DeJureNativeWindow.CreateFlankedSectionTitle(root, CK3InstitutionSystem.L("关系拓扑", "Topology"), "iconAlliance");
                RectTransform tBox = CK3DeJureNativeWindow.CreateNativeBox(root, 4, 3);
                CK3TopologyNativeWindow.BuildTopologyCanvas(tBox, k, width: targetW - 14f, height: 158f, maxPerBucket: 6,
                    onNodeClick: (clicked) => JumpToKingdom(win, clicked));
                CK3TopologyNativeWindow.BuildLegend(tBox);
            }

            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(content);
        }

        private static void EnsureHelperFontInitialized(KingdomWindow win)
        {
            // Ensure CK3DeJureNativeWindow has font, native 9-slice sprites & white sprite loaded even if user opened KingdomWindow first!
            var fontField = AccessTools.Field(typeof(CK3DeJureNativeWindow), "_nativeFont");
            if (fontField != null && fontField.GetValue(null) == null)
            {
                Text anyText = win.GetComponentInChildren<Text>(true);
                Font f = anyText != null ? anyText.font : Resources.GetBuiltinResource<Font>("Arial.ttf");
                fontField.SetValue(null, f);
            }
            CK3DeJureNativeWindow.ExtractNativeAssetsFromKingdomPrefab(win.GetComponent<ScrollWindow>());
            var ensureWhite = AccessTools.Method(typeof(CK3DeJureNativeWindow), "EnsureWhiteSprite");
            if (ensureWhite != null) ensureWhite.Invoke(null, null);
        }

        private static void CreateClickableBannerChip(Transform parent, Kingdom vk, string tag, float scale, Action onClick)
        {
            GameObject chip = new GameObject("VassalChip_" + vk.id, typeof(RectTransform), typeof(Image), typeof(Button), typeof(VerticalLayoutGroup), typeof(LayoutElement));
            chip.transform.SetParent(parent, false);
            Image bg = chip.GetComponent<Image>();
            bg.color = new Color(0.14f, 0.15f, 0.13f, 0.94f);
            LayoutElement le = chip.GetComponent<LayoutElement>();
            le.flexibleWidth = 1f;
            le.minHeight = 32f;

            VerticalLayoutGroup vlg = chip.GetComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(2, 2, 2, 2);
            vlg.spacing = 1f;
            vlg.childAlignment = TextAnchor.MiddleCenter;
            vlg.childControlWidth = false;
            vlg.childControlHeight = false;

            Button btn = chip.GetComponent<Button>();
            btn.targetGraphic = bg;
            ColorBlock cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.28f, 1.24f, 1.08f, 1f);
            btn.colors = cb;
            btn.onClick.AddListener(() => { if (onClick != null) onClick(); });

            if (_bannerPrefab != null)
            {
                try
                {
                    GameObject bSlot = new GameObject("BSlot", typeof(RectTransform));
                    bSlot.transform.SetParent(chip.transform, false);
                    bSlot.GetComponent<RectTransform>().sizeDelta = new Vector2(18f, 18f);
                    KingdomBanner b = UnityEngine.Object.Instantiate(_bannerPrefab, bSlot.transform, false);
                    RectTransform brt = b.GetComponent<RectTransform>();
                    brt.anchorMin = new Vector2(0.5f, 0.5f);
                    brt.anchorMax = new Vector2(0.5f, 0.5f);
                    brt.anchoredPosition = Vector2.zero;
                    brt.localScale = Vector3.one * scale;
                    b.load(vk);
                    Graphic[] gs = b.GetComponentsInChildren<Graphic>(true);
                    for (int g = 0; g < gs.Length; g++) gs[g].raycastTarget = false;
                }
                catch { }
            }

            string nm = vk.name.Length > 5 ? vk.name.Substring(0, 5) : vk.name;
            Text lbl = CK3DeJureNativeWindow.CreateText(chip.transform, nm + "·" + tag, 5, CK3DeJureNativeWindow.ColCream, TextAnchor.MiddleCenter);
            lbl.raycastTarget = false;
            lbl.horizontalOverflow = HorizontalWrapMode.Overflow;
            lbl.resizeTextForBestFit = true;
            lbl.resizeTextMinSize = 4;
            lbl.resizeTextMaxSize = 6;
            lbl.GetComponent<RectTransform>().sizeDelta = new Vector2(46f, 9f);
        }

        private static void JumpToKingdom(KingdomWindow win, Kingdom target)
        {
            if (target == null || !target.isAlive()) return;
            SelectedMetas.selected_kingdom = target;
            SelectedObjects.setNanoObject(target);
            if (win != null)
            {
                win.startShowingWindow();
                win.updateStats();
                ScrollWindow sw = win.GetComponent<ScrollWindow>();
                if (sw != null) sw.resetScroll();
            }
        }
    }
}
