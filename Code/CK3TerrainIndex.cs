using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    /// <summary>
    /// Small static k-d tree for straits and coastal links. The coast index may
    /// contain several points per title. Stable ID ties keep generation repeatable.
    /// </summary>
    internal sealed class CK3TerrainIndex
    {
        internal struct Point
        {
            internal readonly int Id, Area;
            internal readonly float X, Y;

            internal Point(int id, float x, float y, int area = 1)
            {
                Id = id;
                X = x;
                Y = y;
                Area = area;
            }
        }

        private static readonly IComparer<Point> ByX = Comparer<Point>.Create((a, b) =>
            a.X != b.X ? a.X.CompareTo(b.X) : a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.Id.CompareTo(b.Id));
        private static readonly IComparer<Point> ByY = Comparer<Point>.Create((a, b) =>
            a.Y != b.Y ? a.Y.CompareTo(b.Y) : ByX.Compare(a, b));

        private readonly Point[] points;
        private readonly int[] maxArea;

        internal CK3TerrainIndex(Point[] source)
        {
            points = source;
            maxArea = new int[points.Length];
            Build(0, points.Length, true);
        }

        internal CK3TerrainIndex(List<int> ids, List<DeJureTitle> titles)
        {
            points = new Point[ids.Count];
            for (int i = 0; i < ids.Count; i++)
            {
                int id = ids[i];
                var t = titles[id];
                points[i] = new Point(id, t.Cx, t.Cy, t.ZoneCount);
            }
            maxArea = new int[points.Length];
            Build(0, points.Length, true);
        }

        private int Build(int start, int end, bool across)
        {
            if (end <= start) return 0;
            int mid = start + (end - start) / 2;
            if (end - start > 1) Array.Sort(points, start, end - start, across ? ByX : ByY);
            int largest = Math.Max(Build(start, mid, !across), Build(mid + 1, end, !across));
            return maxArea[mid] = Math.Max(largest, points[mid].Area);
        }

        // Allow several samples on one island to share the current best bound.
        internal void Nearest(int except, float x, float y, float minimumArea, ref float boundSq, ref int best)
        {
            Visit(0, points.Length, true, except, x, y, minimumArea, ref boundSq, ref best, null);
        }

        internal void Within(int except, float x, float y, float radiusSq, List<int> output)
        {
            int unused = -1;
            output.Clear();
            Visit(0, points.Length, true, except, x, y, 0, ref radiusSq, ref unused, output);
            output.Sort();
        }

        private void Visit(int start, int end, bool across, int except, float x, float y,
            float minimumArea, ref float boundSq, ref int best, List<int> output)
        {
            if (end <= start) return;
            int mid = start + (end - start) / 2;
            if (maxArea[mid] < minimumArea) return;
            var p = points[mid];
            float dx = x - p.X, dy = y - p.Y;
            float distance = dx * dx + dy * dy;
            if (p.Id != except && p.Area >= minimumArea && distance <= boundSq)
            {
                if (output != null) output.Add(p.Id);
                else if (distance < boundSq || best < 0 || p.Id < best)
                {
                    best = p.Id;
                    boundSq = distance;
                }
            }
            float delta = across ? dx : dy;
            bool left = delta < 0;
            Visit(left ? start : mid + 1, left ? mid : end, !across,
                except, x, y, minimumArea, ref boundSq, ref best, output);
            if (delta * delta <= boundSq)
                Visit(left ? mid + 1 : start, left ? end : mid, !across,
                    except, x, y, minimumArea, ref boundSq, ref best, output);
        }
    }
}
