// Scripts/UI/MainMenuManager.cs
// Runs the MainMenu scene: boot → (login) → desktop, and does the actual work
// behind the desktop's buttons (load / create / join a world).
//
// The UI itself is NOT built here any more. It is prebuilt in the scene by
// FarmOS ▸ UI ▸ Build OS Shell (Assets/Editor/OSShellBuilder.cs) and can be
// edited in the Inspector; this script just holds two references to it.
//
// Loading still happens in TWO STEPS, and the order matters. The save file is
// decoded HERE, in the menu, before anything is hosted — so a corrupt or
// newer-than-this-build file fails while there is still a menu to show the error
// on, instead of dropping the player into a world that cannot be finished. Only
// once the decode succeeds does the host start and the scene load.
using FarmOS.Shell;
using FishNet;
using FishNet.Managing.Scened;
using FishNet.Transporting;
using UnityEngine;

public class MainMenuManager : MonoBehaviour
{
    // The shell is the persistent OSShell prefab (see OSShell.cs), not part of
    // this scene, so it's looked up at Start rather than wired in the Inspector.
    private BootScreen boot;
    private DesktopShell desktop;

    [Header("Settings")]
    [SerializeField] private string gameSceneName = "GameWorld";
    [SerializeField] private ushort port          = 7777;

    /// <summary>
    /// Boot runs once per launch. Coming back from GameWorld reloads this scene,
    /// and that should land on the desktop, not replay the power-on.
    /// </summary>
    private static bool bootedThisRun;

    private bool hosting;
    private bool joining;   // a Join() is in flight (so a Stopped event means it failed)

    private void Start()
    {
        // The menu is where a session's save slot is chosen, so the manager that
        // holds it has to exist before any button is pressed. It survives the
        // scene load into GameWorld and back out again.
        SaveManager.Ensure();
        WallpaperWorld.IsActive = false;   // back at the menu: whatever was played last is over

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible   = true;

        OSShell shell = OSShell.Ensure();
        if (shell == null) return;   // OSShell logs what's missing
        boot = shell.boot;
        desktop = shell.desktop;

        desktop.PlayWorldRequested   += LoadWorld;
        desktop.CreateWorldRequested += StartNewWorld;
        desktop.JoinRequested        += Join;
        desktop.LogOutRequested      += LogOut;
        desktop.ShutDownRequested    += ShutDown;
        desktop.WallpaperRequested   += OpenWallpaperWorld;

        if (InstanceFinder.ClientManager != null)
            InstanceFinder.ClientManager.OnClientConnectionState += OnClientState;

        AuthSession session = AccountServices.Auth.Current;
        if (bootedThisRun && session != null)
        {
            boot.gameObject.SetActive(false);
            desktop.Show(session);
        }
        else
        {
            desktop.HideInstant();
            StartCoroutine(boot.RunBoot(OnSignedIn));
        }
    }

    private void OnDestroy()
    {
        if (InstanceFinder.ClientManager != null)
            InstanceFinder.ClientManager.OnClientConnectionState -= OnClientState;

        // The shell outlives this scene; don't leave it calling into a destroyed menu.
        if (desktop != null)
        {
            desktop.PlayWorldRequested   -= LoadWorld;
            desktop.CreateWorldRequested -= StartNewWorld;
            desktop.JoinRequested        -= Join;
            desktop.LogOutRequested      -= LogOut;
            desktop.ShutDownRequested    -= ShutDown;
            desktop.WallpaperRequested   -= OpenWallpaperWorld;
        }
    }

    // ── Shell flow ────────────────────────────────────────────────────────────

    private void OnSignedIn(AuthSession session)
    {
        bootedThisRun = true;
        desktop.Show(session);               // underneath the boot layer…
        StartCoroutine(boot.Hide());         // …which fades away to reveal it
    }

    private void LogOut()
    {
        AccountServices.Auth.SignOut();
        StartCoroutine(boot.RunLogin(OnSignedIn));
    }

    private void ShutDown()
    {
        StartCoroutine(boot.RunShutdown());
    }

    // ── World actions ─────────────────────────────────────────────────────────

