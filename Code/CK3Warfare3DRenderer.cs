using System;
using System.Collections.Generic;
using UnityEngine;

namespace CK3TabletopMod
{
    /// <summary>
    /// Tier 4 Plan D (3D Army Banners, 8 Siege Engines, March Arrows, Occupation Stripes, Battle Smoke & Crows)
    /// + Plan F (Paper Map Antique Compass Rose & Sea Monster Ocean Decor).
    /// Zero-GC instanced rendering; gracefully degrades any missing asset.
    /// </summary>
    public class CK3Warfare3DRenderer : MonoBehaviour
    {
        public static CK3Warfare3DRenderer Instance { get; private set; }

        public const int WarfareProtoCount = 11;
        public const int ProtoBannerWest = 0;
        public const int ProtoBannerEast = 1;
        public const int ProtoMarchArrow = 2;
        public const int ProtoSiegeTgpBallista = 3;
        public const int ProtoSiegeTgpCannon = 4;
        public const int ProtoSiegeTgpLadder = 5;
        public const int ProtoSiegeTgpTower = 6;
        public const int ProtoSiegeWestOnager = 7;
        public const int ProtoSiegeWestMangonel = 8;
        public const int ProtoSiegeWestTrebuchet = 9;
        public const int ProtoSiegeWestBombard = 10;

        private const int MaxBatchSize = 1023;
        private static readonly Quaternion UprightBaseRot = Quaternion.Euler(-90.0f, 0.0f, 0.0f);

        private static readonly string[] WarfareProtoIds = new string[]
        {
            "CK3Army_Banner_West",
            "CK3Army_Banner_East",
            "CK3Army_MarchArrow",
            "CK3Siege_TGP_Ballista",
            "CK3Siege_TGP_Cannon",
            "CK3Siege_TGP_CloudLadder",
            "CK3Siege_TGP_SiegeTower",
            "CK3Siege_West_Onager",
            "CK3Siege_West_Mangonel",
            "CK3Siege_West_Trebuchet",
            "CK3Siege_West_Bombard"
        };

        public struct VisibleArmyMarker
        {
            public long ArmyId;
            public long KingdomId;
            public string KingdomName;
            public int UnitCount;
            public Vector3 WorldPos;
            internal RiderClearance Saddle;
            public Color KingdomColor;
            public bool IsPlayerOwned;
            public bool IsPlayerEnemy;
            public bool IsSelected;
            public bool HasOrder;
        }

        private class MeshPart
        {
            public Mesh Mesh;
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
            public bool Valid { get { return Parts.Count > 0; } }
        }

        private struct OceanDecorSpot
        {
            public float WorldX;
            public float WorldY;
            public float Size;
            public bool IsCompass;
        }

        private readonly MeshPrototype[] _protos = new MeshPrototype[WarfareProtoCount];
        private readonly List<Matrix4x4>[] _batchM = new List<Matrix4x4>[WarfareProtoCount];
        private readonly List<Vector4>[] _batchC = new List<Vector4>[WarfareProtoCount];
        private readonly List<float>[] _batchG = new List<float>[WarfareProtoCount];
        private readonly Matrix4x4[] _uploadM = new Matrix4x4[MaxBatchSize];
        private readonly Vector4[] _uploadC = new Vector4[MaxBatchSize];
        private readonly float[] _uploadG = new float[MaxBatchSize];
        private MaterialPropertyBlock _mpb;
        internal readonly CK3OccupationFront Front = new CK3OccupationFront();

        internal static bool OwnsCaptureZones
        {
            get
            {
                var view=TabletopCameraController.Instance;
                var paper=PaperMapRenderer.Instance;
                return Instance!=null && Instance.isActiveAndEnabled && Instance.Front.Available &&
                    TabletopConfig.Enabled && TabletopConfig.EnableCK3Warfare3D && !CK3NativeEngine.IsActive &&
                    !Config.worldLoading && !SmoothLoader.isLoading() && World.world!=null &&
                    World.world.camera!=null && view!=null && view.IsPerspectiveActive &&
                    !view.IsYieldingToExternalCamera && paper!=null && paper.SmoothElevBytes!=null &&
                    paper.TexWidth==MapBox.width && paper.TexHeight==MapBox.height;
            }
        }

        public readonly List<VisibleArmyMarker> VisibleArmies = new List<VisibleArmyMarker>(64);
        private readonly List<Vector2> _battlePointsScratch = new List<Vector2>(32);
        private readonly List<OceanDecorSpot> _oceanDecorSpots = new List<OceanDecorSpot>(4);
        private int _decorTerrainVersion = -1;
        private int _decorMapW;
        private int _decorMapH;

        // Shared unit quad + lightweight unlit transparent materials for rings, smoke, crows, occupation stripes & paper decor
        private Mesh _quadMesh;
        private Material _ringMat;
        private Material _smokeMat;
        private Material _crowMat;
        private Material _compassMat;
        private Material _monsterMat;
        private Texture2D _fallbackRingTex;
        private Texture2D _fallbackSmokeTex;
        private bool _materialsBuilt;

        private bool _assetsLoaded;
        private int _loadedWarfareProtoCount;
        private int _lastRenderedArmyCount;
        private int _lastRenderedSiegeCount;
        private int _lastActiveBattleCount;
        private float _currentFadeAlpha = 1.0f;

