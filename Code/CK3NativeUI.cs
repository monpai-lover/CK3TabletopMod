using System;
using System.Collections.Generic;
using UnityEngine;

namespace CK3TabletopMod
{
    /// <summary>
    /// Tier 5 (#118): Pure CK3 Antique Dark-Gold UI for the 13,269-Province Native Engine.
    /// - Hotkeys: F4 (toggle), Ctrl+Shift+Alt+N (enter 1066), Space (pause), 1-5 (speed), Esc (close).
    /// - Top-Center Chronometer/Scenario Bar, Bottom-Left Ruler Life Card, Left Province/6-Tier Title Inspector,
    ///   Top-Right Military/War Outliner, Bottom-Right 11-Mode CK3 Map Bar, On-Map Realm Labels & Clickable Army Badges.
    /// </summary>
    public class CK3NativeUI : MonoBehaviour
    {
        public static CK3NativeUI Instance { get; private set; }

        private static readonly string[] MapModeNamesZh = new string[]
        {
            "国家", "封臣", "伯爵", "公国", "王国", "帝国", "霸权", "政体", "文化", "宗教", "地形"
        };

        private bool _stylesReady;
        private Texture2D _bgTex;
        private Texture2D _secTex;
        private Texture2D _btnTex;
        private Texture2D _btnHoverTex;
        private Texture2D _btnActTex;
        private Texture2D _btnDangerTex;
        private Texture2D _badgeOwnTex;
        private Texture2D _badgeSelTex;
        private Texture2D _badgeEnemyTex;
        private Texture2D _barBgTex;
        private Texture2D _barFillTex;

        private GUIStyle _panelStyle;
        private GUIStyle _secStyle;
        private GUIStyle _titleStyle;
        private GUIStyle _bodyStyle;
        private GUIStyle _mutedStyle;
        private GUIStyle _btnStyle;
        private GUIStyle _btnActStyle;
        private GUIStyle _btnDangerStyle;
        private GUIStyle _countySubLabelStyle;
        private GUIStyle _badgeOwnStyle;
        private GUIStyle _badgeSelStyle;
        private GUIStyle _badgeEnemyStyle;

        private Rect _topBarRect;
        private Rect _rulerRect;
        private Rect _provPanelRect;
        private Rect _outlinerRect;
        private Rect _mapModeRect;
        private Rect _modalRect;
        private readonly List<Rect> _armyBadgeRects = new List<Rect>(64);

        private bool _lmbDown;
        private Vector2 _lmbPos;
        private float _lastClickTime = -10f;
        private int _lastClickProv = -1;
        private bool _rmbDown;
        private float _rmbTime;
        private Vector2 _rmbPos;
        private Vector2 _outlinerScroll;
        private Vector2 _vassalScroll;
        private Vector2 _titleModalScroll;
        private bool _decisionsOpen = true;
        private bool _titleModalOpen;
        private Rect _expandBadgeRect;

        public static bool IsPointerOverUI()
        {
            if (Instance == null || !CK3NativeEngine.IsActive) return false;
            return Instance.CheckPointerOverUI();
        }

        private void Awake() { Instance = this; }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            DestroyTex(ref _bgTex); DestroyTex(ref _secTex); DestroyTex(ref _btnTex);
            DestroyTex(ref _btnHoverTex); DestroyTex(ref _btnActTex); DestroyTex(ref _btnDangerTex);
            DestroyTex(ref _badgeOwnTex); DestroyTex(ref _badgeSelTex); DestroyTex(ref _badgeEnemyTex);
            DestroyTex(ref _barBgTex); DestroyTex(ref _barFillTex);
        }

        private void Update()
        {
            if (SmoothLoader.isLoading() || World.world == null) return;
            if (IsTypingInUi()) return;

            // Hotkeys to enter/toggle Native 13,269-Province CK3 World
            if (Input.GetKeyDown(KeyCode.F4))
            {
                TabletopControlUI.SuppressVanillaHotkeysUntil = Time.unscaledTime + 0.30f;
                CK3NativeEngine.ToggleNativeMode();
                return;
            }
            if ((Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) &&
                (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) &&
                (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)) &&
                Input.GetKeyDown(KeyCode.N))
            {
                TabletopControlUI.SuppressVanillaHotkeysUntil = Time.unscaledTime + 0.35f;
                CK3NativeEngine.EnterNativeMode("1066");
                return;
            }

            if (!CK3NativeEngine.IsActive || !CK3NativeEngine.Data.IsLoaded) return;

            // One-key art style toggle: F3 (when no Shift held) or Ctrl+Shift+Alt+P
            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            if ((!ctrl && !shift && !alt && Input.GetKeyDown(KeyCode.F3)) ||
                (ctrl && shift && alt && Input.GetKeyDown(KeyCode.P)))
            {
                TabletopControlUI.SuppressVanillaHotkeysUntil = Time.unscaledTime + 0.30f;
                TabletopConfig.NativeMapPixelStyle = !TabletopConfig.NativeMapPixelStyle;
                if (TabletopControlUI.Instance != null)
                {
                    TabletopControlUI.Instance.ShowToast(TabletopConfig.NativeMapPixelStyle
                        ? "已切换原生 CK3 地图画风: WorldBox 经典像素画风"
                        : "已切换原生 CK3 地图画风: CK3 写实 3D 地貌");
                }
            }

