#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace CK3TabletopBuilder.Editor
{
    internal sealed class Tier1AssetEntry
    {
        public string Name;
        public string Category;
        public string AssetPath;
        public int Width;
        public int Height;
        public string SourceKind;
    }

    internal sealed class Tier1AssetsBuildResult
    {
        public readonly List<string> ExplicitBundleAssets = new List<string>();
        public readonly List<Tier1AssetEntry> AtmosphereTextures = new List<Tier1AssetEntry>();
        public readonly List<Tier1AssetEntry> UiIcons = new List<Tier1AssetEntry>();
    }

    internal static class CK3Tier1AssetsBuilder
    {
        // Strictly READ-ONLY CK3 game asset root
        private const string Ck3GameGfxRoot = @"D:\SteamLibrary\steamapps\common\Crusader Kings III\game\gfx";
        private const string AssetRoot = "Assets/CK3Tabletop";
        private const string AtmoDir = AssetRoot + "/Textures/Atmosphere";
        private const string UiDir = AssetRoot + "/Textures/UI";

        private static readonly string[] CrownTierNames =
        {
            "CK3Icon_Crown_Barony",
            "CK3Icon_Crown_County",
            "CK3Icon_Crown_Duchy",
            "CK3Icon_Crown_Kingdom",
            "CK3Icon_Crown_Empire",
            "CK3Icon_Crown_Hegemony"
        };

        private sealed class IconSpec
        {
            public readonly string AssetName;
            public readonly string Category;
            public readonly string RelPath;

            public IconSpec(string assetName, string category, string relPath)
            {
                AssetName = assetName;
                Category = category;
                RelPath = relPath;
            }
        }

        private static readonly IconSpec[] SingleIconSpecs =
        {
            // Government Types (11)
            new IconSpec("CK3Icon_Gov_Tribal",         "government", @"interface\icons\government_types\tribal_government.dds"),
            new IconSpec("CK3Icon_Gov_Nomad",          "government", @"interface\icons\government_types\nomad_government.dds"),
            new IconSpec("CK3Icon_Gov_Feudal",         "government", @"interface\icons\government_types\feudal_government.dds"),
            new IconSpec("CK3Icon_Gov_Clan",           "government", @"interface\icons\government_types\clan_government.dds"),
            new IconSpec("CK3Icon_Gov_Republic",       "government", @"interface\icons\government_types\republic_government.dds"),
            new IconSpec("CK3Icon_Gov_Administrative", "government", @"interface\icons\government_types\administrative_government.dds"),
            new IconSpec("CK3Icon_Gov_Celestial",      "government", @"interface\icons\government_types\celestial_government.dds"),
            new IconSpec("CK3Icon_Gov_Meritocratic",   "government", @"interface\icons\government_types\meritocratic_government.dds"),
            new IconSpec("CK3Icon_Gov_JapanFeudal",    "government", @"interface\icons\government_types\japan_feudal_government.dds"),
            new IconSpec("CK3Icon_Gov_JapanAdmin",     "government", @"interface\icons\government_types\japan_administrative_government.dds"),
            new IconSpec("CK3Icon_Gov_Theocracy",      "government", @"interface\icons\government_types\theocracy_government.dds"),

            // Realm Frames 62px (7) - Note: CK3 feudal uses _default_62_frame.dds
            new IconSpec("CK3Icon_Frame_Tribal",         "frame", @"interface\icons\realm_frames\tribal_government_62_frame.dds"),
            new IconSpec("CK3Icon_Frame_Nomad",          "frame", @"interface\icons\realm_frames\nomad_government_62_frame.dds"),
            new IconSpec("CK3Icon_Frame_Feudal",         "frame", @"interface\icons\realm_frames\_default_62_frame.dds"),
            new IconSpec("CK3Icon_Frame_Clan",           "frame", @"interface\icons\realm_frames\clan_government_62_frame.dds"),
            new IconSpec("CK3Icon_Frame_Republic",       "frame", @"interface\icons\realm_frames\republic_government_62_frame.dds"),
            new IconSpec("CK3Icon_Frame_Administrative", "frame", @"interface\icons\realm_frames\administrative_government_62_frame.dds"),
            new IconSpec("CK3Icon_Frame_Celestial",      "frame", @"interface\icons\realm_frames\celestial_government_62_frame.dds"),

            // Map Mode Icons (9) - Flat alpha silhouettes are auto-whitened for crisp Unity tinting
            new IconSpec("CK3Icon_Map_Realms",           "map_mode", @"interface\icons\flat_icons\map_modes\realms.dds"),
            new IconSpec("CK3Icon_Map_DeJureDuchies",    "map_mode", @"interface\icons\flat_icons\map_modes\dejure_duchies.dds"),
            new IconSpec("CK3Icon_Map_DeJureKingdoms",   "map_mode", @"interface\icons\flat_icons\map_modes\dejure_kingdoms.dds"),
            new IconSpec("CK3Icon_Map_DeJureEmpires",    "map_mode", @"interface\icons\flat_icons\map_modes\dejure_empires.dds"),
            new IconSpec("CK3Icon_Map_DeJureHegemonies", "map_mode", @"interface\icons\flat_icons\map_modes\dejure_hegemonies.dds"),
            new IconSpec("CK3Icon_Map_Government",       "map_mode", @"interface\icons\flat_icons\map_modes\government.dds"),
            new IconSpec("CK3Icon_Map_Cultures",         "map_mode", @"interface\icons\flat_icons\map_modes\cultures.dds"),
            new IconSpec("CK3Icon_Map_Religions",        "map_mode", @"interface\icons\flat_icons\map_modes\religions.dds"),
            new IconSpec("CK3Icon_Map_Houses",           "map_mode", @"interface\icons\flat_icons\map_modes\houses.dds"),

            // Province Admin & Title Action Icons (8)
            new IconSpec("CK3Icon_Admin_Standard",     "admin",  @"interface\icons\celestial_administration_types\icon_game_concept_celestial_standard_administration.dds"),
            new IconSpec("CK3Icon_Admin_Military",     "admin",  @"interface\icons\celestial_administration_types\icon_game_concept_celestial_military_administration.dds"),
            new IconSpec("CK3Icon_Admin_Civilian",     "admin",  @"interface\icons\theme_administration_types\icon_game_concept_civilian_administration.dds"),
            new IconSpec("CK3Icon_Admin_Metropolitan", "admin",  @"interface\icons\celestial_administration_types\icon_game_concept_celestial_metropolitan_administration.dds"),
            new IconSpec("CK3Icon_Admin_Protectorate", "admin",  @"interface\icons\celestial_administration_types\icon_game_concept_celestial_protectorate_administration.dds"),
            new IconSpec("CK3Icon_Action_CreateTitle", "action", @"interface\icons\title_actions\create_title.dds"),
            new IconSpec("CK3Icon_Action_GrantTitle",  "action", @"interface\icons\title_actions\grant_title_to_vassal.dds"),
            new IconSpec("CK3Icon_Action_Laws",        "action", @"interface\icons\title_actions\add_laws.dds")
        };

        internal static Tier1AssetsBuildResult BuildAll()
        {
            if (!Directory.Exists(Ck3GameGfxRoot))
                throw new DirectoryNotFoundException("CK3 game gfx root missing: " + Ck3GameGfxRoot);

            EnsureFolder(AtmoDir);
            EnsureFolder(UiDir);

            Tier1AssetsBuildResult result = new Tier1AssetsBuildResult();

            // 1. Plan A Atmosphere Textures (seamless 512x512 DXT5, Repeat + Bilinear + Mipmaps, auto-DX10 guarded)
            ImportAtmosphereTexture(
                Path.Combine(Ck3GameGfxRoot, @"interface\component_masks\mask_clouds.dds"),
                "CK3Tex_CloudShadow",
                result);
            ImportAtmosphereTexture(
                Path.Combine(Ck3GameGfxRoot, @"map\textures\noise.dds"),
                "CK3Tex_SnowMask",
                result);

            // 2. Slice 6 Crown Tiers from crown_strip_115_gameconcept.dds (624x104 = 6 centered 104x104 square frames)
            SliceCrownStrip(
                Path.Combine(Ck3GameGfxRoot, @"interface\coat_of_arms\crown_strip_115_gameconcept.dds"),
                result);

            // 3. Import all 35 single UI icons (auto-detecting uncompressed BGRA32, DX10 flip, and black alpha-only masks)
            foreach (IconSpec spec in SingleIconSpecs)
            {
                string srcPath = Path.Combine(Ck3GameGfxRoot, spec.RelPath);
                ImportUiIcon(srcPath, spec.AssetName, spec.Category, result);
            }

            Debug.Log("[CK3Tier1] Imported " + result.AtmosphereTextures.Count + " atmosphere maps and " +
                      result.UiIcons.Count + " UI icons (total=" + result.ExplicitBundleAssets.Count + ")");
            return result;
        }

        private static void ImportAtmosphereTexture(string sourceDdsPath, string assetName, Tier1AssetsBuildResult result)
        {
            if (!File.Exists(sourceDdsPath))
                throw new FileNotFoundException("Atmosphere source DDS missing: " + sourceDdsPath);

            string fourCC = ReadDdsFourCC(sourceDdsPath);
            string destAssetPath;
            Texture2D tex;
            string kind;

            if (fourCC == "DX10")
            {
                // Auto-guard: DX10/BC7 DDS in Unity does not vertically flip, so route through vertical-flipped PNG
                string tempDds = AtmoDir + "/" + assetName + "_src_dx10.dds";
                Texture2D raw = CK3TabletopBundleBuilder.ImportTexture2DDds(sourceDdsPath, tempDds, isSrgb: false, wrapMode: TextureWrapMode.Repeat);
                destAssetPath = AtmoDir + "/" + assetName + ".png";
                tex = CK3NaturalPropsBuilder.CreateVerticallyFlippedPng(raw, destAssetPath, isSrgb: false);
                AssetDatabase.DeleteAsset(tempDds);
                ConfigurePngImporter(destAssetPath, isSrgb: false, mipmapEnabled: true, wrapMode: TextureWrapMode.Repeat, filterMode: FilterMode.Bilinear, uncompressed: false);
                tex = AssetDatabase.LoadAssetAtPath<Texture2D>(destAssetPath);
                kind = "DX10->vflip-PNG(mip)";
            }
            else
            {
                string tempDds = AtmoDir + "/" + assetName + "_src_dds.dds";
                Texture2D raw = CK3TabletopBundleBuilder.ImportTexture2DDds(sourceDdsPath, tempDds, isSrgb: false, wrapMode: TextureWrapMode.Repeat);
                if (raw.mipmapCount > 1)
                {
                    destAssetPath = AtmoDir + "/" + assetName + ".dds";
                    tex = CK3TabletopBundleBuilder.ImportTexture2DDds(sourceDdsPath, destAssetPath, isSrgb: false, wrapMode: TextureWrapMode.Repeat);
                    ConfigureDdsAtmosphereImporter(destAssetPath);
                    AssetDatabase.DeleteAsset(tempDds);
                    tex = AssetDatabase.LoadAssetAtPath<Texture2D>(destAssetPath);
                    kind = string.IsNullOrEmpty(fourCC) ? "DDS-Raw" : ("DDS-" + fourCC);
                }
                else
                {
                    // Source DDS has no embedded mipmaps (e.g. mask_clouds.dds / noise.dds): bake lossless PNG so Unity generates full mipmap chain!
                    destAssetPath = AtmoDir + "/" + assetName + ".png";
                    tex = BakeBlitPngWithMipmaps(raw, destAssetPath, isSrgb: false, wrapMode: TextureWrapMode.Repeat);
                    AssetDatabase.DeleteAsset(tempDds);
                    kind = (string.IsNullOrEmpty(fourCC) ? "DDS-Raw" : ("DDS-" + fourCC)) + "->PNG(full-mips)";
                }
            }

            if (tex == null || tex.width <= 0 || tex.height <= 0)
                throw new InvalidOperationException("Failed to import atmosphere texture: " + assetName);

            result.AtmosphereTextures.Add(new Tier1AssetEntry
            {
                Name = assetName,
                Category = "atmosphere",
                AssetPath = destAssetPath,
                Width = tex.width,
                Height = tex.height,
                SourceKind = kind
            });
            result.ExplicitBundleAssets.Add(destAssetPath);
            Debug.Log("[CK3Tier1] Atmosphere OK: " + assetName + " (" + tex.width + "x" + tex.height + ", mips=" + tex.mipmapCount + ", wrap=" + tex.wrapMode + ", src=" + kind + ")");
        }

        private static void SliceCrownStrip(string stripDdsPath, Tier1AssetsBuildResult result)
        {
            if (!File.Exists(stripDdsPath))
                throw new FileNotFoundException("Crown strip DDS missing: " + stripDdsPath);

            int stripW, stripH;
            Color32[] stripTopDown = DecodeUncompressedBgraDdsTopDown(stripDdsPath, out stripW, out stripH);
            if (stripW != 624 || stripH != 104)
                throw new InvalidDataException("Unexpected crown_strip_115_gameconcept.dds dimensions: " + stripW + "x" + stripH + " (expected 624x104 for 6 square frames)");

            int frameSize = stripH; // 104x104 per tier
            for (int i = 0; i < CrownTierNames.Length; i++)
            {
                string assetName = CrownTierNames[i];
                Color32[] frameBottomUp = new Color32[frameSize * frameSize];
                int nonTransparent = 0;
                int xOffset = i * frameSize;

                for (int yTop = 0; yTop < frameSize; yTop++)
                {
                    int yBottom = frameSize - 1 - yTop;
                    for (int x = 0; x < frameSize; x++)
                    {
                        Color32 c = stripTopDown[yTop * stripW + (xOffset + x)];
                        frameBottomUp[yBottom * frameSize + x] = c;
                        if (c.a > 16) nonTransparent++;
                    }
                }

                if (nonTransparent < 500)
                    throw new InvalidDataException("Crown slice " + assetName + " has unexpectedly low opaque pixels: " + nonTransparent);

                string destAssetPath = UiDir + "/" + assetName + ".png";
                Texture2D tex = WritePngAndImport(frameBottomUp, frameSize, frameSize, destAssetPath, isSrgb: true, mipmapEnabled: false, wrapMode: TextureWrapMode.Clamp, uncompressed: true);
                result.UiIcons.Add(new Tier1AssetEntry
                {
                    Name = assetName,
                    Category = "crown",
                    AssetPath = destAssetPath,
                    Width = tex.width,
                    Height = tex.height,
                    SourceKind = "CrownStrip-Slice" + i
                });
                result.ExplicitBundleAssets.Add(destAssetPath);
                Debug.Log("[CK3Tier1] Crown slice OK: " + assetName + " (" + tex.width + "x" + tex.height + ", opaquePx=" + nonTransparent + ")");
            }
        }

        private static void ImportUiIcon(string sourceDdsPath, string assetName, string category, Tier1AssetsBuildResult result)
        {
            if (!File.Exists(sourceDdsPath))
                throw new FileNotFoundException("UI icon source DDS missing: " + sourceDdsPath);

            string fourCC = ReadDdsFourCC(sourceDdsPath);
            string destAssetPath = UiDir + "/" + assetName + ".png";
            Texture2D tex;
            string kind;

            if (string.IsNullOrEmpty(fourCC))
            {
                // Uncompressed BGRA32 DDS (all CK3 interface icons) -> decode losslessly to right-side-up RGBA PNG
                int w, h;
                Color32[] topDown = DecodeUncompressedBgraDdsTopDown(sourceDdsPath, out w, out h);
                int maxRgb = 0;
                int opaquePx = 0;
                for (int idx = 0; idx < topDown.Length; idx++)
                {
                    Color32 c = topDown[idx];
                    if (c.a > 32)
                    {
                        opaquePx++;
                        int m = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                        if (m > maxRgb) maxRgb = m;
                    }
                }

                // CK3 flat_icons/map_modes & title_actions store RGB=(0,0,0) with alpha silhouette;
                // whiten RGB to (255,255,255) so Unity GUI.color / Image.color tints cleanly on dark UI panels!
                bool whitened = maxRgb <= 12 && opaquePx > 0;
                Color32[] bottomUp = new Color32[w * h];
                for (int yTop = 0; yTop < h; yTop++)
                {
                    int yBottom = h - 1 - yTop;
                    int srcRow = yTop * w;
                    int dstRow = yBottom * w;
                    for (int x = 0; x < w; x++)
                    {
                        Color32 c = topDown[srcRow + x];
                        if (whitened)
                            c = new Color32(255, 255, 255, c.a);
                        bottomUp[dstRow + x] = c;
                    }
                }

                tex = WritePngAndImport(bottomUp, w, h, destAssetPath, isSrgb: true, mipmapEnabled: false, wrapMode: TextureWrapMode.Clamp, uncompressed: true);
                kind = whitened ? "BGRA32-AlphaMask->WhitePNG" : "BGRA32->PNG";
            }
            else if (fourCC == "DX10")
            {
                string tempDds = UiDir + "/" + assetName + "_src_dx10.dds";
                Texture2D raw = CK3TabletopBundleBuilder.ImportTexture2DDds(sourceDdsPath, tempDds, isSrgb: true, wrapMode: TextureWrapMode.Clamp);
                tex = CK3NaturalPropsBuilder.CreateVerticallyFlippedPng(raw, destAssetPath, isSrgb: true);
                AssetDatabase.DeleteAsset(tempDds);
                ConfigurePngImporter(destAssetPath, isSrgb: true, mipmapEnabled: false, wrapMode: TextureWrapMode.Clamp, filterMode: FilterMode.Bilinear, uncompressed: true);
                tex = AssetDatabase.LoadAssetAtPath<Texture2D>(destAssetPath);
                kind = "DX10->vflip-PNG";
            }
            else
            {
                destAssetPath = UiDir + "/" + assetName + ".dds";
                tex = CK3TabletopBundleBuilder.ImportTexture2DDds(sourceDdsPath, destAssetPath, isSrgb: true, wrapMode: TextureWrapMode.Clamp);
                kind = "DDS-" + fourCC;
            }

            if (tex == null || tex.width <= 0 || tex.height <= 0)
                throw new InvalidOperationException("Failed to import UI icon: " + assetName);

            result.UiIcons.Add(new Tier1AssetEntry
            {
                Name = assetName,
                Category = category,
                AssetPath = destAssetPath,
                Width = tex.width,
                Height = tex.height,
                SourceKind = kind
            });
            result.ExplicitBundleAssets.Add(destAssetPath);
        }

        internal static void VerifyInBundle(AssetBundle bundle, Tier1AssetsBuildResult expected)
        {
            foreach (Tier1AssetEntry entry in expected.AtmosphereTextures)
            {
                Texture2D byPath = bundle.LoadAsset<Texture2D>(entry.AssetPath.ToLowerInvariant());
                Texture2D byName = bundle.LoadAsset<Texture2D>(entry.Name);
                if (byPath == null || byName == null || byPath.width <= 0 || byPath.height <= 0)
                    throw new InvalidOperationException("Atmosphere texture missing from bundle: " + entry.Name + " (" + entry.AssetPath + ")");
                if (byPath.wrapMode != TextureWrapMode.Repeat)
                    throw new InvalidOperationException("Atmosphere texture wrapMode is not Repeat: " + entry.Name + " -> " + byPath.wrapMode);
                if (byPath.mipmapCount <= 1)
                    throw new InvalidOperationException("Atmosphere texture missing mipmaps: " + entry.Name);
                Debug.Log("[CK3Verify] Tier1 Atmosphere OK: " + entry.Name + " " + byPath.width + "x" + byPath.height + " mips=" + byPath.mipmapCount + " wrap=" + byPath.wrapMode);
            }

            foreach (Tier1AssetEntry entry in expected.UiIcons)
            {
                Texture2D byPath = bundle.LoadAsset<Texture2D>(entry.AssetPath.ToLowerInvariant());
                Texture2D byName = bundle.LoadAsset<Texture2D>(entry.Name);
                if (byPath == null || byName == null || byPath.width <= 0 || byPath.height <= 0)
                    throw new InvalidOperationException("UI icon missing from bundle: " + entry.Name + " (" + entry.AssetPath + ")");
                if (byPath.wrapMode != TextureWrapMode.Clamp)
                    throw new InvalidOperationException("UI icon wrapMode is not Clamp: " + entry.Name + " -> " + byPath.wrapMode);
                if (byPath.mipmapCount != 1)
                    throw new InvalidOperationException("UI icon should have mipmapCount==1 (no mipmaps): " + entry.Name + " -> " + byPath.mipmapCount);
            }
            Debug.Log("[CK3Verify] Tier1 UI Icons OK: all " + expected.UiIcons.Count + " icons verified (by path & short name, Clamp, no mipmaps)");
        }

        private static string ReadDdsFourCC(string path)
        {
            byte[] hdr = new byte[128];
            using (FileStream fs = File.OpenRead(path))
            {
                int n = fs.Read(hdr, 0, 128);
                if (n < 128) throw new InvalidDataException("DDS file shorter than 128 bytes: " + path);
            }
            if (hdr[0] != 'D' || hdr[1] != 'D' || hdr[2] != 'S' || hdr[3] != ' ')
                throw new InvalidDataException("Invalid DDS magic header: " + path);
            return Encoding.ASCII.GetString(hdr, 84, 4).Trim('\0');
        }

        private static Color32[] DecodeUncompressedBgraDdsTopDown(string path, out int width, out int height)
        {
            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.Length < 128 || bytes[0] != 'D' || bytes[1] != 'D' || bytes[2] != 'S' || bytes[3] != ' ')
                throw new InvalidDataException("Invalid DDS file: " + path);

            height = BitConverter.ToInt32(bytes, 12);
            width = BitConverter.ToInt32(bytes, 16);
            uint bpp = BitConverter.ToUInt32(bytes, 88);
            uint rMask = BitConverter.ToUInt32(bytes, 92);
            uint gMask = BitConverter.ToUInt32(bytes, 96);
            uint bMask = BitConverter.ToUInt32(bytes, 100);
            uint aMask = BitConverter.ToUInt32(bytes, 104);

            if (bpp != 32)
                throw new InvalidDataException("Expected 32-bit uncompressed DDS, got bpp=" + bpp + " in " + path);

            int pixelCount = width * height;
            if (bytes.Length < 128 + pixelCount * 4)
                throw new InvalidDataException("Truncated DDS pixel data: " + path);

            bool isBgra = rMask == 0x00FF0000u && gMask == 0x0000FF00u && bMask == 0x000000FFu;
            bool isRgba = rMask == 0x000000FFu && gMask == 0x0000FF00u && bMask == 0x00FF0000u;
            if (!isBgra && !isRgba)
                throw new InvalidDataException("Unsupported 32-bit DDS channel masks in " + path + ": R=" + rMask.ToString("X8"));

            Color32[] pixels = new Color32[pixelCount];
            int offset = 128;
            for (int i = 0; i < pixelCount; i++)
            {
                byte c0 = bytes[offset];
                byte c1 = bytes[offset + 1];
                byte c2 = bytes[offset + 2];
                byte c3 = aMask != 0 ? bytes[offset + 3] : (byte)255;
                offset += 4;
                pixels[i] = isBgra ? new Color32(c2, c1, c0, c3) : new Color32(c0, c1, c2, c3);
            }
            return pixels;
        }

        private static Texture2D WritePngAndImport(
            Color32[] bottomUpPixels,
            int width,
            int height,
            string destAssetPath,
            bool isSrgb,
            bool mipmapEnabled,
            TextureWrapMode wrapMode,
            bool uncompressed)
        {
            Texture2D tmp = new Texture2D(width, height, TextureFormat.RGBA32, false, !isSrgb);
            try
            {
                tmp.SetPixels32(bottomUpPixels);
                tmp.Apply(false, false);
                byte[] pngBytes = tmp.EncodeToPNG();
                string fullPath = Path.GetFullPath(destAssetPath);
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
                File.WriteAllBytes(fullPath, pngBytes);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tmp);
            }

            AssetDatabase.ImportAsset(destAssetPath, ImportAssetOptions.ForceSynchronousImport);
            ConfigurePngImporter(destAssetPath, isSrgb, mipmapEnabled, wrapMode, FilterMode.Bilinear, uncompressed);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(destAssetPath);
        }

        private static Texture2D BakeBlitPngWithMipmaps(Texture2D src, string destAssetPath, bool isSrgb, TextureWrapMode wrapMode)
        {
            int w = src.width;
            int h = src.height;
            RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, isSrgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
            RenderTexture prev = RenderTexture.active;
            Texture2D readable = new Texture2D(w, h, TextureFormat.RGBA32, false, !isSrgb);
            try
            {
                Graphics.Blit(src, rt);
                RenderTexture.active = rt;
                readable.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                readable.Apply(false, false);
                byte[] pngBytes = readable.EncodeToPNG();
                string fullPath = Path.GetFullPath(destAssetPath);
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
                File.WriteAllBytes(fullPath, pngBytes);
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.DestroyImmediate(readable);
            }

            AssetDatabase.ImportAsset(destAssetPath, ImportAssetOptions.ForceSynchronousImport);
            ConfigurePngImporter(destAssetPath, isSrgb: isSrgb, mipmapEnabled: true, wrapMode: wrapMode, filterMode: FilterMode.Bilinear, uncompressed: false);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(destAssetPath);
        }

        private static void ConfigurePngImporter(
            string assetPath,
            bool isSrgb,
            bool mipmapEnabled,
            TextureWrapMode wrapMode,
            FilterMode filterMode,
            bool uncompressed)
        {
            TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer == null) return;
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = isSrgb;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = isSrgb;
            importer.mipmapEnabled = mipmapEnabled;
            importer.wrapMode = wrapMode;
            importer.filterMode = filterMode;
            importer.anisoLevel = mipmapEnabled ? 4 : 0;
            importer.isReadable = false;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.textureCompression = uncompressed
                ? TextureImporterCompression.Uncompressed
                : TextureImporterCompression.CompressedHQ;
            importer.SaveAndReimport();
        }

        private static void ConfigureDdsAtmosphereImporter(string assetPath)
        {
            AssetImporter importer = AssetImporter.GetAtPath(assetPath);
            if (importer == null) return;
            SerializedObject so = new SerializedObject(importer);
            SerializedProperty srgbProp = so.FindProperty("m_sRGBTexture") ?? so.FindProperty("sRGBTexture");
            if (srgbProp != null) srgbProp.boolValue = false;
            SerializedProperty ts = so.FindProperty("m_TextureSettings") ?? so.FindProperty("textureSettings");
            if (ts != null)
            {
                SerializedProperty fm = ts.FindPropertyRelative("m_FilterMode") ?? ts.FindPropertyRelative("filterMode");
                if (fm != null) fm.intValue = (int)FilterMode.Bilinear;
                SerializedProperty wu = ts.FindPropertyRelative("m_WrapU") ?? ts.FindPropertyRelative("wrapU");
                SerializedProperty wv = ts.FindPropertyRelative("m_WrapV") ?? ts.FindPropertyRelative("wrapV");
                if (wu != null) wu.intValue = (int)TextureWrapMode.Repeat;
                if (wv != null) wv.intValue = (int)TextureWrapMode.Repeat;
            }
            if (so.ApplyModifiedPropertiesWithoutUndo())
                importer.SaveAndReimport();
        }

        private static void EnsureFolder(string assetPath)
        {
            string[] parts = assetPath.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(cur, parts[i]);
                cur = next;
            }
        }
    }
}
#endif
