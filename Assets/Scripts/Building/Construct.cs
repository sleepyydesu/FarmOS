// Scripts/Building/Construct.cs
//
// A CONSTRUCT is one coherent assembly of blocks: a farm base, a vehicle
// chassis, the arm bolted to a bearing. It is the unit the rest of the game
// reasons about, and it replaces the old "loose blocks in the scene, ask PhysX
// where everything is" model.
//
// Scrap Mechanic's model, and now ours:
//
//   • ONE integer grid per construct. Every block knows its cell; adjacency is
//     a dictionary lookup, never a physics query. Placing a block used to run
//     FindObjectsByType<BaseBlock>() plus an OverlapSphere per face per block
//     across the WHOLE SCENE — that is what made building lag.
//
//   • ONE set of colliders per construct, greedily merged into as few boxes as
//     possible (see ConstructColliders). A 400-block base is a handful of box
//     colliders, not 400 of them.
//
//   • STATIC constructs have NO RIGIDBODY AT ALL. A base sitting on the ground
//     costs PhysX nothing but its (merged, static) collider geometry. Only
//     things that actually have to move — a creation in the air, the child side
//     of a bearing or suspension — get a Rigidbody.
//
//   • Blocks are plain children with localPosition = cell * GridSize. Their own
//     colliders are disabled (see BaseBlock.MergesCollider) because the
//     construct provides the collision.
//
// NETWORKING: the construct is the NetworkObject that moves; blocks nest under
// it with FishNet runtime parenting exactly as before, so clients see the same
// hierarchy and a moving construct replicates once instead of per block.
using System.Collections.Generic;
using FishNet;
using FishNet.Object;
using UnityEngine;

[DisallowMultipleComponent]
public class Construct : NetworkBehaviour
{
    // ── Cell map ──────────────────────────────────────────────────────────────

    private readonly Dictionary<Vector3Int, BaseBlock> cells = new();

    /// <summary>Mounts (bearings/suspensions) that belong to this construct.</summary>
    public readonly List<MountJointBlock> mounts = new();

    /// <summary>Every block in this construct, in no particular order.</summary>
    public IEnumerable<BaseBlock> Blocks => cells.Values;

    public int BlockCount => cells.Count;

    /// <summary>Live registry of every construct, so nothing has to scan the scene.</summary>
    public static readonly List<Construct> All = new();

    // ── Physics ───────────────────────────────────────────────────────────────

    /// <summary>Rigidbody, or null when this construct is anchored to the world.</summary>
    public Rigidbody Rb { get; private set; }

    /// <summary>True when this construct has no Rigidbody: it is part of the world.</summary>
    public bool IsStatic => Rb == null;

    /// <summary>
    /// The bearing/suspension this construct hangs off, or null for a root
    /// construct. Set by MountJointBlock when it takes ownership of a child.
    /// </summary>
    [System.NonSerialized] public MountJointBlock ParentMount;

    /// <summary>True while a lift is holding this construct frozen for building.</summary>
    public bool IsHeldByLift
    {
        get => isHeldByLift;
        set
        {
            if (isHeldByLift == value) return;
            isHeldByLift = value;

            // Being picked up or released changes what the solver has to cope
            // with, so the mass properties are re-derived on the transition.
            MarkMassDirty();
        }
    }

    private bool isHeldByLift;

    /// <summary>
    /// The creation container grouping this construct with the ones it is
    /// jointed to, or null for a lone construct. See CreationRoot.
    /// </summary>
    [System.NonSerialized] public CreationRoot creation;

    private ConstructColliders colliders;
    private DynamicBody dynamicBody;
    private BuoyancyBody buoyancy;

    private bool cellsDirty;
    private bool massDirty;

    // ══════════════════════════════════════════════════════════════════════════
    //  Lifecycle
    // ══════════════════════════════════════════════════════════════════════════

    private void Awake()
    {
        Rb = GetComponent<Rigidbody>();
        colliders = GetComponent<ConstructColliders>();
        if (colliders == null) colliders = gameObject.AddComponent<ConstructColliders>();
        dynamicBody = GetComponent<DynamicBody>();
        buoyancy = GetComponent<BuoyancyBody>();
    }

    private void OnEnable()  { if (!All.Contains(this)) All.Add(this); }

    private void OnDisable()
    {
        All.Remove(this);

        // Let the creation dissolve when its last body goes.
        if (creation != null) creation.Prune();
    }

