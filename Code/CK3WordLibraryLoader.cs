using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace CK3TabletopMod
{
    /// <summary>
    /// Lazy-loaded, zero-allocation cached loader for 108+ cultural, historical &amp; species word libraries
    /// stored in &lt;ModFolder&gt;\WordLibraries\*.txt. Covers all 8 human civilization styles (0..7) plus
    /// elf/dwarf/orc species pools, as well as sectioned (#STYLE:0..7) Religion, Language, Ethnicity &amp; Book libraries.
    /// Safely returns null when any file is absent so callers gracefully fall back to built-in Wanguo pools.
    /// </summary>
    public static class CK3WordLibraryLoader
    {
        private static readonly Dictionary<string, string[]> FileCache = new Dictionary<string, string[]>(128, StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string[]> CombinedCache = new Dictionary<string, string[]>(64, StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Dictionary<int, string[]>> SectionedCache = new Dictionary<string, Dictionary<int, string[]>>(16, StringComparer.OrdinalIgnoreCase);

        private static string _baseDir;

        private static string GetBaseDir()
        {
            if (_baseDir == null)
            {
                string root = Main.ModFolderPath;
                _baseDir = !string.IsNullOrEmpty(root) ? Path.Combine(root, "WordLibraries") : string.Empty;
            }
            return _baseDir;
        }

        public static string[] LoadFile(string baseName)
        {
            if (string.IsNullOrEmpty(baseName)) return null;
            string[] cached;
            if (FileCache.TryGetValue(baseName, out cached)) return cached;

            string dir = GetBaseDir();
            if (string.IsNullOrEmpty(dir))
            {
                FileCache[baseName] = null;
                return null;
            }

            string path = Path.Combine(dir, baseName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ? baseName : (baseName + ".txt"));
            if (!File.Exists(path))
            {
                FileCache[baseName] = null;
                return null;
            }

            try
            {
                string[] raw = File.ReadAllLines(path, Encoding.UTF8);
                List<string> clean = new List<string>(raw.Length);
                for (int i = 0; i < raw.Length; i++)
                {
                    string s = raw[i];
                    if (string.IsNullOrEmpty(s)) continue;
                    s = s.Trim().Trim('\uFEFF');
                    if (s.Length == 0 || s.StartsWith("#", StringComparison.Ordinal)) continue;
                    clean.Add(s);
                }
                string[] arr = clean.Count > 0 ? clean.ToArray() : null;
                FileCache[baseName] = arr;
                return arr;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3TabletopMod] WordLibrary load failed (" + baseName + "): " + ex.Message);
                FileCache[baseName] = null;
                return null;
            }
        }

        public static string[] LoadStyleSection(string baseName, int style)
        {
            if (string.IsNullOrEmpty(baseName)) return null;
            Dictionary<int, string[]> map;
            if (!SectionedCache.TryGetValue(baseName, out map))
            {
                map = ParseSectionedFile(baseName);
                SectionedCache[baseName] = map;
            }
            if (map == null || map.Count == 0) return null;

            int s = Mathf.Clamp(style, 0, CK3DynastySystem.StyleCount - 1);
            string[] arr;
            if (map.TryGetValue(s, out arr) && arr != null && arr.Length > 0) return arr;
            if (map.TryGetValue(0, out arr) && arr != null && arr.Length > 0) return arr;
            return null;
        }

        private static Dictionary<int, string[]> ParseSectionedFile(string baseName)
        {
            string dir = GetBaseDir();
            if (string.IsNullOrEmpty(dir)) return null;

            string path = Path.Combine(dir, baseName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ? baseName : (baseName + ".txt"));
            if (!File.Exists(path)) return null;

            try
            {
                string[] raw = File.ReadAllLines(path, Encoding.UTF8);
                Dictionary<int, List<string>> buckets = new Dictionary<int, List<string>>(8);
                int curStyle = 0;
                for (int i = 0; i < raw.Length; i++)
                {
                    string s = raw[i];
                    if (string.IsNullOrEmpty(s)) continue;
                    s = s.Trim().Trim('\uFEFF');
                    if (s.Length == 0) continue;

                    if (s.StartsWith("#STYLE:", StringComparison.OrdinalIgnoreCase))
                    {
                        int parsed;
                        if (int.TryParse(s.Substring(7).Trim(), out parsed) && parsed >= 0 && parsed < CK3DynastySystem.StyleCount)
                            curStyle = parsed;
                        continue;
                    }
                    if (s.StartsWith("#", StringComparison.Ordinal)) continue;

                    List<string> list;
                    if (!buckets.TryGetValue(curStyle, out list))
                    {
                        list = new List<string>(32);
                        buckets[curStyle] = list;
                    }
                    list.Add(s);
                }

                Dictionary<int, string[]> result = new Dictionary<int, string[]>(buckets.Count);
                foreach (KeyValuePair<int, List<string>> kv in buckets)
                {
                    if (kv.Value.Count > 0) result[kv.Key] = kv.Value.ToArray();
                }
                return result;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3TabletopMod] Sectioned WordLibrary load failed (" + baseName + "): " + ex.Message);
                return null;
            }
        }

        public static string[] GetCombined(string cacheKey, params string[] baseNames)
        {
            string[] cached;
            if (CombinedCache.TryGetValue(cacheKey, out cached)) return cached;

            List<string> merged = new List<string>(256);
            if (baseNames != null)
            {
                for (int i = 0; i < baseNames.Length; i++)
                {
                    string[] part = LoadFile(baseNames[i]);
                    if (part != null && part.Length > 0) merged.AddRange(part);
                }
            }
            string[] arr = merged.Count > 0 ? merged.ToArray() : null;
            CombinedCache[cacheKey] = arr;
            return arr;
        }

        public static string PickSurname(int style, string speciesId, long seed, HashSet<string> used = null)
        {
            string sp = NormalizeNonHumanSpecies(speciesId);
            if (sp == "elf") return PickUniqueFrom(LoadFile("精灵姓氏"), seed, used);
            if (sp == "dwarf") return PickUniqueFrom(LoadFile("矮人姓氏"), seed, used);
            if (sp == "orc") return PickUniqueFrom(LoadFile("兽人姓氏"), seed, used);

            string[] pool = GetSurnamesForStyle(style);
            return PickUniqueFrom(pool, seed, used);
        }

        public static string PickGivenName(int style, string speciesId, bool isFemale, long seed)
        {
            string sp = NormalizeNonHumanSpecies(speciesId);
            if (sp == "elf") return PickAnyFrom(LoadFile("精灵名字"), seed);
            if (sp == "dwarf") return PickAnyFrom(LoadFile("矮人名字"), seed);
            if (sp == "orc") return PickAnyFrom(LoadFile("兽人名字"), seed);

            switch (style)
            {
                case CK3DynastySystem.StyleHuaxia:
                    return PickAnyFrom(LoadFile("中文名字"), seed);
                case CK3DynastySystem.StyleWestern:
                    return PickAnyFrom(isFemale
                        ? GetCombined("west_f", "中欧女名", "法兰西女名", "不列颠女名", "拉丁女名", "低地女名", "维京女名")
                        : GetCombined("west_m", "中欧男名", "法兰西男名", "不列颠男名", "拉丁男名", "低地男名", "维京男名"), seed);
                case CK3DynastySystem.StyleByzantine:
                    return PickAnyFrom(isFemale
                        ? GetCombined("byz_f", "拜占庭女名", "罗斯女名", "维京女名", "拉丁女名")
                        : GetCombined("byz_m", "拜占庭男名", "罗斯男名", "维京男名", "拉丁男名"), seed);
                case CK3DynastySystem.StyleMena:
                    return PickAnyFrom(isFemale
                        ? GetCombined("mena_f", "阿拉伯女名", "古波斯女名", "埃及女名", "犹太女名")
                        : GetCombined("mena_m", "阿拉伯男名", "古波斯男名", "埃及男名", "犹太男名"), seed);
                case CK3DynastySystem.StyleJapanese:
                {
                    string[] p1 = LoadFile("日本名字上");
                    string[] p2 = LoadFile("日本名字下");
                    if (p1 != null && p2 != null && p1.Length > 0 && p2.Length > 0)
                    {
                        ulong h = Hash64(seed, isFemale ? 313L : 277L);
                        return p1[(int)(h % (ulong)p1.Length)] + p2[(int)((h >> 16) % (ulong)p2.Length)];
                    }
                    return null;
                }
                case CK3DynastySystem.StyleSteppe:
                    return PickAnyFrom(LoadFile(isFemale ? "游牧女名" : "游牧男名"), seed);
                case CK3DynastySystem.StyleIndian:
                    return PickAnyFrom(LoadFile(isFemale ? "印度女名" : "印度男名"), seed);
                case CK3DynastySystem.StyleSeAsia:
                    return PickAnyFrom(LoadFile(isFemale ? "交南女名" : "交南男名"), seed);
                default:
                    return PickAnyFrom(LoadFile(isFemale ? "中欧女名" : "中欧男名"), seed);
            }
        }

        public static string PickCityName(int style, string speciesId, long seed, HashSet<string> used)
        {
            string sp = NormalizeNonHumanSpecies(speciesId);
            if (sp == "elf")
            {
                if ((Hash64(seed, 401L) & 1UL) == 0UL)
                {
                    string fant = PickUniqueFrom(LoadFile("精灵奇幻城名"), seed, used);
                    if (!string.IsNullOrEmpty(fant)) return fant;
                }
                string[] a = LoadFile("精灵城名上");
                string[] b = LoadFile("精灵城名下");
                string comp = PickCompoundUnique(a, b, seed, used);
                return !string.IsNullOrEmpty(comp) ? comp : PickUniqueFrom(LoadFile("精灵奇幻城名"), seed, used);
            }
            if (sp == "dwarf") return PickUniqueFrom(LoadFile("矮人城名"), seed, used);
            if (sp == "orc") return PickUniqueFrom(LoadFile("兽人城名"), seed, used);

            switch (style)
            {
                case CK3DynastySystem.StyleHuaxia:
                    return PickCompoundUnique(LoadFile("中文城名上"), LoadFile("中文城名下"), seed, used);
                case CK3DynastySystem.StyleWestern:
                {
                    string direct = PickUniqueFrom(GetCombined("west_city", "CK3西方城名", "法兰克地名", "拉丁城名", "维京城名", "伊比利亚城名", "意大利城名"), seed, used);
                    if (!string.IsNullOrEmpty(direct)) return direct;
                    return PickCompoundUnique(LoadFile("西方城名上"), LoadFile("西方城名下"), seed, used);
                }
                case CK3DynastySystem.StyleByzantine:
                    return PickUniqueFrom(GetCombined("byz_city", "拜占庭城名", "罗斯城名", "意大利城名", "拉丁城名"), seed, used);
                case CK3DynastySystem.StyleMena:
                    return PickUniqueFrom(GetCombined("mena_city", "阿拉伯城名", "古波斯城名", "埃及城名"), seed, used);
                case CK3DynastySystem.StyleJapanese:
                    return PickCompoundUnique(LoadFile("日式城名上"), LoadFile("日式城名下"), seed, used);
                case CK3DynastySystem.StyleSteppe:
                    return PickUniqueFrom(LoadFile("游牧城名"), seed, used);
                case CK3DynastySystem.StyleIndian:
                    return PickUniqueFrom(LoadFile("印度城名"), seed, used);
                case CK3DynastySystem.StyleSeAsia:
                    return PickUniqueFrom(LoadFile("交南城名"), seed, used);
                default:
                    return PickUniqueFrom(LoadFile("CK3西方城名"), seed, used);
            }
        }

        public static string PickRealmName(int style, string speciesId, long seed, HashSet<string> used)
        {
            string sp = NormalizeNonHumanSpecies(speciesId);
            if (sp == "elf") return PickUniqueFrom(LoadFile("精灵国名"), seed, used);
            if (sp == "dwarf") return PickUniqueFrom(LoadFile("矮人国名"), seed, used);
            if (sp == "orc") return PickUniqueFrom(LoadFile("兽人国名"), seed, used);

            switch (style)
            {
                case CK3DynastySystem.StyleHuaxia:
                    return PickUniqueFrom(GetCombined("hx_realm", "中文国名", "东方国家"), seed, used);
                case CK3DynastySystem.StyleWestern:
                    return PickUniqueFrom(GetCombined("west_realm", "西方国名", "中欧诸侯", "拉丁国名", "维京国名"), seed, used);
                case CK3DynastySystem.StyleByzantine:
                    return PickUniqueFrom(GetCombined("byz_realm", "拜占庭国名", "拉丁国名"), seed, used);
                case CK3DynastySystem.StyleMena:
                    return PickUniqueFrom(GetCombined("mena_realm", "阿拉伯国名", "波斯国名", "埃及国名"), seed, used);
                case CK3DynastySystem.StyleJapanese:
                    return PickCompoundUnique(LoadFile("日式国名上"), LoadFile("日式国名下"), seed, used);
                case CK3DynastySystem.StyleSteppe:
                    return PickUniqueFrom(LoadFile("游牧国名"), seed, used);
                case CK3DynastySystem.StyleIndian:
                    return PickUniqueFrom(LoadFile("印度国名"), seed, used);
                case CK3DynastySystem.StyleSeAsia:
                    return PickUniqueFrom(LoadFile("交南国名"), seed, used);
                default:
                    return PickUniqueFrom(LoadFile("西方国名"), seed, used);
            }
        }

        public static string PickCultureName(int style, string speciesId, long seed, HashSet<string> used)
        {
            string sp = NormalizeNonHumanSpecies(speciesId);
            if (sp == "elf") return PickUniqueFrom(LoadFile("精灵文化"), seed, used);
            if (sp == "dwarf") return PickUniqueFrom(LoadFile("矮人文化"), seed, used);
            if (sp == "orc") return PickUniqueFrom(LoadFile("兽人文化"), seed, used);

            // Western style blends curated 人类文化.txt + style-1 ethnic culture stems; all other 7 styles strictly use their authentic #STYLE section!
            if (style == CK3DynastySystem.StyleWestern && (Hash64(seed, 509L) & 1UL) == 0UL)
            {
                string hc = PickUniqueFrom(LoadFile("人类文化"), seed, used);
                if (!string.IsNullOrEmpty(hc)) return hc;
            }
            string ethStyle = PickUniqueFrom(LoadStyleSection("各文明民族名", style), seed ^ 0x43554C54L, used);
            if (!string.IsNullOrEmpty(ethStyle)) return ethStyle;
            return PickUniqueFrom(LoadFile("人类文化"), seed, used);
        }

        public static string PickReligionName(int style, long seed, HashSet<string> used = null)
        {
            string[] pool = LoadStyleSection("各文明宗教名", style);
            string pick = PickUniqueFrom(pool, seed, used);
            if (!string.IsNullOrEmpty(pick)) return pick;
            return PickAnyFrom(pool, seed);
        }

        public static string PickLanguageName(int style, long seed, HashSet<string> used = null)
        {
            string[] pool = LoadStyleSection("各文明语言名", style);
            string pick = PickUniqueFrom(pool, seed, used);
            if (!string.IsNullOrEmpty(pick)) return pick;
            return PickAnyFrom(pool, seed);
        }

        public static string PickEthnicityName(int style, long seed, HashSet<string> used = null)
        {
            string[] pool = LoadStyleSection("各文明民族名", style);
            string pick = PickUniqueFrom(pool, seed, used);
            if (!string.IsNullOrEmpty(pick)) return pick;
            return PickAnyFrom(pool, seed);
        }

        public static string PickBookTitle(int style, long seed)
        {
            string[] pool = LoadStyleSection("各文明典籍名", style);
            return PickAnyFrom(pool, seed);
        }

        private static string[] GetSurnamesForStyle(int style)
        {
            switch (style)
            {
                case CK3DynastySystem.StyleHuaxia:
                    return LoadFile("中文百家姓");
                case CK3DynastySystem.StyleWestern:
                    return GetCombined("west_sn", "中欧姓氏", "法兰西姓氏", "不列颠姓氏", "拉丁姓氏", "维京姓氏", "伊比利亚姓氏");
                case CK3DynastySystem.StyleByzantine:
                    return GetCombined("byz_sn", "拜占庭姓氏", "罗斯姓氏", "拉丁姓氏");
                case CK3DynastySystem.StyleMena:
                    return GetCombined("mena_sn", "阿拉伯姓氏", "古波斯姓氏", "埃及姓氏", "古埃及姓氏", "犹太姓氏");
                case CK3DynastySystem.StyleJapanese:
                    return LoadFile("日本姓氏");
                case CK3DynastySystem.StyleSteppe:
                    return LoadFile("游牧姓氏");
                case CK3DynastySystem.StyleIndian:
                    return LoadFile("印度姓氏");
                case CK3DynastySystem.StyleSeAsia:
                    return LoadFile("交南姓氏");
                default:
                    return LoadFile("中欧姓氏");
            }
        }

        private static string NormalizeNonHumanSpecies(string speciesId)
        {
            if (string.IsNullOrEmpty(speciesId) || string.Equals(speciesId, "human", StringComparison.OrdinalIgnoreCase))
                return string.Empty;
            string low = speciesId.ToLowerInvariant();
            if (low.IndexOf("elf", StringComparison.Ordinal) >= 0) return "elf";
            if (low.IndexOf("dwarf", StringComparison.Ordinal) >= 0) return "dwarf";
            if (low.IndexOf("orc", StringComparison.Ordinal) >= 0) return "orc";
            return string.Empty;
        }

        private static string PickAnyFrom(string[] pool, long seed)
        {
            if (pool == null || pool.Length == 0) return null;
            int idx = (int)(Hash64(seed, 67L) % (ulong)pool.Length);
            return pool[idx];
        }

        private static string PickUniqueFrom(string[] pool, long seed, HashSet<string> used)
        {
            if (pool == null || pool.Length == 0) return null;
            int start = (int)(Hash64(seed, 83L) % (ulong)pool.Length);
            int maxTry = Math.Min(pool.Length, 48);
            for (int i = 0; i < maxTry; i++)
            {
                string cand = pool[(start + i * 7) % pool.Length];
                if (string.IsNullOrEmpty(cand)) continue;
                if (used == null || !used.Contains(cand)) return cand;
            }
            return null;
        }

        private static string PickCompoundUnique(string[] p1, string[] p2, long seed, HashSet<string> used)
        {
            if (p1 == null || p2 == null || p1.Length == 0 || p2.Length == 0) return null;
            for (int i = 0; i < 20; i++)
            {
                ulong h = Hash64(seed + i * 131L, 107L);
                string a = p1[(int)(h % (ulong)p1.Length)];
                string b = p2[(int)((h >> 16) % (ulong)p2.Length)];
                if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b) || a == b) continue;
                string cand = a + b;
                if (used == null || !used.Contains(cand)) return cand;
            }
            return null;
        }

        private static ulong Hash64(long a, long b)
        {
            unchecked
            {
                ulong v = (ulong)(a * 2654435761L) ^ ((ulong)b * 2246822519UL) ^ 0x9E3779B97F4A7C15UL;
                v ^= v >> 33;
                v *= 0xff51afd7ed558ccdUL;
                v ^= v >> 33;
                return v;
            }
        }
    }
}
