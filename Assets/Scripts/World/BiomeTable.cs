// Scripts/World/BiomeTable.cs
// Holds all 9 BiomeDefinitions in a 3×3 Temperature × Humidity grid and
// provides bilinearly-interpolated color and height-scale sampling.
//
// Temperature axis:  noise value 0 = HOT,   1 = COLD
// Humidity axis:     noise value 0 = DRY,   1 = WET
//
// Bilinear interpolation means biome borders blend smoothly — no hard seams.
// The flat-shaded per-triangle coloring still gives the low-poly stepped look.
using UnityEngine;

public class BiomeTable : MonoBehaviour
{
    [Header("Hot row  (temp noise 0.0 – 0.33)")]
    public BiomeDefinition hotDry;     // Desert
    public BiomeDefinition hotMid;     // Savanna
    public BiomeDefinition hotWet;     // Jungle

    [Header("Mild row  (temp noise 0.33 – 0.67)")]
    public BiomeDefinition mildDry;    // Grassland
    public BiomeDefinition mildMid;    // Forest  ← starter biome
    public BiomeDefinition mildWet;    // Wetlands

    [Header("Cold row  (temp noise 0.67 – 1.0)")]
    public BiomeDefinition coldDry;    // Rocky Flats
    public BiomeDefinition coldMid;    // Tundra
    public BiomeDefinition coldWet;    // Frozen Lake

    // ── Public sampling ───────────────────────────────────────────────────────

    /// <summary>
    /// Bilinearly sample the terrain color at (temp, humidity, normalizedHeight).
    /// temp/humidity are raw noise values 0–1.
    /// </summary>
    public Color SampleColor(float temp, float humidity, float normalizedHeight)
    {
        GetGridWeights(temp, humidity,
            out int r0, out int r1, out float rf,
            out int c0, out int c1, out float cf);

        Color c00 = Get(r0, c0)?.SampleColor(normalizedHeight) ?? Color.white;
        Color c10 = Get(r1, c0)?.SampleColor(normalizedHeight) ?? Color.white;
        Color c01 = Get(r0, c1)?.SampleColor(normalizedHeight) ?? Color.white;
        Color c11 = Get(r1, c1)?.SampleColor(normalizedHeight) ?? Color.white;

        return Color.Lerp(
            Color.Lerp(c00, c10, rf),
            Color.Lerp(c01, c11, rf),
            cf);
    }

    /// <summary>
    /// Bilinearly sample the height scale multiplier at (temp, humidity).
    /// Multiply the raw noise height by this before applying the global heightMultiplier.
    /// </summary>
    public float SampleHeightScale(float temp, float humidity)
    {
        GetGridWeights(temp, humidity,
            out int r0, out int r1, out float rf,
            out int c0, out int c1, out float cf);

        float s00 = Get(r0, c0)?.heightScale ?? 1f;
        float s10 = Get(r1, c0)?.heightScale ?? 1f;
        float s01 = Get(r0, c1)?.heightScale ?? 1f;
        float s11 = Get(r1, c1)?.heightScale ?? 1f;

        return Mathf.Lerp(
            Mathf.Lerp(s00, s10, rf),
            Mathf.Lerp(s01, s11, rf),
            cf);
    }

    /// <summary>Returns the dominant BiomeDefinition at (temp, humidity).</summary>
    public BiomeDefinition GetDominant(float temp, float humidity)
    {
        // temp: 0=hot, 1=cold  →  row 0, 1, 2
        int row = temp < 0.33f ? 0 : temp < 0.67f ? 1 : 2;
        // humidity: 0=dry, 1=wet  →  col 0, 1, 2
        int col = humidity < 0.33f ? 0 : humidity < 0.67f ? 1 : 2;
        return Get(row, col);
    }

    // ── Internals ─────────────────────────────────────────────────────────────

    // row 0 = hot, row 1 = mild, row 2 = cold
    // col 0 = dry, col 1 = mid,  col 2 = wet
    private BiomeDefinition Get(int row, int col)
    {
        return (row * 3 + col) switch
        {
            0 => hotDry,
            1 => hotMid,
            2 => hotWet,
            3 => mildDry,
            4 => mildMid,
            5 => mildWet,
            6 => coldDry,
            7 => coldMid,
            8 => coldWet,
            _ => mildMid,
        };
    }

    /// <summary>
    /// Maps continuous temp/humidity values to fractional grid coordinates
    /// and returns the four surrounding cell indices plus blend fractions.
    /// </summary>
    private static void GetGridWeights(
        float temp, float humidity,
        out int r0, out int r1, out float rf,
        out int c0, out int c1, out float cf)
    {
        // Temperature: 0=hot→row0, 1=cold→row2  (maps 0-1 to 0-2)
        float tg = Mathf.Clamp01(temp) * 2f;
        r0 = Mathf.Clamp(Mathf.FloorToInt(tg), 0, 2);
        r1 = Mathf.Clamp(r0 + 1, 0, 2);
        rf = tg - r0;

        // Humidity: 0=dry→col0, 1=wet→col2
        float hg = Mathf.Clamp01(humidity) * 2f;
        c0 = Mathf.Clamp(Mathf.FloorToInt(hg), 0, 2);
        c1 = Mathf.Clamp(c0 + 1, 0, 2);
        cf = hg - c0;
    }
}
