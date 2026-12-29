using System;

namespace CK3TabletopMod
{
    // Flat values only. The game thread owns capacity, source coordinates
    // and completion. A worker owns exactly one output stripe.
    internal sealed class ResidentCandidates
    {
        internal const int Stripe=96;
        internal int[] X=Array.Empty<int>(),Y=Array.Empty<int>(),D2=Array.Empty<int>(),Best=Array.Empty<int>();
        internal int Size;
        internal int Blocks {get{return (Size+Stripe-1)/Stripe;}}
        int u,v;
        float sx,sy,dx,dy,length;

        void Reserve(int count)
        {
            Size=count;
            if(count<=X.Length)return;
            int cap=Math.Max(Stripe*Blocks,X.Length*2);
            X=new int[cap];Y=new int[cap];
            D2=new int[cap];Best=new int[cap/Stripe];
        }

        internal void Sight(int x,int y,int count)
        {
            Reserve(count);
            u=x; v=y;
        }
        internal void Distances(int stripe)
        {
            int low=int.MaxValue,begin=stripe*Stripe,end=Math.Min(Size,begin+Stripe);
            for(int i=begin;i<end;i++)
            {
                int a=u-X[i],b=v-Y[i];
                int d=unchecked(a*a+b*b);
                D2[i]=d;
                if(d<low)low=d;
            }
            Best[stripe]=low;
        }
        internal void Line(float x,float y,float tx,float ty,float distance)
        {
            Reserve((int)distance+1);
            sx=x;sy=y;dx=tx-x;dy=ty-y;length=distance;
        }
        internal void Project(int stripe)
        {
            int begin=stripe*Stripe,end=Math.Min(Size,begin+Stripe);
            for(int i=begin;i<end;i++)
            {
                float t=i/length;
                X[i]=(int)(float)(sx+dx*t);
                Y[i]=(int)(float)(sy+dy*t);
            }
        }
    }
}
