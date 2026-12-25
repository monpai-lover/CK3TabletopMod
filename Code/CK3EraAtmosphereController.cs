using UnityEngine;

namespace CK3TabletopMod
{
    /// <summary>
    /// Tier 1 Plan A (#78): Era-driven dynamic atmosphere.
    /// Smoothly maps WorldBox world ages (World.world.era_manager) onto 6 global shader uniforms consumed by every CK3 shader:
    ///   _CK3SnowAmount, _CK3NightAmount, _CK3AgeTint, _CK3CloudShadowStrength, _CK3CloudShadowTex, _CK3SnowMaskTex.
    /// All values are initialised in Awake() to neutral defaults (snow 0, night 0, tint white, cloud 0.28) so shaders never render black
    /// before the first frame, and everything snaps back to neutral instantly when TabletopConfig.EnableEraAtmosphere is turned off.
    /// 0 GC per frame, ~6 SetGlobal* calls only when a value actually changed.
    /// </summary>
    public class CK3EraAtmosphereController : MonoBehaviour
    {
        public static CK3EraAtmosphereController Instance { get; private set; }

        private static readonly int PropSnowAmount = Shader.PropertyToID("_CK3SnowAmount");
        private static readonly int PropNightAmount = Shader.PropertyToID("_CK3NightAmount");
        private static readonly int PropAgeTint = Shader.PropertyToID("_CK3AgeTint");
        private static readonly int PropCloudStrength = Shader.PropertyToID("_CK3CloudShadowStrength");
        private static readonly int PropCloudTex = Shader.PropertyToID("_CK3CloudShadowTex");
        private static readonly int PropSnowMaskTex = Shader.PropertyToID("_CK3SnowMaskTex");

        private const float DefaultCloudStrength = 0.28f;
        private const float NightMaxVanilla = 0.6f;
        private const float BlendSpeed = 0.55f; // ~2s to settle on a new era

        private float _snow;
        private float _night;
        private Color _tint = Color.white;
        private float _cloud = DefaultCloudStrength;

        private float _appliedSnow = -9.0f;
        private float _appliedNight = -9.0f;
        private Color _appliedTint = new Color(-1.0f, -1.0f, -1.0f, 1.0f);
        private float _appliedCloud = -9.0f;

        private bool _texturesBound;
        private float _textureRetryTimer;
        private string _lastAgeId = string.Empty;

        public float SnowAmount { get { return _snow; } }
        public float NightAmount { get { return _night; } }
        public string CurrentAgeId { get { return _lastAgeId; } }

        private void Awake()
        {
            Instance = this;
            ForceApplyDefaults();
        }

        private void OnDestroy()
        {
            ForceApplyDefaults();
            if (Instance == this) Instance = null;
        }

        private void ForceApplyDefaults()
        {
            _snow = 0.0f;
            _night = 0.0f;
            _tint = Color.white;
            _cloud = DefaultCloudStrength;
            Shader.SetGlobalFloat(PropSnowAmount, 0.0f);
            Shader.SetGlobalFloat(PropNightAmount, 0.0f);
            Shader.SetGlobalColor(PropAgeTint, Color.white);
            Shader.SetGlobalFloat(PropCloudStrength, DefaultCloudStrength);
            _appliedSnow = 0.0f;
            _appliedNight = 0.0f;
            _appliedTint = Color.white;
            _appliedCloud = DefaultCloudStrength;
        }

        private void TryBindTextures()
        {
            if (_texturesBound) return;
            _textureRetryTimer -= Time.unscaledDeltaTime;
            if (_textureRetryTimer > 0.0f) return;
            _textureRetryTimer = 1.0f;

            TabletopStageManager stage = TabletopStageManager.Instance;
            if (stage == null || !stage.IsBundleLoaded) return;

            Texture2D cloud = TabletopAssets.Texture("CK3Tex_CloudShadow");
            Texture2D snow = TabletopAssets.Texture("CK3Tex_SnowMask");
            if (cloud != null) Shader.SetGlobalTexture(PropCloudTex, cloud);
            if (snow != null) Shader.SetGlobalTexture(PropSnowMaskTex, snow);
            _texturesBound = true; // one attempt after bundle load; older bundles degrade gracefully
        }

