using System;
using UnityEngine;

namespace CK3TabletopMod
{
    internal enum OccupationPhase { Assault, Held, Relief, Challenge }

    // One local image for each contested city. The lines are anchored to the
    // ground. A single brass edge moves through them as control changes hands.
    // After a shape change, bucket the land samples along the attack axis.
    // Only repaint the strip between the old and new positions of the edge.
    internal sealed class ResidentOccupationInk
    {
        const int Bins=512;
        const int Shades=32;
        struct Sample
        {
            // A projected texture has at most 254 by 254 pixels. Its
            // transparent border excludes pixel zero, the end of each chain.
            internal ushort Next;
            internal byte Stripe, Alpha;
        }

        readonly int[] first=new int[Bins];
        readonly int[] area=new int[Bins];
        readonly Color32[] past=new Color32[Shades];
        readonly Color32[] ahead=new Color32[Shades];
        Sample[] samples;
        int previous, halfWidth;
        float binScale;
        bool ready;
        Color32 holder, challenger;
        OccupationPhase lastPhase;

        internal Color32[] Pixels { get; private set; }
        internal int Count { get; private set; }

        // The visual edge is eased between actual ticks. It must also track
        // receding progress and settle completely when a siege is stationary.
        internal static float Approach(float shown,float target,float seconds)
        {
            if (seconds<=0 || shown==target) return shown;
            float delta=target-shown;
            if (Math.Abs(delta)<0.0007f) return target;
            return shown+delta*Math.Min(1f,seconds*18f);
        }

        // Both maps use the original tile dimensions. Look only inside the
        // projected town, with extra neighbours for bilinear terrain samples.
        internal static bool ChangedIn(byte[] oldMap,byte[] newMap,int stride,
            int x0,int y0,int x1,int y1,int pad)
        {
            if (oldMap==null || newMap==null || oldMap.Length!=newMap.Length || stride<=0) return true;
            int left=Math.Max(0,x0-pad),right=Math.Min(stride,x1+pad);
            int bottom=Math.Max(0,y0-pad),top=Math.Min(oldMap.Length/stride,y1+pad);
            for (int y=bottom;y<top;y++)
            {
                int end=y*stride+right;
                for (int p=y*stride+left;p<end;p++)
                    if (oldMap[p]!=newMap[p]) return true;
            }
            return false;
        }

        static float Wave(float x)
        {
            float t=2f*Math.Abs((x-(float)Math.Floor(x))-.5f);
            return t*t*(3f-2f*t)-.5f;
        }

        // x,y are the world coordinates of the lower left of the city bounds.
        // Keep one transparent texel on all edges. The mesh can extend as far
        // as one extra terrain cell, in order to match the original triangles.
        internal void Project(ResidentSiegeMask mask,int w,int h,float x,float y,
            float sx,float sy,float dx,float dy,Func<float,float,bool> water,
            byte[] sea=null,int mapWidth=0,int mapHeight=0)
        {
            int size=checked(w*h);
            if (size>65536) throw new ArgumentOutOfRangeException(nameof(w));
            bool direct=sea!=null && mapWidth>0 && mapHeight>0 &&
                (long)mapWidth*mapHeight<=sea.Length;
            if (Pixels==null || Pixels.Length!=size)
            {
                Pixels=new Color32[size];
                if (samples==null || samples.Length<size) samples=new Sample[size];
            }
            else Array.Clear(Pixels,0,size);
            ready=false;
            Count=0;
            Array.Clear(area,0,Bins);
            Array.Clear(first,0,Bins);

            float cx=x+sx*(w-2)*.5f, cy=y+sy*(h-2)*.5f;
            float length=Math.Abs(dx)*sx*(w-2)+Math.Abs(dy)*sy*(h-2)+2;
            binScale=Bins/length;
            for (int v=1;v<h-1;v++)
            {
                float wy=y+(v-.5f)*sy;
                int row=direct?Math.Max(0,Math.Min(mapHeight-1,(int)wy))*mapWidth:0;
                for (int u=1;u<w-1;u++)
                {
                    int p=v*w+u;
                    if (!mask.Owns(p)) continue;
                    float wx=x+(u-.5f)*sx;
                    // Flooring and truncation agree after clamping to zero.
                    // Borrow the uploaded paper map only for this invocation.
                    if (direct ? sea[row+Math.Max(0,Math.Min(mapWidth-1,(int)wx))]!=0 : water(wx,wy)) continue;
                    int alpha=mask.Coverage(p);
                    if (alpha==0) continue;
                    float along=(wx-cx)*dx+(wy-cy)*dy;
                    float across=wy*dx-wx*dy;
                    along+=Wave(across*.069f)*1.25f+Wave(across*.177f)*.44f;
                    int rank=Math.Max(0,Math.Min(Bins-1,(int)(Bins*.5f+binScale*along)));
                    int stripe=(int)Math.Floor((wx+wy)*(Shades/6.5f))&(Shades-1);
                    samples[p]=new Sample { Next=(ushort)first[rank], Stripe=(byte)stripe,
                        Alpha=(byte)Math.Min(255,alpha*255/180) };
                    first[rank]=p;
                    area[rank]++;
                    Count++;
                }
            }
            for (int i=1;i<Bins;i++) area[i]+=area[i-1];
        }

