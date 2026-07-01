// Scripts/Settings/GraphicsSettings.cs
// Small persistent (PlayerPrefs-backed) store for player-facing graphics options.
// First and only setting today is FoliageQuality (see FoliageScatter.cs for how it's
// consumed) — designed so more options (view distance, shadows, etc.) can be added
// the same way later without needing a new pattern.
using System;
using UnityEngine;

/// <summary>
/// Off = no ground-detail scattering at all (best perf).
/// Low/Medium/High/VeryHigh trade sample density + spawn chance for lushness.
/// </summary>
public enum FoliageQuality
{
    Off = 0,
    Low = 1,
    Medium = 2,
    High = 3,
    VeryHigh = 4,
}

public static class GraphicsSettings
{
    const string FoliageQualityKey = "Settings.FoliageQuality";

    // High by default — the world reads as noticeably emptier than intended at lower
    // densities, so we ship lush and let players with weaker hardware turn it down.
    const FoliageQuality DefaultFoliageQuality = FoliageQuality.High;

    public static event Action<FoliageQuality> OnFoliageQualityChanged;

    public static FoliageQuality FoliageQuality
    {
        get => (FoliageQuality)PlayerPrefs.GetInt(FoliageQualityKey, (int)DefaultFoliageQuality);
        set
        {
            if (value == FoliageQuality) return;
            PlayerPrefs.SetInt(FoliageQualityKey, (int)value);
            PlayerPrefs.Save();
            OnFoliageQualityChanged?.Invoke(value);
        }
    }
}
