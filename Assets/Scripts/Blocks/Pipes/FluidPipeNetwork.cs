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

    public override void CollectEndpoints() => GatherNeighbours(endpoints);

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
