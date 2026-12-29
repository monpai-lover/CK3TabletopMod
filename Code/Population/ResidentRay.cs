namespace CK3TabletopMod
{
    // Samples the game's straight-line probe in the original float order.
    // The caller permits only finite, nonnegative tile centers and lengths.
    // For 0 <= i <= length the interpolation is already clamped, and an
    // integer cast floors both nonnegative coordinates.
    internal struct ResidentRay
    {
        readonly float startX,startY,dx,dy,length;
        readonly int last;
        int step,previousX,previousY;

        internal ResidentRay(float x,float y,float tx,float ty,float distance)
        {
            startX=x; startY=y;
            dx=tx-x; dy=ty-y;
            length=distance;
            last=(int)distance;
            step=0;
            previousX=previousY=-1;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        internal bool Take(out int x,out int y)
        {
            while(step<=last)
            {
                float t=step++/length;
                // Vector2.Lerp stores its result in two float fields. On
                // Mono an immediate float-to-int conversion may truncate an
                // extended intermediate (550.99998 instead of 551). Round
                // to float before dropping the fractional part.
                x=(int)(float)(startX+dx*t);
                y=(int)(float)(startY+dy*t);
                if(x==previousX && y==previousY)continue;
                previousX=x;
                previousY=y;
                return true;
            }
            x=y=-1;
            return false;
        }
    }
}
