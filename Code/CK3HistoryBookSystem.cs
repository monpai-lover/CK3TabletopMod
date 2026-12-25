using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace CK3TabletopMod
{
    public sealed class HistoryYearSample
    {
        public int Year;
        public long RealmId;
        public int Cities;
        public int Pop;
        public int Warriors;
        public int Mandate;
        public int Gold;
    }

    public sealed class RulerReignRecord
    {
        public long RealmId;
        public long ActorId;
        public string RulerName;
        public string ClanName;
        public int StartYear;
        public int EndYear; // 0 = currently reigning
        public int Kills;
    }

    /// <summary>
    /// Stage 1 History Book Statistics &amp; Multi-Realm Trend Chart Engine:
    /// - Samples up to 300 years of per-realm stats (Cities, Pop, Warriors, Mandate, Gold) -> map_stats["ck3_hist_series"]
    /// - Tracks monarch reign history per realm -> map_stats["ck3_ruler_hist"]
    /// - Renders cached, crisp anti-aliased multi-line charts in 「金碧輿圖」 palette (zero per-frame allocations!)
    /// </summary>
    public static class CK3HistoryBookSystem
    {
        private const string KeyHistSeries = "ck3_hist_series";
        private const string KeyRulerHist = "ck3_ruler_hist";
        private const int MaxYears = 300;
        private const int MaxRealmsPerYear = 16;
        private const int MaxReignsPerRealm = 24;

        public const int MetricCities = 0;
        public const int MetricPop = 1;
        public const int MetricWarriors = 2;
        public const int MetricMandate = 3;
        public const int MetricGold = 4;

        private static readonly List<int> SampledYears = new List<int>(64);
        private static readonly Dictionary<int, List<HistoryYearSample>> SeriesByYear = new Dictionary<int, List<HistoryYearSample>>(64);
        private static readonly Dictionary<long, List<RulerReignRecord>> ReignsByRealm = new Dictionary<long, List<RulerReignRecord>>(64);
        private static int _lastSampledYear = -999;
        private static int _dataVersion;
        private static bool _loaded;

        // 24-slot LRU chart Texture2D / Sprite cache + static reusable Color32[] pixel buffers (zero LOH GC!)
        private const int MaxChartCacheSlots = 24;

        private struct ChartCacheKey : IEquatable<ChartCacheKey>
        {
            public int Metric;
            public long HighlightId;
            public long FocusId;
            public int Width;
            public int Height;
            public int DataVersion;
            public bool SingleRealmOnly;
            public bool PaperBookStyle;

            public bool Equals(ChartCacheKey other)
            {
                return Metric == other.Metric &&
                       HighlightId == other.HighlightId &&
                       FocusId == other.FocusId &&
                       Width == other.Width &&
                       Height == other.Height &&
                       DataVersion == other.DataVersion &&
                       SingleRealmOnly == other.SingleRealmOnly &&
                       PaperBookStyle == other.PaperBookStyle;
            }

            public override bool Equals(object obj)
            {
                return obj is ChartCacheKey && Equals((ChartCacheKey)obj);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = Metric;
                    h = (h * 397) ^ HighlightId.GetHashCode();
                    h = (h * 397) ^ FocusId.GetHashCode();
                    h = (h * 397) ^ Width;
                    h = (h * 397) ^ Height;
                    h = (h * 397) ^ DataVersion;
                    h = (h * 397) ^ (SingleRealmOnly ? 1 : 0);
                    h = (h * 397) ^ (PaperBookStyle ? 2 : 0);
                    return h;
                }
            }
        }

        private sealed class ChartCacheEntry
        {
            public ChartCacheKey Key;
            public Texture2D Tex;
            public Sprite Sprite;
            public long LastUsedTick;
        }

        private static readonly Dictionary<ChartCacheKey, ChartCacheEntry> ChartCache = new Dictionary<ChartCacheKey, ChartCacheEntry>(32);
        private static readonly Dictionary<int, Color32[]> PixelBuffersByCount = new Dictionary<int, Color32[]>(4);
        private static long _cacheUseClock;

        // Reusable scratch collections (zero GC during yearly sampling & chart rendering)
        private static readonly HashSet<long> AliveRealmIdsScratch = new HashSet<long>();
        private static readonly Dictionary<long, int> PeakByRealmScratch = new Dictionary<long, int>(32);
        private static readonly List<KeyValuePair<long, int>> PeakPairsScratch = new List<KeyValuePair<long, int>>(32);
        private static readonly HashSet<long> ChartRealmSetScratch = new HashSet<long>();

        public static void OnWorldCleared()
        {
            SampledYears.Clear();
            SeriesByYear.Clear();
            ReignsByRealm.Clear();
            AliveRealmIdsScratch.Clear();
            PeakByRealmScratch.Clear();
            PeakPairsScratch.Clear();
            ChartRealmSetScratch.Clear();
            PixelBuffersByCount.Clear();
            _lastSampledYear = -999;
            _dataVersion++;
            _loaded = false;
            ClearChartCache();
        }

        private static void ClearChartCache()
        {
            foreach (KeyValuePair<ChartCacheKey, ChartCacheEntry> kv in ChartCache)
            {
                ChartCacheEntry e = kv.Value;
                if (e == null) continue;
                if (e.Sprite != null) UnityEngine.Object.Destroy(e.Sprite);
                if (e.Tex != null) UnityEngine.Object.Destroy(e.Tex);
            }
            ChartCache.Clear();
            _cacheUseClock = 0L;
        }

        private static Color32[] RentPixelBuffer(int pixelCount)
        {
            Color32[] buf;
            if (!PixelBuffersByCount.TryGetValue(pixelCount, out buf) || buf == null || buf.Length != pixelCount)
            {
                if (PixelBuffersByCount.Count >= 6) PixelBuffersByCount.Clear();
                buf = new Color32[pixelCount];
                PixelBuffersByCount[pixelCount] = buf;
            }
            return buf;
        }

        private static void EvictOldestChartSlotIfFull()
        {
            if (ChartCache.Count < MaxChartCacheSlots) return;

            bool foundStale = false;
            ChartCacheKey staleKey = default(ChartCacheKey);
            long staleTick = long.MaxValue;

            bool foundAny = false;
            ChartCacheKey anyKey = default(ChartCacheKey);
            long anyTick = long.MaxValue;

            foreach (KeyValuePair<ChartCacheKey, ChartCacheEntry> kv in ChartCache)
            {
                ChartCacheEntry e = kv.Value;
                long tick = e != null ? e.LastUsedTick : 0L;
                if (kv.Key.DataVersion != _dataVersion)
                {
                    if (!foundStale || tick < staleTick)
                    {
                        foundStale = true;
                        staleKey = kv.Key;
                        staleTick = tick;
                    }
                }
                if (!foundAny || tick < anyTick)
                {
                    foundAny = true;
                    anyKey = kv.Key;
                    anyTick = tick;
                }
            }

            if (foundStale || foundAny)
            {
                ChartCacheKey victim = foundStale ? staleKey : anyKey;
                ChartCacheEntry removed;
                if (ChartCache.TryGetValue(victim, out removed))
                {
                    ChartCache.Remove(victim);
                    if (removed != null)
                    {
                        if (removed.Sprite != null) UnityEngine.Object.Destroy(removed.Sprite);
                        if (removed.Tex != null) UnityEngine.Object.Destroy(removed.Tex);
                    }
                }
            }
        }

        public static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;
            SampledYears.Clear();
            SeriesByYear.Clear();
            ReignsByRealm.Clear();
            _lastSampledYear = -999;

            if (World.world == null || World.world.map_stats == null || World.world.map_stats.custom_data == null) return;
            SaveCustomData cd = World.world.map_stats.custom_data;

            // 1. Load series: "year:rid,c,p,w,m,g|rid2,...;year2:..."
            string rawSeries;
            cd.get(KeyHistSeries, out rawSeries, string.Empty);
            if (!string.IsNullOrEmpty(rawSeries))
            {
                string[] yBlocks = rawSeries.Split(';');
                for (int i = 0; i < yBlocks.Length; i++)
                {
                    if (string.IsNullOrEmpty(yBlocks[i])) continue;
                    int colon = yBlocks[i].IndexOf(':');
                    if (colon <= 0 || colon >= yBlocks[i].Length - 1) continue;
                    int yr;
                    if (!int.TryParse(yBlocks[i].Substring(0, colon), out yr)) continue;
                    string payload = yBlocks[i].Substring(colon + 1);
                    string[] rows = payload.Split('|');
                    List<HistoryYearSample> list = new List<HistoryYearSample>(rows.Length);
                    for (int r = 0; r < rows.Length; r++)
                    {
                        string[] f = rows[r].Split(',');
                        if (f.Length < 6) continue;
                        long rid;
                        int c, p, w, m, g;
                        if (long.TryParse(f[0], out rid) &&
                            int.TryParse(f[1], out c) &&
                            int.TryParse(f[2], out p) &&
                            int.TryParse(f[3], out w) &&
                            int.TryParse(f[4], out m) &&
                            int.TryParse(f[5], out g))
                        {
                            list.Add(new HistoryYearSample
                            {
                                Year = yr,
                                RealmId = rid,
                                Cities = c,
                                Pop = p,
                                Warriors = w,
                                Mandate = m,
                                Gold = g
                            });
                        }
                    }
                    if (list.Count > 0)
                    {
                        if (!SeriesByYear.ContainsKey(yr)) SampledYears.Add(yr);
                        SeriesByYear[yr] = list;
                        if (yr > _lastSampledYear) _lastSampledYear = yr;
                    }
                }
                SampledYears.Sort();
            }

            // 2. Load ruler reign history: "rid|aid|name|clan|sy|ey|kills;..."
            string rawRulers;
            cd.get(KeyRulerHist, out rawRulers, string.Empty);
            if (!string.IsNullOrEmpty(rawRulers))
            {
                string[] items = rawRulers.Split(';');
                for (int i = 0; i < items.Length; i++)
                {
                    if (string.IsNullOrEmpty(items[i])) continue;
                    string[] f = items[i].Split('|');
                    if (f.Length < 7) continue;
                    long rid, aid;
                    int sy, ey, kills;
                    if (!long.TryParse(f[0], out rid) || !long.TryParse(f[1], out aid)) continue;
                    int.TryParse(f[4], out sy);
                    int.TryParse(f[5], out ey);
                    int.TryParse(f[6], out kills);
                    List<RulerReignRecord> rList;
                    if (!ReignsByRealm.TryGetValue(rid, out rList))
                    {
                        rList = new List<RulerReignRecord>(8);
                        ReignsByRealm[rid] = rList;
                    }
                    if (rList.Count < MaxReignsPerRealm)
                    {
                        rList.Add(new RulerReignRecord
                        {
                            RealmId = rid,
                            ActorId = aid,
                            RulerName = f[2],
                            ClanName = f[3],
                            StartYear = sy,
                            EndYear = ey,
                            Kills = kills
                        });
                    }
                }
            }
            _dataVersion++;
        }

        public static void FlushToMapStats()
        {
            if (World.world == null || World.world.map_stats == null) return;
            if (World.world.map_stats.custom_data == null) World.world.map_stats.custom_data = new SaveCustomData();
            SaveCustomData cd = World.world.map_stats.custom_data;

            if (SampledYears.Count == 0)
            {
                cd.set(KeyHistSeries, string.Empty);
            }
            else
            {
                StringBuilder sb = new StringBuilder(1024);
                int start = Math.Max(0, SampledYears.Count - MaxYears);
                for (int i = start; i < SampledYears.Count; i++)
                {
                    int yr = SampledYears[i];
                    List<HistoryYearSample> rows;
                    if (!SeriesByYear.TryGetValue(yr, out rows) || rows == null || rows.Count == 0) continue;
                    if (sb.Length > 0) sb.Append(';');
                    sb.Append(yr).Append(':');
                    for (int r = 0; r < rows.Count; r++)
                    {
                        HistoryYearSample s = rows[r];
                        if (r > 0) sb.Append('|');
                        sb.Append(s.RealmId).Append(',')
                          .Append(s.Cities).Append(',')
                          .Append(s.Pop).Append(',')
                          .Append(s.Warriors).Append(',')
                          .Append(s.Mandate).Append(',')
                          .Append(s.Gold);
                    }
                }
                cd.set(KeyHistSeries, sb.ToString());
            }

            if (ReignsByRealm.Count == 0)
            {
                cd.set(KeyRulerHist, string.Empty);
            }
            else
            {
                StringBuilder rb = new StringBuilder(512);
                int saved = 0;
                foreach (KeyValuePair<long, List<RulerReignRecord>> kv in ReignsByRealm)
                {
                    List<RulerReignRecord> list = kv.Value;
                    if (list == null) continue;
                    int st = Math.Max(0, list.Count - MaxReignsPerRealm);
                    for (int i = st; i < list.Count && saved < 450; i++)
                    {
                        RulerReignRecord rec = list[i];
                        if (rec == null) continue;
                        if (rb.Length > 0) rb.Append(';');
                        rb.Append(rec.RealmId).Append('|')
                          .Append(rec.ActorId).Append('|')
                          .Append(San(rec.RulerName)).Append('|')
                          .Append(San(rec.ClanName)).Append('|')
                          .Append(rec.StartYear).Append('|')
                          .Append(rec.EndYear).Append('|')
                          .Append(rec.Kills);
                        saved++;
                    }
                    if (saved >= 450) break;
                }
                cd.set(KeyRulerHist, rb.ToString());
            }
        }

        /// <summary>Samples all living civilized realms for the current year and updates monarch reign timelines.</summary>
        public static void SampleCurrentYear(bool force = false)
        {
            if (World.world == null || World.world.kingdoms == null || World.world.kingdoms.list == null) return;
            EnsureLoaded();

            int yr = Date.getCurrentYear();
            if (!force && yr <= _lastSampledYear && SeriesByYear.ContainsKey(yr)) return;
            _lastSampledYear = yr;

            List<Kingdom> list = World.world.kingdoms.list;
            List<HistoryYearSample> samples = new List<HistoryYearSample>(Math.Min(MaxRealmsPerYear, Math.Max(4, list.Count)));
            AliveRealmIdsScratch.Clear();

            for (int i = 0; i < list.Count; i++)
            {
                Kingdom k = list[i];
                if (k == null || !k.isAlive() || k.isRekt() || !k.isCiv() || k.wild || k.countCities() <= 0) continue;
                AliveRealmIdsScratch.Add(k.id);

                KingdomInstitution info = CK3InstitutionSystem.GetInfo(k);
                Actor king = (k.hasKing() && k.king != null && k.king.isAlive()) ? k.king : null;
                samples.Add(new HistoryYearSample
                {
                    Year = yr,
                    RealmId = k.id,
                    Cities = k.countCities(),
                    Pop = k.getPopulationTotal(),
                    Warriors = k.countTotalWarriors(),
                    Mandate = info != null ? info.Mandate : 65,
                    Gold = king != null ? king.money : 0
                });

                UpdateRulerReignForKingdom(k, king, yr);
            }

            // Seal open reigns of realms that ceased to exist
            foreach (KeyValuePair<long, List<RulerReignRecord>> kv in ReignsByRealm)
            {
                if (AliveRealmIdsScratch.Contains(kv.Key)) continue;
                List<RulerReignRecord> rList = kv.Value;
                if (rList != null && rList.Count > 0 && rList[rList.Count - 1].EndYear == 0)
                {
                    rList[rList.Count - 1].EndYear = yr;
                }
            }

            if (samples.Count == 0) return;

            // Keep top MaxRealmsPerYear by population + cities (plus player kingdom if active)
            long playerKid = CK3LordPlaySystem.IsActive ? CK3LordPlaySystem.PlayerKingdomId : -1L;
            samples.Sort(delegate (HistoryYearSample a, HistoryYearSample b)
            {
                bool ap = a.RealmId == playerKid;
                bool bp = b.RealmId == playerKid;
                if (ap != bp) return bp.CompareTo(ap);
                int sa = a.Pop + a.Cities * 25;
                int sb = b.Pop + b.Cities * 25;
                return sb.CompareTo(sa);
            });
            if (samples.Count > MaxRealmsPerYear) samples.RemoveRange(MaxRealmsPerYear, samples.Count - MaxRealmsPerYear);

            if (!SeriesByYear.ContainsKey(yr))
            {
                SampledYears.Add(yr);
                SampledYears.Sort();
            }
            SeriesByYear[yr] = samples;

            while (SampledYears.Count > MaxYears)
            {
                int oldest = SampledYears[0];
                SampledYears.RemoveAt(0);
                SeriesByYear.Remove(oldest);
            }
            _dataVersion++;
        }

        private static void UpdateRulerReignForKingdom(Kingdom k, Actor king, int yr)
        {
            if (king == null) return;
            List<RulerReignRecord> list;
            if (!ReignsByRealm.TryGetValue(k.id, out list))
            {
                list = new List<RulerReignRecord>(6);
                ReignsByRealm[k.id] = list;
            }

            string kName = king.getName() ?? k.name;
            string cName = (king.hasClan() && king.clan != null) ? (king.clan.name ?? string.Empty) : string.Empty;
            int kills = king.data != null ? king.data.kills : 0;

            if (list.Count > 0)
            {
                RulerReignRecord cur = list[list.Count - 1];
                if (cur.ActorId == king.id && cur.EndYear == 0)
                {
                    cur.RulerName = kName;
                    cur.ClanName = cName;
                    cur.Kills = kills;
                    return;
                }
                if (cur.EndYear == 0) cur.EndYear = yr;
            }

            list.Add(new RulerReignRecord
            {
                RealmId = k.id,
                ActorId = king.id,
                RulerName = kName,
                ClanName = cName,
                StartYear = yr,
                EndYear = 0,
                Kills = kills
            });
            while (list.Count > MaxReignsPerRealm) list.RemoveAt(0);
        }

        // =====================================================================
        // Public Query APIs
        // =====================================================================

        public static string MetricLabel(int metric)
        {
            switch (metric)
            {
                case MetricCities: return CK3InstitutionSystem.L("城邑版图", "Cities");
                case MetricPop: return CK3InstitutionSystem.L("总人口", "Population");
                case MetricWarriors: return CK3InstitutionSystem.L("常备兵力", "Warriors");
                case MetricMandate: return CK3InstitutionSystem.L("天命合法性", "Mandate");
                case MetricGold: return CK3InstitutionSystem.L("王室私库", "Treasury");
                default: return CK3InstitutionSystem.L("国势", "Power");
            }
        }

        public static void GetSampledYearSpan(out int minYear, out int maxYear)
        {
            EnsureLoaded();
            if (SampledYears.Count == 0)
            {
                int cur = Date.getCurrentYear();
                minYear = cur;
                maxYear = cur;
                return;
            }
            minYear = SampledYears[0];
            maxYear = SampledYears[SampledYears.Count - 1];
        }

        public static List<long> GetTopRealmIdsForMetric(int metric, int maxCount = 10)
        {
            EnsureLoaded();
            if (SampledYears.Count == 0) SampleCurrentYear(true);

            PeakByRealmScratch.Clear();
            for (int y = 0; y < SampledYears.Count; y++)
            {
                List<HistoryYearSample> rows;
                if (!SeriesByYear.TryGetValue(SampledYears[y], out rows) || rows == null) continue;
                for (int i = 0; i < rows.Count; i++)
                {
                    int val = GetMetricValue(rows[i], metric);
                    int prev;
                    if (!PeakByRealmScratch.TryGetValue(rows[i].RealmId, out prev) || val > prev)
                        PeakByRealmScratch[rows[i].RealmId] = val;
                }
            }

            PeakPairsScratch.Clear();
            foreach (KeyValuePair<long, int> kv in PeakByRealmScratch)
            {
                PeakPairsScratch.Add(kv);
            }
            PeakPairsScratch.Sort(ComparePeakPairsDesc);

            int lim = Math.Max(1, maxCount);
            List<long> res = new List<long>(Math.Min(lim, PeakPairsScratch.Count));
            for (int i = 0; i < PeakPairsScratch.Count && res.Count < lim; i++)
                res.Add(PeakPairsScratch[i].Key);
            return res;
        }

        private static int ComparePeakPairsDesc(KeyValuePair<long, int> a, KeyValuePair<long, int> b)
        {
            return b.Value.CompareTo(a.Value);
        }

        public static List<RulerReignRecord> GetRulerHistory(long realmId)
        {
            EnsureLoaded();
            List<RulerReignRecord> res = new List<RulerReignRecord>(8);
            List<RulerReignRecord> src;
            if (ReignsByRealm.TryGetValue(realmId, out src) && src != null)
            {
                for (int i = src.Count - 1; i >= 0; i--) res.Add(src[i]);
            }
            return res;
        }

        public static string GetRealmDisplayName(long realmId)
        {
            if (World.world != null && World.world.kingdoms != null)
            {
                Kingdom live = World.world.kingdoms.get(realmId);
                if (live != null && live.isAlive() && !string.IsNullOrEmpty(live.name)) return live.name;
            }
            FallenRealmRecord rec;
            if (CK3KingdomArchive.TryGetRecord(realmId, out rec) && rec != null && !string.IsNullOrEmpty(rec.Name))
                return rec.Name;
            return "#" + realmId;
        }

        public static Color GetRealmChartColor(long realmId)
        {
            if (World.world != null && World.world.kingdoms != null)
            {
                Kingdom live = World.world.kingdoms.get(realmId);
                if (live != null && live.isAlive())
                {
                    ColorAsset ca = live.getColor();
                    if (ca != null) return BrightenForDarkChart((Color)ca.getColorMain32());
                }
            }
            FallenRealmRecord rec;
            if (CK3KingdomArchive.TryGetRecord(realmId, out rec) && rec != null && !string.IsNullOrEmpty(rec.ColorHex))
            {
                Color c;
                if (ColorUtility.TryParseHtmlString("#" + rec.ColorHex, out c)) return BrightenForDarkChart(c);
            }
            float hue = Mathf.Abs((realmId * 0.6180339f) % 1f);
            return Color.HSVToRGB(hue, 0.65f, 0.90f);
        }

        // =====================================================================
        // 24-Slot LRU Zero-GC Anti-Aliased Multi-Line Chart Renderer
        // =====================================================================

        public static Texture2D RenderChartTexture(int metric, long highlightRealmId, long focusRealmId, int width = 460, int height = 210, bool paperBookStyle = false)
        {
            ChartCacheEntry entry = GetOrBuildChartEntry(metric, highlightRealmId, focusRealmId, width, height, singleRealmOnly: false, paperBookStyle: paperBookStyle);
            return entry != null ? entry.Tex : null;
        }

        public static Sprite RenderChartSprite(int metric, long highlightRealmId, long focusRealmId, int width = 620, int height = 270, bool paperBookStyle = false)
        {
            ChartCacheEntry entry = GetOrBuildChartEntry(metric, highlightRealmId, focusRealmId, width, height, singleRealmOnly: false, paperBookStyle: paperBookStyle);
            return entry != null ? entry.Sprite : null;
        }

        public static Sprite RenderSingleRealmChartSprite(long realmId, int metric, int width = 560, int height = 180, bool paperBookStyle = false)
        {
            ChartCacheEntry entry = GetOrBuildChartEntry(metric, realmId, realmId, width, height, singleRealmOnly: true, paperBookStyle: paperBookStyle);
            return entry != null ? entry.Sprite : null;
        }

        private static ChartCacheEntry GetOrBuildChartEntry(int metric, long highlightRealmId, long focusRealmId, int width, int height, bool singleRealmOnly, bool paperBookStyle)
        {
            EnsureLoaded();
            if (SampledYears.Count == 0) SampleCurrentYear(true);

            int w = Mathf.Clamp(width, 160, 1024);
            int h = Mathf.Clamp(height, 100, 512);

            ChartCacheKey key = new ChartCacheKey
            {
                Metric = metric,
                HighlightId = highlightRealmId,
                FocusId = focusRealmId,
                Width = w,
                Height = h,
                DataVersion = _dataVersion,
                SingleRealmOnly = singleRealmOnly,
                PaperBookStyle = paperBookStyle
            };

            ChartCacheEntry existing;
            if (ChartCache.TryGetValue(key, out existing) && existing != null && existing.Tex != null && existing.Sprite != null)
            {
                existing.LastUsedTick = ++_cacheUseClock;
                return existing;
            }

            EvictOldestChartSlotIfFull();

            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;

            Color32[] pixels = RentPixelBuffer(w * h);
            if (paperBookStyle)
            {
                // 古籍宣纸账册底面（#EFE4CA + 微弱横帘纹）
                Color32 paperMain = new Color32(0xEF, 0xE4, 0xCA, 255);
                Color32 paperLaid = new Color32(0xEA, 0xDD, 0xBF, 255);
                for (int y = 0; y < h; y++)
                {
                    Color32 rowCol = (y & 3) == 0 ? paperLaid : paperMain;
                    int row = y * w;
                    for (int x = 0; x < w; x++) pixels[row + x] = rowCol;
                }
            }
            else
            {
                Color32 bg = (Color32)CK3WanguoTheme.ColBgDeep;
                for (int i = 0; i < pixels.Length; i++) pixels[i] = bg;
            }

            const int padL = 16;
            const int padR = 14;
            const int padB = 14;
            const int padT = 12;
            int plotW = Math.Max(10, w - padL - padR);
            int plotH = Math.Max(10, h - padB - padT);

            // Border & subtle gridlines
            Color32 borderCol = paperBookStyle ? new Color32(0x8E, 0x72, 0x46, 255) : new Color32(138, 118, 71, 210);
            Color32 innerBorderCol = new Color32(0xBE, 0xA7, 0x7E, 255);
            Color32 gridCol = paperBookStyle ? new Color32(0xC6, 0xB2, 0x8A, 255) : new Color32(42, 55, 54, 175);
            int topRow = (h - 1) * w;
            for (int x = 0; x < w; x++) { pixels[x] = borderCol; pixels[topRow + x] = borderCol; }
            for (int y = 0; y < h; y++) { pixels[y * w] = borderCol; pixels[y * w + (w - 1)] = borderCol; }
            if (paperBookStyle && w > 8 && h > 8)
            {
                // 古书双细框（距外 3px 内细乌丝栏）
                int innerTop = (h - 4) * w;
                int innerBot = 3 * w;
                for (int x = 3; x <= w - 4; x++) { pixels[innerBot + x] = innerBorderCol; pixels[innerTop + x] = innerBorderCol; }
                for (int y = 3; y <= h - 4; y++) { pixels[y * w + 3] = innerBorderCol; pixels[y * w + (w - 4)] = innerBorderCol; }
            }

            float hGridAlpha = paperBookStyle ? 0.70f : 0.55f;
            float vGridAlpha = paperBookStyle ? 0.48f : 0.40f;
            for (int g = 0; g <= 4; g++)
            {
                int gy = padB + Mathf.RoundToInt(plotH * (g / 4f));
                for (int x = padL; x <= padL + plotW; x++) BlendPixel(pixels, w, h, x, gy, gridCol, hGridAlpha);
            }
            for (int g = 0; g <= 5; g++)
            {
                int gx = padL + Mathf.RoundToInt(plotW * (g / 5f));
                for (int y = padB; y <= padB + plotH; y++) BlendPixel(pixels, w, h, gx, y, gridCol, vGridAlpha);
            }

            // Collect displayed realms (Top 10 + highlight + focus, or single realm only)
            List<long> realmIds;
            if (singleRealmOnly && focusRealmId > 0L)
            {
                realmIds = new List<long>(1) { focusRealmId };
            }
            else
            {
                realmIds = GetTopRealmIdsForMetric(metric, 10);
                if (focusRealmId > 0L && !realmIds.Contains(focusRealmId)) realmIds.Add(focusRealmId);
                if (highlightRealmId > 0L && !realmIds.Contains(highlightRealmId)) realmIds.Add(highlightRealmId);
            }

            ChartRealmSetScratch.Clear();
            for (int r = 0; r < realmIds.Count; r++) ChartRealmSetScratch.Add(realmIds[r]);

            if (SampledYears.Count > 0 && realmIds.Count > 0)
            {
                int minY = SampledYears[0];
                int maxY = SampledYears[SampledYears.Count - 1];
                int spanY = Math.Max(1, maxY - minY);

                // Find global max value across displayed realms
                int maxVal = 1;
                for (int yi = 0; yi < SampledYears.Count; yi++)
                {
                    List<HistoryYearSample> rows;
                    if (!SeriesByYear.TryGetValue(SampledYears[yi], out rows) || rows == null) continue;
                    for (int ri = 0; ri < rows.Count; ri++)
                    {
                        if (!ChartRealmSetScratch.Contains(rows[ri].RealmId)) continue;
                        int v = GetMetricValue(rows[ri], metric);
                        if (v > maxVal) maxVal = v;
                    }
                }
                if (metric == MetricMandate) maxVal = Math.Max(100, maxVal);

                bool hasHighlight = highlightRealmId > 0L;
                Color32 haloCol = paperBookStyle ? new Color32(0xC0, 0x6C, 0x28, 255) : (Color32)CK3WanguoTheme.ColGold;
                Color32 hlDotCol = paperBookStyle ? (Color32)CK3WanguoTheme.ColBookRubric : (Color32)CK3WanguoTheme.ColGold;

                // Draw non-highlighted lines first, then highlighted line on top with halo!
                for (int pass = 0; pass < 2; pass++)
                {
                    for (int r = 0; r < realmIds.Count; r++)
                    {
                        long rid = realmIds[r];
                        bool isHl = (rid == highlightRealmId);
                        if ((pass == 0 && isHl) || (pass == 1 && !isHl)) continue;

                        Color rawCol = GetRealmChartColor(rid);
                        Color32 baseCol = (Color32)(paperBookStyle ? DarkenForPaperChart(rawCol) : rawCol);
                        float alpha = isHl ? 1.0f : (hasHighlight ? (paperBookStyle ? 0.45f : 0.42f) : (paperBookStyle ? 0.92f : 0.88f));
                        float thickness = isHl ? 2.8f : (rid == focusRealmId ? 2.2f : 1.75f);

                        int prevX = -1, prevY = -1;
                        int pointsDrawn = 0;

                        for (int yi = 0; yi < SampledYears.Count; yi++)
                        {
                            int yr = SampledYears[yi];
                            List<HistoryYearSample> rows;
                            if (!SeriesByYear.TryGetValue(yr, out rows) || rows == null) continue;
                            HistoryYearSample found = null;
                            for (int ri = 0; ri < rows.Count; ri++)
                            {
                                if (rows[ri].RealmId == rid) { found = rows[ri]; break; }
                            }
                            if (found == null) { prevX = -1; continue; }

                            float tx = SampledYears.Count == 1 ? 0.5f : (float)(yr - minY) / spanY;
                            float ty = Mathf.Clamp01((float)GetMetricValue(found, metric) / Math.Max(1, maxVal));
                            int px = padL + Mathf.RoundToInt(tx * plotW);
                            int py = padB + Mathf.RoundToInt(ty * plotH);

                            if (prevX >= 0)
                            {
                                if (isHl)
                                    DrawThickLine(pixels, w, h, prevX, prevY, px, py, haloCol, 4.6f, paperBookStyle ? 0.36f : 0.32f);
                                DrawThickLine(pixels, w, h, prevX, prevY, px, py, baseCol, thickness, alpha);
                            }
                            else
                            {
                                DrawDot(pixels, w, h, px, py, baseCol, isHl ? 3.2f : 2.2f, alpha);
                            }

                            prevX = px;
                            prevY = py;
                            pointsDrawn++;
                        }

                        if (pointsDrawn > 0 && prevX >= 0)
                        {
                            DrawDot(pixels, w, h, prevX, prevY, isHl ? hlDotCol : baseCol, isHl ? 3.5f : 2.3f, 1.0f);
                        }
                    }
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);

            Sprite sp = Sprite.Create(tex, new Rect(0f, 0f, w, h), new Vector2(0.5f, 0.5f), 1f);
            sp.hideFlags = HideFlags.HideAndDontSave;

            ChartCacheEntry entry = new ChartCacheEntry
            {
                Key = key,
                Tex = tex,
                Sprite = sp,
                LastUsedTick = ++_cacheUseClock
            };
            ChartCache[key] = entry;
            return entry;
        }

        private static int GetMetricValue(HistoryYearSample s, int metric)
        {
            if (s == null) return 0;
            switch (metric)
            {
                case MetricCities: return s.Cities;
                case MetricPop: return s.Pop;
                case MetricWarriors: return s.Warriors;
                case MetricMandate: return s.Mandate;
                case MetricGold: return s.Gold;
                default: return s.Pop;
            }
        }

        private static Color BrightenForDarkChart(Color c)
        {
            float h, s, v;
            Color.RGBToHSV(c, out h, out s, out v);
            v = Mathf.Max(0.68f, v);
            s = Mathf.Clamp(s, 0.35f, 0.92f);
            return Color.HSVToRGB(h, s, v);
        }

        /// <summary>
        /// 将浅色或高亮度国色压深为古画矿物颜料深度，确保在米黄宣纸（#EFE4CA）上每条曲线均清晰锐利。
        /// </summary>
        private static Color DarkenForPaperChart(Color c)
        {
            float h, s, v;
            Color.RGBToHSV(c, out h, out s, out v);
            float lum = 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;
            if (v > 0.60f || lum > 0.52f)
            {
                // 黄/浅青色相肉眼偏亮，进一步压低明度至泥金/石绿/花青深度
                bool brightHue = (h >= 0.10f && h <= 0.52f);
                v = Mathf.Min(v * 0.68f, brightHue ? 0.48f : 0.56f);
            }
            v = Mathf.Clamp(v, 0.24f, 0.58f);
            s = Mathf.Clamp(Mathf.Max(s, 0.52f), 0.48f, 0.92f);
            return Color.HSVToRGB(h, s, v);
        }

        private static void DrawThickLine(Color32[] pixels, int w, int h, int x0, int y0, int x1, int y1, Color32 col, float thickness, float alpha)
        {
            float r = thickness * 0.5f;
            float maxR = r + 0.70f;
            float maxRSq = maxR * maxR;
            int pad = Mathf.CeilToInt(maxR);

            int minX = Math.Max(1, Math.Min(x0, x1) - pad);
            int maxX = Math.Min(w - 2, Math.Max(x0, x1) + pad);
            int minY = Math.Max(1, Math.Min(y0, y1) - pad);
            int maxY = Math.Min(h - 2, Math.Max(y0, y1) + pad);

            float vx = x1 - x0;
            float vy = y1 - y0;
            float lenSq = vx * vx + vy * vy;
            float invLenSq = lenSq > 1e-4f ? (1f / lenSq) : 0f;

            for (int y = minY; y <= maxY; y++)
            {
                float wy = y - y0;
                for (int x = minX; x <= maxX; x++)
                {
                    float wx = x - x0;
                    float t = invLenSq > 0f ? Mathf.Clamp01((wx * vx + wy * vy) * invLenSq) : 0f;
                    float dx = wx - t * vx;
                    float dy = wy - t * vy;
                    float distSq = dx * dx + dy * dy;
                    if (distSq >= maxRSq) continue;
                    float cov = maxR - Mathf.Sqrt(distSq);
                    if (cov > 1f) cov = 1f;
                    if (cov > 0.01f) BlendPixel(pixels, w, h, x, y, col, cov * alpha);
                }
            }
        }

        private static void DrawDot(Color32[] pixels, int w, int h, float cx, float cy, Color32 col, float radius, float alpha)
        {
            float maxR = radius + 0.65f;
            float maxRSq = maxR * maxR;
            int minX = Math.Max(1, Mathf.FloorToInt(cx - maxR));
            int maxX = Math.Min(w - 2, Mathf.CeilToInt(cx + maxR));
            int minY = Math.Max(1, Mathf.FloorToInt(cy - maxR));
            int maxY = Math.Min(h - 2, Mathf.CeilToInt(cy + maxR));

            for (int y = minY; y <= maxY; y++)
            {
                float dy = y - cy;
                float dySq = dy * dy;
                for (int x = minX; x <= maxX; x++)
                {
                    float dx = x - cx;
                    float distSq = dx * dx + dySq;
                    if (distSq >= maxRSq) continue;
                    float cov = maxR - Mathf.Sqrt(distSq);
                    if (cov > 1f) cov = 1f;
                    if (cov > 0.01f) BlendPixel(pixels, w, h, x, y, col, cov * alpha);
                }
            }
        }

        private static void BlendPixel(Color32[] pixels, int w, int h, int x, int y, Color32 src, float a)
        {
            if (x < 0 || y < 0 || x >= w || y >= h || a <= 0f) return;
            int a256 = (int)(a * 256f + 0.5f);
            if (a256 <= 0) return;
            int idx = y * w + x;
            if (a256 >= 256)
            {
                pixels[idx] = new Color32(src.r, src.g, src.b, 255);
                return;
            }
            Color32 dst = pixels[idx];
            int inv = 256 - a256;
            pixels[idx] = new Color32(
                (byte)((src.r * a256 + dst.r * inv) >> 8),
                (byte)((src.g * a256 + dst.g * inv) >> 8),
                (byte)((src.b * a256 + dst.b * inv) >> 8),
                255);
        }

        private static string San(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace(";", " ").Replace("|", " ").Replace(":", " ").Replace(",", " ").Trim();
        }
    }
}
