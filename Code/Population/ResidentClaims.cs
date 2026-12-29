using System.Collections.Generic;

namespace CK3TabletopMod
{
    // WorldBox assigns ownership through TileZone.setCity. Track that
    // membership only. Colours and political hierarchy remain live queries.
    internal sealed class ResidentClaims
    {
        internal struct Cell
        {
            internal TileZone Zone;
            internal int Pixel;
        }

        struct Link
        {
            internal City Owner;
            internal int Offset;
            internal Cell Cell;
        }

        internal readonly Dictionary<City,List<Cell>> Groups = new Dictionary<City,List<Cell>>();
        List<TileZone> source;
        Link[] links;
        int width, height;

        internal void Clear()
        {
            source = null;
            links = null;
            Groups.Clear();
        }

        internal bool Prepare(List<TileZone> all,int w,int h)
        {
            if (source == all && links != null && links.Length == all.Count && w == width && h == height)
                return true;
            Clear();
            if (w <= 0 || h <= 0 || (long)w*h != all.Count) return false;
            links = new Link[all.Count];
            var pixels = new bool[all.Count];
            for (int i=0; i<all.Count; i++)
            {
                var z = all[i];
                if (z == null || (uint)z.id >= (uint)all.Count || links[z.id].Cell.Zone != null ||
                    (uint)z.x >= (uint)w || (uint)z.y >= (uint)h || pixels[z.y*w+z.x])
                {
                    Clear();
                    return false;
                }
                int pixel = z.y*w+z.x;
                pixels[pixel] = true;
                links[z.id].Cell = new Cell { Zone=z,Pixel=pixel };
                if (z.city != null) Update(z);
            }
            source = all;
            width = w;
            height = h;
            return true;
        }

        internal void Update(TileZone z)
        {
            if (links == null) return;
            if ((uint)z.id >= (uint)links.Length || links[z.id].Cell.Zone != z)
            {
                Clear();
                return;
            }
            ref var link = ref links[z.id];
            var city = z.city;
            if (link.Owner == city) return;
            if (link.Owner != null)
            {
                var previous = Groups[link.Owner];
                int last = previous.Count-1;
                if (link.Offset < last)
                {
                    var moved = previous[last];
                    previous[link.Offset] = moved;
                    links[moved.Zone.id].Offset = link.Offset;
                }
                previous.RemoveAt(last);
                if (last == 0) Groups.Remove(link.Owner);
            }
            link.Owner = city;
            if (city == null) return;
            if (!Groups.TryGetValue(city,out var group)) Groups.Add(city,group = new List<Cell>());
            link.Offset = group.Count;
            group.Add(link.Cell);
        }
    }
}
