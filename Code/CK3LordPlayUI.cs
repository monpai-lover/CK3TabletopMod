using System;
using System.Collections.Generic;
using UnityEngine;

namespace CK3TabletopMod
{
    /// <summary>
    /// Tier 4 (#111): CK3-Style Playable Lord Mode HUD, Clickable 3D Army Badges, Right-Click Army Marching,
    /// Outliner, Diplomacy Bar, Narrative Event Card & Succession Summary Card.
    /// Everything is wired into PlayerControl.isOverUI to guarantee zero click-through!
    /// </summary>
    public class CK3LordPlayUI : MonoBehaviour
    {
        public static CK3LordPlayUI Instance { get; private set; }

        private bool _stylesReady;
        private Texture2D _badgeOwnTex;
        private Texture2D _badgeSelTex;
        private Texture2D _badgeEnemyTex;
        private Texture2D _badgeNeutralTex;
        private Texture2D _barBgTex;
        private Texture2D _barStressOkTex;
        private Texture2D _barStressHighTex;

        private GUIStyle _panelStyle;
        private GUIStyle _sectionStyle;
        private GUIStyle _titleStyle;
        private GUIStyle _bodyStyle;
        private GUIStyle _mutedStyle;
        private GUIStyle _btnStyle;
        private GUIStyle _btnActiveStyle;
        private GUIStyle _btnDangerStyle;
        private GUIStyle _badgeOwnStyle;
        private GUIStyle _badgeSelStyle;
        private GUIStyle _badgeEnemyStyle;
        private GUIStyle _badgeNeutralStyle;

        private Rect _rulerCardRect;
        private Rect _outlinerRect;
        private Rect _modalRect;
        private Rect _popoverRect;
        private bool _outlinerExpanded = true;
        private bool _decisionsExpanded = true;
        private bool _goalsExpanded = false;
        private int _popoverMode = 0; // 0=none, 1=Treasury, 2=CityCap, 3=Mandate
        private Vector2 _outlinerScroll;
        private readonly List<Rect> _armyBadgeRects = new List<Rect>(64);

        // Right-click short-press army march tracking (zero conflict with Alt+RMB camera orbit!)
        private bool _rmbTracking;
        private float _rmbDownTime;
        private Vector2 _rmbDownPos;
        private bool _lmbTracking;
        private Vector2 _lmbDownPos;

        public static bool IsPointerOverUI()
        {
            if (Instance == null) return false;
            return Instance.CheckPointerOverUI();
        }

        private void Awake()
        {
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            DestroyTex(ref _badgeOwnTex);
            DestroyTex(ref _badgeSelTex);
            DestroyTex(ref _badgeEnemyTex);
            DestroyTex(ref _badgeNeutralTex);
            DestroyTex(ref _barBgTex);
            DestroyTex(ref _barStressOkTex);
            DestroyTex(ref _barStressHighTex);
        }

        private void Update()
        {
            if (CK3NativeEngine.IsActive || SmoothLoader.isLoading() || World.world == null || MapBox.width <= 0) return;

            if (!IsTypingInUi() && Input.GetKeyDown(KeyCode.F5))
            {
                TabletopControlUI.SuppressVanillaHotkeysUntil = Time.unscaledTime + 0.25f;
                CK3LordPlaySystem.ToggleLordMode();
            }

            if (!CK3LordPlaySystem.IsActive || CK3GodPowers.Editing || ScrollWindow.isWindowActive() ||
                CK3WanguoModalShell.IsOpen || CK3MapReplaySystem.IsReplaying) return;

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (CK3LordPlaySystem.ActiveSuccessionCard != null)
                {
                    CK3LordPlaySystem.DismissSuccessionCard();
                }
                else if (CK3LordPlaySystem.SelectedArmyId > 0)
                {
                    CK3LordPlaySystem.SelectArmy(-1);
                }
            }

            HandleArmyAndDiplomacyClicks();
        }

        private void HandleArmyAndDiplomacyClicks()
        {
            bool altHeld = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            bool overAnyUi = CheckPointerOverUI() ||
                             CK3WanguoModalShell.IsPointerOverUI() ||
                             TabletopControlUI.IsPointerOverControlUI() ||
                             CK3InstitutionPanelUI.IsPointerOverPanel() ||
                             MapModeBridge.IsPointerOverQuickBar();

            // 1. Right-click march command when player has selected an army (short non-Alt click)
            if (Input.GetMouseButtonDown(1))
            {
                if (!altHeld && !overAnyUi && CK3LordPlaySystem.SelectedArmyId > 0)
                {
                    _rmbTracking = true;
                    _rmbDownTime = Time.unscaledTime;
                    _rmbDownPos = Input.mousePosition;
                }
                else
                {
                    _rmbTracking = false;
                }
            }
            if (_rmbTracking && Input.GetMouseButtonUp(1))
            {
                _rmbTracking = false;
                float dt = Time.unscaledTime - _rmbDownTime;
                float dist = Vector2.Distance(_rmbDownPos, (Vector2)Input.mousePosition);
                if (!altHeld && dt <= 0.35f && dist <= 12.0f && CK3LordPlaySystem.SelectedArmyId > 0)
                {
                    WorldTile target = World.world.getMouseTilePos();
                    if (target != null)
                    {
                        CK3LordPlaySystem.IssueMarchOrder(CK3LordPlaySystem.SelectedArmyId, target);
                    }
                }
            }

            // 2. Left-click on foreign territory updates Diplomacy quick-bar target
            if (Input.GetMouseButtonDown(0))
            {
                _lmbTracking = !overAnyUi && !altHeld;
                _lmbDownPos = Input.mousePosition;
            }
            if (_lmbTracking && Input.GetMouseButtonUp(0))
            {
                _lmbTracking = false;
                if (Vector2.Distance(_lmbDownPos, (Vector2)Input.mousePosition) <= 8.0f)
                {
                    WorldTile tile = World.world.getMouseTilePos();
                    Kingdom pk = CK3LordPlaySystem.GetPlayerKingdom();
                    if (tile != null && tile.zone != null && tile.zone.city != null && tile.zone.city.kingdom != null)
                    {
                        Kingdom clicked = tile.zone.city.kingdom;
                        if (clicked.isAlive() && clicked.isCiv() && clicked != pk)
                        {
                            CK3LordPlaySystem.InspectedForeignKingdomId = clicked.id;
                        }
                    }
                }
            }
        }

        private bool CheckPointerOverUI()
        {
            Vector2 guiPos = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);

            for (int i = 0; i < _armyBadgeRects.Count; i++)
            {
                if (_armyBadgeRects[i].Contains(guiPos)) return true;
            }
            if (!CK3LordPlaySystem.IsActive) return false;