        private static readonly int PropKingColor = Shader.PropertyToID("_KingColor");
        private static readonly int PropInstanceColor = Shader.PropertyToID("_InstanceColor");
        private static readonly int PropSelectGlow = Shader.PropertyToID("_SelectGlow");
        private static readonly int PropFadeAlpha = Shader.PropertyToID("_FadeAlpha");
        private static readonly int PropGlobalOpacity = Shader.PropertyToID("_GlobalOpacity");
        private static readonly int PropBrightness = Shader.PropertyToID("_Brightness");
        private static readonly int PropWarmth = Shader.PropertyToID("_Warmth");
        private static readonly int PropColor = Shader.PropertyToID("_Color");
        private static readonly int PropMainTexSt = Shader.PropertyToID("_MainTex_ST");

        public int LoadedWarfareProtoCount { get { return _loadedWarfareProtoCount; } }
        public int LastRenderedArmyCount { get { return _lastRenderedArmyCount; } }
        public int LastRenderedSiegeCount { get { return _lastRenderedSiegeCount; } }
        public int LastActiveBattleCount { get { return _lastActiveBattleCount; } }

        private void Awake()
        {
            Instance = this;
            _mpb = new MaterialPropertyBlock();
            for (int i = 0; i < WarfareProtoCount; i++)
            {
                _protos[i] = new MeshPrototype();
                _batchM[i] = new List<Matrix4x4>(32);
                _batchC[i] = new List<Vector4>(32);
                _batchG[i] = new List<float>(32);
            }
            BuildQuadMesh();
            Front.Initialize();
        }

        private void OnDisable()
        {
            Front.Clear();
        }

        private void OnDestroy()
        {
            for (int i = 0; i < WarfareProtoCount; i++)
            {
                if (_protos[i] == null) continue;
                for (int k = 0; k < _protos[i].Parts.Count; k++)
                {
                    if (_protos[i].Parts[k].Material != null) Destroy(_protos[i].Parts[k].Material);
                }
                _protos[i].Parts.Clear();
            }
            if (_quadMesh != null) Destroy(_quadMesh);
            DestroyMat(ref _ringMat);
            DestroyMat(ref _smokeMat);
            DestroyMat(ref _crowMat);
            Front.Clear(true);
            DestroyMat(ref _compassMat);
            DestroyMat(ref _monsterMat);
            DestroyTex(ref _fallbackRingTex);
            DestroyTex(ref _fallbackSmokeTex);
            if (Instance == this) Instance = null;
        }

        public void OnWorldCleared()
        {
            VisibleArmies.Clear();
            _oceanDecorSpots.Clear();
            Front.Clear();
            _decorTerrainVersion = -1;
            _decorMapW = 0;
            _decorMapH = 0;
            _lastRenderedArmyCount = 0;
            _lastRenderedSiegeCount = 0;
            _lastActiveBattleCount = 0;
        }

        private void EnsureAssetsLoaded()
        {
            if (!_assetsLoaded)
            {
                TabletopStageManager stage = TabletopStageManager.Instance;
                if (stage == null || !stage.IsBundleLoaded) return;

                TabletopMetricsSet metrics = stage.Metrics;
                _loadedWarfareProtoCount = 0;
                for (int i = 0; i < WarfareProtoCount; i++)
                {
                    PropMeshAssetInfo info = null;
                    if (metrics != null && metrics.warfareAssets != null)
                    {
                        metrics.warfareAssets.TryGetValue(WarfareProtoIds[i], out info);
                    }
                    if (LoadPrototype(stage, WarfareProtoIds[i], info, _protos[i]))
                    {
                        _loadedWarfareProtoCount++;
                    }
                }
                _assetsLoaded = true;
                Debug.Log(string.Format("[CK3TabletopMod] Loaded Tier 4 3D Warfare Prototypes: {0}/{1}",
                    _loadedWarfareProtoCount, WarfareProtoCount));
            }

            if (!_materialsBuilt)
            {
                BuildOverlayMaterials();
            }
        }

        private void LateUpdate()
        {
            VisibleArmies.Clear();
            if (!OwnsCaptureZones) Front.Clear();
            _lastRenderedArmyCount = 0;
            _lastRenderedSiegeCount = 0;
            _lastActiveBattleCount = 0;

            if (CK3NativeEngine.IsActive || SmoothLoader.isLoading() || World.world == null || MapBox.width <= 0 || MapBox.height <= 0) return;
            if (!TabletopConfig.Enabled) return;

            TabletopCameraController camCtrl = TabletopCameraController.Instance;
            if (camCtrl == null || !camCtrl.IsPerspectiveActive || camCtrl.IsYieldingToExternalCamera) return;
            Camera cam = World.world.camera;
            if (cam == null) return;

            EnsureAssetsLoaded();

            float paperLerp = PaperMapRenderer.Instance != null ? PaperMapRenderer.Instance.CurrentPaperLerp : 0.0f;

            // 1. Plan F: Paper Map Antique Ocean Decor (Compass Rose & Sea Monster when paperLerp > 0.55)
            if (TabletopConfig.EnablePaperMapDecor && paperLerp > 0.55f)
            {
                EnsureOceanDecorSpots();
                RenderPaperOceanDecor(cam, paperLerp);
            }

            if (!TabletopConfig.EnableCK3Warfare3D) return;

            // Smooth fade for 3D warfare props (remains visible further out than tiny trees so players can command armies!)
            float tFade = Mathf.InverseLerp(0.72f, 0.96f, paperLerp);
            _currentFadeAlpha = 1.0f - (tFade * tFade * (3.0f - 2.0f * tFade));
            UpdateWarfareUniforms();

            for (int p = 0; p < WarfareProtoCount; p++)
            {
                _batchM[p].Clear();
                _batchC[p].Clear();
                _batchG[p].Clear();
            }

            Rect vis = World.world.move_camera != null
                ? World.world.move_camera._visible_bounds
                : new Rect(0f, 0f, MapBox.width, MapBox.height);
            float minX = vis.xMin - 18f;
            float maxX = vis.xMax + 18f;
            float minY = vis.yMin - 18f;
            float maxY = vis.yMax + 18f;

            CK3Terrain3DRenderer t3d = CK3Terrain3DRenderer.Instance;
            float time = Time.time;

            // 2. 3D Army Banners + March Arrows + Clickable Marker Collection
            CollectAndQueueArmies(cam, t3d, minX, maxX, minY, maxY, time);

            // 3. Siege engines, occupation fronts and battle effects.
            CollectAndQueueSiegesAndBattles(cam, t3d, minX, maxX, minY, maxY, time);

            // 4. Flush all GPU-instanced warfare batches
            if (_currentFadeAlpha > 0.02f)
            {
                for (int p = 0; p < WarfareProtoCount; p++)
                {
                    if (_protos[p].Valid && _batchM[p].Count > 0)
                    {
                        SubmitPrototype(_protos[p], _batchM[p], _batchC[p], _batchG[p], cam);
                    }
                }
            }
        }

