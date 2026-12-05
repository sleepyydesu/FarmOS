// Scripts/Blocks/Farming/IrrigationValveBlock.cs
//
// Irrigation Valve: a piece of irrigation pipe with a valve body and an OUTLET
// on top. Water always flows along the line through it.
//
// Put a Sprinkler on top of it (the sprinkler is its own item and its own
// block, placed in the cell above the valve) and the valve feeds it from the
// line. Press F on the valve to open or close the outlet:
//
//   OPEN   — the sprinkler on top gets water.
//   CLOSED — the sprinkler is shut off; the rest of the line is unaffected.
//
// To the pipe network the valve is an endpoint that only takes, and what it
// takes INTO is the sprinkler above it (FluidPipeNetwork collects pipes that
// are endpoints). No sprinkler, or closed → it takes nothing.
//
// State is server-authoritative (FarmManager.RequestToggleValve), pushed to
// every client, sent to late joiners, and saved in the block's flags.
using System.Collections.Generic;
using UnityEngine;

public class IrrigationValveBlock : FarmPipeBlock, IFluidPipeEndpoint
{
    [System.NonSerialized] public bool open = true;

    [Tooltip("Litres per second the outlet passes to the sprinkler.")]
    public float outletRate = 10f;

    /// <summary>Height of the outlet's top above the pipe centre — where a sprinkler stands.</summary>
    public const float OutletTop = 0.1f;

    // ── Endpoint: the sprinkler on top ────────────────────────────────────────
    public SprinklerBlock Sprinkler =>
        construct != null ? construct.BlockAt(cell + Vector3Int.up) as SprinklerBlock : null;

    public IFluidContainer FluidEndpoint => open ? Sprinkler : null;
    public bool PipeCanGive => false;
    public bool PipeCanTake => open && Sprinkler != null;
    public float PipeThroughput => outletRate;

    /// <summary>World point the sprinkler's foot stands on.</summary>
    public Vector3 OutletPoint => HubFor(transform.position) + Vector3.up * OutletTop;

    public override void OnPlaced()
    {
        base.OnPlaced();
        var nob = GetComponent<FishNet.Object.NetworkObject>();
        if (nob != null && FarmManager.Instance != null && FarmManager.Instance.ConsumePendingClosed(nob.ObjectId))
            SetOpen(false);
    }

    /// <summary>Set on every peer; redraws the knob.</summary>
    public void SetOpen(bool value)
    {
        if (open == value) return;
        open = value;
        ForceRefreshVisual();
    }

    protected override void DrawCenter(Vector3 hub, List<Vector3Int> dirs)
    {
        if (!IsStraight(dirs)) base.DrawCenter(hub, dirs);
        // Valve body: the Blender hub (octagonal body + red knob). Knob ALONG the
        // pipe = open, ACROSS = closed, like a real ball valve.
        Vector3 axisW = WorldDir(Axis);
        Vector3 flat = Vector3.ProjectOnPlane(axisW, Vector3.up);
        Quaternion along = Quaternion.LookRotation(flat.sqrMagnitude > 0.01f ? flat : Vector3.forward, Vector3.up);
        Quaternion knob = open ? along * Quaternion.Euler(0f, 90f, 0f) : along;

        if (FarmArt.Spawn("FarmPipeHub", VisualRoot, hub, knob, Vector3.one, gameObject.layer) == null)
        {
            WorldBox("Body", hub, Quaternion.identity, new Vector3(0.22f, 0.14f, 0.22f), FluidMaterials.Opaque(hubColor));
            WorldBox("Knob", hub + Vector3.up * 0.11f, knob, new Vector3(0.09f, 0.025f, 0.025f),
                     FluidMaterials.Opaque(new Color(0.75f, 0.15f, 0.1f)));
        }
        if (!open)
            WorldBox("ClosedBand", hub, along, new Vector3(0.26f, 0.05f, 0.05f),
                     FluidMaterials.Opaque(new Color(0.85f, 0.15f, 0.1f)));
    }

    protected override void GhostHub(Transform parent, Vector3 hub, Material mat) =>
        GhostBox(parent, hub, Quaternion.identity, new Vector3(0.22f, 0.16f, 0.22f), mat);
}
