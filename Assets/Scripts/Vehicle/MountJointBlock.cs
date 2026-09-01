// Scripts/Vehicle/MountJointBlock.cs
//
// Base class for parts that create a REAL physics joint between two block
// groups (bearings rotate, suspensions spring). Scrap Mechanic style:
//
//   • The part mounts on the face it was placed against (local -Y side) and
//     belongs to that body. Placement auto-orients it in the CONSTRUCT'S frame
//     (BuildingSystem uses GridSnap.GetMountRotation), so a part bolted to a
//     tilted body stays square with that body rather than with world axes.
//   • FLUSH mounts (bearings) take no grid cell at all: they sit on the face
//     itself, leaving the host block and the block on the mount adjacent.
//   • The grid cell on its local +Y side ("mount child") is split off into a
//     separate rigidbody: ConnectivityChecker/BlockPlacer skip the structural
//     link across that face via SplitsLink().
//   • After every structural resolve the part (re)creates its joint between
//     the two bodies. Joints exist on the server only — clients see the
//     resulting motion through synced block transforms.
//   • REST POSE: the first time a child appears the part records how that
//     child sat relative to itself. Putting the creation back on a lift
//     restores that pose, so a vehicle you drove around goes back to exactly
//     the orientation it was built in.
//   • ON A LIFT: no joint is created at all. Everything the lift holds is
//     kinematic and pinned, so bearings can't spin and suspensions can't sag
//     while you build. The joint is (re)created at the rest pose on release.
//   • WHEELS are exempt: mounted on a bearing/suspension they stay rigid,
//     because they already simulate their own suspension + drive forces.
using System.Collections.Generic;
using UnityEngine;

public abstract class MountJointBlock : VehiclePart
{
    /// <summary>
    /// Flush ("ghost") mounts sit ON the face between two cells and take no grid
    /// space, so the host block and the block on the mount end up directly
    /// adjacent — no gap, exactly like a Scrap Mechanic bearing. Non-flush
    /// mounts (suspensions) fill a cell of their own.
    /// </summary>
    public virtual bool IsFlushMount => false;

    public override bool OccupiesGridCell => !IsFlushMount;

    /// <summary>Distance from this part to the center of its child cell.</summary>
    public float MountReach => GridSnap.GridSize * (IsFlushMount ? 0.5f : 1f);

    /// <summary>World-space mount axis (child side = local +Y).</summary>
    public Vector3 MountAxis => transform.up;

    /// <summary>Center of the grid cell that gets jointed (above the part).</summary>
    public Vector3 ChildCellCenter => transform.position + MountAxis * MountReach;

    /// <summary>Center of the cell this part is bolted to (below the part).</summary>
    public Vector3 HostCellCenter => transform.position - MountAxis * MountReach;

    protected Joint joint;              // HingeJoint / ConfigurableJoint (server only)
    protected Rigidbody childRb;        // body of the split-off cluster
    protected BaseBlock childBlock;     // the block in the child cell (for visuals)

    // ── Rest pose (the orientation this joint was BUILT in) ───────────────────
    [System.NonSerialized] private BaseBlock restChild;
    [System.NonSerialized] private bool hasRestPose;
    [System.NonSerialized] private Vector3 restChildLocalPos;
    [System.NonSerialized] private Quaternion restChildLocalRot;

    // ══════════════════════════════════════════════════════════════════════════
    //  Flush-mount attachments
    // ══════════════════════════════════════════════════════════════════════════
    //
    // A flush mount joins two blocks that are DIRECTLY adjacent, so "is there a
    // bearing between these two?" can't be answered by looking at the cells
    // alone. Rather than hashing world positions (which drift the moment a
    // creation moves), each mount caches the two blocks it sits between and
    // registers itself on both. ConnectivityChecker refreshes this once per
    // resolve, while every block is guaranteed to be settled.

    [System.NonSerialized] public BaseBlock flushHost;    // the block it's bolted to
    [System.NonSerialized] public BaseBlock flushChild;   // the block riding on it

    /// <summary>Re-derives every flush mount's host/child pair. Call before rebuilding adjacency.</summary>
    public static void RefreshFlushAttachments(List<BaseBlock> allBlocks)
    {
        foreach (var b in allBlocks)
            if (b != null) b.attachedFlushMounts.Clear();

        foreach (var b in allBlocks)
        {
            if (b is not MountJointBlock mount || !mount.IsFlushMount) continue;

            mount.flushHost = mount.FindHostBlock();
            mount.flushChild = mount.FindMountChild();

            if (mount.flushHost != null) mount.flushHost.attachedFlushMounts.Add(mount);
            if (mount.flushChild != null) mount.flushChild.attachedFlushMounts.Add(mount);
        }
    }

    /// <summary>The flush mount sitting at this exact world position, or null.</summary>
    public static MountJointBlock FlushMountAt(Vector3 worldPos)
    {
        float tolerance = GridSnap.GridSize * 0.2f;

        Collider[] hits = Physics.OverlapSphere(
            worldPos, tolerance, LayerMask.GetMask("Block"),
            QueryTriggerInteraction.Collide);

        foreach (var hit in hits)
        {
            if (GridSnap.FindBlock(hit.transform) is not MountJointBlock mount) continue;
            if (!mount.IsFlushMount) continue;

            if ((mount.transform.position - worldPos).sqrMagnitude <= tolerance * tolerance)
                return mount;
        }
        return null;
    }

