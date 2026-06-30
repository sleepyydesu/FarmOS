// Scripts/World/ResourceSpawner.cs
// Reads the heightmap and places ore/oil/water/tree/rock nodes at valid locations.
// All placement uses a seeded RNG so the world is reproducible.
using UnityEngine;
using System.Collections.Generic;

public class ResourceSpawner : MonoBehaviour
{
    [Header("Prefabs")]
    public GameObject oreNodePrefab;
    public GameObject oilDepositPrefab;
    public GameObject waterSourcePrefab;
    [Tooltip("All tree variants — one is picked at random per spawn.")]
    public GameObject[] treePrefabs;
    [Tooltip("All rock variants — one is picked at random per spawn.")]
    public GameObject[] rockPrefabs;

    [Header("Ore Node Settings")]
    public OreNodeSpawnRule[] oreRules;

    [Header("Oil Settings")]
    public int oilDepositCount = 4;
    [Tooltip("Fraction of the map width/height considered 'edge' for oil placement.")]
    public float oilMinEdgeDist = 0.6f;

    [Header("Water Settings")]
    public int waterSourceCount = 6;
    [Tooltip("Normalised height (0-1) below which water sources can appear.")]
    public float waterMaxHeight = 0.25f;

    [Header("Tree Settings")]
    public ResourceDefinition treeDefinition;
    public int treeCount = 80;
    [Tooltip("Normalised height range for tree spawning (grassy mid-elevation).")]
    public float treeMinHeight = 0.15f;
    public float treeMaxHeight = 0.55f;
    public float treeMaxSlope  = 0.25f;

    [Header("Rock Settings")]
    public ResourceDefinition rockDefinition;
    public int rockCount = 40;
    [Tooltip("Normalised height range for rock spawning (higher/stonier terrain).")]
    public float rockMinHeight = 0.35f;
    public float rockMaxHeight = 0.90f;
    public float rockMaxSlope  = 0.50f;

    [Header("Spacing")]
    [Tooltip("Minimum world-space distance between any two spawned resources.")]
    public float minResourceSpacing = 8f;

    // ── Internal ──────────────────────────────────────────────────────────────
    private List<Vector3> spawnedPositions = new();
    private TerrainManager terrain;
    private System.Random rng;

    // ── Entry point called by WorldGenerator ──────────────────────────────────

    public void Spawn(TerrainManager terrainManager, int seed)
    {
        terrain = terrainManager;
        rng     = new System.Random(seed);

        SpawnOreNodes();
        SpawnOilDeposits();
        SpawnWaterSources();
        SpawnTrees();
        SpawnRocks();
    }

    // Keep legacy overload so existing scenes don't break
    public void Spawn(TerrainManager terrainManager)
        => Spawn(terrainManager, 0);

    // ── Ore Nodes ─────────────────────────────────────────────────────────────

    void SpawnOreNodes()
    {
        foreach (var rule in oreRules)
        {
            int spawned = 0, attempts = 0;

            while (spawned < rule.count && attempts < rule.count * 20)
            {
                attempts++;
                Vector3? pos = FindFlatSpot(rule.minHeight, rule.maxHeight, rule.maxSlope);
                if (pos == null) continue;

                GameObject obj = Instantiate(oreNodePrefab, pos.Value,
                                     Quaternion.identity, transform);
                OreNode node = obj.GetComponent<OreNode>();
                node.oreDefinition = rule.oreDefinition;

                spawnedPositions.Add(pos.Value);
                spawned++;
            }

            Debug.Log($"Spawned {spawned}/{rule.count} {rule.oreDefinition?.oreName} nodes");
        }
    }

    // ── Oil Deposits ──────────────────────────────────────────────────────────

    void SpawnOilDeposits()
    {
        int mapW = terrain.HeightMap.GetLength(0);
        int mapH = terrain.HeightMap.GetLength(1);
        int spawned = 0, attempts = 0;

        while (spawned < oilDepositCount && attempts < oilDepositCount * 30)
        {
            attempts++;

            float edge = oilMinEdgeDist;
            bool useXEdge = NextBool();

            int ix = useXEdge
                ? (NextBool()
                    ? NextInt(0, Mathf.RoundToInt(mapW * edge))
                    : NextInt(Mathf.RoundToInt(mapW * (1f - edge)), mapW - 1))
                : NextInt(0, mapW - 1);

            int iz = !useXEdge
                ? (NextBool()
                    ? NextInt(0, Mathf.RoundToInt(mapH * edge))
                    : NextInt(Mathf.RoundToInt(mapH * (1f - edge)), mapH - 1))
                : NextInt(0, mapH - 1);

            Vector3 pos = terrain.HeightmapToWorld(ix, iz);
            if (!IsFarEnough(pos)) continue;

            Instantiate(oilDepositPrefab, pos, Quaternion.identity, transform);
            spawnedPositions.Add(pos);
            spawned++;
        }
    }

