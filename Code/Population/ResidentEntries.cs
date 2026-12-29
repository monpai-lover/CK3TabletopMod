using System;
namespace CK3TabletopMod
{
    // Retained people are evaluated on every rendered frame. In a crowded
    // view consider a quarter of the remaining doorways per tick. A gap,
    // jump or newly opened view immediately restores the full search.
    internal struct ResidentEntries
    {
        double priorTime;
        float priorX,priorY,priorSize;
        int priorFrame,turn;
        internal int Next(int kept,int limit,double time,float x,float y,float size,int frame,out int phase)
        {
            float d=size*.125f;
            bool crowded=kept<limit && kept*4>=limit*3 && priorFrame!=0 &&
                frame==priorFrame+1 && time>priorTime && time-priorTime<.125 &&
                size>0 && Math.Abs(size-priorSize)<d && Math.Abs(x-priorX)<d && Math.Abs(y-priorY)<d;
            priorX=x; priorY=y; priorSize=size;
            priorTime=time; priorFrame=frame;
            if(crowded)
            {
                phase=turn;
                turn=(turn+1)&3;
                return 4;
            }
            if(kept<limit)turn=0;
            phase=0;
            return 1;
        }
    }
}
