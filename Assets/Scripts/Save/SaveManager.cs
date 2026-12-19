// Scripts/Save/SaveManager.cs
//
// The one thing the rest of the game talks to about saving.
//
// It is a DontDestroyOnLoad singleton because a session outlives the scene
// load: the main menu decides which world to open, GameWorld loads, and the
// same object has to still be there afterwards to know which slot to save back
// into. That "which world am I in" answer is the whole reason this exists
// rather than the pause menu calling SaveSlots directly.
//
// Responsibilities:
//   • holds the ACTIVE SLOT and the pending world to restore
//   • times the autosave
//   • counts play time (so the world list can show it)
//   • runs the actual capture → encode → write, and reports what it cost
//
// Only the HOST saves. A save is the authoritative world state and only the
// server has it; a joining client has no business writing one.
using System.Collections;
using UnityEngine;

public class SaveManager : MonoBehaviour
{
    public static SaveManager Instance { get; private set; }

    // ══════════════════════════════════════════════════════════════════════════
    //  Session state
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>Slot the current session reads from and writes back to.</summary>
    public string ActiveSlotId { get; private set; }

    public string ActiveWorldName { get; private set; } = "New World";

    /// <summary>
    /// The save WorldGenerator will hand to WorldRestore once generation
    /// finishes. Null for a brand-new world.
    /// </summary>
    public WorldSave PendingRestore { get; private set; }

    /// <summary>Seconds played in this world, across sessions.</summary>
    public int PlaySeconds => carriedPlaySeconds + Mathf.FloorToInt(sessionSeconds);

    private int   carriedPlaySeconds;
    private float sessionSeconds;

    /// <summary>True from the moment a save starts until it has been written.</summary>
    public bool IsSaving { get; private set; }

    /// <summary>Set after every successful save — what the pause menu reports.</summary>
    public string LastSaveSummary { get; private set; } = "";

    public event System.Action<string> SaveCompleted;

    // ══════════════════════════════════════════════════════════════════════════
    //  Autosave
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Five minutes. Long enough that the hitch of capturing a big base is
    /// rare, short enough that a crash is an annoyance rather than a session
    /// lost. A save costs a few kilobytes, so frequency is not a disk concern.
    /// </summary>
    public const float AutosaveIntervalSeconds = 300f;

    public static bool AutosaveEnabled
    {
        get => PlayerPrefs.GetInt(AutosaveKey, 1) != 0;
        set { PlayerPrefs.SetInt(AutosaveKey, value ? 1 : 0); PlayerPrefs.Save(); }
    }

    private const string AutosaveKey = "Settings.Autosave";

    private float sinceAutosave;

