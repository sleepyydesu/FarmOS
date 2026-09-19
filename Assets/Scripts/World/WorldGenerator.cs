// Scripts/World/WorldGenerator.cs
// Attach this to an empty GameObject called "WorldGenerator" in your scene.
//
// Seed:
//   • Leave worldSeed = 0 to get a random seed each play-through.
//   • Set any non-zero value for a reproducible world.
//   • The seed is applied to both terrain noise and resource placement.
//   • If the main menu's New World panel set a seed/difficulty via PendingWorldSettings,
//     that overrides the inspector value — see GenerateRoutine(). Testing GameWorld
//     directly in the Editor (no menu involved) just uses worldSeed as-is.
//
// Loading a save:
//   A save stores the seed, not the world. So loading one runs exactly the same
//   generation as a new world — with the saved seed — and then hands the save to
//   WorldRestore, which subtracts what the player removed and rebuilds what they
//   built. That ordering is not an implementation detail, it is the reason a
//   world file is a few kilobytes instead of a few hundred megabytes.
//
// Progress:
//   Generation runs as a coroutine so a loading screen can animate smoothly instead of the
//   app freezing for the several seconds real world-gen takes. Progress01 combines every
//   phase into a single 0-1 value, weighted by how long each phase actually takes, and
//   PhaseLabel names the phase so the loading screen can say what is slow rather than
//   showing one message for eight seconds.
using UnityEngine;
using System.Collections;

public class WorldGenerator : MonoBehaviour
{
    public static WorldGenerator Instance { get; private set; }

    [Header("Sub-systems")]
    public TerrainManager  terrainManager;
    public ResourceSpawner resourceSpawner;
    public WorldWaterPlane waterPlane;

    [Header("Seed")]
    [Tooltip("0 = random seed each run. Any other value = reproducible world.")]
    public int worldSeed = 0;

    // The seed/difficulty actually used this session
    public int        ActiveSeed       { get; private set; }
    public Difficulty ActiveDifficulty { get; private set; } = Difficulty.Normal;

    // ── Progress reporting for the loading screen ─────────────────────────────
    //
    // The weights are measured shares of wall-clock time, not guesses. Terrain
    // dominates because it builds and collides every chunk mesh; water and the
    // physics settle are near-instant but need to be ON the bar, because a
    // phase that contributes nothing is a phase where the bar appears frozen.
    const float SeedWeight     = 0.03f; // multiplayer: waiting for the host's seed
    const float TerrainWeight  = 0.62f; // chunk mesh + foliage build — the slow one
    const float WaterWeight    = 0.04f; // water surface
    const float SettleWeight   = 0.03f; // physics settle before raycasting
    const float ResourceWeight = 0.28f; // ore/oil/water/tree/rock placement

    public enum GenPhase
    {
        Idle,
        AwaitingSeed,
        Terrain,
        Water,
        Settling,
        Resources,
        Restoring,
        Done,
    }

    public GenPhase Phase { get; private set; } = GenPhase.Idle;

    public bool IsGenerating { get; private set; }
    public bool IsComplete   { get; private set; }

    /// <summary>True while a loaded save is being replayed into the fresh world.</summary>
    public bool IsRestoring { get; private set; }

    /// <summary>Human-readable name of the current phase, for the loading screen.</summary>
    public string PhaseLabel => Phase switch
    {
        GenPhase.AwaitingSeed => "Waiting for the host's world…",
        GenPhase.Terrain      => "Building terrain…",
        GenPhase.Water        => "Filling the ocean…",
        GenPhase.Settling     => "Settling physics…",
        GenPhase.Resources    => "Planting trees and ore…",
        GenPhase.Restoring    => "Rebuilding your world…",
        GenPhase.Done         => "Ready!",
        _                     => "Preparing world…",
    };

    /// <summary>
    /// A single 0-1 value across every phase.
    ///
    /// Each phase contributes its own weight, and phases already finished
    /// contribute all of theirs — so the bar advances through the fast phases
    /// too instead of sitting still between terrain and resources.
    /// </summary>
    public float Progress01
    {
        get
        {
            if (IsComplete) return 1f;
            if (Phase == GenPhase.Idle) return 0f;

            float done = 0f;

            if (Phase > GenPhase.AwaitingSeed) done += SeedWeight;

            if (Phase == GenPhase.Terrain) done += TerrainWeight * TerrainFraction;
            else if (Phase > GenPhase.Terrain) done += TerrainWeight;

            if (Phase > GenPhase.Water)    done += WaterWeight;
            if (Phase > GenPhase.Settling) done += SettleWeight;

            if (Phase == GenPhase.Resources) done += ResourceWeight * ResourceFraction;
            else if (Phase > GenPhase.Resources) done += ResourceWeight;

            return Mathf.Clamp01(done);
        }
    }

    private float TerrainFraction =>
        terrainManager != null && terrainManager.TotalChunkCount > 0
            ? Mathf.Clamp01((float)terrainManager.ChunksSpawnedCount / terrainManager.TotalChunkCount)
            : 0f;

