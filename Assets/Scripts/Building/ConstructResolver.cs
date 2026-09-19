// Scripts/Building/ConstructResolver.cs
//
// Keeps constructs structurally correct — and does it INCREMENTALLY.
//
// The old ConnectivityChecker re-derived the entire world after every single
// block: FindObjectsByType<BaseBlock>() over the whole scene, six
// OverlapSphere calls per block to rediscover adjacency it already knew, a
// flood fill over everything, then rebuilt every rigidbody from scratch. Cost
// grew with the size of the WORLD, not the size of the edit, which is why
// building got slower the more you had built.
//
// The insight that makes this cheap is that structural edits are asymmetric:
//
//   • ADDING a block can only ever MERGE. A new cell cannot disconnect
//     anything, so there is nothing to flood fill — just check which
//     constructs the new cell touches and fold them together.
//
//   • REMOVING a block is the only thing that can SPLIT, and the split can
//     only happen inside the ONE construct the block belonged to. The flood
//     fill is bounded by that construct's own cell map, walked through a
//     dictionary — no scene scan, no physics queries.
//
// Ground anchoring follows the same rule: a fragment is re-tested against the
// terrain only when it is actually created, never per frame.
using System.Collections.Generic;
using UnityEngine;

public static class ConstructResolver
{
    private static readonly List<Construct> neighbourScratch = new();
    private static readonly List<BaseBlock> blockScratch = new();
    private static readonly Queue<Vector3Int> frontier = new();
    private static readonly HashSet<Vector3Int> seen = new();

    // ══════════════════════════════════════════════════════════════════════════
    //  Adding
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Called after a block is added to <paramref name="construct"/>. Folds in
    /// any other static construct the new cell now bridges to.
    /// </summary>
    public static void OnBlockAdded(BaseBlock block)
    {
        if (block?.construct == null) return;

        Construct host = block.construct;
        Vector3Int worldCell = GridSnap.WorldToGrid(block.transform.position);

        if (host.IsStatic)
        {
            ConstructRegistry.Register(block);
            ConstructRegistry.NeighbourConstructs(worldCell, neighbourScratch);

            foreach (var other in neighbourScratch)
            {
                if (other == null || other == host || !other.IsStatic) continue;
                MergeInto(host, other);
            }
            return;
        }

        // Dynamic constructs used to be left out of this entirely, so a block
        // placed on a LIFT DECK — which has no static construct to join —
        // started a construct of its own every single time. A creation built on
        // a lift came out as one dynamic body (and one collider set) per block.
        NeighbouringConstructs(worldCell, neighbourScratch);

        foreach (var other in neighbourScratch)
        {
            if (!CanMerge(host, other)) continue;
            MergeInto(host, other);
        }
    }

    /// <summary>
    /// Whether two dynamic constructs may be welded into one.
    ///
    /// The critical exclusion is a joint: a bearing's child sits FLUSH against
    /// the chassis, so it is always "adjacent" to it. Merging those would undo
    /// the split at the heart of the bearing and put the thing on the disc back
    /// into the chassis body — the exact bug the construct rework removed.
    /// </summary>
    private static bool CanMerge(Construct host, Construct other)
    {
        if (other == null || other == host) return false;
        if (host.IsStatic || other.IsStatic) return false;   // static/dynamic never weld

        // Either side being the other's jointed child.
        if (other.ParentMount != null && other.ParentMount.construct == host) return false;
        if (host.ParentMount != null && host.ParentMount.construct == other) return false;

        // Grids must actually line up, or "which cell is this?" has no answer.
        return Quaternion.Angle(host.transform.rotation, other.transform.rotation) < 5f;
    }

