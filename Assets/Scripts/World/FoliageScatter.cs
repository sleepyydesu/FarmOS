// Scripts/World/FoliageScatter.cs
// Ground-detail layer: grass tufts/ferns/flowers over dry land, driftwood/shells/pebbles
// along the shoreline, mushrooms sparsely in humid spots. Runs once per chunk right
// after TerrainManager builds that chunk's mesh (see the one extra call in
// TerrainManager.SpawnChunk). Unlike ResourceSpawner (which places a few hundred real,
// interactive GameObjects across the whole map), foliage density needs to be in the
// thousands-per-island range, so instances are batched into 1-2 combined meshes per
// chunk instead of one GameObject each — keeps draw calls and GC low.
using UnityEngine;
using System.Collections.Generic;

public class FoliageScatter : MonoBehaviour
{
    public static FoliageScatter Instance { get; private set; }

    [Header("Meshes — broad land coverage (grass/ferns/flowers)")]
    public Mesh[] grassMeshes;

    [Header("Meshes — shoreline only (driftwood/shells/pebbles)")]
    public Mesh[] beachPropMeshes;

    [Header("Meshes — sparse, humidity-agnostic (mushrooms)")]
    public Mesh[] sparsePropMeshes;

    [Header("Materials")]
    public Material grassMaterial;
    public Material propMaterial;

    [Header("Density — overwritten at Awake by GraphicsSettings.FoliageQuality (see ApplyQualityPreset). " +
             "These serialized values are just the edit-time/fallback preview, not what ships.")]
    [Tooltip("Sample every Nth heightmap vertex within a chunk. Higher = sparser + cheaper.")]
    public int sampleStep = 3;
    [Range(0f, 1f)] public float grassChance      = 0.30f;
    [Range(0f, 1f)] public float beachPropChance  = 0.05f;
    [Range(0f, 1f)] public float sparsePropChance = 0.015f;

    [Header("Placement rules")]
    public float maxSlope       = 0.30f;
    public float waterClearance = 0.03f;
    [Tooltip("Normalised height band above the waterline counted as shoreline (matches TerrainChunk's sand mask).")]
    public float beachBand = 0.10f;
    [Tooltip("Scatter foliage only within this world-space radius of the origin — bounds the cost on huge worlds; " +
             "covers the starting island. Also overwritten per-quality-tier at Awake (higher tiers reach a bit further).")]
    public float maxFoliageRadius = 1300f;
    public Vector2 uniformScaleRange = new Vector2(0.85f, 1.35f);

    void Awake()
    {
        Instance = this;
        transform.position   = Vector3.zero;
        transform.rotation   = Quaternion.identity;
        transform.localScale = Vector3.one;

        ApplyQualityPreset(GraphicsSettings.FoliageQuality);
    }

    /// <summary>
    /// Overwrites the density/radius fields above with a preset tuned for the given tier.
    /// Off doesn't bother zeroing these out — ScatterChunk() early-outs on Off before doing
    /// any sampling work at all, so the fields are simply never read in that case.
    /// </summary>
    void ApplyQualityPreset(FoliageQuality quality)
    {
        switch (quality)
        {
            case FoliageQuality.Low:
                sampleStep = 4; grassChance = 0.25f; beachPropChance = 0.04f; sparsePropChance = 0.010f;
                maxFoliageRadius = 1100f;
                break;
            case FoliageQuality.Medium:
                sampleStep = 3; grassChance = 0.40f; beachPropChance = 0.06f; sparsePropChance = 0.020f;
                maxFoliageRadius = 1400f;
                break;
            case FoliageQuality.High:
                sampleStep = 2; grassChance = 0.55f; beachPropChance = 0.08f; sparsePropChance = 0.030f;
                maxFoliageRadius = 1700f;
                break;
            case FoliageQuality.VeryHigh:
                sampleStep = 1; grassChance = 0.70f; beachPropChance = 0.10f; sparsePropChance = 0.040f;
                maxFoliageRadius = 2000f;
                break;
            case FoliageQuality.Off:
            default:
                break; // unused — ScatterChunk() bails out before reading these
        }
    }

