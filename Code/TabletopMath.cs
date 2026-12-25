using UnityEngine;

namespace CK3TabletopMod
{
    /// <summary>
    /// Coordinate, projection, and ray-plane intersection math for mapping
    /// 3D perspective camera space to WorldBox's 2D XY map plane (Z = MapPlaneZ).
    /// </summary>
    public static class TabletopMath
    {
        public const float DefaultMapPlaneZ = 0.0f;

        /// <summary>
        /// Computes the CK3-style smooth camera pitch angle (degrees) for the current logical orthographicSize.
        /// Close zoom -> flatter top-down angle for precise tile/unit interaction.
        /// Wide zoom  -> steeper perspective tilt showcasing the 3D antique tabletop & surrounding room.
        /// </summary>
        public static float ComputeTargetPitch(float orthoSize, float mapMaxDim)
        {
            if (!TabletopConfig.AutoPitch)
            {
                return Mathf.Clamp(TabletopConfig.ManualPitch, 0.0f, 55.0f);
            }

            float safeMaxDim = Mathf.Max(64.0f, mapMaxDim);
            float zoomMin = Mathf.Max(12.0f, safeMaxDim * 0.055f);
            float zoomMax = Mathf.Max(zoomMin + 30.0f, safeMaxDim * 0.72f);

            float t = Mathf.InverseLerp(zoomMin, zoomMax, orthoSize);
            // Smoothstep (hermite) for cinematic ease-in / ease-out
            float smooth = t * t * (3.0f - 2.0f * t);
            return Mathf.Lerp(TabletopConfig.MinPitch, TabletopConfig.MaxPitch, smooth);
        }

        /// <summary>
        /// Computes the perspective camera distance D from the look target on Z=0
        /// so the visible vertical span at the target center matches 2 * orthoSize.
        /// </summary>
        public static float ComputeCameraDistance(float orthoSize, float fovDegrees)
        {
            float clampedFov = Mathf.Clamp(fovDegrees, 15.0f, 80.0f);
            float halfTan = Mathf.Tan(clampedFov * 0.5f * Mathf.Deg2Rad);
            if (halfTan < 0.001f) halfTan = 0.001f;
            return Mathf.Max(4.0f, orthoSize / halfTan);
        }

        /// <summary>
        /// Builds the roll-free 3D camera rotation for WorldBox (+X east, +Y north, +Z into map).
        /// Pitch tilts viewer south & above looking north-down; Yaw orbits around map normal (+Z).
        /// </summary>
        public static Quaternion ComputeCameraRotation(float pitchDegrees, float yawDegrees)
        {
            return Quaternion.AngleAxis(yawDegrees, Vector3.forward) *
                   Quaternion.AngleAxis(-pitchDegrees, Vector3.right);
        }

        /// <summary>
        /// Computes camera world position orbiting a target point on the map plane (Z = planeZ).
        /// </summary>
        public static Vector3 ComputeCameraPosition(Vector2 focusXY, float distance, Quaternion rotation, float planeZ = DefaultMapPlaneZ)
        {
            Vector3 target = new Vector3(focusXY.x, focusXY.y, planeZ);
            Vector3 forward = rotation * Vector3.forward;
            return target - forward * distance;
        }

        /// <summary>
        /// Intersects a screen-space pixel coordinate with the WorldBox map plane Z = planeZ.
        /// Returns false only if camera is null or ray is parallel / behind the plane.
        /// </summary>
        public static bool TryScreenPointToMapPlane(Camera cam, Vector3 screenPoint, out Vector3 worldPoint, float planeZ = DefaultMapPlaneZ)
        {
            worldPoint = Vector3.zero;
            if (cam == null) return false;

            if (cam.orthographic)
            {
                Vector3 orthoPos = cam.ScreenToWorldPoint(new Vector3(screenPoint.x, screenPoint.y, Mathf.Abs(planeZ - cam.transform.position.z)));
                worldPoint = new Vector3(orthoPos.x, orthoPos.y, planeZ);
                return true;
            }

            Ray ray = cam.ScreenPointToRay(screenPoint);
            return TryRayToMapPlane(ray, out worldPoint, planeZ);
        }

        /// <summary>
        /// Intersects a viewport coordinate ([0..1] x [0..1]) with the WorldBox map plane Z = planeZ.
        /// </summary>
        public static bool TryViewportPointToMapPlane(Camera cam, Vector3 viewportPoint, out Vector3 worldPoint, float planeZ = DefaultMapPlaneZ)
        {
            worldPoint = Vector3.zero;
            if (cam == null) return false;

            if (cam.orthographic)
            {
                Vector3 orthoPos = cam.ViewportToWorldPoint(new Vector3(viewportPoint.x, viewportPoint.y, Mathf.Abs(planeZ - cam.transform.position.z)));
                worldPoint = new Vector3(orthoPos.x, orthoPos.y, planeZ);
                return true;
            }

            Ray ray = cam.ViewportPointToRay(viewportPoint);
            return TryRayToMapPlane(ray, out worldPoint, planeZ);
        }

