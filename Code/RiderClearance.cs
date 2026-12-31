using System;
namespace CK3TabletopMod
{
    // A paused world cannot advance the climb animation. Commit the
    // displayed seat once so unpausing cannot move the rider backwards.
    // Combat cooldowns and the saved world clock remain independent.
    internal struct SaddleView
    {
        private bool settled;
        internal float Fraction(float progress, bool paused)
        {
            if (paused || progress >= 1f) settled = true;
            return settled ? 1f : Math.Max(0f, progress);
        }
    }

    // Visibility of a prop along the short ray from a selected mounted
    // soldier towards the camera. The box is the submitted mesh's world
    // bounds. Tests include both handednesses and rotated camera bearings.
    internal struct SaddleSight
    {
        internal bool Active;
        internal float X,Y,Z;
        float u,v,w,au,av,aw,ix,iy,iz;
        static float Inverse(float span) { return span>1e-5f ? 1f/span : 0; }
        internal static SaddleSight Start(float x,float y,float z,float dx,float dy,float dz)
        {
            float n=dx*dx+dy*dy+dz*dz;
            if(!(n>.001f) || float.IsInfinity(n))return default(SaddleSight);
            float k=1f/(float)Math.Sqrt(n);
            float a=Math.Abs(dx)*k, b=Math.Abs(dy)*k, c=Math.Abs(dz)*k;
            return new SaddleSight {Active=true,X=x,Y=y,Z=z,u=dx*k,v=dy*k,w=dz*k,
                au=a,av=b,aw=c,ix=Inverse(b+c),iy=Inverse(a+c),iz=Inverse(a+b)};
        }
        // Test the three separating axes perpendicular to the view ray.
        // Fade gently along the outer edge to limit flicker on passing trees.
        internal float Opacity(float x,float y,float z,float rx,float ry,float rz)
        {
            if(!Active)return 1;
            x-=X; y-=Y; z-=Z;
            float depth=x*u+y*v+z*w;
            float reach=au*rx+av*ry+aw*rz;
            if(depth+reach<=.03f || depth-reach>12)return 1;
            float edge=ix>0 ? (Math.Abs(y*w-z*v)-ry*aw-rz*av)*ix : -1;
            if(iy>0)edge=Math.Max(edge,(Math.Abs(x*w-z*u)-rx*aw-rz*au)*iy);
            if(iz>0)edge=Math.Max(edge,(Math.Abs(x*v-y*u)-rx*av-ry*au)*iz);
            if(edge>=.46f)return 1;
            float t=Math.Min(1,Math.Min((.46f-edge)*3.3f,(depth+reach-.03f)*3.5f));
            return 1f-.82f*t*t*(3-2*t);
        }
        // Refine the broad, world-aligned box only when it was hit. Transform
        // the short sight line to the part's own axes in world-size units.
        // A rotated roof or empty corner of a tree crown may miss entirely.
        internal float Oriented(float x,float y,float z,float rx,float ry,float rz,
            SightAxis a,SightAxis b,SightAxis c,bool foliage)
        {
            if(!Active)return 1;
            if(!a.Valid || !b.Valid || !c.Valid || !a.Normal(b) || !a.Normal(c) || !b.Normal(c))
                return 0; // Caller retains the broad result for sheared meshes.
            x-=X; y-=Y; z-=Z;
            float cx=a.Dot(x,y,z),cy=b.Dot(x,y,z),cz=c.Dot(x,y,z);
            float dx=a.Dot(u,v,w),dy=b.Dot(u,v,w),dz=c.Dot(u,v,w);
            rx*=a.Size; ry*=b.Size; rz*=c.Size;
            float lo=.03f,hi=12;
            if(!Interval(cx,dx,rx+.46f,ref lo,ref hi) ||
               !Interval(cy,dy,ry+.46f,ref lo,ref hi) ||
               !Interval(cz,dz,rz+.46f,ref lo,ref hi))return 1;
            var frame=Start(0,0,0,dx,dy,dz);
            float opacity=frame.Opacity(cx,cy,cz,rx,ry,rz);
            if(!foliage || opacity>=1)return opacity;

            // Use a rounded crown. The tolerance tapers near the canopy edge
            // to avoid a visible pop while the camera rotates or follows.
            rx=1f/(rx+.32f); ry=1f/(ry+.32f); rz=1f/(rz+.32f);
            dx*=rx;dy*=ry;dz*=rz;
            cx*=rx;cy*=ry;cz*=rz;
            float den=dx*dx+dy*dy+dz*dz;
            if(!(den>0))return opacity;
            float nearest=Math.Max(lo,Math.Min(hi,(cx*dx+cy*dy+cz*dz)/den));
            cx-=nearest*dx;cy-=nearest*dy;cz-=nearest*dz;
            float range=cx*cx+cy*cy+cz*cz;
            if(range>=1)return 1;
            float t=Math.Min(1f,(1-range)*3f);
            return 1f-(1f-opacity)*t*t*(3-2*t);
        }

