// Scripts/Blocks/Storage/StorageVaultBlock.cs
//
// One cell of a storage vault: the item-side fluid tank. Place them against each
// other and they merge into one container, up to 8 on every axis, drawn as a
// single riveted box by the same procedural-shell approach the tank uses.
//
// VaultPortBlock subclasses this, so a port is a vault block with a hatch on it
// — the same relationship FluidPortBlock has with FluidTankBlock. That symmetry
// is not cosmetic: it is why one multiblock core serves both systems.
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
    // 100 markers stacked in one place. Ports override this (see VaultPortBlock).
    public override bool HasConnectionPoint => false;
    public override bool CanConnectTo(VehiclePart other) => false;

    public override void OnGroupChanged()
    {
        // The prefab's own 1x1 look is always replaced by the generated shell —
        // one code path for every size, so a lone block and a merged vault are
        // the same object visually.
        foreach (var r in GroupVisuals())
            if (r != null) r.enabled = false;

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
        // Four per front/back face, inside the frame. Cheap detail that sells
        // the metal, and skippable by zeroing boltColor's alpha for a clean look.
        if (boltColor.a > 0.01f) AddBolts(box, t);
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
