# Vehicle System (placeholder pass)

## Setup (in the Unity editor — re-run after updates)
1. Let scripts compile, then run **FarmOS ▸ Vehicles ▸ Setup Vehicle System**.
   Creates placeholder prefabs (`Assets/Prefabs/Vehicle`), items + registry entries, and adds `VehicleManager` / `VehicleToolController` / `PartMenuUI` to the GameWorld scene. Safe to re-run — it updates existing assets in place.
2. The setup runs **Tools ▸ Fish-Networking ▸ Utility ▸ Refresh Default Prefabs** automatically (needed so new NetworkObject prefabs get valid AssetPathHashes — otherwise NetworkManager.Awake errors with "AssetPathHash is not set"). If you ever see that error, run it manually.
3. Optional: add a **LiftOperations** action to `GameInputActions.inputactions` (1D axis, positive = Up Arrow, negative = Down Arrow) for lift height. Until then the arrow keys work as a built-in fallback.

## Keys
- **G** — debug: get all items (one of each tool, stacks of everything else)
- **F** — interact: sit in a driver seat (F again exits), open engine settings, open fuel container, freeze/release a lift's creation
- **R / Shift+R** — with a vehicle part selected: rotate the part; with a normal block: cycle the drag plane (as before)
- **Up/Down arrows** (or LiftOperations) — raise/lower the lift you're aiming at (or the nearest one); hold to repeat
- **LMB** — place / use tool; **RMB** — remove / clear wiring

## How to build a car (Scrap Mechanic flow)
1. **Lift tool** (hotbar): click the ground → places a lift. Build blocks on its platform — the creation becomes a dynamic body. Press **E** on the lift to freeze/unfreeze it; **R / Shift+R** while aiming at it raises/lowers; click it again with the tool to pick it up. Clicking an existing creation places a lift under it and grabs it.
2. Place **Driver Seat**, **Engine**, **Fuel Container**, **Wheels** (and optionally **Bearings** / **Suspensions**) on the creation. Parts place one per click and rotate with **R**; bearings and suspensions auto-orient onto the face you aim at. **F** on an engine opens its power-level menu (1–5); **F** on a fuel container shows fuel and a refill button.
3. **Connector tool**: click part A, then part B to wire them. Full chain required to drive:
   - seat → engine
   - engine → wheels (directly, or engine → bearing → wheel)
   - engine → fuel container (starts full; no fuel = no power)
   - wheels wired to the seat (or seat → bearing → wheel) steer too
   Clicking a wired pair again disconnects; right-click clears a part's wiring.
4. Release the lift, press **E** on the seat: WASD drives (wheels ahead of the center of mass steer), Space/Sprint brakes, **E** exits.

## Design notes
- **Server-authoritative**: all wiring, seating, drive input, and lift actions go through `VehicleManager` ServerRpcs; vehicle physics runs only on the server. Part prefabs carry server-auth `NetworkTransform`s.
- **Wheels**: raycast spring/damper suspension (no WheelColliders — they break when `ConnectivityChecker` rebuilds bodies). Wheel/bearing colliders are **triggers**: grid placement still works, but the suspension carries the vehicle. Wheels expect local −Y toward the ground.
- **Bearings**: they rotate for real. The block on the bearing's **disc side** and everything built off it become a separate rigidbody joined by a HingeJoint on the bearing axis. Wire an engine to the bearing and throttle spins the motor; no throttle = free spin. **Exception:** wheels mounted on a bearing stay rigid — they have their own suspension/drive physics (wire the wheel to the engine as usual). If the spin side loops back and touches the main body's blocks, it can't rotate and stays rigid.
- **Suspension part** (Scrap Mechanic style): the block on its **piston side** becomes a separate rigidbody on a ConfigurableJoint that only slides along the piston axis, with a tunable spring (stiffness/damping/travel on the prefab). Both bearings and suspensions share the `MountJointBlock` split/joint machinery.
- **Engine settings**: power level 1–5 (F-menu), scales force and top speed; fuel refill is free for now (later: consume fuel items).
- **Spawn fix**: `PlayerController` now waits for `WorldGenerator.IsComplete`, then snaps the owner onto `TerrainManager.SampleHeight` before enabling movement.

## Known gaps (future work)
- Plain block prefabs (e.g. Wood Block) have no `NetworkTransform`, so moving vehicles made of them won't sync to *remote* clients yet (host play is fine). Add NetworkTransforms or a compound-body sync later.
- Seat occupancy/wiring isn't buffered for late joiners.
- No steering via bearing angle yet (wheels steer directly); bearing disc visual only spins on the server/host.
- Fuel containers can't be refilled in-game; inventory isn't consumed on block placement (existing TODO in BlockPlacer).
