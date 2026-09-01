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
// Controls: W/S is throttle to the wired engines, A/D steers.
//   • A/D turns every BEARING wired to this seat (Scrap Mechanic style) — the
//     bearing springs to an angle and re-centres when released.
//   • Wheels wired to the seat and sitting on the seat's own body still steer
//     directly, so a build with no bearings drives as before. A wheel on a
//     bearing's sub-body is left alone: the bearing already turns it.
using System.Collections.Generic;
using FishNet.Object;
using UnityEngine;

public class DriverSeatBlock : VehiclePart
{
    [Header("Seat")]
    public Vector3 sitOffset = new(0f, 0.4f, 0f);
    public Vector3 exitOffset = new(1.2f, 1.2f, 0f);

    [Header("Steering")]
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
        (other is EngineBlock || other is BearingBlock || other is WheelBlock);

    // ── Called by VehicleManager on every machine ─────────────────────────────

    public void SetOccupant(NetworkObject player)
    {
        Occupant = player;

        if (player != null && player.IsOwner &&
            player.TryGetComponent(out PlayerController pc))
            pc.EnterSeat(this);
    }

    public void ClearOccupant()
    {
        NetworkObject player = Occupant;
        Occupant = null;

        if (player != null && player.IsOwner &&
            player.TryGetComponent(out PlayerController pc))
            pc.ExitSeat(GetExitPosition());
    }

    /// <summary>Server: store the occupant's latest input.</summary>
    public void SetDriveInput(Vector2 input, bool brake)
    {
        driveInput = Vector2.ClampMagnitude(input, 1.5f);
        brakeInput = brake;
    }

    // ── Server simulation ─────────────────────────────────────────────────────

    void FixedUpdate()
    {
        if (!IsServer) return;

        float throttle = IsOccupied ? driveInput.y : 0f;
        float steer = IsOccupied ? driveInput.x : 0f;
        bool brake = IsOccupied && brakeInput;

        Rigidbody rb = BodyRb;
        var steerableWheels = new List<WheelBlock>();

        // Engines wired to this seat provide power; collect their wheels.
        foreach (var engine in GetConnected<EngineBlock>(throughBearings: true))
        {
            if (engine == null || engine.Body != Body) continue;
            foreach (var w in engine.Drive(throttle, Time.fixedDeltaTime))
                if (!steerableWheels.Contains(w)) steerableWheels.Add(w);
        }

        // Wheels wired straight to the seat (or via a bearing) steer too.
        foreach (var w in GetConnected<WheelBlock>(throughBearings: true))
            if (!steerableWheels.Contains(w)) steerableWheels.Add(w);

        // A/D turns the bearings wired to this seat. Kept up even when empty
        // (steer is 0 then) so a parked vehicle holds its wheels straight
        // instead of letting the whole steering assembly swing loose.
        foreach (var bearing in GetConnected<BearingBlock>())
            if (bearing != null && bearing.Body == Body)
                bearing.SetSteer(steer);

        if (rb == null) return;

        Vector3 com = rb.worldCenterOfMass;
        Vector3 fwd = transform.forward;

        foreach (var wheel in steerableWheels)
        {
            if (wheel == null) continue;

            wheel.SetBrake(brake);

            // A wheel on another body hangs off a bearing — that bearing already
            // turns it, so don't steer it a second time.
            if (wheel.Body != Body)
            {
                wheel.SetSteer(0f);
                continue;
            }

            // front wheels (ahead of center of mass along seat forward) steer
            float ahead = Vector3.Dot(wheel.transform.position - com, fwd);
            wheel.SetSteer(ahead > 0.15f ? steer * maxSteerAngle : 0f);
        }
    }

    // Seat removed while someone sits in it → kick them out (server tells everyone).
    public override void OnRemoved()
    {
        if (IsServer && IsOccupied && VehicleManager.Instance != null)
            VehicleManager.Instance.ServerForceExit(this);

        base.OnRemoved();
    }
}
