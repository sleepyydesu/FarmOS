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
    public int treeCount = 700;
    [Tooltip("Normalised height range for tree spawning. Min is superseded by the water " +
             "guard anyway; max is deliberately wide so forest covers hillsides too, not just a thin coastal band.")]
    public float treeMinHeight = 0.52f;
    public float treeMaxHeight = 0.85f;
    public float treeMaxSlope  = 0.35f;

    [Header("Rock Settings")]
    public ResourceDefinition rockDefinition;
    public int rockCount = 280;
    [Tooltip("Normalised height range for rock spawning (higher/stonier terrain).")]
    public float rockMinHeight = 0.52f;
    public float rockMaxHeight = 0.95f;
    public float rockMaxSlope  = 0.60f;

    [Header("Spacing")]
    [Tooltip("Minimum world-space distance between any two spawned resources.")]
    public float minResourceSpacing = 7f;

    [Header("Water Safety")]
    [Tooltip("Extra normalised clearance land resources (ore/trees/rocks/oil) must clear above the " +
             "water line, on top of their own min-height setting. Guards against pond-carving dipping " +
             "a cell below water even when its nominal height range looks dry.")]
    public float waterClearance = 0.03f;

    // ── Internal ──────────────────────────────────────────────────────────────
    private List<Vector3> spawnedPositions = new();
    private TerrainManager terrain;
    private System.Random rng;

    // Progress reporting for the loading screen.
    public int ItemsSpawnedCount { get; private set; }
    public int TotalItemCount    { get; private set; }

    // ── Entry point called by WorldGenerator ──────────────────────────────────

    /// <summary>Synchronous entry point — drains SpawnRoutine() immediately with no yields,
    /// matching the old blocking behaviour for any caller that doesn't care about progress.</summary>
    public void Spawn(TerrainManager terrainManager, int seed)
    {
        var routine = SpawnRoutine(terrainManager, seed);
        while (routine.MoveNext()) { }
    }

    // Keep legacy overload so existing scenes don't break
    public void Spawn(TerrainManager terrainManager)
        => Spawn(terrainManager, 0);

    /// <summary>Coroutine version — yields periodically across all five spawn passes so a
    /// loading screen can animate smoothly instead of the app freezing for a few seconds.</summary>
    public System.Collections.IEnumerator SpawnRoutine(TerrainManager terrainManager, int seed)
    {
        terrain = terrainManager;
        rng     = new System.Random(seed);

        // Resets the id counter this pass stamps from. Every Instantiate below
        // is followed by WorldDeltas.Stamp, so the Nth thing spawned gets id N —
        // and because `rng` is seeded and the phases below run in a fixed order,
        // the Nth thing is the SAME thing on every load of this seed. That is
        // the entire reason a chopped tree costs one byte in a save instead of a
        // position, a prefab reference and a rotation.
        WorldDeltas.BeginGeneration();

        // Wallpaper world: a forest and a few rocks, no ores, oil or water sources.
        if (WallpaperWorld.IsActive)
        {
            treeCount = WallpaperWorld.TreeCount;
            rockCount = WallpaperWorld.RockCount;
            minResourceSpacing = WallpaperWorld.TreeSpacing;
            TotalItemCount = treeCount + rockCount;
            ItemsSpawnedCount = 0;
            foreach (var e in new System.Collections.IEnumerator[] { SpawnTrees(), SpawnRocks() })
                while (e.MoveNext()) yield return null;
            yield break;
        }

        int oreTotal = 0;
        if (oreRules != null) foreach (var rule in oreRules) oreTotal += rule.count;
        TotalItemCount   = oreTotal + oilDepositCount + waterSourceCount + treeCount + rockCount;
        ItemsSpawnedCount = 0;

        // Drain each sub-phase's enumerator directly (not via StartCoroutine) so this works
        // identically whether SpawnRoutine itself is run through Unity's coroutine engine or
        // drained manually by the synchronous Spawn() wrapper above — StartCoroutine's "wait
        // for nested coroutine" behaviour only applies when the outer routine is engine-driven,
        // and silently doesn't wait at all when manually drained via MoveNext().
        foreach (var e in new System.Collections.IEnumerator[]
                 { SpawnOreNodes(), SpawnOilDeposits(), SpawnWaterSources(), SpawnTrees(), SpawnRocks() })
        {
            while (e.MoveNext()) yield return null;
        }
    }

    // ── Ore Nodes ─────────────────────────────────────────────────────────────

    System.Collections.IEnumerator SpawnOreNodes()
    {
        if (oreNodePrefab == null) { Debug.LogWarning("ResourceSpawner: oreNodePrefab is not assigned — skipping ore."); yield break; }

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

                WorldDeltas.Stamp(obj);
                spawnedPositions.Add(pos.Value);
                spawned++;
                ItemsSpawnedCount++;
                if (spawned % 5 == 0) yield return null;
            }

            Debug.Log($"Spawned {spawned}/{rule.count} {rule.oreDefinition?.oreName} nodes");
        }
    }

    // ── Oil Deposits ──────────────────────────────────────────────────────────

    System.Collections.IEnumerator SpawnOilDeposits()
    {
        if (oilDepositPrefab == null) { Debug.LogWarning("ResourceSpawner: oilDepositPrefab is not assigned — skipping oil."); yield break; }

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

            // Edge-biased candidates land in open ocean more often than not —
            // this loop had no height check at all before, so skip anything at
            // or under the water line instead of dropping a rig in the sea.
            float heightNorm = terrain.HeightMap[ix, iz];
            if (heightNorm < terrain.WaterLevelNormalized + waterClearance) continue;

            Vector3 pos = terrain.HeightmapToWorld(ix, iz);
            if (!IsFarEnough(pos)) continue;

            WorldDeltas.Stamp(Instantiate(oilDepositPrefab, pos, Quaternion.identity, transform));
            spawnedPositions.Add(pos);
            spawned++;
            ItemsSpawnedCount++;
            yield return null;
        }
    }

    // ── Water Sources ─────────────────────────────────────────────────────────

    System.Collections.IEnumerator SpawnWaterSources()
    {
        if (waterSourcePrefab == null) { Debug.LogWarning("ResourceSpawner: waterSourcePrefab is not assigned — skipping water sources."); yield break; }

        int spawned = 0, attempts = 0;

        while (spawned < waterSourceCount && attempts < waterSourceCount * 20)
        {
            attempts++;
            // Water sources are meant to sit at/under the water line — don't
            // apply the dry-land clearance the other resource types use.
            Vector3? pos = FindFlatSpot(0f, waterMaxHeight, 0.1f, requireDry: false);
            if (pos == null) continue;

            WorldDeltas.Stamp(Instantiate(waterSourcePrefab, pos.Value, Quaternion.identity, transform));
            spawnedPositions.Add(pos.Value);
            spawned++;
            ItemsSpawnedCount++;
            yield return null;
        }
    }

    // ── Trees ─────────────────────────────────────────────────────────────────

    System.Collections.IEnumerator SpawnTrees()
    {
        // Filter out null/missing entries (e.g. a prefab that was deleted or never
        // rebuilt) so one bad array slot can't crash the whole spawn pass.
        var validTrees = treePrefabs != null ? System.Array.FindAll(treePrefabs, p => p != null) : null;
        if (validTrees == null || validTrees.Length == 0)
        {
            Debug.LogWarning("ResourceSpawner: treePrefabs has no valid entries — " +
                              "run FarmOS ▸ Build Tree Variations, or assign prefabs manually.");
            yield break;
        }
        if (validTrees.Length < treePrefabs.Length)
            Debug.LogWarning($"ResourceSpawner: treePrefabs had {treePrefabs.Length - validTrees.Length} " +
                              "missing/null entries — ignoring them. Re-run FarmOS ▸ Build Tree Variations to fix.");

        int spawned = 0, attempts = 0;

        while (spawned < treeCount && attempts < treeCount * 20)
        {
            attempts++;
            // The wallpaper forest floor is lower than survival hillsides; the
            // water guard in FindFlatSpot still keeps trees out of the river.
            float minH = WallpaperWorld.IsActive ? 0f : treeMinHeight;
            Vector3? pos = FindFlatSpot(minH, treeMaxHeight, treeMaxSlope);
            if (pos == null) continue;

            // Pick a random variant, random Y rotation
            GameObject prefab = validTrees[rng.Next(validTrees.Length)];
            Quaternion rot = Quaternion.Euler(0f, (float)(rng.NextDouble() * 360f), 0f);
            GameObject obj = Instantiate(prefab, pos.Value, rot, transform);

            // Tree prefabs are split into a Stump (StumpNode) + Trunk (TreeNode)
            // sibling pair, not a single root component — assign both.
            if (treeDefinition != null)
            {
                foreach (var tree in obj.GetComponentsInChildren<TreeNode>())
                    tree.definition = treeDefinition;
                foreach (var stump in obj.GetComponentsInChildren<StumpNode>())
                    stump.definition = treeDefinition;
            }

            // A tree is a Stump + Trunk pair, so it takes two ids — which is
            // what lets a save remember "trunk felled, stump still there".
            WorldDeltas.Stamp(obj);
            spawnedPositions.Add(pos.Value);
            spawned++;
            ItemsSpawnedCount++;
            if (spawned % 20 == 0) yield return null;
        }

        Debug.Log($"Spawned {spawned}/{treeCount} trees");
    }

    // ── Rocks ─────────────────────────────────────────────────────────────────

    System.Collections.IEnumerator SpawnRocks()
    {
        var validRocks = rockPrefabs != null ? System.Array.FindAll(rockPrefabs, p => p != null) : null;
        if (validRocks == null || validRocks.Length == 0)
        {
            Debug.LogWarning("ResourceSpawner: rockPrefabs has no valid entries — " +
                              "run FarmOS ▸ Build Rock Variations, or assign prefabs manually.");
            yield break;
        }
        if (validRocks.Length < rockPrefabs.Length)
            Debug.LogWarning($"ResourceSpawner: rockPrefabs had {rockPrefabs.Length - validRocks.Length} " +
                              "missing/null entries — ignoring them. Re-run FarmOS ▸ Build Rock Variations to fix.");

        int spawned = 0, attempts = 0;

        while (spawned < rockCount && attempts < rockCount * 20)
        {
            attempts++;
            Vector3? pos = FindFlatSpot(rockMinHeight, rockMaxHeight, rockMaxSlope);
            if (pos == null) continue;

            GameObject prefab = validRocks[rng.Next(validRocks.Length)];
            Quaternion rot = Quaternion.Euler(
                (float)(rng.NextDouble() * 20f - 10f),   // slight X/Z tilt for natural look
                (float)(rng.NextDouble() * 360f),
                (float)(rng.NextDouble() * 20f - 10f));

            GameObject obj = Instantiate(prefab, pos.Value, rot, transform);

            if (rockDefinition != null && obj.TryGetComponent(out RockNode rock))
                rock.definition = rockDefinition;

            WorldDeltas.Stamp(obj);
            spawnedPositions.Add(pos.Value);
            spawned++;
            ItemsSpawnedCount++;
            if (spawned % 20 == 0) yield return null;
        }

        Debug.Log($"Spawned {spawned}/{rockCount} rocks");
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    /// Finds a random world position within height and slope constraints.
    /// <paramref name="requireDry"/> additionally rejects any cell at or below the
    /// actual water line (real ocean or a carved-out inland pond), regardless of
    /// how minH/maxH are configured — set false only for water-seeking spawns.
    Vector3? FindFlatSpot(float minH, float maxH, float maxSlope, bool requireDry = true)
    {
        int mapW = terrain.HeightMap.GetLength(0);
        int mapH = terrain.HeightMap.GetLength(1);

        float effectiveMinH = requireDry
            ? Mathf.Max(minH, terrain.WaterLevelNormalized + waterClearance)
            : minH;

        for (int attempt = 0; attempt < 30; attempt++)
        {
            int ix = NextInt(2, mapW - 2);
            int iz = NextInt(2, mapH - 2);

            float heightNorm = terrain.HeightMap[ix, iz];
            if (heightNorm < effectiveMinH || heightNorm > maxH) continue;

            // Centred world position (terrain is centred on origin, not 0..N).
            Vector3 pos = terrain.HeightmapToWorld(ix, iz);
            float slope = terrain.SampleSlope(pos.x, pos.z);

            if (slope > maxSlope) continue;
            if (WallpaperWorld.IsActive && !WallpaperWorld.AllowsScenery(pos)) continue;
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
