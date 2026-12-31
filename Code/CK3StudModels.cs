using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Rendering;

namespace CK3TabletopMod
{
    // Blender and the runtime use the same compact indexed geometry. Vertices
    // are in tile units, in Blender's X east / Y north / Z up convention.
    internal static class CK3StudModels
    {
        [Serializable]
        sealed class Shape
        {
            public string name = "";
            public float[] xyz = null, pivot = null;
            public int[] faces = null;
        }
        [Serializable]
        sealed class Library
        {
            public int schema = 0;
            public Shape[] parts = null;
        }

        static Library library;
        static Material material;
        static Texture2D surface,normal;
        static readonly Mesh[] poses=new Mesh[36];
        static Mesh yard;
        static bool failed;
        static readonly Quaternion upright=Quaternion.Euler(-90,0,0);
        static readonly Quaternion reverse=upright*Quaternion.Euler(0,180,0);
        internal static long HorseDraws,StudDraws;

        static Texture2D Pixel(Color color)
        {
            var t=new Texture2D(1,1,TextureFormat.RGBA32,false,true);
            t.hideFlags=HideFlags.HideAndDontSave;
            t.SetPixel(0,0,color);
            t.Apply(false,true);
            return t;
        }

        static bool Ready()
        {
            if(failed)return false;
            if(material!=null && library!=null)return true;
            var stage=TabletopStageManager.Instance;
            if(stage==null)return false;
            try
            {
                var shader=stage.ResolveShader("Custom/CK3Building3DBuiltin");
                if(shader==null || !shader.isSupported)return false;
                var file=Path.Combine(Main.ModFolderPath,"Data","CK3StudModels.json");
                library=JsonConvert.DeserializeObject<Library>(File.ReadAllText(file));
                if(library?.schema!=1 || library.parts==null || library.parts.Length!=13 ||
                    library.parts[0].name!="yard")throw new InvalidDataException("Stable geometry version");
                foreach(var p in library.parts)
                {
                    if(p.xyz==null || p.xyz.Length%3!=0 || p.pivot?.Length!=3 ||
                        p.faces==null || p.faces.Length%4!=0 || p.faces.Length>60000)
                        throw new InvalidDataException("Incomplete stable mesh");
                    for(int i=0;i<p.faces.Length;i++)
                        if(i%4!=3 && (uint)p.faces[i]>=(uint)(p.xyz.Length/3))throw new InvalidDataException("Invalid triangle");
                }
                surface=Pixel(new Color(0,.14f,0,.87f));
                normal=Pixel(new Color(.5f,.5f,0,.5f));
                material=new Material(shader){name="CK3 stable timber and horse",hideFlags=HideFlags.HideAndDontSave};
                material.SetTexture("_BaseMap",Texture2D.whiteTexture);
                material.SetTexture("_NormalMap",normal);
                material.SetTexture("_PropertiesMap",surface);
                material.SetFloat("_UseVertexColor",1f);
                material.SetFloat("_UserTintStrength",0);
                material.SetFloat("_BaseTintStrength",0);
                material.SetFloat("_Brightness",.9f);
                material.SetColor("_InstanceColor",Color.white);
                return true;
            }
            catch(Exception ex){Fail(ex);return false;}
        }

        static void Fail(Exception ex)
        {
            if(!failed)Debug.LogWarning("[CK3TabletopMod] Stable models unavailable, using pixel art. "+ex.Message);
            failed=true;
        }
        internal static void Release()
        {
            if(yard!=null)UnityEngine.Object.Destroy(yard);
            for(int i=0;i<poses.Length;i++)
            {
                if(poses[i]!=null)UnityEngine.Object.Destroy(poses[i]);
                poses[i]=null;
            }
            if(material!=null)UnityEngine.Object.Destroy(material);
            if(surface!=null)UnityEngine.Object.Destroy(surface);
            if(normal!=null)UnityEngine.Object.Destroy(normal);
            yard=null;
            material=null;
            surface=normal=null;
            library=null;
            failed=false;
        }

        static Vector3 Vertex(float[] xyz,int index)
        {
            return new Vector3(xyz[index],xyz[index+2],xyz[index+1]);
        }
        static Matrix4x4 Turn(Shape part, Quaternion q)
        {
            var at=Vertex(part.pivot,0);
            return Matrix4x4.TRS(at,q,Vector3.one)*Matrix4x4.Translate(-at);
        }

