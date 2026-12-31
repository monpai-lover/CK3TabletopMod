using UnityEngine;

namespace CK3TabletopMod
{
    // A 21 x 18 timber yard at the native quarter-unit pixel pitch covers
    // a five-tile frontage. The doorway is centred over the southern exit tile.
    internal static class CK3StudArt
    {
        private sealed class Canvas
        {
            readonly int w, h;
            readonly Color32[] pixels;
            internal Canvas(int width, int height)
            {
                w=width; h=height;
                pixels=new Color32[w*h];
            }
            internal void Fill(int x,int y,int dx,int dy,int rgb)
            {
                var c=new Color32((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb,255);
                for(int j=Mathf.Max(0,y);j<Mathf.Min(y+dy,h);j++)
                    for(int i=Mathf.Max(0,x);i<Mathf.Min(x+dx,w);i++)
                        pixels[(h-1-j)*w+i]=c;
            }
            internal Sprite Make(string name, float pivot, bool readable=false)
            {
                var texture=new Texture2D(w,h,TextureFormat.RGBA32,false)
                {
                    name="CK3 stable "+name, filterMode=FilterMode.Point,
                    wrapMode=TextureWrapMode.Clamp, hideFlags=HideFlags.HideAndDontSave
                };
                texture.SetPixels32(pixels);
                texture.Apply(false,!readable);
                var sprite=Sprite.Create(texture,new Rect(0,0,w,h),new Vector2(.5f,pivot),1f,0,SpriteMeshType.FullRect);
                sprite.name=name;
                sprite.hideFlags=HideFlags.HideAndDontSave;
                return sprite;
            }
        }

        const int Ink=0x342330, Wood=0x88462D, Oak=0xBA7140, Light=0xEDAE63, Straw=0xFFDB85;
        static void Shoe(Canvas c,int x,int y)
        {
            c.Fill(x,y,3,7,Straw);c.Fill(x+8,y,3,7,Straw);
            c.Fill(x+1,y+6,9,2,Straw);c.Fill(x+3,y+8,5,1,Light);
            for(int j=1;j<6;j+=3){c.Fill(x+1,y+j,1,1,Wood);c.Fill(x+9,y+j,1,1,Wood);}
        }
        internal static Sprite Power()
        {
            var c=new Canvas(32,32);
            c.Fill(4,10,24,19,Ink);
            c.Fill(6,13,20,14,Wood);c.Fill(9,14,14,13,Ink);
            c.Fill(5,13,2,14,Light);c.Fill(25,13,2,14,Light);
            for(int j=0;j<9;j++)
            {
                int width=6+j;
                c.Fill(16-width,3+j,2*width,2,Ink);
                c.Fill(17-width,3+j,2*width-2,1,j%3==0?0x86D0B2:0x347575);
            }
            c.Fill(1,12,30,2,Ink);c.Fill(3,12,26,1,Light);
            Shoe(c,11,16);
            return c.Make("ck3_build_stable",.5f);
        }
        // Pixel rows use the same bottom pivot as vanilla warehouses. The
        // ridgeline is higher at the rear, with a shaded right-facing hip.
        internal static BuildingSprites Yard()
        {
            var c=new Canvas(21,18);
            const int dark=0x52382B, post=0x9B613A, beam=0xCE9450, sun=0xE6B665;
            string[] rows={
                ".....hhhhh...........",
                "....hhhhhhhb.........",
                "...hlllllbbbs........",
                "..hlllllbbbbss.......",
                ".hllllllbbbbbss......",
                "hlllblblbbbbsbs......",
                "bbbbsbbbbbssssss.....",
                "sdsdsssdsssssdddp...p",
                ".pbbbbbpbbsbbdp.paaap",
                ".pdddddpdssdddp.a...p",
                ".bkkkdkbkkkdkdp.p...p",
                ".pkkwkkpkkwwkdp....wp",
                ".pbbbpdpdpbbbpp.ttyyp",
                ".pdddppppddddd..ddddp",
                "hw...w......w......wh",
                "ppaaap......paaapaaap",
                "p....p......p...p...p",
                "....................."
            };
            for(int y=0;y<rows.Length;y++)for(int x=0;x<rows[y].Length;x++)
            {
                char v=rows[y][x];
                if(v=='.')continue;
                int color=v=='h'?0xEBC879:v=='l'?0xCC944D:v=='b'?0xAF723F:v=='s'?0x865032:
                    v=='d'?dark:v=='p'?post:v=='k'?0x291E1D:v=='w'?sun:v=='a'?0xD6C99E:
                    v=='t'?0x88BBB9:v=='y'?0x598C90:beam;
                c.Fill(x,y,1,1,color);
            }
            // Two timbered stalls and a narrow rail opening into the paddock.
            c.Fill(1,7,12,1,0x77462D);
            c.Fill(7,8,1,6,beam);c.Fill(2,9,5,1,0x43291E);c.Fill(8,9,5,1,0x43291E);
            c.Fill(3,11,2,1,0xD29C43);c.Fill(2,12,4,1,0xE5BB50);
            c.Fill(10,10,2,1,0x785039);c.Fill(9,11,3,1,0xA17149);
            c.Fill(10,12,2,1,0x744A2E);
            var ruin=new Canvas(21,18);
            for(int x=1;x<=16;x++)
            {
                int high=1+(x*7%3);
                ruin.Fill(x,14-high,1,high+1,0x4E4239);
                ruin.Fill(x,14-high,1,1,0x94806A);
            }
            var map=new Canvas(5,3);
            map.Fill(0,0,5,3,0x855531);map.Fill(0,2,4,1,0xE1AD61);
            var marker=map.Make("stable_marker",.5f,true);
            var art=new BuildingSprites { map_icon=new BuildingMapIcon(marker) };
            Object.Destroy(marker.texture); Object.Destroy(marker);
            art.animation_data.Add(new BuildingAnimationData { main=new[]{c.Make("main_0",.09f,true)},
                ruins=new[]{ruin.Make("ruins_0",.09f,true)} });
            return art;
        }

