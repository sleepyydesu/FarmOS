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
        public Text statusText;
        public ChalkLog output;
        public InputField input;
        public Button clearButton;

        // Kept across closing and reopening the window, like a real shell's scrollback.
        private static readonly List<string> lines = new List<string>();
        private static readonly List<string> history = new List<string>();
        private const int MaxHistory = 50;

        private int historyIndex = -1;
        private bool submitLock;

        private void Start()
        {
            input.characterLimit = 300;
            input.onValidateInput = (text, index, ch) => ch == '\t' ? '\0' : FarmUI.SkipLaptopKey(text, index, ch);
            input.onEndEdit.AddListener(OnEndEdit);
            clearButton.onClick.AddListener(output.Clear);
            CommandManager.Output += Add;
            CommandManager.StateChanged += RefreshStatus;
            RefreshStatus();

            output.Lines = lines;
            if (lines.Count == 0)
            {
                Add("Type help to see the commands.", LineKind.Muted);
                if (CommandManager.Instance == null) Add("No world server here: commands only work inside a world.", LineKind.Error);
                else if (!CommandManager.LocalIsOp && !string.IsNullOrEmpty(CommandManager.LocalName))
                    Add($"You're not an operator. Ask the host to type: op {CommandManager.LocalName}", LineKind.Error);
            }
            output.Redraw();
        }

        private void OnEnable() => StartCoroutine(CoRefocus());

        private void OnDestroy()
        {
            CommandManager.Output -= Add;
            CommandManager.StateChanged -= RefreshStatus;
        }

        private void RefreshStatus()
        {
            if (CommandManager.Instance == null) { statusText.text = "Offline"; return; }
            string name = string.IsNullOrEmpty(CommandManager.LocalName) ? "…" : CommandManager.LocalName;
            statusText.text = $"{name}, {(CommandManager.LocalIsOp ? "operator" : "not an operator")}. Cheats {(CommandManager.CheatsOn ? "on" : "off")}";
        }

        private void Add(string text, LineKind kind) => output.Add(kind == LineKind.Echo ? "> " + text : text, kind switch
        {
            LineKind.Ok    => FarmUI.ChalkGreen,
            LineKind.Error => FarmUI.ChalkRed,
            LineKind.Muted => FarmUI.ChalkMuted,
            LineKind.Echo  => FarmUI.ChalkBlue,
            _ => FarmUI.Chalk,
        });

        // ── Input ────────────────────────────────────────────────────────

        private void FocusInput()
        {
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
                if (first == "clear" || first == "cls") output.Clear();
                else if (CommandManager.Instance == null) Add("Commands only work inside a world.", LineKind.Error);
                else CommandManager.Instance.Run(text);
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
            if (!input.isFocused) return;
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
