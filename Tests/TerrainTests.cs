#if CK3_RULE_TESTS
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

namespace CK3TabletopMod
{
    internal static class TerrainTests
    {
        private static CK3TerrainSurvey Field(int width, int height, Func<int, int, int> relief)
        {
            var terrain = new CK3TerrainSurvey(width, height);
            for (int y = 0; y < height * 8; y++)
                for (int x = 0; x < width * 8; x++)
                {
                    int peak = relief(x,y);
                    terrain.Observe(x / 8 + y / 8 * width, x, y, peak >= 0,
                        peak >= 10 ? peak : Math.Max(0, peak) * 8, peak >= 10 ? 0 : Math.Max(0, peak), false);
                }
            terrain.Complete();
            return terrain;
        }

        private static CK3DeJureRegister Generate(CK3TerrainSurvey terrain, int seed, List<int> seats = null)
        {
            if (!CK3DeJureGenerator.Generate(terrain, seats, seed, out var map,
                out var duchies, out var kingdoms, out var empires, out var hegemons))
                throw new InvalidOperationException("No generated duchies");
            if (!CK3DeJureGenerator.BuildSubdivisions(terrain, map, duchies, seed,
                out var marches, out var march, out var counties, out var county))
                throw new InvalidOperationException("Cannot subdivide");
            var result = new CK3DeJureRegister(terrain.Width, terrain.Height, county,
                counties, marches, duchies, kingdoms, empires, hegemons);
            Check.True(result.Rebuild(map), "county and duchy maps agree");
            Check.True(result.March.AsSpan().SequenceEqual(march), "marquessate matches county parent");
            bool cover = true, hierarchy = true;
            for (int z = 0; z < county.Length; z++)
            {
                cover &= (county[z] != 0) == terrain.Habitable(z);
                hierarchy &= (result.At(5,z) >= 0) == (county[z] > 0);
            }
            Check.True(cover, "land covered, open water vacant");
            Check.True(hierarchy, "each active county has five active ancestors");
            Check.True(Contiguous(terrain, result.County), "counties connected on dry ground");
            Check.True(Contiguous(terrain, result.March), "marquessates connected on dry ground");
            Check.True(Contiguous(terrain, result.Duchy), "duchies connected on dry ground");
            return result;
        }

        private static bool Contiguous(CK3TerrainSurvey terrain, ushort[] map)
        {
            var visited = new bool[map.Length];
            var ids = new HashSet<int>();
            var q = new Queue<int>();
            for (int z = 0; z < map.Length; z++)
            {
                if (map[z] == 0 || visited[z]) continue;
                if (!ids.Add(map[z])) return false;
                visited[z] = true;
                q.Enqueue(z);
                while (q.Count != 0)
                {
                    int here = q.Dequeue();
                    for (int d = 0; d < 4; d++)
                    {
                        int next = terrain.Neighbor(here, d);
                        if (next < 0 || map[next] != map[z] || visited[next] ||
                            terrain.Crossing(here, next) == CK3TerrainSurvey.Sea) continue;
                        visited[next] = true;
                        q.Enqueue(next);
                    }
                }
            }
            return true;
        }

        private static ushort[] Basins(CK3TerrainSurvey terrain, int desired)
        {
            var cells = Enumerable.Range(0, terrain.Town.Length).Where(terrain.Habitable).ToList();
            var entries = new List<DeJureTitle>();
            var map = new ushort[terrain.Town.Length];
            var partition = new CK3TerrainPartition(terrain);
            Check.True(partition.Divide(cells, desired, 0, true, entries, map), "watershed growth");
            return map;
        }

