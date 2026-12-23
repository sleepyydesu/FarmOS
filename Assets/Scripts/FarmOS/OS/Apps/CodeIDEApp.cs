// FarmOS — FarmIDE: file tree + code editor + drone console.
// Write Python scripts, organise them in folders, and send them to a drone.
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace FarmOS.OS.Apps
{
    public class CodeIDEApp : MonoBehaviour
    {
        private static CodeIDEApp instance;

        public static void Open(FarmDesktop desktop)
        {
            if (instance != null) { instance.window.Restore(); return; }
            FarmWindow win = desktop.CreateWindow("</>", "FarmIDE", new Vector2(1150f, 700f));
            instance = win.Content.gameObject.AddComponent<CodeIDEApp>();
            instance.window = win;
            instance.Build();
        }

        // ── State ───────────────────────────────────────────────────────
        private FarmWindow window;
        private readonly HashSet<string> expanded = new HashSet<string> { "/", "/scripts" };
        private string selectedPath = "/scripts/hello.py";
        private string openFile;
        private bool dirty;
        private DroneController boundDrone;   // the device whose console we're wired to
        private int deviceIndex;              // index into the local player's owned devices
        private Text deviceLabel;

        // UI refs
        private RectTransform treeContent;
        private ScrollRect treeScroll;
        private InputField editor;
        private Text consoleText;
        private ScrollRect consoleScroll;
        private Text statusLeft, statusMid, statusRight, fileLabel;
        private readonly List<string> consoleLines = new List<string>();
        private const int MaxConsoleLines = 250;
        private GameObject modal;

        // ── Build ───────────────────────────────────────────────────────
        private void Build()
        {
            Transform c = window.Content;

            // toolbar
            RectTransform bar = FarmUI.Rect("Toolbar", c);
            bar.anchorMin = new Vector2(0f, 1f);
            bar.anchorMax = new Vector2(1f, 1f);
            bar.pivot = new Vector2(0.5f, 1f);
            bar.offsetMin = new Vector2(0f, -34f);
            bar.offsetMax = Vector2.zero;

            float x = 0f;
            x = ToolButton(bar, "+ File", 74f, x, () => PromptCreate(false));
            x = ToolButton(bar, "+ Folder", 88f, x, () => PromptCreate(true));
            x = ToolButton(bar, "Rename", 84f, x, PromptRename);
            x = ToolButton(bar, "Delete", 74f, x, DeleteSelected);
            x += 10f;
            x = ToolButton(bar, "Save", 64f, x, SaveOpenFile);
            x += 10f;

            Button run = FarmUI.TextButton(bar, "Run", "►  Run", 14, FarmUI.AccentDim, FarmUI.Text, RunOnDrone, 6);
            FarmUI.Place((RectTransform)run.transform, new Vector2(0f, 0.5f), new Vector2(x, 0f), new Vector2(86f, 28f));
            x += 92f;
            Button stop = FarmUI.TextButton(bar, "Stop", "■  Stop", 14, new Color(0.45f, 0.2f, 0.2f), FarmUI.Text, StopDrone, 6);
            FarmUI.Place((RectTransform)stop.transform, new Vector2(0f, 0.5f), new Vector2(x, 0f), new Vector2(86f, 28f));
            x += 96f;

            // device selector — cycles through drones the local player OWNS
            Button device = FarmUI.TextButton(bar, "Device", "", 13,
                new Color(1f, 1f, 1f, 0.06f), FarmUI.Text, CycleDevice, 6);
            FarmUI.Place((RectTransform)device.transform, new Vector2(0f, 0.5f), new Vector2(x, 0f), new Vector2(168f, 28f));
            deviceLabel = FarmUI.Label(device.transform, "L", "no device", 13, FarmUI.Accent, TextAnchor.MiddleCenter);
            FarmUI.Fill((RectTransform)deviceLabel.transform);

            fileLabel = FarmUI.Label(bar, "File", "", 13, FarmUI.TextMuted, TextAnchor.MiddleRight);
            FarmUI.Place((RectTransform)fileLabel.transform, new Vector2(1f, 0.5f), new Vector2(-6f, 0f), new Vector2(420f, 20f));

            // status bar
            Image status = FarmUI.Panel(c, "Status", FarmUI.PanelBg, 6);
            var statusRt = (RectTransform)status.transform;
            statusRt.anchorMin = new Vector2(0f, 0f);
            statusRt.anchorMax = new Vector2(1f, 0f);
            statusRt.pivot = new Vector2(0.5f, 0f);
            statusRt.offsetMin = Vector2.zero;
            statusRt.offsetMax = new Vector2(0f, 24f);
            statusLeft = FarmUI.Label(status.transform, "L", "Ln 1, Col 1", 12, FarmUI.TextMuted);
            FarmUI.Place((RectTransform)statusLeft.transform, new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(200f, 18f));
            statusMid = FarmUI.Label(status.transform, "M", "idle", 12, FarmUI.TextMuted, TextAnchor.MiddleCenter);
            FarmUI.Place((RectTransform)statusMid.transform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(300f, 18f));
            statusRight = FarmUI.Label(status.transform, "R", "", 12, FarmUI.TextMuted, TextAnchor.MiddleRight);
            FarmUI.Place((RectTransform)statusRight.transform, new Vector2(1f, 0.5f), new Vector2(-10f, 0f), new Vector2(320f, 18f));

            // file tree (left)
            (treeScroll, treeContent) = FarmUI.ScrollView(c, "Tree", FarmUI.PanelBg, 8);
            var treeRt = (RectTransform)treeScroll.transform;
            treeRt.anchorMin = new Vector2(0f, 0f);
            treeRt.anchorMax = new Vector2(0f, 1f);
            treeRt.pivot = new Vector2(0f, 1f);
            treeRt.anchoredPosition = new Vector2(0f, -40f);
            treeRt.offsetMin = new Vector2(0f, 30f);
            treeRt.offsetMax = new Vector2(240f, -40f);
            treeRt.sizeDelta = new Vector2(240f, treeRt.sizeDelta.y);

            // console (bottom right)
            (consoleScroll, _) = FarmUI.ScrollView(c, "Console", FarmUI.FieldBg, 8);
            var conRt = (RectTransform)consoleScroll.transform;
            conRt.anchorMin = new Vector2(0f, 0f);
            conRt.anchorMax = new Vector2(1f, 0f);
            conRt.pivot = new Vector2(0.5f, 0f);
            conRt.offsetMin = new Vector2(248f, 30f);
            conRt.offsetMax = new Vector2(0f, 185f);
            consoleText = FarmUI.Label(consoleScroll.content, "Lines", "", 13, FarmUI.Text, TextAnchor.UpperLeft, FontStyle.Normal, mono: true);
            consoleText.supportRichText = true;
            var ctRt = (RectTransform)consoleText.transform;
            ctRt.anchorMin = new Vector2(0f, 1f);
            ctRt.anchorMax = new Vector2(1f, 1f);
            ctRt.pivot = new Vector2(0.5f, 1f);
            ctRt.offsetMin = new Vector2(10f, 0f);
            ctRt.offsetMax = new Vector2(-10f, -6f);
            consoleText.verticalOverflow = VerticalWrapMode.Overflow;
            consoleText.horizontalOverflow = HorizontalWrapMode.Wrap;

            Button clear = FarmUI.TextButton(conRt, "Clear", "clear", 11,
                new Color(1f, 1f, 1f, 0.05f), FarmUI.TextMuted, ClearConsole, 4);
            FarmUI.Place((RectTransform)clear.transform, new Vector2(1f, 1f), new Vector2(-6f, -5f), new Vector2(52f, 20f));

            // editor (center/right)
            editor = FarmUI.Input(c, "Editor", "# select a file on the left, or create one", 15, multiline: true, mono: true);
            var edRt = (RectTransform)editor.transform;
            edRt.anchorMin = new Vector2(0f, 0f);
            edRt.anchorMax = new Vector2(1f, 1f);
            edRt.offsetMin = new Vector2(248f, 193f);
            edRt.offsetMax = new Vector2(0f, -40f);
            editor.onValueChanged.AddListener(_ => { dirty = true; UpdateFileLabel(); });

            window.Closed += OnWindowClosed;

            RefreshTree();
            OpenFile("/scripts/hello.py");
            AppendConsole("FarmIDE ready. Press ►  Run to send the open file to your drone.", FarmUI.TextMuted);
        }

        private float ToolButton(RectTransform bar, string label, float width, float x, UnityEngine.Events.UnityAction fn)
        {
            Button b = FarmUI.TextButton(bar, label, label, 13, new Color(1f, 1f, 1f, 0.06f), FarmUI.Text, fn, 6);
            FarmUI.Place((RectTransform)b.transform, new Vector2(0f, 0.5f), new Vector2(x, 0f), new Vector2(width, 28f));
            return x + width + 6f;
        }

        private void OnWindowClosed()
        {
            SaveOpenFile();
            UnbindDrone();
            instance = null;
        }

        // ── File tree ───────────────────────────────────────────────────
        private void RefreshTree()
        {
            foreach (Transform child in treeContent) Destroy(child.gameObject);
            float y = -6f;
            BuildTreeLevel("/", 0, ref y);
            treeContent.sizeDelta = new Vector2(0f, -y + 8f);
        }

        private void BuildTreeLevel(string folder, int depth, ref float y)
        {
            foreach ((string path, bool isFolder) in VirtualFileSystem.Instance.ListChildren(folder))
            {
                AddTreeRow(path, isFolder, depth, ref y);
                if (isFolder && expanded.Contains(path))
                    BuildTreeLevel(path, depth + 1, ref y);
            }
        }

        private void AddTreeRow(string path, bool isFolder, int depth, ref float y)
        {
            bool selected = path == selectedPath;
            Color bg = selected ? new Color(FarmUI.Accent.r, FarmUI.Accent.g, FarmUI.Accent.b, 0.16f)
                                : new Color(1f, 1f, 1f, 0.015f);
            Button row = FarmUI.TextButton(treeContent, "Row " + path, "", 13, bg, FarmUI.Text,
                () => OnTreeRowClicked(path, isFolder), 5);
            var rt = (RectTransform)row.transform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, y);
            rt.offsetMin = new Vector2(4f, y - 26f);
            rt.offsetMax = new Vector2(-4f, y);

            string arrow = isFolder ? (expanded.Contains(path) ? "▼" : "►") : "";
            string glyph = isFolder ? arrow : "·";
            Text g = FarmUI.Label(row.transform, "G", glyph, isFolder ? 10 : 16,
                isFolder ? FarmUI.Amber : FarmUI.TextMuted, TextAnchor.MiddleCenter);
            FarmUI.Place((RectTransform)g.transform, new Vector2(0f, 0.5f), new Vector2(8f + depth * 16f, 0f), new Vector2(16f, 18f));

            string name = VirtualFileSystem.NameOf(path);
            Color nameCol = isFolder ? FarmUI.Amber
                           : (path == openFile ? FarmUI.Accent : FarmUI.Text);
            Text n = FarmUI.Label(row.transform, "N", name, 13, nameCol);
            FarmUI.Place((RectTransform)n.transform, new Vector2(0f, 0.5f), new Vector2(28f + depth * 16f, 0f), new Vector2(200f, 18f));

            y -= 28f;
        }

        private void OnTreeRowClicked(string path, bool isFolder)
        {
            selectedPath = path;
            if (isFolder)
            {
                if (!expanded.Add(path)) expanded.Remove(path);
            }
            else OpenFile(path);
            RefreshTree();
        }

        // ── File ops ────────────────────────────────────────────────────
        private string TargetFolderForCreate()
        {
            if (selectedPath != null)
            {
                if (VirtualFileSystem.Instance.IsFolder(selectedPath)) return selectedPath;
                if (VirtualFileSystem.Instance.IsFile(selectedPath)) return VirtualFileSystem.ParentOf(selectedPath);
            }
            return "/scripts";
        }

        private void PromptCreate(bool folder)
        {
            string where = TargetFolderForCreate();
            ShowModal(folder ? $"New folder in {where}" : $"New file in {where}",
                      folder ? "my_folder" : "script.py",
                      name =>
                      {
                          name = name.Trim();
                          if (name.Length == 0 || name.Contains("/")) return;
                          if (!folder && !name.Contains(".")) name += ".py";
                          string path = (where == "/" ? "" : where) + "/" + name;
                          bool ok = folder
                              ? VirtualFileSystem.Instance.CreateFolder(path)
                              : VirtualFileSystem.Instance.CreateFile(path, "# " + name + "\n");
                          if (ok)
                          {
                              expanded.Add(where);
                              selectedPath = path;
                              if (!folder) OpenFile(path);
                              RefreshTree();
                          }
                          else AppendConsole($"Couldn't create '{name}' — name already taken?", FarmUI.Red);
                      });
        }

        private void PromptRename()
        {
            if (selectedPath == null || selectedPath == "/") return;
            string current = VirtualFileSystem.NameOf(selectedPath);
            ShowModal($"Rename '{current}'", current, name =>
            {
                if (VirtualFileSystem.Instance.Rename(selectedPath, name))
                {
                    string parent = VirtualFileSystem.ParentOf(selectedPath);
                    string moved = (parent == "/" ? "" : parent) + "/" + name.Trim();
                    if (openFile == selectedPath) openFile = moved;
                    selectedPath = moved;
                    RefreshTree();
                    UpdateFileLabel();
                }
                else AppendConsole("Rename failed — name in use or invalid.", FarmUI.Red);
            });
        }

        private void DeleteSelected()
        {
            if (selectedPath == null || selectedPath == "/") return;
            string doomed = selectedPath;
            ShowModal($"Delete '{VirtualFileSystem.NameOf(doomed)}'? Type YES", "", answer =>
            {
                if (answer.Trim().ToUpperInvariant() != "YES") return;
                if (openFile == doomed || (openFile != null && openFile.StartsWith(doomed + "/")))
                {
                    openFile = null;
                    editor.SetTextWithoutNotify("");
                    dirty = false;
                }
                VirtualFileSystem.Instance.Delete(doomed);
                selectedPath = null;
                RefreshTree();
                UpdateFileLabel();
            });
        }

        private void OpenFile(string path)
        {
            if (openFile == path) return;
            SaveOpenFile();
            string content = VirtualFileSystem.Instance.ReadFile(path);
            if (content == null) return;
            openFile = path;
            editor.SetTextWithoutNotify(content);
            dirty = false;
            UpdateFileLabel();
        }

        private void SaveOpenFile()
        {
            if (openFile == null || !dirty) return;
            VirtualFileSystem.Instance.WriteFile(openFile, editor.text);
            dirty = false;
            UpdateFileLabel();
        }

        private void UpdateFileLabel()
        {
            fileLabel.text = openFile == null ? "no file open" : openFile + (dirty ? "  ●" : "");
            fileLabel.color = dirty ? FarmUI.Amber : FarmUI.TextMuted;
        }

        // ── Devices ─────────────────────────────────────────────────────
        private DroneController SelectedDevice()
        {
            var owned = DroneController.OwnedByLocal();
            if (owned.Count == 0) return null;
            deviceIndex = ((deviceIndex % owned.Count) + owned.Count) % owned.Count;
            return owned[deviceIndex];
        }

        private void CycleDevice()
        {
            deviceIndex++;
            DroneController d = SelectedDevice();
            if (d != null)
                AppendConsole($"Target device: {d.droneName}", FarmUI.TextMuted);
        }

        // ── Run / console ───────────────────────────────────────────────
        private void RunOnDrone()
        {
            if (openFile == null) { AppendConsole("Open a script first.", FarmUI.Red); return; }
            SaveOpenFile();

            DroneController drone = SelectedDevice();
            if (drone == null)
            {
                AppendConsole("You don't own any drone in the world — place one from your hotbar first.", FarmUI.Red);
                return;
            }
            BindDrone(drone);
            drone.RunScript(editor.text, VirtualFileSystem.NameOf(openFile));
        }

        private void StopDrone()
        {
            // The picked drone, unless only the last one started is running.
            DroneController drone = SelectedDevice();
            if (drone == null || !drone.IsRunning) drone = boundDrone;
            if (drone != null) drone.StopScript();
        }

        private void BindDrone(DroneController drone)
        {
            if (boundDrone == drone) return;
            UnbindDrone();
            boundDrone = drone;
            drone.ConsoleLine += OnDroneConsole;
        }

        private void UnbindDrone()
        {
            if (boundDrone != null) boundDrone.ConsoleLine -= OnDroneConsole;
            boundDrone = null;
        }

        private void OnDroneConsole(string text, DroneController.ConsoleLineKind kind)
        {
            Color col = FarmUI.Text;
            switch (kind)
            {
                case DroneController.ConsoleLineKind.Info: col = FarmUI.Blue; break;
                case DroneController.ConsoleLineKind.Error: col = FarmUI.Red; break;
                case DroneController.ConsoleLineKind.Success: col = FarmUI.Accent; break;
            }
            AppendConsole(text, col);
        }

        private void AppendConsole(string line, Color color)
        {
            string hex = ColorUtility.ToHtmlStringRGB(color);
            consoleLines.Add($"<color=#{hex}>{Escape(line)}</color>");
            if (consoleLines.Count > MaxConsoleLines)
                consoleLines.RemoveRange(0, consoleLines.Count - MaxConsoleLines);
            consoleText.text = string.Join("\n", consoleLines);

            // grow content + autoscroll
            float h = consoleText.preferredHeight + 12f;
            consoleScroll.content.sizeDelta = new Vector2(0f, Mathf.Max(h, 40f));
            StartCoroutine(CoScrollToBottom());
        }

        private static string Escape(string s) => s.Replace("<", "‹").Replace(">", "›");

        private IEnumerator CoScrollToBottom()
        {
            yield return null;
            if (consoleScroll != null) consoleScroll.verticalNormalizedPosition = 0f;
        }

        private void ClearConsole()
        {
            consoleLines.Clear();
            consoleText.text = "";
        }

        // ── Modal prompt ────────────────────────────────────────────────
        private void ShowModal(string title, string initial, System.Action<string> onOk)
        {
            if (modal != null) Destroy(modal);

            Image shade = FarmUI.Panel(window.Content, "ModalShade", new Color(0f, 0f, 0f, 0.45f));
            FarmUI.Fill((RectTransform)shade.transform);
            shade.raycastTarget = true;
            modal = shade.gameObject;

            Image box = FarmUI.Panel(shade.transform, "Box", FarmUI.TitleBar, 10);
            FarmUI.Place((RectTransform)box.transform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(380f, 140f));

            Text t = FarmUI.Label(box.transform, "Title", title, 14, FarmUI.Text, TextAnchor.MiddleLeft, FontStyle.Bold);
            FarmUI.Place((RectTransform)t.transform, new Vector2(0f, 1f), new Vector2(14f, -12f), new Vector2(360f, 20f));

            InputField input = FarmUI.Input(box.transform, "Name", "", 14, multiline: false, mono: true);
            FarmUI.Place((RectTransform)input.transform, new Vector2(0.5f, 0.5f), new Vector2(0f, 0f), new Vector2(350f, 32f));
            input.SetTextWithoutNotify(initial);

            void Confirm()
            {
                string v = input.text;
                Destroy(modal);
                modal = null;
                onOk?.Invoke(v);
            }

            Button ok = FarmUI.TextButton(box.transform, "OK", "OK", 13, FarmUI.AccentDim, FarmUI.Text, Confirm, 6);
            FarmUI.Place((RectTransform)ok.transform, new Vector2(1f, 0f), new Vector2(-14f, 12f), new Vector2(74f, 28f));
            Button cancel = FarmUI.TextButton(box.transform, "Cancel", "Cancel", 13,
                new Color(1f, 1f, 1f, 0.06f), FarmUI.TextMuted,
                () => { Destroy(modal); modal = null; }, 6);
            FarmUI.Place((RectTransform)cancel.transform, new Vector2(1f, 0f), new Vector2(-96f, 12f), new Vector2(74f, 28f));

            input.onEndEdit.AddListener(_ =>
            {
                var kb = Keyboard.current;
                if (kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame))
                    Confirm();
            });
            input.Select();
            input.ActivateInputField();
        }

        // ── Per-frame ───────────────────────────────────────────────────
        private void Update()
        {
            var kb = Keyboard.current;

            // Ctrl+S save
            if (kb != null && (kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed) && kb.sKey.wasPressedThisFrame)
                SaveOpenFile();

            // Tab inside the editor = indent
            if (kb != null && kb.tabKey.wasPressedThisFrame && editor.isFocused)
            {
                int caret = editor.caretPosition;
                editor.text = editor.text.Insert(caret, "    ");
                editor.caretPosition = caret + 4;
                editor.selectionAnchorPosition = editor.caretPosition;
            }

            // Ln / Col
            if (editor.isFocused)
            {
                int caret = Mathf.Clamp(editor.caretPosition, 0, editor.text.Length);
                int line = 1, col = 1;
                for (int i = 0; i < caret; i++)
                {
                    if (editor.text[i] == '\n') { line++; col = 1; }
                    else col++;
                }
                statusLeft.text = $"Ln {line}, Col {col}";
            }

            // device selector label + drone status
            var owned = DroneController.OwnedByLocal();
            DroneController d = SelectedDevice();

            if (deviceLabel != null)
                deviceLabel.text = d == null
                    ? "no device"
                    : (owned.Count > 1 ? $"{d.droneName}  ({deviceIndex % owned.Count + 1}/{owned.Count})" : d.droneName);

            // A drone that carried on after loading was not started from here: listen to it too.
            if (d != null && d.IsRunning && (boundDrone == null || !boundDrone.IsRunning)) BindDrone(d);
            if (boundDrone != null && boundDrone.IsRunning && (d == null || !d.IsRunning)) d = boundDrone;   // show the running one

            if (d != null)
            {
                string chg = d.IsCharging ? "  (charging)" : "";
                statusRight.text = $"{d.droneName}   energy {d.energy:0}/{d.maxEnergy:0}{chg}";
                string state = d.State.ToString().ToLowerInvariant();
                statusMid.text = d.IsRunning ? $"running {d.RunningFileName}…" : state;
                statusMid.color = d.IsRunning ? FarmUI.Accent : FarmUI.TextMuted;
            }
            else
            {
                statusRight.text = "no drone owned";
                statusMid.text = "idle";
            }
        }
    }
}
