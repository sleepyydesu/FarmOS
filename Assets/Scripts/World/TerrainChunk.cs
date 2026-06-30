// Scripts/World/TerrainChunk.cs
// Flat-shaded low-poly mesh from a heightmap slice.
// Each triangle is coloured by biome (BiomeTable bilinear sample).
// Below waterLevel:
//   • oceanSlice = true  → ocean floor colour  (real sea)
//   • oceanSlice = false → inland water colour  (ponds / rivers)
using UnityEngine;

[RequireComponent(typeof(MeshFilter))]
[RequireComponent(typeof(MeshRenderer))]
[RequireComponent(typeof(MeshCollider))]
public class TerrainChunk : MonoBehaviour
{
    public Vector2Int chunkCoord;

    private Mesh         mesh;
    private MeshFilter   meshFilter;
    private MeshCollider meshCollider;

    // ── Entry point ───────────────────────────────────────────────────────────

    public void Generate(
        float[,]    heightSlice,
        float[,]    tempSlice,
        float[,]    humSlice,
        bool [,]    oceanSlice,
        TerrainSettings settings,
        BiomeTable  biomeTable)
    {
        meshFilter   = GetComponent<MeshFilter>();
        meshCollider = GetComponent<MeshCollider>();

        mesh = BuildMesh(heightSlice, tempSlice, humSlice, oceanSlice, settings, biomeTable);
        meshFilter.mesh        = mesh;
        meshCollider.sharedMesh = mesh;
    }

    // ── Mesh building ─────────────────────────────────────────────────────────

    private Mesh BuildMesh(
        float[,]    heights,
        float[,]    temps,
        float[,]    hums,
        bool [,]    ocean,
        TerrainSettings s,
        BiomeTable  biomes)
    {
        int res       = s.chunkResolution;
        int triCount  = (res - 1) * (res - 1) * 2;
        int vertCount = triCount * 3;

        Vector3[] verts  = new Vector3[vertCount];
        int[]     tris   = new int    [vertCount];
        Color[]   colors = new Color  [vertCount];

        int vi = 0;

        for (int z = 0; z < res - 1; z++)
        {
            for (int x = 0; x < res - 1; x++)
            {
                Vector3 a = Vertex(x,     z,     heights, s);
                Vector3 b = Vertex(x + 1, z,     heights, s);
                Vector3 c = Vertex(x,     z + 1, heights, s);
                Vector3 d = Vertex(x + 1, z + 1, heights, s);

                verts[vi] = a; tris[vi] = vi; vi++;
                verts[vi] = c; tris[vi] = vi; vi++;
                verts[vi] = b; tris[vi] = vi; vi++;

                verts[vi] = b; tris[vi] = vi; vi++;
                verts[vi] = c; tris[vi] = vi; vi++;
                verts[vi] = d; tris[vi] = vi; vi++;
            }
        }

        for (int i = 0; i < vertCount; i += 3)
        {
            Color c = SampleTriColor(
                verts[i], verts[i + 1], verts[i + 2],
                temps, hums, ocean, s, biomes);

            colors[i] = colors[i + 1] = colors[i + 2] = c;
        }

        Mesh m = new Mesh { name = $"Chunk_{chunkCoord.x}_{chunkCoord.y}" };
        m.vertices  = verts;
        m.triangles = tris;
        m.colors    = colors;
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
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

    private static Vector3 Vertex(int x, int z, float[,] heights, TerrainSettings s) =>
        new Vector3(x * s.vertexSpacing,
                    heights[x, z] * s.heightMultiplier,
                    z * s.vertexSpacing);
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
