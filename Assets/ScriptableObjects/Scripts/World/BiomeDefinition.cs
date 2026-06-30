// ScriptableObjects/Scripts/World/BiomeDefinition.cs
// One asset per biome. Configure colors, terrain scale, and resource densities.
// Create via: Assets → Create → Game → Biome Definition
using UnityEngine;

[CreateAssetMenu(fileName = "BiomeDefinition", menuName = "Game/Biome Definition")]
public class BiomeDefinition : ScriptableObject
{
    [Header("Identity")]
    public string biomeName = "Unnamed Biome";
    public BiomeType biomeType;

    [Header("Terrain Colors")]
    [Tooltip("Color at the lowest elevations (water's edge, beaches).")]
    public Color lowColor   = Color.green;
    [Tooltip("Main ground color — most of the terrain.")]
    public Color midColor   = Color.green;
    [Tooltip("Color at cliffs and peaks.")]
    public Color highColor  = Color.gray;

    [Header("Terrain Shape")]
    [Tooltip("Multiplied against the global heightMultiplier. " +
             "< 1 = flatter (desert). > 1 = taller (mountains).")]
    [Range(0.05f, 3f)]
    public float heightScale = 1f;

    [Header("Resource Densities  (0 = none, 1 = maximum)")]
    [Range(0f, 1f)] public float treeDensity = 0.5f;
    [Range(0f, 1f)] public float rockDensity = 0.5f;

    // ── Helpers ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Returns the vertex color for a triangle at this normalised height (0–1).
    /// Uses two smooth blends: low→mid below 0.35, mid→high above 0.55.
    /// </summary>
    public Color SampleColor(float normalizedHeight)
    {
        if (normalizedHeight < 0.35f)
            return Color.Lerp(lowColor, midColor,
                              Mathf.SmoothStep(0f, 1f, normalizedHeight / 0.35f));

        if (normalizedHeight < 0.60f)
            return midColor;

        return Color.Lerp(midColor, highColor,
                          Mathf.SmoothStep(0f, 1f, (normalizedHeight - 0.60f) / 0.40f));
    }
}
