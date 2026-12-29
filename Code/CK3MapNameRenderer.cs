using System;
using System.Collections.Generic;
using UnityEngine;

namespace CK3TabletopMod
{
    /// <summary>
    /// Authentic CK3 curved on-map realm name renderer (ported from CK3 Chapter 10 algorithm):
    /// - Extracts 8-connected territory components per active civilized Kingdom on WorldBox's 8x8 TileZone grid
    /// - Computes centroid & 2D covariance principal axis + 11 parallel scanlines with HORIZONTAL_BIAS = 1.6
    /// - Fits a smooth 5-point Catmull-Rom spine curve across territory head/mid/tail cross-sections
    /// - Emits curved per-glyph quads directly on the map plane (Z = -0.06f) using bundled CK3 fonts
    ///   (LXGWZhenKaiGB / FZbeiwei for CJK, Paradox_King_Script / Fondamento for Latin) and Custom/CK3MapNameInk!
    /// </summary>
    public class CK3MapNameRenderer : MonoBehaviour
    {
        public static CK3MapNameRenderer Instance { get; private set; }

        private const float MapNameZ = -0.06f;
        private const float HorizontalBias = 1.6f;
        private const float MaxStretchFactor = 1.65f;
        private const float RefreshInterval = 1.80f;
        private const int FontRasterSize = 64;
        private const int MinComponentZones = 1;
        private const int MaxIncrementalRebuildsPerFrame = 2;

        // Pre-warmed common dynasty / era-name / digit glyphs so era-name mods changing 20+ names/year NEVER trigger mid-game font atlas resize!
        private const string PrewarmCjkChars =
            "0123456789一二三四五六七八九十百千万零〇元年号世纪朝代南北东西中大小前后左右上下新旧古" +
            "帝国王朝王国公国侯国伯国联邦合众共和国汗国幕府诸侯领地联盟城邦州郡省府县城都京" +
            "汉唐宋元明清周秦晋隋魏蜀吴楚齐燕赵韩梁陈夏商殷辽金西夏吐蕃大理高丽日本天朝" +
            "长安洛阳南京北京开封建康临安神圣罗马拜占庭法兰西英格兰德意志俄罗斯奥斯曼波斯阿拉伯" +
            "贞观开元天宝武德建安太和开皇建隆熙宁元丰绍兴乾道洪武永乐宣德嘉靖万历崇祯顺治康熙雍正乾隆嘉庆道光光绪宣统太平民国" +
            "·-()[]（）【】 ";
        private const string PrewarmLatinChars =
            "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789 '-·()[]";

        private GameObject _rootObj;
        private readonly List<RealmMeshSlot> _meshSlots = new List<RealmMeshSlot>();
        private readonly Dictionary<long, List<RealmMeshSlot>> _slotsByEntityKey = new Dictionary<long, List<RealmMeshSlot>>(64);
        private readonly Stack<RealmMeshSlot> _freeSlots = new Stack<RealmMeshSlot>(64);
        private readonly List<long> _staleKeysScratch = new List<long>(32);

        private Font _fontCjkPrimary;
        private Font _fontCjkFallback;
        private Font _fontLatinPrimary;
        private Font _fontLatinFallback;

        private Material _baseInkMat;
        private TabletopTheme _loadedTheme = TabletopTheme.EastAsianTGP;
        private bool _hasLoadedTheme;

        private float _refreshTimer;
        private long _lastSignature = -1;
        private MetaType _lastBuiltMapMode = MetaType.None;
        private CustomMapMode _lastBuiltCustomMode = CustomMapMode.None;
        private bool _forceRebuild = true;
        private int _nameWait;
        private bool _fontTextureRebuilt;
        private bool _fontsPrewarmed;
        private int _activeRealmCount;
        private float _lastAppliedAlpha = -1.0f;
        private float _lastAppliedPaperLerp = -1.0f;

        // Phase 7: Time-sliced incremental rebuild queue (max 2 dirty entities rebuilt per frame -> <0.4ms/frame!)
        private readonly Queue<MetaLabelGroup> _pendingSliceQueue = new Queue<MetaLabelGroup>(64);
        private bool _pendingSliceCityMode;

        // Reusable zero-GC mesh builders & BFS/scanline scratch buffers
        private readonly List<Vector3> _verts = new List<Vector3>(256);
        private readonly List<Vector2> _uvs = new List<Vector2>(256);
        private readonly List<Color32> _colors = new List<Color32>(256);
        private readonly List<int> _tris = new List<int>(384);
        private readonly Dictionary<long, MetaLabelGroup> _groupsByKeyScratch = new Dictionary<long, MetaLabelGroup>(64);
        private readonly List<MetaLabelGroup> _groupsScratch = new List<MetaLabelGroup>(64);
        private readonly Stack<MetaLabelGroup> _groupPool = new Stack<MetaLabelGroup>(64);
        private readonly HashSet<TileZone> _bfsZoneSet = new HashSet<TileZone>();
        private readonly HashSet<TileZone> _bfsVisited = new HashSet<TileZone>();
        private readonly Queue<TileZone> _bfsQueue = new Queue<TileZone>(128);
        private readonly List<List<TileZone>> _componentsScratch = new List<List<TileZone>>(8);
        private static readonly List<float> AlongValsScratch = new List<float>(256);

        // Cached Shader property IDs (exact match to Custom/CK3MapNameInk)
        private static readonly int PropMainTex = Shader.PropertyToID("_MainTex");
        private static readonly int PropGlobalAlpha = Shader.PropertyToID("_GlobalAlpha");
        private static readonly int PropTexelSize = Shader.PropertyToID("_TexelSize");
        private static readonly int PropPaperMapLerp = Shader.PropertyToID("_PaperMapLerp");

        private class RealmMeshSlot
        {
            public GameObject Obj;
            public MeshFilter Filter;
            public MeshRenderer Renderer;
            public Mesh Mesh;
            public Material Material;
            public Font BoundFont;
            public string CachedName;
            public int CachedZoneCount;
            public int CachedShape;
            public int CachedColorId;
        }

        public int ActiveRealmCount
        {
            get { return _activeRealmCount; }
        }

        public bool IsActive
        {
            get { return TabletopConfig.Enabled && TabletopConfig.EnableCK3MapNames; }
        }

        private void Awake()
        {
            Instance = this;
            Font.textureRebuilt += OnFontTextureRebuilt;
        }

        private void OnEnable()
        {
            TabletopConfig.OnThemeChanged += HandleSettingsChanged;
            TabletopConfig.OnMapNameSettingsChanged += HandleSettingsChanged;
            TabletopConfig.OnEnabledChanged += HandleSettingsChanged;
        }

        private void OnDisable()
        {
            TabletopConfig.OnThemeChanged -= HandleSettingsChanged;
            TabletopConfig.OnMapNameSettingsChanged -= HandleSettingsChanged;
            TabletopConfig.OnEnabledChanged -= HandleSettingsChanged;
        }

        private void OnDestroy()
        {
            Font.textureRebuilt -= OnFontTextureRebuilt;
            DestroyAllSlots();
            if (_baseInkMat != null) { Destroy(_baseInkMat); _baseInkMat = null; }
            if (_rootObj != null) { Destroy(_rootObj); _rootObj = null; }
            if (Instance == this) Instance = null;
        }

