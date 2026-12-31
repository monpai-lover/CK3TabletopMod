using System;
namespace CK3TabletopMod.Fortifications
{
    internal static class CitadelTrace
    {
        // Supercover segment. If a ray goes through the exact junction of
        // four cells, check both flanks so no unit cuts across a gate post.
        internal static bool Hit(byte[] map,int width,int x,int y,int tx,int ty,byte flag=2)
        {
            int dx=Math.Abs(tx-x),dy=Math.Abs(ty-y);
            int sx=x<tx?1:-1,sy=y<ty?width:-width;
            int i=x+y*width;
            int error=dy-dx,stepX=dy*2,stepY=dx*2;
            for(int a=0,b=0;a<dx || b<dy;)
            {
                if(error<0){i+=sx;a++;error+=stepX;}
                else if(error>0){i+=sy;b++;error-=stepY;}
                else
                {
                    if(map[i+sx]==flag || map[i+sy]==flag)return true;
                    i+=sx+sy;a++;b++;error+=stepX-stepY;
                }
                if(map[i]==flag)return true;
            }
            return false;
        }
    }
}
