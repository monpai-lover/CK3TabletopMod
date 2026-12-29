using System;
namespace CK3TabletopMod
{
    // Four blocks of six ranks, aligned with the longest axis. The
    // captain's destination is never itself an escort position.
    internal struct ResidentFormation
    {
        internal const int Capacity=192;
        internal int X,Y,Dx,Dy;

        internal void Design(int x,int y,int u,int v)
        {
            X=u; Y=v;
            bool across=Math.Abs(x-u)>Math.Abs(y-v);
            Dx=across?(u>x?1:-1):0;
            Dy=across?0:(v>=y?1:-1);
        }

        internal void Seat(int index,out int x,out int y)
        {
            int block=index/48;
            int k=index%48;
            int row=1+k/8+(block>>1)*6;
            int side=(1+((k&7)>>1)+(block&1)*4)*((k&1)==0?-1:1);
            x=X-Dx*row-Dy*side;
            y=Y-Dy*row+Dx*side;
        }

        // Expand from the captain one complete square ring at a time.
        // A second-choice slot never belongs to another soldier.
        internal static void Watch(int index,out int x,out int y)
        {
            int r=1;
            while(index>=8*r){index-=8*r;r++;}
            int side=r*2;
            if(index<side){x=index-r;y=-r;}
            else if(index<2*side){x=r;y=index-side-r;}
            else if(index<3*side){x=r-(index-2*side);y=r;}
            else{x=-r;y=r-(index-3*side);}
        }

        // An explicit follow task has already won the native priority
        // decision. It never delays a meal or a personal decision.
        internal static bool Rally(bool ordered,bool hungry,bool titled)
        {
            return ordered || !hungry && !titled;
        }

        // Shorten only the walk that has already won the actor's decision.
        // A hungry soldier must never wait for a new order or miss a meal.
        internal static bool Allowed(bool ordered,bool idleWalk,bool hungry,bool titled,bool starving,bool combat)
        {
            return !starving && !combat && Rally(ordered || idleWalk,hungry,titled);
        }

        internal static bool Shorter(float original,float next)
        {
            return original>=100 && next>0 && next<original;
        }

        internal static bool Hold(long group,long actor,int tick,bool safe,bool far,bool quiet)
        {
            // Adjacent soldiers join one of four files. No changed timers.
            return safe && far && quiet && ((group+(actor>>2)+tick)&3)!=0;
        }
    }
}
