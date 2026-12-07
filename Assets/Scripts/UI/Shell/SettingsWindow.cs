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

            window.Open();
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
