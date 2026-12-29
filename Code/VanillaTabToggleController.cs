using UnityEngine;

namespace CK3TabletopMod
{
    /// <summary>
    /// Provides a sleek antique-styled bottom toggle button ("▲ 展开 WorldBox 工具栏 [Tab]" / "▼ 收起原版工具栏 [Tab]")
    /// and Tab shortcut to smoothly collapse/expand WorldBox's vanilla bottom toolbar via
    /// CanvasMain.isBottomBarShowing() Postfix (per recon #15: zero side effects, keeps native 0.35s DOTween
    /// slide animation, never breaks ScrollWindow / WorldTip / MoveCamera.updateVisibleBounds).
    /// </summary>
    public class VanillaTabToggleController : MonoBehaviour
    {
        public static VanillaTabToggleController Instance { get; private set; }

        private bool _stylesInitialized;
        private Texture2D _btnNormalTex;
        private Texture2D _btnHoverTex;
        private Texture2D _btnActiveTex;
        private GUIStyle _toggleBtnStyle;

        /// <summary>
        /// True when the vanilla bottom toolbar (and WorldBox main canvas_ui) should currently be hidden (Wanguo HUD mode).
        /// </summary>
        public static bool ShouldCollapseVanillaBottomBar()
        {
            return TabletopConfig.Enabled && TabletopConfig.HideVanillaToolbarIn3D;
        }

        /// <summary>
        /// True when WorldBox's vanilla menu/toolbar is currently summoned (mutually exclusive with Wanguo 5-Zone HUD!).
        /// </summary>
        public static bool IsVanillaMenuVisible()
        {
            return !ShouldCollapseVanillaBottomBar();
        }

        public static void SetVanillaMenuVisible(bool visible)
        {
            bool targetHide = !visible;
            if (TabletopConfig.HideVanillaToolbarIn3D == targetHide) return;
            TabletopConfig.HideVanillaToolbarIn3D = targetHide;
            if (CanvasMain.instance != null) CanvasMain.instance.setMainUiEnabled(true);
            if (TabletopControlUI.Instance != null)
            {
                TabletopControlUI.Instance.ShowToast(
                    targetHide
                        ? "已收起底部 WorldBox 工具栏（按 Tab 重新展开）"
                        : "已展开底部 WorldBox 工具栏（按 Tab 收起）",
                    1.8f);
            }
        }

        /// <summary>
        /// Returns the GUI-space Y coordinate (0=top, Screen.height=bottom) of the top edge of WorldBox's
        /// vanilla bottom Tab toolbar (including its raised center tab strip), so IMGUI overlays like 3D army
        /// badges clip cleanly behind the toolbar and NEVER bleed on top of it!
        /// </summary>
        public static float GetVanillaBottomBarTopGuiY()
        {
            if (ScrollWindow.isWindowActive()) return 0f;
            if (!CanvasMain.isBottomBarShowing() || ShouldCollapseVanillaBottomBar())
            {
                return Screen.height - 38f;
            }
            float sf = 1.0f;
            if (CanvasMain.instance != null && CanvasMain.instance.canvas_ui != null && CanvasMain.instance.canvas_ui.scaleFactor > 0.1f)
            {
                sf = CanvasMain.instance.canvas_ui.scaleFactor;
            }
            float barH = Mathf.Clamp(Mathf.Max(118f * sf, Screen.height * 0.172f), 122f, 240f);
            return Screen.height - barH;
        }