        private static void Channels()
        {
            // A ford must not change into open sea when the map is shifted
            // one tile relative to the zone grid. Check the partition, too.
            for (int axis = 0; axis < 2; axis++)
                for (int gap = 1; gap <= 8; gap++)
                    for (int offset = 0; offset < 8; offset++)
                    {
                        int start = 24 + offset;
                        var terrain = Field(axis == 0 ? 10 : 1, axis == 0 ? 1 : 10, (x, y) =>
                        {
                            int p = axis == 0 ? x : y;
                            return p >= start && p < start + gap ? -1 : 0;
                        });
                        var districts = Basins(terrain, 1);
                        Check.Equal(gap <= 3, districts[0] == districts[9],
                            "channel " + axis + " width " + gap + " offset " + offset);
                    }

            // Jagged shores and disconnected edge slivers. Compare the masks
            // with a separate tile-by-tile shortest path across both zones.
            var random = new Random(827367);
            for (int k = 0; k < 512; k++)
            {
                var a = new CK3TerrainSurvey.Sample();
                var b = new CK3TerrainSurvey.Sample();
                bool across = (k & 1) == 0;
                for (int y = 0; y < 8; y++)
                    for (int x = 0; x < 8; x++)
                    {
                        int i = across ? x : y;
                        a.Observe(x, y, i < 4 || random.Next(8) < k % 7, 0, 0, false);
                        b.Observe(x, y, i >= 4 || random.Next(8) <= (k / 7) % 7, 0, 0, false);
                    }
                a.Complete();
                b.Complete();
                Check.Equal(TilePath(a, b, across), CK3TerrainSurvey.Measure(a, b, across) != CK3TerrainSurvey.Sea,
                    "jagged banks " + k);
            }
        }

        private static bool TilePath(CK3TerrainSurvey.Sample a, CK3TerrainSurvey.Sample b, bool across)
        {
            ulong Bit(int i)
            {
                int x = i % 16 % 8, y = i / 16;
                return 1UL << (across ? x + y * 8 : y + x * 8);
            }
            if (a.Ground < 38 || b.Ground < 38)
            {
                bool contact = false;
                for (int i = 7; i < 128; i += 16)
                    if ((a.Dry & Bit(i)) != 0 && (b.Dry & Bit(i + 1)) != 0) contact = true;
                if (!contact) return false;
            }
            var queue = new Queue<int>();
            int[] cost = Enumerable.Repeat(4, 128).ToArray();
            for (int i = 0; i < 128; i++)
                if (i % 16 < 8 && (a.MainBank & Bit(i)) != 0)
                {
                    queue.Enqueue(i);
                    cost[i] = 0;
                }
            while (queue.Count > 0)
            {
                int cell = queue.Dequeue();
                if (cell % 16 >= 8 && (b.MainBank & Bit(cell)) != 0) return true;
                void Visit(int next)
                {
                    ulong dry = next % 16 < 8 ? a.Dry : b.Dry;
                    int price = cost[cell] + ((dry & Bit(next)) == 0 ? 1 : 0);
                    if (price >= cost[next]) return;
                    cost[next] = price;
                    queue.Enqueue(next);
                }
                if (cell % 16 > 0) Visit(cell - 1);
                if (cell % 16 < 15) Visit(cell + 1);
                if (cell >= 16) Visit(cell - 16);
                if (cell < 112) Visit(cell + 16);
            }
            return false;
        }

