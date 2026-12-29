using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    /// <summary>
    /// Reusable, terrain-weighted multi-source Dijkstra for the three land tiers.
    /// The caller supplies one immutable realm or parent domain at a time.
    /// There is no grid of preselected administrative centers.
    /// </summary>
    internal sealed class CK3TerrainPartition
    {
        private readonly CK3TerrainSurvey terrain;
        private readonly int width;
        private readonly int[] district, distance, rank;
        private readonly bool[] included, visited;
        private readonly List<int> component = new List<int>(64);
        private readonly List<int> seats = new List<int>(16);
        private readonly List<int> centers = new List<int>(16);
        private readonly Frontier queue = new Frontier();
        private readonly uint variation;

        internal CK3TerrainPartition(CK3TerrainSurvey terrain, IList<int> capitals = null, int seed = 0)
        {
            this.terrain = terrain;
            width = terrain.Width;
            variation = unchecked((uint)seed);
            int size = terrain.Town.Length;
            district = new int[size];
            distance = new int[size];
            visited = new bool[size];
            included = new bool[size];
            rank = new int[size];
            // Capitals come first, then other cities in descending population order.
            if (capitals != null)
                for (int i = capitals.Count - 1; i >= 0; i--)
                    if (capitals[i] >= 0 && capitals[i] < size) rank[capitals[i]] = i + 1;
        }

        // Each connected island has at least one seat. A town's contiguous zones
        // are traversed at zero cost, so even a large settlement cannot be split.
        // Each distinct town gets its own seat at county level.
        internal bool Divide(List<int> area, int desired, int parent, bool counties,
            List<DeJureTitle> output, ushort[] map)
        {
            if (area == null || area.Count == 0) return true;
            for (int i = 0; i < area.Count; i++)
            {
                int cell = area[i];
                included[cell] = true;
                visited[cell] = false;
            }
            bool ok = true;
            for (int i = 0; i < area.Count; i++)
            {
                int start = area[i];
                if (visited[start]) continue;
                component.Clear();
                component.Add(start);
                visited[start] = true;
                for (int head = 0; head < component.Count; head++)
                {
                    int z = component[head];
                    for (int dir = 0; dir < 4; dir++)
                    {
                        int nb = terrain.Neighbor(z, dir);
                        if (nb < 0 || !included[nb] || visited[nb] || terrain.Crossing(z, nb) == CK3TerrainSurvey.Sea) continue;
                        visited[nb] = true;
                        component.Add(nb);
                    }
                }
                int target = Math.Max(1, (int)Math.Round((double)component.Count * desired / area.Count));
                if (!DivideComponent(target, parent, counties, output, map)) { ok = false; break; }
            }
            for (int i = 0; i < area.Count; i++) included[area[i]] = false;
            return ok;
        }

        private bool DivideComponent(int target, int parent, bool counties, List<DeJureTitle> output, ushort[] map)
        {
            long sumX = 0, sumY = 0;
            int priority = -1;
            seats.Clear();
            foreach (int z in component)
            {
                sumX += z % width;
                sumY += z / width;
                distance[z] = int.MaxValue;
                district[z] = -1;
                if (rank[z] > 0 && (priority < 0 || rank[z] < rank[priority])) priority = z;
            }
            if (counties)
            {
                // Start a town once per connected cluster. Flooding zero-cost
                // edges also marks the rest of that cluster as already seated.
                foreach (int cell in component)
                {
                    if (terrain.Town[cell] <= 0 || distance[cell] == 0) continue;
                    AddSeat(cell);
                    Propagate();
                }
            }

            if (seats.Count == 0)
            {
                if (target <= 1) return Single(parent, output, map);
                int first = priority >= 0 ? priority :
                    NearCenter(sumX / (float)component.Count, sumY / (float)component.Count);
                AddSeat(first);
                Propagate();
            }
            // The score uses the least travel time to an existing seat. Reaching
            // the opposite bank of a river can outrank a farther but open plain.
            while (seats.Count < target)
            {
                int best = -1;
                double bestScore = 0;
                double scale = Math.Sqrt(component.Count / (double)target) * 4.5;
                foreach (int z in component)
                {
                    if (distance[z] <= 0 || distance[z] == int.MaxValue) continue;
                    double score = distance[z] * (32.0 / terrain.SeatPenalty(z));
                    if (rank[z] != 0 && distance[z] >= scale) score *= 1.7 + 1.0 / rank[z];
                    else if (terrain.Town[z] > 0) score *= 1.25;
                    score *= Variation(z);
                    if (score > bestScore) { bestScore = score; best = z; }
                }
                if (best < 0) break;
                AddSeat(best);
                Propagate();
            }
            if (seats.Count == 1) return Single(parent, output, map);
            if (output.Count > CK3DeJureRegister.MaxTitles - seats.Count) return false;

            // Recenter artificial seats once. Town seats stay fixed. Only choose
            // inside the current catchment, never on an unreachable centroid.
            if (component.Count > seats.Count * 2) Relax();
            int firstId = output.Count;
            int[] counts = new int[seats.Count];
            double[] cx = new double[seats.Count], cy = new double[seats.Count];
            foreach (int z in component)
            {
                int id = district[z];
                if (id < 0 || id >= seats.Count) return false;
                map[z] = (ushort)(firstId + id + 1);
                counts[id]++;
                cx[id] += z % width;
                cy[id] += z / width;
            }
            for (int i = 0; i < counts.Length; i++)
            {
                if (counts[i] == 0) return false;
                output.Add(new DeJureTitle { Parent = parent, ZoneCount = counts[i],
                    Cx = (float)(cx[i] / counts[i]), Cy = (float)(cy[i] / counts[i]) });
            }
            return true;
        }

        private bool Single(int parent, List<DeJureTitle> output, ushort[] map)
        {
            if (output.Count >= CK3DeJureRegister.MaxTitles) return false;
            ushort id = (ushort)(output.Count + 1);
            double x = 0, y = 0;
            foreach (int z in component)
            {
                map[z] = id;
                x += z % width; y += z / width;
            }
            output.Add(new DeJureTitle { Parent = parent, ZoneCount = component.Count,
                Cx = (float)(x / component.Count), Cy = (float)(y / component.Count) });
            return true;
        }

        private double Variation(int z)
        {
            // Small, seed-stable tie breaker. A natural barrier always outweighs it.
            uint n = unchecked(((uint)z * 1664525u + variation * 1013904223u) * 2654435761u);
            return 1.0 + ((n >> 16) & 255) / 5200.0;
        }

        private int NearCenter(float x, float y)
        {
            int seat = component[0];
            double best = double.MaxValue;
            foreach (int z in component)
            {
                float dx = x - z % width, dy = y - z / width;
                double cost = (dx * dx + dy * dy + 4.0) * terrain.SeatPenalty(z) * Variation(z);
                if (terrain.Town[z] > 0) cost *= .75;
                if (cost < best) { seat = z; best = cost; }
            }
            return seat;
        }

        private void AddSeat(int z)
        {
            district[z] = seats.Count;
            distance[z] = 0;
            seats.Add(z);
            queue.Push(z, 0);
        }

        private void Propagate()
        {
            while (queue.Count > 0)
            {
                int cost;
                int z = queue.Pop(out cost);
                if (cost != distance[z]) continue;
                for (int dir = 0; dir < 4; dir++)
                {
                    int nb = terrain.Neighbor(z, dir);
                    if (nb < 0 || !included[nb]) continue;
                    int step = terrain.Crossing(z, nb);
                    if (step == CK3TerrainSurvey.Sea) continue;
                    if (terrain.Town[z] != 0 && terrain.Town[z] == terrain.Town[nb]) step = 0;
                    int next = cost + step;
                    if (next > distance[nb] || (next == distance[nb] && district[z] >= district[nb])) continue;
                    distance[nb] = next;
                    district[nb] = district[z];
                    queue.Push(nb, next);
                }
            }
        }

        private void Relax()
        {
            int n = seats.Count;
            var counts = new int[n];
            var cx = new double[n];
            var cy = new double[n];
            var best = new double[n];
            centers.Clear();
            for (int i = 0; i < n; i++)
            {
                centers.Add(seats[i]);
                best[i] = terrain.Town[seats[i]] == 0 && rank[seats[i]] == 0 ? double.MaxValue : 0;
            }
            foreach (int z in component)
            {
                int id = district[z];
                counts[id]++;
                cx[id] += z % width;
                cy[id] += z / width;
            }
            bool moved = false;
            foreach (int z in component)
            {
                int id = district[z];
                if (best[id] == 0 || terrain.Town[z] > 0) continue;
                double dx = z % width - cx[id] / counts[id], dy = z / width - cy[id] / counts[id];
                double score = (dx * dx + dy * dy + 3.0) * terrain.SeatPenalty(z) * Variation(z);
                if (score < best[id]) { best[id] = score; centers[id] = z; }
            }
            for (int i = 0; i < n; i++) moved |= centers[i] != seats[i];
            if (!moved) return;
            foreach (int z in component) { distance[z] = int.MaxValue; district[z] = -1; }
            seats.Clear();
            foreach (int z in centers) AddSeat(z);
            Propagate();
        }

        // Compact reusable binary heap, prioritized by cost then cell index so
        // equal-length paths resolve identically across .NET and Unity/Mono.
        private sealed class Frontier
        {
            private long[] items = new long[128];
            internal int Count { get; private set; }

            internal void Push(int cell, int cost)
            {
                if (Count >= items.Length) Array.Resize(ref items, items.Length * 2);
                int i = Count++;
                long value = ((long)cost << 32) | (uint)cell;
                while (i > 0)
                {
                    int p = (i - 1) >> 1;
                    if (items[p] <= value) break;
                    items[i] = items[p];
                    i = p;
                }
                items[i] = value;
            }

            internal int Pop(out int cost)
            {
                long value = items[0], tail = items[--Count];
                int i = 0;
                while (2 * i + 1 < Count)
                {
                    int child = 2 * i + 1;
                    if (child + 1 < Count && items[child + 1] < items[child]) child++;
                    if (items[child] >= tail) break;
                    items[i] = items[child];
                    i = child;
                }
                items[i] = tail;
                cost = (int)(value >> 32);
                return (int)(value & 0xffffffffL);
            }
        }
    }
}