    /// <summary>
    /// Distinct constructs holding a block in any of the six cells around a
    /// world cell. Unlike ConstructRegistry.NeighbourConstructs this also sees
    /// DYNAMIC constructs, which the world index deliberately does not hold.
    /// </summary>
    public static void NeighbouringConstructs(Vector3Int worldCell, List<Construct> into)
    {
        into.Clear();

        foreach (var dir in Construct.CellDirs)
        {
            Vector3 world = GridSnap.GridToWorld(worldCell + dir);

            BaseBlock staticBlock = ConstructRegistry.BlockAt(worldCell + dir);
            if (staticBlock?.construct != null && !into.Contains(staticBlock.construct))
                into.Add(staticBlock.construct);

            foreach (var c in Construct.All)
            {
                if (c == null || c.IsStatic || into.Contains(c)) continue;
                if (c.BlockAt(c.WorldToCell(world)) != null) into.Add(c);
            }
        }
    }

    /// <summary>Moves every block of <paramref name="source"/> into <paramref name="target"/>.</summary>
    public static void MergeInto(Construct target, Construct source)
    {
        if (target == null || source == null || target == source) return;

        blockScratch.Clear();
        blockScratch.AddRange(source.Blocks);

        // Mounts live between cells and are not in the cell map — carry them too.
        foreach (var mount in source.mounts)
            if (mount != null && !blockScratch.Contains(mount)) blockScratch.Add(mount);

        foreach (var block in blockScratch)
        {
            if (block == null) continue;

            Vector3 worldPos = block.transform.position;
            Quaternion worldRot = block.transform.rotation;

            source.RemoveBlock(block);

            Vector3Int cell = target.WorldToCell(worldPos);
            Quaternion localRot = Quaternion.Inverse(target.transform.rotation) * worldRot;

            target.AddBlock(block, cell, localRot);
            ConstructRegistry.Register(block);
        }

        RegroupCreation(target);
        source.ServerDespawn();
    }

