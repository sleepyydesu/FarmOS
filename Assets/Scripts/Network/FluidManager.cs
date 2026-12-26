// Scripts/Network/FluidManager.cs
//
// Server-authoritative gateway for the fluid system, mirroring VehicleManager's
// pattern exactly: clients call ServerRpcs, the server validates and applies,
// then replicates to everyone.
//
// ONLY CONTENTS TRAVEL. A merged tank's SHAPE is never sent: every peer runs
// MultiblockResolver over a cell map it already has and arrives at the same box
// with the same controller. So a 3x3x8 tank syncs as one fluid id, one total
// and one flag — the same payload as a 1x1x1 one.
//
// Lives on the same scene object as VehicleManager (the setup menu adds it).
using FishNet.Connection;
using FishNet.Object;
using UnityEngine;

public class FluidManager : NetworkBehaviour
{
    public static FluidManager Instance { get; private set; }

    [Header("Debug / placeholder")]
    [Tooltip("Fluid handed out by the F-menu's Fill button until fluids have to be earned.")]
    public FluidDefinition debugFillFluid;

    private void Awake() => Instance = this;

    // ══════════════════════════════════════════════════════════════════════════
    //  Tank contents
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>Server-side: push a tank's contents to every client.</summary>
    [Server]
    public void ServerBroadcastTank(FluidTankGroup group)
    {
        if (group == null) return;
        if (group.Controller is not FluidTankBlock ctrl) return;
        if (!TryGetNob(ctrl, out var nob)) return;

        ObserversSetTank(nob, FluidRegistry.IdOf(group.Fluid), group.Amount, group.GlassCovered);
    }

