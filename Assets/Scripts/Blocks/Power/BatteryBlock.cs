// Scripts/Blocks/Power/BatteryBlock.cs
//
// The Battery: the middle of a power network. Power sources wire to it and to
// nothing else; machines wire to it (or to each other). Power goes straight
// through to the machines, and what they don't need, all of it, charges cells.
// When the sources can't keep up, the charged cells make up the rest.
//
// Holds 100 cells: five columns of 20 that charge at the same time, and a slot
// for the empties that wait (CellStore). F opens it (BatteryPanel).
//
// Picking it up puts its cells in your inventory; what doesn't fit, and
// everything in one that a bot smashes, drops on the ground.
//
// Until 2026-12-23 this was BatteryBoxBlock ("Battery Box"); the prefab, model
// and item asset still have that name, because saves refer to it.
using System.Collections.Generic;
using FishNet.Object;
using UnityEngine;

public class BatteryBlock : PowerBlock, ISupplyHolder
{
    public const int Columns = 5;

    private CellStore cells;
    public CellStore Cells => cells ??= MakeCells();

    private CellStore MakeCells()
    {
        var c = new CellStore(Columns, emptiesFirst: true, takesEmpties: true);
        c.Changed += () => StorageManager.Instance?.ServerNotifyChanged(GetComponent<NetworkObject>());
        return c;
    }

    public void TakeSupplies(List<(ItemDefinition item, int count)> into) => Cells.TakeAll(into);

    public override bool CanConnectTo(VehiclePart other) =>
        other != null && other != this && (other is IPowerNode || other is ElectricEngineBlock);

    protected override Color LampColor =>
        Power.watts < -0.5f ? Green : Power.watts > 0.5f ? Amber : Power.level > 0.001f ? new Color(0.2f, 0.6f, 1f) : Red;
}
