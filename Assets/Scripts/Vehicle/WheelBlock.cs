// Scripts/Vehicle/WheelBlock.cs
//
// Placeholder wheel with Scrap-Mechanic-style spring/damper suspension.
//
// Physics model (server only — clients just see synced block transforms):
//   • The wheel's collider is a TRIGGER, so the vehicle never rests on the
//     wheel mesh itself. Instead a raycast spring (suspension) pushes the
//     DynamicBody's rigidbody up from the ground.
//   • Drive force (set by a connected EngineBlock every server tick) is
//     applied along the steered forward direction while grounded.
//   • Lateral grip cancels sideways sliding; rolling resistance slows the
//     vehicle when no throttle is applied.
//
// Orientation: local X is the AXLE, local -Y is the suspension/ground
// direction and local Z is the rolling direction. Placement points the axle
// out of whichever face you mount the wheel on (GridSnap.GetMountRotation with
// Vector3.right), so a wheel on the side of a chassis stands up correctly; R
// spins it about the axle to pick which way is "up".
using UnityEngine;

public class WheelBlock : VehiclePart
{
    [Header("Suspension")]
    [Min(0.05f)] public float wheelRadius = 0.75f;      // 1.5 m tyre
    [Min(0.05f)] public float suspensionRest = 0.5f;    // travel length below block center
    [Min(1f)]    public float springPerMass = 65f;       // spring constant per kg of supported mass
    [Min(0f)]    public float damperPerMass = 7f;

    [Header("Drive & Grip")]
    [Min(0f)] public float lateralGrip = 5f;             // sideways velocity cancellation
    [Min(0f)] public float rollingResistance = 0.6f;
    [Min(0f)] public float brakeStrength = 6f;
    [Min(0f)] public float maxSteerAngle = 32f;

    [Header("Visual (auto-found: child named 'Visual')")]
    public Transform visual;

    // ── Runtime state (server sets, visuals read) ─────────────────────────────
    public bool  IsGrounded { get; private set; }
    private float driveForce;       // N, set by EngineBlock each server tick
    private float steerAngle;       // deg, set by DriverSeatBlock each server tick
    private bool  braking;

    private float spinDegrees;
    private Vector3 lastPos;

    // cached siblings for mass share (refreshed on reparent + periodically,
    // since blocks can be added to the body without the parent changing)
    private WheelBlock[] siblingWheels;
    private Transform cachedParent;
    private float siblingCacheExpiry;

    void Awake()
    {
        if (visual == null) visual = transform.Find("Visual");
        lastPos = transform.position;
    }

    /// <summary>Server: engine sets the drive force for this tick.</summary>
    public void SetDrive(float force) => driveForce = force;

    /// <summary>Server: seat sets the steering angle (deg) for this tick.</summary>
    public void SetSteer(float angleDeg) =>
        steerAngle = Mathf.Clamp(angleDeg, -maxSteerAngle, maxSteerAngle);

    public void SetBrake(bool brake) => braking = brake;

    public override bool CanConnectTo(VehiclePart other) =>
        base.CanConnectTo(other) &&
        (other is EngineBlock || other is BearingBlock || other is DriverSeatBlock);

    void FixedUpdate()
    {
        if (!IsServer) return;

        Rigidbody rb = BodyRb;
        if (rb == null || rb.isKinematic)
        {
            IsGrounded = false;
            driveForce = 0f;
            return;
        }

        SimulateSuspension(rb);

        // decay drive so wheels stop pushing if the engine/seat disappears
        driveForce *= 0.85f;
    }

    void SimulateSuspension(Rigidbody rb)
    {
        Vector3 up = transform.up;
        Vector3 origin = transform.position;
        float rayLen = suspensionRest + wheelRadius;

        int groundMask = LayerMask.GetMask("Terrain", "Default");
        IsGrounded = Physics.Raycast(origin, -up, out RaycastHit hit, rayLen, groundMask,
                                     QueryTriggerInteraction.Ignore);
        if (!IsGrounded) return;

        float massShare = rb.mass / Mathf.Max(1, SiblingWheelCount());

        // ── Spring + damper ───────────────────────────────────────────────────
        float compression = rayLen - hit.distance;
        Vector3 pointVel = rb.GetPointVelocity(origin);
        float upVel = Vector3.Dot(pointVel, up);

        float springForce = compression * springPerMass * massShare
                          - upVel * damperPerMass * massShare;
        if (springForce > 0f)
            rb.AddForceAtPosition(up * springForce, origin);

        // ── Steered axes on the ground plane ──────────────────────────────────
        Quaternion steer = Quaternion.AngleAxis(steerAngle, up);
        Vector3 fwd = Vector3.ProjectOnPlane(steer * transform.forward, hit.normal).normalized;
        Vector3 right = Vector3.ProjectOnPlane(steer * transform.right, hit.normal).normalized;

        float fwdSpeed = Vector3.Dot(pointVel, fwd);
        float latSpeed = Vector3.Dot(pointVel, right);

        // ── Drive / brake / rolling resistance ────────────────────────────────
        if (braking)
            rb.AddForceAtPosition(-fwd * fwdSpeed * brakeStrength * massShare, origin);
        else if (Mathf.Abs(driveForce) > 0.01f)
            rb.AddForceAtPosition(fwd * driveForce, origin);
        else
            rb.AddForceAtPosition(-fwd * fwdSpeed * rollingResistance * massShare, origin);

        // ── Lateral grip ──────────────────────────────────────────────────────
        rb.AddForceAtPosition(-right * latSpeed * lateralGrip * massShare, origin);
    }

    int SiblingWheelCount()
    {
        if (transform.parent != cachedParent || siblingWheels == null ||
            Time.time >= siblingCacheExpiry)
        {
            cachedParent = transform.parent;
            siblingCacheExpiry = Time.time + 1f;
            siblingWheels = cachedParent != null
                ? cachedParent.GetComponentsInChildren<WheelBlock>()
                : new[] { this };
        }
        return siblingWheels.Length;
    }

    // ── Visuals (run on every machine, driven by observed motion) ────────────
    void Update()
    {
        if (visual == null) return;

        float dt = Time.deltaTime;
        if (dt > 0f)
        {
            Vector3 vel = (transform.position - lastPos) / dt;
            float fwdSpeed = Vector3.Dot(vel, transform.forward);
            spinDegrees += (fwdSpeed / Mathf.Max(0.05f, wheelRadius)) * Mathf.Rad2Deg * dt;
            spinDegrees %= 360f;
        }
        lastPos = transform.position;

        visual.localRotation =
            Quaternion.AngleAxis(steerAngle, Vector3.up) *
            Quaternion.AngleAxis(spinDegrees, Vector3.right);
    }
}
