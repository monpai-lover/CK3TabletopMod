using System;
using UnityEngine;

namespace CK3TabletopMod
{
    /// <summary>
    /// Phase 3: CK3 Close-Up 3D Sculpted Terrain & Dynamic Animated Ocean Water Renderer.
    /// - Builds a single high-density 160x160 3D terrain mesh with 4-side sealed skirts (single draw call)
    ///   rendered by Custom/CK3WorldTerrain3D (Opaque, ZWrite On, Queue=2010).
    /// - Renders Custom/CK3WorldWater3D (Transparent, Queue=2990) across the ocean surface:
    ///     * In CK3Terrain3D close-up mode: shimmers over the submerged 3D seabed basin with animated ripples & coastal foam.
    ///     * In VanillaPixel close-up mode (per #21): fills deep_ocean behind WorldBox's shallow/land Tilemaps (SortingLayer Tiles/-100)
    ///       plus a night-synced deep-ocean fallback plate so deep_ocean NEVER punches transparent holes to the desk!
    /// - Smoothly flattens 3D mountains to Z=0 as _FlatMapLerp -> 1 (synchronizing with CK3's triple-scale paper tear transition).
    /// - Exposes bit-exact CPU SampleEntityZ(x, y) so all WorldBox buildings, trees, actors, shadows, boats, fires, and 3D raycasts
    ///   sit flush on the 3D sculpted terrain slopes.
    /// </summary>
    public class CK3Terrain3DRenderer : MonoBehaviour
    {
        public static CK3Terrain3DRenderer Instance { get; private set; }

        private const int MinGridResolution = 160;
        private const int MaxGridResolution = 224;
        private const float BaseMaxElevationUnits = 15.0f;
        private const float DefaultSeaLevel = 0.38f;
        private const float DefaultLandHeightPower = 1.35f;
        private const float DefaultSeaDepthScale = 4.5f;
        private const float SkirtDropZ = 0.0f; // Handled smoothly in CK3WorldTerrain3D.shader via _SkirtDepth * (1 - _FlatMapLerp)

        private GameObject _rootObj;
        private GameObject _terrainObj;
        private MeshFilter _terrainFilter;
        private MeshRenderer _terrainRenderer;
        private Material _terrainMat;
        private Mesh _terrainMesh;
        private int _builtSegX;
        private int _builtSegY;

        private GameObject _waterObj;
        private MeshRenderer _waterRenderer;
        private Material _waterMat;

        // Opaque deep-ocean fallback plate strictly beneath VanillaPixel water/tilemaps (guarantees zero transparent holes!)
        private GameObject _deepOceanPlateObj;
        private MeshRenderer _deepOceanPlateRenderer;
        private Material _deepOceanPlateMat;

        private TabletopTheme _loadedTheme = TabletopTheme.EastAsianTGP;
        private bool _hasLoadedTheme;

        private float _currentFlatMapLerp = 1.0f;
        private float _currentZoomStageT = 0.0f;
        private float _currentEffectiveElevation = 0.0f;
        private float _currentHeightMul = 0.0f;
        private float _seaLevel = DefaultSeaLevel;
        private float _landHeightPower = DefaultLandHeightPower;
        private float _seaDepthScale = DefaultSeaDepthScale;
        private bool _is3DTerrainActive;
        private bool _isWaterActive;
        private bool _was2DGroundHidden;
        private bool _wasVanillaWaterTilemapsHidden;

        // Phase 6/7: Pre-baked O(1) height lookup array + static fast mirrors for 10,000+ actors/frame hot path (0 method calls!)
        public static bool FastElevationActive;
        public static float[] FastUnitLandUp;
        internal static ResidentSurfaceDepth SpriteSurface { get; private set; }
        readonly ResidentSurfaceDepth spriteDepth=new ResidentSurfaceDepth();
        System.Func<float,float,float> vertexHeight;

        float ReadVertex(float x,float y)
        {
            var paper=PaperMapRenderer.Instance;
            return paper!=null ? UnitLift(paper.SampleSmoothHeight01(x,y)) : 0;
        }
        public static int FastLutW;
        public static int FastLutH;
        public static float FastHeightMul;
        public static float FastFlatMapLerp = 1.0f;

        private float[] _unitLandUp;
        private readonly float[] _byteToLandUp = new float[256];
        private int _lutWidth;
        private int _lutHeight;
        private int _bakedLutTerrainVersion = -1;
        private float _bakedLutSeaLevel = -1.0f;
        private float _bakedLutPower = -1.0f;

        // Dirty-tracked material cache (0 Material.Set* calls on static frames!)
        private bool _forceMaterialSync = true;
        private Texture2D _cachedTerrainTex;
        private Texture2D _cachedSmoothTex;
        private Texture2D _cachedPolTex;
        private Texture2D _cachedCityTex;
        private Texture2D _cachedHighlightTex;
        private float _cachedFlatLerp = -1.0f;
        private float _cachedZoomStageT = -1.0f;
        private float _cachedElevScale = -1.0f;
        private float _cachedPolStrength = -1.0f;
        private float _cachedExposure = -1.0f;
        private float _cachedWarmth = -99.0f;
        private int _cachedMapW = -1;
        private int _cachedMapH = -1;
        private float _cachedOpaqueBackdrop = -1.0f;