        /// <summary>
        /// Exact ray-plane intersection with Z = planeZ.
        /// </summary>
        public static bool TryRayToMapPlane(Ray ray, out Vector3 hitPoint, float planeZ = DefaultMapPlaneZ)
        {
            float dz = ray.direction.z;
            if (Mathf.Abs(dz) < 1e-5f)
            {
                hitPoint = Vector3.zero;
                return false;
            }

            float t = (planeZ - ray.origin.z) / dz;
            if (t <= 0.0f)
            {
                hitPoint = Vector3.zero;
                return false;
            }

            hitPoint = ray.origin + ray.direction * t;
            hitPoint.z = planeZ;
            return true;
        }

        /// <summary>
        /// 3D heightfield raymarcher (16 uniform steps across the elevation slab + 5 binary refinement steps)
        /// for pixel-accurate clicking on raised 3D CK3 mountains, hills, buildings, and actors.
        /// Note: WorldBox elevation rises toward -Z (surfaceZ <= 0 on land/sea).
        /// </summary>
        public static bool TryScreenPointToTerrainSurface(
            Camera cam,
            Vector3 screenPoint,
            System.Func<float, float, float> sampleEntityZ,
            float maxPeakLift,
            out Vector3 hitPoint,
            float basePlaneZ = DefaultMapPlaneZ)
        {
            hitPoint = Vector3.zero;
            if (cam == null) return false;
            if (cam.orthographic || sampleEntityZ == null || maxPeakLift <= 0.15f)
            {
                return TryScreenPointToMapPlane(cam, screenPoint, out hitPoint, basePlaneZ);
            }

            Ray ray = cam.ScreenPointToRay(screenPoint);
            float dz = ray.direction.z;
            if (dz <= 1e-4f)
            {
                return TryRayToMapPlane(ray, out hitPoint, basePlaneZ);
            }

            float topZ = basePlaneZ - maxPeakLift - 0.5f;
            float tBottom = (basePlaneZ - ray.origin.z) / dz;
            if (tBottom <= 0.0f)
            {
                return false;
            }

            float tTop = (topZ - ray.origin.z) / dz;
            if (tTop < 0.01f) tTop = 0.01f;
            if (tTop >= tBottom)
            {
                hitPoint = ray.origin + ray.direction * tBottom;
                hitPoint.z = basePlaneZ;
                return true;
            }

            const int marchSteps = 16;
            float dt = (tBottom - tTop) / marchSteps;
            float prevT = tTop;
            Vector3 prevP = ray.origin + ray.direction * prevT;
            float prevSurfZ = sampleEntityZ(prevP.x, prevP.y);
            if (prevP.z >= prevSurfZ)
            {
                hitPoint = new Vector3(prevP.x, prevP.y, prevSurfZ);
                return true;
            }

            for (int i = 1; i <= marchSteps; i++)
            {
                float curT = tTop + dt * i;
                Vector3 curP = ray.origin + ray.direction * curT;
                float curSurfZ = sampleEntityZ(curP.x, curP.y);

                if (curP.z >= curSurfZ)
                {
                    // 5-iteration binary search refinement inside [prevT, curT]
                    float lo = prevT;
                    float hi = curT;
                    for (int b = 0; b < 5; b++)
                    {
                        float mid = 0.5f * (lo + hi);
                        Vector3 midP = ray.origin + ray.direction * mid;
                        float midSurfZ = sampleEntityZ(midP.x, midP.y);
                        if (midP.z >= midSurfZ)
                        {
                            hi = mid;
                        }
                        else
                        {
                            lo = mid;
                        }
                    }

                    Vector3 finalP = ray.origin + ray.direction * hi;
                    finalP.z = sampleEntityZ(finalP.x, finalP.y);
                    hitPoint = finalP;
                    return true;
                }

                prevT = curT;
            }

            // No raised peak intersected -> hit base plane cleanly
            hitPoint = ray.origin + ray.direction * tBottom;
            hitPoint.z = basePlaneZ;
            return true;
        }

