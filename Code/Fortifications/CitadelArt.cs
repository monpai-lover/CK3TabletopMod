using System;
using System.Collections.Generic;
namespace CK3TabletopMod.Fortifications
{
    // All dimensions in WorldBox tiles. This model feeds both Unity and
    // the standalone inspector. Only rebuild one side as work advances.
    internal sealed class CitadelArt
    {
        internal struct V
        {
            internal float X,Y,H;
            internal V(float x,float y,float h){X=x;Y=y;H=h;}
        }
        internal struct Face
        {
            internal V A,B,C,D;
            internal int Tint;
            internal int Part;
        }
        internal readonly List<Face> Faces=new List<Face>(2400);
        int part,side;
        float x,y;
        const int Granite=0x868583, Cap=0xc2bbab, Slate=0x414550, Gold=0xd69c53, Timber=0x633d30;
        const int Shade=0x403a37, Roof=0x465c69, Red=0x99503a, Lit=0xffcd65, Dark=0x29272a;
        V P(float u,float v,float h)
        {
            return (side&1)==0?new V(x+u,y+v*CitadelPlan.DY[side],h):new V(x+v*CitadelPlan.DX[side],y+u,h);
        }
        static int Tone(int rgb,int percent)
        {
            int r=((rgb>>16)&255)*percent/100;
            int g=((rgb>>8)&255)*percent/100;
            int b=(rgb&255)*percent/100;
            return (Math.Min(255,r)<<16)|(Math.Min(255,g)<<8)|Math.Min(255,b);
        }
        void Quad(V a,V b,V c,V d,int tint)
        {
            Faces.Add(new Face{A=a,B=b,C=c,D=d,Tint=tint,Part=part});
        }
        // Tapered stonework and roof slopes use the same primitive.
        void Box(float u,float v,float z,float w,float depth,float h,int col,
            float topW=-1,float topDepth=-1,bool baseFace=false)
        {
            float l=u-w*.5f,r=u+w*.5f,b=v-depth*.5f,f=v+depth*.5f;
            float wl=(topW<0?w:topW)*.5f,dl=(topDepth<0?depth:topDepth)*.5f;
            var a=P(l,b,z);var c=P(r,b,z);var d=P(r,f,z);var e=P(l,f,z);
            var aa=P(u-wl,v-dl,z+h);var cc=P(u+wl,v-dl,z+h);
            var dd=P(u+wl,v+dl,z+h);var ee=P(u-wl,v+dl,z+h);
            int left=(side&1)==0?92:75,right=(side&1)==0?68:96;
            int front=side==0?75:side==1?68:side==2?96:92;
            Quad(a,c,cc,aa,Tone(col,side<2?94:71));
            Quad(c,d,dd,cc,Tone(col,right));Quad(d,e,ee,dd,Tone(col,front));Quad(e,a,aa,ee,Tone(col,left));
            Quad(aa,cc,dd,ee,Tone(col,108));if(baseFace)Quad(a,c,d,e,Tone(col,53));
        }
        void Flag(float offset,float z,int country)
        {
            Box(offset,0,z,.065f,.065f,1.39f,Timber);
            Box(offset,0,z+1.37f,.12f,.12f,.15f,Gold,.025f,.025f);
            Quad(P(offset,0,z+1.27f),P(offset+.43f,.06f,z+1.26f),P(offset+.43f,.06f,z+.64f),P(offset,0,z+.66f),country);
            Quad(P(offset+.43f,.06f,z+1.26f),P(offset+.85f,-.06f,z+1.19f),P(offset+.69f,-.04f,z+.91f),P(offset+.85f,-.06f,z+.56f),Tone(country,79));
            Box(offset+.23f,.047f,z+.85f,.145f,.036f,.21f,Gold);
        }
        void RoofTier(float z,float width,float depth,bool east)
        {
            float bottom=width+.55f,deep=depth+.55f;
            Box(0,0,z,bottom,deep,.11f,east?Gold:Timber);
            Box(0,0,z+.1f,bottom+.06f,deep+.06f,east?.68f:1.10f,east?Roof:Slate,width*.72f,.29f);
            Box(0,0,z+(east?.74f:1.16f),width*.84f,.22f,.15f,east?Gold:Red);
            if(east)
            {
                for(int u=-1;u<=1;u+=2)
                for(int v=-1;v<=1;v+=2)
                    Box(u*(bottom*.5f-.12f),v*(deep*.5f-.12f),z+.1f,.32f,.32f,.26f,Roof,.12f,.09f);
            }
        }
        void Pavilion(float z,float width,float depth,bool east,bool gate,int country)
        {
            if(east)
            {
                Box(0,0,z,width,depth,.62f,Timber);
                Box(0,0,z+.13f,width+.07f,depth+.06f,.34f,Dark);
                int n=gate?6:3;
                for(int i=0;i<=n;i++)
                    Box(width*(i/(float)n-.5f),0,z,.103f,depth+.16f,.68f,Red);
                for(int v=-1;v<=1;v+=2)
                {
                    Box(0,v*(depth*.5f+.066f),z+.105f,width+.17f,.08f,.074f,0xb87e41);
                    for(int u=-1;u<=1;u+=2)
                        Box(u*width*.38f,v*(depth*.5f+.083f),z+.19f,.12f,.106f,.18f,Lit);
                }
                RoofTier(z+.63f,width,depth,true);
                Box(0,0,z+1.44f,width*.65f,.12f,.08f,Slate);
                Flag(0,z+1.48f,country);
            }
            else
            {
                // Open watch platform with corner merlons. Continue the
                // same coping, stone colour and shooting slits as the walls.
                float top=z+(gate?.48f:.63f);
                Box(0,0,z,width,depth,top-z,Granite);
                for(int s=-1;s<=1;s+=2)
                {
                    for(int j=-1;j<=1;j++)
                        Box(j*width*.31f,s*(depth*.5f+.012f),z+.075f,.118f,.048f,(top-z)*.60f,Dark);
                    Box(s*(width*.5f+.018f),0,z+.1f,.046f,.12f,(top-z)*.58f,Dark);
                }
                Box(0,0,top,width+.22f,depth+.19f,.12f,Cap);
                Box(0,0,top+.121f,width-.18f,depth-.18f,.045f,0x796b5d);
                for(int s=-1;s<=1;s+=2)
                {
                    int n=gate?5:3;
                    for(int j=0;j<n;j++)Box((width-.21f)*(j/(float)(n-1)-.5f),s*(depth*.5f-.04f),top+.11f,.35f,.31f,.38f,Cap);
                    Box(s*(width*.5f-.025f),0,top+.11f,.315f,.36f,.38f,Cap);
                }
                Flag(0,top+.166f,country);
            }
        }
        void Gate(bool shut,bool east,int country,CitadelPlan plan,int anchor)
        {
            for(int i=-1;i<=1;i+=2)
            {
                Box(i*1.69f,.04f,-.14f,1.05f,1.82f,2.25f,Granite,.88f,1.6f);
                Box(i*1.6f,0,1.38f,1.13f,1.65f,.25f,Cap);
                Box(i*1.28f,0,1.52f,.42f,1.56f,.3f,Granite);
                Box(i*1.51f,.93f,1.1f,.24f,.15f,.27f,Lit);
                Box(i*1.51f,.93f,1.37f,.32f,.21f,.085f,Timber);
            }
            Box(0,0,1.76f,4.36f,1.68f,.39f,Granite,-1,-1,true);
            Box(0,0,2.11f,4.6f,1.82f,.18f,Cap);
            for(int s=-1;s<=1;s+=2)
            {
                for(int i=0;i<12;i++)
                {
                    double a=i*Math.PI/12,b=(i+1)*Math.PI/12;
                    V Bend(double theta,float radius)
                    {
                        return P((float)Math.Cos(theta)*radius,.888f*s,1.07f+.65f*radius*(float)Math.Sin(theta));
                    }
                    Quad(Bend(a,1.05f),Bend(b,1.05f),Bend(b,1.28f),Bend(a,1.28f),i%3==0?0xa69a83:Cap);
                }
                for(int j=-1;j<=1;j+=2)
                {
                    Box(1.18f*j,s*.884f,.02f,.19f,.105f,1.12f,Cap);
                    Box(1.77f*j,s*.925f,.035f,.72f,.21f,.24f,Shade);
                }
                Box(0,.888f*s,1.76f,.31f,.12f,.28f,0xe1d0ac);
            }
            if(shut)
            {
                Box(0,0,.01f,2.56f,.33f,1.78f,Timber);
                for(int i=-4;i<=4;i++)Box(i*.27f,0,.02f,.22f,.36f,1.74f,0x97603a);
                for(int i=0;i<3;i++)Box(0,0,.24f+i*.54f,2.54f,.42f,.095f,Slate);
                for(int i=-1;i<=1;i+=2)Box(i*.22f,0,.88f,.13f,.47f,.17f,Gold);
            }
            else for(int i=-1;i<=1;i+=2)Box(1.16f*i,0,.04f,.14f,1.6f,1.52f,Timber);
            Pavilion(2.29f,3.73f,1.62f,east,true,country);
            // Two inward stair runs, with flat landings for the guards.
            for(int i=-1;i<=1;i+=2)
            {
                int offset=plan.StairOffset(side,i);
                int at=anchor+offset*i*((side&1)==0?1:CitadelPlan.W);
                int stride=CitadelPlan.Steps[side];
                if(!plan.StairClear(at,side) || !plan.Pass(at-stride) ||
                    !plan.Pass(at-stride*2) || !plan.Pass(at-stride*3))continue;
                for(int j=0;j<6;j++)Box(i*offset,-(1.05f+.38f*j),.01f,.84f,.39f,1.65f-j*.268f,Cap);
            }
        }
        void Wall(int i,bool far)
        {
            Box(0,-.16f,-.13f,1.009f,1.42f,1.81f,Granite,1.009f,1.13f);
            Box(0,-.16f,1.65f,1.02f,1.33f,.14f,Cap);
            Box(0,-.63f,1.79f,1.01f,.15f,.13f,Granite);
            Box(0,.345f,1.79f,1.01f,.26f,.23f,Granite);
            Box(0,.345f,2.02f,.58f,.26f,.29f,Cap);
            if(far)return;
            Box(0,.499f,.06f,1.01f,.17f,.27f,Shade);
            Box(0,.425f,1.39f,1.01f,.065f,.084f,Slate);
            if(i%3!=0)Box((i%5-2)*.104f,.465f,.76f,.4f,.057f,.21f,(i&1)==1?0x716e69:0xa99e8b);
            if(i%4==0)Box(0,.49f,.07f,.24f,.51f,1.48f,0x777573,.19f,.28f);
        }
        // A low strip over each built road tile. The terrain samples are
        // applied by the same mesh uploader as the wall. No extra draw call.
        internal void Streets(CitadelPlan plan,int channel)
        {
            part=0;side=0;
            int w=CitadelPlan.W;
            bool Road(int k){return plan.OnStreet(k) && (plan.Land[k]&CitadelPlan.Road)!=0;}
            foreach(int k in plan.Streets)
            {
                if((k&3)!=channel || !Road(k))continue;
                x=plan.MapX(k)+.5f;y=plan.MapY(k)+.5f;
                bool left=Road(k-1),right=Road(k+1),top=Road(k+w),bottom=Road(k-w);
                bool horizontal=left && right || !(top && bottom) && (left || right);
                if((plan.Land[k]&CitadelPlan.Bridge)!=0)
                {
                    side=horizontal?0:1;
                    Box(0,0,.065f,1.04f,1.54f,.16f,Timber);
                    // A covered walkway over the river uses the same roof
                    // palette as the two timber gate towers.
                    Box(0,0,1.39f,1.012f,1.68f,.115f,Timber,-1,-1,true);
                    Box(0,0,1.50f,1.016f,1.94f,.57f,Roof,1.016f,.20f,true);
                    Box(0,0,2.045f,1.018f,.145f,.09f,Slate);
                    for(int plank=-2;plank<=2;plank++)
                        Box(.2f*plank,0,.225f,.185f,1.44f,.062f,plank%2==0?0xba884d:0x996f43);
                    for(int bank=-1;bank<=1;bank+=2)
                    {
                        Box(0,.70f*bank,.5f,1.02f,.067f,.067f,Timber);
                        Box(-.45f,.70f*bank,0,.11f,.11f,1.45f,Timber);
                        int next=k+(horizontal?1:w);
                        if(!Road(next) || (plan.Land[next]&CitadelPlan.Bridge)==0)
                            Box(.45f,.70f*bank,0,.11f,.11f,1.45f,Timber);
                        Box(-.45f,.70f*bank,.62f,.125f,.125f,.075f,Gold);
                    }
                    side=0;continue;
                }
                bool square=Math.Abs(k%w-plan.Square%w)<2 && Math.Abs(k/w-plan.Square/w)<2;
                float a=left||square?-.503f:-.373f,b=right||square?.503f:.373f;
                float c=bottom||square?-.503f:-.373f,d=top||square?.503f:.373f;
                int tint=square?((k&1)==0?0xc3ad8d:0xcfb991):((k%3)==0?0xb69e74:0xbba47e);
                float midX=(a+b)*.5f,midY=(c+d)*.5f;
                for(int col=0;col<2;col++)for(int row=0;row<2;row++)
                {
                    float x0=col==0?a:midX,x1=col==0?midX:b;
                    float y0=row==0?c:midY,y1=row==0?midY:d;
                    Quad(P(x0,y0,.048f),P(x1,y0,.048f),P(x1,y1,.048f),P(x0,y1,.048f),tint);
                }
                if(square)
                {
                    Quad(P(a,c,.053f),P(b,c,.053f),P(b,c+.04f,.053f),P(a,c+.04f,.053f),0x938267);
                    Quad(P(a,c,.054f),P(a+.04f,c,.054f),P(a+.04f,d,.054f),P(a,d,.054f),0x938267);
                }
            }
        }
        internal void Ram()
        {
            Faces.Clear();x=y=0;part=0;side=0;
            Box(0,0,.65f,.32f,3.2f,.34f,Timber);
            Box(0,-1.62f,.59f,.49f,.52f,.47f,Slate);
            for(int i=-1;i<=1;i+=2)for(int j=-1;j<=1;j+=2)
            {
                Box(i*.61f,j*.66f,.18f,.14f,.15f,1.02f,Timber);
                Box(i*.67f,j*.66f,.02f,.24f,.48f,.46f,Shade);
                Box(i*.67f,j*.66f,.19f,.30f,.14f,.14f,Gold);
            }
            Box(0,0,1.12f,1.75f,2.27f,.53f,0x84583e,.44f,2.27f);
            Box(0,0,1.62f,.21f,2.31f,.09f,Slate);
            for(int j=-1;j<=1;j+=2)Box(0,j*.74f,1.11f,1.81f,.105f,.57f,Slate,.46f,.13f);
        }
        internal void Bake(CitadelPlan p,int which,bool east,int country,bool far=false)
        {
            Faces.Clear();
            if(which>=0)Streets(p,which);
            for(part=0;part<p.Parts.Count;part++)
            {
                var seg=p.Parts[part];side=seg.Side;
                if(!p.Visible(seg) || which>=0 && which!=side)continue;
                for(int i=0;i<seg.Length;i++)
                {
                    int k=seg.At(i);
                    if(p.Retained(k))continue;
                    x=p.MapX(k)+.5f;y=p.MapY(k)+.5f;
                    if(seg.Broken)
                    {
                        for(int j=-1;j<2;j++)Box(j*.29f,(j+i%3-1)*.33f,0,.33f,.49f,.12f+((j+i+3)%3)*.085f,Granite,.23f,.29f);
                        continue;
                    }
                    if(!seg.Done)
                    {
                        if(seg.Work==0)
                        {
                            if(!far)Box(0,0,.027f,.71f,.13f,.042f,Gold);
                            continue;
                        }
                        float h=.13f+seg.Work*1.4f/seg.Cost;
                        Box(0,0,0,1.01f,.99f,h,Granite);
                        Box(-.32f,-.57f,0,.1f,.1f,h+.8f,Timber);
                        Box(0,-.66f,h+.23f,1.02f,.33f,.08f,0xbb8753);
                        continue;
                    }
                    if(p.WaterGate(k))
                    {
                        // Raised masonry over flowing water. No foundation
                        // through the channel, only the grate and the walk.
                        Box(0,0,1.29f,1.01f,1.23f,.4f,Granite,-1,-1,true);
                        Box(0,0,1.65f,1.02f,1.34f,.15f,Cap);
                        Box(0,.42f,1.8f,.56f,.32f,.5f,Cap);
                        int stage=p.Opening(k);float up=stage*.375f;
                        Box(0,.47f,.35f+up,1.02f,.095f,.105f,Slate);
                        if(stage<3)for(int g=-1;g<=1;g++)Box(.345f*g,.47f,.16f+up,.066f,.084f,1.14f-up,Slate);
                        if(stage>0)Box(0,.64f,1.54f,.47f,.09f,.11f,0x77d8b5);
                        continue;
                    }
                    if(seg.Gate)
                    {
                        if(i==1)Gate(p.Closed[side],east,country,p,k);
                        continue;
                    }
                    if(p.Tower(k))
                    {
                        Box(0,0,-.16f,2.35f,2.35f,2.4f,Granite,1.99f,1.99f);
                        Box(0,0,2.13f,2.31f,2.31f,.18f,Cap);
                        for(int v=-1;v<=1;v+=2)
                        {
                            Box(0,v*1.072f,.9f,.144f,.14f,.61f,Dark);
                            Box(v*1.072f,0,.9f,.14f,.144f,.61f,Dark);
                        }
                        Box(0,0,.07f,2.43f,2.43f,.23f,0x686263);
                        Box(0,0,1.87f,2.19f,2.19f,.085f,0x5b5555);
                        Pavilion(2.31f,1.84f,1.84f,east,false,country);
                    }
                    else Wall(k,far);
                }
            }
        }
    }
}
