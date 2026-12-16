// Scripts/World/DayNightCycle.cs
// Drives a day/night cycle: rotates the sun (Directional Light) over time and
// transitions sun colour/intensity, ambient light, fog colour and skybox exposure
// through dawn → day → dusk → night. Boat Attack water reflections update
// automatically because they read the scene's directional light + sky.
//
// Setup:
//   1. Add this component to any GameObject (e.g. the existing "Directional Light",
//      or an empty "DayNightCycle" manager).
//   2. Assign `sun` to your Directional Light (auto-found if left empty).
//   3. Press play — sensible default gradients are built in code, so no further
//      wiring is required. Tweak the gradients/curve in the Inspector to taste.
using UnityEngine;

[ExecuteAlways]
public class DayNightCycle : MonoBehaviour
{
    [Header("References")]
    [Tooltip("Directional light used as the sun. Auto-found if left empty.")]
    public Light sun;
    [Tooltip("Optional skybox material whose _Exposure is lerped over the day. " +
             "Uses RenderSettings.skybox if left empty.")]
    public Material skyboxMaterial;

    [Header("Time")]
    [Tooltip("Length of a full 24h day in real seconds.")]
    public float dayLengthSeconds = 180f;
    [Range(0f, 1f)]
    [Tooltip("0 = midnight, 0.25 = sunrise, 0.5 = noon, 0.75 = sunset.")]
    public float timeOfDay = 0.3f;
    [Tooltip("Advance time automatically. Turn off to scrub manually with the slider.")]
    public bool play = true;

    [Header("Sun")]
    [Tooltip("Compass direction (yaw) the sun travels along, degrees.")]
    public float northOffset = 170f;
    public float maxSunIntensity = 1.3f;
    public Gradient sunColor;
    public AnimationCurve sunIntensity = AnimationCurve.EaseInOut(0, 0, 1, 1);

    [Header("Environment")]
    public Gradient ambientColor;
    public Gradient fogColor;
    [Tooltip("Also enable & drive RenderSettings.fog. Leave off if your scene controls fog elsewhere.")]
    public bool controlFog = false;
    [Tooltip("Skybox exposure at full day vs. full night.")]
    public float dayExposure = 1.1f;
    public float nightExposure = 0.25f;

    private static readonly int Exposure = Shader.PropertyToID("_Exposure");
    private float _baseSkyExposure = 1f;

    void OnEnable()
    {
        if (sun == null) sun = FindSun();
        BuildDefaultsIfEmpty();

        var sky = skyboxMaterial != null ? skyboxMaterial : RenderSettings.skybox;
        if (sky != null && sky.HasProperty(Exposure))
            _baseSkyExposure = sky.GetFloat(Exposure);
    }

    // ── Wallpaper world: the sun stands still where the player put it ──────
    public const string WallpaperSunDirectionPref = "farmos.wallpaper.sunDirection";

    public static DayNightCycle Instance { get; private set; }

    void Awake()
    {
        Instance = this;
        if (WallpaperWorld.IsActive)
        {
            play = false;
            northOffset = PlayerPrefs.GetFloat(WallpaperSunDirectionPref, northOffset);
        }
    }

    void OnDestroy() { if (Instance == this) Instance = null; }

    /// <summary>Settings (wallpaper world): where the sun is. Time is saved with the world; direction per PC.</summary>
    public void SetWallpaperSun(float time01, float directionDegrees)
    {
        timeOfDay = Mathf.Repeat(time01, 1f);
        northOffset = directionDegrees;
        PlayerPrefs.SetFloat(WallpaperSunDirectionPref, directionDegrees);
        Apply(timeOfDay);
    }

    void Update()
    {
        if (WallpaperWorld.IsActive) play = false;
        if (play && Application.isPlaying && dayLengthSeconds > 0.01f)
        {
            timeOfDay += Time.deltaTime / dayLengthSeconds;
            if (timeOfDay >= 1f) timeOfDay -= 1f;
        }
        Apply(timeOfDay);
    }

