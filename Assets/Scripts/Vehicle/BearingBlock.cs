// Scripts/Vehicle/BearingBlock.cs
//
// Rotating bearing (see MountJointBlock for the split/joint mechanics).
//
//   • Mounts on the face you place it against; the disc points away from it.
//     The block on the disc side (local +Y) becomes a hinged rigidbody that
//     spins around the bearing axis.
//   • Engine wired to the bearing → throttle drives the hinge motor.
//     No engine / no throttle → free spin.
//   • Wheels mounted on a bearing stay rigid (they simulate their own
//     suspension + drive) — wire the wheel to the engine as usual.
//
// Collider is a TRIGGER so grid logic works without physical collision.
using UnityEngine;

public class BearingBlock : MountJointBlock
{
    [Header("Motor (driven by a connected engine)")]
    [Tooltip("Spin speed (deg/s) at full throttle.")]
    public float maxMotorSpeed = 360f;
    [Tooltip("Motor strength. Also brakes the hinge when throttle returns to 0.")]
    public float motorForce = 60f;

    [Header("Visual (auto-found: child named 'Disc')")]
    public Transform disc;

    private float motorInput;           // set by EngineBlock each server tick
    private Quaternion discInitialRot;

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

    void FixedUpdate()
    {
        if (!IsServer) return;

        if (joint is HingeJoint hinge)
        {
            bool driving = Mathf.Abs(motorInput) > 0.05f;
            hinge.useMotor = driving;
            if (driving)
            {
                JointMotor m = hinge.motor;
                m.targetVelocity = motorInput * maxMotorSpeed;
                m.force = motorForce;
                m.freeSpin = false;
                hinge.motor = m;

                if (childRb != null) childRb.WakeUp();
            }
        }

        // decay so the motor stops if the engine/seat disappears
        motorInput *= 0.85f;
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
