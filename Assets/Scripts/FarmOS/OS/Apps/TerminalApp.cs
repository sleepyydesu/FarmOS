// FarmOS — Terminal app: type server commands on the laptop.
//
//   > time day
//   Time set to 07:12.
//
// Every line goes to the server (CommandManager.Run), which checks that you are
// an operator and that cheats are on before it does anything, and answers line
// by line. Only "clear" is handled here.
//
// Keys: Enter runs, Up / Down walk the history, Tab completes a command or a
// game rule name.
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace FarmOS.OS.Apps
{
    public class TerminalApp : MonoBehaviour
    {
        private static TerminalApp instance;

        // Kept across closing and reopening the window, like a real shell's scrollback.
        private static readonly List<string> lines = new List<string>();
        private static readonly List<string> history = new List<string>();
        private const int MaxLines = 400;
        private const int MaxHistory = 50;

        public static void Open(FarmDesktop desktop)
        {
            if (instance != null) { instance.window.Restore(); instance.FocusInput(); return; }
            FarmWindow win = desktop.CreateWindow(">_", "Terminal", new Vector2(760f, 480f));
            instance = win.Content.gameObject.AddComponent<TerminalApp>();
            instance.window = win;
            win.Closed += () =>
            {
                CommandManager.Output -= instance.OnOutput;
                CommandManager.StateChanged -= instance.RefreshStatus;
                instance = null;
            };
            instance.Build();
        }

        private FarmWindow window;
        private Text statusText;
        private ScrollRect outputScroll;
        private Text outputText;
        private InputField input;
        private int historyIndex = -1;
        private bool submitLock;

        private void Build()
        {
            Transform c = window.Content;

            statusText = FarmUI.Label(c, "Status", "", 13, FarmUI.TextMuted, TextAnchor.MiddleLeft, FontStyle.Normal, mono: true);
            statusText.supportRichText = true;
            var srt = (RectTransform)statusText.transform;
            srt.anchorMin = new Vector2(0f, 1f);
            srt.anchorMax = new Vector2(1f, 1f);
            srt.pivot = new Vector2(0.5f, 1f);
            srt.offsetMin = new Vector2(4f, -22f);
            srt.offsetMax = new Vector2(-4f, 0f);

            (outputScroll, _) = FarmUI.ScrollView(c, "Output", Color.black * 0.55f + FarmUI.FieldBg * 0.45f, 8);
            var ort = (RectTransform)outputScroll.transform;
            ort.anchorMin = Vector2.zero;
            ort.anchorMax = Vector2.one;
            ort.offsetMin = new Vector2(0f, 50f);
            ort.offsetMax = new Vector2(0f, -28f);

            outputText = FarmUI.Label(outputScroll.content, "Lines", "", 14, FarmUI.Text, TextAnchor.UpperLeft, FontStyle.Normal, mono: true);
            outputText.supportRichText = true;
            outputText.horizontalOverflow = HorizontalWrapMode.Wrap;
            outputText.verticalOverflow = VerticalWrapMode.Overflow;
            var trt = (RectTransform)outputText.transform;
            // Fills the content, which Redraw sizes to the text: a zero-height rect draws nothing.
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = new Vector2(10f, 8f);
            trt.offsetMax = new Vector2(-10f, -8f);

            Text prompt = FarmUI.Label(c, "Prompt", ">", 18, FarmUI.Accent, TextAnchor.MiddleCenter, FontStyle.Bold, mono: true);
            FarmUI.Place((RectTransform)prompt.transform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(24f, 42f));
            ((RectTransform)prompt.transform).pivot = Vector2.zero;

            input = FarmUI.Input(c, "Input", "type a command — help lists them", 15, multiline: false, mono: true);
            var irt = (RectTransform)input.transform;
            irt.anchorMin = new Vector2(0f, 0f);
            irt.anchorMax = new Vector2(1f, 0f);
            irt.pivot = new Vector2(0.5f, 0f);
            irt.offsetMin = new Vector2(28f, 0f);
            irt.offsetMax = new Vector2(0f, 42f);
            input.characterLimit = 300;
            input.onValidateInput = (text, index, ch) => ch == '\t' ? '\0' : FarmUI.SkipLaptopKey(text, index, ch);
            input.onEndEdit.AddListener(OnEndEdit);

            Button clear = FarmUI.TextButton(c, "Clear", "clear", 11,
                new Color(1f, 1f, 1f, 0.05f), FarmUI.TextMuted, () => { lines.Clear(); Redraw(); }, 4);
            FarmUI.Place((RectTransform)clear.transform, new Vector2(1f, 1f), new Vector2(0f, 0f), new Vector2(52f, 20f));

            CommandManager.Output += OnOutput;
            CommandManager.StateChanged += RefreshStatus;
            RefreshStatus();

            if (lines.Count == 0)
            {
                Add("FarmOS Terminal. Type help for the commands.", LineKind.Muted);
                if (CommandManager.Instance == null) Add("No world server here: commands only work inside a world.", LineKind.Error);
                else if (!CommandManager.LocalIsOp && !string.IsNullOrEmpty(CommandManager.LocalName))
                    Add($"You're not an operator. Ask the host to type: op {CommandManager.LocalName}", LineKind.Error);
            }
            Redraw();
            FocusInput();
        }

        private void RefreshStatus()
        {
            if (statusText == null) return;
            if (CommandManager.Instance == null) { statusText.text = "offline"; return; }
            string name = string.IsNullOrEmpty(CommandManager.LocalName) ? "…" : CommandManager.LocalName;
            string role = CommandManager.LocalIsOp
                ? $"<color=#{Hex(FarmUI.Accent)}>operator</color>"
                : $"<color=#{Hex(FarmUI.Amber)}>not op</color>";
            string cheats = CommandManager.CheatsOn
                ? $"<color=#{Hex(FarmUI.Accent)}>cheats on</color>"
                : $"<color=#{Hex(FarmUI.Red)}>cheats off</color>";
            statusText.text = $"{name}  ·  {role}  ·  {cheats}";
        }

        private static string Hex(Color c) => ColorUtility.ToHtmlStringRGB(c);

        // ── Output ───────────────────────────────────────────────────────

        private void OnOutput(string text, LineKind kind) { Add(text, kind); Redraw(); }

        private static void Add(string text, LineKind kind)
        {
            Color color = kind switch
            {
                LineKind.Ok => FarmUI.Accent,
                LineKind.Error => FarmUI.Red,
                LineKind.Muted => FarmUI.TextMuted,
                LineKind.Echo => FarmUI.Blue,
                _ => FarmUI.Text,
            };
            string prefix = kind == LineKind.Echo ? "> " : "";
            foreach (string part in (text ?? "").Split('\n'))
                lines.Add($"<color=#{Hex(color)}>{prefix}{Escape(part)}</color>");
            if (lines.Count > MaxLines) lines.RemoveRange(0, lines.Count - MaxLines);
        }

        private static string Escape(string s) => s.Replace("<", "‹").Replace(">", "›");

        private void Redraw()
        {
            if (outputText == null) return;
            outputText.text = string.Join("\n", lines);
            float h = outputText.preferredHeight + 16f;
            outputScroll.content.sizeDelta = new Vector2(0f, Mathf.Max(h, 40f));
            if (isActiveAndEnabled) StartCoroutine(CoScrollToBottom());
        }

        private IEnumerator CoScrollToBottom()
        {
            yield return null;
            if (outputScroll != null) outputScroll.verticalNormalizedPosition = 0f;
        }

        // ── Input ────────────────────────────────────────────────────────

        private void FocusInput()
        {
            if (input == null) return;
            input.Select();
            input.ActivateInputField();
        }

        private void OnEndEdit(string text)
        {
            Keyboard kb = Keyboard.current;
            bool enter = kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame);
            if (!enter || submitLock) return;
            Submit(text);
        }

        /// <summary>Runs a line as if typed (also used by tests).</summary>
        public void Submit(string text)
        {
            submitLock = true;
            input.text = "";
            historyIndex = -1;
            text = (text ?? "").Trim();
            if (text.Length > 0)
            {
                if (history.Count == 0 || history[history.Count - 1] != text) history.Add(text);
                if (history.Count > MaxHistory) history.RemoveAt(0);

                Add(text, LineKind.Echo);
                string first = text.Split(' ')[0].TrimStart('/').ToLowerInvariant();
                if (first == "clear" || first == "cls") lines.Clear();
                else if (CommandManager.Instance == null) Add("Commands only work inside a world.", LineKind.Error);
                else CommandManager.Instance.Run(text);
                Redraw();
            }
            StartCoroutine(CoRefocus());
        }

        private IEnumerator CoRefocus()
        {
            yield return null;
            submitLock = false;
            FocusInput();
        }

        private void Update()
        {
            if (input == null || !input.isFocused) return;
            Keyboard kb = Keyboard.current;
            if (kb == null) return;

            if (kb.upArrowKey.wasPressedThisFrame && history.Count > 0)
            {
                historyIndex = historyIndex < 0 ? history.Count - 1 : Mathf.Max(0, historyIndex - 1);
                SetInput(history[historyIndex]);
            }
            else if (kb.downArrowKey.wasPressedThisFrame && historyIndex >= 0)
            {
                historyIndex++;
                if (historyIndex >= history.Count) { historyIndex = -1; SetInput(""); }
                else SetInput(history[historyIndex]);
            }
            else if (kb.tabKey.wasPressedThisFrame) Complete();
        }

        private void SetInput(string text)
        {
            input.text = text;
            input.caretPosition = text.Length;
            input.selectionAnchorPosition = input.selectionFocusPosition = text.Length;
        }

        /// <summary>Tab: finish the command name, or the game rule name after "gamerule".</summary>
        private void Complete()
        {
            string text = input.text;
            string[] words = text.Split(' ');
            IEnumerable<string> options;
            if (words.Length == 1)
                options = ServerCommands.All.Select(cmd => cmd.Name);
            else if (words.Length == 2 && words[0].ToLowerInvariant() == "gamerule")
                options = GameRules.All.Select(r => r.Name);
            else if (words.Length == 2 && words[0].ToLowerInvariant() == "time")
                options = new[] { "set", "add", "day", "noon", "sunset", "night", "midnight", "sunrise" };
            else return;

            string last = words[words.Length - 1];
            var matches = options.Where(o => o.StartsWith(last, System.StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 0) return;

            string done = matches.Count == 1 ? matches[0] + " " : CommonPrefix(matches);
            if (matches.Count > 1 && done.Length <= last.Length)
            {
                Add(string.Join("  ", matches), LineKind.Muted);
                Redraw();
                return;
            }
            words[words.Length - 1] = done;
            SetInput(string.Join(" ", words));
        }

        private static string CommonPrefix(List<string> items)
        {
            string p = items[0];
            foreach (string s in items)
                while (!s.StartsWith(p, System.StringComparison.OrdinalIgnoreCase)) p = p.Substring(0, p.Length - 1);
            return p;
        }
    }
}
