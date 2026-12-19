// Scripts/Vehicle/SuspensionBlock.cs
//
// Scrap-Mechanic-style suspension PART — the ONLY suspension a creation has.
// Wheels are rigid; put one of these between the chassis and a wheel's
// bearing to give that wheel travel.
//
//   • Mounts on the face you place it against; the piston points away from it.
//   • The block on the piston side (local +Y) becomes a separate rigidbody
//     joined by a ConfigurableJoint that can only slide along the piston axis,
//     with a spring pushing it back to rest — build sprung wheel mounts,
//     bumpers, crushers, etc.
//   • The spring is sized AUTOMATICALLY from the share of the creation's
//     weight that rests on the wheels below it, so it sits at the same sag on
//     a kart and on a truck (a fixed 2500 N/m bottomed out under a 1.4 t car).
//     Untick autoSpring to use the fixed stiffness/damping instead.
//   • A wheel needs a bearing to turn: chassis → suspension → bearing → wheel.
//
// Collider is a TRIGGER so grid logic works without physical collision.
using System.Collections.Generic;
using UnityEngine;

public class SuspensionBlock : MountJointBlock
{
    [Header("Spring")]
    [Tooltip("Size the spring from the load it carries (recommended).")]
    public bool autoSpring = true;
    [Tooltip("With autoSpring: fraction of travel the spring compresses under the " +
             "creation's resting weight.")]
    [Range(0.1f, 0.9f)] public float restSag = 0.35f;
    [Tooltip("With autoSpring: damping as a fraction of critical (1 = no bounce).")]
    [Range(0.05f, 1.5f)] public float dampingRatio = 0.6f;
    [Tooltip("Fixed spring strength (N/m), used when autoSpring is off.")]
    public float stiffness = 2500f;
    [Tooltip("Fixed spring damping, used when autoSpring is off.")]
    public float damping = 250f;
    [Tooltip("How far (m) the piston can compress/extend from rest.")]
    [Min(0.05f)] public float travel = 0.35f;

    [Header("Stiffness (F-menu)")]
    [Tooltip("1 = soft, 5 = the default, 10 = stiff. Scales the spring on top of the auto sizing.")]
    [Range(MinLevel, MaxLevel)] public int stiffnessLevel = 5;
    public const int MinLevel = 1;
    public const int MaxLevel = 10;

    /// <summary>Applied on the server via VehicleManager, mirrored to clients for the menu.</summary>
    public void SetStiffnessLevel(int level)
    {
        stiffnessLevel = Mathf.Clamp(level, MinLevel, MaxLevel);
        nextSpringRefresh = 0f;
    }

    /// <summary>Each level either side of 5 makes the spring about 28% stiffer or softer.</summary>
    float LevelFactor => Mathf.Pow(1.28f, stiffnessLevel - 5);

    [Header("Visual (auto-found: child named 'Piston')")]
    public Transform piston;

    private Vector3 pistonInitialPos;

    void Awake()
    {
        if (piston == null) piston = transform.Find("Piston");
        if (piston != null) pistonInitialPos = piston.localPosition;
    }

    // A suspension takes wiring from anything except plumbing: a fluid tank,
    // port or pump wired to a spring piston would mean nothing.
    public override bool CanConnectTo(VehiclePart other) =>
        base.CanConnectTo(other) &&
        !(other is FluidTankBlock || other is FluidPortBlock || other is FluidPumpBlock);

    protected override Joint CreateJoint(Rigidbody child, Rigidbody parent)
    {
        var cj = child.gameObject.AddComponent<ConfigurableJoint>();
        cj.anchor = child.transform.InverseTransformPoint(transform.position);
        cj.axis = child.transform.InverseTransformDirection(MountAxis);       // slide axis (joint X)
        cj.secondaryAxis = child.transform.InverseTransformDirection(transform.forward);
        cj.connectedBody = parent;    // null = sprung against the world (static base)
        cj.autoConfigureConnectedAnchor = true;

        // Only sliding along the piston axis; everything else locked.
        cj.xMotion = ConfigurableJointMotion.Limited;
        cj.yMotion = ConfigurableJointMotion.Locked;
        cj.zMotion = ConfigurableJointMotion.Locked;
        cj.angularXMotion = ConfigurableJointMotion.Locked;
        cj.angularYMotion = ConfigurableJointMotion.Locked;
        cj.angularZMotion = ConfigurableJointMotion.Locked;

        // HARD end stops (spring 0 = rigid limit). A soft limit with the
        // spring's own stiffness just let a heavy car sag straight through it.
        cj.linearLimit = new SoftJointLimit { limit = travel };
        cj.linearLimitSpring = new SoftJointLimitSpring { spring = 0f, damper = 0f };
        cj.targetPosition = Vector3.zero;

        springJoint = cj;
        ApplySpring(cj);

        return cj;
    }

