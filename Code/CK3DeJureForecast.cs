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
        // The old and new outlines are needed only for manually named
        // territories. A title can lose its name even if its land survives.
        internal sealed class ManualName
        {
            internal readonly int Tier, Index, Target;
            internal readonly string Name, NewName;
            internal readonly bool Locked;
            internal readonly string[] Readings;
            internal readonly List<int> Original = new List<int>();
            internal readonly List<int> Proposed = new List<int>();
            internal int Overlap;

            internal bool Matches(string query)
            {
                if (string.IsNullOrEmpty(query)) return true;
                bool Contains(string text) => text != null && text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
                if (Contains(Name) || Contains(NewName)) return true;
                if (Readings != null)
                    foreach (string reading in Readings)
                        if (Contains(reading)) return true;
                return false;
            }

            internal ManualName(int tier, int index, DeJureTitle source, int target, DeJureTitle destination)
            {
                Tier = tier;
                Index = index;
                Target = target;
                Name = source.Name;
                NewName = destination?.Name;
                Locked = source.ToponymStyle == -2;
                if (source.HasReadings) Readings = (string[])source.Readings.Clone();
            }
        }

        private readonly List<ManualName> manualNames;
        internal readonly List<ManualName> KeptNames = new List<ManualName>();
        internal readonly List<ManualName> LostNames = new List<ManualName>();

        internal bool SameManualNames(CK3DeJureForecast other)
        {
            if (other == null || BeforeLocks != other.BeforeLocks) return false;
            for (int i = 0; i < BeforeLocks; i++)
            {
                ManualName a = manualNames[i], b = other.manualNames[i];
                if (a.Tier != b.Tier || a.Index != b.Index || a.Name != b.Name || a.Locked != b.Locked ||
                    !DeJureTitle.SameReadings(a.Readings, b.Readings)) return false;
            }
            return true;
        }

        internal CK3DeJureForecast(CK3DeJureRegister old, CK3DeJureRegister next, Func<int, int, int> successor,
            Func<int, int, int> manualSuccessor = null)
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
                ManualName[] originalNames = null, proposedNames = null;
                for (int i = 0; i < old.Titles[tier].Count; i++)
                {
                    if (!old.Active(tier, i)) continue;
                    layer.Previous++;
                    if (successor(tier, i) >= 0) layer.Retained++;
                    DeJureTitle title = old.Titles[tier][i];
                    if (!title.HasManualName) continue;
                    if (manualNames == null) manualNames = new List<ManualName>();
                    if (originalNames == null)
                    {
                        originalNames = new ManualName[old.Titles[tier].Count];
                        proposedNames = new ManualName[next.Titles[tier].Count];
                    }
                    int to = (manualSuccessor ?? successor)(tier, i);
                    var destination = next.Active(tier, to) ? next.Titles[tier][to] : null;
                    if (destination == null || !destination.SameManualName(title)) { destination = null; to = -1; }
                    var entry = new ManualName(tier, i, title, to, destination);
                    manualNames.Add(entry);
                    originalNames[i] = entry;
                    if (to < 0) LostNames.Add(entry);
                    else
                    {
                        proposedNames[to] = entry;
                        KeptNames.Add(entry);
                    }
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
                    if (originalNames != null)
                    {
                        ManualName name = original >= 0 ? originalNames[original] : null;
                        if (name != null)
                        {
                            name.Original.Add(z);
                            if (drawn >= 0 && drawn == name.Target) name.Overlap++;
                        }
                        if (drawn >= 0) proposedNames[drawn]?.Proposed.Add(z);
                    }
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

            // Automatic close-up for a name in the ledger. Red is the old
            // footprint only, gold is the common ground and green is new land.
            internal Miniature(CK3DeJureForecast survey, ManualName place)
            {
                int stride = survey.Width;
                int x0 = stride, y0 = survey.Height, x1 = 0, y1 = 0;
                void Include(int z)
                {
                    int x = z % stride, y = z / stride;
                    x0 = Math.Min(x0, x);
                    x1 = Math.Max(x1, x);
                    y0 = Math.Min(y0, y);
                    y1 = Math.Max(y1, y);
                }
                foreach (int cell in place.Original) Include(cell);
                foreach (int cell in place.Proposed) Include(cell);
                int h = Math.Max(9, Math.Max(y1 - y0 + 5, (x1 - x0 + 6) / 2));
                int w = h * 2;
                int left = (x0 + x1 + 1 - w) / 2, bottom = (y0 + y1 + 1 - h) / 2;
                // Allocate by the actual map size, never the padded crop.
                var focus = new byte[stride * survey.Height];
                foreach (int cell in place.Original) focus[cell] |= Before;
                foreach (int cell in place.Proposed) focus[cell] |= After;

                Width = 640;
                Height = 320;
                RGB = new byte[Width * Height * 3];
                var cells = survey.Layers[place.Tier].Cells;
                Fill(0, 0, Width, Height, Grid);
                int lastX = Math.Min(w, stride - left), lastY = Math.Min(h, survey.Height - bottom);
                for (int y = Math.Max(0, -bottom); y < lastY; y++)
                {
                    int sy = y + bottom;
                    for (int x = Math.Max(0, -left); x < lastX; x++)
                    {
                        int sx = x + left;
                        int cell = cells[sy * stride + sx];
                        int selected = focus[sy * stride + sx];
                        int tint = selected != 0 ? Ink(selected) : (cell & Both) != 0 ? Land : Water;
                        int xMin = x * Width / w, xMax = (x + 1) * Width / w;
                        int yMin = y * Height / h, yMax = (y + 1) * Height / h;
                        if (xMax <= xMin || yMax <= yMin) continue;
                        int gutter = w <= 96 ? 1 : 0;
                        Fill(xMin, yMin, xMax - gutter, yMax - gutter, tint);
                        // Dim the surrounding borders so the selected territory
                        // remains clear even among many single-cell counties.
                        if (selected != 0 || w > 240) continue;
                        if (((cell >> East) & Both) != 0) Fill(xMax - 2, yMin, xMax, yMax, Coast);
                        if (((cell >> North) & Both) != 0) Fill(xMin, yMax - 2, xMax, yMax, Coast);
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
