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
// LOOK: a stretch of glass vacuum pipe with a suction head on the front (see
// BuildLook). The suction funnel faces local +Z, the pipe end faces -Z — only
// visually; the behaviour below does not depend on it.
//
// ORIENTATION IS IRRELEVANT to a pump. It looks for sources in a sphere and
// pushes into whatever it is connected to, so it can be placed on a wall, a
// ceiling or upside down under a raft and behave identically. Nothing here reads
// transform.forward — that is deliberate, not an oversight.
using UnityEngine;

public class FluidPumpBlock : VehiclePart, IFluidPipeEndpoint, IPowerUser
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

    [Header("Power")]
    [Tooltip("Watts it needs while pumping. With less, it pumps slower.")]
    [Min(0f)] public float watts = 10f;

    public PowerLink Power { get; } = new();
    public float WantedWatts => hasWork ? watts : 0f;

    /// <summary>Server: there is something to pump and somewhere to put it.</summary>
    private bool hasWork;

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
        base.CanConnectTo(other) && (other is FluidTankBlock || other is IPowerNode);   // ports are tank blocks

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
        hasWork = false;
        if (!running) { Status = "off"; return; }

        // A wired or adjacent tank takes priority; otherwise fill the buffer a
        // pipe network can draw from. Either way the pump is a source and never
        // a destination.
        IFluidContainer dest = (IFluidContainer)Destination ?? pipeBuffer;
        if (dest == null) { Status = "no tank"; return; }

        // Room is asked for at full speed; how much is drawn depends on the power.
        float budget = pumpRate * Time.fixedDeltaTime;
        float speed = this.Speed();

        // A registered source first — rivers, puddles, oil deposits.
        IFluidSource source = FluidSourceRegistry.Nearest(transform.position, reach, onlyFluid);
        if (source != null)
        {
            FluidDefinition fluid = source.SourceFluid;

            // Ask the tank what it can take BEFORE drawing, or a full tank
            // quietly consumes a finite deposit one tick at a time.
            float room = dest.Insert(fluid, budget, simulate: true);
            if (room <= 0.0001f) { Status = "tank full"; return; }

            hasWork = true;
            if (speed <= 0.01f) { Status = "no power"; return; }

            float drawn = source.DrawFluid(Mathf.Min(room, budget * speed));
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

            hasWork = true;
            if (speed <= 0.01f) { Status = "no power"; return; }

            dest.Insert(ambientWaterFluid, Mathf.Min(room, budget * speed), simulate: false);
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
        BuildLook();
        PipeResolver.MarkEndpointsDirty(construct);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Look — a stretch of vacuum pipe with a suction head on the front
    // ══════════════════════════════════════════════════════════════════════════
    //
    // Resources/FarmArt/VacuumPump (Blender): orange pipe flange at the back,
    // pump drum with a cyan band, motor on top, square suction funnel at the
    // front (local +Z) with a grille and a spinning "Impeller" child.
    // The glass tube from the drum to the back flange is drawn here, the same
    // procedural glass as the vacuum pipe (FBX alpha import is unreliable), with
    // a fluid core and bubbles running toward the back while it pumps.
    //
    // Purely visual and computed on every peer: "pumping" = running and a
    // source in reach (or standing in open water) — Status is server-only.

    private Transform impeller;
    private GameObject core;
    private Material coreMat;
    private readonly System.Collections.Generic.List<Transform> pumpBubbles = new();
    private readonly System.Collections.Generic.List<Material> glowMats = new();
    private bool shownPumping;
    private FluidDefinition shownFluid;
    private float nextLookCheck;

    const float TubeFront = -0.03f, TubeBack = -0.5f, TubeWidth = 0.28f;

    private void BuildLook()
    {
        if (transform.Find("~PumpArt") != null) return;

        GameObject art = FarmArt.Spawn("VacuumPump", transform, transform.position, transform.rotation,
                                       Vector3.one, gameObject.layer);
        if (art == null) return;   // no Blender art: keep the prefab placeholder

        // Hide the prefab's own visuals (placeholder boxes and the baked ~Art).
        foreach (var r in GetComponentsInChildren<Renderer>(true))
            if (!r.transform.IsChildOf(art.transform)) BlockVisuals.Hide(r, transform);
        art.name = "~PumpArt";

        foreach (Transform t in art.GetComponentsInChildren<Transform>(true))
            if (t.name == "Impeller") { impeller = t; break; }

        // Glow material instances (cyan band, motor strip).
        foreach (var r in art.GetComponentsInChildren<Renderer>(true))
        {
            Material[] ms = r.materials;
            foreach (Material m in ms)
                if (m != null && m.name.StartsWith("PumpGlow")) glowMats.Add(m);
        }

        float len = TubeFront - TubeBack;
        Vector3 mid = new(0f, 0f, (TubeFront + TubeBack) * 0.5f);

        GameObject glass = LocalBox("~Glass", transform, mid, new Vector3(TubeWidth, TubeWidth, len),
                                    FluidMaterials.Glass(new Color(0.70f, 0.84f, 0.92f, 0.28f)));
        glass.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        coreMat = FluidMaterials.NewFluid();
        core = LocalBox("~Core", transform, mid, new Vector3(TubeWidth * 0.55f, TubeWidth * 0.55f, len), coreMat);
        core.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        core.SetActive(false);

        Material bubbleMat = FluidMaterials.Opaque(new Color(0.9f, 0.97f, 1f));
        for (int i = 0; i < 3; i++)
        {
            GameObject b = LocalBox("~Bubble", transform, mid, Vector3.one * TubeWidth * 0.45f, bubbleMat);
            b.SetActive(false);
            pumpBubbles.Add(b.transform);
        }
        SetGlow(false);
    }

    private static GameObject LocalBox(string name, Transform parent, Vector3 localPos, Vector3 size, Material mat)
    {
        GameObject g = GameObject.CreatePrimitive(PrimitiveType.Cube);
        g.name = name;
        Object.Destroy(g.GetComponent<Collider>());
        g.transform.SetParent(parent, false);
        g.transform.localPosition = localPos;
        g.transform.localRotation = Quaternion.identity;
        g.transform.localScale = size;
        g.layer = parent.gameObject.layer;
        g.GetComponent<Renderer>().sharedMaterial = mat;
        return g;
    }

    private void SetGlow(bool on)
    {
        Color c = new Color(0.25f, 0.9f, 1f);
        foreach (Material m in glowMats)
        {
            if (m == null) continue;
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", on ? c * 2.2f : c * 0.25f);
        }
    }

    private FluidDefinition VisualFluid()
    {
        if (!running || this.Speed() <= 0.01f) return null;
        if (pipeBuffer.Fluid != null) return pipeBuffer.Fluid;
        IFluidSource src = FluidSourceRegistry.Nearest(transform.position, reach, onlyFluid);
        if (src != null) return src.SourceFluid;
        return ambientWaterFluid != null && IsInOpenWater() ? ambientWaterFluid : null;
    }

    private void LateUpdate()
    {
        if (core == null) return;

        if (Time.time >= nextLookCheck)
        {
            nextLookCheck = Time.time + 0.5f;
            FluidDefinition fluid = VisualFluid();
            bool pumping = fluid != null;
            if (pumping != shownPumping || fluid != shownFluid)
            {
                shownPumping = pumping;
                shownFluid = fluid;
                // SetActive, not .enabled: FishNet switches renderers back on for the host.
                core.SetActive(pumping);
                foreach (Transform b in pumpBubbles) if (b != null) b.gameObject.SetActive(pumping);
                if (pumping) FluidMaterials.TintFluid(coreMat, fluid);
                SetGlow(pumping);
            }
        }

        if (!shownPumping) return;

        if (impeller != null) impeller.Rotate(0f, 0f, 900f * this.Speed() * Time.deltaTime, Space.Self);

        // Bubbles run from the drum out the back toward the pipe.
        float len = TubeFront - TubeBack;
        for (int i = 0; i < pumpBubbles.Count; i++)
        {
            Transform b = pumpBubbles[i];
            if (b == null) continue;
            float t = Mathf.Repeat(Time.time * 1.8f / len + i / (float)pumpBubbles.Count, 1f);
            b.localPosition = new Vector3(0f, 0f, Mathf.Lerp(TubeFront, TubeBack, t));
        }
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
