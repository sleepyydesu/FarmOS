// Scripts/Fluids/IFluidSource.cs
//
// Somewhere in the world a pump can draw a fluid from: a river, a puddle, an
// oil deposit, and whatever gets added later. Sources register themselves in a
// static list rather than being discovered with a physics query — the same
// reason the building rework replaced its OverlapSpheres with dictionaries.
// There are a few dozen sources in a world, so a linear scan over the list is
// faster than one OverlapSphere and costs nothing to keep correct.
using System.Collections.Generic;
using UnityEngine;

public interface IFluidSource
{
    /// <summary>What comes out. Null means this source is not usable right now.</summary>
    FluidDefinition SourceFluid { get; }

    /// <summary>Nothing left. A depleted finite source stays in the list so tools can show it as spent.</summary>
    bool IsDepleted { get; }

    /// <summary>How far a pump may be and still reach this source.</summary>
    float ReachRadius { get; }

    Vector3 SourcePosition { get; }

    /// <summary>Take up to <paramref name="amount"/> units. Returns what was actually drawn.</summary>
    float DrawFluid(float amount);
}

public static class FluidSourceRegistry
{
    public static readonly List<IFluidSource> All = new();

    public static void Register(IFluidSource s)
    {
        if (s != null && !All.Contains(s)) All.Add(s);
    }

    public static void Unregister(IFluidSource s)
    {
        if (s != null) All.Remove(s);
    }

    /// <summary>
    /// Nearest usable source to <paramref name="position"/> that is within both
    /// the pump's reach and the source's own. Returns null when there is nothing
    /// to draw from.
    /// </summary>
    public static IFluidSource Nearest(Vector3 position, float pumpReach,
                                       FluidDefinition only = null)
    {
        IFluidSource best = null;
        float bestSqr = float.MaxValue;

        for (int i = All.Count - 1; i >= 0; i--)
        {
            IFluidSource s = All[i];
            if (s == null) { All.RemoveAt(i); continue; }
            if (s.IsDepleted) continue;

            FluidDefinition f = s.SourceFluid;
            if (f == null) continue;
            if (only != null && f != only) continue;

            float reach = Mathf.Max(pumpReach, s.ReachRadius);
            float sqr = (s.SourcePosition - position).sqrMagnitude;
            if (sqr > reach * reach) continue;

            if (sqr < bestSqr) { bestSqr = sqr; best = s; }
        }

        return best;
    }
}
