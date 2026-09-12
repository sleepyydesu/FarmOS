// Scripts/Vehicle/LiftController.cs
//
// Scrap-Mechanic-style build lift.
//
//   • One lift per player: placing a new one despawns your previous lift
//     (VehicleManager tracks ownership).
//   • You build DIRECTLY on the platform. Placement snaps to the LIFT'S OWN
//     grid (origin = lift column, first cell sits on the platform surface), so
//     the height of the lift no longer has to line up with the world grid.
//   • Everything standing on the lift is frozen: not just the anchor body but
//     every body joined to it through bearings/suspensions. Nothing sags,
//     spins or springs while you build.
//   • Rest pose: each bearing/suspension remembers how its child was oriented
//     when it was built. Drive the vehicle around, put it back on a lift, and
//     the joints snap back to that original state.
//   • Height steps with R / Shift+R (or the arrow keys) while aiming at it;
//     the held creation rides with the platform.
//   • Interact (E) toggles hold; clicking with the Lift tool picks it up.
//
// Server owns all hold state; the platform height replicates via a SyncVar.
using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

public class LiftController : NetworkBehaviour
{
    [Header("Levels")]
    public int minLevel = 0;
    public int maxLevel = 8;
    public float baseHeight = 0.35f;    // platform mid-height at level 0
    public float stepHeight = 0.5f;

    [Header("Visuals (auto-found by name)")]
    public Transform platform;          // child "Platform" — moves up/down
    public Transform pillar;            // child "Pillar"   — stretches

    [Header("Platform")]
    [Tooltip("Thickness of the platform slab — used to find its top surface.")]
    public float platformThickness = 0.15f;
    [Tooltip("Half-extent of the platform, used when scanning for creations above it.")]
    public float platformRadius = 0.9f;

    private readonly SyncVar<int> level = new SyncVar<int>(3);

    // ══════════════════════════════════════════════════════════════════════════
    //  Server-side hold state
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>Every block currently frozen by a lift → the lift holding it.</summary>
    private static readonly Dictionary<BaseBlock, LiftController> heldBlocks = new();

    // One anchor per independently held cluster (a creation, plus anything you
    // build loose on the platform next to it).
    private readonly List<BaseBlock> anchors = new();

    // Blocks just built on the platform: ConnectivityChecker has not turned
    // them into a DynamicBody yet, so they can't be resolved to a body until
    // the next resolve. Kept out of `anchors` so they aren't pruned early.
    private readonly List<PendingAnchor> pending = new();

    private const float PendingTimeout = 2f;

    private struct PendingAnchor
    {
        public BaseBlock block;
        public float since;
    }

    // Bodies frozen this tick (anchor bodies + everything jointed to them).
    private readonly List<DynamicBody> heldBodies = new();

    // Pose of every held block relative to the platform surface, so the
    // creation rides the platform and survives ConnectivityChecker rebuilds.
    private readonly Dictionary<BaseBlock, UnityEngine.Pose> blockPoses = new();

    // Scratch buffers (avoid per-FixedUpdate allocation).
    private readonly List<DynamicBody> previousBodies = new();
    private readonly List<DynamicBody> assemblyBuffer = new();
    private readonly HashSet<BaseBlock> liveBlocks = new();
    private readonly List<BaseBlock> staleBlocks = new();
    private readonly HashSet<DynamicBody> bodyScratch = new();

    /// <summary>Player NetworkObject that owns this lift (set by VehicleManager).</summary>
    public NetworkObject OwnerPlayer { get; set; }

    // blockPoses counts too: the hold must survive its anchor block being
    // deleted, otherwise FixedUpdate stops running and the rest of the creation
    // is left frozen (or silently dropped) instead of staying on the platform.
    public bool IsHolding =>
        anchors.Count > 0 || pending.Count > 0 || blockPoses.Count > 0;

    public float PlatformHeight => baseHeight + level.Value * stepHeight;

    /// <summary>World point on the platform's top surface, above the column center.</summary>
    public Vector3 PlatformTop =>
        transform.position + Vector3.up * (PlatformHeight + platformThickness * 0.5f);