        // Exact shader property IDs matching Custom/CK3WorldTerrain3D & Custom/CK3WorldWater3D
        private static readonly int PropTerrainDataTex = Shader.PropertyToID("_TerrainDataTex");
        private static readonly int PropSmoothColorTex = Shader.PropertyToID("_SmoothColorTex");
        private static readonly int PropUseSmoothColorTex = Shader.PropertyToID("_UseSmoothColorTex");
        private static readonly int PropWorldColorTex = Shader.PropertyToID("_WorldColorTex");
        private static readonly int PropPoliticalTex = Shader.PropertyToID("_PoliticalTex");
        private static readonly int PropCityBorderTex = Shader.PropertyToID("_CityBorderTex");
        private static readonly int PropHighlightTex = Shader.PropertyToID("_HighlightTex");
        private static readonly int PropSeaLevel = Shader.PropertyToID("_SeaLevel");
        private static readonly int PropElevationScale = Shader.PropertyToID("_ElevationScale");
        private static readonly int PropLandHeightPower = Shader.PropertyToID("_LandHeightPower");
        private static readonly int PropSeaDepthScale = Shader.PropertyToID("_SeaDepthScale");
        private static readonly int PropFlatMapLerp = Shader.PropertyToID("_FlatMapLerp");
        private static readonly int PropZoomStageT = Shader.PropertyToID("_ZoomStageT");
        private static readonly int PropOpaqueBackdropMode = Shader.PropertyToID("_OpaqueBackdropMode");
        private static readonly int PropPoliticalStrength = Shader.PropertyToID("_PoliticalStrength");
        private static readonly int PropMapWorldSize = Shader.PropertyToID("_MapWorldSize");
        private static readonly int PropGlobalOpacity = Shader.PropertyToID("_GlobalOpacity");
        private static readonly int PropBrightness = Shader.PropertyToID("_Brightness");
        private static readonly int PropWarmth = Shader.PropertyToID("_Warmth");

        private static readonly int SunId = Shader.PropertyToID("_SunDir");
        private static readonly int MeshStepId = Shader.PropertyToID("_CK3MeshStep");
        private readonly CK3TerrainLighting _lighting = new CK3TerrainLighting();
        internal Vector4 TerrainSun => _terrainMat != null ? _terrainMat.GetVector(SunId) : Vector4.zero;

        public bool Is3DTerrainVisible
        {
            get { return _is3DTerrainActive && _terrainMat != null; }
        }

        public bool IsElevationActive
        {
            get { return _is3DTerrainActive && _currentEffectiveElevation > 0.15f; }
        }

        public float CurrentFlatMapLerp
        {
            get { return _currentFlatMapLerp; }
        }

        public float CurrentZoomStageT
        {
            get { return _currentZoomStageT; }
        }

        public float CurrentMaxPeakLift
        {
            get { return _is3DTerrainActive ? _currentEffectiveElevation : 0.0f; }
        }

        private void Awake()
        {
            Instance = this;
        }

        private void OnEnable()
        {
            TabletopConfig.OnThemeChanged += HandleThemeOrConfigChanged;
            TabletopConfig.OnTerrain3DSettingsChanged += HandleThemeOrConfigChanged;
            TabletopConfig.OnPaperMapSettingsChanged += HandleThemeOrConfigChanged;
            TabletopConfig.OnVisualSettingsChanged += HandleVisualChanged;
            TabletopConfig.OnEnabledChanged += HandleThemeOrConfigChanged;
        }

        private void OnDisable()
        {
            _lighting.Release();
            TabletopConfig.OnThemeChanged -= HandleThemeOrConfigChanged;
            TabletopConfig.OnTerrain3DSettingsChanged -= HandleThemeOrConfigChanged;
            TabletopConfig.OnPaperMapSettingsChanged -= HandleThemeOrConfigChanged;
            TabletopConfig.OnVisualSettingsChanged -= HandleVisualChanged;
            TabletopConfig.OnEnabledChanged -= HandleThemeOrConfigChanged;
        }

        private void OnDestroy()
        {
            FastElevationActive = false;
            FastUnitLandUp = null;
            FastLutW = 0;
            FastLutH = 0;
            FastHeightMul = 0.0f;
            FastFlatMapLerp = 1.0f;
            RestoreWorldBox2DGround();
            DestroyResources();
            if (Instance == this) Instance = null;
        }

        public void RebuildForWorld()
        {
            _lighting.Release();
            if (World.world == null || MapBox.width <= 0 || MapBox.height <= 0) return;
            _bakedLutTerrainVersion = -1;
            _forceMaterialSync = true;
            EnsureObjectsAndMaterials();
            UpdateTransforms();
            EnsureHeightLutUpToDate();
            SyncMaterialProperties();
        }

        private void EnsureHeightLutUpToDate()
        {
            PaperMapRenderer paper = PaperMapRenderer.Instance;
            if (paper == null) return;
            byte[] elevBytes = paper.SmoothElevBytes;
            int w = paper.TexWidth;
            int h = paper.TexHeight;
            if (elevBytes == null || w <= 0 || h <= 0) return;

            bool needsBake = _unitLandUp == null || _lutWidth != w || _lutHeight != h ||
                             _bakedLutTerrainVersion != paper.TerrainVersion ||
                             !Mathf.Approximately(_bakedLutSeaLevel, _seaLevel) ||
                             !Mathf.Approximately(_bakedLutPower, _landHeightPower);
            if (!needsBake) return;

            int total = w * h;
            if (_unitLandUp == null || _unitLandUp.Length != total)
            {
                _unitLandUp = new float[total];
            }

            // Precompute 256-entry power curve table (only 256 Pow calls total for a 1.17M tile map!)
            float invLandRange = 1.0f / Mathf.Max(0.001f, 1.0f - _seaLevel);
            for (int b = 0; b < 256; b++)
            {
                float h01 = b * (1.0f / 255.0f);
                if (h01 <= _seaLevel)
                {
                    _byteToLandUp[b] = 0.0f;
                }
                else
                {
                    float landNorm = Mathf.Clamp01((h01 - _seaLevel) * invLandRange);
                    _byteToLandUp[b] = Mathf.Pow(landNorm, _landHeightPower) * BaseMaxElevationUnits;
                }
            }

            for (int i = 0; i < total; i++)
            {
                _unitLandUp[i] = _byteToLandUp[elevBytes[i]];
            }

            _lutWidth = w;
            _lutHeight = h;
            _bakedLutTerrainVersion = paper.TerrainVersion;
            _bakedLutSeaLevel = _seaLevel;
            _bakedLutPower = _landHeightPower;

            SpriteSurface=null;
            if (_builtSegX>0 && _builtSegY>0 && w==MapBox.width && h==MapBox.height && w>1 && h>1)
            {
                if(vertexHeight==null)vertexHeight=ReadVertex;
                spriteDepth.Reset(w,h,_builtSegX,_builtSegY,vertexHeight);
                SpriteSurface=spriteDepth;
            }
            FastUnitLandUp = _unitLandUp;
            FastLutW = _lutWidth;
            FastLutH = _lutHeight;
        }

