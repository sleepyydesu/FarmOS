// Scripts/Building/PhysicsSafety.cs
//
// A firewall for everything this game hands to PhysX.
//
// WHY THIS EXISTS
// ───────────────
// A construct went non-finite with the following captured at the moment of
// failure:
//
//     PREVIOUS step : vel=0.000E+000 angVel=0.000E+000
//     THIS step     : vel=(NaN, NaN, NaN)
//     joint         : none
//
// A body sitting at EXACT rest, carrying no joint of its own, with finite mass,
// inertia, centre of mass and pose, that becomes NaN in a single step. That is
// not a solver diverging under load — nothing was loading it. Something handed
// PhysX a NaN directly.
//
// THE TRAP THAT MAKES THIS EASY TO WRITE
// ──────────────────────────────────────
// Mathf.Clamp does NOT filter NaN. It is implemented as
//
//     if (value < min) value = min; else if (value > max) value = max;
//
// and every comparison against NaN is false, so a NaN sails straight through
// completely unclamped. WheelBlock computes its tyre forces and then clamps
// them to a traction budget, which reads as safe and is not: one NaN anywhere
// upstream (a zero-length normalize, a 0/0 slip ratio, a degenerate raycast
// normal) passes the clamp untouched and goes into AddForceAtPosition.
//
// Once a NaN force is applied, the body's velocity is NaN, and every body
// joined to it in the same solver island follows in the same step — which is
// exactly why the whole creation failed simultaneously and the wreckage never
// pointed at a culprit.
//
// So: nothing reaches a Rigidbody without passing through here. A bad value is
// dropped rather than applied, and the first one is reported with the component
// that produced it, so the source names itself instead of having to be guessed.
using UnityEngine;

public static class PhysicsSafety
{
    public static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

    public static bool IsFinite(Vector3 v) =>
        IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z);

    public static bool IsFinite(Quaternion q) =>
        IsFinite(q.x) && IsFinite(q.y) && IsFinite(q.z) && IsFinite(q.w) &&
        (q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w) > 0.0001f;

    /// <summary>Number of bad values this session has caught and dropped.</summary>
    public static int Rejections { get; private set; }

    /// <summary>Description of the first bad value caught, or null.</summary>
    public static string FirstRejection { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset()
    {
        Rejections = 0;
        FirstRejection = null;
    }

    /// <summary>
    /// AddForceAtPosition that refuses to poison the body. Returns false and
    /// reports the source when the force or the point of application is not a
    /// finite number.
    /// </summary>
    /// <summary>
    /// Largest force (N) any single call may apply. A NaN check alone is not
    /// enough: a merely ENORMOUS but finite force is applied happily, becomes an
    /// enormous velocity, and turns into infinity on the next integrate — one
    /// step later and one step further from the code that caused it.
    /// </summary>
    public const float MaxForce = 1e9f;

    public static bool AddForceAtPosition(Rigidbody rb, Vector3 force, Vector3 position,
                                          Object source, string tag)
    {
        if (rb == null || rb.isKinematic) return false;

        if (!IsFinite(force) || !IsFinite(position))
        {
            Reject(tag + " tried to apply force=" + force + " at position=" + position
                   + " to '" + rb.name + "'", source);
            return false;
        }

        if (force.sqrMagnitude > MaxForce * MaxForce)
        {
            Reject(tag + " tried to apply an absurd force of "
                   + force.magnitude.ToString("E3") + " N to '" + rb.name + "'", source);
            return false;
        }

        rb.AddForceAtPosition(force, position);
        return true;
    }

    /// <summary>AddForce with the same protection.</summary>
    public static bool AddForce(Rigidbody rb, Vector3 force, Object source, string tag)
    {
        if (rb == null || rb.isKinematic) return false;

        if (!IsFinite(force))
        {
            Reject(tag + " tried to apply force=" + force + " to '" + rb.name + "'", source);
            return false;
        }

        rb.AddForce(force);
        return true;
    }

    /// <summary>AddTorque with the same protection.</summary>
    public static bool AddTorque(Rigidbody rb, Vector3 torque, Object source, string tag)
    {
        if (rb == null || rb.isKinematic) return false;

        if (!IsFinite(torque))
        {
            Reject(tag + " tried to apply torque=" + torque + " to '" + rb.name + "'", source);
            return false;
        }

        rb.AddTorque(torque);
        return true;
    }

    private static void Reject(string message, Object source)
    {
        Rejections++;

        // Only the first is logged at error level. If something is producing a
        // NaN every frame, one report names it; five hundred just hide it.
        if (FirstRejection != null) return;

        FirstRejection = message;
        Debug.LogError("[PhysicsSafety] DROPPED a non-finite value — this is the source of "
                       + "the NaN, not a symptom of it.\n  " + message, source);
    }
}