        /// <summary>
        /// Safe viewport-to-map-plane projection for frustum bounds calculations.
        /// If a top corner ray points above or near the horizon, clamps the hit distance
        /// along the projected ground direction so visible bounds never explode or wrap behind camera.
        /// </summary>
        public static Vector3 ViewportPointToMapPlaneClamped(Camera cam, float vx, float vy, float maxRayDistance, float planeZ = DefaultMapPlaneZ)
        {
            if (cam == null) return Vector3.zero;
            if (cam.orthographic)
            {
                Vector3 p = cam.ViewportToWorldPoint(new Vector3(vx, vy, Mathf.Abs(planeZ - cam.transform.position.z)));
                return new Vector3(p.x, p.y, planeZ);
            }

            Ray ray = cam.ViewportPointToRay(new Vector3(vx, vy, 0.0f));
            float dz = ray.direction.z;
            float distToPlane = planeZ - ray.origin.z;

            if (dz > 0.015f && distToPlane > 0.0f)
            {
                float t = distToPlane / dz;
                if (t > 0.0f && t <= maxRayDistance)
                {
                    Vector3 hit = ray.origin + ray.direction * t;
                    hit.z = planeZ;
                    return hit;
                }
            }

            // Horizon fallback: extend ray XY direction out to maxRayDistance
            Vector2 dirXY = new Vector2(ray.direction.x, ray.direction.y);
            if (dirXY.sqrMagnitude < 1e-6f)
            {
                return new Vector3(ray.origin.x, ray.origin.y, planeZ);
            }
            dirXY.Normalize();
            return new Vector3(
                ray.origin.x + dirXY.x * maxRayDistance,
                ray.origin.y + dirXY.y * maxRayDistance,
                planeZ);
        }

        /// <summary>
        /// Computes the world-space XY AABB on the Z = planeZ map plane visible by the perspective camera,
        /// expanded slightly to cover angled frustum edges & tall sprites/buildings.
        /// </summary>
        public static Rect ComputeVisibleMapRect(Camera cam, float mapWidth, float mapHeight, float padding = 16.0f, float planeZ = DefaultMapPlaneZ)
        {
            if (cam == null)
            {
                return new Rect(0f, 0f, mapWidth, mapHeight);
            }

            float maxDim = Mathf.Max(128.0f, Mathf.Max(mapWidth, mapHeight));
            float maxRayDist = Mathf.Max(maxDim * 3.0f, Mathf.Abs(cam.transform.position.z) * 12.0f);

            // Sample all 4 corners + top/bottom edge midpoints for safety under yaw + pitch
            Vector3 pBL = ViewportPointToMapPlaneClamped(cam, 0.0f, 0.0f, maxRayDist, planeZ);
            Vector3 pBR = ViewportPointToMapPlaneClamped(cam, 1.0f, 0.0f, maxRayDist, planeZ);
            Vector3 pTL = ViewportPointToMapPlaneClamped(cam, 0.0f, 1.0f, maxRayDist, planeZ);
            Vector3 pTR = ViewportPointToMapPlaneClamped(cam, 1.0f, 1.0f, maxRayDist, planeZ);

            float minX = Mathf.Min(Mathf.Min(pBL.x, pBR.x), Mathf.Min(pTL.x, pTR.x)) - padding;
            float maxX = Mathf.Max(Mathf.Max(pBL.x, pBR.x), Mathf.Max(pTL.x, pTR.x)) + padding;
            float minY = Mathf.Min(Mathf.Min(pBL.y, pBR.y), Mathf.Min(pTL.y, pTR.y)) - padding;
            float maxY = Mathf.Max(Mathf.Max(pBL.y, pBR.y), Mathf.Max(pTL.y, pTR.y)) + padding;

            // Clamp to slightly outside map bounds so tile iterators stay tight and valid
            float boundMargin = Mathf.Max(32.0f, maxDim * 0.1f);
            minX = Mathf.Clamp(minX, -boundMargin, mapWidth + boundMargin);
            maxX = Mathf.Clamp(maxX, -boundMargin, mapWidth + boundMargin);
            minY = Mathf.Clamp(minY, -boundMargin, mapHeight + boundMargin);
            maxY = Mathf.Clamp(maxY, -boundMargin, mapHeight + boundMargin);

            return Rect.MinMaxRect(minX, minY, Mathf.Max(minX + 1.0f, maxX), Mathf.Max(minY + 1.0f, maxY));
        }

        /// <summary>
        /// Computes tabletop visibility alpha [0..1] based on DisplayMode and current zoom level.
        /// </summary>
        public static float ComputeTabletopVisibilityAlpha(float orthoSize, float mapMaxDim)
        {
            if (!TabletopConfig.Enabled) return 0.0f;
            if (TabletopConfig.DisplayMode == TabletopDisplayMode.Always3D) return 1.0f;

            float safeDim = Mathf.Max(64.0f, mapMaxDim);
            float startSize = safeDim * TabletopConfig.Current.ZoomFadeStartRatio;
            float endSize = safeDim * TabletopConfig.Current.ZoomFadeEndRatio;
            float t = Mathf.InverseLerp(startSize, endSize, orthoSize);
            return t * t * (3.0f - 2.0f * t);
        }

