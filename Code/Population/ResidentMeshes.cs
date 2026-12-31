using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        // Sprite geometry and pivots are immutable for a given native animation
        // frame. Keep the original UVs (including non-rectangular sprites).
        internal sealed class Stamp
        {
            internal Sprite Image;
            internal Vector2[] Vertices;
            internal Vector2[] UV;
            internal ushort[] Triangles;
            internal Surface Page;
        }

        // Use one interleaved stream. Every texture page receives at most
        // one vertex upload and one index upload per frame. Sprite geometry
        // comes from the game, so sprites need not be rectangular.
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct StreetVertex
        {
            internal Vector3 Position;
            internal Color32 Color;
            internal Vector2 UV;
        }

        internal sealed class Surface
        {
            static readonly VertexAttributeDescriptor[] layout = {
                new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2)
            };
            static readonly Color32 white = new Color32(255,255,255,255);
            StreetVertex[] vertices = new StreetVertex[1024];
            ushort[] indices = new ushort[1536];
            internal int Size;
            int used, lastSize, lastIndices;
            internal readonly Mesh Geometry;
            internal readonly MeshRenderer Renderer;
            internal int LastFrame = -1;
            internal bool Shown;

            internal Surface(Texture2D texture, Transform parent)
            {
                var go = new GameObject("CK3 residents");
                go.transform.SetParent(parent,false);
                go.layer = parent.gameObject.layer;
                Geometry = new Mesh { name = "CK3 street sprites" };
                Geometry.MarkDynamic();
                go.AddComponent<MeshFilter>().sharedMesh = Geometry;
                Renderer = go.AddComponent<MeshRenderer>();
                Renderer.enabled = false;
                Renderer.sharedMaterial = LibraryMaterials.instance.mat_world_object;
                Renderer.sortingLayerID = SortingLayer.NameToID("Objects");
                Renderer.shadowCastingMode = ShadowCastingMode.Off;
                Renderer.receiveShadows = false;
                Renderer.lightProbeUsage = LightProbeUsage.Off;
                Renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                var properties = new MaterialPropertyBlock();
                properties.SetTexture("_MainTex",texture);
                Renderer.SetPropertyBlock(properties);
            }

            internal void Add(Stamp stamp, Trip trip, int frame, float depth)
            {
                if (LastFrame != frame)
                {
                    LastFrame = frame;
                    Size = used = 0;
                    drawing.Add(this);
                }
                var pos = trip.Position;
                // Pose already validated age against the current resident.
                float sy = trip.Young ? .08f : .1f;
                float sx = -trip.Facing * sy;
                int start = Size;
                var shape = stamp.Vertices;
                var coords = stamp.UV;
                if (start + shape.Length > vertices.Length)
                    System.Array.Resize(ref vertices,System.Math.Max(vertices.Length * 2, start + shape.Length));
                for (int j = 0; j < shape.Length; j++)
                {
                    var v = shape[j];
                    ref var point = ref vertices[Size++];
                    point.Position = new Vector3(pos.x + sx*v.x, pos.y + sy*v.y, depth);
                    point.UV = coords[j];
                    point.Color = white;
                }
                var index = stamp.Triangles;
                if (used + index.Length > indices.Length)
                    System.Array.Resize(ref indices,System.Math.Max(indices.Length * 2, used + index.Length));
                int b = sx > 0 ? 1 : 2, c = 3 - b;
                for (int j = 0; j < index.Length; j += 3)
                {
                    indices[used++] = (ushort)(start + index[j]);
                    indices[used++] = (ushort)(start + index[j + b]);
                    indices[used++] = (ushort)(start + index[j + c]);
                }
            }

            internal void Upload()
            {
                // Keep GPU storage across small changes in the set of visible
                // walkers. The drawable range and bounds still change every frame.
                if (lastSize < Size)
                {
                    lastSize = Mathf.Min(65000,Mathf.NextPowerOfTwo(Size));
                    Geometry.SetVertexBufferParams(lastSize,layout);
                }
                if (lastIndices < used)
                {
                    lastIndices = Mathf.NextPowerOfTwo(used);
                    Geometry.SetIndexBufferParams(lastIndices,IndexFormat.UInt16);
                }
                Geometry.SetVertexBufferData(vertices,0,0,Size);
                Geometry.SetIndexBufferData(indices,0,0,used);
                Geometry.SetSubMesh(0,new SubMeshDescriptor(0,used));
                // SetSubMesh computes its bounds from the active indices.
                // RecalculateBounds would include unused buffer capacity.
                Geometry.bounds = Geometry.GetSubMesh(0).bounds;
                if (Shown) return;
                Renderer.enabled = true;
                Shown = true;
                shown.Add(this);
            }
        }

        static readonly Dictionary<Sprite,Stamp> geometry = new Dictionary<Sprite,Stamp>();
        static readonly Dictionary<Texture2D,Surface> surfaces = new Dictionary<Texture2D,Surface>();
        static readonly List<Surface> drawing = new List<Surface>();
        static readonly List<Surface> shown = new List<Surface>();

        internal static int DrawPages { get { return shown.Count; } }
        internal static int BatchVertices
        {
            get
            {
                int n = 0;
                for (int i = 0; i < shown.Count; i++) n += shown[i].Size;
                return n;
            }
        }

        static void ClearMeshes()
        {
            foreach (var page in surfaces.Values)
            {
                if (page.Renderer != null) Object.Destroy(page.Renderer.gameObject);
                Object.Destroy(page.Geometry);
            }
            geometry.Clear();
            surfaces.Clear();
            drawing.Clear();
            shown.Clear();
        }

        internal static void EndDraw(bool force = false)
        {
            int frame = Time.frameCount;
            for (int i = shown.Count - 1; i >= 0; i--)
            {
                var batch = shown[i];
                if (!force && batch.LastFrame == frame) continue;
                if (batch.Renderer != null) batch.Renderer.enabled = false;
                batch.Shown = false;
                shown.RemoveAt(i);
            }
        }

        static bool BatchSprites(QuantumSpriteAsset asset, int frame)
        {
            if (LibraryMaterials.instance == null || LibraryMaterials.instance.mat_world_object == null ||
                !TabletopConfig.Enabled) return false;
            bool lifted = CK3Terrain3DRenderer.FastElevationActive;
            var elevations = CK3Terrain3DRenderer.FastUnitLandUp;
            var surface=CK3Terrain3DRenderer.SpriteSurface;
            int width = CK3Terrain3DRenderer.FastLutW, height = CK3Terrain3DRenderer.FastLutH;
            float heightScale = CK3Terrain3DRenderer.FastHeightMul;
            float plane = TabletopStageManager.MapPlaneZ - .34f -
                .30f * Mathf.Clamp01(1f - CK3Terrain3DRenderer.FastFlatMapLerp);
            drawing.Clear();
            for (int i = 0; i < visible.Count; i++)
            {
                var trip = visible[i];
                trip.Seen = frame;
                // Most animation frames span several simulation ticks. Reuse
                // the resolved page until the native sprite object changes.
                var stamp = trip.LastStamp;
                if (stamp == null || !ReferenceEquals(stamp.Image,trip.Frame))
                {
                    if (!geometry.TryGetValue(trip.Frame,out stamp))
                    {
                        var sprite = trip.Frame;
                        var texture = sprite.texture;
                        if (texture == null) return false;
                        Surface page;
                        if (!surfaces.TryGetValue(texture,out page))
                        {
                            if (surfaces.Count >= 96) return false;
                            page = new Surface(texture,asset.group_system.transform);
                            surfaces.Add(texture,page);
                        }
                        stamp = new Stamp { Image = sprite, Vertices = sprite.vertices, UV = sprite.uv,
                            Triangles = sprite.triangles, Page = page };
                        geometry.Add(sprite,stamp);
                    }
                    trip.LastStamp = stamp;
                }
                float z = -.04f;
                if (lifted && elevations != null && width > 0 && height > 0)
                {
                    int x = Mathf.Clamp((int)trip.Position.x,0,width-1);
                    int y = Mathf.Clamp((int)trip.Position.y,0,height-1);
                    z = plane - Mathf.Max(0,elevations[y * width + x]) * heightScale;
                    if(surface!=null)
                    {
                        var p=trip.Position;
                        float up=surface.Top(p.x-.66f,p.y-.15f,p.x+.66f,p.y+1.28f);
                        z=Mathf.Min(z,TabletopStageManager.MapPlaneZ-.14f-up*heightScale);
                    }
                }
                if ((stamp.Page.LastFrame == frame ? stamp.Page.Size : 0) + stamp.Vertices.Length > 65000)
                    return false;
                stamp.Page.Add(stamp,trip,frame,z);
            }
            for (int i = 0; i < drawing.Count; i++) drawing[i].Upload();
            return true;
        }
    }

    [HarmonyPatch(typeof(QuantumSpriteManager), "updateSystems")]
    internal static class EndStreetDraw
    {
        static void Postfix() { ResidentWorld.EndDraw(); }
    }

    [HarmonyPatch(typeof(QuantumSpriteManager), nameof(QuantumSpriteManager.hideAll))]
    internal static class HideStreetDraw
    {
        static void Postfix() { ResidentWorld.EndDraw(true); }
    }
}
