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
    public static class CK3TabletopBundleBuilder
    {
        // Strictly READ-ONLY source directory
        private const string Ck3SourceGameRoot = @"D:\CK3\Assets\CK3Map\Data\Source\game";

        // Owned output locations
        private const string AssetRoot = "Assets/CK3Tabletop";
        private const string BuildOutputFolder = "Build/Windows";
        private const string BundleFileName = "ck3_tabletop.bundle";
        private const string FinalOutputDir = @"F:\WorldBox New Mod\CK3TabletopMod\ABPackages";
        private const string FinalBundlePath = @"F:\WorldBox New Mod\CK3TabletopMod\ABPackages\ck3_tabletop.bundle";
        private const string FinalMetricsPath = @"F:\WorldBox New Mod\CK3TabletopMod\ABPackages\tabletop_metrics.json";

        // Canonical CK3 map coordinates
        private const float Ck3MapWidth = 9216.0f;
        private const float Ck3MapHeight = 4608.0f;
        private const float Ck3MapPlaneY = 3.92f;
        private static readonly Vector3 Ck3MapCenter = new Vector3(4608.0f, Ck3MapPlaneY, 2304.0f);
        private const float NormalizationScale = 1.0f / Ck3MapWidth; // 1.0 normalized unit = 9216 CK3 units

        private const string ShaderTabletopName = "Custom/CK3TabletopBuiltin";
        private const string ShaderFrameName = "Custom/CK3MapDeskFrame";
        private const string ShaderFlameName = "Custom/CK3CandleFlame";
        private const string ShaderPaperMapName = "Custom/CK3WorldPaperMap";
        private const string ShaderMapNameInkName = "Custom/CK3MapNameInk";
        private const string ShaderTerrain3DName = "Custom/CK3WorldTerrain3D";
        private const string ShaderWater3DName = "Custom/CK3WorldWater3D";
        private const string ShaderNativeProvinceTerrainName = "Custom/CK3NativeProvinceTerrain";

        // Font sources (strictly read-only)
        private const string FontSourceLxgw = @"D:\CK3\Assets\CK3Map\Data\Source\game\fonts\LxgwZhenKai\LXGWZhenKaiGB_alphabet_removed.otf";
        private const string FontSourceFzBeiwei = @"F:\WorldBox New Mod\UnityFontBundleBuilder\Assets\FZbeiwei.ttf";
        private const string FontSourceKingScript = @"D:\CK3\Assets\CK3Map\Data\Source\game\fonts\mapfont\Paradox_King_Script.otf";
        private const string FontSourceFondamento = @"D:\CK3\Assets\CK3Map\Data\Source\game\fonts\Fondamento\Fondamento-Regular.ttf";

        private static Dictionary<string, string> _sourceTextureIndex;

        public static void BuildAll()
        {
            Debug.Log("[CK3Builder] Starting CK3 Tabletop AssetBundle build (v10: + Native 13,269-Province CK3 World Shader)...");
            Debug.Log("[CK3Builder] Active ColorSpace=" + PlayerSettings.colorSpace + " (WorldBox expects Gamma)");

            if (!Directory.Exists(Ck3SourceGameRoot))
                throw new DirectoryNotFoundException("CK3 source directory not found: " + Ck3SourceGameRoot);

            EnsureFolder(AssetRoot);
            EnsureFolder(AssetRoot + "/Shaders");
            EnsureFolder(AssetRoot + "/Textures");
            EnsureFolder(AssetRoot + "/Textures/Env");
            EnsureFolder(AssetRoot + "/Textures/MapFrame");
            EnsureFolder(AssetRoot + "/Textures/Tabletop");
            EnsureFolder(AssetRoot + "/Textures/Terrain3D");
            EnsureFolder(AssetRoot + "/Meshes");
            EnsureFolder(AssetRoot + "/Meshes/TGP");
            EnsureFolder(AssetRoot + "/Meshes/Western");
            EnsureFolder(AssetRoot + "/Materials");
            EnsureFolder(AssetRoot + "/Materials/TGP");
            EnsureFolder(AssetRoot + "/Materials/Western");
            EnsureFolder(AssetRoot + "/Materials/Frame");
            EnsureFolder(AssetRoot + "/Materials/PaperMap");
            EnsureFolder(AssetRoot + "/Materials/MapName");
            EnsureFolder(AssetRoot + "/Materials/Terrain3D");
            EnsureFolder(AssetRoot + "/Fonts");
            EnsureFolder(AssetRoot + "/Prefabs");

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            // Validate all 15 shaders compiled cleanly
            Shader tabletopShader = AssertShader(AssetRoot + "/Shaders/CK3TabletopBuiltin.shader", ShaderTabletopName);
            Shader frameShader = AssertShader(AssetRoot + "/Shaders/CK3MapDeskFrame.shader", ShaderFrameName);
            Shader flameShader = AssertShader(AssetRoot + "/Shaders/CK3CandleFlame.shader", ShaderFlameName);
            Shader paperMapShader = AssertShader(AssetRoot + "/Shaders/CK3WorldPaperMap.shader", ShaderPaperMapName);
            Shader mapNameInkShader = AssertShader(AssetRoot + "/Shaders/CK3MapNameInk.shader", ShaderMapNameInkName);
            Shader terrain3DShader = AssertShader(AssetRoot + "/Shaders/CK3WorldTerrain3D.shader", ShaderTerrain3DName);
            Shader water3DShader = AssertShader(AssetRoot + "/Shaders/CK3WorldWater3D.shader", ShaderWater3DName);
            Shader nativeProvinceTerrainShader = AssertShader(AssetRoot + "/Shaders/CK3NativeProvinceTerrain.shader", ShaderNativeProvinceTerrainName);
            Shader tree3DShader = AssertShader(AssetRoot + "/Shaders/CK3Tree3DBuiltin.shader", CK3NaturalPropsBuilder.ShaderTree3DName);
            Shader cliff3DShader = AssertShader(AssetRoot + "/Shaders/CK3Cliff3DBuiltin.shader", CK3NaturalPropsBuilder.ShaderCliff3DName);
            Shader volcanoLavaShader = AssertShader(AssetRoot + "/Shaders/CK3VolcanoLava3D.shader", CK3NaturalPropsBuilder.ShaderVolcanoLavaName);
            Shader volcanoPlumeShader = AssertShader(AssetRoot + "/Shaders/CK3VolcanoPlume.shader", CK3NaturalPropsBuilder.ShaderVolcanoPlumeName);
            Shader building3DShader = AssertShader(AssetRoot + "/Shaders/CK3Building3DBuiltin.shader", CK3BuildingsBuilder.ShaderBuilding3DName);
            Shader ship3DShader = AssertShader(AssetRoot + "/Shaders/CK3Ship3DBuiltin.shader", CK3ShipsBuilder.ShaderShip3DName);
            Shader warfare3DShader = AssertShader(AssetRoot + "/Shaders/CK3Warfare3DBuiltin.shader", CK3Tier4WarfareBuilder.ShaderWarfare3DName);

            // 1. Environment Cubemap
            string feastPath = Path.Combine(Ck3SourceGameRoot, @"gfx\portraits\environments\feast_01.dds");
            bool feastExists = File.Exists(feastPath);
            string castleEnvSource = Path.Combine(Ck3SourceGameRoot, @"gfx\portraits\environments\castle_interior_01_fire.dds");
            if (!File.Exists(castleEnvSource))
                throw new FileNotFoundException("Missing castle_interior_01_fire.dds", castleEnvSource);

            string envAssetPath = AssetRoot + "/Textures/Env/castle_interior_01_fire.dds";
            Cubemap envCubemap = ImportCubemapDds(castleEnvSource, envAssetPath);
            string tgpCubemapNote = feastExists
                ? "feast_01.dds present and imported"
                : "feast_01.dds missing in d:\\CK3 Source; fell back to castle_interior_01_fire.dds";
            Debug.Log("[CK3Builder] Cubemap ready: " + envAssetPath + " (" + envCubemap.width + "x" + envCubemap.height + ", mips=" + envCubemap.mipmapCount + ", fmt=" + envCubemap.graphicsFormat + ") | TGP note: " + tgpCubemapNote);

            // 2. Map Frame & Parchment Textures
            Texture2D paperTearMask = ImportTexture2DDds(
                Path.Combine(Ck3SourceGameRoot, @"gfx\map\terrain\flat_maps\paper_tear_mask.dds"),
                AssetRoot + "/Textures/MapFrame/paper_tear_mask.dds",
                isSrgb: false, wrapMode: TextureWrapMode.Repeat);
            Texture2D surroundMask = ImportTexture2DDds(
                Path.Combine(Ck3SourceGameRoot, @"gfx\map\surround_map\surround_mask.dds"),
                AssetRoot + "/Textures/MapFrame/surround_mask.dds",
                isSrgb: false, wrapMode: TextureWrapMode.Clamp);
            Texture2D surroundFade = ImportTexture2DDds(
                Path.Combine(Ck3SourceGameRoot, @"gfx\map\surround_map\surround_fade.dds"),
                AssetRoot + "/Textures/MapFrame/surround_fade.dds",
                isSrgb: false, wrapMode: TextureWrapMode.Clamp);
            Texture2D roughOverlay = ImportTexture2DDds(
                Path.Combine(Ck3SourceGameRoot, @"gfx\map\textures\rough_texture_overlay.dds"),
                AssetRoot + "/Textures/MapFrame/rough_texture_overlay.dds",
                isSrgb: true, wrapMode: TextureWrapMode.Repeat);
            Texture2D parchmentDiffuse = ImportTexture2DDds(
                Path.Combine(Ck3SourceGameRoot, @"gfx\models\tabletop\tabletop_parchment_01_diffuse.dds"),
                AssetRoot + "/Textures/MapFrame/tabletop_parchment_01_diffuse.dds",
                isSrgb: true, wrapMode: TextureWrapMode.Repeat);
            Texture2D parchmentNormal = ImportTexture2DDds(
                Path.Combine(Ck3SourceGameRoot, @"gfx\models\tabletop\tabletop_parchment_01_normal.dds"),
                AssetRoot + "/Textures/MapFrame/tabletop_parchment_01_normal.dds",
                isSrgb: false, wrapMode: TextureWrapMode.Repeat);

            // 3. Parse CK3 Environment files
            EnvPreset tgpEnv = ParseEnvironmentFile(
                Path.Combine(Ck3SourceGameRoot, @"gfx\map\environment\environment_tgp_table.txt"),
                defaultSunDir: new Vector3(-3.3f, 2.3f, -1.0f),
                defaultSunColor: Color.HSVToRGB(0.08f, 0.10f, 1.0f),
                defaultSunIntensity: 3.0f,
                defaultIblScale: 1.0f,
                tunedExposure: 1.85f,
                tunedContrast: 1.02f,
                tunedPivot: 0.12f,
                ambientFill: new Color(0.068f, 0.054f, 0.042f, 1.0f));

            EnvPreset westernEnv = ParseEnvironmentFile(
                Path.Combine(Ck3SourceGameRoot, @"gfx\map\environment\environment_western_table.txt"),
                defaultSunDir: new Vector3(-3.3f, 1.3f, -1.0f),
                defaultSunColor: Color.HSVToRGB(0.08f, 0.15f, 1.0f),
                defaultSunIntensity: 5.0f,
                defaultIblScale: 1.0f,
                tunedExposure: 1.50f,
                tunedContrast: 1.08f,
                tunedPivot: 0.12f,
                ambientFill: new Color(0.040f, 0.030f, 0.022f, 1.0f));

            // 4. Parse Map Object Transforms
            Dictionary<string, MapObjectTransform> tgpTransforms = ParseMapTableFile(
                Path.Combine(Ck3SourceGameRoot, @"gfx\map\map_object_data\map_table_tgp.txt"));
            Dictionary<string, MapObjectTransform> westernTransforms = ParseMapTableFile(
                Path.Combine(Ck3SourceGameRoot, @"gfx\map\map_object_data\map_table_western.txt"));

            // 5. Build TGP Prefab & Measure Metrics
            TabletopBuildInfo tgpInfo = BuildTgpPrefab(tabletopShader, envCubemap, tgpEnv, tgpTransforms, tgpCubemapNote);

            // 6. Build Western Prefab & Measure Metrics
            TabletopBuildInfo westernInfo = BuildWesternPrefab(tabletopShader, envCubemap, westernEnv, westernTransforms);

            // 7. Create Frame & Flame Ready-to-Use Materials
            string frameTgpMatPath = AssetRoot + "/Materials/Frame/CK3MapDeskFrame_TGP.mat";
            CreateFrameMaterial(frameTgpMatPath, frameShader, parchmentDiffuse, roughOverlay, paperTearMask, surroundMask, surroundFade,
                paperColor: new Color(0.89f, 0.84f, 0.73f, 1.0f),
                edgeInkColor: new Color(0.28f, 0.19f, 0.11f, 1.0f),
                shadowColor: new Color(0.04f, 0.025f, 0.015f, 0.82f),
                mode: 0.0f, renderQueue: 2950);

            string frameWestMatPath = AssetRoot + "/Materials/Frame/CK3MapDeskFrame_Western.mat";
            CreateFrameMaterial(frameWestMatPath, frameShader, parchmentDiffuse, roughOverlay, paperTearMask, surroundMask, surroundFade,
                paperColor: new Color(0.81f, 0.71f, 0.54f, 1.0f),
                edgeInkColor: new Color(0.24f, 0.15f, 0.08f, 1.0f),
                shadowColor: new Color(0.03f, 0.02f, 0.01f, 0.85f),
                mode: 0.0f, renderQueue: 2950);

            string frameOverlayMatPath = AssetRoot + "/Materials/Frame/CK3MapDeskFrame_Overlay.mat";
            CreateFrameMaterial(frameOverlayMatPath, frameShader, parchmentDiffuse, roughOverlay, paperTearMask, surroundMask, surroundFade,
                paperColor: new Color(0.86f, 0.79f, 0.66f, 1.0f),
                edgeInkColor: new Color(0.24f, 0.16f, 0.09f, 1.0f),
                shadowColor: new Color(0.04f, 0.025f, 0.015f, 0.75f),
                mode: 1.0f, renderQueue: 3050);

            string flameMatPath = AssetRoot + "/Materials/Frame/CK3CandleFlame.mat";
            CreateFlameMaterial(flameMatPath, flameShader);

            // 7b. Phase-2 World Paper Map & Map Name Ink Preset Materials
            string paperMapTgpMatPath = AssetRoot + "/Materials/PaperMap/CK3WorldPaperMap_TGP.mat";
            CreatePaperMapMaterial(paperMapTgpMatPath, paperMapShader, parchmentDiffuse, roughOverlay, paperTearMask,
                style: 0.0f,
                oceanDeep: new Color(0.58f, 0.62f, 0.59f, 1.0f),
                oceanShallow: new Color(0.74f, 0.76f, 0.71f, 1.0f),
                landBase: new Color(0.87f, 0.83f, 0.73f, 1.0f),
                forest: new Color(0.70f, 0.74f, 0.62f, 1.0f),
                desert: new Color(0.86f, 0.79f, 0.64f, 1.0f),
                mountain: new Color(0.54f, 0.53f, 0.48f, 1.0f),
                ink: new Color(0.13f, 0.12f, 0.11f, 1.0f));

            string paperMapWestMatPath = AssetRoot + "/Materials/PaperMap/CK3WorldPaperMap_Western.mat";
            CreatePaperMapMaterial(paperMapWestMatPath, paperMapShader, parchmentDiffuse, roughOverlay, paperTearMask,
                style: 1.0f,
                oceanDeep: new Color(0.56f, 0.49f, 0.39f, 1.0f),
                oceanShallow: new Color(0.72f, 0.65f, 0.53f, 1.0f),
                landBase: new Color(0.84f, 0.76f, 0.61f, 1.0f),
                forest: new Color(0.68f, 0.65f, 0.50f, 1.0f),
                desert: new Color(0.84f, 0.73f, 0.54f, 1.0f),
                mountain: new Color(0.57f, 0.50f, 0.41f, 1.0f),
                ink: new Color(0.20f, 0.14f, 0.09f, 1.0f));

            string mapNameTgpMatPath = AssetRoot + "/Materials/MapName/CK3MapNameInk_TGP.mat";
            CreateMapNameInkMaterial(mapNameTgpMatPath, mapNameInkShader, roughOverlay,
                inkColor: new Color(0.11f, 0.095f, 0.085f, 1.0f),
                outlineColor: new Color(0.92f, 0.87f, 0.76f, 0.88f));

            string mapNameWestMatPath = AssetRoot + "/Materials/MapName/CK3MapNameInk_Western.mat";
            CreateMapNameInkMaterial(mapNameWestMatPath, mapNameInkShader, roughOverlay,
                inkColor: new Color(0.17f, 0.11f, 0.07f, 1.0f),
                outlineColor: new Color(0.88f, 0.80f, 0.65f, 0.88f));

            // 7c. Phase-2 Authentic CK3 & Calligraphic Map Fonts
            string fontLxgwAssetPath = AssetRoot + "/Fonts/LXGWZhenKaiGB_alphabet_removed.otf";
            string fontFzBeiweiAssetPath = AssetRoot + "/Fonts/FZbeiwei.ttf";
            string fontKingScriptAssetPath = AssetRoot + "/Fonts/Paradox_King_Script.otf";
            string fontFondamentoAssetPath = AssetRoot + "/Fonts/Fondamento-Regular.ttf";

            ImportDynamicFont(FontSourceLxgw, fontLxgwAssetPath);
            ImportDynamicFont(FontSourceFzBeiwei, fontFzBeiweiAssetPath);
            ImportDynamicFont(FontSourceKingScript, fontKingScriptAssetPath);
            ImportDynamicFont(FontSourceFondamento, fontFondamentoAssetPath);

            // 7d. Phase-3 Authentic CK3 Terrain Detail & Water Textures + Preset Materials
            Texture2D tPlainsDiff = ImportTexture2DDds(Path.Combine(Ck3SourceGameRoot, @"gfx\map\terrain\plains_01_diffuse.dds"), AssetRoot + "/Textures/Terrain3D/plains_01_diffuse.dds", isSrgb: true, wrapMode: TextureWrapMode.Repeat);
            Texture2D tPlainsNorm = ImportTexture2DDds(Path.Combine(Ck3SourceGameRoot, @"gfx\map\terrain\plains_01_normal.dds"), AssetRoot + "/Textures/Terrain3D/plains_01_normal.dds", isSrgb: false, wrapMode: TextureWrapMode.Repeat);
            Texture2D tForestDiff = ImportTexture2DDds(Path.Combine(Ck3SourceGameRoot, @"gfx\map\terrain\forest_leaf_01_diffuse.dds"), AssetRoot + "/Textures/Terrain3D/forest_leaf_01_diffuse.dds", isSrgb: true, wrapMode: TextureWrapMode.Repeat);
            Texture2D tForestNorm = ImportTexture2DDds(Path.Combine(Ck3SourceGameRoot, @"gfx\map\terrain\forest_leaf_01_normal.dds"), AssetRoot + "/Textures/Terrain3D/forest_leaf_01_normal.dds", isSrgb: false, wrapMode: TextureWrapMode.Repeat);
            Texture2D tBeachDiff  = ImportTexture2DDds(Path.Combine(Ck3SourceGameRoot, @"gfx\map\terrain\beach_02_diffuse.dds"), AssetRoot + "/Textures/Terrain3D/beach_02_diffuse.dds", isSrgb: true, wrapMode: TextureWrapMode.Repeat);
            Texture2D tBeachNorm  = ImportTexture2DDds(Path.Combine(Ck3SourceGameRoot, @"gfx\map\terrain\beach_02_normal.dds"), AssetRoot + "/Textures/Terrain3D/beach_02_normal.dds", isSrgb: false, wrapMode: TextureWrapMode.Repeat);
            Texture2D tCliffDiff  = ImportTexture2DDds(Path.Combine(Ck3SourceGameRoot, @"gfx\map\terrain\coastline_cliff_grey_diffuse.dds"), AssetRoot + "/Textures/Terrain3D/coastline_cliff_grey_diffuse.dds", isSrgb: true, wrapMode: TextureWrapMode.Repeat);
            Texture2D tCliffNorm  = ImportTexture2DDds(Path.Combine(Ck3SourceGameRoot, @"gfx\map\terrain\coastline_cliff_grey_normal.dds"), AssetRoot + "/Textures/Terrain3D/coastline_cliff_grey_normal.dds", isSrgb: false, wrapMode: TextureWrapMode.Repeat);
            Texture2D tSnowDiff   = ImportTexture2DDds(Path.Combine(Ck3SourceGameRoot, @"gfx\map\terrain\snow_diffuse.dds"), AssetRoot + "/Textures/Terrain3D/snow_diffuse.dds", isSrgb: true, wrapMode: TextureWrapMode.Repeat);
            Texture2D tSnowNorm   = ImportTexture2DDds(Path.Combine(Ck3SourceGameRoot, @"gfx\map\terrain\snow_normal.dds"), AssetRoot + "/Textures/Terrain3D/snow_normal.dds", isSrgb: false, wrapMode: TextureWrapMode.Repeat);
            Texture2D wAmbientNorm = ImportTexture2DDds(Path.Combine(Ck3SourceGameRoot, @"gfx\map\water\ambient_normal.dds"), AssetRoot + "/Textures/Terrain3D/ambient_normal.dds", isSrgb: false, wrapMode: TextureWrapMode.Repeat);
            Texture2D wFlowNorm    = ImportTexture2DDds(Path.Combine(Ck3SourceGameRoot, @"gfx\map\water\flow_normal.dds"), AssetRoot + "/Textures/Terrain3D/flow_normal.dds", isSrgb: false, wrapMode: TextureWrapMode.Repeat);
            Texture2D wFoamTex     = ImportTexture2DDds(Path.Combine(Ck3SourceGameRoot, @"gfx\map\water\foam.dds"), AssetRoot + "/Textures/Terrain3D/foam.dds", isSrgb: false, wrapMode: TextureWrapMode.Repeat);

            string terrain3DTgpMatPath = AssetRoot + "/Materials/Terrain3D/CK3WorldTerrain3D_TGP.mat";
            CreateTerrain3DMaterial(terrain3DTgpMatPath, terrain3DShader,
                tPlainsDiff, tPlainsNorm, tForestDiff, tForestNorm, tBeachDiff, tBeachNorm, tCliffDiff, tCliffNorm, tSnowDiff, tSnowNorm, roughOverlay,
                wAmbientNorm, wFlowNorm, wFoamTex, envCubemap,
                waterShallow: new Color(0.16f, 0.45f, 0.53f, 1.0f),
                waterDeep: new Color(0.055f, 0.155f, 0.245f, 1.0f),
                waterSkyReflect: new Color(0.46f, 0.56f, 0.64f, 1.0f),
                waterSunIntensity: 2.4f,
                sunDir: new Vector3(-2.8f, 1.2f, -2.6f),
                sunColor: new Color(1.0f, 0.94f, 0.87f, 1.0f),
                sunIntensity: 3.1f,
                skyAmbient: new Color(0.36f, 0.42f, 0.46f, 1.0f),
                groundAmbient: new Color(0.15f, 0.13f, 0.11f, 1.0f),
                exposure: 1.38f,
                skirtColor: new Color(0.21f, 0.17f, 0.14f, 1.0f));

            string terrain3DWestMatPath = AssetRoot + "/Materials/Terrain3D/CK3WorldTerrain3D_Western.mat";
            CreateTerrain3DMaterial(terrain3DWestMatPath, terrain3DShader,
                tPlainsDiff, tPlainsNorm, tForestDiff, tForestNorm, tBeachDiff, tBeachNorm, tCliffDiff, tCliffNorm, tSnowDiff, tSnowNorm, roughOverlay,
                wAmbientNorm, wFlowNorm, wFoamTex, envCubemap,
                waterShallow: new Color(0.17f, 0.46f, 0.55f, 1.0f),
                waterDeep: new Color(0.045f, 0.145f, 0.255f, 1.0f),
                waterSkyReflect: new Color(0.48f, 0.59f, 0.72f, 1.0f),
                waterSunIntensity: 2.6f,
                sunDir: new Vector3(-3.0f, 0.9f, -2.2f),
                sunColor: new Color(1.0f, 0.92f, 0.83f, 1.0f),
                sunIntensity: 3.4f,
                skyAmbient: new Color(0.34f, 0.40f, 0.49f, 1.0f),
                groundAmbient: new Color(0.14f, 0.11f, 0.09f, 1.0f),
                exposure: 1.32f,
                skirtColor: new Color(0.19f, 0.15f, 0.12f, 1.0f));

            string water3DTgpMatPath = AssetRoot + "/Materials/Terrain3D/CK3WorldWater3D_TGP.mat";
            CreateWater3DMaterial(water3DTgpMatPath, water3DShader, wAmbientNorm, wFlowNorm, wFoamTex, envCubemap,
                shallowColor: new Color(0.16f, 0.45f, 0.53f, 1.0f),
                deepColor: new Color(0.055f, 0.155f, 0.245f, 1.0f),
                skyReflect: new Color(0.46f, 0.56f, 0.64f, 1.0f),
                sunDir: new Vector3(-2.8f, 1.2f, -2.6f),
                sunColor: new Color(1.0f, 0.94f, 0.85f, 1.0f),
                sunIntensity: 2.4f,
                exposure: 1.35f);

            string water3DWestMatPath = AssetRoot + "/Materials/Terrain3D/CK3WorldWater3D_Western.mat";
            CreateWater3DMaterial(water3DWestMatPath, water3DShader, wAmbientNorm, wFlowNorm, wFoamTex, envCubemap,
                shallowColor: new Color(0.17f, 0.46f, 0.55f, 1.0f),
                deepColor: new Color(0.045f, 0.145f, 0.255f, 1.0f),
                skyReflect: new Color(0.48f, 0.59f, 0.72f, 1.0f),
                sunDir: new Vector3(-3.0f, 0.9f, -2.2f),
                sunColor: new Color(1.0f, 0.91f, 0.80f, 1.0f),
                sunIntensity: 2.6f,
                exposure: 1.32f);

            string nativeProvinceTerrainMatPath = AssetRoot + "/Materials/Terrain3D/CK3NativeProvinceTerrain.mat";
            CreateNativeProvinceTerrainMaterial(
                nativeProvinceTerrainMatPath,
                nativeProvinceTerrainShader,
                paperTearMask,
                tPlainsDiff,
                roughOverlay,
                wAmbientNorm,
                wFlowNorm,
                wFoamTex,
                envCubemap);

            // 7e. Phase-4 Authentic CK3 3D Natural Models (7 Trees, 4 Cliffs, Sculpted 3D Erupting Volcano)
            NaturalPropsBuildResult naturalProps = CK3NaturalPropsBuilder.BuildAll(
                tree3DShader,
                cliff3DShader,
                volcanoLavaShader,
                volcanoPlumeShader,
                tSnowDiff,
                tSnowNorm,
                roughOverlay,
                envCubemap);

            // 7f. Phase-4+ Authentic CK3 3D Buildings (8 Real CK3 Holdings + 5 Custom Sculpted Buildings + 3D Bonfire Prefab)
            BuildingsBuildResult buildingsResult = CK3BuildingsBuilder.BuildAll(building3DShader, flameShader, envCubemap);

            // 7g. Tier 1 Assets (Plan A CloudShadow + SnowMask + 41 M1 Crown/Gov/Frame/MapMode/Admin/Action UI Icons)
            Tier1AssetsBuildResult tier1Result = CK3Tier1AssetsBuilder.BuildAll();

            // 7h. Tier 2 Plan B Cultural 3D Ships (7 Rigid CK3 Ships: bow +X, deck -Z, waterline Z=0, length=1.0)
            ShipsBuildResult shipsResult = CK3ShipsBuilder.BuildAll(ship3DShader, envCubemap);

            // 7i. Tier 3 Plan C Cultural Buildings (14) + Functional/Walls (6) + 8 World Wonders = 28 Prefabs
            Tier3BuildingsBuildResult tier3Result = CK3Tier3BuildingsBuilder.BuildAll(
                building3DShader,
                envCubemap,
                buildingsResult.CustomDiff,
                buildingsResult.CustomNorm,
                buildingsResult.CustomProps);

            // 7j. Tier 4 Plan D Warfare (2 Banners + March Arrow + 8 Siege Engines + 5 VFX/Paper Deco + 12 Ruler HUD Icons)
            Tier4BuildResult tier4Result = CK3Tier4WarfareBuilder.BuildAll(warfare3DShader, envCubemap);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            // 8. Assign explicit AssetBundle labels (all dependencies are auto-included by BuildPipeline)
            List<string> explicitBundleAssetList = new List<string>
            {
                tgpInfo.PrefabAssetPath,
                westernInfo.PrefabAssetPath,
                AssetRoot + "/Shaders/CK3TabletopBuiltin.shader",
                AssetRoot + "/Shaders/CK3MapDeskFrame.shader",
                AssetRoot + "/Shaders/CK3CandleFlame.shader",
                AssetRoot + "/Shaders/CK3WorldPaperMap.shader",
                AssetRoot + "/Shaders/CK3MapNameInk.shader",
                AssetRoot + "/Shaders/CK3WorldTerrain3D.shader",
                AssetRoot + "/Shaders/CK3WorldWater3D.shader",
                AssetRoot + "/Shaders/CK3NativeProvinceTerrain.shader",
                frameTgpMatPath,
                frameWestMatPath,
                frameOverlayMatPath,
                flameMatPath,
                paperMapTgpMatPath,
                paperMapWestMatPath,
                mapNameTgpMatPath,
                mapNameWestMatPath,
                terrain3DTgpMatPath,
                terrain3DWestMatPath,
                water3DTgpMatPath,
                water3DWestMatPath,
                nativeProvinceTerrainMatPath,
                envAssetPath,
                AssetRoot + "/Textures/MapFrame/paper_tear_mask.dds",
                AssetRoot + "/Textures/MapFrame/surround_mask.dds",
                AssetRoot + "/Textures/MapFrame/surround_fade.dds",
                AssetRoot + "/Textures/MapFrame/rough_texture_overlay.dds",
                AssetRoot + "/Textures/MapFrame/tabletop_parchment_01_diffuse.dds",
                AssetRoot + "/Textures/MapFrame/tabletop_parchment_01_normal.dds",
                fontLxgwAssetPath,
                fontFzBeiweiAssetPath,
                fontKingScriptAssetPath,
                fontFondamentoAssetPath
            };
            explicitBundleAssetList.AddRange(naturalProps.ExplicitBundleAssets);
            explicitBundleAssetList.AddRange(buildingsResult.ExplicitBundleAssets);
            explicitBundleAssetList.AddRange(tier1Result.ExplicitBundleAssets);
            explicitBundleAssetList.AddRange(shipsResult.ExplicitBundleAssets);
            explicitBundleAssetList.AddRange(tier3Result.ExplicitBundleAssets);
            explicitBundleAssetList.AddRange(tier4Result.ExplicitBundleAssets);
            string[] explicitBundleAssets = explicitBundleAssetList.ToArray();

            // Clear old bundle names across all assets first
            foreach (string existing in AssetDatabase.GetAllAssetBundleNames())
                AssetDatabase.RemoveAssetBundleName(existing, true);

            AssetBundleBuild[] builds = new AssetBundleBuild[1];
            builds[0] = new AssetBundleBuild
            {
                assetBundleName = BundleFileName,
                assetNames = explicitBundleAssets
            };

            Directory.CreateDirectory(BuildOutputFolder);
            AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(
                BuildOutputFolder,
                builds,
                BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle,
                BuildTarget.StandaloneWindows64);

            if (manifest == null)
                throw new InvalidOperationException("BuildPipeline.BuildAssetBundles returned null manifest!");

            string builtBundlePath = Path.GetFullPath(Path.Combine(BuildOutputFolder, BundleFileName));
            if (!File.Exists(builtBundlePath))
                throw new FileNotFoundException("Built bundle file missing!", builtBundlePath);

            Directory.CreateDirectory(FinalOutputDir);
            File.Copy(builtBundlePath, FinalBundlePath, true);
            long bundleBytes = new FileInfo(FinalBundlePath).Length;
            Debug.Log("[CK3Builder] Bundle built & copied to: " + FinalBundlePath + " (" + (bundleBytes / (1024.0 * 1024.0)).ToString("F2", CultureInfo.InvariantCulture) + " MB)");

            // 9. Verify built bundle immediately & collect empirical font glyph metrics
            List<FontVerifyInfo> fontResults = VerifyBundleAndCollectFonts(tier1Result, tier3Result, tier4Result);

            // 10. Write tabletop_metrics.json (schemaVersion 10: + Native 13,269-Province CK3 World Shader)
            WriteMetricsJson(FinalMetricsPath, tgpInfo, westernInfo, explicitBundleAssets, bundleBytes, fontResults, naturalProps, buildingsResult, tier1Result, shipsResult, tier3Result, tier4Result);
            Debug.Log("[CK3Builder] Metrics written to: " + FinalMetricsPath);
        }

        public static void VerifyBundle()
        {
            VerifyBundleAndCollectFonts(null, null, null);
        }

        private static List<FontVerifyInfo> VerifyBundleAndCollectFonts(Tier1AssetsBuildResult tier1Result, Tier3BuildingsBuildResult tier3Result, Tier4BuildResult tier4Result)
        {
            if (!File.Exists(FinalBundlePath))
                throw new FileNotFoundException("Bundle not found for verification: " + FinalBundlePath);

            AssetBundle.UnloadAllAssetBundles(true);
            AssetBundle bundle = AssetBundle.LoadFromFile(FinalBundlePath);
            if (bundle == null)
                throw new InvalidOperationException("AssetBundle.LoadFromFile returned null: " + FinalBundlePath);

            List<FontVerifyInfo> fontResults = new List<FontVerifyInfo>();
            try
            {
                string[] allNames = bundle.GetAllAssetNames();
                Debug.Log("[CK3Verify] Bundle loaded OK. Explicit asset count=" + allNames.Length);
                foreach (string name in allNames)
                    Debug.Log("[CK3Verify]   Asset: " + name);

                // Verify all 8 core shaders (+ 7 sub-builder shaders = 15 total)
                VerifyShaderInBundle(bundle, (AssetRoot + "/Shaders/CK3TabletopBuiltin.shader").ToLowerInvariant(), ShaderTabletopName);
                VerifyShaderInBundle(bundle, (AssetRoot + "/Shaders/CK3MapDeskFrame.shader").ToLowerInvariant(), ShaderFrameName);
                VerifyShaderInBundle(bundle, (AssetRoot + "/Shaders/CK3CandleFlame.shader").ToLowerInvariant(), ShaderFlameName);
                VerifyShaderInBundle(bundle, (AssetRoot + "/Shaders/CK3WorldPaperMap.shader").ToLowerInvariant(), ShaderPaperMapName);
                VerifyShaderInBundle(bundle, (AssetRoot + "/Shaders/CK3MapNameInk.shader").ToLowerInvariant(), ShaderMapNameInkName);
                VerifyShaderInBundle(bundle, (AssetRoot + "/Shaders/CK3WorldTerrain3D.shader").ToLowerInvariant(), ShaderTerrain3DName);
                VerifyShaderInBundle(bundle, (AssetRoot + "/Shaders/CK3WorldWater3D.shader").ToLowerInvariant(), ShaderWater3DName);
                VerifyShaderInBundle(bundle, (AssetRoot + "/Shaders/CK3NativeProvinceTerrain.shader").ToLowerInvariant(), ShaderNativeProvinceTerrainName);

                // Verify Cubemap
                Cubemap cube = bundle.LoadAsset<Cubemap>((AssetRoot + "/Textures/Env/castle_interior_01_fire.dds").ToLowerInvariant());
                if (cube == null || cube.width <= 0)
                    throw new InvalidOperationException("Cubemap failed to load from bundle!");
                Debug.Log("[CK3Verify] Cubemap OK: " + cube.name + " " + cube.width + "x" + cube.height + " fmt=" + cube.graphicsFormat + " mips=" + cube.mipmapCount);

                // Verify MapFrame textures & all 12 helper/preset materials
                VerifyTextureInBundle(bundle, (AssetRoot + "/Textures/MapFrame/paper_tear_mask.dds").ToLowerInvariant());
                VerifyTextureInBundle(bundle, (AssetRoot + "/Textures/MapFrame/surround_mask.dds").ToLowerInvariant());
                VerifyTextureInBundle(bundle, (AssetRoot + "/Textures/MapFrame/surround_fade.dds").ToLowerInvariant());
                VerifyTextureInBundle(bundle, (AssetRoot + "/Textures/MapFrame/rough_texture_overlay.dds").ToLowerInvariant());
                VerifyTextureInBundle(bundle, (AssetRoot + "/Textures/MapFrame/tabletop_parchment_01_diffuse.dds").ToLowerInvariant());
                VerifyTextureInBundle(bundle, (AssetRoot + "/Textures/MapFrame/tabletop_parchment_01_normal.dds").ToLowerInvariant());
                VerifyMaterialInBundle(bundle, (AssetRoot + "/Materials/Frame/CK3MapDeskFrame_TGP.mat").ToLowerInvariant(), ShaderFrameName);
                VerifyMaterialInBundle(bundle, (AssetRoot + "/Materials/Frame/CK3MapDeskFrame_Western.mat").ToLowerInvariant(), ShaderFrameName);
                VerifyMaterialInBundle(bundle, (AssetRoot + "/Materials/Frame/CK3MapDeskFrame_Overlay.mat").ToLowerInvariant(), ShaderFrameName);
                VerifyMaterialInBundle(bundle, (AssetRoot + "/Materials/Frame/CK3CandleFlame.mat").ToLowerInvariant(), ShaderFlameName);
                VerifyMaterialInBundle(bundle, (AssetRoot + "/Materials/PaperMap/CK3WorldPaperMap_TGP.mat").ToLowerInvariant(), ShaderPaperMapName);
                VerifyMaterialInBundle(bundle, (AssetRoot + "/Materials/PaperMap/CK3WorldPaperMap_Western.mat").ToLowerInvariant(), ShaderPaperMapName);
                VerifyMaterialInBundle(bundle, (AssetRoot + "/Materials/MapName/CK3MapNameInk_TGP.mat").ToLowerInvariant(), ShaderMapNameInkName);
                VerifyMaterialInBundle(bundle, (AssetRoot + "/Materials/MapName/CK3MapNameInk_Western.mat").ToLowerInvariant(), ShaderMapNameInkName);

                VerifyTerrain3DMaterialInBundle(bundle, (AssetRoot + "/Materials/Terrain3D/CK3WorldTerrain3D_TGP.mat").ToLowerInvariant());
                VerifyTerrain3DMaterialInBundle(bundle, (AssetRoot + "/Materials/Terrain3D/CK3WorldTerrain3D_Western.mat").ToLowerInvariant());
                VerifyWater3DMaterialInBundle(bundle, (AssetRoot + "/Materials/Terrain3D/CK3WorldWater3D_TGP.mat").ToLowerInvariant());
                VerifyWater3DMaterialInBundle(bundle, (AssetRoot + "/Materials/Terrain3D/CK3WorldWater3D_Western.mat").ToLowerInvariant());
                VerifyNativeProvinceTerrainMaterialInBundle(bundle, (AssetRoot + "/Materials/Terrain3D/CK3NativeProvinceTerrain.mat").ToLowerInvariant());

                // Verify all 4 fonts with real RequestCharactersInTexture("大汉帝国 Empire 123", 48) + GetCharacterInfo
                fontResults.Add(VerifyFontInBundle(bundle, (AssetRoot + "/Fonts/LXGWZhenKaiGB_alphabet_removed.otf").ToLowerInvariant(), "cjk_lxgw"));
                fontResults.Add(VerifyFontInBundle(bundle, (AssetRoot + "/Fonts/FZbeiwei.ttf").ToLowerInvariant(), "cjk_fzbeiwei"));
                fontResults.Add(VerifyFontInBundle(bundle, (AssetRoot + "/Fonts/Paradox_King_Script.otf").ToLowerInvariant(), "latin_king_script"));
                fontResults.Add(VerifyFontInBundle(bundle, (AssetRoot + "/Fonts/Fondamento-Regular.ttf").ToLowerInvariant(), "latin_fondamento"));

                bool anyCjkUsable = fontResults.Any(f => f.UsableForCjk);
                bool anyLatinUsable = fontResults.Any(f => f.UsableForLatin);
                if (!anyCjkUsable)
                    throw new InvalidOperationException("No bundled font materialized CJK glyphs!");
                if (!anyLatinUsable)
                    throw new InvalidOperationException("No bundled font materialized Latin glyphs!");

                // Verify Prefabs deeply
                VerifyPrefabInBundle(bundle, (AssetRoot + "/Prefabs/CK3Tabletop_TGP.prefab").ToLowerInvariant(), expectedRenderers: 2, expectedLocators: 0);
                VerifyPrefabInBundle(bundle, (AssetRoot + "/Prefabs/CK3Tabletop_Western.prefab").ToLowerInvariant(), expectedRenderers: 4, expectedLocators: 6);

                // Verify Phase-4 Natural Props (4 shaders, 7 trees, 4 cliffs, sculpted 3D volcano prefab)
                CK3NaturalPropsBuilder.VerifyInBundle(bundle);

                // Verify Phase-4+ 3D Buildings (1 shader, 8 CK3 holdings + 5 custom sculpted buildings)
                CK3BuildingsBuilder.VerifyInBundle(bundle);

                // Verify Tier 1 Plan A Atmosphere Textures & 41 M1 UI Icons
                if (tier1Result != null)
                    CK3Tier1AssetsBuilder.VerifyInBundle(bundle, tier1Result);

                // Verify Tier 2 Plan B Cultural 3D Ships (1 shader + 7 prefabs)
                CK3ShipsBuilder.VerifyInBundle(bundle);

                // Verify Tier 3 Plan C 28 Cultural Buildings, Functional/Walls & Wonders
                if (tier3Result != null)
                    CK3Tier3BuildingsBuilder.VerifyInBundle(bundle, tier3Result);

                // Verify Tier 4 Plan D/F Warfare Prefabs, VFX/Paper Deco & 12 Ruler HUD Icons
                if (tier4Result != null)
                    CK3Tier4WarfareBuilder.VerifyInBundle(bundle, tier4Result);

                Debug.Log("[CK3Verify] CK3_BUNDLE_VERIFY_OK");
                return fontResults;
            }
            finally
            {
                bundle.Unload(true);
            }
        }

        private static FontVerifyInfo VerifyFontInBundle(AssetBundle bundle, string assetPath, string id)
        {
            Font font = bundle.LoadAsset<Font>(assetPath);
            if (font == null)
                throw new InvalidOperationException("Font failed to load from bundle: " + assetPath);
            if (font.material == null)
                throw new InvalidOperationException("Font has null material in bundle: " + assetPath);

            const string testString = "\u5927\u6c49\u5e1d\u56fd Empire 123"; // "大汉帝国 Empire 123"
            const string cjkChars = "\u5927\u6c49\u5e1d\u56fd";
            const string latinChars = "Empire123";

            font.RequestCharactersInTexture(testString, 48, FontStyle.Normal);

            int cjkOk = 0;
            int latinOk = 0;
            int sampleCjkW = 0, sampleCjkH = 0;
            int sampleLatW = 0, sampleLatH = 0;

            foreach (char c in cjkChars)
            {
                if (font.HasCharacter(c) &&
                    font.GetCharacterInfo(c, out CharacterInfo ci, 48, FontStyle.Normal) &&
                    ci.glyphWidth > 0 && ci.glyphHeight > 0)
                {
                    cjkOk++;
                    if (sampleCjkW == 0) { sampleCjkW = ci.glyphWidth; sampleCjkH = ci.glyphHeight; }
                }
            }

            foreach (char c in latinChars)
            {
                if (font.HasCharacter(c) &&
                    font.GetCharacterInfo(c, out CharacterInfo ci, 48, FontStyle.Normal) &&
                    ci.glyphWidth > 0 && ci.glyphHeight > 0)
                {
                    latinOk++;
                    if (sampleLatW == 0) { sampleLatW = ci.glyphWidth; sampleLatH = ci.glyphHeight; }
                }
            }

            Texture atlas = font.material.mainTexture;
            string atlasInfo = atlas != null ? (atlas.width + "x" + atlas.height) : "null";
            FontVerifyInfo res = new FontVerifyInfo
            {
                Id = id,
                FontName = font.name,
                AssetPath = assetPath,
                CjkMatched = cjkOk,
                CjkTotal = cjkChars.Length,
                LatinMatched = latinOk,
                LatinTotal = latinChars.Length,
                SampleCjkWidth = sampleCjkW,
                SampleCjkHeight = sampleCjkH,
                SampleLatinWidth = sampleLatW,
                SampleLatinHeight = sampleLatH,
                AtlasSize = atlasInfo,
                UsableForCjk = cjkOk == cjkChars.Length,
                UsableForLatin = latinOk == latinChars.Length
            };

            Debug.Log("[CK3Verify] Font " + id + " (" + font.name + "): CJK=" + cjkOk + "/" + cjkChars.Length +
                      " (" + sampleCjkW + "x" + sampleCjkH + ") Latin=" + latinOk + "/" + latinChars.Length +
                      " (" + sampleLatW + "x" + sampleLatH + ") atlas=" + atlasInfo +
                      " usableCJK=" + res.UsableForCjk + " usableLatin=" + res.UsableForLatin);
            return res;
        }

        private static void VerifyShaderInBundle(AssetBundle bundle, string path, string expectedName)
        {
            Shader s = bundle.LoadAsset<Shader>(path);
            if (s == null)
                throw new InvalidOperationException("Shader missing in bundle: " + path);
            if (s.name != expectedName)
                throw new InvalidOperationException("Shader name mismatch: got " + s.name + " expected " + expectedName);
            if (!s.isSupported)
                throw new InvalidOperationException("Shader is NOT supported on current graphics device: " + s.name);
            Debug.Log("[CK3Verify] Shader OK: " + s.name + " supported=" + s.isSupported + " passes=" + s.passCount);
        }

        private static void VerifyTextureInBundle(AssetBundle bundle, string path)
        {
            Texture2D t = bundle.LoadAsset<Texture2D>(path);
            if (t == null || t.width <= 0 || t.height <= 0)
                throw new InvalidOperationException("Texture2D failed to load from bundle: " + path);
            Debug.Log("[CK3Verify] Texture OK: " + t.name + " " + t.width + "x" + t.height + " fmt=" + t.graphicsFormat + " mips=" + t.mipmapCount);
        }

        private static void VerifyMaterialInBundle(AssetBundle bundle, string path, string expectedShader)
        {
            Material m = bundle.LoadAsset<Material>(path);
            if (m == null || m.shader == null || m.shader.name != expectedShader || !m.shader.isSupported)
                throw new InvalidOperationException("Material invalid in bundle: " + path);
            Debug.Log("[CK3Verify] Helper Material OK: " + m.name + " shader=" + m.shader.name + " queue=" + m.renderQueue);
        }

        private static void VerifyTerrain3DMaterialInBundle(AssetBundle bundle, string path)
        {
            Material m = bundle.LoadAsset<Material>(path);
            if (m == null || m.shader == null || m.shader.name != ShaderTerrain3DName || !m.shader.isSupported)
                throw new InvalidOperationException("Terrain3D material invalid: " + path);
            string[] reqTex = { "_PlainsTex", "_PlainsNormal", "_ForestTex", "_ForestNormal", "_BeachTex", "_BeachNormal", "_CliffTex", "_CliffNormal", "_SnowTex", "_SnowNormal", "_RoughOverlayTex", "_WaterAmbientNormalTex", "_WaterFlowNormalTex", "_WaterFoamTex", "_CK3EnvMap" };
            foreach (string prop in reqTex)
            {
                Texture t = m.GetTexture(prop);
                if (t == null || t.width <= 0)
                    throw new InvalidOperationException("Terrain3D material " + m.name + " missing texture " + prop);
            }
            Debug.Log("[CK3Verify] Terrain3D Material OK: " + m.name + " queue=" + m.renderQueue + " (15 textures bound incl. unified water)");
        }

        private static void VerifyWater3DMaterialInBundle(AssetBundle bundle, string path)
        {
            Material m = bundle.LoadAsset<Material>(path);
            if (m == null || m.shader == null || m.shader.name != ShaderWater3DName || !m.shader.isSupported)
                throw new InvalidOperationException("Water3D material invalid: " + path);
            string[] reqTex = { "_AmbientNormalTex", "_FlowNormalTex", "_FoamTex", "_CK3EnvMap" };
            foreach (string prop in reqTex)
            {
                Texture t = m.GetTexture(prop);
                if (t == null || t.width <= 0)
                    throw new InvalidOperationException("Water3D material " + m.name + " missing texture " + prop);
            }
            Debug.Log("[CK3Verify] Water3D Material OK: " + m.name + " queue=" + m.renderQueue + " (4 textures bound)");
        }

        private static void VerifyNativeProvinceTerrainMaterialInBundle(AssetBundle bundle, string path)
        {
            Material m = bundle.LoadAsset<Material>(path);
            if (m == null || m.shader == null || m.shader.name != ShaderNativeProvinceTerrainName || !m.shader.isSupported)
                throw new InvalidOperationException("NativeProvinceTerrain material invalid: " + path);
            Material byShort = bundle.LoadAsset<Material>("CK3NativeProvinceTerrain");
            if (byShort == null || byShort.shader == null || byShort.shader.name != ShaderNativeProvinceTerrainName)
                throw new InvalidOperationException("NativeProvinceTerrain failed short-name LoadAsset<Material>('CK3NativeProvinceTerrain')");
            string[] reqTex = { "_PaperTearMask", "_PlainsTex", "_RoughOverlayTex", "_WaterAmbientNormalTex", "_WaterFlowNormalTex", "_WaterFoamTex", "_CK3EnvMap" };
            foreach (string prop in reqTex)
            {
                Texture t = m.GetTexture(prop);
                if (t == null || t.width <= 0)
                    throw new InvalidOperationException("NativeProvinceTerrain material " + m.name + " missing texture " + prop);
            }
            Debug.Log("[CK3Verify] NativeProvinceTerrain Material OK: " + m.name + " shader=" + m.shader.name + " queue=" + m.renderQueue + " (7 shared CK3 textures pre-bound)");
        }

        private static void VerifyPrefabInBundle(AssetBundle bundle, string path, int expectedRenderers, int expectedLocators)
        {
            GameObject prefab = bundle.LoadAsset<GameObject>(path);
            if (prefab == null)
                throw new InvalidOperationException("Prefab failed to load from bundle: " + path);

            MeshRenderer[] renderers = prefab.GetComponentsInChildren<MeshRenderer>(true);
            if (renderers.Length != expectedRenderers)
                throw new InvalidOperationException("Prefab " + prefab.name + " renderer count mismatch: got " + renderers.Length + " expected " + expectedRenderers);

            int totalVerts = 0;
            int totalTris = 0;
            int totalMats = 0;

            foreach (MeshRenderer mr in renderers)
            {
                MeshFilter mf = mr.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null || mf.sharedMesh.vertexCount == 0)
                    throw new InvalidOperationException("Prefab " + prefab.name + " child " + mr.name + " has null/empty mesh!");

                Mesh mesh = mf.sharedMesh;
                totalVerts += mesh.vertexCount;
                Material[] mats = mr.sharedMaterials;
                if (mats == null || mats.Length != mesh.subMeshCount)
                    throw new InvalidOperationException("Prefab " + prefab.name + " child " + mr.name + " material/subMesh mismatch!");

                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    totalTris += (int)(mesh.GetIndexCount(s) / 3);
                    Material mat = mats[s];
                    if (mat == null)
                        throw new InvalidOperationException("Null material on " + prefab.name + "/" + mr.name + " subMesh " + s);
                    if (mat.shader == null || !mat.shader.isSupported || mat.shader.name == "Hidden/InternalErrorShader")
                        throw new InvalidOperationException("Broken/pink shader on " + mat.name + ": " + (mat.shader ? mat.shader.name : "null"));

                    Texture baseMap = mat.GetTexture("_BaseMap");
                    if (baseMap == null || baseMap.width <= 0)
                        throw new InvalidOperationException("Missing _BaseMap on material: " + mat.name);

                    Texture envMap = mat.GetTexture("_CK3EnvMap");
                    if (envMap == null)
                        throw new InvalidOperationException("Missing _CK3EnvMap on material: " + mat.name);

                    if (mat.GetFloat("_UseNormalMap") > 0.5f && mat.GetTexture("_NormalMap") == null)
                        throw new InvalidOperationException("_UseNormalMap enabled but _NormalMap is null on: " + mat.name);
                    if (mat.GetFloat("_UsePropertiesMap") > 0.5f && mat.GetTexture("_PropertiesMap") == null)
                        throw new InvalidOperationException("_UsePropertiesMap enabled but _PropertiesMap is null on: " + mat.name);
                    if (mat.GetFloat("_UseDetailMap") > 0.5f && mat.GetTexture("_DetailMap") == null)
                        throw new InvalidOperationException("_UseDetailMap enabled but _DetailMap is null on: " + mat.name);
                    if ((mat.GetFloat("_UseBakedLighting") > 0.5f || mat.GetFloat("_UseLightingDecal") > 0.5f) && mat.GetTexture("_LightDecalMap") == null)
                        throw new InvalidOperationException("Floor lighting enabled but _LightDecalMap is null on: " + mat.name);
                    totalMats++;
                }
            }

            if (expectedLocators > 0)
            {
                Transform locRoot = prefab.transform.Find("CandleLocators");
                if (locRoot == null || locRoot.childCount != expectedLocators)
                    throw new InvalidOperationException("Prefab " + prefab.name + " CandleLocators count mismatch!");
                for (int i = 0; i < locRoot.childCount; i++)
                {
                    Transform c = locRoot.GetChild(i);
                    Debug.Log("[CK3Verify]   Locator: " + c.name + " localPos=" + c.localPosition.ToString("F5"));
                }
            }

            Debug.Log("[CK3Verify] Prefab OK: " + prefab.name + " renderers=" + renderers.Length + " mats=" + totalMats + " verts=" + totalVerts + " tris=" + totalTris);
        }

        private static TabletopBuildInfo BuildTgpPrefab(
            Shader tabletopShader,
            Cubemap envCubemap,
            EnvPreset env,
            Dictionary<string, MapObjectTransform> transforms,
            string cubemapNote)
        {
            MapObjectTransform tableTf = transforms.ContainsKey("tgp_tabletop")
                ? transforms["tgp_tabletop"]
                : new MapObjectTransform("tgp_tabletop", new Vector3(4450f, 12f, 2450f), Vector3.one);
            MapObjectTransform floorTf = transforms.ContainsKey("tgp_tabletop_floor")
                ? transforms["tgp_tabletop_floor"]
                : new MapObjectTransform("tgp_tabletop_floor", new Vector3(4200f, 0f, 2700f), Vector3.one);

            var partSpecs = new[]
            {
                new ModelPartSpec("tgp_tabletop", Path.Combine(Ck3SourceGameRoot, @"gfx\models\tabletop\tgp\tgp_tabletop_01_a.mesh.ck3source"), tableTf, isFloor: false, isTableBody: true),
                new ModelPartSpec("tgp_tabletop_floor", Path.Combine(Ck3SourceGameRoot, @"gfx\models\tabletop\tgp\tgp_tabletop_floor_01_a.mesh.ck3source"), floorTf, isFloor: true, isTableBody: false)
            };

            return BuildTabletopPrefabInternal(
                prefabName: "CK3Tabletop_TGP",
                themeFolder: "TGP",
                partSpecs: partSpecs,
                tabletopShader: tabletopShader,
                envCubemap: envCubemap,
                env: env,
                cubemapNote: cubemapNote,
                extractCandleLocatorsFrom: null);
        }

        private static TabletopBuildInfo BuildWesternPrefab(
            Shader tabletopShader,
            Cubemap envCubemap,
            EnvPreset env,
            Dictionary<string, MapObjectTransform> transforms)
        {
            MapObjectTransform tableTf = transforms.ContainsKey("western_tabletop")
                ? transforms["western_tabletop"]
                : new MapObjectTransform("western_tabletop", new Vector3(4500f, -15f, 2560f), Vector3.one * 5f);
            MapObjectTransform candlesTf = transforms.ContainsKey("western_tabletop_candles_01")
                ? transforms["western_tabletop_candles_01"]
                : new MapObjectTransform("western_tabletop_candles_01", new Vector3(4500f, -1f, 2560f), Vector3.one * 5f);
            MapObjectTransform clothTf = transforms.ContainsKey("western_tabletop_cloth")
                ? transforms["western_tabletop_cloth"]
                : new MapObjectTransform("western_tabletop_cloth", new Vector3(4500f, -20f, 2560f), Vector3.one * 5f);
            MapObjectTransform propsTf = transforms.ContainsKey("western_tabletop_props_01")
                ? transforms["western_tabletop_props_01"]
                : new MapObjectTransform("western_tabletop_props_01", new Vector3(4500f, -1f, 2560f), Vector3.one * 5f);

            var partSpecs = new[]
            {
                new ModelPartSpec("western_tabletop", Path.Combine(Ck3SourceGameRoot, @"gfx\models\tabletop\tabletop_west_basic.mesh.ck3source"), tableTf, isFloor: false, isTableBody: true),
                new ModelPartSpec("western_tabletop_candles", Path.Combine(Ck3SourceGameRoot, @"gfx\models\tabletop\tabletop_west_basic_candles.mesh.ck3source"), candlesTf, isFloor: false, isTableBody: false),
                new ModelPartSpec("western_tabletop_tablecloth", Path.Combine(Ck3SourceGameRoot, @"gfx\models\tabletop\tabletop_west_basic_tablecloth.mesh.ck3source"), clothTf, isFloor: false, isTableBody: false),
                new ModelPartSpec("western_tabletop_props", Path.Combine(Ck3SourceGameRoot, @"gfx\models\tabletop\tabletop_west_basic_props.mesh.ck3source"), propsTf, isFloor: false, isTableBody: false)
            };

            return BuildTabletopPrefabInternal(
                prefabName: "CK3Tabletop_Western",
                themeFolder: "Western",
                partSpecs: partSpecs,
                tabletopShader: tabletopShader,
                envCubemap: envCubemap,
                env: env,
                cubemapNote: "castle_interior_01_fire.dds native source",
                extractCandleLocatorsFrom: "western_tabletop_candles");
        }

        private static TabletopBuildInfo BuildTabletopPrefabInternal(
            string prefabName,
            string themeFolder,
            ModelPartSpec[] partSpecs,
            Shader tabletopShader,
            Cubemap envCubemap,
            EnvPreset env,
            string cubemapNote,
            string extractCandleLocatorsFrom)
        {
            GameObject root = new GameObject(prefabName);
            root.transform.localPosition = Vector3.zero;
            root.transform.localRotation = Quaternion.identity;
            root.transform.localScale = Vector3.one;

            TabletopBuildInfo info = new TabletopBuildInfo
            {
                PrefabName = prefabName,
                PrefabAssetPath = AssetRoot + "/Prefabs/" + prefabName + ".prefab",
                CubemapAssetPath = AssetRoot + "/Textures/Env/castle_interior_01_fire.dds",
                CubemapNote = cubemapNote,
                Env = env
            };

            Bounds totalCk3 = new Bounds();
            bool hasTotalCk3 = false;
            Bounds totalNoFloorCk3 = new Bounds();
            bool hasNoFloorCk3 = false;
            Bounds tableOuterCk3 = new Bounds();
            bool hasTableOuterCk3 = false;

            float detectedSurfaceYCk3 = float.MinValue;
            float detectedFloorYCk3 = float.MaxValue;
            List<Vector3> allNonFloorAboveMapVertsCk3 = new List<Vector3>();

            try
            {
                foreach (ModelPartSpec spec in partSpecs)
                {
                    PdxModel pdxModel = PdxBinaryMeshReader.Read(spec.MeshSourcePath);
                    ApplyAssetMetadata(spec.MeshSourcePath, pdxModel);

                    // Compute normalized child localPosition & baked vertex scale
                    Vector3 childLocalPos = (spec.Transform.Position - Ck3MapCenter) * NormalizationScale;
                    Vector3 bakedVertexScale = spec.Transform.Scale * NormalizationScale;

                    Mesh unityMesh = BuildNormalizedUnityMesh(pdxModel, spec.ChildName, bakedVertexScale);
                    string meshAssetPath = AssetRoot + "/Meshes/" + themeFolder + "/" + spec.ChildName + ".asset";
                    unityMesh = SaveOrReplaceAsset(unityMesh, meshAssetPath);

                    Material[] materials = new Material[pdxModel.Parts.Count];
                    for (int subIdx = 0; subIdx < pdxModel.Parts.Count; subIdx++)
                    {
                        PdxMeshPart part = pdxModel.Parts[subIdx];
                        string matPath = AssetRoot + "/Materials/" + themeFolder + "/" + spec.ChildName + "_" + subIdx + ".mat";
                        materials[subIdx] = BuildTabletopMaterial(
                            matPath,
                            Path.GetDirectoryName(spec.MeshSourcePath),
                            part,
                            tabletopShader,
                            envCubemap,
                            env);
                    }

                    GameObject child = new GameObject(spec.ChildName);
                    child.transform.SetParent(root.transform, false);
                    child.transform.localPosition = childLocalPos;
                    child.transform.localRotation = Quaternion.identity;
                    child.transform.localScale = Vector3.one;

                    MeshFilter mf = child.AddComponent<MeshFilter>();
                    mf.sharedMesh = unityMesh;
                    MeshRenderer mr = child.AddComponent<MeshRenderer>();
                    mr.sharedMaterials = materials;
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;

                    // Compute exact CK3 world bounds & normalized bounds for this child and per submesh
                    Bounds childCk3Bounds = new Bounds();
                    bool hasChildBounds = false;
                    int childTris = 0;

                    for (int subIdx = 0; subIdx < pdxModel.Parts.Count; subIdx++)
                    {
                        PdxMeshPart part = pdxModel.Parts[subIdx];
                        childTris += part.Indices.Length / 3;

                        Bounds subCk3 = new Bounds();
                        bool hasSub = false;
                        bool subIsFloor = spec.IsFloor ||
                            (!string.IsNullOrEmpty(part.ShaderName) && part.ShaderName.IndexOf("map_floor", StringComparison.OrdinalIgnoreCase) >= 0) ||
                            (!string.IsNullOrEmpty(part.SettingsName) && part.SettingsName.IndexOf("floor", StringComparison.OrdinalIgnoreCase) >= 0);

                        for (int v = 0; v < part.Positions.Length; v++)
                        {
                            Vector3 wp = spec.Transform.Position + Vector3.Scale(part.Positions[v], spec.Transform.Scale);
                            if (!hasSub) { subCk3 = new Bounds(wp, Vector3.zero); hasSub = true; }
                            else subCk3.Encapsulate(wp);

                            if (!subIsFloor && wp.y > Ck3MapPlaneY && wp.x >= 0f && wp.x <= Ck3MapWidth && wp.z >= 0f && wp.z <= Ck3MapHeight)
                            {
                                allNonFloorAboveMapVertsCk3.Add(wp);
                            }
                        }

                        if (hasSub)
                        {
                            if (!hasChildBounds) { childCk3Bounds = subCk3; hasChildBounds = true; }
                            else childCk3Bounds.Encapsulate(subCk3);

                            if (!hasTotalCk3) { totalCk3 = subCk3; hasTotalCk3 = true; }
                            else totalCk3.Encapsulate(subCk3);

                            if (subIsFloor)
                            {
                                detectedFloorYCk3 = Mathf.Min(detectedFloorYCk3, subCk3.center.y);
                            }
                            else
                            {
                                if (!hasNoFloorCk3) { totalNoFloorCk3 = subCk3; hasNoFloorCk3 = true; }
                                else totalNoFloorCk3.Encapsulate(subCk3);
                            }

                            // Raycast downward at CK3 map center to detect exact tabletop supporting slab surface Y
                            if (!subIsFloor && (spec.IsTableBody || spec.ChildName.IndexOf("tablecloth", StringComparison.OrdinalIgnoreCase) >= 0))
                            {
                                float hitY;
                                if (RaycastMaxYUnderPoint(part, spec.Transform, Ck3MapCenter.x, Ck3MapCenter.z, Ck3MapPlaneY + 5f, out hitY))
                                {
                                    if (hitY > detectedSurfaceYCk3)
                                        detectedSurfaceYCk3 = hitY;
                                }
                            }

                            // Track main table slab outer XZ bounds
                            if (spec.IsTableBody && !subIsFloor &&
                                (string.IsNullOrEmpty(part.SettingsName) ||
                                 part.SettingsName.IndexOf("table", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 part.SettingsName.IndexOf("bars", StringComparison.OrdinalIgnoreCase) >= 0) &&
                                part.SettingsName != "tgp_chairs_01" &&
                                part.SettingsName != "tgp_floral_arrengement_01" &&
                                part.Index == 0)
                            {
                                if (!hasTableOuterCk3) { tableOuterCk3 = subCk3; hasTableOuterCk3 = true; }
                                else tableOuterCk3.Encapsulate(subCk3);
                            }
                        }
                    }

                    Vector3 normMin = (childCk3Bounds.min - Ck3MapCenter) * NormalizationScale;
                    Vector3 normMax = (childCk3Bounds.max - Ck3MapCenter) * NormalizationScale;
                    info.Parts.Add(new PartMetric
                    {
                        Name = spec.ChildName,
                        VertexCount = unityMesh.vertexCount,
                        TriangleCount = childTris,
                        SubMeshCount = unityMesh.subMeshCount,
                        Ck3Origin = spec.Transform.Position,
                        Ck3Scale = spec.Transform.Scale,
                        NormalizedLocalPosition = childLocalPos,
                        Ck3BoundsMin = childCk3Bounds.min,
                        Ck3BoundsMax = childCk3Bounds.max,
                        NormalizedBoundsMin = normMin,
                        NormalizedBoundsMax = normMax
                    });

                    // Extract Western candle locators
                    if (!string.IsNullOrEmpty(extractCandleLocatorsFrom) && spec.ChildName == extractCandleLocatorsFrom)
                    {
                        List<PdxLocator> sortedLocs = pdxModel.Locators
                            .OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase)
                            .ToList();

                        GameObject locRoot = new GameObject("CandleLocators");
                        locRoot.transform.SetParent(root.transform, false);
                        locRoot.transform.localPosition = Vector3.zero;
                        locRoot.transform.localRotation = Quaternion.identity;
                        locRoot.transform.localScale = Vector3.one;

                        foreach (PdxLocator loc in sortedLocs)
                        {
                            // Use exact 4x4 matrix translation (loc.TxPosition) when present
                            Vector3 ck3WorldPos = spec.Transform.Position + Vector3.Scale(loc.EffectiveLocalPosition, spec.Transform.Scale);
                            Vector3 prefabLocalPos = (ck3WorldPos - Ck3MapCenter) * NormalizationScale;

                            GameObject locGo = new GameObject(loc.Name);
                            locGo.transform.SetParent(locRoot.transform, false);
                            locGo.transform.localPosition = prefabLocalPos;
                            locGo.transform.localRotation = Quaternion.identity;
                            locGo.transform.localScale = Vector3.one;

                            info.CandleLocators.Add(new CandleLocatorMetric
                            {
                                Name = loc.Name,
                                LocalPosition = prefabLocalPos,
                                Ck3WorldPosition = ck3WorldPos
                            });
                        }
                    }
                }

                // Compute exact safe prop-free interior rectangle centered near (4608, 2304)
                ComputeSafeClearMapRect(allNonFloorAboveMapVertsCk3, out Vector2 safeMinCk3, out Vector2 safeMaxCk3);

                if (detectedSurfaceYCk3 <= float.MinValue * 0.5f)
                    detectedSurfaceYCk3 = -25.0f;

                info.TableSurfaceYCk3 = detectedSurfaceYCk3;
                info.TableSurfaceYNormalized = (detectedSurfaceYCk3 - Ck3MapPlaneY) * NormalizationScale;
                info.FloorYCk3 = detectedFloorYCk3 < float.MaxValue * 0.5f ? detectedFloorYCk3 : totalCk3.min.y;
                info.FloorYNormalized = (info.FloorYCk3 - Ck3MapPlaneY) * NormalizationScale;

                info.TotalBoundsMinCk3 = totalCk3.min;
                info.TotalBoundsMaxCk3 = totalCk3.max;
                info.TotalBoundsMinNorm = (totalCk3.min - Ck3MapCenter) * NormalizationScale;
                info.TotalBoundsMaxNorm = (totalCk3.max - Ck3MapCenter) * NormalizationScale;

                info.NoFloorBoundsMinCk3 = totalNoFloorCk3.min;
                info.NoFloorBoundsMaxCk3 = totalNoFloorCk3.max;
                info.NoFloorBoundsMinNorm = (totalNoFloorCk3.min - Ck3MapCenter) * NormalizationScale;
                info.NoFloorBoundsMaxNorm = (totalNoFloorCk3.max - Ck3MapCenter) * NormalizationScale;

                if (!hasTableOuterCk3) tableOuterCk3 = totalNoFloorCk3;
                info.TableOuterBoundsMinNorm = (tableOuterCk3.min - Ck3MapCenter) * NormalizationScale;
                info.TableOuterBoundsMaxNorm = (tableOuterCk3.max - Ck3MapCenter) * NormalizationScale;

                info.SafeClearMinNorm = new Vector2((safeMinCk3.x - Ck3MapCenter.x) * NormalizationScale, (safeMinCk3.y - Ck3MapCenter.z) * NormalizationScale);
                info.SafeClearMaxNorm = new Vector2((safeMaxCk3.x - Ck3MapCenter.x) * NormalizationScale, (safeMaxCk3.y - Ck3MapCenter.z) * NormalizationScale);

                PrefabUtility.SaveAsPrefabAsset(root, info.PrefabAssetPath);
                Debug.Log("[CK3Builder] Saved Prefab: " + info.PrefabAssetPath +
                          " | surfaceY_ck3=" + info.TableSurfaceYCk3.ToString("F2", CultureInfo.InvariantCulture) +
                          " (norm=" + info.TableSurfaceYNormalized.ToString("F5", CultureInfo.InvariantCulture) + ")" +
                          " | safeRectNorm=X[" + info.SafeClearMinNorm.x.ToString("F4", CultureInfo.InvariantCulture) + ".." + info.SafeClearMaxNorm.x.ToString("F4", CultureInfo.InvariantCulture) +
                          "] Z[" + info.SafeClearMinNorm.y.ToString("F4", CultureInfo.InvariantCulture) + ".." + info.SafeClearMaxNorm.y.ToString("F4", CultureInfo.InvariantCulture) + "]");
                return info;
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static void ComputeSafeClearMapRect(List<Vector3> intrudingVertsCk3, out Vector2 safeMin, out Vector2 safeMax)
        {
            // Start with canonical CK3 map bounds [0..9216] x [0..4608]
            // Shrink only margins where any tabletop prop intrudes above Y = 3.92
            float minX = 0f;
            float maxX = Ck3MapWidth;
            float minZ = 0f;
            float maxZ = Ck3MapHeight;

            foreach (Vector3 v in intrudingVertsCk3)
            {
                // Classify which edge this intruding prop is closest to (normalized distances to 4 sides)
                float dLeft = v.x / Ck3MapWidth;
                float dRight = (Ck3MapWidth - v.x) / Ck3MapWidth;
                float dBottom = v.z / Ck3MapHeight;
                float dTop = (Ck3MapHeight - v.z) / Ck3MapHeight;

                float minD = Mathf.Min(Mathf.Min(dLeft, dRight), Mathf.Min(dBottom, dTop));
                if (minD == dLeft) minX = Mathf.Max(minX, v.x + 20f);
                else if (minD == dRight) maxX = Mathf.Min(maxX, v.x - 20f);
                else if (minD == dBottom) minZ = Mathf.Max(minZ, v.z + 20f);
                else maxZ = Mathf.Min(maxZ, v.z - 20f);
            }

            // Guarantee a sane central rectangle even if anything unexpected occurred
            if (maxX - minX < Ck3MapWidth * 0.5f) { minX = Ck3MapWidth * 0.1f; maxX = Ck3MapWidth * 0.9f; }
            if (maxZ - minZ < Ck3MapHeight * 0.5f) { minZ = Ck3MapHeight * 0.1f; maxZ = Ck3MapHeight * 0.9f; }

            safeMin = new Vector2(minX, minZ);
            safeMax = new Vector2(maxX, maxZ);
        }

        private static bool RaycastMaxYUnderPoint(PdxMeshPart part, MapObjectTransform tf, float px, float pz, float maxAllowedY, out float bestY)
        {
            bestY = float.MinValue;
            bool hitAny = false;
            Vector3[] pos = part.Positions;
            int[] idx = part.Indices;
            for (int t = 0; t < idx.Length; t += 3)
            {
                Vector3 a = tf.Position + Vector3.Scale(pos[idx[t]], tf.Scale);
                Vector3 b = tf.Position + Vector3.Scale(pos[idx[t + 1]], tf.Scale);
                Vector3 c = tf.Position + Vector3.Scale(pos[idx[t + 2]], tf.Scale);
                float y;
                if (PointInTriXZ(px, pz, a, b, c, out y) && y <= maxAllowedY)
                {
                    if (y > bestY) { bestY = y; hitAny = true; }
                }
            }
            return hitAny;
        }

        private static bool PointInTriXZ(float px, float pz, Vector3 a, Vector3 b, Vector3 c, out float y)
        {
            y = 0f;
            float v0x = c.x - a.x, v0z = c.z - a.z;
            float v1x = b.x - a.x, v1z = b.z - a.z;
            float v2x = px - a.x, v2z = pz - a.z;
            float dot00 = v0x * v0x + v0z * v0z;
            float dot01 = v0x * v1x + v0z * v1z;
            float dot02 = v0x * v2x + v0z * v2z;
            float dot11 = v1x * v1x + v1z * v1z;
            float dot12 = v1x * v2x + v1z * v2z;
            float denom = dot00 * dot11 - dot01 * dot01;
            if (Mathf.Abs(denom) < 1e-6f) return false;
            float inv = 1.0f / denom;
            float u = (dot11 * dot02 - dot01 * dot12) * inv;
            float v = (dot00 * dot12 - dot01 * dot02) * inv;
            if (u >= -1e-4f && v >= -1e-4f && u + v <= 1.0001f)
            {
                y = a.y + u * (c.y - a.y) + v * (b.y - a.y);
                return true;
            }
            return false;
        }

        private static Material BuildTabletopMaterial(
            string materialPath,
            string sourceMeshDir,
            PdxMeshPart part,
            Shader tabletopShader,
            Cubemap envCubemap,
            EnvPreset env)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (mat == null)
            {
                mat = new Material(tabletopShader);
                AssetDatabase.CreateAsset(mat, materialPath);
            }
            else
            {
                mat.shader = tabletopShader;
            }
            mat.name = Path.GetFileNameWithoutExtension(materialPath);

            // Base diffuse (required)
            Texture2D diffuse = ResolveAndImportTabletopTexture(sourceMeshDir, part.DiffuseTexture, isSrgb: true, wrapMode: TextureWrapMode.Repeat);
            if (diffuse == null)
                throw new FileNotFoundException("Missing required diffuse texture '" + part.DiffuseTexture + "' for " + mat.name);
            mat.SetTexture("_BaseMap", diffuse);
            mat.SetColor("_BaseColor", Color.white);

            // Normal map (handle null_normal.dds / nonormal.dds cleanly!)
            bool isNullNormal = IsNullTextureName(part.NormalTexture);
            if (!isNullNormal)
            {
                Texture2D normal = ResolveAndImportTabletopTexture(sourceMeshDir, part.NormalTexture, isSrgb: false, wrapMode: TextureWrapMode.Repeat);
                if (normal == null)
                    throw new FileNotFoundException("Missing normal texture '" + part.NormalTexture + "' for " + mat.name);
                mat.SetTexture("_NormalMap", normal);
                mat.SetFloat("_UseNormalMap", 1.0f);
                mat.SetFloat("_NormalStrength", 1.0f);
            }
            else
            {
                mat.SetTexture("_NormalMap", null);
                mat.SetFloat("_UseNormalMap", 0.0f);
                mat.SetFloat("_NormalStrength", 1.0f);
            }

            // Properties map (handle null_gloss.dds / noproperties.dds cleanly!)
            bool isNullProps = IsNullTextureName(part.SpecularTexture);
            if (!isNullProps)
            {
                Texture2D props = ResolveAndImportTabletopTexture(sourceMeshDir, part.SpecularTexture, isSrgb: false, wrapMode: TextureWrapMode.Repeat);
                if (props == null)
                    throw new FileNotFoundException("Missing properties texture '" + part.SpecularTexture + "' for " + mat.name);
                mat.SetTexture("_PropertiesMap", props);
                mat.SetFloat("_UsePropertiesMap", 1.0f);
            }
            else
            {
                mat.SetTexture("_PropertiesMap", null);
                mat.SetFloat("_UsePropertiesMap", 0.0f);
                // Tailored non-metallic matte/satin fallback values (never bright white metal!)
                GetFallbackPbrDefaults(part, out float defSpec, out float defMetal, out float defRough);
                mat.SetFloat("_DefaultSpecular", defSpec);
                mat.SetFloat("_DefaultMetalness", defMetal);
                mat.SetFloat("_DefaultRoughness", defRough);
            }

            // Detail map (index = 6)
            if (!string.IsNullOrWhiteSpace(part.DetailTexture))
            {
                Texture2D detail = ResolveAndImportTabletopTexture(sourceMeshDir, part.DetailTexture, isSrgb: false, wrapMode: TextureWrapMode.Repeat);
                if (detail != null)
                {
                    mat.SetTexture("_DetailMap", detail);
                    mat.SetFloat("_UseDetailMap", 1.0f);
                    mat.SetVector("_DetailTiling", part.DetailTiling);
                    mat.SetFloat("_DetailRoughnessStrength", part.DetailRoughnessStrength);
                    mat.SetFloat("_DetailNormalStrength", part.DetailNormalStrength);
                }
                else
                {
                    mat.SetFloat("_UseDetailMap", 0.0f);
                }
            }
            else
            {
                mat.SetFloat("_UseDetailMap", 0.0f);
            }

            // Floor baked lighting & lighting decal (index = 7)
            if (!string.IsNullOrWhiteSpace(part.LightDecalTexture) && (part.UseBakedLighting || part.UseLightingDecal))
            {
                // Note: If the same texture is also used as tiled diffuse (Western floor tile), keep Repeat wrap; otherwise Clamp.
                bool sharedWithDiffuse = string.Equals(
                    Path.GetFileName(part.LightDecalTexture),
                    Path.GetFileName(part.DiffuseTexture),
                    StringComparison.OrdinalIgnoreCase);
                Texture2D lightMap = sharedWithDiffuse
                    ? diffuse
                    : ResolveAndImportTabletopTexture(sourceMeshDir, part.LightDecalTexture, isSrgb: false, wrapMode: TextureWrapMode.Clamp);
                if (lightMap == null)
                    throw new FileNotFoundException("Missing lighting decal texture '" + part.LightDecalTexture + "' for " + mat.name);
                mat.SetTexture("_LightDecalMap", lightMap);
                mat.SetFloat("_UseBakedLighting", part.UseBakedLighting ? 1.0f : 0.0f);
                mat.SetFloat("_UseLightingDecal", part.UseLightingDecal ? 1.0f : 0.0f);
            }
            else
            {
                mat.SetFloat("_UseBakedLighting", 0.0f);
                mat.SetFloat("_UseLightingDecal", 0.0f);
            }

            // Tiling
            mat.SetVector("_TileScale", part.HasTiling ? part.Tiling : new Vector4(1f, 1f, 0f, 0f));

            // Candle wax subsurface
            mat.SetFloat("_FakeScattering", part.FakeScatteringEmissive ? 1.0f : 0.0f);

            // Environment & Lighting preset (in CK3 Local Space so -90 deg X rotation keeps lighting exact!)
            mat.SetTexture("_CK3EnvMap", envCubemap);
            mat.SetFloat("_UseWorldSpaceLighting", 0.0f);
            mat.SetVector("_SunDir", new Vector4(env.SunDir.x, env.SunDir.y, env.SunDir.z, 0.0f));
            mat.SetColor("_SunColor", env.SunColor);
            mat.SetFloat("_SunIntensity", env.SunIntensity);
            mat.SetFloat("_IblScale", env.IblScale);
            mat.SetFloat("_SpecularFactor", 1.0f);
            mat.SetColor("_AmbientFill", env.AmbientFill);
            mat.SetFloat("_Exposure", env.Exposure);
            mat.SetFloat("_Contrast", env.Contrast);
            mat.SetFloat("_Pivot", env.Pivot);
            mat.SetFloat("_Warmth", 0.0f);
            mat.SetFloat("_Brightness", 1.0f);
            mat.SetFloat("_TonemapMode", 0.0f); // ACES Filmic (Hill)

            // Alpha test / culling
            bool alphaClip = !string.IsNullOrEmpty(part.ShaderName) &&
                             part.ShaderName.IndexOf("alpha_to_coverage", StringComparison.OrdinalIgnoreCase) >= 0;
            mat.SetFloat("_AlphaClip", alphaClip ? 1.0f : 0.0f);
            mat.SetFloat("_Cutoff", 0.45f);
            if (alphaClip) mat.EnableKeyword("_ALPHATEST_ON");
            else mat.DisableKeyword("_ALPHATEST_ON");

            // Hanging tablecloth lace / alpha cutout gets double-sided culling; solid geometry stays Cull Back
            bool doubleSided = alphaClip && !string.IsNullOrEmpty(part.SettingsName) &&
                               part.SettingsName.IndexOf("tablecloth", StringComparison.OrdinalIgnoreCase) >= 0;
            mat.SetFloat("_Cull", doubleSided ? 0.0f : 2.0f);
            mat.SetFloat("_GlobalOpacity", 1.0f);
            mat.renderQueue = alphaClip ? (int)RenderQueue.AlphaTest : (int)RenderQueue.Geometry;

            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static bool IsNullTextureName(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return true;
            string name = Path.GetFileName(fileName);
            return name.Equals("null_normal.dds", StringComparison.OrdinalIgnoreCase)
                || name.Equals("null_gloss.dds", StringComparison.OrdinalIgnoreCase)
                || name.Equals("nonormal.dds", StringComparison.OrdinalIgnoreCase)
                || name.Equals("noproperties.dds", StringComparison.OrdinalIgnoreCase);
        }

        private static void GetFallbackPbrDefaults(PdxMeshPart part, out float specG, out float metal, out float rough)
        {
            string tex = part.SpecularTexture ?? "";
            string settingsName = part.SettingsName ?? "";

            if (tex.IndexOf("noproperties", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                // Western floor shadowplane / paper letter: matte stone or parchment
                specG = 0.08f;
                metal = 0.0f;
                rough = 0.90f;
                return;
            }

            // TGP tabletop parts using null_gloss.dds (tuned satin silk/rosewood/porcelain/wood defaults)
            if (settingsName.IndexOf("floral", StringComparison.OrdinalIgnoreCase) >= 0 ||
                settingsName.IndexOf("flower", StringComparison.OrdinalIgnoreCase) >= 0 ||
                (part.DiffuseTexture != null && part.DiffuseTexture.IndexOf("flower", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                // Celadon porcelain vase + chrysanthemum arrangement
                specG = 0.25f;
                metal = 0.0f;
                rough = 0.42f;
            }
            else if (settingsName.IndexOf("chair", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                // Carved wooden chairs + brocade cushions
                specG = 0.12f;
                metal = 0.0f;
                rough = 0.72f;
            }
            else if (part.Index == 1 && settingsName.IndexOf("tabletop", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                // TGP decorative props (scrolls, celadon bowls, pastries, lacquer boxes, bronze stand)
                specG = 0.22f;
                metal = 0.0f;
                rough = 0.50f;
            }
            else
            {
                // TGP crimson cloud-brocade tabletop + ebony carved frame
                specG = 0.14f;
                metal = 0.0f;
                rough = 0.68f;
            }
        }

        private static void CreateFrameMaterial(
            string matPath,
            Shader frameShader,
            Texture2D parchmentDiffuse,
            Texture2D roughOverlay,
            Texture2D paperTearMask,
            Texture2D surroundMask,
            Texture2D surroundFade,
            Color paperColor,
            Color edgeInkColor,
            Color shadowColor,
            float mode,
            int renderQueue)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(frameShader);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else
            {
                mat.shader = frameShader;
            }
            mat.name = Path.GetFileNameWithoutExtension(matPath);
            mat.SetTexture("_PaperTex", parchmentDiffuse);
            mat.SetTexture("_RoughOverlayTex", roughOverlay);
            mat.SetTexture("_PaperTearMask", paperTearMask);
            mat.SetTexture("_SurroundMask", surroundMask);
            mat.SetTexture("_SurroundFade", surroundFade);
            mat.SetColor("_PaperColor", paperColor);
            mat.SetColor("_EdgeInkColor", edgeInkColor);
            mat.SetColor("_ShadowColor", shadowColor);
            mat.SetVector("_PaperTile", new Vector4(4f, 4f, 0f, 0f));
            mat.SetVector("_InnerRect", new Vector4(0.045f, 0.045f, 0.955f, 0.955f));
            mat.SetFloat("_BorderWidth", 0.040f);
            mat.SetFloat("_EdgeShadowStrength", 0.72f);
            mat.SetFloat("_InnerVignetteStrength", 0.26f);
            mat.SetFloat("_TearEdgeStrength", 0.55f);
            mat.SetFloat("_PaperBlend", 0.0f);
            mat.SetFloat("_UseSurroundMask", 0.30f);
            mat.SetFloat("_Mode", mode);
            mat.SetFloat("_GlobalOpacity", 1.0f);
            mat.renderQueue = renderQueue;
            EditorUtility.SetDirty(mat);
        }

        private static void CreateFlameMaterial(string matPath, Shader flameShader)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(flameShader);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else
            {
                mat.shader = flameShader;
            }
            mat.name = Path.GetFileNameWithoutExtension(matPath);
            mat.SetColor("_CoreColor", new Color(1.0f, 0.95f, 0.74f, 1.0f));
            mat.SetColor("_OuterColor", new Color(1.0f, 0.40f, 0.07f, 1.0f));
            mat.SetFloat("_Intensity", 1.85f);
            mat.SetFloat("_FlickerSpeed", 6.5f);
            mat.SetFloat("_FlickerAmount", 0.16f);
            mat.SetFloat("_SwayAmount", 0.055f);
            mat.SetFloat("_PhaseOffset", 0.0f);
            mat.SetFloat("_HaloSoftness", 2.5f);
            mat.SetFloat("_GlobalOpacity", 1.0f);
            mat.renderQueue = 3050;
            EditorUtility.SetDirty(mat);
        }

        private static void CreatePaperMapMaterial(
            string matPath,
            Shader paperMapShader,
            Texture2D parchmentDiffuse,
            Texture2D roughOverlay,
            Texture2D paperTearMask,
            float style,
            Color oceanDeep,
            Color oceanShallow,
            Color landBase,
            Color forest,
            Color desert,
            Color mountain,
            Color ink)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(paperMapShader);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else
            {
                mat.shader = paperMapShader;
            }
            mat.name = Path.GetFileNameWithoutExtension(matPath);
            mat.SetTexture("_ParchmentTex", parchmentDiffuse);
            mat.SetTexture("_RoughOverlayTex", roughOverlay);
            mat.SetTexture("_PaperTearMask", paperTearMask);
            mat.SetFloat("_Style", style);
            mat.SetFloat("_PaperMapLerp", 1.0f);
            mat.SetFloat("_PoliticalStrength", 0.72f);
            mat.SetFloat("_PaperGrainStrength", 0.78f);
            mat.SetFloat("_WorldTintStrength", 0.22f);
            mat.SetFloat("_ReliefStrength", 1.05f);
            mat.SetFloat("_CoastRippleStrength", 0.90f);
            mat.SetFloat("_GridStrength", 0.24f);
            mat.SetFloat("_BorderWidth", 0.34f);
            mat.SetFloat("_BorderLineWidth", 0.085f);
            mat.SetFloat("_CityBorderStrength", 0.35f);
            mat.SetVector("_PaperTile", new Vector4(5f, 5f, 0f, 0f));
            mat.SetFloat("_VignetteStrength", 0.22f);
            mat.SetFloat("_GlobalOpacity", 1.0f);
            mat.SetColor("_OceanDeepColor", oceanDeep);
            mat.SetColor("_OceanShallowColor", oceanShallow);
            mat.SetColor("_LandBaseColor", landBase);
            mat.SetColor("_ForestColor", forest);
            mat.SetColor("_DesertColor", desert);
            mat.SetColor("_MountainColor", mountain);
            mat.SetColor("_InkColor", ink);
            mat.renderQueue = 3010;
            EditorUtility.SetDirty(mat);
        }

        private static void CreateMapNameInkMaterial(
            string matPath,
            Shader inkShader,
            Texture2D roughOverlay,
            Color inkColor,
            Color outlineColor)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(inkShader);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else
            {
                mat.shader = inkShader;
            }
            mat.name = Path.GetFileNameWithoutExtension(matPath);
            mat.SetTexture("_RoughTex", roughOverlay);
            mat.SetColor("_InkColor", inkColor);
            mat.SetColor("_OutlineColor", outlineColor);
            mat.SetFloat("_OutlineWidth", 1.35f);
            mat.SetFloat("_OutlineSoftness", 1.15f);
            mat.SetVector("_TexelSize", Vector4.zero);
            mat.SetFloat("_RoughStrength", 0.42f);
            mat.SetFloat("_RoughTile", 0.06f);
            mat.SetFloat("_VertexColorTint", 0.25f);
            mat.SetFloat("_PaperMapLerp", 1.0f);
            mat.SetFloat("_GlobalAlpha", 1.0f);
            mat.renderQueue = 3080;
            EditorUtility.SetDirty(mat);
        }

        private static Font ImportDynamicFont(string sourceFullPath, string destAssetPath)
        {
            if (!File.Exists(sourceFullPath))
                throw new FileNotFoundException("Source font missing: " + sourceFullPath);

            string destFullPath = AssetPathToFullPath(destAssetPath);
            Directory.CreateDirectory(Path.GetDirectoryName(destFullPath));
            bool alreadyPresent = File.Exists(destFullPath) &&
                                  new FileInfo(destFullPath).Length == new FileInfo(sourceFullPath).Length;
            if (!alreadyPresent)
            {
                File.Copy(sourceFullPath, destFullPath, true);
                AssetDatabase.ImportAsset(destAssetPath, ImportAssetOptions.ForceSynchronousImport);
            }

            TrueTypeFontImporter ttfImporter = AssetImporter.GetAtPath(destAssetPath) as TrueTypeFontImporter;
            if (ttfImporter != null)
            {
                bool changed = false;
                if (ttfImporter.fontTextureCase != FontTextureCase.Dynamic) { ttfImporter.fontTextureCase = FontTextureCase.Dynamic; changed = true; }
                if (!ttfImporter.includeFontData) { ttfImporter.includeFontData = true; changed = true; }
                if (ttfImporter.fontSize != 48) { ttfImporter.fontSize = 48; changed = true; }
                if (ttfImporter.fontRenderingMode != FontRenderingMode.Smooth) { ttfImporter.fontRenderingMode = FontRenderingMode.Smooth; changed = true; }
                if (changed) ttfImporter.SaveAndReimport();
            }

            Font font = AssetDatabase.LoadAssetAtPath<Font>(destAssetPath);
            if (font == null)
                throw new InvalidDataException("Unity failed to import Font: " + destAssetPath);
            Debug.Log("[CK3Builder] Imported font: " + destAssetPath + " (dynamic=" + font.dynamic + ")");
            return font;
        }

        private static void CreateNativeProvinceTerrainMaterial(
            string matPath,
            Shader shader,
            Texture2D paperTearMask,
            Texture2D plainsDiff,
            Texture2D roughOverlay,
            Texture2D waterAmbientNorm,
            Texture2D waterFlowNorm,
            Texture2D waterFoamTex,
            Cubemap envCubemap)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else
            {
                mat.shader = shader;
            }

            mat.name = Path.GetFileNameWithoutExtension(matPath);
            mat.SetTexture("_PaperTearMask", paperTearMask);
            mat.SetTexture("_PlainsTex", plainsDiff);
            mat.SetTexture("_RoughOverlayTex", roughOverlay);
            mat.SetTexture("_WaterAmbientNormalTex", waterAmbientNorm);
            mat.SetTexture("_WaterFlowNormalTex", waterFlowNorm);
            mat.SetTexture("_WaterFoamTex", waterFoamTex);
            mat.SetTexture("_CK3EnvMap", envCubemap);

            mat.SetFloat("_FlatMapLerp", 0.0f);
            mat.SetFloat("_ZoomStageT", 0.0f);
            mat.SetFloat("_HeightScale", 18.0f);
            mat.SetFloat("_PoliticalBlend", 0.62f);
            mat.SetFloat("_ShowProvinceLines", 0.65f);
            mat.SetVector("_IndirectionTexelSize", new Vector4(1.0f / 9216.0f, 1.0f / 4608.0f, 9216.0f, 4608.0f));
            mat.SetVector("_MapWorldSize", new Vector4(1536.0f, 768.0f, 1.0f / 1536.0f, 1.0f / 768.0f));
            mat.SetFloat("_PixelStyleBlend", 0.0f);
            mat.SetVector("_PixelGridSize", new Vector4(2560.0f, 1280.0f, 0.0f, 0.0f));

            mat.SetFloat("_SeaLevel", 0.15f);
            mat.SetFloat("_LandHeightPower", 1.25f);
            mat.SetFloat("_SkirtDepth", 7.0f);
            mat.SetColor("_SkirtColor", new Color(0.20f, 0.17f, 0.14f, 1.0f));
            mat.SetColor("_WaterShallowColor", new Color(0.16f, 0.44f, 0.52f, 1.0f));
            mat.SetColor("_WaterDeepColor", new Color(0.048f, 0.140f, 0.235f, 1.0f));
            mat.SetColor("_WaterSkyReflectColor", new Color(0.46f, 0.56f, 0.66f, 1.0f));
            mat.SetColor("_WaterFoamColor", new Color(0.90f, 0.93f, 0.94f, 1.0f));
            mat.SetFloat("_WaterWaveScale", 0.032f);
            mat.SetFloat("_WaterWaveSpeed", 0.26f);
            mat.SetFloat("_WaterWaveStrength", 0.28f);
            mat.SetColor("_HighlightColor", new Color(1.0f, 0.88f, 0.54f, 1.0f));

            mat.SetVector("_SunDir", new Vector4(-2.8f, 1.2f, -2.6f, 0.0f));
            mat.SetColor("_SunColor", new Color(1.0f, 0.94f, 0.86f, 1.0f));
            mat.SetFloat("_SunIntensity", 3.20f);
            mat.SetColor("_SkyAmbientColor", new Color(0.40f, 0.45f, 0.52f, 1.0f));
            mat.SetColor("_GroundAmbientColor", new Color(0.17f, 0.15f, 0.13f, 1.0f));
            mat.SetFloat("_IblScale", 0.36f);
            mat.SetFloat("_Exposure", 1.42f);
            mat.SetFloat("_Contrast", 1.04f);
            mat.SetFloat("_Warmth", 0.0f);
            mat.SetFloat("_Brightness", 1.0f);
            mat.SetFloat("_Cull", 2.0f);
            mat.renderQueue = 2012;
            EditorUtility.SetDirty(mat);
        }

        private static void CreateTerrain3DMaterial(
            string matPath,
            Shader shader,
            Texture2D plainsDiff, Texture2D plainsNorm,
            Texture2D forestDiff, Texture2D forestNorm,
            Texture2D beachDiff, Texture2D beachNorm,
            Texture2D cliffDiff, Texture2D cliffNorm,
            Texture2D snowDiff, Texture2D snowNorm,
            Texture2D roughOverlay,
            Texture2D waterAmbientNorm,
            Texture2D waterFlowNorm,
            Texture2D waterFoamTex,
            Cubemap envCubemap,
            Color waterShallow,
            Color waterDeep,
            Color waterSkyReflect,
            float waterSunIntensity,
            Vector3 sunDir,
            Color sunColor,
            float sunIntensity,
            Color skyAmbient,
            Color groundAmbient,
            float exposure,
            Color skirtColor)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else mat.shader = shader;

            mat.name = Path.GetFileNameWithoutExtension(matPath);
            mat.SetTexture("_PlainsTex", plainsDiff);
            mat.SetTexture("_PlainsNormal", plainsNorm);
            mat.SetTexture("_ForestTex", forestDiff);
            mat.SetTexture("_ForestNormal", forestNorm);
            mat.SetTexture("_BeachTex", beachDiff);
            mat.SetTexture("_BeachNormal", beachNorm);
            mat.SetTexture("_CliffTex", cliffDiff);
            mat.SetTexture("_CliffNormal", cliffNorm);
            mat.SetTexture("_SnowTex", snowDiff);
            mat.SetTexture("_SnowNormal", snowNorm);
            mat.SetTexture("_RoughOverlayTex", roughOverlay);
            mat.SetTexture("_WaterAmbientNormalTex", waterAmbientNorm);
            mat.SetTexture("_WaterFlowNormalTex", waterFlowNorm);
            mat.SetTexture("_WaterFoamTex", waterFoamTex);
            mat.SetTexture("_CK3EnvMap", envCubemap);
            mat.SetFloat("_UseSmoothColorTex", 0.0f);

            // Unified single-pass CK3 water defaults (1:1 matched with VanillaPixel CK3WorldWater3D)
            mat.SetColor("_WaterShallowColor", waterShallow);
            mat.SetColor("_WaterDeepColor", waterDeep);
            mat.SetColor("_WaterSkyReflectColor", waterSkyReflect);
            mat.SetColor("_WaterFoamColor", new Color(0.90f, 0.93f, 0.94f, 1.0f));
            mat.SetFloat("_WaterWaveScale", 0.036f);
            mat.SetFloat("_WaterWaveSpeed", 0.28f);
            mat.SetFloat("_WaterWaveStrength", 0.26f);
            mat.SetFloat("_WaterDepthAbsorption", 7.5f);
            mat.SetFloat("_WaterFoamDepth", 0.032f);
            mat.SetFloat("_WaterFoamStrength", 0.60f);
            mat.SetFloat("_WaterSpecularPower", 56.0f);
            mat.SetFloat("_WaterIblScale", 0.30f);
            mat.SetFloat("_WaterSunIntensity", waterSunIntensity);
            mat.SetFloat("_WaterFlatten", 1.0f);
            mat.SetFloat("_HighlightStrength", 1.0f);

            mat.SetFloat("_SeaLevel", 0.38f);
            mat.SetFloat("_ElevationScale", 15.0f);
            mat.SetFloat("_LandHeightPower", 1.35f);
            mat.SetFloat("_SeaDepthScale", 4.5f);
            mat.SetFloat("_SkirtDepth", 6.0f);
            mat.SetFloat("_FlatMapLerp", 0.0f);
            mat.SetFloat("_ZoomStageT", 0.0f);

            mat.SetVector("_MapWorldSize", new Vector4(512f, 512f, 1f / 512f, 1f / 512f));
            mat.SetFloat("_DetailTiling", 0.065f);
            mat.SetFloat("_DetailNormalStrength", 0.85f);
            mat.SetFloat("_MacroNormalScale", 1.15f);
            mat.SetFloat("_MacroColorStrength", 0.92f);
            mat.SetFloat("_CliffSlopeStart", 0.20f);
            mat.SetFloat("_CliffSlopeEnd", 0.48f);
            mat.SetFloat("_SnowHeightStart", 0.80f);

            mat.SetFloat("_PoliticalStrength", 0.52f);
            mat.SetFloat("_PoliticalPreLightBlend", 0.48f);
            mat.SetFloat("_PoliticalPostLightBlend", 0.45f);
            mat.SetFloat("_BorderWidth", 0.32f);
            mat.SetFloat("_BorderLineWidth", 0.08f);
            mat.SetFloat("_CityBorderStrength", 0.28f);

            mat.SetVector("_SunDir", new Vector4(sunDir.x, sunDir.y, sunDir.z, 0f));
            mat.SetColor("_SunColor", sunColor);
            mat.SetFloat("_SunIntensity", sunIntensity);
            mat.SetColor("_SkyAmbientColor", skyAmbient);
            mat.SetColor("_GroundAmbientColor", groundAmbient);
            mat.SetFloat("_IblScale", 0.35f);
            mat.SetFloat("_Exposure", exposure);
            mat.SetFloat("_Contrast", 1.04f);
            mat.SetFloat("_Warmth", 0.0f);
            mat.SetFloat("_Brightness", 1.0f);
            mat.SetColor("_SkirtColor", skirtColor);
            mat.SetFloat("_Cull", 2.0f);
            mat.renderQueue = 2010;
            EditorUtility.SetDirty(mat);
        }

        private static void CreateWater3DMaterial(
            string matPath,
            Shader shader,
            Texture2D ambientNorm,
            Texture2D flowNorm,
            Texture2D foamTex,
            Cubemap envCubemap,
            Color shallowColor,
            Color deepColor,
            Color skyReflect,
            Vector3 sunDir,
            Color sunColor,
            float sunIntensity,
            float exposure)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else mat.shader = shader;

            mat.name = Path.GetFileNameWithoutExtension(matPath);
            mat.SetTexture("_AmbientNormalTex", ambientNorm);
            mat.SetTexture("_FlowNormalTex", flowNorm);
            mat.SetTexture("_FoamTex", foamTex);
            mat.SetTexture("_CK3EnvMap", envCubemap);

            mat.SetFloat("_SeaLevel", 0.38f);
            mat.SetFloat("_FlatMapLerp", 0.0f);
            mat.SetFloat("_OpaqueBackdropMode", 0.0f);
            mat.SetColor("_ShallowColor", shallowColor);
            mat.SetColor("_DeepColor", deepColor);
            mat.SetColor("_SkyReflectColor", skyReflect);
            mat.SetColor("_FoamColor", new Color(0.90f, 0.93f, 0.94f, 1.0f));
            mat.SetFloat("_WaveScale", 0.036f);
            mat.SetFloat("_WaveSpeed", 0.28f);
            mat.SetFloat("_WaveStrength", 0.26f);
            mat.SetFloat("_ShoreFadeDepth", 0.032f);
            mat.SetFloat("_DepthAbsorption", 7.5f);
            mat.SetFloat("_FoamDepth", 0.032f);
            mat.SetFloat("_FoamStrength", 0.60f);
            mat.SetVector("_SunDir", new Vector4(sunDir.x, sunDir.y, sunDir.z, 0f));
            mat.SetColor("_SunColor", sunColor);
            mat.SetFloat("_SunIntensity", sunIntensity);
            mat.SetFloat("_SpecularPower", 56.0f);
            mat.SetFloat("_IblScale", 0.30f);
            mat.SetFloat("_Exposure", exposure);
            mat.SetFloat("_Warmth", 0.0f);
            mat.SetFloat("_Brightness", 1.0f);
            mat.SetFloat("_GlobalOpacity", 1.0f);
            mat.renderQueue = 2990;
            EditorUtility.SetDirty(mat);
        }

        private static Texture2D ResolveAndImportTabletopTexture(
            string sourceDir,
            string fileName,
            bool isSrgb,
            TextureWrapMode wrapMode)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return null;
            string sourcePath = Path.Combine(sourceDir, fileName);
            if (!File.Exists(sourcePath))
            {
                Dictionary<string, string> index = GetSourceTextureIndex();
                if (!index.TryGetValue(Path.GetFileName(fileName), out sourcePath))
                    return null;
            }
            string destAssetPath = AssetRoot + "/Textures/Tabletop/" + Path.GetFileName(fileName);
            return ImportTexture2DDds(sourcePath, destAssetPath, isSrgb, wrapMode);
        }

        internal static Texture2D ImportTexture2DDds(string sourceFullPath, string destAssetPath, bool isSrgb, TextureWrapMode wrapMode)
        {
            if (!File.Exists(sourceFullPath))
                throw new FileNotFoundException("Source DDS missing: " + sourceFullPath);

            string destFullPath = AssetPathToFullPath(destAssetPath);
            Directory.CreateDirectory(Path.GetDirectoryName(destFullPath));
            bool alreadyPresent = File.Exists(destFullPath) &&
                                  new FileInfo(destFullPath).Length == new FileInfo(sourceFullPath).Length;
            if (!alreadyPresent)
            {
                File.Copy(sourceFullPath, destFullPath, true);
                AssetDatabase.ImportAsset(destAssetPath, ImportAssetOptions.ForceSynchronousImport);
            }
            ConfigureIhvImporter(destAssetPath, isSrgb, wrapMode, FilterMode.Trilinear, anisoLevel: 4);

            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(destAssetPath);
            if (tex == null || tex.width <= 0 || tex.height <= 0)
            {
                File.Copy(sourceFullPath, destFullPath, true);
                AssetDatabase.ImportAsset(destAssetPath, ImportAssetOptions.ForceSynchronousImport);
                ConfigureIhvImporter(destAssetPath, isSrgb, wrapMode, FilterMode.Trilinear, anisoLevel: 4);
                tex = AssetDatabase.LoadAssetAtPath<Texture2D>(destAssetPath);
            }
            if (tex == null || tex.width <= 0 || tex.height <= 0)
                throw new InvalidDataException("Unity failed to import DDS as Texture2D: " + destAssetPath + " from " + sourceFullPath);
            return tex;
        }

        private static Cubemap ImportCubemapDds(string sourceFullPath, string destAssetPath)
        {
            string destFullPath = AssetPathToFullPath(destAssetPath);
            Directory.CreateDirectory(Path.GetDirectoryName(destFullPath));
            File.Copy(sourceFullPath, destFullPath, true);
            AssetDatabase.ImportAsset(destAssetPath, ImportAssetOptions.ForceSynchronousImport);

            ConfigureIhvImporter(destAssetPath, isSrgb: true, wrapMode: TextureWrapMode.Clamp, filterMode: FilterMode.Trilinear, anisoLevel: 1);

            Cubemap cube = AssetDatabase.LoadAssetAtPath<Cubemap>(destAssetPath);
            if (cube == null || cube.width <= 0)
                throw new InvalidDataException("Unity failed to import Cubemap DDS: " + destAssetPath);
            return cube;
        }

        private static void ConfigureIhvImporter(
            string assetPath,
            bool isSrgb,
            TextureWrapMode wrapMode,
            FilterMode filterMode,
            int anisoLevel)
        {
            AssetImporter importer = AssetImporter.GetAtPath(assetPath);
            if (importer == null) return;

            SerializedObject so = new SerializedObject(importer);
            SerializedProperty srgbProp = so.FindProperty("m_sRGBTexture") ?? so.FindProperty("sRGBTexture");
            if (srgbProp != null) srgbProp.boolValue = isSrgb;

            SerializedProperty readableProp = so.FindProperty("m_IsReadable") ?? so.FindProperty("isReadable");
            if (readableProp != null) readableProp.boolValue = false;

            SerializedProperty ts = so.FindProperty("m_TextureSettings") ?? so.FindProperty("textureSettings");
            if (ts != null)
            {
                SerializedProperty fm = ts.FindPropertyRelative("m_FilterMode") ?? ts.FindPropertyRelative("filterMode");
                if (fm != null) fm.intValue = (int)filterMode;

                SerializedProperty an = ts.FindPropertyRelative("m_Aniso") ?? ts.FindPropertyRelative("aniso");
                if (an != null) an.intValue = anisoLevel;

                SerializedProperty wu = ts.FindPropertyRelative("m_WrapU") ?? ts.FindPropertyRelative("wrapU");
                SerializedProperty wv = ts.FindPropertyRelative("m_WrapV") ?? ts.FindPropertyRelative("wrapV");
                SerializedProperty ww = ts.FindPropertyRelative("m_WrapW") ?? ts.FindPropertyRelative("wrapW");
                if (wu != null) wu.intValue = (int)wrapMode;
                if (wv != null) wv.intValue = (int)wrapMode;
                if (ww != null) ww.intValue = (int)wrapMode;
            }

            if (so.ApplyModifiedPropertiesWithoutUndo())
                importer.SaveAndReimport();
        }

        private static Dictionary<string, string> GetSourceTextureIndex()
        {
            if (_sourceTextureIndex != null) return _sourceTextureIndex;
            Dictionary<string, string> index = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string[] files = Directory.GetFiles(Ck3SourceGameRoot, "*", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            foreach (string path in files)
            {
                string ext = Path.GetExtension(path);
                if (!ext.Equals(".dds", StringComparison.OrdinalIgnoreCase) &&
                    !ext.Equals(".png", StringComparison.OrdinalIgnoreCase) &&
                    !ext.Equals(".tga", StringComparison.OrdinalIgnoreCase))
                    continue;
                string name = Path.GetFileName(path);
                if (!index.ContainsKey(name))
                    index.Add(name, path);
            }
            _sourceTextureIndex = index;
            return index;
        }

        private static Mesh BuildNormalizedUnityMesh(PdxModel model, string name, Vector3 vertexScale)
        {
            List<Vector3> vertices = new List<Vector3>();
            List<Vector3> normals = new List<Vector3>();
            List<Vector4> tangents = new List<Vector4>();
            List<Vector2> uvs = new List<Vector2>();
            List<int[]> subMeshes = new List<int[]>();

            foreach (PdxMeshPart part in model.Parts)
            {
                int baseVertex = vertices.Count;
                for (int i = 0; i < part.Positions.Length; i++)
                    vertices.Add(Vector3.Scale(part.Positions[i], vertexScale));

                if (part.Normals != null && part.Normals.Length == part.Positions.Length)
                    normals.AddRange(part.Normals);
                else
                    for (int i = 0; i < part.Positions.Length; i++) normals.Add(Vector3.up);

                if (part.Tangents != null && part.Tangents.Length == part.Positions.Length)
                    tangents.AddRange(part.Tangents);
                else
                    for (int i = 0; i < part.Positions.Length; i++) tangents.Add(new Vector4(1, 0, 0, 1));

                if (part.Uvs != null && part.Uvs.Length == part.Positions.Length)
                    uvs.AddRange(part.Uvs);
                else
                    for (int i = 0; i < part.Positions.Length; i++) uvs.Add(Vector2.zero);

                int[] indices = new int[part.Indices.Length];
                for (int i = 0; i < indices.Length; i++)
                    indices[i] = part.Indices[i] + baseVertex;
                subMeshes.Add(indices);
            }

            Mesh mesh = new Mesh
            {
                name = name,
                indexFormat = vertices.Count > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16
            };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTangents(tangents);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = subMeshes.Count;
            for (int i = 0; i < subMeshes.Count; i++)
                mesh.SetTriangles(subMeshes[i], i, false);
            mesh.RecalculateBounds();
            return mesh;
        }

        internal static T SaveOrReplaceAsset<T>(T source, string path) where T : Object
        {
            T existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(source, path);
                return source;
            }
            EditorUtility.CopySerialized(source, existing);
            Object.DestroyImmediate(source);
            EditorUtility.SetDirty(existing);
            return existing;
        }

        private static Shader AssertShader(string assetPath, string expectedShaderName)
        {
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(assetPath);
            if (shader == null)
                throw new FileNotFoundException("Shader asset missing: " + assetPath);
            if (shader.name != expectedShaderName)
                throw new InvalidOperationException("Shader name mismatch: " + shader.name + " vs " + expectedShaderName);
            ShaderMessage[] msgs = ShaderUtil.GetShaderMessages(shader);
            if (msgs != null && msgs.Length > 0)
            {
                foreach (ShaderMessage m in msgs)
                    Debug.Log("[CK3Builder] ShaderMsg [" + m.severity + "] " + shader.name + ":" + m.line + " " + m.message + " (" + m.messageDetails + ")");
            }
            if (ShaderUtil.ShaderHasError(shader))
                throw new InvalidOperationException("Shader has compilation errors: " + shader.name);
            Debug.Log("[CK3Builder] Shader compiled cleanly: " + shader.name + " (messages=" + (msgs != null ? msgs.Length : 0) + ")");
            return shader;
        }

        private static Dictionary<string, MapObjectTransform> ParseMapTableFile(string path)
        {
            Dictionary<string, MapObjectTransform> result = new Dictionary<string, MapObjectTransform>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(path)) return result;
            string text = File.ReadAllText(path, Encoding.UTF8);

            // Parse object={ ... } blocks using brace counting
            int idx = 0;
            while (true)
            {
                int objIdx = text.IndexOf("object", idx, StringComparison.OrdinalIgnoreCase);
                if (objIdx < 0) break;
                int openBrace = text.IndexOf('{', objIdx);
                if (openBrace < 0) break;
                int closeBrace = FindMatchingBrace(text, openBrace);
                if (closeBrace < 0) break;
                string block = text.Substring(openBrace + 1, closeBrace - openBrace - 1);
                idx = closeBrace + 1;

                Match nameMatch = Regex.Match(block, @"name\s*=\s*""([^""]+)""", RegexOptions.CultureInvariant);
                Match tfMatch = Regex.Match(block, @"transform\s*=\s*""([^""]+)""", RegexOptions.Singleline | RegexOptions.CultureInvariant);
                if (!nameMatch.Success || !tfMatch.Success) continue;

                string[] parts = tfMatch.Groups[1].Value.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 10) continue;
                Vector3 pos = new Vector3(
                    float.Parse(parts[0], CultureInfo.InvariantCulture),
                    float.Parse(parts[1], CultureInfo.InvariantCulture),
                    float.Parse(parts[2], CultureInfo.InvariantCulture));
                Vector3 scale = new Vector3(
                    float.Parse(parts[7], CultureInfo.InvariantCulture),
                    float.Parse(parts[8], CultureInfo.InvariantCulture),
                    float.Parse(parts[9], CultureInfo.InvariantCulture));
                result[nameMatch.Groups[1].Value] = new MapObjectTransform(nameMatch.Groups[1].Value, pos, scale);
            }
            return result;
        }

        private static EnvPreset ParseEnvironmentFile(
            string path,
            Vector3 defaultSunDir,
            Color defaultSunColor,
            float defaultSunIntensity,
            float defaultIblScale,
            float tunedExposure,
            float tunedContrast,
            float tunedPivot,
            Color ambientFill)
        {
            EnvPreset preset = new EnvPreset
            {
                SunDir = defaultSunDir,
                SunColor = defaultSunColor,
                SunIntensity = defaultSunIntensity,
                IblScale = defaultIblScale,
                Exposure = tunedExposure,
                Contrast = tunedContrast,
                Pivot = tunedPivot,
                AmbientFill = ambientFill,
                RawExposure = 2.0f,
                RawContrast = 1.0f
            };
            if (!File.Exists(path)) return preset;

            string text = File.ReadAllText(path, Encoding.UTF8);
            Match mIntensity = Regex.Match(text, @"(?m)^\s*sun_intensity\s*=\s*([-+\d\.]+)");
            if (mIntensity.Success) preset.SunIntensity = float.Parse(mIntensity.Groups[1].Value, CultureInfo.InvariantCulture);

            Match mHsv = Regex.Match(text, @"sun_color\s*=\s*hsv\s*\{\s*([-+\d\.]+)\s+([-+\d\.]+)\s+([-+\d\.]+)\s*\}");
            if (mHsv.Success)
            {
                preset.SunColor = Color.HSVToRGB(
                    float.Parse(mHsv.Groups[1].Value, CultureInfo.InvariantCulture),
                    float.Parse(mHsv.Groups[2].Value, CultureInfo.InvariantCulture),
                    float.Parse(mHsv.Groups[3].Value, CultureInfo.InvariantCulture));
            }

            Match mDir = Regex.Match(text, @"sun_direction\s*=\s*\{\s*([-+\d\.]+)\s+([-+\d\.]+)\s+([-+\d\.]+)\s*\}");
            if (mDir.Success)
            {
                preset.SunDir = new Vector3(
                    float.Parse(mDir.Groups[1].Value, CultureInfo.InvariantCulture),
                    float.Parse(mDir.Groups[2].Value, CultureInfo.InvariantCulture),
                    float.Parse(mDir.Groups[3].Value, CultureInfo.InvariantCulture));
            }

            Match mIbl = Regex.Match(text, @"(?m)^\s*cubemap_intensity\s*=\s*([-+\d\.]+)");
            if (mIbl.Success) preset.IblScale = float.Parse(mIbl.Groups[1].Value, CultureInfo.InvariantCulture);

            Match mExp = Regex.Match(text, @"(?m)^\s*exposure\s*=\s*([-+\d\.]+)");
            if (mExp.Success) preset.RawExposure = float.Parse(mExp.Groups[1].Value, CultureInfo.InvariantCulture);

            Match mCon = Regex.Match(text, @"(?m)^\s*contrast\s*=\s*([-+\d\.]+)");
            if (mCon.Success) preset.RawContrast = float.Parse(mCon.Groups[1].Value, CultureInfo.InvariantCulture);

            Match mPiv = Regex.Match(text, @"(?m)^\s*pivot\s*=\s*([-+\d\.]+)");
            if (mPiv.Success) preset.Pivot = float.Parse(mPiv.Groups[1].Value, CultureInfo.InvariantCulture);

            return preset;
        }

        private static void ApplyAssetMetadata(string sourceMeshPath, PdxModel model)
        {
            string assetPath = GetAssetMetadataPath(sourceMeshPath);
            if (!File.Exists(assetPath) || model == null || model.Parts.Count == 0)
                return;

            string text = File.ReadAllText(assetPath, Encoding.UTF8);
            List<string> blocks = ExtractNamedBlocks(text, "meshsettings");
            int count = Mathf.Min(blocks.Count, model.Parts.Count);
            for (int i = 0; i < count; i++)
            {
                string body = blocks[i];
                PdxMeshPart part = model.Parts[i];

                string name = ReadQuotedField(body, "name");
                string diffuse = ReadQuotedField(body, "texture_diffuse");
                string normal = ReadQuotedField(body, "texture_normal");
                string specular = ReadQuotedField(body, "texture_specular");
                string shader = ReadQuotedField(body, "shader");
                Match idxMatch = Regex.Match(body, @"(?:^|\s)index\s*=\s*(\d+)", RegexOptions.CultureInvariant);

                if (!string.IsNullOrWhiteSpace(name)) part.SettingsName = name;
                if (idxMatch.Success) part.Index = int.Parse(idxMatch.Groups[1].Value, CultureInfo.InvariantCulture);
                if (!string.IsNullOrWhiteSpace(diffuse)) part.DiffuseTexture = diffuse;
                if (!string.IsNullOrWhiteSpace(normal)) part.NormalTexture = normal;
                if (!string.IsNullOrWhiteSpace(specular)) part.SpecularTexture = specular;
                if (!string.IsNullOrWhiteSpace(shader)) part.ShaderName = shader;

                // Indexed extra textures (index = 6 detail, index = 7 lighting decal)
                foreach (Match tm in Regex.Matches(body, @"texture\s*=\s*\{\s*file\s*=\s*""([^""]+)""\s*index\s*=\s*(\d+)\s*\}", RegexOptions.CultureInvariant))
                {
                    string texFile = tm.Groups[1].Value;
                    int texIndex = int.Parse(tm.Groups[2].Value, CultureInfo.InvariantCulture);
                    if (texIndex == 6) part.DetailTexture = texFile;
                    else if (texIndex == 7) part.LightDecalTexture = texFile;
                }

                // additional_shader_defines block
                List<string> defineBlocks = ExtractNamedBlocks(body, "additional_shader_defines");
                foreach (string defBody in defineBlocks)
                {
                    if (defBody.IndexOf("BAKED_LIGHTING", StringComparison.OrdinalIgnoreCase) >= 0)
                        part.UseBakedLighting = true;
                    if (defBody.IndexOf("LIGHTING_DECAL", StringComparison.OrdinalIgnoreCase) >= 0)
                        part.UseLightingDecal = true;
                    if (defBody.IndexOf("FAKE_SCATTERING_EMISSIVE", StringComparison.OrdinalIgnoreCase) >= 0)
                        part.FakeScatteringEmissive = true;

                    Match mTiling = Regex.Match(defBody, @"""\s*TILING\s+float4\s*\(\s*([-+\d\.]+)f?\s*,\s*([-+\d\.]+)f?\s*,\s*([-+\d\.]+)f?\s*,\s*([-+\d\.]+)f?\s*\)\s*""", RegexOptions.CultureInvariant);
                    if (mTiling.Success)
                    {
                        part.HasTiling = true;
                        part.Tiling = new Vector4(
                            float.Parse(mTiling.Groups[1].Value, CultureInfo.InvariantCulture),
                            float.Parse(mTiling.Groups[2].Value, CultureInfo.InvariantCulture),
                            float.Parse(mTiling.Groups[3].Value, CultureInfo.InvariantCulture),
                            float.Parse(mTiling.Groups[4].Value, CultureInfo.InvariantCulture));
                    }

                    Match mDetailTiling = Regex.Match(defBody, @"""\s*DETAIL_TILING\s+float4\s*\(\s*([-+\d\.]+)f?\s*,\s*([-+\d\.]+)f?\s*,\s*([-+\d\.]+)f?\s*,\s*([-+\d\.]+)f?\s*\)\s*""", RegexOptions.CultureInvariant);
                    if (mDetailTiling.Success)
                    {
                        part.DetailTiling = new Vector4(
                            float.Parse(mDetailTiling.Groups[1].Value, CultureInfo.InvariantCulture),
                            float.Parse(mDetailTiling.Groups[2].Value, CultureInfo.InvariantCulture),
                            float.Parse(mDetailTiling.Groups[3].Value, CultureInfo.InvariantCulture),
                            float.Parse(mDetailTiling.Groups[4].Value, CultureInfo.InvariantCulture));
                    }

                    Match mDetailRough = Regex.Match(defBody, @"""\s*DETAIL_ROUGHNESS_STRENGTH\s+float\s*\(\s*([-+\d\.]+)f?\s*\)\s*""", RegexOptions.CultureInvariant);
                    if (mDetailRough.Success)
                        part.DetailRoughnessStrength = float.Parse(mDetailRough.Groups[1].Value, CultureInfo.InvariantCulture);

                    Match mDetailNorm = Regex.Match(defBody, @"""\s*DETAIL_NORMAL_STRENGTH\s+float\s*\(\s*([-+\d\.]+)f?\s*\)\s*""", RegexOptions.CultureInvariant);
                    if (mDetailNorm.Success)
                        part.DetailNormalStrength = float.Parse(mDetailNorm.Groups[1].Value, CultureInfo.InvariantCulture);
                }
            }
        }

        private static List<string> ExtractNamedBlocks(string text, string blockName)
        {
            List<string> results = new List<string>();
            Regex header = new Regex(@"\b" + Regex.Escape(blockName) + @"\s*=\s*\{", RegexOptions.CultureInvariant);
            int searchStart = 0;
            while (searchStart < text.Length)
            {
                Match m = header.Match(text, searchStart);
                if (!m.Success) break;
                int openBrace = m.Index + m.Length - 1;
                int closeBrace = FindMatchingBrace(text, openBrace);
                if (closeBrace < 0) break;
                results.Add(text.Substring(openBrace + 1, closeBrace - openBrace - 1));
                searchStart = closeBrace + 1;
            }
            return results;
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

        private static string ReadQuotedField(string body, string field)
        {
            Match m = Regex.Match(body, @"(?:^|\s)" + Regex.Escape(field) + @"\s*=\s*""([^""]+)""", RegexOptions.CultureInvariant);
            return m.Success ? m.Groups[1].Value : null;
        }

        private static string GetAssetMetadataPath(string sourceMeshPath)
        {
            const string suffix = ".mesh.ck3source";
            if (sourceMeshPath.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return sourceMeshPath.Substring(0, sourceMeshPath.Length - suffix.Length) + ".asset.ck3source";
            return Path.ChangeExtension(sourceMeshPath, ".asset");
        }

        private static void WriteMetricsJson(
            string outputPath,
            TabletopBuildInfo tgp,
            TabletopBuildInfo western,
            string[] explicitBundleAssets,
            long bundleBytes,
            List<FontVerifyInfo> fontResults,
            NaturalPropsBuildResult naturalProps,
            BuildingsBuildResult buildingsResult,
            Tier1AssetsBuildResult tier1Result,
            ShipsBuildResult shipsResult,
            Tier3BuildingsBuildResult tier3Result,
            Tier4BuildResult tier4Result)
        {
            FontVerifyInfo lxgw = fontResults.FirstOrDefault(f => f.Id == "cjk_lxgw");
            FontVerifyInfo fz = fontResults.FirstOrDefault(f => f.Id == "cjk_fzbeiwei");
            FontVerifyInfo king = fontResults.FirstOrDefault(f => f.Id == "latin_king_script");
            FontVerifyInfo fond = fontResults.FirstOrDefault(f => f.Id == "latin_fondamento");

            string recCjk = (lxgw != null && lxgw.UsableForCjk) ? lxgw.AssetPath : (fz != null ? fz.AssetPath : "");
            string recCjkFallback = (fz != null && fz.UsableForCjk) ? fz.AssetPath : recCjk;
            string recLatin = (king != null && king.UsableForLatin) ? king.AssetPath : (fond != null ? fond.AssetPath : "");
            string recLatinFallback = (fond != null && fond.UsableForLatin) ? fond.AssetPath : recLatin;

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine("  \"schemaVersion\": 10,");
            sb.AppendLine("  \"unityVersion\": \"2022.3.60f1\",");
            sb.AppendLine("  \"renderPipeline\": \"Built-in Forward\",");
            sb.AppendLine("  \"activeColorSpace\": \"" + PlayerSettings.colorSpace + "\",");
            sb.AppendLine("  \"bundleFileName\": \"" + BundleFileName + "\",");
            sb.AppendLine("  \"bundleSizeBytes\": " + bundleBytes + ",");
            sb.AppendLine("  \"coordinateSystem\": {");
            sb.AppendLine("    \"description\": \"Prefab local space: +X East, +Y Up, +Z North. CK3 canonical map center (4608, 3.92, 2304) sits at (0, 0, 0). 1.0 normalized unit = 9216 CK3 units. Rotate prefab by Quaternion.Euler(-90, 0, 0) to map CK3 +Y Up to WorldBox -Z (towards camera) and +Z North to WorldBox +Y North.\",");
            sb.AppendLine("    \"recommendedWorldBoxRotationEuler\": [-90.0, 0.0, 0.0],");
            sb.AppendLine("    \"ck3MapWidth\": " + F(Ck3MapWidth) + ",");
            sb.AppendLine("    \"ck3MapHeight\": " + F(Ck3MapHeight) + ",");
            sb.AppendLine("    \"ck3MapPlaneY\": " + F(Ck3MapPlaneY) + ",");
            sb.AppendLine("    \"ck3MapCenter\": " + V3(Ck3MapCenter) + ",");
            sb.AppendLine("    \"normalizationScale\": " + F8(NormalizationScale) + ",");
            sb.AppendLine("    \"normalizedMapWidth\": 1.0,");
            sb.AppendLine("    \"normalizedMapHeight\": 0.5,");
            sb.AppendLine("    \"normalizedMapPlaneY\": 0.0");
            sb.AppendLine("  },");
            sb.AppendLine("  \"terrain3DDefaults\": {");
            sb.AppendLine("    \"seaLevel\": 0.38,");
            sb.AppendLine("    \"elevationScale\": 15.0,");
            sb.AppendLine("    \"landHeightPower\": 1.35,");
            sb.AppendLine("    \"seaDepthScale\": 4.5,");
            sb.AppendLine("    \"skirtDepth\": 6.0,");
            sb.AppendLine("    \"heightFormula\": \"Land (h>=seaLevel): up = pow((h-seaLevel)/(1-seaLevel), landHeightPower) * elevationScale; Seafloor (h<seaLevel): up = -((seaLevel-h)/seaLevel) * seaDepthScale; WorldBox Z = -up * (1 - flatMapLerp)\"");
            sb.AppendLine("  },");
            sb.AppendLine("  \"bundleAssets\": {");
            sb.AppendLine("    \"tgpPrefab\": \"" + tgp.PrefabAssetPath.ToLowerInvariant() + "\",");
            sb.AppendLine("    \"westernPrefab\": \"" + western.PrefabAssetPath.ToLowerInvariant() + "\",");
            sb.AppendLine("    \"tabletopShader\": \"" + (AssetRoot + "/Shaders/CK3TabletopBuiltin.shader").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"frameShader\": \"" + (AssetRoot + "/Shaders/CK3MapDeskFrame.shader").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"flameShader\": \"" + (AssetRoot + "/Shaders/CK3CandleFlame.shader").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"paperMapShader\": \"" + (AssetRoot + "/Shaders/CK3WorldPaperMap.shader").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"mapNameInkShader\": \"" + (AssetRoot + "/Shaders/CK3MapNameInk.shader").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"terrain3DShader\": \"" + (AssetRoot + "/Shaders/CK3WorldTerrain3D.shader").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"water3DShader\": \"" + (AssetRoot + "/Shaders/CK3WorldWater3D.shader").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"nativeProvinceTerrainShader\": \"" + (AssetRoot + "/Shaders/CK3NativeProvinceTerrain.shader").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"tree3DShader\": \"" + (AssetRoot + "/Shaders/CK3Tree3DBuiltin.shader").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"cliff3DShader\": \"" + (AssetRoot + "/Shaders/CK3Cliff3DBuiltin.shader").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"volcanoLavaShader\": \"" + (AssetRoot + "/Shaders/CK3VolcanoLava3D.shader").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"volcanoPlumeShader\": \"" + (AssetRoot + "/Shaders/CK3VolcanoPlume.shader").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"building3DShader\": \"" + (AssetRoot + "/Shaders/CK3Building3DBuiltin.shader").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"ship3DShader\": \"" + (AssetRoot + "/Shaders/CK3Ship3DBuiltin.shader").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"warfare3DShader\": \"" + (AssetRoot + "/Shaders/CK3Warfare3DBuiltin.shader").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"volcanoPrefab\": \"" + naturalProps.VolcanoPrefabPath.ToLowerInvariant() + "\",");
            sb.AppendLine("    \"frameMaterialTgp\": \"" + (AssetRoot + "/Materials/Frame/CK3MapDeskFrame_TGP.mat").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"frameMaterialWestern\": \"" + (AssetRoot + "/Materials/Frame/CK3MapDeskFrame_Western.mat").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"frameMaterialOverlay\": \"" + (AssetRoot + "/Materials/Frame/CK3MapDeskFrame_Overlay.mat").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"candleFlameMaterial\": \"" + (AssetRoot + "/Materials/Frame/CK3CandleFlame.mat").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"paperMapMaterialTgp\": \"" + (AssetRoot + "/Materials/PaperMap/CK3WorldPaperMap_TGP.mat").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"paperMapMaterialWestern\": \"" + (AssetRoot + "/Materials/PaperMap/CK3WorldPaperMap_Western.mat").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"mapNameInkMaterialTgp\": \"" + (AssetRoot + "/Materials/MapName/CK3MapNameInk_TGP.mat").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"mapNameInkMaterialWestern\": \"" + (AssetRoot + "/Materials/MapName/CK3MapNameInk_Western.mat").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"terrain3DMaterialTgp\": \"" + (AssetRoot + "/Materials/Terrain3D/CK3WorldTerrain3D_TGP.mat").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"terrain3DMaterialWestern\": \"" + (AssetRoot + "/Materials/Terrain3D/CK3WorldTerrain3D_Western.mat").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"water3DMaterialTgp\": \"" + (AssetRoot + "/Materials/Terrain3D/CK3WorldWater3D_TGP.mat").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"water3DMaterialWestern\": \"" + (AssetRoot + "/Materials/Terrain3D/CK3WorldWater3D_Western.mat").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"nativeProvinceTerrainMaterial\": \"" + (AssetRoot + "/Materials/Terrain3D/CK3NativeProvinceTerrain.mat").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"envCubemap\": \"" + (AssetRoot + "/Textures/Env/castle_interior_01_fire.dds").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"paperTearMask\": \"" + (AssetRoot + "/Textures/MapFrame/paper_tear_mask.dds").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"surroundMask\": \"" + (AssetRoot + "/Textures/MapFrame/surround_mask.dds").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"surroundFade\": \"" + (AssetRoot + "/Textures/MapFrame/surround_fade.dds").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"roughTextureOverlay\": \"" + (AssetRoot + "/Textures/MapFrame/rough_texture_overlay.dds").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"parchmentDiffuse\": \"" + (AssetRoot + "/Textures/MapFrame/tabletop_parchment_01_diffuse.dds").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"parchmentNormal\": \"" + (AssetRoot + "/Textures/MapFrame/tabletop_parchment_01_normal.dds").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"fontCjkLxgw\": \"" + (AssetRoot + "/Fonts/LXGWZhenKaiGB_alphabet_removed.otf").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"fontCjkFzBeiwei\": \"" + (AssetRoot + "/Fonts/FZbeiwei.ttf").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"fontLatinKingScript\": \"" + (AssetRoot + "/Fonts/Paradox_King_Script.otf").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"fontLatinFondamento\": \"" + (AssetRoot + "/Fonts/Fondamento-Regular.ttf").ToLowerInvariant() + "\",");
            sb.AppendLine("    \"recommendedCjkFont\": \"" + recCjk + "\",");
            sb.AppendLine("    \"recommendedCjkFallbackFont\": \"" + recCjkFallback + "\",");
            sb.AppendLine("    \"recommendedLatinFont\": \"" + recLatin + "\",");
            sb.AppendLine("    \"recommendedLatinFallbackFont\": \"" + recLatinFallback + "\",");
            Tier1AssetEntry cloudEntry = tier1Result.AtmosphereTextures.FirstOrDefault(a => a.Name == "CK3Tex_CloudShadow");
            Tier1AssetEntry snowEntry = tier1Result.AtmosphereTextures.FirstOrDefault(a => a.Name == "CK3Tex_SnowMask");
            sb.AppendLine("    \"cloudShadowTex\": \"" + (cloudEntry != null ? cloudEntry.AssetPath.ToLowerInvariant() : "") + "\",");
            sb.AppendLine("    \"snowMaskTex\": \"" + (snowEntry != null ? snowEntry.AssetPath.ToLowerInvariant() : "") + "\"");
            sb.AppendLine("  },");
            sb.AppendLine("  \"fonts\": [");
            for (int f = 0; f < fontResults.Count; f++)
            {
                FontVerifyInfo fv = fontResults[f];
                sb.AppendLine("    {");
                sb.AppendLine("      \"id\": \"" + fv.Id + "\",");
                sb.AppendLine("      \"fontName\": \"" + EscapeJson(fv.FontName) + "\",");
                sb.AppendLine("      \"assetPath\": \"" + fv.AssetPath + "\",");
                sb.AppendLine("      \"usableForCjk\": " + (fv.UsableForCjk ? "true" : "false") + ",");
                sb.AppendLine("      \"usableForLatin\": " + (fv.UsableForLatin ? "true" : "false") + ",");
                sb.AppendLine("      \"cjkGlyphsVerified\": \"" + fv.CjkMatched + "/" + fv.CjkTotal + "\",");
                sb.AppendLine("      \"latinGlyphsVerified\": \"" + fv.LatinMatched + "/" + fv.LatinTotal + "\",");
                sb.AppendLine("      \"sampleCjkGlyphSize\": [" + fv.SampleCjkWidth + ", " + fv.SampleCjkHeight + "],");
                sb.AppendLine("      \"sampleLatinGlyphSize\": [" + fv.SampleLatinWidth + ", " + fv.SampleLatinHeight + "],");
                sb.AppendLine("      \"atlasSize\": \"" + fv.AtlasSize + "\"");
                sb.AppendLine("    }" + (f + 1 < fontResults.Count ? "," : ""));
            }
            sb.AppendLine("  ],");
            sb.Append("  \"tgp\": ");
            AppendTabletopJson(sb, tgp, "  ");
            sb.AppendLine(",");
            sb.Append("  \"western\": ");
            AppendTabletopJson(sb, western, "  ");
            sb.AppendLine(",");
            sb.Append("  \"naturalProps\": ");
            AppendNaturalPropsJson(sb, naturalProps, "  ");
            sb.AppendLine(",");
            sb.Append("  \"buildings3D\": ");
            AppendBuildingsJson(sb, buildingsResult, "  ");
            sb.AppendLine(",");
            sb.Append("  \"tier1Assets\": ");
            AppendTier1AssetsJson(sb, tier1Result, "  ");
            sb.AppendLine(",");
            sb.Append("  \"ships3D\": ");
            AppendShipsJson(sb, shipsResult, "  ");
            sb.AppendLine(",");
            sb.Append("  \"tier3Assets\": ");
            AppendTier3Json(sb, tier3Result, "  ");
            sb.AppendLine(",");
            sb.Append("  \"tier4Assets\": ");
            AppendTier4Json(sb, tier4Result, "  ");
            sb.AppendLine();
            sb.AppendLine("}");

            Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
            File.WriteAllText(outputPath, sb.ToString(), new UTF8Encoding(false));
        }

        private static void AppendTabletopJson(StringBuilder sb, TabletopBuildInfo info, string indent)
        {
            string i1 = indent + "  ";
            string i2 = indent + "    ";
            Vector2 safeSize = info.SafeClearMaxNorm - info.SafeClearMinNorm;
            Vector2 safeCenter = (info.SafeClearMinNorm + info.SafeClearMaxNorm) * 0.5f;

            sb.AppendLine("{");
            sb.AppendLine(i1 + "\"prefabName\": \"" + info.PrefabName + "\",");
            sb.AppendLine(i1 + "\"prefabAssetPath\": \"" + info.PrefabAssetPath.ToLowerInvariant() + "\",");
            sb.AppendLine(i1 + "\"cubemapAssetPath\": \"" + info.CubemapAssetPath.ToLowerInvariant() + "\",");
            sb.AppendLine(i1 + "\"cubemapNote\": \"" + EscapeJson(info.CubemapNote) + "\",");
            sb.AppendLine(i1 + "\"mapWidth\": 1.0,");
            sb.AppendLine(i1 + "\"mapHeight\": 0.5,");
            sb.AppendLine(i1 + "\"mapPlaneY\": 0.0,");
            sb.AppendLine(i1 + "\"mapSurfaceY\": " + F6(info.TableSurfaceYNormalized) + ",");
            sb.AppendLine(i1 + "\"mapSurfaceYCk3\": " + F(info.TableSurfaceYCk3) + ",");
            sb.AppendLine(i1 + "\"floorY\": " + F6(info.FloorYNormalized) + ",");
            sb.AppendLine(i1 + "\"floorYCk3\": " + F(info.FloorYCk3) + ",");
            sb.AppendLine(i1 + "\"safeClearMapRect\": {");
            sb.AppendLine(i2 + "\"minX\": " + F6(info.SafeClearMinNorm.x) + ",");
            sb.AppendLine(i2 + "\"maxX\": " + F6(info.SafeClearMaxNorm.x) + ",");
            sb.AppendLine(i2 + "\"minZ\": " + F6(info.SafeClearMinNorm.y) + ",");
            sb.AppendLine(i2 + "\"maxZ\": " + F6(info.SafeClearMaxNorm.y) + ",");
            sb.AppendLine(i2 + "\"width\": " + F6(safeSize.x) + ",");
            sb.AppendLine(i2 + "\"height\": " + F6(safeSize.y) + ",");
            sb.AppendLine(i2 + "\"centerOffsetXZ\": [" + F6(safeCenter.x) + ", " + F6(safeCenter.y) + "]");
            sb.AppendLine(i1 + "},");
            sb.AppendLine(i1 + "\"tableOuterBoundsMin\": " + V3F6(info.TableOuterBoundsMinNorm) + ",");
            sb.AppendLine(i1 + "\"tableOuterBoundsMax\": " + V3F6(info.TableOuterBoundsMaxNorm) + ",");
            sb.AppendLine(i1 + "\"boundsWithoutFloorMin\": " + V3F6(info.NoFloorBoundsMinNorm) + ",");
            sb.AppendLine(i1 + "\"boundsWithoutFloorMax\": " + V3F6(info.NoFloorBoundsMaxNorm) + ",");
            sb.AppendLine(i1 + "\"totalBoundsMin\": " + V3F6(info.TotalBoundsMinNorm) + ",");
            sb.AppendLine(i1 + "\"totalBoundsMax\": " + V3F6(info.TotalBoundsMaxNorm) + ",");
            sb.AppendLine(i1 + "\"totalBoundsMinCk3\": " + V3(info.TotalBoundsMinCk3) + ",");
            sb.AppendLine(i1 + "\"totalBoundsMaxCk3\": " + V3(info.TotalBoundsMaxCk3) + ",");
            sb.AppendLine(i1 + "\"environment\": {");
            sb.AppendLine(i2 + "\"sunDir\": " + V3(info.Env.SunDir) + ",");
            sb.AppendLine(i2 + "\"sunColorRgba\": [" + F(info.Env.SunColor.r) + ", " + F(info.Env.SunColor.g) + ", " + F(info.Env.SunColor.b) + ", 1.0],");
            sb.AppendLine(i2 + "\"sunIntensity\": " + F(info.Env.SunIntensity) + ",");
            sb.AppendLine(i2 + "\"iblScale\": " + F(info.Env.IblScale) + ",");
            sb.AppendLine(i2 + "\"exposure\": " + F(info.Env.Exposure) + ",");
            sb.AppendLine(i2 + "\"contrast\": " + F(info.Env.Contrast) + ",");
            sb.AppendLine(i2 + "\"pivot\": " + F(info.Env.Pivot) + ",");
            sb.AppendLine(i2 + "\"ambientFill\": [" + F(info.Env.AmbientFill.r) + ", " + F(info.Env.AmbientFill.g) + ", " + F(info.Env.AmbientFill.b) + ", 1.0]");
            sb.AppendLine(i1 + "},");

            sb.AppendLine(i1 + "\"parts\": [");
            for (int p = 0; p < info.Parts.Count; p++)
            {
                PartMetric pm = info.Parts[p];
                sb.AppendLine(i2 + "{");
                sb.AppendLine(i2 + "  \"name\": \"" + pm.Name + "\",");
                sb.AppendLine(i2 + "  \"vertexCount\": " + pm.VertexCount + ",");
                sb.AppendLine(i2 + "  \"triangleCount\": " + pm.TriangleCount + ",");
                sb.AppendLine(i2 + "  \"subMeshCount\": " + pm.SubMeshCount + ",");
                sb.AppendLine(i2 + "  \"normalizedLocalPosition\": " + V3F6(pm.NormalizedLocalPosition) + ",");
                sb.AppendLine(i2 + "  \"normalizedBoundsMin\": " + V3F6(pm.NormalizedBoundsMin) + ",");
                sb.AppendLine(i2 + "  \"normalizedBoundsMax\": " + V3F6(pm.NormalizedBoundsMax) + ",");
                sb.AppendLine(i2 + "  \"ck3BoundsMin\": " + V3(pm.Ck3BoundsMin) + ",");
                sb.AppendLine(i2 + "  \"ck3BoundsMax\": " + V3(pm.Ck3BoundsMax));
                sb.AppendLine(i2 + "}" + (p + 1 < info.Parts.Count ? "," : ""));
            }
            sb.AppendLine(i1 + "],");

            sb.AppendLine(i1 + "\"candleLocators\": [");
            for (int c = 0; c < info.CandleLocators.Count; c++)
            {
                CandleLocatorMetric cl = info.CandleLocators[c];
                sb.AppendLine(i2 + "{");
                sb.AppendLine(i2 + "  \"name\": \"" + cl.Name + "\",");
                sb.AppendLine(i2 + "  \"localPosition\": " + V3F6(cl.LocalPosition) + ",");
                sb.AppendLine(i2 + "  \"ck3WorldPosition\": " + V3(cl.Ck3WorldPosition));
                sb.AppendLine(i2 + "}" + (c + 1 < info.CandleLocators.Count ? "," : ""));
            }
            sb.AppendLine(i1 + "]");
            sb.Append(indent + "}");
        }

        private static void AppendTier1AssetsJson(StringBuilder sb, Tier1AssetsBuildResult tier1, string indent)
        {
            string i1 = indent + "  ";
            string i2 = indent + "    ";
            sb.AppendLine("{");
            sb.AppendLine(i1 + "\"globalUniforms\": [\"_CK3SnowAmount\", \"_CK3NightAmount\", \"_CK3AgeTint\", \"_CK3CloudShadowStrength\", \"_CK3CloudShadowTex\", \"_CK3SnowMaskTex\"],");
            sb.AppendLine(i1 + "\"atmosphereTextures\": [");
            for (int i = 0; i < tier1.AtmosphereTextures.Count; i++)
            {
                Tier1AssetEntry e = tier1.AtmosphereTextures[i];
                sb.AppendLine(i2 + "{ \"name\": \"" + e.Name + "\", \"assetPath\": \"" + e.AssetPath.ToLowerInvariant() + "\", \"width\": " + e.Width + ", \"height\": " + e.Height + ", \"sourceKind\": \"" + EscapeJson(e.SourceKind) + "\" }" + (i + 1 < tier1.AtmosphereTextures.Count ? "," : ""));
            }
            sb.AppendLine(i1 + "],");
            sb.AppendLine(i1 + "\"uiIcons\": [");
            for (int i = 0; i < tier1.UiIcons.Count; i++)
            {
                Tier1AssetEntry e = tier1.UiIcons[i];
                sb.AppendLine(i2 + "{ \"name\": \"" + e.Name + "\", \"category\": \"" + e.Category + "\", \"assetPath\": \"" + e.AssetPath.ToLowerInvariant() + "\", \"width\": " + e.Width + ", \"height\": " + e.Height + ", \"sourceKind\": \"" + EscapeJson(e.SourceKind) + "\" }" + (i + 1 < tier1.UiIcons.Count ? "," : ""));
            }
            sb.AppendLine(i1 + "]");
            sb.Append(indent + "}");
        }

        private static void AppendShipsJson(StringBuilder sb, ShipsBuildResult ships, string indent)
        {
            string i1 = indent + "  ";
            string i2 = indent + "    ";
            sb.AppendLine("{");
            sb.AppendLine(i1 + "\"orientationNote\": \"All 7 ship prefabs are pre-oriented directly in WorldBox space: bow faces +X (angle=0 deg), deck/masts rise toward -Z (up), waterline at Z=0, normalized lengthX=1.0. Rotate by Quaternion.Euler(0, 0, angleDeg) around WorldBox Z axis (plus optional gentle wave roll/pitch).\",");
            sb.AppendLine(i1 + "\"shaderName\": \"" + CK3ShipsBuilder.ShaderShip3DName + "\",");
            sb.AppendLine(i1 + "\"instanceProps\": [\"_KingColor\", \"_FadeAlpha\"],");
            sb.AppendLine(i1 + "\"items\": [");
            for (int i = 0; i < ships.Ships.Count; i++)
            {
                ShipAssetMetric s = ships.Ships[i];
                sb.AppendLine(i2 + "{");
                sb.AppendLine(i2 + "  \"id\": \"" + s.Id + "\",");
                sb.AppendLine(i2 + "  \"cultureGroup\": \"" + s.CultureGroup + "\",");
                sb.AppendLine(i2 + "  \"prefabAssetPath\": \"" + s.PrefabAssetPath.ToLowerInvariant() + "\",");
                sb.AppendLine(i2 + "  \"meshAssetPath\": \"" + s.MeshAssetPath.ToLowerInvariant() + "\",");
                sb.AppendLine(i2 + "  \"vertexCount\": " + s.VertexCount + ",");
                sb.AppendLine(i2 + "  \"triangleCount\": " + s.TriangleCount + ",");
                sb.AppendLine(i2 + "  \"subMeshCount\": " + s.SubMeshCount + ",");
                sb.AppendLine(i2 + "  \"normalizedLengthX\": " + F6(s.NormalizedLengthX) + ",");
                sb.AppendLine(i2 + "  \"normalizedBeamY\": " + F6(s.NormalizedBeamY) + ",");
                sb.AppendLine(i2 + "  \"normalizedMastHeightNegZ\": " + F6(s.NormalizedMastHeightNegZ) + ",");
                sb.AppendLine(i2 + "  \"normalizedDraftPosZ\": " + F6(s.NormalizedDraftPosZ) + ",");
                sb.AppendLine(i2 + "  \"rawLengthCk3\": " + F(s.RawLengthCk3) + ",");
                sb.AppendLine(i2 + "  \"normalizationScale\": " + F6(s.NormalizationScale) + ",");
                sb.AppendLine(i2 + "  \"normalizedBoundsMin\": " + V3F6(s.NormalizedBoundsMin) + ",");
                sb.AppendLine(i2 + "  \"normalizedBoundsMax\": " + V3F6(s.NormalizedBoundsMax));
                sb.AppendLine(i2 + "}" + (i + 1 < ships.Ships.Count ? "," : ""));
            }
            sb.AppendLine(i1 + "]");
            sb.Append(indent + "}");
        }

        private static void AppendTier3Json(StringBuilder sb, Tier3BuildingsBuildResult tier3, string indent)
        {
            string i1 = indent + "  ";
            string i2 = indent + "    ";
            sb.AppendLine("{");
            sb.AppendLine(i1 + "\"orientationNote\": \"All 28 Tier 3 prefabs share the exact same local +Y Up, ground pivot localY=0 convention as existing CK3Bldg_* buildings: instantiate with Quaternion.Euler(-90, yawDeg, 0) to stand upright along WorldBox -Z. Bridges & walls align along local +X. Wonders are pre-baked to 2.5..3.6 tile landmark footprint.\",");
            sb.AppendLine(i1 + "\"items\": [");
            for (int i = 0; i < tier3.Items.Count; i++)
            {
                Tier3BuildingMetric b = tier3.Items[i];
                sb.AppendLine(i2 + "{");
                sb.AppendLine(i2 + "  \"id\": \"" + b.Id + "\",");
                sb.AppendLine(i2 + "  \"category\": \"" + b.Category + "\",");
                sb.AppendLine(i2 + "  \"archStyle\": \"" + b.ArchStyle + "\",");
                sb.AppendLine(i2 + "  \"prefabAssetPath\": \"" + b.PrefabAssetPath.ToLowerInvariant() + "\",");
                sb.AppendLine(i2 + "  \"meshAssetPath\": \"" + b.MeshAssetPath.ToLowerInvariant() + "\",");
                if (!string.IsNullOrEmpty(b.Lod1MeshAssetPath))
                {
                    sb.AppendLine(i2 + "  \"lod1MeshAssetPath\": \"" + b.Lod1MeshAssetPath.ToLowerInvariant() + "\",");
                    sb.AppendLine(i2 + "  \"lod1TriangleCount\": " + b.Lod1TriangleCount + ",");
                }
                sb.AppendLine(i2 + "  \"vertexCount\": " + b.VertexCount + ",");
                sb.AppendLine(i2 + "  \"triangleCount\": " + b.TriangleCount + ",");
                sb.AppendLine(i2 + "  \"subMeshCount\": " + b.SubMeshCount + ",");
                sb.AppendLine(i2 + "  \"normalizedFootprint\": " + F6(b.NormalizedFootprint) + ",");
                sb.AppendLine(i2 + "  \"normalizedHeight\": " + F6(b.NormalizedHeight) + ",");
                sb.AppendLine(i2 + "  \"normalizedBoundsMin\": " + V3F6(b.NormalizedBoundsMin) + ",");
                sb.AppendLine(i2 + "  \"normalizedBoundsMax\": " + V3F6(b.NormalizedBoundsMax));
                sb.AppendLine(i2 + "}" + (i + 1 < tier3.Items.Count ? "," : ""));
            }
            sb.AppendLine(i1 + "]");
            sb.Append(indent + "}");
        }

        private static void AppendTier4Json(StringBuilder sb, Tier4BuildResult tier4, string indent)
        {
            string i1 = indent + "  ";
            string i2 = indent + "    ";
            sb.AppendLine("{");
            sb.AppendLine(i1 + "\"orientationNote\": \"All 11 Tier 4 prefabs use local +Y Up, ground pivot localY=0 (instantiate with Quaternion.Euler(-90, yawDeg, 0)). March arrow and all 8 siege engines face strictly +X. Supports _KingColor & _SelectGlow instanced props.\",");
            sb.AppendLine(i1 + "\"occupationChannel\": \"_HighlightTex.b (>0.18 renders crisp 45-deg crimson/gold diagonal occupation hatching in both CK3WorldTerrain3D and CK3WorldPaperMap)\",");
            sb.AppendLine(i1 + "\"models\": [");
            for (int i = 0; i < tier4.Models.Count; i++)
            {
                Tier4ModelMetric m = tier4.Models[i];
                sb.AppendLine(i2 + "{ \"id\": \"" + m.Id + "\", \"category\": \"" + m.Category + "\", \"style\": \"" + m.Style + "\", \"prefabAssetPath\": \"" + m.PrefabAssetPath.ToLowerInvariant() + "\", \"tris\": " + m.TriangleCount + ", \"footprint\": " + F6(m.NormalizedFootprint) + ", \"height\": " + F6(m.NormalizedHeight) + " }" + (i + 1 < tier4.Models.Count ? "," : ""));
            }
            sb.AppendLine(i1 + "],");
            sb.AppendLine(i1 + "\"textures\": [");
            for (int i = 0; i < tier4.Textures.Count; i++)
            {
                Tier4TextureMetric t = tier4.Textures[i];
                sb.AppendLine(i2 + "{ \"name\": \"" + t.Name + "\", \"category\": \"" + t.Category + "\", \"assetPath\": \"" + t.AssetPath.ToLowerInvariant() + "\", \"width\": " + t.Width + ", \"height\": " + t.Height + ", \"sourceKind\": \"" + EscapeJson(t.SourceKind) + "\" }" + (i + 1 < tier4.Textures.Count ? "," : ""));
            }
            sb.AppendLine(i1 + "]");
            sb.Append(indent + "}");
        }

        private static void AppendNaturalPropsJson(StringBuilder sb, NaturalPropsBuildResult props, string indent)
        {
            string i1 = indent + "  ";
            string i2 = indent + "    ";
            sb.AppendLine("{");
            sb.AppendLine(i1 + "\"orientationNote\": \"All tree meshes, cliff meshes, and CK3Volcano3D.prefab sit with base pivot at localY=0 and rise toward +Y. Instantiate with Quaternion.Euler(-90, yawDeg, 0) to stand upright along WorldBox -Z (towards camera).\",");
            sb.AppendLine(i1 + "\"trees\": [");
            for (int t = 0; t < props.Trees.Count; t++)
            {
                PropAssetMetric m = props.Trees[t];
                sb.AppendLine(i2 + "{");
                sb.AppendLine(i2 + "  \"id\": \"" + m.Id + "\",");
                sb.AppendLine(i2 + "  \"meshAssetPath\": \"" + m.MeshAssetPath.ToLowerInvariant() + "\",");
                sb.AppendLine(i2 + "  \"materialAssetPath\": \"" + m.MaterialAssetPath.ToLowerInvariant() + "\",");
                sb.AppendLine(i2 + "  \"vertexCount\": " + m.VertexCount + ",");
                sb.AppendLine(i2 + "  \"triangleCount\": " + m.TriangleCount + ",");
                sb.AppendLine(i2 + "  \"normalizedHeight\": " + F6(m.NormalizedHeight) + ",");
                sb.AppendLine(i2 + "  \"normalizedWidth\": " + F6(m.NormalizedWidth) + ",");
                sb.AppendLine(i2 + "  \"normalizedBoundsMin\": " + V3F6(m.NormalizedBoundsMin) + ",");
                sb.AppendLine(i2 + "  \"normalizedBoundsMax\": " + V3F6(m.NormalizedBoundsMax));
                sb.AppendLine(i2 + "}" + (t + 1 < props.Trees.Count ? "," : ""));
            }
            sb.AppendLine(i1 + "],");
            sb.AppendLine(i1 + "\"bushes\": [");
            for (int b = 0; b < props.Bushes.Count; b++)
            {
                PropAssetMetric m = props.Bushes[b];
                sb.AppendLine(i2 + "{");
                sb.AppendLine(i2 + "  \"id\": \"" + m.Id + "\",");
                sb.AppendLine(i2 + "  \"meshAssetPath\": \"" + m.MeshAssetPath.ToLowerInvariant() + "\",");
                sb.AppendLine(i2 + "  \"materialAssetPath\": \"" + m.MaterialAssetPath.ToLowerInvariant() + "\",");
                sb.AppendLine(i2 + "  \"vertexCount\": " + m.VertexCount + ",");
                sb.AppendLine(i2 + "  \"triangleCount\": " + m.TriangleCount + ",");
                sb.AppendLine(i2 + "  \"normalizedHeight\": " + F6(m.NormalizedHeight) + ",");
                sb.AppendLine(i2 + "  \"normalizedWidth\": " + F6(m.NormalizedWidth) + ",");
                sb.AppendLine(i2 + "  \"normalizedBoundsMin\": " + V3F6(m.NormalizedBoundsMin) + ",");
                sb.AppendLine(i2 + "  \"normalizedBoundsMax\": " + V3F6(m.NormalizedBoundsMax));
                sb.AppendLine(i2 + "}" + (b + 1 < props.Bushes.Count ? "," : ""));
            }
            sb.AppendLine(i1 + "],");
            sb.AppendLine(i1 + "\"cliffs\": [");
            for (int c = 0; c < props.Cliffs.Count; c++)
            {
                PropAssetMetric m = props.Cliffs[c];
                sb.AppendLine(i2 + "{");
                sb.AppendLine(i2 + "  \"id\": \"" + m.Id + "\",");
                sb.AppendLine(i2 + "  \"meshAssetPath\": \"" + m.MeshAssetPath.ToLowerInvariant() + "\",");
                sb.AppendLine(i2 + "  \"materialAssetPath\": \"" + m.MaterialAssetPath.ToLowerInvariant() + "\",");
                sb.AppendLine(i2 + "  \"vertexCount\": " + m.VertexCount + ",");
                sb.AppendLine(i2 + "  \"triangleCount\": " + m.TriangleCount + ",");
                sb.AppendLine(i2 + "  \"normalizedHeight\": " + F6(m.NormalizedHeight) + ",");
                sb.AppendLine(i2 + "  \"normalizedWidth\": " + F6(m.NormalizedWidth) + ",");
                sb.AppendLine(i2 + "  \"normalizedBoundsMin\": " + V3F6(m.NormalizedBoundsMin) + ",");
                sb.AppendLine(i2 + "  \"normalizedBoundsMax\": " + V3F6(m.NormalizedBoundsMax));
                sb.AppendLine(i2 + "}" + (c + 1 < props.Cliffs.Count ? "," : ""));
            }
            sb.AppendLine(i1 + "],");
            sb.AppendLine(i1 + "\"volcano\": {");
            sb.AppendLine(i2 + "\"prefabAssetPath\": \"" + props.VolcanoPrefabPath.ToLowerInvariant() + "\",");
            sb.AppendLine(i2 + "\"normalizedBoundsMin\": " + V3F6(props.VolcanoBoundsMin) + ",");
            sb.AppendLine(i2 + "\"normalizedBoundsMax\": " + V3F6(props.VolcanoBoundsMax) + ",");
            sb.AppendLine(i2 + "\"coneHeight\": 0.98,");
            sb.AppendLine(i2 + "\"baseRadius\": 1.18,");
            sb.AppendLine(i2 + "\"plumeTopY\": 2.45");
            sb.AppendLine(i1 + "}");
            sb.Append(indent + "}");
        }

        private static void AppendBuildingsJson(StringBuilder sb, BuildingsBuildResult bldgs, string indent)
        {
            string i1 = indent + "  ";
            string i2 = indent + "    ";
            sb.AppendLine("{");
            sb.AppendLine(i1 + "\"orientationNote\": \"All 13 3D buildings sit with exact ground/water pivot at localY=0 (buried foundations/pilings extend to Y<0 so buildings never float on 3D slopes), normalized to max(footprintX, footprintZ)=1.0, rising toward +Y. Instantiate with Quaternion.Euler(-90, yawDeg, 0) to stand upright along WorldBox -Z (towards camera).\",");
            sb.AppendLine(i1 + "\"shaderName\": \"" + CK3BuildingsBuilder.ShaderBuilding3DName + "\",");
            sb.AppendLine(i1 + "\"items\": [");
            for (int idx = 0; idx < bldgs.Buildings.Count; idx++)
            {
                BuildingAssetMetric m = bldgs.Buildings[idx];
                sb.AppendLine(i2 + "{");
                sb.AppendLine(i2 + "  \"id\": \"" + m.Id + "\",");
                sb.AppendLine(i2 + "  \"style\": \"" + m.Style + "\",");
                sb.AppendLine(i2 + "  \"meshAssetPath\": \"" + (m.MeshAssetPath ?? "").ToLowerInvariant() + "\",");
                sb.AppendLine(i2 + "  \"lod1MeshAssetPath\": \"" + (m.Lod1MeshAssetPath ?? "").ToLowerInvariant() + "\",");
                sb.AppendLine(i2 + "  \"materialAssetPath\": \"" + (m.MaterialAssetPath ?? "").ToLowerInvariant() + "\",");
                sb.AppendLine(i2 + "  \"prefabAssetPath\": \"" + (m.PrefabAssetPath ?? "").ToLowerInvariant() + "\",");
                sb.AppendLine(i2 + "  \"vertexCount\": " + m.VertexCount + ",");
                sb.AppendLine(i2 + "  \"triangleCount\": " + m.TriangleCount + ",");
                sb.AppendLine(i2 + "  \"normalizedHeightAboveGround\": " + F6(m.NormalizedHeight) + ",");
                sb.AppendLine(i2 + "  \"normalizedFootprint\": " + F6(m.NormalizedFootprint) + ",");
                sb.AppendLine(i2 + "  \"normalizedBoundsMin\": " + V3F6(m.NormalizedBoundsMin) + ",");
                sb.AppendLine(i2 + "  \"normalizedBoundsMax\": " + V3F6(m.NormalizedBoundsMax));
                sb.AppendLine(i2 + "}" + (idx + 1 < bldgs.Buildings.Count ? "," : ""));
            }
            sb.AppendLine(i1 + "]");
            sb.Append(indent + "}");
        }

        private static string F(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);
        private static string F6(float v) => v.ToString("0.######", CultureInfo.InvariantCulture);
        private static string F8(float v) => v.ToString("0.########", CultureInfo.InvariantCulture);
        private static string V3(Vector3 v) => "[" + F(v.x) + ", " + F(v.y) + ", " + F(v.z) + "]";
        private static string V3F6(Vector3 v) => "[" + F6(v.x) + ", " + F6(v.y) + ", " + F6(v.z) + "]";
        private static string EscapeJson(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");

        private static string AssetPathToFullPath(string assetPath)
        {
            return Path.Combine(Application.dataPath, assetPath.Substring("Assets/".Length).Replace('/', Path.DirectorySeparatorChar));
        }

        internal static void EnsureFolder(string assetPath)
        {
            string[] segments = assetPath.Split('/');
            string current = segments[0];
            for (int i = 1; i < segments.Length; i++)
            {
                string next = current + "/" + segments[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(current, segments[i]);
                current = next;
            }
        }

        // ---------------- Data Structures ----------------

        private class FontVerifyInfo
        {
            public string Id;
            public string FontName;
            public string AssetPath;
            public int CjkMatched;
            public int CjkTotal;
            public int LatinMatched;
            public int LatinTotal;
            public int SampleCjkWidth;
            public int SampleCjkHeight;
            public int SampleLatinWidth;
            public int SampleLatinHeight;
            public string AtlasSize;
            public bool UsableForCjk;
            public bool UsableForLatin;
        }

        private struct MapObjectTransform
        {
            public string Name;
            public Vector3 Position;
            public Vector3 Scale;
            public MapObjectTransform(string name, Vector3 pos, Vector3 scale) { Name = name; Position = pos; Scale = scale; }
        }

        private struct ModelPartSpec
        {
            public string ChildName;
            public string MeshSourcePath;
            public MapObjectTransform Transform;
            public bool IsFloor;
            public bool IsTableBody;
            public ModelPartSpec(string childName, string meshSourcePath, MapObjectTransform tf, bool isFloor, bool isTableBody)
            {
                ChildName = childName; MeshSourcePath = meshSourcePath; Transform = tf; IsFloor = isFloor; IsTableBody = isTableBody;
            }
        }

        private class EnvPreset
        {
            public Vector3 SunDir;
            public Color SunColor;
            public float SunIntensity;
            public float IblScale;
            public float Exposure;
            public float Contrast;
            public float Pivot;
            public Color AmbientFill;
            public float RawExposure;
            public float RawContrast;
        }

        private class PartMetric
        {
            public string Name;
            public int VertexCount;
            public int TriangleCount;
            public int SubMeshCount;
            public Vector3 Ck3Origin;
            public Vector3 Ck3Scale;
            public Vector3 NormalizedLocalPosition;
            public Vector3 Ck3BoundsMin;
            public Vector3 Ck3BoundsMax;
            public Vector3 NormalizedBoundsMin;
            public Vector3 NormalizedBoundsMax;
        }

        private class CandleLocatorMetric
        {
            public string Name;
            public Vector3 LocalPosition;
            public Vector3 Ck3WorldPosition;
        }

        private class TabletopBuildInfo
        {
            public string PrefabName;
            public string PrefabAssetPath;
            public string CubemapAssetPath;
            public string CubemapNote;
            public EnvPreset Env;
            public float TableSurfaceYCk3;
            public float TableSurfaceYNormalized;
            public float FloorYCk3;
            public float FloorYNormalized;
            public Vector2 SafeClearMinNorm;
            public Vector2 SafeClearMaxNorm;
            public Vector3 TableOuterBoundsMinNorm;
            public Vector3 TableOuterBoundsMaxNorm;
            public Vector3 NoFloorBoundsMinCk3;
            public Vector3 NoFloorBoundsMaxCk3;
            public Vector3 NoFloorBoundsMinNorm;
            public Vector3 NoFloorBoundsMaxNorm;
            public Vector3 TotalBoundsMinCk3;
            public Vector3 TotalBoundsMaxCk3;
            public Vector3 TotalBoundsMinNorm;
            public Vector3 TotalBoundsMaxNorm;
            public List<PartMetric> Parts = new List<PartMetric>();
            public List<CandleLocatorMetric> CandleLocators = new List<CandleLocatorMetric>();
        }

        private sealed class PdxModel
        {
            public readonly List<PdxMeshPart> Parts = new List<PdxMeshPart>();
            public readonly List<PdxLocator> Locators = new List<PdxLocator>();
        }

        private sealed class PdxMeshPart
        {
            public string SettingsName;
            public int Index;
            public Vector3[] Positions;
            public Vector3[] Normals;
            public Vector4[] Tangents;
            public Vector2[] Uvs;
            public int[] Indices;
            public string DiffuseTexture;
            public string NormalTexture;
            public string SpecularTexture;
            public string ShaderName;
            public string DetailTexture;
            public Vector4 DetailTiling = new Vector4(1, 1, 0, 0);
            public float DetailRoughnessStrength;
            public float DetailNormalStrength;
            public string LightDecalTexture;
            public bool UseBakedLighting;
            public bool UseLightingDecal;
            public bool FakeScatteringEmissive;
            public bool HasTiling;
            public Vector4 Tiling = new Vector4(1, 1, 0, 0);
        }

        private sealed class PdxLocator
        {
            public string Name;
            public Vector3 RawPosition;
            public bool HasTxMatrix;
            public Vector3 TxPosition;
            public Vector3 EffectiveLocalPosition => HasTxMatrix ? TxPosition : RawPosition;
        }

        // ---------------- PDX Binary Mesh Decoder (geometry + exact !tx locators) ----------------

        private static class PdxBinaryMeshReader
        {
            public static PdxModel Read(string path)
            {
                byte[] bytes = File.ReadAllBytes(path);
                if (bytes.Length < 14 || Encoding.ASCII.GetString(bytes, 6, 8) != "pdxasset")
                    throw new InvalidDataException("Unsupported CK3 pdxasset mesh: " + path);

                int locatorSectionOffset = IndexOfAscii(bytes, "[locator\0");
                int geomStopOffset = locatorSectionOffset > 0 ? locatorSectionOffset : bytes.Length;

                PdxModel model = new PdxModel();
                PdxMeshPart current = null;
                int offset = 0;

                while (offset < geomStopOffset - 8)
                {
                    if (bytes[offset] != (byte)'!')
                    {
                        offset++;
                        continue;
                    }

                    int keyLength = bytes[offset + 1];
                    int headerEnd = offset + 7 + keyLength;
                    if (keyLength <= 0 || keyLength > 32 || headerEnd > geomStopOffset)
                    {
                        offset++;
                        continue;
                    }

                    string key = Encoding.ASCII.GetString(bytes, offset + 2, keyLength);
                    char type = (char)bytes[offset + 2 + keyLength];
                    int count = BitConverter.ToInt32(bytes, offset + 3 + keyLength);
                    int dataOffset = offset + 7 + keyLength;
                    if (count < 0)
                        throw new InvalidDataException("Invalid PDX mesh count for key " + key);

                    if (type == 'f')
                    {
                        int byteCount = checked(count * sizeof(float));
                        if (dataOffset + byteCount > geomStopOffset)
                            throw new InvalidDataException("PDX float field out of range: " + key);
                        float[] values = new float[count];
                        Buffer.BlockCopy(bytes, dataOffset, values, 0, byteCount);
                        if (key == "p")
                        {
                            if (current != null && current.Positions != null)
                                FinalizeGeometryPart(model, current, path);
                            current = new PdxMeshPart { Positions = ToVector3(values) };
                        }
                        else if (current != null && key == "n") current.Normals = ToVector3(values);
                        else if (current != null && key == "ta") current.Tangents = ToVector4(values);
                        else if (current != null && key == "u0") current.Uvs = ToVector2(values);
                        offset = dataOffset + byteCount;
                        continue;
                    }

                    if (type == 'i')
                    {
                        int byteCount = checked(count * sizeof(int));
                        if (dataOffset + byteCount > geomStopOffset)
                            throw new InvalidDataException("PDX int field out of range: " + key);
                        if (current != null && key == "tri")
                        {
                            current.Indices = new int[count];
                            Buffer.BlockCopy(bytes, dataOffset, current.Indices, 0, byteCount);
                        }
                        offset = dataOffset + byteCount;
                        continue;
                    }

                    if (type == 's')
                    {
                        string value = ReadFirstString(bytes, dataOffset, count, geomStopOffset, out int nextOffset);
                        if (current != null)
                        {
                            if (key == "diff") current.DiffuseTexture = value;
                            else if (key == "n") current.NormalTexture = value;
                            else if (key == "spec") current.SpecularTexture = value;
                            else if (key == "shader") current.ShaderName = value;
                        }
                        offset = nextOffset;
                        continue;
                    }

                    offset++;
                }

                if (current != null && current.Positions != null)
                    FinalizeGeometryPart(model, current, path);
                if (model.Parts.Count == 0)
                    throw new InvalidDataException("No geometry parts decoded from: " + path);

                // Parse trailing [locator section (with exact !tx 4x4 matrix translation!)
                if (locatorSectionOffset > 0)
                    ReadLocators(bytes, locatorSectionOffset, model.Locators);

                return model;
            }

            private static void ReadLocators(byte[] bytes, int startOffset, List<PdxLocator> locators)
            {
                int off = startOffset;
                PdxLocator cur = null;

                while (off < bytes.Length)
                {
                    if (bytes[off] == (byte)'[')
                    {
                        int k = off;
                        while (k < bytes.Length && bytes[k] == (byte)'[') k++;
                        int depth = k - off;
                        int nameStart = k;
                        while (k < bytes.Length && bytes[k] != 0) k++;
                        string tagName = Encoding.ASCII.GetString(bytes, nameStart, k - nameStart);
                        if (depth == 2)
                        {
                            if (cur != null) locators.Add(cur);
                            cur = new PdxLocator { Name = tagName };
                        }
                        off = k + 1;
                        continue;
                    }

                    if (bytes[off] == (byte)'!' && off + 7 < bytes.Length)
                    {
                        int kl = bytes[off + 1];
                        if (kl <= 0 || kl > 32 || off + 7 + kl > bytes.Length) { off++; continue; }
                        string key = Encoding.ASCII.GetString(bytes, off + 2, kl);
                        char t = (char)bytes[off + 2 + kl];
                        int cnt = BitConverter.ToInt32(bytes, off + 3 + kl);
                        int d = off + 7 + kl;

                        if (t == 'f' && cnt >= 0 && d + cnt * 4 <= bytes.Length)
                        {
                            if (cur != null && key == "p" && cnt == 3)
                            {
                                cur.RawPosition = new Vector3(
                                    BitConverter.ToSingle(bytes, d),
                                    BitConverter.ToSingle(bytes, d + 4),
                                    BitConverter.ToSingle(bytes, d + 8));
                            }
                            else if (cur != null && key == "tx" && cnt == 16)
                            {
                                cur.HasTxMatrix = true;
                                cur.TxPosition = new Vector3(
                                    BitConverter.ToSingle(bytes, d + 12 * 4),
                                    BitConverter.ToSingle(bytes, d + 13 * 4),
                                    BitConverter.ToSingle(bytes, d + 14 * 4));
                            }
                            off = d + cnt * 4;
                            continue;
                        }
                        if (t == 'i' && cnt >= 0 && d + cnt * 4 <= bytes.Length)
                        {
                            off = d + cnt * 4;
                            continue;
                        }
                        if (t == 's' && cnt >= 0)
                        {
                            ReadFirstString(bytes, d, cnt, bytes.Length, out int nextOffset);
                            off = nextOffset;
                            continue;
                        }
                    }

                    off++;
                }

                if (cur != null) locators.Add(cur);
            }

            private static void FinalizeGeometryPart(PdxModel model, PdxMeshPart part, string path)
            {
                if (part.Indices == null || part.Indices.Length == 0)
                    return;
                int vertexCount = part.Positions.Length;
                if (part.Normals == null || part.Normals.Length != vertexCount)
                    part.Normals = Array.Empty<Vector3>();
                if (part.Tangents == null || part.Tangents.Length != vertexCount)
                    part.Tangents = Array.Empty<Vector4>();
                if (part.Uvs == null || part.Uvs.Length != vertexCount)
                    part.Uvs = Array.Empty<Vector2>();
                foreach (int index in part.Indices)
                {
                    if (index < 0 || index >= vertexCount)
                        throw new InvalidDataException("PDX mesh triangle index out of bounds: " + path);
                }
                model.Parts.Add(part);
            }

            private static string ReadFirstString(byte[] bytes, int offset, int count, int limit, out int nextOffset)
            {
                string first = null;
                for (int i = 0; i < count; i++)
                {
                    if (offset + 4 > limit)
                        throw new InvalidDataException("PDX string length out of bounds.");
                    int length = BitConverter.ToInt32(bytes, offset);
                    offset += 4;
                    if (length < 0 || offset + length > limit)
                        throw new InvalidDataException("PDX string payload out of bounds.");
                    int textLength = length;
                    while (textLength > 0 && bytes[offset + textLength - 1] == 0)
                        textLength--;
                    string value = Encoding.UTF8.GetString(bytes, offset, textLength);
                    if (first == null) first = value;
                    offset += length;
                }
                nextOffset = offset;
                return first;
            }

            private static Vector3[] ToVector3(float[] values)
            {
                Vector3[] r = new Vector3[values.Length / 3];
                for (int i = 0; i < r.Length; i++)
                    r[i] = new Vector3(values[i * 3], values[i * 3 + 1], values[i * 3 + 2]);
                return r;
            }

            private static Vector4[] ToVector4(float[] values)
            {
                Vector4[] r = new Vector4[values.Length / 4];
                for (int i = 0; i < r.Length; i++)
                    r[i] = new Vector4(values[i * 4], values[i * 4 + 1], values[i * 4 + 2], values[i * 4 + 3]);
                return r;
            }

            private static Vector2[] ToVector2(float[] values)
            {
                // PDX .mesh u0 uses DirectX top-left origin (V=0 at DDS top),
                // whereas Unity IHVImageFormatImporter flips DDS to OpenGL bottom-left origin (V=1 at DDS top).
                Vector2[] r = new Vector2[values.Length / 2];
                for (int i = 0; i < r.Length; i++)
                    r[i] = new Vector2(values[i * 2], 1.0f - values[i * 2 + 1]);
                return r;
            }

            private static int IndexOfAscii(byte[] bytes, string value)
            {
                byte[] needle = Encoding.ASCII.GetBytes(value);
                for (int i = 0; i <= bytes.Length - needle.Length; i++)
                {
                    int m = 0;
                    while (m < needle.Length && bytes[i + m] == needle[m]) m++;
                    if (m == needle.Length) return i;
                }
                return -1;
            }
        }
    }
}
#endif
