// Scripts/Vehicle/VehiclePart.cs
//
// Base class for every interactive vehicle part (driver seat, engine, fuel
// container, bearing, wheel). Parts are normal grid blocks (they extend
// BaseBlock, so BlockPlacer / ConnectivityChecker treat them like any other
// block) plus a logical "connection" graph created with the Connector tool.
//
// Multiplayer: connections are only ever mutated through VehicleManager
// (server validates, then replicates to all clients), so this class itself
// stays a plain MonoBehaviour. All physics/drive simulation runs on the
// server only — clients receive block motion via each block's NetworkTransform.
using System.Collections.Generic;
using UnityEngine;

public abstract class VehiclePart : BaseBlock
{
    /// <summary>
    /// Every vehicle part alive in the scene. The Connector tool draws the whole
    /// wiring graph from this, so parts buried inside a build (or across the map)
    /// are still visible — no proximity query needed.
    /// </summary>
    public static readonly List<VehiclePart> All = new();

    protected virtual void OnEnable()  { if (!All.Contains(this)) All.Add(this); }
    protected virtual void OnDisable() { All.Remove(this); }

    [Header("Part Connections (via Connector tool)")]
    public List<VehiclePart> connections = new();

    /// <summary>
    /// Whether two parts may be wired together: any two parts of the SAME
    /// creation, however far apart — the chassis, everything jointed to it
    /// through bearings and suspensions, all of it. Parts on different
    /// creations never connect, and a wire comes out when its two ends stop
    /// being one creation (VehicleManager.CutLooseWires).
    ///
    /// Creation membership (ParentMount / CreationRoot) only exists on the
    /// server, so a pure client answers true and lets the server decide; on a
    /// host this is the real check, so the tool's red/green is accurate.
    /// </summary>
    public static bool SameCreation(VehiclePart a, VehiclePart b)
    {
        if (a == null || b == null || a == b) return false;
        if (!FishNet.InstanceFinder.IsServerStarted) return true;

        Construct ca = a.construct, cb = b.construct;
        if (ca == null || cb == null) return false;
        if (ca == cb) return true;

        // Walked through the bearings themselves, not the hierarchy container:
        // a piece that broke off can still sit in the old container. Mounts keep
        // their child on a lift too, where the joints are down.
        Construct ra = CreationRoot.RootConstructOf(ca);
        return ra != null && ra == CreationRoot.RootConstructOf(cb);
    }

    /// <summary>
    /// Vehicle parts are NOT folded into the construct's merged collision. They
    /// keep their own colliders because the connector tool, the part menu and
    /// "F to sit down" all raycast for a specific part — a merged box would
    /// only ever say "you hit the chassis". There are a handful of parts per
    /// creation, so this costs nothing; the hundreds of structural blocks are
    /// still merged.
    /// </summary>
    public override bool MergesCollider => false;

    /// <summary>Rigidbody of the DynamicBody this part currently belongs to (null when static).</summary>
    public Rigidbody BodyRb
    {
        get
        {
            if (transform.parent == null) return null;
            DynamicBody body = transform.parent.GetComponent<DynamicBody>();
            return body != null ? body.Rb : null;
        }
    }

    public DynamicBody Body =>
        transform.parent != null ? transform.parent.GetComponent<DynamicBody>() : null;

    /// <summary>
    /// Whether the connector tool shows a connection point on this part at all.
    /// Parts that take no wires (wheels) have none, so they don't clutter the
    /// overlay or steal clicks from the bearing they sit on.
    /// </summary>
    public virtual bool HasConnectionPoint => true;

    /// <summary>
    /// Where the connector tool draws this part's marker and anchors its wires.
    /// Defaults to the block itself; a merged multiblock overrides it so one
    /// marker sits at the middle of the whole thing instead of seventy-two
    /// stacked on its bottom corner.
    /// </summary>
    public virtual Vector3 ConnectionPoint => transform.position;

    /// <summary>Whether this part accepts a logical connection to <paramref name="other"/>.</summary>
    public virtual bool CanConnectTo(VehiclePart other) => other != null && other != this;

    public bool IsConnectedTo(VehiclePart other) => other != null && connections.Contains(other);

    /// <summary>Adds a two-way connection. Idempotent. (Called via VehicleManager only.)</summary>
    public void AddConnection(VehiclePart other)
    {
        if (other == null || other == this) return;
        if (!connections.Contains(other)) connections.Add(other);
        if (!other.connections.Contains(this)) other.connections.Add(this);
    }

    /// <summary>Removes a two-way connection. (Called via VehicleManager only.)</summary>
    public void RemoveConnection(VehiclePart other)
    {
        if (other == null) return;
        connections.Remove(other);
        other.connections.Remove(this);
    }

    public void ClearConnections()
    {
        foreach (var c in connections)
            if (c != null) c.connections.Remove(this);
        connections.Clear();
    }

    public override void OnRemoved()
    {
        base.OnRemoved();
        ClearConnections();
    }

    /// <summary>
    /// Collects connected parts of type T, optionally traversing through
    /// bearings (a wheel wired to a bearing that is wired to an engine counts
    /// as driven by that engine).
    /// </summary>
    public List<T> GetConnected<T>(bool throughBearings = false) where T : VehiclePart
    {
        var result = new List<T>();
        foreach (var c in connections)
        {
            if (c == null) continue;

            if (c is T match && !result.Contains(match))
                result.Add(match);

            if (throughBearings && c is BearingBlock bearing)
            {
                foreach (var b in bearing.connections)
                    if (b != null && b != this && b is T viaBearing && !result.Contains(viaBearing))
                        result.Add(viaBearing);
            }
        }
        return result;
    }

    protected static bool IsServer =>
        FishNet.InstanceFinder.IsServerStarted;

    void OnDrawGizmos()
    {
        // visualize part connections in the editor
        Gizmos.color = Color.cyan;
        foreach (var c in connections)
            if (c != null)
                Gizmos.DrawLine(transform.position, c.transform.position);
    }
}
