// Scripts/Blocks/Pipes/PipeNetwork.cs
//
// A connected run of pipes of one kind, plus the endpoints hanging off it.
//
// Generic on purpose: fluid pipes and item pipes are two separate networks that
// never mix (a fluid line must not be able to feed a chest), but "find the
// connected component, find what it touches, move things along it" is one
// algorithm. The subclass supplies only what gets moved and the rule for which
// way it goes.
//
// Like Multiblock, a network is NOT networked over the wire: it is a pure
// function of the construct's cell map, which every peer already has. Only the
// CONTENTS of the endpoints ever sync, through their own managers.
using System.Collections.Generic;
using UnityEngine;

public abstract class PipeNetwork
{
    /// <summary>Every live network of every kind. Walked by the validation tick.</summary>
    public static readonly List<PipeNetwork> All = new();

    public Construct construct;

    /// <summary>Which pipe kind this is. Pipes only join a network of their own key.</summary>
    public string key;

    /// <summary>Every pipe in this connected run.</summary>
    public readonly List<PipeBlock> pipes = new();

    /// <summary>
    /// Units moved per second through this network. The SLOWEST pipe in the run
    /// sets the pace — a network is a chain, and pretending otherwise would make
    /// a single cheap pipe spliced into a good line cost nothing.
    /// </summary>
    public float Throughput
    {
        get
        {
            float min = float.MaxValue;
            foreach (var p in pipes)
                if (p != null) min = Mathf.Min(min, p.throughput);
            return min == float.MaxValue ? 0f : min;
        }
    }

    /// <summary>Re-scans the cells around every pipe for things worth talking to.</summary>
    public abstract void CollectEndpoints();

    public virtual void OnFormed() => CollectEndpoints();
    public virtual void OnDisbanded() { }

    /// <summary>Server-only. Moves whatever this network carries.</summary>
    public abstract void ServerTick(float dt);

    /// <summary>True when every pipe still exists and still belongs to this construct.</summary>
    public bool IsIntact()
    {
        if (construct == null || pipes.Count == 0) return false;

        foreach (var p in pipes)
        {
            if (p == null) return false;
            if (p.network != this) return false;
            if (p.construct != construct) return false;
        }
        return true;
    }

    /// <summary>
    /// Every distinct block adjacent to this run that matches <typeparamref name="T"/>.
    /// Deduplicated, because a big tank commonly touches the same run in several
    /// places and must not be drained or filled once per contact.
    /// </summary>
    protected void GatherNeighbours<T>(List<T> into) where T : class
    {
        into.Clear();
        if (construct == null) return;

        foreach (PipeBlock pipe in pipes)
        {
            if (pipe == null) continue;

            foreach (Vector3Int dir in Construct.CellDirs)
            {
                if (!pipe.ConnectsTo(dir)) continue;   // directional pipes only reach along their axis
                BaseBlock n = construct.BlockAt(pipe.cell + dir);
                if (n is not T match) continue;
                if (n is PipeBlock) continue;
                if (!into.Contains(match)) into.Add(match);
            }
        }
    }

    public override string ToString() => $"{key} network, {pipes.Count} pipes";
}
