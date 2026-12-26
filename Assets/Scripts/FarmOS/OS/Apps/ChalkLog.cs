// FarmOS — a scrolling chalkboard of coloured lines: the code console and the
// Terminal's output. Always scrolls to the newest line.
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace FarmOS.OS.Apps
{
    public class ChalkLog : MonoBehaviour
    {
        public ScrollRect scroll;
        public Text text;
        public int maxLines = 200;

        // One Text can draw about 16,000 characters.
        private const int MaxChars = 14000;

        /// <summary>Swap in a list that outlives the window to keep its scrollback.</summary>
        public List<string> Lines { get; set; } = new List<string>();

        public void Add(string line, Color color)
        {
            string hex = ColorUtility.ToHtmlStringRGB(color);
            foreach (string part in (line ?? "").Split('\n'))
                Lines.Add($"<color=#{hex}>{part.Replace("<", "‹").Replace(">", "›")}</color>");
            Redraw();
        }

        public void Clear() { Lines.Clear(); Redraw(); }

        public void Redraw()
        {
            int from = Lines.Count, chars = 0;
            while (from > 0 && Lines.Count - from < maxLines && (chars += Lines[from - 1].Length + 1) < MaxChars) from--;
            if (from > 0) Lines.RemoveRange(0, from);
            text.text = string.Join("\n", Lines);
            if (isActiveAndEnabled) StartCoroutine(CoToBottom());
        }

        private void OnEnable() => StartCoroutine(CoToBottom());

        private IEnumerator CoToBottom()
        {
            yield return null;   // the layout grows first
            scroll.verticalNormalizedPosition = 0f;
        }
    }
}