    private void Awake()
    {
        if (platform == null) platform = transform.Find("Platform");
        if (pillar == null) pillar = transform.Find("Pillar");
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => heldBlocks.Clear();

    // ══════════════════════════════════════════════════════════════════════════
    //  Build grid (client + server — used by GridSnap for placement previews)
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>True when this collider is the buildable platform slab.</summary>
    public bool IsBuildSurface(Component c)
    {
        if (platform == null || c == null) return false;
        return c.transform == platform || c.transform.IsChildOf(platform);
    }

    /// <summary>
    /// Snaps a world point onto the lift's own grid: X/Z centered on the lift
    /// column, Y measured from the platform surface (NOT the world grid), so
    /// the first block always sits flush on the platform at any lift height.
    /// </summary>
    public Vector3 BuildCell(Vector3 worldPoint, Vector3 faceNormal)
    {
        float g = GridSnap.GridSize;
        float firstY = PlatformTop.y + g * 0.5f;

        Vector3 origin = transform.position;
        float x = origin.x + Mathf.Round((worldPoint.x - origin.x) / g) * g;
        float z = origin.z + Mathf.Round((worldPoint.z - origin.z) / g) * g;

        // Top face → always the first cell on the surface (immune to the
        // platform's visual lerp while it is moving).
        float y = faceNormal.y > 0.5f
            ? firstY
            : firstY + Mathf.Round((worldPoint.y - firstY) / g) * g;

        return new Vector3(x, y, z);
    }

    /// <summary>The lift holding this block, or null.</summary>
    public static LiftController HoldingLift(BaseBlock block)
    {
        if (block == null) return null;
        return heldBlocks.TryGetValue(block, out var lift) && lift != null ? lift : null;
    }

    public static bool IsHeld(BaseBlock block) => HoldingLift(block) != null;

    // ══════════════════════════════════════════════════════════════════════════
    //  Server API (called via VehicleManager / BlockPlacer / ConnectivityChecker)
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>Grab the creation this block belongs to and set it on the platform.</summary>
    [Server]
    public void ServerCapture(BaseBlock block) => ServerCapture(block, true);

    /// <summary>
    /// Grab the creation this block belongs to.
    /// <paramref name="settleOnPlatform"/> lifts/drops it so its lowest point
    /// rests on the platform — skip that for things built on the lift already.
    /// </summary>
    [Server]
    public void ServerCapture(BaseBlock block, bool settleOnPlatform)
    {
        DynamicBody body = GetBody(block);
        if (body == null || body.Rb == null) return;

        if (!anchors.Contains(block)) anchors.Add(block);

        assemblyBuffer.Clear();
        CollectAssembly(body, assemblyBuffer);

        // Bearings/suspensions go back to how they were built.
        RestoreRestPoses(assemblyBuffer);

        if (settleOnPlatform)
        {
            float raise = PlatformTop.y - GetLowestPoint(assemblyBuffer);
            if (Mathf.Abs(raise) > 0.0001f)
                foreach (var b in assemblyBuffer)
                    if (b != null) b.transform.position += Vector3.up * raise;
        }

        ApplyHold();

        // Drop the joints: they were configured around the pre-restore pose, and
        // a held assembly needs none. They are rebuilt at rest on release.
        MountJointBlock.RefreshAllJoints();
    }

    /// <summary>A block was just built on this lift — take ownership of its cluster.</summary>
    [Server]
    public void ServerNoteBuiltOn(BaseBlock block)
    {
        if (block == null || anchors.Contains(block)) return;

        foreach (var p in pending)
            if (p.block == block) return;

        pending.Add(new PendingAnchor { block = block, since = Time.time });
    }

    [Server]
    public void ServerToggleHold()
    {
        if (IsHolding) ServerRelease();
        else ScanAndCaptureAbove();
    }

    // Deliberately NOT [Server]: OnStopServer calls this while the server state
    // is already tearing down, and the attribute would turn it into a no-op —
    // leaking held bodies as permanently kinematic.
    public void ServerRelease()
    {
        bool hadAnything = heldBodies.Count > 0 || anchors.Count > 0 || pending.Count > 0;

        foreach (var body in heldBodies)
        {
            if (body == null || body.Rb == null) continue;
            body.IsHeldByLift = false;
            body.Rb.isKinematic = false;
            body.Rb.WakeUp();
        }

        ForgetAllBlocks();
        anchors.Clear();
        pending.Clear();
        heldBodies.Clear();
        previousBodies.Clear();
        blockPoses.Clear();

        if (!hadAnything) return;

        // Recreate joints right away — the assembly is at its rest pose now, so
        // this is exactly the configuration the joints should be built around.
        MountJointBlock.RefreshAllJoints();

        if (ConnectivityChecker.Instance != null)
            ConnectivityChecker.Instance.ResolveAll();
    }

    [Server]
    public void ServerAdjustLevel(int delta) =>
        level.Value = Mathf.Clamp(level.Value + delta, minLevel, maxLevel);

    /// <summary>Called by ConnectivityChecker after every structural resolve.</summary>
    public static void ServerRefreshAllHolds()
    {
        if (!FishNet.InstanceFinder.IsServerStarted) return;

        foreach (var lift in FindObjectsByType<LiftController>(FindObjectsSortMode.None))
            if (lift != null && lift.IsHolding)
                lift.ApplyHold();
    }

    public override void OnStopServer()
    {
        base.OnStopServer();
        ServerRelease();
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Simulation
    // ══════════════════════════════════════════════════════════════════════════

    private void FixedUpdate()
    {
        if (!IsServerStarted) return;
        if (IsHolding) ApplyHold();
    }

    /// <summary>
    /// Freezes every body of every held cluster and pins it to its remembered
    /// pose relative to the platform surface. Re-derives the body list each
    /// call so it survives ConnectivityChecker rebuilding containers.
    /// </summary>
    private void ApplyHold()
    {
        previousBodies.Clear();
        previousBodies.AddRange(heldBodies);

        heldBodies.Clear();
        liveBlocks.Clear();

        PromotePendingAnchors();

        for (int i = anchors.Count - 1; i >= 0; i--)
        {
            BaseBlock anchor = anchors[i];
            DynamicBody body = GetBody(anchor);

            if (anchor == null || body == null)
            {
                anchors.RemoveAt(i);       // block destroyed or went static
                continue;
            }

            CollectAssembly(body, heldBodies);
        }

        // Anchors are only a seed. Everything we're already holding stays held
        // even if the anchor block is deleted, or the creation is cut into
        // pieces — each piece keeps sitting on the platform, as it should.
        foreach (var kv in blockPoses)
            CollectAssembly(GetBody(kv.Key), heldBodies);

        // Anything we held last tick but no longer do (a limb was cut off, the
        // anchor was removed) goes back to normal physics.
        foreach (var body in previousBodies)
        {
            if (body == null || body.Rb == null || heldBodies.Contains(body)) continue;
            body.IsHeldByLift = false;
            body.Rb.isKinematic = false;
            body.Rb.WakeUp();
        }

        Vector3 top = PlatformTop;

        foreach (var body in heldBodies)
        {
            if (body == null || body.Rb == null) continue;

            body.IsHeldByLift = true;
            body.Rb.isKinematic = true;

            BaseBlock[] blocks = body.GetComponentsInChildren<BaseBlock>();

            // Re-pin the body using any block whose pose we already know.
            BaseBlock rep = null;
            foreach (var b in blocks)
                if (b != null && blockPoses.ContainsKey(b)) { rep = b; break; }

            if (rep != null)
            {
                UnityEngine.Pose p = blockPoses[rep];
                PinBody(body, rep, top + p.position, p.rotation);
            }

            // Remember any block we haven't seen yet (newly built, or merged in).
            foreach (var b in blocks)
            {
                if (b == null) continue;
                liveBlocks.Add(b);
                heldBlocks[b] = this;

                if (!blockPoses.ContainsKey(b))
                    blockPoses[b] = new UnityEngine.Pose(b.transform.position - top,
                                                         b.transform.rotation);
            }
        }

        PruneForgottenBlocks();
        PruneRedundantAnchors();
    }

    /// <summary>
    /// Blocks built on the platform become real anchors as soon as
    /// ConnectivityChecker has given them a body. Ones that never do (removed
    /// again, or merged into terrain-anchored structure) time out.
    /// </summary>
    private void PromotePendingAnchors()
    {
        for (int i = pending.Count - 1; i >= 0; i--)
        {
            PendingAnchor p = pending[i];

            if (p.block == null)
            {
                pending.RemoveAt(i);
                continue;
            }

            if (GetBody(p.block) != null)
            {
                pending.RemoveAt(i);
                if (!anchors.Contains(p.block)) anchors.Add(p.block);
                continue;
            }

            if (Time.time - p.since > PendingTimeout)
                pending.RemoveAt(i);
        }
    }

    /// <summary>
    /// Moves <paramref name="body"/> so that <paramref name="rep"/> lands on the
    /// given world pose, carrying every other block in the body along rigidly.
    /// </summary>
    private static void PinBody(DynamicBody body, BaseBlock rep,
                                Vector3 targetPos, Quaternion targetRot)
    {
        Vector3 repPos = rep.transform.position;
        Quaternion repRot = rep.transform.rotation;

        Quaternion delta = targetRot * Quaternion.Inverse(repRot);

        body.transform.SetPositionAndRotation(
            targetPos + delta * (body.transform.position - repPos),
            delta * body.transform.rotation);
    }

    /// <summary>Anchor body plus every body joined to it through bearings/suspensions.</summary>
    private static void CollectAssembly(DynamicBody root, List<DynamicBody> into)
    {
        if (root == null || into.Contains(root)) return;
        into.Add(root);

        foreach (var mount in root.GetComponentsInChildren<MountJointBlock>())
        {
            if (mount == null) continue;
            CollectAssembly(mount.CurrentChildBody(), into);
        }
    }

    /// <summary>Walks the assembly outward, putting every joint back to its build pose.</summary>
    private static void RestoreRestPoses(List<DynamicBody> assembly)
    {
        foreach (var body in assembly)
        {
            if (body == null) continue;
            foreach (var mount in body.GetComponentsInChildren<MountJointBlock>())
                if (mount != null) mount.RestoreRestPose();
        }
    }

    [Server]
    private void ScanAndCaptureAbove()
    {
        Vector3 center = PlatformTop + Vector3.up * 1.5f;
        Collider[] hits = Physics.OverlapBox(
            center, new Vector3(platformRadius, 1.6f, platformRadius),
            Quaternion.identity, LayerMask.GetMask("Block"));

        var seen = new HashSet<DynamicBody>();

        foreach (var hit in hits)
        {
            // Merged collision: the collider belongs to the construct, so ask
            // the construct which of its blocks is nearest the platform.
            Construct c = Construct.FromCollider(hit);
            BaseBlock block = c != null
                ? c.NearestBlock(center)
                : GridSnap.FindBlockComponent(hit.transform);

            DynamicBody body = GetBody(block);
            if (body != null && seen.Add(body))
                ServerCapture(block, true);
        }
    }

    // ── bookkeeping ───────────────────────────────────────────────────────────

    private void PruneForgottenBlocks()
    {
        staleBlocks.Clear();

        foreach (var kv in blockPoses)
            if (kv.Key == null || !liveBlocks.Contains(kv.Key))
                staleBlocks.Add(kv.Key);

        foreach (var b in staleBlocks)
        {
            blockPoses.Remove(b);

            // NOTE: b may be a destroyed Unity object — the reference is still a
            // valid dictionary key, so remove it by key rather than null-checking.
            if (heldBlocks.TryGetValue(b, out var lift) && lift == this)
                heldBlocks.Remove(b);
        }
    }

    /// <summary>Keeps one anchor per distinct body so the list can't grow forever.</summary>
    private void PruneRedundantAnchors()
    {
        bodyScratch.Clear();

        for (int i = 0; i < anchors.Count; i++)
        {
            DynamicBody body = GetBody(anchors[i]);
            if (body != null && !bodyScratch.Add(body))
                anchors.RemoveAt(i--);
        }
    }

    private void ForgetAllBlocks()
    {
        staleBlocks.Clear();

        foreach (var kv in heldBlocks)
            if (kv.Value == this || kv.Key == null)
                staleBlocks.Add(kv.Key);

        foreach (var b in staleBlocks)
            heldBlocks.Remove(b);
    }

    // ── helpers ───────────────────────────────────────────────────────────────

    private static DynamicBody GetBody(BaseBlock block)
    {
        if (block == null || block.transform.parent == null) return null;
        return block.transform.parent.GetComponent<DynamicBody>();
    }

    private static float GetLowestPoint(List<DynamicBody> assembly)
    {
        float lowest = float.MaxValue;

        foreach (var body in assembly)
        {
            if (body == null) continue;

            foreach (var col in body.GetComponentsInChildren<Collider>())
            {
                // Structural blocks keep a DISABLED collider (the construct
                // provides merged collision for them), and a disabled collider
                // reports a zero-size bounds at the world origin. Counting those
                // put the "lowest point" at y=0 and shunted the whole creation
                // up by the platform height on capture. Triggers are not
                // geometry either.
                if (col == null || !col.enabled || col.isTrigger) continue;

                float y = col.bounds.min.y;
                if (float.IsNaN(y) || float.IsInfinity(y)) continue;

                lowest = Mathf.Min(lowest, y);
            }
        }

        if (lowest != float.MaxValue) return lowest;
        return assembly.Count > 0 && assembly[0] != null
            ? assembly[0].transform.position.y
            : 0f;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Visuals (all machines)
    // ══════════════════════════════════════════════════════════════════════════

    private void Update()
    {
        float h = PlatformHeight;

        if (platform == null) return;

        Vector3 p = platform.localPosition;
        p.y = Mathf.Lerp(p.y, h, Time.deltaTime * 10f);
        platform.localPosition = p;

        if (pillar == null) return;

        Vector3 s = pillar.localScale;
        s.y = Mathf.Max(0.05f, p.y * 0.5f);   // cylinder height = 2 * scaleY
        pillar.localScale = s;
        pillar.localPosition = new Vector3(0f, p.y * 0.5f, 0f);
    }
}
