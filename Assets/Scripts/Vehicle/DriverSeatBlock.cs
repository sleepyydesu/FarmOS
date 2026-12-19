// Scripts/Vehicle/DriverSeatBlock.cs
//
// The place a player sits to drive. Interact (E) to enter/exit.
//
// Multiplayer flow (all through VehicleManager, server-authoritative):
//   enter:  client E → RpcRequestEnterSeat → server validates → observers set occupant
//   drive:  owner sends throttle/steer every frame → server stores it here →
//           server FixedUpdate feeds connected engines & steers wheels
//   exit:   client E → RpcRequestExitSeat → observers clear occupant
//
// Controls: W/S is throttle to the wired engines, A/D steers, Space brakes,
// and the number keys work the switches and buttons wired to the seat.
//   • W/S → every ENGINE wired to this seat, which spins the bearings wired to
//     it. Wheels on those bearings drive the creation.
//   • A/D → every BEARING wired to this seat (Scrap Mechanic style) turns to an
//     angle and re-centres when released. D always turns the creation right:
//     the sign is worked out per bearing from which way it faces and whether
//     it is ahead of or behind the centre of mass (rear steering is reversed).
//   • Nobody in the seat → the drive axles hold still (parking brake).
using System.Collections.Generic;
using FishNet.Object;
using UnityEngine;

public class DriverSeatBlock : VehiclePart
{
    [Header("Seat")]
    public Vector3 sitOffset = new(0f, 0.4f, 0f);
    public Vector3 exitOffset = new(1.2f, 1.2f, 0f);

    [Header("Steering")]
    [Tooltip("Unused: each steering bearing has its own maxSteerAngle. Kept so " +
             "existing prefabs and the setup menu still compile.")]
    [Min(0f)] public float maxSteerAngle = 30f;

    // ── Occupancy (replicated via VehicleManager) ─────────────────────────────
    public NetworkObject Occupant { get; private set; }
    public bool IsOccupied => Occupant != null;

    // ── Latest drive input (server-side) ──────────────────────────────────────
    private Vector2 driveInput;   // x = steer, y = throttle
    private bool brakeInput;

    public Vector3 SeatAnchorPosition => transform.TransformPoint(sitOffset);
    public Quaternion SeatAnchorRotation => transform.rotation;

    public Vector3 GetExitPosition()
    {
        Vector3 world = transform.TransformPoint(exitOffset);

        // never drop the player below terrain
        if (TerrainManager.Instance != null)
        {
            float ground = TerrainManager.Instance.SampleHeight(world.x, world.z);
            world.y = Mathf.Max(world.y, ground + 1.2f);
        }
        return world;
    }

    public override bool CanConnectTo(VehiclePart other) =>
        base.CanConnectTo(other) &&
        (other is EngineBlock || other is BearingBlock || other is ControlBlock);

    /// <summary>Most switches and buttons a seat's bar holds (keys 1 to 0).</summary>
    public const int MaxControls = 10;

    /// <summary>The switches and buttons wired to this seat, in the order they were wired.</summary>
    public void GetControls(System.Collections.Generic.List<ControlBlock> into)
    {
        into.Clear();
        foreach (VehiclePart c in connections)
            if (c is ControlBlock ctl && into.Count < MaxControls) into.Add(ctl);
    }

    // ── Called by VehicleManager on every machine ─────────────────────────────

    public void SetOccupant(NetworkObject player)
    {
        Occupant = player;

        if (player == null || !player.TryGetComponent(out PlayerController pc)) return;

        // On EVERY machine, not just the owner: the player's body capsule is a
        // static collider that ends up buried in this seat, and the server —
        // which simulates the vehicle — has a copy of it too. Left enabled it
        // shoves the chassis into the ground hard enough to snap the bearings
        // (see PlayerController.SetSeatedCollision).
        pc.SetSeatedCollision(true);

        if (player.IsOwner) pc.EnterSeat(this);
    }

    public void ClearOccupant()
    {
        NetworkObject player = Occupant;
        Occupant = null;

        if (player == null || !player.TryGetComponent(out PlayerController pc)) return;

        if (player.IsOwner) pc.ExitSeat(GetExitPosition());

        // Restored once the capsule is clear of the vehicle, not immediately.
        pc.SetSeatedCollision(false);
    }

    private float lastInputTime;

    /// <summary>Server: store the occupant's latest input.</summary>
    public void SetDriveInput(Vector2 input, bool brake)
    {
        driveInput = Vector2.ClampMagnitude(input, 1.5f);
        brakeInput = brake;
        lastInputTime = Time.time;
    }

    // ── Server simulation ─────────────────────────────────────────────────────