        /// <summary>
        /// Computes exact 3D terrain vertex Z displacement (WorldBox -Z is UP toward camera).
        /// In Phase 6 single-pass water, water vertices stay cleanly at Z=0 while land rises smoothly.
        /// </summary>
        public float ComputeTerrainVertexZ(float normalizedHeight01)
        {
            float flatFactor = 1.0f - _currentFlatMapLerp;
            if (flatFactor <= 0.001f) return TabletopStageManager.MapPlaneZ;

            return TabletopStageManager.MapPlaneZ - UnitLift(normalizedHeight01) *
                TabletopConfig.Terrain3DElevationScale * flatFactor;
        }

        // Local occupation surfaces follow the exact mesh and height curve.
        internal int GridColumns { get { return _builtSegX; } }
        internal int GridRows { get { return _builtSegY; } }
        internal float UnitLift(float normalizedHeight01)
        {
            if (normalizedHeight01<=_seaLevel) return 0;
            float landNorm=Mathf.Clamp01((normalizedHeight01-_seaLevel)/Mathf.Max(.001f,1f-_seaLevel));
            return Mathf.Pow(landNorm,_landHeightPower)*BaseMaxElevationUnits;
        }

        /// <summary>
        /// Phase 6 O(1) pre-baked LUT entity Z lookup (0 Mathf.Pow calls per entity!).
        /// </summary>
        public float SampleEntityZ(float worldX, float worldY)
        {
            if (!_is3DTerrainActive || _currentEffectiveElevation <= 0.05f || _unitLandUp == null || _lutWidth <= 0 || _lutHeight <= 0)
            {
                return TabletopStageManager.MapPlaneZ;
            }

            int x = (int)worldX;
            if (x < 0) x = 0;
            else if (x >= _lutWidth) x = _lutWidth - 1;

            int y = (int)worldY;
            if (y < 0) y = 0;
            else if (y >= _lutHeight) y = _lutHeight - 1;

            float up = _unitLandUp[y * _lutWidth + x];
            return up > 0.0f ? (TabletopStageManager.MapPlaneZ - up * _currentHeightMul) : TabletopStageManager.MapPlaneZ;
        }

        public void UpdatePerFrame(float orthoSize, float mapMaxDim)
        {
            if (CK3NativeEngine.IsActive)
            {
                SetAllInactive();
                return;
            }
            if (SmoothLoader.isLoading() || World.world == null || MapBox.width <= 0 || MapBox.height <= 0 || !TabletopConfig.Enabled)
            {
                SetAllInactive();
                RestoreWorldBox2DGround();
                return;
            }

            EnsureObjectsAndMaterials();
            UpdateTransforms();
            EnsureHeightLutUpToDate();

            // Unified 3-Stage Zoom Curve: Mid-zoom keeps full 3D mountains while filling rich political colors!
            _currentZoomStageT = TabletopMath.ComputeZoomStageT(orthoSize, mapMaxDim, isNativeCK3: false);
            float paperLerp = PaperMapRenderer.Instance != null ? PaperMapRenderer.Instance.CurrentPaperLerp : 0.0f;
            _currentFlatMapLerp = Mathf.Clamp01(Mathf.InverseLerp(0.04f, 0.85f, paperLerp));

            bool wantCK3Terrain3D = TabletopConfig.CloseUpStyle == CloseUpTerrainStyle.CK3Terrain3D && _terrainMat != null;
            bool show3DTerrain = wantCK3Terrain3D && paperLerp < 0.992f;
            bool showVanillaPixelWater = !wantCK3Terrain3D && _waterMat != null && paperLerp < 0.992f;
            bool showDeepOceanPlate = !wantCK3Terrain3D && paperLerp < 0.992f;

            _is3DTerrainActive = show3DTerrain;
            // Phase 6 (#57): In CK3Terrain3D mode, unified single-pass water is rendered inside CK3WorldTerrain3D.shader!
            // Shut down _waterObj completely in 3D mode (ZERO full-screen transparent overdraw!), keeping it ONLY for VanillaPixel mode!
            _isWaterActive = showVanillaPixelWater;
            _currentHeightMul = show3DTerrain
                ? TabletopConfig.Terrain3DElevationScale * (1.0f - _currentFlatMapLerp)
                : 0.0f;
            _currentEffectiveElevation = BaseMaxElevationUnits * _currentHeightMul;

            FastFlatMapLerp = _currentFlatMapLerp;
            FastHeightMul = _currentHeightMul;
            FastElevationActive = _is3DTerrainActive && _currentEffectiveElevation > 0.15f && _unitLandUp != null && _lutWidth > 0 && _lutHeight > 0;

            if (_rootObj != null && !_rootObj.activeSelf) _rootObj.SetActive(true);

            if (_terrainObj != null && _terrainObj.activeSelf != show3DTerrain)
            {
                _terrainObj.SetActive(show3DTerrain);
            }

            if (_waterObj != null)
            {
                if (_waterObj.activeSelf != _isWaterActive)
                {
                    _waterObj.SetActive(_isWaterActive);
                }

                if (_isWaterActive && _waterRenderer != null)
                {
                    // VanillaPixel mode: sits cleanly behind land Tilemaps to fill ALL water depths with live CK3 water!
                    _waterObj.transform.position = new Vector3(0.0f, 0.0f, TabletopStageManager.MapPlaneZ + 0.015f);
                    _waterRenderer.sortingLayerName = "Tiles";
                    _waterRenderer.sortingOrder = -100;
                }
            }

            if (_deepOceanPlateObj != null)
            {
                if (_deepOceanPlateObj.activeSelf != showDeepOceanPlate)
                {
                    _deepOceanPlateObj.SetActive(showDeepOceanPlate);
                }
                if (showDeepOceanPlate && _deepOceanPlateMat != null && World.world.era_manager != null)
                {
                    float nightMod = World.world.era_manager.getNightMod();
                    Color oceanCol = Toolbox.blendColor(Toolbox.color_night, Toolbox.color_ocean, nightMod);
                    oceanCol.a = 1.0f;
                    _deepOceanPlateMat.color = oceanCol;
                }
            }

            // Phase 5 (#52): In VanillaPixel mode, hide close_ocean / shallow_waters / border_water / border_water_runup
            // TilemapRenderers (never SetActive!) so ALL ocean depths & rivers showcase live CK3 animated water under crisp pixel land!
            if (showVanillaPixelWater)
            {
                SetVanillaWaterTilemapRenderersVisible(false);
                _wasVanillaWaterTilemapsHidden = true;
            }
            else if (_wasVanillaWaterTilemapsHidden)
            {
                SetVanillaWaterTilemapRenderersVisible(true);
                _wasVanillaWaterTilemapsHidden = false;
            }

            SyncMaterialProperties();
            var paper = PaperMapRenderer.Instance;
            if (show3DTerrain && paper != null)
            {
                _lighting.Sync(TabletopStageManager.Instance?.TerrainHeightShader, _terrainMesh,
                    paper.TerrainDataTex, paper.TerrainVersion, MapBox.width, MapBox.height, TerrainSun,
                    _cachedElevScale, _seaLevel, _landHeightPower, _seaDepthScale, _currentZoomStageT, _currentFlatMapLerp);
            }
            else _lighting.Hide();
        }

