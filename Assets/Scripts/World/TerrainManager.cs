// Scripts/World/TerrainManager.cs
// Island-first world generation:
//   1. Place island Gaussians (seeded) — starting island always at (0,0)
//   2. Build heightmap from island bumps + noise overlay
//   3. Build OceanMap: true = outside every island radius (= real ocean)
//   4. Apply climate bias so (0,0) is always Forest
//   5. Apply per-biome height scaling
//   6. Spawn chunks
using UnityEngine;
using System.Collections.Generic;

public class TerrainManager : MonoBehaviour
{
    public static TerrainManager Instance { get; private set; }

    // ── Inspector ─────────────────────────────────────────────────────────────

    [Header("References")]
    public GameObject chunkPrefab;
    public Material   terrainMaterial;
    public BiomeTable biomeTable;

    [Header("Terrain Settings")]
    public TerrainSettings terrainSettings;

    [Header("Noise — Height overlay  (adds surface texture to islands)")]
    // Inline defaults so freshly-added component is immediately correct.
    // scale=200 → 400m hill period, ~5 hills across the 1860m interior. octaves=3 → broad + detail.
    public NoiseSettings noiseSettings = new NoiseSettings
        { scale = 200f, octaves = 3, persistence = 0.45f, lacunarity = 2f };

    [Header("Noise — Temperature  (large scale, 0 = hot, 1 = cold)")]
    public NoiseSettings tempSettings     = new NoiseSettings { scale = 1800f, octaves = 1, persistence = 0.5f, lacunarity = 2f };

    [Header("Noise — Humidity  (0 = dry, 1 = wet)")]
    public NoiseSettings humiditySettings = new NoiseSettings { scale = 1400f, octaves = 1, persistence = 0.5f, lacunarity = 2f };

    [Header("World Border")]
    [Tooltip("Hard world radius in world units. No terrain generates beyond this.")]
    public float worldBorderRadius = 4000f;

    [Header("Island Layout")]
    [Tooltip("Radius of the starting island at (0,0) in world units.\n" +
             "Kept smaller than the old 1500 on purpose — tree/rock/resource/foliage counts " +
             "are fixed totals (see ResourceSpawner), not area-scaled, so a smaller island " +
             "reads as noticeably denser for the same content.")]
    public float startingIslandRadius = 900f;
    public int   mediumIslandCount    = 4;
    public int   smallIslandCount     = 3;
    [Tooltip("Minimum gap between island edges (ocean space between islands).")]
    public float minIslandGap         = 200f;
    [Tooltip("Max hill height.\n0.58 → tallest peaks ~46m. Good range: 0.45-0.70.")]
    [Range(0f, 0.8f)]
    public float noiseOverlayStrength = 0.58f;
    [Tooltip("Power applied to noise before making hills.\n" +
             "1.0 = uniform bumps everywhere (bad).\n" +
             "1.5 = most terrain flat, peaks rise sharply (good).\n" +
             "2.5 = very flat with rare dramatic spikes.")]
    [Range(0.5f, 3f)]
    public float hillPower = 1.5f;
    [Tooltip("How deep inland ponds can get (normalised). 0.12 = up to ~10 m deep.")]
    [Range(0f, 0.3f)]
    public float pondDepth = 0.12f;
    [Tooltip("Normalised height of the ocean floor (0-1). Keep below waterLevel / heightMultiplier.")]
    [Range(0f, 0.2f)]
    public float oceanFloorNorm       = 0.04f;

    [Header("Forest Spawn Bias  (applied to starting island only)")]
    public float forestBiasRadius         = 180f;
    [Range(0f, 1f)] public float forestTargetTemp     = 0.40f;
    [Range(0f, 1f)] public float forestTargetHumidity = 0.55f;

    // ── Generated data (public for ResourceSpawner etc.) ─────────────────────

    public float[,] HeightMap { get; private set; }
    public float[,] TempMap   { get; private set; }
    public float[,] HumMap    { get; private set; }
    /// <summary>True = this vertex is ocean (not inside any island radius).</summary>
    public bool [,] OceanMap  { get; private set; }

    public List<IslandData> Islands { get; private set; } = new();

    public int   ChunkResolution => terrainSettings.chunkResolution;
    public float VertexSpacing   => terrainSettings.vertexSpacing;

