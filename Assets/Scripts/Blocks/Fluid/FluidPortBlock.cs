// Scripts/Blocks/Fluid/FluidPortBlock.cs
//
// The access port: a fluid tank block with a nozzle on one face.
//
// It IS a tank block — same merge key, so it merges into the box like any other
// panel and adds its own capacity. That is the whole design. A port that was a
// separate block bolted to the outside needed a "which tank am I serving?"
// lookup, could be ambiguous between two tanks, and looked like a lump stuck on
// the side. As a tank block it is simply the wall panel that has a connector on
// it, which is also how it reads to a player.
//
// A port is the ONLY part of a tank that a pipe network or a docking clamp can
// reach. A bare tank wall is not an endpoint — that is what makes putting a port
// on a tank a decision rather than a formality.
using UnityEngine;

public class FluidPortBlock : FluidTankBlock, IFluidPipeEndpoint
{
    public enum PortMode
    {
        /// <summary>Whichever side is fuller pushes to the other. Parking an empty tanker at a full depot fills it.</summary>
        Auto,
        /// <summary>Only ever sends fluid out of this tank.</summary>
        Push,
        /// <summary>Only ever draws fluid into this tank.</summary>
        Pull,
        /// <summary>Valve shut.</summary>
        Closed,
    }

    [Header("Port")]
    public PortMode mode = PortMode.Auto;

    [Tooltip("Units per second this port moves, whether over a pipe or a dock.")]
    [Min(1f)] public float transferRate = 400f;

    [Tooltip("How far away a wired partner port may be and still be pulled into a dock.")]
    [Min(1f)] public float dockRange = 12f;

    [Tooltip("Gap left between the two port faces when docked (m). Small, but not zero — " +
             "zero means the two colliders rest exactly touching and PhysX spends every " +
             "step pushing them apart against the joint.")]
    [Min(0f)] public float dockGap = 0.05f;

    /// <summary>
    /// The tank this port speaks for: the merged box it is part of. No search,
    /// no ambiguity — being a tank block is what removed that whole question.
    /// </summary>
    public FluidTankGroup ServedTank => Tank;

    // ── Geometry ──────────────────────────────────────────────────────────────

    /// <summary>Outward direction of the nozzle. The block's own forward.</summary>
    public Vector3 Outward => transform.forward;

    /// <summary>Where the nozzle face sits — half a cell out from the block centre.</summary>
    public Vector3 NozzleTip => transform.position + Outward * (GridSnap.GridSize * 0.5f);

    // ── Wiring ────────────────────────────────────────────────────────────────

    // Always wireable, unlike a plain tank block (which only offers a connection
    // point when it happens to be the group's controller). A port you cannot
    // click is a port you cannot dock.
    public override bool HasConnectionPoint => true;

    /// <summary>The port's own position — two ports on one tank must stay distinguishable.</summary>
    public override Vector3 ConnectionPoint => transform.position;

    public override bool CanConnectTo(VehiclePart other)
    {
        if (other == null || other == this) return false;

        if (other is EngineBlock || other is FluidPumpBlock || other is DieselGeneratorBlock) return true;

        // Port ↔ port is the docking link, and it is the ONE wire that is meant
        // to cross between two separate creations.
        return other is FluidPortBlock;
    }

    /// <summary>
    /// True when these two parts are ports on different creations — the one case
    /// VehicleManager lets through despite the usual same-creation rule.
    /// </summary>
    public static bool IsDockPair(VehiclePart a, VehiclePart b)
    {
        if (a is not FluidPortBlock pa || b is not FluidPortBlock pb) return false;
        if (pa == pb) return false;
        return !SameCreation(pa, pb);
    }

    /// <summary>
    /// The partner port this one docks with. A port on ANOTHER creation always
    /// wins: a wire to a port on your own machine is internal plumbing, and
    /// picking that one would leave the dock link silently doing nothing.
    /// </summary>
    public FluidPortBlock Partner
    {
        get
        {
            FluidPortBlock sameCreation = null;

            foreach (var c in connections)
            {
                if (c is not FluidPortBlock p || p == this) continue;
                if (!SameCreation(this, p)) return p;
                sameCreation ??= p;
            }

            return sameCreation;
        }
    }

    // ── Pipe endpoint ─────────────────────────────────────────────────────────

    public IFluidContainer FluidEndpoint => Tank;
    public bool PipeCanGive => mode is PortMode.Auto or PortMode.Push;
    public bool PipeCanTake => mode is PortMode.Auto or PortMode.Pull;
    public float PipeThroughput => transferRate;

    // ── Lifecycle ─────────────────────────────────────────────────────────────

    public override void OnRemoved()
    {
        FluidDock.DropAllInvolving(this);
        base.OnRemoved();
    }

    protected override void OnDisable()
    {
        base.OnDisable();
        FluidDock.DropAllInvolving(this);
    }

    // ── Server tick: docking ──────────────────────────────────────────────────

    void FixedUpdate()
    {
        if (!IsServer) return;

        FluidPortBlock partner = Partner;
        if (partner == null) { FluidDock.DropAllInvolving(this); return; }

        // Only one side of the pair drives the dock, or both would fight over
        // the same rigidbody every step. Lowest entity id wins — arbitrary, but
        // stable and the same answer from either side.
        if (GetEntityId() > partner.GetEntityId()) return;

        FluidDock.ServerUpdate(this, partner, Time.fixedDeltaTime);
    }

    /// <summary>Which way fluid should flow between these two ports right now.</summary>
    public static int FlowDirection(FluidPortBlock a, FluidPortBlock b)
    {
        if (a == null || b == null) return 0;
        if (a.mode == PortMode.Closed || b.mode == PortMode.Closed) return 0;

        // Explicit modes win over the automatic rule.
        if (a.mode == PortMode.Push && b.mode != PortMode.Push) return +1;
        if (b.mode == PortMode.Push && a.mode != PortMode.Push) return -1;
        if (a.mode == PortMode.Pull && b.mode != PortMode.Pull) return -1;
        if (b.mode == PortMode.Pull && a.mode != PortMode.Pull) return +1;

        FluidTankGroup ta = a.ServedTank, tb = b.ServedTank;
        if (ta == null || tb == null || ta == tb) return 0;

        // Auto: the fuller side pours into the emptier one, with a deadband so a
        // pair that has levelled out stops instead of dribbling back and forth.
        float fa = ta.Fill01(), fb = tb.Fill01();
        if (fa - fb > 0.02f) return +1;
        if (fb - fa > 0.02f) return -1;
        return 0;
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.3f, 0.9f, 1f, 0.8f);
        Gizmos.DrawLine(transform.position, NozzleTip);
        Gizmos.DrawWireSphere(NozzleTip, 0.1f);
    }
}
