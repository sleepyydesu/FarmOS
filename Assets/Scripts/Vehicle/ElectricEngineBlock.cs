// Scripts/Vehicle/ElectricEngineBlock.cs
//
// The diesel engine's twin: same seat, bearings, switches and power levels, but
// it runs on cells. It holds 20 of them, and can be wired to a Battery in the
// same build, which it uses first (like the diesel engine with a fluid tank).
//
// EngineBlock counts fuel; here that count is watt-seconds, so fuelPerSecond is
// simply its watts at full throttle.
using System.Collections.Generic;
using FishNet.Object;
using UnityEngine;

public class ElectricEngineBlock : EngineBlock
{
    private CellStore cells;
    /// <summary>Slot 0: charged cells. Slot 1: the empties that come back, to take out.</summary>
    public CellStore Cells => cells ??= MakeCells();

    private CellStore MakeCells()
    {
        var c = new CellStore(1, emptiesFirst: false, takesEmpties: false);
        c.Changed += () => StorageManager.Instance?.ServerNotifyChanged(GetComponent<NetworkObject>());
        return c;
    }

    public override IItemContainer Supplies => Cells;
    public override void TakeSupplies(List<(ItemDefinition item, int count)> into) => Cells.TakeAll(into);

    private void Awake() => internalFuelCapacity = Cells.Capacity * CellStore.EnergyPerCell;   // the charge bar

    public override bool CanConnectTo(VehiclePart other) =>
        other != null && other != this &&
        (other is BearingBlock || other is BatteryBlock || other is DriverSeatBlock || other is ControlBlock);

    public override bool BurnsFluid => false;

    protected override bool ConsumeFuel(float amount, float dt)
    {
        float left = amount;
        bool batteryHasSome = false;
        foreach (VehiclePart c in connections)
        {
            if (c is not BatteryBlock battery) continue;
            if (left > 0f) left -= battery.Cells.Draw(left);
            batteryHasSome |= battery.Cells.Stored > 0f;
        }
        if (left > 0f) left -= Cells.Draw(left);
        MirrorCharge();
        return amount <= 0f ? batteryHasSome || Cells.Stored > 0f : left < amount - 0.0001f;
    }

    protected override void Update()
    {
        if (IsServer) MirrorCharge();
        base.Update();
    }

    private void MirrorCharge() => internalFuel = Mathf.Min(Cells.Stored, internalFuelCapacity);

    public override FuelSource Source
    {
        get
        {
            foreach (VehiclePart c in connections)
                if (c is BatteryBlock battery && battery.Power.level > 0.0005f) return FuelSource.Wired;
            return internalFuel > 0f ? FuelSource.Own : FuelSource.None;
        }
    }

    public override string CurrentFuelName
    {
        get
        {
            foreach (VehiclePart c in connections)
                if (c is BatteryBlock battery && battery.Power.level > 0.0005f) return "the Battery";
            return internalFuel > 0f ? "its own cells" : "no charged cell";
        }
    }
}