    public override void OnStartClient()
    {
        // Clients never simulate: the server's NetworkTransform drives us.
        if (!IsServerStarted && Rb != null) Rb.isKinematic = true;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  First-failure capture
    // ══════════════════════════════════════════════════════════════════════════
    //
    // Once one body in a jointed island blows up, every body attached to it
    // follows within a frame or two — so by the time anything is inspected they
    // are ALL bad and the wreckage says nothing about who went first. This
    // records a full snapshot of the first construct to lose a finite value in
    // the session, taken in FixedUpdate (closer to the physics step than
    // LateUpdate) and including the PREVIOUS step's velocity.
    //
    // That last number is the one that settles it: a velocity that was already
    // large and climbing means something is applying a real force; a jump
    // straight from near-zero to non-finite in a single step means the
    // constraint solver itself diverged.

    /// <summary>Snapshot of the first construct to go non-finite. Null until then.</summary>
    public static string FirstFailure { get; private set; }

    private static bool firstFailureCaptured;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetDiagnostics()
    {
        FirstFailure = null;
        firstFailureCaptured = false;
    }

    [System.NonSerialized] public Vector3 prevVel, prevAngVel;

    private void FixedUpdate()
    {
        if (Rb == null || !InstanceFinder.IsServerStarted) return;

        if (!firstFailureCaptured &&
            !(IsFinite(Rb.linearVelocity) && IsFinite(Rb.angularVelocity) &&
              IsFinite(transform.position) && IsFinite(transform.rotation)))
        {
            CaptureFirstFailure();
        }

        // Track what each joint on this construct is actually carrying, so a
        // break report can say whether it was an impact or a standing load.
        for (int i = 0; i < mounts.Count; i++)
            if (mounts[i] != null) mounts[i].MonitorJointLoad();

        prevVel = Rb.linearVelocity;
        prevAngVel = Rb.angularVelocity;
    }

    private void CaptureFirstFailure()
    {
        firstFailureCaptured = true;

        // Built with plain concatenation rather than interpolation: this string
        // is only ever read by a human in the console, and keeping it free of
        // nested quotes and escapes makes it much harder to break.
        string jointInfo = "none";
        foreach (var j in GetComponents<Joint>())
        {
            jointInfo = j.GetType().Name
                      + " force=" + j.currentForce.magnitude.ToString("E2")
                      + " torque=" + j.currentTorque.magnitude.ToString("E2")
                      + " connected=" + (j.connectedBody != null ? j.connectedBody.name : "world");
            break;
        }

        Rigidbody prb = ParentMount != null ? ParentMount.BodyRb : null;

        string parentInfo = prb == null
            ? "static/world"
            : prb.name + " mass=" + prb.mass.ToString("F1")
              + " vel=" + prb.linearVelocity.magnitude.ToString("F1")
              + " kinematic=" + prb.isKinematic;

        FirstFailure = string.Join("\n", new[]
        {
            "FIRST FAILURE at t=" + Time.time.ToString("F2") + " on '" + name + "'",

            "  PREVIOUS step : vel=" + prevVel.magnitude.ToString("E3")
                + " angVel=" + prevAngVel.magnitude.ToString("E3"),

            "  THIS step     : vel=" + Rb.linearVelocity + " angVel=" + Rb.angularVelocity,

            "  pose          : pos=" + transform.position + " rot=" + transform.rotation,

            "  body          : rbMass=" + Rb.mass.ToString("F1")
                + " blockMass=" + BlockMass.ToString("F1")
                + " inertia=" + Rb.inertiaTensor
                + " com=" + Rb.centerOfMass
                + " kinematic=" + Rb.isKinematic,

            "  structure     : cells=" + cells.Count + " mounts=" + mounts.Count
                + " heldByLift=" + IsHeldByLift
                + " mount=" + (ParentMount != null ? ParentMount.name : "<root>"),

            "  parent body   : " + parentInfo,
            "  joint         : " + jointInfo,

            // Everything in the scene at this instant. All bodies in one solver
            // island go NaN in the SAME step, so "first detected" is not the
            // same as "first caused" — this shows whether the whole creation
            // went at once (a joint or an injected NaN) or one body led (a
            // force on that body).
            "  --- all constructs at this instant ---",
            IslandSnapshot(),

            "  physics firewall: " +
                (PhysicsSafety.FirstRejection ?? "no bad values caught (the NaN did not come through AddForce)")
        });


        Debug.LogError("[Construct] " + FirstFailure);
    }

    /// <summary>One line per construct: is it finite, and how fast is it moving.</summary>
    private static string IslandSnapshot()
    {
        var sb = new System.Text.StringBuilder();

        foreach (var c in All)
        {
            if (c == null) continue;

            bool ok = c.Rb == null ||
                      (IsFinite(c.Rb.linearVelocity) && IsFinite(c.Rb.angularVelocity) &&
                       IsFinite(c.transform.position));

            sb.Append("      ").Append(ok ? "OK  " : "BAD ")
              .Append(c.name)
              .Append(" cells=").Append(c.BlockCount)
              .Append(" mass=").Append(c.Rb != null ? c.Rb.mass.ToString("F0") : "-")
              // PREVIOUS-step velocity for every body, not just the one that
              // noticed. Whichever body was already moving absurdly fast on the
              // step BEFORE the failure is the cause; the rest are consequences.
              .Append(" prevVel=").Append(c.prevVel.magnitude.ToString("E2"))
              .Append(" prevAng=").Append(c.prevAngVel.magnitude.ToString("E2"))
              .Append(" vel=").Append(c.Rb != null ? c.Rb.linearVelocity.magnitude.ToString("E2") : "-")
              .Append(" mount=").Append(c.ParentMount != null ? c.ParentMount.name : "<root>")
              .Append('\n');
        }

        return sb.ToString().TrimEnd();
    }

    private void LateUpdate()
    {
        // Structural edits during a frame are batched into ONE collider rebuild
        // and ONE mass recalculation. Dragging out a 200-block wall used to do
        // both 200 times.
        if (cellsDirty)
        {
            cellsDirty = false;

            if (!ConstructDebug.NoMergedColliders) colliders.Rebuild(this);

            // The rebuild created/re-enabled colliders, which clears any ignore
            // they had. Re-apply before the next physics step.
            if (!ConstructDebug.NoCollisionIgnores) RefreshCollisionIgnores();
        }

        if (massDirty)
        {
            massDirty = false;
            RefreshMass();
        }

        GuardAgainstNaN();
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  NaN watchdog
    // ══════════════════════════════════════════════════════════════════════════
    //
    // A diverging solver step poisons a Rigidbody's pose with NaN, and because
    // every block is a child of the construct the whole creation disappears —
    // usually reported as a wall of "Invalid AABB" from the renderer, which says
    // nothing about the cause. The causes get fixed as they are found; this
    // turns any that remain into a recoverable hiccup with a log line naming the
    // construct, instead of a creation that is silently gone for good.

    private Vector3 lastGoodPosition;
    private Quaternion lastGoodRotation = Quaternion.identity;
    private bool hasGoodPose;
    private int nanStreak;

    /// <summary>Consecutive frames this construct has come back non-finite.</summary>
    public int NaNStreak => nanStreak;

    private static bool IsFinite(Vector3 v) =>
        !(float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z) ||
          float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z));

