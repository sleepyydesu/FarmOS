// Scripts/Vehicle/WheelBlock.cs
//
// A Scrap Mechanic wheel: a PHYSICAL tyre. It rolls on the ground because it
// really is round and really is spinning — nothing here pushes the vehicle.
//
//   • Put it on a BEARING. Wire an ENGINE to that bearing and the bearing's
//     hinge motor spins the wheel; tyre friction against the ground is what
//     drives the creation. Wire a DRIVER SEAT to a bearing further up the
//     chain and A/D steers it.
//   • No built-in suspension. A wheel is rigid unless there is a SUSPENSION
//     part somewhere between it and the chassis — then that part's spring is
//     the suspension, exactly like building one in Scrap Mechanic.
//   • A wheel bolted straight onto a block (no bearing) cannot turn. It is a
//     skid, which is what it would be in Scrap Mechanic too.
//   • Wheels take no wires. The engine and the seat talk to BEARINGS.
//
// WHY THIS REPLACED THE RAYCAST WHEEL
// ───────────────────────────────────
// The old wheel was a spring-damper raycast that applied suspension and tyre
// forces itself, and only ran when the wheel was NOT on an engine-driven
// bearing. On a bearing wired to an engine it switched itself off and its only
// collider was a trigger, so it touched nothing at all: the car stood on its
// structural blocks, the engine spun wheels in mid-air, and the steering
// columns were dragged along the ground carrying the vehicle's weight.
//
// Collider: one SphereCollider sized to the tyre mesh. A sphere is the
// smoothest thing PhysX can roll (a convex cylinder thumps once per facet), and
// because the bearing's hinge only lets the wheel spin about its axle, a
// sphere behaves as a wheel — it rolls forward freely and has to SLIDE to move
// sideways, which is where cornering grip comes from. The sphere is wider than
// the tyre, so a wheel's construct ignores collision with the rest of its own
// creation (see Construct.RefreshCollisionIgnores).
//
// The original trigger BoxCollider stays: it is what the connector, part menu
// and build tools raycast.
using UnityEngine;

public class WheelBlock : VehiclePart
{
    [Header("Tyre")]
    [Tooltip("Fallback tyre radius (m), used only when the 'Tire' mesh can't be " +
             "measured. The collider is sized from the visible tyre so the wheel " +
             "never sinks into the ground or floats above it.")]
    [Min(0.05f)] public float wheelRadius = 0.75f;

    [Tooltip("Tyre friction coefficient against the ground.")]
    [Min(0.1f)] public float grip = 1.1f;

    /// <summary>Unused since wheels lost their built-in suspension (use a Suspension part). Kept for the editor setup menu.</summary>
    [HideInInspector] public float suspensionRest = 0.5f;

    [Header("Visual (auto-found: child named 'Visual')")]
    public Transform visual;

    /// <summary>Radius (m) of the rolling collider.</summary>
    public float TyreRadius => tyre != null ? tyre.radius : wheelRadius;

    /// <summary>
    /// Whether the tyre is touching something outside its own creation.
    /// Diagnostics only (Construct's joint-break report), so it is a query made
    /// when asked, not something maintained every step. (Collision messages
    /// go to the Rigidbody's GameObject — the construct — not to this block,
    /// so OnCollisionStay here would never fire.)
    /// </summary>
    public bool IsGrounded
    {
        get
        {
            if (tyre == null) return false;

            int n = Physics.OverlapSphereNonAlloc(tyre.bounds.center, TyreRadius + 0.05f,
                                                  groundBuffer, ~0, QueryTriggerInteraction.Ignore);
            DynamicBody myRoot = MountJointBlock.RootBodyOf(Body);

            for (int i = 0; i < n; i++)
            {
                Collider col = groundBuffer[i];
                if (col == null || col == tyre) continue;

                Rigidbody rb = col.attachedRigidbody;
                DynamicBody other = rb != null ? rb.GetComponent<DynamicBody>() : null;
                if (other != null && MountJointBlock.RootBodyOf(other) == myRoot) continue;

                return true;
            }
            return false;
        }
    }

    private static readonly Collider[] groundBuffer = new Collider[16];

    private SphereCollider tyre;

    private static PhysicsMaterial tyreMaterial;

    void Awake()
    {
        if (visual == null) visual = transform.Find("Visual");
        EnsureTyreCollider();
    }

    /// <summary>Wheels take no wires: engines drive BEARINGS, seats steer BEARINGS.</summary>
    public override bool CanConnectTo(VehiclePart other) => false;

    public override bool HasConnectionPoint => false;

    // ══════════════════════════════════════════════════════════════════════════
    //  Collider
    // ══════════════════════════════════════════════════════════════════════════

    private void EnsureTyreCollider()
    {
        if (tyre != null) return;

        tyre = gameObject.AddComponent<SphereCollider>();
        tyre.center = Vector3.zero;
        tyre.radius = MeasureTyreRadius();
        tyre.isTrigger = false;
        tyre.sharedMaterial = TyreMaterial(grip);
    }

    /// <summary>
    /// The visible tyre's radius in this block's local space: the largest
    /// extent of the 'Tire' mesh perpendicular to the axle (local X).
    /// </summary>
    private float MeasureTyreRadius()
    {
        Transform tire = transform.Find("Visual/Tire") ?? transform.Find("Tire");
        MeshFilter mf = tire != null ? tire.GetComponent<MeshFilter>() : null;
        if (mf == null || mf.sharedMesh == null) return wheelRadius;

        // Mesh space → this block's local space (unscaled, which is what the
        // collider's radius is expressed in).
        Bounds b = mf.sharedMesh.bounds;
        Matrix4x4 toLocal = transform.worldToLocalMatrix * tire.localToWorldMatrix;

        float radius = 0f;
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = b.center + Vector3.Scale(b.extents, new Vector3(
                (i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
            Vector3 p = toLocal.MultiplyPoint3x4(corner);

            // Per-axis extent, not the corner's distance: a bounding-box corner
            // overstates a round tyre by √2.
            radius = Mathf.Max(radius, Mathf.Abs(p.y), Mathf.Abs(p.z));
        }

        return radius > 0.05f && float.IsFinite(radius) ? radius : wheelRadius;
    }

    private static PhysicsMaterial TyreMaterial(float grip)
    {
        if (tyreMaterial != null) return tyreMaterial;

        tyreMaterial = new PhysicsMaterial("Tyre")
        {
            dynamicFriction = grip,
            staticFriction = grip * 1.1f,
            bounciness = 0f,
            // Maximum wins over the other surface's combine mode, so a tyre
            // grips the same on terrain, blocks and lift plates.
            frictionCombine = PhysicsMaterialCombine.Maximum,
            bounceCombine = PhysicsMaterialCombine.Minimum,
        };
        return tyreMaterial;
    }
}
