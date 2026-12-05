// Scripts/Blocks/Pipes/FluidPipeNetwork.cs
//
// Moves fluid between the ports and pumps hanging off one run of fluid pipe.
//
// THE FLOW RULE, and why it is what it is:
//
//   * A dedicated source (Push) or a dedicated sink (Pull) always moves, because
//     the player has said which way it goes and second-guessing that is just the
//     machine disagreeing with them.
//   * Two Auto ports LEVEL: fluid runs from the fuller to the emptier with a
//     deadband. That is what a pipe full of liquid does, and it means a network
//     of tanks behaves like one big tank without anyone configuring anything.
//
// The deadband is the part that matters. Without it two tanks a hair apart trade
// fluid back and forth forever, burning a transfer every tick and making the
// levels visibly jitter.
using System.Collections.Generic;
using UnityEngine;

public class FluidPipeNetwork : PipeNetwork
{
    private readonly List<IFluidPipeEndpoint> endpoints = new();

    /// <summary>Fill difference two Auto endpoints need before fluid moves at all.</summary>
    const float LevelDeadband = 0.02f;

    public override void CollectEndpoints()
    {
        GatherNeighbours(endpoints);
        // Pipes that are ALSO endpoints (sprinkler pipes) sit inside the run
        // rather than beside it.
        foreach (PipeBlock p in pipes)
            if (p is IFluidPipeEndpoint ep && !endpoints.Contains(ep)) endpoints.Add(ep);
    }

    /// <summary>Endpoints on this run (read by pipes to draw the fluid inside).</summary>
    public IReadOnlyList<IFluidPipeEndpoint> Endpoints => endpoints;

    // ══════════════════════════════════════════════════════════════════════════
    //  Flow direction — for the visuals (every peer can compute it: it only
    //  needs the cell map and tank contents, which are synced)
    // ══════════════════════════════════════════════════════════════════════════
    //
    // Each pipe's distance (in pipes) from the nearest SOURCE — a port or pump
    // that can give and has fluid. Water in a pipe then flows from its
    // lower-distance neighbour toward its higher-distance one, i.e. away from
    // the tank and toward whatever is taking it. That replaces bubbles that ran
    // outward from the middle of every piece, which read as the flow splitting.

    private readonly Dictionary<PipeBlock, int> flowDist = new();
    private readonly Queue<PipeBlock> flowQueue = new();
    private int flowFrame = -1000;

    private static bool IsSource(IFluidPipeEndpoint ep)
    {
        if (ep == null || !ep.PipeCanGive) return false;
        IFluidContainer c = ep.FluidEndpoint;
        return c != null && c.Fluid != null && !c.IsEmpty();
    }

    private void RefreshFlow()
    {
        if (Time.frameCount - flowFrame < 10) return;
        flowFrame = Time.frameCount;
        flowDist.Clear();
        flowQueue.Clear();
        if (construct == null) return;

        foreach (PipeBlock p in pipes)
        {
            if (p == null) continue;
            foreach (Vector3Int d in Construct.CellDirs)
            {
                if (!p.ConnectsTo(d)) continue;
                BaseBlock n = construct.BlockAt(p.cell + d);
                if (n is PipeBlock || n is not IFluidPipeEndpoint ep || !IsSource(ep)) continue;
                if (!flowDist.ContainsKey(p)) { flowDist[p] = 0; flowQueue.Enqueue(p); }
            }
        }

        while (flowQueue.Count > 0)
        {
            PipeBlock p = flowQueue.Dequeue();
            int dist = flowDist[p];
            foreach (Vector3Int d in Construct.CellDirs)
            {
                if (!p.ConnectsTo(d)) continue;
                if (construct.BlockAt(p.cell + d) is PipeBlock q && q.network == this && !flowDist.ContainsKey(q))
                {
                    flowDist[q] = dist + 1;
                    flowQueue.Enqueue(q);
                }
            }
        }
    }

    /// <summary>
    /// Which way fluid moves through pipe <paramref name="p"/>: in from
    /// <paramref name="inDir"/>, out by <paramref name="outDir"/> (construct
    /// cell directions). False when nothing on the run is a source.
    /// </summary>
    public bool FlowThrough(PipeBlock p, out Vector3Int inDir, out Vector3Int outDir)
    {
        inDir = outDir = default;
        RefreshFlow();
        if (p == null || construct == null || !flowDist.TryGetValue(p, out int dist)) return false;

        bool haveIn = false, haveOut = false;
        foreach (Vector3Int d in Construct.CellDirs)
        {
            if (!p.ConnectsTo(d)) continue;
            BaseBlock n = construct.BlockAt(p.cell + d);
            if (n is PipeBlock q)
            {
                if (!flowDist.TryGetValue(q, out int qd)) continue;
                if (qd < dist && !haveIn) { inDir = d; haveIn = true; }
                else if (qd > dist && !haveOut) { outDir = d; haveOut = true; }
            }
            else if (n is IFluidPipeEndpoint ep)
            {
                if (dist == 0 && IsSource(ep) && !haveIn) { inDir = d; haveIn = true; }
                else if (!IsSource(ep) && ep.PipeCanTake && !haveOut) { outDir = d; haveOut = true; }
            }
        }
        if (!haveIn) return false;
        if (!haveOut) outDir = -inDir;   // end of the line: it just runs on to the end
        return true;
    }

    public override void ServerTick(float dt)
    {
        if (endpoints.Count < 2) return;

        float budget = Throughput * dt;
        if (budget <= 0.0001f) return;

        // Endpoints are rescanned rather than cached across frames: a tank's
        // group can be rebuilt by a single block placed anywhere on it, and a
        // stale IFluidContainer reference would quietly pump into a dead group.
        for (int i = 0; i < endpoints.Count && budget > 0.0001f; i++)
        {
            IFluidPipeEndpoint from = endpoints[i];
            if (from == null || !from.PipeCanGive) continue;

            IFluidContainer src = from.FluidEndpoint;
            if (src == null || src.IsEmpty()) continue;

            for (int j = 0; j < endpoints.Count && budget > 0.0001f; j++)
            {
                if (i == j) continue;

                IFluidPipeEndpoint to = endpoints[j];
                if (to == null || !to.PipeCanTake) continue;

                IFluidContainer dst = to.FluidEndpoint;
                if (dst == null || dst == src || dst.Room() <= 0.0001f) continue;

                // Two Auto endpoints only move fluid downhill.
                bool oneSideIsDedicated = !to.PipeCanGive || !from.PipeCanTake;
                if (!oneSideIsDedicated && src.Fill01() - dst.Fill01() <= LevelDeadband)
                    continue;

                float rate = Mathf.Min(from.PipeThroughput, to.PipeThroughput);
                float allowance = Mathf.Min(budget, rate * dt);

                float moved = FluidContainerExtensions.Transfer(src, dst, allowance);
                budget -= moved;

                if (src.IsEmpty()) break;
            }
        }
    }
}
