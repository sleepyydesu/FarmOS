# Vehicle System (placeholder pass)

## Setup (in the Unity editor — re-run after updates)
1. Let scripts compile, then run **FarmOS ▸ Vehicles ▸ Setup Vehicle System**.
   Creates placeholder prefabs (`Assets/Prefabs/Vehicle`), items + registry entries, and adds `VehicleManager` / `VehicleToolController` / `PartMenuUI` to the GameWorld scene. Safe to re-run — it updates existing assets in place.
2. The setup runs **Tools ▸ Fish-Networking ▸ Utility ▸ Refresh Default Prefabs** automatically (needed so new NetworkObject prefabs get valid AssetPathHashes — otherwise NetworkManager.Awake errors with "AssetPathHash is not set"). If you ever see that error, run it manually.
3. Optional: add a **LiftOperations** action to `GameInputActions.inputactions` (1D axis, positive = Up Arrow, negative = Down Arrow) for lift height. Until then the arrow keys work as a built-in fallback.

## Keys
- **G** — debug: get all items (one of each tool, stacks of everything else)
- **X / C** — camera distance: X pushes the camera back into third person, C pulls it in (past the closest distance it snaps to first person). The existing camera-toggle key still works.
- **F** — interact: sit in a driver seat (F again exits), open engine settings, open fuel container, freeze/release a lift's creation
- **R / Shift+R** — with a vehicle part selected: rotate the part; with a normal block: cycle the drag plane (as before)
- **Up/Down arrows** (or LiftOperations) — raise/lower the lift you're aiming at (or the nearest one); hold to repeat
- **LMB** — place / use tool; **RMB** — remove / clear wiring
- **Hold RMB on a lift** — picks the lift up (0.5 s), whatever you're holding

## How to build a car (Scrap Mechanic flow)
1. **Lift tool** (hotbar): click the ground → places a lift. **You only ever have one lift** — placing a new one releases and despawns your previous one. Build blocks straight onto the platform: they snap to the *lift's own* grid, so the first block sits flush on the surface at any lift height and never has to line up with the world grid. Everything on the lift is frozen solid — bearings don't spin, suspensions don't sag. Press **E** on the lift to freeze/unfreeze; **R / Shift+R** while aiming at it raises/lowers (the creation rides along); click it again with the tool — or hold right-click on it — to pick it up. Clicking an existing creation places a lift under it and grabs it.
2. Place **Driver Seat**, **Engine**, **Fuel Container**, **Wheels** (and optionally **Bearings** / **Suspensions**) on the creation. Parts place one per click and rotate with **R**; bearings and suspensions auto-orient onto the face you aim at. **F** on an engine opens its power-level menu (1–5); **F** on a fuel container shows fuel and a refill button.
3. **Connector tool**: holding it draws EVERY connection point in range as a marker on top of the world, plus every wire between them — so a bearing hidden inside a seam is still visible and clickable. Parts are picked by whichever marker is nearest your crosshair (relative to how big it looks), not by a raycast, which is what makes buried parts reachable. The pending wire turns red if the pair is too far apart to connect. Click part A, then part B to wire them. Full chain required to drive:
   - seat → engine
   - engine → wheels (directly, or engine → bearing → wheel)
   - engine → fuel container (starts full; no fuel = no power)
   - **seat → bearing** makes that bearing a STEERING bearing: A/D turns it to an angle and it re-centres when you let go
   - **engine → bearing** (and no seat on it) makes it a SPINNING bearing: W/S turns whatever is on the disc, tyres included, all the way round
   - wheels wired to the seat steer directly, unless they sit on a bearing's sub-body (then the bearing turns them and they're left alone)
   Clicking a wired pair again disconnects; right-click clears a part's wiring.
4. Release the lift, press **E** on the seat: **W/S** is throttle to the engines, **A/D** turns the bearings wired to the seat (and steers directly-wired wheels ahead of the centre of mass), Space/Sprint brakes, **E** exits.
5. Drive off, then put the creation back on a lift: every bearing/suspension snaps back to the **rest pose it was built in**, so you always resume from the same state you designed.

## Design notes
- **Server-authoritative**: all wiring, seating, drive input, and lift actions go through `VehicleManager` ServerRpcs; vehicle physics runs only on the server. Part prefabs carry server-auth `NetworkTransform`s.
- **Wheels**: raycast spring/damper suspension (no WheelColliders — they break when `ConnectivityChecker` rebuilds bodies). Wheel/bearing colliders are **triggers**: grid placement still works, but the suspension carries the vehicle. Wheels expect local −Y toward the ground.
- **Bearings are ghost blocks**: a bearing takes NO grid cell. It sits on the face between two cells, so the block it's bolted to and the block riding on it are directly adjacent with no gap — same as Scrap Mechanic. `BaseBlock.OccupiesGridCell` is false for them, so cell-occupancy lookups skip them; `ConnectivityChecker.RefreshFlushAttachments` caches which two blocks each bearing sits between, and `SplitsLink` uses that to cut the rigid link across it. A bearing needs a host block to bolt to (it can't be placed on bare terrain or straight onto a lift platform), one per face, and it's removed automatically if its host block is.
- **Part orientation follows the body, not the world**: `GridSnap.GetMountRotation` solves the face alignment in the construct's frame, so a bearing (local +Y out of the face) bolted to a tilted creation stays square with that creation.
- **Wheels** use `GridSnap.GetWheelRotation`, solved in **world** space: the AXLE (local X) follows the face normal and "up" is the body axis perpendicular to it that points most skyward, which is what the suspension raycast needs. On a top/bottom face the axle would be vertical and the wheel could never reach the ground, so it's stood up on a horizontal axle instead. **R** spins it either way. This cannot be decided in the host block's local frame: aiming at a bearing always reports the bearing's own local +Y as the face normal, so a local test reads every bearing as a "top face" and the wheel inherits the bearing's tipped-over rotation — that was the flat-tyre-on-a-bearing bug.
- **Wheels are 1.5 m** across (radius 0.75, rest travel 0.5) so the chassis actually clears the ground. The trigger collider stays inside its 1 m cell; only the tyre visual overhangs.
- **Bearing rings are 1.3 m** across — wider than a block on purpose. A flush mount sandwiched between two blocks would otherwise be completely invisible; the collar shows in the seam, and a big enough tyre or block covers it, which is the intent.
- **Bearings**: they rotate for real. The block on the bearing's **disc side** and everything built off it — **wheels included** — become a separate rigidbody joined by a HingeJoint on the bearing axis. Wire an engine to the bearing and throttle spins the motor; no throttle = free spin. If the spin side loops back and touches the main body's blocks, it can't rotate and stays rigid.
- **Wheels on a bearing** switch physics mode depending on how the bearing is wired (`BearingBlock.IsSpinningChild`, read by `WheelBlock.DrivingBearing`):
  - engine wired, **no** seat → *spinning axle*: the hinge motor turns the wheel and the wheel shuts its own suspension and tyre forces off, so it can't fire ground forces along an axis that is spinning several times a second.
  - seat wired (with or without an engine) → *steering knuckle*: the sub-body physically turns and the wheel keeps its suspension, but stops applying a steer angle of its own — the rotation already is the steering.
