using System;
using UnityEngine;

namespace CK3TabletopMod
{
    /// <summary>
    /// Controls the true 3D perspective strategic camera on top of WorldBox's MoveCamera.
    /// Keeps MoveCamera.main_camera.orthographicSize as the authoritative logical zoom scale
    /// so QualityChanger, MusicBox, Clouds, Minimap, and Nameplates all work seamlessly.
    /// Supports both parent-child and same-GameObject MoveCamera/Camera hierarchies.
    /// </summary>
    public class TabletopCameraController : MonoBehaviour
    {
        public static TabletopCameraController Instance { get; private set; }

        private Camera _mainCamera;
        private MoveCamera _moveCamera;

        private bool _hasCapturedOriginalCamera;
        private bool _origOrthographic;
        private CameraClearFlags _origClearFlags;
        private Color _origBackgroundColor;
        private int _origCullingMask;
        private float _origNearClip;
        private float _origFarClip;
        private float _origFov;
        private Vector3 _origLocalPos;
        private Quaternion _origLocalRot;

        private bool _isPerspectiveActive;
        private Vector2 _logicalFocusXY = new Vector2(128f, 128f);
        private bool _focusInitialized;
        private Vector3 _lastAppliedCamLocalPos;
        private bool _hasAppliedCamPos;
        private Canvas _renderedLightCanvas;
        private float _origLightCanvasPlaneDistance = 100.0f;
        private bool _capturedLightCanvas;

        private float _currentPitch = 28.0f;
        private float _currentYaw = 0.0f;
        private float _currentDistance = 200.0f;
        private float _currentOrthoSize = 64.0f;

        // 3D Orbit drag state (Alt + RMB or Alt + MMB)
        private bool _isOrbitDragging;
        private Vector3 _lastOrbitMousePos;

        // 3D Pan drag state (RMB or MMB without Alt)
        private bool _isPanDragging;
        private Vector3 _panDragAnchorWorld;
        private Vector3 _panDragStartScreenPos;

        // Safety net for detecting world size changes even across custom map loaders
        private int _lastKnownMapWidth = -1;
        private int _lastKnownMapHeight = -1;

        // Gentle coexistence yield when Worldfall hides MainCamera (cullingMask == 0)
        private bool _isYieldingToExternalCamera;
        private static bool _worldfallChecked;
        private static bool _worldfallDetected;

