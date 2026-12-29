using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace CK3TabletopMod
{
    /// <summary>
    /// Native WorldBox Stone-Framed Internal Affairs Window ("ck3_internal_affairs").
    /// Dedicated kingdom interior hub for:
    ///   1. 内部起义与治安 (Domestic unrest monitor, pending uprising events, active rebel wars, appease/grant)
    ///   2. 地方发展与建设 (Per-city population/power, province specialization cycling, invest gold, move capital)
    ///   3. 封臣关系与契约 (Sorted by personal opinion! Council seats, tax contracts, revoke, diplomacy, play vassal)
    /// </summary>
    public static class CK3InternalAffairsNativeWindow
    {
        public const string WindowId = "ck3_internal_affairs";

        private static ScrollWindow _window = null;
        private static RectTransform _contentRoot = null;
        private static long _kingdomId = -1L;

        public static bool IsOpen
        {
            get { return _window != null && ScrollWindow.isCurrentWindow(WindowId); }
        }

        public static void Open(Kingdom k)
        {
            if (k == null || !k.isAlive())
            {
                if (TabletopControlUI.Instance != null)
                    TabletopControlUI.Instance.ShowToast(CK3InstitutionSystem.L("暂无有效王国可查看内政。", "No valid kingdom."));
                return;
            }
            _kingdomId = k.id;
            if (_window == null || _contentRoot == null)
            {
                _window = CK3DeJureNativeWindow.CreateNativeWindowShell(WindowId, "iconCity", out _contentRoot);
                if (_window == null || _contentRoot == null) return;
            }
            RebuildContent(true);
            CK3DeJureNativeWindow.ShowWindowReliable(_window, WindowId);
            CK3DeJureNativeWindow.EnsureScrollHierarchyActive(_window, _contentRoot);
        }

        public static void Close()
        {
            if (_window != null && ScrollWindow.isCurrentWindow(WindowId))
                _window.clickHide();
        }

        private static int ComputeCityUnrest(Kingdom k, City c, KingdomInstitution info)
        {
            if (k == null || c == null || !c.isAlive()) return 0;
            if (c == k.capital || c.isCapitalCity()) return 0;
            return CK3UprisingEventSystem.GetCityUnrest(c);
        }

        private static void RebuildContent(bool resetScroll)
        {
            if (_contentRoot == null || World.world == null || World.world.kingdoms == null) return;
            Kingdom k = World.world.kingdoms.get(_kingdomId);
            if (k == null || !k.isAlive()) { Close(); return; }

            KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
            if (_window != null && _window.titleText != null)
                _window.titleText.text = CK3InstitutionSystem.L("内政总览 · ", "Internal Affairs · ") + k.name;

            for (int i = _contentRoot.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(_contentRoot.GetChild(i).gameObject);

            int curCities = k.countCities();
            int capCities = k.getMaxCities();
            int cBonus = CK3InstitutionSystem.GetCK3CityCapBonus(k);
            int mandate = info != null ? info.Mandate : 65;
            int shownTier = (info != null && info.PrimaryTitleTier >= CK3InstitutionSystem.TierCounty) ? info.PrimaryTitleTier : (info != null ? info.Tier : 1);
            List<Kingdom> vassals = CK3TributarySystem.GetVassals(k);

            // =================================================================
            // 0. Realm Header (Layered Architectural Panorama + Tinted Heraldry Crest!) + Quick Actions
            // =================================================================
            RectTransform hdr = CK3DeJureNativeWindow.CreateNativeBox(_contentRoot, 5, 3);
            CK3HeraldryBannerAssets.CreateRealmHeroBanner(
                hdr,
                k,
                string.Format("{0} · {1}", k.name, CK3InstitutionSystem.TierLabel(shownTier)),
                string.Format("{0} · 天命 {1}/100 · {2} 城邑",
                    info != null ? CK3InstitutionSystem.GovLabel(info.Gov) : "封建制",
                    mandate, curCities));

            // Compact Woven National Flag & Customization Row (国旗形制)
            RectTransform flagBar = CK3DeJureNativeWindow.CreateHRow(hdr, 3f);
            Sprite curFlagSp = CK3NationalFlagSystem.GetFlagSprite(k);
            if (curFlagSp != null)
            {
                GameObject fg = new GameObject("FlagPreview", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
                fg.transform.SetParent(flagBar, false);
                Image fi = fg.GetComponent<Image>();
                fi.sprite = curFlagSp;
                fi.color = Color.white;
                fi.preserveAspect = true;
                fi.raycastTarget = false;
                LayoutElement fle = fg.GetComponent<LayoutElement>();
                fle.minWidth = 30f;
                fle.preferredWidth = 30f;
                fle.minHeight = 20f;
                fle.preferredHeight = 20f;
            }
            Text flagLbl = CK3DeJureNativeWindow.CreateText(flagBar,
                CK3InstitutionSystem.L("国旗：", "Flag: ") + CK3NationalFlagSystem.GetFlagDescriptionZh(k),
                6, CK3DeJureNativeWindow.ColGold, TextAnchor.MiddleLeft);
            flagLbl.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            CK3DeJureNativeWindow.CreateButton(flagBar, CK3InstitutionSystem.L("换旗", "Rand"), 26f, 15f, () =>
            {
                string fm;
                CK3NationalFlagSystem.TryRandomizeFlag(k, out fm);
                Toast(fm);
                RebuildContent(false);
            });
            CK3DeJureNativeWindow.CreateButton(flagBar, CK3InstitutionSystem.L("换分割", "Div"), 30f, 15f, () =>
            {
                string fm;
                CK3NationalFlagSystem.TryCycleFlagDivision(k, out fm);
                Toast(fm);
                RebuildContent(false);
            });
            CK3DeJureNativeWindow.CreateButton(flagBar, CK3InstitutionSystem.L("换徽记", "Emb"), 30f, 15f, () =>
            {
                string fm;
                CK3NationalFlagSystem.TryCycleFlagEmblem(k, out fm);
                Toast(fm);
                RebuildContent(false);
            });

            Color capCol = curCities > capCities ? CK3DeJureNativeWindow.ColRed : CK3DeJureNativeWindow.ColGreen;
            CK3DeJureNativeWindow.CreateStatRow(hdr, 0,
                CK3InstitutionSystem.L("直辖城邑 / 上限", "Domain / Cap"),
                string.Format("{0} / {1}  (含体制 {2:+#;-#;0})", curCities, capCities, cBonus),
                capCol, "iconCity");
            CK3DeJureNativeWindow.CreateStatRow(hdr, 1,
                CK3InstitutionSystem.L("人口 / 封臣 / 君主私库", "Pop / Vassals / Gold"),
                string.Format("{0}人 · {1}封臣 · {2}金",
                    k.getPopulationPeople(), vassals.Count, (k.hasKing() && k.king != null) ? k.king.data.money : 0),
                CK3DeJureNativeWindow.ColCream, "iconPopulation");

            CK3MetaWideWindowPatches.RealmLinks(hdr, k);
            RectTransform hBtns = CK3DeJureNativeWindow.CreateHRow(hdr, 3f);
            CK3DeJureNativeWindow.CreateButton(hBtns, CK3InstitutionSystem.L("🎯 地图选国", "Pick Realm"), 0f, 16f, () =>
            {
                Kingdom prev = k;
                CK3MapPickerSystem.BeginPickKingdom(
                    CK3InstitutionSystem.L("选择要管理内政的王国", "Pick Realm"),
                    (picked) => Open(picked),
                    () => Open(prev));
            }, flexibleWidth: true);
            CK3DeJureNativeWindow.CreateButton(hBtns, CK3InstitutionSystem.L("🔎 查探起义", "Unrest"), 0f, 16f, () =>
            {
                string um;
                CK3UprisingEventSystem.TriggerCheckNow(k, out um);
                Toast(um);
                RebuildContent(false);
            }, flexibleWidth: true);
            CK3DeJureNativeWindow.CreateButton(hBtns, CK3InstitutionSystem.L("📖 史册", "Wiki"), 0f, 16f, () =>
            {
                CK3EncyclopediaNativeWindow.Open(k.id);
            }, flexibleWidth: true);
            CK3DeJureNativeWindow.CreateButton(hBtns, CK3InstitutionSystem.L("🌍 大势", "World"), 0f, 16f, () =>
            {
                CK3GrandStrategyNativeWindow.Open(k, 0);
            }, flexibleWidth: true);

            string puppetEmpName;
            if (CK3CourtDramaSystem.IsHoldingPuppetEmperor(k, out puppetEmpName))
            {
                RectTransform pupRow = CK3DeJureNativeWindow.CreateHRow(hdr, 3f);
                CK3DeJureNativeWindow.CreateText(pupRow,
                    string.Format("👑 挟天子以令诸侯：奉迎「{0}」（每年威望 +3）", puppetEmpName),
                    6, CK3DeJureNativeWindow.ColGold, TextAnchor.MiddleLeft)
                    .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                CK3DeJureNativeWindow.CreateButton(pupRow, CK3InstitutionSystem.L("归政释放", "Release"), 42f, 15f, () =>
                {
                    string pm;
                    CK3CourtDramaSystem.ReleasePuppetEmperor(k, out pm);
                    Toast(pm);
                    RebuildContent(false);
                });
            }

            if (curCities > capCities)
            {
                CK3DeJureNativeWindow.CreateToggleButton(hdr,
                    string.Format("分封超额直辖 ({0}/{1} → 放完封臣)", curCities, capCities),
                    true, 17f, () =>
                    {
                        string rm;
                        CK3TributarySystem.ReleaseExcessDomainAsVassals(k, 32, out rm);
                        Toast(rm);
                        RebuildContent(false);
                    });
            }
            else if (curCities < capCities && vassals.Count > 0)
            {
                CK3DeJureNativeWindow.CreateToggleButton(hdr,
                    string.Format("收回封臣领地 ({0}/{1} · 空余{2}城)", curCities, capCities, capCities - curCities),
                    true, 17f, () =>
                    {
                        string rm;
                        CK3TributarySystem.TryReclaimVassalLand(k, null, out rm);
                        Toast(rm);
                        RebuildContent(false);
                    });
            }

            // =================================================================
            // 0B. 朝廷诏令 (3 槽 · 5 年期长期国策，直接取自《萬國沙盤》詔令系统！)
            // =================================================================
            List<ActiveDecreeRecord> activeDecrees = CK3DecreeSystem.GetActiveDecrees(k);
            int curYearNow = Date.getCurrentYear();
            CK3DeJureNativeWindow.CreateFlankedSectionTitle(_contentRoot,
                string.Format("{0} ({1}/{2})", CK3InstitutionSystem.L("朝廷诏令 · 5年长期国策", "Court Decrees"), activeDecrees.Count, CK3DecreeSystem.MaxDecrees),
                "iconCrown");
            RectTransform decBox = CK3DeJureNativeWindow.CreateNativeBox(_contentRoot, 4, 3);

            if (activeDecrees.Count == 0)
            {
                CK3DeJureNativeWindow.CreateText(decBox,
                    CK3InstitutionSystem.L("尚无颁行诏令（最多同时颁行 3 道长期国策，每年自动生效）。", "No active royal decrees (max 3)."),
                    6, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleLeft);
            }
            else
            {
                for (int di = 0; di < activeDecrees.Count; di++)
                {
                    ActiveDecreeRecord dr = activeDecrees[di];
                    int slotIdx = di;
                    RectTransform dRow = CK3DeJureNativeWindow.CreateHRow(decBox, 2f);
                    CK3DeJureNativeWindow.CreateText(dRow,
                        string.Format("📜 {0}（余 {1} 年）· {2}", CK3DecreeSystem.DecreeLabel(dr.Type), dr.YearsLeft(curYearNow), CK3DecreeSystem.DecreeDesc(dr.Type)),
                        6, CK3DeJureNativeWindow.ColGold, TextAnchor.MiddleLeft)
                        .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                    CK3DeJureNativeWindow.CreateButton(dRow, CK3InstitutionSystem.L("废止", "End"), 30f, 14f, () =>
                    {
                        string cm;
                        CK3DecreeSystem.TryCancelDecree(k, slotIdx, out cm);
                        Toast(cm);
                        RebuildContent(false);
                    });
                }
            }

            if (activeDecrees.Count < CK3DecreeSystem.MaxDecrees)
            {
                CK3WanguoTheme.CreateFadingRule(decBox);
                RectTransform dBtns1 = CK3DeJureNativeWindow.CreateHRow(decBox, 2f);
                RectTransform dBtns2 = CK3DeJureNativeWindow.CreateHRow(decBox, 2f);
                for (int dt = 0; dt < CK3DecreeSystem.DecreeTypeCount; dt++)
                {
                    int dtype = dt;
                    bool has = CK3DecreeSystem.HasDecree(k, dtype);
                    string lbl = string.Format("{0}(-{1}金)", CK3DecreeSystem.DecreeLabel(dtype), CK3DecreeSystem.GetIssueCostGold(dtype));
                    RectTransform targetRow = dt < 3 ? dBtns1 : dBtns2;
                    CK3DeJureNativeWindow.CreateToggleButton(targetRow, lbl, has, 15f, () =>
                    {
                        string dm;
                        CK3DecreeSystem.TryIssueDecree(k, dtype, out dm);
                        Toast(dm);
                        RebuildContent(false);
                    });
                }
            }

            // =================================================================
            // 0C. 东亚科举人才池 & 春季朝会 (T3 官僚选贤 + 每年一次大朝会)
            // =================================================================
            List<ExamScholar> scholars = CK3CourtDramaSystem.GetExamScholars(k);
            bool canSpring = CK3CourtDramaSystem.CanHoldSpringCourtThisYear(k);
            CK3DeJureNativeWindow.CreateFlankedSectionTitle(_contentRoot,
                string.Format("{0} ({1}名进士)", CK3InstitutionSystem.L("科举选贤与春季朝会", "Imperial Exams & Spring Court"), scholars.Count),
                "iconKings");
            RectTransform examBox = CK3DeJureNativeWindow.CreateNativeBox(_contentRoot, 4, 3);

            // Spring Court 1/year 3-ministry choice
            CK3DeJureNativeWindow.CreateStatRow(examBox, 0,
                CK3InstitutionSystem.L("春季大朝会 (每年限 1 次)", "Spring Court (1/yr)"),
                canSpring ? CK3InstitutionSystem.L("待召开", "Ready") : CK3InstitutionSystem.L("今年已开", "Held"),
                canSpring ? CK3DeJureNativeWindow.ColGreen : CK3DeJureNativeWindow.ColMuted, "iconCrown");
            if (canSpring)
            {
                RectTransform scRow = CK3DeJureNativeWindow.CreateHRow(examBox, 2f);
                CK3DeJureNativeWindow.CreateButton(scRow, CK3InstitutionSystem.L("户部·减税(-10动荡)", "Revenue(-10)"), 0f, 15f, () =>
                {
                    string sm; CK3CourtDramaSystem.TryHoldSpringCourt(k, 0, out sm);
                    Toast(sm); RebuildContent(false);
                }, flexibleWidth: true);
                CK3DeJureNativeWindow.CreateButton(scRow, CK3InstitutionSystem.L("兵部·募卒(+4精兵)", "War(+4)"), 0f, 15f, () =>
                {
                    string sm; CK3CourtDramaSystem.TryHoldSpringCourt(k, 1, out sm);
                    Toast(sm); RebuildContent(false);
                }, flexibleWidth: true);
                CK3DeJureNativeWindow.CreateButton(scRow, CK3InstitutionSystem.L("礼部·修史(+6天命)", "Rites(+6M)"), 0f, 15f, () =>
                {
                    string sm; CK3CourtDramaSystem.TryHoldSpringCourt(k, 2, out sm);
                    Toast(sm); RebuildContent(false);
                }, flexibleWidth: true);
            }

            CK3WanguoTheme.CreateFadingRule(examBox);

            // Imperial Exam talent pool + manual open exam (-30g)
            RectTransform exHdr = CK3DeJureNativeWindow.CreateHRow(examBox, 3f);
            CK3DeJureNativeWindow.CreateText(exHdr,
                string.Format("📜 殿试进士池（{0}/6 · 官僚/天朝每3年自动开科）", scholars.Count),
                6, CK3DeJureNativeWindow.ColGold, TextAnchor.MiddleLeft)
                .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            CK3DeJureNativeWindow.CreateButton(exHdr, CK3InstitutionSystem.L("开科(-30金)", "Exam(-30g)"), 52f, 15f, () =>
            {
                string em; CK3CourtDramaSystem.TryHoldExamNow(k, out em);
                Toast(em); RebuildContent(false);
            });

            if (scholars.Count == 0)
            {
                CK3DeJureNativeWindow.CreateText(examBox,
                    CK3InstitutionSystem.L("人才池暂无待任进士，可点击「开科(-30金)」录取状元/榜眼/探花并委派治城。",
                        "No scholars in pool. Hold an Imperial Exam (-30g) to recruit scholars."),
                    6, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleLeft);
            }
            else
            {
                for (int si = 0; si < scholars.Count; si++)
                {
                    ExamScholar sc = scholars[si];
                    int sIdx = si;
                    RectTransform sr = CK3DeJureNativeWindow.CreateHRow(examBox, 2f);
                    CK3DeJureNativeWindow.CreateText(sr,
                        string.Format("🎓 [{0}] {1} · 专长:{2} (第{3}年)", sc.RankTitle, sc.Name, sc.Specialty, sc.Year),
                        6, CK3DeJureNativeWindow.ColCream, TextAnchor.MiddleLeft)
                        .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                    CK3DeJureNativeWindow.CreateButton(sr, CK3InstitutionSystem.L("委派治城", "Appoint"), 44f, 14f, () =>
                    {
                        string am; CK3CourtDramaSystem.TryAppointScholarToCity(k, sIdx, null, out am);
                        Toast(am); RebuildContent(false);
                    });
                }
            }

            // =================================================================
            // 1. 内部起义与治安 (Uprising Events, Active Revolts & Unrest Monitor)
            // =================================================================
            CK3DeJureNativeWindow.CreateFlankedSectionTitle(_contentRoot,
                CK3InstitutionSystem.L("内部起义与治安", "Uprisings & Unrest"), "iconWar");
            RectTransform upBox = CK3DeJureNativeWindow.CreateNativeBox(_contentRoot, 4, 3);

            // T2: Grand Chaos Alert + Quick Policing Law Row
            int boilCnt, totCnt;
            if (CK3UprisingEventSystem.IsRealmInGrandChaos(k, out boilCnt, out totCnt))
            {
                CK3DeJureNativeWindow.CreatePillBanner(upBox,
                    string.Format("🔥 天下大乱！{0}/{1} 城动荡沸腾（天命 -4/年）", boilCnt, totCnt),
                    "iconWar", "iconWar", CK3DeJureNativeWindow.ColRed);
            }
            int curPolLaw = CK3UprisingEventSystem.GetPolicingLaw(k);
            RectTransform polRow = CK3DeJureNativeWindow.CreateHRow(upBox, 2f);
            for (int pl = 0; pl < 3; pl++)
            {
                int lawId = pl;
                CK3DeJureNativeWindow.CreateToggleButton(polRow, CK3UprisingEventSystem.PolicingLawLabel(lawId), curPolLaw == lawId, 14f, () =>
                {
                    string pm;
                    CK3UprisingEventSystem.SetPolicingLaw(k, lawId, out pm);
                    Toast(pm);
                    RebuildContent(false);
                });
            }

            CK3UprisingEventData pev = CK3UprisingEventSystem.PendingEvent;
            if (pev != null && (pev.KingdomId == k.id || CK3TributarySystem.IsInRealmOf(World.world.kingdoms.get(pev.KingdomId), k)))
            {
                CK3DeJureNativeWindow.CreateToggleButton(upBox,
                    string.Format("🔥 待决起义事件：{0} ({1})", pev.CityName, pev.KindTag),
                    true, 18f, () => CK3UprisingEventSystem.OpenEventWindow());
            }

            // Active rebel / uprising wars inside realm
            int activeRevolts = 0;
            foreach (War w in k.getWars())
            {
                if (w == null || !w.isAlive() || w.hasEnded()) continue;
                Kingdom other = w.main_attacker == k ? w.main_defender : w.main_attacker;
                if (other == null) continue;
                int fwKind = CK3TributarySystem.GetFeudalWarKind(w);
                bool isInternal = fwKind > 0 || CK3UprisingEventSystem.IsUprisingKingdom(other) || CK3TributarySystem.IsInRealmOf(other, k);
                if (!isInternal) continue;
                activeRevolts++;
                CK3WarScoreBreakdown ws = CK3WarSystem.ComputeWarscore(w);
                bool weAtk = w.isAttacker(k);
                int myWs = weAtk ? ws.Total : -ws.Total;

                RectTransform wr = CK3DeJureNativeWindow.CreateHRow(upBox, 2f);
                CK3DeJureNativeWindow.CreateText(wr,
                    string.Format("⚔ {0} [{1}] {2:+#;-#;0}%", other.name, fwKind > 0 ? CK3TributarySystem.GetFeudalWarLabel(fwKind) : "起义", myWs),
                    6, CK3DeJureNativeWindow.ColRed, TextAnchor.MiddleLeft)
                    .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                CK3DeJureNativeWindow.CreateButton(wr, CK3InstitutionSystem.L("平叛", "Crush"), 30f, 15f, () =>
                {
                    CK3WarSystem.SettleWar(w, weAtk ? WarWinner.Attackers : WarWinner.Defenders);
                    Toast(string.Format("⚔ 已结算平定与 {0} 的叛乱！", other.name));
                    RebuildContent(false);
                });
                CK3DeJureNativeWindow.CreateButton(wr, CK3InstitutionSystem.L("停战", "Peace"), 30f, 15f, () =>
                {
                    CK3WarSystem.SettleWar(w, WarWinner.Peace);
                    Toast("已停战议和。");
                    RebuildContent(false);
                });
            }

            if (activeRevolts == 0 && (pev == null || pev.KingdomId != k.id))
            {
                CK3DeJureNativeWindow.CreateText(upBox,
                    CK3InstitutionSystem.L("暂无进行中的国内起义或叛变战争。", "No active domestic revolts."),
                    6, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleLeft);
            }

            // Highest-unrest cities quick table (up to 6)
            List<KeyValuePair<City, int>> restive = new List<KeyValuePair<City, int>>(16);
            if (k.cities != null)
            {
                for (int i = 0; i < k.cities.Count; i++)
                {
                    City c = k.cities[i];
                    if (c == null || !c.isAlive() || c == k.capital || c.isCapitalCity()) continue;
                    restive.Add(new KeyValuePair<City, int>(c, ComputeCityUnrest(k, c, info)));
                }
            }
            restive.Sort((a, b) => b.Value.CompareTo(a.Value));

            int showRestive = Math.Min(restive.Count, 6);
            for (int i = 0; i < showRestive; i++)
            {
                City c = restive[i].Key;
                int score = restive[i].Value;
                Color uCol = score >= 45 ? CK3DeJureNativeWindow.ColRed : (score >= 28 ? CK3DeJureNativeWindow.ColAmber : CK3DeJureNativeWindow.ColGreen);
                RectTransform cr = CK3DeJureNativeWindow.CreateHRow(upBox, 2f);
                CK3DeJureNativeWindow.CreateText(cr,
                    string.Format("{0} · 动荡 {1}", c.name, score),
                    6, uCol, TextAnchor.MiddleLeft)
                    .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
                CK3DeJureNativeWindow.CreateButton(cr, CK3InstitutionSystem.L("安抚-20金", "Calm"), 44f, 14f, () =>
                {
                    Actor ruler = k.hasKing() ? k.king : null;
                    if (ruler == null || ruler.data.money < 20)
                    {
                        Toast("君主私库不足 20 金！");
                        return;
                    }
                    ruler.data.money -= 20;
                    CK3UprisingEventSystem.AdjustCityUnrest(c, -22);
                    if (info != null)
                    {
                        info.Mandate = Math.Min(100, info.Mandate + 2);
                        if (k.data != null) k.data.set("ck3_mandate", info.Mandate);
                    }
                    Toast(string.Format("💰 已拨 20 金安抚「{0}」（动荡 -22，天命 +2）！", c.name));
                    RebuildContent(false);
                });
                CK3DeJureNativeWindow.CreateButton(cr, CK3InstitutionSystem.L("定位", "Go"), 26f, 14f, () =>
                {
                    if (World.world.move_camera != null) World.world.move_camera.focusOn(c.city_center);
                });
            }

            // =================================================================
            // 2. 地方发展与建设 (Local Province Development & Specialization)
            // =================================================================
            CK3DeJureNativeWindow.CreateFlankedSectionTitle(_contentRoot,
                string.Format("{0} ({1})", CK3InstitutionSystem.L("地方发展与行省建设", "Local Development"), curCities),
                "iconCity");
            RectTransform devBox = CK3DeJureNativeWindow.CreateNativeBox(_contentRoot, 4, 3);

            if (k.cities != null && k.cities.Count > 0)
            {
                int showDev = Math.Min(k.cities.Count, 12);
                for (int i = 0; i < showDev; i++)
                {
                    City c = k.cities[i];
                    if (c == null || !c.isAlive()) continue;
                    bool isCap = c == k.capital;
                    int pt = CK3InstitutionSystem.GetCityProvType(c);
                    string pName = CK3InstitutionSystem.ProvLabel(pt);

                    RectTransform dr = CK3DeJureNativeWindow.CreateHRow(devBox, 2f);
                    CK3DeJureNativeWindow.CreateText(dr,
                        string.Format("{0}{1} ({2}人) [{3}]", isCap ? "★" : "•", c.name, c.getPopulationPeople(), pName),
                        6, isCap ? CK3DeJureNativeWindow.ColGold : CK3DeJureNativeWindow.ColCream, TextAnchor.MiddleLeft)
                        .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

                    CK3DeJureNativeWindow.CreateButton(dr, CK3InstitutionSystem.L("专精", "Spec"), 28f, 14f, () =>
                    {
                        int next = (pt + 1) % CK3InstitutionSystem.ProvTypeCount;
                        CK3InstitutionSystem.GodSetCityProvType(c, next);
                        Toast(string.Format("🏛 「{0}」行省专精切换为：{1}", c.name, CK3InstitutionSystem.ProvLabel(next)));
                        RebuildContent(false);
                    });
                    CK3DeJureNativeWindow.CreateButton(dr, CK3InstitutionSystem.L("兴建", "Build"), 28f, 14f, () =>
                    {
                        Actor ruler = k.hasKing() ? k.king : null;
                        if (ruler == null || ruler.data.money < 25)
                        {
                            Toast("需 25 君主金币投资地方兴建！");
                            return;
                        }
                        ruler.data.money -= 25;
                        if (c.leader != null && c.leader.isAlive()) c.leader.data.money += 25;
                        if (info != null)
                        {
                            info.Mandate = Math.Min(100, info.Mandate + 1);
                            if (k.data != null) k.data.set("ck3_mandate", info.Mandate);
                        }
                        Toast(string.Format("🏗 已投资 25 金兴建「{0}」（交付城主并提升天命 +1）", c.name));
                        RebuildContent(false);
                    });
                    if (!isCap)
                    {
                        CK3DeJureNativeWindow.CreateButton(dr, CK3InstitutionSystem.L("迁都", "Cap"), 26f, 14f, () =>
                        {
                            k.capital = c;
                            Toast(string.Format("👑 已将 {0} 迁都至「{1}」！", k.name, c.name));
                            RebuildContent(false);
                        });
                    }
                }
                if (k.cities.Count > showDev)
                {
                    CK3DeJureNativeWindow.CreateText(devBox,
                        string.Format("… 另有 {0} 座城邑未展开（超额城邑建议分封）", k.cities.Count - showDev),
                        6, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleCenter);
                }
            }

            // =================================================================
            // 3. 封臣关系与契约处理 (Sorted by lowest Opinion first — spot threats!)
            // =================================================================
            CK3DeJureNativeWindow.CreateFlankedSectionTitle(_contentRoot,
                string.Format("{0} ({1})", CK3InstitutionSystem.L("封臣关系与契约 (按好感升序)", "Vassal Relations"), vassals.Count),
                "iconKings");
            RectTransform vBox = CK3DeJureNativeWindow.CreateNativeBox(_contentRoot, 4, 3);

            if (vassals.Count == 0)
            {
                CK3DeJureNativeWindow.CreateText(vBox,
                    CK3InstitutionSystem.L("当前暂无旗下封臣（超额直辖自动分封，或在外交窗口劝降低阶邻国）。", "No vassals yet."),
                    6, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleCenter);
            }
            else
            {
                List<OpinionModifier> tmpMods;
                List<KeyValuePair<Kingdom, int>> vOps = new List<KeyValuePair<Kingdom, int>>(vassals.Count);
                for (int i = 0; i < vassals.Count; i++)
                {
                    Kingdom vk = vassals[i];
                    int op = CK3PersonalDiplomacySystem.EvaluateOpinion(k, vk, out tmpMods);
                    vOps.Add(new KeyValuePair<Kingdom, int>(vk, op));
                }
                vOps.Sort((a, b) => a.Value.CompareTo(b.Value));

                for (int i = 0; i < vOps.Count && i < 16; i++)
                {
                    Kingdom vk = vOps[i].Key;
                    int op = vOps[i].Value;
                    bool reb = CK3TributarySystem.IsRebellingAgainstLiege(vk);
                    bool seat = CK3TributarySystem.HasCouncilSeat(vk);
                    bool withhold = CK3TributarySystem.IsWithholdingTribute(vk);
                    int ob = CK3TributarySystem.GetObligation(vk);
                    Color opCol = reb ? CK3DeJureNativeWindow.ColRed : (op >= 25 ? CK3DeJureNativeWindow.ColGreen : (op >= -10 ? CK3DeJureNativeWindow.ColAmber : CK3DeJureNativeWindow.ColRed));

                    string tags = (reb ? "[叛乱]" : "") + (seat ? "[议席]" : "") + (withhold ? "[拒贡]" : "");
                    CK3DeJureNativeWindow.CreateStatRow(vBox, i % 2,
                        string.Format("{0} ({1}城) {2}", vk.name, vk.countCities(), tags),
                        string.Format("好感 {0:+#;-#;0} · {1}", op, CK3TributarySystem.GetObligationLabel(ob)),
                        opCol, reb ? "iconWar" : "iconCrown");
                    CK3DeJureNativeWindow.CreateProgressBar(vBox, (op + 100f) / 200f, opCol);

                    RectTransform vb = CK3DeJureNativeWindow.CreateHRow(vBox, 2f);
                    CK3DeJureNativeWindow.CreateButton(vb, CK3InstitutionSystem.L("外交", "Diplo"), 0f, 14f, () =>
                    {
                        CK3DiplomacyNativeWindow.Open(k, vk);
                    }, flexibleWidth: true);
                    CK3DeJureNativeWindow.CreateButton(vb, CK3InstitutionSystem.L("拨款", "Fund"), 28f, 14f, () =>
                    {
                        string sm;
                        CK3TributarySystem.TrySubsidizeVassal(k, vk, 30, out sm);
                        Toast(sm);
                        RebuildContent(false);
                    });
                    CK3DeJureNativeWindow.CreateToggleButton(vb, seat ? CK3InstitutionSystem.L("撤议席", "NoSeat") : CK3InstitutionSystem.L("赐议席", "Seat"),
                        seat, 14f, () =>
                        {
                            string sm;
                            CK3TributarySystem.TryToggleCouncilSeatByLiege(k, vk, out sm);
                            Toast(sm);
                            RebuildContent(false);
                        });
                    CK3DeJureNativeWindow.CreateButton(vb, ob > 0 ? CK3InstitutionSystem.L("宽税", "LowTax") : CK3InstitutionSystem.L("加税", "HiTax"), 0f, 14f, () =>
                    {
                        int next = ob > 0 ? ob - 1 : ob + 1;
                        string om;
                        CK3TributarySystem.TrySetObligationByLiege(k, vk, next, out om);
                        Toast(om);
                        RebuildContent(false);
                    }, flexibleWidth: true);
                    CK3DeJureNativeWindow.CreateButton(vb, CK3InstitutionSystem.L("收回", "Rev"), 30f, 14f, () =>
                    {
                        string rm;
                        CK3TributarySystem.TryReclaimVassalLand(k, vk, out rm);
                        Toast(rm);
                        RebuildContent(false);
                    });
                    CK3DeJureNativeWindow.CreateButton(vb, CK3InstitutionSystem.L("扮演", "Play"), 28f, 14f, () =>
                    {
                        CK3LordPlaySystem.AssumeControlOfKingdom(vk);
                    });
                }
            }

            if (resetScroll && _window != null)
            {
                ScrollRect sr = _window.GetComponentInChildren<ScrollRect>(true);
                if (sr != null) sr.verticalNormalizedPosition = 1f;
            }
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(_contentRoot);
        }

        private static void Toast(string msg)
        {
            if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(msg))
                TabletopControlUI.Instance.ShowToast(msg);
        }
    }
}
