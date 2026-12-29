using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace CK3TabletopMod
{
    /// <summary>
    /// 原生 WorldBox 石框「天下大势 · 危机 / 集团 / 奇观 / 丝路」大战略窗口 ("ck3_grand_strategy")。
    /// 全量采用 <see cref="CK3WanguoTheme"/>「金碧輿圖」样式与 <see cref="CK3HeraldryBannerAssets"/> 多层城景纹章横幅。
    /// </summary>
    public static class CK3GrandStrategyNativeWindow
    {
        public const string WindowId = "ck3_grand_strategy";

        public const int TabCrisis = 0;
        public const int TabBlocs = 1;
        public const int TabWonders = 2;
        public const int TabSilkRoad = 3;

        private static ScrollWindow _window;
        private static RectTransform _contentRoot;

        private static int _activeTab = TabCrisis;
        private static long _focusKingdomId = -1L;

        public static bool IsOpen
        {
            get { return _window != null && ScrollWindow.isCurrentWindow(WindowId); }
        }

        /// <summary>
        /// 打开「天下大势」原版 WorldBox 风格 4 页签窗体。
        /// </summary>
        public static void Open(Kingdom focus = null, int initialTab = 0)
        {
            if (focus != null && focus.isAlive())
            {
                _focusKingdomId = focus.id;
            }
            else if (ResolveFocusKingdom() == null)
            {
                Kingdom fallback = ResolveDefaultKingdom();
                _focusKingdomId = fallback != null ? fallback.id : -1L;
            }

            _activeTab = Mathf.Clamp(initialTab, TabCrisis, TabSilkRoad);
            if (!EnsureWindowCreated()) return;
            OpenAndRefresh(true);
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
            _window = CK3DeJureNativeWindow.CreateNativeWindowShell(WindowId, "iconCrown", out _contentRoot);
            return _window != null && _contentRoot != null;
        }

        private static void OpenAndRefresh(bool resetScroll)
        {
            bool wasOpen = IsOpen;
            RebuildContent();
            CK3DeJureNativeWindow.ShowWindowReliable(_window, WindowId);
            CK3DeJureNativeWindow.EnsureScrollHierarchyActive(_window, _contentRoot);
            if (_contentRoot != null)
            {
                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate(_contentRoot);
            }
            if ((resetScroll || !wasOpen) && _window != null)
            {
                _window.resetScroll();
            }
        }

        private static Kingdom ResolveFocusKingdom()
        {
            if (_focusKingdomId > 0L && World.world != null && World.world.kingdoms != null)
            {
                Kingdom k = World.world.kingdoms.get(_focusKingdomId);
                if (k != null && k.isAlive()) return k;
            }
            return null;
        }

        private static Kingdom ResolveDefaultKingdom()
        {
            if (CK3LordPlaySystem.IsActive)
            {
                Kingdom pk = CK3LordPlaySystem.GetPlayerKingdom();
                if (pk != null && pk.isAlive()) return pk;
            }
            if (SelectedMetas.selected_kingdom != null && SelectedMetas.selected_kingdom.isAlive())
            {
                return SelectedMetas.selected_kingdom;
            }
            if (World.world != null && World.world.kingdoms != null && World.world.kingdoms.list != null)
            {
                Kingdom best = null;
                int bestCities = -1;
                List<Kingdom> list = World.world.kingdoms.list;
                for (int i = 0; i < list.Count; i++)
                {
                    Kingdom k = list[i];
                    if (k == null || !k.isAlive() || !k.isCiv()) continue;
                    int c = k.countCities();
                    if (c > bestCities)
                    {
                        bestCities = c;
                        best = k;
                    }
                }
                return best;
            }
            return null;
        }

        private static void RebuildContent()
        {
            if (_contentRoot == null) return;

            CK3WanguoTheme.EnsureTextures();

            Kingdom focus = ResolveFocusKingdom() ?? ResolveDefaultKingdom();
            _focusKingdomId = focus != null ? focus.id : -1L;

            if (_window != null && _window.titleText != null)
            {
                _window.titleText.text = CK3InstitutionSystem.L("天下大势 · 危机 / 集团 / 奇观 / 丝路", "Grand Strategy");
            }

            for (int i = _contentRoot.childCount - 1; i >= 0; i--)
            {
                UnityEngine.Object.Destroy(_contentRoot.GetChild(i).gameObject);
            }

            // 1. 顶部多层城景纹章主横幅
            string heroTitle = focus != null
                ? string.Format("{0} · {1}", focus.name, CK3InstitutionSystem.L("天下大势", "Grand Strategy"))
                : CK3InstitutionSystem.L("天下大势 · 纵横捭阖", "Grand Strategy Overview");

            string heroSub = BuildHeroSubtitle(focus);
            CK3HeraldryBannerAssets.CreateRealmHeroBanner(_contentRoot, focus, heroTitle, heroSub);

            // 2. 顶部 4 页签 + 地图选国
            BuildNavigationBar(focus);
            CK3WanguoTheme.CreateNeatline(_contentRoot);

            // 3. 当前页签内容
            if (_activeTab == TabCrisis)
            {
                BuildCrisisTab(focus);
            }
            else if (_activeTab == TabBlocs)
            {
                BuildBlocsTab(focus);
            }
            else if (_activeTab == TabWonders)
            {
                BuildWondersTab(focus);
            }
            else
            {
                BuildSilkRoadTab(focus);
            }
        }

        private static string BuildHeroSubtitle(Kingdom focus)
        {
            if (focus == null)
            {
                return CK3InstitutionSystem.L("国际危机 · 联盟集团 · 世界奇观 · 丝路商道", "Crises · Blocs · Wonders · Silk Road");
            }
            KingdomInstitution info = CK3InstitutionSystem.GetInfo(focus);
            string tier = info != null ? CK3InstitutionSystem.TierLabel(info.Tier) : "王国";
            string gov = info != null ? CK3InstitutionSystem.GovLabel(info.Gov) : "封建制";
            int gold = (focus.hasKing() && focus.king != null) ? focus.king.data.money : 0;
            int wonderCap = CK3GrandStrategyExtras.GetWonderCityCapBonus(focus);
            return string.Format("{0} · {1} · 君主金 {2} · 奇观城限 +{3}", tier, gov, gold, wonderCap);
        }

        private static void BuildNavigationBar(Kingdom focus)
        {
            RectTransform navBox = CK3WanguoTheme.CreateWanguoBox(_contentRoot, 5, 3f);

            RectTransform tabRow = CK3DeJureNativeWindow.CreateHRow(navBox, 2f);
            CK3DeJureNativeWindow.CreateToggleButton(
                tabRow,
                CK3InstitutionSystem.L("外交危机", "Crisis"),
                _activeTab == TabCrisis,
                16f,
                () => { _activeTab = TabCrisis; OpenAndRefresh(true); },
                0f,
                true);

            CK3DeJureNativeWindow.CreateToggleButton(
                tabRow,
                CK3InstitutionSystem.L("联盟集团", "Blocs"),
                _activeTab == TabBlocs,
                16f,
                () => { _activeTab = TabBlocs; OpenAndRefresh(true); },
                0f,
                true);

            CK3DeJureNativeWindow.CreateToggleButton(
                tabRow,
                CK3InstitutionSystem.L("世界奇观", "Wonders"),
                _activeTab == TabWonders,
                16f,
                () => { _activeTab = TabWonders; OpenAndRefresh(true); },
                0f,
                true);

            CK3DeJureNativeWindow.CreateToggleButton(
                tabRow,
                CK3InstitutionSystem.L("丝路商道", "Silk Road"),
                _activeTab == TabSilkRoad,
                16f,
                () => { _activeTab = TabSilkRoad; OpenAndRefresh(true); },
                0f,
                true);

            RectTransform toolRow = CK3DeJureNativeWindow.CreateHRow(navBox, 2f);
            CK3DeJureNativeWindow.CreateButton(
                toolRow,
                CK3InstitutionSystem.L("◆ 地图选国", "Pick Realm"),
                0f,
                15f,
                () =>
                {
                    Kingdom prev = focus;
                    int prevTab = _activeTab;
                    CK3MapPickerSystem.BeginPickKingdom(
                        CK3InstitutionSystem.L("选择要执掌大战略行动的王国", "Pick acting kingdom"),
                        (picked) => Open(picked, prevTab),
                        () => Open(prev, prevTab));
                },
                true);

            CK3DeJureNativeWindow.CreateButton(
                toolRow,
                CK3InstitutionSystem.L("帝国史册", "Encyclopedia"),
                0f,
                15f,
                () => CK3EncyclopediaNativeWindow.Open(focus != null ? focus.id : -1L),
                true);

            CK3DeJureNativeWindow.CreateButton(
                toolRow,
                CK3InstitutionSystem.L("史书·国势折线", "Stats Chart"),
                0f,
                15f,
                () => CK3EncyclopediaNativeWindow.OpenStats(focus != null ? focus.id : -1L),
                true);
        }

        // =========================================================================
        // 页签 0：外交危机
        // =========================================================================

        private static void BuildCrisisTab(Kingdom focus)
        {
            DiplomaticCrisisEvent crisis = CK3GrandStrategyExtras.ActiveCrisis;

            if (crisis == null)
            {
                RectTransform idleBox = CK3WanguoTheme.CreateWanguoBox(_contentRoot, 6, 4f);
                CK3WanguoTheme.CreateWanguoScrollBanner(
                    idleBox,
                    CK3InstitutionSystem.L("四海暂安 · 无活跃外交危机", "No Active Diplomatic Crisis"),
                    CK3InstitutionSystem.L("可主动挑起列强对峙，迫使诸国选边站队", "Trigger a crisis to rally backers"));

                CreateThemeText(
                    idleBox,
                    CK3InstitutionSystem.L("挑起外交危机后，天下诸强将按个人好感与战略态势自动站队攻守双方；局势升级至顶或届期将爆发多国联军大战，亦可于终局前强硬摊牌或折中休兵。", "Triggering a crisis forces powers to take sides before escalating into a coalition war or diplomatic compromise."),
                    7,
                    CK3WanguoTheme.ColMuted,
                    TextAnchor.UpperLeft);

                CK3WanguoTheme.CreateFadingRule(idleBox);

                if (focus != null)
                {
                    Kingdom capturedFocus = focus;
                    CK3DeJureNativeWindow.CreateToggleButton(
                        idleBox,
                        CK3InstitutionSystem.L("🎯 地图选目标挑起外交危机", "Pick Target to Trigger Crisis"),
                        true,
                        18f,
                        () =>
                        {
                            CK3MapPickerSystem.BeginPickKingdom(
                                string.Format("为 {0} 点选外交危机的目标国", capturedFocus.name),
                                (target) =>
                                {
                                    string msg;
                                    CK3GrandStrategyExtras.TryTriggerDiplomaticCrisis(capturedFocus, target, out msg);
                                    ShowToast(msg);
                                    Open(capturedFocus, TabCrisis);
                                },
                                () => Open(capturedFocus, TabCrisis));
                        },
                        0f,
                        true);
                }
                else
                {
                    CreateThemeText(idleBox, CK3InstitutionSystem.L("请先通过「地图选国」指定一个存活王国。", "Pick a living kingdom first."), 7, CK3WanguoTheme.ColWarn, TextAnchor.MiddleLeft);
                }
                return;
            }

            // 活跃危机主卡片
            RectTransform box = CK3WanguoTheme.CreateWanguoBox(_contentRoot, 6, 4f);
            CK3WanguoTheme.CreateWanguoScrollBanner(
                box,
                string.Format("外交危机 · {0} VS {1}", SafeName(crisis.AggressorName, "攻方"), SafeName(crisis.DefenderName, "守方")),
                string.Format("导火索：{0} · 第{1}—{2}年 · 紧张度 {3}%",
                    SafeName(crisis.FlashpointCityName, "边境重镇"),
                    crisis.StartYear,
                    crisis.DeadlineYear,
                    crisis.Escalation));

            // 攻守双方布面国旗对峙条
            Kingdom aggK = World.world != null && World.world.kingdoms != null ? World.world.kingdoms.get(crisis.AggressorId) : null;
            Kingdom defK = World.world != null && World.world.kingdoms != null ? World.world.kingdoms.get(crisis.DefenderId) : null;
            RectTransform vsRow = CK3DeJureNativeWindow.CreateHRow(box, 4f);
            CreateInlineFlag(vsRow, aggK != null ? CK3NationalFlagSystem.GetFlagSprite(aggK) : null, 30f, 20f);
            Text aggTxt = CreateThemeText(vsRow, SafeName(crisis.AggressorName, "攻方"), 7, CK3WanguoTheme.ColBad, TextAnchor.MiddleLeft, FontStyle.Bold);
            aggTxt.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            CreateThemeText(vsRow, "VS", 7, CK3WanguoTheme.ColGold, TextAnchor.MiddleCenter, FontStyle.Bold);
            Text defTxt = CreateThemeText(vsRow, SafeName(crisis.DefenderName, "守方"), 7, CK3WanguoTheme.ColAzure, TextAnchor.MiddleRight, FontStyle.Bold);
            defTxt.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            CreateInlineFlag(vsRow, defK != null ? CK3NationalFlagSystem.GetFlagSprite(defK) : null, 30f, 20f);

            if (!string.IsNullOrEmpty(crisis.SummaryZh))
            {
                CreateThemeText(box, crisis.SummaryZh, 7, CK3WanguoTheme.ColFg, TextAnchor.UpperLeft);
            }

            // 升级进度条
            Color escCol = crisis.Escalation >= 75
                ? CK3WanguoTheme.ColWarRed
                : (crisis.Escalation >= 45 ? CK3WanguoTheme.ColWarn : CK3WanguoTheme.ColGold);
            CreateProgressBarRow(
                box,
                string.Format("局势紧张度：{0} / 100", crisis.Escalation),
                Mathf.Clamp01(crisis.Escalation / 100f),
                escCol);

            CK3WanguoTheme.CreateFadingRule(box);

            // 攻守阵营站队名单
            CreateLedgerRow(
                box,
                0,
                CK3InstitutionSystem.L("攻方阵营", "Aggressor Side"),
                FormatBackerNames(crisis.AggressorName, crisis.AggressorBackers),
                CK3WanguoTheme.ColBad);

            CreateLedgerRow(
                box,
                1,
                CK3InstitutionSystem.L("守方阵营", "Defender Side"),
                FormatBackerNames(crisis.DefenderName, crisis.DefenderBackers),
                CK3WanguoTheme.ColAzure);

            if (focus != null)
            {
                CK3WanguoTheme.CreateFadingRule(box);
                CreateSectionHeading(box, string.Format("■ {0} · 危机表态与决断", focus.name));

                Kingdom capturedFocus = focus;
                RectTransform sideRow = CK3DeJureNativeWindow.CreateHRow(box, 3f);
                CK3DeJureNativeWindow.CreateButton(
                    sideRow,
                    CK3InstitutionSystem.L("支持攻方", "Back Aggressor"),
                    0f,
                    16f,
                    () =>
                    {
                        string msg;
                        CK3GrandStrategyExtras.TryTakeSideInCrisis(capturedFocus, 1, out msg);
                        ShowToast(msg);
                        OpenAndRefresh(false);
                    },
                    true);

                CK3DeJureNativeWindow.CreateButton(
                    sideRow,
                    CK3InstitutionSystem.L("支持守方", "Back Defender"),
                    0f,
                    16f,
                    () =>
                    {
                        string msg;
                        CK3GrandStrategyExtras.TryTakeSideInCrisis(capturedFocus, -1, out msg);
                        ShowToast(msg);
                        OpenAndRefresh(false);
                    },
                    true);

                CK3DeJureNativeWindow.CreateButton(
                    sideRow,
                    CK3InstitutionSystem.L("保持中立", "Neutral"),
                    0f,
                    16f,
                    () =>
                    {
                        string msg;
                        CK3GrandStrategyExtras.TryTakeSideInCrisis(capturedFocus, 0, out msg);
                        ShowToast(msg);
                        OpenAndRefresh(false);
                    },
                    true);

                RectTransform resolveRow = CK3DeJureNativeWindow.CreateHRow(box, 3f);
                CK3DeJureNativeWindow.CreateToggleButton(
                    resolveRow,
                    CK3InstitutionSystem.L("⚔ 强硬开战", "Force War"),
                    true,
                    16f,
                    () =>
                    {
                        string msg;
                        CK3GrandStrategyExtras.TryResolveCrisisNow(capturedFocus, true, out msg);
                        ShowToast(msg);
                        OpenAndRefresh(false);
                    },
                    0f,
                    true);

                CK3DeJureNativeWindow.CreateButton(
                    resolveRow,
                    CK3InstitutionSystem.L("🕊 和平折中", "Compromise"),
                    0f,
                    16f,
                    () =>
                    {
                        string msg;
                        CK3GrandStrategyExtras.TryResolveCrisisNow(capturedFocus, false, out msg);
                        ShowToast(msg);
                        OpenAndRefresh(false);
                    },
                    true);
            }
        }

        // =========================================================================
        // 页签 1：联盟集团 + 和平联统 + 列强瓜分 + 王室质子
        // =========================================================================

        private static void BuildBlocsTab(Kingdom focus)
        {
            AllianceBlocRecord myBloc = focus != null ? CK3GrandStrategyExtras.GetBlocOf(focus) : null;

            // 行动操作区
            RectTransform actBox = CK3WanguoTheme.CreateWanguoBox(_contentRoot, 6, 4f);
            CreateSectionHeading(actBox, focus != null
                ? string.Format("■ {0} · 集团与大国博弈", focus.name)
                : CK3InstitutionSystem.L("■ 集团与大国博弈", "■ Great Power Diplomacy"));

            if (focus != null)
            {
                Kingdom capturedFocus = focus;
                RectTransform blocBtns = CK3DeJureNativeWindow.CreateHRow(actBox, 3f);

                if (myBloc == null)
                {
                    CK3DeJureNativeWindow.CreateToggleButton(
                        blocBtns,
                        CK3InstitutionSystem.L("⚑ 组建联盟集团", "Found Bloc"),
                        true,
                        16f,
                        () =>
                        {
                            string msg;
                            CK3GrandStrategyExtras.TryFoundBloc(capturedFocus, string.Empty, out msg);
                            ShowToast(msg);
                            OpenAndRefresh(false);
                        },
                        0f,
                        true);
                }
                else
                {
                    CK3DeJureNativeWindow.CreateToggleButton(
                        blocBtns,
                        CK3InstitutionSystem.L("🎯 邀邻国入盟(地图选)", "Invite to Bloc"),
                        true,
                        16f,
                        () =>
                        {
                            CK3MapPickerSystem.BeginPickKingdom(
                                string.Format("邀请邻国加入「{0}」", myBloc.Name),
                                (target) =>
                                {
                                    string msg;
                                    CK3GrandStrategyExtras.TryInviteToBloc(capturedFocus, target, out msg);
                                    ShowToast(msg);
                                    Open(capturedFocus, TabBlocs);
                                },
                                () => Open(capturedFocus, TabBlocs));
                        },
                        0f,
                        true);

                    CK3DeJureNativeWindow.CreateButton(
                        blocBtns,
                        CK3InstitutionSystem.L("退出集团", "Leave Bloc"),
                        0f,
                        16f,
                        () =>
                        {
                            string msg;
                            CK3GrandStrategyExtras.TryLeaveBloc(capturedFocus, out msg);
                            ShowToast(msg);
                            OpenAndRefresh(false);
                        },
                        true);
                }

                // 联统合并 / 瓜分弱国 / 王室质子
                RectTransform gpRow = CK3DeJureNativeWindow.CreateHRow(actBox, 3f);
                CK3DeJureNativeWindow.CreateButton(
                    gpRow,
                    CK3InstitutionSystem.L("🤝 和平联统合并(地图选)", "Confederate"),
                    0f,
                    16f,
                    () =>
                    {
                        CK3MapPickerSystem.BeginPickKingdom(
                            string.Format("为 {0} 选择和平联统合并的友好同文国", capturedFocus.name),
                            (partner) =>
                            {
                                string msg;
                                CK3GrandStrategyExtras.TryConfederateWithPartner(capturedFocus, partner, out msg);
                                ShowToast(msg);
                                Open(capturedFocus, TabBlocs);
                            },
                            () => Open(capturedFocus, TabBlocs));
                    },
                    true);

                CK3DeJureNativeWindow.CreateButton(
                    gpRow,
                    CK3InstitutionSystem.L("🗡 列强瓜分弱国(地图选)", "Partition Weak"),
                    0f,
                    16f,
                    () =>
                    {
                        CK3MapPickerSystem.BeginPickKingdom(
                            string.Format("由 {0} 牵头列强瓜分的弱国目标", capturedFocus.name),
                            (victim) =>
                            {
                                string msg;
                                CK3GrandStrategyExtras.TryPartitionWeakRealm(capturedFocus, victim, out msg);
                                ShowToast(msg);
                                Open(capturedFocus, TabBlocs);
                            },
                            () => Open(capturedFocus, TabBlocs));
                    },
                    true);

                CK3DeJureNativeWindow.CreateButton(
                    actBox,
                    CK3InstitutionSystem.L("🎓 互派王室质子留学（好感+20 · 天命+3 · 地图选）", "Exchange Royal Hostage"),
                    0f,
                    15f,
                    () =>
                    {
                        CK3MapPickerSystem.BeginPickKingdom(
                            string.Format("选择与 {0} 互换王室质子的王国", capturedFocus.name),
                            (partner) =>
                            {
                                string msg;
                                CK3GrandStrategyExtras.TryExchangeHostage(capturedFocus, partner, out msg);
                                ShowToast(msg);
                                Open(capturedFocus, TabBlocs);
                            },
                            () => Open(capturedFocus, TabBlocs));
                    },
                    true);
            }

            // 全部联盟集团名录
            CK3WanguoTheme.CreateNeatline(_contentRoot);
            RectTransform listBox = CK3WanguoTheme.CreateWanguoBox(_contentRoot, 6, 4f);
            List<AllianceBlocRecord> blocs = CK3GrandStrategyExtras.GetAllBlocs();
            CreateSectionHeading(listBox, string.Format("■ 当世联盟集团（共 {0} 盟）", blocs != null ? blocs.Count : 0));
            CK3WanguoTheme.CreateFadingRule(listBox);

            if (blocs == null || blocs.Count == 0)
            {
                CreateThemeText(
                    listBox,
                    CK3InstitutionSystem.L("当前天下尚未结成正式联盟集团；强国可率先建盟并广邀盟友。", "No alliance blocs founded yet."),
                    7,
                    CK3WanguoTheme.ColDim,
                    TextAnchor.MiddleLeft);
            }
            else
            {
                for (int i = 0; i < blocs.Count; i++)
                {
                    AllianceBlocRecord b = blocs[i];
                    if (b == null) continue;
                    RectTransform card = CreateSubCard(listBox, CK3WanguoTheme.ColPanel2, 5, 3f);

                    bool isMyBloc = myBloc != null && myBloc.Id == b.Id;
                    Kingdom leaderK = World.world != null && World.world.kingdoms != null ? World.world.kingdoms.get(b.LeaderKingdomId) : null;
                    RectTransform bHdr = CK3DeJureNativeWindow.CreateHRow(card, 4f);
                    CreateInlineFlag(bHdr, leaderK != null ? CK3NationalFlagSystem.GetFlagSprite(leaderK) : null, 27f, 18f);
                    string title = string.Format("{0}{1}  <color=#A3AEA6>盟主:{2} · 始第{3}年</color>",
                        isMyBloc ? "★ " : string.Empty,
                        SafeName(b.Name, "诸侯同盟"),
                        SafeName(b.LeaderName, "无"),
                        b.FoundedYear);
                    Text bTit = CreateThemeText(bHdr, title, 7, isMyBloc ? CK3WanguoTheme.ColGold : CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft, FontStyle.Bold);
                    bTit.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

                    CreateProgressBarRow(
                        card,
                        string.Format("凝聚力 {0}% · 成员 {1} 国", b.Cohesion, b.MemberIds != null ? b.MemberIds.Count : 0),
                        Mathf.Clamp01(b.Cohesion / 100f),
                        b.Cohesion >= 60 ? CK3WanguoTheme.ColGood : CK3WanguoTheme.ColWarn);

                    CreateThemeText(card, "成员：" + FormatRealmIdList(b.MemberIds), 7, CK3WanguoTheme.ColMuted, TextAnchor.UpperLeft);
                }
            }

            // 王室质子档案（若当前国有关联质子）
            if (focus != null)
            {
                List<HostageExchangeRecord> hostages = CK3GrandStrategyExtras.GetHostagesInvolving(focus);
                if (hostages != null && hostages.Count > 0)
                {
                    CK3WanguoTheme.CreateNeatline(_contentRoot);
                    RectTransform hBox = CK3WanguoTheme.CreateWanguoBox(_contentRoot, 6, 3f);
                    CreateSectionHeading(hBox, string.Format("■ 王室质子与留学档案（{0} 项）", hostages.Count));
                    CK3WanguoTheme.CreateFadingRule(hBox);

                    Kingdom capturedFocus = focus;
                    for (int i = 0; i < hostages.Count; i++)
                    {
                        HostageExchangeRecord hr = hostages[i];
                        if (hr == null) continue;
                        RectTransform hRow = CK3DeJureNativeWindow.CreateHRow(hBox, 4f);
                        string desc = string.Format("{0}（{1} 派驻 {2} · 自第{3}年）",
                            SafeName(hr.HostageName, "宗室质子"),
                            SafeName(hr.SenderKingdomName, "母国"),
                            SafeName(hr.HostKingdomName, "东道国"),
                            hr.StartYear);
                        Text dt = CreateThemeText(hRow, desc, 7, CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft);
                        dt.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

                        long hostageId = hr.Id;
                        CK3DeJureNativeWindow.CreateButton(
                            hRow,
                            CK3InstitutionSystem.L("召回", "Recall"),
                            34f,
                            14f,
                            () =>
                            {
                                string msg;
                                CK3GrandStrategyExtras.TryRecallHostage(capturedFocus, hostageId, out msg);
                                ShowToast(msg);
                                OpenAndRefresh(false);
                            },
                            false);
                    }
                }
            }
        }

        // =========================================================================
        // 页签 2：世界奇观
        // =========================================================================

        private static void BuildWondersTab(Kingdom focus)
        {
            List<WonderControlInfo> wonders = CK3GrandStrategyExtras.GetAllWondersWithControllers();
            int wonderCount = wonders != null ? wonders.Count : 0;
            int myCapBonus = focus != null ? CK3GrandStrategyExtras.GetWonderCityCapBonus(focus) : 0;

            RectTransform box = CK3WanguoTheme.CreateWanguoBox(_contentRoot, 6, 4f);
            CK3WanguoTheme.CreateWanguoScrollBanner(
                box,
                string.Format("世界奇观 · 实效名录（共 {0} 处）", wonderCount),
                focus != null
                    ? string.Format("{0} 当前奇观直辖上限加成：+{1} 城邑", focus.name, myCapBonus)
                    : CK3InstitutionSystem.L("占领并守御奇观可获永久直辖城限、天命与财政加成", "Hold wonders for realm bonuses"));
            CK3WanguoTheme.CreateFadingRule(box);

            if (wonders == null || wonders.Count == 0)
            {
                CreateThemeText(
                    box,
                    CK3InstitutionSystem.L("当前地图尚未检测到已建成的 3D 世界奇观。", "No active world wonders found on this map."),
                    7,
                    CK3WanguoTheme.ColDim,
                    TextAnchor.MiddleLeft);
                return;
            }

            for (int i = 0; i < wonders.Count; i++)
            {
                WonderControlInfo w = wonders[i];
                if (w == null) continue;

                RectTransform card = CreateSubCard(box, (i % 2 == 0) ? CK3WanguoTheme.ColPanel2 : CK3WanguoTheme.ColBgDeep, 5, 2f);
                RectTransform topRow = CK3DeJureNativeWindow.CreateHRow(card, 4f);

                bool owned = w.ControllerKingdomId > 0L;
                bool ownedByFocus = owned && focus != null && w.ControllerKingdomId == focus.id;

                string ownerLabel = owned
                    ? string.Format("{0}{1}",
                        SafeName(w.ControllerName, "未知王国"),
                        string.IsNullOrEmpty(w.CityName) ? string.Empty : (" · " + w.CityName))
                    : CK3InstitutionSystem.L("荒野无主", "Unclaimed");

                string headerTxt = string.Format("<color={0}>{1}</color>  <color={2}>[{3}]</color>",
                    ownedByFocus ? "#D3B26A" : "#E9E1CC",
                    SafeName(w.NameZh, "古迹奇观"),
                    ownedByFocus ? "#94C49A" : (owned ? "#8DBCCB" : "#7D8A84"),
                    ownerLabel);

                Text ht = CreateThemeText(topRow, headerTxt, 7, CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft, FontStyle.Bold);
                ht.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

                float wx = w.WorldX;
                float wy = w.WorldY;
                CK3DeJureNativeWindow.CreateButton(
                    topRow,
                    CK3InstitutionSystem.L("定位", "Focus"),
                    32f,
                    14f,
                    () => FocusCamera(wx, wy),
                    false);

                CreateThemeText(
                    card,
                    "实效：" + SafeName(w.EffectZh, "天命与威望加成"),
                    7,
                    CK3WanguoTheme.ColMuted,
                    TextAnchor.UpperLeft);
            }
        }

        // =========================================================================
        // 页签 3：丝路商道 + 地图模式快捷切换
        // =========================================================================

        private static int _silkRevision;

        private static void BuildSilkRoadTab(Kingdom focus)
        {
            int revision = ++_silkRevision;
            // 顶部地图模式快捷切换栏
            RectTransform mapModeBox = CK3WanguoTheme.CreateWanguoBox(_contentRoot, 5, 3f);
            CreateSectionHeading(mapModeBox, CK3InstitutionSystem.L("■ 战略地图图层一键切换", "■ Strategic Map Overlays"));
            RectTransform modeRow = CK3DeJureNativeWindow.CreateHRow(mapModeBox, 3f);

            CK3DeJureNativeWindow.CreateToggleButton(
                modeRow,
                CK3InstitutionSystem.L("🗺 丝路/奇观地图模式", "Silk Road & Wonders Map"),
                CK3InstitutionSystem.ActiveCustomMode == CustomMapMode.SilkRoadWonders,
                16f,
                () =>
                {
                    CK3InstitutionSystem.ToggleSilkRoadMode();
                    OpenAndRefresh(false);
                },
                0f,
                true);

            CK3DeJureNativeWindow.CreateToggleButton(
                modeRow,
                CK3InstitutionSystem.L("🗺 继承分割地图预览", "Succession Split Preview"),
                CK3InstitutionSystem.ActiveCustomMode == CustomMapMode.SuccessionPreview,
                16f,
                () =>
                {
                    CK3InstitutionSystem.ToggleSuccessionPreviewMode();
                    OpenAndRefresh(false);
                },
                0f,
                true);

            CK3WanguoTheme.CreateNeatline(_contentRoot);

            // 丝路节点列表
            List<SilkRoadNode> nodes = CK3GrandStrategyExtras.GetSilkRoadNodes();
            RectTransform box = CK3WanguoTheme.CreateWanguoBox(_contentRoot, 6, 4f);
            CK3WanguoTheme.CreateWanguoScrollBanner(
                box,
                string.Format("欧亚丝路 · 商道重镇（{0} 站）", nodes != null ? nodes.Count : 0),
                CK3InstitutionSystem.L("战时停运 · 相邻两站繁荣均达 40% 或 80%，传习每年多 1 或 2 点", "War closes hubs. Both neighbors at 40% / 80% grant +1 / +2 study"));
            CK3WanguoTheme.CreateFadingRule(box);

            if (nodes == null || nodes.Count == 0)
            {
                CreateThemeText(
                    box,
                    CK3InstitutionSystem.L("当前世界尚未形成贯穿东西的丝路商道重镇。", "No Silk Road nodes active yet."),
                    7,
                    CK3WanguoTheme.ColDim,
                    TextAnchor.MiddleLeft);
                return;
            }

            Kingdom capturedFocus = CK3CourtAuthority.Live(focus) ? focus : null;
            for (int i = 0; i < nodes.Count; i++)
            {
                SilkRoadNode n = nodes[i];
                if (n == null) continue;

                RectTransform card = CreateSubCard(box, (i % 2 == 0) ? CK3WanguoTheme.ColPanel2 : CK3WanguoTheme.ColBgDeep, 5, 3f);

                RectTransform topRow = CK3DeJureNativeWindow.CreateHRow(card, 3f);
                bool ownedByFocus = capturedFocus != null && n.ControllerKingdomId == capturedFocus.id;
                string statusStr = n.Disrupted
                    ? "<color=#E59A86>[商道中断]</color>"
                    : string.Format("<color=#94C49A>+{0}金/年</color>", n.GoldPerYear);

                string titleStr = string.Format("{0}. {1}（{2}） {3}",
                    i + 1,
                    SafeName(n.NameZh, "商埠"),
                    SafeName(n.CityName, "城邑"),
                    statusStr);

                Text tt = CreateThemeText(topRow, titleStr, 7, ownedByFocus ? CK3WanguoTheme.ColGold : CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft, FontStyle.Bold);
                tt.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

                float nx = n.WorldX;
                float ny = n.WorldY;
                CK3DeJureNativeWindow.CreateButton(
                    topRow,
                    CK3InstitutionSystem.L("定位", "Focus"),
                    30f,
                    14f,
                    () => FocusCamera(nx, ny),
                    false);

                Color barCol = n.Disrupted
                    ? CK3WanguoTheme.ColBad
                    : (n.Prosperity >= 70 ? CK3WanguoTheme.ColGood : CK3WanguoTheme.ColGold);
                CreateProgressBarRow(
                    card,
                    string.Format("控国：{0} · 繁荣度 {1}%", SafeName(n.ControllerName, "无主"), n.Prosperity),
                    Mathf.Clamp01(n.Prosperity / 100f),
                    barCol);

                if (ownedByFocus)
                {
                    var quote = new CK3GrandStrategyExtras.SilkInvestment(capturedFocus, n);
                    string label = quote.CanInvest ? quote.Label + "  ·  " + quote.Preview : quote.Label;
                    Button invest = CK3DeJureNativeWindow.CreateButton(card, label, 0f, 16f, () =>
                    {
                        if (!quote.CanInvest || !IsOpen || SmoothLoader.isLoading() || CK3MapReplaySystem.IsReplaying ||
                            _activeTab != TabSilkRoad || revision != _silkRevision ||
                            card == null || !card.gameObject.activeInHierarchy || ResolveFocusKingdom() != capturedFocus) return;
                        quote.TryCommit(out string msg);
                        if (!IsOpen || revision != _silkRevision || ResolveFocusKingdom() != capturedFocus) return;
                        ShowToast(msg);
                        OpenAndRefresh(false);
                    }, true);
                    invest.interactable = quote.CanInvest;
                }
            }
        }

        // =========================================================================
        // UGUI 细部构造与通用辅助
        // =========================================================================

        private static void CreateLedgerRow(Transform parent, int rowIdx, string label, string value, Color valCol)
        {
            GameObject row = new GameObject("LedgerRow", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            row.transform.SetParent(parent, false);

            Image bg = row.GetComponent<Image>();
            bg.sprite = CK3WanguoTheme.SpriteWhite;
            bg.color = (rowIdx % 2 == 0) ? CK3WanguoTheme.ColPanel2 : CK3WanguoTheme.ColBgDeep;
            bg.raycastTarget = false;

            HorizontalLayoutGroup hlg = row.GetComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(5, 5, 2, 2);
            hlg.spacing = 4f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            LayoutElement le = row.GetComponent<LayoutElement>();
            le.minHeight = 14f;
            le.flexibleWidth = 1f;

            Text l = CreateThemeText(row.transform, label, 7, CK3WanguoTheme.ColMuted, TextAnchor.MiddleLeft);
            LayoutElement lLe = l.gameObject.AddComponent<LayoutElement>();
            lLe.minWidth = 48f;
            lLe.flexibleWidth = 0.34f;

            Text r = CreateThemeText(row.transform, value, 7, valCol, TextAnchor.MiddleRight);
            LayoutElement rLe = r.gameObject.AddComponent<LayoutElement>();
            rLe.flexibleWidth = 0.66f;
        }

        private static void CreateProgressBarRow(Transform parent, string caption, float fill01, Color fillCol)
        {
            CreateThemeText(parent, caption, 7, CK3WanguoTheme.ColMuted, TextAnchor.MiddleLeft);

            GameObject bg = new GameObject("WanguoBarBg", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            bg.transform.SetParent(parent, false);
            Image bgImg = bg.GetComponent<Image>();
            bgImg.sprite = CK3WanguoTheme.SpriteWhite;
            bgImg.color = CK3WanguoTheme.ColBgDeep;
            bgImg.raycastTarget = false;

            LayoutElement le = bg.GetComponent<LayoutElement>();
            le.minHeight = 5f;
            le.preferredHeight = 5f;
            le.flexibleWidth = 1f;

            GameObject fill = new GameObject("WanguoBarFill", typeof(RectTransform), typeof(Image));
            fill.transform.SetParent(bg.transform, false);
            RectTransform frt = fill.GetComponent<RectTransform>();
            frt.anchorMin = new Vector2(0f, 0f);
            frt.anchorMax = new Vector2(Mathf.Clamp01(fill01), 1f);
            frt.offsetMin = new Vector2(1f, 1f);
            frt.offsetMax = new Vector2(-1f, -1f);

            Image fImg = fill.GetComponent<Image>();
            fImg.sprite = CK3WanguoTheme.SpriteWhite;
            fImg.color = fillCol;
            fImg.raycastTarget = false;
        }

        private static RectTransform CreateSubCard(Transform parent, Color bgColor, int pad, float spacing)
        {
            GameObject go = new GameObject("SubCard", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup), typeof(LayoutElement));
            go.transform.SetParent(parent, false);

            Image img = go.GetComponent<Image>();
            img.sprite = CK3WanguoTheme.SpriteWhite;
            img.color = bgColor;
            img.raycastTarget = false;

            VerticalLayoutGroup vlg = go.GetComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(pad, pad, pad, pad);
            vlg.spacing = spacing;
            vlg.childAlignment = TextAnchor.UpperLeft;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            go.GetComponent<LayoutElement>().flexibleWidth = 1f;
            return go.GetComponent<RectTransform>();
        }

        private static void CreateSectionHeading(Transform parent, string text)
        {
            CreateThemeText(parent, text, 7, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, FontStyle.Bold);
        }

        private static Text CreateThemeText(
            Transform parent,
            string content,
            int fontSize,
            Color color,
            TextAnchor align,
            FontStyle style = FontStyle.Normal)
        {
            GameObject go = new GameObject("WanguoText", typeof(RectTransform), typeof(Text), typeof(Shadow));
            go.transform.SetParent(parent, false);

            Text t = go.GetComponent<Text>();
            t.font = CK3WanguoTheme.ResolveUiFont();
            t.text = content ?? string.Empty;
            t.fontSize = fontSize;
            t.fontStyle = style;
            t.color = color;
            t.alignment = align;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.supportRichText = true;
            t.raycastTarget = false;

            Shadow sh = go.GetComponent<Shadow>();
            sh.effectColor = new Color(0f, 0f, 0f, 0.72f);
            sh.effectDistance = new Vector2(0.7f, -0.7f);

            return t;
        }

        private static string FormatBackerNames(string leadName, List<long> backerIds)
        {
            StringBuilder sb = new StringBuilder(64);
            if (!string.IsNullOrEmpty(leadName)) sb.Append(leadName);
            if (backerIds != null && backerIds.Count > 0)
            {
                string extra = FormatRealmIdList(backerIds);
                if (!string.IsNullOrEmpty(extra) && extra != "无")
                {
                    if (sb.Length > 0) sb.Append(" + ");
                    sb.Append(extra);
                }
            }
            return sb.Length > 0 ? sb.ToString() : "无";
        }

        private static string FormatRealmIdList(List<long> ids)
        {
            if (ids == null || ids.Count == 0) return "无";
            StringBuilder sb = new StringBuilder(64);
            for (int i = 0; i < ids.Count; i++)
            {
                long id = ids[i];
                string nm = ResolveRealmName(id);
                if (string.IsNullOrEmpty(nm)) continue;
                if (sb.Length > 0) sb.Append("、");
                sb.Append(nm);
            }
            return sb.Length > 0 ? sb.ToString() : "无";
        }

        private static string ResolveRealmName(long id)
        {
            if (id <= 0L) return string.Empty;
            if (World.world != null && World.world.kingdoms != null)
            {
                Kingdom k = World.world.kingdoms.get(id);
                if (k != null && k.isAlive()) return k.name;
            }
            FallenRealmRecord rec;
            if (CK3KingdomArchive.TryGetRecord(id, out rec) && rec != null && !string.IsNullOrEmpty(rec.Name))
            {
                return rec.Name;
            }
            return "#" + id.ToString();
        }

        private static void FocusCamera(float worldX, float worldY)
        {
            if (World.world != null && World.world.move_camera != null)
            {
                World.world.move_camera.focusOn(new Vector3(worldX, worldY, 0f));
            }
            Close();
        }

        private static void ShowToast(string msg)
        {
            if (!string.IsNullOrEmpty(msg) && TabletopControlUI.Instance != null)
            {
                TabletopControlUI.Instance.ShowToast(msg);
            }
        }

        private static void CreateInlineFlag(Transform parent, Sprite flagSp, float width, float height)
        {
            if (flagSp == null) return;
            GameObject go = new GameObject("InlineFlag", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.sprite = flagSp;
            img.color = Color.white;
            img.preserveAspect = true;
            img.raycastTarget = false;
            LayoutElement le = go.GetComponent<LayoutElement>();
            le.minWidth = width;
            le.preferredWidth = width;
            le.minHeight = height;
            le.preferredHeight = height;
        }

        private static string SafeName(string value, string fallback)
        {
            return string.IsNullOrEmpty(value) ? fallback : value;
        }
    }
}