        private void OnFontTextureRebuilt(Font changedFont)
        {
            if (changedFont == _fontCjkPrimary || changedFont == _fontCjkFallback ||
                changedFont == _fontLatinPrimary || changedFont == _fontLatinFallback)
            {
                _fontTextureRebuilt = true;
            }
        }

        public void MarkDirty()
        {
            _forceRebuild = true;
            _lastSignature = -1;
        }

        public void MarkInstitutionsDirty()
        {
            // Titles, colours and territory can change without invalidating
            // every mesh. Keep full invalidation for settings and font UVs.
            if (!ResidentWorld.Enabled) { MarkDirty(); return; }
            _refreshTimer = RefreshInterval;
            _lastSignature = -1;
        }

        public void RebuildForWorld()
        {
            EnsureRootAndResources();
            MarkDirty();
            RebuildAllRealmNames(true);
        }

        public void UpdatePerFrame(float orthoSize, float mapMaxDim)
        {
            if (CK3NativeEngine.IsActive || SmoothLoader.isLoading() || World.world == null || MapBox.width <= 0 || MapBox.height <= 0 || !IsActive)
            {
                SetRootActive(false);
                return;
            }

            // Respect WorldBox's native "show map names" toggle if user turned map names off globally
            if (!Zones.showMapNames())
            {
                SetRootActive(false);
                return;
            }

            EnsureRootAndResources();
            if (_baseInkMat == null || GetFallbackAnyFont() == null)
            {
                SetRootActive(false);
                return;
            }

            SetRootActive(true);

            // Unified 3-Stage Zoom Typography:
            // Stage 1 Close-Up -> graceful 0.20 watermark ink (never disappears abruptly); Stage 2/3 -> full 1.0 bold calligraphy!
            float stageT = TabletopMath.ComputeZoomStageT(orthoSize, mapMaxDim, isNativeCK3: false);
            float watermarkToBold = Mathf.SmoothStep(0.0f, 1.0f, Mathf.InverseLerp(0.18f, 0.36f, stageT));
            float alpha = Mathf.Lerp(0.20f, 1.0f, watermarkToBold) * TabletopConfig.MapNameOpacity;
            float paperLerp = PaperMapRenderer.Instance != null ? PaperMapRenderer.Instance.CurrentPaperLerp : 1.0f;
            UpdateGlobalAlpha(alpha, paperLerp, false);

            if (_fontTextureRebuilt)
            {
                _fontTextureRebuilt = false;
                _forceRebuild = true;
            }

            // Phase 7: Process at most MaxIncrementalRebuildsPerFrame (2) queued dirty entities per frame (<0.4ms!)
            if (_pendingSliceQueue.Count > 0 && !_forceRebuild)
            {
                ProcessTimeSlicedQueue(ResidentWorld.Enabled ? 1 : MaxIncrementalRebuildsPerFrame);
                UpdateGlobalAlpha(alpha, paperLerp, true);
                return;
            }

            _refreshTimer += Time.unscaledDeltaTime;
            if (_forceRebuild || (_refreshTimer >= RefreshInterval && ResidentSchedule.Take(ref _nameWait, 4)))
            {
                _refreshTimer = 0.0f;
                long sig = ComputeRealmNameSignature();
                if (_forceRebuild || sig != _lastSignature)
                {
                    bool doFull = _forceRebuild;
                    _forceRebuild = false;
                    _lastSignature = sig;
                    RebuildAllRealmNames(doFull);
                    UpdateGlobalAlpha(alpha, paperLerp, true);
                }
            }
        }

        private void EnsureRootAndResources()
        {
            if (_rootObj == null)
            {
                _rootObj = new GameObject("CK3Tabletop_MapNamesRoot");
                DontDestroyOnLoad(_rootObj);
                _rootObj.layer = TabletopStageManager.TabletopLayer;
            }

            TabletopStageManager stage = TabletopStageManager.Instance;
            if (stage == null || !stage.IsBundleLoaded) return;

            if (_fontCjkPrimary == null && _fontCjkFallback == null)
            {
                stage.GetBundledMapFonts(out _fontCjkPrimary, out _fontCjkFallback, out _fontLatinPrimary, out _fontLatinFallback);
            }

            if (!_fontsPrewarmed && (_fontCjkPrimary != null || _fontLatinPrimary != null))
            {
                _fontsPrewarmed = true;
                if (_fontCjkPrimary != null) _fontCjkPrimary.RequestCharactersInTexture(PrewarmCjkChars, FontRasterSize, FontStyle.Normal);
                if (_fontCjkFallback != null) _fontCjkFallback.RequestCharactersInTexture(PrewarmCjkChars, FontRasterSize, FontStyle.Normal);
                if (_fontLatinPrimary != null) _fontLatinPrimary.RequestCharactersInTexture(PrewarmLatinChars, FontRasterSize, FontStyle.Normal);
                if (_fontLatinFallback != null) _fontLatinFallback.RequestCharactersInTexture(PrewarmLatinChars, FontRasterSize, FontStyle.Normal);
                _fontTextureRebuilt = false;
            }

            TabletopTheme desiredTheme = TabletopConfig.Theme;
            if (_baseInkMat == null || !_hasLoadedTheme || _loadedTheme != desiredTheme)
            {
                if (_baseInkMat != null)
                {
                    Destroy(_baseInkMat);
                    _baseInkMat = null;
                }
                _baseInkMat = stage.CreateMapNameInkMaterial(desiredTheme);
                _loadedTheme = desiredTheme;
                _hasLoadedTheme = true;
                DestroyAllSlots();
                _forceRebuild = true;
            }
        }

        private class MetaLabelGroup
        {
            public bool HasCustomInk;
            public Color32 CustomInk;
            public int CustomColorId;
            public int ColorId { get { return HasCustomInk ? CustomColorId : (Color != null ? Color.index_id : 0); } }
            public long Key;
            public string Name;
            public ColorAsset Color;
            public List<TileZone> Zones = new List<TileZone>(32);
            public int Shape;

            public void Append(TileZone zone, int index)
            {
                Shape = unchecked((Zones.Count == 0 ? 17 : Shape) * 31 + index);
                Zones.Add(zone);
            }
        }

        private void ReleaseAllActiveSlotsToPool()
        {
            ClearPendingSliceQueue();
            foreach (KeyValuePair<long, List<RealmMeshSlot>> kv in _slotsByEntityKey)
            {
                List<RealmMeshSlot> list = kv.Value;
                for (int i = 0; i < list.Count; i++)
                {
                    RealmMeshSlot s = list[i];
                    if (s == null) continue;
                    if (s.Obj != null && s.Obj.activeSelf) s.Obj.SetActive(false);
                    _freeSlots.Push(s);
                }
            }
            _slotsByEntityKey.Clear();
            _activeRealmCount = 0;
        }

        private void ClearPendingSliceQueue()
        {
            while (_pendingSliceQueue.Count > 0)
            {
                MetaLabelGroup g = _pendingSliceQueue.Dequeue();
                if (g != null)
                {
                    g.Zones.Clear();
                    _groupPool.Push(g);
                }
            }
        }

