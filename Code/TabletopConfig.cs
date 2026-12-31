using System;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;

namespace CK3TabletopMod
{
    public enum TabletopTheme
    {
        EastAsianTGP = 0,
        WesternMedieval = 1
    }

    public enum TabletopDisplayMode
    {
        Always3D = 0,
        ZoomedOutCK3 = 1
    }

    public enum PaperMapMode
    {
        AutoZoomPaper = 0,
        AlwaysPaper = 1,
        Off = 2
    }

    public enum MapNameFontStyle
    {
        AutoByTheme = 0,
        EastAsianCalligraphy = 1,
        WesternKingScript = 2
    }

    public enum CloseUpTerrainStyle
    {
        CK3Terrain3D = 0,
        VanillaPixel = 1
    }

    [Serializable]
    public class TabletopSettingsData
    {
        public int ConfigVersion = 8;
        public bool Enabled = true;
        public bool PopulationLod = true;
        public bool PopulationPacing = true;
        public bool PopulationFastSave = true;
        public TabletopTheme Theme = TabletopTheme.EastAsianTGP;
        public TabletopDisplayMode DisplayMode = TabletopDisplayMode.Always3D;

        // Phase 2: CK3 Paper Map settings
        public PaperMapMode PaperMapMode = PaperMapMode.AutoZoomPaper;
        public float PaperPoliticalStrength = 0.78f;
        public float PaperTextureStrength = 0.88f;
        public float PaperZoomStartRatio = 0.22f;
        public float PaperZoomFullRatio = 0.44f;

        // Phase 2: CK3 Curved On-Map Realm Names
        public bool EnableCK3MapNames = true;
        public MapNameFontStyle MapNameFontStyle = MapNameFontStyle.AutoByTheme;
        public float MapNameScale = 1.0f;
        public float MapNameOpacity = 0.94f;

        // Phase 2: Vanilla WorldBox Bottom Toolbar toggle (visible by default; press Tab to collapse/expand)
        public bool HideVanillaToolbarIn3D = false;

        // Phase 3: CK3 Close-Up 3D Sculpted Terrain & Dynamic Ocean Water
        public CloseUpTerrainStyle CloseUpStyle = CloseUpTerrainStyle.CK3Terrain3D;
        public float Terrain3DElevationScale = 1.0f;

        // Phase 4 & 5: CK3 3D Natural Models & 3D Civilization Buildings
        public bool EnableCK3NaturalModels = true;
        public float Tree3DScale = 1.0f;
        public bool EnableCK3Cliffs = false;
        public bool EnableCK3Buildings = true;
        public float Building3DScale = 1.0f;

        // Tier 1 & 2: Era Atmosphere, Institutions & 3D Civilization Ships
        public bool EnableEraAtmosphere = true;
        public bool EnableInstitutions = true;
        public bool EnableCK3Ships = true;

        // Tier 4 & 5: Plan D 3D Warfare, Plan F Paper Map Decor, Hide 2D Units & Native CK3 Map Art Style
        public bool BattleTactics = true;
        public bool BattlePennants = true;
        public bool EnableCK3Warfare3D = true;
        public bool EnablePaperMapDecor = true;
        public bool HideVanillaUnitsInCK3Mode = false;
        public bool NativeMapPixelStyle = false;

        // Camera settings
        public bool AutoPitch = true;
        public float MinPitch = 10.0f;
        public float MaxPitch = 38.0f;
        public float ManualPitch = 34.0f;
        public float Yaw = 0.0f;
        public float Fov = 38.0f;
        public float MaxZoomMultiplier = 1.65f;

        // Visual & lighting tuning
        public float TableScaleMultiplier = 1.0f;
        public float DeskFrameShadowStrength = 0.85f;
        public float PaperBlendStrength = 0.22f;
        public float LightExposure = 1.0f;
        public float LightWarmth = 0.50f;
        public float CandleFlickerStrength = 1.0f;

        // ZoomedOutCK3 mode fade thresholds (fraction of map max dimension)
        public float ZoomFadeStartRatio = 0.22f;
        public float ZoomFadeEndRatio = 0.48f;

        // UI state
        public bool ShowControlWindow = false;
        public bool ShowCornerToggleButton = true;
    }

    public static class TabletopConfig
    {
        private static readonly object SyncLock = new object();
        private static TabletopSettingsData _current = new TabletopSettingsData();
        private static bool _suppressSave;
        private static string _settingsFilePath;