    // ══════════════════════════════════════════════════════════════════════════
    //  Lifecycle
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>Creates the singleton if it isn't up yet. Safe to call from anywhere.</summary>
    public static SaveManager Ensure()
    {
        if (Instance != null) return Instance;

        var go = new GameObject("SaveManager");
        DontDestroyOnLoad(go);
        return go.AddComponent<SaveManager>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    private void Update()
    {
        // Play time and the autosave clock only run inside a live world.
        if (!InWorld) return;

        sessionSeconds += Time.unscaledDeltaTime;

        if (!AutosaveEnabled || IsSaving) return;

        sinceAutosave += Time.unscaledDeltaTime;
        if (sinceAutosave < AutosaveIntervalSeconds) return;

        sinceAutosave = 0f;
        SaveNow("Autosaved");
    }

    /// <summary>
    /// True once the world exists and the local player is in it. Both halves
    /// matter: generation finishing is not the same as being able to read the
    /// player's inventory.
    /// </summary>
    private bool InWorld =>
        !string.IsNullOrEmpty(ActiveSlotId) &&
        WorldGenerator.Instance != null &&
        WorldGenerator.Instance.IsComplete &&
        PlayerInventory.LocalInstance != null;

    // ══════════════════════════════════════════════════════════════════════════
    //  Starting a session
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>Called by the menu just before hosting a brand-new world.</summary>
    /// <param name="slotId">Fixed slot (the wallpaper world's "_wallpaper"); null = derive one from the name.</param>
    public void BeginNewWorld(string worldName, int seed, Difficulty difficulty, string slotId = null, bool allowCheats = true)
    {
        ActiveWorldName    = string.IsNullOrWhiteSpace(worldName) ? "New World" : worldName.Trim();
        ActiveSlotId       = string.IsNullOrEmpty(slotId) ? SaveSlots.NewSlotId(ActiveWorldName) : slotId;
        PendingRestore     = null;
        carriedPlaySeconds = 0;
        sessionSeconds     = 0f;
        sinceAutosave      = 0f;

        // A restore from an earlier session in this process may have left a
        // spawn pose waiting for a player object that never arrived. A new world
        // must not inherit it and drop the player at someone else's base.
        PlayerController.ClearRestoredSpawn();

        PendingWorldSettings.Set(seed, difficulty);
        GameRules.ResetForNewWorld(allowCheats);
    }

    /// <summary>
    /// Called by the menu just before hosting an EXISTING world. The save is
    /// decoded here, in the menu, rather than after the scene load: a corrupt
    /// file then fails while there is still a menu to show the error on,
    /// instead of dropping the player into a half-built world.
    /// </summary>
    public bool BeginLoadWorld(string slotId)
    {
        WorldSave save = SaveSlots.Load(slotId);
        if (save == null) return false;

        ActiveSlotId       = slotId;
        ActiveWorldName    = save.worldName;
        PendingRestore     = save;
        carriedPlaySeconds = save.playSeconds;
        sessionSeconds     = 0f;
        sinceAutosave      = 0f;

        // The seed has to reach WorldGenerator the same way a new world's does
        // — the restore is a delta on top of a world generated from THIS seed,
        // so getting it wrong would rebuild the base on unfamiliar terrain.
        PendingWorldSettings.Set(save.seed, save.difficulty);
        GameRules.LoadFrom(save);
        return true;
    }

    /// <summary>Consumed by WorldGenerator once it has finished generating.</summary>
    public WorldSave ConsumePendingRestore()
    {
        WorldSave save = PendingRestore;
        PendingRestore = null;
        return save;
    }

    /// <summary>Called when leaving a world, so the menu doesn't autosave into it.</summary>
    public void EndSession()
    {
        ActiveSlotId       = null;
        PendingRestore     = null;
        carriedPlaySeconds = 0;
        sessionSeconds     = 0f;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Saving
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Whether a manual save can happen right now.
    ///
    /// Note what is NOT required: an active slot. Pressing Play on GameWorld in
    /// the editor skips the menu entirely, so there is no slot — and refusing to
    /// save a world you have just spent an hour building in the editor would be
    /// a silly way to lose it. SaveNow allocates a slot on demand instead. The
    /// autosave gate below is the one that still insists on a slot, so a session
    /// nobody asked to save never quietly writes a file.
    /// </summary>
    public bool CanSave =>
        !IsSaving &&
        WorldGenerator.Instance != null &&
        WorldGenerator.Instance.IsComplete &&
        !WorldGenerator.Instance.IsRestoring &&
        !FishNet.InstanceFinder.IsClientOnlyStarted;

    /// <summary>
    /// Captures and writes the world. Synchronous on purpose — a save has to be
    /// a single point in time, and yielding mid-capture would let the player
    /// move, mine or build into the snapshot. The cost is one frame hitch,
    /// which is the right trade for a save that is never internally
    /// inconsistent.
    /// </summary>
    public bool SaveNow(string label = "Saved")
    {
        if (!CanSave)
        {
            if (FishNet.InstanceFinder.IsClientOnlyStarted)
                Debug.Log("[Save] Only the host saves the world.");
            return false;
        }

        IsSaving = true;
        try
        {
            // Editor direct-play, or any session that never went through the
            // menu: give it a slot the first time the player actually asks to
            // save, named after the world it turned out to be.
            if (string.IsNullOrEmpty(ActiveSlotId))
            {
                ActiveWorldName = $"World {WorldGenerator.Instance.ActiveSeed}";
                ActiveSlotId    = SaveSlots.NewSlotId(ActiveWorldName);
                Debug.Log($"[Save] No save slot for this session — created '{ActiveSlotId}'.");
            }

            var watch = System.Diagnostics.Stopwatch.StartNew();

            WorldSave save = WorldCapture.Capture(ActiveWorldName, PlaySeconds);
            int bytes = SaveSlots.Save(ActiveSlotId, save);
            watch.Stop();

            if (bytes < 0)
            {
                LastSaveSummary = "Save failed";
                SaveCompleted?.Invoke(LastSaveSummary);
                return false;
            }

            sinceAutosave = 0f;

            // Signed in: back the world up in the background. Never blocks the save.
            FarmOS.Shell.AccountServices.Sync.WorldSaved(ActiveSlotId);

            string size = bytes >= 1024 ? $"{bytes / 1024f:0.0} KB" : $"{bytes} B";

            // A partial save has to say so on screen. Finding out that your
            // vehicle did not survive by reloading and looking at the empty
            // ground is not an acceptable way to learn it.
            int skipped = WorldCapture.LastSkippedBlocks;
            LastSaveSummary = skipped > 0
                ? $"{label} — {size}, but {skipped} block(s) could NOT be saved (see log)"
                : $"{label} — {size}";
            Debug.Log($"[Save] {label} '{ActiveWorldName}' — {size} " +
                      $"({save.BlockCount} blocks, {save.constructs.Count} constructs, " +
                      $"{save.harvestedIds.Count} harvested) in {watch.ElapsedMilliseconds} ms");

            SaveCompleted?.Invoke(LastSaveSummary);
            return true;
        }
        finally
        {
            IsSaving = false;
        }
    }

    /// <summary>Saves (best effort) and returns to the main menu.</summary>
    public void SaveAndQuitToMenu(string mainMenuScene = "MainMenu")
    {
        SaveNow("Saved");
        StartCoroutine(QuitToMenuRoutine(mainMenuScene));
    }

    public void QuitToMenu(string mainMenuScene = "MainMenu")
        => StartCoroutine(QuitToMenuRoutine(mainMenuScene));

    private IEnumerator QuitToMenuRoutine(string mainMenuScene)
    {
        EndSession();

        // Shut the network down before the scene swap. FishNet's own scene
        // manager owns GameWorld while a host is running, so loading over the
        // top of it while connected leaves spawned objects behind.
        var nm = FishNet.InstanceFinder.NetworkManager;
        if (nm != null)
        {
            if (FishNet.InstanceFinder.IsClientStarted) nm.ClientManager.StopConnection();
            if (FishNet.InstanceFinder.IsServerStarted) nm.ServerManager.StopConnection(true);
        }

        yield return null;

        ConstructRegistry.Clear();
        SaveId.ClearRegistry();

        UnityEngine.SceneManagement.SceneManager.LoadScene(mainMenuScene);
    }

    /// <summary>
    /// Alt-F4 / window close. A last-chance save, not a guarantee: the OS can
    /// kill the process first, which is exactly why the autosave above exists.
    /// </summary>
    private void OnApplicationQuit()
    {
        if (CanSave) SaveNow("Saved on exit");
    }
}