        public static bool IsWorldfallModDetected
        {
            get
            {
                if (!_worldfallChecked)
                {
                    _worldfallChecked = true;
                    try
                    {
                        System.Reflection.Assembly[] asms = AppDomain.CurrentDomain.GetAssemblies();
                        for (int i = 0; i < asms.Length; i++)
                        {
                            string n = asms[i].GetName().Name;
                            if (!string.IsNullOrEmpty(n) && n.IndexOf("Worldfall", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                _worldfallDetected = true;
                                break;
                            }
                        }
                    }
                    catch (Exception) { }
                }
                return _worldfallDetected;
            }
        }

        public bool IsYieldingToExternalCamera
        {
            get { return _isYieldingToExternalCamera; }
        }

        public Camera MainCamera
        {
            get { return _mainCamera; }
        }

        public MoveCamera MoveCam
        {
            get { return _moveCamera; }
        }

        public bool IsPerspectiveActive
        {
            get { return _isPerspectiveActive && !_isYieldingToExternalCamera && TabletopConfig.Enabled && _mainCamera != null; }
        }

        public bool IsOrbitDragging
        {
            get { return _isOrbitDragging; }
        }

        public float CurrentPitch
        {
            get { return _currentPitch; }
        }

        public float CurrentYaw
        {
            get { return _currentYaw; }
        }

        public float CurrentOrthoSize
        {
            get { return _currentOrthoSize; }
        }

        public static float EffectiveMapWidth
        {
            get { return CK3NativeEngine.IsActive ? CK3NativeWorldData.WorldWidth : Mathf.Max(1f, MapBox.width); }
        }

        public static float EffectiveMapHeight
        {
            get { return CK3NativeEngine.IsActive ? CK3NativeWorldData.WorldHeight : Mathf.Max(1f, MapBox.height); }
        }

        public Vector2 LogicalFocusXY
        {
            get { return _logicalFocusXY; }
            set
            {
                float maxW = EffectiveMapWidth;
                float maxH = EffectiveMapHeight;
                _logicalFocusXY = new Vector2(
                    Mathf.Clamp(value.x, 0f, maxW),
                    Mathf.Clamp(value.y, 0f, maxH));
                _focusInitialized = true;
            }
        }

        public bool TryScreenPointToMapPlane(Vector3 screenPos, out Vector3 worldHit)
        {
            worldHit = Vector3.zero;
            if (_mainCamera == null) return false;
            return TabletopMath.TryScreenPointToMapPlane(_mainCamera, screenPos, out worldHit, TabletopStageManager.MapPlaneZ);
        }

        public void FocusNativeCK3Overview()
        {
            if (!TryBindWorldCamera()) return;
            ApplyZoomMaxLimit();
            LogicalFocusXY = new Vector2(CK3NativeWorldData.WorldWidth * 0.5f, CK3NativeWorldData.WorldHeight * 0.5f);
            float overviewOrtho = CK3NativeWorldData.WorldWidth * 0.50f;
            if (_moveCamera != null)
            {
                _moveCamera.setTargetZoom(overviewOrtho);
                if (_mainCamera != null) _mainCamera.orthographicSize = overviewOrtho;
            }
            SyncCameraPose(immediate: true, ignoreExternalTransform: true);
        }

        private void Awake()
        {
            Instance = this;
        }

        private void OnEnable()
        {
            TabletopConfig.OnEnabledChanged += HandleEnabledChanged;
            TabletopConfig.OnThemeChanged += HandleVisualChanged;
            TabletopConfig.OnConfigChanged += HandleConfigChanged;
        }

        private void OnDisable()
        {
            TabletopConfig.OnEnabledChanged -= HandleEnabledChanged;
            TabletopConfig.OnThemeChanged -= HandleVisualChanged;
            TabletopConfig.OnConfigChanged -= HandleConfigChanged;
        }

        private void OnDestroy()
        {
            RestoreVanillaCamera();
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            if (!TryBindWorldCamera()) return;

            CheckMapSizeChanged();
            UpdateOrbitAndKeyboardInput();
        }

        public void OnWorldCleared()
        {
            _isOrbitDragging = false;
            _isPanDragging = false;
            _hasAppliedCamPos = false;
            if (CK3Props3DRenderer.Instance != null)
            {
                CK3Props3DRenderer.Instance.OnWorldCleared();
            }
            if (CK3MapNameRenderer.Instance != null)
            {
                CK3MapNameRenderer.Instance.MarkDirty();
            }
        }

        public void OnWorldReady(bool preserveCameraPosition = false)
        {
            if (!TryBindWorldCamera()) return;

            _lastKnownMapWidth = MapBox.width;
            _lastKnownMapHeight = MapBox.height;

            if (TabletopStageManager.Instance != null && MapBox.width > 0 && MapBox.height > 0)
            {
                TabletopStageManager.Instance.RebuildForMap(MapBox.width, MapBox.height);
            }
            if (PaperMapRenderer.Instance != null && MapBox.width > 0 && MapBox.height > 0)
            {
                PaperMapRenderer.Instance.RebuildForWorld();
            }
            if (CK3Terrain3DRenderer.Instance != null && MapBox.width > 0 && MapBox.height > 0)
            {
                CK3Terrain3DRenderer.Instance.RebuildForWorld();
            }
            if (CK3MapNameRenderer.Instance != null && MapBox.width > 0 && MapBox.height > 0)
            {
                CK3MapNameRenderer.Instance.RebuildForWorld();
            }
            if (CK3Props3DRenderer.Instance != null && MapBox.width > 0 && MapBox.height > 0)
            {
                CK3Props3DRenderer.Instance.RebuildForWorld();
            }
            TabletopControlUI.NotifyWorldLoaded();

            if (MapBox.width > 0 && MapBox.height > 0)
            {
                if (preserveCameraPosition && _mainCamera != null)
                {
                    Vector3 lp = _mainCamera.transform.localPosition;
                    // If SaveManager restored a valid 2D camera pos (near z=-0.5), preserve it
                    if (Mathf.Abs(lp.z + 0.5f) < 5.0f && lp.x >= 0f && lp.x <= MapBox.width && lp.y >= 0f && lp.y <= MapBox.height)
                    {
                        LogicalFocusXY = new Vector2(lp.x, lp.y);
                    }
                    else if (!_focusInitialized)
                    {
                        LogicalFocusXY = new Vector2(MapBox.width * 0.5f, MapBox.height * 0.5f);
                    }
                }
                else
                {
                    LogicalFocusXY = new Vector2(MapBox.width * 0.5f, MapBox.height * 0.5f);
                }
            }

            ApplyZoomMaxLimit();
            SyncCameraPose(immediate: true, ignoreExternalTransform: true);
        }

        public void ApplyBackgroundColorOverride()
        {
            if (!IsPerspectiveActive || _mainCamera == null) return;
            _mainCamera.clearFlags = CameraClearFlags.SolidColor;
            _mainCamera.backgroundColor = TabletopStageManager.Instance != null
                ? TabletopStageManager.Instance.CurrentBackgroundColor
                : new Color(0.055f, 0.040f, 0.030f, 1.0f);
        }

        public void SyncRenderedLightCanvas()
        {
            if (_mainCamera == null) return;
            if (_renderedLightCanvas == null && LightRenderer.instance != null)
            {
                _renderedLightCanvas = LightRenderer.instance.GetComponentInParent<Canvas>();
                if (_renderedLightCanvas != null && !_capturedLightCanvas)
                {
                    _origLightCanvasPlaneDistance = _renderedLightCanvas.planeDistance;
                    _capturedLightCanvas = true;
                }
            }

            if (_renderedLightCanvas != null)
            {
                if (IsPerspectiveActive)
                {
                    _renderedLightCanvas.planeDistance = Mathf.Clamp(_mainCamera.nearClipPlane + 2.0f, 4.0f, 100.0f);
                }
                else if (_capturedLightCanvas)
                {
                    _renderedLightCanvas.planeDistance = _origLightCanvasPlaneDistance;
                }
            }
        }

        public static void ApplyPresetZoom(float mapDimFraction)
        {
            if (Instance == null || !Instance.TryBindWorldCamera()) return;
            float maxDim = Mathf.Max(64f, Mathf.Max(EffectiveMapWidth, EffectiveMapHeight));
            float target = Mathf.Clamp(maxDim * mapDimFraction, 12f, Instance.GetExpandedMaxOrthoSize());
            Instance._moveCamera.setTargetZoom(target);
        }

        public float GetExpandedMaxOrthoSize()
        {
            float maxDim = Mathf.Max(64f, Mathf.Max(EffectiveMapWidth, EffectiveMapHeight));
            if (TabletopConfig.Enabled)
            {
                return maxDim * TabletopConfig.MaxZoomMultiplier;
            }
            return maxDim * 1.1f;
        }

        public void ApplyZoomMaxLimit()
        {
            if (_moveCamera == null) return;
            _moveCamera.orthographic_size_max = GetExpandedMaxOrthoSize();
        }

        public bool TryBindWorldCamera()
        {
            if (World.world == null) return false;

            Camera cam = World.world.camera;
            MoveCamera mc = World.world.move_camera;
            if (cam == null || mc == null) return false;

            if (_mainCamera != cam || _moveCamera != mc)
            {
                _mainCamera = cam;
                _moveCamera = mc;
                CaptureOriginalCameraSettings();

                if (!_focusInitialized)
                {
                    if (MapBox.width > 0 && MapBox.height > 0)
                    {
                        _logicalFocusXY = new Vector2(MapBox.width * 0.5f, MapBox.height * 0.5f);
                    }
                    else
                    {
                        Vector3 p = mc.transform.position;
                        _logicalFocusXY = new Vector2(p.x, p.y);
                    }
                    _focusInitialized = true;
                }
            }

            return true;
        }

        private void CaptureOriginalCameraSettings()
        {
            if (_mainCamera == null || _hasCapturedOriginalCamera) return;
            _hasCapturedOriginalCamera = true;
            _origOrthographic = _mainCamera.orthographic;
            _origClearFlags = _mainCamera.clearFlags;
            _origBackgroundColor = _mainCamera.backgroundColor;
            _origCullingMask = _mainCamera.cullingMask;
            _origNearClip = _mainCamera.nearClipPlane;
            _origFarClip = _mainCamera.farClipPlane;
            _origFov = _mainCamera.fieldOfView;
            _origLocalPos = _mainCamera.transform.localPosition;
            _origLocalRot = _mainCamera.transform.localRotation;
        }

        private void CheckMapSizeChanged()
        {
            if (MapBox.width <= 0 || MapBox.height <= 0) return;
            if (MapBox.width != _lastKnownMapWidth || MapBox.height != _lastKnownMapHeight)
            {
                _lastKnownMapWidth = MapBox.width;
                _lastKnownMapHeight = MapBox.height;

                if (TabletopStageManager.Instance != null)
                {
                    TabletopStageManager.Instance.RebuildForMap(MapBox.width, MapBox.height);
                }
                if (PaperMapRenderer.Instance != null)
                {
                    PaperMapRenderer.Instance.RebuildForWorld();
                }
                if (CK3Terrain3DRenderer.Instance != null)
                {
                    CK3Terrain3DRenderer.Instance.RebuildForWorld();
                }
                if (CK3MapNameRenderer.Instance != null)
                {
                    CK3MapNameRenderer.Instance.RebuildForWorld();
                }
                if (CK3Props3DRenderer.Instance != null)
                {
                    CK3Props3DRenderer.Instance.RebuildForWorld();
                }
                ApplyZoomMaxLimit();
                _logicalFocusXY = new Vector2(MapBox.width * 0.5f, MapBox.height * 0.5f);
                _focusInitialized = true;
                SyncCameraPose(immediate: true, ignoreExternalTransform: true);
            }
        }

        private void UpdateOrbitAndKeyboardInput()
        {
            if (!TabletopConfig.Enabled)
            {
                _isOrbitDragging = false;
                return;
            }

            if (World.world == null || ScrollWindow.isWindowActive())
            {
                _isOrbitDragging = false;
                return;
            }

            bool pointerOverUi = TabletopControlUI.IsPointerOverControlUI();
            bool altHeld = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            bool orbitButtonDown = Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2);
            bool orbitButtonHeld = Input.GetMouseButton(1) || Input.GetMouseButton(2);

            if (altHeld && orbitButtonDown && !pointerOverUi && !World.world.isOverUI())
            {
                _isOrbitDragging = true;
                _lastOrbitMousePos = Input.mousePosition;
            }

            if (_isOrbitDragging)
            {
                if (!orbitButtonHeld)
                {
                    _isOrbitDragging = false;
                    TabletopConfig.SaveQuiet();
                }
                else
                {
                    Vector3 delta = Input.mousePosition - _lastOrbitMousePos;
                    _lastOrbitMousePos = Input.mousePosition;

                    if (Mathf.Abs(delta.x) > 0.01f)
                    {
                        TabletopConfig.SetYawImmediate(TabletopConfig.Yaw - delta.x * 0.28f);
                    }
                    if (Mathf.Abs(delta.y) > 0.01f)
                    {
                        float startPitch = TabletopConfig.AutoPitch ? _currentPitch : TabletopConfig.ManualPitch;
                        TabletopConfig.SetManualPitchImmediate(startPitch + delta.y * 0.18f);
                    }
                }
            }

            // Smooth Q / E keyboard yaw orbit when not typing in UI
            if (!IsTypingInUi())
            {
                float yawSpeed = 60.0f * Time.unscaledDeltaTime;
                if (Input.GetKey(KeyCode.Q))
                {
                    TabletopConfig.SetYawImmediate(TabletopConfig.Yaw + yawSpeed);
                }
                else if (Input.GetKey(KeyCode.E))
                {
                    TabletopConfig.SetYawImmediate(TabletopConfig.Yaw - yawSpeed);
                }
                if (Input.GetKeyUp(KeyCode.Q) || Input.GetKeyUp(KeyCode.E))
                {
                    TabletopConfig.SaveQuiet();
                }
            }
        }

