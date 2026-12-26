// Scripts/Building/Headroom.cs
//
// Blocks taller than their cell (the Wind Turbine's tower). Such a block still
// fills ONE cell of its construct, so mass, saving, splitting and wiring treat it
// like any other; the cells its tower stands in are only kept clear for building:
//   • nothing can be placed in a standing tower,
//   • a tall block needs free cells above it.
//
// Checked when a player places something, never when a world loads: a block that
// was already above a turbine in an old save stays.
using System.Collections.Generic;
using UnityEngine;

public static class Headroom
{
    private static readonly List<BaseBlock> tall = new();

    public static void Add(BaseBlock b) { if (!tall.Contains(b)) tall.Add(b); }
    public static void Remove(BaseBlock b) => tall.Remove(b);

    /// <summary>The block whose tower stands in this spot, or null.</summary>
    public static BaseBlock At(Vector3 world)
    {
        foreach (BaseBlock b in tall)
        {
            if (b == null || b.construct == null) continue;   // null construct = a placement ghost
            Vector3 p = b.transform.InverseTransformPoint(world) / GridSnap.GridSize;
            if (Mathf.Abs(p.x) < 0.5f && Mathf.Abs(p.z) < 0.5f && p.y > 0.5f && p.y < b.CellsAbove + 0.5f) return b;
        }
        return null;
    }

    /// <summary>Whether this block fits here: not in a tower, and with room for its own.</summary>
    public static bool Fits(GameObject prefab, Vector3 world, Quaternion rotation)
    {
        if (At(world) != null) return false;
        BaseBlock proto = prefab != null ? prefab.GetComponent<BaseBlock>() : null;
        if (proto == null || proto.CellsAbove == 0 || BlockPlacer.Instance == null) return true;

        for (int i = 1; i <= proto.CellsAbove; i++)
        {
            Vector3 above = world + rotation * Vector3.up * (i * GridSnap.GridSize);
            if (BlockPlacer.Instance.GetBlockAt(above) != null || At(above) != null) return false;
        }
        return true;
    }
}
