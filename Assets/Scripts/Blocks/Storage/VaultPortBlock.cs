// Scripts/Blocks/Storage/VaultPortBlock.cs
//
// A storage vault block with a hatch: the vault's access point, and the only
// part of a vault an item pipe can reach.
//
// Exactly the relationship FluidPortBlock has with FluidTankBlock — same merge
// key, merges into the box, contributes its own slots, and is simply the panel
// with a connector on it.
using UnityEngine;

public class VaultPortBlock : StorageVaultBlock, IItemPipeEndpoint
{
    [Header("Access point")]
    public ChestAccessBlock.AccessMode mode = ChestAccessBlock.AccessMode.Auto;

    [Tooltip("Items per second this port will move.")]
    [Min(0.5f)] public float itemsPerSecond = 12f;

    /// <summary>The vault this port speaks for: the merged box it is part of.</summary>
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
