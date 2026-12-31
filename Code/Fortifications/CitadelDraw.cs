using System;
using System.Collections.Generic;
using UnityEngine;

namespace CK3TabletopMod.Fortifications
{
    internal static partial class Citadels
    {
        static readonly CitadelArt art=new CitadelArt();
        static readonly List<Vector3> points=new List<Vector3>(16000);
        static readonly List<Color32> faceColors=new List<Color32>(16000);
        static bool solid;
        static readonly List<Vector2> texels=new List<Vector2>(16000);
        static readonly List<int> triangles=new List<int>(48000);
        static readonly Dictionary<int,Vector2> swatches=new Dictionary<int,Vector2>(192);
        static Material material;
        static Mesh ram;
        static Texture2D atlas;
        static bool changed,tabletopLastFrame;
        static int meshTurn;
        static bool Perspective()
        {
            var cam=TabletopCameraController.Instance;
            return TabletopConfig.Enabled && TabletopConfig.CloseUpStyle==CloseUpTerrainStyle.CK3Terrain3D && cam!=null && cam.IsPerspectiveActive && !cam.IsYieldingToExternalCamera;
        }
        static void CleanArt()
        {
            tabletopLastFrame=false;movedChunks.Clear();ReleasePixels();
            if(material!=null)UnityEngine.Object.Destroy(material);
            if(atlas!=null)UnityEngine.Object.Destroy(atlas);
            if(ram!=null)UnityEngine.Object.Destroy(ram);
            ram=null;material=null;atlas=null;swatches.Clear();changed=false;meshTurn=0;
        }
        static bool Prepare()
        {
            if(material!=null)return true;
            var shader=Shader.Find("Hidden/Internal-Colored");
            if(shader!=null && shader.isSupported)
            {
                var ink=new Material(shader){name="CK3 Four Gates stone",renderQueue=2020};
                if(ink.HasProperty("_ZWrite") && ink.HasProperty("_ZTest"))
                {
                    ink.SetInt("_ZWrite",1);ink.SetInt("_ZTest",4);
                    ink.SetInt("_SrcBlend",1);ink.SetInt("_DstBlend",0);
                    ink.SetInt("_Cull",0);material=ink;solid=true;
                    return true;
                }
                UnityEngine.Object.Destroy(ink);
            }
            solid=false;
            shader=Shader.Find("Unlit/Texture")??Shader.Find("Sprites/Default");
            if(shader==null)return false;
            atlas=new Texture2D(64,64,TextureFormat.RGBA32,false){filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
            material=new Material(shader){name="CK3 Four Gates",mainTexture=atlas,renderQueue=2465};
            return true;
        }
        static Vector2 UV(int color)
        {
            if(swatches.TryGetValue(color,out var uv))return uv;
            int n=swatches.Count;
            if(n>=4096)return new Vector2(.5f/64,.5f/64);
            int x=n%64,y=n/64;
            atlas.SetPixel(x,y,new Color32((byte)(color>>16),(byte)(color>>8),(byte)color,255));
            changed=true;
            uv=new Vector2((x+.5f)/64,(y+.5f)/64);swatches.Add(color,uv);
            return uv;
        }
        static void Emit(CitadelArt.V q,Vector2 uv,CK3Terrain3DRenderer terrain)
        {
            var surface=CK3Terrain3DRenderer.SpriteSurface;
            float floor=terrain==null?TabletopStageManager.MapPlaneZ:
                surface!=null && terrain.Is3DTerrainVisible ?
                    TabletopStageManager.MapPlaneZ-surface.Top(q.X,q.Y,q.X,q.Y)*CK3Terrain3DRenderer.FastHeightMul:
                    terrain.SampleEntityZ(q.X,q.Y);
            points.Add(new Vector3(q.X,q.Y,floor-q.H-.065f));
            texels.Add(uv);
        }
        static void Tri(int a,int b,int c)
        {
            triangles.Add(a);triangles.Add(b);triangles.Add(c);
            if(!solid){triangles.Add(c);triangles.Add(b);triangles.Add(a);}
        }
        static void Upload(Fort f,int side)
        {
            var t=CK3Terrain3DRenderer.Instance;
            art.Bake(f.Plan,side,f.East,f.Color);

            var mesh=f.Batches[side];
            if(mesh==null)
            {
                mesh=new Mesh{name="CK3 City wall side"};
                mesh.MarkDynamic();f.Batches[side]=mesh;
            }
            Geometry(mesh,t);
            f.Rebuild&=~(1<<side);
        }
        static void Geometry(Mesh mesh,CK3Terrain3DRenderer t)
        {
            points.Clear();texels.Clear();triangles.Clear();faceColors.Clear();
            foreach(var q in art.Faces)
            {
                int i=points.Count;Vector2 uv=solid?Vector2.zero:UV(q.Tint);
                if(solid)
                {
                    var color=new Color32((byte)(q.Tint>>16),(byte)(q.Tint>>8),(byte)q.Tint,255);
                    for(int n=0;n<4;n++)faceColors.Add(color);
                }
                Emit(q.A,uv,t);Emit(q.B,uv,t);Emit(q.C,uv,t);Emit(q.D,uv,t);
                Tri(i,i+1,i+2);Tri(i,i+2,i+3);
            }
            mesh.Clear(false);mesh.SetVertices(points);
            if(solid)mesh.SetColors(faceColors);else mesh.SetUVs(0,texels);
            mesh.SetTriangles(triangles,0,true);
        }
        static void Ram(Fort f,Camera cam,int layer)
        {
            if(ram==null)
            {
                ram=new Mesh{name="CK3 Gate Ram"};
                art.Ram();Geometry(ram,null);
                if(changed){atlas.Apply(false,false);changed=false;}
            }
            var p=f.Plan;int d=f.Ram,k=p.Gates[d];
            float step=2.32f-.49f*Mathf.Cos((float)(World.world.getCurWorldTime()%2.35)*2.6737f);
            float x=p.MapX(k)+.5f+CitadelPlan.DX[d]*step;
            float y=p.MapY(k)+.5f+CitadelPlan.DY[d]*step;
            var terrain=CK3Terrain3DRenderer.Instance;
            float floor=terrain==null?0:terrain.SampleEntityZ(x,y)-TabletopStageManager.MapPlaneZ;
            var model=Matrix4x4.TRS(new Vector3(x,y,floor),Quaternion.Euler(0,0,-90*d),Vector3.one);
            Graphics.DrawMesh(ram,model,material,layer,cam,0,null,false,false);
        }
        static void Draw()
        {
            var w=World.world;var camera=w.camera;
            if(!Perspective()){tabletopLastFrame=false;return;}
            if(camera==null || !MapBox.isRenderGameplay() ||
                PaperMapRenderer.ShouldHide2DEntitiesForPaperMap || !Prepare())return;
            if(!tabletopLastFrame)
            {
                foreach(var town in forts)TouchArea(town);
                tabletopLastFrame=true;
            }
            SyncMovedProps();
            var view=w.move_camera!=null?w.move_camera._visible_bounds:new Rect(0,0,MapBox.width,MapBox.height);
            int layer=TabletopStageManager.TabletopLayer;
            int budget=1;
            for(int j=0;j<forts.Count;j++)
            {
                var f=forts[(meshTurn+j)%forts.Count];var p=f.Plan;
                if(p.X+26<view.xMin || p.Y+26<view.yMin || p.X-26>view.xMax || p.Y-26>view.yMax)continue;
                if(f.Ram>=0)Ram(f,camera,layer);
                float scale=CK3Terrain3DRenderer.FastHeightMul;
                if(Mathf.Abs(f.GroundScale-scale)>.25f){f.GroundScale=scale;f.Rebuild=15;}
                for(int s=0;s<4;s++)
                {
                    if(budget>0 && (f.Rebuild&(1<<s))!=0)
                    {
                        Upload(f,s);budget--;
                        if(changed){atlas.Apply(false,false);changed=false;}
                    }
                    if(f.Batches[s]!=null)Graphics.DrawMesh(f.Batches[s],Matrix4x4.identity,
                        material,layer,camera,0,null,false,false);
                }
            }
            meshTurn=(meshTurn+1)%forts.Count;
        }
    }
}
