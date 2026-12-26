// FarmOS — the laptop's apps.
//
// The laptop (` in a world) is a view of the OS shell (DesktopShell). This class
// opens the app prefabs in the shell's window layer:
//   • a click on an app's button opens it, brings it forward, or minimises it if
//     it's already in front,
//   • a click anywhere in an app brings it forward,
//   • the battery drains while an app is on screen; at 0 every app is covered by
//     "Out of battery" and can't be used.
using System.Collections.Generic;
using FarmOS.Shell;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace FarmOS.OS
{
    public class FarmDesktop : MonoBehaviour
    {
        public static FarmDesktop Instance { get; private set; }

        /// <summary>True while the laptop is on screen.</summary>
        public bool IsOpen => PauseMenu.IsLaptopOpen;

        private const string PrefabFolder = "UI/Laptop/";   // under Resources

        private OSShell shell;
        private readonly Dictionary<string, FarmWindow> apps = new Dictionary<string, FarmWindow>();
        private readonly List<RaycastResult> hits = new List<RaycastResult>();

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
            DesktopShell.IsAppOpen = id => apps.TryGetValue(id, out FarmWindow w) && w != null && !w.IsMinimized;
            DesktopShell.AppIdForWindow = go =>
            {
                foreach (var pair in apps)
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

        /// <summary>"ide", "browser", "upgrades" or "terminal".</summary>
        public FarmWindow OpenApp(string id)
        {
            if (apps.TryGetValue(id, out FarmWindow open) && open != null) { open.Restore(); return open; }

            string file = id switch { "ide" => "Code", "browser" => "Manual", "upgrades" => "Upgrades", "terminal" => "Terminal", _ => null };
            var prefab = file != null ? Resources.Load<FarmWindow>(PrefabFolder + file) : null;
            if (prefab == null)
            {
                Debug.LogError($"[FarmDesktop] Missing Resources/{PrefabFolder}{file}.prefab. Run FarmOS ▸ UI ▸ Build Laptop Apps.");
                return null;
            }

            RectTransform layer = shell.desktop.windowLayer;
            int others = layer.childCount;
            FarmWindow win = Instantiate(prefab, layer, false);
            win.name = file;
            // A little to the side of the ones already open.
            ((RectTransform)win.transform).anchoredPosition += new Vector2(others % 5 * 30f, -(others % 5) * 14f);

            apps[id] = win;
            win.Closed += () => { if (apps.TryGetValue(id, out FarmWindow w) && w == win) apps.Remove(id); };
            return win;
        }

        public void ToggleApp(string id)
        {
            if (!apps.TryGetValue(id, out FarmWindow win) || win == null || win.IsMinimized) { OpenApp(id); return; }
            if (win.transform.GetSiblingIndex() == win.transform.parent.childCount - 1) win.ToggleMinimize();
            else win.Focus();
        }

        /// <summary>Leaving a world: apps hold references into it, so they go too.</summary>
        public void CloseAllWindows()
        {
            foreach (FarmWindow w in apps.Values)
                if (w != null) Destroy(w.gameObject);
            apps.Clear();
        }

        // ── Per frame ───────────────────────────────────────────────────

        private void Update()
        {
            bool inUse = false;
            if (IsOpen)
            {
                foreach (FarmWindow w in apps.Values)
                    if (w != null && !w.IsMinimized) { inUse = true; break; }
                FocusClicked();
            }

            LaptopBattery.Tick(Time.unscaledDeltaTime, inUse && GameRules.Bool(GameRules.LaptopBatteryDrain));

            if (Debug.isDebugBuild && Keyboard.current != null && Keyboard.current.f9Key.wasPressedThisFrame)
                LaptopBattery.Set(LaptopBattery.IsDead ? 1f : 0f);   // dev: toggle full / empty

            bool dead = LaptopBattery.IsDead;
            foreach (FarmWindow w in apps.Values)
                if (w != null && w.batteryCover.activeSelf != dead) w.batteryCover.SetActive(dead);
        }

        /// <summary>Buttons and text boxes swallow clicks, so the board under the pointer is looked up here.</summary>
        private void FocusClicked()
        {
            Mouse mouse = Mouse.current;
            if (mouse == null || !mouse.leftButton.wasPressedThisFrame || EventSystem.current == null) return;
            hits.Clear();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = mouse.position.ReadValue() }, hits);
            if (hits.Count == 0) return;
            var win = hits[0].gameObject.GetComponentInParent<FarmWindow>();
            if (win != null) win.Focus();
        }
    }
}
