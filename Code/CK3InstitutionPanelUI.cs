using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace CK3TabletopMod
{
    /// <summary>
    /// Tier 2 M2 (#89): Interactive Top-Left CK3 Crown/Frame/Gov HUD Badge + Collapsible Antique Dark-Gold Overview & God Intervention Panel [F6].
    /// - Zero-GC steady state when closed (cached GUIContent).
    /// - Click the top-left badge or press F6 to expand/collapse the full CK3 Realm & City Governance panel.
    /// - Supports God Interventions: Switch Government (+ Restore Auto-Evolution), Crown Authority 0..3, Succession Law,
    ///   City Province Specialization (Standard/Metropolitan/Civic/Military), Appoint New Governor (Admin/Celestial),
    ///   and Enfeoff Hereditary Vassal (Feudal/Clan).
    /// </summary>
    public class CK3InstitutionPanelUI : MonoBehaviour
    {
        public static CK3InstitutionPanelUI Instance { get; private set; }

        private const int PanelWindowId = 307924;
        private const int DeJureTitleWindowId = 307925;
        private bool _panelOpen;
        private Rect _panelRect = new Rect(14f, 174f, 344f, 470f);
        private Vector2 _scrollPos = Vector2.zero;

        // Dedicated CK3 De Jure Title Inspector Window (opened on clicking map in any De Jure mapmode!)
        private bool _titleWinOpen;
        private int _titleWinTier = -1;
        private int _titleWinIdx = -1;
        private Rect _titleWinRect = new Rect(14f, 118f, 378f, 520f);
        private Vector2 _titleWinScroll = Vector2.zero;
        private string _renameDraft = string.Empty;
        private int _renameDraftTier = -1;
        private int _renameDraftIdx = -1;

        // Cached HUD badge state (0 GC on unchanged frames!)
        private long _hudKey = -1;
        private int _hudVersion = -1;
        private string _hudLang = string.Empty;
        private readonly GUIContent _hudTitle = new GUIContent(string.Empty);
        private readonly GUIContent _hudBody = new GUIContent(string.Empty);
        private int _hudTier = -1;
        private int _hudGov = -1;
        private bool _hudVisible;
        private Rect _lastBadgeRect;
        private bool _badgeDrawnThisFrame;
        private Rect _lastLegendRect;
        private bool _legendDrawnThisFrame;

        // Cached Ethnicity / CultureSphere hover detail & bottom-left legend (zero per-frame GC!)
        private int _ecHoverZoneIdx = -1;
        private CustomMapMode _ecHoverMode = CustomMapMode.None;
        private int _ecHoverSubMode = -1;
        private int _ecHoverVer = -1;
        private readonly GUIContent _ecHoverTitle = new GUIContent(string.Empty);
        private readonly GUIContent _ecHoverBody = new GUIContent(string.Empty);
        private bool _ecHoverValid;

        private float _legendNextRefreshTime;
        private CustomMapMode _legendCachedMode = CustomMapMode.None;
        private int _legendCachedSubMode = -1;
        private int _legendCachedVer = -1;
        private List<EthnicityLegendEntry> _cachedEthLegend;
        private List<CultureSphereLegendEntry> _cachedCultLegend;
        private List<ScriptLegendEntry> _cachedScriptLegend;
        private Texture2D _whitePixelTex;

        // Track last inspected kingdom / city so F6 panel stays populated even when moving mouse
        private long _pinnedKingdomId = -1L;
        private long _pinnedCityId = -1L;

        private bool _stylesReady;
        private Texture2D _bgTex;
        private Texture2D _sectionTex;
        private Texture2D _btnNormalTex;
        private Texture2D _btnHoverTex;
        private Texture2D _btnActiveTex;
        private Texture2D _barBgTex;
        private Texture2D _barFillGoodTex;
        private Texture2D _barFillWarnTex;
        private Texture2D _barFillLowTex;

        private GUIStyle _windowStyle;
        private GUIStyle _sectionStyle;
        private GUIStyle _titleStyle;
        private GUIStyle _bodyStyle;
        private GUIStyle _mutedStyle;
        private GUIStyle _btnStyle;
        private GUIStyle _activeBtnStyle;

        public bool IsPanelOpen { get { return _panelOpen; } }
        public bool IsTitleWindowOpen { get { return _titleWinOpen; } }

        public static void OpenDeJureTitleWindow(int tier, int idx)
        {
            // Open WorldBox's genuine native ScrollWindow ("ck3_dejure_title") instead of IMGUI!
            CK3DeJureNativeWindow.Open(tier, idx);
        }

        public static void CloseDeJureTitleWindow()
        {
            CK3DeJureNativeWindow.Close();
        }

        public void OpenGovernanceForKingdom(Kingdom k)
        {
            if (k == null || !k.isAlive()) return;
            _pinnedKingdomId = k.id;
            if (k.capital != null) _pinnedCityId = k.capital.id;
            _panelOpen = false;
            CK3GovernanceNativeWindow.Open(k, k.capital);
        }

        public static bool IsPointerOverPanel()
        {
            if (CK3GodPowers.OverEditor()) return true;
            if (Instance == null) return false;
            return Instance.CheckPointerOver();
        }

        public static bool OverlapsPanelUI(Rect guiRect)
        {
            if (Instance == null) return false;
            if (Instance._lastBadgeRect.width > 1f && Instance._lastBadgeRect.Overlaps(guiRect)) return true;
            if (Instance._legendDrawnThisFrame && Instance._lastLegendRect.width > 1f && Instance._lastLegendRect.Overlaps(guiRect)) return true;
            if (Instance._panelOpen && Instance._panelRect.width > 1f && Instance._panelRect.Overlaps(guiRect)) return true;
            if (Instance._titleWinOpen && Instance._titleWinRect.width > 1f && Instance._titleWinRect.Overlaps(guiRect)) return true;
            return false;
        }

        private void Awake()
        {
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            DestroyTex(ref _bgTex);
            DestroyTex(ref _sectionTex);
            DestroyTex(ref _btnNormalTex);
            DestroyTex(ref _btnHoverTex);
            DestroyTex(ref _btnActiveTex);
            DestroyTex(ref _barBgTex);
            DestroyTex(ref _barFillGoodTex);
            DestroyTex(ref _barFillWarnTex);
            DestroyTex(ref _barFillLowTex);
            DestroyTex(ref _whitePixelTex);
        }

        private void Update()
        {
            if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || !CK3InstitutionSystem.Ready) return;
            if (SmoothLoader.isLoading() || World.world == null) return;

            // Keep pinned realm/city in sync with player's selection
            NanoObject sel = SelectedObjects.getSelectedNanoObject();
            if (sel != null && !sel.isRekt())
            {
                City sc = sel as City;
                if (sc != null && sc.isAlive())
                {
                    _pinnedCityId = sc.id;
                    if (sc.kingdom != null && sc.kingdom.isCiv()) _pinnedKingdomId = sc.kingdom.id;
                }
                else
                {
                    Kingdom sk = sel as Kingdom;
                    if (sk != null && sk.isAlive() && sk.isCiv())
                    {
                        _pinnedKingdomId = sk.id;
                        if (sk.capital != null) _pinnedCityId = sk.capital.id;
                    }
                }
            }

            if (Input.GetKeyDown(KeyCode.F6) && !IsTypingInUi())
            {
                _panelOpen = false;
                EnsureValidPinnedRealm();
                Kingdom pk = (_pinnedKingdomId > 0 && World.world.kingdoms != null) ? World.world.kingdoms.get(_pinnedKingdomId) : null;
                City pc = (_pinnedCityId > 0 && World.world.cities != null) ? World.world.cities.get(_pinnedCityId) : null;
                CK3GovernanceNativeWindow.Toggle(pk, pc);
            }
            if (_titleWinOpen && Input.GetKeyDown(KeyCode.Escape) && !IsTypingInUi())
            {
                _titleWinOpen = false;
            }
        }

        private void EnsureValidPinnedRealm()
        {
            if (World.world == null || World.world.kingdoms == null) return;
            Kingdom cur = _pinnedKingdomId > 0 ? World.world.kingdoms.get(_pinnedKingdomId) : null;
            if (cur != null && cur.isAlive() && cur.isCiv() && !cur.wild) return;

            // Pick the largest living civilized kingdom as default when opening F6 without a selection
            Kingdom best = null;
            int bestCities = -1;
            List<Kingdom> list = World.world.kingdoms.list;
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    Kingdom k = list[i];
                    if (k == null || !k.isAlive() || !k.isCiv() || k.wild) continue;
                    int cc = k.countCities();
                    if (cc > bestCities) { bestCities = cc; best = k; }
                }
            }
            if (best != null)
            {
                _pinnedKingdomId = best.id;
                _pinnedCityId = best.capital != null ? best.capital.id : (best.cities.Count > 0 ? best.cities[0].id : -1L);
            }
        }

        private bool CheckPointerOver()
        {
            if (!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || !CK3InstitutionSystem.Ready) return false;
            if (ScrollWindow.isWindowActive()) return false;

            Vector2 guiPos = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            if (_badgeDrawnThisFrame && _lastBadgeRect.Contains(guiPos)) return true;
            if (_legendDrawnThisFrame && _lastLegendRect.Contains(guiPos)) return true;
            if (_panelOpen && _panelRect.Contains(guiPos)) return true;
            if (_titleWinOpen && _titleWinRect.Contains(guiPos)) return true;
            return false;
        }

        private void OnGUI()
        {
            _badgeDrawnThisFrame = false;
            _legendDrawnThisFrame = false;
            if (CK3NativeEngine.IsActive || !TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || !CK3InstitutionSystem.Ready) return;
            if (SmoothLoader.isLoading() || World.world == null) return;
            if (ScrollWindow.isWindowActive() || CK3WanguoModalShell.IsOpen || CK3MapReplaySystem.IsReplaying) return;

            EnsureStyles();
            DrawBottomRightBadge();
            DrawEthCultureLegend();

            if (_panelOpen)
            {
                _panelRect.x = Mathf.Clamp(_panelRect.x, 4f, Mathf.Max(4f, Screen.width - _panelRect.width - 4f));
                _panelRect.y = Mathf.Clamp(_panelRect.y, 4f, Mathf.Max(4f, Screen.height - 80f));
                _panelRect.height = Mathf.Min(490f, Mathf.Max(260f, Screen.height - _panelRect.y - 44f));
                _panelRect = GUI.Window(PanelWindowId, _panelRect, DrawInstitutionWindow, GUIContent.none, _windowStyle);
            }

            if (_titleWinOpen)
            {
                DeJureTitle activeT = CK3InstitutionSystem.GetDeJureTitle(_titleWinTier, _titleWinIdx);
                if (activeT == null)
                {
                    _titleWinOpen = false;
                }
                else
                {
                    _titleWinRect.x = Mathf.Clamp(_titleWinRect.x, 4f, Mathf.Max(4f, Screen.width - _titleWinRect.width - 4f));
                    _titleWinRect.y = Mathf.Clamp(_titleWinRect.y, 4f, Mathf.Max(4f, Screen.height - 100f));
                    _titleWinRect.height = Mathf.Min(540f, Mathf.Max(300f, Screen.height - _titleWinRect.y - 46f));
                    _titleWinRect = GUI.Window(DeJureTitleWindowId, _titleWinRect, DrawDeJureTitleWindow, GUIContent.none, _windowStyle);
                }
            }
        }

        private void DrawBottomRightBadge()
        {
            CustomMapMode cm = CK3InstitutionSystem.ActiveCustomMode;

            // Dedicated 《萬國沙盤》 hover card for Ethnicity, CultureSphere & Script map modes
            if (cm == CustomMapMode.Ethnicity || cm == CustomMapMode.CultureSphere || cm == CustomMapMode.Script)
            {
                DrawEthCultureHoverBadge(cm);
                return;
            }

            long key = -1;
            if (cm != CustomMapMode.None && MapModeBridge.HoveredMetaId != 0)
            {
                key = (MapModeBridge.HoveredMetaId << 5) | ((long)MapModeBridge.HoveredMetaType & 31L);
            }
            else
            {
                NanoObject sel = SelectedObjects.getSelectedNanoObject();
                Kingdom k = sel as Kingdom;
                if (k == null)
                {
                    City c = sel as City;
                    if (c != null) k = c.kingdom;
                }
                if (k == null && _pinnedKingdomId > 0 && _panelOpen && World.world.kingdoms != null)
                {
                    k = World.world.kingdoms.get(_pinnedKingdomId);
                }
                if (k != null && !k.isRekt() && k.isAlive() && k.isCiv())
                {
                    key = (k.id << 5) | (long)CK3InstitutionSystem.KeyTypeGovernment;
                }
            }
            if (key < 0) return;

            string lang = CK3InstitutionSystem.UseHanzi ? "zh" : "en";
            if (key != _hudKey || _hudVersion != CK3InstitutionSystem.StateVersion || _hudLang != lang)
            {
                RefreshBadgeContent(key, lang);
            }
            if (!_hudVisible) return;

            const float panelW = 316.0f;
            const float panelH = 112.0f;
            float rx = Mathf.Max(14.0f, Screen.width - panelW - 14.0f);
            float safeBottom = Mathf.Min(VanillaTabToggleController.GetVanillaBottomBarTopGuiY(), Screen.height - 46.0f);
            float ry = Mathf.Max(60.0f, safeBottom - panelH - 12.0f);
            Rect rect = new Rect(rx, ry, panelW, panelH);
            _lastBadgeRect = rect;
            _badgeDrawnThisFrame = true;

            if (GUI.Button(rect, GUIContent.none, _sectionStyle))
            {
                int type = (int)(key & 31L);
                long id = key >> 5;
                if (type == CK3InstitutionSystem.KeyTypeCounty) CK3DeJureNativeWindow.Open(CK3InstitutionSystem.TierCounty, (int)id - 1);
                else if (type == CK3InstitutionSystem.KeyTypeMarquessate) CK3DeJureNativeWindow.Open(CK3InstitutionSystem.TierMarquessate, (int)id - 1);
                else if (type == CK3InstitutionSystem.KeyTypeDuchy) CK3DeJureNativeWindow.Open(CK3InstitutionSystem.TierDuchy, (int)id - 1);
                else if (type == CK3InstitutionSystem.KeyTypeKingdom) CK3DeJureNativeWindow.Open(CK3InstitutionSystem.TierKingdom, (int)id - 1);
                else if (type == CK3InstitutionSystem.KeyTypeEmpire) CK3DeJureNativeWindow.Open(CK3InstitutionSystem.TierEmpire, (int)id - 1);
                else if (type == CK3InstitutionSystem.KeyTypeHegemony) CK3DeJureNativeWindow.Open(CK3InstitutionSystem.TierHegemony, (int)id - 1);
                else
                {
                    if (type == CK3InstitutionSystem.KeyTypeGovernment) _pinnedKingdomId = id;
                    EnsureValidPinnedRealm();
                    Kingdom pk = (_pinnedKingdomId > 0 && World.world.kingdoms != null) ? World.world.kingdoms.get(_pinnedKingdomId) : null;
                    City pc = (_pinnedCityId > 0 && World.world.cities != null) ? World.world.cities.get(_pinnedCityId) : null;
                    CK3GovernanceNativeWindow.Open(pk, pc);
                }
            }

            float x = rect.x + 10.0f;
            float y = rect.y + 8.0f;
            Texture2D crown = TabletopAssets.CrownIcon(_hudTier);
            if (crown != null && _hudTier >= 0)
            {
                GUI.DrawTexture(new Rect(x, y, 30.0f, 30.0f), crown, ScaleMode.ScaleToFit, true);
                x += 35.0f;
            }
            GUI.Label(new Rect(x, y + 2.0f, panelW - (x - rect.x) - 48.0f, 24.0f), _hudTitle, _titleStyle);

            // Real CK3 realm shield frame + government icon on top-right of badge
            if (_hudGov >= 0)
            {
                Rect iconRect = new Rect(rect.xMax - 44.0f, y - 2.0f, 36.0f, 36.0f);
                Texture2D frame = TabletopAssets.GovFrame(_hudGov);
                if (frame != null) GUI.DrawTexture(iconRect, frame, ScaleMode.ScaleToFit, true);
                Texture2D govIcon = TabletopAssets.GovIcon(_hudGov);
                if (govIcon != null)
                {
                    GUI.DrawTexture(new Rect(iconRect.x + 5f, iconRect.y + 5f, 26f, 26f), govIcon, ScaleMode.ScaleToFit, true);
                }
            }

            GUI.Label(new Rect(rect.x + 10.0f, y + 34.0f, panelW - 20.0f, panelH - 40.0f), _hudBody, _bodyStyle);
        }

        private void DrawEthCultureHoverBadge(CustomMapMode cm)
        {
            if (World.world == null || World.world.zone_calculator == null) return;
            if (World.world.isOverUI() || MapModeBridge.IsPointerOverQuickBar()) return;

            WorldTile mt = World.world.getMouseTilePosCachedFrame() ?? World.world.getMouseTilePos();
            TileZone z = mt != null ? mt.zone : null;
            if (z == null) return;

            int zw = World.world.zone_calculator.zones_total_x;
            int flatIdx = z.y * Math.Max(1, zw) + z.x;
            int subMode = CK3InstitutionSystem.CultureSphereSubMode;
            int ver = CK3InstitutionSystem.StateVersion + CK3DynastySystem.StateVersion + CK3WanguoMetaSystem.StateVersion;

            if (flatIdx != _ecHoverZoneIdx || cm != _ecHoverMode || subMode != _ecHoverSubMode || ver != _ecHoverVer)
            {
                _ecHoverZoneIdx = flatIdx;
                _ecHoverMode = cm;
                _ecHoverSubMode = subMode;
                _ecHoverVer = ver;
                string title, subtitle, l1, l2, l3;
                if (CK3InstitutionSystem.TryGetCustomZoneHoverDetail(z, cm, out title, out subtitle, out l1, out l2, out l3))
                {
                    _ecHoverTitle.text = string.IsNullOrEmpty(subtitle) ? title : (title + " · " + subtitle);
                    StringBuilder sb = new StringBuilder(160);
                    if (!string.IsNullOrEmpty(l1)) sb.Append(l1);
                    if (!string.IsNullOrEmpty(l2)) { if (sb.Length > 0) sb.Append('\n'); sb.Append(l2); }
                    if (!string.IsNullOrEmpty(l3)) { if (sb.Length > 0) sb.Append('\n'); sb.Append(l3); }
                    _ecHoverBody.text = sb.ToString();
                    _ecHoverValid = true;
                }
                else
                {
                    _ecHoverValid = false;
                }
            }
            if (!_ecHoverValid) return;

            const float panelW = 328.0f;
            const float panelH = 112.0f;
            float rx = Mathf.Max(14.0f, Screen.width - panelW - 14.0f);
            float safeBottom = Mathf.Min(VanillaTabToggleController.GetVanillaBottomBarTopGuiY(), Screen.height - 46.0f);
            float ry = Mathf.Max(60.0f, safeBottom - panelH - 12.0f);
            Rect rect = new Rect(rx, ry, panelW, panelH);
            _lastBadgeRect = rect;
            _badgeDrawnThisFrame = true;

            GUI.Box(rect, GUIContent.none, _sectionStyle);
            GUI.Label(new Rect(rect.x + 10.0f, rect.y + 8.0f, panelW - 20.0f, 24.0f), _ecHoverTitle, _titleStyle);
            GUI.Label(new Rect(rect.x + 10.0f, rect.y + 34.0f, panelW - 20.0f, panelH - 40.0f), _ecHoverBody, _bodyStyle);
        }

        private void DrawEthCultureLegend()
        {
            CustomMapMode cm = CK3InstitutionSystem.ActiveCustomMode;
            if (cm != CustomMapMode.Ethnicity && cm != CustomMapMode.CultureSphere && cm != CustomMapMode.Script) return;

            int subMode = CK3InstitutionSystem.CultureSphereSubMode;
            int ver = CK3InstitutionSystem.StateVersion + CK3DynastySystem.StateVersion + CK3WanguoMetaSystem.StateVersion;
            float now = Time.unscaledTime;

            if (now >= _legendNextRefreshTime || cm != _legendCachedMode || subMode != _legendCachedSubMode || ver != _legendCachedVer)
            {
                _legendNextRefreshTime = now + 1.0f;
                _legendCachedMode = cm;
                _legendCachedSubMode = subMode;
                _legendCachedVer = ver;
                if (cm == CustomMapMode.Ethnicity)
                    _cachedEthLegend = CK3DynastySystem.GetTopWorldEthnicities(6);
                else if (cm == CustomMapMode.Script)
                    _cachedScriptLegend = CK3WanguoMetaSystem.GetWorldScriptLegend(8);
                else
                    _cachedCultLegend = CK3DynastySystem.GetWorldCultureSpheres(subMode == 1, 8);
            }

            if (_whitePixelTex == null)
            {
                _whitePixelTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                _whitePixelTex.hideFlags = HideFlags.HideAndDontSave;
                _whitePixelTex.SetPixel(0, 0, Color.white);
                _whitePixelTex.Apply();
            }

            int rowCount = cm == CustomMapMode.Ethnicity
                ? (_cachedEthLegend != null ? _cachedEthLegend.Count : 0)
                : (cm == CustomMapMode.Script
                    ? (_cachedScriptLegend != null ? _cachedScriptLegend.Count : 0)
                    : (_cachedCultLegend != null ? _cachedCultLegend.Count : 0));

            const float legW = 256.0f;
            float headerH = 26.0f;
            float rowH = 20.0f;
            float footerH = cm == CustomMapMode.CultureSphere ? 34.0f : 24.0f;
            float legH = headerH + Math.Max(1, rowCount) * rowH + footerH + 14.0f;

            float safeBottom = Mathf.Min(VanillaTabToggleController.GetVanillaBottomBarTopGuiY(), Screen.height - 46.0f);
            float lordOffset = CK3LordPlaySystem.IsActive ? 128.0f : 0.0f;
            float lx = 14.0f;
            float ly = Mathf.Max(60.0f, safeBottom - legH - 12.0f - lordOffset);
            Rect legRect = new Rect(lx, ly, legW, legH);
            _lastLegendRect = legRect;
            _legendDrawnThisFrame = true;

            GUI.Box(legRect, GUIContent.none, _sectionStyle);

            float y = legRect.y + 7.0f;
            string hdr = cm == CustomMapMode.Ethnicity
                ? "◆ 世界民族图例（人口占比）"
                : (cm == CustomMapMode.Script
                    ? "◆ 世界文字圈图例（人口占比）"
                    : (subMode == 1 ? "◆ 文化图层 · 地域具体文化" : "◆ 文化图层 · 文明文化圈"));
            GUI.Label(new Rect(legRect.x + 10.0f, y, legW - 20.0f, 22.0f), hdr, _titleStyle);
            y += headerH;

            Color savedCol = GUI.color;
            if (cm == CustomMapMode.Ethnicity)
            {
                if (_cachedEthLegend == null || _cachedEthLegend.Count == 0)
                {
                    GUI.Label(new Rect(legRect.x + 10.0f, y, legW - 20.0f, rowH), "暂无可统计民族数据", _mutedStyle);
                    y += rowH;
                }
                else
                {
                    for (int i = 0; i < _cachedEthLegend.Count; i++)
                    {
                        EthnicityLegendEntry e = _cachedEthLegend[i];
                        if (e == null) continue;
                        GUI.color = (Color)e.Color;
                        GUI.DrawTexture(new Rect(legRect.x + 10.0f, y + 4.0f, 12.0f, 12.0f), _whitePixelTex);
                        GUI.color = savedCol;
                        GUI.Label(new Rect(legRect.x + 28.0f, y, 122.0f, rowH), e.Name ?? "-", _bodyStyle);
                        GUI.Label(new Rect(legRect.x + 152.0f, y, legW - 162.0f, rowH),
                            string.Format("{0:0.0}% ({1})", e.WorldShare * 100f, e.Pop), _mutedStyle);
                        y += rowH;
                    }
                }
                GUI.Label(new Rect(legRect.x + 10.0f, y + 4.0f, legW - 20.0f, 20.0f), "浓色=纯居地 · 浅色=混居边疆", _mutedStyle);
            }
            else if (cm == CustomMapMode.Script)
            {
                if (_cachedScriptLegend == null || _cachedScriptLegend.Count == 0)
                {
                    GUI.Label(new Rect(legRect.x + 10.0f, y, legW - 20.0f, rowH), "暂无可统计文字圈数据", _mutedStyle);
                    y += rowH;
                }
                else
                {
                    for (int i = 0; i < _cachedScriptLegend.Count; i++)
                    {
                        ScriptLegendEntry e = _cachedScriptLegend[i];
                        if (e == null) continue;
                        GUI.color = (Color)e.Color;
                        GUI.DrawTexture(new Rect(legRect.x + 10.0f, y + 4.0f, 12.0f, 12.0f), _whitePixelTex);
                        GUI.color = savedCol;
                        GUI.Label(new Rect(legRect.x + 28.0f, y, 122.0f, rowH), e.ScriptName ?? "-", _bodyStyle);
                        GUI.Label(new Rect(legRect.x + 152.0f, y, legW - 162.0f, rowH),
                            string.Format("{0} · {1:0.0}%", e.ScriptTypeZh ?? "文字", e.WorldShare * 100f), _mutedStyle);
                        y += rowH;
                    }
                }
                GUI.Label(new Rect(legRect.x + 10.0f, y + 4.0f, legW - 20.0f, 20.0f), "同文全通100% · 母子文字70%", _mutedStyle);
            }
            else
            {
                if (_cachedCultLegend == null || _cachedCultLegend.Count == 0)
                {
                    GUI.Label(new Rect(legRect.x + 10.0f, y, legW - 20.0f, rowH), "暂无可统计文化圈数据", _mutedStyle);
                    y += rowH;
                }
                else
                {
                    for (int i = 0; i < _cachedCultLegend.Count; i++)
                    {
                        CultureSphereLegendEntry e = _cachedCultLegend[i];
                        if (e == null) continue;
                        GUI.color = (Color)e.Color;
                        GUI.DrawTexture(new Rect(legRect.x + 10.0f, y + 4.0f, 12.0f, 12.0f), _whitePixelTex);
                        GUI.color = savedCol;
                        GUI.Label(new Rect(legRect.x + 28.0f, y, 126.0f, rowH), e.Name ?? "-", _bodyStyle);
                        GUI.Label(new Rect(legRect.x + 156.0f, y, legW - 166.0f, rowH),
                            string.Format("{0:0.0}% · {1}城", e.WorldShare * 100f, e.Cities), _mutedStyle);
                        y += rowH;
                    }
                }
                string swLbl = subMode == 1 ? "⇄ 切换：地域文化 → 文明文化圈" : "⇄ 切换：文明文化圈 → 地域文化";
                if (GUI.Button(new Rect(legRect.x + 10.0f, y + 6.0f, legW - 20.0f, 24.0f), swLbl, _activeBtnStyle))
                {
                    CK3InstitutionSystem.ToggleCultureSphereSubMode();
                    _legendNextRefreshTime = 0f;
                }
            }
            GUI.color = savedCol;
        }

        private void RefreshBadgeContent(long key, string lang)
        {
            _hudKey = key;
            _hudVersion = CK3InstitutionSystem.StateVersion;
            _hudLang = lang;
            _hudTier = -1;
            _hudGov = -1;
            _hudVisible = false;

            int type = (int)(key & 31L);
            long id = key >> 5;
            StringBuilder sb = new StringBuilder(192);

            if (type == CK3InstitutionSystem.KeyTypeCounty || type == CK3InstitutionSystem.KeyTypeMarquessate
                || type == CK3InstitutionSystem.KeyTypeDuchy
                || type == CK3InstitutionSystem.KeyTypeKingdom || type == CK3InstitutionSystem.KeyTypeEmpire
                || type == CK3InstitutionSystem.KeyTypeHegemony)
            {
                DeJureTitle t = null;
                int tier = CK3InstitutionSystem.TierDuchy;
                if (type == CK3InstitutionSystem.KeyTypeCounty) { t = CK3InstitutionSystem.GetDeJureCounty((int)id - 1); tier = CK3InstitutionSystem.TierCounty; }
                else if (type == CK3InstitutionSystem.KeyTypeMarquessate) { t = CK3InstitutionSystem.GetDeJureMarquessate((int)id - 1); tier = CK3InstitutionSystem.TierMarquessate; }
                else if (type == CK3InstitutionSystem.KeyTypeDuchy) { t = CK3InstitutionSystem.GetDuchy((int)id - 1); tier = CK3InstitutionSystem.TierDuchy; }
                else if (type == CK3InstitutionSystem.KeyTypeKingdom) { t = CK3InstitutionSystem.GetDeJureKingdom((int)id - 1); tier = CK3InstitutionSystem.TierKingdom; }
                else if (type == CK3InstitutionSystem.KeyTypeEmpire) { t = CK3InstitutionSystem.GetDeJureEmpire((int)id - 1); tier = CK3InstitutionSystem.TierEmpire; }
                else if (type == CK3InstitutionSystem.KeyTypeHegemony) { t = CK3InstitutionSystem.GetDeJureHegemony((int)id - 1); tier = CK3InstitutionSystem.TierHegemony; }
                if (t == null) return;

                _hudTier = tier;
                _hudTitle.text = t.Named ? t.Display : CK3InstitutionSystem.WildernessLabel();
                sb.Append(CK3InstitutionSystem.L("法理", "De jure")).Append(": ").Append(CK3InstitutionSystem.TierLabel(tier));
                if (type == CK3InstitutionSystem.KeyTypeCounty)
                {
                    DeJureTitle dm = CK3InstitutionSystem.GetDeJureMarquessate(t.Parent);
                    if (dm != null) sb.Append('\n').Append(CK3InstitutionSystem.L("所属侯国", "Marquessate")).Append(": ").Append(dm.Named ? dm.Display : CK3InstitutionSystem.WildernessLabel());
                    DeJureTitle dd = dm != null ? CK3InstitutionSystem.GetDuchy(dm.Parent) : null;
                    if (dd != null) sb.Append('\n').Append(CK3InstitutionSystem.L("所属公国", "Duchy")).Append(": ").Append(dd.Named ? dd.Display : CK3InstitutionSystem.WildernessLabel());
                    DeJureTitle dk = dd != null ? CK3InstitutionSystem.GetDeJureKingdom(dd.Parent) : null;
                    if (dk != null) sb.Append('\n').Append(CK3InstitutionSystem.L("所属王国", "Kingdom")).Append(": ").Append(dk.Named ? dk.Display : CK3InstitutionSystem.WildernessLabel());
                }
                else if (type == CK3InstitutionSystem.KeyTypeMarquessate)
                {
                    sb.Append(t.IsEmergentReady
                        ? string.Format(" · 已正式确立 ({0}/{1}县)", t.BuiltChildCount, t.TotalChildCount)
                        : string.Format(" · 筹建 {0}/{1} 县", t.BuiltChildCount, t.TotalChildCount));
                    DeJureTitle dd = CK3InstitutionSystem.GetDuchy(t.Parent);
                    if (dd != null) sb.Append('\n').Append(CK3InstitutionSystem.L("所属公国", "Duchy")).Append(": ").Append(dd.Named ? dd.Display : CK3InstitutionSystem.WildernessLabel());
                    DeJureTitle dk = dd != null ? CK3InstitutionSystem.GetDeJureKingdom(dd.Parent) : null;
                    if (dk != null) sb.Append('\n').Append(CK3InstitutionSystem.L("所属王国", "Kingdom")).Append(": ").Append(dk.Named ? dk.Display : CK3InstitutionSystem.WildernessLabel());
                    DeJureTitle de = dk != null ? CK3InstitutionSystem.GetDeJureEmpire(dk.Parent) : null;
                    if (de != null) sb.Append('\n').Append(CK3InstitutionSystem.L("所属帝国", "Empire")).Append(": ").Append(de.Named ? de.Display : CK3InstitutionSystem.WildernessLabel());
                }
                else if (type == CK3InstitutionSystem.KeyTypeDuchy)
                {
                    DeJureTitle dk = CK3InstitutionSystem.GetDeJureKingdom(t.Parent);
                    if (dk != null) sb.Append('\n').Append(CK3InstitutionSystem.L("所属王国", "Kingdom")).Append(": ").Append(dk.Named ? dk.Display : CK3InstitutionSystem.WildernessLabel());
                    DeJureTitle de = dk != null ? CK3InstitutionSystem.GetDeJureEmpire(dk.Parent) : null;
                    if (de != null) sb.Append('\n').Append(CK3InstitutionSystem.L("所属帝国", "Empire")).Append(": ").Append(de.Named ? de.Display : CK3InstitutionSystem.WildernessLabel());
                    DeJureTitle dh = de != null ? CK3InstitutionSystem.GetDeJureHegemony(de.Parent) : null;
                    if (dh != null) sb.Append('\n').Append(CK3InstitutionSystem.L("所属霸权", "Hegemony")).Append(": ").Append(dh.Named ? dh.Display : CK3InstitutionSystem.WildernessLabel());
                    if (t.HolderId != 0L)
                    {
                        Kingdom holder = World.world.kingdoms.get(t.HolderId);
                        if (holder != null) sb.Append('\n').Append(CK3InstitutionSystem.L("现任统治", "Held by")).Append(": ").Append(holder.name).Append(" (").Append(t.HoldYears).Append(CK3InstitutionSystem.L("年", "y")).Append(')');
                    }
                }
                else if (type == CK3InstitutionSystem.KeyTypeKingdom)
                {
                    DeJureTitle de = CK3InstitutionSystem.GetDeJureEmpire(t.Parent);
                    if (de != null) sb.Append('\n').Append(CK3InstitutionSystem.L("所属帝国", "Empire")).Append(": ").Append(de.Named ? de.Display : CK3InstitutionSystem.WildernessLabel());
                    DeJureTitle dh = de != null ? CK3InstitutionSystem.GetDeJureHegemony(de.Parent) : null;
                    if (dh != null) sb.Append('\n').Append(CK3InstitutionSystem.L("所属霸权", "Hegemony")).Append(": ").Append(dh.Named ? dh.Display : CK3InstitutionSystem.WildernessLabel());
                }
                else if (type == CK3InstitutionSystem.KeyTypeEmpire)
                {
                    DeJureTitle dh = CK3InstitutionSystem.GetDeJureHegemony(t.Parent);
                    if (dh != null) sb.Append('\n').Append(CK3InstitutionSystem.L("所属霸权", "Hegemony")).Append(": ").Append(dh.Named ? dh.Display : CK3InstitutionSystem.WildernessLabel());
                }
                else if (type == CK3InstitutionSystem.KeyTypeHegemony)
                {
                    sb.Append('\n').Append(CK3InstitutionSystem.L("最高法理位阶 · 持有 ≥50% 可称霸主并劝降帝国", "Apex De Jure Tier · Hold >=50% to claim Hegemon & vassalize Empires"));
                }
                _hudBody.text = sb.ToString();
                _hudVisible = true;
                return;
            }

            if (type == CK3InstitutionSystem.KeyTypeVassalProvince)
            {
                City vc = World.world.cities != null ? World.world.cities.get(id) : null;
                if (vc == null || !vc.isAlive() || vc.kingdom == null) return;
                Kingdom vk = vc.kingdom;
                KingdomInstitution vInfo = CK3InstitutionSystem.GetInfo(vk);
                _hudTier = vInfo != null ? vInfo.Tier : CK3InstitutionSystem.TierCounty;
                _hudGov = vInfo != null ? vInfo.Gov : -1;
                _hudTitle.text = vc.name + " · " + vk.name;
                Kingdom heg = CK3TributarySystem.GetHegemon(vk);
                if (heg != null)
                {
                    sb.Append(CK3InstitutionSystem.L("朝贡藩属", "Tributary")).Append(" → ").Append(heg.name);
                }
                else
                {
                    sb.Append(CK3InstitutionSystem.FiefLabel(CK3InstitutionSystem.GetCityFiefMode(vc)))
                      .Append(" · ").Append(CK3InstitutionSystem.ProvLabel(CK3InstitutionSystem.GetCityProvType(vc)));
                }
                sb.Append('\n').Append(CK3InstitutionSystem.L("人口", "Pop")).Append(' ').Append(vc.getPopulationPeople());
                sb.Append('\n').Append(CK3InstitutionSystem.L("[点击或按 F6 展开体制与上帝干预]", "[Click or press F6 for Governance]"));
                _hudBody.text = sb.ToString();
                _hudVisible = true;
                return;
            }

            if (type != CK3InstitutionSystem.KeyTypeGovernment) return;
            Kingdom kingdom = World.world.kingdoms.get(id);
            if (kingdom == null) return;
            KingdomInstitution info = CK3InstitutionSystem.GetInfo(kingdom);
            if (info == null || info.Tier < 0) return;

            _hudTier = info.Tier;
            _hudGov = info.Gov;
            _hudTitle.text = CK3InstitutionSystem.ComposeTitle(kingdom.name, info.Tier);
            sb.Append(CK3InstitutionSystem.GovLabel(info.Gov))
              .Append(" · ").Append(CK3InstitutionSystem.L("王权", "Auth")).Append(' ').Append(info.CrownAuth)
              .Append(" · ").Append(CK3InstitutionSystem.L("天命", "Mandate")).Append(' ').Append(info.Mandate);
            sb.Append('\n').Append(CK3InstitutionSystem.L("继承", "Law")).Append(": ").Append(CK3InstitutionSystem.SuccLabel(info.SuccLaw))
              .Append(" · ").Append(CK3InstitutionSystem.L("城", "Cities")).Append(' ').Append(info.Cities);
            DeJureTitle core = CK3InstitutionSystem.GetDeJureKingdom(info.CoreKingdom);
            if (core != null && core.Named) sb.Append('\n').Append(CK3InstitutionSystem.L("法理核心", "Core")).Append(": ").Append(core.Display);
            sb.Append('\n').Append(CK3InstitutionSystem.L("[点击或按 F6 展开体制与上帝干预]", "[Click or press F6 for Governance]"));
            _hudBody.text = sb.ToString();
            _hudVisible = true;
        }

        private void DrawInstitutionWindow(int id)
        {
            EnsureValidPinnedRealm();
            Kingdom k = (_pinnedKingdomId > 0 && World.world.kingdoms != null) ? World.world.kingdoms.get(_pinnedKingdomId) : null;
            KingdomInstitution info = k != null ? CK3InstitutionSystem.GetInfo(k) : null;

            GUILayout.BeginHorizontal();
            GUILayout.Label(CK3InstitutionSystem.L("CK3 体制总览 · 上帝干预 [F6]", "CK3 Governance & God Panel [F6]"), _titleStyle);
            GUILayout.FlexibleSpace();
            if (k != null && k.isAlive() && k.isCiv() &&
                GUILayout.Button(CK3InstitutionSystem.L("👑 扮演此领主 [F5]", "👑 Play Lord [F5]"), _activeBtnStyle, GUILayout.Height(20f)))
            {
                CK3LordPlaySystem.AssumeControlOfKingdom(k);
                _panelOpen = false;
            }
            if (GUILayout.Button("×", _btnStyle, GUILayout.Width(24f), GUILayout.Height(20f)))
            {
                _panelOpen = false;
            }
            GUILayout.EndHorizontal();

            if (k == null || !k.isAlive() || info == null || info.Tier < 0)
            {
                GUILayout.Space(12f);
                GUILayout.Label(CK3InstitutionSystem.L("请先在地图上点击任意王国或城市以查看体制。", "Click any realm or city on the map to inspect governance."), _bodyStyle);
                GUI.DragWindow(new Rect(0, 0, 10000, 26));
                return;
            }

            _scrollPos = GUILayout.BeginScrollView(_scrollPos, false, false);

            // 1. Realm Header with Crown + Frame + Gov Icon + Mandate bar
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.BeginHorizontal();
            Texture2D crown = TabletopAssets.CrownIcon(info.Tier);
            if (crown != null) GUILayout.Label(crown, GUILayout.Width(32f), GUILayout.Height(32f));
            GUILayout.BeginVertical();
            GUILayout.Label(CK3InstitutionSystem.ComposeTitle(k.name, info.Tier), _titleStyle);
            string rulerStr = k.hasKing()
                ? (CK3InstitutionSystem.L("君主: ", "Ruler: ") + k.king.getName() +
                   (k.king.hasClan() && k.king.clan != null ? (" · " + CK3InstitutionSystem.L("王族: ", "House: ") + k.king.clan.name) : string.Empty))
                : CK3InstitutionSystem.L("摄政空位", "Interregnum");
            GUILayout.Label(string.Format("{0} · {1} · {2} · {3}",
                CK3InstitutionSystem.TierLabel(info.Tier),
                CK3InstitutionSystem.GovLabel(info.Gov),
                info.GovManual ? CK3InstitutionSystem.L("[手动锁定]", "[Manual]") : CK3InstitutionSystem.L("[自动演化]", "[Auto]"),
                rulerStr), _mutedStyle);
            GUILayout.EndVertical();
            Texture2D govIcon = TabletopAssets.GovIcon(info.Gov);
            if (govIcon != null) GUILayout.Label(govIcon, GUILayout.Width(32f), GUILayout.Height(32f));
            GUILayout.EndHorizontal();

            // Mandate / Legitimacy bar + De Jure Titles Held
            GUILayout.Space(4f);
            GUILayout.Label(string.Format("{0}: {1}/100  |  {2}: {3}/{4}  {5}: {6}  {7}: {8}",
                CK3InstitutionSystem.L("天命/合法性", "Mandate"), info.Mandate,
                CK3InstitutionSystem.L("直辖", "Domain"), info.DomainCount, CK3InstitutionSystem.GetDomainLimit(info),
                CK3InstitutionSystem.L("采邑", "Fiefs"), info.VassalCount,
                CK3InstitutionSystem.L("行省", "Provinces"), info.ProvinceCount), _bodyStyle);

            DeJureTitle coreHeg = CK3InstitutionSystem.GetDeJureHegemony(info.CoreHegemony);
            GUILayout.Label(string.Format("{0}: {1}公 {2}王 {3}帝 {4}霸{5}",
                CK3InstitutionSystem.L("法理实控", "De Jure Held"),
                info.HeldDuchies, info.HeldKingdoms, info.HeldEmpires, info.HeldHegemonies,
                (coreHeg != null && coreHeg.Named) ? ("  |  " + CK3InstitutionSystem.L("核心霸权: ", "Hegemony: ") + coreHeg.Display) : string.Empty), _mutedStyle);

            Rect barRect = GUILayoutUtility.GetRect(10f, 10f, GUILayout.ExpandWidth(true));
            GUI.DrawTexture(barRect, _barBgTex);
            float frac = Mathf.Clamp01(info.Mandate / 100.0f);
            Texture2D fillTex = info.Mandate >= 60 ? _barFillGoodTex : (info.Mandate >= 30 ? _barFillWarnTex : _barFillLowTex);
            GUI.DrawTexture(new Rect(barRect.x + 1f, barRect.y + 1f, (barRect.width - 2f) * frac, barRect.height - 2f), fillTex);
            GUILayout.EndVertical();

            GUILayout.Space(5f);

            // 2. God Intervention: Government Switcher + Restore Auto
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label(CK3InstitutionSystem.L("政体切换 (上帝干预)", "Government (God Override)"), _mutedStyle);
            GUILayout.FlexibleSpace();
            if (info.GovManual && GUILayout.Button(CK3InstitutionSystem.L("恢复自动演化", "Auto Evolve"), _btnStyle, GUILayout.Height(20f)))
            {
                CK3InstitutionSystem.GodRestoreAutoGov(k);
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            DrawGovBtn(k, info, CK3InstitutionSystem.GovTribal);
            DrawGovBtn(k, info, CK3InstitutionSystem.GovNomad);
            DrawGovBtn(k, info, CK3InstitutionSystem.GovFeudal);
            DrawGovBtn(k, info, CK3InstitutionSystem.GovClan);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            DrawGovBtn(k, info, CK3InstitutionSystem.GovRepublic);
            DrawGovBtn(k, info, CK3InstitutionSystem.GovAdministrative);
            DrawGovBtn(k, info, CK3InstitutionSystem.GovCelestial);
            GUILayout.EndHorizontal();

            // Crown Authority 0..3
            GUILayout.Space(5f);
            GUILayout.BeginHorizontal();
            GUILayout.Label(CK3InstitutionSystem.L("王权 / 集权度", "Crown Authority"), _mutedStyle, GUILayout.Width(104f));
            for (int a = 0; a <= 3; a++)
            {
                if (GUILayout.Button("Lv." + a, info.CrownAuth == a ? _activeBtnStyle : _btnStyle, GUILayout.Height(22f)))
                {
                    CK3InstitutionSystem.GodSetCrownAuthority(k, a);
                }
            }
            GUILayout.EndHorizontal();

            // Succession Law cycle
            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            GUILayout.Label(CK3InstitutionSystem.L("继承法", "Succession") + ": " + CK3InstitutionSystem.SuccLabel(info.SuccLaw), _bodyStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(CK3InstitutionSystem.L("切换继承法 ▸", "Next Law ▸"), _btnStyle, GUILayout.Height(22f), GUILayout.Width(96f)))
            {
                CK3InstitutionSystem.GodSetSuccessionLaw(k, (info.SuccLaw + 1) % CK3InstitutionSystem.SuccLawCount);
            }
            GUILayout.EndHorizontal();

            // Architectural Style switcher (Plan C 8 civilization building styles)
            GUILayout.Space(4f);
            int curArch = CK3InstitutionSystem.GetKingdomArchStyle(k);
            GUILayout.BeginHorizontal();
            GUILayout.Label(CK3InstitutionSystem.L("3D 建筑风格", "Arch Style") + ": " + CK3InstitutionSystem.ArchLabel(curArch), _bodyStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(CK3InstitutionSystem.L("切换风格 ▸", "Next Style ▸"), _btnStyle, GUILayout.Height(22f), GUILayout.Width(96f)))
            {
                CK3InstitutionSystem.GodSetArchStyle(k, (curArch + 1) % CK3InstitutionSystem.ArchStyleCount);
            }
            GUILayout.EndHorizontal();

            // De Jure Vassalage & Suzerainty Controls (Title Tier Supremacy + Rightful Liege Bonus!)
            GUILayout.Space(4f);
            Kingdom hegemon = CK3TributarySystem.GetHegemon(k);
            List<Kingdom> swornVassals = CK3TributarySystem.GetVassals(k);
            GUILayout.BeginHorizontal();
            if (hegemon != null)
            {
                string djTitle;
                bool isDj = CK3InstitutionSystem.IsRightfulDeJureLiege(hegemon, k, out djTitle);
                GUILayout.Label(CK3InstitutionSystem.L("宗主国: ", "Suzerain: ") + hegemon.name + (isDj ? " [法理]" : " [朝贡]"), _bodyStyle);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(CK3InstitutionSystem.L("解除臣属", "Release"), _btnStyle, GUILayout.Height(22f), GUILayout.Width(84f)))
                {
                    CK3TributarySystem.GodReleaseTributary(k);
                }
            }
            else
            {
                GUILayout.Label(string.Format("{0}: {1}", CK3InstitutionSystem.L("旗下封臣/藩属", "Sworn Vassals"), swornVassals.Count), _bodyStyle);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(CK3InstitutionSystem.L("👑 劝降邻国", "Offer Vassalage"), _btnStyle, GUILayout.Height(22f), GUILayout.Width(96f)))
                {
                    Kingdom candidate = FindBestTributaryTarget(k);
                    string msg;
                    if (candidate != null)
                    {
                        CK3TributarySystem.TryDiplomaticVassalize(k, candidate, out msg);
                        if (TabletopControlUI.Instance != null) TabletopControlUI.Instance.ShowToast(msg);
                    }
                    else if (TabletopControlUI.Instance != null)
                    {
                        TabletopControlUI.Instance.ShowToast(CK3InstitutionSystem.L("暂无低于本国头衔等级的独立邻国可劝降（请先晋升更高等级头衔！）", "No lower-tier independent realm available!"));
                    }
                }
            }
            GUILayout.EndHorizontal();

            // Display sworn vassals & De Jure map recalc utility
            if (swornVassals.Count > 0)
            {
                string vNames = "";
                for (int vi = 0; vi < swornVassals.Count && vi < 4; vi++)
                {
                    if (vi > 0) vNames += "、";
                    vNames += swornVassals[vi].name;
                }
                if (swornVassals.Count > 4) vNames += " 等" + swornVassals.Count + "国";
                GUILayout.Label(CK3InstitutionSystem.L("  已称臣封臣: ", "  Vassals: ") + vNames, _mutedStyle);
            }
            GUILayout.Space(3f);
            if (GUILayout.Button(CK3InstitutionSystem.L("🔄 重算地图五级法理 (伯/公/王/帝/霸)", "🔄 Recalculate De Jure Map (5 Tiers)"), _btnStyle, GUILayout.Height(22f)))
            {
                CK3InstitutionSystem.RegenerateDeJureNow();
                if (TabletopControlUI.Instance != null)
                    TabletopControlUI.Instance.ShowToast(CK3InstitutionSystem.L("已按当前疆界与地理山海重算五级法理（伯/公/王/帝/霸）！", "Recalculated 5-tier De Jure hierarchy!"));
            }
            GUILayout.EndVertical();

            GUILayout.Space(5f);

            // 3. Selected City Province Specialization & Governor/Vassal Action
            City city = ResolveSelectedCityForRealm(k);
            if (city != null && city.isAlive())
            {
                int provType = CK3InstitutionSystem.GetCityProvType(city);
                int fiefMode = CK3InstitutionSystem.GetCityFiefMode(city);
                GUILayout.BeginVertical(_sectionStyle);
                GUILayout.BeginHorizontal();
                Texture2D adminIcon = TabletopAssets.AdminIcon(provType);
                if (adminIcon != null) GUILayout.Label(adminIcon, GUILayout.Width(22f), GUILayout.Height(22f));
                GUILayout.Label(string.Format("{0}: {1} ({2})",
                    CK3InstitutionSystem.L("城邑治理", "City"), city.name, CK3InstitutionSystem.FiefLabel(fiefMode)), _titleStyle);
                GUILayout.EndHorizontal();

                GUILayout.BeginHorizontal();
                for (int pt = 0; pt < CK3InstitutionSystem.ProvTypeCount; pt++)
                {
                    if (GUILayout.Button(CK3InstitutionSystem.ProvLabel(pt), provType == pt ? _activeBtnStyle : _btnStyle, GUILayout.Height(22f)))
                    {
                        CK3InstitutionSystem.GodSetCityProvType(city, pt);
                    }
                }
                GUILayout.EndHorizontal();

                GUILayout.Space(4f);
                GUILayout.BeginHorizontal();
                if (CK3InstitutionSystem.IsBureaucraticGov(info.Gov))
                {
                    if (GUILayout.Button(CK3InstitutionSystem.L("罢免 / 重派总督 (非世袭)", "Dismiss & Appoint Governor"), _btnStyle, GUILayout.Height(24f)))
                    {
                        bool ok = CK3InstitutionSystem.GodAppointNewGovernor(city);
                        if (TabletopControlUI.Instance != null)
                        {
                            TabletopControlUI.Instance.ShowToast(ok
                                ? CK3InstitutionSystem.L("已为 " + city.name + " 委派新任非世袭总督", "Appointed new governor for " + city.name)
                                : CK3InstitutionSystem.L("暂无合适官员可委派", "No eligible official found"));
                        }
                    }
                }
                else if (CK3InstitutionSystem.IsFeudalLikeGov(info.Gov) && !city.isCapitalCity())
                {
                    if (GUILayout.Button(CK3InstitutionSystem.L("册封世袭封臣家族", "Enfeoff Hereditary Vassal"), _btnStyle, GUILayout.Height(24f)))
                    {
                        bool ok = CK3InstitutionSystem.GodEnfeoffHereditaryVassal(city);
                        if (TabletopControlUI.Instance != null && ok)
                        {
                            TabletopControlUI.Instance.ShowToast(CK3InstitutionSystem.L("已将 " + city.name + " 册封为世袭采邑", "Enfeoffed " + city.name));
                        }
                    }
                }
                GUILayout.EndHorizontal();
                GUILayout.EndVertical();
            }

            GUILayout.EndScrollView();
            GUI.DragWindow(new Rect(0, 0, 10000, 26));
        }

        private void DrawDeJureTitleWindow(int id)
        {
            DeJureTitle t = CK3InstitutionSystem.GetDeJureTitle(_titleWinTier, _titleWinIdx);
            if (t == null) { _titleWinOpen = false; return; }

            if (_renameDraftTier != _titleWinTier || _renameDraftIdx != _titleWinIdx)
            {
                _renameDraft = t.Named ? t.Name : string.Empty;
                _renameDraftTier = _titleWinTier;
                _renameDraftIdx = _titleWinIdx;
            }

            // Title bar
            GUILayout.BeginHorizontal();
            Texture2D crown = TabletopAssets.CrownIcon(_titleWinTier);
            if (crown != null) GUILayout.Label(crown, GUILayout.Width(26f), GUILayout.Height(26f));
            string fullTitle = t.Named && !string.IsNullOrEmpty(t.Display) ? t.Display : CK3InstitutionSystem.WildernessLabel();
            GUILayout.BeginVertical();
            GUILayout.Label(fullTitle, _titleStyle);
            GUILayout.Label(string.Format("{0} · {1} {2}",
                CK3InstitutionSystem.L("法理头衔", "De Jure Title") + " [" + CK3InstitutionSystem.TierLabel(_titleWinTier) + "]",
                t.ZoneCount, CK3InstitutionSystem.L("疆域格", "zones")), _mutedStyle);
            GUILayout.EndVertical();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("×", _btnStyle, GUILayout.Width(24f), GUILayout.Height(22f)))
            {
                _titleWinOpen = false;
                return;
            }
            GUILayout.EndHorizontal();

            _titleWinScroll = GUILayout.BeginScrollView(_titleWinScroll, false, false);

            // 1. Custom Title Name + Focus Camera
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.BeginHorizontal();
            GUILayout.Label(CK3InstitutionSystem.L("头衔名:", "Name:"), _mutedStyle, GUILayout.Width(48f));
            _renameDraft = GUILayout.TextField(_renameDraft ?? string.Empty, 28, GUILayout.Height(21f));
            if (GUILayout.Button(CK3InstitutionSystem.L("改名", "Rename"), _btnStyle, GUILayout.Width(46f), GUILayout.Height(21f)))
            {
                if (CK3InstitutionSystem.RenameDeJureTitle(_titleWinTier, _titleWinIdx, _renameDraft) && TabletopControlUI.Instance != null)
                {
                    TabletopControlUI.Instance.ShowToast(CK3InstitutionSystem.L("已更名为：" + t.Display, "Renamed to: " + t.Display));
                }
            }
            if (GUILayout.Button(CK3InstitutionSystem.L("定位", "Focus"), _btnStyle, GUILayout.Width(42f), GUILayout.Height(21f)))
            {
                if (World.world != null && World.world.move_camera != null)
                {
                    World.world.move_camera.focusOn(CK3InstitutionSystem.GetTitleWorldCenter(_titleWinTier, _titleWinIdx));
                }
            }
            GUILayout.EndHorizontal();

            // Clickable Parent De Jure Lineage
            int pTier = _titleWinTier + 1;
            int pIdx = t.Parent;
            if (pTier <= CK3InstitutionSystem.TierHegemony && pIdx >= 0)
            {
                GUILayout.Space(4f);
                GUILayout.BeginHorizontal();
                GUILayout.Label(CK3InstitutionSystem.L("上级法理:", "Liege Title:"), _mutedStyle, GUILayout.Width(60f));
                int curPT = pTier;
                int curPI = pIdx;
                int shown = 0;
                while (curPT <= CK3InstitutionSystem.TierHegemony && curPI >= 0 && shown < 2)
                {
                    DeJureTitle pt = CK3InstitutionSystem.GetDeJureTitle(curPT, curPI);
                    if (pt == null) break;
                    string pLabel = "⬆ " + (pt.Named && !string.IsNullOrEmpty(pt.Display) ? pt.Display : CK3InstitutionSystem.TierLabel(curPT));
                    int jumpTier = curPT;
                    int jumpIdx = curPI;
                    if (GUILayout.Button(pLabel, _btnStyle, GUILayout.Height(21f)))
                    {
                        OpenDeJureTitleWindow(jumpTier, jumpIdx);
                        break;
                    }
                    curPI = pt.Parent;
                    curPT++;
                    shown++;
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.EndVertical();

            GUILayout.Space(5f);

            // 2. Current Holder Card (拥有者 + 控制度)
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label(CK3InstitutionSystem.L("👑 现任拥有者", "👑 Current Holder"), _titleStyle);
            Kingdom holderK = (t.HolderId != 0L && World.world != null && World.world.kingdoms != null)
                ? World.world.kingdoms.get(t.HolderId) : null;
            bool aliveHolder = holderK != null && holderK.isAlive();
            if (aliveHolder)
            {
                KingdomInstitution hInfo = CK3InstitutionSystem.GetInfo(holderK);
                string rulerName = (holderK.hasKing() && holderK.king != null && !holderK.king.isRekt())
                    ? holderK.king.getName()
                    : (!string.IsNullOrEmpty(t.HolderRulerName) ? t.HolderRulerName : CK3InstitutionSystem.L("摄政议会", "Regency"));
                GUILayout.Label(string.Format("{0}: {1}  ({2})",
                    CK3InstitutionSystem.L("持有国家", "Realm"), holderK.name,
                    hInfo != null ? CK3InstitutionSystem.TierLabel(hInfo.Tier) : string.Empty), _bodyStyle);
                GUILayout.Label(string.Format("{0}: {1}  |  {2}: {3}{4}",
                    CK3InstitutionSystem.L("现任君主", "Ruler"), rulerName,
                    CK3InstitutionSystem.L("执掌时长", "Held"), t.HoldYears, CK3InstitutionSystem.L("年", "y")), _mutedStyle);
                GUILayout.Label(string.Format("{0}: {1}%  ({2} {3})",
                    CK3InstitutionSystem.L("法理实控度", "De Jure Control"), t.ControlPercent,
                    CK3InstitutionSystem.L("自第", "Since Year"), t.HolderSinceYear), _mutedStyle);

                Rect barR = GUILayoutUtility.GetRect(10f, 8f, GUILayout.ExpandWidth(true));
                GUI.DrawTexture(barR, _barBgTex);
                GUI.DrawTexture(new Rect(barR.x + 1f, barR.y + 1f, (barR.width - 2f) * Mathf.Clamp01(t.ControlPercent / 100f), barR.height - 2f), _barFillGoodTex);

                GUILayout.Space(4f);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(CK3InstitutionSystem.L("🏛 打开该国体制面板 [F6]", "🏛 Governance [F6]"), _btnStyle, GUILayout.Height(22f)))
                {
                    _pinnedKingdomId = holderK.id;
                    if (holderK.capital != null) _pinnedCityId = holderK.capital.id;
                    _panelOpen = true;
                }
                if (holderK.capital != null && GUILayout.Button(CK3InstitutionSystem.L("定位首都", "Capital"), _btnStyle, GUILayout.Width(68f), GUILayout.Height(22f)))
                {
                    if (World.world != null && World.world.move_camera != null)
                        World.world.move_camera.focusOn(holderK.capital.city_center);
                }
                GUILayout.EndHorizontal();
            }
            else
            {
                GUILayout.Label(CK3InstitutionSystem.L("当前无人持有（头衔尚未创立或已空悬）", "Currently Unheld / Vacant"), _bodyStyle);
                if (!string.IsNullOrEmpty(t.TopControllerName) && t.ControlPercent > 0)
                {
                    int needPct = _titleWinTier <= CK3InstitutionSystem.TierDuchy ? 40 : 55;
                    GUILayout.Label(string.Format("{0}: {1} ({2}% / 需≥{3}%)",
                        CK3InstitutionSystem.L("最大实控国", "Leading Realm"), t.TopControllerName, t.ControlPercent, needPct), _mutedStyle);
                    Rect barR = GUILayoutUtility.GetRect(10f, 8f, GUILayout.ExpandWidth(true));
                    GUI.DrawTexture(barR, _barBgTex);
                    GUI.DrawTexture(new Rect(barR.x + 1f, barR.y + 1f, (barR.width - 2f) * Mathf.Clamp01(t.ControlPercent / 100f), barR.height - 2f), _barFillWarnTex);
                }
                else
                {
                    GUILayout.Label(CK3InstitutionSystem.L("尚无文明在此片法理疆域立国", "Unsettled wilderness"), _mutedStyle);
                }
            }
            GUILayout.EndVertical();

            GUILayout.Space(5f);

            // 3. Past / Former Holders History (曾经的拥有者 · 历代头衔史)
            GUILayout.BeginVertical(_sectionStyle);
            int histCnt = t.History != null ? t.History.Count : 0;
            GUILayout.Label(string.Format("{0} ({1})", CK3InstitutionSystem.L("📜 历任拥有者 · 头衔史", "📜 Title History (Past & Present)"), histCnt), _titleStyle);
            if (histCnt == 0)
            {
                GUILayout.Label(CK3InstitutionSystem.L("  尚无历代持有记录（文明定居并夺取此头衔后自动载入史册）", "  No recorded holders yet"), _mutedStyle);
            }
            else
            {
                // Reverse chronological (most recent at top; older former holders clearly labeled below!)
                for (int hi = histCnt - 1; hi >= 0; hi--)
                {
                    TitleHistoryEntry he = t.History[hi];
                    bool isCurrent = (hi == histCnt - 1 && he.RealmId != 0L && he.RealmId == t.HolderId);
                    string tag = isCurrent ? CK3InstitutionSystem.L("[现任]", "[Now]") : CK3InstitutionSystem.L("[曾任]", "[Past]");
                    string reason = CK3InstitutionSystem.UseHanzi ? he.ReasonZh : he.ReasonEn;
                    string rulerPart = !string.IsNullOrEmpty(he.RulerName) && he.RulerName != "-"
                        ? (" · " + he.RulerName) : string.Empty;
                    string rowText = string.Format("• 第{0}年 {1} {2}{3}  ({4})", he.Year, tag, he.RealmName, rulerPart, reason);
                    GUILayout.Label(rowText, isCurrent ? _bodyStyle : _mutedStyle);
                }
            }
            GUILayout.EndVertical();

            GUILayout.Space(5f);

            // 4. Clickable Sub-Titles (下属法理) OR Cities (for County)
            GUILayout.BeginVertical(_sectionStyle);
            if (_titleWinTier > CK3InstitutionSystem.TierCounty)
            {
                List<int> children = CK3InstitutionSystem.GetChildDeJureIndices(_titleWinTier, _titleWinIdx);
                int cTier = _titleWinTier - 1;
                GUILayout.Label(string.Format("{0} ({1})",
                    CK3InstitutionSystem.L("🗺 下属法理", "🗺 De Jure Sub-Titles") + " · " + CK3InstitutionSystem.TierLabel(cTier), children.Count), _titleStyle);
                for (int i = 0; i < children.Count; i++)
                {
                    int cIdx = children[i];
                    DeJureTitle ct = CK3InstitutionSystem.GetDeJureTitle(cTier, cIdx);
                    if (ct == null) continue;
                    string cTitle = ct.Named && !string.IsNullOrEmpty(ct.Display) ? ct.Display : (CK3InstitutionSystem.TierLabel(cTier) + " #" + (cIdx + 1));
                    string holderTag = !string.IsNullOrEmpty(ct.HolderName) ? ("  [" + ct.HolderName + "]") : "  [空悬]";
                    if (GUILayout.Button("▸ " + cTitle + holderTag, _btnStyle, GUILayout.Height(22f)))
                    {
                        OpenDeJureTitleWindow(cTier, cIdx);
                        break;
                    }
                }
            }
            else
            {
                List<City> cities = CK3InstitutionSystem.GetCitiesInDeJureTitle(_titleWinTier, _titleWinIdx);
                GUILayout.Label(string.Format("{0} ({1})", CK3InstitutionSystem.L("🏘 境内城邑", "🏘 Cities Inside County"), cities.Count), _titleStyle);
                if (cities.Count == 0)
                {
                    GUILayout.Label(CK3InstitutionSystem.L("  境内暂无城邑定居", "  No settled cities"), _mutedStyle);
                }
                else
                {
                    for (int i = 0; i < cities.Count; i++)
                    {
                        City c = cities[i];
                        string ownerNm = c.kingdom != null ? c.kingdom.name : "-";
                        if (GUILayout.Button(string.Format("• {0}  ({1} · 人口 {2})", c.name, ownerNm, c.getPopulationPeople()), _btnStyle, GUILayout.Height(22f)))
                        {
                            if (World.world != null && World.world.move_camera != null)
                                World.world.move_camera.focusOn(c.city_center);
                        }
                    }
                }
            }
            GUILayout.EndVertical();

            GUILayout.EndScrollView();
            GUI.DragWindow(new Rect(0, 0, 10000, 32));
        }

        private void DrawGovBtn(Kingdom k, KingdomInstitution info, int gov)
        {
            if (GUILayout.Button(CK3InstitutionSystem.GovLabel(gov), info.Gov == gov ? _activeBtnStyle : _btnStyle, GUILayout.Height(22f)))
            {
                CK3InstitutionSystem.GodSetGovernment(k, gov, true);
            }
        }

        private static Kingdom FindBestTributaryTarget(Kingdom hegemon)
        {
            if (hegemon == null || World.world == null || World.world.kingdoms == null || World.world.kingdoms.list == null) return null;
            KingdomInstitution hInfo = CK3InstitutionSystem.GetInfo(hegemon);
            int myTier = hInfo != null ? hInfo.Tier : 1;
            Kingdom best = null;
            int bestScore = int.MinValue;
            float bestDist = float.MaxValue;
            Vector2 myPos = hegemon.capital != null ? hegemon.capital.city_center : Vector2.zero;

            List<Kingdom> list = World.world.kingdoms.list;
            for (int i = 0; i < list.Count; i++)
            {
                Kingdom other = list[i];
                if (other == null || other == hegemon || !other.isAlive() || !other.isCiv() || other.wild) continue;
                if (CK3TributarySystem.GetHegemon(other) != null) continue;
                KingdomInstitution oInfo = CK3InstitutionSystem.GetInfo(other);
                int oTier = oInfo != null ? oInfo.Tier : 1;
                if (oTier >= myTier) continue;

                string reason;
                int score = CK3TributarySystem.EvaluateVassalizationOffer(hegemon, other, out reason);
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

        private City ResolveSelectedCityForRealm(Kingdom k)
        {
            if (k == null) return null;
            if (_pinnedCityId > 0 && World.world.cities != null)
            {
                City c = World.world.cities.get(_pinnedCityId);
                if (c != null && c.isAlive() && c.kingdom == k) return c;
            }
            if (k.capital != null && k.capital.isAlive()) return k.capital;
            return (k.cities != null && k.cities.Count > 0) ? k.cities[0] : null;
        }

        private void EnsureStyles()
        {
            if (_stylesReady) return;
            _stylesReady = true;

            _bgTex = MakeBorderedTex(new Color(0.10f, 0.075f, 0.055f, 0.94f), new Color(0.72f, 0.56f, 0.28f, 0.88f));
            _sectionTex = MakeBorderedTex(new Color(0.14f, 0.10f, 0.07f, 0.90f), new Color(0.55f, 0.42f, 0.22f, 0.72f));
            _btnNormalTex = MakeBorderedTex(new Color(0.20f, 0.14f, 0.09f, 0.92f), new Color(0.52f, 0.40f, 0.20f, 0.78f));
            _btnHoverTex = MakeBorderedTex(new Color(0.30f, 0.21f, 0.13f, 0.96f), new Color(0.86f, 0.70f, 0.36f, 0.95f));
            _btnActiveTex = MakeBorderedTex(new Color(0.48f, 0.32f, 0.14f, 0.98f), new Color(0.96f, 0.80f, 0.42f, 1.0f));
            _barBgTex = MakeSolidTex(new Color(0.08f, 0.06f, 0.04f, 0.95f));
            _barFillGoodTex = MakeSolidTex(new Color(0.28f, 0.68f, 0.38f, 1.0f));
            _barFillWarnTex = MakeSolidTex(new Color(0.84f, 0.64f, 0.22f, 1.0f));
            _barFillLowTex = MakeSolidTex(new Color(0.82f, 0.24f, 0.20f, 1.0f));

            _windowStyle = new GUIStyle(GUI.skin.window);
            _windowStyle.normal.background = _bgTex;
            _windowStyle.onNormal.background = _bgTex;
            _windowStyle.padding = new RectOffset(9, 9, 8, 9);
            _windowStyle.border = new RectOffset(2, 2, 2, 2);

            _sectionStyle = new GUIStyle(GUI.skin.box);
            _sectionStyle.normal.background = _sectionTex;
            _sectionStyle.hover.background = _sectionTex;
            _sectionStyle.padding = new RectOffset(7, 7, 6, 6);
            _sectionStyle.border = new RectOffset(1, 1, 1, 1);

            _titleStyle = new GUIStyle(GUI.skin.label);
            _titleStyle.fontSize = 13;
            _titleStyle.fontStyle = FontStyle.Bold;
            _titleStyle.normal.textColor = new Color(0.96f, 0.82f, 0.46f, 1.0f);
            _titleStyle.wordWrap = false;

            _bodyStyle = new GUIStyle(GUI.skin.label);
            _bodyStyle.fontSize = 11;
            _bodyStyle.normal.textColor = new Color(0.94f, 0.89f, 0.78f, 1.0f);
            _bodyStyle.wordWrap = true;

            _mutedStyle = new GUIStyle(GUI.skin.label);
            _mutedStyle.fontSize = 11;
            _mutedStyle.normal.textColor = new Color(0.76f, 0.69f, 0.56f, 1.0f);

            _btnStyle = new GUIStyle(GUI.skin.button);
            _btnStyle.normal.background = _btnNormalTex;
            _btnStyle.hover.background = _btnHoverTex;
            _btnStyle.active.background = _btnActiveTex;
            _btnStyle.normal.textColor = new Color(0.95f, 0.90f, 0.78f, 1.0f);
            _btnStyle.hover.textColor = Color.white;
            _btnStyle.fontSize = 11;
            _btnStyle.padding = new RectOffset(3, 3, 2, 2);

            _activeBtnStyle = new GUIStyle(_btnStyle);
            _activeBtnStyle.normal.background = _btnActiveTex;
            _activeBtnStyle.hover.background = _btnActiveTex;
            _activeBtnStyle.normal.textColor = new Color(1.0f, 0.97f, 0.85f, 1.0f);
            _activeBtnStyle.fontStyle = FontStyle.Bold;
        }

        private static Texture2D MakeSolidTex(Color c)
        {
            Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.SetPixels(new Color[] { c, c, c, c });
            tex.Apply();
            return tex;
        }

        private static Texture2D MakeBorderedTex(Color fill, Color border)
        {
            const int size = 8;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool b = (x == 0 || y == 0 || x == size - 1 || y == size - 1);
                    tex.SetPixel(x, y, b ? border : fill);
                }
            }
            tex.Apply();
            return tex;
        }

        private static void DestroyTex(ref Texture2D tex)
        {
            if (tex != null) { Destroy(tex); tex = null; }
        }

        private static bool IsTypingInUi()
        {
            UnityEngine.EventSystems.EventSystem es = UnityEngine.EventSystems.EventSystem.current;
            if (es == null || es.currentSelectedGameObject == null) return false;
            return es.currentSelectedGameObject.GetComponent<UnityEngine.UI.InputField>() != null;
        }
    }
}