        public bool ShouldSuppressVanillaZoneLayer()
        {
            if (!TabletopConfig.Enabled) return false;
            bool fullPaperCovers = PaperMapRenderer.Instance != null && PaperMapRenderer.Instance.CurrentPaperLerp >= 0.96f;
            return _is3DTerrainActive || fullPaperCovers;
        }

        /// <summary>
        /// Called from QualityChanger.update() Postfix to suppress flat 2D Tilemaps/WorldLayer/ZoneLayer
        /// when CK3 3D Sculpted Terrain or Full Paper Map owns the ground plane, and restore them cleanly otherwise.
        /// </summary>
        public void SyncWorldBox2DGroundVisibility()
        {
            if (World.world == null) return;

            bool fullPaperCovers = PaperMapRenderer.Instance != null && PaperMapRenderer.Instance.CurrentPaperLerp >= 0.96f;
            bool suppress2DGround = ShouldSuppressVanillaZoneLayer();

            if (suppress2DGround)
            {
                _was2DGroundHidden = true;

                if (World.world.tilemap != null)
                {
                    World.world.tilemap.enableTiles(false);
                }
                if (World.world.world_layer != null)
                {
                    World.world.world_layer.setRendererEnabled(false);
                }
                if (World.world.world_layer_edges != null)
                {
                    World.world.world_layer_edges.setRendererEnabled(false);
                }
                // Hide flat Z=0 political zone overlay since 3D terrain & paper map drape CK3 political borders cleanly!
                if (World.world.zone_calculator != null && World.world.zone_calculator.sprRnd != null)
                {
                    World.world.zone_calculator.sprRnd.enabled = false;
                }
                // Keep antique paper map clean from neon minimap dots when zoomed out
                if (fullPaperCovers && World.world.unit_layer != null)
                {
                    World.world.unit_layer.setRendererEnabled(false);
                }
            }
            else if (_was2DGroundHidden)
            {
                RestoreWorldBox2DGround();
            }
        }

        public void RestoreWorldBox2DGround()
        {
            if (World.world == null) return;

            if (_wasVanillaWaterTilemapsHidden)
            {
                SetVanillaWaterTilemapRenderersVisible(true);
                _wasVanillaWaterTilemapsHidden = false;
            }

            if (!_was2DGroundHidden) return;
            _was2DGroundHidden = false;

            if (World.world.world_layer_edges != null)
            {
                World.world.world_layer_edges.setRendererEnabled(true);
            }
            if (World.world.zone_calculator != null && World.world.zone_calculator.sprRnd != null)
            {
                World.world.zone_calculator.sprRnd.enabled = true;
            }
            if (World.world.unit_layer != null)
            {
                World.world.unit_layer.setRendererEnabled(true);
            }
            if (World.world.quality_changer != null)
            {
                bool lowRes = World.world.quality_changer.isLowRes();
                if (World.world.tilemap != null) World.world.tilemap.enableTiles(!lowRes);
                if (World.world.world_layer != null) World.world.world_layer.setRendererEnabled(lowRes);
            }
        }

        private static void SetVanillaWaterTilemapRenderersVisible(bool visible)
        {
            if (World.world == null || World.world.tilemap == null || World.world.tilemap._layers == null) return;
            var layers = World.world.tilemap._layers;

            SetTileLayerRendererEnabled(layers, TileLibrary.close_ocean, visible);
            SetTileLayerRendererEnabled(layers, TileLibrary.shallow_waters, visible);
            if (AssetManager.tiles != null)
            {
                SetTileLayerRendererEnabled(layers, AssetManager.tiles.get("border_water"), visible);
                SetTileLayerRendererEnabled(layers, AssetManager.tiles.get("border_water_runup"), visible);
            }
        }

        private static void SetTileLayerRendererEnabled(System.Collections.Generic.Dictionary<int, TilemapExtended> layers, TileTypeBase tileType, bool enabled)
        {
            if (tileType == null) return;
            TilemapExtended layer;
            if (!layers.TryGetValue(tileType.render_z, out layer) || layer == null) return;
            Renderer r = layer.GetComponent<Renderer>();
            if (r != null && r.enabled != enabled)
            {
                r.enabled = enabled;
            }
        }

