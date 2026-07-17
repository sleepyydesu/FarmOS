// Scripts/Vehicle/EngineBlock.cs
//
// Converts fuel into drive force on connected wheels.
//
// Full chain (Scrap Mechanic style):
//   seat ──connect── engine ──connect── wheels (directly or via bearings)
//                       └────connect── fuel container(s)
//
// The DriverSeatBlock calls Drive() every server FixedUpdate with the
// occupant's throttle. No connected fuel with fuel in it → no power.
using System.Collections.Generic;
using UnityEngine;

public class EngineBlock : VehiclePart
{
    [Header("Engine")]
    [Tooltip("Total drive force (N) split across all driven wheels at full throttle.")]
    [Min(0f)] public float enginePower = 9000f;
    [Tooltip("Vehicle speed (m/s) at which power fades to zero.")]
    [Min(1f)] public float maxSpeed = 18f;
    [Tooltip("Fuel units consumed per second at full throttle.")]
    [Min(0f)] public float fuelPerSecond = 0.6f;

    [Header("Settings (F-menu)")]
    [Tooltip("Gear/power level 1..5 set by the player. 3 = 100% power.")]
    [Range(1, 5)] public int powerLevel = 3;

    public bool HasFuel { get; private set; }

    public const int MinPowerLevel = 1;
    public const int MaxPowerLevel = 5;

    /// <summary>Power multiplier from the player-chosen level (1 → ~33%, 3 → 100%, 5 → ~167%).</summary>
    public float PowerMultiplier => powerLevel / 3f;

    /// <summary>Applied on the server via VehicleManager, mirrored to clients for UI.</summary>
    public void SetPowerLevel(int level) =>
        powerLevel = Mathf.Clamp(level, MinPowerLevel, MaxPowerLevel);

    public override bool CanConnectTo(VehiclePart other) =>
        base.CanConnectTo(other) &&
        (other is WheelBlock || other is BearingBlock ||
         other is FuelContainerBlock || other is DriverSeatBlock);

    /// <summary>All wheels this engine powers (direct connections + through bearings).</summary>
    public List<WheelBlock> GetDrivenWheels() => GetConnected<WheelBlock>(throughBearings: true);

    /// <summary>
    /// Server only. Applies throttle for this tick. Returns the wheels it drove
    /// so the seat can also steer them.
    /// </summary>
    public List<WheelBlock> Drive(float throttle, float dt)
    {
        List<WheelBlock> wheels = GetDrivenWheels();
        List<BearingBlock> bearings = GetConnected<BearingBlock>();
        if (wheels.Count == 0 && bearings.Count == 0) return wheels;

        Rigidbody rb = BodyRb;
        bool bodyCanDrive = rb != null && !rb.isKinematic;

        throttle = Mathf.Clamp(throttle, -1f, 1f);

        // ── Fuel ──────────────────────────────────────────────────────────────
        float wanted = Mathf.Abs(throttle) * fuelPerSecond * dt;
        HasFuel = wanted <= 0f || ConsumeFuel(wanted);
        if (!HasFuel) throttle = 0f;

        // ── Wheels: power fade toward max speed ───────────────────────────────
        if (bodyCanDrive && wheels.Count > 0)
        {
            float speed = rb.linearVelocity.magnitude;
            float topSpeed = maxSpeed * Mathf.Lerp(0.6f, 1.3f, (powerLevel - 1) / 4f);
            float fade = Mathf.Clamp01(1f - speed / topSpeed);
            float forcePerWheel = throttle * enginePower * PowerMultiplier * fade / wheels.Count;

            foreach (var w in wheels)
                if (w != null) w.SetDrive(forcePerWheel);
        }

        // ── Bearings: spin their hinge motors ─────────────────────────────────
        foreach (var b in bearings)
            if (b != null) b.SetMotor(throttle * PowerMultiplier);

        return wheels;
    }

    bool ConsumeFuel(float amount)
    {
        List<FuelContainerBlock> tanks = GetConnected<FuelContainerBlock>();
        float remaining = amount;

        foreach (var tank in tanks)
        {
            if (tank == null) continue;
            remaining -= tank.TakeFuel(remaining);
            if (remaining <= 0.0001f) return true;
        }

        // partial fuel still counts as running until fully dry
        return remaining < amount - 0.0001f;
    }
}
