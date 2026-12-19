// Scripts/UI/Shell/NewWorldWindow.cs
// Name, seed, difficulty, cheats → Create. Game mode is fixed to Survival for now; the
// Mode row is where a mode picker goes later.
using System;
using UnityEngine;
using UnityEngine.UI;

namespace FarmOS.Shell
{
    public class NewWorldWindow : MonoBehaviour
    {
        public ShellWindow window;
        public InputField nameField;
        public InputField seedField;
        public ShellCycler difficultyCycler;
        public Text modeText;
        [Tooltip("Off / On. On lets the host and operators use world-changing Terminal commands.")]
        public ShellCycler cheatsCycler;
        public Button createButton;
        public Button cancelButton;

        /// <summary>(world name, seed text, difficulty, allow cheats)</summary>
        public event Action<string, string, Difficulty, bool> CreateRequested;

        private Difficulty difficulty;
        private bool cheats;

        private void Awake()
        {
            if (cancelButton != null) cancelButton.onClick.AddListener(window.Close);
            createButton.onClick.AddListener(() =>
            {
                string name = string.IsNullOrWhiteSpace(nameField.text) ? "New World" : nameField.text.Trim();
                CreateRequested?.Invoke(name, seedField.text, difficulty, cheats);
            });
        }

        public void Open()
        {
            nameField.text = "";
            seedField.text = "";
            difficulty = DifficultySettings.LastUsed;
            difficultyCycler.Setup(new[] { "Easy", "Normal", "Hard" }, (int)difficulty,
                                   i => difficulty = (Difficulty)i);
            modeText.text = "Survival";
            cheats = false;
            if (cheatsCycler != null)
                cheatsCycler.Setup(new[] { "Off", "On" }, 0, i => cheats = i == 1);
            window.Open();
            nameField.Select();
        }
    }
}
