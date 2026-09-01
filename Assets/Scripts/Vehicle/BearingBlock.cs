// Scripts/Vehicle/BearingBlock.cs
//
// Rotating bearing (see MountJointBlock for the split/joint mechanics).
//
//   • Mounts on the face you place it against; the disc points away from it.
//     The block on the disc side (local +Y) becomes a hinged rigidbody that
//     spins around the bearing axis.
//   • Engine wired to the bearing → throttle drives the hinge motor (W/S).
//     No engine / no throttle → free spin.
//   • Driver seat wired to the bearing → it STEERS: A/D springs the hinge to a
//     target angle and it re-centres when you let go. Steering wins over the
//     motor, so a bearing wired to both is a steering bearing.
//   • Wheels mounted on a bearing stay rigid (they simulate their own
//     suspension + drive) — wire the wheel to the engine as usual.
//
// Collider is a TRIGGER so grid logic works without physical collision.
using UnityEngine;

public class BearingBlock : MountJointBlock
{
    [Header("Steering (driven by a connected driver seat)")]
    [Tooltip("Angle (deg) the bearing turns to at full A/D.")]
    public float maxSteerAngle = 35f;
    [Tooltip("How hard it pulls toward the steering angle.")]
    public float steerSpring = 6000f;
    [Tooltip("Damping on the steering spring — too low and it oscillates.")]
    public float steerDamper = 600f;

    [Header("Motor (driven by a connected engine)")]
    [Tooltip("Spin speed (deg/s) at full throttle.")]
    public float maxMotorSpeed = 360f;
    [Tooltip("Motor strength. Also brakes the hinge when throttle returns to 0.")]
    public float motorForce = 60f;

    [Header("Visual (auto-found: child named 'Disc')")]
    public Transform disc;

    private float motorInput;           // set by EngineBlock each server tick
    private float steerTarget;          // deg, set by DriverSeatBlock
    private bool steering;              // a seat claimed this bearing this tick
    private Quaternion discInitialRot;

    /// <summary>
    /// Bearings are GHOST blocks: they sit on the face between two cells and
    /// take no grid space, so the block mounted on the bearing ends up flush
    /// against the block it's bolted to — no empty cell in between.
    /// </summary>
    public override bool IsFlushMount => true;

    void Awake()
    {
        if (disc == null) disc = transform.Find("Disc");
        if (disc != null) discInitialRot = disc.localRotation;
    }

    public override bool CanConnectTo(VehiclePart other) =>
        base.CanConnectTo(other) && !(other is FuelContainerBlock);

    protected override Joint CreateJoint(Rigidbody child, Rigidbody parent)
    {
        var hinge = child.gameObject.AddComponent<HingeJoint>();
        hinge.anchor = child.transform.InverseTransformPoint(transform.position);
        hinge.axis = child.transform.InverseTransformDirection(MountAxis);
        hinge.connectedBody = parent;     // null = hinged to the world (static base)
        hinge.autoConfigureConnectedAnchor = true;
        return hinge;
    }

    // ── Motor (server only, fed by EngineBlock.Drive) ─────────────────────────

    /// <summary>Server: engine sets throttle (-1..1) for this tick.</summary>
    public void SetMotor(float throttle) => motorInput = Mathf.Clamp(throttle, -1f, 1f);

    /// <summary>
    /// Server: driver seat sets steering (-1..1) for this tick. The hinge is
    /// sprung to the matching angle, so releasing A/D re-centres it. Joints are
    /// built at the creation's rest pose, so angle 0 is "straight ahead".
    /// </summary>
    public void SetSteer(float amount)
    {
        steerTarget = Mathf.Clamp(amount, -1f, 1f) * maxSteerAngle;
        steering = true;
    }

    void FixedUpdate()
    {
        if (!IsServer) return;

        if (joint is HingeJoint hinge)
        {
            if (steering) ApplySteering(hinge);
            else ApplyMotor(hinge);
        }

        // decay so the bearing goes free if the engine/seat disappears
        steering = false;
        motorInput *= 0.85f;
    }

    void ApplySteering(HingeJoint hinge)
    {
        hinge.useMotor = false;
        hinge.useSpring = true;

        JointSpring spring = hinge.spring;
        spring.spring = steerSpring;
        spring.damper = steerDamper;
        spring.targetPosition = steerTarget;
        hinge.spring = spring;

        if (childRb != null) childRb.WakeUp();
    }

    void ApplyMotor(HingeJoint hinge)
    {
        hinge.useSpring = false;

        bool driving = Mathf.Abs(motorInput) > 0.05f;
        hinge.useMotor = driving;
        if (!driving) return;

        JointMotor m = hinge.motor;
        m.targetVelocity = motorInput * maxMotorSpeed;
        m.force = motorForce;
        m.freeSpin = false;
        hinge.motor = m;

        if (childRb != null) childRb.WakeUp();
    }

    // ── Visual: disc mirrors the hinge angle (server/host only has the joint) ─
    void Update()
    {
        if (disc == null || joint is not HingeJoint hinge) return;

        float angle = hinge.angle;
        if (float.IsNaN(angle) || float.IsInfinity(angle)) return;

        disc.localRotation = Quaternion.AngleAxis(angle, Vector3.up) * discInitialRot;
    }
}
