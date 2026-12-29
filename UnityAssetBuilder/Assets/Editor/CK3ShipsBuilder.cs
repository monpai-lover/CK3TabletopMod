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
    internal sealed class ShipAssetMetric
    {
        public string Id;
        public string CultureGroup;
        public string PrefabAssetPath;
        public string MeshAssetPath;
        public int VertexCount;
        public int TriangleCount;
        public int SubMeshCount;
        public Vector3 NormalizedBoundsMin;
        public Vector3 NormalizedBoundsMax;
        public float NormalizedLengthX;
        public float NormalizedBeamY;
        public float NormalizedMastHeightNegZ;
        public float NormalizedDraftPosZ;
        public float RawLengthCk3;
        public float NormalizationScale;
    }

    internal sealed class ShipsBuildResult
    {
        public readonly List<ShipAssetMetric> Ships = new List<ShipAssetMetric>();
        public readonly List<string> ExplicitBundleAssets = new List<string>();
    }

    internal static class CK3ShipsBuilder
    {
        private const string Ck3ShipsRoot = @"D:\SteamLibrary\steamapps\common\Crusader Kings III\game\gfx\models\units\ships";
        private const string AssetRoot = "Assets/CK3Tabletop";
        private const string ShipsAssetDir = AssetRoot + "/Props/Ships";
        private const string ShipsTexDir = ShipsAssetDir + "/Textures";
        public const string ShaderShip3DName = "Custom/CK3Ship3DBuiltin";

        private enum Ck3BowAxis { NegZ, PosZ, NegX, PosX }

        private sealed class ShipSpec
        {
            public readonly string Id;
            public readonly string CultureGroup;
            public readonly string FolderName;
            public readonly Ck3BowAxis BowAxis;
            public readonly float WaterlineBiasCk3Y;

            public ShipSpec(string id, string cultureGroup, string folderName, Ck3BowAxis bowAxis = Ck3BowAxis.NegZ, float waterlineBiasCk3Y = 0f)
            {
                Id = id;
                CultureGroup = cultureGroup;
                FolderName = folderName;
                BowAxis = bowAxis;
                WaterlineBiasCk3Y = waterlineBiasCk3Y;
            }
        }

        private static readonly ShipSpec[] ShipSpecs =
        {
            new ShipSpec("CK3Ship_TGP_Chinese",   "chinese",       "unit_tgp_chinese_ship_01",       Ck3BowAxis.NegZ),
            new ShipSpec("CK3Ship_TGP_Japanese",  "japanese",      "unit_tgp_japanese_ship_01",      Ck3BowAxis.NegZ),
            // Verified visually on contact sheet: SE Asia Jong ship has bow along CK3 +X and twin quarter-rudders at stern (-X)
            new ShipSpec("CK3Ship_TGP_SEAsia",    "se_asia",       "unit_tgp_se_asia_ship_01",       Ck3BowAxis.PosX),
            new ShipSpec("CK3Ship_Western_Cog",   "western",       "unit_western_ship_01_cog",       Ck3BowAxis.NegZ),
            new ShipSpec("CK3Ship_Norse_Knarr",   "norse",         "unit_fp1_ship_01_knarr",         Ck3BowAxis.NegZ),
            new ShipSpec("CK3Ship_Mediterranean", "mediterranean", "unit_fp2_mediterranean_ship_01", Ck3BowAxis.NegZ),
            new ShipSpec("CK3Ship_MENA",          "mena",          "unit_fp2_mena_ship_01",          Ck3BowAxis.NegZ)
        };

        private sealed class ShipPdxPart
        {
            public Vector3[] Positions;
            public Vector3[] Normals;
            public Vector4[] Tangents;
            public Vector2[] Uv0;
            public int[] Indices;
        }

        private sealed class ShipMeshSetting
        {
            public string Name;
            public int Index;
            public string Diffuse;
            public string Normal;
            public string Specular;
            public string Shader;
            public bool IsLod0;
            public bool IsSail;
            public bool NeedsAlphaClip;
        }

        private static Dictionary<string, string> _shipDdsIndex;

        public static ShipsBuildResult BuildAll(Shader shipShader, Cubemap envCubemap)
        {
            if (!Directory.Exists(Ck3ShipsRoot))
                throw new DirectoryNotFoundException("CK3 ships directory not found: " + Ck3ShipsRoot);

            CK3TabletopBundleBuilder.EnsureFolder(AssetRoot + "/Props");
            CK3TabletopBundleBuilder.EnsureFolder(ShipsAssetDir);
            CK3TabletopBundleBuilder.EnsureFolder(ShipsTexDir);

            _shipDdsIndex = BuildDdsIndex();
            ShipsBuildResult result = new ShipsBuildResult();
            result.ExplicitBundleAssets.Add(AssetRoot + "/Shaders/CK3Ship3DBuiltin.shader");

            foreach (ShipSpec spec in ShipSpecs)
            {
                ShipAssetMetric m = BuildSingleShip(spec, shipShader, envCubemap);
                result.Ships.Add(m);
                result.ExplicitBundleAssets.Add(m.PrefabAssetPath);
                result.ExplicitBundleAssets.Add(m.MeshAssetPath);
            }

            Debug.Log("[CK3Ships] Built all " + result.Ships.Count + " cultural 3D ships cleanly.");
            return result;
        }

        public static void VerifyInBundle(AssetBundle bundle)
        {
            string shaderPath = (AssetRoot + "/Shaders/CK3Ship3DBuiltin.shader").ToLowerInvariant();
            Shader s = bundle.LoadAsset<Shader>(shaderPath);
            if (s == null || s.name != ShaderShip3DName || !s.isSupported)
                throw new InvalidOperationException("Ship shader invalid in bundle: " + shaderPath);
            Debug.Log("[CK3Verify] Shader OK: " + s.name + " supported=" + s.isSupported + " passes=" + s.passCount);

            foreach (ShipSpec spec in ShipSpecs)
            {
                string prefabPath = (ShipsAssetDir + "/" + spec.Id + ".prefab").ToLowerInvariant();
                GameObject goByPath = bundle.LoadAsset<GameObject>(prefabPath);
                GameObject goByName = bundle.LoadAsset<GameObject>(spec.Id);
                if (goByPath == null || goByName == null)
                    throw new InvalidOperationException("Ship prefab missing from bundle: " + spec.Id);

                MeshFilter mf = goByPath.GetComponent<MeshFilter>();
                MeshRenderer mr = goByPath.GetComponent<MeshRenderer>();
                if (mf == null || mf.sharedMesh == null || mf.sharedMesh.vertexCount == 0)
                    throw new InvalidOperationException("Ship prefab missing mesh: " + spec.Id);
                if (mr == null || mr.sharedMaterials == null || mr.sharedMaterials.Length != mf.sharedMesh.subMeshCount)
                    throw new InvalidOperationException("Ship prefab material/submesh mismatch: " + spec.Id);

                for (int i = 0; i < mr.sharedMaterials.Length; i++)
                {
                    Material mat = mr.sharedMaterials[i];
                    if (mat == null || mat.shader == null || mat.shader.name != ShaderShip3DName || !mat.shader.isSupported || !mat.enableInstancing)
                        throw new InvalidOperationException("Ship material invalid/non-instanced: " + spec.Id + " mat#" + i);
                    if (mat.GetTexture("_BaseMap") == null || mat.GetTexture("_NormalMap") == null || mat.GetTexture("_PropertiesMap") == null || mat.GetTexture("_CK3EnvMap") == null)
                        throw new InvalidOperationException("Ship material missing core texture: " + spec.Id + " mat#" + i);
                }

                Bounds b = mf.sharedMesh.bounds;
                int totalTris = 0;
                for (int sm = 0; sm < mf.sharedMesh.subMeshCount; sm++) totalTris += (int)(mf.sharedMesh.GetIndexCount(sm) / 3);
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "[CK3Verify] Ship OK: {0,-22} verts={1,4} tris={2,4} subMeshes={3} X=[{4:F2}..{5:F2}] Y=[{6:F2}..{7:F2}] Z=[{8:F2}..{9:F2}]",
                    spec.Id, mf.sharedMesh.vertexCount, totalTris, mf.sharedMesh.subMeshCount,
                    b.min.x, b.max.x, b.min.y, b.max.y, b.min.z, b.max.z));
            }
        }

        private static ShipAssetMetric BuildSingleShip(ShipSpec spec, Shader shipShader, Cubemap envCubemap)
        {
            string dir = Path.Combine(Ck3ShipsRoot, spec.FolderName);
            string meshPath = Path.Combine(dir, spec.FolderName + ".mesh");
            string assetFile = Path.Combine(dir, spec.FolderName + ".asset");
            if (!File.Exists(meshPath)) throw new FileNotFoundException("Ship mesh missing: " + meshPath);
            if (!File.Exists(assetFile)) throw new FileNotFoundException("Ship asset missing: " + assetFile);

            List<ShipPdxPart> rawParts = ReadAllPdxShipParts(meshPath);
            List<ShipMeshSetting> settings = ParseShipMeshSettings(assetFile);

            if (rawParts.Count == 0)
                throw new InvalidDataException("No geometry parts decoded from ship mesh: " + meshPath);

            // Pair mesh parts with meshsettings (PDX exports parts in exact meshsettings declaration order)
            int pairCount = Math.Min(rawParts.Count, settings.Count);
            List<int> lod0Indices = new List<int>();
            for (int i = 0; i < pairCount; i++)
            {
                if (settings[i].IsLod0)
                    lod0Indices.Add(i);
            }
            if (lod0Indices.Count == 0)
            {
                // Fallback if no explicit LOD0 tag (e.g. unit_western_ship_01_cog has no LOD1 at all!)
                for (int i = 0; i < pairCount; i++)
                {
                    string n = settings[i].Name ?? "";
                    if (n.IndexOf("LOD1", StringComparison.OrdinalIgnoreCase) < 0 &&
                        n.IndexOf("LOD2", StringComparison.OrdinalIgnoreCase) < 0 &&
                        n.IndexOf("LOD_1", StringComparison.OrdinalIgnoreCase) < 0 &&
                        n.IndexOf("LOD_2", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        lod0Indices.Add(i);
                    }
                }
            }
            if (lod0Indices.Count == 0) lod0Indices.Add(0);

            // Group LOD0 parts by diffuse texture so parts sharing a texture merge into 1 submesh (minimal DrawCalls!)
            List<string> groupKeys = new List<string>();
            Dictionary<string, List<int>> grouped = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
            foreach (int idx in lod0Indices)
            {
                string key = string.IsNullOrEmpty(settings[idx].Diffuse) ? ("part_" + idx) : settings[idx].Diffuse;
                if (!grouped.TryGetValue(key, out List<int> list))
                {
                    list = new List<int>();
                    grouped[key] = list;
                    groupKeys.Add(key);
                }
                list.Add(idx);
            }

            // Compute combined CK3 bounds across selected LOD0 parts (before rotation)
            Bounds ck3Bounds = new Bounds();
            bool hasCk3Bounds = false;
            foreach (int idx in lod0Indices)
            {
                foreach (Vector3 p in rawParts[idx].Positions)
                {
                    if (!hasCk3Bounds) { ck3Bounds = new Bounds(p, Vector3.zero); hasCk3Bounds = true; }
                    else ck3Bounds.Encapsulate(p);
                }
            }

            // Measure true ship length along its authored CK3 bow axis (NegZ/PosZ -> size.z; NegX/PosX -> size.x)
            bool alongX = spec.BowAxis == Ck3BowAxis.NegX || spec.BowAxis == Ck3BowAxis.PosX;
            float rawLength = Mathf.Max(alongX ? ck3Bounds.size.x : ck3Bounds.size.z, 0.1f);
            float normScale = 1.0f / rawLength;
            float ck3CenterX = ck3Bounds.center.x;
            float ck3CenterZ = ck3Bounds.center.z;
            float ck3WaterY = spec.WaterlineBiasCk3Y;

            // If a ship's mesh floats completely above y=0 (min.y > 0.05), pull waterline to slightly above min.y
            if (ck3Bounds.min.y > 0.05f)
                ck3WaterY = ck3Bounds.min.y + ck3Bounds.size.y * 0.06f;

            List<Vector3> outVerts = new List<Vector3>();
            List<Vector3> outNorms = new List<Vector3>();
            List<Vector4> outTans = new List<Vector4>();
            List<Vector2> outUvs = new List<Vector2>();
            List<int[]> subMeshTris = new List<int[]>();
            List<Material> materials = new List<Material>();
            int negWindingCount = 0;

            for (int g = 0; g < groupKeys.Count; g++)
            {
                List<int> partIdxs = grouped[groupKeys[g]];
                ShipMeshSetting primarySet = settings[partIdxs[0]];
                bool anyAlpha = partIdxs.Any(pi => settings[pi].NeedsAlphaClip);
                bool isSailGroup = partIdxs.All(pi => settings[pi].IsSail) ||
                                   (primarySet.Diffuse != null && primarySet.Diffuse.IndexOf("sail", StringComparison.OrdinalIgnoreCase) >= 0);

                List<int> groupTris = new List<int>();
                List<Vector2> groupSampleUvs = new List<Vector2>();

                foreach (int pi in partIdxs)
                {
                    ShipPdxPart pt = rawParts[pi];
                    int baseV = outVerts.Count;
                    int vc = pt.Positions.Length;

                    for (int i = 0; i < vc; i++)
                    {
                        Vector3 p = pt.Positions[i];
                        Vector3 shifted = new Vector3(p.x - ck3CenterX, p.y - ck3WaterY, p.z - ck3CenterZ) * normScale;
                        outVerts.Add(TransformCk3ToWorldBox(shifted, spec.BowAxis));

                        Vector3 n = (pt.Normals != null && pt.Normals.Length == vc) ? pt.Normals[i] : Vector3.up;
                        outNorms.Add(TransformCk3ToWorldBox(n, spec.BowAxis).normalized);

                        Vector4 t4 = (pt.Tangents != null && pt.Tangents.Length == vc) ? pt.Tangents[i] : new Vector4(1, 0, 0, 1);
                        Vector3 tDir = TransformCk3ToWorldBox(new Vector3(t4.x, t4.y, t4.z), spec.BowAxis).normalized;
                        outTans.Add(new Vector4(tDir.x, tDir.y, tDir.z, t4.w));

                        Vector2 uv = (pt.Uv0 != null && pt.Uv0.Length == vc) ? pt.Uv0[i] : Vector2.zero;
                        outUvs.Add(uv);
                        groupSampleUvs.Add(uv);
                    }

                    for (int t = 0; t < pt.Indices.Length; t += 3)
                    {
                        int i0 = baseV + pt.Indices[t];
                        int i1 = baseV + pt.Indices[t + 1];
                        int i2 = baseV + pt.Indices[t + 2];
                        Vector3 fn = Vector3.Cross(outVerts[i1] - outVerts[i0], outVerts[i2] - outVerts[i0]);
                        Vector3 vn = outNorms[i0] + outNorms[i1] + outNorms[i2];
                        if (Vector3.Dot(fn, vn) < 0f) negWindingCount++;
                        groupTris.Add(i0);
                        groupTris.Add(i1);
                        groupTris.Add(i2);
                    }
                }

                subMeshTris.Add(groupTris.ToArray());

                // Import textures with AUTO-DX10 vertical flip guard!
                Texture2D diffTex = ImportShipTexture(dir, primarySet.Diffuse, isSrgb: true);
                Texture2D normTex = ImportShipTexture(dir, primarySet.Normal, isSrgb: false);
                Texture2D propsTex = ImportShipTexture(dir, primarySet.Specular, isSrgb: false);

                // Measure actual diffuse sRGB mean at mesh UVs and calibrate _BaseColor so NO ship is dark!
                float diffLuma;
                float minAlpha;
                MeasureSampledDiffuse(diffTex, groupSampleUvs, out diffLuma, out minAlpha);

                // Target sunlit diorama albedo ~0.54 for hulls, ~0.70 for crisp heraldic sails
                float targetLuma = isSailGroup ? 0.70f : 0.54f;
                float lift = Mathf.Clamp(targetLuma / Mathf.Max(diffLuma, 0.14f), isSailGroup ? 1.35f : 1.20f, 2.40f);
                // Preserve natural warm wood/canvas balance
                Color calibratedBase = new Color(lift, lift * 0.975f, lift * 0.935f, 1.0f);

                // Only enable alpha clip if the texture actually uses alpha transparency (minAlpha < 0.85)
                float cutoff = (anyAlpha && minAlpha < 0.85f) ? 0.35f : 0.0f;

                string matPath = ShipsAssetDir + "/" + spec.Id + "_Mat" + g + ".mat";
                Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                if (mat == null) { mat = new Material(shipShader); AssetDatabase.CreateAsset(mat, matPath); }
                else mat.shader = shipShader;

                mat.name = spec.Id + (isSailGroup ? "_Sail" : "_Hull");
                mat.enableInstancing = true;
                mat.SetTexture("_BaseMap", diffTex);
                mat.SetTexture("_NormalMap", normTex);
                mat.SetTexture("_PropertiesMap", propsTex);
                mat.SetTexture("_CK3EnvMap", envCubemap);
                mat.SetColor("_BaseColor", calibratedBase);
                mat.SetColor("_KingColor", Color.white);
                mat.SetFloat("_KingTintStrength", isSailGroup ? 0.62f : 0.42f);
                mat.SetFloat("_IsSailSubmesh", isSailGroup ? 1.0f : 0.0f);
                mat.SetFloat("_Cutoff", cutoff);
                mat.SetFloat("_FadeAlpha", 1.0f);
                mat.SetFloat("_Cull", 0.0f); // Cull Off so thin cloth sails & flags render cleanly from every camera angle
                mat.SetVector("_SunDir", new Vector4(-2.8f, 1.2f, -2.6f, 0f));
                mat.SetColor("_SunColor", new Color(1.0f, 0.94f, 0.86f, 1f));
                mat.SetFloat("_SunIntensity", 3.25f);
                mat.SetColor("_SkyAmbient", new Color(0.50f, 0.54f, 0.58f, 1f));
                mat.SetColor("_GroundAmbient", new Color(0.24f, 0.30f, 0.34f, 1f));
                mat.SetFloat("_IblScale", 0.48f);
                mat.SetFloat("_Exposure", 1.48f);
                mat.SetFloat("_Contrast", 1.03f);
                mat.SetFloat("_Warmth", 0.0f);
                mat.SetFloat("_Brightness", 1.0f);
                mat.renderQueue = (int)RenderQueue.Geometry + 22;
                EditorUtility.SetDirty(mat);
                materials.Add(mat);

                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "[CK3Ships]   {0} sub[{1}] ({2}) tris={3} diffLuma={4:F3} lift={5:F2} cutoff={6:F2} diff={7}",
                    spec.Id, g, isSailGroup ? "sail" : "hull", groupTris.Count / 3, diffLuma, lift, cutoff, primarySet.Diffuse));
            }

            Mesh unityMesh = new Mesh
            {
                name = spec.Id,
                indexFormat = outVerts.Count > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16
            };
            unityMesh.SetVertices(outVerts);
            unityMesh.SetNormals(outNorms);
            unityMesh.SetTangents(outTans);
            unityMesh.SetUVs(0, outUvs);
            unityMesh.subMeshCount = subMeshTris.Count;
            for (int sm = 0; sm < subMeshTris.Count; sm++)
                unityMesh.SetTriangles(subMeshTris[sm], sm, false);
            unityMesh.RecalculateBounds();

            string meshAssetPath = ShipsAssetDir + "/" + spec.Id + ".asset";
            unityMesh = CK3TabletopBundleBuilder.SaveOrReplaceAsset(unityMesh, meshAssetPath);

            // Save clean root-level Prefab (1 MeshFilter + 1 MeshRenderer on root, identity transform)
            string prefabAssetPath = ShipsAssetDir + "/" + spec.Id + ".prefab";
            GameObject root = new GameObject(spec.Id);
            try
            {
                root.AddComponent<MeshFilter>().sharedMesh = unityMesh;
                MeshRenderer mr = root.AddComponent<MeshRenderer>();
                mr.sharedMaterials = materials.ToArray();
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                PrefabUtility.SaveAsPrefabAsset(root, prefabAssetPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }

            int totalTris = 0;
            for (int sm = 0; sm < subMeshTris.Count; sm++) totalTris += subMeshTris[sm].Length / 3;
            Bounds nb = unityMesh.bounds;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "[CK3Ships] Built {0,-22}: verts={1,4} tris={2,4} subMeshes={3} negWind={4} lenX={5:F3} beamY={6:F3} mastH(-Z)={7:F3} draft(+Z)={8:F3} rawCk3Len={9:F2}",
                spec.Id, unityMesh.vertexCount, totalTris, unityMesh.subMeshCount, negWindingCount,
                nb.size.x, nb.size.y, -nb.min.z, nb.max.z, rawLength));

            return new ShipAssetMetric
            {
                Id = spec.Id,
                CultureGroup = spec.CultureGroup,
                PrefabAssetPath = prefabAssetPath,
                MeshAssetPath = meshAssetPath,
                VertexCount = unityMesh.vertexCount,
                TriangleCount = totalTris,
                SubMeshCount = unityMesh.subMeshCount,
                NormalizedBoundsMin = nb.min,
                NormalizedBoundsMax = nb.max,
                NormalizedLengthX = nb.size.x,
                NormalizedBeamY = nb.size.y,
                NormalizedMastHeightNegZ = -nb.min.z,
                NormalizedDraftPosZ = nb.max.z,
                RawLengthCk3 = rawLength,
                NormalizationScale = normScale
            };
        }

        private static Vector3 TransformCk3ToWorldBox(Vector3 v, Ck3BowAxis bowAxis)
        {
            // All 4 cases are proper det=+1 rotations mapping CK3 up (+Y) -> WorldBox up (-Z) and bow -> +X!
            switch (bowAxis)
            {
                case Ck3BowAxis.NegZ: return new Vector3(-v.z,  v.x, -v.y); // det=+1
                case Ck3BowAxis.PosZ: return new Vector3( v.z, -v.x, -v.y); // det=+1
                case Ck3BowAxis.NegX: return new Vector3(-v.x, -v.z, -v.y); // det=+1
                case Ck3BowAxis.PosX: return new Vector3( v.x,  v.z, -v.y); // det=+1
                default:              return new Vector3(-v.z,  v.x, -v.y);
            }
        }

        private static Texture2D ImportShipTexture(string shipFolder, string fileName, bool isSrgb)
        {
            if (string.IsNullOrEmpty(fileName))
                throw new InvalidDataException("Empty ship texture filename in " + shipFolder);

            string srcPath = Path.Combine(shipFolder, fileName);
            if (!File.Exists(srcPath))
            {
                string leaf = Path.GetFileName(fileName);
                if (!_shipDdsIndex.TryGetValue(leaf, out srcPath))
                    throw new FileNotFoundException("Ship texture not found: " + fileName + " (from " + shipFolder + ")");
            }

            string fourCC = ReadDdsFourCC(srcPath);
            string baseName = Path.GetFileNameWithoutExtension(srcPath);

            if (fourCC == "DX10")
            {
                // Auto-DX10 guard: vertical-flip into lossless PNG so UVs align 100% with PDX 1-v!
                string tempDds = ShipsTexDir + "/" + baseName + "_dx10src.dds";
                Texture2D raw = CK3TabletopBundleBuilder.ImportTexture2DDds(srcPath, tempDds, isSrgb: isSrgb, wrapMode: TextureWrapMode.Repeat);
                string pngAsset = ShipsTexDir + "/" + baseName + "_vflip.png";
                Texture2D flipped = CK3NaturalPropsBuilder.CreateVerticallyFlippedPng(raw, pngAsset, isSrgb: isSrgb);
                AssetDatabase.DeleteAsset(tempDds);
                Debug.Log("[CK3Ships] Auto-DX10 vflip applied: " + Path.GetFileName(srcPath) + " -> " + pngAsset);
                return flipped;
            }

            string destAsset = ShipsTexDir + "/" + Path.GetFileName(srcPath);
            return CK3TabletopBundleBuilder.ImportTexture2DDds(srcPath, destAsset, isSrgb: isSrgb, wrapMode: TextureWrapMode.Repeat);
        }

        private static void MeasureSampledDiffuse(Texture2D tex, List<Vector2> uvs, out float avgLuma, out float minAlpha)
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
                double lSum = 0;
                int count = 0;
                float mA = 1.0f;
                for (int i = 0; i < uvs.Count; i++)
                {
                    Vector2 uv = uvs[i];
                    float u = uv.x - Mathf.Floor(uv.x);
                    float v = uv.y - Mathf.Floor(uv.y);
                    int x = Mathf.Clamp(Mathf.FloorToInt(u * w), 0, w - 1);
                    int y = Mathf.Clamp(Mathf.FloorToInt(v * h), 0, h - 1);
                    Color32 c = px[y * w + x];
                    float a = c.a / 255f;
                    if (a < mA) mA = a;
                    if (a > 0.25f)
                    {
                        lSum += (0.299 * c.r + 0.587 * c.g + 0.114 * c.b) / 255.0;
                        count++;
                    }
                }
                avgLuma = count > 0 ? (float)(lSum / count) : 0.35f;
                minAlpha = mA;
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                Object.DestroyImmediate(tmp);
            }
        }

        public static void RenderShipContactSheet()
        {
            string outPngPath = @"C:\Users\24908\.gemini\antigravity\brain\28b8f143-01f0-467b-aaec-41652fdd4770\scratch\ship_contact_sheet.png";
            // 4x2 grid (7 ships + 1 night-lantern preview of Chinese treasure ship in slot 7!)
            // Exact WorldBox camera looking from -Z (sky) down at Z=0 ocean plane, +X pointing RIGHT (so EVERY bow points RIGHT!)
            int cols = 4, rows = 2, cell = 320;
            int W = cols * cell, H = rows * cell;
            RenderTexture rt = RenderTexture.GetTemporary(W, H, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            GameObject camGo = new GameObject("__ShipAuditCam");
            Camera cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.11f, 0.28f, 0.38f, 1.0f); // CK3 ocean blue backdrop
            cam.orthographic = true;
            cam.orthographicSize = 1.65f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 50f;
            cam.targetTexture = rt;
            // Angled WorldBox diorama view: looking from slightly south (-Y) & sky (-Z) toward origin, so +X is strictly RIGHT!
            camGo.transform.position = new Vector3(0f, -2.6f, -6.5f);
            camGo.transform.LookAt(Vector3.zero, Vector3.up);

            Shader.SetGlobalFloat("_CK3SnowAmount", 0f);
            Shader.SetGlobalFloat("_CK3NightAmount", 0f);
            Shader.SetGlobalColor("_CK3AgeTint", Color.white);
            Shader.SetGlobalFloat("_CK3CloudShadowStrength", 0f);

            List<GameObject> spawned = new List<GameObject>();
            try
            {
                // Distinct heraldic kingdom colors to verify _KingColor sail tinting!
                Color[] sampleKingdomColors =
                {
                    new Color(0.86f, 0.24f, 0.20f, 1f), // TGP Chinese crimson
                    new Color(0.88f, 0.72f, 0.26f, 1f), // TGP Japanese imperial gold
                    new Color(0.28f, 0.68f, 0.44f, 1f), // SE Asia jade green
                    new Color(0.26f, 0.48f, 0.86f, 1f), // Western royal blue
                    new Color(0.76f, 0.30f, 0.22f, 1f), // Norse oxblood red
                    new Color(0.62f, 0.26f, 0.68f, 1f), // Mediterranean Byzantine purple
                    new Color(0.24f, 0.64f, 0.46f, 1f)  // MENA emerald green
                };

                for (int i = 0; i < ShipSpecs.Length; i++)
                {
                    int col = i % cols;
                    int row = i / cols;
                    float x = (col - 1.5f) * 1.40f;
                    float y = (0.5f - row) * 1.45f;

                    GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ShipsAssetDir + "/" + ShipSpecs[i].Id + ".prefab");
                    if (prefab == null) continue;
                    GameObject inst = Object.Instantiate(prefab);
                    inst.transform.position = new Vector3(x, y, 0f);
                    // Identity rotation: bow MUST point strictly +X (RIGHT), mast MUST rise toward -Z (camera)!
                    inst.transform.rotation = Quaternion.identity;
                    inst.transform.localScale = Vector3.one;
                    MeshRenderer mr = inst.GetComponent<MeshRenderer>();
                    if (mr != null)
                    {
                        MaterialPropertyBlock mpb = new MaterialPropertyBlock();
                        mpb.SetColor("_KingColor", sampleKingdomColors[i]);
                        mpb.SetFloat("_FadeAlpha", 1.0f);
                        mr.SetPropertyBlock(mpb);
                    }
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
                Debug.Log("[CK3Ships] Saved contact sheet: " + outPngPath);
            }
            finally
            {
                foreach (GameObject go in spawned) Object.DestroyImmediate(go);
                Object.DestroyImmediate(camGo);
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        private static Dictionary<string, string> BuildDdsIndex()
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string f in Directory.GetFiles(Ck3ShipsRoot, "*.dds", SearchOption.AllDirectories))
            {
                string name = Path.GetFileName(f);
                if (!map.ContainsKey(name)) map[name] = f;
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

        private static List<ShipMeshSetting> ParseShipMeshSettings(string assetFilePath)
        {
            string text = File.ReadAllText(assetFilePath, Encoding.UTF8);
            List<ShipMeshSetting> list = new List<ShipMeshSetting>();
            Regex rx = new Regex(@"\bmeshsettings\s*=\s*\{", RegexOptions.CultureInvariant);
            int search = 0;
            while (search < text.Length)
            {
                Match m = rx.Match(text, search);
                if (!m.Success) break;
                int open = m.Index + m.Length - 1;
                int close = FindMatchingBrace(text, open);
                if (close < 0) break;
                string body = text.Substring(open + 1, close - open - 1);
                search = close + 1;

                string name = ReadQuoted(body, "name") ?? "";
                string diff = ReadQuoted(body, "texture_diffuse") ?? "";
                string norm = ReadQuoted(body, "texture_normal") ?? "";
                string spec = ReadQuoted(body, "texture_specular") ?? "";
                string shader = ReadQuoted(body, "shader") ?? "";
                Match im = Regex.Match(body, @"(?:^|\s)index\s*=\s*(\d+)", RegexOptions.CultureInvariant);
                int idx = im.Success ? int.Parse(im.Groups[1].Value, CultureInfo.InvariantCulture) : 0;

                bool isLod0 = name.IndexOf("LOD0", StringComparison.OrdinalIgnoreCase) >= 0 ||
                              name.IndexOf("LOD_0", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isSail = name.IndexOf("sail", StringComparison.OrdinalIgnoreCase) >= 0 ||
                              diff.IndexOf("sail", StringComparison.OrdinalIgnoreCase) >= 0;
                bool needsAlpha = shader.IndexOf("alpha", StringComparison.OrdinalIgnoreCase) >= 0;

                list.Add(new ShipMeshSetting
                {
                    Name = name,
                    Index = idx,
                    Diffuse = diff,
                    Normal = norm,
                    Specular = spec,
                    Shader = shader,
                    IsLod0 = isLod0,
                    IsSail = isSail,
                    NeedsAlphaClip = needsAlpha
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
                else if (c == '}')
                {
                    depth--;
                    if (depth == 0) return i;
                }
            }
            return -1;
        }

        private static string ReadQuoted(string body, string field)
        {
            Match m = Regex.Match(body, @"(?:^|\s)" + Regex.Escape(field) + @"\s*=\s*""([^""]+)""", RegexOptions.CultureInvariant);
            return m.Success ? m.Groups[1].Value : null;
        }

        private static List<ShipPdxPart> ReadAllPdxShipParts(string meshPath)
        {
            byte[] bytes = File.ReadAllBytes(meshPath);
            List<ShipPdxPart> parts = new List<ShipPdxPart>();
            ShipPdxPart part = null;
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
                        part = new ShipPdxPart();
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