- **Hinge control is a velocity servo, never a spring.** Steering used to be a `JointSpring` at 6000 N·m **per degree**; on a sub-body with an inertia well under 1 kg·m² that is thousands of rad/s² for one degree of error, so the solver diverged on the first step. It fired the moment a seat was wired to a bearing, which is why a creation exploded just from sitting down. `ApplySteering` now drives `hinge.motor` at a speed proportional to the angle error, capped at `steerSlewSpeed`.
- **Joint torque scales with the load** (`BearingBlock.TorqueBudget` = `max(motorForce, ChildAssemblyMass × torquePerKg)`). The old flat 60 N·m could not lift more than a couple of blocks, which is why an engine-wired bearing looked like it did nothing.
- **Wheels size their spring from the whole assembly**, not from the rigidbody they happen to sit on (`WheelBlock.SupportedMassShare` walks the joint tree via `MountJointBlock.CollectWholeAssembly`). A wheel on a 2 kg bearing knuckle is really holding up the whole car through the hinge; sizing the spring from the sub-body's mass made those builds sink into the ground.
- **Centre of mass**: `comLowering` is only applied to root bodies that carry both wheels and structure, and is clamped so the COM can never leave the block hull. A flat 0.4 m drop on every body put the COM well below a one-block bearing child and turned it into a pendulum the hinge had to fight.
- **Safety nets on every body**: `maxDepenetrationVelocity` (flush-mounted parts start life touching — without a cap the separation impulse launches the creation), `maxAngularVelocity`, and 24/12 solver iterations on jointed bodies instead of the scene default 6.
- **Wheel ground cast** ignores anything under a `DynamicBody` or a `LiftController` and repairs zero-distance hits (a cast that started overlapping returns a zero normal, which used to poison every tyre force with NaN). The mask still includes `Default`, which is where the lift's base plate lives — that was a wheel pushing off the machine it was bolted to.
- **Suspension part** (Scrap Mechanic style): the block on its **piston side** becomes a separate rigidbody on a ConfigurableJoint that only slides along the piston axis, with a tunable spring (stiffness/damping/travel on the prefab). Both bearings and suspensions share the `MountJointBlock` split/joint machinery.
- **Lift holds**, `LiftController`: a hold covers the *whole assembly* — the anchor body plus every body reachable through bearings/suspensions — not just the body you clicked. Each held block's pose is remembered relative to the platform surface, so the creation survives `ConnectivityChecker` rebuilding its container and rides the platform when you change height. Blocks built on the platform are handed to the lift by `BlockPlacer` (`ServerNoteBuiltOn`) so they can't drop off the moment they turn into a dynamic body.
- **Lift build grid**: `GridSnap.GetPlacementInfo` detects a hit on the platform slab and routes it through `LiftController.BuildCell` — X/Z centred on the lift column, Y measured from the platform surface, rotation fixed to identity. Top-face hits always resolve to the first cell on the surface, so the platform's visual lerp can't shift placement while it's moving.
- **Rest pose**: `MountJointBlock` records how its child sat the first time the joint formed. On lift capture the whole child body is moved rigidly back to that pose (outward from the anchor), then the joints are destroyed while held and rebuilt at rest on release — a joint created at a rotated pose would otherwise bake that pose into its anchors.
- **One lift per player**: `LiftController.OwnerPlayer` is set on placement; `VehicleManager.ServerRemoveLiftsOwnedBy` releases and despawns the player's previous lift first.
- **Engine settings**: power level 1–5 (F-menu), scales force and top speed; fuel refill is free for now (later: consume fuel items).
- **Spawn fix**: `PlayerController` now waits for `WorldGenerator.IsComplete`, then snaps the owner onto `TerrainManager.SampleHeight` before enabling movement.

## Known gaps (future work)
- Plain block prefabs (e.g. Wood Block) have no `NetworkTransform`, so moving vehicles made of them won't sync to *remote* clients yet (host play is fine). Add NetworkTransforms or a compound-body sync later.
- Seat occupancy/wiring isn't buffered for late joiners.
- Bearing disc visual only spins on the server/host.
- Fuel containers can't be refilled in-game; inventory isn't consumed on block placement (existing TODO in BlockPlacer).
