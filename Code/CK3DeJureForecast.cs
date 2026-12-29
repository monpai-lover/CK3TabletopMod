using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    /// <summary>
    /// Read-only comparison for the full-map survey. An edge is counted once
    /// (east or north), independently of title ordering and display names.
    /// </summary>
    internal sealed class CK3DeJureForecast
    {
        internal const int Before = 1, After = 2, Both = Before | After;
        internal const int East = 2, North = 4, Reassigned = 64;

        internal sealed class Layer
        {
            internal int Previous, Proposed, Retained;
            internal int AddedEdges, RemovedEdges, UnchangedEdges;
            internal int ChangedArea;
            // Two bits each for coverage, the eastern edge and the northern edge.
            internal readonly byte[] Cells;

            internal Layer(int count) { Cells = new byte[count]; }

            internal void Edge(int cell, int shift, int state)
            {
                if (state == 0) return;
                if (state == Both) UnchangedEdges++;
                else if (state == Before) RemovedEdges++;
                else AddedEdges++;
                Cells[cell] |= (byte)(state << shift);
            }
        }

        internal readonly int Width, Height;
        internal readonly Layer[] Layers = new Layer[CK3DeJureRegister.Tiers];
        internal readonly int AddedLand, RemovedLand, BeforeLocks, AfterLocks;
        internal readonly bool Changed;
        // A disappearing title has no proposed copy to compare on confirmation.
        // Preserve just the manual fields, including edits made to a single style.
        private struct ManualName
        {
            internal int Key;
            internal string LockedBase;
            internal string[] Readings;
        }
        private readonly List<ManualName> manualNames;

        internal bool SameManualNames(CK3DeJureForecast other)
        {
            if (other == null || BeforeLocks != other.BeforeLocks) return false;
            for (int i = 0; i < BeforeLocks; i++)
            {
                ManualName a = manualNames[i], b = other.manualNames[i];
                if (a.Key != b.Key || a.LockedBase != b.LockedBase ||
                    !DeJureTitle.SameReadings(a.Readings, b.Readings)) return false;
            }
            return true;
        }

        internal CK3DeJureForecast(CK3DeJureRegister old, CK3DeJureRegister next, Func<int, int, int> successor)
        {
            if (old == null || next == null || old.Width != next.Width || old.Height != next.Height ||
                old.County == null || next.County == null || old.County.Length != next.County.Length || successor == null)
                throw new ArgumentException("A survey requires two complete registers of the same territory.");
            Width = old.Width;
            Height = old.Height;
            int length = next.County.Length;
            int[] previous = new int[length], proposed = new int[length];
            for (int tier = 0; tier < Layers.Length; ++tier)
            {
                var layer = Layers[tier] = new Layer(length);
                for (int i = 0; i < old.Titles[tier].Count; i++)
                {
                    if (!old.Active(tier, i)) continue;
                    layer.Previous++;
                    if (successor(tier, i) >= 0) layer.Retained++;
                    DeJureTitle title = old.Titles[tier][i];
                    if (!title.HasManualName) continue;
                    if (manualNames == null) manualNames = new List<ManualName>();
                    manualNames.Add(new ManualName
                    {
                        Key = (tier << 16) | i,
                        LockedBase = title.ToponymStyle == -2 ? title.Name : null,
                        Readings = title.HasReadings ? (string[])title.Readings.Clone() : null
                    });
                    BeforeLocks++;
                }
                foreach (var title in next.Titles[tier])
                {
                    if (title.ZoneCount <= 0) continue;
                    layer.Proposed++;
                    if (title.HasManualName) AfterLocks++;
                }
                for (int z = 0; z < length; ++z)
                {
                    int original = previous[z] = old.At(tier, z);
                    int drawn = proposed[z] = next.At(tier, z);
                    int coverage = (original >= 0 ? Before : 0) | (drawn >= 0 ? After : 0);
                    layer.Cells[z] = (byte)coverage;
                    if (tier == 0 && coverage == Before) RemovedLand++;
                    if (tier == 0 && coverage == After) AddedLand++;
                    if (coverage == Before || coverage == After ||
                        (coverage == Both && successor(tier, original) != drawn))
                    {
                        layer.ChangedArea++;
                        layer.Cells[z] |= Reassigned;
                    }
                    if (z % Width != 0)
                        layer.Edge(z - 1, East, Boundary(previous, proposed, z - 1, z));
                    if (z >= Width)
                        layer.Edge(z - Width, North, Boundary(previous, proposed, z - Width, z));
                }
                if (layer.ChangedArea != 0 || layer.AddedEdges != 0 || layer.RemovedEdges != 0)
                    Changed = true;
            }
        }

        private static int Boundary(int[] old, int[] next, int a, int b)
        {
            bool former = old[a] >= 0 && old[b] >= 0 && old[a] != old[b];
            bool future = next[a] >= 0 && next[b] >= 0 && next[a] != next[b];
            return (former ? Before : 0) | (future ? After : 0);
        }

        // A single small RGB texture for the selected layer. Keep working
        // memory bounded even on maps larger than the native window.
        internal sealed class Miniature
        {
            private const int Water = 0x10252D, Grid = 0x193339, Coast = 0x89AB93;
            private const int Land = 0x38574B, Shift = 0x665541, Gold = 0xEAC584;
            private const int OldInk = 0xFF8265, NewInk = 0x62E2C1;
            private const int Withdrawn = 0x9C4D41, Founded = 0x208875;
            internal readonly int Width, Height;
            internal readonly byte[] RGB;

            private void Fill(int left, int bottom, int right, int top, int color)
            {
                for (int y = bottom; y < top; ++y)
                {
                    int i = 3 * (y * Width + left);
                    for (int x = left; x < right; ++x)
                    {
                        RGB[i++] = (byte)(color >> 16);
                        RGB[i++] = (byte)(color >> 8);
                        RGB[i++] = (byte)color;
                    }
                }
            }

            internal Miniature(CK3DeJureForecast survey, int tier, int mode)
            {
                if ((uint)tier >= survey.Layers.Length || mode < Before || mode > Both)
                    throw new ArgumentOutOfRangeException();
                int w = survey.Width, h = survey.Height;
                double scale = Math.Min(640.0 / w, 320.0 / h);
                Width = Math.Max(1, (int)Math.Round(w * scale));
                Height = Math.Max(1, (int)Math.Round(h * scale));
                // A width of at least one logical UI pixel avoids dotted borders
                // when a 640 px chart is fitted into the standard 326 px panel.
                int line = Math.Min(3, Math.Max(2, (int)Math.Round(scale * .24)));
                RGB = new byte[Width * Height * 3];
                Fill(0, 0, Width, Height, Water);
                for (int x = 0; x < Width; x += 32) Fill(x, 0, x + 1, Height, Grid);
                for (int y = 0; y < Height; y += 32) Fill(0, y, Width, y + 1, Grid);
                byte[] cells = survey.Layers[tier].Cells;
                for (int y = 0; y < h; y++)
                {
                    int bottom = y * Height / h, top = (y + 1) * Height / h;
                    if (top <= bottom) continue;
                    for (int x = 0; x < w; x++)
                    {
                        int z = y * w + x;
                        int cell = cells[z];
                        if ((cell & mode) == 0) continue;
                        int left = x * Width / w, right = (x + 1) * Width / w;
                        if (right <= left) continue;
                        int region = (cell & Both) == Before ? Withdrawn : (cell & Both) == After ? Founded :
                            (cell & Reassigned) != 0 && mode == Both ? Shift : Land;
                        Fill(left, bottom, right, top, region);
                        if (x == 0 || (cells[z - 1] & mode) == 0) Fill(left, bottom, left + 1, top, Coast);
                        if (y == 0 || (cells[z - w] & mode) == 0) Fill(left, bottom, right, bottom + 1, Coast);
                        if (x + 1 == w || (cells[z + 1] & mode) == 0) Fill(right - 1, bottom, right, top, Coast);
                        if (y + 1 == h || (cells[z + w] & mode) == 0) Fill(left, top - 1, right, top, Coast);
                        int east = (cell >> East) & Both, north = (cell >> North) & Both;
                        if ((east & mode) != 0)
                            Fill(Math.Max(left, right - line), bottom, right, top, Ink(east));
                        if ((north & mode) != 0)
                            Fill(left, Math.Max(bottom, top - line), right, top, Ink(north));
                    }
                }
            }

            private static int Ink(int state)
            {
                return state == Before ? OldInk : state == After ? NewInk : Gold;
            }
        }

        // Recompute on confirmation. A changed map with the same number of
        // counties can still have different borders or lose a different name.
        internal static bool SameDesign(CK3DeJureRegister shown, CK3DeJureRegister current)
        {
            if (shown == null || current == null || shown.Width != current.Width || shown.Height != current.Height ||
                shown.County == null || current.County == null || shown.County.Length != current.County.Length) return false;
            for (int z = 0; z < shown.County.Length; z++)
                if (shown.County[z] != current.County[z]) return false;
            for (int tier = 0; tier < CK3DeJureRegister.Tiers; tier++)
            {
                var a = shown.Titles[tier];
                var b = current.Titles[tier];
                if (a.Count != b.Count) return false;
                for (int i = 0; i < a.Count; i++)
                    if (a[i].Parent != b[i].Parent || a[i].ToponymStyle != b[i].ToponymStyle || a[i].Name != b[i].Name ||
                        a[i].HolderId != b[i].HolderId || a[i].Destroyed != b[i].Destroyed ||
                        a[i].ExplicitHolder != b[i].ExplicitHolder || !a[i].SameReadings(b[i])) return false;
            }
            return true;
        }
    }
}
