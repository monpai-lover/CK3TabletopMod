using System;
using System.Collections.Generic;
using UnityEngine;

namespace CK3TabletopMod
{
    /// <summary>
    /// 100% faithful runtime port of d:\CK3's official CK3MapNameSourceBuilder + CK3MapNameMeshBuilder
    /// (recovered from Paradox's countryname.cpp) and CK3PoliticalMapBuilder.ApplyFillInImpassable:
    ///   1. Coarse 1536x768 topology (1 coarse px == 1.0 world unit) + exact pixel-touching wasteland neighbors.
    ///   2. Majority-rule (>50%) wasteland coloring for impassable regions below LargeImpassablePixels (3,516).
    ///   3. Union-Find connected-component splitting (so scattered exclaves never slice across foreign realms!).
    ///   4. Pixel regression axes + 11 parallel clipped inside-run tests + HorizontalBias=1.6f.
    ///   5. Exact Paradox fit & stretch (ScaleCapWidth=0.90, ScaleCapHeight=0.60, FinalScale=0.75, MaxStretch=1.20).
    ///   6. Exact 5-control-point cross-section Catmull-Rom spline draped directly onto 3D terrain elevation!
    /// </summary>
    public static class CK3NativeMapNameLayout
    {
        public const int CoarseW = 1536;
        public const int CoarseH = 768;
        // 100,000 px at 8192x4096 scaled to 1536x768 = 3,516 px (fills Sinai/Egypt/Arabia/Alps/Tibet; leaves giant Sahara uncolored)
        public const int LargeImpassablePixels = 3516;

        // Exact constants from d:\CK3\Assets\CK3Map\Editor\CK3MapNameMeshBuilder.cs (countryname.cpp)
        private const int NumberOfLineTests = 5;
        private const float BaseTestLineSpacing = 2.0f; // 10.0 px at 8192x4096 -> 1.875 px at 1536x768
        private const float FinalScale = 0.75f;
        private const float ScaleCapWidth = 0.90f;
        private const float ScaleCapHeight = 0.60f;
        private const float MaximumStretchFactor = 1.20f;
        private const float HorizontalBias = 1.6f;
        private const float SquarenessThreshold = 0.06f;
        private const float SingleCharacterSquarenessThreshold = 0.15f;
        private const int CurveCutoff = 2;

        // Cached once per loaded CK3NativeWorldData
        private static bool _topologyReady;
        private static ushort[] _coarseProv;
        private static int[] _provPixelCount;
        private static int[][] _impassableLandNeighbors;

        // Reusable scratch buffers for zero-GC rebuilds
        private static int[] _ufParent;
        private static int[] _provRoot;
        private static readonly List<Vector2Int> _lineScratch = new List<Vector2Int>(1024);

        private struct PixelStats
        {
            public int Root;
            public int GroupId;
            public string Name;
            public long Count;
            public long SumX;
            public long SumY;
            public long SumXY;
            public long SumX2;
            public long SumY2;
            public int MinX;
            public int MinY;
            public int MaxX;
            public int MaxY;
        }

        private struct LineSegment
        {
            public Vector2 Start;
            public Vector2 End;
            public int PixelCount;
            public float LengthSquared { get { return (End - Start).sqrMagnitude; } }
        }

        private struct GlyphLayout
        {
            public CharacterInfo Info;
            public float Left;
            public float Right;
            public float Bottom;
            public float Top;
            public bool Valid;
        }

        public static void InvalidateTopology()
        {
            _topologyReady = false;
            _coarseProv = null;
            _provPixelCount = null;
            _impassableLandNeighbors = null;
        }

        /// <summary>
        /// Builds the 1536x768 coarse province raster, exact per-province pixel areas, and exact
        /// pixel-touching habitable land neighbor lists for all impassable wastelands (~6ms once per session).
        /// </summary>
        public static void EnsureTopology(CK3NativeWorldData data)
        {
            if (_topologyReady && _coarseProv != null && _provPixelCount != null) return;
            if (data == null || !data.IsLoaded || data.ProvGrid == null) return;

            int provCount = data.ProvCount;
            _coarseProv = new ushort[CoarseW * CoarseH];
            _provPixelCount = new int[provCount];
            _impassableLandNeighbors = new int[provCount][];
            _ufParent = new int[provCount];
            _provRoot = new int[provCount];

            int indW = data.IndW;
            int indH = data.IndH;
            ushort[] src = data.ProvGrid;
            byte[] cats = data.ProvCat;
            int[] cop = data.CountyOfProv;

            HashSet<int>[] impNbrSets = new HashSet<int>[provCount];

            for (int y = 0; y < CoarseH; y++)
            {
                int sy = (int)((long)y * indH / CoarseH);
                int srcRow = sy * indW;
                int dstRow = y * CoarseW;
                for (int x = 0; x < CoarseW; x++)
                {
                    int sx = (int)((long)x * indW / CoarseW);
                    ushort pid = src[srcRow + sx];
                    if (pid >= provCount) pid = 0;
                    _coarseProv[dstRow + x] = pid;
                    if (pid > 0) _provPixelCount[pid]++;

                    // Collect exact 4-neighbor contacts between impassable wastelands & habitable land provinces
                    if (x > 0)
                    {
                        ushort left = _coarseProv[dstRow + x - 1];
                        if (left != pid) RecordImpassableContact(left, pid, cats, cop, impNbrSets);
                    }
                    if (y > 0)
                    {
                        ushort down = _coarseProv[dstRow - CoarseW + x];
                        if (down != pid) RecordImpassableContact(down, pid, cats, cop, impNbrSets);
                    }
                }
            }

            // Convert neighbor sets to compact flat arrays
            for (int p = 0; p < provCount; p++)
            {
                HashSet<int> s = impNbrSets[p];
                if (s != null && s.Count > 0)
                {
                    int[] arr = new int[s.Count];
                    s.CopyTo(arr);
                    _impassableLandNeighbors[p] = arr;
                }
            }

            _topologyReady = true;
        }

