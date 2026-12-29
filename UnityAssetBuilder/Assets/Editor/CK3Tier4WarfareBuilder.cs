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
    internal sealed class Tier4ModelMetric
    {
        public string Id;
        public string Category; // "banner", "arrow", "siege"
        public string Style;
        public string PrefabAssetPath;
        public string MeshAssetPath;
        public int VertexCount;
        public int TriangleCount;
        public float NormalizedFootprint;
        public float NormalizedHeight;
        public Vector3 NormalizedBoundsMin;
        public Vector3 NormalizedBoundsMax;
    }

    internal sealed class Tier4TextureMetric
    {
        public string Name;
        public string Category; // "warfare_tex", "paper_deco", "ruler_icon"
        public string AssetPath;
        public int Width;
        public int Height;
        public string SourceKind;
    }

    internal sealed class Tier4BuildResult
    {
        public readonly List<Tier4ModelMetric> Models = new List<Tier4ModelMetric>();
        public readonly List<Tier4TextureMetric> Textures = new List<Tier4TextureMetric>();
        public readonly List<string> ExplicitBundleAssets = new List<string>();
    }

    internal static class CK3Tier4WarfareBuilder
    {
        private const string Ck3GfxRoot = @"D:\SteamLibrary\steamapps\common\Crusader Kings III\game\gfx";
        private const string Ck3ModelsRoot = Ck3GfxRoot + @"\models";
        private const string AssetRoot = "Assets/CK3Tabletop";
        private const string Tier4Dir = AssetRoot + "/Props/Tier4";
        private const string Tier4TexDir = Tier4Dir + "/Textures";
        private const string Tier4VfxDir = AssetRoot + "/Textures/Warfare";
        private const string Tier4UiDir = AssetRoot + "/Textures/UI";
        public const string ShaderWarfare3DName = "Custom/CK3Warfare3DBuiltin";

        private sealed class SiegeSpec
        {
            public readonly string Id;
            public readonly string Style;
            public readonly string RelMeshPath;
            public readonly float TargetFootprint;

            public SiegeSpec(string id, string style, string relMeshPath, float targetFootprint)
            {
                Id = id;
                Style = style;
                RelMeshPath = relMeshPath;
                TargetFootprint = targetFootprint;
            }
        }

        private static readonly SiegeSpec[] SiegeSpecs =
        {
            new SiegeSpec("CK3Siege_TGP_Ballista",    "EastAsia", @"units\siege_weapons\unit_tgp_siege_01_ballista\unit_tgp_siege_01_ballista.mesh",       1.50f),
            new SiegeSpec("CK3Siege_TGP_Cannon",      "EastAsia", @"units\siege_weapons\unit_tgp_siege_01_cannon\unit_tgp_siege_01_cannon.mesh",           1.45f),
            new SiegeSpec("CK3Siege_TGP_CloudLadder", "EastAsia", @"units\siege_weapons\unit_tgp_siege_01_cloud_ladder\unit_tgp_siege_01_cloud_ladder.mesh", 1.65f),
            new SiegeSpec("CK3Siege_TGP_SiegeTower",  "EastAsia", @"units\siege_weapons\unit_tgp_siege_01_siege_tower\unit_tgp_siege_01_siege_tower.mesh", 1.75f),
            new SiegeSpec("CK3Siege_West_Onager",     "Western",  @"units\siege_weapons\unit_western_siege_01_onager\unit_western_siege_01_onager.mesh",   1.50f),
            new SiegeSpec("CK3Siege_West_Mangonel",   "Western",  @"units\siege_weapons\unit_western_siege_02_mangonel\unit_western_siege_02_mangonel.mesh", 1.55f),
            new SiegeSpec("CK3Siege_West_Trebuchet",  "Western",  @"units\siege_weapons\unit_western_siege_03_trebuchet\unit_western_siege_03_trebuchet.mesh", 1.80f),
            new SiegeSpec("CK3Siege_West_Bombard",    "Western",  @"units\siege_weapons\unit_western_siege_04_bombard\unit_western_siege_04_bombard.mesh", 1.45f)
        };

        private sealed class RulerIconSpec
        {
            public readonly string AssetName;
            public readonly string RelPath;
            public RulerIconSpec(string assetName, string relPath) { AssetName = assetName; RelPath = relPath; }
        }

        private static readonly RulerIconSpec[] RulerIconSpecs =
        {
            new RulerIconSpec("CK3Icon_Stat_Diplomacy",   @"interface\icons\event_types\type_diplomacy.dds"),
            new RulerIconSpec("CK3Icon_Stat_Martial",     @"interface\icons\icon_skill_martial.dds"),
            new RulerIconSpec("CK3Icon_Stat_Stewardship", @"interface\icons\icon_skill_stewardship.dds"),
            new RulerIconSpec("CK3Icon_Stat_Intrigue",    @"interface\icons\icon_skill_intrigue.dds"),
            new RulerIconSpec("CK3Icon_Stat_Learning",    @"interface\icons\icon_skill_learning.dds"),
            new RulerIconSpec("CK3Icon_Res_Gold",         @"interface\icons\icon_gold.dds"),
            new RulerIconSpec("CK3Icon_Res_Prestige",     @"interface\icons\flat_icons\prestige.dds"),
            new RulerIconSpec("CK3Icon_Res_Stress",       @"interface\icons\stress\icon_stress.dds"),
            new RulerIconSpec("CK3Icon_Act_War",          @"interface\icons\character_interactions\declare_war_interaction.dds"),
            new RulerIconSpec("CK3Icon_Act_Rally",        @"interface\icons\flat_icons\army.dds"),
            new RulerIconSpec("CK3Icon_Act_Feast",        @"interface\icons\activities\activity_feast.dds"),
            new RulerIconSpec("CK3Icon_Act_Hunt",         @"interface\icons\activities\activity_hunt.dds")
        };

        private sealed class PdxPart
        {
            public Vector3[] Positions;
            public Vector3[] Normals;
            public Vector4[] Tangents;
            public Vector2[] Uv0;
            public int[] Indices;
        }

        private static Dictionary<string, string> _ddsIndex;

        public static Tier4BuildResult BuildAll(Shader warfareShader, Cubemap envCubemap)
        {
            if (!Directory.Exists(Ck3ModelsRoot))
                throw new DirectoryNotFoundException("CK3 models root missing: " + Ck3ModelsRoot);

            CK3TabletopBundleBuilder.EnsureFolder(AssetRoot + "/Props");
            CK3TabletopBundleBuilder.EnsureFolder(Tier4Dir);
            CK3TabletopBundleBuilder.EnsureFolder(Tier4TexDir);
            CK3TabletopBundleBuilder.EnsureFolder(Tier4VfxDir);
            CK3TabletopBundleBuilder.EnsureFolder(Tier4UiDir);

            _ddsIndex = BuildDdsIndex();
            Tier4BuildResult result = new Tier4BuildResult();
            result.ExplicitBundleAssets.Add(AssetRoot + "/Shaders/CK3Warfare3DBuiltin.shader");

            // 0. Neutral flat white/normal/props textures for sculpted banners & arrow
            CreateNeutralBannerTextures(out Texture2D clothDiff, out Texture2D flatNorm, out Texture2D clothProps);

            // 1. 3D Army Banners (2) + March Arrow (1)
            AddModel(result, BuildBannerWest(warfareShader, envCubemap, flatNorm));
            AddModel(result, BuildBannerEast(warfareShader, envCubemap, clothDiff, flatNorm, clothProps));
            AddModel(result, BuildMarchArrow(warfareShader, envCubemap, clothDiff, flatNorm, clothProps));

            // 2. 8 Rigid CK3 3D Siege Engines (facing +X, +Y Up, localY=0 pivot)
            foreach (SiegeSpec spec in SiegeSpecs)
            {
                AddModel(result, BuildSiegeEngine(spec, warfareShader, envCubemap, flatNorm, clothProps));
            }

            // 3. 5 Warfare VFX & Paper Map Decoration Textures
            ImportWarfareTexture(result, "CK3Tex_OccupationPattern", "warfare_tex",
                Path.Combine(Ck3GfxRoot, @"map\textures\political_mapmode_pattern.dds"),
                targetSize: 512, isSrgb: false, wrapMode: TextureWrapMode.Repeat, mipmaps: true);
            ImportWarfareTexture(result, "CK3Tex_BattleSmoke", "warfare_tex",
                Path.Combine(Ck3GfxRoot, @"particles\smoke_02.dds"),
                targetSize: 256, isSrgb: true, wrapMode: TextureWrapMode.Clamp, mipmaps: true);
            ImportWarfareTexture(result, "CK3Tex_BattleCrows", "warfare_tex",
                Path.Combine(Ck3GfxRoot, @"particles\crows_4x4.dds"),
                targetSize: 512, isSrgb: true, wrapMode: TextureWrapMode.Clamp, mipmaps: true);
            GenerateCompassRoseTexture(result);
            GenerateSeaMonsterTexture(result);

            // 4. 12 Ruler Playable Mode HUD Icons (Clamp, no mipmaps, RGBA32, auto-whitened flat icons)
            foreach (RulerIconSpec icon in RulerIconSpecs)
            {
                ImportRulerIcon(result, icon.AssetName, Path.Combine(Ck3GfxRoot, icon.RelPath));
            }

            Debug.Log("[CK3Tier4] Built " + result.Models.Count + " warfare 3D prefabs & " + result.Textures.Count + " textures/icons cleanly.");
            return result;
        }

        public static void VerifyInBundle(AssetBundle bundle, Tier4BuildResult expected)
        {
            string shaderPath = (AssetRoot + "/Shaders/CK3Warfare3DBuiltin.shader").ToLowerInvariant();
            Shader s = bundle.LoadAsset<Shader>(shaderPath);
            if (s == null || s.name != ShaderWarfare3DName || !s.isSupported)
                throw new InvalidOperationException("Warfare shader invalid in bundle: " + shaderPath);
            Debug.Log("[CK3Verify] Shader OK: " + s.name + " supported=" + s.isSupported + " passes=" + s.passCount);

            foreach (Tier4ModelMetric m in expected.Models)
            {
                GameObject goByPath = bundle.LoadAsset<GameObject>(m.PrefabAssetPath.ToLowerInvariant());
                GameObject goByName = bundle.LoadAsset<GameObject>(m.Id);
                if (goByPath == null || goByName == null)
                    throw new InvalidOperationException("Tier4 prefab missing in bundle: " + m.Id);
                MeshFilter mf = goByPath.GetComponent<MeshFilter>();
                MeshRenderer mr = goByPath.GetComponent<MeshRenderer>();
                if (mf == null || mf.sharedMesh == null || mf.sharedMesh.vertexCount == 0 || mr == null || mr.sharedMaterial == null || !mr.sharedMaterial.enableInstancing)
                    throw new InvalidOperationException("Tier4 prefab invalid mesh/material/instancing: " + m.Id);
            }

            foreach (Tier4TextureMetric t in expected.Textures)
            {
                Texture2D txByPath = bundle.LoadAsset<Texture2D>(t.AssetPath.ToLowerInvariant());
                Texture2D txByName = bundle.LoadAsset<Texture2D>(t.Name);
                if (txByPath == null || txByName == null || txByPath.width <= 0 || txByPath.height <= 0)
                    throw new InvalidOperationException("Tier4 texture/icon missing in bundle: " + t.Name);
            }
            Debug.Log("[CK3Verify] Tier4 Warfare & Ruler Assets OK: all " + expected.Models.Count + " prefabs & " + expected.Textures.Count + " textures/icons verified!");
        }

        private static void AddModel(Tier4BuildResult res, Tier4ModelMetric m)
        {
            res.Models.Add(m);
            res.ExplicitBundleAssets.Add(m.PrefabAssetPath);
            res.ExplicitBundleAssets.Add(m.MeshAssetPath);
        }

        // ---------------- 1. 3D Army Banners & March Arrow ----------------

        private static Tier4ModelMetric BuildBannerWest(Shader shader, Cubemap envCubemap, Texture2D flatNorm)
        {
            string meshPath = Path.Combine(Ck3ModelsRoot, @"mapitems\banner\banner.mesh");
            string dir = Path.GetDirectoryName(meshPath);
            List<PdxPart> parts = ReadAllPdxParts(meshPath);
            PdxPart p0 = parts[0];

            Bounds rb = ComputeBounds(p0.Positions);
            float hRaw = Mathf.Max(rb.size.y, 0.1f);
            float scale = 2.20f / hRaw; // Target height = 2.2 units!
            int vc = p0.Positions.Length;

            Vector3[] verts = new Vector3[vc];
            Vector3[] norms = new Vector3[vc];
            Vector4[] tans = new Vector4[vc];
            Vector2[] uvs = new Vector2[vc];
            Color[] cols = new Color[vc];

            for (int i = 0; i < vc; i++)
            {
                Vector3 p = p0.Positions[i];
                float lx = (p.x - rb.center.x) * scale;
                float ly = (p.y - rb.min.y) * scale;
                float lz = (p.z - rb.center.z) * scale;
                verts[i] = new Vector3(lx, ly, lz);
                norms[i] = (p0.Normals != null && p0.Normals.Length == vc) ? p0.Normals[i].normalized : Vector3.forward;
                tans[i] = (p0.Tangents != null && p0.Tangents.Length == vc) ? p0.Tangents[i] : new Vector4(1, 0, 0, 1);
                uvs[i] = (p0.Uv0 != null && p0.Uv0.Length == vc) ? p0.Uv0[i] : Vector2.zero;

                // Flag cloth sits away from pole center & in upper 65% -> enable flutter (R) and kingdom dye (G)!
                float height01 = Mathf.Clamp01(ly / 2.20f);
                float offPole = Mathf.Clamp01(Mathf.Abs(lx) * 2.2f + Mathf.Abs(lz) * 2.2f);
                float clothMask = height01 > 0.25f ? Mathf.Clamp01(offPole * 1.4f) : 0f;
                cols[i] = new Color(clothMask, clothMask * 0.92f, height01 > 0.94f ? 0.45f : 0f, 1f);
            }

            Texture2D diff = ImportAutoDds(dir, "player_holding_capital_diffuse.dds", true);
            Texture2D norm = ImportAutoDds(dir, "banner_normal.dds", false);
            Texture2D props = ImportAutoDds(dir, "banner_gloss.dds", false);
            float luma = MeasureSampledLuma(diff, uvs);
            float lift = Mathf.Clamp(0.68f / Mathf.Max(luma, 0.16f), 1.35f, 2.40f);

            return SaveWarfarePrefab("CK3Army_Banner_West", "banner", "Western", verts, norms, tans, uvs, cols, p0.Indices,
                shader, diff, norm ?? flatNorm, props, envCubemap,
                baseColor: new Color(lift, lift * 0.98f, lift * 0.95f, 1f),
                kingTintStrength: 0.78f, useVCol: true, waveStrength: 0.055f);
        }

        private static Tier4ModelMetric BuildBannerEast(Shader shader, Cubemap envCubemap, Texture2D clothDiff, Texture2D flatNorm, Texture2D clothProps)
        {
            // Sculpted tall East Asian imperial war standard (旌旗): lacquered pole + gold spearhead finial + crossbar + 8x5 waving silk banner cloth!
            List<Vector3> verts = new List<Vector3>();
            List<Vector3> norms = new List<Vector3>();
            List<Vector4> tans = new List<Vector4>();
            List<Vector2> uvs = new List<Vector2>();
            List<Color> cols = new List<Color>();
            List<int> tris = new List<int>();

            Color poleCol = new Color(0f, 0.08f, 0f, 1f);     // Rigid dark pole, minimal dye
            Color goldCol = new Color(0f, 0.0f, 0.70f, 1f);   // Rigid warm gold finial & crossbar tips

            // Main vertical lacquered pole (height 2.08, radius 0.036)
            AddBox(verts, norms, tans, uvs, cols, tris, new Vector3(0f, 1.04f, 0f), new Vector3(0.068f, 2.08f, 0.068f), new Rect(0.02f, 0.02f, 0.20f, 0.20f), poleCol);
            // Ornate spearhead finial at top (y=2.08..2.28)
            AddBox(verts, norms, tans, uvs, cols, tris, new Vector3(0f, 2.16f, 0f), new Vector3(0.11f, 0.18f, 0.09f), new Rect(0.78f, 0.78f, 0.18f, 0.18f), goldCol);
            // Horizontal bamboo/lacquer crossbar at y=1.94 spanning x=0..0.82
            AddBox(verts, norms, tans, uvs, cols, tris, new Vector3(0.40f, 1.94f, 0f), new Vector3(0.84f, 0.055f, 0.055f), new Rect(0.78f, 0.78f, 0.18f, 0.18f), goldCol);

            // Subdivided tall vertical East Asian silk war banner hanging from crossbar (x: 0.05..0.78, y: 0.62..1.92)
            int segX = 8, segY = 5;
            int baseIdx = verts.Count;
            for (int iy = 0; iy <= segY; iy++)
            {
                float fy = iy / (float)segY; // 0=bottom hem, 1=top crossbar
                float py = Mathf.Lerp(0.62f, 1.92f, fy);
                for (int ix = 0; ix <= segX; ix++)
                {
                    float fx = ix / (float)segX; // 0=near pole, 1=outer edge
                    float px = Mathf.Lerp(0.05f, 0.78f, fx);
                    float pz = Mathf.Sin(fx * Mathf.PI * 1.4f + (1f - fy) * 1.2f) * 0.055f;
                    verts.Add(new Vector3(px, py, pz));
                    norms.Add(Vector3.forward);
                    tans.Add(new Vector4(1, 0, 0, 1));
                    // Map into upper-right bright silk heraldic panel of clothDiff (0.28..0.96, 0.28..0.96)
                    uvs.Add(new Vector2(Mathf.Lerp(0.28f, 0.96f, fx), Mathf.Lerp(0.28f, 0.96f, fy)));
                    float waveMask = Mathf.Clamp01((1f - fy) * 0.85f + fx * 0.55f);
                    bool borderTrim = (fx < 0.12f || fx > 0.88f || fy < 0.14f || fy > 0.88f);
                    cols.Add(new Color(waveMask, borderTrim ? 0.30f : 0.95f, borderTrim ? 0.25f : 0f, 1f));
                }
            }
            for (int iy = 0; iy < segY; iy++)
            {
                for (int ix = 0; ix < segX; ix++)
                {
                    int a = baseIdx + iy * (segX + 1) + ix;
                    int b = a + 1;
                    int c = a + (segX + 1);
                    int d = c + 1;
                    tris.Add(a); tris.Add(c); tris.Add(d);
                    tris.Add(a); tris.Add(d); tris.Add(b);
                }
            }

            return SaveWarfarePrefab("CK3Army_Banner_East", "banner", "EastAsia",
                verts.ToArray(), norms.ToArray(), tans.ToArray(), uvs.ToArray(), cols.ToArray(), tris.ToArray(),
                shader, clothDiff, flatNorm, clothProps, envCubemap,
                baseColor: new Color(1.18f, 1.14f, 1.08f, 1f),
                kingTintStrength: 0.86f, useVCol: true, waveStrength: 0.065f);
        }

        private static Tier4ModelMetric BuildMarchArrow(Shader shader, Cubemap envCubemap, Texture2D clothDiff, Texture2D flatNorm, Texture2D clothProps)
        {
            // Sculpted razor-sharp 3D beveled march arrow pointing strictly +X (length=1.0, width=0.64, raised spine Y=0.14, zero alpha blur!)
            List<Vector3> verts = new List<Vector3>();
            List<Vector3> norms = new List<Vector3>();
            List<Vector4> tans = new List<Vector4>();
            List<Vector2> uvs = new List<Vector2>();
            List<Color> cols = new List<Color>();
            List<int> tris = new List<int>();

            Color goldEmissive = new Color(0f, 0.92f, 0.58f, 1f);
            Color goldEdge = new Color(0f, 0.72f, 0.30f, 1f);
            Rect uvGold = new Rect(0.78f, 0.78f, 0.18f, 0.18f);

            // Shaft (x: -0.48 .. +0.06, z: -0.13 .. +0.13, y: 0.02 .. 0.12)
            AddBox(verts, norms, tans, uvs, cols, tris, new Vector3(-0.21f, 0.07f, 0f), new Vector3(0.54f, 0.10f, 0.24f), uvGold, goldEmissive);

            // Beveled pointed triangular arrowhead (base x=0.00, z=+-0.34 -> sharp tip x=+0.50, z=0)
            Vector3 tipB = new Vector3(0.50f, 0.02f, 0.00f);
            Vector3 tipT = new Vector3(0.50f, 0.09f, 0.00f);
            Vector3 lB = new Vector3(0.00f, 0.02f,  0.34f);
            Vector3 lT = new Vector3(0.00f, 0.13f,  0.34f);
            Vector3 rB = new Vector3(0.00f, 0.02f, -0.34f);
            Vector3 rT = new Vector3(0.00f, 0.13f, -0.34f);
            Vector3 cT = new Vector3(0.14f, 0.16f,  0.00f); // Raised central ridge

            // Top faceted arrowhead (left & right bevels + rear bevel, strictly upward normals!)
            AddTri(verts, norms, tans, uvs, cols, tris, lT, tipT, cT, uvGold, goldEmissive);
            AddTri(verts, norms, tans, uvs, cols, tris, cT, tipT, rT, uvGold, goldEmissive);
            AddTri(verts, norms, tans, uvs, cols, tris, rT, lT, cT, uvGold, goldEdge);
            // Side vertical skirts around arrowhead
            AddQuad(verts, norms, tans, uvs, cols, tris, lB, lT, tipT, tipB, Vector3.Normalize(new Vector3(0.34f, 0f, 0.50f)), new Vector4(1, 0, 0, 1), uvGold, goldEdge);
            AddQuad(verts, norms, tans, uvs, cols, tris, tipB, tipT, rT, rB, Vector3.Normalize(new Vector3(0.34f, 0f, -0.50f)), new Vector4(1, 0, 0, 1), uvGold, goldEdge);
            AddQuad(verts, norms, tans, uvs, cols, tris, rB, rT, lT, lB, Vector3.left, new Vector4(0, 0, 1, 1), uvGold, goldEdge);

            return SaveWarfarePrefab("CK3Army_MarchArrow", "arrow", "Generic",
                verts.ToArray(), norms.ToArray(), tans.ToArray(), uvs.ToArray(), cols.ToArray(), tris.ToArray(),
                shader, clothDiff, flatNorm, clothProps, envCubemap,
                baseColor: new Color(1.42f, 1.24f, 0.72f, 1f),
                kingTintStrength: 0.85f, useVCol: true, waveStrength: 0.0f);
        }

        private static void AddTri(
            List<Vector3> verts, List<Vector3> norms, List<Vector4> tans, List<Vector2> uvs, List<Color> cols, List<int> tris,
            Vector3 a, Vector3 b, Vector3 c, Rect uvRect, Color col)
        {
            Vector3 n = Vector3.Cross(b - a, c - a).normalized;
            int idx = verts.Count;
            verts.Add(a); verts.Add(b); verts.Add(c);
            norms.Add(n); norms.Add(n); norms.Add(n);
            tans.Add(new Vector4(1, 0, 0, 1)); tans.Add(new Vector4(1, 0, 0, 1)); tans.Add(new Vector4(1, 0, 0, 1));
            uvs.Add(new Vector2(uvRect.xMin, uvRect.yMin));
            uvs.Add(new Vector2(uvRect.xMax, uvRect.yMin));
            uvs.Add(new Vector2(uvRect.center.x, uvRect.yMax));
            cols.Add(col); cols.Add(col); cols.Add(col);
            tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
        }

        private static float Sstep(float e0, float e1, float x)
        {
            float t = Mathf.Clamp01((x - e0) / Mathf.Max(Mathf.Abs(e1 - e0), 1e-6f));
            if (e1 < e0) t = 1f - Mathf.Clamp01((x - e1) / Mathf.Max(e0 - e1, 1e-6f));
            return t * t * (3f - 2f * t);
        }

        // ---------------- 2. 8 Rigid CK3 3D Siege Engines ----------------

        private static Tier4ModelMetric BuildSiegeEngine(SiegeSpec spec, Shader shader, Cubemap envCubemap, Texture2D flatNorm, Texture2D fallbackProps)
        {
            string fullMeshPath = Path.Combine(Ck3ModelsRoot, spec.RelMeshPath);
            if (!File.Exists(fullMeshPath))
                throw new FileNotFoundException("Siege mesh missing: " + fullMeshPath);

            string dir = Path.GetDirectoryName(fullMeshPath);
            List<PdxPart> parts = ReadAllPdxParts(fullMeshPath);
            PdxPart p0 = parts[0]; // Always full LOD0 rigid siege mesh

            // Read textures from sibling .asset
            string assetFile = Path.ChangeExtension(fullMeshPath, ".asset");
            string diffFile = null, normFile = null, specFile = null;
            if (File.Exists(assetFile))
            {
                string txt = File.ReadAllText(assetFile, Encoding.UTF8);
                diffFile = ReadQuoted(txt, "texture_diffuse");
                normFile = ReadQuoted(txt, "texture_normal");
                specFile = ReadQuoted(txt, "texture_specular");
            }

            Bounds rb = ComputeBounds(p0.Positions);
            float footprint = Mathf.Max(rb.size.x, rb.size.z, 0.1f);
            float scale = spec.TargetFootprint / footprint;
            float groundY = rb.min.y > 0.05f ? rb.min.y : 0f;
            int vc = p0.Positions.Length;

            Vector3[] verts = new Vector3[vc];
            Vector3[] norms = new Vector3[vc];
            Vector4[] tans = new Vector4[vc];
            Vector2[] uvs = new Vector2[vc];
            Color[] cols = new Color[vc];

            // Rotate CK3 siege forward (-Z) -> +X while preserving +Y UP: (x, y, z) -> (-z, y, x) [det = +1!]
            for (int i = 0; i < vc; i++)
            {
                Vector3 p = p0.Positions[i];
                Vector3 s = new Vector3((p.x - rb.center.x) * scale, (p.y - groundY) * scale, (p.z - rb.center.z) * scale);
                verts[i] = new Vector3(-s.z, s.y, s.x);

                Vector3 n = (p0.Normals != null && p0.Normals.Length == vc) ? p0.Normals[i] : Vector3.up;
                norms[i] = new Vector3(-n.z, n.y, n.x).normalized;

                Vector4 t4 = (p0.Tangents != null && p0.Tangents.Length == vc) ? p0.Tangents[i] : new Vector4(1, 0, 0, 1);
                Vector3 td = new Vector3(-t4.z, t4.y, t4.x).normalized;
                tans[i] = new Vector4(td.x, td.y, td.z, t4.w);

                uvs[i] = (p0.Uv0 != null && p0.Uv0.Length == vc) ? p0.Uv0[i] : Vector2.zero;
                cols[i] = Color.white;
            }

            Texture2D diff = ImportAutoDds(dir, diffFile, true);
            Texture2D norm = !string.IsNullOrEmpty(normFile) ? ImportAutoDds(dir, normFile, false) : flatNorm;
            Texture2D props = !string.IsNullOrEmpty(specFile) ? ImportAutoDds(dir, specFile, false) : fallbackProps;

            float luma = MeasureSampledLuma(diff, uvs);
            float lift = Mathf.Clamp(0.56f / Mathf.Max(luma, 0.16f), 1.25f, 2.40f);
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "[CK3Tier4]   {0,-24} tris={1,4} diffLuma={2:F3} lift={3:F2} diff={4}",
                spec.Id, p0.Indices.Length / 3, luma, lift, diffFile));

            return SaveWarfarePrefab(spec.Id, "siege", spec.Style, verts, norms, tans, uvs, cols, p0.Indices,
                shader, diff, norm, props, envCubemap,
                baseColor: new Color(lift, lift * 0.97f, lift * 0.93f, 1f),
                kingTintStrength: 0.35f, useVCol: false, waveStrength: 0.0f);
        }

        private static Tier4ModelMetric SaveWarfarePrefab(
            string id, string category, string style,
            Vector3[] verts, Vector3[] norms, Vector4[] tans, Vector2[] uvs, Color[] cols, int[] tris,
            Shader shader, Texture2D diff, Texture2D norm, Texture2D props, Cubemap envCubemap,
            Color baseColor, float kingTintStrength, bool useVCol, float waveStrength)
        {
            Mesh mesh = new Mesh
            {
                name = id,
                indexFormat = verts.Length > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16
            };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetTangents(tans);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(cols);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();

            string meshAssetPath = Tier4Dir + "/" + id + ".asset";
            mesh = CK3TabletopBundleBuilder.SaveOrReplaceAsset(mesh, meshAssetPath);

            string matPath = Tier4Dir + "/" + id + ".mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null) { mat = new Material(shader); AssetDatabase.CreateAsset(mat, matPath); }
            else mat.shader = shader;

            mat.name = id;
            mat.enableInstancing = true;
            mat.SetTexture("_BaseMap", diff);
            mat.SetTexture("_NormalMap", norm);
            mat.SetTexture("_PropertiesMap", props);
            mat.SetTexture("_CK3EnvMap", envCubemap);
            mat.SetColor("_BaseColor", baseColor);
            mat.SetColor("_KingColor", Color.white);
            mat.SetFloat("_SelectGlow", 0.0f);
            mat.SetFloat("_KingTintStrength", kingTintStrength);
            mat.SetFloat("_UseVertexColor", useVCol ? 1.0f : 0.0f);
            mat.SetFloat("_WaveStrength", waveStrength);
            mat.SetFloat("_WaveSpeed", 4.2f);
            mat.SetFloat("_Cutoff", 0.0f);
            mat.SetFloat("_FadeAlpha", 1.0f);
            mat.SetFloat("_Cull", 0.0f);
            mat.SetVector("_SunDir", new Vector4(-2.8f, 1.2f, -2.6f, 0f));
            mat.SetColor("_SunColor", new Color(1.0f, 0.94f, 0.86f, 1f));
            mat.SetFloat("_SunIntensity", 3.25f);
            mat.SetColor("_SkyAmbient", new Color(0.50f, 0.54f, 0.58f, 1f));
            mat.SetColor("_GroundAmbient", new Color(0.28f, 0.25f, 0.21f, 1f));
            mat.SetFloat("_IblScale", 0.46f);
            mat.SetFloat("_Exposure", 1.48f);
            mat.SetFloat("_Contrast", 1.03f);
            mat.SetFloat("_Warmth", 0.0f);
            mat.SetFloat("_Brightness", 1.0f);
            mat.renderQueue = (int)RenderQueue.Geometry + 24;
            EditorUtility.SetDirty(mat);

            string prefabPath = Tier4Dir + "/" + id + ".prefab";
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

            return new Tier4ModelMetric
            {
                Id = id,
                Category = category,
                Style = style,
                PrefabAssetPath = prefabPath,
                MeshAssetPath = meshAssetPath,
                VertexCount = mesh.vertexCount,
                TriangleCount = tris.Length / 3,
                NormalizedFootprint = Mathf.Max(mesh.bounds.size.x, mesh.bounds.size.z),
                NormalizedHeight = mesh.bounds.max.y,
                NormalizedBoundsMin = mesh.bounds.min,
                NormalizedBoundsMax = mesh.bounds.max
            };
        }

        // ---------------- 3. 5 Warfare VFX & Paper Map Decoration Textures ----------------

        private static void ImportWarfareTexture(
            Tier4BuildResult result, string assetName, string category, string srcDds,
            int targetSize, bool isSrgb, TextureWrapMode wrapMode, bool mipmaps)
        {
            if (!File.Exists(srcDds))
                throw new FileNotFoundException("Warfare texture missing: " + srcDds);

            string fourCC = ReadDdsFourCC(srcDds);
            string tempDds = Tier4VfxDir + "/" + assetName + "_src.dds";
            Texture2D raw = CK3TabletopBundleBuilder.ImportTexture2DDds(srcDds, tempDds, isSrgb: isSrgb, wrapMode: wrapMode);

            int outW = Math.Min(raw.width, targetSize);
            int outH = Math.Min(raw.height, targetSize);
            string destPng = Tier4VfxDir + "/" + assetName + ".png";
            BakeResizedPng(raw, outW, outH, destPng, isSrgb, wrapMode, mipmaps, flipY: fourCC == "DX10", uncompressed: false);
            AssetDatabase.DeleteAsset(tempDds);

            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(destPng);
            result.Textures.Add(new Tier4TextureMetric { Name = assetName, Category = category, AssetPath = destPng, Width = tex.width, Height = tex.height, SourceKind = "DDS->PNG" });
            result.ExplicitBundleAssets.Add(destPng);
            Debug.Log("[CK3Tier4] Texture OK: " + assetName + " (" + tex.width + "x" + tex.height + ", wrap=" + wrapMode + ")");
        }

        private static void GenerateCompassRoseTexture(Tier4BuildResult result)
        {
            // Hand-crafted crisp 512x512 vintage cartographic 16-point Compass Rose in antique sepia ink on transparent background
            const int S = 512;
            float cx = S * 0.5f, cy = S * 0.5f;
            Color32[] px = new Color32[S * S];
            Color inkDark = new Color(0.24f, 0.16f, 0.09f, 1f);
            Color inkWarm = new Color(0.56f, 0.42f, 0.24f, 1f);
            Color ivoryHi = new Color(0.92f, 0.85f, 0.70f, 1f);

            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float dx = (x + 0.5f - cx) / (S * 0.5f);
                    float dy = (y + 0.5f - cy) / (S * 0.5f);
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float ang = Mathf.Atan2(dy, dx); // 0=+X (E), PI/2=+Y (N)
                    if (r > 0.96f) { px[y * S + x] = new Color32(0, 0, 0, 0); continue; }

                    float alpha = 0f;
                    Color col = inkDark;

                    // Outer double degree rings (using true HLSL-style Sstep!)
                    float ring1 = 1f - Sstep(0.008f, 0.018f, Mathf.Abs(r - 0.72f));
                    float ring2 = 1f - Sstep(0.006f, 0.015f, Mathf.Abs(r - 0.65f));
                    float ticks = (r > 0.65f && r < 0.72f) ? (1f - Sstep(0.04f, 0.14f, Mathf.Abs(Mathf.Sin(ang * 16f)))) : 0f;
                    float ringA = Mathf.Max(Mathf.Max(ring1, ring2 * 0.85f), ticks * 0.65f);
                    if (ringA > alpha) { alpha = ringA; col = inkDark; }

                    // 16-point minor star + 8-point secondary + 4-point primary cardinal needles with classic shaded half-facets!
                    float bestStar = 0f;
                    Color starCol = inkDark;
                    for (int pass = 0; pass < 3; pass++)
                    {
                        int nPts = pass == 0 ? 16 : (pass == 1 ? 8 : 4);
                        float maxLen = pass == 0 ? 0.56f : (pass == 1 ? 0.74f : 0.90f);
                        float halfW = pass == 0 ? 0.055f : (pass == 1 ? 0.095f : 0.145f);
                        float rotOff = pass == 2 ? (Mathf.PI * 0.5f) : (pass == 1 ? (Mathf.PI * 0.25f) : (Mathf.PI * 0.125f));
                        float step = (2f * Mathf.PI) / nPts;
                        float rel = Mathf.Repeat(ang - rotOff + step * 0.5f, step) - step * 0.5f;
                        float localX = r * Mathf.Cos(rel);
                        float localY = r * Mathf.Sin(rel);
                        if (localX >= 0f && localX <= maxLen)
                        {
                            float allowedW = halfW * (1f - localX / maxLen) * Mathf.Clamp01(localX * 4.5f + 0.35f);
                            float edge = 1f - Sstep(allowedW - 0.010f, allowedW + 0.008f, Mathf.Abs(localY));
                            if (edge > 0.01f)
                            {
                                bool darkHalf = localY >= 0f;
                                bool isNorth = pass == 2 && dy > 0f && Mathf.Abs(dx) < 0.20f;
                                Color facet = darkHalf ? (isNorth ? new Color(0.58f, 0.14f, 0.08f, 1f) : inkDark) : (pass == 2 ? ivoryHi : inkWarm);
                                float outline = 1f - Sstep(0.004f, 0.012f, Mathf.Abs(Mathf.Abs(localY) - allowedW));
                                facet = Color.Lerp(facet, inkDark, outline * 0.85f);
                                if (edge >= bestStar) { bestStar = edge; starCol = facet; }
                            }
                        }
                    }

                    if (bestStar > 0.01f)
                    {
                        col = Color.Lerp(col, starCol, bestStar);
                        alpha = Mathf.Max(alpha, bestStar);
                    }

                    // Center brass pin
                    float centerDot = 1f - Sstep(0.045f, 0.060f, r);
                    if (centerDot > 0.01f)
                    {
                        col = Color.Lerp(col, ivoryHi, centerDot);
                        alpha = Mathf.Max(alpha, centerDot);
                    }

                    px[y * S + x] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt(col.r * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(col.g * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(col.b * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255));
                }
            }

            string destPng = Tier4VfxDir + "/CK3Tex_CompassRose.png";
            WritePixelsToPng(px, S, S, destPng, isSrgb: true, mipmaps: false, wrapMode: TextureWrapMode.Clamp, uncompressed: false);
            result.Textures.Add(new Tier4TextureMetric { Name = "CK3Tex_CompassRose", Category = "paper_deco", AssetPath = destPng, Width = S, Height = S, SourceKind = "Procedural-Cartographic" });
            result.ExplicitBundleAssets.Add(destPng);
        }

        private static void GenerateSeaMonsterTexture(Tier4BuildResult result)
        {
            // Authentic CK3 vintage sepia-ink sea dragon illustration synthesized from CK3 coat_of_arms/colored_emblems/ce_dragon.dds + wave scrolls
            string dragonSrc = Path.Combine(Ck3GfxRoot, @"coat_of_arms\colored_emblems\ce_dragon.dds");
            string tempDds = Tier4VfxDir + "/CK3Tex_SeaMonster_src.dds";
            Texture2D raw = CK3TabletopBundleBuilder.ImportTexture2DDds(dragonSrc, tempDds, isSrgb: true, wrapMode: TextureWrapMode.Clamp);

            const int S = 512;
            RenderTexture rt = RenderTexture.GetTemporary(S, S, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture prev = RenderTexture.active;
            Texture2D tmp = new Texture2D(S, S, TextureFormat.RGBA32, false, false);
            Color32[] px;
            try
            {
                Graphics.Blit(raw, rt);
                RenderTexture.active = rt;
                tmp.ReadPixels(new Rect(0, 0, S, S), 0, 0);
                tmp.Apply();
                px = tmp.GetPixels32();
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                Object.DestroyImmediate(tmp);
                AssetDatabase.DeleteAsset(tempDds);
            }

            // Convert CK3 heraldic dragon into antique brown-sepia cartographic ocean ink + add undulating vintage sea wave lines at bottom!
            for (int y = 0; y < S; y++)
            {
                float fy = y / (float)S;
                for (int x = 0; x < S; x++)
                {
                    float fx = x / (float)S;
                    Color32 c = px[y * S + x];
                    float a = c.a / 255f;
                    float luma = (0.299f * c.r + 0.587f * c.g + 0.114f * c.b) / 255f;
                    // Ink shading: dark sepia outlines with warm shaded parchment interior
                    float inkShade = Mathf.Lerp(0.18f, 0.52f, luma);
                    float rCol = inkShade * 1.12f;
                    float gCol = inkShade * 0.84f;
                    float bCol = inkShade * 0.54f;

                    // Subtle antique horizontal wave strokes across bottom 22%
                    if (fy < 0.24f)
                    {
                        float waveEnv = Sstep(0.04f, 0.14f, fx) * (1f - Sstep(0.86f, 0.96f, fx));
                        float w1 = 1f - Sstep(0.005f, 0.012f, Mathf.Abs(fy - (0.14f + 0.018f * Mathf.Sin(fx * 24f))));
                        float w2 = 1f - Sstep(0.005f, 0.012f, Mathf.Abs(fy - (0.08f + 0.015f * Mathf.Sin(fx * 28f + 1.6f))));
                        float wa = Mathf.Max(w1, w2) * waveEnv * 0.82f;
                        if (wa > a) { a = wa; rCol = 0.26f; gCol = 0.19f; bCol = 0.12f; }
                    }

                    px[y * S + x] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt(rCol * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(gCol * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(bCol * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255));
                }
            }

            string destPng = Tier4VfxDir + "/CK3Tex_SeaMonster.png";
            WritePixelsToPng(px, S, S, destPng, isSrgb: true, mipmaps: false, wrapMode: TextureWrapMode.Clamp, uncompressed: false);
            result.Textures.Add(new Tier4TextureMetric { Name = "CK3Tex_SeaMonster", Category = "paper_deco", AssetPath = destPng, Width = S, Height = S, SourceKind = "CK3Dragon->SepiaInk" });
            result.ExplicitBundleAssets.Add(destPng);
        }

        // ---------------- 4. 12 Ruler Playable Mode HUD Icons ----------------

        private static void ImportRulerIcon(Tier4BuildResult result, string assetName, string srcDds)
        {
            if (!File.Exists(srcDds))
                throw new FileNotFoundException("Ruler HUD icon missing: " + srcDds);

            string fourCC = ReadDdsFourCC(srcDds);
            string destPng = Tier4UiDir + "/" + assetName + ".png";
            string kind;

            if (string.IsNullOrEmpty(fourCC))
            {
                int w, h;
                Color32[] topDown = DecodeUncompressedBgraDdsTopDown(srcDds, out w, out h);
                int maxRgb = 0, opaquePx = 0;
                for (int i = 0; i < topDown.Length; i++)
                {
                    if (topDown[i].a > 32)
                    {
                        opaquePx++;
                        int m = Mathf.Max(topDown[i].r, Mathf.Max(topDown[i].g, topDown[i].b));
                        if (m > maxRgb) maxRgb = m;
                    }
                }
                bool whiten = maxRgb <= 12 && opaquePx > 0;
                Color32[] bottomUp = new Color32[w * h];
                for (int yt = 0; yt < h; yt++)
                {
                    int yb = h - 1 - yt;
                    for (int x = 0; x < w; x++)
                    {
                        Color32 c = topDown[yt * w + x];
                        if (whiten) c = new Color32(255, 255, 255, c.a);
                        bottomUp[yb * w + x] = c;
                    }
                }
                WritePixelsToPng(bottomUp, w, h, destPng, isSrgb: true, mipmaps: false, wrapMode: TextureWrapMode.Clamp, uncompressed: true);
                kind = whiten ? "BGRA32-AlphaMask->WhitePNG" : "BGRA32->PNG";
            }
            else
            {
                string tempDds = Tier4UiDir + "/" + assetName + "_src.dds";
                Texture2D raw = CK3TabletopBundleBuilder.ImportTexture2DDds(srcDds, tempDds, isSrgb: true, wrapMode: TextureWrapMode.Clamp);
                BakeResizedPng(raw, raw.width, raw.height, destPng, isSrgb: true, wrapMode: TextureWrapMode.Clamp, mipmaps: false, flipY: fourCC == "DX10", uncompressed: true);
                AssetDatabase.DeleteAsset(tempDds);
                kind = "DDS(" + fourCC + ")->PNG";
            }

            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(destPng);
            result.Textures.Add(new Tier4TextureMetric { Name = assetName, Category = "ruler_icon", AssetPath = destPng, Width = tex.width, Height = tex.height, SourceKind = kind });
            result.ExplicitBundleAssets.Add(destPng);
        }

        // ---------------- 5. Contact Sheet Renderer ----------------

        public static void RenderTier4ContactSheet()
        {
            string outPngPath = @"C:\Users\24908\.gemini\antigravity\brain\28b8f143-01f0-467b-aaec-41652fdd4770\scratch\tier4_warfare_contact_sheet.png";
            string[] ids =
            {
                "CK3Army_Banner_West", "CK3Army_Banner_East", "CK3Army_MarchArrow",
                "CK3Siege_TGP_Ballista", "CK3Siege_TGP_Cannon", "CK3Siege_TGP_CloudLadder", "CK3Siege_TGP_SiegeTower",
                "CK3Siege_West_Onager", "CK3Siege_West_Mangonel", "CK3Siege_West_Trebuchet", "CK3Siege_West_Bombard"
            };
            Color[] colors =
            {
                new Color(0.24f, 0.46f, 0.88f, 1f),
                new Color(0.88f, 0.22f, 0.18f, 1f),
                new Color(0.98f, 0.82f, 0.24f, 1f),
                Color.white, Color.white, Color.white, Color.white,
                Color.white, Color.white, Color.white, Color.white
            };

            int cols = 4, rows = 3, cell = 280;
            int W = cols * cell, H = rows * cell;
            RenderTexture rt = RenderTexture.GetTemporary(W, H, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            GameObject camGo = new GameObject("__Tier4AuditCam");
            Camera cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.32f, 0.39f, 0.20f, 1.0f);
            cam.orthographic = true;
            cam.orthographicSize = 2.6f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 60f;
            cam.targetTexture = rt;
            camGo.transform.position = new Vector3(0f, -4.2f, -9.5f);
            camGo.transform.LookAt(Vector3.zero, Vector3.up);

            Shader.SetGlobalFloat("_CK3SnowAmount", 0f);
            Shader.SetGlobalFloat("_CK3NightAmount", 0f);
            Shader.SetGlobalColor("_CK3AgeTint", Color.white);
            Shader.SetGlobalFloat("_CK3CloudShadowStrength", 0f);

            List<GameObject> spawned = new List<GameObject>();
            try
            {
                for (int i = 0; i < ids.Length; i++)
                {
                    int col = i % cols;
                    int row = i / cols;
                    float x = (col - 1.5f) * 1.48f;
                    float y = (1.0f - row) * 1.48f;

                    GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Tier4Dir + "/" + ids[i] + ".prefab");
                    if (prefab == null) continue;
                    GameObject inst = Object.Instantiate(prefab);
                    MeshFilter mf = inst.GetComponent<MeshFilter>();
                    Bounds b = mf.sharedMesh.bounds;
                    float maxDim = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z), 0.1f);
                    float fit = 1.05f / maxDim;
                    inst.transform.position = new Vector3(x, y, 0f);
                    // Arrow & sieges kept at yaw=0 to verify +X heading; banners rotated slightly for full cloth view
                    float yaw = i < 2 ? 20f : 0f;
                    inst.transform.rotation = Quaternion.Euler(-90f, yaw, 0f);
                    inst.transform.localScale = new Vector3(fit, fit, fit);
                    MeshRenderer mr = inst.GetComponent<MeshRenderer>();
                    if (mr != null)
                    {
                        MaterialPropertyBlock mpb = new MaterialPropertyBlock();
                        mpb.SetColor("_KingColor", colors[i]);
                        mpb.SetFloat("_SelectGlow", i == 1 ? 0.65f : 0.0f);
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
                Debug.Log("[CK3Tier4] Saved contact sheet: " + outPngPath);
            }
            finally
            {
                foreach (GameObject go in spawned) Object.DestroyImmediate(go);
                Object.DestroyImmediate(camGo);
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        // ---------------- Helpers ----------------

        private static void CreateNeutralBannerTextures(out Texture2D diff, out Texture2D flatNorm, out Texture2D props)
        {
            const int S = 128;
            Color32[] dPx = new Color32[S * S];
            Color32[] nPx = new Color32[S * S];
            Color32[] pPx = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float u = x / (float)S, v = y / (float)S;
                    Color32 dc;
                    if (u < 0.25f && v < 0.25f) dc = new Color32(76, 48, 34, 255);      // Lacquered wood pole
                    else if (u > 0.75f && v > 0.75f) dc = new Color32(230, 190, 92, 255); // Antique gold finial/border
                    else
                    {
                        // Woven silk banner cloth with subtle linen weave
                        int weave = ((x + y) & 1) == 0 ? 236 : 224;
                        bool goldTrim = u < 0.34f || u > 0.90f || v < 0.34f || v > 0.90f;
                        dc = goldTrim ? new Color32(236, 198, 108, 255) : new Color32((byte)weave, (byte)(weave - 4), (byte)(weave - 12), 255);
                    }
                    dPx[y * S + x] = dc;
                    nPx[y * S + x] = new Color32(128, 128, 0, 128); // Flat CK3 RRxG normal
                    pPx[y * S + x] = new Color32(255, 80, 12, 185); // R=userColor, G=spec, B=metal, A=rough
                }
            }
            string dPath = Tier4TexDir + "/ck3_warfare_cloth_diff.png";
            string nPath = Tier4TexDir + "/ck3_warfare_flat_norm.png";
            string pPath = Tier4TexDir + "/ck3_warfare_cloth_props.png";
            WritePixelsToPng(dPx, S, S, dPath, true, true, TextureWrapMode.Repeat, false);
            WritePixelsToPng(nPx, S, S, nPath, false, true, TextureWrapMode.Repeat, false);
            WritePixelsToPng(pPx, S, S, pPath, false, true, TextureWrapMode.Repeat, false);
            diff = AssetDatabase.LoadAssetAtPath<Texture2D>(dPath);
            flatNorm = AssetDatabase.LoadAssetAtPath<Texture2D>(nPath);
            props = AssetDatabase.LoadAssetAtPath<Texture2D>(pPath);
        }

        private static Texture2D ImportAutoDds(string localDir, string fileName, bool isSrgb)
        {
            if (string.IsNullOrEmpty(fileName)) return null;
            string srcPath = Path.Combine(localDir, fileName);
            if (!File.Exists(srcPath))
            {
                string leaf = Path.GetFileName(fileName);
                if (!_ddsIndex.TryGetValue(leaf, out srcPath))
                    throw new FileNotFoundException("Tier4 texture missing: " + fileName + " (from " + localDir + ")");
            }
            string fourCC = ReadDdsFourCC(srcPath);
            string baseName = Path.GetFileNameWithoutExtension(srcPath);
            if (fourCC == "DX10")
            {
                string pngAsset = Tier4TexDir + "/" + baseName + "_vflip.png";
                Texture2D existing = AssetDatabase.LoadAssetAtPath<Texture2D>(pngAsset);
                if (existing != null) return existing;
                string tempDds = Tier4TexDir + "/" + baseName + "_dx10src.dds";
                Texture2D raw = CK3TabletopBundleBuilder.ImportTexture2DDds(srcPath, tempDds, isSrgb: isSrgb, wrapMode: TextureWrapMode.Repeat);
                Texture2D flipped = CK3NaturalPropsBuilder.CreateVerticallyFlippedPng(raw, pngAsset, isSrgb: isSrgb);
                AssetDatabase.DeleteAsset(tempDds);
                Debug.Log("[CK3Tier4] Auto-DX10 vflip: " + Path.GetFileName(srcPath));
                return flipped;
            }
            string destAsset = Tier4TexDir + "/" + Path.GetFileName(srcPath);
            return CK3TabletopBundleBuilder.ImportTexture2DDds(srcPath, destAsset, isSrgb: isSrgb, wrapMode: TextureWrapMode.Repeat);
        }

        private static void BakeResizedPng(Texture2D src, int w, int h, string destAssetPath, bool isSrgb, TextureWrapMode wrapMode, bool mipmaps, bool flipY, bool uncompressed)
        {
            RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, isSrgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
            RenderTexture prev = RenderTexture.active;
            Texture2D tmp = new Texture2D(w, h, TextureFormat.RGBA32, false, !isSrgb);
            try
            {
                if (flipY) Graphics.Blit(src, rt, new Vector2(1f, -1f), new Vector2(0f, 1f));
                else Graphics.Blit(src, rt);
                RenderTexture.active = rt;
                tmp.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tmp.Apply(false, false);
                string full = Path.GetFullPath(destAssetPath);
                Directory.CreateDirectory(Path.GetDirectoryName(full));
                File.WriteAllBytes(full, tmp.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                Object.DestroyImmediate(tmp);
            }
            AssetDatabase.ImportAsset(destAssetPath, ImportAssetOptions.ForceSynchronousImport);
            ConfigurePngImporter(destAssetPath, isSrgb, mipmaps, wrapMode, uncompressed);
        }

        private static void WritePixelsToPng(Color32[] pixels, int w, int h, string destAssetPath, bool isSrgb, bool mipmaps, TextureWrapMode wrapMode, bool uncompressed)
        {
            Texture2D tmp = new Texture2D(w, h, TextureFormat.RGBA32, false, !isSrgb);
            try
            {
                tmp.SetPixels32(pixels);
                tmp.Apply(false, false);
                string full = Path.GetFullPath(destAssetPath);
                Directory.CreateDirectory(Path.GetDirectoryName(full));
                File.WriteAllBytes(full, tmp.EncodeToPNG());
            }
            finally { Object.DestroyImmediate(tmp); }
            AssetDatabase.ImportAsset(destAssetPath, ImportAssetOptions.ForceSynchronousImport);
            ConfigurePngImporter(destAssetPath, isSrgb, mipmaps, wrapMode, uncompressed);
        }

        private static void ConfigurePngImporter(string assetPath, bool isSrgb, bool mipmaps, TextureWrapMode wrapMode, bool uncompressed)
        {
            TextureImporter imp = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (imp == null) return;
            imp.textureType = TextureImporterType.Default;
            imp.sRGBTexture = isSrgb;
            imp.alphaSource = TextureImporterAlphaSource.FromInput;
            imp.alphaIsTransparency = isSrgb;
            imp.mipmapEnabled = mipmaps;
            imp.wrapMode = wrapMode;
            imp.filterMode = FilterMode.Bilinear;
            imp.anisoLevel = mipmaps ? 4 : 0;
            imp.isReadable = false;
            imp.npotScale = TextureImporterNPOTScale.None;
            imp.textureCompression = uncompressed ? TextureImporterCompression.Uncompressed : TextureImporterCompression.CompressedHQ;
            imp.SaveAndReimport();
        }

        private static Color32[] DecodeUncompressedBgraDdsTopDown(string path, out int width, out int height)
        {
            byte[] bytes = File.ReadAllBytes(path);
            height = BitConverter.ToInt32(bytes, 12);
            width = BitConverter.ToInt32(bytes, 16);
            uint rMask = BitConverter.ToUInt32(bytes, 92);
            uint aMask = BitConverter.ToUInt32(bytes, 104);
            bool isBgra = rMask == 0x00FF0000u;
            int n = width * height;
            Color32[] px = new Color32[n];
            int off = 128;
            for (int i = 0; i < n; i++)
            {
                byte c0 = bytes[off], c1 = bytes[off + 1], c2 = bytes[off + 2];
                byte c3 = aMask != 0 ? bytes[off + 3] : (byte)255;
                off += 4;
                px[i] = isBgra ? new Color32(c2, c1, c0, c3) : new Color32(c0, c1, c2, c3);
            }
            return px;
        }

        private static float MeasureSampledLuma(Texture2D tex, Vector2[] uvs)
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
                double sum = 0; int cnt = 0;
                int step = Math.Max(1, uvs.Length / 1000);
                for (int i = 0; i < uvs.Length; i += step)
                {
                    float u = uvs[i].x - Mathf.Floor(uvs[i].x);
                    float v = uvs[i].y - Mathf.Floor(uvs[i].y);
                    Color32 c = px[Mathf.Clamp(Mathf.FloorToInt(v * h), 0, h - 1) * w + Mathf.Clamp(Mathf.FloorToInt(u * w), 0, w - 1)];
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

        private static void AddBox(
            List<Vector3> verts, List<Vector3> norms, List<Vector4> tans, List<Vector2> uvs, List<Color> cols, List<int> tris,
            Vector3 center, Vector3 size, Rect uvRect, Color col)
        {
            Vector3 h = size * 0.5f;
            Vector3[] p =
            {
                center + new Vector3(-h.x, -h.y,  h.z), center + new Vector3( h.x, -h.y,  h.z),
                center + new Vector3( h.x,  h.y,  h.z), center + new Vector3(-h.x,  h.y,  h.z),
                center + new Vector3(-h.x, -h.y, -h.z), center + new Vector3( h.x, -h.y, -h.z),
                center + new Vector3( h.x,  h.y, -h.z), center + new Vector3(-h.x,  h.y, -h.z)
            };
            AddQuad(verts, norms, tans, uvs, cols, tris, p[0], p[3], p[2], p[1], Vector3.forward, new Vector4(1, 0, 0, 1), uvRect, col);
            AddQuad(verts, norms, tans, uvs, cols, tris, p[5], p[6], p[7], p[4], Vector3.back,    new Vector4(-1, 0, 0, 1), uvRect, col);
            AddQuad(verts, norms, tans, uvs, cols, tris, p[1], p[2], p[6], p[5], Vector3.right,   new Vector4(0, 0, -1, 1), uvRect, col);
            AddQuad(verts, norms, tans, uvs, cols, tris, p[4], p[7], p[3], p[0], Vector3.left,    new Vector4(0, 0, 1, 1), uvRect, col);
            AddQuad(verts, norms, tans, uvs, cols, tris, p[3], p[7], p[6], p[2], Vector3.up,      new Vector4(1, 0, 0, 1), uvRect, col);
        }

        private static void AddQuad(
            List<Vector3> verts, List<Vector3> norms, List<Vector4> tans, List<Vector2> uvs, List<Color> cols, List<int> tris,
            Vector3 v0, Vector3 v1, Vector3 v2, Vector3 v3, Vector3 n, Vector4 tan, Rect uvRect, Color col)
        {
            int b = verts.Count;
            verts.Add(v0); verts.Add(v1); verts.Add(v2); verts.Add(v3);
            norms.Add(n);  norms.Add(n);  norms.Add(n);  norms.Add(n);
            tans.Add(tan); tans.Add(tan); tans.Add(tan); tans.Add(tan);
            uvs.Add(new Vector2(uvRect.xMin, uvRect.yMin)); uvs.Add(new Vector2(uvRect.xMin, uvRect.yMax));
            uvs.Add(new Vector2(uvRect.xMax, uvRect.yMax)); uvs.Add(new Vector2(uvRect.xMax, uvRect.yMin));
            cols.Add(col); cols.Add(col); cols.Add(col); cols.Add(col);
            tris.Add(b); tris.Add(b + 1); tris.Add(b + 2); tris.Add(b); tris.Add(b + 2); tris.Add(b + 3);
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

        private static string ReadDdsFourCC(string path)
        {
            byte[] hdr = new byte[128];
            using (FileStream fs = File.OpenRead(path)) { fs.Read(hdr, 0, 128); }
            return Encoding.ASCII.GetString(hdr, 84, 4).Trim('\0');
        }

        private static string ReadQuoted(string body, string field)
        {
            Match m = Regex.Match(body, @"(?:^|\s)" + Regex.Escape(field) + @"\s*=\s*""([^""]+)""", RegexOptions.CultureInvariant);
            return m.Success ? m.Groups[1].Value : null;
        }

        private static Bounds ComputeBounds(Vector3[] pts)
        {
            Bounds b = new Bounds(pts[0], Vector3.zero);
            for (int i = 1; i < pts.Length; i++) b.Encapsulate(pts[i]);
            return b;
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
                        if (part != null && part.Positions != null && part.Indices != null && part.Indices.Length > 0) parts.Add(part);
                        part = new PdxPart();
                        float[] vals = new float[cnt]; Buffer.BlockCopy(bytes, d, vals, 0, cnt * 4);
                        part.Positions = ToV3(vals);
                    }
                    else if (part != null)
                    {
                        float[] vals = new float[cnt]; Buffer.BlockCopy(bytes, d, vals, 0, cnt * 4);
                        if (key == "n") part.Normals = ToV3(vals);
                        else if (key == "ta") part.Tangents = ToV4(vals);
                        else if (key == "u0") part.Uv0 = ToV2Flipped(vals);
                    }
                    off = d + cnt * 4; continue;
                }
                if (type == 'i' && d + cnt * 4 <= bytes.Length)
                {
                    if (part != null && key == "tri") { part.Indices = new int[cnt]; Buffer.BlockCopy(bytes, d, part.Indices, 0, cnt * 4); }
                    off = d + cnt * 4; continue;
                }
                if (type == 's')
                {
                    int c = d;
                    for (int i = 0; i < cnt && c + 4 <= bytes.Length; i++) { int len = BitConverter.ToInt32(bytes, c); c += 4 + Math.Max(0, len); }
                    off = c; continue;
                }
                off++;
            }
            if (part != null && part.Positions != null && part.Indices != null && part.Indices.Length > 0) parts.Add(part);
            return parts;
        }

        private static Vector3[] ToV3(float[] v) { Vector3[] r = new Vector3[v.Length / 3]; for (int i = 0; i < r.Length; i++) r[i] = new Vector3(v[i * 3], v[i * 3 + 1], v[i * 3 + 2]); return r; }
        private static Vector4[] ToV4(float[] v) { Vector4[] r = new Vector4[v.Length / 4]; for (int i = 0; i < r.Length; i++) r[i] = new Vector4(v[i * 4], v[i * 4 + 1], v[i * 4 + 2], v[i * 4 + 3]); return r; }
        private static Vector2[] ToV2Flipped(float[] v) { Vector2[] r = new Vector2[v.Length / 2]; for (int i = 0; i < r.Length; i++) r[i] = new Vector2(v[i * 2], 1.0f - v[i * 2 + 1]); return r; }
    }
}
#endif