        /// <summary>
        /// Computes zoomed-out antique paper overlay opacity [0..PaperBlendStrength].
        /// Stays 0 when zoomed in close so pixels remain crisp; fades in gently when zoomed out.
        /// </summary>
        public static float ComputePaperOverlayAlpha(float orthoSize, float mapMaxDim)
        {
            if (!TabletopConfig.Enabled) return 0.0f;
            float maxStrength = TabletopConfig.PaperBlendStrength;
            if (maxStrength <= 0.001f) return 0.0f;

            float safeDim = Mathf.Max(64.0f, mapMaxDim);
            float startSize = safeDim * 0.28f;
            float endSize = safeDim * 0.85f;
            float t = Mathf.InverseLerp(startSize, endSize, orthoSize);
            return (t * t * (3.0f - 2.0f * t)) * maxStrength;
        }

        /// <summary>
        /// Logarithmic Paradox-style 3-Stage Zoom parameter [0..1] calibrated for BOTH Native CK3 (13,269 provinces)
        /// and WorldBox Mode:
        ///   [0.00..0.20] Stage 1 Close-Up: 100% pure natural 3D terrain + sleek outer realm border ribbon + 0.20 watermark names
        ///   [0.20..0.36] Snappy CK3 Dissolve (~1.5x zoom): smooth transition from pure terrain into rich solid political color
        ///   [0.36..0.72] Stage 2 Mid-Zoom: Full 3D sculpted mountains bathed in rich saturated political colors + bold calligraphy
        ///   [0.72..0.98] Stage 3 Far Paper: Smooth tear-mask flatten into antique paper map with zero county/city clutter
        /// </summary>
        public static float ComputeZoomStageT(float orthoSize, float mapMaxDim)
        {
            return ComputeZoomStageT(orthoSize, mapMaxDim, CK3NativeEngine.IsActive);
        }

        public static float ComputeZoomStageT(float orthoSize, float mapMaxDim, bool isNativeCK3)
        {
            if (!TabletopConfig.Enabled) return 0.0f;
            PaperMapMode mode = TabletopConfig.PaperMapMode;
            if (mode == PaperMapMode.AlwaysPaper) return 1.0f;

            float safeDim = Mathf.Max(64.0f, mapMaxDim);
            float safeOrtho = Mathf.Max(1.0f, orthoSize);

            // Calibrated logarithmic landmarks:
            //  - oStage1End -> stageT = 0.20 (exact threshold where pure natural 3D terrain begins dissolving into political fill)
            //  - oPaperEnd  -> stageT = 1.00 (100% antique flatmap parchment)
            float oStage1End;
            float oPaperEnd;
            if (isNativeCK3)
            {
                // 1536x768 Eurasia+Africa+EastAsia:
                //   ortho <= 36  -> Stage 1 Pure Natural 3D Terrain (e.g. Bosphorus/Constantinople close-up)
                //   ortho 36..59 -> Snappy dissolve into full rich political 3D
                //   ortho 59..183 -> Stage 2 Full 3D Sculpted Mountains + Rich Solid Political Color (Thrace+Anatolia .. Full Empire)
                //   ortho 183..438 -> Stage 3 Smooth Antique Paper Map
                oStage1End = safeDim * 0.0235f;
                oPaperEnd = safeDim * 0.285f;
            }
            else
            {
                // WorldBox Mode (256..1536 maps):
                //   At close-up building/river scale (<=74 on 512, <=110 on 1024+) -> 100% Pure Natural 3D Terrain!
                //   Snappy dissolve (~1.35x) into rich 3D political mountains -> Stage 3 Paper Map on tabletop view!
                oStage1End = Mathf.Clamp(safeDim * 0.145f, 34.0f, 110.0f);
                oPaperEnd = Mathf.Max(oStage1End * 4.5f, safeDim * 0.44f);
            }

            float logSpan = Mathf.Log(Mathf.Max(1.25f, oPaperEnd / Mathf.Max(1.0f, oStage1End)));
            float t = Mathf.Clamp01(0.20f + 0.80f * (Mathf.Log(safeOrtho / oStage1End) / logSpan));
            if (mode == PaperMapMode.Off) return Mathf.Min(t, 0.68f);
            return t;
        }

        /// <summary>
        /// Computes CK3 full antique paper map transition [0..1] (Stage 3: zoomStageT in [0.72..0.98]).
        /// </summary>
        public static float ComputePaperMapLerp(float orthoSize, float mapMaxDim)
        {
            if (!TabletopConfig.Enabled) return 0.0f;
            PaperMapMode mode = TabletopConfig.PaperMapMode;
            if (mode == PaperMapMode.Off) return 0.0f;
            if (mode == PaperMapMode.AlwaysPaper) return 1.0f;

            float stageT = ComputeZoomStageT(orthoSize, mapMaxDim);
            float t = Mathf.Clamp01(Mathf.InverseLerp(0.72f, 0.98f, stageT));
            return t * t * (3.0f - 2.0f * t);
        }
    }
}