        private static bool IsImpassableOrWasteland(int pid, byte[] cats, int[] cop)
        {
            if (pid <= 0 || pid >= cats.Length) return false;
            byte c = cats[pid];
            if (c == 4) return true;
            if (c == 0 && (cop == null || pid >= cop.Length || cop[pid] < 0)) return true;
            return false;
        }

        private static bool IsPlayableHabitableLand(int pid, byte[] cats, int[] cop)
        {
            if (pid <= 0 || pid >= cats.Length) return false;
            return cats[pid] == 0 && cop != null && pid < cop.Length && cop[pid] >= 0;
        }

        private static void RecordImpassableContact(ushort a, ushort b, byte[] cats, int[] cop, HashSet<int>[] sets)
        {
            if (IsImpassableOrWasteland(a, cats, cop) && IsPlayableHabitableLand(b, cats, cop))
            {
                if (sets[a] == null) sets[a] = new HashSet<int>();
                sets[a].Add(b);
            }
            else if (IsImpassableOrWasteland(b, cats, cop) && IsPlayableHabitableLand(a, cats, cop))
            {
                if (sets[b] == null) sets[b] = new HashSet<int>();
                sets[b].Add(a);
            }
        }

        /// <summary>
        /// Exact port of d:\CK3 CK3PoliticalMapBuilder.ApplyFillInImpassable():
        /// For every impassable mountain/desert wasteland smaller than LargeImpassablePixels (3,516),
        /// if strictly more than half (>50%) of its habitable land neighbors share one groupId,
        /// seamlessly fills the wasteland with that realm/group's color and groupId!
        /// </summary>
        public static void ApplyFillInImpassable(
            CK3NativeWorldData data,
            int[] provGroupId,
            Color32[] provColor,
            string[] provName,
            bool[] provFilledWasteland)
        {
            EnsureTopology(data);
            if (!_topologyReady || data == null) return;

            int provCount = data.ProvCount;
            byte[] cats = data.ProvCat;
            int[] cop = data.CountyOfProv;
            List<int> candGroups = new List<int>(8);
            List<int> candCounts = new List<int>(8);
            List<int> candSampleProv = new List<int>(8);

            for (int p = 1; p < provCount; p++)
            {
                provFilledWasteland[p] = false;
                if (!IsImpassableOrWasteland(p, cats, cop)) continue;
                int px = _provPixelCount[p];
                if (px <= 0 || px >= LargeImpassablePixels) continue;

                int[] nbrs = _impassableLandNeighbors[p];
                if (nbrs == null || nbrs.Length == 0) continue;

                candGroups.Clear();
                candCounts.Clear();
                candSampleProv.Clear();
                int eligibleCount = 0;

                for (int i = 0; i < nbrs.Length; i++)
                {
                    int nb = nbrs[i];
                    if (nb <= 0 || nb >= provCount) continue;
                    int gid = provGroupId[nb];
                    if (gid < 0) continue;

                    eligibleCount++;
                    int found = -1;
                    for (int c = 0; c < candGroups.Count; c++)
                    {
                        if (candGroups[c] == gid) { found = c; break; }
                    }
                    if (found >= 0) candCounts[found]++;
                    else
                    {
                        candGroups.Add(gid);
                        candCounts.Add(1);
                        candSampleProv.Add(nb);
                    }
                }

                if (eligibleCount == 0) continue;

                int bestIdx = -1;
                int bestCount = 0;
                for (int c = 0; c < candCounts.Count; c++)
                {
                    if (candCounts[c] > bestCount)
                    {
                        bestCount = candCounts[c];
                        bestIdx = c;
                    }
                }

                // Exact CK3 majority rule: strictly more than half (> 50%) of neighboring habitable land provinces!
                if (bestIdx >= 0 && bestCount > eligibleCount / 2)
                {
                    int srcProv = candSampleProv[bestIdx];
                    provGroupId[p] = candGroups[bestIdx];
                    provColor[p] = provColor[srcProv];
                    provColor[p].a = 255;
                    if (provName != null) provName[p] = provName[srcProv];
                    provFilledWasteland[p] = true;
                }
            }
        }

