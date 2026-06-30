// Scripts/World/WorldGenerator.cs
// Attach this to an empty GameObject called "WorldGenerator" in your scene.
//
// Seed:
//   • Leave worldSeed = 0 to get a random seed each play-through.
//   • Set any non-zero value for a reproducible world.
//   • The seed is applied to both terrain noise and resource placement.
using UnityEngine;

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

    // The seed actually used this session — read this to see what seed was applied
    public int ActiveSeed { get; private set; }

    void Awake() => Instance = this;

    void Start()
    {
        Generate();
    }

    public void Generate()
    {
        // Resolve seed: 0 → pick a random one
        ActiveSeed = worldSeed != 0 ? worldSeed : Random.Range(1, int.MaxValue);
        Debug.Log($"Generating world with seed {ActiveSeed}...");

        // Push seed into terrain noise settings
        terrainManager.noiseSettings.seed = ActiveSeed;

        // Build terrain mesh
        terrainManager.Init();

        // Build water surface now that TerrainManager.Instance is ready
        waterPlane?.Build();

        // Slight delay so physics/colliders settle before raycasting during resource placement
        Invoke(nameof(SpawnResources), 0.1f);
    }

    void SpawnResources()
    {
        resourceSpawner.Spawn(terrainManager, ActiveSeed);
        Debug.Log($"World generation complete. (seed: {ActiveSeed})");
    }
}