        private void EnsureObjectsAndMaterials()
        {
            TabletopStageManager stage = TabletopStageManager.Instance;
            if (stage == null) return;

            if (_rootObj == null)
            {
                _rootObj = new GameObject("CK3Tabletop_Terrain3DRoot");
                DontDestroyOnLoad(_rootObj);
                _rootObj.layer = TabletopStageManager.TabletopLayer;
            }

            // 1. Dynamic high-density UInt32 3D terrain mesh (192..320 per axis) with 4-side sealed skirts
            if (_terrainObj == null)
            {
                _terrainObj = new GameObject("CK3WorldTerrain3D_Mesh");
                _terrainObj.transform.SetParent(_rootObj.transform, false);
                _terrainObj.layer = TabletopStageManager.TabletopLayer;

                _terrainFilter = _terrainObj.AddComponent<MeshFilter>();
                _terrainRenderer = _terrainObj.AddComponent<MeshRenderer>();
                _terrainRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _terrainRenderer.receiveShadows = false;
            }
            EnsureTerrainMeshResolution();

            // 2. 3D dynamic CK3 ocean water surface quad
            if (_waterObj == null)
            {
                _waterObj = new GameObject("CK3WorldWater3D_Quad");
                _waterObj.transform.SetParent(_rootObj.transform, false);
                _waterObj.layer = TabletopStageManager.TabletopLayer;

                MeshFilter wmf = _waterObj.AddComponent<MeshFilter>();
                wmf.sharedMesh = BuildUnitQuad01("CK3WorldWater3D_QuadMesh");

                _waterRenderer = _waterObj.AddComponent<MeshRenderer>();
                _waterRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _waterRenderer.receiveShadows = false;
                _waterRenderer.sortingLayerName = "Tiles";
                _waterRenderer.sortingOrder = 50;
            }

            // 3. Opaque deep-ocean fallback plate for VanillaPixel close-up mode
            if (_deepOceanPlateObj == null)
            {
                _deepOceanPlateObj = new GameObject("CK3DeepOceanBackingPlate");
                _deepOceanPlateObj.transform.SetParent(_rootObj.transform, false);
                _deepOceanPlateObj.layer = TabletopStageManager.TabletopLayer;

                MeshFilter pmf = _deepOceanPlateObj.AddComponent<MeshFilter>();
                pmf.sharedMesh = BuildUnitQuad01("CK3DeepOceanPlate_Mesh");

                _deepOceanPlateRenderer = _deepOceanPlateObj.AddComponent<MeshRenderer>();
                _deepOceanPlateRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _deepOceanPlateRenderer.receiveShadows = false;
                _deepOceanPlateRenderer.sortingLayerName = "Default";
                _deepOceanPlateRenderer.sortingOrder = -2;

                Shader unlit = Shader.Find("Unlit/Color") ?? Shader.Find("Sprites/Default");
                _deepOceanPlateMat = new Material(unlit);
                _deepOceanPlateMat.color = Toolbox.color_ocean;
                _deepOceanPlateRenderer.sharedMaterial = _deepOceanPlateMat;
            }

            if (!stage.IsBundleLoaded) return;

            TabletopTheme desiredTheme = TabletopConfig.Theme;
            if (!_hasLoadedTheme || _loadedTheme != desiredTheme || _terrainMat == null || _waterMat == null)
            {
                if (_terrainMat != null) { Destroy(_terrainMat); _terrainMat = null; }
                if (_waterMat != null) { Destroy(_waterMat); _waterMat = null; }

                _terrainMat = stage.CreateTerrain3DMaterial(desiredTheme);
                _waterMat = stage.CreateWater3DMaterial(desiredTheme);

                if (_terrainMat != null)
                {
                    if (_terrainMat.HasProperty(PropSeaLevel)) _seaLevel = _terrainMat.GetFloat(PropSeaLevel);
                    if (_terrainMat.HasProperty(PropLandHeightPower)) _landHeightPower = _terrainMat.GetFloat(PropLandHeightPower);
                    if (_terrainMat.HasProperty(PropSeaDepthScale)) _seaDepthScale = _terrainMat.GetFloat(PropSeaDepthScale);
                    if (_terrainRenderer != null) _terrainRenderer.sharedMaterial = _terrainMat;
                }
                if (_waterMat != null && _waterRenderer != null)
                {
                    _waterRenderer.sharedMaterial = _waterMat;
                }

                _loadedTheme = desiredTheme;
                _hasLoadedTheme = true;
                _forceMaterialSync = true;
            }
        }

        private void EnsureTerrainMeshResolution()
        {
            if (_terrainFilter == null) return;
            int w = MapBox.width > 0 ? MapBox.width : MinGridResolution;
            int h = MapBox.height > 0 ? MapBox.height : MinGridResolution;

            // Preserve proportional vertex density on 2:1 wide maps (e.g. 1536x768 -> 512x256 UInt32 single draw call!)
            float aspect = (float)w / Mathf.Max(1, h);
            int targetX;
            int targetY;
            if (aspect >= 1.25f)
            {
                targetY = Mathf.Clamp(h, MinGridResolution, 256);
                targetX = Mathf.Clamp(Mathf.RoundToInt(targetY * aspect), MinGridResolution, 512);
            }
            else if (aspect <= 0.80f)
            {
                targetX = Mathf.Clamp(w, MinGridResolution, 256);
                targetY = Mathf.Clamp(Mathf.RoundToInt(targetX / Mathf.Max(0.25f, aspect)), MinGridResolution, 512);
            }
            else
            {
                targetX = Mathf.Clamp(w, MinGridResolution, MaxGridResolution);
                targetY = Mathf.Clamp(h, MinGridResolution, MaxGridResolution);
            }

            if (_terrainMesh != null && _builtSegX == targetX && _builtSegY == targetY)
            {
                return;
            }

            if (_terrainMesh != null)
            {
                Destroy(_terrainMesh);
                _terrainMesh = null;
            }

            _terrainMesh = BuildGridWithSkirtMesh(targetX, targetY, SkirtDropZ);
            _terrainFilter.sharedMesh = _terrainMesh;
            _bakedLutTerrainVersion=-1;
            _builtSegX = targetX;
            _builtSegY = targetY;
        }

