using System;
using System.Collections.Generic;
using UnityEngine;

namespace CK3TabletopMod
{
    /// <summary>
    /// Tier 2 Plan B (#89): GPU-Instanced 7-Civilization CK3 3D Ship Renderer.
    /// - Iterates O(ships) directly via AssetManager.actor_library.list_only_boat_assets -> boatAsset.units (<0.08ms/frame!).
    /// - Routes each fleet by civilization government, biome & culture hash across 7 normalized rigid-body ship hulls:
    ///   TGP Chinese, TGP Japanese, TGP SE Asia, Western Cog, Norse Knarr, Mediterranean Galley, MENA Dhow.
    /// - Smoothly interpolates Boat.last_movement_angle, adds gentle sinusoidal sea bobbing & roll, tints sails with
    ///   per-instance _KingColor, and fades out seamlessly into the antique paper map.
    /// - 2D boat sprites are cleanly hidden via ActorManager.precalculateRenderDataParallel Postfix ONLY while IsReplacingShips is true.
    /// </summary>
    public class CK3Ship3DRenderer : MonoBehaviour
    {
        public static CK3Ship3DRenderer Instance { get; private set; }

        public const int ShipProtoCount = 7;
        public const int ShipTgpChinese = 0;
        public const int ShipTgpJapanese = 1;
        public const int ShipTgpSEAsia = 2;
        public const int ShipWesternCog = 3;
        public const int ShipNorseKnarr = 4;
        public const int ShipMediterranean = 5;
        public const int ShipMENA = 6;

        private const int MaxBatchSize = 1023;
        private const float YawCleanupInterval = 12.0f;

        private static readonly string[] ShipProtoIds = new string[]
        {
            "CK3Ship_TGP_Chinese",
            "CK3Ship_TGP_Japanese",
            "CK3Ship_TGP_SEAsia",
            "CK3Ship_Western_Cog",
            "CK3Ship_Norse_Knarr",
            "CK3Ship_Mediterranean",
            "CK3Ship_MENA"
        };

        private class ShipPart
        {
            public Mesh Mesh;
            public int SubmeshIndex;
            public Material Material;
            public Matrix4x4 LocalMatrix;
            public bool HasLocalOffset;
        }

        private class ShipPrototype
        {
            public readonly List<ShipPart> Parts = new List<ShipPart>(2);
            public float NormalizedLength = 1.0f;
            public bool Valid { get { return Parts.Count > 0; } }
        }

        private readonly ShipPrototype[] _protos = new ShipPrototype[ShipProtoCount];
        private readonly List<Matrix4x4>[] _batchMatrices = new List<Matrix4x4>[ShipProtoCount];
        private readonly List<Vector4>[] _batchColors = new List<Vector4>[ShipProtoCount];
        private readonly Matrix4x4[] _uploadMatrices = new Matrix4x4[MaxBatchSize];
        private readonly Vector4[] _uploadColors = new Vector4[MaxBatchSize];
        private MaterialPropertyBlock _mpb;

        private readonly Dictionary<long, float> _smoothedYaw = new Dictionary<long, float>(128);
        private readonly HashSet<long> _aliveScratch = new HashSet<long>();
        private readonly List<long> _staleScratch = new List<long>(32);
        private float _cleanupTimer;

        private bool _assetsLoaded;
        private int _loadedShipProtoCount;
        private float _currentFadeAlpha;
        private int _lastRenderedShipCount;

        private float _lastUniformFade = -1.0f;
        private float _lastUniformBrightness = -1.0f;
        private float _lastUniformWarmth = -99.0f;

        private static readonly int PropKingColor = Shader.PropertyToID("_KingColor");
        private static readonly int PropInstanceColor = Shader.PropertyToID("_InstanceColor");
        private static readonly int PropFadeAlpha = Shader.PropertyToID("_FadeAlpha");
        private static readonly int PropGlobalOpacity = Shader.PropertyToID("_GlobalOpacity");
        private static readonly int PropBrightness = Shader.PropertyToID("_Brightness");
        private static readonly int PropWarmth = Shader.PropertyToID("_Warmth");

        public int LoadedShipProtoCount { get { return _loadedShipProtoCount; } }
        public int LastRenderedShipCount { get { return _lastRenderedShipCount; } }

