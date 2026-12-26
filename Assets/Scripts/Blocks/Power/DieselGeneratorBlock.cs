// Scripts/Blocks/Power/DieselGeneratorBlock.cs
//
// Power at any time, for fuel. It only burns what the network takes from it,
// and the network takes from it last: sun and wind first. While it is on it
// also charges cells, so switch it off (F) once enough of them are full.
//
// Fuel works like the engine's: a small tank of its own (pour a Fuel Canister
// in), topped up from any Fluid Tank wired to it.
using System.Collections.Generic;
using UnityEngine;

public class DieselGeneratorBlock : PowerBlock, IPowerSource
{
    [Tooltip("Watts at full load.")]
    [Min(1f)] public float peakWatts = 60f;
    [Tooltip("Its own tank, in fuel energy: 1 L of diesel is 1.")]
    [Min(1f)] public float fuelCapacity = 40f;
    [Tooltip("Watt-seconds made from 1 fuel energy. 300 = a 20 L canister fills five cells.")]
    [Min(1f)] public float wattSecondsPerFuel = 300f;

    /// <summary>Server only; clients see PowerLink.level.</summary>
    [System.NonSerialized] public float fuel;

    public bool Running => Power.on;

    public override bool CanConnectTo(VehiclePart other) =>
        other != null && other != this && (other is BatteryBlock || other is FluidTankBlock);

    public float AvailableWatts
    {
        get
        {
            if (!Running) return 0f;
            TopUp();
            return fuel > 0.001f ? peakWatts : 0f;
        }
    }

    public bool BurnsFuel => true;
    public void Deliver(float watts, float dt) => fuel = Mathf.Max(0f, fuel - watts * dt / wattSecondsPerFuel);
    public float ShownLevel => fuel / fuelCapacity;

    public void AddFuel(float energy) => fuel = Mathf.Clamp(fuel + energy, 0f, fuelCapacity);

    private static readonly List<FluidTankGroup> seen = new();

    private void TopUp()
    {
        // A little at a time, but always more than it can burn.
        float want = Mathf.Min(fuelCapacity - fuel, 0.5f);
        if (want < 0.05f) return;

        seen.Clear();
        foreach (VehiclePart c in connections)
        {
            FluidTankGroup tank = c is FluidTankBlock t ? t.Tank : null;
            if (tank == null || seen.Contains(tank)) continue;   // two blocks of one tank
            seen.Add(tank);

            FluidDefinition f = tank.Fluid;
            if (f == null || !f.isFuel) continue;
            float got = f.EnergyIn(tank.Extract(f, f.UnitsForEnergy(want), simulate: false));
            fuel += got;
            want -= got;
            if (want < 0.001f) return;
        }
    }

    private bool Working => Power.watts > 0.5f;
    protected override float RotorSpeed => Working ? 3f : 0f;
    protected override Color LampColor => !Running ? Red : Working ? Green : Amber;
}