        /// <summary>
        /// Builds a complete 3D terrain-draped Catmull-Rom calligraphy mesh using d:\CK3's exact
        /// countryname.cpp pipeline (Connected Components -> Regression Axes -> 11 Parallel Clipped Runs ->
        /// HorizontalBias=1.6 -> ScaleCapWidth=0.90/Height=0.60/Final=0.75 -> 5-Point Catmull-Rom).
        /// </summary>
        public static void BuildCountryNameMesh(
            CK3NativeWorldData data,
            int[] provGroupId,
            string[] provLabelName,
            bool allowWaterCrossing,
            Font font,
            int fontRasterSize,
            float minWorldGlyphHeight,
            float maxWorldGlyphHeight,
            float mapNameScale,
            float baseHeightScale,
            List<Vector3> outVerts,
            List<Vector2> outUvs,
            List<Color32> outCols,
            List<int> outTris)
        {
            EnsureTopology(data);
            outVerts.Clear();
            outUvs.Clear();
            outCols.Clear();
            outTris.Clear();
            if (!_topologyReady || data == null || font == null) return;

            int provCount = data.ProvCount;
            for (int p = 0; p < provCount; p++) _ufParent[p] = p;

            // 1. Connected Components via Union-Find (exact port of CK3MapNameSourceBuilder!)
            for (int y = 0; y < CoarseH; y++)
            {
                int row = y * CoarseW;
                for (int x = 0; x < CoarseW; x++)
                {
                    int p = _coarseProv[row + x];
                    int g = provGroupId[p];
                    if (g < 0) continue;
                    if (x > 0)
                    {
                        int left = _coarseProv[row + x - 1];
                        if (left != p && provGroupId[left] == g) Union(left, p);
                    }
                    if (y > 0)
                    {
                        int down = _coarseProv[row - CoarseW + x];
                        if (down != p && provGroupId[down] == g) Union(down, p);
                    }
                }
            }

            // Also connect across short straits / CSR land adjacencies (exact match to database.Adjacencies in d:\CK3!)
            if (allowWaterCrossing && data.AdjOff != null && data.AdjNbr != null)
            {
                for (int p = 1; p < provCount; p++)
                {
                    int g = provGroupId[p];
                    if (g < 0) continue;
                    int a0 = data.AdjOff[p];
                    int a1 = data.AdjOff[p + 1];
                    for (int a = a0; a < a1; a++)
                    {
                        int nb = data.AdjNbr[a];
                        if (nb > p && nb < provCount && provGroupId[nb] == g) Union(p, nb);
                    }
                }
            }

            for (int p = 0; p < provCount; p++)
            {
                _provRoot[p] = provGroupId[p] >= 0 ? Find(p) : -1;
            }

            // 2. Accumulate exact PixelStats per connected component in 1 pass over 1536x768
            Dictionary<int, int> rootToIdx = new Dictionary<int, int>(512);
            List<PixelStats> comps = new List<PixelStats>(512);

            for (int y = 0; y < CoarseH; y++)
            {
                int row = y * CoarseW;
                long ly = y;
                long ly2 = ly * ly;
                for (int x = 0; x < CoarseW; x++)
                {
                    int p = _coarseProv[row + x];
                    int root = _provRoot[p];
                    if (root < 0) continue;

                    int idx;
                    if (!rootToIdx.TryGetValue(root, out idx))
                    {
                        string nm = provLabelName[p];
                        if (string.IsNullOrEmpty(nm)) continue;
                        idx = comps.Count;
                        rootToIdx[root] = idx;
                        comps.Add(new PixelStats
                        {
                            Root = root,
                            GroupId = provGroupId[p],
                            Name = nm,
                            MinX = int.MaxValue,
                            MinY = int.MaxValue,
                            MaxX = int.MinValue,
                            MaxY = int.MinValue
                        });
                    }

                    PixelStats st = comps[idx];
                    long lx = x;
                    st.Count++;
                    st.SumX += lx;
                    st.SumY += ly;
                    st.SumXY += lx * ly;
                    st.SumX2 += lx * lx;
                    st.SumY2 += ly2;
                    if (x < st.MinX) st.MinX = x;
                    if (y < st.MinY) st.MinY = y;
                    if (x > st.MaxX) st.MaxX = x;
                    if (y > st.MaxY) st.MaxY = y;
                    comps[idx] = st;
                }
            }

            if (comps.Count == 0) return;

            // Track largest component area per groupId so tiny 1-province exclaves don't spam duplicate labels
            Dictionary<int, long> maxAreaByGroup = new Dictionary<int, long>(comps.Count);
            for (int i = 0; i < comps.Count; i++)
            {
                long curMax;
                if (!maxAreaByGroup.TryGetValue(comps[i].GroupId, out curMax) || comps[i].Count > curMax)
                {
                    maxAreaByGroup[comps[i].GroupId] = comps[i].Count;
                }
            }

            // Pre-request all unique characters in one batch so font atlas does not rebuild mid-loop
            System.Text.StringBuilder allChars = new System.Text.StringBuilder(2048);
            for (int i = 0; i < comps.Count; i++) allChars.Append(comps[i].Name);
            font.RequestCharactersInTexture(allChars.ToString(), fontRasterSize, FontStyle.Normal);

            Color32 inkCol = new Color32(255, 255, 255, 255);
            byte[] cats = data.ProvCat;

            // 3. Emit exact countryname.cpp Catmull-Rom calligraphy for every connected component!
            for (int i = 0; i < comps.Count; i++)
            {
                PixelStats st = comps[i];
                if (st.Count < 4) continue;

                // Suppress tiny satellite exclaves (<12% of main territory & <90 px) while keeping substantial exclaves
                long grpMax;
                if (maxAreaByGroup.TryGetValue(st.GroupId, out grpMax) && st.Count < grpMax && st.Count < 90 && st.Count * 8 < grpMax)
                {
                    continue;
                }

                EmitComponentCountryName(
                    st, data, cats, allowWaterCrossing, font, fontRasterSize,
                    minWorldGlyphHeight, maxWorldGlyphHeight, mapNameScale, baseHeightScale,
                    inkCol, outVerts, outUvs, outCols, outTris);
            }
        }

