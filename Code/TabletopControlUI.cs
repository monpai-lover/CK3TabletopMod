using System;
using UnityEngine;

namespace CK3TabletopMod
{
    /// <summary>
    /// Compact, antique-styled collapsible IMGUI control panel and hotkey hub
    /// for CK3 3D Antique Tabletop mod.
    /// Hotkeys:
    ///   F7  - Toggle 3D Antique Tabletop / Vanilla 2D
    ///   F8  - Toggle Control Panel
    ///   F9  - Switch Tabletop Theme (East Asian TGP / Medieval Western)
    ///   Alt+R - Reset camera pitch, yaw & FOV
    ///   Ctrl+Shift+F10 - Dump diagnostic snapshot to Unity log
    /// </summary>
    public class TabletopControlUI : MonoBehaviour
    {
        public static TabletopControlUI Instance { get; private set; }
        public static float SuppressVanillaHotkeysUntil;

        private const int WindowId = 307918;
        private Rect _windowRect = new Rect(0f, 44f, 326f, 520f);
        private bool _windowRectInitialized;
        private Vector2 _scrollPos = Vector2.zero;

        private bool _stylesInitialized;
        private Texture2D _bgTex;
        private Texture2D _headerTex;
        private Texture2D _btnNormalTex;
        private Texture2D _btnActiveTex;
        private Texture2D _btnHoverTex;
        private Texture2D _sectionTex;

        private GUIStyle _windowStyle;
        private GUIStyle _pillButtonStyle;
        private GUIStyle _sectionStyle;
        private GUIStyle _titleLabelStyle;
        private GUIStyle _labelStyle;
        private GUIStyle _smallMutedStyle;
        private GUIStyle _buttonStyle;
        private GUIStyle _activeButtonStyle;

        private float _toastTimer;
        private string _toastText = string.Empty;
        private bool _ck3WorldEpicSize = true; // true = 1536x768 Epic, false = 1280x640 Smooth
        private readonly GUIContent _toastContent = new GUIContent(string.Empty);
        private static readonly GUIContent PillTgpContent = new GUIContent("古风桌面·东亚 [F8]");
        private static readonly GUIContent PillWestContent = new GUIContent("古风桌面·西式 [F8]");
        private static readonly GUIContent Pill2DContent = new GUIContent("原版2D模式 [F8]");

        // Phase 6: Zero-GC 180-frame performance telemetry ring buffer (excludes first 3s after world load)
        private const int PerfWindowSize = 180;
        private static readonly float[] PerfFrameMsRing = new float[PerfWindowSize];
        private static readonly float[] PerfSortScratch = new float[PerfWindowSize];
        private static int _perfRingIndex;
        private static int _perfRingCount;
        private static float _perfWarmupUntil;

        public static void NotifyWorldLoaded()
        {
            _perfRingIndex = 0;
            _perfRingCount = 0;
            _perfWarmupUntil = Time.unscaledTime + 3.0f;
        }

        private static void RecordFrameTimeSample(float unscaledDt)
        {
            if (Time.unscaledTime < _perfWarmupUntil) return;
            float ms = unscaledDt * 1000.0f;
            if (ms <= 0.01f || ms > 2000.0f) return;
            PerfFrameMsRing[_perfRingIndex] = ms;
            _perfRingIndex = (_perfRingIndex + 1) % PerfWindowSize;
            if (_perfRingCount < PerfWindowSize) _perfRingCount++;
        }

        private static void ComputePerfMetrics(out float fps, out float avgMs, out float p99Ms, out float maxSpikeMs)
        {
            if (_perfRingCount <= 0)
            {
                fps = 0f; avgMs = 0f; p99Ms = 0f; maxSpikeMs = 0f;
                return;
            }
            int n = _perfRingCount;
            float sum = 0f;
            float maxV = 0f;
            for (int i = 0; i < n; i++)
            {
                float v = PerfFrameMsRing[i];
                PerfSortScratch[i] = v;
                sum += v;
                if (v > maxV) maxV = v;
            }
            Array.Sort(PerfSortScratch, 0, n);
            avgMs = sum / n;
            fps = avgMs > 0.01f ? (1000.0f / avgMs) : 0f;
            int p99Idx = Mathf.Clamp(Mathf.FloorToInt((n - 1) * 0.99f), 0, n - 1);
            p99Ms = PerfSortScratch[p99Idx];
            maxSpikeMs = maxV;
        }

        public static bool IsPointerOverControlUI()
        {
            if (Instance == null) return false;
            return Instance.CheckPointerOverUI();
        }

        public static bool OverlapsControlUI(Rect guiRect)
        {
            if (Instance == null) return false;
            if (TabletopConfig.ShowCornerToggleButton && Instance.GetPillRect().Overlaps(guiRect)) return true;
            if (TabletopConfig.ShowControlWindow && Instance._windowRect.width > 1f && Instance._windowRect.Overlaps(guiRect)) return true;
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
            DestroyTex(ref _headerTex);
            DestroyTex(ref _btnNormalTex);
            DestroyTex(ref _btnActiveTex);
            DestroyTex(ref _btnHoverTex);
            DestroyTex(ref _sectionTex);
        }