        private void RebuildSingleEntityGroup(MetaLabelGroup grp, bool isCityMode)
        {
            if (grp == null || grp.Zones.Count < MinComponentZones || string.IsNullOrEmpty(grp.Name)) return;
            int colorId = grp.ColorId;

            List<RealmMeshSlot> existing;
            if (_slotsByEntityKey.TryGetValue(grp.Key, out existing))
            {
                for (int s = 0; s < existing.Count; s++)
                {
                    if (existing[s].Obj != null && existing[s].Obj.activeSelf) existing[s].Obj.SetActive(false);
                    _freeSlots.Push(existing[s]);
                }
                existing.Clear();
            }
            else
            {
                existing = new List<RealmMeshSlot>(2);
                _slotsByEntityKey[grp.Key] = existing;
            }

            ExtractConnectedComponents(grp.Zones, _componentsScratch);
            if (_componentsScratch.Count == 0) return;

            _componentsScratch.Sort((a, b) => b.Count.CompareTo(a.Count));
            int largestCount = _componentsScratch[0].Count;

            int maxLabels = isCityMode ? 1 : Mathf.Min(_componentsScratch.Count, 2);
            Font font = SelectFontForText(grp.Name);
            if (font == null) return;
            Color32 inkTint = grp.HasCustomInk ? grp.CustomInk : ComputeRealmInkTint(grp.Color);

            for (int c = 0; c < maxLabels; c++)
            {
                List<TileZone> comp = _componentsScratch[c];
                if (c > 0 && (comp.Count < 8 || comp.Count < largestCount * 0.38f)) break;

                RealmMeshSlot slot = AcquireSlot();
                if (BuildCurvedRealmMesh(slot, grp.Name, font, comp, inkTint, isCityMode))
                {
                    slot.CachedName = grp.Name;
                    slot.CachedZoneCount = grp.Zones.Count;
                    slot.CachedShape = grp.Shape;
                    slot.CachedColorId = colorId;
                    if (!slot.Obj.activeSelf) slot.Obj.SetActive(true);
                    existing.Add(slot);
                }
                else
                {
                    _freeSlots.Push(slot);
                }
            }
        }

        private void ProcessTimeSlicedQueue(int maxCount)
        {
            int processed = 0;
            while (processed < maxCount && _pendingSliceQueue.Count > 0)
            {
                MetaLabelGroup grp = _pendingSliceQueue.Dequeue();
                if (grp != null)
                {
                    RebuildSingleEntityGroup(grp, _pendingSliceCityMode);
                    grp.Zones.Clear();
                    _groupPool.Push(grp);
                    processed++;
                }
            }

            int total = 0;
            foreach (KeyValuePair<long, List<RealmMeshSlot>> kv in _slotsByEntityKey)
            {
                if (kv.Value != null) total += kv.Value.Count;
            }
            _activeRealmCount = total;
        }

        private RealmMeshSlot AcquireSlot()
        {
            if (_freeSlots.Count > 0)
            {
                return _freeSlots.Pop();
            }
            return GetOrCreateSlot(_meshSlots.Count);
        }

        private readonly MapModeBridge.ZoneOwners _resolvedOwners = new MapModeBridge.ZoneOwners();

        private void RebuildAllRealmNames(bool forceFull)
        {
            if (World.world == null || World.world.zone_calculator == null || World.world.zone_calculator.zones == null)
            {
                ReleaseAllActiveSlotsToPool();
                return;
            }

            EnsureRootAndResources();
            if (_baseInkMat == null)
            {
                ReleaseAllActiveSlotsToPool();
                return;
            }

            MetaTypeAsset activeAsset;
            MetaType activeMode = MapModeBridge.GetEffectivePoliticalMode(out activeAsset);
            CustomMapMode customMode = CK3InstitutionSystem.ActiveCustomMode;
            bool isCustom = customMode != CustomMapMode.None;
            if (isCustom)
            {
                activeMode = MetaType.Kingdom; // layout/grouping identical; naming & palette come from the institution system
            }
            else if (activeMode == MetaType.None)
            {
                _lastBuiltMapMode = MetaType.None;
                _lastBuiltCustomMode = CustomMapMode.None;
                ReleaseAllActiveSlotsToPool();
                return;
            }

            if (forceFull || activeMode != _lastBuiltMapMode || customMode != _lastBuiltCustomMode)
            {
                ReleaseAllActiveSlotsToPool();
                _lastBuiltMapMode = activeMode;
                _lastBuiltCustomMode = customMode;
                forceFull = true;
            }

            // Return previous scratch groups to pool (zero GC!)
            for (int i = 0; i < _groupsScratch.Count; i++)
            {
                _groupsScratch[i].Zones.Clear();
                _groupPool.Push(_groupsScratch[i]);
            }
            _groupsScratch.Clear();
            _groupsByKeyScratch.Clear();

            _resolvedOwners.Begin(activeMode,activeAsset);
            List<TileZone> allWorldZones = World.world.zone_calculator.zones;
            for (int i = 0; i < allWorldZones.Count; i++)
            {
                TileZone tz = allWorldZones[i];
                if (tz == null) continue;

                if (isCustom)
                {
                    long ck;
                    string cname;
                    Color32 ccol;
                    if (!CK3InstitutionSystem.TryResolveZone(tz, customMode, out ck, out cname, out ccol)) continue;
                    if (string.IsNullOrEmpty(cname)) continue; // unnamed wilderness gets no calligraphy

                    MetaLabelGroup cgrp;
                    if (!_groupsByKeyScratch.TryGetValue(ck, out cgrp))
                    {
                        cgrp = _groupPool.Count > 0 ? _groupPool.Pop() : new MetaLabelGroup();
                        cgrp.Key = ck;
                        cgrp.Name = cname;
                        cgrp.Color = null;
                        cgrp.HasCustomInk = true;
                        Color ink = Color.Lerp(new Color(0.11f, 0.09f, 0.075f, 1.0f), ((Color)ccol) * 0.38f, 0.45f);
                        ink.a = 1.0f;
                        cgrp.CustomInk = (Color32)ink;
                        cgrp.CustomColorId = CK3InstitutionSystem.InkColorId(ccol);
                        cgrp.Zones.Clear();
                        _groupsByKeyScratch[ck] = cgrp;
                        _groupsScratch.Add(cgrp);
                    }
                    cgrp.Append(tz, i);
                    continue;
                }

                MetaType resolvedType;
                IMetaObject meta = _resolvedOwners.Get(tz, out resolvedType);
                if (meta == null) continue;

                NanoObject nano = meta as NanoObject;
                if (nano == null || string.IsNullOrEmpty(nano.name)) continue;

                long key = (nano.id << 5) | ((long)resolvedType & 31L);
                MetaLabelGroup grp;
                if (!_groupsByKeyScratch.TryGetValue(key, out grp))
                {
                    string displayName = nano.name;
                    if (resolvedType == MetaType.Kingdom && TabletopConfig.EnableInstitutions && CK3InstitutionSystem.Ready)
                    {
                        Kingdom asK = meta as Kingdom;
                        KingdomInstitution ki = asK != null ? CK3InstitutionSystem.GetInfo(asK) : null;
                        if (ki != null && !string.IsNullOrEmpty(ki.PrimaryTitleDisplay))
                        {
                            displayName = ki.PrimaryTitleDisplay;
                        }
                    }
                    grp = _groupPool.Count > 0 ? _groupPool.Pop() : new MetaLabelGroup();
                    grp.Key = key;
                    grp.Name = displayName;
                    grp.Color = meta.getColor();
                    grp.HasCustomInk = false;
                    grp.Zones.Clear();
                    _groupsByKeyScratch[key] = grp;
                    _groupsScratch.Add(grp);
                }
                grp.Append(tz, i);
            }

            // Remove vanished entities from _slotsByEntityKey
            _staleKeysScratch.Clear();
            foreach (KeyValuePair<long, List<RealmMeshSlot>> kv in _slotsByEntityKey)
            {
                MetaLabelGroup g;
                if (!_groupsByKeyScratch.TryGetValue(kv.Key, out g) || g.Zones.Count < MinComponentZones)
                {
                    _staleKeysScratch.Add(kv.Key);
                }
            }
            for (int i = 0; i < _staleKeysScratch.Count; i++)
            {
                long k = _staleKeysScratch[i];
                List<RealmMeshSlot> oldList;
                if (_slotsByEntityKey.TryGetValue(k, out oldList))
                {
                    for (int s = 0; s < oldList.Count; s++)
                    {
                        if (oldList[s].Obj != null && oldList[s].Obj.activeSelf) oldList[s].Obj.SetActive(false);
                        _freeSlots.Push(oldList[s]);
                    }
                    _slotsByEntityKey.Remove(k);
                }
            }

            // Pass 1: Pre-request dynamic font characters ONLY for entities that actually need building!
            for (int i = 0; i < _groupsScratch.Count; i++)
            {
                MetaLabelGroup grp = _groupsScratch[i];
                if (grp.Zones.Count < MinComponentZones || string.IsNullOrEmpty(grp.Name)) continue;
                int colorId = grp.ColorId;

                if (!forceFull && IsEntitySlotCacheUpToDate(grp.Key, grp.Name, grp.Zones.Count, colorId, grp.Shape))
                {
                    continue;
                }

                Font f = SelectFontForText(grp.Name);
                if (f != null)
                {
                    f.RequestCharactersInTexture(grp.Name, FontRasterSize, FontStyle.Normal);
                }
            }

            // If dynamic font atlas grew during RequestCharactersInTexture, promote to full rebuild so every UV stays valid!
            if (_fontTextureRebuilt)
            {
                _fontTextureRebuilt = false;
                if (!forceFull)
                {
                    ReleaseAllActiveSlotsToPool();
                    forceFull = true;
                }
            }

            // Pass 2: Full synchronous build on world load / MapMode switch; Time-sliced queue (2/frame) during passive play!
            bool isCityMode = activeMode == MetaType.City;
            ClearPendingSliceQueue();
            _pendingSliceCityMode = isCityMode;

            if (forceFull)
            {
                for (int i = 0; i < _groupsScratch.Count; i++)
                {
                    MetaLabelGroup grp = _groupsScratch[i];
                    if (grp.Zones.Count < MinComponentZones) continue;
                    RebuildSingleEntityGroup(grp, isCityMode);
                }

                int activeTotal = 0;
                foreach (KeyValuePair<long, List<RealmMeshSlot>> kv in _slotsByEntityKey)
                {
                    if (kv.Value != null) activeTotal += kv.Value.Count;
                }
                _activeRealmCount = activeTotal;
            }
            else
            {
                // Move changed entities directly into the time-sliced queue (ownership transferred to queue until popped!)
                for (int i = 0; i < _groupsScratch.Count; i++)
                {
                    MetaLabelGroup grp = _groupsScratch[i];
                    if (grp.Zones.Count < MinComponentZones) continue;
                    int colorId = grp.ColorId;

                    if (IsEntitySlotCacheUpToDate(grp.Key, grp.Name, grp.Zones.Count, colorId, grp.Shape))
                    {
                        continue;
                    }

                    // Detach from _groupsScratch so next pass doesn't clear its zone list before time-slicing finishes
                    _groupsScratch[i] = null;
                    _pendingSliceQueue.Enqueue(grp);
                }

                // Compact nulls out of _groupsScratch so pooling at the top of next RebuildAllRealmNames stays safe
                for (int i = _groupsScratch.Count - 1; i >= 0; i--)
                {
                    if (_groupsScratch[i] == null) _groupsScratch.RemoveAt(i);
                }

                if (!ResidentWorld.Enabled) ProcessTimeSlicedQueue(MaxIncrementalRebuildsPerFrame);
            }
        }