    /// <summary>
    /// The wallpaper world: a small creative world (WallpaperWorld) in its own
    /// reserved save slot, created on first open and loaded after that.
    /// </summary>
    private void OpenWallpaperWorld()
    {
        AuthSession s = AccountServices.Auth.Current;
        if (s == null || s.IsGuest || s.IsOffline || !AccountServices.IsOnline) OpenWallpaperNow();
        else StartCoroutine(SyncThenOpenWallpaper(s));
    }

    /// <summary>Signed in: get the newest wallpaper first, another PC may have changed it.</summary>
    private System.Collections.IEnumerator SyncThenOpenWallpaper(AuthSession s)
    {
        if (openingWallpaper) yield break;      // a second click while the first is still checking
        openingWallpaper = true;
        var t = AccountServices.Sync.SyncWorldAsync(s, WallpaperWorld.SlotId, allowPull: true);
        float giveUp = Time.unscaledTime + 8f;
        while (!t.IsCompleted && Time.unscaledTime < giveUp) yield return null;
        openingWallpaper = false;

        if (!t.IsCompleted) Debug.LogWarning("[CloudSync] Cloud check timed out — opening the wallpaper world on this PC.");
        OpenWallpaperNow();
    }

    private bool openingWallpaper;

    private void OpenWallpaperNow()
    {
        WallpaperWorld.IsActive = true;
        SaveManager sm = SaveManager.Ensure();

        if (SaveSlots.Exists(WallpaperWorld.SlotId))
        {
            if (!sm.BeginLoadWorld(WallpaperWorld.SlotId))
            {
                WallpaperWorld.IsActive = false;
                desktop.worldsWindow.Open();
                desktop.worldsWindow.SetStatus("The wallpaper world couldn't be read. Check the log for details.");
                return;
            }
        }
        else
        {
            sm.BeginNewWorld(WallpaperWorld.WorldName, WallpaperWorld.Seed, Difficulty.Easy, WallpaperWorld.SlotId);
        }

        EnterLoading(WallpaperWorld.WorldName);
        StartAfterWindowOpens(StartHost);
    }

    private void StartNewWorld(string worldName, string seedText, Difficulty difficulty, bool allowCheats)
    {
        WallpaperWorld.IsActive = false;
        int seed = ParseSeed(seedText);
        DifficultySettings.LastUsed = difficulty;

        // BeginNewWorld allocates the save slot AND pushes the seed/difficulty
        // through PendingWorldSettings, so WorldGenerator reads it exactly as before.
        SaveManager.Ensure().BeginNewWorld(worldName, seed, difficulty, null, allowCheats);

        EnterLoading(SaveManager.Instance != null ? SaveManager.Instance.ActiveWorldName : "World");
        StartAfterWindowOpens(StartHost);
    }

    /// <summary>
    /// Signed in: bring this world in line with its cloud copy first (another PC
    /// may have played it since), then load. Offline, a guest, or the server not
    /// answering within a few seconds: just load what's on this PC.
    /// </summary>
    private void LoadWorld(string slotId)
    {
        AuthSession s = AccountServices.Auth.Current;
        if (s == null || s.IsGuest || s.IsOffline || !AccountServices.IsOnline)
        {
            LoadWorldNow(slotId);
            return;
        }
        StartCoroutine(SyncThenLoad(slotId, s));
    }

    private System.Collections.IEnumerator SyncThenLoad(string slotId, AuthSession s)
    {
        desktop.worldsWindow.SetStatus("Checking the cloud copy…");
        var t = AccountServices.Sync.SyncWorldAsync(s, slotId, allowPull: true);
        float giveUp = Time.unscaledTime + 8f;
        while (!t.IsCompleted && Time.unscaledTime < giveUp) yield return null;

        if (t.IsCompleted && t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion)
        {
            SyncResult r = t.Result;
            if (r.Conflicts > 0)
            {
                // Both copies were kept; let the player pick instead of loading one silently.
                desktop.worldsWindow.Open();
                desktop.worldsWindow.Refresh();
                desktop.worldsWindow.SetStatus("This world changed on another PC too — both copies are in the list now.");
                yield break;
            }
            if (!r.Ok) Debug.LogWarning($"[CloudSync] {r.Error} — loading the copy on this PC.");
        }
        else Debug.LogWarning("[CloudSync] Cloud check timed out — loading the copy on this PC.");

        desktop.worldsWindow.SetStatus("");
        LoadWorldNow(slotId);
    }

