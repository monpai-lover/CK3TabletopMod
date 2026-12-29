#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace CK3TabletopBuilder.Editor
{
    internal sealed class Tier3BuildingMetric
    {
        public string Id;
        public string Category; // "cultural", "functional", "wall", "wonder"
        public string ArchStyle;
        public string PrefabAssetPath;
        public string MeshAssetPath;
        public string Lod1MeshAssetPath;
        public int VertexCount;
        public int TriangleCount;
        public int Lod1TriangleCount;
        public int SubMeshCount;
        public float NormalizedFootprint;
        public float NormalizedHeight;
        public Vector3 NormalizedBoundsMin;
        public Vector3 NormalizedBoundsMax;
    }

    internal sealed class Tier3BuildingsBuildResult
    {
        public readonly List<Tier3BuildingMetric> Items = new List<Tier3BuildingMetric>();
        public readonly List<string> ExplicitBundleAssets = new List<string>();
    }

    internal static class CK3Tier3BuildingsBuilder
    {
        private const string Ck3ModelsRoot = @"D:\SteamLibrary\steamapps\common\Crusader Kings III\game\gfx\models";
        private const string AssetRoot = "Assets/CK3Tabletop";
        private const string Tier3Dir = AssetRoot + "/Props/Tier3";
        private const string Tier3TexDir = Tier3Dir + "/Textures";

        private sealed class ModelSpec
        {
            public readonly string Id;
            public readonly string Category;
            public readonly string ArchStyle;
            public readonly string RelMeshPath;
            public readonly float TargetFootprint;
            public readonly float YReadabilityScale;
            public readonly bool AlignLongAxisToX;
            public readonly bool BuildLod1;
            public readonly float UserTintStrength;

            public ModelSpec(
                string id,
                string category,
                string archStyle,
                string relMeshPath,
                float targetFootprint = 1.0f,
                float yReadabilityScale = 1.0f,
                bool alignLongAxisToX = false,
                bool buildLod1 = true,
                float userTintStrength = 0.42f)
            {
                Id = id;
                Category = category;
                ArchStyle = archStyle;
                RelMeshPath = relMeshPath;
                TargetFootprint = targetFootprint;
                YReadabilityScale = yReadabilityScale;
                AlignLongAxisToX = alignLongAxisToX;
                BuildLod1 = buildLod1;
                UserTintStrength = userTintStrength;
            }
        }

        private static readonly ModelSpec[] Ck3Specs =
        {
            // 1. 6 Cultural 3D Building Sets (14 Prefabs, footprint=1.0)
            new ModelSpec("CK3Bldg_Japan_Castle",     "cultural", "Japanese",  @"buildings\holdings\tgp\tgp_building_japanese_castle_01.mesh",          1.0f, 1.05f),
            new ModelSpec("CK3Bldg_Japan_City",       "cultural", "Japanese",  @"buildings\holdings\tgp\tgp_building_japanese_city_01.mesh",            1.0f, 1.30f),
            new ModelSpec("CK3Bldg_Japan_Temple",     "cultural", "Japanese",  @"buildings\holdings\tgp\tgp_building_japanese_temple_01.mesh",          1.0f, 1.05f),

            new ModelSpec("CK3Bldg_SEAsia_Castle",    "cultural", "SEAsia",    @"buildings\holdings\tgp\tgp_building_se_asia_castle_01.mesh",           1.0f, 1.05f),
            new ModelSpec("CK3Bldg_SEAsia_Temple",    "cultural", "SEAsia",    @"buildings\holdings\tgp\tgp_building_se_asia_temple_01.mesh",           1.0f, 1.05f),

            new ModelSpec("CK3Bldg_MENA_Castle",      "cultural", "MENA",      @"buildings\holdings\fp3\fp3_building_persian_castle_01_a_01.mesh",      1.0f, 1.05f),
            new ModelSpec("CK3Bldg_MENA_City",        "cultural", "MENA",      @"buildings\holdings\fp3\fp3_building_persian_city_01_a_01.mesh",        1.0f, 1.25f),
            new ModelSpec("CK3Bldg_MENA_Temple",      "cultural", "MENA",      @"buildings\holdings\fp3\fp3_building_persian_temple_01_a_01.mesh",      1.0f, 1.05f),

            new ModelSpec("CK3Bldg_Byzantine_Castle", "cultural", "Byzantine", @"buildings\holdings\ep3_byzantine_castle_01_a.mesh",                    1.0f, 1.05f),
            new ModelSpec("CK3Bldg_Byzantine_City",   "cultural", "Byzantine", @"buildings\holdings\ep3_byzantine_city_01.mesh",                        1.0f, 1.25f),
            new ModelSpec("CK3Bldg_Byzantine_Temple", "cultural", "Byzantine", @"buildings\holdings\building_mediterranean_temple_orthodox_01.mesh",    1.0f, 1.05f),

            new ModelSpec("CK3Bldg_Indian_Castle",    "cultural", "Indian",    @"buildings\holdings\building_indian_castle_01.mesh",                    1.0f, 1.05f),
            new ModelSpec("CK3Bldg_Indian_Temple",    "cultural", "Indian",    @"buildings\holdings\building_indian_temple_dharmic_01.mesh",            1.0f, 1.05f),

            new ModelSpec("CK3Bldg_Steppe_Yurt",      "cultural", "Steppe",    @"buildings\holdings\tribal\building_steppe_tribal_01_a.mesh",           1.0f, 1.25f),

            // 2. Functional Structures (4 CK3 meshes + 2 procedural walls below = 6 total)
            new ModelSpec("CK3Bldg_Scaffolding",      "functional", "Generic", @"mapitems\scaffolding\scaffolding_a.mesh",                              1.0f, 1.15f, alignLongAxisToX: false, buildLod1: false, userTintStrength: 0.15f),
            new ModelSpec("CK3Bldg_Mine",             "functional", "Generic", @"buildings\special\building_special_mines.mesh",                        1.0f, 1.15f, alignLongAxisToX: false, buildLod1: false, userTintStrength: 0.15f),
            new ModelSpec("CK3Bldg_Bridge_West",      "functional", "Western", @"mapitems\bridges\bridge_western.mesh",                                 1.2f, 1.15f, alignLongAxisToX: true,  buildLod1: false, userTintStrength: 0.12f),
            new ModelSpec("CK3Bldg_Bridge_East",      "functional", "EastAsia",@"mapitems\bridges\tgp_chinese_bridge_01.mesh",                          1.2f, 1.15f, alignLongAxisToX: true,  buildLod1: false, userTintStrength: 0.12f),

            // 3. 8 Iconic Historical World Wonders (baked to 2.5..3.6 tile landmark scale!)
            new ModelSpec("CK3Wonder_GreatWall",      "wonder", "EastAsia",    @"buildings\special\ep4\tgp_great_wall_01\tgp_great_wall_gate_01.mesh",  3.5f, 1.05f, alignLongAxisToX: true,  buildLod1: true, userTintStrength: 0.14f),
            new ModelSpec("CK3Wonder_Changan",        "wonder", "EastAsia",    @"buildings\special\tgp\tgp_building_special_changan.mesh",              3.6f, 1.10f, alignLongAxisToX: false, buildLod1: true, userTintStrength: 0.16f),
            new ModelSpec("CK3Wonder_AngkorWat",      "wonder", "SEAsia",      @"buildings\special\tgp\tgp_building_special_angkorwat.mesh",            3.2f, 1.05f, alignLongAxisToX: false, buildLod1: true, userTintStrength: 0.12f),
            new ModelSpec("CK3Wonder_HagiaSophia",    "wonder", "Byzantine",   @"buildings\special\building_special_hagia_sophia.mesh",                 3.0f, 1.05f, alignLongAxisToX: false, buildLod1: true, userTintStrength: 0.14f),
            new ModelSpec("CK3Wonder_Colosseum",      "wonder", "Byzantine",   @"buildings\special\building_special_colosseum.mesh",                    2.9f, 1.08f, alignLongAxisToX: false, buildLod1: true, userTintStrength: 0.10f),
            new ModelSpec("CK3Wonder_Pyramids",       "wonder", "MENA",        @"buildings\special\building_special_pyramids_giza.mesh",                3.3f, 1.05f, alignLongAxisToX: false, buildLod1: true, userTintStrength: 0.08f),
            new ModelSpec("CK3Wonder_NotreDame",      "wonder", "Western",     @"buildings\special\building_special_notre_dame.mesh",                   2.8f, 1.05f, alignLongAxisToX: false, buildLod1: true, userTintStrength: 0.14f),
            new ModelSpec("CK3Wonder_Stonehenge",     "wonder", "Western",     @"buildings\special\building_special_stonehenge.mesh",                   2.5f, 1.25f, alignLongAxisToX: false, buildLod1: true, userTintStrength: 0.06f)
        };

        private sealed class PdxPart
        {
            public Vector3[] Positions;
            public Vector3[] Normals;
            public Vector4[] Tangents;
            public Vector2[] Uv0;
            public Vector2[] Uv1;
            public int[] Indices;
        }

        private sealed class AssetSetting
        {
            public string Name;
            public string Diffuse;
            public string Normal;
            public string Specular;
            public string UniqueAo;
            public string Shader;
            public bool IsDecal;
            public bool IsLod1OrHigher;
            public bool IsAtlas;
        }

        private static Dictionary<string, string> _ddsIndex;
        private static Dictionary<string, string> _assetTextCache;

        public static Tier3BuildingsBuildResult BuildAll(
            Shader buildingShader,
            Cubemap envCubemap,
            Texture2D customDiff,
            Texture2D customNorm,
            Texture2D customProps)
        {
            if (!Directory.Exists(Ck3ModelsRoot))
                throw new DirectoryNotFoundException("CK3 models directory not found: " + Ck3ModelsRoot);

            CK3TabletopBundleBuilder.EnsureFolder(AssetRoot + "/Props");
            CK3TabletopBundleBuilder.EnsureFolder(Tier3Dir);
            CK3TabletopBundleBuilder.EnsureFolder(Tier3TexDir);

            _ddsIndex = BuildDdsIndex();
            _assetTextCache = BuildAssetFileCache();

            Tier3BuildingsBuildResult result = new Tier3BuildingsBuildResult();

            // 1. Build all 26 CK3 meshes (14 cultural + 4 functional + 8 wonders)
            foreach (ModelSpec spec in Ck3Specs)
            {
                Tier3BuildingMetric m = BuildCk3Model(spec, buildingShader, envCubemap);
                result.Items.Add(m);
                result.ExplicitBundleAssets.Add(m.PrefabAssetPath);
                result.ExplicitBundleAssets.Add(m.MeshAssetPath);
                if (!string.IsNullOrEmpty(m.Lod1MeshAssetPath))
                    result.ExplicitBundleAssets.Add(m.Lod1MeshAssetPath);
            }

            // 2. Build 2 clean procedural GPU-instanced 3D Wall Segments (CK3Wall_Stone & CK3Wall_Wood)
            Tier3BuildingMetric stoneWall = BuildWallSegment("CK3Wall_Stone", isWood: false, buildingShader, customDiff, customNorm, customProps, envCubemap);
            Tier3BuildingMetric woodWall = BuildWallSegment("CK3Wall_Wood", isWood: true, buildingShader, customDiff, customNorm, customProps, envCubemap);
            result.Items.Add(stoneWall);
            result.Items.Add(woodWall);
            result.ExplicitBundleAssets.Add(stoneWall.PrefabAssetPath);
            result.ExplicitBundleAssets.Add(stoneWall.MeshAssetPath);
            result.ExplicitBundleAssets.Add(woodWall.PrefabAssetPath);
            result.ExplicitBundleAssets.Add(woodWall.MeshAssetPath);

            Debug.Log("[CK3Tier3] Built all " + result.Items.Count + " Tier 3 models cleanly (14 cultural + 6 functional/walls + 8 wonders).");
            return result;
        }

        public static void VerifyInBundle(AssetBundle bundle, Tier3BuildingsBuildResult expected)
        {
            int lod1Count = 0;
            foreach (Tier3BuildingMetric item in expected.Items)
            {
                GameObject goByPath = bundle.LoadAsset<GameObject>(item.PrefabAssetPath.ToLowerInvariant());
                GameObject goByName = bundle.LoadAsset<GameObject>(item.Id);
                if (goByPath == null || goByName == null)
                    throw new InvalidOperationException("Tier3 prefab missing in bundle: " + item.Id);

                MeshFilter mf = goByPath.GetComponent<MeshFilter>();
                MeshRenderer mr = goByPath.GetComponent<MeshRenderer>();
                if (mf == null || mf.sharedMesh == null || mf.sharedMesh.vertexCount == 0)
                    throw new InvalidOperationException("Tier3 prefab missing mesh: " + item.Id);
                if (mr == null || mr.sharedMaterials == null || mr.sharedMaterials.Length != mf.sharedMesh.subMeshCount)
                    throw new InvalidOperationException("Tier3 prefab material/submesh mismatch: " + item.Id);

                for (int i = 0; i < mr.sharedMaterials.Length; i++)
                {
                    Material mat = mr.sharedMaterials[i];
                    if (mat == null || mat.shader == null || !mat.shader.isSupported || !mat.enableInstancing)
                        throw new InvalidOperationException("Tier3 material invalid/non-instanced: " + item.Id + " mat#" + i);
                    if (mat.GetTexture("_BaseMap") == null || mat.GetTexture("_NormalMap") == null || mat.GetTexture("_PropertiesMap") == null)
                        throw new InvalidOperationException("Tier3 material missing core texture: " + item.Id);
                }

                if (!string.IsNullOrEmpty(item.Lod1MeshAssetPath))
                {
                    Mesh lod1 = bundle.LoadAsset<Mesh>(item.Lod1MeshAssetPath.ToLowerInvariant());
                    if (lod1 == null || lod1.vertexCount == 0 || lod1.subMeshCount == 0)
                        throw new InvalidOperationException("Tier3 LOD1 mesh invalid in bundle: " + item.Lod1MeshAssetPath);
                    lod1Count++;
                }
            }
            Debug.Log("[CK3Verify] Tier3 Buildings/Walls/Bridges/Wonders OK: all " + expected.Items.Count + " prefabs & " + lod1Count + " LOD1 meshes verified!");
        }

        private static Tier3BuildingMetric BuildCk3Model(ModelSpec spec, Shader buildingShader, Cubemap envCubemap)
        {
            string fullMeshPath = Path.Combine(Ck3ModelsRoot, spec.RelMeshPath);
            if (!File.Exists(fullMeshPath))
                throw new FileNotFoundException("Tier3 source mesh missing: " + fullMeshPath);

            string meshDir = Path.GetDirectoryName(fullMeshPath);
            string meshLeaf = Path.GetFileName(fullMeshPath);
            List<PdxPart> parts = ReadAllPdxParts(fullMeshPath);
            List<AssetSetting> settings = FindAndParseSettings(fullMeshPath, meshLeaf);

            if (parts.Count == 0)
                throw new InvalidDataException("No geometry parts in " + fullMeshPath);

            // Precompute fallback non-decal LOD0 setting (handles .asset files where decal_plane appears before the 3D shape!)
            AssetSetting firstValidLod0Setting = settings.FirstOrDefault(s => !s.IsDecal && !s.IsLod1OrHigher)
                                              ?? settings.FirstOrDefault(s => !s.IsDecal);

            // Select ALL real 3D LOD0 parts (skipping decals, flat planes, collision boxes, and LOD1/LOD2)
            List<int> lod0Idxs = new List<int>();
            int count = parts.Count;

            for (int i = 0; i < count; i++)
            {
                PdxPart pt = parts[i];
                if (pt.Positions == null || pt.Indices == null || pt.Indices.Length < 6) continue;
                Bounds pb = ComputeBounds(pt.Positions);
                // Reject flat ground decals and 8-vertex collision boxes without UVs
                if (pb.size.y < 0.06f) continue;
                if (pt.Uv0 == null && pt.Uv1 == null) continue;

                AssetSetting st = i < settings.Count ? settings[i] : null;
                // Only reject by IsDecal if geometry is thin (<0.25); tall 3D parts whose index aligned with a decal entry in .asset are REAL 3D meshes!
                if (st != null && st.IsDecal && pb.size.y < 0.25f) continue;
                if (st != null && st.IsLod1OrHigher && !st.IsDecal) continue;
                lod0Idxs.Add(i);
            }

            if (lod0Idxs.Count == 0)
            {
                // Fallback: pick tallest valid part with UVs
                int best = 0;
                float bestScore = -1f;
                for (int i = 0; i < count; i++)
                {
                    PdxPart pt = parts[i];
                    if (pt.Positions == null || pt.Indices == null || pt.Indices.Length < 6 || (pt.Uv0 == null && pt.Uv1 == null)) continue;
                    Bounds pb = ComputeBounds(pt.Positions);
                    float sc = pb.size.y * 10f + pt.Indices.Length * 0.001f;
                    if (sc > bestScore) { bestScore = sc; best = i; }
                }
                lod0Idxs.Add(best);
            }

            // Compute combined raw bounds across selected LOD0 parts
            Bounds rawBounds = new Bounds();
            bool hasBounds = false;
            foreach (int idx in lod0Idxs)
            {
                foreach (Vector3 p in parts[idx].Positions)
                {
                    if (!hasBounds) { rawBounds = new Bounds(p, Vector3.zero); hasBounds = true; }
                    else rawBounds.Encapsulate(p);
                }
            }

            // For bridges & Great Wall gate: rotate 90 deg around +Y if longer axis is Z so span is strictly along +X!
            bool rotate90Y = spec.AlignLongAxisToX && rawBounds.size.z > rawBounds.size.x * 1.05f;
            float centerX = rawBounds.center.x;
            float centerZ = rawBounds.center.z;
            float rawFootprint = Mathf.Max(rawBounds.size.x, rawBounds.size.z, 0.1f);
            float scale = spec.TargetFootprint / rawFootprint;

            // Ground pivot at raw y=0 (unless model floats above y=0.08, in which case pull base gently to 0)
            float groundY = rawBounds.min.y > 0.08f ? rawBounds.min.y : 0f;

            // Group selected LOD0 parts by (Diffuse, UniqueAo, IsAtlas) to minimize submeshes & draw calls
            List<string> groupKeys = new List<string>();
            Dictionary<string, List<int>> groups = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
            foreach (int idx in lod0Idxs)
            {
                AssetSetting st = (idx < settings.Count && !settings[idx].IsDecal) ? settings[idx] : firstValidLod0Setting;
                string key = st != null
                    ? ((st.Diffuse ?? "") + "|" + (st.UniqueAo ?? "") + "|" + (st.IsAtlas ? "A" : "S"))
                    : "default";
                if (!groups.TryGetValue(key, out List<int> list))
                {
                    list = new List<int>();
                    groups[key] = list;
                    groupKeys.Add(key);
                }
                list.Add(idx);
            }

            List<Vector3> outV = new List<Vector3>();
            List<Vector3> outN = new List<Vector3>();
            List<Vector4> outT = new List<Vector4>();
            List<Vector2> outU0 = new List<Vector2>();
            List<Vector2> outU2 = new List<Vector2>();
            List<Color> outC = new List<Color>();
            List<int[]> subTris = new List<int[]>();
            List<Material> materials = new List<Material>();

            for (int g = 0; g < groupKeys.Count; g++)
            {
                List<int> pIdxs = groups[groupKeys[g]];
                AssetSetting st = (pIdxs[0] < settings.Count && !settings[pIdxs[0]].IsDecal) ? settings[pIdxs[0]] : firstValidLod0Setting;
                bool useAtlas = st != null && st.IsAtlas;

                List<int> gTris = new List<int>();
                List<Vector2> sampleUvs = new List<Vector2>();
                bool anyHasUv2 = false;

                foreach (int pi in pIdxs)
                {
                    PdxPart pt = parts[pi];
                    int baseV = outV.Count;
                    int vc = pt.Positions.Length;
                    bool swapUv = useAtlas && pt.Uv1 != null && pt.Uv1.Length == vc;
                    if (swapUv) anyHasUv2 = true;
                    Vector2[] primUv = swapUv ? pt.Uv1 : (pt.Uv0 ?? pt.Uv1);
                    Vector2[] secUv = swapUv ? pt.Uv0 : (pt.Uv1 ?? pt.Uv0);

                    for (int i = 0; i < vc; i++)
                    {
                        Vector3 p = pt.Positions[i];
                        Vector3 lp = new Vector3((p.x - centerX) * scale, (p.y - groundY) * scale * spec.YReadabilityScale, (p.z - centerZ) * scale);
                        if (rotate90Y) lp = new Vector3(lp.z, lp.y, -lp.x); // det=+1 around +Y!
                        outV.Add(lp);

                        Vector3 n = (pt.Normals != null && pt.Normals.Length == vc) ? pt.Normals[i] : Vector3.up;
                        if (Mathf.Abs(spec.YReadabilityScale - 1.0f) > 0.001f)
                            n = new Vector3(n.x, n.y / spec.YReadabilityScale, n.z).normalized;
                        if (rotate90Y) n = new Vector3(n.z, n.y, -n.x);
                        outN.Add(n.normalized);

                        Vector4 t4 = (pt.Tangents != null && pt.Tangents.Length == vc) ? pt.Tangents[i] : new Vector4(1, 0, 0, 1);
                        Vector3 td = new Vector3(t4.x, t4.y, t4.z);
                        if (rotate90Y) td = new Vector3(td.z, td.y, -td.x);
                        outT.Add(new Vector4(td.x, td.y, td.z, t4.w));

                        Vector2 u0 = (primUv != null && primUv.Length == vc) ? primUv[i] : Vector2.zero;
                        Vector2 u2 = (secUv != null && secUv.Length == vc) ? secUv[i] : u0;
                        outU0.Add(u0);
                        outU2.Add(u2);
                        outC.Add(Color.white);
                        sampleUvs.Add(u0);
                    }

                    for (int t = 0; t < pt.Indices.Length; t++)
                        gTris.Add(baseV + pt.Indices[t]);
                }

                subTris.Add(gTris.ToArray());

                string diffFile = (st != null && !string.IsNullOrEmpty(st.Diffuse)) ? st.Diffuse : "building_western_atlas_diffuse.dds";
                string normFile = (st != null && !string.IsNullOrEmpty(st.Normal)) ? st.Normal : "building_western_atlas_normal.dds";
                string propFile = (st != null && !string.IsNullOrEmpty(st.Specular)) ? st.Specular : "building_western_atlas_properties.dds";
                string uniqFile = (st != null && !string.IsNullOrEmpty(st.UniqueAo)) ? st.UniqueAo : null;

                Texture2D diffTex = ImportAutoDds(meshDir, diffFile, isSrgb: true);
                Texture2D normTex = ImportAutoDds(meshDir, normFile, isSrgb: false);
                Texture2D propTex = ImportAutoDds(meshDir, propFile, isSrgb: false);
                Texture2D uniqTex = (!string.IsNullOrEmpty(uniqFile) && anyHasUv2) ? ImportAutoDds(meshDir, uniqFile, isSrgb: false) : null;

                // Measure actual sampled diffuse sRGB luminance and auto-calibrate _BaseColor (ZERO dark buildings!)
                float avgLuma = MeasureSampledLuma(diffTex, sampleUvs);
                float targetLuma = spec.Category == "wonder" ? 0.54f : 0.52f;
                float lift = Mathf.Clamp(targetLuma / Mathf.Max(avgLuma, 0.16f), 1.15f, 2.35f);
                Color baseCol = new Color(lift, lift * 0.97f, lift * 0.93f, 1.0f);

                string matPath = Tier3Dir + "/" + spec.Id + (groupKeys.Count > 1 ? ("_Mat" + g) : "") + ".mat";
                Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                if (mat == null) { mat = new Material(buildingShader); AssetDatabase.CreateAsset(mat, matPath); }
                else mat.shader = buildingShader;

                mat.name = spec.Id + (groupKeys.Count > 1 ? ("_Mat" + g) : "");
                mat.enableInstancing = true;
                mat.SetTexture("_BaseMap", diffTex);
                mat.SetTexture("_NormalMap", normTex);
                mat.SetTexture("_PropertiesMap", propTex);
                if (uniqTex != null) mat.SetTexture("_UniqueMap", uniqTex);
                mat.SetTexture("_CK3EnvMap", envCubemap);
                mat.SetFloat("_UseUniqueAO", (uniqTex != null && anyHasUv2) ? 1.0f : 0.0f);
                mat.SetFloat("_UniqueAoStrength", 0.48f);
                mat.SetFloat("_UseVertexColor", 0.0f);
                mat.SetColor("_BaseColor", baseCol);
                mat.SetColor("_InstanceColor", Color.white);
                mat.SetFloat("_UserTintStrength", spec.UserTintStrength);
                mat.SetFloat("_BaseTintStrength", spec.Category == "wonder" ? 0.04f : 0.10f);
                mat.SetFloat("_Cutoff", 0.0f);
                mat.SetFloat("_FadeAlpha", 1.0f);
                mat.SetVector("_SunDir", new Vector4(-2.8f, 1.2f, -2.6f, 0f));
                mat.SetColor("_SunColor", new Color(1.0f, 0.94f, 0.86f, 1f));
                mat.SetFloat("_SunIntensity", 3.15f);
                mat.SetColor("_SkyAmbient", new Color(0.48f, 0.52f, 0.56f, 1f));
                mat.SetColor("_GroundAmbient", new Color(0.28f, 0.24f, 0.19f, 1f));
                mat.SetFloat("_IblScale", 0.46f);
                mat.SetFloat("_Exposure", 1.46f);
                mat.SetFloat("_Contrast", 1.04f);
                mat.SetFloat("_Warmth", 0.0f);
                mat.SetFloat("_Brightness", 1.0f);
                mat.renderQueue = (int)RenderQueue.Geometry + 18;
                EditorUtility.SetDirty(mat);
                materials.Add(mat);

                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "[CK3Tier3]   {0} sub[{1}] tris={2} diffLuma={3:F3} lift={4:F2} ao={5} diff={6}",
                    spec.Id, g, gTris.Count / 3, avgLuma, lift, uniqTex != null, diffFile));
            }

            Mesh mesh = new Mesh
            {
                name = spec.Id,
                indexFormat = outV.Count > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16
            };
            mesh.SetVertices(outV);
            mesh.SetNormals(outN);
            mesh.SetTangents(outT);
            mesh.SetUVs(0, outU0);
            mesh.SetUVs(1, outU2);
            mesh.SetColors(outC);
            mesh.subMeshCount = subTris.Count;
            for (int sm = 0; sm < subTris.Count; sm++) mesh.SetTriangles(subTris[sm], sm, false);
            mesh.RecalculateBounds();

            string meshAssetPath = Tier3Dir + "/" + spec.Id + ".asset";
            mesh = CK3TabletopBundleBuilder.SaveOrReplaceAsset(mesh, meshAssetPath);

            // Optional LOD1 extraction (spatial weld per submesh when single-submesh & heavy > 400 tris)
            string lod1AssetPath = null;
            int lod1Tris = 0;
            int totalTris = 0;
            for (int sm = 0; sm < subTris.Count; sm++) totalTris += subTris[sm].Length / 3;

            if (spec.BuildLod1 && totalTris > 320 && mesh.subMeshCount == 1)
            {
                Mesh lod1 = SimplifyMeshSpatial(mesh, spec.Id + "_LOD1", targetRatio: 0.38f);
                lod1AssetPath = Tier3Dir + "/" + spec.Id + "_LOD1.asset";
                lod1 = CK3TabletopBundleBuilder.SaveOrReplaceAsset(lod1, lod1AssetPath);
                lod1Tris = (int)(lod1.GetIndexCount(0) / 3);
            }

            // Save clean root Prefab
            string prefabPath = Tier3Dir + "/" + spec.Id + ".prefab";
            GameObject root = new GameObject(spec.Id);
            try
            {
                root.AddComponent<MeshFilter>().sharedMesh = mesh;
                MeshRenderer mr = root.AddComponent<MeshRenderer>();
                mr.sharedMaterials = materials.ToArray();
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }

            Bounds nb = mesh.bounds;
            return new Tier3BuildingMetric
            {
                Id = spec.Id,
                Category = spec.Category,
                ArchStyle = spec.ArchStyle,
                PrefabAssetPath = prefabPath,
                MeshAssetPath = meshAssetPath,
                Lod1MeshAssetPath = lod1AssetPath,
                VertexCount = mesh.vertexCount,
                TriangleCount = totalTris,
                Lod1TriangleCount = lod1Tris,
                SubMeshCount = mesh.subMeshCount,
                NormalizedFootprint = Mathf.Max(nb.size.x, nb.size.z),
                NormalizedHeight = nb.max.y,
                NormalizedBoundsMin = nb.min,
                NormalizedBoundsMax = nb.max
            };
        }

        private static Tier3BuildingMetric BuildWallSegment(
            string id,
            bool isWood,
            Shader buildingShader,
            Texture2D customDiff,
            Texture2D customNorm,
            Texture2D customProps,
            Cubemap envCubemap)
        {
            List<Vector3> verts = new List<Vector3>();
            List<Vector3> norms = new List<Vector3>();
            List<Vector4> tans = new List<Vector4>();
            List<Vector2> uvs = new List<Vector2>();
            List<Color> cols = new List<Color>();
            List<int> tris = new List<int>();

            // Custom Trim Atlas Quadrants:
            // Q0 (0..0.5, 0..0.5) = Ashlar Stone Masonry, Q3 (0.5..1, 0.5..1) = Weathered Oak Planks
            Rect uvStone = new Rect(0.02f, 0.02f, 0.46f, 0.46f);
            Rect uvWood = new Rect(0.52f, 0.52f, 0.46f, 0.46f);

            if (!isWood)
            {
                // Crenellated medieval ashlar stone wall segment (span X = 1.05, depth Z = 0.44, height Y = 0.72, buried foundation -0.22)
                Color stoneTint = new Color(0.94f, 0.92f, 0.88f, 0.12f);
                Color battlementTint = new Color(0.98f, 0.96f, 0.92f, 0.18f);
                // Main thick masonry wall body + buried foundation
                AddBox(verts, norms, tans, uvs, cols, tris, new Vector3(0f, 0.19f, 0f), new Vector3(1.05f, 0.82f, 0.42f), uvStone, stoneTint);
                // Slight flared base plinth
                AddBox(verts, norms, tans, uvs, cols, tris, new Vector3(0f, -0.05f, 0f), new Vector3(1.08f, 0.34f, 0.48f), uvStone, stoneTint);
                // Top parapet walkway ledge
                AddBox(verts, norms, tans, uvs, cols, tris, new Vector3(0f, 0.61f, 0f), new Vector3(1.06f, 0.06f, 0.46f), uvStone, battlementTint);
                // 3 crenellation merlons on front & back edges
                for (int m = -1; m <= 1; m++)
                {
                    float mx = m * 0.34f;
                    AddBox(verts, norms, tans, uvs, cols, tris, new Vector3(mx, 0.71f,  0.16f), new Vector3(0.20f, 0.16f, 0.12f), uvStone, battlementTint);
                    AddBox(verts, norms, tans, uvs, cols, tris, new Vector3(mx, 0.71f, -0.16f), new Vector3(0.20f, 0.16f, 0.12f), uvStone, battlementTint);
                }
            }
            else
            {
                // Sharpened oak timber palisade wall segment (span X = 1.05, depth Z = 0.32, height Y = 0.68, buried -0.22)
                Color woodLight = new Color(1.02f, 0.94f, 0.84f, 0.10f);
                Color woodDark = new Color(0.86f, 0.78f, 0.68f, 0.08f);
                // 6 sturdy vertical timber stakes with alternating slight height variation
                for (int s = 0; s < 6; s++)
                {
                    float sx = -0.44f + s * 0.176f;
                    float h = 0.82f + (s % 2 == 0 ? 0.07f : 0.0f);
                    AddBox(verts, norms, tans, uvs, cols, tris, new Vector3(sx, -0.22f + h * 0.5f, 0f), new Vector3(0.155f, h, 0.18f), uvWood, s % 2 == 0 ? woodLight : woodDark);
                    // Pointed top cap
                    AddBox(verts, norms, tans, uvs, cols, tris, new Vector3(sx, -0.22f + h + 0.045f, 0f), new Vector3(0.09f, 0.09f, 0.10f), uvWood, woodLight);
                }
                // Two horizontal cross-beams binding the palisade logs
                AddBox(verts, norms, tans, uvs, cols, tris, new Vector3(0f, 0.18f, 0f), new Vector3(1.06f, 0.09f, 0.28f), uvWood, woodDark);
                AddBox(verts, norms, tans, uvs, cols, tris, new Vector3(0f, 0.44f, 0f), new Vector3(1.06f, 0.09f, 0.28f), uvWood, woodDark);
            }

            Mesh mesh = new Mesh { name = id };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetTangents(tans);
            mesh.SetUVs(0, uvs);
            mesh.SetUVs(1, uvs);
            mesh.SetColors(cols);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();

            string meshPath = Tier3Dir + "/" + id + ".asset";
            mesh = CK3TabletopBundleBuilder.SaveOrReplaceAsset(mesh, meshPath);

            string matPath = Tier3Dir + "/" + id + ".mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null) { mat = new Material(buildingShader); AssetDatabase.CreateAsset(mat, matPath); }
            else mat.shader = buildingShader;

            mat.name = id;
            mat.enableInstancing = true;
            mat.SetTexture("_BaseMap", customDiff);
            mat.SetTexture("_NormalMap", customNorm);
            mat.SetTexture("_PropertiesMap", customProps);
            mat.SetTexture("_CK3EnvMap", envCubemap);
            mat.SetFloat("_UseUniqueAO", 0.0f);
            mat.SetFloat("_UseVertexColor", 1.0f);
            mat.SetColor("_BaseColor", isWood ? new Color(1.22f, 1.16f, 1.08f, 1f) : new Color(1.18f, 1.16f, 1.14f, 1f));
            mat.SetColor("_InstanceColor", Color.white);
            mat.SetFloat("_UserTintStrength", 0.25f);
            mat.SetFloat("_BaseTintStrength", 0.08f);
            mat.SetFloat("_Cutoff", 0.0f);
            mat.SetFloat("_FadeAlpha", 1.0f);
            mat.SetVector("_SunDir", new Vector4(-2.8f, 1.2f, -2.6f, 0f));
            mat.SetColor("_SunColor", new Color(1.0f, 0.94f, 0.86f, 1f));
            mat.SetFloat("_SunIntensity", 3.15f);
            mat.SetColor("_SkyAmbient", new Color(0.48f, 0.52f, 0.56f, 1f));
            mat.SetColor("_GroundAmbient", new Color(0.28f, 0.24f, 0.19f, 1f));
            mat.SetFloat("_IblScale", 0.46f);
            mat.SetFloat("_Exposure", 1.46f);
            mat.SetFloat("_Contrast", 1.04f);
            mat.SetFloat("_Warmth", 0.0f);
            mat.SetFloat("_Brightness", 1.0f);
            mat.renderQueue = (int)RenderQueue.Geometry + 18;
            EditorUtility.SetDirty(mat);

            string prefabPath = Tier3Dir + "/" + id + ".prefab";
            GameObject root = new GameObject(id);
            try
            {
                root.AddComponent<MeshFilter>().sharedMesh = mesh;
                MeshRenderer mr = root.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }

            return new Tier3BuildingMetric
            {
                Id = id,
                Category = "wall",
                ArchStyle = "Generic",
                PrefabAssetPath = prefabPath,
                MeshAssetPath = meshPath,
                VertexCount = mesh.vertexCount,
                TriangleCount = tris.Count / 3,
                SubMeshCount = 1,
                NormalizedFootprint = Mathf.Max(mesh.bounds.size.x, mesh.bounds.size.z),
                NormalizedHeight = mesh.bounds.max.y,
                NormalizedBoundsMin = mesh.bounds.min,
                NormalizedBoundsMax = mesh.bounds.max
            };
        }

        private static void AddBox(
            List<Vector3> verts, List<Vector3> norms, List<Vector4> tans, List<Vector2> uvs, List<Color> cols, List<int> tris,
            Vector3 center, Vector3 size, Rect uvRect, Color col)
        {
            Vector3 h = size * 0.5f;
            Vector3[] p =
            {
                center + new Vector3(-h.x, -h.y,  h.z), // 0 FLB
                center + new Vector3( h.x, -h.y,  h.z), // 1 FRB
                center + new Vector3( h.x,  h.y,  h.z), // 2 FRT
                center + new Vector3(-h.x,  h.y,  h.z), // 3 FLT
                center + new Vector3(-h.x, -h.y, -h.z), // 4 BLB
                center + new Vector3( h.x, -h.y, -h.z), // 5 BRB
                center + new Vector3( h.x,  h.y, -h.z), // 6 BRT
                center + new Vector3(-h.x,  h.y, -h.z)  // 7 BLT
            };
            // Unity left-handed outward winding: cross(v1-v0, v2-v0) points strictly outward!
            AddQuad(verts, norms, tans, uvs, cols, tris, p[0], p[3], p[2], p[1], Vector3.forward, new Vector4(1, 0, 0, 1), uvRect, col);  // +Z
            AddQuad(verts, norms, tans, uvs, cols, tris, p[5], p[6], p[7], p[4], Vector3.back,    new Vector4(-1, 0, 0, 1), uvRect, col); // -Z
            AddQuad(verts, norms, tans, uvs, cols, tris, p[1], p[2], p[6], p[5], Vector3.right,   new Vector4(0, 0, -1, 1), uvRect, col); // +X
            AddQuad(verts, norms, tans, uvs, cols, tris, p[4], p[7], p[3], p[0], Vector3.left,    new Vector4(0, 0, 1, 1), uvRect, col);  // -X
            AddQuad(verts, norms, tans, uvs, cols, tris, p[3], p[7], p[6], p[2], Vector3.up,      new Vector4(1, 0, 0, 1), uvRect, col);  // +Y
        }

        private static void AddQuad(
            List<Vector3> verts, List<Vector3> norms, List<Vector4> tans, List<Vector2> uvs, List<Color> cols, List<int> tris,
            Vector3 v0, Vector3 v1, Vector3 v2, Vector3 v3, Vector3 n, Vector4 tan, Rect uvRect, Color col)
        {
            int b = verts.Count;
            verts.Add(v0); verts.Add(v1); verts.Add(v2); verts.Add(v3);
            norms.Add(n);  norms.Add(n);  norms.Add(n);  norms.Add(n);
            tans.Add(tan); tans.Add(tan); tans.Add(tan); tans.Add(tan);
            uvs.Add(new Vector2(uvRect.xMin, uvRect.yMin));
            uvs.Add(new Vector2(uvRect.xMin, uvRect.yMax));
            uvs.Add(new Vector2(uvRect.xMax, uvRect.yMax));
            uvs.Add(new Vector2(uvRect.xMax, uvRect.yMin));
            cols.Add(col); cols.Add(col); cols.Add(col); cols.Add(col);
            tris.Add(b); tris.Add(b + 1); tris.Add(b + 2);
            tris.Add(b); tris.Add(b + 2); tris.Add(b + 3);
        }

        public static void RenderTier3ContactSheet()
        {
            string outPngPath = @"C:\Users\24908\.gemini\antigravity\brain\28b8f143-01f0-467b-aaec-41652fdd4770\scratch\tier3_buildings_contact_sheet.png";
            // 7 cols x 4 rows = 28 slots (all 28 Tier 3 models, each normalized visually to cell size so every building, wall, bridge & wonder is crystal clear!)
            List<string> allIds = new List<string>();
            foreach (ModelSpec s in Ck3Specs) allIds.Add(s.Id);
            allIds.Add("CK3Wall_Stone");
            allIds.Add("CK3Wall_Wood");

            int cols = 7, rows = 4, cell = 240;
            int W = cols * cell, H = rows * cell;
            RenderTexture rt = RenderTexture.GetTemporary(W, H, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            GameObject camGo = new GameObject("__Tier3AuditCam");
            Camera cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.34f, 0.42f, 0.19f, 1.0f);
            cam.orthographic = true;
            cam.orthographicSize = 3.2f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 60f;
            cam.targetTexture = rt;
            camGo.transform.position = new Vector3(0f, -4.5f, -12.0f);
            camGo.transform.LookAt(Vector3.zero, Vector3.up);

            Shader.SetGlobalFloat("_CK3SnowAmount", 0f);
            Shader.SetGlobalFloat("_CK3NightAmount", 0f);
            Shader.SetGlobalColor("_CK3AgeTint", Color.white);
            Shader.SetGlobalFloat("_CK3CloudShadowStrength", 0f);

            List<GameObject> spawned = new List<GameObject>();
            try
            {
                for (int i = 0; i < allIds.Count; i++)
                {
                    int col = i % cols;
                    int row = i / cols;
                    float x = (col - 3.0f) * 1.48f;
                    float y = (1.5f - row) * 1.48f;

                    GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Tier3Dir + "/" + allIds[i] + ".prefab");
                    if (prefab == null) continue;
                    GameObject inst = Object.Instantiate(prefab);
                    MeshFilter mf = inst.GetComponent<MeshFilter>();
                    float fp = mf != null && mf.sharedMesh != null ? Mathf.Max(mf.sharedMesh.bounds.size.x, mf.sharedMesh.bounds.size.z, 0.1f) : 1f;
                    float fitScale = 1.05f / fp; // Fit wonders & buildings alike neatly inside their grid cell!
                    inst.transform.position = new Vector3(x, y, 0f);
                    // Bridges & walls kept at yaw=0 to confirm +X alignment; buildings/wonders angled 30 deg for 3/4 view
                    float yaw = (allIds[i].Contains("Bridge") || allIds[i].Contains("Wall")) ? 0f : 30f;
                    inst.transform.rotation = Quaternion.Euler(-90f, yaw, 0f);
                    inst.transform.localScale = new Vector3(fitScale, fitScale, fitScale);
                    spawned.Add(inst);
                }

                cam.Render();
                RenderTexture prev = RenderTexture.active;
                RenderTexture.active = rt;
                Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, false, false);
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;

                Directory.CreateDirectory(Path.GetDirectoryName(outPngPath));
                File.WriteAllBytes(outPngPath, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                Debug.Log("[CK3Tier3] Saved contact sheet: " + outPngPath);
            }
            finally
            {
                foreach (GameObject go in spawned) Object.DestroyImmediate(go);
                Object.DestroyImmediate(camGo);
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        private static Texture2D ImportAutoDds(string localDir, string fileName, bool isSrgb)
        {
            string srcPath = Path.Combine(localDir, fileName);
            if (!File.Exists(srcPath))
            {
                string leaf = Path.GetFileName(fileName);
                if (!_ddsIndex.TryGetValue(leaf, out srcPath))
                    throw new FileNotFoundException("Tier3 texture missing: " + fileName + " (from " + localDir + ")");
            }

            string fourCC = ReadDdsFourCC(srcPath);
            string baseName = Path.GetFileNameWithoutExtension(srcPath);
            if (fourCC == "DX10")
            {
                string pngAsset = Tier3TexDir + "/" + baseName + "_vflip.png";
                Texture2D existing = AssetDatabase.LoadAssetAtPath<Texture2D>(pngAsset);
                if (existing != null) return existing;

                string tempDds = Tier3TexDir + "/" + baseName + "_dx10src.dds";
                Texture2D raw = CK3TabletopBundleBuilder.ImportTexture2DDds(srcPath, tempDds, isSrgb: isSrgb, wrapMode: TextureWrapMode.Repeat);
                Texture2D flipped = CK3NaturalPropsBuilder.CreateVerticallyFlippedPng(raw, pngAsset, isSrgb: isSrgb);
                AssetDatabase.DeleteAsset(tempDds);
                Debug.Log("[CK3Tier3] Auto-DX10 vflip: " + Path.GetFileName(srcPath) + " -> " + pngAsset);
                return flipped;
            }

            string destAsset = Tier3TexDir + "/" + Path.GetFileName(srcPath);
            return CK3TabletopBundleBuilder.ImportTexture2DDds(srcPath, destAsset, isSrgb: isSrgb, wrapMode: TextureWrapMode.Repeat);
        }

        private static float MeasureSampledLuma(Texture2D tex, List<Vector2> uvs)
        {
            RenderTexture rt = RenderTexture.GetTemporary(tex.width, tex.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture prev = RenderTexture.active;
            Texture2D tmp = new Texture2D(tex.width, tex.height, TextureFormat.RGBA32, false, false);
            try
            {
                Graphics.Blit(tex, rt);
                RenderTexture.active = rt;
                tmp.ReadPixels(new Rect(0, 0, tex.width, tex.height), 0, 0);
                tmp.Apply(false, false);
                Color32[] px = tmp.GetPixels32();
                int w = tex.width, h = tex.height;
                double sum = 0;
                int cnt = 0;
                int step = Math.Max(1, uvs.Count / 1500);
                for (int i = 0; i < uvs.Count; i += step)
                {
                    Vector2 uv = uvs[i];
                    float u = uv.x - Mathf.Floor(uv.x);
                    float v = uv.y - Mathf.Floor(uv.y);
                    int x = Mathf.Clamp(Mathf.FloorToInt(u * w), 0, w - 1);
                    int y = Mathf.Clamp(Mathf.FloorToInt(v * h), 0, h - 1);
                    Color32 c = px[y * w + x];
                    sum += (0.299 * c.r + 0.587 * c.g + 0.114 * c.b) / 255.0;
                    cnt++;
                }
                return cnt > 0 ? (float)(sum / cnt) : 0.30f;
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                Object.DestroyImmediate(tmp);
            }
        }

        private static Mesh SimplifyMeshSpatial(Mesh src, string newName, float targetRatio)
        {
            Vector3[] srcV = src.vertices;
            Vector3[] srcN = src.normals;
            Vector4[] srcT = src.tangents;
            Vector2[] srcU0 = src.uv;
            Vector2[] srcU2 = src.uv2;
            Color[] srcC = src.colors;
            int[] srcTri = src.triangles;
            int targetTris = Mathf.Max(48, Mathf.RoundToInt((srcTri.Length / 3) * targetRatio));

            float sizeSpan = Mathf.Max(src.bounds.size.x, src.bounds.size.z, 0.5f);
            float lo = 0.008f * sizeSpan, hi = 0.24f * sizeSpan, bestCell = 0.055f * sizeSpan;
            int bestDiff = int.MaxValue;
            for (int iter = 0; iter < 10; iter++)
            {
                float mid = (lo + hi) * 0.5f;
                int c = CountWelded(srcV, srcTri, mid);
                int diff = Mathf.Abs(c - targetTris);
                if (c >= 36 && diff < bestDiff) { bestDiff = diff; bestCell = mid; }
                if (c > targetTris) lo = mid; else hi = mid;
            }

            float inv = 1.0f / bestCell;
            Dictionary<long, int> cellMap = new Dictionary<long, int>(srcV.Length);
            int[] remap = new int[srcV.Length];
            List<Vector3> outV = new List<Vector3>();
            List<Vector3> outN = new List<Vector3>();
            List<Vector4> outT = new List<Vector4>();
            List<Vector2> outU0 = new List<Vector2>();
            List<Vector2> outU2 = new List<Vector2>();
            List<Color> outC = new List<Color>();

            for (int i = 0; i < srcV.Length; i++)
            {
                long key = QuantKey(srcV[i], inv);
                if (!cellMap.TryGetValue(key, out int idx))
                {
                    idx = outV.Count;
                    cellMap[key] = idx;
                    outV.Add(srcV[i]);
                    outN.Add(i < srcN.Length ? srcN[i] : Vector3.up);
                    outT.Add(i < srcT.Length ? srcT[i] : new Vector4(1, 0, 0, 1));
                    outU0.Add(i < srcU0.Length ? srcU0[i] : Vector2.zero);
                    outU2.Add(i < srcU2.Length ? srcU2[i] : Vector2.zero);
                    outC.Add(i < srcC.Length ? srcC[i] : Color.white);
                }
                remap[i] = idx;
            }

            List<int> outTri = new List<int>(srcTri.Length / 2);
            for (int t = 0; t < srcTri.Length; t += 3)
            {
                int a = remap[srcTri[t]], b = remap[srcTri[t + 1]], c = remap[srcTri[t + 2]];
                if (a != b && b != c && a != c) { outTri.Add(a); outTri.Add(b); outTri.Add(c); }
            }

            Mesh m = new Mesh { name = newName, indexFormat = outV.Count > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            m.SetVertices(outV); m.SetNormals(outN); m.SetTangents(outT);
            m.SetUVs(0, outU0); m.SetUVs(1, outU2); m.SetColors(outC);
            m.subMeshCount = 1; m.SetTriangles(outTri, 0, false); m.RecalculateBounds();
            return m;
        }

        private static int CountWelded(Vector3[] v, int[] tri, float cell)
        {
            float inv = 1.0f / cell;
            int cnt = 0;
            for (int t = 0; t < tri.Length; t += 3)
            {
                long a = QuantKey(v[tri[t]], inv);
                long b = QuantKey(v[tri[t + 1]], inv);
                long c = QuantKey(v[tri[t + 2]], inv);
                if (a != b && b != c && a != c) cnt++;
            }
            return cnt;
        }

        private static long QuantKey(Vector3 p, float inv)
        {
            long x = Mathf.RoundToInt(p.x * inv) + 524288L;
            long y = Mathf.RoundToInt(p.y * inv) + 524288L;
            long z = Mathf.RoundToInt(p.z * inv) + 524288L;
            return (x << 40) ^ (y << 20) ^ z;
        }

        private static Bounds ComputeBounds(Vector3[] pts)
        {
            Bounds b = new Bounds(pts[0], Vector3.zero);
            for (int i = 1; i < pts.Length; i++) b.Encapsulate(pts[i]);
            return b;
        }

        private static Dictionary<string, string> BuildDdsIndex()
        {
            Dictionary<string, string> idx = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string f in Directory.GetFiles(Ck3ModelsRoot, "*.dds", SearchOption.AllDirectories))
            {
                string leaf = Path.GetFileName(f);
                if (!idx.ContainsKey(leaf)) idx[leaf] = f;
            }
            return idx;
        }

        private static Dictionary<string, string> BuildAssetFileCache()
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string f in Directory.GetFiles(Ck3ModelsRoot, "*.asset", SearchOption.AllDirectories))
            {
                map[f] = File.ReadAllText(f, Encoding.UTF8);
            }
            return map;
        }

        private static string ReadDdsFourCC(string path)
        {
            byte[] hdr = new byte[128];
            using (FileStream fs = File.OpenRead(path))
            {
                if (fs.Read(hdr, 0, 128) < 128) throw new InvalidDataException("Short DDS: " + path);
            }
            return Encoding.ASCII.GetString(hdr, 84, 4).Trim('\0');
        }

        private static List<AssetSetting> FindAndParseSettings(string fullMeshPath, string meshLeaf)
        {
            string text = null;
            string sibling = Path.ChangeExtension(fullMeshPath, ".asset");
            if (_assetTextCache.TryGetValue(sibling, out string sibText) &&
                sibText.IndexOf(meshLeaf, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                text = sibText;
            }
            else
            {
                foreach (var kv in _assetTextCache)
                {
                    if (kv.Value.IndexOf(meshLeaf, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        text = kv.Value;
                        break;
                    }
                }
            }

            List<AssetSetting> list = new List<AssetSetting>();
            if (string.IsNullOrEmpty(text)) return list;

            // Find the specific pdxmesh = { ... file = "<meshLeaf>" ... } block!
            Regex pdxMeshRx = new Regex(@"\bpdxmesh\s*=\s*\{", RegexOptions.CultureInvariant);
            string meshBlock = text;
            int s = 0;
            while (s < text.Length)
            {
                Match m = pdxMeshRx.Match(text, s);
                if (!m.Success) break;
                int open = m.Index + m.Length - 1;
                int close = FindMatchingBrace(text, open);
                if (close < 0) break;
                string body = text.Substring(open + 1, close - open - 1);
                if (body.IndexOf(meshLeaf, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    meshBlock = body;
                    break;
                }
                s = close + 1;
            }

            Regex msRx = new Regex(@"\bmeshsettings\s*=\s*\{", RegexOptions.CultureInvariant);
            int search = 0;
            while (search < meshBlock.Length)
            {
                Match m = msRx.Match(meshBlock, search);
                if (!m.Success) break;
                int open = m.Index + m.Length - 1;
                int close = FindMatchingBrace(meshBlock, open);
                if (close < 0) break;
                string body = meshBlock.Substring(open + 1, close - open - 1);
                search = close + 1;

                string name = ReadQuoted(body, "name") ?? "";
                string diff = ReadQuoted(body, "texture_diffuse") ?? "";
                string norm = ReadQuoted(body, "texture_normal") ?? "";
                string spec = ReadQuoted(body, "texture_specular") ?? "";
                string shader = ReadQuoted(body, "shader") ?? "";
                string uniq = null;
                foreach (Match tm in Regex.Matches(body, @"texture\s*=\s*\{\s*file\s*=\s*""([^""]+)""\s*index\s*=\s*(\d+)\s*\}", RegexOptions.CultureInvariant))
                {
                    if (tm.Groups[2].Value == "5") uniq = tm.Groups[1].Value;
                }

                bool isDecal = shader.IndexOf("decal", StringComparison.OrdinalIgnoreCase) >= 0 ||
                               name.IndexOf("decal", StringComparison.OrdinalIgnoreCase) >= 0 ||
                               diff.IndexOf("decal", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isLodHigh = name.IndexOf("LOD1", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 name.IndexOf("LOD_1", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 name.IndexOf("LOD2", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 name.IndexOf("LOD_2", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 name.IndexOf("LOD3", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 name.IndexOf("LOD_3", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isAtlas = shader.IndexOf("atlas", StringComparison.OrdinalIgnoreCase) >= 0;

                list.Add(new AssetSetting
                {
                    Name = name,
                    Diffuse = diff,
                    Normal = norm,
                    Specular = spec,
                    UniqueAo = uniq,
                    Shader = shader,
                    IsDecal = isDecal,
                    IsLod1OrHigher = isLodHigh,
                    IsAtlas = isAtlas
                });
            }
            return list;
        }

        private static int FindMatchingBrace(string text, int openIndex)
        {
            int depth = 0;
            bool inQuotes = false;
            for (int i = openIndex; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '"') inQuotes = !inQuotes;
                if (inQuotes) continue;
                if (c == '{') depth++;
                else if (c == '}') { depth--; if (depth == 0) return i; }
            }
            return -1;
        }

        private static string ReadQuoted(string body, string field)
        {
            Match m = Regex.Match(body, @"(?:^|\s)" + Regex.Escape(field) + @"\s*=\s*""([^""]+)""", RegexOptions.CultureInvariant);
            return m.Success ? m.Groups[1].Value : null;
        }

        private static List<PdxPart> ReadAllPdxParts(string meshPath)
        {
            byte[] bytes = File.ReadAllBytes(meshPath);
            List<PdxPart> parts = new List<PdxPart>();
            PdxPart part = null;
            int off = 4;

            while (off + 4 < bytes.Length)
            {
                if (bytes[off] == (byte)'[')
                {
                    off++;
                    while (off < bytes.Length && bytes[off] == (byte)'[') off++;
                    while (off < bytes.Length && bytes[off] != 0) off++;
                    if (off < bytes.Length && bytes[off] == 0) off++;
                    continue;
                }
                if (bytes[off] != (byte)'!') { off++; continue; }

                int kLen = bytes[off + 1];
                if (kLen <= 0 || kLen > 64 || off + 2 + kLen + 5 > bytes.Length) { off++; continue; }
                string key = Encoding.ASCII.GetString(bytes, off + 2, kLen);
                int p = off + 2 + kLen;
                char type = (char)bytes[p];
                int cnt = BitConverter.ToInt32(bytes, p + 1);
                int d = p + 5;
                if (cnt < 0 || cnt > 20000000) { off++; continue; }

                if (type == 'f' && d + cnt * 4 <= bytes.Length)
                {
                    if (key == "p")
                    {
                        if (part != null && part.Positions != null && part.Indices != null && part.Indices.Length > 0)
                            parts.Add(part);
                        part = new PdxPart();
                        float[] vals = new float[cnt];
                        Buffer.BlockCopy(bytes, d, vals, 0, cnt * 4);
                        part.Positions = ToV3(vals);
                    }
                    else if (part != null)
                    {
                        float[] vals = new float[cnt];
                        Buffer.BlockCopy(bytes, d, vals, 0, cnt * 4);
                        if (key == "n") part.Normals = ToV3(vals);
                        else if (key == "ta") part.Tangents = ToV4(vals);
                        else if (key == "u0") part.Uv0 = ToV2Flipped(vals);
                        else if (key == "u1") part.Uv1 = ToV2Flipped(vals);
                    }
                    off = d + cnt * 4;
                    continue;
                }
                if (type == 'i' && d + cnt * 4 <= bytes.Length)
                {
                    if (part != null && key == "tri")
                    {
                        part.Indices = new int[cnt];
                        Buffer.BlockCopy(bytes, d, part.Indices, 0, cnt * 4);
                    }
                    off = d + cnt * 4;
                    continue;
                }
                if (type == 's')
                {
                    int c = d;
                    for (int i = 0; i < cnt && c + 4 <= bytes.Length; i++)
                    {
                        int len = BitConverter.ToInt32(bytes, c);
                        c += 4 + Math.Max(0, len);
                    }
                    off = c;
                    continue;
                }
                off++;
            }

            if (part != null && part.Positions != null && part.Indices != null && part.Indices.Length > 0)
                parts.Add(part);
            return parts;
        }

        private static Vector3[] ToV3(float[] v)
        {
            Vector3[] r = new Vector3[v.Length / 3];
            for (int i = 0; i < r.Length; i++) r[i] = new Vector3(v[i * 3], v[i * 3 + 1], v[i * 3 + 2]);
            return r;
        }

        private static Vector4[] ToV4(float[] v)
        {
            Vector4[] r = new Vector4[v.Length / 4];
            for (int i = 0; i < r.Length; i++) r[i] = new Vector4(v[i * 4], v[i * 4 + 1], v[i * 4 + 2], v[i * 4 + 3]);
            return r;
        }

        private static Vector2[] ToV2Flipped(float[] v)
        {
            Vector2[] r = new Vector2[v.Length / 2];
            for (int i = 0; i < r.Length; i++) r[i] = new Vector2(v[i * 2], 1.0f - v[i * 2 + 1]);
            return r;
        }
    }
}
#endif
