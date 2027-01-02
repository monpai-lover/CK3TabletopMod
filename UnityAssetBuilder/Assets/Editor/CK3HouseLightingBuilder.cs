using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace CK3TabletopBuilder.Editor
{
    // Rebuild only the lighting shaders. This works with the released tabletop
    // bundle and does not need the source models or any third-party textures.
    public static class CK3HouseLightingBuilder
    {
        const string Root = "Assets/CK3Tabletop/Shaders/";
        const string Output = "Build/HouseLighting";
        const string Bundle = "ck3houselighting.bundle";

        [MenuItem("CK3 Tabletop/Build house lighting")]
        public static void Build()
        {
            string[] files = {
                Root + "CK3Building3DBuiltin.shader",
                Root + "CK3WorldTerrain3D.shader",
                Root + "CK3HouseHeight.shader",
                Root + "CK3TerrainHeight.shader",
                Root + "CK3Cliff3DBuiltin.shader",
                Root + "CK3Tree3DBuiltin.shader"
            };
            // No scene in this project uses the procedural instancing variants.
            // Keep them in the Windows player bundle even in a fresh checkout.
            var settings = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset")[0]);
            var instancing = settings.FindProperty("m_InstancingStripping");
            int previous = instancing.intValue;
            try
            {
                instancing.intValue = 2; // Keep All in Unity 2022.3
                settings.ApplyModifiedPropertiesWithoutUndo();
                Directory.CreateDirectory(Output);
                var map = new AssetBundleBuild { assetBundleName = Bundle, assetNames = files };
                var options = BuildAssetBundleOptions.ChunkBasedCompression |
                              BuildAssetBundleOptions.ForceRebuildAssetBundle | BuildAssetBundleOptions.StrictMode;
                var manifest = BuildPipeline.BuildAssetBundles(Output, new[] { map }, options, BuildTarget.StandaloneWindows64);
                if (manifest == null) throw new InvalidOperationException("House lighting shader build failed");
                foreach (string file in files)
                {
                    var shader = AssetDatabase.LoadAssetAtPath<Shader>(file);
                    if (shader == null || ShaderUtil.ShaderHasError(shader))
                        throw new InvalidOperationException("Check compiler output for " + file);
                }
                Debug.Log("[HouseLighting] Built " + Path.GetFullPath(Path.Combine(Output, Bundle)));
            }
            finally
            {
                instancing.intValue = previous;
                settings.ApplyModifiedPropertiesWithoutUndo();
            }
        }
    }
}