        // The capture animation can outlive its attacker. Dispose clears
        // both data and asset, and the army can still point to that object.
        // Draw the existing neutral palette until there is a live owner.
        internal static Kingdom VisibleRealm(Kingdom realm)
        {
            return realm != null && realm.data != null && realm.asset != null && realm.isAlive() ? realm : null;
        }

        private void CollectAndQueueArmies(Camera cam, CK3Terrain3DRenderer t3d, float minX, float maxX, float minY, float maxY, float time)
        {
            if (World.world.armies == null || World.world.armies.list == null) return;
            List<Army> armies = World.world.armies.list;
            Kingdom playerK = VisibleRealm(CK3LordPlaySystem.GetPlayerKingdom());
            long selArmyId = CK3LordPlaySystem.SelectedArmyId;
            float scaleMul = Mathf.Lerp(1.0f, TabletopConfig.Building3DScale, 0.35f);

            for (int i = 0; i < armies.Count; i++)
            {
                Army a = armies[i];
                if (a == null || a.data == null || !a.isAlive() || a.units == null || a.units.Count == 0) continue;

                Actor rep = a.getCaptain();
                if (rep == null || !rep.isAlive() || rep.isRekt())
                {
                    rep = null;
                    for (int u = 0; u < a.units.Count; u++)
                    {
                        if (a.units[u] != null && a.units[u].isAlive() && !a.units[u].isRekt())
                        {
                            rep = a.units[u];
                            break;
                        }
                    }
                }
                if (rep == null) continue;

                Vector3 p2 = rep.cur_transform_position;
                bool inView = p2.x >= minX && p2.x <= maxX && p2.y >= minY && p2.y <= maxY;
                if (!inView && playerK == null) continue;
                Kingdom k = VisibleRealm(a.getKingdom());
                bool isOwned = playerK != null && k == playerK;
                bool isSelected = isOwned && a.id == selArmyId;

                ArmyOrderState ord = default(ArmyOrderState);
                bool hasOrder = isOwned && CK3LordPlaySystem.TryGetArmyOrder(a.id, out ord);

                if (inView)
                {
                    float gz = t3d != null ? t3d.SampleEntityZ(p2.x, p2.y) : TabletopStageManager.MapPlaneZ;
                    Vector3 worldPos = new Vector3(p2.x, p2.y, gz);
                    // Tighten the selected banner only while the army is
                    // forming up in close view. Its pole stays at the same
                    // displayed foot as the captain on a steep hillside.
                    float detail = isSelected && CK3LordPlayUI.Instance != null
                        ? CK3LordPlayUI.Instance.RallyDetail(cam, a, rep, ref worldPos) : 0f;
                    Color kc = k?.getColor()?.getColorMain() ?? Color.white;
                    bool isEnemy = playerK != null && k != null && playerK.isEnemy(k);
                    // Do not displace a selection ring, order origin or actor.
                    // Only the pole moves, on the camera's horizontal axis.
                    Vector3 standard = worldPos;
                    RiderClearance saddle = default(RiderClearance);
                    if (CK3Cavalry.IsMounted(rep))
                    {
                        var foot = cam.WorldToScreenPoint(worldPos);
                        if (foot.z > .1f)
                        {
                            var lateral = cam.transform.right;
                            lateral.z = 0;
                            lateral.Normalize();
                            float cell = Mathf.Abs(cam.WorldToScreenPoint(worldPos + lateral).x - foot.x);
                            saddle = RiderClearance.Project(foot.x, Screen.height - foot.y, cell, Screen.width);
                            if (saddle.Active)
                            {
                                standard += lateral * saddle.Shift;
                                if (t3d != null)
                                    standard.z = t3d.SampleEntityZ(standard.x, standard.y);
                            }
                        }
                    }
                    VisibleArmies.Add(new VisibleArmyMarker
                    {
                        ArmyId = a.id,
                        KingdomId = k != null ? k.id : -1,
                        KingdomName = k != null ? k.name : string.Empty,
                        UnitCount = a.units.Count,
                        WorldPos = worldPos,
                        Saddle = saddle,
                        KingdomColor = kc,
                        IsPlayerOwned = isOwned,
                        IsPlayerEnemy = isEnemy,
                        IsSelected = isSelected,
                        HasOrder = hasOrder
                    });

                    // Queue 3D Army Banner
                    int arch = CK3InstitutionSystem.GetKingdomArchStyle(k);
                    bool useEast = arch == CK3InstitutionSystem.ArchEastAsia ||
                                   arch == CK3InstitutionSystem.ArchJapanese ||
                                   arch == CK3InstitutionSystem.ArchSEAsia;
                    int bp = useEast ? ProtoBannerEast : ProtoBannerWest;
                    if (!_protos[bp].Valid) bp = useEast ? ProtoBannerWest : ProtoBannerEast;

                    if (_protos[bp].Valid)
                    {
                        float pulse = isSelected ? (1.25f + Mathf.Sin(time * 4.5f) * 0.08f) : 1.0f;
                        float bannerScale = 1.65f * scaleMul * pulse * (1f - .54f * Mathf.Max(detail, .68f * saddle.Detail));
                        float yaw = Mathf.Sin(time * 1.4f + (a.id & 63L)) * 6.0f;
                        Matrix4x4 m = Matrix4x4.TRS(
                            standard + new Vector3(0f, 0f, 0.05f),
                            UprightBaseRot * Quaternion.Euler(0.0f, yaw, 0.0f),
                            new Vector3(bannerScale, bannerScale, bannerScale));
                        Color col = isSelected ? Color.Lerp(kc, new Color(1.0f, 0.88f, 0.35f, 1.0f), 0.42f) : Color.Lerp(kc, Color.white, 0.15f);
                        _batchM[bp].Add(m);
                        _batchC[bp].Add(new Vector4(col.r, col.g, col.b, 1.0f));
                        _batchG[bp].Add(isSelected ? 1.0f : 0.0f);
                        _lastRenderedArmyCount++;
                    }

                    // Glowing golden ground ring under selected army
                    if (isSelected && _ringMat != null && _quadMesh != null)
                    {
                        float rSize = (4.6f + Mathf.Sin(time * 4.0f) * 0.35f) * (1f - .62f * detail);
                        var halo = worldPos + new Vector3(0f, 0f, -0.14f);
                        if (detail > 0f && CK3Terrain3DRenderer.FastElevationActive &&
                            CK3Terrain3DRenderer.SpriteSurface != null)
                        {
                            // A flat quad at the old tile height can disappear
                            // inside the uphill half of the selection ring.
                            float r = rSize * .5f;
                            float h = CK3Terrain3DRenderer.SpriteSurface.Top(
                                p2.x - r, p2.y - r, p2.x + r, p2.y + r);
                            float limit = TabletopStageManager.MapPlaneZ - .14f -
                                h * CK3Terrain3DRenderer.FastHeightMul;
                            if (halo.z > limit)
                            {
                                // Slide towards the camera along the viewing
                                // ray to keep the projected centre at his feet.
                                Vector3 ray = cam.orthographic ? cam.transform.forward :
                                    (halo - cam.transform.position).normalized;
                                if (ray.z > .12f)
                                    halo += ray * ((limit - halo.z) * detail / ray.z);
                            }
                        }
                        Matrix4x4 rm = Matrix4x4.TRS(
                            halo,
                            Quaternion.identity,
                            new Vector3(rSize, rSize, 1.0f));
                        _mpb.Clear();
                        _mpb.SetColor(PropColor, new Color(1.0f, 0.85f, 0.30f, 0.88f * _currentFadeAlpha));
                        Graphics.DrawMesh(_quadMesh, rm, _ringMat, TabletopStageManager.TabletopLayer, cam, 0, _mpb, false, false);
                    }
                }

                // Queue 3D Golden March Arrows along player's ordered route (even if start/end partially outside view)
                if (hasOrder && _protos[ProtoMarchArrow].Valid)
                {
                    QueueMarchArrows(t3d, p2.x, p2.y, ord.TargetX + 0.5f, ord.TargetY + 0.5f, time, isSelected);
                }
            }
        }

