// FarmOS — the in-game laptop operating system.
// Full-screen desktop with wallpaper, icons, taskbar, start menu and windows.
// Toggled with Tab (the "ToggleLaptop" input action).
using System;
using System.Collections;
using System.Collections.Generic;
using FarmOS.OS.Apps;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace FarmOS.OS
{
    public class FarmDesktop : MonoBehaviour
    {
        public static FarmDesktop Instance { get; private set; }

        public bool IsOpen { get; private set; }
        public RectTransform WindowLayer { get; private set; }

        private CanvasGroup rootGroup;
        private RectTransform shell;   // scaled for open/close animation (canvas root is driven by CanvasScaler)
        private Coroutine anim;

        private RectTransform taskbarWindowArea;
        private GameObject startMenu;
        private Text clockText;
        private Text batteryText;
        private Image batteryFill;

        private readonly List<FarmWindow> windows = new List<FarmWindow>();
        private bool cursorWasLocked;

        // ── Bootstrapping ───────────────────────────────────────────────
        public static FarmDesktop Ensure()
        {
            if (Instance != null) return Instance;

            EnsureEventSystem();

            var root = new GameObject("FarmOS Desktop",
                typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            DontDestroyOnLoad(root);

            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 300;

            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 1f;

            var desktop = root.AddComponent<FarmDesktop>();
            desktop.Build();
            return desktop;
        }

        private static void EnsureEventSystem()
        {
            if (UnityEngine.Object.FindFirstObjectByType<EventSystem>() == null)
            {
                var go = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
                DontDestroyOnLoad(go);
            }
        }

        private void Awake() => Instance = this;
        private void OnDestroy() { if (Instance == this) Instance = null; }

        // ── Build UI ────────────────────────────────────────────────────
        private void Build()
        {
            rootGroup = gameObject.AddComponent<CanvasGroup>();
            rootGroup.alpha = 0f;
            rootGroup.blocksRaycasts = false;
            rootGroup.interactable = false;

            shell = FarmUI.Rect("Shell", transform);
            FarmUI.Fill(shell);

            // wallpaper
            Image wall = FarmUI.Panel(shell, "Wallpaper", Color.white);
            FarmUI.Fill((RectTransform)wall.transform);
            wall.sprite = FarmUI.Gradient(FarmUI.Desktop1, FarmUI.Desktop2);
            wall.type = Image.Type.Simple;
            wall.raycastTarget = true;
            var wallBtn = wall.gameObject.AddComponent<Button>();
            wallBtn.transition = Selectable.Transition.None;
            wallBtn.onClick.AddListener(CloseStartMenu);

            Text watermark = FarmUI.Label(wall.transform, "Watermark", "FarmOS",
                120, new Color(1f, 1f, 1f, 0.035f), TextAnchor.MiddleCenter, FontStyle.Bold);
            FarmUI.Fill((RectTransform)watermark.transform);

            Text hint = FarmUI.Label(wall.transform, "Hint", "Tab — close laptop",
                14, new Color(1f, 1f, 1f, 0.25f), TextAnchor.MiddleRight);
            FarmUI.Place((RectTransform)hint.transform, new Vector2(1f, 1f), new Vector2(-18f, -14f), new Vector2(260f, 20f));

            BuildDesktopIcons(wall.transform);

            // windows live between wallpaper and taskbar
            WindowLayer = FarmUI.Rect("Windows", shell);
            FarmUI.Fill(WindowLayer);
            WindowLayer.offsetMin = new Vector2(0f, 46f);

            BuildTaskbar();
            BuildStartMenu();
        }

        private struct AppDef
        {
            public string Id, Icon, Title;
            public AppDef(string id, string icon, string title) { Id = id; Icon = icon; Title = title; }
        }

        private static readonly AppDef[] Apps =
        {
            new AppDef("ide", "</>", "FarmIDE"),
            new AppDef("browser", "NET", "FarmNet Browser"),
            new AppDef("upgrades", "▲", "Upgrades"),
        };

        private void BuildDesktopIcons(Transform parent)
        {
            for (int i = 0; i < Apps.Length; i++)
            {
                AppDef app = Apps[i];
                RectTransform slot = FarmUI.Rect("Icon " + app.Title, parent);
                FarmUI.Place(slot, new Vector2(0f, 1f), new Vector2(28f, -28f - i * 112f), new Vector2(92f, 96f));

                Image tile = FarmUI.Panel(slot, "Tile", new Color(1f, 1f, 1f, 0.06f), 12);
                FarmUI.Place((RectTransform)tile.transform, new Vector2(0.5f, 1f), Vector2.zero, new Vector2(64f, 64f));
                tile.raycastTarget = true;

                var btn = tile.gameObject.AddComponent<Button>();
                btn.targetGraphic = tile;
                var colors = btn.colors;
                colors.highlightedColor = new Color(1.6f, 1.6f, 1.6f, 1f);
                colors.pressedColor = new Color(1.2f, 1.2f, 1.2f, 1f);
                colors.fadeDuration = 0.08f;
                btn.colors = colors;
                string id = app.Id;
                btn.onClick.AddListener(() => OpenApp(id));

                Text glyph = FarmUI.Label(tile.transform, "Glyph", app.Icon, 20, FarmUI.Accent,
                                          TextAnchor.MiddleCenter, FontStyle.Bold);
                FarmUI.Fill((RectTransform)glyph.transform);

                Text label = FarmUI.Label(slot, "Label", app.Title, 13, FarmUI.Text, TextAnchor.UpperCenter);
                FarmUI.Place((RectTransform)label.transform, new Vector2(0.5f, 0f), new Vector2(0f, 6f), new Vector2(120f, 20f));
            }
        }

        private void BuildTaskbar()
        {
            Image bar = FarmUI.Panel(shell, "Taskbar", FarmUI.Taskbar);
            var barRt = (RectTransform)bar.transform;
            barRt.anchorMin = new Vector2(0f, 0f);
            barRt.anchorMax = new Vector2(1f, 0f);
            barRt.pivot = new Vector2(0.5f, 0f);
            barRt.offsetMin = Vector2.zero;
            barRt.offsetMax = new Vector2(0f, 44f);
            bar.raycastTarget = true;

            // start button
            Button start = FarmUI.TextButton(bar.transform, "Start", "", 14,
                new Color(1f, 1f, 1f, 0.05f), FarmUI.Text, ToggleStartMenu, 8);
            FarmUI.Place((RectTransform)start.transform, new Vector2(0f, 0.5f), new Vector2(6f, 0f), new Vector2(110f, 34f));

            // little green 2x2 logo + label
            RectTransform logo = FarmUI.Rect("Logo", start.transform);
            FarmUI.Place(logo, new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(16f, 16f));
            for (int i = 0; i < 4; i++)
            {
                Image sq = FarmUI.Panel(logo, "sq" + i, i == 3 ? FarmUI.Accent : FarmUI.AccentDim, 2);
                FarmUI.Place((RectTransform)sq.transform,
                    new Vector2(0f, 1f),
                    new Vector2((i % 2) * 9f, -(i / 2) * 9f),
                    new Vector2(7f, 7f));
                sq.raycastTarget = false;
            }
            Text startLabel = FarmUI.Label(start.transform, "Label", "FarmOS", 14, FarmUI.Text,
                                           TextAnchor.MiddleLeft, FontStyle.Bold);
            FarmUI.Place((RectTransform)startLabel.transform, new Vector2(0f, 0.5f), new Vector2(34f, 0f), new Vector2(70f, 20f));

            // window buttons area
            taskbarWindowArea = FarmUI.Rect("WindowButtons", bar.transform);
            taskbarWindowArea.anchorMin = new Vector2(0f, 0f);
            taskbarWindowArea.anchorMax = new Vector2(1f, 1f);
            taskbarWindowArea.offsetMin = new Vector2(124f, 5f);
            taskbarWindowArea.offsetMax = new Vector2(-320f, -5f);

            // battery (right side)
            RectTransform batt = FarmUI.Rect("Battery", bar.transform);
            FarmUI.Place(batt, new Vector2(1f, 0.5f), new Vector2(-90f, 0f), new Vector2(200f, 30f));

            Image battOutline = FarmUI.Panel(batt, "Outline", new Color(1f, 1f, 1f, 0.14f), 4);
            FarmUI.Place((RectTransform)battOutline.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0f), new Vector2(34f, 16f));
            battOutline.raycastTarget = false;

            batteryFill = FarmUI.Panel(battOutline.transform, "Fill", FarmUI.Accent, 3);
            var fillRt = (RectTransform)batteryFill.transform;
            fillRt.anchorMin = new Vector2(0f, 0f);
            fillRt.anchorMax = new Vector2(1f, 1f);
            fillRt.offsetMin = new Vector2(2f, 2f);
            fillRt.offsetMax = new Vector2(-2f, -2f);
            batteryFill.type = Image.Type.Filled;
            batteryFill.fillMethod = Image.FillMethod.Horizontal;
            batteryFill.raycastTarget = false;

            batteryText = FarmUI.Label(batt, "Text", "-- %", 13, FarmUI.TextMuted, TextAnchor.MiddleLeft);
            FarmUI.Place((RectTransform)batteryText.transform, new Vector2(0f, 0.5f), new Vector2(42f, 0f), new Vector2(150f, 20f));

            // clock
            clockText = FarmUI.Label(bar.transform, "Clock", "00:00", 14, FarmUI.Text, TextAnchor.MiddleRight);
            FarmUI.Place((RectTransform)clockText.transform, new Vector2(1f, 0.5f), new Vector2(-14f, 0f), new Vector2(70f, 20f));
        }

        private void BuildStartMenu()
        {
            Image menu = FarmUI.Panel(shell, "StartMenu", FarmUI.WindowBg, 10);
            FarmUI.Place((RectTransform)menu.transform, new Vector2(0f, 0f), new Vector2(6f, 50f), new Vector2(280f, 76f + Apps.Length * 52f + 58f));
            menu.raycastTarget = true;
            startMenu = menu.gameObject;

            Image border = FarmUI.Panel(menu.transform, "Border", FarmUI.Border, 10);
            border.raycastTarget = false;
            FarmUI.Fill((RectTransform)border.transform, -1f);
            border.transform.SetAsFirstSibling();

            Text header = FarmUI.Label(menu.transform, "Header", "FarmOS", 20, FarmUI.Accent,
                                       TextAnchor.MiddleLeft, FontStyle.Bold);
            FarmUI.Place((RectTransform)header.transform, new Vector2(0f, 1f), new Vector2(18f, -14f), new Vector2(160f, 26f));
            Text sub = FarmUI.Label(menu.transform, "Sub", "v1.0 — field edition", 12, FarmUI.TextMuted);
            FarmUI.Place((RectTransform)sub.transform, new Vector2(0f, 1f), new Vector2(18f, -40f), new Vector2(220f, 16f));

            for (int i = 0; i < Apps.Length; i++)
            {
                AppDef app = Apps[i];
                string id = app.Id;
                Button row = FarmUI.TextButton(menu.transform, "Row " + app.Title, "", 14,
                    new Color(1f, 1f, 1f, 0.03f), FarmUI.Text,
                    () => { CloseStartMenu(); OpenApp(id); }, 8);
                FarmUI.Place((RectTransform)row.transform, new Vector2(0.5f, 1f), new Vector2(0f, -64f - i * 52f), new Vector2(256f, 46f));

                Text g = FarmUI.Label(row.transform, "Glyph", app.Icon, 15, FarmUI.Accent,
                                      TextAnchor.MiddleCenter, FontStyle.Bold);
                FarmUI.Place((RectTransform)g.transform, new Vector2(0f, 0.5f), new Vector2(8f, 0f), new Vector2(44f, 30f));
                Text t = FarmUI.Label(row.transform, "Name", app.Title, 14, FarmUI.Text);
                FarmUI.Place((RectTransform)t.transform, new Vector2(0f, 0.5f), new Vector2(58f, 0f), new Vector2(180f, 20f));
            }

            Button closeRow = FarmUI.TextButton(menu.transform, "CloseLaptop", "Close laptop      (Tab)", 13,
                new Color(1f, 1f, 1f, 0.03f), FarmUI.TextMuted, () => { CloseStartMenu(); Close(); }, 8);
            FarmUI.Place((RectTransform)closeRow.transform, new Vector2(0.5f, 0f), new Vector2(0f, 10f), new Vector2(256f, 40f));

            startMenu.SetActive(false);
        }

        // ── Apps ────────────────────────────────────────────────────────
        public void OpenApp(string id)
        {
            switch (id)
            {
                case "ide": CodeIDEApp.Open(this); break;
                case "browser": BrowserApp.Open(this); break;
                case "upgrades": UpgradesApp.Open(this); break;
            }
        }

        public FarmWindow CreateWindow(string icon, string title, Vector2 size)
        {
            FarmWindow win = FarmWindow.Create(WindowLayer, icon, title, size);
            windows.Add(win);
            win.Closed += () => { windows.Remove(win); RebuildTaskbarButtons(); };
            win.MinimizedChanged += RebuildTaskbarButtons;
            RebuildTaskbarButtons();
            return win;
        }

        private void RebuildTaskbarButtons()
        {
            foreach (Transform child in taskbarWindowArea)
                Destroy(child.gameObject);

            for (int i = 0; i < windows.Count; i++)
            {
                FarmWindow win = windows[i];
                Button b = FarmUI.TextButton(taskbarWindowArea, "Task " + win.Title, "", 13,
                    win.IsMinimized ? new Color(1f, 1f, 1f, 0.03f) : new Color(1f, 1f, 1f, 0.08f),
                    FarmUI.Text, win.Restore, 6);
                FarmUI.Place((RectTransform)b.transform, new Vector2(0f, 0.5f), new Vector2(i * 176f, 0f), new Vector2(170f, 32f));

                Text g = FarmUI.Label(b.transform, "Glyph", win.Icon, 12, FarmUI.Accent, TextAnchor.MiddleCenter, FontStyle.Bold);
                FarmUI.Place((RectTransform)g.transform, new Vector2(0f, 0.5f), new Vector2(6f, 0f), new Vector2(34f, 20f));
                Text t = FarmUI.Label(b.transform, "Name", win.Title, 13,
                    win.IsMinimized ? FarmUI.TextMuted : FarmUI.Text);
                FarmUI.Place((RectTransform)t.transform, new Vector2(0f, 0.5f), new Vector2(44f, 0f), new Vector2(120f, 18f));

                Image underline = FarmUI.Panel(b.transform, "Underline",
                    win.IsMinimized ? Color.clear : FarmUI.Accent, 0);
                var uRt = (RectTransform)underline.transform;
                uRt.anchorMin = new Vector2(0f, 0f);
                uRt.anchorMax = new Vector2(1f, 0f);
                uRt.offsetMin = new Vector2(10f, 0f);
                uRt.offsetMax = new Vector2(-10f, 2f);
                underline.raycastTarget = false;
            }
        }

        private void ToggleStartMenu()
        {
            startMenu.SetActive(!startMenu.activeSelf);
            if (startMenu.activeSelf) startMenu.transform.SetAsLastSibling();
        }

        private void CloseStartMenu() => startMenu.SetActive(false);

        // ── Open / close the laptop ─────────────────────────────────────
        public void Toggle()
        {
            if (IsOpen) Close();
            else Open();
        }

        public void Open()
        {
            if (IsOpen) return;
            IsOpen = true;
            LaptopUI.IsOpen = true;

            cursorWasLocked = Cursor.lockState == CursorLockMode.Locked;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            if (windows.Count == 0) OpenApp("ide");   // first boot: open the IDE

            if (anim != null) StopCoroutine(anim);
            anim = StartCoroutine(CoFadeDesktop(1f));
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            LaptopUI.IsOpen = false;
            CloseStartMenu();

            // don't fight the inventory over the cursor
            bool inventoryOpen = InventoryUI.Instance != null && InventoryUI.Instance.IsOpen;
            if (cursorWasLocked && !inventoryOpen)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }

            if (anim != null) StopCoroutine(anim);
            anim = StartCoroutine(CoFadeDesktop(0f));
        }

        private IEnumerator CoFadeDesktop(float target)
        {
            rootGroup.blocksRaycasts = target > 0.5f;
            rootGroup.interactable = target > 0.5f;

            float from = rootGroup.alpha;
            float fromScale = shell.localScale.x;
            float toScale = 1f;
            if (target > 0.5f) { shell.localScale = Vector3.one * 1.03f; fromScale = 1.03f; }
            else toScale = 1.02f;

            const float dur = 0.18f;
            float t = 0f;
            while (t < dur)
            {
                t += Time.unscaledDeltaTime;
                float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / dur));
                rootGroup.alpha = Mathf.Lerp(from, target, k);
                float s = Mathf.Lerp(fromScale, toScale, k);
                shell.localScale = new Vector3(s, s, 1f);
                yield return null;
            }
            rootGroup.alpha = target;
            shell.localScale = Vector3.one;
            anim = null;
        }

        // ── Frame update ────────────────────────────────────────────────
        private void Update()
        {
            if (!IsOpen) return;

            if (clockText != null)
                clockText.text = DateTime.Now.ToString("HH:mm");

            var owned = DroneController.OwnedByLocal();
            DroneController drone = owned.Count > 0 ? owned[0] : null;
            if (drone != null)
            {
                float pct = drone.maxEnergy > 0f ? drone.energy / drone.maxEnergy : 0f;
                batteryFill.fillAmount = pct;
                batteryFill.color = pct > 0.5f ? FarmUI.Accent : (pct > 0.2f ? FarmUI.Amber : FarmUI.Red);
                string extra = owned.Count > 1 ? $"  (+{owned.Count - 1})" : "";
                string charging = drone.IsCharging ? "  ++" : "";
                batteryText.text = $"{drone.droneName}  {Mathf.RoundToInt(pct * 100f)}%{charging}{extra}";
            }
            else
            {
                batteryFill.fillAmount = 0f;
                batteryText.text = "no drone linked";
            }
        }
    }
}