    // ── Spring sizing ─────────────────────────────────────────────────────────

    private ConfigurableJoint springJoint;
    private float nextSpringRefresh;
    private static readonly List<DynamicBody> springScratch = new();

    protected override void OnJointRefreshed()
    {
        if (joint is ConfigurableJoint cj) ApplySpring(cj);
    }

    void FixedUpdate()
    {
        // Re-measure a few times a second. Masses are finalised in a batched
        // LateUpdate, so the load read when the joint is first built can be a
        // placeholder (measured live: a 20 N/m spring on a 400 kg car, which
        // bottomed out until the next refresh). Cheap: a walk over a handful
        // of bodies.
        if (!IsServer || springJoint == null || Time.time < nextSpringRefresh) return;
        ApplySpring(springJoint);
    }

    void ApplySpring(ConfigurableJoint cj)
    {
        if (cj == null) return;
        nextSpringRefresh = Time.time + 0.25f;

        float k = stiffness * LevelFactor, c = damping * Mathf.Sqrt(LevelFactor);

        if (autoSpring)
        {
            float load = SupportedMass();            // kg resting on this spring
            if (load > 0.01f)
            {
                float g = Mathf.Abs(Physics.gravity.y);
                float sag = Mathf.Clamp(restSag / LevelFactor, 0.06f, 0.95f);
                k = load * g / Mathf.Max(0.01f, sag * travel);
                c = 2f * dampingRatio * Mathf.Sqrt(k * load);
            }
        }

        cj.xDrive = new JointDrive
        {
            positionSpring = Mathf.Max(0f, k),
            positionDamper = Mathf.Max(0f, c),
            maximumForce = float.MaxValue
        };
    }

    /// <summary>
    /// Mass (kg) this spring holds up: the creation's total simulated mass,
    /// shared by wheel count, times the wheels hanging below this part. A
    /// suspension with no wheel under it (a bumper) carries its own child only.
    /// </summary>
    float SupportedMass()
    {
        springScratch.Clear();
        CollectWholeAssembly(OwnBody != null ? OwnBody : CurrentChildBody(), springScratch);

        float total = 0f;
        int wheels = 0;
        foreach (var b in springScratch)
        {
            if (b == null) continue;
            if (b.Rb != null) total += b.Rb.mass;
            if (b.Construct != null) foreach (var blk in b.Construct.Blocks) if (blk is WheelBlock) wheels++;
        }

        springScratch.Clear();
        CollectAssembly(CurrentChildBody(), springScratch);

        int below = 0;
        float childMass = 0f;
        foreach (var b in springScratch)
        {
            if (b == null) continue;
            if (b.Rb != null) childMass += b.Rb.mass;
            if (b.Construct != null) foreach (var blk in b.Construct.Blocks) if (blk is WheelBlock) below++;
        }

        // What sits ABOVE the spring presses on it; the wheel side itself is
        // below it and is carried by the ground, not by the spring.
        if (below > 0 && wheels > 0) return Mathf.Max(0f, total * below / wheels - childMass);
        return childMass;
    }

    // ── Visual: piston follows the child body along the mount axis ────────────
    void Update()
    {
        if (piston == null) return;

        if (childBlock == null)
        {
            piston.localPosition = pistonInitialPos;
            return;
        }

        // offset of the child block from its rest cell, projected on the axis
        float offset = Vector3.Dot(
            childBlock.transform.position - ChildCellCenter, MountAxis);
        if (float.IsNaN(offset) || float.IsInfinity(offset)) return;

        piston.localPosition = pistonInitialPos +
            Vector3.up * Mathf.Clamp(offset, -travel, travel) * 0.5f;
    }
}