        // The field horse has a small, independent silhouette, like a
        // native animal. Exercise illustrations remain in their own atlas.
        static readonly Sprite[] field=new Sprite[2*5*8];
        internal static Sprite Horse(bool saddle, int gait, int frame)
        {
            int index=(saddle?40:0)+gait*8+(frame&7);
            if(field[index]!=null)return field[index];
            var c=new Canvas(22,16);
            int step=frame&7;
            bool running=gait==2;
            int y=gait==4?Mathf.Min(4,step):gait==3&&step<3?-1:
                running && (step==1||step==2||step==6)?-1:0;
            const int dark=0x4A3029, bay=0xA3623A, shade=0x784329, light=0xC7884A, mane=0x402C26;
            int swing=running?3:1;
            for(int i=0;i<4;i++)
            {
                bool front=i>=2, near=i%2==1;
                int x=(front?13:6)+(near?0:1);
                int phase=(step+(near?4:0)+(front?(running?2:4):0))&7;
                int dx=gait==1||running?(int)Mathf.Round(Mathf.Sin(phase*Mathf.PI*.25f)*swing):0;
                bool moving=(gait==1||running) && phase>1 && phase<6;
                int foot=14-(moving?(running?2:1):0);
                if(gait==4 && step>2){foot=14; dx=front?2:-2;}
                int knee=Mathf.Min(foot,11+y+(moving?-1:0));
                c.Fill(x,9+y,1,Mathf.Max(1,knee-8-y),near?shade:dark);
                int rear=x+dx;
                c.Fill(Mathf.Min(x,rear),knee,Mathf.Abs(dx)+1,1,near?shade:dark);
                c.Fill(rear,knee,1,foot-knee,near?shade:dark);
                if(near && foot>knee+1)c.Fill(rear,foot-1,1,1,0xE8D9BA);
                c.Fill(rear,foot,1,1,0x342820);
            }
            int tail=step<4?0:1;
            c.Fill(3,6+y,3,2,mane);c.Fill(2,7+y,2,3,dark);c.Fill(1+tail,9+y,2,running?1:2,mane);
            c.Fill(5,5+y,9,6,bay);c.Fill(4,6+y,11,4,bay);
            c.Fill(5,5+y,7,1,light);c.Fill(6,10+y,7,1,shade);c.Fill(4,9+y,2,1,shade);
            c.Fill(12,4+y,3,5,bay);c.Fill(13,3+y,2,3,bay);c.Fill(12,4+y,1,2,mane);
            c.Fill(13,3+y,1,2,mane);
            int h=2+y+((gait==0 && step>4)||running?1:0);
            if(gait==4)h+=2;
            c.Fill(14,h-1,1,2,mane);c.Fill(16,h-1,1,2,shade);
            c.Fill(14,h,4,4,bay);c.Fill(14,h,1,3,mane);c.Fill(15,h,2,1,light);
            c.Fill(16,h+1,1,1,0x181614);c.Fill(17,h+1,1,2,0xF6E2BD);
            c.Fill(17,h+3,3,2,0xCE986C);c.Fill(19,h+3,1,1,dark);
            if(saddle)
            {
                c.Fill(7,5+y,5,4,0x64352A);c.Fill(8,5+y,3,3,0x995339);
                c.Fill(7,8+y,5,1,0xD4A55A);c.Fill(15,h+2,1,2,shade);
            }
            field[index]=c.Make("ck3_horse_"+index,1f/16,true);
            return field[index];
        }
        internal static void ReleaseHorses()
        {
            for(int i=0;i<field.Length;i++)if(field[i]!=null)
            {
                Object.Destroy(field[i].texture);Object.Destroy(field[i]);field[i]=null;
            }
        }
    }
}
