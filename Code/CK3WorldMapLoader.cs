using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CK3TabletopMod
{
    /// <summary>
    /// Tier 3 Full CK3 Eurasia-Africa-East-Asia World Map Loader (W1 + W2):
    /// - Drives WorldBox's native SmoothLoader pipeline to load baked 2:1 full-world maps
    ///   (1536x768 Epic or 1280x640 Smooth) directly from Data/ck3_world_*.bin.gz.
    /// - Injects authentic CK3 + TGP historical De Jure hierarchy (Data/ck3_world_dejure_*.json.gz)
    ///   into CK3InstitutionSystem so Empires/Kingdoms/Duchies display official Chinese/English titles.
    /// - Places all 8 iconic 3D World Wonders and optionally spawns full 867 (Late Tang & Vikings)
    ///   or 1066 (Northern Song & Normans) historical realms, capitals, secondary cities, and architecture styles!
    /// </summary>
    public static class CK3WorldMapLoader
    {
        public const int EpicWidth = 1536;
        public const int EpicHeight = 768;
        public const int SmoothWidth = 1280;
        public const int SmoothHeight = 640;

        public static string LastLoadStatus { get; private set; } = string.Empty;
        public static bool IsLoadingCK3World { get; private set; }

        public static string GetDataDir()
        {
            string modDir = Main.ModFolderPath;
            if (string.IsNullOrEmpty(modDir) && Main.Instance != null)
            {
                try { modDir = Main.Instance.GetDeclaration().FolderPath; } catch { }
            }
            return string.IsNullOrEmpty(modDir) ? "Data" : Path.Combine(modDir, "Data");
        }

        public static string GetWorldBinPath(int width, int height)
        {
            return Path.Combine(GetDataDir(), string.Format("ck3_world_{0}x{1}.bin.gz", width, height));
        }

        public static string GetDeJurePath(int width, int height)
        {
            return Path.Combine(GetDataDir(), string.Format("ck3_world_dejure_{0}x{1}.json.gz", width, height));
        }

        public static string GetBookmarksPath()
        {
            return Path.Combine(GetDataDir(), "ck3_world_bookmarks.json");
        }

        public static bool IsDataAvailable(int width, int height)
        {
            return File.Exists(GetWorldBinPath(width, height));
        }

        /// <summary>
        /// Launches the native SmoothLoader pipeline to build a complete CK3 Eurasia-Africa-East-Asia world.
        /// bookmarkId: null / "wilderness" (empty world + real geography + historical de jure + 8 wonders),
        ///             "867" (Late Tang & Viking Age), or "1066" (Northern Song & Norman Conquest).
        /// </summary>
        public static bool StartLoadCK3World(int width, int height, string bookmarkId)
        {
            if (World.world == null || SmoothLoader.isLoading() || IsLoadingCK3World)
            {
                LastLoadStatus = CK3InstitutionSystem.L("世界正在加载中，请稍候...", "World is currently loading...");
                return false;
            }

            string binPath = GetWorldBinPath(width, height);
            if (!File.Exists(binPath))
            {
                LastLoadStatus = CK3InstitutionSystem.L(
                    "未找到大地图数据: " + Path.GetFileName(binPath),
                    "World data missing: " + Path.GetFileName(binPath));
                Debug.LogWarning("[CK3TabletopMod] CK3WorldMapLoader missing file: " + binPath);
                return false;
            }

            int chunksX = width / 64;
            int chunksY = height / 64;
            if (chunksX <= 0 || chunksY <= 0 || chunksX * 64 != width || chunksY * 64 != height)
            {
                LastLoadStatus = "Invalid map dimensions: " + width + "x" + height;
                return false;
            }

            string dejurePath = GetDeJurePath(width, height);
            string bookmarksPath = GetBookmarksPath();
            string cleanBookmark = string.IsNullOrEmpty(bookmarkId) ||
                string.Equals(bookmarkId, "wilderness", StringComparison.OrdinalIgnoreCase)
                ? null
                : bookmarkId.Trim();

            string label = cleanBookmark == "867"
                ? CK3InstitutionSystem.L("867 晚唐与维京时代", "867 Late Tang & Vikings")
                : (cleanBookmark == "1066"
                    ? CK3InstitutionSystem.L("1066 北宋与诺曼征服", "1066 Northern Song & Normans")
                    : CK3InstitutionSystem.L("荒野从 0 演化", "Wilderness From-0"));

            IsLoadingCK3World = true;
            LastLoadStatus = CK3InstitutionSystem.L("正在载入 CK3 欧亚非世界 (" + label + ")...", "Loading CK3 World (" + label + ")...");
            Debug.Log(string.Format("[CK3TabletopMod] Starting CK3 World load: {0}x{1} ({2}x{3} chunks), bookmark={4}",
                width, height, chunksX, chunksY, cleanBookmark ?? "wilderness"));

            byte[] rawPayload = null;
            int payloadW = width;
            int payloadH = height;

            MapBox world = World.world;
            SmoothLoader.prepare();

            // Step 1: Clear old world & allocate 2:1 grid
            SmoothLoader.add(delegate
            {
                Analytics.worldLoading();
                world.addClearWorld(chunksX, chunksY);
            }, "CK3 World: Clearing previous map");

            SmoothLoader.add(delegate
            {
                Config.ZONE_AMOUNT_X = chunksX;
                Config.ZONE_AMOUNT_Y = chunksY;
            }, "CK3 World: Configuring 2:1 grid");

            SmoothLoader.add(delegate
            {
                world.setMapSize(chunksX, chunksY);
            }, "CK3 World: Allocating tiles (" + width + "x" + height + ")");

            SmoothLoader.add(delegate
            {
                AssetManager.tiles.setListTo(DepthGeneratorType.Generator);
                world.world_laws = new WorldLaws();
                world.world_laws.init();
                world.hotkey_tabs_data = new HotkeyTabsData();
            }, "CK3 World: World Laws");

            SmoothLoader.add(delegate
            {
                world.map_stats = new MapStats();
                world.map_stats.initNewWorld();
                world.map_stats.name = "CK3 " + label;
                Randy.resetSeed(Randy.randomInt(1, 555555555));
            }, "CK3 World: Map Stats");

            if (!Config.disable_db)
            {
                SmoothLoader.add(delegate
                {
                    db.DBManager.createDB();
                }, "CK3 World: Creating Stats DB");
                db.DBTables.createOrMigrateTablesLoader();
            }

            SmoothLoader.add(delegate
            {
                world.era_manager.setDefaultAges();
            }, "CK3 World: World Ages");

            // Step 2: Decompress CK3W binary terrain buffer
            SmoothLoader.add(delegate
            {
                rawPayload = ReadBinaryTerrain(binPath, out payloadW, out payloadH);
            }, "CK3 World: Decompressing Eurasia-Africa-East-Asia terrain", pSkipFrame: true);

            // Step 3: Apply terrain tiles in 8 frame-sliced horizontal bands
            const int rowSlices = 8;
            for (int s = 0; s < rowSlices; s++)
            {
                int sliceIdx = s;
                SmoothLoader.add(delegate
                {
                    if (rawPayload == null) return;
                    int yStart = (payloadH * sliceIdx) / rowSlices;
                    int yEnd = (payloadH * (sliceIdx + 1)) / rowSlices;
                    ApplyTerrainSlice(world, rawPayload, payloadW, payloadH, yStart, yEnd);
                }, string.Format("CK3 World: Sculpting continents ({0}/{1})", sliceIdx + 1, rowSlices), pSkipFrame: true);
            }

            // Step 4: Cleanup & redraw terrain tiles
            SmoothLoader.add(delegate
            {
                world.cleanUpWorld(true);
            }, "CK3 World: Calculating islands & coastlines", pSkipFrame: true);

            SmoothLoader.add(delegate
            {
                world.redrawTiles();
            }, "CK3 World: Painting world map", pSkipFrame: true);

            // Step 5: Plant biome-appropriate forests
            SmoothLoader.add(delegate
            {
                if (rawPayload != null)
                {
                    PlantForestsFromPayload(world, rawPayload, payloadW, payloadH);
                    rawPayload = null; // release 2.3MB buffer immediately
                }
            }, "CK3 World: Planting historic forests", pSkipFrame: true);

            // Step 6: Load authentic CK3 historical De Jure hierarchy
            SmoothLoader.add(delegate
            {
                if (File.Exists(dejurePath))
                {
                    LoadAndApplyDeJure(dejurePath, payloadW, payloadH);
                }
            }, "CK3 World: Loading historical De Jure titles", pSkipFrame: true);

            // Step 7: Place 8 World Wonders & spawn 867 / 1066 historical realms
            SmoothLoader.add(delegate
            {
                if (File.Exists(bookmarksPath))
                {
                    LoadAndApplyBookmarksAndWonders(world, bookmarksPath, payloadW, payloadH, cleanBookmark);
                }
            }, cleanBookmark != null
                ? ("CK3 World: Founding " + cleanBookmark + " historical realms & 8 Wonders")
                : "CK3 World: Placing 8 World Wonders", pSkipFrame: true);

            // Step 8: Standard WorldBox finalization
            SmoothLoader.add(delegate
            {
                world.preloadRenderedSprites();
            }, "CK3 World: Preloading sprites...", pSkipFrame: false, 0.1f);

            SmoothLoader.add(delegate
            {
                world.finishMakingWorld();
            }, "CK3 World: Finalizing tabletop & 3D terrain", pSkipFrame: true);

            SmoothLoader.add(delegate
            {
                world.lastGC();
            }, "CK3 World: Compacting memory", pSkipFrame: true);

            SmoothLoader.add(delegate
            {
                IsLoadingCK3World = false;
                LastLoadStatus = CK3InstitutionSystem.L(
                    "已载入 CK3 欧亚非全境 (" + width + "×" + height + " · " + label + ")",
                    "Loaded CK3 World (" + width + "x" + height + " · " + label + ")");
                world.finishingUpLoading();
            }, "CK3 World: Ready!", pSkipFrame: false, 0.1f);

            return true;
        }

        // =====================================================================
        // Binary Terrain Decoder (CK3W v1 Little-Endian)
        // =====================================================================

        private static byte[] ReadBinaryTerrain(string gzPath, out int width, out int height)
        {
            width = 0;
            height = 0;
            try
            {
                using (FileStream fs = File.OpenRead(gzPath))
                using (GZipStream gz = new GZipStream(fs, CompressionMode.Decompress))
                using (MemoryStream ms = new MemoryStream(2500000))
                {
                    gz.CopyTo(ms);
                    byte[] data = ms.ToArray();
                    if (data.Length < 16 || data[0] != (byte)'C' || data[1] != (byte)'K' ||
                        data[2] != (byte)'3' || data[3] != (byte)'W')
                    {
                        Debug.LogError("[CK3TabletopMod] Invalid CK3W binary header in " + gzPath);
                        return null;
                    }
                    width = BitConverter.ToUInt16(data, 8);
                    height = BitConverter.ToUInt16(data, 10);
                    int expected = 16 + width * height * 2;
                    if (data.Length < expected)
                    {
                        Debug.LogError(string.Format("[CK3TabletopMod] Truncated CK3W file: got {0}, expected {1}", data.Length, expected));
                        return null;
                    }
                    return data;
                }
            }
            catch (Exception ex)
            {
                Debug.LogError("[CK3TabletopMod] Failed to read binary terrain: " + ex);
                return null;
            }
        }

        private static void ApplyTerrainSlice(MapBox world, byte[] payload, int w, int h, int yStart, int yEnd)
        {
            WorldTile[] tiles = world.tiles_list;
            if (tiles == null || tiles.Length < w * h) return;

            TileType tDeep = TileLibrary.deep_ocean;
            TileType tClose = TileLibrary.close_ocean;
            TileType tShallow = TileLibrary.shallow_waters;
            TileType tSand = TileLibrary.sand;
            TileType tSoilLow = TileLibrary.soil_low;
            TileType tSoilHigh = TileLibrary.soil_high;
            TileType tHills = TileLibrary.hills;
            TileType tMountains = TileLibrary.mountains;
            TileType tSummit = TileLibrary.summit ?? tMountains;

            TopTileType topGrassLow = TopTileLibrary.grass_low;
            TopTileType topGrassHigh = TopTileLibrary.grass_high;
            TopTileType topSavLow = TopTileLibrary.savanna_low;
            TopTileType topSavHigh = TopTileLibrary.savanna_high;
            TopTileType topJunLow = TopTileLibrary.jungle_low;
            TopTileType topJunHigh = TopTileLibrary.jungle_high;
            TopTileType topDesLow = TopTileLibrary.desert_low;
            TopTileType topDesHigh = TopTileLibrary.desert_high;
            TopTileType topSwampLow = TopTileLibrary.swamp_low;
            TopTileType topSwampHigh = TopTileLibrary.swamp_high;
            TopTileType topPermLow = TopTileLibrary.permafrost_low;
            TopTileType topPermHigh = TopTileLibrary.permafrost_high;
            TopTileType topSnowBlock = TopTileLibrary.snow_block;
            TopTileType topSnowHills = TopTileLibrary.snow_hills ?? topSnowBlock;
            TopTileType topSnowSummit = TopTileLibrary.snow_summit ?? topSnowHills;
            TopTileType topEnchLow = TopTileLibrary.enchanted_low ?? topGrassLow;
            TopTileType topEnchHigh = TopTileLibrary.enchanted_high ?? topGrassHigh;
            TopTileType topWasteLow = TopTileLibrary.wasteland_low ?? topSavLow;
            TopTileType topWasteHigh = TopTileLibrary.wasteland_high ?? topSavHigh;

            int y0 = Mathf.Clamp(yStart, 0, h);
            int y1 = Mathf.Clamp(yEnd, 0, h);

            for (int y = y0; y < y1; y++)
            {
                int rowTileOff = y * w;
                int rowByteOff = 16 + rowTileOff * 2;
                for (int x = 0; x < w; x++)
                {
                    WorldTile tile = tiles[rowTileOff + x];
                    if (tile == null) continue;

                    byte bBase = payload[rowByteOff + x * 2];
                    byte bFeat = payload[rowByteOff + x * 2 + 1];

                    bool isRiver = (bFeat & 0x10) != 0;
                    bool isSnowPeak = (bFeat & 0x40) != 0;
                    bool isImpassable = (bFeat & 0x80) != 0;
                    int biome = bFeat & 0x0F;

                    TileType mainType;
                    TopTileType topType = null;

                    if (isRiver && bBase >= 3 && bBase <= 5)
                    {
                        mainType = tShallow;
                    }
                    else
                    {
                        switch (bBase)
                        {
                            case 0: mainType = tDeep; break;
                            case 1: mainType = tClose; break;
                            case 2: mainType = tShallow; break;
                            case 3: mainType = tSand; break;
                            case 4: mainType = tSoilLow; break;
                            case 5: mainType = tSoilHigh; break;
                            case 6: mainType = tHills; break;
                            default: mainType = isImpassable ? tSummit : tMountains; break;
                        }
                    }

                    // Top biome overlay on land tiles
                    if (mainType == tSoilLow || mainType == tSoilHigh)
                    {
                        bool high = mainType == tSoilHigh;
                        switch (biome)
                        {
                            case 1: topType = high ? topGrassHigh : topGrassLow; break;
                            case 2: topType = high ? topSavHigh : topSavLow; break;
                            case 3: topType = high ? topJunHigh : topJunLow; break;
                            case 4: topType = high ? topDesHigh : topDesLow; break;
                            case 5: topType = high ? topSwampHigh : topSwampLow; break;
                            case 6: topType = high ? topPermHigh : topPermLow; break;
                            case 7: topType = topSnowBlock; break;
                            case 8: topType = high ? topEnchHigh : topEnchLow; break;
                            case 9: topType = high ? topWasteHigh : topWasteLow; break;
                            default: break;
                        }
                    }
                    else if (mainType == tHills)
                    {
                        if (isSnowPeak || biome == 7) topType = topSnowHills;
                    }
                    else if (mainType == tMountains || mainType == tSummit)
                    {
                        if (isSnowPeak || biome == 7) topType = topSnowSummit;
                    }

                    tile.setTileTypes(mainType, topType, false);
                }
            }
        }

        private static void PlantForestsFromPayload(MapBox world, byte[] payload, int w, int h)
        {
            WorldTile[] tiles = world.tiles_list;
            if (tiles == null || world.buildings == null) return;

            int planted = 0;
            const int maxTrees = 16500; // lush continent-wide forests while maintaining 60 FPS!

            for (int y = 2; y < h - 2; y += 2)
            {
                int rowTileOff = y * w;
                int rowByteOff = 16 + rowTileOff * 2;
                for (int x = 2; x < w - 2; x += 2)
                {
                    byte bBase = payload[rowByteOff + x * 2];
                    byte bFeat = payload[rowByteOff + x * 2 + 1];
                    if ((bFeat & 0x20) == 0) continue; // not forest
                    if (bBase < 4 || bBase > 5) continue; // soil only
                    if ((bFeat & 0x10) != 0) continue; // skip river tiles

                    uint hash = HashCoords(x, y);
                    if ((hash % 3u) != 0u) continue; // ~1 tree per 12 forest tiles (~6-8k lush trees on 1536x768)

                    int jx = x + (int)(hash & 1u);
                    int jy = y + (int)((hash >> 1) & 1u);
                    WorldTile tile = tiles[jy * w + jx];
                    if (tile == null || tile.building != null || tile.Type == null || tile.Type.ocean || tile.Type.liquid || tile.Type.mountains) continue;

                    int biome = bFeat & 0x0F;
                    string treeId = PickTreeForBiome(biome, hash);
                    if (!string.IsNullOrEmpty(treeId))
                    {
                        world.buildings.addBuilding(treeId, tile, false, false, BuildPlacingType.New);
                        planted++;
                        if (planted >= maxTrees) return;
                    }
                }
            }
            Debug.Log("[CK3TabletopMod] CK3 World planted " + planted + " historic forest trees.");
        }

        private static string PickTreeForBiome(int biome, uint hash)
        {
            switch (biome)
            {
                case 2: return (hash & 4u) == 0u ? "savanna_tree_1" : "savanna_tree_2";
                case 3: return "jungle_tree";
                case 4: return "palm_tree";
                case 5: return "swamp_tree";
                case 6:
                case 7: return "pine_tree";
                case 8: return (hash & 8u) == 0u ? "tree_green_2" : "birch_tree";
                case 9: return "pine_tree";
                default:
                    uint m = (hash >> 2) % 4u;
                    if (m == 0u) return "tree_green_1";
                    if (m == 1u) return "tree_green_2";
                    if (m == 2u) return "tree_green_3";
                    return "pine_tree";
            }
        }

        // =====================================================================
        // Historical De Jure Hierarchy Loader (ck3_world_dejure_*.json.gz)
        // =====================================================================

        private static void LoadAndApplyDeJure(string gzPath, int mapW, int mapH)
        {
            try
            {
                string jsonText;
                using (FileStream fs = File.OpenRead(gzPath))
                using (GZipStream gz = new GZipStream(fs, CompressionMode.Decompress))
                using (StreamReader sr = new StreamReader(gz, Encoding.UTF8))
                {
                    jsonText = sr.ReadToEnd();
                }

                JObject root = JObject.Parse(jsonText);
                int zonesX = root["zonesX"] != null ? root["zonesX"].Value<int>() : (mapW / 8);
                int zonesY = root["zonesY"] != null ? root["zonesY"].Value<int>() : (mapH / 8);
                if (zonesX <= 0 || zonesY <= 0 || zonesX != mapW / 8 || zonesY != mapH / 8)
                    throw new InvalidDataException("Historical map and terrain have different sizes.");
                bool zh = CK3InstitutionSystem.UseHanzi;

                // 1. Empires
                List<DeJureTitle> empires = new List<DeJureTitle>(48);
                Dictionary<int, int> empIdToIdx = new Dictionary<int, int>();
                JArray empArr = root["empires"] as JArray;
                if (empArr != null)
                {
                    for (int i = 0; i < empArr.Count; i++)
                    {
                        JObject o = empArr[i] as JObject;
                        if (o == null) continue;
                        int id = o["id"] != null ? o["id"].Value<int>() : (i + 1);
                        string name = PickLocalizedName(o, zh);
                        empIdToIdx.Add(id, empires.Count);
                        empires.Add(new DeJureTitle
                        {
                            Name = name,
                            Named = !string.IsNullOrEmpty(name),
                            Parent = -1,
                            Display = name
                        });
                    }
                }

                // 2. Kingdoms
                List<DeJureTitle> kingdoms = new List<DeJureTitle>(256);
                Dictionary<int, int> kingIdToIdx = new Dictionary<int, int>();
                JArray kingArr = root["kingdoms"] as JArray;
                if (kingArr != null)
                {
                    for (int i = 0; i < kingArr.Count; i++)
                    {
                        JObject o = kingArr[i] as JObject;
                        if (o == null) continue;
                        int id = o["id"] != null ? o["id"].Value<int>() : (i + 1);
                        int empId = o["empireId"] != null ? o["empireId"].Value<int>() : 0;
                        int empIdx;
                        if (!empIdToIdx.TryGetValue(empId, out empIdx)) empIdx = -1;
                        string name = PickLocalizedName(o, zh);
                        kingIdToIdx.Add(id, kingdoms.Count);
                        kingdoms.Add(new DeJureTitle
                        {
                            Name = name,
                            Named = !string.IsNullOrEmpty(name),
                            Parent = empIdx,
                            Display = name
                        });
                    }
                }

                // 3. Duchies
                List<DeJureTitle> duchies = new List<DeJureTitle>(1024);
                Dictionary<int, int> duchyIdToIdx = new Dictionary<int, int>();
                JArray duchyArr = root["duchies"] as JArray;
                if (duchyArr != null)
                {
                    for (int i = 0; i < duchyArr.Count; i++)
                    {
                        JObject o = duchyArr[i] as JObject;
                        if (o == null) continue;
                        int id = o["id"] != null ? o["id"].Value<int>() : (i + 1);
                        int kingId = o["kingdomId"] != null ? o["kingdomId"].Value<int>() : 0;
                        int kingIdx;
                        if (!kingIdToIdx.TryGetValue(kingId, out kingIdx)) kingIdx = -1;
                        string name = PickLocalizedName(o, zh);
                        duchyIdToIdx.Add(id, duchies.Count);
                        duchies.Add(new DeJureTitle
                        {
                            Name = name,
                            Named = !string.IsNullOrEmpty(name),
                            Parent = kingIdx,
                            Display = name
                        });
                    }
                }

                // 4. Decode RLE zoneDuchy map (1-based index into duchies, 0 = ocean)
                int totalZones = checked(zonesX * zonesY);
                ushort[] zoneDuchy = new ushort[totalZones];
                JArray rle = root["zoneDuchyRle"] as JArray;
                if (rle == null || (rle.Count & 1) != 0)
                    throw new InvalidDataException("Missing or truncated historical map runs.");
                int cursor = 0;
                for (int i = 0; i < rle.Count; i += 2)
                {
                    int rawId = rle[i].Value<int>();
                    int count = rle[i + 1].Value<int>();
                    int index = -1;
                    if (count <= 0 || count > totalZones - cursor || rawId < 0 ||
                        (rawId > 0 && !duchyIdToIdx.TryGetValue(rawId, out index)))
                        throw new InvalidDataException("Invalid historical duchy or run length.");
                    ushort mapped = checked((ushort)(index + 1));
                    for (int j = 0; j < count; j++) zoneDuchy[cursor++] = mapped;
                }
                if (cursor != totalZones) throw new InvalidDataException("Incomplete historical zone map.");

                CK3InstitutionSystem.LoadHistoricalDeJure(zonesX, zonesY, zoneDuchy, duchies, kingdoms, empires);
                Debug.Log(string.Format("[CK3TabletopMod] Loaded historical De Jure: zones={0}x{1}, duchies={2}, kingdoms={3}, empires={4}",
                    zonesX, zonesY, duchies.Count, kingdoms.Count, empires.Count));
            }
            catch (Exception ex)
            {
                Debug.LogError("[CK3TabletopMod] Failed to load historical De Jure: " + ex);
            }
        }

        // =====================================================================
        // 8 World Wonders & Historical Bookmarks (867 / 1066)
        // =====================================================================

        private static void LoadAndApplyBookmarksAndWonders(MapBox world, string bookmarksPath, int mapW, int mapH, string bookmarkId)
        {
            try
            {
                string raw = File.ReadAllText(bookmarksPath, Encoding.UTF8);
                JObject root = JObject.Parse(raw);

                // 1. Place all 8 iconic World Wonders
                JArray wondersArr = root["wonders"] as JArray;
                if (wondersArr != null)
                {
                    List<CK3Props3DRenderer.WorldWonderPlacement> list = new List<CK3Props3DRenderer.WorldWonderPlacement>(wondersArr.Count);
                    for (int i = 0; i < wondersArr.Count; i++)
                    {
                        JObject w = wondersArr[i] as JObject;
                        if (w == null) continue;
                        string id = w["id"] != null ? w["id"].Value<string>() : string.Empty;
                        int proto = CK3Props3DRenderer.ResolveWonderProtoIndex(id);
                        if (proto < 0) continue;

                        float nx = w["nx"] != null ? w["nx"].Value<float>() : 0.5f;
                        float ny = w["ny"] != null ? w["ny"].Value<float>() : 0.5f;
                        float wx = Mathf.Clamp(nx * mapW, 4.0f, mapW - 5.0f);
                        float wy = Mathf.Clamp(ny * mapH, 4.0f, mapH - 5.0f);

                        // Slight offset from capital center so Chang'an / GreatWall don't overlap the city hall
                        if (proto == CK3Props3DRenderer.WonderChangan) { wx += 4.5f; wy -= 3.5f; }
                        else if (proto == CK3Props3DRenderer.WonderGreatWall) { wy += 4.0f; }

                        list.Add(new CK3Props3DRenderer.WorldWonderPlacement
                        {
                            Id = id,
                            NameZh = w["nameZh"] != null ? w["nameZh"].Value<string>() : id,
                            WorldX = Mathf.Clamp(wx, 4.0f, mapW - 5.0f),
                            WorldY = Mathf.Clamp(wy, 4.0f, mapH - 5.0f),
                            YawDeg = 0.0f,
                            Scale = 1.0f,
                            ProtoIndex = proto
                        });
                    }

                    if (CK3Props3DRenderer.Instance != null)
                    {
                        CK3Props3DRenderer.Instance.SetWorldWonders(list, persistToMapStats: true);
                    }
                    Debug.Log("[CK3TabletopMod] Registered " + list.Count + " historical 3D World Wonders.");
                }

                // 2. Optionally spawn 867 or 1066 historical realms
                if (string.IsNullOrEmpty(bookmarkId)) return;

                JArray realmsArr = null;
                JObject bmContainer = root["bookmarks"] as JObject;
                if (bmContainer != null)
                {
                    JObject bmObj = bmContainer[bookmarkId] as JObject;
                    if (bmObj != null) realmsArr = bmObj["realms"] as JArray;
                }
                if (realmsArr == null)
                {
                    realmsArr = root[bookmarkId] as JArray;
                }
                if (realmsArr == null)
                {
                    Debug.LogWarning("[CK3TabletopMod] Bookmark '" + bookmarkId + "' not found in " + bookmarksPath);
                    return;
                }

                int realmsSpawned = 0;
                int citiesSpawned = 0;
                var historicalSeats = new HashSet<int>();
                bool zh = CK3InstitutionSystem.UseHanzi;

                for (int i = 0; i < realmsArr.Count; i++)
                {
                    JObject r = realmsArr[i] as JObject;
                    if (r == null) continue;

                    string realmName = PickLocalizedName(r, zh);
                    if (string.IsNullOrEmpty(realmName)) continue;
                    string colorHex = r["colorHex"] != null ? r["colorHex"].Value<string>() : string.Empty;
                    string govStr = r["gov"] != null ? r["gov"].Value<string>() : string.Empty;
                    string archStr = r["arch"] != null ? r["arch"].Value<string>() : string.Empty;
                    int tier = r["tier"] != null ? r["tier"].Value<int>() : CK3InstitutionSystem.TierKingdom;
                    float capNx = r["capitalNx"] != null ? r["capitalNx"].Value<float>() : 0.5f;
                    float capNy = r["capitalNy"] != null ? r["capitalNy"].Value<float>() : 0.5f;

                    int capTx = Mathf.Clamp(Mathf.RoundToInt(capNx * mapW), 4, mapW - 5);
                    int capTy = Mathf.Clamp(Mathf.RoundToInt(capNy * mapH), 4, mapH - 5);
                    WorldTile capTile = FindBuildTile(world, capTx, capTy, 18, requireFreeZone: true);
                    if (capTile == null) continue;

                    Actor founder = world.units.spawnNewUnit("human", capTile, false, false, 6.0f, null, false, true);
                    if (founder == null) continue;

                    Kingdom kingdom = world.kingdoms.makeNewCivKingdom(founder, null, false);
                    if (kingdom == null) continue;

                    // WorldLog takes a snapshot during construction. Resolve the
                    // bookmark name before the city first appears in the world.
                    JArray citiesArr = r["cities"] as JArray;
                    string capCityName = realmName;
                    int skipCityIdx = -1;
                    if (citiesArr != null && citiesArr.Count > 0)
                    {
                        JObject c0 = citiesArr[0] as JObject;
                        if (c0 != null)
                        {
                            string n0 = PickLocalizedName(c0, zh);
                            if (!string.IsNullOrEmpty(n0)) capCityName = n0;
                            skipCityIdx = 0;
                        }
                    }
                    City capital = CK3InstitutionSystem.BuildHistoricalCapital(world.cities, founder, capCityName);
                    if (capital == null) continue;

                    kingdom.setCapital(capital);
                    kingdom.setName(realmName);

                    ColorAsset bestColor = FindClosestKingdomColor(colorHex);
                    if (bestColor != null) kingdom.updateColor(bestColor);

                    // Stamp historical CK3 institution metadata (gov, tier, arch_style, authority)
                    int gov = CK3InstitutionSystem.ParseGovName(govStr);
                    int arch = CK3InstitutionSystem.ParseArchStyle(archStr);
                    if (kingdom.data != null)
                    {
                        if (gov >= 0) kingdom.data.set("ck3_gov", gov);
                        if (arch >= 0) kingdom.data.set("ck3_arch_style", arch);
                        kingdom.data.set("ck3_tier", Mathf.Clamp(tier, 0, CK3InstitutionSystem.TierHegemony));
                        kingdom.data.set("ck3_crown_auth", tier >= CK3InstitutionSystem.TierEmpire ? 2 : 1);
                        kingdom.data.set("ck3_mandate", gov == CK3InstitutionSystem.GovCelestial ? 82 : 70);
                    }

                    // Keep the bookmark authoritative if another city-name patch ran last.
                    if (capital.name != capCityName) capital.setName(capCityName);
                    CK3InstitutionSystem.RegisterHistoricalToponym(capital, historicalSeats);
                    ClaimNeighborZones(world, capital, capTile.zone, radiusZones: 1);
                    PopulateStarterCity(world, kingdom, capital, capTile, isCapital: true, tier: tier);

                    realmsSpawned++;
                    citiesSpawned++;

                    // Secondary historical cities
                    if (citiesArr != null)
                    {
                        for (int ci = 0; ci < citiesArr.Count; ci++)
                        {
                            if (ci == skipCityIdx) continue;
                            JObject co = citiesArr[ci] as JObject;
                            if (co == null) continue;

                            float cnx = co["nx"] != null ? co["nx"].Value<float>() : capNx;
                            float cny = co["ny"] != null ? co["ny"].Value<float>() : capNy;
                            int ctx = Mathf.Clamp(Mathf.RoundToInt(cnx * mapW), 4, mapW - 5);
                            int cty = Mathf.Clamp(Mathf.RoundToInt(cny * mapH), 4, mapH - 5);

                            WorldTile cTile = FindBuildTile(world, ctx, cty, 14, requireFreeZone: true);
                            if (cTile == null || cTile.zone == null || cTile.zone.city != null) continue;

                            Actor pioneer = world.units.spawnNewUnit("human", cTile, false, false, 6.0f, null, false, true);
                            if (pioneer == null) continue;
                            pioneer.setKingdom(kingdom);

                            City subCity = world.cities.newCity(kingdom, cTile.zone, pioneer);
                            if (subCity == null) continue;
                            subCity.setUnitMetas(pioneer);
                            pioneer.joinCity(subCity);

                            string subName = PickLocalizedName(co, zh);
                            if (!string.IsNullOrEmpty(subName))
                            {
                                subCity.setName(subName);
                                CK3InstitutionSystem.RegisterHistoricalToponym(subCity, historicalSeats);
                            }

                            ClaimNeighborZones(world, subCity, cTile.zone, radiusZones: 1);
                            PopulateStarterCity(world, kingdom, subCity, cTile, isCapital: false, tier: tier);
                            citiesSpawned++;
                        }
                    }
                }

                world.kingdoms.checkLists();
                world.cities.checkLists();
                ExpandHistoricalTerritoriesBFS(world);

                CK3InstitutionSystem.FlushToMapStats();
                CK3InstitutionSystem.NotifyExternalStateChanged();
                Debug.Log(string.Format("[CK3TabletopMod] Spawned CK3 {0} bookmark: {1} historical realms, {2} cities.",
                    bookmarkId, realmsSpawned, citiesSpawned));
            }
            catch (Exception ex)
            {
                Debug.LogError("[CK3TabletopMod] Failed to apply bookmarks/wonders: " + ex);
            }
        }

        private static void PopulateStarterCity(MapBox world, Kingdom k, City city, WorldTile center, bool isCapital, int tier)
        {
            if (world == null || k == null || city == null || center == null) return;

            // Place level-appropriate hall + temple (capital) + starter houses so multi-civ 3D buildings appear immediately!
            string hallId = isCapital
                ? (tier >= CK3InstitutionSystem.TierEmpire ? "hall_human_2" : "hall_human_1")
                : "hall_human_1";
            TryPlaceCityBuilding(world, k, center, hallId, 0, 0);

            if (isCapital)
            {
                TryPlaceCityBuilding(world, k, center, "temple_human", 4, 0);
                TryPlaceCityBuilding(world, k, center, "house_human_4", -4, 1);
                TryPlaceCityBuilding(world, k, center, "house_human_2", 0, 4);
                TryPlaceCityBuilding(world, k, center, "house_human_1", 1, -4);
            }
            else
            {
                TryPlaceCityBuilding(world, k, center, "house_human_2", 3, 1);
                TryPlaceCityBuilding(world, k, center, "house_human_1", -3, -1);
            }

            int popCount = isCapital ? 14 : 8;
            for (int i = 0; i < popCount; i++)
            {
                int ox = (i % 5) - 2;
                int oy = (i / 5) - 1;
                WorldTile t = FindBuildTile(world, center.x + ox, center.y + oy, 4, requireFreeZone: false);
                if (t == null) t = center;
                Actor u = world.units.spawnNewUnit("human", t, false, false, 6.0f, null, false, true);
                if (u != null)
                {
                    u.setKingdom(k);
                    u.joinCity(city);
                }
            }
        }

        private static void TryPlaceCityBuilding(MapBox world, Kingdom k, WorldTile anchor, string bldgId, int dx, int dy)
        {
            WorldTile t = FindBuildTile(world, anchor.x + dx, anchor.y + dy, 4, requireFreeZone: false);
            if (t == null || t.building != null) return;
            Building b = world.buildings.addBuilding(bldgId, t, false, false, BuildPlacingType.New);
            if (b != null)
            {
                b.setKingdom(k);
            }
        }

        private struct TerritoryBfsNode
        {
            public int Zx;
            public int Zy;
            public int Dist;
            public int MaxDist;
            public City OwnerCity;
            public int OriginDjKingdom;
            public int OriginDjEmpire;
        }

        /// <summary>
        /// Multi-source BFS expansion across walkable land TileZones so 867 / 1066 historical realms
        /// immediately form contiguous imperial borders and large curved calligraphy names on frame 0.
        /// Never crosses oceans/impassable mountain summits and never steals another city's zones.
        /// </summary>
        private static void ExpandHistoricalTerritoriesBFS(MapBox world)
        {
            if (world == null || world.zone_calculator == null || world.cities == null || world.cities.list == null) return;
            ZoneCalculator zc = world.zone_calculator;
            int zw = zc.zones_total_x;
            int zh = zc.zones_total_y;
            if (zw <= 0 || zh <= 0) return;

            bool[] visited = new bool[zw * zh];
            Queue<TerritoryBfsNode> q = new Queue<TerritoryBfsNode>(2048);

            // Seed BFS from every existing city's zones
            List<City> cities = world.cities.list;
            for (int i = 0; i < cities.Count; i++)
            {
                City c = cities[i];
                if (c == null || c.isRekt() || c.kingdom == null || c.kingdom.isRekt()) continue;

                int tier = CK3InstitutionSystem.TierKingdom;
                if (c.kingdom.data != null)
                {
                    c.kingdom.data.get("ck3_tier", out tier, CK3InstitutionSystem.TierKingdom);
                }
                int baseRadius = tier >= CK3InstitutionSystem.TierEmpire ? 12 : (tier >= CK3InstitutionSystem.TierKingdom ? 9 : 7);
                if (c.isCapitalCity()) baseRadius += 1;

                int djDuchy, djKingdom, djEmpire;
                CK3InstitutionSystem.GetCityDeJure(c, out djDuchy, out djKingdom, out djEmpire);

                for (int zi = 0; zi < c.zones.Count; zi++)
                {
                    TileZone z = c.zones[zi];
                    if (z == null) continue;
                    int idx = z.y * zw + z.x;
                    if (idx < 0 || idx >= visited.Length || visited[idx]) continue;
                    visited[idx] = true;
                    q.Enqueue(new TerritoryBfsNode
                    {
                        Zx = z.x,
                        Zy = z.y,
                        Dist = 0,
                        MaxDist = baseRadius,
                        OwnerCity = c,
                        OriginDjKingdom = djKingdom,
                        OriginDjEmpire = djEmpire
                    });
                }
            }

            int[] dx4 = new int[] { 1, -1, 0, 0 };
            int[] dy4 = new int[] { 0, 0, 1, -1 };
            int expandedZones = 0;

            while (q.Count > 0)
            {
                TerritoryBfsNode cur = q.Dequeue();
                int nextDist = cur.Dist + 1;
                if (nextDist > cur.MaxDist + 2) continue;

                for (int d = 0; d < 4; d++)
                {
                    int nx = cur.Zx + dx4[d];
                    int ny = cur.Zy + dy4[d];
                    if (nx < 0 || ny < 0 || nx >= zw || ny >= zh) continue;
                    int nIdx = ny * zw + nx;
                    if (visited[nIdx]) continue;

                    TileZone nz = zc.getZone(nx, ny);
                    if (nz == null || nz.city != null)
                    {
                        visited[nIdx] = true;
                        continue;
                    }
                    if (!IsExpandableLandZone(nz))
                    {
                        visited[nIdx] = true;
                        continue;
                    }

                    // De Jure affinity: +2 bonus reach inside matching historical de jure kingdom/empire
                    int effMax = cur.MaxDist;
                    if (cur.OriginDjKingdom >= 0 || cur.OriginDjEmpire >= 0)
                    {
                        int nDuchy = CK3InstitutionSystem.DuchyIndexOfZone(nz);
                        if (nDuchy >= 0)
                        {
                            DeJureTitle dObj = CK3InstitutionSystem.GetDuchy(nDuchy);
                            int nKing = dObj != null ? dObj.Parent : -1;
                            int nEmp = -1;
                            if (nKing >= 0)
                            {
                                DeJureTitle kObj = CK3InstitutionSystem.GetDeJureKingdom(nKing);
                                if (kObj != null) nEmp = kObj.Parent;
                            }
                            if ((cur.OriginDjKingdom >= 0 && nKing == cur.OriginDjKingdom) ||
                                (cur.OriginDjEmpire >= 0 && nEmp == cur.OriginDjEmpire))
                            {
                                effMax = cur.MaxDist + 2;
                            }
                        }
                    }

                    if (nextDist > effMax) continue;

                    visited[nIdx] = true;
                    cur.OwnerCity.addZone(nz);
                    expandedZones++;

                    q.Enqueue(new TerritoryBfsNode
                    {
                        Zx = nx,
                        Zy = ny,
                        Dist = nextDist,
                        MaxDist = cur.MaxDist,
                        OwnerCity = cur.OwnerCity,
                        OriginDjKingdom = cur.OriginDjKingdom,
                        OriginDjEmpire = cur.OriginDjEmpire
                    });
                }
            }

            // Gap-fill pass (2 iterations): absorb isolated 1-zone enclosed pockets surrounded by >=3 neighbors of the same realm
            for (int pass = 0; pass < 2; pass++)
            {
                for (int zy = 1; zy < zh - 1; zy++)
                {
                    for (int zx = 1; zx < zw - 1; zx++)
                    {
                        TileZone z = zc.getZone(zx, zy);
                        if (z == null || z.city != null || !IsExpandableLandZone(z)) continue;

                        City candidate = null;
                        Kingdom candKing = null;
                        int sameCount = 0;
                        for (int d = 0; d < 4; d++)
                        {
                            TileZone nb = zc.getZone(zx + dx4[d], zy + dy4[d]);
                            if (nb == null || nb.city == null || nb.city.kingdom == null) continue;
                            if (candKing == null)
                            {
                                candKing = nb.city.kingdom;
                                candidate = nb.city;
                                sameCount = 1;
                            }
                            else if (nb.city.kingdom == candKing)
                            {
                                sameCount++;
                            }
                        }
                        if (sameCount >= 3 && candidate != null)
                        {
                            candidate.addZone(z);
                            expandedZones++;
                        }
                    }
                }
            }

            // Refresh all city borders & neighbor links
            for (int i = 0; i < cities.Count; i++)
            {
                City c = cities[i];
                if (c == null || c.isRekt()) continue;
                c.recalculateNeighbourZones();
                c.recalculateNeighbourCities();
            }

            Debug.Log("[CK3TabletopMod] Historical territory BFS expanded +" + expandedZones + " contiguous zones.");
        }

        private static bool IsExpandableLandZone(TileZone z)
        {
            if (z == null || z.tiles == null || z.tiles.Length == 0) return false;
            int landCount = 0;
            int summitCount = 0;
            // Sample every 4th tile inside the 8x8 zone (16 fast samples)
            int step = Mathf.Max(1, z.tiles.Length / 16);
            int samples = 0;
            for (int i = 0; i < z.tiles.Length; i += step)
            {
                WorldTile t = z.tiles[i];
                if (t == null || t.Type == null) continue;
                samples++;
                if (t.Type.summit) { summitCount++; continue; }
                if (!t.Type.ocean && !t.Type.liquid && !t.Type.lava) landCount++;
            }
            if (samples <= 0) return false;
            if (summitCount * 2 >= samples) return false; // do not paint over impassable Himalayan/Alpine peaks
            return landCount * 4 >= samples; // >=25% walkable land (preserves river deltas, peninsulas & islands while blocking open ocean)
        }

        private static void ClaimNeighborZones(MapBox world, City city, TileZone centerZone, int radiusZones)
        {
            if (world == null || world.zone_calculator == null || city == null || centerZone == null) return;
            ZoneCalculator zc = world.zone_calculator;
            for (int dzY = -radiusZones; dzY <= radiusZones; dzY++)
            {
                for (int dzX = -radiusZones; dzX <= radiusZones; dzX++)
                {
                    if (dzX == 0 && dzY == 0) continue;
                    int zx = centerZone.x + dzX;
                    int zy = centerZone.y + dzY;
                    if (zx < 0 || zy < 0 || zx >= zc.zones_total_x || zy >= zc.zones_total_y) continue;
                    TileZone nz = zc.getZone(zx, zy);
                    if (nz == null || nz.city != null) continue;
                    if (nz.centerTile == null || nz.centerTile.Type == null || nz.centerTile.Type.ocean || nz.centerTile.Type.liquid) continue;
                    city.addZone(nz);
                }
            }
        }

        private static WorldTile FindBuildTile(MapBox world, int cx, int cy, int maxRadius, bool requireFreeZone)
        {
            int w = MapBox.width;
            int h = MapBox.height;
            WorldTile[] tiles = world.tiles_list;
            if (tiles == null || w <= 0 || h <= 0) return null;

            for (int r = 0; r <= maxRadius; r++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (r > 0 && Mathf.Abs(dx) != r && Mathf.Abs(dy) != r) continue;
                        int tx = cx + dx;
                        int ty = cy + dy;
                        if (tx < 2 || ty < 2 || tx >= w - 2 || ty >= h - 2) continue;
                        WorldTile t = tiles[ty * w + tx];
                        if (t == null || t.Type == null) continue;
                        if (t.Type.ocean || t.Type.liquid || t.Type.lava || t.Type.mountains || t.Type.summit) continue;
                        if (requireFreeZone && (t.zone == null || t.zone.city != null)) continue;
                        return t;
                    }
                }
            }
            return null;
        }

        private static ColorAsset FindClosestKingdomColor(string hex)
        {
            if (AssetManager.kingdom_colors_library == null || AssetManager.kingdom_colors_library.list == null) return null;
            List<ColorAsset> list = AssetManager.kingdom_colors_library.list;
            if (list.Count == 0) return null;

            Color target;
            if (string.IsNullOrEmpty(hex) || !ColorUtility.TryParseHtmlString(hex, out target))
            {
                return list[0];
            }

            ColorAsset best = list[0];
            float bestDist = float.MaxValue;
            for (int i = 0; i < list.Count; i++)
            {
                ColorAsset ca = list[i];
                if (ca == null) continue;
                Color c = ca.getColorMain();
                float dr = c.r - target.r;
                float dg = c.g - target.g;
                float db = c.b - target.b;
                float d = dr * dr + dg * dg + db * db;
                if (d < bestDist)
                {
                    bestDist = d;
                    best = ca;
                }
            }
            return best;
        }

        private static string PickLocalizedName(JObject o, bool zh)
        {
            if (o == null) return string.Empty;
            string nZh = o["nameZh"] != null ? o["nameZh"].Value<string>() : string.Empty;
            string nEn = o["nameEn"] != null ? o["nameEn"].Value<string>() : string.Empty;
            // The two historical imports share one translated label for
            // Visayas (Philippines) and Vijaya (Champa). Keep user overrides.
            if (nZh == "毗舍耶")
            {
                string key = o["key"] != null ? o["key"].Value<string>() : null;
                if (key == "d_PHI_visayas") nZh = "米沙鄢";
                else if (key == "d_vijaya") nZh = "毗阇耶";
            }
            // The other Bali is an island in Yavakadvipa. Qualify only
            // the inland duchy with the name of its historical kingdom.
            if (nEn == "Bali" && o["key"]?.Value<string>() == "d_bali") nEn = "Bali (Bale)";
            if (zh) return !string.IsNullOrEmpty(nZh) ? nZh : nEn;
            return !string.IsNullOrEmpty(nEn) ? nEn : nZh;
        }

        private static uint HashCoords(int x, int y)
        {
            uint h = (uint)(x * 374761393 + y * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            return h ^ (h >> 16);
        }
    }
}
