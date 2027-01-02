using System;
using System.Collections.Generic;
using UnityEngine;

namespace CK3TabletopMod
{
    /// <summary>
    /// Phase 7 Zero-Stutter Spatial-Chunked GPU-Instanced 3D Natural & Building Renderer:
    /// - Partitions the world into 64x64 Spatial Chunks (aligned 1:1 to 8x8 TileZone blocks) with pre-baked static
    ///   Matrix4x4[] & Vector4[] GPU-instancing buckets -> ZERO per-frame building iteration, ZERO per-frame TRS math!
    /// - Camera frustum culling (GeometryUtility.TestPlanesAABB) streams only visible chunks straight to Graphics.DrawMeshInstanced
    ///   (<0.25ms/frame, 0 GC even on 1216x960 mega-maps with 23,000+ flora & 3,600+ buildings!).
    /// - Lightweight O(1) Harmony lifecycle hooks mark only the single modified 64x64 chunk dirty (rebuilding max 1 chunk/frame
    ///   by scanning only its 8x8 TileZones), plus a gentle rolling background refresh for wheat ripening & berry regrowth.
    /// - Takes over Building_Wheat as lush 3D wheat tufts tinted by b.animData_index (sprout green -> golden harvest),
    ///   and brightens tree & grass palettes to harmonize with the upward-biased spherical-dome CK3Tree3DBuiltin shader.
    /// </summary>
    public class CK3Props3DRenderer : MonoBehaviour
    {
        public static CK3Props3DRenderer Instance { get; private set; }

        public const int TreeProtoCount = 7;
        public const int CliffProtoCount = 4;
        public const int BushProtoCount = 3;
        public const int BuildingProtoCount = 32;
        public const int WallProtoCount = 2;
        public const int WonderProtoCount = 8;

        // Tree prototype indices
        public const int ProtoLeafSingle = 0;
        public const int ProtoLeafCluster = 1;
        public const int ProtoPine = 2;
        public const int ProtoPalm = 3;
        public const int ProtoJungle = 4;
        public const int ProtoCypress = 5;
        public const int ProtoSakura = 6;

        // Bush / Herb / Wildflower prototype indices
        public const int ProtoBushShrub = 0;
        public const int ProtoBushFruit = 1;
        public const int ProtoBushGrass = 2;

        // Building prototype indices (0..13 baseline, 14..31 Tier 3 Plan C multi-civ + special structures)
        public const int BldgTgpCastle = 0;
        public const int BldgTgpCity = 1;
        public const int BldgTgpTemple = 2;
        public const int BldgTgpPagoda = 3;
        public const int BldgWestCastle = 4;
        public const int BldgWestCity = 5;
        public const int BldgWestTemple = 6;
        public const int BldgTribal = 7;
        public const int BldgHouseSmall = 8;
        public const int BldgHouseMedium = 9;
        public const int BldgWatchtower = 10;
        public const int BldgDock = 11;
        public const int BldgUtility = 12;
        public const int BldgBonfire = 13;
        public const int BldgJapanCastle = 14;
        public const int BldgJapanCity = 15;
        public const int BldgJapanTemple = 16;
        public const int BldgSEAsiaCastle = 17;
        public const int BldgSEAsiaTemple = 18;
        public const int BldgMENACastle = 19;
        public const int BldgMENACity = 20;
        public const int BldgMENATemple = 21;
        public const int BldgByzCastle = 22;
        public const int BldgByzCity = 23;
        public const int BldgByzTemple = 24;
        public const int BldgIndianCastle = 25;
        public const int BldgIndianTemple = 26;
        public const int BldgSteppeYurt = 27;
        public const int BldgScaffolding = 28;
        public const int BldgMine = 29;
        public const int BldgBridgeWest = 30;
        public const int BldgBridgeEast = 31;

        // Wall prototype indices
        public const int WallStone = 0;
        public const int WallWood = 1;

        // World Wonder prototype indices
        public const int WonderGreatWall = 0;
        public const int WonderChangan = 1;
        public const int WonderAngkorWat = 2;
        public const int WonderHagiaSophia = 3;
        public const int WonderColosseum = 4;
        public const int WonderPyramids = 5;
        public const int WonderNotreDame = 6;
        public const int WonderStonehenge = 7;

        public struct WorldWonderPlacement
        {
            public string Id;
            public string NameZh;
            public float WorldX;
            public float WorldY;
            public float YawDeg;
            public float Scale;
            public int ProtoIndex;
        }

        private const int ChunkSize = 64;
        private const int ZonesPerChunk = 8;
        private const int MaxBatchSize = 1023;
        private const int MaxVisibleTreesPerFrame = 8000;
        private const int MaxVisibleBushesPerFrame = 6000;
        private const int MaxVisibleCliffsPerFrame = 3000;
        private const int MaxVisibleBuildingsPerFrame = 5000;
        private const float VolcanoScanInterval = 0.50f;
        private const float RollingChunkRefreshInterval = 0.25f;

        // Target world-space heights/footprints (in WorldBox tiles)
        private const float BaseTreeWorldHeight = 3.5f;
        private const float BaseCliffBigMinFootprint = 3.8f;
        private const float BaseCliffBigMaxFootprint = 5.2f;
        private const float BaseCliffRockMinFootprint = 2.4f;
        private const float BaseCliffRockMaxFootprint = 3.5f;
        private const float BaseVolcanoConeHeight = 3.1f;

        private static readonly string[] TreeProtoIds = new string[]
        {
            "CK3Tree_Leaf_Single",
            "CK3Tree_Leaf_Cluster",
            "CK3Tree_Pine",
            "CK3Tree_Palm",
            "CK3Tree_Jungle",
            "CK3Tree_Cypress",
            "CK3Tree_Sakura"
        };

        private static readonly string[] CliffProtoIds = new string[]
        {
            "CK3Cliff_Big_01",
            "CK3Cliff_Big_02",
            "CK3Cliff_Rock_01",
            "CK3Cliff_Rock_02"
        };

        private static readonly string[] BushProtoIds = new string[]
        {
            "CK3Bush_Shrub",
            "CK3Bush_Fruit",
            "CK3Bush_Grass"
        };

        private static readonly string[] BuildingProtoIds = new string[]
        {
            "CK3Bldg_TGP_Castle",
            "CK3Bldg_TGP_City",
            "CK3Bldg_TGP_Temple",
            "CK3Bldg_TGP_Pagoda",
            "CK3Bldg_West_Castle",
            "CK3Bldg_West_City",
            "CK3Bldg_West_Temple",
            "CK3Bldg_Tribal",
            "CK3Custom_House_Small",
            "CK3Custom_House_Medium",
            "CK3Custom_Watchtower",
            "CK3Custom_Dock",
            "CK3Custom_Utility",
            "CK3Custom_Bonfire",
            "CK3Bldg_Japan_Castle",
            "CK3Bldg_Japan_City",
            "CK3Bldg_Japan_Temple",
            "CK3Bldg_SEAsia_Castle",
            "CK3Bldg_SEAsia_Temple",
            "CK3Bldg_MENA_Castle",
            "CK3Bldg_MENA_City",
            "CK3Bldg_MENA_Temple",
            "CK3Bldg_Byzantine_Castle",
            "CK3Bldg_Byzantine_City",
            "CK3Bldg_Byzantine_Temple",
            "CK3Bldg_Indian_Castle",
            "CK3Bldg_Indian_Temple",
            "CK3Bldg_Steppe_Yurt",
            "CK3Bldg_Scaffolding",
            "CK3Bldg_Mine",
            "CK3Bldg_Bridge_West",
            "CK3Bldg_Bridge_East"
        };

        private static readonly string[] WallProtoIds = new string[]
        {
            "CK3Wall_Stone",
            "CK3Wall_Wood"
        };

        private static readonly string[] WonderProtoIds = new string[]
        {
            "CK3Wonder_GreatWall",
            "CK3Wonder_Changan",
            "CK3Wonder_AngkorWat",
            "CK3Wonder_HagiaSophia",
            "CK3Wonder_Colosseum",
            "CK3Wonder_Pyramids",
            "CK3Wonder_NotreDame",
            "CK3Wonder_Stonehenge"
        };

        private class MeshPart
        {
            public Mesh Mesh;
            public Mesh Lod1Mesh;
            public int SubmeshIndex;
            public Material Material;
            public Matrix4x4 LocalMatrix;
            public bool HasLocalOffset;
        }

        private class MeshPrototype
        {
            public readonly List<MeshPart> Parts = new List<MeshPart>(2);
            public float NormalizedHeight = 1.0f;
            public float NormalizedWidth = 1.0f;
            public float AboveGroundMaxY = 1.0f;
            public bool Valid { get { return Parts.Count > 0; } }
        }

        private class ChunkBucket
        {
            public Matrix4x4[] Matrices;
            public Vector4[] Colors;
            public int Count;

            public void Clear()
            {
                Count = 0;
            }

            public void Add(Matrix4x4 m, Vector4 c)
            {
                if (Matrices == null)
                {
                    Matrices = new Matrix4x4[16];
                    Colors = new Vector4[16];
                }
                else if (Count >= Matrices.Length)
                {
                    int next = Matrices.Length * 2;
                    Array.Resize(ref Matrices, next);
                    Array.Resize(ref Colors, next);
                }
                Matrices[Count] = m;
                Colors[Count] = c;
                Count++;
            }
        }

        private class PropSpatialChunk
        {
            public int Cx;
            public int Cy;
            public Bounds WorldBounds;
            public bool ShadowDirty = true;
            public bool Dirty;
            public bool Queued;

            public readonly ChunkBucket[] TreeBuckets = new ChunkBucket[TreeProtoCount];
            public readonly ChunkBucket[] BushBuckets = new ChunkBucket[BushProtoCount];
            public readonly ChunkBucket WheatBucket = new ChunkBucket();
            public readonly ChunkBucket[] BldgBuckets = new ChunkBucket[BuildingProtoCount];
            public readonly ChunkBucket[] WallBuckets = new ChunkBucket[WallProtoCount];

            public PropSpatialChunk(int cx, int cy, int mapW, int mapH)
            {
                Cx = cx;
                Cy = cy;
                float x0 = cx * ChunkSize;
                float y0 = cy * ChunkSize;
                float x1 = Mathf.Min(x0 + ChunkSize, mapW);
                float y1 = Mathf.Min(y0 + ChunkSize, mapH);
                // Generous margin so tall trees/buildings/mountain slopes near chunk borders never pop!
                Vector3 center = new Vector3((x0 + x1) * 0.5f, (y0 + y1) * 0.5f, -8.0f);
                Vector3 size = new Vector3((x1 - x0) + 12.0f, (y1 - y0) + 12.0f, 38.0f);
                WorldBounds = new Bounds(center, size);

                for (int i = 0; i < TreeProtoCount; i++) TreeBuckets[i] = new ChunkBucket();
                for (int i = 0; i < BushProtoCount; i++) BushBuckets[i] = new ChunkBucket();
                for (int i = 0; i < BuildingProtoCount; i++) BldgBuckets[i] = new ChunkBucket();
                for (int i = 0; i < WallProtoCount; i++) WallBuckets[i] = new ChunkBucket();
            }

            public void ClearAllBuckets()
            {
                ShadowDirty = true;
                for (int i = 0; i < TreeProtoCount; i++) TreeBuckets[i].Clear();
                for (int i = 0; i < BushProtoCount; i++) BushBuckets[i].Clear();
                WheatBucket.Clear();
                for (int i = 0; i < BuildingProtoCount; i++) BldgBuckets[i].Clear();
                for (int i = 0; i < WallProtoCount; i++) WallBuckets[i].Clear();
            }
        }

        private struct TreeStyleSpec
        {
            public int ProtoIndex;
            public Color Tint;
            public float ScaleMul;

            public TreeStyleSpec(int proto, float r, float g, float b, float scaleMul = 1.0f)
            {
                ProtoIndex = proto;
                Tint = new Color(r, g, b, 1.0f);
                ScaleMul = scaleMul;
            }
        }

        private struct CachedCliffPlacement
        {
            public float WorldX;
            public float WorldY;
            public int ProtoIndex;
            public float YawDeg;
            public float ScaleXZ;
            public float ScaleY;
            public Vector4 InstanceColor; // RGB=rock tint, A=snowAmount [0..1]
        }

        private readonly MeshPrototype[] _treeProtos = new MeshPrototype[TreeProtoCount];
        private readonly MeshPrototype[] _cliffProtos = new MeshPrototype[CliffProtoCount];
        private readonly MeshPrototype[] _bushProtos = new MeshPrototype[BushProtoCount];
        private readonly MeshPrototype[] _buildingProtos = new MeshPrototype[BuildingProtoCount];
        private readonly MeshPrototype[] _wallProtos = new MeshPrototype[WallProtoCount];
        private readonly MeshPrototype[] _wonderProtos = new MeshPrototype[WonderProtoCount];
        private readonly List<WorldWonderPlacement> _activeWonders = new List<WorldWonderPlacement>(8);
        private bool _wondersLoadedForWorld;

        public List<WorldWonderPlacement> GetActiveWondersCopy()
        {
            return new List<WorldWonderPlacement>(_activeWonders);
        }
        private GameObject _volcanoPrefab;
        private float _volcanoConeHeight = 0.98f;

        private bool _assetsLoaded;
        private int _loadedTreeProtoCount;
        private int _loadedCliffProtoCount;
        private int _loadedBushProtoCount;
        private int _loadedBuildingProtoCount;
        private int _loadedWallProtoCount;
        private int _loadedWonderProtoCount;
        private float _currentFadeAlpha;
        private float _currentTreeFadeAlpha;
        private float _lastUniformTreeFade = -1.0f;
        private int _lastBuiltTerrainVersion = -1;
        private int _lastRenderedTreeCount;
        private int _lastRenderedBushCount;
        private int _lastRenderedCliffCount;
        private int _lastRenderedBuildingCount;
        private int _lastRenderedWallCount;
        private int _lastRenderedWonderCount;
        private int _lastPropCacheHits;
        private int _lastVisibleChunkCount;
        private int _currentLodTier;

        // Phase 7: 64x64 Spatial Chunk Grid & incremental dirty queue
        private PropSpatialChunk[] _chunks;
        private int _chunkCols;
        private int _chunkRows;
        private int _chunkMapW;
        private int _chunkMapH;
        private bool _fullSpatialRebuildPending = true;
        private readonly Queue<PropSpatialChunk> _dirtyChunkQueue = new Queue<PropSpatialChunk>(64);
        private readonly List<PropSpatialChunk> _visibleChunks = new List<PropSpatialChunk>(64);
        private readonly HashSet<long> _chunkSeenIds = new HashSet<long>();
        private readonly Plane[] _frustumPlanes = new Plane[6];
        private int _rollingSweepIndex;
        private float _rollingSweepTimer;

        // Bake parameter validation (rebuilds spatial chunks only when terrain/theme/scale actually change!)
        private int _bakedTerrainVersion = -1;
        private float _bakedTreeScale = -1.0f;
        private float _bakedBuildingScale = -1.0f;
        private float _bakedElevScale = -1.0f;
        private TabletopTheme _bakedTheme = TabletopTheme.EastAsianTGP;
        private bool _hasBakedOnce;

        // Dirty-tracked shared lighting uniforms (0 Material.SetFloat calls on static frames!)
        private float _lastUniformFade = -1.0f;
        private float _lastUniformBrightness = -1.0f;
        private float _lastUniformWarmth = -99.0f;

        // Cached cliff placements rebuilt only when TerrainVersion changes
        private readonly List<CachedCliffPlacement> _cachedCliffs = new List<CachedCliffPlacement>(2048);

        // Live 3D volcano instances keyed by Building.id
        private GameObject _volcanoRoot;
        private readonly Dictionary<long, GameObject> _volcanoInstances = new Dictionary<long, GameObject>();
        private readonly List<long> _volcanoCleanupIds = new List<long>();
        private readonly HashSet<long> _volcanoAliveScratch = new HashSet<long>();
        private readonly List<Material> _volcanoDynamicMats = new List<Material>();
        private float _volcanoScanTimer;

        // Reusable instancing batch upload buffers (zero per-frame GC!)
        private readonly List<Matrix4x4>[] _cliffMatrices = new List<Matrix4x4>[CliffProtoCount];
        private readonly List<Vector4>[] _cliffColors = new List<Vector4>[CliffProtoCount];
        private readonly Matrix4x4[] _uploadMatrices = new Matrix4x4[MaxBatchSize];
        private readonly Vector4[] _uploadColors = new Vector4[MaxBatchSize];
        private MaterialPropertyBlock _mpb;
        private readonly CK3HouseLighting _houseLighting = new CK3HouseLighting();
        private readonly List<PropSpatialChunk> _shadowChunks = new List<PropSpatialChunk>(16);

        // Local +Y up -> WorldBox -Z (towards camera), local +Z north -> WorldBox +Y
        private static readonly Quaternion UprightBaseRot = Quaternion.Euler(-90.0f, 0.0f, 0.0f);

        // Shader property IDs (synced with CK3Tree3DBuiltin, CK3Cliff3DBuiltin, CK3Building3DBuiltin, CK3VolcanoLava3D, CK3VolcanoPlume)
        private static readonly int PropInstanceColor = Shader.PropertyToID("_InstanceColor");
        private static readonly int PropFadeAlpha = Shader.PropertyToID("_FadeAlpha");
        private static readonly int PropGlobalOpacity = Shader.PropertyToID("_GlobalOpacity");
        private static readonly int PropBrightness = Shader.PropertyToID("_Brightness");
        private static readonly int PropWarmth = Shader.PropertyToID("_Warmth");

        private static readonly Dictionary<string, TreeStyleSpec> TreeSpeciesMap = BuildTreeSpeciesMap();
        private static readonly Dictionary<string, TreeStyleSpec> PlantSpeciesMap = BuildPlantSpeciesMap();

