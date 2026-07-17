// Scripts/Vehicle/MountJointBlock.cs
//
// Base class for parts that create a REAL physics joint between two block
// groups (bearings rotate, suspensions spring). Scrap Mechanic style:
//
//   • The part mounts on the face it was placed against (local -Y side) and
//     belongs to that body. Placement auto-orients it (BuildingSystem uses
//     GridSnap.GetFaceRotation for MountJointBlocks).
//   • The grid cell on its local +Y side ("mount child") is split off into a
//     separate rigidbody: ConnectivityChecker/BlockPlacer skip the structural
//     link across that face via SplitsLink().
//   • After every structural resolve the part (re)creates its joint between
//     the two bodies. Joints exist on the server only — clients see the
//     resulting motion through synced block transforms.
//   • WHEELS are exempt: mounted on a bearing/suspension they stay rigid,
//     because they already simulate their own suspension + drive forces.
using UnityEngine;

public abstract class MountJointBlock : VehiclePart
{
    /// <summary>World-space mount axis (child side = local +Y).</summary>
    public Vector3 MountAxis => transform.up;

    /// <summary>Center of the grid cell that gets jointed (above the part).</summary>
    public Vector3 ChildCellCenter => transform.position + MountAxis * GridSnap.GridSize;

    protected Joint joint;              // HingeJoint / ConfigurableJoint (server only)
    protected Rigidbody childRb;        // body of the split-off cluster
    protected BaseBlock childBlock;     // the block in the child cell (for visuals)

    // ══════════════════════════════════════════════════════════════════════════
    //  Structural split (used by ConnectivityChecker & BlockPlacer)
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// True if the structural link a↔b crosses a joint-part's child face and
    /// must NOT be created (so the child side becomes its own rigidbody).
    /// </summary>
    public static bool SplitsLink(BaseBlock a, BaseBlock b) =>
        (a is MountJointBlock ma && ma.IsMountChild(b)) ||
        (b is MountJointBlock mb && mb.IsMountChild(a));

    public bool IsMountChild(BaseBlock other)
    {
        if (other == null || other == this) return false;
        if (other is WheelBlock) return false;    // wheels stay rigidly mounted

        Vector3 diff = other.transform.position - transform.position;
        return diff.magnitude < GridSnap.GridSize * 1.5f &&
               Vector3.Dot(diff.normalized, MountAxis) > 0.7f;
    }

    /// <summary>The block currently occupying this part's child cell (wheels excluded).</summary>
    public BaseBlock FindMountChild()
    {
        Collider[] hits = Physics.OverlapSphere(
            ChildCellCenter, GridSnap.GridSize * 0.35f, LayerMask.GetMask("Block"));

        foreach (var hit in hits)
        {
            BaseBlock block = GridSnap.FindBlock(hit.transform);
            if (block != null && IsMountChild(block)) return block;
        }
        return null;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Joint lifecycle (server only)
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>Called by ConnectivityChecker after every structural resolve.</summary>
    public static void RefreshAllJoints()
    {
        if (!FishNet.InstanceFinder.IsServerStarted) return;

        foreach (var part in FindObjectsByType<MountJointBlock>(FindObjectsSortMode.None))
            part.RefreshJoint();
    }

    void RefreshJoint()
    {
        BaseBlock child = FindMountChild();
        Rigidbody newChildRb = null;

        if (child != null && child.transform.parent != null)
        {
            DynamicBody body = child.transform.parent.GetComponent<DynamicBody>();
            if (body != null) newChildRb = body.Rb;
        }

        Rigidbody parentRb = BodyRb;   // null when this part's own side is static

        // Child missing, static, or looped back into the same body → no joint.
        if (newChildRb == null || newChildRb == parentRb)
        {
            DestroyJoint();
            return;
        }

        // Existing joint still valid?
        if (joint != null && childRb == newChildRb && joint.connectedBody == parentRb)
            return;

        DestroyJoint();
        childRb = newChildRb;
        childBlock = child;

        joint = CreateJoint(childRb, parentRb);
        joint.enableCollision = false;
        joint.enablePreprocessing = false;
    }

    /// <summary>Create the concrete joint on the child body (anchor/axis at this part).</summary>
    protected abstract Joint CreateJoint(Rigidbody child, Rigidbody parent);

    protected void DestroyJoint()
    {
        if (joint != null) Destroy(joint);
        joint = null;
        childRb = null;
        childBlock = null;
    }

    public override void OnRemoved()
    {
        DestroyJoint();
        base.OnRemoved();
    }
}
