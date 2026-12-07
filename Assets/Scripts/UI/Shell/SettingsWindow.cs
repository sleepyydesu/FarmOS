// Scripts/UI/Shell/SettingsWindow.cs
using UnityEngine;
using UnityEngine.UI;

namespace FarmOS.Shell
{
    public class SettingsWindow : MonoBehaviour
    {
        public ShellWindow window;
        public ShellCycler foliageCycler;
        public ShellCycler autosaveCycler;
        public Text autosaveLabel;
        public ShellCycler sensitivityCycler;

        [Header("Wallpaper world only")]
        public GameObject wallpaperGroup;
        public ShellCycler timeOfDayCycler;
        public ShellCycler sunDirectionCycler;
        public float heightNormal = 300f;
        public float heightWallpaper = 452f;

        private static readonly string[] TimeNames  = { "Sunrise", "Morning", "Noon", "Afternoon", "Sunset", "Night" };
        private static readonly float[]  TimeValues = { 0.27f, 0.36f, 0.5f, 0.62f, 0.73f, 0.95f };
        private static readonly string[] DirectionNames  = { "North", "North-east", "East", "South-east", "South", "South-west", "West", "North-west" };
        private static readonly float[]  DirectionValues = { 0f, 45f, 90f, 135f, 180f, 225f, 270f, 315f };

        // Same steps as PauseMenu.
        private static readonly float[]  SensitivityValues = { 0.04f, 0.07f, 0.10f, 0.15f, 0.22f, 0.32f };
        private static readonly string[] SensitivityNames  =
            { "Very low", "Low", "Normal", "High", "Very high", "Extreme" };

        public void Open()
        {
            foliageCycler.Setup(new[] { "Off", "Low", "Medium", "High", "Very high" },
                (int)GraphicsSettings.FoliageQuality,
                i => GraphicsSettings.FoliageQuality = (FoliageQuality)i);

            autosaveLabel.text =
                $"Autosave (every {Mathf.RoundToInt(SaveManager.AutosaveIntervalSeconds / 60f)} min)";
            autosaveCycler.Setup(new[] { "Off", "On" },
                SaveManager.AutosaveEnabled ? 1 : 0,
                i => SaveManager.AutosaveEnabled = i == 1);

            sensitivityCycler.Setup(SensitivityNames, NearestSensitivityStep(),
                i => ControlSettings.MouseSensitivity = SensitivityValues[i]);

            // Sun controls exist only in the wallpaper world, where time stands still.
            DayNightCycle sun = DayNightCycle.Instance;
            bool wallpaper = WallpaperWorld.IsActive && sun != null;
            if (wallpaperGroup != null)
            {
                wallpaperGroup.SetActive(wallpaper);
                var rt = (RectTransform)window.transform;
                rt.sizeDelta = new Vector2(rt.sizeDelta.x, wallpaper ? heightWallpaper : heightNormal);
            }
            if (wallpaper)
            {
                int ti = Nearest(TimeValues, sun.timeOfDay);
                int di = Nearest(DirectionValues, Mathf.Repeat(sun.northOffset, 360f));
                timeOfDayCycler.Setup(TimeNames, ti, i =>
                    sun.SetWallpaperSun(TimeValues[i], DirectionValues[sunDirectionCycler.Index]));
                sunDirectionCycler.Setup(DirectionNames, di, i =>
                    sun.SetWallpaperSun(sun.timeOfDay, DirectionValues[i]));
            }

            window.Open();
        }

        private static int Nearest(float[] values, float v)
        {
            int best = 0;
            for (int i = 1; i < values.Length; i++)
                if (Mathf.Abs(values[i] - v) < Mathf.Abs(values[best] - v)) best = i;
            return best;
        }

        private static int NearestSensitivityStep()
        {
            float current = ControlSettings.MouseSensitivity;
            int best = 2;
            float bestDelta = float.MaxValue;
            for (int i = 0; i < SensitivityValues.Length; i++)
            {
                float d = Mathf.Abs(SensitivityValues[i] - current);
                if (d < bestDelta) { bestDelta = d; best = i; }
            }
            return best;
        }
    }
}
