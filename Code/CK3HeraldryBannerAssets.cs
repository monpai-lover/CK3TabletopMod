using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace CK3TabletopMod
{
    /// <summary>
    /// 100% 原创程序化多层城景横幅（8 大建筑体系 256x64）与 12 款可染色中世纪纹章盾徽（64x64）。
    /// 所有贴图与 Sprite 均采用 <c>pixelsPerUnit = 1f</c>（对齐 WorldBox 原生 CanvasWindows）并带上限缓存，
    /// 运行期零每帧 GC，供 UGUI 原生窗与 IMGUI 面板直接复用。
    /// </summary>
    public static class CK3HeraldryBannerAssets
    {
        public const int ArchChinese = 0;
        public const int ArchJapanese = 1;
        public const int ArchKhmer = 2;
        public const int ArchWestern = 3;
        public const int ArchByzantine = 4;
        public const int ArchPersian = 5;
        public const int ArchIndian = 6;
        public const int ArchSteppe = 7;

        public const int EmblemCount = 12;

        private const int PanoramaWidth = 256;
        private const int PanoramaHeight = 64;
        private const int MaxPanoramaCache = 32;

        private const int CrestSize = 64;
        private const int MaxCrestCache = 64;

        private sealed class CachedAsset
        {
            public Texture2D Tex;
            public Sprite Sprite;
        }

        private static readonly Dictionary<long, CachedAsset> PanoramaCache = new Dictionary<long, CachedAsset>(MaxPanoramaCache);
        private static readonly Queue<long> PanoramaOrder = new Queue<long>(MaxPanoramaCache);

        private static readonly Dictionary<long, CachedAsset> CrestCache = new Dictionary<long, CachedAsset>(MaxCrestCache);
        private static readonly Queue<long> CrestOrder = new Queue<long>(MaxCrestCache);

        private static Texture2D _fallbackSealTex;
        private static Sprite _fallbackSealSprite;

        // =========================================================================
        // 1. 公开核心接口（城景横幅 / 纹章盾徽 / UGUI Hero Banner / IMGUI 零GC绘制）
        // =========================================================================

        /// <summary>
        /// 获取指定建筑体系（0..7）的多层古风城景横幅 Sprite（256x64，带 32 槽上限缓存）。
        /// </summary>
        public static Sprite GetArchPanoramaSprite(int archStyle, Color primaryTint, Color secondaryTint)
        {
            int style = ((archStyle % 8) + 8) % 8;
            long key = BuildPanoramaKey(style, primaryTint, secondaryTint);

            CachedAsset cached;
            if (PanoramaCache.TryGetValue(key, out cached) && cached != null && cached.Tex != null && cached.Sprite != null)
            {
                return cached.Sprite;
            }

            if (PanoramaCache.Count >= MaxPanoramaCache)
            {
                EvictOldest(PanoramaCache, PanoramaOrder);
            }

            Texture2D tex = BuildPanoramaTexture(style, primaryTint, secondaryTint);
            Sprite sp = CreatePixelSprite(tex);
            cached = new CachedAsset { Tex = tex, Sprite = sp };
            PanoramaCache[key] = cached;
            PanoramaOrder.Enqueue(key);
            return sp;
        }

        /// <summary>
        /// 获取王国确定性 12 款纹章盾徽 Sprite（64x64，按王国主/副色动态着色并勾铜金盾边）。
        /// </summary>
        public static Sprite GetKingdomCrestSprite(Kingdom k)
        {
            CachedAsset asset = GetOrCreateKingdomCrestAsset(k);
            return asset != null ? asset.Sprite : null;
        }

        /// <summary>
        /// 获取王国确定性 12 款纹章盾徽 Texture2D（64x64，零每帧分配）。
        /// </summary>
        public static Texture2D GetKingdomCrestTexture(Kingdom k)
        {
            CachedAsset asset = GetOrCreateKingdomCrestAsset(k);
            return asset != null ? asset.Tex : null;
        }

        /// <summary>
        /// 在 IMGUI 中零分配直接绘制王国纹章盾徽。
        /// </summary>
        public static void DrawHeraldryCrestIMGUI(Rect rect, Kingdom k)
        {
            if (rect.width <= 1f || rect.height <= 1f) return;
            Texture2D tex = GetKingdomCrestTexture(k);
            if (tex == null) return;
            GUI.DrawTexture(rect, tex, ScaleMode.ScaleToFit, true);
        }

        /// <summary>
        /// 创建 UGUI「多层城景横幅 + 左侧纹章盾徽 + 泥金素绢标题 + 右侧朱砂印」王国主横幅。
        /// </summary>
        public static RectTransform CreateRealmHeroBanner(Transform parent, Kingdom k, string title, string subtitle)
        {
            CK3WanguoTheme.EnsureTextures();
            EnsureSealSprite();

            Color primary;
            Color secondary;
            ResolveKingdomPalette(k, out primary, out secondary);
            int archStyle = ResolveArchStyle(k);

            Sprite panoSprite = GetArchPanoramaSprite(archStyle, primary, secondary);
            Sprite crestSprite = GetKingdomCrestSprite(k);
            Font uiFont = CK3WanguoTheme.ResolveUiFont();

            GameObject root = new GameObject("RealmHeroBanner", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            if (parent != null) root.transform.SetParent(parent, false);

            Image bg = root.GetComponent<Image>();
            bg.sprite = panoSprite;
            bg.type = Image.Type.Simple;
            bg.color = Color.white;
            bg.raycastTarget = false;

            LayoutElement rootLe = root.GetComponent<LayoutElement>();
            rootLe.minHeight = 46f;
            rootLe.preferredHeight = 46f;
            rootLe.flexibleWidth = 1f;

            HorizontalLayoutGroup hlg = root.GetComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(7, 7, 5, 5);
            hlg.spacing = 6f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            // 左侧：64x64 王国纹章盾徽
            if (crestSprite != null)
            {
                GameObject crestGo = new GameObject("HeraldryCrest", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
                crestGo.transform.SetParent(root.transform, false);
                Image cImg = crestGo.GetComponent<Image>();
                cImg.sprite = crestSprite;
                cImg.preserveAspect = true;
                cImg.color = Color.white;
                cImg.raycastTarget = false;

                LayoutElement cLe = crestGo.GetComponent<LayoutElement>();
                cLe.minWidth = 34f;
                cLe.preferredWidth = 34f;
                cLe.minHeight = 34f;
                cLe.preferredHeight = 34f;
            }

            // 中部：深墨衬底 + 泥金主标题 + 素绢副标题
            GameObject textPanel = new GameObject("TitleBackdrop", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup), typeof(LayoutElement));
            textPanel.transform.SetParent(root.transform, false);

            Image tpBg = textPanel.GetComponent<Image>();
            tpBg.sprite = CK3WanguoTheme.SpriteWhite;
            tpBg.color = new Color(0.047f, 0.078f, 0.082f, 0.62f);
            tpBg.raycastTarget = false;

            VerticalLayoutGroup vlg = textPanel.GetComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(5, 5, 3, 3);
            vlg.spacing = 1f;
            vlg.childAlignment = TextAnchor.MiddleLeft;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            LayoutElement tpLe = textPanel.GetComponent<LayoutElement>();
            tpLe.flexibleWidth = 1f;

            CreateHeroText(textPanel.transform, "HeroTitle", title ?? string.Empty, uiFont, 9, FontStyle.Bold, CK3WanguoTheme.ColGold);
            if (!string.IsNullOrEmpty(subtitle))
            {
                CreateHeroText(textPanel.transform, "HeroSub", subtitle, uiFont, 7, FontStyle.Normal, CK3WanguoTheme.ColFg);
            }

            // 右侧：朱砂印
            GameObject sealGo = new GameObject("HeroSeal", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            sealGo.transform.SetParent(root.transform, false);

            Image sealImg = sealGo.GetComponent<Image>();
            sealImg.sprite = _fallbackSealSprite;
            sealImg.type = Image.Type.Simple;
            sealImg.color = Color.white;
            sealImg.raycastTarget = false;

            LayoutElement sealLe = sealGo.GetComponent<LayoutElement>();
            sealLe.minWidth = 17f;
            sealLe.preferredWidth = 17f;
            sealLe.minHeight = 17f;
            sealLe.preferredHeight = 17f;

            GameObject sealCharGo = new GameObject("SealText", typeof(RectTransform), typeof(Text));
            sealCharGo.transform.SetParent(sealGo.transform, false);
            RectTransform scRt = sealCharGo.GetComponent<RectTransform>();
            scRt.anchorMin = Vector2.zero;
            scRt.anchorMax = Vector2.one;
            scRt.offsetMin = Vector2.zero;
            scRt.offsetMax = Vector2.zero;

            Text sealTxt = sealCharGo.GetComponent<Text>();
            sealTxt.font = uiFont;
            sealTxt.text = "\u5370"; // 印
            sealTxt.fontSize = 8;
            sealTxt.fontStyle = FontStyle.Bold;
            sealTxt.color = new Color(0.98f, 0.93f, 0.84f, 1f);
            sealTxt.alignment = TextAnchor.MiddleCenter;
            sealTxt.horizontalOverflow = HorizontalWrapMode.Overflow;
            sealTxt.verticalOverflow = VerticalWrapMode.Overflow;
            sealTxt.raycastTarget = false;

            return root.GetComponent<RectTransform>();
        }

        /// <summary>
        /// 结合王国政体与首都地理坐标确定所属 8 大建筑体系索引（0..7）。
        /// </summary>
        public static int ResolveArchStyle(Kingdom k)
        {
            if (k == null || !k.isAlive()) return ArchChinese;

            KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
            if (info != null)
            {
                if (info.Gov == CK3InstitutionSystem.GovNomad) return ArchSteppe;
                if (info.Gov == CK3InstitutionSystem.GovCelestial) return ArchChinese;
            }

            if (k.capital != null && k.capital.isAlive() && MapBox.width > 0 && MapBox.height > 0)
            {
                float nx = k.capital.city_center.x / (float)MapBox.width;
                float ny = k.capital.city_center.y / (float)MapBox.height;

                if (nx >= 0.84f && ny >= 0.34f && ny <= 0.68f) return ArchJapanese;
                if (nx >= 0.68f && ny >= 0.36f && ny <= 0.72f) return ArchChinese;
                if (nx >= 0.68f && ny < 0.36f) return ArchKhmer;
                if (nx >= 0.52f && nx < 0.68f && ny < 0.44f) return ArchIndian;
                if (ny >= 0.64f && nx >= 0.36f) return ArchSteppe;
                if (nx >= 0.38f && nx < 0.58f && ny >= 0.25f && ny < 0.56f) return ArchPersian;
                if (nx >= 0.28f && nx < 0.44f && ny >= 0.42f && ny < 0.64f) return ArchByzantine;
                if (nx < 0.34f && ny >= 0.44f) return ArchWestern;
            }

            if (info != null)
            {
                if (info.Gov == CK3InstitutionSystem.GovAdministrative) return ArchByzantine;
                if (info.Gov == CK3InstitutionSystem.GovClan) return ArchPersian;
                if (info.Gov == CK3InstitutionSystem.GovFeudal) return ArchWestern;
            }

            long seed = k.id >= 0L ? k.id : -k.id;
            return (int)(seed % 8L);
        }

        // =========================================================================
        // 2. 8 大建筑体系多层城景横幅光栅化器 (256 x 64)
        // =========================================================================

        private static Texture2D BuildPanoramaTexture(int archStyle, Color primaryTint, Color secondaryTint)
        {
            const int w = PanoramaWidth;
            const int h = PanoramaHeight;
            Color[] px = new Color[w * h];

            // 调和石青古风底色与王国主/副色，避免高饱和刺眼
            Color skyTop = Color.Lerp(new Color(0.06f, 0.11f, 0.13f, 1f), primaryTint * 0.42f, 0.24f);
            Color skyMid = Color.Lerp(new Color(0.11f, 0.18f, 0.20f, 1f), primaryTint * 0.55f, 0.20f);
            Color skyHorizon = Color.Lerp(new Color(0.24f, 0.26f, 0.21f, 1f), secondaryTint * 0.65f, 0.30f);

            Color farMountain = Color.Lerp(new Color(0.11f, 0.17f, 0.18f, 1f), primaryTint * 0.32f, 0.18f);
            Color midMountain = Color.Lerp(new Color(0.08f, 0.13f, 0.14f, 1f), primaryTint * 0.24f, 0.15f);
            Color bldgDark = new Color(0.055f, 0.086f, 0.095f, 1f);
            Color bldgRim = Color.Lerp(CK3WanguoTheme.ColBrass, secondaryTint, 0.35f);
            Color windowGlow = new Color(0.92f, 0.78f, 0.44f, 1f);
            Color parapetCol = new Color(0.045f, 0.070f, 0.076f, 1f);

            // 层 1：天色渐变 + 远空日轮/月晕
            float sunX = 198f;
            float sunY = 47f;
            for (int y = 0; y < h; y++)
            {
                float v = (float)y / (h - 1);
                Color rowSky = v < 0.45f
                    ? Color.Lerp(skyHorizon, skyMid, v / 0.45f)
                    : Color.Lerp(skyMid, skyTop, (v - 0.45f) / 0.55f);

                for (int x = 0; x < w; x++)
                {
                    float dx = x - sunX;
                    float dy = y - sunY;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    Color c = rowSky;
                    if (d < 16f)
                    {
                        float halo = 1f - d / 16f;
                        c = Color.Lerp(c, new Color(0.86f, 0.74f, 0.46f, 1f), halo * halo * 0.36f);
                        if (d < 5.2f)
                        {
                            c = Color.Lerp(c, new Color(0.95f, 0.87f, 0.64f, 1f), 0.55f);
                        }
                    }
                    px[y * w + x] = c;
                }
            }

            // 层 2：远山叠嶂（双层山脊 + 雾霭过渡）
            float phase = archStyle * 1.13f;
            for (int x = 0; x < w; x++)
            {
                float u = (float)x / w;
                float farH = 22f + Mathf.Sin(u * 6.2f + phase) * 8f + Mathf.Sin(u * 15.5f + phase * 1.7f) * 3.5f;
                if (archStyle == ArchJapanese)
                {
                    // 富士山优雅锥形远峰
                    float fujiDist = Mathf.Abs(x - 196f);
                    float fujiH = Mathf.Max(0f, 46f - fujiDist * 0.52f);
                    if (fujiH > farH) farH = fujiH;
                }
                else if (archStyle == ArchSteppe)
                {
                    farH = 16f + Mathf.Sin(u * 5.0f + phase) * 3.5f;
                }

                float midH = 15f + Mathf.Sin(u * 9.3f + phase + 2.1f) * 5.5f + Mathf.Cos(u * 19.0f) * 2.0f;
                if (archStyle == ArchSteppe) midH = 11f + Mathf.Sin(u * 7.2f + 1f) * 2.2f;

                int farY = Mathf.Clamp((int)farH, 6, h - 6);
                int midY = Mathf.Clamp((int)midH, 5, h - 10);

                for (int y = 0; y <= farY; y++)
                {
                    float mist = Mathf.Clamp01((float)(farY - y) / 14f);
                    Color mc = Color.Lerp(farMountain, skyHorizon, mist * 0.18f);
                    if (archStyle == ArchJapanese && y > 37 && Mathf.Abs(x - 196) < 16)
                    {
                        mc = Color.Lerp(mc, new Color(0.84f, 0.86f, 0.84f, 1f), 0.52f); // 富士雪冠
                    }
                    px[y * w + x] = mc;
                }
                for (int y = 0; y <= midY; y++)
                {
                    px[y * w + x] = midMountain;
                }
            }

            // 层 3：8 大建筑体系特征天际线剪影
            DrawArchitectureSkyline(px, w, h, archStyle, bldgDark, bldgRim, windowGlow);

            // 层 4：近景城堞女墙（底部 y = 1..8）
            for (int x = 1; x < w - 1; x++)
            {
                bool merlon = ((x / 6) & 1) == 0;
                int topY = merlon ? 7 : 5;
                for (int y = 1; y <= topY; y++)
                {
                    px[y * w + x] = (y == topY) ? Color.Lerp(parapetCol, bldgRim, 0.40f) : parapetCol;
                }
            }

            // 层 5：铜金舆图细框与四角 L 亮金饰
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int dx = x < w - 1 - x ? x : w - 1 - x;
                    int dy = y < h - 1 - y ? y : h - 1 - y;

                    if (dx == 0 || dy == 0)
                    {
                        px[y * w + x] = (dx <= 4 && dy <= 4) ? CK3WanguoTheme.ColGold : CK3WanguoTheme.ColBrass;
                    }
                    else if ((dx == 2 && dy >= 2) || (dy == 2 && dx >= 2))
                    {
                        px[y * w + x] = Color.Lerp(px[y * w + x], CK3WanguoTheme.ColInnerTrim, 0.85f);
                    }
                }
            }

            Texture2D tex = CreateBlankTexture(w, h, FilterMode.Point, TextureWrapMode.Clamp);
            tex.SetPixels(px);
            tex.Apply(false, false);
            return tex;
        }

        private static void DrawArchitectureSkyline(Color[] px, int w, int h, int style, Color body, Color rim, Color glow)
        {
            switch (style)
            {
                case ArchChinese:
                    // 左侧阙楼 + 中央三重飞檐宫阙 + 右侧重檐宝塔
                    DrawPagodaTier(px, w, h, 86, 8, 22, 10, body, rim, glow);
                    DrawPagodaTier(px, w, h, 146, 8, 52, 13, body, rim, glow);
                    DrawPagodaTier(px, w, h, 146, 21, 38, 11, body, rim, glow);
                    DrawPagodaTier(px, w, h, 146, 32, 24, 9, body, rim, glow);
                    DrawRect(px, w, h, 144, 41, 4, 4, rim); // 宝顶
                    // 右侧五层宝塔
                    for (int t = 0; t < 4; t++)
                    {
                        DrawPagodaTier(px, w, h, 214, 8 + t * 8, 20 - t * 3, 8, body, rim, glow);
                    }
                    DrawRect(px, w, h, 213, 40, 2, 7, rim);
                    break;

                case ArchJapanese:
                    // 石垣基座 + 五重天守阁 + 前景鸟居
                    DrawTrapezoid(px, w, h, 136, 8, 44, 34, 10, body, rim);
                    DrawPagodaTier(px, w, h, 136, 18, 36, 9, body, rim, glow);
                    DrawPagodaTier(px, w, h, 136, 27, 26, 8, body, rim, glow);
                    DrawPagodaTier(px, w, h, 136, 35, 16, 7, body, rim, glow);
                    // 右侧经典鸟居剪影
                    DrawRect(px, w, h, 200, 8, 3, 21, body);
                    DrawRect(px, w, h, 220, 8, 3, 21, body);
                    DrawRect(px, w, h, 195, 27, 33, 3, rim);
                    DrawRect(px, w, h, 198, 22, 27, 2, body);
                    break;

                case ArchKhmer:
                    // 吴哥阶梯台基 + 五座莲苞尖塔（中塔最高）
                    DrawRect(px, w, h, 96, 8, 116, 9, body);
                    DrawRect(px, w, h, 96, 17, 116, 1, rim);
                    DrawLotusTower(px, w, h, 112, 17, 14, 18, body, rim, glow);
                    DrawLotusTower(px, w, h, 134, 17, 16, 25, body, rim, glow);
                    DrawLotusTower(px, w, h, 156, 17, 20, 34, body, rim, glow);
                    DrawLotusTower(px, w, h, 178, 17, 16, 25, body, rim, glow);
                    DrawLotusTower(px, w, h, 198, 17, 14, 18, body, rim, glow);
                    break;

                case ArchWestern:
                    // 西欧哥特主堡 + 尖顶教堂 + 双守望塔
                    DrawRect(px, w, h, 104, 8, 18, 22, body);
                    DrawSpire(px, w, h, 113, 30, 11, 14, body, rim);
                    DrawRect(px, w, h, 122, 8, 52, 18, body);
                    DrawRect(px, w, h, 140, 8, 18, 29, body);
                    DrawSpire(px, w, h, 149, 37, 10, 17, body, rim);
                    DrawRect(px, w, h, 174, 8, 18, 24, body);
                    DrawSpire(px, w, h, 183, 32, 10, 14, body, rim);
                    DrawRect(px, w, h, 208, 8, 14, 18, body);
                    DrawSpire(px, w, h, 215, 26, 8, 13, body, rim);
                    DrawWindowRow(px, w, h, 127, 16, 42, 8, glow);
                    DrawWindowRow(px, w, h, 145, 28, 8, 6, glow);
                    break;

                case ArchByzantine:
                    // 圣索菲亚式巨型主穹顶 + 两侧半穹顶 + 四座高塔
                    DrawRect(px, w, h, 112, 8, 88, 17, body);
                    DrawDome(px, w, h, 156, 25, 22, 18, body, rim);
                    DrawDome(px, w, h, 129, 25, 13, 11, body, rim);
                    DrawDome(px, w, h, 183, 25, 13, 11, body, rim);
                    DrawMinaret(px, w, h, 104, 8, 5, 36, body, rim);
                    DrawMinaret(px, w, h, 206, 8, 5, 36, body, rim);
                    DrawWindowRow(px, w, h, 120, 15, 72, 9, glow);
                    break;

                case ArchPersian:
                    // 波斯洋葱穹顶清真寺 + 拱门伊万 + 细长双宣礼塔
                    DrawRect(px, w, h, 118, 8, 76, 16, body);
                    DrawOnionDome(px, w, h, 156, 24, 18, 21, body, rim);
                    DrawOnionDome(px, w, h, 128, 24, 10, 12, body, rim);
                    DrawOnionDome(px, w, h, 184, 24, 10, 12, body, rim);
                    DrawMinaret(px, w, h, 106, 8, 4, 41, body, rim);
                    DrawMinaret(px, w, h, 204, 8, 4, 41, body, rim);
                    DrawWindowRow(px, w, h, 126, 14, 60, 10, glow);
                    break;

                case ArchIndian:
                    // 印度阶梯悉卡罗神庙 + 两侧佛塔
                    DrawRect(px, w, h, 104, 8, 106, 11, body);
                    DrawSteppedTemple(px, w, h, 156, 19, 32, 31, body, rim, glow);
                    DrawSteppedTemple(px, w, h, 118, 19, 18, 19, body, rim, glow);
                    DrawSteppedTemple(px, w, h, 194, 19, 18, 19, body, rim, glow);
                    break;

                case ArchSteppe:
                default:
                    // 汗王金顶大毡帐 + 两侧蒙古包 + 旌旗长矛
                    DrawYurt(px, w, h, 106, 8, 22, 13, body, rim, glow);
                    DrawYurt(px, w, h, 154, 8, 36, 20, body, rim, glow);
                    DrawYurt(px, w, h, 204, 8, 24, 14, body, rim, glow);
                    // 汗庭大纛旌旗
                    DrawRect(px, w, h, 130, 8, 2, 34, rim);
                    DrawRect(px, w, h, 132, 34, 11, 6, rim);
                    DrawRect(px, w, h, 178, 8, 2, 32, rim);
                    DrawRect(px, w, h, 180, 32, 10, 5, rim);
                    break;
            }
        }

        private static void DrawPagodaTier(Color[] px, int w, int h, int cx, int baseY, int width, int height, Color body, Color rim, Color glow)
        {
            int bodyW = Math.Max(4, (width * 7) / 10);
            int bodyH = Math.Max(3, height - 4);
            DrawRect(px, w, h, cx - bodyW / 2, baseY, bodyW, bodyH, body);
            DrawWindowRow(px, w, h, cx - bodyW / 2 + 2, baseY + bodyH / 2, Math.Max(1, bodyW - 4), 6, glow);

            // 飞檐屋顶（两侧微翘）
            int roofY = baseY + bodyH;
            for (int dy = 0; dy < 5; dy++)
            {
                int halfSpan = width / 2 - dy * (width / 10);
                if (halfSpan < 2) halfSpan = 2;
                for (int x = cx - halfSpan; x <= cx + halfSpan; x++)
                {
                    int lift = (dy == 0 && Math.Abs(x - cx) >= halfSpan - 2) ? 1 : 0;
                    int py = roofY + dy + lift;
                    if (x > 1 && x < w - 1 && py > 1 && py < h - 1)
                    {
                        bool isEdge = dy == 0 || dy == 4 || Math.Abs(x - cx) == halfSpan;
                        px[py * w + x] = isEdge ? rim : body;
                    }
                }
            }
        }

        private static void DrawTrapezoid(Color[] px, int w, int h, int cx, int baseY, int botW, int topW, int height, Color body, Color rim)
        {
            for (int dy = 0; dy < height; dy++)
            {
                float t = height > 1 ? (float)dy / (height - 1) : 1f;
                int half = (int)(Mathf.Lerp(botW, topW, t) * 0.5f);
                int py = baseY + dy;
                if (py <= 0 || py >= h - 1) continue;
                for (int x = cx - half; x <= cx + half; x++)
                {
                    if (x <= 0 || x >= w - 1) continue;
                    px[py * w + x] = (dy == height - 1 || x == cx - half || x == cx + half) ? rim : body;
                }
            }
        }

        private static void DrawLotusTower(Color[] px, int w, int h, int cx, int baseY, int baseW, int height, Color body, Color rim, Color glow)
        {
            for (int dy = 0; dy < height; dy++)
            {
                float t = (float)dy / Math.Max(1, height - 1);
                float profile = Mathf.Pow(1f - t, 0.65f);
                float stepRipple = ((dy % 4) == 0) ? 1.15f : 1.0f;
                int half = Math.Max(1, (int)(baseW * 0.5f * profile * stepRipple));
                int py = baseY + dy;
                if (py <= 0 || py >= h - 1) continue;
                for (int x = cx - half; x <= cx + half; x++)
                {
                    if (x <= 0 || x >= w - 1) continue;
                    bool isRim = (x == cx - half || x == cx + half || dy == height - 1);
                    px[py * w + x] = isRim ? rim : body;
                }
            }
            if (baseY + 4 < h - 1 && cx > 1 && cx < w - 1)
            {
                px[(baseY + 4) * w + cx] = glow;
            }
        }

        private static void DrawSpire(Color[] px, int w, int h, int cx, int baseY, int halfW, int height, Color body, Color rim)
        {
            for (int dy = 0; dy < height; dy++)
            {
                float t = (float)dy / Math.Max(1, height - 1);
                int half = Math.Max(0, (int)(halfW * (1f - t)));
                int py = baseY + dy;
                if (py <= 0 || py >= h - 1) continue;
                for (int x = cx - half; x <= cx + half; x++)
                {
                    if (x <= 0 || x >= w - 1) continue;
                    px[py * w + x] = (x == cx - half || x == cx + half || dy == height - 1) ? rim : body;
                }
            }
        }

        private static void DrawDome(Color[] px, int w, int h, int cx, int baseY, int rx, int ry, Color body, Color rim)
        {
            for (int dy = 0; dy <= ry; dy++)
            {
                float ny = (float)dy / Math.Max(1, ry);
                float span = Mathf.Sqrt(Mathf.Max(0f, 1f - ny * ny));
                int half = (int)(rx * span);
                int py = baseY + dy;
                if (py <= 0 || py >= h - 1) continue;
                for (int x = cx - half; x <= cx + half; x++)
                {
                    if (x <= 0 || x >= w - 1) continue;
                    px[py * w + x] = (Math.Abs(x - cx) >= half - 1 || dy == ry) ? rim : body;
                }
            }
            DrawRect(px, w, h, cx, baseY + ry, 1, 5, rim);
        }

        private static void DrawOnionDome(Color[] px, int w, int h, int cx, int baseY, int rx, int ry, Color body, Color rim)
        {
            for (int dy = 0; dy <= ry; dy++)
            {
                float t = (float)dy / Math.Max(1, ry);
                float bulge = Mathf.Sin(t * Mathf.PI) * (1f - t * 0.25f);
                if (t < 0.25f) bulge = Mathf.Max(bulge, 0.72f);
                int half = Math.Max(0, (int)(rx * bulge));
                int py = baseY + dy;
                if (py <= 0 || py >= h - 1) continue;
                for (int x = cx - half; x <= cx + half; x++)
                {
                    if (x <= 0 || x >= w - 1) continue;
                    px[py * w + x] = (Math.Abs(x - cx) >= half || dy == ry) ? rim : body;
                }
            }
            DrawRect(px, w, h, cx, baseY + ry, 1, 6, rim);
        }

        private static void DrawMinaret(Color[] px, int w, int h, int cx, int baseY, int width, int height, Color body, Color rim)
        {
            DrawRect(px, w, h, cx - width / 2, baseY, width, height - 6, body);
            DrawRect(px, w, h, cx - width / 2 - 1, baseY + height - 12, width + 2, 2, rim);
            DrawSpire(px, w, h, cx, baseY + height - 6, width / 2 + 1, 7, body, rim);
        }

        private static void DrawSteppedTemple(Color[] px, int w, int h, int cx, int baseY, int baseW, int height, Color body, Color rim, Color glow)
        {
            int tiers = 5;
            int tierH = Math.Max(3, height / tiers);
            for (int t = 0; t < tiers; t++)
            {
                int tw = Math.Max(4, baseW - t * (baseW / (tiers + 1)));
                int ty = baseY + t * tierH;
                DrawRect(px, w, h, cx - tw / 2, ty, tw, tierH, body);
                DrawRect(px, w, h, cx - tw / 2 - 1, ty + tierH - 1, tw + 2, 1, rim);
            }
            DrawDome(px, w, h, cx, baseY + tiers * tierH, 5, 5, body, rim);
            DrawWindowRow(px, w, h, cx - 4, baseY + 3, 9, 4, glow);
        }

        private static void DrawYurt(Color[] px, int w, int h, int cx, int baseY, int width, int height, Color body, Color rim, Color glow)
        {
            int wallH = Math.Max(4, height / 2);
            DrawRect(px, w, h, cx - width / 2, baseY, width, wallH, body);
            DrawDome(px, w, h, cx, baseY + wallH, width / 2, height - wallH, body, rim);
            DrawRect(px, w, h, cx - 2, baseY + 1, 4, 5, Color.Lerp(body, glow, 0.55f));
        }

        private static void DrawRect(Color[] px, int w, int h, int x0, int y0, int rw, int rh, Color col)
        {
            int x1 = Math.Min(w - 2, x0 + rw);
            int y1 = Math.Min(h - 2, y0 + rh);
            int sx = Math.Max(1, x0);
            int sy = Math.Max(1, y0);
            for (int y = sy; y < y1; y++)
            {
                for (int x = sx; x < x1; x++)
                {
                    px[y * w + x] = col;
                }
            }
        }

        private static void DrawWindowRow(Color[] px, int w, int h, int x0, int y, int span, int step, Color glow)
        {
            if (y <= 1 || y >= h - 2 || span <= 0) return;
            for (int x = x0; x < x0 + span; x += step)
            {
                if (x > 1 && x < w - 2)
                {
                    px[y * w + x] = glow;
                    if (y + 1 < h - 2) px[(y + 1) * w + x] = Color.Lerp(glow, CK3WanguoTheme.ColBrass, 0.35f);
                }
            }
        }

        // =========================================================================
        // 3. 12 款可染色中世纪纹章盾徽光栅化器 (64 x 64)
        // =========================================================================

        private static CachedAsset GetOrCreateKingdomCrestAsset(Kingdom k)
        {
            Color primary;
            Color secondary;
            ResolveKingdomPalette(k, out primary, out secondary);

            int emblemIdx = ResolveEmblemIndex(k);
            long key = BuildCrestKey(emblemIdx, primary, secondary);

            CachedAsset cached;
            if (CrestCache.TryGetValue(key, out cached) && cached != null && cached.Tex != null && cached.Sprite != null)
            {
                return cached;
            }

            if (CrestCache.Count >= MaxCrestCache)
            {
                EvictOldest(CrestCache, CrestOrder);
            }

            Texture2D tex = BuildCrestTexture(emblemIdx, primary, secondary);
            Sprite sp = CreatePixelSprite(tex);
            cached = new CachedAsset { Tex = tex, Sprite = sp };
            CrestCache[key] = cached;
            CrestOrder.Enqueue(key);
            return cached;
        }

        private static int ResolveEmblemIndex(Kingdom k)
        {
            if (k == null) return 0;
            long seed = k.id;
            if (k.hasKing() && k.king != null && k.king.hasClan() && k.king.clan != null)
            {
                seed = k.king.clan.id * 31L + k.id;
            }
            if (seed < 0L) seed = -seed;
            return (int)(seed % EmblemCount);
        }

        private static Texture2D BuildCrestTexture(int emblemIdx, Color fieldPrimary, Color chargeTint)
        {
            const int s = CrestSize;
            Color[] px = new Color[s * s];

            Color fieldDark = Color.Lerp(fieldPrimary * 0.62f, CK3WanguoTheme.ColBgDeep, 0.25f);
            fieldDark.a = 1f;
            Color fieldMid = Color.Lerp(fieldPrimary, CK3WanguoTheme.ColPanel2, 0.14f);
            fieldMid.a = 1f;

            // 确保纹章主图与盾面有高对比度（若相近则自动提亮为泥金/素绢白）
            float lumField = fieldMid.r * 0.299f + fieldMid.g * 0.587f + fieldMid.b * 0.114f;
            Color chargeCol = Color.Lerp(chargeTint, lumField > 0.55f ? CK3WanguoTheme.ColBgDeep : CK3WanguoTheme.ColGold, 0.45f);
            chargeCol.a = 1f;
            Color chargeHi = Color.Lerp(chargeCol, new Color(1f, 0.96f, 0.82f, 1f), 0.35f);

            Color rimOuter = CK3WanguoTheme.ColBrass;
            Color rimGold = CK3WanguoTheme.ColGold;
            Color rimShadow = new Color(0.10f, 0.08f, 0.04f, 1f);

            int divisionStyle = emblemIdx % 3; // 0=纯底微渐变, 1=左右分色, 2=V形人字纹

            for (int y = 0; y < s; y++)
            {
                for (int x = 0; x < s; x++)
                {
                    float u = (x + 0.5f) / s * 2f - 1f; // -1..1
                    float v = (y + 0.5f) / s * 2f - 1f; // -1(bottom)..1(top)

                    float shieldSdf = ShieldSignedDistance(u, v);
                    if (shieldSdf > 0.02f)
                    {
                        px[y * s + x] = Color.clear;
                        continue;
                    }

                    // 盾徽边缘抗锯齿
                    float alpha = Mathf.Clamp01((-shieldSdf + 0.02f) / 0.04f);
                    Color c;

                    if (shieldSdf > -0.055f)
                    {
                        c = rimShadow;
                    }
                    else if (shieldSdf > -0.115f)
                    {
                        // 金属立体高光盾边
                        float sheen = Mathf.Clamp01((v - u * 0.4f + 0.8f) * 0.5f);
                        c = Color.Lerp(rimOuter, rimGold, sheen);
                    }
                    else
                    {
                        // 盾面底纹
                        float grad = Mathf.Clamp01((v + 1f) * 0.5f);
                        c = Color.Lerp(fieldDark, fieldMid, grad);
                        if (divisionStyle == 1 && u > 0f)
                        {
                            c = Color.Lerp(c, fieldDark, 0.36f);
                        }
                        else if (divisionStyle == 2 && Mathf.Abs(v + 0.15f - Mathf.Abs(u) * 0.55f) < 0.14f)
                        {
                            c = Color.Lerp(c, rimOuter, 0.32f);
                        }

                        // 居中绘制 12 款可染色纹章图案
                        float motif = EvaluateEmblemMask(emblemIdx, u * 1.25f, (v - 0.04f) * 1.25f);
                        if (motif > 0.05f)
                        {
                            float hi = Mathf.Clamp01((v - u * 0.3f + 0.5f) * 0.65f);
                            Color mc = Color.Lerp(chargeCol, chargeHi, hi);
                            c = Color.Lerp(c, mc, Mathf.Clamp01(motif));
                        }
                    }

                    c.a = alpha;
                    px[y * s + x] = c;
                }
            }

            Texture2D tex = CreateBlankTexture(s, s, FilterMode.Bilinear, TextureWrapMode.Clamp);
            tex.SetPixels(px);
            tex.Apply(false, false);
            return tex;
        }

        /// <summary>经典中世纪尖底盾牌 SDF（负值在盾内，正值在盾外）。</summary>
        private static float ShieldSignedDistance(float u, float v)
        {
            float ax = Mathf.Abs(u);
            float topDist = v - 0.86f;
            float botDist = -0.90f - v;
            float halfWidth;
            if (v >= 0.05f)
            {
                halfWidth = 0.82f;
            }
            else
            {
                float t = Mathf.Clamp01((0.05f - v) / 0.95f);
                halfWidth = 0.82f * (1f - t * t * 0.98f);
            }
            float sideDist = ax - halfWidth;
            return Mathf.Max(Mathf.Max(topDist, botDist), sideDist);
        }

        /// <summary>
        /// 12 款原创纹章灰度遮罩评估（返回 0..1）：
        /// 0盘龙 / 1金凤 / 2双头鹰 / 3鸢尾花 / 4铁十字 / 5雄狮 /
        /// 6新月星 / 7堡垒塔 / 8双剑 / 9日轮 / 10苍狼 / 11桂冠
        /// </summary>
        private static float EvaluateEmblemMask(int idx, float x, float y)
        {
            float ax = Mathf.Abs(x);
            float r = Mathf.Sqrt(x * x + y * y);

            switch (idx)
            {
                case 0: // 盘龙：S形盘曲龙身 + 龙头 + 龙珠
                {
                    float curveX = Mathf.Sin(y * 4.4f) * 0.34f;
                    float body = SmoothBand(Mathf.Abs(x - curveX), 0.14f - Mathf.Abs(y) * 0.04f) * SmoothStep(0.76f, 0.68f, Mathf.Abs(y));
                    float head = SmoothDisc(x - 0.12f, y - 0.56f, 0.17f);
                    float pearl = SmoothDisc(x + 0.34f, y - 0.28f, 0.11f);
                    return Mathf.Max(body, Mathf.Max(head, pearl));
                }

                case 1: // 金凤：展翼凤身 + 凤冠 + 尾羽
                {
                    float wing = SmoothBand(Mathf.Abs(y - 0.16f - ax * 0.45f), 0.13f) * SmoothStep(0.84f, 0.72f, ax);
                    float lowerWing = SmoothBand(Mathf.Abs(y + 0.06f - ax * 0.25f), 0.10f) * SmoothStep(0.68f, 0.56f, ax);
                    float torso = SmoothDisc(x * 1.4f, y + 0.04f, 0.26f);
                    float head = SmoothDisc(x, y - 0.50f, 0.13f);
                    float tail = SmoothStep(0.24f, 0.16f, ax - (-y - 0.2f) * 0.45f) * SmoothStep(-0.18f, -0.26f, y) * SmoothStep(-0.82f, -0.70f, y);
                    return Mathf.Max(Mathf.Max(wing, lowerWing), Mathf.Max(torso, Mathf.Max(head, tail)));
                }

                case 2: // 双头鹰：对称展翅 + 双头 + 尾羽
                {
                    float wing = SmoothStep(0.78f, 0.70f, ax) * SmoothStep(0.24f, 0.16f, Mathf.Abs(y - 0.12f - ax * 0.22f));
                    float torso = SmoothDisc(x * 1.35f, y + 0.05f, 0.28f);
                    float heads = SmoothDisc(ax - 0.22f, y - 0.48f, 0.14f);
                    float crown = SmoothBox(x, y - 0.68f, 0.18f, 0.07f);
                    float tail = SmoothBox(x, y + 0.48f, 0.20f, 0.20f);
                    return Mathf.Max(Mathf.Max(wing, torso), Mathf.Max(heads, Mathf.Max(crown, tail)));
                }

                case 3: // 鸢尾花：中瓣 + 两侧弯瓣 + 横束带
                {
                    float centerPetal = SmoothDisc(x * 2.1f, y - 0.12f, 0.56f) * SmoothStep(-0.18f, -0.10f, y);
                    float sideCurve = SmoothDisc((ax - 0.34f) * 1.55f, (y - 0.05f) * 1.25f, 0.34f) * (1f - SmoothDisc((ax - 0.48f) * 1.8f, y + 0.06f, 0.22f));
                    float band = SmoothBox(x, y + 0.22f, 0.42f, 0.08f);
                    float baseFan = SmoothDisc(x * 1.4f, y + 0.48f, 0.24f);
                    return Mathf.Max(Mathf.Max(centerPetal, sideCurve), Mathf.Max(band, baseFan));
                }

                case 4: // 铁十字（马耳他/条顿喇叭十字）
                {
                    float flareH = 0.11f + ax * 0.26f;
                    float flareV = 0.11f + Mathf.Abs(y) * 0.26f;
                    float armH = SmoothStep(flareH + 0.04f, flareH - 0.02f, Mathf.Abs(y)) * SmoothStep(0.74f, 0.68f, ax);
                    float armV = SmoothStep(flareV + 0.04f, flareV - 0.02f, ax) * SmoothStep(0.74f, 0.68f, Mathf.Abs(y));
                    return Mathf.Max(armH, armV);
                }

                case 5: // 雄狮（怒狮面具 + 鬃毛光环 + 王冠）
                {
                    float ang = Mathf.Atan2(y + 0.05f, x);
                    float maneR = 0.54f + Mathf.Sin(ang * 10f) * 0.10f;
                    float mane = SmoothStep(maneR + 0.04f, maneR - 0.02f, Mathf.Sqrt(x * x + (y + 0.05f) * (y + 0.05f)));
                    float eyes = SmoothDisc(ax - 0.16f, y - 0.04f, 0.07f);
                    float crown = SmoothBox(x, y - 0.62f, 0.30f, 0.11f);
                    return Mathf.Clamp01(Mathf.Max(mane - eyes * 0.75f, crown));
                }

                case 6: // 新月抱星
                {
                    float outer = SmoothDisc(x + 0.08f, y, 0.56f);
                    float inner = SmoothDisc(x - 0.14f, y - 0.04f, 0.46f);
                    float crescent = Mathf.Clamp01(outer - inner);
                    float sx = x - 0.28f;
                    float sy = y - 0.06f;
                    float sr = Mathf.Sqrt(sx * sx + sy * sy);
                    float sang = Mathf.Atan2(sy, sx);
                    float starR = 0.16f + Mathf.Cos(sang * 5f) * 0.09f;
                    float star = SmoothStep(starR + 0.03f, starR - 0.02f, sr);
                    return Mathf.Max(crescent, star);
                }

                case 7: // 堡垒石塔（城堞 + 拱门）
                {
                    float tower = SmoothBox(x, y + 0.08f, 0.36f, 0.48f);
                    float battlement = SmoothBox(x, y - 0.44f, 0.44f, 0.12f);
                    float notch = SmoothBox(ax - 0.20f, y - 0.54f, 0.08f, 0.08f);
                    float gate = SmoothDisc(x, y + 0.34f, 0.14f) + SmoothBox(x, y + 0.44f, 0.14f, 0.14f);
                    return Mathf.Clamp01(Mathf.Max(tower, battlement - notch) - gate);
                }

                case 8: // 交叉双剑
                {
                    float d1 = Mathf.Abs(x - y) * 0.7071f;
                    float d2 = Mathf.Abs(x + y) * 0.7071f;
                    float blade1 = SmoothBand(d1, 0.08f) * SmoothStep(0.76f, 0.70f, Mathf.Abs(x + y) * 0.7071f);
                    float blade2 = SmoothBand(d2, 0.08f) * SmoothStep(0.76f, 0.70f, Mathf.Abs(x - y) * 0.7071f);
                    float guard1 = SmoothBox((x + y + 0.58f) * 0.7071f, (x - y) * 0.7071f, 0.06f, 0.22f);
                    float guard2 = SmoothBox((y - x + 0.58f) * 0.7071f, (x + y) * 0.7071f, 0.06f, 0.22f);
                    return Mathf.Max(Mathf.Max(blade1, blade2), Mathf.Max(guard1, guard2));
                }

                case 9: // 日轮（12道光芒太阳纹）
                {
                    float core = SmoothDisc(x, y, 0.30f);
                    float ang = Mathf.Atan2(y, x);
                    float rayR = 0.52f + Mathf.Cos(ang * 12f) * 0.22f;
                    float rays = SmoothStep(rayR + 0.04f, rayR - 0.02f, r);
                    return Mathf.Max(core, rays);
                }

                case 10: // 苍狼（昂首狼首徽记）
                {
                    float head = SmoothDisc(x * 1.1f, y - 0.04f, 0.36f);
                    float snout = SmoothBox(x - 0.28f, y + 0.06f, 0.26f, 0.15f);
                    float earL = SmoothBox((x + 0.24f) + (y - 0.42f) * 0.3f, y - 0.42f, 0.11f, 0.20f);
                    float earR = SmoothBox((x - 0.06f) - (y - 0.44f) * 0.3f, y - 0.44f, 0.11f, 0.20f);
                    float neck = SmoothBox(x + 0.12f, y + 0.44f, 0.24f, 0.24f);
                    float eye = SmoothDisc(x - 0.10f, y - 0.08f, 0.065f);
                    return Mathf.Clamp01(Mathf.Max(Mathf.Max(head, snout), Mathf.Max(Mathf.Max(earL, earR), neck)) - eye);
                }

                case 11: // 帝王桂冠（对称橄榄花环 + 顶星）
                default:
                {
                    float ring = SmoothBand(Mathf.Abs(r - 0.48f), 0.11f) * SmoothStep(0.62f, 0.48f, y);
                    float ang = Mathf.Atan2(y, x);
                    float leaves = ring * (0.68f + 0.32f * Mathf.Sin(ang * 14f));
                    float star = SmoothDisc(x, y - 0.56f, 0.13f);
                    float core = SmoothDisc(x, y, 0.15f);
                    return Mathf.Max(leaves, Mathf.Max(star, core));
                }
            }
        }

        // =========================================================================
        // 4. 辅助工具方法
        // =========================================================================

        private static void ResolveKingdomPalette(Kingdom k, out Color primary, out Color secondary)
        {
            primary = CK3WanguoTheme.ColPanel3;
            secondary = CK3WanguoTheme.ColGold;

            if (k != null && !k.isRekt())
            {
                ColorAsset ca = k.getColor();
                if (ca != null)
                {
                    primary = ca.getColorMain();
                    secondary = Color.Lerp(ca.getColorText(), CK3WanguoTheme.ColGold, 0.45f);
                }
            }
        }

        private static long BuildPanoramaKey(int style, Color c1, Color c2)
        {
            long q1 = QuantizeColor12(c1);
            long q2 = QuantizeColor12(c2);
            return ((long)style << 24) | (q1 << 12) | q2;
        }

        private static long BuildCrestKey(int emblemIdx, Color c1, Color c2)
        {
            long q1 = QuantizeColor12(c1);
            long q2 = QuantizeColor12(c2);
            return ((long)emblemIdx << 24) | (q1 << 12) | q2;
        }

        private static long QuantizeColor12(Color c)
        {
            int r = Mathf.Clamp((int)(c.r * 15f + 0.5f), 0, 15);
            int g = Mathf.Clamp((int)(c.g * 15f + 0.5f), 0, 15);
            int b = Mathf.Clamp((int)(c.b * 15f + 0.5f), 0, 15);
            return (long)((r << 8) | (g << 4) | b);
        }

        private static void EvictOldest(Dictionary<long, CachedAsset> cache, Queue<long> order)
        {
            while (order.Count > 0)
            {
                long oldKey = order.Dequeue();
                CachedAsset old;
                if (cache.TryGetValue(oldKey, out old))
                {
                    cache.Remove(oldKey);
                    if (old != null)
                    {
                        if (old.Sprite != null) UnityEngine.Object.Destroy(old.Sprite);
                        if (old.Tex != null) UnityEngine.Object.Destroy(old.Tex);
                    }
                    return;
                }
            }
        }

        private static void EnsureSealSprite()
        {
            if (_fallbackSealTex != null && _fallbackSealSprite != null) return;

            const int sz = 16;
            Color[] px = new Color[sz * sz];
            Color outer = new Color(0.56f, 0.14f, 0.11f, 1f);
            Color fill = CK3WanguoTheme.ColSealRed;
            Color trim = new Color(0.94f, 0.85f, 0.70f, 0.90f);

            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    int dx = x < sz - 1 - x ? x : sz - 1 - x;
                    int dy = y < sz - 1 - y ? y : sz - 1 - y;
                    Color c = fill;
                    if (dx == 0 || dy == 0) c = outer;
                    else if (dx == 1 || dy == 1) c = trim;
                    px[y * sz + x] = c;
                }
            }

            _fallbackSealTex = CreateBlankTexture(sz, sz, FilterMode.Point, TextureWrapMode.Clamp);
            _fallbackSealTex.SetPixels(px);
            _fallbackSealTex.Apply(false, false);
            _fallbackSealSprite = CreatePixelSprite(_fallbackSealTex);
        }

        private static void CreateHeroText(Transform parent, string name, string content, Font font, int fontSize, FontStyle style, Color color)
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
            sh.effectColor = new Color(0f, 0f, 0f, 0.85f);
            sh.effectDistance = new Vector2(0.8f, -0.8f);
        }

        private static Texture2D CreateBlankTexture(int width, int height, FilterMode filter, TextureWrapMode wrap)
        {
            Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.filterMode = filter;
            tex.wrapMode = wrap;
            return tex;
        }

        private static Sprite CreatePixelSprite(Texture2D tex)
        {
            if (tex == null) return null;
            // pixelsPerUnit = 1f 对齐 WorldBox 原生 CanvasWindows (m_ReferencePixelsPerUnit = 1)
            Sprite sp = Sprite.Create(
                tex,
                new Rect(0f, 0f, tex.width, tex.height),
                new Vector2(0.5f, 0.5f),
                1f,
                0u,
                SpriteMeshType.FullRect);
            sp.hideFlags = HideFlags.HideAndDontSave;
            return sp;
        }

        private static float SmoothStep(float edge0, float edge1, float x)
        {
            float denom = edge1 - edge0;
            if (Mathf.Abs(denom) < 1e-5f) return x >= edge1 ? 1f : 0f;
            float t = Mathf.Clamp01((x - edge0) / denom);
            return t * t * (3f - 2f * t);
        }

        private static float SmoothDisc(float x, float y, float radius)
        {
            float d = Mathf.Sqrt(x * x + y * y);
            return SmoothStep(radius + 0.04f, radius - 0.02f, d);
        }

        private static float SmoothBand(float dist, float halfWidth)
        {
            return SmoothStep(halfWidth + 0.04f, halfWidth - 0.02f, dist);
        }

        private static float SmoothBox(float x, float y, float halfW, float halfH)
        {
            float dx = Mathf.Abs(x) - halfW;
            float dy = Mathf.Abs(y) - halfH;
            float d = Mathf.Max(dx, dy);
            return SmoothStep(0.04f, -0.02f, d);
        }
    }
}
