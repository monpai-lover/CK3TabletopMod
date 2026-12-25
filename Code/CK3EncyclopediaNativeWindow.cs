using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace CK3TabletopMod
{
    /// <summary>
    /// 原生 WorldBox 石框 5 页签「史书大典 · 国势 · 编年 · 回放」窗口 ("ck3_encyclopedia")。
    /// 遵循「金碧輿圖」(<see cref="CK3WanguoTheme"/>) 视觉规范，零 Emoji 缺字：
    /// 1. 帝国史册（布面国旗 + 多层城景横幅 + 维基导语 + 事实卡 + 历任君主世系表 + 倒序大事编年表）
    /// 2. 国势统计（5 大指标切换 + 300 年多国兴衰折线图 + 可点击国旗高亮图例）
    /// 3. 世界编年（6 类事件筛选 + 全球 60 条大事编年流 + 关联国直跳）
    /// 4. 世家谱系（当世名门始创年、存续族人、主执掌国点击跳转）
    /// 5. 疆域回放（RLE 逐年疆域快照统计 + 启动政治/文化全屏 3D 桌面回放 + 补录快照）
    /// </summary>
    public static class CK3EncyclopediaNativeWindow
    {
        public const string WindowId = "ck3_encyclopedia";

        public const int TabRealms = 0;
        public const int TabStats = 1;
        public const int TabAnnals = 2;
        public const int TabHouses = 3;
        public const int TabReplay = 4;

        private const int FilterAll = 0;
        private const int FilterWar = 1;
        private const int FilterRiseFall = 2;
        private const int FilterImperial = 3;
        private const int FilterTreaty = 4;
        private const int FilterCurrentRealm = 5;

        private const int MaxRealmIndexRows = 32;
        private const int MaxHouseRows = 40;
        private const int MaxAnnalsRows = 60;

        private static ScrollWindow _window;
        private static RectTransform _contentRoot;

        private static int _activeTab = TabRealms;
        private static long _focusRealmId = -1L;
        private static bool _showRealmDirectory = false;
        private static int _chartMetric = CK3HistoryBookSystem.MetricPop;
        private static long _chartHighlightId = -1L;
        private static int _annalsFilter = FilterAll;

        public static bool IsOpen
        {
            get { return CK3WanguoModalShell.IsOpen || (_window != null && ScrollWindow.isCurrentWindow(WindowId)); }
        }

        public static void Open(long focusRealmId = -1L)
        {
            if (focusRealmId > 0L)
            {
                CK3WanguoModalShell.OpenNationWiki(focusRealmId);
            }
            else
            {
                CK3WanguoModalShell.OpenWikiHome();
            }
        }

        public static void OpenTab(long focusRealmId, int tab)
        {
            if (tab == TabStats)
            {
                CK3WanguoModalShell.OpenHistoryStats(focusRealmId);
                return;
            }
            if (tab == TabAnnals)
            {
                CK3WanguoModalShell.OpenGlobalAnnals();
                return;
            }
            if (tab == TabHouses)
            {
                CK3WanguoModalShell.OpenDynasties(focusRealmId);
                return;
            }
            if (tab == TabReplay)
            {
                string rMsg;
                if (CK3MapReplaySystem.StartReplay(CK3MapReplaySystem.LayerPolitical, out rMsg))
                {
                    CK3WanguoModalShell.Close();
                    if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(rMsg))
                        TabletopControlUI.Instance.ShowToast(rMsg);
                }
                else
                {
                    if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(rMsg))
                        TabletopControlUI.Instance.ShowToast(rMsg);
                    CK3WanguoModalShell.OpenWikiHome();
                }
                return;
            }

            if (focusRealmId > 0L) CK3WanguoModalShell.OpenNationWiki(focusRealmId);
            else CK3WanguoModalShell.OpenWikiHome();
        }

        public static void OpenStats(long focusRealmId = -1L)
        {
            CK3WanguoModalShell.OpenHistoryStats(focusRealmId);
        }

        public static void OpenGlobalAnnals()
        {
            CK3WanguoModalShell.OpenGlobalAnnals();
        }

        public static void OpenReplay(long focusRealmId = -1L)
        {
            OpenTab(focusRealmId, TabReplay);
        }

        public static void Close()
        {
            CK3WanguoModalShell.Close();
            if (_window != null && ScrollWindow.isCurrentWindow(WindowId))
            {
                _window.clickHide();
            }
        }

        private static bool EnsureWindowCreated()
        {
            if (_window != null && _contentRoot != null) return true;
            _window = CK3DeJureNativeWindow.CreateNativeWindowShell(WindowId, "iconClock", out _contentRoot);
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

        private static long ResolveDefaultFocusRealmId()
        {
            if (CK3LordPlaySystem.IsActive)
            {
                Kingdom pk = CK3LordPlaySystem.GetPlayerKingdom();
                if (pk != null && pk.isAlive()) return pk.id;
            }
            if (SelectedMetas.selected_kingdom != null && SelectedMetas.selected_kingdom.isAlive())
            {
                return SelectedMetas.selected_kingdom.id;
            }
            return -1L;
        }

        private static void RebuildContent()
        {
            if (_contentRoot == null) return;

            CK3WanguoTheme.EnsureTextures();
            CK3KingdomArchive.SnapshotAllRealms();

            if (_window != null && _window.titleText != null)
            {
                _window.titleText.text = CK3InstitutionSystem.L("史书大典 · 国势 · 编年 · 回放", "Imperial History Book");
            }

            for (int i = _contentRoot.childCount - 1; i >= 0; i--)
            {
                UnityEngine.Object.Destroy(_contentRoot.GetChild(i).gameObject);
            }

            List<FallenRealmRecord> notableRealms = CK3KingdomArchive.GetAllNotableRealms();
            if (notableRealms == null) notableRealms = new List<FallenRealmRecord>(0);

            BuildTopNavigation(notableRealms);
            CK3WanguoTheme.CreateNeatline(_contentRoot);

            switch (_activeTab)
            {
                case TabRealms:
                    BuildRealmsTab(notableRealms);
                    break;
                case TabStats:
                    BuildStatsChartTab();
                    break;
                case TabAnnals:
                    BuildGlobalAnnalsTab();
                    break;
                case TabHouses:
                    BuildGreatHousesTab();
                    break;
                case TabReplay:
                default:
                    BuildReplayTab();
                    break;
            }
        }

        // =========================================================================
        // 顶部导航栏：5 枚页签 + 地图选国
        // =========================================================================

        private static void BuildTopNavigation(List<FallenRealmRecord> notableRealms)
        {
            RectTransform navBox = CK3WanguoTheme.CreateWanguoBox(_contentRoot, 5, 3f);

            RectTransform tabRow1 = CK3DeJureNativeWindow.CreateHRow(navBox, 2f);
            CK3DeJureNativeWindow.CreateToggleButton(tabRow1, CK3InstitutionSystem.L("帝国史册", "Realms"), _activeTab == TabRealms, 15f,
                () => { _activeTab = TabRealms; OpenAndRefresh(true); }, 0f, true);
            CK3DeJureNativeWindow.CreateToggleButton(tabRow1, CK3InstitutionSystem.L("国势统计", "Stats"), _activeTab == TabStats, 15f,
                () => { _activeTab = TabStats; OpenAndRefresh(true); }, 0f, true);
            CK3DeJureNativeWindow.CreateToggleButton(tabRow1, CK3InstitutionSystem.L("世界编年", "Annals"), _activeTab == TabAnnals, 15f,
                () => { _activeTab = TabAnnals; OpenAndRefresh(true); }, 0f, true);

            RectTransform tabRow2 = CK3DeJureNativeWindow.CreateHRow(navBox, 2f);
            CK3DeJureNativeWindow.CreateToggleButton(tabRow2, CK3InstitutionSystem.L("世家谱系", "Houses"), _activeTab == TabHouses, 15f,
                () => { _activeTab = TabHouses; OpenAndRefresh(true); }, 0f, true);
            CK3DeJureNativeWindow.CreateToggleButton(tabRow2, CK3InstitutionSystem.L("疆域回放", "Replay"), _activeTab == TabReplay, 15f,
                () => { _activeTab = TabReplay; OpenAndRefresh(true); }, 0f, true);
            CK3DeJureNativeWindow.CreateButton(
                tabRow2,
                CK3InstitutionSystem.L("◆ 地图选国", "Pick Realm"),
                0f,
                15f,
                () =>
                {
                    long prevId = _focusRealmId;
                    int prevTab = _activeTab;
                    CK3MapPickerSystem.BeginPickKingdom(
                        CK3InstitutionSystem.L("点选地图上的王国以查阅史册", "Pick a realm to inspect its chronicle"),
                        (picked) =>
                        {
                            if (picked != null && picked.isAlive()) OpenTab(picked.id, prevTab);
                        },
                        () => OpenTab(prevId, prevTab));
                },
                true);

            if (_activeTab == TabRealms && notableRealms.Count > 0)
            {
                string dirLabel = _showRealmDirectory
                    ? CK3InstitutionSystem.L("▲ 收起诸国名录", "▲ Hide Index")
                    : string.Format(CK3InstitutionSystem.L("▼ 古今诸国名录 ({0})", "▼ Notable Realms ({0})"), notableRealms.Count);

                CK3DeJureNativeWindow.CreateToggleButton(
                    navBox,
                    dirLabel,
                    _showRealmDirectory,
                    14f,
                    () =>
                    {
                        _showRealmDirectory = !_showRealmDirectory;
                        OpenAndRefresh(false);
                    },
                    0f,
                    true);
            }
        }

        // =========================================================================
        // 页签 0：帝国史册（布面国旗 + 城景横幅 + 维基导语 + 事实卡 + 历任君主 + 编年）
        // =========================================================================

        private static void BuildRealmsTab(List<FallenRealmRecord> notableRealms)
        {
            FallenRealmRecord rec = ResolveFocusedRealm(notableRealms);
            if (rec == null)
            {
                RectTransform emptyBox = CK3WanguoTheme.CreateWanguoBox(_contentRoot, 6, 4f);
                CK3WanguoTheme.CreateWanguoScrollBanner(
                    emptyBox,
                    CK3InstitutionSystem.L("帝国史册 · 尚无载录", "Imperial Chronicle"),
                    CK3InstitutionSystem.L("世界初开，诸国未兴", "No realms recorded yet"));
                CreateThemeText(
                    emptyBox,
                    CK3InstitutionSystem.L("待诸侯立国后，史官将自动编纂历代兴衰与大事年表。", "Once kingdoms arise, chroniclers will record their history here."),
                    7,
                    CK3WanguoTheme.ColMuted,
                    TextAnchor.MiddleLeft);
                return;
            }

            _focusRealmId = rec.Id;

            if (_showRealmDirectory && notableRealms.Count > 0)
            {
                BuildRealmDirectoryCard(notableRealms, rec.Id);
            }

            if (notableRealms.Count > 1)
            {
                int curIdx = FindRealmIndex(notableRealms, rec.Id);
                RectTransform switchRow = CK3DeJureNativeWindow.CreateHRow(_contentRoot, 3f);
                CK3DeJureNativeWindow.CreateButton(switchRow, CK3InstitutionSystem.L("◂ 上一国", "Prev"), 0f, 14f, () =>
                {
                    int nextIdx = curIdx <= 0 ? notableRealms.Count - 1 : curIdx - 1;
                    _focusRealmId = notableRealms[nextIdx].Id;
                    OpenAndRefresh(true);
                }, true);
                CK3DeJureNativeWindow.CreateButton(switchRow, CK3InstitutionSystem.L("下一国 ▸", "Next"), 0f, 14f, () =>
                {
                    int nextIdx = (curIdx < 0 || curIdx >= notableRealms.Count - 1) ? 0 : curIdx + 1;
                    _focusRealmId = notableRealms[nextIdx].Id;
                    OpenAndRefresh(true);
                }, true);
            }

            Kingdom live = GetLiveKingdom(rec.Id);
            bool extinct = (live == null) && (rec.FallenYear > 0 || CK3KingdomArchive.IsExtinct(rec.Id));
            int curYear = Date.getCurrentYear();
            int endYear = extinct && rec.FallenYear > 0 ? rec.FallenYear : curYear;
            int spanYears = Math.Max(0, endYear - rec.FoundedYear);

            RectTransform mainBox = CK3WanguoTheme.CreateWanguoBox(_contentRoot, 6, 4f);

            string statusTag = extinct ? CK3InstitutionSystem.L("已覆灭", "Extinct") : CK3InstitutionSystem.L("存续中", "Active");
            string subtitle = extinct
                ? string.Format("{0} · {1} · 第{2}—{3}年（享国{4}载）", CK3InstitutionSystem.TierLabel(rec.Tier), CK3InstitutionSystem.GovLabel(rec.Gov), rec.FoundedYear, rec.FallenYear, spanYears)
                : string.Format("{0} · {1} · 立国第{2}年（已历{3}载）", CK3InstitutionSystem.TierLabel(rec.Tier), CK3InstitutionSystem.GovLabel(rec.Gov), rec.FoundedYear, spanYears);

            // 多层城景横幅
            if (live != null)
            {
                CK3HeraldryBannerAssets.CreateRealmHeroBanner(mainBox, live, string.Format("{0} · {1}", SafeName(rec.Name, "无名古国"), statusTag), subtitle);
            }
            else
            {
                CK3WanguoTheme.CreateWanguoScrollBanner(mainBox, string.Format("{0} · {1}", SafeName(rec.Name, "无名古国"), statusTag), subtitle);
            }

            // 3:2 布面国旗 + 国旗形制说明行（108:72 等比清晰展示）
            int archForExtinct = live != null ? CK3InstitutionSystem.GetKingdomArchStyle(live) : CK3InstitutionSystem.ArchWestern;
            Sprite flagSp = live != null
                ? CK3NationalFlagSystem.GetFlagSprite(live)
                : CK3NationalFlagSystem.GetFlagSpriteForRecord(rec.Id, rec.Name, rec.ColorHex, archForExtinct, rec.Tier);

            RectTransform flagRow = CreateSubCardRow(mainBox, CK3WanguoTheme.ColPanel2, 5, 6f);
            CreateFlagImage(flagRow, flagSp, 66f, 44f);
            RectTransform flagMeta = CK3DeJureNativeWindow.CreateVCol(flagRow, 2f, true);
            CreateThemeText(flagMeta, string.Format("◆ {0} 国旗", SafeName(rec.Name, "古国")), 7, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, FontStyle.Bold);
            string flagDesc = live != null
                ? CK3NationalFlagSystem.GetFlagDescriptionZh(live)
                : string.Format("{0}旧制 · {1}", CK3InstitutionSystem.TierLabel(rec.Tier), CK3InstitutionSystem.GovLabel(rec.Gov));
            CreateThemeText(flagMeta, flagDesc, 7, CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft);
            CreateThemeText(flagMeta, string.Format("立国第 {0} 年 · {1}", rec.FoundedYear, statusTag), 6, CK3WanguoTheme.ColMuted, TextAnchor.MiddleLeft);

            // 两句维基导语
            string lead = CK3KingdomArchive.BuildEncyclopediaLead(rec);
            if (!string.IsNullOrEmpty(lead))
            {
                RectTransform leadPanel = CreateSubCard(mainBox, CK3WanguoTheme.ColPanel2, 5, 2f);
                CreateThemeText(leadPanel, lead, 7, CK3WanguoTheme.ColFg, TextAnchor.UpperLeft);
            }

            CK3WanguoTheme.CreateFadingRule(mainBox);
            CreateSectionHeading(mainBox, CK3InstitutionSystem.L("■ 典籍纪要 · 事实卡片", "■ Fact Summary"));

            Color crestCol;
            if (!ColorUtility.TryParseHtmlString("#" + (rec.ColorHex ?? "D3B26A"), out crestCol)) crestCol = CK3WanguoTheme.ColGold;

            string rulerText = ResolveRulerDisplay(rec, live);
            string peakText = live != null
                ? string.Format("巅峰 {0}城·{1}人（现 {2}城·{3}人）", Math.Max(rec.PeakCities, live.countCities()), Math.Max(rec.PeakPop, live.getPopulationPeople()), live.countCities(), live.getPopulationPeople())
                : string.Format("{0} 城邑 · {1} 人口", rec.PeakCities, rec.PeakPop);

            CreateLedgerFactRow(mainBox, 0, CK3InstitutionSystem.L("国祚状态", "Status"),
                extinct ? string.Format("已覆灭（{0}）", SafeName(rec.CauseZh, "亡国灭绝")) : CK3InstitutionSystem.L("存续中", "Active Realm"),
                extinct ? CK3WanguoTheme.ColBad : CK3WanguoTheme.ColGood);
            CreateLedgerFactRow(mainBox, 1, CK3InstitutionSystem.L("立国 / 纪年", "Era"),
                extinct ? string.Format("第{0}年 — 第{1}年（享国 {2} 年）", rec.FoundedYear, rec.FallenYear, spanYears) : string.Format("第{0}年立国（存续 {1} 年）", rec.FoundedYear, spanYears),
                crestCol);
            CreateLedgerFactRow(mainBox, 0, extinct ? CK3InstitutionSystem.L("末代君主与宗室", "Last Ruler") : CK3InstitutionSystem.L("现任君主与宗室", "Ruler & Clan"),
                rulerText, CK3WanguoTheme.ColFg);
            CreateLedgerFactRow(mainBox, 1, CK3InstitutionSystem.L("最高头衔 / 政体", "Tier / Gov"),
                string.Format("{0} · {1}", CK3InstitutionSystem.TierLabel(rec.Tier), CK3InstitutionSystem.GovLabel(rec.Gov)), CK3WanguoTheme.ColGold);
            CreateLedgerFactRow(mainBox, 0, CK3InstitutionSystem.L("巅峰疆域与民数", "Peak Realm"), peakText, CK3WanguoTheme.ColAzure);

            if (live != null)
            {
                RectTransform quickRow = CK3DeJureNativeWindow.CreateHRow(mainBox, 3f);
                Kingdom capturedLive = live;
                CK3DeJureNativeWindow.CreateButton(quickRow, CK3InstitutionSystem.L("查阅内政", "Internal"), 0f, 15f,
                    () => CK3InternalAffairsNativeWindow.Open(capturedLive), true);
                CK3DeJureNativeWindow.CreateButton(quickRow, CK3InstitutionSystem.L("君主外交", "Diplomacy"), 0f, 15f,
                    () => CK3DiplomacyNativeWindow.OpenForKingdomWindow(capturedLive), true);
                CK3DeJureNativeWindow.CreateButton(quickRow, CK3InstitutionSystem.L("国势折线", "Stats Chart"), 0f, 15f,
                    () => { _chartHighlightId = rec.Id; OpenStats(rec.Id); }, true);
            }

            // 历任君主世系表 (CK3HistoryBookSystem.GetRulerHistory)
            List<RulerReignRecord> reigns = CK3HistoryBookSystem.GetRulerHistory(rec.Id);
            if (reigns != null && reigns.Count > 0)
            {
                CK3WanguoTheme.CreateNeatline(_contentRoot);
                RectTransform rulerBox = CK3WanguoTheme.CreateWanguoBox(_contentRoot, 6, 3f);
                CreateSectionHeading(rulerBox, string.Format(CK3InstitutionSystem.L("■ 历任君主世系表（共 {0} 任）", "■ Monarch Reigns ({0})"), reigns.Count));
                CK3WanguoTheme.CreateFadingRule(rulerBox);

                int rLim = Math.Min(reigns.Count, 12);
                for (int i = 0; i < rLim; i++)
                {
                    RulerReignRecord rr = reigns[i];
                    if (rr == null) continue;
                    string rLeft = string.Format("{0}{1}",
                        SafeName(rr.RulerName, "君主"),
                        string.IsNullOrEmpty(rr.ClanName) ? string.Empty : (" · " + rr.ClanName + "氏"));
                    string rRight = rr.EndYear > 0
                        ? string.Format("第{0}—{1}年 · 斩敌{2}", rr.StartYear, rr.EndYear, rr.Kills)
                        : string.Format("自第{0}年在位 · 斩敌{1}", rr.StartYear, rr.Kills);
                    CreateLedgerFactRow(rulerBox, i, rLeft, rRight, rr.EndYear == 0 ? CK3WanguoTheme.ColGold : CK3WanguoTheme.ColMuted);
                }
            }

            // 倒序大事编年表
            CK3WanguoTheme.CreateNeatline(_contentRoot);
            RectTransform chronoBox = CK3WanguoTheme.CreateWanguoBox(_contentRoot, 6, 3f);
            CreateSectionHeading(chronoBox, CK3InstitutionSystem.L("■ 大事编年表（按时间倒序 · 点关联国可直跳）", "■ Chronicle Timeline (Newest First)"));
            CK3WanguoTheme.CreateFadingRule(chronoBox);

            List<ChronicleMilestone> sorted = CopyAndSortDescending(CK3KingdomArchive.GetMilestonesForRealm(rec.Id));
            if (sorted.Count == 0)
            {
                CreateThemeText(chronoBox, CK3InstitutionSystem.L("此国尚无额外编年大事记录；称帝、破城、和约、挟天子与国灭等史实将自动载入。", "No milestones recorded yet."), 7, CK3WanguoTheme.ColDim, TextAnchor.MiddleLeft);
            }
            else
            {
                for (int i = 0; i < sorted.Count; i++)
                {
                    ChronicleMilestone m = sorted[i];
                    if (m == null) continue;
                    CreateMilestoneRow(chronoBox, i, m, m.RelatedRealmId > 0L && m.RelatedRealmId != rec.Id);
                }
            }
        }

        // =========================================================================
        // 页签 1：国势统计（5 指标切换 + 多国兴衰折线图 + 可点击国旗高亮图例）
        // =========================================================================

        private static void BuildStatsChartTab()
        {
            CK3HistoryBookSystem.SampleCurrentYear(false);

            RectTransform box = CK3WanguoTheme.CreateWanguoBox(_contentRoot, 6, 4f);
            int minY, maxY;
            CK3HistoryBookSystem.GetSampledYearSpan(out minY, out maxY);
            CK3WanguoTheme.CreateWanguoScrollBanner(
                box,
                string.Format("国势兴衰统计 · {0}", CK3HistoryBookSystem.MetricLabel(_chartMetric)),
                string.Format("采样跨度：第 {0} 年 — 第 {1} 年 · 点下方国旗高亮曲线", minY, maxY));

            // 5 枚指标切换钮
            RectTransform mRow = CK3DeJureNativeWindow.CreateHRow(box, 2f);
            CreateMetricToggle(mRow, CK3HistoryBookSystem.MetricCities, CK3InstitutionSystem.L("城邑", "Cities"));
            CreateMetricToggle(mRow, CK3HistoryBookSystem.MetricPop, CK3InstitutionSystem.L("人口", "Pop"));
            CreateMetricToggle(mRow, CK3HistoryBookSystem.MetricWarriors, CK3InstitutionSystem.L("军力", "Army"));
            CreateMetricToggle(mRow, CK3HistoryBookSystem.MetricMandate, CK3InstitutionSystem.L("天命", "Mandate"));
            CreateMetricToggle(mRow, CK3HistoryBookSystem.MetricGold, CK3InstitutionSystem.L("国库", "Gold"));

            CK3WanguoTheme.CreateFadingRule(box);

            // 多国折线图本体 (460x210 高清渲染，保持纵横比自适应 ScrollWindow 宽度)
            Sprite chartSp = CK3HistoryBookSystem.RenderChartSprite(_chartMetric, _chartHighlightId, _focusRealmId, 460, 210);
            if (chartSp != null)
            {
                GameObject imgGo = new GameObject("TrendChart", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
                imgGo.transform.SetParent(box, false);
                Image img = imgGo.GetComponent<Image>();
                img.sprite = chartSp;
                img.color = Color.white;
                img.preserveAspect = true;
                img.raycastTarget = false;
                LayoutElement le = imgGo.GetComponent<LayoutElement>();
                le.minHeight = 88f;
                le.preferredHeight = 96f;
                le.flexibleWidth = 1f;
            }

            CreateThemeText(box,
                string.Format("横轴：第 {0} 年 ▸ 第 {1} 年  |  纵轴：{2}（点击下方诸国图例高亮单国曲线）",
                    minY, maxY, CK3HistoryBookSystem.MetricLabel(_chartMetric)),
                6, CK3WanguoTheme.ColMuted, TextAnchor.MiddleCenter);

            CK3WanguoTheme.CreateFadingRule(box);
            CreateSectionHeading(box, CK3InstitutionSystem.L("■ 列强图例（点击高亮曲线 / 再点取消）", "■ Legend (Click to Highlight)"));

            List<long> topIds = CK3HistoryBookSystem.GetTopRealmIdsForMetric(_chartMetric, 10);
            if (_focusRealmId > 0L && !topIds.Contains(_focusRealmId)) topIds.Add(_focusRealmId);

            if (topIds.Count == 0)
            {
                CreateThemeText(box, CK3InstitutionSystem.L("尚无采样数据，待世界推进后自动绘出兴衰曲线。", "No sampled data yet."), 7, CK3WanguoTheme.ColDim, TextAnchor.MiddleLeft);
                return;
            }

            // 每行 2 个可点击图例芯片（带迷你布面国旗 + 曲线色点 + 国名）
            for (int i = 0; i < topIds.Count; i += 2)
            {
                RectTransform legRow = CK3DeJureNativeWindow.CreateHRow(box, 3f);
                CreateChartLegendChip(legRow, topIds[i]);
                if (i + 1 < topIds.Count) CreateChartLegendChip(legRow, topIds[i + 1]);
            }
        }

        private static void CreateMetricToggle(Transform parent, int metric, string label)
        {
            CK3DeJureNativeWindow.CreateToggleButton(parent, label, _chartMetric == metric, 15f, () =>
            {
                _chartMetric = metric;
                OpenAndRefresh(false);
            }, 0f, true);
        }

        private static void CreateChartLegendChip(Transform parent, long realmId)
        {
            bool isHl = _chartHighlightId == realmId;
            Kingdom live = GetLiveKingdom(realmId);
            FallenRealmRecord rec;
            CK3KingdomArchive.TryGetRecord(realmId, out rec);
            string rName = CK3HistoryBookSystem.GetRealmDisplayName(realmId);
            Color lineCol = CK3HistoryBookSystem.GetRealmChartColor(realmId);
            Sprite fSp = live != null
                ? CK3NationalFlagSystem.GetFlagSprite(live)
                : (rec != null ? CK3NationalFlagSystem.GetFlagSpriteForRecord(rec.Id, rec.Name, rec.ColorHex, CK3InstitutionSystem.ArchWestern, rec.Tier) : null);

            GameObject go = new GameObject("LegendChip", typeof(RectTransform), typeof(Image), typeof(Button), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            go.transform.SetParent(parent, false);

            Image bg = go.GetComponent<Image>();
            bg.sprite = CK3WanguoTheme.SpriteWhite;
            bg.color = isHl ? new Color(0.24f, 0.21f, 0.11f, 0.96f) : CK3WanguoTheme.ColPanel2;

            Button btn = go.GetComponent<Button>();
            btn.targetGraphic = bg;
            long capId = realmId;
            btn.onClick.AddListener(() =>
            {
                _chartHighlightId = (_chartHighlightId == capId) ? -1L : capId;
                OpenAndRefresh(false);
            });

            HorizontalLayoutGroup hlg = go.GetComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(3, 3, 2, 2);
            hlg.spacing = 3f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            LayoutElement le = go.GetComponent<LayoutElement>();
            le.minHeight = 16f;
            le.flexibleWidth = 1f;

            // Color swatch bar matching chart line
            GameObject sw = new GameObject("Swatch", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            sw.transform.SetParent(go.transform, false);
            Image swImg = sw.GetComponent<Image>();
            swImg.sprite = CK3WanguoTheme.SpriteWhite;
            swImg.color = lineCol;
            swImg.raycastTarget = false;
            LayoutElement swLe = sw.GetComponent<LayoutElement>();
            swLe.minWidth = 3f;
            swLe.preferredWidth = 3f;
            swLe.minHeight = 12f;

            CreateFlagImage(go.transform, fSp, 18f, 12f);

            Text txt = CreateThemeText(go.transform, (isHl ? "★ " : string.Empty) + rName, 6, isHl ? CK3WanguoTheme.ColGold : CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft, isHl ? FontStyle.Bold : FontStyle.Normal);
            txt.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
        }

        // =========================================================================
        // 页签 2：世界编年（6 类别筛选 + 60 条全球大事记）
        // =========================================================================

        private static void BuildGlobalAnnalsTab()
        {
            RectTransform box = CK3WanguoTheme.CreateWanguoBox(_contentRoot, 6, 3f);
            CK3WanguoTheme.CreateWanguoScrollBanner(
                box,
                CK3InstitutionSystem.L("世界编年 · 天下大事总录", "Global World Annals"),
                CK3InstitutionSystem.L("诸国兴亡、称帝立号、和约攻伐与挟天子全览", "Major milestones across all realms"));

            // 6 枚类别筛选钮（2 行 × 3 列整齐铺开）
            RectTransform fRow1 = CK3DeJureNativeWindow.CreateHRow(box, 2f);
            CreateAnnalsFilterBtn(fRow1, FilterAll, CK3InstitutionSystem.L("全部", "All"));
            CreateAnnalsFilterBtn(fRow1, FilterWar, CK3InstitutionSystem.L("战争", "Wars"));
            CreateAnnalsFilterBtn(fRow1, FilterRiseFall, CK3InstitutionSystem.L("兴亡", "Rise/Fall"));

            RectTransform fRow2 = CK3DeJureNativeWindow.CreateHRow(box, 2f);
            CreateAnnalsFilterBtn(fRow2, FilterImperial, CK3InstitutionSystem.L("称帝", "Imperial"));
            CreateAnnalsFilterBtn(fRow2, FilterTreaty, CK3InstitutionSystem.L("和约", "Treaties"));
            CreateAnnalsFilterBtn(fRow2, FilterCurrentRealm, CK3InstitutionSystem.L("仅看当前国", "Current Realm"));

            CK3WanguoTheme.CreateFadingRule(box);

            List<ChronicleMilestone> rawAnnals = _annalsFilter == FilterCurrentRealm && _focusRealmId > 0L
                ? CK3KingdomArchive.GetMilestonesForRealm(_focusRealmId)
                : CK3KingdomArchive.GetGlobalAnnals(MaxAnnalsRows);
            List<ChronicleMilestone> sorted = CopyAndSortDescending(rawAnnals);

            int shown = 0;
            for (int i = 0; i < sorted.Count; i++)
            {
                ChronicleMilestone m = sorted[i];
                if (m == null || !MatchesAnnalsFilter(m, _annalsFilter)) continue;
                CreateMilestoneRow(box, shown, m, m.RelatedRealmId > 0L);
                shown++;
            }

            if (shown == 0)
            {
                CreateThemeText(box, CK3InstitutionSystem.L("该筛选类别下暂无编年大事记录。", "No matching annals in this filter."), 7, CK3WanguoTheme.ColDim, TextAnchor.MiddleLeft);
            }
        }

        private static void CreateAnnalsFilterBtn(Transform parent, int filter, string label)
        {
            CK3DeJureNativeWindow.CreateToggleButton(parent, label, _annalsFilter == filter, 14f, () =>
            {
                _annalsFilter = filter;
                OpenAndRefresh(true);
            }, 0f, true);
        }

        private static bool MatchesAnnalsFilter(ChronicleMilestone m, int filter)
        {
            if (filter == FilterAll || filter == FilterCurrentRealm) return true;
            string k = m.Kind ?? string.Empty;
            if (filter == FilterWar)
                return k.IndexOf("攻陷", StringComparison.Ordinal) >= 0 || k.IndexOf("战", StringComparison.Ordinal) >= 0 || k.IndexOf("政变", StringComparison.Ordinal) >= 0 || k.IndexOf("瓜分", StringComparison.Ordinal) >= 0;
            if (filter == FilterRiseFall)
                return k.IndexOf("立国", StringComparison.Ordinal) >= 0 || k.IndexOf("国灭", StringComparison.Ordinal) >= 0 || k.IndexOf("联统", StringComparison.Ordinal) >= 0;
            if (filter == FilterImperial)
                return k.IndexOf("称帝", StringComparison.Ordinal) >= 0 || k.IndexOf("立号", StringComparison.Ordinal) >= 0 || k.IndexOf("天子", StringComparison.Ordinal) >= 0 || k.IndexOf("修史", StringComparison.Ordinal) >= 0;
            if (filter == FilterTreaty)
                return k.IndexOf("和约", StringComparison.Ordinal) >= 0 || k.IndexOf("盟", StringComparison.Ordinal) >= 0 || k.IndexOf("和解", StringComparison.Ordinal) >= 0;
            return true;
        }

        // =========================================================================
        // 页签 3：世家谱系
        // =========================================================================

        private static void BuildGreatHousesTab()
        {
            RectTransform box = CK3WanguoTheme.CreateWanguoBox(_contentRoot, 6, 3f);
            CK3WanguoTheme.CreateWanguoScrollBanner(
                box,
                CK3InstitutionSystem.L("当世名门 · 世家谱系", "Great Houses & Dynasties"),
                CK3InstitutionSystem.L("依存续族人与执掌国势排次 · 点条目直查国史", "Sorted by power & living members"));
            CK3WanguoTheme.CreateFadingRule(box);

            List<GreatHouseRecord> houses = CK3KingdomArchive.GetGreatHouses();
            if (houses == null || houses.Count == 0)
            {
                CreateThemeText(box, CK3InstitutionSystem.L("当前天下尚未录得存续世家宗室。", "No living great houses recorded."), 7, CK3WanguoTheme.ColDim, TextAnchor.MiddleLeft);
                return;
            }

            int shown = Math.Min(houses.Count, MaxHouseRows);
            for (int i = 0; i < shown; i++)
            {
                GreatHouseRecord h = houses[i];
                if (h == null) continue;
                string rulerInfo = string.IsNullOrEmpty(h.NotableRulerName) ? string.Empty : string.Format(" · 名主:{0}", h.NotableRulerName);
                string left = string.Format("{0}. {1}氏  <color=#A3AEA6>始第{2}年 · {3}族人{4}</color>",
                    i + 1, SafeName(h.Name, "无名"), h.FoundedYear, h.AliveMembers, rulerInfo);
                bool hasRealm = h.PrimaryRealmId > 0L;
                string right = hasRealm ? string.Format("{0} ▸", SafeName(h.PrimaryRealmName, "查阅国史")) : CK3InstitutionSystem.L("散居诸邑", "Landless");

                if (hasRealm)
                {
                    long targetRealmId = h.PrimaryRealmId;
                    CreateInteractiveLedgerRow(box, i, left, right, CK3WanguoTheme.ColFg, CK3WanguoTheme.ColGold, () => Open(targetRealmId));
                }
                else
                {
                    CreateLedgerFactRow(box, i, left, right, CK3WanguoTheme.ColDim);
                }
            }
        }

        // =========================================================================
        // 页签 4：疆域回放（RLE 快照信息 + 全屏 3D 桌面政治/文化回放入口）
        // =========================================================================

        private static void BuildReplayTab()
        {
            RectTransform box = CK3WanguoTheme.CreateWanguoBox(_contentRoot, 6, 4f);
            int count = CK3MapReplaySystem.FrameCount;
            int minY = CK3MapReplaySystem.MinReplayYear;
            int maxY = CK3MapReplaySystem.MaxReplayYear;

            CK3WanguoTheme.CreateWanguoScrollBanner(
                box,
                CK3InstitutionSystem.L("古图演进 · 疆域历史回放", "Historical Map Replay"),
                string.Format("已收录 {0} 帧历史快照 · 第 {1} — {2} 年", count, minY, maxY));

            CreateThemeText(box,
                CK3InstitutionSystem.L(
                    "启动回放后将自动暂停沙盘演化、关闭本窗口，并直接在 3D 古风桌面上逐年播放各国疆域扩张与文化演变！可通过屏幕底部时间轴自由拖动年份、切换倍速与退出。",
                    "Starts full-screen 3D tabletop replay of borders or cultures with a bottom timeline scrubber."),
                7, CK3WanguoTheme.ColFg, TextAnchor.UpperLeft);

            CK3WanguoTheme.CreateFadingRule(box);

            CreateLedgerFactRow(box, 0, CK3InstitutionSystem.L("已录帧数", "Captured Frames"),
                string.Format("{0} 帧（上限 180 帧）", count), count > 0 ? CK3WanguoTheme.ColGold : CK3WanguoTheme.ColWarn);
            CreateLedgerFactRow(box, 1, CK3InstitutionSystem.L("历年跨度", "Year Span"),
                count > 0 ? string.Format("第 {0} 年 — 第 {1} 年", minY, maxY) : CK3InstitutionSystem.L("尚未录帧", "None"),
                CK3WanguoTheme.ColAzure);
            CreateLedgerFactRow(box, 0, CK3InstitutionSystem.L("当前帧纪要", "Current Frame"),
                CK3MapReplaySystem.CurrentFrameHeadline, CK3WanguoTheme.ColMuted);

            CK3WanguoTheme.CreateFadingRule(box);

            CK3DeJureNativeWindow.CreateToggleButton(box, CK3InstitutionSystem.L("▶ 启动政治疆域回放（全屏 3D 桌面）", "Start Political Replay"), true, 18f, () =>
            {
                string msg;
                bool ok = CK3MapReplaySystem.StartReplay(CK3MapReplaySystem.LayerPolitical, out msg);
                if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(msg)) TabletopControlUI.Instance.ShowToast(msg);
                if (ok) Close();
            }, 0f, true);

            CK3DeJureNativeWindow.CreateButton(box, CK3InstitutionSystem.L("▶ 启动文化演变回放（全屏 3D 桌面）", "Start Culture Replay"), 0f, 17f, () =>
            {
                string msg;
                bool ok = CK3MapReplaySystem.StartReplay(CK3MapReplaySystem.LayerCulture, out msg);
                if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(msg)) TabletopControlUI.Instance.ShowToast(msg);
                if (ok) Close();
            }, true);

            CK3DeJureNativeWindow.CreateButton(box, CK3InstitutionSystem.L("◆ 补录当前年份快照", "Capture Snapshot Now"), 0f, 16f, () =>
            {
                CK3MapReplaySystem.CaptureSnapshotNow(true);
                CK3HistoryBookSystem.SampleCurrentYear(true);
                if (TabletopControlUI.Instance != null)
                    TabletopControlUI.Instance.ShowToast(string.Format("已补录第 {0} 年疆域快照（共 {1} 帧）", Date.getCurrentYear(), CK3MapReplaySystem.FrameCount));
                OpenAndRefresh(false);
            }, true);
        }

        private static void BuildRealmDirectoryCard(List<FallenRealmRecord> notableRealms, long currentId)
        {
            RectTransform dirBox = CK3WanguoTheme.CreateWanguoBox(_contentRoot, 5, 2f);
            CreateSectionHeading(dirBox, string.Format(CK3InstitutionSystem.L("■ 古今诸国名录（共 {0} 国，点击查阅）", "■ Notable Realms ({0})"), notableRealms.Count));
            CK3WanguoTheme.CreateFadingRule(dirBox);

            int shown = Math.Min(notableRealms.Count, MaxRealmIndexRows);
            for (int i = 0; i < shown; i++)
            {
                FallenRealmRecord r = notableRealms[i];
                if (r == null) continue;
                bool isCurrent = r.Id == currentId;
                bool isExtinct = GetLiveKingdom(r.Id) == null && r.FallenYear > 0;
                string left = string.Format("{0}{1}（{2}）", isCurrent ? "▸ " : string.Empty, SafeName(r.Name, "古国"), CK3InstitutionSystem.TierLabel(r.Tier));
                string right = isExtinct
                    ? string.Format("灭于{0}年 · 峰{1}城", r.FallenYear, r.PeakCities)
                    : string.Format("存续 · 峰{0}城·{1}人", r.PeakCities, r.PeakPop);

                long targetId = r.Id;
                CreateInteractiveLedgerRow(dirBox, i, left, right,
                    isCurrent ? CK3WanguoTheme.ColGold : (isExtinct ? CK3WanguoTheme.ColMuted : CK3WanguoTheme.ColFg),
                    isExtinct ? CK3WanguoTheme.ColDim : CK3WanguoTheme.ColGood,
                    () =>
                    {
                        _focusRealmId = targetId;
                        _showRealmDirectory = false;
                        OpenAndRefresh(true);
                    });
            }
        }

        // =========================================================================
        // 「金碧輿圖」UGUI 细部组件构造器
        // =========================================================================

        private static void CreateFlagImage(Transform parent, Sprite flagSp, float width, float height)
        {
            GameObject go = new GameObject("FlagImg", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.sprite = flagSp != null ? flagSp : CK3WanguoTheme.SpriteWhite;
            img.color = flagSp != null ? Color.white : CK3WanguoTheme.ColPanel3;
            img.preserveAspect = true;
            img.raycastTarget = false;
            LayoutElement le = go.GetComponent<LayoutElement>();
            le.minWidth = width;
            le.preferredWidth = width;
            le.minHeight = height;
            le.preferredHeight = height;
        }

        private static RectTransform CreateSubCardRow(Transform parent, Color bgColor, int pad, float spacing)
        {
            GameObject go = new GameObject("SubCardRow", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.sprite = CK3WanguoTheme.SpriteWhite;
            img.color = bgColor;
            img.raycastTarget = false;

            HorizontalLayoutGroup hlg = go.GetComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(pad, pad, pad, pad);
            hlg.spacing = spacing;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            go.GetComponent<LayoutElement>().flexibleWidth = 1f;
            return go.GetComponent<RectTransform>();
        }

        private static void CreateMilestoneRow(Transform parent, int rowIndex, ChronicleMilestone m, bool clickableJump)
        {
            string kind = SafeName(m.Kind, "记事");
            string kindHex = MilestoneKindHex(kind);
            string body = string.Format("<color=#D3B26A>第{0}年</color> <color={1}>[{2}]</color> {3}",
                m.Year, kindHex, kind, SafeName(m.SummaryZh, string.Empty));

            if (clickableJump && m.RelatedRealmId > 0L)
            {
                long targetId = m.RelatedRealmId;
                string linkText = string.IsNullOrEmpty(m.RelatedRealmName) ? "▸ 查阅" : ("▸ " + m.RelatedRealmName);
                CreateInteractiveLedgerRow(parent, rowIndex, body, linkText, CK3WanguoTheme.ColFg, CK3WanguoTheme.ColGold, () => Open(targetId));
            }
            else
            {
                GameObject row = new GameObject("MilestoneRow", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
                row.transform.SetParent(parent, false);
                Image bg = row.GetComponent<Image>();
                bg.sprite = CK3WanguoTheme.SpriteWhite;
                bg.color = (rowIndex % 2 == 0) ? CK3WanguoTheme.ColPanel2 : CK3WanguoTheme.ColBgDeep;
                bg.raycastTarget = false;

                HorizontalLayoutGroup hlg = row.GetComponent<HorizontalLayoutGroup>();
                hlg.padding = new RectOffset(5, 5, 3, 3);
                hlg.spacing = 4f;
                hlg.childAlignment = TextAnchor.MiddleLeft;
                hlg.childControlWidth = true;
                hlg.childControlHeight = true;
                hlg.childForceExpandWidth = true;
                hlg.childForceExpandHeight = false;

                LayoutElement le = row.GetComponent<LayoutElement>();
                le.minHeight = 14f;
                le.flexibleWidth = 1f;

                CreateThemeText(row.transform, body, 7, CK3WanguoTheme.ColFg, TextAnchor.MiddleLeft);
            }
        }

        private static void CreateLedgerFactRow(Transform parent, int rowIndex, string label, string value, Color valColor)
        {
            GameObject row = new GameObject("FactRow", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            row.transform.SetParent(parent, false);
            Image bg = row.GetComponent<Image>();
            bg.sprite = CK3WanguoTheme.SpriteWhite;
            bg.color = (rowIndex % 2 == 0) ? CK3WanguoTheme.ColPanel2 : CK3WanguoTheme.ColBgDeep;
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
            lLe.minWidth = 52f;
            lLe.flexibleWidth = 0.42f;

            Text r = CreateThemeText(row.transform, value, 7, valColor, TextAnchor.MiddleRight);
            LayoutElement rLe = r.gameObject.AddComponent<LayoutElement>();
            rLe.flexibleWidth = 0.58f;
        }

        private static void CreateInteractiveLedgerRow(Transform parent, int rowIndex, string leftText, string rightText, Color leftColor, Color rightColor, UnityAction onClick)
        {
            GameObject row = new GameObject("LinkRow", typeof(RectTransform), typeof(Image), typeof(Button), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            row.transform.SetParent(parent, false);
            Image bg = row.GetComponent<Image>();
            bg.sprite = CK3WanguoTheme.SpriteWhite;
            bg.color = (rowIndex % 2 == 0) ? CK3WanguoTheme.ColPanel2 : CK3WanguoTheme.ColBgDeep;

            Button btn = row.GetComponent<Button>();
            btn.targetGraphic = bg;
            ColorBlock cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.30f, 1.24f, 1.06f, 1f);
            cb.pressedColor = new Color(0.84f, 0.80f, 0.72f, 1f);
            btn.colors = cb;
            if (onClick != null) btn.onClick.AddListener(onClick);

            HorizontalLayoutGroup hlg = row.GetComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(5, 5, 3, 3);
            hlg.spacing = 4f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            LayoutElement le = row.GetComponent<LayoutElement>();
            le.minHeight = 15f;
            le.flexibleWidth = 1f;

            Text l = CreateThemeText(row.transform, leftText, 7, leftColor, TextAnchor.MiddleLeft);
            LayoutElement lLe = l.gameObject.AddComponent<LayoutElement>();
            lLe.flexibleWidth = 0.72f;

            Text r = CreateThemeText(row.transform, rightText, 7, rightColor, TextAnchor.MiddleRight, FontStyle.Bold);
            LayoutElement rLe = r.gameObject.AddComponent<LayoutElement>();
            rLe.minWidth = 40f;
            rLe.flexibleWidth = 0.28f;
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

        private static void CreateSectionHeading(Transform parent, string heading)
        {
            CreateThemeText(parent, heading, 7, CK3WanguoTheme.ColGold, TextAnchor.MiddleLeft, FontStyle.Bold);
        }

        private static Text CreateThemeText(Transform parent, string content, int fontSize, Color color, TextAnchor align, FontStyle style = FontStyle.Normal)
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

        private static FallenRealmRecord ResolveFocusedRealm(List<FallenRealmRecord> notableRealms)
        {
            if (_focusRealmId > 0L)
            {
                FallenRealmRecord direct;
                if (CK3KingdomArchive.TryGetRecord(_focusRealmId, out direct) && direct != null) return direct;
                for (int i = 0; i < notableRealms.Count; i++)
                    if (notableRealms[i] != null && notableRealms[i].Id == _focusRealmId) return notableRealms[i];
            }
            return notableRealms.Count > 0 ? notableRealms[0] : null;
        }

        private static int FindRealmIndex(List<FallenRealmRecord> list, long id)
        {
            for (int i = 0; i < list.Count; i++)
                if (list[i] != null && list[i].Id == id) return i;
            return -1;
        }

        private static Kingdom GetLiveKingdom(long realmId)
        {
            if (realmId <= 0L || World.world == null || World.world.kingdoms == null) return null;
            Kingdom k = World.world.kingdoms.get(realmId);
            return (k != null && k.isAlive()) ? k : null;
        }

        private static string ResolveRulerDisplay(FallenRealmRecord rec, Kingdom live)
        {
            string rulerName = rec != null ? rec.LastRulerName : string.Empty;
            string clanName = rec != null ? rec.LastClan : string.Empty;
            if (live != null && live.hasKing() && live.king != null && live.king.isAlive())
            {
                rulerName = live.king.getName();
                if (live.king.hasClan() && live.king.clan != null && !string.IsNullOrEmpty(live.king.clan.name))
                    clanName = live.king.clan.name;
            }
            string r = string.IsNullOrEmpty(rulerName) ? "摄政议会" : rulerName;
            return string.IsNullOrEmpty(clanName) ? r : string.Format("{0} · {1}氏", r, clanName);
        }

        private static List<ChronicleMilestone> CopyAndSortDescending(List<ChronicleMilestone> src)
        {
            List<ChronicleMilestone> result = new List<ChronicleMilestone>(src != null ? src.Count : 0);
            if (src == null) return result;
            for (int i = 0; i < src.Count; i++)
                if (src[i] != null) result.Add(src[i]);
            result.Sort((a, b) => b.Year.CompareTo(a.Year));
            return result;
        }

        private static string MilestoneKindHex(string kind)
        {
            if (string.IsNullOrEmpty(kind)) return "#A3AEA6";
            if (kind.IndexOf("称帝", StringComparison.Ordinal) >= 0 || kind.IndexOf("立号", StringComparison.Ordinal) >= 0 || kind.IndexOf("天子", StringComparison.Ordinal) >= 0) return "#D3B26A";
            if (kind.IndexOf("国灭", StringComparison.Ordinal) >= 0 || kind.IndexOf("攻陷", StringComparison.Ordinal) >= 0 || kind.IndexOf("叛", StringComparison.Ordinal) >= 0 || kind.IndexOf("政变", StringComparison.Ordinal) >= 0) return "#E59A86";
            if (kind.IndexOf("和约", StringComparison.Ordinal) >= 0 || kind.IndexOf("盟", StringComparison.Ordinal) >= 0 || kind.IndexOf("联统", StringComparison.Ordinal) >= 0) return "#8DBCCB";
            if (kind.IndexOf("立国", StringComparison.Ordinal) >= 0) return "#94C49A";
            return "#DCB765";
        }

        private static string SafeName(string value, string fallback)
        {
            return string.IsNullOrEmpty(value) ? fallback : value;
        }
    }
}
