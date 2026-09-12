// Scripts/Building/ConstructDebug.cs
//
// Runtime kill-switches for bisecting a physics failure.
//
// WHY
// ───
// The NaN that tears creations apart has survived every targeted fix because
// every targeted fix was a hypothesis. The measurements have now ruled out,
// one at a time:
//
//   • Forces          — the PhysicsSafety firewall caught nothing before the
//                       failure; the wheel NaN it does catch happens AFTER, by
//                       reading an already-poisoned body.
//   • Energy runaway  — every body in the island had a normal velocity
//                       (1.8-3.0 m/s) on the step before. Nothing escalating.
//   • Joint structure — a clean tree. No cycles, no self-joints, anchors +-0.5.
//   • Mass ratios     — 10:1 across every joint after the clamp.
//   • Inertia/mass    — finite and positive on every body.
//   • Collider shapes — 83 merged boxes, none degenerate, no bad scales.
//
// A healthy island moving at walking pace that goes entirely NaN in a single
// step means the failure is in an INTERACTION between subsystems, not in any
// value we can look at while it is stopped. Guessing at that is what has cost
// the last several rounds.
//
// So: switch subsystems off one at a time and find out which one owns it.
// These are static so they can be flipped from the editor at runtime without a
// recompile, and they all default to OFF so shipping code is unaffected.
//
// PROTOCOL — one play session each, build a vehicle on the lift and release it:
//
//   1. NoJoints         = true   Bearings make no joints at all.
//                                No NaN => the joint solve owns it.
//   2. NoWheelForces    = true   Wheels apply nothing.
//                                No NaN => the wheel/ground interaction owns it.
//   3. NoCollisionIgnores = true Stop re-applying Physics.IgnoreCollision every
//                                collider rebuild.
//                                No NaN => the ignore churn owns it.
//   4. NoBuoyancy       = true   Buoyancy applies nothing.
//
// The first switch that makes the failure disappear is the answer, and the next
// fix is aimed instead of guessed.
using UnityEngine;

public static class ConstructDebug
{
    /// <summary>Bearings and suspensions create no physics joints.</summary>
    public static bool NoJoints;

    /// <summary>Wheels apply no suspension or tyre forces.</summary>
    public static bool NoWheelForces;

    /// <summary>Skip re-applying Physics.IgnoreCollision after collider rebuilds.</summary>
    public static bool NoCollisionIgnores;

    /// <summary>Buoyancy applies no force.</summary>
    public static bool NoBuoyancy;

    /// <summary>Skip the greedy collider rebuild entirely (constructs get no collision).</summary>
    public static bool NoMergedColliders;

    /// <summary>
    /// Bearings leave their hinge motor alone. Test 1 proved the hinge solve
    /// owns the NaN; this separates the JOINT from the thing DRIVING it.
    ///
    /// The suspicion: a bearing wired to a driver seat runs a velocity servo
    /// continuously — even at rest it "recentres", holding the hinge straight
    /// with a torque budget of max(motorForce, assemblyMass * torquePerKg).
    /// On a 600 kg creation that is ~27,000 N.m applied to a 59 kg knuckle with
    /// an inertia around 10 kg.m^2. A permanently-active servo with that much
    /// authority is a classic way to make a constraint solver diverge.
    /// </summary>
    public static bool NoBearingMotor;

    // Entering play mode triggers a domain reload, which resets every static
    // back to its field initialiser. A flag armed from the editor would
    // therefore be silently false by the time the game runs — the test would
    // look like it passed while actually having changed nothing. So the flags
    // live in PlayerPrefs and are reloaded on every runtime start.

    private const string Prefix = "ConstructDebug.";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void LoadFromPrefs()
    {
        NoJoints           = Get(nameof(NoJoints));
        NoWheelForces      = Get(nameof(NoWheelForces));
        NoCollisionIgnores = Get(nameof(NoCollisionIgnores));
        NoBuoyancy         = Get(nameof(NoBuoyancy));
        NoMergedColliders  = Get(nameof(NoMergedColliders));
        NoBearingMotor     = Get(nameof(NoBearingMotor));

        if (NoJoints || NoWheelForces || NoCollisionIgnores || NoBuoyancy
            || NoMergedColliders || NoBearingMotor)
            Debug.LogWarning("[ConstructDebug] BISECTION ACTIVE — " + Describe()
                             + "  (this is a diagnostic run, not normal behaviour)");
    }

    private static bool Get(string key) => PlayerPrefs.GetInt(Prefix + key, 0) != 0;

    /// <summary>Arms a bisection run. Survives the play-mode domain reload.</summary>
    public static void Arm(bool noJoints, bool noWheelForces, bool noCollisionIgnores,
                           bool noBuoyancy, bool noMergedColliders,
                           bool noBearingMotor = false)
    {
        PlayerPrefs.SetInt(Prefix + nameof(NoBearingMotor), noBearingMotor ? 1 : 0);
        NoBearingMotor = noBearingMotor;

        PlayerPrefs.SetInt(Prefix + nameof(NoJoints), noJoints ? 1 : 0);
        PlayerPrefs.SetInt(Prefix + nameof(NoWheelForces), noWheelForces ? 1 : 0);
        PlayerPrefs.SetInt(Prefix + nameof(NoCollisionIgnores), noCollisionIgnores ? 1 : 0);
        PlayerPrefs.SetInt(Prefix + nameof(NoBuoyancy), noBuoyancy ? 1 : 0);
        PlayerPrefs.SetInt(Prefix + nameof(NoMergedColliders), noMergedColliders ? 1 : 0);
        PlayerPrefs.Save();

        NoJoints = noJoints;
        NoWheelForces = noWheelForces;
        NoCollisionIgnores = noCollisionIgnores;
        NoBuoyancy = noBuoyancy;
        NoMergedColliders = noMergedColliders;
    }

    /// <summary>Turns every switch off and clears the saved state.</summary>
    public static void Clear() => Arm(false, false, false, false, false, false);

    public static string Describe() =>
        "NoJoints=" + NoJoints
        + " NoWheelForces=" + NoWheelForces
        + " NoCollisionIgnores=" + NoCollisionIgnores
        + " NoBuoyancy=" + NoBuoyancy
        + " NoMergedColliders=" + NoMergedColliders
        + " NoBearingMotor=" + NoBearingMotor;
}
