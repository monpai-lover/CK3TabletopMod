using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using NeoModLoader.api;
using UnityEngine;

namespace CK3TabletopMod
{
    /// <summary>
    /// NeoModLoader entry point for the CK3 3D Antique Tabletop mod.
    /// </summary>
    public class Main : BasicMod<Main>
    {
        public const string ModGuid = "CK3_TABLETOP_MOD";
        public static string ModFolderPath { get; private set; }

        private Harmony _harmony;

        protected override void OnModLoad()
        {
            ModFolderPath = GetDeclaration().FolderPath;
            LogInfo("Loading CK3 3D Antique Tabletop Mod from: " + ModFolderPath);

            TabletopConfig.Initialize(ModFolderPath);
            XiaSpecies.Register();
            CK3Cavalry.RegisterStud();
            ApplyHarmonyPatches();

            GameObject host = new GameObject("CK3TabletopMod_RuntimeHost");
            DontDestroyOnLoad(host);

            TabletopStageManager stage = host.AddComponent<TabletopStageManager>();
            stage.Initialize(ModFolderPath);

            host.AddComponent<ResidentPacing>();
            host.AddComponent<MapModeBridge>();
            host.AddComponent<CK3StudPowers>();
            if (XiaSpecies.OwnArt) host.AddComponent<CK3XiaPower>();
            host.AddComponent<CK3EraAtmosphereController>();
            host.AddComponent<CK3InstitutionRuntime>();
            host.AddComponent<CK3InstitutionPanelUI>();
            host.AddComponent<PaperMapRenderer>();
            host.AddComponent<CK3Terrain3DRenderer>();
            host.AddComponent<CK3Props3DRenderer>();
            host.AddComponent<CK3Ship3DRenderer>();
            host.AddComponent<CK3Warfare3DRenderer>();
            host.AddComponent<CK3LordPlayRuntime>();
            host.AddComponent<CK3LordPlayUI>();
            host.AddComponent<CK3UprisingAlertUI>();
            host.AddComponent<CK3MapPickerUI>();
            host.AddComponent<CK3WanguoModalShell>();
            host.AddComponent<CK3MapReplayBarUI>();
            host.AddComponent<CK3NativeRenderer>();
            host.AddComponent<CK3NativeUI>();
            host.AddComponent<CK3MapNameRenderer>();
            host.AddComponent<VanillaTabToggleController>();
            host.AddComponent<TabletopCameraController>();
            host.AddComponent<TabletopControlUI>();

            // If world is already initialized (e.g. late load), align immediately
            if (World.world != null && MapBox.width > 0 && MapBox.height > 0 && TabletopCameraController.Instance != null)
            {
                TabletopCameraController.Instance.OnWorldReady(preserveCameraPosition: true);
            }

            LogInfo("CK3 3D Antique Tabletop Mod (Phase 2) loaded. Hotkeys: F7=Toggle 3D, F8=Panel, F9=Theme, Tab=Toggle WorldBox Toolbar, Shift+F1/F2/F3=Camera Presets, Alt+Drag/Q/E=Orbit, Alt+R=Reset.");
        }

        private void ApplyHarmonyPatches()
        {
            _harmony = new Harmony(ModGuid);
            Type[] allTypes = Assembly.GetExecutingAssembly().GetTypes();
            List<Type> patchTypes = allTypes
                .Where(t => t.GetCustomAttributes(typeof(HarmonyPatch), false).Length > 0)
                .OrderBy(t => t.FullName)
                .ToList();

            int patchedCount = 0;
            for (int i = 0; i < patchTypes.Count; i++)
            {
                Type type = patchTypes[i];
                try
                {
                    List<MethodInfo> methods = _harmony.CreateClassProcessor(type).Patch();
                    int count = methods != null ? methods.Count : 0;
                    patchedCount += count;
                    LogInfo("Harmony patch OK: " + type.FullName + " (" + count + ")");
                }
                catch (Exception ex)
                {
                    LogError("Harmony patch FAILED: " + type.FullName + " -> " + ex);
                    throw;
                }
            }

            LogInfo("Total Harmony methods patched: " + patchedCount);
        }

        private void OnDestroy()
        {
            if (_harmony != null)
            {
                CK3Cavalry.OnUnload();
                ResidentPacing.Release();
                ResidentDispatch.Clear();
                _harmony.UnpatchSelf();
                _harmony = null;
            }
        }
    }
}