        // Wheat growth colors & heights by Building.animData_index (0=fresh green sprout -> 4=golden harvest wheat)
        private static readonly Color[] WheatStageColors = new Color[]
        {
            new Color(0.36f, 0.66f, 0.22f, 1.0f),
            new Color(0.54f, 0.72f, 0.24f, 1.0f),
            new Color(0.74f, 0.76f, 0.26f, 1.0f),
            new Color(0.88f, 0.78f, 0.28f, 1.0f),
            new Color(0.95f, 0.80f, 0.30f, 1.0f)
        };
        private static readonly float[] WheatStageHeights = new float[] { 0.78f, 0.90f, 1.02f, 1.10f, 1.18f };

        public bool IsReplacingNaturalAssets
        {
            get
            {
                if (!TabletopConfig.Enabled || !TabletopConfig.EnableCK3NaturalModels) return false;
                if (TabletopConfig.CloseUpStyle != CloseUpTerrainStyle.CK3Terrain3D) return false;
                if (!_assetsLoaded || (_loadedTreeProtoCount <= 0 && _loadedBushProtoCount <= 0 && _volcanoPrefab == null)) return false;
                float paperLerp = PaperMapRenderer.Instance != null ? PaperMapRenderer.Instance.CurrentPaperLerp : 0.0f;
                return paperLerp < 0.86f;
            }
        }

        public bool IsReplacingBuildings
        {
            get
            {
                if (!TabletopConfig.Enabled || !TabletopConfig.EnableCK3Buildings) return false;
                if (TabletopConfig.CloseUpStyle != CloseUpTerrainStyle.CK3Terrain3D) return false;
                if (!_assetsLoaded || _loadedBuildingProtoCount <= 0) return false;
                float paperLerp = PaperMapRenderer.Instance != null ? PaperMapRenderer.Instance.CurrentPaperLerp : 0.0f;
                return paperLerp < 0.86f;
            }
        }

        public float CurrentFadeAlpha { get { return _currentFadeAlpha; } }
        public int CurrentLodTier { get { return _currentLodTier; } }
        public int LastPropCacheHits { get { return _lastPropCacheHits; } }
        public int LastVisibleChunkCount { get { return _lastVisibleChunkCount; } }
        public int LastRenderedTreeCount { get { return _lastRenderedTreeCount; } }
        public int LastRenderedBushCount { get { return _lastRenderedBushCount; } }
        public int LastRenderedCliffCount { get { return _lastRenderedCliffCount; } }
        public int LastRenderedBuildingCount { get { return _lastRenderedBuildingCount; } }
        public int LastRenderedWallCount { get { return _lastRenderedWallCount; } }
        public int LastRenderedWonderCount { get { return _lastRenderedWonderCount; } }
        public int ActiveVolcanoCount { get { return _volcanoInstances.Count; } }
        public int ActiveWonderCount { get { return _activeWonders.Count; } }
        public int LoadedBushProtoCount { get { return _loadedBushProtoCount; } }
        public int LoadedBuildingProtoCount { get { return _loadedBuildingProtoCount; } }
        public int LoadedWallProtoCount { get { return _loadedWallProtoCount; } }
        public int LoadedWonderProtoCount { get { return _loadedWonderProtoCount; } }

        private void Awake()
        {
            Instance = this;
            _mpb = new MaterialPropertyBlock();

            for (int i = 0; i < TreeProtoCount; i++) _treeProtos[i] = new MeshPrototype();
            for (int i = 0; i < CliffProtoCount; i++)
            {
                _cliffProtos[i] = new MeshPrototype();
                _cliffMatrices[i] = new List<Matrix4x4>(256);
                _cliffColors[i] = new List<Vector4>(256);
            }
            for (int i = 0; i < BushProtoCount; i++) _bushProtos[i] = new MeshPrototype();
            for (int i = 0; i < BuildingProtoCount; i++) _buildingProtos[i] = new MeshPrototype();
            for (int i = 0; i < WallProtoCount; i++) _wallProtos[i] = new MeshPrototype();
            for (int i = 0; i < WonderProtoCount; i++) _wonderProtos[i] = new MeshPrototype();
        }

        private void OnEnable()
        {
            TabletopConfig.OnProps3DSettingsChanged += HandleSettingsChanged;
            TabletopConfig.OnVisualSettingsChanged += HandleSettingsChanged;
            TabletopConfig.OnEnabledChanged += HandleSettingsChanged;
            TabletopConfig.OnThemeChanged += HandleThemeChanged;
        }

        private void OnDisable()
        {
            _houseLighting.Release();
            _shadowChunks.Clear();
            TabletopConfig.OnProps3DSettingsChanged -= HandleSettingsChanged;
            TabletopConfig.OnVisualSettingsChanged -= HandleSettingsChanged;
            TabletopConfig.OnEnabledChanged -= HandleSettingsChanged;
            TabletopConfig.OnThemeChanged -= HandleThemeChanged;
        }

        private void OnDestroy()
        {
            ClearVolcanoes();
            if (_volcanoRoot != null) { Destroy(_volcanoRoot); _volcanoRoot = null; }
            DestroyPrototypeArray(_treeProtos);
            DestroyPrototypeArray(_cliffProtos);
            DestroyPrototypeArray(_bushProtos);
            DestroyPrototypeArray(_buildingProtos);
            DestroyPrototypeArray(_wallProtos);
            DestroyPrototypeArray(_wonderProtos);
            if (Instance == this) Instance = null;
        }

        private static void DestroyPrototypeArray(MeshPrototype[] arr)
        {
            if (arr == null) return;
            for (int i = 0; i < arr.Length; i++)
            {
                if (arr[i] == null) continue;
                for (int k = 0; k < arr[i].Parts.Count; k++)
                {
                    if (arr[i].Parts[k].Material != null) Destroy(arr[i].Parts[k].Material);
                }
                arr[i].Parts.Clear();
            }
        }

        public void OnWorldCleared()
        {
            _houseLighting.Release();
            _shadowChunks.Clear();
            _chunks = null;
            _chunkCols = 0;
            _chunkRows = 0;
            _chunkMapW = 0;
            _chunkMapH = 0;
            _dirtyChunkQueue.Clear();
            _visibleChunks.Clear();
            _fullSpatialRebuildPending = true;
            _hasBakedOnce = false;
            _cachedCliffs.Clear();
            _activeWonders.Clear();
            _wondersLoadedForWorld = false;
            _lastBuiltTerrainVersion = -1;
            ClearVolcanoes();
        }

        public void MarkAllChunksForRebuild()
        {
            _fullSpatialRebuildPending = true;
        }

        public void RebuildForWorld()
        {
            EnsureAssetsLoaded();
            _lastBuiltTerrainVersion = -1;
            _lastUniformFade = -1.0f;
            _fullSpatialRebuildPending = true;
            _hasBakedOnce = false;
            _wondersLoadedForWorld = false;
            LoadWondersFromMapStats();
            RebuildAllChunksFull();
            if (TabletopConfig.EnableCK3Cliffs)
            {
                RebuildCliffPlacements();
            }
            SyncVolcanoInstances();
        }

        // =====================================================================
        // O(1) Lifecycle Hooks for Incremental Dirty Spatial Chunk Updates
        // =====================================================================

        public void MarkChunkDirtyForBuilding(Building b)
        {
            if (b == null || SmoothLoader.isLoading() || _chunks == null || _chunkCols <= 0 || _chunkRows <= 0) return;
            int tx, ty;
            if (b.current_tile != null)
            {
                tx = b.current_tile.x;
                ty = b.current_tile.y;
            }
            else
            {
                tx = (int)b.cur_transform_position.x;
                ty = (int)b.cur_transform_position.y;
            }
            MarkChunkDirtyAt(tx, ty);
        }

        public void MarkChunkDirtyAt(int tileX, int tileY)
        {
            if (_chunks == null || _chunkCols <= 0 || _chunkRows <= 0) return;
            int cx = tileX >> 6;
            int cy = tileY >> 6;
            if (cx < 0) cx = 0; else if (cx >= _chunkCols) cx = _chunkCols - 1;
            if (cy < 0) cy = 0; else if (cy >= _chunkRows) cy = _chunkRows - 1;

            PropSpatialChunk chunk = _chunks[cy * _chunkCols + cx];
            if (chunk == null) return;
            chunk.Dirty = true;
            if (!chunk.Queued)
            {
                chunk.Queued = true;
                _dirtyChunkQueue.Enqueue(chunk);
            }
        }

        // =====================================================================
        // O(1) Visibility Filter for BuildingManager.fillVisibleObjects Postfix
        // =====================================================================

        // A single visibility pass sees the same kingdoms and building assets
        // hundreds of times. Never cache the state of an individual building
        // or carry a kingdom's culture or a model decision across passes.
        sealed class SpriteQueries
        {
            internal struct Row
            {
                internal BuildingAsset Asset;
                internal int Seen, Hidden;
            }
            internal readonly Row[] Rows = new Row[512];
            internal Kingdom Last;
            internal int LastStyle;
            internal readonly Dictionary<Kingdom,int> Styles = new Dictionary<Kingdom,int>();
            internal readonly Dictionary<BuildingAsset,bool>[] Models =
                new Dictionary<BuildingAsset,bool>[CK3InstitutionSystem.ArchStyleCount];
            internal void Clear()
            {
                // No cached answer may cross this pass. A realm may have
                // changed hands or a replacement model may have changed.
                Last = null;
                Array.Clear(Rows,0,Rows.Length);
                Styles.Clear();
                for (int i = 0; i < Models.Length; i++) Models[i]?.Clear();
            }
        }
        readonly SpriteQueries spriteQueries = new SpriteQueries();
        readonly ResidentSpriteBands bands = new ResidentSpriteBands();
        bool? nativeSprites;
        internal int BandCalls { get; private set; }
        internal long BandItems { get { return bands.Items; } }

        bool MayReadNatural()
        {
            if (!nativeSprites.HasValue)
                nativeSprites = ResidentGrid.Unmodified(typeof(NanoObject),"isAlive") &&
                    ResidentGrid.Unmodified(typeof(Building),"isRemoved") &&
                    ResidentGrid.Unmodified(typeof(Building),"isRuin");
            return nativeSprites.Value;
        }

        // Compact straight into WorldBox's own visible buffer in the same
        // zone, building and draw order as the two-pass path.
        internal int CollectSprites(List<TileZone> zones, Building[] output, bool natural, bool buildings)
        {
            var queries = buildings ? spriteQueries : null;
            int write = 0;
            try
            {
                // Filter only definitely replaced natural assets in parallel.
                // Re-evaluate every survivor on the calling thread, in native
                // order. Oversized bands fall back before any output is written.
                if (natural && zones.Count>=192 && ResidentWorld.Registered>=90000 &&
                    Config.time_scale_asset?.multiplier==5 && ResidentDispatch.WideGrid && MayReadNatural() &&
                    bands.TryRead(zones,_loadedTreeProtoCount>0,_bushProtos[ProtoBushGrass].Valid,_loadedBushProtoCount>0))
                {
                    BandCalls++;
                    for (int part=0; part<bands.Parts; part++)
                    {
                        int n=bands.Count(part);
                        for (int k=0; k<n; k++)
                        {
                            var item=bands.Get(zones,part,k);
                            if (!Replaced(item,true,buildings,queries)) output[write++]=item;
                        }
                    }
                    return write;
                }
                for (int i=0; i<zones.Count; i++)
                {
                    var visible = zones[i].buildings_render_list;
                    for (int j=0; j<visible.Count; j++)
                    {
                        var b = visible[j];
                        if (b == null) continue;
                        if (natural)
                        {
                            var asset = b.asset;
                            if (asset != null)
                            {
                                var kind = asset.building_type;
                                if (kind == BuildingType.Building_Tree)
                                {
                                    if (b.chopped || _loadedTreeProtoCount <= 0) output[write++] = b;
                                    continue;
                                }
                                if (kind == BuildingType.Building_Wheat || kind == BuildingType.Building_Fruits)
                                {
                                    bool loaded = kind == BuildingType.Building_Wheat ?
                                        _bushProtos[ProtoBushGrass].Valid : _loadedBushProtoCount > 0;
                                    if (!loaded || !b.isAlive() || b.isRemoved() || b.isRuin()) output[write++] = b;
                                    continue;
                                }
                            }
                        }
                        if (!Replaced(b,natural,buildings,queries)) output[write++] = b;
                    }
                }
                return write;
            }
            finally { queries?.Clear(); }
        }

        internal int FilterReplacedSprites(Building[] input, int count, bool natural, bool buildings)
        {
            var queries = ResidentWorld.Enabled && buildings && count > 16 ? spriteQueries : null;
            int write = 0;
            try
            {
                for (int i = 0; i < count; i++)
                {
                    var b = input[i];
                    if (b != null && !Replaced(b,natural,buildings,queries)) input[write++] = b;
                }
                return write;
            }
            finally { queries?.Clear(); }
        }

        public bool ShouldHide2DBuilding(Building b, bool replaceNatural, bool replaceBuildings)
        {
            return Replaced(b,replaceNatural,replaceBuildings,null);
        }

        bool Replaced(Building b, bool replaceNatural, bool replaceBuildings, SpriteQueries queries)
        {
            if (b == null || b.asset == null) return false;
            BuildingAsset asset = b.asset;
            // Both CollectSprites and FilterReplacedSprites pass here on the render thread.
            if (replaceBuildings && CK3Cavalry.IsStudAsset(asset))
                return CK3StudModels.DrawStable(b);

            if (replaceNatural)
            {
                BuildingType bt = asset.building_type;
                if (bt == BuildingType.Building_Tree)
                {
                    return !b.chopped && _loadedTreeProtoCount > 0;
                }
                if (bt == BuildingType.Building_Fruits)
                {
                    return _loadedBushProtoCount > 0 && b.isAlive() && !b.isRemoved() && !b.isRuin();
                }
                if (bt == BuildingType.Building_Wheat)
                {
                    return _bushProtos[ProtoBushGrass].Valid && b.isAlive() && !b.isRemoved() && !b.isRuin();
                }
                if (bt == BuildingType.Building_Plant)
                {
                    if (_loadedBushProtoCount <= 0 || !b.isAlive() || b.isRemoved() || b.isRuin()) return false;
                    string id = asset.id;
                    if (string.IsNullOrEmpty(id)) return false;
                    if (id == "crystal_plant" || id == "candy_plant" || id.StartsWith("mushroom", StringComparison.Ordinal))
                    {
                        return false;
                    }
                    return true;
                }
                if (asset.id == "volcano" && _volcanoPrefab != null)
                {
                    return true;
                }
            }

            if (replaceBuildings)
            {
                if (!b.isAlive() || b.isRemoved() || b.isRuin()) return false;
                if (b.isUnderConstruction())
                {
                    return _buildingProtos[BldgScaffolding].Valid &&
                           !string.IsNullOrEmpty(asset.type) &&
                           asset.type != "type_training_dummies";
                }
                bool isTgp = TabletopConfig.Theme == TabletopTheme.EastAsianTGP;
                City c = b.city;
                Kingdom k = (c != null && !c.isRekt()) ? c.kingdom : null;
                int arch;
                if (k == null) arch = isTgp ? CK3InstitutionSystem.ArchEastAsia : CK3InstitutionSystem.ArchWestern;
                else if (queries == null) arch = CK3InstitutionSystem.GetKingdomArchStyle(k);
                else if (ReferenceEquals(k,queries.Last)) arch = queries.LastStyle;
                else
                {
                    if (!queries.Styles.TryGetValue(k,out arch))
                    {
                        arch = CK3InstitutionSystem.GetKingdomArchStyle(k);
                        queries.Styles[k] = arch;
                    }
                    queries.Last = k;
                    queries.LastStyle = arch;
                }
                Dictionary<BuildingAsset,bool> known = null;
                int slot = -1;
                if (queries != null && (uint)arch < (uint)queries.Models.Length)
                {
                    // Most adjoining structures share a realm and one of a
                    // small set of models. Check identity too: a mod may use
                    // the same library index for more than one asset.
                    int index = asset.getIndexID();
                    if ((uint)index < (uint)queries.Rows.Length && arch < 32)
                    {
                        ref var row = ref queries.Rows[index];
                        if (ReferenceEquals(row.Asset,asset))
                        {
                            int bit = 1 << arch;
                            if ((row.Seen & bit) != 0) return (row.Hidden & bit) != 0;
                            slot = index;
                        }
                        else if (row.Asset == null)
                        {
                            row.Asset = asset;
                            slot = index;
                        }
                    }
                    if (slot < 0)
                    {
                        known = queries.Models[arch];
                        if (known == null) queries.Models[arch] = known = new Dictionary<BuildingAsset,bool>();
                        if (known.TryGetValue(asset,out bool found)) return found;
                    }
                }
                float dummySize;
                bool dummyDock, dummyCardinal, dummyNeutral;
                int proto = ClassifyBuildingProto(asset, arch, isTgp, out dummySize, out dummyDock, out dummyCardinal, out dummyNeutral);
                bool replaced = proto >= 0 && (_buildingProtos[proto].Valid || ResolveFallbackBuildingProto(proto, isTgp) >= 0);
                if (slot >= 0)
                {
                    ref var row = ref queries.Rows[slot];
                    row.Seen |= 1 << arch;
                    if (replaced) row.Hidden |= 1 << arch;
                }
                else if (known != null) known[asset] = replaced;
                return replaced;
            }

            return false;
        }

        // =====================================================================
        // Spatial Chunk Baking (Full One-Shot on Load; Single-Chunk O(64 zones) during Play)
        // =====================================================================

        private void EnsureChunkGrid(int mapW, int mapH)
        {
            int cols = Mathf.Max(1, (mapW + ChunkSize - 1) / ChunkSize);
            int rows = Mathf.Max(1, (mapH + ChunkSize - 1) / ChunkSize);
            if (_chunks != null && _chunkCols == cols && _chunkRows == rows && _chunkMapW == mapW && _chunkMapH == mapH)
            {
                return;
            }

            _chunkCols = cols;
            _chunkRows = rows;
            _chunkMapW = mapW;
            _chunkMapH = mapH;
            _chunks = new PropSpatialChunk[cols * rows];
            for (int cy = 0; cy < rows; cy++)
            {
                for (int cx = 0; cx < cols; cx++)
                {
                    _chunks[cy * cols + cx] = new PropSpatialChunk(cx, cy, mapW, mapH);
                }
            }
            _dirtyChunkQueue.Clear();
            _rollingSweepIndex = 0;
        }

