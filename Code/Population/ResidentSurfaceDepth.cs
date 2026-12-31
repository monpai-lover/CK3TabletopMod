using System;
using System.Runtime.CompilerServices;

namespace CK3TabletopMod
{
    // The terrain shader displaces the vertices of a coarse grid, not
    // individual tiles. Query the same facets over a sprite's footprint.
    // Only the render thread fills this cache. Each terrain revision
    // invalidates the vertices without re-sampling the entire world.
    internal sealed class ResidentSurfaceDepth
    {
        internal int Revision { get; private set; }
        int lastX,lastY,stride;
        float wx,wy,gx,gy;
        float[] vertices;
        Func<float,float,float> sample;

        internal void Reset(int width,int height,int cols,int rows,Func<float,float,float> read)
        {
            if(cols<=0 || rows<=0 || width<=0 || height<=0 || read==null)
                throw new ArgumentOutOfRangeException();
            stride=cols+1;
            lastX=cols-1;
            lastY=rows-1;
            wx=(float)width/cols; wy=(float)height/rows;
            gx=(float)cols/width; gy=(float)rows/height;
            int size=checked(stride*(rows+1));
            if(vertices==null || vertices.Length!=size)vertices=new float[size];
            else Array.Clear(vertices,0,size);
            sample=read;
            unchecked { Revision++; }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        float Height(int k,int x,int y)
        {
            float v=vertices[k];
            // Ground displacement is non-negative. Keep every positive
            // float unchanged, reserve -1 for water, and 0 for a cold sample.
            if(v>0)return v;
            if(v<0)return 0;
            float h=sample(x*wx,y*wy);
            vertices[k]=h>0?h:-1f;
            return h;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float Clip(float f,int last)
        {
            return f>last+1?last+1:f<0?0:f;
        }

        internal float Top(float left,float bottom,float right,float top)
        {
            return Query(left,bottom,right,top,false);
        }

        // A miss must not call the terrain sampler or publish a vertex.
        // The owner is waiting at the same projection barrier and repeats
        // only misses, in the original sprite order.
        internal float Cached(float left,float bottom,float right,float top)
        {
            return Query(left,bottom,right,top,true);
        }

        float Query(float left,float bottom,float right,float top,bool cached)
        {
            float x0=Clip(left*gx,lastX),x1=Clip(right*gx,lastX);
            float y0=Clip(bottom*gy,lastY),y1=Clip(top*gy,lastY);
            if(!(x0<=x1 && y0<=y1))return 0;
            int hiX=Math.Min((int)x1,lastX),hiY=Math.Min((int)y1,lastY);
            float result=0;
            for(int j=Math.Min((int)y0,lastY);j<=hiY;j++)
            for(int i=Math.Min((int)x0,lastX);i<=hiX;i++)
            {
                int k=i+j*stride;
                float a,b,c,d;
                if(cached)
                {
                    a=vertices[k]; b=vertices[k+1];
                    c=vertices[k+stride]; d=vertices[k+stride+1];
                    if(a==0 || b==0 || c==0 || d==0)return -1;
                    if(a<0)a=0;
                    if(b<0)b=0;
                    if(c<0)c=0;
                    if(d<0)d=0;
                }
                else
                {
                    a=Height(k,i,j); b=Height(k+1,i+1,j);
                    c=Height(k+stride,i,j+1); d=Height(k+stride+1,i+1,j+1);
                }
                if(a<=result && b<=result && c<=result && d<=result)continue;
                if(a==b && a==c && a==d){result=a; continue;}
                float l=x0>i?x0-i:0,r=x1<i+1?x1-i:1;
                float s=y0>j?y0-j:0,t=y1<j+1?y1-j:1;
                // On either side of the grid diagonal the plane has a
                // constant gradient. Its extreme over a box is a single
                // corner. If that corner lies across the diagonal, the
                // clipped triangle's maximum must be on the diagonal.
                if(r>=s)
                {
                    float u=b>=a?r:l,v=d>=b?t:s;
                    if(u>=v)
                    {
                        float h=a+u*(b-a)+v*(d-b);
                        if(h>result)result=h;
                    }
                }
                if(t>=l)
                {
                    float u=d>=c?r:l,v=c>=a?t:s;
                    if(v>=u)
                    {
                        float h=a+v*(c-a)+u*(d-c);
                        if(h>result)result=h;
                    }
                }
                if(r>=s && t>=l)
                {
                    float z=d>=a?(r<t?r:t):(l>s?l:s);
                    float h=a+z*(d-a);
                    if(h>result)result=h;
                }
            }
            return result;
        }
    }
}
