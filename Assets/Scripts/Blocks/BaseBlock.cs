// Scripts/Blocks/BaseBlock.cs
//
// A block is now a member of a CONSTRUCT at a known integer cell, rather than
// a free-floating object that has to ask PhysX who its neighbours are. That
// single change is what lets placement, connectivity and collision all become
// dictionary work instead of scene queries.
using UnityEngine;

public abstract class BaseBlock : MonoBehaviour
{
    [Header("Block Identity")]
    public ItemDefinition definition;

    /// <summary>
    /// The construct this block belongs to. Never null for a placed block —
    /// even a single block on the ground is a (static) construct of one.
    /// </summary>
    [System.NonSerialized] public Construct construct;

    /// <summary>Position within <see cref="construct"/>'s grid.</summary>
    [System.NonSerialized] public Vector3Int cell;

    /// <summary>World grid cell. Only meaningful for blocks in a static construct.</summary>
    public Vector3Int gridPosition => GridSnap.WorldToGrid(transform.position);

    [Header("State")]
    public bool isStatic = true;

    /// <summary>
    /// False for "ghost" parts that live on the face BETWEEN two cells instead
    /// of filling one (flush-mounted bearings, Scrap Mechanic style). Those
    /// never block placement and are skipped by cell-occupancy lookups, so the
    /// blocks on either side of them stay flush with no gap.
    /// </summary>
    public virtual bool OccupiesGridCell => true;

    /// <summary>
    /// Cells straight above this one that its model stands in, for blocks taller
    /// than one cell. They are kept clear for building; see Headroom.
    /// </summary>
    public virtual int CellsAbove => 0;

    /// <summary>
    /// Whether this block's collision is provided by the construct's merged
    /// box colliders. True for ordinary structural blocks — which is nearly all
    /// of them, and the reason a big base costs a handful of colliders instead
    /// of hundreds.
    ///
    /// False for blocks that must keep their own collider: wheels (their own
    /// physics object) and flush mounts (triggers sitting between cells).
    /// </summary>
    public virtual bool MergesCollider => OccupiesGridCell;

    /// <summary>
    /// Turns this block's own colliders off once the construct is providing
    /// merged collision for it. Called by Construct.AddBlock.
    /// </summary>
    public void ApplyConstructColliderMode()
    {
        if (!MergesCollider) return;

        foreach (var col in GetComponentsInChildren<Collider>(true))
            col.enabled = false;
    }

    /// <summary>
    /// Kilograms this block adds beyond its ItemDefinition weight — the contents
    /// of a container, not the container. Construct.RefreshMass adds it in, so a
    /// tanker that is heavy when full actually drives like one.
    /// </summary>
    public virtual float ExtraMass => 0f;

    public virtual void OnPlaced() { }

    public virtual void OnRemoved()
    {
        if (construct != null) construct.RemoveBlock(this);
        ConstructRegistry.Unregister(this);
    }

    public virtual void OnBecomeStatic() { }
    public virtual void OnBecomeDynamic() { }

    public void SetStatic(bool makeStatic)
    {
        if (isStatic == makeStatic) return;
        isStatic = makeStatic;

        if (makeStatic) OnBecomeStatic();
        else OnBecomeDynamic();
    }

    /// <summary>
    /// Neighbouring block in a construct-local direction, or null. A dictionary
    /// lookup — this used to be an OverlapSphere.
    /// </summary>
    public BaseBlock Neighbour(Vector3Int dir)
        => construct != null ? construct.BlockAt(cell + dir) : null;

    public bool IsTouchingGround()
    {
        float halfSize = GridSnap.GridSize * 0.5f;
        Vector3 bottom = transform.position + Vector3.down * halfSize;

        return Physics.CheckBox(
            bottom,
            new Vector3(halfSize * 0.8f, 0.15f, halfSize * 0.8f),
            Quaternion.identity,
            LayerMask.GetMask("Terrain"));
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = isStatic ? Color.green : Color.yellow;
        Gizmos.DrawWireCube(
            transform.position,
            Vector3.one * GridSnap.GridSize * 0.9f);
    }
}
