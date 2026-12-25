using System;
using UnityEngine;
using UnityEngine.UI;

namespace CK3TabletopMod
{
    /// <summary>
    /// 「金碧輿圖」统一主题引擎 (Wanguo Shapan x CK3 Tabletop).
    /// 提供精准色板常量、程序化 9-slice/渐隐线/舆图刻度/燕尾旗贴图与 Sprite 缓存、
    /// UGUI 原生 ScrollWindow 构造辅助方法，以及零每帧 GC 的 IMGUI 样式与绘制工具。
    /// 全部静态资源首次访问时延迟初始化，运行期零分配。
    /// </summary>
    public static class CK3WanguoTheme
    {
        // =========================================================================
        // 1. 精准色板常量（「金碧輿圖」石青暗墨 × 宣纸绢白 × 铜金朱砂）
        // =========================================================================

        public static readonly Color ColBgDeep = Hex(0x0C1415);
        public static readonly Color ColPanel = Hex(0x121D1F);
        public static readonly Color ColPanel2 = Hex(0x18272A);
        public static readonly Color ColPanel3 = Hex(0x203235);

        public static readonly Color ColLine = Hex(0x2A3736);
        public static readonly Color ColLineBrass = Hex(0x5F5538);
        public static readonly Color ColBrass = Hex(0x8A7647);
        public static readonly Color ColGold = Hex(0xD3B26A);
        public static readonly Color ColGoldInk = Hex(0x1B1406);

        public static readonly Color ColFg = Hex(0xE9E1CC);
        public static readonly Color ColMuted = Hex(0xA3AEA6);
        public static readonly Color ColDim = Hex(0x7D8A84);

        public static readonly Color ColCinnabar = Hex(0x7A2A1C);
        public static readonly Color ColCinnabarBright = Hex(0xB04A33);
        public static readonly Color ColWarRed = Hex(0xC25A45);

        public static readonly Color ColGood = Hex(0x94C49A);
        public static readonly Color ColBad = Hex(0xE59A86);
        public static readonly Color ColWarn = Hex(0xDCB765);
        public static readonly Color ColAzure = Hex(0x8DBCCB);

        public static readonly Color ColScrollPaper = Hex(0xCBB88F);
        public static readonly Color ColSealRed = Hex(0xB5322A);

        // 辅助结构色（内嵌细框、渐隐金棕、战分双色、卷轴墨色）
        public static readonly Color ColInnerTrim = Hex(0x3D3826);
        public static readonly Color ColRuleGold = Hex(0x6B5E3C);
        public static readonly Color ColWarBlue = Hex(0x2C5A6D);
        public static readonly Color ColWarBlueHighlight = Hex(0x4E8FA8);
        public static readonly Color ColWarGold = Hex(0x7A6430);
        public static readonly Color ColWarGoldHighlight = Hex(0xB89852);
        public static readonly Color ColScrollInk = Hex(0x241B12);
        public static readonly Color ColScrollMuted = Hex(0x574428);
        public static readonly Color ColScrollWood = Hex(0x5A3B22);

        // =========================================================================
        // 2. 静态程序化 Texture2D / Sprite 缓存（延迟初始化，运行期零 GC）
        // =========================================================================

        private static bool _texturesReady;

        private static Texture2D _texPanel;
        private static Texture2D _texPanel2;
        private static Texture2D _texBgDeep;
        private static Texture2D _texBtn;
        private static Texture2D _texBtnHover;
        private static Texture2D _texBtnActive;
        private static Texture2D _texBtnDanger;
        private static Texture2D _texScrollPaper;
        private static Texture2D _texWhite;

        private static Texture2D _texFadingRule;
        private static Sprite _spriteFadingRule;

        private static Texture2D _texNeatline;
        private static Sprite _spriteNeatline;

        private static Texture2D _texNeatlineVert;
        private static Sprite _spriteNeatlineVert;

        private static Texture2D _texGrain;
        private static Sprite _spriteGrain;

        private static Sprite _spriteOrnateFrame;
        private static Sprite _spriteScrollPaper;
        private static Sprite _spriteWhite;
        private static Texture2D _texSealStamp;
        private static Sprite _spriteSealStamp;

        private static Texture2D _texPennantRed;
        private static Texture2D _texPennantGold;
        private static Texture2D _texPennantGreen;
        private static Sprite _spritePennantRed;
        private static Sprite _spritePennantGold;
        private static Sprite _spritePennantGreen;

        public static Texture2D TexPanel { get { EnsureTextures(); return _texPanel; } }
        public static Texture2D TexPanel2 { get { EnsureTextures(); return _texPanel2; } }
        public static Texture2D TexBgDeep { get { EnsureTextures(); return _texBgDeep; } }
        public static Texture2D TexBtn { get { EnsureTextures(); return _texBtn; } }
        public static Texture2D TexBtnHover { get { EnsureTextures(); return _texBtnHover; } }
        public static Texture2D TexBtnActive { get { EnsureTextures(); return _texBtnActive; } }
        public static Texture2D TexBtnDanger { get { EnsureTextures(); return _texBtnDanger; } }
        public static Texture2D TexScrollPaper { get { EnsureTextures(); return _texScrollPaper; } }
        public static Texture2D TexWhite { get { EnsureTextures(); return _texWhite; } }

        public static Texture2D TexFadingRule { get { EnsureTextures(); return _texFadingRule; } }
        public static Sprite SpriteFadingRule { get { EnsureTextures(); return _spriteFadingRule; } }

        public static Texture2D TexNeatline { get { EnsureTextures(); return _texNeatline; } }
        public static Sprite SpriteNeatline { get { EnsureTextures(); return _spriteNeatline; } }

        public static Texture2D TexNeatlineVert { get { EnsureTextures(); return _texNeatlineVert; } }
        public static Sprite SpriteNeatlineVert { get { EnsureTextures(); return _spriteNeatlineVert; } }

        public static Texture2D TexGrain { get { EnsureTextures(); return _texGrain; } }
        public static Sprite SpriteGrain { get { EnsureTextures(); return _spriteGrain; } }

