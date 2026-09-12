// Scripts/Building/ConstructRegistry.cs
//
// The world-grid index for STATIC constructs.
//
// Static constructs are axis-aligned with the world (a base you build on the
// ground never rotates), so their cells map one-to-one onto world grid cells.
// That lets every "is this cell free?", "what am I about to build against?"
// and "which construct do I join?" question be a single dictionary lookup
// instead of the Physics.OverlapSphere the old system fired for every face of
// every block, every placement.
//
// Dynamic constructs are NOT in here — they move and rotate, so their cells
// only mean anything in their own local frame. Queries against those go
// through the construct you are actually aiming at (Construct.WorldToCell).
using System.Collections.Generic;
using UnityEngine;

public static class ConstructRegistry
{
    private static readonly Dictionary<Vector3Int, BaseBlock> worldCells = new();

    /// <summary>Every block currently indexed on the world grid.</summary>
    public static int Count => worldCells.Count;

    public static void Clear() => worldCells.Clear();

    // ── Index maintenance (called by Construct via BaseBlock) ─────────────────

    public static void Register(BaseBlock block)
    {
        if (block == null || !block.OccupiesGridCell) return;
        if (block.construct == null || !block.construct.IsStatic) return;

        worldCells[WorldCellOf(block)] = block;
    }

    public static void Unregister(BaseBlock block)
    {
        if (block == null) return;

        Vector3Int cell = WorldCellOf(block);
        if (worldCells.TryGetValue(cell, out BaseBlock at) && at == block)
            worldCells.Remove(cell);
    }

    /// <summary>Re-indexes every block of a construct after it changed static/dynamic.</summary>
    public static void Resync(Construct construct)
    {
        if (construct == null) return;

        foreach (var block in construct.Blocks)
        {
            if (block == null) continue;

            if (construct.IsStatic) Register(block);
            else Unregister(block);
        }
    }

    private static Vector3Int WorldCellOf(BaseBlock block)
        => GridSnap.WorldToGrid(block.transform.position);

    // ── Queries ───────────────────────────────────────────────────────────────

    /// <summary>The static block occupying a world cell, or null.</summary>
    public static BaseBlock BlockAt(Vector3Int worldCell)
        => worldCells.TryGetValue(worldCell, out BaseBlock b) && b != null ? b : null;

    public static BaseBlock BlockAt(Vector3 worldPos)
        => BlockAt(GridSnap.WorldToGrid(worldPos));

    public static bool IsOccupied(Vector3Int worldCell) => BlockAt(worldCell) != null;

    /// <summary>
    /// Distinct static constructs adjacent to a world cell. Placement uses this
    /// to decide which construct a new block joins, and whether two separate
    /// bases have just been bridged into one.
    /// </summary>
    public static void NeighbourConstructs(Vector3Int worldCell, List<Construct> into)
    {
        into.Clear();

        foreach (var dir in Construct.CellDirs)
        {
            BaseBlock b = BlockAt(worldCell + dir);
            if (b?.construct == null) continue;
            if (!into.Contains(b.construct)) into.Add(b.construct);
        }
    }

    /// <summary>Drops entries whose block was destroyed without unregistering.</summary>
    public static void Prune()
    {
        var dead = new List<Vector3Int>();

        foreach (var kv in worldCells)
            if (kv.Value == null) dead.Add(kv.Key);

        foreach (var cell in dead) worldCells.Remove(cell);
    }
}
