// Scripts/Blocks/Fluid/FluidTankGroup.cs
//
// The merged tank. One box of FluidTankBlocks acting as a single container.
//
// STORAGE LIVES ON THE BLOCKS, NOT HERE. Each tank block owns its own little
// pool and the group is a view that sums them. That one decision makes merging
// and splitting conserve fluid for free: bridge two tanks and the new group's
// contents are simply both pools added up; break a block out and it takes only
// its own share with it. The alternative — a single pool on the group — needs a
// migration step on every rebuild, and every rebuild is a chance to duplicate
// or lose fluid.
//
// Fill order is bottom-up and drain order is top-down, so a tank is full where
// you can see it is full, and knocking the top block off a nearly-empty tower
// costs you nothing.
using System.Collections.Generic;
using UnityEngine;

public class FluidTankGroup : Multiblock, IFluidContainer
{
    // ── Contents ──────────────────────────────────────────────────────────────

    public FluidDefinition Fluid
    {
        get
        {
            foreach (var m in members)
                if (m is FluidTankBlock t && t.storedFluid != null && t.storedAmount > 0.0001f)
                    return t.storedFluid;
            return null;
        }
    }

    public float Amount
    {
        get
        {
            float total = 0f;
            foreach (var m in members)
                if (m is FluidTankBlock t) total += t.storedAmount;
            return total;
        }
    }

    public float Capacity
    {
        get
        {
            float total = 0f;
            foreach (var m in members)
                if (m is FluidTankBlock t) total += t.capacityPerBlock;
            return total;
        }
    }

    /// <summary>Kilograms of fluid currently held. Feeds the construct's mass.</summary>
    public float ContentMass
    {
        get
        {
            FluidDefinition f = Fluid;
            return f != null ? Amount * f.massPerUnit : 0f;
        }
    }

    public bool Accepts(FluidDefinition fluid)
    {
        if (fluid == null) return false;
        FluidDefinition held = Fluid;
        return held == null || held == fluid;
    }

    // ── Insert / Extract ──────────────────────────────────────────────────────

    public float Insert(FluidDefinition fluid, float amount, bool simulate)
    {
        if (amount <= 0f || !Accepts(fluid)) return 0f;

        float remaining = amount;
        float accepted = 0f;

        // members are sorted (y, x, z) — ascending y, so this fills bottom-up.
        for (int i = 0; i < members.Count && remaining > 0.0001f; i++)
        {
            if (members[i] is not FluidTankBlock t) continue;

            float room = t.capacityPerBlock - t.storedAmount;
            if (room <= 0.0001f) continue;

            float moved = Mathf.Min(room, remaining);
            remaining -= moved;
            accepted += moved;

            if (!simulate)
            {
                t.storedFluid = fluid;
                t.storedAmount += moved;
            }
        }

        if (!simulate && accepted > 0.0001f) MarkChanged();
        return accepted;
    }

    public float Extract(FluidDefinition fluid, float amount, bool simulate)
    {
        if (amount <= 0f) return 0f;

        FluidDefinition held = Fluid;
        if (held == null) return 0f;
        if (fluid != null && fluid != held) return 0f;

        float remaining = amount;
        float taken = 0f;

        // Top-down: the visible bottom of the tank stays full for as long as
        // possible, and a broken top block is usually an empty one.
        for (int i = members.Count - 1; i >= 0 && remaining > 0.0001f; i--)
        {
            if (members[i] is not FluidTankBlock t) continue;
            if (t.storedAmount <= 0.0001f) continue;

            float moved = Mathf.Min(t.storedAmount, remaining);
            remaining -= moved;
            taken += moved;

            if (!simulate)
            {
                t.storedAmount -= moved;
                if (t.storedAmount <= 0.0001f)
                {
                    t.storedAmount = 0f;
                    t.storedFluid = null;
                }
            }
        }

        if (!simulate && taken > 0.0001f) MarkChanged();
        return taken;
    }

    /// <summary>Empties the tank completely. Used by the drain option and by debug tools.</summary>
    public void Clear()
    {
        foreach (var m in members)
            if (m is FluidTankBlock t) { t.storedAmount = 0f; t.storedFluid = null; }
        MarkChanged();
    }

    // ── Glass cover ───────────────────────────────────────────────────────────

    /// <summary>
    /// True when the player has closed the panels: the tank reads as a plain
    /// metal box and the contents are hidden. Stored on every member so it
    /// survives a rebuild whichever block ends up as controller.
    /// </summary>
    public bool GlassCovered
    {
        get => Controller is FluidTankBlock t && t.glassCovered;
        set
        {
            foreach (var m in members)
                if (m is FluidTankBlock t) t.glassCovered = value;
            visualDirty = true;
        }
    }

    // ── Change tracking ───────────────────────────────────────────────────────

    private bool visualDirty = true;
    private float lastBroadcastAmount = float.MinValue;
    private string lastBroadcastFluid = "?";
    private bool lastBroadcastGlass;
    private float nextBroadcast;
    private float lastMassAmount;

    /// <summary>Contents changed — refresh the shell and (on the server) tell the clients.</summary>
    public void MarkChanged() => visualDirty = true;

    public override void OnFormed()
    {
        MigrateWiresToController();
        NormaliseMixedContents();
        visualDirty = true;
        lastBroadcastAmount = float.MinValue;   // force a resync of the new shape
        lastMassAmount = Amount;
        MarkConstructMassDirty();
    }