    public void ScatterChunk(TerrainChunk chunk, float worldX, float worldZ)
    {
        if (GraphicsSettings.FoliageQuality == FoliageQuality.Off) return;

        var terrain = TerrainManager.Instance;
        if (terrain == null) return;
        if ((grassMeshes == null || grassMeshes.Length == 0) &&
            (beachPropMeshes == null || beachPropMeshes.Length == 0) &&
            (sparsePropMeshes == null || sparsePropMeshes.Length == 0)) return;

        var settings = terrain.terrainSettings;
        int   res     = settings.chunkResolution;
        float spacing = settings.vertexSpacing;
        float chunkCenterX = worldX + (res - 1) * spacing * 0.5f;
        float chunkCenterZ = worldZ + (res - 1) * spacing * 0.5f;

        // Bound cost to a radius around the origin (starting island) for this first pass.
        if (new Vector2(chunkCenterX, chunkCenterZ).magnitude > maxFoliageRadius) return;

        // Cheap early-out: fully-ocean chunks (the vast majority on a big world) skip entirely.
        if (terrain.IsOcean(chunkCenterX, chunkCenterZ) &&
            terrain.IsOcean(worldX, worldZ) &&
            terrain.IsOcean(worldX + (res - 1) * spacing, worldZ) &&
            terrain.IsOcean(worldX, worldZ + (res - 1) * spacing) &&
            terrain.IsOcean(worldX + (res - 1) * spacing, worldZ + (res - 1) * spacing))
            return;

        float waterNorm = terrain.WaterLevelNormalized;

        var grassInstances = new List<CombineInstance>();
        var propInstances  = new List<CombineInstance>();

        var rng = new System.Random((chunk.chunkCoord.x * 92821) ^ (chunk.chunkCoord.y * 68917) ^ 0x5bd1e995);

        for (int z = 0; z < res; z += sampleStep)
        {
            for (int x = 0; x < res; x += sampleStep)
            {
                float wx = worldX + x * spacing;
                float wz = worldZ + z * spacing;

                Vector2Int idx = terrain.WorldToHeightmapIndex(wx, wz);
                if (terrain.OceanMap[idx.x, idx.y]) continue;

                float h = terrain.HeightMap[idx.x, idx.y];
                if (h <= waterNorm + waterClearance) continue;

                float slope = terrain.SampleSlope(wx, wz);
                if (slope > maxSlope) continue;

                float normY   = Mathf.InverseLerp(waterNorm, 1f, h);
                bool  isBeach = normY < beachBand;

                float jitterX = (float)(rng.NextDouble() - 0.5) * spacing * sampleStep;
                float jitterZ = (float)(rng.NextDouble() - 0.5) * spacing * sampleStep;
                float wy      = h * settings.heightMultiplier;

                Mesh chosenMesh = null;
                List<CombineInstance> targetList = null;
                double roll = rng.NextDouble();

                if (isBeach)
                {
                    if (beachPropMeshes != null && beachPropMeshes.Length > 0 && roll < beachPropChance)
                    {
                        chosenMesh = beachPropMeshes[rng.Next(beachPropMeshes.Length)];
                        targetList = propInstances;
                    }
                    else if (grassMeshes != null && grassMeshes.Length > 0 && roll < beachPropChance + grassChance * 0.25f)
                    {
                        // sparse dune-grass fringe right at the shoreline
                        chosenMesh = grassMeshes[rng.Next(grassMeshes.Length)];
                        targetList = grassInstances;
                    }
                }
                else
                {
                    if (sparsePropMeshes != null && sparsePropMeshes.Length > 0 && roll < sparsePropChance)
                    {
                        chosenMesh = sparsePropMeshes[rng.Next(sparsePropMeshes.Length)];
                        targetList = propInstances;
                    }
                    else if (grassMeshes != null && grassMeshes.Length > 0 && roll < sparsePropChance + grassChance)
                    {
                        chosenMesh = grassMeshes[rng.Next(grassMeshes.Length)];
                        targetList = grassInstances;
                    }
                }

                if (chosenMesh == null) continue;

                float rotY   = (float)(rng.NextDouble() * 360.0);
                float scale  = Mathf.Lerp(uniformScaleRange.x, uniformScaleRange.y, (float)rng.NextDouble());
                var   matrix = Matrix4x4.TRS(new Vector3(wx + jitterX, wy, wz + jitterZ),
                                              Quaternion.Euler(0f, rotY, 0f), Vector3.one * scale);

                targetList.Add(new CombineInstance { mesh = chosenMesh, transform = matrix });
            }
        }

        // Parented to the CHUNK, not to this scatterer: a streamed chunk that is
        // released must take its foliage with it, and child-of-the-chunk makes that
        // automatic rather than something a release path has to remember.
        BuildCombinedChild(grassInstances, grassMaterial, $"FoliageGrass_{chunk.chunkCoord.x}_{chunk.chunkCoord.y}", chunk.transform);
        BuildCombinedChild(propInstances,  propMaterial,  $"FoliageProps_{chunk.chunkCoord.x}_{chunk.chunkCoord.y}", chunk.transform);
    }

    /// <summary>
    /// Drops a chunk's foliage. A no-op now that the combined meshes are children
    /// of the chunk itself and die with it — kept as the named seam so a future
    /// change to where foliage lives has one obvious place to hook.
    /// </summary>
    public void ReleaseChunk(Vector2Int chunkCoord) { }

    void BuildCombinedChild(List<CombineInstance> instances, Material mat, string name, Transform parent = null)
    {
        if (instances.Count == 0 || mat == null) return;

        // Decide index format from actual vertex count, not instance count — a handful of
        // detailed meshes can blow past the 65535 UInt16 ceiling just as easily as many
        // simple ones (this tripped during a high-density stress test).
        long totalVerts = 0;
        foreach (var ci in instances) totalVerts += ci.mesh.vertexCount;

        var combined = new Mesh { name = name };
        combined.indexFormat = totalVerts > 60000
            ? UnityEngine.Rendering.IndexFormat.UInt32
            : UnityEngine.Rendering.IndexFormat.UInt16;
        combined.CombineMeshes(instances.ToArray(), mergeSubMeshes: true, useMatrices: true);
        combined.RecalculateBounds();

        var go = new GameObject(name);
        go.transform.SetParent(parent != null ? parent : transform, worldPositionStays: true);
        var mf = go.AddComponent<MeshFilter>();
        mf.sharedMesh = combined;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = true;
    }
}
