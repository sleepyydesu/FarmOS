// Scripts/Vehicle/BearingBlock.cs
//
// Rotating bearing (see MountJointBlock for the split/joint mechanics).
//
//   • Mounts on the face you place it against; the disc points away from it.
//   • Wired to a DRIVER SEAT → it is a STEERING bearing. A/D turns it to
//     ±maxSteerAngle and it re-centres when you let go. It is hard-limited to
//     that range by the hinge itself, so it can never swing round. A seat
//     always wins: an engine wired to a steering bearing is ignored.
//   • Wired to an ENGINE (and no seat) → it is a MOTOR bearing.
//       – With a WHEEL on it, it is a drive axle. The engine sizes the torque
//         from the whole creation's mass and the wheel speed from its own top
//         speed, and picks the spin direction so W always means "towards the
//         way the seat faces", whichever side of the car the bearing is on.
//         Space brakes; an empty seat holds the wheels (parking brake).
//       – With anything else on it, it simply spins (windmills, turntables).
//
// Collider is a TRIGGER so grid logic works without physical collision.
using System.Collections.Generic;
using UnityEngine;

public class BearingBlock : MountJointBlock
{
    [Header("Steering (driven by a connected driver seat)")]
    [Tooltip("Angle (deg) the bearing turns to at full A/D. Also its hard limit.")]
    public float maxSteerAngle = 35f;
    [Tooltip("How aggressively the servo chases the steering angle (1/s).")]
    public float steerGain = 8f;
    [Tooltip("Fastest the steering turns (deg/s).")]
    public float steerSlewSpeed = 150f;

    [Header("Motor (driven by a connected engine)")]
    [Tooltip("Spin speed (deg/s) at full throttle for a bearing WITHOUT a wheel. " +
             "Drive axles take their speed from the engine instead.")]
    public float maxMotorSpeed = 360f;
    [Tooltip("Minimum hinge torque (N·m). Scaled up by the load — see torquePerKg.")]
    public float motorForce = 200f;
    [Tooltip("Extra hinge torque per kg of the sub-assembly being turned. Only a " +
             "floor: the real budget is derived from the load's weight and reach, " +
             "then capped by what the child body can absorb in one step.")]
    public float torquePerKg = 12f;
    [Tooltip("Fraction of the drive torque used to slow a drive axle when the " +
             "throttle is released (engine braking). 0 = free-rolling.")]
    [Range(0f, 1f)] public float coastDrag = 0.04f;

    [Header("Servo authority")]
    [Tooltip("Fraction of the torque budget used while HOLDING a steering bearing " +
             "straight. It has to be full: a driven wheel sits off the steering " +
             "axis, so its own traction twists the column, and at half authority " +
             "that was enough to shove one side against its stop and send the car " +
             "off in a circle. The budget is still capped by the inertia ceiling.")]
    [Range(0.02f, 1f)]
    public float holdAuthority = 1f;

    [Tooltip("Gain used while holding straight (1/s).")]
    public float holdGain = 6f;

    [Header("Visual (auto-found: child named 'Disc')")]
    public Transform disc;

    // ── Inputs, refreshed every server tick by the engine / seat ─────────────
    private float motorInput;       // -1..1 from a connected EngineBlock
    private float steerInput;       // -1..1 from a connected DriverSeatBlock
    private bool  steerClaimed;     // a seat drove this bearing this tick
    private bool  motorClaimed;     // an engine drove this bearing this tick
    private bool  brakeInput;       // engine asked for the brake this tick
    private float driveSpeedDeg;    // wheel spin (deg/s) at full throttle, 0 = maxMotorSpeed
    private float driveTorque;      // engine-sized torque for a drive axle (N·m)

    private float freeSpinAngle;                 // visual angle when nothing is jointed
    private List<WheelBlock> mountedWheels = new();
    private float wheelRefreshTime;
    private SawbladeBlock mountedSaw;            // a blade on the disc spins much faster than a windmill

    private Quaternion discInitialRot;

    /// <summary>
    /// Bearings are GHOST blocks: they sit on the face between two cells and
    /// take no grid space, so the block mounted on the bearing ends up flush
    /// against the block it's bolted to — no empty cell in between.
    /// </summary>
    public override bool IsFlushMount => true;

