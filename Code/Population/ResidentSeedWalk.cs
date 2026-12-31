using System;
using System.Runtime.CompilerServices;
namespace CK3TabletopMod
{
    // Two bits per tile. Only topology is recorded. Water, ownership, type,
    // growth, plants, tile targets and world laws are never cached here.
    internal sealed class ResidentSeedWalk
    {
        readonly int[] delta;
        readonly byte[] cells;
        readonly int width;

        internal ResidentSeedWalk(int count,int w)
        {
            width=w;
            delta=new[]{-1,1,-w,w,-1-w,-1+w,1-w,1+w};
            cells=new byte[(count+3)>>2];
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal int State(int i){return cells[i>>2]>>((i&3)*2)&3;}

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool Known(int i){return State(i)!=0;}
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool Regular(int i){return State(i)==1;}

        internal bool Learn<T>(int index,T[] tiles,T[] adjacent) where T:class
        {
            bool ok=width>=3 && index>width && index<tiles.Length-width-1 &&
                index%width!=0 && index%width!=width-1 && adjacent!=null && adjacent.Length==8;
            if(ok)for(int j=0;j<8;j++)
            {
                if(!ReferenceEquals(adjacent[j],tiles[index+delta[j]]) || adjacent[j]==null)
                {ok=false;break;}
            }
            cells[index>>2]|=(byte)((ok?1:2)<<((index&3)*2));
            return ok;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal int Pick(int index,System.Random random){return index+delta[random.Next(0,8)];}
    }
}