        private void Update()
        {
            RecordFrameTimeSample(Time.unscaledDeltaTime);

            if (_toastTimer > 0.0f)
            {
                _toastTimer -= Time.unscaledDeltaTime;
            }

            // Do not hijack hotkeys if user is typing in an InputField
            if (IsTypingInUi()) return;

            if (Input.GetKeyDown(KeyCode.F7))
            {
                TabletopConfig.Enabled = !TabletopConfig.Enabled;
                ShowToast(TabletopConfig.Enabled ? "CK3 3D 古风桌面: 已开启" : "CK3 3D 古风桌面: 已切回原版 2D");
            }
            else if (Input.GetKeyDown(KeyCode.F8))
            {
                TabletopConfig.ShowControlWindow = !TabletopConfig.ShowControlWindow;
            }
            else if (Input.GetKeyDown(KeyCode.F9))
            {
                TabletopTheme next = TabletopConfig.Theme == TabletopTheme.EastAsianTGP
                    ? TabletopTheme.WesternMedieval
                    : TabletopTheme.EastAsianTGP;
                TabletopConfig.Theme = next;
                ShowToast(next == TabletopTheme.EastAsianTGP
                    ? "已切换主题: 东亚古风桌面 (TGP)"
                    : "已切换主题: 西式中世纪桌面 (Western)");
            }
            else if ((Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)) && Input.GetKeyDown(KeyCode.R))
            {
                SuppressVanillaHotkeysUntil = Time.unscaledTime + 0.25f;
                TabletopConfig.ResetView();
                ShowToast("已重置 3D 桌面视角");
            }
            else if ((Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) &&
                     (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) &&
                     Input.GetKeyDown(KeyCode.F10))
            {
                SuppressVanillaHotkeysUntil = Time.unscaledTime + 0.25f;
                DumpDiagnosticsToLog();
                ShowToast("已输出 3D 桌面诊断日志");
            }
            else if ((Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) &&
                     (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) &&
                     (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)))
            {
                if (Input.GetKeyDown(KeyCode.Alpha6))
                {
                    SuppressVanillaHotkeysUntil = Time.unscaledTime + 0.35f;
                    if (CK3WorldMapLoader.StartLoadCK3World(CK3WorldMapLoader.EpicWidth, CK3WorldMapLoader.EpicHeight, "1066"))
                    {
                        ShowToast("正在载入 CK3 1066 北宋与诺曼征服 (1536×768)");
                    }
                }
                else if (Input.GetKeyDown(KeyCode.Alpha8))
                {
                    SuppressVanillaHotkeysUntil = Time.unscaledTime + 0.35f;
                    if (CK3WorldMapLoader.StartLoadCK3World(CK3WorldMapLoader.EpicWidth, CK3WorldMapLoader.EpicHeight, "867"))
                    {
                        ShowToast("正在载入 CK3 867 晚唐与维京时代 (1536×768)");
                    }
                }
                else if (Input.GetKeyDown(KeyCode.Alpha0))
                {
                    SuppressVanillaHotkeysUntil = Time.unscaledTime + 0.35f;
                    if (CK3WorldMapLoader.StartLoadCK3World(CK3WorldMapLoader.EpicWidth, CK3WorldMapLoader.EpicHeight, "wilderness"))
                    {
                        ShowToast("正在生成 CK3 欧亚非荒野大地图 (1536×768)");
                    }
                }
            }
            else if ((Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) &&
                     !Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl) &&
                     !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt))
            {
                if (Input.GetKeyDown(KeyCode.F1))
                {
                    SuppressVanillaHotkeysUntil = Time.unscaledTime + 0.25f;
                    TabletopCameraController.ApplyPresetZoom(0.11f);
                    ShowToast("视角预设: 近景微距 (像素世界)");
                }
                else if (Input.GetKeyDown(KeyCode.F2))
                {
                    SuppressVanillaHotkeysUntil = Time.unscaledTime + 0.25f;
                    TabletopCameraController.ApplyPresetZoom(0.58f);
                    ShowToast("视角预设: 战略古图");
                }
                else if (Input.GetKeyDown(KeyCode.F3))
                {
                    SuppressVanillaHotkeysUntil = Time.unscaledTime + 0.25f;
                    TabletopCameraController.ApplyPresetZoom(1.38f);
                    ShowToast("视角预设: 3D 古风桌面全景");
                }
            }
            else if ((Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) &&
                     (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)))
            {
                if (Input.GetKeyDown(KeyCode.Alpha1))
                {
                    SuppressVanillaHotkeysUntil = Time.unscaledTime + 0.30f;
                    TabletopCameraController.ApplyPresetZoom(0.11f);
                    ShowToast("视角预设: 近景微距 (像素世界)");
                }
                else if (Input.GetKeyDown(KeyCode.Alpha2))
                {
                    SuppressVanillaHotkeysUntil = Time.unscaledTime + 0.30f;
                    TabletopCameraController.ApplyPresetZoom(0.58f);
                    ShowToast("视角预设: 战略古图");
                }
                else if (Input.GetKeyDown(KeyCode.Alpha3))
                {
                    SuppressVanillaHotkeysUntil = Time.unscaledTime + 0.30f;
                    TabletopCameraController.ApplyPresetZoom(1.38f);
                    ShowToast("视角预设: 3D 古风桌面全景");
                }
            }
        }

        public void ShowToast(string message, float duration = 2.2f)
        {
            _toastText = message ?? string.Empty;
            _toastContent.text = _toastText;
            _toastTimer = duration;
        }

        private Rect GetPillRect()
        {
            return new Rect(Screen.width - 154f, 10f, 144f, 26f);
        }

        private bool CheckPointerOverUI()
        {
            // Convert Unity Input.mousePosition (bottom-left origin) to IMGUI coordinates (top-left origin)
            Vector2 guiPos = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);

            if (TabletopConfig.ShowCornerToggleButton && GetPillRect().Contains(guiPos))
            {
                return true;
            }
            if (TabletopConfig.ShowControlWindow && _windowRect.Contains(guiPos))
            {
                return true;
            }
            return false;
        }

        private void OnGUI()
        {
            EnsureStyles();

            if (!_windowRectInitialized)
            {
                _windowRect = new Rect(Mathf.Max(12f, Screen.width - 340f), 44f, 326f, Mathf.Min(545f, Screen.height - 88f));
                _windowRectInitialized = true;
            }

            // Keep window within screen bounds on resolution change
            _windowRect.x = Mathf.Clamp(_windowRect.x, 4f, Mathf.Max(4f, Screen.width - _windowRect.width - 4f));
            _windowRect.y = Mathf.Clamp(_windowRect.y, 4f, Mathf.Max(4f, Screen.height - 60f));
            _windowRect.height = Mathf.Min(550f, Mathf.Max(260f, Screen.height - 80f));

            // Compact unobtrusive top-right toggle pill
            if (TabletopConfig.ShowCornerToggleButton && !CK3WanguoModalShell.IsOpen)
            {
                Rect pill = GetPillRect();
                GUIContent pillContent = TabletopConfig.Enabled
                    ? (TabletopConfig.Theme == TabletopTheme.EastAsianTGP ? PillTgpContent : PillWestContent)
                    : Pill2DContent;
                if (GUI.Button(pill, pillContent, _pillButtonStyle))
                {
                    TabletopConfig.ShowControlWindow = !TabletopConfig.ShowControlWindow;
                }
            }

            // Transient status toast (0 GC!)
            if (_toastTimer > 0.0f && !string.IsNullOrEmpty(_toastText))
            {
                float alpha = Mathf.Clamp01(_toastTimer * 1.5f);
                Color prev = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, alpha);
                Rect toastRect = new Rect((Screen.width - 300f) * 0.5f, 18f, 300f, 30f);
                GUI.Box(toastRect, _toastContent, _pillButtonStyle);
                GUI.color = prev;
            }

            if (!TabletopConfig.ShowControlWindow) return;

            _windowRect = GUI.Window(WindowId, _windowRect, DrawControlWindow, GUIContent.none, _windowStyle);
        }

        private void DrawControlWindow(int id)
        {
            // Custom title bar (draggable)
            GUILayout.BeginHorizontal();
            GUILayout.Label("CK3 3D 古风桌面控制", _titleLabelStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("×", _buttonStyle, GUILayout.Width(24f), GUILayout.Height(22f)))
            {
                TabletopConfig.ShowControlWindow = false;
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            _scrollPos = GUILayout.BeginScrollView(_scrollPos, false, false);

            // -2. National Historical Wiki shortcut
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("◆ 国家历史 Wiki 与万国编年史", _titleLabelStyle);
            GUILayout.Label("查看各国专属历史百科、高清国旗、疆域定位图、历代君主与国势曲线", _smallMutedStyle);
            GUILayout.Space(2f);
            GUI.enabled = !CK3NativeEngine.IsActive && !SmoothLoader.isLoading() && World.world != null && MapBox.width > 0;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("◆ 国家历史 Wiki", _activeButtonStyle, GUILayout.Height(26f)))
            {
                TabletopConfig.ShowControlWindow = false;
                Kingdom sel = SelectedMetas.selected_kingdom;
                if (sel != null && sel.isAlive() && sel.isCiv())
                    CK3WanguoModalShell.OpenNationWiki(sel.id);
                else
                    CK3WanguoModalShell.OpenWikiHome();
            }
            if (GUILayout.Button("▸ 历史疆域回放", _buttonStyle, GUILayout.Height(26f), GUILayout.Width(116f)))
            {
                TabletopConfig.ShowControlWindow = false;
                string rMsg;
                CK3MapReplaySystem.StartReplay(CK3MapReplaySystem.LayerPolitical, out rMsg);
                if (!string.IsNullOrEmpty(rMsg)) ShowToast(rMsg);
            }
            GUILayout.EndHorizontal();
            GUI.enabled = true;
            GUILayout.EndVertical();
            GUILayout.Space(6f);

            // -1. Tier 5 (#118): Pure Native 13,269-Province CK3 Engine (100% Decoupled from WorldBox!)
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("👑 纯正 CK3 原生全省份引擎 (13,269 省 · 脱离 WB)", _titleLabelStyle);
            GUILayout.Space(2f);
            bool nativeAvail = CK3NativeWorldData.IsNativeDataInstalled();
            GUI.enabled = nativeAvail;
            if (GUILayout.Button(
                CK3NativeEngine.IsActive
                    ? "● 退出纯正 CK3 原生世界 · 返回 WorldBox [F4]"
                    : "👑 进入纯正 CK3 全省份世界 (13,269 省 · 脱离 WB) [F4]",
                _activeButtonStyle, GUILayout.Height(30f)))
            {
                CK3NativeEngine.ToggleNativeMode();
                TabletopConfig.ShowControlWindow = false;
            }
            GUI.enabled = true;
            GUILayout.Space(3f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("画风: CK3 写实 3D",
                !TabletopConfig.NativeMapPixelStyle ? _activeButtonStyle : _buttonStyle, GUILayout.Height(22f)))
            {
                TabletopConfig.NativeMapPixelStyle = false;
            }
            if (GUILayout.Button("画风: WorldBox 像素",
                TabletopConfig.NativeMapPixelStyle ? _activeButtonStyle : _buttonStyle, GUILayout.Height(22f)))
            {
                TabletopConfig.NativeMapPixelStyle = true;
            }
            GUILayout.EndHorizontal();
            if (!nativeAvail)
            {
                GUILayout.Label("未检测到 Data/CK3Native 全省份数据库", _smallMutedStyle);
            }
            GUILayout.EndVertical();
            GUILayout.Space(6f);

            // 0. Tier 3: Full CK3 Eurasia-Africa-East-Asia World Map Generator (W1 + W2)
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("CK3 欧亚非+东亚完整世界大地图", _titleLabelStyle);
            GUILayout.Space(2f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("1536×768 史诗",
                _ck3WorldEpicSize ? _activeButtonStyle : _buttonStyle,
                GUILayout.Height(22f)))
            {
                _ck3WorldEpicSize = true;
            }
            if (GUILayout.Button("1280×640 流畅",
                !_ck3WorldEpicSize ? _activeButtonStyle : _buttonStyle,
                GUILayout.Height(22f)))
            {
                _ck3WorldEpicSize = false;
            }
            GUILayout.EndHorizontal();

            int targetW = _ck3WorldEpicSize ? CK3WorldMapLoader.EpicWidth : CK3WorldMapLoader.SmoothWidth;
            int targetH = _ck3WorldEpicSize ? CK3WorldMapLoader.EpicHeight : CK3WorldMapLoader.SmoothHeight;
            bool worldReady = CK3WorldMapLoader.IsDataAvailable(targetW, targetH);

            GUILayout.Space(3f);
            GUI.enabled = worldReady && !SmoothLoader.isLoading() && !CK3WorldMapLoader.IsLoadingCK3World;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("荒野从0演化", _buttonStyle, GUILayout.Height(25f)))
            {
                if (CK3WorldMapLoader.StartLoadCK3World(targetW, targetH, "wilderness"))
                {
                    TabletopConfig.ShowControlWindow = false;
                    ShowToast("正在生成 CK3 欧亚非荒野大地图 (" + targetW + "×" + targetH + ")");
                }
            }
            if (GUILayout.Button("867 晚唐", _activeButtonStyle, GUILayout.Height(25f)))
            {
                if (CK3WorldMapLoader.StartLoadCK3World(targetW, targetH, "867"))
                {
                    TabletopConfig.ShowControlWindow = false;
                    ShowToast("正在载入 CK3 867 晚唐与维京时代 (" + targetW + "×" + targetH + ")");
                }
            }
            if (GUILayout.Button("1066 北宋", _activeButtonStyle, GUILayout.Height(25f)))
            {
                if (CK3WorldMapLoader.StartLoadCK3World(targetW, targetH, "1066"))
                {
                    TabletopConfig.ShowControlWindow = false;
                    ShowToast("正在载入 CK3 1066 北宋与诺曼征服 (" + targetW + "×" + targetH + ")");
                }
            }
            GUILayout.EndHorizontal();
            GUI.enabled = true;

            if (!worldReady)
            {
                GUILayout.Label("未检测到 Data/ck3_world_" + targetW + "x" + targetH + ".bin.gz", _smallMutedStyle);
            }
            else if (!string.IsNullOrEmpty(CK3WorldMapLoader.LastLoadStatus))
            {
                GUILayout.Label(CK3WorldMapLoader.LastLoadStatus, _smallMutedStyle);
            }
            GUILayout.EndVertical();

            GUILayout.Space(6f);

            // 1. Master switch & theme selector
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(
                TabletopConfig.Enabled ? "● 3D 古风桌面 [已开启]" : "○ 原版 2D 视图 [已关闭]",
                TabletopConfig.Enabled ? _activeButtonStyle : _buttonStyle,
                GUILayout.Height(28f)))
            {
                TabletopConfig.Enabled = !TabletopConfig.Enabled;
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(5f);
            GUILayout.Label("古风桌面主题 (快捷键 F9)", _smallMutedStyle);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("东亚古风 (TGP)",
                TabletopConfig.Theme == TabletopTheme.EastAsianTGP ? _activeButtonStyle : _buttonStyle,
                GUILayout.Height(26f)))
            {
                TabletopConfig.Theme = TabletopTheme.EastAsianTGP;
            }
            if (GUILayout.Button("西式中世纪 (Western)",
                TabletopConfig.Theme == TabletopTheme.WesternMedieval ? _activeButtonStyle : _buttonStyle,
                GUILayout.Height(26f)))
            {
                TabletopConfig.Theme = TabletopTheme.WesternMedieval;
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(5f);
            GUILayout.Label("显示模式", _smallMutedStyle);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("全程 3D 桌面",
                TabletopConfig.DisplayMode == TabletopDisplayMode.Always3D ? _activeButtonStyle : _buttonStyle,
                GUILayout.Height(24f)))
            {
                TabletopConfig.DisplayMode = TabletopDisplayMode.Always3D;
            }
            if (GUILayout.Button("仅远景显示 (CK3风)",
                TabletopConfig.DisplayMode == TabletopDisplayMode.ZoomedOutCK3 ? _activeButtonStyle : _buttonStyle,
                GUILayout.Height(24f)))
            {
                TabletopConfig.DisplayMode = TabletopDisplayMode.ZoomedOutCK3;
            }
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            GUILayout.Space(6f);

            // 1.5 Phase 2 & 3: CK3 Close-Up 3D Terrain, Paper Map, Curved Map Names & Toolbar Toggle
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("CK3 近景3D地形 · 纸质古图 · 曲面国名", _titleLabelStyle);
            GUILayout.Space(3f);

            GUILayout.Label("战场编队", _smallMutedStyle);
            TabletopConfig.BattleTactics = GUILayout.Toggle(TabletopConfig.BattleTactics, " 军团自动编队 · 近战展开与远程掩护");
            if (TabletopConfig.BattleTactics)
                TabletopConfig.BattlePennants = GUILayout.Toggle(TabletopConfig.BattlePennants, " 阵形小旗 · 近景标示军团当前动作");
            GUILayout.Space(3f);
            GUILayout.Label("近景地形风格", _smallMutedStyle);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("CK3 3D 立体地形",
                TabletopConfig.CloseUpStyle == CloseUpTerrainStyle.CK3Terrain3D ? _activeButtonStyle : _buttonStyle,
                GUILayout.Height(25f)))
            {
                TabletopConfig.CloseUpStyle = CloseUpTerrainStyle.CK3Terrain3D;
            }
            if (GUILayout.Button("原版高清像素",
                TabletopConfig.CloseUpStyle == CloseUpTerrainStyle.VanillaPixel ? _activeButtonStyle : _buttonStyle,
                GUILayout.Height(25f)))
            {
                TabletopConfig.CloseUpStyle = CloseUpTerrainStyle.VanillaPixel;
            }
            GUILayout.EndHorizontal();

            if (TabletopConfig.CloseUpStyle == CloseUpTerrainStyle.CK3Terrain3D)
            {
                DrawSliderRow("3D 地形起伏高度", ref _cachedElevScale, 0.0f, 2.0f,
                    TabletopConfig.Terrain3DElevationScale,
                    val => TabletopConfig.Terrain3DElevationScale = val,
                    string.Format("{0:F2}x", TabletopConfig.Terrain3DElevationScale));

                bool naturalModels = GUILayout.Toggle(TabletopConfig.EnableCK3NaturalModels, " CK3 3D 自然模型 (树木 / 山崖 / 火山)");
                if (naturalModels != TabletopConfig.EnableCK3NaturalModels)
                {
                    TabletopConfig.EnableCK3NaturalModels = naturalModels;
                }

                if (TabletopConfig.EnableCK3NaturalModels)
                {
                    DrawSliderRow("3D 树木缩放", ref _cachedTreeScale, 0.5f, 2.0f,
                        TabletopConfig.Tree3DScale,
                        val => TabletopConfig.Tree3DScale = val,
                        string.Format("{0:F2}x", TabletopConfig.Tree3DScale));

                    bool cliffs = GUILayout.Toggle(TabletopConfig.EnableCK3Cliffs, " 3D 山崖岩峰与雪顶覆盖");
                    if (cliffs != TabletopConfig.EnableCK3Cliffs)
                    {
                        TabletopConfig.EnableCK3Cliffs = cliffs;
                    }
                }

                bool buildings3D = GUILayout.Toggle(TabletopConfig.EnableCK3Buildings, " CK3 3D 建筑模型 (城堡 / 城坊 / 民居 / 码头)");
                if (buildings3D != TabletopConfig.EnableCK3Buildings)
                {
                    TabletopConfig.EnableCK3Buildings = buildings3D;
                }

                if (TabletopConfig.EnableCK3Buildings)
                {
                    DrawSliderRow("3D 建筑缩放", ref _cachedBuildingScale, 0.5f, 2.0f,
                        TabletopConfig.Building3DScale,
                        val => TabletopConfig.Building3DScale = val,
                        string.Format("{0:F2}x", TabletopConfig.Building3DScale));
                }

                bool ships3D = GUILayout.Toggle(TabletopConfig.EnableCK3Ships, " CK3 3D 文明航船 (7 套古风帆船)");
                if (ships3D != TabletopConfig.EnableCK3Ships)
                {
                    TabletopConfig.EnableCK3Ships = ships3D;
                }

                bool war3D = GUILayout.Toggle(TabletopConfig.EnableCK3Warfare3D, " CK3 战旗 / 攻城 / 占领线 / 战火硝烟");
                if (war3D != TabletopConfig.EnableCK3Warfare3D)
                {
                    TabletopConfig.EnableCK3Warfare3D = war3D;
                }

                bool hideUnits = GUILayout.Toggle(TabletopConfig.HideVanillaUnitsInCK3Mode, " 隐藏 WB 原版 2D 像素小人 (纯正 CK3 沙盘)");
                if (hideUnits != TabletopConfig.HideVanillaUnitsInCK3Mode)
                {
                    TabletopConfig.HideVanillaUnitsInCK3Mode = hideUnits;
                }

                bool mapDecor = GUILayout.Toggle(TabletopConfig.EnablePaperMapDecor, " 纸质古图罗盘玫瑰与海洋海怪插画");
                if (mapDecor != TabletopConfig.EnablePaperMapDecor)
                {
                    TabletopConfig.EnablePaperMapDecor = mapDecor;
                }

                GUILayout.Space(3f);
                if (GUILayout.Button(CK3LordPlaySystem.IsActive
                        ? "👑 退出 CK3 领主扮演模式 [F5]"
                        : "👑 进入 CK3 领主扮演模式 [F5]",
                    CK3LordPlaySystem.IsActive ? _activeButtonStyle : _buttonStyle, GUILayout.Height(26f)))
                {
                    CK3LordPlaySystem.ToggleLordMode();
                    TabletopConfig.ShowControlWindow = false;
                }
            }

            GUILayout.Space(4f);
            GUILayout.Label("古风纸质地图模式", _smallMutedStyle);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("自动撕纸",
                TabletopConfig.PaperMapMode == PaperMapMode.AutoZoomPaper ? _activeButtonStyle : _buttonStyle,
                GUILayout.Height(24f)))
            {
                TabletopConfig.PaperMapMode = PaperMapMode.AutoZoomPaper;
            }
            if (GUILayout.Button("始终纸图",
                TabletopConfig.PaperMapMode == PaperMapMode.AlwaysPaper ? _activeButtonStyle : _buttonStyle,
                GUILayout.Height(24f)))
            {
                TabletopConfig.PaperMapMode = PaperMapMode.AlwaysPaper;
            }
            if (GUILayout.Button("关闭纸图",
                TabletopConfig.PaperMapMode == PaperMapMode.Off ? _activeButtonStyle : _buttonStyle,
                GUILayout.Height(24f)))
            {
                TabletopConfig.PaperMapMode = PaperMapMode.Off;
            }
            GUILayout.EndHorizontal();

            if (TabletopConfig.PaperMapMode != PaperMapMode.Off)
            {
                DrawSliderRow("政治疆域水彩浓度", ref _cachedPolStrength, 0.0f, 1.0f,
                    TabletopConfig.PaperPoliticalStrength,
                    val => TabletopConfig.PaperPoliticalStrength = val,
                    string.Format("{0:F0}%", TabletopConfig.PaperPoliticalStrength * 100f));

                DrawSliderRow("纸纹与山川水墨质感", ref _cachedPaperTexStrength, 0.25f, 1.35f,
                    TabletopConfig.PaperTextureStrength,
                    val => TabletopConfig.PaperTextureStrength = val,
                    string.Format("{0:F0}%", TabletopConfig.PaperTextureStrength * 100f));
            }

            GUILayout.Space(4f);
            bool mapNames = GUILayout.Toggle(TabletopConfig.EnableCK3MapNames, " CK3 曲面贴地国名 (隐藏原版气泡铭牌)");
            if (mapNames != TabletopConfig.EnableCK3MapNames)
            {
                TabletopConfig.EnableCK3MapNames = mapNames;
            }

            if (TabletopConfig.EnableCK3MapNames)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("字体: 随主题",
                    TabletopConfig.MapNameFontStyle == MapNameFontStyle.AutoByTheme ? _activeButtonStyle : _buttonStyle,
                    GUILayout.Height(22f)))
                {
                    TabletopConfig.MapNameFontStyle = MapNameFontStyle.AutoByTheme;
                }
                if (GUILayout.Button("东亚书法",
                    TabletopConfig.MapNameFontStyle == MapNameFontStyle.EastAsianCalligraphy ? _activeButtonStyle : _buttonStyle,
                    GUILayout.Height(22f)))
                {
                    TabletopConfig.MapNameFontStyle = MapNameFontStyle.EastAsianCalligraphy;
                }
                if (GUILayout.Button("西式王权",
                    TabletopConfig.MapNameFontStyle == MapNameFontStyle.WesternKingScript ? _activeButtonStyle : _buttonStyle,
                    GUILayout.Height(22f)))
                {
                    TabletopConfig.MapNameFontStyle = MapNameFontStyle.WesternKingScript;
                }
                GUILayout.EndHorizontal();

                DrawSliderRow("国名字号缩放", ref _cachedNameScale, 0.65f, 1.50f,
                    TabletopConfig.MapNameScale,
                    val => TabletopConfig.MapNameScale = val,
                    string.Format("{0:F0}%", TabletopConfig.MapNameScale * 100f));
            }

            GUILayout.Space(4f);
            bool eraAtmo = GUILayout.Toggle(TabletopConfig.EnableEraAtmosphere, " 纪元动态四季与昼夜 (积雪 / 月光烛光 / 云影)");
            if (eraAtmo != TabletopConfig.EnableEraAtmosphere)
            {
                TabletopConfig.EnableEraAtmosphere = eraAtmo;
            }
            bool institutions = GUILayout.Toggle(TabletopConfig.EnableInstitutions, " CK3 头衔 · 法理 · 政体系统 (六级头衔 / 法理地图)");
            if (institutions != TabletopConfig.EnableInstitutions)
            {
                TabletopConfig.EnableInstitutions = institutions;
                if (!institutions) CK3InstitutionSystem.SetCustomMode(CustomMapMode.None);
            }

            GUILayout.Space(4f);
            bool hideBar = GUILayout.Toggle(TabletopConfig.HideVanillaToolbarIn3D, " 3D 模式收起原版底部工具栏 [Tab]");
            if (hideBar != TabletopConfig.HideVanillaToolbarIn3D)
            {
                TabletopConfig.HideVanillaToolbarIn3D = hideBar;
            }
            GUILayout.EndVertical();

            GUILayout.Space(6f);

            // 2. Camera controls
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("3D 透视相机控制 (Alt+右键拖拽旋转 / Q·E旋转)", _titleLabelStyle);
            GUILayout.Space(3f);

            // Quick camera presets
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("近景微距", _buttonStyle, GUILayout.Height(23f)))
            {
                TabletopCameraController.ApplyPresetZoom(0.11f);
            }
            if (GUILayout.Button("战略古图", _buttonStyle, GUILayout.Height(23f)))
            {
                TabletopCameraController.ApplyPresetZoom(0.58f);
            }
            if (GUILayout.Button("桌面全景", _buttonStyle, GUILayout.Height(23f)))
            {
                TabletopCameraController.ApplyPresetZoom(1.38f);
            }
            if (GUILayout.Button("重置视角", _buttonStyle, GUILayout.Height(23f)))
            {
                TabletopConfig.ResetView();
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            bool autoPitch = GUILayout.Toggle(TabletopConfig.AutoPitch, " 自动缩放俯仰曲线 (近景平缓 → 远景立体)");
            if (autoPitch != TabletopConfig.AutoPitch)
            {
                TabletopConfig.AutoPitch = autoPitch;
            }

            if (TabletopConfig.AutoPitch)
            {
                float currentPitch = TabletopCameraController.Instance != null
                    ? TabletopCameraController.Instance.CurrentPitch
                    : TabletopConfig.MaxPitch;
                DrawSliderRow("远景最大俯仰角", ref _cachedMaxPitch, 15f, 55f,
                    TabletopConfig.MaxPitch,
                    val => TabletopConfig.MaxPitch = val,
                    string.Format("{0:F0}° (当前 {1:F1}°)", TabletopConfig.MaxPitch, currentPitch));
            }
            else
            {
                DrawSliderRow("手动俯仰倾角", ref _cachedManualPitch, 0f, 55f,
                    TabletopConfig.ManualPitch,
                    val => TabletopConfig.ManualPitch = val,
                    string.Format("{0:F1}°", TabletopConfig.ManualPitch));
            }

            DrawSliderRow("水平旋转角 (Yaw)", ref _cachedYaw, -180f, 180f,
                TabletopConfig.Yaw,
                val => TabletopConfig.Yaw = val,
                string.Format("{0:F0}°", TabletopConfig.Yaw));

            DrawSliderRow("透视视野 (FOV)", ref _cachedFov, 24f, 60f,
                TabletopConfig.Fov,
                val => TabletopConfig.Fov = val,
                string.Format("{0:F0}°", TabletopConfig.Fov));

            GUILayout.EndVertical();

            GUILayout.Space(6f);

            // 3. Visual & lighting tuning
            GUILayout.BeginVertical(_sectionStyle);
            GUILayout.Label("古风画面与光照调优", _titleLabelStyle);
            GUILayout.Space(3f);

            DrawSliderRow("桌面比例微调", ref _cachedScale, 0.78f, 1.40f,
                TabletopConfig.TableScaleMultiplier,
                val => TabletopConfig.TableScaleMultiplier = val,
                string.Format("{0:F2}x", TabletopConfig.TableScaleMultiplier));

            DrawSliderRow("卷轴纸边投影", ref _cachedShadow, 0.0f, 1.5f,
                TabletopConfig.DeskFrameShadowStrength,
                val => TabletopConfig.DeskFrameShadowStrength = val,
                string.Format("{0:F0}%", TabletopConfig.DeskFrameShadowStrength * 100f));

            DrawSliderRow("远景纸面质感", ref _cachedPaper, 0.0f, 0.85f,
                TabletopConfig.PaperBlendStrength,
                val => TabletopConfig.PaperBlendStrength = val,
                string.Format("{0:F0}%", TabletopConfig.PaperBlendStrength * 100f));

            DrawSliderRow("桌面光照亮度", ref _cachedExposure, 0.5f, 1.8f,
                TabletopConfig.LightExposure,
                val => TabletopConfig.LightExposure = val,
                string.Format("{0:F2}", TabletopConfig.LightExposure));

            DrawSliderRow("古风暖色调", ref _cachedWarmth, 0.0f, 1.0f,
                TabletopConfig.LightWarmth,
                val => TabletopConfig.LightWarmth = val,
                string.Format("{0:F0}%", TabletopConfig.LightWarmth * 100f));

            GUILayout.EndVertical();

            GUILayout.Space(6f);

            // 4. Footer diagnostics & reset
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("恢复默认设置", _buttonStyle, GUILayout.Height(23f)))
            {
                TabletopConfig.ResetAllToDefaults();
                ShowToast("已恢复全部默认设置");
            }
            if (GUILayout.Button("输出诊断信息", _buttonStyle, GUILayout.Height(23f)))
            {
                DumpDiagnosticsToLog();
                ShowToast("已写入诊断日志");
            }
            GUILayout.EndHorizontal();

            // Status strip
            if (TabletopCameraController.IsWorldfallModDetected)
            {
                GUILayout.Space(2f);
                GUILayout.Label("提示: 检测到 Worldfall 模组，如遇相机层冲突请关闭其一", _smallMutedStyle);
            }
            string statusLine = BuildCompactStatusLine();
            GUILayout.Space(3f);
            GUILayout.Label(statusLine, _smallMutedStyle);

            GUILayout.EndScrollView();

            // Allow dragging by the top header strip
            GUI.DragWindow(new Rect(0f, 0f, _windowRect.width - 30f, 28f));
        }

        private float _cachedMaxPitch;
        private float _cachedManualPitch;
        private float _cachedYaw;
        private float _cachedFov;
        private float _cachedScale;
        private float _cachedShadow;
        private float _cachedPaper;
        private float _cachedExposure;
        private float _cachedWarmth;
        private float _cachedPolStrength;
        private float _cachedPaperTexStrength;
        private float _cachedNameScale;
        private float _cachedElevScale;
        private float _cachedTreeScale;
        private float _cachedBuildingScale;

        private void DrawSliderRow(string title, ref float scratch, float min, float max, float currentValue, Action<float> setter, string valueText)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(title, _labelStyle);
            GUILayout.FlexibleSpace();
            GUILayout.Label(valueText, _smallMutedStyle);
            GUILayout.EndHorizontal();

            scratch = GUILayout.HorizontalSlider(currentValue, min, max);
            if (Mathf.Abs(scratch - currentValue) > 0.0005f)
            {
                setter(scratch);
            }
        }

        private string BuildCompactStatusLine()
        {
            TabletopStageManager stage = TabletopStageManager.Instance;
            TabletopCameraController camCtrl = TabletopCameraController.Instance;
            string bundleState = (stage != null && stage.IsBundleLoaded) ? "AssetBundle正常" : "AssetBundle未加载";
            if (camCtrl != null && stage != null)
            {
                return string.Format("{0} | 地图 {1:F0}x{2:F0} | 俯仰 {3:F1}° | 缩放 {4:F0}",
                    bundleState, stage.CurrentMapWidth, stage.CurrentMapHeight, camCtrl.CurrentPitch, camCtrl.CurrentOrthoSize);
            }
            return bundleState;
        }

        public static void DumpDiagnosticsToLog()
        {
            TabletopStageManager stage = TabletopStageManager.Instance;
            TabletopCameraController camCtrl = TabletopCameraController.Instance;
            PaperMapRenderer paper = PaperMapRenderer.Instance;
            CK3Terrain3DRenderer t3d = CK3Terrain3DRenderer.Instance;
            CK3Props3DRenderer props = CK3Props3DRenderer.Instance;
            CK3MapNameRenderer names = CK3MapNameRenderer.Instance;
            Camera mainCam = camCtrl != null ? camCtrl.MainCamera : Camera.main;
            MetaTypeAsset unusedAsset;
            MetaType activeMapMode = MapModeBridge.GetEffectivePoliticalMode(out unusedAsset);

            float perfFps, perfAvgMs, perfP99Ms, perfMaxSpikeMs;
            ComputePerfMetrics(out perfFps, out perfAvgMs, out perfP99Ms, out perfMaxSpikeMs);

            string msg = string.Format(
                "[CK3TabletopMod][DIAG] fps={0:F1} avgMs={1:F2} p99Ms={2:F2} maxSpikeMs={3:F2} lodTier={4} visChunks={46} " +
                "terrainRebuilds={5} politicalRebuilds={6} hoverUpdates={7} propCacheHits={8} " +
                "enabled={9} theme={10} displayMode={11} bundleLoaded={12} stageStatus=\"{13}\" " +
                "closeUp={14} terrain3D={15} peakLift={16:F2} natural3D={17} trees3D={18} bushes3D={19} bushesProtos={20} cliffs3D={21} volcanoes3D={22} " +
                "buildings3DEnabled={23} buildings3D={24} buildingsProtos={25} " +
                "mapMode={26} paperMode={27} paperLerp={28:F2} mapNames={29} activeRealms={30} toolbarCollapsed={31} " +
                "map={32:F0}x{33:F0} uniformScale={34:F2} visAlpha={35:F2} " +
                "camOrtho={36} fov={37:F1} pitch={38:F1} yaw={39:F1} orthoSize={40:F1} " +
                "camPos={41} camRot={42} cullingMask={43} near={44:F2} far={45:F1}",
                perfFps, perfAvgMs, perfP99Ms, perfMaxSpikeMs,
                props != null ? props.CurrentLodTier : -1,
                paper != null ? paper.TerrainRebuildCount : 0,
                paper != null ? paper.PoliticalRebuildCount : 0,
                paper != null ? paper.HoverUpdateCount : 0,
                props != null ? props.LastPropCacheHits : 0,
                TabletopConfig.Enabled,
                TabletopConfig.Theme,
                TabletopConfig.DisplayMode,
                stage != null && stage.IsBundleLoaded,
                stage != null ? stage.LastStatusMessage : "null",
                TabletopConfig.CloseUpStyle,
                t3d != null && t3d.Is3DTerrainVisible,
                t3d != null ? t3d.CurrentMaxPeakLift : 0f,
                TabletopConfig.EnableCK3NaturalModels,
                props != null ? props.LastRenderedTreeCount : 0,
                props != null ? props.LastRenderedBushCount : 0,
                props != null ? props.LoadedBushProtoCount : 0,
                props != null ? props.LastRenderedCliffCount : 0,
                props != null ? props.ActiveVolcanoCount : 0,
                TabletopConfig.EnableCK3Buildings,
                props != null ? props.LastRenderedBuildingCount : 0,
                props != null ? props.LoadedBuildingProtoCount : 0,
                activeMapMode,
                TabletopConfig.PaperMapMode,
                paper != null ? paper.CurrentPaperLerp : 0f,
                TabletopConfig.EnableCK3MapNames,
                names != null ? names.ActiveRealmCount : 0,
                VanillaTabToggleController.ShouldCollapseVanillaBottomBar(),
                stage != null ? stage.CurrentMapWidth : 0f,
                stage != null ? stage.CurrentMapHeight : 0f,
                stage != null ? stage.CurrentUniformScale : 0f,
                stage != null ? stage.CurrentVisibilityAlpha : 0f,
                mainCam != null && mainCam.orthographic,
                mainCam != null ? mainCam.fieldOfView : 0f,
                camCtrl != null ? camCtrl.CurrentPitch : 0f,
                camCtrl != null ? camCtrl.CurrentYaw : 0f,
                camCtrl != null ? camCtrl.CurrentOrthoSize : 0f,
                mainCam != null ? mainCam.transform.position.ToString("F2") : "null",
                mainCam != null ? mainCam.transform.eulerAngles.ToString("F1") : "null",
                mainCam != null ? mainCam.cullingMask : 0,
                mainCam != null ? mainCam.nearClipPlane : 0f,
                mainCam != null ? mainCam.farClipPlane : 0f,
                props != null ? props.LastVisibleChunkCount : 0);

            Debug.Log(msg);
            Debug.Log(CK3InstitutionSystem.DiagSummary());
            CK3Ship3DRenderer ships = CK3Ship3DRenderer.Instance;
            int tribCount = 0;
            if (World.world != null && World.world.kingdoms != null)
            {
                foreach (Kingdom k in World.world.kingdoms)
                {
                    if (CK3TributarySystem.IsTributary(k)) tribCount++;
                }
            }
            Debug.Log(string.Format(
                "[CK3TabletopMod][DIAG-T3] bldgProtos={0}/{1} wallProtos={2}/{3} walls3D={4} wonderProtos={5}/{6} activeWonders={7} wonders3D={8} shipProtos={9}/{10} ships3D={11} tributaries={12} ck3WorldData1536={13} ck3WorldData1280={14}",
                props != null ? props.LoadedBuildingProtoCount : 0, CK3Props3DRenderer.BuildingProtoCount,
                props != null ? props.LoadedWallProtoCount : 0, CK3Props3DRenderer.WallProtoCount,
                props != null ? props.LastRenderedWallCount : 0,
                props != null ? props.LoadedWonderProtoCount : 0, CK3Props3DRenderer.WonderProtoCount,
                props != null ? props.ActiveWonderCount : 0,
                props != null ? props.LastRenderedWonderCount : 0,
                ships != null ? ships.LoadedShipProtoCount : 0, CK3Ship3DRenderer.ShipProtoCount,
                ships != null ? ships.LastRenderedShipCount : 0,
                tribCount,
                CK3WorldMapLoader.IsDataAvailable(CK3WorldMapLoader.EpicWidth, CK3WorldMapLoader.EpicHeight),
                CK3WorldMapLoader.IsDataAvailable(CK3WorldMapLoader.SmoothWidth, CK3WorldMapLoader.SmoothHeight)));
            CK3Warfare3DRenderer war = CK3Warfare3DRenderer.Instance;
            Debug.Log(string.Format(
                "[CK3TabletopMod][DIAG-T4] lordMode={0} hideUnits={1} lordKingdom={2} prestige={3} stress={4} warfareProtos={5}/{6} armies3D={7} sieges3D={8} battles={9} activeOrders={10} paperDecor={11}",
                CK3LordPlaySystem.IsActive,
                TabletopConfig.HideVanillaUnitsInCK3Mode,
                CK3LordPlaySystem.PlayerKingdomId,
                CK3LordPlaySystem.Prestige,
                CK3LordPlaySystem.Stress,
                war != null ? war.LoadedWarfareProtoCount : 0, CK3Warfare3DRenderer.WarfareProtoCount,
                war != null ? war.LastRenderedArmyCount : 0,
                war != null ? war.LastRenderedSiegeCount : 0,
                war != null ? war.LastActiveBattleCount : 0,
                CK3LordPlaySystem.ActiveOrderCount,
                TabletopConfig.EnablePaperMapDecor));
            CK3NativeRenderer nRend = CK3NativeRenderer.Instance;
            Debug.Log(string.Format(
                "[CK3TabletopMod][DIAG-NATIVE] nativeActive={0} nativeLoaded={1} ind={15}x{16} provs={2} counties={3} realms={4} armies={5} wars={6} scenario={7} mapMode={8} date={9} shaderBound={10} holdings3D={11} trees3D={17} armies3D={12} sieges3D={13} pixelStyle={14}",
                CK3NativeEngine.IsActive,
                CK3NativeEngine.Data.IsLoaded,
                CK3NativeEngine.Data.IsLoaded ? CK3NativeEngine.Data.MaxProvId : 0,
                CK3NativeEngine.Data.IsLoaded ? CK3NativeEngine.Data.Counties.Count : 0,
                CK3NativeEngine.Realms.Count,
                CK3NativeEngine.Armies.Count,
                CK3NativeEngine.Wars.Count,
                CK3NativeEngine.ActiveScenario,
                CK3NativeEngine.ActiveMapMode,
                CK3NativeEngine.FormattedDate,
                nRend != null && nRend.IsNativeShaderBound,
                nRend != null ? nRend.LastRenderedHoldings : 0,
                nRend != null ? nRend.LastRenderedArmies : 0,
                nRend != null ? nRend.LastRenderedSieges : 0,
                TabletopConfig.NativeMapPixelStyle,
                CK3NativeEngine.Data.IndW,
                CK3NativeEngine.Data.IndH,
                nRend != null ? nRend.LastRenderedTrees : 0));
        }

        private static bool IsTypingInUi()
        {
            UnityEngine.EventSystems.EventSystem es = UnityEngine.EventSystems.EventSystem.current;
            if (es == null || es.currentSelectedGameObject == null) return false;
            return es.currentSelectedGameObject.GetComponent<UnityEngine.UI.InputField>() != null;
        }

        private void EnsureStyles()
        {
            if (_stylesInitialized) return;
            _stylesInitialized = true;

            _bgTex = MakeBorderedTex(new Color(0.11f, 0.08f, 0.06f, 0.93f), new Color(0.64f, 0.49f, 0.25f, 0.85f));
            _sectionTex = MakeBorderedTex(new Color(0.16f, 0.11f, 0.08f, 0.85f), new Color(0.45f, 0.34f, 0.18f, 0.65f));
            _headerTex = MakeSolidTex(new Color(0.20f, 0.13f, 0.08f, 0.95f));
            _btnNormalTex = MakeBorderedTex(new Color(0.22f, 0.15f, 0.10f, 0.92f), new Color(0.55f, 0.42f, 0.22f, 0.78f));
            _btnHoverTex = MakeBorderedTex(new Color(0.32f, 0.22f, 0.14f, 0.96f), new Color(0.84f, 0.68f, 0.36f, 0.95f));
            _btnActiveTex = MakeBorderedTex(new Color(0.46f, 0.31f, 0.14f, 0.98f), new Color(0.95f, 0.78f, 0.40f, 1.0f));

            Color ivory = new Color(0.96f, 0.91f, 0.80f, 1.0f);
            Color gold = new Color(0.92f, 0.76f, 0.42f, 1.0f);
            Color muted = new Color(0.76f, 0.69f, 0.56f, 1.0f);

            _windowStyle = new GUIStyle(GUI.skin.window);
            _windowStyle.normal.background = _bgTex;
            _windowStyle.onNormal.background = _bgTex;
            _windowStyle.padding = new RectOffset(10, 10, 8, 10);
            _windowStyle.border = new RectOffset(2, 2, 2, 2);

            _sectionStyle = new GUIStyle(GUI.skin.box);
            _sectionStyle.normal.background = _sectionTex;
            _sectionStyle.padding = new RectOffset(8, 8, 6, 6);
            _sectionStyle.border = new RectOffset(1, 1, 1, 1);

            _pillButtonStyle = new GUIStyle(GUI.skin.button);
            _pillButtonStyle.normal.background = _bgTex;
            _pillButtonStyle.hover.background = _btnHoverTex;
            _pillButtonStyle.active.background = _btnActiveTex;
            _pillButtonStyle.normal.textColor = gold;
            _pillButtonStyle.hover.textColor = ivory;
            _pillButtonStyle.active.textColor = ivory;
            _pillButtonStyle.fontSize = 12;
            _pillButtonStyle.fontStyle = FontStyle.Bold;
            _pillButtonStyle.alignment = TextAnchor.MiddleCenter;

            _titleLabelStyle = new GUIStyle(GUI.skin.label);
            _titleLabelStyle.normal.textColor = gold;
            _titleLabelStyle.fontSize = 13;
            _titleLabelStyle.fontStyle = FontStyle.Bold;

            _labelStyle = new GUIStyle(GUI.skin.label);
            _labelStyle.normal.textColor = ivory;
            _labelStyle.fontSize = 12;

            _smallMutedStyle = new GUIStyle(GUI.skin.label);
            _smallMutedStyle.normal.textColor = muted;
            _smallMutedStyle.fontSize = 11;

            _buttonStyle = new GUIStyle(GUI.skin.button);
            _buttonStyle.normal.background = _btnNormalTex;
            _buttonStyle.hover.background = _btnHoverTex;
            _buttonStyle.active.background = _btnActiveTex;
            _buttonStyle.normal.textColor = ivory;
            _buttonStyle.hover.textColor = Color.white;
            _buttonStyle.active.textColor = Color.white;
            _buttonStyle.fontSize = 12;

            _activeButtonStyle = new GUIStyle(_buttonStyle);
            _activeButtonStyle.normal.background = _btnActiveTex;
            _activeButtonStyle.hover.background = _btnActiveTex;
            _activeButtonStyle.normal.textColor = new Color(1.0f, 0.96f, 0.84f, 1.0f);
            _activeButtonStyle.fontStyle = FontStyle.Bold;
        }

        private static Texture2D MakeSolidTex(Color c)
        {
            Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            Color[] px = new Color[] { c, c, c, c };
            tex.SetPixels(px);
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
                    bool isBorder = (x == 0 || y == 0 || x == size - 1 || y == size - 1);
                    tex.SetPixel(x, y, isBorder ? border : fill);
                }
            }
            tex.Apply();
            return tex;
        }

        private static void DestroyTex(ref Texture2D tex)
        {
            if (tex != null)
            {
                Destroy(tex);
                tex = null;
            }
        }
    }
}
