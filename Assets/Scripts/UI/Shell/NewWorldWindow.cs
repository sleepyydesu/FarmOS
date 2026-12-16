// Scripts/UI/Shell/NewWorldWindow.cs
// Name, seed, difficulty → Create. Game mode is fixed to Survival for now; the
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
        public Button createButton;
        public Button cancelButton;

        /// <summary>(world name, seed text, difficulty)</summary>
        public event Action<string, string, Difficulty> CreateRequested;

        private Difficulty difficulty;

        private void Awake()
        {
            if (cancelButton != null) cancelButton.onClick.AddListener(window.Close);
            createButton.onClick.AddListener(() =>
            {
                string name = string.IsNullOrWhiteSpace(nameField.text) ? "New World" : nameField.text.Trim();
                CreateRequested?.Invoke(name, seedField.text, difficulty);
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
            window.Open();
            nameField.Select();
        }
    }
}
