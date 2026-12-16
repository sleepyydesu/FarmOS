// Scripts/World/TerrainManager.cs
// Island-first world generation:
//   1. Place island Gaussians (seeded) — starting island always at (0,0)
//   2. Build heightmap from island bumps + noise overlay
//   3. Build OceanMap: true = outside every island radius (= real ocean)
//   4. Apply climate bias so (0,0) is always Forest
//   5. Apply per-biome height scaling
//   6. Stream chunks in around the player (see TerrainStreamer)
//
// CHUNKS ARE STREAMED, NOT PRE-BUILT
// ──────────────────────────────────
// The heightmap covers the whole 8 km world and is cheap per cell, so it is
// still built up front — every system that asks "how high is the ground here"
// reads it, from anywhere, at any time.
//
// The CHUNK OBJECTS are a different matter. Building all 15,625 of them cost
// ~32 M triangles, ~1 GB of mesh data and 15,625 mesh colliders for a world with
// eight islands in it. So TerrainManager no longer loops the grid; it exposes
// EnsureChunk / ReleaseChunk and lets TerrainStreamer decide which ones exist.
// Set streamChunks = false to go back to building everything at once.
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

    [Header("Streaming")]
    [Tooltip("Create chunk objects around the player instead of all at once. " +
             "Off rebuilds the whole grid up front — correct, but for an 8 km world " +
             "that is 15,625 chunks and about a gigabyte of mesh data.")]
    public bool streamChunks = true;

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

    /// <summary>
    /// True once every pass over the heightmap has finished (islands, biome
    /// scaling, wallpaper shaping). Generation pauses between passes now so the
    /// loading window keeps moving; anything that builds terrain from the map
    /// (TerrainStreamer) must wait for this, not just for HeightMap != null, or
    /// it builds chunks from half-finished heights.
    /// </summary>
    public bool HeightMapReady { get; private set; }
    public float[,] TempMap   { get; private set; }
    public float[,] HumMap    { get; private set; }
    /// <summary>True = this vertex is ocean (not inside any island radius).</summary>
    public bool [,] OceanMap  { get; private set; }

    public List<IslandData> Islands { get; private set; } = new();

    public int   ChunkResolution => terrainSettings.chunkResolution;
    public float VertexSpacing   => terrainSettings.vertexSpacing;

    private readonly Dictionary<Vector2Int, TerrainChunk> chunks = new();

    /// <summary>Coordinates of every chunk object that currently exists.</summary>
    public IEnumerable<Vector2Int> LoadedChunkCoords => chunks.Keys;

    public int LoadedChunkCount => chunks.Count;

    // Chunk grid dimensions — computed from worldBorderRadius
    private int chunksX, chunksZ;

    public int ChunksPerSide => chunksX;

    private TerrainStreamer streamer;

    void Awake()
    {
        Instance = this;

        // Added here rather than declared with RequireComponent: the two would
        // then require each other, which Unity allows but makes either of them
        // impossible to remove. This also means an existing GameWorld scene needs
        // no editing to pick streaming up.
        streamer = GetComponent<TerrainStreamer>();
        if (streamer == null) streamer = gameObject.AddComponent<TerrainStreamer>();
    }

    // ── Public entry point ────────────────────────────────────────────────────

    // Progress reporting for the loading screen. With streaming this counts the
    // INITIAL LOAD around the spawn point, not the whole world — the rest arrives
    // as the player walks, and putting it on the loading bar would mean waiting
    // for scenery nobody is looking at yet.
    public int ChunksSpawnedCount { get; private set; }
    public int TotalChunkCount { get; private set; }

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
        HeightMapReady = false;

        // The wallpaper world is a few chunks across instead of 8 km.
        if (WallpaperWorld.IsActive) worldBorderRadius = WallpaperWorld.BorderRadius;

        // Compute chunk grid to cover the world border (square grid, centred)
        float worldDiameter = worldBorderRadius * 2f;
        float chunkWidth    = (ChunkResolution - 1) * VertexSpacing;
        chunksX = Mathf.CeilToInt(worldDiameter / chunkWidth);
        chunksZ = chunksX;   // square world

        int totalRes = (ChunkResolution - 1) * chunksX + 1;

        // Steps 1-4 are pure maths over big arrays (~16 M cells for the 8 km
        // world) and used to block the main thread for seconds, freezing the
        // loading window mid-animation. They run on a worker thread now; if
        // that ever fails (e.g. a Unity API refusing to run off the main
        // thread) the same work runs here instead.
        void Heavy()
        {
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
        }

        var heavy = System.Threading.Tasks.Task.Run(Heavy);
        while (!heavy.IsCompleted) yield return null;
        if (heavy.IsFaulted)
        {
            Debug.LogWarning("TerrainManager: background generation failed, running on the main thread. " +
                             heavy.Exception?.GetBaseException().Message);
            Heavy();
        }

        // 5. Per-biome height scaling (touches the biome table, so main thread,
        //    but in slices so the loading window keeps moving)
        var biome = ApplyBiomeHeightScaleRoutine();
        while (biome.MoveNext()) yield return null;

        // 5b. Wallpaper world: flat build circle, forest floor, river.
        if (WallpaperWorld.IsActive) ApplyWallpaperShape(totalRes);

        HeightMapReady = true;

        // 6. Chunks.
        ChunksSpawnedCount = 0;

        if (streamChunks && streamer != null)
        {
            // Only the rings around the spawn point. The streamer takes over from
            // here and follows the player for the rest of the session.
            var load = streamer.LoadAround(Vector3.zero);
            TotalChunkCount = 1;   // replaced by the real figure once it is known

            while (load.MoveNext())
            {
                TotalChunkCount    = Mathf.Max(1, streamer.InitialLoadTotal);
                ChunksSpawnedCount = Mathf.RoundToInt(streamer.LoadProgress01 * TotalChunkCount);
                yield return null;
            }

            TotalChunkCount    = Mathf.Max(1, streamer.InitialLoadTotal);
            ChunksSpawnedCount = TotalChunkCount;

            Debug.Log($"TerrainManager: streaming on — {LoadedChunkCount} chunks loaded of " +
                      $"{chunksX * chunksZ} possible ({chunkWidth} m each).");
            if (WallpaperWorld.IsActive) WallpaperWorld.SpawnWalls();
            yield break;
        }

        // Legacy path: build the entire grid. Correct, and very expensive.
        TotalChunkCount = chunksX * chunksZ;
        for (int z = 0; z < chunksZ; z++)
        {
            for (int x = 0; x < chunksX; x++)
            {
                EnsureChunk(new Vector2Int(x, z), 1, true);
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

        // Wallpaper world: one island filling the small world, nothing else.
        if (WallpaperWorld.IsActive)
        {
            list.Add(new IslandData
            {
                center        = Vector2.zero,
                radius        = worldBorderRadius * 0.96f,
                peakHeight    = 0.6f,
                falloffFactor = 0.2f,
            });
            return list;
        }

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

    // ── Wallpaper world shaping ──────────────────────────────────────────────

    /// <summary>
    /// Flattens the build circle, keeps the forest dry and gently hilly, and
    /// carves the river (see WallpaperWorld). Only inside the walls (plus a
    /// margin, so the view past them still looks like forest); beyond that the
    /// island generator's coast is left alone.
    /// </summary>
    private void ApplyWallpaperShape(int totalRes)
    {
        float half = (totalRes - 1) * 0.5f * VertexSpacing;
        float waterNorm = WaterLevelNormalized;
        // Past the walls (and the strip of trees beyond them) the ground slopes
        // gently down into the sea, and the river runs out into it. The island
        // generator's own hills are NOT kept out there: they're much higher than
        // the shaped forest floor and made a cliff around the play area.
        float coastStart = WallpaperWorld.WallHalfSize + WallpaperWorld.SceneryBeyondWalls;
        float coastEnd   = WallpaperWorld.BorderRadius - 6f;

        for (int z = 0; z < totalRes; z++)
        for (int x = 0; x < totalRes; x++)
        {
            float wx = x * VertexSpacing - half;
            float wz = z * VertexSpacing - half;
            float edge = Mathf.Max(Mathf.Abs(wx), Mathf.Abs(wz));

            float shaped = WallpaperWorld.ShapeHeight(HeightMap[x, z], wx, wz, waterNorm);
            float coast = Mathf.SmoothStep(0f, 1f, (edge - coastStart) / (coastEnd - coastStart));
            float h = Mathf.Lerp(shaped, waterNorm - 0.06f, coast);

            HeightMap[x, z] = Mathf.Clamp01(h);
            OceanMap[x, z] = coast > 0.5f && h < waterNorm;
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

    /// <summary>Rows per frame for the sliced passes below (~0.5 M cells on the 8 km world).</summary>
    private const int RowsPerSlice = 128;

    private System.Collections.IEnumerator ApplyBiomeHeightScaleRoutine()
    {
        if (biomeTable == null) yield break;

        int w = HeightMap.GetLength(0);
        int h = HeightMap.GetLength(1);

        // Only scale island terrain — leave ocean floor alone. Track the island
        // maximum in the same pass (it used to be a second full pass).
        float maxIsland = 0f;
        for (int z = 0; z < h; z++)
        {
            for (int x = 0; x < w; x++)
            {
                if (OceanMap[x, z]) continue;
                HeightMap[x, z] *= biomeTable.SampleHeightScale(TempMap[x, z], HumMap[x, z]);
                if (HeightMap[x, z] > maxIsland) maxIsland = HeightMap[x, z];
            }
            if (z % RowsPerSlice == RowsPerSlice - 1) yield return null;
        }

        // Re-normalise island terrain to stay in 0-1 (ocean floor stays at its low value)

        if (maxIsland > 0f)
            for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                    if (!OceanMap[x, z])
                        HeightMap[x, z] /= maxIsland;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Chunk lifetime
    // ══════════════════════════════════════════════════════════════════════════

    public bool IsValidChunk(Vector2Int coord) =>
        coord.x >= 0 && coord.x < chunksX && coord.y >= 0 && coord.y < chunksZ;

    public TerrainChunk GetChunk(Vector2Int coord) =>
        chunks.TryGetValue(coord, out TerrainChunk c) ? c : null;

    /// <summary>
    /// Whether this chunk is missing, or present but built at the wrong detail.
    /// Lets the streamer queue only real work.
    /// </summary>
    public bool NeedsBuild(Vector2Int coord, int stride, bool wantCollider)
    {
        if (!chunks.TryGetValue(coord, out TerrainChunk c) || c == null) return true;
        return c.Stride != stride || c.HasCollider != wantCollider;
    }

    /// <summary>
    /// Creates the chunk, or brings an existing one to the requested detail.
    ///
    /// Changing only the collider does NOT rebuild the mesh — walking toward a
    /// hill you have already seen turns its collision on and nothing else, which
    /// is the common case and would otherwise rebuild meshes constantly.
    /// </summary>
    public TerrainChunk EnsureChunk(Vector2Int coord, int stride, bool wantCollider)
    {
        if (!IsValidChunk(coord)) return null;

        if (chunks.TryGetValue(coord, out TerrainChunk existing) && existing != null)
        {
            if (existing.Stride == stride)
            {
                if (existing.HasCollider != wantCollider) existing.SetCollider(wantCollider);
                return existing;
            }

            // LOD changed — rebuild in place, keeping the GameObject and its foliage.
            BuildInto(existing, coord, stride, wantCollider);
            return existing;
        }

        return CreateChunk(coord, stride, wantCollider);
    }

    /// <summary>Destroys a chunk object and everything generated with it.</summary>
    public void ReleaseChunk(Vector2Int coord)
    {
        if (!chunks.TryGetValue(coord, out TerrainChunk chunk)) return;

        chunks.Remove(coord);
        FoliageScatter.Instance?.ReleaseChunk(coord);

        if (chunk == null) return;

        // Explicit: the mesh is a runtime object and is not collected just
        // because the GameObject went away.
        chunk.DisposeMesh();
        Destroy(chunk.gameObject);
    }

    /// <summary>Drops every chunk. Used when leaving a world.</summary>
    public void ReleaseAllChunks()
    {
        var all = new List<Vector2Int>(chunks.Keys);
        foreach (Vector2Int coord in all) ReleaseChunk(coord);
        chunks.Clear();
    }

    private TerrainChunk CreateChunk(Vector2Int coord, int stride, bool wantCollider)
    {
        Vector3 origin = ChunkOrigin(coord);

        GameObject obj = Instantiate(chunkPrefab, origin, Quaternion.identity, transform);
        obj.name = $"Chunk_{coord.x}_{coord.y}";

        TerrainChunk chunk = obj.GetComponent<TerrainChunk>();
        chunk.chunkCoord = coord;
        chunks[coord] = chunk;

        BuildInto(chunk, coord, stride, wantCollider);
        return chunk;
    }

    /// <summary>
    /// Builds (or rebuilds) a chunk's mesh at the given detail, and brings its
    /// ground detail into line with that detail.
    ///
    /// Foliage follows the LOD rather than the chunk's existence. Grass is the
    /// densest thing in the world by object count and it is sub-pixel past a few
    /// hundred metres, so carrying it out to the view distance would spend most of
    /// the budget streaming just bought. Full-detail chunks get it; coarse chunks
    /// drop it and get it back when the player walks close enough to sharpen them.
    /// </summary>
    private void BuildInto(TerrainChunk chunk, Vector2Int coord, int stride, bool wantCollider)
    {
        int res    = ChunkResolution;
        int startX = coord.x * (res - 1);
        int startZ = coord.y * (res - 1);

        float[,] heightSlice = new float[res, res];
        float[,] tempSlice   = new float[res, res];
        float[,] humSlice    = new float[res, res];
        bool [,] oceanSlice  = new bool [res, res];

        int w = HeightMap.GetLength(0), h = HeightMap.GetLength(1);

        for (int z = 0; z < res; z++)
        {
            for (int x = 0; x < res; x++)
            {
                int sx = Mathf.Clamp(startX + x, 0, w - 1);
                int sz = Mathf.Clamp(startZ + z, 0, h - 1);

                heightSlice[x, z] = HeightMap[sx, sz];
                tempSlice  [x, z] = TempMap  [sx, sz];
                humSlice   [x, z] = HumMap   [sx, sz];
                oceanSlice [x, z] = OceanMap [sx, sz];
            }
        }

        chunk.Generate(heightSlice, tempSlice, humSlice, oceanSlice,
                       terrainSettings, biomeTable, stride, wantCollider);
        chunk.SetMaterial(terrainMaterial);

        ApplyFoliageForDetail(chunk, coord, stride);
    }

    /// <summary>
    /// Adds ground detail to full-detail chunks and strips it from coarse ones.
    ///
    /// Both directions matter: without the first, a chunk that sharpens as you
    /// approach stays bald; without the second, foliage accumulates out to the
    /// view distance and streaming has bought nothing.
    /// </summary>
    private void ApplyFoliageForDetail(TerrainChunk chunk, Vector2Int coord, int stride)
    {
        if (chunk == null) return;

        if (stride > 1)
        {
            if (chunk.foliageBuilt)
            {
                chunk.ClearFoliage();
                FoliageScatter.Instance?.ReleaseChunk(coord);
            }
            return;
        }

        if (chunk.foliageBuilt) return;

        // Optional system — a scene without one simply has no ground detail.
        FoliageScatter scatter = FoliageScatter.Instance;
        if (scatter == null) return;

        Vector3 origin = ChunkOrigin(coord);
        scatter.ScatterChunk(chunk, origin.x, origin.z);
        chunk.foliageBuilt = true;
    }

    /// <summary>World position of a chunk's (0,0) corner, with the world centred on the origin.</summary>
    public Vector3 ChunkOrigin(Vector2Int coord)
    {
        int res = ChunkResolution;
        float offsetX = chunksX * (res - 1) * VertexSpacing * 0.5f;
        float offsetZ = chunksZ * (res - 1) * VertexSpacing * 0.5f;

        return new Vector3(
            coord.x * (res - 1) * VertexSpacing - offsetX,
            0f,
            coord.y * (res - 1) * VertexSpacing - offsetZ);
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

        // Fallback when the collider isn't on the Terrain layer / not ready yet —
        // and, with streaming, whenever the chunk simply isn't loaded. Reading the
        // heightmap means every caller gets a real answer anywhere in the world.
        return HeightAt(worldX, worldZ);
    }

    /// <summary>
    /// Ground height straight from the heightmap, with no physics involved.
    ///
    /// Distinct from SampleHeight on purpose: this one is correct for chunks that
    /// are not loaded, which is exactly when a raycast silently returns nothing.
    /// </summary>
    public float HeightAt(float worldX, float worldZ)
    {
        if (HeightMap == null) return 0f;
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
