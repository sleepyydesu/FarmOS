// Scripts/World/UnderwaterVolume.cs
// Activates a URP post-process Volume when the player is underwater
// (WorldWaterPlane.IsUnderwater). Blends in a blue tint + darkness + vignette.
//
// Setup: just add this component to a GameObject. A global Volume and a profile
// with the right overrides are created in code if you don't supply your own, so
// no manual Volume-override wiring is needed. Tune the "Look" fields to taste.
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public class UnderwaterVolume : MonoBehaviour
{
    [Tooltip("Leave empty to create/use a Volume on this GameObject.")]
    public Volume underwaterVolume;

    [Header("Transition")]
    [Tooltip("How fast the effect fades in/out when entering/leaving water.")]
    public float blendSpeed = 4f;

    [Header("Look (used when a profile is built in code)")]
    public Color waterTint = new Color(0.30f, 0.55f, 0.75f);
    [Range(-100f, 100f)] public float saturation = -20f;
    [Range(-5f, 5f)] public float exposure = -0.7f;
    [Range(-100f, 100f)] public float contrast = 10f;
    public Color vignetteColor = new Color(0.02f, 0.10f, 0.18f);
    [Range(0f, 1f)] public float vignetteIntensity = 0.45f;

    private float _targetWeight;

    void Awake()
    {
        if (underwaterVolume == null)
            underwaterVolume = GetComponent<Volume>();
        if (underwaterVolume == null)
            underwaterVolume = gameObject.AddComponent<Volume>();

        underwaterVolume.isGlobal = true;
        underwaterVolume.weight   = 0f;
        // Win over the scene's Global Volume while active.
        underwaterVolume.priority = Mathf.Max(underwaterVolume.priority, 10f);

        if (NeedsProfile())
            BuildProfile();
    }

    void Update()
    {
        if (underwaterVolume == null) return;

        _targetWeight = WorldWaterPlane.IsUnderwater ? 1f : 0f;
        underwaterVolume.weight = Mathf.MoveTowards(
            underwaterVolume.weight, _targetWeight, blendSpeed * Time.deltaTime);
    }

    private bool NeedsProfile()
    {
        var p = underwaterVolume.sharedProfile;
        return p == null || p.components == null || p.components.Count == 0;
    }

    private void BuildProfile()
    {
        var profile = ScriptableObject.CreateInstance<VolumeProfile>();
        profile.name = "UnderwaterProfile (runtime)";

        var color = profile.Add<ColorAdjustments>(true);
        color.colorFilter.overrideState = true;
        color.colorFilter.value = waterTint;
        color.saturation.overrideState = true;
        color.saturation.value = saturation;
        color.postExposure.overrideState = true;
        color.postExposure.value = exposure;
        color.contrast.overrideState = true;
        color.contrast.value = contrast;

        var vignette = profile.Add<Vignette>(true);
        vignette.color.overrideState = true;
        vignette.color.value = vignetteColor;
        vignette.intensity.overrideState = true;
        vignette.intensity.value = vignetteIntensity;
        vignette.smoothness.overrideState = true;
        vignette.smoothness.value = 0.6f;

        underwaterVolume.profile = profile;
    }
}
