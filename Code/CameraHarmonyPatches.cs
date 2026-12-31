using System;
using HarmonyLib;
using UnityEngine;

namespace CK3TabletopMod
{
    /// <summary>
    /// Harmony patches implementing the WorldBox 3D Tabletop integration contract:
    /// - Pixel-accurate 3D ray -> Z=0 map plane intersection (PlayerControl, Toolbox)
    /// - MoveCamera 3D perspective decoupling, drag, velocity, bounds, WASD yaw, zoom range
    /// - ZoneCamera trapezoid-aware visible chunk bounds (zero corner culling)
    /// - LibraryMaterials.updateNight background color override
    /// - EffectsCamera + CanvasForRenderedRawImage perspective synchronization
    /// - NameplateText behind-camera projection guard
    /// - Single-camera positive-Z / outlier-Z sprite flattening (Actors, Stockpile Buildings, QuantumSprites)
    /// </summary>
    public static class CameraHarmonyPatches
    {
        // =====================================================================
        // 1. Pixel-accurate 3D Ray -> Terrain Heightfield / Z=0 Map Plane Mouse Position
        // =====================================================================
        [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.getMousePos))]
        public static class Patch_PlayerControl_GetMousePos
        {
            public static bool Prefix(ref Vector2 __result)
            {
                TabletopCameraController ctrl = TabletopCameraController.Instance;
                if (ctrl == null || !ctrl.IsPerspectiveActive) return true;

                Camera cam = World.world != null ? World.world.camera : null;
                if (cam == null || cam.orthographic) return true;

                Vector3 worldHit;
                CK3Terrain3DRenderer t3d = CK3Terrain3DRenderer.Instance;
                bool hit = (t3d != null && t3d.IsElevationActive)
                    ? TabletopMath.TryScreenPointToTerrainSurface(cam, Input.mousePosition, t3d.SampleEntityZ, t3d.CurrentMaxPeakLift, out worldHit, TabletopStageManager.MapPlaneZ)
                    : TabletopMath.TryScreenPointToMapPlane(cam, Input.mousePosition, out worldHit, TabletopStageManager.MapPlaneZ);

                if (hit)
                {
                    __result = new Vector2(worldHit.x, worldHit.y);
                    return false;
                }

                __result = ctrl.LogicalFocusXY;
                return false;
            }
        }

        [HarmonyPatch(typeof(Toolbox), nameof(Toolbox.getNearestTileToCursor))]
        public static class Patch_Toolbox_GetNearestTileToCursor
        {
            public static bool Prefix(ref WorldTile __result)
            {
                TabletopCameraController ctrl = TabletopCameraController.Instance;
                if (ctrl == null || !ctrl.IsPerspectiveActive) return true;
                if (World.world == null) return true;

                Vector2 pos = World.world.getMousePos();
                __result = Toolbox.getTileAt(pos.x, pos.y);
                return false;
            }
        }

        // =====================================================================
        // 2. Block WorldBox map clicks/powers when hovering over our IMGUI panel, toolbar toggle, or MapMode bar
        // =====================================================================
        [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.isOverUI))]
        public static class Patch_PlayerControl_IsOverUI
        {
            public static void Postfix(ref bool __result)
            {
                if (!__result && (CK3WanguoModalShell.IsPointerOverUI() ||
                                  CK3MapReplayBarUI.IsPointerOverUI() ||
                                  TabletopControlUI.IsPointerOverControlUI() ||
                                  VanillaTabToggleController.IsPointerOverToggleButton() ||
                                  MapModeBridge.IsPointerOverQuickBar() ||
                                  CK3InstitutionPanelUI.IsPointerOverPanel() ||
                                  CK3LordPlayUI.IsPointerOverUI() ||
                                  CK3NativeUI.IsPointerOverUI()))
                {
                    __result = true;
                }
            }
        }

        // =====================================================================
        // 3. MoveCamera.update() Postfix ensures 3D matrix is active BEFORE
        //    player_control, zone_camera, nameplate_manager, and renderStuff!
        // =====================================================================
        [HarmonyPatch(typeof(MoveCamera), nameof(MoveCamera.update))]
        public static class Patch_MoveCamera_Update
        {
            public static void Postfix()
            {
                TabletopCameraController ctrl = TabletopCameraController.Instance;
                if (ctrl != null)
                {
                    ctrl.SyncCameraPose(immediate: false);
                }
            }
        }

        // =====================================================================
        // 4. Expanded zoom-out range & clip planes on resetZoom / zoomToBounds
        // =====================================================================
        [HarmonyPatch(typeof(MoveCamera), nameof(MoveCamera.resetZoom))]
        public static class Patch_MoveCamera_ResetZoom
        {
            public static void Postfix(MoveCamera __instance)
            {
                TabletopCameraController ctrl = TabletopCameraController.Instance;
                if (ctrl == null) return;
                ctrl.ApplyZoomMaxLimit();
                if (TabletopConfig.Enabled)
                {
                    ctrl.SyncCameraPose(immediate: true);
                }
            }
        }

        [HarmonyPatch(typeof(MoveCamera), nameof(MoveCamera.zoomToBounds))]
        public static class Patch_MoveCamera_ZoomToBounds
        {
            public static void Prefix(MoveCamera __instance)
            {
                TabletopCameraController ctrl = TabletopCameraController.Instance;
                if (ctrl != null && TabletopConfig.Enabled)
                {
                    ctrl.ApplyZoomMaxLimit();
                }
            }
        }

        // =====================================================================
        // 5. Pixel-locked 3D mouse pan drag + Alt-orbit separation
        // =====================================================================
        [HarmonyPatch(typeof(MoveCamera), nameof(MoveCamera.updateMouseCameraDrag))]
        public static class Patch_MoveCamera_UpdateMouseCameraDrag
        {
            public static bool Prefix(MoveCamera __instance)
            {
                TabletopCameraController ctrl = TabletopCameraController.Instance;
                if (ctrl == null || !ctrl.IsPerspectiveActive) return true;
                return !ctrl.HandleMouseCameraDrag3D(__instance);
            }
        }

        // =====================================================================
        // 6. Fix MoveCamera.checkDistanceMoved nearClipPlane span in perspective
        // =====================================================================
        [HarmonyPatch(typeof(MoveCamera), nameof(MoveCamera.checkDistanceMoved))]
        public static class Patch_MoveCamera_CheckDistanceMoved
        {
            public static bool Prefix(MoveCamera __instance, Vector3 pOldPosition)
            {
                TabletopCameraController ctrl = TabletopCameraController.Instance;
                if (ctrl == null || !ctrl.IsPerspectiveActive || __instance.main_camera == null) return true;

                float moved = Vector2.Distance(ctrl.LogicalFocusXY, new Vector2(pOldPosition.x, pOldPosition.y));
                float approxScreenSpan = __instance.main_camera.orthographicSize * 2.0f * Mathf.Max(1.0f, __instance.main_camera.aspect);
                float threshold = approxScreenSpan * 0.007f;

                if (moved > threshold)
                {
                    GodPower selectedPower = World.world.selected_power;
                    if (selectedPower != null && selectedPower.set_used_camera_drag_on_long_move)
                    {
                        World.world.player_control.already_used_camera_drag = true;
                    }
                }
                if (moved > threshold * 1.2f)
                {
                    __instance.setWhooshState(WhooshState.NeedWhoosh);
                }
                return false;
            }
        }

        // =====================================================================
        // 7. Velocity / inertia movement updates logical focus XY cleanly
        // =====================================================================
        [HarmonyPatch(typeof(MoveCamera), nameof(MoveCamera.updateVelocity))]
        public static class Patch_MoveCamera_UpdateVelocity
        {
            public static bool Prefix(MoveCamera __instance)
            {
                TabletopCameraController ctrl = TabletopCameraController.Instance;
                if (ctrl == null || !ctrl.IsPerspectiveActive) return true;

                Vector2 vel = __instance._move_velocity;
                if (vel.x != 0f || vel.y != 0f)
                {
                    float decay = __instance.getDecayFactor();
                    vel *= decay;
                    if (Mathf.Abs(vel.x) < 0.01f) vel.x = 0f;
                    if (Mathf.Abs(vel.y) < 0.01f) vel.y = 0f;
                    __instance._move_velocity = vel;

                    if (!InputHelpers.mouseSupported || !InputHelpers.GetMouseButton(1))
                    {
                        ctrl.LogicalFocusXY = ctrl.LogicalFocusXY + vel;
                        __instance.setWhooshState(WhooshState.NeedWhoosh);
                        ctrl.SyncCameraPose(immediate: false, ignoreExternalTransform: true);
                        if (World.world != null && World.world.nameplate_manager != null)
                        {
                            World.world.nameplate_manager.update();
                        }
                    }
                }
                return false;
            }
        }

        // =====================================================================
        // 8. Camera bounds clamping, centerCamera, focusOn & followFocusUnit
        // =====================================================================
        [HarmonyPatch(typeof(MoveCamera), nameof(MoveCamera.cameraToBounds))]
        public static class Patch_MoveCamera_CameraToBounds
        {
            public static bool Prefix(MoveCamera __instance)
            {
                TabletopCameraController ctrl = TabletopCameraController.Instance;
                if (ctrl == null || !ctrl.IsPerspectiveActive) return true;

                ctrl.LogicalFocusXY = ctrl.LogicalFocusXY;
                ctrl.SyncCameraPose(immediate: true, ignoreExternalTransform: true);
                if (World.world != null && World.world.nameplate_manager != null)
                {
                    World.world.nameplate_manager.update();
                }
                return false;
            }
        }

        [HarmonyPatch(typeof(MapBox), nameof(MapBox.centerCamera))]
        public static class Patch_MapBox_CenterCamera
        {
            public static void Postfix()
            {
                TabletopCameraController ctrl = TabletopCameraController.Instance;
                if (ctrl == null || !TabletopConfig.Enabled) return;
                if (MapBox.width > 0 && MapBox.height > 0)
                {
                    ctrl.LogicalFocusXY = new Vector2(MapBox.width * 0.5f, MapBox.height * 0.5f);
                    ctrl.SyncCameraPose(immediate: true, ignoreExternalTransform: true);
                }
            }
        }

        [HarmonyPatch(typeof(MoveCamera), nameof(MoveCamera.focusOn), new Type[] { typeof(Vector3) })]
        public static class Patch_MoveCamera_FocusOn1
        {
            public static void Postfix(Vector3 pPos)
            {
                TabletopCameraController ctrl = TabletopCameraController.Instance;
                if (ctrl == null || !ctrl.IsPerspectiveActive) return;
                ctrl.LogicalFocusXY = new Vector2(pPos.x, pPos.y);
                ctrl.SyncCameraPose(immediate: true, ignoreExternalTransform: true);
            }
        }

        [HarmonyPatch(typeof(MoveCamera), nameof(MoveCamera.focusOn), new Type[] { typeof(Vector3), typeof(Action), typeof(Action) })]
        public static class Patch_MoveCamera_FocusOn3
        {
            public static void Postfix(Vector3 pPos)
            {
                TabletopCameraController ctrl = TabletopCameraController.Instance;
                if (ctrl == null || !ctrl.IsPerspectiveActive) return;
                ctrl.LogicalFocusXY = new Vector2(pPos.x, pPos.y);
                ctrl.SyncCameraPose(immediate: true, ignoreExternalTransform: true);
            }
        }

        [HarmonyPatch(typeof(MoveCamera), nameof(MoveCamera.followFocusUnit))]
        public static class Patch_MoveCamera_FollowFocusUnit
        {
            public static void Postfix()
            {
                TabletopCameraController ctrl = TabletopCameraController.Instance;
                if (ctrl == null || !ctrl.IsPerspectiveActive) return;
                if (!MoveCamera.hasFocusUnit()) return;
                Actor unit = MoveCamera.getFocusUnit();
                if (unit != null && unit.isAlive() && !MoveCamera.camera_drag_run && InputHelpers.touchCount == 0)
                {
                    Vector2 cur = ctrl.LogicalFocusXY;
                    Vector2 target = unit.current_position;
                    ctrl.LogicalFocusXY = Vector2.Lerp(cur, target, Mathf.Clamp01(Time.deltaTime * 10.0f));
                    ctrl.SyncCameraPose(immediate: false, ignoreExternalTransform: true);
                }
            }
        }

        // =====================================================================
        // 9. Yaw-aware WASD / Arrow keyboard camera panning
        // =====================================================================
        [HarmonyPatch(typeof(MoveCamera), nameof(MoveCamera.move))]
        public static class Patch_MoveCamera_Move
        {
            public static bool Prefix(HotkeyAsset pAsset)
            {
                TabletopCameraController ctrl = TabletopCameraController.Instance;
                if (ctrl == null || !ctrl.IsPerspectiveActive) return true;
                if (MoveCamera.instance == null || pAsset == null) return true;

                float dist = MoveCamera.getMoveDistance(pAsset.id.StartsWith("fast_"));
                Vector2 screenDir = Vector2.zero;
                switch (pAsset.id)
                {
                    case "up":
                    case "fast_up":
                        screenDir = new Vector2(0f, dist);
                        break;
                    case "down":
                    case "fast_down":
                        screenDir = new Vector2(0f, -dist);
                        break;
                    case "right":
                    case "fast_right":
                        screenDir = new Vector2(dist, 0f);
                        break;
                    case "left":
                    case "fast_left":
                        screenDir = new Vector2(-dist, 0f);
                        break;
                    default:
                        return true;
                }

                float rad = ctrl.CurrentYaw * Mathf.Deg2Rad;
                float c = Mathf.Cos(rad);
                float s = Mathf.Sin(rad);
                float wx = screenDir.x * c - screenDir.y * s;
                float wy = screenDir.x * s + screenDir.y * c;

                MoveCamera.instance.addVelocity(wx, wy);
                MoveCamera.instance.clampVelocity();
                MoveCamera.instance._mouse_controls_used_last = false;
                return false;
            }
        }

        // =====================================================================
        // 10. LateUpdate synchronization + Perspective-accurate Visible Bounds
        // =====================================================================
        [HarmonyPatch(typeof(MoveCamera), nameof(MoveCamera.LateUpdate))]
        public static class Patch_MoveCamera_LateUpdate
        {
            public static void Prefix()
            {
                TabletopCameraController ctrl = TabletopCameraController.Instance;
                if (ctrl != null)
                {
                    ctrl.SyncCameraPose(immediate: false);
                }
            }
        }

        [HarmonyPatch(typeof(MoveCamera), nameof(MoveCamera.updateVisibleBounds))]
        public static class Patch_MoveCamera_UpdateVisibleBounds
        {
            public static bool Prefix(MoveCamera __instance)
            {
                TabletopCameraController ctrl = TabletopCameraController.Instance;
                if (ctrl == null || !ctrl.IsPerspectiveActive) return true;

                Camera cam = __instance.main_camera;
                if (cam == null || cam.orthographic) return true;

                Rect vis = TabletopMath.ComputeVisibleMapRect(
                    cam, MapBox.width, MapBox.height, padding: 24.0f, planeZ: TabletopStageManager.MapPlaneZ);
                __instance._visible_bounds = vis;

                float powerBarY = vis.yMin;
                if (!VanillaTabToggleController.ShouldCollapseVanillaBottomBar() && ToolbarButtons.instance != null)
                {
                    Vector3 barScreen = ToolbarButtons.instance.getPowerBarLeftCornerViewportPos();
                    Vector3 barWorld;
                    if (TabletopMath.TryScreenPointToMapPlane(cam, barScreen, out barWorld, TabletopStageManager.MapPlaneZ))
                    {
                        powerBarY = Mathf.Max(vis.yMin, barWorld.y);
                    }
                }
                __instance.power_bar_position_y = Mathf.Max(0f, powerBarY);

                float noBarMinY = Mathf.Max(vis.yMin, powerBarY);
                float noBarHeight = Mathf.Max(1.0f, vis.yMax - noBarMinY);
                __instance._visible_bounds_without_power_bar = new Rect(vis.xMin, noBarMinY, vis.width, noBarHeight);
                return false;
            }
        }

        // =====================================================================
        // 11. ZoneCamera trapezoid-aware visible zone bounds (no corner pop-out!)
        // =====================================================================
        [HarmonyPatch(typeof(ZoneCamera), nameof(ZoneCamera.calculateBounds))]
        public static class Patch_ZoneCamera_CalculateBounds
        {
            public static bool Prefix(
                ZoneCamera __instance,
                out int pResultStartX,
                out int pResultStartY,
                out int pResultWidth,
                out int pResultHeight,
                out int pResultMainX)
            {
                pResultStartX = 0;
                pResultStartY = 0;
                pResultWidth = 0;
                pResultHeight = 0;
                pResultMainX = 0;

                TabletopCameraController ctrl = TabletopCameraController.Instance;
                if (ctrl == null || !ctrl.IsPerspectiveActive) return true;

                Camera cam = World.world != null ? World.world.camera : null;
                if (cam == null || cam.orthographic || __instance._zone_manager == null) return true;

                int totalX = __instance._zone_manager.zones_total_x;
                int totalY = __instance._zone_manager.zones_total_y;
                if (totalX <= 0 || totalY <= 0) return true;

                Rect vis = TabletopMath.ComputeVisibleMapRect(
                    cam, MapBox.width, MapBox.height, padding: 24.0f, planeZ: TabletopStageManager.MapPlaneZ);

                const float zoneSize = 8.0f;
                int minZX = Mathf.Clamp(Mathf.FloorToInt(vis.xMin / zoneSize) - 2, 0, totalX - 1);
                int maxZX = Mathf.Clamp(Mathf.CeilToInt(vis.xMax / zoneSize) + 2, 0, totalX - 1);
                int minZY = Mathf.Clamp(Mathf.FloorToInt(vis.yMin / zoneSize) - 2, 0, totalY - 1);
                int maxZY = Mathf.Clamp(Mathf.CeilToInt(vis.yMax / zoneSize) + 2, 0, totalY - 1);

                if (minZX == 0 && minZY == 0 && maxZX >= totalX - 1 && maxZY >= totalY - 1)
                {
                    pResultStartX = 0;
                    pResultStartY = 0;
                    pResultWidth = totalX;
                    pResultHeight = totalY;
                    pResultMainX = 0;
                    return false;
                }

                pResultStartX = minZX;
                pResultStartY = minZY;
                pResultWidth = Mathf.Clamp(maxZX - minZX + 1, 1, totalX);
                pResultHeight = Mathf.Clamp(maxZY - minZY + 1, 1, totalY);
                pResultMainX = minZX > 0 ? minZX + 1 : 0;
                return false;
            }
        }

        // =====================================================================
        // 12. Override LibraryMaterials.updateNight() background color in 3D
        // =====================================================================
        [HarmonyPatch(typeof(LibraryMaterials), nameof(LibraryMaterials.updateNight))]
        public static class Patch_LibraryMaterials_UpdateNight
        {
            public static void Postfix()
            {
                TabletopCameraController ctrl = TabletopCameraController.Instance;
                if (ctrl != null && ctrl.IsPerspectiveActive)
                {
                    ctrl.ApplyBackgroundColorOverride();
                }
            }
        }

        // =====================================================================
        // 13. Sync EffectsCamera perspective & CanvasForRenderedRawImage planeDistance
        // =====================================================================
        [HarmonyPatch(typeof(EffectsCamera), nameof(EffectsCamera.LateUpdate))]
        public static class Patch_EffectsCamera_LateUpdate
        {
            public static void Postfix(EffectsCamera __instance)
            {
                if (__instance == null || __instance._mainCamera == null || __instance._effectsCamera == null)
                    return;

                Camera mainCam = __instance._mainCamera;
                Camera fxCam = __instance._effectsCamera;

                fxCam.orthographic = mainCam.orthographic;
                fxCam.fieldOfView = mainCam.fieldOfView;
                fxCam.nearClipPlane = mainCam.nearClipPlane;
                fxCam.farClipPlane = mainCam.farClipPlane;
                fxCam.cullingMask &= ~(1 << TabletopStageManager.TabletopLayer);

                if (fxCam.transform.parent != mainCam.transform)
                {
                    fxCam.transform.position = mainCam.transform.position;
                    fxCam.transform.rotation = mainCam.transform.rotation;
                }

                TabletopCameraController ctrl = TabletopCameraController.Instance;
                if (ctrl != null)
                {
                    ctrl.SyncRenderedLightCanvas();
                }
            }
        }

        // =====================================================================
        // 14. Guard NameplateText WorldToScreenPoint against behind-camera flip
        // =====================================================================
        [HarmonyPatch(typeof(NameplateText), nameof(NameplateText.transformPosition))]
        public static class Patch_NameplateText_TransformPosition
        {
            public static bool Prefix(Vector3 pVec, ref Vector2 __result)
            {
                TabletopCameraController ctrl = TabletopCameraController.Instance;
                if (ctrl == null || !ctrl.IsPerspectiveActive) return true;

                Camera cam = World.world != null ? World.world.camera : null;
                if (cam == null || cam.orthographic) return true;

                float anchorZ = TabletopStageManager.MapPlaneZ;
                CK3Terrain3DRenderer t3d = CK3Terrain3DRenderer.Instance;
                if (t3d != null && t3d.IsElevationActive)
                {
                    anchorZ = t3d.SampleEntityZ(pVec.x, pVec.y) - 0.35f;
                }

                Vector3 sp = cam.WorldToScreenPoint(new Vector3(pVec.x, pVec.y, anchorZ));
                if (sp.z <= 0.05f)
                {
                    __result = Globals.POINT_IN_VOID_2;
                    return false;
                }

                __result = new Vector2(sp.x, sp.y);
                return false;
            }
        }

        // =====================================================================
        // 15. Single-Camera Outlier-Z Flattening + Phase-3 3D Terrain Elevation
        //     Lifts all WorldBox buildings, trees, actors, shadows, boats, banners,
        //     fires, and clouds accurately onto the sculpted 3D CK3 terrain slopes!
        // =====================================================================
        [HarmonyPatch(typeof(QualityChanger), nameof(QualityChanger.update))]
        public static class Patch_QualityChanger_Update
        {
            public static void Postfix()
            {
                CK3Terrain3DRenderer t3d = CK3Terrain3DRenderer.Instance;
                if (t3d != null)
                {
                    t3d.SyncWorldBox2DGroundVisibility();
                }
            }
        }

        // P0 Fix (#40/#41): ZoneCalculator.updateAnimationsAndSelections() re-enables sprRnd every frame!
        // Force-disable vanilla Z=0 8x8 zone blocks whenever CK3 3D Terrain or Full Paper Map owns the ground!
        [HarmonyPatch(typeof(ZoneCalculator), nameof(ZoneCalculator.updateAnimationsAndSelections))]
        public static class Patch_ZoneCalculator_UpdateAnimationsAndSelections
        {
            public static void Postfix(ZoneCalculator __instance)
            {
                if (__instance == null || __instance.sprRnd == null) return;
                CK3Terrain3DRenderer t3d = CK3Terrain3DRenderer.Instance;
                if (t3d != null && t3d.ShouldSuppressVanillaZoneLayer())
                {
                    __instance.sprRnd.enabled = false;
                }
            }
        }

        [HarmonyPatch(typeof(Cloud), nameof(Cloud.update))]
        public static class Patch_Cloud_Update
        {
            public static void Postfix(Cloud __instance)
            {
                if (!TabletopConfig.Enabled || __instance == null) return;
                CK3Terrain3DRenderer t3d = CK3Terrain3DRenderer.Instance;
                if (t3d != null && t3d.IsElevationActive)
                {
                    Vector3 lp = __instance.transform.localPosition;
                    float cloudZ = -(t3d.CurrentMaxPeakLift + 2.6f);
                    if (Mathf.Abs(lp.z - cloudZ) > 0.05f)
                    {
                        lp.z = cloudZ;
                        __instance.transform.localPosition = lp;
                    }
                }
            }
        }

        [HarmonyPatch(typeof(Actor), nameof(Actor.updatePos))]
        public static class Patch_Actor_UpdatePos
        {
            public static void Postfix(Actor __instance, ref Vector3 __result)
            {
                if (!TabletopConfig.Enabled) return;
                float rawZ = __instance.cur_transform_position.z;
                float flightLift = rawZ > 0.0f ? (rawZ * 0.03f < 1.2f ? rawZ * 0.03f : 1.2f) : 0.0f;

                if (CK3Terrain3DRenderer.FastElevationActive)
                {
                    float[] lut = CK3Terrain3DRenderer.FastUnitLandUp;
                    int lutW = CK3Terrain3DRenderer.FastLutW;
                    int lutH = CK3Terrain3DRenderer.FastLutH;
                    int x = (int)__instance.cur_transform_position.x;
                    if (x < 0) x = 0; else if (x >= lutW) x = lutW - 1;
                    int y = (int)__instance.cur_transform_position.y;
                    if (y < 0) y = 0; else if (y >= lutH) y = lutH - 1;

                    float up = lut[y * lutW + x];
                    float groundZ = up > 0.0f
                        ? (TabletopStageManager.MapPlaneZ - up * CK3Terrain3DRenderer.FastHeightMul)
                        : TabletopStageManager.MapPlaneZ;
                    float flatInv = 1.0f - CK3Terrain3DRenderer.FastFlatMapLerp;
                    float slopeMargin = flatInv > 0.0f ? (flatInv < 1.0f ? 0.30f * flatInv : 0.30f) : 0.0f;
                    float z = groundZ - 0.30f - slopeMargin - flightLift;
                    __instance.cur_transform_position.z = z;
                    __result.z = z;
                }
                else if (rawZ > 0.0f)
                {
                    float z = -flightLift;
                    __instance.cur_transform_position.z = z;
                    __result.z = z;
                }
            }
        }

        [HarmonyPatch(typeof(Building), nameof(Building.updatePosition))]
        public static class Patch_Building_UpdatePosition
        {
            public static void Postfix(Building __instance)
            {
                if (!TabletopConfig.Enabled) return;
                if (CK3Terrain3DRenderer.FastElevationActive)
                {
                    float[] lut = CK3Terrain3DRenderer.FastUnitLandUp;
                    int lutW = CK3Terrain3DRenderer.FastLutW;
                    int lutH = CK3Terrain3DRenderer.FastLutH;
                    int x = (int)__instance.cur_transform_position.x;
                    if (x < 0) x = 0; else if (x >= lutW) x = lutW - 1;
                    int y = (int)__instance.cur_transform_position.y;
                    if (y < 0) y = 0; else if (y >= lutH) y = lutH - 1;

                    float up = lut[y * lutW + x];
                    float groundZ = up > 0.0f
                        ? (TabletopStageManager.MapPlaneZ - up * CK3Terrain3DRenderer.FastHeightMul)
                        : TabletopStageManager.MapPlaneZ;
                    float flatInv = 1.0f - CK3Terrain3DRenderer.FastFlatMapLerp;
                    float slopeMargin = flatInv > 0.0f ? (flatInv < 1.0f ? 0.30f * flatInv : 0.30f) : 0.0f;
                    __instance.cur_transform_position.z = groundZ - 0.32f - slopeMargin;
                }
                else if (__instance.cur_transform_position.z < -0.5f || __instance.cur_transform_position.z > 0.02f)
                {
                    __instance.cur_transform_position.z = -0.22f;
                }
            }
        }

        [HarmonyPatch(typeof(QuantumSpriteManager), nameof(QuantumSpriteManager.updateSystems))]
        public static class Patch_QuantumSpriteManager_UpdateSystems
        {
            private static bool _needsRestoreFlatZ;

            public static void Postfix()
            {
                if (!TabletopConfig.Enabled) return;
                // Phase 6: Short-circuit completely on paper map (paperLerp >= 0.82) — 0 loops!
                if (PaperMapRenderer.ShouldHide2DEntitiesForPaperMap) return;

                bool liftTo3DTerrain = CK3Terrain3DRenderer.FastElevationActive;
                if (!liftTo3DTerrain && !_needsRestoreFlatZ) return;

                if (AssetManager.quantum_sprites == null) return;
                QuantumSpriteAsset[] assets = AssetManager.quantum_sprites.getArray();
                if (assets == null) return;

                _needsRestoreFlatZ = liftTo3DTerrain;

                float[] lut = CK3Terrain3DRenderer.FastUnitLandUp;
                int lutW = CK3Terrain3DRenderer.FastLutW;
                int lutH = CK3Terrain3DRenderer.FastLutH;
                float heightMul = CK3Terrain3DRenderer.FastHeightMul;
                float flatInv = 1.0f - CK3Terrain3DRenderer.FastFlatMapLerp;
                float slopeMargin = flatInv > 0.0f ? (flatInv < 1.0f ? 0.30f * flatInv : 0.30f) : 0.0f;

                for (int i = 0; i < assets.Length; i++)
                {
                    QuantumSpriteAsset asset = assets[i];
                    if (asset == null || asset.group_system == null) continue;
                    // The native batched unit and weapon paths use their own
                    // position arrays. GroupSpriteObject._last_pos_v3 remains
                    // at the pool sentinel, even when the soldier has moved.
                    if (asset.id=="draw_units" || asset.id=="unit_items") continue;
                    int activeCount = asset.group_system.count_active_debug;
                    if (activeCount <= 0) continue;

                    QuantumSprite[] sprites = asset.group_system.getAll();
                    if (sprites == null) continue;
                    int limit = activeCount < sprites.Length ? activeCount : sprites.Length;

                    if (liftTo3DTerrain)
                    {
                        bool isShadow = asset.id != null && asset.id.StartsWith("shadows_", StringComparison.Ordinal);
                        float bias = isShadow ? 0.14f : (0.34f + slopeMargin);

                        for (int j = 0; j < limit; j++)
                        {
                            QuantumSprite qs = sprites[j];
                            if (qs == null || qs.m_transform == null) continue;

                            // Phase 7: Check pure managed qs._last_pos_v3 BEFORE touching Unity C++ Transform.localPosition!
                            Vector3 cachedPos = qs._last_pos_v3;
                            int x = (int)cachedPos.x;
                            if (x < 0) x = 0; else if (x >= lutW) x = lutW - 1;
                            int y = (int)cachedPos.y;
                            if (y < 0) y = 0; else if (y >= lutH) y = lutH - 1;

                            float up = lut[y * lutW + x];
                            float groundZ = up > 0.0f ? (TabletopStageManager.MapPlaneZ - up * heightMul) : TabletopStageManager.MapPlaneZ;
                            float extraFlight = cachedPos.z > 0.25f ? (cachedPos.z * 0.025f < 1.0f ? cachedPos.z * 0.025f : 1.0f) : 0.0f;
                            float targetZ = groundZ - bias - extraFlight;

                            if (Mathf.Abs(cachedPos.z - targetZ) > 0.02f)
                            {
                                Vector3 lp = qs.m_transform.localPosition;
                                lp.z = targetZ;
                                qs.m_transform.localPosition = lp;
                                qs._last_pos_v3.z = targetZ;
                            }
                        }
                    }
                    else
                    {
                        for (int j = 0; j < limit; j++)
                        {
                            QuantumSprite qs = sprites[j];
                            if (qs == null || qs.m_transform == null) continue;
                            float curZ = qs._last_pos_v3.z;
                            if (curZ > 0.02f || curZ < -2.0f)
                            {
                                Vector3 lp = qs.m_transform.localPosition;
                                lp.z = lp.z > 0.02f ? -0.04f : -0.35f;
                                qs.m_transform.localPosition = lp;
                                qs._last_pos_v3.z = lp.z;
                            }
                        }
                    }
                }
            }
        }

        // =====================================================================
        // 16. Phase 2: Clean Vanilla Bottom Toolbar Toggle (per recon #15)
        //     Reuses WorldBox's native 0.35s DOTween slide animation & raycast disable!
        // =====================================================================
        [HarmonyPatch(typeof(CanvasMain), nameof(CanvasMain.isBottomBarShowing))]
        public static class Patch_CanvasMain_IsBottomBarShowing
        {
            public static void Postfix(ref bool __result)
            {
                if (__result && VanillaTabToggleController.ShouldCollapseVanillaBottomBar())
                {
                    __result = false;
                }
            }
        }

        // =====================================================================
        // 17. Phase 2 & 4: Clean Vanilla Floating Nameplate Suppression (per recon #15/#28)
        //     Hides WorldBox floating bubble nameplates across all political MapModes when CK3
        //     curved calligraphy map names are active; restores instantaneously when turned off!
        // =====================================================================
        [HarmonyPatch(typeof(NameplateManager), nameof(NameplateManager.getCurrentMode))]
        public static class Patch_NameplateManager_GetCurrentMode
        {
            public static void Postfix(ref MetaType __result)
            {
                if (CK3NativeEngine.IsActive)
                {
                    __result = MetaType.None;
                    return;
                }
                if (!TabletopConfig.Enabled || !TabletopConfig.EnableCK3MapNames) return;
                if (__result != MetaType.None)
                {
                    __result = MetaType.None;
                }
            }
        }

        // =====================================================================
        // 17.5 Phase 4 (per recon #28): CK3 Click-to-Select + Native Hover Tooltip
        //      Lets players click any realm/city/culture/religion/alliance on the paper map
        //      and see hover glow + native tooltips without breaking powers, drags, or close-up unit clicks!
        // =====================================================================
        [HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.checkClickTouchInspectSelect))]
        public static class Patch_PlayerControl_CheckClickTouchInspectSelect
        {
            public static bool Prefix(PlayerControl __instance, ref bool __result)
            {
                if (CK3NativeEngine.IsActive)
                {
                    __result = false;
                    return false;
                }
                if (MapModeBridge.TryHandleMapClickSelect(__instance))
                {
                    __result = true;
                    return false;
                }
                return true;
            }
        }

        [HarmonyPatch(typeof(CursorTooltipHelper), nameof(CursorTooltipHelper.updateMapTooltip))]
        public static class Patch_CursorTooltipHelper_UpdateMapTooltip
        {
            public static bool Prefix(ref bool __result)
            {
                if (CK3NativeEngine.IsActive)
                {
                    __result = false;
                    return false;
                }
                bool shown;
                if (MapModeBridge.TryUpdatePaperMapHoverAndTooltip(out shown))
                {
                    __result = shown;
                    return false;
                }
                return true;
            }
        }

        // =====================================================================
        // 18. Suppress WorldBox hotkey conflicts when mod combos are active
        //     - Ctrl+Alt+1/2/3 & Shift+F1/F2/F3 presets must not trigger bookmarks or slow-motion
        //     - Tab toolbar toggle intercepts only when no ScrollWindow & no SelectedUnit
        //     - Alt+R reset & Ctrl+Shift+F10 diagnostics must not leak to vanilla
        //     - Q/E orbit yaw in 3D mode must not simultaneously trigger Q/E zoom
        // =====================================================================
        [HarmonyPatch(typeof(HotkeyLibrary), nameof(HotkeyLibrary.checkHotKeyActions))]
        public static class Patch_HotkeyLibrary_CheckHotKeyActions
        {
            public static bool Prefix()
            {
                if (Time.unscaledTime < TabletopControlUI.SuppressVanillaHotkeysUntil)
                {
                    return false;
                }

                bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
                bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
                bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

                if (ctrl && alt)
                {
                    return false;
                }
                if (shift && (Input.GetKey(KeyCode.F1) || Input.GetKey(KeyCode.F2) || Input.GetKey(KeyCode.F3)))
                {
                    return false;
                }
                if (alt && Input.GetKey(KeyCode.R))
                {
                    return false;
                }
                if (ctrl && shift && Input.GetKey(KeyCode.F10))
                {
                    return false;
                }
                if ((Input.GetKey(KeyCode.Tab) || Input.GetKeyDown(KeyCode.Tab)) &&
                    VanillaTabToggleController.ShouldInterceptTabHotkey())
                {
                    return false;
                }
                return true;
            }
        }

        [HarmonyPatch(typeof(MoveCamera), nameof(MoveCamera.zoomIn))]
        public static class Patch_MoveCamera_ZoomIn
        {
            public static bool Prefix()
            {
                if (TabletopConfig.Enabled && Input.GetKey(KeyCode.Q))
                {
                    return false;
                }
                return true;
            }
        }

        [HarmonyPatch(typeof(MoveCamera), nameof(MoveCamera.zoomOut))]
        public static class Patch_MoveCamera_ZoomOut
        {
            public static bool Prefix()
            {
                if (TabletopConfig.Enabled && Input.GetKey(KeyCode.E))
                {
                    return false;
                }
                return true;
            }
        }

        // =====================================================================
        // 19. Phase 7: Ultra-Lightweight 2D Sprite Filter + O(1) Spatial Chunk Dirty Hooks
        //     3D rendering is 100% pre-baked in CK3Props3DRenderer 64x64 Spatial Chunks;
        //     fillVisibleObjects simply hides replaced 2D sprites with ZERO per-frame struct pushing!
        // =====================================================================
        [HarmonyPatch(typeof(BuildingManager), nameof(BuildingManager.fillVisibleObjects))]
        public static class Patch_BuildingManager_FillVisibleObjects
        {
            public static bool Prefix(BuildingManager __instance, out bool __state)
            {
                __state = ResidentBuildingVisibility.Collect(__instance);
                return !__state;
            }

            public static void Postfix(BuildingManager __instance, bool __state)
            {
                if (__state || !TabletopConfig.Enabled || __instance == null) return;

                if (PaperMapRenderer.ShouldHide2DEntitiesForPaperMap)
                {
                    __instance._visible_buildings_count = 0;
                    return;
                }

                CK3Props3DRenderer props = CK3Props3DRenderer.Instance;
                if (props == null) return;
                bool replaceNatural = props.IsReplacingNaturalAssets;
                bool replaceBuildings = props.IsReplacingBuildings;
                if (!replaceNatural && !replaceBuildings) return;

                Building[] arr = __instance._array_visible_buildings;
                int count = __instance._visible_buildings_count;
                if (arr == null || count <= 0) return;

                __instance._visible_buildings_count = props.FilterReplacedSprites(arr, count, replaceNatural, replaceBuildings);
            }
        }

        [HarmonyPatch(typeof(Building), nameof(Building.setBuilding))]
        public static class Patch_Building_SetBuilding
        {
            public static void Postfix(Building __instance)
            {
                CK3Props3DRenderer props = CK3Props3DRenderer.Instance;
                if (props != null) props.MarkChunkDirtyForBuilding(__instance);
            }
        }

        [HarmonyPatch(typeof(Building), nameof(Building.upgradeBuilding))]
        public static class Patch_Building_UpgradeBuilding
        {
            public static void Postfix(Building __instance, bool __result)
            {
                if (!__result) return;
                CK3Props3DRenderer props = CK3Props3DRenderer.Instance;
                if (props != null) props.MarkChunkDirtyForBuilding(__instance);
            }
        }

        [HarmonyPatch(typeof(Building), nameof(Building.makeRuins))]
        public static class Patch_Building_MakeRuins
        {
            public static void Postfix(Building __instance)
            {
                CK3Props3DRenderer props = CK3Props3DRenderer.Instance;
                if (props != null) props.MarkChunkDirtyForBuilding(__instance);
            }
        }

        [HarmonyPatch(typeof(Building), nameof(Building.startDestroyBuilding))]
        public static class Patch_Building_StartDestroyBuilding
        {
            public static void Postfix(Building __instance)
            {
                CK3Props3DRenderer props = CK3Props3DRenderer.Instance;
                if (props != null) props.MarkChunkDirtyForBuilding(__instance);
            }
        }

        [HarmonyPatch(typeof(Building), nameof(Building.chopTree))]
        public static class Patch_Building_ChopTree
        {
            public static void Postfix(Building __instance)
            {
                CK3Props3DRenderer props = CK3Props3DRenderer.Instance;
                if (props != null) props.MarkChunkDirtyForBuilding(__instance);
            }
        }

        [HarmonyPatch(typeof(Building), nameof(Building.extractResources))]
        public static class Patch_Building_ExtractResources
        {
            public static void Postfix(Building __instance)
            {
                CK3Props3DRenderer props = CK3Props3DRenderer.Instance;
                if (props != null) props.MarkChunkDirtyForBuilding(__instance);
            }
        }

        [HarmonyPatch(typeof(QualityChanger), nameof(QualityChanger.shouldRenderBuildings))]
        public static class Patch_QualityChanger_ShouldRenderBuildings
        {
            public static void Postfix(ref bool __result)
            {
                if (__result && PaperMapRenderer.ShouldHide2DEntitiesForPaperMap)
                {
                    __result = false;
                }
            }
        }

        [HarmonyPatch(typeof(QuantumSpriteLibrary), nameof(QuantumSpriteLibrary.drawUnits))]
        public static class Patch_QSL_DrawUnits
        {
            public static bool Prefix() { return !PaperMapRenderer.ShouldHide2DEntitiesForPaperMap; }
        }

        [HarmonyPatch(typeof(QuantumSpriteLibrary), nameof(QuantumSpriteLibrary.drawUnitsAvatars))]
        public static class Patch_QSL_DrawUnitsAvatars
        {
            public static bool Prefix() { return !PaperMapRenderer.ShouldHide2DEntitiesForPaperMap; }
        }

        [HarmonyPatch(typeof(QuantumSpriteLibrary), nameof(QuantumSpriteLibrary.drawUnitItems))]
        public static class Patch_QSL_DrawUnitItems
        {
            public static bool Prefix() { return !PaperMapRenderer.ShouldHide2DEntitiesForPaperMap; }
        }

        [HarmonyPatch(typeof(QuantumSpriteLibrary), nameof(QuantumSpriteLibrary.drawShadowsUnit))]
        public static class Patch_QSL_DrawShadowsUnit
        {
            public static bool Prefix() { return !PaperMapRenderer.ShouldHide2DEntitiesForPaperMap; }
        }

        [HarmonyPatch(typeof(QuantumSpriteLibrary), nameof(QuantumSpriteLibrary.drawUnitBanners))]
        public static class Patch_QSL_DrawUnitBanners
        {
            public static bool Prefix() { return !PaperMapRenderer.ShouldHide2DEntitiesForPaperMap; }
        }

        [HarmonyPatch(typeof(QuantumSpriteLibrary), nameof(QuantumSpriteLibrary.drawHealthbars))]
        public static class Patch_QSL_DrawHealthbars
        {
            public static bool Prefix() { return !PaperMapRenderer.ShouldHide2DEntitiesForPaperMap; }
        }

        [HarmonyPatch(typeof(QuantumSpriteLibrary), nameof(QuantumSpriteLibrary.drawSocialize))]
        public static class Patch_QSL_DrawSocialize
        {
            public static bool Prefix() { return !PaperMapRenderer.ShouldHide2DEntitiesForPaperMap; }
        }

        [HarmonyPatch(typeof(QuantumSpriteLibrary), nameof(QuantumSpriteLibrary.drawUnitHappinessIcons))]
        public static class Patch_QSL_DrawUnitHappinessIcons
        {
            public static bool Prefix() { return !PaperMapRenderer.ShouldHide2DEntitiesForPaperMap; }
        }

        [HarmonyPatch(typeof(QuantumSpriteLibrary), nameof(QuantumSpriteLibrary.drawUnitTaskIcons))]
        public static class Patch_QSL_DrawUnitTaskIcons
        {
            public static bool Prefix() { return !PaperMapRenderer.ShouldHide2DEntitiesForPaperMap; }
        }

        [HarmonyPatch(typeof(QuantumSpriteLibrary), nameof(QuantumSpriteLibrary.drawStockpileResources))]
        public static class Patch_QSL_DrawStockpileResources
        {
            public static bool Prefix() { return !PaperMapRenderer.ShouldHide2DEntitiesForPaperMap; }
        }

        [HarmonyPatch(typeof(QuantumSpriteLibrary), nameof(QuantumSpriteLibrary.drawBuildingsLightWindows))]
        public static class Patch_QSL_DrawBuildingsLightWindows
        {
            public static bool Prefix() { return !PaperMapRenderer.ShouldHide2DEntitiesForPaperMap; }
        }

        [HarmonyPatch(typeof(QuantumSpriteLibrary), nameof(QuantumSpriteLibrary.drawUnitsEffectDamage))]
        public static class Patch_QSL_DrawUnitsEffectDamage
        {
            public static bool Prefix() { return !PaperMapRenderer.ShouldHide2DEntitiesForPaperMap; }
        }

        [HarmonyPatch(typeof(QuantumSpriteLibrary), nameof(QuantumSpriteLibrary.drawUnitsEffectHighlight))]
        public static class Patch_QSL_DrawUnitsEffectHighlight
        {
            public static bool Prefix() { return !PaperMapRenderer.ShouldHide2DEntitiesForPaperMap; }
        }

        // =====================================================================
        // 20. Phase 7.5 (#69): Suppress Vanilla 8x8 Blocky Cursor/Selected Zone Sprites
        //     When CK3 3D Terrain or Full Paper Map owns the ground plane, curved GPU _HighlightTex
        //     renders the exact smooth organic hover/selection glow (saves hundreds of p_mapZone objects/frame!).
        //     Whisper of War, relations and ordinary border selection keep their own rules.
        // =====================================================================
        // The group still runs prepare/update, so the stock pool retires its
        // own previous sprites. Do not alter capture ticks, the nameplate or
        // any other quantum-sprite asset when replacing this one draw call.
        [HarmonyPatch(typeof(QuantumSpriteLibrary), "drawCapturingZones")]
        public static class Patch_QSL_DrawCapturingZones
        {
            public static bool Prefix() { return !CK3Warfare3DRenderer.OwnsCaptureZones; }
        }

        [HarmonyPatch(typeof(QuantumSpriteLibrary), nameof(QuantumSpriteLibrary.drawCursorZones))]
        public static class Patch_QSL_DrawCursorZones
        {
            public static bool Prefix()
            {
                CK3Terrain3DRenderer t3d = CK3Terrain3DRenderer.Instance;
                return !(t3d != null && t3d.ShouldSuppressVanillaZoneLayer());
            }
        }

        [HarmonyPatch(typeof(QuantumSpriteLibrary), nameof(QuantumSpriteLibrary.drawSelectedKingdomZones))]
        public static class Patch_QSL_DrawSelectedKingdomZones
        {
            public static bool Prefix()
            {
                CK3Terrain3DRenderer t3d = CK3Terrain3DRenderer.Instance;
                return !(t3d != null && t3d.ShouldSuppressVanillaZoneLayer());
            }
        }

        // =====================================================================
        // 21. Tier 2 Plan B (#89): Zero-Side-Effect 2D Boat Sprite Suppression
        //     Hides 2D boat sprites & icons ONLY while CK3Ship3DRenderer is actively rendering 3D ships
        //     (preserves clicking/AI, VanillaPixel mode, Paper Map icons, and F7 2D toggle!).
        // =====================================================================
        [HarmonyPatch(typeof(ActorManager), "precalculateRenderDataParallel")]
        public static class Patch_ActorManager_PrecalculateRenderDataParallel
        {
            public static void Postfix(ActorManager __instance)
            {
                if (__instance == null) return;
                CK3Ship3DRenderer ships = CK3Ship3DRenderer.Instance;
                bool hideShips = ships != null && ships.IsReplacingShips;

                bool hideLandUnits = false;
                if (TabletopConfig.Enabled && TabletopConfig.HideVanillaUnitsInCK3Mode)
                {
                    TabletopCameraController camCtrl = TabletopCameraController.Instance;
                    float paperLerp = PaperMapRenderer.Instance != null ? PaperMapRenderer.Instance.CurrentPaperLerp : 0.0f;
                    hideLandUnits = camCtrl != null && camCtrl.IsPerspectiveActive && !camCtrl.IsYieldingToExternalCamera && paperLerp < 0.86f;
                }

                var surface=CK3Terrain3DRenderer.FastElevationActive && TabletopConfig.Enabled &&
                    !PaperMapRenderer.ShouldHide2DEntitiesForPaperMap ? CK3Terrain3DRenderer.SpriteSurface : null;
                if (!hideShips && !hideLandUnits && surface==null) return;

                int count = __instance.visible_units.count;
                Actor[] arr = __instance.visible_units.array;
                ActorRenderData rd = __instance.render_data;
                if (arr == null || rd == null || count <= 0) return;

                for (int i = 0; i < count; i++)
                {
                    Actor a = arr[i];
                    if (a == null || a.asset == null) continue;
                    bool isBoat = a.asset.is_boat;
                    if (isBoat)
                    {
                        if (hideShips)
                        {
                            rd.has_normal_render[i] = false;
                            rd.shadows[i] = false;
                            rd.has_item[i] = false;
                        }
                    }
                    else if (hideLandUnits && (a.isKingdomCiv() || !a.asset.flying))
                    {
                        rd.has_normal_render[i] = false;
                        rd.shadows[i] = false;
                        rd.has_item[i] = false;
                    }
                    else if (surface!=null && rd.has_normal_render[i])
                    {
                        // Work on render data only, after native parallel
                        // precomputation. Terrain height does not change
                        // targeting, collision, hit tests or world positions.
                        var body=rd.positions[i];
                        float scale=Mathf.Clamp(Mathf.Abs(rd.scales[i].y)*10f,.8f,2.4f);
                        float w=.66f*scale;
                        float up=surface.Top(body.x-w,body.y-.15f*scale,body.x+w,body.y+1.28f*scale);
                        float factor=CK3Terrain3DRenderer.FastHeightMul;
                        float z=TabletopStageManager.MapPlaneZ-.14f-up*factor;
                        if (rd.has_item[i])
                        {
                            var hand=rd.item_pos[i];
                            float lift=surface.Top(hand.x-w,hand.y-w,hand.x+w,hand.y+1.03f*scale);
                            z=Mathf.Min(z,TabletopStageManager.MapPlaneZ-.14f-lift*factor);
                            hand.z=Mathf.Min(z,body.z)-.012f;
                            rd.item_pos[i]=hand;
                        }
                        if(z<body.z)
                        {
                            body.z=z;
                            rd.positions[i]=body;
                        }
                    }
                }
            }
        }

        [HarmonyPatch(typeof(QuantumSpriteLibrary), "drawBoatIcons", new Type[] { typeof(QuantumSpriteAsset) })]
        public static class Patch_QSL_DrawBoatIcons
        {
            public static bool Prefix()
            {
                return !CK3Ship3DRenderer.ShouldHideVanillaBoatIcons;
            }
        }
    }
}