        private void QueueMarchArrows(CK3Terrain3DRenderer t3d, float x0, float y0, float x1, float y1, float time, bool selected)
        {
            float dx = x1 - x0;
            float dy = y1 - y0;
            float dist = Mathf.Sqrt(dx * dx + dy * dy);
            if (dist < 3.0f) return;

            float angleDeg = Mathf.Atan2(dy, dx) * Mathf.Rad2Deg;
            // UprightBaseRot * Euler(0, -angleDeg, 0) maps local +X exactly onto WorldBox (cos(a), sin(a), 0)!
            Quaternion rot = UprightBaseRot * Quaternion.Euler(0.0f, -angleDeg, 0.0f);

            int steps = Mathf.Clamp(Mathf.FloorToInt(dist / 6.5f), 2, 14);
            float phase = (time * 0.85f) % 1.0f;
            Vector4 goldCol = selected
                ? new Vector4(1.0f, 0.86f, 0.28f, 1.0f)
                : new Vector4(0.95f, 0.72f, 0.22f, 0.85f);

            for (int s = 0; s < steps; s++)
            {
                float t = (s + phase) / steps;
                if (t <= 0.05f || t >= 0.98f) continue;
                float wx = x0 + dx * t;
                float wy = y0 + dy * t;
                float gz = t3d != null ? t3d.SampleEntityZ(wx, wy) : TabletopStageManager.MapPlaneZ;
                float sc = selected ? 2.4f : 1.9f;
                Matrix4x4 m = Matrix4x4.TRS(new Vector3(wx, wy, gz - 0.25f), rot, new Vector3(sc, sc, sc));
                _batchM[ProtoMarchArrow].Add(m);
                _batchC[ProtoMarchArrow].Add(goldCol);
                _batchG[ProtoMarchArrow].Add(selected ? 0.9f : 0.45f);
            }
        }