    public override void OnDisbanded()
    {
        if (Controller is FluidTankBlock c) c.ClearShell();
    }

    /// <summary>
    /// Moves every Connector wire onto the controller block.
    ///
    /// Only the controller offers a connection point, so without this a wire
    /// made to a block that later stops being the controller becomes
    /// unclickable — visible, still working, impossible to cut. Both the server
    /// and every client run this over the same group and pick the same
    /// controller, so the wiring graph stays identical everywhere without a
    /// single extra byte on the wire.
    ///
    /// Wires BETWEEN blocks of this same group are simply dropped: the group is
    /// one tank now, and a tank wired to itself means nothing.
    /// </summary>
    private void MigrateWiresToController()
    {
        if (Controller is not FluidTankBlock ctrl) return;

        for (int i = 0; i < members.Count; i++)
        {
            if (members[i] is not FluidTankBlock m || m == ctrl) continue;

            // A PORT keeps its own wires. Its wire is a dock link to one specific
            // nozzle on one specific face — moving that onto the controller would
            // aim the clamp at the wrong block, and two ports on one tank would
            // collapse into one.
            if (m is FluidPortBlock) continue;

            if (m.connections.Count == 0) continue;

            var moving = new List<VehiclePart>(m.connections);
            foreach (VehiclePart other in moving)
            {
                m.RemoveConnection(other);

                if (other == null || other == ctrl) continue;
                if (other is FluidTankBlock t && t.group == this) continue;

                ctrl.AddConnection(other);
            }
        }
    }

    /// <summary>
    /// Two tanks holding DIFFERENT fluids that get bridged into one box. The
    /// group can only hold one type, so the larger volume wins and the smaller
    /// is lost, with a warning. Reaching this takes deliberate effort (fill one
    /// tank with water, another with oil, then build a block between them) and
    /// every alternative — refusing to merge, auto-splitting, transmuting the
    /// odd one out — costs far more complexity than the case is worth.
    /// </summary>
    private void NormaliseMixedContents()
    {
        FluidDefinition dominant = null;
        float best = 0f;
        var totals = new Dictionary<FluidDefinition, float>();

        foreach (var m in members)
        {
            if (m is not FluidTankBlock t || t.storedFluid == null || t.storedAmount <= 0.0001f) continue;
            totals.TryGetValue(t.storedFluid, out float v);
            v += t.storedAmount;
            totals[t.storedFluid] = v;
            if (v > best) { best = v; dominant = t.storedFluid; }
        }

        if (totals.Count <= 1) return;

        float lost = 0f;
        foreach (var m in members)
        {
            if (m is not FluidTankBlock t || t.storedFluid == null) continue;
            if (t.storedFluid == dominant) continue;
            lost += t.storedAmount;
            t.storedAmount = 0f;
            t.storedFluid = null;
        }

        Debug.LogWarning($"[FluidTank] Merged tanks held different fluids. " +
                         $"Kept {dominant?.fluidName}, lost {lost:0} units of the rest.");
    }

    // ── Ticks ─────────────────────────────────────────────────────────────────

    public override void Tick(float dt)
    {
        if (!visualDirty) return;
        visualDirty = false;

        // `is` only checks for C# null: a tank block destroyed while leaving the
        // world still matches, and touching its transform throws.
        if (Controller is FluidTankBlock c && c != null) c.RefreshShell();
    }

    public override void ServerTick(float dt)
    {
        // Fluid is heavy: a full 3x3x8 tank of water is several tonnes, and a
        // tanker that drives the same empty and full is the tell that mass was
        // never wired up. Only nudge the construct when it has moved enough to
        // matter — RefreshMass rebuilds the inertia tensor.
        float now = Amount;
        if (Mathf.Abs(now - lastMassAmount) > Mathf.Max(25f, Capacity * 0.02f))
        {
            lastMassAmount = now;
            MarkConstructMassDirty();
        }

        if (Time.time < nextBroadcast) return;

        string fluidId = FluidRegistry.IdOf(Fluid);
        bool glass = GlassCovered;

        bool changed = fluidId != lastBroadcastFluid ||
                       glass != lastBroadcastGlass ||
                       Mathf.Abs(now - lastBroadcastAmount) > Mathf.Max(1f, Capacity * 0.01f);

        if (!changed) return;

        nextBroadcast = Time.time + 0.25f;
        lastBroadcastAmount = now;
        lastBroadcastFluid = fluidId;
        lastBroadcastGlass = glass;

        FluidManager.Instance?.ServerBroadcastTank(this);
    }

    private void MarkConstructMassDirty()
    {
        if (construct != null) construct.MarkMassDirty();
    }

    /// <summary>
    /// Client-side apply of a server snapshot. The client already knows the
    /// group's SHAPE (it ran the same resolver), so only the contents travel:
    /// one fluid id, one total, one flag, however many blocks the tank is.
    /// </summary>
    public void ApplyClientSnapshot(FluidDefinition fluid, float total, bool glass)
    {
        foreach (var m in members)
            if (m is FluidTankBlock t) { t.storedAmount = 0f; t.storedFluid = null; }

        if (fluid != null && total > 0.0001f)
            Insert(fluid, total, simulate: false);

        GlassCovered = glass;
        visualDirty = true;
    }
}
