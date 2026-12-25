using System;
using System.Collections.Generic;
using UnityEngine;

namespace CK3TabletopMod
{
    /// <summary>
    /// One chronological record in a De Jure title's holder history (former & current holders).
    /// </summary>
    public sealed class TitleHistoryEntry
    {
        public int Year;
        public long RealmId;
        public string RealmName = string.Empty;
        public string RulerName = string.Empty;
        public string ReasonZh = string.Empty;
        public string ReasonEn = string.Empty;
    }

    /// <summary>
    /// One de jure title (county / duchy / kingdom / empire / hegemony) in the emergent CK3-style legal hierarchy.
    /// </summary>
    public sealed class DeJureTitle
    {
        public string Name = string.Empty;      // raw base name (never touches NanoObject.name!)
        public bool Named;                      // false = "uncivilized wilderness" until a first realm settles here
        public int Parent = -1;                 // county -> duchy, duchy -> kingdom, kingdom -> empire, empire -> hegemony
        public int ZoneCount;                   // land zones (aggregated for upper tiers)
        public float Cx;                        // centroid in zone coordinates
        public float Cy;
        public long HolderId;                   // WorldBox Kingdom.id that currently holds this De Jure title
        public int HoldYears;                   // consecutive years held by HolderId (duchy drift at 60)
        public int HolderSinceYear;             // world year when current holder took the title
        public string HolderName = string.Empty;
        public string HolderRulerName = string.Empty;
        public int ControlPercent;              // 0..100% of this De Jure title controlled by top realm
        public long TopControllerId;            // leading realm (even if below holding threshold)
        public string TopControllerName = string.Empty;
        public bool ExplicitHolder;             // true when explicitly Created / Usurped (sticky until usurped or holder falls to 0%)
        public bool Destroyed;                  // true when explicitly Destroyed (vacant until Created again)
        public string Display = string.Empty;   // cached composed display name
        public int BuiltChildCount;             // For TierMarquessate: settled subordinate county count
        public int TotalChildCount;             // For TierMarquessate: total subordinate county count
        public bool IsEmergentReady;            // For TierMarquessate: true once TotalChildCount > 0 && BuiltChildCount >= TotalChildCount
        public readonly List<TitleHistoryEntry> History = new List<TitleHistoryEntry>(8);
    }

    public struct TitleClaimantInfo
    {
        public long RealmId;
        public string RealmName;
        public int ControlPercent;
        public bool IsStrongFormerHolder;
    }

    public struct TitleListItem
    {
        public int Tier;
        public int Index;
        public string Display;
        public int ControlPercent;
        public bool IsPrimary;
        public bool CanMakePrimary;
        public bool CanCreate;
        public bool CanUsurp;
        public long CurrentHolderId;
        public string CurrentHolderName;
    }

    /// <summary>
    /// v4 Hybrid Civilization-Respecting + Natural-Geography De Jure Generator:
    ///   1. When a map already has WorldBox realms/cities (e.g. Europe, Eurasia, custom scenarios):
    ///      - Duchy partition runs STRICTLY INSIDE each existing Kingdom (using its cities as seeds),
    ///        preserving 100% of real Kingdom borders instead of carving blind Voronoi blobs across countries!
    ///      - Major Kingdoms (2..6 duchies) map 1:1 to their own exact De Jure Kingdom; super-states (>6 duchies,
    ///        e.g. Soviet Union) split cleanly inside their own borders; adjacent micro-nations (1 duchy, e.g.
    ///        Belgium+Netherlands, Baltics) group cleanly without distorting major Kingdoms.
    ///   2. Unclaimed wilderness partitions via strong mountain-barrier weighted Dijkstra (mountains cost 5.5x,
    ///      water blocks) so natural mountain ranges (Alps, Pyrenees, Carpathians, Urals) form real borders.
    ///   3. Empires cluster anchor-first (largest regional Kingdoms first, NOT south-to-north sweep!) scored by:
    ///        same super-realm affinity (+8x) + same culture (+3x) + shared land border length
    ///        / (mountain barrier penalty * distance), with tight sea-bridging ONLY for small islets
    ///        (so Great Britain stays its own Maritime Empire, Spain never swallows Morocco, Turkey never
    ///        crosses the Black Sea, and France never swallows Italy across the Alps!).
    /// </summary>
    internal static class CK3DeJureGenerator
    {
        private struct HeapItem
        {
            public float Cost;
            public int Node;
        }

        private sealed class MinHeap
        {
            private HeapItem[] _items = new HeapItem[1024];
            private int _count;

            public int Count { get { return _count; } }
            public void Clear() { _count = 0; }

            public void Push(float cost, int node)
            {
                if (_count == _items.Length) Array.Resize(ref _items, _items.Length * 2);
                int i = _count++;
                while (i > 0)
                {
                    int p = (i - 1) >> 1;
                    if (_items[p].Cost <= cost) break;
                    _items[i] = _items[p];
                    i = p;
                }
                _items[i].Cost = cost;
                _items[i].Node = node;
            }

            public HeapItem Pop()
            {
                HeapItem top = _items[0];
                _count--;
                if (_count > 0)
                {
                    HeapItem last = _items[_count];
                    int i = 0;
                    while (true)
                    {
                        int l = i * 2 + 1;
                        if (l >= _count) break;
                        int r = l + 1;
                        int c = (r < _count && _items[r].Cost < _items[l].Cost) ? r : l;
                        if (_items[c].Cost >= last.Cost) break;
                        _items[i] = _items[c];
                        i = c;
                    }
                    _items[i] = last;
                }
                return top;
            }
        }

        private struct WeightedEdge
        {
            public int To;
            public int BorderLen;
            public float MountSum;
            public bool IsSeaBridge;
        }

