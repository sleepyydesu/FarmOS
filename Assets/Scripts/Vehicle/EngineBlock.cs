// Scripts/Vehicle/EngineBlock.cs
//
// Converts fuel into spin on connected BEARINGS.
//
// Full chain (Scrap Mechanic style):
//   seat --connect-- engine --connect-- bearing(s) --(wheel on the disc)
//                       \---connect-- fuel container(s)   [optional]
//   seat --connect-- steering bearing(s)                 [A/D]
//
// Engines never wire to wheels. A bearing with a wheel on it is a DRIVE AXLE:
// the engine sizes its torque from the whole creation's mass and its speed
// from the engine's top speed, and tells each axle which way to spin so W
// always means "the way the seat faces" (see BearingBlock.DriveSign). A
// bearing with anything else on it just spins.
//
// TWO WAYS AN ENGINE RUNS
//   * DRIVEN - a driver seat is wired to it. The seat calls Drive() every
//     server FixedUpdate with the occupant's throttle. The seat is then the
//     only authority: an empty seat means throttle 0, which is how you stop a
//     machine without deleting anything.
//   * FREE-RUNNING - no seat is wired anywhere on the engine. It runs itself at
//     full throttle for as long as it has fuel, turning any bearings wired to
//     it. This is the windmill / conveyor / spinning-contraption case: you
//     should not need a chair bolted to a machine that has nowhere to sit.
//     Free-run deliberately does NOT push wheels - an unattended vehicle
//     driving itself off a cliff is not a feature.
//
// POWER LEVEL 0 = OFF.
//
// SWITCHES AND BUTTONS: wire one (or more) to the engine and it only runs while
// one of them is on - free-running or driven by a seat alike. That is how a
// sawblade on a car gets its own on/off key in the seat's bar.
//
// FUEL: the engine has a small tank of its own, so a simple build needs no fluid
// tank at all. Connected FLUID TANKS are the reserve and top the engine up as it
// burns - the onboard tank is deliberately small so a machine that has to run
// for a while still wants a tank.
//
// A slot holds up to 20 spare FUEL CANISTERS (F, then FUEL CANS). They are used
// when no wired tank has fuel.
//
// The onboard tank is measured in ENERGY, not litres, and a fluid tank is
// measured in litres. FluidDefinition.energyPerUnit converts between them, which
// is what lets one engine burn crude, diesel and anything added later at
// honestly different rates - a weak fuel is simply drunk faster, with no fuel
// type ever named in this file.
using System.Collections.Generic;
using UnityEngine;

public class EngineBlock : VehiclePart, ISupplyHolder
{
    private CanisterStore cans;
    /// <summary>Spare Fuel Canisters: the next one is opened when the onboard tank runs dry.</summary>
    public CanisterStore Cans => cans ??= MakeCans();

    private CanisterStore MakeCans()
    {
        var c = new CanisterStore();
        c.Changed += () => StorageManager.Instance?.ServerNotifyChanged(GetComponent<FishNet.Object.NetworkObject>());
        return c;
    }

    /// <summary>What the engine's window shows: canisters here, cells in an electric engine.</summary>
    public virtual IItemContainer Supplies => Cans;

    public virtual void TakeSupplies(List<(ItemDefinition item, int count)> into)
    {
        ItemStack s = Cans.GetSlot(0);
        if (s == null) return;
        into.Add((s.item, s.amount));
        Cans.SetSlot(0, null);
    }

    [Header("Engine")]
    [Tooltip("Total drive force (N) split across all driven axles at full throttle. Acts as a CAP - actual force scales with vehicle mass (see targetAccel).")]
    [Min(0f)] public float enginePower = 9000f;
    [Tooltip("Acceleration (m/s^2) the engine aims for at power level 3. Scales with the vehicle's mass so light and heavy builds both drive sanely.")]
    [Min(0.5f)] public float targetAccel = 9f;
    [Tooltip("Vehicle speed (m/s) at which power fades to zero.")]
    [Min(1f)] public float maxSpeed = 18f;
    [Tooltip("Fuel units consumed per second at full throttle.")]
    [Min(0f)] public float fuelPerSecond = 0.6f;

    [Header("Onboard fuel tank")]
    [Tooltip("The engine's own small tank. Enough to run a machine without a fuel container bolted to it, not enough to make containers pointless.")]
    [Min(0f)] public float internalFuelCapacity = 20f;
    [Tooltip("Current onboard fuel. Starts full.")]
    [Min(0f)] public float internalFuel = 20f;

