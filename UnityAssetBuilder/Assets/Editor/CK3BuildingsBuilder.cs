#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace CK3TabletopBuilder.Editor
{
    internal sealed class BuildingAssetMetric
    {
        public string Id;
        public string Style; // "tgp", "western", "tribal", "custom"
        public string MeshAssetPath;
        public string Lod1MeshAssetPath;
        public string MaterialAssetPath;
        public string PrefabAssetPath;
        public int VertexCount;
        public int TriangleCount;
        public int Lod1TriangleCount;
        public Vector3 NormalizedBoundsMin;
        public Vector3 NormalizedBoundsMax;
        public float NormalizedHeight;
        public float NormalizedFootprint;
    }

    internal sealed class BuildingsBuildResult
    {
        public List<BuildingAssetMetric> Buildings = new List<BuildingAssetMetric>();
        public List<string> ExplicitBundleAssets = new List<string>();
        public Texture2D CustomDiff;
        public Texture2D CustomNorm;
        public Texture2D CustomProps;
    }

    internal static class CK3BuildingsBuilder
    {
        // Strictly READ-ONLY CK3 Steam install holdings root
        private const string Ck3HoldingsRoot = @"D:\SteamLibrary\steamapps\common\Crusader Kings III\game\gfx\models\buildings\holdings";
        private const string AssetRoot = "Assets/CK3Tabletop";

        public const string ShaderBuilding3DName = "Custom/CK3Building3DBuiltin";

        public static BuildingsBuildResult BuildAll(Shader buildingShader, Shader flameShader, Cubemap envCubemap)
        {
            if (!Directory.Exists(Ck3HoldingsRoot))
                throw new DirectoryNotFoundException("CK3 holdings directory not found: " + Ck3HoldingsRoot);

            CK3TabletopBundleBuilder.EnsureFolder(AssetRoot + "/Props");
            CK3TabletopBundleBuilder.EnsureFolder(AssetRoot + "/Props/Buildings");
            CK3TabletopBundleBuilder.EnsureFolder(AssetRoot + "/Props/Buildings/Textures");

            BuildingsBuildResult result = new BuildingsBuildResult();

            // 1. Import authentic CK3 building atlas & unique AO textures (read-only copy)
            string asiaAtlasDir = Path.Combine(Ck3HoldingsRoot, @"atlas\asian");
            string westAtlasDir = Path.Combine(Ck3HoldingsRoot, @"atlas\western");
            string tgpDir = Path.Combine(Ck3HoldingsRoot, "tgp");
            string tribalDir = Path.Combine(Ck3HoldingsRoot, "tribal");

            Texture2D asia1Diff  = ImportBldgDds(Path.Combine(asiaAtlasDir, "building_asia_atlas_1_a_diffuse.dds"), true);
            Texture2D asia1Norm  = ImportBldgDds(Path.Combine(asiaAtlasDir, "building_asia_atlas_1_a_normal.dds"), false);
            Texture2D asia1Props = ImportBldgDds(Path.Combine(asiaAtlasDir, "building_asia_atlas_1_a_properties.dds"), false);

            Texture2D asia2Diff  = ImportBldgDds(Path.Combine(asiaAtlasDir, "building_asia_atlas_2_a_diffuse.dds"), true);
            Texture2D asia2Norm  = ImportBldgDds(Path.Combine(asiaAtlasDir, "building_asia_atlas_2_a_normal.dds"), false);
            Texture2D asia2Props = ImportBldgDds(Path.Combine(asiaAtlasDir, "building_asia_atlas_2_a_properties.dds"), false);

            Texture2D westDiff   = ImportBldgDds(Path.Combine(westAtlasDir, "building_western_atlas_diffuse.dds"), true);
            Texture2D westNorm   = ImportBldgDds(Path.Combine(westAtlasDir, "building_western_atlas_normal.dds"), false);
            Texture2D westProps  = ImportBldgDds(Path.Combine(westAtlasDir, "building_western_atlas_properties.dds"), false);

            Texture2D westTempleDiff  = ImportBldgDds(Path.Combine(Ck3HoldingsRoot, "western_temple_christian_01_diffuse.dds"), true);
            Texture2D westTempleNorm  = ImportBldgDds(Path.Combine(Ck3HoldingsRoot, "western_temple_christian_01_normal.dds"), false);
            Texture2D westTempleProps = ImportBldgDds(Path.Combine(Ck3HoldingsRoot, "western_temple_christian_01_properties.dds"), false);

            Texture2D tgpCastleUnique = ImportBldgDds(Path.Combine(tgpDir, "tgp_building_chinese_castle_01_unique.dds"), false);
            // CRITICAL FIX: tgp_building_chinese_city_01_a_unique.dds is DX10/BC7 (NOT vertically flipped by Unity IHV importer!)
            Texture2D tgpCityUniqueRaw = ImportBldgDds(Path.Combine(tgpDir, "tgp_building_chinese_city_01_a_unique.dds"), false);
            Texture2D tgpCityUnique    = CK3NaturalPropsBuilder.CreateVerticallyFlippedPng(
                tgpCityUniqueRaw,
                AssetRoot + "/Props/Buildings/Textures/tgp_building_chinese_city_01_a_unique_vflip.png",
                isSrgb: false);
            Texture2D tgpTempleUnique = ImportBldgDds(Path.Combine(tgpDir, "tgp_building_chinese_temple_01_unique.dds"), false);
            Texture2D tgpPagodaUnique = ImportBldgDds(Path.Combine(tgpDir, "tgp_building_chinese_pagoda_01_unique.dds"), false);
            Texture2D westCastleUnique = ImportBldgDds(Path.Combine(Ck3HoldingsRoot, "building_western_castle_01_unique.dds"), false);
            Texture2D westCityUnique   = ImportBldgDds(Path.Combine(Ck3HoldingsRoot, "western_city_01_a_unique.dds"), false);

            // 2. Build 4 Authentic CK3 East Asian (TGP) Holdings
            // Note: Paradox CK3 PBR building diffuse textures are calibrated dark (0.18..0.35 sRGB);
            // calibrated _BaseColor lifts harmonize all 8 CK3 holdings with the sunny WorldBox diorama lighting!
            result.Buildings.Add(BuildCk3Holding("CK3Bldg_TGP_Castle", "tgp",
                Path.Combine(tgpDir, "tgp_building_chinese_castle_01.mesh"), useAtlasUv1: true, yReadabilityScale: 1.0f,
                buildingShader, asia1Diff, asia1Norm, asia1Props, tgpCastleUnique, envCubemap, userTintStrength: 0.42f, baseTintStrength: 0.12f,
                baseColorOverride: new Color(1.68f, 1.64f, 1.56f, 1f)));

            result.Buildings.Add(BuildCk3Holding("CK3Bldg_TGP_City", "tgp",
                Path.Combine(tgpDir, "tgp_building_chinese_city_01.mesh"), useAtlasUv1: true, yReadabilityScale: 1.35f,
                buildingShader, asia2Diff, asia2Norm, asia2Props, tgpCityUnique, envCubemap, userTintStrength: 0.42f, baseTintStrength: 0.12f,
                baseColorOverride: new Color(1.88f, 1.82f, 1.72f, 1f)));

            result.Buildings.Add(BuildCk3Holding("CK3Bldg_TGP_Temple", "tgp",
                Path.Combine(tgpDir, "tgp_building_chinese_temple_01.mesh"), useAtlasUv1: true, yReadabilityScale: 1.0f,
                buildingShader, asia1Diff, asia1Norm, asia1Props, tgpTempleUnique, envCubemap, userTintStrength: 0.42f, baseTintStrength: 0.12f,
                baseColorOverride: new Color(1.92f, 1.86f, 1.78f, 1f)));

            result.Buildings.Add(BuildCk3Holding("CK3Bldg_TGP_Pagoda", "tgp",
                Path.Combine(tgpDir, "tgp_building_chinese_pagoda_01.mesh"), useAtlasUv1: true, yReadabilityScale: 1.0f,
                buildingShader, asia1Diff, asia1Norm, asia1Props, tgpPagodaUnique, envCubemap, userTintStrength: 0.42f, baseTintStrength: 0.10f,
                baseColorOverride: new Color(1.76f, 1.72f, 1.64f, 1f)));

            // 3. Build 4 Authentic CK3 Western Medieval & Tribal Holdings
            result.Buildings.Add(BuildCk3Holding("CK3Bldg_West_Castle", "western",
                Path.Combine(Ck3HoldingsRoot, "building_western_castle_01.mesh"), useAtlasUv1: true, yReadabilityScale: 1.0f,
                buildingShader, westDiff, westNorm, westProps, westCastleUnique, envCubemap, userTintStrength: 0.44f, baseTintStrength: 0.12f,
                baseColorOverride: new Color(2.05f, 1.98f, 1.88f, 1f)));

            result.Buildings.Add(BuildCk3Holding("CK3Bldg_West_City", "western",
                Path.Combine(Ck3HoldingsRoot, "western_city_01_a.mesh"), useAtlasUv1: true, yReadabilityScale: 1.20f,
                buildingShader, westDiff, westNorm, westProps, westCityUnique, envCubemap, userTintStrength: 0.48f, baseTintStrength: 0.12f,
                baseColorOverride: new Color(2.30f, 2.22f, 2.10f, 1f)));

            result.Buildings.Add(BuildCk3Holding("CK3Bldg_West_Temple", "western",
                Path.Combine(Ck3HoldingsRoot, "western_temple_christian_01.mesh"), useAtlasUv1: false, yReadabilityScale: 1.0f,
                buildingShader, westTempleDiff, westTempleNorm, westTempleProps, null, envCubemap, userTintStrength: 0.42f, baseTintStrength: 0.12f,
                baseColorOverride: new Color(2.15f, 2.08f, 1.98f, 1f)));

            result.Buildings.Add(BuildCk3Holding("CK3Bldg_Tribal", "tribal",
                Path.Combine(tribalDir, "building_western_tribal_01_a.mesh"), useAtlasUv1: false, yReadabilityScale: 1.25f,
                buildingShader, westDiff, westNorm, westProps, null, envCubemap, userTintStrength: 0.42f, baseTintStrength: 0.14f,
                baseColorOverride: new Color(2.25f, 2.15f, 1.96f, 1f)));

            // 4. Generate crisp 512x512 Procedural CK3-Styled Architectural Trim Atlas (Diffuse + RRxG Normal + PBR Properties)
            GenerateCustomBuildingAtlas(out Texture2D customDiff, out Texture2D customNorm, out Texture2D customProps);
            result.CustomDiff = customDiff;
            result.CustomNorm = customNorm;
            result.CustomProps = customProps;

            // 5. Build 5 Sculpted Custom CK3-Styled Miniature Buildings (footprint=1.0, ground/water pivot at localY=0)
            result.Buildings.Add(BuildCustomBuilding("CK3Custom_House_Small",  CreateSmallHouseMesh(),  buildingShader, customDiff, customNorm, customProps, envCubemap, userTintStrength: 0.58f, baseTintStrength: 0.08f));
            result.Buildings.Add(BuildCustomBuilding("CK3Custom_House_Medium", CreateMediumHouseMesh(), buildingShader, customDiff, customNorm, customProps, envCubemap, userTintStrength: 0.58f, baseTintStrength: 0.08f));
            result.Buildings.Add(BuildCustomBuilding("CK3Custom_Watchtower",   CreateWatchtowerMesh(),  buildingShader, customDiff, customNorm, customProps, envCubemap, userTintStrength: 0.65f, baseTintStrength: 0.08f));
            result.Buildings.Add(BuildCustomBuilding("CK3Custom_Dock",         CreateDockMesh(),        buildingShader, customDiff, customNorm, customProps, envCubemap, userTintStrength: 0.52f, baseTintStrength: 0.06f));
            result.Buildings.Add(BuildCustomBuilding("CK3Custom_Utility",      CreateUtilityMillMesh(), buildingShader, customDiff, customNorm, customProps, envCubemap, userTintStrength: 0.55f, baseTintStrength: 0.08f));

            // 6. Build 3D Flickering Bonfire Prefab (CK3Custom_Bonfire.prefab: BonfireBase stones+logs+embers + BonfireFlame 3-card GPU-instanced fire)
            result.Buildings.Add(BuildBonfirePrefab(buildingShader, flameShader, customDiff, customNorm, customProps, envCubemap));

            // Collect explicit bundle assets
            result.ExplicitBundleAssets.Add(AssetRoot + "/Shaders/CK3Building3DBuiltin.shader");
            foreach (BuildingAssetMetric b in result.Buildings)
            {
                if (!string.IsNullOrEmpty(b.PrefabAssetPath))
                {
                    result.ExplicitBundleAssets.Add(b.PrefabAssetPath);
                }
                else
                {
                    result.ExplicitBundleAssets.Add(b.MeshAssetPath);
                    result.ExplicitBundleAssets.Add(b.MaterialAssetPath);
                }
                if (!string.IsNullOrEmpty(b.Lod1MeshAssetPath))
                    result.ExplicitBundleAssets.Add(b.Lod1MeshAssetPath);
            }

            return result;
        }

        public static void VerifyInBundle(AssetBundle bundle)
        {
            string shaderPath = (AssetRoot + "/Shaders/CK3Building3DBuiltin.shader").ToLowerInvariant();
            Shader s = bundle.LoadAsset<Shader>(shaderPath);
            if (s == null || s.name != ShaderBuilding3DName || !s.isSupported)
                throw new InvalidOperationException("Building shader invalid in bundle: " + shaderPath);
            Debug.Log("[CK3Verify] Shader OK: " + s.name + " supported=" + s.isSupported + " passes=" + s.passCount);

            string[] ids =
            {
                "CK3Bldg_TGP_Castle", "CK3Bldg_TGP_City", "CK3Bldg_TGP_Temple", "CK3Bldg_TGP_Pagoda",
                "CK3Bldg_West_Castle", "CK3Bldg_West_City", "CK3Bldg_West_Temple", "CK3Bldg_Tribal",
                "CK3Custom_House_Small", "CK3Custom_House_Medium", "CK3Custom_Watchtower", "CK3Custom_Dock", "CK3Custom_Utility"
            };

            foreach (string id in ids)
            {
                string meshPath = (AssetRoot + "/Props/Buildings/" + id + ".asset").ToLowerInvariant();
                string matPath = (AssetRoot + "/Props/Buildings/" + id + ".mat").ToLowerInvariant();
                Mesh m = bundle.LoadAsset<Mesh>(meshPath);
                Material mat = bundle.LoadAsset<Material>(matPath);
                if (m == null || m.vertexCount == 0 || m.subMeshCount != 1)
                    throw new InvalidOperationException("Building mesh invalid in bundle: " + meshPath);
                if (mat == null || mat.shader == null || mat.shader.name != ShaderBuilding3DName || !mat.shader.isSupported || !mat.enableInstancing)
                    throw new InvalidOperationException("Building material invalid in bundle: " + matPath);
                if (mat.GetTexture("_BaseMap") == null || mat.GetTexture("_NormalMap") == null || mat.GetTexture("_PropertiesMap") == null || mat.GetTexture("_CK3EnvMap") == null)
                    throw new InvalidOperationException("Building material missing core texture: " + matPath);
                if (mat.GetFloat("_UseUniqueAO") > 0.5f && mat.GetTexture("_UniqueMap") == null)
                    throw new InvalidOperationException("Building material missing _UniqueMap: " + matPath);

                Debug.Log("[CK3Verify] Building OK: " + id + " verts=" + m.vertexCount + " tris=" + (m.GetIndexCount(0) / 3) +
                          " instancing=" + mat.enableInstancing + " minY=" + m.bounds.min.y.ToString("F3") +
                          " maxY=" + m.bounds.max.y.ToString("F3") + " size=" + m.bounds.size.ToString("F3"));
            }

            // Verify LOD_1 meshes for all 8 heavy CK3 holding buildings
            string[] lod1Ids =
            {
                "CK3Bldg_TGP_Castle", "CK3Bldg_TGP_City", "CK3Bldg_TGP_Temple", "CK3Bldg_TGP_Pagoda",
                "CK3Bldg_West_Castle", "CK3Bldg_West_City", "CK3Bldg_West_Temple", "CK3Bldg_Tribal"
            };
            foreach (string id in lod1Ids)
            {
                string lod1Path = (AssetRoot + "/Props/Buildings/" + id + "_LOD1.asset").ToLowerInvariant();
                Mesh lod1 = bundle.LoadAsset<Mesh>(lod1Path);
                if (lod1 == null || lod1.vertexCount == 0 || lod1.subMeshCount != 1 || lod1.GetIndexCount(0) < 3)
                    throw new InvalidOperationException("Building LOD1 mesh invalid in bundle: " + lod1Path);
                Debug.Log("[CK3Verify] Building LOD1 OK: " + id + "_LOD1 verts=" + lod1.vertexCount + " tris=" + (lod1.GetIndexCount(0) / 3));
            }

            // Verify 14th building: multi-part GPU-instanced CK3Custom_Bonfire.prefab
            string bonfirePath = (AssetRoot + "/Props/Buildings/CK3Custom_Bonfire.prefab").ToLowerInvariant();
            GameObject bonfire = bundle.LoadAsset<GameObject>(bonfirePath);
            if (bonfire == null)
                throw new InvalidOperationException("CK3Custom_Bonfire.prefab missing in bundle!");
            MeshRenderer[] bRenderers = bonfire.GetComponentsInChildren<MeshRenderer>(true);
            if (bRenderers.Length != 2)
                throw new InvalidOperationException("CK3Custom_Bonfire.prefab expected 2 renderers, got " + bRenderers.Length);
            foreach (MeshRenderer mr in bRenderers)
            {
                MeshFilter mf = mr.GetComponent<MeshFilter>();
                Material mat = mr.sharedMaterial;
                if (mf == null || mf.sharedMesh == null || mf.sharedMesh.vertexCount == 0)
                    throw new InvalidOperationException("CK3Custom_Bonfire child missing mesh: " + mr.name);
                if (mat == null || mat.shader == null || !mat.shader.isSupported || !mat.enableInstancing)
                    throw new InvalidOperationException("CK3Custom_Bonfire child invalid/non-instanced material: " + mr.name);
            }
            Debug.Log("[CK3Verify] Building Prefab OK: CK3Custom_Bonfire renderers=" + bRenderers.Length + " (instancing=True on all parts)");
        }

        private static Texture2D ImportBldgDds(string srcFullPath, bool isSrgb)
        {
            string destAsset = AssetRoot + "/Props/Buildings/Textures/" + Path.GetFileName(srcFullPath);
            return CK3TabletopBundleBuilder.ImportTexture2DDds(srcFullPath, destAsset, isSrgb, TextureWrapMode.Repeat);
        }

        private static BuildingAssetMetric BuildCk3Holding(
            string id,
            string style,
            string sourceMeshPath,
            bool useAtlasUv1,
            float yReadabilityScale,
            Shader buildingShader,
            Texture2D diffuse,
            Texture2D normal,
            Texture2D props,
            Texture2D uniqueAo,
            Cubemap envCubemap,
            float userTintStrength,
            float baseTintStrength,
            Color? baseColorOverride = null)
        {
            // Take ONLY parts[0] (full LOD_0 holding mesh, skipping LOD_1/2/3, decal_plane & collision shapes)
            PdxBldgPart p0 = ReadFirstPdxHoldingPart(sourceMeshPath);

            Bounds raw = new Bounds(p0.Positions[0], Vector3.zero);
            for (int i = 1; i < p0.Positions.Length; i++) raw.Encapsulate(p0.Positions[i]);

            float centerX = raw.center.x;
            float centerZ = raw.center.z;
            float footprint = Mathf.Max(raw.size.x, raw.size.z, 0.1f);
            float scale = 1.0f / footprint;

            int vCount = p0.Positions.Length;
            Vector3[] verts = new Vector3[vCount];
            Vector3[] norms = new Vector3[vCount];
            Vector4[] tans = new Vector4[vCount];
            Vector2[] uv0 = new Vector2[vCount];
            Vector2[] uv2 = new Vector2[vCount];
            Color[] cols = new Color[vCount];

            bool swapAtlasUv = useAtlasUv1 && p0.Uv1 != null && p0.Uv1.Length == vCount;
            Vector2[] primaryUvs = swapAtlasUv ? p0.Uv1 : p0.Uv0;
            Vector2[] secondaryUvs = swapAtlasUv ? p0.Uv0 : p0.Uv1;

            for (int i = 0; i < vCount; i++)
            {
                Vector3 pos = p0.Positions[i];
                // Keep localY=0 ground pivot intact so buried foundations never float on 3D slopes!
                verts[i] = new Vector3((pos.x - centerX) * scale, pos.y * scale * yReadabilityScale, (pos.z - centerZ) * scale);

                Vector3 n = (p0.Normals != null && p0.Normals.Length == vCount) ? p0.Normals[i] : Vector3.up;
                if (Mathf.Abs(yReadabilityScale - 1.0f) > 0.001f)
                    n = new Vector3(n.x, n.y / yReadabilityScale, n.z).normalized;
                norms[i] = n;

                tans[i] = (p0.Tangents != null && p0.Tangents.Length == vCount) ? p0.Tangents[i] : new Vector4(1, 0, 0, 1);
                uv0[i] = (primaryUvs != null && primaryUvs.Length == vCount) ? primaryUvs[i] : Vector2.zero;
                uv2[i] = (secondaryUvs != null && secondaryUvs.Length == vCount) ? secondaryUvs[i] : uv0[i];
                cols[i] = Color.white;
            }

            Mesh mesh = new Mesh
            {
                name = id,
                indexFormat = vCount > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16
            };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetTangents(tans);
            mesh.SetUVs(0, uv0);
            mesh.SetUVs(1, uv2);
            mesh.SetColors(cols);
            mesh.subMeshCount = 1;
            mesh.SetTriangles(p0.Indices, 0, false);
            mesh.RecalculateBounds();

            string meshPath = AssetRoot + "/Props/Buildings/" + id + ".asset";
            mesh = CK3TabletopBundleBuilder.SaveOrReplaceAsset(mesh, meshPath);

            // Build matching LOD_1 mesh (55-75% triangle reduction, identical pivot/UVs/material for seamless zoom LOD)
            Mesh lod1Mesh = BuildHoldingLod1Mesh(id + "_LOD1", sourceMeshPath, mesh, centerX, centerZ, scale, yReadabilityScale, useAtlasUv1);
            string lod1MeshPath = AssetRoot + "/Props/Buildings/" + id + "_LOD1.asset";
            lod1Mesh = CK3TabletopBundleBuilder.SaveOrReplaceAsset(lod1Mesh, lod1MeshPath);
            int lod1Tris = (int)(lod1Mesh.GetIndexCount(0) / 3);
            Debug.Log("[CK3Builder] Built LOD1 for " + id + ": " + (mesh.GetIndexCount(0) / 3) + " -> " + lod1Tris + " tris");

            string matPath = AssetRoot + "/Props/Buildings/" + id + ".mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null) { mat = new Material(buildingShader); AssetDatabase.CreateAsset(mat, matPath); }
            else mat.shader = buildingShader;

            ConfigureBuildingMaterial(mat, id, diffuse, normal, props, uniqueAo, envCubemap,
                useUniqueAo: uniqueAo != null && swapAtlasUv,
                useVertexColor: false,
                userTintStrength: userTintStrength,
                baseTintStrength: baseTintStrength);
            if (baseColorOverride.HasValue)
            {
                mat.SetColor("_BaseColor", baseColorOverride.Value);
                EditorUtility.SetDirty(mat);
            }

            return new BuildingAssetMetric
            {
                Id = id,
                Style = style,
                MeshAssetPath = meshPath,
                Lod1MeshAssetPath = lod1MeshPath,
                MaterialAssetPath = matPath,
                VertexCount = mesh.vertexCount,
                TriangleCount = (int)(mesh.GetIndexCount(0) / 3),
                Lod1TriangleCount = lod1Tris,
                NormalizedBoundsMin = mesh.bounds.min,
                NormalizedBoundsMax = mesh.bounds.max,
                NormalizedHeight = mesh.bounds.max.y,
                NormalizedFootprint = Mathf.Max(mesh.bounds.size.x, mesh.bounds.size.z)
            };
        }

        private static Mesh BuildHoldingLod1Mesh(
            string lod1Name,
            string sourceMeshPath,
            Mesh lod0Mesh,
            float centerX,
            float centerZ,
            float scale,
            float yReadabilityScale,
            bool useAtlasUv1)
        {
            int lod0Tris = (int)(lod0Mesh.GetIndexCount(0) / 3);
            // 1. Try native CK3 LOD_1 / LOD_2 part if it has valid matching UVs and 15%..55% of LOD_0 triangles
            List<PdxBldgPart> allParts = ReadAllPdxHoldingParts(sourceMeshPath);
            PdxBldgPart bestNative = null;
            for (int i = 1; i < allParts.Count; i++)
            {
                PdxBldgPart pt = allParts[i];
                if (pt.Positions == null || pt.Indices == null || pt.Indices.Length < 24) continue;
                int ptTris = pt.Indices.Length / 3;
                if (ptTris < Math.Max(36, lod0Tris * 0.14f) || ptTris > lod0Tris * 0.58f) continue;

                // Reject flat ground decals and tiny collision boxes
                Bounds pb = new Bounds(pt.Positions[0], Vector3.zero);
                for (int k = 1; k < pt.Positions.Length; k++) pb.Encapsulate(pt.Positions[k]);
                if (pb.size.y < 0.25f) continue;

                bool hasMatchingUv = useAtlasUv1
                    ? (pt.Uv1 != null && pt.Uv1.Length == pt.Positions.Length)
                    : (pt.Uv0 != null && pt.Uv0.Length == pt.Positions.Length);
                if (!hasMatchingUv) continue;

                if (bestNative == null || ptTris < bestNative.Indices.Length / 3)
                    bestNative = pt;
            }

            if (bestNative != null)
            {
                int vc = bestNative.Positions.Length;
                Vector3[] v = new Vector3[vc];
                Vector3[] n = new Vector3[vc];
                Vector4[] t = new Vector4[vc];
                Vector2[] u0 = new Vector2[vc];
                Vector2[] u2 = new Vector2[vc];
                Color[] c = new Color[vc];
                bool swap = useAtlasUv1 && bestNative.Uv1 != null && bestNative.Uv1.Length == vc;
                Vector2[] pUv = swap ? bestNative.Uv1 : bestNative.Uv0;
                Vector2[] sUv = swap ? bestNative.Uv0 : bestNative.Uv1;
                for (int i = 0; i < vc; i++)
                {
                    Vector3 pos = bestNative.Positions[i];
                    v[i] = new Vector3((pos.x - centerX) * scale, pos.y * scale * yReadabilityScale, (pos.z - centerZ) * scale);
                    Vector3 nn = (bestNative.Normals != null && bestNative.Normals.Length == vc) ? bestNative.Normals[i] : Vector3.up;
                    if (Mathf.Abs(yReadabilityScale - 1.0f) > 0.001f)
                        nn = new Vector3(nn.x, nn.y / yReadabilityScale, nn.z).normalized;
                    n[i] = nn;
                    t[i] = (bestNative.Tangents != null && bestNative.Tangents.Length == vc) ? bestNative.Tangents[i] : new Vector4(1, 0, 0, 1);
                    u0[i] = (pUv != null && pUv.Length == vc) ? pUv[i] : Vector2.zero;
                    u2[i] = (sUv != null && sUv.Length == vc) ? sUv[i] : u0[i];
                    c[i] = Color.white;
                }
                Mesh m = new Mesh { name = lod1Name, indexFormat = vc > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                m.SetVertices(v); m.SetNormals(n); m.SetTangents(t); m.SetUVs(0, u0); m.SetUVs(1, u2); m.SetColors(c);
                m.subMeshCount = 1; m.SetTriangles(bestNative.Indices, 0, false); m.RecalculateBounds();
                return m;
            }

            // 2. Fallback: Quantized spatial-grid vertex-weld decimation (targets ~30%..42% of LOD_0 triangles, preserves pivot & UV seams)
            return SimplifyMeshBySpatialGrid(lod0Mesh, lod1Name, targetRatio: 0.36f);
        }

        private static Mesh SimplifyMeshBySpatialGrid(Mesh src, string newName, float targetRatio)
        {
            Vector3[] srcV = src.vertices;
            Vector3[] srcN = src.normals;
            Vector4[] srcT = src.tangents;
            Vector2[] srcU0 = src.uv;
            Vector2[] srcU2 = src.uv2;
            Color[] srcC = src.colors;
            int[] srcTri = src.triangles;
            int srcTriCount = srcTri.Length / 3;
            int targetTris = Mathf.Max(48, Mathf.RoundToInt(srcTriCount * targetRatio));

            // Binary-search grid cell size to land right near targetTris
            float lo = 0.008f;
            float hi = 0.24f;
            float bestCell = 0.055f;
            int bestDiff = int.MaxValue;
            for (int iter = 0; iter < 10; iter++)
            {
                float mid = (lo + hi) * 0.5f;
                int count = CountWeldedTris(srcV, srcTri, mid);
                int diff = Mathf.Abs(count - targetTris);
                if (count >= 36 && diff < bestDiff) { bestDiff = diff; bestCell = mid; }
                if (count > targetTris) lo = mid;
                else hi = mid;
            }

            float invCell = 1.0f / bestCell;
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
                long key = QuantizePosKey(srcV[i], invCell);
                if (!cellMap.TryGetValue(key, out int idx))
                {
                    idx = outV.Count;
                    cellMap[key] = idx;
                    outV.Add(srcV[i]);
                    outN.Add(srcN != null && srcN.Length == srcV.Length ? srcN[i] : Vector3.up);
                    outT.Add(srcT != null && srcT.Length == srcV.Length ? srcT[i] : new Vector4(1, 0, 0, 1));
                    outU0.Add(srcU0 != null && srcU0.Length == srcV.Length ? srcU0[i] : Vector2.zero);
                    outU2.Add(srcU2 != null && srcU2.Length == srcV.Length ? srcU2[i] : Vector2.zero);
                    outC.Add(srcC != null && srcC.Length == srcV.Length ? srcC[i] : Color.white);
                }
                remap[i] = idx;
            }

            List<int> outTris = new List<int>(srcTri.Length / 2);
            for (int t = 0; t < srcTri.Length; t += 3)
            {
                int a = remap[srcTri[t]];
                int b = remap[srcTri[t + 1]];
                int c = remap[srcTri[t + 2]];
                if (a == b || b == c || c == a) continue;
                outTris.Add(a); outTris.Add(b); outTris.Add(c);
            }

            Mesh m = new Mesh { name = newName, indexFormat = outV.Count > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            m.SetVertices(outV);
            m.SetNormals(outN);
            m.SetTangents(outT);
            m.SetUVs(0, outU0);
            m.SetUVs(1, outU2);
            m.SetColors(outC);
            m.subMeshCount = 1;
            m.SetTriangles(outTris, 0, false);
            m.RecalculateBounds();
            return m;
        }

        private static int CountWeldedTris(Vector3[] v, int[] tri, float cell)
        {
            float inv = 1.0f / cell;
            Dictionary<long, int> map = new Dictionary<long, int>(v.Length);
            int[] remap = new int[v.Length];
            int next = 0;
            for (int i = 0; i < v.Length; i++)
            {
                long k = QuantizePosKey(v[i], inv);
                if (!map.TryGetValue(k, out int idx)) { idx = next++; map[k] = idx; }
                remap[i] = idx;
            }
            int valid = 0;
            for (int t = 0; t < tri.Length; t += 3)
            {
                int a = remap[tri[t]], b = remap[tri[t + 1]], c = remap[tri[t + 2]];
                if (a != b && b != c && c != a) valid++;
            }
            return valid;
        }

        private static long QuantizePosKey(Vector3 p, float invCell)
        {
            long ix = Mathf.RoundToInt(p.x * invCell) + 1048576L;
            long iy = Mathf.RoundToInt(p.y * invCell) + 1048576L;
            long iz = Mathf.RoundToInt(p.z * invCell) + 1048576L;
            return (ix & 0x1FFFFFL) | ((iy & 0x1FFFFFL) << 21) | ((iz & 0x1FFFFFL) << 42);
        }

        private static BuildingAssetMetric BuildCustomBuilding(
            string id,
            Mesh rawMesh,
            Shader buildingShader,
            Texture2D diffuse,
            Texture2D normal,
            Texture2D props,
            Cubemap envCubemap,
            float userTintStrength,
            float baseTintStrength)
        {
            rawMesh.name = id;
            rawMesh.RecalculateBounds();
            string meshPath = AssetRoot + "/Props/Buildings/" + id + ".asset";
            Mesh mesh = CK3TabletopBundleBuilder.SaveOrReplaceAsset(rawMesh, meshPath);

            string matPath = AssetRoot + "/Props/Buildings/" + id + ".mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null) { mat = new Material(buildingShader); AssetDatabase.CreateAsset(mat, matPath); }
            else mat.shader = buildingShader;

            ConfigureBuildingMaterial(mat, id, diffuse, normal, props, null, envCubemap,
                useUniqueAo: false,
                useVertexColor: true,
                userTintStrength: userTintStrength,
                baseTintStrength: baseTintStrength);

            return new BuildingAssetMetric
            {
                Id = id,
                Style = "custom",
                MeshAssetPath = meshPath,
                MaterialAssetPath = matPath,
                VertexCount = mesh.vertexCount,
                TriangleCount = (int)(mesh.GetIndexCount(0) / 3),
                NormalizedBoundsMin = mesh.bounds.min,
                NormalizedBoundsMax = mesh.bounds.max,
                NormalizedHeight = mesh.bounds.max.y,
                NormalizedFootprint = Mathf.Max(mesh.bounds.size.x, mesh.bounds.size.z)
            };
        }

        private static void ConfigureBuildingMaterial(
            Material mat,
            string name,
            Texture2D diffuse,
            Texture2D normal,
            Texture2D props,
            Texture2D uniqueAo,
            Cubemap envCubemap,
            bool useUniqueAo,
            bool useVertexColor,
            float userTintStrength,
            float baseTintStrength)
        {
            mat.name = name;
            mat.enableInstancing = true;
            mat.SetTexture("_BaseMap", diffuse);
            mat.SetTexture("_NormalMap", normal);
            mat.SetTexture("_PropertiesMap", props);
            if (uniqueAo != null) mat.SetTexture("_UniqueMap", uniqueAo);
            mat.SetTexture("_CK3EnvMap", envCubemap);

            mat.SetFloat("_UseUniqueAO", useUniqueAo ? 1.0f : 0.0f);
            mat.SetFloat("_UniqueAoStrength", 0.48f);
            mat.SetFloat("_UseVertexColor", useVertexColor ? 1.0f : 0.0f);

            mat.SetColor("_BaseColor", Color.white);
            mat.SetColor("_InstanceColor", Color.white);
            mat.SetFloat("_UserTintStrength", userTintStrength);
            mat.SetFloat("_BaseTintStrength", baseTintStrength);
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
            mat.SetFloat("_Warmth", 0f);
            mat.SetFloat("_Brightness", 1f);
            mat.renderQueue = (int)RenderQueue.Geometry + 18;
            EditorUtility.SetDirty(mat);
        }

        // ---------------- Procedural 512x512 CK3 Architectural Trim Atlas ----------------
        // Q0 (0..0.5, 0..0.5): Dressed Ashlar Stone Masonry
        // Q1 (0.5..1, 0..0.5): Half-Timbered Cream Stucco Walls with Timber Beams & Warm Recessed Windows
        // Q2 (0..0.5, 0.5..1): Overlapping Curved Clay/Slate Roof Tiles
        // Q3 (0.5..1, 0.5..1): Weathered Oak Planks & Harbour Pier Decking

        private static void GenerateCustomBuildingAtlas(out Texture2D diffTex, out Texture2D normTex, out Texture2D propsTex)
        {
            const int S = 512;
            const int H = 256;
            Color[] diff = new Color[S * S];
            float[] height = new float[S * S];
            Color[] props = new Color[S * S];

            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    bool right = x >= H;
                    bool top = y >= H;
                    float u = (x % H) / (float)H;
                    float v = (y % H) / (float)H;
                    float n1 = ValueNoise(x * 0.08f, y * 0.08f);
                    float n2 = ValueNoise(x * 0.23f + 13.7f, y * 0.23f + 7.1f);
                    float grain = (n1 * 0.65f + n2 * 0.35f) - 0.5f;

                    Color c;
                    float hVal;
                    float rough;
                    float spec = 0.25f;

                    if (!right && !top)
                    {
                        // Q0: Ashlar Stone Masonry
                        int row = Mathf.FloorToInt(v * 8.0f);
                        float rowF = (v * 8.0f) - row;
                        float colShift = (row % 2 == 0) ? 0.0f : 0.5f;
                        float colRaw = u * 4.0f + colShift;
                        int col = Mathf.FloorToInt(colRaw);
                        float colF = colRaw - col;
                        float mortarH = Mathf.Min(rowF, 1.0f - rowF);
                        float mortarV = Mathf.Min(colF, 1.0f - colF);
                        float bevel = Mathf.Clamp01(Mathf.Min(mortarH * 7.5f, mortarV * 10.0f));
                        float blockTone = 0.86f + Hash2(col, row) * 0.24f;

                        c = new Color(0.56f, 0.53f, 0.48f, 1f) * blockTone;
                        c = Color.Lerp(new Color(0.30f, 0.28f, 0.25f, 1f), c, bevel);
                        c += new Color(grain * 0.09f, grain * 0.085f, grain * 0.08f, 0f);
                        hVal = bevel * 0.75f + grain * 0.16f;
                        rough = Mathf.Lerp(0.92f, 0.78f, bevel);
                        spec = 0.22f;
                    }
                    else if (right && !top)
                    {
                        // Q1: Half-Timbered Warm Plaster Wall + Dark Oak Beams + Shuttered Warm Window
                        bool beamH = (v < 0.11f) || (v > 0.89f) || (Mathf.Abs(v - 0.50f) < 0.055f);
                        bool beamV = (u < 0.08f) || (u > 0.92f) || (Mathf.Abs(u - 0.50f) < 0.045f);
                        bool win1 = (u > 0.19f && u < 0.39f && v > 0.58f && v < 0.81f);
                        bool win2 = (u > 0.61f && u < 0.81f && v > 0.58f && v < 0.81f);
                        bool door = (u > 0.39f && u < 0.61f && v < 0.44f);

                        if (door)
                        {
                            float plank = Mathf.Sin(u * 120.0f) * 0.04f;
                            c = new Color(0.32f + plank, 0.21f + plank * 0.7f, 0.13f, 1f) + new Color(grain * 0.05f, grain * 0.04f, grain * 0.03f, 0f);
                            hVal = 0.25f + plank * 0.5f;
                            rough = 0.82f;
                            spec = 0.24f;
                        }
                        else if (win1 || win2)
                        {
                            float wu = win1 ? (u - 0.19f) / 0.20f : (u - 0.61f) / 0.20f;
                            float wv = (v - 0.58f) / 0.23f;
                            bool frame = wu < 0.14f || wu > 0.86f || wv < 0.14f || wv > 0.86f || Mathf.Abs(wu - 0.5f) < 0.07f || Mathf.Abs(wv - 0.5f) < 0.07f;
                            if (frame)
                            {
                                c = new Color(0.24f, 0.16f, 0.10f, 1f);
                                hVal = 0.60f;
                                rough = 0.80f;
                            }
                            else
                            {
                                // Soft warm candle-lit leaded glass window
                                c = new Color(0.90f, 0.70f, 0.36f, 1f);
                                hVal = 0.15f;
                                rough = 0.32f;
                                spec = 0.55f;
                            }
                        }
                        else if (beamH || beamV)
                        {
                            c = new Color(0.38f, 0.27f, 0.18f, 1f) + new Color(grain * 0.07f, grain * 0.05f, grain * 0.04f, 0f);
                            hVal = 0.82f + grain * 0.08f;
                            rough = 0.80f;
                            spec = 0.24f;
                        }
                        else
                        {
                            // Bright warm aged lime plaster
                            c = new Color(0.88f, 0.83f, 0.73f, 1f) + new Color(grain * 0.08f, grain * 0.075f, grain * 0.065f, 0f);
                            hVal = 0.48f + grain * 0.10f;
                            rough = 0.85f;
                            spec = 0.16f;
                        }
                    }
                    else if (!right && top)
                    {
                        // Q2: Overlapping Curved Clay / Slate Roof Shingles
                        int row = Mathf.FloorToInt(v * 10.0f);
                        float rowF = (v * 10.0f) - row;
                        float colRaw = u * 9.0f + (row % 2 == 0 ? 0.0f : 0.5f);
                        int col = Mathf.FloorToInt(colRaw);
                        float colF = colRaw - col;
                        float arch = Mathf.Sin(colF * Mathf.PI);
                        float lip = Mathf.Clamp01(rowF * 4.5f);
                        float tileShade = 0.84f + Hash2(col + 17, row + 31) * 0.26f;

                        // Crisp light terracotta/stone shingle base so custom roofs stay bright & detailed under any kingdom tint
                        c = new Color(0.90f, 0.86f, 0.82f, 1f) * tileShade * (0.80f + 0.20f * lip) * (0.90f + 0.10f * arch);
                        c += new Color(grain * 0.06f, grain * 0.055f, grain * 0.05f, 0f);
                        hVal = (0.35f + 0.50f * (1.0f - rowF * 0.65f) * arch) * lip + grain * 0.08f;
                        rough = 0.66f;
                        spec = 0.30f;
                    }
                    else
                    {
                        // Q3: Weathered Oak Timber Planks & Pier Decking
                        int plankIdx = Mathf.FloorToInt(u * 8.0f);
                        float pU = (u * 8.0f) - plankIdx;
                        float seam = Mathf.Clamp01(Mathf.Min(pU, 1.0f - pU) * 14.0f);
                        float plankTone = 0.84f + Hash2(plankIdx + 5, 11) * 0.28f;
                        float woodGrain = (ValueNoise(u * 60.0f, v * 12.0f) - 0.5f) * 0.14f;

                        c = new Color(0.50f, 0.37f, 0.24f, 1f) * plankTone * (0.55f + 0.45f * seam);
                        c += new Color(woodGrain, woodGrain * 0.8f, woodGrain * 0.6f, 0f);
                        hVal = seam * 0.72f + woodGrain * 0.5f;
                        rough = 0.80f;
                        spec = 0.22f;
                    }

                    diff[y * S + x] = new Color(Mathf.Clamp01(c.r), Mathf.Clamp01(c.g), Mathf.Clamp01(c.b), 1f);
                    height[y * S + x] = Mathf.Clamp01(hVal);
                    props[y * S + x] = new Color(0f, spec, 0f, rough);
                }
            }

            // Encode height derivatives into CK3 RRxG normal map: G = nx*0.5+0.5, A = (-ny)*0.5+0.5
            Color[] norm = new Color[S * S];
            for (int y = 0; y < S; y++)
            {
                int qy = (y / H) * H;
                int y0 = qy + ((y - qy + H - 1) % H);
                int y1 = qy + ((y - qy + 1) % H);
                for (int x = 0; x < S; x++)
                {
                    int qx = (x / H) * H;
                    int x0 = qx + ((x - qx + H - 1) % H);
                    int x1 = qx + ((x - qx + 1) % H);

                    float dx = (height[y * S + x1] - height[y * S + x0]) * 3.2f;
                    float dy = (height[y1 * S + x] - height[y0 * S + x]) * 3.2f;
                    Vector3 n = new Vector3(-dx, -dy, 1.0f).normalized;
                    norm[y * S + x] = new Color(0.5f, n.x * 0.5f + 0.5f, 0f, (-n.y) * 0.5f + 0.5f);
                }
            }

            diffTex  = WritePngTexture(AssetRoot + "/Props/Buildings/Textures/CK3Custom_Buildings_Diffuse.png", S, diff, isSrgb: true);
            normTex  = WritePngTexture(AssetRoot + "/Props/Buildings/Textures/CK3Custom_Buildings_Normal.png", S, norm, isSrgb: false);
            propsTex = WritePngTexture(AssetRoot + "/Props/Buildings/Textures/CK3Custom_Buildings_Properties.png", S, props, isSrgb: false);
        }

        private static Texture2D WritePngTexture(string assetPath, int size, Color[] pixels, bool isSrgb)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false, !isSrgb);
            tex.SetPixels(pixels);
            tex.Apply(false, false);
            byte[] png = tex.EncodeToPNG();
            Object.DestroyImmediate(tex);

            string fullPath = Path.Combine(Application.dataPath, assetPath.Substring("Assets/".Length).Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
            File.WriteAllBytes(fullPath, png);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);

            TextureImporter ti = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (ti != null)
            {
                ti.textureType = TextureImporterType.Default;
                ti.sRGBTexture = isSrgb;
                ti.mipmapEnabled = true;
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.filterMode = FilterMode.Trilinear;
                ti.anisoLevel = 4;
                ti.alphaSource = TextureImporterAlphaSource.FromInput;
                ti.textureCompression = TextureImporterCompression.Compressed;
                ti.SaveAndReimport();
            }

            Texture2D imported = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
            if (imported == null)
                throw new InvalidOperationException("Failed to import generated custom building texture: " + assetPath);
            return imported;
        }

        private static float Hash2(int x, int y)
        {
            int n = x * 374761393 + y * 668265263;
            n = (n ^ (n >> 13)) * 1274126177;
            return ((n ^ (n >> 16)) & 0x7FFFFFFF) / (float)0x7FFFFFFF;
        }

        private static float ValueNoise(float x, float y)
        {
            int ix = Mathf.FloorToInt(x);
            int iy = Mathf.FloorToInt(y);
            float fx = x - ix; fx = fx * fx * (3f - 2f * fx);
            float fy = y - iy; fy = fy * fy * (3f - 2f * fy);
            float a = Hash2(ix, iy);
            float b = Hash2(ix + 1, iy);
            float c = Hash2(ix, iy + 1);
            float d = Hash2(ix + 1, iy + 1);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        // ---------------- Procedural Sculpted Building Geometry Builders ----------------
        // UV Quadrant rects (with safe inner padding to prevent mipmap bleed)
        private static readonly Rect UvStone   = new Rect(0.02f, 0.02f, 0.46f, 0.46f);
        private static readonly Rect UvPlaster = new Rect(0.52f, 0.02f, 0.46f, 0.46f);
        private static readonly Rect UvRoof    = new Rect(0.02f, 0.52f, 0.46f, 0.46f);
        private static readonly Rect UvWood    = new Rect(0.52f, 0.52f, 0.46f, 0.46f);

        private sealed class ProcMeshBuilder
        {
            private readonly List<Vector3> _v = new List<Vector3>();
            private readonly List<Vector2> _uv = new List<Vector2>();
            private readonly List<Color> _c = new List<Color>();
            private readonly List<int> _t = new List<int>();

            // Viewer-facing CW quad: v0=BL, v1=TL, v2=TR, v3=BR (cross(v1-v0, v2-v0) points outward!)
            public void AddQuad(Vector3 v0, Vector3 v1, Vector3 v2, Vector3 v3, Rect uvRect, Color col)
            {
                int b = _v.Count;
                _v.Add(v0); _v.Add(v1); _v.Add(v2); _v.Add(v3);
                _uv.Add(new Vector2(uvRect.xMin, uvRect.yMin));
                _uv.Add(new Vector2(uvRect.xMin, uvRect.yMax));
                _uv.Add(new Vector2(uvRect.xMax, uvRect.yMax));
                _uv.Add(new Vector2(uvRect.xMax, uvRect.yMin));
                _c.Add(col); _c.Add(col); _c.Add(col); _c.Add(col);
                _t.Add(b + 0); _t.Add(b + 1); _t.Add(b + 2);
                _t.Add(b + 0); _t.Add(b + 2); _t.Add(b + 3);
            }

            // Viewer-facing CW triangle: cross(v1-v0, v2-v0) points outward
            public void AddTri(Vector3 v0, Vector3 v1, Vector3 v2, Vector2 u0, Vector2 u1, Vector2 u2, Color col)
            {
                int b = _v.Count;
                _v.Add(v0); _v.Add(v1); _v.Add(v2);
                _uv.Add(u0); _uv.Add(u1); _uv.Add(u2);
                _c.Add(col); _c.Add(col); _c.Add(col);
                _t.Add(b + 0); _t.Add(b + 1); _t.Add(b + 2);
            }

            public void AddBox(Vector3 center, Vector3 size, Rect sideUv, Rect topUv, Color sideCol, Color topCol, bool includeBottom = false)
            {
                float hx = size.x * 0.5f, hy = size.y * 0.5f, hz = size.z * 0.5f;
                float x0 = center.x - hx, x1 = center.x + hx;
                float y0 = center.y - hy, y1 = center.y + hy;
                float z0 = center.z - hz, z1 = center.z + hz;

                // Front (-Z)
                AddQuad(new Vector3(x0, y0, z0), new Vector3(x0, y1, z0), new Vector3(x1, y1, z0), new Vector3(x1, y0, z0), sideUv, sideCol);
                // Back (+Z)
                AddQuad(new Vector3(x1, y0, z1), new Vector3(x1, y1, z1), new Vector3(x0, y1, z1), new Vector3(x0, y0, z1), sideUv, sideCol);
                // Left (-X)
                AddQuad(new Vector3(x0, y0, z1), new Vector3(x0, y1, z1), new Vector3(x0, y1, z0), new Vector3(x0, y0, z0), sideUv, sideCol * 0.94f);
                // Right (+X)
                AddQuad(new Vector3(x1, y0, z0), new Vector3(x1, y1, z0), new Vector3(x1, y1, z1), new Vector3(x1, y0, z1), sideUv, sideCol * 0.94f);
                // Top (+Y)
                AddQuad(new Vector3(x0, y1, z0), new Vector3(x0, y1, z1), new Vector3(x1, y1, z1), new Vector3(x1, y1, z0), topUv, topCol);
                if (includeBottom)
                    AddQuad(new Vector3(x0, y0, z1), new Vector3(x0, y0, z0), new Vector3(x1, y0, z0), new Vector3(x1, y0, z1), sideUv, sideCol * 0.7f);
            }

            // Pitched gable roof running along X (ridge along X) or along Z (ridgeAlongZ=true)
            public void AddGableRoof(Vector3 baseCenter, float widthX, float depthZ, float heightY, float eaveDrop, bool ridgeAlongZ, Color roofCol, Color gableWallCol)
            {
                float hx = widthX * 0.5f;
                float hz = depthZ * 0.5f;
                float yB = baseCenter.y - eaveDrop;
                float yW = baseCenter.y;
                float yT = baseCenter.y + heightY;
                float cx = baseCenter.x, cz = baseCenter.z;

                if (!ridgeAlongZ)
                {
                    // Ridge runs along X from (cx-hx, yT, cz) to (cx+hx, yT, cz)
                    Vector3 rL = new Vector3(cx - hx, yT, cz);
                    Vector3 rR = new Vector3(cx + hx, yT, cz);
                    // Front slope (-Z)
                    AddQuad(new Vector3(cx - hx, yB, cz - hz), rL, rR, new Vector3(cx + hx, yB, cz - hz), UvRoof, roofCol);
                    // Back slope (+Z)
                    AddQuad(new Vector3(cx + hx, yB, cz + hz), rR, rL, new Vector3(cx - hx, yB, cz + hz), UvRoof, roofCol);
                    // Left gable triangle (-X)
                    AddTri(new Vector3(cx - hx * 0.92f, yW, cz + hz * 0.90f), rL, new Vector3(cx - hx * 0.92f, yW, cz - hz * 0.90f),
                        new Vector2(UvPlaster.xMin, UvPlaster.yMin), new Vector2(UvPlaster.center.x, UvPlaster.yMax), new Vector2(UvPlaster.xMax, UvPlaster.yMin), gableWallCol);
                    // Right gable triangle (+X)
                    AddTri(new Vector3(cx + hx * 0.92f, yW, cz - hz * 0.90f), rR, new Vector3(cx + hx * 0.92f, yW, cz + hz * 0.90f),
                        new Vector2(UvPlaster.xMin, UvPlaster.yMin), new Vector2(UvPlaster.center.x, UvPlaster.yMax), new Vector2(UvPlaster.xMax, UvPlaster.yMin), gableWallCol);
                    // Ridge cap beam
                    AddBox(new Vector3(cx, yT + 0.015f, cz), new Vector3(widthX + 0.04f, 0.045f, 0.065f), UvWood, UvWood, roofCol * 0.72f, roofCol * 0.72f);
                }
                else
                {
                    // Ridge runs along Z from (cx, yT, cz-hz) to (cx, yT, cz+hz)
                    Vector3 rF = new Vector3(cx, yT, cz - hz);
                    Vector3 rB = new Vector3(cx, yT, cz + hz);
                    // Left slope (-X)
                    AddQuad(new Vector3(cx - hx, yB, cz + hz), rB, rF, new Vector3(cx - hx, yB, cz - hz), UvRoof, roofCol);
                    // Right slope (+X)
                    AddQuad(new Vector3(cx + hx, yB, cz - hz), rF, rB, new Vector3(cx + hx, yB, cz + hz), UvRoof, roofCol);
                    // Front gable triangle (-Z)
                    AddTri(new Vector3(cx - hx * 0.90f, yW, cz - hz * 0.92f), rF, new Vector3(cx + hx * 0.90f, yW, cz - hz * 0.92f),
                        new Vector2(UvPlaster.xMin, UvPlaster.yMin), new Vector2(UvPlaster.center.x, UvPlaster.yMax), new Vector2(UvPlaster.xMax, UvPlaster.yMin), gableWallCol);
                    // Back gable triangle (+Z)
                    AddTri(new Vector3(cx + hx * 0.90f, yW, cz + hz * 0.92f), rB, new Vector3(cx - hx * 0.90f, yW, cz + hz * 0.92f),
                        new Vector2(UvPlaster.xMin, UvPlaster.yMin), new Vector2(UvPlaster.center.x, UvPlaster.yMax), new Vector2(UvPlaster.xMax, UvPlaster.yMin), gableWallCol);
                    // Ridge cap beam
                    AddBox(new Vector3(cx, yT + 0.015f, cz), new Vector3(0.065f, 0.045f, depthZ + 0.04f), UvWood, UvWood, roofCol * 0.72f, roofCol * 0.72f);
                }
            }

            public void AddTaperedPolygon(Vector3 baseCenter, float bottomR, float topR, float heightY, int sides, Rect sideUv, Color col, bool capTop = false)
            {
                for (int i = 0; i < sides; i++)
                {
                    float a0 = (i / (float)sides) * Mathf.PI * 2f + Mathf.PI / sides;
                    float a1 = ((i + 1) / (float)sides) * Mathf.PI * 2f + Mathf.PI / sides;
                    // Unity left-handed outward normal = cross(v1-v0, v2-v0): put a0 on left (b0,t0) and a1 on right (b1,t1)!
                    Vector3 b0 = baseCenter + new Vector3(Mathf.Cos(a0) * bottomR, 0f, Mathf.Sin(a0) * bottomR);
                    Vector3 t0 = baseCenter + new Vector3(Mathf.Cos(a0) * topR, heightY, Mathf.Sin(a0) * topR);
                    Vector3 t1 = baseCenter + new Vector3(Mathf.Cos(a1) * topR, heightY, Mathf.Sin(a1) * topR);
                    Vector3 b1 = baseCenter + new Vector3(Mathf.Cos(a1) * bottomR, 0f, Mathf.Sin(a1) * bottomR);

                    if (topR > 0.002f)
                        AddQuad(b0, t0, t1, b1, sideUv, col);
                    else
                        AddTri(b0, t0, b1, new Vector2(sideUv.xMin, sideUv.yMin), new Vector2(sideUv.center.x, sideUv.yMax), new Vector2(sideUv.xMax, sideUv.yMin), col);

                    if (capTop && topR > 0.002f)
                    {
                        Vector3 tc = baseCenter + new Vector3(0f, heightY, 0f);
                        AddTri(tc, t1, t0, sideUv.center, new Vector2(sideUv.xMin, sideUv.yMax), new Vector2(sideUv.xMax, sideUv.yMax), col);
                    }
                }
            }

            public Mesh Build()
            {
                Mesh m = new Mesh();
                m.SetVertices(_v);
                m.SetUVs(0, _uv);
                m.SetUVs(1, _uv);
                m.SetColors(_c);
                m.subMeshCount = 1;
                m.SetTriangles(_t, 0, false);
                m.RecalculateNormals();
                m.RecalculateTangents();
                m.RecalculateBounds();
                return m;
            }
        }

        // 1. CK3Custom_House_Small (pitched timbered stone cottage, footprint ~1.0, Y: -0.22..+0.74)
        private static Mesh CreateSmallHouseMesh()
        {
            ProcMeshBuilder b = new ProcMeshBuilder();
            Color stoneCol = new Color(0.88f, 0.86f, 0.82f, 0.0f);
            Color wallCol  = new Color(1.00f, 0.98f, 0.94f, 0.0f);
            Color roofCol  = new Color(0.96f, 0.72f, 0.56f, 0.46f); // Bright warm terracotta/ochre + gentle Kingdom tint
            Color woodCol  = new Color(0.90f, 0.82f, 0.74f, 0.0f);

            // Buried stone foundation plinth (-0.22..+0.08)
            b.AddBox(new Vector3(0f, -0.07f, 0f), new Vector3(0.84f, 0.30f, 0.70f), UvStone, UvStone, stoneCol, stoneCol);
            // Main half-timbered plaster house body (+0.08..+0.42)
            b.AddBox(new Vector3(0f, 0.25f, 0f), new Vector3(0.78f, 0.34f, 0.64f), UvPlaster, UvWood, wallCol, woodCol);
            // Small front wooden porch awning
            b.AddBox(new Vector3(0f, 0.16f, -0.36f), new Vector3(0.28f, 0.16f, 0.10f), UvWood, UvRoof, woodCol, roofCol);
            // Overhanging pitched tiled gable roof (width 0.98 x depth 0.86 -> footprint ~1.0)
            b.AddGableRoof(new Vector3(0f, 0.42f, 0f), 0.98f, 0.86f, 0.30f, 0.05f, ridgeAlongZ: false, roofCol, wallCol);
            // Stone chimney rising through rear slope
            b.AddBox(new Vector3(0.22f, 0.56f, 0.14f), new Vector3(0.14f, 0.34f, 0.14f), UvStone, UvStone, stoneCol * 0.9f, stoneCol * 0.7f);
            return b.Build();
        }

        // 2. CK3Custom_House_Medium (two-story L-shaped courtyard manor, footprint ~1.0, Y: -0.22..+0.88)
        private static Mesh CreateMediumHouseMesh()
        {
            ProcMeshBuilder b = new ProcMeshBuilder();
            Color stoneCol = new Color(0.88f, 0.86f, 0.82f, 0.0f);
            Color wallCol  = new Color(1.00f, 0.98f, 0.94f, 0.0f);
            Color roofCol  = new Color(0.96f, 0.72f, 0.56f, 0.46f);
            Color woodCol  = new Color(0.88f, 0.80f, 0.71f, 0.0f);

            // Courtyard stone foundation terrace (-0.22..+0.06)
            b.AddBox(new Vector3(0f, -0.08f, 0f), new Vector3(0.96f, 0.28f, 0.96f), UvStone, UvStone, stoneCol, stoneCol * 0.92f);
            // Main two-story hall (back wing, +Z) with jetted upper story
            b.AddBox(new Vector3(0f, 0.21f, 0.16f), new Vector3(0.82f, 0.30f, 0.46f), UvStone, UvWood, stoneCol * 1.05f, woodCol);
            b.AddBox(new Vector3(0f, 0.48f, 0.16f), new Vector3(0.88f, 0.26f, 0.52f), UvPlaster, UvWood, wallCol, woodCol);
            b.AddGableRoof(new Vector3(0f, 0.61f, 0.16f), 1.00f, 0.64f, 0.26f, 0.045f, ridgeAlongZ: false, roofCol, wallCol);
            // Side perpendicular wing (-X, -Z)
            b.AddBox(new Vector3(-0.24f, 0.24f, -0.20f), new Vector3(0.38f, 0.36f, 0.42f), UvPlaster, UvWood, wallCol, woodCol);
            b.AddGableRoof(new Vector3(-0.24f, 0.42f, -0.20f), 0.48f, 0.52f, 0.22f, 0.04f, ridgeAlongZ: true, roofCol, wallCol);
            // Low courtyard enclosure wall & front tiled gate (+X, -Z)
            b.AddBox(new Vector3(0.36f, 0.16f, -0.20f), new Vector3(0.10f, 0.20f, 0.44f), UvStone, UvStone, stoneCol, stoneCol);
            b.AddBox(new Vector3(0.14f, 0.16f, -0.40f), new Vector3(0.50f, 0.20f, 0.10f), UvStone, UvStone, stoneCol, stoneCol);
            b.AddBox(new Vector3(0.16f, 0.28f, -0.40f), new Vector3(0.24f, 0.08f, 0.18f), UvRoof, UvRoof, roofCol, roofCol);
            // Chimney
            b.AddBox(new Vector3(0.24f, 0.72f, 0.24f), new Vector3(0.12f, 0.30f, 0.12f), UvStone, UvStone, stoneCol * 0.88f, stoneCol * 0.7f);
            return b.Build();
        }

        // 3. CK3Custom_Watchtower (fortified stone keep/watchtower + overhanging timber gallery + banner, Y: -0.30..+1.55)
        private static Mesh CreateWatchtowerMesh()
        {
            ProcMeshBuilder b = new ProcMeshBuilder();
            Color stoneCol  = new Color(0.88f, 0.86f, 0.82f, 0.0f);
            Color woodCol   = new Color(0.90f, 0.80f, 0.68f, 0.0f);
            Color roofCol   = new Color(0.94f, 0.70f, 0.54f, 0.48f);
            Color bannerCol = new Color(0.98f, 0.95f, 0.90f, 0.92f); // Crisp kingdom pennant flag!

            // Battered stone fortress base & foundation (-0.30..+0.26)
            b.AddTaperedPolygon(new Vector3(0f, -0.30f, 0f), 0.64f, 0.48f, 0.56f, 4, UvStone, stoneCol);
            // Tall square ashlar stone tower shaft (+0.24..+0.92)
            b.AddBox(new Vector3(0f, 0.58f, 0f), new Vector3(0.62f, 0.68f, 0.62f), UvStone, UvStone, stoneCol, stoneCol);
            // 4 vertical stone corner buttresses
            for (int cx = -1; cx <= 1; cx += 2)
                for (int cz = -1; cz <= 1; cz += 2)
                    b.AddBox(new Vector3(cx * 0.32f, 0.44f, cz * 0.32f), new Vector3(0.14f, 0.88f, 0.14f), UvStone, UvStone, stoneCol * 0.92f, stoneCol);
            // Overhanging timber machicolation hoardings & battlements (+0.92..+1.12)
            b.AddBox(new Vector3(0f, 1.02f, 0f), new Vector3(0.78f, 0.20f, 0.78f), UvPlaster, UvWood, woodCol, woodCol);
            // Steep pyramidal shingled watch-pavilion roof (+1.12..+1.46)
            b.AddTaperedPolygon(new Vector3(0f, 1.10f, 0f), 0.64f, 0.0f, 0.38f, 4, UvRoof, roofCol);
            // Timber flagpole + flying kingdom pennant (+1.46..+1.72)
            b.AddBox(new Vector3(0f, 1.58f, 0f), new Vector3(0.035f, 0.30f, 0.035f), UvWood, UvWood, woodCol * 0.7f, woodCol * 0.7f);
            b.AddBox(new Vector3(0.14f, 1.66f, 0f), new Vector3(0.24f, 0.11f, 0.025f), UvRoof, UvRoof, bannerCol, bannerCol);
            return b.Build();
        }

        // 4. CK3Custom_Dock (timber pier on deep water pilings + harbour boathouse + skiff, Y: -0.32..+0.48)
        private static Mesh CreateDockMesh()
        {
            ProcMeshBuilder b = new ProcMeshBuilder();
            Color woodCol   = new Color(0.92f, 0.84f, 0.74f, 0.0f);
            Color darkWood  = new Color(0.74f, 0.64f, 0.54f, 0.0f);
            Color wallCol   = new Color(0.98f, 0.95f, 0.88f, 0.0f);
            Color roofCol   = new Color(0.94f, 0.70f, 0.54f, 0.46f);

            // 6 deep wooden pilings extending into water (-0.32..+0.14)
            float[] px = { -0.40f, 0.0f, 0.40f };
            float[] pz = { -0.24f, 0.24f };
            foreach (float x in px)
                foreach (float z in pz)
                    b.AddBox(new Vector3(x, -0.08f, z), new Vector3(0.08f, 0.48f, 0.08f), UvWood, UvWood, darkWood, darkWood);

            // Main planked wooden jetty deck (+0.06..+0.12, spans 1.0 x 0.56)
            b.AddBox(new Vector3(0f, 0.09f, 0f), new Vector3(1.00f, 0.06f, 0.56f), UvWood, UvWood, woodCol, woodCol);
            // Side mooring bollards
            b.AddBox(new Vector3(0.42f, 0.16f, -0.22f), new Vector3(0.07f, 0.10f, 0.07f), UvWood, UvWood, darkWood, darkWood);
            b.AddBox(new Vector3(0.42f, 0.16f,  0.22f), new Vector3(0.07f, 0.10f, 0.07f), UvWood, UvWood, darkWood, darkWood);
            // Landward harbour boathouse shed (-X end)
            b.AddBox(new Vector3(-0.24f, 0.24f, 0f), new Vector3(0.42f, 0.24f, 0.44f), UvPlaster, UvWood, wallCol, woodCol);
            b.AddGableRoof(new Vector3(-0.24f, 0.36f, 0f), 0.50f, 0.54f, 0.16f, 0.03f, ridgeAlongZ: false, roofCol, wallCol);
            // Timber cargo crates on pier
            b.AddBox(new Vector3(0.16f, 0.17f, 0.12f), new Vector3(0.12f, 0.10f, 0.12f), UvWood, UvWood, woodCol * 0.92f, woodCol);
            b.AddBox(new Vector3(0.28f, 0.16f, 0.14f), new Vector3(0.09f, 0.08f, 0.09f), UvWood, UvWood, woodCol * 0.85f, woodCol);
            // Moored wooden skiff hull beside jetty
            b.AddBox(new Vector3(0.18f, 0.02f, -0.40f), new Vector3(0.44f, 0.10f, 0.18f), UvWood, UvWood, darkWood, woodCol);
            return b.Build();
        }

        // 5. CK3Custom_Utility (stone & timber medieval windmill + granary shed, Y: -0.22..+1.12)
        private static Mesh CreateUtilityMillMesh()
        {
            ProcMeshBuilder b = new ProcMeshBuilder();
            Color stoneCol = new Color(0.88f, 0.86f, 0.82f, 0.0f);
            Color wallCol  = new Color(0.98f, 0.95f, 0.90f, 0.0f);
            Color roofCol  = new Color(0.95f, 0.72f, 0.56f, 0.46f);
            Color woodCol  = new Color(0.86f, 0.76f, 0.64f, 0.0f);
            Color sailCol  = new Color(0.98f, 0.95f, 0.89f, 0.18f);

            // Octagonal stone mill base & foundation (-0.22..+0.68)
            b.AddTaperedPolygon(new Vector3(-0.08f, -0.22f, 0f), 0.38f, 0.25f, 0.90f, 8, UvStone, stoneCol);
            // Conical shingled mill cap (+0.68..+0.96)
            b.AddTaperedPolygon(new Vector3(-0.08f, 0.67f, 0f), 0.30f, 0.0f, 0.29f, 8, UvRoof, roofCol);
            // Attached timber grain storage shed (+X side)
            b.AddBox(new Vector3(0.26f, 0.09f, 0.04f), new Vector3(0.36f, 0.42f, 0.42f), UvPlaster, UvWood, wallCol, woodCol);
            b.AddGableRoof(new Vector3(0.26f, 0.30f, 0.04f), 0.44f, 0.50f, 0.16f, 0.03f, ridgeAlongZ: false, roofCol, wallCol);
            // Protruding windshaft & 4 angled wooden windmill sails facing -Z
            Vector3 hub = new Vector3(-0.08f, 0.68f, -0.32f);
            b.AddBox(new Vector3(-0.08f, 0.68f, -0.24f), new Vector3(0.08f, 0.08f, 0.20f), UvWood, UvWood, woodCol * 0.7f, woodCol * 0.7f);
            // 2 crossed wooden spars + 4 cream sail panels
            b.AddBox(hub, new Vector3(0.045f, 0.84f, 0.035f), UvWood, UvWood, woodCol * 0.75f, woodCol * 0.75f);
            b.AddBox(hub, new Vector3(0.84f, 0.045f, 0.035f), UvWood, UvWood, woodCol * 0.75f, woodCol * 0.75f);
            b.AddBox(hub + new Vector3( 0.07f,  0.24f, -0.01f), new Vector3(0.11f, 0.32f, 0.02f), UvPlaster, UvPlaster, sailCol, sailCol);
            b.AddBox(hub + new Vector3(-0.07f, -0.24f, -0.01f), new Vector3(0.11f, 0.32f, 0.02f), UvPlaster, UvPlaster, sailCol, sailCol);
            b.AddBox(hub + new Vector3( 0.24f, -0.07f, -0.01f), new Vector3(0.32f, 0.11f, 0.02f), UvPlaster, UvPlaster, sailCol, sailCol);
            b.AddBox(hub + new Vector3(-0.24f,  0.07f, -0.01f), new Vector3(0.32f, 0.11f, 0.02f), UvPlaster, UvPlaster, sailCol, sailCol);
            return b.Build();
        }

        // 6. CK3Custom_Bonfire.prefab (BonfireBase: 8 river stones + 5 crossed firewood logs + glowing ember bed; BonfireFlame: 3 crossed GPU-instanced fire cards)
        private static BuildingAssetMetric BuildBonfirePrefab(
            Shader buildingShader,
            Shader flameShader,
            Texture2D customDiff,
            Texture2D customNorm,
            Texture2D customProps,
            Cubemap envCubemap)
        {
            Mesh baseMesh = CreateBonfireBaseMesh();
            baseMesh.name = "CK3Custom_BonfireBase";
            string baseMeshPath = AssetRoot + "/Props/Buildings/CK3Custom_BonfireBase.asset";
            baseMesh = CK3TabletopBundleBuilder.SaveOrReplaceAsset(baseMesh, baseMeshPath);

            string baseMatPath = AssetRoot + "/Props/Buildings/CK3Custom_BonfireBase.mat";
            Material baseMat = AssetDatabase.LoadAssetAtPath<Material>(baseMatPath);
            if (baseMat == null) { baseMat = new Material(buildingShader); AssetDatabase.CreateAsset(baseMat, baseMatPath); }
            else baseMat.shader = buildingShader;
            ConfigureBuildingMaterial(baseMat, "CK3Custom_BonfireBase", customDiff, customNorm, customProps, null, envCubemap,
                useUniqueAo: false, useVertexColor: true, userTintStrength: 0.0f, baseTintStrength: 0.0f);

            Mesh flameMesh = CreateBonfireFlameMesh();
            flameMesh.name = "CK3Custom_BonfireFlame";
            string flameMeshPath = AssetRoot + "/Props/Buildings/CK3Custom_BonfireFlame.asset";
            flameMesh = CK3TabletopBundleBuilder.SaveOrReplaceAsset(flameMesh, flameMeshPath);

            string flameMatPath = AssetRoot + "/Props/Buildings/CK3Custom_BonfireFlame.mat";
            Material flameMat = AssetDatabase.LoadAssetAtPath<Material>(flameMatPath);
            if (flameMat == null) { flameMat = new Material(flameShader); AssetDatabase.CreateAsset(flameMat, flameMatPath); }
            else flameMat.shader = flameShader;
            flameMat.name = "CK3Custom_BonfireFlame";
            flameMat.enableInstancing = true;
            flameMat.SetColor("_CoreColor", new Color(1.0f, 0.96f, 0.74f, 1.0f));
            flameMat.SetColor("_OuterColor", new Color(1.0f, 0.36f, 0.05f, 1.0f));
            flameMat.SetFloat("_Intensity", 2.15f);
            flameMat.SetFloat("_FlickerSpeed", 7.2f);
            flameMat.SetFloat("_FlickerAmount", 0.20f);
            flameMat.SetFloat("_SwayAmount", 0.085f);
            flameMat.SetFloat("_PhaseOffset", 0.0f);
            flameMat.SetFloat("_HaloSoftness", 2.1f);
            flameMat.SetFloat("_GlobalOpacity", 1.0f);
            flameMat.SetFloat("_FadeAlpha", 1.0f);
            flameMat.renderQueue = (int)RenderQueue.Transparent - 4; // 2996: above water 2990, below paper map 3010
            EditorUtility.SetDirty(flameMat);

            string prefabPath = AssetRoot + "/Props/Buildings/CK3Custom_Bonfire.prefab";
            GameObject root = new GameObject("CK3Custom_Bonfire");
            try
            {
                GameObject baseGo = new GameObject("BonfireBase");
                baseGo.transform.SetParent(root.transform, false);
                baseGo.AddComponent<MeshFilter>().sharedMesh = baseMesh;
                baseGo.AddComponent<MeshRenderer>().sharedMaterial = baseMat;

                GameObject flameGo = new GameObject("BonfireFlame");
                flameGo.transform.SetParent(root.transform, false);
                flameGo.AddComponent<MeshFilter>().sharedMesh = flameMesh;
                MeshRenderer fMr = flameGo.AddComponent<MeshRenderer>();
                fMr.sharedMaterial = flameMat;
                fMr.shadowCastingMode = ShadowCastingMode.Off;
                fMr.receiveShadows = false;

                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                Debug.Log("[CK3Builder] Saved 3D Flickering Bonfire Prefab: " + prefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }

            return new BuildingAssetMetric
            {
                Id = "CK3Custom_Bonfire",
                Style = "custom",
                MeshAssetPath = "",
                MaterialAssetPath = "",
                PrefabAssetPath = prefabPath,
                VertexCount = baseMesh.vertexCount + flameMesh.vertexCount,
                TriangleCount = (int)(baseMesh.GetIndexCount(0) / 3 + flameMesh.GetIndexCount(0) / 3),
                NormalizedBoundsMin = new Vector3(-0.52f, -0.18f, -0.52f),
                NormalizedBoundsMax = new Vector3(0.52f, 1.08f, 0.52f),
                NormalizedHeight = 1.08f,
                NormalizedFootprint = 1.04f
            };
        }

        private static Mesh CreateBonfireBaseMesh()
        {
            ProcMeshBuilder b = new ProcMeshBuilder();
            Color stoneCol = new Color(0.84f, 0.80f, 0.75f, 0.0f);
            Color emberCol = new Color(1.00f, 0.42f, 0.14f, 0.0f);
            Color logCol   = new Color(0.68f, 0.50f, 0.36f, 0.0f);

            // Buried stone foundation bed (-0.18..+0.04) so firepit never floats on sloped hills
            b.AddTaperedPolygon(new Vector3(0f, -0.18f, 0f), 0.52f, 0.48f, 0.22f, 8, UvStone, stoneCol * 0.85f, capTop: true);
            // Glowing red-orange ember coal mound in center (+0.02..+0.16)
            b.AddTaperedPolygon(new Vector3(0f, 0.02f, 0f), 0.32f, 0.16f, 0.14f, 8, UvRoof, emberCol, capTop: true);

            // 8 river cobble stones forming a crisp fire ring around radius 0.40
            for (int s = 0; s < 8; s++)
            {
                float ang = (s / 8.0f) * Mathf.PI * 2f;
                float r = 0.40f + (s % 2) * 0.025f;
                float h = 0.17f + (s % 3) * 0.03f;
                Vector3 c = new Vector3(Mathf.Cos(ang) * r, h * 0.5f - 0.02f, Mathf.Sin(ang) * r);
                b.AddBox(c, new Vector3(0.18f, h, 0.16f), UvStone, UvStone, stoneCol * (0.92f + (s % 2) * 0.10f), stoneCol);
            }

            // 5 crossed tepee firewood logs leaning inward over the glowing embers
            for (int l = 0; l < 5; l++)
            {
                float ang = (l / 5.0f) * Mathf.PI * 2f + 0.3f;
                Vector3 dir = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                Vector3 side = new Vector3(-Mathf.Sin(ang), 0f, Mathf.Cos(ang));
                Vector3 pBot = dir * 0.30f + new Vector3(0f, 0.05f, 0f);
                Vector3 pTop = -dir * 0.04f + new Vector3(0f, 0.36f, 0f);
                Vector3 upPerp = Vector3.Cross((pTop - pBot).normalized, side).normalized;
                float hw = 0.045f;
                // 4 sides of angled firewood log
                Vector3 bL = pBot - side * hw, bR = pBot + side * hw;
                Vector3 tL = pTop - side * hw, tR = pTop + side * hw;
                b.AddQuad(bL + upPerp * hw, tL + upPerp * hw, tR + upPerp * hw, bR + upPerp * hw, UvWood, logCol);
                b.AddQuad(bR - upPerp * hw, tR - upPerp * hw, tL - upPerp * hw, bL - upPerp * hw, UvWood, logCol * 0.78f);
                b.AddQuad(bR + upPerp * hw, tR + upPerp * hw, tR - upPerp * hw, bR - upPerp * hw, UvWood, logCol * 0.88f);
                b.AddQuad(bL - upPerp * hw, tL - upPerp * hw, tL + upPerp * hw, bL + upPerp * hw, UvWood, logCol * 0.88f);
            }

            return b.Build();
        }

        private static Mesh CreateBonfireFlameMesh()
        {
            List<Vector3> verts = new List<Vector3>();
            List<Vector2> uvs = new List<Vector2>();
            List<int> tris = new List<int>();
            float hw = 0.34f;
            float baseY = 0.08f;
            float topY = 1.08f;

            // 3 vertical flame cards at 0, 60, 120 deg so bonfire flame looks lush & volumetric from every angle
            for (int q = 0; q < 3; q++)
            {
                float ang = q * 60.0f * Mathf.Deg2Rad;
                Vector3 right = new Vector3(Mathf.Cos(ang) * hw, 0f, Mathf.Sin(ang) * hw);
                int b = verts.Count;
                verts.Add(-right + new Vector3(0f, baseY, 0f));
                verts.Add(-right + new Vector3(0f, topY, 0f));
                verts.Add( right + new Vector3(0f, topY, 0f));
                verts.Add( right + new Vector3(0f, baseY, 0f));
                uvs.Add(new Vector2(0f, 0f));
                uvs.Add(new Vector2(0f, 1f));
                uvs.Add(new Vector2(1f, 1f));
                uvs.Add(new Vector2(1f, 0f));
                tris.Add(b + 0); tris.Add(b + 1); tris.Add(b + 2);
                tris.Add(b + 0); tris.Add(b + 2); tris.Add(b + 3);
            }

            Mesh m = new Mesh { name = "CK3Custom_BonfireFlame" };
            m.SetVertices(verts);
            m.SetUVs(0, uvs);
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        // ---------------- PDX First-Part Decoder (with both u0 and u1!) ----------------

        private sealed class PdxBldgPart
        {
            public Vector3[] Positions;
            public Vector3[] Normals;
            public Vector4[] Tangents;
            public Vector2[] Uv0;
            public Vector2[] Uv1;
            public int[] Indices;
        }

        private static PdxBldgPart ReadFirstPdxHoldingPart(string path)
        {
            List<PdxBldgPart> all = ReadAllPdxHoldingParts(path);
            if (all.Count == 0)
                throw new InvalidDataException("Failed to decode first LOD_0 geometry part from holding mesh: " + path);
            return all[0];
        }

        private static List<PdxBldgPart> ReadAllPdxHoldingParts(string path)
        {
            if (!File.Exists(path))
                throw new FileNotFoundException("CK3 holding mesh missing: " + path);
            byte[] bytes = File.ReadAllBytes(path);
            List<PdxBldgPart> parts = new List<PdxBldgPart>();
            PdxBldgPart part = null;
            int off = 0;

            while (off < bytes.Length - 8)
            {
                if (bytes[off] != (byte)'!') { off++; continue; }
                int kl = bytes[off + 1];
                if (kl <= 0 || kl > 32 || off + 7 + kl > bytes.Length) { off++; continue; }
                string key = Encoding.ASCII.GetString(bytes, off + 2, kl);
                char type = (char)bytes[off + 2 + kl];
                int cnt = BitConverter.ToInt32(bytes, off + 3 + kl);
                int d = off + 7 + kl;
                if (cnt < 0) { off++; continue; }

                if (type == 'f' && d + cnt * 4 <= bytes.Length)
                {
                    if (key == "p")
                    {
                        if (part != null && part.Positions != null && part.Indices != null && part.Indices.Length > 0)
                            parts.Add(part);
                        float[] vals = new float[cnt];
                        Buffer.BlockCopy(bytes, d, vals, 0, cnt * 4);
                        part = new PdxBldgPart { Positions = ToV3(vals) };
                    }
                    else if (part != null && (key == "n" || key == "ta" || key == "u0" || key == "u1"))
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

        public static void AuditAllBuildingAssets()
        {
            string[] ids =
            {
                "CK3Bldg_TGP_Castle", "CK3Bldg_TGP_City", "CK3Bldg_TGP_Temple", "CK3Bldg_TGP_Pagoda",
                "CK3Bldg_West_Castle", "CK3Bldg_West_City", "CK3Bldg_West_Temple", "CK3Bldg_Tribal",
                "CK3Custom_House_Small", "CK3Custom_House_Medium", "CK3Custom_Watchtower", "CK3Custom_Dock", "CK3Custom_Utility"
            };
            // Render a 4x2 contact sheet of the 8 CK3 holdings + 1 custom house under EXACT WorldBox -Z up camera & shader!
            RenderBuildingContactSheet(ids, @"C:\Users\24908\.gemini\antigravity\brain\28b8f143-01f0-467b-aaec-41652fdd4770\scratch\bldg_contact_sheet.png");
            Debug.Log("[CK3BldgAudit] === Auditing all 13 building meshes + materials ===");
            foreach (string id in ids)
            {
                Mesh m = AssetDatabase.LoadAssetAtPath<Mesh>(AssetRoot + "/Props/Buildings/" + id + ".asset");
                Material mat = AssetDatabase.LoadAssetAtPath<Material>(AssetRoot + "/Props/Buildings/" + id + ".mat");
                if (m == null || mat == null) { Debug.Log("[CK3BldgAudit] MISSING " + id); continue; }

                Vector3[] v = m.vertices;
                Vector3[] n = m.normals;
                Vector2[] u0 = m.uv;
                Vector2[] u2 = m.uv2;
                int[] tri = m.triangles;

                int negWinding = 0, totalTris = tri.Length / 3, upTris = 0;
                for (int t = 0; t < tri.Length; t += 3)
                {
                    Vector3 fn = Vector3.Cross(v[tri[t + 1]] - v[tri[t]], v[tri[t + 2]] - v[tri[t]]);
                    Vector3 vn = n[tri[t]] + n[tri[t + 1]] + n[tri[t + 2]];
                    if (Vector3.Dot(fn, vn) < 0f) negWinding++;
                    if (fn.normalized.y > 0.35f) upTris++;
                }

                Texture2D diff = mat.GetTexture("_BaseMap") as Texture2D;
                Texture2D props = mat.GetTexture("_PropertiesMap") as Texture2D;
                Texture2D uniq = mat.GetTexture("_UniqueMap") as Texture2D;

                Color32[] diffPx = ReadTexPixels(diff, true);
                Color32[] propsPx = ReadTexPixels(props, false);
                Color32[] uniqPx = uniq != null ? ReadTexPixels(uniq, false) : null;

                double dR = 0, dG = 0, dB = 0, rR = 0, rG = 0, rB = 0, pMetal = 0, pRough = 0, uAo = 0;
                int roofCnt = 0;
                float u0Min = 999, u0Max = -999, v0Min = 999, v0Max = -999;
                for (int i = 0; i < v.Length; i++)
                {
                    Vector2 uv = u0[i];
                    if (uv.x < u0Min) u0Min = uv.x; if (uv.x > u0Max) u0Max = uv.x;
                    if (uv.y < v0Min) v0Min = uv.y; if (uv.y > v0Max) v0Max = uv.y;
                    Color32 dc = SamplePx(diffPx, diff.width, diff.height, uv);
                    Color32 pc = SamplePx(propsPx, props.width, props.height, uv);
                    dR += dc.r / 255.0; dG += dc.g / 255.0; dB += dc.b / 255.0;
                    pMetal += pc.b / 255.0; pRough += pc.a / 255.0;
                    if (n[i].y > 0.4f) { roofCnt++; rR += dc.r / 255.0; rG += dc.g / 255.0; rB += dc.b / 255.0; }
                    if (uniqPx != null && u2 != null && u2.Length == v.Length)
                    {
                        Color32 uc = SamplePx(uniqPx, uniq.width, uniq.height, u2[i]);
                        uAo += uc.b / 255.0;
                    }
                }
                int vc = Math.Max(1, v.Length);
                int rc = Math.Max(1, roofCnt);
                Debug.Log(string.Format(
                    "[CK3BldgAudit] {0,-22} verts={1,4} tris={2,4} negWind={3,4} upTris={4,4} boundsY=[{5:F2}..{6:F2}] uv0=[{7:F2}..{8:F2},{9:F2}..{10:F2}] diffAvg=({11:F2},{12:F2},{13:F2}) roofAvg=({14:F2},{15:F2},{16:F2}) metal={17:F2} rough={18:F2} useAO={19} aoB={20:F2} baseCol={21}",
                    id, v.Length, totalTris, negWinding, upTris, m.bounds.min.y, m.bounds.max.y,
                    u0Min, u0Max, v0Min, v0Max,
                    dR / vc, dG / vc, dB / vc, rR / rc, rG / rc, rB / rc,
                    pMetal / vc, pRough / vc, mat.GetFloat("_UseUniqueAO"), uniqPx != null ? (uAo / vc) : 1.0, mat.GetColor("_BaseColor")));
            }

            // Also inspect all parts inside the 8 CK3 holding .mesh files!
            string tgpDir = Path.Combine(Ck3HoldingsRoot, "tgp");
            string tribalDir = Path.Combine(Ck3HoldingsRoot, "tribal");
            string[] meshPaths =
            {
                Path.Combine(tgpDir, "tgp_building_chinese_castle_01.mesh"),
                Path.Combine(tgpDir, "tgp_building_chinese_city_01.mesh"),
                Path.Combine(tgpDir, "tgp_building_chinese_temple_01.mesh"),
                Path.Combine(tgpDir, "tgp_building_chinese_pagoda_01.mesh"),
                Path.Combine(Ck3HoldingsRoot, "building_western_castle_01.mesh"),
                Path.Combine(Ck3HoldingsRoot, "western_city_01_a.mesh"),
                Path.Combine(Ck3HoldingsRoot, "western_temple_christian_01.mesh"),
                Path.Combine(tribalDir, "building_western_tribal_01_a.mesh")
            };
            Debug.Log("[CK3BldgAudit] === Auditing all PDX parts in 8 CK3 holding .mesh files ===");
            foreach (string mp in meshPaths)
            {
                List<PdxBldgPart> parts = ReadAllPdxHoldingParts(mp);
                StringBuilder sb = new StringBuilder();
                sb.Append("[CK3BldgAudit] Mesh ").Append(Path.GetFileName(mp)).Append(" parts=").Append(parts.Count).Append(": ");
                for (int i = 0; i < parts.Count; i++)
                {
                    PdxBldgPart pt = parts[i];
                    Bounds b = new Bounds(pt.Positions[0], Vector3.zero);
                    for (int k = 1; k < pt.Positions.Length; k++) b.Encapsulate(pt.Positions[k]);
                    sb.AppendFormat("[{0}:v={1},t={2},hY={3:F2},u0={4},u1={5}] ", i, pt.Positions.Length, pt.Indices.Length / 3, b.size.y, pt.Uv0 != null, pt.Uv1 != null);
                }
                Debug.Log(sb.ToString());
            }

            // Also audit 4 Cliffs!
            string[] cliffIds = { "CK3Cliff_Big_01", "CK3Cliff_Big_02", "CK3Cliff_Rock_01", "CK3Cliff_Rock_02" };
            Debug.Log("[CK3BldgAudit] === Auditing 4 cliffs ===");
            foreach (string cid in cliffIds)
            {
                Mesh m = AssetDatabase.LoadAssetAtPath<Mesh>(AssetRoot + "/Props/Cliffs/" + cid + ".asset");
                Material mat = AssetDatabase.LoadAssetAtPath<Material>(AssetRoot + "/Props/Cliffs/" + cid + ".mat");
                if (m == null || mat == null) continue;
                Texture2D diff = mat.GetTexture("_BaseMap") as Texture2D;
                Color32[] diffPx = ReadTexPixels(diff, true);
                Vector2[] u0 = m.uv;
                double dR = 0, dG = 0, dB = 0;
                for (int i = 0; i < u0.Length; i++) { Color32 c = SamplePx(diffPx, diff.width, diff.height, u0[i]); dR += c.r / 255.0; dG += c.g / 255.0; dB += c.b / 255.0; }
                int vc = Math.Max(1, u0.Length);
                Debug.Log(string.Format("[CK3BldgAudit] {0,-18} verts={1} tris={2} diffAvg=({3:F2},{4:F2},{5:F2}) baseCol={6}",
                    cid, m.vertexCount, m.triangles.Length / 3, dR / vc, dG / vc, dB / vc, mat.GetColor("_BaseColor")));
            }
        }

        private static Color32[] ReadTexPixels(Texture2D tex, bool isSrgb)
        {
            RenderTexture rt = RenderTexture.GetTemporary(tex.width, tex.height, 0, RenderTextureFormat.ARGB32, isSrgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
            RenderTexture prev = RenderTexture.active;
            Texture2D tmp = new Texture2D(tex.width, tex.height, TextureFormat.RGBA32, false, !isSrgb);
            try
            {
                Graphics.Blit(tex, rt);
                RenderTexture.active = rt;
                tmp.ReadPixels(new Rect(0, 0, tex.width, tex.height), 0, 0);
                tmp.Apply(false, false);
                return tmp.GetPixels32();
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                Object.DestroyImmediate(tmp);
            }
        }

        private static Color32 SamplePx(Color32[] px, int w, int h, Vector2 uv)
        {
            float u = uv.x - Mathf.Floor(uv.x);
            float v = uv.y - Mathf.Floor(uv.y);
            int x = Mathf.Clamp(Mathf.FloorToInt(u * w), 0, w - 1);
            int y = Mathf.Clamp(Mathf.FloorToInt(v * h), 0, h - 1);
            return px[y * w + x];
        }

        private static void RenderBuildingContactSheet(string[] ids, string outPngPath)
        {
            // Render 12 buildings (first 12 of ids) in a 4x3 grid using exact WorldBox orientation: Quaternion.Euler(-90, 0, 0) & camera looking from -Z toward +Z!
            int cols = 4, rows = 3, cell = 256;
            int W = cols * cell, H = rows * cell;
            RenderTexture rt = RenderTexture.GetTemporary(W, H, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            GameObject camGo = new GameObject("__AuditCam");
            Camera cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.36f, 0.44f, 0.18f, 1.0f); // WorldBox grass backdrop
            cam.orthographic = true;
            cam.orthographicSize = 2.6f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 50f;
            cam.targetTexture = rt;
            // Exact WorldBox angled camera looking down from -Z / -Y toward origin
            camGo.transform.position = new Vector3(0f, -3.5f, -10.0f);
            camGo.transform.LookAt(Vector3.zero, Vector3.up);

            Shader.SetGlobalFloat("_CK3SnowAmount", 0f);
            Shader.SetGlobalFloat("_CK3NightAmount", 0f);
            Shader.SetGlobalColor("_CK3AgeTint", Color.white);
            Shader.SetGlobalFloat("_CK3CloudShadowStrength", 0f);

            List<GameObject> spawned = new List<GameObject>();
            try
            {
                int count = Mathf.Min(12, ids.Length);
                for (int i = 0; i < count; i++)
                {
                    int col = i % cols;
                    int row = i / cols;
                    float x = (col - 1.5f) * 1.45f;
                    float y = (1.0f - row) * 1.45f;

                    Mesh m = AssetDatabase.LoadAssetAtPath<Mesh>(AssetRoot + "/Props/Buildings/" + ids[i] + ".asset");
                    Material mat = AssetDatabase.LoadAssetAtPath<Material>(AssetRoot + "/Props/Buildings/" + ids[i] + ".mat");
                    if (m == null || mat == null) continue;

                    GameObject go = new GameObject(ids[i]);
                    go.transform.position = new Vector3(x, y, 0f);
                    go.transform.rotation = Quaternion.Euler(-90f, 35f, 0f);
                    go.transform.localScale = Vector3.one;
                    go.AddComponent<MeshFilter>().sharedMesh = m;
                    MeshRenderer mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = mat;
                    spawned.Add(go);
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
                Debug.Log("[CK3BldgAudit] Saved contact sheet: " + outPngPath);
            }
            finally
            {
                foreach (GameObject go in spawned) Object.DestroyImmediate(go);
                Object.DestroyImmediate(camGo);
                RenderTexture.ReleaseTemporary(rt);
            }
        }
    }
}
#endif