        // Use the enclosed area rather than bounding box width. Islands,
        // rivers and missing zones cannot consume occupation progress.
        int Cursor(float control,int width)
        {
            if (control<=0 || Count==0) return -width-1;
            if (control>=1) return Bins+width;
            int target=Math.Max(1,(int)(Count*control+.5f));
            int lo=0,hi=Bins-1;
            while (lo<hi)
            {
                int mid=(lo+hi)/2;
                if (area[mid]<target) lo=mid+1;
                else hi=mid;
            }
            return lo;
        }

        static Color32 Ink(int r,int g,int b,int a)
        {
            return new Color32 { r=(byte)r, g=(byte)g, b=(byte)b, a=(byte)a };
        }

        static Color32 Blend(Color32 a, Color32 b,int t)
        {
            return Ink((a.r*(255-t)+b.r*t)/255,(a.g*(255-t)+b.g*t)/255,
                (a.b*(255-t)+b.b*t)/255,(a.a*(255-t)+b.a*t)/255);
        }

        static bool Same(Color32 a,Color32 b)
        {
            return a.r==b.r && a.g==b.g && a.b==b.b;
        }

        // Small heraldic print with a dark keyline and a narrow gold stitch.
        // No scrolling UVs: zooming, pausing or changing map modes cannot
        // send the occupied area marching independently of its moving front.
        static void Tint(Color32[] palette,Color32 color,bool empty)
        {
            if (empty) { Array.Clear(palette,0,Shades); return; }
            color.a=125;
            Color32 wash=Blend(color,Ink(53,32,24,24),130);
            wash.a=25;
            int light=(color.r*3+color.g*6+color.b)/10;
            // Keep a dark keyline on pale heraldry and lift near-black ink.
            Color32 band=light>198 ? Blend(color,Ink(141,113,82,125),43)
                : Blend(color,Ink(248,225,175,125),light<55 ? 65 : 28);
            Color32 edge=Ink(40,27,21,light>198 ? 157 : 117);
            for (int i=0;i<Shades;i++)
            {
                if (i<2) palette[i]=edge;
                else if (i<6) palette[i]=band;
                else if (i<7) palette[i]=Ink(247,203,120,128);
                else palette[i]=wash;
            }
        }

        internal bool Paint(OccupationPhase phase,Color32 from,Color32 to,float control,float scale)
        {
            int width=Math.Max(3,Math.Min(60,(int)(binScale*.77f*scale+.5f)));
            // A held city has no moving edge, so zoom cannot change its ink.
            if (phase==OccupationPhase.Held) { control=1; width=3; }
            int cursor=Cursor(control,width);
            bool reset=!ready || phase!=lastPhase || !Same(holder,from) ||
                !Same(challenger,to) || width!=halfWidth;
            if (!reset && previous==cursor) return false;
            if (reset)
            {
                holder=from;
                challenger=to;
                lastPhase=phase;
                halfWidth=width;
                Tint(past,phase==OccupationPhase.Held ? from : to,phase==OccupationPhase.Relief);
                Tint(ahead,from,phase==OccupationPhase.Assault);
            }
            int start=reset ? 0 : Math.Max(0,Math.Min(previous,cursor)-width);
            int end=reset ? Bins : Math.Min(Bins,Math.Max(previous,cursor)+width+1);
            var light=phase==OccupationPhase.Relief ? Ink(187,252,219,238) : Ink(255,224,143,241);
            var shadow=Ink(52,31,19,198);
            for (int k=start;k<end;k++)
            {
                int d=k-cursor;
                int a=Math.Abs(d)*255/width;
                var paper=d<=0 ? past : ahead;
                for (int p=first[k];p!=0;p=samples[p].Next)
                {
                    int stripe=samples[p].Stripe;
                    Color32 color=paper[stripe];
                    if (a<255)
                    {
                        if (a<82) color=light;
                        else if (a<127) color=Blend(light,shadow,(a-82)*255/45);
                        else if (a<165) color=shadow;
                        else color=Blend(shadow,color,(a-165)*255/90);
                    }
                    color.a=(byte)(color.a*samples[p].Alpha/255);
                    Pixels[p]=color;
                }
            }
            previous=cursor;
            ready=true;
            return true;
        }
    }
}
