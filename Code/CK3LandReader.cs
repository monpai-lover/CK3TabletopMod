using System.Collections.Generic;
using Sample = CK3TabletopMod.CK3TerrainSurvey.Sample;

namespace CK3TabletopMod
{
    internal static class CK3LandReader
    {
        // TileZone maintains this count as the brush changes the world. Avoid
        // scanning every pixel of a blank ocean on each slow tick.
        internal static bool FirstLand(ZoneCalculator zc)
        {
            for (int y = 0; y < zc.zones_total_y; y++)
                for (int x = 0; x < zc.zones_total_x; x++)
                {
                    TileZone zone = zc.map[x, y];
                    if (zone != null && (zone.tiles_with_ground >= CK3TerrainSurvey.MinimumLand ||
                        (zone.city != null && zone.city.isAlive() && zone.tiles_with_ground > 0))) return true;
                }
            return false;
        }

        private static Sample SampleZone(TileZone zone)
        {
            var sample = new Sample();
            if (zone == null || zone.tiles == null) return sample;
            foreach (WorldTile tile in zone.tiles)
            {
                TileTypeBase type = tile != null ? tile.Type : null;
                if (type == null) continue;
                bool solid = !type.liquid && !type.ocean && !type.lava;
                int relief = type.summit ? 3 : type.mountains ? 2 : type.rocks ? 1 : 0;
                sample.Observe(tile.x, tile.y, solid, tile.Height, relief, type.road);
            }
            return sample;
        }

        // An editor preview needs only the touched counties, not a new survey
        // of the entire map. A fresh cache on confirmation detects terraforming.
        internal sealed class LocalSurvey
        {
            private readonly ZoneCalculator zones;
            private readonly int width;
            private readonly Dictionary<int, Sample> samples = new Dictionary<int, Sample>();

            internal LocalSurvey(ZoneCalculator zones)
            {
                this.zones = zones;
                width = zones.zones_total_x;
            }

            private Sample At(int cell)
            {
                Sample sample;
                if (!samples.TryGetValue(cell, out sample))
                {
                    sample = SampleZone(zones.map[cell % width, cell / width]);
                    sample.Complete();
                    samples[cell] = sample;
                }
                return sample;
            }

            internal bool CanCross(int a, int b)
            {
                if (a > b) { int tmp = a; a = b; b = tmp; }
                Sample first = At(a), second = At(b);
                return first.Known && second.Known &&
                    CK3TerrainSurvey.Measure(first, second, b - a != width) != CK3TerrainSurvey.Sea;
            }
        }

        // Read the engine once. Partitioning and all later hierarchy passes
        // reuse the same topography and settlement ownership snapshot.
        internal static CK3TerrainSurvey Capture(ZoneCalculator zc, int width, int height)
        {
            var map = new CK3TerrainSurvey(width, height);
            if (zc != null && zc.map != null && zc.zones_total_x == width && zc.zones_total_y == height)
            {
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        TileZone zone = zc.map[x, y];
                        if (zone == null) continue;
                        int cell = x + y * width;
                        var city = zone.city;
                        if (city != null && city.isAlive())
                        {
                            map.Town[cell] = city.id;
                            Kingdom k = city.kingdom;
                            if (k != null && k.isAlive() && k.isCiv() && !k.wild)
                            {
                                map.Realm[cell] = k.id;
                                if (city.culture != null) map.Culture[cell] = city.culture.id;
                            }
                        }
                        map.SetSample(cell, SampleZone(zone));
                    }
                }
            }
            map.Complete();
            return map;
        }
    }
}