    private Dictionary<Vector2Int, TerrainChunk> chunks = new();

    // Chunk grid dimensions — computed from worldBorderRadius
    private int chunksX, chunksZ;

    void Awake() => Instance = this;

    // ── Public entry point ────────────────────────────────────────────────────

    // Progress reporting for the loading screen — chunk-spawning is the one phase of Init()
    // worth yielding through (it's the slowest part and has a known item count up front).
    public int ChunksSpawnedCount { get; private set; }
    public int TotalChunkCount => chunksX * chunksZ;

    /// <summary>Synchronous entry point — drains InitRoutine() immediately with no yields,
    /// so behaviour matches the old blocking Init() for any caller that doesn't care about
    /// progress (editor tools, tests).</summary>
    public void Init()
    {
        var routine = InitRoutine();
        while (routine.MoveNext()) { }
    }

    /// <summary>Coroutine version — yields every few chunks so a loading screen can animate
    /// smoothly and the app doesn't hard-freeze during the slow part of world generation.</summary>
    public System.Collections.IEnumerator InitRoutine()
    {
        // Compute chunk grid to cover the world border (square grid, centred)
        float worldDiameter = worldBorderRadius * 2f;
        float chunkWidth    = (ChunkResolution - 1) * VertexSpacing;
        chunksX = Mathf.CeilToInt(worldDiameter / chunkWidth);
        chunksZ = chunksX;   // square world

        int totalRes = (ChunkResolution - 1) * chunksX + 1;

        // 1. Place islands
        Islands = PlaceIslands(noiseSettings.seed);

        // 2. Build noise maps
        float[,] rawNoise = NoiseMap.Generate(totalRes, totalRes, noiseSettings);
        TempMap           = NoiseMap.Generate(totalRes, totalRes, OffsetSeed(tempSettings,     1));
        HumMap            = NoiseMap.Generate(totalRes, totalRes, OffsetSeed(humiditySettings, 2));

        // 3. Build HeightMap + OceanMap from island bumps
        BuildHeightAndOceanMaps(totalRes, rawNoise);

        // 4. Climate bias so starting island centre is always Forest
        ApplyForestBias(totalRes);

        // 5. Per-biome height scaling
        ApplyBiomeHeightScale();

        // 6. Spawn chunks — this is the expensive part (mesh build + foliage scatter per chunk),
        // so yield periodically instead of doing it all in one frame.
        ChunksSpawnedCount = 0;
        for (int z = 0; z < chunksZ; z++)
        {
            for (int x = 0; x < chunksX; x++)
            {
                SpawnChunk(x, z);
                ChunksSpawnedCount++;
                if (ChunksSpawnedCount % 4 == 0) yield return null;
            }
        }
    }

    // ── Island placement ──────────────────────────────────────────────────────

    private List<IslandData> PlaceIslands(int seed)
    {
        var list = new List<IslandData>();
        var rng  = new System.Random(seed);

        // Starting island — always at (0,0), always large.
        // falloffFactor=0.38: inner 62% is flat plateau (930m), outer 38% is coastal slope.
        list.Add(new IslandData
        {
            center        = Vector2.zero,
            radius        = startingIslandRadius,
            peakHeight    = 0.68f,
            falloffFactor = 0.38f,
        });

        // Medium islands: 500-800m radius, far enough from starting island edge
        for (int i = 0; i < mediumIslandCount; i++)
        {
            var island = TryPlaceIsland(rng, list,
                minRadius: 500f, maxRadius: 800f,
                minDist:  2500f, maxDist:  3500f,
                peakHeight: 0.65f, falloff: 0.38f);
            if (island != null) list.Add(island);
        }

        // Small islands: 200-400m radius
        for (int i = 0; i < smallIslandCount; i++)
        {
            var island = TryPlaceIsland(rng, list,
                minRadius: 200f, maxRadius: 400f,
                minDist:  2000f, maxDist:  3600f,
                peakHeight: 0.55f, falloff: 0.40f);
            if (island != null) list.Add(island);
        }

        Debug.Log($"Placed {list.Count} islands.");
        return list;
    }

