using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace CK3TabletopMod
{
    /// <summary>
    /// Stage 1 Lightweight RLE Historical Territory Replay Engine (疆域回放引擎 · map_stats["ck3_replay_rle"]).
    /// - Captures yearly RLE-compressed TileZone ownership for Political (Kingdom) &amp; Culture layers (< 1.8 KB/frame, capped at 180 frames).
    /// - Drives the real 3D Tabletop + Paper Map + Curved Map Names via CustomMapMode.Replay in pure O(1) per zone!
    /// - Automatically pauses live WorldBox simulation during replay and cleanly restores prior pause state on StopReplay().
    /// </summary>
    public static class CK3MapReplaySystem
    {
        private const string KeyReplayRle = "ck3_replay_rle";
        private const int MaxFrames = 180;

        public const int LayerPolitical = 0;
        public const int LayerCulture = 1;
        public const int LayerEthnicity = 2;

        private sealed class ReplayPaletteEntry
        {
            public long OrigId;
            public string Name;
            public Color32 Color;
            public CK3ReplayNames History;

            internal void Observe(string next, int year)
            {
                if (string.IsNullOrEmpty(next) || next == Name) return;
                if (Frames.Count > 0 && Frames[0].Year < year)
                {
                    if (History == null) History = new CK3ReplayNames();
                    History.Rename(year, Name, next);
                }
                Name = next;
            }
        }

        private sealed class ReplayFrame
        {
            public int Year;
            public string Headline;
            public byte[] PoliticalRle; // 4 bytes/run: ushort paletteIdx (LE) + ushort runLen (LE)
            public byte[] CultureRle;
        }

        private static readonly List<ReplayPaletteEntry> PolPalette = new List<ReplayPaletteEntry>(64);
        private static readonly Dictionary<long, ushort> PolIdToIdx = new Dictionary<long, ushort>(64);
        private static readonly List<ReplayPaletteEntry> CultPalette = new List<ReplayPaletteEntry>(32);
        private static readonly Dictionary<long, ushort> CultIdToIdx = new Dictionary<long, ushort>(32);
        private static readonly Dictionary<ushort, ReplayPaletteEntry> EthReplayCache = new Dictionary<ushort, ReplayPaletteEntry>(32);
        private static readonly List<ReplayFrame> Frames = new List<ReplayFrame>(64);

        private static int _zw;
        private static int _zh;
        private static int _lastCapturedYear = -999;
        private static MapStats _loadedMap;

        // Active replay playback state & decoded O(1) frame buffer
        private static bool _savedPausedBeforeReplay;
        private static float _playAccum;
        private static ushort[] _decodedBuffer;
        private static int _decodedFrameIdx = -1;
        private static int _decodedLayer = -1;

        // Static reusable capture scratch buffers (zero large array GC per snapshot)
        private static ushort[] _capturePolScratch;
        private static ushort[] _captureCulScratch;
        private static readonly List<byte> _rleScratch = new List<byte>(512);

        public static bool IsReplaying { get; private set; }
        public static bool IsPlaying { get; set; }
        public static float PlaySpeed { get; set; }
        public static int ReplayLayer { get; set; }
        public static int CurrentFrameIndex { get; private set; }

        static CK3MapReplaySystem()
        {
            PlaySpeed = 1.5f;
            ReplayLayer = LayerPolitical;
        }

        public static int FrameCount
        {
            get { EnsureLoaded(); return Frames.Count; }
        }

        public static int CurrentReplayYear
        {
            get
            {
                EnsureLoaded();
                if (Frames.Count == 0) return Date.getCurrentYear();
                int idx = Mathf.Clamp(CurrentFrameIndex, 0, Frames.Count - 1);
                return Frames[idx].Year;
            }
        }

        public static int MinReplayYear
        {
            get
            {
                EnsureLoaded();
                return Frames.Count > 0 ? Frames[0].Year : Date.getCurrentYear();
            }
        }

        public static int MaxReplayYear
        {
            get
            {
                EnsureLoaded();
                return Frames.Count > 0 ? Frames[Frames.Count - 1].Year : Date.getCurrentYear();
            }
        }

        public static string CurrentFrameHeadline
        {
            get
            {
                EnsureLoaded();
                if (Frames.Count == 0) return CK3InstitutionSystem.L("暂无疆域历史快照", "No replay snapshots yet");
                int idx = Mathf.Clamp(CurrentFrameIndex, 0, Frames.Count - 1);
                return Frames[idx].Headline ?? string.Empty;
            }
        }

        public static void OnWorldCleared()
        {
            IsReplaying = false;
            IsPlaying = false;
            CurrentFrameIndex = 0;
            _playAccum = 0f;
            _decodedBuffer = null;
            _decodedFrameIdx = -1;
            _decodedLayer = -1;
            _capturePolScratch = null;
            _captureCulScratch = null;
            _rleScratch.Clear();
            PolPalette.Clear();
            PolIdToIdx.Clear();
            CultPalette.Clear();
            CultIdToIdx.Clear();
            EthReplayCache.Clear();
            Frames.Clear();
            _zw = 0;
            _zh = 0;
            _lastCapturedYear = -999;
            _loadedMap = null;
        }

        public static void EnsureLoaded()
        {
            MapStats map = World.world?.map_stats;
            if (ReferenceEquals(map, _loadedMap)) return;
            if (_loadedMap != null) OnWorldCleared();
            if (map == null || SmoothLoader.isLoading()) return;
            _loadedMap = map;
            ResetPalette();
            if (map.custom_data == null) return;
            map.custom_data.get(KeyReplayRle, out string raw, string.Empty);
            if (string.IsNullOrEmpty(raw)) return;
            ReadFrames(raw);
        }

        private static void ResetPalette()
        {
            PolPalette.Clear();
            PolIdToIdx.Clear();
            CultPalette.Clear();
            CultIdToIdx.Clear();
            EthReplayCache.Clear();
            Frames.Clear();
            _lastCapturedYear = -999;

            // Index 0 is always empty/unclaimed
            PolPalette.Add(new ReplayPaletteEntry { OrigId = 0L, Name = string.Empty, Color = new Color32(0, 0, 0, 0) });
            CultPalette.Add(new ReplayPaletteEntry { OrigId = 0L, Name = string.Empty, Color = new Color32(0, 0, 0, 0) });

            _decodedBuffer = null;
            _decodedFrameIdx = _decodedLayer = -1;
        }

        private static void ReadFrames(string raw)
        {
            // Format: "zw,zh#polPalette#cultPalette#frames"
            string[] sec = raw.Split('#');
            if (sec.Length < 4) return;
            string[] dims = sec[0].Split(',');
            if (dims.Length < 2 || !int.TryParse(dims[0], out _zw) || !int.TryParse(dims[1], out _zh)) return;

            var zones = World.world.zone_calculator;
            if (_zw <= 0 || _zh <= 0 || (long)_zw * _zh > int.MaxValue ||
                (zones != null && zones.zones_total_x > 0 && zones.zones_total_y > 0 &&
                 (zones.zones_total_x != _zw || zones.zones_total_y != _zh))) return;
            ParsePalette(sec[1], PolPalette, PolIdToIdx);
            ParsePalette(sec[2], CultPalette, CultIdToIdx);

            string[] fItems = sec[3].Split(';');
            for (int i = 0; i < fItems.Length; i++)
            {
                if (string.IsNullOrEmpty(fItems[i])) continue;
                string[] f = fItems[i].Split('|');
                if (f.Length < 4) continue;
                int yr;
                if (!int.TryParse(f[0], out yr) || yr < 0 || yr <= _lastCapturedYear) continue;
                try
                {
                    byte[] polBytes = Convert.FromBase64String(f[2]);
                    byte[] culBytes = Convert.FromBase64String(f[3]);
                    Frames.Add(new ReplayFrame
                    {
                        Year = yr,
                        Headline = f[1],
                        PoliticalRle = polBytes,
                        CultureRle = culBytes
                    });
                    if (yr > _lastCapturedYear) _lastCapturedYear = yr;
                }
                catch (Exception)
                {
                    // Skip malformed frame gracefully
                }
            }
        }

        public static void FlushToMapStats()
        {
            // A world can be saved before replay is ever opened or sampled.
            // Never replace that world's history with an uninitialised cache.
            if (_loadedMap == null || !ReferenceEquals(_loadedMap, World.world?.map_stats) ||
                Frames.Count == 0 || _zw <= 0 || _zh <= 0) return;
            if (_loadedMap.custom_data == null) _loadedMap.custom_data = new SaveCustomData();

            StringBuilder sb = new StringBuilder(2048);
            sb.Append(_zw).Append(',').Append(_zh).Append('#');
            AppendPalette(sb, PolPalette);
            sb.Append('#');
            AppendPalette(sb, CultPalette);
            sb.Append('#');

            for (int i = 0; i < Frames.Count; i++)
            {
                ReplayFrame f = Frames[i];
                if (f == null || f.PoliticalRle == null || f.CultureRle == null) continue;
                if (i > 0) sb.Append(';');
                sb.Append(f.Year).Append('|')
                  .Append(San(f.Headline)).Append('|')
                  .Append(Convert.ToBase64String(f.PoliticalRle)).Append('|')
                  .Append(Convert.ToBase64String(f.CultureRle));
            }
            _loadedMap.custom_data.set(KeyReplayRle, sb.ToString());
        }

        /// <summary>Captures a single lightweight RLE frame of current Political &amp; Culture zone maps.</summary>
        public static void CaptureSnapshotNow(bool force = false)
        {
            CaptureSnapshot(force, null);
        }

        internal static void CaptureSnapshot(bool force, int? settlementYear)
        {
            if (IsReplaying) return;
            if (World.world == null || World.world.zone_calculator == null) return;
            ZoneCalculator zc = World.world.zone_calculator;
            if (zc.zones_total_x <= 0 || zc.zones_total_y <= 0) return;

            EnsureLoaded();
            int yr = settlementYear ?? Date.getCurrentYear();
            if (_loadedMap == null || SmoothLoader.isLoading() || yr < 0 ||
                yr < _lastCapturedYear || (!force && yr == _lastCapturedYear)) return;
            CK3InstitutionSystem.PublishPendingToponyms();

            int zw = zc.zones_total_x;
            int zh = zc.zones_total_y;
            if (_zw > 0 && (_zw != zw || _zh != zh))
            {
                // A resized world has a different coordinate system.
                ResetPalette();
            }
            _zw = zw;
            _zh = zh;
            _lastCapturedYear = yr;

            int total = zw * zh;
            if (_capturePolScratch == null || _capturePolScratch.Length != total)
                _capturePolScratch = new ushort[total];
            else
                Array.Clear(_capturePolScratch, 0, total);

            if (_captureCulScratch == null || _captureCulScratch.Length != total)
                _captureCulScratch = new ushort[total];
            else
                Array.Clear(_captureCulScratch, 0, total);

            ushort[] polRaw = _capturePolScratch;
            ushort[] culRaw = _captureCulScratch;
            int civRealms = 0;
            Kingdom topK = null;
            int topCities = -1;

            for (int zy = 0; zy < zh; zy++)
            {
                for (int zx = 0; zx < zw; zx++)
                {
                    TileZone z = zc.getZone(zx, zy);
                    if (z == null || z.city == null || !z.city.isAlive()) continue;
                    Kingdom k = z.city.kingdom;
                    if (k != null && k.isAlive() && k.isCiv() && !k.wild)
                    {
                        Kingdom topSov = CK3TributarySystem.GetTopSovereign(k) ?? k;
                        polRaw[zy * zw + zx] = GetOrAddPolEntry(topSov, yr);
                    }
                    Culture cult = z.city.getCulture();
                    if (cult != null && cult.isAlive())
                    {
                        culRaw[zy * zw + zx] = GetOrAddCultEntry(cult, yr);
                    }
                }
            }

            if (World.world.kingdoms != null && World.world.kingdoms.list != null)
            {
                List<Kingdom> ks = World.world.kingdoms.list;
                for (int i = 0; i < ks.Count; i++)
                {
                    Kingdom k = ks[i];
                    if (k == null || !k.isAlive() || !k.isCiv() || k.wild || k.countCities() <= 0) continue;
                    civRealms++;
                    if (k.countCities() > topCities) { topCities = k.countCities(); topK = k; }
                }
            }

            string headline = topK != null
                ? string.Format(CK3InstitutionSystem.L("第 {0} 年 · 存续 {1} 国 · 霸主：{2}（{3}城）", "Year {0} · {1} Realms · Leader: {2} ({3} cities)"), yr, civRealms, topK.name, topCities)
                : string.Format(CK3InstitutionSystem.L("第 {0} 年 · 天下初开（{1} 国）", "Year {0} · {1} Realms"), yr, civRealms);

            ReplayFrame frame = new ReplayFrame
            {
                Year = yr,
                Headline = headline,
                PoliticalRle = EncodeRle(polRaw),
                CultureRle = EncodeRle(culRaw)
            };

            // Replace same-year frame if forced, otherwise append
            if (Frames.Count > 0 && Frames[Frames.Count - 1].Year == yr)
            {
                Frames[Frames.Count - 1] = frame;
            }
            else
            {
                Frames.Add(frame);
            }

            // Thin older frames gracefully when exceeding MaxFrames (preserving frame 0 & newest!)
            if (Frames.Count > MaxFrames)
            {
                int removeIdx = 1 + ((Frames.Count / 4) % Math.Max(1, Frames.Count - 2));
                int removed = Frames[removeIdx].Year, successor = Frames[removeIdx + 1].Year;
                foreach (ReplayPaletteEntry entry in PolPalette) entry.History?.Forget(removed, successor);
                foreach (ReplayPaletteEntry entry in CultPalette) entry.History?.Forget(removed, successor);
                Frames.RemoveAt(removeIdx);
            }
        }

        public static bool StartReplay(int layer, out string msg)
        {
            msg = string.Empty;
            EnsureLoaded();
            if (Frames.Count == 0)
            {
                CaptureSnapshotNow(true);
            }
            if (Frames.Count == 0)
            {
                msg = CK3InstitutionSystem.L("当前世界暂无可回放的历史疆域快照。", "No replay frames available.");
                return false;
            }

            ReplayLayer = (layer == LayerCulture || layer == LayerEthnicity) ? layer : LayerPolitical;
            if (!IsReplaying)
            {
                _savedPausedBeforeReplay = Config.paused;
                Config.paused = true;
            }
            IsReplaying = true;
            IsPlaying = Frames.Count > 1;
            _playAccum = 0f;
            CurrentFrameIndex = 0;
            _decodedFrameIdx = -1;
            _decodedLayer = -1;

            EnsureDecodedCurrentFrame();
            CK3InstitutionSystem.SetCustomMode(CustomMapMode.Replay);
            RefreshVisuals();

            msg = string.Format(CK3InstitutionSystem.L("◆ 已开启疆域回放（共 {0} 帧：{1}–{2} 年）", "Replay started ({0} frames: Y{1}-Y{2})"),
                Frames.Count, MinReplayYear, MaxReplayYear);
            return true;
        }

        public static void StopReplay()
        {
            if (!IsReplaying) return;
            IsReplaying = false;
            IsPlaying = false;
            _playAccum = 0f;
            Config.paused = _savedPausedBeforeReplay;
            if (CK3InstitutionSystem.ActiveCustomMode == CustomMapMode.Replay)
            {
                CK3InstitutionSystem.SetCustomMode(CustomMapMode.None);
            }
            RefreshVisuals();
        }

        public static void EnsureReplayVisualActive()
        {
            if (!IsReplaying) return;
            EnsureLoaded();
            if (Frames.Count == 0) return;
            if (CK3InstitutionSystem.ActiveCustomMode != CustomMapMode.Replay)
            {
                Config.paused = true;
                CK3InstitutionSystem.SetCustomMode(CustomMapMode.Replay);
                EnsureDecodedCurrentFrame();
                RefreshVisuals();
            }
        }

        public static void SetPlaying(bool playing)
        {
            if (!IsReplaying) return;
            EnsureLoaded();
            if (Frames.Count == 0) return;
            if (playing)
            {
                if (CurrentFrameIndex >= Frames.Count - 1)
                {
                    CurrentFrameIndex = 0;
                    _decodedFrameIdx = -1;
                }
                _playAccum = 0f;
                EnsureReplayVisualActive();
                if (_decodedFrameIdx != CurrentFrameIndex || _decodedLayer != ReplayLayer)
                {
                    EnsureDecodedCurrentFrame();
                    RefreshVisuals();
                }
                IsPlaying = Frames.Count > 1;
            }
            else
            {
                IsPlaying = false;
            }
        }

        public static void SetReplayLayer(int layer)
        {
            if (!IsReplaying) return;
            int clamped = (layer == LayerCulture || layer == LayerEthnicity) ? layer : LayerPolitical;
            bool layerChanged = (ReplayLayer != clamped);
            ReplayLayer = clamped;
            bool detached = (CK3InstitutionSystem.ActiveCustomMode != CustomMapMode.Replay);
            if (detached)
            {
                EnsureReplayVisualActive();
            }
            if (layerChanged || detached || _decodedLayer != ReplayLayer)
            {
                _decodedLayer = -1;
                EnsureDecodedCurrentFrame();
                RefreshVisuals();
            }
        }

        public static void SetFrameIndex(int idx)
        {
            EnsureLoaded();
            if (Frames.Count == 0) return;
            int clamped = Mathf.Clamp(idx, 0, Frames.Count - 1);
            bool detached = IsReplaying && CK3InstitutionSystem.ActiveCustomMode != CustomMapMode.Replay;
            bool layerChanged = (_decodedLayer != ReplayLayer);
            if (!detached && clamped == CurrentFrameIndex && _decodedFrameIdx == clamped && !layerChanged) return;
            CurrentFrameIndex = clamped;
            if (detached)
            {
                Config.paused = true;
                CK3InstitutionSystem.SetCustomMode(CustomMapMode.Replay);
            }
            EnsureDecodedCurrentFrame();
            RefreshVisuals();
        }

        public static void StepFrame(int delta)
        {
            if (Frames.Count == 0) return;
            IsPlaying = false;
            SetFrameIndex(CurrentFrameIndex + delta);
        }

        public static void UpdateReplayTick(float unscaledDt)
        {
            if (!IsReplaying || !IsPlaying || Frames.Count <= 1) return;
            if (CK3InstitutionSystem.ActiveCustomMode != CustomMapMode.Replay)
            {
                EnsureReplayVisualActive();
            }
            float spd = Mathf.Clamp(PlaySpeed, 0.25f, 12f);
            _playAccum += unscaledDt * spd;
            if (_playAccum >= 1.0f)
            {
                int steps = Mathf.FloorToInt(_playAccum);
                _playAccum -= steps;
                int next = CurrentFrameIndex + steps;
                if (next >= Frames.Count)
                {
                    next = Frames.Count - 1;
                    IsPlaying = false;
                }
                SetFrameIndex(next);
            }
        }

        /// <summary>Pure O(1) zone resolver for PaperMapRenderer &amp; CK3MapNameRenderer during CustomMapMode.Replay!</summary>
        public static bool TryResolveReplayZone(TileZone z, out long ownerKey, out string name, out Color32 color)
        {
            ownerKey = 0L;
            name = string.Empty;
            color = new Color32(0, 0, 0, 0);
            if (!IsReplaying || z == null || _zw <= 0 || _zh <= 0) return false;

            if (_decodedBuffer == null || _decodedFrameIdx != CurrentFrameIndex || _decodedLayer != ReplayLayer)
            {
                EnsureDecodedCurrentFrame();
            }
            if (_decodedBuffer == null) return false;
            if (z.x < 0 || z.y < 0 || z.x >= _zw || z.y >= _zh) return false;

            int flat = z.y * _zw + z.x;
            if (flat < 0 || flat >= _decodedBuffer.Length) return false;
            ushort pIdx = _decodedBuffer[flat];
            if (pIdx == 0) return false;

            List<ReplayPaletteEntry> pal = (ReplayLayer == LayerCulture || ReplayLayer == LayerEthnicity) ? CultPalette : PolPalette;
            if (pIdx >= pal.Count) return false;
            ReplayPaletteEntry entry = pal[pIdx];
            if (entry == null) return false;

            ownerKey = ((long)pIdx << 5) | (long)CK3InstitutionSystem.KeyTypeReplay;
            if (ReplayLayer == LayerEthnicity)
            {
                ReplayPaletteEntry ethEntry;
                if (!EthReplayCache.TryGetValue(pIdx, out ethEntry))
                {
                    Culture liveCult = (entry.OrigId > 0L && World.world != null && World.world.cultures != null)
                        ? World.world.cultures.get(entry.OrigId)
                        : null;
                    int style = liveCult != null
                        ? CK3DynastySystem.GetOrAssignCultureNamingStyle(liveCult)
                        : (int)(Math.Abs(entry.OrigId) % 8L);
                    string ethName = liveCult != null
                        ? CK3DynastySystem.GetOrAssignEthnicityName(liveCult)
                        : (string.IsNullOrEmpty(entry.Name) ? (CK3DynastySystem.GetNamingStyleLabelZh(style) + "人") : (entry.Name.EndsWith("人", StringComparison.Ordinal) ? entry.Name : (entry.Name + "人")));
                    Color32 ethCol = CK3DynastySystem.GetEthnicityColor(entry.OrigId, style);
                    ethEntry = new ReplayPaletteEntry { OrigId = entry.OrigId, Name = ethName, Color = ethCol };
                    EthReplayCache[pIdx] = ethEntry;
                }
                name = ethEntry.Name;
                color = ethEntry.Color;
                return true;
            }
            name = entry.History == null ? entry.Name : entry.History.At(Frames[_decodedFrameIdx].Year, entry.Name);
            color = entry.Color;
            return true;
        }

        private static void EnsureDecodedCurrentFrame()
        {
            if (Frames.Count == 0 || _zw <= 0 || _zh <= 0) return;
            int idx = Mathf.Clamp(CurrentFrameIndex, 0, Frames.Count - 1);
            int total = _zw * _zh;
            if (_decodedBuffer == null || _decodedBuffer.Length != total)
                _decodedBuffer = new ushort[total];
            else
                Array.Clear(_decodedBuffer, 0, total);

            ReplayFrame f = Frames[idx];
            byte[] rle = (ReplayLayer == LayerCulture || ReplayLayer == LayerEthnicity) ? f.CultureRle : f.PoliticalRle;
            DecodeRle(rle, _decodedBuffer);
            _decodedFrameIdx = idx;
            _decodedLayer = ReplayLayer;
        }

        private static void RefreshVisuals()
        {
            CK3InstitutionSystem.NotifyExternalStateChanged();
            if (PaperMapRenderer.Instance != null) PaperMapRenderer.Instance.ForcePoliticalRefresh();
            if (CK3MapNameRenderer.Instance != null) CK3MapNameRenderer.Instance.MarkDirty();
        }

        private static ushort GetOrAddPolEntry(Kingdom k, int year)
        {
            ushort idx;
            if (PolIdToIdx.TryGetValue(k.id, out idx))
            {
                PolPalette[idx].Observe(k.name, year);
                return idx;
            }
            if (PolPalette.Count >= 65500) return 0;
            ColorAsset ca = k.getColor();
            Color32 col = ca != null ? ca.getColorMain32() : new Color32(180, 150, 90, 255);
            idx = (ushort)PolPalette.Count;
            PolPalette.Add(new ReplayPaletteEntry { OrigId = k.id, Name = k.name ?? ("#" + k.id), Color = col });
            PolIdToIdx[k.id] = idx;
            return idx;
        }

        private static ushort GetOrAddCultEntry(Culture c, int year)
        {
            ushort idx;
            if (CultIdToIdx.TryGetValue(c.id, out idx))
            {
                CultPalette[idx].Observe(c.name, year);
                return idx;
            }
            if (CultPalette.Count >= 65500) return 0;
            ColorAsset ca = c.getColor();
            Color32 col = ca != null ? ca.getColorMain32() : new Color32(140, 170, 160, 255);
            idx = (ushort)CultPalette.Count;
            CultPalette.Add(new ReplayPaletteEntry { OrigId = c.id, Name = c.name ?? ("#" + c.id), Color = col });
            CultIdToIdx[c.id] = idx;
            return idx;
        }

        private static byte[] EncodeRle(ushort[] raw)
        {
            _rleScratch.Clear();
            int total = raw.Length;
            int i = 0;
            while (i < total)
            {
                ushort v = raw[i];
                int run = 1;
                while (i + run < total && raw[i + run] == v && run < 65535) run++;
                _rleScratch.Add((byte)(v & 0xFF));
                _rleScratch.Add((byte)(v >> 8));
                _rleScratch.Add((byte)(run & 0xFF));
                _rleScratch.Add((byte)(run >> 8));
                i += run;
            }
            return _rleScratch.ToArray();
        }

        private static void DecodeRle(byte[] rle, ushort[] dst)
        {
            if (rle == null || dst == null) return;
            int pos = 0;
            int total = dst.Length;
            for (int i = 0; i + 3 < rle.Length && pos < total; i += 4)
            {
                ushort v = (ushort)(rle[i] | (rle[i + 1] << 8));
                int run = rle[i + 2] | (rle[i + 3] << 8);
                int end = Math.Min(total, pos + run);
                for (int p = pos; p < end; p++) dst[p] = v;
                pos = end;
            }
        }

        private static void AppendPalette(StringBuilder sb, List<ReplayPaletteEntry> pal)
        {
            for (int i = 1; i < pal.Count; i++)
            {
                ReplayPaletteEntry e = pal[i];
                if (i > 1) sb.Append(';');
                string hex = ColorUtility.ToHtmlStringRGB(e.Color);
                string safe = San(e.Name);
                sb.Append(e.OrigId).Append('|').Append(safe).Append('|').Append(hex);
                if (e.History?.Count > 0 || safe != e.Name) CK3ReplayNames.Append(sb, e.Name, e.History);
            }
        }

        private static void ParsePalette(string raw, List<ReplayPaletteEntry> pal, Dictionary<long, ushort> map)
        {
            if (string.IsNullOrEmpty(raw)) return;
            string[] items = raw.Split(';');
            for (int i = 0; i < items.Length; i++)
            {
                if (string.IsNullOrEmpty(items[i])) continue;
                string[] f = items[i].Split('|');
                if (f.Length < 3) continue;
                long oid;
                if (!long.TryParse(f[0], out oid)) continue;
                Color c;
                if (!ColorUtility.TryParseHtmlString("#" + f[2], out c)) c = new Color(0.7f, 0.6f, 0.4f, 1f);
                if (pal.Count >= 65500) break;
                ushort idx = (ushort)pal.Count;
                var entry = new ReplayPaletteEntry { OrigId = oid, Name = f[1], Color = (Color32)c };
                if (f.Length > 3) entry.History = CK3ReplayNames.Read(f[3], MaxFrames, ref entry.Name);
                pal.Add(entry);
                map[oid] = idx;
            }
        }

        private static string San(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace("#", " ").Replace(";", " ").Replace("|", " ").Trim();
        }
    }

    /// <summary>
    /// 独立轻量化「历史疆域回放」底部浮动控制条：
    /// 平时完全隐藏（零开销、零入侵原版 WorldBox UI）；
    /// 仅当 CK3MapReplaySystem.IsReplaying == true 时浮现在原版底栏上方，提供播放/暂停、逐帧步进、年份滑条、1x–8x 调速、政治/文化图层切换与 Esc 退出。
    /// </summary>
    public class CK3MapReplayBarUI : MonoBehaviour
    {
        public static CK3MapReplayBarUI Instance { get; private set; }

        private static readonly float[] SpeedPresets = { 1.0f, 2.0f, 4.0f, 8.0f };
        private static readonly string[] SpeedLabels = { "1x", "2x", "4x", "8x" };

        private Canvas _canvas;
        private CanvasScaler _scaler;
        private GameObject _root;
        private RectTransform _barRect;
        private Text _playBtnText;
        private Text _yearText;
        private Text _layerText;
        private Text _headlineText;
        private Slider _slider;
        private readonly Image[] _speedBgs = new Image[4];
        private readonly Text[] _speedTexts = new Text[4];

        private bool _suppressSlider;
        private int _lastScreenH;
        private int _lastFrame = -1;
        private int _lastCount = -1;
        private bool _lastPlaying;
        private int _lastLayer = -1;
        private float _lastSpeed = -1f;
        private bool _lastBottomCollapsed;
        private CustomMapMode _lastActiveCustomMode = CustomMapMode.None;

        public static bool IsPointerOverUI()
        {
            if (Instance == null || !CK3MapReplaySystem.IsReplaying) return false;
            if (Instance._barRect == null || !Instance._barRect.gameObject.activeInHierarchy) return false;
            return RectTransformUtility.RectangleContainsScreenPoint(Instance._barRect, Input.mousePosition, null);
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            BuildBar();
            if (_root != null) _root.SetActive(false);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (_canvas != null)
            {
                Destroy(_canvas.gameObject);
                _canvas = null;
            }
        }

        private void Update()
        {
            if (_root == null) return;
            bool active = CK3MapReplaySystem.IsReplaying && TabletopConfig.Enabled && !CK3NativeEngine.IsActive && !SmoothLoader.isLoading();
            if (_root.activeSelf != active)
            {
                _root.SetActive(active);
                if (active)
                {
                    _lastFrame = -1;
                    _lastCount = -1;
                    UpdateLayoutAndPosition(force: true);
                    RefreshControls();
                }
            }
            if (!active) return;

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                CK3MapReplaySystem.StopReplay();
                return;
            }
            if (Input.GetKeyDown(KeyCode.Space))
            {
                bool detached = CK3InstitutionSystem.ActiveCustomMode != CustomMapMode.Replay;
                CK3MapReplaySystem.SetPlaying(detached ? true : !CK3MapReplaySystem.IsPlaying);
                RefreshControls();
            }
            else if (Input.GetKeyDown(KeyCode.LeftArrow))
            {
                CK3MapReplaySystem.StepFrame(-1);
                RefreshControls();
            }
            else if (Input.GetKeyDown(KeyCode.RightArrow))
            {
                CK3MapReplaySystem.StepFrame(1);
                RefreshControls();
            }

            UpdateLayoutAndPosition(force: false);

            if (_lastFrame != CK3MapReplaySystem.CurrentFrameIndex ||
                _lastCount != CK3MapReplaySystem.FrameCount ||
                _lastPlaying != CK3MapReplaySystem.IsPlaying ||
                _lastLayer != CK3MapReplaySystem.ReplayLayer ||
                _lastActiveCustomMode != CK3InstitutionSystem.ActiveCustomMode ||
                !Mathf.Approximately(_lastSpeed, CK3MapReplaySystem.PlaySpeed))
            {
                RefreshControls();
            }
        }

        private void UpdateLayoutAndPosition(bool force)
        {
            bool collapsed = VanillaTabToggleController.ShouldCollapseVanillaBottomBar();
            if (!force && Screen.height == _lastScreenH && collapsed == _lastBottomCollapsed) return;
            _lastScreenH = Screen.height;
            _lastBottomCollapsed = collapsed;

            float sc = Mathf.Clamp(Screen.height / 1080f, 0.85f, 1.35f);
            if (_scaler != null) _scaler.scaleFactor = sc;

            if (_barRect != null)
            {
                float bottomGuiY = VanillaTabToggleController.GetVanillaBottomBarTopGuiY();
                float bottomMarginScreen = Mathf.Max(42f, Screen.height - bottomGuiY + 10f);
                float canvasW = Screen.width / sc;
                float barW = Mathf.Clamp(canvasW - 40f, 640f, 880f);
                _barRect.sizeDelta = new Vector2(barW, 74f);
                _barRect.anchoredPosition = new Vector2(0f, bottomMarginScreen / sc);
            }
        }

        private void RefreshControls()
        {
            int count = Math.Max(1, CK3MapReplaySystem.FrameCount);
            int cur = Mathf.Clamp(CK3MapReplaySystem.CurrentFrameIndex, 0, count - 1);
            _lastFrame = cur;
            _lastCount = count;
            _lastPlaying = CK3MapReplaySystem.IsPlaying;
            _lastLayer = CK3MapReplaySystem.ReplayLayer;
            _lastSpeed = CK3MapReplaySystem.PlaySpeed;
            _lastActiveCustomMode = CK3InstitutionSystem.ActiveCustomMode;
            bool detached = _lastActiveCustomMode != CustomMapMode.Replay;

            if (_playBtnText != null) _playBtnText.text = detached ? "继续回放" : (CK3MapReplaySystem.IsPlaying ? "暂停" : "播放");
            if (_yearText != null) _yearText.text = string.Format("第 {0} 年", CK3MapReplaySystem.CurrentReplayYear);
            if (_layerText != null)
            {
                _layerText.text = CK3MapReplaySystem.ReplayLayer == CK3MapReplaySystem.LayerCulture
                    ? "图层：文化"
                    : (CK3MapReplaySystem.ReplayLayer == CK3MapReplaySystem.LayerEthnicity ? "图层：民族" : "图层：政区");
            }
            if (_headlineText != null)
            {
                _headlineText.text = detached
                    ? "当前查看实况图层 · 点「继续回放」或拖动时间轴恢复回放"
                    : string.Format("{0}   ({1}/{2} 帧 · Space 播放/暂停 · 方向键步进 · Esc 退出)",
                        CK3MapReplaySystem.CurrentFrameHeadline, cur + 1, count);
            }

            if (_slider != null)
            {
                _suppressSlider = true;
                _slider.minValue = 0f;
                _slider.maxValue = Math.Max(1, count - 1);
                _slider.value = cur;
                _suppressSlider = false;
            }

            for (int i = 0; i < SpeedPresets.Length; i++)
            {
                bool on = Mathf.Abs(CK3MapReplaySystem.PlaySpeed - SpeedPresets[i]) < 0.35f;
                if (_speedBgs[i] != null) _speedBgs[i].color = on ? new Color(0.24f, 0.20f, 0.10f, 0.98f) : CK3WanguoTheme.ColPanel2;
                if (_speedTexts[i] != null) _speedTexts[i].color = on ? CK3WanguoTheme.ColGold : CK3WanguoTheme.ColFg;
            }
        }

        private void BuildBar()
        {
            CK3WanguoTheme.EnsureTextures();

            GameObject cvGo = new GameObject("CK3MapReplayBarCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            cvGo.transform.SetParent(transform, false);
            _canvas = cvGo.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 22;
            _canvas.referencePixelsPerUnit = 1f;

            _scaler = cvGo.GetComponent<CanvasScaler>();
            _scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            _scaler.referencePixelsPerUnit = 1f;

            _root = new GameObject("ReplayBarRoot", typeof(RectTransform));
            _root.transform.SetParent(cvGo.transform, false);
            RectTransform rRt = _root.GetComponent<RectTransform>();
            rRt.anchorMin = Vector2.zero;
            rRt.anchorMax = Vector2.one;
            rRt.offsetMin = Vector2.zero;
            rRt.offsetMax = Vector2.zero;

            GameObject barGo = new GameObject("ReplayBar", typeof(RectTransform), typeof(Image), typeof(Outline), typeof(VerticalLayoutGroup));
            barGo.transform.SetParent(_root.transform, false);
            _barRect = barGo.GetComponent<RectTransform>();
            _barRect.anchorMin = new Vector2(0.5f, 0f);
            _barRect.anchorMax = new Vector2(0.5f, 0f);
            _barRect.pivot = new Vector2(0.5f, 0f);
            _barRect.sizeDelta = new Vector2(860f, 74f);
            _barRect.anchoredPosition = new Vector2(0f, 52f);

            Image bg = barGo.GetComponent<Image>();
            bg.sprite = CK3WanguoTheme.SpriteWhite;
            bg.color = new Color(CK3WanguoTheme.ColBgDeep.r, CK3WanguoTheme.ColBgDeep.g, CK3WanguoTheme.ColBgDeep.b, 0.96f);
            bg.raycastTarget = true;

            Outline ol = barGo.GetComponent<Outline>();
            ol.effectColor = CK3WanguoTheme.ColGold;
            ol.effectDistance = new Vector2(1.5f, -1.5f);

            VerticalLayoutGroup vlg = barGo.GetComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(12, 12, 7, 6);
            vlg.spacing = 4f;
            vlg.childAlignment = TextAnchor.UpperLeft;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            // Row 1: Play/Pause + Step + Year Slider + Year Label + 1x..8x + Layer + Stop
            GameObject row1Go = new GameObject("ControlsRow", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            row1Go.transform.SetParent(barGo.transform, false);
            LayoutElement r1Le = row1Go.GetComponent<LayoutElement>();
            r1Le.minHeight = 32f; r1Le.preferredHeight = 32f; r1Le.flexibleHeight = 0f;
            HorizontalLayoutGroup r1Hlg = row1Go.GetComponent<HorizontalLayoutGroup>();
            r1Hlg.spacing = 6f;
            r1Hlg.childAlignment = TextAnchor.MiddleLeft;
            r1Hlg.childControlWidth = true;
            r1Hlg.childControlHeight = true;
            r1Hlg.childForceExpandWidth = false;
            r1Hlg.childForceExpandHeight = false;

            _playBtnText = CreateBarBtn(row1Go.transform, "暂停", 68f, 28f, true, false, () =>
            {
                bool detached = CK3InstitutionSystem.ActiveCustomMode != CustomMapMode.Replay;
                CK3MapReplaySystem.SetPlaying(detached ? true : !CK3MapReplaySystem.IsPlaying);
                RefreshControls();
            });
            CreateBarBtn(row1Go.transform, "◀", 28f, 28f, false, false, () => { CK3MapReplaySystem.StepFrame(-1); RefreshControls(); });
            CreateBarBtn(row1Go.transform, "▶", 28f, 28f, false, false, () => { CK3MapReplaySystem.StepFrame(1); RefreshControls(); });

            _slider = CreateBarSlider(row1Go.transform);
            _slider.onValueChanged.AddListener((val) =>
            {
                if (_suppressSlider) return;
                CK3MapReplaySystem.IsPlaying = false;
                CK3MapReplaySystem.SetFrameIndex(Mathf.RoundToInt(val));
                RefreshControls();
            });

            _yearText = CreateBarText(row1Go.transform, "第 1 年", 78f, 14, CK3WanguoTheme.ColGold, TextAnchor.MiddleCenter, bold: true);

            for (int i = 0; i < SpeedPresets.Length; i++)
            {
                int idx = i;
                GameObject sGo;
                _speedTexts[i] = CreateBarBtnWithGo(row1Go.transform, SpeedLabels[i], 34f, 26f, false, false, () =>
                {
                    CK3MapReplaySystem.PlaySpeed = SpeedPresets[idx];
                    RefreshControls();
                }, out sGo);
                _speedBgs[i] = sGo.GetComponent<Image>();
            }

            _layerText = CreateBarBtn(row1Go.transform, "图层：政区", 78f, 28f, false, false, () =>
            {
                CK3MapReplaySystem.SetReplayLayer((CK3MapReplaySystem.ReplayLayer + 1) % 3);
                RefreshControls();
            });

            CreateBarBtn(row1Go.transform, "结束回放", 74f, 28f, false, true, () => CK3MapReplaySystem.StopReplay());

            // Row 2: Live frame headline
            _headlineText = CreateBarText(barGo.transform, string.Empty, 0f, 11, CK3WanguoTheme.ColMuted, TextAnchor.MiddleCenter, bold: false);
            LayoutElement hLe = _headlineText.GetComponent<LayoutElement>();
            hLe.minHeight = 20f; hLe.preferredHeight = 20f; hLe.flexibleHeight = 0f;
        }

        private static Text CreateBarText(Transform parent, string text, float width, int size, Color col, TextAnchor align, bool bold)
        {
            GameObject go = new GameObject("Lbl", typeof(RectTransform), typeof(Text), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            Text t = go.GetComponent<Text>();
            t.font = bold ? CK3WanguoTheme.ResolveDisplayFont() : CK3WanguoTheme.ResolveUiFont();
            t.text = text;
            t.fontSize = size;
            t.color = col;
            t.alignment = align;
            t.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            t.raycastTarget = false;
            LayoutElement le = go.GetComponent<LayoutElement>();
            if (width > 0f) { le.minWidth = width; le.preferredWidth = width; }
            else { le.flexibleWidth = 1f; }
            le.minHeight = 22f; le.preferredHeight = 24f; le.flexibleHeight = 0f;
            return t;
        }

        private static Text CreateBarBtn(Transform parent, string label, float w, float h, bool accent, bool danger, UnityEngine.Events.UnityAction onClick)
        {
            GameObject unused;
            return CreateBarBtnWithGo(parent, label, w, h, accent, danger, onClick, out unused);
        }

        private static Text CreateBarBtnWithGo(Transform parent, string label, float w, float h, bool accent, bool danger, UnityEngine.Events.UnityAction onClick, out GameObject go)
        {
            go = new GameObject("Btn", typeof(RectTransform), typeof(Image), typeof(Outline), typeof(Button), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            Image bg = go.GetComponent<Image>();
            bg.sprite = CK3WanguoTheme.SpriteWhite;
            bg.color = danger ? new Color(0.32f, 0.10f, 0.10f, 0.96f) : (accent ? new Color(0.24f, 0.20f, 0.10f, 0.98f) : CK3WanguoTheme.ColPanel2);
            Outline ol = go.GetComponent<Outline>();
            ol.effectColor = danger ? CK3WanguoTheme.ColWarRed : (accent ? CK3WanguoTheme.ColGold : CK3WanguoTheme.ColLineBrass);
            ol.effectDistance = new Vector2(1f, -1f);
            Button btn = go.GetComponent<Button>();
            btn.targetGraphic = bg;
            btn.onClick.AddListener(onClick);
            LayoutElement le = go.GetComponent<LayoutElement>();
            le.minWidth = w; le.preferredWidth = w; le.minHeight = h; le.preferredHeight = h; le.flexibleWidth = 0f; le.flexibleHeight = 0f;

            GameObject tGo = new GameObject("Txt", typeof(RectTransform), typeof(Text));
            tGo.transform.SetParent(go.transform, false);
            RectTransform tRt = tGo.GetComponent<RectTransform>();
            tRt.anchorMin = Vector2.zero; tRt.anchorMax = Vector2.one;
            tRt.offsetMin = new Vector2(2f, 1f); tRt.offsetMax = new Vector2(-2f, -1f);
            Text txt = tGo.GetComponent<Text>();
            txt.font = CK3WanguoTheme.ResolveUiFont();
            txt.text = label;
            txt.fontSize = 12;
            txt.fontStyle = FontStyle.Bold;
            txt.color = danger ? new Color(1f, 0.85f, 0.80f, 1f) : (accent ? CK3WanguoTheme.ColGold : CK3WanguoTheme.ColFg);
            txt.alignment = TextAnchor.MiddleCenter;
            txt.raycastTarget = false;
            return txt;
        }

        private static Slider CreateBarSlider(Transform parent)
        {
            GameObject sGo = new GameObject("YearSlider", typeof(RectTransform), typeof(Slider), typeof(LayoutElement));
            sGo.transform.SetParent(parent, false);
            LayoutElement le = sGo.GetComponent<LayoutElement>();
            le.flexibleWidth = 1f; le.minWidth = 140f; le.minHeight = 22f; le.preferredHeight = 22f; le.flexibleHeight = 0f;

            GameObject bgGo = new GameObject("Bg", typeof(RectTransform), typeof(Image));
            bgGo.transform.SetParent(sGo.transform, false);
            RectTransform bgRt = bgGo.GetComponent<RectTransform>();
            bgRt.anchorMin = new Vector2(0f, 0.5f); bgRt.anchorMax = new Vector2(1f, 0.5f);
            bgRt.sizeDelta = new Vector2(0f, 6f);
            Image bgImg = bgGo.GetComponent<Image>();
            bgImg.sprite = CK3WanguoTheme.SpriteWhite;
            bgImg.color = new Color(0.14f, 0.21f, 0.22f, 1f);

            GameObject fillArea = new GameObject("FillArea", typeof(RectTransform));
            fillArea.transform.SetParent(sGo.transform, false);
            RectTransform faRt = fillArea.GetComponent<RectTransform>();
            faRt.anchorMin = new Vector2(0f, 0.5f); faRt.anchorMax = new Vector2(1f, 0.5f);
            faRt.sizeDelta = new Vector2(-10f, 6f);

            GameObject fillGo = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            fillGo.transform.SetParent(fillArea.transform, false);
            RectTransform fRt = fillGo.GetComponent<RectTransform>();
            fRt.anchorMin = Vector2.zero; fRt.anchorMax = Vector2.one; fRt.sizeDelta = Vector2.zero;
            Image fImg = fillGo.GetComponent<Image>();
            fImg.sprite = CK3WanguoTheme.SpriteWhite;
            fImg.color = CK3WanguoTheme.ColGold;

            GameObject handleArea = new GameObject("HandleArea", typeof(RectTransform));
            handleArea.transform.SetParent(sGo.transform, false);
            RectTransform haRt = handleArea.GetComponent<RectTransform>();
            haRt.anchorMin = Vector2.zero; haRt.anchorMax = Vector2.one; haRt.sizeDelta = new Vector2(-10f, 0f);

            GameObject handleGo = new GameObject("Handle", typeof(RectTransform), typeof(Image), typeof(Outline));
            handleGo.transform.SetParent(handleArea.transform, false);
            RectTransform hRt = handleGo.GetComponent<RectTransform>();
            hRt.sizeDelta = new Vector2(12f, 20f);
            Image hImg = handleGo.GetComponent<Image>();
            hImg.sprite = CK3WanguoTheme.SpriteWhite;
            hImg.color = CK3WanguoTheme.ColGold;
            Outline hOl = handleGo.GetComponent<Outline>();
            hOl.effectColor = CK3WanguoTheme.ColBgDeep;
            hOl.effectDistance = new Vector2(1f, -1f);

            Slider sl = sGo.GetComponent<Slider>();
            sl.fillRect = fRt;
            sl.handleRect = hRt;
            sl.targetGraphic = hImg;
            sl.wholeNumbers = true;
            sl.direction = Slider.Direction.LeftToRight;
            return sl;
        }
    }
}