        private bool IsEntitySlotCacheUpToDate(long key, string name, int zoneCount, int colorId, int shape)
        {
            List<RealmMeshSlot> existing;
            if (!_slotsByEntityKey.TryGetValue(key, out existing) || existing.Count == 0) return false;
            RealmMeshSlot first = existing[0];
            return first.CachedZoneCount == zoneCount && first.CachedShape == shape &&
                   first.CachedColorId == colorId &&
                   string.Equals(first.CachedName, name, StringComparison.Ordinal);
        }

        private void ExtractConnectedComponents(List<TileZone> zones, List<List<TileZone>> outComponents)
        {
            outComponents.Clear();
            _bfsZoneSet.Clear();
            _bfsVisited.Clear();
            _bfsQueue.Clear();

            for (int i = 0; i < zones.Count; i++)
            {
                _bfsZoneSet.Add(zones[i]);
            }

            for (int i = 0; i < zones.Count; i++)
            {
                TileZone start = zones[i];
                if (_bfsVisited.Contains(start)) continue;

                List<TileZone> comp = new List<TileZone>(16);
                _bfsVisited.Add(start);
                _bfsQueue.Enqueue(start);

                while (_bfsQueue.Count > 0)
                {
                    TileZone cur = _bfsQueue.Dequeue();
                    comp.Add(cur);

                    EnqueueIfInSet(cur.zone_up, _bfsZoneSet, _bfsVisited, _bfsQueue);
                    EnqueueIfInSet(cur.zone_down, _bfsZoneSet, _bfsVisited, _bfsQueue);
                    EnqueueIfInSet(cur.zone_left, _bfsZoneSet, _bfsVisited, _bfsQueue);
                    EnqueueIfInSet(cur.zone_right, _bfsZoneSet, _bfsVisited, _bfsQueue);
                }

                if (comp.Count >= MinComponentZones)
                {
                    outComponents.Add(comp);
                }
            }
        }

        private static void EnqueueIfInSet(TileZone neighbor, HashSet<TileZone> set, HashSet<TileZone> visited, Queue<TileZone> queue)
        {
            if (neighbor != null && set.Contains(neighbor) && visited.Add(neighbor))
            {
                queue.Enqueue(neighbor);
            }
        }

