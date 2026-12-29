using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Meta = CK3TabletopMod.CK3WanguoMetaSystem;
using Folio = CK3TabletopMod.CK3FolioUI;

namespace CK3TabletopMod
{
    /// <summary>
    /// Native WorldBox Stone-Framed Wide-Window Redesign for the 4 Meta Windows:
    ///   1. ClanWindow     -> 《萬國沙盤》世家宽窗（双栏概览 + 可视化代际族谱[活彩点击直跳本人/亡者黑白带殁] + 族内大事记）
    ///   2. CultureWindow  -> 《萬國沙盤》文化宽窗（文明圈/1:1民族/官方文字 + 文化特质/同化识字 + 国家聚落 + 编年史）
    ///   3. ReligionWindow -> 《萬國沙盤》宗教宽窗（宗派大类/圣城/领袖小人框 + 双列7教义&amp;7教规[可一键改革] + 信奉国 + 编年史）
    ///   4. LanguageWindow -> 《萬國沙盤》语言宽窗（语系/文字体系与文字改革/通用语排名 + 同文亲属互懂 + 使用国 + 演化史）
    /// Preserves authentic WorldBox ScrollWindow stone borders, Main Banner, NameInput, MottoInput, and all secondary tabs!
    /// </summary>
    public static partial class CK3MetaWideWindowPatches
    {
        private const string MetaRootName = "ck3_wanguo_meta_root";
        private const float DefaultDeltaW = 160f;
        private const float MetaRootWidth = 366f;
        private const int MaxEventsShown = 24;

        private static readonly HashSet<int> WidenedWindowIds = new HashSet<int>();
        private static readonly HashSet<int> WiredTabWindowIds = new HashSet<int>();
        private static readonly HashSet<long> ExpandedClanEventsIds = new HashSet<long>();

        private static readonly string[] RedundantOverviewNames =
        {
            "content_stats",
            "content_chief",
            "content_members",
            "content_more_icons",
            "content_meta_needs",
            "content_kingdoms_list",
            "content_cities_list",
            "kingdoms_no_items",
            "cities_no_items",
            "content_interesting_people",
            "content_representation_kingdoms",
            "content_representation_cultures",
            "content_representation_religions",
            "content_representation_languages",
            "content_origin_family"
        };

        private static readonly Color ColPortraitAliveBorder = new Color(0.83f, 0.70f, 0.42f, 1.0f);
        private static readonly Color ColPortraitAliveBg = new Color(0.085f, 0.138f, 0.148f, 0.98f);
        private static readonly Color ColPortraitDeadBorder = new Color(0.35f, 0.38f, 0.40f, 0.96f);
        private static readonly Color ColPortraitDeadBg = new Color(0.09f, 0.10f, 0.11f, 0.98f);
        private static readonly Color ColDeadBadgeBg = new Color(0.55f, 0.21f, 0.17f, 0.96f);
        private static readonly Color ColFlagBorder = new Color(0.69f, 0.58f, 0.34f, 0.95f);
        private static readonly Color ColCyan = new Color(0.56f, 0.84f, 0.88f, 1.0f);
        private static readonly Color ColDeadName = new Color(0.66f, 0.68f, 0.70f, 1.0f);

        // =====================================================================
        // Harmony Patches on the 4 Native Meta Windows
        // =====================================================================

        [HarmonyPatch(typeof(ClanWindow), "showTopPartInformation")]
        public static class Patch_ClanWindow_ShowTopPartInformation
        {
            public static void Postfix(ClanWindow __instance)
            {
                if (__instance == null) return;
                ScrollWindow sw = __instance.GetComponent<ScrollWindow>();
                if (sw == null) return;
                if (!TabletopConfig.Enabled)
                {
                    ToggleMetaRoot(sw, false);
                    return;
                }
                try
                {
                    Clan clan = SelectedMetas.selected_clan;
                    if (clan == null || !clan.isAlive() || clan.isRekt())
                    {
                        ToggleMetaRoot(sw, false);
                        return;
                    }
                    RenderClanWideWindow(__instance, sw, clan, preserveScroll: false);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[CK3TabletopMod] ClanWindow wide patch warning: " + ex.Message);
                }
            }
        }

        [HarmonyPatch(typeof(CultureWindow), "showTopPartInformation")]
        public static class Patch_CultureWindow_ShowTopPartInformation
        {
            public static void Postfix(CultureWindow __instance)
            {
                if (__instance == null) return;
                ScrollWindow sw = __instance.GetComponent<ScrollWindow>();
                if (sw == null) return;
                if (!TabletopConfig.Enabled)
                {
                    ToggleMetaRoot(sw, false);
                    return;
                }
                try
                {
                    Culture culture = SelectedMetas.selected_culture;
                    if (culture == null || !culture.isAlive() || culture.isRekt())
                    {
                        ToggleMetaRoot(sw, false);
                        return;
                    }
                    RenderCultureWideWindow(__instance, sw, culture, preserveScroll: false);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[CK3TabletopMod] CultureWindow wide patch warning: " + ex.Message);
                }
            }
        }

        [HarmonyPatch(typeof(ReligionWindow), "showTopPartInformation")]
        public static class Patch_ReligionWindow_ShowTopPartInformation
        {
            public static void Postfix(ReligionWindow __instance)
            {
                if (__instance == null) return;
                ScrollWindow sw = __instance.GetComponent<ScrollWindow>();
                if (sw == null) return;
                if (!TabletopConfig.Enabled)
                {
                    ToggleMetaRoot(sw, false);
                    return;
                }
                try
                {
                    Religion religion = SelectedMetas.selected_religion;
                    if (religion == null || !religion.isAlive() || religion.isRekt())
                    {
                        ToggleMetaRoot(sw, false);
                        return;
                    }
                    RenderReligionWideWindow(__instance, sw, religion, preserveScroll: false);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[CK3TabletopMod] ReligionWindow wide patch warning: " + ex.Message);
                }
            }
        }

        [HarmonyPatch(typeof(LanguageWindow), "showTopPartInformation")]
        public static class Patch_LanguageWindow_ShowTopPartInformation
        {
            public static void Postfix(LanguageWindow __instance)
            {
                if (__instance == null) return;
                ScrollWindow sw = __instance.GetComponent<ScrollWindow>();
                if (sw == null) return;
                if (!TabletopConfig.Enabled)
                {
                    ToggleMetaRoot(sw, false);
                    return;
                }
                try
                {
                    Language language = SelectedMetas.selected_language;
                    if (language == null || !language.isAlive() || language.isRekt())
                    {
                        ToggleMetaRoot(sw, false);
                        return;
                    }
                    RenderLanguageWideWindow(__instance, sw, language, preserveScroll: false);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[CK3TabletopMod] LanguageWindow wide patch warning: " + ex.Message);
                }
            }
        }

        [HarmonyPatch(typeof(FamilyWindow), "showTopPartInformation")]
        public static class Patch_FamilyWindow_ShowTopPartInformation
        {
            public static void Postfix(FamilyWindow __instance)
            {
                if (__instance == null) return;
                ScrollWindow sw = __instance.GetComponent<ScrollWindow>();
                if (sw == null) return;
                if (!TabletopConfig.Enabled)
                {
                    ToggleMetaRoot(sw, false);
                    return;
                }
                try
                {
                    Family family = SelectedMetas.selected_family;
                    if (family == null || !family.isAlive() || family.isRekt())
                    {
                        ToggleMetaRoot(sw, false);
                        return;
                    }
                    RenderFamilyWideWindow(__instance, sw, family, preserveScroll: false);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[CK3TabletopMod] FamilyWindow wide patch warning: " + ex.Message);
                }
            }
        }

        // =====================================================================
        // Idempotent Stone-Frame Widening + Tab Registration
        // =====================================================================

        public static void WidenMetaScrollWindow(ScrollWindow sw, float deltaW = DefaultDeltaW)
        {
            if (sw == null) return;
            int id = sw.GetInstanceID();
            if (WidenedWindowIds.Contains(id)) return;
            WidenedWindowIds.Add(id);

            // 1. Root RectTransform (222 -> 382; Tabs Right anchored (1,1) follows automatically)
            RectTransform rootRt = sw.GetComponent<RectTransform>();
            if (rootRt != null)
            {
                rootRt.sizeDelta = new Vector2(rootRt.sizeDelta.x + deltaW, rootRt.sizeDelta.y);
            }

            // 2. Background 9-slice stone frame (240 -> 400; left Tabs anchored (0,1) follow automatically)
            Transform bgT = sw.transform.Find("Background");
            if (bgT == null && sw.transform.childCount > 0) bgT = sw.transform.GetChild(0);
            RectTransform bgRt = bgT != null ? bgT.GetComponent<RectTransform>() : null;
            if (bgRt != null)
            {
                bgRt.sizeDelta = new Vector2(bgRt.sizeDelta.x + deltaW, bgRt.sizeDelta.y);

                // Title & NameInputElement under Background (+deltaW * 0.65 so Chinese titles never clip)
                RectTransform titleRt = null;
                Transform titleT = bgT.Find("Title");
                if (titleT != null)
                {
                    titleRt = titleT.GetComponent<RectTransform>();
                    if (titleRt != null)
                        titleRt.sizeDelta = new Vector2(titleRt.sizeDelta.x + deltaW * 0.65f, titleRt.sizeDelta.y);
                }
                if (sw.titleText != null && sw.titleText.rectTransform != null && sw.titleText.rectTransform != titleRt)
                {
                    RectTransform ttRt = sw.titleText.rectTransform;
                    ttRt.sizeDelta = new Vector2(ttRt.sizeDelta.x + deltaW * 0.65f, ttRt.sizeDelta.y);
                }

                Transform nameInT = bgT.Find("NameInputElement") ?? sw.transform.FindRecursive("NameInputElement");
                if (nameInT != null)
                {
                    RectTransform niRt = nameInT.GetComponent<RectTransform>();
                    if (niRt != null)
                        niRt.sizeDelta = new Vector2(niRt.sizeDelta.x + deltaW * 0.65f, niRt.sizeDelta.y);
                }

                // Scrollgradient under Background (handle rotated 90 deg vs unrotated)
                Transform sgT = bgT.Find("Scrollgradient") ?? sw.transform.FindRecursive("Scrollgradient");
                if (sgT != null)
                {
                    RectTransform sgRt = sgT.GetComponent<RectTransform>();
                    if (sgRt != null)
                    {
                        float rotMod = Mathf.Abs(sgRt.localEulerAngles.z % 180f);
                        if (rotMod > 45f && rotMod < 135f)
                        {
                            sgRt.sizeDelta = new Vector2(sgRt.sizeDelta.x, sgRt.sizeDelta.y + deltaW);
                            sgRt.anchoredPosition = new Vector2(sgRt.anchoredPosition.x + deltaW * 0.5f, sgRt.anchoredPosition.y);
                        }
                        else
                        {
                            sgRt.sizeDelta = new Vector2(sgRt.sizeDelta.x + deltaW, sgRt.sizeDelta.y);
                        }
                    }
                }
            }

            // 3. Scroll View (232 -> 392; Viewport & Content stretch automatically)
            RectTransform scrollRt = sw.transform_scrollRect;
            if (scrollRt != null)
            {
                scrollRt.sizeDelta = new Vector2(scrollRt.sizeDelta.x + deltaW, scrollRt.sizeDelta.y);

                Transform sbMask = scrollRt.Find("Scrollbar Vertical Mask");
                if (sbMask != null)
                {
                    RectTransform sbRt = sbMask.GetComponent<RectTransform>();
                    if (sbRt != null)
                        sbRt.anchoredPosition = new Vector2(sbRt.anchoredPosition.x + deltaW * 0.5f, sbRt.anchoredPosition.y);
                }

                Transform vpT = sw.transform_viewport != null ? (Transform)sw.transform_viewport : scrollRt.Find("Viewport");
                if (vpT != null)
                {
                    Transform hdrT = vpT.Find("Header");
                    if (hdrT != null)
                    {
                        RectTransform hdrRt = hdrT.GetComponent<RectTransform>();
                        if (hdrRt != null)
                            hdrRt.sizeDelta = new Vector2(hdrRt.sizeDelta.x + deltaW, hdrRt.sizeDelta.y);
                    }
                }
            }

            // 4. Corner chrome under root (center-anchored -> shift half-delta outwards)
            Transform closeT = sw.transform.Find("CloseBackground");
            if (closeT != null)
            {
                RectTransform cRt = closeT.GetComponent<RectTransform>();
                if (cRt != null)
                    cRt.anchoredPosition = new Vector2(cRt.anchoredPosition.x + deltaW * 0.5f, cRt.anchoredPosition.y);
            }

            Transform backT = sw.transform.Find("BackButtonContainer");
            if (backT != null)
            {
                RectTransform bRt = backT.GetComponent<RectTransform>();
                if (bRt != null)
                    bRt.anchoredPosition = new Vector2(bRt.anchoredPosition.x - deltaW * 0.5f, bRt.anchoredPosition.y);
            }
        }