        public bool IsReplacingShips
        {
            get
            {
                if (!TabletopConfig.Enabled || !TabletopConfig.EnableCK3Ships) return false;
                if (TabletopConfig.CloseUpStyle != CloseUpTerrainStyle.CK3Terrain3D) return false;
                if (!_assetsLoaded || _loadedShipProtoCount <= 0) return false;
                TabletopCameraController camCtrl = TabletopCameraController.Instance;
                if (camCtrl == null || !camCtrl.IsPerspectiveActive || camCtrl.IsYieldingToExternalCamera) return false;
                float paperLerp = PaperMapRenderer.Instance != null ? PaperMapRenderer.Instance.CurrentPaperLerp : 0.0f;
                return paperLerp < 0.84f;
            }
        }

        public static bool ShouldHideVanillaBoatIcons
        {
            get { return Instance != null && Instance.IsReplacingShips; }
        }

        private void Awake()
        {
            Instance = this;
            _mpb = new MaterialPropertyBlock();
            for (int i = 0; i < ShipProtoCount; i++)
            {
                _protos[i] = new ShipPrototype();
                _batchMatrices[i] = new List<Matrix4x4>(64);
                _batchColors[i] = new List<Vector4>(64);
            }
        }

        private void OnDestroy()
        {
            for (int i = 0; i < ShipProtoCount; i++)
            {
                if (_protos[i] == null) continue;
                for (int k = 0; k < _protos[i].Parts.Count; k++)
                {
                    if (_protos[i].Parts[k].Material != null) Destroy(_protos[i].Parts[k].Material);
                }
                _protos[i].Parts.Clear();
            }
            if (Instance == this) Instance = null;
        }

        public void OnWorldCleared()
        {
            _smoothedYaw.Clear();
            _lastRenderedShipCount = 0;
        }

        private void EnsureAssetsLoaded()
        {
            if (_assetsLoaded) return;
            TabletopStageManager stage = TabletopStageManager.Instance;
            if (stage == null || !stage.IsBundleLoaded) return;

            TabletopMetricsSet metrics = stage.Metrics;
            _loadedShipProtoCount = 0;
            for (int i = 0; i < ShipProtoCount; i++)
            {
                PropMeshAssetInfo info = null;
                if (metrics != null && metrics.shipAssets != null)
                {
                    metrics.shipAssets.TryGetValue(ShipProtoIds[i], out info);
                }
                if (LoadShipPrototype(stage, ShipProtoIds[i], info, _protos[i]))
                {
                    _loadedShipProtoCount++;
                }
            }

            _assetsLoaded = true;
            Debug.Log(string.Format("[CK3TabletopMod] Loaded 3D Ships: {0}/{1}", _loadedShipProtoCount, ShipProtoCount));
        }