        public static event Action OnConfigChanged;
        public static event Action OnThemeChanged;
        public static event Action OnEnabledChanged;
        public static event Action OnVisualSettingsChanged;
        public static event Action OnPaperMapSettingsChanged;
        public static event Action OnMapNameSettingsChanged;
        public static event Action OnToolbarToggleChanged;
        public static event Action OnTerrain3DSettingsChanged;
        public static event Action OnProps3DSettingsChanged;

        public static TabletopSettingsData Current
        {
            get { return _current; }
        }

        public static bool Enabled
        {
            get { return _current.Enabled; }
            set
            {
                if (_current.Enabled == value) return;
                _current.Enabled = value;
                SaveAndNotify(enabledChanged: true, paperChanged: true, namesChanged: true, toolbarChanged: true, terrain3DChanged: true, props3DChanged: true);
            }
        }

        public static TabletopTheme Theme
        {
            get { return _current.Theme; }
            set
            {
                if (_current.Theme == value) return;
                _current.Theme = value;
                SaveAndNotify(themeChanged: true, visualChanged: true, paperChanged: true, namesChanged: true, terrain3DChanged: true, props3DChanged: true);
            }
        }

        public static TabletopDisplayMode DisplayMode
        {
            get { return _current.DisplayMode; }
            set
            {
                if (_current.DisplayMode == value) return;
                _current.DisplayMode = value;
                SaveAndNotify(visualChanged: true);
            }
        }

        public static PaperMapMode PaperMapMode
        {
            get { return _current.PaperMapMode; }
            set
            {
                if (_current.PaperMapMode == value) return;
                _current.PaperMapMode = value;
                SaveAndNotify(paperChanged: true, visualChanged: true);
            }
        }

        public static float PaperPoliticalStrength
        {
            get { return _current.PaperPoliticalStrength; }
            set
            {
                float clamped = Mathf.Clamp01(value);
                if (Mathf.Approximately(_current.PaperPoliticalStrength, clamped)) return;
                _current.PaperPoliticalStrength = clamped;
                SaveAndNotify(paperChanged: true);
            }
        }

        public static float PaperTextureStrength
        {
            get { return _current.PaperTextureStrength; }
            set
            {
                float clamped = Mathf.Clamp(value, 0.2f, 1.35f);
                if (Mathf.Approximately(_current.PaperTextureStrength, clamped)) return;
                _current.PaperTextureStrength = clamped;
                SaveAndNotify(paperChanged: true);
            }
        }

        public static bool EnableEraAtmosphere
        {
            get { return _current.EnableEraAtmosphere; }
            set
            {
                if (_current.EnableEraAtmosphere == value) return;
                _current.EnableEraAtmosphere = value;
                SaveAndNotify(visualChanged: true);
            }
        }

        public static bool EnableInstitutions
        {
            get { return _current.EnableInstitutions; }
            set
            {
                if (_current.EnableInstitutions == value) return;
                _current.EnableInstitutions = value;
                SaveAndNotify(namesChanged: true, paperChanged: true);
            }
        }

        public static bool EnableCK3Ships
        {
            get { return _current.EnableCK3Ships; }
            set
            {
                if (_current.EnableCK3Ships == value) return;
                _current.EnableCK3Ships = value;
                SaveAndNotify(props3DChanged: true);
            }
        }

        public static bool EnableCK3MapNames
        {
            get { return _current.EnableCK3MapNames; }
            set
            {
                if (_current.EnableCK3MapNames == value) return;
                _current.EnableCK3MapNames = value;
                SaveAndNotify(namesChanged: true);
            }
        }

        public static MapNameFontStyle MapNameFontStyle
        {
            get { return _current.MapNameFontStyle; }
            set
            {
                if (_current.MapNameFontStyle == value) return;
                _current.MapNameFontStyle = value;
                SaveAndNotify(namesChanged: true);
            }
        }

        public static float MapNameScale
        {
            get { return _current.MapNameScale; }
            set
            {
                float clamped = Mathf.Clamp(value, 0.65f, 1.50f);
                if (Mathf.Approximately(_current.MapNameScale, clamped)) return;
                _current.MapNameScale = clamped;
                SaveAndNotify(namesChanged: true);
            }
        }