        internal void AcceptTerrainChanges(int version)
        {
            // Changed chunks are already queued. Keep a pending full rebuild
            // for settings, world changes and any missed terrain generation.
            if (_hasBakedOnce && _bakedTerrainVersion == version - 1)
                _bakedTerrainVersion = version;
        }

        private bool NeedsFullSpatialRebuild()
        {
            if (_fullSpatialRebuildPending || !_hasBakedOnce || _chunks == null) return true;
            if (_chunkMapW != MapBox.width || _chunkMapH != MapBox.height) return true;

            PaperMapRenderer paper = PaperMapRenderer.Instance;
            int tVer = paper != null ? paper.TerrainVersion : -1;
            if (tVer != _bakedTerrainVersion) return true;
            if (!Mathf.Approximately(TabletopConfig.Tree3DScale, _bakedTreeScale)) return true;
            if (!Mathf.Approximately(TabletopConfig.Building3DScale, _bakedBuildingScale)) return true;
            if (!Mathf.Approximately(TabletopConfig.Terrain3DElevationScale, _bakedElevScale)) return true;
            if (TabletopConfig.Theme != _bakedTheme) return true;
            return false;
        }

        private void RecordBakeSignature()
        {
            PaperMapRenderer paper = PaperMapRenderer.Instance;
            _bakedTerrainVersion = paper != null ? paper.TerrainVersion : -1;
            _bakedTreeScale = TabletopConfig.Tree3DScale;
            _bakedBuildingScale = TabletopConfig.Building3DScale;
            _bakedElevScale = TabletopConfig.Terrain3DElevationScale;
            _bakedTheme = TabletopConfig.Theme;
            _hasBakedOnce = true;
            _fullSpatialRebuildPending = false;
        }

        private void RebuildAllChunksFull()
        {
            if (!_assetsLoaded || World.world == null || World.world.buildings == null || MapBox.width <= 0 || MapBox.height <= 0)
            {
                return;
            }

            EnsureChunkGrid(MapBox.width, MapBox.height);
            for (int i = 0; i < _chunks.Length; i++)
            {
                _chunks[i].ClearAllBuckets();
                _chunks[i].Dirty = false;
                _chunks[i].Queued = false;
            }
            _dirtyChunkQueue.Clear();

            BakeContext ctx = CreateBakeContext();
            List<Building> allBuildings = World.world.buildings.getSimpleList();
            if (allBuildings != null)
            {
                for (int i = 0; i < allBuildings.Count; i++)
                {
                    Building b = allBuildings[i];
                    if (b == null || b.asset == null || !b.isAlive() || b.isRemoved()) continue;

                    float wx = b.cur_transform_position.x;
                    float wy = b.cur_transform_position.y;
                    int cx = ((int)wx) >> 6;
                    int cy = ((int)wy) >> 6;
                    if (cx < 0) cx = 0; else if (cx >= _chunkCols) cx = _chunkCols - 1;
                    if (cy < 0) cy = 0; else if (cy >= _chunkRows) cy = _chunkRows - 1;

                    BakeBuildingIntoChunk(_chunks[cy * _chunkCols + cx], b, ref ctx);
                }
            }

            // Tier 3 Plan C: Bake 3D Walls & Road-over-Water Bridges per chunk
            if (_loadedWallProtoCount > 0 || _buildingProtos[BldgBridgeWest].Valid || _buildingProtos[BldgBridgeEast].Valid)
            {
                for (int i = 0; i < _chunks.Length; i++)
                {
                    BakeChunkSpecialTiles(_chunks[i], ref ctx);
                }
            }

            RecordBakeSignature();
        }

        private void RebuildSingleChunk(PropSpatialChunk chunk)
        {
            if (chunk == null || SmoothLoader.isLoading() || World.world == null || World.world.zone_calculator == null) return;
            ZoneCalculator zc = World.world.zone_calculator;
            if (zc.map == null || zc.zones == null || zc.zones.Count == 0) return;

            chunk.ClearAllBuckets();
            chunk.Dirty = false;
            chunk.Queued = false;

            int zx0 = chunk.Cx * ZonesPerChunk;
            int zy0 = chunk.Cy * ZonesPerChunk;
            int zx1 = Mathf.Min(zx0 + ZonesPerChunk, zc.zones_total_x);
            int zy1 = Mathf.Min(zy0 + ZonesPerChunk, zc.zones_total_y);

            _chunkSeenIds.Clear();
            BakeContext ctx = CreateBakeContext();

            for (int zy = zy0; zy < zy1; zy++)
            {
                for (int zx = zx0; zx < zx1; zx++)
                {
                    TileZone z = zc.getZone(zx, zy);
                    if (z == null || z.buildings_all == null || z.buildings_all.Count == 0) continue;

                    foreach (Building b in z.buildings_all)
                    {
                        if (b == null || b.asset == null || !b.isAlive() || b.isRemoved()) continue;

                        // Strictly assign each building to its own center chunk so multi-tile buildings never duplicate!
                        int bcx = ((int)b.cur_transform_position.x) >> 6;
                        int bcy = ((int)b.cur_transform_position.y) >> 6;
                        if (bcx < 0) bcx = 0; else if (bcx >= _chunkCols) bcx = _chunkCols - 1;
                        if (bcy < 0) bcy = 0; else if (bcy >= _chunkRows) bcy = _chunkRows - 1;
                        if (bcx != chunk.Cx || bcy != chunk.Cy) continue;

                        if (!_chunkSeenIds.Add(b.id)) continue;

                        BakeBuildingIntoChunk(chunk, b, ref ctx);
                    }
                }
            }

            if (_loadedWallProtoCount > 0 || _buildingProtos[BldgBridgeWest].Valid || _buildingProtos[BldgBridgeEast].Valid)
            {
                BakeChunkSpecialTiles(chunk, ref ctx);
            }
        }

        private void BakeChunkSpecialTiles(PropSpatialChunk chunk, ref BakeContext ctx)
        {
            if (chunk == null || World.world == null || World.world.tiles_list == null) return;
            int mapW = MapBox.width;
            int mapH = MapBox.height;
            WorldTile[] tiles = World.world.tiles_list;
            if (tiles.Length < mapW * mapH) return;

            bool hasWallProtos = _loadedWallProtoCount > 0;
            bool hasBridgeWest = _buildingProtos[BldgBridgeWest].Valid;
            bool hasBridgeEast = _buildingProtos[BldgBridgeEast].Valid;
            bool hasBridges = hasBridgeWest || hasBridgeEast;
            if (!hasWallProtos && !hasBridges) return;

            TopTileType roadTop = TopTileLibrary.road;
            int x0 = chunk.Cx * ChunkSize;
            int y0 = chunk.Cy * ChunkSize;
            int x1 = Mathf.Min(x0 + ChunkSize, mapW);
            int y1 = Mathf.Min(y0 + ChunkSize, mapH);
            float wallScale = Mathf.Lerp(1.0f, ctx.BuildingUserScale, 0.25f);

            for (int ty = y0; ty < y1; ty++)
            {
                int rowOff = ty * mapW;
                for (int tx = x0; tx < x1; tx++)
                {
                    WorldTile tile = tiles[rowOff + tx];
                    if (tile == null) continue;
                    TileTypeBase tt = tile.Type;
                    if (tt == null) continue;

                    // 1. 3D City Walls (tile.Type.wall)
                    if (hasWallProtos && tt.wall)
                    {
                        string wid = tt.id ?? string.Empty;
                        bool isWood = wid == "wall_wild" || wid == "wall_green";
                        int wp = isWood ? WallWood : WallStone;
                        if (!_wallProtos[wp].Valid) wp = isWood ? WallStone : WallWood;
                        if (_wallProtos[wp].Valid)
                        {
                            bool hasEW = (tx > 0 && IsWallTile(tiles[rowOff + tx - 1])) ||
                                         (tx + 1 < mapW && IsWallTile(tiles[rowOff + tx + 1]));
                            bool hasNS = (ty > 0 && IsWallTile(tiles[(ty - 1) * mapW + tx])) ||
                                         (ty + 1 < mapH && IsWallTile(tiles[(ty + 1) * mapW + tx]));
                            float yaw = (hasNS && !hasEW) ? 90.0f : 0.0f;

                            float wx = tx + 0.5f;
                            float wy = ty + 0.5f;
                            float gz = SampleFullCloseUpGroundZ(ref ctx, wx, wy) + 0.04f;
                            Matrix4x4 wm = Matrix4x4.TRS(
                                new Vector3(wx, wy, gz),
                                UprightBaseRot * Quaternion.Euler(0.0f, yaw, 0.0f),
                                new Vector3(wallScale, wallScale, wallScale));

                            Color wc = Color.white;
                            City c = tile.zone_city;
                            if (c != null && !c.isRekt() && c.kingdom != null && !c.kingdom.isRekt() && c.kingdom.getColor() != null)
                            {
                                wc = Color.Lerp(Color.white, c.kingdom.getColor().getColorMain(), 0.25f);
                            }
                            chunk.WallBuckets[wp].Add(wm, new Vector4(wc.r, wc.g, wc.b, 1.0f));
                        }
                        continue;
                    }

                    // 2. 3D Bridges (road over ocean/liquid tile)
                    if (hasBridges && roadTop != null && tile.top_type == roadTop &&
                        tile.main_type != null && (tile.main_type.ocean || tile.main_type.liquid))
                    {
                        bool hasEW = (tx > 0 && tiles[rowOff + tx - 1] != null && tiles[rowOff + tx - 1].top_type == roadTop) ||
                                     (tx + 1 < mapW && tiles[rowOff + tx + 1] != null && tiles[rowOff + tx + 1].top_type == roadTop);
                        bool hasNS = (ty > 0 && tiles[(ty - 1) * mapW + tx] != null && tiles[(ty - 1) * mapW + tx].top_type == roadTop) ||
                                     (ty + 1 < mapH && tiles[(ty + 1) * mapW + tx] != null && tiles[(ty + 1) * mapW + tx].top_type == roadTop);
                        // Span is along local +X (world +X after Euler(-90,0,0)), so E/W = 0 deg, N/S = 90 deg
                        float yaw = (hasNS && !hasEW) ? 90.0f : 0.0f;

                        bool useEast = ctx.IsTgp;
                        City c = tile.zone_city;
                        if (c != null && !c.isRekt() && c.kingdom != null && !c.kingdom.isRekt())
                        {
                            int arch = CK3InstitutionSystem.GetKingdomArchStyle(c.kingdom);
                            useEast = (arch == CK3InstitutionSystem.ArchEastAsia ||
                                       arch == CK3InstitutionSystem.ArchJapanese ||
                                       arch == CK3InstitutionSystem.ArchSEAsia);
                        }
                        int bp = useEast ? BldgBridgeEast : BldgBridgeWest;
                        if (!_buildingProtos[bp].Valid) bp = useEast ? BldgBridgeWest : BldgBridgeEast;
                        if (_buildingProtos[bp].Valid)
                        {
                            float wx = tx + 0.5f;
                            float wy = ty + 0.5f;
                            float gz = TabletopStageManager.MapPlaneZ - 0.04f;
                            Matrix4x4 bm = Matrix4x4.TRS(
                                new Vector3(wx, wy, gz),
                                UprightBaseRot * Quaternion.Euler(0.0f, yaw, 0.0f),
                                new Vector3(1.0f, 1.0f, 1.0f));
                            chunk.BldgBuckets[bp].Add(bm, new Vector4(1f, 1f, 1f, 1f));
                        }
                    }
                }
            }
        }

        private static bool IsWallTile(WorldTile t)
        {
            return t != null && t.Type != null && t.Type.wall;
        }

        private struct BakeContext
        {
            public CK3Terrain3DRenderer Terrain3D;
            public PaperMapRenderer Paper;
            public float TreeUserScale;
            public float BushUserScale;
            public float BuildingUserScale;
            public bool IsTgp;
            public float[] UnitLandUp;
            public int LutW;
            public int LutH;
            public float FullHeightMul; // Height multiplier at full 3D close-up (flatFactor = 1.0)
        }

        private BakeContext CreateBakeContext()
        {
            BakeContext ctx;
            ctx.Terrain3D = CK3Terrain3DRenderer.Instance;
            ctx.Paper = PaperMapRenderer.Instance;
            ctx.TreeUserScale = TabletopConfig.Tree3DScale;
            ctx.BushUserScale = Mathf.Lerp(1.0f, TabletopConfig.Tree3DScale, 0.55f);
            ctx.BuildingUserScale = TabletopConfig.Building3DScale;
            ctx.IsTgp = TabletopConfig.Theme == TabletopTheme.EastAsianTGP;
            ctx.UnitLandUp = CK3Terrain3DRenderer.FastUnitLandUp;
            ctx.LutW = CK3Terrain3DRenderer.FastLutW;
            ctx.LutH = CK3Terrain3DRenderer.FastLutH;
            ctx.FullHeightMul = TabletopConfig.Terrain3DElevationScale;
            return ctx;
        }

        private static float SampleFullCloseUpGroundZ(ref BakeContext ctx, float wx, float wy)
        {
            if (ctx.UnitLandUp != null && ctx.LutW > 0 && ctx.LutH > 0)
            {
                int x = (int)wx;
                if (x < 0) x = 0; else if (x >= ctx.LutW) x = ctx.LutW - 1;
                int y = (int)wy;
                if (y < 0) y = 0; else if (y >= ctx.LutH) y = ctx.LutH - 1;
                float up = ctx.UnitLandUp[y * ctx.LutW + x];
                return up > 0.0f ? (TabletopStageManager.MapPlaneZ - up * ctx.FullHeightMul) : TabletopStageManager.MapPlaneZ;
            }
            return ctx.Terrain3D != null ? ctx.Terrain3D.SampleEntityZ(wx, wy) : TabletopStageManager.MapPlaneZ;
        }