        internal static void Run()
        {
            Channels();
            var ocean = Field(2, 2, (x,y) => -1);
            var empty = Generate(ocean, 1);
            Check.True(empty.Titles.All(t => t.Count == 0), "virgin ocean is a valid editable map");
            CheckLowerSurvey(ocean, empty);
            Check.True(CK3DeJureGenerator.WithinDuchies(empty, Field(1, 3, (x, y) => 1), 0) == null,
                "mismatched terrain cannot be previewed");
            Check.True(CK3DeJureGenerator.ImportHistorical(ocean, 1, new ushort[4],
                new List<DeJureTitle> { new DeJureTitle() }, empty.Titles[3], empty.Titles[4]) == null,
                "missing historical land is rejected");
            var bad = new DeJureTitle { Parent = 17, ZoneCount = 91, TotalChildCount = 42 };
            Check.True(CK3DeJureGenerator.ImportHistorical(ocean, 1, new ushort[] { 1,0,0,0 },
                new List<DeJureTitle> { bad }, empty.Titles[3], empty.Titles[4]) == null, "broken parent");
            Check.True(bad.ZoneCount == 91 && bad.TotalChildCount == 42, "failed imports leave titles untouched");
            Generate(Field(1,1, (x,y) => 0), 1);
            var flat = Field(10, 1, (x,y) => 0);
            var ridge = Field(10,1, (x,y) => x/8 == 3 ? 3 : 0);
            var slope = Field(10,1, (x,y) => x/8 >= 3 ? 25 : 0);
            var river = Field(10,1, (x,y) => x == 25 ? -1 : 0);
            var coast = Field(10,1, (x,y) => x >= 27 && x < 37 ? -1 : 0);
            Check.Equal(10, flat.Crossing(1,2), "flat movement");
            Check.True(ridge.Crossing(2,3) > flat.Crossing(2,3), "mountains deter traversal");
            Check.True(slope.Crossing(2,3) > flat.Crossing(2,3), "height changes matter without mountains");
            Check.True(river.Crossing(2,3) > river.Crossing(3,4), "river assigns split zone to larger bank");
            Check.True(river.Crossing(2,3) < CK3TerrainSurvey.Sea, "thin waterway is fordable");
            var strait = Field(2,2, (x,y) => x >= 6 && x < 10 ? -1 : 0);
            var horizontal = Field(2,2, (x,y) => y >= 6 && y < 10 ? -1 : 0);
            Check.True(strait.Habitable(0) && strait.Habitable(1) &&
                strait.Crossing(0,1) == CK3TerrainSurvey.Sea, "two wide banks across a deep channel");
            Check.True(horizontal.Habitable(0) && horizontal.Habitable(2) &&
                horizontal.Crossing(0,2) == CK3TerrainSurvey.Sea, "same on north-south crossing");
            Check.Equal(CK3TerrainSurvey.Sea, coast.Crossing(3,4), "deep channel divides land");
            Check.Equal(river.Crossing(2,3), river.Crossing(3,2), "crossings are symmetric");
            var isolated = Basins(coast,1);
            Check.True(isolated[3] != 0 && isolated[4] != 0 && isolated[3] != isolated[4], "separate island seats");
            foreach (var terrain in new[] { flat, river, ridge, slope })
            {
                terrain.Town[0] = 1;
                terrain.Town[9] = 2;
                var basin = Basins(terrain, 1);
                Check.True(basin[0] != basin[9], "two towns get separate districts");
                Check.Equal(basin[0], basin[2], "near bank");
                Check.Equal(terrain == flat ? basin[0] : basin[9], basin[4], "divide follows terrain, not midpoint");
            }
            var pass = Field(2,2,(x,y) => x == 8 && y != 1 ? 3 : 0);
            Check.True(pass.Crossing(0,1) < pass.Crossing(2,3), "pass through a ridge");
            var towns = Field(24,12, (x,y) => 0);
            for (int z = 0; z < towns.Town.Length; z++)
            {
                int x = z % towns.Width;
                towns.Realm[z] = x < 12 ? 12 : 15;
                towns.Culture[z] = x < 12 ? 22 : 34;
                if (x >= 4 && x <= 8) towns.Town[z] = 999;
                if (x == 9) towns.Town[z] = 888;
            }
            var sample = Generate(towns, 17, new List<int> { 9, 6, 22 });
            var boundaries = new Dictionary<int,long>();
            var townDistricts = new HashSet<int>();
            bool separate = true;
            for (int z = 0; z < towns.Town.Length; z++)
            {
                int d = sample.Duchy[z];
                if (boundaries.TryGetValue(d,out long realm)) separate &= realm == towns.Realm[z];
                boundaries[d] = towns.Realm[z];
                if (towns.Town[z] == 999) townDistricts.Add(sample.County[z]);
            }
            Check.True(separate, "political boundaries never split across duchies");
            Check.Equal(1, townDistricts.Count, "no artificial cut through a contiguous town");
            Check.True(sample.County[9] != sample.County[8], "distinct neighboring towns");
            CheckCoasts();
            FragmentedMaps();
            Fixture("1280x640");
            Fixture("1536x768");
        }