        private static void ResolveAgeTargets(string ageId, out float snow, out float night, out Color tint, out float cloud)
        {
            snow = 0.0f;
            night = 0.0f;
            tint = Color.white;
            cloud = DefaultCloudStrength;

            if (string.IsNullOrEmpty(ageId)) return;

            switch (ageId)
            {
                case "age_ice":
                    snow = 0.92f; night = 0.12f; tint = new Color(0.84f, 0.93f, 1.06f, 1.0f); cloud = 0.34f; break;
                case "age_despair":
                    snow = 0.55f; night = 0.48f; tint = new Color(0.78f, 0.83f, 0.93f, 1.0f); cloud = 0.46f; break;
                case "age_dark":
                    snow = 0.0f; night = 0.78f; tint = new Color(0.56f, 0.67f, 0.96f, 1.0f); cloud = 0.30f; break;
                case "age_moon":
                    snow = 0.0f; night = 0.62f; tint = new Color(0.73f, 0.85f, 1.0f, 1.0f); cloud = 0.30f; break;
                case "age_sun":
                    snow = 0.0f; night = 0.0f; tint = new Color(1.10f, 1.01f, 0.86f, 1.0f); cloud = 0.20f; break;
                case "age_wonders":
                case "age_wonder":
                    snow = 0.0f; night = 0.0f; tint = new Color(1.06f, 0.99f, 0.92f, 1.0f); cloud = 0.24f; break;
                case "age_ash":
                    snow = 0.0f; night = 0.30f; tint = new Color(1.02f, 0.73f, 0.58f, 1.0f); cloud = 0.52f; break;
                case "age_chaos":
                    snow = 0.0f; night = 0.26f; tint = new Color(1.02f, 0.67f, 0.63f, 1.0f); cloud = 0.50f; break;
                case "age_tears":
                    snow = 0.0f; night = 0.10f; tint = new Color(0.88f, 0.93f, 1.0f, 1.0f); cloud = 0.42f; break;
                case "age_hope":
                    snow = 0.0f; night = 0.0f; tint = new Color(1.0f, 1.02f, 0.98f, 1.0f); cloud = 0.26f; break;
                default:
                    break;
            }
        }

        private void LateUpdate()
        {
            TryBindTextures();

            float targetSnow = 0.0f;
            float targetNight = 0.0f;
            Color targetTint = Color.white;
            float targetCloud = DefaultCloudStrength;

            bool active = TabletopConfig.Enabled && TabletopConfig.EnableEraAtmosphere &&
                          !SmoothLoader.isLoading() && World.world != null && World.world.era_manager != null;

            if (active)
            {
                WorldAgeAsset age = World.world.era_manager.getCurrentAge();
                string ageId = age != null ? age.id : string.Empty;
                _lastAgeId = ageId;

                ResolveAgeTargets(ageId, out targetSnow, out targetNight, out targetTint, out targetCloud);

                // Natural vanilla day/night multiplier (0..0.6) still deepens the dusk even in daylight ages
                float vanillaNight = Mathf.Clamp01(World.world.era_manager.getNightMod() / NightMaxVanilla);
                if (vanillaNight > targetNight) targetNight = vanillaNight;
            }
            else if (!TabletopConfig.EnableEraAtmosphere || !TabletopConfig.Enabled)
            {
                // Instant clean reset (no lingering tint/snow when the toggle is off)
                if (_snow != 0.0f || _night != 0.0f || _tint != Color.white || !Mathf.Approximately(_cloud, DefaultCloudStrength))
                {
                    _snow = 0.0f;
                    _night = 0.0f;
                    _tint = Color.white;
                    _cloud = DefaultCloudStrength;
                }
                ApplyIfChanged();
                return;
            }

            float t = Mathf.Clamp01(Time.unscaledDeltaTime * BlendSpeed);
            _snow = Mathf.Lerp(_snow, targetSnow, t);
            _night = Mathf.Lerp(_night, targetNight, t);
            _tint = Color.Lerp(_tint, targetTint, t);
            _cloud = Mathf.Lerp(_cloud, targetCloud, t);

            ApplyIfChanged();
        }

        private void ApplyIfChanged()
        {
            if (Mathf.Abs(_snow - _appliedSnow) > 0.0015f)
            {
                _appliedSnow = _snow;
                Shader.SetGlobalFloat(PropSnowAmount, _snow);
            }
            if (Mathf.Abs(_night - _appliedNight) > 0.0015f)
            {
                _appliedNight = _night;
                Shader.SetGlobalFloat(PropNightAmount, _night);
            }
            if (Mathf.Abs(_tint.r - _appliedTint.r) > 0.002f || Mathf.Abs(_tint.g - _appliedTint.g) > 0.002f ||
                Mathf.Abs(_tint.b - _appliedTint.b) > 0.002f)
            {
                _appliedTint = _tint;
                Shader.SetGlobalColor(PropAgeTint, _tint);
            }
            if (Mathf.Abs(_cloud - _appliedCloud) > 0.0015f)
            {
                _appliedCloud = _cloud;
                Shader.SetGlobalFloat(PropCloudStrength, _cloud);
            }
        }
    }
}
