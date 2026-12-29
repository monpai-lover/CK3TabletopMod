using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace CK3TabletopMod
{
    /// <summary>
    /// Native WorldBox Stone-Framed CK3 Personal Ruler Diplomacy Window ("ck3_diplomacy").
    /// Mounted inside KingdomWindow! Lets players perform authentic CK3 monarch-to-monarch actions:
    /// - Live dual monarch pixel portraits, age, clan, gold &amp; personal Opinion (-100..+100) breakdown
    /// - Sway, Send Gift, Royal Marriage, Personal Alliance (expires on monarch death!), Break Alliance, Denounce, Murder Scheme
    /// - Casus Belli War Declarations (Conquest / De Jure Claim / Subjugation / Independence / Liberty / Claim Liege)
    /// - Offer Vassalization / Swear Fealty / Sue for Peace / Enforce Subjugation
    /// </summary>
    public static class CK3DiplomacyNativeWindow
    {
        public const string WindowId = "ck3_diplomacy";

        private static ScrollWindow _window;
        private static RectTransform _contentRoot;
        private static long _sourceKingdomId = -1L;
        private static long _targetKingdomId = -1L;
        private static bool _optDisarm10y = false;
        private static bool _optReparations = false;

        public static bool IsOpen
        {
            get { return _window != null && ScrollWindow.isCurrentWindow(WindowId); }
        }

        /// <summary>
        /// Opens diplomacy in spacious Wanguo Large Modal:
        /// - If playing Lord Mode as another kingdom, Source = Player Kingdom, Target = opened Kingdom.
        /// - Otherwise Source = opened Kingdom, Target = best neighbor/liege/vassal/enemy!
        /// </summary>
        public static void OpenForKingdomWindow(Kingdom openedKingdom)
        {
            if (openedKingdom == null || !openedKingdom.isAlive()) return;
            Kingdom playerK = CK3LordPlaySystem.IsActive ? CK3LordPlaySystem.GetPlayerKingdom() : null;
            if (playerK != null && playerK.isAlive() && playerK != openedKingdom)
            {
                Open(playerK, openedKingdom);
            }
            else
            {
                Kingdom bestTarget = PickDefaultTarget(openedKingdom);
                if (bestTarget == null)
                {
                    if (TabletopControlUI.Instance != null)
                        TabletopControlUI.Instance.ShowToast(CK3InstitutionSystem.L("当前地图暂无其他文明王国可开展外交。", "No other kingdom to engage in diplomacy."));
                    return;
                }
                Open(openedKingdom, bestTarget);
            }
        }

        public static void Open(Kingdom source, Kingdom target)
        {
            if (source == null || !source.isAlive() || target == null || !target.isAlive() || source == target) return;
            _sourceKingdomId = source.id;
            _targetKingdomId = target.id;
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
                _window.clickHide();
        }

        private static bool EnsureWindowCreated()
        {
            if (_window != null && _contentRoot != null) return true;
            _window = CK3DeJureNativeWindow.CreateNativeWindowShell(WindowId, "iconAlliance", out _contentRoot);
            return _window != null && _contentRoot != null;
        }

        private static Kingdom PickDefaultTarget(Kingdom src)
        {
            Kingdom liege = CK3TributarySystem.GetHegemon(src);
            if (liege != null && liege.isAlive()) return liege;
            List<Kingdom> vassals = CK3TributarySystem.GetVassals(src);
            if (vassals.Count > 0) return vassals[0];
            if (World.world == null || World.world.kingdoms == null || World.world.kingdoms.list == null) return null;
            List<Kingdom> list = World.world.kingdoms.list;
            Vector2 srcPos = src.capital != null ? src.capital.city_center : Vector2.zero;
            Kingdom nearest = null;
            float bestD2 = float.MaxValue;
            for (int i = 0; i < list.Count; i++)
            {
                Kingdom k = list[i];
                if (k == null || k == src || !k.isAlive() || !k.isCiv() || k.wild) continue;
                if (src.isEnemy(k)) return k;
                float d2 = k.capital != null ? (k.capital.city_center - srcPos).sqrMagnitude : 999999f;
                if (d2 < bestD2) { bestD2 = d2; nearest = k; }
            }
            return nearest;
        }

        private static void RebuildContent(bool resetScroll)
        {
            if (_contentRoot == null || World.world == null || World.world.kingdoms == null) return;
            Kingdom ka = World.world.kingdoms.get(_sourceKingdomId);
            Kingdom kb = World.world.kingdoms.get(_targetKingdomId);
            if (ka == null || !ka.isAlive() || kb == null || !kb.isAlive() || ka == kb)
            {
                Close();
                return;
            }

            if (_window != null && _window.titleText != null)
            {
                _window.titleText.text = CK3InstitutionSystem.L("CK3 君主外交", "CK3 Ruler Diplomacy");
            }

            for (int i = _contentRoot.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(_contentRoot.GetChild(i).gameObject);

            Actor ra = CK3PersonalDiplomacySystem.GetRulerOf(ka);
            Actor rb = CK3PersonalDiplomacySystem.GetRulerOf(kb);
            KingdomInstitution ia = CK3InstitutionSystem.GetInfo(ka);
            KingdomInstitution ib = CK3InstitutionSystem.GetInfo(kb);
            PersonalRelationRecord rec = (ra != null && rb != null) ? CK3PersonalDiplomacySystem.GetRecord(ra, rb, false) : null;

            List<OpinionModifier> mods;
            int opinion = CK3PersonalDiplomacySystem.EvaluateOpinion(ka, kb, out mods);

            // =================================================================
            // 1. Dual Monarch Header (Side-by-side live WorldBox pixel portraits!)
            // =================================================================
            RectTransform duoBox = CK3DeJureNativeWindow.CreateNativeBox(_contentRoot, 5, 4);
            RectTransform duoRow = CK3DeJureNativeWindow.CreateHRow(duoBox, 6f);

            BuildMonarchCard(duoRow, ka, ra, ia, CK3InstitutionSystem.L("己方", "Self"));
            BuildMonarchCard(duoRow, kb, rb, ib, CK3InstitutionSystem.L("目标", "Target"));

            // Status Badges
            List<string> badges = new List<string>(5);
            if (ka.isEnemy(kb)) badges.Add(CK3InstitutionSystem.L("交战中", "At War"));
            if (rec != null && rec.PersonalAlly) badges.Add(CK3InstitutionSystem.L("私人同盟", "Personal Ally"));
            if (rec != null && rec.Married) badges.Add(CK3InstitutionSystem.L("王室联姻", "Married"));
            if (rec != null && rec.Friend) badges.Add(CK3InstitutionSystem.L("挚友", "Friend"));
            if (rec != null && rec.Rival) badges.Add(CK3InstitutionSystem.L("宿敌", "Rival"));
            if (CK3TributarySystem.GetHegemon(ka) == kb) badges.Add(CK3InstitutionSystem.L("对方为宗主", "Target is Liege"));
            else if (CK3TributarySystem.GetHegemon(kb) == ka) badges.Add(CK3InstitutionSystem.L("对方为封臣", "Target is Vassal"));
            string puppetA, puppetB;
            if (CK3CourtDramaSystem.IsHoldingPuppetEmperor(ka, out puppetA))
                badges.Add(string.Format(CK3InstitutionSystem.L("己方挟天子·{0}", "Holds Emperor {0}"), puppetA));
            if (CK3CourtDramaSystem.IsHoldingPuppetEmperor(kb, out puppetB))
                badges.Add(string.Format(CK3InstitutionSystem.L("对方挟天子·{0}", "Target Holds {0}"), puppetB));
            if (CK3GrandStrategyExtras.HasHostageBetween(ka, kb))
                badges.Add(CK3InstitutionSystem.L("互派质子", "Hostage Pact"));
            AllianceBlocRecord blocA = CK3GrandStrategyExtras.GetBlocOf(ka);
            AllianceBlocRecord blocB = CK3GrandStrategyExtras.GetBlocOf(kb);
            if (blocA != null && blocB != null && blocA.Id == blocB.Id)
                badges.Add(CK3InstitutionSystem.L("同盟集团·", "Bloc·") + blocA.Name);

            if (badges.Count > 0)
            {
                CK3DeJureNativeWindow.CreatePillBanner(duoBox, string.Join(" · ", badges.ToArray()), "iconAlliance", "iconCrown",
                    ka.isEnemy(kb) ? CK3DeJureNativeWindow.ColRed : CK3DeJureNativeWindow.ColGold);
            }

            // T2: 4-Axis 6-State AI Diplomatic Posture ("看法": 敌视/戒备/可欺/友好/依附/中立)
            string postureLbl, postureReason;
            int posture = CK3PersonalDiplomacySystem.EvaluatePosture(kb, ka, out postureLbl, out postureReason);
            CK3DeJureNativeWindow.CreateStatRow(duoBox, 1,
                CK3InstitutionSystem.L("对方战略看法", "AI Posture"),
                string.Format("【{0}】 {1}", postureLbl, postureReason),
                CK3PersonalDiplomacySystem.PostureColor(posture), "iconAlliance");

            // Personal Opinion Meter + Itemized Modifier Breakdown
            Color opCol = opinion >= 30 ? CK3DeJureNativeWindow.ColGreen : (opinion >= -10 ? CK3DeJureNativeWindow.ColAmber : CK3DeJureNativeWindow.ColRed);
            CK3DeJureNativeWindow.CreateStatRow(duoBox, 0,
                CK3InstitutionSystem.L("君主私人好感", "Ruler Opinion"),
                string.Format("{0:+#;-#;0}  /  100", opinion),
                opCol, "iconKings");
            CK3DeJureNativeWindow.CreateProgressBar(duoBox, (opinion + 100f) / 200f, opCol);

            for (int mi = 0; mi < mods.Count && mi < 6; mi++)
            {
                OpinionModifier m = mods[mi];
                CK3DeJureNativeWindow.CreateStatRow(duoBox, mi % 2,
                    m.Label,
                    string.Format("{0:+#;-#;0}", m.Value),
                    m.Value >= 0 ? CK3DeJureNativeWindow.ColGreen : CK3DeJureNativeWindow.ColRed,
                    m.Value >= 0 ? "iconAlliance" : "iconWar");
            }

            // =================================================================
            // 2. Personal Ruler Actions (Sway, Gift, Marriage, Alliance, Scheme!)
            // =================================================================
            CK3DeJureNativeWindow.CreateFlankedSectionTitle(_contentRoot, CK3InstitutionSystem.L("君主私人外交", "Personal Actions"), "iconKings");
            RectTransform actBox = CK3DeJureNativeWindow.CreateNativeBox(_contentRoot, 4, 3);

            RectTransform r1 = CK3DeJureNativeWindow.CreateHRow(actBox, 3f);
            CK3DeJureNativeWindow.CreateButton(r1, CK3InstitutionSystem.L("拉拢关系", "Sway"), 0f, 17f, () =>
            {
                string m; CK3PersonalDiplomacySystem.TrySway(ka, kb, out m);
                Toast(m); RebuildContent(false);
            }, flexibleWidth: true);
            CK3DeJureNativeWindow.CreateButton(r1, CK3InstitutionSystem.L("赠礼(-30金)", "Gift(-30g)"), 0f, 17f, () =>
            {
                string m; CK3PersonalDiplomacySystem.TrySendGift(ka, kb, out m);
                Toast(m); RebuildContent(false);
            }, flexibleWidth: true);

            RectTransform r2 = CK3DeJureNativeWindow.CreateHRow(actBox, 3f);
            bool married = rec != null && rec.Married;
            bool allied = rec != null && rec.PersonalAlly;
            CK3DeJureNativeWindow.CreateToggleButton(r2,
                married ? CK3InstitutionSystem.L("已联姻 ✓", "Married ✓") : CK3InstitutionSystem.L("王室联姻", "Marry"),
                married, 17f, () =>
                {
                    string m; CK3PersonalDiplomacySystem.TryArrangeMarriage(ka, kb, out m);
                    Toast(m); RebuildContent(false);
                });
            CK3DeJureNativeWindow.CreateToggleButton(r2,
                allied ? CK3InstitutionSystem.L("解除同盟", "Break Ally") : CK3InstitutionSystem.L("私人结盟", "Ally"),
                allied, 17f, () =>
                {
                    string m;
                    if (allied) CK3PersonalDiplomacySystem.TryBreakPersonalAlliance(ka, kb, out m);
                    else CK3PersonalDiplomacySystem.TryFormPersonalAlliance(ka, kb, out m);
                    Toast(m); RebuildContent(false);
                });

            RectTransform r3 = CK3DeJureNativeWindow.CreateHRow(actBox, 3f);
            CK3DeJureNativeWindow.CreateButton(r3, CK3InstitutionSystem.L("斥责结仇", "Denounce"), 0f, 16f, () =>
            {
                string m; CK3PersonalDiplomacySystem.TryDenounce(ka, kb, out m);
                Toast(m); RebuildContent(false);
            }, flexibleWidth: true);
            CK3DeJureNativeWindow.CreateButton(r3, CK3InstitutionSystem.L("刺杀敌君(-55金)", "Murder(-55g)"), 0f, 16f, () =>
            {
                string m; CK3PersonalDiplomacySystem.TryMurderScheme(ka, kb, out m);
                Toast(m); RebuildContent(false);
            }, flexibleWidth: true);

            // T2: Fabricate 30y Claim / Annual Tribute (Chanyuan) / Subsidize Vassal
            RectTransform r4 = CK3DeJureNativeWindow.CreateHRow(actBox, 3f);
            Actor claimSigner = CK3CourtAuthority.Ruler(ka);
            CK3DeJureNativeWindow.CreateButton(r4, CK3InstitutionSystem.L("📜 造宣称(-35金)", "Claim(-35g)"), 0f, 16f, () =>
            {
                string m; CK3PersonalDiplomacySystem.TryFabricateClaimOnTarget(ka, kb, claimSigner, out m);
                Toast(m); RebuildContent(false);
            }, flexibleWidth: true);
            bool hasTribute = CK3TributarySystem.HasAnnualTributeBetween(ka, kb);
            CK3DeJureNativeWindow.CreateToggleButton(r4,
                hasTribute ? CK3InstitutionSystem.L("废除岁币", "End Trib") : CK3InstitutionSystem.L("💰 澶渊岁币", "Tribute"),
                hasTribute, 16f, () =>
                {
                    string m;
                    if (hasTribute) CK3TributarySystem.CancelAnnualTribute(ka, kb, out m);
                    else CK3TributarySystem.TrySignAnnualTribute(ka, kb, 15, out m);
                    Toast(m); RebuildContent(false);
                });
            if (CK3TributarySystem.GetHegemon(kb) == ka)
            {
                CK3DeJureNativeWindow.CreateButton(r4, CK3InstitutionSystem.L("拨款-30金", "Fund-30g"), 0f, 16f, () =>
                {
                    string m; CK3TributarySystem.TrySubsidizeVassal(ka, kb, 30, out m);
                    Toast(m); RebuildContent(false);
                }, flexibleWidth: true);
            }
            // T4: Royal Hostage Exchange, Diplomatic Crisis & Grand Strategy Blocs
            RectTransform r5 = CK3DeJureNativeWindow.CreateHRow(actBox, 3f);
            bool hasHostage = CK3GrandStrategyExtras.HasHostageBetween(ka, kb);
            CK3DeJureNativeWindow.CreateToggleButton(r5,
                hasHostage ? CK3InstitutionSystem.L("已换质子 ✓", "Hostage ✓") : CK3InstitutionSystem.L("🏛 互派质子", "Hostage"),
                hasHostage, 16f, () =>
                {
                    string m; CK3GrandStrategyExtras.TryExchangeHostage(ka, kb, out m);
                    Toast(m); RebuildContent(false);
                });
            CK3DeJureNativeWindow.CreateButton(r5, CK3InstitutionSystem.L("🔥 挑起危机", "Crisis"), 0f, 16f, () =>
            {
                string m;
                if (CK3GrandStrategyExtras.TryTriggerDiplomaticCrisis(ka, kb, out m))
                {
                    Toast(m);
                    CK3GrandStrategyNativeWindow.Open(ka, CK3GrandStrategyNativeWindow.TabCrisis);
                }
                else
                {
                    Toast(m);
                    RebuildContent(false);
                }
            }, flexibleWidth: true);
            CK3DeJureNativeWindow.CreateButton(r5, CK3InstitutionSystem.L("🌍 集团/大势", "Blocs"), 0f, 16f, () =>
            {
                CK3GrandStrategyNativeWindow.Open(ka, CK3GrandStrategyNativeWindow.TabBlocs);
            }, flexibleWidth: true);

            List<FabricatedClaimRecord> myClaims = CK3PersonalDiplomacySystem.GetActiveClaims(ka);
            if (myClaims.Count > 0)
            {
                CK3DeJureNativeWindow.CreateText(actBox,
                    string.Format("✦ 持有 {0} 份 30 年有效宣称（和约割地享 0.5× 折价！）", myClaims.Count),
                    6, CK3DeJureNativeWindow.ColGold, TextAnchor.MiddleCenter);
            }

            CK3DeJureNativeWindow.CreateText(actBox,
                CK3InstitutionSystem.L("提示：联姻与私人同盟仅绑定两位现任君主，任一君主去世后自动失效，需重新交涉！",
                    "Tip: Marriages & alliances are tied to both living monarchs and expire upon death."),
                6, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleCenter);

            // =================================================================
            // 3. War Declarations (Casus Belli) & Feudal Vassalization
            // =================================================================
            CK3DeJureNativeWindow.CreateFlankedSectionTitle(_contentRoot, CK3InstitutionSystem.L("战争宣称与宗主交涉", "War & Vassalage"), "iconWar");
            RectTransform warBox = CK3DeJureNativeWindow.CreateNativeBox(_contentRoot, 4, 3);

            bool atWar = ka.isEnemy(kb);
            bool targetIsLiege = CK3TributarySystem.GetHegemon(ka) == kb;
            int tierA = ia != null ? ia.Tier : 1;
            int tierB = ib != null ? ib.Tier : 1;
            string djTitle;
            bool isDjLiege = CK3InstitutionSystem.IsRightfulDeJureLiege(ka, kb, out djTitle);

            if (atWar)
            {
                War activeWar = CK3WarSystem.FindActiveWar(ka, kb);
                if (activeWar != null)
                {
                    CK3WarScoreBreakdown ws = CK3WarSystem.ComputeWarscore(activeWar);
                    bool weAreAtk = activeWar.isAttacker(ka);
                    int myScore = weAreAtk ? ws.Total : -ws.Total;
                    Color wsCol = myScore >= 25 ? CK3DeJureNativeWindow.ColGreen : (myScore >= -25 ? CK3DeJureNativeWindow.ColAmber : CK3DeJureNativeWindow.ColRed);
                    CK3DeJureNativeWindow.CreateStatRow(warBox, 0,
                        CK3InstitutionSystem.L("CK3 战分 (Warscore)", "Warscore"),
                        string.Format("{0:+#;-#;0}%", myScore), wsCol, "iconWar");
                    CK3DeJureNativeWindow.CreateProgressBar(warBox, (myScore + 100f) / 200f, wsCol);
                    CK3DeJureNativeWindow.CreateStatRow(warBox, 1,
                        CK3InstitutionSystem.L("占领 / 首都 / 会战", "Occ / Cap / Bat"),
                        string.Format("{0:+#;-#;0} / {1:+#;-#;0} / {2:+#;-#;0}",
                            weAreAtk ? ws.Occupation : -ws.Occupation,
                            weAreAtk ? ws.Capital : -ws.Capital,
                            weAreAtk ? ws.Battles : -ws.Battles),
                        CK3DeJureNativeWindow.ColCream, "iconCity");

                    // T1: Warscore-Budgeted Peace Draft (0.5x De Jure / 3x No-Claim / Exclave Penalty + 10y Disarm/Reparations!)
                    WarWinner ourWin = weAreAtk ? WarWinner.Attackers : WarWinner.Defenders;
                    PeaceTermsPreview preview = CK3WarSystem.BuildPeaceTermsPreview(activeWar, ourWin, _optDisarm10y, _optReparations);
                    CK3WanguoTheme.CreateFadingRule(warBox);
                    CK3DeJureNativeWindow.CreateText(warBox,
                        string.Format("📜 和约草案：{0}", preview.SummaryZh),
                        6, CK3DeJureNativeWindow.ColGold, TextAnchor.MiddleLeft);
                    for (int pi = 0; pi < preview.Cities.Count && pi < 4; pi++)
                    {
                        PeaceCityOffer co = preview.Cities[pi];
                        CK3DeJureNativeWindow.CreateText(warBox,
                            string.Format("  {0} {1} · 价码 {2} ({3})", co.Selected ? "✓" : "✗", co.CityName, co.Cost, co.Reason),
                            6, co.Selected ? CK3DeJureNativeWindow.ColGreen : CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleLeft);
                    }

                    RectTransform optRow = CK3DeJureNativeWindow.CreateHRow(warBox, 3f);
                    CK3DeJureNativeWindow.CreateToggleButton(optRow,
                        string.Format("裁军10年 (+{0}分)", CK3WarSystem.DisarmClauseCost),
                        _optDisarm10y, 15f, () => { _optDisarm10y = !_optDisarm10y; RebuildContent(false); });
                    CK3DeJureNativeWindow.CreateToggleButton(optRow,
                        string.Format("赔款10年 (+{0}分)", CK3WarSystem.ReparationsClauseCost),
                        _optReparations, 15f, () => { _optReparations = !_optReparations; RebuildContent(false); });

                    RectTransform pw1 = CK3DeJureNativeWindow.CreateHRow(warBox, 3f);
                    CK3DeJureNativeWindow.CreateButton(pw1, CK3InstitutionSystem.L("签署和约(按价割城)", "Enforce Terms"), 0f, 17f, () =>
                    {
                        string pm;
                        CK3WarSystem.TryEnforcePeaceWithTerms(activeWar, ourWin, _optDisarm10y, _optReparations, out pm);
                        Toast(pm);
                        RebuildContent(false);
                    }, flexibleWidth: true);
                    CK3DeJureNativeWindow.CreateButton(pw1, CK3InstitutionSystem.L("白和平停战", "White Peace"), 0f, 17f, () =>
                    {
                        CK3WarSystem.SettleWar(activeWar, WarWinner.Peace);
                        Toast(CK3InstitutionSystem.L("🕊 已缔结白和平停战（归还占领地）", "White peace signed."));
                        RebuildContent(false);
                    }, flexibleWidth: true);
                }
                else
                {
                    CK3DeJureNativeWindow.CreateButton(warBox, CK3InstitutionSystem.L("议和停战", "Sue Peace"), 0f, 18f, () =>
                    {
                        string m; CK3PersonalDiplomacySystem.TrySueForPeace(ka, kb, out m);
                        Toast(m); RebuildContent(false);
                    }, flexibleWidth: true);
                }
                CK3DeJureNativeWindow.CreateButton(warBox, CK3InstitutionSystem.L("武力迫降称臣", "Force Vassal"), 0f, 17f, () =>
                {
                    string m; CK3TributarySystem.ForceSubjugateInWar(ka, kb, out m);
                    Toast(m); RebuildContent(false);
                }, flexibleWidth: true);
            }
            else if (targetIsLiege)
            {
                int fw, lw;
                List<Kingdom> facAllies;
                List<string> facDetails;
                CK3TributarySystem.EstimateFactionPower(ka, out fw, out lw, out facAllies, out facDetails);
                CK3DeJureNativeWindow.CreateStatRow(warBox, 0,
                    CK3InstitutionSystem.L("独立派系军力 (看关系)", "Faction Power"),
                    string.Format("{0} vs {1} (+{2}家)", fw, lw, facAllies.Count),
                    fw >= lw ? CK3DeJureNativeWindow.ColGreen : CK3DeJureNativeWindow.ColAmber, "iconWar");
                for (int fi = 0; fi < facDetails.Count && fi < 4; fi++)
                {
                    CK3DeJureNativeWindow.CreateText(warBox, facDetails[fi], 6, CK3DeJureNativeWindow.ColCream, TextAnchor.MiddleLeft);
                }

                RectTransform lwRow = CK3DeJureNativeWindow.CreateHRow(warBox, 3f);
                CK3DeJureNativeWindow.CreateButton(lwRow, CK3InstitutionSystem.L("独立战争", "Indep War"), 0f, 18f, () =>
                {
                    string m; CK3PersonalDiplomacySystem.TryDeclareWarWithCB(ka, kb, CK3PersonalDiplomacySystem.CbIndependence, out m);
                    Toast(m); RebuildContent(false);
                }, flexibleWidth: true);
                CK3DeJureNativeWindow.CreateButton(lwRow, CK3InstitutionSystem.L("自由降权战", "Liberty"), 0f, 18f, () =>
                {
                    string m; CK3PersonalDiplomacySystem.TryDeclareWarWithCB(ka, kb, CK3PersonalDiplomacySystem.CbLiberty, out m);
                    Toast(m); RebuildContent(false);
                }, flexibleWidth: true);
                CK3DeJureNativeWindow.CreateButton(lwRow, CK3InstitutionSystem.L("夺位宣称", "Claim"), 0f, 18f, () =>
                {
                    string m; CK3PersonalDiplomacySystem.TryDeclareWarWithCB(ka, kb, CK3PersonalDiplomacySystem.CbClaimLiege, out m);
                    Toast(m); RebuildContent(false);
                }, flexibleWidth: true);
            }
            else
            {
                string truceReason;
                if (CK3WarSystem.HasActiveTruceOrDisarm(ka, kb, out truceReason))
                {
                    CK3DeJureNativeWindow.CreateText(warBox, "🕊 " + truceReason, 6, CK3DeJureNativeWindow.ColAmber, TextAnchor.MiddleCenter);
                }

                // T1: Pre-War Ultimatum ("先礼后兵" 战书 — demand land/vassalage/gold before war!)
                CK3DeJureNativeWindow.CreateButton(warBox,
                    CK3InstitutionSystem.L("📜 下达先礼后兵战书 (不战而屈 / 拒则开战)", "Send War Ultimatum"),
                    0f, 17f, () =>
                    {
                        int cb = (tierA > tierB && CK3TributarySystem.GetHegemon(kb) != ka)
                            ? CK3PersonalDiplomacySystem.CbSubjugation
                            : (isDjLiege ? CK3PersonalDiplomacySystem.CbDeJureClaim : CK3PersonalDiplomacySystem.CbConquest);
                        string um;
                        CK3WarSystem.TrySendWarUltimatum(ka, kb, cb, out um);
                        Toast(um);
                        RebuildContent(false);
                    }, flexibleWidth: true);

                RectTransform w1 = CK3DeJureNativeWindow.CreateHRow(warBox, 3f);
                CK3DeJureNativeWindow.CreateButton(w1, CK3InstitutionSystem.L("⚔ 征服宣战", "Conquest"), 0f, 18f, () =>
                {
                    string m; CK3PersonalDiplomacySystem.TryDeclareWarWithCB(ka, kb, CK3PersonalDiplomacySystem.CbConquest, out m);
                    Toast(m); RebuildContent(false);
                }, flexibleWidth: true);
                CK3DeJureNativeWindow.CreateButton(w1,
                    isDjLiege ? CK3InstitutionSystem.L("✦ 法理宣称战", "De Jure War") : CK3InstitutionSystem.L("法理宣称", "De Jure"),
                    0f, 18f, () =>
                    {
                        string m; CK3PersonalDiplomacySystem.TryDeclareWarWithCB(ka, kb, CK3PersonalDiplomacySystem.CbDeJureClaim, out m);
                        Toast(m); RebuildContent(false);
                    }, flexibleWidth: true);

                if (tierA > tierB && CK3TributarySystem.GetHegemon(kb) != ka)
                {
                    CK3DeJureNativeWindow.CreateButton(warBox, CK3InstitutionSystem.L("👑 发动迫使称臣战 (Subjugation CB)", "Subjugation War"), 0f, 17f, () =>
                    {
                        string m; CK3PersonalDiplomacySystem.TryDeclareWarWithCB(ka, kb, CK3PersonalDiplomacySystem.CbSubjugation, out m);
                        Toast(m); RebuildContent(false);
                    }, flexibleWidth: true);
                }

                // Diplomatic vassalization or swear fealty
                if (CK3TributarySystem.GetHegemon(kb) != ka && tierA > tierB)
                {
                    string vr; int vs = CK3TributarySystem.EvaluateVassalizationOffer(ka, kb, out vr);
                    int eff = vs + Mathf.RoundToInt(opinion * 0.35f);
                    CK3DeJureNativeWindow.CreateButton(warBox,
                        string.Format(CK3InstitutionSystem.L("劝降称臣 (含个人好感 {0:+#;-#;0})", "Offer Vassalage ({0:+#;-#;0})"), eff),
                        0f, 16f, () =>
                        {
                            string m; CK3TributarySystem.TryDiplomaticVassalize(ka, kb, out m);
                            Toast(m); RebuildContent(false);
                        }, flexibleWidth: true);
                }
                else if (CK3TributarySystem.GetHegemon(ka) == null && tierB > tierA)
                {
                    CK3DeJureNativeWindow.CreateButton(warBox, CK3InstitutionSystem.L("主动投效称臣", "Swear Fealty"), 0f, 16f, () =>
                    {
                        string m; CK3TributarySystem.TrySwearFealtyTo(ka, kb, out m);
                        Toast(m); RebuildContent(false);
                    }, flexibleWidth: true);
                }
            }

            // =================================================================
            // 3B. Royal Dungeon & Captives (T3 天牢俘虏 · 赎金/招降/处决/释还)
            // =================================================================
            List<CaptiveRecord> captives = CK3CourtDramaSystem.GetCaptivesOf(ka);
            CK3DeJureNativeWindow.CreateFlankedSectionTitle(_contentRoot,
                string.Format("{0} ({1})", CK3InstitutionSystem.L("己方天牢俘虏", "Royal Dungeon Captives"), captives.Count),
                "iconWar");
            RectTransform capBox = CK3DeJureNativeWindow.CreateNativeBox(_contentRoot, 4, 3);
            if (captives.Count == 0)
            {
                CK3DeJureNativeWindow.CreateText(capBox,
                    CK3InstitutionSystem.L("天牢暂空：攻破敌城（尤其是都城）时将擒获敌君/宗室/名将，可在此勒索赎金、招降、处决或释还。",
                        "Dungeon is empty. Capturing enemy cities (especially capitals) imprisons notables here."),
                    6, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleLeft);
            }
            else
            {
                int showCap = Math.Min(captives.Count, 8);
                for (int ci = 0; ci < showCap; ci++)
                {
                    CaptiveRecord cap = captives[ci];
                    long capId = cap.Id;
                    bool fromTarget = cap.OriginKingdomId == kb.id;
                    CK3DeJureNativeWindow.CreateStatRow(capBox, ci % 2,
                        string.Format("⛓ [{0}] {1}（{2}）", cap.RoleTag, cap.ActorName, cap.OriginKingdomName),
                        string.Format("赎金 {0}金 · 第{1}年", cap.RansomGold, cap.CapturedYear),
                        fromTarget ? CK3DeJureNativeWindow.ColGold : CK3DeJureNativeWindow.ColCream, "iconKings");

                    RectTransform cBtns = CK3DeJureNativeWindow.CreateHRow(capBox, 2f);
                    CK3DeJureNativeWindow.CreateButton(cBtns, CK3InstitutionSystem.L("赎金", "Ransom"), 0f, 14f, () =>
                    {
                        string cm; CK3CourtDramaSystem.TryRansomCaptive(ka, capId, out cm);
                        Toast(cm); RebuildContent(false);
                    }, flexibleWidth: true);
                    if (cap.RoleTag != "君主")
                    {
                        CK3DeJureNativeWindow.CreateButton(cBtns, CK3InstitutionSystem.L("招降", "Recruit"), 0f, 14f, () =>
                        {
                            string cm; CK3CourtDramaSystem.TryRecruitCaptive(ka, capId, out cm);
                            Toast(cm); RebuildContent(false);
                        }, flexibleWidth: true);
                    }
                    CK3DeJureNativeWindow.CreateButton(cBtns, CK3InstitutionSystem.L("处决", "Execute"), 0f, 14f, () =>
                    {
                        string cm; CK3CourtDramaSystem.TryExecuteCaptive(ka, capId, out cm);
                        Toast(cm); RebuildContent(false);
                    }, flexibleWidth: true);
                    CK3DeJureNativeWindow.CreateButton(cBtns, CK3InstitutionSystem.L("放还", "Release"), 0f, 14f, () =>
                    {
                        string cm; CK3CourtDramaSystem.TryReleaseCaptive(ka, capId, out cm);
                        Toast(cm); RebuildContent(false);
                    }, flexibleWidth: true);
                }
            }

            // =================================================================
            // 4. Quick Switch Target Ruler (switch between Neighbors/Vassals/Liege/Wars!)
            // =================================================================
            CK3DeJureNativeWindow.CreateFlankedSectionTitle(_contentRoot, CK3InstitutionSystem.L("切换外交对象", "Switch Target"), "iconKingdomList");
            RectTransform swBox = CK3DeJureNativeWindow.CreateNativeBox(_contentRoot, 4, 2);
            List<Kingdom> candidates = GatherCandidates(ka, kb);
            const int perRow = 3;
            for (int i = 0; i < candidates.Count && i < 12; i += perRow)
            {
                RectTransform sr = CK3DeJureNativeWindow.CreateHRow(swBox, 3f);
                for (int j = 0; j < perRow && i + j < candidates.Count; j++)
                {
                    Kingdom ck = candidates[i + j];
                    bool isCur = ck == kb;
                    string lbl = ck.name;
                    if (lbl.Length > 5) lbl = lbl.Substring(0, 5);
                    CK3DeJureNativeWindow.CreateToggleButton(sr, lbl, isCur, 15f, () =>
                    {
                        _targetKingdomId = ck.id;
                        RebuildContent(false);
                    });
                }
            }

            // Map Click Pickers + Swap Perspective
            RectTransform pickRow = CK3DeJureNativeWindow.CreateHRow(swBox, 3f);
            CK3DeJureNativeWindow.CreateButton(pickRow, CK3InstitutionSystem.L("🎯 地图选己方", "Pick Self"), 0f, 16f, () =>
            {
                Kingdom keepB = kb;
                Kingdom keepA = ka;
                CK3MapPickerSystem.BeginPickKingdom(
                    CK3InstitutionSystem.L("选择外交己方国", "Pick Self Kingdom"),
                    (picked) => { if (picked != keepB) Open(picked, keepB); else Open(keepA, keepB); },
                    () => Open(keepA, keepB));
            }, flexibleWidth: true);
            CK3DeJureNativeWindow.CreateButton(pickRow, CK3InstitutionSystem.L("🎯 地图选目标", "Pick Target"), 0f, 16f, () =>
            {
                Kingdom keepA = ka;
                Kingdom keepB = kb;
                CK3MapPickerSystem.BeginPickKingdom(
                    CK3InstitutionSystem.L("选择外交目标国", "Pick Target Kingdom"),
                    (picked) => { if (picked != keepA) Open(keepA, picked); else Open(keepA, keepB); },
                    () => Open(keepA, keepB));
            }, flexibleWidth: true);

            // Swap Perspective button
            CK3DeJureNativeWindow.CreateButton(swBox, CK3InstitutionSystem.L("⇄ 互换双方视角", "Swap Perspective"), 0f, 15f, () =>
            {
                long tmp = _sourceKingdomId;
                _sourceKingdomId = _targetKingdomId;
                _targetKingdomId = tmp;
                RebuildContent(false);
            }, flexibleWidth: true);

            if (resetScroll && _window != null)
            {
                ScrollRect sr = _window.GetComponentInChildren<ScrollRect>(true);
                if (sr != null) sr.verticalNormalizedPosition = 1f;
            }
            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(_contentRoot);
        }

        private static void BuildMonarchCard(Transform parent, Kingdom k, Actor ruler, KingdomInstitution info, string sideTag)
        {
            RectTransform col = CK3DeJureNativeWindow.CreateVCol(parent, 2f, flexibleWidth: true);
            CK3DeJureNativeWindow.CreateText(col, sideTag + " · " + k.name, 7, CK3DeJureNativeWindow.ColGold, TextAnchor.MiddleCenter);
            RectTransform avRow = CK3DeJureNativeWindow.CreateHRow(col, 4f);
            avRow.gameObject.GetComponent<HorizontalLayoutGroup>().childAlignment = TextAnchor.MiddleCenter;

            // 3:2 Live Woven National Flag beside Monarch Portrait
            Sprite flagSp = CK3NationalFlagSystem.GetFlagSprite(k);
            if (flagSp != null)
            {
                GameObject fg = new GameObject("RealmFlag", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
                fg.transform.SetParent(avRow, false);
                Image fi = fg.GetComponent<Image>();
                fi.sprite = flagSp;
                fi.color = Color.white;
                fi.preserveAspect = true;
                fi.raycastTarget = false;
                LayoutElement fle = fg.GetComponent<LayoutElement>();
                fle.minWidth = 36f;
                fle.preferredWidth = 36f;
                fle.minHeight = 24f;
                fle.preferredHeight = 24f;
            }

            CK3DeJureNativeWindow.BuildHolderVisualAvatar(avRow, k, ruler);
            string rName = ruler != null ? ruler.getName() : CK3InstitutionSystem.L("摄政", "Regent");
            int gold = ruler != null ? ruler.data.money : 0;
            CK3DeJureNativeWindow.CreateText(col, rName, 7, CK3DeJureNativeWindow.ColCream, TextAnchor.MiddleCenter);
            CK3DeJureNativeWindow.CreateText(col,
                string.Format("{0} · {1}金", CK3InstitutionSystem.TierLabel(info != null ? info.Tier : 1), gold),
                6, CK3DeJureNativeWindow.ColMuted, TextAnchor.MiddleCenter);
        }

        private static List<Kingdom> GatherCandidates(Kingdom src, Kingdom cur)
        {
            List<Kingdom> res = new List<Kingdom>(12);
            HashSet<long> seen = new HashSet<long> { src.id };
            Action<Kingdom> add = (x) =>
            {
                if (x != null && x.isAlive() && x.isCiv() && !x.wild && seen.Add(x.id)) res.Add(x);
            };
            add(cur);
            add(CK3TributarySystem.GetHegemon(src));
            foreach (War w in src.getWars())
            {
                if (w != null && !w.hasEnded())
                {
                    add(w.main_attacker == src ? w.main_defender : w.main_attacker);
                }
            }
            List<Kingdom> vas = CK3TributarySystem.GetVassals(src);
            for (int i = 0; i < vas.Count && res.Count < 8; i++) add(vas[i]);
            if (World.world != null && World.world.kingdoms != null && World.world.kingdoms.list != null)
            {
                List<Kingdom> all = World.world.kingdoms.list;
                for (int i = 0; i < all.Count && res.Count < 12; i++) add(all[i]);
            }
            return res;
        }

        private static void Toast(string msg)
        {
            if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(msg))
                TabletopControlUI.Instance.ShowToast(msg);
        }
    }
}
