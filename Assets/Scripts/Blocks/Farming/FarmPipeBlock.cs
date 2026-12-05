// Scripts/Blocks/Farming/FarmPipeBlock.cs
//
// Irrigation pipe: the same square glass tube as the vacuum pipe (water visible
// inside, bubbles running the way the water flows), but laid ON THE GROUND and
// with NO flanges between irrigation pieces — a run reads as one continuous
// tube.
//
// WHERE THE WATER COMES FROM: it is on the SAME pipe network as the Fluid
// Vacuum Pipe, so it joins
//   • a Fluid Vacuum Pipe (run vacuum pipe from the tank, irrigation pipe
//     across the field), or
//   • a tank's Fluid Port / a pump directly.
// Vacuum pipe and ports sit at the middle of their block; irrigation pipe sits
// on the ground. Where they meet, the irrigation piece draws a clean ELBOW —
// along the ground, a fitting, straight up, a fitting, then level into the
// neighbour with a teal flange — instead of a slanted tube.
// Sprinklers still only run off an Irrigation Valve, never off vacuum pipe.
//
//   • DIRECTIONAL: runs along its local X (R to change, or it turns itself to
//     join a pipe it's placed next to) and joins only along it, or where
//     another piece's axis points into it (corners, T-junctions).
//   • Follows the TERRAIN: the tube runs at hose height above the ground at the
//     centre and at each edge, so neighbouring pieces meet at the same point.
//   • Collision is a thin TRIGGER along the pipe: you walk over it, can still
//     aim at it, and aiming at the ground beside it builds beside it.
using System.Collections.Generic;
using UnityEngine;

public class FarmPipeBlock : FluidPipeBlock
{
    /// <summary>Legacy name; irrigation now shares the fluid pipe network.</summary>
    public new const string Key = "IrrigationPipe";

    [Tooltip("Height of the tube centre above the ground (m). Soil beds are ~0.08 tall.")]
    public float hoseHeight = 0.13f;

    // Same network as vacuum pipe: they join each other.
    public override string PipeKey => FluidPipeBlock.Key;

    /// <summary>Own (trigger) collider instead of the construct's merged box.</summary>
    public override bool MergesCollider => false;

    protected override string FlangeModel => "IrrigationFlange";
    protected override float Width => 0.2f;
    protected override float FlangeScale => 0.78f;

    /// <summary>
    /// Ground under a point, or null when the ground is far from this cell
    /// (a pipe genuinely up on a structure stops hugging the ground).
    /// </summary>
    public static float? GroundNear(Vector3 cellCenter, Vector3 at)
    {
        float g = FarmGrid.GroundHeight(at.x, at.z);
        float bottom = cellCenter.y - GridSnap.GridSize * 0.5f;
        if (g < bottom - 4f || g > bottom + 5f) return null;
        return g;
    }

    /// <summary>Where the pipe runs through a cell's centre.</summary>
    public Vector3 HubFor(Vector3 cellCenter)
    {
        float? gc = GroundNear(cellCenter, cellCenter);
        float y = gc.HasValue ? gc.Value + hoseHeight : cellCenter.y - GridSnap.GridSize * 0.5f + hoseHeight;
        return new Vector3(cellCenter.x, y, cellCenter.z);
    }

    /// <summary>
    /// Where the tube meets the cell edge in a horizontal direction: on the
    /// ground toward another irrigation piece (or nothing), level with the hub
    /// toward a port or pump.
    /// </summary>
    public Vector3 EdgeFor(Vector3 cellCenter, Vector3 dirWorld, bool onGround)
    {
        Vector3 edge = cellCenter + dirWorld * GridSnap.GridSize * 0.5f;
        float hubY = HubFor(cellCenter).y;
        if (!onGround) return new Vector3(edge.x, hubY, edge.z);
        float? ge = GroundNear(cellCenter, edge);
        return new Vector3(edge.x, ge.HasValue ? ge.Value + hoseHeight : hubY, edge.z);
    }

    protected override Vector3 CenterPoint() => HubFor(transform.position);

    protected override Vector3 EdgePoint(Vector3Int d)
    {
        Vector3 c = transform.position;
        if (d.y != 0) return new Vector3(c.x, c.y + d.y * GridSnap.GridSize * 0.5f, c.z);
        return EdgeFor(c, WorldDir(d), true);
    }

    /// <summary>Lies on the ground toward irrigation pipe; elbows up to anything else.</summary>
    private bool MeetsHighNeighbour(Vector3Int d)
    {
        if (d.y != 0 || !ConnectsTo(d)) return false;
        return Neighbour(d) is not FarmPipeBlock;   // vacuum pipe, port or pump: centred in its cell
    }

    protected override void ArmPoints(Vector3Int d, Vector3 center, List<Vector3> into)
    {
        into.Add(center);
        if (!MeetsHighNeighbour(d)) { into.Add(EdgePoint(d)); return; }

        Vector3 c = transform.position;               // the neighbour's pipe runs through this height
        Vector3 dirW = WorldDir(d);
        float half = GridSnap.GridSize * 0.5f;
        if (Mathf.Abs(c.y - center.y) < 0.06f)
        {
            into.Add(new Vector3(c.x + dirW.x * half, center.y, c.z + dirW.z * half));
            return;
        }
        // Along the ground, up, then level into the neighbour.
        float bendAt = half - Width * 0.9f;
        Vector3 low  = new(c.x + dirW.x * bendAt, center.y, c.z + dirW.z * bendAt);
        Vector3 high = new(low.x, c.y, low.z);
        into.Add(low);
        into.Add(high);
        into.Add(new Vector3(c.x + dirW.x * half, c.y, c.z + dirW.z * half));
    }

    /// <summary>No flanges between irrigation pieces; one at an open end, a port or a vacuum pipe.</summary>
    protected override bool FlangeAt(Vector3Int d) => !(ConnectsTo(d) && Neighbour(d) is FarmPipeBlock);

    protected override void AfterBuild(Vector3 center)
    {
        // Thin trigger along the pipe (local X is its axis).
        var box = GetComponent<BoxCollider>();
        if (box == null) return;
        box.isTrigger = true;
        box.enabled = true;
        box.center = transform.InverseTransformPoint(center);
        box.size = new Vector3(GridSnap.GridSize, 0.26f, 0.26f);
    }

    // ── Placement ghost (called on the prefab) ────────────────────────────────
    public override void BuildGhost(Transform parent, Vector3 cellCenter, Vector3 axis, Material mat)
    {
        Vector3 hub = HubFor(cellCenter);
        bool vertical = Mathf.Abs(axis.y) > 0.9f;
        for (int s = -1; s <= 1; s += 2)
        {
            Vector3 end = vertical ? new Vector3(cellCenter.x, cellCenter.y + s * 0.5f, cellCenter.z)
                                   : EdgeFor(cellCenter, axis * s, true);
            Vector3 seg = end - hub;
            float len = seg.magnitude;
            if (len < 0.01f) continue;
            Quaternion rot = Quaternion.LookRotation(seg / len, vertical ? Vector3.forward : Vector3.up);
            GhostBox(parent, hub + seg * 0.5f, rot, new Vector3(Width, Width, len), mat);
        }
        GhostHub(parent, hub, mat);
    }

    /// <summary>Extra ghost geometry at the hub (valve body). Plain pipe has none.</summary>
    protected virtual void GhostHub(Transform parent, Vector3 hub, Material mat) { }
}