        private static RectTransform PrepareMetaRoot(ScrollWindow sw)
        {
            if (sw == null || sw.transform_content == null) return null;
            CK3DeJureNativeWindow.EnsureSharedNativeAssets(sw);
            WidenMetaScrollWindow(sw, DefaultDeltaW);

            RectTransform content = sw.transform_content;
            Transform existing = content.Find(MetaRootName);
            RectTransform root;
            if (existing == null)
            {
                GameObject go = new GameObject(MetaRootName, typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter), typeof(LayoutElement));
                go.transform.SetParent(content, false);
                root = go.GetComponent<RectTransform>();
                root.sizeDelta = new Vector2(MetaRootWidth, 120f);

                LayoutElement le = go.GetComponent<LayoutElement>();
                le.minWidth = MetaRootWidth;
                le.preferredWidth = MetaRootWidth;

                VerticalLayoutGroup vlg = go.GetComponent<VerticalLayoutGroup>();
                vlg.padding = new RectOffset(2, 2, 10, 10);
                vlg.spacing = 4f;
                vlg.childAlignment = TextAnchor.UpperCenter;
                vlg.childControlWidth = true;
                vlg.childControlHeight = true;
                vlg.childForceExpandWidth = true;
                vlg.childForceExpandHeight = false;

                ContentSizeFitter csf = go.GetComponent<ContentSizeFitter>();
                csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
                csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

                // Insert right below motto / traits / TopPart so Wanguo dashboard appears on Screen 1 immediately!
                Transform anchor = content.Find("content_motto")
                                ?? content.Find("content_traits")
                                ?? content.Find("TopPart");
                if (anchor != null)
                {
                    go.transform.SetSiblingIndex(anchor.GetSiblingIndex() + 1);
                }
            }
            else
            {
                root = existing.GetComponent<RectTransform>();
                LayoutElement le = root.GetComponent<LayoutElement>() ?? root.gameObject.AddComponent<LayoutElement>();
                le.minWidth = MetaRootWidth;
                le.preferredWidth = MetaRootWidth;
                VerticalLayoutGroup vlg = root.GetComponent<VerticalLayoutGroup>();
                if (vlg != null) vlg.padding = new RectOffset(2, 2, 10, 10);
            }

            // Guard against vanilla content_traits overlapping the top 6px of our first two-column card
            Transform traitsBar = content.Find("content_traits");
            if (traitsBar != null && traitsBar.gameObject.activeSelf)
            {
                LayoutElement tle = traitsBar.GetComponent<LayoutElement>() ?? traitsBar.gameObject.AddComponent<LayoutElement>();
                if (tle.minHeight < 38f) tle.minHeight = 38f;
            }

            // Wire once into tab_default and hide redundant sparse vanilla overview blocks on tab_default only
            int winId = sw.GetInstanceID();
            if (sw.tabs != null)
            {
                sw.tabs.init();
            }
            if (sw.tabs != null && sw.tabs.tab_default != null)
            {
                WindowMetaTab defTab = sw.tabs.tab_default;
                if (!defTab.tab_elements.Contains(root))
                {
                    sw.tabs.addTabContent(defTab, root);
                }
                if (!WiredTabWindowIds.Contains(winId))
                {
                    WiredTabWindowIds.Add(winId);
                    for (int i = 0; i < RedundantOverviewNames.Length; i++)
                    {
                        Transform red = content.Find(RedundantOverviewNames[i]);
                        if (red != null)
                        {
                            defTab.tab_elements.Remove(red);
                            red.gameObject.SetActive(false);
                        }
                    }
                }
                WindowMetaTab activeTab = sw.tabs.getActiveTab();
                bool isDefaultActive = activeTab == null || activeTab == defTab;
                root.gameObject.SetActive(isDefaultActive);
                if (isDefaultActive)
                {
                    for (int i = 0; i < RedundantOverviewNames.Length; i++)
                    {
                        Transform red = content.Find(RedundantOverviewNames[i]);
                        if (red != null && red.gameObject.activeSelf) red.gameObject.SetActive(false);
                    }
                }
            }
            else
            {
                root.gameObject.SetActive(true);
            }

            CK3DeJureNativeWindow.ClearChildrenImmediate(root);
            return root;
        }

        private static void ToggleMetaRoot(ScrollWindow sw, bool active)
        {
            if (sw == null || sw.transform_content == null) return;
            Transform t = sw.transform_content.Find(MetaRootName);
            if (t != null && t.gameObject.activeSelf != active)
                t.gameObject.SetActive(active);
        }