        /// <summary>
        /// True when the Tab shortcut should toggle the bottom toolbar instead of WorldBox's native Tab action
        /// (per recon #15: only when no modal ScrollWindow is active, no unit is selected, and no modifier keys held).
        /// </summary>
        public static bool ShouldInterceptTabHotkey()
        {
            if (!TabletopConfig.Enabled) return false;
            if (ScrollWindow.isWindowActive()) return false;
            if (SelectedUnit.isSet()) return false;
            if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) ||
                Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) ||
                Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt))
            {
                return false;
            }
            return !IsTypingInUi();
        }

        public static bool IsPointerOverToggleButton()
        {
            if (Instance == null || !TabletopConfig.Enabled) return false;
            if (ScrollWindow.isWindowActive() || CK3WanguoModalShell.IsOpen) return false;
            Vector2 guiPos = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            return Instance.GetButtonRect().Contains(guiPos);
        }

        private void Awake()
        {
            useGUILayout = false; // This overlay draws with explicit Rects only.
            Instance = this;
        }

        private void OnDestroy()
        {
            if (CanvasMain.instance != null) CanvasMain.instance.setMainUiEnabled(true);
            if (Instance == this) Instance = null;
            if (_btnNormalTex != null) { Destroy(_btnNormalTex); _btnNormalTex = null; }
            if (_btnHoverTex != null) { Destroy(_btnHoverTex); _btnHoverTex = null; }
            if (_btnActiveTex != null) { Destroy(_btnActiveTex); _btnActiveTex = null; }
        }

        private void Update()
        {
            if (!TabletopConfig.Enabled) return;
            if (Input.GetKeyDown(KeyCode.Tab) && ShouldInterceptTabHotkey())
            {
                ToggleToolbar();
            }
        }

        public static void ToggleToolbar()
        {
            SetVanillaMenuVisible(ShouldCollapseVanillaBottomBar());
        }

        private Rect GetButtonRect()
        {
            bool collapsed = ShouldCollapseVanillaBottomBar();
            const float width = 208.0f;
            const float height = 26.0f;
            float x = (Screen.width - width) * 0.5f;

            if (collapsed)
            {
                return new Rect(x, Screen.height - height - 8.0f, width, height);
            }

            // Expanded: place cleanly in top-right right beside the [F8] corner pill (never overlaps bottom tab icons!)
            return new Rect(Screen.width - 332.0f, 10.0f, 170.0f, 26.0f);
        }

        private static readonly GUIContent ExpandLabelContent = new GUIContent("▲ 展开 WorldBox 工具栏 [Tab]");
        private static readonly GUIContent CollapseLabelContent = new GUIContent("▼ 收起原版工具栏 [Tab]");

        private void OnGUI()
        {
            if (!TabletopConfig.Enabled) return;
            if (ScrollWindow.isWindowActive() || CK3WanguoModalShell.IsOpen) return;

            EnsureStyles();

            bool collapsed = ShouldCollapseVanillaBottomBar();
            Rect rect = GetButtonRect();

            if (GUI.Button(rect, collapsed ? ExpandLabelContent : CollapseLabelContent, _toggleBtnStyle))
            {
                ToggleToolbar();
            }
        }

        private void EnsureStyles()
        {
            if (_stylesInitialized) return;
            _stylesInitialized = true;

            _btnNormalTex = MakeBorderedTex(new Color(0.12f, 0.085f, 0.06f, 0.90f), new Color(0.72f, 0.56f, 0.28f, 0.88f));
            _btnHoverTex = MakeBorderedTex(new Color(0.24f, 0.16f, 0.10f, 0.96f), new Color(0.92f, 0.76f, 0.42f, 1.0f));
            _btnActiveTex = MakeBorderedTex(new Color(0.38f, 0.25f, 0.12f, 0.98f), new Color(0.98f, 0.84f, 0.48f, 1.0f));

            _toggleBtnStyle = new GUIStyle(GUI.skin.button);
            _toggleBtnStyle.normal.background = _btnNormalTex;
            _toggleBtnStyle.hover.background = _btnHoverTex;
            _toggleBtnStyle.active.background = _btnActiveTex;
            _toggleBtnStyle.normal.textColor = new Color(0.95f, 0.86f, 0.65f, 1.0f);
            _toggleBtnStyle.hover.textColor = Color.white;
            _toggleBtnStyle.active.textColor = Color.white;
            _toggleBtnStyle.fontSize = 12;
            _toggleBtnStyle.fontStyle = FontStyle.Bold;
            _toggleBtnStyle.alignment = TextAnchor.MiddleCenter;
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

        private static bool IsTypingInUi()
        {
            UnityEngine.EventSystems.EventSystem es = UnityEngine.EventSystems.EventSystem.current;
            if (es == null || es.currentSelectedGameObject == null) return false;
            return es.currentSelectedGameObject.GetComponent<UnityEngine.UI.InputField>() != null;
        }
    }
}