        private void UpdateTransforms()
        {
            if (MapBox.width <= 0 || MapBox.height <= 0) return;
            EnsureTerrainMeshResolution();

            Vector3 mapScale = new Vector3(MapBox.width, MapBox.height, 1.0f);
            if (_terrainObj != null)
            {
                _terrainObj.transform.position = new Vector3(0.0f, 0.0f, TabletopStageManager.MapPlaneZ);
                _terrainObj.transform.rotation = Quaternion.identity;
                _terrainObj.transform.localScale = mapScale;
            }
            if (_waterObj != null)
            {
                _waterObj.transform.rotation = Quaternion.identity;
                _waterObj.transform.localScale = mapScale;
            }
            if (_deepOceanPlateObj != null)
            {
                _deepOceanPlateObj.transform.position = new Vector3(0.0f, 0.0f, TabletopStageManager.MapPlaneZ + 0.04f);
                _deepOceanPlateObj.transform.rotation = Quaternion.identity;
                _deepOceanPlateObj.transform.localScale = mapScale;
            }
        }

        private void SyncMaterialProperties()
        {
            PaperMapRenderer paper = PaperMapRenderer.Instance;
            Texture2D terrainTex = paper != null ? paper.TerrainDataTex : null;
            Texture2D smoothColorTex = paper != null ? paper.SmoothColorTex : null;
            Texture2D polTex = paper != null ? paper.PoliticalTex : null;
            Texture2D cityTex = paper != null ? paper.CityBorderTex : null;
            Texture2D highlightTex = paper != null ? paper.HighlightTex : null;

            float elevScale = BaseMaxElevationUnits * TabletopConfig.Terrain3DElevationScale;
            float polStrength = TabletopConfig.PaperPoliticalStrength;
            float exposure = TabletopConfig.LightExposure;
            float warmthSigned = (TabletopConfig.LightWarmth - 0.5f) * 1.4f;
            float opaqueBackdrop = _is3DTerrainActive ? 0.0f : 1.0f;

            bool modeFlipped = Mathf.Abs(opaqueBackdrop - _cachedOpaqueBackdrop) > 0.01f;
            // Phase 6 dirty-tracking: skip ALL Material.Set* calls on frames where nothing changed!
            bool texturesChanged = _forceMaterialSync || modeFlipped ||
                terrainTex != _cachedTerrainTex ||
                smoothColorTex != _cachedSmoothTex ||
                polTex != _cachedPolTex ||
                cityTex != _cachedCityTex ||
                highlightTex != _cachedHighlightTex;

            bool uniformsChanged = _forceMaterialSync || modeFlipped ||
                Mathf.Abs(_currentFlatMapLerp - _cachedFlatLerp) > 0.0004f ||
                Mathf.Abs(_currentZoomStageT - _cachedZoomStageT) > 0.0004f ||
                Mathf.Abs(elevScale - _cachedElevScale) > 0.0005f ||
                Mathf.Abs(polStrength - _cachedPolStrength) > 0.0005f ||
                Mathf.Abs(exposure - _cachedExposure) > 0.0005f ||
                Mathf.Abs(warmthSigned - _cachedWarmth) > 0.0005f ||
                MapBox.width != _cachedMapW ||
                MapBox.height != _cachedMapH;

            if (!texturesChanged && !uniformsChanged) return;

            if (_terrainMat != null && _is3DTerrainActive)
            {
                if (texturesChanged)
                {
                    Texture2D worldTex = (World.world != null && World.world.world_layer != null) ? World.world.world_layer.texture : null;
                    if (terrainTex != null && _terrainMat.HasProperty(PropTerrainDataTex)) _terrainMat.SetTexture(PropTerrainDataTex, terrainTex);
                    if (smoothColorTex != null && _terrainMat.HasProperty(PropSmoothColorTex))
                    {
                        _terrainMat.SetTexture(PropSmoothColorTex, smoothColorTex);
                        if (_terrainMat.HasProperty(PropUseSmoothColorTex)) _terrainMat.SetFloat(PropUseSmoothColorTex, 1.0f);
                    }
                    else if (_terrainMat.HasProperty(PropUseSmoothColorTex))
                    {
                        _terrainMat.SetFloat(PropUseSmoothColorTex, 0.0f);
                    }
                    if (worldTex != null && _terrainMat.HasProperty(PropWorldColorTex)) _terrainMat.SetTexture(PropWorldColorTex, smoothColorTex != null ? smoothColorTex : worldTex);
                    if (polTex != null && _terrainMat.HasProperty(PropPoliticalTex)) _terrainMat.SetTexture(PropPoliticalTex, polTex);
                    if (cityTex != null && _terrainMat.HasProperty(PropCityBorderTex)) _terrainMat.SetTexture(PropCityBorderTex, cityTex);
                    if (highlightTex != null && _terrainMat.HasProperty(PropHighlightTex)) _terrainMat.SetTexture(PropHighlightTex, highlightTex);
                }

                if (uniformsChanged)
                {
                    Vector4 worldSize = new Vector4(MapBox.width, MapBox.height, 1.0f / Mathf.Max(1f, MapBox.width), 1.0f / Mathf.Max(1f, MapBox.height));
                    if (_terrainMat.HasProperty(PropSeaLevel)) _terrainMat.SetFloat(PropSeaLevel, _seaLevel);
                    if (_terrainMat.HasProperty(PropElevationScale)) _terrainMat.SetFloat(PropElevationScale, elevScale);
                    if (_terrainMat.HasProperty(PropLandHeightPower)) _terrainMat.SetFloat(PropLandHeightPower, _landHeightPower);
                    if (_terrainMat.HasProperty(PropSeaDepthScale)) _terrainMat.SetFloat(PropSeaDepthScale, _seaDepthScale);
                    if (_terrainMat.HasProperty(PropFlatMapLerp)) _terrainMat.SetFloat(PropFlatMapLerp, _currentFlatMapLerp);
                    if (_terrainMat.HasProperty(PropZoomStageT)) _terrainMat.SetFloat(PropZoomStageT, _currentZoomStageT);
                    if (_terrainMat.HasProperty(PropPoliticalStrength)) _terrainMat.SetFloat(PropPoliticalStrength, polStrength);
                    if (_terrainMat.HasProperty(PropMapWorldSize)) _terrainMat.SetVector(PropMapWorldSize, worldSize);
                    if (_builtSegX > 0 && _builtSegY > 0 && TabletopStageManager.Instance?.TerrainHeightShader != null)
                        _terrainMat.SetVector(MeshStepId, new Vector4(1f / _builtSegX, 1f / _builtSegY,
                            _builtSegX * 0.5f / MapBox.width, _builtSegY * 0.5f / MapBox.height));
                    if (_terrainMat.HasProperty(PropBrightness)) _terrainMat.SetFloat(PropBrightness, exposure);
                    if (_terrainMat.HasProperty(PropWarmth)) _terrainMat.SetFloat(PropWarmth, warmthSigned);
                }
            }

            if (_waterMat != null && _isWaterActive)
            {
                if (texturesChanged && terrainTex != null && _waterMat.HasProperty(PropTerrainDataTex))
                {
                    _waterMat.SetTexture(PropTerrainDataTex, terrainTex);
                }
                if (uniformsChanged)
                {
                    if (_waterMat.HasProperty(PropSeaLevel)) _waterMat.SetFloat(PropSeaLevel, _seaLevel);
                    if (_waterMat.HasProperty(PropFlatMapLerp)) _waterMat.SetFloat(PropFlatMapLerp, _currentFlatMapLerp);
                    if (_waterMat.HasProperty(PropOpaqueBackdropMode)) _waterMat.SetFloat(PropOpaqueBackdropMode, opaqueBackdrop);
                    if (_waterMat.HasProperty(PropGlobalOpacity)) _waterMat.SetFloat(PropGlobalOpacity, 1.0f);
                    if (_waterMat.HasProperty(PropBrightness)) _waterMat.SetFloat(PropBrightness, exposure);
                    if (_waterMat.HasProperty(PropWarmth)) _waterMat.SetFloat(PropWarmth, warmthSigned);
                }
            }

            _forceMaterialSync = false;
            _cachedTerrainTex = terrainTex;
            _cachedSmoothTex = smoothColorTex;
            _cachedPolTex = polTex;
            _cachedCityTex = cityTex;
            _cachedHighlightTex = highlightTex;
            _cachedFlatLerp = _currentFlatMapLerp;
            _cachedZoomStageT = _currentZoomStageT;
            _cachedElevScale = elevScale;
            _cachedPolStrength = polStrength;
            _cachedExposure = exposure;
            _cachedWarmth = warmthSigned;
            _cachedOpaqueBackdrop = opaqueBackdrop;
            _cachedMapW = MapBox.width;
            _cachedMapH = MapBox.height;
        }