        private static void CheckCoasts()
        {
            var random = new Random(12345);
            var points = new CK3TerrainIndex.Point[251];
            for (int i = 0; i < points.Length; i++)
                points[i] = new CK3TerrainIndex.Point(i / 3, random.Next(51), random.Next(51), 1 + i / 7);
            var index = new CK3TerrainIndex((CK3TerrainIndex.Point[])points.Clone());
            var found = new List<int>();
            for (int query = 0; query < 100; query++)
            {
                int x = random.Next(50), y = random.Next(50);
                int self = random.Next(80), area = random.Next(40);
                float limit = random.Next(1, 400);
                var local = new List<int>();
                int expected = -1;
                float distance = limit;
                foreach (var p in points)
                {
                    float dx = p.X - x, dy = p.Y - y;
                    float d = dx * dx + dy * dy;
                    if (p.Id == self || d > limit) continue;
                    local.Add(p.Id);
                    if (p.Area < area || d > distance) continue;
                    if (d == distance && expected >= 0 && p.Id >= expected) continue;
                    expected = p.Id; distance = d;
                }
                local.Sort();
                index.Within(self, x, y, limit, found);
                Check.True(found.SequenceEqual(local), "strait lookup matches full search");
                int best = -1;
                index.Nearest(self, x, y, area, ref limit, ref best);
                Check.True(best == expected && distance == limit, "closest coast, including ties and area filter");
            }
        }

        private static void FragmentedMaps()
        {
            var islands = Field(48,24,(x,y) => ((x/8 + y/8) & 1) == 0 ? 0 : -1);
            var maritime = Generate(islands,33);
            Check.Equal(576, maritime.Titles[2].Count, "a duchy never spans disconnected islands");
            Check.True(maritime.Titles[4].Count > 1, "regional centers across the archipelago");
            for (int z = 0; z < islands.Realm.Length; z++) islands.Realm[z] = z + 1;
            var states = Generate(islands,42);
            Check.True(states.Titles[4].Count > 1, "many city-states retain separate regions");
            var rnd = new Random(41043);
            for (int n = 0; n < 28; n++)
            {
                int w = rnd.Next(1,30), h = rnd.Next(1,25);
                var cells = new int[w*h];
                for (int z = 0; z < cells.Length; z++) cells[z] = rnd.Next(-1,4);
                var world = Field(w,h,(x,y) => cells[x/8+y/8*w]);
                for (int z = 0; z < cells.Length; z++)
                {
                    if (rnd.Next(3) != 0 || !world.Habitable(z)) continue;
                    world.Town[z] = z+1;
                    world.Culture[z] = rnd.Next(1,12);
                    world.Realm[z] = rnd.Next(5);
                }
                Generate(world,n);
            }
        }

