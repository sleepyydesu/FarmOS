// Scripts/UI/Shell/ShellCycler.cs
// "<  Value  >" picker. Kept instead of Unity's Dropdown for the same reason the
// old menu used one: no Template/Viewport/Mask hierarchy to get wrong.
using System;
using UnityEngine;
using UnityEngine.UI;

namespace FarmOS.Shell
{
    public class ShellCycler : MonoBehaviour
    {
        public Button previousButton;
        public Button nextButton;
        public Text valueText;

        private string[] options = Array.Empty<string>();
        private int index;
        private Action<int> onChanged;

        private void Awake()
        {
            previousButton.onClick.AddListener(() => Step(-1));
            nextButton.onClick.AddListener(() => Step(+1));
        }

        public void Setup(string[] newOptions, int initialIndex, Action<int> changed)
        {
            options = newOptions ?? Array.Empty<string>();
            index = options.Length == 0 ? 0 : Mathf.Clamp(initialIndex, 0, options.Length - 1);
            onChanged = changed;
            Refresh();
        }

        public int Index => index;

        private void Step(int dir)
        {
            if (options.Length == 0) return;
            index = (index + dir + options.Length) % options.Length;
            Refresh();
            onChanged?.Invoke(index);
        }

        private void Refresh() => valueText.text = options.Length > 0 ? options[index] : "";
    }
}