        private void CollectAndQueueSiegesAndBattles(Camera cam, CK3Terrain3DRenderer t3d, float minX, float maxX, float minY, float maxY, float time)
        {
            _battlePointsScratch.Clear();

            // The terrain and paper share one dynamic front, under the names.
            Front.Begin(OwnsCaptureZones,t3d);
            if (World.world.cities != null && World.world.cities.list != null)
            {
                List<City> cities = World.world.cities.list;
                float scaleMul = Mathf.Lerp(1.0f, TabletopConfig.Building3DScale, 0.35f);

                for (int i = 0; i < cities.Count; i++)
                {
                    City c = cities[i];
                    if (CK3MapReplaySystem.IsReplaying || !CK3OccupationFront.Inspect(c,out var claim)) continue;
                    Front.Draw(cam,t3d,c,claim,minX,maxX,minY,maxY);
                    if (claim.Phase==OccupationPhase.Held) continue;

                    Vector2 cc = c.city_center;
                    if (cc.x < minX - 16f || cc.x > maxX + 16f || cc.y < minY - 16f || cc.y > maxY + 16f) continue;

                    _battlePointsScratch.Add(cc);

                    // Pick attacker culture for East vs West 3D siege engines
                    Kingdom attacker = claim.To;
                    var palette = CK3OccupationFront.Heraldry(attacker);
                    int arch = CK3InstitutionSystem.GetKingdomArchStyle(attacker);
                    bool east = arch == CK3InstitutionSystem.ArchEastAsia ||
                                arch == CK3InstitutionSystem.ArchJapanese ||
                                arch == CK3InstitutionSystem.ArchSEAsia;

                    int baseSiegeIdx = east ? ProtoSiegeTgpBallista : ProtoSiegeWestOnager;
                    Color atkCol = palette != null
                        ? Color.Lerp(palette.getColorMain(), Color.white, 0.2f)
                        : new Color(0.92f, 0.85f, 0.72f, 1.0f);

                    for (int k = 0; k < 3; k++)
                    {
                        int sp = baseSiegeIdx + ((int)((c.id + k) & 3L));
                        if (!_protos[sp].Valid) sp = FindAnyValidSiegeProto();
                        if (sp < 0) break;

                        float ang = ((c.id * 37L + k * 120L) % 360L) * Mathf.Deg2Rad;
                        float sx = cc.x + Mathf.Cos(ang) * 5.2f;
                        float sy = cc.y + Mathf.Sin(ang) * 5.2f;
                        float gz = t3d != null ? t3d.SampleEntityZ(sx, sy) : TabletopStageManager.MapPlaneZ;

                        float faceAngle = Mathf.Atan2(cc.y - sy, cc.x - sx) * Mathf.Rad2Deg;
                        Quaternion rot = UprightBaseRot * Quaternion.Euler(0.0f, -faceAngle, 0.0f);
                        float sc = 1.55f * scaleMul;
                        _batchM[sp].Add(Matrix4x4.TRS(new Vector3(sx, sy, gz + 0.05f), rot, new Vector3(sc, sc, sc)));
                        _batchC[sp].Add(new Vector4(atkCol.r, atkCol.g, atkCol.b, 1.0f));
                        _batchG[sp].Add(0.0f);
                        _lastRenderedSiegeCount++;
                    }
                }
            }
            Front.End();

            // 2. Active Field Battles (BattleKeeperManager.get())
            HashSet<BattleContainer> battles = BattleKeeperManager.get();
            if (battles != null && battles.Count > 0)
            {
                foreach (BattleContainer bc in battles)
                {
                    if (bc == null || bc.tile == null) continue;
                    float bx = bc.tile.x;
                    float by = bc.tile.y;
                    if (bx < minX || bx > maxX || by < minY || by > maxY) continue;
                    _battlePointsScratch.Add(new Vector2(bx, by));
                }
            }

            _lastActiveBattleCount = _battlePointsScratch.Count;
            if (_battlePointsScratch.Count == 0 || _currentFadeAlpha <= 0.05f || _quadMesh == null) return;

            // 3. Soft Rising Battle Smoke & 4x4 Animated Circling Crows above active battlefields
            Quaternion billRot = cam.transform.rotation;
            int maxBattles = Mathf.Min(_battlePointsScratch.Count, 18);
            for (int b = 0; b < maxBattles; b++)
            {
                Vector2 bp = _battlePointsScratch[b];
                float gz = t3d != null ? t3d.SampleEntityZ(bp.x, bp.y) : TabletopStageManager.MapPlaneZ;

                if (_smokeMat != null)
                {
                    for (int s = 0; s < 3; s++)
                    {
                        float cycle = (time * 0.24f + s * 0.333f + b * 0.17f) % 1.0f;
                        float sx = bp.x + Mathf.Sin(cycle * 5.0f + s * 2.1f) * 1.4f + (s - 1) * 1.2f;
                        float sy = bp.y + Mathf.Cos(cycle * 4.0f + s) * 1.0f;
                        float sz = gz - 0.9f - cycle * 4.2f;
                        float sc = Mathf.Lerp(2.4f, 5.2f, cycle);
                        float alpha = Mathf.Sin(cycle * Mathf.PI) * 0.42f * _currentFadeAlpha;

                        Matrix4x4 sm = Matrix4x4.TRS(new Vector3(sx, sy, sz), billRot, new Vector3(sc, sc, 1.0f));
                        _mpb.Clear();
                        _mpb.SetColor(PropColor, new Color(0.86f, 0.80f, 0.72f, alpha));
                        Graphics.DrawMesh(_quadMesh, sm, _smokeMat, TabletopStageManager.TabletopLayer, cam, 0, _mpb, false, false);
                    }
                }

                if (_crowMat != null)
                {
                    int frame = Mathf.FloorToInt(time * 9.0f + b * 3) & 15;
                    int fx = frame & 3;
                    int fy = 3 - (frame >> 2);
                    Vector4 st = new Vector4(0.25f, 0.25f, fx * 0.25f, fy * 0.25f);

                    for (int cIdx = 0; cIdx < 3; cIdx++)
                    {
                        float orbit = time * 1.35f + cIdx * 2.094f + b * 1.1f;
                        float radius = 3.2f + (cIdx & 1) * 1.1f;
                        float cx = bp.x + Mathf.Cos(orbit) * radius;
                        float cy = bp.y + Mathf.Sin(orbit) * radius;
                        float cz = gz - 4.6f - Mathf.Sin(orbit * 2.0f) * 0.45f;

                        Matrix4x4 cm = Matrix4x4.TRS(new Vector3(cx, cy, cz), billRot, new Vector3(1.55f, 1.55f, 1.0f));
                        _mpb.Clear();
                        _mpb.SetColor(PropColor, new Color(0.14f, 0.12f, 0.11f, 0.82f * _currentFadeAlpha));
                        _mpb.SetVector(PropMainTexSt, st);
                        Graphics.DrawMesh(_quadMesh, cm, _crowMat, TabletopStageManager.TabletopLayer, cam, 0, _mpb, false, false);
                    }
                }
            }
        }

