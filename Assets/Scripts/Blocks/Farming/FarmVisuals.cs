// Scripts/Blocks/Farming/FarmVisuals.cs
//
// Client-side drawing of farmland: the soil bed for each tilled tile, the crop
// growing on it, and the ghost previews the farming tools show before you act.
// Holds no game state — FarmManager tells it what each tile looks like.
//
// Everything is procedural so the system works with no art at all:
//   • Soil  — a raised bed that follows the terrain, with a generated furrow
//             texture. Wet soil is darker.
//   • Crops — plantsPerRow² little plants per tile, combined into ONE mesh per
//             tile (stems + ripe heads as two submeshes), each plant sitting on
//             the ground under it so slopes don't leave crops floating.
// A CropDefinition with stagePrefabs uses those instead.
using System.Collections.Generic;
using UnityEngine;

public class FarmVisuals : MonoBehaviour
{
    [Header("Soil")]
    public Color drySoil = new(0.47f, 0.33f, 0.21f);
    public Color wetSoil = new(0.25f, 0.17f, 0.11f);
    [Tooltip("How far the top of the bed stands above the ground (m).")]
    public float bedHeight = 0.08f;
    [Tooltip("Gap between neighbouring beds, each side (m). 0 = beds fill the whole tile and " +
             "neighbours merge into one continuous field.")]
    public float bedInset = 0f;

    private sealed class TileView
    {
        public GameObject root;
        public MeshRenderer soil;
        public GameObject crop;
        public Mesh cropMesh;
        public string cropId;
        public int stage = -1;
        public bool wet;
    }


    private readonly Dictionary<Vector2Int, TileView> views = new();
    private Transform container;
    private Material dryMat, wetMat, stemMat;
    private readonly Dictionary<Color, Material> colorMats = new();
    private static Mesh cube;

    // Ghost
    private GameObject ghost;
    private MeshFilter ghostFilter;
    private MeshRenderer ghostRenderer;
    private Mesh ghostMesh;
    private Vector2Int ghostTile;
    private GhostKind ghostKind = GhostKind.None;
    private Material ghostValid, ghostInvalid;

    public enum GhostKind { None, Soil, Seed, Highlight }

    private void Awake()
    {
        container = new GameObject("FarmTiles").transform;
        container.SetParent(transform, false);

        Texture2D furrows = MakeFurrowTexture();
        dryMat = MakeMat("Farm_SoilDry", drySoil, furrows);
        wetMat = MakeMat("Farm_SoilWet", wetSoil, furrows);
        wetMat.SetFloatIfExists("_Smoothness", 0.45f);
        stemMat = MakeMat("Farm_Stem", Color.green, null);
    }