        /// <summary>
        /// Handles pixel-locked 3D ray-plane mouse camera dragging on Z = MapPlaneZ.
        /// Returns true when 3D mode handled the drag (skipping vanilla 2D drag).
        /// </summary>
        public bool HandleMouseCameraDrag3D(MoveCamera mc)
        {
            if (!IsPerspectiveActive || mc == null || _mainCamera == null)
            {
                _isPanDragging = false;
                return false;
            }

            if (ControllableUnit.isControllingUnit())
            {
                _isPanDragging = false;
                return true;
            }

            MoveCamera.camera_drag_run = false;

            // Alt+drag is reserved for 3D camera orbit (yaw/pitch)
            bool altHeld = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            if (_isOrbitDragging || altHeld)
            {
                _isPanDragging = false;
                return true;
            }

            bool down = InputHelpers.GetMouseButtonDown(1) || InputHelpers.GetMouseButtonDown(2) ||
                        (InputHelpers.GetMouseButtonDown(0) && MapBox.isRenderMiniMap());
            bool held = InputHelpers.GetMouseButton(1) || InputHelpers.GetMouseButton(2);

            if (!held)
            {
                _isPanDragging = false;
                if (MoveCamera.camera_drag_activated && Time.frameCount > MoveCamera.camera_drag_activated_frame + 2)
                {
                    MoveCamera.camera_drag_activated = false;
                }
                return true;
            }

            if (down)
            {
                if (World.world.isOverUI() || TabletopControlUI.IsPointerOverControlUI())
                {
                    _isPanDragging = false;
                    return true;
                }

                Vector3 anchor;
                if (TabletopMath.TryScreenPointToMapPlane(_mainCamera, Input.mousePosition, out anchor, TabletopStageManager.MapPlaneZ))
                {
                    _panDragAnchorWorld = anchor;
                    _panDragStartScreenPos = Input.mousePosition;
                    _isPanDragging = true;
                }
            }

            if (!_isPanDragging)
            {
                return true;
            }

            Vector3 currentHit;
            if (!TabletopMath.TryScreenPointToMapPlane(_mainCamera, Input.mousePosition, out currentHit, TabletopStageManager.MapPlaneZ))
            {
                return true;
            }

            MoveCamera.camera_drag_run = true;

            Vector2 delta = new Vector2(
                _panDragAnchorWorld.x - currentHit.x,
                _panDragAnchorWorld.y - currentHit.y);

            float screenMovedSq = (Input.mousePosition - _panDragStartScreenPos).sqrMagnitude;
            if (screenMovedSq > 16.0f || delta.sqrMagnitude > 0.0625f)
            {
                MoveCamera.camera_drag_activated = true;
                MoveCamera.camera_drag_activated_frame = Time.frameCount;
            }

            if (delta.sqrMagnitude > 0.0004f)
            {
                Vector2 prevFocus = _logicalFocusXY;
                LogicalFocusXY = prevFocus + delta;
                Vector2 actualMoved = _logicalFocusXY - prevFocus;

                // Apply vanilla-like drag inertia
                if (actualMoved.magnitude > 0.01f)
                {
                    mc._move_velocity += actualMoved * 0.2f;
                    mc._mouse_controls_used_last = true;
                }
                else
                {
                    mc._move_velocity = Vector2.zero;
                }

                // Immediately apply new 3D camera pose so subsequent raycasts in the same frame stay locked
                SyncCameraPose(immediate: true, ignoreExternalTransform: true);
                if (World.world.nameplate_manager != null)
                {
                    World.world.nameplate_manager.update();
                }
            }

            return true;
        }

