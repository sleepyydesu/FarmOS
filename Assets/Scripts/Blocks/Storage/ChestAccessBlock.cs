// Scripts/Blocks/Storage/ChestAccessBlock.cs
//
// A chest with item ports: everything ChestBlock is, plus it is visible to an
// item pipe network.
//
// The FRONT is the chest — the face you open, with the lid and latch (model:
// Resources/FarmArt/HatchChest). The back and the two sides carry the standard
// Item Port. Pair two of them side by side, facing the same way, and they become
// one large chest (HatchChestWide): two ports on the back, one on each outer
// side, and still a single chest front.
//
// Mode matters more here than it does for fluids. Auto means "accept, don't
// send" — see ItemPipeNetwork for why items do not level the way fluids do. Set
// a chest to Push to make it the thing being emptied.
using UnityEngine;

public class ChestAccessBlock : ChestBlock, IItemPipeEndpoint, IItemPortFaces
{
    public enum AccessMode
    {
        /// <summary>Accepts deliveries, never sends. The default, and what most chests should be.</summary>
        Auto,
        /// <summary>Sends its contents out into the network. This is the chest being emptied.</summary>
        Push,
        /// <summary>Accepts deliveries only — same as Auto today, kept explicit so intent is readable.</summary>
        Pull,
        /// <summary>Cut off from the network entirely.</summary>
        Closed,
    }

    [Header("Hatches")]
    public AccessMode mode = AccessMode.Auto;

    [Tooltip("Items per second these hatches will move.")]
    [Min(0.5f)] public float itemsPerSecond = 8f;

    public override string ContainerName => "Hatch Chest";

    /// <summary>
    /// The PAIR, when this chest is half of one. A pipe plugged into either half
    /// of a large chest reaches all of it — anything else would make which end
    /// you happened to plug into a hidden rule.
    /// </summary>
    public IItemContainer ItemEndpoint => Container;

    public bool ItemCanGive => mode == AccessMode.Push;
    public bool ItemCanTake => mode is AccessMode.Auto or AccessMode.Pull;
    public float ItemThroughput => itemsPerSecond;

    // ── Look ──────────────────────────────────────────────────────────────────

    protected override string ArtModel => "HatchChest";
    protected override string WideArtModel => "HatchChestWide";

    // ── Ports: back + sides, never the front, never toward the other half ─────

    /// <summary>Local direction (block space) toward the paired half, or zero.</summary>
    private Vector3 LocalTowardPartner()
    {
        if (partner == null) return Vector3.zero;
        Vector3 d = Quaternion.Inverse(transform.localRotation) * (Vector3)(partner.cell - cell);
        return new Vector3(Mathf.Round(d.x), Mathf.Round(d.y), Mathf.Round(d.z));
    }

    private bool HasPortOnLocalFace(Vector3 local)
    {
        if (Mathf.Abs(local.y) > 0.5f) return false;          // top / bottom
        if (local.z > 0.5f) return false;                     // the chest front
        if (partner != null && Vector3.Dot(local, LocalTowardPartner()) > 0.5f) return false;
        return true;
    }

    public bool HasItemPortToward(Vector3Int constructDir) =>
        HasPortOnLocalFace(Quaternion.Inverse(transform.localRotation) * (Vector3)constructDir);

    private readonly System.Collections.Generic.List<GameObject> ports = new();
    private AccessMode shownMode = (AccessMode)(-1);

    /// <summary>Re-made whenever the chest model is (pairing, unpairing, first draw).</summary>
    protected override void OnArtRebuilt()
    {
        foreach (var p in ports) if (p != null) Destroy(p);
        ports.Clear();
        if (FarmArt.Get(ItemPortArt.Model) == null) return;

        foreach (Vector3 n in new[] { Vector3.back, Vector3.right, Vector3.left })
        {
            if (!HasPortOnLocalFace(n)) continue;
            GameObject p = ItemPortArt.Spawn(transform, n, 0.78f, n * -0.005f);
            if (p != null) ports.Add(p);
        }
        shownMode = (AccessMode)(-1);
    }

    protected override void LateUpdate()
    {
        base.LateUpdate();
        if (ports.Count == 0 || shownMode == mode) return;
        shownMode = mode;
        foreach (var p in ports) ItemPortArt.SetMode(p, mode);
    }
}