    private float ResourceFraction =>
        resourceSpawner != null && resourceSpawner.TotalItemCount > 0
            ? Mathf.Clamp01((float)resourceSpawner.ItemsSpawnedCount / resourceSpawner.TotalItemCount)
            : 0f;

    void Awake() => Instance = this;

    void Start()
    {
        StartCoroutine(GenerateRoutine());
    }

    IEnumerator GenerateRoutine()
    {
        IsGenerating = true;
        IsComplete   = false;
        Phase        = GenPhase.AwaitingSeed;

        // ── Multiplayer: a JOINING client must use the HOST's seed, not its own ──
        if (FishNet.InstanceFinder.IsClientOnlyStarted)
        {
            Debug.Log("WorldGenerator: waiting for world seed from server…");
            float waited = 0f;
            while ((WorldSync.Instance == null || WorldSync.Instance.Seed == 0) && waited < 30f)
            {
                waited += Time.deltaTime;
                yield return null;
            }

            if (WorldSync.Instance != null && WorldSync.Instance.Seed != 0)
            {
                ActiveSeed       = WorldSync.Instance.Seed;
                ActiveDifficulty = WorldSync.Instance.WorldDifficulty;
                Debug.Log($"WorldGenerator: received seed {ActiveSeed} from server.");
            }
            else
            {
                Debug.LogError("WorldGenerator: no seed from server after 30s — generating a local " +
                               "world that will NOT match the host's. Is WorldSync in the scene?");
                ActiveSeed = worldSeed != 0 ? worldSeed : Random.Range(1, int.MaxValue);
            }
        }
        else
        {
            // Host / singleplayer / offline: resolve the seed locally.
            // A menu-driven New World setup overrides the inspector seed/difficulty,
            // and so does loading a save — SaveManager pushes the saved world's
            // seed through the same channel, because a restore is a delta on top
            // of the world THAT seed generates.
            if (PendingWorldSettings.TryConsume(out int pendingSeed, out Difficulty pendingDifficulty))
            {
                worldSeed        = pendingSeed;
                ActiveDifficulty = pendingDifficulty;
            }

            // Resolve seed: 0 → pick a random one
            ActiveSeed = worldSeed != 0 ? worldSeed : Random.Range(1, int.MaxValue);

            // Publish to joining clients (scene NetworkObjects can spawn a few
            // frames after Start, so wait for WorldSync briefly).
            if (FishNet.InstanceFinder.IsServerStarted)
            {
                float waited = 0f;
                while ((WorldSync.Instance == null || !WorldSync.Instance.IsSpawned) && waited < 5f)
                {
                    waited += Time.deltaTime;
                    yield return null;
                }
                if (WorldSync.Instance != null && WorldSync.Instance.IsSpawned)
                    WorldSync.Instance.ServerSetWorld(ActiveSeed, ActiveDifficulty);
                else
                    Debug.LogWarning("WorldGenerator: WorldSync not found — joining clients will get the wrong world.");
            }
        }

        Debug.Log($"Generating world with seed {ActiveSeed} (difficulty: {ActiveDifficulty})...");

        // Push seed into terrain noise settings
        terrainManager.noiseSettings.seed = ActiveSeed;

        // Build terrain mesh (yields periodically — see TerrainManager.InitRoutine)
        Phase = GenPhase.Terrain;
        yield return StartCoroutine(terrainManager.InitRoutine());

        // Build water surface now that TerrainManager.Instance is ready
        Phase = GenPhase.Water;
        yield return null;
        waterPlane?.Build();

        // Slight delay so physics/colliders settle before raycasting during resource placement
        Phase = GenPhase.Settling;
        yield return new WaitForSeconds(0.1f);

        // Spawn ore/oil/water/trees/rocks (yields periodically — see ResourceSpawner.SpawnRoutine)
        Phase = GenPhase.Resources;
        yield return StartCoroutine(resourceSpawner.SpawnRoutine(terrainManager, ActiveSeed));

        Debug.Log($"World generation complete. (seed: {ActiveSeed})");

        // ── Replay the save on top, if there is one ───────────────────────────
        //
        // Deliberately BEFORE IsComplete goes true: PlayerController and
        // SaveManager both wait on that flag, and letting the player move (or an
        // autosave fire) while the base is still being rebuilt would capture a
        // half-restored world.
        WorldSave pending = SaveManager.Instance != null
            ? SaveManager.Instance.ConsumePendingRestore()
            : null;

        if (pending != null)
        {
            Phase       = GenPhase.Restoring;
            IsRestoring = true;

            yield return StartCoroutine(WorldRestore.Apply(pending));

            IsRestoring = false;
            Debug.Log($"World restored: {pending.BlockCount} blocks, " +
                      $"{pending.constructs.Count} constructs, " +
                      $"{pending.harvestedIds.Count} harvested resources.");
        }

        Phase        = GenPhase.Done;
        IsGenerating = false;
        IsComplete   = true;
    }
}