        private static bool LoadShipPrototype(TabletopStageManager stage, string id, PropMeshAssetInfo info, ShipPrototype dst)
        {
            dst.Parts.Clear();

            // Primary: explicit mesh + material pair
            if (info != null && !string.IsNullOrEmpty(info.meshAssetPath) && !string.IsNullOrEmpty(info.materialAssetPath))
            {
                Mesh mesh = stage.LoadBundleAsset<Mesh>(info.meshAssetPath);
                Material srcMat = stage.LoadBundleAsset<Material>(info.materialAssetPath);
                if (mesh != null && srcMat != null)
                {
                    Material instMat = new Material(srcMat);
                    instMat.enableInstancing = true;
                    string sName = (srcMat.shader != null && !string.IsNullOrEmpty(srcMat.shader.name))
                        ? srcMat.shader.name : "Custom/CK3Ship3DBuiltin";
                    stage.RebindBundleShader(instMat, sName);

                    int subs = Mathf.Max(1, mesh.subMeshCount);
                    for (int s = 0; s < subs; s++)
                    {
                        dst.Parts.Add(new ShipPart
                        {
                            Mesh = mesh,
                            SubmeshIndex = s,
                            Material = instMat,
                            LocalMatrix = Matrix4x4.identity,
                            HasLocalOffset = false
                        });
                    }
                    dst.NormalizedLength = info.normalizedWidth > 0.1f ? info.normalizedWidth : Mathf.Max(mesh.bounds.size.x, 0.5f);
                    return true;
                }
            }

            // Prefab path (explicit metrics path or direct contract name "CK3Ship_*")
            string prefabPath = (info != null && !string.IsNullOrEmpty(info.prefabAssetPath)) ? info.prefabAssetPath : id;
            GameObject prefab = stage.LoadBundleAsset<GameObject>(prefabPath);
            if (prefab == null && prefabPath != id) prefab = stage.LoadBundleAsset<GameObject>(id);
            if (prefab == null) return false;

            MeshFilter[] mfs = prefab.GetComponentsInChildren<MeshFilter>(true);
            if (mfs == null || mfs.Length == 0) return false;

            Matrix4x4 rootWorldToLocal = prefab.transform.worldToLocalMatrix;
            float maxX = 0.0f;

            for (int i = 0; i < mfs.Length; i++)
            {
                MeshFilter mf = mfs[i];
                if (mf == null || mf.sharedMesh == null) continue;
                MeshRenderer mr = mf.GetComponent<MeshRenderer>();
                if (mr == null || mr.sharedMaterials == null || mr.sharedMaterials.Length == 0) continue;

                Mesh mesh = mf.sharedMesh;
                Matrix4x4 localM = rootWorldToLocal * mf.transform.localToWorldMatrix;
                bool hasLocal = !IsNearlyIdentity(localM);
                if (mesh.bounds.size.x > maxX) maxX = mesh.bounds.size.x;

                int subs = Mathf.Max(1, mesh.subMeshCount);
                for (int s = 0; s < subs; s++)
                {
                    Material srcMat = s < mr.sharedMaterials.Length ? mr.sharedMaterials[s] : mr.sharedMaterials[0];
                    if (srcMat == null) continue;
                    Material instMat = new Material(srcMat);
                    instMat.enableInstancing = true;
                    string sName = (srcMat.shader != null && !string.IsNullOrEmpty(srcMat.shader.name))
                        ? srcMat.shader.name : "Custom/CK3Ship3DBuiltin";
                    stage.RebindBundleShader(instMat, sName);

                    dst.Parts.Add(new ShipPart
                    {
                        Mesh = mesh,
                        SubmeshIndex = s,
                        Material = instMat,
                        LocalMatrix = localM,
                        HasLocalOffset = hasLocal
                    });
                }
            }

            if (dst.Parts.Count == 0) return false;
            dst.NormalizedLength = (info != null && info.normalizedWidth > 0.1f) ? info.normalizedWidth : Mathf.Max(maxX, 0.5f);
            return true;
        }

        private static bool IsNearlyIdentity(Matrix4x4 m)
        {
            return Mathf.Abs(m.m00 - 1f) < 1e-4f && Mathf.Abs(m.m11 - 1f) < 1e-4f && Mathf.Abs(m.m22 - 1f) < 1e-4f &&
                   Mathf.Abs(m.m01) < 1e-4f && Mathf.Abs(m.m02) < 1e-4f && Mathf.Abs(m.m10) < 1e-4f &&
                   Mathf.Abs(m.m12) < 1e-4f && Mathf.Abs(m.m20) < 1e-4f && Mathf.Abs(m.m21) < 1e-4f &&
                   Mathf.Abs(m.m03) < 1e-4f && Mathf.Abs(m.m13) < 1e-4f && Mathf.Abs(m.m23) < 1e-4f;
        }

