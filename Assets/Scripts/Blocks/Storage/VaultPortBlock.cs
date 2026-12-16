// Scripts/Blocks/Storage/VaultPortBlock.cs
//
// The Vault Hatch: a small block you stick onto ANY face of a storage vault. It
// links to the vault it touches and puts a standard Item Port on its far side,
// so an item pipe can reach the vault from wherever is convenient.
//
// Since 2026-12-12 it is no longer a cell OF the vault. When it was, it had to
// be part of the vault's rectangular box, so a hatch stuck onto the side of a
// finished 2x2x2 vault made a box of nine and the vault split apart. Now it is
// an add-on, like a lamp on a wall: the vault keeps its shape, and the hatch
// simply speaks for whichever vault block is behind it.
//
// Which vault: the block directly behind the hatch (its local -Z) if that is a
// vault block, otherwise the first vault block touching it. The port is on the
// face opposite that vault, so you never have to rotate a hatch to plumb it.
//
// The CLASS keeps its old name on purpose. Renaming a MonoBehaviour means
// renaming its file, which means a new .meta and a new GUID, which means every
// prefab referencing it loses its component. Not worth it for a label.
using System.Collections.Generic;
using UnityEngine;

public class VaultPortBlock : VehiclePart, IItemPipeEndpoint, IItemPortFaces, IMultiblockFiller
{
    [Header("Hatch")]
    public ChestAccessBlock.AccessMode mode = ChestAccessBlock.AccessMode.Auto;

    [Tooltip("Items per second this hatch will move.")]
    [Min(0.5f)] public float itemsPerSecond = 12f;

    [Tooltip("Unused since the hatch became an add-on; kept so old prefabs keep their reference.")]
    public Transform alwaysVisible;

    /// <summary>
    /// Items a save recorded in the hatch itself, from when a hatch was a vault
    /// cell with slots of its own. Poured into the vault once it is linked.
    /// </summary>
    [System.NonSerialized] public List<ItemStack> legacyStacks;

    /// <summary>The vault block this hatch is stuck to, or null.</summary>
    public StorageVaultBlock AttachedBlock { get; private set; }

    /// <summary>Construct direction from the hatch to the vault block it is stuck to.</summary>
    public Vector3Int AttachDir { get; private set; }

    /// <summary>The vault this hatch speaks for.</summary>
    public StorageVaultGroup Vault => AttachedBlock != null ? AttachedBlock.Vault : null;

    // ── IItemPipeEndpoint ─────────────────────────────────────────────────────

    public IItemContainer ItemEndpoint => Vault;

    // Auto accepts but does not send — see ItemPipeNetwork for why items do not
    // level the way fluids do.
    public bool ItemCanGive => mode == ChestAccessBlock.AccessMode.Push;
    public bool ItemCanTake => mode is ChestAccessBlock.AccessMode.Auto
                                    or ChestAccessBlock.AccessMode.Pull;
    public float ItemThroughput => itemsPerSecond;

    /// <summary>The port is on the face opposite the vault — and only once there is a vault.</summary>
    public bool HasItemPortToward(Vector3Int constructDir) =>
        AttachedBlock != null && constructDir == -AttachDir;

    /// <summary>
    /// A hatch may fill a hole in a vault's box — that is where hatches sat in
    /// saves from before it was an add-on, and it keeps those vaults whole.
    /// </summary>
    public bool FillsFor(string key) => key == StorageVaultBlock.Key;

    /// <summary>True while this hatch is filling a hole in a vault's box.</summary>
    public bool InVaultBox
    {
        get
        {
            foreach (var g in Multiblock.All)
                if (g != null && g.construct == construct && g.key == StorageVaultBlock.Key && g.fillers.Contains(cell))
                    return true;
            return false;
        }
    }

    public override bool HasConnectionPoint => false;
    public override bool CanConnectTo(VehiclePart other) => false;

    // ── Linking ───────────────────────────────────────────────────────────────

    private float nextCheck;
    private bool linkedOnce;

    public override void OnPlaced()
    {
        base.OnPlaced();
        if (construct != null) MultiblockResolver.MarkDirty(construct, StorageVaultBlock.Key);
        Relink(force: true);
    }

