// Scripts/Vehicle/LiftController.cs
//
// Scrap-Mechanic-style build lift.
//
//   • Placed with the Lift tool (see VehicleToolController / VehicleManager).
//   • Holds one dynamic creation kinematic ("frozen") above its platform so
//     you can build on it in peace — blocks placed on a held creation keep it
//     frozen (DynamicBody.IsHeldByLift).
//   • Height is adjusted in steps (R / Shift+R while aiming at the lift).
//   • Interact (E) toggles hold: releases the creation, or grabs whatever
//     dynamic body sits above the platform (e.g. blocks you just built on it).
//   • Clicking the lift again with the Lift tool picks it up (despawns).
//
// Server simulates the hold; the platform height replicates via a SyncVar so
// every client sees the platform (and the held creation's blocks arrive via
// their own NetworkTransforms).
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

public class LiftController : NetworkBehaviour
{
    [Header("Levels")]
    public int minLevel = 0;
    public int maxLevel = 8;
    public float baseHeight = 0.35f;    // platform height at level 0
    public float stepHeight = 0.5f;

    [Header("Visuals (auto-found by name)")]
    public Transform platform;          // child "Platform" — moves up/down
    public Transform pillar;            // child "Pillar"   — stretches

    private readonly SyncVar<int> level = new SyncVar<int>(3);

    // ── Server-side hold state ────────────────────────────────────────────────
    private BaseBlock anchorBlock;      // any block of the held creation
    private Rigidbody heldRb;           // body currently frozen (for change detection)
    private Vector3 heldOffset;         // held body position relative to platform top
    private Quaternion heldRotation;

    public bool IsHolding => anchorBlock != null;
    public float PlatformHeight => baseHeight + level.Value * stepHeight;
    public Vector3 PlatformTop => transform.position + Vector3.up * (PlatformHeight + 0.15f);

    private void Awake()
    {
        if (platform == null) platform = transform.Find("Platform");
        if (pillar == null) pillar = transform.Find("Pillar");
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Server API (called via VehicleManager)
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>Grab the dynamic body that this block belongs to.</summary>
    [Server]
    public void ServerCapture(BaseBlock block)
    {
        DynamicBody body = GetBody(block);
        if (body == null || body.Rb == null) return;

        anchorBlock = block;
        heldRb = body.Rb;

        // Lift the creation so its lowest collider rests on the platform.
        float lowestY = GetLowestPoint(body);
        float raise = Mathf.Max(0f, PlatformTop.y - lowestY);

        Vector3 newPos = body.transform.position + Vector3.up * raise;
        heldOffset = newPos - PlatformTop;
        heldRotation = body.transform.rotation;

        Freeze(body, newPos);
    }

    [Server]
    public void ServerToggleHold()
    {
        if (IsHolding) ServerRelease();
        else ScanForBodyAbove();
    }

    [Server]
    public void ServerRelease()
    {
        DynamicBody body = GetBody(anchorBlock);
        anchorBlock = null;
        heldRb = null;

        if (body == null || body.Rb == null) return;
        body.IsHeldByLift = false;
        body.Rb.isKinematic = false;
        body.Rb.WakeUp();
    }

    [Server]
    public void ServerAdjustLevel(int delta) =>
        level.Value = Mathf.Clamp(level.Value + delta, minLevel, maxLevel);

    // ══════════════════════════════════════════════════════════════════════════
    //  Simulation
    // ══════════════════════════════════════════════════════════════════════════

    private void FixedUpdate()
    {
        if (!IsServerStarted) return;
        if (IsHolding) HoldBody();

        // Note: capture is explicit only (lift placed under a creation, or E
        // toggling hold on whatever sits above the platform). No auto-grab —
        // that would re-freeze creations right after release, or grab
        // vehicles driving past.
    }

    private void HoldBody()
    {
        DynamicBody body = GetBody(anchorBlock);
        if (body == null || body.Rb == null)
        {
            // creation was destroyed or went static
            anchorBlock = null;
            heldRb = null;
            return;
        }

        // ConnectivityChecker may have rebuilt the container — keep world pose,
        // just re-measure the offset instead of snapping.
        if (body.Rb != heldRb)
        {
            heldRb = body.Rb;
            heldOffset = body.transform.position - PlatformTop;
            heldRotation = body.transform.rotation;
        }

        Freeze(body, PlatformTop + heldOffset);
    }

    private void Freeze(DynamicBody body, Vector3 position)
    {
        body.IsHeldByLift = true;
        body.Rb.isKinematic = true;
        body.transform.SetPositionAndRotation(position, heldRotation);
    }

    [Server]
    private void ScanForBodyAbove()
    {
        Vector3 center = PlatformTop + Vector3.up * 1.5f;
        Collider[] hits = Physics.OverlapBox(center, new Vector3(1.2f, 1.6f, 1.2f),
                                             Quaternion.identity, LayerMask.GetMask("Block"));
        foreach (var hit in hits)
        {
            BaseBlock block = GridSnap.FindBlock(hit.transform);
            if (block != null && GetBody(block) != null)
            {
                ServerCapture(block);
                return;
            }
        }
    }

    private static DynamicBody GetBody(BaseBlock block)
    {
        if (block == null || block.transform.parent == null) return null;
        return block.transform.parent.GetComponent<DynamicBody>();
    }

    private static float GetLowestPoint(DynamicBody body)
    {
        float lowest = float.MaxValue;
        foreach (var col in body.GetComponentsInChildren<Collider>())
            lowest = Mathf.Min(lowest, col.bounds.min.y);
        return lowest == float.MaxValue ? body.transform.position.y : lowest;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Visuals (all machines)
    // ══════════════════════════════════════════════════════════════════════════

    private void Update()
    {
        float h = PlatformHeight;

        if (platform != null)
        {
            Vector3 p = platform.localPosition;
            p.y = Mathf.Lerp(p.y, h, Time.deltaTime * 10f);
            platform.localPosition = p;

            if (pillar != null)
            {
                Vector3 s = pillar.localScale;
                s.y = Mathf.Max(0.05f, p.y * 0.5f);   // cylinder height = 2 * scaleY
                pillar.localScale = s;
                pillar.localPosition = new Vector3(0f, p.y * 0.5f, 0f);
            }
        }
    }
}