    private IslandData TryPlaceIsland(
        System.Random rng, List<IslandData> existing,
        float minRadius, float maxRadius,
        float minDist, float maxDist,
        float peakHeight, float falloff)
    {
        for (int attempt = 0; attempt < 60; attempt++)
        {
            float angle  = (float)(rng.NextDouble() * Mathf.PI * 2f);
            float dist   = minDist + (float)(rng.NextDouble() * (maxDist - minDist));
            float radius = minRadius + (float)(rng.NextDouble() * (maxRadius - minRadius));

            Vector2 pos = new Vector2(Mathf.Cos(angle) * dist, Mathf.Sin(angle) * dist);

            // Must fit inside world border
            if (pos.magnitude + radius > worldBorderRadius) continue;

            // Must not overlap existing islands (respect minIslandGap)
            bool tooClose = false;
            foreach (var other in existing)
            {
                float edgeDist = Vector2.Distance(pos, other.center) - radius - other.radius;
                if (edgeDist < minIslandGap) { tooClose = true; break; }
            }
            if (tooClose) continue;

            return new IslandData
            {
                center        = pos,
                radius        = radius,
                peakHeight    = peakHeight,
                falloffFactor = falloff,
            };
        }
        return null; // failed to place — not fatal, just fewer islands
    }

    // ── Heightmap + OceanMap ──────────────────────────────────────────────────

    private void BuildHeightAndOceanMaps(int totalRes, float[,] rawNoise)
    {
        HeightMap = new float[totalRes, totalRes];
        OceanMap  = new bool [totalRes, totalRes];

        float halfW = (totalRes - 1) * 0.5f * VertexSpacing;
        float halfH = (totalRes - 1) * 0.5f * VertexSpacing;

        for (int z = 0; z < totalRes; z++)
        {
            for (int x = 0; x < totalRes; x++)
            {
                float wx = x * VertexSpacing - halfW;
                float wz = z * VertexSpacing - halfH;

                // ── Island mask (0 = ocean, 1 = deep interior) ────────────────
                // The mask is NOT the terrain height — it only controls where land
                // exists and how strongly noise is applied near the coast.
                // This means there is NO large elevation gradient across the island,
                // so noise can create real distinct hills instead of dome texture.
                float maxMask  = 0f;
                bool  inIsland = false;

                foreach (var island in Islands)
                {
                    float dx   = wx - island.center.x;
                    float dz   = wz - island.center.y;
                    float dist = Mathf.Sqrt(dx * dx + dz * dz);

                    if (island.Contains(wx, wz)) inIsland = true;

                    if (dist < island.radius)
                    {
                        float t          = dist / island.radius;
                        float slopeStart = 1f - island.falloffFactor;
                        float m = t <= slopeStart
                            ? 1f
                            : 1f - Mathf.SmoothStep(0f, 1f,
                                (t - slopeStart) / island.falloffFactor);
                        if (m > maxMask) maxMask = m;
                    }
                }

                OceanMap[x, z] = !inIsland;

                float h;
                if (maxMask > 0f)
                {
                    float wlNorm = terrainSettings.waterLevel / terrainSettings.heightMultiplier;

                    // Base sits 5% above waterLevel → flat land is dry by default.
                    float baseH = maxMask * (wlNorm + 0.05f);

                    float n = rawNoise[x, z]; // 0-1

                    // Hills: power curve — most terrain stays flat, high-noise spots
                    // rise sharply into distinct peaks.
                    float hillH = Mathf.Pow(n, hillPower) * noiseOverlayStrength * maxMask;

                    // Valleys: where noise is LOW, carve downward — creates ponds
                    // with real depth (up to pondDepth * heightMultiplier metres).
                    // Anti-correlated with hills: valleys form where hills don't.
                    float valleyCarve = Mathf.Pow(1f - n, 3f) * pondDepth * maxMask;

                    h = baseH + hillH - valleyCarve;
                    h = Mathf.Max(h, oceanFloorNorm);
                }
                else
                {
                    h = oceanFloorNorm + rawNoise[x, z] * 0.02f;
                }

                HeightMap[x, z] = Mathf.Clamp01(h);
            }
        }
    }

    // ── Forest bias (starting island only) ───────────────────────────────────