        // =====================================================================
        // Plan F: Paper Map Antique Ocean Decor (Compass Rose & Sea Monster)
        // =====================================================================

        private void EnsureOceanDecorSpots()
        {
            PaperMapRenderer paper = PaperMapRenderer.Instance;
            int tVer = paper != null ? paper.TerrainVersion : -1;
            if (_decorMapW == MapBox.width && _decorMapH == MapBox.height && _decorTerrainVersion == tVer && _oceanDecorSpots.Count > 0)
            {
                return;
            }
            _decorMapW = MapBox.width;
            _decorMapH = MapBox.height;
            _decorTerrainVersion = tVer;
            _oceanDecorSpots.Clear();

            if (World.world == null || World.world.tiles_list == null || _decorMapW < 128 || _decorMapH < 128) return;
            WorldTile[] tiles = World.world.tiles_list;

            // Search candidate deep-ocean regions far from any land (minimum 22 tiles clear radius)
            int w = _decorMapW;
            int h = _decorMapH;
            int clearR = Mathf.Clamp(Mathf.Min(w, h) / 22, 16, 36);
            float baseDecorSize = Mathf.Clamp(Mathf.Min(w, h) * 0.115f, 36.0f, 105.0f);

            // Preferred anchors: SW ocean (Compass Rose), S/SE ocean & NW/Atlantic ocean (Sea Monsters)
            Vector2[] seeds = new Vector2[]
            {
                new Vector2(0.08f, 0.16f), // SW Atlantic -> Compass Rose
                new Vector2(0.46f, 0.10f), // Indian Ocean -> Sea Monster 1
                new Vector2(0.92f, 0.20f), // SE Pacific -> Sea Monster 2
                new Vector2(0.07f, 0.82f)  // NW Atlantic -> Fallback
            };

            bool placedCompass = false;
            int monsters = 0;

            for (int s = 0; s < seeds.Length; s++)
            {
                if (placedCompass && monsters >= 2) break;
                int sx = Mathf.Clamp(Mathf.RoundToInt(seeds[s].x * w), clearR + 4, w - clearR - 4);
                int sy = Mathf.Clamp(Mathf.RoundToInt(seeds[s].y * h), clearR + 4, h - clearR - 4);

                int bestX, bestY;
                if (FindOpenOceanSpot(tiles, w, h, sx, sy, clearR, out bestX, out bestY))
                {
                    bool tooClose = false;
                    for (int k = 0; k < _oceanDecorSpots.Count; k++)
                    {
                        float ddx = bestX - _oceanDecorSpots[k].WorldX;
                        float ddy = bestY - _oceanDecorSpots[k].WorldY;
                        if (ddx * ddx + ddy * ddy < (baseDecorSize * 1.4f) * (baseDecorSize * 1.4f)) { tooClose = true; break; }
                    }
                    if (tooClose) continue;

                    bool isCompass = !placedCompass;
                    _oceanDecorSpots.Add(new OceanDecorSpot
                    {
                        WorldX = bestX,
                        WorldY = bestY,
                        Size = isCompass ? baseDecorSize : (baseDecorSize * 0.88f),
                        IsCompass = isCompass
                    });
                    if (isCompass) placedCompass = true;
                    else monsters++;
                }
            }
        }