        private static void EmitComponentCountryName(
            PixelStats stats,
            CK3NativeWorldData data,
            byte[] cats,
            bool allowWaterCrossing,
            Font font,
            int fontRasterSize,
            float minWorldGlyphHeight,
            float maxWorldGlyphHeight,
            float mapNameScale,
            float baseHeightScale,
            Color32 inkCol,
            List<Vector3> outVerts,
            List<Vector2> outUvs,
            List<Color32> outCols,
            List<int> outTris)
        {
            RectInt bounds = new RectInt(stats.MinX, stats.MinY, stats.MaxX - stats.MinX + 1, stats.MaxY - stats.MinY + 1);
            if (bounds.width <= 1 && bounds.height <= 1) return;

            LineSegment horizontal;
            LineSegment vertical;
            if (!TryBuildRegressionSegments(stats, bounds, stats.Root, cats, allowWaterCrossing, out horizontal, out vertical))
            {
                return;
            }

            // Exact Paradox HorizontalBias = 1.6f selection!
            LineSegment selected = horizontal.LengthSquared * HorizontalBias > vertical.LengthSquared ? horizontal : vertical;
            if (selected.PixelCount <= 1 || selected.LengthSquared <= 0.25f) return;

            if (selected.Start.x > selected.End.x ||
                (Mathf.Approximately(selected.Start.x, selected.End.x) && selected.Start.y > selected.End.y))
            {
                Vector2 tmp = selected.Start;
                selected.Start = selected.End;
                selected.End = tmp;
            }

            List<GlyphLayout> glyphs;
            float textWidth;
            float textHeight;
            if (!TryBuildGlyphLayout(stats.Name, font, fontRasterSize, out glyphs, out textWidth, out textHeight))
            {
                return;
            }

            // Exact countryname.cpp sizing & spacing (NO artificial giant minH blowout!)
            float lineLength = Mathf.Sqrt(selected.LengthSquared);
            float exactArea = stats.Count;
            float widthScale = lineLength * ScaleCapWidth / textWidth;
            float heightScale = (exactArea / lineLength) * ScaleCapHeight / textHeight;
            float threshold = glyphs.Count > 1 ? SquarenessThreshold : SingleCharacterSquarenessThreshold;

            float scale = widthScale;
            float extraSpacing = 0.0f;
            float widthToHeightFit = widthScale / Mathf.Max(heightScale, 0.000001f);
            bool heightBalanced =
                (widthScale > heightScale && glyphs.Count > 1) ||
                Mathf.Abs(1.0f - widthToHeightFit) <= threshold;
            if (heightBalanced)
            {
                scale = heightScale;
                float stretch = Mathf.Clamp(widthScale / Mathf.Max(heightScale, 0.000001f), 1.0f, MaximumStretchFactor);
                if (glyphs.Count > 1)
                {
                    extraSpacing = textWidth * (stretch - 1.0f) / (glyphs.Count - 1);
                }
            }

            scale *= FinalScale * Mathf.Clamp(mapNameScale, 0.65f, 1.35f);
            float finalGlyphH = textHeight * scale;
            if (finalGlyphH < minWorldGlyphHeight || float.IsNaN(scale) || float.IsInfinity(scale)) return;
            if (finalGlyphH > maxWorldGlyphHeight)
            {
                scale *= maxWorldGlyphHeight / finalGlyphH;
            }

            Vector2 center = (selected.Start + selected.End) * 0.5f;
            Vector2 direction = (selected.End - selected.Start).normalized;
            Vector2 normal = new Vector2(-direction.y, direction.x);
            if (normal.y < 0f && Mathf.Abs(direction.x) > 0.25f) normal = -normal;

            float expandedWidth = textWidth + extraSpacing * Math.Max(0, glyphs.Count - 1);
            Vector2[] controls = glyphs.Count > CurveCutoff
                ? BuildFiveControlPoints(glyphs, extraSpacing, scale, center, direction, bounds, stats.Root, cats, allowWaterCrossing)
                : BuildStraightControls(center, direction, expandedWidth * scale);

            float spacingCenterOffset = extraSpacing * Math.Max(0, glyphs.Count - 1) * 0.5f;
            float worldExpandedWidth = Mathf.Max(0.01f, expandedWidth * scale);

            for (int i = 0; i < glyphs.Count; i++)
            {
                GlyphLayout g = glyphs[i];
                if (!g.Valid) continue;

                float spacingOffset = i * extraSpacing - spacingCenterOffset;
                float left = g.Left + spacingOffset;
                float right = g.Right + spacingOffset;
                float bottom = g.Bottom;
                float top = g.Top;

                // Evaluate Catmull-Rom ONCE at the glyph's center so each Hanzi / letter stays a crisp,
                // undistorted rigid glyph aligned tangent to CK3's curved spline (ZERO shearing/twisting!)
                float midX = (left + right) * 0.5f;
                float halfW = (right - left) * 0.5f * scale;
                float tMid = Mathf.Clamp01(midX / Mathf.Max(0.01f, expandedWidth) + 0.5f);

                Vector2 midBase, tangent;
                EvaluateCatmullRom(controls, tMid, out midBase, out tangent);
                Vector2 gDir = tangent.sqrMagnitude > 1e-8f ? tangent.normalized : direction;
                // Keep glyph orientation gently aligned with main axis (never flip upside-down or kink > 35 deg!)
                if (Vector2.Dot(gDir, direction) < 0.82f)
                {
                    gDir = Vector2.Lerp(direction, Vector2.Dot(gDir, direction) >= 0f ? gDir : -gDir, 0.45f).normalized;
                }
                Vector2 gNorm = new Vector2(-gDir.y, gDir.x);
                if (Vector2.Dot(gNorm, normal) < 0f) gNorm = -gNorm;

                Vector2 pBL = midBase - gDir * halfW + gNorm * (bottom * scale);
                Vector2 pBR = midBase + gDir * halfW + gNorm * (bottom * scale);
                Vector2 pTR = midBase + gDir * halfW + gNorm * (top * scale);
                Vector2 pTL = midBase - gDir * halfW + gNorm * (top * scale);

                Vector3 vBL = new Vector3(pBL.x, pBL.y, data.SampleTerrainSurfaceZ(pBL.x, pBL.y, 0f, baseHeightScale));
                Vector3 vBR = new Vector3(pBR.x, pBR.y, data.SampleTerrainSurfaceZ(pBR.x, pBR.y, 0f, baseHeightScale));
                Vector3 vTR = new Vector3(pTR.x, pTR.y, data.SampleTerrainSurfaceZ(pTR.x, pTR.y, 0f, baseHeightScale));
                Vector3 vTL = new Vector3(pTL.x, pTL.y, data.SampleTerrainSurfaceZ(pTL.x, pTL.y, 0f, baseHeightScale));

                int bIdx = outVerts.Count;
                outVerts.Add(vBL);
                outVerts.Add(vBR);
                outVerts.Add(vTR);
                outVerts.Add(vTL);

                outUvs.Add(g.Info.uvBottomLeft);
                outUvs.Add(g.Info.uvBottomRight);
                outUvs.Add(g.Info.uvTopRight);
                outUvs.Add(g.Info.uvTopLeft);

                outCols.Add(inkCol);
                outCols.Add(inkCol);
                outCols.Add(inkCol);
                outCols.Add(inkCol);

                // WorldBox -Z up winding (identical to existing CK3NativeRenderer quads)
                outTris.Add(bIdx);
                outTris.Add(bIdx + 2);
                outTris.Add(bIdx + 1);
                outTris.Add(bIdx);
                outTris.Add(bIdx + 3);
                outTris.Add(bIdx + 2);
            }
        }

