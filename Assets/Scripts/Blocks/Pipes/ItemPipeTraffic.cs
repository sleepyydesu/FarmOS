// Scripts/Blocks/Pipes/ItemPipeTraffic.cs
//
// The items you see inside an item vacuum pipe.
//
// Transfers happen on the server (ItemPipeNetwork). Each time one moves
// something, the server reports WHAT moved, FROM which port block, TO which —
// at most a few times a second per run — through one ObserversRpc
// (StorageManager.ObserversPipeParcel). Every peer then finds the pipe path
// between those two blocks in its own copy of the construct and sends a little
// parcel down it showing the item's icon. So what you see is what is actually
// being carried, on every machine, without replicating the pipes themselves.
using System.Collections.Generic;
using UnityEngine;

public static class ItemPipeTraffic
{
    /// <summary>Parcel speed, metres per second.</summary>
    public const float Speed = 2.4f;
    /// <summary>Fewest seconds between two parcels on the same run.</summary>
    public const float MinGap = 0.2f;
    const float ParcelSize = 0.22f;

    // ── Server ────────────────────────────────────────────────────────────

    static readonly Dictionary<ItemPipeNetwork, float> lastSent = new();

    /// <summary>Server: something moved through <paramref name="net"/>; show it.</summary>
    public static void ServerReport(ItemPipeNetwork net, BaseBlock from, BaseBlock to, ItemDefinition item)
    {
        if (net == null || net.construct == null || from == null || to == null || item == null) return;
        if (lastSent.TryGetValue(net, out float t) && Time.time - t < MinGap) return;
        lastSent[net] = Time.time;
        if (lastSent.Count > 256) lastSent.Clear();

        string id = ItemRegistry.Instance != null ? ItemRegistry.Instance.GetId(item) : null;
        if (string.IsNullOrEmpty(id)) return;
        StorageManager.Instance?.ServerPipeParcel(net.construct.NetworkObject, from.cell, to.cell, id);
    }

    // ── Every peer ────────────────────────────────────────────────────────

    static readonly Dictionary<ItemDefinition, Material> mats = new();

    /// <summary>Sends a parcel of <paramref name="item"/> through the pipes between two blocks of a construct.</summary>
    public static void Spawn(Construct c, Vector3Int fromCell, Vector3Int toCell, ItemDefinition item)
    {
        if (c == null || item == null) return;
        List<Vector3> path = FindPath(c, fromCell, toCell);
        if (path == null || path.Count < 2) return;

        // A card with the item's picture that always faces the camera, so you
        // can read what is going past from any angle.
        var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = "~Parcel";
        Object.Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(c.transform, false);
        go.transform.localScale = Vector3.one * ParcelSize;
        go.GetComponent<MeshRenderer>().sharedMaterial = MaterialFor(item);
        go.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        go.AddComponent<Parcel>().Init(path);
    }

    /// <summary>
    /// Construct-local points: the face of the sending block, the centre of
    /// every pipe on the way, the face of the receiving block. Null if the two
    /// aren't joined by item pipe.
    /// </summary>
    static List<Vector3> FindPath(Construct c, Vector3Int fromCell, Vector3Int toCell)
    {
        BaseBlock fromBlock = c.BlockAt(fromCell), toBlock = c.BlockAt(toCell);
        if (fromBlock == null || toBlock == null) return null;

        var prev = new Dictionary<ItemPipeBlock, ItemPipeBlock>();
        var queue = new Queue<ItemPipeBlock>();
        var startDir = new Dictionary<ItemPipeBlock, Vector3Int>();

        foreach (Vector3Int d in Construct.CellDirs)
            if (c.BlockAt(fromCell + d) is ItemPipeBlock p && p.ConnectsTo(-d) && !prev.ContainsKey(p))
            {
                prev[p] = null;
                startDir[p] = -d;
                queue.Enqueue(p);
            }

        ItemPipeBlock goal = null;
        Vector3Int goalDir = default;
        while (queue.Count > 0 && goal == null)
        {
            ItemPipeBlock p = queue.Dequeue();
            foreach (Vector3Int d in Construct.CellDirs)
            {
                if (!p.ConnectsTo(d)) continue;
                if (p.cell + d == toCell) { goal = p; goalDir = d; break; }
                if (c.BlockAt(p.cell + d) is ItemPipeBlock q && !prev.ContainsKey(q))
                {
                    prev[q] = p;
                    queue.Enqueue(q);
                }
            }
        }
        if (goal == null) return null;

        var chain = new List<ItemPipeBlock>();
        for (ItemPipeBlock p = goal; p != null; p = prev[p]) chain.Add(p);
        chain.Reverse();

        float half = GridSnap.GridSize * 0.5f;
        var pts = new List<Vector3>();
        ItemPipeBlock first = chain[0];
        pts.Add(LocalCentre(c, first) + (Vector3)startDir[first] * half);
        foreach (ItemPipeBlock p in chain) pts.Add(LocalCentre(c, p));
        pts.Add(LocalCentre(c, goal) + (Vector3)goalDir * half);
        return pts;
    }

    static Vector3 LocalCentre(Construct c, BaseBlock b) => c.transform.InverseTransformPoint(b.transform.position);

    /// <summary>The item's icon, cut out along its alpha.</summary>
    static Material MaterialFor(ItemDefinition item)
    {
        if (mats.TryGetValue(item, out Material m) && m != null) return m;
        m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "~Parcel_" + item.name };
        if (item.icon != null)
        {
            m.SetTexture("_BaseMap", item.icon.texture);
            m.SetFloat("_AlphaClip", 1f);
            m.SetFloat("_Cutoff", 0.35f);
            m.SetFloat("_Cull", 0f);   // both sides
            m.EnableKeyword("_ALPHATEST_ON");
            m.SetColor("_BaseColor", Color.white);
        }
        else m.SetColor("_BaseColor", new Color(0.86f, 0.70f, 0.36f));
        m.SetFloat("_Smoothness", 0.2f);
        mats[item] = m;
        return m;
    }

    /// <summary>Rides a construct-local path at Speed, then disappears.</summary>
    sealed class Parcel : MonoBehaviour
    {
        List<Vector3> path;
        float s, length;

        public void Init(List<Vector3> p)
        {
            path = p;
            for (int i = 0; i + 1 < p.Count; i++) length += Vector3.Distance(p[i], p[i + 1]);
            transform.localPosition = p[0];
        }

        void Update()
        {
            s += Time.deltaTime * Speed / Mathf.Max(0.01f, transform.parent != null ? transform.parent.lossyScale.x : 1f);
            if (s >= length || transform.parent == null) { Destroy(gameObject); return; }

            float d = s;
            for (int i = 0; i + 1 < path.Count; i++)
            {
                float seg = Vector3.Distance(path[i], path[i + 1]);
                if (d <= seg) { transform.localPosition = Vector3.Lerp(path[i], path[i + 1], seg > 1e-4f ? d / seg : 1f); break; }
                d -= seg;
            }
            Camera cam = Camera.main;
            if (cam != null) transform.rotation = Quaternion.LookRotation(transform.position - cam.transform.position, cam.transform.up);
        }
    }
}