    [ObserversRpc(ExcludeServer = true)]
    private void ObserversSetTank(NetworkObject tankNob, string fluidId, float amount, bool glass)
    {
        if (tankNob == null || !tankNob.TryGetComponent(out FluidTankBlock block)) return;

        // Resolve through the BLOCK's group, not by assuming this block is the
        // client's controller — if a rebuild is one frame behind, applying to
        // the group the block is actually in is still correct.
        FluidTankGroup g = block.Tank;
        if (g == null) return;

        g.ApplyClientSnapshot(FluidRegistry.Resolve(fluidId), amount, glass);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Glass cover  (crouch + interact on a tank)
    // ══════════════════════════════════════════════════════════════════════════

    public void RequestToggleGlass(FluidTankBlock tank)
    {
        if (TryGetNob(tank, out var nob)) RpcRequestToggleGlass(nob);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcRequestToggleGlass(NetworkObject tankNob, NetworkConnection conn = null)
    {
        if (tankNob == null || !tankNob.TryGetComponent(out FluidTankBlock tank)) return;

        FluidTankGroup g = tank.Tank;
        if (g == null) return;

        g.GlassCovered = !g.GlassCovered;
        if (g.Controller is FluidTankBlock c) c.RefreshShell();

        ServerBroadcastTank(g);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Fill / drain  (placeholder — free fluid, like the old free refuel)
    // ══════════════════════════════════════════════════════════════════════════

    public void RequestFill(VehiclePart tankOrPort, FluidDefinition fluid)
    {
        if (TryGetNob(tankOrPort, out var nob))
            RpcRequestFill(nob, FluidRegistry.IdOf(fluid));
    }

    public void RequestDrain(VehiclePart tankOrPort)
    {
        if (TryGetNob(tankOrPort, out var nob)) RpcRequestDrain(nob);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcRequestFill(NetworkObject nob, string fluidId, NetworkConnection conn = null)
    {
        FluidTankGroup g = ResolveGroup(nob);
        if (g == null) return;

        FluidDefinition fluid = FluidRegistry.Resolve(fluidId);
        if (fluid == null) fluid = debugFillFluid;
        if (fluid == null) return;

        // A tank holding something else has to be emptied first — silently
        // swapping the contents would make a player think fluids are fungible.
        if (!g.Accepts(fluid)) return;

        g.Insert(fluid, g.Capacity, simulate: false);
        ServerBroadcastTank(g);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcRequestDrain(NetworkObject nob, NetworkConnection conn = null)
    {
        FluidTankGroup g = ResolveGroup(nob);
        if (g == null) return;

        g.Clear();
        ServerBroadcastTank(g);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Fuel canister
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>Client: pour the canister in the hotbar slot into a tank (any block of it) or an engine.</summary>
    public void RequestPourCanister(VehiclePart target, int hotbar)
    {
        if (TryGetNob(target, out var nob)) RpcPourCanister(nob, hotbar);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcPourCanister(NetworkObject nob, int hotbar, NetworkConnection conn = null)
    {
        PlayerInventory inv = CombatLayers.PlayerComponent<PlayerInventory>(conn);
        if (inv == null || nob == null || hotbar < 0 || hotbar >= PlayerInventory.HotbarSlots) return;
        ItemDefinition can = inv.GetSlot(hotbar)?.item;
        if (can == null || can.toolBehaviour != ToolBehaviour.FuelCanister || can.containsFluid == null) return;
        if (Vector3.Distance(inv.transform.position, nob.transform.position) > 9f) return;

        bool free = CreativeMode.Instance != null && CreativeMode.Instance.IsCreative(conn);
        FluidDefinition fluid = can.containsFluid;
        float amount = can.fluidAmount;
        string message;

        if (nob.TryGetComponent(out EngineBlock engine))
        {
            if (!engine.BurnsFluid) message = "An electric engine runs on charged cells. Press F on it to put some in";
            else if (!fluid.isFuel) message = $"An engine can't burn {fluid.fluidName}";
            // Its own tank holds one canister. Unless that is nearly dry, keep the canister as a spare.
            else if (engine.internalFuelCapacity - engine.internalFuel < fluid.EnergyIn(amount) * 0.9f)
            {
                if (engine.Cans.Add(can, 1) > 0) message = $"The engine is full: it holds {CanisterStore.Max} canisters";
                else
                {
                    if (!free) inv.ServerConsume(hotbar, 1);
                    message = $"Put a canister in the engine ({engine.Cans.Count} of {CanisterStore.Max})";
                }
            }
            else
            {
                engine.AddInternalFuel(fluid.EnergyIn(amount));
                if (!free) inv.ServerConsume(hotbar, 1);
                VehicleManager.Instance?.ServerBroadcastEngineFuel(engine);
                message = $"Poured {amount:0} L of {fluid.fluidName} into the engine";
            }
        }
        else if (nob.TryGetComponent(out DieselGeneratorBlock generator))
        {
            if (!fluid.isFuel) message = $"A generator can't burn {fluid.fluidName}";
            else if (generator.fuelCapacity - generator.fuel < 0.5f) message = "The generator's tank is full";
            else
            {
                generator.AddFuel(fluid.EnergyIn(amount));
                if (!free) inv.ServerConsume(hotbar, 1);
                message = $"Poured {amount:0} L of {fluid.fluidName} into the generator";
            }
        }
        else
        {
            FluidTankGroup g = ResolveGroup(nob);
            if (g == null) return;

            // One fluid per tank: it has to be empty or already hold this.
            if (!g.Accepts(fluid))
                message = $"This tank holds {g.Fluid.fluidName}. A tank holds one fluid at a time: drain it first";
            else
            {
                float put = g.Insert(fluid, amount, simulate: false);
                if (put < 0.05f) message = "That tank is full";
                else
                {
                    if (!free) inv.ServerConsume(hotbar, 1);
                    ServerBroadcastTank(g);
                    message = $"Poured {put:0} L of {fluid.fluidName}" + (put < amount - 0.05f ? ". The tank is full now" : "");
                }
            }
        }
        TargetPourResult(conn, message);
    }

    [TargetRpc]
    private void TargetPourResult(NetworkConnection conn, string message) => CombatHUD.Toast(message);

    private static FluidTankGroup ResolveGroup(NetworkObject nob)
    {
        if (nob == null) return null;
        if (nob.TryGetComponent(out FluidTankBlock tank)) return tank.Tank;
        if (nob.TryGetComponent(out FluidPortBlock port)) return port.ServedTank;
        return null;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Port mode / pump switch
    // ══════════════════════════════════════════════════════════════════════════

    public void RequestSetPortMode(FluidPortBlock port, FluidPortBlock.PortMode mode)
    {
        if (TryGetNob(port, out var nob)) RpcRequestSetPortMode(nob, (int)mode);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcRequestSetPortMode(NetworkObject nob, int mode, NetworkConnection conn = null)
    {
        if (nob == null || !nob.TryGetComponent(out FluidPortBlock port)) return;
        port.mode = (FluidPortBlock.PortMode)mode;
        ObserversSetPortMode(nob, mode);
    }

    [ObserversRpc(ExcludeServer = true)]
    private void ObserversSetPortMode(NetworkObject nob, int mode)
    {
        if (nob != null && nob.TryGetComponent(out FluidPortBlock port))
            port.mode = (FluidPortBlock.PortMode)mode;
    }

    public void RequestSetPumpRunning(FluidPumpBlock pump, bool running)
    {
        if (TryGetNob(pump, out var nob)) RpcRequestSetPumpRunning(nob, running);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcRequestSetPumpRunning(NetworkObject nob, bool running,
                                          NetworkConnection conn = null)
    {
        if (nob == null || !nob.TryGetComponent(out FluidPumpBlock pump)) return;
        pump.running = running;
        ObserversSetPumpRunning(nob, running);
    }

    [ObserversRpc(ExcludeServer = true)]
    private void ObserversSetPumpRunning(NetworkObject nob, bool running)
    {
        if (nob != null && nob.TryGetComponent(out FluidPumpBlock pump))
            pump.running = running;
    }

    // ══════════════════════════════════════════════════════════════════════════

    private static bool TryGetNob(Component c, out NetworkObject nob)
    {
        nob = c != null ? c.GetComponent<NetworkObject>() : null;
        if (nob == null && c != null) nob = c.GetComponentInParent<NetworkObject>();
        return nob != null;
    }
}
