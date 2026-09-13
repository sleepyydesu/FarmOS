// Scripts/Blocks/Fluid/FluidPumpBlock.cs
//
// The vacuum pump. One block for every fluid: it finds the nearest source it
// can reach, draws from it, and pushes into whichever tank it serves. What
// comes out is decided entirely by the source, so the same pump on a river
// gives water and on a deposit gives oil, and a new fluid needs no new pump.
//
// This replaces WaterPumpBlock and OilPumpBlock, which were empty stubs.
//
// Destination is resolved three ways, in order: a Connector wire, a fluid pipe
// network it is plugged into, or simply the tank it is bolted against. So "put a
// pump on the side of your tank", "run a pipe to the tank across the base" and
// "wire it up" all work, and none of them is the one true way.
//
// ORIENTATION IS IRRELEVANT to a pump. It looks for sources in a sphere and
// pushes into whatever it is connected to, so it can be placed on a wall, a
// ceiling or upside down under a raft and behave identically. Nothing here reads
// transform.forward — that is deliberate, not an oversight.
using UnityEngine;

public class FluidPumpBlock : VehiclePart, IFluidPipeEndpoint
{
    [Header("Pump")]
    [Tooltip("Units per second drawn at full running speed.")]
    [Min(1f)] public float pumpRate = 60f;

    [Tooltip("How far the pump will reach for a source. A source with a bigger " +
             "reach of its own wins — a river is reachable from its bank.")]
    [Min(1f)] public float reach = 12f;

    [Tooltip("Restrict this pump to one fluid. Leave null to draw whatever the nearest source has.")]
    public FluidDefinition onlyFluid;

    [Header("Open water")]
    [Tooltip("Fluid produced when the pump itself is below the world water line. " +
             "Set to your Water asset; leave null to disable open-water pumping.")]
    public FluidDefinition ambientWaterFluid;

    [Header("State")]
    public bool running = true;

    /// <summary>What the pump did last tick, for the F-menu and for debugging a dry pump.</summary>
    public string Status { get; private set; } = "idle";

    // ── Destination ───────────────────────────────────────────────────────────

    private FluidTankGroup cachedTank;
    private float tankCacheExpiry;

    public FluidTankGroup Destination
    {
        get
        {
            if (Time.time < tankCacheExpiry && cachedTank != null && cachedTank.construct != null)
                return cachedTank;

            tankCacheExpiry = Time.time + 0.5f;
            cachedTank = ResolveDestination();
            return cachedTank;
        }
    }

    private FluidTankGroup ResolveDestination()
    {
        foreach (var c in connections)
            if (c is FluidTankBlock t && t.Tank != null) return t.Tank;

        if (construct == null) return null;

        foreach (Vector3Int dir in Construct.CellDirs)
        {
            BaseBlock n = construct.BlockAt(cell + dir);
            if (n is FluidTankBlock tank && tank.Tank != null) return tank.Tank;
        }
        return null;
    }

    public override bool CanConnectTo(VehiclePart other) =>
        base.CanConnectTo(other) && other is FluidTankBlock;   // ports are tank blocks

    // ── Pipe endpoint ─────────────────────────────────────────────────────────
    //
    // A pump only ever GIVES. It is a source: letting a pipe push fluid back
    // into a pump would mean the network could use it as a bucket, and there is
    // nowhere for that fluid to go.

    public IFluidContainer FluidEndpoint => pipeBuffer;
    public bool PipeCanGive => running;
    public bool PipeCanTake => false;
    public float PipeThroughput => pumpRate;

    /// <summary>
    /// A small internal reservoir the pipe network draws from. Without it a pump
    /// has nothing to offer a pipe — it draws straight into a destination tank,
    /// and a network has no tank to look at.
    /// </summary>
    private readonly PumpBuffer pipeBuffer = new();

    private class PumpBuffer : IFluidContainer
    {
        public FluidDefinition Fluid { get; private set; }
        public float Amount { get; private set; }
        public float Capacity => 500f;

        public bool Accepts(FluidDefinition fluid) =>
            fluid != null && (Fluid == null || Fluid == fluid);

        public float Insert(FluidDefinition fluid, float amount, bool simulate)
        {
            if (!Accepts(fluid) || amount <= 0f) return 0f;
            float accepted = Mathf.Min(amount, Capacity - Amount);
            if (!simulate && accepted > 0f) { Fluid = fluid; Amount += accepted; }
            return accepted;
        }

        public float Extract(FluidDefinition fluid, float amount, bool simulate)
        {
            if (Fluid == null || amount <= 0f) return 0f;
            if (fluid != null && fluid != Fluid) return 0f;

            float taken = Mathf.Min(Amount, amount);
            if (!simulate)
            {
                Amount -= taken;
                if (Amount <= 0.0001f) { Amount = 0f; Fluid = null; }
            }
            return taken;
        }
    }

    // ── Server tick ───────────────────────────────────────────────────────────

    void FixedUpdate()
    {
        if (!IsServer) return;
        if (!running) { Status = "off"; return; }

        // A wired or adjacent tank takes priority; otherwise fill the buffer a
        // pipe network can draw from. Either way the pump is a source and never
        // a destination.
        IFluidContainer dest = (IFluidContainer)Destination ?? pipeBuffer;
        if (dest == null) { Status = "no tank"; return; }

        float budget = pumpRate * Time.fixedDeltaTime;

        // A registered source first — rivers, puddles, oil deposits.
        IFluidSource source = FluidSourceRegistry.Nearest(transform.position, reach, onlyFluid);
        if (source != null)
        {
            FluidDefinition fluid = source.SourceFluid;

            // Ask the tank what it can take BEFORE drawing, or a full tank
            // quietly consumes a finite deposit one tick at a time.
            float room = dest.Insert(fluid, budget, simulate: true);
            if (room <= 0.0001f) { Status = "tank full"; return; }

            float drawn = source.DrawFluid(room);
            if (drawn > 0.0001f)
            {
                dest.Insert(fluid, drawn, simulate: false);
                Status = $"pumping {fluid.fluidName}";
                return;
            }
        }

        // Otherwise: standing in open water.
        if (ambientWaterFluid != null && IsInOpenWater())
        {
            float room = dest.Insert(ambientWaterFluid, budget, simulate: true);
            if (room <= 0.0001f) { Status = "tank full"; return; }

            dest.Insert(ambientWaterFluid, room, simulate: false);
            Status = "pumping water";
            return;
        }

        Status = "no source";
    }

    /// <summary>True when the pump block itself is under the world water line.</summary>
    private bool IsInOpenWater()
    {
        var tm = TerrainManager.Instance;
        if (tm == null || tm.terrainSettings == null) return false;
        return transform.position.y < tm.terrainSettings.waterLevel;
    }

    public override void OnPlaced()
    {
        base.OnPlaced();
        PipeResolver.MarkEndpointsDirty(construct);
    }

    public override void OnRemoved()
    {
        PipeResolver.MarkEndpointsDirty(construct);
        base.OnRemoved();
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.3f, 0.8f, 1f, 0.25f);
        Gizmos.DrawWireSphere(transform.position, reach);
    }
}