    private void ApplyForestBias(int totalRes)
    {
        float halfW = (totalRes - 1) * 0.5f * VertexSpacing;
        float halfH = (totalRes - 1) * 0.5f * VertexSpacing;

        for (int z = 0; z < totalRes; z++)
        {
            for (int x = 0; x < totalRes; x++)
            {
                float wx   = x * VertexSpacing - halfW;
                float wz   = z * VertexSpacing - halfH;
                float dist = Mathf.Sqrt(wx * wx + wz * wz);

                float bias = 1f - Mathf.SmoothStep(0f, forestBiasRadius, dist);

                TempMap[x, z] = Mathf.Lerp(TempMap[x, z], forestTargetTemp,     bias);
                HumMap [x, z] = Mathf.Lerp(HumMap [x, z], forestTargetHumidity, bias);
            }
        }
    }

    // ── Biome height scaling ──────────────────────────────────────────────────

    private void ApplyBiomeHeightScale()
    {
        if (biomeTable == null) return;

        int w = HeightMap.GetLength(0);
        int h = HeightMap.GetLength(1);

        // Only scale island terrain — leave ocean floor alone
        for (int z = 0; z < h; z++)
        {
            for (int x = 0; x < w; x++)
            {
                if (OceanMap[x, z]) continue;
                HeightMap[x, z] *= biomeTable.SampleHeightScale(TempMap[x, z], HumMap[x, z]);
            }
        }

        // Re-normalise island terrain to stay in 0-1 (ocean floor stays at its low value)
        float maxIsland = 0f;
        for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
                if (!OceanMap[x, z] && HeightMap[x, z] > maxIsland)
                    maxIsland = HeightMap[x, z];

        if (maxIsland > 0f)
            for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                    if (!OceanMap[x, z])
                        HeightMap[x, z] /= maxIsland;
    }

    // ── Chunk spawning ────────────────────────────────────────────────────────

    private void SpawnChunk(int cx, int cz)
    {
        int res    = ChunkResolution;
        int startX = cx * (res - 1);
        int startZ = cz * (res - 1);

        float[,] heightSlice = new float[res, res];
        float[,] tempSlice   = new float[res, res];
        float[,] humSlice    = new float[res, res];
        bool [,] oceanSlice  = new bool [res, res];

        for (int z = 0; z < res; z++)
        {
            for (int x = 0; x < res; x++)
            {
                heightSlice[x, z] = HeightMap[startX + x, startZ + z];
                tempSlice  [x, z] = TempMap  [startX + x, startZ + z];
                humSlice   [x, z] = HumMap   [startX + x, startZ + z];
                oceanSlice [x, z] = OceanMap [startX + x, startZ + z];
            }
        }

        // Centre world around (0,0)
        float offsetX = chunksX * (res - 1) * VertexSpacing * 0.5f;
        float offsetZ = chunksZ * (res - 1) * VertexSpacing * 0.5f;
        float worldX  = cx * (res - 1) * VertexSpacing - offsetX;
        float worldZ  = cz * (res - 1) * VertexSpacing - offsetZ;

        GameObject obj = Instantiate(chunkPrefab,
            new Vector3(worldX, 0f, worldZ), Quaternion.identity, transform);

        TerrainChunk chunk = obj.GetComponent<TerrainChunk>();
        chunk.chunkCoord = new Vector2Int(cx, cz);
        chunk.Generate(heightSlice, tempSlice, humSlice, oceanSlice, terrainSettings, biomeTable);

        obj.GetComponent<MeshRenderer>().material = terrainMaterial;
        chunks[new Vector2Int(cx, cz)] = chunk;

        // Ground-detail pass (grass/ferns/shoreline props) — optional, no-ops if no
        // FoliageScatter is present in the scene.
        FoliageScatter.Instance?.ScatterChunk(chunk, worldX, worldZ);
    }

    // ── Utility queries ───────────────────────────────────────────────────────

    public Vector2Int WorldToHeightmapIndex(float worldX, float worldZ)
    {
        float offsetX = chunksX * (ChunkResolution - 1) * VertexSpacing * 0.5f;
        float offsetZ = chunksZ * (ChunkResolution - 1) * VertexSpacing * 0.5f;

        int ix = Mathf.RoundToInt((worldX + offsetX) / VertexSpacing);
        int iz = Mathf.RoundToInt((worldZ + offsetZ) / VertexSpacing);

        return new Vector2Int(
            Mathf.Clamp(ix, 0, HeightMap.GetLength(0) - 1),
            Mathf.Clamp(iz, 0, HeightMap.GetLength(1) - 1));
    }