    [Header("Settings (F-menu)")]
    [Tooltip("Gear/power level 0..5 set by the player. 0 = OFF, 3 = 100% power.")]
    [Range(0, 5)] public int powerLevel = 3;

    [Header("Free-running (no driver seat wired)")]
    [Tooltip("Throttle a seatless engine gives itself. Negative spins bearings the other way.")]
    [Range(-1f, 1f)] public float freeRunThrottle = 1f;

    public bool HasFuel { get; private set; }

    public const int MinPowerLevel = 0;
    public const int MaxPowerLevel = 5;

    /// <summary>Power multiplier from the player-chosen level (0 = off, 3 = 100%, 5 = ~167%).</summary>
    public float PowerMultiplier => powerLevel / 3f;

    /// <summary>Level 0 is the off switch until a real switch block exists.</summary>
    public bool IsOff => powerLevel <= 0;

    public float InternalFuel01 =>
        internalFuelCapacity > 0f ? Mathf.Clamp01(internalFuel / internalFuelCapacity) : 0f;

    /// <summary>Applied on the server via VehicleManager, mirrored to clients for UI.</summary>
    public void SetPowerLevel(int level) =>
        powerLevel = Mathf.Clamp(level, MinPowerLevel, MaxPowerLevel);

    public void AddInternalFuel(float amount) =>
        internalFuel = Mathf.Clamp(internalFuel + amount, 0f, internalFuelCapacity);

    /// <summary>Client-side mirror (via VehicleManager broadcast) for the F-menu.</summary>
    public void SetInternalFuelClient(float value) =>
        internalFuel = Mathf.Clamp(value, 0f, internalFuelCapacity);

    /// <summary>False for engines that don't run on a fluid: no canister, no fluid tank.</summary>
    public virtual bool BurnsFluid => true;

    public override bool CanConnectTo(VehiclePart other) =>
        base.CanConnectTo(other) &&
        (other is BearingBlock || other is FluidTankBlock || other is DriverSeatBlock || other is ControlBlock);

    /// <summary>
    /// True when a driver seat is wired to this engine (directly or through a
    /// bearing). If so the seat is in charge and the engine never free-runs -
    /// an empty seat holds it at zero, which is how you park a machine.
    /// </summary>
    public bool HasDriverSeat
    {
        get
        {
            // Cached: this is read every physics tick and the traversal
            // allocates. Wiring changes are rare, half a second is plenty.
            if (Time.time >= seatCheckExpiry)
            {
                seatCheckExpiry = Time.time + 0.5f;
                hasSeatCached = GetConnected<DriverSeatBlock>(throughBearings: true).Count > 0;
            }
            return hasSeatCached;
        }
    }

    private bool hasSeatCached;
    private float seatCheckExpiry;

    /// <summary>
    /// False while switches/buttons are wired to this engine and none of them
    /// is on. With no controls wired the engine is not gated at all.
    /// </summary>
    public bool ControlsAllow
    {
        get
        {
            bool any = false;
            foreach (VehiclePart c in connections)
            {
                if (c is not ControlBlock ctl) continue;
                if (ctl.IsOn) return true;
                any = true;
            }
            return !any;
        }
    }

    // ==========================================================================
    //  Free-running (server)
    // ==========================================================================

    void FixedUpdate()
    {
        if (!IsServer) return;

        // A seat is wired: it drives this engine from its own FixedUpdate, and
        // it is the sole authority (including when it is empty and asking for 0).
        if (HasDriverSeat) return;

        if (IsOff || !ControlsAllow)
        {
            HasFuel = internalFuel > 0f;
            foreach (var b in GetConnected<BearingBlock>())
                if (b != null && !b.HasWheels) b.SetMotor(0f);
            return;
        }

        // No seat anywhere - run under our own power. Bearings only: a seatless
        // engine spinning wheels would drive the creation away by itself.
        DriveBearings(freeRunThrottle, Time.fixedDeltaTime);
    }

    // ==========================================================================
    //  Driven by a seat (server)
    // ==========================================================================

