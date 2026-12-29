using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace CK3TabletopMod
{
    /// <summary>
    /// Phase 6 Zero-Stutter Paper Map & Shared World-Data Baker:
    /// - Synchronous 1-shot full bake on world load (RebuildForWorld).
    /// - Zero false terrain rebuilds during play (ignores grass/road/farm visual ticks in tiles_dirty;
    ///   offloads real terraforming to background Task.Run on isolated buffers).
    /// - Tiny zone-resolution _HighlightTex (152x120 = 18KB on 1216x960) updated in <0.03ms on hover/select
    ///   without EVER triggering a political map rebuild!
    /// - Half-res (max 512/axis) async Task.Run _PoliticalTex & _CityBorderTex (4x-6x fewer pixels, <0.3ms upload).
    /// </summary>
    public partial class PaperMapRenderer : MonoBehaviour
    {
        public static PaperMapRenderer Instance { get; private set; }

        private const float PaperMapZ = -0.015f;
        private const int CoastMaxDistUnits = 84;     // ~28 tiles at Chamfer ortho=3, diag=4
        private const int LandMaxDistUnits = 60;      // ~20 tiles inland
        private const int PoliticalBorderUnits = 30;  // ~10 tiles inward border band (scaled for half-res)
        private const int MaxPoliticalAxisRes = 512;
        private const float PoliticalCheckInterval = 0.90f;
        private const float TerrainDirtyCheckInterval = 0.25f;
        private const float TerrainDirtyThrottle = 0.85f;

        private GameObject _quadObj;
        private MeshRenderer _quadRenderer;
        private Material _paperMat;
        private TabletopTheme _loadedTheme = TabletopTheme.EastAsianTGP;
        private bool _hasLoadedTheme;

        private Texture2D _terrainDataTex;
        private Texture2D _smoothColorTex;
        private Texture2D _politicalTex;
        private Texture2D _cityBorderTex;
        private Texture2D _highlightTex;

        private int _texWidth;
        private int _texHeight;
        private int _polWidth;
        private int _polHeight;
        private int _hlWidth;
        private int _hlHeight;
        private int _hlTexWidth;
        private int _hlTexHeight;

        // Primary main-thread buffers (read lock-free by SampleSmoothHeight01 / IsWaterTile / CK3Terrain3DRenderer)
        private Color32[] _terrainPixels;
        private Color32[] _smoothColorA;
        private Color32[] _smoothColorB;
        private byte[] _rawElevation;
        private byte[] _rawBiome;
        private byte[] _smoothElevA;
        private byte[] _smoothElevB;
        private byte[] _isWaterMask;
        private byte[] _isOpenWaterMask;
        private byte[] _waterBfsDist;
        private int[] _waterBfsQueue;
        private byte[] _smoothAlphaScratch;
        private short[] _distSeaToLand;
        private short[] _distLandToSea;
        private byte[] _treeMask;

        // Half-res political buffers & zone-res / curved highlight buffers
        private Color32[] _politicalPixels;
        private long[] _pixelKingdomId;
        private long[] _pixelKingdomIdB;
        private byte[] _polBandMaskA;
        private byte[] _polBandMaskB;
        private short[] _distPoliticalInward;
        private byte[] _polAlphaScratch;

        private long[] _zoneOwnerKeys;
        private Color32[] _zoneColors;
        private readonly Dictionary<long, Color32> _ownerColorMap = new Dictionary<long, Color32>(64);
        private long[] _smoothHighlightOwner;
        private Color32[] _highlightPixels;
        private readonly ResidentSiegeMask _siegeMask = new ResidentSiegeMask();

        // Isolated async worker buffers (allocated lazily only if runtime async rebuild is triggered)
        private Color32[] _bgTerrainPixels;
        private Color32[] _bgColorA;
        private Color32[] _bgColorB;
        private byte[] _bgRawElev;
        private byte[] _bgRawBiome;
        private byte[] _bgSmoothElevA;
        private byte[] _bgSmoothElevB;
        private byte[] _bgIsWater;
        private byte[] _bgIsOpenWater;
        private byte[] _bgWaterBfsDist;
        private int[] _bgWaterBfsQueue;
        private byte[] _bgAlphaScratch;
        private short[] _bgDistSea;
        private short[] _bgDistLand;
        private byte[] _bgTreeMask;

        private Color32[] _bgPolPixels;
        private long[] _bgPixelKingdomId;
        private long[] _bgPixelKingdomIdB;
        private byte[] _bgPolBandMaskA;
        private byte[] _bgPolBandMaskB;
        private short[] _bgDistPolInward;
        private byte[] _bgPolAlphaScratch;
        private long[] _bgZoneOwnerKeys;
        private Color32[] _bgZoneColors;
        private Dictionary<long, Color32> _bgOwnerColorMap;
        private long[] _bgSmoothHighlightOwner;
        private byte[] _bgOpenWaterRef;

        private Task _terrainWorkerTask;
        private int _terrainWorkerGen;
        private Task _politicalWorkerTask;
        private int _politicalWorkerGen;
        private bool _politicalRebuildQueued;
        private int _worldGenToken;

        private int _terrainVersion;
        private int _politicalVersion;
        private int _highlightVersion;
        private int _terrainRebuildCount;
        private int _politicalRebuildCount;
        private int _hoverUpdateCount;

        private float _politicalCheckTimer;
        private float _terrainDirtyCheckTimer;
        private float _terrainRefreshTimer;
        private int _politicsWait, _terrainWait, _paintWait;
        private bool _terrainDirtyFlag;
        private bool _forceImmediatePolitical;
        private int _lastWorldSeedId = -1;
        private long _lastPoliticalSignature = -1;
        private float _currentPaperLerp;
        private float _lastAppliedPaperLerp = -1.0f;
        private Texture2D _lastBoundPaperWorldColorTex;
        private Texture2D _lastBoundPaperHighlightTex;

        // Exact shader property IDs matching Custom/CK3WorldPaperMap
        private static readonly int PropTerrainDataTex = Shader.PropertyToID("_TerrainDataTex");
        private static readonly int PropWorldColorTex = Shader.PropertyToID("_WorldColorTex");
        private static readonly int PropPoliticalTex = Shader.PropertyToID("_PoliticalTex");
        private static readonly int PropCityBorderTex = Shader.PropertyToID("_CityBorderTex");
        private static readonly int PropHighlightTex = Shader.PropertyToID("_HighlightTex");
        private static readonly int PropPaperMapLerp = Shader.PropertyToID("_PaperMapLerp");
        private static readonly int PropPoliticalStrength = Shader.PropertyToID("_PoliticalStrength");
        private static readonly int PropPaperGrainStrength = Shader.PropertyToID("_PaperGrainStrength");
        private static readonly int PropReliefStrength = Shader.PropertyToID("_ReliefStrength");
        private static readonly int PropStyle = Shader.PropertyToID("_Style");
        private static readonly int PropPaperTile = Shader.PropertyToID("_PaperTile");
        private static readonly int PropMapTexelSize = Shader.PropertyToID("_MapTexelSize");
        private static readonly int PropGlobalOpacity = Shader.PropertyToID("_GlobalOpacity");

        public Texture2D TerrainDataTex { get { return _terrainDataTex; } }
        public Texture2D SmoothColorTex { get { return _smoothColorTex; } }
        public Texture2D PoliticalTex { get { return _politicalTex; } }
        public Texture2D CityBorderTex { get { return _cityBorderTex; } }
        public Texture2D HighlightTex { get { return _highlightTex; } }
        public int TexWidth { get { return _texWidth; } }
        public int TexHeight { get { return _texHeight; } }
        public int TerrainVersion { get { return _terrainVersion; } }
        public int PoliticalVersion { get { return _politicalVersion; } }
        public int HighlightVersion { get { return _highlightVersion; } }
        public int TerrainRebuildCount { get { return _terrainRebuildCount; } }
        public int PoliticalRebuildCount { get { return _politicalRebuildCount; } }
        public int HoverUpdateCount { get { return _hoverUpdateCount; } }
        public byte[] SmoothElevBytes { get { return _smoothElevA; } }

        public float CurrentPaperLerp { get { return _currentPaperLerp; } }

        public bool IsPaperMapActive
        {
            get { return TabletopConfig.Enabled && TabletopConfig.PaperMapMode != PaperMapMode.Off && _paperMat != null; }
        }

        public static bool ShouldHide2DEntitiesForPaperMap
        {
            get
            {
                return Instance != null && TabletopConfig.Enabled && Instance._currentPaperLerp >= 0.82f;
            }
        }

        /// <summary>
        /// Bilinearly samples the exact quantized smoothed elevation [0..1] written to _TerrainDataTex.r.
        /// </summary>
        public float SampleSmoothHeight01(float worldX, float worldY)
        {
            if (_smoothElevA == null || _texWidth <= 1 || _texHeight <= 1) return 0.38f;

            float fx = Mathf.Clamp(worldX - 0.5f, 0.0f, _texWidth - 1.001f);
            float fy = Mathf.Clamp(worldY - 0.5f, 0.0f, _texHeight - 1.001f);

            int x0 = (int)fx;
            int y0 = (int)fy;
            int x1 = x0 + 1 < _texWidth ? x0 + 1 : x0;
            int y1 = y0 + 1 < _texHeight ? y0 + 1 : y0;

            float tx = fx - x0;
            float ty = fy - y0;

            int row0 = y0 * _texWidth;
            int row1 = y1 * _texWidth;

            float h00 = _smoothElevA[row0 + x0];
            float h10 = _smoothElevA[row0 + x1];
            float h01 = _smoothElevA[row1 + x0];
            float h11 = _smoothElevA[row1 + x1];

            float hx0 = h00 + (h10 - h00) * tx;
            float hx1 = h01 + (h11 - h01) * tx;
            return (hx0 + (hx1 - hx0) * ty) * (1.0f / 255.0f);
        }

        public bool IsWaterTile(float worldX, float worldY)
        {
            if (_isWaterMask == null || _texWidth <= 0 || _texHeight <= 0) return false;
            int x = Mathf.Clamp(Mathf.FloorToInt(worldX), 0, _texWidth - 1);
            int y = Mathf.Clamp(Mathf.FloorToInt(worldY), 0, _texHeight - 1);
            return _isWaterMask[y * _texWidth + x] != 0;
        }

        private void Awake()
        {
            Instance = this;
        }

        private void OnEnable()
        {
            TabletopConfig.OnThemeChanged += HandleThemeOrSettingsChanged;
            TabletopConfig.OnPaperMapSettingsChanged += HandleThemeOrSettingsChanged;
            TabletopConfig.OnVisualSettingsChanged += HandleVisualSettingsChanged;
            TabletopConfig.OnEnabledChanged += HandleThemeOrSettingsChanged;
        }

        private void OnDisable()
        {
            TabletopConfig.OnThemeChanged -= HandleThemeOrSettingsChanged;
            TabletopConfig.OnPaperMapSettingsChanged -= HandleThemeOrSettingsChanged;
            TabletopConfig.OnVisualSettingsChanged -= HandleVisualSettingsChanged;
            TabletopConfig.OnEnabledChanged -= HandleThemeOrSettingsChanged;
        }

        private void OnDestroy()
        {
            _worldGenToken++;
            DestroyResources();
            if (Instance == this) Instance = null;
        }

        public void RebuildForWorld()
        {
            if (World.world == null || MapBox.width <= 0 || MapBox.height <= 0) return;

            _worldGenToken++;
            // A previous world's worker may still finish after a quick reload.
            // Retire its buffers instead of letting it write into the new map.
            if (_terrainWorkerTask != null) _bgTerrainPixels = null;
            _terrainWorkerTask = null;
            ResetTileCache();
            if (_politicalWorkerTask != null)
            {
                _bgPolPixels = null;
                _bgZoneOwnerKeys = null;
                _bgOwnerColorMap = null;
                _bgOpenWaterRef = null;
                _bgSmoothHighlightOwner = null;
            }
            _politicalWorkerTask = null;
            _politicalRebuildQueued = false;

            EnsureQuadAndMaterial();
            EnsureTextures(MapBox.width, MapBox.height);

            _lastWorldSeedId = MapBox.current_world_seed_id;
            _lastPoliticalSignature = -1;
            _terrainDirtyFlag = false;
            _forceImmediatePolitical = false;
            _terrainRefreshTimer = 0.0f;
            _terrainDirtyCheckTimer = 0.0f;
            _politicalCheckTimer = 0.0f;
            _terrainRebuildCount = 0;
            _politicalRebuildCount = 0;
            _hoverUpdateCount = 0;

            // One-shot synchronous bake during world load so frame 1 is 100% crisp with zero runtime stutter!
            RebuildTerrainDataSync();
            RebuildPoliticalTexturesSync();
            UpdateHighlightTexture();

            _lastPoliticalSignature = ComputePoliticalSignature();
            UpdateQuadTransform();
            SyncStaticMaterialProperties();
        }

        public void MarkTerrainDirty()
        {
            _terrainDirtyFlag = true;
            _forceTerrainSnapshot = true;
        }

        public void ForcePoliticalRefresh()
        {
            _lastPoliticalSignature = -1;
            _forceImmediatePolitical = true;
            _politicalCheckTimer = PoliticalCheckInterval;
        }

        /// <summary>
        /// Ultra-fast (<0.12ms) GPU hover/selection mask update on curved smooth-owner _HighlightTex (<=256x256).
        /// Completely eliminates political texture rebuild stutters AND matches the organic curved borders!
        /// </summary>
        public void UpdateHighlightTexture()
        {
            if (_highlightTex == null || _highlightPixels == null || _smoothHighlightOwner == null) return;

            long hoverId = MapModeBridge.HoveredMetaId;
            MetaType hoverType = MapModeBridge.HoveredMetaType;
            long selId = MapModeBridge.SelectedMetaId;
            MetaType selType = MapModeBridge.SelectedMetaType;

            long hoverKey = (hoverId != 0 && hoverType != MetaType.None)
                ? ((hoverId << 5) | ((long)hoverType & 31L))
                : 0L;
            long selKey = (selId != 0 && selType != MetaType.None)
                ? ((selId << 5) | ((long)selType & 31L))
                : 0L;

            int count = _hlTexWidth * _hlTexHeight;
            if (hoverKey == 0L && selKey == 0L)
            {
                Array.Clear(_highlightPixels, 0, count);
            }
            else
            {
                for (int i = 0; i < count; i++)
                {
                    long key = _smoothHighlightOwner[i];
                    byte r = (hoverKey != 0L && key == hoverKey) ? (byte)255 : (byte)0;
                    byte g = (selKey != 0L && key == selKey) ? (byte)255 : (byte)0;
                    _highlightPixels[i] = new Color32(r, g, 0, 255);
                }
            }

            // Paint smooth, subtle B-channel hatching mask for sieged & CK3-occupied city zones!
            // Uses softer intensity (112 sieged / 158 occupied) + 3x3 smoothing pass so hatching hugs
            // organic curved borders underneath calligraphy names with ZERO chunky square stickers!
            if (TabletopConfig.EnableCK3Warfare3D && World.world != null && World.world.cities != null &&
                World.world.cities.list != null && World.world.zone_calculator != null &&
                World.world.zone_calculator.zones_total_x > 0 && World.world.zone_calculator.zones_total_y > 0)
            {
                int zw = World.world.zone_calculator.zones_total_x;
                int zh = World.world.zone_calculator.zones_total_y;
                float sx = (float)_hlTexWidth / zw;
                float sy = (float)_hlTexHeight / zh;
                _siegeMask.Begin(_hlTexWidth, _hlTexHeight);
                bool anyOcc = false;

                List<City> cities = World.world.cities.list;
                for (int ci = 0; ci < cities.Count; ci++)
                {
                    City c = cities[ci];
                    if (c == null || c.isRekt() || c.zones == null || c.zones.Count == 0) continue;
                    bool isOcc = CK3WarSystem.IsCityOccupied(c);
                    bool isSieged = c.isGettingCaptured() || c.last_visual_capture_ticks > 0;
                    if (!isOcc && !isSieged) continue;
                    byte val = isOcc ? (byte)162 : (byte)112;
                    anyOcc = true;

                    for (int zi = 0; zi < c.zones.Count; zi++)
                    {
                        TileZone z = c.zones[zi];
                        if (z == null) continue;
                        int x0 = Mathf.Clamp(Mathf.FloorToInt(z.x * sx), 0, _hlTexWidth - 1);
                        int x1 = Mathf.Clamp(Mathf.CeilToInt((z.x + 1) * sx), x0 + 1, _hlTexWidth);
                        int y0 = Mathf.Clamp(Mathf.FloorToInt(z.y * sy), 0, _hlTexHeight - 1);
                        int y1 = Mathf.Clamp(Mathf.CeilToInt((z.y + 1) * sy), y0 + 1, _hlTexHeight);
                        _siegeMask.Add(x0, y0, x1, y1, val);
                    }
                }

                if (anyOcc) _siegeMask.Paint(_highlightPixels);
            }

            _highlightTex.SetPixels32(_highlightPixels);
            _highlightTex.Apply(false, false);
            _highlightVersion++;
            _hoverUpdateCount++;

            if (_paperMat != null && _paperMat.HasProperty(PropHighlightTex) && _lastBoundPaperHighlightTex != _highlightTex)
            {
                _paperMat.SetTexture(PropHighlightTex, _highlightTex);
                _lastBoundPaperHighlightTex = _highlightTex;
            }
        }

        public void UpdatePerFrame(float orthoSize, float mapMaxDim)
        {
            if (CK3NativeEngine.IsActive || SmoothLoader.isLoading() || World.world == null || MapBox.width <= 0 || MapBox.height <= 0)
            {
                SetQuadActive(false);
                _currentPaperLerp = 0.0f;
                return;
            }

            if (_texWidth != MapBox.width || _texHeight != MapBox.height ||
                _lastWorldSeedId != MapBox.current_world_seed_id)
            {
                RebuildForWorld();
            }

            // Poll completed async background tasks (sub-millisecond texture upload on main thread!)
            PollAsyncWorkers();

            float dt = Time.unscaledDeltaTime;

            // Zero false terrain rebuilds: inspect tiles_dirty only for structural changes (height/water/lava/mountain/hill/snow/sand)
            if (_sourceTiles != null)
            {
                DrainTileChanges();
            }
            else if (!_terrainDirtyFlag && _terrainWorkerTask == null)
            {
                _terrainDirtyCheckTimer += dt;
                if (_terrainDirtyCheckTimer >= TerrainDirtyCheckInterval)
                {
                    _terrainDirtyCheckTimer = 0.0f;
                    if (HasRealStructuralTerrainChange())
                    {
                        _terrainDirtyFlag = true;
                    }
                }
            }

            if (_terrainDirtyFlag && _terrainWorkerTask == null)
            {
                _terrainRefreshTimer += dt;
                if (_terrainRefreshTimer >= TerrainDirtyThrottle)
                {
                    _terrainRefreshTimer = 0.0f;
                    _terrainDirtyFlag = false;
                    StartAsyncTerrainRebuild();
                }
            }

            // Throttled passive political polling (0.90s); manual MapMode switches trigger immediately!
            _politicalCheckTimer += dt;
            if (_forceImmediatePolitical || (_politicalCheckTimer >= PoliticalCheckInterval &&
                ResidentSchedule.Take(ref _politicsWait, 4)))
            {
                _politicalCheckTimer = 0.0f;
                bool immediate = _forceImmediatePolitical;
                _forceImmediatePolitical = false;

                long sig = ComputePoliticalSignature();
                if (immediate || sig != _lastPoliticalSignature)
                {
                    _lastPoliticalSignature = sig;
                    if (_politicalWorkerTask == null)
                    {
                        StartAsyncPoliticalRebuild();
                    }
                    else
                    {
                        _politicalRebuildQueued = true;
                    }
                }
            }

            if (!TabletopConfig.Enabled || TabletopConfig.PaperMapMode == PaperMapMode.Off)
            {
                SetQuadActive(false);
                _currentPaperLerp = 0.0f;
                return;
            }

            EnsureQuadAndMaterial();
            if (_paperMat == null)
            {
                SetQuadActive(false);
                _currentPaperLerp = 0.0f;
                return;
            }

            _currentPaperLerp = TabletopMath.ComputePaperMapLerp(orthoSize, mapMaxDim);
            bool visible = _currentPaperLerp > 0.004f;
            SetQuadActive(visible);

            if (!visible) return;

            Texture2D desiredColorTex = _smoothColorTex != null
                ? _smoothColorTex
                : ((World.world.world_layer != null) ? World.world.world_layer.texture : null);
            if (desiredColorTex != null && _lastBoundPaperWorldColorTex != desiredColorTex && _paperMat.HasProperty(PropWorldColorTex))
            {
                _paperMat.SetTexture(PropWorldColorTex, desiredColorTex);
                _lastBoundPaperWorldColorTex = desiredColorTex;
            }

            if (Mathf.Abs(_currentPaperLerp - _lastAppliedPaperLerp) > 0.0005f && _paperMat.HasProperty(PropPaperMapLerp))
            {
                _paperMat.SetFloat(PropPaperMapLerp, _currentPaperLerp);
                _lastAppliedPaperLerp = _currentPaperLerp;
            }
        }

        private void PollAsyncWorkers()
        {
            if (_terrainWorkerTask != null && _terrainWorkerTask.IsCompleted &&
                ResidentSchedule.Take(ref _terrainWait, 3))
            {
                bool ok = !_terrainWorkerTask.IsFaulted && !_terrainWorkerTask.IsCanceled && _terrainWorkerGen == _worldGenToken;
                if (_terrainWorkerTask.IsFaulted && _terrainWorkerTask.Exception != null)
                {
                    Debug.LogWarning("[CK3TabletopMod] Async terrain rebuild error: " + _terrainWorkerTask.Exception.GetBaseException().Message);
                }
                _terrainWorkerTask = null;

                if (ok && _terrainDataTex != null && _smoothColorTex != null && _bgSmoothElevA != null)
                {
                    int total = _texWidth * _texHeight;
                    Buffer.BlockCopy(_bgRawElev, 0, _rawElevation, 0, total);
                    Buffer.BlockCopy(_bgRawBiome, 0, _rawBiome, 0, total);
                    Buffer.BlockCopy(_bgSmoothElevA, 0, _smoothElevA, 0, total);
                    Buffer.BlockCopy(_bgIsWater, 0, _isWaterMask, 0, total);
                    Buffer.BlockCopy(_bgIsOpenWater, 0, _isOpenWaterMask, 0, total);

                    _terrainDataTex.SetPixels32(_bgTerrainPixels);
                    _terrainDataTex.Apply(false, false);
                    _smoothColorTex.SetPixels32(_bgColorA);
                    _smoothColorTex.Apply(false, false);

                    _terrainVersion++;
                    NotifyChangedChunks();
                    _terrainRebuildCount++;
                    _lastPoliticalSignature = -1; // refresh political coast masks asynchronously if terrain changed
                }
            }

            if (_politicalWorkerTask != null && _politicalWorkerTask.IsCompleted &&
                (_forceImmediatePolitical || ResidentSchedule.Take(ref _paintWait, 3)))
            {
                bool ok = !_politicalWorkerTask.IsFaulted && !_politicalWorkerTask.IsCanceled && _politicalWorkerGen == _worldGenToken;
                if (_politicalWorkerTask.IsFaulted && _politicalWorkerTask.Exception != null)
                {
                    Debug.LogWarning("[CK3TabletopMod] Async political rebuild error: " + _politicalWorkerTask.Exception.GetBaseException().Message);
                }
                _politicalWorkerTask = null;

                if (ok && _politicalTex != null && _bgPolPixels != null)
                {
                    if (_bgSmoothHighlightOwner != null && _smoothHighlightOwner != null &&
                        _bgSmoothHighlightOwner.Length == _smoothHighlightOwner.Length)
                    {
                        Array.Copy(_bgSmoothHighlightOwner, _smoothHighlightOwner, _smoothHighlightOwner.Length);
                    }

                    _politicalTex.SetPixels32(_bgPolPixels);
                    _politicalTex.Apply(false, false);

                    _politicalVersion++;
                    _politicalRebuildCount++;
                    UpdateHighlightTexture();
                }

                if (_politicalRebuildQueued)
                {
                    _politicalRebuildQueued = false;
                    StartAsyncPoliticalRebuild();
                }
            }
        }

        /// <summary>
        /// Zero-GC check over World.world.tiles_dirty: returns true ONLY when a tile actually changed
        /// height, water/land state, lava, mountain/hill/snow/sand structural biome class!
        /// Ignores grass/road/farm/building visual ticks (eliminating periodic 150-300ms false rebuilds!).
        /// </summary>
        private bool HasRealStructuralTerrainChange()
        {
            if (World.world == null || World.world.tiles_dirty == null || World.world.tiles_dirty.Count == 0)
            {
                return false;
            }
            if (_rawElevation == null || _isWaterMask == null || _rawBiome == null) return false;

            int w = _texWidth;
            int h = _texHeight;
            int total = w * h;

            foreach (WorldTile tile in World.world.tiles_dirty)
            {
                if (tile == null) continue;
                int idx = tile.y * w + tile.x;
                if (idx < 0 || idx >= total) continue;

                TileTypeBase t = tile.Type;
                byte isWater = ((t != null && (t.ocean || t.liquid)) && (t == null || !t.lava)) ? (byte)1 : (byte)0;
                if (isWater != _isWaterMask[idx]) return true;

                byte heightClamped = ComputeEffectiveRawElevation(tile, t);
                if (Math.Abs(heightClamped - _rawElevation[idx]) >= 3) return true;

                byte structuralBiome = ClassifyStructuralBiome(tile, t, isWater != 0);
                if (structuralBiome != _rawBiome[idx]) return true;
            }

            return false;
        }

        private void EnsureQuadAndMaterial()
        {
            TabletopStageManager stage = TabletopStageManager.Instance;
            if (stage == null || !stage.IsBundleLoaded) return;

            if (_quadObj == null)
            {
                _quadObj = new GameObject("CK3Tabletop_PaperMapQuad");
                DontDestroyOnLoad(_quadObj);
                _quadObj.layer = TabletopStageManager.TabletopLayer;

                MeshFilter mf = _quadObj.AddComponent<MeshFilter>();
                Mesh mesh = new Mesh();
                mesh.name = "CK3PaperMapQuad";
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
                mf.sharedMesh = mesh;

                _quadRenderer = _quadObj.AddComponent<MeshRenderer>();
                _quadRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _quadRenderer.receiveShadows = false;
                _quadRenderer.sortingLayerName = "MapOverlay";
                _quadRenderer.sortingOrder = 10;
            }

            TabletopTheme desiredTheme = TabletopConfig.Theme;
            if (_paperMat == null || !_hasLoadedTheme || _loadedTheme != desiredTheme)
            {
                if (_paperMat != null)
                {
                    Destroy(_paperMat);
                    _paperMat = null;
                }

                _paperMat = stage.CreatePaperMapMaterial(desiredTheme);
                if (_paperMat != null && _quadRenderer != null)
                {
                    _quadRenderer.sharedMaterial = _paperMat;
                }
                _loadedTheme = desiredTheme;
                _hasLoadedTheme = true;
                _lastAppliedPaperLerp = -1.0f;
                _lastBoundPaperWorldColorTex = null;
                _lastBoundPaperHighlightTex = null;
                SyncStaticMaterialProperties();
            }
        }

        private void EnsureTextures(int w, int h)
        {
            if (_texWidth == w && _texHeight == h && _terrainDataTex != null && _smoothColorTex != null &&
                _politicalTex != null && _cityBorderTex != null && _highlightTex != null)
            {
                return;
            }

            ReleaseTextures();

            _texWidth = w;
            _texHeight = h;
            int total = w * h;

            // Half-res political textures (capped at 512 per axis -> 4x-6x fewer pixels; coastlines & rivers stay full-res via _TerrainDataTex!)
            _polWidth = Mathf.Clamp((w + 1) / 2, 1, MaxPoliticalAxisRes);
            _polHeight = Mathf.Clamp((h + 1) / 2, 1, MaxPoliticalAxisRes);
            int polTotal = _polWidth * _polHeight;

            // Raw TileZone grid dimensions for fast main-thread snapshot
            _hlWidth = Mathf.Max(1, (w + 7) / 8);
            _hlHeight = Mathf.Max(1, (h + 7) / 8);
            int hlTotal = _hlWidth * _hlHeight;

            // Curved hover/selection highlight mask (half of political res, max 256/axis -> exact smooth borders!)
            _hlTexWidth = Mathf.Clamp((_polWidth + 1) / 2, 1, 256);
            _hlTexHeight = Mathf.Clamp((_polHeight + 1) / 2, 1, 256);
            int hlTexTotal = _hlTexWidth * _hlTexHeight;

            _terrainDataTex = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
            _terrainDataTex.name = "CK3_TerrainDataTex";
            _terrainDataTex.filterMode = FilterMode.Bilinear;
            _terrainDataTex.wrapMode = TextureWrapMode.Clamp;

            _smoothColorTex = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
            _smoothColorTex.name = "CK3_SmoothColorTex";
            _smoothColorTex.filterMode = FilterMode.Bilinear;
            _smoothColorTex.wrapMode = TextureWrapMode.Clamp;

            _politicalTex = new Texture2D(_polWidth, _polHeight, TextureFormat.RGBA32, false, false);
            _politicalTex.name = "CK3_PoliticalTex";
            _politicalTex.filterMode = FilterMode.Bilinear;
            _politicalTex.wrapMode = TextureWrapMode.Clamp;

            // #64: Keep _CityBorderTex permanently transparent black (1x1) so kingdom interiors stay crystal clean!
            _cityBorderTex = new Texture2D(1, 1, TextureFormat.RGBA32, false, false);
            _cityBorderTex.name = "CK3_CityBorderTex_Blank";
            _cityBorderTex.filterMode = FilterMode.Point;
            _cityBorderTex.wrapMode = TextureWrapMode.Clamp;
            _cityBorderTex.SetPixel(0, 0, new Color32(0, 0, 0, 0));
            _cityBorderTex.Apply(false, false);

            _highlightTex = new Texture2D(_hlTexWidth, _hlTexHeight, TextureFormat.RGBA32, false, false);
            _highlightTex.name = "CK3_HighlightTex";
            _highlightTex.filterMode = FilterMode.Bilinear;
            _highlightTex.wrapMode = TextureWrapMode.Clamp;

            _terrainPixels = new Color32[total];
            _smoothColorA = new Color32[total];
            _smoothColorB = new Color32[total];
            _rawElevation = new byte[total];
            _rawBiome = new byte[total];
            _smoothElevA = new byte[total];
            _smoothElevB = new byte[total];
            _isWaterMask = new byte[total];
            _isOpenWaterMask = new byte[total];
            _waterBfsDist = new byte[total];
            _waterBfsQueue = new int[total];
            _smoothAlphaScratch = new byte[total];
            _distSeaToLand = new short[total];
            _distLandToSea = new short[total];
            _treeMask = new byte[total];

            _politicalPixels = new Color32[polTotal];
            _pixelKingdomId = new long[polTotal];
            _pixelKingdomIdB = new long[polTotal];
            _polBandMaskA = new byte[polTotal];
            _polBandMaskB = new byte[polTotal];
            _distPoliticalInward = new short[polTotal];
            _polAlphaScratch = new byte[polTotal];

            _zoneOwnerKeys = new long[hlTotal];
            _zoneColors = new Color32[hlTotal];
            _smoothHighlightOwner = new long[hlTexTotal];
            _highlightPixels = new Color32[hlTexTotal];

            // Clear lazy async worker arrays so they resize cleanly if needed
            _bgTerrainPixels = null;
            _bgPolPixels = null;

            SyncStaticMaterialProperties();
        }

        private void EnsureAsyncTerrainBuffers(int total)
        {
            if (_bgTerrainPixels != null && _bgTerrainPixels.Length == total) return;
            _bgTerrainPixels = new Color32[total];
            _bgColorA = new Color32[total];
            _bgColorB = new Color32[total];
            _bgRawElev = new byte[total];
            _bgRawBiome = new byte[total];
            _bgSmoothElevA = new byte[total];
            _bgSmoothElevB = new byte[total];
            _bgIsWater = new byte[total];
            _bgIsOpenWater = new byte[total];
            _bgWaterBfsDist = new byte[total];
            _bgWaterBfsQueue = new int[total];
            _bgAlphaScratch = new byte[total];
            _bgDistSea = new short[total];
            _bgDistLand = new short[total];
            _bgTreeMask = new byte[total];
        }

        private void EnsureAsyncPoliticalBuffers(int polTotal, int hlTotal, int hlTexTotal, int total)
        {
            if (_bgPolPixels == null || _bgPolPixels.Length != polTotal)
            {
                _bgPolPixels = new Color32[polTotal];
                _bgPixelKingdomId = new long[polTotal];
                _bgPixelKingdomIdB = new long[polTotal];
                _bgPolBandMaskA = new byte[polTotal];
                _bgPolBandMaskB = new byte[polTotal];
                _bgDistPolInward = new short[polTotal];
                _bgPolAlphaScratch = new byte[polTotal];
            }
            if (_bgZoneOwnerKeys == null || _bgZoneOwnerKeys.Length != hlTotal)
            {
                _bgZoneOwnerKeys = new long[hlTotal];
                _bgZoneColors = new Color32[hlTotal];
            }
            if (_bgSmoothHighlightOwner == null || _bgSmoothHighlightOwner.Length != hlTexTotal)
            {
                _bgSmoothHighlightOwner = new long[hlTexTotal];
            }
            if (_bgOpenWaterRef == null || _bgOpenWaterRef.Length != total)
            {
                _bgOpenWaterRef = new byte[total];
            }
            if (_bgOwnerColorMap == null)
            {
                _bgOwnerColorMap = new Dictionary<long, Color32>(64);
            }
        }

        private void UpdateQuadTransform()
        {
            if (_quadObj == null) return;
            _quadObj.transform.position = new Vector3(0.0f, 0.0f, TabletopStageManager.MapPlaneZ + PaperMapZ);
            _quadObj.transform.rotation = Quaternion.identity;
            _quadObj.transform.localScale = new Vector3(MapBox.width, MapBox.height, 1.0f);
        }

        private void SyncStaticMaterialProperties()
        {
            if (_paperMat == null) return;

            if (_terrainDataTex != null && _paperMat.HasProperty(PropTerrainDataTex))
                _paperMat.SetTexture(PropTerrainDataTex, _terrainDataTex);
            if (_politicalTex != null && _paperMat.HasProperty(PropPoliticalTex))
                _paperMat.SetTexture(PropPoliticalTex, _politicalTex);
            if (_cityBorderTex != null && _paperMat.HasProperty(PropCityBorderTex))
                _paperMat.SetTexture(PropCityBorderTex, _cityBorderTex);
            if (_highlightTex != null && _paperMat.HasProperty(PropHighlightTex))
            {
                _paperMat.SetTexture(PropHighlightTex, _highlightTex);
                _lastBoundPaperHighlightTex = _highlightTex;
            }

            if (_paperMat.HasProperty(PropWorldColorTex))
            {
                Texture2D colTex = _smoothColorTex != null
                    ? _smoothColorTex
                    : ((World.world != null && World.world.world_layer != null) ? World.world.world_layer.texture : null);
                if (colTex != null)
                {
                    _paperMat.SetTexture(PropWorldColorTex, colTex);
                    _lastBoundPaperWorldColorTex = colTex;
                }
            }

            if (_paperMat.HasProperty(PropStyle))
                _paperMat.SetFloat(PropStyle, TabletopConfig.Theme == TabletopTheme.WesternMedieval ? 1.0f : 0.0f);
            if (_paperMat.HasProperty(PropPoliticalStrength))
                _paperMat.SetFloat(PropPoliticalStrength, TabletopConfig.PaperPoliticalStrength);
            if (_paperMat.HasProperty(PropPaperGrainStrength))
                _paperMat.SetFloat(PropPaperGrainStrength, Mathf.Clamp01(0.78f * TabletopConfig.PaperTextureStrength));
            if (_paperMat.HasProperty(PropReliefStrength))
                _paperMat.SetFloat(PropReliefStrength, Mathf.Clamp(1.05f * TabletopConfig.PaperTextureStrength, 0.2f, 2.0f));
            if (_paperMat.HasProperty(PropGlobalOpacity))
                _paperMat.SetFloat(PropGlobalOpacity, 1.0f);

            if (_texWidth > 0 && _texHeight > 0)
            {
                if (_paperMat.HasProperty(PropMapTexelSize))
                {
                    _paperMat.SetVector(PropMapTexelSize, new Vector4(
                        1.0f / _texWidth, 1.0f / _texHeight, _texWidth, _texHeight));
                }
                if (_paperMat.HasProperty(PropPaperTile))
                {
                    float aspect = (float)_texWidth / Mathf.Max(1.0f, _texHeight);
                    float tileY = 5.0f;
                    float tileX = Mathf.Clamp(5.0f * aspect, 3.0f, 12.0f);
                    _paperMat.SetVector(PropPaperTile, new Vector4(tileX, tileY, 0.0f, 0.0f));
                }
            }
        }

        // =====================================================================
        // Terrain Bake Pipeline (Synchronous on load; Async Task.Run during play)
        // =====================================================================

        private void SnapshotRawTerrainMainThread(
            int w, int h, int total,
            byte[] dstRawElev, byte[] dstRawBiome, byte[] dstIsWater,
            Color32[] dstColorA, Color32[] dstTerrainPixels, byte[] dstTreeMask,
            List<Vector2Int> outVolcanoes)
        {
            WorldTile[] tiles = World.world.tiles_list;
            Color32 shallowRiverbedColor = new Color32(174, 150, 110, 255);
            Color32 deepSeabedColor = new Color32(138, 124, 96, 255);

            for (int i = 0; i < total; i++)
            {
                WorldTile tile = tiles[i];
                if (tile == null)
                {
                    dstRawElev[i] = 0;
                    dstRawBiome[i] = 0;
                    dstIsWater[i] = 1;
                    dstTreeMask[i] = 0;
                    dstColorA[i] = deepSeabedColor;
                    dstTerrainPixels[i] = new Color32(0, 0, 0, 128);
                    continue;
                }

                int idx = tile.y * w + tile.x;
                if (idx < 0 || idx >= total) continue;

                TileTypeBase t = tile.Type;
                bool isWater = (t != null && (t.ocean || t.liquid)) && (t == null || !t.lava);
                dstIsWater[idx] = isWater ? (byte)1 : (byte)0;

                byte heightClamped = ComputeEffectiveRawElevation(tile, t);
                dstRawElev[idx] = heightClamped;

                byte biomeCode = ClassifyBiome(tile, t, isWater);
                dstRawBiome[idx] = ClassifyStructuralBiome(tile, t, isWater);

                Color32 groundColor;
                if (isWater)
                {
                    groundColor = (biomeCode == 0) ? deepSeabedColor : shallowRiverbedColor;
                }
                else
                {
                    groundColor = (t != null && t.color.a > 0)
                        ? t.color
                        : (tile.main_type != null && tile.main_type.color.a > 0
                            ? tile.main_type.color
                            : new Color32(126, 152, 92, 255));
                }

                bool hasTree = !isWater && tile.building != null && tile.building.asset != null &&
                               tile.building.asset.building_type == BuildingType.Building_Tree && !tile.building.chopped;
                dstTreeMask[idx] = hasTree ? (byte)1 : (byte)0;
                dstColorA[idx] = new Color32(groundColor.r, groundColor.g, groundColor.b, 255);
                dstTerrainPixels[idx] = new Color32(heightClamped, biomeCode, 128, 0);
                if (_sourceTiles != null)
                    _sourceTiles[idx] = new TileInput { Ground = dstColorA[idx], Terrain = dstTerrainPixels[idx],
                        Biome = dstRawBiome[idx], Tree = dstTreeMask[idx], Water = dstIsWater[idx] };
            }
            CaptureVolcanoes(outVolcanoes);
        }

        private static void CaptureVolcanoes(List<Vector2Int> outVolcanoes)
        {
            outVolcanoes.Clear();
            if (AssetManager.buildings != null)
            {
                BuildingAsset volcanoAsset = AssetManager.buildings.get("volcano");
                if (volcanoAsset != null && volcanoAsset.buildings != null)
                {
                    foreach (Building b in volcanoAsset.buildings)
                    {
                        if (b != null && b.isAlive() && b.current_tile != null)
                        {
                            outVolcanoes.Add(new Vector2Int(b.current_tile.x, b.current_tile.y));
                        }
                    }
                }
            }
        }

        private void RebuildTerrainDataSync()
        {
            if (World.world == null || World.world.tiles_list == null || _terrainDataTex == null) return;
            int w = _texWidth;
            int h = _texHeight;
            int total = w * h;
            if (World.world.tiles_list.Length < total) return;

            List<Vector2Int> volcanoes = new List<Vector2Int>(4);
            if (ResidentWorld.Enabled && total >= 256 * 256)
            {
                _sourceTiles = new TileInput[total];
                _inQueue = new bool[total];
                EnsureAsyncTerrainBuffers(total);
            }
            SnapshotRawTerrainMainThread(w, h, total, _rawElevation, _rawBiome, _isWaterMask, _smoothColorA, _terrainPixels, _treeMask, volcanoes);

            ComputeTerrainBakeCore(
                w, h, total, volcanoes,
                _rawElevation, _isWaterMask, _isOpenWaterMask,
                _waterBfsDist, _waterBfsQueue, _smoothAlphaScratch,
                _distSeaToLand, _distLandToSea,
                _smoothElevA, _smoothElevB,
                _smoothColorA, _smoothColorB, _treeMask, _terrainPixels);

            _terrainDataTex.SetPixels32(_terrainPixels);
            _terrainDataTex.Apply(false, false);
            _smoothColorTex.SetPixels32(_smoothColorA);
            _smoothColorTex.Apply(false, false);

            _terrainVersion++;
            _terrainRebuildCount++;
        }

        private void StartAsyncTerrainRebuild()
        {
            if (World.world == null || World.world.tiles_list == null || _terrainDataTex == null) return;
            int w = _texWidth;
            int h = _texHeight;
            int total = w * h;
            if (World.world.tiles_list.Length < total) return;

            EnsureAsyncTerrainBuffers(total);
            List<Vector2Int> volcanoes = new List<Vector2Int>(4);
            if (_sourceTiles == null || _forceTerrainSnapshot)
            {
                SnapshotRawTerrainMainThread(w, h, total, _bgRawElev, _bgRawBiome, _bgIsWater, _bgColorA, _bgTerrainPixels, _bgTreeMask, volcanoes);
                _forceTerrainSnapshot = false;
                _wholeMapChanged = true;
            }
            else CaptureVolcanoes(volcanoes);

            // All arrays are captured by value. Workers never touch WorldTile
            // objects or mutable renderer fields, even during a world change.
            var source = _sourceTiles;
            var elevation = _bgRawElev;
            var biome = _bgRawBiome;
            var water = _bgIsWater;
            var open = _bgIsOpenWater;
            var bfs = _bgWaterBfsDist;
            var bfsQueue = _bgWaterBfsQueue;
            var alpha = _bgAlphaScratch;
            var sea = _bgDistSea;
            var land = _bgDistLand;
            var smoothA = _bgSmoothElevA;
            var smoothB = _bgSmoothElevB;
            var colorA = _bgColorA;
            var colorB = _bgColorB;
            var trees = _bgTreeMask;
            var pixels = _bgTerrainPixels;
            _terrainWorkerGen = _worldGenToken;
            _terrainWorkerTask = Task.Run(() =>
            {
                if (source != null)
                    for (int i = 0; i < total; i++)
                    {
                        TileInput input = source[i];
                        colorA[i] = input.Ground;
                        pixels[i] = input.Terrain;
                        elevation[i] = input.Terrain.r;
                        biome[i] = input.Biome;
                        trees[i] = input.Tree;
                        water[i] = input.Water;
                    }
                ComputeTerrainBakeCore(w, h, total, volcanoes, elevation, water, open, bfs, bfsQueue, alpha,
                    sea, land, smoothA, smoothB, colorA, colorB, trees, pixels);
            });
        }

        /// <summary>
        /// Pure CPU/math terrain bake (100% thread-safe: touches ZERO Unity objects!).
        /// </summary>
        private static void ComputeTerrainBakeCore(
            int w, int h, int total, List<Vector2Int> volcanoes,
            byte[] rawElev, byte[] isWaterMask, byte[] isOpenWaterMask,
            byte[] waterBfsDist, int[] waterBfsQueue, byte[] alphaScratch,
            short[] distSeaToLand, short[] distLandToSea,
            byte[] smoothElevA, byte[] smoothElevB,
            Color32[] colorA, Color32[] colorB, byte[] treeMask, Color32[] terrainPixels)
        {
            // 1. Sculpt compact volcanic cones into raw elevation
            if (volcanoes != null && volcanoes.Count > 0)
            {
                const int coneRadius = 5;
                const float coneRadiusF = 5.0f;
                for (int v = 0; v < volcanoes.Count; v++)
                {
                    int cx = volcanoes[v].x;
                    int cy = volcanoes[v].y;
                    int yMin = cy - coneRadius; if (yMin < 0) yMin = 0;
                    int yMax = cy + coneRadius; if (yMax >= h) yMax = h - 1;
                    int xMin = cx - coneRadius; if (xMin < 0) xMin = 0;
                    int xMax = cx + coneRadius; if (xMax >= w) xMax = w - 1;

                    for (int py = yMin; py <= yMax; py++)
                    {
                        int dy = py - cy;
                        int row = py * w;
                        for (int px = xMin; px <= xMax; px++)
                        {
                            int dx = px - cx;
                            float dist = (float)Math.Sqrt(dx * dx + dy * dy);
                            if (dist > coneRadiusF) continue;
                            float t = 1.0f - (dist / coneRadiusF);
                            float cone = t * t * (3.0f - 2.0f * t);
                            int targetElev = (int)(110.0f + cone * 138.0f);
                            if (targetElev > 248) targetElev = 248;
                            int idx = row + px;
                            if (targetElev > rawElev[idx]) rawElev[idx] = (byte)targetElev;
                        }
                    }
                }
            }

            // 2. Dual 2-pass Chamfer Distance Transform
            for (int i = 0; i < total; i++)
            {
                if (isWaterMask[i] != 0)
                {
                    distSeaToLand[i] = CoastMaxDistUnits;
                    distLandToSea[i] = 0;
                }
                else
                {
                    distSeaToLand[i] = 0;
                    distLandToSea[i] = LandMaxDistUnits;
                }
            }
            RunChamfer2Pass(distSeaToLand, w, h, CoastMaxDistUnits);
            RunChamfer2Pass(distLandToSea, w, h, LandMaxDistUnits);

            // 2.5 Phase 6 (#57): Classify Open Ocean & Bays (_distSeaToLand >= 9, i.e., >=3 tiles wide!) vs Narrow Inland Rivers (1-2 tiles)
            // Expand max 4 steps along water with _distSeaToLand >= 6 (+1 shoreline edge) so bays trigger coastal foam while thin rivers stay foam-free!
            Array.Clear(isOpenWaterMask, 0, total);
            for (int i = 0; i < total; i++) waterBfsDist[i] = 255;

            int head = 0;
            int tail = 0;
            for (int i = 0; i < total; i++)
            {
                if (isWaterMask[i] != 0 && distSeaToLand[i] >= 9)
                {
                    isOpenWaterMask[i] = 1;
                    waterBfsDist[i] = 0;
                    waterBfsQueue[tail++] = i;
                }
            }

            const byte maxExpandSteps = 4;
            while (head < tail)
            {
                int cur = waterBfsQueue[head++];
                byte nextDist = (byte)(waterBfsDist[cur] + 1);
                if (nextDist > maxExpandSteps) continue;

                int x = cur % w;
                int y = cur / w;

                if (x > 0)
                {
                    int n = cur - 1;
                    if (isWaterMask[n] != 0 && isOpenWaterMask[n] == 0)
                    {
                        isOpenWaterMask[n] = 1;
                        waterBfsDist[n] = nextDist;
                        if (distSeaToLand[n] >= 6) waterBfsQueue[tail++] = n;
                    }
                }
                if (x < w - 1)
                {
                    int n = cur + 1;
                    if (isWaterMask[n] != 0 && isOpenWaterMask[n] == 0)
                    {
                        isOpenWaterMask[n] = 1;
                        waterBfsDist[n] = nextDist;
                        if (distSeaToLand[n] >= 6) waterBfsQueue[tail++] = n;
                    }
                }
                if (y > 0)
                {
                    int n = cur - w;
                    if (isWaterMask[n] != 0 && isOpenWaterMask[n] == 0)
                    {
                        isOpenWaterMask[n] = 1;
                        waterBfsDist[n] = nextDist;
                        if (distSeaToLand[n] >= 6) waterBfsQueue[tail++] = n;
                    }
                }
                if (y < h - 1)
                {
                    int n = cur + w;
                    if (isWaterMask[n] != 0 && isOpenWaterMask[n] == 0)
                    {
                        isOpenWaterMask[n] = 1;
                        waterBfsDist[n] = nextDist;
                        if (distSeaToLand[n] >= 6) waterBfsQueue[tail++] = n;
                    }
                }
            }

            // 3. 5-pass Gaussian elevation smoothing + open-water clamping + class-preserving smooth
            SmoothElevation3x3(rawElev, smoothElevB, w, h);
            SmoothElevation3x3(smoothElevB, smoothElevA, w, h);
            SmoothElevation3x3(smoothElevA, smoothElevB, w, h);
            SmoothElevation3x3(smoothElevB, smoothElevA, w, h);
            SmoothElevation3x3(smoothElevA, smoothElevB, w, h);

            const byte maxWaterElev = 82;
            const byte minLandElev = 101;
            for (int i = 0; i < total; i++)
            {
                byte v = smoothElevB[i];
                if (isOpenWaterMask[i] != 0)
                {
                    if (v > maxWaterElev) v = maxWaterElev;
                }
                else
                {
                    if (v < minLandElev) v = minLandElev;
                }
                smoothElevB[i] = v;
            }
            SmoothElevationWithinClass(smoothElevB, smoothElevA, isOpenWaterMask, w, h, maxWaterElev, minLandElev);

            // 3.5 Build Bilinear _SmoothColorTex (narrow-river land color fill + woodland shadows + 2-pass smooth)
            for (int i = 0; i < total; i++)
            {
                bool isNarrowRiver = (isWaterMask[i] != 0 && isOpenWaterMask[i] == 0);
                waterBfsDist[i] = isNarrowRiver ? (byte)0 : (byte)1;
            }
            for (int iter = 0; iter < 3; iter++)
            {
                Color32[] srcC = (iter % 2 == 0) ? colorA : colorB;
                Color32[] dstC = (iter % 2 == 0) ? colorB : colorA;
                byte[] srcV = (iter % 2 == 0) ? waterBfsDist : alphaScratch;
                byte[] dstV = (iter % 2 == 0) ? alphaScratch : waterBfsDist;

                for (int y = 0; y < h; y++)
                {
                    int row = y * w;
                    int ym1 = y > 0 ? row - w : row;
                    int yp1 = y < h - 1 ? row + w : row;
                    for (int x = 0; x < w; x++)
                    {
                        int idx = row + x;
                        if (srcV[idx] != 0)
                        {
                            dstC[idx] = srcC[idx];
                            dstV[idx] = 1;
                            continue;
                        }

                        int rSum = 0, gSum = 0, bSum = 0, cnt = 0;
                        if (x > 0 && srcV[idx - 1] != 0 && isOpenWaterMask[idx - 1] == 0) { Color32 c = srcC[idx - 1]; rSum += c.r; gSum += c.g; bSum += c.b; cnt++; }
                        if (x < w - 1 && srcV[idx + 1] != 0 && isOpenWaterMask[idx + 1] == 0) { Color32 c = srcC[idx + 1]; rSum += c.r; gSum += c.g; bSum += c.b; cnt++; }
                        if (y > 0 && srcV[ym1 + x] != 0 && isOpenWaterMask[ym1 + x] == 0) { Color32 c = srcC[ym1 + x]; rSum += c.r; gSum += c.g; bSum += c.b; cnt++; }
                        if (y < h - 1 && srcV[yp1 + x] != 0 && isOpenWaterMask[yp1 + x] == 0) { Color32 c = srcC[yp1 + x]; rSum += c.r; gSum += c.g; bSum += c.b; cnt++; }

                        if (cnt > 0)
                        {
                            dstC[idx] = new Color32((byte)(rSum / cnt), (byte)(gSum / cnt), (byte)(bSum / cnt), 255);
                            dstV[idx] = 1;
                        }
                        else
                        {
                            dstC[idx] = srcC[idx];
                            dstV[idx] = 0;
                        }
                    }
                }
            }
            Array.Copy(colorB, colorA, total);

            // Soft woodland dappled shade under live trees (-15% canopy shade, -9% SE drop shadow)
            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    int idx = row + x;
                    if (treeMask[idx] == 0) continue;

                    Color32 c = colorA[idx];
                    colorA[idx] = new Color32(
                        (byte)((c.r * 217) >> 8),
                        (byte)((c.g * 222) >> 8),
                        (byte)((c.b * 215) >> 8),
                        255);

                    int sx = x + 1;
                    int sy = y - 1;
                    if (sx < w && sy >= 0)
                    {
                        int sIdx = sy * w + sx;
                        if (isWaterMask[sIdx] == 0)
                        {
                            Color32 sc = colorA[sIdx];
                            colorA[sIdx] = new Color32(
                                (byte)((sc.r * 233) >> 8),
                                (byte)((sc.g * 236) >> 8),
                                (byte)((sc.b * 232) >> 8),
                                255);
                        }
                    }
                }
            }

            SmoothColor3x3(colorA, colorB, w, h);
            SmoothColor3x3(colorB, colorA, w, h);

            // 4. Final pack: R=smoothElev, G=biomeCode, B=sign-clamped CoastSDF, A=full-res smooth waterMask
            float invCoast = 0.5f / CoastMaxDistUnits;
            float invLand = 0.5f / LandMaxDistUnits;
            for (int i = 0; i < total; i++)
            {
                float sdf = isWaterMask[i] != 0
                    ? (0.5f - distSeaToLand[i] * invCoast)
                    : (0.5f + distLandToSea[i] * invLand);
                int sdfInt = (int)(sdf * 255.0f + 0.5f);
                if (sdfInt < 0) sdfInt = 0;
                else if (sdfInt > 255) sdfInt = 255;
                smoothElevB[i] = (byte)sdfInt;
            }

            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                int ym1 = y > 0 ? row - w : row;
                int yp1 = y < h - 1 ? row + w : row;
                for (int x = 0; x < w; x++)
                {
                    int xm1 = x > 0 ? x - 1 : x;
                    int xp1 = x < w - 1 ? x + 1 : x;
                    int idx = row + x;

                    int sdfSum =
                        smoothElevB[idx] * 4 +
                        smoothElevB[row + xm1] * 2 +
                        smoothElevB[row + xp1] * 2 +
                        smoothElevB[ym1 + x] * 2 +
                        smoothElevB[yp1 + x] * 2 +
                        smoothElevB[ym1 + xm1] +
                        smoothElevB[ym1 + xp1] +
                        smoothElevB[yp1 + xm1] +
                        smoothElevB[yp1 + xp1];

                    byte sdfVal = (byte)(sdfSum >> 4);
                    bool isW = isWaterMask[idx] != 0;
                    if (isW)
                    {
                        if (sdfVal > 126) sdfVal = 126;
                    }
                    else
                    {
                        if (sdfVal < 128) sdfVal = 128;
                    }

                    int wNeighbors =
                        isWaterMask[row + xm1] * 2 +
                        isWaterMask[row + xp1] * 2 +
                        isWaterMask[ym1 + x] * 2 +
                        isWaterMask[yp1 + x] * 2 +
                        isWaterMask[ym1 + xm1] +
                        isWaterMask[ym1 + xp1] +
                        isWaterMask[yp1 + xm1] +
                        isWaterMask[yp1 + xp1];

                    byte waterCov;
                    if (isW)
                    {
                        int rawCov = ((4 + wNeighbors) * 255) >> 4;
                        waterCov = (byte)(rawCov < 204 ? 204 : rawCov);
                    }
                    else
                    {
                        int bankCov = (wNeighbors * 110) / 12;
                        waterCov = (byte)(bankCov > 110 ? 110 : bankCov);
                    }

                    Color32 px = terrainPixels[idx];
                    px.r = smoothElevA[idx];
                    px.b = sdfVal;
                    px.a = waterCov;
                    terrainPixels[idx] = px;
                }
            }
        }

        // =====================================================================
        // Half-Res Political Bake Pipeline (Synchronous on load; Async Task.Run during play)
        // =====================================================================

        private readonly MapModeBridge.ZoneOwners _resolvedOwners = new MapModeBridge.ZoneOwners();

        // Only the default kingdom and alliance modes have a city-wide
        // answer. Re-evaluate each owner's hierarchy and colour for this
        // frame before copying the pixels to the political worker.
        internal static bool SnapshotClaims(MapModeBridge.ZoneOwners owners, MetaType activeMode,
            List<TileZone> zones, int width, int height, long[] keys, Color32[] colors, Dictionary<long,Color32> palette)
        {
            var claims = ResidentDirtyZones.Claims;
            if (!owners.ByCity || Config.worldLoading || CK3NativeEngine.IsActive ||
                !claims.Prepare(zones,width,height)) return false;
            foreach (var pair in claims.Groups)
            {
                var group = pair.Value;
                var meta = owners.Get(group[0].Zone,out var kind);
                if (!(meta is NanoObject owner)) continue;
                long key = (owner.id << 5) | ((long)kind & 31L);
                if (!palette.TryGetValue(key,out var color))
                {
                    color = MapModeBridge.GetMetaDisplayColor(meta,activeMode);
                    palette.Add(key,color);
                }
                for (int i=0; i<group.Count; i++)
                {
                    int index = group[i].Pixel;
                    keys[index] = key;
                    colors[index] = color;
                }
            }
            return true;
        }

        private bool SnapshotPoliticalZonesMainThread(
            long[] dstOwnerKeys, Color32[] dstColors, Dictionary<long, Color32> dstColorMap)
        {
            int hlTotal = _hlWidth * _hlHeight;
            Array.Clear(dstOwnerKeys, 0, hlTotal);
            dstColorMap.Clear();

            // Tier 1 (#78): custom De Jure / Government political modes take precedence over native MapModes
            CustomMapMode customMode = CK3InstitutionSystem.ActiveCustomMode;
            if (customMode != CustomMapMode.None && World.world.zone_calculator != null)
            {
                List<TileZone> customZones = World.world.zone_calculator.zones;
                if (customZones == null) return false;
                for (int i = 0; i < customZones.Count; i++)
                {
                    TileZone z = customZones[i];
                    if (z == null || z.x < 0 || z.y < 0 || z.x >= _hlWidth || z.y >= _hlHeight) continue;

                    long ck;
                    string cn;
                    Color32 cc;
                    if (!CK3InstitutionSystem.TryResolveZone(z, customMode, out ck, out cn, out cc)) continue;

                    int cIdx = z.y * _hlWidth + z.x;
                    dstOwnerKeys[cIdx] = ck;
                    dstColors[cIdx] = cc;
                    if (!dstColorMap.ContainsKey(ck)) dstColorMap[ck] = cc;
                }
                return true;
            }

            MetaTypeAsset activeAsset;
            MetaType activeMode = MapModeBridge.GetEffectivePoliticalMode(out activeAsset);
            if (activeMode == MetaType.None) return false;
            _resolvedOwners.Begin(activeMode,activeAsset);

            ZoneCalculator zc = World.world.zone_calculator;
            List<TileZone> zones = zc != null ? zc.zones : null;
            if (zones == null) return false;
            if (SnapshotClaims(_resolvedOwners,activeMode,zones,_hlWidth,_hlHeight,
                dstOwnerKeys,dstColors,dstColorMap)) return true;

            for (int i = 0; i < zones.Count; i++)
            {
                TileZone z = zones[i];
                if (z == null || z.x < 0 || z.y < 0 || z.x >= _hlWidth || z.y >= _hlHeight) continue;

                MetaType resolvedType;
                IMetaObject meta = _resolvedOwners.Get(z, out resolvedType);
                if (meta == null) continue;

                NanoObject nano = meta as NanoObject;
                if (nano == null) continue;

                int zIdx = z.y * _hlWidth + z.x;
                long ownerKey = (nano.id << 5) | ((long)resolvedType & 31L);
                Color32 col;
                if (!dstColorMap.TryGetValue(ownerKey,out col))
                {
                    col = MapModeBridge.GetMetaDisplayColor(meta, activeMode);
                    dstColorMap[ownerKey] = col;
                }
                dstOwnerKeys[zIdx] = ownerKey;
                dstColors[zIdx] = col;
            }

            return true;
        }

        private void RebuildPoliticalTexturesSync()
        {
            if (World.world == null || World.world.zone_calculator == null || _politicalTex == null) return;

            bool hasAny = SnapshotPoliticalZonesMainThread(_zoneOwnerKeys, _zoneColors, _ownerColorMap);
            ComputePoliticalBakeCore(
                hasAny, _texWidth, _texHeight, _polWidth, _polHeight, _hlWidth, _hlHeight, _hlTexWidth, _hlTexHeight,
                _zoneOwnerKeys, _ownerColorMap, _isOpenWaterMask,
                _pixelKingdomId, _pixelKingdomIdB,
                _polBandMaskA, _polBandMaskB, _distPoliticalInward, _polAlphaScratch,
                _smoothHighlightOwner, _politicalPixels);

            _politicalTex.SetPixels32(_politicalPixels);
            _politicalTex.Apply(false, false);

            _politicalVersion++;
            _politicalRebuildCount++;
        }

        private void StartAsyncPoliticalRebuild()
        {
            if (World.world == null || World.world.zone_calculator == null || _politicalTex == null) return;

            int polTotal = _polWidth * _polHeight;
            int hlTotal = _hlWidth * _hlHeight;
            int hlTexTotal = _hlTexWidth * _hlTexHeight;
            int total = _texWidth * _texHeight;
            EnsureAsyncPoliticalBuffers(polTotal, hlTotal, hlTexTotal, total);

            // Snapshot before dispatch, including changes made this frame.
            bool hasAny = SnapshotPoliticalZonesMainThread(_zoneOwnerKeys, _zoneColors, _ownerColorMap);
            Array.Copy(_zoneOwnerKeys, _bgZoneOwnerKeys, hlTotal);
            Array.Copy(_zoneColors, _bgZoneColors, hlTotal);
            _bgOwnerColorMap.Clear();
            foreach (KeyValuePair<long, Color32> kv in _ownerColorMap)
            {
                _bgOwnerColorMap[kv.Key] = kv.Value;
            }
            Buffer.BlockCopy(_isOpenWaterMask, 0, _bgOpenWaterRef, 0, total);

            int gen = _worldGenToken;
            int tw = _texWidth, th = _texHeight, pw = _polWidth, ph = _polHeight;
            int hw = _hlWidth, hh = _hlHeight, htw = _hlTexWidth, hth = _hlTexHeight;
            _politicalWorkerGen = gen;
            // Keep an in-flight worker on its own generation's buffers even
            // when another map of exactly the same dimensions replaces it.
            var owners = _bgZoneOwnerKeys;
            var colors = _bgOwnerColorMap;
            var water = _bgOpenWaterRef;
            var ids = _bgPixelKingdomId;
            var idsB = _bgPixelKingdomIdB;
            var mask = _bgPolBandMaskA;
            var maskB = _bgPolBandMaskB;
            var dist = _bgDistPolInward;
            var alpha = _bgPolAlphaScratch;
            var highlight = _bgSmoothHighlightOwner;
            var pixels = _bgPolPixels;
            _politicalWorkerTask = Task.Run(() =>
            {
                ComputePoliticalBakeCore(
                    hasAny, tw, th, pw, ph, hw, hh, htw, hth,
                    owners, colors, water, ids, idsB, mask, maskB, dist, alpha, highlight, pixels);
            });
        }

        private static float Hash2D01(int x, int y)
        {
            unchecked
            {
                uint n = (uint)(x * 374761393 + y * 668265263);
                n = (n ^ (n >> 13)) * 1274126177u;
                n = n ^ (n >> 16);
                return (n & 0x00FFFFFFu) * (1.0f / 16777216.0f);
            }
        }

        private static float SmoothValueNoise2D(float x, float y)
        {
            int xi = x >= 0.0f ? (int)x : (int)x - 1;
            int yi = y >= 0.0f ? (int)y : (int)y - 1;
            float fx = x - xi;
            float fy = y - yi;
            float ux = fx * fx * (3.0f - 2.0f * fx);
            float uy = fy * fy * (3.0f - 2.0f * fy);

            float v00 = Hash2D01(xi, yi);
            float v10 = Hash2D01(xi + 1, yi);
            float v01 = Hash2D01(xi, yi + 1);
            float v11 = Hash2D01(xi + 1, yi + 1);

            float vx0 = v00 + (v10 - v00) * ux;
            float vx1 = v01 + (v11 - v01) * ux;
            return vx0 + (vx1 - vx0) * uy;
        }

        private static void BuildCircularGaussianKernel(int radius, out int[] ox, out int[] oy, out int[] weights, out int count)
        {
            int side = radius * 2 + 1;
            int maxPts = side * side;
            ox = new int[maxPts];
            oy = new int[maxPts];
            weights = new int[maxPts];
            count = 0;

            double r2Max = radius * radius + 0.5;
            double invTwoSigma2 = 1.0 / (2.0 * Math.Max(0.6, radius * 0.58) * Math.Max(0.6, radius * 0.58));

            for (int dy = -radius; dy <= radius; dy++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    int d2 = dx * dx + dy * dy;
                    if (d2 > r2Max) continue;
                    ox[count] = dx;
                    oy[count] = dy;
                    int w = (int)Math.Round(Math.Exp(-d2 * invTwoSigma2) * 1024.0);
                    if (w < 16) w = 16;
                    weights[count] = w;
                    count++;
                }
            }
        }

        private static void DilateBandMaskSeparable(byte[] maskA, byte[] maskB, int w, int h, int radius)
        {
            // Horizontal pass: maskA -> maskB
            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                int run = 0;
                for (int x = 0; x <= radius && x < w; x++)
                {
                    if (maskA[row + x] != 0) run++;
                }
                for (int x = 0; x < w; x++)
                {
                    maskB[row + x] = run > 0 ? (byte)1 : (byte)0;
                    int outIdx = x - radius;
                    if (outIdx >= 0 && maskA[row + outIdx] != 0) run--;
                    int inIdx = x + radius + 1;
                    if (inIdx < w && maskA[row + inIdx] != 0) run++;
                }
            }

            // Vertical pass: maskB -> maskA
            for (int x = 0; x < w; x++)
            {
                int run = 0;
                for (int y = 0; y <= radius && y < h; y++)
                {
                    if (maskB[y * w + x] != 0) run++;
                }
                for (int y = 0; y < h; y++)
                {
                    maskA[y * w + x] = run > 0 ? (byte)1 : (byte)0;
                    int outY = y - radius;
                    if (outY >= 0 && maskB[outY * w + x] != 0) run--;
                    int inY = y + radius + 1;
                    if (inY < h && maskB[inY * w + x] != 0) run++;
                }
            }
        }

        /// <summary>
        /// Phase 7 Multi-Label Organic Curved Border Pipeline (100% thread-safe!):
        /// 1. Deterministic 2-octave Domain Warp breaking 8x8 TileZone vertical/horizontal grid alignment (respecting open ocean);
        /// 2. 3-pass border-band Circular Gaussian Majority Voting (0-GC fixed 12-slot voting, skipping ~88% heartland);
        /// 3. Curved _smoothHighlightOwner output matching _PoliticalTex exact curves;
        /// 4. Chamfer inward distance + 3x3 AA border ribbon (internal kingdom city grid lines removed per #64!).
        /// </summary>
        private static void ComputePoliticalBakeCore(
            bool hasAny,
            int texW, int texH, int polW, int polH, int hlW, int hlH, int hlTexW, int hlTexH,
            long[] zoneOwnerKeys, Dictionary<long, Color32> ownerColorMap, byte[] openWaterMask,
            long[] pixelKingdomId, long[] pixelKingdomIdB,
            byte[] bandMaskA, byte[] bandMaskB, short[] distPolInward, byte[] polAlphaScratch,
            long[] smoothHighlightOwner, Color32[] polPixels)
        {
            int polTotal = polW * polH;
            int hlTexTotal = hlTexW * hlTexH;
            Array.Clear(pixelKingdomId, 0, polTotal);
            Array.Clear(polPixels, 0, polTotal);
            Array.Clear(smoothHighlightOwner, 0, hlTexTotal);

            if (!hasAny) return;

            float scaleX = (float)texW / polW;
            float scaleY = (float)texH / polH;

            // Step 1: Organic 2-octave Domain Warp sampling from TileZone grid (respecting open ocean mask)
            // Reuse polAlphaScratch temporarily as polOpenWaterMask (1 = open ocean/bay, 0 = land/narrow river)
            for (int py = 0; py < polH; py++)
            {
                float wy = (py + 0.5f) * scaleY;
                int ty = (int)wy;
                if (ty >= texH) ty = texH - 1;

                int polRow = py * polW;
                int texRow = ty * texW;

                for (int px = 0; px < polW; px++)
                {
                    float wx = (px + 0.5f) * scaleX;
                    int tx = (int)wx;
                    if (tx >= texW) tx = texW - 1;

                    int pIdx = polRow + px;
                    if (openWaterMask[texRow + tx] != 0)
                    {
                        polAlphaScratch[pIdx] = 1;
                        continue;
                    }
                    polAlphaScratch[pIdx] = 0;

                    // Deterministic 2-octave smooth noise warp (~+-3.2 world tiles = +-0.40 TileZone)
                    float n1x = SmoothValueNoise2D(wx * 0.045f + 13.7f, wy * 0.045f + 29.3f) * 2.0f - 1.0f;
                    float n2x = SmoothValueNoise2D(wx * 0.095f + 71.1f, wy * 0.095f + 43.9f) * 2.0f - 1.0f;
                    float n1y = SmoothValueNoise2D(wx * 0.045f + 101.3f, wy * 0.045f + 57.1f) * 2.0f - 1.0f;
                    float n2y = SmoothValueNoise2D(wx * 0.095f + 19.7f, wy * 0.095f + 83.5f) * 2.0f - 1.0f;

                    float dxTiles = (n1x * 0.68f + n2x * 0.32f) * 3.20f;
                    float dyTiles = (n1y * 0.68f + n2y * 0.32f) * 3.20f;

                    int stx = (int)(wx + dxTiles);
                    if (stx < 0) stx = 0; else if (stx >= texW) stx = texW - 1;
                    int sty = (int)(wy + dyTiles);
                    if (sty < 0) sty = 0; else if (sty >= texH) sty = texH - 1;

                    // Reject warp if it crosses into open ocean (keeps coastal silhouettes faithful!)
                    if (openWaterMask[sty * texW + stx] != 0)
                    {
                        stx = tx;
                        sty = ty;
                    }

                    int zx = stx >> 3; if (zx >= hlW) zx = hlW - 1;
                    int zy = sty >> 3; if (zy >= hlH) zy = hlH - 1;
                    int zIdx = zy * hlW + zx;

                    long ownerKey = zoneOwnerKeys[zIdx];
                    if (ownerKey == 0L) continue;

                    pixelKingdomId[pIdx] = ownerKey;
                }
            }

            // Step 2: 3-Pass Border-Band Circular Gaussian Majority Voting on pixelKingdomId
            float zpAvg = 0.5f * ((float)polW / Math.Max(1, hlW) + (float)polH / Math.Max(1, hlH));
            int radius = (int)Math.Round(zpAvg * 0.90f);
            if (radius < 2) radius = 2;
            else if (radius > 4) radius = 4;

            int[] kOx, kOy, kW;
            int kCount;
            BuildCircularGaussianKernel(radius, out kOx, out kOy, out kW, out kCount);

            long[] candKeys = new long[12];
            int[] candWeights = new int[12];

            for (int pass = 0; pass < 3; pass++)
            {
                long[] src = (pass & 1) == 0 ? pixelKingdomId : pixelKingdomIdB;
                long[] dst = (pass & 1) == 0 ? pixelKingdomIdB : pixelKingdomId;

                Array.Clear(bandMaskA, 0, polTotal);
                for (int y = 0; y < polH; y++)
                {
                    int row = y * polW;
                    for (int x = 0; x < polW; x++)
                    {
                        int idx = row + x;
                        if (polAlphaScratch[idx] != 0) continue;
                        long cur = src[idx];
                        if ((x > 0 && polAlphaScratch[idx - 1] == 0 && src[idx - 1] != cur) ||
                            (x < polW - 1 && polAlphaScratch[idx + 1] == 0 && src[idx + 1] != cur) ||
                            (y > 0 && polAlphaScratch[idx - polW] == 0 && src[idx - polW] != cur) ||
                            (y < polH - 1 && polAlphaScratch[idx + polW] == 0 && src[idx + polW] != cur))
                        {
                            bandMaskA[idx] = 1;
                        }
                    }
                }

                DilateBandMaskSeparable(bandMaskA, bandMaskB, polW, polH, radius + 1);

                for (int y = 0; y < polH; y++)
                {
                    int row = y * polW;
                    for (int x = 0; x < polW; x++)
                    {
                        int idx = row + x;
                        if (polAlphaScratch[idx] != 0)
                        {
                            dst[idx] = 0L;
                            continue;
                        }
                        long cur = src[idx];
                        if (bandMaskA[idx] == 0)
                        {
                            dst[idx] = cur;
                            continue;
                        }

                        int candCount = 0;
                        for (int k = 0; k < kCount; k++)
                        {
                            int nx = x + kOx[k];
                            int ny = y + kOy[k];
                            if ((uint)nx >= (uint)polW || (uint)ny >= (uint)polH) continue;
                            int nIdx = ny * polW + nx;
                            if (polAlphaScratch[nIdx] != 0) continue;

                            long nKey = src[nIdx];
                            int w = kW[k];
                            int found = -1;
                            for (int c = 0; c < candCount; c++)
                            {
                                if (candKeys[c] == nKey) { found = c; break; }
                            }
                            if (found >= 0)
                            {
                                candWeights[found] += w;
                            }
                            else if (candCount < 12)
                            {
                                candKeys[candCount] = nKey;
                                candWeights[candCount] = w;
                                candCount++;
                            }
                        }

                        long bestKey = cur;
                        int bestW = -1;
                        for (int c = 0; c < candCount; c++)
                        {
                            int cw = candWeights[c];
                            if (cw > bestW || (cw == bestW && candKeys[c] == cur))
                            {
                                bestW = cw;
                                bestKey = candKeys[c];
                            }
                        }
                        dst[idx] = bestKey;
                    }
                }
            }

            // 3 passes ended in pixelKingdomIdB (0->B, 1->A, 2->B) -> copy to pixelKingdomId
            Array.Copy(pixelKingdomIdB, pixelKingdomId, polTotal);

            // Re-assign RGB colors from smoothed finalOwner
            for (int i = 0; i < polTotal; i++)
            {
                long kId = pixelKingdomId[i];
                if (kId == 0L)
                {
                    polPixels[i] = new Color32(0, 0, 0, 0);
                }
                else
                {
                    Color32 col;
                    if (!ownerColorMap.TryGetValue(kId, out col))
                    {
                        col = new Color32(180, 150, 110, 255);
                    }
                    polPixels[i] = new Color32(col.r, col.g, col.b, 255);
                }
            }

            // Step 3: Populate Curved Highlight Owner Grid (exact match with smoothed curved borders!)
            float hlScaleX = (float)polW / hlTexW;
            float hlScaleY = (float)polH / hlTexH;
            for (int hy = 0; hy < hlTexH; hy++)
            {
                int py = (int)((hy + 0.5f) * hlScaleY);
                if (py >= polH) py = polH - 1;
                int pRow = py * polW;
                int hRow = hy * hlTexW;
                for (int hx = 0; hx < hlTexW; hx++)
                {
                    int px = (int)((hx + 0.5f) * hlScaleX);
                    if (px >= polW) px = polW - 1;
                    smoothHighlightOwner[hRow + hx] = pixelKingdomId[pRow + px];
                }
            }

            // Step 4: Chamfer inward distance + 3x3 AA border ribbon on smoothed pixelKingdomId
            float avgScale = 0.5f * ((float)polW / texW + (float)polH / texH);
            int borderUnits = (int)(PoliticalBorderUnits * avgScale + 0.5f);
            if (borderUnits < 10) borderUnits = 10;

            for (int y = 0; y < polH; y++)
            {
                int row = y * polW;
                bool edgeY = (y == 0 || y == polH - 1);
                for (int x = 0; x < polW; x++)
                {
                    int idx = row + x;
                    long kId = pixelKingdomId[idx];
                    if (kId == 0L)
                    {
                        distPolInward[idx] = 0;
                        continue;
                    }

                    bool isBorder = edgeY || x == 0 || x == polW - 1;
                    if (!isBorder)
                    {
                        if (pixelKingdomId[idx - 1] != kId ||
                            pixelKingdomId[idx + 1] != kId ||
                            pixelKingdomId[idx - polW] != kId ||
                            pixelKingdomId[idx + polW] != kId)
                        {
                            isBorder = true;
                        }
                    }

                    distPolInward[idx] = isBorder ? (short)1 : (short)borderUnits;
                }
            }

            RunChamfer2Pass(distPolInward, polW, polH, borderUnits);

            float invBand = 1.0f / borderUnits;
            for (int i = 0; i < polTotal; i++)
            {
                if (pixelKingdomId[i] == 0L)
                {
                    polPixels[i] = new Color32(0, 0, 0, 0);
                    polAlphaScratch[i] = 0;
                }
                else
                {
                    float norm = distPolInward[i] * invBand;
                    if (norm < 0.0f) norm = 0.0f;
                    else if (norm > 1.0f) norm = 1.0f;
                    int aInt = (int)((0.05f + 0.95f * norm) * 255.0f + 0.5f);
                    if (aInt < 12) aInt = 12;
                    else if (aInt > 255) aInt = 255;
                    polAlphaScratch[i] = (byte)aInt;
                }
            }

            for (int y = 0; y < polH; y++)
            {
                int row = y * polW;
                int ym1 = y > 0 ? row - polW : row;
                int yp1 = y < polH - 1 ? row + polW : row;
                for (int x = 0; x < polW; x++)
                {
                    int idx = row + x;
                    if (pixelKingdomId[idx] == 0L) continue;

                    int xm1 = x > 0 ? x - 1 : x;
                    int xp1 = x < polW - 1 ? x + 1 : x;
                    int aSum =
                        polAlphaScratch[idx] * 4 +
                        polAlphaScratch[row + xm1] * 2 +
                        polAlphaScratch[row + xp1] * 2 +
                        polAlphaScratch[ym1 + x] * 2 +
                        polAlphaScratch[yp1 + x] * 2 +
                        polAlphaScratch[ym1 + xm1] +
                        polAlphaScratch[ym1 + xp1] +
                        polAlphaScratch[yp1 + xm1] +
                        polAlphaScratch[yp1 + xp1];

                    int aFinal = aSum >> 4;
                    if (aFinal < 12) aFinal = 12;
                    else if (aFinal > 255) aFinal = 255;

                    Color32 c = polPixels[idx];
                    c.a = (byte)aFinal;
                    polPixels[idx] = c;
                }
            }
        }

        // =====================================================================
        // Static Helpers (100% thread-safe)
        // =====================================================================

        private static byte ComputeEffectiveRawElevation(WorldTile tile, TileTypeBase t)
        {
            int heightClamped = tile.Height;
            if (heightClamped < 0) heightClamped = 0;
            else if (heightClamped > 255) heightClamped = 255;

            if (t != null)
            {
                if (t.mountains || t.summit)
                {
                    if (heightClamped < 218) heightClamped = 218;
                }
                else if (t.rocks || t.id == "hills" || (tile.main_type != null && tile.main_type.id == "hills"))
                {
                    if (heightClamped < 185) heightClamped = 185;
                }
            }
            return (byte)heightClamped;
        }

        private static byte ClassifyStructuralBiome(WorldTile tile, TileTypeBase t, bool isWater)
        {
            if (t == null || isWater) return 0;
            if (t.lava) return 6;
            if (t.mountains || t.summit) return 5;
            if (t.rocks || t.id == "hills" || (tile.main_type != null && tile.main_type.id == "hills")) return 4;
            string id = t.id;
            if (t.forever_frozen || (!string.IsNullOrEmpty(id) &&
                (id.StartsWith("snow", StringComparison.Ordinal) ||
                 id.StartsWith("frozen", StringComparison.Ordinal) ||
                 id.StartsWith("permafrost", StringComparison.Ordinal) ||
                 id == "ice"))) return 3;
            if (t.sand || (!string.IsNullOrEmpty(id) && id.IndexOf("desert", StringComparison.Ordinal) >= 0)) return 2;
            return 1;
        }

        private static byte ClassifyBiome(WorldTile tile, TileTypeBase t, bool isWater)
        {
            if (t == null) return 0;

            if (isWater)
            {
                bool deep = (tile.main_type != null && tile.main_type.id == "deep_ocean") || tile.Height < 68;
                return deep ? (byte)0 : (byte)64;
            }
            if (t.lava) return 250;
            if (t.mountains || t.summit) return 236;
            if (t.rocks || t.id == "hills" || (tile.main_type != null && tile.main_type.id == "hills")) return 216;

            string id = t.id;
            if (t.forever_frozen || (!string.IsNullOrEmpty(id) &&
                (id.StartsWith("snow", StringComparison.Ordinal) ||
                 id.StartsWith("frozen", StringComparison.Ordinal) ||
                 id.StartsWith("permafrost", StringComparison.Ordinal) ||
                 id == "ice")))
            {
                return 230;
            }
            if (t.sand || (!string.IsNullOrEmpty(id) && id.IndexOf("desert", StringComparison.Ordinal) >= 0))
            {
                return 115;
            }

            bool isTree = tile.building != null && tile.building.asset != null &&
                          tile.building.asset.building_type == BuildingType.Building_Tree;
            if (isTree || (!string.IsNullOrEmpty(id) &&
                (id.IndexOf("jungle", StringComparison.Ordinal) >= 0 ||
                 id.IndexOf("swamp", StringComparison.Ordinal) >= 0 ||
                 id.IndexOf("birch", StringComparison.Ordinal) >= 0 ||
                 id.IndexOf("maple", StringComparison.Ordinal) >= 0 ||
                 id.IndexOf("enchanted", StringComparison.Ordinal) >= 0 ||
                 id.IndexOf("mushroom", StringComparison.Ordinal) >= 0 ||
                 id.IndexOf("corrupted", StringComparison.Ordinal) >= 0)))
            {
                return 191;
            }

            return 153;
        }

        private static void SmoothElevationWithinClass(byte[] src, byte[] dst, byte[] waterMask, int w, int h, byte maxWaterElev, byte minLandElev)
        {
            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                int ym1 = y > 0 ? row - w : row;
                int yp1 = y < h - 1 ? row + w : row;
                for (int x = 0; x < w; x++)
                {
                    int idx = row + x;
                    byte cls = waterMask[idx];
                    int xm1 = x > 0 ? x - 1 : x;
                    int xp1 = x < w - 1 ? x + 1 : x;

                    int sum = src[idx] * 4;
                    int weight = 4;

                    int n;
                    n = row + xm1; if (waterMask[n] == cls) { sum += src[n] * 2; weight += 2; }
                    n = row + xp1; if (waterMask[n] == cls) { sum += src[n] * 2; weight += 2; }
                    n = ym1 + x;   if (waterMask[n] == cls) { sum += src[n] * 2; weight += 2; }
                    n = yp1 + x;   if (waterMask[n] == cls) { sum += src[n] * 2; weight += 2; }
                    n = ym1 + xm1; if (waterMask[n] == cls) { sum += src[n];     weight += 1; }
                    n = ym1 + xp1; if (waterMask[n] == cls) { sum += src[n];     weight += 1; }
                    n = yp1 + xm1; if (waterMask[n] == cls) { sum += src[n];     weight += 1; }
                    n = yp1 + xp1; if (waterMask[n] == cls) { sum += src[n];     weight += 1; }

                    int val = (sum + (weight >> 1)) / weight;
                    if (cls != 0)
                    {
                        if (val > maxWaterElev) val = maxWaterElev;
                    }
                    else
                    {
                        if (val < minLandElev) val = minLandElev;
                    }
                    dst[idx] = (byte)val;
                }
            }
        }

        private static void SmoothElevation3x3(byte[] src, byte[] dst, int w, int h)
        {
            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                int ym1 = y > 0 ? (y - 1) * w : row;
                int yp1 = y < h - 1 ? (y + 1) * w : row;
                for (int x = 0; x < w; x++)
                {
                    int xm1 = x > 0 ? x - 1 : x;
                    int xp1 = x < w - 1 ? x + 1 : x;
                    int sum =
                        src[row + x] * 4 +
                        src[row + xm1] * 2 +
                        src[row + xp1] * 2 +
                        src[ym1 + x] * 2 +
                        src[yp1 + x] * 2 +
                        src[ym1 + xm1] +
                        src[ym1 + xp1] +
                        src[yp1 + xm1] +
                        src[yp1 + xp1];
                    dst[row + x] = (byte)(sum >> 4);
                }
            }
        }

        private static void SmoothColor3x3(Color32[] src, Color32[] dst, int w, int h)
        {
            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                int ym1 = y > 0 ? row - w : row;
                int yp1 = y < h - 1 ? row + w : row;
                for (int x = 0; x < w; x++)
                {
                    int xm1 = x > 0 ? x - 1 : x;
                    int xp1 = x < w - 1 ? x + 1 : x;

                    Color32 cC = src[row + x];
                    Color32 cL = src[row + xm1];
                    Color32 cR = src[row + xp1];
                    Color32 cD = src[ym1 + x];
                    Color32 cU = src[yp1 + x];
                    Color32 cDL = src[ym1 + xm1];
                    Color32 cDR = src[ym1 + xp1];
                    Color32 cUL = src[yp1 + xm1];
                    Color32 cUR = src[yp1 + xp1];

                    int r = (cC.r * 4 + (cL.r + cR.r + cD.r + cU.r) * 2 + cDL.r + cDR.r + cUL.r + cUR.r) >> 4;
                    int g = (cC.g * 4 + (cL.g + cR.g + cD.g + cU.g) * 2 + cDL.g + cDR.g + cUL.g + cUR.g) >> 4;
                    int b = (cC.b * 4 + (cL.b + cR.b + cD.b + cU.b) * 2 + cDL.b + cDR.b + cUL.b + cUR.b) >> 4;
                    dst[row + x] = new Color32((byte)r, (byte)g, (byte)b, 255);
                }
            }
        }

        private static void RunChamfer2Pass(short[] dist, int w, int h, int maxVal)
        {
            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                int prevRow = row - w;
                for (int x = 0; x < w; x++)
                {
                    int idx = row + x;
                    int d = dist[idx];
                    if (d == 0) continue;

                    if (x > 0)
                    {
                        int v = dist[idx - 1] + 3;
                        if (v < d) d = v;
                    }
                    if (y > 0)
                    {
                        int v = dist[prevRow + x] + 3;
                        if (v < d) d = v;
                        if (x > 0)
                        {
                            v = dist[prevRow + x - 1] + 4;
                            if (v < d) d = v;
                        }
                        if (x < w - 1)
                        {
                            v = dist[prevRow + x + 1] + 4;
                            if (v < d) d = v;
                        }
                    }
                    if (d > maxVal) d = maxVal;
                    dist[idx] = (short)d;
                }
            }

            for (int y = h - 1; y >= 0; y--)
            {
                int row = y * w;
                int nextRow = row + w;
                for (int x = w - 1; x >= 0; x--)
                {
                    int idx = row + x;
                    int d = dist[idx];
                    if (d == 0) continue;

                    if (x < w - 1)
                    {
                        int v = dist[idx + 1] + 3;
                        if (v < d) d = v;
                    }
                    if (y < h - 1)
                    {
                        int v = dist[nextRow + x] + 3;
                        if (v < d) d = v;
                        if (x < w - 1)
                        {
                            v = dist[nextRow + x + 1] + 4;
                            if (v < d) d = v;
                        }
                        if (x > 0)
                        {
                            v = dist[nextRow + x - 1] + 4;
                            if (v < d) d = v;
                        }
                    }
                    if (d > maxVal) d = maxVal;
                    dist[idx] = (short)d;
                }
            }
        }

        /// <summary>
        /// Structural political signature (NO hover/selection IDs! Hover/selection uses 18KB _HighlightTex in 0.03ms!).
        /// </summary>
        private static long ComputePoliticalSignature()
        {
            if (World.world == null) return 0;

            MetaTypeAsset activeAsset;
            MetaType activeMode = MapModeBridge.GetEffectivePoliticalMode(out activeAsset);

            long hash = 1469598103934665603L;
            hash = (hash ^ (int)activeMode) * 1099511628211L;
            CustomMapMode sigCustom = CK3InstitutionSystem.ActiveCustomMode;
            hash = (hash ^ (int)sigCustom) * 1099511628211L;
            hash = (hash ^ CK3TributarySystem.HierarchyVersion) * 1099511628211L;
            if (sigCustom != CustomMapMode.None)
            {
                hash = (hash ^ CK3InstitutionSystem.StateVersion) * 1099511628211L;
            }

            if (activeMode == MetaType.None && sigCustom == CustomMapMode.None) return hash;

            if (World.world.kingdoms != null && World.world.kingdoms.list != null)
            {
                List<Kingdom> list = World.world.kingdoms.list;
                for (int i = 0; i < list.Count; i++)
                {
                    Kingdom k = list[i];
                    if (k == null || !k.isAlive() || !k.isCiv() || k.wild) continue;
                    int zCount = k.countZones();
                    int cCount = k.cities != null ? k.cities.Count : 0;
                    ColorAsset ca = k.getColor();
                    int colId = ca != null ? ca.index_id : 0;
                    long alId = k.hasAlliance() && k.getAlliance() != null ? k.getAlliance().id : 0;

                    hash = (hash ^ k.id) * 1099511628211L;
                    hash = (hash ^ zCount) * 1099511628211L;
                    hash = (hash ^ cCount) * 1099511628211L;
                    hash = (hash ^ colId) * 1099511628211L;
                    hash = (hash ^ alId) * 1099511628211L;
                }
            }

            if (World.world.cities != null && World.world.cities.list != null)
            {
                List<City> cities = World.world.cities.list;
                hash = (hash ^ cities.Count) * 1099511628211L;
                for (int i = 0; i < cities.Count; i++)
                {
                    City c = cities[i];
                    if (c == null || !c.isAlive()) continue;
                    int zc = c.zones != null ? c.zones.Count : 0;
                    hash = (hash ^ c.id) * 1099511628211L;
                    hash = (hash ^ zc) * 1099511628211L;
                }
            }

            return hash;
        }

        private void SetQuadActive(bool active)
        {
            if (_quadObj != null && _quadObj.activeSelf != active)
            {
                _quadObj.SetActive(active);
            }
        }

        private void HandleThemeOrSettingsChanged()
        {
            EnsureQuadAndMaterial();
            SyncStaticMaterialProperties();
        }

        private void HandleVisualSettingsChanged()
        {
            SyncStaticMaterialProperties();
        }

        private void ReleaseTextures()
        {
            if (_terrainDataTex != null) { Destroy(_terrainDataTex); _terrainDataTex = null; }
            if (_smoothColorTex != null) { Destroy(_smoothColorTex); _smoothColorTex = null; }
            if (_politicalTex != null) { Destroy(_politicalTex); _politicalTex = null; }
            if (_cityBorderTex != null) { Destroy(_cityBorderTex); _cityBorderTex = null; }
            if (_highlightTex != null) { Destroy(_highlightTex); _highlightTex = null; }
            _texWidth = 0;
            _texHeight = 0;
            _polWidth = 0;
            _polHeight = 0;
            _hlWidth = 0;
            _hlHeight = 0;
            _siegeMask.Clear();
            _hlTexWidth = 0;
            _hlTexHeight = 0;
            _lastBoundPaperWorldColorTex = null;
            _lastBoundPaperHighlightTex = null;
            _lastAppliedPaperLerp = -1.0f;
        }

        private void DestroyResources()
        {
            ReleaseTextures();
            if (_paperMat != null) { Destroy(_paperMat); _paperMat = null; }
            if (_quadObj != null) { Destroy(_quadObj); _quadObj = null; }
            _quadRenderer = null;
            _hasLoadedTheme = false;
        }
    }
}
