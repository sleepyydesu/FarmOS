// Scripts/Building/DynamicBody.cs
//
// Marker + convenience wrapper for a construct that MOVES.
//
// Since the rework, all the state lives on Construct. This component exists on
// dynamic constructs only, so the long-standing idiom used all over the
// vehicle and lift code —
//
//     block.transform.parent.GetComponent<DynamicBody>()   // null => static
//
// — keeps meaning exactly what it always meant, and a construct standing on
// the ground genuinely has no Rigidbody and no DynamicBody at all.
using UnityEngine;

[RequireComponent(typeof(Construct))]
[DisallowMultipleComponent]
public class DynamicBody : MonoBehaviour
{
    private Construct construct;

    public Construct Construct
    {
        get
        {
            if (construct == null) construct = GetComponent<Construct>();
            return construct;
        }
    }

    /// <summary>The moving Rigidbody. Never null while this component exists.</summary>
    public Rigidbody Rb => Construct != null ? Construct.Rb : null;

    /// <summary>True while a LiftController is holding this construct frozen.</summary>
    public bool IsHeldByLift
    {
        get => Construct != null && Construct.IsHeldByLift;
        set { if (Construct != null) Construct.IsHeldByLift = value; }
    }

    /// <summary>The bearing/suspension this construct hangs off, or null.</summary>
    public MountJointBlock ParentMount
    {
        get => Construct != null ? Construct.ParentMount : null;
        set { if (Construct != null) Construct.ParentMount = value; }
    }

    public void RefreshMassFromChildren() => Construct?.RefreshMass();

    public void EnsureBuoyancyIfNeeded() => Construct?.EnsureBuoyancyIfNeeded();

    public void ServerDespawn() => Construct?.ServerDespawn();

    /// <summary>Legacy shim: adds a block at the cell its world position lands in.</summary>
    public void AttachBlock(BaseBlock block)
    {
        if (block == null || Construct == null) return;

        Vector3 worldPos = block.transform.position;
        Quaternion worldRot = block.transform.rotation;

        Construct.AddBlock(
            block,
            Construct.WorldToCell(worldPos),
            Quaternion.Inverse(transform.rotation) * worldRot);
    }

    /// <summary>Legacy shim: takes a block out of whatever construct owns it.</summary>
    public static void DetachBlock(BaseBlock block)
    {
        if (block == null) return;

        Vector3 wp = block.transform.position;
        Quaternion wr = block.transform.rotation;

        block.construct?.RemoveBlock(block);
        ConstructRegistry.Unregister(block);

        FishNet.Object.NetworkObject nob = block.GetComponent<FishNet.Object.NetworkObject>();
        if (FishNet.InstanceFinder.IsServerStarted && nob != null && nob.IsSpawned)
            nob.UnsetParent();
        else
            block.transform.SetParent(null);

        block.transform.SetPositionAndRotation(wp, wr);
    }
}
