using System;

namespace CK3TabletopMod
{
    /// <summary>
    /// One sample per 8 x 8 WorldBox zone. A bit represents a tile, including
    /// water running through the middle of a zone. The largest connected patch
    /// of dry ground determines which banks can be reached from a settlement.
    /// </summary>
    internal sealed class CK3TerrainSurvey
    {
        private const ulong West = 0x0101010101010101UL;
        private const ulong East = West << 7;

        internal struct Sample
        {
            internal ulong Dry, MainBank, Ridge, Roads;
            internal int HeightSum, Roughness;
            internal int MinHeight, MaxHeight;
            internal int Height, Ground, Grade;
            internal bool Known;

            internal void Observe(int x, int y, bool dry, int height, int relief, bool road)
            {
                Known = true;
                if (!dry) return;
                ulong bit = 1UL << ((x & 7) + ((y & 7) << 3));
                if ((Dry & bit) != 0) return;
                if (Dry == 0 || height < MinHeight) MinHeight = height;
                if (Dry == 0 || height > MaxHeight) MaxHeight = height;
                Dry |= bit;
                Ground++;
                HeightSum += height;
                Roughness += relief;
                if (relief >= 2) Ridge |= bit;
                if (road) Roads |= bit;
            }

            internal void Complete()
            {
                // Synthetic flat fallback applies only when a historical map is
                // imported before its tile data exists, never in known water.
                if (!Known)
                {
                    Dry = MainBank = ulong.MaxValue;
                    Ground = 64;
                    return;
                }
                if (Ground == 0) { Grade = 80; return; }
                Height = HeightSum / Ground;
                Grade = Math.Min(58, (Roughness * 17 + Ground / 2) / Ground) +
                    Math.Min(12, (MaxHeight - MinHeight) / 2);
                if (Ground == 64) MainBank = Dry;
                else
                {
                    MainBank = LargestPatch(Dry);
                    int patch = CountBits(MainBank);
                    Grade += (64 - Ground) / 7 + (Ground - patch) / 3;
                }
            }

            private static ulong LargestPatch(ulong mask)
            {
                ulong best = 0;
                int size = 0;
                while (mask != 0)
                {
                    ulong next = mask & (~mask + 1UL);
                    ulong current;
                    do
                    {
                        current = next;
                        next |= mask & Adjacent(current);
                    } while (next != current);
                    int count = CountBits(current);
                    if (count > size) { best = current; size = count; }
                    mask &= ~current;
                    if (size >= CountBits(mask)) break;
                }
                return best;
            }
        }

        private static int CountBits(ulong field)
        {
            int count = 0;
            while (field != 0) { field &= field - 1; count++; }
            return count;
        }

        internal readonly int Width, Height;
        internal readonly long[] Town, Realm, Culture;
        private readonly Sample[] samples;
        private readonly byte[] right, up;
        internal const int Sea = 255;
        internal const int MinimumLand = 20;

        internal CK3TerrainSurvey(int width, int height)
        {
            if (width < 1 || height < 1) throw new ArgumentOutOfRangeException();
            Width = width;
            Height = height;
            int count = checked(width * height);
            samples = new Sample[count];
            Town = new long[count];
            Realm = new long[count];
            Culture = new long[count];
            right = new byte[count];
            up = new byte[count];
        }

        internal void SetSample(int cell, Sample sample)
        {
            samples[cell] = sample;
        }

        internal void Observe(int cell, int x, int y, bool onLand, int elevation, int relief, bool road)
        {
            samples[cell].Observe(x, y, onLand, elevation, relief, road);
        }

        internal void Complete()
        {
            for (int z = 0; z < samples.Length; z++) samples[z].Complete();
            for (int z = 0; z < samples.Length; z++)
            {
                right[z] = z % Width == Width - 1 ? (byte)Sea : Measure(samples[z], samples[z + 1], true);
                up[z] = z >= samples.Length - Width ? (byte)Sea : Measure(samples[z], samples[z + Width], false);
            }
        }

        internal bool Habitable(int cell)
        {
            return samples[cell].Known && (samples[cell].Ground >= MinimumLand ||
                (Town[cell] > 0 && samples[cell].Ground > 0));
        }