        /// <summary>
        /// Synchronizes the 3D perspective camera transform, projection, clip planes,
        /// culling mask, background color, and tabletop per-frame updates.
        /// Must run before MoveCamera.updateVisibleBounds() each frame.
        /// </summary>
        public void SyncCameraPose(bool immediate = false, bool ignoreExternalTransform = false)
        {
            if (!TryBindWorldCamera()) return;

            // Gentle Worldfall coexistence yield (per #20): if another mod intentionally hides MainCamera (cullingMask == 0),
            // pause overriding MainCamera and hide our tabletop until cullingMask becomes non-zero again.
            if (_mainCamera.cullingMask == 0)
            {
                _isYieldingToExternalCamera = true;
                return;
            }
            if (_isYieldingToExternalCamera)
            {
                _isYieldingToExternalCamera = false;
                immediate = true;
            }

            if (!TabletopConfig.Enabled)
            {
                if (_isPerspectiveActive)
                {
                    RestoreVanillaCamera();
                }
                if (TabletopStageManager.Instance != null)
                {
                    TabletopStageManager.Instance.UpdatePerFrame(_mainCamera.orthographicSize, Mathf.Max(64f, Mathf.Max(MapBox.width, MapBox.height)));
                }
                return;
            }

            bool sameTransform = (_moveCamera.transform == _mainCamera.transform);

            // Detect genuine external camera teleports (e.g. clicking a unit/city/notification or third-party mod)
            if (!ignoreExternalTransform)
            {
                if (sameTransform)
                {
                    if (_hasAppliedCamPos && (_mainCamera.transform.localPosition - _lastAppliedCamLocalPos).sqrMagnitude > 0.01f)
                    {
                        Vector3 extPos = _mainCamera.transform.localPosition;
                        LogicalFocusXY = new Vector2(extPos.x, extPos.y);
                    }
                }
                else
                {
                    Vector3 parentPos = _moveCamera.transform.position;
                    _logicalFocusXY = new Vector2(parentPos.x, parentPos.y);
                    _focusInitialized = true;
                }
            }

            float mapMaxDim = Mathf.Max(64.0f, Mathf.Max(EffectiveMapWidth, EffectiveMapHeight));
            _currentOrthoSize = Mathf.Max(10.0f, _mainCamera.orthographicSize);

            // Smooth pitch & yaw tracking
            float targetPitch = TabletopMath.ComputeTargetPitch(_currentOrthoSize, mapMaxDim);
            float targetYaw = TabletopConfig.Yaw;

            if (immediate || !_isPerspectiveActive)
            {
                _currentPitch = targetPitch;
                _currentYaw = targetYaw;
            }
            else
            {
                float dt = Mathf.Min(0.05f, Time.unscaledDeltaTime);
                float pitchLerp = 1.0f - Mathf.Exp(-9.5f * dt);
                float yawLerp = 1.0f - Mathf.Exp(-14.0f * dt);
                _currentPitch = Mathf.Lerp(_currentPitch, targetPitch, pitchLerp);
                _currentYaw = Mathf.LerpAngle(_currentYaw, targetYaw, yawLerp);
            }

            float fov = TabletopConfig.Fov;
            _currentDistance = TabletopMath.ComputeCameraDistance(_currentOrthoSize, fov);
            Quaternion camRot = TabletopMath.ComputeCameraRotation(_currentPitch, _currentYaw);
            Vector3 camLocalPos = TabletopMath.ComputeCameraPosition(
                _logicalFocusXY, _currentDistance, camRot, TabletopStageManager.MapPlaneZ);

            // Apply 3D perspective camera parameters
            _mainCamera.orthographic = false;
            _mainCamera.fieldOfView = fov;
            _mainCamera.nearClipPlane = Mathf.Clamp(_currentDistance * 0.015f, 0.35f, 10.0f);
            _mainCamera.farClipPlane = Mathf.Max(8000.0f, _currentDistance * 8.0f + mapMaxDim * 5.0f);
            _mainCamera.clearFlags = CameraClearFlags.SolidColor;
            _mainCamera.backgroundColor = TabletopStageManager.Instance != null
                ? TabletopStageManager.Instance.CurrentBackgroundColor
                : new Color(0.055f, 0.040f, 0.030f, 1.0f);

            int tabletopBit = 1 << TabletopStageManager.TabletopLayer;
            _mainCamera.cullingMask = CK3NativeEngine.IsActive ? tabletopBit : (_origCullingMask | tabletopBit);

            // Camera sits under CameraShake root (pos=(randX, randY, 0)), so writing localPosition
            // preserves vanilla screen shake automatically!
            if (sameTransform)
            {
                _mainCamera.transform.localPosition = camLocalPos;
                _mainCamera.transform.localRotation = camRot;
            }
            else
            {
                _mainCamera.transform.position = camLocalPos;
                _mainCamera.transform.rotation = camRot;
            }
            _lastAppliedCamLocalPos = camLocalPos;
            _hasAppliedCamPos = true;
            _isPerspectiveActive = true;

            SyncRenderedLightCanvas();

            if (TabletopStageManager.Instance != null)
            {
                TabletopStageManager.Instance.UpdatePerFrame(_currentOrthoSize, mapMaxDim);
            }
        }

