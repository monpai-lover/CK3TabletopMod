using System;

namespace CK3TabletopMod
{
    // Group sparse pixel writes into tight rectangles in 64x64 map cells.
    // The small staging texture is uploaded once. Dense frames, invalid
    // tiles and excessive copy counts use the complete map upload instead.
    internal sealed class ResidentFlashRegions
    {
        internal const int Size=128;
        const int Limit=48;
        internal struct Block
        {
            internal int X,Y,Width,Height,U,V;
        }
        internal readonly Block[] Blocks=new Block[Limit];
        internal int Count;
        internal readonly int Width, Height;
        readonly byte[] lookup;
        readonly int columns;
        readonly int[] dirty=new int[Limit];

        internal ResidentFlashRegions(int width,int height)
        {
            Width=width;
            Height=height;
            columns=(width+63)>>6;
            lookup=new byte[columns*((height+63)>>6)];
        }

        internal void Begin()
        {
            for(int i=0;i<Count;i++)lookup[dirty[i]]=0;
            Count=0;
        }

        internal bool Add(int id)
        {
            if((uint)id>=(uint)(Width*Height))return false;
            int y=id/Width,x=id-y*Width;
            int key=(y>>6)*columns+(x>>6);
            int position=lookup[key]-1;
            if(position<0)
            {
                if(Count==Limit)return false;
                dirty[Count]=key;
                Blocks[Count]=new Block { X=x,Y=y,Width=1,Height=1 };
                lookup[key]=(byte)(++Count);
                return true;
            }
            ref var b=ref Blocks[position];
            int right=Math.Max(b.X+b.Width,x+1),top=Math.Max(b.Y+b.Height,y+1);
            b.X=Math.Min(b.X,x);
            b.Y=Math.Min(b.Y,y);
            b.Width=right-b.X;
            b.Height=top-b.Y;
            return true;
        }

        internal bool Pack<T>(T[] field,T[] strip) where T:struct
        {
            if(Count==0 || strip.Length!=Size*Size || field.Length!=Width*Height)return false;
            int right=0,top=0,baseY=0;
            for(int i=0;i<Count;i++)
            {
                ref var b=ref Blocks[i];
                if(right+b.Width>Size){right=0;baseY=top;}
                if(baseY+b.Height>Size)return false;
                b.U=right;
                b.V=baseY;
                right+=b.Width;
                top=Math.Max(top,baseY+b.Height);
            }
            for(int i=0;i<Count;i++)
            {
                ref var b=ref Blocks[i];
                int from=b.Y*Width+b.X,to=b.V*Size+b.U;
                for(int line=0;line<b.Height;line++,from+=Width,to+=Size)
                {
                    if(b.Width==1)strip[to]=field[from];
                    else Array.Copy(field,from,strip,to,b.Width);
                }
            }
            return true;
        }
    }
}
