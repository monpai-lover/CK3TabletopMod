using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace CK3TabletopMod
{
    // A projection reads the capture state, never updates it. Each city has
    // one surface, including during counter-sieges and a change of occupier.
    internal sealed class CK3OccupationFront
    {
        internal struct Claim
        {
            internal OccupationPhase Phase;
            internal Kingdom From, To;
            internal float Progress;
        }

        static bool Opposed(War war,Kingdom a,Kingdom b)
        {
            return war!=null && war.data!=null && war.isAlive() && !war.hasEnded() &&
                war.getAsset()!=null && war.isInWarWith(a,b);
        }

        static bool Opposed(Kingdom a,Kingdom b)
        {
            // The usual isEnemy lookup also writes a simulation cache. Read
            // the actual wars so a truce removes the ink in the same frame.
            var wars=World.world.wars?.list;
            if (a==null || b==null || a==b || wars==null) return false;
            for (int i=0;i<wars.Count;i++) if (Opposed(wars[i],a,b)) return true;
            return false;
        }

        static Kingdom Live(Kingdom k) { return CK3Warfare3DRenderer.VisibleRealm(k); }

        internal static bool Inspect(City c,out Claim claim)
        {
            claim=default;
            if (c==null || c.data==null || !c.isAlive() || c.zones.Count==0) return false;
            var record=CK3WarSystem.OccupationForDisplay(c.id);
            if (record==null)
            {
                if (c.being_captured_by==null || !(c.getCaptureTicks()>0)) return false;
                var attacker=Live(c.being_captured_by);
                var defender=Live(c.kingdom);
                if (!Opposed(attacker,defender)) return false;
                claim=new Claim { Phase=OccupationPhase.Assault, From=defender, To=attacker,
                    Progress=Mathf.Clamp01(c.getCaptureTicks()*.01f) };
                return true;
            }

            var holder=Live(World.world.kingdoms?.get(record.OccupierId));
            var owner=Live(c.kingdom);
            if (owner==null || holder==null || holder==owner ||
                !Opposed(World.world.wars?.get(record.WarId),holder,owner)) return false;
            claim.From=holder;
            // Both counters can be positive during a change of initiative.
            // The larger live claim owns the front until the other overtakes.
            if (record.ThirdPartyTicks>0 && record.ThirdPartyTicks>record.LiberationTicks)
            {
                var third=Live(World.world.kingdoms.get(record.ThirdPartyId));
                if (Opposed(third,owner) && Opposed(third,holder))
                {
                    claim.Phase=OccupationPhase.Challenge;
                    claim.To=third;
                    claim.Progress=Mathf.Clamp01(record.ThirdPartyTicks*.01f);
                    return true;
                }
            }
            if (record.LiberationTicks>0)
            {
                claim.Phase=OccupationPhase.Relief;
                claim.To=owner;
                claim.Progress=Mathf.Clamp01(record.LiberationTicks*.01f);
                return true;
            }
            claim.Phase=OccupationPhase.Held;
            claim.To=holder;
            claim.Progress=1;
            return true;
        }

        sealed class Surface
        {
            internal readonly ResidentOccupationInk Ink=new ResidentOccupationInk();
            internal readonly Mesh Mesh=new Mesh { name="CK3 occupation ground",hideFlags=HideFlags.HideAndDontSave };
            internal Texture2D Texture;
            internal long City,Side,Against;
            internal Vector2 Center;
            internal ulong Shape;
            internal int Terrain,Frame,Left,Bottom,Right,Top,Margin;
            internal float StepX,StepY;
            internal Vector2 Direction;
            internal bool GroundDirty;
            internal OccupationPhase Phase;
            internal float Progress;
            internal MeshRenderer PaperLayer;

            // Graphics.DrawMesh uses the default sorting layer even with a
            // later render queue. The paper quad uses MapOverlay/10. Submit
            // the very same mesh on that layer between the paper and names.
            internal void OnPaper(Material material,MaterialPropertyBlock props,Vector3 offset,Vector3 scale)
            {
                if (PaperLayer==null)
                {
                    var node=new GameObject("CK3 occupation on paper") { hideFlags=HideFlags.HideAndDontSave,
                        layer=TabletopStageManager.TabletopLayer };
                    Object.DontDestroyOnLoad(node);
                    node.AddComponent<MeshFilter>().sharedMesh=Mesh;
                    PaperLayer=node.AddComponent<MeshRenderer>();
                    PaperLayer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
                    PaperLayer.receiveShadows=false;
                    PaperLayer.sortingLayerName="MapOverlay";
                    PaperLayer.sortingOrder=11;
                    PaperLayer.sharedMaterial=material;
                }
                var t=PaperLayer.transform;
                t.position=offset;
                t.localScale=scale;
                PaperLayer.SetPropertyBlock(props);
                PaperLayer.enabled=true;
            }

            internal void HidePaper()
            {
                if (PaperLayer!=null && PaperLayer.enabled) PaperLayer.enabled=false;
            }

            internal void Release()
            {
                if (PaperLayer!=null)
                {
                    PaperLayer.enabled=false;
                    Object.Destroy(PaperLayer.gameObject);
                }
                Object.Destroy(Mesh);
                if (Texture!=null) Object.Destroy(Texture);
            }
        }

        readonly List<Surface> visible=new List<Surface>(8);
        readonly Stack<Surface> spare=new Stack<Surface>(4);
        readonly ResidentSiegeMask mask=new ResidentSiegeMask();
        readonly List<Vector3> vertices=new List<Vector3>(512);
        readonly List<Color32> colors=new List<Color32>(512);
        readonly List<Vector2> coords=new List<Vector2>(512);
        readonly List<int> indices=new List<int>(3072);
        static readonly int MainTex=Shader.PropertyToID("_MainTex");
        Material material;
        MaterialPropertyBlock props;
        PaperMapRenderer paper;
        Func<float,float,bool> water;
        int frame;
        float stroke;
        Matrix4x4 transform;
        Vector3 offset,scale;
        bool active,onPaper;

        internal bool Available { get { return material!=null; } }
        internal int Draws { get; private set; }
        internal int Uploads { get; private set; }

        internal void Initialize()
        {
            var shader=Shader.Find("Sprites/Default");
            if (shader==null || !shader.isSupported) return;
            material=new Material(shader) { renderQueue=3025,hideFlags=HideFlags.HideAndDontSave };
            props=new MaterialPropertyBlock();
        }

        internal void Clear(bool destroy=false)
        {
            foreach (var tile in visible) tile.Release();
            visible.Clear();
            while (spare.Count!=0) spare.Pop().Release();
            mask.Clear();
            paper=null;
            water=null;
            active=false;
            Draws=Uploads=0;
            if (destroy && material!=null) { Object.Destroy(material);material=null; }
        }

        // Called once before the existing warfare city loop. The stock group
        // may survive one camera transition if it drew earlier in the frame.
        // Let it finish rather than painting over an already visible sprite.
        internal void Begin(bool enabled,CK3Terrain3DRenderer terrain)
        {
            Draws=Uploads=0;
            active=false;
            if (!enabled || CK3MapReplaySystem.IsReplaying) return;
            var group=AssetManager.quantum_sprites?.getSimple("capturing_zones")?.group_system;
            if (group!=null && group.countActive()>0) return;
            var map=PaperMapRenderer.Instance;
            if (map==null || map.SmoothElevBytes==null || map.TexWidth!=MapBox.width || map.TexHeight!=MapBox.height) return;
            if (paper!=map)
            {
                Clear();
                paper=map;
                water=map.IsWaterTile;
            }
            frame=Time.frameCount;
            float height=terrain!=null && terrain.Is3DTerrainVisible ? CK3Terrain3DRenderer.FastHeightMul : 0f;
            onPaper=map.CurrentPaperLerp>.004f;
            offset=new Vector3(0,0,TabletopStageManager.MapPlaneZ-.075f);
            scale=new Vector3(1,1,Mathf.Max(.00001f,height));
            transform=Matrix4x4.TRS(offset,Quaternion.identity,scale);
            stroke=Mathf.Clamp(TabletopCameraController.Instance.CurrentOrthoSize/76f,1f,2.8f);
            active=true;
        }

        // Main thread, just before the completed terrain pass is copied.
        // A forest fire across the map must not rebuild every occupied town.
        // Compare the actual output because smoothing can cross chunk edges.
        internal void BeforeTerrainUpload(PaperMapRenderer map,byte[] oldWater,byte[] newWater,byte[] heights)
        {
            if (map!=paper || visible.Count==0) return;
            int old=map.TerrainVersion;
            for (int i=0;i<visible.Count;i++)
            {
                var s=visible[i];
                if (s.Terrain!=old || ResidentOccupationInk.ChangedIn(oldWater,newWater,map.TexWidth,
                    s.Left,s.Bottom,s.Right,s.Top,0)) continue;
                s.Terrain=unchecked(old+1);
                if (!s.GroundDirty && ResidentOccupationInk.ChangedIn(map.SmoothElevBytes,heights,map.TexWidth,
                    s.Left,s.Bottom,s.Right,s.Top,s.Margin)) s.GroundDirty=true;
            }
        }

        internal void End()
        {
            for (int i=visible.Count-1;i>=0;i--)
            {
                var s=visible[i];
                if (active && s.Frame==frame) continue;
                s.HidePaper();
                visible.RemoveAt(i);
                if (spare.Count<4) spare.Push(s);
                else s.Release();
            }
        }

        // Freeze the source direction for this assault, so a moving army or
        // a change of capital cannot rotate the pattern on a paused map.
        static Vector2 Approach(City city,Kingdom side)
        {
            Vector2 origin=city.city_center;
            Vector2 edge=Vector2.zero;
            int count=0;
            var zones=city.zones;
            for (int i=0;i<zones.Count;i++)
            {
                var ring=zones[i]?.neighbours;
                if (ring==null) continue;
                for (int j=0;j<ring.Length;j++)
                {
                    var z=ring[j];
                    if (z?.city==null || z.city==city || z.city.kingdom!=side) continue;
                    edge+=new Vector2(8*z.x+4,8*z.y+4);
                    count++;
                }
            }
            if (count!=0)
            {
                var delta=origin-edge/count;
                if (delta.sqrMagnitude>=1) return delta.normalized;
            }
            float best=float.MaxValue;
            Vector2 aim=new Vector2(1,0);
            var cities=side.cities;
            for (int i=0;i<cities.Count;i++)
            {
                var c=cities[i];
                if (c==null || c==city || c.data==null || !c.isAlive()) continue;
                Vector2 delta=origin-c.city_center;
                if (delta.sqrMagnitude<1 || delta.sqrMagnitude>=best) continue;
                aim=delta;
                best=delta.sqrMagnitude;
            }
            return aim.normalized;
        }

        // Reuse exactly the same XY lattice and bottom-left to top-right
        // diagonal as CK3WorldTerrain3D. Unit heights are baked once. Scaling
        // just Z follows the terrain-to-paper transition without rebuilding.
        void Ground(Surface s,CK3Terrain3DRenderer terrain)
        {
            var mesh=s.Mesh;
            int x=s.Left,y=s.Bottom,w=s.Right-x,h=s.Top-y;
            float sx=s.StepX,sy=s.StepY;
            int nx=terrain!=null ? terrain.GridColumns : 0;
            int ny=terrain!=null ? terrain.GridRows : 0;
            bool shaped=nx>0 && ny>0;
            if (!shaped) { nx=Math.Max(1,MapBox.width/8);ny=Math.Max(1,MapBox.height/8); }
            s.Margin=1+Math.Max((MapBox.width+nx-1)/nx,(MapBox.height+ny-1)/ny);
            int left=Mathf.FloorToInt((float)x*nx/MapBox.width);
            int bottom=Mathf.FloorToInt((float)y*ny/MapBox.height);
            int right=Mathf.CeilToInt((float)(x+w)*nx/MapBox.width);
            int top=Mathf.CeilToInt((float)(y+h)*ny/MapBox.height);
            int stride=right-left+1;
            vertices.Clear();coords.Clear();colors.Clear();indices.Clear();
            for (int j=bottom;j<=top;j++)
            for (int i=left;i<=right;i++)
            {
                float a=(float)i/nx*MapBox.width;
                float b=(float)j/ny*MapBox.height;
                float z=shaped ? -terrain.UnitLift(paper.SampleSmoothHeight01(a,b)) : 0;
                int v=vertices.Count;
                vertices.Add(new Vector3(a,b,z));
                colors.Add(new Color32(255,255,255,255));
                coords.Add(new Vector2((a-x+sx)/(w+2*sx),(b-y+sy)/(h+2*sy)));
                if (i==right || j==top) continue;
                indices.Add(v);indices.Add(v+stride+1);indices.Add(v+1);
                indices.Add(v);indices.Add(v+stride);indices.Add(v+stride+1);
            }
            mesh.Clear();
            if (vertices.Count>65535) mesh.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            mesh.SetUVs(0,coords);
            mesh.SetColors(colors);
            mesh.SetTriangles(indices,0);
            s.GroundDirty=false;
        }

        void Project(Surface s,City c,int x,int y,int w,int h)
        {
            // Four texels per tile on an ordinary county. Bound the work
            // even for a large imported city or widely separated islands.
            int width=Math.Min(252,w*32)+2;
            int height=Math.Min(252,h*32)+2;
            if (s.Texture==null || s.Texture.width!=width || s.Texture.height!=height)
            {
                if (s.Texture!=null) Object.Destroy(s.Texture);
                s.Texture=new Texture2D(width,height,TextureFormat.RGBA32,true)
                {
                    name="CK3 occupation ink", hideFlags=HideFlags.HideAndDontSave,
                    filterMode=FilterMode.Trilinear, mipMapBias=-.45f, wrapMode=TextureWrapMode.Clamp
                };
            }
            mask.Begin(width,height);
            for (int i=0;i<c.zones.Count;i++)
            {
                var z=c.zones[i];
                if (z==null || z.city!=c) continue;
                int u=z.x-x,v=z.y-y;
                mask.Add(1+u*(width-2)/w,1+v*(height-2)/h,
                    1+(u+1)*(width-2)/w,1+(v+1)*(height-2)/h,180);
            }
            s.Left=x*8;s.Bottom=y*8;s.Right=(x+w)*8;s.Top=(y+h)*8;
            s.StepX=8f*w/(width-2);s.StepY=8f*h/(height-2);
            s.Ink.Project(mask,width,height,s.Left,s.Bottom,s.StepX,s.StepY,s.Direction.x,s.Direction.y,water,
                paper.OccupationWater,paper.TexWidth,paper.TexHeight);
            s.GroundDirty=true;
        }

        // A label can only come from the surface that was drawn this frame.
        // Keep the anchor at the city, independent of the moving ground edge.
        internal struct Contest
        {
            internal long City,Attacker,Defender;
            internal OccupationPhase Phase;
            internal float X,Y,Cell,Progress;
        }

        internal bool Nearest(Camera camera,long previous,float bottom,out Contest target)
        {
            target=default;
            if(!active || frame!=Time.frameCount || Draws==0 || camera==null)return false;
            float best=float.PositiveInfinity;
            var terrain=CK3Terrain3DRenderer.Instance;
            for(int i=0;i<visible.Count;i++)
            {
                var s=visible[i];
                if(s.Frame!=frame || s.Phase==OccupationPhase.Held || s.Ink.Count==0 ||
                    s.Against==s.Side || !(s.Progress>0f && s.Progress<=1f))continue;
                var v=s.Center;
                float z=terrain!=null && terrain.Is3DTerrainVisible?
                    terrain.SampleEntityZ(v.x,v.y):TabletopStageManager.MapPlaneZ;
                var p=camera.WorldToScreenPoint(new Vector3(v.x,v.y,z));
                if(!(p.z>.1f && p.x>0 && p.x<Screen.width))continue;
                float y=Screen.height-p.y;
                if(!(y>44 && y<bottom))continue;
                var b=camera.WorldToScreenPoint(new Vector3(v.x+1f,v.y,z));
                float cell=(b-p).magnitude;
                if(!(cell>=2.5f))continue;
                float dx=p.x-Screen.width*.5f,dy=y-Screen.height*.5f;
                float score=dx*dx+dy*dy;
                if(s.City==previous)score*=.8f;
                if(!(score<best))continue;
                best=score;
                target=new Contest{City=s.City,Attacker=s.Side,Defender=s.Against,Phase=s.Phase,
                    X=p.x,Y=y,Cell=cell,Progress=s.Progress};
            }
            return best<float.PositiveInfinity;
        }

        internal static ColorAsset Heraldry(Kingdom realm)
        {
            var colors=AssetManager.kingdom_colors_library?.list;
            if (realm.isCiv() && (colors==null || (uint)realm.data.color_id>=(uint)colors.Count))
                return realm.asset.default_kingdom_color;
            return realm.getColor();
        }

        static Color32 ColorOf(Kingdom realm)
        {
            var palette=Heraldry(realm);
            return palette==null ? new Color32(157,61,38,255) : palette.getColorMain32();
        }

        internal void Draw(Camera camera,CK3Terrain3DRenderer terrain,City city,Claim claim,
            float minX,float maxX,float minY,float maxY)
        {
            if (!active) return;
            int x0=int.MaxValue,x1=-1,y0=int.MaxValue,y1=-1;
            ulong shape=0;
            for (int i=0;i<city.zones.Count;i++)
            {
                var zone=city.zones[i];
                if (zone==null || zone.city!=city) continue;
                x0=Math.Min(x0,zone.x);x1=Math.Max(x1,zone.x);
                y0=Math.Min(y0,zone.y);y1=Math.Max(y1,zone.y);
                // Commutative since some systems reorder the city zone list.
                ulong id=unchecked((ulong)(zone.id+1)*11400714819323198485UL);
                shape=unchecked(shape+(id^(id>>23))*14029467366897019727UL);
            }
            if (x0>x1 || y0>y1 || x0*8>maxX || (x1+1)*8<minX || y0*8>maxY || (y1+1)*8<minY) return;
            Surface s=null;
            for (int i=0;i<visible.Count;i++)
                if (visible[i].City==city.id) { s=visible[i];break; }
            bool fresh=s==null;
            if (fresh)
            {
                s=spare.Count==0 ? new Surface() : spare.Pop();
                s.City=city.id;
                visible.Add(s);
            }
            else if (s.Frame==frame) return;
            bool changed=fresh || s.Side!=claim.To.id || s.Phase!=claim.Phase;
            if (fresh || s.Side!=claim.To.id) s.Direction=Approach(city,claim.To);
            if (fresh || s.Side!=claim.To.id || s.Shape!=shape || s.Terrain!=paper.TerrainVersion)
            {
                Project(s,city,x0,y0,x1-x0+1,y1-y0+1);
                s.Shape=shape;
                s.Terrain=paper.TerrainVersion;
            }
            s.Frame=frame;
            s.Phase=claim.Phase;
            s.Side=claim.To.id;
            s.Against=claim.From.id;
            s.Center=city.city_center;
            s.Progress=changed ? claim.Progress :
                ResidentOccupationInk.Approach(s.Progress,claim.Progress,Time.unscaledDeltaTime);
            if (s.Ink.Count==0) { s.HidePaper();return; }
            if (s.GroundDirty) Ground(s,terrain);
            if (s.Ink.Paint(claim.Phase,ColorOf(claim.From),ColorOf(claim.To),s.Progress,stroke))
            {
                s.Texture.SetPixels32(s.Ink.Pixels);
                s.Texture.Apply(true,false);
                Uploads++;
            }
            props.Clear();
            props.SetTexture(MainTex,s.Texture);
            if (onPaper) s.OnPaper(material,props,offset,scale);
            else
            {
                s.HidePaper();
                Graphics.DrawMesh(s.Mesh,transform,material,TabletopStageManager.TabletopLayer,camera,0,props,false,false);
            }
            Draws++;
        }
    }
}