    public float SampleHeight(float worldX, float worldZ)
    {
        Ray ray = new Ray(new Vector3(worldX, 500f, worldZ), Vector3.down);
        if (Physics.Raycast(ray, out RaycastHit hit, 1000f, LayerMask.GetMask("Terrain")))
            return hit.point.y;

        // Fallback when the collider isn't on the Terrain layer / not ready yet:
        // read the heightmap directly so callers never get a bogus 0.
        Vector2Int idx = WorldToHeightmapIndex(worldX, worldZ);
        return HeightMap[idx.x, idx.y] * terrainSettings.heightMultiplier;
    }

    /// <summary>Half-extent the world is shifted by so the terrain is centred on (0,0).</summary>
    public float OffsetX => (HeightMap.GetLength(0) - 1) * VertexSpacing * 0.5f;
    public float OffsetZ => (HeightMap.GetLength(1) - 1) * VertexSpacing * 0.5f;

    /// <summary>
    /// Convert a heightmap cell (ix, iz) to a centred world position, with Y read
    /// straight from the heightmap. Use this for placing world objects so they line
    /// up with the actual (centred) terrain instead of the raw 0..N grid.
    /// </summary>
    public Vector3 HeightmapToWorld(int ix, int iz)
    {
        ix = Mathf.Clamp(ix, 0, HeightMap.GetLength(0) - 1);
        iz = Mathf.Clamp(iz, 0, HeightMap.GetLength(1) - 1);
        float wx = ix * VertexSpacing - OffsetX;
        float wz = iz * VertexSpacing - OffsetZ;
        float wy = HeightMap[ix, iz] * terrainSettings.heightMultiplier;
        return new Vector3(wx, wy, wz);
    }

    public float SampleSlope(float worldX, float worldZ)
    {
        Vector2Int idx = WorldToHeightmapIndex(worldX, worldZ);
        int x = idx.x, z = idx.y;
        int w = HeightMap.GetLength(0), h = HeightMap.GetLength(1);

        float center = HeightMap[x, z];
        float right  = x + 1 < w ? HeightMap[x + 1, z] : center;
        float up     = z + 1 < h ? HeightMap[x, z + 1] : center;

        float dx = (right - center) * terrainSettings.heightMultiplier;
        float dz = (up    - center) * terrainSettings.heightMultiplier;
        return Mathf.Sqrt(dx * dx + dz * dz) / VertexSpacing;
    }

    public BiomeDefinition SampleBiome(float worldX, float worldZ)
    {
        if (biomeTable == null) return null;
        Vector2Int idx = WorldToHeightmapIndex(worldX, worldZ);
        return biomeTable.GetDominant(TempMap[idx.x, idx.y], HumMap[idx.x, idx.y]);
    }

    public bool IsOcean(float worldX, float worldZ)
    {
        Vector2Int idx = WorldToHeightmapIndex(worldX, worldZ);
        return OceanMap[idx.x, idx.y];
    }

    /// <summary>
    /// Normalised (0-1) height of the water surface — matches the threshold
    /// TerrainChunk uses to paint water. Anything at or below this is submerged,
    /// whether it's real ocean or an inland pond carved by the height noise.
    /// </summary>
    public float WaterLevelNormalized => terrainSettings.heightMultiplier > 0f
        ? terrainSettings.waterLevel / terrainSettings.heightMultiplier
        : 0f;

    /// <summary>True if the given heightmap cell's terrain sits at or below the water surface.</summary>
    public bool IsUnderwater(float worldX, float worldZ)
    {
        Vector2Int idx = WorldToHeightmapIndex(worldX, worldZ);
        return HeightMap[idx.x, idx.y] <= WaterLevelNormalized;
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static NoiseSettings OffsetSeed(NoiseSettings s, int offset) =>
        new NoiseSettings
        {
            seed        = s.seed + offset,
            scale       = s.scale,
            octaves     = s.octaves,
            persistence = s.persistence,
            lacunarity  = s.lacunarity,
            offset      = s.offset,
        };

    // ── Gizmos ────────────────────────────────────────────────────────────────

    private void OnDrawGizmos()
    {
        if (Islands == null) return;
        foreach (var island in Islands)
            island.DrawGizmo(island.center == Vector2.zero
                ? new Color(0.2f, 0.9f, 0.3f, 0.6f)
                : new Color(0.9f, 0.7f, 0.2f, 0.5f));
    }
}
