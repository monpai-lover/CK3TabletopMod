using System.Collections.Generic;

namespace CK3TabletopMod
{
    // Project long runs of adjacent zones once rather than drawing every tile of
    // a large kingdom separately. Holes and disconnected islands keep their edges.
    internal sealed class CK3BorderShape
    {
        internal struct Span
        {
            internal readonly int X, Y, EndX, EndY;

            internal Span(int x, int y, int endX, int endY)
            {
                X = x; Y = y; EndX = endX; EndY = endY;
            }
        }

        internal readonly List<Span> Fill = new List<Span>();
        internal readonly List<Span> Edges = new List<Span>();
        private readonly int width;
        private readonly HashSet<int> cells;

        internal CK3BorderShape(int width, IEnumerable<int> changes)
        {
            this.width = width;
            cells = new HashSet<int>(changes);
            foreach (int z in cells)
            {
                int x = z % width, y = z / width;
                if (!Contains(x - 1, y))
                {
                    int end = x + 1;
                    while (Contains(end, y)) end++;
                    Fill.Add(new Span(x, y, end, y + 1));
                }
                Trace(x, y, -1, 0);
                Trace(x, y, 1, 0);
                Trace(x, y, 0, -1);
                Trace(x, y, 0, 1);
            }
            cells = null;
        }

        private bool Contains(int x, int y)
        {
            return x >= 0 && y >= 0 && x < width && cells.Contains(y * width + x);
        }

        private void Trace(int x, int y, int dx, int dy)
        {
            if (Contains(x + dx, y + dy)) return;
            // A run follows the tangent of this face in the positive direction.
            int tx = dy == 0 ? 0 : 1, ty = 1 - tx;
            if (Contains(x - tx, y - ty) && !Contains(x + dx - tx, y + dy - ty)) return;
            int u = x + tx, v = y + ty;
            while (Contains(u, v) && !Contains(u + dx, v + dy))
            {
                u += tx;
                v += ty;
            }
            int ox = dx > 0 ? 1 : 0, oy = dy > 0 ? 1 : 0;
            Edges.Add(new Span(x + ox, y + oy, u + ox, v + oy));
        }
    }
}
