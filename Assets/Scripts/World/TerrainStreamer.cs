// Scripts/World/TerrainStreamer.cs
//
// Keeps only the terrain near the player alive, Minecraft-style.
//
// THE PROBLEM IT SOLVES
// ────────────────────
// The world is 8 km across, which at a 64 m chunk is 125 × 125 = 15,625 chunks.
// Building all of them up front meant ~32 million triangles of terrain resident,
// ~1 GB of mesh data, 15,625 mesh colliders, and a GC heap that measured in
// gigabytes — for a world containing eight islands, almost all of it empty
// seabed nobody will ever look at. That was the lag, and no amount of batching
// or instancing addresses it, because the cost is the geometry existing at all.
//
// HOW IT WORKS
// ────────────
// Chunks are created and released in rings around the player:
//
//   0 .. colliderDistance    full detail, with collision      (stand and build)
//   .. lod1Distance          full detail, no collision        (near scenery)
//   .. lod2Distance          stride 2 — a quarter of the tris
//   .. viewDistance          stride 4 — a sixteenth
//   beyond                   does not exist
//
// Work is BUDGETED per frame rather than done all at once, because the whole
// point is to avoid a hitch: creating forty chunks in one frame is the same
// stall streaming exists to remove, just moved. The budget is raised while the
// loading screen is up, when a stall costs nothing.
//
// WHY A GRID AND NOT A DISTANCE CHECK
// A per-frame "how far is this chunk" loop over every possible chunk would be
// 15,625 distance tests a frame — reintroducing a cost of the same order as the
// one being removed. Instead the desired set is enumerated directly from the
// player's chunk coordinate, so the work is proportional to what is LOADED, not
// to how big the world is.
using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(TerrainManager))]
public class TerrainStreamer : MonoBehaviour
{
    public static TerrainStreamer Instance { get; private set; }

    // ── Distances, in chunks ──────────────────────────────────────────────────

    [Header("Ranges (in chunks — one chunk is (resolution-1) × spacing units)")]
    [Tooltip("Chunks this close keep full detail AND collision. Must cover anywhere " +
             "the player can stand, build or drive.")]
    [Min(1)] public int colliderDistance = 4;

    [Tooltip("Full-detail rendering range.")]
    [Min(1)] public int lod1Distance = 7;

    [Tooltip("Beyond this, chunks drop to stride 2 (a quarter of the triangles).")]
    [Min(2)] public int lod2Distance = 12;

    [Tooltip("Outer edge of the world you can see. Beyond this chunks are released.")]
    [Min(3)] public int viewDistance = 18;

    [Header("Budget")]
    [Tooltip("Chunks created per frame during play. Low enough that streaming never hitches.")]
    [Min(1)] public int createsPerFrame = 2;

    [Tooltip("Chunks created per frame while the loading screen is up, when a stall is free.")]
    [Min(1)] public int createsPerFrameWhileLoading = 24;

    [Tooltip("Chunks released per frame. Cheaper than creating, so it can run hotter.")]
    [Min(1)] public int releasesPerFrame = 8;

    [Header("Camera")]
    [Tooltip("Match the camera's far clip and the fog to the view distance. " +
             "Without this the camera still tries to draw terrain that no longer exists, " +
             "and the world visibly ends at a hard edge.")]
    public bool driveCameraAndFog = true;

    [Tooltip("Trees and rocks stop drawing at this fraction of the view distance. " +
             "They are small and numerous, so they earn their cull long before terrain does.")]
    [Range(0.15f, 1f)] public float propCullFraction = 0.45f;

    // ── State ─────────────────────────────────────────────────────────────────

    private TerrainManager terrain;
    private Transform      viewer;

    private Vector2Int lastCenter = new(int.MinValue, int.MinValue);
    private bool       haveCenter;
    private bool       cameraApplied;

    private readonly List<Vector2Int> pendingCreate = new();
    private readonly List<Vector2Int> pendingRelease = new();
    private readonly HashSet<Vector2Int> desired = new();

    /// <summary>Chunks still queued to appear. The loading screen waits on this.</summary>
    public int PendingCreateCount => pendingCreate.Count;

