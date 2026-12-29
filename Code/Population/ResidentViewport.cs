using System;

namespace CK3TabletopMod
{
    // Layout is fixed for one loaded world. Adjacent zones often belong to
    // the same map chunk. Keep the first encounter order and insert once.
    // The camera still computes its own trapezoid and clears the old flags.
    internal static class ResidentViewport
    {
        struct Cell
        {
            internal TileZone Zone;
            internal MapChunk Chunk;
            internal int Top, Id;
        }
        static TileZone[,] grid;
        static Cell[] cells;
        static int[] stamp;
        static int turn;
        static int rows, columns;

        internal static void Clear()
        {
            grid = null;
            cells = null;
            stamp = null;
            turn = rows = columns = 0;
        }

        internal static void Prepare(ZoneCalculator source, MapChunk[] chunks)
        {
            Clear();
            if (source?.map == null || chunks == null || chunks.Length == 0) return;
            int w = source.zones_total_x, h = source.zones_total_y;
            if (w <= 0 || h <= 0 || w != source.map.GetLength(0) || h != source.map.GetLength(1) ||
                source.map.Length > 1048576) return;
            var flat = new Cell[w*h];
            int i = 0;
            for (int x=0; x<w; x++)
                for (int y=0; y<h; y++)
                {
                    var z = source.map[x,y];
                    var chunk = z?.chunk;
                    if (chunk == null || (uint)chunk.id >= (uint)chunks.Length ||
                        chunks[chunk.id] != chunk || z.top_left_corner_tile == null) return;
                    flat[i++] = new Cell { Zone=z, Chunk=chunk, Id=chunk.id, Top=z.top_left_corner_tile.y };
                }
            rows = h;
            columns = w;
            cells = flat;
            stamp = new int[chunks.Length];
            grid = source.map;
        }

        internal static bool TryFill(ZoneCamera camera, int left, int bottom, int width, int height,
            int firstCentered, float bar)
        {
            if (cells == null || camera._zone_manager.map != grid ||
                (uint)left >= (uint)columns || (uint)bottom >= (uint)rows ||
                (uint)width > (uint)columns || (uint)height > (uint)rows ||
                (left == 0 && bottom == 0 && width == columns && height == rows)) return false;
            var visible = camera._visible_zones;
            var chunks = camera._set_visible_chunks;
            if (visible.Count != 0 || chunks.Count != 0 || camera._list_visible_chunks.Count != 0) return false;
            if (turn == int.MaxValue)
            {
                Array.Clear(stamp,0,stamp.Length);
                turn = 0;
            }
            int pass = ++turn;
            int right = left+width, top = bottom+height;
            int stopX = Math.Min(columns,right+1), stopY = Math.Min(rows,top+1);
            for (int x=left; x<stopX; x++)
            {
                int next = x*rows+bottom;
                bool inside = x >= firstCentered && x < right;
                for (int y=bottom; y<stopY; y++)
                {
                    ref var cell = ref cells[next++];
                    var z = cell.Zone;
                    visible.Add(z);
                    z.visible = true;
                    if (inside && y < top && !(cell.Top < bar)) z.visible_main_centered = true;
                    if (stamp[cell.Id] == pass) continue;
                    stamp[cell.Id] = pass;
                    chunks.Add(cell.Chunk);
                }
            }
            camera._list_visible_chunks.AddRange(chunks);
            return true;
        }
    }
}
