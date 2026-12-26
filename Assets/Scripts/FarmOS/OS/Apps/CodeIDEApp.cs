// FarmOS — the Code app: files, editor and drone console.
// Write Python scripts, organise them in folders, and send them to a drone.
// The look is in Resources/UI/Laptop/Code.prefab.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace FarmOS.OS.Apps
{
    public class CodeIDEApp : MonoBehaviour
    {
        [Header("Files")]
        public RectTransform fileList;
        public FileRow rowTemplate;
        public Button newFileButton, newFolderButton, renameButton, deleteButton;

        [Header("Code")]
        public CodeField editor;
        public Text fileLabel;
        public Button saveButton, runButton, stopButton;
        public Button droneButton;          // steps through the drones you own
        public Text droneLabel;

        [Header("Console")]
        public ChalkLog console;
        public Button clearButton;
        public Text statusLeft, statusMiddle, statusRight;

        [Header("Question over the app (name a file, delete a file)")]
        public GameObject prompt;
        public Text promptTitle;
        public InputField promptInput;
        public Button promptOk, promptCancel;
        public Text promptOkLabel;
        [Tooltip("Shown instead of the name box when deleting.")]
        public GameObject promptWarning;
        public Sprite okSprite, deleteSprite;

        private readonly HashSet<string> expanded = new HashSet<string> { "/", "/scripts" };
        private readonly List<FileRow> rows = new List<FileRow>();
        private string selectedPath = "/scripts/hello.py";
        private string openFile;
        private bool dirty;
        private DroneController boundDrone;   // the drone whose console we're listening to
        private int droneIndex;               // index into the local player's drones
        private Action<string> onPromptOk;

        private static VirtualFileSystem Files => VirtualFileSystem.Instance;

        private void Start()
        {
            newFileButton.onClick.AddListener(() => PromptCreate(false));
            newFolderButton.onClick.AddListener(() => PromptCreate(true));
            renameButton.onClick.AddListener(PromptRename);
            deleteButton.onClick.AddListener(PromptDelete);
            saveButton.onClick.AddListener(SaveOpenFile);
            runButton.onClick.AddListener(RunOnDrone);
            stopButton.onClick.AddListener(StopDrone);
            droneButton.onClick.AddListener(NextDrone);
            clearButton.onClick.AddListener(console.Clear);
            promptOk.onClick.AddListener(ConfirmPrompt);
            promptCancel.onClick.AddListener(ClosePrompt);
            promptInput.onEndEdit.AddListener(_ => { if (EnterPressed) ConfirmPrompt(); });
            promptInput.onValidateInput = FarmUI.SkipLaptopKey;
            editor.onValidateInput = FarmUI.SkipLaptopKey;
            editor.onValueChanged.AddListener(_ => { dirty = true; UpdateFileLabel(); });
            GetComponent<FarmWindow>().Closed += SaveOpenFile;
            prompt.SetActive(false);

            OpenFile("/scripts/hello.py");
            RefreshFiles();
            UpdateFileLabel();
            console.Add("Ready. Press Run to send the open script to your drone.", FarmUI.ChalkMuted);
        }

        private void OnDestroy() => UnbindDrone();

        private static bool EnterPressed
        {
            get
            {
                Keyboard kb = Keyboard.current;
                return kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame);
            }
        }

        // ── File list ───────────────────────────────────────────────────

        private void RefreshFiles()
        {
            int used = 0;
            AddLevel("/", 0, ref used);
            for (int i = used; i < rows.Count; i++) rows[i].gameObject.SetActive(false);
        }

        private void AddLevel(string folder, int depth, ref int used)
        {
            foreach ((string path, bool isFolder) in Files.ListChildren(folder))
            {
                if (used == rows.Count) rows.Add(Instantiate(rowTemplate, fileList, false));
                FileRow row = rows[used++];
                row.gameObject.SetActive(true);
                row.name = path;
                row.Bind(VirtualFileSystem.NameOf(path), isFolder, expanded.Contains(path), depth, path == selectedPath, path == openFile);
                row.button.onClick.RemoveAllListeners();
                row.button.onClick.AddListener(() => ClickRow(path, isFolder));
                if (isFolder && expanded.Contains(path)) AddLevel(path, depth + 1, ref used);
            }
        }

        private void ClickRow(string path, bool isFolder)
        {
            selectedPath = path;
            if (!isFolder) OpenFile(path);
            else if (!expanded.Add(path)) expanded.Remove(path);
            RefreshFiles();
        }

        private string FolderForNew()
        {
            if (selectedPath != null && Files.IsFolder(selectedPath)) return selectedPath;
            if (selectedPath != null && Files.IsFile(selectedPath)) return VirtualFileSystem.ParentOf(selectedPath);
            return "/scripts";
        }

        private void PromptCreate(bool folder)
        {
            string where = FolderForNew();
            Ask(folder ? $"New folder in {where}" : $"New file in {where}", "Create", folder ? "my_folder" : "script.py", name =>
            {
                name = name.Trim();
                if (name.Length == 0 || name.Contains("/")) return;
                if (!folder && !name.Contains(".")) name += ".py";
                string path = (where == "/" ? "" : where) + "/" + name;
                bool ok = folder ? Files.CreateFolder(path) : Files.CreateFile(path, "# " + name + "\n");
                if (!ok) { console.Add($"Couldn't create '{name}'. Is the name already taken?", FarmUI.ChalkRed); return; }
                expanded.Add(where);
                selectedPath = path;
                if (!folder) OpenFile(path);
                RefreshFiles();
            });
        }

        private void PromptRename()
        {
            if (selectedPath == null || selectedPath == "/") return;
            string path = selectedPath, current = VirtualFileSystem.NameOf(path);
            Ask($"Rename {current}", "Rename", current, name =>
            {
                if (!Files.Rename(path, name)) { console.Add("Couldn't rename it. That name is taken or not allowed.", FarmUI.ChalkRed); return; }
                string parent = VirtualFileSystem.ParentOf(path);
                string moved = (parent == "/" ? "" : parent) + "/" + name.Trim();
                if (openFile == path) openFile = moved;
                else if (openFile != null && openFile.StartsWith(path + "/")) openFile = moved + openFile.Substring(path.Length);
                if (expanded.Remove(path)) expanded.Add(moved);
                selectedPath = moved;
                RefreshFiles();
                UpdateFileLabel();
            });
        }

        private void PromptDelete()
        {
            if (selectedPath == null || selectedPath == "/") return;
            string doomed = selectedPath;
            Ask($"Delete {VirtualFileSystem.NameOf(doomed)}?", "Delete", null, _ =>
            {
                if (openFile == doomed || (openFile != null && openFile.StartsWith(doomed + "/")))
                {
                    openFile = null;
                    editor.Load("");
                    dirty = false;
                }
                Files.Delete(doomed);
                selectedPath = null;
                RefreshFiles();
                UpdateFileLabel();
            });
        }

        // ── The open file ───────────────────────────────────────────────

        private void OpenFile(string path)
        {
            if (openFile == path) return;
            SaveOpenFile();
            string content = Files.ReadFile(path);
            if (content == null) return;
            openFile = path;
            editor.Load(SpacesOnly(content));
            dirty = false;
            UpdateFileLabel();
        }

        /// <summary>
        /// The editor only writes spaces. Tab used to type a tab AND four spaces, so a file where
        /// every indent is that pair gets one level for each. Any other tab counts as four spaces,
        /// as it does when the script runs.
        /// </summary>
        private static string SpacesOnly(string code)
        {
            code = code.Replace("\r\n", "\n");
            if (code.IndexOf('\t') < 0) return code;
            string[] lines = code.Split('\n');
            bool doubled = true;
            foreach (string line in lines)
            {
                string pad = line.Substring(0, line.Length - line.TrimStart(' ', '\t').Length);
                int tabs = pad.Split('\t').Length - 1;
                if (line.Trim().Length > 0 && pad.Length - tabs != tabs * 4) doubled = false;
            }
            for (int i = 0; i < lines.Length; i++)
            {
                string body = lines[i].TrimStart(' ', '\t');
                string pad = lines[i].Substring(0, lines[i].Length - body.Length);
                lines[i] = (doubled ? new string(' ', (pad.Split('\t').Length - 1) * 4) : pad) + body;
            }
            return string.Join("\n", lines).Replace("\t", "    ");
        }

        private void SaveOpenFile()
        {
            if (openFile == null || !dirty) return;
            Files.WriteFile(openFile, editor.text);
            dirty = false;
            UpdateFileLabel();
        }

        private void UpdateFileLabel() =>
            fileLabel.text = openFile == null ? "No file open" : openFile + (dirty ? "  (not saved)" : "");

        // ── Drones ──────────────────────────────────────────────────────

        private DroneController SelectedDrone()
        {
            var owned = DroneController.OwnedByLocal();
            if (owned.Count == 0) return null;
            droneIndex = (droneIndex % owned.Count + owned.Count) % owned.Count;
            return owned[droneIndex];
        }

        private void NextDrone()
        {
            droneIndex++;
            DroneController d = SelectedDrone();
            if (d != null) console.Add($"Now using {d.droneName}", FarmUI.ChalkMuted);
        }

        private void RunOnDrone()
        {
            if (openFile == null) { console.Add("Open a script first.", FarmUI.ChalkRed); return; }
            SaveOpenFile();

            DroneController drone = SelectedDrone();
            if (drone == null)
            {
                console.Add("You don't have a drone in this world yet. Put one in a Drone Pod first.", FarmUI.ChalkRed);
                return;
            }
            BindDrone(drone);
            drone.RunScript(editor.text, VirtualFileSystem.NameOf(openFile));
        }

        private void StopDrone()
        {
            // The picked drone, unless only the last one started is running.
            DroneController drone = SelectedDrone();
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

        private void OnDroneConsole(string text, DroneController.ConsoleLineKind kind) => console.Add(text, kind switch
        {
            DroneController.ConsoleLineKind.Info    => FarmUI.ChalkBlue,
            DroneController.ConsoleLineKind.Error   => FarmUI.ChalkRed,
            DroneController.ConsoleLineKind.Success => FarmUI.ChalkGreen,
            _ => FarmUI.Chalk,
        });

        // ── Questions ───────────────────────────────────────────────────

        /// <summary><paramref name="value"/> null = nothing to type: delete or not.</summary>
        private void Ask(string title, string ok, string value, Action<string> onOk)
        {
            promptTitle.text = title;
            promptOkLabel.text = ok;
            promptInput.gameObject.SetActive(value != null);
            promptWarning.SetActive(value == null);
            ((Image)promptOk.targetGraphic).sprite = value != null ? okSprite : deleteSprite;
            onPromptOk = onOk;
            prompt.SetActive(true);
            prompt.transform.SetAsLastSibling();
            if (value == null) return;
            promptInput.SetTextWithoutNotify(value);
            promptInput.Select();
            promptInput.ActivateInputField();
        }

        private void ConfirmPrompt()
        {
            Action<string> then = onPromptOk;
            ClosePrompt();
            then?.Invoke(promptInput.text);
        }

        private void ClosePrompt()
        {
            onPromptOk = null;
            prompt.SetActive(false);
        }

        // ── Per frame ───────────────────────────────────────────────────

        private void Update()
        {
            if (dirty && !LaptopUI.IsOpen) SaveOpenFile();   // closing the laptop keeps your code

            Keyboard kb = Keyboard.current;
            if (kb != null && LaptopUI.IsOpen && !prompt.activeSelf && !LaptopBattery.IsDead)
            {
                if (kb.ctrlKey.isPressed && kb.sKey.wasPressedThisFrame) SaveOpenFile();
                if (kb.f5Key.wasPressedThisFrame) { if (kb.shiftKey.isPressed) StopDrone(); else RunOnDrone(); }
            }

            if (editor.isFocused) ShowCaretPosition();
            ShowDroneStatus();
        }

        private void ShowCaretPosition()
        {
            int caret = Mathf.Clamp(editor.caretPosition, 0, editor.text.Length), line = 1, column = 1;
            for (int i = 0; i < caret; i++)
            {
                if (editor.text[i] == '\n') { line++; column = 1; }
                else column++;
            }
            Set(statusLeft, $"Line {line}, column {column}");
        }

        private void ShowDroneStatus()
        {
            var owned = DroneController.OwnedByLocal();
            DroneController d = SelectedDrone();
            Set(droneLabel, d == null ? "No drone" : owned.Count > 1 ? $"{d.droneName}  {droneIndex + 1}/{owned.Count}" : d.droneName);

            // A drone that carried on after loading was not started from here: listen to it too.
            if (d != null && d.IsRunning && (boundDrone == null || !boundDrone.IsRunning)) BindDrone(d);
            if (boundDrone != null && boundDrone.IsRunning && (d == null || !d.IsRunning)) d = boundDrone;   // show the running one

            if (d == null)
            {
                Set(statusMiddle, "");
                Set(statusRight, "No drone in this world");
                return;
            }
            Set(statusMiddle, d.IsRunning ? $"Running {d.RunningFileName}" : d.State.ToString());
            Set(statusRight, $"{d.droneName}: {d.energy:0} of {d.maxEnergy:0} energy{(d.IsCharging ? ", charging" : "")}");
        }

        private static void Set(Text label, string value) { if (label.text != value) label.text = value; }
    }
}
