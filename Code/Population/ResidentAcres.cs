using System;

namespace CK3TabletopMod
{
    // Windmills are within range of tile centres whose squared distance
    // is <= 81. Index only geometry. Never retain a tile, owner, building
    // or crop, and keep the native order and the live eligibility checks.
    internal static class ResidentAcres
    {
        const int Width=8, Radius=9, Range=2*Radius+Width;
        static readonly byte[][] nearby=Build();
        static byte[][] Build()
        {
            var all=new byte[Range*Range][];
            var row=new byte[Width*Width];
            for(int x=0;x<Range;x++)
                for(int y=0;y<Range;y++)
                {
                    int used=0;
                    for(int k=0;k<row.Length;k++)
                    {
                        int dx=(k>>3)+Radius-x,dy=(k&7)+Radius-y;
                        if(dx*dx+dy*dy<=Radius*Radius)row[used++]=(byte)k;
                    }
                    byte[] set=used==0?Array.Empty<byte>():new byte[used];
                    Array.Copy(row,set,used);
                    all[x*Range+y]=set;
                }
            return all;
        }

        internal static byte[] Near(TileZone zone,int x,int y)
        {
            var tiles=zone.tiles;
            if(tiles.Length!=Width*Width)return null;
            int left=Width*zone.x, bottom=Width*zone.y;
            int u=x-left+Radius,v=y-bottom+Radius;
            var indices=(uint)u>=Range || (uint)v>=Range ? Array.Empty<byte>():nearby[u*Range+v];
            // ZoneCalculator appends x-major columns. If a mod permutes
            // a relevant slot, do the full original loop in the new order.
            for(int i=0;i<indices.Length;i++)
            {
                int slot=indices[i];
                var tile=tiles[slot];
                if(tile==null || tile.x!=left+(slot>>3) || tile.y!=bottom+(slot&7))return null;
            }
            return indices;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        internal static int Length(WorldTile[] tiles,byte[] indices)
        {
            return indices==null?tiles.Length:indices.Length;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        internal static int At(byte[] indices,int index)
        {
            return indices==null?index:indices[index];
        }
    }
}