        private static uint Hash(int x, int y, int salt)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + salt * 2246822519u);
                h = (h ^ (h >> 13)) * 1274126177u;
                return h ^ (h >> 16);
            }
        }

        public static bool Generate(
            ZoneCalculator zc,
            List<int> citySeedZones,
            int worldSeed,
            out ushort[] zoneDuchy,
            out List<DeJureTitle> duchies,
            out List<DeJureTitle> kingdoms,
            out List<DeJureTitle> empires,
            out List<DeJureTitle> hegemonies)
        {
            zoneDuchy = null;
            duchies = new List<DeJureTitle>();
            kingdoms = new List<DeJureTitle>();
            empires = new List<DeJureTitle>();
            hegemonies = new List<DeJureTitle>();

            if (zc == null || zc.map == null || zc.zones_total_x <= 0 || zc.zones_total_y <= 0) return false;

            int W = zc.zones_total_x;
            int H = zc.zones_total_y;
            int n = W * H;

            bool[] land = new bool[n];
            float[] stepCost = new float[n];
            float[] mountWeight = new float[n];
            long[] zoneKingdom = new long[n];
            long[] zoneCulture = new long[n];
            int landCount = 0;

            Dictionary<long, List<int>> zonesByKingdom = new Dictionary<long, List<int>>(64);
            Dictionary<long, List<int>> citySeedsByKingdom = new Dictionary<long, List<int>>(64);

            for (int zy = 0; zy < H; zy++)
            {
                for (int zx = 0; zx < W; zx++)
                {
                    int idx = zy * W + zx;
                    TileZone z = zc.getZone(zx, zy);
                    if (z == null || z.tiles == null) continue;

                    int water = 0;
                    int ground = 0;
                    int mount = 0;
                    int hills = 0;
                    for (int t = 0; t < z.tiles.Length; t++)
                    {
                        WorldTile tile = z.tiles[t];
                        if (tile == null) continue;
                        TileTypeBase tt = tile.Type;
                        if (tt != null && (tt.ocean || tt.liquid) && !tt.lava)
                        {
                            water++;
                        }
                        else
                        {
                            ground++;
                            if (tt != null)
                            {
                                if (tt.summit) mount += 2;
                                else if (tt.mountains) mount++;
                                else if (tt.rocks) hills++;
                            }
                        }
                    }

                    if (ground >= 20)
                    {
                        land[idx] = true;
                        landCount++;
                        float mRatio = Mathf.Clamp01(mount / (float)Math.Max(1, ground));
                        mountWeight[idx] = mRatio;
                        // Strong natural geography barrier: mountains & alpine ridges act as real borders!
                        stepCost[idx] = 1.0f
                            + (mount > 20 ? 5.5f : (mount > 8 ? 2.6f : (hills > 14 ? 0.65f : 0.0f)))
                            + (water > 10 ? 0.85f : 0.0f);

                        if (z.city != null && z.city.isAlive() && z.city.kingdom != null &&
                            z.city.kingdom.isAlive() && z.city.kingdom.isCiv() && !z.city.kingdom.wild)
                        {
                            long kid = z.city.kingdom.id;
                            zoneKingdom[idx] = kid;
                            if (z.city.culture != null) zoneCulture[idx] = z.city.culture.id;
                            List<int> kzList;
                            if (!zonesByKingdom.TryGetValue(kid, out kzList))
                            {
                                kzList = new List<int>(64);
                                zonesByKingdom[kid] = kzList;
                            }
                            kzList.Add(idx);
                        }
                    }
                }
            }

            if (landCount == 0) return false;

            // Group supplied city seed zones (sorted capitals -> pop desc) by their owning WorldBox Kingdom
            if (citySeedZones != null)
            {
                for (int i = 0; i < citySeedZones.Count; i++)
                {
                    int idx = citySeedZones[i];
                    if (idx < 0 || idx >= n || !land[idx]) continue;
                    long kid = zoneKingdom[idx];
                    if (kid == 0) continue;
                    List<int> csList;
                    if (!citySeedsByKingdom.TryGetValue(kid, out csList))
                    {
                        csList = new List<int>(8);
                        citySeedsByKingdom[kid] = csList;
                    }
                    csList.Add(idx);
                }
            }

            // ---- Area-adaptive granularity ----
            float areaT = Mathf.Clamp01((landCount - 450.0f) / 7000.0f);
            float targetZonesPerDuchy = Mathf.Lerp(26.0f, 82.0f, areaT);
            if (landCount > 9000)
            {
                targetZonesPerDuchy = Mathf.Max(targetZonesPerDuchy, landCount / 105.0f);
            }
            float cell = Mathf.Sqrt(targetZonesPerDuchy);
            int minSeedDist = Mathf.Max(3, Mathf.RoundToInt(cell * 0.62f));
            int minMergeZones = Mathf.Max(4, Mathf.RoundToInt(targetZonesPerDuchy * 0.22f));

            // ---- 1. Border-Respecting Duchy Partition ----
            // Each existing WorldBox Kingdom is partitioned STRICTLY WITHIN its own borders!
            int[] owner = new int[n];
            float[] dist = new float[n];
            for (int i = 0; i < n; i++) { owner[i] = -1; dist[i] = float.MaxValue; }

            List<long> rawDuchySourceKingdom = new List<long>(192);
            MinHeap heap = new MinHeap();
            int nextDuchyRawId = 0;

            // 1A. Partition each existing WorldBox Kingdom internally
            List<long> sortedKids = new List<long>(zonesByKingdom.Keys);
            sortedKids.Sort((a, b) => zonesByKingdom[b].Count.CompareTo(zonesByKingdom[a].Count));

            for (int ki = 0; ki < sortedKids.Count; ki++)
            {
                long kid = sortedKids[ki];
                List<int> kZones = zonesByKingdom[kid];
                int kArea = kZones.Count;
                if (kArea == 0) continue;

                // Small / medium country -> stays 1 razor-sharp intact Duchy matching its EXACT real borders!
                if (kArea <= targetZonesPerDuchy * 1.48f)
                {
                    int did = nextDuchyRawId++;
                    rawDuchySourceKingdom.Add(kid);
                    for (int i = 0; i < kArea; i++) owner[kZones[i]] = did;
                    continue;
                }

                // Larger country (France, Germany, Poland, Italy, Britain, Spain, Soviet Union...) ->
                // partition cleanly INSIDE its own borders using its actual WorldBox cities as seeds!
                int desiredDuchies = Mathf.Clamp(Mathf.RoundToInt(kArea / targetZonesPerDuchy), 2, 24);
                float kCell = Mathf.Sqrt((float)kArea / desiredDuchies);
                int kMinDist = Mathf.Max(2, Mathf.RoundToInt(kCell * 0.58f));

                List<int> kSeeds = new List<int>(desiredDuchies + 2);
                List<int> knownCitySeeds;
                if (citySeedsByKingdom.TryGetValue(kid, out knownCitySeeds))
                {
                    for (int i = 0; i < knownCitySeeds.Count && kSeeds.Count < desiredDuchies; i++)
                    {
                        int sIdx = knownCitySeeds[i];
                        if (!TooCloseToList(sIdx, kSeeds, W, kMinDist)) kSeeds.Add(sIdx);
                    }
                }
                // Farthest-point seeding strictly inside Kingdom K if more duchy seeds are needed
                while (kSeeds.Count < desiredDuchies)
                {
                    int bestIdx = -1;
                    float bestMinDistSq = -1f;
                    int stride = Math.Max(1, kArea / 400);
                    for (int i = 0; i < kArea; i += stride)
                    {
                        int cand = kZones[i];
                        if (kSeeds.Count == 0) { bestIdx = cand; break; }
                        float md = MinDistSqToList(cand, kSeeds, W);
                        if (md > bestMinDistSq) { bestMinDistSq = md; bestIdx = cand; }
                    }
                    if (bestIdx < 0 || (kSeeds.Count > 0 && bestMinDistSq < kMinDist * kMinDist * 0.55f)) break;
                    kSeeds.Add(bestIdx);
                }
                if (kSeeds.Count == 0) kSeeds.Add(kZones[0]);

                // Run multi-source mountain-aware Dijkstra RESTRICTED strictly to zoneKingdom == kid!
                heap.Clear();
                int firstDuchyOfK = nextDuchyRawId;
                for (int s = 0; s < kSeeds.Count; s++)
                {
                    int did = nextDuchyRawId++;
                    rawDuchySourceKingdom.Add(kid);
                    int sIdx = kSeeds[s];
                    owner[sIdx] = did;
                    dist[sIdx] = 0f;
                    heap.Push(0f, sIdx);
                }
                FloodRestricted(heap, owner, dist, land, stepCost, zoneKingdom, kid, W, H, float.MaxValue, false);

                // Any disconnected island/exclave of Kingdom K: attach to nearest duchy of K or make its own if substantial
                for (int i = 0; i < kArea; i++)
                {
                    int zIdx = kZones[i];
                    if (owner[zIdx] >= 0) continue;
                    int did = nextDuchyRawId++;
                    rawDuchySourceKingdom.Add(kid);
                    owner[zIdx] = did;
                    dist[zIdx] = 0f;
                    heap.Clear();
                    heap.Push(0f, zIdx);
                    FloodRestricted(heap, owner, dist, land, stepCost, zoneKingdom, kid, W, H, float.MaxValue, true);
                }

                // Merge any tiny sliver duchies strictly within Kingdom K so K stays clean
                int kMinMerge = Mathf.Max(4, Mathf.RoundToInt(kArea / (float)Math.Max(2, desiredDuchies * 3)));
                MergeTinyInsideGroup(owner, kZones, firstDuchyOfK, nextDuchyRawId, kMinMerge, W, H);
            }

            // 1B. Partition Unclaimed Wilderness (zoneKingdom == 0) with strong mountain-barrier Dijkstra
            List<int> wildZones = new List<int>(landCount / 2);
            for (int i = 0; i < n; i++)
            {
                if (land[i] && zoneKingdom[i] == 0) wildZones.Add(i);
            }

            if (wildZones.Count > 0)
            {
                bool[] wildSeedMap = new bool[n];
                List<int> wildSeeds = new List<int>(96);
                int jitterSearch = Mathf.Clamp(Mathf.RoundToInt(cell * 0.35f), 2, 4);
                for (float fy = cell * 0.5f; fy < H; fy += cell)
                {
                    for (float fx = cell * 0.5f; fx < W; fx += cell)
                    {
                        uint h = Hash((int)fx, (int)fy, worldSeed);
                        float jx = fx + ((h & 255u) / 255.0f - 0.5f) * (cell * 0.45f);
                        float jy = fy + (((h >> 8) & 255u) / 255.0f - 0.5f) * (cell * 0.45f);
                        int best = -1;
                        float bestD = 1e9f;
                        for (int dy = -jitterSearch; dy <= jitterSearch; dy++)
                        {
                            for (int dx = -jitterSearch; dx <= jitterSearch; dx++)
                            {
                                int px = (int)jx + dx;
                                int py = (int)jy + dy;
                                if (px < 0 || py < 0 || px >= W || py >= H) continue;
                                int idx = py * W + px;
                                if (!land[idx] || zoneKingdom[idx] != 0) continue;
                                float d = (px - jx) * (px - jx) + (py - jy) * (py - jy);
                                if (d < bestD) { bestD = d; best = idx; }
                            }
                        }
                        if (best < 0 || wildSeedMap[best]) continue;
                        if (NearSeed(wildSeedMap, W, H, best, minSeedDist)) continue;
                        wildSeedMap[best] = true;
                        wildSeeds.Add(best);
                    }
                }

                int wildStartDuchy = nextDuchyRawId;
                heap.Clear();
                for (int s = 0; s < wildSeeds.Count; s++)
                {
                    int did = nextDuchyRawId++;
                    rawDuchySourceKingdom.Add(0L);
                    int idx = wildSeeds[s];
                    owner[idx] = did;
                    dist[idx] = 0f;
                    heap.Push(0f, idx);
                }
                FloodRestricted(heap, owner, dist, land, stepCost, zoneKingdom, 0L, W, H, cell * 3.4f, false);

                // Leftover wilderness pockets/islands
                for (int i = 0; i < wildZones.Count; i++)
                {
                    int idx = wildZones[i];
                    if (owner[idx] >= 0) continue;
                    int did = nextDuchyRawId++;
                    rawDuchySourceKingdom.Add(0L);
                    owner[idx] = did;
                    dist[idx] = 0f;
                    heap.Clear();
                    heap.Push(0f, idx);
                    FloodRestricted(heap, owner, dist, land, stepCost, zoneKingdom, 0L, W, H, cell * 2.2f, true);
                }

                MergeTinyInsideGroup(owner, wildZones, wildStartDuchy, nextDuchyRawId, minMergeZones, W, H);
            }

            // ---- 2. Compact Duchies & Record Source Kingdom / Culture ----
            int D = nextDuchyRawId;
            int[] counts = new int[D];
            for (int i = 0; i < n; i++) if (owner[i] >= 0) counts[owner[i]]++;

            int[] compact = new int[D];
            int duchyTotal = 0;
            for (int d = 0; d < D; d++) compact[d] = counts[d] > 0 ? duchyTotal++ : -1;
            if (duchyTotal == 0) return false;
            if (duchyTotal > 65000) duchyTotal = 65000;

            zoneDuchy = new ushort[n];
            DeJureTitle[] duchyArr = new DeJureTitle[duchyTotal];
            long[] duchySrcKing = new long[duchyTotal];
            long[] duchySrcCult = new long[duchyTotal];
            double[] sumX = new double[duchyTotal];
            double[] sumY = new double[duchyTotal];
            Dictionary<long, int>[] duchyCultHist = new Dictionary<long, int>[duchyTotal];

            for (int i = 0; i < duchyTotal; i++) duchyArr[i] = new DeJureTitle();
            for (int d = 0; d < D; d++)
            {
                int c = compact[d];
                if (c >= 0 && c < duchyTotal) duchySrcKing[c] = rawDuchySourceKingdom[d];
            }

            for (int i = 0; i < n; i++)
            {
                if (owner[i] < 0) continue;
                int c = compact[owner[i]];
                if (c < 0 || c >= duchyTotal) continue;
                zoneDuchy[i] = (ushort)(c + 1);
                duchyArr[c].ZoneCount++;
                sumX[c] += i % W;
                sumY[c] += i / W;
                long cu = zoneCulture[i];
                if (cu != 0)
                {
                    if (duchyCultHist[c] == null) duchyCultHist[c] = new Dictionary<long, int>(2);
                    int prev;
                    duchyCultHist[c].TryGetValue(cu, out prev);
                    duchyCultHist[c][cu] = prev + 1;
                }
            }
            for (int i = 0; i < duchyTotal; i++)
            {
                int zc2 = Math.Max(1, duchyArr[i].ZoneCount);
                duchyArr[i].Cx = (float)(sumX[i] / zc2);
                duchyArr[i].Cy = (float)(sumY[i] / zc2);
                if (duchyCultHist[i] != null)
                {
                    long bestCu = 0; int bestCnt = 0;
                    foreach (KeyValuePair<long, int> kv in duchyCultHist[i])
                    {
                        if (kv.Value > bestCnt) { bestCnt = kv.Value; bestCu = kv.Key; }
                    }
                    duchySrcCult[i] = bestCu;
                }
                duchies.Add(duchyArr[i]);
            }

            // ---- 3. Weighted Duchy Adjacency Graph (Shared Border Length + Mountain Barrier) ----
            List<WeightedEdge>[] dAdj = BuildWeightedAdjacency(zoneDuchy, mountWeight, duchyTotal, W, H);

            // ---- 4. De Jure Kingdoms (Preserve Existing Real Kingdoms 100%!) ----
            int[] kingdomOf = new int[duchyTotal];
            for (int i = 0; i < duchyTotal; i++) kingdomOf[i] = -1;
            int kingdomTotal = 0;
            List<long> kingdomSrcKing = new List<long>(64);

            // Group duchies by source WorldBox Kingdom
            Dictionary<long, List<int>> duchiesByKing = new Dictionary<long, List<int>>(64);
            List<int> microKingDuchies = new List<int>(32);
            List<int> wildDuchies = new List<int>(64);

            for (int d = 0; d < duchyTotal; d++)
            {
                long sk = duchySrcKing[d];
                if (sk == 0)
                {
                    wildDuchies.Add(d);
                    continue;
                }
                List<int> list;
                if (!duchiesByKing.TryGetValue(sk, out list))
                {
                    list = new List<int>(6);
                    duchiesByKing[sk] = list;
                }
                list.Add(d);
            }

            // 4A. Major existing Kingdoms -> FIRST split disconnected overseas colonies (e.g. Italy vs Libya across wide sea),
            // preserving true mainland borders 100% while preventing cross-Mediterranean blobs!
            float microThreshold = targetZonesPerDuchy * 0.88f;
            float colonyStraitMax = Mathf.Max(6.5f, cell * 1.15f);
            foreach (KeyValuePair<long, List<int>> kv in duchiesByKing)
            {
                long sk = kv.Key;
                List<List<int>> landComponents = SplitIntoRegionalComponents(kv.Value, duchies, dAdj, colonyStraitMax);
                for (int ci = 0; ci < landComponents.Count; ci++)
                {
                    List<int> dList = landComponents[ci];
                    int totalZ = 0;
                    for (int i = 0; i < dList.Count; i++) totalZ += duchies[dList[i]].ZoneCount;
                    // Only the largest mainland component inherits the real Kingdom's super-realm tag;
                    // distant overseas colonies detach cleanly into their local geographic Kingdom/Empire!
                    long compSrcKing = (ci == 0) ? sk : 0L;

                    if (dList.Count == 1 && totalZ < microThreshold)
                    {
                        microKingDuchies.Add(dList[0]);
                        continue;
                    }

                    if (dList.Count <= 6)
                    {
                        // Exact 1:1 De Jure Kingdom matching the country's contiguous regional borders!
                        int kidOut = kingdomTotal++;
                        kingdomSrcKing.Add(compSrcKing);
                        for (int i = 0; i < dList.Count; i++) kingdomOf[dList[i]] = kidOut;
                    }
                    else
                    {
                        // Super-state (e.g. Soviet Union) -> cluster STRICTLY within its own duchies (3-5 duchies/kingdom)
                        int subGroups = ClusterSubsetBorderAware(dList, duchies, dAdj, duchySrcKing, duchySrcCult, 3, 5, targetZonesPerDuchy * 4.2f, kingdomOf, kingdomTotal, worldSeed + (int)(sk & 0xFFFF) + ci * 17);
                        for (int g = 0; g < subGroups; g++) kingdomSrcKing.Add(compSrcKing);
                        kingdomTotal += subGroups;
                    }
                }
            }

            // 4B. Micro-nations (1 small duchy each): group ONLY adjacent micro-nations together (e.g. Benelux, Baltics)
            // without EVER breaking or cannibalizing a major Kingdom!
            if (microKingDuchies.Count > 0)
            {
                int microGroups = ClusterSubsetBorderAware(microKingDuchies, duchies, dAdj, null, duchySrcCult, 1, 3, targetZonesPerDuchy * 2.4f, kingdomOf, kingdomTotal, worldSeed + 31);
                for (int g = 0; g < microGroups; g++) kingdomSrcKing.Add(0L);
                kingdomTotal += microGroups;
            }

            // 4C. Wilderness duchies: border-weighted compact clustering (3-5 duchies/kingdom)
            if (wildDuchies.Count > 0)
            {
                // Bridge tiny isolated wilderness islets to nearest wilderness neighbor
                BridgeIsolatedSubset(wildDuchies, duchies, dAdj, cell * 3.0f);
                int wildGroups = ClusterSubsetBorderAware(wildDuchies, duchies, dAdj, null, null, 3, 5, targetZonesPerDuchy * 4.5f, kingdomOf, kingdomTotal, worldSeed + 53);
                for (int g = 0; g < wildGroups; g++) kingdomSrcKing.Add(0L);
                kingdomTotal += wildGroups;
            }

            // Safety fallback for any unassigned duchy
            for (int d = 0; d < duchyTotal; d++)
            {
                if (kingdomOf[d] < 0)
                {
                    kingdomOf[d] = kingdomTotal++;
                    kingdomSrcKing.Add(duchySrcKing[d]);
                }
            }

            // Build De Jure Kingdom aggregates + dominant culture
            for (int k = 0; k < kingdomTotal; k++) kingdoms.Add(new DeJureTitle());
            double[] kx = new double[kingdomTotal];
            double[] ky = new double[kingdomTotal];
            int[] kz = new int[kingdomTotal];
            long[] kingCult = new long[kingdomTotal];
            Dictionary<long, int>[] kCultHist = new Dictionary<long, int>[kingdomTotal];

            for (int d = 0; d < duchyTotal; d++)
            {
                int k = kingdomOf[d];
                duchies[d].Parent = k;
                kx[k] += duchies[d].Cx * duchies[d].ZoneCount;
                ky[k] += duchies[d].Cy * duchies[d].ZoneCount;
                kz[k] += duchies[d].ZoneCount;
                long cu = duchySrcCult[d];
                if (cu != 0)
                {
                    if (kCultHist[k] == null) kCultHist[k] = new Dictionary<long, int>(2);
                    int prev; kCultHist[k].TryGetValue(cu, out prev);
                    kCultHist[k][cu] = prev + duchies[d].ZoneCount;
                }
            }
            for (int k = 0; k < kingdomTotal; k++)
            {
                int zc3 = Math.Max(1, kz[k]);
                kingdoms[k].ZoneCount = kz[k];
                kingdoms[k].Cx = (float)(kx[k] / zc3);
                kingdoms[k].Cy = (float)(ky[k] / zc3);
                if (kCultHist[k] != null)
                {
                    long bestCu = 0; int bestCnt = 0;
                    foreach (KeyValuePair<long, int> kv in kCultHist[k])
                    {
                        if (kv.Value > bestCnt) { bestCnt = kv.Value; bestCu = kv.Key; }
                    }
                    kingCult[k] = bestCu;
                }
            }

            // ---- 5. Weighted Kingdom Adjacency Graph ----
            List<WeightedEdge>[] kAdj = BuildUpperAdjacency(duchies, dAdj, kingdomTotal);
            float targetEmpireZones = Mathf.Clamp(landCount / Mathf.Clamp(Mathf.Round(landCount / 620f), 4f, 12f), targetZonesPerDuchy * 4.5f, targetZonesPerDuchy * 15.0f);
            // Bridge sea-isolated small islands (e.g. Ireland -> Britain, Iceland -> Britain/Norway, Corsica -> Italy/France)
            // using ACTUAL closest coast-to-coast zone distance (not crude centroids!) while NEVER forcing large
            // island powers like Great Britain to merge into continental Europe!
            BridgeSmallIsolatedIslandsByCoast(kingdoms, zoneDuchy, duchies, kAdj, W, H, targetEmpireZones * 0.42f, Mathf.Max(14f, cell * 4.6f));

            // ---- 6. Simultaneous Multi-Anchor Geopolitical De Jure Empires ----
            // Phase A locks ALL major regional powers (Germany, France, Spain, Italy, Britain, Poland, Turkey, Sweden, Soviet...)
            // as separate Empire Anchors FIRST, so France can NEVER swallow Germany before Germany gets a turn!
            int[] empireOf = ClusterEmpiresSimultaneousAnchors(kingdoms, kAdj, kingdomSrcKing.ToArray(), kingCult, targetEmpireZones, worldSeed + 91);

            int empireTotal = 0;
            for (int k = 0; k < kingdomTotal; k++) if (empireOf[k] + 1 > empireTotal) empireTotal = empireOf[k] + 1;
            for (int e = 0; e < empireTotal; e++) empires.Add(new DeJureTitle());

            double[] ex = new double[empireTotal];
            double[] ey = new double[empireTotal];
            int[] ez = new int[empireTotal];
            for (int k = 0; k < kingdomTotal; k++)
            {
                int e = empireOf[k];
                kingdoms[k].Parent = e;
                ex[e] += kingdoms[k].Cx * kingdoms[k].ZoneCount;
                ey[e] += kingdoms[k].Cy * kingdoms[k].ZoneCount;
                ez[e] += kingdoms[k].ZoneCount;
            }
            for (int e = 0; e < empireTotal; e++)
            {
                int zc4 = Math.Max(1, ez[e]);
                empires[e].ZoneCount = ez[e];
                empires[e].Cx = (float)(ex[e] / zc4);
                empires[e].Cy = (float)(ey[e] / zc4);
            }

            // ---- 7. De Jure Hegemonies (Tier 5: 2-4 adjacent/nearby Empires per Continental Hegemony!) ----
            List<WeightedEdge>[] eAdj = BuildUpperAdjacency(kingdoms, kAdj, empireTotal);
            hegemonies = BuildHegemoniesFromEmpires(empires, eAdj);

            return true;
        }

        /// <summary>
        /// 6-Tier De Jure Subdivision (aligned with AncientWarfare3.0 County -&gt; Marquessate/City -&gt; Duchy):
        /// - Splits each Duchy into 1..3 Marquessates (侯爵领 / 大城, Tier 1, Parent = Duchy).
        /// - Splits each Marquessate into 1..3 Counties (伯爵领 / 县, Tier 0, Parent = Marquessate, ~18-25 zones each).
        /// - Sets each Marquessate's TotalChildCount so emergent great-city activation tracks BuiltChildCount/TotalChildCount!
        /// </summary>
        public static void BuildMarquessatesAndCountiesFromDuchies(
            ZoneCalculator zc, int W, int H, ushort[] zoneDuchy, List<DeJureTitle> duchies,
            out List<DeJureTitle> marquessates, out ushort[] zoneMarquessate,
            out List<DeJureTitle> counties, out ushort[] zoneCounty)
        {
            marquessates = new List<DeJureTitle>();
            counties = new List<DeJureTitle>();
            int n = W * H;
            zoneMarquessate = new ushort[n];
            zoneCounty = new ushort[n];
            if (zoneDuchy == null || zoneDuchy.Length != n || duchies == null || duchies.Count == 0) return;

            int D = duchies.Count;
            List<int>[] dZones = new List<int>[D];
            for (int d = 0; d < D; d++) dZones[d] = new List<int>(Math.Max(4, duchies[d].ZoneCount));
            for (int i = 0; i < n; i++)
            {
                int d = zoneDuchy[i] - 1;
                if (d >= 0 && d < D) dZones[d].Add(i);
            }

            // Capture real WorldBox city ownership per zone so existing settlements stay clean
            long[] zoneCityId = new long[n];
            if (zc != null && zc.map != null)
            {
                for (int y = 0; y < H; y++)
                {
                    int row = y * W;
                    for (int x = 0; x < W; x++)
                    {
                        TileZone z = zc.map[x, y];
                        if (z != null && z.city != null && z.city.isAlive()) zoneCityId[row + x] = z.city.id;
                    }
                }
            }

            int[] marqOwner = new int[n];
            int[] cntyOwner = new int[n];
            for (int i = 0; i < n; i++) { marqOwner[i] = -1; cntyOwner[i] = -1; }
            int[] qBuf = new int[n];
            int nextMid = 0;
            int nextCid = 0;

            // Step 1: Partition each Duchy into 1..3 Marquessates (侯爵领 / 大城)
            for (int d = 0; d < D; d++)
            {
                List<int> list = dZones[d];
                int cnt = list.Count;
                if (cnt == 0) continue;

                int desiredM = cnt < 36 ? 1 : (cnt < 88 ? 2 : (cnt < 150 ? 3 : 4));
                PartitionRegionCompact(list, desiredM, W, H, zoneDuchy, d + 1, marqOwner, qBuf, ref nextMid, marquessates, d, duchies[d].Cx, duchies[d].Cy);
            }

            int M = marquessates.Count;
            if (M > 65000) M = 65000;
            List<int>[] mZones = new List<int>[M];
            for (int m = 0; m < M; m++) mZones[m] = new List<int>(32);

            double[] mx = new double[M];
            double[] my = new double[M];
            for (int i = 0; i < n; i++)
            {
                int m = marqOwner[i];
                if (m < 0 || m >= M) continue;
                zoneMarquessate[i] = (ushort)(m + 1);
                marquessates[m].ZoneCount++;
                mZones[m].Add(i);
                mx[m] += i % W;
                my[m] += i / W;
            }
            for (int m = 0; m < M; m++)
            {
                int zcCnt = Math.Max(1, marquessates[m].ZoneCount);
                marquessates[m].Cx = (float)(mx[m] / zcCnt);
                marquessates[m].Cy = (float)(my[m] / zcCnt);
            }

            // Step 2: Partition each Marquessate into 1..3 Counties (伯爵领 / 县, ~18..25 zones each!)
            for (int m = 0; m < M; m++)
            {
                List<int> list = mZones[m];
                int cnt = list.Count;
                if (cnt == 0) continue;

                int startCid = nextCid;
                Dictionary<long, List<int>> byCity = new Dictionary<long, List<int>>(4);
                for (int i = 0; i < cnt; i++)
                {
                    int zIdx = list[i];
                    long cityId = zoneCityId[zIdx];
                    if (cityId <= 0L) continue;
                    List<int> cz;
                    if (!byCity.TryGetValue(cityId, out cz)) { cz = new List<int>(8); byCity[cityId] = cz; }
                    cz.Add(zIdx);
                }

                if (byCity.Count >= 2)
                {
                    int qHead = 0, qTail = 0;
                    foreach (KeyValuePair<long, List<int>> kv in byCity)
                    {
                        int cid = nextCid++;
                        counties.Add(new DeJureTitle { Parent = m });
                        List<int> cz = kv.Value;
                        for (int i = 0; i < cz.Count; i++)
                        {
                            cntyOwner[cz[i]] = cid;
                            qBuf[qTail++] = cz[i];
                        }
                    }
                    while (qHead < qTail)
                    {
                        int cur = qBuf[qHead++];
                        int own = cntyOwner[cur];
                        int x = cur % W, y = cur / W;
                        for (int dir = 0; dir < 4; dir++)
                        {
                            int nb = dir == 0 ? (x > 0 ? cur - 1 : -1)
                                   : dir == 1 ? (x + 1 < W ? cur + 1 : -1)
                                   : dir == 2 ? (y > 0 ? cur - W : -1)
                                   : (y + 1 < H ? cur + W : -1);
                            if (nb < 0 || zoneMarquessate[nb] != m + 1 || cntyOwner[nb] >= 0) continue;
                            cntyOwner[nb] = own;
                            qBuf[qTail++] = nb;
                        }
                    }
                    int fallbackC = counties.Count - 1;
                    for (int i = 0; i < cnt; i++) if (cntyOwner[list[i]] < 0) cntyOwner[list[i]] = fallbackC;
                }
                else
                {
                    // Target ~20 zones per County (aligned with MaxZonesPerCounty = 24), 2..3 counties per Marquessate!
                    int desiredC = cnt < 22 ? 1 : (cnt < 48 ? 2 : 3);
                    PartitionRegionCompact(list, desiredC, W, H, zoneMarquessate, m + 1, cntyOwner, qBuf, ref nextCid, counties, m, marquessates[m].Cx, marquessates[m].Cy);
                }

                marquessates[m].TotalChildCount = Math.Max(1, nextCid - startCid);
            }

            int C = counties.Count;
            if (C > 65000) C = 65000;
            double[] cx = new double[C];
            double[] cy = new double[C];
            for (int i = 0; i < n; i++)
            {
                int c = cntyOwner[i];
                if (c < 0 || c >= C) continue;
                zoneCounty[i] = (ushort)(c + 1);
                counties[c].ZoneCount++;
                cx[c] += i % W;
                cy[c] += i / W;
            }
            for (int c = 0; c < C; c++)
            {
                int zcCnt = Math.Max(1, counties[c].ZoneCount);
                counties[c].Cx = (float)(cx[c] / zcCnt);
                counties[c].Cy = (float)(cy[c] / zcCnt);
            }
        }

        private static void PartitionRegionCompact(
            List<int> list, int desired, int W, int H, ushort[] parentMask, int expectedMaskVal,
            int[] owner, int[] qBuf, ref int nextId, List<DeJureTitle> outList, int parentIdx, float centerCx, float centerCy)
        {
            int cnt = list.Count;
            if (desired <= 1 || cnt <= 2)
            {
                int id = nextId++;
                outList.Add(new DeJureTitle { Parent = parentIdx });
                for (int i = 0; i < cnt; i++) owner[list[i]] = id;
                return;
            }

            List<int> seeds = new List<int>(desired);
            int firstSeed = list[0];
            float bestC = float.MaxValue;
            for (int i = 0; i < cnt; i++)
            {
                int idx = list[i];
                float dx = (idx % W) - centerCx;
                float dy = (idx / W) - centerCy;
                float dd = dx * dx + dy * dy;
                if (dd < bestC) { bestC = dd; firstSeed = idx; }
            }
            seeds.Add(firstSeed);
            while (seeds.Count < desired)
            {
                int best = -1;
                float bestD2 = -1f;
                for (int i = 0; i < cnt; i++)
                {
                    float md = MinDistSqToList(list[i], seeds, W);
                    if (md > bestD2) { bestD2 = md; best = list[i]; }
                }
                if (best < 0 || bestD2 < 4f) break;
                seeds.Add(best);
            }

            int qHead = 0, qTail = 0;
            int baseId = nextId;
            for (int s = 0; s < seeds.Count; s++)
            {
                int id = nextId++;
                outList.Add(new DeJureTitle { Parent = parentIdx });
                owner[seeds[s]] = id;
                qBuf[qTail++] = seeds[s];
            }
            while (qHead < qTail)
            {
                int cur = qBuf[qHead++];
                int own = owner[cur];
                int x = cur % W, y = cur / W;
                for (int dir = 0; dir < 4; dir++)
                {
                    int nb = dir == 0 ? (x > 0 ? cur - 1 : -1)
                           : dir == 1 ? (x + 1 < W ? cur + 1 : -1)
                           : dir == 2 ? (y > 0 ? cur - W : -1)
                           : (y + 1 < H ? cur + W : -1);
                    if (nb < 0 || parentMask[nb] != expectedMaskVal || owner[nb] >= 0) continue;
                    owner[nb] = own;
                    qBuf[qTail++] = nb;
                }
            }
            for (int i = 0; i < cnt; i++)
            {
                int zIdx = list[i];
                if (owner[zIdx] >= 0) continue;
                int bx = zIdx % W, by = zIdx / W;
                int bestS = 0;
                float bestD2 = float.MaxValue;
                for (int s = 0; s < seeds.Count; s++)
                {
                    float dx = (seeds[s] % W) - bx, dy = (seeds[s] / W) - by;
                    float d2 = dx * dx + dy * dy;
                    if (d2 < bestD2) { bestD2 = d2; bestS = s; }
                }
                owner[zIdx] = baseId + bestS;
            }
        }

        /// <summary>
        /// Partitions every De Jure Duchy cleanly into 1..4 De Jure Counties (伯爵领, Tier 0),
        /// 1:1 aligned with real WorldBox Cities inside each Duchy (plus compact geographic counties
        /// in wilderness or large single-city duchies). Fast (&lt;3ms) and deterministic.
        /// </summary>
        public static List<DeJureTitle> BuildCountiesFromDuchies(
            ZoneCalculator zc, int W, int H, ushort[] zoneDuchy, List<DeJureTitle> duchies, out ushort[] zoneCounty)
        {
            List<DeJureTitle> counties = new List<DeJureTitle>();
            int n = W * H;
            zoneCounty = new ushort[n];
            if (zoneDuchy == null || zoneDuchy.Length != n || duchies == null || duchies.Count == 0) return counties;

            int D = duchies.Count;
            List<int>[] dZones = new List<int>[D];
            for (int d = 0; d < D; d++) dZones[d] = new List<int>(Math.Max(4, duchies[d].ZoneCount));
            for (int i = 0; i < n; i++)
            {
                int d = zoneDuchy[i] - 1;
                if (d >= 0 && d < D) dZones[d].Add(i);
            }

            // Capture real WorldBox city ownership per zone so Counties match actual cities cleanly
            long[] zoneCityId = new long[n];
            if (zc != null && zc.map != null)
            {
                for (int y = 0; y < H; y++)
                {
                    int row = y * W;
                    for (int x = 0; x < W; x++)
                    {
                        TileZone z = zc.map[x, y];
                        if (z != null && z.city != null && z.city.isAlive()) zoneCityId[row + x] = z.city.id;
                    }
                }
            }

            int[] owner = new int[n];
            for (int i = 0; i < n; i++) owner[i] = -1;
            int[] qBuf = new int[n];
            int nextCid = 0;

            for (int d = 0; d < D; d++)
            {
                List<int> list = dZones[d];
                int cnt = list.Count;
                if (cnt == 0) continue;

                // Small duchy (< 10 zones) -> 1 County unless 2 distinct real cities already share it
                Dictionary<long, List<int>> byCity = new Dictionary<long, List<int>>(4);
                for (int i = 0; i < cnt; i++)
                {
                    int zIdx = list[i];
                    long cid = zoneCityId[zIdx];
                    if (cid <= 0) continue;
                    List<int> cz;
                    if (!byCity.TryGetValue(cid, out cz)) { cz = new List<int>(8); byCity[cid] = cz; }
                    cz.Add(zIdx);
                }

                if (byCity.Count >= 2)
                {
                    // Multi-city Duchy: each living City inside this Duchy gets its own exact County,
                    // and any unclaimed gaps inside the Duchy flood from those City territories!
                    int qHead = 0, qTail = 0;
                    foreach (KeyValuePair<long, List<int>> kv in byCity)
                    {
                        int cid = nextCid++;
                        counties.Add(new DeJureTitle { Parent = d });
                        List<int> cz = kv.Value;
                        for (int i = 0; i < cz.Count; i++)
                        {
                            owner[cz[i]] = cid;
                            qBuf[qTail++] = cz[i];
                        }
                    }
                    // Multi-source BFS strictly within Duchy d to absorb any city-less border zones
                    while (qHead < qTail)
                    {
                        int cur = qBuf[qHead++];
                        int own = owner[cur];
                        int x = cur % W, y = cur / W;
                        for (int dir = 0; dir < 4; dir++)
                        {
                            int nb = dir == 0 ? (x > 0 ? cur - 1 : -1)
                                   : dir == 1 ? (x + 1 < W ? cur + 1 : -1)
                                   : dir == 2 ? (y > 0 ? cur - W : -1)
                                   : (y + 1 < H ? cur + W : -1);
                            if (nb < 0 || zoneDuchy[nb] != d + 1 || owner[nb] >= 0) continue;
                            owner[nb] = own;
                            qBuf[qTail++] = nb;
                        }
                    }
                    // Disconnected island pocket inside Duchy d -> attach to first county of this duchy
                    int fallbackC = counties.Count - 1;
                    for (int i = 0; i < cnt; i++) if (owner[list[i]] < 0) owner[list[i]] = fallbackC;
                }
                else
                {
                    // Single-city or wilderness Duchy -> cleanly subdivide into 2..4 compact geographic Counties
                    int desired = cnt < 10 ? 1 : Mathf.Clamp(Mathf.RoundToInt(cnt / 9.0f), 2, 4);
                    if (desired <= 1)
                    {
                        int cid = nextCid++;
                        counties.Add(new DeJureTitle { Parent = d });
                        for (int i = 0; i < cnt; i++) owner[list[i]] = cid;
                    }
                    else
                    {
                        List<int> seeds = new List<int>(desired);
                        // Pick first seed near city center (or duchy centroid)
                        int firstSeed = list[0];
                        float bestC = float.MaxValue;
                        for (int i = 0; i < cnt; i++)
                        {
                            int idx = list[i];
                            float dx = (idx % W) - duchies[d].Cx;
                            float dy = (idx / W) - duchies[d].Cy;
                            float dd = dx * dx + dy * dy;
                            if (dd < bestC) { bestC = dd; firstSeed = idx; }
                        }
                        seeds.Add(firstSeed);
                        while (seeds.Count < desired)
                        {
                            int best = -1;
                            float bestD2 = -1f;
                            for (int i = 0; i < cnt; i++)
                            {
                                float md = MinDistSqToList(list[i], seeds, W);
                                if (md > bestD2) { bestD2 = md; best = list[i]; }
                            }
                            if (best < 0 || bestD2 < 4f) break;
                            seeds.Add(best);
                        }

                        int qHead = 0, qTail = 0;
                        for (int s = 0; s < seeds.Count; s++)
                        {
                            int cid = nextCid++;
                            counties.Add(new DeJureTitle { Parent = d });
                            owner[seeds[s]] = cid;
                            qBuf[qTail++] = seeds[s];
                        }
                        while (qHead < qTail)
                        {
                            int cur = qBuf[qHead++];
                            int own = owner[cur];
                            int x = cur % W, y = cur / W;
                            for (int dir = 0; dir < 4; dir++)
                            {
                                int nb = dir == 0 ? (x > 0 ? cur - 1 : -1)
                                       : dir == 1 ? (x + 1 < W ? cur + 1 : -1)
                                       : dir == 2 ? (y > 0 ? cur - W : -1)
                                       : (y + 1 < H ? cur + W : -1);
                                if (nb < 0 || zoneDuchy[nb] != d + 1 || owner[nb] >= 0) continue;
                                owner[nb] = own;
                                qBuf[qTail++] = nb;
                            }
                        }
                        // Assign any disconnected islets to nearest county seed in this duchy
                        int baseC = nextCid - seeds.Count;
                        for (int i = 0; i < cnt; i++)
                        {
                            int zIdx = list[i];
                            if (owner[zIdx] >= 0) continue;
                            int bx = zIdx % W, by = zIdx / W;
                            int bestS = 0; float bestD2 = float.MaxValue;
                            for (int s = 0; s < seeds.Count; s++)
                            {
                                float dx = (seeds[s] % W) - bx, dy = (seeds[s] / W) - by;
                                float d2 = dx * dx + dy * dy;
                                if (d2 < bestD2) { bestD2 = d2; bestS = s; }
                            }
                            owner[zIdx] = baseC + bestS;
                        }
                    }
                }
            }

            int C = counties.Count;
            if (C > 65000) C = 65000;
            double[] sx = new double[C];
            double[] sy = new double[C];
            for (int i = 0; i < n; i++)
            {
                int c = owner[i];
                if (c < 0 || c >= C) continue;
                zoneCounty[i] = (ushort)(c + 1);
                counties[c].ZoneCount++;
                sx[c] += i % W;
                sy[c] += i / W;
            }
            for (int c = 0; c < C; c++)
            {
                int zcCnt = Math.Max(1, counties[c].ZoneCount);
                counties[c].Cx = (float)(sx[c] / zcCnt);
                counties[c].Cy = (float)(sy[c] / zcCnt);
            }
            return counties;
        }

        /// <summary>
        /// Groups De Jure Empires into 1..5 Continental De Jure Hegemonies (Tier 5: 霸权),
        /// setting each Empire's Parent index cleanly. Works for both procedural & historical maps!
        /// </summary>
        public static List<DeJureTitle> BuildHegemoniesFromEmpires(List<DeJureTitle> empires)
        {
            return BuildHegemoniesFromEmpires(empires, null);
        }

        private static List<DeJureTitle> BuildHegemoniesFromEmpires(List<DeJureTitle> empires, List<WeightedEdge>[] empAdj)
        {
            List<DeJureTitle> hegemonies = new List<DeJureTitle>();
            if (empires == null || empires.Count == 0) return hegemonies;

            int E = empires.Count;
            int[] hegOf = new int[E];
            for (int i = 0; i < E; i++) hegOf[i] = -1;

            // Target 2-4 empires per Hegemony (small maps with <=3 empires form 1 grand Hegemony; mega maps form 2-4!)
            int targetHegs = E <= 3 ? 1 : (E <= 6 ? 2 : (E <= 10 ? 3 : Mathf.Clamp(Mathf.RoundToInt(E / 3.2f), 3, 5)));
            int maxPerHeg = Mathf.Max(2, Mathf.CeilToInt((float)E / targetHegs));

            // Anchor-first: largest empires seed each continental Hegemony, spread apart spatially!
            int[] order = new int[E];
            for (int i = 0; i < E; i++) order[i] = i;
            Array.Sort(order, (a, b) =>
            {
                int c = empires[b].ZoneCount.CompareTo(empires[a].ZoneCount);
                return c != 0 ? c : a.CompareTo(b);
            });

            List<int> seeds = new List<int>(targetHegs);
            seeds.Add(order[0]);
            while (seeds.Count < targetHegs)
            {
                int best = -1;
                float bestScore = -1f;
                for (int oi = 0; oi < E; oi++)
                {
                    int cand = order[oi];
                    if (seeds.Contains(cand)) continue;
                    float minD2 = float.MaxValue;
                    for (int s = 0; s < seeds.Count; s++)
                    {
                        float dx = empires[cand].Cx - empires[seeds[s]].Cx;
                        float dy = empires[cand].Cy - empires[seeds[s]].Cy;
                        float d2 = dx * dx + dy * dy;
                        if (d2 < minD2) minD2 = d2;
                    }
                    // Prefer distant AND substantial empires as continental Hegemony anchors
                    float sc = Mathf.Sqrt(minD2) * Mathf.Sqrt(Mathf.Max(1, empires[cand].ZoneCount));
                    if (sc > bestScore) { bestScore = sc; best = cand; }
                }
                if (best < 0) break;
                seeds.Add(best);
            }

            int H = seeds.Count;
            int[] memberCount = new int[H];
            for (int h = 0; h < H; h++)
            {
                hegOf[seeds[h]] = h;
                memberCount[h] = 1;
            }

            // Assign remaining empires to their nearest/best-bordering Hegemony anchor
            for (int oi = 0; oi < E; oi++)
            {
                int e = order[oi];
                if (hegOf[e] >= 0) continue;
                int bestH = 0;
                float bestScore = float.NegativeInfinity;
                for (int h = 0; h < H; h++)
                {
                    float dx = empires[e].Cx - empires[seeds[h]].Cx;
                    float dy = empires[e].Cy - empires[seeds[h]].Cy;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy) + 5.0f;
                    float borderBonus = 1.0f;
                    if (empAdj != null && e < empAdj.Length)
                    {
                        for (int j = 0; j < empAdj[e].Count; j++)
                        {
                            if (hegOf[empAdj[e][j].To] == h) borderBonus += 1.6f;
                        }
                    }
                    float balPen = memberCount[h] >= maxPerHeg ? 0.45f : 1.0f;
                    float sc = (borderBonus * balPen) / dist;
                    if (sc > bestScore) { bestScore = sc; bestH = h; }
                }
                hegOf[e] = bestH;
                memberCount[bestH]++;
            }

            for (int h = 0; h < H; h++) hegemonies.Add(new DeJureTitle());
            double[] hx = new double[H];
            double[] hy = new double[H];
            int[] hz = new int[H];
            for (int e = 0; e < E; e++)
            {
                int h = hegOf[e];
                empires[e].Parent = h;
                hx[h] += empires[e].Cx * empires[e].ZoneCount;
                hy[h] += empires[e].Cy * empires[e].ZoneCount;
                hz[h] += empires[e].ZoneCount;
            }
            for (int h = 0; h < H; h++)
            {
                int zc5 = Math.Max(1, hz[h]);
                hegemonies[h].ZoneCount = hz[h];
                hegemonies[h].Cx = (float)(hx[h] / zc5);
                hegemonies[h].Cy = (float)(hy[h] / zc5);
            }
            return hegemonies;
        }

        // =====================================================================
        // Helpers: Restricted Flood, Weighted Adjacency, Anchor-First Clustering
        // =====================================================================

        private static bool TooCloseToList(int idx, List<int> list, int W, int minDist)
        {
            int x = idx % W, y = idx / W;
            int r2 = minDist * minDist;
            for (int i = 0; i < list.Count; i++)
            {
                int dx = (list[i] % W) - x;
                int dy = (list[i] / W) - y;
                if (dx * dx + dy * dy < r2) return true;
            }
            return false;
        }

        private static float MinDistSqToList(int idx, List<int> list, int W)
        {
            int x = idx % W, y = idx / W;
            float best = float.MaxValue;
            for (int i = 0; i < list.Count; i++)
            {
                float dx = (list[i] % W) - x;
                float dy = (list[i] / W) - y;
                float d2 = dx * dx + dy * dy;
                if (d2 < best) best = d2;
            }
            return best;
        }

        private static bool NearSeed(bool[] seedMap, int W, int H, int idx, int radius)
        {
            int x = idx % W, y = idx / W;
            int rSq = radius * radius;
            for (int dy = -radius; dy <= radius; dy++)
            {
                int py = y + dy;
                if (py < 0 || py >= H) continue;
                for (int dx = -radius; dx <= radius; dx++)
                {
                    if (dx * dx + dy * dy > rSq) continue;
                    int px = x + dx;
                    if (px < 0 || px >= W) continue;
                    if (seedMap[py * W + px]) return true;
                }
            }
            return false;
        }

        private static void FloodRestricted(
            MinHeap heap, int[] owner, float[] dist, bool[] land, float[] stepCost,
            long[] zoneKingdom, long allowedKingdom, int W, int H, float maxCost, bool onlyUnowned)
        {
            while (heap.Count > 0)
            {
                HeapItem it = heap.Pop();
                int cur = it.Node;
                if (it.Cost > dist[cur]) continue;
                int own = owner[cur];
                int x = cur % W;
                int y = cur / W;

                for (int dir = 0; dir < 4; dir++)
                {
                    int nb;
                    if (dir == 0) { if (x == 0) continue; nb = cur - 1; }
                    else if (dir == 1) { if (x == W - 1) continue; nb = cur + 1; }
                    else if (dir == 2) { if (y == 0) continue; nb = cur - W; }
                    else { if (y == H - 1) continue; nb = cur + W; }

                    if (!land[nb] || zoneKingdom[nb] != allowedKingdom) continue;
                    if (onlyUnowned && owner[nb] >= 0 && owner[nb] != own) continue;

                    float nd = it.Cost + stepCost[nb];
                    if (nd > maxCost) continue;
                    if (nd < dist[nb])
                    {
                        dist[nb] = nd;
                        owner[nb] = own;
                        heap.Push(nd, nb);
                    }
                }
            }
        }

        private static void MergeTinyInsideGroup(int[] owner, List<int> groupZones, int dStart, int dEnd, int minZones, int W, int H)
        {
            int span = dEnd - dStart;
            if (span <= 1) return;
            int[] cnt = new int[span];
            for (int i = 0; i < groupZones.Count; i++)
            {
                int o = owner[groupZones[i]];
                if (o >= dStart && o < dEnd) cnt[o - dStart]++;
            }

            Dictionary<int, int> border = new Dictionary<int, int>(4);
            for (int d = dStart; d < dEnd; d++)
            {
                if (cnt[d - dStart] == 0 || cnt[d - dStart] >= minZones) continue;
                border.Clear();
                for (int i = 0; i < groupZones.Count; i++)
                {
                    int idx = groupZones[i];
                    if (owner[idx] != d) continue;
                    int x = idx % W, y = idx / W;
                    AddBorderSameRange(owner, border, d, dStart, dEnd, x - 1, y, W, H);
                    AddBorderSameRange(owner, border, d, dStart, dEnd, x + 1, y, W, H);
                    AddBorderSameRange(owner, border, d, dStart, dEnd, x, y - 1, W, H);
                    AddBorderSameRange(owner, border, d, dStart, dEnd, x, y + 1, W, H);
                }
                int bestN = -1, bestC = 0;
                foreach (KeyValuePair<int, int> kv in border)
                {
                    if (cnt[kv.Key - dStart] > 0 && kv.Value > bestC) { bestC = kv.Value; bestN = kv.Key; }
                }
                if (bestN >= 0)
                {
                    for (int i = 0; i < groupZones.Count; i++)
                    {
                        if (owner[groupZones[i]] == d) owner[groupZones[i]] = bestN;
                    }
                    cnt[bestN - dStart] += cnt[d - dStart];
                    cnt[d - dStart] = 0;
                }
            }
        }

        private static void AddBorderSameRange(int[] owner, Dictionary<int, int> border, int self, int dStart, int dEnd, int x, int y, int W, int H)
        {
            if (x < 0 || y < 0 || x >= W || y >= H) return;
            int o = owner[y * W + x];
            if (o < dStart || o >= dEnd || o == self) return;
            int c; border.TryGetValue(o, out c);
            border[o] = c + 1;
        }

        private static List<WeightedEdge>[] BuildWeightedAdjacency(ushort[] zoneDuchy, float[] mountWeight, int total, int W, int H)
        {
            Dictionary<long, WeightedEdge> edgeMap = new Dictionary<long, WeightedEdge>(total * 4);
            for (int y = 0; y < H; y++)
            {
                int row = y * W;
                for (int x = 0; x < W; x++)
                {
                    int idx = row + x;
                    int a = zoneDuchy[idx] - 1;
                    if (a < 0) continue;
                    float ma = mountWeight[idx];
                    if (x + 1 < W)
                    {
                        int b = zoneDuchy[idx + 1] - 1;
                        if (b >= 0 && b != a) AccumEdge(edgeMap, a, b, 0.5f * (ma + mountWeight[idx + 1]));
                    }
                    if (y + 1 < H)
                    {
                        int b = zoneDuchy[idx + W] - 1;
                        if (b >= 0 && b != a) AccumEdge(edgeMap, a, b, 0.5f * (ma + mountWeight[idx + W]));
                    }
                }
            }
            return MapToAdjList(edgeMap, total);
        }

        private static List<WeightedEdge>[] BuildUpperAdjacency(List<DeJureTitle> lower, List<WeightedEdge>[] lowerAdj, int upperTotal)
        {
            Dictionary<long, WeightedEdge> edgeMap = new Dictionary<long, WeightedEdge>(upperTotal * 4);
            for (int i = 0; i < lower.Count; i++)
            {
                int pa = lower[i].Parent;
                if (pa < 0 || pa >= upperTotal) continue;
                List<WeightedEdge> edges = lowerAdj[i];
                for (int j = 0; j < edges.Count; j++)
                {
                    WeightedEdge e = edges[j];
                    if (e.IsSeaBridge) continue;
                    int pb = lower[e.To].Parent;
                    if (pb < 0 || pb >= upperTotal || pb == pa || pa > pb) continue;
                    long key = ((long)pa << 20) | (uint)pb;
                    WeightedEdge cur;
                    edgeMap.TryGetValue(key, out cur);
                    cur.BorderLen += e.BorderLen;
                    cur.MountSum += e.MountSum;
                    edgeMap[key] = cur;
                }
            }
            return MapToAdjList(edgeMap, upperTotal);
        }

        private static void AccumEdge(Dictionary<long, WeightedEdge> map, int a, int b, float m)
        {
            if (a > b) { int t = a; a = b; b = t; }
            long key = ((long)a << 20) | (uint)b;
            WeightedEdge e;
            map.TryGetValue(key, out e);
            e.BorderLen++;
            e.MountSum += m;
            map[key] = e;
        }

        private static List<WeightedEdge>[] MapToAdjList(Dictionary<long, WeightedEdge> edgeMap, int total)
        {
            List<WeightedEdge>[] adj = new List<WeightedEdge>[total];
            for (int i = 0; i < total; i++) adj[i] = new List<WeightedEdge>(6);
            foreach (KeyValuePair<long, WeightedEdge> kv in edgeMap)
            {
                int a = (int)(kv.Key >> 20);
                int b = (int)(kv.Key & 0xFFFFF);
                WeightedEdge ea = kv.Value; ea.To = b; adj[a].Add(ea);
                WeightedEdge eb = kv.Value; eb.To = a; adj[b].Add(eb);
            }
            return adj;
        }

        private static void BridgeIsolatedSubset(List<int> subset, List<DeJureTitle> nodes, List<WeightedEdge>[] adj, float maxDist)
        {
            HashSet<int> set = new HashSet<int>(subset);
            float maxSq = maxDist * maxDist;
            for (int i = 0; i < subset.Count; i++)
            {
                int a = subset[i];
                bool hasInSubset = false;
                for (int e = 0; e < adj[a].Count; e++) if (set.Contains(adj[a][e].To)) { hasInSubset = true; break; }
                if (hasInSubset) continue;
                int best = -1; float bestSq = maxSq;
                for (int j = 0; j < subset.Count; j++)
                {
                    int b = subset[j];
                    if (b == a) continue;
                    float dx = nodes[b].Cx - nodes[a].Cx, dy = nodes[b].Cy - nodes[a].Cy;
                    float d2 = dx * dx + dy * dy;
                    if (d2 < bestSq) { bestSq = d2; best = b; }
                }
                if (best >= 0)
                {
                    adj[a].Add(new WeightedEdge { To = best, BorderLen = 1, MountSum = 0.5f, IsSeaBridge = true });
                    adj[best].Add(new WeightedEdge { To = a, BorderLen = 1, MountSum = 0.5f, IsSeaBridge = true });
                }
            }
        }

        /// <summary>
        /// Splits a WorldBox Kingdom's duchies into contiguous regional components (so mainland Italy and
        /// overseas colony Libya do NOT get welded into one cross-Mediterranean De Jure Kingdom/Empire,
        /// while closely neighboring coastal islands within maxStraitDist stay attached to their mainland).
        /// Largest component is always returned first.
        /// </summary>
        private static List<List<int>> SplitIntoRegionalComponents(List<int> dList, List<DeJureTitle> duchies, List<WeightedEdge>[] dAdj, float maxStraitDist)
        {
            List<List<int>> comps = new List<List<int>>(2);
            if (dList == null || dList.Count == 0) return comps;
            if (dList.Count == 1) { comps.Add(new List<int>(dList)); return comps; }

            HashSet<int> set = new HashSet<int>(dList);
            HashSet<int> visited = new HashSet<int>();
            Queue<int> q = new Queue<int>();
            float straitSq = maxStraitDist * maxStraitDist;

            for (int i = 0; i < dList.Count; i++)
            {
                int start = dList[i];
                if (visited.Contains(start)) continue;
                List<int> comp = new List<int>(4);
                visited.Add(start);
                q.Enqueue(start);
                while (q.Count > 0)
                {
                    int u = q.Dequeue();
                    comp.Add(u);
                    // 1. Direct land neighbors in same WorldBox kingdom
                    List<WeightedEdge> edges = dAdj[u];
                    for (int e = 0; e < edges.Count; e++)
                    {
                        if (edges[e].IsSeaBridge) continue;
                        int v = edges[e].To;
                        if (set.Contains(v) && !visited.Contains(v))
                        {
                            visited.Add(v);
                            q.Enqueue(v);
                        }
                    }
                    // 2. Very narrow coastal strait (e.g. Sicily <-> Calabria, Scottish isles <-> Britain)
                    for (int j = 0; j < dList.Count; j++)
                    {
                        int v = dList[j];
                        if (visited.Contains(v)) continue;
                        float dx = duchies[v].Cx - duchies[u].Cx;
                        float dy = duchies[v].Cy - duchies[u].Cy;
                        if (dx * dx + dy * dy <= straitSq)
                        {
                            visited.Add(v);
                            q.Enqueue(v);
                        }
                    }
                }
                comps.Add(comp);
            }

            if (comps.Count > 1)
            {
                comps.Sort((a, b) =>
                {
                    int za = 0, zb = 0;
                    for (int i = 0; i < a.Count; i++) za += duchies[a[i]].ZoneCount;
                    for (int i = 0; i < b.Count; i++) zb += duchies[b[i]].ZoneCount;
                    return zb.CompareTo(za);
                });
            }
            return comps;
        }

        /// <summary>
        /// Connects small sea-isolated island Kingdoms (like Ireland, Iceland, Sardinia, Cyprus) to their
        /// closest coastal Kingdom using actual coast-to-coast zone distance so they NEVER become tiny
        /// standalone "Ireland Empire" orphans, while leaving substantial island powers (Great Britain) independent!
        /// </summary>
        private static void BridgeSmallIsolatedIslandsByCoast(
            List<DeJureTitle> kingdoms, ushort[] zoneDuchy, List<DeJureTitle> duchies,
            List<WeightedEdge>[] kAdj, int W, int H, float maxIslandZones, float maxSeaDist)
        {
            int K = kingdoms.Count;
            if (K <= 1) return;

            // Collect coastal boundary zones per De Jure Kingdom (subsampled cleanly for O(coast) speed)
            List<int>[] coastZones = new List<int>[K];
            for (int k = 0; k < K; k++) coastZones[k] = new List<int>(16);

            for (int y = 0; y < H; y++)
            {
                int row = y * W;
                for (int x = 0; x < W; x++)
                {
                    int idx = row + x;
                    int d = zoneDuchy[idx] - 1;
                    if (d < 0) continue;
                    int k = duchies[d].Parent;
                    if (k < 0 || k >= K) continue;
                    bool isCoast = (x > 0 && zoneDuchy[idx - 1] == 0) || (x + 1 < W && zoneDuchy[idx + 1] == 0)
                                || (y > 0 && zoneDuchy[idx - W] == 0) || (y + 1 < H && zoneDuchy[idx + W] == 0);
                    if (isCoast) coastZones[k].Add(idx);
                }
            }

            float maxSq = maxSeaDist * maxSeaDist;
            for (int i = 0; i < K; i++)
            {
                // Only bridge isolated islands (0 land neighbors) below maxIslandZones
                if (kAdj[i].Count > 0 || kingdoms[i].ZoneCount > maxIslandZones) continue;
                List<int> ci = coastZones[i];
                int stepI = Math.Max(1, ci.Count / 28);

                int best = -1;
                float bestSq = maxSq;
                for (int j = 0; j < K; j++)
                {
                    if (j == i) continue;
                    // Prefer bridging into a larger neighbor (e.g. Ireland -> Great Britain)
                    if (kingdoms[j].ZoneCount < kingdoms[i].ZoneCount * 0.85f) continue;

                    List<int> cj = coastZones[j];
                    if (ci.Count > 0 && cj.Count > 0)
                    {
                        int stepJ = Math.Max(1, cj.Count / 28);
                        for (int a = 0; a < ci.Count; a += stepI)
                        {
                            int ax = ci[a] % W, ay = ci[a] / W;
                            for (int b = 0; b < cj.Count; b += stepJ)
                            {
                                float dx = (cj[b] % W) - ax;
                                float dy = (cj[b] / W) - ay;
                                float d2 = dx * dx + dy * dy;
                                if (d2 < bestSq) { bestSq = d2; best = j; }
                            }
                        }
                    }
                    else
                    {
                        float dx = kingdoms[j].Cx - kingdoms[i].Cx;
                        float dy = kingdoms[j].Cy - kingdoms[i].Cy;
                        float d2 = dx * dx + dy * dy;
                        if (d2 < bestSq) { bestSq = d2; best = j; }
                    }
                }
                if (best >= 0)
                {
                    kAdj[i].Add(new WeightedEdge { To = best, BorderLen = 3, MountSum = 0.2f, IsSeaBridge = true });
                    kAdj[best].Add(new WeightedEdge { To = i, BorderLen = 3, MountSum = 0.2f, IsSeaBridge = true });
                }
            }
        }

        private static int ClusterSubsetBorderAware(
            List<int> subset, List<DeJureTitle> nodes, List<WeightedEdge>[] adj,
            long[] srcKing, long[] srcCult, int minSize, int maxSize, float targetZones,
            int[] outGroupOf, int baseGroupId, int seed)
        {
            HashSet<int> allowed = new HashSet<int>(subset);
            // Seed from largest/central nodes first rather than bottom-left corner
            List<int> order = new List<int>(subset);
            order.Sort((a, b) =>
            {
                int c = nodes[b].ZoneCount.CompareTo(nodes[a].ZoneCount);
                return c != 0 ? c : a.CompareTo(b);
            });

            int created = 0;
            List<int> members = new List<int>(maxSize + 2);
            List<int> groupZoneTotals = new List<int>(32);

            for (int oi = 0; oi < order.Count; oi++)
            {
                int start = order[oi];
                if (outGroupOf[start] >= 0) continue;

                int gid = baseGroupId + created;
                created++;
                members.Clear();
                members.Add(start);
                outGroupOf[start] = gid;
                int curZones = nodes[start].ZoneCount;
                float cx = nodes[start].Cx, cy = nodes[start].Cy;
                long seedCult = srcCult != null ? srcCult[start] : 0;

                while (members.Count < maxSize && curZones < targetZones)
                {
                    int best = -1;
                    float bestScore = -1f;
                    for (int m = 0; m < members.Count; m++)
                    {
                        List<WeightedEdge> edges = adj[members[m]];
                        for (int e = 0; e < edges.Count; e++)
                        {
                            WeightedEdge we = edges[e];
                            int cand = we.To;
                            if (!allowed.Contains(cand) || outGroupOf[cand] >= 0) continue;
                            float avgMount = we.MountSum / Mathf.Max(1, we.BorderLen);
                            float dx = nodes[cand].Cx - cx, dy = nodes[cand].Cy - cy;
                            float distVal = Mathf.Sqrt(dx * dx + dy * dy) + 3.0f;
                            float borderScore = (we.BorderLen + 1.0f) / (1.0f + avgMount * 3.0f);
                            if (we.IsSeaBridge) borderScore *= 0.25f;
                            float cultMul = (seedCult != 0 && srcCult != null && srcCult[cand] == seedCult) ? 2.6f : 1.0f;
                            float score = (borderScore * cultMul) / distVal;
                            if (score > bestScore) { bestScore = score; best = cand; }
                        }
                    }
                    if (best < 0) break;
                    members.Add(best);
                    outGroupOf[best] = gid;
                    curZones += nodes[best].ZoneCount;
                    double sx = 0, sy = 0, sw = 0;
                    for (int m = 0; m < members.Count; m++)
                    {
                        int zc = Math.Max(1, nodes[members[m]].ZoneCount);
                        sx += nodes[members[m]].Cx * zc; sy += nodes[members[m]].Cy * zc; sw += zc;
                    }
                    cx = (float)(sx / sw); cy = (float)(sy / sw);
                }
                groupZoneTotals.Add(curZones);
            }

            // Fold tiny 1-node orphans into their best-bordering neighbor inside the same subset
            if (minSize > 1)
            {
                for (int oi = 0; oi < order.Count; oi++)
                {
                    int u = order[oi];
                    int g = outGroupOf[u];
                    int gMembers = 0;
                    for (int j = 0; j < subset.Count; j++) if (outGroupOf[subset[j]] == g) gMembers++;
                    if (gMembers >= minSize) continue;

                    int bestG = -1; float bestScore = -1f;
                    List<WeightedEdge> edges = adj[u];
                    for (int e = 0; e < edges.Count; e++)
                    {
                        int v = edges[e].To;
                        if (!allowed.Contains(v)) continue;
                        int ng = outGroupOf[v];
                        if (ng < 0 || ng == g) continue;
                        float avgM = edges[e].MountSum / Mathf.Max(1, edges[e].BorderLen);
                        float sc = (edges[e].BorderLen + 0.5f) / (1.0f + avgM * 2.5f);
                        if (sc > bestScore) { bestScore = sc; bestG = ng; }
                    }
                    if (bestG >= 0) outGroupOf[u] = bestG;
                }
            }

            // Compact group IDs produced in this subset
            Dictionary<int, int> remap = new Dictionary<int, int>(created);
            int compactCnt = 0;
            for (int i = 0; i < subset.Count; i++)
            {
                int oldG = outGroupOf[subset[i]];
                int newG;
                if (!remap.TryGetValue(oldG, out newG))
                {
                    newG = baseGroupId + compactCnt++;
                    remap[oldG] = newG;
                }
                outGroupOf[subset[i]] = newG;
            }
            return compactCnt;
        }

        /// <summary>
        /// Simultaneous Multi-Anchor Geopolitical Empire Clustering (v5):
        ///   - Phase A: Pre-locks ALL major regional powers (largest well-separated Kingdoms: Germany, France,
        ///     Spain, Italy, Britain, Poland, Turkey, Sweden, Soviet, North Africa...) as Empire Anchors FIRST,
        ///     so one giant can NEVER swallow a neighboring major power (e.g. France eating Germany) before it seeds!
        ///   - Phase B: Iteratively expands ALL locked Empires in parallel by strongest border/culture/mountain affinity,
        ///     assigning smaller regional Kingdoms (Benelux, Austria, Czech, Denmark, Baltics, Balkans, Portugal, Ireland...)
        ///     to their most natural geopolitical Empire!
        ///   - Phase C: Guarantees any tiny micro-island / orphan empire (< 28% target) folds cleanly into its
        ///     nearest coastal/land Empire (e.g. Ireland -> Great Britain Empire, NEVER an "Ireland Empire"!).
        /// </summary>
        private static int[] ClusterEmpiresSimultaneousAnchors(
            List<DeJureTitle> kingdoms, List<WeightedEdge>[] kAdj,
            long[] kingSrcRealRealm, long[] kingCult, float targetEmpireZones, int seed)
        {
            int K = kingdoms.Count;
            int[] empOf = new int[K];
            for (int i = 0; i < K; i++) empOf[i] = -1;
            if (K == 0) return empOf;

            int totalLand = 0;
            for (int i = 0; i < K; i++) totalLand += kingdoms[i].ZoneCount;
            float avgK = (float)totalLand / Math.Max(1, K);

            int[] order = new int[K];
            for (int i = 0; i < K; i++) order[i] = i;
            Array.Sort(order, (a, b) =>
            {
                int c = kingdoms[b].ZoneCount.CompareTo(kingdoms[a].ZoneCount);
                return c != 0 ? c : a.CompareTo(b);
            });

            // Count distinct major kingdoms (substantial real countries or regional cores)
            int desiredAnchors = Mathf.Clamp(Mathf.RoundToInt(totalLand / Mathf.Max(1f, targetEmpireZones * 0.92f)), 3, Math.Min(K, 15));
            float majorMinZones = Mathf.Max(targetEmpireZones * 0.22f, avgK * 0.68f);

            List<int> anchorK = new List<int>(desiredAnchors + 4);
            List<int> empZones = new List<int>(desiredAnchors + 4);
            List<double> empSumX = new List<double>(desiredAnchors + 4);
            List<double> empSumY = new List<double>(desiredAnchors + 4);
            List<float> empMinX = new List<float>(desiredAnchors + 4);
            List<float> empMaxX = new List<float>(desiredAnchors + 4);
            List<float> empMinY = new List<float>(desiredAnchors + 4);
            List<float> empMaxY = new List<float>(desiredAnchors + 4);
            List<long> empSeedCult = new List<long>(desiredAnchors + 4);
            List<int> empMemberCount = new List<int>(desiredAnchors + 4);
            HashSet<long> anchoredRealSuperStates = new HashSet<long>();

            // Helper to claim an anchor + all land-connected sub-kingdoms of the EXACT same WorldBox super-state
            Action<int> claimAnchor = (int seedK) =>
            {
                int eid = anchorK.Count;
                anchorK.Add(seedK);
                empOf[seedK] = eid;
                int ez = kingdoms[seedK].ZoneCount;
                double sx = kingdoms[seedK].Cx * ez;
                double sy = kingdoms[seedK].Cy * ez;
                float mnx = kingdoms[seedK].Cx, mxx = kingdoms[seedK].Cx;
                float mny = kingdoms[seedK].Cy, mxy = kingdoms[seedK].Cy;
                int mc = 1;
                long srk = (kingSrcRealRealm != null && seedK < kingSrcRealRealm.Length) ? kingSrcRealRealm[seedK] : 0L;
                long sc = (kingCult != null && seedK < kingCult.Length) ? kingCult[seedK] : 0L;
                if (srk != 0L) anchoredRealSuperStates.Add(srk);

                if (srk != 0L)
                {
                    Queue<int> q = new Queue<int>();
                    q.Enqueue(seedK);
                    while (q.Count > 0)
                    {
                        int u = q.Dequeue();
                        List<WeightedEdge> edges = kAdj[u];
                        for (int e = 0; e < edges.Count; e++)
                        {
                            if (edges[e].IsSeaBridge) continue;
                            int v = edges[e].To;
                            if (empOf[v] >= 0) continue;
                            if (kingSrcRealRealm[v] == srk)
                            {
                                empOf[v] = eid;
                                int vz = kingdoms[v].ZoneCount;
                                ez += vz;
                                sx += kingdoms[v].Cx * vz;
                                sy += kingdoms[v].Cy * vz;
                                if (kingdoms[v].Cx < mnx) mnx = kingdoms[v].Cx;
                                if (kingdoms[v].Cx > mxx) mxx = kingdoms[v].Cx;
                                if (kingdoms[v].Cy < mny) mny = kingdoms[v].Cy;
                                if (kingdoms[v].Cy > mxy) mxy = kingdoms[v].Cy;
                                mc++;
                                q.Enqueue(v);
                            }
                        }
                    }
                }
                empZones.Add(ez);
                empSumX.Add(sx);
                empSumY.Add(sy);
                empMinX.Add(mnx); empMaxX.Add(mxx);
                empMinY.Add(mny); empMaxY.Add(mxy);
                empSeedCult.Add(sc);
                empMemberCount.Add(mc);
            };

            // ---- Phase A1: Lock every truly major regional power (e.g. Soviet, France, Germany, Spain, Turkey, Poland, Britain, Italy, Sweden)
            // using area * spatial-separation so neighboring powers (France & Germany!) BOTH become anchors! ----
            float minAnchorSep = Mathf.Sqrt(Mathf.Max(16f, targetEmpireZones)) * 0.58f;
            float minAnchorSepSq = minAnchorSep * minAnchorSep;

            // Always lock the #1 largest realm first
            claimAnchor(order[0]);

            while (anchorK.Count < desiredAnchors)
            {
                int best = -1;
                float bestScore = -1f;
                for (int oi = 0; oi < K; oi++)
                {
                    int cand = order[oi];
                    if (empOf[cand] >= 0) continue;
                    // Never promote a tiny island or micro-duchy to an Empire anchor
                    if (kingdoms[cand].ZoneCount < majorMinZones) continue;
                    long srk = (kingSrcRealRealm != null && cand < kingSrcRealRealm.Length) ? kingSrcRealRealm[cand] : 0L;
                    if (srk != 0L && anchoredRealSuperStates.Contains(srk)) continue;

                    // Compute nearest existing anchor distance
                    float minD2 = float.MaxValue;
                    for (int a = 0; a < anchorK.Count; a++)
                    {
                        float dx = kingdoms[cand].Cx - kingdoms[anchorK[a]].Cx;
                        float dy = kingdoms[cand].Cy - kingdoms[anchorK[a]].Cy;
                        float d2 = dx * dx + dy * dy;
                        if (d2 < minD2) minD2 = d2;
                    }
                    if (minD2 < minAnchorSepSq) continue;

                    // Bonus if separated from existing anchors by sea (Great Britain!) or strong mountains (Alps/Pyrenees!)
                    bool directFlatLandNeighborOfAnchor = false;
                    List<WeightedEdge> edges = kAdj[cand];
                    for (int e = 0; e < edges.Count; e++)
                    {
                        if (edges[e].IsSeaBridge) continue;
                        int nbE = empOf[edges[e].To];
                        if (nbE >= 0)
                        {
                            float avgM = edges[e].MountSum / Mathf.Max(1, edges[e].BorderLen);
                            if (avgM < 0.35f) directFlatLandNeighborOfAnchor = true;
                        }
                    }

                    // Major real powers (>= 38% targetEmpireZones, e.g. Germany next to France!) STILL score high!
                    float powerWeight = Mathf.Pow(Mathf.Max(1f, kingdoms[cand].ZoneCount), 0.72f);
                    float sepWeight = Mathf.Sqrt(minD2);
                    float barrierBonus = directFlatLandNeighborOfAnchor ? 0.85f : 1.25f;
                    float sc = powerWeight * sepWeight * barrierBonus;
                    if (sc > bestScore) { bestScore = sc; best = cand; }
                }
                if (best < 0) break;
                claimAnchor(best);
            }

            // ---- Phase B: Compactness-Aware Simultaneous Multi-Edge Expansion ----
            // Aggregates ALL shared borders per candidate Empire, measures distance to the growing Empire centroid,
            // penalizes bounding-box elongation (kills thin E-W Germany fingers & N-S Poland dumbbells!),
            // and tones down culture multiplier so geography & compactness govern natural CK3 borders!
            Dictionary<int, float> borderByEmp = new Dictionary<int, float>(8);
            Dictionary<int, float> mountByEmp = new Dictionary<int, float>(8);
            Dictionary<int, bool> seaOnlyByEmp = new Dictionary<int, bool>(8);
            HashSet<int> anchorSet = new HashSet<int>(anchorK);

            bool progress = true;
            while (progress)
            {
                progress = false;
                int bestCand = -1;
                int bestEmp = -1;
                float bestScore = float.NegativeInfinity;

                for (int k = 0; k < K; k++)
                {
                    if (empOf[k] >= 0) continue;
                    List<WeightedEdge> edges = kAdj[k];
                    if (edges == null || edges.Count == 0) continue;

                    borderByEmp.Clear();
                    mountByEmp.Clear();
                    seaOnlyByEmp.Clear();

                    float totalLandBorder = 0f;
                    bool kIsSeaOnly = true;
                    for (int e = 0; e < edges.Count; e++)
                    {
                        WeightedEdge we = edges[e];
                        if (!we.IsSeaBridge) { kIsSeaOnly = false; totalLandBorder += we.BorderLen; }
                        int ne = empOf[we.To];
                        if (ne < 0) continue;

                        float prevB, prevM;
                        bool prevSea;
                        borderByEmp.TryGetValue(ne, out prevB);
                        mountByEmp.TryGetValue(ne, out prevM);
                        bool hadEntry = seaOnlyByEmp.TryGetValue(ne, out prevSea);

                        borderByEmp[ne] = prevB + we.BorderLen;
                        mountByEmp[ne] = prevM + we.MountSum;
                        seaOnlyByEmp[ne] = hadEntry ? (prevSea && we.IsSeaBridge) : we.IsSeaBridge;
                    }
                    if (borderByEmp.Count == 0) continue;

                    float kx = kingdoms[k].Cx;
                    float ky = kingdoms[k].Cy;
                    foreach (KeyValuePair<int, float> kv in borderByEmp)
                    {
                        int ne = kv.Key;
                        float sharedB = kv.Value;
                        float avgMount = mountByEmp[ne] / Mathf.Max(1f, sharedB);
                        float mountPenalty = 1.0f + avgMount * 6.5f;

                        // Dynamic Empire centroid blended with original anchor (65% centroid / 35% anchor)
                        float ezf = Mathf.Max(1f, empZones[ne]);
                        float ecx = (float)(empSumX[ne] / ezf);
                        float ecy = (float)(empSumY[ne] / ezf);
                        int seedK = anchorK[ne];
                        float refX = ecx * 0.65f + kingdoms[seedK].Cx * 0.35f;
                        float refY = ecy * 0.65f + kingdoms[seedK].Cy * 0.35f;
                        float dx = kx - refX;
                        float dy = ky - refY;
                        float distVal = Mathf.Sqrt(dx * dx + dy * dy) + 4.5f;
                        float distPenalty = Mathf.Pow(distVal, 1.55f);

                        // Compactness bonus: strongly favors kingdoms nestled inside / surrounded by this Empire!
                        float wrapRatio = sharedB / Mathf.Max(1f, totalLandBorder);
                        float compactMul = 0.45f + 1.65f * Mathf.Clamp01(wrapRatio);

                        // Aspect-ratio elongation penalty: stops skinny horizontal strips & vertical dumbbells!
                        float nMinX = Mathf.Min(empMinX[ne], kx);
                        float nMaxX = Mathf.Max(empMaxX[ne], kx);
                        float nMinY = Mathf.Min(empMinY[ne], ky);
                        float nMaxY = Mathf.Max(empMaxY[ne], ky);
                        float spanX = Mathf.Max(6f, nMaxX - nMinX);
                        float spanY = Mathf.Max(6f, nMaxY - nMinY);
                        float newAspect = Mathf.Max(spanX / spanY, spanY / spanX);
                        float aspectPenalty = newAspect > 1.75f ? (1.0f / (1.0f + (newAspect - 1.75f) * 0.72f)) : 1.0f;

                        // Mild culture affinity (nudges ties instead of distorting geography into finger-poking corridors!)
                        float cultMul = (kingCult[k] != 0 && empSeedCult[ne] == kingCult[k]) ? 1.45f : 1.0f;
                        bool isSeaOnlyEdge = seaOnlyByEmp[ne];
                        float seaMul = isSeaOnlyEdge ? (kIsSeaOnly ? 1.15f : 0.14f) : 1.0f;

                        float fillRatio = ezf / Mathf.Max(1f, targetEmpireZones);
                        float sizeBal = 1.0f / (0.65f + fillRatio * fillRatio * 0.95f);
                        if (empMemberCount[ne] >= 6) sizeBal *= 0.42f;

                        float sc = ((sharedB + 1.0f) * compactMul * aspectPenalty * cultMul * seaMul * sizeBal) / (mountPenalty * distPenalty);
                        if (sc > bestScore)
                        {
                            bestScore = sc;
                            bestCand = k;
                            bestEmp = ne;
                        }
                    }
                }

                if (bestCand >= 0 && bestEmp >= 0)
                {
                    int kz = kingdoms[bestCand].ZoneCount;
                    float kx = kingdoms[bestCand].Cx;
                    float ky = kingdoms[bestCand].Cy;
                    empOf[bestCand] = bestEmp;
                    empZones[bestEmp] += kz;
                    empSumX[bestEmp] += kx * kz;
                    empSumY[bestEmp] += ky * kz;
                    if (kx < empMinX[bestEmp]) empMinX[bestEmp] = kx;
                    if (kx > empMaxX[bestEmp]) empMaxX[bestEmp] = kx;
                    if (ky < empMinY[bestEmp]) empMinY[bestEmp] = ky;
                    if (ky > empMaxY[bestEmp]) empMaxY[bestEmp] = ky;
                    empMemberCount[bestEmp]++;
                    progress = true;
                }
            }

            // ---- Phase B2: 2 Deterministic Connectivity-Preserving Compactness Swap Passes ----
            // Heals any jagged peninsulas / finger-like intrusions (e.g. Germany poking into Poland or Poland into Greece!)
            for (int pass = 0; pass < 2; pass++)
            {
                bool anySwap = false;
                for (int k = 0; k < K; k++)
                {
                    int curE = empOf[k];
                    if (curE < 0 || anchorSet.Contains(k)) continue;
                    // Do not break apart a WorldBox super-state's core anchor
                    long srk = (kingSrcRealRealm != null && k < kingSrcRealRealm.Length) ? kingSrcRealRealm[k] : 0L;
                    if (srk != 0L && srk == kingSrcRealRealm[anchorK[curE]]) continue;

                    List<WeightedEdge> edges = kAdj[k];
                    if (edges == null || edges.Count == 0) continue;

                    borderByEmp.Clear();
                    mountByEmp.Clear();
                    for (int e = 0; e < edges.Count; e++)
                    {
                        WeightedEdge we = edges[e];
                        if (we.IsSeaBridge) continue;
                        int ne = empOf[we.To];
                        if (ne < 0) continue;
                        float pb, pm;
                        borderByEmp.TryGetValue(ne, out pb);
                        mountByEmp.TryGetValue(ne, out pm);
                        borderByEmp[ne] = pb + we.BorderLen;
                        mountByEmp[ne] = pm + we.MountSum;
                    }
                    if (!borderByEmp.ContainsKey(curE) || borderByEmp.Count < 2) continue;

                    float kx = kingdoms[k].Cx, ky = kingdoms[k].Cy;
                    int kz = kingdoms[k].ZoneCount;

                    // Helper score (pure compactness + mountain + centroid distance + mild culture)
                    float curB = borderByEmp[curE];
                    float curM = 1.0f + (mountByEmp[curE] / Mathf.Max(1f, curB)) * 6.0f;
                    float curEz = Mathf.Max(1f, empZones[curE] - kz);
                    float curCx = (float)((empSumX[curE] - kx * kz) / curEz);
                    float curCy = (float)((empSumY[curE] - ky * kz) / curEz);
                    float curD = Mathf.Pow(Mathf.Sqrt((kx - curCx) * (kx - curCx) + (ky - curCy) * (ky - curCy)) + 4.5f, 1.45f);
                    float curCult = (kingCult[k] != 0 && empSeedCult[curE] == kingCult[k]) ? 1.30f : 1.0f;
                    float curScore = ((curB + 1.0f) * curCult) / (curM * curD);

                    int bestAlt = -1;
                    float bestAltScore = curScore * 1.18f; // Hysteresis prevents border oscillation!
                    foreach (KeyValuePair<int, float> kv in borderByEmp)
                    {
                        int ne = kv.Key;
                        if (ne == curE) continue;
                        float ab = kv.Value;
                        float am = 1.0f + (mountByEmp[ne] / Mathf.Max(1f, ab)) * 6.0f;
                        float aEz = Mathf.Max(1f, empZones[ne]);
                        float aCx = (float)(empSumX[ne] / aEz);
                        float aCy = (float)(empSumY[ne] / aEz);
                        float aD = Mathf.Pow(Mathf.Sqrt((kx - aCx) * (kx - aCx) + (ky - aCy) * (ky - aCy)) + 4.5f, 1.45f);
                        float aCult = (kingCult[k] != 0 && empSeedCult[ne] == kingCult[k]) ? 1.30f : 1.0f;
                        float aScore = ((ab + 1.0f) * aCult) / (am * aD);
                        if (aScore > bestAltScore) { bestAltScore = aScore; bestAlt = ne; }
                    }

                    if (bestAlt < 0) continue;

                    // Verify removing k keeps curE connected (BFS from anchorK[curE])
                    empOf[k] = bestAlt;
                    if (!IsEmpireLandConnected(curE, anchorK[curE], empOf, kAdj, K))
                    {
                        empOf[k] = curE;
                        continue;
                    }

                    empZones[curE] -= kz;
                    empSumX[curE] -= kx * kz;
                    empSumY[curE] -= ky * kz;
                    empMemberCount[curE]--;

                    empZones[bestAlt] += kz;
                    empSumX[bestAlt] += kx * kz;
                    empSumY[bestAlt] += ky * kz;
                    empMemberCount[bestAlt]++;
                    anySwap = true;
                }
                if (!anySwap) break;
            }

            // ---- Phase C: Handle any remaining disconnected islands/components ----
            // Substantial isolated islands (>= 28% target, e.g. Great Britain if not already anchored) get their own Empire;
            // tiny isolated islands (e.g. Ireland, Iceland, Cyprus) ALWAYS fold into their nearest Empire!
            for (int oi = 0; oi < K; oi++)
            {
                int k = order[oi];
                if (empOf[k] >= 0) continue;
                if (kingdoms[k].ZoneCount >= targetEmpireZones * 0.28f)
                {
                    claimAnchor(k);
                    // Pull any small islands bridged to this newly-anchored island power (e.g. Ireland -> Britain!)
                    List<WeightedEdge> edges = kAdj[k];
                    for (int e = 0; e < edges.Count; e++)
                    {
                        int nb = edges[e].To;
                        if (empOf[nb] < 0)
                        {
                            empOf[nb] = empOf[k];
                            empZones[empOf[k]] += kingdoms[nb].ZoneCount;
                            empMemberCount[empOf[k]]++;
                        }
                    }
                }
                else
                {
                    int nearestE = 0;
                    float bestD2 = float.MaxValue;
                    for (int e = 0; e < anchorK.Count; e++)
                    {
                        float dx = kingdoms[k].Cx - kingdoms[anchorK[e]].Cx;
                        float dy = kingdoms[k].Cy - kingdoms[anchorK[e]].Cy;
                        float d2 = dx * dx + dy * dy;
                        if (d2 < bestD2) { bestD2 = d2; nearestE = e; }
                    }
                    empOf[k] = nearestE;
                    empZones[nearestE] += kingdoms[k].ZoneCount;
                    empMemberCount[nearestE]++;
                }
            }

            // ---- Phase D: Final safeguard — fold any tiny leftover Empire (< 26% target) into best neighbor/nearest Empire ----
            for (int e = 0; e < anchorK.Count; e++)
            {
                if (empZones[e] <= 0 || empZones[e] >= targetEmpireZones * 0.26f) continue;
                int repK = anchorK[e];
                int bestTarget = -1;
                float bestScore = float.NegativeInfinity;
                List<WeightedEdge> edges = kAdj[repK];
                for (int j = 0; j < edges.Count; j++)
                {
                    int ne = empOf[edges[j].To];
                    if (ne < 0 || ne == e || empZones[ne] <= 0) continue;
                    float sc = (edges[j].BorderLen + 1.0f) / (1.0f + edges[j].MountSum);
                    if (sc > bestScore) { bestScore = sc; bestTarget = ne; }
                }
                if (bestTarget < 0)
                {
                    float bestD2 = float.MaxValue;
                    for (int ne = 0; ne < anchorK.Count; ne++)
                    {
                        if (ne == e || empZones[ne] <= 0) continue;
                        float dx = kingdoms[repK].Cx - kingdoms[anchorK[ne]].Cx;
                        float dy = kingdoms[repK].Cy - kingdoms[anchorK[ne]].Cy;
                        float d2 = dx * dx + dy * dy;
                        if (d2 < bestD2) { bestD2 = d2; bestTarget = ne; }
                    }
                }
                if (bestTarget >= 0)
                {
                    for (int k = 0; k < K; k++)
                    {
                        if (empOf[k] == e) empOf[k] = bestTarget;
                    }
                    empZones[bestTarget] += empZones[e];
                    empZones[e] = 0;
                }
            }

            // Compact empire IDs
            Dictionary<int, int> remap = new Dictionary<int, int>(anchorK.Count);
            int nextE = 0;
            for (int k = 0; k < K; k++)
            {
                int oldE = empOf[k];
                int newE;
                if (!remap.TryGetValue(oldE, out newE)) { newE = nextE++; remap[oldE] = newE; }
                empOf[k] = newE;
            }
            return empOf;
        }

        private static bool IsEmpireLandConnected(int empId, int anchorIdx, int[] empOf, List<WeightedEdge>[] kAdj, int K)
        {
            int total = 0;
            for (int i = 0; i < K; i++) if (empOf[i] == empId) total++;
            if (total <= 1) return true;
            if (anchorIdx < 0 || empOf[anchorIdx] != empId) return false;

            HashSet<int> visited = new HashSet<int>();
            Queue<int> q = new Queue<int>();
            visited.Add(anchorIdx);
            q.Enqueue(anchorIdx);
            while (q.Count > 0)
            {
                int u = q.Dequeue();
                List<WeightedEdge> edges = kAdj[u];
                if (edges == null) continue;
                for (int i = 0; i < edges.Count; i++)
                {
                    int v = edges[i].To;
                    if (empOf[v] == empId && visited.Add(v)) q.Enqueue(v);
                }
            }
            return visited.Count == total;
        }
    }
}
