// Scripts/Blocks/Multiblock/MultiblockBlock.cs
//
// A block that merges with its identical neighbours into one bigger unit.
//
// Extends VehiclePart rather than BaseBlock for two reasons: a fluid tank must
// be wireable to an engine with the Connector tool (it is what replaced the
// fuel container), and VehiclePart is what keeps a block's own collider alive
// instead of folding it into the construct's merged boxes — which a tank needs
// so "F on this tank" resolves to the tank and not to the chassis.
//
// A group's members that are NOT the controller hide their own visuals: the
// controller draws one shell for the whole box. They keep their colliders, so
// the box is still solid and still clickable everywhere.
using UnityEngine;

public abstract class MultiblockBlock : VehiclePart
{
    /// <summary>
    /// Blocks merge only with blocks reporting the same key. Two different tank
    /// tiers, or a tank and a vault, sit flush against each other and stay
    /// separate — which is what you want, and comes free from this one string.
    /// </summary>
    public abstract string MultiblockKey { get; }

    /// <summary>
    /// Longest a merged group may be on ANY axis, in cells.
    ///
    /// One number for all three on purpose. A separate height cap makes a tank
    /// that can be built long but not equally tall, and there is no honest
    /// answer to "why did it stop growing upward but not sideways" — the rule
    /// has to be the same in every direction or it just reads as a bug.
    /// </summary>
    public virtual int MaxExtent => 8;

    /// <summary>The group this block is part of. Never null for a placed block — a lone block is a group of one.</summary>
    [System.NonSerialized] public Multiblock group;

    /// <summary>Every enabled multiblock block. Lets the resolver find blocks that lost their group.</summary>
    public static readonly System.Collections.Generic.HashSet<MultiblockBlock> Live = new();

    public bool IsController => group != null && group.Controller == this;
    public bool IsMerged => group != null && group.IsMerged;

    /// <summary>Factory for this block type's group. Called on the seed block only.</summary>
    protected abstract Multiblock CreateGroup();
    internal Multiblock NewGroupInternal() => CreateGroup();

    /// <summary>
    /// Called on every member right after a rebuild, controller first. Override
    /// to rebuild visuals — by this point <see cref="group"/>, its size and its
    /// member list are all final.
    /// </summary>
    public virtual void OnGroupChanged() { }

    /// <summary>Renderers hidden on non-controller members. Defaults to everything under the root.</summary>
    protected virtual Renderer[] GroupVisuals() => GetComponentsInChildren<Renderer>(true);

    /// <summary>Applies the "only the controller draws" rule. Call from OnGroupChanged.</summary>
    protected void ApplyVisualOwnership()
    {
        bool show = !IsMerged || IsController;
        foreach (var r in GroupVisuals())
            BlockVisuals.Set(r, transform, show);
    }

    // ── Structural hooks ──────────────────────────────────────────────────────

    public override void OnPlaced()
    {
        base.OnPlaced();
        // Marked by BLOCK, not by construct: at OnPlaced time the block may not
        // have been folded into its construct yet, and resolving the construct
        // at flush time instead of now removes that whole ordering question.
        MultiblockResolver.MarkDirty(this);
    }

    public override void OnRemoved()
    {
        // Capture the construct before base.OnRemoved() clears it, or the group
        // it was in never gets rebuilt and keeps a destroyed member forever.
        MultiblockResolver.MarkDirty(construct, MultiblockKey);
        MultiblockResolver.Detach(this);
        base.OnRemoved();
    }

    protected override void OnEnable()
    {
        base.OnEnable();
        Live.Add(this);
    }

    protected override void OnDisable()
    {
        Live.Remove(this);
        base.OnDisable();
        if (group != null)
            MultiblockResolver.MarkDirty(group.construct, MultiblockKey);
    }
}