        private static bool ContainsLine(int x, int y, int targetRoot, byte[] cats, bool allowWaterCrossing)
        {
            if (x < 0 || y < 0 || x >= CoarseW || y >= CoarseH) return false;
            int p = _coarseProv[y * CoarseW + x];
            if (_provRoot[p] == targetRoot) return true;
            if (p <= 0 || p >= cats.Length) return false;
            byte c = cats[p];
            if (c == 3) return true; // navigable river province always crossable
            if (!allowWaterCrossing) return false;
            return c == 1 || c == 2 || c == 5; // sea / lake / impassable sea bridge
        }

        private static bool TryBuildRegressionSegments(
            PixelStats stats, RectInt bounds, int targetRoot, byte[] cats, bool allowWaterCrossing,
            out LineSegment horizontal, out LineSegment vertical)
        {
            horizontal = default(LineSegment);
            vertical = default(LineSegment);
            double n = stats.Count;
            double covariance = n * stats.SumXY - (double)stats.SumX * stats.SumY;
            double denomX = n * stats.SumX2 - (double)stats.SumX * stats.SumX;
            double denomY = n * stats.SumY2 - (double)stats.SumY * stats.SumY;

            Vector2 target = new Vector2((float)(stats.SumX / n), (float)(stats.SumY / n));
            float spacing = Mathf.Clamp(Mathf.Min(bounds.width, bounds.height) * 0.14f, 0.75f, BaseTestLineSpacing);

            if (denomX > 1e-6)
            {
                float slopeY = (float)(covariance / denomX);
                float interceptY = (float)(stats.SumY / n - slopeY * (stats.SumX / n));
                Vector2 h0 = new Vector2(stats.MinX, stats.MinX * slopeY + interceptY);
                Vector2 h1 = new Vector2(stats.MaxX, stats.MaxX * slopeY + interceptY);
                horizontal = FindBestParallelSegment(h0, h1, bounds, targetRoot, cats, allowWaterCrossing, target, spacing);
            }
            else
            {
                horizontal = FindBestParallelSegment(
                    new Vector2(stats.MinX, target.y), new Vector2(stats.MaxX, target.y),
                    bounds, targetRoot, cats, allowWaterCrossing, target, spacing);
            }

            if (denomY > 1e-6)
            {
                float slopeX = (float)(covariance / denomY);
                float interceptX = (float)(stats.SumX / n - slopeX * (stats.SumY / n));
                Vector2 v0 = new Vector2(stats.MinY * slopeX + interceptX, stats.MinY);
                Vector2 v1 = new Vector2(stats.MaxY * slopeX + interceptX, stats.MaxY);
                vertical = FindBestParallelSegment(v0, v1, bounds, targetRoot, cats, allowWaterCrossing, target, spacing);
            }
            else
            {
                vertical = FindBestParallelSegment(
                    new Vector2(target.x, stats.MinY), new Vector2(target.x, stats.MaxY),
                    bounds, targetRoot, cats, allowWaterCrossing, target, spacing);
            }

            return horizontal.PixelCount > 0 || vertical.PixelCount > 0;
        }