        public static float MapNameOpacity
        {
            get { return _current.MapNameOpacity; }
            set
            {
                float clamped = Mathf.Clamp(value, 0.2f, 1.0f);
                if (Mathf.Approximately(_current.MapNameOpacity, clamped)) return;
                _current.MapNameOpacity = clamped;
                SaveAndNotify(namesChanged: true);
            }
        }

        public static bool HideVanillaToolbarIn3D
        {
            get { return _current.HideVanillaToolbarIn3D; }
            set
            {
                if (_current.HideVanillaToolbarIn3D == value) return;
                _current.HideVanillaToolbarIn3D = value;
                SaveAndNotify(toolbarChanged: true);
            }
        }

        public static CloseUpTerrainStyle CloseUpStyle
        {
            get { return _current.CloseUpStyle; }
            set
            {
                if (_current.CloseUpStyle == value) return;
                _current.CloseUpStyle = value;
                SaveAndNotify(terrain3DChanged: true, paperChanged: true);
            }
        }

        public static float Terrain3DElevationScale
        {
            get { return _current.Terrain3DElevationScale; }
            set
            {
                float clamped = Mathf.Clamp(value, 0.0f, 2.0f);
                if (Mathf.Approximately(_current.Terrain3DElevationScale, clamped)) return;
                _current.Terrain3DElevationScale = clamped;
                SaveAndNotify(terrain3DChanged: true, props3DChanged: true);
            }
        }

        public static bool EnableCK3NaturalModels
        {
            get { return _current.EnableCK3NaturalModels; }
            set
            {
                if (_current.EnableCK3NaturalModels == value) return;
                _current.EnableCK3NaturalModels = value;
                SaveAndNotify(props3DChanged: true);
            }
        }

        public static float Tree3DScale
        {
            get { return _current.Tree3DScale; }
            set
            {
                float clamped = Mathf.Clamp(value, 0.5f, 2.0f);
                if (Mathf.Approximately(_current.Tree3DScale, clamped)) return;
                _current.Tree3DScale = clamped;
                SaveAndNotify(props3DChanged: true);
            }
        }

        public static bool EnableCK3Cliffs
        {
            get { return _current.EnableCK3Cliffs; }
            set
            {
                if (_current.EnableCK3Cliffs == value) return;
                _current.EnableCK3Cliffs = value;
                SaveAndNotify(props3DChanged: true);
            }
        }

        public static bool EnableCK3Buildings
        {
            get { return _current.EnableCK3Buildings; }
            set
            {
                if (_current.EnableCK3Buildings == value) return;
                _current.EnableCK3Buildings = value;
                SaveAndNotify(props3DChanged: true);
            }
        }

        public static float Building3DScale
        {
            get { return _current.Building3DScale; }
            set
            {
                float clamped = Mathf.Clamp(value, 0.5f, 2.0f);
                if (Mathf.Approximately(_current.Building3DScale, clamped)) return;
                _current.Building3DScale = clamped;
                SaveAndNotify(props3DChanged: true);
            }
        }

        public static bool BattleTactics
        {
            get { return _current.BattleTactics; }
            set
            {
                if (_current.BattleTactics == value) return;
                _current.BattleTactics = value;
                SaveAndNotify();
            }
        }

        public static bool BattlePennants
        {
            get { return _current.BattlePennants; }
            set
            {
                if (_current.BattlePennants == value) return;
                _current.BattlePennants = value;
                SaveAndNotify();
            }
        }

        public static bool EnableCK3Warfare3D
        {
            get { return _current.EnableCK3Warfare3D; }
            set
            {
                if (_current.EnableCK3Warfare3D == value) return;
                _current.EnableCK3Warfare3D = value;
                SaveAndNotify(props3DChanged: true);
            }
        }

        public static bool EnablePaperMapDecor
        {
            get { return _current.EnablePaperMapDecor; }
            set
            {
                if (_current.EnablePaperMapDecor == value) return;
                _current.EnablePaperMapDecor = value;
                SaveAndNotify(paperChanged: true);
            }
        }

        public static bool HideVanillaUnitsInCK3Mode
        {
            get { return _current.HideVanillaUnitsInCK3Mode; }
            set
            {
                if (_current.HideVanillaUnitsInCK3Mode == value) return;
                _current.HideVanillaUnitsInCK3Mode = value;
                SaveAndNotify();
            }
        }

        public static bool NativeMapPixelStyle
        {
            get { return _current.NativeMapPixelStyle; }
            set
            {
                if (_current.NativeMapPixelStyle == value) return;
                _current.NativeMapPixelStyle = value;
                SaveAndNotify();
            }
        }