    /// <summary>The block this part is bolted to (its -Y side).</summary>
    public BaseBlock FindHostBlock()
    {
        Collider[] hits = Physics.OverlapSphere(
            HostCellCenter, GridSnap.GridSize * 0.35f, LayerMask.GetMask("Block"),
            QueryTriggerInteraction.Collide);

        foreach (var hit in hits)
        {
            BaseBlock block = GridSnap.FindBlock(hit.transform);
            if (block != null && block != this && block.OccupiesGridCell) return block;
        }
        return null;
    }

    /// <summary>True when this flush mount is what joins a and b.</summary>
    public bool SeparatesPair(BaseBlock a, BaseBlock b)
    {
        if (!IsFlushMount || flushHost == null || flushChild == null) return false;

        return (a == flushHost && b == flushChild) ||
               (b == flushHost && a == flushChild);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Structural split (used by ConnectivityChecker & BlockPlacer)
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// True if the structural link a↔b crosses a joint-part's child face and
    /// must NOT be created (so the child side becomes its own rigidbody).
    /// </summary>
    public static bool SplitsLink(BaseBlock a, BaseBlock b)
    {
        if (a == null || b == null) return false;

        if (a is MountJointBlock ma && ma.IsMountChild(b)) return true;
        if (b is MountJointBlock mb && mb.IsMountChild(a)) return true;

        // A flush bearing sits ON the face between a and b — they're adjacent
        // cells, but the bearing is what joins them, so the rigid link is cut.
        foreach (var mount in a.attachedFlushMounts)
            if (mount != null && mount.SeparatesPair(a, b)) return true;

        return false;
    }

    public bool IsMountChild(BaseBlock other)
    {
        if (other == null || other == this) return false;
        if (other is WheelBlock) return false;    // wheels stay rigidly mounted

        // Already established as this joint's child — keep it split even after
        // the bearing has rotated it away from the rest cell.
        if (restChild != null && other == restChild) return true;

        Vector3 diff = other.transform.position - transform.position;
        return diff.magnitude < MountReach + GridSnap.GridSize * 0.5f &&
               Vector3.Dot(diff.normalized, MountAxis) > 0.7f;
    }

    /// <summary>The block currently occupying this part's child cell (wheels excluded).</summary>
    public BaseBlock FindMountChild()
    {
        Collider[] hits = Physics.OverlapSphere(
            ChildCellCenter, GridSnap.GridSize * 0.35f, LayerMask.GetMask("Block"),
            QueryTriggerInteraction.Collide);

        foreach (var hit in hits)
        {
            BaseBlock block = GridSnap.FindBlock(hit.transform);
            if (block != null && IsMountChild(block)) return block;
        }
        return null;
    }

    /// <summary>
    /// The block on this joint's child side, tracked across rotation/travel:
    /// the remembered one if it still exists, otherwise whatever occupies the
    /// rest cell right now.
    /// </summary>
    public BaseBlock CurrentChild()
    {
        if (restChild == null) hasRestPose = false;   // child was removed

        BaseBlock found = FindMountChild();
        if (found != null && !hasRestPose) RecordRestPose(found);

        return found != null ? found : restChild;
    }

    /// <summary>DynamicBody of the child side, or null when it is static/absent.</summary>
    public DynamicBody CurrentChildBody()
    {
        BaseBlock child = CurrentChild();
        if (child == null || child.transform.parent == null) return null;

        DynamicBody body = child.transform.parent.GetComponent<DynamicBody>();
        return body != null && body.transform != transform.parent ? body : null;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Rest pose
    // ══════════════════════════════════════════════════════════════════════════

    private void RecordRestPose(BaseBlock child)
    {
        restChild = child;
        restChildLocalPos = transform.InverseTransformPoint(child.transform.position);
        restChildLocalRot = Quaternion.Inverse(transform.rotation) * child.transform.rotation;
        hasRestPose = true;
    }

    /// <summary>
    /// Puts the child side back where it was when this joint was built, moving
    /// the whole child body rigidly. Called by LiftController on capture, so a
    /// vehicle picked back up onto a lift returns to its original state.
    /// </summary>
    public void RestoreRestPose()
    {
        if (restChild == null) { hasRestPose = false; return; }
        if (!hasRestPose) return;

        DynamicBody body = CurrentChildBody();
        if (body == null) return;

        Transform childT = restChild.transform;

        Quaternion targetRot = transform.rotation * restChildLocalRot;
        Vector3 targetPos = transform.TransformPoint(restChildLocalPos);

        Quaternion delta = targetRot * Quaternion.Inverse(childT.rotation);
        Vector3 childPos = childT.position;

        body.transform.SetPositionAndRotation(
            targetPos + delta * (body.transform.position - childPos),
            delta * body.transform.rotation);

        if (body.Rb != null && !body.Rb.isKinematic)
        {
            body.Rb.linearVelocity = Vector3.zero;
            body.Rb.angularVelocity = Vector3.zero;
        }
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
        BaseBlock child = CurrentChild();

        // On a lift, everything is kinematic and pinned — a joint would only
        // fight the hold, and it would bake in whatever pose it was created at.
        // Skip it; the joint is rebuilt at the rest pose when the lift releases.
        if (LiftController.IsHeld(this) || (child != null && LiftController.IsHeld(child)))
        {
            DestroyJoint();
            childBlock = child;
            return;
        }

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
        restChild = null;
        hasRestPose = false;
        base.OnRemoved();
    }
}
