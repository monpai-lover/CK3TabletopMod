using System;
using UnityEngine;

namespace CK3TabletopMod
{
    // One value contains every mutable part of sampling. A candidate can
    // be projected on a worker without changing a trip beyond the draw cap.
    internal struct ResidentMotion
    {
        internal WorldTile Tile;
        internal Vector2 Position;
        internal float Facing;
        internal double Departure;
        internal int Edge;
        internal bool Moving;

        internal bool Advance(int length,double now,float speed,float offset,out float fraction,out bool back)
        {
            double clock=now*speed+offset;
            double time=clock-Departure;
            int cycle=length*2+7;
            if(time<0 || time>=cycle)
            {
                time=clock%cycle;
                if(time<0)time+=cycle;
                Departure=clock-time;
            }
            back=false;
            fraction=0;
            if(time>=length*2+2)return false;
            back=time>=length+2;
            Moving=time<length || back;
            float f=back ? (float)(length*2+2-time) : Mathf.Min(length,(float)time);
            Edge=Math.Min((int)f,length-1);
            fraction=f-Edge;
            return true;
        }

        internal void Place(WorldTile[] path,float fraction,bool back,float lateral)
        {
            var a=path[Edge];
            var b=path[Edge+1];
            Tile=fraction<.5f ? a : b;
            float dx=b.pos.x-a.pos.x,dy=b.pos.y-a.pos.y;
            Position.x=a.pos.x+dx*fraction+lateral;
            Position.y=a.pos.y+dy*fraction+lateral*.4f;
            if(dx!=0)Facing=back ? -dx : dx;
        }
    }
}