    /// <summary>Wired to a driver seat — steering, never motor-driven.</summary>
    public bool IsSteeringBearing
    {
        get
        {
            foreach (var c in connections)
                if (c is DriverSeatBlock) return true;
            return false;
        }
    }

    /// <summary>A wheel sits directly on this bearing's disc.</summary>
    public bool HasWheels
    {
        get
        {
            if (Time.time >= wheelRefreshTime) RefreshMountedWheels();
            for (int i = mountedWheels.Count - 1; i >= 0; i--)
                if (mountedWheels[i] == null) mountedWheels.RemoveAt(i);
            return mountedWheels.Count > 0;
        }
    }

    /// <summary>Tyre radius of the wheel on this bearing (m), for turning ground speed into spin.</summary>
    public float WheelRadius
    {
        get
        {
            float r = 0f;
            if (HasWheels)
                foreach (var w in mountedWheels)
                    if (w != null) r = Mathf.Max(r, w.TyreRadius);
            return r > 0.05f ? r : 0.5f;
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Hinge angle, measured by us
    // ══════════════════════════════════════════════════════════════════════════
    //
    // HingeJoint.angle came back NaN on a live steering hinge (and on the wheel
    // hinge below it) while both bodies were perfectly finite. The old servo
    // treated a NaN reading as "let go", so the steering column went limp and
    // was free to swing all the way round — the "rotates completely and doesn't
    // stop" bug. It is also derived, and can jump by half a turn between frames.
    //
    // So the angle is measured geometrically instead: a reference direction
    // perpendicular to the axis is recorded on both sides when the joint is
    // built, and the angle is the signed angle between them about the axis.
    // atan2-based, so it cannot be NaN for finite poses. Sign matches
    // HingeJoint.angle/velocity/limits (positive = child turns about +axis),
    // which was verified against PhysX before this was written.

    private Vector3 parentRefLocal;   // in this bearing's local space
    private Vector3 childRefLocal;    // in the child body's local space
    private float lastAngle;

    private float MeasureAngle()
    {
        if (childRb == null) return lastAngle;

        Vector3 axis = MountAxis;
        Vector3 p = Vector3.ProjectOnPlane(transform.TransformDirection(parentRefLocal), axis);
        Vector3 c = Vector3.ProjectOnPlane(childRb.rotation * childRefLocal, axis);
        if (p.sqrMagnitude < 1e-8f || c.sqrMagnitude < 1e-8f) return lastAngle;

        float a = Vector3.SignedAngle(p, c, axis);
        if (!PhysicsSafety.IsFinite(a)) return lastAngle;

        lastAngle = a;
        return a;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Torque budget
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Torque budget for the hinge, sized to what it is actually carrying and —
    /// critically — capped by what the child body can absorb in one solver step.
    ///
    /// The cap is what stopped the NaN explosions (invariant 16): a velocity
    /// servo with far more authority than the motion needs overshoots by an
    /// order of magnitude, flips sign, and diverges. A drive may never inject
    /// more angular momentum per step than I·rate, the motion it is asking for.
    /// </summary>
    /// <param name="authority">0-1 scale on the load-derived budget.</param>
    /// <param name="rateDeg">Fastest rate (deg/s) this drive will ask for.</param>
    /// <param name="extra">Additional requirement (drive/brake/steer load), N·m.</param>
    float TorqueBudget(float authority, float rateDeg, float extra = 0f)
    {
        float load = ChildAssemblyMass();

        // Holding the load against gravity at its real reach.
        float lever = Mathf.Max(0.5f, ChildAssemblyReach());
        float gravity = load * Mathf.Abs(Physics.gravity.y) * lever;

        float want = Mathf.Max(Mathf.Max(motorForce, extra), Mathf.Max(gravity, load * torquePerKg))
                   * Mathf.Clamp01(authority);

        float inertia = EffectiveInertia();
        if (inertia > 1e-4f)
        {
            float maxRate = Mathf.Max(rateDeg, steerSlewSpeed) * Mathf.Deg2Rad;
            float step = Mathf.Max(Time.fixedDeltaTime, 1e-4f);
            want = Mathf.Min(want, inertia * maxRate / step);
        }

        return Mathf.Max(1f, want);
    }

    /// <summary>
    /// How far the sub-assembly on this bearing reaches from the hinge axis (m).
    /// The lever arm gravity — and, for a steering knuckle, tyre scrub — acts on.
    /// </summary>
    float ChildAssemblyReach()
    {
        if (childConstruct == null) return 0.5f;

        Vector3 axis = MountAxis.sqrMagnitude > 1e-6f ? MountAxis.normalized : Vector3.up;
        Vector3 hinge = transform.position;

        float worst = 0f;
        foreach (var block in childConstruct.Blocks)
        {
            if (block == null) continue;

            Vector3 offset = block.transform.position - hinge;
            offset -= axis * Vector3.Dot(offset, axis);

            float d = offset.magnitude;
            if (PhysicsSafety.IsFinite(d) && d > worst) worst = d;
        }

        // Anything hanging further down the chain (the wheel on a steering
        // column) is part of the lever too.
        foreach (var mount in childConstruct.mounts)
        {
            if (mount == null || mount.childConstruct == null) continue;
            Vector3 offset = mount.childConstruct.transform.position - hinge;
            offset -= axis * Vector3.Dot(offset, axis);
            float d = offset.magnitude;
            if (PhysicsSafety.IsFinite(d) && d > worst) worst = d;
        }

        return Mathf.Clamp(worst, 0.5f, 32f);
    }

    // ── Weight this bearing's sub-assembly carries through its wheels ─────────

    private float supportedWeightCache;
    private float supportedWeightExpiry;
    private static readonly List<DynamicBody> weightScratch = new();

    /// <summary>
    /// Share of the whole creation's weight (N) that rests on the wheels below
    /// this bearing. That is the load a steering bearing has to scrub round and
    /// a braking axle has to stop. Uses Rb.mass on purpose — that is what the
    /// solver actually has to move, mass-ratio floors included.
    /// </summary>
    public float SupportedWeight()
    {
        if (Time.time < supportedWeightExpiry) return supportedWeightCache;
        supportedWeightExpiry = Time.time + 1f;

        weightScratch.Clear();
        CollectWholeAssembly(OwnBody != null ? OwnBody : CurrentChildBody(), weightScratch);

        float total = 0f;
        int wheels = 0;
        foreach (var b in weightScratch)
        {
            if (b == null) continue;
            if (b.Rb != null) total += b.Rb.mass;
            if (b.Construct != null)
                foreach (var blk in b.Construct.Blocks)
                    if (blk is WheelBlock) wheels++;
        }

        weightScratch.Clear();
        CollectAssembly(CurrentChildBody(), weightScratch);
        int below = 0;
        foreach (var b in weightScratch)
            if (b != null && b.Construct != null)
                foreach (var blk in b.Construct.Blocks)
                    if (blk is WheelBlock) below++;

        supportedWeightCache = wheels > 0
            ? total * Mathf.Abs(Physics.gravity.y) * below / wheels
            : 0f;
        return supportedWeightCache;
    }

    /// <summary>
    /// Inertia (kg·m²) the hinge actually turns: the child body AND everything
    /// hanging off it, each about its own centre plus m·d² for its distance from
    /// the hinge line. A steering column on its own is a few kg·m², but it has
    /// to swing the wheel hanging a metre out from the axis too — measuring the
    /// column alone set the steering ceiling so low that the wheel's own
    /// traction could overpower it.
    /// </summary>
    float EffectiveInertia()
    {
        DynamicBody child = CurrentChildBody();
        if (child == null) return InertiaAboutAxis(childRb, MountAxis);

        Vector3 axis = MountAxis.sqrMagnitude > 1e-6f ? MountAxis.normalized : Vector3.up;
        Vector3 hinge = transform.position;

        inertiaScratch.Clear();
        CollectAssembly(child, inertiaScratch);

        float total = 0f;
        foreach (var b in inertiaScratch)
        {
            Rigidbody rb = b != null ? b.Rb : null;
            if (rb == null) continue;

            Vector3 r = rb.worldCenterOfMass - hinge;
            r -= axis * Vector3.Dot(r, axis);
            float term = InertiaAboutAxis(rb, axis) + rb.mass * r.sqrMagnitude;
            if (PhysicsSafety.IsFinite(term)) total += term;
        }
        return total;
    }

    private static readonly List<DynamicBody> inertiaScratch = new();

    /// <summary>
    /// Moment of inertia (kg·m²) of a body about a world axis. inertiaTensor is
    /// expressed in the body's PRINCIPAL frame, so the axis has to be rotated
    /// into that frame before the components can be combined. Measured about
    /// the centre of mass, which understates it — the safe direction.
    /// </summary>
    static float InertiaAboutAxis(Rigidbody rb, Vector3 worldAxis)
    {
        if (rb == null || worldAxis.sqrMagnitude < 1e-6f) return 0f;

        Vector3 I = rb.inertiaTensor;
        if (!PhysicsSafety.IsFinite(I)) return 0f;

        Vector3 a = Quaternion.Inverse(rb.rotation * rb.inertiaTensorRotation)
                  * worldAxis.normalized;
        if (!PhysicsSafety.IsFinite(a)) return 0f;

        float result = I.x * a.x * a.x + I.y * a.y * a.y + I.z * a.z * a.z;
        return PhysicsSafety.IsFinite(result) ? Mathf.Max(0f, result) : 0f;
    }

    void Awake()
    {
        if (disc == null) disc = transform.Find("Disc");
        if (disc != null) discInitialRot = disc.localRotation;
    }

    public override bool CanConnectTo(VehiclePart other) =>
        base.CanConnectTo(other) &&
        (other is EngineBlock || other is DriverSeatBlock);

    protected override Joint CreateJoint(Rigidbody child, Rigidbody parent)
    {
        var hinge = child.gameObject.AddComponent<HingeJoint>();
        hinge.anchor = child.transform.InverseTransformPoint(transform.position);
        hinge.axis = child.transform.InverseTransformDirection(MountAxis);
        hinge.connectedBody = parent;     // null = hinged to the world (static base)
        hinge.autoConfigureConnectedAnchor = true;

        // Angle references for MeasureAngle — any direction perpendicular to
        // the axis, recorded on both sides at the pose the joint is built in
        // (which is the rest pose, so 0° is "straight ahead").
        Vector3 axis = MountAxis.normalized;
        Vector3 refW = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.forward).normalized;
        parentRefLocal = transform.InverseTransformDirection(refW);
        childRefLocal = Quaternion.Inverse(child.rotation) * refW;
        lastAngle = 0f;
        limitsApplied = null;

        return hinge;
    }

    /// <summary>
    /// True when something IS sitting on the disc but no hinge could be made
    /// for it. The disc then stays still instead of free-spinning, because a
    /// disc merrily spinning with nothing attached looks exactly like a working
    /// bearing and hides the real problem.
    /// </summary>
    public bool IsJammed { get; private set; }

    protected override void OnJointRefreshed()
    {
        RefreshMountedWheels();
        IsJammed = joint == null && CurrentChild() != null;
    }

    /// <summary>Wheels bolted to the disc side.</summary>
    private void RefreshMountedWheels()
    {
        mountedWheels = FindMountChildWheels();
        mountedSaw = ChildBlock as SawbladeBlock;
        wheelRefreshTime = Time.time + 1f;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Inputs (server only)
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>Server: an engine spins this bearing (-1..1) for this tick. Spinner semantics.</summary>
    public void SetMotor(float throttle)
    {
        motorInput = Mathf.Clamp(throttle, -1f, 1f);
        driveSpeedDeg = 0f;
        driveTorque = 0f;
        brakeInput = false;
        motorClaimed = true;
    }

    /// <summary>
    /// Server: an engine drives this bearing as a wheel axle for this tick.
    /// </summary>
    /// <param name="throttle">-1..1, already signed so + moves the creation forward.</param>
    /// <param name="spinDegPerSec">Wheel spin at full throttle.</param>
    /// <param name="torque">Drive torque the engine allots this axle (N·m).</param>
    /// <param name="brake">Hold the wheel still.</param>
    public void SetDrive(float throttle, float spinDegPerSec, float torque, bool brake)
    {
        motorInput = Mathf.Clamp(throttle, -1f, 1f);
        driveSpeedDeg = Mathf.Max(0f, spinDegPerSec);
        driveTorque = Mathf.Max(0f, torque);
        brakeInput = brake;
        motorClaimed = true;
    }

    /// <summary>Server: driver seat sets steering (-1..1) for this tick.</summary>
    public void SetSteer(float amount)
    {
        steerInput = Mathf.Clamp(amount, -1f, 1f);
        steerClaimed = true;
    }

    /// <summary>
    /// Which way this axle must spin for positive throttle to move the creation
    /// along <paramref name="forward"/>. A wheel rolling without slip moves at
    /// v = ω × (r·up), so spinning about +axis moves it along axis × up.
    /// Left and right wheels have opposite axes, which is why one sign for
    /// every bearing sent the car round in circles.
    /// </summary>
    public float DriveSign(Vector3 forward, Vector3 up)
    {
        Vector3 roll = Vector3.Cross(MountAxis, up);
        float s = roll.sqrMagnitude > 1e-6f && forward.sqrMagnitude > 1e-6f
            ? Vector3.Dot(roll.normalized, forward.normalized)
            : 0f;

        // Only change our mind when the answer is unambiguous. An axle pointing
        // nearly along the direction of travel gives s ≈ 0, and letting noise
        // decide made the wheel alternate direction every few frames.
        if (Mathf.Abs(s) > 0.25f) driveSign = s < 0f ? -1f : 1f;

        return driveSign == 0f ? 1f : driveSign;
    }

    private float driveSign;

    void FixedUpdate()
    {
        if (!IsServer) return;

        // Bisection switch: leave the hinge completely passive.
        if (ConstructDebug.NoBearingMotor)
        {
            if (joint is HingeJoint passive)
            {
                passive.useMotor = false;
                passive.useSpring = false;
            }

            steerClaimed = false;
            motorClaimed = false;
            return;
        }

        if (joint is HingeJoint hinge)
        {
            bool steeringRole = IsSteeringBearing;
            ApplyLimits(hinge, steeringRole);

            if (steeringRole)
            {
                // A seat is wired: this bearing steers and nothing else. With
                // no input (or an empty seat) it holds straight.
                bool turning = steerClaimed && Mathf.Abs(steerInput) > 0.01f;
                ApplySteering(hinge, turning ? steerInput : 0f, !turning);
            }
            else if (motorClaimed)
            {
                if (brakeInput) ApplyBrake(hinge);
                else if (Mathf.Abs(motorInput) > 0.05f) ApplyMotor(hinge);
                else if (driveTorque > 0f) ApplyCoast(hinge);
                else ReleaseHinge(hinge);
            }
            else ReleaseHinge(hinge);
        }
        else if (motorClaimed && Mathf.Abs(motorInput) > 0.05f && !IsJammed)
        {
            // Genuinely nothing on the bearing — spin the disc so the player can
            // see it responding to the throttle.
            freeSpinAngle += motorInput * maxMotorSpeed * Time.fixedDeltaTime;
        }

        // Decay so the bearing goes free if the engine/seat disappears.
        steerClaimed = false;
        motorClaimed = false;
        motorInput *= 0.85f;
    }

    // ── Steering ──────────────────────────────────────────────────────────────

    private bool? limitsApplied;

    /// <summary>
    /// Steering bearings are hard-limited to ±maxSteerAngle by the hinge
    /// itself. The servo aims inside that range; the limit is what guarantees
    /// the column can never swing round, whatever the servo or the terrain does.
    /// </summary>
    void ApplyLimits(HingeJoint hinge, bool limited)
    {
        if (limitsApplied == limited) return;
        limitsApplied = limited;

        if (limited)
        {
            float lim = Mathf.Clamp(maxSteerAngle + 1f, 1f, 170f);
            hinge.limits = new JointLimits { min = -lim, max = lim, bounciness = 0f };
        }
        hinge.useLimits = limited;
    }

    /// <summary>
    /// Velocity servo on the hinge motor: asks for a rotation SPEED
    /// proportional to the angle error, capped at the slew rate, with a torque
    /// budget sized to the load — enough to scrub a loaded tyre round.
    /// </summary>
    void ApplySteering(HingeJoint hinge, float amount, bool holding)
    {
        hinge.useSpring = false;
        hinge.useMotor = true;

        float angle = MeasureAngle();
        float target = amount * maxSteerAngle;
        float error = Mathf.DeltaAngle(angle, target);
        float gain = holding ? holdGain : steerGain;

        float rate = Mathf.Clamp(error * gain, -steerSlewSpeed, steerSlewSpeed);
        if (!PhysicsSafety.IsFinite(rate)) rate = 0f;

        // A wheel that sits off the steering axis twists it: its traction (at
        // most weight × friction) acts on a lever the length of the offset, and
        // that torque REVERSES when the car rolls backwards. At a 1.5× margin
        // the servo lost the moment the car changed direction and the wheels
        // flicked to the opposite lock — "turning right sometimes turns left".
        // 3× covers the direction change and a sliding tyre; the inertia ceiling
        // below still caps what the servo may actually inject per step.
        float scrub = SupportedWeight() * 1.1f * 3f * ChildAssemblyReach();

        JointMotor m = hinge.motor;
        m.targetVelocity = rate;
        m.force = TorqueBudget(holding ? holdAuthority : 1f, steerSlewSpeed, scrub);
        m.freeSpin = false;
        hinge.motor = m;

        if (childRb != null) childRb.WakeUp();
    }

    // ── Motor / drive ─────────────────────────────────────────────────────────

    float SpinRateDeg => driveSpeedDeg > 0f ? driveSpeedDeg
                       : mountedSaw != null ? mountedSaw.fullSpeed : maxMotorSpeed;

    void ApplyMotor(HingeJoint hinge)
    {
        hinge.useSpring = false;
        hinge.useMotor = true;

        JointMotor m = hinge.motor;
        m.targetVelocity = motorInput * SpinRateDeg;
        m.force = TorqueBudget(1f, SpinRateDeg, driveTorque);
        m.freeSpin = false;
        hinge.motor = m;

        if (childRb != null) childRb.WakeUp();

        ReportStall(m.targetVelocity);
    }

    /// <summary>Holds a drive axle still: enough torque to lock a loaded tyre.</summary>
    void ApplyBrake(HingeJoint hinge)
    {
        hinge.useSpring = false;
        hinge.useMotor = true;

        float lockTorque = SupportedWeight() * 1.3f * WheelRadius;

        JointMotor m = hinge.motor;
        m.targetVelocity = 0f;
        m.force = TorqueBudget(1f, SpinRateDeg, Mathf.Max(driveTorque * 1.5f, lockTorque));
        m.freeSpin = false;
        hinge.motor = m;

        stallSince = -1f;
    }

    /// <summary>Throttle released: roll on, with a little engine braking.</summary>
    void ApplyCoast(HingeJoint hinge)
    {
        hinge.useSpring = false;
        hinge.useMotor = coastDrag > 0f;

        JointMotor m = hinge.motor;
        m.targetVelocity = 0f;
        m.force = Mathf.Max(1f, driveTorque * coastDrag);
        m.freeSpin = false;
        hinge.motor = m;

        stallSince = -1f;
    }

    private float stallSince = -1f;

    /// <summary>
    /// A hinge motor that is asking for speed and getting none is being held by
    /// something — usually geometry fouling the chassis. Say so instead of
    /// letting it read as "the engine stopped".
    /// </summary>
    void ReportStall(float targetDegPerSec)
    {
        // A drive axle under load legitimately turns slower than asked (it is
        // pushing a car), so only non-wheel bearings are checked.
        if (childRb == null || Mathf.Abs(targetDegPerSec) < 1f || driveTorque > 0f)
        {
            stallSince = -1f;
            return;
        }

        float actual = Mathf.Abs(Vector3.Dot(childRb.angularVelocity, MountAxis))
                     * Mathf.Rad2Deg;

        if (actual > Mathf.Abs(targetDegPerSec) * 0.05f)
        {
            stallSince = -1f;
            return;
        }

        if (stallSince < 0f) { stallSince = Time.time; return; }
        if (Time.time - stallSince < 1f) return;

        Report($"STALLED: motor asking for {targetDegPerSec:F0} deg/s with " +
               $"{TorqueBudget(1f, SpinRateDeg):F0} N.m but the child is turning at {actual:F1} deg/s — " +
               "something is physically blocking it (geometry fouling the chassis, " +
               "or the child welded to another body).");
    }

    /// <summary>Not driven by anything right now — let the hinge spin freely.</summary>
    void ReleaseHinge(HingeJoint hinge)
    {
        hinge.useSpring = false;
        hinge.useMotor = false;
    }

    // ── Visual: disc mirrors whatever this bearing is actually doing ─────────
    void Update()
    {
        if (disc == null) return;

        float angle;
        if (joint is HingeJoint)
        {
            // Server: our own measurement. Clients have no joint and take the
            // else branch, but they see the child move via its NetworkTransform.
            angle = MeasureAngle();
        }
        else angle = freeSpinAngle;

        if (!PhysicsSafety.IsFinite(angle)) return;
        disc.localRotation = Quaternion.AngleAxis(angle, Vector3.up) * discInitialRot;
    }
}
