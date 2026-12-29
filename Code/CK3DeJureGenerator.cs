using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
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
    /// Terrain survey and shortest-path catchments respect existing realms and towns.
    /// Above the duchy tier, shared border quality, culture and realm affinity decide
    /// regional groupings. Historical upper borders remain authoritative on import.
    /// </summary>
    internal static class CK3DeJureGenerator
    {
        private struct WeightedEdge
        {
            public int To;
            public int BorderLen;
            public float BarrierSum;
            public bool IsSeaBridge;
        }

        private static int Clamp(int value, int min, int max) { return Math.Min(max, Math.Max(min, value)); }
        private static float Clamp(float value, float min, float max) { return Math.Min(max, Math.Max(min, value)); }

        internal static bool Generate(
            CK3TerrainSurvey terrain, List<int> citySeedZones, int worldSeed,
            out ushort[] zoneDuchy, out List<DeJureTitle> duchies,
            out List<DeJureTitle> kingdoms, out List<DeJureTitle> empires,
            out List<DeJureTitle> hegemonies)
        {
            int W = terrain.Width, H = terrain.Height;
            zoneDuchy = new ushort[W * H];
            duchies = new List<DeJureTitle>();
            kingdoms = new List<DeJureTitle>();
            empires = new List<DeJureTitle>();
            hegemonies = new List<DeJureTitle>();

            var areas = new Dictionary<long, List<int>>();
            int landCount = 0;
            for (int z = 0; z < zoneDuchy.Length; z++)
            {
                if (!terrain.Habitable(z)) continue;
                long realm = terrain.Realm[z];
                List<int> cells;
                if (!areas.TryGetValue(realm, out cells)) areas[realm] = cells = new List<int>();
                cells.Add(z);
                landCount++;
            }
            // A virgin ocean is a valid, editable register. An empty map with
            // retired titles is distinct: the player intentionally removed land.
            if (landCount == 0) return true;
            float areaT = Clamp((landCount - 450f) / 7000f, 0, 1);
            float targetZonesPerDuchy = Math.Max(26f + 56f * areaT, landCount / 105f);
            float cell = (float)Math.Sqrt(targetZonesPerDuchy);
            var ordered = new List<long>(areas.Keys);
            ordered.Sort((a, b) =>
            {
                if (a == b) return 0;
                if (a == 0 || b == 0) return a == 0 ? 1 : -1;
                int bySize = areas[b].Count.CompareTo(areas[a].Count);
                return bySize == 0 ? a.CompareTo(b) : bySize;
            });
            var source = new List<long>();
            var partition = new CK3TerrainPartition(terrain, citySeedZones, worldSeed);
            foreach (long owner in ordered)
            {
                List<int> cells = areas[owner];
                int desired = Clamp((int)Math.Round(cells.Count / targetZonesPerDuchy), 1, owner == 0 ? 128 : 24);
                if (!partition.Divide(cells, desired, -1, false, duchies, zoneDuchy)) return false;
                while (source.Count < duchies.Count) source.Add(owner);
            }
            int duchyTotal = duchies.Count;
            long[] duchySrcKing = source.ToArray();
            long[] duchySrcCult = new long[duchyTotal];
            var histograms = new Dictionary<long, int>[duchyTotal];
            for (int z = 0; z < zoneDuchy.Length; z++)
            {
                int d = zoneDuchy[z] - 1;
                long culture = terrain.Culture[z];
                if (d < 0 || culture <= 0) continue;
                var hist = histograms[d] ?? (histograms[d] = new Dictionary<long, int>());
                int count;
                hist.TryGetValue(culture, out count);
                hist[culture] = ++count;
                long best = duchySrcCult[d];
                if (best == 0 || count > hist[best] || (count == hist[best] && culture < best))
                    duchySrcCult[d] = culture;
            }
            var dAdj = BuildWeightedAdjacency(zoneDuchy, terrain, duchyTotal, W, H);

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
            float colonyStraitMax = Math.Max(6.5f, cell * 1.15f);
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
                        // Only small straits within this realm can link its islands.
                        BridgeIsolatedSubset(dList, duchies, dAdj, colonyStraitMax);
                        int subGroups = ClusterSubsetBorderAware(dList, duchies, dAdj, duchySrcCult,
                            3, 5, targetZonesPerDuchy * 4.2f, kingdomOf, kingdomTotal);
                        for (int g = 0; g < subGroups; g++) kingdomSrcKing.Add(compSrcKing);
                        kingdomTotal += subGroups;
                    }
                }
            }

            // 4B. Micro-nations (1 small duchy each): group ONLY adjacent micro-nations together (e.g. Benelux, Baltics)
            // without EVER breaking or cannibalizing a major Kingdom!
            if (microKingDuchies.Count > 0)
            {
                int microGroups = ClusterSubsetBorderAware(microKingDuchies, duchies, dAdj, duchySrcCult,
                    1, 3, targetZonesPerDuchy * 2.4f, kingdomOf, kingdomTotal);
                for (int g = 0; g < microGroups; g++) kingdomSrcKing.Add(0L);
                kingdomTotal += microGroups;
            }

            // 4C. Wilderness duchies: border-weighted compact clustering (3-5 duchies/kingdom)
            if (wildDuchies.Count > 0)
            {
                // Bridge tiny isolated wilderness islets to nearest wilderness neighbor
                BridgeIsolatedSubset(wildDuchies, duchies, dAdj, cell * 3.0f);
                int wildGroups = ClusterSubsetBorderAware(wildDuchies, duchies, dAdj, null,
                    3, 5, targetZonesPerDuchy * 4.5f, kingdomOf, kingdomTotal);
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
                        if (kv.Value > bestCnt || (kv.Value == bestCnt && kv.Key < bestCu))
                        { bestCnt = kv.Value; bestCu = kv.Key; }
                    }
                    kingCult[k] = bestCu;
                }
            }

            // ---- 5. Weighted Kingdom Adjacency Graph ----
            List<WeightedEdge>[] kAdj = BuildUpperAdjacency(duchies, dAdj, kingdomTotal);
            float targetEmpireZones = Clamp(landCount / Clamp((float)Math.Round(landCount / 620f), 4f, 12f), targetZonesPerDuchy * 4.5f, targetZonesPerDuchy * 15.0f);
            BridgeSmallIsolatedIslandsByCoast(kingdoms, zoneDuchy, duchies, kAdj, terrain,
                targetEmpireZones * 0.42f, Math.Max(14f, cell * 4.6f));

            // ---- 6. Simultaneous Multi-Anchor Geopolitical De Jure Empires ----
            // Phase A locks ALL major regional powers (Germany, France, Spain, Italy, Britain, Poland, Turkey, Sweden, Soviet...)
            // as separate Empire Anchors FIRST, so France can NEVER swallow Germany before Germany gets a turn!
            int[] empireOf = ClusterEmpiresSimultaneousAnchors(kingdoms, kAdj, kingdomSrcKing.ToArray(), kingCult, targetEmpireZones);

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

        internal static bool BuildSubdivisions(CK3TerrainSurvey terrain, ushort[] zoneDuchy,
            List<DeJureTitle> duchies, int seed, out List<DeJureTitle> marquessates,
            out ushort[] zoneMarquessate, out List<DeJureTitle> counties, out ushort[] zoneCounty)
        {
            int n = terrain.Town.Length;
            zoneMarquessate = new ushort[n];
            zoneCounty = new ushort[n];
            marquessates = new List<DeJureTitle>();
            counties = new List<DeJureTitle>();
            if (zoneDuchy == null || zoneDuchy.Length != n || duchies == null) return false;
            var partition = new CK3TerrainPartition(terrain, null, seed);
            for (int level = 1; level >= 0; level--)
            {
                bool lower = level == 0;
                var parents = lower ? marquessates : duchies;
                var result = lower ? counties : marquessates;
                ushort[] mask = lower ? zoneMarquessate : zoneDuchy;
                ushort[] output = lower ? zoneCounty : zoneMarquessate;
                var byParent = new List<int>[parents.Count];
                for (int cell = 0; cell < n; cell++)
                {
                    int parent = mask[cell] - 1;
                    if (parent < 0) continue;
                    if (parent >= parents.Count) return false;
                    if (byParent[parent] == null) byParent[parent] = new List<int>();
                    byParent[parent].Add(cell);
                }
                for (int i = 0; i < parents.Count; i++)
                {
                    List<int> cells = byParent[i];
                    if (cells == null) continue;
                    // Keep very small domains whole, but do not force a large
                    // historical province into only three oversized counties.
                    int count = cells.Count;
                    int desired = lower ? (count < 22 ? 1 : Math.Max(2, (count + 20) / 21))
                                        : (count < 36 ? 1 : Math.Max(2, (count + 43) / 44));
                    int before = result.Count;
                    if (!partition.Divide(cells, desired, i, lower, result, output)) return false;
                    parents[i].TotalChildCount = result.Count - before;
                }
            }
            return true;
        }

        // Draw the two lower tiers inside the existing duchies. Keep chartered
        // islands, hand-cut gaps, historical borders and all upper title IDs.
        internal static CK3DeJureRegister WithinDuchies(CK3DeJureRegister current, CK3TerrainSurvey terrain, int seed)
        {
            if (current == null || terrain == null || current.Duchy == null ||
                current.Width != terrain.Width || current.Height != terrain.Height) return null;
            var next = new CK3DeJureRegister(current.Width, current.Height);
            for (int tier = 2; tier < CK3DeJureRegister.Tiers; tier++)
                foreach (var title in current.Titles[tier]) next.Titles[tier].Add(title.Copy());
            if (!BuildSubdivisions(terrain, current.Duchy, next.Titles[2], seed,
                out next.Titles[1], out next.March, out next.Titles[0], out next.County)) return null;
            return next.Rebuild(current.Duchy) ? next : null;
        }

        // Prepare a detached hierarchy. No live title is changed if a historical
        // map has missing layers, broken parent IDs or different dimensions.
        internal static CK3DeJureRegister ImportHistorical(CK3TerrainSurvey terrain, int seed,
            ushort[] map, List<DeJureTitle> duchies, List<DeJureTitle> kingdoms, List<DeJureTitle> empires)
        {
            if (map == null || map.Length != terrain.Town.Length || duchies == null || duchies.Count == 0 ||
                kingdoms == null || empires == null || !Array.Exists(map, value => value != 0)) return null;
            var next = new CK3DeJureRegister(terrain.Width, terrain.Height);
            int tier = 2;
            foreach (var source in new[] { duchies, kingdoms, empires })
            {
                if (source.Count > CK3DeJureRegister.MaxTitles) return null;
                foreach (DeJureTitle title in source)
                {
                    if (title == null) return null;
                    next.Titles[tier].Add(title.Copy());
                }
                tier++;
            }
            if (!BuildSubdivisions(terrain, map, next.Titles[2], seed, out next.Titles[1],
                out next.March, out next.Titles[0], out next.County) || !next.Rebuild(map)) return null;
            // The bundled maps omit areas and centroids. Measure them before
            // grouping empires so even the top tier follows the lay of the land.
            var edges = BuildWeightedAdjacency(map, terrain, duchies.Count, terrain.Width, terrain.Height);
            var upper = BuildUpperAdjacency(next.Titles[2], edges, kingdoms.Count);
            next.Titles[5] = BuildHegemoniesFromEmpires(next.Titles[4],
                BuildUpperAdjacency(next.Titles[3], upper, empires.Count));
            return next.Rebuild(map) ? next : null;
        }

        // Kept exclusively for importing v5. Its row-major IDs identify the
        // marquessate histories and explicit grants in those saved worlds.
        internal static void BuildLegacySubdivisions(
            long[] zoneCityId, int W, int H, ushort[] zoneDuchy, List<DeJureTitle> duchies,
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
            int targetHegs = E <= 3 ? 1 : (E <= 6 ? 2 : (E <= 10 ? 3 : Clamp((int)Math.Round(E / 3.2f), 3, 5)));
            int maxPerHeg = Math.Max(2, (int)Math.Ceiling((float)E / targetHegs));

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
                    float sc = (float)Math.Sqrt(minD2) * (float)Math.Sqrt(Math.Max(1, empires[cand].ZoneCount));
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
                    float dist = (float)Math.Sqrt(dx * dx + dy * dy) + 5.0f;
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

        private static List<WeightedEdge>[] BuildWeightedAdjacency(ushort[] zoneDuchy, CK3TerrainSurvey terrain, int total, int W, int H)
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
                    if (x + 1 < W)
                    {
                        int b = zoneDuchy[idx + 1] - 1;
                        if (b >= 0 && b != a && terrain.Crossing(idx, idx + 1) != CK3TerrainSurvey.Sea)
                            AccumEdge(edgeMap, a, b, terrain.Barrier(idx, idx + 1));
                    }
                    if (y + 1 < H)
                    {
                        int b = zoneDuchy[idx + W] - 1;
                        if (b >= 0 && b != a && terrain.Crossing(idx, idx + W) != CK3TerrainSurvey.Sea)
                            AccumEdge(edgeMap, a, b, terrain.Barrier(idx, idx + W));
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
                    cur.BarrierSum += e.BarrierSum;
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
            e.BarrierSum += m;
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
            CK3TerrainIndex nearby = null;
            float maxSq = maxDist * maxDist;
            for (int i = 0; i < subset.Count; i++)
            {
                int a = subset[i];
                bool hasInSubset = false;
                for (int e = 0; e < adj[a].Count; e++) if (set.Contains(adj[a][e].To)) { hasInSubset = true; break; }
                if (hasInSubset) continue;
                int best = -1; float bestSq = maxSq;
                if (nearby == null) nearby = new CK3TerrainIndex(subset, nodes);
                nearby.Nearest(a, nodes[a].Cx, nodes[a].Cy, 0, ref bestSq, ref best);
                if (best >= 0)
                {
                    adj[a].Add(new WeightedEdge { To = best, BorderLen = 1, BarrierSum = 0.5f, IsSeaBridge = true });
                    adj[best].Add(new WeightedEdge { To = a, BorderLen = 1, BarrierSum = 0.5f, IsSeaBridge = true });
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
            var nearby = new CK3TerrainIndex(dList, duchies);
            var straits = new List<int>();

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
                    nearby.Within(u, duchies[u].Cx, duchies[u].Cy, straitSq, straits);
                    foreach (int v in straits)
                        if (visited.Add(v)) q.Enqueue(v);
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

        // Islets may join the nearest coast of a similar or larger realm. Use
        // the actual closest pair of shore zones, including channels that pass
        // between two occupied zones. A large island may remain independent.
        private static void BridgeSmallIsolatedIslandsByCoast(
            List<DeJureTitle> kingdoms, ushort[] zoneDuchy, List<DeJureTitle> duchies,
            List<WeightedEdge>[] kAdj, CK3TerrainSurvey terrain, float maxIslandZones, float maxSeaDist)
        {
            int count = kingdoms.Count;
            if (count <= 1) return;
            bool needsLinks = false;
            for (int k = 0; k < count; k++)
                if (kAdj[k].Count == 0 && kingdoms[k].ZoneCount <= maxIslandZones) { needsLinks = true; break; }
            if (!needsLinks) return;

            var coast = new List<int>[count];
            var points = new List<CK3TerrainIndex.Point>();
            int width = terrain.Width;
            for (int z = 0; z < zoneDuchy.Length; z++)
            {
                if (zoneDuchy[z] == 0) continue;
                int k = duchies[zoneDuchy[z] - 1].Parent;
                if (k < 0 || k >= count) continue;
                for (int dir = 0; dir < 4; dir++)
                {
                    int next = terrain.Neighbor(z, dir);
                    if (next < 0 || (zoneDuchy[next] != 0 &&
                        terrain.Crossing(z, next) != CK3TerrainSurvey.Sea)) continue;
                    if (coast[k] == null) coast[k] = new List<int>(8);
                    coast[k].Add(z);
                    points.Add(new CK3TerrainIndex.Point(k, z % width, z / width, kingdoms[k].ZoneCount));
                    break;
                }
            }

            var nearby = new CK3TerrainIndex(points.ToArray());
            for (int k = 0; k < count; k++)
            {
                if (coast[k] == null || kAdj[k].Count > 0 || kingdoms[k].ZoneCount > maxIslandZones) continue;
                int best = -1;
                float bestSq = maxSeaDist * maxSeaDist;
                foreach (int z in coast[k])
                    nearby.Nearest(k, z % width, z / width, kingdoms[k].ZoneCount * 0.85f, ref bestSq, ref best);
                if (best < 0) continue;
                kAdj[k].Add(new WeightedEdge { To = best, BorderLen = 3, BarrierSum = 0.2f, IsSeaBridge = true });
                kAdj[best].Add(new WeightedEdge { To = k, BorderLen = 3, BarrierSum = 0.2f, IsSeaBridge = true });
            }
        }

        private static int ClusterSubsetBorderAware(
            List<int> subset, List<DeJureTitle> nodes, List<WeightedEdge>[] adj,
            long[] srcCult, int minSize, int maxSize, float targetZones,
            int[] outGroupOf, int baseGroupId)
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
            int[] groupCount = new int[subset.Count];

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
                            float avgBarrier = we.BarrierSum / Math.Max(1, we.BorderLen);
                            float dx = nodes[cand].Cx - cx, dy = nodes[cand].Cy - cy;
                            float distVal = (float)Math.Sqrt(dx * dx + dy * dy) + 3.0f;
                            float borderScore = (we.BorderLen + 1.0f) / (1.0f + avgBarrier * 3.0f);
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
                groupCount[gid - baseGroupId] = members.Count;
            }

            // Fold tiny 1-node orphans into their best-bordering neighbor inside the same subset
            if (minSize > 1)
            {
                for (int oi = 0; oi < order.Count; oi++)
                {
                    int u = order[oi];
                    int g = outGroupOf[u];
                    if (groupCount[g - baseGroupId] >= minSize) continue;

                    int bestG = -1; float bestScore = -1f;
                    List<WeightedEdge> edges = adj[u];
                    for (int e = 0; e < edges.Count; e++)
                    {
                        int v = edges[e].To;
                        if (!allowed.Contains(v)) continue;
                        int ng = outGroupOf[v];
                        if (ng < 0 || ng == g) continue;
                        float avgM = edges[e].BarrierSum / Math.Max(1, edges[e].BorderLen);
                        float sc = (edges[e].BorderLen + 0.5f) / (1.0f + avgM * 2.5f);
                        if (sc > bestScore) { bestScore = sc; bestG = ng; }
                    }
                    if (bestG >= 0)
                    {
                        groupCount[g - baseGroupId]--;
                        groupCount[bestG - baseGroupId]++;
                        outGroupOf[u] = bestG;
                    }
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
            long[] kingSrcRealRealm, long[] kingCult, float targetEmpireZones)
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
            int desiredAnchors = Clamp((int)Math.Round(totalLand / Math.Max(1f, targetEmpireZones * 0.92f)), 3, Math.Min(K, 15));
            // Archipelagos and city-state maps may have no single realm large
            // enough for the conventional floor. Keep several regional centers.
            float majorMinZones = Math.Max(avgK * 0.68f, Math.Min(targetEmpireZones * 0.22f,
                kingdoms[order[desiredAnchors - 1]].ZoneCount));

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
            float minAnchorSep = (float)Math.Sqrt(Math.Max(16f, targetEmpireZones)) * 0.58f;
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
                            float avgM = edges[e].BarrierSum / Math.Max(1, edges[e].BorderLen);
                            if (avgM < 0.35f) directFlatLandNeighborOfAnchor = true;
                        }
                    }

                    // Major real powers (>= 38% targetEmpireZones, e.g. Germany next to France!) STILL score high!
                    float powerWeight = (float)Math.Pow(Math.Max(1f, kingdoms[cand].ZoneCount), 0.72f);
                    float sepWeight = (float)Math.Sqrt(minD2);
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

            // Only neighbors of a claimed realm are eligible. Keeping the
            // frontier sorted preserves the original stable tie resolution.
            var frontier = new SortedSet<int>();
            for (int k = 0; k < K; k++)
                if (empOf[k] >= 0)
                    foreach (WeightedEdge edge in kAdj[k])
                        if (empOf[edge.To] < 0) frontier.Add(edge.To);
            while (frontier.Count > 0)
            {
                int bestCand = -1;
                int bestEmp = -1;
                float bestScore = float.NegativeInfinity;

                foreach (int k in frontier)
                {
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
                        mountByEmp[ne] = prevM + we.BarrierSum;
                        seaOnlyByEmp[ne] = hadEntry ? (prevSea && we.IsSeaBridge) : we.IsSeaBridge;
                    }
                    if (borderByEmp.Count == 0) continue;

                    float kx = kingdoms[k].Cx;
                    float ky = kingdoms[k].Cy;
                    foreach (KeyValuePair<int, float> kv in borderByEmp)
                    {
                        int ne = kv.Key;
                        float sharedB = kv.Value;
                        float avgBarrier = mountByEmp[ne] / Math.Max(1f, sharedB);
                        float mountPenalty = 1.0f + avgBarrier * 6.5f;

                        // Dynamic Empire centroid blended with original anchor (65% centroid / 35% anchor)
                        float ezf = Math.Max(1f, empZones[ne]);
                        float ecx = (float)(empSumX[ne] / ezf);
                        float ecy = (float)(empSumY[ne] / ezf);
                        int seedK = anchorK[ne];
                        float refX = ecx * 0.65f + kingdoms[seedK].Cx * 0.35f;
                        float refY = ecy * 0.65f + kingdoms[seedK].Cy * 0.35f;
                        float dx = kx - refX;
                        float dy = ky - refY;
                        float distVal = (float)Math.Sqrt(dx * dx + dy * dy) + 4.5f;
                        float distPenalty = (float)Math.Pow(distVal, 1.55f);

                        // Compactness bonus: strongly favors kingdoms nestled inside / surrounded by this Empire!
                        float wrapRatio = sharedB / Math.Max(1f, totalLandBorder);
                        float compactMul = 0.45f + 1.65f * Clamp(wrapRatio, 0f, 1f);

                        // Aspect-ratio elongation penalty: stops skinny horizontal strips & vertical dumbbells!
                        float nMinX = Math.Min(empMinX[ne], kx);
                        float nMaxX = Math.Max(empMaxX[ne], kx);
                        float nMinY = Math.Min(empMinY[ne], ky);
                        float nMaxY = Math.Max(empMaxY[ne], ky);
                        float spanX = Math.Max(6f, nMaxX - nMinX);
                        float spanY = Math.Max(6f, nMaxY - nMinY);
                        float newAspect = Math.Max(spanX / spanY, spanY / spanX);
                        float aspectPenalty = newAspect > 1.75f ? (1.0f / (1.0f + (newAspect - 1.75f) * 0.72f)) : 1.0f;

                        // Mild culture affinity (nudges ties instead of distorting geography into finger-poking corridors!)
                        float cultMul = (kingCult[k] != 0 && empSeedCult[ne] == kingCult[k]) ? 1.45f : 1.0f;
                        bool isSeaOnlyEdge = seaOnlyByEmp[ne];
                        float seaMul = isSeaOnlyEdge ? (kIsSeaOnly ? 1.15f : 0.14f) : 1.0f;

                        float fillRatio = ezf / Math.Max(1f, targetEmpireZones);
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
                    frontier.Remove(bestCand);
                    foreach (WeightedEdge edge in kAdj[bestCand])
                        if (empOf[edge.To] < 0) frontier.Add(edge.To);
                }
                else break;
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
                        mountByEmp[ne] = pm + we.BarrierSum;
                    }
                    if (!borderByEmp.ContainsKey(curE) || borderByEmp.Count < 2) continue;

                    float kx = kingdoms[k].Cx, ky = kingdoms[k].Cy;
                    int kz = kingdoms[k].ZoneCount;

                    // Helper score (pure compactness + mountain + centroid distance + mild culture)
                    float curB = borderByEmp[curE];
                    float curM = 1.0f + (mountByEmp[curE] / Math.Max(1f, curB)) * 6.0f;
                    float curEz = Math.Max(1f, empZones[curE] - kz);
                    float curCx = (float)((empSumX[curE] - kx * kz) / curEz);
                    float curCy = (float)((empSumY[curE] - ky * kz) / curEz);
                    float curD = (float)Math.Pow((float)Math.Sqrt((kx - curCx) * (kx - curCx) + (ky - curCy) * (ky - curCy)) + 4.5f, 1.45f);
                    float curCult = (kingCult[k] != 0 && empSeedCult[curE] == kingCult[k]) ? 1.30f : 1.0f;
                    float curScore = ((curB + 1.0f) * curCult) / (curM * curD);

                    int bestAlt = -1;
                    float bestAltScore = curScore * 1.18f; // Hysteresis prevents border oscillation!
                    foreach (KeyValuePair<int, float> kv in borderByEmp)
                    {
                        int ne = kv.Key;
                        if (ne == curE) continue;
                        float ab = kv.Value;
                        float am = 1.0f + (mountByEmp[ne] / Math.Max(1f, ab)) * 6.0f;
                        float aEz = Math.Max(1f, empZones[ne]);
                        float aCx = (float)(empSumX[ne] / aEz);
                        float aCy = (float)(empSumY[ne] / aEz);
                        float aD = (float)Math.Pow((float)Math.Sqrt((kx - aCx) * (kx - aCx) + (ky - aCy) * (ky - aCy)) + 4.5f, 1.45f);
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
                    float sc = (edges[j].BorderLen + 1.0f) / (1.0f + edges[j].BarrierSum);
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
