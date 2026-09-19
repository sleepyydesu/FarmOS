// Scripts/World/TerrainChunk.cs
// Flat-shaded low-poly mesh from a heightmap slice.
// Each triangle is coloured by biome (BiomeTable bilinear sample).
// Below waterLevel:
//   • oceanSlice = true  → ocean floor colour  (real sea)
//   • oceanSlice = false → inland water colour  (ponds / rivers)
//
// LEVEL OF DETAIL
// ───────────────
// A chunk can be built at a STRIDE: 1 samples every heightmap vertex (full
// detail, 2,048 triangles at res 33), 2 samples every second one (512), 4 every
// fourth (128). Distant chunks are built coarse, which is what lets the view
// distance be large without the triangle count following it.
//
// Two consequences are handled here rather than left to bite later:
//
//   • SEAMS. Neighbouring chunks at different strides do not agree along their
//     shared edge, which leaves a visible crack you can see the sky through. The
//     fix is a SKIRT: a band of triangles around the chunk's perimeter dropping
//     straight down. It hides the crack from every angle for a handful of
//     triangles, and costs nothing to maintain — unlike stitching, which has to
//     know each neighbour's stride and rebuild when any of them changes.
//
//   • MESH LEAKS. A runtime-built Mesh is not garbage collected just because
//     nothing references it; it has to be destroyed explicitly. Streaming
//     rebuilds chunks constantly, so without this a play session leaks a mesh
//     per rebuild — which is exactly the kind of thing that grows a GC heap into
//     the gigabytes.
using UnityEngine;

[RequireComponent(typeof(MeshFilter))]
[RequireComponent(typeof(MeshRenderer))]
[RequireComponent(typeof(MeshCollider))]
public class TerrainChunk : MonoBehaviour
{
    public Vector2Int chunkCoord;

    /// <summary>Vertex stride this chunk's mesh was last built at. 1 = full detail.</summary>
    public int Stride { get; private set; } = 1;

    /// <summary>Whether this chunk currently has collision.</summary>
    public bool HasCollider { get; private set; }

    private Mesh         mesh;
    private MeshFilter   meshFilter;
    private MeshCollider meshCollider;
    private MeshRenderer meshRenderer;

    /// <summary>
    /// How far the perimeter skirt hangs below the chunk edge, in world units.
    /// Only has to exceed the worst height disagreement between two adjacent
    /// LODs, which is bounded by local terrain slope over one stride.
    /// </summary>
    private const float SkirtDepth = 6f;

    // ── Entry point ───────────────────────────────────────────────────────────

    public void Generate(
        float[,]    heightSlice,
        float[,]    tempSlice,
        float[,]    humSlice,
        bool [,]    oceanSlice,
        TerrainSettings settings,
        BiomeTable  biomeTable,
        int         stride        = 1,
        bool        buildCollider = true)
    {
        meshFilter   = GetComponent<MeshFilter>();
        meshCollider = GetComponent<MeshCollider>();
        meshRenderer = GetComponent<MeshRenderer>();

        Stride = Mathf.Max(1, stride);

        // Replace, don't accumulate. See the note at the top of the file.
        DisposeMesh();

        mesh = BuildMesh(heightSlice, tempSlice, humSlice, oceanSlice, settings, biomeTable, Stride);
        meshFilter.sharedMesh = mesh;

        SetCollider(buildCollider);
    }

    /// <summary>
    /// Turns collision on or off without touching the mesh.
    ///
    /// Collision is only needed where something can stand, walk or build, which
    /// is a far shorter distance than you can SEE. A MeshCollider also costs
    /// real memory and broadphase work per chunk, so keeping them on a tight
    /// radius is most of the physics saving streaming offers.
    /// </summary>
    public void SetCollider(bool enabled)
    {
        if (meshCollider == null) meshCollider = GetComponent<MeshCollider>();
        if (meshCollider == null) return;

        HasCollider = enabled;

        // A collider built from a coarse LOD mesh would let the player sink into
        // ground that renders correctly, so collision only ever uses full detail
        // — which is safe, because collider range is always inside LOD 0 range.
        meshCollider.sharedMesh = enabled ? mesh : null;
        meshCollider.enabled    = enabled;
    }