    /// <summary>
    /// Server only, called by the driver seat every tick. Spins every bearing
    /// wired to this engine: wheel axles as a drive (vehicle-sized torque,
    /// engine top speed, direction chosen per axle), anything else as a
    /// plain spinner. Steering bearings are left to the seat.
    /// </summary>
    public void Drive(float throttle, float dt, bool brake, DriverSeatBlock seat)
    {
        List<BearingBlock> bearings = GetConnected<BearingBlock>();
        if (bearings.Count == 0) return;

        throttle = IsOff || !ControlsAllow ? 0f : Mathf.Clamp(throttle, -1f, 1f);

        // -- Fuel --------------------------------------------------------------
        float wanted = Mathf.Abs(throttle) * fuelPerSecond * dt;
        HasFuel = ConsumeFuel(wanted, dt);
        if (!HasFuel) throttle = 0f;

        int axles = 0;
        foreach (var b in bearings)
            if (b != null && !b.IsSteeringBearing && b.HasWheels) axles++;

        // -- Axles: a force budget for the whole creation, shared out ---------
        // Mass-proportional so a kart and a truck both accelerate sensibly,
        // with enginePower as the hard cap. Rb.mass, not block weight: it is
        // what the wheels actually have to push, mass-ratio floors included.
        float topSpeed = maxSpeed * Mathf.Lerp(0.6f, 1.3f, (powerLevel - 1) / 4f);
        float totalForce = Mathf.Min(targetAccel * PowerMultiplier * CreationMass(),
                                     enginePower * PowerMultiplier);

        Vector3 fwd = seat != null ? seat.transform.forward : transform.forward;
        Vector3 up = seat != null ? seat.transform.up : transform.up;

        foreach (var b in bearings)
        {
            if (b == null || b.IsSteeringBearing) continue;

            if (b.HasWheels)
            {
                float r = b.WheelRadius;
                float spin = topSpeed / r * Mathf.Rad2Deg * (throttle < 0f ? 0.5f : 1f);
                float torque = axles > 0 ? totalForce / axles * r : 0f;
                b.SetDrive(throttle * b.DriveSign(fwd, up), spin, torque, brake);
            }
            else
            {
                b.SetMotor(throttle * PowerMultiplier);
            }
        }
    }

    private float creationMassCache = 1f;
    private float creationMassExpiry;
    private static readonly List<DynamicBody> massScratch = new();

    /// <summary>Total simulated mass (kg) of the creation this engine is part of.</summary>
    float CreationMass()
    {
        if (Time.time < creationMassExpiry) return creationMassCache;
        creationMassExpiry = Time.time + 1f;

        massScratch.Clear();
        MountJointBlock.CollectWholeAssembly(Body, massScratch);

        float total = 0f;
        foreach (var b in massScratch)
            if (b != null && b.Rb != null) total += b.Rb.mass;

        creationMassCache = Mathf.Max(1f, total);
        return creationMassCache;
    }

    /// <summary>Bearings only - the free-running path.</summary>
    void DriveBearings(float throttle, float dt)
    {
        List<BearingBlock> bearings = GetConnected<BearingBlock>();
        if (bearings.Count == 0) { HasFuel = internalFuel > 0f; return; }

        throttle = Mathf.Clamp(throttle, -1f, 1f);

        float wanted = Mathf.Abs(throttle) * fuelPerSecond * dt;
        HasFuel = ConsumeFuel(wanted, dt);
        if (!HasFuel) throttle = 0f;

        // Wheel axles are skipped: a seatless engine driving wheels would send
        // the creation off on its own.
        foreach (var b in bearings)
            if (b != null && !b.HasWheels) b.SetMotor(throttle * PowerMultiplier);
    }

    // ==========================================================================
    //  Fuel
    // ==========================================================================

    /// <summary>
    /// Burns <paramref name="amount"/> ENERGY from the engine's own tank, keeping
    /// that tank topped up from connected fluid tanks as it goes. Returns false
    /// only when there is nothing burnable left anywhere.
    /// </summary>
    protected virtual bool ConsumeFuel(float amount, float dt)
    {
        TopUpFromTanks(dt);

        if (internalFuel < amount && Cans.Count > 0 && !HasAnyTankFuel())
            internalFuel = Mathf.Min(internalFuelCapacity, internalFuel + Cans.OpenOne());

        if (amount <= 0f) return internalFuel > 0f || Cans.Count > 0 || HasAnyTankFuel();

        float burned = Mathf.Min(internalFuel, amount);
        internalFuel -= burned;

        if (burned >= amount - 0.0001f) return true;

        // Onboard tank ran dry mid-tick - pull the remainder straight from the
        // fluid tanks rather than stalling for a frame.
        float remaining = amount - burned;
        remaining -= DrawEnergyFromTanks(remaining);

        // Partial fuel still counts as running until completely dry.
        return remaining < amount - 0.0001f;
    }