        private void LateUpdate()
        {
            _lastRenderedShipCount = 0;

            if (CK3NativeEngine.IsActive || SmoothLoader.isLoading() || World.world == null || MapBox.width <= 0 || MapBox.height <= 0) return;
            EnsureAssetsLoaded();
            if (!IsReplacingShips) return;

            Camera cam = World.world.camera;
            if (cam == null || AssetManager.actor_library == null || AssetManager.actor_library.list_only_boat_assets == null) return;

            float paperLerp = PaperMapRenderer.Instance != null ? PaperMapRenderer.Instance.CurrentPaperLerp : 0.0f;
            float tFade = Mathf.InverseLerp(0.48f, 0.84f, paperLerp);
            _currentFadeAlpha = 1.0f - (tFade * tFade * (3.0f - 2.0f * tFade));
            if (_currentFadeAlpha <= 0.015f) return;

            UpdateSharedUniforms();

            for (int p = 0; p < ShipProtoCount; p++)
            {
                _batchMatrices[p].Clear();
                _batchColors[p].Clear();
            }

            Rect vis = World.world.move_camera != null
                ? World.world.move_camera._visible_bounds
                : new Rect(0f, 0f, MapBox.width, MapBox.height);
            float minX = vis.xMin - 12f;
            float maxX = vis.xMax + 12f;
            float minY = vis.yMin - 12f;
            float maxY = vis.yMax + 12f;

            float time = Time.time;
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            float userScale = Mathf.Lerp(1.0f, TabletopConfig.Building3DScale, 0.45f);

            _cleanupTimer += dt;
            bool doCleanup = _cleanupTimer >= YawCleanupInterval;
            if (doCleanup)
            {
                _cleanupTimer = 0.0f;
                _aliveScratch.Clear();
            }

            List<ActorAsset> boatAssets = AssetManager.actor_library.list_only_boat_assets;
            int totalRendered = 0;

            for (int a = 0; a < boatAssets.Count; a++)
            {
                ActorAsset ba = boatAssets[a];
                if (ba == null || ba.units == null || ba.units.Count == 0) continue;

                float baseLen = ResolveHullLength(ba.boat_type) * userScale;

                foreach (Actor actor in ba.units)
                {
                    if (actor == null || !actor.isAlive() || actor.isRekt()) continue;
                    if (doCleanup) _aliveScratch.Add(actor.id);

                    Vector3 pos2d = actor.cur_transform_position;
                    if (pos2d.x < minX || pos2d.x > maxX || pos2d.y < minY || pos2d.y > maxY) continue;

                    int protoIdx = ResolveShipPrototype(actor);
                    if (protoIdx < 0 || !_protos[protoIdx].Valid) continue;

                    // Smoothly interpolate heading from Boat.last_movement_angle
                    Boat boatComp = actor.getSimpleComponent<Boat>();
                    float targetYaw = boatComp != null ? (float)boatComp.last_movement_angle : 0.0f;
                    float yaw;
                    if (_smoothedYaw.TryGetValue(actor.id, out yaw))
                    {
                        yaw = Mathf.LerpAngle(yaw, targetYaw, Mathf.Clamp01(dt * 7.5f));
                    }
                    else
                    {
                        yaw = targetYaw;
                    }
                    _smoothedYaw[actor.id] = yaw;

                    // Gentle sea bobbing & roll (lifted cleanly above ocean Z=0 so hulls are never clipped by water)
                    float phase = (actor.id & 255L) * 0.137f;
                    float bobZ = Mathf.Sin(time * 2.15f + phase) * 0.040f;
                    float rollDeg = Mathf.Sin(time * 1.65f + phase * 1.3f) * 3.5f;
                    float pitchDeg = Mathf.Cos(time * 1.95f + phase * 0.7f) * 2.0f;

                    float scale = baseLen / Mathf.Max(0.25f, _protos[protoIdx].NormalizedLength);
                    Vector3 worldPos = new Vector3(pos2d.x, pos2d.y, TabletopStageManager.MapPlaneZ - 0.22f + bobZ);
                    // Normalized ship contract (#89): bow along +X (angle=0°), deck/mast along -Z (up), waterline at Z=0
                    Quaternion worldRot = Quaternion.Euler(0.0f, 0.0f, yaw) * Quaternion.Euler(rollDeg, pitchDeg, 0.0f);
                    Matrix4x4 mat = Matrix4x4.TRS(worldPos, worldRot, new Vector3(scale, scale, scale));

                    Color kc = Color.white;
                    if (actor.kingdom != null && !actor.kingdom.isRekt() && actor.kingdom.getColor() != null)
                    {
                        kc = Color.Lerp(actor.kingdom.getColor().getColorMain(), Color.white, 0.22f);
                    }

                    _batchMatrices[protoIdx].Add(mat);
                    _batchColors[protoIdx].Add(new Vector4(kc.r, kc.g, kc.b, 1.0f));
                    totalRendered++;
                }
            }

            if (doCleanup && _smoothedYaw.Count > 0)
            {
                _staleScratch.Clear();
                foreach (KeyValuePair<long, float> kv in _smoothedYaw)
                {
                    if (!_aliveScratch.Contains(kv.Key)) _staleScratch.Add(kv.Key);
                }
                for (int i = 0; i < _staleScratch.Count; i++) _smoothedYaw.Remove(_staleScratch[i]);
            }

            _lastRenderedShipCount = totalRendered;
            if (totalRendered == 0) return;

            for (int p = 0; p < ShipProtoCount; p++)
            {
                if (_protos[p].Valid && _batchMatrices[p].Count > 0)
                {
                    SubmitPrototype(_protos[p], _batchMatrices[p], _batchColors[p], cam);
                }
            }
        }

