using System;
using UnityEngine;

namespace CK3TabletopMod
{
    internal sealed class ResidentSiegeMask
    {
        byte[] raw;
        int[] left,right;
        int width,height;

        internal void Clear() { raw=null; left=right=null; width=height=0; }

        internal void Begin(int w,int h)
        {
            width=w; height=h;
            int size=checked(w*h);
            if (raw==null || size>raw.Length) raw=new byte[size];
            else Array.Clear(raw,0,size);
            if (left==null || left.Length<h) { left=new int[h];right=new int[h]; }
            for(int y=0;y<h;y++) { left[y]=w; right[y]=0; }
        }

        internal bool Owns(int index) { return raw[index]!=0; }

        internal void Add(int x0,int y0,int x1,int y1,byte value)
        {
            for(int y=y0;y<y1;y++)
            {
                if(x0<left[y]) left[y]=x0;
                if(x1>right[y]) right[y]=x1;
                int row=y*width;
                for(int x=x0;x<x1;x++)
                    if(value>raw[row+x]) raw[row+x]=value;
            }
        }

        // Interior samples only. A uniform 3x3 patch keeps its exact
        // opacity, including the integer rounding of the four corners.
        internal int Coverage(int j)
        {
            var v=raw;
            int lo=j-width, hi=j+width;
            int total=4*v[j]+v[j-1]+v[j+1]+v[lo]+v[hi]+
                (v[lo-1]+v[lo+1]+v[hi-1]+v[hi+1])/2;
            return Math.Min(185,total/10);
        }

        internal void Paint(Color32[] canvas)
        {
            for(int y=1;y<height-1;y++)
            {
                // Expand by one pixel in each direction for the exact
                // native 3x3 kernel, including diagonals and border zones.
                int first=Math.Min(left[y],Math.Min(left[y-1],left[y+1]));
                int last=Math.Max(right[y],Math.Max(right[y-1],right[y+1]));
                if(first>=last)continue;
                int end=Math.Min(width-1,last+1);
                for(int x=Math.Max(1,first-1);x<end;x++)
                {
                    int j=y*width+x;
                    int alpha=Coverage(j);
                    if(alpha>0)canvas[j].b=(byte)alpha;
                }
            }
        }
    }
}
