// Scripts/Blocks/Pipes/PipeResolver.cs
//
// Works out which pipes form which network.
//
// Unlike MultiblockResolver this is a plain flood fill: a pipe run is any
// connected shape, not a box. Same dirty/flush discipline though, and the same
// determinism requirement — networks are never sent over the wire, so the
// server and every client must derive identical ones from the cell map they
// already share.
using System.Collections.Generic;
using UnityEngine;

public static class PipeResolver
{
    private static readonly List<(Construct c, string key)> dirtyPairs = new();
    private static readonly List<PipeBlock> dirtyBlocks = new();

    // ── Marking ───────────────────────────────────────────────────────────────

    public static void MarkDirty(PipeBlock pipe)
    {
        if (pipe == null) return;
        if (!dirtyBlocks.Contains(pipe)) dirtyBlocks.Add(pipe);
        BlockSystemsRunner.Ensure();
    }

    public static void MarkDirty(Construct construct, string key)
    {
        if (construct == null || string.IsNullOrEmpty(key)) return;
        foreach (var p in dirtyPairs)
            if (p.c == construct && p.key == key) return;
        dirtyPairs.Add((construct, key));
        BlockSystemsRunner.Ensure();
    }

    /// <summary>
    /// Anything that changes what a pipe is willing to talk to — a tank port
    /// placed against a run, a chest removed from one — has to re-resolve the
    /// pipe kinds in that construct, not just the pipes themselves.
    /// </summary>
    public static void MarkEndpointsDirty(Construct construct)
    {
        if (construct == null) return;
        MarkDirty(construct, FluidPipeBlock.Key);
        MarkDirty(construct, ItemPipeBlock.Key);
        MarkDirty(construct, FarmPipeBlock.Key);
    }

    public static void Detach(PipeBlock pipe)
    {
        if (pipe == null || pipe.network == null) return;
        pipe.network.pipes.Remove(pipe);
        pipe.network = null;
    }

    // ── Flush ─────────────────────────────────────────────────────────────────

    private static readonly List<(Construct c, string key)> flushBuffer = new();

    public static void Flush()
    {
        if (dirtyBlocks.Count == 0 && dirtyPairs.Count == 0) return;

        flushBuffer.Clear();

        foreach (var b in dirtyBlocks)
        {
            if (b == null || b.construct == null) continue;
            AddUnique(flushBuffer, b.construct, b.PipeKey);
        }
        dirtyBlocks.Clear();

        foreach (var p in dirtyPairs)
        {
            if (p.c == null) continue;
            AddUnique(flushBuffer, p.c, p.key);
        }
        dirtyPairs.Clear();

        foreach (var (c, key) in flushBuffer)
            Rebuild(c, key);

        flushBuffer.Clear();
    }

    private static void AddUnique(List<(Construct, string)> list, Construct c, string key)
    {
        if (c == null || string.IsNullOrEmpty(key)) return;
        foreach (var e in list)
            if (e.Item1 == c && e.Item2 == key) return;
        list.Add((c, key));
    }

    /// <summary>Safety net for construct merges and splits, which move pipes between cell maps.</summary>
    public static void ValidateAll()
    {
        for (int i = PipeNetwork.All.Count - 1; i >= 0; i--)
        {
            PipeNetwork n = PipeNetwork.All[i];

            if (n == null || n.construct == null || n.pipes.Count == 0)
            {
                n?.OnDisbanded();
                PipeNetwork.All.RemoveAt(i);
                continue;
            }

            if (n.IsIntact()) continue;

            MarkDirty(n.construct, n.key);
            foreach (var p in n.pipes)
                if (p != null && p.construct != null && p.construct != n.construct)
                    MarkDirty(p.construct, n.key);
        }
    }

    // ── Rebuild ───────────────────────────────────────────────────────────────

    private static readonly Dictionary<Vector3Int, PipeBlock> cellMap = new();
    private static readonly List<Vector3Int> seeds = new();
    private static readonly HashSet<Vector3Int> visited = new();
    private static readonly Queue<Vector3Int> frontier = new();
    private static readonly List<PipeNetwork> oldNetworks = new();

    public static void Rebuild(Construct construct, string key)
    {
        if (construct == null || string.IsNullOrEmpty(key)) return;

        cellMap.Clear();
        seeds.Clear();
        visited.Clear();
        oldNetworks.Clear();

        foreach (BaseBlock b in construct.Blocks)
        {
            if (b is not PipeBlock p || p.PipeKey != key) continue;

            cellMap[p.cell] = p;
            seeds.Add(p.cell);

            if (p.network != null && !oldNetworks.Contains(p.network)) oldNetworks.Add(p.network);
        }

        foreach (var n in oldNetworks)
        {
            foreach (var p in n.pipes)
                if (p != null) p.network = null;
            n.OnDisbanded();
            n.pipes.Clear();
            PipeNetwork.All.Remove(n);
        }
        oldNetworks.Clear();

        if (cellMap.Count == 0) return;

        // Deterministic seed order, same reason as the multiblock resolver.
        seeds.Sort(CompareCells);

        foreach (Vector3Int seed in seeds)
        {
            if (visited.Contains(seed)) continue;

            PipeBlock seedPipe = cellMap[seed];
            PipeNetwork net = CreateNetwork(key);
            if (net == null) return;

            net.construct = construct;
            net.key = key;

            frontier.Clear();
            frontier.Enqueue(seed);
            visited.Add(seed);

            while (frontier.Count > 0)
            {
                Vector3Int c = frontier.Dequeue();
                PipeBlock pipe = cellMap[c];
                pipe.network = net;
                net.pipes.Add(pipe);

                foreach (Vector3Int dir in Construct.CellDirs)
                {
                    Vector3Int nc = c + dir;
                    if (visited.Contains(nc)) continue;
                    if (!cellMap.ContainsKey(nc)) continue;
                    // Directional pipes: touching isn't joining.
                    if (!pipe.ConnectsTo(dir)) continue;
                    visited.Add(nc);
                    frontier.Enqueue(nc);
                }
            }

            net.pipes.Sort((a, b) => CompareCells(a.cell, b.cell));

            PipeNetwork.All.Add(net);
            net.OnFormed();

            foreach (var p in net.pipes)
                p.OnNetworkChanged();
        }

        cellMap.Clear();
        seeds.Clear();
        visited.Clear();
    }

    private static PipeNetwork CreateNetwork(string key)
    {
        if (key == FluidPipeBlock.Key) return new FluidPipeNetwork();
        if (key == ItemPipeBlock.Key) return new ItemPipeNetwork();
        if (key == FarmPipeBlock.Key) return new FluidPipeNetwork();   // irrigation: same flow rules, own network

        Debug.LogError($"[PipeResolver] No network type registered for pipe key '{key}'.");
        return null;
    }

    private static int CompareCells(Vector3Int a, Vector3Int b)
    {
        if (a.y != b.y) return a.y.CompareTo(b.y);
        if (a.x != b.x) return a.x.CompareTo(b.x);
        return a.z.CompareTo(b.z);
    }
}
