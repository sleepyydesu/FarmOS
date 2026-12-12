// Scripts/Blocks/Multiblock/MultiblockResolver.cs
//
// Works out which blocks have merged into which boxes.
//
// THE RULE: a group is a solid axis-aligned box of same-key blocks, grown
// greedily from the lowest unassigned block, capped at MaxExtent on every axis.
// A perfect 2x3x5 stack of tanks therefore becomes exactly one 2x3x5 tank; an
// L-shape becomes the largest box it can plus the leftovers.
//
// The cap is the SAME on all three axes. A taller-than-wide limit gives you a
// tank that can be built long but not equally tall, which no player reads as a
// design rule — they read it as the game failing to merge.
//
// WHY GREEDY AND NOT "BOUNDING BOX MUST BE FULL": the strict rule refuses to
// merge anything that isn't already a perfect box, so a player who adds one
// block to the side of a finished 3x3x8 tank sees the whole thing explode back
// into 73 separate tanks. Greedy degrades instead: the box stays, the stray
// block is its own group.
//
// DETERMINISM IS LOAD-BEARING. Groups are not networked — server and clients
// each run this over a cell map they already agree on. Seeds are taken in a
// fixed (y, x, z) order and growth is tried in a fixed direction order, so
// every peer partitions identically and picks the same controller. Any change
// that makes the output depend on dictionary order, object ids or frame timing
// will desync the visuals without ever throwing an error.
using System.Collections.Generic;
using UnityEngine;

public static class MultiblockResolver
{
    // (construct, key) pairs awaiting a rebuild.
    private static readonly List<(Construct c, string key)> dirtyPairs = new();
    // Blocks whose construct isn't known yet — resolved at flush time.
    private static readonly List<MultiblockBlock> dirtyBlocks = new();

    // ── Marking ───────────────────────────────────────────────────────────────