    /// <summary>
    /// Re-files a construct and its jointed children into one creation
    /// container after the structure changed underneath them. A merge moves
    /// mounts to a new owner and a split can hand them to a brand new
    /// construct, either of which changes which assembly they belong to.
    /// </summary>
    public static void RegroupCreation(Construct c)
    {
        if (c == null) return;

        foreach (var mount in c.mounts)
        {
            if (mount?.childConstruct == null) continue;
            CreationRoot.Join(c, mount.childConstruct);
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Removing
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Called after a block is taken out of <paramref name="construct"/>. Flood
    /// fills the construct's own cell map; every fragment beyond the first is
    /// moved into a construct of its own and re-tested for ground contact.
    /// </summary>
    public static void OnBlockRemoved(Construct construct, Vector3Int removedCell)
    {
        if (construct == null) return;

        if (construct.BlockCount == 0)
        {
            construct.ServerDespawn();
            return;
        }

        List<List<Vector3Int>> fragments = FindFragments(construct, removedCell);

        // Still one piece — nothing structural to do beyond the ground re-test.
        if (fragments.Count <= 1)
        {
            RefreshAnchoring(construct);
            return;
        }

        // Keep the biggest fragment in the original construct so the common case
        // (chipping a block off a base) does not rebuild the whole base.
        int keep = 0;
        for (int i = 1; i < fragments.Count; i++)
            if (fragments[i].Count > fragments[keep].Count) keep = i;

        for (int i = 0; i < fragments.Count; i++)
        {
            if (i == keep) continue;
            SplitOff(construct, fragments[i]);
        }

        RefreshAnchoring(construct);
    }

    /// <summary>
    /// Connected components of a construct's cell map, seeded from the cells
    /// around the hole so a removal that changes nothing costs one short walk.
    /// </summary>
    private static List<List<Vector3Int>> FindFragments(Construct construct, Vector3Int removedCell)
    {
        var fragments = new List<List<Vector3Int>>();
        var visited = new HashSet<Vector3Int>();

        // Seed from the neighbours of the hole first: if they all land in one
        // component, the construct did not split and we stop after one fill.
        var seeds = new List<Vector3Int>();
        foreach (var dir in Construct.CellDirs)
        {
            Vector3Int n = removedCell + dir;
            if (construct.HasCell(n)) seeds.Add(n);
        }

        foreach (var seed in seeds)
        {
            if (visited.Contains(seed)) continue;
            fragments.Add(Flood(construct, seed, visited));
        }

        // Anything not reachable from the hole (a separate piece that was
        // already there) still belongs to some component — sweep the remainder.
        foreach (var block in construct.Blocks)
        {
            if (block == null || visited.Contains(block.cell)) continue;
            fragments.Add(Flood(construct, block.cell, visited));
        }

        return fragments;
    }

    private static List<Vector3Int> Flood(Construct construct, Vector3Int start,
                                          HashSet<Vector3Int> visited)
    {
        var result = new List<Vector3Int>();

        frontier.Clear();
        frontier.Enqueue(start);
        visited.Add(start);

        while (frontier.Count > 0)
        {
            Vector3Int cur = frontier.Dequeue();
            result.Add(cur);

            foreach (var dir in Construct.CellDirs)
            {
                Vector3Int n = cur + dir;
                if (visited.Contains(n) || !construct.HasCell(n)) continue;

                visited.Add(n);
                frontier.Enqueue(n);
            }
        }

        return result;
    }

    /// <summary>Moves a set of cells out into a construct of their own.</summary>
    private static Construct SplitOff(Construct source, List<Vector3Int> cells)
    {
        if (source == null || cells == null || cells.Count == 0) return null;

        blockScratch.Clear();
        foreach (var cell in cells)
        {
            BaseBlock b = source.BlockAt(cell);
            if (b != null) blockScratch.Add(b);
        }

        if (blockScratch.Count == 0) return null;

        // Carry along any flush mount bolted to one of these blocks.
        for (int i = source.mounts.Count - 1; i >= 0; i--)
        {
            MountJointBlock mount = source.mounts[i];
            if (mount == null) continue;
            if (mount.HostBlock != null && blockScratch.Contains(mount.HostBlock))
                blockScratch.Add(mount);
        }

        bool grounded = TouchesGround(blockScratch);

        // Anchor the fragment on an ACTUAL BLOCK, not on the centroid of its
        // blocks. A centroid lands half a cell off the grid for any even-sized
        // fragment, and every later placement then rounds into the wrong cell —
        // which is how a block ended up half a level below the row it was built
        // against. A block's own position is by definition on the grid.
        Vector3 origin = blockScratch[0].transform.position;

        Construct fragment = Construct.ServerCreate(
            origin, grounded ? Quaternion.identity : source.transform.rotation, !grounded);

        foreach (var block in blockScratch)
        {
            if (block == null) continue;

            Vector3 worldPos = block.transform.position;
            Quaternion worldRot = block.transform.rotation;

            ConstructRegistry.Unregister(block);
            source.RemoveBlock(block);

            fragment.AddBlock(
                block,
                fragment.WorldToCell(worldPos),
                Quaternion.Inverse(fragment.transform.rotation) * worldRot);

            if (grounded) ConstructRegistry.Register(block);
        }

        // A fragment that broke off a moving creation keeps its momentum.
        if (!grounded && fragment.Rb != null && source.Rb != null)
        {
            fragment.Rb.linearVelocity = source.Rb.linearVelocity;
            fragment.Rb.angularVelocity = source.Rb.angularVelocity;
        }

        // A fragment that broke away is its own creation now — but it takes any
        // bearings (and the things on them) with it.
        if (fragment.creation != null) fragment.creation.Remove(fragment);
        RegroupCreation(fragment);
        RegroupCreation(source);

        fragment.RefreshMass();
        return fragment;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Ground anchoring
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Re-tests a construct's ground contact and converts it if the answer
    /// changed. A base that lost the blocks holding it up falls; a construct is
    /// never promoted back to static just because it landed on something —
    /// creations stay creations, exactly as in Scrap Mechanic.
    /// </summary>
    public static void RefreshAnchoring(Construct construct)
    {
        if (construct == null || construct.BlockCount == 0) return;
        if (!construct.IsStatic) return;       // dynamic stays dynamic
        if (construct.IsHeldByLift) return;

        blockScratch.Clear();
        blockScratch.AddRange(construct.Blocks);

        if (TouchesGround(blockScratch)) return;

        // Lost its footing — become a falling creation.
        foreach (var block in blockScratch)
            ConstructRegistry.Unregister(block);

        construct.SetDynamic(true);

        foreach (var block in blockScratch)
            if (block != null) block.isStatic = false;

        construct.RefreshMass();
    }

    private static readonly RaycastHit[] groundHits = new RaycastHit[4];

    /// <summary>
    /// True when any block in the set is resting on terrain. Only the LOWEST
    /// cells of each column can be, so this tests a handful of blocks rather
    /// than every one of them.
    /// </summary>
    public static bool TouchesGround(List<BaseBlock> blocks)
    {
        if (blocks == null || blocks.Count == 0) return false;

        int terrain = LayerMask.GetMask("Terrain");
        var lowest = new Dictionary<Vector2Int, BaseBlock>();

        foreach (var block in blocks)
        {
            if (block == null || !block.OccupiesGridCell) continue;

            Vector3 p = block.transform.position;
            var column = new Vector2Int(
                Mathf.RoundToInt(p.x / GridSnap.GridSize),
                Mathf.RoundToInt(p.z / GridSnap.GridSize));

            if (!lowest.TryGetValue(column, out BaseBlock current) ||
                p.y < current.transform.position.y)
                lowest[column] = block;
        }

        float half = GridSnap.GridSize * 0.5f;
        var halfExtents = new Vector3(half * 0.8f, 0.15f, half * 0.8f);

        foreach (var block in lowest.Values)
        {
            Vector3 bottom = block.transform.position + Vector3.down * half;

            if (Physics.CheckBox(bottom, halfExtents, Quaternion.identity, terrain))
                return true;

            int n = Physics.RaycastNonAlloc(
                new Ray(block.transform.position + Vector3.up * 0.2f, Vector3.down),
                groundHits, GridSnap.GridSize * 0.8f, terrain);

            if (n > 0) return true;

            // Terrain chunks stream in and out, so a miss here may only mean the
            // ground under this block is not a collider right now. The heightmap
            // always knows, and a base must never be judged airborne because the
            // chunk it stands on happens to be unloaded.
            if (HeightmapSaysGround(block.transform.position)) return true;
        }

        return false;
    }

    /// <summary>True when a single world cell sits directly on terrain.</summary>
    /// <summary>
    /// Ground test that does not depend on a collider existing.
    ///
    /// Terrain is streamed, so a chunk the player is nowhere near has no
    /// collider — and a construct standing on it would otherwise be judged
    /// airborne, turned dynamic, and dropped through the world.
    /// </summary>
    private static bool HeightmapSaysGround(Vector3 worldPos)
    {
        TerrainManager tm = TerrainManager.Instance;
        if (tm == null || tm.HeightMap == null) return false;

        float ground = tm.HeightAt(worldPos.x, worldPos.z);
        float bottom = worldPos.y - GridSnap.GridSize * 0.5f;

        return bottom <= ground + GridSnap.GridSize * 0.35f;
    }

    public static bool CellTouchesGround(Vector3 worldPos)
    {
        int terrain = LayerMask.GetMask("Terrain");
        float half = GridSnap.GridSize * 0.5f;

        return Physics.CheckBox(
                   worldPos + Vector3.down * half,
                   new Vector3(half * 0.8f, 0.15f, half * 0.8f),
                   Quaternion.identity, terrain) ||
               Physics.Raycast(
                   new Ray(worldPos + Vector3.up * 0.2f, Vector3.down),
                   GridSnap.GridSize * 0.8f, terrain) ||
                   HeightmapSaysGround(worldPos);
    }
}
