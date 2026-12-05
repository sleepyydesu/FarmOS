// Scripts/Blocks/Farming/FarmGrid.cs
//
// The farm grid: world-aligned 2 m x 2 m tiles. Tile (0,0) covers world x 0..2,
// z 0..2. Everything that talks about farmland — the hoe, seeds, the watering
// can, drones, the save — speaks in these integer tile coordinates, so a drone
// that moves 2 m has moved exactly one tile.
//
// Heights come from the heightmap, interpolated the same way the terrain mesh
// is, so soil hugs the ground even on a chunk that isn't streamed in (where a
// physics raycast would find nothing).
using UnityEngine;

public static class FarmGrid
{
    /// <summary>Edge length of one farm tile in metres.</summary>
    public const float TileSize = 2f;

    /// <summary>Steepest rise per metre a tile may have and still be tilled.</summary>
    public const float MaxSlope = 0.45f;

    public static Vector2Int WorldToTile(Vector3 world) =>
        new(Mathf.FloorToInt(world.x / TileSize), Mathf.FloorToInt(world.z / TileSize));

    /// <summary>World XZ of a tile's corner (min x, min z), Y = 0.</summary>
    public static Vector3 TileOrigin(Vector2Int tile) =>
        new(tile.x * TileSize, 0f, tile.y * TileSize);

    /// <summary>Centre of the tile, sitting on the ground.</summary>
    public static Vector3 TileCenter(Vector2Int tile)
    {
        float x = (tile.x + 0.5f) * TileSize;
        float z = (tile.y + 0.5f) * TileSize;
        return new Vector3(x, GroundHeight(x, z), z);
    }

    /// <summary>
    /// Terrain height at any world XZ, bilinear between heightmap vertices —
    /// which is what the terrain mesh does between its vertices too.
    /// </summary>
    public static float GroundHeight(float x, float z)
    {
        TerrainManager tm = TerrainManager.Instance;
        if (tm == null || tm.HeightMap == null) return 0f;

        float[,] h = tm.HeightMap;
        int w = h.GetLength(0), d = h.GetLength(1);
        float s = tm.VertexSpacing;

        float fx = (x + tm.OffsetX) / s;
        float fz = (z + tm.OffsetZ) / s;
        int ix = Mathf.Clamp(Mathf.FloorToInt(fx), 0, w - 2);
        int iz = Mathf.Clamp(Mathf.FloorToInt(fz), 0, d - 2);
        float tx = Mathf.Clamp01(fx - ix);
        float tz = Mathf.Clamp01(fz - iz);

        float a = Mathf.Lerp(h[ix, iz], h[ix + 1, iz], tx);
        float b = Mathf.Lerp(h[ix, iz + 1], h[ix + 1, iz + 1], tx);
        return Mathf.Lerp(a, b, tz) * tm.terrainSettings.heightMultiplier;
    }

    /// <summary>
    /// Can this patch of ground become soil? Land only (no ocean, no ponds),
    /// not too steep, and nothing built or growing on it.
    /// </summary>
    public static bool IsTillableGround(Vector2Int tile, out string reason)
    {
        reason = null;
        TerrainManager tm = TerrainManager.Instance;
        if (tm == null || tm.HeightMap == null) { reason = "World not ready"; return false; }

        Vector3 o = TileOrigin(tile);
        float min = float.MaxValue, max = float.MinValue;

        // 3x3 samples across the tile: corners, edges and centre.
        for (int i = 0; i <= 2; i++)
        for (int j = 0; j <= 2; j++)
        {
            float x = o.x + i * TileSize * 0.5f;
            float z = o.z + j * TileSize * 0.5f;

            if (tm.IsOcean(x, z) || tm.IsUnderwater(x, z)) { reason = "Can't till underwater"; return false; }

            float y = GroundHeight(x, z);
            min = Mathf.Min(min, y);
            max = Mathf.Max(max, y);
        }

        if ((max - min) / TileSize > MaxSlope) { reason = "Too steep"; return false; }

        // Nothing standing on it: blocks, trees, rocks, ore.
        Vector3 c = TileCenter(tile);
        Vector3 half = new(TileSize * 0.45f, 0.6f, TileSize * 0.45f);
        // Irrigation (farm pipes, sprinklers) is meant to run through a field,
        // so it doesn't count; anything else does.
        int mask = LayerMask.GetMask("Block", "Resource", "OreNode");
        foreach (Collider col in Physics.OverlapBox(c + Vector3.up * 0.7f, half, Quaternion.identity, mask,
                                                    QueryTriggerInteraction.Collide))
        {
            if (col.GetComponentInParent<FarmPipeBlock>() != null ||
                col.GetComponentInParent<SprinklerBlock>() != null) continue;
            if (col.isTrigger && col.GetComponentInParent<BaseBlock>() == null) continue;
            reason = "Something is in the way";
            return false;
        }
        return true;
    }

    /// <summary>True if the point is on (or just above) water — the watering can refills here.</summary>
    public static bool IsWaterAt(Vector3 point)
    {
        TerrainManager tm = TerrainManager.Instance;
        if (tm == null || tm.HeightMap == null) return false;
        float waterY = tm.terrainSettings.waterLevel;
        return (tm.IsOcean(point.x, point.z) || tm.IsUnderwater(point.x, point.z))
               && point.y <= waterY + 0.6f;
    }
}