        // Bake each articulated pose once. All horses subsequently share the
        // same geometry. Pivot rotations propagate from shoulder/hip to knee.
        static Mesh Bake(bool house,bool tack,int gait,int step)
        {
            var vertices=new List<Vector3>(6200);
            var colors=new List<Color32>(6200);
            float phase=step*(Mathf.PI/4);
            Matrix4x4 upper=Matrix4x4.identity;
            foreach(var part in library.parts)
            {
                string id=part.name;
                if(house!=(id=="yard") || (!tack && id=="saddle"))continue;
                var transform=Matrix4x4.identity;
                if(id=="neck")transform=Turn(part,Quaternion.Euler(0,0,
                    (gait==0?3:6)*Mathf.Cos(phase*2)));
                if(id=="tail")transform=Turn(part,Quaternion.Euler(0,13*Mathf.Sin(phase),0));
                if(id.StartsWith("front",StringComparison.Ordinal)||id.StartsWith("rear",StringComparison.Ordinal))
                {
                    bool front=id[0]=='f',right=id.Contains("R");
                    float t=phase+(right?Mathf.PI:0)+(front?0:Mathf.PI);
                    if(gait==2 && !front)t+=.75f;
                    if(id.EndsWith("Knee",StringComparison.Ordinal))
                    {
                        float bend=gait==0?0:(front?-32:28)*Mathf.Max(0,Mathf.Cos(t));
                        transform=upper*Turn(part,Quaternion.Euler(0,0,bend));
                    }
                    else upper=transform=Turn(part,Quaternion.Euler(0,0,
                        (gait==0?0:(gait==2?31:21))*Mathf.Sin(t)));
                }
                for(int i=0;i<part.faces.Length;i+=4)
                {
                    int color=part.faces[i+3];
                    var tone=new Color32((byte)(color>>16),(byte)(color>>8),(byte)color,255);
                    // The Y/Z swap reverses handedness.
                    for(int j=2;j>=0;j--)
                    {
                        vertices.Add(transform.MultiplyPoint3x4(Vertex(part.xyz,part.faces[i+j]*3)));
                        colors.Add(tone);
                    }
                }
            }
            int n=vertices.Count;
            if(n==0 || n>65000)throw new InvalidDataException("Stable mesh size");
            var indices=new int[n];
            var uv=new Vector2[n];
            var tangents=new Vector4[n];
            for(int i=0;i<n;i++)indices[i]=i;
            for(int i=0;i<n;i+=3)
            {
                var e=(vertices[i+1]-vertices[i]).normalized;
                tangents[i]=tangents[i+1]=tangents[i+2]=new Vector4(e.x,e.y,e.z,1);
            }
            var mesh=new Mesh{name=house?"CK3 timber stable":"CK3 warhorse pose",hideFlags=HideFlags.HideAndDontSave};
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.uv=uv;
            mesh.triangles=indices;
            mesh.RecalculateNormals();
            mesh.tangents=tangents;
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            return mesh;
        }

        static bool Near(float limit)
        {
            var c=TabletopCameraController.Instance;
            return !failed && TabletopConfig.Enabled && c!=null && c.IsPerspectiveActive &&
                c.CurrentOrthoSize<=limit && !PaperMapRenderer.ShouldHide2DEntitiesForPaperMap &&
                CK3Props3DRenderer.Instance!=null && CK3Props3DRenderer.Instance.IsReplacingBuildings &&
                World.world!=null && World.world.camera!=null;
        }
        internal static bool HorseView { get { return Near(25) && Ready(); } }

        static void Submit(Mesh mesh,float x,float y,Quaternion rotation)
        {
            var terrain=CK3Terrain3DRenderer.Instance;
            float z=terrain!=null ? terrain.SampleEntityZ(x,y) : TabletopStageManager.MapPlaneZ;
            var matrix=Matrix4x4.TRS(new Vector3(x,y,z-.045f),rotation,Vector3.one);
            Graphics.DrawMesh(mesh,matrix,material,TabletopStageManager.TabletopLayer,World.world.camera,0,
                null,ShadowCastingMode.Off,false,null,LightProbeUsage.Off,null);
        }
        internal static bool DrawStable(Building b)
        {
            if(b.asset==null || b.asset.id!=CK3Cavalry.StudId || !b.isUsable() ||
                !b.isNormal() || b.current_tile==null || !Near(64) || !Ready())return false;
            try
            {
                if(yard==null)yard=Bake(true,false,0,0);
                Submit(yard,b.current_tile.x,b.current_tile.y+1,upright);
                StudDraws++;return true;
            }
            catch(Exception ex){Fail(ex);return false;}
        }
        internal static bool DrawHorse(Actor horse,bool right,bool tack,int gait,int step)
        {
            if(horse.current_tile==null || horse.isInAir() || horse.isInLiquid() ||
                horse.isInsideSomething() || !HorseView)return false;
            try
            {
                if(gait>2)gait=0;
                if(gait==0)step=step<4?0:2;
                int key=(tack?18:0)+(gait==0?(step==0?0:1):2+(gait-1)*8+(step&7));
                if(poses[key]==null)poses[key]=Bake(false,tack,gait,step);
                Submit(poses[key],horse.current_position.x,horse.current_position.y,right?upright:reverse);
                HorseDraws++;return true;
            }
            catch(Exception ex){Fail(ex);return false;}
        }
    }
}
