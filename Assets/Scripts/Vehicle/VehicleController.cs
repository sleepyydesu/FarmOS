// Scripts/Vehicle/VehicleController.cs
//
// (Deprecated stub — safe to delete.)
//
// The vehicle system was implemented across dedicated classes instead:
//   VehiclePart          – base class + connection graph (connector tool wiring)
//   DriverSeatBlock      – occupancy, drive input, steering orchestration
//   EngineBlock          – fuel consumption → wheel drive force
//   FuelContainerBlock   – fuel storage
//   BearingBlock         – rigid pass-through mount (placeholder, no rotation yet)
//   WheelBlock           – raycast spring/damper suspension + drive + grip
//   VehicleManager       – server-authoritative RPC gateway (scene object)
//   LiftController       – build lift that freezes dynamic creations
//   VehicleToolController– client-side Connector & Lift tool handling
