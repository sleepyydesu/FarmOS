// Scripts/Blocks/Storage/StorageVaultBlock.cs
//
// One cell of a storage vault: the item-side fluid tank. Place them against each
// other and they merge into one container, up to 8 on every axis.
//
// The look (since 2026-12-12): every outer cell face is a slate-blue steel tile
// — riveted inset panel on the sides, plain ribbed plate on top and bottom —
// with light steel beams on the box's twelve edges and caps on its corners
// (Resources/FarmArt/VaultTile, VaultTilePanel, VaultEdge, VaultCorner). A
// merged vault is visibly N tiles across, so its size is countable.
//
// The Vault Hatch (VaultPortBlock) is NOT a vault cell: it is an add-on stuck
// onto any face, so it never changes the box's shape.
using System.Collections.Generic;
using UnityEngine;

public class StorageVaultBlock : MultiblockBlock
{
    public const string Key = "StorageVault";

    [Header("Capacity")]
    [Tooltip("Item slots this single block contributes. A merged vault's slot count is the sum.")]
    [Min(1)] public int slotsPerBlock = 6;

    [Header("Merging")]
    [Tooltip("Longest a merged vault may be on any axis, in blocks. Same number for " +
             "width, depth and height.")]
    [Min(1)] public int maxVaultExtent = 8;

    [Header("Shell look")]
    [Range(0.02f, 0.3f)] public float frameThickness = 0.08f;

    [Tooltip("The recessed panel in the middle of each cell face.")]
    public Color shellColor = new(0.30f, 0.32f, 0.35f);

    [Tooltip("The raised frame around every panel, and the edge beams.")]
    public Color trimColor = new(0.52f, 0.54f, 0.58f);

    [Tooltip("Bolt heads at the corners of each panel. Set alpha to 0 to skip them.")]
    public Color boltColor = new(0.68f, 0.70f, 0.74f);

    [Tooltip("Child object whose renderers survive the merge — a port's hatch.")]
    public Transform alwaysVisible;

    // ── Storage (server-authoritative; clients get a snapshot when they open it) ──

    [System.NonSerialized] private ItemStack[] localSlots;

    public int SlotsPerBlock => Mathf.Max(1, slotsPerBlock);

    public ItemStack GetLocalSlot(int i)
    {
        EnsureSlots();
        return i >= 0 && i < localSlots.Length ? localSlots[i] : null;
    }

    public void SetLocalSlot(int i, ItemStack stack)
    {
        EnsureSlots();
        if (i < 0 || i >= localSlots.Length) return;
        localSlots[i] = (stack == null || stack.item == null || stack.amount <= 0) ? null : stack;
    }

    private void EnsureSlots()
    {
        if (localSlots != null && localSlots.Length == SlotsPerBlock) return;

        var old = localSlots;
        localSlots = new ItemStack[SlotsPerBlock];
        if (old != null)
            for (int i = 0; i < old.Length && i < localSlots.Length; i++)
                localSlots[i] = old[i];
    }

    // ── Multiblock plumbing ───────────────────────────────────────────────────

    public override string MultiblockKey => Key;
    public override int MaxExtent => Mathf.Max(1, maxVaultExtent);

    protected override Multiblock CreateGroup() => new StorageVaultGroup();

    /// <summary>The merged vault this block belongs to.</summary>
    public StorageVaultGroup Vault => group as StorageVaultGroup;

    // Only the controller offers a connector dot — a 100-block vault must not be
    // 100 markers stacked in one place.
    public override bool HasConnectionPoint => false;
    public override bool CanConnectTo(VehiclePart other) => false;

    public override void OnGroupChanged()
    {
        // The prefab's own 1x1 look is always replaced by the generated shell —
        // one code path for every size, so a lone block and a merged vault are
        // the same object visually.
        foreach (var r in GroupVisuals())
            BlockVisuals.Hide(r, transform);

        if (IsController) RefreshShell();
        else ClearShell();
    }

    protected override Renderer[] GroupVisuals()
    {
        var list = new List<Renderer>();
        foreach (var r in GetComponentsInChildren<Renderer>(true))
        {
            if (r == null) continue;
            if (shellRoot != null && r.transform.IsChildOf(shellRoot)) continue;
            if (alwaysVisible != null && r.transform.IsChildOf(alwaysVisible)) continue;
            list.Add(r);
        }
        return list.ToArray();
    }