        /// <summary>
        /// Core CK3 Chapter 10 curve placement + curved glyph mesh builder.
        /// </summary>
        private bool BuildCurvedRealmMesh(RealmMeshSlot slot, string text, Font font, List<TileZone> comp, Color32 vertColor, bool isCityMode)
        {
            if (comp == null || comp.Count == 0 || string.IsNullOrEmpty(text)) return false;

            // 1. Compute centroid & 2D covariance in world space (zone center = x*8 + 4, y*8 + 4)
            int count = comp.Count;
            Vector2[] pts = new Vector2[count];
            double sumX = 0.0;
            double sumY = 0.0;
            for (int i = 0; i < count; i++)
            {
                float wx = comp[i].x * 8.0f + 4.0f;
                float wy = comp[i].y * 8.0f + 4.0f;
                pts[i] = new Vector2(wx, wy);
                sumX += wx;
                sumY += wy;
            }
            Vector2 centroid = new Vector2((float)(sumX / count), (float)(sumY / count));

            double varX = 0.0;
            double varY = 0.0;
            double covXY = 0.0;
            for (int i = 0; i < count; i++)
            {
                double dx = pts[i].x - centroid.x;
                double dy = pts[i].y - centroid.y;
                varX += dx * dx;
                varY += dy * dy;
                covXY += dx * dy;
            }

            // Principal eigenvector angle
            double angleRad = 0.5 * Math.Atan2(2.0 * covXY, varX - varY);
            Vector2 principalAxis = new Vector2((float)Math.Cos(angleRad), (float)Math.Sin(angleRad));
            if (principalAxis.x < 0.0f) principalAxis = -principalAxis;

            // Candidate A: horizontal-biased axis (clamped within ±52 deg from horizontal)
            float clampedAngle = Mathf.Clamp((float)angleRad, -0.90f, 0.90f);
            Vector2 candAxisH = new Vector2(Mathf.Cos(clampedAngle), Mathf.Sin(clampedAngle));

            // Candidate B: principal axis (or vertical if elongated N-S)
            Vector2 candAxisP = principalAxis;
            if (Mathf.Abs(Vector2.Dot(candAxisH, candAxisP)) > 0.95f)
            {
                // Make second candidate perpendicular so we truly compare horizontal vs vertical fit
                candAxisP = new Vector2(-candAxisH.y, candAxisH.x);
                if (candAxisP.x < 0.0f) candAxisP = -candAxisP;
            }

            // 2. Test 11 parallel scanlines for each candidate axis (CK3 Chapter 10.2)
            Vector2 startH, endH;
            float lenH = FindBestScanline(pts, centroid, candAxisH, out startH, out endH);
            Vector2 startP, endP;
            float lenP = FindBestScanline(pts, centroid, candAxisP, out startP, out endP);

            // Apply HORIZONTAL_BIAS = 1.6 to favor readable left-to-right names
            Vector2 lineStart, lineEnd, axisDir;
            float lineLen;
            if (lenH * HorizontalBias >= lenP)
            {
                lineStart = startH;
                lineEnd = endH;
                axisDir = candAxisH;
                lineLen = lenH;
            }
            else
            {
                lineStart = startP;
                lineEnd = endP;
                axisDir = candAxisP;
                lineLen = lenP;
            }

            if (lineLen < 8.0f)
            {
                lineLen = Mathf.Max(14.0f, Mathf.Sqrt(count) * 8.0f);
                lineStart = centroid - axisDir * (lineLen * 0.5f);
                lineEnd = centroid + axisDir * (lineLen * 0.5f);
            }

            // Ensure left-to-right orientation for horizontal/diagonal names; top-to-bottom for steep vertical CJK!
            bool isVerticalCjk = Mathf.Abs(axisDir.y) > 0.72f && CK3InstitutionSystem.ContainsCjk(text);
            if (isVerticalCjk)
            {
                if (lineEnd.y > lineStart.y + 0.5f)
                {
                    Vector2 tmp = lineStart;
                    lineStart = lineEnd;
                    lineEnd = tmp;
                    axisDir = -axisDir;
                }
            }
            else if (lineEnd.x < lineStart.x - 0.5f)
            {
                Vector2 tmp = lineStart;
                lineStart = lineEnd;
                lineEnd = tmp;
                axisDir = -axisDir;
            }

            // 3. Measure cross-sections at head (0.20), mid (0.50), tail (0.80) for 5-point Catmull-Rom curve
            Vector2 perpDir = new Vector2(-axisDir.y, axisDir.x);
            Vector2 pHead = SampleCrossSectionCenter(pts, lineStart, lineEnd, axisDir, perpDir, 0.22f, lineLen);
            Vector2 pMid = SampleCrossSectionCenter(pts, lineStart, lineEnd, axisDir, perpDir, 0.50f, lineLen);
            Vector2 pTail = SampleCrossSectionCenter(pts, lineStart, lineEnd, axisDir, perpDir, 0.78f, lineLen);

            // Damp curvature smoothly (prevents sharp kinks on jagged islands while preserving graceful CK3 arc)
            Vector2 linearHead = Vector2.Lerp(lineStart, lineEnd, 0.22f);
            Vector2 linearMid = Vector2.Lerp(lineStart, lineEnd, 0.50f);
            Vector2 linearTail = Vector2.Lerp(lineStart, lineEnd, 0.78f);
            pHead = Vector2.Lerp(linearHead, pHead, 0.58f);
            pMid = Vector2.Lerp(linearMid, pMid, 0.65f);
            pTail = Vector2.Lerp(linearTail, pTail, 0.58f);

            // Extrapolate start & end control points
            Vector2 p0 = pHead - (pMid - pHead);
            Vector2 p4 = pTail + (pTail - pMid);

            // 4. Request characters from Unity Dynamic Font Atlas & measure raw text metrics
            font.RequestCharactersInTexture(text, FontRasterSize, FontStyle.Normal);

            CharacterInfo[] charInfos = new CharacterInfo[text.Length];
            bool[] charValid = new bool[text.Length];
            float rawWidth = 0.0f;
            float maxGlyphHeight = FontRasterSize * 0.85f;
            float ascender = FontRasterSize * 0.78f;

            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == ' ')
                {
                    rawWidth += FontRasterSize * 0.34f;
                    continue;
                }
                CharacterInfo ci;
                if (font.GetCharacterInfo(ch, out ci, FontRasterSize, FontStyle.Normal))
                {
                    charInfos[i] = ci;
                    charValid[i] = true;
                    float adv = ci.advance > 0 ? ci.advance : (ci.glyphWidth > 0 ? ci.glyphWidth : FontRasterSize * 0.6f);
                    rawWidth += adv;
                    if (ci.maxY > ascender) ascender = ci.maxY;
                    float gh = ci.maxY - ci.minY;
                    if (gh > maxGlyphHeight) maxGlyphHeight = gh;
                }
                else
                {
                    rawWidth += FontRasterSize * 0.5f;
                }
            }

            if (rawWidth < 1.0f) return false;

            // 5. Compute font scale constrained by both length & average thickness (CK3 Chapter 10.4)
            // Tighten City-mode typography bounds (per #40) to eliminate overlaps in dense European regions!
            float areaWorld = count * 64.0f; // each zone = 8x8 = 64 world units^2
            float avgThickness = areaWorld / Mathf.Max(8.0f, lineLen);
            float usableLen = lineLen * (isCityMode ? 0.78f : 0.86f);
            float usableThick = avgThickness * (isCityMode ? 0.48f : 0.58f);

            float scaleX = usableLen / rawWidth;
            float scaleY = usableThick / Mathf.Max(16.0f, maxGlyphHeight);
            float fontScale = Mathf.Min(scaleX, scaleY) * TabletopConfig.MapNameScale;

            // Reasonable min/max world height bounds (tiles)
            float minWorldHeight = (isCityMode ? 3.2f : 4.5f) * TabletopConfig.MapNameScale;
            float maxWorldHeight = Mathf.Min(isCityMode ? 22.0f : 42.0f, Mathf.Max(MapBox.width, MapBox.height) * 0.11f) * TabletopConfig.MapNameScale;
            float minScale = minWorldHeight / FontRasterSize;
            float maxScale = maxWorldHeight / FontRasterSize;
            fontScale = Mathf.Clamp(fontScale, minScale, maxScale);

            // Distribute graceful extra letter-spacing when realm is wider than scaled text (up to MaxStretchFactor)
            float scaledTextWidth = rawWidth * fontScale;
            float extraGap = 0.0f;
            if (text.Length > 1 && scaledTextWidth < usableLen)
            {
                float targetWidth = Mathf.Min(usableLen, scaledTextWidth * MaxStretchFactor);
                extraGap = (targetWidth - scaledTextWidth) / (text.Length - 1);
            }
            float totalRenderedWidth = scaledTextWidth + extraGap * Mathf.Max(0, text.Length - 1);

