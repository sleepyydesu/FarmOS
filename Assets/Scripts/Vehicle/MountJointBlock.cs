// Scripts/Vehicle/MountJointBlock.cs
//
// Base class for parts that create a REAL physics joint between two
// constructs: bearings rotate, suspensions spring.
//
// WHAT CHANGED, AND WHY THE BLOCKS ON A BEARING NOW ACTUALLY TURN
// ───────────────────────────────────────────────────────────────
// The old version tried to REDISCOVER the split after the fact. Every block in
// the scene was thrown into one flood fill, and the bearing then had to argue
// its child back out of it by cutting a single adjacency link. That works only
// while the block on the disc touches nothing else — the moment it was flush
// against any other part of the chassis (which is most of the time, because a
// flush bearing deliberately leaves no gap) the flood fill welded it straight
// back into the chassis body. The bearing was left with no joint at all, so it
// spun its own disc mesh and nothing else moved. The code even logged the
// reason: "child is in the SAME body as me — the split did not happen".
//
// Now the split is STRUCTURAL AND DECIDED AT PLACEMENT TIME, the way Scrap
// Mechanic does it. A mount owns a child construct outright:
//
//   • The mount sits on a face of its HOST cell, in its host construct's grid.
//   • The cell on its +Y side is the CHILD cell, and it belongs to the mount's
//     own child construct — a separate, always-dynamic construct.
//   • Placing a block there puts it in the child construct. It is never in the
//     host's cell map, so no flood fill can ever merge it back.
//   • The joint is then just "connect these two rigidbodies", and it is
//     rebuilt only when one of those two constructs actually changes.
//
// REST POSE: the first time a child appears the mount records how it sat.
// Putting the creation back on a lift restores that pose, so a vehicle you
// drove around goes back to the orientation it was built in.
//
// ON A LIFT: no joint at all. Everything the lift holds is kinematic and
// pinned, so bearings can't spin and suspensions can't sag while you build.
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

    /// <summary>Mounts keep their own (trigger) collider — they are not merged.</summary>
    public override bool MergesCollider => false;

    /// <summary>Distance from this part to the centre of its child cell.</summary>
    public float MountReach => GridSnap.GridSize * (IsFlushMount ? 0.5f : 1f);

    /// <summary>World-space mount axis (child side = local +Y).</summary>
    public Vector3 MountAxis => transform.up;

    /// <summary>Centre of the grid cell that gets jointed (above the part).</summary>
    public Vector3 ChildCellCenter => transform.position + MountAxis * MountReach;

    /// <summary>Centre of the cell this part is bolted to (below the part).</summary>
    public Vector3 HostCellCenter => transform.position - MountAxis * MountReach;

    // ══════════════════════════════════════════════════════════════════════════
    //  Structure
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>Cell in the HOST construct's grid that this mount is bolted to.</summary>
    [System.NonSerialized] public Vector3Int hostCell;

    /// <summary>Host-grid direction the mount faces (its child side).</summary>
    [System.NonSerialized] public Vector3Int faceDir;

    /// <summary>The cell in the host's grid that the child side occupies.</summary>
    public Vector3Int ChildCellInHostGrid => hostCell + faceDir;

    /// <summary>The block this mount is bolted to.</summary>
    public BaseBlock HostBlock => construct != null ? construct.BlockAt(hostCell) : null;

    /// <summary>Legacy alias.</summary>
    public BaseBlock flushHost => HostBlock;

    /// <summary>
    /// The construct on this mount's child side. Created on demand the first
    /// time something is placed on the mount, and always dynamic — that is the
    /// whole point of a bearing.
    /// </summary>
    [System.NonSerialized] public Construct childConstruct;

    /// <summary>Legacy alias for the first block on the child side.</summary>
    public BaseBlock flushChild => ChildBlock;

    /// <summary>The block sitting directly on the mount, or null.</summary>
    public BaseBlock ChildBlock
    {
        get
        {
            if (childConstruct == null || childConstruct.BlockCount == 0) return null;

            // The cell the child construct was built around is always its own
            // origin cell (see EnsureChildConstruct), so this is a direct hit
            // rather than a search.
            BaseBlock at = childConstruct.BlockAt(Vector3Int.zero);
            if (at != null) return at;

            foreach (var b in childConstruct.Blocks) return b;
            return null;
        }
    }

    /// <summary>
    /// Records where this mount sits in its host's grid. Called by BlockPlacer
    /// the moment the mount is placed, so the structure is known up front
    /// instead of being probed for later.
    /// </summary>
    public void BindToHost(Construct host, Vector3Int cell, Vector3Int dir)
    {
        hostCell = cell;
        faceDir = dir;
        if (host != null && !host.mounts.Contains(this)) host.mounts.Add(this);
    }

    /// <summary>
    /// The child construct, created if it doesn't exist yet. It is spawned at
    /// the child cell's world pose with the mount's orientation, so the block
    /// placed into cell (0,0,0) lands exactly on the disc.
    /// </summary>
    public Construct EnsureChildConstruct()
    {
        if (childConstruct != null) return childConstruct;

        // Aligned with the HOST construct's grid, positioned so the child
        // construct's own cell (0,0,0) is exactly the cell on the disc. A block
        // placed on the mount therefore lands flush and square with the chassis
        // it was built against; the bearing's rotation is then applied by the
        // hinge at runtime instead of being baked into the grid.
        Quaternion frame = construct != null
            ? construct.transform.rotation
            : transform.rotation;

        childConstruct = Construct.ServerCreate(ChildCellCenter, frame, true);

        childConstruct.ParentMount = this;

        // Group the chassis and everything jointed to it under one hierarchy
        // node, so a creation is one object to look at and one thing to save.
        CreationRoot.Join(construct, childConstruct);

        return childConstruct;
    }

    /// <summary>DynamicBody of the child side, or null when it is absent.</summary>
    public DynamicBody CurrentChildBody()
        => childConstruct != null ? childConstruct.GetComponent<DynamicBody>() : null;

    /// <summary>Legacy name kept for callers that just want the child block.</summary>
    public BaseBlock CurrentChild() => ChildBlock;

    /// <summary>The flush mount sitting at this exact world position, or null.</summary>
    public static MountJointBlock FlushMountAt(Vector3 worldPos)
    {
        float tolSqr = GridSnap.GridSize * 0.2f;
        tolSqr *= tolSqr;

        foreach (var construct in Construct.All)
        {
            if (construct == null) continue;

            foreach (var mount in construct.mounts)
            {
                if (mount == null || !mount.IsFlushMount) continue;
                if ((mount.transform.position - worldPos).sqrMagnitude <= tolSqr)
                    return mount;
            }
        }
        return null;
    }

    /// <summary>Wheels on the child side — the ones a steering bearing aims by hand.</summary>
    public List<WheelBlock> FindMountChildWheels()
    {
        var wheels = new List<WheelBlock>();
        if (childConstruct == null) return wheels;

        foreach (var block in childConstruct.Blocks)
            if (block is WheelBlock w) wheels.Add(w);

        return wheels;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Assembly walking
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>The body this part itself belongs to (the anchor side).</summary>
    public DynamicBody OwnBody => Body;

    public static MountJointBlock MountHolding(DynamicBody body) =>
        body != null ? body.ParentMount : null;

    /// <summary>Walks up through the joints to the body everything hangs off.</summary>
    public static DynamicBody RootBodyOf(DynamicBody body)
    {
        int guard = 0;
        while (body != null && body.ParentMount != null && guard++ < 32)
        {
            DynamicBody up = body.ParentMount.OwnBody;
            if (up == null || up == body) break;
            body = up;
        }
        return body;
    }

    /// <summary>Root body plus every body joined to it through bearings/suspensions.</summary>
    public static void CollectAssembly(DynamicBody root, List<DynamicBody> into)
    {
        if (root == null || into == null || into.Contains(root)) return;
        into.Add(root);

        Construct c = root.Construct;
        if (c == null) return;

        foreach (var mount in c.mounts)
        {
            if (mount == null) continue;
            CollectAssembly(mount.CurrentChildBody(), into);
        }
    }

    public static void CollectWholeAssembly(DynamicBody any, List<DynamicBody> into)
        => CollectAssembly(RootBodyOf(any), into);

    /// <summary>Mass of the whole sub-assembly hanging off this joint (kg).</summary>
    public float ChildAssemblyMass()
    {
        DynamicBody child = CurrentChildBody();
        if (child == null) return 0f;

        assemblyScratch.Clear();
        CollectAssembly(child, assemblyScratch);

        // BlockMass, not Rb.mass: the rigidbody's mass may be inflated for
        // solver stability, and a bearing's torque budget must be sized from
        // what the build actually weighs.
        float total = 0f;
        foreach (var b in assemblyScratch)
            if (b != null && b.Construct != null) total += b.Construct.BlockMass;

        return total;
    }

    private float creationMassCache;
    private float creationMassExpiry;

    /// <summary>
    /// Total simulated mass (kg) of the whole creation this mount belongs to —
    /// what an impact has behind it. Rb.mass on purpose: that is the mass the
    /// solver moves, mass-ratio floors included.
    /// </summary>
    public float CreationMass()
    {
        if (Time.time < creationMassExpiry) return creationMassCache;
        creationMassExpiry = Time.time + 1f;

        assemblyScratch.Clear();
        CollectWholeAssembly(OwnBody != null ? OwnBody : CurrentChildBody(), assemblyScratch);

        float total = 0f;
        foreach (var b in assemblyScratch)
            if (b != null && b.Rb != null) total += b.Rb.mass;

        creationMassCache = Mathf.Max(1f, total);
        return creationMassCache;
    }

    private static readonly List<DynamicBody> assemblyScratch = new();
    private static readonly List<Construct> refreshScratch = new();

    // ══════════════════════════════════════════════════════════════════════════
    //  Rest pose
    // ══════════════════════════════════════════════════════════════════════════

    [System.NonSerialized] private bool hasRestPose;
    [System.NonSerialized] private Vector3 restLocalPos;
    [System.NonSerialized] private Quaternion restLocalRot;

    private void RecordRestPose()
    {
        if (childConstruct == null) return;

        Vector3 pos = transform.InverseTransformPoint(childConstruct.transform.position);
        Quaternion rot = Quaternion.Inverse(transform.rotation) * childConstruct.transform.rotation;

        // Never record a pose that is already broken. The watchdog replays this
        // to try to recover a diverging joint — recording a NaN here would turn
        // the repair mechanism into a way of spreading the NaN every 15 frames.
        if (!PhysicsSafety.IsFinite(pos) || !PhysicsSafety.IsFinite(rot))
        {
            Report("refused to record a non-finite rest pose (pos=" + pos + " rot=" + rot + ")");
            return;
        }

        restLocalPos = pos;
        restLocalRot = rot;
        hasRestPose = true;
    }

    /// <summary>
    /// Puts the child side back where it was when this joint was built. Called
    /// by LiftController on capture, so a vehicle picked back up onto a lift
    /// returns to the state it was built in.
    /// </summary>
    public void RestoreRestPose()
    {
        if (!hasRestPose || childConstruct == null) return;

        Vector3 targetPos = transform.TransformPoint(restLocalPos);
        Quaternion targetRot = transform.rotation * restLocalRot;

        // If the MOUNT itself is already non-finite, this would write garbage
        // into a body that may still be healthy.
        if (!PhysicsSafety.IsFinite(targetPos) || !PhysicsSafety.IsFinite(targetRot)) return;

        childConstruct.transform.SetPositionAndRotation(targetPos, targetRot);

        Rigidbody rb = childConstruct.Rb;
        if (rb != null && !rb.isKinematic)
        {
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Joint lifecycle (server only)
    // ══════════════════════════════════════════════════════════════════════════

    protected Joint joint;
    protected Rigidbody childRb;
    protected BaseBlock childBlock;

    [Header("Joint limits")]
    [Tooltip("Force (N) per 25 kg of creation at which this mount's joint snaps. " +
             "Infinity means a diverging constraint has no escape valve and takes " +
             "the creation with it; too low and a part falls off every time you " +
             "clip a tree.")]
    public float jointBreakForce = 500000f;

    [Tooltip("Torque (N·m) per 25 kg of creation at which this mount's joint snaps.")]
    public float jointBreakTorque = 500000f;

    [Tooltip("Biggest multiple of the base limit a heavy creation may reach.")]
    public float maxBreakScale = 100f;

    /// <summary>Logs, once per state change, why each mount did or did not make a joint.</summary>
    public static bool VerboseJoints = true;

    [System.NonSerialized] private string lastReport;

    protected void Report(string reason)
    {
        if (!VerboseJoints || reason == lastReport) return;
        lastReport = reason;
        Debug.Log($"[Mount] {name} @ {transform.position:F2} — {reason}");
    }

    /// <summary>Called after every structural settle.</summary>
    public static void RefreshAllJoints()
    {
        if (!FishNet.InstanceFinder.IsServerStarted) return;

        // Snapshot: refreshing a joint can despawn an emptied child construct,
        // which mutates Construct.All while we are walking it.
        refreshScratch.Clear();
        refreshScratch.AddRange(Construct.All);

        foreach (var construct in refreshScratch)
        {
            if (construct == null) continue;

            for (int i = construct.mounts.Count - 1; i >= 0; i--)
            {
                MountJointBlock mount = construct.mounts[i];
                if (mount == null) { construct.mounts.RemoveAt(i); continue; }
                mount.RefreshJoint();
            }
        }
    }

    /// <summary>Hook for subclasses to re-cache things after a structural rebuild.</summary>
    protected virtual void OnJointRefreshed() { }

    void RefreshJoint()
    {
        // Bisection switch: build no joints at all.
        if (ConstructDebug.NoJoints)
        {
            DestroyJoint();
            return;
        }

        // An empty child construct is just clutter — drop it so the mount reads
        // as "nothing on the disc" rather than "jammed".
        if (childConstruct != null && childConstruct.BlockCount == 0)
        {
            childConstruct.ServerDespawn();
            childConstruct = null;
            hasRestPose = false;
        }

        BaseBlock child = ChildBlock;

        // On a lift, everything is kinematic and pinned — a joint would only
        // fight the hold and bake in whatever pose it was created at.
        if (LiftController.IsHeld(this) || (child != null && LiftController.IsHeld(child)))
        {
            Report("no joint: still held by a lift");
            DestroyJoint();
            childBlock = child;
            OnJointRefreshed();
            return;
        }

        if (child == null)
        {
            Report("no joint: nothing on the mount");
            DestroyJoint();
            OnJointRefreshed();
            return;
        }

        if (!hasRestPose) RecordRestPose();

        Rigidbody newChildRb = childConstruct != null ? childConstruct.Rb : null;
        Rigidbody parentRb = BodyRb;   // null when this mount's own side is static

        // A body jointed to ITSELF is undefined in PhysX and produces NaN
        // immediately. The pre-rework code checked for this ("looped back into
        // the same body") and the rewrite dropped it — restored here, because
        // it costs one comparison and the failure mode is catastrophic.
        if (parentRb != null && newChildRb == parentRb)
        {
            Report("no joint: the child resolves to the SAME rigidbody as me — "
                   + "refusing to joint a body to itself");
            DestroyJoint();
            OnJointRefreshed();
            return;
        }

        if (newChildRb == null)
        {
            Report("no joint: child construct has no Rigidbody (it should always be dynamic)");
            DestroyJoint();
            OnJointRefreshed();
            return;
        }

        // Existing joint still valid, and still anchored at this mount? The
        // anchor lives in the child's LOCAL space, so a construct that was
        // re-centred silently slides its anchor off the bearing.
        if (joint != null && childRb == newChildRb && joint.connectedBody == parentRb &&
            (childRb.transform.TransformPoint(joint.anchor) - transform.position).sqrMagnitude
                < 0.0004f)
            return;

        DestroyJoint();

        childRb = newChildRb;
        childBlock = child;

        // Belt and braces: DestroyJoint only cleared the body we were attached
        // to LAST time. If the child body changed, the new one may still carry a
        // joint from an earlier structure, and two joints on one body is what
        // sends the solver to NaN.
        RemoveJointsOn(childRb);

        joint = CreateJoint(childRb, parentRb);
        joint.enableCollision = false;

        // Preprocessing ON. It was disabled here, which is the opposite of what
        // a bearing needs: preprocessing is precisely the stage that keeps a
        // joint between very unequal masses from overshooting. Combined with the
        // mass-ratio floor in Construct, this is what stops a 2 kg knuckle on an
        // 800 kg chassis from diverging.
        joint.enablePreprocessing = true;

        // Finite break limits. Unity defaults these to Infinity, so a joint
        // being asked for an impossible force has nowhere to go but louder — it
        // escalates until the solver diverges and the whole creation goes
        // non-finite. With a ceiling, the part breaks off instead: survivable,
        // recoverable, and exactly what a build game should do under absurd
        // load. Construct.OnJointBreak logs the force it broke at, which also
        // tells us whether the joint was the thing under strain.
        // Scaled by the whole CREATION's simulated mass, not by the little body
        // on the disc. An impact arrives through the vehicle: a 450 kg car
        // hitting a tree at 22 m/s put 4.8e5 N through a steering hinge whose
        // child weighs 44 kg — measured, and exactly the old flat limit, so the
        // steering column tore off on every crash. Sizing the limit to what the
        // creation can throw at the joint keeps a part attached through a normal
        // prang while still leaving a finite escape valve for a diverging
        // constraint (which reaches values no collision ever will).
        ApplyBreakLimits();

        // Validate what we just built. A joint with a zero-length axis or a
        // non-finite anchor is accepted silently by Unity and then hands PhysX
        // an unsolvable constraint, which shows up as the whole island going
        // NaN in one step with nothing obviously wrong anywhere.
        if (!IsJointSane(joint))
        {
            Report("REFUSED a degenerate joint (anchor=" + joint.anchor
                   + " axis=" + joint.axis + ") — a joint like this makes PhysX "
                   + "produce NaN on the next step");
            DestroyJoint();
            OnJointRefreshed();
            return;
        }

        // A vehicle is a chain of joints; give the jointed bodies a bigger
        // iteration budget than the scene default. This alone kills most jitter.
        childRb.solverIterations = Mathf.Max(childRb.solverIterations, 24);
        childRb.solverVelocityIterations = Mathf.Max(childRb.solverVelocityIterations, 12);
        if (parentRb != null)
        {
            parentRb.solverIterations = Mathf.Max(parentRb.solverIterations, 24);
            parentRb.solverVelocityIterations = Mathf.Max(parentRb.solverVelocityIterations, 12);
        }

        if (childConstruct != null)
        {
            childConstruct.ParentMount = this;
            CreationRoot.Join(construct, childConstruct);

            // Now that it has a parent to be measured against, re-derive its
            // mass so the joint mass-ratio floor actually gets applied. Until
            // this point ParentMount may have been unset, or the whole assembly
            // kinematic on a lift, either of which skips the clamp.
            childConstruct.RefreshMass();

            // The child is flush against the chassis by design — without this it
            // would grind to a halt against it a few degrees into the first turn.
            childConstruct.RefreshCollisionIgnores();
        }

        Report($"JOINT OK: child={child.name} childBody={childRb.name} " +
               $"parentBody={(parentRb != null ? parentRb.name : "STATIC/world")} " +
               $"childMass={childRb.mass:F1}kg");

        OnJointRefreshed();
    }

    /// <summary>
    /// Cuts this mount's joint and gives up its child. Used by the NaN watchdog
    /// as a last resort: a limb that falls off is recoverable, a hung editor is
    /// not.
    /// </summary>
    public void BreakJoint()
    {
        // DEFERRED destruction here, unlike RefreshJoint. BreakJoint is called
        // from Construct.OnJointBreak, which is a physics contact callback, and
        // Unity flatly refuses DestroyImmediate inside one:
        //
        //   "Destroying components immediately is not permitted during physics
        //    trigger/contact ... callbacks. You must use Destroy instead."
        //
        // The refusal is not cosmetic — the component SURVIVES, so the husk of a
        // broken joint stayed on the body. Deferring is safe in this path because
        // BreakJoint gives the child up rather than replacing the joint, so there
        // is no window where two live joints share one rigidbody (which is the
        // only reason RefreshJoint needs DestroyImmediate at all).
        DestroyJoint(immediate: false);

        if (childConstruct != null)
        {
            childConstruct.ParentMount = null;

            // It is not part of this creation any more — say so, or the
            // hierarchy claims a limb that is already tumbling away.
            childConstruct.creation?.Remove(childConstruct);
            childConstruct = null;
        }

        hasRestPose = false;
    }

    // ═══════════════════════════════════════════════════════════════════════════
    //  Joint load telemetry
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Peak constraint force this joint has carried, and the state it was in at
    /// that moment.
    ///
    /// A break report on its own says a joint failed, not what was pushing on it
    /// — and the two candidates look identical from the wreckage. An IMPACT
    /// spike is brief and arrives with the child moving fast. A STATIC overload
    /// is steady, arrives with the child barely moving, and rises to whatever
    /// ceiling we allow (which is exactly what raising the break limit from
    /// 500 kN to ~650 kN showed: the reported break force rose with it, from
    /// 5.2e5 to 7.0e5, because the joint was carrying the limit rather than
    /// failing on a spike). Recording the peak WITH the child's speed separates
    /// them without another guess.
    /// </summary>
    public float PeakJointForce { get; private set; }
    private string peakContext;

    /// <summary>
    /// Sizes this joint's break limits from the whole creation's mass.
    ///
    /// Re-applied periodically, not just when the joint is made: masses are
    /// finalised in a batched LateUpdate, so at joint-creation time the walk
    /// returns a placeholder (a 450 kg car measured 26 kg, leaving the joint on
    /// the un-scaled limit — which is exactly the limit that kept snapping).
    /// </summary>
    public void ApplyBreakLimits()
    {
        if (joint == null) return;

        float carried = Mathf.Max(1f, CreationMass());
        float scale = Mathf.Clamp(carried / 25f, 1f, Mathf.Max(1f, maxBreakScale));

        joint.breakForce = jointBreakForce * scale;
        joint.breakTorque = jointBreakTorque * scale;
    }

    private float nextBreakLimitRefresh;

    /// <summary>
    /// Called once per physics step by the owning Construct. Cheap: two property
    /// reads and a compare.
    /// </summary>
    public void MonitorJointLoad()
    {
        if (joint == null || childRb == null) return;

        if (Time.time >= nextBreakLimitRefresh)
        {
            nextBreakLimitRefresh = Time.time + 1f;
            ApplyBreakLimits();
        }

        float f = joint.currentForce.magnitude;
        if (!PhysicsSafety.IsFinite(f) || f <= PeakJointForce) return;

        PeakJointForce = f;
        peakContext = "childSpeed=" + childRb.linearVelocity.magnitude.ToString("F2")
                    + " m/s childSpin=" + childRb.angularVelocity.magnitude.ToString("F2")
                    + " rad/s childMass=" + childRb.mass.ToString("F1")
                    + " torque=" + joint.currentTorque.magnitude.ToString("E2");
    }

    /// <summary>One-line summary of the worst load this joint has seen.</summary>
    public string DescribePeakLoad() =>
        PeakJointForce <= 0f
            ? "never loaded"
            : "peak=" + PeakJointForce.ToString("E2") + " N (" + peakContext + ")";

    /// <summary>
    /// Whether a freshly created joint is solvable. Unity will happily accept a
    /// zero-length axis or a NaN anchor; PhysX will not, and the failure
    /// surfaces far away from the cause.
    /// </summary>
    private static bool IsJointSane(Joint j)
    {
        if (j == null) return false;

        if (!PhysicsSafety.IsFinite(j.anchor) || !PhysicsSafety.IsFinite(j.connectedAnchor))
            return false;

        if (j is HingeJoint hinge)
            return PhysicsSafety.IsFinite(hinge.axis) && hinge.axis.sqrMagnitude > 1e-6f;

        if (j is ConfigurableJoint cj)
            return PhysicsSafety.IsFinite(cj.axis) && cj.axis.sqrMagnitude > 1e-6f
                && PhysicsSafety.IsFinite(cj.secondaryAxis) && cj.secondaryAxis.sqrMagnitude > 1e-6f;

        return true;
    }

    /// <summary>Create the concrete joint on the child body (anchor/axis at this part).</summary>
    protected abstract Joint CreateJoint(Rigidbody child, Rigidbody parent);

    protected void DestroyJoint(bool immediate = true)
    {
        // DestroyImmediate, NOT Destroy. Destroy() is deferred to the end of the
        // frame, so the old joint was still alive and still constraining the
        // body when CreateJoint added the new one — two hinges on one rigidbody,
        // each pulling it to a slightly different anchor. PhysX cannot satisfy
        // both, the solver diverges, and the whole creation's transform goes
        // NaN. Removing a lift triggered it reliably because releasing the hold
        // refreshes the joints and the structural settle immediately refreshes
        // them again.
        RemoveJointsOn(childRb, immediate);
        if (joint != null) DestroyJointObject(joint, immediate);

        joint = null;
        childRb = null;
        childBlock = null;
    }

    /// <summary>
    /// Clears every joint on a body before a new one is made. A construct can
    /// only ever be ONE mount's child, so it can only ever carry one of these —
    /// anything else on it is a leftover and must go before the next step.
    /// </summary>
    private static void RemoveJointsOn(Rigidbody rb, bool immediate = true)
    {
        if (rb == null) return;

        foreach (var j in rb.GetComponents<Joint>())
            DestroyJointObject(j, immediate);
    }

    private static void DestroyJointObject(Joint j, bool immediate = true)
    {
        if (j == null) return;

        // A joint being torn down from inside a physics callback must go through
        // the deferred path; see BreakJoint for why the distinction matters.
        if (immediate && Application.isPlaying) DestroyImmediate(j);
        else Destroy(j);
    }

    public override void OnRemoved()
    {
        DestroyJoint();

        // The things on this mount have nothing holding them any more — let the
        // child construct fall free rather than leaving it pinned to a ghost.
        if (childConstruct != null)
        {
            childConstruct.ParentMount = null;
            childConstruct = null;
        }

        hasRestPose = false;
        base.OnRemoved();
    }
}
