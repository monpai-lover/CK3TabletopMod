using HarmonyLib;

namespace CK3TabletopMod
{
    /// <summary>
    /// Harmony hooks for world creation, save loading, and world clearing
    /// so the 3D antique tabletop automatically rebuilds and aligns to any map.
    /// </summary>
    public static class WorldLifecyclePatches
    {
        [HarmonyPatch(typeof(MapBox), nameof(MapBox.clearWorld))]
        public static class Patch_MapBox_ClearWorld
        {
            public static void Postfix()
            {
                CK3InstitutionSystem.OnWorldCleared();
                CK3LordPlaySystem.OnWorldCleared();
                if (CK3Ship3DRenderer.Instance != null) CK3Ship3DRenderer.Instance.OnWorldCleared();
                if (CK3Warfare3DRenderer.Instance != null) CK3Warfare3DRenderer.Instance.OnWorldCleared();
                if (TabletopCameraController.Instance != null)
                {
                    TabletopCameraController.Instance.OnWorldCleared();
                }
            }
        }

        [HarmonyPatch(typeof(MapBox), nameof(MapBox.finishMakingWorld))]
        public static class Patch_MapBox_FinishMakingWorld
        {
            public static void Postfix()
            {
                if (TabletopCameraController.Instance != null)
                {
                    TabletopCameraController.Instance.OnWorldReady(preserveCameraPosition: false);
                }
            }
        }

        /// <summary>
        /// Primary final hook (per recon #4): runs last for BOTH new world generation
        /// and SaveManager.loadData after saved camera pos & zoom are restored.
        /// </summary>
        [HarmonyPatch(typeof(MapBox), nameof(MapBox.finishingUpLoading))]
        public static class Patch_MapBox_FinishingUpLoading
        {
            public static void Postfix()
            {
                CK3InstitutionSystem.OnWorldReady();
                CK3LordPlaySystem.OnWorldReady();
                ResidentWorld.BeginLife();
                ResidentWorld.PrepareStreets();
                if (TabletopCameraController.Instance != null)
                {
                    TabletopCameraController.Instance.OnWorldReady(preserveCameraPosition: true);
                }
            }
        }
    }
}
