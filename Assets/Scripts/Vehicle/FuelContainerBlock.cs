// Scripts/Vehicle/FuelContainerBlock.cs — RETIRED
//
// The fuel container was replaced by the fluid system. Its job is now done by
// FluidTankBlock: one storage block for every fluid, which merges with its
// neighbours into a bigger tank, and which an engine wires to and drinks from.
//
// What moved where:
//   capacity / fuel          → FluidTankBlock.capacityPerBlock, summed per group
//   TakeFuel / AddFuel       → FluidTankGroup.Extract / Insert (IFluidContainer)
//   the fuel display sync    → FluidManager.ServerBroadcastTank
//   "engines only"           → FluidTankBlock.CanConnectTo
//
// This file is kept only so its .meta (and therefore its GUID) stays valid
// while the old FuelContainer prefab is cleaned up by
// FarmOS ▸ Fluids ▸ Setup Fluid System. Once that has run, delete it.