        // Count empty columns or rows between the bank and the zone edge.
        // Two nearly full shore zones can still hide a wide channel.
        private static int Inset(ulong dry, bool across, bool farSide)
        {
            int step = across ? 1 : 8;
            ulong edge = across ? West : 255UL;
            for (int i = 0; i < 4; i++)
                if ((dry & (edge << ((farSide ? 7 - i : i) * step))) != 0) return i;
            return 4;
        }

        private static ulong Adjacent(ulong tiles)
        {
            return (tiles >> 8) | (tiles << 8) | ((tiles & ~West) >> 1) | ((tiles & ~East) << 1);
        }

        // Between the two largest land patches, traverse connected dry tiles
        // for free, then allow one additional tile of water per pass. This
        // catches a channel running entirely inside a zone: a tiny strip on
        // its far side can touch the neighbor without joining the main banks.
        // Two 8x8 masks suffice, with no per-edge queues or allocations.
        private static bool CanFord(Sample a, Sample b, int shift, ulong side)
        {
            ulong left = a.MainBank, right = 0;
            for (int water = 0; water <= 3; water++)
            {
                bool step = water > 0;
                for (;;)
                {
                    ulong contactA = Adjacent(left) | ((right & side) << shift);
                    ulong contactB = Adjacent(right) | ((left >> shift) & side);
                    ulong nextA = left | (step ? contactA : contactA & a.Dry);
                    ulong nextB = right | (step ? contactB : contactB & b.Dry);
                    if ((nextB & b.MainBank) != 0) return true;
                    if (left == nextA && right == nextB) break;
                    left = nextA;
                    right = nextB;
                    step = false;
                }
            }
            return false;
        }

        internal static byte Measure(Sample a, Sample b, bool across)
        {
            if (a.Ground == 0 || b.Ground == 0) return Sea;
            // Move a's right/top edge onto b's left/bottom edge. Shared low
            // passes cost less than a continuous crest. A thin river is fordable,
            // a broad channel between two coasts divides the land components.
            int shift = across ? 7 : 56;
            ulong side = across ? West : 255UL;
            ulong dry = (a.Dry >> shift) & b.Dry & side;
            if (dry == 0 && (a.Ground < 38 || b.Ground < 38 ||
                Inset(a.Dry, across, true) + Inset(b.Dry, across, false) >= 4)) return Sea;
            ulong bank = (a.MainBank >> shift) & b.MainBank & side;
            if (bank == 0 && !CanFord(a, b, shift, side)) return Sea;
            ulong ridges = (a.Ridge >> shift) | b.Ridge;
            int contact = CountBits(bank);
            int passes = CountBits(bank & ~ridges);
            int rough = (a.Grade + b.Grade) / 2;
            int rise = Math.Min(62, Math.Max(0, Math.Abs(a.Height - b.Height) - 1) * 2);
            int water = contact == 0 ? 68 : (8 - contact) * (8 - contact) / 3;
            int crest = passes == 0 && contact > 0 ? 28 : Math.Max(0, contact - passes);
            int path = ((a.Roads >> shift) & b.Roads & dry) == 0 ? 0 : 3;
            return (byte)Math.Min(230, 10 + rough + rise + water + crest - path);
        }

        internal int Neighbor(int z, int direction)
        {
            switch (direction)
            {
                case 0: return z % Width == 0 ? -1 : z - 1;
                case 1: return z % Width == Width - 1 ? -1 : z + 1;
                case 2: return z < Width ? -1 : z - Width;
                default: return z >= samples.Length - Width ? -1 : z + Width;
            }
        }

        // Callers pass orthogonal neighbors. Store one edge per direction,
        // guaranteeing equal costs in both directions without per-flood sampling.
        internal int Crossing(int a, int b)
        {
            if (a > b) { int swap = a; a = b; b = swap; }
            return b - a == Width ? up[a] : right[a];
        }

        internal float Barrier(int a, int b)
        {
            int cost = Crossing(a, b);
            return cost == Sea ? 1f : Math.Min(1f, Math.Max(0, cost - 10) / 63f);
        }

        // Encourage seats on accessible flats and inside existing settlements.
        // A long walk through the mountains is a reason to split, but not to
        // choose the summit itself as the seat of a new district.
        internal int SeatPenalty(int z)
        {
            return 32 + samples[z].Grade * 2 + (64 - samples[z].Ground) / 2;
        }
    }
}