        public static bool AutoPitch
        {
            get { return _current.AutoPitch; }
            set
            {
                if (_current.AutoPitch == value) return;
                _current.AutoPitch = value;
                SaveAndNotify();
            }
        }

        public static float MinPitch
        {
            get { return _current.MinPitch; }
            set
            {
                float clamped = Mathf.Clamp(value, 0.0f, 45.0f);
                if (Mathf.Approximately(_current.MinPitch, clamped)) return;
                _current.MinPitch = clamped;
                if (_current.MaxPitch < clamped) _current.MaxPitch = clamped;
                SaveAndNotify();
            }
        }

        public static float MaxPitch
        {
            get { return _current.MaxPitch; }
            set
            {
                float clamped = Mathf.Clamp(value, 5.0f, 55.0f);
                if (Mathf.Approximately(_current.MaxPitch, clamped)) return;
                _current.MaxPitch = clamped;
                if (_current.MinPitch > clamped) _current.MinPitch = clamped;
                SaveAndNotify();
            }
        }

        public static float ManualPitch
        {
            get { return _current.ManualPitch; }
            set
            {
                float clamped = Mathf.Clamp(value, 0.0f, 55.0f);
                if (Mathf.Approximately(_current.ManualPitch, clamped)) return;
                _current.ManualPitch = clamped;
                SaveAndNotify();
            }
        }

        public static float Yaw
        {
            get { return _current.Yaw; }
            set
            {
                float wrapped = WrapAngle180(value);
                if (Mathf.Approximately(_current.Yaw, wrapped)) return;
                _current.Yaw = wrapped;
                SaveAndNotify();
            }
        }

        public static float Fov
        {
            get { return _current.Fov; }
            set
            {
                float clamped = Mathf.Clamp(value, 24.0f, 60.0f);
                if (Mathf.Approximately(_current.Fov, clamped)) return;
                _current.Fov = clamped;
                SaveAndNotify();
            }
        }

        public static float MaxZoomMultiplier
        {
            get { return _current.MaxZoomMultiplier; }
            set
            {
                float clamped = Mathf.Clamp(value, 1.1f, 2.8f);
                if (Mathf.Approximately(_current.MaxZoomMultiplier, clamped)) return;
                _current.MaxZoomMultiplier = clamped;
                SaveAndNotify();
            }
        }

        public static float TableScaleMultiplier
        {
            get { return _current.TableScaleMultiplier; }
            set
            {
                float clamped = Mathf.Clamp(value, 0.75f, 1.50f);
                if (Mathf.Approximately(_current.TableScaleMultiplier, clamped)) return;
                _current.TableScaleMultiplier = clamped;
                SaveAndNotify(visualChanged: true);
            }
        }

        public static float DeskFrameShadowStrength
        {
            get { return _current.DeskFrameShadowStrength; }
            set
            {
                float clamped = Mathf.Clamp(value, 0.0f, 1.5f);
                if (Mathf.Approximately(_current.DeskFrameShadowStrength, clamped)) return;
                _current.DeskFrameShadowStrength = clamped;
                SaveAndNotify(visualChanged: true);
            }
        }

        public static float PaperBlendStrength
        {
            get { return _current.PaperBlendStrength; }
            set
            {
                float clamped = Mathf.Clamp(value, 0.0f, 0.85f);
                if (Mathf.Approximately(_current.PaperBlendStrength, clamped)) return;
                _current.PaperBlendStrength = clamped;
                SaveAndNotify(visualChanged: true);
            }
        }

        public static float LightExposure
        {
            get { return _current.LightExposure; }
            set
            {
                float clamped = Mathf.Clamp(value, 0.5f, 1.8f);
                if (Mathf.Approximately(_current.LightExposure, clamped)) return;
                _current.LightExposure = clamped;
                SaveAndNotify(visualChanged: true);
            }
        }

        public static float LightWarmth
        {
            get { return _current.LightWarmth; }
            set
            {
                float clamped = Mathf.Clamp01(value);
                if (Mathf.Approximately(_current.LightWarmth, clamped)) return;
                _current.LightWarmth = clamped;
                SaveAndNotify(visualChanged: true);
            }
        }

