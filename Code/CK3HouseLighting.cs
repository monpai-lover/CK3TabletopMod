using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace CK3TabletopMod
{
    // A local directional height map for the built-in, unlit WorldBox camera.
    // Reuse the visible building batches, including LOD, flattening, and rider
    // cutaways. No extra camera, Unity light, scene traversal or CPU readback.
    internal sealed class CK3HouseLighting
    {
        internal const float FadeEnd = 84f;
        const int Resolution = 1024;
        const string HeightShader = "Hidden/CK3HouseHeight";
        const string TerrainShader = "Custom/CK3WorldTerrain3D";
        const string BuildingShader = "Custom/CK3Building3DBuiltin";
        static readonly int Region = Shader.PropertyToID("_CK3HouseRegion");
        static readonly int Sun = Shader.PropertyToID("_CK3HouseSun");
        static readonly int Height = Shader.PropertyToID("_CK3HouseHeight");
        static readonly int HouseSurface = Shader.PropertyToID("_HouseWindows");

        RenderTexture map;
        Material caster;
        CommandBuffer commands;
        Vector4 region, light;
        float lastFlatten;
        bool lastLod, lastCutaway, cached, hasCasters, visible, failed;
        internal bool Recording { get; private set; }

        internal static Shader Load(string root, Dictionary<string, Shader> shaders)
        {
            string file = Path.Combine(root, "Data", "CK3HouseLighting.bundle");
            if (!File.Exists(file) || !SystemInfo.supportsInstancing ||
                !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RFloat)) return null;
            AssetBundle bundle = null;
            try
            {
                bundle = AssetBundle.LoadFromFile(file);
                if (bundle == null) throw new InvalidDataException("Could not open house lighting bundle");
                Shader terrain = null, building = null, height = null;
                Shader ridge = null, tree = null, cliff = null;
                foreach (var shader in bundle.LoadAllAssets<Shader>())
                {
                    if (shader == null || !shader.isSupported) continue;
                    if (shader.name == TerrainShader) terrain = shader;
                    if (shader.name == BuildingShader) building = shader;
                    if (shader.name == HeightShader) height = shader;
                    if (shader.name == CK3TerrainLighting.CasterName) ridge = shader;
                    if (shader.name == "Custom/CK3Tree3DBuiltin") tree = shader;
                    if (shader.name == "Custom/CK3Cliff3DBuiltin") cliff = shader;
                }
                if (terrain == null || building == null || height == null)
                    throw new InvalidDataException("Missing or unsupported house lighting shader");
                shaders[TerrainShader] = terrain;
                shaders[BuildingShader] = building;
                // The previous, house-only lighting package is still usable.
                if (ridge != null && tree != null && cliff != null)
                {
                    shaders[ridge.name] = ridge;
                    shaders[tree.name] = tree;
                    shaders[cliff.name] = cliff;
                }
                return height;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[CK3TabletopMod] Original building lighting retained. " + e.Message);
                return null;
            }
            finally
            {
                if (bundle != null) bundle.Unload(false);
            }
        }

        internal void Hide()
        {
            if (visible) Shader.SetGlobalVector(Sun, Vector4.zero);
            visible = false;
            Recording = false;
        }

        internal bool Begin(Vector2 focus, float zoom, float aspect, Vector4 sun, bool lod,
            float flatten, bool dirty, bool cutaway)
        {
            var shader = TabletopStageManager.Instance?.HouseHeightShader;
            if (failed || shader == null || sun.z >= -0.001f || flatten <= 0.001f) return false;
            try
            {
                if (caster == null || caster.shader != shader || map == null || !map.IsCreated())
                {
                    Release();
                    caster = new Material(shader) { enableInstancing = true, hideFlags = HideFlags.HideAndDontSave };
                    commands = new CommandBuffer { name = "CK3 building silhouettes" };
                    map = new RenderTexture(Resolution, Resolution, 0, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear)
                    {
                        name = "CK3 building heights", hideFlags = HideFlags.HideAndDontSave,
                        wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Point,
                        useMipMap = false, autoGenerateMips = false
                    };
                    if (!map.Create()) throw new InvalidOperationException("Cannot allocate building height map");
                }

                // Discrete world-space scales keep the samples still during
                // camera rotation. Recenter in whole blocks of 64 texels.
                float width = zoom * Mathf.Max(1.5f, aspect) * 3.2f;
                float span = width <= 64 ? 64 : width <= 96 ? 96 : width <= 144 ? 144 :
                    width <= 224 ? 224 : width <= 320 ? 320 : 448;
                float cell = span / Resolution;
                float step = cell * 64f;
                Vector4 next = new Vector4(Mathf.Round(focus.x / step) * step,
                    Mathf.Round(focus.y / step) * step, 1f / span, Resolution);
                Vector4 ray = new Vector4(sun.x / sun.z, sun.y / sun.z, cell,
                    Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(40f, FadeEnd, zoom)) * flatten);

                bool reuse = cached && !cutaway && !lastCutaway && !dirty && lastLod == lod &&
                    lastFlatten == flatten && next.Equals(region) && ray.x == light.x && ray.y == light.y;
                light = ray;
                if (reuse)
                {
                    Publish();
                    return false;
                }

                region = next;
                lastLod = lod;
                lastFlatten = flatten;
                lastCutaway = cutaway;
                hasCasters = cached = false;
                commands.Clear();
                commands.SetRenderTarget(map);
                commands.ClearRenderTarget(false, true, new Color(-128f, 0, 0, 0));
                caster.SetVector(Region, region);
                caster.SetVector(Sun, light);
                Recording = true;
                return true;
            }
            catch (Exception e) { Fail(e); return false; }
        }

        internal void Record(Mesh mesh, int submesh, Material material, Matrix4x4[] matrices,
            int count, MaterialPropertyBlock properties)
        {
            // Skip non-building submeshes such as the animated bonfire flame.
            if (!material.HasProperty(HouseSurface)) return;
            try
            {
                commands.DrawMeshInstanced(mesh, submesh, caster, 0, matrices, count, properties);
                hasCasters = true;
            }
            catch (Exception e) { Fail(e); }
        }

        internal void Finish()
        {
            if (!Recording) return;
            Recording = false;
            try
            {
                if (hasCasters) Graphics.ExecuteCommandBuffer(commands);
                commands.Clear();
                cached = true;
                Publish();
            }
            catch (Exception e) { Fail(e); }
        }

        void Publish()
        {
            if (!hasCasters) return;
            Shader.SetGlobalTexture(Height, map);
            Shader.SetGlobalVector(Region, region);
            Shader.SetGlobalVector(Sun, light);
            visible = true;
        }

        void Fail(Exception e)
        {
            failed = true;
            Release();
            Debug.LogWarning("[CK3TabletopMod] Building projection disabled. " + e.Message);
        }

        internal void Release()
        {
            Hide();
            cached = hasCasters = false;
            commands?.Release();
            commands = null;
            if (caster != null) UnityEngine.Object.Destroy(caster);
            caster = null;
            if (map != null)
            {
                Shader.SetGlobalTexture(Height, null);
                map.Release();
                UnityEngine.Object.Destroy(map);
            }
            map = null;
        }
    }
}