        private void BakeBuildingIntoChunk(PropSpatialChunk chunk, Building b, ref BakeContext ctx)
        {
            BuildingAsset asset = b.asset;
            BuildingType bt = asset.building_type;

            // 1. Trees
            if (bt == BuildingType.Building_Tree)
            {
                if (b.chopped || _loadedTreeProtoCount <= 0) return;

                TreeStyleSpec spec;
                if (!TreeSpeciesMap.TryGetValue(asset.id, out spec))
                {
                    spec = new TreeStyleSpec(ProtoLeafSingle, 0.35f, 0.60f, 0.23f, 1.0f);
                }

                int proto = spec.ProtoIndex;
                if (proto == ProtoLeafSingle && ((b.id * 2654435761L) & 3) == 0 && _treeProtos[ProtoLeafCluster].Valid)
                {
                    proto = ProtoLeafCluster;
                }
                if (!_treeProtos[proto].Valid)
                {
                    proto = FindFirstValidProto(_treeProtos);
                    if (proto < 0) return;
                }

                float baseScaleY = asset.scale_base.y > 0.01f ? asset.scale_base.y : 0.25f;
                float growth = Mathf.Clamp(b.current_scale.y / baseScaleY, 0.35f, 1.35f);

                uint h = HashId(b.id);
                float yawDeg = (h & 1023u) * (360.0f / 1024.0f);
                float scaleJitter = 0.84f + (((h >> 10) & 255u) / 255.0f) * 0.34f;
                float tintJitter = 0.91f + (((h >> 18) & 255u) / 255.0f) * 0.18f;

                float wx = b.cur_transform_position.x;
                float wy = b.cur_transform_position.y;
                float groundZ = SampleFullCloseUpGroundZ(ref ctx, wx, wy);

                Vector3 pos = new Vector3(wx, wy, groundZ + 0.18f);
                Quaternion rot = UprightBaseRot * Quaternion.Euler(0.0f, yawDeg, 0.0f);
                float unitScale = BaseTreeWorldHeight * spec.ScaleMul * growth * scaleJitter * ctx.TreeUserScale;
                Matrix4x4 m = Matrix4x4.TRS(pos, rot, new Vector3(unitScale, unitScale, unitScale));
                Vector4 col = new Vector4(spec.Tint.r * tintJitter, spec.Tint.g * tintJitter, spec.Tint.b * tintJitter, 1.0f);

                chunk.TreeBuckets[proto].Add(m, col);
                return;
            }

            // 2. 3D Wheat Crops (reuses CK3Bush_Grass mesh -> 0 new DrawCalls!)
            if (bt == BuildingType.Building_Wheat)
            {
                if (b.isRuin() || !_bushProtos[ProtoBushGrass].Valid) return;

                int stage = b.animData_index;
                if (stage < 0) stage = 0;
                else if (stage >= WheatStageColors.Length) stage = WheatStageColors.Length - 1;

                Color wheatTint = WheatStageColors[stage];
                float targetH = WheatStageHeights[stage];

                uint h = HashId(b.id);
                float yawDeg = (h & 1023u) * (360.0f / 1024.0f);
                float scaleJitter = 0.88f + (((h >> 10) & 255u) / 255.0f) * 0.24f;
                float tintJitter = 0.92f + (((h >> 18) & 255u) / 255.0f) * 0.16f;

                float wx = b.cur_transform_position.x;
                float wy = b.cur_transform_position.y;
                float groundZ = SampleFullCloseUpGroundZ(ref ctx, wx, wy);

                float refH = Mathf.Max(0.35f, _bushProtos[ProtoBushGrass].AboveGroundMaxY);
                float unitScale = (targetH / refH) * scaleJitter * ctx.BushUserScale;
                Vector3 pos = new Vector3(wx, wy, groundZ + 0.06f);
                Quaternion rot = UprightBaseRot * Quaternion.Euler(0.0f, yawDeg, 0.0f);
                Matrix4x4 m = Matrix4x4.TRS(pos, rot, new Vector3(unitScale * 1.15f, unitScale, unitScale * 1.15f));
                Vector4 col = new Vector4(wheatTint.r * tintJitter, wheatTint.g * tintJitter, wheatTint.b * tintJitter, 1.0f);

                chunk.WheatBucket.Add(m, col);
                return;
            }

            // 3. Fruit Bushes & Natural Flora/Plants
            if (bt == BuildingType.Building_Fruits || bt == BuildingType.Building_Plant)
            {
                if (b.isRuin() || _loadedBushProtoCount <= 0) return;

                int proto = -1;
                Color tint;
                float targetH;

                if (bt == BuildingType.Building_Fruits)
                {
                    bool hasBerries = b.hasResourcesToCollect();
                    proto = hasBerries ? ProtoBushFruit : ProtoBushShrub;
                    tint = hasBerries ? new Color(0.38f, 0.62f, 0.24f, 1.0f) : new Color(0.34f, 0.56f, 0.22f, 1.0f);
                    targetH = hasBerries ? 1.35f : 1.18f;
                }
                else
                {
                    string id = asset.id;
                    if (string.IsNullOrEmpty(id)) return;
                    if (id == "crystal_plant" || id == "candy_plant" || id.StartsWith("mushroom", StringComparison.Ordinal))
                    {
                        return;
                    }

                    TreeStyleSpec spec;
                    if (PlantSpeciesMap.TryGetValue(id, out spec))
                    {
                        proto = spec.ProtoIndex;
                        tint = spec.Tint;
                        targetH = spec.ScaleMul;
                    }
                    else
                    {
                        bool isFlower = asset.type == "type_flower" || id.IndexOf("flower", StringComparison.OrdinalIgnoreCase) >= 0;
                        proto = isFlower ? ProtoBushShrub : ProtoBushGrass;
                        tint = isFlower ? new Color(0.76f, 0.62f, 0.38f, 1.0f) : new Color(0.42f, 0.68f, 0.26f, 1.0f);
                        targetH = isFlower ? 1.02f : 0.96f;
                    }
                }

                if (proto < 0 || proto >= BushProtoCount || !_bushProtos[proto].Valid)
                {
                    if (_bushProtos[ProtoBushShrub].Valid) proto = ProtoBushShrub;
                    else if (_bushProtos[ProtoBushGrass].Valid) proto = ProtoBushGrass;
                    else return;
                }

                uint h = HashId(b.id);
                float yawDeg = (h & 1023u) * (360.0f / 1024.0f);
                float scaleJitter = 0.85f + (((h >> 10) & 255u) / 255.0f) * 0.30f;
                float tintJitter = 0.91f + (((h >> 18) & 255u) / 255.0f) * 0.18f;

                float wx = b.cur_transform_position.x;
                float wy = b.cur_transform_position.y;
                float groundZ = SampleFullCloseUpGroundZ(ref ctx, wx, wy);

                float refH = Mathf.Max(0.35f, _bushProtos[proto].AboveGroundMaxY);
                float unitScale = (targetH / refH) * scaleJitter * ctx.BushUserScale;
                Vector3 pos = new Vector3(wx, wy, groundZ + 0.08f);
                Quaternion rot = UprightBaseRot * Quaternion.Euler(0.0f, yawDeg, 0.0f);
                Matrix4x4 m = Matrix4x4.TRS(pos, rot, new Vector3(unitScale, unitScale, unitScale));
                Vector4 col = new Vector4(tint.r * tintJitter, tint.g * tintJitter, tint.b * tintJitter, 1.0f);

                chunk.BushBuckets[proto].Add(m, col);
                return;
            }

            // 4. Civilization Buildings (Plan C: 8-Culture Multi-Civ Routing + Scaffolding + Mine)
            if (_loadedBuildingProtoCount <= 0 || b.isRuin()) return;

            float targetSize;
            bool isDock;
            bool alignCardinal;
            bool useNeutralTint;
            int bProto;

            City bCity = b.city;
            Kingdom bKingdom = (bCity != null && !bCity.isRekt()) ? bCity.kingdom : null;

            if (b.isUnderConstruction())
            {
                if (!_buildingProtos[BldgScaffolding].Valid || string.IsNullOrEmpty(asset.type) || asset.type == "type_training_dummies")
                {
                    return;
                }
                bProto = BldgScaffolding;
                targetSize = 2.8f;
                isDock = false;
                alignCardinal = true;
                useNeutralTint = true;
            }
            else
            {
                int arch = bKingdom != null
                    ? CK3InstitutionSystem.GetKingdomArchStyle(bKingdom)
                    : (ctx.IsTgp ? CK3InstitutionSystem.ArchEastAsia : CK3InstitutionSystem.ArchWestern);
                bProto = ClassifyBuildingProto(asset, arch, ctx.IsTgp, out targetSize, out isDock, out alignCardinal, out useNeutralTint);
                if (bProto < 0) return;

                if (!_buildingProtos[bProto].Valid)
                {
                    bProto = ResolveFallbackBuildingProto(bProto, ctx.IsTgp);
                    if (bProto < 0) return;
                }
            }

            Color bTint = Color.white;
            if (!useNeutralTint && bKingdom != null && !bKingdom.isRekt() && bKingdom.isCiv() && bKingdom.getColor() != null)
            {
                bTint = bKingdom.getColor().getColorMain();
            }

            uint bh = HashId(b.id);
            float bWx = b.cur_transform_position.x;
            float bWy = b.cur_transform_position.y;
            float bYaw;
            if (isDock && ctx.Paper != null)
            {
                bYaw = ComputeDockWaterFacingYaw(ctx.Paper, Mathf.RoundToInt(bWx), Mathf.RoundToInt(bWy), bh);
            }
            else if (alignCardinal)
            {
                float cardinal = (bh & 3u) * 90.0f;
                float jitter = ((((bh >> 4) & 63u) / 63.0f) - 0.5f) * 12.0f;
                bYaw = cardinal + jitter;
            }
            else
            {
                bYaw = (bh & 1023u) * (360.0f / 1024.0f);
            }

            float bScaleJitter = 0.92f + (((bh >> 10) & 127u) / 127.0f) * 0.16f;
            float bGroundZ = isDock
                ? TabletopStageManager.MapPlaneZ
                : (SampleFullCloseUpGroundZ(ref ctx, bWx, bWy) + 0.06f);
            float footprint = Mathf.Max(0.5f, _buildingProtos[bProto].NormalizedWidth);
            float bUnitScale = (targetSize / footprint) * bScaleJitter * ctx.BuildingUserScale;

            Vector3 bPos = new Vector3(bWx, bWy, bGroundZ);
            Quaternion bRot = UprightBaseRot * Quaternion.Euler(0.0f, bYaw, 0.0f);
            Matrix4x4 bMat = Matrix4x4.TRS(bPos, bRot, new Vector3(bUnitScale, bUnitScale, bUnitScale));
            Vector4 bCol = new Vector4(bTint.r, bTint.g, bTint.b, 1.0f);

            chunk.BldgBuckets[bProto].Add(bMat, bCol);
        }

        private static int ClassifyBuildingProto(
            BuildingAsset asset, int arch, bool isTgp,
            out float targetSize, out bool isDock, out bool alignCardinal, out bool useNeutralTint)
        {
            targetSize = 3.6f;
            isDock = false;
            alignCardinal = true;
            useNeutralTint = false;

            string bType = asset.type;
            if (string.IsNullOrEmpty(bType) && !asset.docks) return -1;
            if (bType == "type_training_dummies") return -1;

            if (bType == "type_bonfire")
            {
                targetSize = 2.65f;
                alignCardinal = false;
                useNeutralTint = true;
                return BldgBonfire;
            }
            if (asset.docks || bType == "type_docks")
            {
                targetSize = 4.6f;
                isDock = true;
                alignCardinal = false;
                return BldgDock;
            }
            if (bType == "type_mine")
            {
                targetSize = 3.2f;
                useNeutralTint = true;
                return BldgMine;
            }
            if (bType == "type_hall")
            {
                if (asset.upgrade_level <= 0)
                {
                    targetSize = arch == CK3InstitutionSystem.ArchSteppe ? 4.3f : 4.6f;
                    return arch == CK3InstitutionSystem.ArchSteppe ? BldgSteppeYurt : BldgTribal;
                }
                targetSize = asset.upgrade_level >= 2 ? 6.5f : 5.4f;
                switch (arch)
                {
                    case CK3InstitutionSystem.ArchEastAsia: return BldgTgpCastle;
                    case CK3InstitutionSystem.ArchJapanese: return BldgJapanCastle;
                    case CK3InstitutionSystem.ArchSEAsia: return BldgSEAsiaCastle;
                    case CK3InstitutionSystem.ArchWestern: return BldgWestCastle;
                    case CK3InstitutionSystem.ArchByzantine: return BldgByzCastle;
                    case CK3InstitutionSystem.ArchMENA: return BldgMENACastle;
                    case CK3InstitutionSystem.ArchIndian: return BldgIndianCastle;
                    case CK3InstitutionSystem.ArchSteppe:
                        targetSize = asset.upgrade_level >= 2 ? 5.2f : 4.6f;
                        return BldgSteppeYurt;
                    default: return isTgp ? BldgTgpCastle : BldgWestCastle;
                }
            }
            if (bType == "type_house")
            {
                int lv = asset.upgrade_level;
                if (arch == CK3InstitutionSystem.ArchSteppe)
                {
                    targetSize = lv <= 1 ? 2.6f : (lv <= 3 ? 3.4f : 4.3f);
                    return BldgSteppeYurt;
                }
                if (lv <= 1)
                {
                    targetSize = lv <= 0 ? 2.45f : 2.85f;
                    return BldgHouseSmall;
                }
                if (lv <= 3)
                {
                    targetSize = lv == 2 ? 3.35f : 3.85f;
                    return BldgHouseMedium;
                }
                targetSize = lv >= 5 ? 5.6f : 4.8f;
                switch (arch)
                {
                    case CK3InstitutionSystem.ArchEastAsia: return BldgTgpCity;
                    case CK3InstitutionSystem.ArchJapanese: return BldgJapanCity;
                    case CK3InstitutionSystem.ArchSEAsia: return BldgTgpCity;
                    case CK3InstitutionSystem.ArchWestern: return BldgWestCity;
                    case CK3InstitutionSystem.ArchByzantine: return BldgByzCity;
                    case CK3InstitutionSystem.ArchMENA: return BldgMENACity;
                    case CK3InstitutionSystem.ArchIndian: return BldgMENACity;
                    default: return isTgp ? BldgTgpCity : BldgWestCity;
                }
            }
            if (bType == "type_temple")
            {
                targetSize = 5.0f;
                switch (arch)
                {
                    case CK3InstitutionSystem.ArchEastAsia: return BldgTgpTemple;
                    case CK3InstitutionSystem.ArchJapanese: return BldgJapanTemple;
                    case CK3InstitutionSystem.ArchSEAsia: return BldgSEAsiaTemple;
                    case CK3InstitutionSystem.ArchWestern: return BldgWestTemple;
                    case CK3InstitutionSystem.ArchByzantine: return BldgByzTemple;
                    case CK3InstitutionSystem.ArchMENA: return BldgMENATemple;
                    case CK3InstitutionSystem.ArchIndian: return BldgIndianTemple;
                    case CK3InstitutionSystem.ArchSteppe:
                        targetSize = 4.4f;
                        return BldgSteppeYurt;
                    default: return isTgp ? BldgTgpTemple : BldgWestTemple;
                }
            }
            if (bType == "type_statue")
            {
                bool east = arch == CK3InstitutionSystem.ArchEastAsia || arch == CK3InstitutionSystem.ArchJapanese || arch == CK3InstitutionSystem.ArchSEAsia;
                targetSize = east ? 4.4f : 3.4f;
                return east ? BldgTgpPagoda : BldgUtility;
            }
            if (bType == "type_library")
            {
                targetSize = 3.9f;
                switch (arch)
                {
                    case CK3InstitutionSystem.ArchEastAsia:
                    case CK3InstitutionSystem.ArchJapanese:
                    case CK3InstitutionSystem.ArchSEAsia: return BldgTgpPagoda;
                    case CK3InstitutionSystem.ArchByzantine: return BldgByzTemple;
                    case CK3InstitutionSystem.ArchMENA: return BldgMENATemple;
                    case CK3InstitutionSystem.ArchIndian: return BldgIndianTemple;
                    default: return BldgWestTemple;
                }
            }
            if (bType == "type_market")
            {
                targetSize = 4.2f;
                return BldgHouseMedium;
            }
            if (bType == "type_watch_tower")
            {
                targetSize = 3.1f;
                return BldgWatchtower;
            }
            if (bType == "type_barracks")
            {
                targetSize = 3.7f;
                return BldgWatchtower;
            }
            if (bType == "type_windmill" || bType == "type_well" || bType == "type_stockpile")
            {
                targetSize = bType == "type_well" ? 2.4f : 3.4f;
                return BldgUtility;
            }
            return -1;
        }

        private int ResolveFallbackBuildingProto(int desired, bool isTgp)
        {
            switch (desired)
            {
                case BldgJapanCastle:
                case BldgSEAsiaCastle:
                    if (_buildingProtos[BldgTgpCastle].Valid) return BldgTgpCastle;
                    if (_buildingProtos[BldgWestCastle].Valid) return BldgWestCastle;
                    break;
                case BldgMENACastle:
                case BldgByzCastle:
                case BldgIndianCastle:
                    if (_buildingProtos[BldgWestCastle].Valid) return BldgWestCastle;
                    if (_buildingProtos[BldgTgpCastle].Valid) return BldgTgpCastle;
                    break;
                case BldgJapanCity:
                    if (_buildingProtos[BldgTgpCity].Valid) return BldgTgpCity;
                    if (_buildingProtos[BldgWestCity].Valid) return BldgWestCity;
                    break;
                case BldgMENACity:
                case BldgByzCity:
                    if (_buildingProtos[BldgWestCity].Valid) return BldgWestCity;
                    if (_buildingProtos[BldgTgpCity].Valid) return BldgTgpCity;
                    break;
                case BldgJapanTemple:
                case BldgSEAsiaTemple:
                    if (_buildingProtos[BldgTgpTemple].Valid) return BldgTgpTemple;
                    if (_buildingProtos[BldgWestTemple].Valid) return BldgWestTemple;
                    break;
                case BldgMENATemple:
                case BldgByzTemple:
                case BldgIndianTemple:
                    if (_buildingProtos[BldgWestTemple].Valid) return BldgWestTemple;
                    if (_buildingProtos[BldgTgpTemple].Valid) return BldgTgpTemple;
                    break;
                case BldgSteppeYurt:
                    if (_buildingProtos[BldgTribal].Valid) return BldgTribal;
                    if (_buildingProtos[BldgHouseSmall].Valid) return BldgHouseSmall;
                    break;
                case BldgMine:
                    if (_buildingProtos[BldgUtility].Valid) return BldgUtility;
                    break;
                case BldgTgpCastle:
                    if (_buildingProtos[BldgWestCastle].Valid) return BldgWestCastle;
                    break;
                case BldgWestCastle:
                    if (_buildingProtos[BldgTgpCastle].Valid) return BldgTgpCastle;
                    break;
                case BldgTgpCity:
                    if (_buildingProtos[BldgWestCity].Valid) return BldgWestCity;
                    break;
                case BldgWestCity:
                    if (_buildingProtos[BldgTgpCity].Valid) return BldgTgpCity;
                    break;
                case BldgTgpTemple:
                    if (_buildingProtos[BldgWestTemple].Valid) return BldgWestTemple;
                    break;
                case BldgWestTemple:
                    if (_buildingProtos[BldgTgpTemple].Valid) return BldgTgpTemple;
                    break;
                case BldgTgpPagoda:
                    if (_buildingProtos[BldgTgpTemple].Valid) return BldgTgpTemple;
                    break;
                case BldgTribal:
                    int castle = isTgp ? BldgTgpCastle : BldgWestCastle;
                    if (_buildingProtos[castle].Valid) return castle;
                    if (_buildingProtos[BldgHouseMedium].Valid) return BldgHouseMedium;
                    break;
            }
            return -1;
        }

        // =====================================================================
        // Per-Frame Frustum-Culled Direct Instanced Rendering (<0.25ms/frame, 0 GC!)
        // =====================================================================

