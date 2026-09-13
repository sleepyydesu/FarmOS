// Scripts/Blocks/Storage/ChestAccessBlock.cs
//
// A chest with hatches on its sides: everything ChestBlock is, plus it is visible
// to an item pipe network.
//
// The hatches are on all four sides on purpose, the way Scrap Mechanic's large
// chest is: a container you have to rotate to plumb is a container you will
// rotate wrong, and the whole point of the access variant is that it is the one
// you can just put a pipe against.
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

    [Header("Hatches")]
    public AccessMode mode = AccessMode.Auto;

    [Tooltip("Items per second these hatches will move.")]
    [Min(0.5f)] public float itemsPerSecond = 8f;

    public override string ContainerName => "Hatch Chest";

    /// <summary>
    /// The PAIR, when this chest is half of one. A pipe plugged into either half
    /// of a large chest reaches all of it — anything else would make which end
    /// you happened to plug into a hidden rule.
    /// </summary>
    public IItemContainer ItemEndpoint => Container;

    public bool ItemCanGive => mode == AccessMode.Push;
    public bool ItemCanTake => mode is AccessMode.Auto or AccessMode.Pull;
    public float ItemThroughput => itemsPerSecond;
}
