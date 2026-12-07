// Scripts/FarmOS/Core/LaptopBattery.cs
// The player's laptop charge. Laptop apps (IDE, Browser, Upgrades) drain it
// while they're open on the desktop; at 0 they're covered by a "Low battery"
// overlay and can't be used. System things (Settings, Save, Quit) never need it.
//
// CHARGING: there is no power system yet. A charger block (or anything else
// that should top the laptop up) sets IsCharging = true while it's connected.
// Until that exists, F9 refills it in the editor and development builds.
//
// Not saved with the world yet — every session starts full.
using UnityEngine;

namespace FarmOS
{
    public static class LaptopBattery
    {
        /// <summary>Charge, 0..1.</summary>
        public static float Level01 { get; private set; } = 1f;

        /// <summary>Set by whatever is charging the laptop.</summary>
        public static bool IsCharging { get; set; }

        /// <summary>Seconds of app use from full to empty.</summary>
        public static float SecondsOfUse = 30f * 60f;

        /// <summary>Seconds on a charger from empty to full.</summary>
        public static float SecondsToCharge = 5f * 60f;

        public static bool IsDead => Level01 <= 0f;
        public static int Percent => Mathf.CeilToInt(Level01 * 100f);

        /// <summary>Advance by <paramref name="dt"/> seconds. <paramref name="inUse"/> = an app is open on screen.</summary>
        public static void Tick(float dt, bool inUse)
        {
            if (IsCharging)
                Level01 = Mathf.Min(1f, Level01 + dt / Mathf.Max(1f, SecondsToCharge));
            else if (inUse)
                Level01 = Mathf.Max(0f, Level01 - dt / Mathf.Max(1f, SecondsOfUse));
        }

        public static void Set(float level01) => Level01 = Mathf.Clamp01(level01);
    }
}