        public static Sprite SpriteOrnateFrame { get { EnsureTextures(); return _spriteOrnateFrame; } }
        public static Sprite SpriteScrollPaper { get { EnsureTextures(); return _spriteScrollPaper; } }
        public static Sprite SpriteWhite { get { EnsureTextures(); return _spriteWhite; } }

        public static Texture2D TexPennantRed { get { EnsureTextures(); return _texPennantRed; } }
        public static Texture2D TexPennantGold { get { EnsureTextures(); return _texPennantGold; } }
        public static Texture2D TexPennantGreen { get { EnsureTextures(); return _texPennantGreen; } }
        public static Sprite SpritePennantRed { get { EnsureTextures(); return _spritePennantRed; } }
        public static Sprite SpritePennantGold { get { EnsureTextures(); return _spritePennantGold; } }
        public static Sprite SpritePennantGreen { get { EnsureTextures(); return _spritePennantGreen; } }

        /// <summary>
        /// 确保全部程序化贴图与 Sprite 已生成并缓存；可安全重复调用，亦可应对场景重载后的假空对象。
        /// </summary>
        public static void EnsureTextures()
        {
            if (_texturesReady &&
                _texPanel != null &&
                _texWhite != null &&
                _spriteOrnateFrame != null &&
                _spriteFadingRule != null &&
                _spriteNeatline != null &&
                _spriteNeatlineVert != null &&
                _spriteGrain != null &&
                _texPennantRed != null &&
                _spritePennantRed != null)
            {
                return;
            }

            _texWhite = BuildSolidTexture(4, 4, Color.white);
            _spriteWhite = CreateSprite(_texWhite, Vector4.zero);

            _texPanel = BuildOrnateFrameTexture();
            _spriteOrnateFrame = CreateSprite(_texPanel, new Vector4(6f, 6f, 6f, 6f));

            _texPanel2 = BuildSharpPanelTexture(16, 16, WithAlpha(ColPanel2, 0.94f), ColLine, Hex(0x283B3F, 0.85f));
            _texBgDeep = BuildSharpPanelTexture(8, 8, WithAlpha(ColBgDeep, 0.96f), ColLine, WithAlpha(ColBgDeep, 0.96f));

            _texBtn = BuildSharpPanelTexture(16, 16, Hex(0x0E181A, 0.95f), ColLineBrass, Hex(0x1D2D30, 0.95f));
            _texBtnHover = BuildSharpPanelTexture(16, 16, Hex(0x1C2D30, 0.97f), ColGold, Hex(0x2C4145, 0.97f));
            _texBtnActive = BuildSharpPanelTexture(16, 16, Hex(0x2E2816, 0.98f), ColGold, Hex(0x473D22, 0.98f));
            _texBtnDanger = BuildSharpPanelTexture(16, 16, Hex(0x521C13, 0.97f), ColCinnabarBright, Hex(0x7A2A1C, 0.97f));

            _texScrollPaper = BuildScrollPaperTexture();
            _spriteScrollPaper = CreateSprite(_texScrollPaper, new Vector4(6f, 4f, 6f, 4f));

            _texSealStamp = BuildSealStampTexture();
            _spriteSealStamp = CreateSprite(_texSealStamp, new Vector4(3f, 3f, 3f, 3f));

            _texFadingRule = BuildFadingRuleTexture();
            _spriteFadingRule = CreateSprite(_texFadingRule, Vector4.zero);

            _texNeatline = BuildNeatlineTexture();
            _spriteNeatline = CreateSprite(_texNeatline, Vector4.zero);

            _texNeatlineVert = BuildNeatlineVertTexture();
            _spriteNeatlineVert = CreateSprite(_texNeatlineVert, Vector4.zero);

            _texGrain = BuildPaperGrainTexture();
            _spriteGrain = CreateSprite(_texGrain, Vector4.zero);

            _texPennantRed = BuildPennantTexture(Hex(0x7F2C1D), Hex(0x581C12), ColCinnabarBright, ColGold);
            _texPennantGold = BuildPennantTexture(Hex(0x66501F), Hex(0x473512), ColBrass, Hex(0xE8CA7E));
            _texPennantGreen = BuildPennantTexture(Hex(0x2D5144), Hex(0x1D372E), ColGood, ColGold);
            _spritePennantRed = CreateSprite(_texPennantRed, Vector4.zero);
            _spritePennantGold = CreateSprite(_texPennantGold, Vector4.zero);
            _spritePennantGreen = CreateSprite(_texPennantGreen, Vector4.zero);

            _texturesReady = true;
            // 若贴图因重载重建，强制 IMGUI 样式同步刷新引用
            _guiStylesReady = false;
        }

        // =========================================================================
        // 3. UGUI 原生 ScrollWindow 辅助构造（零外部资源依赖）
        // =========================================================================

        private static Font _cachedUiFont;
        private static Font _cachedDisplayFont;

        /// <summary>
        /// 获取古风北魏楷书展示字体（优先取 AssetBundle 内置含完整中英数字符集的 cjkF ?? cjkP），
        /// 未加载完成时安全回退至 <see cref="ResolveUiFont"/>。
        /// </summary>
        public static Font ResolveDisplayFont()
        {
            if (_cachedDisplayFont != null) return _cachedDisplayFont;

            try
            {
                if (TabletopStageManager.Instance != null)
                {
                    Font cjkPrimary;
                    Font cjkFallback;
                    Font latinPrimary;
                    Font latinFallback;
                    TabletopStageManager.Instance.GetBundledMapFonts(out cjkPrimary, out cjkFallback, out latinPrimary, out latinFallback);
                    Font picked = cjkFallback != null ? cjkFallback : cjkPrimary;
                    if (picked != null)
                    {
                        _cachedDisplayFont = picked;
                        return _cachedDisplayFont;
                    }
                }
            }
            catch
            {
                // 静默回退
            }

            return ResolveUiFont();
        }