        private void LateUpdate()
        {
            // Early returns (loading, changing camera, F7, paper) must not
            // leave the previous world's projection on a receiver.
            _houseLighting.Hide();
            LastRiderCutaways=RiderBoxHits=0;
            _riderSight=default(SaddleSight);
            _lastRenderedTreeCount = 0;
            _lastRenderedBushCount = 0;
            _lastRenderedCliffCount = 0;
            _lastRenderedBuildingCount = 0;
            _lastRenderedWallCount = 0;
            _lastRenderedWonderCount = 0;
            _lastPropCacheHits = 0;
            _lastVisibleChunkCount = 0;

            if (CK3NativeEngine.IsActive || SmoothLoader.isLoading() || World.world == null || MapBox.width <= 0 || MapBox.height <= 0)
            {
                _currentLodTier = 2;
                SetVolcanoRootActive(false);
                return;
            }

            TabletopCameraController camCtrl = TabletopCameraController.Instance;
            if (camCtrl == null || !camCtrl.IsPerspectiveActive || camCtrl.IsYieldingToExternalCamera)
            {
                _currentLodTier = 2;
                SetVolcanoRootActive(false);
                return;
            }

            bool anyEnabled = TabletopConfig.Enabled &&
                TabletopConfig.CloseUpStyle == CloseUpTerrainStyle.CK3Terrain3D &&
                (TabletopConfig.EnableCK3NaturalModels || TabletopConfig.EnableCK3Buildings);
            if (!anyEnabled)
            {
                _currentLodTier = 2;
                SetVolcanoRootActive(false);
                return;
            }

            EnsureAssetsLoaded();
            if (!_assetsLoaded)
            {
                _currentLodTier = 2;
                SetVolcanoRootActive(false);
                return;
            }

            // Phase 6/7 CK3 3-Tier Zoom LOD with hysteresis
            float paperLerp = PaperMapRenderer.Instance != null ? PaperMapRenderer.Instance.CurrentPaperLerp : 0.0f;
            float orthoSize = camCtrl.CurrentOrthoSize;
            if (paperLerp >= 0.84f)
            {
                _currentLodTier = 2;
            }
            else if (_currentLodTier == 0)
            {
                if (orthoSize >= 44.0f) _currentLodTier = 1;
            }
            else
            {
                _currentLodTier = orthoSize < 40.0f ? 0 : 1;
            }

            // Smooth Bayer dither fade delayed to paperLerp [0.48..0.84]
            float tFade = Mathf.InverseLerp(0.48f, 0.84f, paperLerp);
            _currentFadeAlpha = 1.0f - (tFade * tFade * (3.0f - 2.0f * tFade));

            // Hide 3D trees & bushes cleanly whenever countries are politically colored (Stage 2 Political 3D & Paper Map)!
            CK3Terrain3DRenderer t3dPre = CK3Terrain3DRenderer.Instance;
            float zoomStageT = t3dPre != null ? t3dPre.CurrentZoomStageT : 0.0f;
            MetaTypeAsset activePolAsset;
            bool wbPoliticalActive = TabletopConfig.PaperPoliticalStrength > 0.05f &&
                (CK3InstitutionSystem.ActiveCustomMode != CustomMapMode.None ||
                 MapModeBridge.GetEffectivePoliticalMode(out activePolAsset) != MetaType.None);
            float treePoliticalFade = wbPoliticalActive
                ? (1.0f - Mathf.SmoothStep(0.0f, 1.0f, Mathf.InverseLerp(0.16f, 0.30f, zoomStageT)))
                : 1.0f;
            _currentTreeFadeAlpha = _currentFadeAlpha * treePoliticalFade;

            if (_currentLodTier >= 2 || _currentFadeAlpha <= 0.015f)
            {
                SetVolcanoRootActive(false);
                return;
            }

            Camera cam = World.world.camera;
            if (cam == null) return;

            _riderSight=CK3Cavalry.SelectedSight(cam);

            // 1. Maintain spatial chunks (1-shot full rebuild on load/settings change; max 1 dirty chunk/frame during play!)
            if (NeedsFullSpatialRebuild())
            {
                RebuildAllChunksFull();
            }
            else
            {
                if (_dirtyChunkQueue.Count > 0)
                {
                    PropSpatialChunk dirty = _dirtyChunkQueue.Dequeue();
                    if (dirty != null)
                    {
                        RebuildSingleChunk(dirty);
                    }
                }
                else if (_chunks != null && _chunks.Length > 0)
                {
                    // Gentle rolling sweep (1 chunk per 0.25s) keeps wheat growth, berry regrowth & tree maturation synced
                    _rollingSweepTimer += Time.unscaledDeltaTime;
                    if (_rollingSweepTimer >= RollingChunkRefreshInterval)
                    {
                        _rollingSweepTimer = 0.0f;
                        if (_rollingSweepIndex >= _chunks.Length) _rollingSweepIndex = 0;
                        RebuildSingleChunk(_chunks[_rollingSweepIndex]);
                        _rollingSweepIndex = (_rollingSweepIndex + 1) % _chunks.Length;
                    }
                }
            }

            if (_chunks == null || _chunks.Length == 0) return;

            UpdateSharedLightingUniforms();

            // 2. Frustum cull 64x64 spatial chunks (0 GC!)
            GeometryUtility.CalculateFrustumPlanes(cam, _frustumPlanes);
            _visibleChunks.Clear();
            for (int i = 0; i < _chunks.Length; i++)
            {
                if (GeometryUtility.TestPlanesAABB(_frustumPlanes, _chunks[i].WorldBounds))
                {
                    _visibleChunks.Add(_chunks[i]);
                }
            }
            _lastVisibleChunkCount = _visibleChunks.Count;

            CK3Terrain3DRenderer t3d = CK3Terrain3DRenderer.Instance;
            float flatFactor = t3d != null ? Mathf.Clamp01(1.0f - t3d.CurrentFlatMapLerp) : 1.0f;
            bool isLod1 = _currentLodTier >= 1;

            if (TabletopConfig.EnableCK3NaturalModels)
            {
                PaperMapRenderer paper = PaperMapRenderer.Instance;
                if (TabletopConfig.EnableCK3Cliffs && paper != null && paper.TerrainVersion != _lastBuiltTerrainVersion)
                {
                    _lastBuiltTerrainVersion = paper.TerrainVersion;
                    RebuildCliffPlacements();
                }

                _volcanoScanTimer += Time.unscaledDeltaTime;
                if (_volcanoScanTimer >= VolcanoScanInterval)
                {
                    _volcanoScanTimer = 0.0f;
                    SyncVolcanoInstances();
                }

                if (_visibleChunks.Count > 0 && _currentTreeFadeAlpha > 0.02f)
                {
                    RenderSpatialTrees(cam, orthoSize, flatFactor, isLod1);
                    if (_loadedBushProtoCount > 0 && orthoSize <= 74.0f)
                    {
                        RenderSpatialBushesAndWheat(cam, orthoSize, flatFactor, isLod1);
                    }
                }
                else
                {
                    _lastRenderedTreeCount = 0;
                    _lastRenderedBushCount = 0;
                }
                if (TabletopConfig.EnableCK3Cliffs)
                {
                    RenderInstancedCliffs(cam);
                }
                UpdateVolcanoTransformsAndFade();
            }
            else
            {
                SetVolcanoRootActive(false);
            }

            if (TabletopConfig.EnableCK3Buildings && _loadedBuildingProtoCount > 0 && _visibleChunks.Count > 0)
            {
                RenderSpatialBuildings(cam, camCtrl, t3d, flatFactor, isLod1);
            }

            if (TabletopConfig.EnableCK3Buildings && _loadedWallProtoCount > 0 && _visibleChunks.Count > 0)
            {
                RenderSpatialWalls(cam, flatFactor, isLod1);
            }

            if (TabletopConfig.EnableCK3Buildings && _loadedWonderProtoCount > 0)
            {
                if (!_wondersLoadedForWorld) LoadWondersFromMapStats();
                if (_activeWonders.Count > 0)
                {
                    RenderWorldWonders(cam, flatFactor, isLod1);
                }
            }

            _lastPropCacheHits = _lastRenderedTreeCount + _lastRenderedBushCount + _lastRenderedBuildingCount + _lastRenderedWallCount + _lastRenderedWonderCount;
        }

        private void RenderSpatialTrees(Camera cam, float orthoSize, float flatFactor, bool isLod1)
        {
            int visChunks = _visibleChunks.Count;
            int totalAvail = 0;
            for (int c = 0; c < visChunks; c++)
            {
                ChunkBucket[] buckets = _visibleChunks[c].TreeBuckets;
                for (int p = 0; p < TreeProtoCount; p++) totalAvail += buckets[p].Count;
            }
            if (totalAvail == 0) return;

            int budget = isLod1 ? (orthoSize > 68.0f ? 3200 : 5200) : MaxVisibleTreesPerFrame;
            float keepRatio = totalAvail > budget ? ((float)budget / totalAvail) : 1.0f;
            bool mergeJungleToLeaf = isLod1 && _treeProtos[ProtoLeafSingle].Valid;

            int submitted = 0;
            for (int p = 0; p < TreeProtoCount; p++)
            {
                if (mergeJungleToLeaf && p == ProtoJungle) continue;
                MeshPrototype proto = _treeProtos[p];
                if (!proto.Valid) continue;

                submitted += StreamSpatialPrototype(
                    proto, cam, false, flatFactor, 0.25f, 0.18f, keepRatio,
                    p, mergeJungleToLeaf && p == ProtoLeafSingle ? ProtoJungle : -1,
                    BucketKind.Tree);
            }
            _lastRenderedTreeCount = submitted;
        }

        private void RenderSpatialBushesAndWheat(Camera cam, float orthoSize, float flatFactor, bool isLod1)
        {
            int visChunks = _visibleChunks.Count;
            bool cullWildGrass = orthoSize > 52.0f;
            int totalAvail = 0;
            for (int c = 0; c < visChunks; c++)
            {
                PropSpatialChunk ch = _visibleChunks[c];
                totalAvail += ch.BushBuckets[ProtoBushShrub].Count;
                totalAvail += ch.BushBuckets[ProtoBushFruit].Count;
                if (!cullWildGrass) totalAvail += ch.BushBuckets[ProtoBushGrass].Count;
                totalAvail += ch.WheatBucket.Count;
            }
            if (totalAvail == 0) return;

            int budget = isLod1 ? 3200 : MaxVisibleBushesPerFrame;
            float keepRatio = totalAvail > budget ? ((float)budget / totalAvail) : 1.0f;
            bool mergeFruitToShrub = isLod1 && _bushProtos[ProtoBushShrub].Valid;

            int submitted = 0;
            // Shrub (+ Fruit merged at LOD 1)
            if (_bushProtos[ProtoBushShrub].Valid)
            {
                submitted += StreamSpatialPrototype(
                    _bushProtos[ProtoBushShrub], cam, false, flatFactor, 0.25f, 0.08f, keepRatio,
                    ProtoBushShrub, mergeFruitToShrub ? ProtoBushFruit : -1,
                    BucketKind.Bush);
            }
            // Fruit (LOD 0 only)
            if (!mergeFruitToShrub && _bushProtos[ProtoBushFruit].Valid)
            {
                submitted += StreamSpatialPrototype(
                    _bushProtos[ProtoBushFruit], cam, false, flatFactor, 0.25f, 0.08f, keepRatio,
                    ProtoBushFruit, -1,
                    BucketKind.Bush);
            }
            // Wild Grass (orthoSize <= 52) + Golden 3D Wheat (always up to orthoSize <= 74!) sharing CK3Bush_Grass mesh!
            if (_bushProtos[ProtoBushGrass].Valid)
            {
                submitted += StreamSpatialPrototype(
                    _bushProtos[ProtoBushGrass], cam, false, flatFactor, 0.25f, 0.06f, keepRatio,
                    cullWildGrass ? -1 : ProtoBushGrass, -1,
                    BucketKind.GrassAndWheat);
            }
            _lastRenderedBushCount = submitted;
        }

        private void PrepareHouseShadows(Camera cam, TabletopCameraController controller,
            CK3Terrain3DRenderer terrain, float flatFactor, bool lod)
        {
            float zoom = controller.CurrentOrthoSize;
            if (terrain == null || !terrain.Is3DTerrainVisible || zoom >= CK3HouseLighting.FadeEnd) return;
            bool dirty = _shadowChunks.Count != _visibleChunks.Count;
            for (int i = 0; !dirty && i < _visibleChunks.Count; ++i)
                dirty = _shadowChunks[i] != _visibleChunks[i] || _visibleChunks[i].ShadowDirty;
            if (!_houseLighting.Begin(controller.LogicalFocusXY, zoom, cam.aspect, terrain.TerrainSun,
                lod, flatFactor, dirty, _riderSight.Active)) return;

            _shadowChunks.Clear();
            for (int i = 0; i < _visibleChunks.Count; ++i)
            {
                _visibleChunks[i].ShadowDirty = false;
                _shadowChunks.Add(_visibleChunks[i]);
            }
        }

        private void RenderSpatialBuildings(Camera cam, TabletopCameraController controller,
            CK3Terrain3DRenderer terrain, float flatFactor, bool useLod1)
        {
            int visChunks = _visibleChunks.Count;
            int totalAvail = 0;
            for (int c = 0; c < visChunks; c++)
            {
                ChunkBucket[] buckets = _visibleChunks[c].BldgBuckets;
                for (int p = 0; p < BuildingProtoCount; p++) totalAvail += buckets[p].Count;
            }
            if (totalAvail == 0) return;

            PrepareHouseShadows(cam, controller, terrain, flatFactor, useLod1);
            int budget = useLod1 ? 3200 : MaxVisibleBuildingsPerFrame;
            float keepRatio = totalAvail > budget ? ((float)budget / totalAvail) : 1.0f;

            int submitted = 0;
            for (int p = 0; p < BuildingProtoCount; p++)
            {
                MeshPrototype proto = _buildingProtos[p];
                if (!proto.Valid) continue;

                submitted += StreamSpatialPrototype(
                    proto, cam, useLod1, flatFactor, 0.22f, 0.06f, keepRatio,
                    p, -1,
                    BucketKind.Building);
            }
            _houseLighting.Finish();
            _lastRenderedBuildingCount = submitted;
        }

        private void RenderSpatialWalls(Camera cam, float flatFactor, bool useLod1)
        {
            int visChunks = _visibleChunks.Count;
            int totalAvail = 0;
            for (int c = 0; c < visChunks; c++)
            {
                ChunkBucket[] buckets = _visibleChunks[c].WallBuckets;
                for (int p = 0; p < WallProtoCount; p++) totalAvail += buckets[p].Count;
            }
            if (totalAvail == 0) return;

            int submitted = 0;
            for (int p = 0; p < WallProtoCount; p++)
            {
                MeshPrototype proto = _wallProtos[p];
                if (!proto.Valid) continue;
                submitted += StreamSpatialPrototype(
                    proto, cam, useLod1, flatFactor, 0.20f, 0.04f, 1.0f,
                    p, -1,
                    BucketKind.Wall);
            }
            _lastRenderedWallCount = submitted;
        }

        private void RenderWorldWonders(Camera cam, float flatFactor, bool useLod1)
        {
            CK3Terrain3DRenderer t3d = CK3Terrain3DRenderer.Instance;
            float scaleMul = 1.35f * Mathf.Lerp(1.0f, TabletopConfig.Building3DScale, 0.35f);
            float yFlatten = Mathf.Lerp(0.22f, 1.0f, flatFactor);
            int rendered = 0;

            for (int i = 0; i < _activeWonders.Count; i++)
            {
                WorldWonderPlacement w = _activeWonders[i];
                if (w.ProtoIndex < 0 || w.ProtoIndex >= WonderProtoCount) continue;
                MeshPrototype proto = _wonderProtos[w.ProtoIndex];
                if (!proto.Valid) continue;

                float gz = t3d != null ? t3d.SampleEntityZ(w.WorldX, w.WorldY) : TabletopStageManager.MapPlaneZ;
                float s = (w.Scale > 0.05f ? w.Scale : 1.0f) * scaleMul;
                Matrix4x4 baseMat = Matrix4x4.TRS(
                    new Vector3(w.WorldX, w.WorldY, gz + 0.06f),
                    UprightBaseRot * Quaternion.Euler(0.0f, w.YawDeg, 0.0f),
                    new Vector3(s, s * yFlatten, s));

                for (int p = 0; p < proto.Parts.Count; p++)
                {
                    MeshPart part = proto.Parts[p];
                    Mesh drawMesh = (useLod1 && part.Lod1Mesh != null) ? part.Lod1Mesh : part.Mesh;
                    if (drawMesh == null || part.Material == null) continue;
                    _uploadMatrices[0] = part.HasLocalOffset ? (baseMat * part.LocalMatrix) : baseMat;
                    _uploadColors[0] = new Vector4(1f, 1f, 1f, 1f);
                    FlushBatch(drawMesh, part.SubmeshIndex, part.Material, 1, cam);
                }
                rendered++;
            }
            _lastRenderedWonderCount = rendered;
        }

