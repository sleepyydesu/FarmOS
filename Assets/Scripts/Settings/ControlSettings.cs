// Scripts/Settings/ControlSettings.cs
// Player-facing control options, PlayerPrefs-backed in the same shape as
// GraphicsSettings — separate file because "how sensitive is my mouse" is not a
// graphics question, and lumping them together is how an options store turns
// into a junk drawer.
using System;
using UnityEngine;

public static class ControlSettings
{
    private const string SensitivityKey = "Settings.MouseSensitivity";

    /// <summary>Matches PlayerCamera.mouseSensitivity's inspector default.</summary>
    public const float DefaultSensitivity = 0.1f;

    public const float MinSensitivity = 0.02f;
    public const float MaxSensitivity = 0.50f;

    public static event Action<float> OnSensitivityChanged;

    public static float MouseSensitivity
    {
        get => Mathf.Clamp(PlayerPrefs.GetFloat(SensitivityKey, DefaultSensitivity),
                           MinSensitivity, MaxSensitivity);
        set
        {
            float v = Mathf.Clamp(value, MinSensitivity, MaxSensitivity);
            PlayerPrefs.SetFloat(SensitivityKey, v);
            PlayerPrefs.Save();
            Apply();
            OnSensitivityChanged?.Invoke(v);
        }
    }

    /// <summary>
    /// Pushes the stored value onto the live camera. Called on change and when a
    /// world loads, because the camera is spawned per-session and starts from
    /// its prefab value rather than from prefs.
    /// </summary>
    public static void Apply()
    {
        if (PlayerCamera.Instance != null)
            PlayerCamera.Instance.mouseSensitivity = MouseSensitivity;
    }
}
