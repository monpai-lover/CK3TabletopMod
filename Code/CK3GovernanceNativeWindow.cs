using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace CK3TabletopMod
{
    /// <summary>
    /// Native WorldBox ScrollWindow ("ck3_governance") for CK3 Realm Institutions, Government Override,
    /// Crown Authority, Succession Law, 3D Architectural Style, De Jure Vassalage, and City Governance [F6].
    /// Reuses WorldBox's genuine stone ScrollWindow frame, KingdomBanner, UnitAvatarElement, and pixel UI assets!
    /// </summary>
    public static class CK3GovernanceNativeWindow
    {
        public const string WindowId = "ck3_governance";

        private static ScrollWindow _window;
        private static RectTransform _contentRoot;
        private static long _kingdomId = -1L;
        private static long _cityId = -1L;

        public static bool IsOpen
        {
            get { return _window != null && ScrollWindow.isCurrentWindow(WindowId); }
        }

        public static void Toggle(Kingdom preferredKingdom, City preferredCity = null)
        {
            if (IsOpen)
            {
                Close();
                return;
            }
            Kingdom k = ResolveKingdom(preferredKingdom);
            if (k == null)
            {
                if (TabletopControlUI.Instance != null)
                    TabletopControlUI.Instance.ShowToast(CK3InstitutionSystem.L("当前地图暂无文明王国可查看体制。", "No living kingdom to inspect."));
                return;
            }
            Open(k, preferredCity ?? k.capital);
        }

        public static void Open(Kingdom k, City c = null)
        {
            k = ResolveKingdom(k);
            if (k == null) return;
            _kingdomId = k.id;
            _cityId = (c != null && c.isAlive() && c.kingdom == k)
                ? c.id
                : (k.capital != null && k.capital.isAlive() ? k.capital.id : (k.cities != null && k.cities.Count > 0 ? k.cities[0].id : -1L));
            if (!EnsureWindowCreated()) return;
            RebuildContent(true);
            CK3DeJureNativeWindow.ShowWindowReliable(_window, WindowId);
            CK3DeJureNativeWindow.EnsureScrollHierarchyActive(_window, _contentRoot);
            if (_contentRoot != null)
            {
                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate(_contentRoot);
            }
        }

        public static void Close()
        {
            if (_window != null && ScrollWindow.isCurrentWindow(WindowId))
            {
                _window.clickHide();
            }
        }

        private static bool EnsureWindowCreated()
        {
            if (_window != null && _contentRoot != null) return true;
            _window = CK3DeJureNativeWindow.CreateNativeWindowShell(WindowId, "iconKings", out _contentRoot);
            return _window != null && _contentRoot != null;
        }

        private static Kingdom ResolveKingdom(Kingdom preferred)
        {
            if (preferred != null && preferred.isAlive() && preferred.isCiv() && !preferred.wild) return preferred;
            if (World.world == null || World.world.kingdoms == null) return null;
            if (_kingdomId > 0L)
            {
                Kingdom prev = World.world.kingdoms.get(_kingdomId);
                if (prev != null && prev.isAlive() && prev.isCiv() && !prev.wild) return prev;
            }
            NanoObject sel = SelectedObjects.getSelectedNanoObject();
            Kingdom sk = sel as Kingdom;
            if (sk == null && sel is City sc && sc.isAlive()) sk = sc.kingdom;
            if (sk != null && sk.isAlive() && sk.isCiv() && !sk.wild) return sk;

            Kingdom best = null;
            int bestC = -1;
            List<Kingdom> list = World.world.kingdoms.list;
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
            return best;
        }

        private static void ClearContent()
        {
            if (_contentRoot == null) return;
            for (int i = _contentRoot.childCount - 1; i >= 0; i--)
            {
                Object.Destroy(_contentRoot.GetChild(i).gameObject);
            }
        }

        private static void RebuildContent(bool resetScrollPos)
        {
            if (_window == null || _contentRoot == null || World.world == null || World.world.kingdoms == null) return;
            Kingdom k = World.world.kingdoms.get(_kingdomId);
            if (k == null || !k.isAlive()) { Close(); return; }
            KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
            if (info == null || info.Tier < 0) return;

            float savedScroll = (_window.scrollRect != null) ? _window.scrollRect.verticalNormalizedPosition : 1f;
            ClearContent();

            if (_window.titleText != null)
            {
                _window.titleText.text = CK3InstitutionSystem.GetRealmEffectiveTitleDisplay(k);
            }

            List<Kingdom> swornVassals = CK3TributarySystem.GetVassals(k);

            // =================================================================
            // 1. Vanilla KingdomWindow-Style Hero Block (Real Banner + 6 Stat Cells)
            // =================================================================
            RectTransform heroRow = CK3DeJureNativeWindow.CreateHRow(_contentRoot, 4f);
            heroRow.gameObject.AddComponent<LayoutElement>().minHeight = 50f;

            RectTransform leftCol = CK3DeJureNativeWindow.CreateVCol(heroRow, 3f, flexibleWidth: true);
            CK3DeJureNativeWindow.CreateCompactStatCell(leftCol, "iconCrown", CK3InstitutionSystem.TierLabel(info.Tier), CK3DeJureNativeWindow.ColGold);
            CK3DeJureNativeWindow.CreateCompactStatCell(leftCol, "iconCity",
                string.Format("{0}/{1}", info.DomainCount, CK3InstitutionSystem.GetDomainLimit(info)), CK3DeJureNativeWindow.ColCream);
            CK3DeJureNativeWindow.CreateCompactStatCell(leftCol, "iconPopulation", info.Pop.ToString(), CK3DeJureNativeWindow.ColCream);

            CK3DeJureNativeWindow.BuildCenterEmblemBox(heroRow, info.Tier, k);

            RectTransform rightCol = CK3DeJureNativeWindow.CreateVCol(heroRow, 3f, flexibleWidth: true);
            Color mandCol = info.Mandate >= 60 ? CK3DeJureNativeWindow.ColGreen : (info.Mandate >= 30 ? CK3DeJureNativeWindow.ColAmber : CK3DeJureNativeWindow.ColRed);
            CK3DeJureNativeWindow.CreateCompactStatCell(rightCol, "iconAge", info.Mandate + "/100", mandCol);
            CK3DeJureNativeWindow.CreateCompactStatCell(rightCol, "iconKings",
                swornVassals.Count + CK3InstitutionSystem.L("封臣", "V"), CK3DeJureNativeWindow.ColOrange);
            CK3DeJureNativeWindow.CreateCompactStatCell(rightCol, "iconKingdomList",
                string.Format("{0}公{1}王{2}帝", info.HeldDuchies, info.HeldKingdoms, info.HeldEmpires), CK3DeJureNativeWindow.ColCream);

            // =================================================================
            // 2. Pill Banner (Gov + Ruler) & Mandate Progress Bar
            // =================================================================
            string rulerTxt = (k.hasKing() && k.king != null && !k.king.isRekt()) ? k.king.getName() : CK3InstitutionSystem.L("摄政空位", "Regency");
            CK3DeJureNativeWindow.CreatePillBanner(_contentRoot,
                string.Format("{0} · {1} {2}",
                    CK3InstitutionSystem.GovLabel(info.Gov), rulerTxt,
                    info.GovManual ? CK3InstitutionSystem.L("[手动]", "[Lock]") : CK3InstitutionSystem.L("[自动]", "[Auto]")),
                "iconKings", "iconKingdom", CK3DeJureNativeWindow.ColOrange);

            RectTransform mandBox = CK3DeJureNativeWindow.CreateNativeBox(_contentRoot, 4, 3);
            CK3DeJureNativeWindow.CreateStatRow(mandBox, 0, CK3InstitutionSystem.L("天命 / 合法性", "Mandate"), info.Mandate + " / 100", mandCol, "iconAge");
            CK3DeJureNativeWindow.CreateProgressBar(mandBox, info.Mandate / 100f, mandCol);
            DeJureTitle coreHeg = CK3InstitutionSystem.GetDeJureHegemony(info.CoreHegemony);
            CK3DeJureNativeWindow.CreateStatRow(mandBox, 1, CK3InstitutionSystem.L("法理实控", "De Jure Held"),
                string.Format("{0}公 {1}王 {2}帝 {3}霸", info.HeldDuchies, info.HeldKingdoms, info.HeldEmpires, info.HeldHegemonies),
                CK3DeJureNativeWindow.ColGold, "iconKingdomList");
            if (coreHeg != null && coreHeg.Named)
            {
                CK3DeJureNativeWindow.CreateClickableRow(mandBox, 2, "iconCrown",
                    CK3InstitutionSystem.L("核心霸权", "Core Hegemony"), coreHeg.Display,
                    CK3DeJureNativeWindow.ColMuted, CK3DeJureNativeWindow.ColGold,
                    () => CK3DeJureNativeWindow.Open(CK3InstitutionSystem.TierHegemony, info.CoreHegemony, k));
            }

            // =================================================================
            // 2B. Realm Primary Title Switching & Create/Usurp Titles (CK3 NTitle!)
            // =================================================================
            List<TitleListItem> heldTitles = CK3InstitutionSystem.GetHeldTitlesForKingdom(k);
            List<TitleListItem> availTitles = CK3InstitutionSystem.GetCreatableOrUsurpableTitlesForKingdom(k);
            CK3DeJureNativeWindow.CreateFlankedSectionTitle(_contentRoot,
                string.Format("{0} ({1})", CK3InstitutionSystem.L("头衔管理 · 切换主头衔/创立", "Titles · Primary & Create"), heldTitles.Count),
                "iconCrown");
            RectTransform titleBox = CK3DeJureNativeWindow.CreateNativeBox(_contentRoot, 4, 3);

            string curPrimaryTxt = CK3InstitutionSystem.GetRealmEffectiveTitleDisplay(k);
            CK3DeJureNativeWindow.CreateStatRow(titleBox, 0, CK3InstitutionSystem.L("当前主头衔", "Primary Title"),
                curPrimaryTxt + " [" + CK3InstitutionSystem.TierLabel(info.Tier) + "]", CK3DeJureNativeWindow.ColGold, "iconCrown");

            int maxShowHeld = Mathf.Min(heldTitles.Count, 8);
            for (int ti = 0; ti < maxShowHeld; ti++)
            {
                TitleListItem item = heldTitles[ti];
                int tTier = item.Tier;
                int tIdx = item.Index;
                RectTransform tRow = CK3DeJureNativeWindow.CreateHRow(titleBox, 3f);
                string tag = item.IsPrimary ? CK3InstitutionSystem.L("[主] ", "[P] ") : "";
                Button openBtn = CK3DeJureNativeWindow.CreateButton(tRow, tag + item.Display, 0f, 15f, () =>
                {
                    CK3DeJureNativeWindow.Open(tTier, tIdx, k);
                }, flexibleWidth: true);
                if (item.IsPrimary)
                {
                    Image bi = openBtn.GetComponent<Image>();
                    if (bi != null) bi.color = CK3DeJureNativeWindow.ColBtnActiveTint;
                }
                else if (item.CanMakePrimary)
                {
                    CK3DeJureNativeWindow.CreateButton(tRow, CK3InstitutionSystem.L("设为主", "Primary"), 42f, 15f, () =>
                    {
                        string pMsg;
                        CK3InstitutionSystem.SetPrimaryTitle(k, tTier, tIdx, out pMsg);
                        if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(pMsg);
                        RebuildContent(false);
                    });
                }
            }
            if (heldTitles.Count == 0)
            {
                CK3DeJureNativeWindow.CreateText(titleBox, CK3InstitutionSystem.L("暂未直接持有公国及以上法理头衔。", "No duchy+ titles held yet."),
                    7, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleCenter);
            }

            if (availTitles.Count > 0)
            {
                CK3DeJureNativeWindow.CreateText(titleBox,
                    string.Format("{0} ({1}):", CK3InstitutionSystem.L("可创立 / 可篡夺头衔", "Available to Create / Usurp"), availTitles.Count),
                    7, CK3DeJureNativeWindow.ColGreen, TextAnchor.MiddleLeft, FontStyle.Bold);
                int maxAvail = Mathf.Min(availTitles.Count, 6);
                for (int ai = 0; ai < maxAvail; ai++)
                {
                    TitleListItem item = availTitles[ai];
                    int aTier = item.Tier;
                    int aIdx = item.Index;
                    bool isCreate = item.CanCreate;
                    RectTransform aRow = CK3DeJureNativeWindow.CreateHRow(titleBox, 3f);
                    CK3DeJureNativeWindow.CreateButton(aRow, string.Format("{0} ({1}%)", item.Display, item.ControlPercent), 0f, 15f, () =>
                    {
                        CK3DeJureNativeWindow.Open(aTier, aIdx, k);
                    }, flexibleWidth: true);
                    CK3DeJureNativeWindow.CreateToggleButton(aRow, isCreate ? CK3InstitutionSystem.L("创立", "Create") : CK3InstitutionSystem.L("篡夺", "Usurp"),
                        true, 15f, () =>
                        {
                            string aMsg;
                            if (isCreate) CK3InstitutionSystem.CreateDeJureTitle(k, aTier, aIdx, out aMsg);
                            else CK3InstitutionSystem.UsurpDeJureTitle(k, aTier, aIdx, out aMsg);
                            if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(aMsg);
                            RebuildContent(false);
                        }, width: 38f, flexibleWidth: false);
                }
            }

            // =================================================================
            // 3. Government Override (政体切换 · 上帝干预)
            // =================================================================
            CK3DeJureNativeWindow.CreateFlankedSectionTitle(_contentRoot, CK3InstitutionSystem.L("政体制度 (上帝干预)", "Government Regime"), "iconKingdomList");
            RectTransform govBox = CK3DeJureNativeWindow.CreateNativeBox(_contentRoot, 4, 3);

            RectTransform gRow1 = CK3DeJureNativeWindow.CreateHRow(govBox, 3f);
            AddGovBtn(gRow1, k, info, CK3InstitutionSystem.GovTribal);
            AddGovBtn(gRow1, k, info, CK3InstitutionSystem.GovNomad);
            AddGovBtn(gRow1, k, info, CK3InstitutionSystem.GovFeudal);
            AddGovBtn(gRow1, k, info, CK3InstitutionSystem.GovClan);

            RectTransform gRow2 = CK3DeJureNativeWindow.CreateHRow(govBox, 3f);
            AddGovBtn(gRow2, k, info, CK3InstitutionSystem.GovRepublic);
            AddGovBtn(gRow2, k, info, CK3InstitutionSystem.GovAdministrative);
            AddGovBtn(gRow2, k, info, CK3InstitutionSystem.GovCelestial);
            if (info.GovManual)
            {
                CK3DeJureNativeWindow.CreateButton(gRow2, CK3InstitutionSystem.L("恢复自动", "Auto"), 0f, 16f, () =>
                {
                    CK3InstitutionSystem.GodRestoreAutoGov(k);
                    RebuildContent(false);
                }, flexibleWidth: true);
            }

            // Crown Authority Lv.0..3
            RectTransform authRow = CK3DeJureNativeWindow.CreateHRow(govBox, 3f);
            CK3DeJureNativeWindow.CreateText(authRow, CK3InstitutionSystem.L("王权集权:", "Authority:"), 7, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleLeft, FontStyle.Normal, 44f);
            for (int a = 0; a <= 3; a++)
            {
                int lv = a;
                CK3DeJureNativeWindow.CreateToggleButton(authRow, "Lv." + lv, info.CrownAuth == lv, 16f, () =>
                {
                    CK3InstitutionSystem.GodSetCrownAuthority(k, lv);
                    RebuildContent(false);
                });
            }

            int curArch = CK3InstitutionSystem.GetKingdomArchStyle(k);
            CK3DeJureNativeWindow.CreateClickableRow(govBox, 0, "iconArrowMetaRight",
                CK3InstitutionSystem.L("3D 建筑风格 (点此切换)", "3D Arch Style"),
                CK3InstitutionSystem.ArchLabel(curArch),
                CK3DeJureNativeWindow.ColMuted, CK3DeJureNativeWindow.ColGold,
                () =>
                {
                    CK3InstitutionSystem.GodSetArchStyle(k, (curArch + 1) % CK3InstitutionSystem.ArchStyleCount);
                    RebuildContent(false);
                });

            // T2: 3-Tier Policing Law Card (乡里自治 / 王室巡警 / 保甲连坐)
            int curPol = CK3UprisingEventSystem.GetPolicingLaw(k);
            CK3WanguoTheme.CreateFadingRule(govBox);
            CK3DeJureNativeWindow.CreateStatRow(govBox, 0,
                CK3InstitutionSystem.L("治安律法", "Policing Law"),
                CK3UprisingEventSystem.PolicingLawLabel(curPol) + " · " + CK3UprisingEventSystem.PolicingLawDesc(curPol),
                CK3DeJureNativeWindow.ColCream, "iconCity");
            RectTransform polRow = CK3DeJureNativeWindow.CreateHRow(govBox, 3f);
            for (int pl = 0; pl < 3; pl++)
            {
                int lawId = pl;
                CK3DeJureNativeWindow.CreateToggleButton(polRow, CK3UprisingEventSystem.PolicingLawLabel(lawId), curPol == lawId, 15f, () =>
                {
                    string pm;
                    CK3UprisingEventSystem.SetPolicingLaw(k, lawId, out pm);
                    if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(pm)) TabletopControlUI.Instance.ShowToast(pm);
                    RebuildContent(false);
                });
            }

            // #259: 3-Tier Ethnic Policy Card (怀柔融汇 / 羁縻自治 / 迁民同化)
            int curEthPol = CK3WanguoMetaSystem.GetEthnicPolicy(k);
            CK3WanguoTheme.CreateFadingRule(govBox);
            CK3DeJureNativeWindow.CreateStatRow(govBox, 1,
                CK3InstitutionSystem.L("民族政策", "Ethnic Policy"),
                CK3WanguoMetaSystem.GetEthnicPolicyLabelZh(curEthPol),
                CK3DeJureNativeWindow.ColGold, "iconPopulation");
            CK3DeJureNativeWindow.CreateText(govBox, CK3WanguoMetaSystem.GetEthnicPolicyEffectZh(curEthPol),
                6, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleLeft);
            RectTransform ethPolRow = CK3DeJureNativeWindow.CreateHRow(govBox, 3f);
            for (int ep = 0; ep < 3; ep++)
            {
                int capEp = ep;
                CK3DeJureNativeWindow.CreateToggleButton(ethPolRow, CK3WanguoMetaSystem.GetEthnicPolicyLabelZh(capEp), curEthPol == capEp, 15f, () =>
                {
                    string em;
                    CK3WanguoMetaSystem.SetEthnicPolicy(k, capEp, out em);
                    if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(em)) TabletopControlUI.Instance.ShowToast(em);
                    RebuildContent(false);
                });
            }

            // =================================================================
            // 3B. #259 Full 8-Succession-Law Matrix, Heir Line & Designated Heir
            // =================================================================
            SuccessionPreviewResult succPrev = CK3SuccessionPatches.ComputeSuccessionPreview(k, 3);
            CK3DeJureNativeWindow.CreateFlankedSectionTitle(_contentRoot,
                string.Format("{0} · {1}", CK3InstitutionSystem.L("继承法与储君顺位", "Succession & Heirs"), succPrev.LawNameZh),
                "iconCrown");
            RectTransform succBox = CK3DeJureNativeWindow.CreateNativeBox(_contentRoot, 4, 3);

            // 2x4 Grid of all 8 Succession Laws
            RectTransform sRow1 = CK3DeJureNativeWindow.CreateHRow(succBox, 2f);
            for (int sl = 0; sl < 4; sl++)
            {
                int capSl = sl;
                CK3DeJureNativeWindow.CreateToggleButton(sRow1, CK3InstitutionSystem.SuccLabel(capSl), info.SuccLaw == capSl, 16f, () =>
                {
                    CK3InstitutionSystem.GodSetSuccessionLaw(k, capSl);
                    RebuildContent(false);
                });
            }
            RectTransform sRow2 = CK3DeJureNativeWindow.CreateHRow(succBox, 2f);
            for (int sl = 4; sl < CK3InstitutionSystem.SuccLawCount; sl++)
            {
                int capSl = sl;
                CK3DeJureNativeWindow.CreateToggleButton(sRow2, CK3InstitutionSystem.SuccLabel(capSl), info.SuccLaw == capSl, 16f, () =>
                {
                    CK3InstitutionSystem.GodSetSuccessionLaw(k, capSl);
                    RebuildContent(false);
                });
            }

            // Rule & Effect summary + Partition forecast
            CK3DeJureNativeWindow.CreateText(succBox, succPrev.RuleDescZh, 6, CK3DeJureNativeWindow.ColCream, TextAnchor.MiddleLeft);
            CK3DeJureNativeWindow.CreateText(succBox, succPrev.EffectBuffZh, 6, CK3DeJureNativeWindow.ColGold, TextAnchor.MiddleLeft, FontStyle.Bold);
            string partTxt = succPrev.WillPartition
                ? string.Format("⚠ 警告：当前继承将分出 {0} 座城邑（{1}）", succPrev.PartitionCityCount,
                    (info.CrownAuth == 1 && info.SuccLaw == CK3InstitutionSystem.SuccPartition) || info.SuccLaw == CK3InstitutionSystem.SuccKurultai
                        ? "分封为世袭封臣" : "独立裂土建国")
                : "✓ 完整承继，无领土裂分风险";
            CK3DeJureNativeWindow.CreateText(succBox, partTxt, 6,
                succPrev.WillPartition ? CK3DeJureNativeWindow.ColAmber : CK3DeJureNativeWindow.ColGreen,
                TextAnchor.MiddleLeft, FontStyle.Bold);

            // Top-3 Heir Candidates with [钦定] & [定位]
            if (succPrev.Candidates == null || succPrev.Candidates.Count == 0)
            {
                CK3DeJureNativeWindow.CreateText(succBox, "当前暂无合资格法定候选继承人。", 6, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleCenter);
            }
            else
            {
                for (int hi = 0; hi < succPrev.Candidates.Count && hi < 3; hi++)
                {
                    HeirCandidateInfo cand = succPrev.Candidates[hi];
                    if (cand == null) continue;
                    RectTransform cCard = CK3DeJureNativeWindow.CreateNativeBox(succBox, 3, 1);
                    RectTransform cTop = CK3DeJureNativeWindow.CreateHRow(cCard, 3f);
                    int age = (cand.Actor != null && cand.Actor.isAlive()) ? cand.Actor.getAge() : 0;
                    string rankTag = string.Format("#{0} {1} ({2}岁){3}",
                        cand.Rank, cand.Name, age, cand.IsDesignated ? " [钦定]" : string.Empty);
                    CK3DeJureNativeWindow.CreateText(cTop, rankTag, 7,
                        hi == 0 ? CK3DeJureNativeWindow.ColGold : CK3DeJureNativeWindow.ColCream,
                        TextAnchor.MiddleLeft, FontStyle.Bold).gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

                    Actor capActor = cand.Actor;
                    bool alreadyDesig = cand.IsDesignated;
                    CK3DeJureNativeWindow.CreateToggleButton(cTop, alreadyDesig ? "取消钦定" : "钦定储君", alreadyDesig, 14f, () =>
                    {
                        string dm;
                        CK3SuccessionPatches.TrySetDesignatedHeir(k, alreadyDesig ? null : capActor, out dm);
                        if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(dm)) TabletopControlUI.Instance.ShowToast(dm);
                        RebuildContent(false);
                    }, width: 42f, flexibleWidth: false);

                    if (capActor != null && capActor.isAlive())
                    {
                        CK3DeJureNativeWindow.CreateButton(cTop, "定位", 24f, 14f, () =>
                        {
                            CK3MetaWideWindowPatches.JumpToLiveActor(capActor);
                        });
                    }

                    int inhCities = cand.InheritedCities != null ? cand.InheritedCities.Count : 0;
                    CK3DeJureNativeWindow.CreateText(cCard,
                        string.Format("顺位依据：{0} · 预计承继 {1} 城", cand.ReasonZh, inhCities),
                        6, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleLeft);
                }
            }

            // Quick shortcut to Succession Preview Map Mode
            CK3DeJureNativeWindow.CreateIconTextButton(succBox, "iconKingdomList",
                CK3InstitutionSystem.L("◆ 切换至继承分割预览图层", "◆ Succession Map Preview"),
                0f, 17f, () =>
                {
                    SelectedMetas.selected_kingdom = k;
                    if (CK3InstitutionSystem.ActiveCustomMode != CustomMapMode.SuccessionPreview)
                        CK3InstitutionSystem.ToggleSuccessionPreviewMode();
                    Close();
                }, flexibleWidth: true, activeHighlight: CK3InstitutionSystem.ActiveCustomMode == CustomMapMode.SuccessionPreview);

            // T2: 4 Feudal Factions Live Power Meter (vs 80% Ultimatum Threshold)
            List<FeudalFactionInfo> factions = CK3TributarySystem.EvaluateFactionsForLiege(k);
            if (factions.Count > 0)
            {
                CK3DeJureNativeWindow.CreateFlankedSectionTitle(_contentRoot,
                    string.Format("{0} ({1})", CK3InstitutionSystem.L("国内封建派系 (≥80% 发通牒)", "Feudal Factions"), factions.Count),
                    "iconWar");
                RectTransform facBox = CK3DeJureNativeWindow.CreateNativeBox(_contentRoot, 4, 3);
                for (int fi = 0; fi < factions.Count; fi++)
                {
                    FeudalFactionInfo f = factions[fi];
                    int pct = Mathf.RoundToInt(f.PowerRatio * 100f);
                    Color fc = f.PowerRatio >= CK3TributarySystem.FactionUltimatumThreshold ? CK3DeJureNativeWindow.ColRed
                             : (f.PowerRatio >= 0.50f ? CK3DeJureNativeWindow.ColAmber : CK3DeJureNativeWindow.ColCream);
                    CK3DeJureNativeWindow.CreateStatRow(facBox, fi % 2,
                        string.Format("⚑ {0}（首领：{1} · {2}家）", f.NameZh, f.LeaderName, f.MemberIds.Count),
                        string.Format("兵力 {0}/{1} ({2}%)", f.TotalWarriors, Mathf.Max(1, f.LiegeWarriors), pct),
                        fc, "iconWar");
                    CK3DeJureNativeWindow.CreateProgressBar(facBox, Mathf.Clamp01(f.PowerRatio), fc);
                }
            }

            // =================================================================
            // 4. Suzerainty, Vassals & De Jure Actions (法理封臣外交)
            // =================================================================
            CK3DeJureNativeWindow.CreateFlankedSectionTitle(_contentRoot, CK3InstitutionSystem.L("法理宗主与封臣", "Suzerainty & Vassals"), "iconKings");
            RectTransform vasBox = CK3DeJureNativeWindow.CreateNativeBox(_contentRoot, 4, 3);

            Kingdom suzerain = CK3TributarySystem.GetHegemon(k);
            if (suzerain != null)
            {
                bool reb = CK3TributarySystem.IsRebellingAgainstLiege(k);
                string kindLbl = CK3TributarySystem.GetVassalKindLabel(k);
                string seatTxt = CK3TributarySystem.HasCouncilSeat(k) ? CK3InstitutionSystem.L(" · 议席", " · Council") : string.Empty;
                CK3DeJureNativeWindow.CreateClickableRow(vasBox, 0, "iconCrown",
                    CK3InstitutionSystem.L("效忠宗主 (点此查看宗主)", "Sworn Liege"),
                    suzerain.name + " [" + kindLbl + seatTxt + (reb ? "·叛乱" : "") + "]",
                    CK3DeJureNativeWindow.ColMuted, reb ? CK3DeJureNativeWindow.ColRed : CK3DeJureNativeWindow.ColGold,
                    () => Open(suzerain, suzerain.capital));
                RectTransform vActRow = CK3DeJureNativeWindow.CreateHRow(vasBox, 3f);
                CK3DeJureNativeWindow.CreateButton(vActRow, CK3InstitutionSystem.L("扮演此封臣", "Play Vassal"), 0f, 16f, () =>
                {
                    CK3LordPlaySystem.AssumeControlOfKingdom(k);
                }, flexibleWidth: true);
                if (!reb)
                {
                    CK3DeJureNativeWindow.CreateButton(vActRow, CK3InstitutionSystem.L("起兵独立", "Indep War"), 0f, 16f, () =>
                    {
                        string wMsg;
                        CK3TributarySystem.TryStartVassalWar(k, CK3TributarySystem.FeudalWarIndependence, true, out wMsg);
                        if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(wMsg)) TabletopControlUI.Instance.ShowToast(wMsg);
                        RebuildContent(false);
                    }, flexibleWidth: true);
                }
                CK3DeJureNativeWindow.CreateButton(vasBox, CK3InstitutionSystem.L("神权解除臣属", "Force Release"), 0f, 15f, () =>
                {
                    CK3TributarySystem.GodReleaseTributary(k);
                    RebuildContent(false);
                }, flexibleWidth: true);
            }
            else
            {
                RectTransform vTopRow = CK3DeJureNativeWindow.CreateHRow(vasBox, 4f);
                CK3DeJureNativeWindow.CreateText(vTopRow,
                    string.Format("{0}: {1}", CK3InstitutionSystem.L("旗下封臣数", "Sworn Vassals"), swornVassals.Count),
                    7, CK3DeJureNativeWindow.ColCream, TextAnchor.MiddleLeft).gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                CK3DeJureNativeWindow.CreateIconTextButton(vTopRow, "iconCrown", CK3InstitutionSystem.L("劝降邻国", "Vassalize"), 54f, 17f, () =>
                {
                    Kingdom cand = FindBestVassalCandidate(k);
                    string msg;
                    if (cand != null)
                    {
                        CK3TributarySystem.TryDiplomaticVassalize(k, cand, out msg);
                        if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(msg);
                        RebuildContent(false);
                    }
                    else if (TabletopControlUI.Instance != null)
                    {
                        TabletopControlUI.Instance.ShowToast(CK3InstitutionSystem.L("暂无低于本国头衔等级的独立邻国可劝降！", "No lower-tier independent realm available!"));
                    }
                });

                for (int vi = 0; vi < swornVassals.Count; vi++)
                {
                    Kingdom vk = swornVassals[vi];
                    bool vReb = CK3TributarySystem.IsRebellingAgainstLiege(vk);
                    string vTag = vReb ? " [叛乱]" : (CK3TributarySystem.HasCouncilSeat(vk) ? " [议席]" : (" [" + CK3TributarySystem.GetVassalKindLabel(vk) + "]"));
                    RectTransform vRow = CK3DeJureNativeWindow.CreateHRow(vasBox, 3f);
                    CK3DeJureNativeWindow.CreateButton(vRow,
                        vk.name + vTag,
                        0f, 15f,
                        () => Open(vk, vk.capital), flexibleWidth: true);
                    CK3DeJureNativeWindow.CreateButton(vRow,
                        CK3InstitutionSystem.L("扮演", "Play"),
                        28f, 15f,
                        () => CK3LordPlaySystem.AssumeControlOfKingdom(vk));
                    CK3DeJureNativeWindow.CreateButton(vRow,
                        CK3InstitutionSystem.L("收回", "Rev"),
                        28f, 15f,
                        () =>
                        {
                            string rMsg;
                            CK3TributarySystem.TryReclaimVassalLand(k, vk, out rMsg);
                            if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(rMsg))
                                TabletopControlUI.Instance.ShowToast(rMsg);
                            RebuildContent(false);
                        });
                    CK3DeJureNativeWindow.CreateButton(vRow,
                        CK3InstitutionSystem.L("释放", "Rel"),
                        28f, 15f,
                        () =>
                        {
                            CK3TributarySystem.GodReleaseTributary(vk);
                            RebuildContent(false);
                        });
                }
            }

            CK3DeJureNativeWindow.CreateIconTextButton(vasBox, "iconKingdomList",
                CK3InstitutionSystem.L("重算地图五级法理 (伯/公/王/帝/霸)", "Recalculate 5-Tier De Jure Map"),
                0f, 17f, () =>
                {
                    CK3InstitutionSystem.RegenerateDeJureNow();
                    if (TabletopControlUI.Instance != null)
                        TabletopControlUI.Instance.ShowToast(CK3InstitutionSystem.L("已重算全图五级法理（伯/公/王/帝/霸）！", "Recalculated 5-tier De Jure map!"));
                    RebuildContent(false);
                }, flexibleWidth: true);

            RectTransform extraRow = CK3DeJureNativeWindow.CreateHRow(vasBox, 3f);
            CK3DeJureNativeWindow.CreateIconTextButton(extraRow, "iconCity",
                CK3InstitutionSystem.L("内政", "Affairs"),
                0f, 17f, () => CK3InternalAffairsNativeWindow.Open(k), flexibleWidth: true, activeHighlight: true);
            CK3DeJureNativeWindow.CreateIconTextButton(extraRow, "iconCrown",
                CK3InstitutionSystem.L("头衔总管", "Titles"),
                0f, 17f, () => CK3TitleManagerNativeWindow.Open(k), flexibleWidth: true, activeHighlight: true);
            CK3DeJureNativeWindow.CreateIconTextButton(extraRow, "iconAlliance",
                CK3InstitutionSystem.L("君主外交", "Diplo"),
                0f, 17f, () => CK3DiplomacyNativeWindow.OpenForKingdomWindow(k), flexibleWidth: true, activeHighlight: true);

            RectTransform extraRow2 = CK3DeJureNativeWindow.CreateHRow(vasBox, 3f);
            CK3DeJureNativeWindow.CreateIconTextButton(extraRow2, "iconClock",
                CK3InstitutionSystem.L("帝国史册", "Chronicle"),
                0f, 17f, () => CK3EncyclopediaNativeWindow.Open(k.id), flexibleWidth: true, activeHighlight: true);
            CK3DeJureNativeWindow.CreateIconTextButton(extraRow2, "iconKingdomList",
                CK3InstitutionSystem.L("地图选国", "Pick"),
                0f, 17f, () =>
                {
                    Kingdom prev = k;
                    CK3MapPickerSystem.BeginPickKingdom(
                        CK3InstitutionSystem.L("选择要治理的王国", "Pick Realm"),
                        (picked) => Open(picked, picked.capital),
                        () => Open(prev, prev.capital));
                }, flexibleWidth: true);
            CK3DeJureNativeWindow.CreateIconTextButton(extraRow2, "iconWar",
                CK3InstitutionSystem.L("查探起义", "Uprising"),
                0f, 17f, () =>
                {
                    string um;
                    CK3UprisingEventSystem.TriggerCheckNow(k, out um);
                    if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(um))
                        TabletopControlUI.Instance.ShowToast(um);
                }, flexibleWidth: true);

            RectTransform extraRow3 = CK3DeJureNativeWindow.CreateHRow(vasBox, 3f);
            CK3DeJureNativeWindow.CreateIconTextButton(extraRow3, "iconCrown",
                CK3InstitutionSystem.L("天下大势", "Grand"),
                0f, 17f, () => CK3GrandStrategyNativeWindow.Open(k, 0), flexibleWidth: true, activeHighlight: true);
            bool isSuccPrev = CK3InstitutionSystem.ActiveCustomMode == CustomMapMode.SuccessionPreview;
            CK3DeJureNativeWindow.CreateToggleButton(extraRow3,
                isSuccPrev ? CK3InstitutionSystem.L("退出继承图", "Exit Succ") : CK3InstitutionSystem.L("🗺 继承预览", "Succession"),
                isSuccPrev, 17f, () =>
                {
                    CK3InstitutionSystem.ToggleSuccessionPreviewMode();
                    RebuildContent(false);
                });
            bool isSilkMode = CK3InstitutionSystem.ActiveCustomMode == CustomMapMode.SilkRoadWonders;
            CK3DeJureNativeWindow.CreateToggleButton(extraRow3,
                isSilkMode ? CK3InstitutionSystem.L("退出丝路图", "Exit Silk") : CK3InstitutionSystem.L("🐪 丝路奇观", "Silk Road"),
                isSilkMode, 17f, () =>
                {
                    CK3InstitutionSystem.ToggleSilkRoadMode();
                    RebuildContent(false);
                });

            // Dynamic City Cap Cycle: Over-Domain Release <-> Under-Cap Reclaim (driven by native Kingdom.getMaxCities()!)
            int domLimit = k.getMaxCities();
            int curCities = k.countCities();
            int excess = curCities - domLimit;
            if (excess > 0)
            {
                CK3DeJureNativeWindow.CreateIconTextButton(vasBox, "iconCrown",
                    string.Format(CK3InstitutionSystem.L("分封超额直辖 ({0}/{1} · 超{2}城 → 放封臣)", "Release Excess ({0}/{1} → Vassals)"), curCities, domLimit, excess),
                    0f, 17f, () =>
                    {
                        string rMsg;
                        CK3TributarySystem.ReleaseExcessDomainAsVassals(k, 32, out rMsg);
                        if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(rMsg))
                            TabletopControlUI.Instance.ShowToast(rMsg);
                        RebuildContent(false);
                    }, flexibleWidth: true, activeHighlight: true);
            }
            else if (excess < 0 && swornVassals.Count > 0)
            {
                CK3DeJureNativeWindow.CreateIconTextButton(vasBox, "iconKings",
                    string.Format(CK3InstitutionSystem.L("收回封臣领地 ({0}/{1} · 空余{2}城)", "Reclaim Vassal ({0}/{1})"), curCities, domLimit, -excess),
                    0f, 17f, () =>
                    {
                        string rMsg;
                        CK3TributarySystem.TryReclaimVassalLand(k, null, out rMsg);
                        if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(rMsg))
                            TabletopControlUI.Instance.ShowToast(rMsg);
                        RebuildContent(false);
                    }, flexibleWidth: true, activeHighlight: true);
            }

            RectTransform vCfgRow = CK3DeJureNativeWindow.CreateHRow(vasBox, 3f);
            CK3DeJureNativeWindow.CreateToggleButton(vCfgRow,
                CK3InstitutionSystem.L("自动放封臣: ", "Auto Vassal: ") + (CK3TributarySystem.AutoReleaseExcessVassals ? "开" : "关"),
                CK3TributarySystem.AutoReleaseExcessVassals, 16f, () =>
                {
                    CK3TributarySystem.AutoReleaseExcessVassals = !CK3TributarySystem.AutoReleaseExcessVassals;
                    RebuildContent(false);
                });
            bool isExp = CK3TributarySystem.ExpandedRealmIds.Contains(k.id);
            bool isCityExp = CK3TributarySystem.ExpandedCityKingdomIds.Contains(k.id);
            if (swornVassals.Count > 0)
            {
                CK3DeJureNativeWindow.CreateToggleButton(vCfgRow,
                    isExp ? CK3InstitutionSystem.L("收起封臣", "Collapse") : CK3InstitutionSystem.L("展开封臣", "Vassals"),
                    isExp, 16f, () =>
                    {
                        if (isExp) CK3TributarySystem.ExpandedRealmIds.Remove(k.id);
                        else CK3TributarySystem.ExpandedRealmIds.Add(k.id);
                        CK3InstitutionSystem.NotifyExternalStateChanged();
                        RebuildContent(false);
                    });
            }
            if (k.countCities() >= 2)
            {
                CK3DeJureNativeWindow.CreateToggleButton(vCfgRow,
                    isCityExp ? CK3InstitutionSystem.L("收起直辖", "Fold Dom") : CK3InstitutionSystem.L("直辖领地", "Domain"),
                    isCityExp, 16f, () =>
                    {
                        if (isCityExp) CK3TributarySystem.ExpandedCityKingdomIds.Remove(k.id);
                        else
                        {
                            Kingdom top = CK3TributarySystem.GetTopSovereign(k);
                            if (top != null && top != k) CK3TributarySystem.ExpandedRealmIds.Add(top.id);
                            CK3TributarySystem.ExpandedCityKingdomIds.Add(k.id);
                        }
                        CK3InstitutionSystem.NotifyExternalStateChanged();
                        RebuildContent(false);
                    });
            }

            // =================================================================
            // 5. City Province Specialization & Governor / Fief Actions (城邑治理)
            // =================================================================
            City city = ResolveSelectedCity(k);
            if (city != null && city.isAlive())
            {
                int provType = CK3InstitutionSystem.GetCityProvType(city);
                int fiefMode = CK3InstitutionSystem.GetCityFiefMode(city);
                CK3DeJureNativeWindow.CreateFlankedSectionTitle(_contentRoot,
                    string.Format("{0}: {1}", CK3InstitutionSystem.L("城邑治理", "City"), city.name),
                    "iconCity");
                RectTransform cityBox = CK3DeJureNativeWindow.CreateNativeBox(_contentRoot, 4, 3);

                CK3DeJureNativeWindow.CreateStatRow(cityBox, 0, CK3InstitutionSystem.L("采邑 / 性质", "Tenure"),
                    CK3InstitutionSystem.FiefLabel(fiefMode) + " · " + CK3InstitutionSystem.ProvLabel(provType),
                    CK3DeJureNativeWindow.ColGold, "iconCity");

                RectTransform pRow = CK3DeJureNativeWindow.CreateHRow(cityBox, 3f);
                for (int pt = 0; pt < CK3InstitutionSystem.ProvTypeCount; pt++)
                {
                    int targetPt = pt;
                    CK3DeJureNativeWindow.CreateToggleButton(pRow, CK3InstitutionSystem.ProvLabel(pt), provType == pt, 16f, () =>
                    {
                        CK3InstitutionSystem.GodSetCityProvType(city, targetPt);
                        RebuildContent(false);
                    });
                }

                if (CK3InstitutionSystem.IsBureaucraticGov(info.Gov))
                {
                    CK3DeJureNativeWindow.CreateIconTextButton(cityBox, "iconLeaders",
                        CK3InstitutionSystem.L("罢免并委派新任总督 (非世袭)", "Appoint New Governor"),
                        0f, 17f, () =>
                        {
                            bool ok = CK3InstitutionSystem.GodAppointNewGovernor(city);
                            if (TabletopControlUI.Instance != null)
                                TabletopControlUI.Instance.ShowToast(ok
                                    ? CK3InstitutionSystem.L("已为 " + city.name + " 委派新任总督", "Appointed new governor")
                                    : CK3InstitutionSystem.L("暂无合适官员可委派", "No eligible official"));
                            RebuildContent(false);
                        }, flexibleWidth: true);
                }
                else if (CK3InstitutionSystem.IsFeudalLikeGov(info.Gov) && !city.isCapitalCity())
                {
                    CK3DeJureNativeWindow.CreateIconTextButton(cityBox, "iconCrown",
                        CK3InstitutionSystem.L("册封世袭封臣家族", "Enfeoff Hereditary Vassal"),
                        0f, 17f, () =>
                        {
                            if (CK3InstitutionSystem.GodEnfeoffHereditaryVassal(city) && TabletopControlUI.Instance != null)
                                TabletopControlUI.Instance.ShowToast(CK3InstitutionSystem.L("已册封 " + city.name + " 为世袭采邑", "Enfeoffed " + city.name));
                            RebuildContent(false);
                        }, flexibleWidth: true);
                }
            }

            // Quick link back to Vanilla KingdomWindow
            CK3DeJureNativeWindow.CreateIconTextButton(_contentRoot, "iconKingdom",
                CK3InstitutionSystem.L("打开原版王国总览窗体", "Open Vanilla Kingdom Window"),
                0f, 17f, () =>
                {
                    SelectedMetas.selected_kingdom = k;
                    SelectedObjects.setNanoObject(k);
                    ScrollWindow.showWindow("kingdom");
                }, flexibleWidth: true);

            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(_contentRoot);
            if (resetScrollPos) _window.resetScroll();
            else if (_window.scrollRect != null) _window.scrollRect.verticalNormalizedPosition = savedScroll;
        }

        private static void AddGovBtn(Transform parent, Kingdom k, KingdomInstitution info, int gov)
        {
            CK3DeJureNativeWindow.CreateToggleButton(parent, CK3InstitutionSystem.GovLabel(gov), info.Gov == gov, 16f, () =>
            {
                CK3InstitutionSystem.GodSetGovernment(k, gov, true);
                RebuildContent(false);
            });
        }

        private static City ResolveSelectedCity(Kingdom k)
        {
            if (k == null) return null;
            if (_cityId > 0L && World.world != null && World.world.cities != null)
            {
                City c = World.world.cities.get(_cityId);
                if (c != null && c.isAlive() && c.kingdom == k) return c;
            }
            if (k.capital != null && k.capital.isAlive()) return k.capital;
            return (k.cities != null && k.cities.Count > 0) ? k.cities[0] : null;
        }

        private static Kingdom FindBestVassalCandidate(Kingdom suzerain)
        {
            if (suzerain == null || World.world == null || World.world.kingdoms == null || World.world.kingdoms.list == null) return null;
            KingdomInstitution sInfo = CK3InstitutionSystem.GetInfo(suzerain);
            int myTier = sInfo != null ? sInfo.Tier : 1;
            Kingdom best = null;
            int bestScore = int.MinValue;
            float bestDist = float.MaxValue;
            Vector2 myPos = suzerain.capital != null ? suzerain.capital.city_center : Vector2.zero;

            List<Kingdom> list = World.world.kingdoms.list;
            for (int i = 0; i < list.Count; i++)
            {
                Kingdom other = list[i];
                if (other == null || other == suzerain || !other.isAlive() || !other.isCiv() || other.wild) continue;
                if (CK3TributarySystem.GetHegemon(other) != null) continue;
                KingdomInstitution oInfo = CK3InstitutionSystem.GetInfo(other);
                if ((oInfo != null ? oInfo.Tier : 1) >= myTier) continue;

                string reason;
                int score = CK3TributarySystem.EvaluateVassalizationOffer(suzerain, other, out reason);
                Vector2 oPos = other.capital != null ? other.capital.city_center : Vector2.zero;
                float d = (oPos - myPos).sqrMagnitude;
                if (score > bestScore || (score == bestScore && d < bestDist))
                {
                    bestScore = score;
                    bestDist = d;
                    best = other;
                }
            }
            return best;
        }
    }
}