        static bool Interval(float centre,float direction,float radius,ref float lo,ref float hi)
        {
            if(Math.Abs(direction)<1e-6f)return Math.Abs(centre)<=radius;
            float middle=centre/direction,half=radius/Math.Abs(direction);
            lo=Math.Max(lo,middle-half);hi=Math.Min(hi,middle+half);
            return hi>=lo;
        }
    }

    internal struct SightAxis
    {
        internal readonly float Size;
        readonly float x,y,z;
        internal bool Valid { get { return Size>1e-5f && !float.IsInfinity(Size); } }

        internal SightAxis(float a,float b,float c)
        {
            Size=(float)Math.Sqrt(a*a+b*b+c*c);
            float inv=Size>1e-5f?1f/Size:0f;
            x=a*inv;y=b*inv;z=c*inv;
        }
        internal float Dot(float a,float b,float c){return x*a+y*b+z*c;}
        internal bool Normal(SightAxis axis){return Math.Abs(Dot(axis.x,axis.y,axis.z))<.001f;}

    }

    // Project the occupied part of a mounted captain once per visible mark.
    // Coordinates here use the same downward Y axis as the IMGUI buttons.
    internal struct RiderClearance
    {
        internal float Left, Right, Top, Bottom, Sign, Shift, Detail;
        internal bool Active { get { return Detail > 0; } }

        internal static RiderClearance Project(float x, float y, float pixels, float width)
        {
            if (!(pixels > 5f) || !(width > 0) || x < 0 || x > width) return default(RiderClearance);
            float t = Math.Min(1f, (pixels - 5f) / 13f);
            float smooth = t * t * (3f - 2f * t);
            float side = width - x >= Math.Min(width * .5f, pixels * 1.85f + 4f) ? 1f : -1f;
            float half = .91f * pixels + 3f;
            return new RiderClearance {
                Left=x-half, Right=x+half, Top=y-pixels*1.86f-4f, Bottom=y+pixels*.38f+3f,
                Detail=smooth, Sign=side, Shift=side * 1.32f * smooth
            };
        }

        internal float NativeOffset(float x, float cell, float width)
        {
            if (!Active) return 0;
            float spare = Sign > 0 ? x : width - x;
            float offset = spare >= 1.82f * cell ? -1.26f : 2.51f;
            return Sign * offset * Detail;
        }

        internal bool Overlaps(float x,float y,float w,float h)
        {
            return Active && x < Right && x+w > Left && y < Bottom && y+h > Top;
        }

        internal void Adjust(ref float x, ref float y, float size, float floor, float width)
        {
            if (!Active) return;
            if (Top - 17f >= 55f) { y = Math.Min(y, Top - 17f); return; }
            // The top bar is fixed. If the rider pans under it, keep the
            // button at either shoulder, then try below the entire horse.
            float side = Sign > 0 ? Right + size*.5f + 6 : Left - size*.5f - 6;
            if (side - size*.5f <= 2 || side + size*.5f >= width - 2)
                side = Sign > 0 ? Left - size*.5f - 6 : Right + size*.5f + 6;
            if (side - size*.5f > 2 && side + size*.5f < width - 2)
            {
                x = side;
                y = Math.Min(floor-13f, Math.Max(56f,y));
            }
            else { y = Math.Min(floor-13f, Math.Max(56f,Bottom+17f)); }
        }
    }
}