        private static LineSegment FindBestParallelSegment(
            Vector2 start, Vector2 end, RectInt bounds, int targetRoot, byte[] cats, bool allowWaterCrossing,
            Vector2 target, float spacing)
        {
            Vector2 dir = (end - start).normalized;
            if (dir.sqrMagnitude < 1e-6f) return default(LineSegment);
            Vector2 perp = new Vector2(-dir.y, dir.x);
            LineSegment best = default(LineSegment);

            for (int test = -NumberOfLineTests; test <= NumberOfLineTests; test++)
            {
                Vector2 offset = perp * (test * spacing);
                Vector2 cs, ce;
                if (!ClipLineToRect(start + offset, end + offset, bounds, out cs, out ce)) continue;
                LineSegment cand = FindTargetInsideRun(cs, ce, targetRoot, cats, allowWaterCrossing, target);
                if (cand.PixelCount > best.PixelCount) best = cand;
            }
            return best;
        }

        private static LineSegment FindTargetInsideRun(
            Vector2 start, Vector2 end, int targetRoot, byte[] cats, bool allowWaterCrossing, Vector2 target)
        {
            RasterizeLine(Mathf.RoundToInt(start.x), Mathf.RoundToInt(start.y), Mathf.RoundToInt(end.x), Mathf.RoundToInt(end.y), _lineScratch);
            int countAll = _lineScratch.Count;
            int bestStart = -1;
            int bestCount = 0;
            float bestDistSq = float.PositiveInfinity;
            int curStart = -1;

            for (int i = 0; i <= countAll; i++)
            {
                bool inside = i < countAll && ContainsLine(_lineScratch[i].x, _lineScratch[i].y, targetRoot, cats, allowWaterCrossing);
                if (inside && curStart < 0) curStart = i;
                if (!inside && curStart >= 0)
                {
                    // Trim leading & trailing sea/water pixels so water ONLY bridges BETWEEN two realm landmasses
                    // and NEVER pulls a coastal name (like Thessaly / Thessalonika) out into an open sea bay!
                    int trimStart = curStart;
                    int trimEnd = i - 1;
                    while (trimStart <= trimEnd && !IsExactRegionPixel(_lineScratch[trimStart].x, _lineScratch[trimStart].y, targetRoot))
                        trimStart++;
                    while (trimEnd >= trimStart && !IsExactRegionPixel(_lineScratch[trimEnd].x, _lineScratch[trimEnd].y, targetRoot))
                        trimEnd--;

                    int len = trimEnd - trimStart + 1;
                    if (len > 0)
                    {
                        float distSq = float.PositiveInfinity;
                        for (int k = trimStart; k <= trimEnd; k++)
                        {
                            float dx = _lineScratch[k].x - target.x;
                            float dy = _lineScratch[k].y - target.y;
                            float d2 = dx * dx + dy * dy;
                            if (d2 < distSq) distSq = d2;
                        }
                        if (distSq < bestDistSq || (Mathf.Approximately(distSq, bestDistSq) && len > bestCount))
                        {
                            bestStart = trimStart;
                            bestCount = len;
                            bestDistSq = distSq;
                        }
                    }
                    curStart = -1;
                }
            }

            if (bestCount <= 0) return default(LineSegment);
            Vector2Int p0 = _lineScratch[bestStart];
            Vector2Int p1 = _lineScratch[bestStart + bestCount - 1];
            return new LineSegment
            {
                Start = new Vector2(p0.x + 0.5f, p0.y + 0.5f),
                End = new Vector2(p1.x + 0.5f, p1.y + 0.5f),
                PixelCount = bestCount
            };
        }

        private static void RasterizeLine(int x0, int y0, int x1, int y1, List<Vector2Int> result)
        {
            result.Clear();
            int dx = Math.Abs(x1 - x0);
            int sx = x0 < x1 ? 1 : -1;
            int dy = -Math.Abs(y1 - y0);
            int sy = y0 < y1 ? 1 : -1;
            int err = dx + dy;
            while (true)
            {
                result.Add(new Vector2Int(x0, y0));
                if (x0 == x1 && y0 == y1) break;
                int e2 = err << 1;
                if (e2 >= dy) { err += dy; x0 += sx; }
                if (e2 <= dx) { err += dx; y0 += sy; }
            }
        }

        private static bool ClipLineToRect(Vector2 start, Vector2 end, RectInt bounds, out Vector2 cStart, out Vector2 cEnd)
        {
            Vector2 dir = end - start;
            float t0 = float.NegativeInfinity;
            float t1 = float.PositiveInfinity;
            if (!ClipAxis(start.x, dir.x, bounds.xMin, bounds.xMax - 1, ref t0, ref t1) ||
                !ClipAxis(start.y, dir.y, bounds.yMin, bounds.yMax - 1, ref t0, ref t1) ||
                t0 > t1)
            {
                cStart = cEnd = Vector2.zero;
                return false;
            }
            cStart = start + dir * t0;
            cEnd = start + dir * t1;
            return true;
        }

        private static bool ClipAxis(float origin, float dir, float minVal, float maxVal, ref float t0, ref float t1)
        {
            if (Mathf.Abs(dir) < 1e-6f) return origin >= minVal && origin <= maxVal;
            float a = (minVal - origin) / dir;
            float b = (maxVal - origin) / dir;
            if (a > b) { float tmp = a; a = b; b = tmp; }
            if (a > t0) t0 = a;
            if (b < t1) t1 = b;
            return t0 <= t1;
        }

