// Scripts/Blocks/Storage/VaultPortBlock.cs
//
// A storage vault block with a hatch: the vault's access point, and the only
// part of a vault an item pipe can reach.
//
// Exactly the relationship FluidPortBlock (the Fluid Valve) has with
// FluidTankBlock — same merge key, merges into the box, contributes its own
// slots, and is simply the panel with a connector on it.
//
// ── ON THE NAME ───────────────────────────────────────────────────────────────
//
// This is the "Vault Hatch" everywhere a player can see it, and the fluid one is
// the "Fluid Valve". "Access Port" described neither: on a tank the thing is a
// valve you open, on a vault it is a hatch things come out of, and one flat
// technical word for both taught you nothing about either.
//
// The CLASS keeps its old name on purpose. Renaming a MonoBehaviour means
// renaming its file, which means a new .meta and a new GUID, which means every
// prefab referencing it loses its component. Not worth it for a label.
using UnityEngine;

public class VaultPortBlock : StorageVaultBlock, IItemPipeEndpoint
{
    [Header("Hatch")]
    public ChestAccessBlock.AccessMode mode = ChestAccessBlock.AccessMode.Auto;

    [Tooltip("Items per second this hatch will move.")]
    [Min(0.5f)] public float itemsPerSecond = 12f;

    /// <summary>The vault this hatch speaks for: the merged box it is part of.</summary>
    public IItemContainer ItemEndpoint => Vault;

    // Auto accepts but does not send — see ItemPipeNetwork for why items do not
    // level the way fluids do.
    public bool ItemCanGive => mode == ChestAccessBlock.AccessMode.Push;
    public bool ItemCanTake => mode is ChestAccessBlock.AccessMode.Auto
                                    or ChestAccessBlock.AccessMode.Pull;
    public float ItemThroughput => itemsPerSecond;

    /// <summary>Outward direction of the hatch. The block's own forward.</summary>
    public Vector3 Outward => transform.forward;
}
