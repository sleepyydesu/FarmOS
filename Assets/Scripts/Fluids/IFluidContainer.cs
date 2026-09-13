// Scripts/Fluids/IFluidContainer.cs
//
// The one contract every fluid holder implements — a merged tank, an engine's
// onboard tank, a future barrel item. Ports, pumps and engines are all written
// against this, never against FluidTankBlock, so a new kind of holder needs no
// changes anywhere else.
//
// SIMULATE: every mutating call takes a `simulate` flag. The transfer loop runs
// the whole chain simulated first to find the amount that both sides can agree
// on, then runs it for real. Without that, a push of 50 into a tank with room
// for 20 either loses 30 or needs the caller to know the destination's internals.
using UnityEngine;

public interface IFluidContainer
{
    /// <summary>The fluid currently held, or null when empty. One type at a time.</summary>
    FluidDefinition Fluid { get; }

    float Amount { get; }
    float Capacity { get; }

    /// <summary>Whether this container would take <paramref name="fluid"/> at all (filters, empty-only, …).</summary>
    bool Accepts(FluidDefinition fluid);

    /// <summary>Adds up to <paramref name="amount"/>. Returns how much was (or would be) accepted.</summary>
    float Insert(FluidDefinition fluid, float amount, bool simulate);

    /// <summary>
    /// Removes up to <paramref name="amount"/>. Pass null for <paramref name="fluid"/> to take
    /// whatever is in there. Returns how much was (or would be) removed.
    /// </summary>
    float Extract(FluidDefinition fluid, float amount, bool simulate);
}

public static class FluidContainerExtensions
{
    public static float Fill01(this IFluidContainer c)
        => c != null && c.Capacity > 0.0001f ? Mathf.Clamp01(c.Amount / c.Capacity) : 0f;

    public static bool IsEmpty(this IFluidContainer c) => c == null || c.Amount <= 0.0001f;
    public static float Room(this IFluidContainer c) => c == null ? 0f : Mathf.Max(0f, c.Capacity - c.Amount);

    /// <summary>
    /// Moves at most <paramref name="max"/> units from one container to another,
    /// honouring both sides' limits. Returns how much actually moved.
    ///
    /// Simulated on both sides first — a partial transfer that the destination
    /// then refuses is how fluid goes missing, and it is very hard to notice.
    /// </summary>
    public static float Transfer(IFluidContainer from, IFluidContainer to, float max,
                                 FluidDefinition only = null)
    {
        if (from == null || to == null || from == to || max <= 0f) return 0f;

        FluidDefinition fluid = only != null ? only : from.Fluid;
        if (fluid == null || !to.Accepts(fluid)) return 0f;

        float available = from.Extract(fluid, max, simulate: true);
        if (available <= 0.0001f) return 0f;

        float accepted = to.Insert(fluid, available, simulate: true);
        if (accepted <= 0.0001f) return 0f;

        float moved = from.Extract(fluid, accepted, simulate: false);
        to.Insert(fluid, moved, simulate: false);
        return moved;
    }
}
