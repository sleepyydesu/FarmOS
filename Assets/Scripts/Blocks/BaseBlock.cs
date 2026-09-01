// Scripts/Blocks/BaseBlock.cs
using UnityEngine;
using System.Collections.Generic;

public abstract class BaseBlock : MonoBehaviour
{
    [Header("Block Identity")]
    public ItemDefinition definition;
    public Vector3Int gridPosition;

    [Header("Connectivity")]
    public List<BaseBlock> connectedNeighbours = new();

    /// <summary>
    /// Flush mounts (bearings) bolted to or riding on this block. Rebuilt by
    /// ConnectivityChecker each resolve; used to cut the rigid link across a
    /// bearing even though the two blocks are directly adjacent.
    /// </summary>
    [System.NonSerialized] public List<MountJointBlock> attachedFlushMounts = new();

    [Header("State")]
    public bool isStatic = true;

    /// <summary>
    /// False for "ghost" parts that live on the face BETWEEN two cells instead
    /// of filling one (flush-mounted bearings, Scrap Mechanic style). Those
    /// never block placement and are skipped by cell-occupancy lookups, so the
    /// blocks on either side of them stay flush with no gap.
    /// </summary>
    public virtual bool OccupiesGridCell => true;

    public virtual void OnPlaced() { }
    public virtual void OnRemoved()
    {
        // remove self from all neighbour lists before being destroyed
        foreach (var neighbour in connectedNeighbours)
            if (neighbour != null)
                neighbour.connectedNeighbours.Remove(this);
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

    public bool IsTouchingGround()
    {
        // check slightly below the block
        float halfSize = GridSnap.GridSize * 0.5f;
        Vector3 bottom = transform.position + Vector3.down * halfSize;

        return Physics.CheckBox(
            bottom,
            new Vector3(halfSize * 0.8f, 0.15f, halfSize * 0.8f),
            Quaternion.identity,
            LayerMask.GetMask("Terrain")
        );
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = isStatic ? Color.green : Color.yellow;
        Gizmos.DrawWireCube(
            transform.position,
            Vector3.one * GridSnap.GridSize * 0.9f);
    }
}