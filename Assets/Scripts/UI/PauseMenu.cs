// Scripts/UI/PauseMenu.cs
//
// What Esc and ` do while a world is running.
//
//   Esc  The pause board (Resume, Save world, Open laptop, Settings, Save and
//        quit, Quit without saving) over the game. Playing alone, the world
//        really stops; with anyone else connected it can't, so it keeps running.
//   `    The laptop: the game zooms out into a framed window (GameWindow) and
//        keeps running while you code, so you can watch your machines work.
//
// It has no UI of its own; the shell (OSShell prefab) is the UI. The class name
// and IsOpen ("is a full-screen menu up?") are read by input gates all over the
// game. IsOpen covers both; IsLaptopOpen is just the laptop.
//
// ESCAPE IS SHARED. Chests, the part menu and the inventory close themselves on
// Escape, and a player expects to back out of those first. So the key closes the
// topmost thing first (HandleEscape).
using FarmOS.OS;
using FarmOS.Shell;
using UnityEngine;
using UnityEngine.InputSystem;

public class PauseMenu : MonoBehaviour
{
    public static PauseMenu Instance { get; private set; }

    /// <summary>True while the pause board or the laptop is up. Read by input gates.</summary>
    public static bool IsOpen { get; private set; }

    public static bool IsLaptopOpen => LaptopUI.IsOpen;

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
        desktop.EnterGame();
        desktop.SaveRequested        += OnSave;
        desktop.SaveAndQuitRequested += OnSaveAndQuit;
        desktop.QuitRequested        += OnQuitWithoutSaving;
        desktop.ResumeRequested      += Close;
        desktop.LaptopRequested      += OpenLaptop;

        SetState(false, false);
    }

    private void OnDestroy()
    {
        if (Instance != this) return;

        if (desktop != null)
        {
            desktop.SaveRequested        -= OnSave;
            desktop.SaveAndQuitRequested -= OnSaveAndQuit;
            desktop.QuitRequested        -= OnQuitWithoutSaving;
            desktop.ResumeRequested      -= Close;
            desktop.LaptopRequested      -= OpenLaptop;
            desktop.LeaveGame();
        }

        // App windows hold references into the world we're leaving.
        if (FarmDesktop.Instance != null) FarmDesktop.Instance.CloseAllWindows();

        SetState(false, false);
        SetHudVisible(true);
        Instance = null;
    }

    private void Update()
    {
        // The player object going away means we left the world.
        if (PlayerInventory.LocalInstance == null) { Destroy(gameObject); return; }

        HandleEscape();
        HandleLaptopKey();
        SetFrozen(IsOpen && !IsLaptopOpen && PlayingAlone);   // every frame: someone may join while it's paused

        // The HUD steps aside for the pause board, the laptop and the loading screen.
        bool hud = desktop == null || !desktop.IsVisible;
        if (hud != hudShown) { hudShown = hud; SetHudVisible(hud); }
    }

    /// <summary>
    /// Escape closes the topmost thing. Only when nothing else is up does it pause.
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

        if (IsOpen && desktop.CloseTopBoard()) return;   // Settings, over the pause board
        if (IsOpen) Close();
        else Pause();
    }

    /// <summary>
    /// ` (the key above Tab) opens the laptop and closes it again. The laptop's text
    /// boxes ignore that key (FarmUI.SkipLaptopKey), so it never lands in your code.
    /// </summary>
    private void HandleLaptopKey()
    {
        Keyboard kb = Keyboard.current;
        if (kb == null || !kb.backquoteKey.wasPressedThisFrame || kb.shiftKey.isPressed || kb.ctrlKey.isPressed) return;
        if (desktop.gameWindow.IsBusy) return;
        if (IsLaptopOpen) { Close(); return; }
        if (IsOpen) { OpenLaptop(); return; }   // from the pause board
        if (ContainerUI.IsOpen || PartMenuUI.IsOpen || InventorySystem.IsInventoryOpen || InventorySystem.IsSearchFocused) return;
        OpenLaptop();
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Open / close
    // ══════════════════════════════════════════════════════════════════════════

    public void Pause()
    {
        if (IsOpen || desktop.gameWindow.IsBusy) return;
        SetState(true, false);
        desktop.ShowPause(PlayingAlone ? "Paused" : "Menu", WorldName);
    }

    public void OpenLaptop()
    {
        if (IsLaptopOpen || desktop.gameWindow.IsBusy) return;
        desktop.HidePause();
        SetState(true, true);
        desktop.ShowLaptop(WorldName);
    }

    /// <summary>Back to the game from whichever is open.</summary>
    public void Close()
    {
        if (!IsOpen || desktop.gameWindow.IsBusy) return;
        if (IsLaptopOpen) desktop.HideLaptop();
        else desktop.HidePause();
        SetState(false, false);
    }

    private static void SetState(bool open, bool laptop)
    {
        IsOpen = open;
        LaptopUI.IsOpen = laptop;
        if (!open || laptop) SetFrozen(false);
        UICursorState.Refresh();
    }

    private static string WorldName =>
        SaveManager.Instance != null && !string.IsNullOrEmpty(SaveManager.Instance.ActiveWorldName)
            ? SaveManager.Instance.ActiveWorldName : "This world";

    /// <summary>Hosting with nobody else connected.</summary>
    private static bool PlayingAlone
    {
        get
        {
            var nm = FishNet.InstanceFinder.NetworkManager;
            return nm != null && nm.IsServerStarted && nm.ServerManager.Clients.Count <= 1;
        }
    }

    private static void SetFrozen(bool frozen)
    {
        float scale = frozen ? 0f : 1f;
        if (Time.timeScale != scale) Time.timeScale = scale;
    }

    /// <summary>
    /// The game HUD is the inventory's canvas.
    /// </summary>
    private static void SetHudVisible(bool visible)
    {
        if (InventoryUI.Instance == null) return;
        Canvas hud = InventoryUI.Instance.GetComponentInParent<Canvas>();
        if (hud != null) hud.enabled = visible;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Pause board actions
    // ══════════════════════════════════════════════════════════════════════════

    private void OnSave()
    {
        SaveManager sm = SaveManager.Instance;
        if (sm == null) { desktop.SetPauseStatus("No save session."); return; }

        if (!sm.CanSave)
        {
            desktop.SetPauseStatus(FishNet.InstanceFinder.IsClientOnlyStarted
                ? "Only the host can save this world."
                : "Can't save right now.");
            return;
        }

        bool ok = sm.SaveNow();
        if (ok && WallpaperWorld.IsActive) WallpaperSnapshot.Capture();
        desktop.SetPauseStatus(ok ? sm.LastSaveSummary : "Save failed. See the log.");
    }

    private void OnSaveAndQuit()
    {
        SaveManager sm = SaveManager.Instance;

        // Saving the wallpaper world also updates the main menu background.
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

    private void LeaveWorld()
    {
        SetState(false, false);
        if (desktop != null) desktop.LeaveGame();
    }
}
