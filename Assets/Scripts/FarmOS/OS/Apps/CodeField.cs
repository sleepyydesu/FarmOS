// FarmOS — the code editor's text box: an InputField with the usual editor keys.
//
//   Tab / Shift+Tab           indent / unindent (4 spaces, never a tab character)
//   Ctrl+] / Ctrl+[           the same, wherever the caret is
//   Enter                     keeps the indent, one level deeper after a ":"
//   Ctrl+Enter                new line below       Ctrl+Shift+Enter  above
//   Ctrl+/                    comment / uncomment
//   Alt+Up / Alt+Down         move the line
//   Shift+Alt+Up / Down       copy the line        Ctrl+D  copy it below
//   Ctrl+Shift+K              delete the line      Ctrl+L  select it
//   Ctrl+C / Ctrl+X           the whole line when nothing is selected
//   Ctrl+Z / Ctrl+Y           undo / redo          (also Ctrl+Shift+Z)
//   Ctrl+Backspace / Delete   delete a word
//   Home / End                of the line; with Ctrl, of the file
//   Page Up / Page Down       15 lines
//
// Every line command works on all the selected lines.
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace FarmOS.OS.Apps
{
    public class CodeField : InputField
    {
        private const int TabSize = 4;
        private const int PageLines = 15;
        private const int MaxUndo = 200;
        private const float TypingPause = 1f;   // typing after a pause is a new undo step

        private struct State { public string text; public int anchor, focus; }

        private readonly List<State> undo = new List<State>();
        private readonly List<State> redo = new List<State>();
        private readonly Event current = new Event();
        private bool typing;
        private float lastTyped;

        private int Anchor => Mathf.Clamp(caretPositionInternal, 0, text.Length);
        private int Focus  => Mathf.Clamp(caretSelectPositionInternal, 0, text.Length);
        private int From => Mathf.Min(Anchor, Focus);
        private int To   => Mathf.Max(Anchor, Focus);

        /// <summary>Show another file: nothing to undo, caret at the top.</summary>
        public void Load(string content)
        {
            SetTextWithoutNotify(content ?? "");
            undo.Clear();
            redo.Clear();
            typing = false;
            Select(0, 0);
        }

        // ── Keys ────────────────────────────────────────────────────────

        public override void OnUpdateSelected(BaseEventData eventData)
        {
            if (!isFocused) return;
            while (Event.PopEvent(current))
                if (current.rawType == EventType.KeyDown) HandleKey(current);
            UpdateLabel();
            eventData.Use();
        }

        public void HandleKey(Event e)
        {
            // Not passed on: InputField would put back the text from before you clicked in.
            if (e.keyCode == KeyCode.Escape) { DeactivateInputField(); return; }

            State before = Now();
            bool typed = false;
            if (!Shortcut(e)) typed = Type(e);
            if (text != before.text && !changingHistory) Record(before, typed);
            else if (text == before.text && e.keyCode != KeyCode.None) typing = false;   // moved the caret
            changingHistory = false;
            UpdateLabel();
        }

        private bool changingHistory;

        /// <summary>True if the key was an editor command.</summary>
        private bool Shortcut(Event e)
        {
            bool ctrl = e.control || e.command, shift = e.shift, alt = e.alt;
            bool plain = !ctrl && !alt;
            bool ctrlOnly = ctrl && !alt && !shift;

            switch (e.keyCode)
            {
                case KeyCode.Tab when plain:
                    if (shift) Indent(-1);
                    else if (LinesSelected > 1) Indent(1);
                    else Insert(new string(' ', TabSize - (From - LineStart(From)) % TabSize));
                    return true;
                case KeyCode.RightBracket when ctrlOnly: Indent(1); return true;
                case KeyCode.LeftBracket when ctrlOnly: Indent(-1); return true;

                case KeyCode.Slash when ctrlOnly:
                case KeyCode.KeypadDivide when ctrlOnly: ToggleComment(); return true;

                case KeyCode.UpArrow when alt && !ctrl:   if (shift) CopyLines(false); else MoveLines(-1); return true;
                case KeyCode.DownArrow when alt && !ctrl: if (shift) CopyLines(true); else MoveLines(1); return true;
                case KeyCode.D when ctrlOnly: CopyLines(true); return true;
                case KeyCode.K when ctrl && shift && !alt: DeleteLines(); return true;
                case KeyCode.L when ctrlOnly: SelectLines(); return true;

                case KeyCode.Return when ctrl && !alt:
                case KeyCode.KeypadEnter when ctrl && !alt: OpenLine(below: !shift); return true;

                case KeyCode.C when ctrlOnly: Copy(); return true;
                case KeyCode.Insert when ctrlOnly: Copy(); return true;
                case KeyCode.X when ctrlOnly: Cut(); return true;
                case KeyCode.V when ctrlOnly:
                case KeyCode.Insert when shift && plain: Insert(Clean(GUIUtility.systemCopyBuffer)); return true;

                case KeyCode.Z when ctrl && !alt: if (shift) Step(redo, undo); else Step(undo, redo); return true;
                case KeyCode.Y when ctrlOnly: Step(redo, undo); return true;

                case KeyCode.Backspace when !alt:
                    if (From != To) Insert("");
                    else if (ctrl) Remove(WordLeft(Focus), Focus);
                    else Remove(BackspaceTo(Focus), Focus);
                    return true;
                case KeyCode.Delete when !alt:
                    if (From != To) Insert("");
                    else Remove(Focus, ctrl ? WordRight(Focus) : Mathf.Min(text.Length, Focus + 1));
                    return true;

                case KeyCode.Home when !alt: MoveTo(ctrl ? 0 : SmartHome(Focus), shift); return true;
                case KeyCode.End when !alt: MoveTo(ctrl ? text.Length : LineEnd(Focus), shift); return true;
                case KeyCode.PageUp when plain: MoveTo(LinesAway(-PageLines), shift); return true;
                case KeyCode.PageDown when plain: MoveTo(LinesAway(PageLines), shift); return true;
            }
            return false;
        }

        /// <summary>Everything else: characters, arrows, select all. True if it was a character.</summary>
        private bool Type(Event e)
        {
            char c = e.character;
            // Ctrl+key also sends a control character. AltGr is Ctrl+Alt, and does type.
            bool command = (e.control || e.command) && !e.alt;
            if (c != 0 && (command || c == '\t' || c == 25 || c == 127)) return false;

            if (c == '\n' || c == '\r' || c == 3)
            {
                if (!e.alt) NewLine();
                return false;
            }
            KeyPressed(e);
            return c != 0;
        }

        // ── Lines ───────────────────────────────────────────────────────

        private int LineStart(int at) => at <= 0 ? 0 : text.LastIndexOf('\n', at - 1) + 1;

        private int LineEnd(int at)
        {
            int end = text.IndexOf('\n', at);
            return end < 0 ? text.Length : end;
        }

        /// <summary>The whole lines the selection touches. A selection ending at the start of a line leaves that line out.</summary>
        private void Block(out int start, out int end)
        {
            int to = To > From && To == LineStart(To) ? To - 1 : To;
            start = LineStart(From);
            end = LineEnd(to);
        }

        private int LinesSelected
        {
            get { Block(out int s, out int e); return text.Substring(s, e - s).Count(c => c == '\n') + 1; }
        }

        /// <summary>Rewrites each selected line and keeps the same characters selected.</summary>
        private void EditLines(Func<string, string> edit)
        {
            Block(out int start, out int end);
            int anchor = Anchor, focus = Focus, newAnchor = anchor, newFocus = focus, at = start;
            string[] lines = text.Substring(start, end - start).Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string old = lines[i];
                lines[i] = edit(old);
                int same = 0;   // the change sits after the part both share
                while (same < old.Length && same < lines[i].Length && old[same] == lines[i][same]) same++;
                newAnchor += Shift(anchor, at, same, old.Length, lines[i].Length);
                newFocus += Shift(focus, at, same, old.Length, lines[i].Length);
                at += old.Length + 1;
            }
            Set(text.Substring(0, start) + string.Join("\n", lines) + text.Substring(end), newAnchor, newFocus);
        }

        /// <summary>How far a caret at <paramref name="p"/> moves when the line at <paramref name="line"/> grows or shrinks.</summary>
        private static int Shift(int p, int line, int same, int oldLength, int newLength)
        {
            int column = p - line, grown = newLength - oldLength;
            if (column < same || (column == same && column == 0 && oldLength > 0 && grown > 0)) return 0;
            return grown >= 0 ? grown : -Mathf.Min(-grown, column - same);
        }

        private void Indent(int direction) => EditLines(line =>
        {
            if (direction > 0) return line.Length == 0 && LinesSelected > 1 ? line : new string(' ', TabSize) + line;
            int spaces = Mathf.Min(TabSize, Leading(line));
            return line.Substring(spaces);
        });

        private void ToggleComment()
        {
            Block(out int start, out int end);
            string[] lines = text.Substring(start, end - start).Split('\n');
            var filled = lines.Where(l => l.Trim().Length > 0).ToList();
            if (filled.Count == 0) { EditLines(l => l + "# "); return; }

            if (filled.All(l => l.TrimStart().StartsWith("#")))
                EditLines(l =>
                {
                    int hash = l.IndexOf('#');
                    if (hash < 0) return l;
                    return l.Remove(hash, hash + 1 < l.Length && l[hash + 1] == ' ' ? 2 : 1);
                });
            else
            {
                int column = filled.Min(Leading);
                EditLines(l => l.Trim().Length == 0 ? l : l.Insert(column, "# "));
            }
        }

        private void MoveLines(int direction)
        {
            Block(out int start, out int end);
            string block = text.Substring(start, end - start);
            if (direction < 0)
            {
                if (start == 0) return;
                int above = LineStart(start - 1);
                string line = text.Substring(above, start - 1 - above);
                Set(text.Substring(0, above) + block + "\n" + line + text.Substring(end),
                    Anchor - line.Length - 1, Focus - line.Length - 1);
            }
            else
            {
                if (end == text.Length) return;
                int below = LineEnd(end + 1);
                string line = text.Substring(end + 1, below - end - 1);
                Set(text.Substring(0, start) + line + "\n" + block + text.Substring(below),
                    Anchor + line.Length + 1, Focus + line.Length + 1);
            }
        }

        /// <summary>The caret goes with the lower copy, or stays with the upper one.</summary>
        private void CopyLines(bool down)
        {
            Block(out int start, out int end);
            string block = text.Substring(start, end - start);
            int by = down ? block.Length + 1 : 0;
            Set(text.Insert(end, "\n" + block), Anchor + by, Focus + by);
        }

        private void DeleteLines()
        {
            Block(out int start, out int end);
            int column = Focus - LineStart(Focus);
            if (end < text.Length) end++;            // the line break after it,
            else if (start > 0) start--;             // or before it on the last line
            string left = text.Remove(start, end - start);
            Set(left, start, start);
            int line = LineStart(start);
            int at = Mathf.Min(line + column, LineEnd(line));
            Select(at, at);
        }

        private void SelectLines()
        {
            int start = LineStart(From), end = LineEnd(To);
            Select(start, Mathf.Min(text.Length, end + 1));
        }

        private void NewLine()
        {
            int start = LineStart(From);
            string before = text.Substring(start, From - start);
            Insert("\n" + new string(' ', NextIndent(before)));
        }

        private void OpenLine(bool below)
        {
            int start = LineStart(Focus), end = LineEnd(Focus);
            string line = text.Substring(start, end - start);
            if (below)
            {
                string add = "\n" + new string(' ', NextIndent(line));
                Set(text.Insert(end, add), end + add.Length, end + add.Length);
            }
            else
            {
                string pad = new string(' ', Leading(line));
                Set(text.Insert(start, pad + "\n"), start + pad.Length, start + pad.Length);
            }
        }

        private static int Leading(string line) => line.Length - line.TrimStart(' ').Length;

        /// <summary>The next line's indent: the same, or one level deeper after a line ending in ":".</summary>
        private static int NextIndent(string line)
        {
            int hash = line.IndexOf('#');
            string code = (hash >= 0 ? line.Substring(0, hash) : line).TrimEnd();
            return Leading(line) + (code.EndsWith(":") ? TabSize : 0);
        }

        // ── Characters and the clipboard ────────────────────────────────

        /// <summary>Tabs become spaces, and Windows line breaks become plain ones.</summary>
        private static string Clean(string s) =>
            (s ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", new string(' ', TabSize));

        private void Insert(string s)
        {
            int from = From;
            Set(text.Substring(0, from) + s + text.Substring(To), from + s.Length, from + s.Length);
        }

        private void Remove(int from, int to)
        {
            if (to > from) Set(text.Remove(from, to - from), from, from);
        }

        private void Copy()
        {
            if (From != To) { GUIUtility.systemCopyBuffer = text.Substring(From, To - From); return; }
            Block(out int start, out int end);
            GUIUtility.systemCopyBuffer = text.Substring(start, end - start) + "\n";
        }

        private void Cut()
        {
            bool selected = From != To;
            Copy();
            if (selected) Insert(""); else DeleteLines();
        }

        /// <summary>In the indent, Backspace goes back a whole level.</summary>
        private int BackspaceTo(int at)
        {
            int start = LineStart(at), column = at - start;
            if (column == 0) return Mathf.Max(0, at - 1);
            bool inIndent = text.Substring(start, column).All(c => c == ' ');
            return inIndent ? at - ((column - 1) % TabSize + 1) : at - 1;
        }

        private static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_';

        private int WordLeft(int at)
        {
            if (at > 0 && text[at - 1] == '\n') return at - 1;
            while (at > 0 && text[at - 1] == ' ') at--;
            if (at == 0 || text[at - 1] == '\n') return at;
            bool word = IsWord(text[at - 1]);
            while (at > 0 && text[at - 1] != ' ' && text[at - 1] != '\n' && IsWord(text[at - 1]) == word) at--;
            return at;
        }

        private int WordRight(int at)
        {
            if (at < text.Length && text[at] == '\n') return at + 1;
            while (at < text.Length && text[at] == ' ') at++;
            if (at == text.Length || text[at] == '\n') return at;
            bool word = IsWord(text[at]);
            while (at < text.Length && text[at] != ' ' && text[at] != '\n' && IsWord(text[at]) == word) at++;
            return at;
        }

        // ── Caret ───────────────────────────────────────────────────────

        private void Select(int anchor, int focus)
        {
            caretPositionInternal = Mathf.Clamp(anchor, 0, text.Length);
            caretSelectPositionInternal = Mathf.Clamp(focus, 0, text.Length);
            UpdateLabel();
        }

        private void MoveTo(int at, bool extend) => Select(extend ? Anchor : at, at);

        /// <summary>The first character of the line, then its very start.</summary>
        private int SmartHome(int at)
        {
            int start = LineStart(at), first = start;
            while (first < text.Length && text[first] == ' ') first++;
            return at == first ? start : first;
        }

        private int LinesAway(int count)
        {
            int at = LineStart(Focus), column = Focus - at;
            for (; count < 0 && at > 0; count++) at = LineStart(at - 1);
            for (; count > 0 && LineEnd(at) < text.Length; count--) at = LineEnd(at) + 1;
            return Mathf.Min(at + column, LineEnd(at));
        }

        // ── Changes and undo ────────────────────────────────────────────

        private State Now() => new State { text = text, anchor = Anchor, focus = Focus };

        private void Set(string value, int anchor, int focus)
        {
            text = value;   // tells the app
            Select(anchor, focus);
        }

        private void Record(State before, bool typed)
        {
            bool space = typed && Focus > 0 && text[Focus - 1] == ' ';
            bool sameStep = typed && typing && !space && Time.unscaledTime - lastTyped < TypingPause && undo.Count > 0;
            if (!sameStep) undo.Add(before);
            if (undo.Count > MaxUndo) undo.RemoveAt(0);
            redo.Clear();
            typing = typed;
            lastTyped = Time.unscaledTime;
        }

        private void Step(List<State> from, List<State> to)
        {
            changingHistory = true;
            typing = false;
            if (from.Count == 0) return;
            to.Add(Now());
            State s = from[from.Count - 1];
            from.RemoveAt(from.Count - 1);
            Set(s.text, s.anchor, s.focus);
        }
    }
}
