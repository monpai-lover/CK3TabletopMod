using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace CK3TabletopMod
{
    // A directional height map of the displaced WorldBox mesh. Light space
    // stays fixed when the player moves the camera. No tile or actor scan.
    internal sealed class CK3TerrainLighting
    {
        internal const string CasterName = "Hidden/CK3TerrainHeight";
        static readonly int Ray = Shader.PropertyToID("_CK3TerrainRay");
        static readonly int Area = Shader.PropertyToID("_CK3TerrainArea");
        static readonly int Grid = Shader.PropertyToID("_CK3RidgeGrid");
        static readonly int Heights = Shader.PropertyToID("_CK3RidgeHeights");
        static readonly int Ground = Shader.PropertyToID("_CK3GroundShade");

        Mesh source;
        Texture terrain;
        Material depth;
        CommandBuffer buffer;
        RenderTexture peaks, ground;
        Vector4 ray, area, curve;
        int version;
        bool valid, published, failed;

        internal void Sync(Shader shader, Mesh mesh, Texture data, int revision, int width, int height,
            Vector4 sun, float elevation, float seaLevel, float power, float seaDepth, float zoomStage, float flat)
        {
            if (failed || shader == null || mesh == null || data == null || width <= 0 || height <= 0 ||
                sun.z >= -0.01f || flat > 0.001f)
            {
                Hide();
                return;
            }

            // Finish fading before the paper transition starts deforming the
            // terrain. The atlas never has to be redrawn just to zoom.
            float weight = elevation <= 0.001f ? 0f :
                Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(0.44f, 0.72f, zoomStage));
            Vector4 nextRay = new Vector4(sun.x / sun.z, sun.y / sun.z, TabletopStageManager.MapPlaneZ, weight);
            Vector4 nextCurve = new Vector4(elevation, seaLevel, power, seaDepth);
            bool changed = mesh != source || data != terrain || revision != version || !curve.Equals(nextCurve) ||
                width != area.x || height != area.y || nextRay.x != ray.x || nextRay.y != ray.y ||
                nextRay.z != ray.z || (weight > 0 && (!valid || depth == null || depth.shader != shader ||
                peaks == null || !peaks.IsCreated() || ground == null || !ground.IsCreated()));
            if (!changed && published && ray.w == weight) return;

            try
            {
                if (changed)
                {
                    valid = false;
                    float margin = Mathf.Ceil(elevation * Mathf.Max(Mathf.Abs(nextRay.x), Mathf.Abs(nextRay.y))) + 2f;
                    area = new Vector4(width, height, 1f / (width + 2f * margin), 1f / (height + 2f * margin));
                }
                if (weight > 0 && !valid)
                {
                    EnsureTarget(shader, width, height);
                    depth.SetTexture("_TerrainDataTex", data);
                    depth.SetFloat("_SeaLevel", seaLevel);
                    depth.SetFloat("_ElevationScale", elevation);
                    depth.SetFloat("_LandHeightPower", power);
                    depth.SetFloat("_SeaDepthScale", seaDepth);
                    depth.SetFloat("_WaterFlatten", 1f);
                    depth.SetVector(Area, area);
                    // Bake full visibility even when first opened during a
                    // transition. Apply the zoom weight only when displaying.
                    depth.SetVector(Ray, new Vector4(nextRay.x, nextRay.y, nextRay.z, 1f));
                    depth.SetTexture(Heights, peaks);
                    depth.SetVector(Grid, GridSize());
                    buffer.Clear();
                    buffer.SetRenderTarget(peaks);
                    buffer.ClearRenderTarget(false, true, Color.clear);
                    buffer.DrawMesh(mesh, Matrix4x4.identity, depth, 0, 0);
                    buffer.SetRenderTarget(ground);
                    buffer.DrawMesh(mesh, Matrix4x4.identity, depth, 0, 1);
                    buffer.GenerateMips(ground);
                    Graphics.ExecuteCommandBuffer(buffer);
                    buffer.Clear();
                    valid = true;
                }
                if (valid && weight > 0)
                {
                    Shader.SetGlobalTexture(Heights, peaks);
                    Shader.SetGlobalTexture(Ground, ground);
                    Shader.SetGlobalVector(Grid, GridSize());
                }
                Shader.SetGlobalVector(Area, area);
                Shader.SetGlobalVector(Ray, nextRay);
                published = true;
                ray = nextRay;
                source = mesh;
                terrain = data;
                version = revision;
                curve = nextCurve;
            }
            catch (Exception ex)
            {
                Release();
                failed = true;
                Debug.LogWarning("[CK3TabletopMod] Terrain projection disabled. " + ex.Message);
            }
        }

        Vector4 GridSize() => new Vector4(peaks.width, peaks.height,
            1f / (area.z * peaks.width), 1f / (area.w * peaks.height));

        void EnsureTarget(Shader shader, int width, int height)
        {
            int x = Mathf.Clamp(width * 2, 256, 2048);
            int y = Mathf.Clamp(height * 2, 256, 2048);
            if (depth != null && depth.shader != shader)
            {
                UnityEngine.Object.Destroy(depth);
                depth = null;
            }
            if (depth == null) depth = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            if (buffer == null) buffer = new CommandBuffer { name = "CK3 ridge heights" };
            if (peaks != null && peaks.width == x && peaks.height == y && peaks.IsCreated() &&
                ground != null && ground.IsCreated()) return;
            DropTarget();
            var format = SystemInfo.SupportsBlendingOnRenderTextureFormat(RenderTextureFormat.RHalf)
                ? RenderTextureFormat.RHalf : RenderTextureFormat.RFloat;
            peaks = new RenderTexture(x, y, 0, format, RenderTextureReadWrite.Linear)
            {
                name = "CK3 ridge heights", hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Point,
                useMipMap = false, autoGenerateMips = false
            };
            if (!peaks.Create()) throw new InvalidOperationException("Cannot create ridge height texture");
            ground = new RenderTexture(x / 2, y / 2, 0, RenderTextureFormat.R8, RenderTextureReadWrite.Linear)
            {
                name = "CK3 terrain shade", hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear,
                useMipMap = true, autoGenerateMips = false
            };
            if (!ground.Create()) throw new InvalidOperationException("Cannot create terrain visibility texture");
        }

        void DropTarget()
        {
            if (ground != null)
            {
                Shader.SetGlobalTexture(Ground, null);
                ground.Release();
                UnityEngine.Object.Destroy(ground);
                ground = null;
            }
            if (peaks == null) return;
            Shader.SetGlobalTexture(Heights, null);
            peaks.Release();
            UnityEngine.Object.Destroy(peaks);
            peaks = null;
        }

        internal void Hide()
        {
            if (!published) return;
            Shader.SetGlobalVector(Ray, Vector4.zero);
            Shader.SetGlobalVector(Area, Vector4.zero);
            published = false;
        }

        internal void Release()
        {
            Hide();
            DropTarget();
            buffer?.Release();
            buffer = null;
            if (depth != null) UnityEngine.Object.Destroy(depth);
            depth = null;
            source = null;
            terrain = null;
            valid = false;
        }
    }
}