            // Calendar speed & pause hotkeys
            if (Input.GetKeyDown(KeyCode.Space))
            {
                TabletopControlUI.SuppressVanillaHotkeysUntil = Time.unscaledTime + 0.20f;
                CK3NativeEngine.Paused = !CK3NativeEngine.Paused;
            }
            else if (Input.GetKeyDown(KeyCode.Alpha1)) CK3NativeEngine.Speed = 1;
            else if (Input.GetKeyDown(KeyCode.Alpha2)) CK3NativeEngine.Speed = 2;
            else if (Input.GetKeyDown(KeyCode.Alpha3)) CK3NativeEngine.Speed = 3;
            else if (Input.GetKeyDown(KeyCode.Alpha4)) CK3NativeEngine.Speed = 4;
            else if (Input.GetKeyDown(KeyCode.Alpha5)) CK3NativeEngine.Speed = 5;
            else if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (CK3NativeEngine.ActiveSuccessionCard != null) CK3NativeEngine.DismissSuccessionCard();
                else if (CK3NativeEngine.HasAnyHierarchyExpansion) CK3NativeEngine.CollapseAllExpandedRealms();
                else if (CK3NativeEngine.SelectedArmyId > 0) CK3NativeEngine.SelectedArmyId = -1;
                else if (CK3NativeEngine.SelectedProvId > 0) { CK3NativeEngine.SelectedProvId = -1; CK3NativeEngine.NotifyHighlightChanged(); }
            }

            UpdateProvinceHoverAndClicks();
        }

        private void UpdateProvinceHoverAndClicks()
        {
            bool overUi = CheckPointerOverUI() || TabletopControlUI.IsPointerOverControlUI();
            bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);

            int newHover = -1;
            Vector3 mapHit;
            if (!overUi && TryMouseToNativeMap(out mapHit))
            {
                newHover = CK3NativeEngine.Data.GetProvinceAtWorldPos(mapHit.x, mapHit.y);
            }
            if (newHover != CK3NativeEngine.HoveredProvId)
            {
                CK3NativeEngine.HoveredProvId = newHover;
                CK3NativeEngine.NotifyHighlightChanged();
            }

            // Left-click selects any of the 13,269 provinces; Ctrl+Left-Click OR Double-Click expands/drills CK3 vassal & De Jure hierarchy!
            if (Input.GetMouseButtonDown(0))
            {
                _lmbDown = !overUi && !alt;
                _lmbPos = Input.mousePosition;
            }
            if (_lmbDown && Input.GetMouseButtonUp(0))
            {
                _lmbDown = false;
                if (Vector2.Distance(_lmbPos, (Vector2)Input.mousePosition) <= 8f)
                {
                    bool ctrlHeld = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
                    float now = Time.unscaledTime;
                    bool isDoubleClick = (now - _lastClickTime <= 0.36f) && (Vector2.Distance(_lmbPos, (Vector2)Input.mousePosition) <= 8f)
                                      && ((newHover > 0 && _lastClickProv > 0) || (newHover <= 0 && _lastClickProv <= 0));
                    _lastClickTime = isDoubleClick ? -10f : now;
                    _lastClickProv = newHover;

                    // Double-click empty land/sea/wasteland -> collapse all expanded hierarchies (CK3 UX!)
                    bool isEmptyClick = newHover <= 0 || CK3NativeEngine.Data.IsImpassableProvince(newHover)
                                     || CK3NativeEngine.Data.CountyOfProv[newHover] < 0;
                    if (isDoubleClick && isEmptyClick)
                    {
                        if (CK3NativeEngine.TotalHierarchyExpansions > 0)
                        {
                            CK3NativeEngine.CollapseAllExpandedRealms();
                            if (TabletopControlUI.Instance != null)
                                TabletopControlUI.Instance.ShowToast(CK3InstitutionSystem.L("▲ 已收起全部展开层级", "Collapsed all expanded hierarchies"));
                        }
                    }
                    else if (newHover > 0)
                    {
                        CK3NativeEngine.SelectedProvId = newHover;
                        if (ctrlHeld || isDoubleClick)
                        {
                            CK3NativeEngine.HandleCtrlClickProvince(newHover);
                        }
                        else
                        {
                            CK3NativeEngine.NotifyHighlightChanged();
                        }
                    }
                }
            }

            // Short Right-click:
            //   - Ctrl+Right-Click -> CK3 Step-Up Collapse 1 hierarchy tier!
            //   - Normal Right-Click with SelectedArmy -> A* Army March Order across 13,269 provinces!
            if (Input.GetMouseButtonDown(1))
            {
                bool ctrlR = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
                if (!overUi && !alt && (ctrlR || CK3NativeEngine.SelectedArmyId > 0))
                {
                    _rmbDown = true;
                    _rmbTime = Time.unscaledTime;
                    _rmbPos = Input.mousePosition;
                }
                else _rmbDown = false;
            }
            if (_rmbDown && Input.GetMouseButtonUp(1))
            {
                _rmbDown = false;
                if (!alt && Time.unscaledTime - _rmbTime <= 0.35f &&
                    Vector2.Distance(_rmbPos, (Vector2)Input.mousePosition) <= 12f)
                {
                    bool ctrlR = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
                    if (ctrlR)
                    {
                        CK3NativeEngine.HandleCtrlRightClickProvince(newHover);
                    }
                    else if (CK3NativeEngine.SelectedArmyId > 0 && newHover > 0)
                    {
                        CK3NativeEngine.IssueArmyMoveOrder(CK3NativeEngine.SelectedArmyId, newHover);
                    }
                }
            }
        }

        private static bool TryMouseToNativeMap(out Vector3 hit)
        {
            hit = Vector3.zero;
            TabletopCameraController camCtrl = TabletopCameraController.Instance;
            if (camCtrl != null && camCtrl.TryScreenPointToMapPlane(Input.mousePosition, out hit))
            {
                return hit.x >= 0f && hit.x < CK3NativeWorldData.WorldWidth &&
                       hit.y >= 0f && hit.y < CK3NativeWorldData.WorldHeight;
            }
            return false;
        }

        private bool CheckPointerOverUI()
        {
            Vector2 gp = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            if (_topBarRect.width > 1f && _topBarRect.Contains(gp)) return true;
            if (_rulerRect.width > 1f && _rulerRect.Contains(gp)) return true;
            if (_provPanelRect.width > 1f && _provPanelRect.Contains(gp)) return true;
            if (_outlinerRect.width > 1f && _outlinerRect.Contains(gp)) return true;
            if (_mapModeRect.width > 1f && _mapModeRect.Contains(gp)) return true;
            if (_expandBadgeRect.width > 1f && _expandBadgeRect.Contains(gp)) return true;
            if (_modalRect.width > 1f && _modalRect.Contains(gp)) return true;
            for (int i = 0; i < _armyBadgeRects.Count; i++) if (_armyBadgeRects[i].Contains(gp)) return true;
            return false;
        }

        private void OnGUI()
        {
            _topBarRect = _rulerRect = _provPanelRect = _outlinerRect = _mapModeRect = _expandBadgeRect = _modalRect = Rect.zero;
            _armyBadgeRects.Clear();

            if (!CK3NativeEngine.IsActive || !CK3NativeEngine.Data.IsLoaded) return;
            EnsureStyles();

            // Draw UI panels first so army & siege badges clip cleanly behind them (and behind vanilla bottom Tab if open!)
            DrawTopBar();
            DrawRulerCard();
            DrawProvinceInspector();
            DrawOutliner();
            DrawMapModeStrip();
            DrawSiegeBadges();
            DrawArmyBadges();
            DrawHoverTooltip();

            if (CK3NativeEngine.ActiveSuccessionCard != null) DrawSuccessionModal(CK3NativeEngine.ActiveSuccessionCard);
            else if (CK3NativeEngine.ActiveEvent != null) DrawEventModal(CK3NativeEngine.ActiveEvent);
            else if (_titleModalOpen) DrawNativeTitleModal();
        }

        // =====================================================================
        // Clickable 3D Army Badges (Realm/DeJure names are now 3D curved calligraphy in CK3NativeRenderer!)
        // =====================================================================

        private void DrawCloseUpCountySubNames()
        {
            CK3NativeRenderer rend = CK3NativeRenderer.Instance;
            Camera cam = World.world != null ? World.world.camera : Camera.main;
            if (rend == null || cam == null || rend.CloseUpCountyLabels.Count == 0) return;

            bool isCountiesMode = CK3NativeEngine.ActiveMapMode == NativeMapMode.Counties;
            bool hasLevel2Drill = CK3NativeEngine.ExpandedVassalIds.Count > 0 &&
                (CK3NativeEngine.ActiveMapMode == NativeMapMode.Realms || CK3NativeEngine.ActiveMapMode == NativeMapMode.DirectVassals);
            bool crispMode = isCountiesMode || (hasLevel2Drill && rend.CurrentZoomStageT >= 0.28f);

            float alpha = crispMode
                ? (1.0f - Mathf.SmoothStep(0.0f, 1.0f, Mathf.InverseLerp(0.58f, 0.94f, rend.CurrentFlatLerp))) * 0.94f
                : (1.0f - Mathf.SmoothStep(0.0f, 1.0f, Mathf.InverseLerp(0.10f, 0.28f, rend.CurrentZoomStageT))) * 0.50f;
            if (alpha <= 0.02f) return;

            Color prev = GUI.color;
            int prevFont = _countySubLabelStyle.fontSize;
            FontStyle prevStyle = _countySubLabelStyle.fontStyle;
            _countySubLabelStyle.fontSize = crispMode ? 12 : 11;
            _countySubLabelStyle.fontStyle = crispMode ? FontStyle.Bold : FontStyle.Normal;

            for (int i = 0; i < rend.CloseUpCountyLabels.Count; i++)
            {
                CK3NativeRenderer.NativeMapLabel lb = rend.CloseUpCountyLabels[i];
                Vector3 sp = cam.WorldToScreenPoint(new Vector3(lb.WorldX, lb.WorldY - (crispMode ? 0.5f : 2.2f), TabletopStageManager.MapPlaneZ - 0.6f));
                if (sp.z <= 0.1f) continue;
                float gx = sp.x;
                float gy = Screen.height - sp.y;
                if (gx < 36f || gx > Screen.width - 36f || gy < 46f || gy > Screen.height - 48f) continue;

                Rect r = new Rect(gx - 54f, gy - 9f, 108f, 19f);
                if (crispMode)
                {
                    GUI.color = new Color(0.07f, 0.05f, 0.03f, alpha * 0.92f);
                    GUI.Label(new Rect(r.x - 1f, r.y, r.width, r.height), lb.Text, _countySubLabelStyle);
                    GUI.Label(new Rect(r.x + 1f, r.y, r.width, r.height), lb.Text, _countySubLabelStyle);
                    GUI.Label(new Rect(r.x, r.y - 1f, r.width, r.height), lb.Text, _countySubLabelStyle);
                    GUI.Label(new Rect(r.x, r.y + 1f, r.width, r.height), lb.Text, _countySubLabelStyle);
                    GUI.color = new Color(1.00f, 0.96f, 0.86f, alpha);
                    GUI.Label(r, lb.Text, _countySubLabelStyle);
                }
                else
                {
                    GUI.color = new Color(0.10f, 0.08f, 0.05f, alpha * 0.85f);
                    GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), lb.Text, _countySubLabelStyle);
                    GUI.color = new Color(0.98f, 0.94f, 0.84f, alpha);
                    GUI.Label(r, lb.Text, _countySubLabelStyle);
                }
            }
            _countySubLabelStyle.fontSize = prevFont;
            _countySubLabelStyle.fontStyle = prevStyle;
            GUI.color = prev;
        }

        private bool IsOccludedByNativeUi(Rect r)
        {
            if (ScrollWindow.isWindowActive()) return true;
            if (r.yMax > VanillaTabToggleController.GetVanillaBottomBarTopGuiY()) return true;
            if (_topBarRect.width > 1f && _topBarRect.Overlaps(r)) return true;
            if (_rulerRect.width > 1f && _rulerRect.Overlaps(r)) return true;
            if (_provPanelRect.width > 1f && _provPanelRect.Overlaps(r)) return true;
            if (_outlinerRect.width > 1f && _outlinerRect.Overlaps(r)) return true;
            if (_mapModeRect.width > 1f && _mapModeRect.Overlaps(r)) return true;
            if (_expandBadgeRect.width > 1f && _expandBadgeRect.Overlaps(r)) return true;
            if (TabletopControlUI.OverlapsControlUI(r)) return true;
            return false;
        }

        private void DrawSiegeBadges()
        {
            if (CK3NativeEngine.ActiveSuccessionCard != null || CK3NativeEngine.ActiveEvent != null) return;
            CK3NativeRenderer rend = CK3NativeRenderer.Instance;
            Camera cam = World.world != null ? World.world.camera : Camera.main;
            if (rend == null || cam == null || rend.SiegeBadges.Count == 0) return;

            for (int i = 0; i < rend.SiegeBadges.Count; i++)
            {
                CK3NativeRenderer.NativeSiegeBadge s = rend.SiegeBadges[i];
                Vector3 sp = cam.WorldToScreenPoint(new Vector3(s.WorldPos.x, s.WorldPos.y - 2.6f, s.WorldPos.z - 1.6f));
                if (sp.z <= 0.1f) continue;
                float gx = sp.x;
                float gy = Screen.height - sp.y;
                if (gx < 0f || gx > Screen.width || gy < 40f || gy > Screen.height - 40f) continue;

                string txt = s.IsLiberation
                    ? string.Format("🛡 收复 {0:F0}%", s.Progress)
                    : string.Format("🔥 围城 {0:F0}%", s.Progress);
                float w = 92f;
                Rect r = new Rect(gx - w * 0.5f, gy - 12f, w, 24f);
                if (IsOccludedByNativeUi(r)) continue;
                GUI.DrawTexture(r, _barBgTex);
                Color prev = GUI.color;
                GUI.color = s.IsLiberation ? new Color(0.26f, 0.78f, 0.42f, 0.92f) : new Color(0.86f, 0.34f, 0.22f, 0.92f);
                GUI.DrawTexture(new Rect(r.x + 2f, r.y + r.height - 6f, (r.width - 4f) * Mathf.Clamp01(s.Progress / 100f), 4f), Texture2D.whiteTexture);
                GUI.color = prev;
                GUI.Label(new Rect(r.x, r.y + 1f, r.width, 16f), txt, _countySubLabelStyle);
            }
        }

        private void DrawArmyBadges()
        {
            CK3NativeRenderer rend = CK3NativeRenderer.Instance;
            Camera cam = World.world != null ? World.world.camera : Camera.main;
            if (rend == null || cam == null || rend.ArmyBadges.Count == 0) return;

            for (int i = 0; i < rend.ArmyBadges.Count; i++)
            {
                CK3NativeRenderer.NativeArmyBadge b = rend.ArmyBadges[i];
                Vector3 sp = cam.WorldToScreenPoint(new Vector3(b.WorldPos.x, b.WorldPos.y, b.WorldPos.z - 3.5f));
                if (sp.z <= 0.1f) continue;
                float gx = sp.x;
                float gy = Screen.height - sp.y;
                if (gx < 0f || gx > Screen.width || gy < 40f || gy > Screen.height - 40f) continue;

                string icon = b.IsRetreating ? "🏳" : (b.IsAtSea ? "⛵" : (b.IsLiberating ? "🛡" : (b.IsSieging ? "🔥" : "⚔")));
                string txt = string.Format("{0} {1} | {2}", icon, b.Troops, Shorten(b.RealmName, 5));
                float w = Mathf.Clamp(68f + txt.Length * 6.5f, 84f, 164f);
                Rect r = new Rect(gx - w * 0.5f, gy - 11f, w, 22f);
                if (IsOccludedByNativeUi(r)) continue;
                _armyBadgeRects.Add(r);

                GUIStyle st = b.IsSelected ? _badgeSelStyle : (b.IsPlayer ? _badgeOwnStyle : _badgeEnemyStyle);
                if (GUI.Button(r, txt, st))
                {
                    if (b.IsPlayer)
                    {
                        CK3NativeEngine.SelectedArmyId = b.ArmyId;
                        if (TabletopControlUI.Instance != null)
                            TabletopControlUI.Instance.ShowToast(CK3InstitutionSystem.L("已选中王师 — 右键敌省围城或右键己方失地收复！", "Army selected — Right-click enemy county to siege or occupied land to liberate!"));
                    }
                }
            }
        }

        // =====================================================================
        // Top Chronometer, Ruler Life Card, Province 6-Tier Inspector, Outliner, 11-Mode Bar
        // =====================================================================

        private void DrawTopBar()
        {
            float w = 856f;
            _topBarRect = new Rect((Screen.width - w) * 0.5f, 8f, w, 34f);
            GUILayout.BeginArea(_topBarRect, _panelStyle);
            GUILayout.BeginHorizontal();

            GUILayout.Label("👑 " + CK3NativeEngine.FormattedDate, _titleStyle, GUILayout.Width(118f));

            if (GUILayout.Button(CK3NativeEngine.Paused ? "▶" : "⏸", CK3NativeEngine.Paused ? _btnActStyle : _btnStyle, GUILayout.Width(26f), GUILayout.Height(22f)))
                CK3NativeEngine.Paused = !CK3NativeEngine.Paused;
            for (int s = 1; s <= 5; s++)
            {
                if (GUILayout.Button(s.ToString(), (!CK3NativeEngine.Paused && CK3NativeEngine.Speed == s) ? _btnActStyle : _btnStyle, GUILayout.Width(21f), GUILayout.Height(22f)))
                {
                    CK3NativeEngine.Speed = s;
                    CK3NativeEngine.Paused = false;
                }
            }

            GUILayout.Space(5f);
            if (GUILayout.Button("1066", CK3NativeEngine.ActiveScenario == "1066" ? _btnActStyle : _btnStyle, GUILayout.Width(42f), GUILayout.Height(22f)))
                CK3NativeEngine.LoadScenario("1066");
            if (GUILayout.Button("867", CK3NativeEngine.ActiveScenario == "867" ? _btnActStyle : _btnStyle, GUILayout.Width(36f), GUILayout.Height(22f)))
                CK3NativeEngine.LoadScenario("867");
            if (GUILayout.Button("破碎", CK3NativeEngine.ActiveScenario == "shattered" ? _btnActStyle : _btnStyle, GUILayout.Width(40f), GUILayout.Height(22f)))
                CK3NativeEngine.LoadScenario("shattered");

            GUILayout.Space(5f);
            if (GUILayout.Button(
                TabletopConfig.NativeMapPixelStyle ? "画风: WB像素[F3]" : "画风: CK3写实[F3]",
                TabletopConfig.NativeMapPixelStyle ? _btnActStyle : _btnStyle,
                GUILayout.Width(116f), GUILayout.Height(22f)))
            {
                TabletopConfig.NativeMapPixelStyle = !TabletopConfig.NativeMapPixelStyle;
            }

            GUILayout.Space(5f);
            if (GUILayout.Button("存档", _btnStyle, GUILayout.Width(40f), GUILayout.Height(22f))) CK3NativeEngine.QuickSave();
            if (GUILayout.Button("读档", _btnStyle, GUILayout.Width(40f), GUILayout.Height(22f))) CK3NativeEngine.QuickLoad();

            GUILayout.FlexibleSpace();
            GUILayout.Label("13,269省", _mutedStyle, GUILayout.Width(54f));
            if (GUILayout.Button("退出[F4]", _btnDangerStyle, GUILayout.Width(64f), GUILayout.Height(22f)))
                CK3NativeEngine.ExitNativeMode();

            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private void DrawRulerCard()
        {
            NativeRealm pr = CK3NativeEngine.GetRealm(CK3NativeEngine.PlayerRealmId);
            if (pr == null) return;

            float w = 382f;
            float h = _decisionsOpen ? 316f : 196f;
            _rulerRect = new Rect(12f, Screen.height - h - 12f, w, h);

            GUILayout.BeginArea(_rulerRect, _panelStyle);
            GUILayout.BeginHorizontal();
            Rect portraitRect = GUILayoutUtility.GetRect(66f, 74f, GUILayout.Width(66f), GUILayout.Height(74f));
            CK3PixelPortraitHelper.DrawNativeRealmPortrait(portraitRect, pr);
            GUILayout.Space(6f);
            GUILayout.BeginVertical();
            GUILayout.Label(pr.DisplayName + " · " + CK3InstitutionSystem.TierLabel(pr.Tier), _titleStyle);
            GUILayout.Label(string.Format("君主: {0} ({1}岁)", pr.RulerName, pr.RulerAge), _bodyStyle);
            GUILayout.Label(string.Format("王族: {0} · {1}", pr.DynastyName, CK3InstitutionSystem.GovLabel(pr.Gov)), _mutedStyle);
            GUILayout.Label(string.Format("领地: {0} 伯爵领  |  天命: {1}/100  |  压力: {2}", pr.CountyCount, pr.Mandate, CK3NativeEngine.PlayerStress), _mutedStyle);
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();

            GUILayout.Space(3f);
            GUILayout.BeginVertical(_secStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label(string.Format("💰 {0:F0} (+{1:F1}/月)", pr.Gold, pr.MonthlyIncome), _bodyStyle);
            GUILayout.Label(string.Format("👑 威望 {0:F0}", pr.Prestige), _bodyStyle);
            GUILayout.Label(string.Format("⚔ {0}", pr.MaxLevies), _bodyStyle);
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            // 5 Lifestyles
            GUILayout.Space(3f);
            GUILayout.BeginHorizontal();
            string[] lsLabels = new string[] { "军事", "外交", "内政", "谋略", "博学" };
            for (int i = 0; i < 5; i++)
            {
                LordLifestyle ls = (LordLifestyle)i;
                if (GUILayout.Button(lsLabels[i], CK3NativeEngine.PlayerLifestyle == ls ? _btnActStyle : _btnStyle, GUILayout.Height(20f)))
                    CK3NativeEngine.SetPlayerLifestyle(ls);
            }
            GUILayout.EndHorizontal();

            // Action row
            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("⚔ 集结王师", _btnActStyle, GUILayout.Height(24f))) CK3NativeEngine.RaiseOrRallyPlayerArmy();
            if (GUILayout.Button("🏆 创立头衔", _btnStyle, GUILayout.Height(24f))) CK3NativeEngine.TryCreateHigherTitle(pr.Id);
            if (GUILayout.Button(_decisionsOpen ? "收起 ▾" : "决议 ▴", _btnStyle, GUILayout.Width(58f), GUILayout.Height(24f)))
                _decisionsOpen = !_decisionsOpen;
            GUILayout.EndHorizontal();

            if (_decisionsOpen)
            {
                GUILayout.Space(4f);
                GUILayout.BeginVertical(_secStyle);
                GUILayout.BeginHorizontal();
                DrawDecBtn(0, "宴会(-50金)");
                DrawDecBtn(1, "围猎(-40金)");
                DrawDecBtn(2, "巡幸(-80金)");
                GUILayout.EndHorizontal();
                GUILayout.Space(2f);
                GUILayout.BeginHorizontal();
                DrawDecBtn(3, "求嗣立储");
                DrawDecBtn(4, "征禁卫(-70)");
                DrawDecBtn(5, "王室法典");
                GUILayout.EndHorizontal();
                GUILayout.EndVertical();

                if (CK3NativeEngine.Chronicle.Count > 0)
                    GUILayout.Label(CK3NativeEngine.Chronicle[0], _mutedStyle);
            }

            GUILayout.EndArea();
        }

        private void DrawProvinceInspector()
        {
            int pid = CK3NativeEngine.SelectedProvId;
            if (pid <= 0 || pid >= CK3NativeEngine.Data.ProvCount) return;

            CK3NativeWorldData data = CK3NativeEngine.Data;
            int cid = data.CountyOfProv[pid];
            bool isLand = cid >= 0 && cid < data.Counties.Count;

            NativeCountyState cs = isLand ? CK3NativeEngine.Counties[cid] : null;
            NativeRealm topOwner = cs != null ? CK3NativeEngine.GetRealm(cs.OwnerRealmId) : null;
            int visRealmId = cs != null ? CK3NativeEngine.ResolveDisplayedRealmId(cs, CK3NativeEngine.ActiveMapMode) : -1;
            NativeRealm focusRealm = CK3NativeEngine.GetRealm(visRealmId) ?? topOwner;
            List<NativeRealm> directVassals = (focusRealm != null) ? CK3NativeEngine.GetDirectVassals(focusRealm.Id) : null;
            bool isFocusExpanded = focusRealm != null && CK3NativeEngine.ExpandedRealmIds.Contains(focusRealm.Id);
            bool showVassalList = (isFocusExpanded || (focusRealm != topOwner)) && directVassals != null && directVassals.Count > 0;

            bool showDeJureBtn = CK3NativeEngine.ActiveMapMode == NativeMapMode.DeJureHegemony ||
                                 CK3NativeEngine.ActiveMapMode == NativeMapMode.DeJureEmpire ||
                                 CK3NativeEngine.ActiveMapMode == NativeMapMode.DeJureKingdom ||
                                 CK3NativeEngine.ActiveMapMode == NativeMapMode.DeJureDuchy;
            float w = 352f;
            bool hasOccBlock = cs != null && (cs.OccupiedByRealmId >= 0 || cs.SiegeProgress > 0.1f);
            float h = !isLand ? 96f : ((showVassalList ? 476f : 380f) + (showDeJureBtn ? 28f : 0f) + (hasOccBlock ? 48f : 0f));
            _provPanelRect = new Rect(12f, 52f, w, h);

            GUILayout.BeginArea(_provPanelRect, _panelStyle);
            GUILayout.BeginHorizontal();
            string head = isLand
                ? string.Format("{0}（省 #{1}）", data.Counties[cid].DisplayName, pid)
                : string.Format("海域 / 荒地（省 #{0}）", pid);
            GUILayout.Label(head, _titleStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("×", _btnStyle, GUILayout.Width(22f), GUILayout.Height(20f)))
            {
                CK3NativeEngine.SelectedProvId = -1;
                CK3NativeEngine.NotifyHighlightChanged();
                GUILayout.EndArea();
                return;
            }
            GUILayout.EndHorizontal();

            if (!isLand)
            {
                GUILayout.Space(6f);
                GUILayout.Label("CK3 原生海域/海峡节点：选中军团后可右键跨海航行（自动切换 3D 帆船）。", _mutedStyle);
                GUILayout.EndArea();
                return;
            }

            NativeTitleDef cDef = data.Counties[cid];
            NativeRealm owner = topOwner;
            NativeRealm activeSub = focusRealm ?? owner;
            NativeRealm activeLiege = (activeSub != null && activeSub.LiegeRealmId >= 0) ? CK3NativeEngine.GetRealm(activeSub.LiegeRealmId) : null;

            // 6-Tier De Jure Lineage
            int dIdx = CK3NativeEngine.GetCountyAncestorTitleIdx(cid, 2);
            int kIdx = CK3NativeEngine.GetCountyAncestorTitleIdx(cid, 3);
            int eIdx = CK3NativeEngine.GetCountyAncestorTitleIdx(cid, 4);
            int hIdx = CK3NativeEngine.GetCountyAncestorTitleIdx(cid, 5);

            string dName = (dIdx >= 0 && dIdx < data.Duchies.Count) ? data.Duchies[dIdx].DisplayName : "—";
            string kName = (kIdx >= 0 && kIdx < data.Kingdoms.Count) ? data.Kingdoms[kIdx].DisplayName : "—";
            string eName = (eIdx >= 0 && eIdx < data.Empires.Count) ? data.Empires[eIdx].DisplayName : "—";
            string hName = (hIdx >= 0 && hIdx < data.Hegemonies.Count) ? data.Hegemonies[hIdx].DisplayName : "—";

            int effCultId = (cs != null && cs.CultureId >= 0) ? cs.CultureId : cDef.CultureId;
            int effFaithId = (cs != null && cs.FaithId >= 0) ? cs.FaithId : cDef.FaithId;
            string cultName = (effCultId >= 0 && effCultId < data.Cultures.Count) ? data.Cultures[effCultId].NameZh : "—";
            string faithName = (effFaithId >= 0 && effFaithId < data.Faiths.Count) ? data.Faiths[effFaithId].NameZh : "—";

            GUILayout.BeginVertical(_secStyle);
            GUILayout.BeginHorizontal();
            if (activeSub != null)
            {
                Rect fpRect = GUILayoutUtility.GetRect(52f, 58f, GUILayout.Width(52f), GUILayout.Height(58f));
                CK3PixelPortraitHelper.DrawNativeRealmPortrait(fpRect, activeSub);
                GUILayout.Space(6f);
            }
            GUILayout.BeginVertical();
            bool inspectingVassal = activeSub != null && owner != null && activeSub.Id != owner.Id;
            GUILayout.Label(string.Format("{0}: {1}（{2} · {3}）",
                inspectingVassal ? "当前封臣" : "最高领主",
                activeSub != null ? activeSub.DisplayName : "无主",
                activeSub != null ? CK3InstitutionSystem.TierLabel(activeSub.Tier) : "—",
                activeSub != null ? CK3InstitutionSystem.GovLabel(activeSub.Gov) : "—"), _bodyStyle);
            if (activeSub != null)
                GUILayout.Label(string.Format("领主: {0} ({1}岁) · {2} ({3}伯)", activeSub.RulerName, activeSub.RulerAge, activeSub.DynastyName, activeSub.CountyCount), _mutedStyle);
            if (inspectingVassal && activeLiege != null)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(string.Format("直属宗主: {0}（最高: {1}）", activeLiege.DisplayName, owner.DisplayName), _mutedStyle);
                if (GUILayout.Button("↑收起", _btnStyle, GUILayout.Width(44f), GUILayout.Height(18f)))
                    CK3NativeEngine.HandleCtrlRightClickProvince(pid);
                GUILayout.EndHorizontal();
            }
            GUILayout.Label(string.Format("发展度: {0} | 控制: {1}% | {2} · {3}",
                cs.Development, cs.Control, cultName, faithName), _mutedStyle);
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            GUILayout.Space(4f);
            GUILayout.BeginVertical(_secStyle);
            GUILayout.Label("6 级法理谱系", _titleStyle);
            GUILayout.Label(string.Format("公国: {0}  |  王国: {1}", dName, kName), _bodyStyle);
            GUILayout.Label(string.Format("帝国: {0}  |  霸权: {1}", eName, hName), _bodyStyle);
            GUILayout.EndVertical();

            if (cs.OccupiedByRealmId >= 0 || cs.SiegeProgress > 0.1f)
            {
                GUILayout.Space(4f);
                GUILayout.BeginVertical(_secStyle);
                NativeRealm occ = CK3NativeEngine.GetRealm(cs.OccupiedByRealmId);
                string occStr;
                if (cs.IsBeingLiberated && cs.SiegingArmyId >= 0)
                    occStr = string.Format("🛡 正在收复失地 ({0:F0}%) · 占领方: {1}", cs.SiegeProgress, occ != null ? occ.DisplayName : "敌军");
                else if (cs.OccupiedByRealmId >= 0)
                    occStr = "🔥 已被 " + (occ != null ? occ.DisplayName : "敌军") + " 占领 (100%)";
                else
                    occStr = string.Format("🔥 正在围城攻打 ({0:F0}%)", cs.SiegeProgress);
                GUILayout.Label(occStr, _titleStyle);
                float barPct = (cs.SiegingArmyId >= 0) ? (cs.SiegeProgress / 100f) : (cs.OccupiedByRealmId >= 0 ? 1f : cs.SiegeProgress / 100f);
                Rect br = GUILayoutUtility.GetRect(10f, 8f, GUILayout.ExpandWidth(true));
                GUI.DrawTexture(br, _barBgTex);
                GUI.DrawTexture(new Rect(br.x + 1, br.y + 1, (br.width - 2) * Mathf.Clamp01(barPct), br.height - 2), _barFillTex);
                if (owner != null && owner.Id == CK3NativeEngine.PlayerRealmId && cs.OccupiedByRealmId >= 0 && !cs.IsBeingLiberated)
                {
                    GUILayout.Space(2f);
                    if (GUILayout.Button("🛡 立即派兵收复此伯爵领", _btnActStyle, GUILayout.Height(22f)))
                        CK3NativeEngine.DispatchPlayerArmyToCounty(cid);
                }
                GUILayout.EndVertical();
            }

            // CK3 Vassal / De Jure Hierarchy Expansion Row + Interactive Direct Vassal List
            NativeMapMode curMode = CK3NativeEngine.ActiveMapMode;
            bool isDeJureMode = curMode == NativeMapMode.DeJureHegemony || curMode == NativeMapMode.DeJureEmpire ||
                                curMode == NativeMapMode.DeJureKingdom || curMode == NativeMapMode.DeJureDuchy;
            if (isDeJureMode)
            {
                GUILayout.Space(4f);
                string djLbl = curMode == NativeMapMode.DeJureHegemony ? "📂 展开霸权下级帝国 [双击/Ctrl+左键]"
                             : (curMode == NativeMapMode.DeJureEmpire ? "📂 展开帝国下级王国 [双击/Ctrl+左键]"
                             : (curMode == NativeMapMode.DeJureKingdom ? string.Format("📂 展开 {0} 下级公国/伯爵 [双击/Ctrl+左键]", kName)
                             : string.Format("📂 展开 {0} 下级伯爵领 [双击/Ctrl+左键]", dName)));
                if (GUILayout.Button(djLbl, CK3NativeEngine.ExpandedDeJureKeys.Count > 0 ? _btnActStyle : _btnStyle, GUILayout.Height(23f)))
                {
                    CK3NativeEngine.HandleCtrlClickProvince(pid);
                }
            }
            if (activeSub != null && activeSub.Alive)
            {
                GUILayout.Space(4f);
                // No-Ctrl CK3 Hierarchy Picker: Overall Sovereign | Expand Vassals | Royal Domain | Collapse!
                GUILayout.BeginHorizontal();
                if (owner != null && owner.Id != activeSub.Id)
                {
                    if (GUILayout.Button("整体: " + Shorten(owner.DisplayName, 5), _btnStyle, GUILayout.Height(21f)))
                    {
                        CK3NativeEngine.ExpandedRealmIds.Remove(owner.Id);
                        CK3NativeEngine.ExpandedVassalIds.Remove(owner.Id);
                        CK3NativeEngine.NotifyHighlightChanged();
                    }
                }
                if (owner != null && owner.Alive && owner.CountyCount >= 2)
                {
                    bool domExp = CK3NativeEngine.ExpandedVassalIds.Contains(owner.Id);
                    if (GUILayout.Button(domExp ? "收起直辖" : "🏠 直辖领地", domExp ? _btnActStyle : _btnStyle, GUILayout.Height(21f)))
                    {
                        if (domExp) CK3NativeEngine.ExpandedVassalIds.Remove(owner.Id);
                        else
                        {
                            CK3NativeEngine.ExpandedVassalIds.Add(owner.Id);
                            if (owner.CapitalProvId > 0)
                            {
                                CK3NativeEngine.SelectedProvId = owner.CapitalProvId;
                                Vector2 cp = data.GetProvinceWorldXY(owner.CapitalProvId);
                                if (World.world != null && World.world.move_camera != null)
                                    World.world.move_camera.focusOn(new Vector3(cp.x, cp.y, 0f));
                            }
                        }
                        CK3NativeEngine.NotifyHighlightChanged();
                    }
                }
                if (isFocusExpanded)
                {
                    if (GUILayout.Button("▲ 收起一级", _btnStyle, GUILayout.Width(68f), GUILayout.Height(21f)))
                        CK3NativeEngine.HandleCtrlRightClickProvince(pid);
                }
                GUILayout.EndHorizontal();

                int vCount = directVassals != null ? directVassals.Count : 0;
                string expLbl = isFocusExpanded
                    ? string.Format("▲ 收起 {0} 下级封臣（免按Ctrl）", activeSub.DisplayName)
                    : (vCount > 0
                        ? string.Format("📂 展开 {0} 下级封臣 ({1} 封臣 · 双击/点此)", activeSub.DisplayName, vCount)
                        : (activeSub.CountyCount >= 2
                            ? (CK3NativeEngine.ExpandedVassalIds.Contains(activeSub.Id) ? "▲ 收起直辖伯爵领" : string.Format("📂 展开 {0} 直辖伯爵领 ({1}伯)", activeSub.DisplayName, activeSub.CountyCount))
                            : "ℹ 单伯爵领封臣"));
                if (GUILayout.Button(expLbl, isFocusExpanded ? _btnActStyle : _btnStyle, GUILayout.Height(23f)))
                {
                    CK3NativeEngine.ToggleExpandRealm(activeSub.Id);
                }

                if (showVassalList)
                {
                    GUILayout.Space(3f);
                    GUILayout.BeginVertical(_secStyle);
                    GUILayout.Label(string.Format("{0} 的直属封臣 ({1}) · 点击定位，[展开]继续下钻", activeSub.DisplayName, directVassals.Count), _mutedStyle);
                    _vassalScroll = GUILayout.BeginScrollView(_vassalScroll, GUILayout.Height(72f));
                    int showLim = Mathf.Min(directVassals.Count, 40);
                    for (int vi = 0; vi < showLim; vi++)
                    {
                        NativeRealm vr = directVassals[vi];
                        int subV = CK3NativeEngine.CountDirectVassals(vr.Id);
                        bool vd = CK3NativeEngine.ExpandedRealmIds.Contains(vr.Id) || CK3NativeEngine.ExpandedVassalIds.Contains(vr.Id);
                        GUILayout.BeginHorizontal();
                        if (GUILayout.Button(string.Format("{0} ({1}伯 · {2})", vr.DisplayName, vr.CountyCount, CK3InstitutionSystem.TierLabel(vr.Tier)),
                            _btnStyle, GUILayout.Height(20f)))
                        {
                            if (vr.CapitalProvId > 0)
                            {
                                CK3NativeEngine.SelectedProvId = vr.CapitalProvId;
                                Vector2 vp = data.GetProvinceWorldXY(vr.CapitalProvId);
                                if (World.world != null && World.world.move_camera != null)
                                    World.world.move_camera.focusOn(new Vector3(vp.x, vp.y, 0f));
                                CK3NativeEngine.NotifyHighlightChanged();
                            }
                        }
                        if ((subV > 0 || vr.CountyCount >= 2) &&
                            GUILayout.Button(vd ? "收" : (subV > 0 ? "展开" : "伯领"), vd ? _btnActStyle : _btnStyle, GUILayout.Width(38f), GUILayout.Height(20f)))
                            CK3NativeEngine.ToggleExpandRealm(vr.Id);
                        GUILayout.EndHorizontal();
                    }
                    GUILayout.EndScrollView();
                    GUILayout.EndVertical();
                }

                GUILayout.Space(5f);
                if (owner != null && owner.Id != CK3NativeEngine.PlayerRealmId)
                {
                    NativeRealm pr = CK3NativeEngine.GetRealm(CK3NativeEngine.PlayerRealmId);
                    NativeWar war = CK3NativeEngine.FindActiveWarBetween(CK3NativeEngine.PlayerRealmId, owner.Id);
                    if (war == null)
                    {
                        string djName;
                        if (pr != null && CK3NativeEngine.IsRightfulDeJureLiege(pr.Id, owner.Id, out djName))
                        {
                            GUILayout.Label("✦ 位于我方法理范围（" + djName + "）· 劝降 +45", _bodyStyle);
                        }
                        string vReason;
                        int vScore = pr != null ? CK3NativeEngine.EvaluateVassalization(pr.Id, owner.Id, out vReason) : -999;

                        GUILayout.BeginHorizontal();
                        if (GUILayout.Button("👑 扮演此领主", _btnActStyle, GUILayout.Height(23f)))
                            CK3NativeEngine.PlayAsRealm(owner.Id);
                        string vBtn = vScore > -900 ? string.Format("👑 劝降({0:+#;-#;0})", vScore) : "👑 劝降";
                        if (GUILayout.Button(vBtn, vScore >= 0 ? _btnActStyle : _btnStyle, GUILayout.Width(96f), GUILayout.Height(23f)))
                            CK3NativeEngine.OfferVassalization(CK3NativeEngine.PlayerRealmId, owner.Id);
                        if (GUILayout.Button("🤝 结盟", _btnStyle, GUILayout.Width(58f), GUILayout.Height(23f)))
                            CK3NativeEngine.FormAlliance(CK3NativeEngine.PlayerRealmId, owner.Id);
                        GUILayout.EndHorizontal();
                        GUILayout.Space(2f);
                        GUILayout.BeginHorizontal();
                        if (GUILayout.Button("⚔ 宣战: 夺此伯爵领", _btnDangerStyle, GUILayout.Height(23f)))
                            CK3NativeEngine.DeclareWar(CK3NativeEngine.PlayerRealmId, owner.Id, targetCountyId: cid, duchyConquest: false);
                        if (GUILayout.Button("⚔ 宣战: 夺法理公国", _btnDangerStyle, GUILayout.Height(23f)))
                            CK3NativeEngine.DeclareWar(CK3NativeEngine.PlayerRealmId, owner.Id, targetCountyId: cid, duchyConquest: true);
                        GUILayout.EndHorizontal();
                    }
                    else
                    {
                        int myScore = war.AttackerRealmId == CK3NativeEngine.PlayerRealmId ? war.WarScore : -war.WarScore;
                        GUILayout.BeginHorizontal();
                        if (cs.OccupiedByRealmId != CK3NativeEngine.PlayerRealmId)
                        {
                            if (GUILayout.Button("⚔ 派兵攻打", _btnDangerStyle, GUILayout.Height(23f)))
                                CK3NativeEngine.DispatchPlayerArmyToCounty(cid);
                        }
                        if (GUILayout.Button(myScore >= 100 ? "🏆 强制要求(100%)" : string.Format("📜 割地({0}%)", myScore),
                            myScore >= 50 ? _btnActStyle : _btnStyle, GUILayout.Height(23f)))
                        {
                            if (myScore >= 100) CK3NativeEngine.EnforcePeace(war, CK3NativeEngine.PlayerRealmId);
                            else CK3NativeEngine.NegotiatedPeace(war, CK3NativeEngine.PlayerRealmId);
                        }
                        if (pr != null && pr.Tier > owner.Tier && GUILayout.Button("👑 迫降(≥85%)", myScore >= 85 ? _btnActStyle : _btnStyle, GUILayout.Height(23f)))
                            CK3NativeEngine.SubjugateInWar(war, CK3NativeEngine.PlayerRealmId);
                        if (GUILayout.Button("🕊 白和", _btnStyle, GUILayout.Width(48f), GUILayout.Height(23f)))
                            CK3NativeEngine.WhitePeace(war);
                        GUILayout.EndHorizontal();
                    }
                }
                else
                {
                    if (GUILayout.Button("🏆 头衔管理 · 切换主头衔 / 创立新头衔", _btnActStyle, GUILayout.Height(24f)))
                        _titleModalOpen = !_titleModalOpen;
                }
            }

            GUILayout.EndArea();
        }

        private void DrawOutliner()
        {
            NativeRealm pr = CK3NativeEngine.GetRealm(CK3NativeEngine.PlayerRealmId);
            if (pr == null) return;

            float w = 264f;
            float h = 326f;
            _outlinerRect = new Rect(Screen.width - w - 12f, 52f, w, h);

            GUILayout.BeginArea(_outlinerRect, _panelStyle);
            GUILayout.Label("军政大纲 · 全图战报", _titleStyle);
            _outlinerScroll = GUILayout.BeginScrollView(_outlinerScroll, false, false);

            // Armies
            GUILayout.Label("己方王师（选中 → 右键行军/围城/收复）", _mutedStyle);
            int myArmies = 0;
            for (int i = 0; i < CK3NativeEngine.Armies.Count; i++)
            {
                NativeArmy a = CK3NativeEngine.Armies[i];
                if (a.OwnerRealmId != pr.Id || a.Troops <= 0) continue;
                myArmies++;
                bool sel = a.Id == CK3NativeEngine.SelectedArmyId;
                string st = a.IsRetreating ? "[撤退]" : (a.InBattle ? "[会战]" : (a.IsLiberating ? "[收复]" : (a.IsSieging ? "[围城]" : (a.PathIndex < a.Path.Count ? "[行军]" : "[待命]"))));
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(string.Format("{0}⚔ #{1} ({2}兵) {3}", sel ? "● " : "", a.Id, a.Troops, st),
                    sel ? _btnActStyle : _btnStyle, GUILayout.Height(22f)))
                {
                    CK3NativeEngine.SelectedArmyId = a.Id;
                    Vector2 wp = CK3NativeEngine.Data.GetProvinceWorldXY(a.CurrentProvId);
                    if (World.world != null && World.world.move_camera != null)
                        World.world.move_camera.focusOn(new Vector3(wp.x, wp.y, 0f));
                }
                if (!a.InBattle && GUILayout.Button("解散", _btnStyle, GUILayout.Width(38f), GUILayout.Height(22f)))
                {
                    CK3NativeEngine.DisbandArmy(a.Id);
                    GUILayout.EndHorizontal();
                    break;
                }
                GUILayout.EndHorizontal();
            }
            if (myArmies == 0) GUILayout.Label("  点击左下角「⚔ 集结王师」出兵", _mutedStyle);

            // Wars
            GUILayout.Space(6f);
            GUILayout.Label("进行中的战争（CK3 战分规则）", _mutedStyle);
            int myWars = 0;
            for (int i = 0; i < CK3NativeEngine.Wars.Count; i++)
            {
                NativeWar war = CK3NativeEngine.Wars[i];
                if (!war.Active) continue;
                if (war.AttackerRealmId != pr.Id && war.DefenderRealmId != pr.Id) continue;
                myWars++;
                bool isAtk = war.AttackerRealmId == pr.Id;
                int myScore = isAtk ? war.WarScore : -war.WarScore;
                int myBat = isAtk ? war.BattleScore : -war.BattleScore;
                int myOcc = isAtk ? war.OccupationScore : -war.OccupationScore;
                int myTick = isAtk ? war.TickingScore : -war.TickingScore;
                GUILayout.BeginVertical(_secStyle);
                GUILayout.Label("⚔ " + CK3NativeEngine.GetWarDisplayName(war), _bodyStyle);
                GUILayout.Label(string.Format("总战分 {0:+#;-#;0}% (战{1:+#;-#;0} 占{2:+#;-#;0} 标{3:+#;-#;0})", myScore, myBat, myOcc, myTick), _mutedStyle);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(myScore >= 100 ? "🏆 强制要求" : "强制(100%)", myScore >= 100 ? _btnActStyle : _btnStyle, GUILayout.Height(20f)))
                    CK3NativeEngine.EnforcePeace(war, pr.Id);
                if (GUILayout.Button("割地(≥50%)", myScore >= 50 ? _btnActStyle : _btnStyle, GUILayout.Height(20f)))
                    CK3NativeEngine.NegotiatedPeace(war, pr.Id);
                GUILayout.EndHorizontal();
                GUILayout.Space(2f);
                GUILayout.BeginHorizontal();
                int enemyId = isAtk ? war.DefenderRealmId : war.AttackerRealmId;
                NativeRealm enemyR = CK3NativeEngine.GetRealm(enemyId);
                if (enemyR != null && pr.Tier > enemyR.Tier && GUILayout.Button("👑 迫降(≥85%)", myScore >= 85 ? _btnActStyle : _btnStyle, GUILayout.Height(19f)))
                    CK3NativeEngine.SubjugateInWar(war, pr.Id);
                if (GUILayout.Button("🕊 白和", _btnStyle, GUILayout.Height(19f)))
                    CK3NativeEngine.WhitePeace(war);
                if (GUILayout.Button("🏳 投降", _btnDangerStyle, GUILayout.Width(50f), GUILayout.Height(19f)))
                    CK3NativeEngine.SurrenderWar(war, pr.Id);
                GUILayout.EndHorizontal();
                GUILayout.EndVertical();
            }
            if (myWars == 0) GUILayout.Label("  四海升平（点击邻国省份可宣战）", _mutedStyle);

            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawMapModeStrip()
        {
            float w = 524f;
            float h = 34f;
            _mapModeRect = new Rect(Screen.width - w - 12f, Screen.height - h - 12f, w, h);

            GUILayout.BeginArea(_mapModeRect, _panelStyle);
            GUILayout.BeginHorizontal();
            for (int i = 0; i < MapModeNamesZh.Length; i++)
            {
                NativeMapMode m = (NativeMapMode)i;
                if (GUILayout.Button(MapModeNamesZh[i], CK3NativeEngine.ActiveMapMode == m ? _btnActStyle : _btnStyle, GUILayout.Height(22f)))
                {
                    CK3NativeEngine.SetMapMode(m);
                }
            }
            GUILayout.EndHorizontal();
            GUILayout.EndArea();

            // Floating pill right above MapMode bar whenever any realm or De Jure hierarchy is expanded
            int expTotal = CK3NativeEngine.TotalHierarchyExpansions;
            if (expTotal > 0)
            {
                float bw = 278f;
                float bh = 26f;
                _expandBadgeRect = new Rect(Screen.width - bw - 12f, Screen.height - h - bh - 18f, bw, bh);
                if (GUI.Button(_expandBadgeRect, string.Format("📂 已展开 {0} 处层级 · Ctrl+右键收一级 / Esc 全收", expTotal), _btnActStyle))
                {
                    CK3NativeEngine.CollapseAllExpandedRealms();
                }
            }
        }

        private void DrawHoverTooltip()
        {
            int pid = CK3NativeEngine.HoveredProvId;
            if (pid <= 0 || pid >= CK3NativeEngine.Data.ProvCount || CheckPointerOverUI()) return;
            CK3NativeWorldData data = CK3NativeEngine.Data;
            int cid = data.CountyOfProv[pid];
            if (cid < 0 || cid >= data.Counties.Count) return;

            NativeCountyState cs = CK3NativeEngine.Counties[cid];
            NativeRealm owner = CK3NativeEngine.GetRealm(cs.OwnerRealmId);
            int visId = CK3NativeEngine.ResolveDisplayedRealmId(cs, CK3NativeEngine.ActiveMapMode);
            NativeRealm visRealm = CK3NativeEngine.GetRealm(visId) ?? owner;
            string line2 = (visRealm != null && owner != null && visRealm.Id != owner.Id)
                ? string.Format("{0}（{1} 封臣 · {2}）", visRealm.DisplayName, owner.DisplayName, CK3InstitutionSystem.TierLabel(visRealm.Tier))
                : (owner != null ? (owner.DisplayName + " · " + CK3InstitutionSystem.GovLabel(owner.Gov)) : "无主领地");
            int subCnt = visRealm != null ? CK3NativeEngine.CountDirectVassals(visRealm.Id) : 0;
            string line3 = subCnt > 0
                ? string.Format("直属封臣 {0} 个  |  Ctrl+左键展开 / Ctrl+右键收起", subCnt)
                : (owner != null ? "双击/Ctrl+左键展开或收起附庸层级" : "");
            string tip = string.IsNullOrEmpty(line3)
                ? string.Format("{0} (#{1})\n{2}", data.Counties[cid].DisplayName, pid, line2)
                : string.Format("{0} (#{1})\n{2}\n{3}", data.Counties[cid].DisplayName, pid, line2, line3);

            Vector2 mp = new Vector2(Input.mousePosition.x + 16f, Screen.height - Input.mousePosition.y + 16f);
            float th = string.IsNullOrEmpty(line3) ? 44f : 58f;
            Rect r = new Rect(Mathf.Min(mp.x, Screen.width - 236f), Mathf.Min(mp.y, Screen.height - th - 10f), 226f, th);
            GUI.Box(r, tip, _panelStyle);
        }

        private void DrawEventModal(NativeNarrativeEvent ev)
        {
            float w = 440f;
            float h = 210f + ev.Choices.Count * 32f;
            _modalRect = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.40f, w, h);
            GUILayout.BeginArea(_modalRect, _panelStyle);
            GUILayout.Label("✦ " + CK3InstitutionSystem.L(ev.TitleZh, ev.TitleEn), _titleStyle);
            GUILayout.Space(8f);
            GUILayout.BeginVertical(_secStyle);
            GUILayout.Label(CK3InstitutionSystem.L(ev.BodyZh, ev.BodyEn), _bodyStyle);
            GUILayout.EndVertical();
            GUILayout.Space(8f);
            for (int i = 0; i < ev.Choices.Count; i++)
            {
                if (GUILayout.Button(CK3InstitutionSystem.L(ev.Choices[i].LabelZh, ev.Choices[i].LabelEn), i == 0 ? _btnActStyle : _btnStyle, GUILayout.Height(28f)))
                {
                    CK3NativeEngine.ResolveEventChoice(i);
                    break;
                }
            }
            GUILayout.EndArea();
        }

        private void DrawSuccessionModal(LordSuccessionCard card)
        {
            float w = 410f;
            float h = 200f;
            _modalRect = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.40f, w, h);
            GUILayout.BeginArea(_modalRect, _panelStyle);
            GUILayout.Label("👑 先君驾崩 · 新君登基", _titleStyle);
            GUILayout.Space(8f);
            GUILayout.BeginVertical(_secStyle);
            GUILayout.Label(string.Format("{0} 已驾崩（在位 {1} 年）。\n你现化身继承人 {2}，继续执掌 {3}！",
                card.OldRulerName, card.ReignYears, card.NewRulerName, card.RealmTitle), _bodyStyle);
            GUILayout.EndVertical();
            GUILayout.Space(8f);
            if (GUILayout.Button("登基亲政", _btnActStyle, GUILayout.Height(28f))) CK3NativeEngine.DismissSuccessionCard();
            GUILayout.EndArea();
        }

        private void DrawNativeTitleModal()
        {
            NativeRealm pr = CK3NativeEngine.GetRealm(CK3NativeEngine.PlayerRealmId);
            if (pr == null || !pr.Alive) { _titleModalOpen = false; return; }

            float w = 410f;
            float h = 360f;
            _modalRect = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.42f, w, h);
            GUILayout.BeginArea(_modalRect, _panelStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label("👑 头衔管理 · " + pr.DisplayName + " [" + CK3InstitutionSystem.TierLabel(pr.Tier) + "]", _titleStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("×", _btnStyle, GUILayout.Width(24f), GUILayout.Height(20f))) { _titleModalOpen = false; GUILayout.EndArea(); return; }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            GUILayout.Label(string.Format("国库金币 {0:F0}  |  威望 {1:F0}  |  主头衔等级：{2}",
                pr.Gold, pr.Prestige, CK3InstitutionSystem.TierLabel(pr.Tier)), _mutedStyle);

            List<CK3NativeEngine.NativeTitleOption> opts = CK3NativeEngine.GetNativeTitleOptions(pr.Id);
            _titleModalScroll = GUILayout.BeginScrollView(_titleModalScroll, false, false);

            GUILayout.Label("持有头衔（可切换同级/更高级为主头衔）", _mutedStyle);
            for (int i = 0; i < opts.Count; i++)
            {
                var o = opts[i];
                if (o.CanCreate) continue;
                GUILayout.BeginHorizontal();
                GUILayout.Label((o.IsPrimary ? "★ " : "• ") + o.DisplayName + " [" + CK3InstitutionSystem.TierLabel(o.Tier) + "]", o.IsPrimary ? _titleStyle : _bodyStyle);
                GUILayout.FlexibleSpace();
                if (!o.IsPrimary && o.Tier >= pr.Tier)
                {
                    if (GUILayout.Button("设为主头衔", _btnActStyle, GUILayout.Width(76f), GUILayout.Height(21f)))
                        CK3NativeEngine.SwitchNativePrimaryTitle(pr.Id, o.Key);
                }
                else if (o.IsPrimary)
                {
                    GUILayout.Label("[主头衔]", _mutedStyle, GUILayout.Width(52f));
                }
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(6f);
            GUILayout.Label("可创立的新法理头衔（实控 ≥50% 伯爵领）", _mutedStyle);
            int creatables = 0;
            for (int i = 0; i < opts.Count; i++)
            {
                var o = opts[i];
                if (!o.CanCreate) continue;
                creatables++;
                GUILayout.BeginHorizontal();
                GUILayout.Label(string.Format("{0} [{1}] ({2}/{3}伯)", o.DisplayName, CK3InstitutionSystem.TierLabel(o.Tier), o.HeldCounties, o.TotalCounties), _bodyStyle);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(string.Format("创立({0}金)", o.GoldCost), pr.Gold >= o.GoldCost ? _btnActStyle : _btnStyle, GUILayout.Width(78f), GUILayout.Height(21f)))
                    CK3NativeEngine.CreateNativeTitle(pr.Id, o.Tier, o.Index);
                GUILayout.EndHorizontal();
            }
            if (creatables == 0) GUILayout.Label("  暂无满足 ≥50% 法理实控的新头衔可创立", _mutedStyle);

            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawDecBtn(int id, string lbl)
        {
            int cd = CK3NativeEngine.GetDecisionCooldown(id);
            GUI.enabled = cd <= 0;
            if (GUILayout.Button(cd > 0 ? (lbl + "(" + cd + "y)") : lbl, _btnStyle, GUILayout.Height(23f)))
                CK3NativeEngine.ExecuteDecision(id);
            GUI.enabled = true;
        }

        private static string Shorten(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Length <= maxLen ? s : s.Substring(0, maxLen);
        }

        private static bool IsTypingInUi()
        {
            UnityEngine.EventSystems.EventSystem es = UnityEngine.EventSystems.EventSystem.current;
            return es != null && es.currentSelectedGameObject != null &&
                   es.currentSelectedGameObject.GetComponent<UnityEngine.UI.InputField>() != null;
        }

        private void EnsureStyles()
        {
            if (_stylesReady) return;
            _stylesReady = true;
            Color gold = new Color(0.95f, 0.80f, 0.44f, 1f);
            Color ivory = new Color(0.96f, 0.92f, 0.82f, 1f);
            Color muted = new Color(0.76f, 0.70f, 0.58f, 1f);

            _bgTex = MakeBordered(new Color(0.10f, 0.07f, 0.05f, 0.94f), new Color(0.74f, 0.57f, 0.27f, 0.92f));
            _secTex = MakeBordered(new Color(0.15f, 0.11f, 0.08f, 0.88f), new Color(0.48f, 0.36f, 0.19f, 0.68f));
            _btnTex = MakeBordered(new Color(0.21f, 0.15f, 0.10f, 0.94f), new Color(0.58f, 0.44f, 0.23f, 0.82f));
            _btnHoverTex = MakeBordered(new Color(0.32f, 0.22f, 0.13f, 0.96f), new Color(0.88f, 0.72f, 0.36f, 0.96f));
            _btnActTex = MakeBordered(new Color(0.48f, 0.32f, 0.13f, 0.98f), new Color(0.98f, 0.82f, 0.40f, 1f));
            _btnDangerTex = MakeBordered(new Color(0.42f, 0.12f, 0.10f, 0.96f), new Color(0.92f, 0.40f, 0.30f, 0.96f));
            _badgeOwnTex = MakeBordered(new Color(0.18f, 0.13f, 0.07f, 0.92f), new Color(0.92f, 0.76f, 0.36f, 0.95f));
            _badgeSelTex = MakeBordered(new Color(0.48f, 0.34f, 0.11f, 0.98f), new Color(1.00f, 0.92f, 0.52f, 1.00f));
            _badgeEnemyTex = MakeBordered(new Color(0.32f, 0.09f, 0.08f, 0.92f), new Color(0.94f, 0.36f, 0.28f, 0.95f));
            _barBgTex = MakeSolid(new Color(0.08f, 0.06f, 0.05f, 0.95f));
            _barFillTex = MakeSolid(new Color(0.86f, 0.32f, 0.20f, 0.95f));

            _panelStyle = new GUIStyle(GUI.skin.box) { normal = { background = _bgTex, textColor = ivory }, fontSize = 11, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(8, 8, 6, 6) };
            _secStyle = new GUIStyle(GUI.skin.box) { normal = { background = _secTex }, padding = new RectOffset(6, 6, 4, 4) };
            _titleStyle = new GUIStyle(GUI.skin.label) { normal = { textColor = gold }, fontSize = 13, fontStyle = FontStyle.Bold };
            _bodyStyle = new GUIStyle(GUI.skin.label) { normal = { textColor = ivory }, fontSize = 12, wordWrap = true };
            _mutedStyle = new GUIStyle(GUI.skin.label) { normal = { textColor = muted }, fontSize = 11, wordWrap = true };
            _btnStyle = new GUIStyle(GUI.skin.button) { normal = { background = _btnTex, textColor = ivory }, hover = { background = _btnHoverTex, textColor = Color.white }, active = { background = _btnActTex, textColor = Color.white }, fontSize = 11 };
            _btnActStyle = new GUIStyle(_btnStyle) { normal = { background = _btnActTex, textColor = new Color(1f, 0.97f, 0.85f, 1f) }, hover = { background = _btnActTex }, fontStyle = FontStyle.Bold };
            _btnDangerStyle = new GUIStyle(_btnStyle) { normal = { background = _btnDangerTex, textColor = new Color(1f, 0.90f, 0.86f, 1f) }, hover = { background = _btnDangerTex }, fontStyle = FontStyle.Bold };
            _countySubLabelStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 11, fontStyle = FontStyle.Normal, normal = { textColor = Color.white } };
            _badgeOwnStyle = new GUIStyle(GUI.skin.button) { normal = { background = _badgeOwnTex, textColor = gold }, fontSize = 11, alignment = TextAnchor.MiddleCenter };
            _badgeSelStyle = new GUIStyle(GUI.skin.button) { normal = { background = _badgeSelTex, textColor = Color.white }, fontSize = 11, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            _badgeEnemyStyle = new GUIStyle(GUI.skin.button) { normal = { background = _badgeEnemyTex, textColor = new Color(1f, 0.85f, 0.8f, 1f) }, fontSize = 11, alignment = TextAnchor.MiddleCenter };
        }

        private static Texture2D MakeSolid(Color c)
        {
            Texture2D t = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            t.SetPixels(new Color[] { c, c, c, c }); t.Apply(); return t;
        }

        private static Texture2D MakeBordered(Color fill, Color border)
        {
            const int sz = 8;
            Texture2D t = new Texture2D(sz, sz, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            for (int y = 0; y < sz; y++) for (int x = 0; x < sz; x++)
                t.SetPixel(x, y, (x == 0 || y == 0 || x == sz - 1 || y == sz - 1) ? border : fill);
            t.Apply(); return t;
        }

        private static void DestroyTex(ref Texture2D t) { if (t != null) { Destroy(t); t = null; } }
    }
}
