// Scripts/UI/PauseMenu.cs
//
// The in-game desktop. Esc zooms the game out into a framed window on the OS
// shell's desktop (GAME mode; see GameWindow): the world keeps running, the laptop apps
// (IDE, Browser, Upgrades) open from the dock at the bottom, and Save /
// Save & quit / Quit without saving live in the power menu (top right).
//
// The class keeps its old name because input gates all over the game already
// read PauseMenu.IsOpen ("is a full-screen menu up?"). It has no UI of its own
// any more — the shell (OSShell prefab) is the UI.
//
// ESCAPE IS SHARED. ContainerUI closes itself on Escape, and the part menu and
// the inventory are windows a player expects Escape to back out of before it
// means "desktop". So the key closes the topmost thing first (HandleEscape).
//
// TIME KEEPS RUNNING. The old pause menu froze Time.timeScale in solo play; the
// desktop doesn't, because the point of it is watching your machines and drones
// work behind the apps — the way the laptop behaved before.
using FarmOS.OS;
using FarmOS.Shell;
using UnityEngine;
using UnityEngine.InputSystem;

public class PauseMenu : MonoBehaviour
{
    public static PauseMenu Instance { get; private set; }

    /// <summary>True while the in-game desktop is on screen. Read by input gates.</summary>
    public static bool IsOpen { get; private set; }

    private const string MainMenuScene = "MainMenu";

    private DesktopShell desktop;
    private bool hudShown = true;

    // ══════════════════════════════════════════════════════════════════════════
    //  Bootstrap
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Installs itself once a world is running, gated on the local player
    /// existing so the main menu never gets one.
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (Object.FindFirstObjectByType<Installer>() != null) return;

        var go = new GameObject("~PauseMenuInstaller") { hideFlags = HideFlags.HideInHierarchy };
        go.AddComponent<Installer>();
        DontDestroyOnLoad(go);
    }

    private sealed class Installer : MonoBehaviour
    {
        private void Update()
        {
            if (Instance != null) return;
            if (PlayerInventory.LocalInstance == null) return;   // not in a world yet

            var go = new GameObject("PauseMenu");
            go.AddComponent<PauseMenu>();
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Lifecycle
    // ══════════════════════════════════════════════════════════════════════════

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;

        InventoryUI.EnsureEventSystem();
        ControlSettings.Apply();
        SaveManager.Ensure();

        OSShell shell = OSShell.Ensure();
        if (shell == null) { enabled = false; return; }
        FarmDesktop.Ensure();

        desktop = shell.desktop;
        desktop.EnterGame(SaveManager.Instance != null ? SaveManager.Instance.ActiveWorldName : null);
        desktop.SaveRequested        += OnSave;
        desktop.SaveAndQuitRequested += OnSaveAndQuit;
        desktop.QuitRequested        += OnQuitWithoutSaving;
        desktop.ReturnToGameRequested += OnReturnToGame;

        SetOpen(false);
    }

    private void OnDestroy()
    {
        if (Instance != this) return;

        if (desktop != null)
        {
            desktop.SaveRequested        -= OnSave;
            desktop.SaveAndQuitRequested -= OnSaveAndQuit;
            desktop.QuitRequested        -= OnQuitWithoutSaving;
            desktop.ReturnToGameRequested -= OnReturnToGame;
            desktop.LeaveGame();
        }

        // App windows hold references into the world we're leaving.
        if (FarmDesktop.Instance != null) FarmDesktop.Instance.CloseAllWindows();

        IsOpen = false;
        LaptopUI.IsOpen = false;
        SetHudVisible(true);
        Instance = null;
    }

    private void Update()
    {
        // The player object going away means we left the world — the desktop
        // session belongs to a world, not to the app.
        if (PlayerInventory.LocalInstance == null) { Destroy(gameObject); return; }

        HandleEscape();

        // The HUD follows the desktop's actual visibility, so it comes back
        // only once the zoom-in has finished (and stays hidden while loading).
        bool hud = desktop == null || !desktop.IsVisible;
        if (hud != hudShown) { hudShown = hud; SetHudVisible(hud); }
    }

    /// <summary>
    /// Escape closes the topmost thing. Only when nothing else is up does it
    /// switch between the game and the desktop.
    ///
    /// The inventory, container and part menu each close themselves on Escape
    /// (through UIEscape, so only one of us acts per press). While one of them
    /// is open this leaves the press alone for it. If it already ran this
    /// frame and closed, the press is consumed and TryConsume below says no.
    /// </summary>
    private void HandleEscape()
    {
        if (!UIEscape.PressedThisFrame) return;
        if (desktop.gameWindow.IsBusy) return;   // mid-load or mid-zoom

        if (ContainerUI.IsOpen || PartMenuUI.IsOpen || InventorySystem.IsInventoryOpen) return;

        if (!UIEscape.TryConsume()) return;      // a window took this press

        if (IsOpen && desktop.IsSystemMenuOpen) { desktop.CloseSystemMenu(); return; }

        SetOpen(!IsOpen);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Open / close
    // ══════════════════════════════════════════════════════════════════════════

    public void SetOpen(bool open)
    {
        IsOpen = open;
        LaptopUI.IsOpen = open;   // older code reads this as "laptop on screen"

        if (desktop != null)
        {
            if (open) desktop.ShowInGame();
            else      desktop.HideInGame();
        }

        UICursorState.Refresh();
    }

    /// <summary>
    /// The hotbar sits exactly where the dock goes, so the game HUD steps aside
    /// while the desktop is up (it's the inventory's canvas).
    /// </summary>
    private static void SetHudVisible(bool visible)
    {
        if (InventoryUI.Instance == null) return;
        Canvas hud = InventoryUI.Instance.GetComponentInParent<Canvas>();
        if (hud != null) hud.enabled = visible;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Power menu actions
    // ══════════════════════════════════════════════════════════════════════════

    private void OnSave()
    {
        SaveManager sm = SaveManager.Instance;
        if (sm == null) { desktop.SetSystemStatus("No save session."); return; }

        if (!sm.CanSave)
        {
            desktop.SetSystemStatus(FishNet.InstanceFinder.IsClientOnlyStarted
                ? "Only the host can save this world."
                : "Can't save right now.");
            return;
        }

        bool ok = sm.SaveNow();
        if (ok && WallpaperWorld.IsActive) WallpaperSnapshot.Capture();
        desktop.SetSystemStatus(ok ? sm.LastSaveSummary : "Save failed. See the log.");
    }

    private void OnSaveAndQuit()
    {
        SaveManager sm = SaveManager.Instance;

        // Saving the wallpaper world also updates the desktop background.
        // Before LeaveWorld, while the world is still loaded.
        if (sm != null && sm.CanSave && WallpaperWorld.IsActive) WallpaperSnapshot.Capture();

        LeaveWorld();

        if (sm != null && sm.CanSave) sm.SaveAndQuitToMenu(MainMenuScene);
        else if (sm != null)          sm.QuitToMenu(MainMenuScene);
        else                          UnityEngine.SceneManagement.SceneManager.LoadScene(MainMenuScene);
    }

    private void OnQuitWithoutSaving()
    {
        LeaveWorld();

        if (SaveManager.Instance != null) SaveManager.Instance.QuitToMenu(MainMenuScene);
        else UnityEngine.SceneManagement.SceneManager.LoadScene(MainMenuScene);
    }

    private void OnReturnToGame() => SetOpen(false);   // clicked the framed game

    private void LeaveWorld()
    {
        IsOpen = false;
        LaptopUI.IsOpen = false;
        if (desktop != null) desktop.LeaveGame();
    }
}