    public override void OnPlaced()
    {
        base.OnPlaced();
        PipeResolver.MarkEndpointsDirty(construct);
    }

    public override void OnRemoved()
    {
        PipeResolver.MarkEndpointsDirty(construct);
        base.OnRemoved();
    }

    private void OnDestroy() => ClearShell();

    // ══════════════════════════════════════════════════════════════════════════
    //  Procedural shell
    // ══════════════════════════════════════════════════════════════════════════
    //
    // Same construction as the fluid tank, minus the glass: a solid body with
    // corner posts and a trim band, counter-rotated into the construct's frame
    // because the box is axis-aligned there and the controller block may have
    // been placed rotated.

    private Transform shellRoot;
    private Vector3Int builtSize = Vector3Int.zero;

    public void ClearShell()
    {
        if (shellRoot == null) return;
        if (Application.isPlaying) Destroy(shellRoot.gameObject);
        else DestroyImmediate(shellRoot.gameObject);
        shellRoot = null;
        builtSize = Vector3Int.zero;
    }

    public void RefreshShell()
    {
        StorageVaultGroup g = Vault;
        if (g == null || g.Controller != this) { ClearShell(); return; }

        if (shellRoot == null || builtSize != g.size) BuildShell(g);
    }

    private void BuildShell(StorageVaultGroup g)
    {
        ClearShell();
        builtSize = g.size;

        float cell = GridSnap.GridSize;
        Vector3 box = (Vector3)g.size * cell;
        float t = Mathf.Clamp(frameThickness, 0.02f, 0.3f) * cell;

        var root = new GameObject("~VaultShell");
        shellRoot = root.transform;
        shellRoot.SetParent(transform, false);
        root.layer = gameObject.layer;

        Quaternion inv = Quaternion.Inverse(transform.localRotation);
        shellRoot.localPosition = inv * (((Vector3)g.size - Vector3.one) * 0.5f * cell);
        shellRoot.localRotation = inv;

        if (HasTileArt)
        {
            // Faces of a hatch filling a hole in the box are left open: the hatch
            // draws its own panel and port there.
            var skip = new HashSet<Vector3Int>();
            foreach (var f in g.fillers) skip.Add(f - g.min);
            BuildLook(shellRoot, g.size, gameObject.layer, skip);
            return;
        }

        Material panel = FluidMaterials.Opaque(shellColor);
        Material trim  = FluidMaterials.Opaque(trimColor);

        // ── Body ─────────────────────────────────────────────────────────────
        // Inset, so every beam laid over it reads as PROUD of the surface rather
        // than flush with it. Without the inset the frame and the panel are the
        // same plane and the whole thing looks painted on.
        AddBox("Body", Vector3.zero, box - Vector3.one * (t * 0.6f), panel);

        // ── Edge frame ───────────────────────────────────────────────────────
        // All twelve edges of the box. This is the outline that makes a vault
        // read as a strongbox instead of a crate: the panels are clearly set
        // INTO something.
        float ex = box.x, ey = box.y, ez = box.z;

        for (int sx = -1; sx <= 1; sx += 2)
            for (int sz = -1; sz <= 1; sz += 2)
                AddBox($"EdgeY{sx}{sz}",
                       new Vector3(sx * (ex * 0.5f - t * 0.5f), 0f, sz * (ez * 0.5f - t * 0.5f)),
                       new Vector3(t, ey, t), trim);

        for (int sy = -1; sy <= 1; sy += 2)
            for (int sz = -1; sz <= 1; sz += 2)
                AddBox($"EdgeX{sy}{sz}",
                       new Vector3(0f, sy * (ey * 0.5f - t * 0.5f), sz * (ez * 0.5f - t * 0.5f)),
                       new Vector3(ex, t, t), trim);

        for (int sy = -1; sy <= 1; sy += 2)
            for (int sx = -1; sx <= 1; sx += 2)
                AddBox($"EdgeZ{sy}{sx}",
                       new Vector3(sx * (ex * 0.5f - t * 0.5f), sy * (ey * 0.5f - t * 0.5f), 0f),
                       new Vector3(t, t, ez), trim);

        // ── Panel seams ──────────────────────────────────────────────────────
        // A raised divider on every internal cell boundary, on the faces that
        // boundary actually shows on. This is what makes the size of a merged
        // vault countable — a 2x3 vault is visibly six panels, not one big face.
        float seam = t * 0.6f;
        float lift = 0.004f;   // clear of the body so it never z-fights

        for (int x = 1; x < g.size.x; x++)
        {
            float px = -ex * 0.5f + x * cell;
            AddBox($"SeamXN{x}", new Vector3(px, 0f, ez * 0.5f - seam * 0.35f + lift),
                   new Vector3(seam, ey - t * 2f, seam * 0.7f), trim);
            AddBox($"SeamXS{x}", new Vector3(px, 0f, -ez * 0.5f + seam * 0.35f - lift),
                   new Vector3(seam, ey - t * 2f, seam * 0.7f), trim);
            AddBox($"SeamXT{x}", new Vector3(px, ey * 0.5f - seam * 0.35f + lift, 0f),
                   new Vector3(seam, seam * 0.7f, ez - t * 2f), trim);
        }

        for (int z = 1; z < g.size.z; z++)
        {
            float pz = -ez * 0.5f + z * cell;
            AddBox($"SeamZE{z}", new Vector3(ex * 0.5f - seam * 0.35f + lift, 0f, pz),
                   new Vector3(seam * 0.7f, ey - t * 2f, seam), trim);
            AddBox($"SeamZW{z}", new Vector3(-ex * 0.5f + seam * 0.35f - lift, 0f, pz),
                   new Vector3(seam * 0.7f, ey - t * 2f, seam), trim);
            AddBox($"SeamZT{z}", new Vector3(0f, ey * 0.5f - seam * 0.35f + lift, pz),
                   new Vector3(ex - t * 2f, seam * 0.7f, seam), trim);
        }

        for (int y = 1; y < g.size.y; y++)
        {
            float py = -ey * 0.5f + y * cell;
            AddBox($"SeamYN{y}", new Vector3(0f, py, ez * 0.5f - seam * 0.35f + lift),
                   new Vector3(ex - t * 2f, seam, seam * 0.7f), trim);
            AddBox($"SeamYS{y}", new Vector3(0f, py, -ez * 0.5f + seam * 0.35f - lift),
                   new Vector3(ex - t * 2f, seam, seam * 0.7f), trim);
            AddBox($"SeamYE{y}", new Vector3(ex * 0.5f - seam * 0.35f + lift, py, 0f),
                   new Vector3(seam * 0.7f, seam, ez - t * 2f), trim);
            AddBox($"SeamYW{y}", new Vector3(-ex * 0.5f + seam * 0.35f - lift, py, 0f),
                   new Vector3(seam * 0.7f, seam, ez - t * 2f), trim);
        }

        // ── Bolts ────────────────────────────────────────────────────────────
        // Only without the Blender art; with it, the tiles carry the rivets.
        if (boltColor.a > 0.01f) AddBolts(box, t);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Tiled look (Blender art)
    // ══════════════════════════════════════════════════════════════════════════

    public static bool HasTileArt => FarmArt.Get("VaultTile") != null && FarmArt.Get("VaultEdge") != null;

    /// <summary>
    /// Builds the vault look for a box of <paramref name="size"/> cells under
    /// <paramref name="root"/>, which must sit at the box centre, axis-aligned.
    /// Shared with the Vault Hatch's housing.
    /// </summary>
    public static void BuildLook(Transform root, Vector3Int size, int layer, HashSet<Vector3Int> skipCells = null)
    {
        float cell = GridSnap.GridSize;
        Vector3 box = (Vector3)size * cell;
        Vector3 half = box * 0.5f;

        // Tiles: one per outer cell face. Sides get the riveted panel, top and
        // bottom the plain ribbed plate — the way the reference block reads.
        foreach (Vector3Int n in Construct.CellDirs)
        {
            bool vertical = n.y == 0;
            string model = vertical ? "VaultTilePanel" : "VaultTile";
            Vector3 up = vertical ? Vector3.up : Vector3.forward;
            Quaternion rot = Quaternion.LookRotation(n, up);

            // The two in-plane axes of this face.
            Vector3Int a = n.x != 0 ? new Vector3Int(0, 0, 1) : new Vector3Int(1, 0, 0);
            Vector3Int b = n.y != 0 ? new Vector3Int(0, 0, 1) : new Vector3Int(0, 1, 0);
            int na = Mathf.Max(1, a.x * size.x + a.y * size.y + a.z * size.z);
            int nb = Mathf.Max(1, b.x * size.x + b.y * size.y + b.z * size.z);
            float faceDist = Mathf.Abs(Vector3.Dot((Vector3)n, half));

            for (int i = 0; i < na; i++)
                for (int j = 0; j < nb; j++)
                {
                    if (skipCells != null && skipCells.Count > 0)
                    {
                        Vector3Int along = new(Mathf.Abs(n.x), Mathf.Abs(n.y), Mathf.Abs(n.z));
                        int edge = n.x + n.y + n.z > 0 ? (along.x * (size.x - 1) + along.y * (size.y - 1) + along.z * (size.z - 1)) : 0;
                        Vector3Int local = along * edge + a * i + b * j;
                        if (skipCells.Contains(local)) continue;
                    }

                    Vector3 p = (Vector3)n * faceDist
                              + (Vector3)a * ((i + 0.5f) * cell - Vector3.Dot(a, half))
                              + (Vector3)b * ((j + 0.5f) * cell - Vector3.Dot(b, half));
                    LookPart(root, model, p, rot, Vector3.one, layer);
                }
        }

        // Edge beams: proud of the tiles by a hair so the two never z-fight.
        const float E = 0.05f, proud = 0.008f;
        float ox = half.x - E + proud, oy = half.y - E + proud, oz = half.z - E + proud;
        for (int sx = -1; sx <= 1; sx += 2)
            for (int sz = -1; sz <= 1; sz += 2)
                LookPart(root, "VaultEdge", new Vector3(sx * ox, 0f, sz * oz), Quaternion.identity,
                         new Vector3(1f, box.y, 1f), layer);
        for (int sy = -1; sy <= 1; sy += 2)
            for (int sz = -1; sz <= 1; sz += 2)
                LookPart(root, "VaultEdge", new Vector3(0f, sy * oy, sz * oz), Quaternion.Euler(0f, 0f, 90f),
                         new Vector3(1f, box.x, 1f), layer);
        for (int sy = -1; sy <= 1; sy += 2)
            for (int sx = -1; sx <= 1; sx += 2)
                LookPart(root, "VaultEdge", new Vector3(sx * ox, sy * oy, 0f), Quaternion.Euler(90f, 0f, 0f),
                         new Vector3(1f, box.z, 1f), layer);

        // Corner caps.
        const float C = 0.065f, cproud = 0.012f;
        for (int sx = -1; sx <= 1; sx += 2)
            for (int sy = -1; sy <= 1; sy += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    LookPart(root, "VaultCorner",
                             new Vector3(sx * (half.x - C + cproud), sy * (half.y - C + cproud), sz * (half.z - C + cproud)),
                             Quaternion.identity, Vector3.one, layer);
    }

    private static void LookPart(Transform root, string model, Vector3 localPos, Quaternion localRot, Vector3 scale, int layer)
    {
        GameObject a = FarmArt.Spawn(model, root, root.TransformPoint(localPos), root.rotation * localRot,
                                     Vector3.one, layer);
        if (a == null) return;
        // The edge beam is modelled one cell long along Y; stretch it to the box.
        a.transform.localScale = Vector3.Scale(a.transform.localScale, scale);
    }

    /// <summary>
    /// Bolt heads inset from each corner of the two largest faces.
    ///
    /// Only the front and back get them. Every face on every cell would be a few
    /// hundred extra objects on a big vault to draw dots most of which are
    /// against another block.
    /// </summary>
    private void AddBolts(Vector3 box, float t)
    {
        Material bolt = FluidMaterials.Opaque(boltColor);

        float d = t * 0.42f;
        float inset = t * 1.9f;

        for (int sz = -1; sz <= 1; sz += 2)
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                    AddBox($"Bolt{sz}{sx}{sy}",
                           new Vector3(sx * (box.x * 0.5f - inset),
                                       sy * (box.y * 0.5f - inset),
                                       sz * (box.z * 0.5f + 0.003f)),
                           new Vector3(d, d, d * 0.35f), bolt);
    }

    private void AddBox(string name, Vector3 localPos, Vector3 scale, Material mat)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;

        var col = go.GetComponent<Collider>();   // the vault blocks provide collision
        if (col != null)
        {
            if (Application.isPlaying) Destroy(col); else DestroyImmediate(col);
        }

        go.transform.SetParent(shellRoot, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = scale;
        go.layer = gameObject.layer;
        go.GetComponent<MeshRenderer>().sharedMaterial = mat;
    }
}