    public static void MarkDirty(MultiblockBlock block)
    {
        if (block == null) return;
        if (!dirtyBlocks.Contains(block)) dirtyBlocks.Add(block);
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

    /// <summary>Takes a block out of its group without waiting for the rebuild.</summary>
    public static void Detach(MultiblockBlock block)
    {
        if (block == null || block.group == null) return;
        block.group.members.Remove(block);
        block.group = null;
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
            AddUnique(flushBuffer, b.construct, b.MultiblockKey);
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

    /// <summary>
    /// Re-checks every live group and queues a rebuild for any that has been
    /// invalidated behind our back. This is the safety net for CONSTRUCT edits
    /// we get no direct notification of: two constructs merging when a block
    /// bridges them, or a construct splitting when one is removed, both move
    /// blocks between cell maps without touching the blocks themselves.
    /// </summary>
    public static void ValidateAll()
    {
        for (int i = Multiblock.All.Count - 1; i >= 0; i--)
        {
            Multiblock g = Multiblock.All[i];

            if (g == null || g.construct == null || g.members.Count == 0)
            {
                // The construct it lived in is gone — almost always because it
                // was MERGED into another one (a block bridged the two). The
                // members still exist, now in the surviving construct, so they
                // must be re-grouped there. Disbanding without this left every
                // block of the tank/vault with no group and nothing drawing it,
                // until one was broken and re-placed.
                if (g != null)
                {
                    foreach (var m in g.members)
                        if (m != null && m.construct != null) MarkDirty(m.construct, g.key);
                    Disband(g);
                }
                Multiblock.All.RemoveAt(i);
                continue;
            }

            if (g.IsIntact()) continue;

            // Queue every construct this group's members have scattered into,
            // plus the one it thinks it lives in.
            MarkDirty(g.construct, g.key);
            foreach (var m in g.members)
                if (m != null && m.construct != null && m.construct != g.construct)
                    MarkDirty(m.construct, g.key);
        }

        // Last line of defence: any placed block that has ended up with no group
        // at all (whatever the route) gets one again on the next flush.
        foreach (var b in MultiblockBlock.Live)
            if (b != null && b.group == null && b.construct != null) MarkDirty(b);
    }

    // ── Rebuild ───────────────────────────────────────────────────────────────

    private static readonly Dictionary<Vector3Int, MultiblockBlock> cellMap = new();
    private static readonly List<Vector3Int> seeds = new();
    private static readonly HashSet<Vector3Int> taken = new();
    private static readonly HashSet<Vector3Int> fillerCells = new();
    private static readonly List<Multiblock> oldGroups = new();

    /// <summary>Re-partitions every same-key block in one construct.</summary>
    public static void Rebuild(Construct construct, string key)
    {
        if (construct == null || string.IsNullOrEmpty(key)) return;

        cellMap.Clear();
        seeds.Clear();
        taken.Clear();
        fillerCells.Clear();
        oldGroups.Clear();

        int maxExtent = 8;

        foreach (BaseBlock b in construct.Blocks)
        {
            if (b is IMultiblockFiller f && f.FillsFor(key)) { fillerCells.Add(b.cell); continue; }
            if (b is not MultiblockBlock m) continue;
            if (m.MultiblockKey != key) continue;

            cellMap[m.cell] = m;
            seeds.Add(m.cell);
            maxExtent = m.MaxExtent;

            if (m.group != null && !oldGroups.Contains(m.group)) oldGroups.Add(m.group);
        }

        // Tear the old groups down first so nothing is half in two boxes.
        foreach (var g in oldGroups)
        {
            foreach (var m in g.members)
                if (m != null) m.group = null;
            Disband(g);
            Multiblock.All.Remove(g);
        }
        oldGroups.Clear();

        if (cellMap.Count == 0) return;

        // Deterministic seed order: bottom layer first, then x, then z.
        seeds.Sort(CompareCells);

        foreach (Vector3Int seed in seeds)
        {
            if (taken.Contains(seed)) continue;

            GrowBox(seed, maxExtent, out Vector3Int min, out Vector3Int size);

            MultiblockBlock seedBlock = cellMap[seed];
            Multiblock group = seedBlock.NewGroupInternal();
            group.construct = construct;
            group.key = key;
            group.min = min;
            group.size = size;

            for (int y = 0; y < size.y; y++)
                for (int x = 0; x < size.x; x++)
                    for (int z = 0; z < size.z; z++)
                    {
                        Vector3Int c = min + new Vector3Int(x, y, z);
                        taken.Add(c);
                        if (!cellMap.TryGetValue(c, out MultiblockBlock m)) { group.fillers.Add(c); continue; }
                        m.group = group;
                        group.members.Add(m);
                    }

            // members[0] must be the bottom corner on every peer.
            group.members.Sort((a, b) => CompareCells(a.cell, b.cell));

            Multiblock.All.Add(group);
            group.OnFormed();

            foreach (var m in group.members)
                m.OnGroupChanged();
        }

        cellMap.Clear();
        seeds.Clear();
        taken.Clear();
        fillerCells.Clear();
    }

    private static void Disband(Multiblock g)
    {
        if (g == null) return;
        g.OnDisbanded();
        foreach (var m in g.members)
            if (m != null && m.group == g) m.group = null;
        g.members.Clear();
        g.fillers.Clear();
    }

    /// <summary>Sort key: y, then x, then z. Same everywhere, which is the point.</summary>
    private static int CompareCells(Vector3Int a, Vector3Int b)
    {
        if (a.y != b.y) return a.y.CompareTo(b.y);
        if (a.x != b.x) return a.x.CompareTo(b.x);
        return a.z.CompareTo(b.z);
    }

    // Growth directions, tried in this fixed order every pass. Up first so a
    // column of tanks becomes a tower rather than a wide slab — which is how it
    // reads in Create, and how a player stacking tanks expects it to look. The
    // cap is the same on every axis, so this order only decides which way an
    // ambiguous shape leans, never what is possible.
    private static readonly Vector3Int[] GrowDirs =
    {
        new(0, 1, 0), new(0, -1, 0),
        new(1, 0, 0), new(-1, 0, 0),
        new(0, 0, 1), new(0, 0, -1),
    };

    /// <summary>
    /// Grows the largest box it can from <paramref name="seed"/>, one full layer
    /// at a time. A layer is only taken when EVERY cell in it is a free same-key
    /// block — which is what keeps the result a solid box rather than a staircase.
    /// </summary>
    private static void GrowBox(Vector3Int seed, int maxExtent,
                                out Vector3Int min, out Vector3Int size)
    {
        min = seed;
        size = Vector3Int.one;

        bool grew = true;
        while (grew)
        {
            grew = false;

            foreach (Vector3Int dir in GrowDirs)
            {
                Vector3Int newMin = min;
                Vector3Int newSize = size;

                if (dir.x > 0 || dir.y > 0 || dir.z > 0)
                    newSize += new Vector3Int(Mathf.Abs(dir.x), Mathf.Abs(dir.y), Mathf.Abs(dir.z));
                else
                {
                    newMin += dir;
                    newSize += new Vector3Int(Mathf.Abs(dir.x), Mathf.Abs(dir.y), Mathf.Abs(dir.z));
                }

                if (newSize.x > maxExtent || newSize.y > maxExtent || newSize.z > maxExtent)
                    continue;

                if (!LayerIsFree(newMin, newSize, dir)) continue;

                min = newMin;
                size = newSize;
                grew = true;
            }
        }
    }

    /// <summary>Is the single cell-thick slab just added by <paramref name="dir"/> all free same-key blocks?</summary>
    private static bool LayerIsFree(Vector3Int min, Vector3Int size, Vector3Int dir)
    {
        // The new slab is the face of the NEW box on the side we grew towards.
        int x0 = min.x, x1 = min.x + size.x - 1;
        int y0 = min.y, y1 = min.y + size.y - 1;
        int z0 = min.z, z1 = min.z + size.z - 1;

        if (dir.x > 0) x0 = x1; else if (dir.x < 0) x1 = x0;
        if (dir.y > 0) y0 = y1; else if (dir.y < 0) y1 = y0;
        if (dir.z > 0) z0 = z1; else if (dir.z < 0) z1 = z0;

        int real = 0;
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
                for (int z = z0; z <= z1; z++)
                {
                    Vector3Int c = new(x, y, z);
                    if (taken.Contains(c)) return false;
                    if (cellMap.ContainsKey(c)) { real++; continue; }
                    if (!fillerCells.Contains(c)) return false;
                }
        // A filler only completes a layer of real blocks; it never extends a box alone.
        return real > 0;
    }
}
