// Scripts/Blocks/Fluid/FluidDock.cs
//
// Wire a fluid port on a vehicle to a fluid port on your base and the vehicle
// pulls itself into alignment, clamps on, and transfers. Server only.
//
// THREE THINGS MAKE THIS SAFE TO DO TO A PHYSICS BODY:
//
// 1. Only a CREATION ROOT ever moves. A root construct has no ParentMount, so
//    MountJointBlock never touches its Rigidbody — and MountJointBlock.DestroyJoint
//    deliberately clears EVERY Joint on a body it owns, which would silently eat
//    a dock joint attached to a bearing's child. Docking a wheel is also just
//    not a thing anyone wants.
//
// 2. One dock per construct. Two FixedJoints on one Rigidbody, each pulling it
//    to a slightly different anchor, is the exact shape of the solver divergence
//    that the building system's invariant 4 exists to prevent.
//
// 3. Alignment is driven by VELOCITY, never by writing the transform. Teleporting
//    a creation into place is one line and looks it: the body arrives with stale
//    contacts, PhysX depenetrates it violently, and anything jointed to it is
//    left behind. Driving the velocity lets the solver carry the wheels, the
//    bearings and whatever is sitting on the flatbed along with it.
//
// Rotation is yaw-only on purpose. Matching the anchor's full orientation would
// roll a vehicle onto its side to meet a port mounted at an angle.
using System.Collections.Generic;
using UnityEngine;

public class FluidDock
{
    private static readonly List<FluidDock> active = new();

    public enum Phase { Approaching, Docked, Blocked }

    public FluidPortBlock a, b;

    /// <summary>The construct being driven into place (always a creation root with a Rigidbody).</summary>
    public Construct mover;
    /// <summary>The construct it is aligning against. May be static.</summary>
    public Construct anchor;
    /// <summary>Whichever port belongs to the mover / the anchor.</summary>
    public FluidPortBlock moverPort, anchorPort;

    public Phase phase = Phase.Approaching;

    private FixedJoint joint;
    private bool moverGravity = true;
    private float approachDeadline;
    private float nextIgnoreRefresh;

    // ── Tuning ────────────────────────────────────────────────────────────────

    const float ApproachGain = 2.2f;      // 1/s on position error
    const float MaxApproachSpeed = 3.5f;  // m/s
    const float AngularGain = 2.5f;       // 1/s on angle error
    const float MaxAngularSpeed = 1.6f;   // rad/s
    const float ArriveDistance = 0.07f;   // m
    const float ArriveAngle = 4f;         // degrees
    const float ApproachTimeout = 6f;     // s before giving up
    const float JointBreakForce = 120000f;

    // ══════════════════════════════════════════════════════════════════════════
    //  Entry point
    // ══════════════════════════════════════════════════════════════════════════

    public static void ServerUpdate(FluidPortBlock pa, FluidPortBlock pb, float dt)
    {
        FluidDock dock = Find(pa, pb);

        if (dock == null)
        {
            dock = TryCreate(pa, pb);
            if (dock == null) return;
            active.Add(dock);
        }

        dock.Step(dt);
    }

    private static FluidDock Find(FluidPortBlock pa, FluidPortBlock pb)
    {
        foreach (var d in active)
            if ((d.a == pa && d.b == pb) || (d.a == pb && d.b == pa)) return d;
        return null;
    }

    /// <summary>Tears down every dock either port is part of. Called on unwire and on removal.</summary>
    public static void DropAllInvolving(FluidPortBlock port)
    {
        for (int i = active.Count - 1; i >= 0; i--)
        {
            if (active[i].a != port && active[i].b != port) continue;
            active[i].Release();
            active.RemoveAt(i);
        }
    }

    public static void Drop(FluidPortBlock pa, FluidPortBlock pb)
    {
        FluidDock d = Find(pa, pb);
        if (d == null) return;
        d.Release();
        active.Remove(d);
    }