        public static float CandleFlickerStrength
        {
            get { return _current.CandleFlickerStrength; }
            set
            {
                float clamped = Mathf.Clamp(value, 0.0f, 2.0f);
                if (Mathf.Approximately(_current.CandleFlickerStrength, clamped)) return;
                _current.CandleFlickerStrength = clamped;
                SaveAndNotify(visualChanged: true);
            }
        }

        public static bool ShowControlWindow
        {
            get { return _current.ShowControlWindow; }
            set
            {
                if (_current.ShowControlWindow == value) return;
                _current.ShowControlWindow = value;
                SaveQuiet();
            }
        }

        public static bool ShowCornerToggleButton
        {
            get { return _current.ShowCornerToggleButton; }
            set
            {
                if (_current.ShowCornerToggleButton == value) return;
                _current.ShowCornerToggleButton = value;
                SaveQuiet();
            }
        }

        public static void Initialize(string modFolderPath)
        {
            string persistentDir = Application.persistentDataPath;
            if (!string.IsNullOrEmpty(persistentDir))
            {
                _settingsFilePath = Path.Combine(persistentDir, "CK3TabletopMod_settings.json");
            }
            else if (!string.IsNullOrEmpty(modFolderPath))
            {
                _settingsFilePath = Path.Combine(modFolderPath, "user_settings.json");
            }

            LoadFromDisk();
        }

        public static void ResetView()
        {
            _suppressSave = true;
            try
            {
                _current.AutoPitch = true;
                _current.MinPitch = 10.0f;
                _current.MaxPitch = 38.0f;
                _current.ManualPitch = 34.0f;
                _current.Yaw = 0.0f;
                _current.Fov = 38.0f;
            }
            finally
            {
                _suppressSave = false;
            }
            SaveAndNotify(visualChanged: true);
        }

        public static void ResetAllToDefaults()
        {
            TabletopTheme prevTheme = _current.Theme;
            bool prevEnabled = _current.Enabled;
            bool showWin = _current.ShowControlWindow;
            _current = new TabletopSettingsData();
            _current.ShowControlWindow = showWin;
            SaveAndNotify(
                enabledChanged: prevEnabled != _current.Enabled,
                themeChanged: prevTheme != _current.Theme,
                visualChanged: true,
                paperChanged: true,
                namesChanged: true,
                toolbarChanged: true,
                terrain3DChanged: true,
                props3DChanged: true);
        }

        public static void SetYawImmediate(float yaw)
        {
            float wrapped = WrapAngle180(yaw);
            if (Mathf.Approximately(_current.Yaw, wrapped)) return;
            _current.Yaw = wrapped;
            Action handler = OnConfigChanged;
            if (handler != null) handler();
        }

        public static void SetManualPitchImmediate(float pitch)
        {
            float clamped = Mathf.Clamp(pitch, 0.0f, 55.0f);
            _current.AutoPitch = false;
            _current.ManualPitch = clamped;
            Action handler = OnConfigChanged;
            if (handler != null) handler();
        }

        public static void SaveQuiet()
        {
            if (_suppressSave || string.IsNullOrEmpty(_settingsFilePath)) return;
            lock (SyncLock)
            {
                try
                {
                    string dir = Path.GetDirectoryName(_settingsFilePath);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }
                    string json = JsonConvert.SerializeObject(_current, Formatting.Indented);
                    File.WriteAllText(_settingsFilePath, json);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[CK3TabletopMod] Failed to save settings: " + ex.Message);
                }
            }
        }