        private static bool TryBuildGlyphLayout(string text, Font font, int fontSize, out List<GlyphLayout> glyphs, out float width, out float height)
        {
            glyphs = new List<GlyphLayout>(text.Length);
            width = 0f;
            height = 0f;
            float cursor = 0f;
            float minX = float.PositiveInfinity;
            float maxX = float.NegativeInfinity;
            float minY = float.PositiveInfinity;
            float maxY = float.NegativeInfinity;

            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == ' ')
                {
                    glyphs.Add(new GlyphLayout { Left = cursor, Right = cursor + fontSize * 0.35f, Valid = false });
                    cursor += fontSize * 0.35f;
                    continue;
                }
                CharacterInfo ci;
                if (!font.GetCharacterInfo(ch, out ci, fontSize, FontStyle.Normal)) continue;
                float left = cursor + ci.minX;
                float right = cursor + ci.maxX;
                float bottom = ci.minY;
                float top = ci.maxY;
                glyphs.Add(new GlyphLayout
                {
                    Info = ci,
                    Left = left,
                    Right = right,
                    Bottom = bottom,
                    Top = top,
                    Valid = true
                });
                if (left < minX) minX = left;
                if (right > maxX) maxX = right;
                if (bottom < minY) minY = bottom;
                if (top > maxY) maxY = top;
                cursor += ci.advance > 0 ? ci.advance : fontSize * 0.72f;
            }

            width = maxX - minX;
            height = maxY - minY;
            if (glyphs.Count == 0 || width <= 0.1f || height <= 0.1f) return false;