        private static string FilePath(string name)
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root != null)
            {
                string path = Path.Combine(root.FullName, "Data", name);
                if (File.Exists(path)) return path;
                root = root.Parent;
            }
            throw new FileNotFoundException("Missing terrain fixture " + name);
        }

        private static byte[] Read(string name)
        {
            using (var file = File.OpenRead(FilePath(name)))
            using (var gz = new GZipStream(file,CompressionMode.Decompress))
            using (var bytes = new MemoryStream())
            {
                gz.CopyTo(bytes);
                return bytes.ToArray();
            }
        }

        private static void CheckLowerSurvey(CK3TerrainSurvey terrain, CK3DeJureRegister original)
        {
            var prior = original.Copy();
            int[] children = original.Titles[2].Select(t => t.TotalChildCount).ToArray();
            var survey = CK3DeJureGenerator.WithinDuchies(original, terrain, 913);
            Check.True(survey != null, "can repartition lower tiers alone");
            var matched = CK3DeJureContinuity.Match(original, survey);
            var report = new CK3DeJureForecast(original, survey, matched.NewIndex);
            Check.True(CK3DeJureForecast.SameDesign(original, prior) &&
                original.Titles[2].Select(t => t.TotalChildCount).SequenceEqual(children),
                "a preview cannot mutate existing titles or child counts");
            Check.True(report.AddedLand == 0 && report.RemovedLand == 0 &&
                survey.Duchy.SequenceEqual(original.Duchy), "the ducal layer and unassigned cells are fixed");
            for (int tier = 0; tier < report.Layers.Length; tier++)
            {
                var layer = report.Layers[tier];
                if (tier >= 2)
                {
                    Check.True(layer.ChangedArea == 0 && layer.AddedEdges == 0 && layer.RemovedEdges == 0 &&
                        layer.Previous == layer.Proposed && layer.Retained == layer.Previous,
                        "unchanged upper tiers are reported accurately");
                    Check.True(Enumerable.Range(0, survey.County.Length).All(z => original.At(tier,z) == survey.At(tier,z)),
                        "upper borders were not renumbered");
                }
                int oldEdges = 0, newEdges = 0;
                for (int z = 0; z < survey.County.Length; ++z)
                {
                    // Count west and south. The preview stores east and north.
                    if (z % survey.Width != 0)
                    {
                        if (InternalBorder(original, tier, z, z - 1)) ++oldEdges;
                        if (InternalBorder(survey, tier, z, z - 1)) ++newEdges;
                    }
                    if (z < survey.Width) continue;
                    if (InternalBorder(original, tier, z, z - survey.Width)) ++oldEdges;
                    if (InternalBorder(survey, tier, z, z - survey.Width)) ++newEdges;
                }
                Check.Equal(oldEdges, layer.UnchangedEdges + layer.RemovedEdges, "all original segments counted once");
                Check.Equal(newEdges, layer.UnchangedEdges + layer.AddedEdges, "all proposed segments counted once");
                for (int mode = 1; mode <= 3; mode++)
                {
                    var image = new CK3DeJureForecast.Miniature(report, tier, mode);
                    Check.True(image.Width > 0 && image.Width <= 640 && image.Height > 0 && image.Height <= 320 &&
                        image.RGB.Length == 3 * image.Width * image.Height, "preview uses a bounded, complete RGB texture");
                }
            }
            Check.True(Contiguous(terrain, survey.County) && Contiguous(terrain, survey.March),
                "survey respects connected land inside historical duchies");
        }

        private static bool InternalBorder(CK3DeJureRegister map, int tier, int a, int b)
        {
            int left = map.At(tier, a), right = map.At(tier, b);
            return left >= 0 && right >= 0 && left != right;
        }

        private static void Fixture(string size)
        {
            byte[] raw = Read("ck3_world_" + size + ".bin.gz");
            int w = BitConverter.ToUInt16(raw,8), h = BitConverter.ToUInt16(raw,10);
            var terrain = new CK3TerrainSurvey(w/8,h/8);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int offset = 16 + (x + y * w) * 2;
                    int type = raw[offset], feat = raw[offset + 1];
                    bool stream = (feat & 16) != 0 && type >= 3 && type <= 5;
                    int relief = type < 6 ? 0 : type == 6 ? 1 : (feat & 128) != 0 ? 3 : 2;
                    // Archived terrain has classes rather than live height samples.
                    terrain.Observe(x/8+y/8*terrain.Width, x,y,type>=3 && !stream,
                        type*3, relief, false);
                }
            var sw = Stopwatch.StartNew();
            terrain.Complete();
            var generated = Generate(terrain, 12345);
            sw.Stop();
            var repeat = Generate(terrain, 12345);
            Check.True(generated.County.AsSpan().SequenceEqual(repeat.County), "stable lower map");
            string counts = string.Join("/",generated.Titles.Select(layer=>layer.Count));
            int land = generated.Titles[0].Sum(t=>t.ZoneCount);
            foreach (var layer in generated.Titles)
                Check.Equal(land,layer.Sum(t=>t.ZoneCount),"each level has same area");
            Check.True(generated.Titles[0].Count(t=>t.ZoneCount >= 4) * 2 > generated.Titles[0].Count, "no excessive slivers");
            double barrierInside = 0, barrierBorder = 0;
            int inside = 0, border = 0;
            for (int z = 0; z < generated.Duchy.Length; z++)
            {
                if (generated.Duchy[z] == 0) continue;
                for (int dir = 1; dir < 4; dir += 2)
                {
                    int nb = terrain.Neighbor(z,dir);
                    if (nb < 0 || generated.Duchy[nb] == 0 || terrain.Crossing(z,nb) == CK3TerrainSurvey.Sea) continue;
                    if (generated.Duchy[z] == generated.Duchy[nb])
                    { barrierInside += terrain.Barrier(z,nb); inside++; }
                    else { barrierBorder += terrain.Barrier(z,nb); border++; }
                }
            }
            Check.True(inside > 0 && border > 0 && barrierBorder / border > barrierInside / inside,
                "watersheds prefer barriers");
            Console.WriteLine($"  {size}  {land} land  {counts}  mean barrier on borders {barrierBorder/border:F3} vs inside {barrierInside/inside:F3}  {sw.ElapsedMilliseconds}ms incl. checks");

            using (var doc = JsonDocument.Parse(Read("ck3_world_dejure_" + size + ".json.gz")))
            {
                var root = doc.RootElement;
                var empires = new List<DeJureTitle>();
                var kingdoms = new List<DeJureTitle>();
                var eIds = new Dictionary<int,int>();
                var kIds = new Dictionary<int,int>();
                foreach (var e in root.GetProperty("empires").EnumerateArray())
                {
                    eIds[e.GetProperty("id").GetInt32()] = empires.Count;
                    empires.Add(new DeJureTitle { Name = e.GetProperty("nameZh").GetString() });
                }
                foreach (var k in root.GetProperty("kingdoms").EnumerateArray())
                {
                    kIds[k.GetProperty("id").GetInt32()] = kingdoms.Count;
                    kingdoms.Add(new DeJureTitle { Name = k.GetProperty("nameZh").GetString(),
                        Parent = eIds.TryGetValue(k.GetProperty("empireId").GetInt32(),out int id) ? id : -1 });
                }
                var ids = new Dictionary<int,ushort>();
                var duchies = new List<DeJureTitle>();
                foreach (var d in root.GetProperty("duchies").EnumerateArray())
                {
                    ids[d.GetProperty("id").GetInt32()] = (ushort)(duchies.Count + 1);
                    duchies.Add(new DeJureTitle { Name = d.GetProperty("nameZh").GetString(),
                        Parent = kIds.TryGetValue(d.GetProperty("kingdomId").GetInt32(),out int id) ? id : -1 });
                }
                var zones = new ushort[terrain.Town.Length];
                int p = 0;
                var runs = root.GetProperty("zoneDuchyRle");
                for (int i = 0; i < runs.GetArrayLength(); i+=2)
                {
                    ids.TryGetValue(runs[i].GetInt32(),out ushort id);
                    int run = runs[i+1].GetInt32();
                    for (int j = 0; j < run; j++) zones[p++] = id;
                }
                Check.Equal(zones.Length,p,"historical fixture complete");
                var original = (ushort[])zones.Clone();
                var registry = CK3DeJureGenerator.ImportHistorical(terrain,0,zones,duchies,kingdoms,empires);
                Check.True(registry != null && registry.Duchy.AsSpan().SequenceEqual(original), "historical duchies preserved");
                Check.True(registry.Titles[5].Any(t => t.ZoneCount > 0 && t.Cx > 0 && t.Cy > 0), "measured overlords");
                Check.True(duchies.All(d => d.TotalChildCount == 0) && empires.All(e => e.Parent == -1),
                    "inputs still available for old saves");
                Check.True(Contiguous(terrain, registry.County) && Contiguous(terrain, registry.March),"no lower enclaves");
                CK3DeJureGenerator.BuildLegacySubdivisions(terrain.Town, terrain.Width, terrain.Height,
                    original, duchies, out var oldM, out var oldMarch, out var oldC, out var oldCounty);
                var legacy = new CK3DeJureRegister(terrain.Width, terrain.Height, oldCounty, oldC, oldM, duchies,
                    kingdoms, empires, CK3DeJureGenerator.BuildHegemoniesFromEmpires(empires));
                Check.True(legacy.Rebuild(original), "migrated v5 preserves duchies");
                CheckLowerSurvey(terrain, legacy);
                CheckLowerSurvey(terrain, registry);
                Check.True(legacy.March.AsSpan().SequenceEqual(oldMarch), "v5 IDs match saved flags");
            }
            string proof = Environment.GetEnvironmentVariable("CK3_TERRAIN_PROOF");
            if (!string.IsNullOrEmpty(proof))
            {
                Directory.CreateDirectory(proof);
                using (var writer = new BinaryWriter(File.Create(Path.Combine(proof,size+".zones"))))
                    for (int tier = 0; tier < 6; tier++)
                        for (int z = 0; z < generated.County.Length; z++)
                            writer.Write((ushort)(generated.At(tier,z) + 1));
            }
        }
    }
}
#endif
