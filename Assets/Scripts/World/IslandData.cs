// Scripts/World/IslandData.cs
// Represents one island as a plateau with a coastal slope.
// Interior (within inner radius) sits at a flat peakHeight so noise can create
// real hills rather than being drowned out by a Gaussian gradient.
// The outer ring (falloffFactor fraction of radius) slopes smoothly to sea level.
using UnityEngine;

[System.Serializable]
public class IslandData
{
    [Header("Placement")]
    [Tooltip("World-space XZ centre of this island.")]
    public Vector2 center;

    [Tooltip("Total radius including the coastal slope.")]
    public float radius = 200f;

    [Header("Shape")]
    [Tooltip("Normalised height of the flat plateau interior (0-1).")]
    [Range(0.1f, 1f)]
    public float peakHeight = 0.7f;

    [Tooltip("Fraction of the radius used for the coastal slope (0 = no slope / cliff, 1 = full Gaussian dome).\n" +
             "0.40 = inner 60% is flat plateau, outer 40% slopes to the sea.")]
    [Range(0.05f, 0.95f)]
    public float falloffFactor = 0.40f;

    /// <summary>
    /// Plateau height at a world XZ position.
    /// Returns peakHeight across the flat interior, smoothly drops to 0 at the coast.
    /// </summary>
    public float GetHeightAt(float worldX, float worldZ)
    {
        float dx   = worldX - center.x;
        float dz   = worldZ - center.y;
        float dist = Mathf.Sqrt(dx * dx + dz * dz);

        if (dist >= radius) return 0f;

        float t          = dist / radius;          // 0 = centre, 1 = edge
        float slopeStart = 1f - falloffFactor;     // e.g. 0.60 for falloffFactor=0.40

        if (t <= slopeStart) return peakHeight;    // flat interior

        // Smooth costal slope: peakHeight → 0 over the outer falloffFactor fraction
        float slopeT = (t - slopeStart) / falloffFactor;
        return peakHeight * (1f - Mathf.SmoothStep(0f, 1f, slopeT));
    }

    /// <summary>
    /// Returns true when the world XZ point is within the island's hard radius.
    /// Used to distinguish inland water (inside) from ocean (outside).
    /// </summary>
    public bool Contains(float worldX, float worldZ)
    {
        float dx = worldX - center.x;
        float dz = worldZ - center.y;
        return dx * dx + dz * dz <= radius * radius;
    }

    // ── Gizmo helper ─────────────────────────────────────────────────────────

    public void DrawGizmo(Color col)
    {
#if UNITY_EDITOR
        UnityEditor.Handles.color = col;
        UnityEditor.Handles.DrawWireDisc(
            new Vector3(center.x, 0, center.y), Vector3.up, radius);
#endif
    }
}
