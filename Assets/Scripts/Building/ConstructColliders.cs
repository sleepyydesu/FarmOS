// Scripts/Building/ConstructColliders.cs
//
// Greedy box merging for a construct's collision.
//
// The old system gave every block its own BoxCollider. A 500-block base was
// 500 colliders in the broadphase, 500 contact pairs against anything that
// touched it, and 500 more transforms for PhysX to sync every time the body
// moved. Scrap Mechanic doesn't do that, and neither do we any more.
//
// Instead the construct's cell map is greedily merged into as few axis-aligned
// boxes as possible — the same trick voxel engines use for meshing:
//
//   1. Take the lowest unclaimed cell.
//   2. Grow it along +X while the next cell exists and is unclaimed.
//   3. Grow that whole run along +Y while every cell of the next row matches.
//   4. Grow that whole slab along +Z the same way.
//   5. Claim the box, emit one BoxCollider, repeat.
//
// A solid 10x10x10 cube becomes ONE collider. A typical base drops from
// hundreds to a handful. Colliders are pooled and reused, so a rebuild
// allocates nothing after the first time.
//
// Blocks that must keep their own collider (wheels, which are their own
// physics object, and flush mounts, which are triggers sitting between cells)
// opt out via BaseBlock.MergesCollider and are simply skipped here.
using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
public class ConstructColliders : MonoBehaviour
{
    [Tooltip("Physic material applied to every merged collider.")]
    public PhysicsMaterial material;

    private Transform holder;
    private readonly List<BoxCollider> pool = new();

    private readonly HashSet<Vector3Int> pending = new();
    private readonly List<Vector3Int> ordered = new();

    /// <summary>How many colliders the last rebuild produced (for profiling/debug).</summary>
    public int ColliderCount { get; private set; }

    /// <summary>Cells the last rebuild covered (for profiling/debug).</summary>
    public int CellCount { get; private set; }

    private void EnsureHolder()
    {
        if (holder != null) return;

        Transform existing = transform.Find("Collision");
        if (existing != null)
        {
            holder = existing;
        }
        else
        {
            var go = new GameObject("Collision");
            go.layer = GridSnap.BlockLayer;
            holder = go.transform;
            holder.SetParent(transform, false);
        }

        holder.localPosition = Vector3.zero;
        holder.localRotation = Quaternion.identity;
        holder.localScale = Vector3.one;
    }

    /// <summary>Rebuilds the merged collision for a construct's current cell map.</summary>
    public void Rebuild(Construct construct)
    {
        if (construct == null) return;

        EnsureHolder();
        holder.gameObject.layer = GridSnap.BlockLayer;

        pending.Clear();
        ordered.Clear();

        foreach (var block in construct.Blocks)
        {
            if (block == null || !block.MergesCollider) continue;
            if (pending.Add(block.cell)) ordered.Add(block.cell);
        }

        CellCount = pending.Count;

        // Sort so the greedy walk is deterministic (y, then z, then x): boxes
        // come out the same on the server and every client, which matters
        // because clients raycast against them for build previews.
        ordered.Sort(CompareCells);

        int used = 0;
        float size = GridSnap.GridSize;

        foreach (var start in ordered)
        {
            if (!pending.Contains(start)) continue;

            Vector3Int extent = GrowBox(start);

            // Claim every cell of the box.
            for (int x = 0; x < extent.x; x++)
                for (int y = 0; y < extent.y; y++)
                    for (int z = 0; z < extent.z; z++)
                        pending.Remove(start + new Vector3Int(x, y, z));

            BoxCollider box = Take(used++);
            box.size = (Vector3)extent * size;
            box.center = ((Vector3)start + ((Vector3)extent - Vector3.one) * 0.5f) * size;
            box.isTrigger = false;
            box.sharedMaterial = material;
            box.enabled = true;
        }

        // Park the leftovers instead of destroying them: structural edits come
        // in bursts and the pool settles at the high-water mark within seconds.
        for (int i = used; i < pool.Count; i++)
            if (pool[i] != null) pool[i].enabled = false;

        ColliderCount = used;
    }

    private static int CompareCells(Vector3Int a, Vector3Int b)
    {
        if (a.y != b.y) return a.y.CompareTo(b.y);
        if (a.z != b.z) return a.z.CompareTo(b.z);
        return a.x.CompareTo(b.x);
    }

    /// <summary>Greedily grows a box from <paramref name="start"/>; returns its size in cells.</summary>
    private Vector3Int GrowBox(Vector3Int start)
    {
        // 1. Run along +X.
        int sx = 1;
        while (pending.Contains(start + new Vector3Int(sx, 0, 0))) sx++;

        // 2. Extend that run along +Z, one full row at a time.
        int sz = 1;
        while (RowFree(start, sx, 0, sz)) sz++;

        // 3. Extend the slab along +Y, one full layer at a time.
        int sy = 1;
        while (LayerFree(start, sx, sz, sy)) sy++;

        return new Vector3Int(sx, sy, sz);
    }

    private bool RowFree(Vector3Int start, int sx, int y, int z)
    {
        for (int x = 0; x < sx; x++)
            if (!pending.Contains(start + new Vector3Int(x, y, z)))
                return false;
        return true;
    }

    private bool LayerFree(Vector3Int start, int sx, int sz, int y)
    {
        for (int z = 0; z < sz; z++)
            if (!RowFree(start, sx, y, z))
                return false;
        return true;
    }

    private BoxCollider Take(int index)
    {
        while (pool.Count <= index)
        {
            var box = holder.gameObject.AddComponent<BoxCollider>();
            pool.Add(box);
        }

        if (pool[index] == null)
            pool[index] = holder.gameObject.AddComponent<BoxCollider>();

        return pool[index];
    }
}
