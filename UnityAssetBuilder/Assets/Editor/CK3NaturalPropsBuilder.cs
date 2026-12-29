#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace CK3TabletopBuilder.Editor
{
    internal sealed class PropAssetMetric
    {
        public string Id;
        public string Category; // "tree" or "cliff"
        public string MeshAssetPath;
        public string MaterialAssetPath;
        public int VertexCount;
        public int TriangleCount;
        public Vector3 NormalizedBoundsMin;
        public Vector3 NormalizedBoundsMax;
        public float NormalizedHeight;
        public float NormalizedWidth;
    }

    internal sealed class NaturalPropsBuildResult
    {
        public List<PropAssetMetric> Trees = new List<PropAssetMetric>();
        public List<PropAssetMetric> Bushes = new List<PropAssetMetric>();
        public List<PropAssetMetric> Cliffs = new List<PropAssetMetric>();
        public string VolcanoPrefabPath;
        public Vector3 VolcanoBoundsMin;
        public Vector3 VolcanoBoundsMax;
        public List<string> ExplicitBundleAssets = new List<string>();
    }

    internal static class CK3NaturalPropsBuilder
    {
        // Strictly READ-ONLY CK3 Steam install mapitems root
        private const string Ck3MapItemsRoot = @"D:\SteamLibrary\steamapps\common\Crusader Kings III\game\gfx\models\mapitems";
        private const string AssetRoot = "Assets/CK3Tabletop";

        public const string ShaderTree3DName = "Custom/CK3Tree3DBuiltin";
        public const string ShaderCliff3DName = "Custom/CK3Cliff3DBuiltin";
        public const string ShaderVolcanoLavaName = "Custom/CK3VolcanoLava3D";
        public const string ShaderVolcanoPlumeName = "Custom/CK3VolcanoPlume";

        public static NaturalPropsBuildResult BuildAll(
            Shader treeShader,
            Shader cliffShader,
            Shader volcanoLavaShader,
            Shader volcanoPlumeShader,
            Texture2D snowDiffuse,
            Texture2D snowNormal,
            Texture2D roughOverlay,
            Cubemap envCubemap)
        {
            if (!Directory.Exists(Ck3MapItemsRoot))
                throw new DirectoryNotFoundException("CK3 mapitems directory not found: " + Ck3MapItemsRoot);

            CK3TabletopBundleBuilder.EnsureFolder(AssetRoot + "/Props");
            CK3TabletopBundleBuilder.EnsureFolder(AssetRoot + "/Props/Textures");
            CK3TabletopBundleBuilder.EnsureFolder(AssetRoot + "/Props/Trees");
            CK3TabletopBundleBuilder.EnsureFolder(AssetRoot + "/Props/Bushes");
            CK3TabletopBundleBuilder.EnsureFolder(AssetRoot + "/Props/Cliffs");
            CK3TabletopBundleBuilder.EnsureFolder(AssetRoot + "/Props/Volcano");

            NaturalPropsBuildResult result = new NaturalPropsBuildResult();

            // 1. Import Tree, Bush & Cliff Textures (trees/bushes MUST use Clamp wrap to prevent edge wrap into opaque bark corners!)
            string treesSrc = Path.Combine(Ck3MapItemsRoot, "trees");
            string sakuraSrc = Path.Combine(treesSrc, "sakura");
            string reedsSrc = Path.Combine(treesSrc, "reeds");
            string cliffsSrc = Path.Combine(Ck3MapItemsRoot, "cliffs");

            Texture2D leafDiff   = ImportPropTex(Path.Combine(treesSrc, "tree_leaf_01_diffuse.dds"), true, TextureWrapMode.Clamp);
            Texture2D leafNorm   = ImportPropTex(Path.Combine(treesSrc, "tree_leaf_01_normal.dds"), false, TextureWrapMode.Clamp);
            Texture2D leafProps  = ImportPropTex(Path.Combine(treesSrc, "tree_leaf_01_properties.dds"), false, TextureWrapMode.Clamp);

            Texture2D pineDiff   = ImportPropTex(Path.Combine(treesSrc, "tree_pine_01_diffuse.dds"), true, TextureWrapMode.Clamp);
            Texture2D pineNorm   = ImportPropTex(Path.Combine(treesSrc, "tree_pine_01_normal.dds"), false, TextureWrapMode.Clamp);
            Texture2D pineProps  = ImportPropTex(Path.Combine(treesSrc, "tree_pine_01_properties.dds"), false, TextureWrapMode.Clamp);

            Texture2D palmDiff   = ImportPropTex(Path.Combine(treesSrc, "tree_palm_01_diffuse.dds"), true, TextureWrapMode.Clamp);
            Texture2D palmNorm   = ImportPropTex(Path.Combine(treesSrc, "tree_palm_01_normal.dds"), false, TextureWrapMode.Clamp);
            Texture2D palmProps  = ImportPropTex(Path.Combine(treesSrc, "tree_palm_01_properties.dds"), false, TextureWrapMode.Clamp);

            Texture2D jungleDiff = ImportPropTex(Path.Combine(treesSrc, "tree_jungle_01_diffuse.dds"), true, TextureWrapMode.Clamp);

            // CRITICAL FIX: tree_sakura_diffuse.dds is DX10/BC7 (NOT vertically flipped by Unity IHV importer, unlike DXT5 normal/props!)
            // Vertically flip it once into a clean Clamp PNG so trunk bark aligns to top-right and blossom cards NEVER hit the bark corner!
            Texture2D sakuraDiffRaw = ImportPropTex(Path.Combine(sakuraSrc, "tree_sakura_diffuse.dds"), true, TextureWrapMode.Clamp);
            Texture2D sakuraDiff    = CreateVerticallyFlippedPng(sakuraDiffRaw, AssetRoot + "/Props/Textures/tree_sakura_diffuse_vflip.png", isSrgb: true);
            Texture2D sakuraNorm    = ImportPropTex(Path.Combine(sakuraSrc, "tree_sakura_normal.dds"), false, TextureWrapMode.Clamp);
            Texture2D sakuraProps   = ImportPropTex(Path.Combine(sakuraSrc, "tree_sakura_properties.dds"), false, TextureWrapMode.Clamp);

            Texture2D reedsDiff  = ImportPropTex(Path.Combine(reedsSrc, "reeds_01_diffuse.dds"), true, TextureWrapMode.Clamp);
            Texture2D reedsNorm  = ImportPropTex(Path.Combine(reedsSrc, "reeds_01_normal.dds"), false, TextureWrapMode.Clamp);
            Texture2D reedsProps = ImportPropTex(Path.Combine(reedsSrc, "reeds_01_properties.dds"), false, TextureWrapMode.Clamp);

            Texture2D mtnVertDiff  = ImportPropTex(Path.Combine(cliffsSrc, "mountain_01_vertical_diffuse.dds"), true, TextureWrapMode.Repeat);
            Texture2D mtnVertNorm  = ImportPropTex(Path.Combine(cliffsSrc, "mountain_01_vertical_normal.dds"), false, TextureWrapMode.Repeat);
            Texture2D mtnVertProps = ImportPropTex(Path.Combine(cliffsSrc, "mountain_01_vertical_properties.dds"), false, TextureWrapMode.Repeat);

            Texture2D cliff01Diff  = ImportPropTex(Path.Combine(cliffsSrc, "cliff_01_diffuse.dds"), true, TextureWrapMode.Repeat);
            Texture2D cliff01Norm  = ImportPropTex(Path.Combine(cliffsSrc, "cliff_01_normal.dds"), false, TextureWrapMode.Repeat);
            Texture2D cliff01Props = ImportPropTex(Path.Combine(cliffsSrc, "cliff_01_properties.dds"), false, TextureWrapMode.Repeat);

            // 2. Build 7 CK3 3D Tree Prototypes (base at localY=0, canopy +Y, UV V-flipped, Clamp textures, single submesh, GPU Instancing)
            result.Trees.Add(BuildTreePrototype("CK3Tree_Leaf_Single",  Path.Combine(treesSrc, "tree_leaf_01_single_a.mesh"),   treeShader, leafDiff,   leafNorm,   leafProps,   0.40f, 0.92f, new Color(0.86f, 0.90f, 0.84f, 1f), guardSakuraBarkUv: false));
            result.Trees.Add(BuildTreePrototype("CK3Tree_Leaf_Cluster", Path.Combine(treesSrc, "tree_leaf_01_a.mesh"),          treeShader, leafDiff,   leafNorm,   leafProps,   0.38f, 0.92f, new Color(0.86f, 0.90f, 0.84f, 1f), guardSakuraBarkUv: false));
            result.Trees.Add(BuildTreePrototype("CK3Tree_Pine",         Path.Combine(treesSrc, "tree_pine_single_01_a.mesh"),   treeShader, pineDiff,   pineNorm,   pineProps,   0.40f, 0.90f, new Color(0.82f, 0.88f, 0.84f, 1f), guardSakuraBarkUv: false));
            result.Trees.Add(BuildTreePrototype("CK3Tree_Palm",         Path.Combine(treesSrc, "tree_palm_01_a.mesh"),          treeShader, palmDiff,   palmNorm,   palmProps,   0.40f, 0.88f, new Color(0.88f, 0.92f, 0.84f, 1f), guardSakuraBarkUv: false));
            result.Trees.Add(BuildTreePrototype("CK3Tree_Jungle",       Path.Combine(treesSrc, "tree_jungle_01_c.mesh"),        treeShader, jungleDiff, leafNorm,   leafProps,   0.38f, 0.90f, new Color(0.84f, 0.90f, 0.82f, 1f), guardSakuraBarkUv: false));
            result.Trees.Add(BuildTreePrototype("CK3Tree_Cypress",      Path.Combine(treesSrc, "tree_cypress_01_a.mesh"),       treeShader, leafDiff,   leafNorm,   leafProps,   0.40f, 0.90f, new Color(0.82f, 0.88f, 0.82f, 1f), guardSakuraBarkUv: false));
            result.Trees.Add(BuildTreePrototype("CK3Tree_Sakura",       Path.Combine(sakuraSrc, "tree_sakura_02.mesh"),         treeShader, sakuraDiff, sakuraNorm, sakuraProps, 0.42f, 0.78f, new Color(0.98f, 0.95f, 0.96f, 1f), guardSakuraBarkUv: true));

            // 2b. Build 3 CK3 3D Bush & Grass Prototypes (Shrub, Ripe Berry Bush with 14 3D berries, Compact CK3 Wild Grass/Reeds)
            result.Bushes.Add(BuildLeafyBushPrototype("CK3Bush_Shrub", includeBerries: false, treeShader, leafDiff, leafNorm, leafProps));
            result.Bushes.Add(BuildLeafyBushPrototype("CK3Bush_Fruit", includeBerries: true,  treeShader, leafDiff, leafNorm, leafProps));
            result.Bushes.Add(BuildGrassBushPrototype("CK3Bush_Grass", Path.Combine(reedsSrc, "reeds_01_tall_grass.mesh"), treeShader, reedsDiff, reedsNorm, reedsProps));

            // 3. Build 4 CK3 3D Cliff Prototypes (ground-embed pivot at Y=0, snow-capable GPU Instancing)
            result.Cliffs.Add(BuildCliffPrototype("CK3Cliff_Big_01",  Path.Combine(cliffsSrc, "cliff_big_01.mesh"),  cliffShader, mtnVertDiff, mtnVertNorm, mtnVertProps, snowDiffuse, snowNormal, envCubemap, mergeAllParts: true));
            result.Cliffs.Add(BuildCliffPrototype("CK3Cliff_Big_02",  Path.Combine(cliffsSrc, "cliff_big_02.mesh"),  cliffShader, mtnVertDiff, mtnVertNorm, mtnVertProps, snowDiffuse, snowNormal, envCubemap, mergeAllParts: true));
            result.Cliffs.Add(BuildCliffPrototype("CK3Cliff_Rock_01", Path.Combine(cliffsSrc, "cliff_rock_01.mesh"), cliffShader, cliff01Diff, cliff01Norm, cliff01Props, snowDiffuse, snowNormal, envCubemap, mergeAllParts: true));
            result.Cliffs.Add(BuildCliffPrototype("CK3Cliff_Rock_02", Path.Combine(cliffsSrc, "cliff_rock_02.mesh"), cliffShader, cliff01Diff, cliff01Norm, cliff01Props, snowDiffuse, snowNormal, envCubemap, mergeAllParts: true));

            // 4. Build Sculpted CK3 3D Erupting Volcano Prefab (CK3Volcano3D.prefab)
            Mesh rock01Mesh = AssetDatabase.LoadAssetAtPath<Mesh>(result.Cliffs[2].MeshAssetPath);
            Mesh rock02Mesh = AssetDatabase.LoadAssetAtPath<Mesh>(result.Cliffs[3].MeshAssetPath);
            BuildVolcanoPrefab(
                result,
                cliffShader,
                volcanoLavaShader,
                volcanoPlumeShader,
                mtnVertDiff, mtnVertNorm, mtnVertProps,
                snowDiffuse, snowNormal, roughOverlay, envCubemap,
                rock01Mesh, rock02Mesh);

            // Collect explicit bundle asset paths
            result.ExplicitBundleAssets.Add(AssetRoot + "/Shaders/CK3Tree3DBuiltin.shader");
            result.ExplicitBundleAssets.Add(AssetRoot + "/Shaders/CK3Cliff3DBuiltin.shader");
            result.ExplicitBundleAssets.Add(AssetRoot + "/Shaders/CK3VolcanoLava3D.shader");
            result.ExplicitBundleAssets.Add(AssetRoot + "/Shaders/CK3VolcanoPlume.shader");

            foreach (PropAssetMetric t in result.Trees)
            {
                result.ExplicitBundleAssets.Add(t.MeshAssetPath);
                result.ExplicitBundleAssets.Add(t.MaterialAssetPath);
            }
            foreach (PropAssetMetric b in result.Bushes)
            {
                result.ExplicitBundleAssets.Add(b.MeshAssetPath);
                result.ExplicitBundleAssets.Add(b.MaterialAssetPath);
            }
            foreach (PropAssetMetric c in result.Cliffs)
            {
                result.ExplicitBundleAssets.Add(c.MeshAssetPath);
                result.ExplicitBundleAssets.Add(c.MaterialAssetPath);
            }
            result.ExplicitBundleAssets.Add(result.VolcanoPrefabPath);

            return result;
        }

        public static void VerifyInBundle(AssetBundle bundle)
        {
            VerifyShader(bundle, (AssetRoot + "/Shaders/CK3Tree3DBuiltin.shader").ToLowerInvariant(), ShaderTree3DName);
            VerifyShader(bundle, (AssetRoot + "/Shaders/CK3Cliff3DBuiltin.shader").ToLowerInvariant(), ShaderCliff3DName);
            VerifyShader(bundle, (AssetRoot + "/Shaders/CK3VolcanoLava3D.shader").ToLowerInvariant(), ShaderVolcanoLavaName);
            VerifyShader(bundle, (AssetRoot + "/Shaders/CK3VolcanoPlume.shader").ToLowerInvariant(), ShaderVolcanoPlumeName);

            string[] treeIds = { "CK3Tree_Leaf_Single", "CK3Tree_Leaf_Cluster", "CK3Tree_Pine", "CK3Tree_Palm", "CK3Tree_Jungle", "CK3Tree_Cypress", "CK3Tree_Sakura" };
            foreach (string id in treeIds)
            {
                string meshPath = (AssetRoot + "/Props/Trees/" + id + ".asset").ToLowerInvariant();
                string matPath = (AssetRoot + "/Props/Trees/" + id + ".mat").ToLowerInvariant();
                Mesh m = bundle.LoadAsset<Mesh>(meshPath);
                Material mat = bundle.LoadAsset<Material>(matPath);
                if (m == null || m.vertexCount == 0 || m.subMeshCount != 1)
                    throw new InvalidOperationException("Tree mesh invalid in bundle: " + meshPath);
                if (mat == null || mat.shader == null || !mat.shader.isSupported || !mat.enableInstancing || mat.GetTexture("_BaseMap") == null || mat.GetTexture("_NormalMap") == null)
                    throw new InvalidOperationException("Tree material invalid in bundle: " + matPath);
                Debug.Log("[CK3Verify] Tree OK: " + id + " verts=" + m.vertexCount + " tris=" + (m.GetIndexCount(0) / 3) + " instancing=" + mat.enableInstancing + " bounds=" + m.bounds.size.ToString("F3"));
            }

            string[] bushIds = { "CK3Bush_Shrub", "CK3Bush_Fruit", "CK3Bush_Grass" };
            foreach (string id in bushIds)
            {
                string meshPath = (AssetRoot + "/Props/Bushes/" + id + ".asset").ToLowerInvariant();
                string matPath = (AssetRoot + "/Props/Bushes/" + id + ".mat").ToLowerInvariant();
                Mesh m = bundle.LoadAsset<Mesh>(meshPath);
                Material mat = bundle.LoadAsset<Material>(matPath);
                if (m == null || m.vertexCount == 0 || m.subMeshCount != 1)
                    throw new InvalidOperationException("Bush mesh invalid in bundle: " + meshPath);
                if (mat == null || mat.shader == null || !mat.shader.isSupported || !mat.enableInstancing || mat.GetTexture("_BaseMap") == null || mat.GetTexture("_NormalMap") == null)
                    throw new InvalidOperationException("Bush material invalid in bundle: " + matPath);
                Debug.Log("[CK3Verify] Bush OK: " + id + " verts=" + m.vertexCount + " tris=" + (m.GetIndexCount(0) / 3) + " instancing=" + mat.enableInstancing + " bounds=" + m.bounds.size.ToString("F3"));
            }

            string[] cliffIds = { "CK3Cliff_Big_01", "CK3Cliff_Big_02", "CK3Cliff_Rock_01", "CK3Cliff_Rock_02" };
            foreach (string id in cliffIds)
            {
                string meshPath = (AssetRoot + "/Props/Cliffs/" + id + ".asset").ToLowerInvariant();
                string matPath = (AssetRoot + "/Props/Cliffs/" + id + ".mat").ToLowerInvariant();
                Mesh m = bundle.LoadAsset<Mesh>(meshPath);
                Material mat = bundle.LoadAsset<Material>(matPath);
                if (m == null || m.vertexCount == 0 || m.subMeshCount != 1)
                    throw new InvalidOperationException("Cliff mesh invalid in bundle: " + meshPath);
                if (mat == null || mat.shader == null || !mat.shader.isSupported || !mat.enableInstancing ||
                    mat.GetTexture("_BaseMap") == null || mat.GetTexture("_NormalMap") == null || mat.GetTexture("_SnowMap") == null || mat.GetTexture("_CK3EnvMap") == null)
                    throw new InvalidOperationException("Cliff material invalid in bundle: " + matPath);
                Debug.Log("[CK3Verify] Cliff OK: " + id + " verts=" + m.vertexCount + " tris=" + (m.GetIndexCount(0) / 3) + " instancing=" + mat.enableInstancing + " bounds=" + m.bounds.size.ToString("F3"));
            }

            string volPath = (AssetRoot + "/Prefabs/CK3Volcano3D.prefab").ToLowerInvariant();
            GameObject vol = bundle.LoadAsset<GameObject>(volPath);
            if (vol == null)
                throw new InvalidOperationException("CK3Volcano3D.prefab missing in bundle!");
            MeshRenderer[] renderers = vol.GetComponentsInChildren<MeshRenderer>(true);
            if (renderers.Length < 4)
                throw new InvalidOperationException("CK3Volcano3D.prefab has too few renderers: " + renderers.Length);
            foreach (MeshRenderer mr in renderers)
            {
                MeshFilter mf = mr.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null || mf.sharedMesh.vertexCount == 0)
                    throw new InvalidOperationException("CK3Volcano3D child missing mesh: " + mr.name);
                foreach (Material mat in mr.sharedMaterials)
                {
                    if (mat == null || mat.shader == null || !mat.shader.isSupported || mat.shader.name == "Hidden/InternalErrorShader")
                        throw new InvalidOperationException("CK3Volcano3D child broken material: " + mr.name);
                }
            }
            Debug.Log("[CK3Verify] Volcano Prefab OK: CK3Volcano3D renderers=" + renderers.Length);
        }

        private static void VerifyShader(AssetBundle bundle, string path, string expected)
        {
            Shader s = bundle.LoadAsset<Shader>(path);
            if (s == null || s.name != expected || !s.isSupported)
                throw new InvalidOperationException("Shader invalid in bundle: " + path + " expected=" + expected);
            Debug.Log("[CK3Verify] Shader OK: " + s.name + " supported=" + s.isSupported + " passes=" + s.passCount);
        }

        private static Texture2D ImportPropTex(string srcFullPath, bool isSrgb, TextureWrapMode wrapMode)
        {
            string destAsset = AssetRoot + "/Props/Textures/" + Path.GetFileName(srcFullPath);
            return CK3TabletopBundleBuilder.ImportTexture2DDds(srcFullPath, destAsset, isSrgb, wrapMode);
        }

        internal static Texture2D CreateVerticallyFlippedPng(Texture2D src, string destAssetPath, bool isSrgb)
        {
            int w = src.width;
            int h = src.height;
            RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, isSrgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
            RenderTexture prev = RenderTexture.active;
            Graphics.Blit(src, rt);
            RenderTexture.active = rt;
            Texture2D copy = new Texture2D(w, h, TextureFormat.RGBA32, false, !isSrgb);
            copy.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            copy.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);

            Color32[] pixels = copy.GetPixels32();
            Color32[] flipped = new Color32[pixels.Length];
            for (int y = 0; y < h; y++)
            {
                int srcRow = (h - 1 - y) * w;
                int dstRow = y * w;
                Array.Copy(pixels, srcRow, flipped, dstRow, w);
            }
            copy.SetPixels32(flipped);
            copy.Apply();
            byte[] pngBytes = copy.EncodeToPNG();
            Object.DestroyImmediate(copy);

            string fullPath = Path.Combine(Application.dataPath, destAssetPath.Substring("Assets/".Length).Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
            File.WriteAllBytes(fullPath, pngBytes);
            AssetDatabase.ImportAsset(destAssetPath, ImportAssetOptions.ForceSynchronousImport);

            TextureImporter ti = AssetImporter.GetAtPath(destAssetPath) as TextureImporter;
            if (ti != null)
            {
                ti.textureType = TextureImporterType.Default;
                ti.sRGBTexture = isSrgb;
                ti.alphaIsTransparency = true;
                ti.mipmapEnabled = true;
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.filterMode = FilterMode.Trilinear;
                ti.anisoLevel = 4;
                ti.textureCompression = TextureImporterCompression.Compressed;
                ti.SaveAndReimport();
            }

            Texture2D result = AssetDatabase.LoadAssetAtPath<Texture2D>(destAssetPath);
            if (result == null)
                throw new InvalidOperationException("Failed to import vertically flipped texture: " + destAssetPath);
            Debug.Log("[CK3Builder] Vertically aligned DX10/BC7 sakura texture -> " + destAssetPath);
            return result;
        }

        private static PropAssetMetric BuildTreePrototype(
            string id,
            string sourceMeshPath,
            Shader treeShader,
            Texture2D diffuse,
            Texture2D normal,
            Texture2D props,
            float cutoff,
            float tintStrength,
            Color baseColor,
            bool guardSakuraBarkUv)
        {
            // Take ONLY LOD_0 / first geometry part (skips LOD_1 and skips tree_sakura ground decal Part[1])
            List<SimplePdxPart> parts = ReadPdxParts(sourceMeshPath, stopAtLod1: true);
            SimplePdxPart p0 = parts[0];

            // For Sakura: prevent any canopy card corner from grazing the top-right bark swatch (u>0.77, v>0.88) while leaving trunk UVs untouched
            if (guardSakuraBarkUv && p0.Uvs != null && p0.Indices != null)
            {
                bool[] isTrunkVert = new bool[p0.Uvs.Length];
                for (int t = 0; t < p0.Indices.Length; t += 3)
                {
                    int i0 = p0.Indices[t], i1 = p0.Indices[t + 1], i2 = p0.Indices[t + 2];
                    bool triInBark = p0.Uvs[i0].x > 0.76f && p0.Uvs[i0].y > 0.86f &&
                                     p0.Uvs[i1].x > 0.76f && p0.Uvs[i1].y > 0.86f &&
                                     p0.Uvs[i2].x > 0.76f && p0.Uvs[i2].y > 0.86f;
                    if (triInBark) { isTrunkVert[i0] = true; isTrunkVert[i1] = true; isTrunkVert[i2] = true; }
                }
                for (int i = 0; i < p0.Uvs.Length; i++)
                {
                    if (!isTrunkVert[i] && p0.Uvs[i].x > 0.76f && p0.Uvs[i].y > 0.86f)
                        p0.Uvs[i] = new Vector2(Mathf.Min(p0.Uvs[i].x, 0.75f), Mathf.Min(p0.Uvs[i].y, 0.85f));
                }
            }

            Bounds raw = ComputeBounds(p0.Positions);
            float centerX = raw.center.x;
            float centerZ = raw.center.z;
            float minY = raw.min.y;
            float rawHeight = Mathf.Max(raw.size.y, 0.01f);
            float rawWidth = Mathf.Max(raw.size.x, raw.size.z);

            // Normalize height to 1.0 (while keeping wide low canopy clusters like Leaf_Cluster proportional)
            float denom = Mathf.Max(rawHeight, rawWidth * 0.52f);
            float scale = 1.0f / denom;

            Mesh mesh = BuildNormalizedPropMesh(id, new[] { p0 }, new Vector3(-centerX, -minY, -centerZ), scale);
            string meshPath = AssetRoot + "/Props/Trees/" + id + ".asset";
            mesh = CK3TabletopBundleBuilder.SaveOrReplaceAsset(mesh, meshPath);

            string matPath = AssetRoot + "/Props/Trees/" + id + ".mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null) { mat = new Material(treeShader); AssetDatabase.CreateAsset(mat, matPath); }
            else mat.shader = treeShader;

            mat.name = id;
            mat.enableInstancing = true;
            mat.SetTexture("_BaseMap", diffuse);
            mat.SetTexture("_NormalMap", normal);
            mat.SetTexture("_PropertiesMap", props);
            mat.SetColor("_BaseColor", baseColor);
            mat.SetColor("_InstanceColor", new Color(0.32f, 0.58f, 0.24f, 1f));
            mat.SetFloat("_TintStrength", tintStrength);
            mat.SetFloat("_Cutoff", cutoff);
            mat.SetFloat("_FadeAlpha", 1.0f);
            mat.SetFloat("_WindSpeed", 1.65f);
            mat.SetFloat("_WindStrength", 0.045f);
            mat.SetVector("_SunDir", new Vector4(-2.8f, 1.2f, -2.6f, 0f));
            mat.SetColor("_SunColor", new Color(1.0f, 0.94f, 0.84f, 1f));
            mat.SetFloat("_SunIntensity", 2.35f);
            mat.SetColor("_SkyAmbient", new Color(0.44f, 0.52f, 0.48f, 1f));
            mat.SetColor("_GroundAmbient", new Color(0.22f, 0.30f, 0.18f, 1f));
            mat.SetFloat("_SubsurfaceStrength", 0.48f);
            mat.SetFloat("_Exposure", 1.38f);
            mat.SetFloat("_Warmth", 0f);
            mat.SetFloat("_Brightness", 1f);
            mat.renderQueue = (int)RenderQueue.AlphaTest;
            EditorUtility.SetDirty(mat);

            return new PropAssetMetric
            {
                Id = id,
                Category = "tree",
                MeshAssetPath = meshPath,
                MaterialAssetPath = matPath,
                VertexCount = mesh.vertexCount,
                TriangleCount = (int)(mesh.GetIndexCount(0) / 3),
                NormalizedBoundsMin = mesh.bounds.min,
                NormalizedBoundsMax = mesh.bounds.max,
                NormalizedHeight = mesh.bounds.size.y,
                NormalizedWidth = Mathf.Max(mesh.bounds.size.x, mesh.bounds.size.z)
            };
        }

        // Lush domed 3D leafy shrub (with optional 14 sculpted 3D crimson berries for WorldBox fruit_bush!)
        private static PropAssetMetric BuildLeafyBushPrototype(
            string id,
            bool includeBerries,
            Shader treeShader,
            Texture2D leafDiffuse,
            Texture2D leafNormal,
            Texture2D leafProps)
        {
            List<Vector3> verts = new List<Vector3>();
            List<Vector3> norms = new List<Vector3>();
            List<Vector4> tans = new List<Vector4>();
            List<Vector2> uvs = new List<Vector2>();
            List<Color> cols = new List<Color>();
            List<int> tris = new List<int>();

            // Helper: add a foliage card strictly mapped to the leafy blossom/canopy center of tree_leaf_01_diffuse ([0.08..0.76, 0.08..0.86], zero bark!)
            void AddFoliageCard(Vector3 center, Vector3 right, Vector3 up)
            {
                int b = verts.Count;
                Vector3 n = Vector3.Cross(up, right).normalized;
                if (n.sqrMagnitude < 1e-4f) n = Vector3.up;
                verts.Add(center - right - up);
                verts.Add(center - right + up);
                verts.Add(center + right + up);
                verts.Add(center + right - up);
                for (int k = 0; k < 4; k++)
                {
                    norms.Add((verts[b + k] - new Vector3(0f, 0.25f, 0f)).normalized);
                    tans.Add(new Vector4(right.normalized.x, right.normalized.y, right.normalized.z, 1f));
                    cols.Add(new Color(1f, 1f, 1f, 0f)); // a=0 -> alpha-cutout foliage
                }
                uvs.Add(new Vector2(0.08f, 0.08f));
                uvs.Add(new Vector2(0.08f, 0.84f));
                uvs.Add(new Vector2(0.76f, 0.84f));
                uvs.Add(new Vector2(0.76f, 0.08f));
                tris.Add(b + 0); tris.Add(b + 1); tris.Add(b + 2);
                tris.Add(b + 0); tris.Add(b + 2); tris.Add(b + 3);
            }

            // 3 vertical crossed rounded foliage planes at 0, 60, 120 deg (base anchored at localY=0, top at 0.96)
            for (int k = 0; k < 3; k++)
            {
                float ang = k * 60f * Mathf.Deg2Rad;
                Vector3 r = new Vector3(Mathf.Cos(ang) * 0.68f, 0f, Mathf.Sin(ang) * 0.68f);
                Vector3 u = new Vector3(0f, 0.48f, 0f);
                AddFoliageCard(new Vector3(0f, 0.48f, 0f), r, u);
            }
            // 3 angled outer-dome foliage skirts so bush reads lush & voluminous from top-down camera!
            for (int k = 0; k < 3; k++)
            {
                float ang = (k * 120f + 30f) * Mathf.Deg2Rad;
                Vector3 outDir = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                Vector3 sideDir = new Vector3(-Mathf.Sin(ang), 0f, Mathf.Cos(ang));
                Vector3 cardCenter = outDir * 0.22f + new Vector3(0f, 0.56f, 0f);
                Vector3 r = sideDir * 0.58f;
                Vector3 u = (new Vector3(0f, 0.44f, 0f) - outDir * 0.28f);
                AddFoliageCard(cardCenter, r, u);
            }
            // Top horizontal crown leaf cap
            AddFoliageCard(new Vector3(0f, 0.78f, 0f), new Vector3(0.56f, 0f, 0f), new Vector3(0f, 0f, 0.56f));

            // Optional 14 sculpted 3D faceted crimson berries (v.color.a = 1.0 -> solid glossy fruit!)
            if (includeBerries)
            {
                Vector3[] berryPos =
                {
                    new Vector3( 0.08f, 0.90f,  0.06f),
                    new Vector3(-0.18f, 0.86f, -0.10f),
                    new Vector3( 0.24f, 0.82f, -0.18f),
                    new Vector3(-0.08f, 0.84f,  0.26f),
                    new Vector3( 0.40f, 0.66f,  0.14f),
                    new Vector3(-0.42f, 0.64f,  0.16f),
                    new Vector3( 0.14f, 0.68f, -0.42f),
                    new Vector3(-0.16f, 0.62f, -0.38f),
                    new Vector3( 0.36f, 0.58f, -0.28f),
                    new Vector3(-0.34f, 0.72f, -0.22f),
                    new Vector3( 0.28f, 0.64f,  0.34f),
                    new Vector3(-0.24f, 0.54f,  0.38f),
                    new Vector3( 0.48f, 0.44f, -0.04f),
                    new Vector3(-0.46f, 0.46f, -0.06f)
                };
                for (int bi = 0; bi < berryPos.Length; bi++)
                {
                    float rad = 0.085f + (bi % 3) * 0.015f;
                    Color bCol = (bi % 2 == 0) ? new Color(0.95f, 0.12f, 0.15f, 1.0f) : new Color(0.84f, 0.09f, 0.13f, 1.0f);
                    AddBerryOctahedron(verts, norms, tans, uvs, cols, tris, berryPos[bi], rad, bCol);
                }
            }

            Mesh mesh = new Mesh { name = id };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetTangents(tans);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(cols);
            mesh.subMeshCount = 1;
            mesh.SetTriangles(tris, 0, false);
            mesh.RecalculateBounds();

            string meshPath = AssetRoot + "/Props/Bushes/" + id + ".asset";
            mesh = CK3TabletopBundleBuilder.SaveOrReplaceAsset(mesh, meshPath);

            string matPath = AssetRoot + "/Props/Bushes/" + id + ".mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null) { mat = new Material(treeShader); AssetDatabase.CreateAsset(mat, matPath); }
            else mat.shader = treeShader;

            mat.name = id;
            mat.enableInstancing = true;
            mat.SetTexture("_BaseMap", leafDiffuse);
            mat.SetTexture("_NormalMap", leafNormal);
            mat.SetTexture("_PropertiesMap", leafProps);
            mat.SetColor("_BaseColor", new Color(0.84f, 0.90f, 0.80f, 1f));
            mat.SetColor("_InstanceColor", new Color(0.26f, 0.54f, 0.20f, 1f));
            mat.SetFloat("_TintStrength", 0.92f);
            mat.SetFloat("_Cutoff", 0.34f);
            mat.SetFloat("_FadeAlpha", 1.0f);
            mat.SetFloat("_WindSpeed", 1.4f);
            mat.SetFloat("_WindStrength", 0.025f);
            mat.SetVector("_SunDir", new Vector4(-2.8f, 1.2f, -2.6f, 0f));
            mat.SetColor("_SunColor", new Color(1.0f, 0.94f, 0.84f, 1f));
            mat.SetFloat("_SunIntensity", 2.40f);
            mat.SetColor("_SkyAmbient", new Color(0.46f, 0.54f, 0.50f, 1f));
            mat.SetColor("_GroundAmbient", new Color(0.24f, 0.32f, 0.19f, 1f));
            mat.SetFloat("_SubsurfaceStrength", 0.46f);
            mat.SetFloat("_Exposure", 1.40f);
            mat.SetFloat("_Warmth", 0f);
            mat.SetFloat("_Brightness", 1f);
            mat.renderQueue = (int)RenderQueue.AlphaTest;
            EditorUtility.SetDirty(mat);

            return new PropAssetMetric
            {
                Id = id,
                Category = "bush",
                MeshAssetPath = meshPath,
                MaterialAssetPath = matPath,
                VertexCount = mesh.vertexCount,
                TriangleCount = (int)(mesh.GetIndexCount(0) / 3),
                NormalizedBoundsMin = mesh.bounds.min,
                NormalizedBoundsMax = mesh.bounds.max,
                NormalizedHeight = mesh.bounds.size.y,
                NormalizedWidth = Mathf.Max(mesh.bounds.size.x, mesh.bounds.size.z)
            };
        }

        private static void AddBerryOctahedron(
            List<Vector3> verts, List<Vector3> norms, List<Vector4> tans, List<Vector2> uvs, List<Color> cols, List<int> tris,
            Vector3 c, float r, Color col)
        {
            Vector3 pT = c + new Vector3(0, r, 0);
            Vector3 pB = c + new Vector3(0, -r, 0);
            Vector3 pE = c + new Vector3(r, 0, 0);
            Vector3 pW = c + new Vector3(-r, 0, 0);
            Vector3 pN = c + new Vector3(0, 0, r);
            Vector3 pS = c + new Vector3(0, 0, -r);

            // Outward CW faces (cross(v1-v0, v2-v0) points outward)
            void Face(Vector3 a, Vector3 b, Vector3 d)
            {
                int idx = verts.Count;
                Vector3 n = Vector3.Cross(b - a, d - a).normalized;
                verts.Add(a); verts.Add(b); verts.Add(d);
                norms.Add(n); norms.Add(n); norms.Add(n);
                tans.Add(new Vector4(1, 0, 0, 1)); tans.Add(new Vector4(1, 0, 0, 1)); tans.Add(new Vector4(1, 0, 0, 1));
                uvs.Add(new Vector2(0.5f, 0.5f)); uvs.Add(new Vector2(0.5f, 0.5f)); uvs.Add(new Vector2(0.5f, 0.5f));
                cols.Add(col); cols.Add(col); cols.Add(col);
                tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
            }
            // Upper 4 faces
            Face(pS, pT, pE); Face(pE, pT, pN); Face(pN, pT, pW); Face(pW, pT, pS);
            // Lower 4 faces
            Face(pE, pB, pS); Face(pN, pB, pE); Face(pW, pB, pN); Face(pS, pB, pW);
        }

        // Authentic CK3 Wild Grass / Reeds Clump Prototype (reeds_01_tall_grass.mesh)
        private static PropAssetMetric BuildGrassBushPrototype(
            string id,
            string sourceMeshPath,
            Shader treeShader,
            Texture2D diffuse,
            Texture2D normal,
            Texture2D props)
        {
            List<SimplePdxPart> parts = ReadPdxParts(sourceMeshPath, stopAtLod1: true);
            SimplePdxPart p0 = parts[0];

            Bounds raw = ComputeBounds(p0.Positions);
            float rawHeight = Mathf.Max(raw.size.y, 0.01f);
            float scale = 1.0f / rawHeight;

            Mesh mesh = BuildNormalizedPropMesh(id, new[] { p0 }, new Vector3(-raw.center.x, -raw.min.y, -raw.center.z), scale);
            string meshPath = AssetRoot + "/Props/Bushes/" + id + ".asset";
            mesh = CK3TabletopBundleBuilder.SaveOrReplaceAsset(mesh, meshPath);

            string matPath = AssetRoot + "/Props/Bushes/" + id + ".mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null) { mat = new Material(treeShader); AssetDatabase.CreateAsset(mat, matPath); }
            else mat.shader = treeShader;

            mat.name = id;
            mat.enableInstancing = true;
            mat.SetTexture("_BaseMap", diffuse);
            mat.SetTexture("_NormalMap", normal);
            mat.SetTexture("_PropertiesMap", props);
            mat.SetColor("_BaseColor", new Color(0.90f, 0.94f, 0.84f, 1f));
            mat.SetColor("_InstanceColor", new Color(0.36f, 0.62f, 0.24f, 1f));
            mat.SetFloat("_TintStrength", 0.90f);
            mat.SetFloat("_Cutoff", 0.22f); // Crisp delicate grass blades!
            mat.SetFloat("_FadeAlpha", 1.0f);
            mat.SetFloat("_WindSpeed", 2.1f);
            mat.SetFloat("_WindStrength", 0.06f);
            mat.SetVector("_SunDir", new Vector4(-2.8f, 1.2f, -2.6f, 0f));
            mat.SetColor("_SunColor", new Color(1.0f, 0.94f, 0.84f, 1f));
            mat.SetFloat("_SunIntensity", 2.45f);
            mat.SetColor("_SkyAmbient", new Color(0.48f, 0.56f, 0.50f, 1f));
            mat.SetColor("_GroundAmbient", new Color(0.26f, 0.34f, 0.20f, 1f));
            mat.SetFloat("_SubsurfaceStrength", 0.50f);
            mat.SetFloat("_Exposure", 1.42f);
            mat.SetFloat("_Warmth", 0f);
            mat.SetFloat("_Brightness", 1f);
            mat.renderQueue = (int)RenderQueue.AlphaTest;
            EditorUtility.SetDirty(mat);

            return new PropAssetMetric
            {
                Id = id,
                Category = "bush",
                MeshAssetPath = meshPath,
                MaterialAssetPath = matPath,
                VertexCount = mesh.vertexCount,
                TriangleCount = (int)(mesh.GetIndexCount(0) / 3),
                NormalizedBoundsMin = mesh.bounds.min,
                NormalizedBoundsMax = mesh.bounds.max,
                NormalizedHeight = mesh.bounds.size.y,
                NormalizedWidth = Mathf.Max(mesh.bounds.size.x, mesh.bounds.size.z)
            };
        }

        private static PropAssetMetric BuildCliffPrototype(
            string id,
            string sourceMeshPath,
            Shader cliffShader,
            Texture2D diffuse,
            Texture2D normal,
            Texture2D props,
            Texture2D snowDiffuse,
            Texture2D snowNormal,
            Cubemap envCubemap,
            bool mergeAllParts)
        {
            List<SimplePdxPart> parts = ReadPdxParts(sourceMeshPath, stopAtLod1: true);
            SimplePdxPart[] used = mergeAllParts ? parts.ToArray() : new[] { parts[0] };

            Bounds raw = new Bounds();
            bool hasB = false;
            foreach (SimplePdxPart pt in used)
            {
                foreach (Vector3 v in pt.Positions)
                {
                    if (!hasB) { raw = new Bounds(v, Vector3.zero); hasB = true; }
                    else raw.Encapsulate(v);
                }
            }

            // Keep Y=0 ground embed pivot intact so negative Y buries naturally into sloped hillsides
            float centerX = raw.center.x;
            float centerZ = raw.center.z;
            float aboveGround = Mathf.Max(raw.max.y, 0.1f);
            float denom = Mathf.Max(aboveGround, raw.size.y * 0.52f);
            float scale = 1.0f / denom;

            Mesh mesh = BuildNormalizedPropMesh(id, used, new Vector3(-centerX, 0f, -centerZ), scale);
            string meshPath = AssetRoot + "/Props/Cliffs/" + id + ".asset";
            mesh = CK3TabletopBundleBuilder.SaveOrReplaceAsset(mesh, meshPath);

            string matPath = AssetRoot + "/Props/Cliffs/" + id + ".mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null) { mat = new Material(cliffShader); AssetDatabase.CreateAsset(mat, matPath); }
            else mat.shader = cliffShader;

            ConfigureCliffMaterial(mat, id, diffuse, normal, props, snowDiffuse, snowNormal, envCubemap,
                baseTint: new Color(0.94f, 0.92f, 0.89f, 1f),
                craterGlowStrength: 0f);

            return new PropAssetMetric
            {
                Id = id,
                Category = "cliff",
                MeshAssetPath = meshPath,
                MaterialAssetPath = matPath,
                VertexCount = mesh.vertexCount,
                TriangleCount = (int)(mesh.GetIndexCount(0) / 3),
                NormalizedBoundsMin = mesh.bounds.min,
                NormalizedBoundsMax = mesh.bounds.max,
                NormalizedHeight = mesh.bounds.size.y,
                NormalizedWidth = Mathf.Max(mesh.bounds.size.x, mesh.bounds.size.z)
            };
        }

        private static void ConfigureCliffMaterial(
            Material mat,
            string name,
            Texture2D diffuse,
            Texture2D normal,
            Texture2D props,
            Texture2D snowDiffuse,
            Texture2D snowNormal,
            Cubemap envCubemap,
            Color baseTint,
            float craterGlowStrength)
        {
            mat.name = name;
            mat.enableInstancing = true;
            mat.SetTexture("_BaseMap", diffuse);
            mat.SetTexture("_NormalMap", normal);
            mat.SetTexture("_PropertiesMap", props);
            mat.SetTexture("_SnowMap", snowDiffuse);
            mat.SetTexture("_SnowNormal", snowNormal);
            mat.SetTexture("_CK3EnvMap", envCubemap);
            mat.SetColor("_BaseColor", baseTint);
            mat.SetColor("_InstanceColor", new Color(1f, 1f, 1f, 0f));
            mat.SetFloat("_SnowTile", 0.22f);
            mat.SetFloat("_SnowThreshold", 0.62f);
            mat.SetFloat("_FadeAlpha", 1.0f);
            mat.SetFloat("_CraterGlowStrength", craterGlowStrength);
            mat.SetColor("_CraterGlowColor", new Color(1.0f, 0.28f, 0.04f, 1f));
            mat.SetVector("_SunDir", new Vector4(-2.8f, 1.2f, -2.6f, 0f));
            mat.SetColor("_SunColor", new Color(1.0f, 0.94f, 0.86f, 1f));
            mat.SetFloat("_SunIntensity", 3.1f);
            mat.SetColor("_SkyAmbient", new Color(0.44f, 0.48f, 0.54f, 1f));
            mat.SetColor("_GroundAmbient", new Color(0.24f, 0.22f, 0.20f, 1f));
            mat.SetFloat("_IblScale", 0.42f);
            mat.SetFloat("_Exposure", 1.44f);
            mat.SetFloat("_Contrast", 1.05f);
            mat.SetFloat("_Warmth", 0f);
            mat.SetFloat("_Brightness", 1f);
            mat.renderQueue = (int)RenderQueue.Geometry + 15;
            EditorUtility.SetDirty(mat);
        }

        private static void BuildVolcanoPrefab(
            NaturalPropsBuildResult result,
            Shader cliffShader,
            Shader lavaShader,
            Shader plumeShader,
            Texture2D mtnDiff,
            Texture2D mtnNorm,
            Texture2D mtnProps,
            Texture2D snowDiff,
            Texture2D snowNorm,
            Texture2D roughOverlay,
            Cubemap envCubemap,
            Mesh rock01Mesh,
            Mesh rock02Mesh)
        {
            // 1. Sculpted volcanic basalt cone with rugged ridges + sunken glowing caldera
            Mesh coneMesh = CreateSculptedVolcanoConeMesh();
            string coneMeshPath = AssetRoot + "/Props/Volcano/CK3VolcanoCone.asset";
            coneMesh = CK3TabletopBundleBuilder.SaveOrReplaceAsset(coneMesh, coneMeshPath);

            string coneMatPath = AssetRoot + "/Props/Volcano/CK3VolcanoCone.mat";
            Material coneMat = AssetDatabase.LoadAssetAtPath<Material>(coneMatPath);
            if (coneMat == null) { coneMat = new Material(cliffShader); AssetDatabase.CreateAsset(coneMat, coneMatPath); }
            else coneMat.shader = cliffShader;
            ConfigureCliffMaterial(coneMat, "CK3VolcanoCone", mtnDiff, mtnNorm, mtnProps, snowDiff, snowNorm, envCubemap,
                baseTint: new Color(1.18f, 1.06f, 0.98f, 1f),
                craterGlowStrength: 1.65f);
            coneMat.SetColor("_SkyAmbient", new Color(0.54f, 0.55f, 0.58f, 1f));
            coneMat.SetColor("_GroundAmbient", new Color(0.30f, 0.27f, 0.25f, 1f));
            coneMat.SetFloat("_Exposure", 1.54f);

            string rimRockMatPath = AssetRoot + "/Props/Volcano/CK3VolcanoRimRock.mat";
            Material rimRockMat = AssetDatabase.LoadAssetAtPath<Material>(rimRockMatPath);
            if (rimRockMat == null) { rimRockMat = new Material(cliffShader); AssetDatabase.CreateAsset(rimRockMat, rimRockMatPath); }
            else rimRockMat.shader = cliffShader;
            ConfigureCliffMaterial(rimRockMat, "CK3VolcanoRimRock", mtnDiff, mtnNorm, mtnProps, snowDiff, snowNorm, envCubemap,
                baseTint: new Color(1.18f, 1.06f, 0.98f, 1f),
                craterGlowStrength: 0.0f);
            rimRockMat.SetColor("_SkyAmbient", new Color(0.54f, 0.55f, 0.58f, 1f));
            rimRockMat.SetColor("_GroundAmbient", new Color(0.30f, 0.27f, 0.25f, 1f));
            rimRockMat.SetFloat("_Exposure", 1.54f);

            // 2. Circular boiling molten lava pool recessed cleanly inside basalt caldera (yHeight=0.66, radius=0.34)
            Mesh lavaMesh = CreateLavaPoolDiskMesh(radius: 0.34f, yHeight: 0.66f, segments: 24);
            string lavaMeshPath = AssetRoot + "/Props/Volcano/CK3VolcanoLavaPool.asset";
            lavaMesh = CK3TabletopBundleBuilder.SaveOrReplaceAsset(lavaMesh, lavaMeshPath);

            string lavaMatPath = AssetRoot + "/Props/Volcano/CK3VolcanoLava.mat";
            Material lavaMat = AssetDatabase.LoadAssetAtPath<Material>(lavaMatPath);
            if (lavaMat == null) { lavaMat = new Material(lavaShader); AssetDatabase.CreateAsset(lavaMat, lavaMatPath); }
            else lavaMat.shader = lavaShader;
            lavaMat.name = "CK3VolcanoLava";
            lavaMat.SetTexture("_NoiseTex", roughOverlay);
            lavaMat.SetTexture("_CrustTex", mtnDiff);
            lavaMat.SetColor("_CrustColor", new Color(0.09f, 0.06f, 0.05f, 1f));
            lavaMat.SetColor("_LavaMidColor", new Color(1.0f, 0.24f, 0.02f, 1f));
            lavaMat.SetColor("_LavaHotColor", new Color(1.0f, 0.84f, 0.28f, 1f));
            lavaMat.SetFloat("_FlowSpeed", 0.18f);
            lavaMat.SetFloat("_NoiseScale", 2.4f);
            lavaMat.SetFloat("_GlowIntensity", 2.8f);
            lavaMat.SetFloat("_PulseSpeed", 2.6f);
            lavaMat.SetFloat("_FadeAlpha", 1.0f);
            lavaMat.renderQueue = (int)RenderQueue.Geometry + 20;
            EditorUtility.SetDirty(lavaMat);

            // 3. Crossed rising smoke & crater glow plume mesh
            Mesh plumeMesh = CreateVolcanoPlumeMesh(width: 1.15f, baseY: 0.70f, topY: 2.45f);
            string plumeMeshPath = AssetRoot + "/Props/Volcano/CK3VolcanoPlume.asset";
            plumeMesh = CK3TabletopBundleBuilder.SaveOrReplaceAsset(plumeMesh, plumeMeshPath);

            string plumeMatPath = AssetRoot + "/Props/Volcano/CK3VolcanoPlume.mat";
            Material plumeMat = AssetDatabase.LoadAssetAtPath<Material>(plumeMatPath);
            if (plumeMat == null) { plumeMat = new Material(plumeShader); AssetDatabase.CreateAsset(plumeMat, plumeMatPath); }
            else plumeMat.shader = plumeShader;
            plumeMat.name = "CK3VolcanoPlume";
            plumeMat.SetTexture("_NoiseTex", roughOverlay);
            plumeMat.SetColor("_SmokeColor", new Color(0.16f, 0.14f, 0.13f, 0.72f));
            plumeMat.SetColor("_UnderGlowColor", new Color(1.0f, 0.40f, 0.06f, 1f));
            plumeMat.SetFloat("_RiseSpeed", 0.42f);
            plumeMat.SetFloat("_GlowIntensity", 1.75f);
            plumeMat.SetFloat("_FadeAlpha", 1.0f);
            plumeMat.renderQueue = (int)RenderQueue.Transparent - 5;
            EditorUtility.SetDirty(plumeMat);

            // 4. Assemble CK3Volcano3D.prefab (base at Y=0, rises toward +Y)
            GameObject root = new GameObject("CK3Volcano3D");
            try
            {
                GameObject coneGo = new GameObject("VolcanoCone");
                coneGo.transform.SetParent(root.transform, false);
                coneGo.AddComponent<MeshFilter>().sharedMesh = coneMesh;
                MeshRenderer coneMr = coneGo.AddComponent<MeshRenderer>();
                coneMr.sharedMaterial = coneMat;

                GameObject rocksRoot = new GameObject("CraterRocks");
                rocksRoot.transform.SetParent(root.transform, false);
                int rockCount = 6;
                for (int r = 0; r < rockCount; r++)
                {
                    float ang = (r / (float)rockCount) * Mathf.PI * 2.0f + 0.25f;
                    float rad = 0.44f + (r % 2) * 0.08f;
                    GameObject rockGo = new GameObject("CraterRock_" + r);
                    rockGo.transform.SetParent(rocksRoot.transform, false);
                    rockGo.transform.localPosition = new Vector3(Mathf.Cos(ang) * rad, 0.62f + (r % 3) * 0.05f, Mathf.Sin(ang) * rad);
                    rockGo.transform.localRotation = Quaternion.Euler(10f - (r % 2) * 16f, ang * Mathf.Rad2Deg + 40f, (r % 3 - 1) * 12f);
                    float s = 0.28f + (r % 3) * 0.06f;
                    rockGo.transform.localScale = new Vector3(s, s * (1.05f + (r % 2) * 0.22f), s);
                    rockGo.AddComponent<MeshFilter>().sharedMesh = (r % 2 == 0) ? rock01Mesh : rock02Mesh;
                    rockGo.AddComponent<MeshRenderer>().sharedMaterial = rimRockMat;
                }

                GameObject lavaGo = new GameObject("LavaPool");
                lavaGo.transform.SetParent(root.transform, false);
                lavaGo.AddComponent<MeshFilter>().sharedMesh = lavaMesh;
                lavaGo.AddComponent<MeshRenderer>().sharedMaterial = lavaMat;

                GameObject plumeGo = new GameObject("VolcanoPlume");
                plumeGo.transform.SetParent(root.transform, false);
                plumeGo.AddComponent<MeshFilter>().sharedMesh = plumeMesh;
                MeshRenderer plumeMr = plumeGo.AddComponent<MeshRenderer>();
                plumeMr.sharedMaterial = plumeMat;
                plumeMr.shadowCastingMode = ShadowCastingMode.Off;
                plumeMr.receiveShadows = false;

                string prefabPath = AssetRoot + "/Prefabs/CK3Volcano3D.prefab";
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);

                result.VolcanoPrefabPath = prefabPath;
                result.VolcanoBoundsMin = new Vector3(-1.25f, -0.35f, -1.25f);
                result.VolcanoBoundsMax = new Vector3(1.25f, 2.45f, 1.25f);
                Debug.Log("[CK3Builder] Saved Sculpted 3D Volcano Prefab: " + prefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static Mesh CreateSculptedVolcanoConeMesh()
        {
            const int segs = 36;
            // Rings from buried outer skirt -> sloping volcanic flanks -> jagged rim -> recessed inner caldera
            float[] ringRadius = { 1.32f, 1.18f, 1.00f, 0.84f, 0.68f, 0.56f, 0.48f, 0.42f, 0.36f, 0.28f };
            float[] ringHeight = { -0.35f, 0.00f, 0.20f, 0.44f, 0.68f, 0.88f, 0.98f, 0.92f, 0.78f, 0.68f };
            // Strictly confine fiery red glow to inner caldera wall & very top crater rim (outer flanks remain natural charcoal basalt!)
            float[] ringHeat   = { 0.00f, 0.00f, 0.00f, 0.00f, 0.00f, 0.00f, 0.22f, 0.80f, 1.00f, 1.00f };
            float[] ringV      = { 0.00f, 0.18f, 0.34f, 0.52f, 0.70f, 0.86f, 0.96f, 1.04f, 1.15f, 1.25f };
            int rings = ringRadius.Length;

            List<Vector3> verts = new List<Vector3>();
            List<Vector2> uvs = new List<Vector2>();
            List<Color> colors = new List<Color>();
            List<int> tris = new List<int>();

            for (int r = 0; r < rings; r++)
            {
                for (int s = 0; s <= segs; s++)
                {
                    float frac = s / (float)segs;
                    float ang = frac * Mathf.PI * 2.0f;
                    // Deterministic volcanic ridge & crater jaggedness
                    float ridge = Mathf.Sin(ang * 5.0f + 0.4f) * 0.075f
                                + Mathf.Cos(ang * 9.0f - 1.1f) * 0.042f
                                + Mathf.Sin(ang * 13.0f + r * 0.6f) * 0.022f;
                    float radScale = 1.0f + ridge * (r < 7 ? 1.0f : 0.45f);
                    float yBump = (r >= 4 && r <= 7) ? ridge * 0.75f : ridge * 0.22f;

                    float rad = ringRadius[r] * radScale;
                    float x = Mathf.Cos(ang) * rad;
                    float z = Mathf.Sin(ang) * rad;
                    float y = ringHeight[r] + yBump;

                    verts.Add(new Vector3(x, y, z));
                    uvs.Add(new Vector2(frac * 3.0f, ringV[r]));
                    colors.Add(new Color(ringHeat[r], 0f, 0f, 1f));
                }
            }

            int stride = segs + 1;
            for (int r = 0; r < rings - 1; r++)
            {
                for (int s = 0; s < segs; s++)
                {
                    int i0 = r * stride + s;
                    int i1 = i0 + 1;
                    int i2 = (r + 1) * stride + s;
                    int i3 = i2 + 1;
                    // Outward-facing CW winding
                    tris.Add(i0); tris.Add(i2); tris.Add(i1);
                    tris.Add(i1); tris.Add(i2); tris.Add(i3);
                }
            }

            Mesh mesh = new Mesh { name = "CK3VolcanoCone" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(colors);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh CreateLavaPoolDiskMesh(float radius, float yHeight, int segments)
        {
            List<Vector3> verts = new List<Vector3> { new Vector3(0f, yHeight, 0f) };
            List<Vector2> uvs = new List<Vector2> { new Vector2(0.5f, 0.5f) };
            List<Vector3> norms = new List<Vector3> { Vector3.up };
            List<int> tris = new List<int>();

            for (int i = 0; i <= segments; i++)
            {
                float ang = (i / (float)segments) * Mathf.PI * 2.0f;
                float c = Mathf.Cos(ang);
                float s = Mathf.Sin(ang);
                verts.Add(new Vector3(c * radius, yHeight, s * radius));
                uvs.Add(new Vector2(0.5f + c * 0.5f, 0.5f + s * 0.5f));
                norms.Add(Vector3.up);
            }
            for (int i = 1; i <= segments; i++)
            {
                // Upward-facing (+Y) CW winding
                tris.Add(0);
                tris.Add(i + 1);
                tris.Add(i);
            }

            Mesh mesh = new Mesh { name = "CK3VolcanoLavaPool" };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh CreateVolcanoPlumeMesh(float width, float baseY, float topY)
        {
            List<Vector3> verts = new List<Vector3>();
            List<Vector2> uvs = new List<Vector2>();
            List<int> tris = new List<int>();
            float hw = width * 0.5f;

            // 3 vertical crossed quads at 0, 60, 120 degrees so plume looks volumetric from every camera yaw
            for (int q = 0; q < 3; q++)
            {
                float ang = q * 60.0f * Mathf.Deg2Rad;
                Vector3 right = new Vector3(Mathf.Cos(ang) * hw, 0f, Mathf.Sin(ang) * hw);
                int b = verts.Count;
                verts.Add(-right + new Vector3(0f, baseY, 0f));
                verts.Add( right + new Vector3(0f, baseY, 0f));
                verts.Add( right + new Vector3(0f, topY, 0f));
                verts.Add(-right + new Vector3(0f, topY, 0f));
                uvs.Add(new Vector2(0f, 0f));
                uvs.Add(new Vector2(1f, 0f));
                uvs.Add(new Vector2(1f, 1f));
                uvs.Add(new Vector2(0f, 1f));
                tris.Add(b + 0); tris.Add(b + 2); tris.Add(b + 1);
                tris.Add(b + 0); tris.Add(b + 3); tris.Add(b + 2);
            }

            Mesh mesh = new Mesh { name = "CK3VolcanoPlume" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh BuildNormalizedPropMesh(string name, SimplePdxPart[] parts, Vector3 preOffset, float scale)
        {
            List<Vector3> verts = new List<Vector3>();
            List<Vector3> norms = new List<Vector3>();
            List<Vector4> tans = new List<Vector4>();
            List<Vector2> uvs = new List<Vector2>();
            List<Color> colors = new List<Color>();
            List<int> indices = new List<int>();

            foreach (SimplePdxPart part in parts)
            {
                int baseV = verts.Count;
                for (int i = 0; i < part.Positions.Length; i++)
                {
                    verts.Add((part.Positions[i] + preOffset) * scale);
                    // color.r=0 (no volcano crater heat), color.a=0 (standard foliage/cliff, NOT solid berry!)
                    colors.Add(new Color(0f, 0f, 0f, 0f));
                }
                if (part.Normals != null && part.Normals.Length == part.Positions.Length)
                    norms.AddRange(part.Normals);
                else
                    for (int i = 0; i < part.Positions.Length; i++) norms.Add(Vector3.up);

                if (part.Tangents != null && part.Tangents.Length == part.Positions.Length)
                    tans.AddRange(part.Tangents);
                else
                    for (int i = 0; i < part.Positions.Length; i++) tans.Add(new Vector4(1, 0, 0, 1));

                if (part.Uvs != null && part.Uvs.Length == part.Positions.Length)
                    uvs.AddRange(part.Uvs);
                else
                    for (int i = 0; i < part.Positions.Length; i++) uvs.Add(Vector2.zero);

                for (int i = 0; i < part.Indices.Length; i++)
                    indices.Add(part.Indices[i] + baseV);
            }

            Mesh mesh = new Mesh
            {
                name = name,
                indexFormat = verts.Count > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16
            };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetTangents(tans);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(colors);
            mesh.subMeshCount = 1;
            mesh.SetTriangles(indices, 0, false);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Bounds ComputeBounds(Vector3[] positions)
        {
            Bounds b = new Bounds(positions[0], Vector3.zero);
            for (int i = 1; i < positions.Length; i++) b.Encapsulate(positions[i]);
            return b;
        }

        private sealed class SimplePdxPart
        {
            public Vector3[] Positions;
            public Vector3[] Normals;
            public Vector4[] Tangents;
            public Vector2[] Uvs;
            public int[] Indices;
        }

        private static List<SimplePdxPart> ReadPdxParts(string path, bool stopAtLod1)
        {
            if (!File.Exists(path))
                throw new FileNotFoundException("CK3 prop mesh missing: " + path);
            byte[] bytes = File.ReadAllBytes(path);
            int stop = bytes.Length;
            if (stopAtLod1)
            {
                int lod1 = IndexOfAscii(bytes, "LOD_1");
                int lod1b = IndexOfAscii(bytes, "LOD1");
                if (lod1 > 0 && lod1 < stop) stop = lod1;
                if (lod1b > 0 && lod1b < stop) stop = lod1b;
            }

            List<SimplePdxPart> parts = new List<SimplePdxPart>();
            SimplePdxPart cur = null;
            int off = 0;
            while (off < stop - 8)
            {
                if (bytes[off] != (byte)'!') { off++; continue; }
                int kl = bytes[off + 1];
                if (kl <= 0 || kl > 32 || off + 7 + kl > stop) { off++; continue; }
                string key = Encoding.ASCII.GetString(bytes, off + 2, kl);
                char type = (char)bytes[off + 2 + kl];
                int cnt = BitConverter.ToInt32(bytes, off + 3 + kl);
                int d = off + 7 + kl;
                if (cnt < 0) { off++; continue; }

                if (type == 'f' && d + cnt * 4 <= stop)
                {
                    float[] vals = new float[cnt];
                    Buffer.BlockCopy(bytes, d, vals, 0, cnt * 4);
                    if (key == "p")
                    {
                        if (cur != null && cur.Positions != null && cur.Indices != null && cur.Indices.Length > 0)
                            parts.Add(cur);
                        cur = new SimplePdxPart { Positions = ToV3(vals) };
                    }
                    else if (cur != null && key == "n") cur.Normals = ToV3(vals);
                    else if (cur != null && key == "ta") cur.Tangents = ToV4(vals);
                    // DirectX PDX top-left UV -> Unity bottom-left DDS UV (1.0f - v)!
                    else if (cur != null && key == "u0") cur.Uvs = ToV2Flipped(vals);
                    off = d + cnt * 4;
                    continue;
                }
                if (type == 'i' && d + cnt * 4 <= stop)
                {
                    if (cur != null && key == "tri")
                    {
                        cur.Indices = new int[cnt];
                        Buffer.BlockCopy(bytes, d, cur.Indices, 0, cnt * 4);
                    }
                    off = d + cnt * 4;
                    continue;
                }
                if (type == 's')
                {
                    int c = d;
                    for (int i = 0; i < cnt && c + 4 <= stop; i++)
                    {
                        int len = BitConverter.ToInt32(bytes, c);
                        c += 4 + Math.Max(0, len);
                    }
                    off = c;
                    continue;
                }
                off++;
            }
            if (cur != null && cur.Positions != null && cur.Indices != null && cur.Indices.Length > 0)
                parts.Add(cur);
            if (parts.Count == 0)
                throw new InvalidDataException("No geometry parts decoded from prop mesh: " + path);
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

        private static int IndexOfAscii(byte[] b, string needle)
        {
            byte[] n = Encoding.ASCII.GetBytes(needle);
            for (int i = 0; i <= b.Length - n.Length; i++)
            {
                int m = 0;
                while (m < n.Length && b[i + m] == n[m]) m++;
                if (m == n.Length) return i;
            }
            return -1;
        }
    }
}
#endif