        /// <summary>
        /// 获取与 WorldBox 原生 ScrollWindow 一致的 UI 字体，带静态缓存与安全回退。
        /// </summary>
        public static Font ResolveUiFont()
        {
            if (_cachedUiFont != null) return _cachedUiFont;

            try
            {
                ScrollWindow existing = UnityEngine.Object.FindObjectOfType<ScrollWindow>();
                if (existing != null && existing.titleText != null && existing.titleText.font != null)
                {
                    _cachedUiFont = existing.titleText.font;
                    return _cachedUiFont;
                }
            }
            catch
            {
                // 静默回退
            }

            try
            {
                Text anyText = UnityEngine.Object.FindObjectOfType<Text>();
                if (anyText != null && anyText.font != null)
                {
                    _cachedUiFont = anyText.font;
                    return _cachedUiFont;
                }
            }
            catch
            {
                // 静默回退
            }

            _cachedUiFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
            return _cachedUiFont;
        }

        /// <summary>
        /// 添加一条 2px 高的两端透明渐隐金棕分隔线（UGUI Layout 友好）。
        /// </summary>
        public static GameObject CreateFadingRule(Transform parent)
        {
            EnsureTextures();

            GameObject go = new GameObject("WanguoFadingRule", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            if (parent != null) go.transform.SetParent(parent, false);

            Image img = go.GetComponent<Image>();
            img.sprite = _spriteFadingRule;
            img.type = Image.Type.Simple;
            img.color = Color.white;
            img.raycastTarget = false;

            LayoutElement le = go.GetComponent<LayoutElement>();
            le.minHeight = 2f;
            le.preferredHeight = 2f;
            le.flexibleWidth = 1f;
            le.flexibleHeight = 0f;

            return go;
        }

        /// <summary>
        /// 添加一条 4px 高的古舆图铜金/墨底交替刻度线（Tiled 平铺不拉伸）。
        /// </summary>
        public static GameObject CreateNeatline(Transform parent)
        {
            EnsureTextures();

            GameObject go = new GameObject("WanguoNeatline", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            if (parent != null) go.transform.SetParent(parent, false);

            Image img = go.GetComponent<Image>();
            img.sprite = _spriteNeatline;
            img.type = Image.Type.Tiled;
            img.color = Color.white;
            img.raycastTarget = false;

            LayoutElement le = go.GetComponent<LayoutElement>();
            le.minHeight = 4f;
            le.preferredHeight = 4f;
            le.flexibleWidth = 1f;

            return go;
        }

        /// <summary>
        /// 添加一条 4px 宽的竖向古舆图铜金/墨底交替刻度线（Tiled 平铺不拉伸，适合竖向导航条与抽屉边框）。
        /// </summary>
        public static GameObject CreateNeatlineVertical(Transform parent)
        {
            EnsureTextures();

            GameObject go = new GameObject("WanguoNeatlineVert", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            if (parent != null) go.transform.SetParent(parent, false);

            Image img = go.GetComponent<Image>();
            img.sprite = _spriteNeatlineVert;
            img.type = Image.Type.Tiled;
            img.color = Color.white;
            img.raycastTarget = false;

            LayoutElement le = go.GetComponent<LayoutElement>();
            le.minWidth = 4f;
            le.preferredWidth = 4f;
            le.flexibleHeight = 1f;

            return go;
        }

        /// <summary>
        /// 创建应用 <see cref="SpriteOrnateFrame"/> 9-slice 雕花锐角金框的石青内容容器。
        /// </summary>
        public static RectTransform CreateWanguoBox(Transform parent, int pad = 6, float spacing = 4f)
        {
            EnsureTextures();

            GameObject go = new GameObject("WanguoBox", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup), typeof(LayoutElement));
            if (parent != null) go.transform.SetParent(parent, false);

            Image img = go.GetComponent<Image>();
            img.sprite = _spriteOrnateFrame;
            img.type = Image.Type.Sliced;
            img.color = Color.white;
            img.raycastTarget = false;

            VerticalLayoutGroup vlg = go.GetComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(pad, pad, pad, pad);
            vlg.spacing = spacing;
            vlg.childAlignment = TextAnchor.UpperLeft;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            LayoutElement le = go.GetComponent<LayoutElement>();
            le.flexibleWidth = 1f;

            return go.GetComponent<RectTransform>();
        }

        /// <summary>
        /// 创建仿古宣黄卷轴（#CBB88F）+ 右侧朱砂印章（#B5322A）的诏令/战书/起义标题条。
        /// </summary>
        public static RectTransform CreateWanguoScrollBanner(Transform parent, string title, string subtitle)
        {
            EnsureTextures();
            Font uiFont = ResolveUiFont();

            GameObject root = new GameObject("WanguoScrollBanner", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            if (parent != null) root.transform.SetParent(parent, false);

            Image bg = root.GetComponent<Image>();
            bg.sprite = _spriteScrollPaper;
            bg.type = Image.Type.Sliced;
            bg.color = Color.white;
            bg.raycastTarget = false;

            HorizontalLayoutGroup hlg = root.GetComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(9, 8, 4, 4);
            hlg.spacing = 6f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            LayoutElement rootLe = root.GetComponent<LayoutElement>();
            rootLe.minHeight = string.IsNullOrEmpty(subtitle) ? 22f : 28f;
            rootLe.flexibleWidth = 1f;

            // 左侧主副标题纵列
            GameObject col = new GameObject("TextCol", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
            col.transform.SetParent(root.transform, false);

            VerticalLayoutGroup vlg = col.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 1f;
            vlg.childAlignment = TextAnchor.MiddleLeft;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            LayoutElement colLe = col.GetComponent<LayoutElement>();
            colLe.flexibleWidth = 1f;

            CreateBannerText(col.transform, "Title", title ?? string.Empty, uiFont, 8, FontStyle.Bold, ColScrollInk);

            if (!string.IsNullOrEmpty(subtitle))
            {
                CreateBannerText(col.transform, "Subtitle", subtitle, uiFont, 7, FontStyle.Normal, ColScrollMuted);
            }

            // 右侧朱砂印章
            GameObject sealGo = new GameObject("CinnabarSeal", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            sealGo.transform.SetParent(root.transform, false);

            Image sealImg = sealGo.GetComponent<Image>();
            sealImg.sprite = _spriteSealStamp;
            sealImg.type = Image.Type.Sliced;
            sealImg.color = Color.white;
            sealImg.raycastTarget = false;

            LayoutElement sealLe = sealGo.GetComponent<LayoutElement>();
            sealLe.minWidth = 16f;
            sealLe.preferredWidth = 16f;
            sealLe.minHeight = 16f;
            sealLe.preferredHeight = 16f;

            GameObject sealTxtGo = new GameObject("SealChar", typeof(RectTransform), typeof(Text));
            sealTxtGo.transform.SetParent(sealGo.transform, false);
            RectTransform stRt = sealTxtGo.GetComponent<RectTransform>();
            stRt.anchorMin = Vector2.zero;
            stRt.anchorMax = Vector2.one;
            stRt.offsetMin = Vector2.zero;
            stRt.offsetMax = Vector2.zero;

            Text sealTxt = sealTxtGo.GetComponent<Text>();
            sealTxt.font = uiFont;
            sealTxt.text = "\u6555"; // 敕
            sealTxt.fontSize = 8;
            sealTxt.fontStyle = FontStyle.Bold;
            sealTxt.color = Hex(0xF7ECDA);
            sealTxt.alignment = TextAnchor.MiddleCenter;
            sealTxt.horizontalOverflow = HorizontalWrapMode.Overflow;
            sealTxt.verticalOverflow = VerticalWrapMode.Overflow;
            sealTxt.raycastTarget = false;

            return root.GetComponent<RectTransform>();
        }

        private static void CreateBannerText(Transform parent, string name, string content, Font font, int fontSize, FontStyle style, Color color)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Text), typeof(Shadow));
            go.transform.SetParent(parent, false);

            Text t = go.GetComponent<Text>();
            t.font = font;
            t.text = content;
            t.fontSize = fontSize;
            t.fontStyle = style;
            t.color = color;
            t.alignment = TextAnchor.MiddleLeft;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.supportRichText = true;
            t.raycastTarget = false;

            Shadow sh = go.GetComponent<Shadow>();
            sh.effectColor = new Color(1f, 0.96f, 0.85f, 0.36f);
            sh.effectDistance = new Vector2(0.5f, -0.5f);
        }

        // =========================================================================
        // 4. IMGUI 缓存样式与零分配绘制方法（供 CK3LordPlayUI / CK3UprisingAlertUI 使用）
        // =========================================================================

        private static bool _guiStylesReady;
        private static GUISkin _cachedSkin;
        private static Font _cachedBoundDisplayFont;

        private static GUIStyle _panelStyle;
        private static GUIStyle _sectionStyle;
        private static GUIStyle _titleStyle;
        private static GUIStyle _bodyStyle;
        private static GUIStyle _mutedStyle;
        private static GUIStyle _btnStyle;
        private static GUIStyle _btnActiveStyle;
        private static GUIStyle _btnDangerStyle;
        private static GUIStyle _scrollModalStyle;

        private static GUIStyle _pennantLabelStyle;
        private static GUIStyle _warBarLabelStyle;

        private static readonly GUILayoutOption[] OptExpandWidth = new GUILayoutOption[]
        {
            GUILayout.ExpandWidth(true)
        };

        private static readonly GUIContent SharedContent = new GUIContent();
        private static readonly string[] WarscoreLabels = BuildWarscoreLabelTable();

        public static GUIStyle PanelStyle { get { EnsureGuiStyles(); return _panelStyle; } }
        public static GUIStyle SectionStyle { get { EnsureGuiStyles(); return _sectionStyle; } }
        public static GUIStyle TitleStyle { get { EnsureGuiStyles(); return _titleStyle; } }
        public static GUIStyle BodyStyle { get { EnsureGuiStyles(); return _bodyStyle; } }
        public static GUIStyle MutedStyle { get { EnsureGuiStyles(); return _mutedStyle; } }
        public static GUIStyle BtnStyle { get { EnsureGuiStyles(); return _btnStyle; } }
        public static GUIStyle BtnActiveStyle { get { EnsureGuiStyles(); return _btnActiveStyle; } }
        public static GUIStyle BtnDangerStyle { get { EnsureGuiStyles(); return _btnDangerStyle; } }
        public static GUIStyle ScrollModalStyle { get { EnsureGuiStyles(); return _scrollModalStyle; } }

        /// <summary>
        /// 确保全部 IMGUI 样式完成一次性初始化并绑定当前 <see cref="GUI.skin"/>（每帧调用零分配）。
        /// </summary>
        public static void EnsureGuiStyles()
        {
            EnsureTextures();

            GUISkin activeSkin = null;
            try
            {
                activeSkin = GUI.skin;
            }
            catch
            {
                activeSkin = null;
            }

            Font displayFont = ResolveDisplayFont();

            if (_guiStylesReady && _panelStyle != null && _cachedSkin == activeSkin && _cachedBoundDisplayFont == displayFont)
            {
                return;
            }

            _cachedSkin = activeSkin;
            _cachedBoundDisplayFont = displayFont;

            GUIStyle baseBox = activeSkin != null ? activeSkin.box : GUIStyle.none;
            GUIStyle baseLabel = activeSkin != null ? activeSkin.label : GUIStyle.none;
            GUIStyle baseButton = activeSkin != null ? activeSkin.button : GUIStyle.none;

            _panelStyle = new GUIStyle(baseBox);
            _panelStyle.normal.background = _texPanel;
            _panelStyle.normal.textColor = ColFg;
            _panelStyle.border = new RectOffset(6, 6, 6, 6);
            _panelStyle.padding = new RectOffset(8, 8, 7, 7);
            _panelStyle.margin = new RectOffset(2, 2, 2, 2);
            _panelStyle.richText = true;

            _sectionStyle = new GUIStyle(baseBox);
            _sectionStyle.normal.background = _texPanel2;
            _sectionStyle.normal.textColor = ColFg;
            _sectionStyle.border = new RectOffset(2, 2, 2, 2);
            _sectionStyle.padding = new RectOffset(6, 6, 5, 5);
            _sectionStyle.margin = new RectOffset(1, 1, 2, 2);
            _sectionStyle.richText = true;

            _titleStyle = new GUIStyle(baseLabel);
            if (displayFont != null) _titleStyle.font = displayFont;
            _titleStyle.normal.textColor = ColGold;
            _titleStyle.fontSize = 13;
            _titleStyle.fontStyle = FontStyle.Bold;
            _titleStyle.wordWrap = true;
            _titleStyle.richText = true;
            _titleStyle.padding = new RectOffset(1, 1, 1, 1);

            _bodyStyle = new GUIStyle(baseLabel);
            _bodyStyle.normal.textColor = ColFg;
            _bodyStyle.fontSize = 12;
            _bodyStyle.fontStyle = FontStyle.Normal;
            _bodyStyle.wordWrap = true;
            _bodyStyle.richText = true;
            _bodyStyle.padding = new RectOffset(1, 1, 1, 1);

            _mutedStyle = new GUIStyle(baseLabel);
            _mutedStyle.normal.textColor = ColMuted;
            _mutedStyle.fontSize = 11;
            _mutedStyle.fontStyle = FontStyle.Normal;
            _mutedStyle.wordWrap = true;
            _mutedStyle.richText = true;
            _mutedStyle.padding = new RectOffset(1, 1, 1, 1);

            _btnStyle = new GUIStyle(baseButton);
            _btnStyle.normal.background = _texBtn;
            _btnStyle.hover.background = _texBtnHover;
            _btnStyle.active.background = _texBtnActive;
            _btnStyle.focused.background = _texBtnHover;
            _btnStyle.normal.textColor = ColFg;
            _btnStyle.hover.textColor = ColGold;
            _btnStyle.active.textColor = ColGold;
            _btnStyle.focused.textColor = ColGold;
            _btnStyle.border = new RectOffset(2, 2, 2, 2);
            _btnStyle.padding = new RectOffset(7, 7, 3, 3);
            _btnStyle.margin = new RectOffset(2, 2, 2, 2);
            _btnStyle.fontSize = 11;
            _btnStyle.alignment = TextAnchor.MiddleCenter;
            _btnStyle.richText = true;

            _btnActiveStyle = new GUIStyle(_btnStyle);
            _btnActiveStyle.normal.background = _texBtnActive;
            _btnActiveStyle.hover.background = _texBtnActive;
            _btnActiveStyle.active.background = _texBtnActive;
            _btnActiveStyle.normal.textColor = ColGold;
            _btnActiveStyle.hover.textColor = Hex(0xF6E5B2);
            _btnActiveStyle.active.textColor = Hex(0xF6E5B2);
            _btnActiveStyle.fontStyle = FontStyle.Bold;

            _btnDangerStyle = new GUIStyle(_btnStyle);
            _btnDangerStyle.normal.background = _texBtnDanger;
            _btnDangerStyle.hover.background = _texBtnDanger;
            _btnDangerStyle.active.background = _texBtnDanger;
            _btnDangerStyle.normal.textColor = Hex(0xFCE4DC);
            _btnDangerStyle.hover.textColor = Color.white;
            _btnDangerStyle.active.textColor = Color.white;
            _btnDangerStyle.fontStyle = FontStyle.Bold;

            _scrollModalStyle = new GUIStyle(baseBox);
            if (displayFont != null) _scrollModalStyle.font = displayFont;
            _scrollModalStyle.normal.background = _texScrollPaper;
            _scrollModalStyle.normal.textColor = ColScrollInk;
            _scrollModalStyle.border = new RectOffset(6, 6, 4, 4);
            _scrollModalStyle.padding = new RectOffset(12, 12, 8, 8);
            _scrollModalStyle.margin = new RectOffset(2, 2, 2, 2);
            _scrollModalStyle.wordWrap = true;
            _scrollModalStyle.richText = true;

            _pennantLabelStyle = new GUIStyle(baseLabel);
            _pennantLabelStyle.normal.textColor = Hex(0xFAF2DF);
            _pennantLabelStyle.fontSize = 10;
            _pennantLabelStyle.fontStyle = FontStyle.Bold;
            _pennantLabelStyle.alignment = TextAnchor.MiddleCenter;
            _pennantLabelStyle.clipping = TextClipping.Overflow;
            _pennantLabelStyle.padding = new RectOffset(0, 0, 0, 0);
            _pennantLabelStyle.margin = new RectOffset(0, 0, 0, 0);
            _pennantLabelStyle.richText = true;

            _warBarLabelStyle = new GUIStyle(baseLabel);
            _warBarLabelStyle.normal.textColor = ColFg;
            _warBarLabelStyle.fontSize = 10;
            _warBarLabelStyle.fontStyle = FontStyle.Bold;
            _warBarLabelStyle.alignment = TextAnchor.MiddleCenter;
            _warBarLabelStyle.clipping = TextClipping.Overflow;
            _warBarLabelStyle.padding = new RectOffset(0, 0, 0, 0);
            _warBarLabelStyle.margin = new RectOffset(0, 0, 0, 0);

            _guiStylesReady = true;
        }

        /// <summary>
        /// 在 IMGUI GUILayout 流中绘制一条横向渐隐金棕分隔线（零每帧分配）。
        /// </summary>
        public static void DrawFadingRule(float height = 2f)
        {
            EnsureTextures();
            Rect rect = GUILayoutUtility.GetRect(1f, height, OptExpandWidth);
            if (Event.current != null && Event.current.type == EventType.Repaint)
            {
                GUI.DrawTexture(rect, _texFadingRule, ScaleMode.StretchToFill);
            }
        }

        /// <summary>
        /// 绘制「蓝攻（左） / 金守（右）」对称战分条与中央刻度线（零每帧分配）。
        /// <paramref name="scoreMinus100To100"/> 取值 [-100, +100]：正值偏向攻方（左蓝右推），负值偏向守方（右金左推）。
        /// </summary>
        public static void DrawDualWarscoreBar(Rect rect, int scoreMinus100To100)
        {
            if (rect.width <= 2f || rect.height <= 2f) return;
            EnsureGuiStyles();

            int clamped = scoreMinus100To100;
            if (clamped < -100) clamped = -100;
            else if (clamped > 100) clamped = 100;

            Color prevColor = GUI.color;

            // 外铜框与墨底
            GUI.color = ColLineBrass;
            GUI.DrawTexture(rect, _texWhite);

            Rect inner = new Rect(rect.x + 1f, rect.y + 1f, rect.width - 2f, rect.height - 2f);
            GUI.color = ColBgDeep;
            GUI.DrawTexture(inner, _texWhite);

            float t = (clamped + 100) * 0.005f; // 0.0 (-100) .. 0.5 (0) .. 1.0 (+100)
            float splitW = Mathf.Round(inner.width * t);
            float rightW = inner.width - splitW;

            // 左侧攻方靛蓝
            if (splitW > 0f)
            {
                Rect blueRect = new Rect(inner.x, inner.y, splitW, inner.height);
                GUI.color = ColWarBlue;
                GUI.DrawTexture(blueRect, _texWhite);

                if (inner.height >= 4f)
                {
                    Rect blueTop = new Rect(inner.x, inner.y, splitW, 1f);
                    GUI.color = ColWarBlueHighlight;
                    GUI.DrawTexture(blueTop, _texWhite);
                }
            }

            // 右侧守方铜金
            if (rightW > 0f)
            {
                Rect goldRect = new Rect(inner.x + splitW, inner.y, rightW, inner.height);
                GUI.color = ColWarGold;
                GUI.DrawTexture(goldRect, _texWhite);

                if (inner.height >= 4f)
                {
                    Rect goldTop = new Rect(inner.x + splitW, inner.y, rightW, 1f);
                    GUI.color = ColWarGoldHighlight;
                    GUI.DrawTexture(goldTop, _texWhite);
                }
            }

            // 50% 固定中线刻度
            float centerX = Mathf.Round(inner.x + inner.width * 0.5f);
            GUI.color = WithAlpha(ColFg, 0.55f);
            GUI.DrawTexture(new Rect(centerX, inner.y, 1f, inner.height), _texWhite);

            // 当前战分推进刻标
            float markerX = Mathf.Clamp(inner.x + splitW - 1f, inner.x, inner.xMax - 2f);
            GUI.color = ColFg;
            GUI.DrawTexture(new Rect(markerX, inner.y, 2f, inner.height), _texWhite);

            GUI.color = prevColor;

            // 条高足够时叠加零分配居中战分读数
            if (rect.height >= 12f)
            {
                SharedContent.text = WarscoreLabels[clamped + 100];
                SharedContent.image = null;
                SharedContent.tooltip = string.Empty;
                GUI.Label(rect, SharedContent, _warBarLabelStyle);
            }
        }

        /// <summary>
        /// 绘制燕尾垂旗通知徽标（0=红急 / 1=金缓 / 2=绿喜，零每帧分配）。
        /// </summary>
        public static void DrawPennantBadge(Rect rect, string text, int urgency)
        {
            if (rect.width <= 1f || rect.height <= 1f) return;
            EnsureGuiStyles();

            Texture2D pennantTex;
            if (urgency <= 0)
            {
                pennantTex = _texPennantRed;
            }
            else if (urgency == 1)
            {
                pennantTex = _texPennantGold;
            }
            else
            {
                pennantTex = _texPennantGreen;
            }

            GUI.DrawTexture(rect, pennantTex, ScaleMode.StretchToFill);

            if (!string.IsNullOrEmpty(text))
            {
                // 避开底部 22% 燕尾缺口区域居中显示文字
                Rect labelRect = new Rect(rect.x, rect.y + 1f, rect.width, rect.height * 0.78f);
                SharedContent.text = text;
                SharedContent.image = null;
                SharedContent.tooltip = string.Empty;
                GUI.Label(labelRect, SharedContent, _pennantLabelStyle);
            }
        }

        // =========================================================================
        // 5. 程序化贴图生成器（仅首次执行一次）
        // =========================================================================

        private static Texture2D BuildSolidTexture(int width, int height, Color color)
        {
            Texture2D tex = CreateBlankTexture(width, height, FilterMode.Point, TextureWrapMode.Clamp);
            Color[] pixels = new Color[width * height];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = color;
            }
            tex.SetPixels(pixels);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D BuildSharpPanelTexture(int width, int height, Color fill, Color outerBorder, Color topHighlight)
        {
            Texture2D tex = CreateBlankTexture(width, height, FilterMode.Point, TextureWrapMode.Clamp);
            Color[] pixels = new Color[width * height];

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    bool isOuter = x == 0 || y == 0 || x == width - 1 || y == height - 1;
                    Color c;
                    if (isOuter)
                    {
                        c = outerBorder;
                    }
                    else if (y == height - 2)
                    {
                        c = topHighlight;
                    }
                    else
                    {
                        c = fill;
                    }
                    pixels[y * width + x] = c;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            return tex;
        }

        /// <summary>
        /// 32x32 9-slice（border=6,6,6,6）雕花锐角金框：
        /// 0px 锐角 #121D1F 石青底 + 1px #8A7647 外框 + 四角 5px #D3B26A L形角饰 + 3px 内嵌 #3D3826 细框。
        /// </summary>
        private static Texture2D BuildOrnateFrameTexture()
        {
            const int size = 32;
            Texture2D tex = CreateBlankTexture(size, size, FilterMode.Point, TextureWrapMode.Clamp);
            Color[] pixels = new Color[size * size];

            Color fillTop = Hex(0x162326, 0.96f);
            Color fillBottom = Hex(0x101A1C, 0.96f);
            Color outerBrass = ColBrass;       // #8A7647
            Color cornerGold = ColGold;        // #D3B26A
            Color innerTrim = ColInnerTrim;    // #3D3826

            for (int y = 0; y < size; y++)
            {
                float v = (float)y / (size - 1);
                Color baseFill = Color.Lerp(fillBottom, fillTop, v);

                for (int x = 0; x < size; x++)
                {
                    int dx = x < size - 1 - x ? x : size - 1 - x;
                    int dy = y < size - 1 - y ? y : size - 1 - y;

                    Color c = baseFill;

                    // 1px 外框 #8A7647
                    if (dx == 0 || dy == 0)
                    {
                        c = outerBrass;
                    }

                    // 3px 处内嵌细框 #3D3826
                    if ((dx == 3 && dy >= 3) || (dy == 3 && dx >= 3))
                    {
                        c = innerTrim;
                    }

                    // 四角 5px L 形亮金角饰 #D3B26A（外缘 0..4px + 角内点缀）
                    if ((dx == 0 && dy <= 4) || (dy == 0 && dx <= 4))
                    {
                        c = cornerGold;
                    }
                    else if (dx == 1 && dy == 1)
                    {
                        c = cornerGold;
                    }
                    else if ((dx == 3 && dy == 3) || (dx == 3 && dy == 4) || (dx == 4 && dy == 3))
                    {
                        c = outerBrass;
                    }

                    pixels[y * size + x] = c;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            return tex;
        }

        /// <summary>
        /// 32x32 仿古宣黄卷轴底图：#CBB88F 纸面 + 上下铜金边 + 左右 3px 檀木卷轴杆。
        /// </summary>
        private static Texture2D BuildScrollPaperTexture()
        {
            const int size = 32;
            Texture2D tex = CreateBlankTexture(size, size, FilterMode.Point, TextureWrapMode.Clamp);
            Color[] pixels = new Color[size * size];

            Color paperLight = Hex(0xD3C29B);
            Color paperMid = ColScrollPaper; // #CBB88F
            Color paperEdge = Hex(0xB8A379);
            Color rodDark = Hex(0x3B2413);
            Color rodMid = ColScrollWood;    // #5A3B22
            Color rodHighlight = Hex(0x8B643E);
            Color brassTrim = ColBrass;

            for (int y = 0; y < size; y++)
            {
                float v = (float)y / (size - 1);
                float edgeShade = Mathf.Abs(v - 0.5f) * 2f; // 0 center .. 1 top/bottom
                Color rowPaper = Color.Lerp(paperLight, paperMid, edgeShade * 0.65f);
                if (edgeShade > 0.78f)
                {
                    rowPaper = Color.Lerp(rowPaper, paperEdge, (edgeShade - 0.78f) / 0.22f);
                }

                for (int x = 0; x < size; x++)
                {
                    Color c = rowPaper;

                    // 轻微横向宣纸纤维肌理
                    if ((y & 3) == 1 && x >= 4 && x <= size - 5)
                    {
                        c = Color.Lerp(c, paperEdge, 0.14f);
                    }

                    // 左右檀木轴杆（3px 宽）
                    if (x == 0 || x == size - 1)
                    {
                        c = rodDark;
                    }
                    else if (x == 1 || x == size - 2)
                    {
                        c = rodHighlight;
                    }
                    else if (x == 2 || x == size - 3)
                    {
                        c = rodMid;
                    }
                    else if (x == 3 || x == size - 4)
                    {
                        c = Color.Lerp(paperEdge, rodDark, 0.35f);
                    }
                    else if (y == 0 || y == size - 1)
                    {
                        c = brassTrim;
                    }
                    else if (y == 1 || y == size - 2)
                    {
                        c = Hex(0xA69168);
                    }

                    pixels[y * size + x] = c;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            return tex;
        }

        /// <summary>
        /// 16x16 朱砂方印章底图（#B5322A 实体朱泥印面 + 内留古宣细边）。
        /// </summary>
        private static Texture2D BuildSealStampTexture()
        {
            const int size = 16;
            Texture2D tex = CreateBlankTexture(size, size, FilterMode.Point, TextureWrapMode.Clamp);
            Color[] pixels = new Color[size * size];

            Color sealOuter = Hex(0x94241E);
            Color sealFill = ColSealRed; // #B5322A
            Color sealInnerLine = Hex(0xE8D2AF, 0.85f);

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int dx = x < size - 1 - x ? x : size - 1 - x;
                    int dy = y < size - 1 - y ? y : size - 1 - y;

                    Color c = sealFill;
                    if (dx == 0 || dy == 0)
                    {
                        c = sealOuter;
                    }
                    else if (dx == 1 || dy == 1)
                    {
                        c = sealInnerLine;
                    }
                    pixels[y * size + x] = c;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            return tex;
        }

        /// <summary>
        /// 128x2 渐隐分隔线：两端透明平滑渐隐至中段 #6B5E3C 的 1px 横线，底行带微弱石青刻槽阴影。
        /// </summary>
        private static Texture2D BuildFadingRuleTexture()
        {
            const int width = 128;
            const int height = 2;
            Texture2D tex = CreateBlankTexture(width, height, FilterMode.Bilinear, TextureWrapMode.Clamp);
            Color[] pixels = new Color[width * height];

            const float fadeWidth = 20f;

            for (int x = 0; x < width; x++)
            {
                float distFromEdge = x < (width - 1 - x) ? x : (width - 1 - x);
                float t = Mathf.Clamp01(distFromEdge / fadeWidth);
                float alpha = t * t * (3f - 2f * t); // smoothstep

                // y = 0 为底行微弱凹槽影，y = 1 为顶行 1px 主金棕线 #6B5E3C
                pixels[x] = new Color(ColBgDeep.r, ColBgDeep.g, ColBgDeep.b, alpha * 0.38f);
                pixels[width + x] = new Color(ColRuleGold.r, ColRuleGold.g, ColRuleGold.b, alpha);
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            return tex;
        }

        /// <summary>
        /// 64x4 古舆图刻度边：上下 1px #8A7647 + 中间 2px 交替 16px 铜金 / 16px 墨底。
        /// </summary>
        private static Texture2D BuildNeatlineTexture()
        {
            const int width = 64;
            const int height = 4;
            Texture2D tex = CreateBlankTexture(width, height, FilterMode.Point, TextureWrapMode.Repeat);
            Color[] pixels = new Color[width * height];

            for (int y = 0; y < height; y++)
            {
                bool isBorder = y == 0 || y == height - 1;
                for (int x = 0; x < width; x++)
                {
                    Color c;
                    if (isBorder)
                    {
                        c = ColBrass;
                    }
                    else
                    {
                        bool isGoldBlock = ((x / 16) & 1) == 0;
                        c = isGoldBlock ? ColBrass : ColBgDeep;
                    }
                    pixels[y * width + x] = c;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            return tex;
        }

        /// <summary>
        /// 4x30 竖向古舆图刻度边：左右 1px #8A7647 + 中间 2px 交替 15px 铜金 / 15px 墨底。
        /// </summary>
        private static Texture2D BuildNeatlineVertTexture()
        {
            const int width = 4;
            const int height = 30;
            Texture2D tex = CreateBlankTexture(width, height, FilterMode.Point, TextureWrapMode.Repeat);
            Color[] pixels = new Color[width * height];

            for (int y = 0; y < height; y++)
            {
                bool isGoldBlock = ((y / 15) & 1) == 0;
                for (int x = 0; x < width; x++)
                {
                    bool isBorder = x == 0 || x == width - 1;
                    pixels[y * width + x] = isBorder ? ColBrass : (isGoldBlock ? ColBrass : ColBgDeep);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            return tex;
        }

        /// <summary>
        /// 128x128 程序化石青细纸纹（Repeat 平铺无接缝，叠于面板底面增加古印舆图宣纸肌理）。
        /// </summary>
        private static Texture2D BuildPaperGrainTexture()
        {
            const int size = 128;
            Texture2D tex = CreateBlankTexture(size, size, FilterMode.Bilinear, TextureWrapMode.Repeat);
            Color[] pixels = new Color[size * size];

            for (int y = 0; y < size; y++)
            {
                float rowWeave = ((y & 3) == 0) ? 0.012f : (((y & 3) == 2) ? -0.008f : 0f);
                for (int x = 0; x < size; x++)
                {
                    uint h = (uint)(x * 374761393 + y * 668265263);
                    h = (h ^ (h >> 13)) * 1274126177u;
                    h ^= (h >> 16);
                    float noise = ((h & 255u) / 255f - 0.5f) * 0.045f;
                    float colWeave = ((x & 7) == 0) ? 0.008f : 0f;
                    float delta = noise + rowWeave + colWeave;

                    float r = Mathf.Clamp01(ColPanel.r + delta);
                    float g = Mathf.Clamp01(ColPanel.g + delta * 1.05f);
                    float b = Mathf.Clamp01(ColPanel.b + delta * 1.08f);
                    pixels[y * size + x] = new Color(r, g, b, 1f);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            return tex;
        }

        /// <summary>
        /// 24x30 燕尾垂旗底图（顶部铜金横杆 + 底部 22% 居中 V 形燕尾缺口 + 细镶边）。
        /// </summary>
        private static Texture2D BuildPennantTexture(Color topFill, Color bottomFill, Color edgeHighlight, Color topRodGold)
        {
            const int width = 24;
            const int height = 30;
            Texture2D tex = CreateBlankTexture(width, height, FilterMode.Bilinear, TextureWrapMode.Clamp);
            Color[] pixels = new Color[width * height];

            float halfW = (width - 1) * 0.5f;
            float notchPeakY = height * 0.22f;

            for (int y = 0; y < height; y++)
            {
                float v = (float)y / (height - 1); // 0=bottom, 1=top
                Color bodyCol = Color.Lerp(bottomFill, topFill, v);

                for (int x = 0; x < width; x++)
                {
                    float normDistFromCenter = Mathf.Abs(x - halfW) / halfW; // 0 center .. 1 side edge
                    float notchY = (1f - normDistFromCenter) * notchPeakY;
                    float distAboveNotch = y - notchY;

                    if (distAboveNotch <= -0.5f)
                    {
                        pixels[y * width + x] = Color.clear;
                        continue;
                    }

                    float alpha = Mathf.Clamp01(distAboveNotch + 0.5f);
                    Color c = bodyCol;

                    // 顶部 2px 铜金悬杆
                    if (y >= height - 2)
                    {
                        c = topRodGold;
                    }
                    // 左右边线及燕尾斜边 1px 亮镶边
                    else if (x == 0 || x == width - 1 || distAboveNotch < 1.15f)
                    {
                        c = edgeHighlight;
                    }
                    // 内嵌 1px 暗金缝线（距边 2px）
                    else if (x == 2 || x == width - 3)
                    {
                        c = Color.Lerp(bodyCol, topRodGold, 0.28f);
                    }

                    c.a = alpha;
                    pixels[y * width + x] = c;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D CreateBlankTexture(int width, int height, FilterMode filterMode, TextureWrapMode wrapMode)
        {
            Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.filterMode = filterMode;
            tex.wrapMode = wrapMode;
            return tex;
        }

        private static Sprite CreateSprite(Texture2D tex, Vector4 border)
        {
            if (tex == null) return null;
            // WorldBox ScrollWindow Canvas uses m_ReferencePixelsPerUnit = 1 (same as windowInnerSliced.asset m_PixelsToUnits = 1).
            // Using pixelsPerUnit = 1f guarantees 1:1 crisp 9-slice corners and low-quad Tiled neatlines without 100x shrinkage.
            Sprite sp = Sprite.Create(
                tex,
                new Rect(0f, 0f, tex.width, tex.height),
                new Vector2(0.5f, 0.5f),
                1f,
                0u,
                SpriteMeshType.FullRect,
                border);
            sp.hideFlags = HideFlags.HideAndDontSave;
            return sp;
        }

        private static Color Hex(int rgb, float alpha = 1f)
        {
            return new Color(
                ((rgb >> 16) & 0xFF) / 255f,
                ((rgb >> 8) & 0xFF) / 255f,
                (rgb & 0xFF) / 255f,
                alpha);
        }

        private static Color WithAlpha(Color c, float alpha)
        {
            return new Color(c.r, c.g, c.b, alpha);
        }

        private static string[] BuildWarscoreLabelTable()
        {
            string[] table = new string[201];
            for (int score = -100; score <= 100; score++)
            {
                if (score > 0)
                {
                    table[score + 100] = "+" + score.ToString() + "%";
                }
                else
                {
                    table[score + 100] = score.ToString() + "%";
                }
            }
            return table;
        }
    }
}