    /// <summary>Total the initial load asked for, so progress can be a fraction.</summary>
    public int InitialLoadTotal { get; private set; }

    public float ChunkWidth => (terrain.ChunkResolution - 1) * terrain.VertexSpacing;

    /// <summary>World units the player can see. Drives the camera and the fog.</summary>
    public float ViewDistanceUnits => viewDistance * ChunkWidth;

    private void Awake()
    {
        Instance = this;
        terrain  = GetComponent<TerrainManager>();
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Initial load
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Fills the rings around a point and waits for them, for world generation.
    ///
    /// This waits for the whole visible set, not just the collider ring. It is
    /// more than the player strictly needs to stand up, but it is the difference
    /// between spawning into a finished view and watching the horizon assemble
    /// itself for the first few seconds — and it is still ~15× less work than the
    /// old build-the-entire-world generation step, so the loading screen is
    /// shorter than it was even while waiting for more.
    /// </summary>
    public System.Collections.IEnumerator LoadAround(Vector3 worldPosition)
    {
        Vector2Int center = ChunkAt(worldPosition);
        RebuildDesired(center);

        InitialLoadTotal = pendingCreate.Count;
        lastCenter = center;
        haveCenter = true;

        // Nearest first, so the ground under the player is ready earliest.
        SortByDistanceTo(center);

        while (pendingCreate.Count > 0)
        {
            Step(createsPerFrameWhileLoading, releasesPerFrame);
            yield return null;
        }

        ApplyCameraAndFog();
    }

    /// <summary>Progress of the initial load, 0-1.</summary>
    public float LoadProgress01 =>
        InitialLoadTotal <= 0 ? 1f
        : Mathf.Clamp01(1f - (float)pendingCreate.Count / InitialLoadTotal);

    // ══════════════════════════════════════════════════════════════════════════
    //  Per-frame streaming
    // ══════════════════════════════════════════════════════════════════════════

    private void Update()
    {
        if (terrain == null || terrain.HeightMap == null || !terrain.HeightMapReady) return;

        // The camera is spawned with the player, which is AFTER generation — so
        // the settings applied at the end of the initial load landed on nothing.
        // Without this retry the world would stream correctly and then render
        // with no fog and a far clip reaching past the chunks that exist.
        if (!cameraApplied && Camera.main != null)
        {
            ApplyCameraAndFog();
            cameraApplied = true;
        }

        Transform v = Viewer();
        if (v == null) return;

        Vector2Int center = ChunkAt(v.position);

        // The expensive part only runs when the player actually crosses into a
        // new chunk, which at walking pace is every several seconds.
        if (!haveCenter || center != lastCenter)
        {
            lastCenter = center;
            haveCenter = true;
            RebuildDesired(center);
            SortByDistanceTo(center);
        }

        Step(createsPerFrame, releasesPerFrame);
    }

    /// <summary>
    /// Works through the queues within budget. Releases first: freeing a chunk is
    /// cheap and immediately reduces the cost of everything that follows.
    /// </summary>
    private void Step(int createBudget, int releaseBudget)
    {
        for (int i = 0; i < releaseBudget && pendingRelease.Count > 0; i++)
        {
            int last = pendingRelease.Count - 1;
            Vector2Int coord = pendingRelease[last];
            pendingRelease.RemoveAt(last);

            if (!desired.Contains(coord)) terrain.ReleaseChunk(coord);
        }

        for (int i = 0; i < createBudget && pendingCreate.Count > 0; i++)
        {
            int last = pendingCreate.Count - 1;
            Vector2Int coord = pendingCreate[last];
            pendingCreate.RemoveAt(last);

            if (!desired.Contains(coord)) continue;

            int stride = StrideFor(Distance(coord, lastCenter));
            bool collide = Distance(coord, lastCenter) <= colliderDistance;

            terrain.EnsureChunk(coord, stride, collide);
        }
    }

    /// <summary>
    /// Recomputes which chunks should exist, and queues the difference.
    ///
    /// Chunks already loaded at the wrong LOD are queued for creation too —
    /// EnsureChunk rebuilds in place when the stride changed and does nothing
    /// when it did not, so approaching a distant hill sharpens it without any
    /// special case here.
    /// </summary>
    private void RebuildDesired(Vector2Int center)
    {
        desired.Clear();
        pendingCreate.Clear();

        for (int dz = -viewDistance; dz <= viewDistance; dz++)
        {
            for (int dx = -viewDistance; dx <= viewDistance; dx++)
            {
                var coord = new Vector2Int(center.x + dx, center.y + dz);
                if (!terrain.IsValidChunk(coord)) continue;

                // Round, not square: a square keeps corner chunks 40% further
                // away than the sides, which is work with nothing to show for it.
                int d = Mathf.RoundToInt(Mathf.Sqrt(dx * dx + dz * dz));
                if (d > viewDistance) continue;

                desired.Add(coord);

                int stride  = StrideFor(d);
                bool collide = d <= colliderDistance;

                if (terrain.NeedsBuild(coord, stride, collide)) pendingCreate.Add(coord);
            }
        }

        // Anything loaded that is no longer wanted.
        pendingRelease.Clear();
        foreach (Vector2Int loaded in terrain.LoadedChunkCoords)
            if (!desired.Contains(loaded)) pendingRelease.Add(loaded);
    }

    private int StrideFor(int chunkDistance)
    {
        if (chunkDistance <= lod1Distance) return 1;
        if (chunkDistance <= lod2Distance) return 2;
        return 4;
    }

    private static int Distance(Vector2Int a, Vector2Int b)
    {
        int dx = a.x - b.x, dz = a.y - b.y;
        return Mathf.RoundToInt(Mathf.Sqrt(dx * dx + dz * dz));
    }

    /// <summary>
    /// Farthest first, because Step() pops from the END of the list — so the
    /// nearest chunks, the ones the player is about to stand on, are built first.
    /// </summary>
    private void SortByDistanceTo(Vector2Int center)
    {
        pendingCreate.Sort((a, b) => Distance(b, center).CompareTo(Distance(a, center)));
    }

    private Vector2Int ChunkAt(Vector3 worldPosition)
    {
        float width = ChunkWidth;
        float halfWorld = terrain.ChunksPerSide * width * 0.5f;

        return new Vector2Int(
            Mathf.FloorToInt((worldPosition.x + halfWorld) / width),
            Mathf.FloorToInt((worldPosition.z + halfWorld) / width));
    }

    /// <summary>
    /// Whose position drives the streaming.
    ///
    /// The local player, or the camera before one exists — during generation and
    /// on a dedicated server there is no player yet, and streaming around the
    /// origin is the right answer then.
    /// </summary>
    private Transform Viewer()
    {
        if (viewer != null) return viewer;

        if (PlayerController.Instance != null) viewer = PlayerController.Instance.transform;
        else if (Camera.main != null)          viewer = Camera.main.transform;

        return viewer;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Camera and fog
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Ties the camera's far clip and the fog to the streaming range.
    ///
    /// These are one setting, not three. A far clip beyond the view distance
    /// draws nothing but costs culling; a far clip short of it throws away
    /// chunks that were just built. And without fog the world ends at a visible
    /// wall — fog is what turns a budget into weather.
    /// </summary>
    public void ApplyCameraAndFog()
    {
        if (!driveCameraAndFog) return;

        float far = ViewDistanceUnits;

        Camera cam = Camera.main;
        if (cam != null)
        {
            cam.farClipPlane = far;

            // Trees and rocks are small, numerous, and on their own layer, so
            // they can be culled much nearer than terrain for a large saving and
            // little visible change. Unity does this in the culling pass, so it
            // costs nothing per object per frame.
            int resourceLayer = LayerMask.NameToLayer("Resource");
            if (resourceLayer >= 0)
            {
                float[] distances = cam.layerCullDistances;
                distances[resourceLayer] = far * propCullFraction;
                cam.layerCullDistances = distances;
                cam.layerCullSpherical = true;
            }
        }

        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;

        // Start the haze well before the edge so chunks fade in rather than pop.
        RenderSettings.fogStartDistance = far * 0.55f;
        RenderSettings.fogEndDistance   = far * 0.98f;
    }
}