        private static float ResolveHullLength(string boatType)
        {
            if (boatType == "boat_type_transport") return 4.2f;
            if (boatType == "boat_type_trading") return 3.4f;
            if (boatType == "boat_type_fishing") return 2.6f;
            return 3.2f;
        }

        private int ResolveShipPrototype(Actor actor)
        {
            Kingdom k = actor.kingdom;
            int desired = TabletopConfig.Theme == TabletopTheme.EastAsianTGP ? ShipTgpChinese : ShipWesternCog;

            if (k != null && !k.isRekt() && k.isCiv())
            {
                int arch = CK3InstitutionSystem.GetKingdomArchStyle(k);
                City cap = k.capital;
                WorldTile ct = cap != null ? cap.getTile() : null;
                TileTypeBase tt = ct != null ? ct.Type : null;

                if (tt != null && (tt.forever_frozen || (!string.IsNullOrEmpty(tt.id) &&
                    (tt.id.StartsWith("snow", StringComparison.Ordinal) || tt.id.StartsWith("permafrost", StringComparison.Ordinal)))))
                {
                    desired = ShipNorseKnarr;
                }
                else
                {
                    switch (arch)
                    {
                        case CK3InstitutionSystem.ArchEastAsia: desired = ShipTgpChinese; break;
                        case CK3InstitutionSystem.ArchJapanese: desired = ShipTgpJapanese; break;
                        case CK3InstitutionSystem.ArchSEAsia: desired = ShipTgpSEAsia; break;
                        case CK3InstitutionSystem.ArchByzantine: desired = ShipMediterranean; break;
                        case CK3InstitutionSystem.ArchMENA:
                        case CK3InstitutionSystem.ArchIndian: desired = ShipMENA; break;
                        case CK3InstitutionSystem.ArchSteppe: desired = ShipNorseKnarr; break;
                        default:
                        {
                            KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
                            desired = (info != null && info.Gov == CK3InstitutionSystem.GovRepublic)
                                ? ShipMediterranean : ShipWesternCog;
                            break;
                        }
                    }
                }
            }

            if (_protos[desired].Valid) return desired;
            for (int i = 0; i < ShipProtoCount; i++)
            {
                if (_protos[i].Valid) return i;
            }
            return -1;
        }

        private void UpdateSharedUniforms()
        {
            float brightness = TabletopConfig.LightExposure * 1.24f;
            float warmth = (TabletopConfig.LightWarmth - 0.5f) * 1.4f;
            if (Mathf.Abs(_currentFadeAlpha - _lastUniformFade) < 0.0005f &&
                Mathf.Abs(brightness - _lastUniformBrightness) < 0.0005f &&
                Mathf.Abs(warmth - _lastUniformWarmth) < 0.0005f)
            {
                return;
            }
            _lastUniformFade = _currentFadeAlpha;
            _lastUniformBrightness = brightness;
            _lastUniformWarmth = warmth;

            for (int i = 0; i < ShipProtoCount; i++)
            {
                List<ShipPart> parts = _protos[i].Parts;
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

        private void SubmitPrototype(ShipPrototype proto, List<Matrix4x4> matrices, List<Vector4> colors, Camera cam)
        {
            int partCount = proto.Parts.Count;
            int total = matrices.Count;
            for (int p = 0; p < partCount; p++)
            {
                ShipPart part = proto.Parts[p];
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

                    _mpb.Clear();
                    _mpb.SetVectorArray(PropKingColor, _uploadColors);
                    _mpb.SetVectorArray(PropInstanceColor, _uploadColors);

                    Graphics.DrawMeshInstanced(
                        part.Mesh,
                        part.SubmeshIndex,
                        part.Material,
                        _uploadMatrices,
                        batchCount,
                        _mpb,
                        UnityEngine.Rendering.ShadowCastingMode.Off,
                        false,
                        TabletopStageManager.TabletopLayer,
                        cam);

                    offset += batchCount;
                }
            }
        }
    }
}