        public static int ResolveWonderProtoIndex(string id)
        {
            if (string.IsNullOrEmpty(id)) return -1;
            for (int i = 0; i < WonderProtoIds.Length; i++)
            {
                if (string.Equals(WonderProtoIds[i], id, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        public void SetWorldWonders(List<WorldWonderPlacement> placements, bool persistToMapStats = true)
        {
            _activeWonders.Clear();
            if (placements != null)
            {
                for (int i = 0; i < placements.Count; i++)
                {
                    WorldWonderPlacement p = placements[i];
                    if (p.ProtoIndex < 0 || p.ProtoIndex >= WonderProtoCount)
                    {
                        p.ProtoIndex = ResolveWonderProtoIndex(p.Id);
                    }
                    if (p.ProtoIndex < 0) continue;
                    if (p.Scale <= 0.05f) p.Scale = 1.0f;
                    _activeWonders.Add(p);
                }
            }
            _wondersLoadedForWorld = true;

            if (persistToMapStats && World.world != null && World.world.map_stats != null)
            {
                if (World.world.map_stats.custom_data == null)
                {
                    World.world.map_stats.custom_data = new SaveCustomData();
                }
                System.Text.StringBuilder sb = new System.Text.StringBuilder(256);
                for (int i = 0; i < _activeWonders.Count; i++)
                {
                    WorldWonderPlacement w = _activeWonders[i];
                    if (i > 0) sb.Append(';');
                    sb.Append(w.Id).Append('|')
                      .Append((w.NameZh ?? string.Empty).Replace('|', ' ').Replace(';', ' ')).Append('|')
                      .Append(w.WorldX.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)).Append('|')
                      .Append(w.WorldY.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)).Append('|')
                      .Append(w.YawDeg.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)).Append('|')
                      .Append(w.Scale.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
                }
                World.world.map_stats.custom_data.set("ck3_wonders_v1", sb.ToString());
            }
        }

        public void LoadWondersFromMapStats()
        {
            _activeWonders.Clear();
            _wondersLoadedForWorld = true;
            if (World.world == null || World.world.map_stats == null) return;

            string raw = null;
            if (World.world.map_stats.custom_data != null)
            {
                World.world.map_stats.custom_data.get("ck3_wonders_v1", out raw, string.Empty);
            }

            if (!string.IsNullOrEmpty(raw))
            {
                string[] entries = raw.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < entries.Length; i++)
                {
                    string[] parts = entries[i].Split('|');
                    if (parts.Length < 4) continue;
                    int proto = ResolveWonderProtoIndex(parts[0]);
                    if (proto < 0) continue;

                    float wx, wy;
                    float yaw = 0f;
                    float scale = 1f;
                    if (!float.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out wx)) continue;
                    if (!float.TryParse(parts[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out wy)) continue;
                    if (parts.Length >= 5) float.TryParse(parts[4], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out yaw);
                    if (parts.Length >= 6) float.TryParse(parts[5], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out scale);

                    WorldWonderPlacement wp = new WorldWonderPlacement
                    {
                        Id = WonderProtoIds[proto],
                        NameZh = parts[1],
                        WorldX = wx,
                        WorldY = wy,
                        YawDeg = yaw,
                        Scale = scale > 0.05f ? scale : 1.0f,
                        ProtoIndex = proto
                    };
                    _activeWonders.Add(wp);
                }
                return;
            }

            // Procedural fallback: place up to 4 civ-appropriate wonders near major realm capitals
            if (World.world.kingdoms == null || MapBox.width <= 0) return;
            List<Kingdom> civs = new List<Kingdom>();
            foreach (Kingdom k in World.world.kingdoms)
            {
                if (k != null && !k.isRekt() && k.isCiv() && k.capital != null && !k.capital.isRekt() && k.getPopulationTotal() >= 40)
                {
                    civs.Add(k);
                }
            }
            civs.Sort((a, b) => b.getPopulationTotal().CompareTo(a.getPopulationTotal()));

            bool[] used = new bool[WonderProtoCount];
            int maxAuto = Mathf.Min(4, civs.Count);
            for (int i = 0; i < maxAuto; i++)
            {
                Kingdom k = civs[i];
                int arch = CK3InstitutionSystem.GetKingdomArchStyle(k);
                int pick = PickFallbackWonderForArch(arch, used);
                if (pick < 0) continue;
                used[pick] = true;

                Vector2 pos = k.capital.city_center;
                float wx = Mathf.Clamp(pos.x + 6.0f, 4.0f, MapBox.width - 5.0f);
                float wy = Mathf.Clamp(pos.y + 4.0f, 4.0f, MapBox.height - 5.0f);
                _activeWonders.Add(new WorldWonderPlacement
                {
                    Id = WonderProtoIds[pick],
                    NameZh = WonderProtoIds[pick],
                    WorldX = wx,
                    WorldY = wy,
                    YawDeg = 0.0f,
                    Scale = 1.0f,
                    ProtoIndex = pick
                });
            }
        }

        private static int PickFallbackWonderForArch(int arch, bool[] used)
        {
            int[] order;
            switch (arch)
            {
                case CK3InstitutionSystem.ArchEastAsia:
                case CK3InstitutionSystem.ArchJapanese:
                    order = new int[] { WonderChangan, WonderGreatWall, WonderAngkorWat };
                    break;
                case CK3InstitutionSystem.ArchSEAsia:
                case CK3InstitutionSystem.ArchIndian:
                    order = new int[] { WonderAngkorWat, WonderChangan };
                    break;
                case CK3InstitutionSystem.ArchByzantine:
                    order = new int[] { WonderHagiaSophia, WonderColosseum };
                    break;
                case CK3InstitutionSystem.ArchMENA:
                    order = new int[] { WonderPyramids, WonderHagiaSophia };
                    break;
                default:
                    order = new int[] { WonderNotreDame, WonderColosseum, WonderStonehenge };
                    break;
            }
            for (int i = 0; i < order.Length; i++)
            {
                if (!used[order[i]]) return order[i];
            }
            for (int i = 0; i < used.Length; i++)
            {
                if (!used[i]) return i;
            }
            return -1;
        }

        private enum BucketKind
        {
            Tree,
            Bush,
            GrassAndWheat,
            Building,
            Wall
        }

        /// <summary>
        /// Zero-GC streaming uploader: copies pre-baked chunk Matrix4x4[] & Vector4[] directly into _uploadMatrices/_uploadColors
        /// and flushes Graphics.DrawMeshInstanced at MaxBatchSize (1023).
        /// For static close-up frames (flatFactor >= 0.999f, keepRatio >= 0.999f, !HasLocalOffset), uses native Array.Copy!
        /// For paper-map flatten transitions (flatFactor < 0.999f), scales local-Y column (m01/m11/m21) & lerps m23 with ZERO TRS!
        /// </summary>
        private int StreamSpatialPrototype(
            MeshPrototype proto,
            Camera cam,
            bool useLod1,
            float flatFactor,
            float minYFlatten,
            float zBias,
            float keepRatio,
            int primaryIdx,
            int secondaryIdx,
            BucketKind kind)
        {
            bool isStaticCloseUp = flatFactor >= 0.999f;
            bool noThinning = keepRatio >= 0.999f;
            float yFlatten = Mathf.Lerp(minYFlatten, 1.0f, flatFactor);
            float baseZ = TabletopStageManager.MapPlaneZ + zBias;

            bool clearView = _riderSight.Active && (kind == BucketKind.Building ||
                kind == BucketKind.Tree || kind == BucketKind.Bush);
            int partCount = proto.Parts.Count;
            int visChunks = _visibleChunks.Count;
            int countedInstances = 0;

            for (int partIdx = 0; partIdx < partCount; partIdx++)
            {
                MeshPart part = proto.Parts[partIdx];
                Mesh drawMesh = (useLod1 && part.Lod1Mesh != null) ? part.Lod1Mesh : part.Mesh;
                if (drawMesh == null || part.Material == null) continue;

                bool fastCopy = isStaticCloseUp && noThinning && !part.HasLocalOffset;
                Matrix4x4 localM = part.LocalMatrix;
                int batchLen = 0;
                float keepAcc = 0.0f;
                int partSubmitted = 0;

                for (int c = 0; c < visChunks; c++)
                {
                    PropSpatialChunk ch = _visibleChunks[c];
                    for (int pass = 0; pass < 2; pass++)
                    {
                        ChunkBucket bucket = null;
                        if (kind == BucketKind.Tree)
                        {
                            int bIdx = pass == 0 ? primaryIdx : secondaryIdx;
                            if (bIdx >= 0) bucket = ch.TreeBuckets[bIdx];
                        }
                        else if (kind == BucketKind.Bush)
                        {
                            int bIdx = pass == 0 ? primaryIdx : secondaryIdx;
                            if (bIdx >= 0) bucket = ch.BushBuckets[bIdx];
                        }
                        else if (kind == BucketKind.GrassAndWheat)
                        {
                            if (pass == 0)
                            {
                                if (primaryIdx >= 0) bucket = ch.BushBuckets[primaryIdx];
                            }
                            else
                            {
                                bucket = ch.WheatBucket;
                            }
                        }
                        else if (kind == BucketKind.Wall)
                        {
                            if (pass == 0 && primaryIdx >= 0) bucket = ch.WallBuckets[primaryIdx];
                        }
                        else
                        {
                            if (pass == 0 && primaryIdx >= 0) bucket = ch.BldgBuckets[primaryIdx];
                        }

                        if (bucket == null || bucket.Count == 0) continue;

                        Matrix4x4[] srcM = bucket.Matrices;
                        Vector4[] srcC = bucket.Colors;
                        int n = bucket.Count;

                        if (fastCopy)
                        {
                            int srcOffset = 0;
                            while (srcOffset < n)
                            {
                                int space = MaxBatchSize - batchLen;
                                int take = n - srcOffset;
                                if (take > space) take = space;

                                Array.Copy(srcM, srcOffset, _uploadMatrices, batchLen, take);
                                Array.Copy(srcC, srcOffset, _uploadColors, batchLen, take);
                                batchLen += take;
                                srcOffset += take;
                                partSubmitted += take;

                                if (batchLen == MaxBatchSize)
                                {
                                    FlushBatch(drawMesh, part.SubmeshIndex, part.Material, batchLen, cam, clearView, kind!=BucketKind.Building);
                                    batchLen = 0;
                                }
                            }
                        }
                        else
                        {
                            for (int i = 0; i < n; i++)
                            {
                                if (!noThinning)
                                {
                                    keepAcc += keepRatio;
                                    if (keepAcc < 1.0f) continue;
                                    keepAcc -= 1.0f;
                                }

                                Matrix4x4 m = srcM[i];
                                if (!isStaticCloseUp)
                                {
                                    // Fast linear-algebra vertical flatten: column 1 is local +Y (WorldBox Up)
                                    m.m01 *= yFlatten;
                                    m.m11 *= yFlatten;
                                    m.m21 *= yFlatten;
                                    m.m23 = baseZ + (m.m23 - baseZ) * flatFactor;
                                }
                                if (part.HasLocalOffset)
                                {
                                    m = m * localM;
                                }

                                _uploadMatrices[batchLen] = m;
                                _uploadColors[batchLen] = srcC[i];
                                batchLen++;
                                partSubmitted++;

                                if (batchLen == MaxBatchSize)
                                {
                                    FlushBatch(drawMesh, part.SubmeshIndex, part.Material, batchLen, cam, clearView, kind!=BucketKind.Building);
                                    batchLen = 0;
                                }
                            }
                        }
                    }
                }

                if (batchLen > 0)
                {
                    FlushBatch(drawMesh, part.SubmeshIndex, part.Material, batchLen, cam, clearView, kind!=BucketKind.Building);
                }

                if (partIdx == 0) countedInstances = partSubmitted;
            }

            return countedInstances;
        }

        private SaddleSight _riderSight;
        internal int LastRiderCutaways { get; private set; }
        internal int RiderBoxHits { get; private set; }

        private void ClearRiderView(Mesh mesh, int count, bool foliage)
        {
            // Work on the upload copy after culling, never on the cached
            // transforms, shared materials, physics or actor render data.
            Bounds bounds = mesh.bounds;
            Vector3 centre = bounds.center;
            Vector3 e = bounds.extents;
            for (int i = 0; i < count; i++)
            {
                Matrix4x4 m = _uploadMatrices[i];
                if (Mathf.Abs(m.m03 - _riderSight.X) > 18f ||
                    Mathf.Abs(m.m13 - _riderSight.Y) > 18f) continue;
                Vector3 p = m.MultiplyPoint3x4(centre);
                float x = Mathf.Abs(m.m00)*e.x + Mathf.Abs(m.m01)*e.y + Mathf.Abs(m.m02)*e.z;
                float y = Mathf.Abs(m.m10)*e.x + Mathf.Abs(m.m11)*e.y + Mathf.Abs(m.m12)*e.z;
                float z = Mathf.Abs(m.m20)*e.x + Mathf.Abs(m.m21)*e.y + Mathf.Abs(m.m22)*e.z;
                float a = _riderSight.Opacity(p.x,p.y,p.z,x,y,z);
                if (a >= 1f) continue;
                RiderBoxHits++;
                float refined = _riderSight.Oriented(p.x,p.y,p.z,e.x,e.y,e.z,
                    new SightAxis(m.m00,m.m10,m.m20),
                    new SightAxis(m.m01,m.m11,m.m21),
                    new SightAxis(m.m02,m.m12,m.m22),foliage);
                if(refined>=1f) continue;
                a=Mathf.Max(a,refined);
                // Both built-in prop shaders multiply the per-instance
                // alpha into their existing screen-space Bayer coverage.
                _uploadColors[i].w *= a;
                LastRiderCutaways++;
            }
        }

        private void FlushBatch(Mesh mesh, int submeshIndex, Material mat, int count, Camera cam, bool clearView=false, bool foliage=false)
        {
            if (clearView) ClearRiderView(mesh,count,foliage);
            _mpb.Clear();
            _mpb.SetVectorArray(PropInstanceColor, _uploadColors);
            if (_houseLighting.Recording)
                _houseLighting.Record(mesh, submeshIndex, mat, _uploadMatrices, count, _mpb);
            Graphics.DrawMeshInstanced(
                mesh,
                submeshIndex,
                mat,
                _uploadMatrices,
                count,
                _mpb,
                UnityEngine.Rendering.ShadowCastingMode.Off,
                false,
                TabletopStageManager.TabletopLayer,
                cam);
        }

        // =====================================================================
        // Asset Loading & Shared Lighting Uniforms
        // =====================================================================

        private void EnsureAssetsLoaded()
        {
            if (_assetsLoaded) return;
            TabletopStageManager stage = TabletopStageManager.Instance;
            if (stage == null || !stage.IsBundleLoaded) return;

            TabletopMetricsSet metrics = stage.Metrics;
            if (metrics == null) return;

            _loadedTreeProtoCount = 0;
            for (int i = 0; i < TreeProtoCount; i++)
            {
                PropMeshAssetInfo info;
                if (metrics.treeAssets.TryGetValue(TreeProtoIds[i], out info) &&
                    LoadPrototypeFromAssetInfo(stage, info, _treeProtos[i], "Custom/CK3Tree3DBuiltin"))
                {
                    _loadedTreeProtoCount++;
                }
            }

            _loadedCliffProtoCount = 0;
            for (int i = 0; i < CliffProtoCount; i++)
            {
                PropMeshAssetInfo info;
                if (metrics.cliffAssets.TryGetValue(CliffProtoIds[i], out info) &&
                    LoadPrototypeFromAssetInfo(stage, info, _cliffProtos[i], "Custom/CK3Cliff3DBuiltin"))
                {
                    _loadedCliffProtoCount++;
                }
            }

            _loadedBushProtoCount = 0;
            for (int i = 0; i < BushProtoCount; i++)
            {
                PropMeshAssetInfo info;
                if (metrics.bushAssets.TryGetValue(BushProtoIds[i], out info) &&
                    LoadPrototypeFromAssetInfo(stage, info, _bushProtos[i], "Custom/CK3Tree3DBuiltin"))
                {
                    _loadedBushProtoCount++;
                }
            }

            _loadedBuildingProtoCount = 0;
            for (int i = 0; i < BuildingProtoCount; i++)
            {
                PropMeshAssetInfo info;
                if (!metrics.buildingAssets.TryGetValue(BuildingProtoIds[i], out info))
                {
                    info = new PropMeshAssetInfo();
                    info.id = BuildingProtoIds[i];
                    info.prefabAssetPath = BuildingProtoIds[i];
                    info.lod1MeshAssetPath = BuildingProtoIds[i] + "_LOD1";
                }
                if (LoadPrototypeFromAssetInfo(stage, info, _buildingProtos[i], "Custom/CK3Building3DBuiltin"))
                {
                    if (i == BldgHouseSmall || i == BldgHouseMedium)
                        foreach (var part in _buildingProtos[i].Parts)
                            if (part.Material.HasProperty("_HouseWindows")) part.Material.SetFloat("_HouseWindows", 1f);
                    _loadedBuildingProtoCount++;
                }
            }

            _loadedWallProtoCount = 0;
            for (int i = 0; i < WallProtoCount; i++)
            {
                PropMeshAssetInfo info;
                if (!metrics.wallAssets.TryGetValue(WallProtoIds[i], out info))
                {
                    info = new PropMeshAssetInfo();
                    info.id = WallProtoIds[i];
                    info.prefabAssetPath = WallProtoIds[i];
                }
                if (LoadPrototypeFromAssetInfo(stage, info, _wallProtos[i], "Custom/CK3Building3DBuiltin"))
                {
                    _loadedWallProtoCount++;
                }
            }

            _loadedWonderProtoCount = 0;
            for (int i = 0; i < WonderProtoCount; i++)
            {
                PropMeshAssetInfo info;
                if (!metrics.wonderAssets.TryGetValue(WonderProtoIds[i], out info))
                {
                    info = new PropMeshAssetInfo();
                    info.id = WonderProtoIds[i];
                    info.prefabAssetPath = WonderProtoIds[i];
                    info.lod1MeshAssetPath = WonderProtoIds[i] + "_LOD1";
                }
                if (LoadPrototypeFromAssetInfo(stage, info, _wonderProtos[i], "Custom/CK3Building3DBuiltin"))
                {
                    _loadedWonderProtoCount++;
                }
            }

            _volcanoPrefab = stage.LoadBundleAsset<GameObject>(metrics.bundleAssets.volcanoPrefab);
            _volcanoConeHeight = metrics.volcanoConeHeight > 0.1f ? metrics.volcanoConeHeight : 0.98f;

            if (_loadedTreeProtoCount > 0 || _loadedCliffProtoCount > 0 || _loadedBushProtoCount > 0 ||
                _loadedBuildingProtoCount > 0 || _loadedWallProtoCount > 0 || _loadedWonderProtoCount > 0 || _volcanoPrefab != null)
            {
                _assetsLoaded = true;
                _fullSpatialRebuildPending = true;
                Debug.Log(string.Format(
                    "[CK3TabletopMod] Loaded 3D Props (schema v{0}): trees={1}/{2}, bushes={3}/{4}, cliffs={5}/{6}, buildings={7}/{8}, walls={9}/{10}, wonders={11}/{12}, volcano={13}",
                    metrics.schemaVersion,
                    _loadedTreeProtoCount, TreeProtoCount,
                    _loadedBushProtoCount, BushProtoCount,
                    _loadedCliffProtoCount, CliffProtoCount,
                    _loadedBuildingProtoCount, BuildingProtoCount,
                    _loadedWallProtoCount, WallProtoCount,
                    _loadedWonderProtoCount, WonderProtoCount,
                    _volcanoPrefab != null));
            }
        }

        private static bool LoadPrototypeFromAssetInfo(
            TabletopStageManager stage,
            PropMeshAssetInfo info,
            MeshPrototype dst,
            string fallbackShader)
        {
            if (info == null) return false;
            dst.Parts.Clear();

            if (!string.IsNullOrEmpty(info.meshAssetPath) && !string.IsNullOrEmpty(info.materialAssetPath))
            {
                Mesh mesh = stage.LoadBundleAsset<Mesh>(info.meshAssetPath);
                Material srcMat = stage.LoadBundleAsset<Material>(info.materialAssetPath);
                if (mesh != null && srcMat != null)
                {
                    Mesh lod1Mesh = !string.IsNullOrEmpty(info.lod1MeshAssetPath)
                        ? stage.LoadBundleAsset<Mesh>(info.lod1MeshAssetPath)
                        : null;

                    Material instMat = new Material(srcMat);
                    instMat.enableInstancing = true;
                    string shaderName = (srcMat.shader != null && !string.IsNullOrEmpty(srcMat.shader.name))
                        ? srcMat.shader.name
                        : fallbackShader;
                    stage.RebindBundleShader(instMat, shaderName);

                    int subCount = Mathf.Max(1, mesh.subMeshCount);
                    for (int s = 0; s < subCount; s++)
                    {
                        MeshPart part = new MeshPart();
                        part.Mesh = mesh;
                        part.Lod1Mesh = (lod1Mesh != null && s < Mathf.Max(1, lod1Mesh.subMeshCount)) ? lod1Mesh : mesh;
                        part.SubmeshIndex = s;
                        part.Material = instMat;
                        part.LocalMatrix = Matrix4x4.identity;
                        part.HasLocalOffset = false;
                        dst.Parts.Add(part);
                    }

                    Bounds b = mesh.bounds;
                    dst.NormalizedHeight = info.normalizedHeight > 0.01f ? info.normalizedHeight : (b.size.y > 0.01f ? b.size.y : 1.0f);
                    dst.NormalizedWidth = info.normalizedWidth > 0.01f ? info.normalizedWidth : Mathf.Max(b.size.x, b.size.z, 0.5f);
                    dst.AboveGroundMaxY = b.max.y > 0.05f ? b.max.y : dst.NormalizedHeight;
                    return true;
                }
            }

            string prefabPath = !string.IsNullOrEmpty(info.prefabAssetPath) ? info.prefabAssetPath : info.id;
            if (!string.IsNullOrEmpty(prefabPath))
            {
                GameObject prefab = stage.LoadBundleAsset<GameObject>(prefabPath);
                if (prefab == null && !string.IsNullOrEmpty(info.id) && info.id != prefabPath)
                {
                    prefab = stage.LoadBundleAsset<GameObject>(info.id);
                }
                if (prefab == null) return false;

                Mesh lod1Mesh = null;
                if (!string.IsNullOrEmpty(info.lod1MeshAssetPath))
                {
                    lod1Mesh = stage.LoadBundleAsset<Mesh>(info.lod1MeshAssetPath);
                }
                if (lod1Mesh == null && !string.IsNullOrEmpty(info.id))
                {
                    lod1Mesh = stage.LoadBundleAsset<Mesh>(info.id + "_LOD1");
                }

                MeshFilter[] mfs = prefab.GetComponentsInChildren<MeshFilter>(true);
                if (mfs == null || mfs.Length == 0) return false;

                Matrix4x4 rootWorldToLocal = prefab.transform.worldToLocalMatrix;
                Bounds combined = new Bounds(Vector3.zero, Vector3.zero);
                bool hasBounds = false;

                for (int i = 0; i < mfs.Length; i++)
                {
                    MeshFilter mf = mfs[i];
                    if (mf == null || mf.sharedMesh == null) continue;
                    MeshRenderer mr = mf.GetComponent<MeshRenderer>();
                    if (mr == null) continue;

                    Mesh mesh = mf.sharedMesh;
                    Material[] sharedMats = mr.sharedMaterials;
                    if (sharedMats == null || sharedMats.Length == 0) continue;

                    Matrix4x4 localM = rootWorldToLocal * mf.transform.localToWorldMatrix;
                    bool hasLocal = !IsNearlyIdentity(localM);

                    Bounds mb = TransformBounds(mesh.bounds, localM);
                    if (!hasBounds) { combined = mb; hasBounds = true; }
                    else combined.Encapsulate(mb);

                    int subCount = Mathf.Max(1, mesh.subMeshCount);
                    for (int s = 0; s < subCount; s++)
                    {
                        Material srcMat = s < sharedMats.Length ? sharedMats[s] : sharedMats[0];
                        if (srcMat == null) continue;

                        Material instMat = new Material(srcMat);
                        instMat.enableInstancing = true;
                        string shaderName = (srcMat.shader != null && !string.IsNullOrEmpty(srcMat.shader.name))
                            ? srcMat.shader.name
                            : fallbackShader;
                        stage.RebindBundleShader(instMat, shaderName);

                        MeshPart part = new MeshPart();
                        part.Mesh = mesh;
                        part.Lod1Mesh = (lod1Mesh != null && mfs.Length == 1 && s < Mathf.Max(1, lod1Mesh.subMeshCount)) ? lod1Mesh : mesh;
                        part.SubmeshIndex = s;
                        part.Material = instMat;
                        part.LocalMatrix = localM;
                        part.HasLocalOffset = hasLocal;
                        dst.Parts.Add(part);
                    }
                }

                if (dst.Parts.Count == 0) return false;
                dst.NormalizedHeight = info.normalizedHeight > 0.01f ? info.normalizedHeight : (hasBounds && combined.size.y > 0.01f ? combined.size.y : 1.0f);
                dst.NormalizedWidth = info.normalizedWidth > 0.01f ? info.normalizedWidth : (hasBounds ? Mathf.Max(combined.size.x, combined.size.z, 0.5f) : 1.0f);
                dst.AboveGroundMaxY = hasBounds && combined.max.y > 0.05f ? combined.max.y : dst.NormalizedHeight;
                return true;
            }

            return false;
        }

        private static bool IsNearlyIdentity(Matrix4x4 m)
        {
            return Mathf.Abs(m.m00 - 1f) < 1e-4f && Mathf.Abs(m.m11 - 1f) < 1e-4f && Mathf.Abs(m.m22 - 1f) < 1e-4f &&
                   Mathf.Abs(m.m01) < 1e-4f && Mathf.Abs(m.m02) < 1e-4f && Mathf.Abs(m.m10) < 1e-4f &&
                   Mathf.Abs(m.m12) < 1e-4f && Mathf.Abs(m.m20) < 1e-4f && Mathf.Abs(m.m21) < 1e-4f &&
                   Mathf.Abs(m.m03) < 1e-4f && Mathf.Abs(m.m13) < 1e-4f && Mathf.Abs(m.m23) < 1e-4f;
        }

        private static Bounds TransformBounds(Bounds b, Matrix4x4 m)
        {
            Vector3 c = m.MultiplyPoint3x4(b.center);
            Vector3 e = b.extents;
            Vector3 ax = new Vector3(Mathf.Abs(m.m00), Mathf.Abs(m.m10), Mathf.Abs(m.m20)) * e.x;
            Vector3 ay = new Vector3(Mathf.Abs(m.m01), Mathf.Abs(m.m11), Mathf.Abs(m.m21)) * e.y;
            Vector3 az = new Vector3(Mathf.Abs(m.m02), Mathf.Abs(m.m12), Mathf.Abs(m.m22)) * e.z;
            return new Bounds(c, (ax + ay + az) * 2.0f);
        }

        private void UpdateSharedLightingUniforms()
        {
            float brightness = TabletopConfig.LightExposure;
            float warmth = (TabletopConfig.LightWarmth - 0.5f) * 1.4f;

            if (Mathf.Abs(_currentFadeAlpha - _lastUniformFade) < 0.0005f &&
                Mathf.Abs(_currentTreeFadeAlpha - _lastUniformTreeFade) < 0.0005f &&
                Mathf.Abs(brightness - _lastUniformBrightness) < 0.0005f &&
                Mathf.Abs(warmth - _lastUniformWarmth) < 0.0005f)
            {
                return;
            }

            _lastUniformFade = _currentFadeAlpha;
            _lastUniformTreeFade = _currentTreeFadeAlpha;
            _lastUniformBrightness = brightness;
            _lastUniformWarmth = warmth;

            UpdateProtoArrayUniforms(_treeProtos, _currentTreeFadeAlpha, brightness, warmth);
            UpdateProtoArrayUniforms(_bushProtos, _currentTreeFadeAlpha, brightness, warmth);
            UpdateProtoArrayUniforms(_cliffProtos, _currentFadeAlpha, brightness, warmth);
            UpdateProtoArrayUniforms(_buildingProtos, _currentFadeAlpha, brightness, warmth);
            UpdateProtoArrayUniforms(_wallProtos, _currentFadeAlpha, brightness, warmth);
            UpdateProtoArrayUniforms(_wonderProtos, _currentFadeAlpha, brightness, warmth);
        }

        private void UpdateProtoArrayUniforms(MeshPrototype[] arr, float fadeAlpha, float brightness, float warmth)
        {
            for (int i = 0; i < arr.Length; i++)
            {
                List<MeshPart> parts = arr[i].Parts;
                for (int k = 0; k < parts.Count; k++)
                {
                    Material m = parts[k].Material;
                    if (m == null) continue;
                    if (m.HasProperty(PropFadeAlpha)) m.SetFloat(PropFadeAlpha, fadeAlpha);
                    if (m.HasProperty(PropGlobalOpacity)) m.SetFloat(PropGlobalOpacity, fadeAlpha);
                    if (m.HasProperty(PropBrightness)) m.SetFloat(PropBrightness, brightness);
                    if (m.HasProperty(PropWarmth)) m.SetFloat(PropWarmth, warmth);
                }
            }
        }

        private static float ComputeDockWaterFacingYaw(PaperMapRenderer paper, int tx, int ty, uint hash)
        {
            int wx = 0;
            int wy = 0;
            if (paper.IsWaterTile(tx + 3, ty)) wx += 1;
            if (paper.IsWaterTile(tx - 3, ty)) wx -= 1;
            if (paper.IsWaterTile(tx, ty + 3)) wy += 1;
            if (paper.IsWaterTile(tx, ty - 3)) wy -= 1;
            if (wx == 0 && wy == 0)
            {
                return (hash & 3u) * 90.0f;
            }
            return Mathf.Atan2(wx, wy) * Mathf.Rad2Deg;
        }

        // =====================================================================
        // Optional Mountain Cliffs & Bespoke 3D Erupting Volcanoes
        // =====================================================================

        private void RebuildCliffPlacements()
        {
            _cachedCliffs.Clear();
            if (World.world == null || World.world.tiles_list == null || MapBox.width <= 0 || MapBox.height <= 0) return;

            int w = MapBox.width;
            int h = MapBox.height;
            WorldTile[] tiles = World.world.tiles_list;
            if (tiles.Length < w * h) return;

            List<Vector2> volcanoCoords = new List<Vector2>();
            BuildingAsset volcanoAsset = AssetManager.buildings != null ? AssetManager.buildings.get("volcano") : null;
            if (volcanoAsset != null && volcanoAsset.buildings != null)
            {
                foreach (Building b in volcanoAsset.buildings)
                {
                    if (b != null && b.isAlive() && b.current_tile != null)
                    {
                        volcanoCoords.Add(new Vector2(b.current_tile.x, b.current_tile.y));
                    }
                }
            }

            PaperMapRenderer paper = PaperMapRenderer.Instance;
            const int step = 8;
            for (int gy = 4; gy < h - 4; gy += step)
            {
                for (int gx = 4; gx < w - 4; gx += step)
                {
                    uint hash = HashCoords(gx, gy);
                    int tx = Mathf.Clamp(gx + (int)(hash % 5u) - 2, 2, w - 3);
                    int ty = Mathf.Clamp(gy + (int)((hash >> 4) % 5u) - 2, 2, h - 3);

                    WorldTile tile = tiles[ty * w + tx];
                    if (tile == null || tile.Type == null) continue;
                    TileTypeBase tt = tile.Type;
                    if (tt.ocean || tt.liquid || tt.lava) continue;

                    bool isSummit = tt.summit;
                    bool isMountain = tt.mountains || isSummit;
                    if (!isMountain) continue;

                    if (tile.building != null || tile.zone_city != null) continue;
                    if (IsNearAny(tx, ty, volcanoCoords, 8.5f)) continue;

                    int rockyNeighbors = 0;
                    if (IsMountainOrHillTile(tiles, w, h, tx - 2, ty)) rockyNeighbors++;
                    if (IsMountainOrHillTile(tiles, w, h, tx + 2, ty)) rockyNeighbors++;
                    if (IsMountainOrHillTile(tiles, w, h, tx, ty - 2)) rockyNeighbors++;
                    if (IsMountainOrHillTile(tiles, w, h, tx, ty + 2)) rockyNeighbors++;
                    if (rockyNeighbors < 3) continue;

                    if (paper != null && (paper.IsWaterTile(tx - 5, ty) || paper.IsWaterTile(tx + 5, ty) ||
                                          paper.IsWaterTile(tx, ty - 5) || paper.IsWaterTile(tx, ty + 5) ||
                                          paper.IsWaterTile(tx - 3, ty - 3) || paper.IsWaterTile(tx + 3, ty + 3)))
                    {
                        continue;
                    }

                    bool bigCrag = isSummit ? (((hash >> 12) % 10u) < 6u) : (((hash >> 12) % 10u) < 4u);
                    bool useSecondary = ((hash >> 16) % 20u) < 3u;
                    int protoIdx = bigCrag ? (useSecondary ? 1 : 0) : (useSecondary ? 3 : 2);

                    if (!_cliffProtos[protoIdx].Valid)
                    {
                        protoIdx = FindFirstValidProto(_cliffProtos);
                        if (protoIdx < 0) return;
                    }

                    float tSize = ((hash >> 20) & 255u) / 255.0f;
                    float targetFootprint = bigCrag
                        ? Mathf.Lerp(BaseCliffBigMinFootprint, BaseCliffBigMaxFootprint, tSize)
                        : Mathf.Lerp(BaseCliffRockMinFootprint, BaseCliffRockMaxFootprint, tSize);
                    float sBase = targetFootprint / Mathf.Max(0.5f, _cliffProtos[protoIdx].NormalizedWidth);

                    bool isFrozenSnow = tt.forever_frozen || (!string.IsNullOrEmpty(tt.id) && tt.id.StartsWith("snow", StringComparison.Ordinal));
                    float snowAmt = 0.0f;
                    if (isSummit || isFrozenSnow)
                    {
                        float smoothH01 = paper != null ? paper.SampleSmoothHeight01(tx + 0.5f, ty + 0.5f) : (tile.Height / 255.0f);
                        snowAmt = isFrozenSnow ? 0.80f : Mathf.Lerp(0.45f, 0.85f, Mathf.InverseLerp(0.84f, 0.96f, smoothH01));
                    }

                    float rockShade = 0.78f + (((hash >> 26) & 63u) / 63.0f) * 0.18f;

                    CachedCliffPlacement cp;
                    cp.WorldX = tx + 0.5f;
                    cp.WorldY = ty + 0.5f;
                    cp.ProtoIndex = protoIdx;
                    cp.YawDeg = ((hash >> 2) & 1023u) * (360.0f / 1024.0f);
                    cp.ScaleXZ = sBase;
                    cp.ScaleY = sBase * (0.95f + (((hash >> 14) & 31u) / 31.0f) * 0.25f);
                    cp.InstanceColor = new Vector4(rockShade, rockShade * 0.97f, rockShade * 0.94f, Mathf.Clamp01(snowAmt));
                    _cachedCliffs.Add(cp);
                }
            }
        }

        private void RenderInstancedCliffs(Camera cam)
        {
            int total = _cachedCliffs.Count;
            if (total == 0) return;

            for (int p = 0; p < CliffProtoCount; p++)
            {
                _cliffMatrices[p].Clear();
                _cliffColors[p].Clear();
            }

            Rect vis = World.world.move_camera != null
                ? World.world.move_camera._visible_bounds
                : new Rect(0f, 0f, MapBox.width, MapBox.height);
            float minX = vis.xMin - 16f;
            float maxX = vis.xMax + 16f;
            float minY = vis.yMin - 16f;
            float maxY = vis.yMax + 16f;

            CK3Terrain3DRenderer t3d = CK3Terrain3DRenderer.Instance;
            float flatFactor = t3d != null ? Mathf.Clamp01(1.0f - t3d.CurrentFlatMapLerp) : 1.0f;
            float elevFactor = Mathf.Clamp(TabletopConfig.Terrain3DElevationScale, 0.35f, 1.8f);

            int submitted = 0;
            for (int i = 0; i < total; i++)
            {
                CachedCliffPlacement c = _cachedCliffs[i];
                if (c.WorldX < minX || c.WorldX > maxX || c.WorldY < minY || c.WorldY > maxY) continue;
                if (!_cliffProtos[c.ProtoIndex].Valid) continue;

                float groundZ = t3d != null ? t3d.SampleEntityZ(c.WorldX, c.WorldY) : TabletopStageManager.MapPlaneZ;
                float finalScaleY = c.ScaleY * elevFactor * Mathf.Lerp(0.15f, 1.0f, flatFactor);
                Vector3 pos = new Vector3(c.WorldX, c.WorldY, groundZ + 0.35f);
                Quaternion rot = UprightBaseRot * Quaternion.Euler(0.0f, c.YawDeg, 0.0f);
                Vector3 scale = new Vector3(c.ScaleXZ, finalScaleY, c.ScaleXZ);

                _cliffMatrices[c.ProtoIndex].Add(Matrix4x4.TRS(pos, rot, scale));
                _cliffColors[c.ProtoIndex].Add(c.InstanceColor);

                submitted++;
                if (submitted >= MaxVisibleCliffsPerFrame) break;
            }

            _lastRenderedCliffCount = submitted;
            for (int p = 0; p < CliffProtoCount; p++)
            {
                if (_cliffProtos[p].Valid && _cliffMatrices[p].Count > 0)
                {
                    SubmitListBatches(_cliffProtos[p], _cliffMatrices[p], _cliffColors[p], cam);
                }
            }
        }

        private void SubmitListBatches(MeshPrototype proto, List<Matrix4x4> matrices, List<Vector4> colors, Camera cam)
        {
            int partCount = proto.Parts.Count;
            int total = matrices.Count;
            for (int p = 0; p < partCount; p++)
            {
                MeshPart part = proto.Parts[p];
                if (part.Mesh == null || part.Material == null) continue;

                int offset = 0;
                while (offset < total)
                {
                    int batchCount = total - offset;
                    if (batchCount > MaxBatchSize) batchCount = MaxBatchSize;

                    if (part.HasLocalOffset)
                    {
                        Matrix4x4 lm = part.LocalMatrix;
                        for (int i = 0; i < batchCount; i++)
                        {
                            _uploadMatrices[i] = matrices[offset + i] * lm;
                            _uploadColors[i] = colors[offset + i];
                        }
                    }
                    else
                    {
                        for (int i = 0; i < batchCount; i++)
                        {
                            _uploadMatrices[i] = matrices[offset + i];
                            _uploadColors[i] = colors[offset + i];
                        }
                    }

                    FlushBatch(part.Mesh, part.SubmeshIndex, part.Material, batchCount, cam);
                    offset += batchCount;
                }
            }
        }

        private void SyncVolcanoInstances()
        {
            if (_volcanoPrefab == null || World.world == null || AssetManager.buildings == null) return;
            BuildingAsset volcanoAsset = AssetManager.buildings.get("volcano");
            if (volcanoAsset == null || volcanoAsset.buildings == null) return;

            if (_volcanoRoot == null)
            {
                _volcanoRoot = new GameObject("CK3Tabletop_VolcanoesRoot");
                DontDestroyOnLoad(_volcanoRoot);
                _volcanoRoot.layer = TabletopStageManager.TabletopLayer;
            }

            _volcanoAliveScratch.Clear();
            bool volcanoListChanged = false;

            foreach (Building b in volcanoAsset.buildings)
            {
                if (b == null || !b.isAlive()) continue;
                _volcanoAliveScratch.Add(b.id);

                if (!_volcanoInstances.ContainsKey(b.id))
                {
                    GameObject inst = Instantiate(_volcanoPrefab, _volcanoRoot.transform, false);
                    inst.name = "CK3Volcano3D_" + b.id;
                    SetLayerRecursively(inst, TabletopStageManager.TabletopLayer);
                    FixVolcanoInstanceMaterials(inst);
                    _volcanoInstances[b.id] = inst;
                    volcanoListChanged = true;
                }
            }

            _volcanoCleanupIds.Clear();
            foreach (KeyValuePair<long, GameObject> kv in _volcanoInstances)
            {
                if (!_volcanoAliveScratch.Contains(kv.Key))
                {
                    _volcanoCleanupIds.Add(kv.Key);
                }
            }
            for (int i = 0; i < _volcanoCleanupIds.Count; i++)
            {
                long id = _volcanoCleanupIds[i];
                GameObject go;
                if (_volcanoInstances.TryGetValue(id, out go) && go != null) Destroy(go);
                _volcanoInstances.Remove(id);
                volcanoListChanged = true;
            }

            if (volcanoListChanged)
            {
                RebuildVolcanoMaterialCache();
                if (PaperMapRenderer.Instance != null) PaperMapRenderer.Instance.MarkTerrainDirty();
            }
        }

        private void UpdateVolcanoTransformsAndFade()
        {
            bool hasVolcanoes = _volcanoInstances.Count > 0 && _currentFadeAlpha > 0.015f;
            SetVolcanoRootActive(hasVolcanoes);
            if (!hasVolcanoes || World.world == null || AssetManager.buildings == null) return;

            CK3Terrain3DRenderer t3d = CK3Terrain3DRenderer.Instance;
            float flatFactor = t3d != null ? Mathf.Clamp01(1.0f - t3d.CurrentFlatMapLerp) : 1.0f;
            float elevFactor = Mathf.Clamp(TabletopConfig.Terrain3DElevationScale, 0.35f, 1.8f);
            float baseScale = BaseVolcanoConeHeight / Mathf.Max(0.25f, _volcanoConeHeight);

            BuildingAsset volcanoAsset = AssetManager.buildings.get("volcano");
            if (volcanoAsset != null && volcanoAsset.buildings != null)
            {
                foreach (Building b in volcanoAsset.buildings)
                {
                    if (b == null || !b.isAlive()) continue;
                    GameObject inst;
                    if (!_volcanoInstances.TryGetValue(b.id, out inst) || inst == null) continue;

                    float wx = b.cur_transform_position.x;
                    float wy = b.cur_transform_position.y;
                    float groundZ = t3d != null ? t3d.SampleEntityZ(wx, wy) : TabletopStageManager.MapPlaneZ;

                    float yawDeg = (HashId(b.id) & 1023u) * (360.0f / 1024.0f);
                    inst.transform.position = new Vector3(wx, wy, groundZ + 0.25f);
                    inst.transform.rotation = UprightBaseRot * Quaternion.Euler(0.0f, yawDeg, 0.0f);
                    inst.transform.localScale = new Vector3(
                        baseScale,
                        baseScale * elevFactor * Mathf.Lerp(0.18f, 1.0f, flatFactor),
                        baseScale);
                }
            }

            float brightness = TabletopConfig.LightExposure;
            float warmth = (TabletopConfig.LightWarmth - 0.5f) * 1.4f;
            for (int i = 0; i < _volcanoDynamicMats.Count; i++)
            {
                Material m = _volcanoDynamicMats[i];
                if (m == null) continue;
                if (m.HasProperty(PropFadeAlpha)) m.SetFloat(PropFadeAlpha, _currentFadeAlpha);
                if (m.HasProperty(PropGlobalOpacity)) m.SetFloat(PropGlobalOpacity, _currentFadeAlpha);
                if (m.HasProperty(PropBrightness)) m.SetFloat(PropBrightness, brightness);
                if (m.HasProperty(PropWarmth)) m.SetFloat(PropWarmth, warmth);
            }
        }

        private void FixVolcanoInstanceMaterials(GameObject inst)
        {
            TabletopStageManager stage = TabletopStageManager.Instance;
            if (inst == null || stage == null) return;
            Renderer[] rends = inst.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < rends.Length; i++)
            {
                Renderer r = rends[i];
                if (r == null) continue;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                Material[] mats = r.materials;
                for (int m = 0; m < mats.Length; m++)
                {
                    if (mats[m] == null) continue;
                    string sName = mats[m].shader != null ? mats[m].shader.name : "Custom/CK3Cliff3DBuiltin";
                    stage.RebindBundleShader(mats[m], sName);
                    if (sName == "Custom/CK3VolcanoPlume")
                    {
                        r.sortingLayerName = "Objects";
                        r.sortingOrder = 50;
                    }
                }
            }
        }