    private void OnDestroy()
    {
        ClearAll();
        HideGhost();
        if (ghost != null) Destroy(ghost);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Tiles
    // ══════════════════════════════════════════════════════════════════════════

    public void SetTile(FarmTileNet t)
    {
        Vector2Int tile = t.Tile;
        if (!views.TryGetValue(tile, out TileView v))
        {
            v = new TileView();
            v.root = new GameObject($"Soil {tile.x},{tile.y}");
            v.root.transform.SetParent(container, false);
            v.root.transform.position = FarmGrid.TileOrigin(tile);

            v.root.AddComponent<MeshFilter>();
            v.soil = v.root.AddComponent<MeshRenderer>();
            v.soil.sharedMaterial = dryMat;
            views[tile] = v;

            // This tile and its four neighbours: shared edges lose their walls.
            RebuildSoil(tile);
            foreach (Vector2Int d in Sides) RebuildSoil(tile + d);
        }

        v.wet = t.wet;
        v.soil.sharedMaterial = t.wet ? wetMat : dryMat;

        string cropId = t.HasCrop ? t.crop : null;
        if (cropId != v.cropId || t.stage != v.stage)
        {
            v.cropId = cropId;
            v.stage = t.stage;
            RebuildCrop(tile, v, FarmManager.CropById(cropId), t.stage);
        }
    }

    public void RemoveTile(Vector2Int tile)
    {
        if (!views.TryGetValue(tile, out TileView v)) return;
        DestroyView(v);
        views.Remove(tile);
        foreach (Vector2Int d in Sides) RebuildSoil(tile + d);   // their walls come back
    }

    private static readonly Vector2Int[] Sides =
        { new(1, 0), new(-1, 0), new(0, 1), new(0, -1) };

    private void RebuildSoil(Vector2Int tile)
    {
        if (!views.TryGetValue(tile, out TileView v) || v.root == null) return;
        var mf = v.root.GetComponent<MeshFilter>();
        if (mf.sharedMesh != null) Destroy(mf.sharedMesh);
        mf.sharedMesh = BuildSoilMesh(tile, bedHeight, bedInset, views.ContainsKey);
    }

    public void ClearAll()
    {
        foreach (TileView v in views.Values) DestroyView(v);
        views.Clear();
    }

    private static void DestroyView(TileView v)
    {
        if (v.cropMesh != null) Destroy(v.cropMesh);
        if (v.root != null)
        {
            var mf = v.root.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null) Destroy(mf.sharedMesh);
            Destroy(v.root);
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Crops
    // ══════════════════════════════════════════════════════════════════════════

    private void RebuildCrop(Vector2Int tile, TileView v, CropDefinition crop, int stage)
    {
        if (v.crop != null) Destroy(v.crop);
        if (v.cropMesh != null) { Destroy(v.cropMesh); v.cropMesh = null; }
        v.crop = null;
        if (crop == null) return;

        v.crop = BuildCropObject(tile, crop, stage, null, out v.cropMesh);
        v.crop.transform.SetParent(v.root.transform, true);
    }

    /// <summary>
    /// A crop at a stage, positioned on its tile. With <paramref name="overrideMat"/>
    /// every renderer uses that material (ghost previews).
    /// </summary>
    private GameObject BuildCropObject(Vector2Int tile, CropDefinition crop, int stage,
                                       Material overrideMat, out Mesh builtMesh)
    {
        builtMesh = null;
        var go = new GameObject($"Crop {crop.cropName} s{stage}");
        int n = Mathf.Max(1, crop.plantsPerRow);
        Vector3 origin = FarmGrid.TileOrigin(tile);
        float step = FarmGrid.TileSize / n;

        // Same tile → same jitter on every client and every rebuild.
        var rng = new System.Random(tile.x * 73856093 ^ tile.y * 19349663);

        // Model per stage: CropDefinition.stagePrefabs wins, then a Blender model in
        // Resources/FarmArt named "<crop asset>_S<stage>" (e.g. Crop_Wheat_S2),
        // then the procedural plant below.
        GameObject stageModel = crop.stagePrefabs != null && stage < crop.stagePrefabs.Length
            ? crop.stagePrefabs[stage] : null;
        if (stageModel == null) stageModel = FarmArt.Get($"{crop.name}_S{stage}");
        bool usePrefab = stageModel != null;

        float frac = (stage + 1f) / Mathf.Max(1, crop.stages);
        bool ripe = stage >= crop.RipeStage;
        float h = Mathf.Max(0.06f, crop.ripeHeight * frac);

        var stems = new List<CombineInstance>();
        var heads = new List<CombineInstance>();
        Mesh c = Cube;

        for (int i = 0; i < n; i++)
        for (int j = 0; j < n; j++)
        {
            float jx = (float)(rng.NextDouble() - 0.5) * step * 0.35f;
            float jz = (float)(rng.NextDouble() - 0.5) * step * 0.35f;
            float yaw = (float)rng.NextDouble() * 360f;
            float hs = 0.85f + (float)rng.NextDouble() * 0.3f;

            float x = origin.x + (i + 0.5f) * step + jx;
            float z = origin.z + (j + 0.5f) * step + jz;
            float y = FarmGrid.GroundHeight(x, z) + bedHeight * 0.8f;
            Vector3 basePos = new(x, y, z);
            Quaternion rot = Quaternion.Euler(0f, yaw, 0f);

            if (usePrefab)
            {
                GameObject p = Instantiate(stageModel, basePos, rot, go.transform);
                p.transform.localScale *= hs;
                foreach (var col in p.GetComponentsInChildren<Collider>()) Destroy(col);
                if (overrideMat != null) ApplyMaterial(p, overrideMat);
                continue;
            }

            float ph = h * hs;
            float w = Mathf.Lerp(0.03f, 0.05f, frac);

            // Stem + two leaves leaning out.
            stems.Add(Inst(c, basePos + Vector3.up * ph * 0.5f, rot, new Vector3(w, ph, w)));
            float leafLen = Mathf.Max(0.05f, ph * 0.45f);
            for (int k = 0; k < 2; k++)
            {
                Quaternion lr = rot * Quaternion.Euler(0f, k * 180f, 0f) * Quaternion.Euler(0f, 0f, 55f);
                Vector3 lp = basePos + Vector3.up * ph * (0.35f + 0.15f * k) + lr * Vector3.up * leafLen * 0.5f;
                stems.Add(Inst(c, lp, lr, new Vector3(w * 1.6f, leafLen, w * 0.5f)));
            }

            if (ripe)
            {
                float hw = 0.08f, hh = Mathf.Max(0.1f, ph * 0.28f);
                heads.Add(Inst(c, basePos + Vector3.up * (ph + hh * 0.35f), rot, new Vector3(hw, hh, hw)));
            }
        }

        if (!usePrefab)
        {
            var mesh = new Mesh { name = go.name };
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

            var parts = new List<CombineInstance>();
            var stemMesh = new Mesh(); stemMesh.CombineMeshes(stems.ToArray(), true, true);
            parts.Add(new CombineInstance { mesh = stemMesh, transform = Matrix4x4.identity });
            Mesh headMesh = null;
            if (heads.Count > 0)
            {
                headMesh = new Mesh(); headMesh.CombineMeshes(heads.ToArray(), true, true);
                parts.Add(new CombineInstance { mesh = headMesh, transform = Matrix4x4.identity });
            }
            mesh.CombineMeshes(parts.ToArray(), false, false);
            Destroy(stemMesh);
            if (headMesh != null) Destroy(headMesh);

            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;

            if (overrideMat != null)
                mr.sharedMaterials = heads.Count > 0 ? new[] { overrideMat, overrideMat } : new[] { overrideMat };
            else
            {
                Material stem = ColorMat(ripe ? Color.Lerp(crop.stemColor, crop.ripeColor, 0.35f) : crop.stemColor);
                mr.sharedMaterials = heads.Count > 0 ? new[] { stem, ColorMat(crop.ripeColor) } : new[] { stem };
            }
            builtMesh = mesh;
        }
        return go;
    }

    private static CombineInstance Inst(Mesh m, Vector3 pos, Quaternion rot, Vector3 scale) =>
        new() { mesh = m, transform = Matrix4x4.TRS(pos, rot, scale) };

    // ══════════════════════════════════════════════════════════════════════════
    //  Ghost previews
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>Show a preview on a tile. Cheap to call every frame — rebuilds only on change.</summary>
    public void ShowGhost(Vector2Int tile, GhostKind kind, bool valid, CropDefinition crop = null)
    {
        EnsureGhost();
        Material mat = valid ? ghostValid : ghostInvalid;

        bool rebuild = kind != ghostKind || tile != ghostTile || !ghost.activeSelf;
        ghostKind = kind;
        ghostTile = tile;
        ghost.SetActive(true);

        if (rebuild)
        {
            foreach (Transform child in ghost.transform) Destroy(child.gameObject);
            if (ghostMesh != null) { Destroy(ghostMesh); ghostMesh = null; }
            ghostFilter.sharedMesh = null;
            ghost.transform.position = FarmGrid.TileOrigin(tile);

            switch (kind)
            {
                case GhostKind.Soil:
                    // Slightly proud of a real bed so it reads even over old soil.
                    ghostMesh = BuildSoilMesh(tile, bedHeight + 0.02f, bedInset);
                    break;
                case GhostKind.Highlight:
                    ghostMesh = BuildSoilMesh(tile, bedHeight + 0.03f, 0.04f);
                    break;
                case GhostKind.Seed:
                    if (crop != null)
                    {
                        GameObject sprout = BuildCropObject(tile, crop, 0, mat, out Mesh m);
                        sprout.transform.SetParent(ghost.transform, true);
                        sprout.AddComponent<GhostOwnedMesh>().mesh = m;
                    }
                    break;
            }
            ghostFilter.sharedMesh = ghostMesh;
        }

        ghostRenderer.sharedMaterial = mat;
        foreach (MeshRenderer r in ghost.GetComponentsInChildren<MeshRenderer>())
        {
            if (r == ghostRenderer) continue;
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++) mats[i] = mat;
            r.sharedMaterials = mats;
        }
    }

    public void HideGhost()
    {
        if (ghost != null && ghost.activeSelf) ghost.SetActive(false);
        ghostKind = GhostKind.None;
    }

    private void EnsureGhost()
    {
        if (ghost != null) return;
        ghost = new GameObject("FarmGhost");
        ghostFilter = ghost.AddComponent<MeshFilter>();
        ghostRenderer = ghost.AddComponent<MeshRenderer>();
        ghostRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        GhostPreview gp = GhostPreview.Instance;
        ghostValid = gp != null && gp.validMaterial != null ? gp.validMaterial
                   : MakeTransparent("Farm_GhostValid", new Color(0.3f, 1f, 0.4f, 0.4f));
        ghostInvalid = gp != null && gp.invalidMaterial != null ? gp.invalidMaterial
                     : MakeTransparent("Farm_GhostInvalid", new Color(1f, 0.25f, 0.2f, 0.4f));
    }

    /// <summary>Destroys a ghost child's generated mesh along with it.</summary>
    private sealed class GhostOwnedMesh : MonoBehaviour
    {
        public Mesh mesh;
        private void OnDestroy() { if (mesh != null) Destroy(mesh); }
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Soil mesh
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// A raised soil bed over one tile, in coordinates local to the tile's origin
    /// (absolute Y). Top: a 5x5 grid following the ground + <paramref name="height"/>.
    /// Four sides drop to just below the ground so no gap shows on a slope.
    /// </summary>
    public static Mesh BuildSoilMesh(Vector2Int tile, float height, float inset,
                                     System.Func<Vector2Int, bool> hasNeighbour = null)
    {
        const int N = 5;
        Vector3 o = FarmGrid.TileOrigin(tile);
        float size = FarmGrid.TileSize;
        float span = size - inset * 2f;

        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();

        // Top
        for (int j = 0; j < N; j++)
        for (int i = 0; i < N; i++)
        {
            float lx = inset + span * i / (N - 1);
            float lz = inset + span * j / (N - 1);
            float y = FarmGrid.GroundHeight(o.x + lx, o.z + lz) + height;
            verts.Add(new Vector3(lx, y, lz));
            uvs.Add(new Vector2(lx / size, lz / size));
        }
        for (int j = 0; j < N - 1; j++)
        for (int i = 0; i < N - 1; i++)
        {
            int a = j * N + i, b = a + 1, c = a + N, d = c + 1;
            tris.Add(a); tris.Add(c); tris.Add(b);
            tris.Add(b); tris.Add(c); tris.Add(d);
        }

        // Sides: walk each edge of the top grid, drop a strip to the ground.
        void Side(System.Func<int, int> topIndex, bool flip)
        {
            int start = verts.Count;
            for (int k = 0; k < N; k++)
            {
                Vector3 t = verts[topIndex(k)];
                float g = FarmGrid.GroundHeight(o.x + t.x, o.z + t.z) - 0.04f;
                verts.Add(t);                         uvs.Add(new Vector2(k / (N - 1f), 0.08f));
                verts.Add(new Vector3(t.x, g, t.z));  uvs.Add(new Vector2(k / (N - 1f), 0f));
            }
            for (int k = 0; k < N - 1; k++)
            {
                int a = start + k * 2, b = a + 1, c = a + 2, d = a + 3;
                if (!flip) { tris.Add(a); tris.Add(c); tris.Add(b); tris.Add(c); tris.Add(d); tris.Add(b); }
                else       { tris.Add(a); tris.Add(b); tris.Add(c); tris.Add(c); tris.Add(b); tris.Add(d); }
            }
        }
        // A wall only where there's no bed next door; with no inset, shared
        // edges are the same heights on both sides so the field is seamless.
        bool Open(int dx, int dz) => inset > 0f || hasNeighbour == null || !hasNeighbour(tile + new Vector2Int(dx, dz));
        if (Open(0, -1)) Side(k => k, false);                     // south edge (z min), runs +x
        if (Open(0, 1))  Side(k => (N - 1) * N + k, true);        // north edge (z max)
        if (Open(-1, 0)) Side(k => k * N, true);                  // west edge (x min), runs +z
        if (Open(1, 0))  Side(k => k * N + (N - 1), false);       // east edge (x max)

        var mesh = new Mesh { name = $"Soil {tile.x},{tile.y}" };
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Materials
    // ══════════════════════════════════════════════════════════════════════════

    private static Mesh Cube
    {
        get
        {
            if (cube == null)
            {
                var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube = tmp.GetComponent<MeshFilter>().sharedMesh;
                Destroy(tmp);
            }
            return cube;
        }
    }

    private Material ColorMat(Color c)
    {
        if (!colorMats.TryGetValue(c, out Material m))
        {
            m = MakeMat("Farm_Crop", c, null);
            colorMats[c] = m;
        }
        return m;
    }

    private static Shader LitShader()
    {
        Shader s = Shader.Find("Universal Render Pipeline/Lit");
        return s != null ? s : Shader.Find("Standard");
    }

    private static Material MakeMat(string name, Color color, Texture tex)
    {
        var m = new Material(LitShader()) { name = name };
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
        if (m.HasProperty("_Color")) m.SetColor("_Color", color);
        if (tex != null)
        {
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
        }
        m.SetFloatIfExists("_Smoothness", 0.1f);
        return m;
    }

    private static Material MakeTransparent(string name, Color color)
    {
        var m = MakeMat(name, color, null);
        // URP Lit → transparent
        m.SetFloatIfExists("_Surface", 1f);
        m.SetFloatIfExists("_Blend", 0f);
        m.SetFloatIfExists("_ZWrite", 0f);
        m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        return m;
    }

    private static void ApplyMaterial(GameObject go, Material mat)
    {
        foreach (var r in go.GetComponentsInChildren<MeshRenderer>())
        {
            var mats = new Material[r.sharedMaterials.Length];
            for (int i = 0; i < mats.Length; i++) mats[i] = mat;
            r.sharedMaterials = mats;
        }
    }

    /// <summary>Ploughed rows: light ridges and dark furrows, 4 per tile, with grain.</summary>
    private static Texture2D MakeFurrowTexture()
    {
        const int W = 64;
        var tex = new Texture2D(W, W, TextureFormat.RGBA32, true)
        {
            name = "Farm_Furrows",
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear,
        };
        var rng = new System.Random(1234);
        var px = new Color[W * W];
        for (int y = 0; y < W; y++)
        for (int x = 0; x < W; x++)
        {
            // 4 rows across the texture (= across one tile, uv 0..1)
            float row = Mathf.Sin(x / (float)W * Mathf.PI * 2f * 4f) * 0.5f + 0.5f;
            float grain = (float)rng.NextDouble() * 0.14f;
            float v = Mathf.Lerp(0.62f, 1.08f, row) - grain;
            px[y * W + x] = new Color(v, v, v, 1f);
        }
        tex.SetPixels(px);
        tex.Apply(true);
        return tex;
    }
}

internal static class FarmMaterialExt
{
    public static void SetFloatIfExists(this Material m, string prop, float v)
    {
        if (m != null && m.HasProperty(prop)) m.SetFloat(prop, v);
    }
}
