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

    [Header("State")]
    public bool isStatic = true;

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