        public void RestoreVanillaCamera()
        {
            _isPerspectiveActive = false;
            _isOrbitDragging = false;
            _isPanDragging = false;
            _hasAppliedCamPos = false;

            if (_mainCamera == null || !_hasCapturedOriginalCamera) return;

            _mainCamera.orthographic = true;
            _mainCamera.clearFlags = _origClearFlags;
            _mainCamera.backgroundColor = _origBackgroundColor;
            _mainCamera.cullingMask = _origCullingMask;
            _mainCamera.nearClipPlane = _origNearClip;
            _mainCamera.farClipPlane = Mathf.Max(_origFarClip, Mathf.Max(128f, MapBox.height * 1.1f));
            _mainCamera.fieldOfView = _origFov;

            if (_moveCamera != null && _moveCamera.transform == _mainCamera.transform)
            {
                _mainCamera.transform.localPosition = new Vector3(_logicalFocusXY.x, _logicalFocusXY.y, -0.5f);
                _mainCamera.transform.localRotation = Quaternion.identity;
            }
            else
            {
                _mainCamera.transform.localPosition = _origLocalPos;
                _mainCamera.transform.localRotation = _origLocalRot;
            }

            SyncRenderedLightCanvas();

            if (_moveCamera != null)
            {
                _moveCamera.orthographic_size_max = Mathf.Max(64f, Mathf.Max(MapBox.width, MapBox.height) * 1.1f);
                if (_mainCamera.orthographicSize > _moveCamera.orthographic_size_max)
                {
                    _mainCamera.orthographicSize = _moveCamera.orthographic_size_max;
                    _moveCamera.setTargetZoom(_moveCamera.orthographic_size_max);
                }
            }
        }

        private void HandleEnabledChanged()
        {
            ApplyZoomMaxLimit();
            if (TabletopConfig.Enabled)
            {
                SyncCameraPose(immediate: true, ignoreExternalTransform: true);
            }
            else
            {
                RestoreVanillaCamera();
            }
        }

        private void HandleVisualChanged()
        {
            if (TabletopConfig.Enabled)
            {
                SyncCameraPose(immediate: false);
            }
        }

        private void HandleConfigChanged()
        {
            ApplyZoomMaxLimit();
        }

        private static bool IsTypingInUi()
        {
            UnityEngine.EventSystems.EventSystem es = UnityEngine.EventSystems.EventSystem.current;
            if (es == null || es.currentSelectedGameObject == null) return false;
            return es.currentSelectedGameObject.GetComponent<UnityEngine.UI.InputField>() != null;
        }
    }
}