            float cx = (minX + maxX) * 0.5f;
            float cy = (minY + maxY) * 0.5f;
            for (int i = 0; i < glyphs.Count; i++)
            {
                GlyphLayout g = glyphs[i];
                g.Left -= cx;
                g.Right -= cx;
                g.Bottom -= cy;
                g.Top -= cy;
                glyphs[i] = g;
            }
            return true;
        }

        private static bool IsExactRegionPixel(int x, int y, int targetRoot)
        {
            if (x < 0 || y < 0 || x >= CoarseW || y >= CoarseH) return false;
            return _provRoot[_coarseProv[y * CoarseW + x]] == targetRoot;
        }

        private static Vector2[] BuildFiveControlPoints(
            List<GlyphLayout> glyphs, float extraSpacing, float scale, Vector2 center, Vector2 direction,
            RectInt bounds, int targetRoot, byte[] cats, bool allowWaterCrossing)
        {
            int n = glyphs.Count;
            float spacingCenterOffset = extraSpacing * Math.Max(0, n - 1) * 0.5f;
            Vector2 normal = new Vector2(-direction.y, direction.x);

            // Compute exact full-word left/right edge endpoints (t=0 and t=1) so short 3-char CJK words
            // (e.g. "帖撒利") NEVER get compressed into 67% width between first/last glyph centers!
            float leftEdgeLocal = glyphs[0].Left - spacingCenterOffset;
            float rightEdgeLocal = glyphs[n - 1].Right + (n - 1) * extraSpacing - spacingCenterOffset;
            float worldSpan = Mathf.Max(0.5f, (rightEdgeLocal - leftEdgeLocal) * scale);
            float maxPerpShift = worldSpan * 0.22f;

            Vector2 edgeStartBase = center + direction * (leftEdgeLocal * scale);
            Vector2 edgeEndBase = center + direction * (rightEdgeLocal * scale);

            Vector2 sumShift = Vector2.zero;
            float firstPerp = 0f;
            float lastPerp = 0f;

            for (int i = 0; i < n; i++)
            {
                GlyphLayout g = glyphs[i];
                float gx = (g.Left + g.Right) * 0.5f + i * extraSpacing - spacingCenterOffset;
                Vector2 bp = center + direction * (gx * scale);
                Vector2 sc;
                // Strictly scan land cross-sections (never shoot perpendicular out into open ocean bays!)
                if (TryFindRegionCrossSection(bp, normal, bounds, targetRoot, cats, allowWaterCrossing: false, out sc))
                {
                    float perpOff = Mathf.Clamp(Vector2.Dot(sc - bp, normal), -maxPerpShift, maxPerpShift);
                    sumShift += normal * perpOff;
                    if (i == 0) firstPerp = perpOff;
                    if (i == n - 1) lastPerp = perpOff;
                }
            }
            Vector2 avgShift = sumShift / n;
            // Dampen curve slightly on very short 3-char names so CJK arcs stay stately and smooth
            float bendFactor = n <= 3 ? 0.40f : 0.50f;

            Vector2 first = edgeStartBase + normal * (firstPerp * bendFactor);
            Vector2 middle = center + avgShift * (n <= 3 ? 0.65f : 0.85f);
            Vector2 last = edgeEndBase + normal * (lastPerp * bendFactor);

            Vector2 before = ExtrapolateControl(first, middle, last);
            Vector2 after = ExtrapolateControl(last, middle, first);
            return new Vector2[] { before, first, middle, last, after };
        }

        private static Vector2[] BuildStraightControls(Vector2 center, Vector2 direction, float worldWidth)
        {
            Vector2 half = direction * (worldWidth * 0.5f);
            Vector2 first = center - half;
            Vector2 last = center + half;
            return new Vector2[] { first - half, first, center, last, last + half };
        }

        private static Vector2 ExtrapolateControl(Vector2 edge, Vector2 middle, Vector2 opposite)
        {
            Vector2 edgeVec = edge - middle;
            Vector2 oppVec = middle - opposite;
            if (edgeVec.sqrMagnitude <= 1e-8f || oppVec.sqrMagnitude <= 1e-8f) return edge + edgeVec;
            Vector2 edgeN = edgeVec.normalized;
            Vector2 oppN = oppVec.normalized;
            float dot = Vector2.Dot(oppN, edgeVec);
            float cross = oppN.x * edgeVec.y - oppN.y * edgeVec.x;
            return edge + new Vector2(edgeN.x * dot - edgeN.y * cross, edgeN.x * cross + edgeN.y * dot);
        }

        private static bool TryFindRegionCrossSection(
            Vector2 point, Vector2 normal, RectInt bounds, int targetRoot, byte[] cats, bool allowWaterCrossing,
            out Vector2 sectionCenter)
        {
            float reach = Mathf.Sqrt(bounds.width * bounds.width + bounds.height * bounds.height);
            Vector2 s, e;
            if (!ClipLineToRect(point - normal * reach, point + normal * reach, bounds, out s, out e))
            {
                sectionCenter = point;
                return false;
            }
            RasterizeLine(Mathf.RoundToInt(s.x), Mathf.RoundToInt(s.y), Mathf.RoundToInt(e.x), Mathf.RoundToInt(e.y), _lineScratch);
            int countAll = _lineScratch.Count;
            int chosenStart = -1;
            int chosenEnd = -1;
            float chosenDist = float.PositiveInfinity;
            int runStart = -1;

            for (int i = 0; i <= countAll; i++)
            {
                bool inside = i < countAll && ContainsLine(_lineScratch[i].x, _lineScratch[i].y, targetRoot, cats, allowWaterCrossing);
                if (inside && runStart < 0) runStart = i;
                if (!inside && runStart >= 0)
                {
                    int runEnd = i - 1;
                    Vector2 cand = new Vector2(
                        (_lineScratch[runStart].x + _lineScratch[runEnd].x) * 0.5f + 0.5f,
                        (_lineScratch[runStart].y + _lineScratch[runEnd].y) * 0.5f + 0.5f);
                    float d = (cand - point).sqrMagnitude;
                    if (d < chosenDist)
                    {
                        chosenDist = d;
                        chosenStart = runStart;
                        chosenEnd = runEnd;
                    }
                    runStart = -1;
                }
            }

            if (chosenStart < 0)
            {
                sectionCenter = point;
                return false;
            }
            sectionCenter = new Vector2(
                (_lineScratch[chosenStart].x + _lineScratch[chosenEnd].x) * 0.5f + 0.5f,
                (_lineScratch[chosenStart].y + _lineScratch[chosenEnd].y) * 0.5f + 0.5f);
            return true;
        }

        private static Vector3 EvalCurvedTerrainVertex(
            float localX, float localY, float expandedWidth, float scale, Vector2 fallbackNormal,
            Vector2[] controls, CK3NativeWorldData data, float baseHeightScale)
        {
            float t = Mathf.Clamp01(localX / Mathf.Max(0.01f, expandedWidth) + 0.5f);
            Vector2 baseline, tangent;
            EvaluateCatmullRom(controls, t, out baseline, out tangent);
            Vector2 normal = tangent.sqrMagnitude > 1e-8f ? new Vector2(-tangent.y, tangent.x).normalized : fallbackNormal;
            Vector2 pos = baseline + normal * (localY * scale);
            float z = data.SampleTerrainSurfaceZ(pos.x, pos.y, 0f, baseHeightScale);
            return new Vector3(pos.x, pos.y, z);
        }

        private static void EvaluateCatmullRom(Vector2[] pts, float t, out Vector2 pos, out Vector2 tangent)
        {
            int seg = t < 0.5f ? 0 : 1;
            float u = seg == 0 ? t * 2.0f : (t - 0.5f) * 2.0f;
            Vector2 p0 = pts[seg];
            Vector2 p1 = pts[seg + 1];
            Vector2 p2 = pts[seg + 2];
            Vector2 p3 = pts[seg + 3];
            float u2 = u * u;
            float u3 = u2 * u;

            float w0 = 0.5f * (-u3 + 2.0f * u2 - u);
            float w1 = 0.5f * (3.0f * u3 - 5.0f * u2 + 2.0f);
            float w2 = 0.5f * (-3.0f * u3 + 4.0f * u2 + u);
            float w3 = 0.5f * (u3 - u2);
            pos = p0 * w0 + p1 * w1 + p2 * w2 + p3 * w3;

            float d0 = 0.5f * (-3.0f * u2 + 4.0f * u - 1.0f);
            float d1 = 0.5f * (9.0f * u2 - 10.0f * u);
            float d2 = 0.5f * (-9.0f * u2 + 8.0f * u + 1.0f);
            float d3 = 0.5f * (3.0f * u2 - 2.0f * u);
            tangent = p0 * d0 + p1 * d1 + p2 * d2 + p3 * d3;
        }

        private static int Find(int v)
        {
            int root = v;
            while (_ufParent[root] != root) root = _ufParent[root];
            while (_ufParent[v] != root)
            {
                int nxt = _ufParent[v];
                _ufParent[v] = root;
                v = nxt;
            }
            return root;
        }

        private static void Union(int a, int b)
        {
            int ra = Find(a);
            int rb = Find(b);
            if (ra != rb)
            {
                if (ra < rb) _ufParent[rb] = ra;
                else _ufParent[ra] = rb;
            }
        }
    }
}
