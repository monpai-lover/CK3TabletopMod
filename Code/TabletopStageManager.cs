using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace CK3TabletopMod
{
    /// <summary>
    /// Manages loading the CK3 3D tabletop AssetBundle, instantiating & switching
    /// East Asian (TGP) and Medieval Western 3D tabletops, exact uniform-scale alignment
    /// against safeClearMapRect, the pre-configured antique scroll desk frame (Mode 0),
    /// zoomed-out CK3 paper transition overlay (Mode 1), and 6-wick animated candle flames.
    /// </summary>
    public class TabletopStageManager : MonoBehaviour
    {
        public static TabletopStageManager Instance { get; private set; }

        // Dedicated Unity layer for 3D tabletop geometry (per WorldBox recon #4: Layer 28)
        public static int TabletopLayer = 28;

        // WorldBox map plane sits at Z = 0
        public static float MapPlaneZ = 0.0f;
        public static float PaperOverlayZOffset = -0.02f;

        private const float BaseFitPadding = 1.05f;
        private const float NormalizedCandleFlameWidth = 0.020f;

        private string _modFolderPath;
        private AssetBundle _bundle;
        internal Shader HouseHeightShader { get; private set; }
        internal Shader TerrainHeightShader { get; private set; }
        private TabletopMetricsSet _metrics = new TabletopMetricsSet();

        private readonly Dictionary<string, Shader> _bundleShaders = new Dictionary<string, Shader>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<TabletopTheme, GameObject> _prefabCache = new Dictionary<TabletopTheme, GameObject>();

        private Material _sourceFrameMatTgp;
        private Material _sourceFrameMatWestern;
        private Material _sourceFrameMatOverlay;
        private Material _sourceCandleFlameMat;
        private Material _sourcePaperMapMatTgp;
        private Material _sourcePaperMapMatWestern;
        private Material _sourceMapNameInkMatTgp;
        private Material _sourceMapNameInkMatWestern;
        private Material _sourceTerrain3DMatTgp;
        private Material _sourceTerrain3DMatWestern;
        private Material _sourceWater3DMatTgp;
        private Material _sourceWater3DMatWestern;

        private Font _fontCjkPrimary;
        private Font _fontCjkFallback;
        private Font _fontLatinPrimary;
        private Font _fontLatinFallback;

        private GameObject _stageRoot;
        private GameObject _activeThemeInstance;
        private TabletopTheme _loadedTheme = TabletopTheme.EastAsianTGP;
        private bool _hasActiveTheme;

        private GameObject _deskFrameObj;
        private Material _deskFrameMat;
        private TabletopTheme _deskFrameTheme = TabletopTheme.EastAsianTGP;
        private bool _hasDeskFrameTheme;

        private GameObject _paperOverlayObj;
        private Material _paperOverlayMat;

        private readonly List<Material> _tabletopMaterials = new List<Material>();
        private readonly List<Material> _candleFlameMaterials = new List<Material>();

        private float _currentMapWidth = 256.0f;
        private float _currentMapHeight = 256.0f;
        private float _currentVisibilityAlpha = 1.0f;
        private float _currentUniformScale = 512.0f;
        private bool _bundleLoadAttempted;
        private bool _bundleLoaded;
        private string _lastStatusMessage = "Uninitialized";

        // Exact shader property IDs matching CK3TabletopBuiltin, CK3MapDeskFrame & CK3CandleFlame
        private static readonly int PropGlobalOpacity = Shader.PropertyToID("_GlobalOpacity");
        private static readonly int PropExposure = Shader.PropertyToID("_Exposure");
        private static readonly int PropWarmth = Shader.PropertyToID("_Warmth");
        private static readonly int PropBrightness = Shader.PropertyToID("_Brightness");

        private static readonly int PropInnerRect = Shader.PropertyToID("_InnerRect");
        private static readonly int PropBorderWidth = Shader.PropertyToID("_BorderWidth");
        private static readonly int PropEdgeShadowStrength = Shader.PropertyToID("_EdgeShadowStrength");
        private static readonly int PropInnerVignetteStrength = Shader.PropertyToID("_InnerVignetteStrength");
        private static readonly int PropPaperBlend = Shader.PropertyToID("_PaperBlend");
        private static readonly int PropPaperTile = Shader.PropertyToID("_PaperTile");
        private static readonly int PropMode = Shader.PropertyToID("_Mode");

        private static readonly int PropIntensity = Shader.PropertyToID("_Intensity");
        private static readonly int PropFlickerAmount = Shader.PropertyToID("_FlickerAmount");
        private static readonly int PropPhaseOffset = Shader.PropertyToID("_PhaseOffset");

        public bool IsBundleLoaded
        {
            get { return _bundleLoaded; }
        }

        public string LastStatusMessage
        {
            get { return _lastStatusMessage; }
        }

        public float CurrentMapWidth
        {
            get { return _currentMapWidth; }
        }

        public float CurrentMapHeight
        {
            get { return _currentMapHeight; }
        }

        public float CurrentUniformScale
        {
            get { return _currentUniformScale; }
        }

        public float CurrentVisibilityAlpha
        {
            get { return _currentVisibilityAlpha; }
        }

        public TabletopMetricsSet Metrics
        {
            get { return _metrics; }
        }

        public Color CurrentBackgroundColor
        {
            get
            {
                ThemeTableMetrics tm = _metrics.GetTheme(TabletopConfig.Theme);
                return tm != null ? tm.backgroundColor : new Color(0.052f, 0.038f, 0.028f, 1.0f);
            }
        }

        public void Initialize(string modFolderPath)
        {
            Instance = this;
            _modFolderPath = modFolderPath;

            TabletopConfig.OnThemeChanged += HandleThemeChanged;
            TabletopConfig.OnEnabledChanged += HandleEnabledChanged;
            TabletopConfig.OnVisualSettingsChanged += HandleVisualSettingsChanged;

            EnsureStageRoot();
            LoadBundleAndMetrics();
        }

        private void OnDestroy()
        {
            TabletopConfig.OnThemeChanged -= HandleThemeChanged;
            TabletopConfig.OnEnabledChanged -= HandleEnabledChanged;
            TabletopConfig.OnVisualSettingsChanged -= HandleVisualSettingsChanged;

            CleanupActiveTheme();
            CleanupFrameObjects();

            if (_bundle != null)
            {
                _bundle.Unload(false);
                _bundle = null;
            }
            if (Instance == this)
            {
                Instance = null;
            }
        }

        private void EnsureStageRoot()
        {
            if (_stageRoot != null) return;

            _stageRoot = new GameObject("CK3Tabletop_StageRoot");
            DontDestroyOnLoad(_stageRoot);
            _stageRoot.layer = TabletopLayer;
        }

        public void LoadBundleAndMetrics(bool forceReload = false)
        {
            if (_bundleLoadAttempted && !forceReload) return;
            _bundleLoadAttempted = true;

            if (forceReload && _bundle != null)
            {
                CleanupActiveTheme();
                CleanupFrameObjects();
                _prefabCache.Clear();
                _bundleShaders.Clear();
                _sourceFrameMatTgp = null;
                _sourceFrameMatWestern = null;
                _sourceFrameMatOverlay = null;
                _sourceCandleFlameMat = null;
                _sourcePaperMapMatTgp = null;
                _sourcePaperMapMatWestern = null;
                _sourceMapNameInkMatTgp = null;
                _sourceMapNameInkMatWestern = null;
                _sourceTerrain3DMatTgp = null;
                _sourceTerrain3DMatWestern = null;
                _sourceWater3DMatTgp = null;
                _sourceWater3DMatWestern = null;
                _fontCjkPrimary = null;
                _fontCjkFallback = null;
                _fontLatinPrimary = null;
                _fontLatinFallback = null;
                _bundle.Unload(true);
                _bundle = null;
                _bundleLoaded = false;
            }

            if (string.IsNullOrEmpty(_modFolderPath))
            {
                _lastStatusMessage = "Mod folder path is empty";
                Debug.LogError("[CK3TabletopMod] " + _lastStatusMessage);
                return;
            }

            string abDir = Path.Combine(_modFolderPath, "ABPackages");
            string metricsPath = Path.Combine(abDir, "tabletop_metrics.json");
            _metrics = TabletopMetricsSet.LoadFromFile(metricsPath);

            string bundlePath = Path.Combine(abDir, _metrics.bundleFileName);
            if (!File.Exists(bundlePath))
            {
                bundlePath = Path.Combine(abDir, "ck3_tabletop.bundle");
            }

            if (!File.Exists(bundlePath))
            {
                _lastStatusMessage = "Missing AssetBundle: " + bundlePath;
                Debug.LogWarning("[CK3TabletopMod] " + _lastStatusMessage);
                return;
            }

            try
            {
                _bundle = AssetBundle.LoadFromFile(bundlePath);
                if (_bundle == null)
                {
                    _lastStatusMessage = "AssetBundle.LoadFromFile returned null for " + bundlePath;
                    Debug.LogError("[CK3TabletopMod] " + _lastStatusMessage);
                    return;
                }

                // Cache shaders from bundle so we can rebind if needed
                Shader[] shaders = _bundle.LoadAllAssets<Shader>();
                if (shaders != null)
                {
                    for (int i = 0; i < shaders.Length; i++)
                    {
                        if (shaders[i] != null)
                        {
                            _bundleShaders[shaders[i].name] = shaders[i];
                        }
                    }
                }

                // Load the matching receiver and caster shaders as one set.
                // This also works with the original released tabletop bundle.
                HouseHeightShader = CK3HouseLighting.Load(_modFolderPath, _bundleShaders);
                _bundleShaders.TryGetValue(CK3TerrainLighting.CasterName, out var terrainHeight);
                TerrainHeightShader = terrainHeight;

                // Load pre-configured ready-to-use auxiliary materials from bundle
                _sourceFrameMatTgp = _bundle.LoadAsset<Material>(_metrics.bundleAssets.frameMaterialTgp);
                _sourceFrameMatWestern = _bundle.LoadAsset<Material>(_metrics.bundleAssets.frameMaterialWestern);
                _sourceFrameMatOverlay = _bundle.LoadAsset<Material>(_metrics.bundleAssets.frameMaterialOverlay);
                _sourceCandleFlameMat = _bundle.LoadAsset<Material>(_metrics.bundleAssets.candleFlameMaterial);

                // Phase 2 materials & verified CK3 dynamic fonts
                _sourcePaperMapMatTgp = _bundle.LoadAsset<Material>(_metrics.bundleAssets.paperMapMaterialTgp);
                _sourcePaperMapMatWestern = _bundle.LoadAsset<Material>(_metrics.bundleAssets.paperMapMaterialWestern);
                _sourceMapNameInkMatTgp = _bundle.LoadAsset<Material>(_metrics.bundleAssets.mapNameInkMaterialTgp);
                _sourceMapNameInkMatWestern = _bundle.LoadAsset<Material>(_metrics.bundleAssets.mapNameInkMaterialWestern);

                // Phase 3: CK3 Close-Up 3D Sculpted Terrain & Dynamic Ocean Water materials
                _sourceTerrain3DMatTgp = _bundle.LoadAsset<Material>(_metrics.bundleAssets.terrain3DMaterialTgp);
                _sourceTerrain3DMatWestern = _bundle.LoadAsset<Material>(_metrics.bundleAssets.terrain3DMaterialWestern);
                _sourceWater3DMatTgp = _bundle.LoadAsset<Material>(_metrics.bundleAssets.water3DMaterialTgp);
                _sourceWater3DMatWestern = _bundle.LoadAsset<Material>(_metrics.bundleAssets.water3DMaterialWestern);

                _fontCjkPrimary = _bundle.LoadAsset<Font>(_metrics.bundleAssets.recommendedCjkFont);
                _fontCjkFallback = _bundle.LoadAsset<Font>(_metrics.bundleAssets.recommendedCjkFallbackFont);
                _fontLatinPrimary = _bundle.LoadAsset<Font>(_metrics.bundleAssets.recommendedLatinFont);
                _fontLatinFallback = _bundle.LoadAsset<Font>(_metrics.bundleAssets.recommendedLatinFallbackFont);

                // Load the two normalized 3D tabletop prefabs
                CacheThemePrefab(TabletopTheme.EastAsianTGP, _metrics.tgp.prefabAssetPath, _metrics.bundleAssets.tgpPrefab, "ck3tabletop_tgp");
                CacheThemePrefab(TabletopTheme.WesternMedieval, _metrics.western.prefabAssetPath, _metrics.bundleAssets.westernPrefab, "ck3tabletop_western");

                _bundleLoaded = true;
                _lastStatusMessage = string.Format(
                    "Loaded ck3_tabletop.bundle ({0} shaders, {1} prefabs, paper={2}/{3}, terrain3D={4}/{5}, water3D={6}/{7}, fonts={8}/{9}/{10}/{11})",
                    _bundleShaders.Count, _prefabCache.Count,
                    _sourcePaperMapMatTgp != null, _sourcePaperMapMatWestern != null,
                    _sourceTerrain3DMatTgp != null, _sourceTerrain3DMatWestern != null,
                    _sourceWater3DMatTgp != null, _sourceWater3DMatWestern != null,
                    _fontCjkPrimary != null, _fontCjkFallback != null,
                    _fontLatinPrimary != null, _fontLatinFallback != null);
                Debug.Log("[CK3TabletopMod] " + _lastStatusMessage);
            }
            catch (Exception ex)
            {
                _lastStatusMessage = "Exception loading AssetBundle: " + ex.Message;
                Debug.LogError("[CK3TabletopMod] " + ex);
            }
        }

        private void CacheThemePrefab(TabletopTheme theme, string primaryPath, string secondaryPath, string keyword)
        {
            if (_bundle == null) return;

            GameObject prefab = null;
            if (!string.IsNullOrEmpty(primaryPath))
            {
                prefab = _bundle.LoadAsset<GameObject>(primaryPath);
            }
            if (prefab == null && !string.IsNullOrEmpty(secondaryPath))
            {
                prefab = _bundle.LoadAsset<GameObject>(secondaryPath);
            }
            if (prefab == null)
            {
                string[] assetNames = _bundle.GetAllAssetNames();
                for (int i = 0; i < assetNames.Length; i++)
                {
                    if (assetNames[i].EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) &&
                        assetNames[i].IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        prefab = _bundle.LoadAsset<GameObject>(assetNames[i]);
                        if (prefab != null) break;
                    }
                }
            }

            if (prefab != null)
            {
                _prefabCache[theme] = prefab;
                Debug.Log("[CK3TabletopMod] Cached prefab for " + theme + ": " + prefab.name);
            }
            else
            {
                Debug.LogWarning("[CK3TabletopMod] Could not find prefab for theme " + theme + " in AssetBundle.");
            }
        }

        public Material CreatePaperMapMaterial(TabletopTheme theme)
        {
            Material src = theme == TabletopTheme.WesternMedieval ? _sourcePaperMapMatWestern : _sourcePaperMapMatTgp;
            if (src != null)
            {
                Material clone = new Material(src);
                Shader cached;
                if (clone.shader != null && _bundleShaders.TryGetValue(clone.shader.name, out cached) && cached != null)
                {
                    clone.shader = cached;
                }
                return clone;
            }
            Shader s = ResolveShader("Custom/CK3WorldPaperMap");
            return s != null && s.isSupported ? new Material(s) : null;
        }

        public Material CreateMapNameInkMaterial(TabletopTheme theme)
        {
            Material src = theme == TabletopTheme.WesternMedieval ? _sourceMapNameInkMatWestern : _sourceMapNameInkMatTgp;
            if (src != null)
            {
                Material clone = new Material(src);
                Shader cached;
                if (clone.shader != null && _bundleShaders.TryGetValue(clone.shader.name, out cached) && cached != null)
                {
                    clone.shader = cached;
                }
                return clone;
            }
            Shader s = ResolveShader("Custom/CK3MapNameInk");
            return s != null && s.isSupported ? new Material(s) : null;
        }

        public Material CreateTerrain3DMaterial(TabletopTheme theme)
        {
            Material src = theme == TabletopTheme.WesternMedieval ? _sourceTerrain3DMatWestern : _sourceTerrain3DMatTgp;
            if (src != null)
            {
                Material clone = new Material(src);
                Shader cached;
                if (clone.shader != null && _bundleShaders.TryGetValue(clone.shader.name, out cached) && cached != null)
                {
                    clone.shader = cached;
                }
                return clone;
            }
            Shader s = ResolveShader("Custom/CK3WorldTerrain3D");
            return s != null && s.isSupported ? new Material(s) : null;
        }

        public Material CreateWater3DMaterial(TabletopTheme theme)
        {
            Material src = theme == TabletopTheme.WesternMedieval ? _sourceWater3DMatWestern : _sourceWater3DMatTgp;
            if (src != null)
            {
                Material clone = new Material(src);
                Shader cached;
                if (clone.shader != null && _bundleShaders.TryGetValue(clone.shader.name, out cached) && cached != null)
                {
                    clone.shader = cached;
                }
                return clone;
            }
            Shader s = ResolveShader("Custom/CK3WorldWater3D");
            return s != null && s.isSupported ? new Material(s) : null;
        }

        public void GetBundledMapFonts(out Font cjkPrimary, out Font cjkFallback, out Font latinPrimary, out Font latinFallback)
        {
            cjkPrimary = _fontCjkPrimary;
            cjkFallback = _fontCjkFallback;
            latinPrimary = _fontLatinPrimary;
            latinFallback = _fontLatinFallback;
        }

        public T LoadBundleAsset<T>(string assetPath) where T : UnityEngine.Object
        {
            if (_bundle == null || string.IsNullOrEmpty(assetPath)) return null;
            T asset = _bundle.LoadAsset<T>(assetPath);
            if (asset != null) return asset;

            // Substring fallback if asset packer used slightly different subfolder casing
            string fileName = Path.GetFileNameWithoutExtension(assetPath);
            if (string.IsNullOrEmpty(fileName)) return null;
            string[] names = _bundle.GetAllAssetNames();
            for (int i = 0; i < names.Length; i++)
            {
                if (names[i].IndexOf(fileName, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    asset = _bundle.LoadAsset<T>(names[i]);
                    if (asset != null) return asset;
                }
            }
            return null;
        }

        public void RebindBundleShader(Material mat, string fallbackShaderName)
        {
            if (mat == null) return;
            Shader cached;
            if (mat.shader != null && _bundleShaders.TryGetValue(mat.shader.name, out cached) && cached != null)
            {
                mat.shader = cached;
                return;
            }
            if (!string.IsNullOrEmpty(fallbackShaderName))
            {
                Shader fb = ResolveShader(fallbackShaderName);
                if (fb != null && (mat.shader == null || !mat.shader.isSupported || mat.shader.name == "Hidden/InternalErrorShader"))
                {
                    mat.shader = fb;
                }
            }
        }

        public void AlignToCurrentMap()
        {
            if (CK3NativeEngine.IsActive)
            {
                RebuildForMap(CK3NativeWorldData.WorldWidth, CK3NativeWorldData.WorldHeight);
            }
            else if (MapBox.width > 0 && MapBox.height > 0)
            {
                RebuildForMap(MapBox.width, MapBox.height);
            }
        }

        public void RebuildForMap(float mapWidth, float mapHeight)
        {
            if (mapWidth <= 1.0f || mapHeight <= 1.0f) return;

            _currentMapWidth = mapWidth;
            _currentMapHeight = mapHeight;

            EnsureStageRoot();
            if (!_bundleLoaded)
            {
                LoadBundleAndMetrics();
            }

            RebuildActiveThemeInstance();
            EnsureDeskFrameAndOverlay();
            ApplyTransformsAndVisuals();

            Debug.Log(string.Format(
                "[CK3TabletopMod] Tabletop aligned for map {0:F0}x{1:F0}, theme={2}, uniformScale={3:F2}, candles={4}",
                _currentMapWidth, _currentMapHeight, TabletopConfig.Theme, _currentUniformScale, _candleFlameMaterials.Count));
        }

        private void RebuildActiveThemeInstance()
        {
            if (!_bundleLoaded) return;

            TabletopTheme desiredTheme = TabletopConfig.Theme;
            if (_hasActiveTheme && _loadedTheme == desiredTheme && _activeThemeInstance != null)
            {
                return;
            }

            CleanupActiveTheme();

            GameObject prefab;
            if (!_prefabCache.TryGetValue(desiredTheme, out prefab) || prefab == null)
            {
                foreach (KeyValuePair<TabletopTheme, GameObject> kv in _prefabCache)
                {
                    if (kv.Value != null)
                    {
                        prefab = kv.Value;
                        break;
                    }
                }
            }

            if (prefab == null)
            {
                _lastStatusMessage = "No valid tabletop prefab available for " + desiredTheme;
                Debug.LogWarning("[CK3TabletopMod] " + _lastStatusMessage);
                return;
            }

            _activeThemeInstance = Instantiate(prefab, _stageRoot.transform, false);
            _activeThemeInstance.name = "ActiveTabletop_" + desiredTheme;
            _loadedTheme = desiredTheme;
            _hasActiveTheme = true;

            SetLayerRecursively(_activeThemeInstance, TabletopLayer);
            CollectAndFixMaterials(_activeThemeInstance);
            SetupCandleFlames(_activeThemeInstance, _metrics.GetTheme(desiredTheme));
        }

        private void CollectAndFixMaterials(GameObject root)
        {
            _tabletopMaterials.Clear();
            if (root == null) return;

            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            Shader builtinTabletopShader = ResolveShader("Custom/CK3TabletopBuiltin");

            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;

                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;

                Material[] mats = r.materials;
                for (int m = 0; m < mats.Length; m++)
                {
                    Material mat = mats[m];
                    if (mat == null) continue;

                    if (mat.shader == null || !mat.shader.isSupported || mat.shader.name == "Hidden/InternalErrorShader")
                    {
                        if (builtinTabletopShader != null)
                        {
                            mat.shader = builtinTabletopShader;
                        }
                    }
                    else
                    {
                        Shader cached;
                        if (_bundleShaders.TryGetValue(mat.shader.name, out cached) && cached != null)
                        {
                            mat.shader = cached;
                        }
                    }

                    if (!_tabletopMaterials.Contains(mat))
                    {
                        _tabletopMaterials.Add(mat);
                    }
                }
            }
        }

        private void SetupCandleFlames(GameObject themeRoot, ThemeTableMetrics themeMetrics)
        {
            _candleFlameMaterials.Clear();
            if (themeRoot == null) return;

            // 1. Prefer the exact CandleLocators/candleflame_01..06 nodes authored in the Western prefab
            List<Transform> locators = new List<Transform>();
            Transform locGroup = themeRoot.transform.Find("CandleLocators");
            if (locGroup != null)
            {
                for (int i = 0; i < locGroup.childCount; i++)
                {
                    locators.Add(locGroup.GetChild(i));
                }
            }

            if (locators.Count > 0)
            {
                for (int i = 0; i < locators.Count; i++)
                {
                    AttachCrossedFlameQuad(locators[i], Vector3.zero, i);
                }
            }
            else if (themeMetrics != null && themeMetrics.candleLocators.Count > 0)
            {
                GameObject holder = new GameObject("CandleFlames");
                holder.transform.SetParent(themeRoot.transform, false);
                holder.layer = TabletopLayer;

                for (int i = 0; i < themeMetrics.candleLocators.Count; i++)
                {
                    AttachCrossedFlameQuad(holder.transform, themeMetrics.candleLocators[i].localPosition, i);
                }
            }
        }

        private void AttachCrossedFlameQuad(Transform parent, Vector3 localPos, int index)
        {
            Material mat = CreateCandleFlameMaterial(index);
            if (mat != null)
            {
                _candleFlameMaterials.Add(mat);
            }

            float w = NormalizedCandleFlameWidth;
            float h = NormalizedCandleFlameWidth * 1.45f;

            // Uniform-scale pivot prevents non-uniform parent scale shear when rotating crossed quads
            GameObject pivot = new GameObject("CandleFlamePivot_" + index);
            pivot.transform.SetParent(parent, false);
            pivot.transform.localPosition = localPos + new Vector3(0.0f, h * 0.28f, 0.0f);
            pivot.transform.localRotation = Quaternion.identity;
            pivot.transform.localScale = Vector3.one;
            pivot.layer = TabletopLayer;

            Vector3 quadScale = new Vector3(w, h, w);
            float[] yawAngles = new float[] { 0.0f, 60.0f, -60.0f };
            for (int k = 0; k < yawAngles.Length; k++)
            {
                GameObject q = CreateUnitQuad("CandleFlame_" + index + "_" + k, pivot.transform);
                q.transform.localPosition = Vector3.zero;
                q.transform.localRotation = Quaternion.Euler(0.0f, yawAngles[k], 0.0f);
                q.transform.localScale = quadScale;
                ApplyFlameMaterial(q, mat);
            }
        }

        private void ApplyFlameMaterial(GameObject quad, Material mat)
        {
            MeshRenderer mr = quad.GetComponent<MeshRenderer>();
            if (mr != null && mat != null)
            {
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.sortingLayerName = "MapOverlay";
                mr.sortingOrder = 80;
            }
        }

        private Material CreateCandleFlameMaterial(int index)
        {
            Material mat = null;
            if (_sourceCandleFlameMat != null)
            {
                mat = new Material(_sourceCandleFlameMat);
                Shader cached;
                if (mat.shader != null && _bundleShaders.TryGetValue(mat.shader.name, out cached) && cached != null)
                {
                    mat.shader = cached;
                }
            }
            else
            {
                Shader flameShader = ResolveShader("Custom/CK3CandleFlame");
                if (flameShader != null && flameShader.isSupported)
                {
                    mat = new Material(flameShader);
                }
            }

            if (mat != null && mat.HasProperty(PropPhaseOffset))
            {
                mat.SetFloat(PropPhaseOffset, index * 2.13f);
            }
            return mat;
        }

        private void EnsureDeskFrameAndOverlay()
        {
            TabletopTheme desiredTheme = TabletopConfig.Theme;

            // 1. Mode 0: Ancient Scroll / Parchment Backing Under & Around Map (Queue 2950)
            if (_deskFrameObj == null || !_hasDeskFrameTheme || _deskFrameTheme != desiredTheme)
            {
                if (_deskFrameMat != null)
                {
                    Destroy(_deskFrameMat);
                    _deskFrameMat = null;
                }
                if (_deskFrameObj == null)
                {
                    _deskFrameObj = CreateUnitQuad("CK3Tabletop_MapDeskFrame", _stageRoot.transform);
                }

                Material srcMat = desiredTheme == TabletopTheme.WesternMedieval
                    ? _sourceFrameMatWestern
                    : _sourceFrameMatTgp;

                if (srcMat != null)
                {
                    _deskFrameMat = new Material(srcMat);
                    Shader cached;
                    if (_deskFrameMat.shader != null && _bundleShaders.TryGetValue(_deskFrameMat.shader.name, out cached) && cached != null)
                    {
                        _deskFrameMat.shader = cached;
                    }
                }
                else
                {
                    Shader fallback = ResolveShader("Custom/CK3MapDeskFrame") ?? Shader.Find("Sprites/Default");
                    _deskFrameMat = new Material(fallback);
                    _deskFrameMat.color = new Color(0.87f, 0.81f, 0.70f, 1.0f);
                }

                if (_deskFrameMat.HasProperty(PropMode))
                {
                    _deskFrameMat.SetFloat(PropMode, 0.0f);
                }

                MeshRenderer frameRenderer = _deskFrameObj.GetComponent<MeshRenderer>();
                if (frameRenderer != null)
                {
                    frameRenderer.sharedMaterial = _deskFrameMat;
                    frameRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    frameRenderer.receiveShadows = false;
                    frameRenderer.sortingLayerName = "Default";
                    frameRenderer.sortingOrder = -10;
                }

                _deskFrameTheme = desiredTheme;
                _hasDeskFrameTheme = true;
            }

            // 2. Mode 1: Crisp Edge Vignette + Zoom-Out CK3 Tear Paper Transition Above Map (Queue 3050)
            if (_paperOverlayObj == null)
            {
                _paperOverlayObj = CreateUnitQuad("CK3Tabletop_MapPaperOverlay", _stageRoot.transform);

                if (_sourceFrameMatOverlay != null)
                {
                    _paperOverlayMat = new Material(_sourceFrameMatOverlay);
                    Shader cached;
                    if (_paperOverlayMat.shader != null && _bundleShaders.TryGetValue(_paperOverlayMat.shader.name, out cached) && cached != null)
                    {
                        _paperOverlayMat.shader = cached;
                    }
                }
                else
                {
                    Shader fallback = ResolveShader("Custom/CK3MapDeskFrame") ?? Shader.Find("Sprites/Default");
                    _paperOverlayMat = new Material(fallback);
                }

                if (_paperOverlayMat.HasProperty(PropMode))
                {
                    _paperOverlayMat.SetFloat(PropMode, 1.0f);
                }
                if (_paperOverlayMat.HasProperty(PropInnerRect))
                {
                    _paperOverlayMat.SetVector(PropInnerRect, new Vector4(0.0f, 0.0f, 1.0f, 1.0f));
                }
                if (_paperOverlayMat.HasProperty(PropBorderWidth))
                {
                    _paperOverlayMat.SetFloat(PropBorderWidth, 0.026f);
                }

                MeshRenderer overlayRenderer = _paperOverlayObj.GetComponent<MeshRenderer>();
                if (overlayRenderer != null)
                {
                    overlayRenderer.sharedMaterial = _paperOverlayMat;
                    overlayRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    overlayRenderer.receiveShadows = false;
                    overlayRenderer.sortingLayerName = "MapOverlay";
                    overlayRenderer.sortingOrder = 20;
                }
            }
        }

        private GameObject CreateUnitQuad(string name, Transform parent)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.layer = TabletopLayer;

            MeshFilter mf = go.AddComponent<MeshFilter>();
            Mesh mesh = new Mesh();
            mesh.name = name + "_Mesh";
            mesh.vertices = new Vector3[]
            {
                new Vector3(-0.5f, -0.5f, 0.0f),
                new Vector3( 0.5f, -0.5f, 0.0f),
                new Vector3( 0.5f,  0.5f, 0.0f),
                new Vector3(-0.5f,  0.5f, 0.0f)
            };
            mesh.uv = new Vector2[]
            {
                new Vector2(0.0f, 0.0f),
                new Vector2(1.0f, 0.0f),
                new Vector2(1.0f, 1.0f),
                new Vector2(0.0f, 1.0f)
            };
            mesh.normals = new Vector3[]
            {
                Vector3.back,
                Vector3.back,
                Vector3.back,
                Vector3.back
            };
            mesh.triangles = new int[] { 0, 2, 1, 0, 3, 2 };
            mesh.RecalculateBounds();
            mf.sharedMesh = mesh;

            go.AddComponent<MeshRenderer>();
            return go;
        }

        public void ApplyTransformsAndVisuals()
        {
            if (_stageRoot == null) return;

            bool stageActive = TabletopConfig.Enabled && _currentVisibilityAlpha > 0.002f;
            _stageRoot.SetActive(stageActive);
            SyncWorldLayerSwitchEffect(suppressFor3D: stageActive);
            if (!stageActive) return;

            ThemeTableMetrics tm = _metrics.GetTheme(TabletopConfig.Theme);
            float mapW = _currentMapWidth;
            float mapH = _currentMapHeight;
            float mapMinDim = Mathf.Min(mapW, mapH);
            float mapMaxDim = Mathf.Max(mapW, mapH);
            float centerX = mapW * 0.5f;
            float centerY = mapH * 0.5f;

            // Uniform 3D scale fitted tightly to safeClearMapRect (no chair/vase squashing, zero prop clipping!)
            float safeW = Mathf.Max(0.1f, tm.safeClearWidth);
            float safeH = Mathf.Max(0.1f, tm.safeClearHeight);
            float scaleForWidth = mapW / safeW;
            float scaleForHeight = mapH / safeH;
            _currentUniformScale = Mathf.Max(scaleForWidth, scaleForHeight) * BaseFitPadding * TabletopConfig.TableScaleMultiplier;

            // Clean Z separation behind WorldBox Z=0 map plane (zero Z-fighting at all distances).
            // Prefabs are already normalized with CK3's canonical map plane at localY = 0.0,
            // strictly above both the wooden desk (mapSurfaceY = -0.0025/-0.0039) and Western tablecloth (maxY = -0.0028).
            float mapPlaneClearanceZ = Mathf.Clamp(mapMaxDim * 0.0012f, 0.35f, 1.2f);
            float deskFrameZOffset = Mathf.Clamp(mapPlaneClearanceZ * 0.45f, 0.16f, 0.50f);

            if (_activeThemeInstance != null)
            {
                // Under Euler(-90, 0, 0): local (x, y, z) -> uniformScale * (x, z, -y).
                // Align safeClearCenterOffsetXZ directly to (centerX, centerY), keeping localY=0 at MapPlaneZ + mapPlaneClearanceZ.
                float rootX = centerX - tm.safeClearCenterOffsetXZ.x * _currentUniformScale;
                float rootY = centerY - tm.safeClearCenterOffsetXZ.y * _currentUniformScale;
                float rootZ = MapPlaneZ + mapPlaneClearanceZ;

                _activeThemeInstance.transform.position = new Vector3(rootX, rootY, rootZ);
                _activeThemeInstance.transform.rotation = Quaternion.Euler(-90.0f, 0.0f, 0.0f);
                _activeThemeInstance.transform.localScale = Vector3.one * _currentUniformScale;
            }

            // Mode 0: Ancient scroll / parchment backing quad around exact WorldBox map bounds
            if (_deskFrameObj != null)
            {
                float margin = Mathf.Clamp(mapMinDim * 0.092f, 12.0f, 54.0f);
                float frameW = mapW + margin * 2.0f;
                float frameH = mapH + margin * 2.0f;

                _deskFrameObj.transform.position = new Vector3(centerX, centerY, MapPlaneZ + deskFrameZOffset);
                _deskFrameObj.transform.rotation = Quaternion.identity;
                _deskFrameObj.transform.localScale = new Vector3(frameW, frameH, 1.0f);

                if (_deskFrameMat != null)
                {
                    float uMin = margin / frameW;
                    float vMin = margin / frameH;
                    float uMax = (mapW + margin) / frameW;
                    float vMax = (mapH + margin) / frameH;
                    float borderWidthUV = Mathf.Min(uMin, vMin) / 1.22f;

                    if (_deskFrameMat.HasProperty(PropInnerRect))
                    {
                        _deskFrameMat.SetVector(PropInnerRect, new Vector4(uMin, vMin, uMax, vMax));
                    }
                    if (_deskFrameMat.HasProperty(PropBorderWidth))
                    {
                        _deskFrameMat.SetFloat(PropBorderWidth, borderWidthUV);
                    }
                    if (_deskFrameMat.HasProperty(PropEdgeShadowStrength))
                    {
                        _deskFrameMat.SetFloat(PropEdgeShadowStrength, Mathf.Clamp01(0.72f * TabletopConfig.DeskFrameShadowStrength));
                    }
                    if (_deskFrameMat.HasProperty(PropPaperTile))
                    {
                        float tileX = Mathf.Max(2.0f, frameW / 128.0f);
                        float tileY = Mathf.Max(2.0f, frameH / 128.0f);
                        _deskFrameMat.SetVector(PropPaperTile, new Vector4(tileX, tileY, 0.0f, 0.0f));
                    }
                    if (_deskFrameMat.HasProperty(PropGlobalOpacity))
                    {
                        _deskFrameMat.SetFloat(PropGlobalOpacity, _currentVisibilityAlpha);
                    }
                }
            }

            // Mode 1: Edge vignette & zoomed-out CK3 tear-paper transition overlay quad
            if (_paperOverlayObj != null)
            {
                _paperOverlayObj.transform.position = new Vector3(centerX, centerY, MapPlaneZ + PaperOverlayZOffset);
                _paperOverlayObj.transform.rotation = Quaternion.identity;
                _paperOverlayObj.transform.localScale = new Vector3(mapW, mapH, 1.0f);

                if (_paperOverlayMat != null)
                {
                    if (_paperOverlayMat.HasProperty(PropInnerVignetteStrength))
                    {
                        _paperOverlayMat.SetFloat(PropInnerVignetteStrength, Mathf.Clamp01(0.24f * TabletopConfig.DeskFrameShadowStrength));
                    }
                    if (_paperOverlayMat.HasProperty(PropGlobalOpacity))
                    {
                        _paperOverlayMat.SetFloat(PropGlobalOpacity, _currentVisibilityAlpha);
                    }
                }
            }

            ApplyShaderUniforms(tm);
        }

        private void ApplyShaderUniforms(ThemeTableMetrics tm)
        {
            // CK3TabletopBuiltin uses calibrated baked CK3 lights & IBL in Prefab local space
            // (independent of Unity pixelLightCount=0!). Modulate cleanly via Exposure, Warmth, GlobalOpacity.
            float targetExposure = tm.baseExposure * TabletopConfig.LightExposure;
            float warmthSigned = (TabletopConfig.LightWarmth - 0.5f) * 1.4f; // -0.7 .. +0.7, 0 at default 0.5

            for (int i = 0; i < _tabletopMaterials.Count; i++)
            {
                Material mat = _tabletopMaterials[i];
                if (mat == null) continue;

                if (mat.HasProperty(PropGlobalOpacity))
                {
                    mat.SetFloat(PropGlobalOpacity, _currentVisibilityAlpha);
                }
                if (mat.HasProperty(PropExposure))
                {
                    mat.SetFloat(PropExposure, targetExposure);
                }
                if (mat.HasProperty(PropWarmth))
                {
                    mat.SetFloat(PropWarmth, warmthSigned);
                }
                if (mat.HasProperty(PropBrightness))
                {
                    mat.SetFloat(PropBrightness, 1.0f);
                }
            }

            // Update CK3CandleFlame shader uniforms (GPU handles smooth flicker + sway + phase desync!)
            float flameIntensity = 1.85f * TabletopConfig.LightExposure;
            float flickerAmt = Mathf.Clamp(0.16f * TabletopConfig.CandleFlickerStrength, 0.0f, 0.45f);
            for (int i = 0; i < _candleFlameMaterials.Count; i++)
            {
                Material fmat = _candleFlameMaterials[i];
                if (fmat == null) continue;

                if (fmat.HasProperty(PropIntensity))
                {
                    fmat.SetFloat(PropIntensity, flameIntensity);
                }
                if (fmat.HasProperty(PropFlickerAmount))
                {
                    fmat.SetFloat(PropFlickerAmount, flickerAmt);
                }
                if (fmat.HasProperty(PropGlobalOpacity))
                {
                    fmat.SetFloat(PropGlobalOpacity, _currentVisibilityAlpha);
                }
            }
        }

        /// <summary>
        /// Called every frame from TabletopCameraController with the current logical orthoSize.
        /// Updates ZoomedOutCK3 visibility fade and zoomed-out CK3 paper texture transition blend.
        /// </summary>
        public void UpdatePerFrame(float orthoSize, float mapMaxDim)
        {
            float targetVisAlpha = TabletopMath.ComputeTabletopVisibilityAlpha(orthoSize, mapMaxDim);
            if (Mathf.Abs(targetVisAlpha - _currentVisibilityAlpha) > 0.002f)
            {
                _currentVisibilityAlpha = targetVisAlpha;
                ApplyTransformsAndVisuals();
            }

            // Update Phase-2 CK3 Paper Map, Phase-3 CK3 3D Close-Up Terrain/Water, & Curved On-Map Realm Names
            if (PaperMapRenderer.Instance != null)
            {
                PaperMapRenderer.Instance.UpdatePerFrame(orthoSize, mapMaxDim);
            }
            if (CK3Terrain3DRenderer.Instance != null)
            {
                CK3Terrain3DRenderer.Instance.UpdatePerFrame(orthoSize, mapMaxDim);
            }
            if (CK3MapNameRenderer.Instance != null)
            {
                CK3MapNameRenderer.Instance.UpdatePerFrame(orthoSize, mapMaxDim);
            }

            if (_paperOverlayObj != null && _paperOverlayMat != null)
            {
                // Avoid double-blending paper texture when full CK3WorldPaperMap is already covering the map
                float activePaperLerp = PaperMapRenderer.Instance != null ? PaperMapRenderer.Instance.CurrentPaperLerp : 0.0f;
                float paperBlend = (TabletopConfig.PaperMapMode == PaperMapMode.Off)
                    ? TabletopMath.ComputePaperOverlayAlpha(orthoSize, mapMaxDim)
                    : 0.0f;
                float vignetteWeight = (1.0f - activePaperLerp * 0.85f) * 0.24f * TabletopConfig.DeskFrameShadowStrength;
                bool showOverlay = TabletopConfig.Enabled && _currentVisibilityAlpha > 0.004f && (paperBlend > 0.003f || vignetteWeight > 0.01f);

                if (_paperOverlayObj.activeSelf != showOverlay)
                {
                    _paperOverlayObj.SetActive(showOverlay);
                }

                if (showOverlay)
                {
                    if (_paperOverlayMat.HasProperty(PropPaperBlend))
                    {
                        _paperOverlayMat.SetFloat(PropPaperBlend, paperBlend);
                    }
                    if (_paperOverlayMat.HasProperty(PropInnerVignetteStrength))
                    {
                        _paperOverlayMat.SetFloat(PropInnerVignetteStrength, Mathf.Clamp01(vignetteWeight));
                    }
                    if (_paperOverlayMat.HasProperty(PropGlobalOpacity))
                    {
                        _paperOverlayMat.SetFloat(PropGlobalOpacity, _currentVisibilityAlpha);
                    }
                }
            }
        }

        private void HandleThemeChanged()
        {
            RebuildActiveThemeInstance();
            EnsureDeskFrameAndOverlay();
            ApplyTransformsAndVisuals();
        }

        private void HandleEnabledChanged()
        {
            ApplyTransformsAndVisuals();
        }

        private void HandleVisualSettingsChanged()
        {
            ApplyTransformsAndVisuals();
        }

        internal Shader ResolveShader(string shaderName)
        {
            Shader s;
            if (_bundleShaders.TryGetValue(shaderName, out s) && s != null)
            {
                return s;
            }
            return Shader.Find(shaderName);
        }

        private static void SyncWorldLayerSwitchEffect(bool suppressFor3D)
        {
            if (World.world == null || World.world._world_layer_switch_effect == null) return;
            SpriteRenderer sr = World.world._world_layer_switch_effect;
            if (sr.enabled == suppressFor3D)
            {
                sr.enabled = !suppressFor3D;
            }
        }

        private static void SetLayerRecursively(GameObject go, int layer)
        {
            if (go == null) return;
            go.layer = layer;
            Transform t = go.transform;
            for (int i = 0; i < t.childCount; i++)
            {
                SetLayerRecursively(t.GetChild(i).gameObject, layer);
            }
        }

        private void CleanupActiveTheme()
        {
            _tabletopMaterials.Clear();
            for (int i = 0; i < _candleFlameMaterials.Count; i++)
            {
                if (_candleFlameMaterials[i] != null)
                {
                    Destroy(_candleFlameMaterials[i]);
                }
            }
            _candleFlameMaterials.Clear();

            if (_activeThemeInstance != null)
            {
                Destroy(_activeThemeInstance);
                _activeThemeInstance = null;
            }
            _hasActiveTheme = false;
        }

        private void CleanupFrameObjects()
        {
            SyncWorldLayerSwitchEffect(suppressFor3D: false);
            if (_deskFrameMat != null)
            {
                Destroy(_deskFrameMat);
                _deskFrameMat = null;
            }
            if (_deskFrameObj != null)
            {
                Destroy(_deskFrameObj);
                _deskFrameObj = null;
            }
            _hasDeskFrameTheme = false;

            if (_paperOverlayMat != null)
            {
                Destroy(_paperOverlayMat);
                _paperOverlayMat = null;
            }
            if (_paperOverlayObj != null)
            {
                Destroy(_paperOverlayObj);
                _paperOverlayObj = null;
            }
        }
    }
}