    void FixedUpdate()
    {
        if (!IsServer) return;

        // Safety: if the driver's input packets stop arriving (disconnect,
        // packet loss), let go of the pedals instead of driving forever.
        bool inputFresh = Time.time - lastInputTime < 1.5f;

        float throttle = IsOccupied && inputFresh ? driveInput.y : 0f;
        float steer = IsOccupied && inputFresh ? driveInput.x : 0f;

        // An empty seat holds the wheels, so a parked creation stays parked.
        bool brake = !IsOccupied || (inputFresh && brakeInput);

        // Engines wired to this seat spin their bearings. No "same body as the
        // seat" filter — a seat may sit on a cabin jointed to the chassis, and
        // an engine may live on a sub-assembly. Anything WIRED responds.
        foreach (var engine in GetConnected<EngineBlock>(throughBearings: true))
            if (engine != null) engine.Drive(throttle, Time.fixedDeltaTime, brake, this);

        // A/D turns every bearing wired to this seat. Kept up at zero input so
        // a parked vehicle holds its steering straight.
        foreach (var bearing in GetConnected<BearingBlock>())
            if (bearing != null) bearing.SetSteer(steer * SteerSign(bearing));
    }

    /// <summary>
    /// +1 or -1 so that D turns the creation RIGHT through this bearing.
    ///
    /// Two parts to it. A hinge turning by +θ about its axis turns the wheels by
    /// +θ about the seat's up if the axis points up, and by −θ if it points down
    /// (a bearing on the underside of the chassis — the usual steering mount).
    /// And wheels BEHIND the axles must turn the opposite way to steer the same
    /// direction.
    ///
    /// The front/back test used to measure against the centre of MASS, which
    /// moves: weight transfer under braking, a passenger, a block added. A
    /// steering bearing sitting near it changed sides mid-corner and the
    /// steering reversed — "turning right sometimes turns left". It now measures
    /// against the WHEELBASE (the average of the creation's wheels), which is
    /// fixed geometry, and the decision is remembered and only revised when the
    /// bearing is clearly (>0.5 m) on one side.
    /// </summary>
    float SteerSign(BearingBlock bearing)
    {
        float axisSign = Vector3.Dot(bearing.MountAxis, transform.up) < 0f ? -1f : 1f;

        float offset = Vector3.Dot(bearing.transform.position - WheelbaseCentre(),
                                   transform.forward);

        if (!steerEnds.TryGetValue(bearing, out float end) || Mathf.Abs(offset) > 0.5f)
        {
            end = offset < 0f ? -1f : 1f;
            steerEnds[bearing] = end;
        }

        return axisSign * end;
    }

    // +1 = this bearing steers like a front axle, -1 = like a rear one.
    private readonly Dictionary<BearingBlock, float> steerEnds = new();

    // Stored in the SEAT'S OWN SPACE, not in world space. A cached world point
    // is metres behind a car doing 15 m/s a second later, which made every
    // steering bearing read as "behind the axles" and the steering reverse
    // while driving. The seat and the bearings ride the same chassis, so a
    // local point stays valid however far the creation travels.
    private Vector3 wheelbaseLocal;
    private bool hasWheelbase;
    private float wheelbaseExpiry = float.MinValue;

    /// <summary>
    /// Average position of every wheel in the creation. Fixed geometry, unlike
    /// the centre of mass, so front/rear never flips under load.
    /// </summary>
    Vector3 WheelbaseCentre()
    {
        if (hasWheelbase && Time.time < wheelbaseExpiry)
            return transform.TransformPoint(wheelbaseLocal);

        wheelbaseExpiry = Time.time + 1f;

        centreScratch.Clear();
        MountJointBlock.CollectWholeAssembly(Body, centreScratch);

        Vector3 sum = Vector3.zero;
        int wheels = 0;
        foreach (var b in centreScratch)
        {
            if (b == null) continue;
            foreach (var w in b.GetComponentsInChildren<WheelBlock>())
                if (w != null) { sum += w.transform.position; wheels++; }
        }

        Vector3 centre = wheels > 0 ? sum / wheels : CreationCentre();
        wheelbaseLocal = transform.InverseTransformPoint(centre);
        hasWheelbase = true;
        return centre;
    }

    private Vector3 centreLocal;
    private bool hasCentre;
    private float centreExpiry = float.MinValue;
    private static readonly List<DynamicBody> centreScratch = new();

    /// <summary>
    /// Mass-weighted centre of the whole creation, refreshed once a second and
    /// held in the seat's own space so it travels with the vehicle.
    /// </summary>
    Vector3 CreationCentre()
    {
        if (hasCentre && Time.time < centreExpiry)
            return transform.TransformPoint(centreLocal);

        centreExpiry = Time.time + 1f;

        centreScratch.Clear();
        MountJointBlock.CollectWholeAssembly(Body, centreScratch);

        Vector3 sum = Vector3.zero;
        float mass = 0f;
        foreach (var b in centreScratch)
        {
            if (b == null || b.Rb == null) continue;
            sum += b.Rb.worldCenterOfMass * b.Rb.mass;
            mass += b.Rb.mass;
        }

        Vector3 centre = mass > 0f ? sum / mass : transform.position;
        centreLocal = transform.InverseTransformPoint(centre);
        hasCentre = true;
        return centre;
    }

    // Seat removed while someone sits in it → kick them out (server tells everyone).
    public override void OnRemoved()
    {
        if (IsServer && IsOccupied && VehicleManager.Instance != null)
            VehicleManager.Instance.ServerForceExit(this);

        base.OnRemoved();
    }
}