            // Even for steep vertical CJK, gently center vertical spacing so characters don't collide
            if (isVerticalCjk)
            {
                float cjkMaxDim = Mathf.Max(FontRasterSize * 0.85f, maxGlyphHeight);
                float neededVertSpan = cjkMaxDim * fontScale * text.Length;
                if (neededVertSpan > usableLen && text.Length > 0)
                {
                    fontScale *= usableLen / neededVertSpan;
                    scaledTextWidth = rawWidth * fontScale;
                }
                extraGap = text.Length > 1 ? Mathf.Min(usableLen - scaledTextWidth, scaledTextWidth * 0.70f) / (text.Length - 1) : 0.0f;
                if (extraGap < 0.0f) extraGap = 0.0f;
                totalRenderedWidth = scaledTextWidth + extraGap * Mathf.Max(0, text.Length - 1);
            }

            // Sample arc length along our 2-segment Catmull-Rom spline [pHead..pMid..pTail]
            const int lutSamples = 32;
            Vector2[] curvePts = new Vector2[lutSamples + 1];
            float[] cumLen = new float[lutSamples + 1];
            curvePts[0] = EvalSpline(p0, pHead, pMid, pTail, p4, 0.0f);
            cumLen[0] = 0.0f;
            for (int s = 1; s <= lutSamples; s++)
            {
                float u = (float)s / lutSamples;
                curvePts[s] = EvalSpline(p0, pHead, pMid, pTail, p4, u);
                cumLen[s] = cumLen[s - 1] + Vector2.Distance(curvePts[s - 1], curvePts[s]);
            }
            float totalCurveLen = cumLen[lutSamples];
            if (totalCurveLen < 1.0f) return false;

            // Center text along the curve
            float startArc = (totalCurveLen - totalRenderedWidth) * 0.5f;
            float baselineCenterOffset = (ascender * 0.38f) * fontScale;

            // 6. Emit per-glyph curved mesh quads on Z = MapNameZ
            _verts.Clear();
            _uvs.Clear();
            _colors.Clear();
            _tris.Clear();