    // ── Water Sources ─────────────────────────────────────────────────────────

    void SpawnWaterSources()
    {
        int spawned = 0, attempts = 0;

        while (spawned < waterSourceCount && attempts < waterSourceCount * 20)
        {
            attempts++;
            Vector3? pos = FindFlatSpot(0f, waterMaxHeight, 0.1f);
            if (pos == null) continue;

            Instantiate(waterSourcePrefab, pos.Value, Quaternion.identity, transform);
            spawnedPositions.Add(pos.Value);
            spawned++;
        }
    }

    // ── Trees ─────────────────────────────────────────────────────────────────

    void SpawnTrees()
    {
        if (treePrefabs == null || treePrefabs.Length == 0) { Debug.LogWarning("ResourceSpawner: treePrefabs is empty."); return; }

        int spawned = 0, attempts = 0;

        while (spawned < treeCount && attempts < treeCount * 20)
        {
            attempts++;
            Vector3? pos = FindFlatSpot(treeMinHeight, treeMaxHeight, treeMaxSlope);
            if (pos == null) continue;

            // Pick a random variant, random Y rotation
            GameObject prefab = treePrefabs[rng.Next(treePrefabs.Length)];
            Quaternion rot = Quaternion.Euler(0f, (float)(rng.NextDouble() * 360f), 0f);
            GameObject obj = Instantiate(prefab, pos.Value, rot, transform);

            // Assign definition if the prefab has a TreeNode component
            if (treeDefinition != null && obj.TryGetComponent(out TreeNode tree))
                tree.definition = treeDefinition;

            spawnedPositions.Add(pos.Value);
            spawned++;
        }

        Debug.Log($"Spawned {spawned}/{treeCount} trees");
    }

    // ── Rocks ─────────────────────────────────────────────────────────────────

    void SpawnRocks()
    {
        if (rockPrefabs == null || rockPrefabs.Length == 0) { Debug.LogWarning("ResourceSpawner: rockPrefabs is empty."); return; }

        int spawned = 0, attempts = 0;

        while (spawned < rockCount && attempts < rockCount * 20)
        {
            attempts++;
            Vector3? pos = FindFlatSpot(rockMinHeight, rockMaxHeight, rockMaxSlope);
            if (pos == null) continue;

            GameObject prefab = rockPrefabs[rng.Next(rockPrefabs.Length)];
            Quaternion rot = Quaternion.Euler(
                (float)(rng.NextDouble() * 20f - 10f),   // slight X/Z tilt for natural look
                (float)(rng.NextDouble() * 360f),
                (float)(rng.NextDouble() * 20f - 10f));

            GameObject obj = Instantiate(prefab, pos.Value, rot, transform);

            if (rockDefinition != null && obj.TryGetComponent(out RockNode rock))
                rock.definition = rockDefinition;

            spawnedPositions.Add(pos.Value);
            spawned++;
        }

        Debug.Log($"Spawned {spawned}/{rockCount} rocks");
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    /// Finds a random world position within height and slope constraints.
    Vector3? FindFlatSpot(float minH, float maxH, float maxSlope)
    {
        int mapW = terrain.HeightMap.GetLength(0);
        int mapH = terrain.HeightMap.GetLength(1);

        for (int attempt = 0; attempt < 30; attempt++)
        {
            int ix = NextInt(2, mapW - 2);
            int iz = NextInt(2, mapH - 2);

            float heightNorm = terrain.HeightMap[ix, iz];
            if (heightNorm < minH || heightNorm > maxH) continue;

            // Centred world position (terrain is centred on origin, not 0..N).
            Vector3 pos = terrain.HeightmapToWorld(ix, iz);
            float slope = terrain.SampleSlope(pos.x, pos.z);

            if (slope > maxSlope) continue;
            if (!IsFarEnough(pos)) continue;
            return pos;
        }

        return null;
    }

    bool IsFarEnough(Vector3 pos)
    {
        foreach (var existing in spawnedPositions)
        {
            if (Vector3.Distance(
                    new Vector3(pos.x,      0, pos.z),
                    new Vector3(existing.x, 0, existing.z))
                < minResourceSpacing)
                return false;
        }
        return true;
    }

    // Seeded random helpers ────────────────────────────────────────────────────
    int  NextInt(int min, int max) => rng.Next(min, Mathf.Max(min + 1, max));
    bool NextBool()                => rng.Next(0, 2) == 1;
}

[System.Serializable]
public class OreNodeSpawnRule
{
    public OreDefinition oreDefinition;
    public int count = 8;
    public float minHeight = 0.3f;
    public float maxHeight = 0.8f;
    public float maxSlope  = 0.3f;
}
