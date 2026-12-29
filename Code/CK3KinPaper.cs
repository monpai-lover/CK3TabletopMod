using UnityEngine;
using UnityEngine.UI;

namespace CK3TabletopMod
{
    internal sealed partial class CK3KinPanel
    {
        // One non-readable sheet for this skin. Reused across pages and
        // panels, under the text and edges, outside the moving tree layer.
        static Texture2D paperSheet;
        static void Grain(RectTransform page,float strength,bool reverse=false)
        {
            if(paperSheet==null)
            {
                var tex=new Texture2D(KinPaper.Width,KinPaper.Height,TextureFormat.RGBA32,false);
                tex.name="CK3 Family register paper";
                tex.wrapMode=TextureWrapMode.Clamp;
                tex.filterMode=FilterMode.Bilinear;
                tex.hideFlags=HideFlags.HideAndDontSave;
                tex.SetPixels32(KinPaper.Make());
                tex.Apply(false,true);
                paperSheet=tex;
            }
            var r=Area(page,"PaperGrain",0,0,page.sizeDelta.x,page.sizeDelta.y);
            var image=r.gameObject.AddComponent<RawImage>();
            image.texture=paperSheet;
            image.raycastTarget=false;
            image.color=new Color(1,1,1,strength);
            if(reverse)image.uvRect=new Rect(1,1,-1,-1);
        }
    }

    // Integer noise at three scales, pressed lines and individual plant
    // fibres. A local seed leaves the game's random sequence untouched.
    internal static class KinPaper
    {
        internal const int Width=576,Height=352;

        static int Roll(ref uint s,int n)
        {
            s^=s<<13;s^=s>>17;s^=s<<5;
            return (int)(s%(uint)n);
        }

        static void Wash(short[] tone,int step,int range,ref uint s)
        {
            int cols=Width/step+2;
            var lattice=new int[cols*(Height/step+2)];
            for(int i=0;i<lattice.Length;i++)lattice[i]=Roll(ref s,range*2+1)-range;
            for(int y=0;y<Height;y++)
            {
                int row=y/step*cols,t=y%step;
                for(int x=0;x<Width;x+=step)
                {
                    int a=row+x/step;
                    int left=lattice[a]*(step-t)+lattice[a+cols]*t;
                    int right=lattice[a+1]*(step-t)+lattice[a+cols+1]*t;
                    int start=y*Width+x;
                    for(int k=0;k<step && x+k<Width;k++)
                        tone[start+k]+=(short)((left*(step-k)+right*k)/(step*step));
                }
            }
        }

        static byte Clamp(int v){return (byte)(v<0?0:v>255?255:v);}

        internal static Color32[] Make()
        {
            uint seed=0x713dc8b5u;
            var tone=new short[Width*Height];
            Wash(tone,66,13,ref seed);
            Wash(tone,19,9,ref seed);
            Wash(tone,5,7,ref seed);
            for(int i=0;i<3600;i++)
            {
                int x=Roll(ref seed,Width-13)+6,y=Roll(ref seed,Height-13)+6;
                int dx=Roll(ref seed,17)-8,dy=Roll(ref seed,11)-5;
                int n=2+Roll(ref seed,5),shade=Roll(ref seed,2)==0?-18:15;
                for(int j=0;j<n;j++)
                    tone[(y+j*dy/8)*Width+x+j*dx/8]+=(short)shade;
            }
            var pixels=new Color32[tone.Length];
            for(int y=0;y<Height;y++)
            {
                int ey=System.Math.Min(y,Height-1-y);
                for(int x=0;x<Width;x++)
                {
                    int i=y*Width+x;
                    int ex=System.Math.Min(x,Width-1-x);
                    int e=System.Math.Min(ey,ex);
                    int v=tone[i]+Roll(ref seed,19)-9;
                    if(e<26)v-=(26-e)*(26-e)/20;
                    if(e<3)v-=(3-e)*9;
                    if(x%73==0)v-=6;
                    if(x%73==1)v+=5;
                    if(y%4==0)v-=3;
                    if(Roll(ref seed,750)==0)v-=35;
                    pixels[i]=new Color32(Clamp(238+v*3/4),Clamp(219+v),Clamp(179+v*5/4),255);
                }
            }
            return pixels;
        }
    }
}