        private void RebuildVolcanoMaterialCache()
        {
            _volcanoDynamicMats.Clear();
            foreach (KeyValuePair<long, GameObject> kv in _volcanoInstances)
            {
                if (kv.Value == null) continue;
                Renderer[] rends = kv.Value.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < rends.Length; i++)
                {
                    Material[] mats = rends[i].materials;
                    for (int m = 0; m < mats.Length; m++)
                    {
                        if (mats[m] != null) _volcanoDynamicMats.Add(mats[m]);
                    }
                }
            }
        }

        private static int FindFirstValidProto(MeshPrototype[] arr)
        {
            for (int i = 0; i < arr.Length; i++)
            {
                if (arr[i].Valid) return i;
            }
            return -1;
        }

        private void SetVolcanoRootActive(bool active)
        {
            if (_volcanoRoot != null && _volcanoRoot.activeSelf != active)
            {
                _volcanoRoot.SetActive(active);
            }
        }

        private void ClearVolcanoes()
        {
            foreach (KeyValuePair<long, GameObject> kv in _volcanoInstances)
            {
                if (kv.Value != null) Destroy(kv.Value);
            }
            _volcanoInstances.Clear();
            _volcanoDynamicMats.Clear();
        }

        private void HandleSettingsChanged()
        {
            UpdateSharedLightingUniforms();
        }

