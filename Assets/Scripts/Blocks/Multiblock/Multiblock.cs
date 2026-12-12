// Scripts/Blocks/Multiblock/Multiblock.cs
//
// A group of identical blocks that have merged into one bigger thing — a
// Create-mod style fluid tank, and (next pass) a storage vault. Deliberately
// generic: everything about "which cells form one box" lives here, and the
// subclass only says what the box DOES.
//
// A group is always a solid axis-aligned box. That is not a limitation we
// inherited, it is the whole trick: a box has an unambiguous size, an
// unambiguous bottom-corner block to act as controller, and a shell you can
// draw by scaling six quads. An L-shaped group would need a mesh rebuild and
// would have no natural "front".
//
// Groups are NOT networked. The partition is a pure function of the construct's
// cell map, which every peer already has, so the server and every client run
// MultiblockResolver and arrive at the same groups with the same controller.
// Only the CONTENTS of a group are synced (see FluidManager).
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A block that is not part of a multiblock but may fill a hole in one's box —
/// a Vault Hatch sitting where a vault cell would be. It never starts or grows a
/// box on its own (a layer needs at least one real member), it is not a member,
/// and it contributes nothing; it just stops the box splitting around it.
/// </summary>
public interface IMultiblockFiller
{
    bool FillsFor(string key);
}

public abstract class Multiblock
{
    /// <summary>Every live group, all kinds. Walked by the validation tick.</summary>
    public static readonly List<Multiblock> All = new();

    /// <summary>The construct these cells belong to. Never spans two constructs.</summary>
    public Construct construct;

    /// <summary>Merge key — only blocks reporting the same key ever join up.</summary>
    public string key;

    /// <summary>Lowest corner of the box, in construct-local cells.</summary>
    public Vector3Int min;

    /// <summary>Box extent in cells. Always >= 1 on every axis.</summary>
    public Vector3Int size = Vector3Int.one;

    /// <summary>
    /// Members sorted by (y, x, z). The sort is what makes <see cref="Controller"/>
    /// the same block on every machine — pick it any other way and the server and
    /// the client draw the shell around different blocks.
    /// </summary>
    public readonly List<MultiblockBlock> members = new();

    /// <summary>Cells of the box held by an IMultiblockFiller instead of a member.</summary>
    public readonly List<Vector3Int> fillers = new();

    public MultiblockBlock Controller => members.Count > 0 ? members[0] : null;

    public int CellCount => size.x * size.y * size.z;
    public bool IsMerged => CellCount > 1;

    public Vector3Int Max => min + size - Vector3Int.one;

    /// <summary>Centre of the box in the construct's local space.</summary>
    public Vector3 LocalCenter =>
        ((Vector3)min + ((Vector3)size - Vector3.one) * 0.5f) * GridSnap.GridSize;

    /// <summary>Box dimensions in metres.</summary>
    public Vector3 WorldSize => (Vector3)size * GridSnap.GridSize;

    public Vector3 WorldCenter =>
        construct != null ? construct.transform.TransformPoint(LocalCenter) : LocalCenter;

    /// <summary>Called once after the group is fully populated.</summary>
    public virtual void OnFormed() { }

    /// <summary>Called before the group is thrown away (rebuild, or last block gone).</summary>
    public virtual void OnDisbanded() { }

    /// <summary>Cheap per-tick work for the controller. Server and client.</summary>
    public virtual void Tick(float dt) { }

    /// <summary>Server-only per-tick work (transfers, consumption).</summary>
    public virtual void ServerTick(float dt) { }

    public bool Contains(MultiblockBlock b) => b != null && b.group == this;

    /// <summary>True when every member still exists and still belongs to this construct.</summary>
    public bool IsIntact()
    {
        if (construct == null) return false;
        if (members.Count + fillers.Count != CellCount) return false;

        foreach (var f in fillers)
            if (construct.BlockAt(f) is not IMultiblockFiller filler || !filler.FillsFor(key)) return false;

        foreach (var m in members)
        {
            if (m == null) return false;
            if (m.group != this) return false;
            if (m.construct != construct) return false;
        }
        return true;
    }

    public override string ToString() =>
        $"{key} {size.x}x{size.y}x{size.z} @ {min} ({members.Count} blocks)";
}
