namespace CK3TabletopMod
{
    internal static class ResidentCoast
    {
        // A dock occupies a wet rectangle with at least one orthogonal
        // shoreline neighbour. Inspect the actual map, including edges.
        // The native test still decides ownership, depth and island.
        internal static bool Possible(MapBox world,WorldTile center,BuildingFundament f)
        {
            int x0=center.x-f.left, x1=x0+f.width;
            int y0=center.y-f.bottom, y1=y0+f.height;
            if (x0<0 || y0<0 || x1>MapBox.width || y1>MapBox.height) return false;
            for (int x=x0; x<x1; x++)
                for (int y=y0; y<y1; y++)
                    if (world.GetTileSimple(x,y).Type.ground) return false;
            for (int x=x0; x<x1; x++)
                if (y0>0 && world.GetTileSimple(x,y0-1).Type.ground ||
                    y1<MapBox.height && world.GetTileSimple(x,y1).Type.ground) return true;
            for (int y=y0; y<y1; y++)
                if (x0>0 && world.GetTileSimple(x0-1,y).Type.ground ||
                    x1<MapBox.width && world.GetTileSimple(x1,y).Type.ground) return true;
            return false;
        }
    }
}
