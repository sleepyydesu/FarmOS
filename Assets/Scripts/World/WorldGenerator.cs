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
// Progress:
//   Generation runs as a coroutine so a loading screen can animate smoothly instead of the
//   app freezing for the several seconds real world-gen takes. Progress01 combines
//   TerrainManager's chunk-spawn progress and ResourceSpawner's item-spawn progress into a
//   single 0-1 value, weighted toward terrain since it's the slower of the two phases.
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
    const float TerrainWeight  = 0.65f; // chunk mesh + foliage build — the slower phase
    const float ResourceWeight = 0.35f; // ore/oil/water/tree/rock placement

    public bool IsGenerating { get; private set; }
    public bool IsComplete   { get; private set; }

    public float Progress01
    {
        get
        {
            if (IsComplete) return 1f;
            if (!IsGenerating) return 0f;

            float terrainP = (terrainManager != null && terrainManager.TotalChunkCount > 0)
                ? (float)terrainManager.ChunksSpawnedCount / terrainManager.TotalChunkCount
                : 0f;
            float resourceP = (resourceSpawner != null && resourceSpawner.TotalItemCount > 0)
                ? (float)resourceSpawner.ItemsSpawnedCount / resourceSpawner.TotalItemCount
                : 0f;

            return Mathf.Clamp01(terrainP * TerrainWeight + resourceP * ResourceWeight);
        }
    }

    void Awake() => Instance = this;

    void Start()
    {
        StartCoroutine(GenerateRoutine());
    }

    IEnumerator GenerateRoutine()
    {
        IsGenerating = true;
        IsComplete   = false;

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
            // A menu-driven New World setup overrides the inspector seed/difficulty.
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
        yield return StartCoroutine(terrainManager.InitRoutine());

        // Build water surface now that TerrainManager.Instance is ready
        waterPlane?.Build();

        // Slight delay so physics/colliders settle before raycasting during resource placement
        yield return new WaitForSeconds(0.1f);

        // Spawn ore/oil/water/trees/rocks (yields periodically — see ResourceSpawner.SpawnRoutine)
        yield return StartCoroutine(resourceSpawner.SpawnRoutine(terrainManager, ActiveSeed));

        IsGenerating = false;
        IsComplete   = true;
        Debug.Log($"World generation complete. (seed: {ActiveSeed})");
    }
}