    private void Apply(float t)
    {
        if (sun != null)
        {
            // X rotation: t .25 -> 0 (rising on horizon), .5 -> 90 (overhead),
            // .75 -> 180 (setting), 0/1 -> 270 (below horizon = night).
            float sunAngle = t * 360f - 90f;
            sun.transform.rotation = Quaternion.Euler(sunAngle, northOffset, 0f);
            sun.color     = sunColor.Evaluate(t);
            sun.intensity = maxSunIntensity * Mathf.Clamp01(sunIntensity.Evaluate(t));
            // Sun is effectively off below the horizon.
            sun.enabled   = sun.intensity > 0.001f;
        }

        RenderSettings.ambientMode  = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = ambientColor.Evaluate(t);

        if (controlFog)
        {
            RenderSettings.fog = true;
            RenderSettings.fogColor = fogColor.Evaluate(t);
        }
        else
        {
            RenderSettings.fogColor = fogColor.Evaluate(t);
        }

        // Daylight factor: ~1 around noon, 0 at night, smooth through dawn/dusk.
        float day = Mathf.Clamp01(sunIntensity.Evaluate(t));
        var sky = skyboxMaterial != null ? skyboxMaterial : RenderSettings.skybox;
        if (sky != null && sky.HasProperty(Exposure))
            sky.SetFloat(Exposure, Mathf.Lerp(nightExposure, dayExposure, day) * _baseSkyExposure);
    }

    private static Light FindSun()
    {
        foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
            if (l.type == LightType.Directional) return l;
        return null;
    }

    private void BuildDefaultsIfEmpty()
    {
        if (sunColor == null || sunColor.colorKeys == null || sunColor.colorKeys.Length == 0)
        {
            sunColor = new Gradient();
            sunColor.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(0.10f, 0.12f, 0.25f), 0.00f), // midnight
                    new GradientColorKey(new Color(0.95f, 0.45f, 0.20f), 0.25f), // sunrise
                    new GradientColorKey(new Color(1.00f, 0.96f, 0.88f), 0.50f), // noon
                    new GradientColorKey(new Color(0.98f, 0.42f, 0.18f), 0.75f), // sunset
                    new GradientColorKey(new Color(0.10f, 0.12f, 0.25f), 1.00f), // midnight
                },
                new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(1, 1) });
        }

        if (ambientColor == null || ambientColor.colorKeys == null || ambientColor.colorKeys.Length == 0)
        {
            ambientColor = new Gradient();
            ambientColor.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(0.05f, 0.07f, 0.12f), 0.00f),
                    new GradientColorKey(new Color(0.35f, 0.30f, 0.32f), 0.25f),
                    new GradientColorKey(new Color(0.55f, 0.58f, 0.62f), 0.50f),
                    new GradientColorKey(new Color(0.35f, 0.28f, 0.30f), 0.75f),
                    new GradientColorKey(new Color(0.05f, 0.07f, 0.12f), 1.00f),
                },
                new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(1, 1) });
        }

        if (fogColor == null || fogColor.colorKeys == null || fogColor.colorKeys.Length == 0)
        {
            fogColor = new Gradient();
            fogColor.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(0.04f, 0.06f, 0.12f), 0.00f),
                    new GradientColorKey(new Color(0.85f, 0.62f, 0.50f), 0.25f),
                    new GradientColorKey(new Color(0.72f, 0.82f, 0.92f), 0.50f),
                    new GradientColorKey(new Color(0.85f, 0.55f, 0.45f), 0.75f),
                    new GradientColorKey(new Color(0.04f, 0.06f, 0.12f), 1.00f),
                },
                new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(1, 1) });
        }

        if (sunIntensity == null || sunIntensity.length == 0)
        {
            sunIntensity = new AnimationCurve(
                new Keyframe(0.00f, 0.00f),
                new Keyframe(0.23f, 0.00f),
                new Keyframe(0.30f, 0.60f),
                new Keyframe(0.50f, 1.00f),
                new Keyframe(0.70f, 0.60f),
                new Keyframe(0.77f, 0.00f),
                new Keyframe(1.00f, 0.00f));
        }
    }

    void Reset()
    {
        sun = FindSun();
        BuildDefaultsIfEmpty();
    }
}