            if (_rulerCardRect.width > 1f && _rulerCardRect.Contains(guiPos)) return true;
            if (_outlinerRect.width > 1f && _outlinerRect.Contains(guiPos)) return true;
            if (_modalRect.width > 1f && _modalRect.Contains(guiPos)) return true;
            if (_popoverRect.width > 1f && _popoverRect.Contains(guiPos)) return true;
            return false;
        }

        private void OnGUI()
        {
            _armyBadgeRects.Clear();
            _rulerCardRect = Rect.zero;
            _outlinerRect = Rect.zero;
            _modalRect = Rect.zero;
            _popoverRect = Rect.zero;

            if (CK3NativeEngine.IsActive || SmoothLoader.isLoading() || World.world == null || MapBox.width <= 0) return;
            if (!TabletopConfig.Enabled || CK3WanguoModalShell.IsOpen || ScrollWindow.isWindowActive() ||
                CK3MapReplaySystem.IsReplaying || CK3GodPowers.Editing) return;

            EnsureStyles();

            if (CK3LordPlaySystem.IsActive)
            {
                // 1. Bottom-Left CK3 Ruler Card
                DrawRulerCard();

                // 2. Top-Right Collapsible Realm Outliner
                DrawOutliner();
            }

            // 3. Clickable CK3 Army Badges over 3D Banners (occluded cleanly behind all UI & modals!)
            DrawArmyBadges();

            if (!CK3LordPlaySystem.IsActive) return;

            // The live docket owns all decisions. A narrow notice leaves the map
            // visible and can be revisited after closing a case without ruling.
            Kingdom currentRealm = CK3LordPlaySystem.GetPlayerKingdom();
            if (currentRealm == null || ScrollWindow.isWindowActive()) return;
            if (TabletopConfig.EnableInstitutions)
            {
                if (CK3InstitutionSystem.Ready) DrawCourtNotice(currentRealm);
            }
            // Keep standalone Lord Mode usable if institutions are disabled.
            else if (CK3CourtDramaSystem.PendingPlayerHostageChoice?.HolderKingdomId == currentRealm.id)
            {
                DrawHostageEmperorModal(CK3CourtDramaSystem.PendingPlayerHostageChoice);
            }
            else if (CK3CourtDramaSystem.PendingPlayerCourtCrisis?.KingdomId == currentRealm.id)
            {
                DrawCourtCrisisModal(CK3CourtDramaSystem.PendingPlayerCourtCrisis);
            }
            else if (CK3TributarySystem.ActivePlayerFactionUltimatum?.LiegeId == currentRealm.id)
            {
                DrawFactionUltimatumModal(CK3TributarySystem.ActivePlayerFactionUltimatum);
            }
            else if (CK3WarSystem.PendingPlayerUltimatum?.TargetId == currentRealm.id)
            {
                DrawUltimatumModal(CK3WarSystem.PendingPlayerUltimatum);
            }
            else if (CK3LordPlaySystem.ActiveSuccessionCard != null)
            {
                DrawSuccessionModal(CK3LordPlaySystem.ActiveSuccessionCard);
            }
            else if (CK3LordPlaySystem.ActiveEvent != null)
            {
                DrawEventModal(CK3LordPlaySystem.ActiveEvent);
            }

            if (_popoverMode > 0)
            {
                DrawStatBreakdownPopover(CK3LordPlaySystem.GetPlayerKingdom());
            }
        }

        private void DrawCourtNotice(Kingdom realm)
        {
            string notice = CK3CourtWindow.UrgentNotice(realm);
            if (notice == null) return;
            float right = _outlinerRect.width > 0 ? _outlinerRect.x - 8f : Screen.width - 12f;
            float width = Mathf.Min(right - 12f, 310f);
            if (width < 200f) return; // The ruler card also carries the inbox.
            float left = Mathf.Min((Screen.width - width) * .5f, right - width);
            _modalRect = new Rect(left, 48f, width, 32f);
            CK3WanguoTheme.DrawPennantBadge(_modalRect, notice, 0);
            if (GUI.Button(_modalRect, GUIContent.none, GUIStyle.none))
            {
                _popoverMode = 0;
                CK3CourtWindow.Open(realm);
            }
        }

        private void DrawArmyBadges()
        {
            // Never bleed army badges on top of WorldBox modal windows, Nation Wiki Modal, or Historical Map Replay!
            if (ScrollWindow.isWindowActive() || CK3WanguoModalShell.IsOpen || CK3MapReplaySystem.IsReplaying) return;
            if (CK3LordPlaySystem.IsActive &&
                (CK3LordPlaySystem.ActiveSuccessionCard != null ||
                 CK3LordPlaySystem.ActiveEvent != null ||
                 CK3CourtDramaSystem.PendingPlayerHostageChoice != null ||
                 CK3CourtDramaSystem.PendingPlayerCourtCrisis != null ||
                 CK3TributarySystem.ActivePlayerFactionUltimatum != null ||
                 CK3WarSystem.PendingPlayerUltimatum != null)) return;

            CK3Warfare3DRenderer war = CK3Warfare3DRenderer.Instance;
            Camera cam = World.world.camera;
            if (war == null || cam == null || war.VisibleArmies.Count == 0) return;
            float paperLerp = PaperMapRenderer.Instance != null ? PaperMapRenderer.Instance.CurrentPaperLerp : 0.0f;
            if (paperLerp > 0.92f) return;

            // Exact top Y of WorldBox's vanilla bottom Tab toolbar (automatically relaxes when user collapses Tab!)
            float bottomSafeY = VanillaTabToggleController.GetVanillaBottomBarTopGuiY();
            if (bottomSafeY <= 44f) return;

            int maxBadges = Mathf.Min(war.VisibleArmies.Count, 28);
            for (int i = 0; i < maxBadges; i++)
            {
                CK3Warfare3DRenderer.VisibleArmyMarker m = war.VisibleArmies[i];
                Vector3 sp = cam.WorldToScreenPoint(new Vector3(m.WorldPos.x, m.WorldPos.y, m.WorldPos.z - 2.6f));
                if (sp.z <= 0.1f) continue;

                float gx = sp.x;
                float gy = Screen.height - sp.y;
                if (gx < 10f || gx > Screen.width - 10f || gy < 42f || gy > bottomSafeY - 12f) continue;

                string label = string.Format("◆ {0} | {1}", m.UnitCount, Shorten(m.KingdomName, 6));
                if (m.HasOrder) label += " ▸";

                float w = Mathf.Clamp(64f + label.Length * 6.5f, 76f, 152f);
                Rect r = new Rect(gx - w * 0.5f, gy - 11f, w, 22f);

                // Occlude cleanly behind bottom vanilla Tab bar, F8 Control Panel, Institution Panel, MapMode Bar & Lord HUD!
                if (r.yMax > bottomSafeY) continue;
                if (TabletopControlUI.OverlapsControlUI(r) ||
                    CK3InstitutionPanelUI.OverlapsPanelUI(r) ||
                    MapModeBridge.OverlapsQuickBar(r)) continue;
                if (_rulerCardRect.width > 1f && _rulerCardRect.Overlaps(r)) continue;
                if (_outlinerRect.width > 1f && _outlinerRect.Overlaps(r)) continue;

                _armyBadgeRects.Add(r);

                GUIStyle st = m.IsSelected
                    ? _badgeSelStyle
                    : (m.IsPlayerOwned ? _badgeOwnStyle : (m.IsPlayerEnemy ? _badgeEnemyStyle : _badgeNeutralStyle));

                if (GUI.Button(r, label, st))
                {
                    if (m.IsPlayerOwned)
                    {
                        CK3LordPlaySystem.SelectArmy(m.ArmyId);
                        if (TabletopControlUI.Instance != null)
                        {
                            TabletopControlUI.Instance.ShowToast(CK3InstitutionSystem.L(
                                "已选中军团（" + m.UnitCount + "人）— 右键地图任意陆地或敌城行军进攻！",
                                "Army Selected (" + m.UnitCount + ") — Right-click land or enemy city to march!"));
                        }
                    }
                    else if (CK3LordPlaySystem.IsActive && m.KingdomId > 0)
                    {
                        CK3LordPlaySystem.InspectedForeignKingdomId = m.KingdomId;
                    }
                }
            }
        }

        private void DrawRulerCard()
        {
            Kingdom k = CK3LordPlaySystem.GetPlayerKingdom();
            Actor ruler = CK3LordPlaySystem.GetPlayerRuler();
            KingdomInstitution info = k != null ? CK3InstitutionSystem.GetInfo(k) : null;

            float cardW = 442f;
            float cardH = k == null ? 132f : (_decisionsExpanded ? 348f : 228f);
            _rulerCardRect = new Rect(12f, Screen.height - cardH - 42f, cardW, cardH);

            GUILayout.BeginArea(_rulerCardRect, _panelStyle);

            // Header bar with live animated WorldBox pixel ruler portrait + Tinted Medieval Heraldry Crest!
            GUILayout.BeginHorizontal();
            if (k != null)
            {
                Rect portRect = GUILayoutUtility.GetRect(62f, 70f, GUILayout.Width(62f), GUILayout.Height(70f));
                int pTier = info != null ? info.Tier : CK3InstitutionSystem.TierKingdom;
                int pGov = info != null ? info.Gov : CK3InstitutionSystem.GovFeudal;
                CK3PixelPortraitHelper.DrawLiveActorPortrait(portRect, ruler, k, pTier, pGov);
                CK3HeraldryBannerAssets.DrawHeraldryCrestIMGUI(
                    new Rect(portRect.xMax - 22f, portRect.yMax - 22f, 22f, 22f), k);
                GUILayout.Space(6f);
            }
            GUILayout.BeginVertical();
            string headerTitle = k != null
                ? (info != null ? CK3InstitutionSystem.ComposeTitle(k.name, info.Tier) : k.name)
                : CK3InstitutionSystem.L("CK3 领主扮演模式 [F5]", "CK3 Playable Lord Mode [F5]");
            GUILayout.Label(headerTitle, _titleStyle);
            if (k != null)
            {
                string rName = ruler != null ? ruler.getName() : CK3InstitutionSystem.L("摄政议会", "Regency Council");
                int age = ruler != null ? ruler.getAge() : 0;
                string clan = (ruler != null && ruler.hasClan() && ruler.clan != null) ? (" · " + ruler.clan.name) : string.Empty;
                GUILayout.Label(string.Format("{0} ({1}{2}){3}",
                    rName, age, CK3InstitutionSystem.L("岁", "y"), clan), _mutedStyle);
                Kingdom myLiege = CK3TributarySystem.GetHegemon(k);
                if (myLiege != null)
                {
                    string seatTxt = CK3TributarySystem.HasCouncilSeat(k) ? CK3InstitutionSystem.L(" · 御前议席", " · Council") : string.Empty;
                    GUILayout.Label(string.Format("{0} · {1} {2}{3}",
                        CK3TributarySystem.GetVassalKindLabel(k) + CK3InstitutionSystem.L("封臣", " Vassal"),
                        CK3InstitutionSystem.L("效忠", "Liege:"), Shorten(myLiege.name, 7), seatTxt), _bodyStyle);
                }
                else
                {
                    int vCnt = CK3TributarySystem.CountTributaries(k);
                    string pupName;
                    bool hasPup = CK3CourtDramaSystem.IsHoldingPuppetEmperor(k, out pupName);
                    if (hasPup)
                    {
                        GUILayout.Label(string.Format("👑 挟天子「{0}」 · 封臣 {1}", Shorten(pupName, 6), vCnt), _bodyStyle);
                    }
                    else if (vCnt > 0)
                    {
                        GUILayout.Label(string.Format(CK3InstitutionSystem.L("宗主 · 统御 {0} 封臣", "Liege · {0} Vassals"), vCnt), _bodyStyle);
                    }
                }
            }
            GUILayout.EndVertical();
            GUILayout.FlexibleSpace();
            if (k != null && GUILayout.Button(CK3InstitutionSystem.L("内政", "Aff"), _btnActiveStyle, GUILayout.Width(34f), GUILayout.Height(22f)))
            {
                CK3InternalAffairsNativeWindow.Open(k);
            }
            if (k != null && GUILayout.Button(CK3InstitutionSystem.L("头衔", "Tit"), _btnActiveStyle, GUILayout.Width(34f), GUILayout.Height(22f)))
            {
                CK3TitleManagerNativeWindow.Open(k);
            }
            if (k != null && GUILayout.Button(CK3InstitutionSystem.L("史册", "Wik"), _btnActiveStyle, GUILayout.Width(34f), GUILayout.Height(22f)))
            {
                CK3EncyclopediaNativeWindow.Open(k.id);
            }
            if (k != null && GUILayout.Button(CK3InstitutionSystem.L("大势", "Wld"), _btnActiveStyle, GUILayout.Width(34f), GUILayout.Height(22f)))
            {
                CK3GrandStrategyNativeWindow.Open(k, 0);
            }
            if (GUILayout.Button(TabletopConfig.HideVanillaUnitsInCK3Mode
                    ? CK3InstitutionSystem.L("2D:关", "2D:Off")
                    : CK3InstitutionSystem.L("2D:开", "2D:On"),
                TabletopConfig.HideVanillaUnitsInCK3Mode ? _btnActiveStyle : _btnStyle,
                GUILayout.Width(48f), GUILayout.Height(22f)))
            {
                TabletopConfig.HideVanillaUnitsInCK3Mode = !TabletopConfig.HideVanillaUnitsInCK3Mode;
            }
            if (GUILayout.Button("退出", _btnStyle, GUILayout.Width(34f), GUILayout.Height(22f)))
            {
                CK3LordPlaySystem.ExitLordMode();
                GUILayout.EndArea();
                return;
            }
            GUILayout.EndHorizontal();

            if (k == null)
            {
                GUILayout.Space(6f);
                GUILayout.Label(CK3InstitutionSystem.L("当前地图尚无受控领地：可在地图放置人类建城，或从 0 创立你的初民部落！",
                    "No controlled realm yet — place humans or found a tribe from 0!"), _bodyStyle);
                GUILayout.Space(4f);
                if (GUILayout.Button(CK3InstitutionSystem.L("★ 从 0 创立部落", "★ Found Tribe From 0"), _btnActiveStyle, GUILayout.Height(26f)))
                {
                    CK3LordPlaySystem.FoundTribeFromZero();
                }
                GUILayout.EndArea();
                return;
            }

            // Resources & 5 CK3 Stats Row
            GUILayout.Space(3f);
            GUILayout.BeginVertical(_sectionStyle);
            int gold = ruler != null ? ruler.money : 0;
            int dip = ruler != null ? Mathf.RoundToInt(ruler.stats["diplomacy"]) : 5;
            int war = ruler != null ? Mathf.RoundToInt(ruler.stats["warfare"]) : 5;
            int stw = ruler != null ? Mathf.RoundToInt(ruler.stats["stewardship"]) : 5;
            int lrn = ruler != null ? Mathf.RoundToInt(ruler.stats["intelligence"]) : 5;
            int intg = Mathf.Max(2, (dip + lrn) / 2);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(CK3InstitutionSystem.L("金 ", "G:") + gold + " ▾", _popoverMode == 1 ? _btnActiveStyle : _btnStyle, GUILayout.Height(19f)))
            {
                _popoverMode = _popoverMode == 1 ? 0 : 1;
            }
            if (GUILayout.Button(string.Format("{0}{1}/{2} ▾", CK3InstitutionSystem.L("城 ", "C:"), k.countCities(), k.getMaxCities()),
                _popoverMode == 2 ? _btnActiveStyle : _btnStyle, GUILayout.Height(19f)))
            {
                _popoverMode = _popoverMode == 2 ? 0 : 2;
            }
            if (info != null && GUILayout.Button(CK3InstitutionSystem.L("天命:", "M:") + info.Mandate + " ▾",
                _popoverMode == 3 ? _btnActiveStyle : _btnStyle, GUILayout.Height(19f)))
            {
                _popoverMode = _popoverMode == 3 ? 0 : 3;
            }
            if (GUILayout.Button(CK3LordPlaySystem.AutoPauseOnCriticalEvents ? "自停:开" : "自停:关",
                CK3LordPlaySystem.AutoPauseOnCriticalEvents ? _btnActiveStyle : _btnStyle, GUILayout.Width(54f), GUILayout.Height(19f)))
            {
                CK3LordPlaySystem.AutoPauseOnCriticalEvents = !CK3LordPlaySystem.AutoPauseOnCriticalEvents;
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            DrawIconVal(TabletopAssets.ResourceIcon("Prestige"), CK3InstitutionSystem.L("威 ", "P:"), CK3LordPlaySystem.Prestige.ToString());
            DrawIconVal(TabletopAssets.ResourceIcon("Stress"), CK3InstitutionSystem.L("压 ", "S:"), CK3LordPlaySystem.Stress + "/100");
            GUILayout.EndHorizontal();

            // Stress bar
            Rect sRect = GUILayoutUtility.GetRect(10f, 6f, GUILayout.ExpandWidth(true));
            GUI.DrawTexture(sRect, _barBgTex);
            float sFrac = Mathf.Clamp01(CK3LordPlaySystem.Stress / 100.0f);
            GUI.DrawTexture(new Rect(sRect.x + 1f, sRect.y + 1f, (sRect.width - 2f) * sFrac, sRect.height - 2f),
                CK3LordPlaySystem.Stress >= 60 ? _barStressHighTex : _barStressOkTex);

            GUILayout.Space(3f);
            GUILayout.BeginHorizontal();
            DrawIconVal(TabletopAssets.StatIcon("Diplomacy"), CK3InstitutionSystem.L("外", "D"), dip.ToString());
            DrawIconVal(TabletopAssets.StatIcon("Martial"), CK3InstitutionSystem.L("军", "M"), war.ToString());
            DrawIconVal(TabletopAssets.StatIcon("Stewardship"), CK3InstitutionSystem.L("政", "S"), stw.ToString());
            DrawIconVal(TabletopAssets.StatIcon("Intrigue"), CK3InstitutionSystem.L("谋", "I"), intg.ToString());
            DrawIconVal(TabletopAssets.StatIcon("Learning"), CK3InstitutionSystem.L("学", "L"), lrn.ToString());
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            // Lifestyle Focus Selector (5 tabs)
            GUILayout.Space(3f);
            GUILayout.BeginHorizontal();
            for (int i = 0; i < 5; i++)
            {
                LordLifestyle ls = (LordLifestyle)i;
                string shortLbl = i == 0 ? "军事" : (i == 1 ? "外交" : (i == 2 ? "内政" : (i == 3 ? "谋略" : "博学")));
                if (GUILayout.Button(shortLbl, CK3LordPlaySystem.Lifestyle == ls ? _btnActiveStyle : _btnStyle, GUILayout.Height(21f)))
                {
                    CK3LordPlaySystem.SetLifestyle(ls);
                }
            }
            GUILayout.EndHorizontal();

            // Action Bar: Rally Armies + Toggle Decisions + Ruler Leads Toggle
            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(CK3InstitutionSystem.L("⚔ 集结全军", "⚔ Rally Armies"), _btnActiveStyle, GUILayout.Height(24f)))
            {
                CK3LordPlaySystem.RallyAllArmies();
            }
            if (GUILayout.Button(CK3LordPlaySystem.RulerLeadsArmy
                    ? CK3InstitutionSystem.L("御驾亲征:开", "Lead:On")
                    : CK3InstitutionSystem.L("御驾亲征:关", "Lead:Off"),
                CK3LordPlaySystem.RulerLeadsArmy ? _btnActiveStyle : _btnStyle, GUILayout.Height(24f), GUILayout.Width(86f)))
            {
                CK3LordPlaySystem.RulerLeadsArmy = !CK3LordPlaySystem.RulerLeadsArmy;
            }
            if (TabletopConfig.EnableInstitutions && CK3InstitutionSystem.Ready &&
                GUILayout.Button(CK3CourtWindow.ButtonLabel(k), _btnActiveStyle, GUILayout.Height(24f), GUILayout.Width(70f)))
            {
                CK3CourtWindow.Open(k);
            }
            if (GUILayout.Button(_decisionsExpanded ? "收起决议 ▾" : "展开决议 ▴", _btnStyle, GUILayout.Height(24f), GUILayout.Width(80f)))
            {
                _decisionsExpanded = !_decisionsExpanded;
            }
            GUILayout.EndHorizontal();

            // 6 Actionable Life Decisions (2 rows x 3)
            if (_decisionsExpanded)
            {
                GUILayout.Space(4f);
                GUILayout.BeginVertical(_sectionStyle);
                GUILayout.BeginHorizontal();
                DrawDecisionBtn(0, CK3InstitutionSystem.L("宴会(-40金)", "Feast"));
                DrawDecisionBtn(1, CK3InstitutionSystem.L("围猎(-35金)", "Hunt"));
                DrawDecisionBtn(2, CK3InstitutionSystem.L("巡幸(-60金)", "Tour"));
                GUILayout.EndHorizontal();
                GUILayout.Space(2f);
                GUILayout.BeginHorizontal();
                bool hasSpouse = ruler != null && ruler.lover != null && ruler.lover.isAlive();
                DrawDecisionBtn(3, hasSpouse ? CK3InstitutionSystem.L("诞育皇嗣", "Seek Heir") : CK3InstitutionSystem.L("宫廷大婚", "Marriage"));
                DrawDecisionBtn(4, CK3InstitutionSystem.L("募禁卫(-50)", "Guards"));
                DrawDecisionBtn(5, CK3InstitutionSystem.L("法典(-120威)", "Decree"));
                GUILayout.EndHorizontal();
                GUILayout.EndVertical();

                // One-line latest chronicle
                if (CK3LordPlaySystem.RecentChronicle.Count > 0)
                {
                    GUILayout.Label(CK3LordPlaySystem.RecentChronicle[0], _mutedStyle);
                }
            }

            GUILayout.EndArea();
        }

        private void DrawOutliner()
        {
            Kingdom pk = CK3LordPlaySystem.GetPlayerKingdom();
            if (pk == null) return;

            float w = 252f;
            bool isVassalOut = CK3TributarySystem.GetHegemon(pk) != null;
            float h = _outlinerExpanded ? (isVassalOut ? 450f : 386f) : 32f;
            _outlinerRect = new Rect(Screen.width - w - 12f, 44f, w, h);

            GUILayout.BeginArea(_outlinerRect, _panelStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label(CK3InstitutionSystem.L("掌舵大纲 · 军政外交", "Helm Outliner"), _titleStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(_goalsExpanded ? "目标▾" : "目标▸", _goalsExpanded ? _btnActiveStyle : _btnStyle, GUILayout.Width(44f), GUILayout.Height(19f)))
            {
                _goalsExpanded = !_goalsExpanded;
            }
            if (GUILayout.Button(_outlinerExpanded ? "−" : "+", _btnStyle, GUILayout.Width(22f), GUILayout.Height(19f)))
            {
                _outlinerExpanded = !_outlinerExpanded;
            }
            GUILayout.EndHorizontal();

            if (!_outlinerExpanded)
            {
                GUILayout.EndArea();
                return;
            }

            CK3WanguoTheme.DrawFadingRule(2f);
            _outlinerScroll = GUILayout.BeginScrollView(_outlinerScroll, false, false);

            // 0. 掌舵待决收件箱 (Pending Helm Inbox with 「金碧輿圖」 pennant badges!)
            List<HelmInboxItem> inbox = CK3LordPlaySystem.GetPendingHelmItems(pk);
            if (inbox.Count > 0)
            {
                GUILayout.Label(string.Format("⚑ 待决事项 ({0})", inbox.Count), _titleStyle);
                for (int ii = 0; ii < inbox.Count && ii < 5; ii++)
                {
                    HelmInboxItem item = inbox[ii];
                    GUILayout.BeginHorizontal(_sectionStyle);
                    Rect pRect = GUILayoutUtility.GetRect(18f, 22f, GUILayout.Width(18f), GUILayout.Height(22f));
                    CK3WanguoTheme.DrawPennantBadge(pRect, item.Urgency == 0 ? "急" : (item.Urgency == 1 ? "缓" : "喜"), item.Urgency);
                    GUILayout.BeginVertical();
                    GUILayout.Label(item.Title, _bodyStyle);
                    if (!string.IsNullOrEmpty(item.Consequence))
                        GUILayout.Label(item.Consequence, _mutedStyle);
                    GUILayout.EndVertical();
                    if (item.Action != null && GUILayout.Button("处理", item.Urgency == 0 ? _btnDangerStyle : _btnActiveStyle, GUILayout.Width(36f), GUILayout.Height(22f)))
                    {
                        item.Action();
                        break;
                    }
                    GUILayout.EndHorizontal();
                }
                CK3WanguoTheme.DrawFadingRule(2f);
            }

            // 0B. 4 大终局目标 & 年度简报
            if (_goalsExpanded)
            {
                GUILayout.BeginVertical(_sectionStyle);
                GUILayout.Label("🏆 终局大业 (4项)", _titleStyle);
                List<HelmGoalProgress> goals = CK3LordPlaySystem.EvaluateHelmGoals(pk);
                for (int gi = 0; gi < goals.Count; gi++)
                {
                    HelmGoalProgress g = goals[gi];
                    GUILayout.Label(string.Format("{0} {1} · {2}", g.Completed ? "★" : "•", g.TitleZh, g.DetailZh), g.Completed ? _titleStyle : _bodyStyle);
                }
                if (!string.IsNullOrEmpty(CK3LordPlaySystem.LastYearReportZh))
                {
                    CK3WanguoTheme.DrawFadingRule(2f);
                    GUILayout.Label("📜 上年简报：" + CK3LordPlaySystem.LastYearReportZh, _mutedStyle);
                }
                GUILayout.EndVertical();
                CK3WanguoTheme.DrawFadingRule(2f);
            }

            // 1. Player Armies (click to select & pan!)
            GUILayout.Label(CK3InstitutionSystem.L("己方军团（左键选中 → 右键行军）", "Your Armies (Click -> RMB March)"), _mutedStyle);
            int armyCount = 0;
            if (World.world.armies != null && World.world.armies.list != null)
            {
                List<Army> armies = World.world.armies.list;
                for (int i = 0; i < armies.Count; i++)
                {
                    Army a = armies[i];
                    if (a == null || !a.isAlive() || a.getKingdom() != pk || a.units == null || a.units.Count == 0) continue;
                    armyCount++;
                    bool sel = a.id == CK3LordPlaySystem.SelectedArmyId;
                    ArmyOrderState ord;
                    bool hasOrd = CK3LordPlaySystem.TryGetArmyOrder(a.id, out ord);
                    string cityName = a.getCity() != null ? Shorten(a.getCity().name, 6) : "军团";
                    string txt = string.Format("{0}⚔ {1} ({2}人){3}", sel ? "● " : "", cityName, a.units.Count, hasOrd ? " [行军]" : "");

                    GUILayout.BeginHorizontal();
                    if (GUILayout.Button(txt, sel ? _btnActiveStyle : _btnStyle, GUILayout.Height(22f)))
                    {
                        CK3LordPlaySystem.SelectArmy(a.id);
                        Actor cap = a.getCaptain() ?? a.units[0];
                        if (cap != null && World.world.move_camera != null)
                        {
                            World.world.move_camera.focusOn(cap.cur_transform_position);
                        }
                    }
                    if (hasOrd && GUILayout.Button("停", _btnStyle, GUILayout.Width(24f), GUILayout.Height(22f)))
                    {
                        CK3LordPlaySystem.CancelArmyOrder(a.id);
                    }
                    GUILayout.EndHorizontal();
                }
            }
            if (armyCount == 0)
            {
                GUILayout.Label(CK3InstitutionSystem.L("  暂无编成军团，点「募禁卫」或「集结全军」", "  No armies — click Muster or Rally"), _mutedStyle);
            }

            // 2. Active Wars
            GUILayout.Space(5f);
            GUILayout.Label(CK3InstitutionSystem.L("进行中的战争", "Active Wars"), _mutedStyle);
            int warCount = 0;
            foreach (War war in pk.getWars())
            {
                if (war == null || !war.isAlive() || war.hasEnded()) continue;
                warCount++;
                Kingdom other = war.main_attacker == pk ? war.main_defender : war.main_attacker;
                string otherName = other != null ? Shorten(other.name, 6) : "敌国";
                int fwKind = CK3TributarySystem.GetFeudalWarKind(war);
                string wTag = fwKind > 0 ? ("[" + CK3TributarySystem.GetFeudalWarLabel(fwKind) + "]") : string.Empty;
                CK3WarScoreBreakdown ws = CK3WarSystem.ComputeWarscore(war);
                int myWs = war.isAttacker(pk) ? ws.Total : -ws.Total;
                GUILayout.BeginHorizontal();
                GUILayout.Label(string.Format("⚔ {0}{1} {2:+#;-#;0}%", otherName, wTag, myWs), _bodyStyle);
                GUILayout.FlexibleSpace();
                if (other != null && GUILayout.Button(CK3InstitutionSystem.L("迫降", "Subj"), _btnActiveStyle, GUILayout.Width(40f), GUILayout.Height(20f)))
                {
                    string sMsg;
                    CK3TributarySystem.ForceSubjugateInWar(pk, other, out sMsg);
                    if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(sMsg);
                    break;
                }
                if (GUILayout.Button(CK3InstitutionSystem.L("议和", "Peace"), _btnStyle, GUILayout.Width(42f), GUILayout.Height(20f)))
                {
                    CK3LordPlaySystem.MakePeace(war);
                    break;
                }
                GUILayout.EndHorizontal();
                Rect wbRect = GUILayoutUtility.GetRect(10f, 12f, GUILayout.ExpandWidth(true));
                CK3WanguoTheme.DrawDualWarscoreBar(wbRect, myWs);
            }
            if (warCount == 0)
            {
                GUILayout.Label(CK3InstitutionSystem.L("  海晏河清（暂无战事）", "  At peace"), _mutedStyle);
            }

            // 2A. Playable Vassal Intrigue & Feudal Contract Panel (when ruling a Vassal!)
            Kingdom myLiegeOut = CK3TributarySystem.GetHegemon(pk);
            if (myLiegeOut != null)
            {
                int ob = CK3TributarySystem.GetObligation(pk);
                bool hasSeat = CK3TributarySystem.HasCouncilSeat(pk);
                bool withholding = CK3TributarySystem.IsWithholdingTribute(pk);
                int fWar, lWar;
                List<Kingdom> facAllies;
                CK3TributarySystem.EstimateFactionPower(pk, out fWar, out lWar, out facAllies);

                GUILayout.Space(5f);
                GUILayout.BeginVertical(_sectionStyle);
                GUILayout.Label(CK3InstitutionSystem.L("封臣权谋 · 效忠 ", "Vassalage · ") + Shorten(myLiegeOut.name, 7), _titleStyle);
                GUILayout.Label(string.Format("{0} · {1}{2}",
                    CK3InstitutionSystem.L("契约: ", "Tax: ") + CK3TributarySystem.GetObligationLabel(ob),
                    hasSeat ? CK3InstitutionSystem.L("御前议席(+1城)", "Council(+1)") : CK3InstitutionSystem.L("无议席", "No Seat"),
                    withholding ? CK3InstitutionSystem.L(" [拒贡]", " [Withhold]") : string.Empty), _mutedStyle);
                GUILayout.Label(string.Format(CK3InstitutionSystem.L("派系军力: {0} vs 宗主 {1} (可联 {2} 家)", "Faction: {0} vs {1} (+{2})"),
                    fWar, lWar, facAllies.Count), _bodyStyle);

                GUILayout.BeginHorizontal();
                if (GUILayout.Button(CK3InstitutionSystem.L("朝觐-25金", "Homage"), _btnStyle, GUILayout.Height(20f)))
                {
                    string m; CK3TributarySystem.TryPayHomageToLiege(pk, out m);
                    if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(m);
                }
                if (!hasSeat && GUILayout.Button(CK3InstitutionSystem.L("议席-50威", "Council"), _btnStyle, GUILayout.Height(20f)))
                {
                    string m; CK3TributarySystem.TryRequestCouncilSeat(pk, out m);
                    if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(m);
                }
                if (GUILayout.Button(CK3InstitutionSystem.L("减税-60威", "Cut Tax"), _btnStyle, GUILayout.Height(20f)))
                {
                    string m; CK3TributarySystem.TryNegotiateObligation(pk, true, out m);
                    if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(m);
                }
                GUILayout.EndHorizontal();

                GUILayout.BeginHorizontal();
                if (GUILayout.Button(CK3InstitutionSystem.L("请封旁城", "Petition"), _btnStyle, GUILayout.Height(20f)))
                {
                    string m; CK3TributarySystem.TryPetitionLiegeForCity(pk, out m);
                    if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(m);
                }
                if (GUILayout.Button(withholding ? CK3InstitutionSystem.L("恢复纳贡", "Pay Trib") : CK3InstitutionSystem.L("抗税拒贡", "Withhold"),
                    withholding ? _btnActiveStyle : _btnStyle, GUILayout.Height(20f)))
                {
                    string m; CK3TributarySystem.TryToggleWithholdTribute(pk, out m);
                    if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(m);
                }
                GUILayout.EndHorizontal();

                if (!pk.isEnemy(myLiegeOut))
                {
                    GUILayout.BeginHorizontal();
                    if (GUILayout.Button(CK3InstitutionSystem.L("⚔独立", "Indep"), _btnDangerStyle, GUILayout.Height(21f)))
                    {
                        string m; CK3TributarySystem.TryStartVassalWar(pk, CK3TributarySystem.FeudalWarIndependence, true, out m);
                        if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(m);
                    }
                    if (GUILayout.Button(CK3InstitutionSystem.L("自由降权", "Liberty"), _btnDangerStyle, GUILayout.Height(21f)))
                    {
                        string m; CK3TributarySystem.TryStartVassalWar(pk, CK3TributarySystem.FeudalWarLiberty, true, out m);
                        if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(m);
                    }
                    if (GUILayout.Button(CK3InstitutionSystem.L("夺取大宝", "Claim"), _btnDangerStyle, GUILayout.Height(21f)))
                    {
                        string m; CK3TributarySystem.TryStartVassalWar(pk, CK3TributarySystem.FeudalWarClaimLiege, false, out m);
                        if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(m);
                    }
                    GUILayout.EndHorizontal();
                }
                GUILayout.EndVertical();
            }

            // 2B. Sworn Vassals / Tributaries (meaningful Title & De Jure Fealty!)
            List<Kingdom> myVassals = CK3TributarySystem.GetVassals(pk);
            if (myVassals.Count > 0)
            {
                GUILayout.Space(4f);
                GUILayout.Label(string.Format("{0} ({1})", CK3InstitutionSystem.L("旗下封臣", "Sworn Vassals"), myVassals.Count), _mutedStyle);
                for (int vi = 0; vi < myVassals.Count && vi < 5; vi++)
                {
                    Kingdom vk = myVassals[vi];
                    bool reb = CK3TributarySystem.IsRebellingAgainstLiege(vk);
                    string vTag = reb ? "[叛乱]" : (CK3TributarySystem.HasCouncilSeat(vk) ? "[议席]" : ("[" + CK3TributarySystem.GetVassalKindLabel(vk) + "]"));
                    GUILayout.BeginHorizontal();
                    GUILayout.Label((reb ? "⚔ " : "• ") + Shorten(vk.name, 6) + vTag, _bodyStyle);
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button(CK3InstitutionSystem.L("扮演", "Play"), _btnActiveStyle, GUILayout.Width(34f), GUILayout.Height(19f)))
                    {
                        CK3LordPlaySystem.AssumeControlOfKingdom(vk);
                        break;
                    }
                    if (GUILayout.Button(CK3InstitutionSystem.L("释", "Rel"), _btnStyle, GUILayout.Width(26f), GUILayout.Height(19f)))
                    {
                        CK3TributarySystem.GodReleaseTributary(vk);
                        break;
                    }
                    GUILayout.EndHorizontal();
                }
            }

            // 3. Foreign Diplomacy Quick-Bar (updates whenever player clicks any neighbor on the map!)
            GUILayout.Space(5f);
            Kingdom target = (CK3LordPlaySystem.InspectedForeignKingdomId > 0 && World.world.kingdoms != null)
                ? World.world.kingdoms.get(CK3LordPlaySystem.InspectedForeignKingdomId)
                : null;
            if (target == null || !target.isAlive() || target == pk || !target.isCiv())
            {
                target = FindNearestForeignKingdom(pk);
            }
            if (target != null)
            {
                KingdomInstitution myInfo = CK3InstitutionSystem.GetInfo(pk);
                KingdomInstitution tgInfo = CK3InstitutionSystem.GetInfo(target);
                int myT = myInfo != null ? myInfo.Tier : 1;
                int tgT = tgInfo != null ? tgInfo.Tier : 1;
                string djTitle;
                bool rightful = CK3InstitutionSystem.IsRightfulDeJureLiege(pk, target, out djTitle);
                string offerReason;
                int offerScore = CK3TributarySystem.EvaluateVassalizationOffer(pk, target, out offerReason);

                GUILayout.BeginVertical(_sectionStyle);
                string pLbl, pReason;
                CK3PersonalDiplomacySystem.EvaluatePosture(target, pk, out pLbl, out pReason);
                GUILayout.BeginHorizontal();
                GUILayout.Label(CK3InstitutionSystem.L("外交: ", "Diplo: ") + Shorten(target.name, 6) + " [" + pLbl + "]", _titleStyle);
                if (GUILayout.Button(CK3InstitutionSystem.L("地图选", "Pick"), _btnStyle, GUILayout.Width(46f), GUILayout.Height(18f)))
                {
                    CK3MapPickerSystem.BeginPickKingdom(
                        CK3InstitutionSystem.L("选择外交目标国", "Pick Target Realm"),
                        (picked) =>
                        {
                            if (picked != pk) CK3LordPlaySystem.InspectedForeignKingdomId = picked.id;
                        });
                }
                GUILayout.EndHorizontal();
                if (rightful)
                {
                    GUILayout.Label("✦ " + CK3InstitutionSystem.L("法理属国 (" + djTitle + ") · 劝降+45", "Rightful De Jure (+45)"), _bodyStyle);
                }
                else if (myT <= tgT)
                {
                    GUILayout.Label(CK3InstitutionSystem.L("头衔不足: 我方[" + CK3InstitutionSystem.TierLabel(myT) + "]无法劝降同级/上级", "Need higher title tier to vassalize"), _mutedStyle);
                }
                GUILayout.BeginHorizontal();
                if (!pk.isEnemy(target))
                {
                    if (GUILayout.Button(CK3InstitutionSystem.L("宣战", "War"), _btnDangerStyle, GUILayout.Height(22f)))
                    {
                        CK3LordPlaySystem.DeclareWarOn(target);
                    }
                    if (GUILayout.Button(CK3InstitutionSystem.L("结盟", "Ally"), _btnStyle, GUILayout.Height(22f)))
                    {
                        CK3LordPlaySystem.FormAllianceWith(target);
                    }
                    if (myLiegeOut == null && tgT > myT)
                    {
                        if (GUILayout.Button(CK3InstitutionSystem.L("投效", "Swear"), _btnActiveStyle, GUILayout.Height(22f)))
                        {
                            string swMsg;
                            CK3TributarySystem.TrySwearFealtyTo(pk, target, out swMsg);
                            if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(swMsg);
                        }
                    }
                    else
                    {
                        string vLabel = offerScore > -900
                            ? string.Format("{0}({1:+#;-#;0})", CK3InstitutionSystem.L("劝降", "Vass"), offerScore)
                            : CK3InstitutionSystem.L("劝降", "Vass");
                        if (GUILayout.Button(vLabel, offerScore >= 0 ? _btnActiveStyle : _btnStyle, GUILayout.Height(22f)))
                        {
                            string vMsg;
                            CK3TributarySystem.TryDiplomaticVassalize(pk, target, out vMsg);
                            if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(vMsg);
                        }
                    }
                }
                else
                {
                    if (GUILayout.Button(CK3InstitutionSystem.L("⚔ 迫使称臣", "Force Vassal"), _btnActiveStyle, GUILayout.Height(22f)))
                    {
                        string sMsg;
                        CK3TributarySystem.ForceSubjugateInWar(pk, target, out sMsg);
                        if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(sMsg);
                    }
                }
                GUILayout.EndHorizontal();
                GUILayout.EndVertical();
            }

            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawEventModal(LordNarrativeEvent ev)
        {
            float w = 440f;
            float h = 230f + ev.Choices.Count * 32f;
            _modalRect = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.42f, w, h);

            GUILayout.BeginArea(_modalRect, _panelStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label("✦ " + CK3InstitutionSystem.L(ev.TitleZh, ev.TitleEn), _titleStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("×", _btnStyle, GUILayout.Width(24f), GUILayout.Height(20f)))
            {
                CK3LordPlaySystem.ResolveEventChoice(-1);
                GUILayout.EndHorizontal();
                GUILayout.EndArea();
                return;
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(8f);
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label(CK3InstitutionSystem.L(ev.BodyZh, ev.BodyEn), _bodyStyle);
            GUILayout.EndVertical();

            GUILayout.Space(10f);
            for (int i = 0; i < ev.Choices.Count; i++)
            {
                LordEventChoice ch = ev.Choices[i];
                if (GUILayout.Button(CK3InstitutionSystem.L(ch.LabelZh, ch.LabelEn), i == 0 ? _btnActiveStyle : _btnStyle, GUILayout.Height(28f)))
                {
                    CK3LordPlaySystem.ResolveEventChoice(i);
                    break;
                }
                GUILayout.Space(3f);
            }
            GUILayout.EndArea();
        }

        private void DrawSuccessionModal(LordSuccessionCard card)
        {
            float w = 420f;
            float h = 225f;
            _modalRect = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.40f, w, h);

            GUILayout.BeginArea(_modalRect, _panelStyle);
            GUILayout.Label(CK3InstitutionSystem.L("👑 先君驾崩 · 新君登基", "👑 Succession · Long Live the Ruler"), _titleStyle);
            GUILayout.Space(8f);
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label(CK3InstitutionSystem.L(
                string.Format("{0} 已驾崩，在位 {1} 年，生前斩敌 {2} 人。\n\n如今你化身合法继承人 {3}，继续执掌 {4}（{5}）！",
                    card.OldRulerName, card.ReignYears, card.OldKills, card.NewRulerName, card.RealmTitle, card.GovLabel),
                string.Format("{0} has passed after reigning {1} years ({2} kills).\n\nYou now continue the dynasty as {3}, ruler of {4} ({5})!",
                    card.OldRulerName, card.ReignYears, card.OldKills, card.NewRulerName, card.RealmTitle, card.GovLabel)),
                _bodyStyle);
            GUILayout.EndVertical();
            GUILayout.Space(10f);
            if (GUILayout.Button(CK3InstitutionSystem.L("登基亲政 · 续写霸业", "Ascend the Throne"), _btnActiveStyle, GUILayout.Height(30f)))
            {
                CK3LordPlaySystem.DismissSuccessionCard();
            }
            GUILayout.EndArea();
        }

        private void DrawUltimatumModal(WarUltimatum ult)
        {
            float w = 440f;
            float h = 230f;
            _modalRect = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.40f, w, h);

            GUILayout.BeginArea(_modalRect, CK3WanguoTheme.ScrollModalStyle);
            GUILayout.Label(string.Format("📜 【先礼后兵 · 战书】来自 {0}", ult.SenderName), _titleStyle);
            CK3WanguoTheme.DrawFadingRule(2f);
            GUILayout.Space(6f);
            GUILayout.Label(string.Format(
                "{0} 遣使下达正式战书，提出条件：\n\n  「{1}」\n\n若我方拒绝，两国将立刻爆发战争！请君主即刻决断：",
                ult.SenderName, ult.DemandSummaryZh), _bodyStyle);
            GUILayout.FlexibleSpace();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("🙇 屈辱让步（避免开战）", _btnStyle, GUILayout.Height(28f)))
            {
                string m;
                CK3WarSystem.AcceptPlayerUltimatum(out m);
                if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(m)) TabletopControlUI.Instance.ShowToast(m);
            }
            if (GUILayout.Button("⚔ 严词拒绝（立刻迎战！）", _btnDangerStyle, GUILayout.Height(28f)))
            {
                string m;
                CK3WarSystem.RejectPlayerUltimatum(out m);
                if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(m)) TabletopControlUI.Instance.ShowToast(m);
            }
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private void DrawCourtCrisisModal(CourtCrisisEvent ev)
        {
            float w = 460f;
            float h = 278f;
            _modalRect = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.38f, w, h);

            GUILayout.BeginArea(_modalRect, CK3WanguoTheme.ScrollModalStyle);
            GUILayout.Label(string.Format("⚠ 【朝局危机 · 权臣谋变】{0}（{1}）", ev.PlotterName, ev.CityName), _titleStyle);
            CK3WanguoTheme.DrawFadingRule(2f);
            GUILayout.Space(6f);
            GUILayout.Label(ev.SummaryZh, _bodyStyle);
            GUILayout.FlexibleSpace();

            if (GUILayout.Button("💰 封赏拉拢（耗 40 金，权臣暂息反心）", _btnStyle, GUILayout.Height(26f)))
            {
                string m; CK3CourtDramaSystem.ResolvePlayerCourtCrisis(0, out m);
                if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(m)) TabletopControlUI.Instance.ShowToast(m);
            }
            if (GUILayout.Button("⚖ 削夺兵权（60% 交印天命 +10 / 40% 激变内战）", _btnActiveStyle, GUILayout.Height(26f)))
            {
                string m; CK3CourtDramaSystem.ResolvePlayerCourtCrisis(1, out m);
                if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(m)) TabletopControlUI.Instance.ShowToast(m);
            }
            if (GUILayout.Button("🗡 先下手处决（斩杀权臣，天命 +6 / 全境动荡 +10）", _btnDangerStyle, GUILayout.Height(26f)))
            {
                string m; CK3CourtDramaSystem.ResolvePlayerCourtCrisis(2, out m);
                if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(m)) TabletopControlUI.Instance.ShowToast(m);
            }
            GUILayout.EndArea();
        }

        private void DrawHostageEmperorModal(EmperorHostageChoice ch)
        {
            float w = 460f;
            float h = 248f;
            _modalRect = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.40f, w, h);

            GUILayout.BeginArea(_modalRect, CK3WanguoTheme.ScrollModalStyle);
            GUILayout.Label(string.Format("👑 【挟天子以令诸侯】{0} · {1}", ch.PuppetKingdomName, ch.PuppetEmperorName), _titleStyle);
            CK3WanguoTheme.DrawFadingRule(2f);
            GUILayout.Space(6f);
            GUILayout.Label(ch.SummaryZh, _bodyStyle);
            GUILayout.FlexibleSpace();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("👑 奉迎天子·挟天子以令诸侯\n（即刻停战 · 天命至多 +18 · 每年威望 +3）", _btnActiveStyle, GUILayout.Height(38f)))
            {
                string m; CK3CourtDramaSystem.AcceptHostageEmperor(out m);
                if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(m)) TabletopControlUI.Instance.ShowToast(m);
            }
            if (GUILayout.Button("⚔ 照常攻伐\n（按原战分继续结算）", _btnDangerStyle, GUILayout.Height(38f)))
            {
                string m; CK3CourtDramaSystem.DeclineHostageEmperor(out m);
                if (TabletopControlUI.Instance != null && !string.IsNullOrEmpty(m)) TabletopControlUI.Instance.ShowToast(m);
            }
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private void DrawFactionUltimatumModal(PendingFactionUltimatum ult)
        {
            float w = 460f;
            float h = 290f;
            _modalRect = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.38f, w, h);

            GUILayout.BeginArea(_modalRect, CK3WanguoTheme.ScrollModalStyle);
            GUILayout.Label(string.Format("⚑ 【封建派系最后通牒】{0}（军力比 {1}%）", ult.FactionName, Mathf.RoundToInt(ult.PowerRatio * 100f)), _titleStyle);
            CK3WanguoTheme.DrawFadingRule(2f);
            GUILayout.Space(6f);
            GUILayout.Label(string.Format(
                "以 {0} 为首的 {1} 家封臣串联成势，联合递交最后通牒：\n\n  「{2}」\n\n请君主即刻裁决：",
                ult.LeaderName, ult.MemberIds.Count, ult.DemandSummaryZh), _bodyStyle);
            GUILayout.FlexibleSpace();

            if (GUILayout.Button("🙇 让步妥协（按派系条件和平退让）", _btnStyle, GUILayout.Height(26f)))
            {
                string m; CK3TributarySystem.ResolvePlayerFactionUltimatum(0, out m);
                if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(m);
            }
            if (GUILayout.Button("💰 赐银 50 金拉拢首领（+25 好感，平息 5 年）", _btnActiveStyle, GUILayout.Height(26f)))
            {
                string m; CK3TributarySystem.ResolvePlayerFactionUltimatum(1, out m);
                if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(m);
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("⛓ 逮捕震慑（50%瓦解+8天命 / 50%内战）", _btnStyle, GUILayout.Height(26f)))
            {
                string m; CK3TributarySystem.ResolvePlayerFactionUltimatum(2, out m);
                if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(m);
            }
            if (GUILayout.Button("⚔ 严词拒绝·开打内战！", _btnDangerStyle, GUILayout.Height(26f)))
            {
                string m; CK3TributarySystem.ResolvePlayerFactionUltimatum(3, out m);
                if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(m);
            }
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private void DrawStatBreakdownPopover(Kingdom k)
        {
            if (k == null) { _popoverMode = 0; return; }
            string title = _popoverMode == 1 ? "💰 君主私库收支拆解" : (_popoverMode == 2 ? "🏰 直辖城市上限拆解" : "👑 天命变动原因拆解");
            List<OpinionModifier> rows = _popoverMode == 1
                ? CK3LordPlaySystem.GetTreasuryBreakdown(k)
                : (_popoverMode == 2 ? CK3LordPlaySystem.GetCityCapBreakdown(k) : CK3LordPlaySystem.GetMandateBreakdown(k));

            float w = 264f;
            float h = Mathf.Clamp(62f + rows.Count * 22f, 96f, 260f);
            float px = _rulerCardRect.width > 1f ? _rulerCardRect.x : 12f;
            float py = _rulerCardRect.width > 1f ? Mathf.Max(48f, _rulerCardRect.y - h - 6f) : 160f;
            _popoverRect = new Rect(px, py, w, h);

            GUILayout.BeginArea(_popoverRect, _panelStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label(title, _titleStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("×", _btnStyle, GUILayout.Width(22f), GUILayout.Height(18f))) _popoverMode = 0;
            GUILayout.EndHorizontal();
            CK3WanguoTheme.DrawFadingRule(2f);

            Color prevCol = GUI.contentColor;
            for (int i = 0; i < rows.Count; i++)
            {
                OpinionModifier m = rows[i];
                GUILayout.BeginHorizontal();
                GUILayout.Label(m.Label, _bodyStyle);
                GUILayout.FlexibleSpace();
                GUI.contentColor = m.Value >= 0 ? CK3WanguoTheme.ColGood : CK3WanguoTheme.ColBad;
                GUILayout.Label(string.Format("{0:+#;-#;0}", m.Value), _bodyStyle);
                GUI.contentColor = prevCol;
                GUILayout.EndHorizontal();
            }
            GUILayout.EndArea();
        }

        private void DrawDecisionBtn(int id, string label)
        {
            int cd = CK3LordPlaySystem.GetDecisionCooldownLeft(id);
            string txt = cd > 0 ? string.Format("{0} ({1}y)", label, cd) : label;
            GUI.enabled = cd <= 0;
            if (GUILayout.Button(txt, _btnStyle, GUILayout.Height(24f)))
            {
                CK3LordPlaySystem.ExecuteDecision(id);
            }
            GUI.enabled = true;
        }

        private void DrawIconVal(Texture2D icon, string prefix, string val)
        {
            if (icon != null)
            {
                GUILayout.Label(icon, GUILayout.Width(16f), GUILayout.Height(16f));
                GUILayout.Label(val, _bodyStyle);
            }
            else
            {
                GUILayout.Label(prefix + val, _bodyStyle);
            }
            GUILayout.Space(4f);
        }

        private static Kingdom FindNearestForeignKingdom(Kingdom pk)
        {
            if (pk == null || pk.capital == null || World.world == null || World.world.kingdoms == null) return null;
            Vector2 p = pk.capital.city_center;
            Kingdom best = null;
            float bestD = float.MaxValue;
            foreach (Kingdom k in World.world.kingdoms)
            {
                if (k == null || k == pk || !k.isAlive() || k.isRekt() || !k.isCiv() || k.capital == null) continue;
                float d = Vector2.SqrMagnitude(k.capital.city_center - p);
                if (d < bestD)
                {
                    bestD = d;
                    best = k;
                }
            }
            return best;
        }

        private static string Shorten(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Length <= maxLen ? s : s.Substring(0, maxLen);
        }

        private static bool IsTypingInUi()
        {
            UnityEngine.EventSystems.EventSystem es = UnityEngine.EventSystems.EventSystem.current;
            if (es == null || es.currentSelectedGameObject == null) return false;
            return es.currentSelectedGameObject.GetComponent<UnityEngine.UI.InputField>() != null;
        }

        private void EnsureStyles()
        {
            if (_stylesReady) return;
            _stylesReady = true;

            CK3WanguoTheme.EnsureTextures();
            _panelStyle = CK3WanguoTheme.PanelStyle;
            _sectionStyle = CK3WanguoTheme.SectionStyle;
            _titleStyle = CK3WanguoTheme.TitleStyle;
            _bodyStyle = CK3WanguoTheme.BodyStyle;
            _mutedStyle = CK3WanguoTheme.MutedStyle;
            _btnStyle = CK3WanguoTheme.BtnStyle;
            _btnActiveStyle = CK3WanguoTheme.BtnActiveStyle;
            _btnDangerStyle = CK3WanguoTheme.BtnDangerStyle;

            _badgeOwnTex = MakeBordered(new Color(0.08f, 0.14f, 0.15f, 0.92f), CK3WanguoTheme.ColGold);
            _badgeSelTex = MakeBordered(new Color(0.22f, 0.19f, 0.09f, 0.96f), CK3WanguoTheme.ColGold);
            _badgeEnemyTex = MakeBordered(new Color(0.26f, 0.09f, 0.08f, 0.92f), CK3WanguoTheme.ColCinnabarBright);
            _badgeNeutralTex = MakeBordered(new Color(0.11f, 0.14f, 0.15f, 0.86f), CK3WanguoTheme.ColBrass);

            _barBgTex = MakeSolid(CK3WanguoTheme.ColBgDeep);
            _barStressOkTex = MakeSolid(CK3WanguoTheme.ColGood);
            _barStressHighTex = MakeSolid(CK3WanguoTheme.ColWarRed);

            _badgeOwnStyle = MakeBadgeStyle(_badgeOwnTex, CK3WanguoTheme.ColGold, false);
            _badgeSelStyle = MakeBadgeStyle(_badgeSelTex, Color.white, true);
            _badgeEnemyStyle = MakeBadgeStyle(_badgeEnemyTex, new Color(1.0f, 0.85f, 0.80f, 1.0f), false);
            _badgeNeutralStyle = MakeBadgeStyle(_badgeNeutralTex, CK3WanguoTheme.ColFg, false);
        }

        private static GUIStyle MakeBadgeStyle(Texture2D bg, Color txt, bool bold)
        {
            GUIStyle s = new GUIStyle(GUI.skin.button);
            s.normal.background = bg;
            s.hover.background = bg;
            s.active.background = bg;
            s.normal.textColor = txt;
            s.hover.textColor = Color.white;
            s.fontSize = 11;
            s.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            s.alignment = TextAnchor.MiddleCenter;
            s.padding = new RectOffset(4, 4, 1, 1);
            return s;
        }

        private static Texture2D MakeSolid(Color c)
        {
            Texture2D t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            t.hideFlags = HideFlags.HideAndDontSave;
            t.SetPixels(new Color[] { c, c, c, c });
            t.Apply();
            return t;
        }

        private static Texture2D MakeBordered(Color fill, Color border)
        {
            const int sz = 8;
            Texture2D t = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
            t.hideFlags = HideFlags.HideAndDontSave;
            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    bool b = x == 0 || y == 0 || x == sz - 1 || y == sz - 1;
                    t.SetPixel(x, y, b ? border : fill);
                }
            }
            t.Apply();
            return t;
        }

        private static void DestroyTex(ref Texture2D t)
        {
            if (t != null) { Destroy(t); t = null; }
        }
    }
}