        /// <summary>
        /// Generates a single high-density [0..1]x[0..1] mesh with 4-side sealed vertical skirts.
        /// Surface vertices have color.a = 1.0 (displaced in vertex shader); skirt bottom vertices have color.a = 0.0 (pinned down to +skirtDropZ).
        /// </summary>
        private static Mesh BuildGridWithSkirtMesh(int segX, int segY, float skirtDropZ)
        {
            int vx = segX + 1;
            int vy = segY + 1;
            int surfaceVertCount = vx * vy;
            int skirtRingCount = 2 * vx + 2 * vy; // duplicate perimeter vertices for clean skirt quads
            int totalVerts = surfaceVertCount + skirtRingCount;

            Vector3[] verts = new Vector3[totalVerts];
            Vector2[] uvs = new Vector2[totalVerts];
            Color32[] cols = new Color32[totalVerts];

            // 1. Surface grid vertices (facing -Z toward camera)
            for (int y = 0; y < vy; y++)
            {
                float v = (float)y / segY;
                int row = y * vx;
                for (int x = 0; x < vx; x++)
                {
                    float u = (float)x / segX;
                    int idx = row + x;
                    verts[idx] = new Vector3(u, v, 0.0f);
                    uvs[idx] = new Vector2(u, v);
                    cols[idx] = new Color32(255, 255, 255, 255); // alpha=1 -> displaced surface vertex
                }
            }

            // 2. Skirt bottom vertices along all 4 perimeter edges (alpha=0 -> pinned at z = +skirtDropZ)
            int skirtCursor = surfaceVertCount;
            int bottomEdgeStart = skirtCursor;
            for (int x = 0; x < vx; x++)
            {
                float u = (float)x / segX;
                verts[skirtCursor] = new Vector3(u, 0.0f, skirtDropZ);
                uvs[skirtCursor] = new Vector2(u, 0.0f);
                cols[skirtCursor] = new Color32(180, 170, 155, 0);
                skirtCursor++;
            }
            int topEdgeStart = skirtCursor;
            for (int x = 0; x < vx; x++)
            {
                float u = (float)x / segX;
                verts[skirtCursor] = new Vector3(u, 1.0f, skirtDropZ);
                uvs[skirtCursor] = new Vector2(u, 1.0f);
                cols[skirtCursor] = new Color32(180, 170, 155, 0);
                skirtCursor++;
            }
            int leftEdgeStart = skirtCursor;
            for (int y = 0; y < vy; y++)
            {
                float v = (float)y / segY;
                verts[skirtCursor] = new Vector3(0.0f, v, skirtDropZ);
                uvs[skirtCursor] = new Vector2(0.0f, v);
                cols[skirtCursor] = new Color32(180, 170, 155, 0);
                skirtCursor++;
            }
            int rightEdgeStart = skirtCursor;
            for (int y = 0; y < vy; y++)
            {
                float v = (float)y / segY;
                verts[skirtCursor] = new Vector3(1.0f, v, skirtDropZ);
                uvs[skirtCursor] = new Vector2(1.0f, v);
                cols[skirtCursor] = new Color32(180, 170, 155, 0);
                skirtCursor++;
            }

            int surfaceQuadCount = segX * segY;
            int skirtQuadCount = 2 * segX + 2 * segY;
            int[] tris = new int[(surfaceQuadCount + skirtQuadCount) * 6];
            int t = 0;

            // Surface triangles (front face points toward -Z camera: (bl, tr, br) & (bl, tl, tr))
            for (int y = 0; y < segY; y++)
            {
                int row0 = y * vx;
                int row1 = (y + 1) * vx;
                for (int x = 0; x < segX; x++)
                {
                    int bl = row0 + x;
                    int br = bl + 1;
                    int tl = row1 + x;
                    int tr = tl + 1;

                    tris[t++] = bl;
                    tris[t++] = tr;
                    tris[t++] = br;
                    tris[t++] = bl;
                    tris[t++] = tl;
                    tris[t++] = tr;
                }
            }

            // Skirt quads (facing outward on south, north, west, east edges)
            // South edge (y=0, normal -Y)
            for (int x = 0; x < segX; x++)
            {
                int top0 = x;
                int top1 = x + 1;
                int bot0 = bottomEdgeStart + x;
                int bot1 = bottomEdgeStart + x + 1;
                tris[t++] = top0; tris[t++] = top1; tris[t++] = bot1;
                tris[t++] = top0; tris[t++] = bot1; tris[t++] = bot0;
            }
            // North edge (y=segY, normal +Y)
            int lastRow = segY * vx;
            for (int x = 0; x < segX; x++)
            {
                int top0 = lastRow + x;
                int top1 = lastRow + x + 1;
                int bot0 = topEdgeStart + x;
                int bot1 = topEdgeStart + x + 1;
                tris[t++] = top0; tris[t++] = bot1; tris[t++] = top1;
                tris[t++] = top0; tris[t++] = bot0; tris[t++] = bot1;
            }
            // West edge (x=0, normal -X)
            for (int y = 0; y < segY; y++)
            {
                int top0 = y * vx;
                int top1 = (y + 1) * vx;
                int bot0 = leftEdgeStart + y;
                int bot1 = leftEdgeStart + y + 1;
                tris[t++] = top0; tris[t++] = bot1; tris[t++] = top1;
                tris[t++] = top0; tris[t++] = bot0; tris[t++] = bot1;
            }
            // East edge (x=segX, normal +X)
            for (int y = 0; y < segY; y++)
            {
                int top0 = y * vx + segX;
                int top1 = (y + 1) * vx + segX;
                int bot0 = rightEdgeStart + y;
                int bot1 = rightEdgeStart + y + 1;
                tris[t++] = top0; tris[t++] = top1; tris[t++] = bot1;
                tris[t++] = top0; tris[t++] = bot1; tris[t++] = bot0;
            }

            Mesh mesh = new Mesh();
            mesh.name = "CK3WorldTerrain3D_GridMesh";
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.colors32 = cols;
            mesh.triangles = tris;
            // Generous local bounds covering full vertical mountain displacement so frustum culling never drops elevated peaks!
            mesh.bounds = new Bounds(new Vector3(0.5f, 0.5f, 0.0f), new Vector3(1.2f, 1.2f, 80.0f));
            return mesh;
        }