    /// <summary>Decodes the save, then hosts — in that order (see top of file).</summary>
    private void LoadWorldNow(string slotId)
    {
        WallpaperWorld.IsActive = slotId == WallpaperWorld.SlotId;
        if (!SaveManager.Ensure().BeginLoadWorld(slotId))
        {
            desktop.worldsWindow.Open();
            desktop.worldsWindow.SetStatus("That world couldn't be read. Check the log for details.");
            return;
        }

        EnterLoading(SaveManager.Instance != null ? SaveManager.Instance.ActiveWorldName : "World");
        StartAfterWindowOpens(StartHost);
    }

    private void Join(string ip)
    {
        WallpaperWorld.IsActive = false;
        joining = true;
        desktop.multiplayerWindow.SetStatus($"Connecting to {ip}…");
        EnterLoading($"Joining {ip}");
        StartAfterWindowOpens(() => InstanceFinder.NetworkManager.ClientManager.StartConnection(ip, port));
    }

    /// <summary>
    /// The world loads inside a window on the desktop (GameWindow), which zooms
    /// to full screen once it's ready.
    /// </summary>
    private void EnterLoading(string title)
    {
        SaveManager sm = SaveManager.Instance;
        string subtitle = sm != null && sm.PendingRestore != null
            ? $"{sm.PendingRestore.BlockCount:N0} blocks to rebuild"
            : "";
        desktop.BeginWorldLoad(title, subtitle);
    }

    /// <summary>
    /// Starting the host and loading the scene stalls the main thread for a
    /// moment. Doing it after the loading window has finished its open
    /// animation means the stall lands on a fully drawn window (bar paused)
    /// instead of freezing it half-faded over the desktop.
    /// </summary>
    private void StartAfterWindowOpens(System.Action start)
    {
        StartCoroutine(Co());
        System.Collections.IEnumerator Co()
        {
            yield return ShellAnim.Wait(0.3f);
            yield return null;   // one more frame so the finished window is actually on screen
            start();
        }
    }

    /// <summary>Blank → 0 (WorldGenerator picks a random seed). A plain integer is used
    /// as-is. Anything else is hashed so players can type a memorable word as a seed.</summary>
    private static int ParseSeed(string text)
    {
        text = text?.Trim() ?? "";
        if (text.Length == 0) return 0;
        if (int.TryParse(text, out int n)) return n;
        int hash = text.GetHashCode();
        if (hash == int.MinValue) hash = int.MaxValue; // Math.Abs(int.MinValue) overflows
        return hash == 0 ? 1 : System.Math.Abs(hash);  // WorldGenerator treats 0 as "random"
    }

    // ── Networking ────────────────────────────────────────────────────────────

    private void StartHost()
    {
        hosting = true;
        InstanceFinder.NetworkManager.ServerManager.StartConnection(port);
        InstanceFinder.NetworkManager.ClientManager.StartConnection("localhost", port);
        // LoadGame() is called in OnClientState once the local client is connected
    }

    private void LoadGame()
    {
        var sld = new SceneLoadData(gameSceneName) { ReplaceScenes = ReplaceOption.All };
        InstanceFinder.NetworkManager.SceneManager.LoadGlobalScenes(sld);
    }

    private void OnClientState(ClientConnectionStateArgs args)
    {
        if (args.ConnectionState == LocalConnectionState.Started)
        {
            joining = false;
            if (hosting) LoadGame();
            else desktop.multiplayerWindow.SetStatus("Connected. Loading world…");
        }
        else if (args.ConnectionState == LocalConnectionState.Stopped)
        {
            hosting = false;
            desktop.AbortWorldLoad();       // in case a join failed before any scene load started
            if (!joining) return;           // e.g. the host stopping as we come back from a world
            joining = false;
            if (!desktop.IsVisible) desktop.Show(AccountServices.Auth.Current);
            desktop.multiplayerWindow.Open();
            desktop.multiplayerWindow.SetStatus("Couldn't connect. Check the IP and try again.");
        }
    }
}