    /// <summary>Refills the onboard tank from connected fluid tanks, at a limited rate.</summary>
    void TopUpFromTanks(float dt)
    {
        float room = internalFuelCapacity - internalFuel;
        if (room <= 0.001f) return;

        // Pump at a few times the burn rate so the engine never starves while a
        // tank still has fuel, but the onboard tank is still a real buffer.
        float pump = Mathf.Min(room, fuelPerSecond * 5f * Mathf.Max(dt, 0.0001f));
        internalFuel += DrawEnergyFromTanks(pump);
    }

    /// <summary>
    /// Takes up to <paramref name="energyWanted"/> energy units out of the wired
    /// tanks and returns how much it got. Each tank is asked for the VOLUME that
    /// covers the shortfall at its own fluid's energy density, so a tank of crude
    /// gives up roughly three times the litres a tank of diesel would for the
    /// same work - which is the whole point of refining it.
    /// </summary>
    float DrawEnergyFromTanks(float energyWanted)
    {
        if (energyWanted <= 0.0001f) return 0f;

        float got = 0f;
        foreach (FluidTankGroup tank in FuelTanks())
        {
            float shortfall = energyWanted - got;
            if (shortfall <= 0.0001f) break;

            FluidDefinition f = tank.Fluid;
            if (f == null || !f.isFuel) continue;

            float units = f.UnitsForEnergy(shortfall);
            if (units <= 0.0001f) continue;

            float taken = tank.Extract(f, units, simulate: false);
            got += f.EnergyIn(taken);
        }
        return got;
    }

    bool HasAnyTankFuel()
    {
        foreach (FluidTankGroup tank in FuelTanks())
        {
            FluidDefinition f = tank.Fluid;
            if (f != null && f.isFuel && tank.Amount > 0.0001f) return true;
        }
        return false;
    }

    private readonly List<FluidTankGroup> fuelTankScratch = new();

    /// <summary>
    /// Distinct merged tanks wired to this engine. Deduplicated by GROUP, not by
    /// block: wiring two blocks of the same 3x3x8 tank is an easy mistake and
    /// would otherwise let the engine drink from it twice per tick.
    /// </summary>
    List<FluidTankGroup> FuelTanks()
    {
        fuelTankScratch.Clear();
        foreach (FluidTankBlock block in GetConnected<FluidTankBlock>())
        {
            FluidTankGroup g = block != null ? block.Tank : null;
            if (g == null || fuelTankScratch.Contains(g)) continue;
            fuelTankScratch.Add(g);
        }
        return fuelTankScratch;
    }

    public enum FuelSource { None, Own, Wired }

    /// <summary>Where the engine's energy comes from right now: a wired tank or Battery, its own, or nothing.</summary>
    public virtual FuelSource Source
    {
        get
        {
            foreach (FluidTankGroup tank in FuelTanks())
                if (tank.Fluid != null && tank.Fluid.isFuel && tank.Amount > 0.0001f) return FuelSource.Wired;
            return internalFuel > 0f ? FuelSource.Own : FuelSource.None;
        }
    }

    /// <summary>Name of the fuel currently reaching this engine, for the F-menu.</summary>
    public virtual string CurrentFuelName
    {
        get
        {
            foreach (FluidTankGroup tank in FuelTanks())
            {
                FluidDefinition f = tank.Fluid;
                if (f != null && f.isFuel && tank.Amount > 0.0001f) return f.fluidName;
            }
            return internalFuel > 0f ? "onboard reserve" : "none";
        }
    }

    // -- Server -> client fuel mirror for the F-menu --------------------------
    private float lastBroadcast = float.MinValue;
    private float nextBroadcastTime;

    protected virtual void Update()
    {
        if (!IsServer || VehicleManager.Instance == null) return;
        if (Time.time < nextBroadcastTime) return;
        if (Mathf.Abs(internalFuel - lastBroadcast) < internalFuelCapacity * 0.02f) return;

        nextBroadcastTime = Time.time + 1f;
        lastBroadcast = internalFuel;
        VehicleManager.Instance.ServerBroadcastEngineFuel(this);
    }
}