        private static Mesh BuildUnitQuad01(string name)
        {
            Mesh mesh = new Mesh();
            mesh.name = name;
            mesh.vertices = new Vector3[]
            {
                new Vector3(0.0f, 0.0f, 0.0f),
                new Vector3(1.0f, 0.0f, 0.0f),
                new Vector3(1.0f, 1.0f, 0.0f),
                new Vector3(0.0f, 1.0f, 0.0f)
            };
            mesh.uv = new Vector2[]
            {
                new Vector2(0.0f, 0.0f),
                new Vector2(1.0f, 0.0f),
                new Vector2(1.0f, 1.0f),
                new Vector2(0.0f, 1.0f)
            };
            mesh.normals = new Vector3[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            mesh.triangles = new int[] { 0, 2, 1, 0, 3, 2 };
            mesh.RecalculateBounds();
            return mesh;
        }

        private void SetAllInactive()
        {
            _lighting.Hide();
            _is3DTerrainActive = false;
            _isWaterActive = false;
            _currentEffectiveElevation = 0.0f;
            _currentHeightMul = 0.0f;
            FastElevationActive = false;
            FastHeightMul = 0.0f;
            FastFlatMapLerp = 1.0f;
            if (_rootObj != null && _rootObj.activeSelf) _rootObj.SetActive(false);
        }

        private void HandleThemeOrConfigChanged()
        {
            _forceMaterialSync = true;
            EnsureObjectsAndMaterials();
            SyncMaterialProperties();
        }

        private void HandleVisualChanged()
        {
            _forceMaterialSync = true;
            SyncMaterialProperties();
        }

        private void DestroyResources()
        {
            _lighting.Release();
            if (SpriteSurface==spriteDepth) SpriteSurface=null;
            _bakedLutTerrainVersion=-1;
            if (_terrainMesh != null) { Destroy(_terrainMesh); _terrainMesh = null; }
            _builtSegX = 0;
            _builtSegY = 0;
            if (_terrainMat != null) { Destroy(_terrainMat); _terrainMat = null; }
            if (_waterMat != null) { Destroy(_waterMat); _waterMat = null; }
            if (_deepOceanPlateMat != null) { Destroy(_deepOceanPlateMat); _deepOceanPlateMat = null; }
            if (_rootObj != null) { Destroy(_rootObj); _rootObj = null; }
            _terrainObj = null;
            _waterObj = null;
            _deepOceanPlateObj = null;
            _hasLoadedTheme = false;
        }
    }
}
