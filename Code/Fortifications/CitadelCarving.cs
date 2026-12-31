using System;

namespace CK3TabletopMod.Fortifications
{
    // Fixed south-facing WorldBox projection. One cell is 8x8 pixels.
    // An elevated point (x, y, z) lands at (x, y+z) on every orientation.
    // Only the footprint rotates. Roof pitch and verticals never rotate.
    internal sealed class CitadelCarving
    {
        internal const int Rise=8;
        internal readonly int Width,Height,Pivot;
        internal readonly int[] Pixels;
        internal int FlagX,FlagY;
        const int Ink=0x37333b, Deep=0x454048, Joint=0x53515a, Shade=0x66656b,
            Block=0x858487, Face=0x93908c, Light=0xb8b5a9, Coping=0xd8ccb2,
            Walk=0xaaa396, Brick=0x9b958d, Inside=0x726c66,
            Oak=0x955836, Board=0xbc7950, Post=0x653827, Iron=0x41353a,
            Blue=0x405767, Eave=0x2c3849, Ridge=0x8598a1, Slate=0x5e7c89,
            Gold=0xe8ac58, Flame=0xffdc88, Red=0x9a4330;

        CitadelCarving(int w,int h,int pivot)
        {
            Width=w;Height=h;Pivot=pivot;Pixels=new int[w*h];
        }
        // All drawing below uses map-relative integer pixels.
        void R(int x,int y,int w,int h,int c)
        {
            int ox=Width/2+x,oy=Pivot+y;
            int right=Math.Min(Width,ox+w),top=Math.Min(Height,oy+h);
            for(int j=Math.Max(0,oy);j<top;j++)
                for(int i=Math.Max(0,ox);i<right;i++)Pixels[j*Width+i]=c;
        }
        void Dot(int x,int y,int c){R(x,y,1,1,c);}
        void Pole(int x,int y){FlagX=x+4;FlagY=y+Pivot;}
        void FaceWall(int x,int bottom,int w,int rise)
        {
            R(x,bottom,w,rise,Ink);
            for(int j=1;j<rise;j++)
            for(int i=1;i<w-1;i++)
            {
                int k=i+2*((j/2)&1);
                int colour=j<2?Joint:i==1?Light:i>=w-3?Shade:((k>>2)+j/2)%3==0?Face:Block;
                if((j&1)==0 && k%4==0)colour=Shade;
                Dot(x+i,bottom+j,colour);
            }
            R(x,bottom+rise-2,w,1,Joint);
            R(x,bottom+rise-1,w,1,Light);
            R(x+1,bottom+rise-1,w-3,1,Coping);
        }
        void Slit(int x,int y,bool light=false)
        {
            R(x-1,y-1,3,4,Shade);
            R(x,y,1,3,Ink);R(x-1,y-1,2,1,Light);
            if(light){Dot(x,y,Gold);Dot(x,y+1,Flame);}
        }
        void Pavers(int x,int y,int w,int depth)
        {
            R(x,y,w,depth,Inside);
            for(int j=1;j<depth;j++)for(int i=1;i<w;i++)
            {
                int k=i+(j/3%2)*2;
                int c=((k/4+j/3)&1)==0?Walk:Brick;
                if(j<2 || i==w-1)c=Inside;
                if(j%3==0 && k%4==1)c=0x887f78;
                Dot(x+i,y+j,c);
            }
        }
        // A three-pixel-thick coping on a horizontal line. The narrow
        // shadow beneath every tooth makes the edge read as masonry.
        void Battlements(int x,int y,int w,bool back)
        {
            R(x,y,w,1,Joint);R(x,y+1,w,1,back?Light:Face);
            for(int i=x;i<x+w-1;i+=4)
            {
                int len=Math.Min(3,x+w-i);
                R(i,y+1,len,2,Shade);R(i,y+2,len,2,Joint);
                R(i,y+2,len-1,1,Face);R(i,y+3,len-1,1,Coping);
            }
        }
        void Rail(int x,int y,int h,bool lit)
        {
            R(x,y,2,h,Joint);
            R(x+(lit?0:1),y,1,h,lit?Light:Block);
            for(int j=y;j<y+h-1;j+=4)
            {
                R(x-1,j,3,1,Shade);
                R(x-1,j+1,3,1,lit?Coping:Light);
            }
        }
        // The upper terrace is a true footprint, not one narrow stripe.
        void Terrace(int w,int depth,int bottom)
        {
            int x=-w/2;
            R(x-1,bottom,w+2,depth,Ink);
            Pavers(x,bottom+1,w,depth-1);
            Battlements(x,bottom+depth-2,w,true);
            Rail(x+1,bottom+2,depth-3,true);
            Rail(x+w-2,bottom+2,depth-3,false);
            Battlements(x,bottom,w,false);
            R(-2,bottom+depth/2-1,4,2,Shade);
            R(-1,bottom+depth/2,2,1,Light);
            Pole(0,bottom+depth/2+1);
        }
        // Hip roof painted in four planes. The front slope takes up
        // more rows because the ridge is elevated over the footprint.
        void Hip(int w,int depth,int front,bool vertical)
        {
            int x=-w/2;
            R(x-1,front-1,w+2,2,Ink);
            R(x,front,w,1,Post);
            int ridgeY=front+depth*2/3;
            for(int j=0;j<depth;j++)
            {
                int y=front+1+j;
                int inset=(j==0 || j==depth-1)?1:0;
                for(int i=x+inset;i<-x-inset;i++)
                {
                    int side=Math.Min(i-x,-x-1-i);
                    int seam=Math.Min(j*2/3+1,depth-j);
                    if(vertical)seam=Math.Min(w/2-1,Math.Min(j+1,depth-j));
                    int col;
                    if(j==0 || j==depth-1 || side==0)col=Eave;
                    else if(side<seam)col=vertical && j%3==0?(i<0?Ridge:Slate):(i<0?Slate:Blue);
                    else if(side==seam)col=i<0?Ridge:Eave;
                    else if(y>ridgeY)col=0x374958;
                    else col=((i+40)%3==0)?Slate:Blue;
                    if(j==1 && side>1)col=Slate;
                    Dot(i,y,col);
                }
            }
            if(vertical)
            {
                R(-1,front+w/2,2,depth-w+2,Eave);
                R(-1,front+w/2,1,depth-w+2,Ridge);
                Pole(0,front+depth-3);
            }
            else
            {
                int run=Math.Max(4,w-depth+2);
                R(-run/2,ridgeY,run,2,Eave);R(-run/2,ridgeY+1,run,1,Ridge);
                Dot(-run/2,ridgeY+2,Gold);Dot(run/2-1,ridgeY+2,Gold);
                Pole(0,ridgeY+1);
            }
            R(x-1,front+1,3,1,Slate);R(-x-2,front+1,3,1,Slate);
        }
        void Pavilion(int width,int bottom)
        {
            R(-width/2,bottom,width,5,Post);
            R(-width/2+1,bottom+1,width-2,3,Ink);
            for(int i=-width/2+1;i<width/2;i+=4)
            {
                R(i,bottom,1,4,Red);Dot(i,bottom,Board);
            }
            R(-width/2,bottom,width,1,Oak);
            Dot(-width/2+2,bottom+2,Gold);Dot(width/2-2,bottom+2,Gold);
        }
        // The curtain in front hides the bottom of a northern tower.
        void JoinFromSouth(int bottom)
        {
            R(-5,bottom,10,8,Joint);R(-3,bottom,6,8,Walk);
            R(-2,bottom+1,3,1,Brick);R(0,bottom+5,2,1,Brick);
            for(int j=0;j<8;j+=4)
            {
                R(-5,bottom+j+1,2,2,Light);R(3,bottom+j+1,2,2,Shade);
            }
            R(-3,bottom+7,6,1,Inside);
        }
        void Tower(bool east,bool north)
        {
            // 16x16 footprint; the front foot, deck and back edge all
            // share the same projection as the adjoining wall walks.
            FaceWall(-8,-8,16,12);
            Slit(-4,-4);Slit(3,-4);
            R(-9,1,18,1,Joint);R(-9,2,18,1,Face);R(-9,3,18,1,Coping);
            if(east)
            {
                Pavers(-8,4,16,14);
                Pavilion(14,4);Hip(18,15,8,false);
            }
            else Terrace(16,15,4);
            if(north)JoinFromSouth(-8);
        }
        void FaceGate(bool east,bool shut,bool rear)
        {
            FaceWall(-17,-6,34,14);
            // A centred arch and a recessed threshold. Only the lower
            // part of a passage is visible underneath the near edge.
            for(int i=-9;i<9;i++)
            {
                int d=i<0?-i-1:i;
                int top=d<3?5:d<5?4:d<7?3:d==7?2:0;
                R(i,-6,1,top+6,0);
                if(!shut)
                {
                    R(i,-6,1,top+5,0xab8c67);
                    R(i,-6,1,2,0xbea17b);
                    R(i,top-3,1,2,0x756049);
                    if(d>=6)R(i,-6,1,top+5,0x86684c);
                }
                R(i,top-1,1,2,Ink);R(i,top+1,1,2,d%3==1?Face:Light);
                if(shut)
                {
                    R(i,-6,1,top+5,i%3==0?Post:rear?Oak:0xa66941);
                    Dot(i,-6,Ink);Dot(i,-5,Post);
                    if(top>=0)Dot(i,-3,Iron);
                    if(top>2)Dot(i,1,Iron);
                }
            }
            for(int side=-1;side<=1;side+=2)
            {
                int l=side<0?-17:10;
                R(l-1,-6,9,2,Deep);R(l,-4,1,10,Light);
                Slit(l+3,-2,!rear);
                R(side<0?-10:8,-6,2,7,Joint);
                R(side<0?-10:9,-5,1,6,Light);
                if(!shut)R(side<0?-8:7,-5,1,5,Post);
            }
            R(-1,5,2,3,Coping);
            if(!shut)R(-8,-6,16,1,0xc3a57a);
            if(shut)
            {
                R(-1,-5,2,9,Post);
                if(rear){R(-9,-2,18,2,Post);R(-8,-1,16,1,Board);}
                else {Dot(-3,-1,Gold);Dot(2,-1,Gold);}
            }
            R(-18,7,36,1,Joint);R(-17,8,34,1,Coping);
            if(east)
            {
                Pavers(-17,9,34,10);Pavilion(30,9);
                Hip(36,15,13,false);
            }
            else
            {
                Terrace(34,12,9);
                R(-3,6,6,3,Post);R(-2,7,4,1,Gold);
            }
        }
        void SideGate(bool east,bool shut,bool west)
        {
            // N/S abutments connected by a high overpass. The near
            // support is foreshortened. Its parapet hides the threshold,
            // while the road remains visible on the original ground plane.
            FaceWall(-7,-16,14,8);
            R(-7,-8,14,2,Walk);
            R(-7,-6,14,1,Light);
            Slit(-1,-13);
            JoinFromSouth(-16);
            R(-7,-5,14,7,0x9c815c);R(-7,-4,14,4,0xbea073);
            R(-7,0,14,2,0x685946);R(-7,1,14,1,Deep);
            for(int q=-1;q<=1;q+=2)
            {
                int x=q<0?-8:6;
                R(x,-5,2,1,Light);R(x,-4,2,3,0xcaac82);
                R(x,-1,2,2,0x937754);R(x,1,2,2,Joint);
            }
            int outer=west?-7:5;
            if(shut)
            {
                R(outer,-5,3,9,Iron);
                R(outer+1,-4,1,7,Board);
                R(-5,-4,10,4,0x77583c);Dot(outer+1,-1,Gold);
            }
            else
            {
                Dot(outer,-4,Post);Dot(outer+1,0,Post);
            }
            // A continuous raised deck links the two towers. The roof
            // axis follows the wall; only the stair orientation changes.
            R(-8,2,16,2,Joint);R(-7,3,14,1,Coping);
            if(east)
            {
                Pavilion(12,4);
                Hip(16,25,8,true);
            }
            else Terrace(14,26,4);
            R(-6,1,12,1,Deep);
            R(-7,1,2,2,Shade);R(5,1,2,2,Shade);
            if(west)R(-7,1,2,3,Post);else R(5,1,2,3,Post);
            R(outer,2,1,1,Gold);
        }
        internal static CitadelCarving Make(int id,bool reverse=false)
        {
            bool east=id<5;int k=id%5;
            if(k==4)
            {
                var a=new CitadelCarving(20,35,9);
                a.Tower(east,reverse);return a;
            }
            if(k>=2)
            {
                var a=new CitadelCarving(20,52,17);
                a.SideGate(east,k==3,reverse);return a;
            }
            var gate=new CitadelCarving(40,37,7);
            gate.FaceGate(east,k==1,reverse);return gate;
        }
    }
}