        private static bool FindOpenOceanSpot(WorldTile[] tiles, int w, int h, int startX, int startY, int clearR, out int outX, out int outY)
        {
            outX = startX;
            outY = startY;
            for (int r = 0; r <= clearR * 4; r += 8)
            {
                for (int dy = -r; dy <= r; dy += Mathf.Max(8, r))
                {
                    for (int dx = -r; dx <= r; dx += Mathf.Max(8, r))
                    {
                        int cx = startX + dx;
                        int cy = startY + dy;
                        if (cx < clearR + 2 || cy < clearR + 2 || cx >= w - clearR - 2 || cy >= h - clearR - 2) continue;
                        if (IsClearDeepOcean(tiles, w, cx, cy, clearR))
                        {
                            outX = cx;
                            outY = cy;
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        private static bool IsClearDeepOcean(WorldTile[] tiles, int w, int cx, int cy, int r)
        {
            int step = Mathf.Max(4, r / 3);
            for (int dy = -r; dy <= r; dy += step)
            {
                int row = (cy + dy) * w;
                for (int dx = -r; dx <= r; dx += step)
                {
                    WorldTile t = tiles[row + (cx + dx)];
                    if (t == null || t.Type == null || !t.Type.ocean) return false;
                }
            }
            return true;
        }

        private void RenderPaperOceanDecor(Camera cam, float paperLerp)
        {
            if (_quadMesh == null || _oceanDecorSpots.Count == 0) return;
            float alpha = Mathf.InverseLerp(0.55f, 0.90f, paperLerp) * 0.65f;
            if (alpha <= 0.01f) return;

            for (int i = 0; i < _oceanDecorSpots.Count; i++)
            {
                OceanDecorSpot sp = _oceanDecorSpots[i];
                Material mat = sp.IsCompass ? _compassMat : _monsterMat;
                if (mat == null) continue;

                float sz = sp.Size * 1.45f;
                Matrix4x4 m = Matrix4x4.TRS(
                    new Vector3(sp.WorldX, sp.WorldY, TabletopStageManager.MapPlaneZ - 0.32f),
                    Quaternion.identity,
                    new Vector3(sz, sz, 1.0f));
                _mpb.Clear();
                _mpb.SetColor(PropColor, new Color(0.92f, 0.86f, 0.76f, alpha));
                Graphics.DrawMesh(_quadMesh, m, mat, TabletopStageManager.TabletopLayer, cam, 0, _mpb, false, false);
            }
        }

        // =====================================================================
        // Prototype & Material Builders
        // =====================================================================

        private int FindAnyValidSiegeProto()
        {
            for (int i = ProtoSiegeTgpBallista; i < WarfareProtoCount; i++)
            {
                if (_protos[i].Valid) return i;
            }
            return -1;
        }

        private void UpdateWarfareUniforms()
        {
            float brightness = TabletopConfig.LightExposure * 1.15f;
            float warmth = (TabletopConfig.LightWarmth - 0.5f) * 1.4f;
            for (int i = 0; i < WarfareProtoCount; i++)
            {
                List<MeshPart> parts = _protos[i].Parts;
                for (int k = 0; k < parts.Count; k++)
                {
                    Material m = parts[k].Material;
                    if (m == null) continue;
                    if (m.HasProperty(PropFadeAlpha)) m.SetFloat(PropFadeAlpha, _currentFadeAlpha);
                    if (m.HasProperty(PropGlobalOpacity)) m.SetFloat(PropGlobalOpacity, _currentFadeAlpha);
                    if (m.HasProperty(PropBrightness)) m.SetFloat(PropBrightness, brightness);
                    if (m.HasProperty(PropWarmth)) m.SetFloat(PropWarmth, warmth);
                }
            }
        }

        private void SubmitPrototype(MeshPrototype proto, List<Matrix4x4> matrices, List<Vector4> colors, List<float> glows, Camera cam)
        {
            int total = matrices.Count;
            for (int p = 0; p < proto.Parts.Count; p++)
            {
                MeshPart part = proto.Parts[p];
                if (part.Mesh == null || part.Material == null) continue;

                int offset = 0;
                while (offset < total)
                {
                    int take = total - offset;
                    if (take > MaxBatchSize) take = MaxBatchSize;
                    for (int i = 0; i < take; i++)
                    {
                        _uploadM[i] = part.HasLocalOffset ? (matrices[offset + i] * part.LocalMatrix) : matrices[offset + i];
                        _uploadC[i] = colors[offset + i];
                        _uploadG[i] = (offset + i < glows.Count) ? glows[offset + i] : 0.0f;
                    }
                    _mpb.Clear();
                    _mpb.SetVectorArray(PropKingColor, _uploadC);
                    _mpb.SetVectorArray(PropInstanceColor, _uploadC);
                    _mpb.SetFloatArray(PropSelectGlow, _uploadG);
                    Graphics.DrawMeshInstanced(part.Mesh, part.SubmeshIndex, part.Material, _uploadM, take, _mpb,
                        UnityEngine.Rendering.ShadowCastingMode.Off, false, TabletopStageManager.TabletopLayer, cam);
                    offset += take;
                }
            }
        }

        private static bool LoadPrototype(TabletopStageManager stage, string id, PropMeshAssetInfo info, MeshPrototype dst)
        {
            dst.Parts.Clear();
            string prefabPath = (info != null && !string.IsNullOrEmpty(info.prefabAssetPath)) ? info.prefabAssetPath : id;
            GameObject prefab = stage.LoadBundleAsset<GameObject>(prefabPath);
            if (prefab == null && prefabPath != id) prefab = stage.LoadBundleAsset<GameObject>(id);
            if (prefab == null) return false;

            MeshFilter[] mfs = prefab.GetComponentsInChildren<MeshFilter>(true);
            if (mfs == null || mfs.Length == 0) return false;
            Matrix4x4 rootW2L = prefab.transform.worldToLocalMatrix;

            for (int i = 0; i < mfs.Length; i++)
            {
                MeshFilter mf = mfs[i];
                if (mf == null || mf.sharedMesh == null) continue;
                MeshRenderer mr = mf.GetComponent<MeshRenderer>();
                if (mr == null || mr.sharedMaterials == null || mr.sharedMaterials.Length == 0) continue;

                Mesh mesh = mf.sharedMesh;
                Matrix4x4 localM = rootW2L * mf.transform.localToWorldMatrix;
                bool hasLocal = !IsNearlyIdentity(localM);
                int subs = Mathf.Max(1, mesh.subMeshCount);
                for (int s = 0; s < subs; s++)
                {
                    Material srcMat = s < mr.sharedMaterials.Length ? mr.sharedMaterials[s] : mr.sharedMaterials[0];
                    if (srcMat == null) continue;
                    Material instMat = new Material(srcMat);
                    instMat.enableInstancing = true;
                    string sName = (srcMat.shader != null && !string.IsNullOrEmpty(srcMat.shader.name))
                        ? srcMat.shader.name : "Custom/CK3Building3DBuiltin";
                    stage.RebindBundleShader(instMat, sName);
                    dst.Parts.Add(new MeshPart
                    {
                        Mesh = mesh,
                        SubmeshIndex = s,
                        Material = instMat,
                        LocalMatrix = localM,
                        HasLocalOffset = hasLocal
                    });
                }
            }
            return dst.Parts.Count > 0;
        }

        private void BuildQuadMesh()
        {
            _quadMesh = new Mesh();
            _quadMesh.name = "CK3Warfare_UnitQuad";
            _quadMesh.vertices = new Vector3[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3(0.5f, -0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f),
                new Vector3(-0.5f, 0.5f, 0f)
            };
            _quadMesh.uv = new Vector2[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0f, 1f)
            };
            _quadMesh.triangles = new int[] { 0, 2, 1, 0, 3, 2 };
            _quadMesh.RecalculateNormals();
            _quadMesh.RecalculateBounds();
        }

        private void BuildOverlayMaterials()
        {
            _materialsBuilt = true;
            Shader spriteShader = Shader.Find("Sprites/Default");
            if (spriteShader == null) spriteShader = Shader.Find("Unlit/Transparent");
            if (spriteShader == null) return;

            _fallbackRingTex = BuildRingTexture(64);
            _ringMat = CreateOverlayMat(spriteShader, _fallbackRingTex, 3040);

            _fallbackSmokeTex = BuildSoftSmokeTexture(64);
            Texture2D smokeTex = TabletopAssets.Texture("CK3Tex_BattleSmoke") ?? _fallbackSmokeTex;
            _smokeMat = CreateOverlayMat(spriteShader, smokeTex, 3045);

            Texture2D crowTex = TabletopAssets.Texture("CK3Tex_BattleCrows");
            if (crowTex != null) _crowMat = CreateOverlayMat(spriteShader, crowTex, 3050);

            Texture2D compassTex = TabletopAssets.Texture("CK3Tex_CompassRose");
            if (compassTex != null) _compassMat = CreateOverlayMat(spriteShader, compassTex, 3015);

            Texture2D monsterTex = TabletopAssets.Texture("CK3Tex_SeaMonster");
            if (monsterTex != null) _monsterMat = CreateOverlayMat(spriteShader, monsterTex, 3015);
        }

        private static Material CreateOverlayMat(Shader shader, Texture2D tex, int queue)
        {
            Material m = new Material(shader);
            m.mainTexture = tex;
            m.renderQueue = queue;
            return m;
        }

        private static Texture2D BuildRingTexture(int size)
        {
            Texture2D t = new Texture2D(size, size, TextureFormat.RGBA32, false);
            t.wrapMode = TextureWrapMode.Clamp;
            float half = size * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f - half) / half;
                    float dy = (y + 0.5f - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float ring = Mathf.Clamp01(1.0f - Mathf.Abs(r - 0.80f) / 0.14f);
                    float glow = Mathf.Clamp01(1.0f - Mathf.Abs(r - 0.80f) / 0.28f) * 0.35f;
                    t.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(ring + glow)));
                }
            }
            t.Apply();
            return t;
        }