        private static void LoadFromDisk()
        {
            if (string.IsNullOrEmpty(_settingsFilePath) || !File.Exists(_settingsFilePath))
                return;

            lock (SyncLock)
            {
                try
                {
                    string json = File.ReadAllText(_settingsFilePath);
                    TabletopSettingsData loaded = JsonConvert.DeserializeObject<TabletopSettingsData>(json);
                    if (loaded != null)
                    {
                        if (loaded.ConfigVersion < 6)
                        {
                            // Upgrade smoothly from Phase 1-5 configs so #40 defaults take effect cleanly once
                            loaded.ConfigVersion = 6;
                            loaded.HideVanillaToolbarIn3D = true;
                            loaded.CloseUpStyle = CloseUpTerrainStyle.CK3Terrain3D;
                            loaded.Terrain3DElevationScale = 1.0f;
                            loaded.PaperMapMode = PaperMapMode.AutoZoomPaper;
                            loaded.PaperZoomStartRatio = 0.22f;
                            loaded.PaperZoomFullRatio = 0.44f;
                            loaded.EnableCK3MapNames = true;
                            loaded.EnableCK3NaturalModels = true;
                            loaded.Tree3DScale = 1.0f;
                            loaded.EnableCK3Cliffs = false;
                            loaded.EnableCK3Buildings = true;
                            loaded.Building3DScale = 1.0f;
                        }
                        if (loaded.ConfigVersion < 7)
                        {
                            // Never keep legacy auto-hidden 2D WorldBox units from older Lord Mode runs
                            loaded.ConfigVersion = 7;
                            loaded.HideVanillaUnitsInCK3Mode = false;
                        }
                        if (loaded.ConfigVersion < 8)
                        {
                            // Restore WorldBox vanilla bottom toolbar by default after rolling back Wanguo HUD
                            loaded.ConfigVersion = 8;
                            loaded.HideVanillaToolbarIn3D = false;
                            loaded.HideVanillaUnitsInCK3Mode = false;
                        }
                        Sanitize(loaded);
                        _current = loaded;
                        Debug.Log("[CK3TabletopMod] Loaded user settings from " + _settingsFilePath);
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[CK3TabletopMod] Failed to load user settings (using defaults): " + ex.Message);
                }
            }
        }

        private static void Sanitize(TabletopSettingsData data)
        {
            data.MinPitch = Mathf.Clamp(data.MinPitch, 0.0f, 45.0f);
            data.MaxPitch = Mathf.Clamp(data.MaxPitch, data.MinPitch, 55.0f);
            data.ManualPitch = Mathf.Clamp(data.ManualPitch, 0.0f, 55.0f);
            data.Yaw = WrapAngle180(data.Yaw);
            data.Fov = Mathf.Clamp(data.Fov, 24.0f, 60.0f);
            data.MaxZoomMultiplier = Mathf.Clamp(data.MaxZoomMultiplier, 1.1f, 2.8f);
            data.TableScaleMultiplier = Mathf.Clamp(data.TableScaleMultiplier, 0.75f, 1.50f);
            data.DeskFrameShadowStrength = Mathf.Clamp(data.DeskFrameShadowStrength, 0.0f, 1.5f);
            data.PaperBlendStrength = Mathf.Clamp(data.PaperBlendStrength, 0.0f, 0.85f);
            data.LightExposure = Mathf.Clamp(data.LightExposure, 0.5f, 1.8f);
            data.LightWarmth = Mathf.Clamp01(data.LightWarmth);
            data.CandleFlickerStrength = Mathf.Clamp(data.CandleFlickerStrength, 0.0f, 2.0f);
            data.ZoomFadeStartRatio = Mathf.Clamp(data.ZoomFadeStartRatio, 0.05f, 0.8f);
            data.ZoomFadeEndRatio = Mathf.Clamp(data.ZoomFadeEndRatio, data.ZoomFadeStartRatio + 0.05f, 1.5f);

            data.PaperPoliticalStrength = Mathf.Clamp01(data.PaperPoliticalStrength);
            data.PaperTextureStrength = Mathf.Clamp(data.PaperTextureStrength, 0.2f, 1.35f);
            data.PaperZoomStartRatio = Mathf.Clamp(data.PaperZoomStartRatio, 0.05f, 0.6f);
            data.PaperZoomFullRatio = Mathf.Clamp(data.PaperZoomFullRatio, data.PaperZoomStartRatio + 0.05f, 1.2f);
            data.MapNameScale = Mathf.Clamp(data.MapNameScale, 0.65f, 1.50f);
            data.MapNameOpacity = Mathf.Clamp(data.MapNameOpacity, 0.2f, 1.0f);
            data.Terrain3DElevationScale = Mathf.Clamp(data.Terrain3DElevationScale, 0.0f, 2.0f);
            data.Tree3DScale = Mathf.Clamp(data.Tree3DScale, 0.5f, 2.0f);
            data.Building3DScale = Mathf.Clamp(data.Building3DScale, 0.5f, 2.0f);
        }

        private static void SaveAndNotify(
            bool enabledChanged = false,
            bool themeChanged = false,
            bool visualChanged = false,
            bool paperChanged = false,
            bool namesChanged = false,
            bool toolbarChanged = false,
            bool terrain3DChanged = false,
            bool props3DChanged = false)
        {
            SaveQuiet();

            if (enabledChanged)
            {
                Action handler = OnEnabledChanged;
                if (handler != null) handler();
            }
            if (themeChanged)
            {
                Action handler = OnThemeChanged;
                if (handler != null) handler();
            }
            if (visualChanged)
            {
                Action handler = OnVisualSettingsChanged;
                if (handler != null) handler();
            }
            if (paperChanged)
            {
                Action handler = OnPaperMapSettingsChanged;
                if (handler != null) handler();
            }
            if (namesChanged)
            {
                Action handler = OnMapNameSettingsChanged;
                if (handler != null) handler();
            }
            if (toolbarChanged)
            {
                Action handler = OnToolbarToggleChanged;
                if (handler != null) handler();
            }
            if (terrain3DChanged)
            {
                Action handler = OnTerrain3DSettingsChanged;
                if (handler != null) handler();
            }
            if (props3DChanged)
            {
                Action handler = OnProps3DSettingsChanged;
                if (handler != null) handler();
            }
            Action changed = OnConfigChanged;
            if (changed != null) changed();
        }

        public static float WrapAngle180(float angle)
        {
            while (angle > 180.0f) angle -= 360.0f;
            while (angle < -180.0f) angle += 360.0f;
            return angle;
        }

        // =====================================================================
        // NeoModLoader default_config.json callbacks
        // =====================================================================

        public static void OnNmlEnabledChanged(bool value)
        {
            Enabled = value;
        }

        public static void OnNmlPopulationLodChanged(bool value)
        {
            // ResidentWorld latches this once per world. A running save always
            // writes its complete population, even after the switch is changed.
            if (_current.PopulationLod == value) return;
            _current.PopulationLod = value;
            SaveAndNotify();
        }

        public static void OnNmlPopulationFastSaveChanged(bool value)
        {
            if (_current.PopulationFastSave == value) return;
            _current.PopulationFastSave = value;
            SaveAndNotify();
        }

        public static void OnNmlPopulationPacingChanged(bool value)
        {
            if (_current.PopulationPacing == value) return;
            _current.PopulationPacing = value;
            if (!value) ResidentPacing.Release();
            SaveAndNotify();
        }

        public static void OnNmlThemeChanged(int index)
        {
            Theme = index == 1 ? TabletopTheme.WesternMedieval : TabletopTheme.EastAsianTGP;
        }

        public static void OnNmlDisplayModeChanged(int index)
        {
            DisplayMode = index == 1 ? TabletopDisplayMode.ZoomedOutCK3 : TabletopDisplayMode.Always3D;
        }

        public static void OnNmlPaperMapModeChanged(int index)
        {
            if (index == 1) PaperMapMode = PaperMapMode.AlwaysPaper;
            else if (index == 2) PaperMapMode = PaperMapMode.Off;
            else PaperMapMode = PaperMapMode.AutoZoomPaper;
        }

        public static void OnNmlEnableMapNamesChanged(bool value)
        {
            EnableCK3MapNames = value;
        }

        public static void OnNmlHideVanillaToolbarChanged(bool value)
        {
            HideVanillaToolbarIn3D = value;
        }

        public static void OnNmlCloseUpStyleChanged(int index)
        {
            CloseUpStyle = index == 1 ? CloseUpTerrainStyle.VanillaPixel : CloseUpTerrainStyle.CK3Terrain3D;
        }

        public static void OnNmlTerrainElevationChanged(float value)
        {
            Terrain3DElevationScale = value;
        }

        public static void OnNmlNaturalModelsChanged(bool value)
        {
            EnableCK3NaturalModels = value;
        }

        public static void OnNmlTreeScaleChanged(float value)
        {
            Tree3DScale = value;
        }

        public static void OnNmlCliffsChanged(bool value)
        {
            EnableCK3Cliffs = value;
        }

        public static void OnNmlBuildingsChanged(bool value)
        {
            EnableCK3Buildings = value;
        }

        public static void OnNmlBuildingScaleChanged(float value)
        {
            Building3DScale = value;
        }

        public static void OnNmlAutoPitchChanged(bool value)
        {
            AutoPitch = value;
        }

        public static void OnNmlManualPitchChanged(float value)
        {
            ManualPitch = value;
        }

        public static void OnNmlFovChanged(float value)
        {
            Fov = value;
        }

        public static void OnNmlPaperBlendChanged(float value)
        {
            PaperBlendStrength = value;
        }

        public static void OnNmlExposureChanged(float value)
        {
            LightExposure = value;
        }
    }
}