    private static bool IsFinite(Quaternion q) =>
        !(float.IsNaN(q.x) || float.IsNaN(q.y) || float.IsNaN(q.z) || float.IsNaN(q.w)) &&
        (q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w) > 0.0001f;

    /// <summary>Mass and kinematic state of the body on the other side of our joint.</summary>
    private string ParentMassDebug()
    {
        Rigidbody p = ParentMount != null ? ParentMount.BodyRb : null;
        if (p == null) return "<static/world>";

        return $"{p.mass:F0}kg(kin={p.isKinematic}) ratio={p.mass / Mathf.Max(0.01f, Rb != null ? Rb.mass : 1f):F0}:1";
    }

    private void GuardAgainstNaN()
    {
        if (!InstanceFinder.IsServerStarted) return;

        Vector3 pos = transform.position;
        Quaternion rot = transform.rotation;

        if (IsFinite(pos) && IsFinite(rot))
        {
            lastGoodPosition = pos;
            lastGoodRotation = rot;
            hasGoodPose = true;
            nanStreak = 0;
            return;
        }

        nanStreak++;

        if (nanStreak == 1)
            Debug.LogError($"[Construct] {name} went non-finite (pos={pos}, rot={rot}). " +
                           $"mass={(Rb != null ? Rb.mass : 0f):F1} " +
                           $"inertia={(Rb != null ? Rb.inertiaTensor : Vector3.zero)} " +
                           $"kinematic={(Rb != null && Rb.isKinematic)} " +
                           $"cells={cells.Count} " +
                           $"vel={(Rb != null ? Rb.linearVelocity.magnitude : 0f):F0} " +
                           $"angVel={(Rb != null ? Rb.angularVelocity.magnitude : 0f):F0} | " +
                           $"mount={(ParentMount != null ? ParentMount.name : "<none>")} " +
                           $"parentMass={ParentMassDebug()} — restoring last good pose.");

        if (Rb != null)
        {
            Rb.linearVelocity = Vector3.zero;
            Rb.angularVelocity = Vector3.zero;
        }

        transform.SetPositionAndRotation(
            hasGoodPose ? lastGoodPosition : Vector3.up * 5f,
            hasGoodPose ? lastGoodRotation : Quaternion.identity);

        Physics.SyncTransforms();

        // Restoring the pose every frame while the solver keeps re-diverging is
        // how a broken creation ends up HOVERING instead of falling — and the
        // next force big enough (a driver sitting down and the engine spinning
        // up) takes the editor with it. If it will not settle, cut the joint
        // holding it: a limb that falls off is recoverable, a crash is not.
        // Give the solver a real chance to recover before dismembering the
        // creation. Breaking after 10 frames (a sixth of a second) turned every
        // transient into permanently lost wheels, which is a far worse outcome
        // than a brief stutter — and it hid the underlying cause by scattering
        // the evidence. Put the child back on its mount and let it settle.
        if (nanStreak % 15 == 0) ParentMount?.RestoreRestPose();
        if (nanStreak < 300) return;

        Debug.LogError($"[Construct] {name} has been non-finite for {nanStreak} frames " +
                       "(5s) — breaking its joint so it detaches instead of " +
                       "destabilising the whole creation.");

        nanStreak = 0;

        if (ParentMount != null)
        {
            ParentMount.BreakJoint();
            ParentMount = null;
            return;
        }

        // A ROOT construct has no joint of its own, so the old code logged
        // forever and restored the pose every frame — which is what left the
        // chassis hanging motionless in the air instead of falling. The
        // divergence is coming from something hanging off it, so cut those.
        foreach (var mount in mounts)
            if (mount != null) mount.BreakJoint();
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Collision across joints
    // ══════════════════════════════════════════════════════════════════════════
    //
    // A flush bearing leaves its child block directly touching the block it is
    // bolted to. Rotating a cube about a face axis sweeps a circle of radius
    // 0.71 through cells that are only 0.5 away, so the child grinds straight
    // into the chassis and the hinge motor stalls after a few degrees — which
    // looked exactly like "the engine stopped even though there was fuel".
    //
    // Joint.enableCollision cannot fix this: it only governs the pair of
    // RIGIDBODIES a joint connects, and a construct standing on the ground has
    // no rigidbody at all. So the ignore is applied collider-to-collider.
    //
    // Physics.IgnoreCollision is forgotten whenever a collider is disabled or
    // recreated, and ConstructColliders pools and rebuilds them — hence this
    // runs after every rebuild rather than once when the joint is made.

    private static readonly List<Collider> ignoreA = new();
    private static readonly List<Collider> ignoreB = new();

    /// <summary>Re-applies the collision ignores this construct's joints require.</summary>
    public void RefreshCollisionIgnores()
    {
        // Our own side of the joint we hang from.
        if (ParentMount != null && ParentMount.construct != null)
            IgnoreCollisionWith(ParentMount.construct);

        // And every child hanging off us.
        foreach (var mount in mounts)
            if (mount != null && mount.childConstruct != null)
                IgnoreCollisionWith(mount.childConstruct);

        // Wheels overhang their cell: the tyre sphere is ~0.95 m on a 1 m grid,
        // so a wheel two joints down the chain (chassis → steering column →
        // wheel) still sweeps through the chassis and the column's neighbours.
        // A wheel never collides with its own creation — only with the world.
        if (creation == null) return;

        bool wheelHere = ContainsWheel;
        foreach (var other in creation.Members)
        {
            if (other == null || other == this) continue;
            if (wheelHere || other.ContainsWheel) IgnoreCollisionWith(other);
        }
    }

    /// <summary>Stops PhysX resolving contacts between two constructs entirely.</summary>
    public void IgnoreCollisionWith(Construct other)
    {
        if (other == null || other == this) return;

        CollectColliders(this, ignoreA);
        CollectColliders(other, ignoreB);

        foreach (var a in ignoreA)
            foreach (var b in ignoreB)
                Physics.IgnoreCollision(a, b, true);
    }

    /// <summary>
    /// Enabled, non-trigger colliders only: IgnoreCollision errors on a disabled
    /// collider, and structural blocks keep theirs switched off because the
    /// construct provides merged collision for them.
    /// </summary>
    private static void CollectColliders(Construct c, List<Collider> into)
    {
        into.Clear();

        foreach (var col in c.GetComponentsInChildren<Collider>())
            if (col != null && col.enabled && !col.isTrigger) into.Add(col);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Factory
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Server-side factory. <paramref name="dynamic"/> false makes a truly static
    /// construct: no Rigidbody, no per-frame physics cost.
    /// </summary>
    public static Construct ServerCreate(Vector3 position, Quaternion rotation, bool dynamic)
    {
        // INVARIANT: a static construct is always aligned with the world grid.
        // ConstructRegistry indexes static cells by world cell, and placement on
        // open terrain rounds a world position into the host's frame — so a
        // static construct whose origin sat half a cell off the world grid would
        // round new blocks into the wrong cell and drop them half a block below
        // the ones they were built against. Enforcing it here is cheaper than
        // trusting every caller to pass a snapped centre.
        if (!dynamic)
        {
            position = GridSnap.Snap(position);
            rotation = Quaternion.identity;
        }

        GameObject prefab = Resources.Load<GameObject>("Construct");
        GameObject go;

        if (prefab != null)
        {
            go = Instantiate(prefab, position, rotation);
        }
        else
        {
            // Fall back to the old prefab name so an un-migrated project still runs.
            prefab = Resources.Load<GameObject>("DynamicBody");
            go = prefab != null
                ? Instantiate(prefab, position, rotation)
                : new GameObject("Construct");

            go.transform.SetPositionAndRotation(position, rotation);
        }

        go.name = dynamic ? "Construct (dynamic)" : "Construct (static)";

        if (go.GetComponent<Construct>() == null) go.AddComponent<Construct>();
        Construct c = go.GetComponent<Construct>();

        c.SetDynamic(dynamic);

        if (InstanceFinder.IsServerStarted &&
            go.TryGetComponent(out NetworkObject nob) && !nob.IsSpawned)
            InstanceFinder.ServerManager.Spawn(nob);

        return c;
    }

    /// <summary>
    /// Adds or strips the Rigidbody. This is the whole static/dynamic decision:
    /// a construct standing on the ground genuinely has no rigidbody, so PhysX
    /// never integrates it, never solves it, and never wakes it.
    /// </summary>
    public void SetDynamic(bool dynamic)
    {
        if (dynamic == !IsStatic) return;

        if (dynamic)
        {
            Rb = GetComponent<Rigidbody>();
            if (Rb == null) Rb = gameObject.AddComponent<Rigidbody>();

            Rb.interpolation = RigidbodyInterpolation.Interpolate;
            Rb.collisionDetectionMode = CollisionDetectionMode.Continuous;
            Rb.linearDamping = 0.05f;
            Rb.angularDamping = 0.3f;
            Rb.solverIterations = Mathf.Max(Rb.solverIterations, 24);
            Rb.solverVelocityIterations = Mathf.Max(Rb.solverVelocityIterations, 12);

            dynamicBody = GetComponent<DynamicBody>();
            if (dynamicBody == null) dynamicBody = gameObject.AddComponent<DynamicBody>();

            MarkMassDirty();
        }
        else
        {
            // Order matters: DynamicBody caches the Rigidbody, and a Joint on
            // another body may still point at ours.
            ParentMount = null;

            if (dynamicBody != null) Destroy(dynamicBody);
            dynamicBody = null;

            if (Rb != null) Destroy(Rb);
            Rb = null;
        }

        gameObject.name = dynamic ? "Construct (dynamic)" : "Construct (static)";
        MarkCellsDirty();
    }

    /// <summary>Despawn/destroy this construct (server side).</summary>
    public void ServerDespawn()
    {
        if (InstanceFinder.IsServerStarted &&
            TryGetComponent(out NetworkObject nob) && nob.IsSpawned)
            InstanceFinder.ServerManager.Despawn(nob);
        else
            Destroy(gameObject);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Cell map
    // ══════════════════════════════════════════════════════════════════════════

    public bool HasCell(Vector3Int cell) => cells.ContainsKey(cell);

    public BaseBlock BlockAt(Vector3Int cell)
        => cells.TryGetValue(cell, out BaseBlock b) ? b : null;

    /// <summary>Construct-local cell for a world position.</summary>
    public Vector3Int WorldToCell(Vector3 worldPos)
    {
        Vector3 local = transform.InverseTransformPoint(worldPos);
        return new Vector3Int(
            Mathf.RoundToInt(local.x / GridSnap.GridSize),
            Mathf.RoundToInt(local.y / GridSnap.GridSize),
            Mathf.RoundToInt(local.z / GridSnap.GridSize));
    }

    public Vector3 CellToLocal(Vector3Int cell) => (Vector3)cell * GridSnap.GridSize;

    public Vector3 CellToWorld(Vector3Int cell)
        => transform.TransformPoint(CellToLocal(cell));

    /// <summary>
    /// Puts a block into this construct at a construct-local cell. The block is
    /// reparented and its local pose is set from the grid, so it is EXACTLY on
    /// grid rather than wherever a world-space transform happened to leave it.
    /// </summary>
    public void AddBlock(BaseBlock block, Vector3Int cell, Quaternion localRotation)
    {
        if (block == null) return;

        if (block.construct != null && block.construct != this)
            block.construct.RemoveBlock(block);

        NetworkObject blockNob = block.GetComponent<NetworkObject>();
        NetworkObject myNob = NetworkObject;

        if (InstanceFinder.IsServerStarted &&
            blockNob != null && blockNob.IsSpawned &&
            myNob != null && myNob.IsSpawned)
            blockNob.SetParent(this);
        else
            block.transform.SetParent(transform, false);

        block.transform.localPosition = CellToLocal(cell);
        block.transform.localRotation = localRotation;

        block.construct = this;
        block.cell = cell;
        block.isStatic = IsStatic;

        // Flush mounts (bearings) live ON a face, between cells — they are not
        // cell occupants and must not evict whatever is in the cell.
        if (block.OccupiesGridCell)
            cells[cell] = block;

        if (block is MountJointBlock mount && !mounts.Contains(mount))
            mounts.Add(mount);

        block.ApplyConstructColliderMode();

        MarkCellsDirty();
        MarkMassDirty();
    }

    /// <summary>Removes a block from the cell map. Does not destroy it.</summary>
    public void RemoveBlock(BaseBlock block)
    {
        if (block == null) return;

        if (block.OccupiesGridCell &&
            cells.TryGetValue(block.cell, out BaseBlock occupant) && occupant == block)
            cells.Remove(block.cell);

        if (block is MountJointBlock mount) mounts.Remove(mount);

        if (block.construct == this) block.construct = null;

        MarkCellsDirty();
        MarkMassDirty();
    }

    public void MarkCellsDirty() => cellsDirty = true;
    public void MarkMassDirty()  => massDirty = true;

    // ── Adjacency (pure dictionary work — no physics queries) ─────────────────

    public static readonly Vector3Int[] CellDirs =
    {
        new(1, 0, 0), new(-1, 0, 0),
        new(0, 1, 0), new(0, -1, 0),
        new(0, 0, 1), new(0, 0, -1)
    };

    /// <summary>
    /// Neighbouring blocks that are RIGIDLY linked to the one in <paramref name="cell"/>.
    /// A face carrying a flush mount (a bearing) is not a rigid link: that is the
    /// joint, and the two sides belong to different constructs.
    /// </summary>
    public void GetRigidNeighbours(Vector3Int cell, List<BaseBlock> into)
    {
        into.Clear();

        foreach (var dir in CellDirs)
        {
            Vector3Int n = cell + dir;
            if (!cells.TryGetValue(n, out BaseBlock neighbour)) continue;
            into.Add(neighbour);
        }
    }

    /// <summary>
    /// The flush mount bolted to <paramref name="cell"/> on the
    /// <paramref name="dir"/> face, or null. Mounts are few per construct, so a
    /// linear walk beats any index — and it is still a fraction of the cost of
    /// the OverlapSphere this replaced.
    /// </summary>
    public MountJointBlock MountOnFace(Vector3Int cell, Vector3Int dir)
    {
        foreach (var mount in mounts)
        {
            if (mount == null || !mount.IsFlushMount) continue;
            if (mount.hostCell == cell && mount.faceDir == dir) return mount;
        }
        return null;
    }

    /// <summary>Any mount whose CHILD cell is this one (from either side).</summary>
    public MountJointBlock MountOwningChildCell(Vector3Int cell)
    {
        foreach (var mount in mounts)
        {
            if (mount == null) continue;
            if (mount.ChildCellInHostGrid == cell) return mount;
        }
        return null;
    }

    public bool IsCellFree(Vector3Int cell) => !cells.ContainsKey(cell);

    /// <summary>Grid-local direction from one cell to an adjacent one, or zero.</summary>
    public static Vector3Int DirBetween(Vector3Int from, Vector3Int to)
    {
        Vector3Int d = to - from;
        return (Mathf.Abs(d.x) + Mathf.Abs(d.y) + Mathf.Abs(d.z)) == 1 ? d : Vector3Int.zero;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Mass / centre of mass
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Recalculates mass and centre of mass from the cell map. Static constructs
    /// skip this entirely — they have no Rigidbody to configure.
    /// </summary>
    public void RefreshMass()
    {
        if (Rb == null) return;

        float totalMass = 0f;
        Vector3 weightedCenter = Vector3.zero;
        float lowestLocalY = float.MaxValue;
        bool hasWheels = false;
        bool hasStructure = false;

        foreach (var block in cells.Values)
        {
            if (block == null) continue;

            float w = block.definition != null ? block.definition.blockWeight : 2f;
            w = Mathf.Max(0.1f, w) + Mathf.Max(0f, block.ExtraMass);
            totalMass += w;

            Vector3 local = CellToLocal(block.cell);
            weightedCenter += local * w;
            lowestLocalY = Mathf.Min(lowestLocalY, local.y);

            if (block is WheelBlock) hasWheels = true;
            else if (block.OccupiesGridCell) hasStructure = true;
        }

        // The TRUE mass of the blocks. Gameplay reads this (engine torque
        // budgets, how much a bearing is lifting); Rb.mass may be inflated below
        // purely for solver stability, and tuning must not drift with that.
        BlockMass = Mathf.Max(0f, totalMass);

        Rb.mass = Mathf.Max(1f, totalMass);

        if (totalMass > 0.01f)
        {
            Vector3 com = weightedCenter / totalMass;

            // Anti-flip bias, but only for something that is actually a rolling
            // vehicle standing on its own wheels. A jointed sub-construct with a
            // lowered centre of mass is a pendulum the hinge then has to fight.
            if (hasWheels && hasStructure && ParentMount == null && lowestLocalY < float.MaxValue)
            {
                float hullBottom = lowestLocalY - GridSnap.GridSize * 0.5f;
                float room = Mathf.Max(0f, (com.y - hullBottom) * 0.9f);
                com += Vector3.down * Mathf.Min(comLowering, room);
            }

            Rb.centerOfMass = com;
            ApplyInertiaTensor(com);
        }

        ApplyJointMassRatioFloor();

        Rb.maxDepenetrationVelocity = Mathf.Max(0.1f, maxDepenetrationSpeed);
        // A drive wheel legitimately spins fast: 18 m/s on a 0.95 m tyre is
        // ~19 rad/s, right at the general safety cap. Wheels get their own.
        Rb.maxAngularVelocity = Mathf.Max(1f, ContainsWheel ? Mathf.Max(maxSpin, wheelMaxSpin) : maxSpin);

        // A hard ceiling on linear speed, enforced by PhysX itself. Unity's
        // "Skipped updating the transform of this Rigidbody, because at least
        // one of the position vector's components is infinite" is what a body
        // integrating an unbounded velocity looks like — and once one body in a
        // creation reaches it, every joint attached to it follows. Capping the
        // velocity means a bad solver step costs a visible jolt instead of
        // launching the creation to infinity and taking the rest with it.
        // Nothing in this game legitimately travels faster than this.
        Rb.maxLinearVelocity = Mathf.Max(1f, maxSpeed);
        Rb.solverIterations = Mathf.Max(Rb.solverIterations, 24);
        Rb.solverVelocityIterations = Mathf.Max(Rb.solverVelocityIterations, 12);

        Rb.isKinematic = IsHeldByLift ||
                         (!InstanceFinder.IsServerStarted && InstanceFinder.IsClientStarted);
        if (!Rb.isKinematic) Rb.WakeUp();

        EnsureBuoyancyIfNeeded();
        buoyancy?.RefreshBuoyancyPoints();
    }

    /// <summary>Summed weight of this construct's blocks, before any solver clamping.</summary>
    public float BlockMass { get; private set; }

    [Tooltip("Heaviest parent:child mass ratio a joint is allowed to see. A hinge " +
             "between bodies further apart than this diverges; the light side is " +
             "inflated to meet it. 0 disables the clamp.")]
    public float maxJointMassRatio = 10f;

    /// <summary>
    /// Raises a jointed child's mass and inertia until it is within a solver-safe
    /// ratio of the body it hangs off.
    ///
    /// A bearing knuckle really does weigh ~2 kg while the chassis weighs ~814 —
    /// a 400:1 ratio across a single HingeJoint. PhysX cannot hold that: the
    /// heavy side effectively treats the light one as massless, the constraint
    /// overshoots, and the solver diverges into NaN within a few frames. It is
    /// the reason the wheels kept tearing off even after the force and inertia
    /// fixes, and it got WORSE when the inertia became physically correct
    /// (2 kg over one cell is only 0.33 kg·m² — the honest number is the
    /// numerically fragile one).
    ///
    /// Inflating the light side is the standard remedy and costs nothing here:
    /// a knuckle's true mass affects nothing the player can feel now that wheel
    /// forces are applied to the vehicle, and anything that cares about real
    /// weight reads BlockMass instead.
    /// </summary>
    private void ApplyJointMassRatioFloor()
    {
        if (Rb == null || ParentMount == null || maxJointMassRatio <= 1f) return;

        // Measure against the ROOT of the assembly, not the immediate parent.
        // A chain (chassis 694kg -> arm 20kg -> wheel 2kg) clamped pairwise
        // depends on which link refreshed first and can still leave the leaf
        // hundreds of times lighter than the chassis it is ultimately braced
        // against. The root is a fixed reference, so the result is the same
        // whatever order the refreshes happen in.
        Construct root = CreationRoot.RootConstructOf(this);
        Rigidbody heaviest = root != null && root != this ? root.Rb : null;
        if (heaviest == null) heaviest = ParentMount.BodyRb;
        if (heaviest == null) return;

        // NOT skipped when the parent is kinematic. That check was the bug: a
        // creation on a lift is entirely kinematic while it is being built, so
        // the clamp was skipped for every construct, and nothing marked the mass
        // dirty again when the lift let go — the vehicle dropped into the world
        // with its raw 2 kg knuckles and diverged immediately. A kinematic body
        // is effectively infinitely heavy, so if anything the clamp matters more.
        float floor = heaviest.mass / maxJointMassRatio;
        if (Rb.mass >= floor) return;

        float scale = floor / Mathf.Max(0.0001f, Rb.mass);

        Rb.mass = floor;
        Rb.inertiaTensor = Vector3.Max(Rb.inertiaTensor * scale, Vector3.one * 0.01f);
    }

    /// <summary>
    /// Computes the inertia tensor from the blocks themselves instead of letting
    /// PhysX derive it from colliders.
    ///
    /// THIS IS NOT AN OPTIMISATION — it is a correctness fix. PhysX derives mass
    /// properties only from NON-TRIGGER shapes, and several constructs legally
    /// have none: bearings and suspensions are triggers by design, wheels do
    /// their own raycast suspension, and a bearing's child construct is often
    /// exactly one of those. Such a body gets a degenerate (zero) inertia
    /// tensor, so the first torque a joint applies divides by zero — the body
    /// goes NaN, drags the whole creation with it, and a moment later takes
    /// PhysX down with it. That is what happened on sitting in the seat: the
    /// engine started feeding wheel forces into a body with no inertia.
    ///
    /// We know the exact block layout, so the honest tensor is cheap: each block
    /// is a cube of side GridSize about its own centre (m·s²/6 per axis) plus
    /// the parallel-axis term for its offset from the centre of mass. Products
    /// of inertia are dropped — for an axis-aligned voxel grid they are small,
    /// and a diagonal tensor is guaranteed positive and finite, which is the
    /// property that actually matters here.
    /// </summary>
    private void ApplyInertiaTensor(Vector3 com)
    {
        if (Rb == null) return;

        float s = GridSnap.GridSize;
        float selfTerm = s * s / 6f;          // solid cube of side s, per axis

        Vector3 tensor = Vector3.zero;

        foreach (var block in cells.Values)
        {
            if (block == null) continue;

            float w = Mathf.Max(0.1f,
                block.definition != null ? block.definition.blockWeight : 2f);

            Vector3 r = CellToLocal(block.cell) - com;

            tensor.x += w * (r.y * r.y + r.z * r.z + selfTerm);
            tensor.y += w * (r.x * r.x + r.z * r.z + selfTerm);
            tensor.z += w * (r.x * r.x + r.y * r.y + selfTerm);
        }

        // A single block still has real inertia; a construct with no cells at
        // all (mounts only, mid-rebuild) gets a small isotropic one so it can
        // never be zero.
        if (tensor.sqrMagnitude < 1e-6f)
            tensor = Vector3.one * Mathf.Max(0.01f, Rb.mass * selfTerm);

        if (float.IsNaN(tensor.x) || float.IsNaN(tensor.y) || float.IsNaN(tensor.z) ||
            float.IsInfinity(tensor.x) || float.IsInfinity(tensor.y) ||
            float.IsInfinity(tensor.z))
        {
            Debug.LogError($"[Construct] {name} produced a non-finite inertia tensor " +
                           $"({tensor}) from {cells.Count} cells — falling back to isotropic.");
            tensor = Vector3.one * Mathf.Max(0.01f, Rb.mass * selfTerm);
        }

        Rb.inertiaTensorRotation = Quaternion.identity;
        Rb.inertiaTensor = Vector3.Max(tensor, Vector3.one * 0.01f);
    }

    [Tooltip("How far the centre of mass is pushed down (m) on wheeled constructs.")]
    public float comLowering = 0.4f;

    [Tooltip("Cap on how fast overlapping colliders may shove this construct apart (m/s).")]
    public float maxDepenetrationSpeed = 2f;

    [Tooltip("Cap on spin rate (rad/s) — a safety net against a diverging joint.")]
    public float maxSpin = 20f;

    [Tooltip("Spin cap (rad/s) for a construct carrying a wheel, which has to turn fast to drive.")]
    public float wheelMaxSpin = 60f;

    /// <summary>Whether a wheel is one of this construct's blocks.</summary>
    public bool ContainsWheel
    {
        get
        {
            foreach (var block in cells.Values)
                if (block is WheelBlock) return true;
            return false;
        }
    }

    [Tooltip("Hard cap on linear speed (m/s). Stops a diverging solver step from " +
             "integrating a body out to an infinite position.")]
    public float maxSpeed = 150f;

    /// <summary>
    /// Reported by Unity when one of this construct's joints exceeds its break
    /// force. Unity's default break force is Infinity, which means a constraint
    /// that is being asked for an absurd force has no escape valve — it just
    /// keeps escalating until the solver diverges. A finite limit turns that
    /// into a part falling off, which is both survivable and correct for a
    /// build game, and it tells us unambiguously that the JOINT was the thing
    /// under impossible load.
    /// </summary>
    /// <summary>
    /// How many wheels on this construct currently believe they are on the
    /// ground. A steering knuckle whose wheel is NOT grounded is being carried
    /// entirely by its joint, which is the difference between a suspension that
    /// is working and one that is loading the hinge instead.
    /// </summary>
    private int GroundedWheelCount()
    {
        int n = 0;
        foreach (var w in GetComponentsInChildren<WheelBlock>())
            if (w != null && w.IsGrounded) n++;
        return n;
    }

    private void OnJointBreak(float breakForce)
    {
        Debug.LogWarning($"[Construct] {name} joint broke at {breakForce:E2} N " +
                         $"(mount={(ParentMount != null ? ParentMount.name : "<none>")}, " +
                         $"rbMass={(Rb != null ? Rb.mass : 0f):F1}). " +
                         $"Load history: {(ParentMount != null ? ParentMount.DescribePeakLoad() : "unknown")}. " +
                         $"Grounded wheels on this body: {GroundedWheelCount()}. " +
                         "A high peak with the child nearly STILL is a standing overload " +
                         "(something is holding the part where physics does not want it); " +
                         "a high peak with the child moving FAST is an impact.");

        ParentMount?.BreakJoint();
        ParentMount = null;
    }

    public void EnsureBuoyancyIfNeeded()
    {
        if (buoyancy != null || Rb == null) return;

        foreach (var block in cells.Values)
        {
            if (block?.definition == null || block.definition.Buoyancy <= 0f) continue;

            buoyancy = gameObject.AddComponent<BuoyancyBody>();
            buoyancy.RefreshBuoyancyPoints();
            return;
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Hit resolution
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Which block a raycast hit. Colliders are merged, so the collider itself
    /// says nothing about which block was hit — the hit POINT does. Nudging just
    /// inside the surface along -normal lands the point in the correct cell.
    /// </summary>
    public BaseBlock BlockFromHit(RaycastHit hit)
    {
        // Blocks that keep their own collider (wheels, mounts) still answer directly.
        BaseBlock direct = GridSnap.FindBlockComponent(hit.collider.transform);
        if (direct != null) return direct;

        Vector3 inside = hit.point - hit.normal * (GridSnap.GridSize * 0.25f);
        return BlockAt(WorldToCell(inside));
    }

    /// <summary>The cell a raycast is pointing INTO (the empty one in front of the face).</summary>
    public Vector3Int EmptyCellFromHit(RaycastHit hit)
    {
        Vector3 outside = hit.point + hit.normal * (GridSnap.GridSize * 0.25f);
        return WorldToCell(outside);
    }

    /// <summary>
    /// The block of this construct nearest a world point. Used where code used
    /// to identify a block from the collider it hit, which merged collision no
    /// longer allows.
    /// </summary>
    public BaseBlock NearestBlock(Vector3 worldPos)
    {
        BaseBlock best = null;
        float bestSqr = float.MaxValue;

        foreach (var block in Blocks)
        {
            if (block == null) continue;

            float d = (block.transform.position - worldPos).sqrMagnitude;
            if (d >= bestSqr) continue;

            bestSqr = d;
            best = block;
        }

        return best;
    }

    /// <summary>The construct a collider belongs to, or null.</summary>
    public static Construct FromCollider(Collider col)
        => col != null ? col.GetComponentInParent<Construct>() : null;
}