    public override void OnRemoved()
    {
        PipeResolver.MarkEndpointsDirty(construct);
        if (construct != null) MultiblockResolver.MarkDirty(construct, StorageVaultBlock.Key);
        base.OnRemoved();
    }

    private StorageVaultBlock FindVault(out Vector3Int dir)
    {
        dir = Vector3Int.zero;
        if (construct == null) return null;

        Vector3Int back = ItemPortArt.ConstructDir(this, Vector3.back);
        if (construct.BlockAt(cell + back) is StorageVaultBlock behind) { dir = back; return behind; }

        foreach (Vector3Int d in Construct.CellDirs)
            if (construct.BlockAt(cell + d) is StorageVaultBlock v) { dir = d; return v; }
        return null;
    }

    private bool shownInBox;

    private void Relink(bool force)
    {
        StorageVaultBlock v = FindVault(out Vector3Int dir);
        bool inBox = InVaultBox;
        if (!force && v == AttachedBlock && dir == AttachDir && linkedOnce && inBox == shownInBox) return;

        AttachedBlock = v;
        AttachDir = dir;
        linkedOnce = true;
        if (inBox != shownInBox && housing != null) { Destroy(housing); housing = null; }
        shownInBox = inBox;

        RebuildArt();
        PipeResolver.MarkEndpointsDirty(construct);
    }

    private void LateUpdate()
    {
        if (Time.time >= nextCheck)
        {
            nextCheck = Time.time + 0.25f;
            Relink(force: false);
            PourLegacyStacks();
        }

        if (port != null && shownMode != mode)
        {
            shownMode = mode;
            ItemPortArt.SetMode(port, mode);
        }
    }

    private void PourLegacyStacks()
    {
        if (legacyStacks == null || !FishNet.InstanceFinder.IsServerStarted) return;
        StorageVaultGroup vault = Vault;
        if (vault == null) return;

        for (int i = legacyStacks.Count - 1; i >= 0; i--)
        {
            ItemStack s = legacyStacks[i];
            if (s?.item == null || s.amount <= 0) { legacyStacks.RemoveAt(i); continue; }
            s.amount = vault.Add(s.item, s.amount);
            if (s.amount <= 0) legacyStacks.RemoveAt(i);
        }
        if (legacyStacks.Count == 0) legacyStacks = null;
        vault.NotifyChanged();
    }

    // ── Look ──────────────────────────────────────────────────────────────────
    //
    // A small vault-panelled housing (the same tiles, edges and corners as the
    // vault itself, at 0.9 scale so it reads as fitted ON rather than part of
    // the box) and the standard Item Port on its outward face.

    private GameObject housing;
    private GameObject port;
    private ChestAccessBlock.AccessMode shownMode = (ChestAccessBlock.AccessMode)(-1);

    private void RebuildArt()
    {
        if (FarmArt.Get(ItemPortArt.Model) == null) return;   // keep the prefab's boxes

        foreach (Transform t in transform)
        {
            if (t.name.StartsWith("~")) continue;
            foreach (var r in t.GetComponentsInChildren<Renderer>(true)) BlockVisuals.Hide(r, transform);
        }

        if (housing == null)
        {
            housing = new GameObject("~HatchHousing");
            housing.layer = gameObject.layer;
            housing.transform.SetParent(transform, false);
            // Axis-aligned in the construct, like the vault shell.
            housing.transform.localRotation = Quaternion.Inverse(transform.localRotation);
            // Full size when it stands in for a vault cell, so its panels line up.
            housing.transform.localScale = Vector3.one * (shownInBox ? 1f : 0.9f);
            StorageVaultBlock.BuildLook(housing.transform, Vector3Int.one, gameObject.layer);
        }

        if (port != null) Destroy(port);
        Vector3 outward = AttachedBlock != null
            ? Quaternion.Inverse(transform.localRotation) * (Vector3)(-AttachDir)
            : Vector3.forward;
        // In a vault box the tiles reach the cell boundary, so the port stands
        // just proud of them instead of sinking into the panel.
        port = ItemPortArt.Spawn(transform, outward, 1f, shownInBox ? outward * 0.035f : Vector3.zero);
        shownMode = (ChestAccessBlock.AccessMode)(-1);
    }
}
