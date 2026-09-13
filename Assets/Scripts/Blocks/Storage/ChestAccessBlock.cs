// Scripts/Blocks/Storage/ChestAccessBlock.cs
//
// A chest with an access point: everything ChestBlock is, plus it is visible to
// an item pipe network.
//
// Mode matters more here than it does for fluids. Auto means "accept, don't
// send" — see ItemPipeNetwork for why items do not level the way fluids do. Set
// a chest to Push to make it the thing being emptied.
using UnityEngine;

public class ChestAccessBlock : ChestBlock, IItemPipeEndpoint
{
    public enum AccessMode
    {
        /// <summary>Accepts deliveries, never sends. The default, and what most chests should be.</summary>
        Auto,
        /// <summary>Sends its contents out into the network. This is the chest being emptied.</summary>
        Push,
        /// <summary>Accepts deliveries only — same as Auto today, kept explicit so intent is readable.</summary>
        Pull,
        /// <summary>Cut off from the network entirely.</summary>
        Closed,
    }

    [Header("Access point")]
    public AccessMode mode = AccessMode.Auto;

    [Tooltip("Items per second this access point will move.")]
    [Min(0.5f)] public float itemsPerSecond = 8f;

    public override string ContainerName => "Chest (access point)";

    public IItemContainer ItemEndpoint => this;
    public bool ItemCanGive => mode == AccessMode.Push;
    public bool ItemCanTake => mode is AccessMode.Auto or AccessMode.Pull;
    public float ItemThroughput => itemsPerSecond;
}