        private void HandleThemeChanged()
        {
            _fullSpatialRebuildPending = true;
            UpdateSharedLightingUniforms();
        }

        private static bool IsMountainOrHillTile(WorldTile[] tiles, int w, int h, int x, int y)
        {
            if (x < 0 || x >= w || y < 0 || y >= h) return false;
            WorldTile t = tiles[y * w + x];
            if (t == null || t.Type == null) return false;
            TileTypeBase tt = t.Type;
            if (tt.ocean || tt.liquid) return false;
            return tt.mountains || tt.summit || tt.rocks || tt.id == "hills" ||
                   (t.main_type != null && t.main_type.id == "hills");
        }

        private static bool IsNearAny(int x, int y, List<Vector2> pts, float radius)
        {
            float rSq = radius * radius;
            for (int i = 0; i < pts.Count; i++)
            {
                float dx = x - pts[i].x;
                float dy = y - pts[i].y;
                if (dx * dx + dy * dy <= rSq) return true;
            }
            return false;
        }

        private static uint HashId(long id)
        {
            ulong v = (ulong)id;
            v ^= v >> 33;
            v *= 0xff51afd7ed558ccdUL;
            v ^= v >> 33;
            v *= 0xc4ceb9fe1a85ec53UL;
            v ^= v >> 33;
            return (uint)v;
        }

        private static uint HashCoords(int x, int y)
        {
            uint h = (uint)(x * 374761393 + y * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            return h ^ (h >> 16);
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

        /// <summary>
        /// Phase 7 Brighter Lush Tree Species Map calibrated for upward-biased spherical-dome CK3Tree3DBuiltin (#62/#63):
        /// sunlit emerald tops & rich forest-green undersides (zero charcoal/black sesame clusters!).
        /// </summary>
        private static Dictionary<string, TreeStyleSpec> BuildTreeSpeciesMap()
        {
            Dictionary<string, TreeStyleSpec> map = new Dictionary<string, TreeStyleSpec>(StringComparer.OrdinalIgnoreCase);

            // Temperate broadleaf: lush sunlit forest greens
            map["tree_green_1"] = new TreeStyleSpec(ProtoLeafSingle, 0.34f, 0.58f, 0.22f, 1.00f);
            map["tree_green_2"] = new TreeStyleSpec(ProtoLeafCluster, 0.36f, 0.60f, 0.23f, 1.06f);
            map["tree_green_3"] = new TreeStyleSpec(ProtoLeafSingle, 0.38f, 0.62f, 0.24f, 1.05f);
            map["clover_tree"] = new TreeStyleSpec(ProtoLeafCluster, 0.30f, 0.64f, 0.26f, 1.00f);
            map["lemon_tree"] = new TreeStyleSpec(ProtoLeafSingle, 0.56f, 0.70f, 0.24f, 0.96f);
            map["garlic_tree"] = new TreeStyleSpec(ProtoLeafSingle, 0.36f, 0.58f, 0.28f, 0.94f);

            // Birch (fresh lime-olive) & Maple (vivid vermilion crimson)
            map["birch_tree"] = new TreeStyleSpec(ProtoLeafSingle, 0.52f, 0.72f, 0.28f, 1.02f);
            map["maple_tree"] = new TreeStyleSpec(ProtoSakura, 0.84f, 0.28f, 0.14f, 1.06f);

            // Pine & Conifers (fresh spruce evergreen, zero charcoal) & Crystal/Celestial
            map["pine_tree"] = new TreeStyleSpec(ProtoPine, 0.24f, 0.46f, 0.26f, 1.08f);
            map["celestial_tree"] = new TreeStyleSpec(ProtoCypress, 0.42f, 0.68f, 0.92f, 1.10f);
            map["celestial_tree_small"] = new TreeStyleSpec(ProtoCypress, 0.42f, 0.68f, 0.92f, 0.82f);
            map["crystal_tree"] = new TreeStyleSpec(ProtoCypress, 0.28f, 0.78f, 0.96f, 1.04f);

            // Tropical Palm, Desert & Savanna
            map["palm_tree"] = new TreeStyleSpec(ProtoPalm, 0.38f, 0.62f, 0.24f, 1.06f);
            map["desert_tree"] = new TreeStyleSpec(ProtoPalm, 0.50f, 0.58f, 0.24f, 0.88f);
            map["cacti_tree"] = new TreeStyleSpec(ProtoCypress, 0.32f, 0.58f, 0.26f, 0.65f);
            map["savanna_tree_1"] = new TreeStyleSpec(ProtoLeafCluster, 0.54f, 0.62f, 0.24f, 1.04f);
            map["savanna_tree_2"] = new TreeStyleSpec(ProtoLeafCluster, 0.58f, 0.58f, 0.22f, 1.06f);
            map["savanna_tree_big_1"] = new TreeStyleSpec(ProtoJungle, 0.54f, 0.60f, 0.24f, 1.26f);
            map["savanna_tree_big_2"] = new TreeStyleSpec(ProtoJungle, 0.58f, 0.56f, 0.22f, 1.28f);

            // Jungle (vibrant rainforest emerald), Swamp & Mushroom
            map["jungle_tree"] = new TreeStyleSpec(ProtoJungle, 0.28f, 0.54f, 0.22f, 1.18f);
            map["swamp_tree"] = new TreeStyleSpec(ProtoJungle, 0.28f, 0.48f, 0.26f, 1.08f);
            map["mushroom_tree"] = new TreeStyleSpec(ProtoLeafCluster, 0.74f, 0.34f, 0.28f, 1.02f);

            // Sakura (soft blossom pink), Enchanted & Fantasy
            map["enchanted_tree"] = new TreeStyleSpec(ProtoSakura, 0.34f, 0.76f, 0.62f, 1.10f);
            map["flower_tree_1"] = new TreeStyleSpec(ProtoSakura, 0.96f, 0.66f, 0.78f, 1.04f);
            map["flower_tree_2"] = new TreeStyleSpec(ProtoSakura, 0.92f, 0.54f, 0.70f, 1.04f);
            map["flower_tree_3"] = new TreeStyleSpec(ProtoSakura, 0.98f, 0.78f, 0.50f, 1.02f);
            map["candy_tree"] = new TreeStyleSpec(ProtoSakura, 0.96f, 0.58f, 0.80f, 1.00f);
            map["singularity_tree"] = new TreeStyleSpec(ProtoSakura, 0.62f, 0.38f, 0.86f, 1.08f);
            map["paradox_tree"] = new TreeStyleSpec(ProtoSakura, 0.78f, 0.48f, 0.88f, 1.10f);

            // Corrupted, Infernal, Wasteland & Rocklands
            map["corrupted_tree"] = new TreeStyleSpec(ProtoCypress, 0.42f, 0.30f, 0.52f, 1.04f);
            map["corrupted_tree_big"] = new TreeStyleSpec(ProtoCypress, 0.38f, 0.26f, 0.48f, 1.26f);
            map["infernal_tree"] = new TreeStyleSpec(ProtoCypress, 0.74f, 0.30f, 0.20f, 1.04f);
            map["infernal_tree_small"] = new TreeStyleSpec(ProtoCypress, 0.74f, 0.30f, 0.20f, 0.78f);
            map["infernal_tree_big"] = new TreeStyleSpec(ProtoCypress, 0.80f, 0.32f, 0.20f, 1.26f);
            map["wasteland_tree"] = new TreeStyleSpec(ProtoLeafSingle, 0.54f, 0.52f, 0.38f, 0.94f);
            map["rocklands_tree"] = new TreeStyleSpec(ProtoLeafSingle, 0.56f, 0.50f, 0.42f, 0.92f);

            return map;
        }

        /// <summary>
        /// Phase 7 Brighter Meadow Herbs, Reeds & Wildflowers mapped to CK3Bush_Shrub & CK3Bush_Grass.
        /// Eliminates dark grass specks at mid-zoom!
        /// </summary>
        private static Dictionary<string, TreeStyleSpec> BuildPlantSpeciesMap()
        {
            Dictionary<string, TreeStyleSpec> map = new Dictionary<string, TreeStyleSpec>(StringComparer.OrdinalIgnoreCase);

            map["green_herb"] = new TreeStyleSpec(ProtoBushGrass, 0.42f, 0.68f, 0.26f, 0.95f);
            map["clover_plant"] = new TreeStyleSpec(ProtoBushShrub, 0.32f, 0.66f, 0.26f, 0.92f);
            map["garlic_plant"] = new TreeStyleSpec(ProtoBushGrass, 0.42f, 0.64f, 0.32f, 0.92f);
            map["jungle_plant"] = new TreeStyleSpec(ProtoBushShrub, 0.28f, 0.54f, 0.22f, 1.18f);
            map["savanna_plant"] = new TreeStyleSpec(ProtoBushGrass, 0.60f, 0.64f, 0.25f, 1.05f);
            map["desert_plant"] = new TreeStyleSpec(ProtoBushShrub, 0.52f, 0.58f, 0.28f, 0.92f);
            map["swamp_plant"] = new TreeStyleSpec(ProtoBushGrass, 0.30f, 0.50f, 0.26f, 1.02f);
            map["swamp_plant_big"] = new TreeStyleSpec(ProtoBushGrass, 0.28f, 0.48f, 0.24f, 1.25f);
            map["snow_plant"] = new TreeStyleSpec(ProtoBushShrub, 0.52f, 0.64f, 0.56f, 0.95f);
            map["corrupted_plant"] = new TreeStyleSpec(ProtoBushShrub, 0.42f, 0.30f, 0.50f, 1.00f);
            map["birch_plant"] = new TreeStyleSpec(ProtoBushGrass, 0.50f, 0.70f, 0.28f, 0.96f);
            map["maple_plant"] = new TreeStyleSpec(ProtoBushShrub, 0.80f, 0.34f, 0.18f, 1.00f);
            map["rocklands_plant"] = new TreeStyleSpec(ProtoBushShrub, 0.52f, 0.50f, 0.42f, 0.90f);
            map["celestial_plant"] = new TreeStyleSpec(ProtoBushGrass, 0.44f, 0.72f, 0.94f, 1.04f);
            map["singularity_plant"] = new TreeStyleSpec(ProtoBushShrub, 0.62f, 0.40f, 0.86f, 1.00f);
            map["paradox_plant"] = new TreeStyleSpec(ProtoBushShrub, 0.76f, 0.50f, 0.88f, 1.02f);

            map["flower"] = new TreeStyleSpec(ProtoBushGrass, 0.82f, 0.68f, 0.38f, 0.94f);
            map["flower_plant"] = new TreeStyleSpec(ProtoBushShrub, 0.90f, 0.60f, 0.68f, 1.02f);
            map["jungle_flower"] = new TreeStyleSpec(ProtoBushShrub, 0.76f, 0.44f, 0.64f, 1.06f);
            map["flame_flower"] = new TreeStyleSpec(ProtoBushGrass, 0.86f, 0.36f, 0.18f, 1.02f);
            map["wasteland_flower"] = new TreeStyleSpec(ProtoBushGrass, 0.56f, 0.54f, 0.36f, 0.90f);

            return map;
        }
    }
}