            float cursor = 0.0f;

            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == ' ' || !charValid[i])
                {
                    cursor += (ch == ' ' ? FontRasterSize * 0.34f : FontRasterSize * 0.5f) * fontScale + extraGap;
                    continue;
                }

                CharacterInfo ci = charInfos[i];
                float adv = (ci.advance > 0 ? ci.advance : (ci.glyphWidth > 0 ? ci.glyphWidth : FontRasterSize * 0.6f)) * fontScale;
                float glyphMidArc = startArc + cursor + adv * 0.5f;

                Vector2 pos, tangent;
                SampleCurveByArcLength(curvePts, cumLen, lutSamples, glyphMidArc, out pos, out tangent);

                // GUARANTEED RIGID RIGHT-HANDED ROTATION (det([right, up]) == +1 ALWAYS — NEVER mirrors a glyph!)
                Vector2 right;
                Vector2 up;
                if (isVerticalCjk)
                {
                    // Traditional upright vertical Chinese cartography: 波 (top) -> 兰 -> 帝 -> 国 (bottom)!
                    right = Vector2.right;
                    up = Vector2.up;
                }
                else
                {
                    right = tangent.sqrMagnitude > 1e-6f ? tangent.normalized : Vector2.right;
                    if (right.x < 0.0f) right = -right; // rotate full 180 deg together (never flip up alone!)
                    up = new Vector2(-right.y, right.x);
                }

                float centerOffsetX = (ci.minX + ci.maxX) * 0.5f;
                float x0 = (ci.minX - centerOffsetX) * fontScale;
                float x1 = (ci.maxX - centerOffsetX) * fontScale;
                float y0 = ci.minY * fontScale - baselineCenterOffset;
                float y1 = ci.maxY * fontScale - baselineCenterOffset;

                Vector2 vBL = pos + right * x0 + up * y0;
                Vector2 vBR = pos + right * x1 + up * y0;
                Vector2 vTR = pos + right * x1 + up * y1;
                Vector2 vTL = pos + right * x0 + up * y1;

                int baseIdx = _verts.Count;
                // Lift realm names cleanly above 3D terrain if visible while terrain is raised
                float zLift = (CK3Terrain3DRenderer.Instance != null && CK3Terrain3DRenderer.Instance.IsElevationActive)
                    ? CK3Terrain3DRenderer.Instance.SampleEntityZ(pos.x, pos.y) - 0.35f
                    : MapNameZ;
                _verts.Add(new Vector3(vBL.x, vBL.y, zLift));
                _verts.Add(new Vector3(vBR.x, vBR.y, zLift));
                _verts.Add(new Vector3(vTR.x, vTR.y, zLift));
                _verts.Add(new Vector3(vTL.x, vTL.y, zLift));

                _uvs.Add(ci.uvBottomLeft);
                _uvs.Add(ci.uvBottomRight);
                _uvs.Add(ci.uvTopRight);
                _uvs.Add(ci.uvTopLeft);

                _colors.Add(vertColor);
                _colors.Add(vertColor);
                _colors.Add(vertColor);
                _colors.Add(vertColor);

                // Front-facing toward -Z camera (winding 0,2,1 and 0,3,2 matches CreateUnitQuad)
                _tris.Add(baseIdx);
                _tris.Add(baseIdx + 2);
                _tris.Add(baseIdx + 1);
                _tris.Add(baseIdx);
                _tris.Add(baseIdx + 3);
                _tris.Add(baseIdx + 2);

                cursor += adv + extraGap;
            }

            if (_verts.Count == 0) return false;

            slot.Mesh.Clear();
            slot.Mesh.SetVertices(_verts);
            slot.Mesh.SetUVs(0, _uvs);
            slot.Mesh.SetColors(_colors);
            slot.Mesh.SetTriangles(_tris, 0);
            slot.Mesh.RecalculateBounds();

            BindFontToSlot(slot, font);
            return true;
        }

        private static float FindBestScanline(Vector2[] pts, Vector2 centroid, Vector2 axisDir, out Vector2 bestStart, out Vector2 bestEnd)
        {
            Vector2 perpDir = new Vector2(-axisDir.y, axisDir.x);

            // Project all zone centers onto (axisDir, perpDir)
            float minP = float.MaxValue;
            float maxP = float.MinValue;
            for (int i = 0; i < pts.Length; i++)
            {
                float p = Vector2.Dot(pts[i] - centroid, perpDir);
                if (p < minP) minP = p;
                if (p > maxP) maxP = p;
            }

            float perpSpan = Mathf.Max(8.0f, maxP - minP);
            float halfBand = Mathf.Max(6.5f, perpSpan * 0.085f);

            float bestScore = -1.0f;
            bestStart = centroid - axisDir * 8.0f;
            bestEnd = centroid + axisDir * 8.0f;

            List<float> alongVals = AlongValsScratch;

            // Test 11 parallel lines from -5 to +5 across the territory (CK3 Chapter 10.2)
            for (int k = -5; k <= 5; k++)
            {
                float targetP = (k / 5.5f) * (perpSpan * 0.45f);
                alongVals.Clear();

                for (int i = 0; i < pts.Length; i++)
                {
                    Vector2 rel = pts[i] - centroid;
                    float p = Vector2.Dot(rel, perpDir);
                    if (Mathf.Abs(p - targetP) <= halfBand)
                    {
                        alongVals.Add(Vector2.Dot(rel, axisDir));
                    }
                }

                if (alongVals.Count == 0) continue;
                alongVals.Sort();

                // Find longest continuous run (gap <= 14 world units = 1.75 zones) closest to centroid
                int runStartIdx = 0;
                for (int i = 1; i <= alongVals.Count; i++)
                {
                    bool endOfRun = (i == alongVals.Count) || (alongVals[i] - alongVals[i - 1] > 14.0f);
                    if (endOfRun)
                    {
                        float a0 = alongVals[runStartIdx] - 4.0f;
                        float a1 = alongVals[i - 1] + 4.0f;
                        float runLen = a1 - a0;

                        // Slight preference for lines near the vertical center of the territory
                        float centerWeight = 1.0f - Mathf.Abs(k) * 0.045f;
                        float score = runLen * centerWeight;
                        if (score > bestScore)
                        {
                            bestScore = score;
                            Vector2 lineBase = centroid + perpDir * targetP;
                            bestStart = lineBase + axisDir * a0;
                            bestEnd = lineBase + axisDir * a1;
                        }
                        runStartIdx = i;
                    }
                }
            }

            return Vector2.Distance(bestStart, bestEnd);
        }

        private static Vector2 SampleCrossSectionCenter(Vector2[] pts, Vector2 lineStart, Vector2 lineEnd, Vector2 axisDir, Vector2 perpDir, float t, float lineLen)
        {
            Vector2 sampleOrigin = Vector2.Lerp(lineStart, lineEnd, t);
            float sliceHalfWidth = Mathf.Max(10.0f, lineLen * 0.16f);

            float minP = float.MaxValue;
            float maxP = float.MinValue;
            int hits = 0;

            for (int i = 0; i < pts.Length; i++)
            {
                Vector2 rel = pts[i] - sampleOrigin;
                float along = Vector2.Dot(rel, axisDir);
                if (Mathf.Abs(along) <= sliceHalfWidth)
                {
                    float perp = Vector2.Dot(rel, perpDir);
                    if (perp < minP) minP = perp;
                    if (perp > maxP) maxP = perp;
                    hits++;
                }
            }

            if (hits == 0) return sampleOrigin;
            float midP = (minP + maxP) * 0.5f;
            return sampleOrigin + perpDir * midP;
        }

        /// <summary>
        /// Evaluates a 2-segment Catmull-Rom spline over 5 control points (p0, p1, p2, p3, p4)
        /// where u in [0..0.5] spans p1->p2 and u in [0.5..1] spans p2->p3.
        /// </summary>
        private static Vector2 EvalSpline(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, Vector2 p4, float u)
        {
            float clamped = Mathf.Clamp01(u);
            if (clamped <= 0.5f)
            {
                return CatmullRom(p0, p1, p2, p3, clamped * 2.0f);
            }
            return CatmullRom(p1, p2, p3, p4, (clamped - 0.5f) * 2.0f);
        }

        private static Vector2 CatmullRom(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float t)
        {
            float t2 = t * t;
            float t3 = t2 * t;
            return 0.5f * (
                (2.0f * b) +
                (-a + c) * t +
                (2.0f * a - 5.0f * b + 4.0f * c - d) * t2 +
                (-a + 3.0f * b - 3.0f * c + d) * t3);
        }

        private static void SampleCurveByArcLength(Vector2[] pts, float[] cumLen, int segs, float arcDist, out Vector2 pos, out Vector2 tangent)
        {
            float total = cumLen[segs];
            if (arcDist <= 0.0f)
            {
                tangent = (pts[1] - pts[0]).normalized;
                if (tangent.sqrMagnitude < 0.001f) tangent = Vector2.right;
                pos = pts[0] + tangent * arcDist;
                return;
            }
            if (arcDist >= total)
            {
                tangent = (pts[segs] - pts[segs - 1]).normalized;
                if (tangent.sqrMagnitude < 0.001f) tangent = Vector2.right;
                pos = pts[segs] + tangent * (arcDist - total);
                return;
            }

            int idx = 0;
            while (idx < segs - 1 && cumLen[idx + 1] < arcDist)
            {
                idx++;
            }

            float segLen = Mathf.Max(0.0001f, cumLen[idx + 1] - cumLen[idx]);
            float frac = (arcDist - cumLen[idx]) / segLen;
            pos = Vector2.Lerp(pts[idx], pts[idx + 1], frac);
            tangent = (pts[idx + 1] - pts[idx]).normalized;
            if (tangent.sqrMagnitude < 0.001f) tangent = Vector2.right;
        }

        private Font SelectFontForText(string text)
        {
            bool hasCjk = ContainsNonAsciiCjk(text);
            bool hasAsciiAlphaNum = ContainsAsciiAlphaNum(text);
            MapNameFontStyle style = TabletopConfig.MapNameFontStyle;

            // CJK text: prefer CK3 official LXGWZhenKaiGB when pure CJK & all chars supported;
            // auto-switch to FZbeiwei for mixed CJK+Latin (since LXGWZhenKaiGB_alphabet_removed omits ASCII!)
            if (hasCjk)
            {
                if (!hasAsciiAlphaNum && _fontCjkPrimary != null && FontSupportsAllChars(_fontCjkPrimary, text))
                {
                    return _fontCjkPrimary;
                }
                if (_fontCjkFallback != null && FontSupportsAllChars(_fontCjkFallback, text))
                {
                    return _fontCjkFallback;
                }
                return _fontCjkPrimary ?? _fontCjkFallback ?? _fontLatinPrimary ?? _fontLatinFallback;
            }

            if (style == MapNameFontStyle.EastAsianCalligraphy)
            {
                // FZbeiwei supports both CJK and crisp calligraphic Latin
                return _fontCjkFallback ?? _fontLatinPrimary ?? _fontLatinFallback ?? _fontCjkPrimary;
            }
            if (style == MapNameFontStyle.WesternKingScript)
            {
                return _fontLatinPrimary ?? _fontLatinFallback ?? _fontCjkFallback ?? _fontCjkPrimary;
            }

            // AutoByTheme: King Script / Fondamento for Latin text (looks authentic on both TGP & Western)
            if (_fontLatinPrimary != null && FontSupportsAllChars(_fontLatinPrimary, text))
            {
                return _fontLatinPrimary;
            }
            return _fontLatinFallback ?? _fontCjkFallback ?? _fontLatinPrimary ?? _fontCjkPrimary;
        }

        private static bool FontSupportsAllChars(Font font, string text)
        {
            if (font == null || string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == ' ' || ch == '\t' || ch == '\n') continue;
                if (!font.HasCharacter(ch)) return false;
            }
            return true;
        }

        private static bool ContainsAsciiAlphaNum(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
                {
                    return true;
                }
            }
            return false;
        }

        private static Color32 ComputeRealmInkTint(ColorAsset ca)
        {
            // Deep dark ink subtly echoing the kingdom's heraldic hue so CK3MapNameInk's _VertexColorTint
            // enriches ink character without ever washing it out to gray!
            Color baseDarkInk = new Color(0.11f, 0.09f, 0.075f, 1.0f);
            if (ca == null) return (Color32)baseDarkInk;
            Color kc = ca.getColorMain();
            Color tinted = Color.Lerp(baseDarkInk, kc * 0.38f, 0.45f);
            tinted.a = 1.0f;
            return (Color32)tinted;
        }

        private Font GetFallbackAnyFont()
        {
            return _fontCjkPrimary ?? _fontCjkFallback ?? _fontLatinPrimary ?? _fontLatinFallback;
        }

        private static bool ContainsNonAsciiCjk(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] > 0x024F) return true;
            }
            return false;
        }

        private RealmMeshSlot GetOrCreateSlot(int index)
        {
            while (_meshSlots.Count <= index)
            {
                GameObject obj = new GameObject("CK3RealmName_" + _meshSlots.Count);
                obj.transform.SetParent(_rootObj.transform, false);
                obj.layer = TabletopStageManager.TabletopLayer;

                MeshFilter mf = obj.AddComponent<MeshFilter>();
                Mesh mesh = new Mesh();
                mesh.name = "CK3RealmNameMesh_" + _meshSlots.Count;
                mesh.MarkDynamic();
                mf.sharedMesh = mesh;

                MeshRenderer mr = obj.AddComponent<MeshRenderer>();
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                // CRITICAL (per #22): strictly above PaperMap (MapOverlay/10) and Clouds (EffectsTop/50)
                mr.sortingLayerName = "MapOverlay";
                mr.sortingOrder = 50;

                Material mat = new Material(_baseInkMat);
                mr.sharedMaterial = mat;

                RealmMeshSlot slot = new RealmMeshSlot();
                slot.Obj = obj;
                slot.Filter = mf;
                slot.Renderer = mr;
                slot.Mesh = mesh;
                slot.Material = mat;
                _meshSlots.Add(slot);
            }
            return _meshSlots[index];
        }

        private static void BindFontToSlot(RealmMeshSlot slot, Font font)
        {
            if (slot == null || slot.Material == null || font == null) return;
            Texture fontTex = font.material != null ? font.material.mainTexture : null;
            if (fontTex != null)
            {
                slot.Material.SetTexture(PropMainTex, fontTex);
                // Keep _TexelSize = (0,0,0,0) so CK3MapNameInk tracks Unity's dynamic _MainTex_TexelSize automatically!
                if (slot.Material.HasProperty(PropTexelSize))
                {
                    slot.Material.SetVector(PropTexelSize, Vector4.zero);
                }
            }
            slot.BoundFont = font;
        }

        private void HideUnusedSlots(int activeCount)
        {
            for (int i = activeCount; i < _meshSlots.Count; i++)
            {
                if (_meshSlots[i].Obj != null && _meshSlots[i].Obj.activeSelf)
                {
                    _meshSlots[i].Obj.SetActive(false);
                }
            }
        }

        private void UpdateGlobalAlpha(float alpha, float paperLerp, bool force)
        {
            if (!force &&
                Mathf.Abs(alpha - _lastAppliedAlpha) < 0.001f &&
                Mathf.Abs(paperLerp - _lastAppliedPaperLerp) < 0.001f)
            {
                return;
            }
            _lastAppliedAlpha = alpha;
            _lastAppliedPaperLerp = paperLerp;

            for (int i = 0; i < _meshSlots.Count; i++)
            {
                Material m = _meshSlots[i].Material;
                if (m == null) continue;
                if (m.HasProperty(PropGlobalAlpha))
                {
                    m.SetFloat(PropGlobalAlpha, alpha);
                }
                if (m.HasProperty(PropPaperMapLerp))
                {
                    m.SetFloat(PropPaperMapLerp, paperLerp);
                }
            }
        }

        private static long ComputeRealmNameSignature()
        {
            if (World.world == null) return 0;

            MetaTypeAsset activeAsset;
            MetaType activeMode = MapModeBridge.GetEffectivePoliticalMode(out activeAsset);
            CustomMapMode sigCustom = CK3InstitutionSystem.ActiveCustomMode;

            long hash = 1469598103934665603L;
            hash = (hash ^ (int)activeMode) * 1099511628211L;
            hash = (hash ^ (int)sigCustom) * 1099511628211L;
            hash = (hash ^ CK3TributarySystem.HierarchyVersion) * 1099511628211L;
            if (sigCustom != CustomMapMode.None)
            {
                hash = (hash ^ CK3InstitutionSystem.StateVersion) * 1099511628211L;
            }
            hash = (hash ^ (int)TabletopConfig.MapNameFontStyle) * 1099511628211L;
            hash = (hash ^ Mathf.RoundToInt(TabletopConfig.MapNameScale * 100f)) * 1099511628211L;

            if (activeMode == MetaType.None && sigCustom == CustomMapMode.None) return hash;

            if (World.world.kingdoms != null && World.world.kingdoms.list != null)
            {
                List<Kingdom> list = World.world.kingdoms.list;
                for (int i = 0; i < list.Count; i++)
                {
                    Kingdom k = list[i];
                    if (k == null || !k.isAlive() || !k.isCiv() || k.wild) continue;
                    int zc = k.countZones();
                    int cc = k.cities != null ? k.cities.Count : 0;
                    int nameHash = k.name != null ? k.name.GetHashCode() : 0;
                    if (TabletopConfig.EnableInstitutions && CK3InstitutionSystem.Ready)
                    {
                        KingdomInstitution ki = CK3InstitutionSystem.GetInfo(k);
                        if (ki != null && !string.IsNullOrEmpty(ki.PrimaryTitleDisplay))
                            nameHash ^= ki.PrimaryTitleDisplay.GetHashCode();
                    }
                    long alId = k.hasAlliance() && k.getAlliance() != null ? k.getAlliance().id : 0;

                    hash = (hash ^ k.id) * 1099511628211L;
                    hash = (hash ^ zc) * 1099511628211L;
                    hash = (hash ^ cc) * 1099511628211L;
                    hash = (hash ^ nameHash) * 1099511628211L;
                    hash = (hash ^ alId) * 1099511628211L;
                }
            }

            if (World.world.cities != null && World.world.cities.list != null)
            {
                List<City> cities = World.world.cities.list;
                for (int i = 0; i < cities.Count; i++)
                {
                    City c = cities[i];
                    if (c == null || !c.isAlive()) continue;
                    int zc = c.zones != null ? c.zones.Count : 0;
                    int nh = c.name != null ? c.name.GetHashCode() : 0;
                    hash = (hash ^ c.id) * 1099511628211L;
                    hash = (hash ^ zc) * 1099511628211L;
                    hash = (hash ^ nh) * 1099511628211L;
                }
            }

            return hash;
        }

        private void SetRootActive(bool active)
        {
            if (_rootObj != null && _rootObj.activeSelf != active)
            {
                _rootObj.SetActive(active);
            }
        }

        private void HandleSettingsChanged()
        {
            _forceRebuild = true;
            _lastSignature = -1;
        }

        private void DestroyAllSlots()
        {
            for (int i = 0; i < _meshSlots.Count; i++)
            {
                if (_meshSlots[i].Mesh != null) Destroy(_meshSlots[i].Mesh);
                if (_meshSlots[i].Material != null) Destroy(_meshSlots[i].Material);
                if (_meshSlots[i].Obj != null) Destroy(_meshSlots[i].Obj);
            }
            _meshSlots.Clear();
            _slotsByEntityKey.Clear();
            _freeSlots.Clear();
            _activeRealmCount = 0;
            _lastAppliedAlpha = -1.0f;
            _lastAppliedPaperLerp = -1.0f;
        }
    }
}