        private static void FinalizeMetaLayout(ScrollWindow sw, RectTransform root, bool preserveScroll, float savedScrollPos)
        {
            if (root == null) return;
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(root);
            if (sw != null && sw.transform_content != null)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(sw.transform_content);
            }
            if (preserveScroll && sw != null && sw.scrollRect != null)
            {
                sw.scrollRect.StopMovement();
                sw.scrollRect.verticalNormalizedPosition = Mathf.Clamp01(savedScrollPos);
            }
        }

        // =====================================================================
        // 1. ClanWindow -> 《萬國沙盤》家族宽窗（双栏概览 + 2D 世系树图 + 族内大事记）
        // =====================================================================

        private static void RenderClanWideWindow(ClanWindow win, ScrollWindow sw, Clan clan, bool preserveScroll)
        {
            float savedScroll = (sw != null && sw.scrollRect != null) ? sw.scrollRect.verticalNormalizedPosition : 1f;
            RectTransform root = PrepareMetaRoot(sw);
            if (root == null) return;

            CK3DynastySystem.EnsureLoaded();
            DynastyHouseRecord house = CK3DynastySystem.GetHouse(clan.id);
            if (house == null)
            {
                CK3DynastySystem.OnWorldReadySync();
                house = CK3DynastySystem.GetHouse(clan.id);
            }

            Culture clanCult = clan.getClanCulture();
            Kingdom leadRealm = ResolveClanCurrentKingdom(clan, house);
            int style = house != null ? house.NamingStyle : CK3DynastySystem.GetOrAssignCultureNamingStyle(clanCult, leadRealm);
            string circleName = CK3DynastySystem.GetCultureCircleName(style);
            int renown = house != null ? house.Renown : clan.getRenown();
            bool isRoyal = (house != null && house.IsRoyal) || (leadRealm != null && leadRealm.hasKing() && leadRealm.king.clan == clan);
            string tierZh = CK3DynastySystem.GetRenownTierZh(renown, isRoyal);
            int curYear = Date.getCurrentYear();
            int foundedYear = house != null && house.FoundedYear > 0 ? house.FoundedYear : Math.Max(1, curYear - clan.getAge());

            // Collect unified member records (historical archive + live clan units)
            List<DynastyMemberRecord> allMembers = CollectUnifiedClanMembers(clan, house);
            int aliveCount = 0;
            int deadCount = 0;
            for (int i = 0; i < allMembers.Count; i++)
            {
                DynastyMemberRecord m = allMembers[i];
                Actor live = CK3DynastySystem.TryFindLiveActor(m.ActorId);
                if (live != null) aliveCount++;
                else deadCount++;
            }

            // Pick House Head / Lead Actor
            Actor headLive = clan.getChief();
            if (headLive != null && (headLive.isRekt() || !headLive.isAlive())) headLive = null;
            if (headLive == null && house != null && house.HeadActorId > 0L)
                headLive = CK3DynastySystem.TryFindLiveActor(house.HeadActorId);
            DynastyMemberRecord headRec = headLive != null
                ? (CK3DynastySystem.GetMemberRecord(headLive.id) ?? CK3DynastySystem.BuildTransientSnapshotFromLiveActor(headLive))
                : (house != null && house.HeadActorId > 0L ? CK3DynastySystem.GetMemberRecord(house.HeadActorId)
                  : (allMembers.Count > 0 ? allMembers[0] : null));

            // -----------------------------------------------------------------
            // Compact Single-Card Clan Header (streamlined: zero redundant stats!)
            // -----------------------------------------------------------------
            RectTransform topCard = CK3DeJureNativeWindow.CreateNativeBox(root, 5, 3);
            RectTransform topRow = CK3DeJureNativeWindow.CreateHRow(topCard, 6f);
            CreateNativeActorPortraitBox(topRow, headLive, headRec, headRec != null ? headRec.ActorId : -1L, 36f);

            RectTransform infoCol = CK3DeJureNativeWindow.CreateVCol(topRow, 1f, flexibleWidth: true);
            string headLabel = headLive != null ? headLive.getName() : (headRec != null && !string.IsNullOrEmpty(headRec.Name) ? headRec.Name : "无在世家主");
            CK3DeJureNativeWindow.CreateText(infoCol,
                string.Format("{0}  <color=#D3B26A>[{1}]</color>  <color=#8FD6E0>{2}</color>", clan.name, tierZh, circleName),
                8, CK3DeJureNativeWindow.ColGold, TextAnchor.MiddleLeft, FontStyle.Bold);
            CK3DeJureNativeWindow.CreateText(infoCol,
                string.Format("家主：{0}{1} · 存 {2} / 祖 {3} · 声望 {4}",
                    headLabel, headLive != null ? "" : "[殁]", aliveCount, deadCount, renown),
                7, CK3DeJureNativeWindow.ColCream, TextAnchor.MiddleLeft);

            // Right compact action column: Governing Realm chip + Wiki button
            RectTransform actCol = CK3DeJureNativeWindow.CreateVCol(topRow, 2f, flexibleWidth: false);
            long wikiHouseId = clan.id;
            CK3DeJureNativeWindow.CreateIconTextButton(actCol, "iconClock", "世家百科", 64f, 16f, () =>
            {
                if (sw != null) sw.clickHide();
                CK3WanguoModalShell.OpenHouseWiki(wikiHouseId);
            }, flexibleWidth: false, activeHighlight: true);
            if (leadRealm != null && leadRealm.isAlive())
            {
                Kingdom capRealm = leadRealm;
                CK3DeJureNativeWindow.CreateButton(actCol, capRealm.name, 64f, 15f, () => JumpToKingdom(capRealm));
            }

            // Optional 1-line compact chips ONLY when meaningful (Royal Heir / Historical Realms / Marriages)
            if (isRoyal && leadRealm != null && leadRealm.isAlive())
            {
                SuccessionPreviewResult sprev = CK3SuccessionPatches.ComputeSuccessionPreview(leadRealm, 2);
                if (sprev != null && sprev.Candidates.Count > 0)
                {
                    HeirCandidateInfo first = sprev.Candidates[0];
                    if (first != null && first.Actor != null && first.Actor.isAlive())
                    {
                        Actor capHeir = first.Actor;
                        string partTag = sprev.WillPartition ? string.Format(" · 裂{0}城", sprev.PartitionCityCount) : "";
                        CK3DeJureNativeWindow.CreateClickableRow(topCard, 0, "iconKings",
                            string.Format("王位继承 ({0})", sprev.LawNameZh),
                            string.Format("{0}{1} ▸", first.Name, partTag),
                            CK3DeJureNativeWindow.ColMuted,
                            sprev.WillPartition ? CK3DeJureNativeWindow.ColAmber : CK3DeJureNativeWindow.ColGold,
                            () => JumpToLiveActor(capHeir));
                    }
                }
            }

            List<DynastyRealmTenure> tenures = house != null ? house.RuledRealms : null;
            List<DynastyMarriageRecord> marriages = house != null ? house.Marriages : null;
            bool hasMultiRealms = tenures != null && tenures.Count > 1;
            bool hasMarriages = marriages != null && marriages.Count > 0;
            if (hasMultiRealms || hasMarriages)
            {
                RectTransform relRow = CK3DeJureNativeWindow.CreateHRow(topCard, 4f);
                if (hasMultiRealms)
                {
                    System.Text.StringBuilder rsb = new System.Text.StringBuilder("历治：");
                    int rAdded = 0;
                    for (int i = tenures.Count - 1; i >= 0 && rAdded < 3; i--)
                    {
                        if (tenures[i] == null || string.IsNullOrEmpty(tenures[i].RealmName)) continue;
                        if (rAdded++ > 0) rsb.Append(" · ");
                        rsb.Append(tenures[i].RealmName);
                    }
                    CK3DeJureNativeWindow.CreateText(relRow, rsb.ToString(), 6, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleLeft);
                }
                if (hasMarriages)
                {
                    DynastyMarriageRecord latestM = marriages[marriages.Count - 1];
                    string mName = (latestM != null && !string.IsNullOrEmpty(latestM.OtherHouseName)) ? latestM.OtherHouseName : "外戚";
                    Clan mClan = (latestM != null && latestM.OtherHouseId > 0L && World.world != null && World.world.clans != null)
                        ? World.world.clans.get(latestM.OtherHouseId) : null;
                    if (mClan != null && mClan.isAlive())
                    {
                        Clan capMc = mClan;
                        CK3DeJureNativeWindow.CreateButton(relRow, string.Format("联姻:{0}({1}) ▸", mName, marriages.Count), 0f, 14f,
                            () => JumpToClanInPlace(win, sw, capMc), flexibleWidth: false);
                    }
                    else
                    {
                        CK3DeJureNativeWindow.CreateText(relRow, string.Format("联姻：{0} 等 {1} 门", mName, marriages.Count), 6, ColCyan, TextAnchor.MiddleLeft);
                    }
                }
            }

            // -----------------------------------------------------------------
            // Core Section: 2D Visual Family Tree Graph (Front & Center on Screen 1!)
            // -----------------------------------------------------------------
            CK3DeJureNativeWindow.CreateFlankedSectionTitle(root, string.Format("世系族谱 · {0}人", allMembers.Count), "iconClan");

            RectTransform pedBox = CK3DeJureNativeWindow.CreateNativeBox(root, 4, 2);
            DynastyHouseRecord effectiveHouse = house ?? new DynastyHouseRecord
            {
                HouseId = clan.id,
                Name = clan.name,
                HeadActorId = headLive != null ? headLive.id : -1L,
                Members = allMembers
            };
            CK3FamilyTreeGraphBuilder.BuildFamilyTreeSection(pedBox, effectiveHouse, 358f, 268f, nativeStoneStyle: true, JumpToLiveActor);

            // -----------------------------------------------------------------
            // Compact Chronicle (latest 5 by default; 1-click expand when > 5)
            // -----------------------------------------------------------------
            List<DynastyEventRecord> events = house != null ? house.Events : null;
            int totalEvs = events != null ? events.Count : 0;
            if (totalEvs > 0)
            {
                CK3DeJureNativeWindow.CreateFlankedSectionTitle(root, string.Format("族内大事记 ({0})", totalEvs), "iconClock");
                RectTransform evBox = CK3DeJureNativeWindow.CreateNativeBox(root, 4, 2);
                bool showAll = ExpandedClanEventsIds.Contains(clan.id);
                int maxShow = showAll ? Math.Min(totalEvs, MaxEventsShown) : Math.Min(totalEvs, 5);
                int shown = 0;
                for (int i = events.Count - 1; i >= 0 && shown < maxShow; i--)
                {
                    DynastyEventRecord ev = events[i];
                    if (ev == null) continue;
                    string leftTxt = string.Format("<color=#D3B26A>第{0}年</color> [{1}] {2}", ev.Year, ev.Kind ?? "记事", ev.SummaryZh ?? string.Empty);
                    CreateChronicleTextRow(evBox, shown, leftTxt);
                    shown++;
                }
                if (totalEvs > 5)
                {
                    long capCid = clan.id;
                    CK3DeJureNativeWindow.CreateButton(evBox,
                        showAll ? "收起大事记 ▲" : string.Format("展开更多 ({0} 条) ▼", totalEvs - 5),
                        0f, 15f, () =>
                        {
                            if (ExpandedClanEventsIds.Contains(capCid)) ExpandedClanEventsIds.Remove(capCid);
                            else ExpandedClanEventsIds.Add(capCid);
                            RenderClanWideWindow(win, sw, clan, preserveScroll: true);
                        }, flexibleWidth: true);
                }
            }

            FinalizeMetaLayout(sw, root, preserveScroll, savedScroll);
        }

        private static List<DynastyMemberRecord> CollectUnifiedClanMembers(Clan clan, DynastyHouseRecord house)
        {
            Dictionary<long, DynastyMemberRecord> byId = new Dictionary<long, DynastyMemberRecord>(32);
            if (house != null && house.Members != null)
            {
                for (int i = 0; i < house.Members.Count; i++)
                {
                    DynastyMemberRecord m = house.Members[i];
                    if (m != null && m.ActorId > 0L) byId[m.ActorId] = m;
                }
            }
            if (clan != null && clan.units != null)
            {
                for (int i = 0; i < clan.units.Count; i++)
                {
                    Actor u = clan.units[i];
                    if (u == null || !u.isAlive() || u.isRekt()) continue;
                    if (!byId.ContainsKey(u.id))
                    {
                        DynastyMemberRecord snap = CK3DynastySystem.BuildTransientSnapshotFromLiveActor(u);
                        if (snap != null) byId[u.id] = snap;
                    }
                }
            }
            List<DynastyMemberRecord> list = new List<DynastyMemberRecord>(byId.Values);
            list.Sort(delegate (DynastyMemberRecord a, DynastyMemberRecord b)
            {
                int cg = a.Generation.CompareTo(b.Generation);
                if (cg != 0) return cg;
                int cb = a.BirthYear.CompareTo(b.BirthYear);
                return cb != 0 ? cb : a.ActorId.CompareTo(b.ActorId);
            });
            return list;
        }

        private static Kingdom ResolveClanCurrentKingdom(Clan clan, DynastyHouseRecord house)
        {
            if (house != null && house.CurrentRealmId > 0L && World.world != null && World.world.kingdoms != null)
            {
                Kingdom hk = World.world.kingdoms.get(house.CurrentRealmId);
                if (hk != null && hk.isAlive()) return hk;
            }
            if (clan != null)
            {
                Actor chief = clan.getChief();
                if (chief != null && chief.isAlive() && chief.kingdom != null && chief.kingdom.isAlive() && chief.kingdom.isCiv())
                    return chief.kingdom;
                if (clan.units != null)
                {
                    for (int i = 0; i < clan.units.Count; i++)
                    {
                        Actor u = clan.units[i];
                        if (u != null && u.isAlive() && u.kingdom != null && u.kingdom.isAlive() && u.kingdom.isCiv())
                            return u.kingdom;
                    }
                }
            }
            return null;
        }

        // =====================================================================
        // 2. CultureWindow -> 《萬國沙盤》文化宽窗
        // =====================================================================

        private static void RenderCultureWideWindow(CultureWindow win, ScrollWindow sw, Culture culture, bool preserveScroll)
        {
            if (win == null || sw == null || culture == null || !culture.isAlive() ||
                culture.isRekt() || SelectedMetas.selected_culture != culture) return;
            float savedScroll = (sw != null && sw.scrollRect != null) ? sw.scrollRect.verticalNormalizedPosition : 1f;
            RectTransform root = PrepareMetaRoot(sw);
            if (root == null) return;

            WanguoCultureRecord rec = CK3WanguoMetaSystem.GetOrCreateCulture(culture);
            if (rec != null)
            {
                UnityAction refresh = () => RenderCultureWideWindow(win, sw, culture, true);
                Page tab = Tabs(root, sw, culture.id, Page.Exchange, refresh);
                if (tab != Page.Overview)
                {
                    if (tab == Page.Integration)
                        RenderCityIntegration(root, sw, culture, refresh);
                    else
                        CK3CultureExchange.Build(root, culture, rec, refresh);
                    FinalizeMetaLayout(sw, root, preserveScroll, savedScroll);
                    return;
                }
            }
            int style = rec != null ? rec.NamingStyle : CK3DynastySystem.GetOrAssignCultureNamingStyle(culture, null);
            Color sphereCol = (Color)CK3DynastySystem.GetCultureSphereColor(style);
            Color ethCol = (Color)CK3DynastySystem.GetEthnicityColor(culture.id, style);
            string circleName = (rec != null && !string.IsNullOrEmpty(rec.CultureCircleZh)) ? rec.CultureCircleZh : CK3DynastySystem.GetCultureCircleName(style);
            string ethName = (rec != null && !string.IsNullOrEmpty(rec.EthnicityName)) ? rec.EthnicityName : CK3DynastySystem.GetOrAssignEthnicityName(culture, null);
            string primaryScript = (rec != null && !string.IsNullOrEmpty(rec.PrimaryScriptZh)) ? rec.PrimaryScriptZh : "古典文字";
            Language domLang = rec != null && rec.PrimaryLanguageId > 0 ? World.world.languages?.get(rec.PrimaryLanguageId) : null;

            int popCount = culture.units != null ? culture.units.Count : 0;
            int cityCount = culture.cities != null ? culture.cities.Count : 0;
            int bookCount = culture.books != null ? culture.books.count() : 0;
            List<Kingdom> cultKingdoms = CK3WanguoMetaSystem.GetCultureKingdoms(culture) ?? new List<Kingdom>();

            // Top 2-Column Overview
            RectTransform leftCol, rightCol;
            CreateTwoColRow(root, 4f, out leftCol, out rightCol, 0.54f, 0.46f);

            RectTransform leftBox = CK3DeJureNativeWindow.CreateNativeBox(leftCol, 4, 2);
            RectTransform sphereHdr = CK3DeJureNativeWindow.CreateHRow(leftBox, 4f);
            CreateColorSwatch(sphereHdr, sphereCol, 10f, 10f);
            CK3DeJureNativeWindow.CreateText(sphereHdr,
                string.Format("{0}  <color=#B8AF9B>({1})</color>", circleName, rec != null ? (rec.CivSphereZh ?? circleName) : circleName),
                8, CK3DeJureNativeWindow.ColGold, TextAnchor.MiddleLeft, FontStyle.Bold);

            RectTransform ethRow = CK3DeJureNativeWindow.CreateHRow(leftBox, 4f);
            CreateColorSwatch(ethRow, ethCol, 9f, 9f);
            CK3DeJureNativeWindow.CreateText(ethRow, "民族  " + Folio.Short(ethName, 16), 7, CK3DeJureNativeWindow.ColCream, TextAnchor.MiddleLeft, FontStyle.Bold);

            CK3DeJureNativeWindow.CreateStatRow(leftBox, 0, domLang != null ? "通行文字" : "传统文字", primaryScript, ColCyan, "iconBooks");
            if (domLang != null && domLang.isAlive())
            {
                Language capLang = domLang;
                CK3DeJureNativeWindow.CreateClickableRow(leftBox, 1, "iconLanguage",
                    "主导语言", capLang.name + " ▸",
                    CK3DeJureNativeWindow.ColMuted, CK3DeJureNativeWindow.ColGold,
                    () => JumpToLanguage(capLang));
            }
            else
            {
                CK3DeJureNativeWindow.CreateStatRow(leftBox, 1, "主导语言", "暂无定居者使用", CK3DeJureNativeWindow.ColMuted, "iconLanguage");
            }
            CK3DeJureNativeWindow.CreateStatRow(leftBox, 0, "文化规模",
                string.Format("{0}人 · {1}城 · {2}国 · {3}典籍", popCount, cityCount, cultKingdoms.Count, bookCount),
                CK3DeJureNativeWindow.ColCream, "iconPopulation");

            // Right Card: Founder portrait + quick mapmode switches
            RectTransform rightBox = CK3DeJureNativeWindow.CreateNativeBox(rightCol, 4, 3);
            long founderId = rec != null && rec.FounderActorId > 0L ? rec.FounderActorId : (culture.data != null ? culture.data.creator_id : -1L);
            string founderName = rec != null && !string.IsNullOrEmpty(rec.FounderName) ? rec.FounderName : (culture.data != null ? culture.data.creator_name : "先民始祖");
            Actor founderLive = CK3DynastySystem.TryFindLiveActor(founderId);
            DynastyMemberRecord founderRec = CK3DynastySystem.GetMemberRecord(founderId);

            RectTransform fRow = CK3DeJureNativeWindow.CreateHRow(rightBox, 5f);
            CreateNativeActorPortraitBox(fRow, founderLive, founderRec, founderId, 36f);
            RectTransform fCol = CK3DeJureNativeWindow.CreateVCol(fRow, 1f, flexibleWidth: true);
            CK3DeJureNativeWindow.CreateText(fCol, "文化奠基人", 6, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleLeft);
            CK3DeJureNativeWindow.CreateText(fCol,
                string.Format("{0}{1}", string.IsNullOrEmpty(founderName) ? "先民" : founderName, founderLive != null ? " (点头像定位)" : " [故]"),
                7, founderLive != null ? CK3DeJureNativeWindow.ColCream : ColDeadName, TextAnchor.MiddleLeft, FontStyle.Bold);
            CK3DeJureNativeWindow.CreateText(fCol,
                string.Format("肇始于第{0}年", rec != null && rec.FoundedYear > 0 ? rec.FoundedYear : Math.Max(1, Date.getCurrentYear() - culture.getAge())),
                6, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleLeft);

            RectTransform mapBtns = CK3DeJureNativeWindow.CreateHRow(rightBox, 2f);
            CK3DeJureNativeWindow.CreateIconTextButton(mapBtns, "iconPopulation", "民族图", 0f, 17f, () =>
            {
                if (sw != null) sw.clickHide();
                if (CK3InstitutionSystem.ActiveCustomMode != CustomMapMode.Ethnicity)
                    CK3InstitutionSystem.ToggleEthnicityMode();
            }, flexibleWidth: true, activeHighlight: CK3InstitutionSystem.ActiveCustomMode == CustomMapMode.Ethnicity);
            CK3DeJureNativeWindow.CreateIconTextButton(mapBtns, "iconCulture", "文化圈", 0f, 17f, () =>
            {
                if (sw != null) sw.clickHide();
                if (CK3InstitutionSystem.ActiveCustomMode != CustomMapMode.CultureSphere)
                    CK3InstitutionSystem.CycleCultureSphereMode();
            }, flexibleWidth: true, activeHighlight: CK3InstitutionSystem.ActiveCustomMode == CustomMapMode.CultureSphere);
            CK3DeJureNativeWindow.CreateIconTextButton(mapBtns, "iconBooks", "文字图", 0f, 17f, () =>
            {
                if (sw != null) sw.clickHide();
                if (CK3InstitutionSystem.ActiveCustomMode != CustomMapMode.Script)
                    CK3InstitutionSystem.ToggleScriptMode();
            }, flexibleWidth: true, activeHighlight: CK3InstitutionSystem.ActiveCustomMode == CustomMapMode.Script);

            bool canReform = rec != null && Meta.CanReformCulture(culture);
            bool lord = CK3LordPlaySystem.IsActive;
            long viewId = culture.id;
            var review = new Review(root, sw, "culture",
                () => SelectedMetas.selected_culture == culture && culture != null && culture.data != null &&
                    culture.id == viewId && World.world.cultures != null && World.world.cultures.get(viewId) == culture,
                () => RenderCultureWideWindow(win, sw, culture, true));
            CK3DeJureNativeWindow.CreateFlankedSectionTitle(root, "文明理念、传统与民族国策", "iconCulture");
            if (lord) Folio.Body(root, canReform
                ? "本国可修订理念。待城中学成外来技艺，可将其纳入全文化共享的三项传统。"
                : "这是他邦的文化。领主可以查看风土与传习路线。", Folio.Culture, 7);
            RectTransform tLeft, tRight;
            CreateTwoColRow(root, 4f, out tLeft, out tRight, 0.56f, 0.44f);
            RectTransform tLeftBox = CK3DeJureNativeWindow.CreateNativeBox(tLeft, 4, 2);
            int curEthos = rec != null ? rec.EthosIdx : 0;
            review.Slot(tLeftBox, 0, "核心理念", Meta.GetCultureEthosNameZh(curEthos),
                Meta.GetCultureEthosEffectZh(curEthos), Folio.Culture,
                canReform ? Meta.CultureEthosNamesZh : null,
                choice => Meta.GetCultureEthosEffectZh(Array.IndexOf(Meta.CultureEthosNamesZh, choice)),
                () => Meta.CanReformCulture(culture) && rec.EthosIdx == curEthos,
                (string next, out string msg) => Meta.ChangeEthos(culture, next, out msg));

            string[] trads = rec != null && rec.Traditions != null && rec.Traditions.Length == 3
                ? rec.Traditions : new string[3];
            for (int ti = 0; ti < 3; ti++)
            {
                int slot = ti;
                string tName = trads[ti] ?? "传统技艺";
                review.Slot(tLeftBox, ti + 1, "传统 " + (ti + 1), tName, Meta.GetCultureTraditionEffectZh(tName),
                    Folio.Culture, canReform && !lord ? Meta.CultureTraditionOptions : null, Meta.GetCultureTraditionEffectZh,
                    () => Meta.CanReformCulture(culture) && rec.Traditions == trads && trads[slot] == tName,
                    (string next, out string msg) => Meta.EditTradition(culture, slot, next, out msg), trads);
            }
            CK3DeJureNativeWindow.CreateStatRow(tLeftBox, 0, "政制取向", rec != null && !string.IsNullOrEmpty(rec.GovTendencyZh) ? rec.GovTendencyZh : "古典王制", CK3DeJureNativeWindow.ColCream, "iconKings");
            CK3DeJureNativeWindow.CreateStatRow(tLeftBox, 1, "命名风貌", rec != null && !string.IsNullOrEmpty(rec.NamingSampleZh) ? rec.NamingSampleZh : culture.name, ColCyan, "iconBooks");

            RectTransform tRightBox = CK3DeJureNativeWindow.CreateNativeBox(tRight, 4, 2);
            int assim = rec != null ? Mathf.Clamp(rec.AssimilationPct, 0, 100) : 70;
            int lit = rec != null ? Mathf.Clamp(rec.LiteracyPct, 0, 100) : 35;
            Color assimCol = assim >= 65 ? CK3DeJureNativeWindow.ColGreen : (assim >= 35 ? CK3DeJureNativeWindow.ColAmber : CK3DeJureNativeWindow.ColRed);
            Color litCol = lit >= 60 ? ColCyan : (lit >= 30 ? CK3DeJureNativeWindow.ColGold : CK3DeJureNativeWindow.ColMuted);
            bool populated = rec != null && rec.Residents > 0;
            CK3DeJureNativeWindow.CreateStatRow(tRightBox, 0, "城中同文化居民",
                populated ? rec.LocalMembers + "/" + rec.Residents + " · " + assim + "%" : "暂无居民",
                populated ? assimCol : CK3DeJureNativeWindow.ColMuted, "iconCulture");
            if (populated) CK3DeJureNativeWindow.CreateProgressBar(tRightBox, assim / 100f, assimCol);
            CK3DeJureNativeWindow.CreateStatRow(tRightBox, 1, "民众识字率", lit + "%", litCol, "iconBooks");
            CK3DeJureNativeWindow.CreateProgressBar(tRightBox, lit / 100f, litCol);

            if (rec != null && CK3InstitutionSystem.Ready && TabletopConfig.EnableInstitutions)
            {
                Folio.Body(tRightBox, "文化融合   " + rec.HybridCount + " / " + CK3CultureExchange.HybridLimit, Folio.Culture);
                Folio.Choice(tRightBox, "查看传习与融合", Folio.Culture, review.Check(() => true, () => OpenCulture(culture)));
            }

            // In ruler mode the largest kingdom of the same culture can be a foreign power.
            Kingdom leadK = lord ? CK3LordPlaySystem.GetPlayerKingdom() : cultKingdoms.Count > 0 ? cultKingdoms[0] : null;
            if (canReform && Meta.CanSetEthnicPolicy(leadK) && leadK.getCulture() == culture)
            {
                int policy = Meta.GetEthnicPolicy(leadK);
                long realmId = leadK.id;
                Folio.Body(tRightBox, Folio.Short(leadK.name) + " · 民族国策", CK3DeJureNativeWindow.ColGold, 7);
                RectTransform polRow = CK3DeJureNativeWindow.CreateHRow(tRightBox, 2f);
                for (int pi = 0; pi <= 2; pi++)
                {
                    int target = pi;
                    Folio.Choice(polRow, Meta.GetEthnicPolicyLabelZh(target), Folio.Culture,
                        review.Check(() => Meta.CanSetEthnicPolicy(leadK) && leadK.id == realmId &&
                            leadK.getCulture() == culture && Meta.GetEthnicPolicy(leadK) == policy, () =>
                        {
                            if (target == policy) return;
                            string message;
                            Meta.SetEthnicPolicy(leadK, target, out message);
                            Folio.Toast(message);
                            RenderCultureWideWindow(win, sw, culture, true);
                        }), target == policy);
                }
                Folio.Body(tRightBox, Meta.GetEthnicPolicyEffectZh(policy), ColCyan, 7);
            }

            // Section 3: 本文化国家与代表聚落（双列紧凑卡片）
            CK3DeJureNativeWindow.CreateFlankedSectionTitle(root, "本文化国家与代表聚落", "iconCity");
            RectTransform kcLeft, kcRight;
            CreateTwoColRow(root, 4f, out kcLeft, out kcRight, 0.50f, 0.50f);

            RectTransform kBox = CK3DeJureNativeWindow.CreateNativeBox(kcLeft, 4, 2);
            CK3DeJureNativeWindow.CreateText(kBox, string.Format("◆ 主流国家 ({0})", cultKingdoms.Count), 7, CK3DeJureNativeWindow.ColGold, TextAnchor.MiddleLeft, FontStyle.Bold);
            if (cultKingdoms.Count == 0)
            {
                CK3DeJureNativeWindow.CreateText(kBox, "尚无立国政权奉行本文化", 6, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleLeft);
            }
            else
            {
                int lim = Math.Min(cultKingdoms.Count, 8);
                for (int i = 0; i < lim; i++)
                {
                    Kingdom k = cultKingdoms[i];
                    if (k == null || !k.isAlive()) continue;
                    Kingdom capK = k;
                    CreateFlagClickableRow(kBox, i, capK, capK.id, capK.name, "C8A85A", style, 2,
                        capK.name, string.Format("{0}城 · {1}人 ▸", capK.countCities(), capK.getPopulationPeople()),
                        CK3DeJureNativeWindow.ColCream, CK3DeJureNativeWindow.ColMuted,
                        () => JumpToKingdom(capK));
                }
            }

            RectTransform cBox = CK3DeJureNativeWindow.CreateNativeBox(kcRight, 4, 2);
            List<City> sortedCities = new List<City>();
            if (culture.cities != null)
            {
                for (int i = 0; i < culture.cities.Count; i++)
                {
                    City ci = culture.cities[i];
                    if (ci != null && ci.isAlive()) sortedCities.Add(ci);
                }
            }
            sortedCities.Sort((a, b) => b.getPopulationPeople().CompareTo(a.getPopulationPeople()));
            CK3DeJureNativeWindow.CreateText(cBox, string.Format("◆ 代表聚落 ({0})", sortedCities.Count), 7, CK3DeJureNativeWindow.ColGold, TextAnchor.MiddleLeft, FontStyle.Bold);
            if (sortedCities.Count == 0)
            {
                CK3DeJureNativeWindow.CreateText(cBox, "暂无本文化城邑", 6, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleLeft);
            }
            else
            {
                int lim = Math.Min(sortedCities.Count, 8);
                for (int i = 0; i < lim; i++)
                {
                    City ci = sortedCities[i];
                    City capC = ci;
                    long domCid; string domEth; int domSt; float domSh; string brk;
                    CK3DynastySystem.GetCityEthnicityStats(ci, out domCid, out domEth, out domSt, out domSh, out brk);
                    int cityAssim = CK3WanguoMetaSystem.GetCityAssimilationPct(ci);
                    string rightInfo = cityAssim > 0
                        ? string.Format("{0}人 · 融汇{1}% ▸", ci.getPopulationPeople(), cityAssim)
                        : string.Format("{0}人 · 主族群{1:0}% ▸", ci.getPopulationPeople(), domSh * 100f);
                    CK3DeJureNativeWindow.CreateClickableRow(cBox, i, "iconCity",
                        ci.name, rightInfo,
                        CK3DeJureNativeWindow.ColCream, cityAssim > 0 ? CK3DeJureNativeWindow.ColAmber : CK3DeJureNativeWindow.ColMuted,
                        () => JumpToCity(capC));
                }
            }

            // Section 4: 文化编年大事记
            RenderMetaEventsSection(root, sw, "文化编年大事记", rec != null ? rec.Events : null,
                string.Format("第{0}年 [肇始] {1} 在 {2} 中形成，对应 {3} 族群。",
                    rec != null ? rec.FoundedYear : 1, culture.name, circleName, ethName));

            FinalizeMetaLayout(sw, root, preserveScroll, savedScroll);
        }

        // =====================================================================
        // 3. ReligionWindow -> 《萬國沙盤》宗教宽窗（圣城/领袖 + 7教义7教规改革）
        // =====================================================================

        private static void RenderReligionWideWindow(ReligionWindow win, ScrollWindow sw, Religion religion, bool preserveScroll)
        {
            if (win == null || sw == null || religion == null || !religion.isAlive() ||
                religion.isRekt() || SelectedMetas.selected_religion != religion) return;
            float savedScroll = (sw != null && sw.scrollRect != null) ? sw.scrollRect.verticalNormalizedPosition : 1f;
            RectTransform root = PrepareMetaRoot(sw);
            if (root == null) return;

            WanguoReligionRecord rec = CK3WanguoMetaSystem.GetOrCreateReligion(religion);
            if (rec != null)
            {
                UnityAction refresh = () => RenderReligionWideWindow(win, sw, religion, true);
                Page tab = Tabs(root, sw, religion.id, Page.Worship, refresh);
                if (tab != Page.Overview)
                {
                    CK3FaithSystem.Build(root, religion, rec, refresh);
                    FinalizeMetaLayout(sw, root, preserveScroll, savedScroll);
                    return;
                }
            }
            int popCount, cityCount;
            Actor headLive;
            bool counted = CK3FaithSystem.TryOverview(religion, rec, out popCount, out cityCount, out headLive);
            if (!counted)
            {
                popCount = religion.units != null ? religion.units.Count : 0;
                cityCount = religion.cities != null ? religion.cities.Count : 0;
            }
            int bookCount = religion.books != null ? religion.books.count() : 0;
            List<Kingdom> followerKingdoms = CK3WanguoMetaSystem.GetFollowersKingdoms(religion) ?? new List<Kingdom>();

            // Top 2-Column Overview
            RectTransform leftCol, rightCol;
            CreateTwoColRow(root, 4f, out leftCol, out rightCol, 0.52f, 0.48f);

            // Left Card: Sect Type + Holy City + Tolerance & Zeal bars
            RectTransform leftBox = CK3DeJureNativeWindow.CreateNativeBox(leftCol, 4, 2);
            string relTypeZh = rec != null && !string.IsNullOrEmpty(rec.RelTypeZh) ? rec.RelTypeZh : "古礼教派";
            string relTypeDesc = rec != null && !string.IsNullOrEmpty(rec.RelTypeDescZh) ? rec.RelTypeDescZh : "传统祭祀与信仰道统";
            CK3DeJureNativeWindow.CreateText(leftBox, string.Format("◆ {0} · {1}", religion.name, relTypeZh), 8, CK3DeJureNativeWindow.ColGold, TextAnchor.MiddleLeft, FontStyle.Bold);
            CK3DeJureNativeWindow.CreateText(leftBox, relTypeDesc, 6, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleLeft);

            City holyCity = (rec != null && rec.HolyCityId > 0L && World.world != null && World.world.cities != null)
                ? World.world.cities.get(rec.HolyCityId) : null;
            if (holyCity != null && holyCity.isAlive())
            {
                City capHoly = holyCity;
                string ownerTag = (holyCity.kingdom != null && holyCity.kingdom.isAlive()) ? (" (" + holyCity.kingdom.name + ")") : string.Empty;
                CK3DeJureNativeWindow.CreateClickableRow(leftBox, 0, "iconCity",
                    "现今圣城", capHoly.name + ownerTag + " ▸",
                    CK3DeJureNativeWindow.ColMuted, CK3DeJureNativeWindow.ColGold,
                    () => JumpToCity(capHoly));
            }
            else
            {
                CK3DeJureNativeWindow.CreateStatRow(leftBox, 0, "现今圣城",
                    rec != null && !string.IsNullOrEmpty(rec.HolyCityName) ? (rec.HolyCityName + " [故址]") : "圣地未定",
                    ColDeadName, "iconCity");
            }

            CK3DeJureNativeWindow.CreateStatRow(leftBox, 1, "教徒规模",
                string.Format("{0}人 · {1}{2} · {3}国 · {4}经", popCount, cityCount, counted ? "教区" : "主信城",
                    followerKingdoms.Count, bookCount),
                CK3DeJureNativeWindow.ColCream, "iconPopulation");

            int tol = rec != null ? Mathf.Clamp(rec.ToleranceScore, 0, 100) : 50;
            int zeal = rec != null ? Mathf.Clamp(rec.ZealScore, 0, 100) : 50;
            CK3DeJureNativeWindow.CreateStatRow(leftBox, 0, "宗教宽容度", tol + "/100", CK3DeJureNativeWindow.ColGreen, "iconReligion");
            CK3DeJureNativeWindow.CreateProgressBar(leftBox, tol / 100f, CK3DeJureNativeWindow.ColGreen);
            CK3DeJureNativeWindow.CreateStatRow(leftBox, 1, "传教狂热值", zeal + "/100", CK3DeJureNativeWindow.ColAmber, "iconFire");
            CK3DeJureNativeWindow.CreateProgressBar(leftBox, zeal / 100f, CK3DeJureNativeWindow.ColAmber);
            CK3DeJureNativeWindow.CreateText(leftBox,
                "◆ 教义实效：" + CK3WanguoMetaSystem.GetReligionDerivedBuffSummaryZh(rec),
                6, ColCyan, TextAnchor.MiddleLeft);

            // Right Card: Religious Head Portrait + See Realm + Founder
            RectTransform rightBox = CK3DeJureNativeWindow.CreateNativeBox(rightCol, 4, 2);
            long headId = headLive != null ? headLive.id : 0L;
            DynastyMemberRecord headRec = headId > 0 ? CK3DynastySystem.GetMemberRecord(headId) : null;
            string headTitle = rec != null && !string.IsNullOrEmpty(rec.HeadTitleZh) ? rec.HeadTitleZh : "大祭司";
            string headName = headLive != null ? headLive.getName() : "领袖虚席";

            RectTransform headRow = CK3DeJureNativeWindow.CreateHRow(rightBox, 5f);
            CreateNativeActorPortraitBox(headRow, headLive, headRec, headId, 40f);
            RectTransform hInfo = CK3DeJureNativeWindow.CreateVCol(headRow, 1f, flexibleWidth: true);
            CK3DeJureNativeWindow.CreateText(hInfo, string.Format("宗教领袖 · {0}", headTitle), 6, CK3DeJureNativeWindow.ColGold, TextAnchor.MiddleLeft, FontStyle.Bold);
            CK3DeJureNativeWindow.CreateText(hInfo,
                string.Format("{0}{1}", headName, headLive != null ? " (点头像定位)" : (headId > 0L ? " [殁]" : string.Empty)),
                7, headLive != null ? CK3DeJureNativeWindow.ColCream : ColDeadName, TextAnchor.MiddleLeft, FontStyle.Bold);
            if (headLive != null && headLive.city != null && headLive.city.isAlive())
            {
                CK3DeJureNativeWindow.CreateText(hInfo, string.Format("驻锡：{0} · {1}岁", headLive.city.name, headLive.getAge()), 6, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleLeft);
            }
            else
            {
                CK3DeJureNativeWindow.CreateText(hInfo, string.Format("创教于第{0}年", rec != null ? rec.FoundedYear : 1), 6, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleLeft);
            }

            // See Realm
            Kingdom seeK = (rec != null && rec.SeeRealmId > 0L && World.world != null && World.world.kingdoms != null)
                ? World.world.kingdoms.get(rec.SeeRealmId) : null;
            if (seeK != null && seeK.isAlive())
            {
                Kingdom capSee = seeK;
                CreateFlagClickableRow(rightBox, 0, capSee, capSee.id, capSee.name, "D3B26A", rec != null ? rec.NamingStyle : 0, 3,
                    "教廷驻国 · " + capSee.name, "查阅 ▸", CK3DeJureNativeWindow.ColCream, CK3DeJureNativeWindow.ColGold,
                    () => JumpToKingdom(capSee));
            }
            else if (rec != null && !string.IsNullOrEmpty(rec.SeeRealmName))
            {
                CK3DeJureNativeWindow.CreateStatRow(rightBox, 0, "教廷驻国", rec.SeeRealmName, CK3DeJureNativeWindow.ColMuted, "iconKingdomList");
            }

            // Founder row (clickable if alive)
            long fId = rec != null && rec.FounderActorId > 0L ? rec.FounderActorId : (religion.data != null ? religion.data.creator_id : -1L);
            string fName = rec != null && !string.IsNullOrEmpty(rec.FounderName) ? rec.FounderName : (religion.data != null ? religion.data.creator_name : "先知");
            Actor fLive = CK3DynastySystem.TryFindLiveActor(fId);
            if (fLive != null)
            {
                Actor capF = fLive;
                CK3DeJureNativeWindow.CreateClickableRow(rightBox, 1, "iconKings",
                    "创教先知", capF.getName() + " [在世▸]",
                    CK3DeJureNativeWindow.ColMuted, CK3DeJureNativeWindow.ColGreen,
                    () => JumpToLiveActor(capF));
            }
            else
            {
                CK3DeJureNativeWindow.CreateStatRow(rightBox, 1, "创教先知", string.IsNullOrEmpty(fName) ? "上古先知" : fName, ColDeadName, "iconKings");
            }

            bool canReform = rec != null && Meta.CanReformReligion(religion);
            long viewId = religion.id;
            var review = new Review(root, sw, "religion",
                () => SelectedMetas.selected_religion == religion && religion != null && religion.data != null &&
                    religion.id == viewId && World.world.religions != null && World.world.religions.get(viewId) == religion,
                () => RenderReligionWideWindow(win, sw, religion, true));
            CK3DeJureNativeWindow.CreateFlankedSectionTitle(root, "教义与教规", "iconReligion");
            Folio.Body(root, canReform ? "点选修订可比较主张。颁行后，全教各国共同遵守。"
                : "领主只能修订本国国教。", Folio.Faith, 7);
            RectTransform dCol, rCol;
            CreateTwoColRow(root, 4f, out dCol, out rCol, 0.50f, 0.50f);
            FaithSlots(review, dCol, religion, rec, false, canReform);
            FaithSlots(review, rCol, religion, rec, true, canReform);

            // Section 3: 信奉国家 (2-column HD flag cards)
            CK3DeJureNativeWindow.CreateFlankedSectionTitle(root, string.Format("信奉国家 ({0})", followerKingdoms.Count), "iconKingdomList");
            RenderKingdomTwoColGrid(root, followerKingdoms, rec != null ? rec.NamingStyle : 0, "尚无独立国家奉行此教为国教");

            // Section 4: 宗教编年大事记
            RenderMetaEventsSection(root, sw, "宗教编年大事记", rec != null ? rec.Events : null,
                string.Format("第{0}年 [创教] {1}（{2}）于 {3} 立教传道。",
                    rec != null ? rec.FoundedYear : 1, religion.name, relTypeZh,
                    rec != null && !string.IsNullOrEmpty(rec.HolyCityName) ? rec.HolyCityName : "古圣地"));

            FinalizeMetaLayout(sw, root, preserveScroll, savedScroll);
        }

        private static void DrawReformSlotRow(Transform parent, int rowIndex, string slotLabel, string valueName, string effectZh, UnityAction onReform)
        {
            GameObject go = new GameObject("ReformRow", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            Image bg = go.GetComponent<Image>();
            bg.sprite = CK3DeJureNativeWindow.WhiteSprite;
            bg.color = (rowIndex % 2 == 0) ? CK3DeJureNativeWindow.ColRowEven : CK3DeJureNativeWindow.ColRowOdd;
            go.GetComponent<LayoutElement>().minHeight = 22f;

            HorizontalLayoutGroup hlg = go.GetComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(4, 3, 2, 2);
            hlg.spacing = 3f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            RectTransform txtCol = CK3DeJureNativeWindow.CreateVCol(go.transform, 0f, flexibleWidth: true);
            CK3DeJureNativeWindow.CreateText(txtCol,
                string.Format("<color=#B8AF9B>{0}：</color><color=#E9E1CC><b>{1}</b></color>", slotLabel, valueName),
                7, CK3DeJureNativeWindow.ColCream, TextAnchor.MiddleLeft);
            if (!string.IsNullOrEmpty(effectZh))
            {
                CK3DeJureNativeWindow.CreateText(txtCol, effectZh, 6, ColCyan, TextAnchor.MiddleLeft);
            }

            if (onReform != null) CK3DeJureNativeWindow.CreateButton(go.transform, "修订", 27f, 16f, onReform);
        }

        // =====================================================================
        // 4. LanguageWindow -> 《萬國沙盤》语言与文字宽窗
        // =====================================================================

        private static void RenderLanguageWideWindow(LanguageWindow win, ScrollWindow sw, Language language, bool preserveScroll)
        {
            if (win == null || sw == null || language == null || !language.isAlive() ||
                language.isRekt() || SelectedMetas.selected_language != language) return;
            float savedScroll = (sw != null && sw.scrollRect != null) ? sw.scrollRect.verticalNormalizedPosition : 1f;
            RectTransform root = PrepareMetaRoot(sw);
            if (root == null) return;

            WanguoLanguageRecord rec = CK3WanguoMetaSystem.GetOrCreateLanguage(language);
            if (rec != null)
            {
                UnityAction refresh = () => RenderLanguageWideWindow(win, sw, language, true);
                Page tab = Tabs(root, sw, language.id, Page.Speech, refresh);
                if (tab != Page.Overview)
                {
                    if (tab == Page.Writing)
                        CK3ScriptWorkshop.Build(root, language, rec, refresh);
                    else
                        CK3LanguageSchool.Build(root, language, rec, refresh);
                    FinalizeMetaLayout(sw, root, preserveScroll, savedScroll);
                    return;
                }
            }
            int popCount = language.units != null ? language.units.Count : 0;
            int cityCount = language.cities != null ? language.cities.Count : 0;
            int bookCount = language.books != null ? language.books.count() : 0;
            List<Kingdom> speakerKingdoms = CK3WanguoMetaSystem.GetSpeakerKingdoms(language) ?? new List<Kingdom>();

            // Top 2-Column Overview
            RectTransform leftCol, rightCol;
            CreateTwoColRow(root, 4f, out leftCol, out rightCol, 0.54f, 0.46f);

            // Left Card: Language Family + Script System Card + [推行文字改革]
            RectTransform leftBox = CK3DeJureNativeWindow.CreateNativeBox(leftCol, 4, 2);
            string familyZh = rec != null && !string.IsNullOrEmpty(rec.FamilyZh) ? rec.FamilyZh : "古典语系";
            string scriptName = rec != null && !string.IsNullOrEmpty(rec.ScriptName) ? rec.ScriptName : "古文";
            string scriptTypeZh = rec != null && !string.IsNullOrEmpty(rec.ScriptTypeZh) ? rec.ScriptTypeZh : "表意文字";
            string scriptEff = rec != null && !string.IsNullOrEmpty(rec.ScriptEffectZh) ? rec.ScriptEffectZh : "促进典籍传承";
            Color scriptCol = ParseHexColor(rec != null ? rec.ScriptColorHex : "D3B26A", CK3DeJureNativeWindow.ColGold);

            CK3DeJureNativeWindow.CreateText(leftBox, string.Format("◆ {0} · {1}", language.name, familyZh), 8, CK3DeJureNativeWindow.ColGold, TextAnchor.MiddleLeft, FontStyle.Bold);

            RectTransform scRow = CK3DeJureNativeWindow.CreateHRow(leftBox, 4f);
            CreateColorSwatch(scRow, scriptCol, 10f, 10f);
            CK3DeJureNativeWindow.CreateText(scRow,
                string.Format("文字体系：{0}  <color=#8FD6E0>[{1}]</color>", scriptName, scriptTypeZh),
                7, CK3DeJureNativeWindow.ColCream, TextAnchor.MiddleLeft, FontStyle.Bold);

            if (rec != null && !string.IsNullOrEmpty(rec.ParentScript))
            {
                CK3DeJureNativeWindow.CreateStatRow(leftBox, 0, "渊源母文", rec.ParentScript + (rec.ReformCount > 0 ? string.Format(" (历改{0}次)", rec.ReformCount) : string.Empty), CK3DeJureNativeWindow.ColMuted, "iconBooks");
            }
            CK3DeJureNativeWindow.CreateText(leftBox, "特征：" + scriptEff, 6, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleLeft);
            CK3DeJureNativeWindow.CreateText(leftBox,
                "◆ 数值加成：" + CK3WanguoMetaSystem.GetScriptGameplayBuffTagZh(rec != null ? rec.ScriptTypeKey : "ideograph"),
                6, ColCyan, TextAnchor.MiddleLeft, FontStyle.Bold);

            bool canWrite = rec != null && CK3ScriptWorkshop.CanPublish(language);
            long viewId = language.id;
            int edition = rec?.ScriptVersion ?? 0;
            Func<bool> same = () => CK3ScriptWorkshop.CanPublish(language) && rec != null &&
                rec.ScriptVersion == edition && ReferenceEquals(rec, Meta.GetOrCreateLanguage(language));
            var review = new Review(root, sw, "language",
                () => SelectedMetas.selected_language == language && language != null && language.data != null &&
                    language.id == viewId && World.world.languages != null && World.world.languages.get(viewId) == language,
                () => RenderLanguageWideWindow(win, sw, language, true));
            if (canWrite)
            {
                Folio.Choice(leftBox, "创制新书体", Folio.Script, review.Check(same, () =>
                {
                    string msg;
                    Meta.TriggerScriptReform(language, out msg);
                    Folio.Toast(msg);
                    RenderLanguageWideWindow(win, sw, language, true);
                }));
            }
            else CK3FolioUI.Body(leftBox, CK3ScriptWorkshop.PublishRestriction(language) ?? "暂无可改革的书体。",
                CK3WanguoTheme.ColMuted, 7);

            RectTransform scActions = CK3DeJureNativeWindow.CreateHRow(leftBox, 2f);
            if (canWrite)
            {
                Folio.Choice(scActions, "改用世界通用文", Folio.Script, review.Check(same, () =>
                {
                    string msg;
                    Meta.TryAdoptWorldLinguaFrancaScript(language, out msg);
                    Folio.Toast(msg);
                    RenderLanguageWideWindow(win, sw, language, true);
                }));
            }
            CK3DeJureNativeWindow.CreateIconTextButton(scActions, "iconBooks", "文字图层", 56f, 16f, () =>
            {
                if (sw != null) sw.clickHide();
                if (CK3InstitutionSystem.ActiveCustomMode != CustomMapMode.Script)
                    CK3InstitutionSystem.ToggleScriptMode();
            }, flexibleWidth: false, activeHighlight: CK3InstitutionSystem.ActiveCustomMode == CustomMapMode.Script);

            // Right Card: Founder portrait + Lingua Franca Rank + Literacy + Books
            RectTransform rightBox = CK3DeJureNativeWindow.CreateNativeBox(rightCol, 4, 2);
            long fId = rec != null && rec.FounderActorId > 0L ? rec.FounderActorId : (language.data != null ? language.data.creator_id : -1L);
            string fName = rec != null && !string.IsNullOrEmpty(rec.FounderName) ? rec.FounderName : (language.data != null ? language.data.creator_name : "造字先贤");
            Actor fLive = CK3DynastySystem.TryFindLiveActor(fId);
            DynastyMemberRecord fRec = CK3DynastySystem.GetMemberRecord(fId);

            RectTransform fRow = CK3DeJureNativeWindow.CreateHRow(rightBox, 5f);
            CreateNativeActorPortraitBox(fRow, fLive, fRec, fId, 36f);
            RectTransform fCol = CK3DeJureNativeWindow.CreateVCol(fRow, 1f, flexibleWidth: true);
            CK3DeJureNativeWindow.CreateText(fCol, "创语先贤", 6, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleLeft);
            CK3DeJureNativeWindow.CreateText(fCol,
                string.Format("{0}{1}", string.IsNullOrEmpty(fName) ? "先贤" : fName, fLive != null ? " (点头像定位)" : " [故]"),
                7, fLive != null ? CK3DeJureNativeWindow.ColCream : ColDeadName, TextAnchor.MiddleLeft, FontStyle.Bold);
            CK3DeJureNativeWindow.CreateText(fCol,
                string.Format("始于第{0}年 · 典籍 {1} 卷", rec != null ? rec.FoundedYear : 1, bookCount),
                6, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleLeft);

            int rank = rec != null && rec.LinguaFrancaRank > 0 ? rec.LinguaFrancaRank : 1;
            CK3DeJureNativeWindow.CreateStatRow(rightBox, 0, "通用语排名",
                rank == 1 ? "第 1 名 (世界第一通用语)" : string.Format("第 {0} 名", rank),
                rank == 1 ? CK3DeJureNativeWindow.ColGold : CK3DeJureNativeWindow.ColCream, "iconCrown");
            CK3DeJureNativeWindow.CreateStatRow(rightBox, 1, "使用范围",
                string.Format("{0}人 · {1}城 · {2}国", popCount, cityCount, speakerKingdoms.Count),
                CK3DeJureNativeWindow.ColCream, "iconPopulation");

            int lit = rec != null ? Mathf.Clamp(rec.LiteracyPct, 0, 100) : 35;
            Color litCol = lit >= 60 ? CK3DeJureNativeWindow.ColGreen : (lit >= 30 ? CK3DeJureNativeWindow.ColGold : CK3DeJureNativeWindow.ColAmber);
            CK3DeJureNativeWindow.CreateStatRow(rightBox, 0, "区域识字率", lit + "%", litCol, "iconBooks");
            CK3DeJureNativeWindow.CreateProgressBar(rightBox, lit / 100f, litCol);

            // Section 2: 同文圈与亲属语言互懂卡
            List<KinLanguageInfo> kinList = CK3WanguoMetaSystem.GetKinLanguages(language);
            CK3DeJureNativeWindow.CreateFlankedSectionTitle(root,
                string.Format("文书与口译 · 沟通能力 ({0})", kinList != null ? kinList.Count : 0), "iconLanguage");
            RectTransform kinBox = CK3DeJureNativeWindow.CreateNativeBox(root, 4, 2);
            if (kinList == null || kinList.Count == 0)
            {
                CK3DeJureNativeWindow.CreateText(kinBox, "尚无通用文字、亲属语或通事。可在译馆安排师生互学。", 7, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleLeft);
            }
            else
            {
                CK3FolioUI.Body(kinBox, "取书面沟通和通事口译中较高的一项。个人熟练度见译馆。", CK3WanguoTheme.ColMuted, 7);
                int lim = Math.Min(kinList.Count, 8);
                for (int i = 0; i < lim; i++)
                {
                    KinLanguageInfo ki = kinList[i];
                    if (ki == null) continue;
                    Color pctCol = ki.ComprehensionPct >= 95 ? CK3DeJureNativeWindow.ColGreen
                        : (ki.ComprehensionPct >= 65 ? CK3DeJureNativeWindow.ColGold : ColCyan);
                    Language targetLang = (ki.LanguageId > 0L && World.world != null && World.world.languages != null)
                        ? World.world.languages.get(ki.LanguageId) : null;
                    string leftLbl = string.Format("{0}  <color=#B8AF9B>[{1}]</color>", ki.Name ?? "亲属语", ki.ScriptName ?? "古文");
                    string rightLbl = string.Format("{0} {1}%{2}", ki.RelationZh ?? "同语系", ki.ComprehensionPct, (targetLang != null && targetLang.isAlive()) ? " ▸" : string.Empty);

                    if (targetLang != null && targetLang.isAlive())
                    {
                        Language capTarget = targetLang;
                        CK3DeJureNativeWindow.CreateClickableRow(kinBox, i, "iconLanguage",
                            leftLbl, rightLbl, CK3DeJureNativeWindow.ColCream, pctCol,
                            () => JumpToLanguageInPlace(win, sw, capTarget));
                    }
                    else
                    {
                        CK3DeJureNativeWindow.CreateStatRow(kinBox, i, leftLbl, rightLbl, pctCol, "iconLanguage");
                    }
                    CK3DeJureNativeWindow.CreateProgressBar(kinBox, Mathf.Clamp01(ki.ComprehensionPct / 100f), pctCol);
                }
            }

            // Section 3: 使用国清单 (2-column HD flag cards)
            CK3DeJureNativeWindow.CreateFlankedSectionTitle(root, string.Format("使用本语国家 ({0})", speakerKingdoms.Count), "iconKingdomList");
            RenderKingdomTwoColGrid(root, speakerKingdoms, rec != null ? rec.NamingStyle : 0, "尚无独立国家以本语为官方通用语");

            // Section 4: 语言文字演化史
            RenderMetaEventsSection(root, sw, "语言文字演化史", rec != null ? rec.Events : null,
                string.Format("第{0}年 [定文] {1} 形成 {2}（{3}）书写传统。",
                    rec != null ? rec.FoundedYear : 1, language.name, scriptName, scriptTypeZh));

            FinalizeMetaLayout(sw, root, preserveScroll, savedScroll);
        }

        // =====================================================================
        // 5. FamilyWindow -> 《萬國沙盤》家庭/小领主宽窗（双栏概览 + 2D 世系树图）
        // =====================================================================

        private static void RenderFamilyWideWindow(FamilyWindow win, ScrollWindow sw, Family family, bool preserveScroll)
        {
            float savedScroll = (sw != null && sw.scrollRect != null) ? sw.scrollRect.verticalNormalizedPosition : 1f;
            RectTransform root = PrepareMetaRoot(sw);
            if (root == null) return;

            CK3DynastySystem.EnsureLoaded();
            DynastyHouseRecord famHouse = CK3DynastySystem.BuildHouseViewForFamily(family);

            Actor alphaLive = family.getAlpha();
            if (alphaLive != null && (alphaLive.isRekt() || !alphaLive.isAlive())) alphaLive = null;
            if (alphaLive == null && famHouse != null && famHouse.HeadActorId > 0L)
                alphaLive = CK3DynastySystem.TryFindLiveActor(famHouse.HeadActorId);
            if (alphaLive == null && family.units != null)
            {
                for (int i = 0; i < family.units.Count; i++)
                {
                    Actor u = family.units[i];
                    if (u != null && u.isAlive() && !u.isRekt()) { alphaLive = u; break; }
                }
            }

            // Detect linked Clan (if the family head / minor lord belongs to a Clan)
            Clan linkedClan = null;
            if (famHouse != null && famHouse.HouseId > 0L && World.world != null && World.world.clans != null)
            {
                Clan c = World.world.clans.get(famHouse.HouseId);
                if (c != null && c.isAlive()) linkedClan = c;
            }
            if (linkedClan == null && alphaLive != null && alphaLive.hasClan() && alphaLive.clan != null && alphaLive.clan.isAlive())
            {
                linkedClan = alphaLive.clan;
            }
            if (linkedClan == null && family.units != null)
            {
                for (int i = 0; i < family.units.Count; i++)
                {
                    Actor u = family.units[i];
                    if (u != null && u.isAlive() && u.hasClan() && u.clan != null && u.clan.isAlive())
                    {
                        linkedClan = u.clan;
                        break;
                    }
                }
            }

            Kingdom originRealm = null;
            if (family.data != null && family.data.founder_kingdom_id > 0L && World.world != null && World.world.kingdoms != null)
                originRealm = World.world.kingdoms.get(family.data.founder_kingdom_id);
            if ((originRealm == null || !originRealm.isAlive()) && alphaLive != null && alphaLive.kingdom != null && alphaLive.kingdom.isAlive() && alphaLive.kingdom.isCiv())
                originRealm = alphaLive.kingdom;

            City originCity = null;
            if (family.data != null && family.data.founder_city_id > 0L && World.world != null && World.world.cities != null)
                originCity = World.world.cities.get(family.data.founder_city_id);
            if ((originCity == null || !originCity.isAlive()) && alphaLive != null && alphaLive.city != null && alphaLive.city.isAlive())
                originCity = alphaLive.city;

            int style = famHouse != null
                ? famHouse.NamingStyle
                : CK3DynastySystem.GetOrAssignCultureNamingStyle(alphaLive != null ? alphaLive.culture : null, originRealm);
            string circleName = CK3DynastySystem.GetCultureCircleName(style);
            int curYear = Date.getCurrentYear();
            int foundedYear = (famHouse != null && famHouse.FoundedYear > 0) ? famHouse.FoundedYear : Math.Max(1, curYear - family.getAge());

            int totalMem = famHouse != null && famHouse.Members != null ? famHouse.Members.Count : (family.units != null ? family.units.Count : 0);
            int aliveMem = family.units != null ? family.units.Count : 0;
            int deadMem = Math.Max(0, totalMem - aliveMem);

            DynastyMemberRecord alphaRec = alphaLive != null
                ? (CK3DynastySystem.GetMemberRecord(alphaLive.id) ?? CK3DynastySystem.BuildTransientSnapshotFromLiveActor(alphaLive))
                : (famHouse != null && famHouse.Members != null && famHouse.Members.Count > 0 ? famHouse.Members[0] : null);

            // Compact Single-Card Family Header (clean & immediate tree!)
            RectTransform topCard = CK3DeJureNativeWindow.CreateNativeBox(root, 5, 3);
            RectTransform headRow = CK3DeJureNativeWindow.CreateHRow(topCard, 6f);
            CreateNativeActorPortraitBox(headRow, alphaLive, alphaRec, alphaRec != null ? alphaRec.ActorId : -1L, 36f);
            RectTransform hCol = CK3DeJureNativeWindow.CreateVCol(headRow, 1f, flexibleWidth: true);
            string alphaNm = alphaLive != null ? alphaLive.getName() : (alphaRec != null && !string.IsNullOrEmpty(alphaRec.Name) ? alphaRec.Name : "家长");
            string realmTxt = originRealm != null && originRealm.isAlive() ? originRealm.name : (originCity != null && originCity.isAlive() ? originCity.name : circleName);
            CK3DeJureNativeWindow.CreateText(hCol,
                string.Format("{0}  <color=#8FD6E0>{1}</color>", family.name ?? "地方家族", realmTxt),
                8, CK3DeJureNativeWindow.ColGold, TextAnchor.MiddleLeft, FontStyle.Bold);
            CK3DeJureNativeWindow.CreateText(hCol,
                string.Format("家长：{0}{1} · 存 {2} / 祖 {3} · 第{4}年",
                    alphaNm, alphaLive != null ? "" : "[殁]", aliveMem, deadMem, foundedYear),
                7, CK3DeJureNativeWindow.ColCream, TextAnchor.MiddleLeft);

            RectTransform fActCol = CK3DeJureNativeWindow.CreateVCol(headRow, 2f, flexibleWidth: false);
            if (linkedClan != null)
            {
                Clan capClan = linkedClan;
                CK3DeJureNativeWindow.CreateIconTextButton(fActCol, "iconClan", "所属氏族", 64f, 16f, () =>
                {
                    SelectedMetas.selected_clan = capClan;
                    ScrollWindow.showWindow("clan");
                }, flexibleWidth: false, activeHighlight: true);
            }
            if (originRealm != null && originRealm.isAlive())
            {
                Kingdom capR = originRealm;
                CK3DeJureNativeWindow.CreateButton(fActCol, capR.name, 64f, 15f, () => JumpToKingdom(capR));
            }

            // Core Section: 2D Interactive Draggable & Zoomable Family Tree Graph!
            CK3DeJureNativeWindow.CreateFlankedSectionTitle(root, string.Format("家庭世系 · {0}人", totalMem), "iconClan");
            RectTransform pedBox = CK3DeJureNativeWindow.CreateNativeBox(root, 4, 2);
            CK3FamilyTreeGraphBuilder.BuildFamilyTreeSection(pedBox, famHouse, 358f, 272f, nativeStoneStyle: true, JumpToLiveActor);

            FinalizeMetaLayout(sw, root, preserveScroll, savedScroll);
        }

        // =====================================================================
        // Reusable Stone-UI Building Blocks (2-Col, Actor Portraits, Flags, History)
        // =====================================================================

        internal static RectTransform CreateTwoColRow(
            Transform parent, float spacing,
            out RectTransform leftCol, out RectTransform rightCol,
            float leftRatio = 0.5f, float rightRatio = 0.5f)
        {
            GameObject row = new GameObject("TwoColRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            row.transform.SetParent(parent, false);
            HorizontalLayoutGroup hlg = row.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = spacing;
            hlg.childAlignment = TextAnchor.UpperLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = false;

            leftCol = CreateWeightedVCol(row.transform, 3f, leftRatio);
            rightCol = CreateWeightedVCol(row.transform, 3f, rightRatio);
            return row.GetComponent<RectTransform>();
        }

        private static RectTransform CreateWeightedVCol(Transform parent, float spacing, float flexW)
        {
            GameObject col = new GameObject("WeightedCol", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
            col.transform.SetParent(parent, false);
            VerticalLayoutGroup vlg = col.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = spacing;
            vlg.childAlignment = TextAnchor.UpperLeft;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            LayoutElement le = col.GetComponent<LayoutElement>();
            le.flexibleWidth = flexW;
            le.minWidth = 80f;
            return col.GetComponent<RectTransform>();
        }

        /// <summary>
        /// Native WorldBox stone-framed pixel Actor portrait box:
        /// - Alive Actor: crisp full-color WorldBox pixel sprite + brass-gold border + click jumps straight to Actor &amp; UnitWindow!
        /// - Dead Actor:  grayscale reconstructed pixel sprite + stone-gray border + bottom-right「殁」badge!
        /// </summary>
        internal static RectTransform CreateNativeActorPortraitBox(
            Transform parent, Actor liveActor, DynastyMemberRecord rec, long actorId, float size, UnityAction onClickOverride = null)
        {
            Actor resolvedLive = (liveActor != null && liveActor.isAlive() && !liveActor.isRekt()) ? liveActor : null;
            if (resolvedLive == null && actorId > 0L)
                resolvedLive = CK3DynastySystem.TryFindLiveActor(actorId);
            if (resolvedLive == null && rec != null && !rec.IsDead && rec.ActorId > 0L)
                resolvedLive = CK3DynastySystem.TryFindLiveActor(rec.ActorId);

            bool isDead = true;
            Sprite sp = (resolvedLive != null || rec != null)
                ? CK3PixelPortraitHelper.GetActorPortraitSprite(resolvedLive, rec, out isDead)
                : (actorId > 0L ? CK3PixelPortraitHelper.GetActorPortraitByActorId(actorId, out isDead) : null);

            if (resolvedLive != null) isDead = false;
            else if (sp == null) isDead = true;

            // Outer bordered frame
            GameObject frame = new GameObject("ActorPortraitBox", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            frame.transform.SetParent(parent, false);
            Image borderImg = frame.GetComponent<Image>();
            borderImg.sprite = CK3DeJureNativeWindow.WhiteSprite;
            borderImg.color = isDead ? ColPortraitDeadBorder : ColPortraitAliveBorder;

            LayoutElement le = frame.GetComponent<LayoutElement>();
            le.minWidth = size; le.preferredWidth = size;
            le.minHeight = size; le.preferredHeight = size;

            // Inner backdrop
            GameObject inner = new GameObject("Inner", typeof(RectTransform), typeof(Image));
            inner.transform.SetParent(frame.transform, false);
            RectTransform irt = inner.GetComponent<RectTransform>();
            irt.anchorMin = Vector2.zero;
            irt.anchorMax = Vector2.one;
            irt.offsetMin = new Vector2(1.5f, 1.5f);
            irt.offsetMax = new Vector2(-1.5f, -1.5f);
            Image innerImg = inner.GetComponent<Image>();
            innerImg.sprite = CK3DeJureNativeWindow.WhiteSprite;
            innerImg.color = isDead ? ColPortraitDeadBg : ColPortraitAliveBg;

            // Pixel sprite (or icon fallback)
            GameObject pic = new GameObject("Sprite", typeof(RectTransform), typeof(Image));
            pic.transform.SetParent(inner.transform, false);
            RectTransform prt = pic.GetComponent<RectTransform>();
            prt.anchorMin = Vector2.zero;
            prt.anchorMax = Vector2.one;
            prt.offsetMin = new Vector2(2f, 2f);
            prt.offsetMax = new Vector2(-2f, -2f);
            Image pImg = pic.GetComponent<Image>();
            pImg.preserveAspect = true;
            if (sp != null)
            {
                pImg.sprite = sp;
                pImg.color = Color.white;
            }
            else
            {
                pImg.sprite = CK3DeJureNativeWindow.LoadIcon("iconKings") ?? CK3DeJureNativeWindow.LoadIcon("iconClan");
                pImg.color = isDead ? new Color(0.55f, 0.56f, 0.58f, 0.85f) : Color.white;
            }

            // Bottom-right「殁」badge for deceased characters
            if (isDead)
            {
                GameObject badge = new GameObject("DeadBadge", typeof(RectTransform), typeof(Image));
                badge.transform.SetParent(frame.transform, false);
                RectTransform brt = badge.GetComponent<RectTransform>();
                brt.anchorMin = new Vector2(1f, 0f);
                brt.anchorMax = new Vector2(1f, 0f);
                brt.pivot = new Vector2(1f, 0f);
                brt.anchoredPosition = new Vector2(-1f, 1f);
                float bw = Mathf.Clamp(size * 0.34f, 10f, 13f);
                brt.sizeDelta = new Vector2(bw, bw);
                Image bImg = badge.GetComponent<Image>();
                bImg.sprite = CK3DeJureNativeWindow.WhiteSprite;
                bImg.color = ColDeadBadgeBg;

                Text bTxt = CK3DeJureNativeWindow.CreateText(badge.transform, "殁", 6, CK3DeJureNativeWindow.ColCream, TextAnchor.MiddleCenter, FontStyle.Bold);
                RectTransform trt = bTxt.GetComponent<RectTransform>();
                trt.anchorMin = Vector2.zero;
                trt.anchorMax = Vector2.one;
                trt.offsetMin = Vector2.zero;
                trt.offsetMax = Vector2.zero;
            }

            // Clickable jump-to-live-actor wiring
            UnityAction clickAct = onClickOverride;
            if (clickAct == null && resolvedLive != null)
            {
                Actor capActor = resolvedLive;
                clickAct = () => JumpToLiveActor(capActor);
            }
            if (clickAct != null)
            {
                Button btn = frame.AddComponent<Button>();
                btn.targetGraphic = borderImg;
                ColorBlock cb = btn.colors;
                cb.normalColor = Color.white;
                cb.highlightedColor = new Color(1.25f, 1.20f, 1.02f, 1f);
                cb.pressedColor = new Color(0.85f, 0.82f, 0.72f, 1f);
                btn.colors = cb;
                btn.onClick.AddListener(clickAct);
            }

            return frame.GetComponent<RectTransform>();
        }

        private static void CreateColorSwatch(Transform parent, Color color, float w, float h)
        {
            GameObject outer = new GameObject("Swatch", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            outer.transform.SetParent(parent, false);
            Image bImg = outer.GetComponent<Image>();
            bImg.sprite = CK3DeJureNativeWindow.WhiteSprite;
            bImg.color = ColFlagBorder;
            LayoutElement le = outer.GetComponent<LayoutElement>();
            le.minWidth = w; le.preferredWidth = w;
            le.minHeight = h; le.preferredHeight = h;

            GameObject fill = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            fill.transform.SetParent(outer.transform, false);
            RectTransform frt = fill.GetComponent<RectTransform>();
            frt.anchorMin = Vector2.zero;
            frt.anchorMax = Vector2.one;
            frt.offsetMin = new Vector2(1f, 1f);
            frt.offsetMax = new Vector2(-1f, -1f);
            Image fImg = fill.GetComponent<Image>();
            fImg.sprite = CK3DeJureNativeWindow.WhiteSprite;
            fImg.color = color;
        }

        private static void CreateFlagBox(Transform parent, Kingdom liveK, long realmId, string realmName, string colorHex, int archStyle, int tier, float w = 22f, float h = 14f)
        {
            Sprite sp = (liveK != null && liveK.isAlive())
                ? CK3NationalFlagSystem.GetFlagSprite(liveK)
                : CK3NationalFlagSystem.GetFlagSpriteForRecord(realmId, realmName ?? string.Empty, colorHex ?? "C8A85A", archStyle, Math.Max(1, tier));

            GameObject frame = new GameObject("FlagFrame", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            frame.transform.SetParent(parent, false);
            Image fImg = frame.GetComponent<Image>();
            fImg.sprite = CK3DeJureNativeWindow.WhiteSprite;
            fImg.color = ColFlagBorder;
            LayoutElement le = frame.GetComponent<LayoutElement>();
            le.minWidth = w; le.preferredWidth = w;
            le.minHeight = h; le.preferredHeight = h;

            GameObject pic = new GameObject("FlagPic", typeof(RectTransform), typeof(Image));
            pic.transform.SetParent(frame.transform, false);
            RectTransform prt = pic.GetComponent<RectTransform>();
            prt.anchorMin = Vector2.zero;
            prt.anchorMax = Vector2.one;
            prt.offsetMin = new Vector2(1f, 1f);
            prt.offsetMax = new Vector2(-1f, -1f);
            Image pImg = pic.GetComponent<Image>();
            pImg.sprite = sp != null ? sp : CK3DeJureNativeWindow.WhiteSprite;
            pImg.color = sp != null ? Color.white : ParseHexColor(colorHex, CK3DeJureNativeWindow.ColGold);
        }

        private static void CreateFlagClickableRow(
            Transform parent, int rowIndex,
            Kingdom liveK, long realmId, string realmName, string colorHex, int archStyle, int tier,
            string leftText, string rightText, Color leftCol, Color rightCol, UnityAction onClick)
        {
            GameObject bg = new GameObject("FlagClickRow", typeof(RectTransform), typeof(Image), typeof(Button), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            bg.transform.SetParent(parent, false);
            Image img = bg.GetComponent<Image>();
            img.sprite = CK3DeJureNativeWindow.WhiteSprite;
            img.color = (rowIndex % 2 == 0) ? CK3DeJureNativeWindow.ColRowEven : CK3DeJureNativeWindow.ColRowOdd;
            bg.GetComponent<LayoutElement>().minHeight = 18f;

            Button btn = bg.GetComponent<Button>();
            btn.targetGraphic = img;
            ColorBlock cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.26f, 1.24f, 1.12f, 1f);
            cb.pressedColor = new Color(0.85f, 0.85f, 0.80f, 1f);
            btn.colors = cb;
            if (onClick != null) btn.onClick.AddListener(onClick);

            HorizontalLayoutGroup hlg = bg.GetComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(3, 4, 2, 2);
            hlg.spacing = 4f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            CreateFlagBox(bg.transform, liveK, realmId, realmName, colorHex, archStyle, tier, 22f, 14f);

            Text l = CK3DeJureNativeWindow.CreateText(bg.transform, leftText, 7, leftCol, TextAnchor.MiddleLeft);
            l.gameObject.AddComponent<LayoutElement>().flexibleWidth = 0.56f;

            Text r = CK3DeJureNativeWindow.CreateText(bg.transform, rightText, 6, rightCol, TextAnchor.MiddleRight);
            r.gameObject.AddComponent<LayoutElement>().flexibleWidth = 0.44f;
        }

        private static void RenderKingdomTwoColGrid(Transform parent, List<Kingdom> kingdoms, int fallbackStyle, string emptyHint)
        {
            RectTransform box = CK3DeJureNativeWindow.CreateNativeBox(parent, 4, 2);
            if (kingdoms == null || kingdoms.Count == 0)
            {
                CK3DeJureNativeWindow.CreateText(box, emptyHint, 7, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleLeft);
                return;
            }
            int lim = Math.Min(kingdoms.Count, 12);
            for (int i = 0; i < lim; i += 2)
            {
                RectTransform lCol, rCol;
                CreateTwoColRow(box, 3f, out lCol, out rCol, 0.5f, 0.5f);

                Kingdom k1 = kingdoms[i];
                if (k1 != null && k1.isAlive())
                {
                    Kingdom cap1 = k1;
                    CreateFlagClickableRow(lCol, i / 2, cap1, cap1.id, cap1.name, "C8A85A", fallbackStyle, 2,
                        cap1.name, string.Format("{0}城 · {1}人 ▸", cap1.countCities(), cap1.getPopulationPeople()),
                        CK3DeJureNativeWindow.ColCream, CK3DeJureNativeWindow.ColMuted,
                        () => JumpToKingdom(cap1));
                }

                if (i + 1 < lim)
                {
                    Kingdom k2 = kingdoms[i + 1];
                    if (k2 != null && k2.isAlive())
                    {
                        Kingdom cap2 = k2;
                        CreateFlagClickableRow(rCol, i / 2, cap2, cap2.id, cap2.name, "C8A85A", fallbackStyle, 2,
                            cap2.name, string.Format("{0}城 · {1}人 ▸", cap2.countCities(), cap2.getPopulationPeople()),
                            CK3DeJureNativeWindow.ColCream, CK3DeJureNativeWindow.ColMuted,
                            () => JumpToKingdom(cap2));
                    }
                }
            }
        }

        private static void RenderMetaEventsSection(Transform parent, ScrollWindow sw, string title, List<WanguoMetaEvent> events, string fallbackLine)
        {
            CK3DeJureNativeWindow.CreateFlankedSectionTitle(parent, title, "iconClock");
            RectTransform box = CK3DeJureNativeWindow.CreateNativeBox(parent, 4, 2);
            if (events == null || events.Count == 0)
            {
                CreateChronicleTextRow(box, 0, fallbackLine);
                return;
            }
            int shown = 0;
            for (int i = events.Count - 1; i >= 0 && shown < MaxEventsShown; i--)
            {
                WanguoMetaEvent ev = events[i];
                if (ev == null) continue;
                string txt = string.Format("<color=#D3B26A>第{0}年</color> [{1}] {2}", ev.Year,
                    Folio.Short(ev.Kind ?? "记事", 16), Folio.Short(ev.SummaryZh, 220));
                if (!EventLink(box, shown, txt, ev)) CreateChronicleTextRow(box, shown, txt);
                shown++;
            }
        }

        // ID spaces overlap. In particular a scribe, a language and a city may
        // all be numbered 17. Resolve the saved reference using the event kind.
        private static bool EventLink(Transform box, int row, string text, WanguoMetaEvent item)
        {
            long id = item.RelatedId;
            if (id <= 0 || World.world == null || World.world.map_stats == null) return false;
            string icon, target;
            UnityAction follow;
            switch (item.Kind)
            {
                case "创教": case "圣城": case "朝圣": case "施济": case "布道": case "教法议事":
                    City town = World.world.cities?.get(id);
                    if (town == null || town.data == null || !town.isAlive() || town.isRekt()) return false;
                    target = town.name;
                    icon = "iconCity";
                    follow = () => { if (World.world.cities?.get(id) == town) JumpToCity(town); };
                    break;
                case "译馆": case "异地互教":
                    Actor person = CK3DynastySystem.TryFindLiveActor(id);
                    if (person == null || person.data == null || World.world.units?.get(id) != person) return false;
                    target = person.getName();
                    icon = "iconKings";
                    follow = () => { if (World.world.units?.get(id) == person) JumpToLiveActor(person); };
                    break;
                case "刊本":
                    Language language = World.world.languages?.get(id);
                    if (language == null || language.data == null || !language.isAlive() || language.isRekt()) return false;
                    target = language.name;
                    icon = "iconBooks";
                    follow = () => { if (World.world.languages?.get(id) == language) OpenLanguage(language, true); };
                    break;
                case "供奉": case "教义改革": case "教规修订": case "继任":
                case "立文": case "书同文": case "文字改革": case "肇化":
                case "理念革新": case "传统革新": case "文化融合": case "同化": case "传习":
                    Kingdom kingdom = World.world.kingdoms?.get(id);
                    if (kingdom == null || kingdom.data == null || !kingdom.isAlive() || kingdom.isRekt()) return false;
                    target = kingdom.name;
                    icon = "iconKingdomList";
                    follow = () => { if (World.world.kingdoms?.get(id) == kingdom) JumpToKingdom(kingdom); };
                    break;
                default:
                    return false;
            }
            int token = folioRevision;
            MapStats map = World.world.map_stats;
            CK3DeJureNativeWindow.CreateClickableRow(box, row, icon, text, Folio.Short(target, 10) + " ▸",
                CK3DeJureNativeWindow.ColCream, CK3DeJureNativeWindow.ColGold, () =>
                {
                    if (token == folioRevision && box != null && box.gameObject.activeInHierarchy &&
                        World.world != null && ReferenceEquals(map, World.world.map_stats) && !SmoothLoader.isLoading())
                        follow();
                });
            return true;
        }

        private static void CreateChronicleTextRow(Transform parent, int rowIndex, string richText)
        {
            GameObject go = new GameObject("EvRow", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            Image bg = go.GetComponent<Image>();
            bg.sprite = CK3DeJureNativeWindow.WhiteSprite;
            bg.color = (rowIndex % 2 == 0) ? CK3DeJureNativeWindow.ColRowEven : CK3DeJureNativeWindow.ColRowOdd;
            go.GetComponent<LayoutElement>().minHeight = 14f;

            HorizontalLayoutGroup hlg = go.GetComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(4, 4, 2, 2);
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = false;

            CK3DeJureNativeWindow.CreateText(go.transform, richText, 7, CK3DeJureNativeWindow.ColCream, TextAnchor.MiddleLeft);
        }

        // =====================================================================
        // Precise Navigation Helpers
        // =====================================================================

        internal static void JumpToLiveActor(Actor actor)
        {
            if (actor == null || !actor.isAlive() || actor.isRekt()) return;
            ScrollWindow.hideAllEvent(false);
            if (World.world != null && World.world.move_camera != null)
            {
                World.world.move_camera.focusOn(actor.current_position);
            }
            SelectedUnit.select(actor);
            ScrollWindow.showWindow("unit");
        }

        private static void JumpToKingdom(Kingdom k)
        {
            if (k == null || !k.isAlive() || k.isRekt()) return;
            SelectedMetas.selected_kingdom = k;
            ScrollWindow.showWindow("kingdom");
        }

        internal static void JumpToCity(City c)
        {
            if (c == null || !c.isAlive() || c.isRekt()) return;
            if (World.world != null && World.world.move_camera != null)
            {
                World.world.move_camera.focusOn(c.city_center);
            }
            SelectedMetas.selected_city = c;
            ScrollWindow.showWindow("city");
        }

        private static void JumpToLanguage(Language l)
        {
            if (l == null || !l.isAlive() || l.isRekt()) return;
            SelectedMetas.selected_language = l;
            ScrollWindow.showWindow("language");
        }

        private static void JumpToClanInPlace(ClanWindow win, ScrollWindow sw, Clan targetClan)
        {
            if (targetClan == null || !targetClan.isAlive() || targetClan.isRekt()) return;
            SelectedMetas.selected_clan = targetClan;
            if (ScrollWindow.isCurrentWindow("clan") && win != null)
            {
                win.startShowingWindow();
                if (sw != null) sw.resetScroll();
            }
            else
            {
                ScrollWindow.showWindow("clan");
            }
        }

        private static void JumpToLanguageInPlace(LanguageWindow win, ScrollWindow sw, Language targetLang)
        {
            if (targetLang == null || !targetLang.isAlive() || targetLang.isRekt()) return;
            SelectedMetas.selected_language = targetLang;
            if (ScrollWindow.isCurrentWindow("language") && win != null)
            {
                win.startShowingWindow();
                if (sw != null) sw.resetScroll();
            }
            else
            {
                ScrollWindow.showWindow("language");
            }
        }

        private static Color ParseHexColor(string hex, Color fallback)
        {
            if (string.IsNullOrEmpty(hex)) return fallback;
            string clean = hex.StartsWith("#", StringComparison.Ordinal) ? hex : ("#" + hex);
            Color parsed;
            return ColorUtility.TryParseHtmlString(clean, out parsed) ? parsed : fallback;
        }
    }
}
