// FarmOS — the laptop apps' host inside the OS shell.
//
// The laptop used to be its own full-screen desktop (wallpaper, taskbar, start
// menu) toggled with Tab. It is now the in-game mode of the OS shell (Esc),
// so this class no longer builds any UI. It keeps the API the apps already use
// (Ensure / CreateWindow / OpenApp / WindowLayer) and puts their windows in the
// shell's window layer, and it owns the two laptop-only behaviours:
//   • dock toggling per app (open → bring forward → minimise),
//   • the laptop battery: drains while an app is on screen, and at 0 every app
//     window gets a "Low battery" cover and can't be used.
using System.Collections.Generic;
using FarmOS.OS.Apps;
using FarmOS.Shell;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace FarmOS.OS
{
    public class FarmDesktop : MonoBehaviour
    {
        public static FarmDesktop Instance { get; private set; }

        /// <summary>True while the in-game desktop is on screen.</summary>
        public bool IsOpen => PauseMenu.IsOpen;

        public RectTransform WindowLayer => shell.desktop.windowLayer;

        private OSShell shell;
        private readonly List<FarmWindow> windows = new List<FarmWindow>();
        private readonly Dictionary<string, FarmWindow> byApp = new Dictionary<string, FarmWindow>();
        private readonly Dictionary<FarmWindow, GameObject> batteryCovers = new Dictionary<FarmWindow, GameObject>();
        private string openingApp;

        // ── Bootstrapping ───────────────────────────────────────────────
        public static FarmDesktop Ensure()
        {
            if (Instance != null) return Instance;
            OSShell s = OSShell.Ensure();
            if (s == null) return null;
            Instance = s.GetComponent<FarmDesktop>() ?? s.gameObject.AddComponent<FarmDesktop>();
            Instance.shell = s;
            return Instance;
        }

        private void Awake()
        {
            Instance = this;
            shell = GetComponent<OSShell>();
            DesktopShell.IsAppOpen = id => byApp.TryGetValue(id, out FarmWindow w) && w != null && !w.IsMinimized;
            DesktopShell.AppIdForWindow = go =>
            {
                foreach (var pair in byApp)
                    if (pair.Value != null && pair.Value.gameObject == go) return pair.Key;
                return null;
            };
            shell.desktop.AppRequested += ToggleApp;
        }

        private void OnDestroy()
        {
            if (shell != null && shell.desktop != null) shell.desktop.AppRequested -= ToggleApp;
            if (Instance == this) Instance = null;
        }

        // ── Apps ────────────────────────────────────────────────────────
        public void OpenApp(string id)
        {
            openingApp = id;
            try
            {
                switch (id)
                {
                    case "ide": CodeIDEApp.Open(this); break;
                    case "browser": BrowserApp.Open(this); break;
                    case "upgrades": UpgradesApp.Open(this); break;
                    case "terminal": TerminalApp.Open(this); break;
                }
            }
            finally { openingApp = null; }
        }

        /// <summary>Dock click: open the app, bring it forward, or minimise it if it's already in front.</summary>
        public void ToggleApp(string id)
        {
            if (!byApp.TryGetValue(id, out FarmWindow win) || win == null) { OpenApp(id); return; }

            bool inFront = win.transform.GetSiblingIndex() == win.transform.parent.childCount - 1;
            if (win.IsMinimized) win.Restore();
            else if (inFront) win.ToggleMinimize();
            else win.Focus();
        }

        public FarmWindow CreateWindow(string icon, string title, Vector2 size)
        {
            FarmWindow win = FarmWindow.Create(WindowLayer, icon, title, size);
            windows.Add(win);

            string app = openingApp;
            if (app != null) byApp[app] = win;

            win.Closed += () =>
            {
                windows.Remove(win);
                batteryCovers.Remove(win);
                if (app != null && byApp.TryGetValue(app, out FarmWindow w) && w == win) byApp.Remove(app);
            };

            batteryCovers[win] = BuildBatteryCover(win);
            return win;
        }

        /// <summary>Leaving a world: app windows hold references into it, so they go too.</summary>
        public void CloseAllWindows()
        {
            foreach (FarmWindow w in windows.ToArray())
                if (w != null) Destroy(w.gameObject);
            windows.Clear();
            byApp.Clear();
            batteryCovers.Clear();
        }

        // ── Laptop on/off (kept for old callers) ────────────────────────
        public void Toggle() { if (IsOpen) Close(); else Open(); }
        public void Open()   => PauseMenu.Instance?.SetOpen(true);
        public void Close()  => PauseMenu.Instance?.SetOpen(false);

        // ── Battery ─────────────────────────────────────────────────────
        private void Update()
        {
            bool inUse = false;
            if (IsOpen)
                foreach (FarmWindow w in windows)
                    if (w != null && !w.IsMinimized) { inUse = true; break; }

            LaptopBattery.Tick(Time.unscaledDeltaTime, inUse && GameRules.Bool(GameRules.LaptopBatteryDrain));

            if (Debug.isDebugBuild && Keyboard.current != null && Keyboard.current.f9Key.wasPressedThisFrame)
                LaptopBattery.Set(LaptopBattery.IsDead ? 1f : 0f);   // dev: toggle full / empty

            bool dead = LaptopBattery.IsDead;
            foreach (var pair in batteryCovers)
            {
                GameObject cover = pair.Value;
                if (cover == null) continue;
                if (cover.activeSelf != dead) cover.SetActive(dead);
                // Apps can add children after the cover was made; keep it on top.
                Transform t = cover.transform;
                if (dead && t.GetSiblingIndex() != t.parent.childCount - 1) t.SetAsLastSibling();
            }
        }

        /// <summary>
        /// The "Low battery" cover over a window's content. The header stays
        /// uncovered so the window can still be moved and closed.
        /// </summary>
        private GameObject BuildBatteryCover(FarmWindow win)
        {
            RectTransform cover = FarmUI.Rect("LowBatteryCover", win.transform);
            cover.anchorMin = Vector2.zero;
            cover.anchorMax = Vector2.one;
            cover.offsetMin = Vector2.zero;
            cover.offsetMax = new Vector2(0f, -FarmWindow.HeaderHeight);
            Image bg = cover.gameObject.AddComponent<Image>();
            bg.color = FarmUI.WindowBg;
            bg.raycastTarget = true;   // swallows clicks: the app can't be used

            RectTransform icon = FarmUI.Rect("Icon", cover);
            FarmUI.Place(icon, new Vector2(0.5f, 0.5f), new Vector2(0f, 46f), new Vector2(84f, 84f));
            icon.pivot = new Vector2(0.5f, 0.5f);
            Image iconImg = icon.gameObject.AddComponent<Image>();
            iconImg.sprite = shell.noBatteryIcon;
            iconImg.color = FarmUI.Red;
            iconImg.preserveAspect = true;
            iconImg.raycastTarget = false;

            Text title = FarmUI.Label(cover, "Title", "Low battery", 22, FarmUI.Text, TextAnchor.MiddleCenter, FontStyle.Bold);
            FarmUI.Place((RectTransform)title.transform, new Vector2(0.5f, 0.5f), new Vector2(0f, -20f), new Vector2(500f, 30f));
            ((RectTransform)title.transform).pivot = new Vector2(0.5f, 0.5f);

            Text body = FarmUI.Label(cover, "Body", "Charge your laptop to use this app.", 15, FarmUI.TextMuted, TextAnchor.MiddleCenter);
            FarmUI.Place((RectTransform)body.transform, new Vector2(0.5f, 0.5f), new Vector2(0f, -52f), new Vector2(500f, 22f));
            ((RectTransform)body.transform).pivot = new Vector2(0.5f, 0.5f);

            cover.gameObject.SetActive(LaptopBattery.IsDead);
            return cover.gameObject;
        }
    }
}
