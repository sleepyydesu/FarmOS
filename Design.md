# FarmOS — Game Design Document
> Final Year Project | Survival & Automation Game with Python Coding Mechanics

---

## Table of Contents
1. [Game Overview](#game-overview)
2. [Core Concept](#core-concept)
3. [Storyline](#storyline)
4. [Gameplay Loop](#gameplay-loop)
5. [Player Tools & Equipment](#player-tools--equipment)
6. [Resource & Mining System](#resource--mining-system)
7. [Coding System](#coding-system)
8. [Network System](#network-system)
9. [Storage System](#storage-system)
10. [Automation Machines](#automation-machines)
11. [Farming System](#farming-system)
12. [Power & Energy System](#power--energy-system)
13. [Base Building & Defense](#base-building--defense)
14. [Enemy System & Bot Mechanics](#enemy-system--bot-mechanics)
15. [Virus & Antivirus System](#virus--antivirus-system)
16. [Progression & Unlocks](#progression--unlocks)
17. [Tech Stack Recommendations](#tech-stack-recommendations)

---

## 1. Game Overview

| Property | Value |
|---|---|
| **Title** | FarmOS |
| **Genre** | Survival / Factory Automation / Educational |
| **Perspective** | Top-down 2D (or isometric) |
| **Core Mechanic** | Python scripting to control in-game machines via a laptop-based network |
| **Target Audience** | CS students, coding beginners, gamers interested in automation |
| **Educational Goal** | Teach Python programming concepts progressively through gameplay |

---

## 2. Core Concept

The player crash-lands (or is stranded) in a hostile procedurally-generated world. Armed with a **laptop** and a **pickaxe**, they must:

- Mine raw resources from the environment
- Build and power a base
- Establish a **local wireless network** from their laptop, connecting machines and storage systems to it
- Write Python scripts to automate machines (drills, conveyors, drones, etc.)
- Manage and scale a storage infrastructure — from simple chests to server-grade data centers
- Defend against an intelligent enemy faction that sends waves of bots to sabotage progress
- Ultimately uncover and neutralize the **Boss Signal** — the source controlling all enemy bots

The unique hook: **you don't click buttons to run machines — you write code, and your laptop is the router.**

---

## 3. Storyline

### Setting
A remote planet/island/facility (theme TBD) rich in rare ores. A mysterious AI entity known as **"The Architect"** has claimed dominion over the region and refuses to allow any outsiders to establish infrastructure or progress technologically.

### Narrative Arc

**Act 1 — Arrival & Survival**
The player arrives with nothing but a damaged laptop and basic tools. They must gather resources, restore their laptop's power, and set up a rudimentary base before nightfall when the first bot patrols begin.

**Act 2 — Building & Automating**
The player discovers The Architect has been sending **ControlBots** to dismantle any player-built structure. As the player's automation grows, so does the frequency and complexity of bot attacks. The player expands their network, adding wireless transmitters to extend coverage across a growing base.

**Act 3 — Investigation**
The player learns they can jack into a destroyed ControlBot's code via their laptop. However, the bots carry a **Cyber Trap** — a virus that corrupts the laptop if accessed without protection.

The player must:
1. Research and craft an **Antivirus module**
2. Successfully extract the ControlBot's source code
3. Reverse-engineer the **signal protocol** The Architect uses to command its bots

**Act 4 — Counterstrike**
With the signal protocol understood, the player builds an **Anti-Signal Array** — a network of jammers powered by their base's energy grid. Once fully activated, The Architect loses control of its bot network, and the player wins.

### Boss Mechanic
The Architect never appears physically. It is a pure signal-based entity. The final "boss fight" is a **coding puzzle** — the player must write a Python script that correctly outputs the countermeasure frequency pattern to shut down the signal.

---

## 4. Gameplay Loop

```
Mine Ores
    ↓
Craft Components
    ↓
Build Machines + Extend Network Coverage
    ↓
Connect Machines to Laptop Network
    ↓
Write Python Scripts → Deploy to Connected Machines
    ↓
Generate & Manage Power
    ↓
Automate Resource Production
    ↓
Scale Storage (Chest → Drive → Server)
    ↓
Defend Base from Bot Waves
    ↓
Investigate Enemy Bots (requires Antivirus)
    ↓
Unlock New Python Features & Machines
    ↓
Build Anti-Signal Array → End Game
```

---

## 5. Player Tools & Equipment

### Laptop
The central gameplay item and the **hub of the entire network**. Used for:
- Writing and editing Python scripts
- Connecting to and managing all networked machines
- Accessing network-connected storage remotely
- Interfacing with captured enemy bots (with Antivirus)
- Running diagnostics on the power grid

**Battery System:**
- Laptop has a finite battery (e.g., 100 units)
- Drains while: scripting, running analysis, connecting to bots, transmitting over the network
- Must be charged at a **Charging Station** or via direct battery pack in inventory
- If battery dies mid-script upload, script may corrupt (optional challenge mechanic)

**Network Role:**
- The laptop acts as a **mobile hotspot / central node** — all machines and storage devices connect to it
- The laptop's wireless range is limited; **Wireless Transmitters** (see Network System) extend coverage
- Machines outside network coverage cannot receive scripts or be controlled remotely

### Pickaxe (and Upgraded Tools)
- **Stone Pickaxe** — basic ore mining (slow)
- **Iron Drill Bit** — faster manual mining
- **Laser Cutter** — end-game tool; harvests rare ores

### Inventory
- Standard grid inventory
- Separate **Code Library** tab — stores written scripts as reusable `.py` files
- **Antivirus Slot** — dedicated slot for the antivirus module item

---

## 6. Resource & Mining System

### Ore Types (Example Tier List)

| Tier | Ore | Use |
|---|---|---|
| 1 | Iron Ore | Basic machine parts, frames |
| 2 | Copper Ore | Wiring, circuit boards |
| 3 | Silicon Crystal | Laptop upgrades, sensors, storage drives |
| 4 | Lithium Vein | Battery cells |
| 5 | Photon Crystal | Solar panels, Anti-Signal Array |
| Boss | Architect Core | Final craftable item for countermeasure |

### Mining
- Manual mining with pickaxe early game
- Mid game: player deploys a **Drill Machine** and writes a script to control it
- Late game: fully automated drill networks with sensor-triggered logic

---

## 7. Coding System

### Philosophy
The player writes **real, valid Python 3 code** (sandboxed). The in-game **Code Editor** is a simplified IDE embedded in the laptop UI. Scripts are assigned to machines and run on a tick-based game loop. Scripts are uploaded to machines **over the network** — a machine must be connected to the network to receive or run a script.

### Sandbox Safety
All player-written Python must run in a **restricted sandbox**:
- No file system access
- No network calls
- Whitelist of allowed built-ins and imports (game-provided modules only)
- Runtime limited per tick to prevent infinite loops crashing the game

### In-Game Python API (exposed to player)

```python
# Machine control
machine.start()
machine.stop()
machine.set_speed(value)       # int: 1–10
machine.get_status()           # returns: "idle" | "running" | "error"

# Sensors
sensor.read(sensor_id)         # returns numeric value

# Storage (network-accessible once server is built)
storage.get_item(item_name)    # returns count of item in linked/networked storage
storage.request_item(item_name, count)  # pull item from networked storage to machine

# Conveyor
conveyor.set_direction(dir)    # "left" | "right" | "forward" | "back"

# Drones
drone.move_to(x, y)
drone.harvest()
drone.plant(seed_type)
drone.return_to_dock()
drone.get_storage()            # returns list of items currently held (upgrade required)
drone.deposit_to_server()      # direct server deposit (server upgrade required)

# Power
battery.get_charge()           # returns 0–100
grid.get_output()              # returns watts available

# Network
network.get_connected()        # returns list of connected device IDs
network.ping(device_id)        # returns latency / connection status
```

### Code Editor UI
- Syntax highlighting
- Basic error messages (line number + error type)
- Line limit per machine (increases with upgrades)
- Save / Load scripts from Code Library
- "Deploy" button to upload script to connected machine (grayed out if machine is off-network)
- Network status indicator per machine (online / offline / out of range)

---

## 8. Network System

### Overview
The laptop functions as a **mobile hotspot** — the player's personal wireless access point. All machines, storage devices, drones, and transmitters connect to this network. A machine that is not on the network:
- Cannot receive or run scripts
- Cannot interact with networked storage
- Cannot be monitored from the laptop UI

### Network Topology

```
[Laptop - Central Node / Hotspot]
        |
   (direct range)
        |
  ┌─────┴──────┐
[Machine A]  [Chest/Storage]
             
        |
  (extended via transmitters)
        |
[Wireless Transmitter]
        |
  ┌─────┴──────┐
[Machine B]  [Drone Dock]
```

### Wireless Transmitters (Routers)
- Craftable mid-game item (Copper + Iron frame)
- Each transmitter **extends the network's wireless range** in a radius around it
- Transmitters must be **powered** (draw from the base power grid)
- Transmitters themselves are network devices — they appear in `network.get_connected()`
- Multiple transmitters chain together to cover a large base
- If a transmitter loses power, all devices only reachable through it go **offline**

**Transmitter tiers:**

| Tier | Range | Connected Device Limit | Power Draw |
|---|---|---|---|
| Basic Transmitter | Small radius | 8 devices | Low |
| Repeater | Medium radius | 20 devices | Medium |
| Mesh Node (late game) | Large radius | Unlimited | Medium-High |

### Connection Rules
- Machines connect automatically when within range of the laptop or a transmitter
- Players can **manually disconnect** a device from the network via the laptop's Network tab
- Devices store their last assigned script locally — they will resume it if reconnected
- If a machine runs a script that calls `storage.request_item()` and the storage device is offline, the call returns an error (player must handle this in their script with error checking)

### Network Tab (Laptop UI)
The laptop has a dedicated **Network** tab showing:
- A visual list of all connected devices (name, type, status, signal strength)
- Option to rename devices
- Option to assign or view the current script on each machine
- Ping latency display (flavor/aesthetic — can be a future gameplay mechanic)
- Alert log — shows which machines went offline and when

---

## 9. Storage System

Storage in FarmOS scales across three tiers, each unlocking new capabilities for interacting with items — including remote access from the laptop over the network.

### Tier 1 — Chest (Early Game)
- Standard physical container, grid-based inventory
- No network access — player must walk to it and open it manually
- Conveyors can push items in/out
- Cheap to craft (Wood + Iron)

### Tier 2 — Storage Drive (Mid Game)
- A network-connected storage unit
- Appears in the laptop's Network tab once placed and powered
- Player can **browse contents from the laptop** without physically visiting it
- Supports `storage.get_item()` and `storage.request_item()` API calls in scripts
- Items stored here can be pulled by any networked machine within range
- Crafting recipe: Silicon Crystal + Copper Circuit Board + Iron Frame

**Drive capacity:**
- Base: moderate item capacity
- Can be expanded by crafting and inserting **Storage Chips** (Silicon Crystal based)

### Tier 3 — Server / Data Center (Late Game)
- The most powerful storage solution
- Functions as a **local data center** — stores both items and blocks
- Accessible from the laptop over the network with full read/write
- Supports direct drone interaction: drones can deposit harvested items and withdraw seeds without returning to a physical dock
- Multiple servers can be networked together to form a **server cluster** — shared item pool across all of them
- Requires dedicated power (high draw); benefits from Fusion Cell power source

**Server capabilities:**
- Store items AND placed-block types (e.g., store 50× Conveyor Belt blocks accessible for remote deployment)
- Expose a virtual filesystem the player can browse in the laptop's Storage tab
- Full script API:
  ```python
  server.list_items()              # returns dict of {item: count}
  server.get_item(item, count)     # pull items to machine or drone
  server.store_item(item, count)   # push items from machine or drone
  server.get_block(block_type)     # retrieve a stored block for placement
  ```

**Crafting recipe:** Rare Ores (Silicon Crystal + Lithium) + multiple Copper Circuit Boards + Server Chassis (Iron)

### Storage Progression Summary

| Tier | Access | Network | Script API | Block Storage | Drone Direct Access |
|---|---|---|---|---|---|
| Chest | Physical only | No | No | No | No |
| Drive | Remote (laptop) | Yes | Partial | No | No |
| Server | Remote (laptop) | Yes | Full | Yes | Yes |

---

## 10. Automation Machines

### Machine List

| Machine | Script Controls | Power Draw |
|---|---|---|
| **Drill** | start/stop, speed, depth | Medium |
| **Conveyor Belt** | direction, speed, filter rules | Low |
| **Storage Filter** | item whitelist/blacklist logic | Low |
| **Smelter** | temperature, batch size | High |
| **Auto-Assembler** | recipe selection, priority queue | High |
| **Turret** | targeting logic, fire rate | Medium |
| **Signal Jammer** (late game) | frequency pattern, output power | Very High |

All machines must be **connected to the network** to be scripted. Machines retain their last script when temporarily disconnected and resume it upon reconnection.

### Machine Scripting Example — Conveyor Filter

```python
# Filter script: only pass Iron Ingots to Storage A
item = sensor.read("conveyor_input")
if item == "iron_ingot":
    conveyor.set_direction("storage_a")
else:
    conveyor.set_direction("discard")
```

### Machine Scripting Example — Network-Aware Drill

```python
# Drill script: only run if storage drive has room
count = storage.get_item("iron_ore")
if count < 200:
    machine.start()
else:
    machine.stop()   # storage full, pause mining
```

### Machine Upgrades
Machines can be physically upgraded with crafted components, which:
- Increases efficiency
- Unlocks additional script API calls for that machine
- Reduces power draw

---

## 11. Farming System

### Crops
- Food crops for player stamina/health regeneration
- Industrial crops (e.g., Fiber Plant → crafting material, Bio-Cell Plant → fuel)

### Farming Machines

#### Drones
Autonomous flying units controlled via Python script. Drones are **network-connected devices** — they must be within range of the laptop or a transmitter to receive and execute scripts.

**Drone Storage — Upgrade Progression:**

| Tier | Storage Slots | Behavior |
|---|---|---|
| **Base Drone** | 1 slot | Can carry one item at a time; must harvest OR carry seed — not both simultaneously |
| **Storage Upgrade I** | 4 slots | Can harvest multiple crops and carry seeds in separate slots; fewer dock trips |
| **Storage Upgrade II** | 8 slots | Extended run time; can cover larger farm grids before returning |
| **Server-Linked Upgrade** | Virtual (unlimited) | Can deposit directly to a networked Server and withdraw seeds from it — never needs to return to dock for restocking |

**Base Drone Constraint (1 slot):**
The player must explicitly script the drone to manage the single slot:
- If the slot is empty → pick up a seed → move to empty plot → plant
- If a crop is ready → first ensure slot is empty (deposit at dock if needed) → harvest → return to dock → deposit → pick up seed → replant
- This forces the player to think carefully about script flow and state management — a core early-game coding challenge

**Example Base Drone Script (1-slot logic):**

```python
# 1-slot drone: harvest first, then replant
for row in range(0, 5):
    drone.move_to(row, 0)
    if sensor.read("crop_ready") == 1:
        if drone.get_slot_count() == 0:   # slot must be empty to harvest
            drone.harvest()
            drone.return_to_dock()        # deposit harvested item
            drone.move_to(row, 0)         # return to same spot
            drone.plant("wheat_seed")     # now plant
drone.return_to_dock()
```

**Example Storage-Upgraded Drone Script:**

```python
# Multi-slot drone: harvest and replant in one pass
for row in range(0, 5):
    drone.move_to(row, 0)
    if sensor.read("crop_ready") == 1:
        drone.harvest()
        drone.plant("wheat_seed")         # seed held in separate slot
drone.return_to_dock()                    # deposit harvested items at end of run
```

**Example Server-Linked Drone Script:**

```python
# Server-linked drone: no dock trips needed
for row in range(0, 5):
    drone.move_to(row, 0)
    if sensor.read("crop_ready") == 1:
        drone.harvest()
        drone.deposit_to_server()         # instant deposit to server over network
        seed = server.get_item("wheat_seed", 1)
        drone.plant("wheat_seed")
```

**Drone Upgrades:**

| Upgrade | Effect | Crafting Cost |
|---|---|---|
| Storage I | +3 inventory slots | Copper + Iron |
| Storage II | +4 more slots | Silicon + Copper |
| Power Cell Upgrade | Longer flight time, less frequent recharging | Lithium |
| Server Link Module | Direct server deposit/withdraw over network | Silicon + Photon Crystal |
| Speed Boost | Faster movement between tiles | Rare alloy |

#### Sprinkler System
- Area-based irrigation
- Scriptable: trigger based on soil moisture sensor reading
- Connected to water storage tank

#### Auto-Harvester
- Ground vehicle that runs a grid pattern
- Script defines the grid path and harvest conditions

---

## 12. Power & Energy System

### Power Sources

| Source | Output | Notes |
|---|---|---|
| Hand Crank Generator | Very Low | Emergency only, drains stamina |
| Steam Generator | Low–Medium | Requires fuel (wood/coal) |
| Solar Panel | Medium | Inactive at night, weather-dependent |
| Wind Turbine | Medium | Variable, location-dependent |
| Fusion Cell (late game) | High | Requires rare ores |

### Power Storage
- **Small Battery Pack** — portable, used to charge laptop in field
- **Battery Bank** — stationary, stores grid energy
- **Capacitor Array** — high output, low capacity (for burst-power machines)

### Power Grid
- Player lays **Power Cables** between sources, batteries, and machines
- Each machine has a defined **power draw** (watts)
- Wireless Transmitters also draw power — losing a transmitter takes a section of the network offline
- If total draw > total supply → brownout: machines slow down or stop
- Laptop has its own internal battery; does NOT draw from base grid unless docked at Charging Station

### Power Scripting

```python
# Load balancing script for power controller
solar = sensor.read("solar_output")
demand = grid.get_total_draw()

if demand > solar:
    battery.discharge(demand - solar)
else:
    battery.charge(solar - demand)

if battery.get_charge() < 10:
    machine.stop("smelter")   # shed load to protect network uptime
```

---

## 13. Base Building & Defense

### Building Mechanics
- Place structures on a tile grid
- Structures: walls, gates, floors, machine platforms, cable ducts, towers, transmitter mounts
- Walls have HP; enemies target walls and machines
- **Dynamic connection checker** determines if a block is freely moveable or structurally connected

### Turrets
- Require ammo (crafted from iron + copper)
- Scriptable targeting logic:

```python
# Turret script: prioritize fast enemies
enemies = sensor.scan_enemies()
if enemies:
    target = min(enemies, key=lambda e: e["distance"])
    turret.aim(target["id"])
    turret.fire()
```

### Wave Defense
- Enemy waves triggered by:
  - Time elapsed
  - Player reaching a new progression milestone
  - Player attempting to connect to a ControlBot
- Waves increase in size and bot complexity over time
- Bots may target **Wireless Transmitters** to isolate sections of the base network

---

## 14. Enemy System & Bot Mechanics

### Bot Types

| Bot | Behavior | Threat |
|---|---|---|
| **Scout Drone** | Patrols, reports base layout to Architect | Low |
| **Wrecker Bot** | Targets machines and walls | Medium |
| **Jammer Bot** | Emits interference, disrupts wireless transmitters and slows scripts | Medium |
| **Cyber Trap Bot** | Appears destroyed; infects laptop if accessed | Special |
| **Siege Crawler** | Heavy armor, targets power infrastructure | High |
| **ControlBot Elite** | Carries extractable signal code | Special |

**Note:** Jammer Bots specifically target the network — they can temporarily knock transmitters offline, isolating sections of the base from the laptop. The player must script contingency behavior for machines that may lose network contact.

### Bot AI
- Bots are controlled by **The Architect's wireless signal**
- Each bot runs its own internal script (the player can eventually read this)
- Bots adapt: if turrets consistently stop them from one direction, they reroute
- Later waves include bots that specifically target transmitters to fragment the player's network

---

## 15. Virus & Antivirus System

### Cyber Trap Mechanic
When the player connects their laptop to a destroyed bot **without an Antivirus**:

1. A fake "Loading..." screen appears (30 second countdown)
2. **Virus installs** — effects:
   - Code Editor becomes glitchy (random character insertions while typing)
   - Machine scripts begin throwing random errors
   - Laptop battery drains 3× faster
   - Some scripts refuse to deploy ("System Compromised" error)
   - Network tab becomes unreliable — device statuses show incorrectly
3. Virus persists until player crafts and installs the Antivirus

### Antivirus Module

**Crafting Recipe:**
- 3× Encrypted Data Chips (dropped by bots)
- 2× Silicon Crystal
- 1× Copper Circuit Board

**Installing Antivirus:**
- Open Laptop UI → Security Tab → Install Antivirus
- One-time use per bot connection (consumed on use)

### Accessing Bot Code (With Antivirus)
Once protected, the player can safely jack in:

1. Mini-game: match the correct **port scan pattern** (simple puzzle)
2. Bot's internal Python script is revealed in a read-only viewer
3. Player studies the code to understand bot behavior and signal patterns
4. **Signal Protocol Fragment** is extracted

Collect enough fragments → craft the **Anti-Signal Array blueprint**

### Example Bot Code (what the player sees)

```python
# ControlBot internal script (read-only view)
# [ARCHITECT SIGNAL v4.2 — ENCRYPTED HEADER STRIPPED]

target = signal.get_target()
speed = 3

if sensor.detect_wall():
    navigate.reroute()
else:
    navigate.move_to(target, speed)

if sensor.detect_machine():
    attack.strike(power=8)

# Priority override: if transmitter detected, target it first
if sensor.detect_transmitter():
    navigate.move_to(sensor.transmitter_pos())
    attack.strike(power=12)
```

---

## 16. Progression & Unlocks

### Python Feature Unlock Tree

| Unlock Level | Feature | Description |
|---|---|---|
| 0 (Start) | Literals & `print()` | Basic output; used to test connections |
| 1 | Variables | Store sensor readings, item counts |
| 2 | `if / else` | Conditional logic for machines |
| 3 | `while` loops | Continuous automation loops |
| 4 | `for` loops | Grid traversal (drones, conveyors) |
| 5 | Functions `def` | Reusable code blocks across machines |
| 6 | Lists & indexing | Queue management, enemy target lists |
| 7 | Dictionaries | Config maps for complex machines |
| 8 | Sensor API | Read environment data in scripts |
| 9 | Inter-machine calls | One machine's script can trigger another |
| 10 | Network API | `network.get_connected()`, device management |
| 11 | Server API | `server.list_items()`, direct storage scripting |
| 12 | Signal module | Access to anti-signal crafting scripts |

### Progression Milestones

1. First ore mined
2. First machine built
3. First machine connected to laptop network
4. First script deployed to a networked machine
5. First Wireless Transmitter placed — network extended beyond laptop range
6. First automated production line running
7. First bot wave survived
8. First Storage Drive built — remote storage access unlocked
9. First bot code accessed (with Antivirus)
10. Full power grid operational
11. Full farming automation running (drones scripted)
12. Server / Data Center built — block storage and drone direct access unlocked
13. Anti-Signal Array built
14. Signal shutdown script executed — **Victory**

---

## 17. Tech Stack Recommendations

### Game Engine

| Engine | Language | Notes |
|---|---|---|
| **Unity 6** | C# | ✅ Selected — robust 2D tooling, great ecosystem |
| Godot 4 | GDScript / C# | Alternative: free, lightweight |
| Pygame | Python | Fitting for theme; limited scalability |

### Python Sandbox for In-Game Scripting

Use **RestrictedPython** or a custom AST-based evaluator running in a sidecar process, communicating with Unity via local socket or stdin/stdout pipe:

```python
from RestrictedPython import compile_restricted, safe_globals

def run_player_script(code: str, machine_api: dict):
    try:
        byte_code = compile_restricted(code, '<player_script>', 'exec')
        local_vars = {}
        allowed_globals = safe_globals.copy()
        allowed_globals.update(machine_api)
        exec(byte_code, allowed_globals, local_vars)
    except Exception as e:
        return {"status": "error", "message": str(e)}
    return {"status": "ok"}
```

### Recommended Libraries / Tools

| Purpose | Tool |
|---|---|
| Python sandboxing | `RestrictedPython`, custom AST walker |
| In-game code editor UI | CodeMirror (web view), custom text widget |
| Save system | JSON / SQLite |
| Procedural map gen | Noise-based tile generator |
| Pathfinding (bots) | A* algorithm |
| Network simulation | Custom graph system in C# (nodes = devices, edges = connections) |

---

## Appendix: Open Questions / Design TODOs

- [ ] Define world size and map generation algorithm
- [ ] Finalize art style (pixel art recommended for scope)
- [ ] Balance power draw vs. generation numbers
- [ ] Balance transmitter range vs. base expansion pacing
- [ ] Decide on multiplayer support (co-op base building / shared network?)
- [ ] Define exact boss signal puzzle mechanic (final coding challenge)
- [ ] Write tutorial level script introducing variables → loops → network API
- [ ] Decide if virus effects should affect network tab reliability (partially implemented above)
- [ ] Define server cluster item pooling rules (FIFO? Priority-based?)
- [ ] Create formal Entity-Relationship diagram for machine-script-power-network relationships
- [ ] Design drone pathfinding around obstacles (A* or navmesh on tile grid?)
- [ ] Decide if Jammer Bots can permanently destroy transmitters or only temporarily disable

---