    public void SetMaterial(Material material)
    {
        if (meshRenderer == null) meshRenderer = GetComponent<MeshRenderer>();
        if (meshRenderer != null && material != null) meshRenderer.sharedMaterial = material;
    }

    /// <summary>Whether ground detail has been scattered onto this chunk.</summary>
    [System.NonSerialized] public bool foliageBuilt;

    /// <summary>
    /// Destroys this chunk's ground detail and the combined meshes behind it.
    ///
    /// Grass is only worth having within a few hundred metres — past that it is
    /// sub-pixel and costs the same. Dropping it when a chunk goes coarse is most
    /// of what makes a long view distance affordable.
    /// </summary>
    public void ClearFoliage()
    {
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            Transform child = transform.GetChild(i);
            if (!child.name.StartsWith("Foliage")) continue;

            // The combined mesh is a runtime object — destroying the GameObject
            // alone would leak it, once per chunk, every time one goes coarse.
            if (child.TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null)
            {
                Mesh m = mf.sharedMesh;
                mf.sharedMesh = null;
                if (Application.isPlaying) Destroy(m); else DestroyImmediate(m);
            }

            if (Application.isPlaying) Destroy(child.gameObject);
            else                       DestroyImmediate(child.gameObject);
        }

        foliageBuilt = false;
    }

    /// <summary>Frees the runtime mesh. Called on rebuild and on release.</summary>
    public void DisposeMesh()
    {
        if (mesh == null) return;

        if (meshCollider != null) meshCollider.sharedMesh = null;
        if (meshFilter   != null) meshFilter.sharedMesh   = null;

        if (Application.isPlaying) Destroy(mesh);
        else                       DestroyImmediate(mesh);

        mesh = null;
    }

    private void OnDestroy() => DisposeMesh();

    // ── Mesh building ─────────────────────────────────────────────────────────

    private Mesh BuildMesh(
        float[,]    heights,
        float[,]    temps,
        float[,]    hums,
        bool [,]    ocean,
        TerrainSettings s,
        BiomeTable  biomes,
        int         stride)
    {
        int res = s.chunkResolution;

        // (res - 1) is a power of two, so any power-of-two stride divides it
        // exactly and the coarse grid still lands on the chunk's far edge.
        int cells = (res - 1) / stride;
        if (cells < 1) { cells = 1; stride = res - 1; }

        int gridTris  = cells * cells * 2;
        int skirtTris = cells * 4 * 2;            // one quad per edge cell, four edges
        int vertCount = (gridTris + skirtTris) * 3;

        Vector3[] verts  = new Vector3[vertCount];
        int[]     tris   = new int    [vertCount];
        Color[]   colors = new Color  [vertCount];

        int vi = 0;

        for (int cz = 0; cz < cells; cz++)
        {
            for (int cx = 0; cx < cells; cx++)
            {
                int x = cx * stride, z = cz * stride;
                int xn = x + stride, zn = z + stride;

                Vector3 a = Vertex(x,  z,  heights, s);
                Vector3 b = Vertex(xn, z,  heights, s);
                Vector3 c = Vertex(x,  zn, heights, s);
                Vector3 d = Vertex(xn, zn, heights, s);

                verts[vi] = a; tris[vi] = vi; vi++;
                verts[vi] = c; tris[vi] = vi; vi++;
                verts[vi] = b; tris[vi] = vi; vi++;

                verts[vi] = b; tris[vi] = vi; vi++;
                verts[vi] = c; tris[vi] = vi; vi++;
                verts[vi] = d; tris[vi] = vi; vi++;
            }
        }

        vi = AppendSkirt(verts, tris, vi, heights, s, stride, cells);

        for (int i = 0; i < vi; i += 3)
        {
            Color c = SampleTriColor(
                verts[i], verts[i + 1], verts[i + 2],
                temps, hums, ocean, s, biomes);

            colors[i] = colors[i + 1] = colors[i + 2] = c;
        }

        Mesh m = new Mesh { name = $"Chunk_{chunkCoord.x}_{chunkCoord.y}_lod{stride}" };
        m.vertices  = verts;
        m.triangles = tris;
        m.colors    = colors;
        m.RecalculateNormals();
        m.RecalculateBounds();

        // The CPU copy is only needed for the collider, and collision always
        // uses stride 1. Coarse meshes can drop theirs.
        if (stride > 1) m.UploadMeshData(true);

        return m;
    }

    /// <summary>
    /// A downward band around the chunk's perimeter, hiding the crack where this
    /// chunk's edge meets a neighbour built at a different stride.
    /// </summary>
    private static int AppendSkirt(
        Vector3[] verts, int[] tris, int vi,
        float[,] heights, TerrainSettings s, int stride, int cells)
    {
        int last = cells * stride;

        for (int i = 0; i < cells; i++)
        {
            int a0 = i * stride, a1 = a0 + stride;

            // south (z = 0), north (z = last), west (x = 0), east (x = last)
            vi = Quad(verts, tris, vi, Vertex(a0, 0, heights, s),    Vertex(a1, 0, heights, s),    true);
            vi = Quad(verts, tris, vi, Vertex(a1, last, heights, s), Vertex(a0, last, heights, s), true);
            vi = Quad(verts, tris, vi, Vertex(0, a1, heights, s),    Vertex(0, a0, heights, s),    true);
            vi = Quad(verts, tris, vi, Vertex(last, a0, heights, s), Vertex(last, a1, heights, s), true);
        }

        return vi;
    }

    /// <summary>One skirt quad: the two edge vertices, and the same two dropped down.</summary>
    private static int Quad(Vector3[] verts, int[] tris, int vi, Vector3 p0, Vector3 p1, bool _)
    {
        Vector3 d0 = p0 + Vector3.down * SkirtDepth;
        Vector3 d1 = p1 + Vector3.down * SkirtDepth;

        verts[vi] = p0; tris[vi] = vi; vi++;
        verts[vi] = d0; tris[vi] = vi; vi++;
        verts[vi] = p1; tris[vi] = vi; vi++;

        verts[vi] = p1; tris[vi] = vi; vi++;
        verts[vi] = d0; tris[vi] = vi; vi++;
        verts[vi] = d1; tris[vi] = vi; vi++;

        return vi;
    }

    // ── Colour sampling ───────────────────────────────────────────────────────

    private static Color SampleTriColor(
        Vector3 v0, Vector3 v1, Vector3 v2,
        float[,] temps, float[,] hums, bool[,] ocean,
        TerrainSettings s, BiomeTable biomes)
    {
        Vector3 center = (v0 + v1 + v2) / 3f;

        int cx = Mathf.Clamp(Mathf.RoundToInt(center.x / s.vertexSpacing), 0, temps.GetLength(0) - 1);
        int cz = Mathf.Clamp(Mathf.RoundToInt(center.z / s.vertexSpacing), 0, temps.GetLength(1) - 1);

        // ── Below water level ─────────────────────────────────────────────────
        if (center.y <= s.waterLevel)
        {
            // Sandy seabed / pond floor. Alpha = 1 → full sand texture under the water.
            Color floor = ocean[cx, cz]
                ? new Color(0.72f, 0.64f, 0.49f, 1f)
                : new Color(0.70f, 0.63f, 0.49f, 1f);
            return floor;
        }

        // ── Above water — biome colour ────────────────────────────────────────
        if (biomes == null) return Color.magenta; // easy-to-spot error signal

        float temp   = temps[cx, cz];
        float humid  = hums [cx, cz];
        float normY  = Mathf.InverseLerp(s.waterLevel, s.heightMultiplier, center.y);

        Color col = biomes.SampleColor(temp, humid, normY);

        // ── Stylized detail pass ──────────────────────────────────────────────
        // Steepness of this flat-shaded triangle (0 = flat ground, 1 = vertical).
        Vector3 faceN = Vector3.Cross(v1 - v0, v2 - v0).normalized;
        float steep = 1f - Mathf.Clamp01(Mathf.Abs(faceN.y));

        // Cliffs read as exposed rock: blend toward a neutral stone tone on steep faces.
        float cliff = Mathf.SmoothStep(0.40f, 0.80f, steep);
        col = Color.Lerp(col, new Color(0.34f, 0.30f, 0.27f), cliff * 0.55f);

        // Soft ambient shading — steeper triangles sit a little darker for definition.
        col *= Mathf.Lerp(1f, 0.82f, steep);

        // Subtle deterministic per-triangle value jitter so the flat terrain reads
        // hand-painted instead of uniformly flat. Seeded by grid cell → reproducible.
        float j = (Hash(cx, cz) - 0.5f) * 0.07f;
        col.r = Mathf.Clamp01(col.r + j);
        col.g = Mathf.Clamp01(col.g + j);
        col.b = Mathf.Clamp01(col.b + j);

        // ── Sand mask (vertex alpha) ──────────────────────────────────────────
        // 0 = grass texture, 1 = sand texture. Sand appears along the shoreline
        // (beaches) and in hot/dry desert biomes; the shader blends by this value.
        float beach  = Mathf.Clamp01(1f - normY / 0.10f);
        float desert = Mathf.Clamp01((0.33f - temp)  / 0.22f) *
                       Mathf.Clamp01((0.33f - humid) / 0.22f);
        col.a = Mathf.Clamp01(Mathf.Max(beach, desert));
        return col;
    }

    // Cheap, stable integer hash → [0,1). Keeps the jitter reproducible per seed.
    private static float Hash(int x, int z)
    {
        uint h = (uint)(x * 73856093) ^ (uint)(z * 19349663);
        h = (h ^ (h >> 13)) * 1274126177u;
        return ((h ^ (h >> 16)) & 0xFFFFu) / 65535f;
    }

    // ── Vertex helper ─────────────────────────────────────────────────────────

    private static Vector3 Vertex(int x, int z, float[,] heights, TerrainSettings s)
    {
        int w = heights.GetLength(0), h = heights.GetLength(1);
        int ix = Mathf.Clamp(x, 0, w - 1);
        int iz = Mathf.Clamp(z, 0, h - 1);

        return new Vector3(x * s.vertexSpacing,
                           heights[ix, iz] * s.heightMultiplier,
                           z * s.vertexSpacing);
    }
}

// ── Terrain settings ─────────────────────────────────────────────────────────

[System.Serializable]
public class TerrainSettings
{
    [Header("Chunk")]
    public int   chunkResolution  = 33;   // vertices per side (power-of-2 + 1)
    public float vertexSpacing    = 2f;   // metres between vertices
    public float heightMultiplier = 80f;  // max world-unit height — 80m gives tall hills

    [Header("Water")]
    [Tooltip("World Y of the water surface. Triangles at or below this are coloured as water.\n" +
             "40 → ocean floor at 3.2 m = 36.8 m depth — enough clearance for boat hulls.")]
    public float waterLevel = 40f;        // 40 / 80 = 0.50 normalised

    [Header("Water Colours")]
    [Tooltip("Colour for ocean floor triangles (outside all island radii).")]
    public Color colorOceanFloor  = new Color(0.08f, 0.28f, 0.48f);
    [Tooltip("Colour for inland water triangles (ponds / rivers inside an island).")]
    public Color colorInlandWater = new Color(0.21f, 0.60f, 0.78f);
}