        private static Texture2D BuildSoftSmokeTexture(int size)
        {
            Texture2D t = new Texture2D(size, size, TextureFormat.RGBA32, false);
            t.wrapMode = TextureWrapMode.Clamp;
            float half = size * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f - half) / half;
                    float dy = (y + 0.5f - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(1.0f - r);
                    a = a * a * (3.0f - 2.0f * a);
                    t.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            t.Apply();
            return t;
        }

        private static bool IsNearlyIdentity(Matrix4x4 m)
        {
            return Mathf.Abs(m.m00 - 1f) < 1e-4f && Mathf.Abs(m.m11 - 1f) < 1e-4f && Mathf.Abs(m.m22 - 1f) < 1e-4f &&
                   Mathf.Abs(m.m01) < 1e-4f && Mathf.Abs(m.m02) < 1e-4f && Mathf.Abs(m.m10) < 1e-4f &&
                   Mathf.Abs(m.m12) < 1e-4f && Mathf.Abs(m.m20) < 1e-4f && Mathf.Abs(m.m21) < 1e-4f &&
                   Mathf.Abs(m.m03) < 1e-4f && Mathf.Abs(m.m13) < 1e-4f && Mathf.Abs(m.m23) < 1e-4f;
        }

        private static void DestroyMat(ref Material m) { if (m != null) { Destroy(m); m = null; } }
        private static void DestroyTex(ref Texture2D t) { if (t != null) { Destroy(t); t = null; } }
    }
}