    /// <summary>Is this construct already clamped to something?</summary>
    private static bool ConstructIsDocked(Construct c)
    {
        if (c == null) return false;
        foreach (var d in active)
            if (d.phase == Phase.Docked && d.mover == c) return true;
        return false;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Setup
    // ══════════════════════════════════════════════════════════════════════════

    private static FluidDock TryCreate(FluidPortBlock pa, FluidPortBlock pb)
    {
        if (pa == null || pb == null || pa.construct == null || pb.construct == null) return null;

        // Out of range: no dock object at all, so a wire left in place across the
        // map costs nothing until the vehicle is actually driven over.
        if (Vector3.Distance(pa.NozzleTip, pb.NozzleTip) > Mathf.Max(pa.dockRange, pb.dockRange))
            return null;

        Construct ra = CreationRoot.RootConstructOf(pa.construct) ?? pa.construct;
        Construct rb = CreationRoot.RootConstructOf(pb.construct) ?? pb.construct;
        if (ra == rb) return null;        // same creation — nothing to dock

        Construct mover = ChooseMover(ra, rb);

        var dock = new FluidDock
        {
            a = pa,
            b = pb,
            mover = mover,
            anchor = mover == ra ? rb : ra,
            moverPort = mover == ra ? pa : pb,
            anchorPort = mover == ra ? pb : pa,
            approachDeadline = Time.time + ApproachTimeout,
        };

        // Nothing movable: both sides are bolted down. Still a valid dock — it
        // just transfers if the player parked them mouth to mouth themselves.
        if (dock.mover == null || dock.mover.Rb == null)
        {
            dock.mover = null;
            dock.phase = Phase.Blocked;
        }
        else if (ConstructIsDocked(dock.mover))
        {
            // One clamp per body. See note 2 at the top.
            dock.mover = null;
            dock.phase = Phase.Blocked;
        }

        return dock;
    }

    /// <summary>
    /// Picks the side that drives itself into place: the one that can move, is
    /// not pinned on a lift, and is lighter if both qualify.
    /// </summary>
    private static Construct ChooseMover(Construct ra, Construct rb)
    {
        bool da = ra != null && ra.Rb != null && !ra.IsHeldByLift && ra.ParentMount == null;
        bool db = rb != null && rb.Rb != null && !rb.IsHeldByLift && rb.ParentMount == null;

        if (da && !db) return ra;
        if (db && !da) return rb;
        if (!da && !db) return null;

        return ra.BlockMass <= rb.BlockMass ? ra : rb;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Per-step
    // ══════════════════════════════════════════════════════════════════════════

    private void Step(float dt)
    {
        if (!Valid()) { Release(); active.Remove(this); return; }

        switch (phase)
        {
            case Phase.Approaching: StepApproach(dt); break;
            case Phase.Docked: StepDocked(dt); break;
            case Phase.Blocked: StepBlocked(dt); break;
        }
    }

    private bool Valid()
    {
        if (a == null || b == null) return false;
        if (!a.IsConnectedTo(b)) return false;
        if (anchorPort == null || anchorPort.construct == null) return false;
        return true;
    }

    private void StepApproach(float dt)
    {
        if (mover == null || mover.Rb == null) { phase = Phase.Blocked; return; }

        // A lift grabbed it mid-approach — let go rather than fight the lift.
        if (mover.IsHeldByLift) { RestoreGravity(); phase = Phase.Blocked; return; }

        ComputeTarget(out Vector3 targetPos, out Quaternion targetRot);

        Rigidbody rb = mover.Rb;
        if (rb.isKinematic) { phase = Phase.Blocked; return; }

        if (moverGravity)
        {
            // Gravity and the approach controller pull in different directions;
            // leaving it on makes the vehicle sag away from the port every step.
            moverGravity = false;
            rb.useGravity = false;
        }

        Vector3 posErr = targetPos - rb.position;

        Quaternion rotErr = targetRot * Quaternion.Inverse(rb.rotation);
        rotErr.ToAngleAxis(out float angleDeg, out Vector3 axis);
        if (angleDeg > 180f) angleDeg -= 360f;
        if (float.IsNaN(axis.x) || axis.sqrMagnitude < 1e-6f) { axis = Vector3.up; angleDeg = 0f; }

        bool arrived = posErr.magnitude <= ArriveDistance && Mathf.Abs(angleDeg) <= ArriveAngle;

        if (arrived)
        {
            Clamp();
            return;
        }

        if (Time.time > approachDeadline)
        {
            // Something is in the way, or the vehicle cannot reach. Stop shoving
            // it — a dock that silently grinds a creation into a wall forever is
            // worse than one that gives up and says so.
            RestoreGravity();
            phase = Phase.Blocked;
            Debug.Log($"[FluidDock] {moverPort.name} could not reach {anchorPort.name} " +
                      $"(off by {posErr.magnitude:0.00}m / {Mathf.Abs(angleDeg):0}°). Park closer.");
            return;
        }

        rb.linearVelocity = Vector3.ClampMagnitude(posErr * ApproachGain, MaxApproachSpeed);
        rb.angularVelocity = Vector3.ClampMagnitude(
            axis.normalized * (angleDeg * Mathf.Deg2Rad * AngularGain), MaxAngularSpeed);
    }

    /// <summary>
    /// Where the mover's root has to end up so the two nozzles meet.
    ///
    /// The two port blocks finish exactly one cell apart along the anchor's
    /// outward axis (plus the gap), facing each other — the same relationship
    /// two blocks placed side by side have, which is what makes it look docked
    /// rather than merely nearby.
    /// </summary>
    private void ComputeTarget(out Vector3 targetPos, out Quaternion targetRot)
    {
        Transform root = mover.transform;

        Vector3 anchorFwd = anchorPort.Outward;

        // Yaw-only correction: match headings on the ground plane and leave
        // pitch and roll alone, so nothing tips over to meet an angled port.
        Vector3 from = Vector3.ProjectOnPlane(moverPort.Outward, Vector3.up);
        Vector3 to = Vector3.ProjectOnPlane(-anchorFwd, Vector3.up);

        Quaternion yaw = (from.sqrMagnitude > 1e-4f && to.sqrMagnitude > 1e-4f)
            ? Quaternion.FromToRotation(from.normalized, to.normalized)
            : Quaternion.identity;

        targetRot = yaw * root.rotation;

        float reach = GridSnap.GridSize + Mathf.Max(0f, moverPort.dockGap);
        Vector3 targetPortPos = anchorPort.transform.position + anchorFwd * reach;

        // The port sits at a fixed offset inside the creation; rotate that
        // offset by the same yaw so position and rotation agree.
        Vector3 portOffset = moverPort.transform.position - root.position;
        targetPos = targetPortPos - yaw * portOffset;
    }

    private void Clamp()
    {
        Rigidbody rb = mover.Rb;
        if (rb == null) { phase = Phase.Blocked; return; }

        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;

        // Never leave two joints on one body, even for a frame — DestroyImmediate,
        // not Destroy, for exactly the reason MountJointBlock does the same.
        if (joint != null) Object.DestroyImmediate(joint);

        joint = mover.gameObject.AddComponent<FixedJoint>();
        joint.connectedBody = anchor != null ? anchor.Rb : null;   // null = pinned to the world
        joint.breakForce = JointBreakForce;
        joint.breakTorque = JointBreakForce;
        joint.enableCollision = false;
        joint.enablePreprocessing = false;

        RestoreGravity();
        ApplyCollisionIgnore();

        phase = Phase.Docked;
    }

    private void StepDocked(float dt)
    {
        // The joint can be broken by a hard knock (breakForce) or by a rebuild.
        if (joint == null)
        {
            phase = Phase.Approaching;
            approachDeadline = Time.time + ApproachTimeout;
            return;
        }

        // Physics.IgnoreCollision is forgotten whenever a collider is disabled or
        // recreated, and ConstructColliders pools and rebuilds them constantly —
        // so this has to be re-applied, not set once.
        if (Time.time >= nextIgnoreRefresh)
        {
            nextIgnoreRefresh = Time.time + 0.5f;
            ApplyCollisionIgnore();
        }

        Pump(dt);
    }

    /// <summary>
    /// Neither side can move (both bolted down, or one already clamped
    /// elsewhere). Still transfer, but only if the player lined them up.
    /// </summary>
    private void StepBlocked(float dt)
    {
        if (Vector3.Distance(a.NozzleTip, b.NozzleTip) > 0.6f) return;
        Pump(dt);
    }

    private void Pump(float dt)
    {
        int dir = FluidPortBlock.FlowDirection(a, b);
        if (dir == 0) return;

        FluidPortBlock from = dir > 0 ? a : b;
        FluidPortBlock to = dir > 0 ? b : a;

        // The port is a tank BLOCK; the container is the merged box it belongs
        // to. Transferring "between the ports" would move fluid between two
        // single cells of two tanks, which is not what a dock does.
        FluidTankGroup src = from.ServedTank;
        FluidTankGroup dst = to.ServedTank;
        if (src == null || dst == null || src == dst) return;

        float rate = Mathf.Min(from.transferRate, to.transferRate);
        FluidContainerExtensions.Transfer(src, dst, rate * dt);
    }

    private void ApplyCollisionIgnore()
    {
        if (mover == null || anchor == null) return;
        mover.IgnoreCollisionWith(anchor);
    }

    private void RestoreGravity()
    {
        if (moverGravity) return;
        moverGravity = true;
        if (mover != null && mover.Rb != null) mover.Rb.useGravity = true;
    }

    /// <summary>Undock: drop the joint and hand the body back to physics.</summary>
    private void Release()
    {
        if (joint != null)
        {
            Object.DestroyImmediate(joint);
            joint = null;
        }
        RestoreGravity();
        phase = Phase.Approaching;
    }

    // ── Status, for the F-menu ────────────────────────────────────────────────

    public static Phase? StatusOf(FluidPortBlock port)
    {
        foreach (var d in active)
            if (d.a == port || d.b == port) return d.phase;
        return null;
    }
}
