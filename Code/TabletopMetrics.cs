using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CK3TabletopMod
{
    public class BundleAssetPaths
    {
        public string tgpPrefab = "assets/ck3tabletop/prefabs/ck3tabletop_tgp.prefab";
        public string westernPrefab = "assets/ck3tabletop/prefabs/ck3tabletop_western.prefab";
        public string tabletopShader = "assets/ck3tabletop/shaders/ck3tabletopbuiltin.shader";
        public string frameShader = "assets/ck3tabletop/shaders/ck3mapdeskframe.shader";
        public string flameShader = "assets/ck3tabletop/shaders/ck3candleflame.shader";
        public string frameMaterialTgp = "assets/ck3tabletop/materials/frame/ck3mapdeskframe_tgp.mat";
        public string frameMaterialWestern = "assets/ck3tabletop/materials/frame/ck3mapdeskframe_western.mat";
        public string frameMaterialOverlay = "assets/ck3tabletop/materials/frame/ck3mapdeskframe_overlay.mat";
        public string candleFlameMaterial = "assets/ck3tabletop/materials/frame/ck3candleflame.mat";

        // Phase 2: CK3 Paper Map, Ink Realm Names, and verified dynamic fonts
        public string paperMapShader = "assets/ck3tabletop/shaders/ck3worldpapermap.shader";
        public string mapNameInkShader = "assets/ck3tabletop/shaders/ck3mapnameink.shader";
        public string paperMapMaterialTgp = "assets/ck3tabletop/materials/papermap/ck3worldpapermap_tgp.mat";
        public string paperMapMaterialWestern = "assets/ck3tabletop/materials/papermap/ck3worldpapermap_western.mat";
        public string mapNameInkMaterialTgp = "assets/ck3tabletop/materials/mapname/ck3mapnameink_tgp.mat";
        public string mapNameInkMaterialWestern = "assets/ck3tabletop/materials/mapname/ck3mapnameink_western.mat";
        public string recommendedCjkFont = "assets/ck3tabletop/fonts/lxgwzhenkaigb_alphabet_removed.otf";
        public string recommendedCjkFallbackFont = "assets/ck3tabletop/fonts/fzbeiwei.ttf";
        public string recommendedLatinFont = "assets/ck3tabletop/fonts/paradox_king_script.otf";
        public string recommendedLatinFallbackFont = "assets/ck3tabletop/fonts/fondamento-regular.ttf";

        // Phase 3: CK3 Close-Up 3D Sculpted Terrain & Dynamic Ocean Water
        public string terrain3DShader = "assets/ck3tabletop/shaders/ck3worldterrain3d.shader";
        public string water3DShader = "assets/ck3tabletop/shaders/ck3worldwater3d.shader";
        public string terrain3DMaterialTgp = "assets/ck3tabletop/materials/terrain3d/ck3worldterrain3d_tgp.mat";
        public string terrain3DMaterialWestern = "assets/ck3tabletop/materials/terrain3d/ck3worldterrain3d_western.mat";
        public string water3DMaterialTgp = "assets/ck3tabletop/materials/terrain3d/ck3worldwater3d_tgp.mat";
        public string water3DMaterialWestern = "assets/ck3tabletop/materials/terrain3d/ck3worldwater3d_western.mat";

        // Phase 4 & 5: CK3 3D Natural Models & Buildings Shaders / Prefabs
        public string tree3DShader = "assets/ck3tabletop/shaders/ck3tree3dbuiltin.shader";
        public string cliff3DShader = "assets/ck3tabletop/shaders/ck3cliff3dbuiltin.shader";
        public string volcanoLavaShader = "assets/ck3tabletop/shaders/ck3volcanolava3d.shader";
        public string volcanoPlumeShader = "assets/ck3tabletop/shaders/ck3volcanoplume.shader";
        public string building3DShader = "assets/ck3tabletop/shaders/ck3building3dbuiltin.shader";
        public string volcanoPrefab = "assets/ck3tabletop/prefabs/ck3volcano3d.prefab";
    }

    public class PropMeshAssetInfo
    {
        public string id = string.Empty;
        public string meshAssetPath = string.Empty;
        public string lod1MeshAssetPath = string.Empty;
        public string materialAssetPath = string.Empty;
        public string prefabAssetPath = string.Empty;
        public float normalizedHeight = 1.0f;
        public float normalizedWidth = 1.0f;

        public PropMeshAssetInfo() { }

        public PropMeshAssetInfo(string propId, string meshPath, string matPath, float h = 1.0f, float w = 1.0f)
        {
            id = propId;
            meshAssetPath = meshPath;
            materialAssetPath = matPath;
            normalizedHeight = h;
            normalizedWidth = w;
        }
    }

    public class CandleLocatorData
    {
        public string name = "candle";
        public Vector3 localPosition = Vector3.zero;
    }

    public class ThemeTableMetrics
    {
        public string prefabName = string.Empty;
        public string prefabAssetPath = string.Empty;

        // Canonical normalized map rect in Prefab local XZ space (+Y up, +Z north)
        public float mapWidth = 1.0f;
        public float mapHeight = 0.5f;
        public float mapSurfaceY = -0.002509f;
        public float floorY = -0.582194f;

        // Prop-free flat tabletop area (safeClearMapRect)
        public float safeClearWidth = 0.913016f;
        public float safeClearHeight = 0.426257f;
        public Vector2 safeClearCenterOffsetXZ = new Vector2(-0.008881f, -0.036871f);

        // Total 3D bounding box of tabletop + floor in Prefab local coordinates
        public Vector3 totalBoundsMin = new Vector3(-2.77f, -0.61f, -2.35f);
        public Vector3 totalBoundsMax = new Vector3(2.68f, 0.63f, 3.10f);

        // Calibrated CK3 environment parameters (baked into bundle materials, stored here for relative scaling)
        public Vector3 sunDir = new Vector3(-3.3f, 2.3f, -1.0f);
        public Color sunColor = new Color(1.0f, 0.948f, 0.90f, 1.0f);
        public float sunIntensity = 3.0f;
        public float iblScale = 1.0f;
        public float baseExposure = 1.75f;
        public Color ambientFill = new Color(0.045f, 0.036f, 0.028f, 1.0f);
        public Color backgroundColor = new Color(0.055f, 0.040f, 0.030f, 1.0f);

        public List<CandleLocatorData> candleLocators = new List<CandleLocatorData>();
    }

    public class TabletopMetricsSet
    {
        public int schemaVersion = 4;
        public string bundleFileName = "ck3_tabletop.bundle";
        public string activeColorSpace = "Gamma";
        public BundleAssetPaths bundleAssets = new BundleAssetPaths();
        public ThemeTableMetrics tgp = CreateDefaultTgp();
        public ThemeTableMetrics western = CreateDefaultWestern();

        // Phase 4 & 5: Natural Props (7 Trees, 4 Cliffs, 3 Bushes, Volcano) & 13 CK3/Custom Civilization Buildings
        public Dictionary<string, PropMeshAssetInfo> treeAssets = CreateDefaultTreeAssets();
        public Dictionary<string, PropMeshAssetInfo> cliffAssets = CreateDefaultCliffAssets();
        public Dictionary<string, PropMeshAssetInfo> bushAssets = CreateDefaultBushAssets();
        public Dictionary<string, PropMeshAssetInfo> buildingAssets = CreateDefaultBuildingAssets();
        public Dictionary<string, PropMeshAssetInfo> shipAssets = CreateDefaultShipAssets();
        public Dictionary<string, PropMeshAssetInfo> wallAssets = CreateDefaultWallAssets();
        public Dictionary<string, PropMeshAssetInfo> wonderAssets = CreateDefaultWonderAssets();
        public Dictionary<string, PropMeshAssetInfo> warfareAssets = CreateDefaultWarfareAssets();
        public float volcanoConeHeight = 0.98f;
        public float volcanoBaseRadius = 1.18f;

        public ThemeTableMetrics GetTheme(TabletopTheme theme)
        {
            return theme == TabletopTheme.WesternMedieval ? western : tgp;
        }

        public static Dictionary<string, PropMeshAssetInfo> CreateDefaultShipAssets()
        {
            Dictionary<string, PropMeshAssetInfo> d = new Dictionary<string, PropMeshAssetInfo>(StringComparer.OrdinalIgnoreCase);
            string[] ids = new string[]
            {
                "CK3Ship_TGP_Chinese",
                "CK3Ship_TGP_Japanese",
                "CK3Ship_TGP_SEAsia",
                "CK3Ship_Western_Cog",
                "CK3Ship_Norse_Knarr",
                "CK3Ship_Mediterranean",
                "CK3Ship_MENA"
            };
            for (int i = 0; i < ids.Length; i++)
            {
                PropMeshAssetInfo p = new PropMeshAssetInfo();
                p.id = ids[i];
                p.prefabAssetPath = ids[i];
                p.normalizedHeight = 1.0f;
                p.normalizedWidth = 1.0f;
                d[ids[i]] = p;
            }
            return d;
        }

        public static Dictionary<string, PropMeshAssetInfo> CreateDefaultTreeAssets()
        {
            Dictionary<string, PropMeshAssetInfo> d = new Dictionary<string, PropMeshAssetInfo>(StringComparer.OrdinalIgnoreCase);
            d["CK3Tree_Leaf_Single"] = new PropMeshAssetInfo("CK3Tree_Leaf_Single", "assets/ck3tabletop/props/trees/ck3tree_leaf_single.asset", "assets/ck3tabletop/props/trees/ck3tree_leaf_single.mat", 1.0f, 1.14f);
            d["CK3Tree_Leaf_Cluster"] = new PropMeshAssetInfo("CK3Tree_Leaf_Cluster", "assets/ck3tabletop/props/trees/ck3tree_leaf_cluster.asset", "assets/ck3tabletop/props/trees/ck3tree_leaf_cluster.mat", 0.526f, 1.92f);
            d["CK3Tree_Pine"] = new PropMeshAssetInfo("CK3Tree_Pine", "assets/ck3tabletop/props/trees/ck3tree_pine.asset", "assets/ck3tabletop/props/trees/ck3tree_pine.mat", 1.0f, 1.16f);
            d["CK3Tree_Palm"] = new PropMeshAssetInfo("CK3Tree_Palm", "assets/ck3tabletop/props/trees/ck3tree_palm.asset", "assets/ck3tabletop/props/trees/ck3tree_palm.mat", 1.0f, 0.93f);
            d["CK3Tree_Jungle"] = new PropMeshAssetInfo("CK3Tree_Jungle", "assets/ck3tabletop/props/trees/ck3tree_jungle.asset", "assets/ck3tabletop/props/trees/ck3tree_jungle.mat", 1.0f, 1.11f);
            d["CK3Tree_Cypress"] = new PropMeshAssetInfo("CK3Tree_Cypress", "assets/ck3tabletop/props/trees/ck3tree_cypress.asset", "assets/ck3tabletop/props/trees/ck3tree_cypress.mat", 1.0f, 0.36f);
            d["CK3Tree_Sakura"] = new PropMeshAssetInfo("CK3Tree_Sakura", "assets/ck3tabletop/props/trees/ck3tree_sakura.asset", "assets/ck3tabletop/props/trees/ck3tree_sakura.mat", 1.0f, 1.63f);
            return d;
        }

        public static Dictionary<string, PropMeshAssetInfo> CreateDefaultCliffAssets()
        {
            Dictionary<string, PropMeshAssetInfo> d = new Dictionary<string, PropMeshAssetInfo>(StringComparer.OrdinalIgnoreCase);
            d["CK3Cliff_Big_01"] = new PropMeshAssetInfo("CK3Cliff_Big_01", "assets/ck3tabletop/props/cliffs/ck3cliff_big_01.asset", "assets/ck3tabletop/props/cliffs/ck3cliff_big_01.mat", 1.61f, 2.85f);
            d["CK3Cliff_Big_02"] = new PropMeshAssetInfo("CK3Cliff_Big_02", "assets/ck3tabletop/props/cliffs/ck3cliff_big_02.asset", "assets/ck3tabletop/props/cliffs/ck3cliff_big_02.mat", 1.92f, 2.67f);
            d["CK3Cliff_Rock_01"] = new PropMeshAssetInfo("CK3Cliff_Rock_01", "assets/ck3tabletop/props/cliffs/ck3cliff_rock_01.asset", "assets/ck3tabletop/props/cliffs/ck3cliff_rock_01.mat", 1.58f, 1.09f);
            d["CK3Cliff_Rock_02"] = new PropMeshAssetInfo("CK3Cliff_Rock_02", "assets/ck3tabletop/props/cliffs/ck3cliff_rock_02.asset", "assets/ck3tabletop/props/cliffs/ck3cliff_rock_02.mat", 1.92f, 2.40f);
            return d;
        }

        public static Dictionary<string, PropMeshAssetInfo> CreateDefaultBushAssets()
        {
            Dictionary<string, PropMeshAssetInfo> d = new Dictionary<string, PropMeshAssetInfo>(StringComparer.OrdinalIgnoreCase);
            d["CK3Bush_Shrub"] = new PropMeshAssetInfo("CK3Bush_Shrub", "assets/ck3tabletop/props/bushes/ck3bush_shrub.asset", "assets/ck3tabletop/props/bushes/ck3bush_shrub.mat", 1.0f, 1.0f);
            d["CK3Bush_Fruit"] = new PropMeshAssetInfo("CK3Bush_Fruit", "assets/ck3tabletop/props/bushes/ck3bush_fruit.asset", "assets/ck3tabletop/props/bushes/ck3bush_fruit.mat", 1.0f, 1.0f);
            d["CK3Bush_Grass"] = new PropMeshAssetInfo("CK3Bush_Grass", "assets/ck3tabletop/props/bushes/ck3bush_grass.asset", "assets/ck3tabletop/props/bushes/ck3bush_grass.mat", 1.0f, 1.0f);
            return d;
        }

        public static Dictionary<string, PropMeshAssetInfo> CreateDefaultBuildingAssets()
        {
            Dictionary<string, PropMeshAssetInfo> d = new Dictionary<string, PropMeshAssetInfo>(StringComparer.OrdinalIgnoreCase);
            string[] ids = new string[]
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
                "CK3Custom_Utility"
            };
            for (int i = 0; i < ids.Length; i++)
            {
                string low = ids[i].ToLowerInvariant();
                d[ids[i]] = new PropMeshAssetInfo(
                    ids[i],
                    "assets/ck3tabletop/props/buildings/" + low + ".asset",
                    "assets/ck3tabletop/props/buildings/" + low + ".mat",
                    1.0f, 1.0f);
            }
            PropMeshAssetInfo bonfire = new PropMeshAssetInfo("CK3Custom_Bonfire", string.Empty, string.Empty, 1.0f, 1.0f);
            bonfire.prefabAssetPath = "assets/ck3tabletop/props/buildings/ck3custom_bonfire.prefab";
            d["CK3Custom_Bonfire"] = bonfire;

            // Tier 3 (Plan C): 14 multi-civ buildings + scaffolding + mine + 2 bridges (short-name prefabs in schema v8)
            string[] tier3Bldgs = new string[]
            {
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
            for (int i = 0; i < tier3Bldgs.Length; i++)
            {
                PropMeshAssetInfo p = new PropMeshAssetInfo();
                p.id = tier3Bldgs[i];
                p.prefabAssetPath = tier3Bldgs[i];
                p.lod1MeshAssetPath = tier3Bldgs[i] + "_LOD1";
                p.normalizedHeight = 1.0f;
                p.normalizedWidth = 1.0f;
                d[tier3Bldgs[i]] = p;
            }
            return d;
        }

        public static Dictionary<string, PropMeshAssetInfo> CreateDefaultWallAssets()
        {
            Dictionary<string, PropMeshAssetInfo> d = new Dictionary<string, PropMeshAssetInfo>(StringComparer.OrdinalIgnoreCase);
            string[] ids = new string[] { "CK3Wall_Stone", "CK3Wall_Wood" };
            for (int i = 0; i < ids.Length; i++)
            {
                PropMeshAssetInfo p = new PropMeshAssetInfo();
                p.id = ids[i];
                p.prefabAssetPath = ids[i];
                p.normalizedHeight = 1.0f;
                p.normalizedWidth = 1.05f;
                d[ids[i]] = p;
            }
            return d;
        }

        public static Dictionary<string, PropMeshAssetInfo> CreateDefaultWonderAssets()
        {
            Dictionary<string, PropMeshAssetInfo> d = new Dictionary<string, PropMeshAssetInfo>(StringComparer.OrdinalIgnoreCase);
            string[] ids = new string[]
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
            for (int i = 0; i < ids.Length; i++)
            {
                PropMeshAssetInfo p = new PropMeshAssetInfo();
                p.id = ids[i];
                p.prefabAssetPath = ids[i];
                p.lod1MeshAssetPath = ids[i] + "_LOD1";
                p.normalizedHeight = 1.0f;
                p.normalizedWidth = 1.0f;
                d[ids[i]] = p;
            }
            return d;
        }

        public static Dictionary<string, PropMeshAssetInfo> CreateDefaultWarfareAssets()
        {
            Dictionary<string, PropMeshAssetInfo> d = new Dictionary<string, PropMeshAssetInfo>(StringComparer.OrdinalIgnoreCase);
            string[] ids = new string[]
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
            for (int i = 0; i < ids.Length; i++)
            {
                PropMeshAssetInfo p = new PropMeshAssetInfo();
                p.id = ids[i];
                p.prefabAssetPath = ids[i];
                p.normalizedHeight = 1.0f;
                p.normalizedWidth = 1.0f;
                d[ids[i]] = p;
            }
            return d;
        }

        public static ThemeTableMetrics CreateDefaultTgp()
        {
            ThemeTableMetrics m = new ThemeTableMetrics();
            m.prefabName = "CK3Tabletop_TGP";
            m.prefabAssetPath = "assets/ck3tabletop/prefabs/ck3tabletop_tgp.prefab";
            m.mapWidth = 1.0f;
            m.mapHeight = 0.5f;
            m.mapSurfaceY = -0.002509f;
            m.floorY = -0.582194f;
            m.safeClearWidth = 0.913016f;
            m.safeClearHeight = 0.426257f;
            m.safeClearCenterOffsetXZ = new Vector2(-0.008881f, -0.036871f);
            m.totalBoundsMin = new Vector3(-2.772794f, -0.608595f, -2.352126f);
            m.totalBoundsMax = new Vector3(2.684253f, 0.629114f, 3.104921f);
            m.sunDir = new Vector3(-3.3f, 2.3f, -1.0f);
            m.sunColor = new Color(1.0f, 0.948f, 0.90f, 1.0f);
            m.sunIntensity = 3.0f;
            m.iblScale = 1.0f;
            m.baseExposure = 1.85f;
            m.ambientFill = new Color(0.068f, 0.054f, 0.042f, 1.0f);
            m.backgroundColor = new Color(0.052f, 0.038f, 0.028f, 1.0f);
            return m;
        }

        public static ThemeTableMetrics CreateDefaultWestern()
        {
            ThemeTableMetrics m = new ThemeTableMetrics();
            m.prefabName = "CK3Tabletop_Western";
            m.prefabAssetPath = "assets/ck3tabletop/prefabs/ck3tabletop_western.prefab";
            m.mapWidth = 1.0f;
            m.mapHeight = 0.5f;
            m.mapSurfaceY = -0.003865f;
            m.floorY = -0.329203f;
            m.safeClearWidth = 0.927756f;
            m.safeClearHeight = 0.431959f;
            m.safeClearCenterOffsetXZ = new Vector2(-0.018615f, 0.006808f);
            m.totalBoundsMin = new Vector3(-2.03695f, -0.330081f, -1.997453f);
            m.totalBoundsMax = new Vector3(2.013512f, 0.115096f, 2.053009f);
            m.sunDir = new Vector3(-3.3f, 1.3f, -1.0f);
            m.sunColor = new Color(1.0f, 0.922f, 0.85f, 1.0f);
            m.sunIntensity = 5.0f;
            m.iblScale = 1.0f;
            m.baseExposure = 1.50f;
            m.ambientFill = new Color(0.04f, 0.03f, 0.022f, 1.0f);
            m.backgroundColor = new Color(0.045f, 0.032f, 0.024f, 1.0f);
            return m;
        }

        /// <summary>
        /// Parses ABPackages/tabletop_metrics.json generated by CK3TabletopBundleBuilder.
        /// </summary>
        public static TabletopMetricsSet LoadFromFile(string jsonPath)
        {
            TabletopMetricsSet result = new TabletopMetricsSet();
            if (string.IsNullOrEmpty(jsonPath) || !File.Exists(jsonPath))
            {
                Debug.LogWarning("[CK3TabletopMod] tabletop_metrics.json not found at '" + jsonPath + "', using built-in defaults.");
                return result;
            }

            try
            {
                string raw = File.ReadAllText(jsonPath);
                JObject root = JObject.Parse(raw);

                result.schemaVersion = root["schemaVersion"] != null ? root["schemaVersion"].Value<int>() : result.schemaVersion;
                result.bundleFileName = ReadString(root, "bundleFileName", ReadString(root, "bundleName", result.bundleFileName));
                result.activeColorSpace = ReadString(root, "activeColorSpace", result.activeColorSpace);

                JObject assetsObj = root["bundleAssets"] as JObject;
                if (assetsObj != null)
                {
                    result.bundleAssets.tgpPrefab = ReadString(assetsObj, "tgpPrefab", result.bundleAssets.tgpPrefab);
                    result.bundleAssets.westernPrefab = ReadString(assetsObj, "westernPrefab", result.bundleAssets.westernPrefab);
                    result.bundleAssets.tabletopShader = ReadString(assetsObj, "tabletopShader", result.bundleAssets.tabletopShader);
                    result.bundleAssets.frameShader = ReadString(assetsObj, "frameShader", result.bundleAssets.frameShader);
                    result.bundleAssets.flameShader = ReadString(assetsObj, "flameShader", result.bundleAssets.flameShader);
                    result.bundleAssets.frameMaterialTgp = ReadString(assetsObj, "frameMaterialTgp", result.bundleAssets.frameMaterialTgp);
                    result.bundleAssets.frameMaterialWestern = ReadString(assetsObj, "frameMaterialWestern", result.bundleAssets.frameMaterialWestern);
                    result.bundleAssets.frameMaterialOverlay = ReadString(assetsObj, "frameMaterialOverlay", result.bundleAssets.frameMaterialOverlay);
                    result.bundleAssets.candleFlameMaterial = ReadString(assetsObj, "candleFlameMaterial", result.bundleAssets.candleFlameMaterial);
                    result.bundleAssets.paperMapShader = ReadString(assetsObj, "paperMapShader", result.bundleAssets.paperMapShader);
                    result.bundleAssets.mapNameInkShader = ReadString(assetsObj, "mapNameInkShader", result.bundleAssets.mapNameInkShader);
                    result.bundleAssets.paperMapMaterialTgp = ReadString(assetsObj, "paperMapMaterialTgp", result.bundleAssets.paperMapMaterialTgp);
                    result.bundleAssets.paperMapMaterialWestern = ReadString(assetsObj, "paperMapMaterialWestern", result.bundleAssets.paperMapMaterialWestern);
                    result.bundleAssets.mapNameInkMaterialTgp = ReadString(assetsObj, "mapNameInkMaterialTgp", result.bundleAssets.mapNameInkMaterialTgp);
                    result.bundleAssets.mapNameInkMaterialWestern = ReadString(assetsObj, "mapNameInkMaterialWestern", result.bundleAssets.mapNameInkMaterialWestern);
                    result.bundleAssets.recommendedCjkFont = ReadString(assetsObj, "recommendedCjkFont", result.bundleAssets.recommendedCjkFont);
                    result.bundleAssets.recommendedCjkFallbackFont = ReadString(assetsObj, "recommendedCjkFallbackFont", result.bundleAssets.recommendedCjkFallbackFont);
                    result.bundleAssets.recommendedLatinFont = ReadString(assetsObj, "recommendedLatinFont", result.bundleAssets.recommendedLatinFont);
                    result.bundleAssets.recommendedLatinFallbackFont = ReadString(assetsObj, "recommendedLatinFallbackFont", result.bundleAssets.recommendedLatinFallbackFont);
                    result.bundleAssets.terrain3DShader = ReadString(assetsObj, "terrain3DShader", result.bundleAssets.terrain3DShader);
                    result.bundleAssets.water3DShader = ReadString(assetsObj, "water3DShader", result.bundleAssets.water3DShader);
                    result.bundleAssets.terrain3DMaterialTgp = ReadString(assetsObj, "terrain3DMaterialTgp", result.bundleAssets.terrain3DMaterialTgp);
                    result.bundleAssets.terrain3DMaterialWestern = ReadString(assetsObj, "terrain3DMaterialWestern", result.bundleAssets.terrain3DMaterialWestern);
                    result.bundleAssets.water3DMaterialTgp = ReadString(assetsObj, "water3DMaterialTgp", result.bundleAssets.water3DMaterialTgp);
                    result.bundleAssets.water3DMaterialWestern = ReadString(assetsObj, "water3DMaterialWestern", result.bundleAssets.water3DMaterialWestern);
                    result.bundleAssets.tree3DShader = ReadString(assetsObj, "tree3DShader", result.bundleAssets.tree3DShader);
                    result.bundleAssets.cliff3DShader = ReadString(assetsObj, "cliff3DShader", result.bundleAssets.cliff3DShader);
                    result.bundleAssets.volcanoLavaShader = ReadString(assetsObj, "volcanoLavaShader", result.bundleAssets.volcanoLavaShader);
                    result.bundleAssets.volcanoPlumeShader = ReadString(assetsObj, "volcanoPlumeShader", result.bundleAssets.volcanoPlumeShader);
                    result.bundleAssets.building3DShader = ReadString(assetsObj, "building3DShader", result.bundleAssets.building3DShader);
                    result.bundleAssets.volcanoPrefab = ReadString(assetsObj, "volcanoPrefab", result.bundleAssets.volcanoPrefab);
                }

                JObject natObj = root["naturalProps"] as JObject;
                if (natObj != null)
                {
                    ParsePropArray(natObj["trees"] as JArray, result.treeAssets);
                    ParsePropArray(natObj["cliffs"] as JArray, result.cliffAssets);
                    ParsePropArray(natObj["bushes"] as JArray, result.bushAssets);
                    ParsePropArray(natObj["buildings"] as JArray, result.buildingAssets);

                    JObject volcObj = natObj["volcano"] as JObject;
                    if (volcObj != null)
                    {
                        result.bundleAssets.volcanoPrefab = ReadString(volcObj, "prefabAssetPath", result.bundleAssets.volcanoPrefab);
                        result.volcanoConeHeight = ReadFloat(volcObj, "coneHeight", result.volcanoConeHeight);
                        result.volcanoBaseRadius = ReadFloat(volcObj, "baseRadius", result.volcanoBaseRadius);
                    }
                }

                // Schema v5: buildings3D.items[]
                JObject bldgObj = (root["buildings3D"] ?? root["buildingProps"] ?? root["buildingsProps"] ?? root["civBuildings"]) as JObject;
                if (bldgObj != null)
                {
                    ParsePropArray(bldgObj["items"] as JArray, result.buildingAssets);
                    ParsePropArray(bldgObj["buildings"] as JArray, result.buildingAssets);
                    ParsePropArray(bldgObj["models"] as JArray, result.buildingAssets);
                }
                ParsePropArray(root["buildings"] as JArray, result.buildingAssets);

                // Schema v7: ships3D.items[] / ships[]
                JObject shipsObj = (root["ships3D"] ?? root["shipProps"] ?? root["tier2Assets"]) as JObject;
                if (shipsObj != null)
                {
                    ParsePropArray(shipsObj["items"] as JArray, result.shipAssets);
                    ParsePropArray(shipsObj["ships"] as JArray, result.shipAssets);
                    ParsePropArray(shipsObj["models"] as JArray, result.shipAssets);
                }
                ParsePropArray(root["ships"] as JArray, result.shipAssets);

                // Schema v8 (Tier 3): tier3Assets (object or array) + walls[] + wonders[]
                JToken tier3Tok = root["tier3Assets"];
                if (tier3Tok is JObject)
                {
                    JObject t3 = (JObject)tier3Tok;
                    ParsePropArray(t3["buildings"] as JArray, result.buildingAssets);
                    ParsePropArray(t3["civBuildings"] as JArray, result.buildingAssets);
                    ParsePropArray(t3["structures"] as JArray, result.buildingAssets);
                    ParsePropArray(t3["walls"] as JArray, result.wallAssets);
                    ParsePropArray(t3["wonders"] as JArray, result.wonderAssets);
                    ParseTier3MixedArray(t3["items"] as JArray, result);
                    ParseTier3MixedArray(t3["assets"] as JArray, result);
                }
                else if (tier3Tok is JArray)
                {
                    ParseTier3MixedArray((JArray)tier3Tok, result);
                }
                ParsePropArray(root["walls"] as JArray, result.wallAssets);
                ParsePropArray(root["wonders"] as JArray, result.wonderAssets);

                // Schema v9 (Tier 4): tier4Assets / warfareAssets / warfare3D
                JToken tier4Tok = root["tier4Assets"] ?? root["warfareAssets"] ?? root["warfare3D"];
                if (tier4Tok is JObject)
                {
                    JObject t4 = (JObject)tier4Tok;
                    ParsePropArray(t4["items"] as JArray, result.warfareAssets);
                    ParsePropArray(t4["models"] as JArray, result.warfareAssets);
                    ParsePropArray(t4["banners"] as JArray, result.warfareAssets);
                    ParsePropArray(t4["sieges"] as JArray, result.warfareAssets);
                    ParsePropArray(t4["assets"] as JArray, result.warfareAssets);
                }
                else if (tier4Tok is JArray)
                {
                    ParsePropArray((JArray)tier4Tok, result.warfareAssets);
                }

                JObject tgpObj = root["tgp"] as JObject;
                if (tgpObj != null)
                {
                    ParseThemeObject(tgpObj, result.tgp);
                }

                JObject westObj = root["western"] as JObject;
                if (westObj != null)
                {
                    ParseThemeObject(westObj, result.western);
                }

                Debug.Log(string.Format(
                    "[CK3TabletopMod] Loaded tabletop_metrics.json: TGP safeRect=({0:F4}x{1:F4}, offset={2}, surfaceY={3:F5}, exp={4:F2}), " +
                    "Western safeRect=({5:F4}x{6:F4}, offset={7}, surfaceY={8:F5}, exp={9:F2}, candles={10})",
                    result.tgp.safeClearWidth, result.tgp.safeClearHeight, result.tgp.safeClearCenterOffsetXZ.ToString("F4"),
                    result.tgp.mapSurfaceY, result.tgp.baseExposure,
                    result.western.safeClearWidth, result.western.safeClearHeight, result.western.safeClearCenterOffsetXZ.ToString("F4"),
                    result.western.mapSurfaceY, result.western.baseExposure, result.western.candleLocators.Count));
            }
            catch (Exception ex)
            {
                Debug.LogError("[CK3TabletopMod] Failed to parse tabletop_metrics.json: " + ex);
            }

            return result;
        }

        private static void ParseTier3MixedArray(JArray arr, TabletopMetricsSet result)
        {
            if (arr == null || result == null) return;
            for (int i = 0; i < arr.Count; i++)
            {
                JObject item = arr[i] as JObject;
                if (item == null) continue;
                string id = ReadString(item, "id", string.Empty);
                if (string.IsNullOrEmpty(id)) continue;

                Dictionary<string, PropMeshAssetInfo> target;
                if (id.StartsWith("CK3Wall_", StringComparison.OrdinalIgnoreCase))
                    target = result.wallAssets;
                else if (id.StartsWith("CK3Wonder_", StringComparison.OrdinalIgnoreCase))
                    target = result.wonderAssets;
                else
                    target = result.buildingAssets;

                JArray single = new JArray();
                single.Add(item);
                ParsePropArray(single, target);
            }
        }

        private static void ParsePropArray(JArray arr, Dictionary<string, PropMeshAssetInfo> target)
        {
            if (arr == null || target == null) return;
            for (int i = 0; i < arr.Count; i++)
            {
                JObject item = arr[i] as JObject;
                if (item == null) continue;
                string id = ReadString(item, "id", string.Empty);
                if (string.IsNullOrEmpty(id)) continue;

                PropMeshAssetInfo info;
                if (!target.TryGetValue(id, out info) || info == null)
                {
                    info = new PropMeshAssetInfo();
                    info.id = id;
                    target[id] = info;
                }

                info.meshAssetPath = ReadString(item, "meshAssetPath", info.meshAssetPath);
                info.lod1MeshAssetPath = ReadString(item, "lod1MeshAssetPath", info.lod1MeshAssetPath);
                info.materialAssetPath = ReadString(item, "materialAssetPath", info.materialAssetPath);
                info.prefabAssetPath = ReadString(item, "prefabAssetPath", info.prefabAssetPath);
                float hVal = ReadFloat(item, "normalizedHeight", -1f);
                if (hVal <= 0f) hVal = ReadFloat(item, "normalizedHeightAboveGround", info.normalizedHeight);
                info.normalizedHeight = hVal;
                float wVal = ReadFloat(item, "normalizedWidth", -1f);
                if (wVal <= 0f) wVal = ReadFloat(item, "normalizedLength", -1f);
                if (wVal <= 0f) wVal = ReadFloat(item, "normalizedFootprint", info.normalizedWidth);
                info.normalizedWidth = wVal;
            }
        }

        private static void ParseThemeObject(JObject obj, ThemeTableMetrics target)
        {
            target.prefabName = ReadString(obj, "prefabName", target.prefabName);
            target.prefabAssetPath = ReadString(obj, "prefabAssetPath", target.prefabAssetPath);
            target.mapWidth = ReadFloat(obj, "mapWidth", target.mapWidth);
            target.mapHeight = ReadFloat(obj, "mapHeight", target.mapHeight);
            target.mapSurfaceY = ReadFloat(obj, "mapSurfaceY", target.mapSurfaceY);
            target.floorY = ReadFloat(obj, "floorY", target.floorY);

            JObject safeObj = obj["safeClearMapRect"] as JObject;
            if (safeObj != null)
            {
                target.safeClearWidth = ReadFloat(safeObj, "width", target.safeClearWidth);
                target.safeClearHeight = ReadFloat(safeObj, "height", target.safeClearHeight);
                target.safeClearCenterOffsetXZ = ReadVector2(safeObj, "centerOffsetXZ", target.safeClearCenterOffsetXZ);
            }
            else
            {
                target.safeClearWidth = target.mapWidth;
                target.safeClearHeight = target.mapHeight;
                target.safeClearCenterOffsetXZ = Vector2.zero;
            }

            target.totalBoundsMin = ReadVector3(obj, "totalBoundsMin", target.totalBoundsMin);
            target.totalBoundsMax = ReadVector3(obj, "totalBoundsMax", target.totalBoundsMax);

            JObject envObj = obj["environment"] as JObject;
            if (envObj != null)
            {
                target.sunDir = ReadVector3(envObj, "sunDir", target.sunDir);
                target.sunColor = ReadColor(envObj, "sunColorRgba", target.sunColor);
                target.sunIntensity = ReadFloat(envObj, "sunIntensity", target.sunIntensity);
                target.iblScale = ReadFloat(envObj, "iblScale", target.iblScale);
                target.baseExposure = ReadFloat(envObj, "exposure", target.baseExposure);
                target.ambientFill = ReadColor(envObj, "ambientFill", target.ambientFill);
            }

            JArray candleArr = obj["candleLocators"] as JArray;
            if (candleArr != null)
            {
                target.candleLocators.Clear();
                for (int i = 0; i < candleArr.Count; i++)
                {
                    JObject cObj = candleArr[i] as JObject;
                    if (cObj == null) continue;
                    CandleLocatorData loc = new CandleLocatorData();
                    loc.name = ReadString(cObj, "name", "candleflame_" + (i + 1).ToString("D2"));
                    loc.localPosition = ReadVector3(cObj, "localPosition", Vector3.zero);
                    target.candleLocators.Add(loc);
                }
            }

            if (target.safeClearWidth <= 0.01f) target.safeClearWidth = target.mapWidth;
            if (target.safeClearHeight <= 0.01f) target.safeClearHeight = target.mapHeight;
        }

        private static string ReadString(JObject obj, string key, string fallback)
        {
            JToken tok;
            if (obj.TryGetValue(key, StringComparison.OrdinalIgnoreCase, out tok) && tok.Type == JTokenType.String)
            {
                return tok.Value<string>();
            }
            return fallback;
        }

        private static float ReadFloat(JObject obj, string key, float fallback)
        {
            JToken tok;
            if (obj.TryGetValue(key, StringComparison.OrdinalIgnoreCase, out tok) &&
                (tok.Type == JTokenType.Float || tok.Type == JTokenType.Integer))
            {
                return tok.Value<float>();
            }
            return fallback;
        }

        private static Vector2 ReadVector2(JObject obj, string key, Vector2 fallback)
        {
            JToken tok;
            if (!obj.TryGetValue(key, StringComparison.OrdinalIgnoreCase, out tok) || tok == null)
                return fallback;

            JArray arr = tok as JArray;
            if (arr != null && arr.Count >= 2)
            {
                return new Vector2(arr[0].Value<float>(), arr[1].Value<float>());
            }
            return fallback;
        }

        private static Vector3 ReadVector3(JObject obj, string key, Vector3 fallback)
        {
            JToken tok;
            if (!obj.TryGetValue(key, StringComparison.OrdinalIgnoreCase, out tok) || tok == null)
                return fallback;

            JArray arr = tok as JArray;
            if (arr != null && arr.Count >= 3)
            {
                return new Vector3(arr[0].Value<float>(), arr[1].Value<float>(), arr[2].Value<float>());
            }
            JObject vObj = tok as JObject;
            if (vObj != null)
            {
                return new Vector3(
                    ReadFloat(vObj, "x", fallback.x),
                    ReadFloat(vObj, "y", fallback.y),
                    ReadFloat(vObj, "z", fallback.z));
            }
            return fallback;
        }

        private static Color ReadColor(JObject obj, string key, Color fallback)
        {
            JToken tok;
            if (!obj.TryGetValue(key, StringComparison.OrdinalIgnoreCase, out tok) || tok == null)
                return fallback;

            JArray arr = tok as JArray;
            if (arr != null && arr.Count >= 3)
            {
                float a = arr.Count >= 4 ? arr[3].Value<float>() : 1.0f;
                return new Color(arr[0].Value<float>(), arr[1].Value<float>(), arr[2].Value<float>(), a);
            }
            return fallback;
        }
    }
}
