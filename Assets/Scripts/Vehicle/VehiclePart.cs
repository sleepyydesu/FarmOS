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
    [Header("Part Connections (via Connector tool)")]
    public List<VehiclePart> connections = new();

    /// <summary>Max distance between two parts for the connector tool to link them.</summary>
    public const float MaxConnectDistance = 12f;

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
