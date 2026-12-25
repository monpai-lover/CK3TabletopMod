using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CK3TabletopMod
{
    public sealed class NativeTitleDef
    {
        public int Id;
        public string Key = string.Empty;
        public string NameZh = string.Empty;
        public string NameEn = string.Empty;
        public int ParentId = -1;     // county->duchy, duchy->kingdom, kingdom->empire, empire->hegemony
        public int SecondaryId = -1;  // kingdom->hegemony (optional)
        public int CapitalId = -1;    // county->capProv, upper->capCounty
        public Color32 Color = new Color32(160, 140, 110, 255);
        public int CultureId = -1;    // county only
        public int FaithId = -1;      // county only

        public string DisplayName
        {
            get
            {
                if (CK3InstitutionSystem.UseHanzi)
                    return !string.IsNullOrEmpty(NameZh) ? NameZh : NameEn;
                return !string.IsNullOrEmpty(NameEn) ? NameEn : NameZh;
            }
        }
    }

    public sealed class NativeCultureDef
    {
        public int Id;
        public string Key = string.Empty;
        public string NameZh = string.Empty;
        public string NameEn = string.Empty;
        public Color32 Color = new Color32(140, 150, 120, 255);
        public int ArchStyle;
    }

    public sealed class NativeFaithDef
    {
        public int Id;
        public string Key = string.Empty;
        public string NameZh = string.Empty;
        public string NameEn = string.Empty;
        public Color32 Color = new Color32(170, 155, 95, 255);
    }

    public sealed class NativeHistoryRealmDef
    {
        public int Id;
        public string TitleKey = string.Empty;
        public string NameZh = string.Empty;
        public string NameEn = string.Empty;
        public string RulerZh = string.Empty;
        public string DynastyZh = string.Empty;
        public int Tier;
        public int Gov;
        public int ArchStyle;
        public Color32 Color = new Color32(180, 140, 80, 255);
        public int CapProv = -1;
        public int CapCounty = -1;
        public int LiegeRealmId = -1;
    }

    public sealed class NativeHistorySnapshot
    {
        public string DateStr = "1066.9.15";
        public string TitleZh = "1066 · 北宋与诺曼征服";
        public int Year = 1066;
        public int Month = 9;
        public int Day = 15;
        public int[] CountyRealm;
        public int[] CountyVassal;
        public int[] CountyHolder;
        public int[] CountyCulture;
        public int[] CountyFaith;
        public int[] CountyDuchy;
        public int[] DuchyKing;
        public int[] KingEmp;
        public List<NativeHistoryRealmDef> Realms = new List<NativeHistoryRealmDef>(256);
    }

    public struct NativeForestPoint
    {
        public float WorldX;
        public float WorldY;
        public byte Species;    // 0..6 (CK3Tree_Leaf_Single..Sakura)
        public float ScaleMul;  // 0.60..1.60
    }

    /// <summary>
    /// Tier 5 (#118): Pure CK3 Native 13,269-Province World Asset & Database Loader.
    /// Zero WorldBox WorldTile/TileZone dependencies!
    /// Loads Data/CK3Native/* into GPU RG16 indirection texture + CPU O(1) lookup grid + CSR adjacency graph + 6-tier titles.
    /// </summary>
    public sealed class CK3NativeWorldData
    {
        public const float WorldWidth = 1536.0f;
        public const float WorldHeight = 768.0f;

        public bool IsLoaded { get; private set; }
        public string LastError { get; private set; } = string.Empty;

        public int IndW = 9216;
        public int IndH = 4608;
        public int MaxProvId = 13269;
        public int ProvCount { get { return MaxProvId + 1; } }

        // O(1) CPU province picker (length IndW * IndH)
        public ushort[] ProvGrid;

        // Per-province static arrays (length ProvCount = 13270)
        public byte[] ProvCat;          // 0=land, 1=sea, 2=river, 3=lake, 4=impassable
        public byte[] ProvTerrain;      // terrain biome id
        public float[] ProvCx;          // normalized [0..1] X (west->east)
        public float[] ProvCy;          // normalized [0..1] Y (south->north)
        public int[] CountyOfProv;      // -1 if sea/uninhabited
        public int[] ImpassableHostProv; // nearest habitable land province for cat==4 impassable mountains (prevents black borders!)
        public int[] AdjOff;            // CSR offsets (length ProvCount + 1)
        public int[] AdjNbr;            // CSR neighbor province IDs
        public NativeForestPoint[] ForestPoints = new NativeForestPoint[0];

        // Full 6-tier title hierarchy + cultures + faiths
        public List<NativeTitleDef> Counties = new List<NativeTitleDef>(4500);
        public List<NativeTitleDef> Duchies = new List<NativeTitleDef>(1300);
        public List<NativeTitleDef> Kingdoms = new List<NativeTitleDef>(300);
        public List<NativeTitleDef> Empires = new List<NativeTitleDef>(100);
        public List<NativeTitleDef> Hegemonies = new List<NativeTitleDef>(12);
        public List<NativeCultureDef> Cultures = new List<NativeCultureDef>(256);
        public List<NativeFaithDef> Faiths = new List<NativeFaithDef>(128);

        // Precomputed provinces per county for instant LUT painting
        public List<int>[] CountyProvinces;

        // GPU textures
        public Texture2D IndirectionTex;
        public Texture2D HeightRiverTex;
        public Texture2D MacroColorTex;
        public Texture2D FlatMapTex;
        public Texture2D WaterColorTex;

        // CPU elevation sampler cache (matches HeightRiverTex.r for exact 3D placement!)
        private byte[] _heightBytes;
        private int _heightW;
        private int _heightH;

        // Cached historical snapshots
        public NativeHistorySnapshot History1066;
        public NativeHistorySnapshot History867;

        public static string GetNativeDataDir()
        {
            string modDir = Main.ModFolderPath;
            if (string.IsNullOrEmpty(modDir) && Main.Instance != null)
            {
                try { modDir = Main.Instance.GetDeclaration().FolderPath; } catch { }
            }
            return string.IsNullOrEmpty(modDir)
                ? Path.Combine("Data", "CK3Native")
                : Path.Combine(Path.Combine(modDir, "Data"), "CK3Native");
        }

        public static bool IsNativeDataInstalled()
        {
            string dir = GetNativeDataDir();
            bool hasInd = File.Exists(Path.Combine(dir, "indirection_9216x4608.bin.gz")) ||
                          File.Exists(Path.Combine(dir, "indirection_4608x2304.bin.gz"));
            return hasInd && File.Exists(Path.Combine(dir, "provinces_db.json.gz"));
        }

        public bool LoadAll()
        {
            if (IsLoaded) return true;
            LastError = string.Empty;
            string dir = GetNativeDataDir();

            string dbPath = Path.Combine(dir, "provinces_db.json.gz");
            string heightPath = File.Exists(Path.Combine(dir, "height_rivers_4096x2048.png"))
                ? Path.Combine(dir, "height_rivers_4096x2048.png")
                : Path.Combine(dir, "height_rivers_2048x1024.png");
            string macroPath = File.Exists(Path.Combine(dir, "macro_colormap_4096x2048.jpg"))
                ? Path.Combine(dir, "macro_colormap_4096x2048.jpg")
                : Path.Combine(dir, "macro_colormap_2048x1024.jpg");
            string flatPath = Path.Combine(dir, "flatmap_2048x1024.jpg");
            string waterPath = Path.Combine(dir, "watercolor_2048x1024.jpg");
            string forestPath = Path.Combine(dir, "forest_points.bin.gz");
            string h1066Path = Path.Combine(dir, "history_1066.json.gz");
            string h867Path = Path.Combine(dir, "history_867.json.gz");

            if (!File.Exists(dbPath))
            {
                LastError = "Missing CK3Native provinces_db.json.gz in " + dir;
                Debug.LogWarning("[CK3Native] " + LastError);
                return false;
            }

            try
            {
                float t0 = Time.realtimeSinceStartup;

                // 1. Parse provinces_db.json.gz (sets IndW & IndH from database!)
                if (!LoadProvinceDatabase(dbPath)) return false;

                // 2. Load indirection_{IndW}x{IndH}.bin.gz (prefer 9216x4608, fallback 4608x2304)
                string indPath = Path.Combine(dir, string.Format("indirection_{0}x{1}.bin.gz", IndW, IndH));
                if (!File.Exists(indPath))
                {
                    if (File.Exists(Path.Combine(dir, "indirection_9216x4608.bin.gz")))
                    {
                        IndW = 9216; IndH = 4608;
                        indPath = Path.Combine(dir, "indirection_9216x4608.bin.gz");
                    }
                    else if (File.Exists(Path.Combine(dir, "indirection_4608x2304.bin.gz")))
                    {
                        IndW = 4608; IndH = 2304;
                        indPath = Path.Combine(dir, "indirection_4608x2304.bin.gz");
                    }
                    else
                    {
                        LastError = "Missing indirection binary in " + dir;
                        return false;
                    }
                }
                if (!LoadIndirectionGrid(indPath)) return false;

                // 3. Load raster map textures (4K Height/Rivers PNG, 4K Macro Colormap JPG, FlatMap JPG)
                HeightRiverTex = LoadImageTexture(heightPath, linear: true, keepReadable: true);
                if (HeightRiverTex != null)
                {
                    _heightW = HeightRiverTex.width;
                    _heightH = HeightRiverTex.height;
                    Color32[] cols = HeightRiverTex.GetPixels32();
                    _heightBytes = new byte[cols.Length];
                    for (int i = 0; i < cols.Length; i++) _heightBytes[i] = cols[i].r;
                    HeightRiverTex.Apply(false, true);
                }

                MacroColorTex = LoadImageTexture(macroPath, linear: false, keepReadable: false);
                FlatMapTex = LoadImageTexture(flatPath, linear: false, keepReadable: false);
                if (File.Exists(waterPath)) WaterColorTex = LoadImageTexture(waterPath, linear: false, keepReadable: false);

                // 4. Load 3D forest point cloud (forest_points.bin.gz)
                if (File.Exists(forestPath)) LoadForestPoints(forestPath);

                // 5. Parse 1066 & 867 history snapshots
                if (File.Exists(h1066Path)) History1066 = LoadHistorySnapshot(h1066Path);
                if (File.Exists(h867Path)) History867 = LoadHistorySnapshot(h867Path);

                IsLoaded = true;
                float elapsed = Time.realtimeSinceStartup - t0;
                Debug.Log(string.Format(
                    "[CK3Native] Loaded 100% pure CK3 world in {0:F2}s: ind={1}x{2}, provs={3}, counties={4}, duchies={5}, kingdoms={6}, empires={7}, forestPts={8}, heightTex={9}x{10}",
                    elapsed, IndW, IndH, ProvCount, Counties.Count, Duchies.Count, Kingdoms.Count, Empires.Count,
                    ForestPoints != null ? ForestPoints.Length : 0, _heightW, _heightH));
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                Debug.LogError("[CK3Native] Failed to load native CK3 data: " + ex);
                Dispose();
                return false;
            }
        }

        public void Dispose()
        {
            if (IndirectionTex != null) { UnityEngine.Object.Destroy(IndirectionTex); IndirectionTex = null; }
            if (HeightRiverTex != null) { UnityEngine.Object.Destroy(HeightRiverTex); HeightRiverTex = null; }
            if (MacroColorTex != null) { UnityEngine.Object.Destroy(MacroColorTex); MacroColorTex = null; }
            if (FlatMapTex != null) { UnityEngine.Object.Destroy(FlatMapTex); FlatMapTex = null; }
            if (WaterColorTex != null) { UnityEngine.Object.Destroy(WaterColorTex); WaterColorTex = null; }
            ProvGrid = null;
            _heightBytes = null;
            IsLoaded = false;
        }

        public int GetProvinceAtWorldPos(float wx, float wy)
        {
            if (ProvGrid == null || IndW <= 0 || IndH <= 0) return 0;
            float nx = wx / WorldWidth;
            float ny = wy / WorldHeight;
            if (nx < 0f || nx >= 1f || ny < 0f || ny >= 1f) return 0;
            int px = Mathf.Clamp((int)(nx * IndW), 0, IndW - 1);
            int py = Mathf.Clamp((int)(ny * IndH), 0, IndH - 1);
            return ProvGrid[py * IndW + px];
        }

        public Vector2 GetProvinceWorldXY(int provId)
        {
            if (provId <= 0 || provId >= ProvCount || ProvCx == null) return new Vector2(WorldWidth * 0.5f, WorldHeight * 0.5f);
            return new Vector2(ProvCx[provId] * WorldWidth, ProvCy[provId] * WorldHeight);
        }

        public bool IsSeaProvince(int provId)
        {
            if (provId <= 0 || provId >= ProvCount) return true;
            if (ProvCat != null && (ProvCat[provId] == 1 || ProvCat[provId] == 2 || ProvCat[provId] == 3)) return true;
            return CountyOfProv == null || CountyOfProv[provId] < 0;
        }

        public bool IsImpassableProvince(int provId)
        {
            if (provId <= 0 || provId >= ProvCount) return true;
            return ProvCat != null && ProvCat[provId] == 4;
        }

        public float SampleElevation01(float wx, float wy)
        {
            if (_heightBytes == null || _heightW <= 0 || _heightH <= 0) return 0.15f;
            float nx = Mathf.Clamp01(wx / WorldWidth);
            float ny = Mathf.Clamp01(wy / WorldHeight);
            int px = Mathf.Clamp((int)(nx * (_heightW - 1)), 0, _heightW - 1);
            int py = Mathf.Clamp((int)(ny * (_heightH - 1)), 0, _heightH - 1);
            return _heightBytes[py * _heightW + px] / 255.0f;
        }

        public float SampleTerrainSurfaceZ(float wx, float wy, float flatMapLerp, float heightScale)
        {
            float elev = SampleElevation01(wx, wy);
            float landH = Mathf.Max(0.0f, elev - 0.15f) / 0.85f;
            float shaped = Mathf.Pow(landH, 1.35f);
            float lift = shaped * heightScale * Mathf.Clamp01(1.0f - flatMapLerp);
            return TabletopStageManager.MapPlaneZ - lift;
        }

        // =====================================================================
        // Private Loaders
        // =====================================================================

        private bool LoadIndirectionGrid(string gzPath)
        {
            int pixelCount = IndW * IndH;
            int expectedBytes = pixelCount * 2;
            byte[] rawBytes;

            using (FileStream fs = File.OpenRead(gzPath))
            using (GZipStream gz = new GZipStream(fs, CompressionMode.Decompress))
            using (MemoryStream ms = new MemoryStream(expectedBytes))
            {
                gz.CopyTo(ms);
                rawBytes = ms.ToArray();
            }

            if (rawBytes.Length < expectedBytes)
            {
                LastError = string.Format("Indirection file truncated: {0} < {1}", rawBytes.Length, expectedBytes);
                return false;
            }

            ProvGrid = new ushort[pixelCount];
            Buffer.BlockCopy(rawBytes, 0, ProvGrid, 0, expectedBytes);

            IndirectionTex = new Texture2D(IndW, IndH, TextureFormat.RG16, false, true);
            IndirectionTex.name = "CK3Native_IndirectionRG16";
            IndirectionTex.filterMode = FilterMode.Point;
            IndirectionTex.wrapMode = TextureWrapMode.Clamp;
            IndirectionTex.LoadRawTextureData(rawBytes);
            IndirectionTex.Apply(false, true);
            return true;
        }

        private bool LoadProvinceDatabase(string gzPath)
        {
            string json = ReadGzipUtf8(gzPath);
            JObject root = JObject.Parse(json);

            MaxProvId = ReadInt(root, "maxProvId", 13269);
            IndW = ReadInt(root, "indW", 4608);
            IndH = ReadInt(root, "indH", 2304);
            int n = ProvCount;

            ProvCat = ReadByteArray(root["cat"] as JArray, n);
            ProvTerrain = ReadByteArray(root["terrain"] as JArray, n);
            ProvCx = ReadFloatArray(root["cx"] as JArray, n);
            ProvCy = ReadFloatArray(root["cy"] as JArray, n);
            CountyOfProv = ReadIntArray(root["countyOfProv"] as JArray, n, -1);

            JArray offArr = root["adjOff"] as JArray;
            JArray nbrArr = root["adjNbr"] as JArray;
            AdjOff = offArr != null ? ReadIntArray(offArr, offArr.Count, 0) : new int[n + 1];
            AdjNbr = nbrArr != null ? ReadIntArray(nbrArr, nbrArr.Count, 0) : new int[0];

            ParseTitleList(root["counties"] as JArray, Counties, "duchyId", null, "capProv");
            ParseTitleList(root["duchies"] as JArray, Duchies, "kingId", null, "capCounty");
            ParseTitleList(root["kingdoms"] as JArray, Kingdoms, "empId", "hegId", "capCounty");
            ParseTitleList(root["empires"] as JArray, Empires, "hegId", null, "capCounty");
            ParseTitleList(root["hegemonies"] as JArray, Hegemonies, null, null, "capCounty");

            Cultures.Clear();
            JArray cultArr = root["cultures"] as JArray;
            if (cultArr != null)
            {
                for (int i = 0; i < cultArr.Count; i++)
                {
                    JObject o = cultArr[i] as JObject;
                    if (o == null) continue;
                    Cultures.Add(new NativeCultureDef
                    {
                        Id = ReadInt(o, "id", i),
                        Key = ReadStr(o, "key"),
                        NameZh = ReadStr(o, "nameZh"),
                        NameEn = ReadStr(o, "nameEn"),
                        Color = ParseHex32(ReadStr(o, "col"), 140, 150, 120),
                        ArchStyle = ReadInt(o, "arch", 3)
                    });
                }
            }

            Faiths.Clear();
            JArray faithArr = root["faiths"] as JArray;
            if (faithArr != null)
            {
                for (int i = 0; i < faithArr.Count; i++)
                {
                    JObject o = faithArr[i] as JObject;
                    if (o == null) continue;
                    Faiths.Add(new NativeFaithDef
                    {
                        Id = ReadInt(o, "id", i),
                        Key = ReadStr(o, "key"),
                        NameZh = ReadStr(o, "nameZh"),
                        NameEn = ReadStr(o, "nameEn"),
                        Color = ParseHex32(ReadStr(o, "col"), 175, 155, 95)
                    });
                }
            }

            // Build reverse lookup: county -> list of provinces
            CountyProvinces = new List<int>[Counties.Count];
            for (int c = 0; c < Counties.Count; c++) CountyProvinces[c] = new List<int>(4);
            for (int p = 1; p < n; p++)
            {
                int cid = CountyOfProv[p];
                if (cid >= 0 && cid < Counties.Count)
                {
                    CountyProvinces[cid].Add(p);
                }
            }

            // Build impassable mountain host lookup (first habitable neighbor province -> prevents black mountain outlines!)
            ImpassableHostProv = new int[n];
            for (int p = 0; p < n; p++) ImpassableHostProv[p] = -1;
            if (AdjOff != null && AdjNbr != null && AdjOff.Length > n)
            {
                for (int p = 1; p < n; p++)
                {
                    if (!IsImpassableProvince(p)) continue;
                    int o0 = AdjOff[p];
                    int o1 = AdjOff[p + 1];
                    for (int e = o0; e < o1; e++)
                    {
                        int nb = AdjNbr[e];
                        if (nb > 0 && nb < n && CountyOfProv[nb] >= 0)
                        {
                            ImpassableHostProv[p] = nb;
                            break;
                        }
                    }
                }
            }
            return true;
        }

        private void LoadForestPoints(string gzPath)
        {
            try
            {
                byte[] buf;
                using (FileStream fs = File.OpenRead(gzPath))
                using (GZipStream gz = new GZipStream(fs, CompressionMode.Decompress))
                using (MemoryStream ms = new MemoryStream(360000))
                {
                    gz.CopyTo(ms);
                    buf = ms.ToArray();
                }
                if (buf.Length < 4) return;
                uint count = BitConverter.ToUInt32(buf, 0);
                int maxPossible = (buf.Length - 4) / 12;
                int n = (int)Math.Min(count, (uint)maxPossible);
                ForestPoints = new NativeForestPoint[n];
                int off = 4;
                for (int i = 0; i < n; i++)
                {
                    float nx = BitConverter.ToSingle(buf, off);
                    float ny = BitConverter.ToSingle(buf, off + 4);
                    byte sp = buf[off + 8];
                    byte sc = buf[off + 9];
                    ForestPoints[i] = new NativeForestPoint
                    {
                        WorldX = nx * WorldWidth,
                        WorldY = ny * WorldHeight,
                        Species = (byte)(sp % 7),
                        ScaleMul = Mathf.Clamp(sc / 100.0f, 0.55f, 1.65f)
                    };
                    off += 12;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3Native] Failed to load forest_points.bin.gz: " + ex.Message);
                ForestPoints = new NativeForestPoint[0];
            }
        }

        private static NativeHistorySnapshot LoadHistorySnapshot(string gzPath)
        {
            string json = ReadGzipUtf8(gzPath);
            JObject root = JObject.Parse(json);
            NativeHistorySnapshot snap = new NativeHistorySnapshot();
            snap.DateStr = ReadStr(root, "date", "1066.9.15");
            snap.TitleZh = ReadStr(root, "titleZh", snap.DateStr);
            ParseDateString(snap.DateStr, out snap.Year, out snap.Month, out snap.Day);

            JArray cr = root["countyRealm"] as JArray;
            JArray cv = root["countyVassal"] as JArray;
            JArray ch = root["countyHolder"] as JArray;
            JArray cc = root["countyCulture"] as JArray;
            JArray cf = root["countyFaith"] as JArray;
            JArray cd = root["countyDuchy"] as JArray;
            JArray dk = root["duchyKing"] as JArray;
            JArray ke = root["kingEmp"] as JArray;
            snap.CountyRealm = cr != null ? ReadIntArray(cr, cr.Count, -1) : new int[0];
            snap.CountyVassal = cv != null ? ReadIntArray(cv, cv.Count, -1) : new int[0];
            snap.CountyHolder = ch != null ? ReadIntArray(ch, ch.Count, -1) : null;
            snap.CountyCulture = cc != null ? ReadIntArray(cc, cc.Count, -1) : null;
            snap.CountyFaith = cf != null ? ReadIntArray(cf, cf.Count, -1) : null;
            snap.CountyDuchy = cd != null ? ReadIntArray(cd, cd.Count, -1) : null;
            snap.DuchyKing = dk != null ? ReadIntArray(dk, dk.Count, -1) : null;
            snap.KingEmp = ke != null ? ReadIntArray(ke, ke.Count, -1) : null;

            JArray rArr = root["realms"] as JArray;
            if (rArr != null)
            {
                for (int i = 0; i < rArr.Count; i++)
                {
                    JObject o = rArr[i] as JObject;
                    if (o == null) continue;
                    snap.Realms.Add(new NativeHistoryRealmDef
                    {
                        Id = ReadInt(o, "id", i),
                        TitleKey = ReadStr(o, "titleKey"),
                        NameZh = ReadStr(o, "nameZh"),
                        NameEn = ReadStr(o, "nameEn"),
                        RulerZh = ReadStr(o, "rulerZh"),
                        DynastyZh = ReadStr(o, "dynastyZh"),
                        Tier = ReadInt(o, "tier", 2),
                        Gov = ReadInt(o, "gov", 2),
                        ArchStyle = ReadInt(o, "arch", 3),
                        Color = ParseHex32(ReadStr(o, "col"), 175, 130, 75),
                        CapProv = ReadInt(o, "capProv", -1),
                        CapCounty = ReadInt(o, "capCounty", -1),
                        LiegeRealmId = ReadInt(o, "liegeRealmId", -1)
                    });
                }
            }
            return snap;
        }

        private static Texture2D LoadImageTexture(string path, bool linear, bool keepReadable)
        {
            if (!File.Exists(path)) return null;
            byte[] bytes = File.ReadAllBytes(path);
            Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, linear);
            tex.name = "CK3Native_" + Path.GetFileNameWithoutExtension(path);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            if (!tex.LoadImage(bytes, !keepReadable))
            {
                UnityEngine.Object.Destroy(tex);
                return null;
            }
            return tex;
        }

        private static void ParseTitleList(JArray arr, List<NativeTitleDef> dst, string parentKey, string secondaryKey, string capKey)
        {
            dst.Clear();
            if (arr == null) return;
            for (int i = 0; i < arr.Count; i++)
            {
                JObject o = arr[i] as JObject;
                if (o == null) continue;
                dst.Add(new NativeTitleDef
                {
                    Id = ReadInt(o, "id", i),
                    Key = ReadStr(o, "key"),
                    NameZh = ReadStr(o, "nameZh"),
                    NameEn = ReadStr(o, "nameEn"),
                    ParentId = string.IsNullOrEmpty(parentKey) ? -1 : ReadInt(o, parentKey, -1),
                    SecondaryId = string.IsNullOrEmpty(secondaryKey) ? -1 : ReadInt(o, secondaryKey, -1),
                    CapitalId = string.IsNullOrEmpty(capKey) ? -1 : ReadInt(o, capKey, -1),
                    Color = ParseHex32(ReadStr(o, "col"), 165, 145, 110),
                    CultureId = ReadInt(o, "cult", -1),
                    FaithId = ReadInt(o, "faith", -1)
                });
            }
        }

        private static string ReadGzipUtf8(string gzPath)
        {
            using (FileStream fs = File.OpenRead(gzPath))
            using (GZipStream gz = new GZipStream(fs, CompressionMode.Decompress))
            using (StreamReader sr = new StreamReader(gz, Encoding.UTF8))
            {
                return sr.ReadToEnd();
            }
        }

        private static int ReadInt(JObject o, string key, int def)
        {
            JToken t = o[key];
            return (t != null && (t.Type == JTokenType.Integer || t.Type == JTokenType.Float)) ? t.Value<int>() : def;
        }

        private static string ReadStr(JObject o, string key, string def = "")
        {
            JToken t = o[key];
            if (t == null || t.Type != JTokenType.String) return def;
            string s = t.Value<string>();
            if (s.IndexOf('$') >= 0)
            {
                if (s.IndexOf("dai_viet", StringComparison.OrdinalIgnoreCase) >= 0) return "大越";
                s = s.Replace("$", string.Empty).Replace("_", " ").Trim();
            }
            return s;
        }

        private static byte[] ReadByteArray(JArray arr, int len)
        {
            byte[] res = new byte[len];
            if (arr == null) return res;
            int m = Mathf.Min(arr.Count, len);
            for (int i = 0; i < m; i++) res[i] = (byte)Mathf.Clamp(arr[i].Value<int>(), 0, 255);
            return res;
        }

        private static float[] ReadFloatArray(JArray arr, int len)
        {
            float[] res = new float[len];
            if (arr == null) return res;
            int m = Mathf.Min(arr.Count, len);
            for (int i = 0; i < m; i++) res[i] = arr[i].Value<float>();
            return res;
        }

        private static int[] ReadIntArray(JArray arr, int len, int fill)
        {
            int[] res = new int[len];
            for (int i = 0; i < len; i++) res[i] = fill;
            if (arr == null) return res;
            int m = Mathf.Min(arr.Count, len);
            for (int i = 0; i < m; i++) res[i] = arr[i].Value<int>();
            return res;
        }

        private static void ParseDateString(string s, out int y, out int m, out int d)
        {
            y = 1066; m = 9; d = 15;
            if (string.IsNullOrEmpty(s)) return;
            string[] parts = s.Split('.');
            if (parts.Length >= 1) int.TryParse(parts[0], out y);
            if (parts.Length >= 2) int.TryParse(parts[1], out m);
            if (parts.Length >= 3) int.TryParse(parts[2], out d);
            m = Mathf.Clamp(m, 1, 12);
            d = Mathf.Clamp(d, 1, 28);
        }

        public static Color32 ParseHex32(string hex, byte dr, byte dg, byte db)
        {
            if (!string.IsNullOrEmpty(hex))
            {
                Color c;
                if (ColorUtility.TryParseHtmlString(hex, out c)) return (Color32)c;
            }
            return new Color32(dr, dg, db, 255);
        }
    }
}
