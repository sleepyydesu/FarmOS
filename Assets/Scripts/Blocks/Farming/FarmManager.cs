// Scripts/Blocks/Farming/FarmManager.cs
//
// Server-authoritative farmland, the same shape as StorageManager/FluidManager:
// clients ask, the server decides, everybody is told.
//
//   Hoe (LMB)          → till one 2x2 m tile                      RequestTill
//   Hoe (RMB)          → turn a tile back into grass               RequestUntill
//   Seed (LMB)         → plant on an empty tilled tile             RequestPlant
//   Watering can (LMB) → water a tile / refill when aimed at water RequestWater / RequestRefill
//   F on a ripe crop   → harvest into your inventory               RequestHarvest
//   Drone harvest()    → harvest into the drone's cargo hold       RequestDroneHarvest
//   Drone plant()      → plant seeds from the hold                  RequestDronePlant
//   Drone unload()     → empty the hold into a chest beside it     RequestDroneUnload
//   (The hold itself is DroneCargo, an IItemContainer on the drone.)
//
// GROWTH ONLY HAPPENS WHILE THE SOIL IS WET. Watering keeps a tile wet for
// wetDurationSeconds; a crop needs CropDefinition.secondsToGrow of wet time,
// so a slow crop needs more than one watering. That is deliberately a chore —
// it is the chore a drone script is supposed to take off your hands.
//
// The server keeps exact growth; clients only get what they draw: crop id,
// visual stage and wet/dry. A tile is re-sent only when one of those changes,
// so a field of growing wheat costs a message per stage, not per tick.
using System.Collections.Generic;
using FishNet;
using FishNet.Connection;
using FishNet.Object;
using UnityEngine;

/// <summary>What a client needs to draw one tile.</summary>
public struct FarmTileNet
{
    public int    x, z;
    public string crop;   // CropDefinition asset name, "" = bare soil
    public byte   stage;
    public bool   wet;

    public Vector2Int Tile => new(x, z);
    public bool HasCrop => !string.IsNullOrEmpty(crop);
}

public class FarmManager : NetworkBehaviour
{
    public static FarmManager Instance { get; private set; }

    [Header("Rules")]
    [Tooltip("How long one watering keeps a tile wet (seconds).")]
    public float wetDurationSeconds = 120f;
    [Tooltip("How far from a tile's centre a player can work it (m).")]
    public float playerReach = 8f;
    [Tooltip("How close a chest must be for a drone to unload into it (m).")]
    public float droneUnloadRange = 3f;
    [Tooltip("How high above the soil a drone may be and still reach the crop (m).")]
    public float droneHarvestHeight = 5f;

    // ── Server state ──────────────────────────────────────────────────────────
    private sealed class ServerTile
    {
        public CropDefinition crop;
        public float growth;       // 0..1
        public float wetSeconds;
        public byte  sentStage;
        public bool  sentWet;
    }

    private readonly Dictionary<Vector2Int, ServerTile> serverTiles = new();
    private readonly Dictionary<int, int> canCharges = new();                 // clientId → charges
    private List<SavedFarmTile> pendingRestore;
    private float tickTimer;
    private const float TickInterval = 0.5f;

    // ── Client mirror ─────────────────────────────────────────────────────────
    private readonly Dictionary<Vector2Int, FarmTileNet> clientTiles = new();
    private FarmVisuals visuals;

    /// <summary>Local player's watering can, as last told by the server.</summary>
    public int LocalCanCharges { get; private set; } = -1;
    public int LocalCanCapacity { get; private set; }

    /// <summary>Raised for failure/feedback text the server sends this player.</summary>
    public event System.Action<string> Feedback;

    // Drone requests waiting on a reply: request id → callback(result, error, cargoCount)
    private readonly Dictionary<int, System.Action<int, string, int>> pendingDrone = new();
    private int nextRequestId = 1;

    private void Awake()
    {
        Instance = this;
        visuals = GetComponent<FarmVisuals>();
        if (visuals == null) visuals = gameObject.AddComponent<FarmVisuals>();
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Crop lookup (every crop is reachable from its seed in the ItemRegistry)
    // ══════════════════════════════════════════════════════════════════════════

    private static Dictionary<string, CropDefinition> crops;

    public static CropDefinition CropById(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        if (crops == null)
        {
            crops = new Dictionary<string, CropDefinition>();
            ItemRegistry reg = ItemRegistry.Instance;
            if (reg != null)
                foreach (ItemDefinition item in reg.items)
                    if (item != null && item.plantsCrop != null && !crops.ContainsKey(item.plantsCrop.name))
                        crops[item.plantsCrop.name] = item.plantsCrop;
        }
        return crops.TryGetValue(id, out var c) ? c : null;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Client queries (used by the tool controller, HUD and drones)
    // ══════════════════════════════════════════════════════════════════════════

    public bool IsTilled(Vector2Int tile) => clientTiles.ContainsKey(tile);

    public bool TryGetTile(Vector2Int tile, out FarmTileNet t) => clientTiles.TryGetValue(tile, out t);

    public bool IsRipe(Vector2Int tile)
    {
        if (!clientTiles.TryGetValue(tile, out var t) || !t.HasCrop) return false;
        CropDefinition c = CropById(t.crop);
        return c != null && t.stage >= c.RipeStage;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Client → server requests
    // ══════════════════════════════════════════════════════════════════════════

    public void RequestTill(Vector2Int tile, int hotbar)    => RpcTill(tile.x, tile.y, hotbar);
    public void RequestUntill(Vector2Int tile, int hotbar)  => RpcUntill(tile.x, tile.y, hotbar);
    public void RequestPlant(Vector2Int tile, int hotbar)   => RpcPlant(tile.x, tile.y, hotbar);
    public void RequestWater(Vector2Int tile, int hotbar)   => RpcWater(tile.x, tile.y, hotbar);
    public void RequestRefill(Vector3 point, int hotbar)    => RpcRefill(point, hotbar);
    public void RequestHarvest(Vector2Int tile)             => RpcHarvest(tile.x, tile.y);

    /// <summary>Drone harvest. Callback gets (items harvested, error or null, cargo count).</summary>
    public void RequestDroneHarvest(NetworkObject drone, Vector2Int tile,
                                    System.Action<int, string, int> done)
    {
        int id = nextRequestId++;
        pendingDrone[id] = done;
        RpcDroneHarvest(drone, tile.x, tile.y, id);
    }

    /// <summary>Drone plant. Callback gets (1 planted / 0 not plantable here, error or null, cargo count).</summary>
    public void RequestDronePlant(NetworkObject drone, Vector2Int tile, string cropFilter,
                                  System.Action<int, string, int> done)
    {
        int id = nextRequestId++;
        pendingDrone[id] = done;
        RpcDronePlant(drone, tile.x, tile.y, cropFilter ?? "", id);
    }

    /// <summary>Drone cargo count (the hold lives on the server).</summary>
    public void RequestDroneCargo(NetworkObject drone, System.Action<int, string, int> done)
    {
        int id = nextRequestId++;
        pendingDrone[id] = done;
        RpcDroneCargo(drone, id);
    }

    /// <summary>
    /// Drone unload. <paramref name="what"/> names items ("" = all, '|' between
    /// several); <paramref name="amount"/> caps them (-1 = no cap). With
    /// <paramref name="except"/> it unloads everything else and keeps
    /// <paramref name="amount"/> of the named items aboard (-1 = all of them).
    /// Callback gets (items moved, error or null, cargo count left).
    /// </summary>
    public void RequestDroneUnload(NetworkObject drone, string what, int amount, bool except,
                                   System.Action<int, string, int> done)
    {
        int id = nextRequestId++;
        pendingDrone[id] = done;
        RpcDroneUnload(drone, what ?? "", amount, except, id);
    }

    /// <summary>Drone count(): items in the hold matching a name, or seeds(): items that plant a crop.</summary>
    public void RequestDroneCount(NetworkObject drone, string what, bool seedsOfCrop,
                                  System.Action<int, string, int> done)
    {
        int id = nextRequestId++;
        pendingDrone[id] = done;
        RpcDroneCount(drone, what ?? "", seedsOfCrop, id);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Server: player actions
    // ══════════════════════════════════════════════════════════════════════════

    [ServerRpc(RequireOwnership = false)]
    private void RpcTill(int x, int z, int hotbar, NetworkConnection conn = null)
    {
        var tile = new Vector2Int(x, z);
        if (!HoldingTool(conn, hotbar, ToolBehaviour.Hoe, out PlayerInventory inv, out _)) return;
        if (!InReach(inv, tile, conn)) return;
        if (serverTiles.ContainsKey(tile)) return;

        if (!FarmGrid.IsTillableGround(tile, out string reason)) { Tell(conn, reason); return; }

        serverTiles[tile] = new ServerTile();
        Broadcast(tile);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcUntill(int x, int z, int hotbar, NetworkConnection conn = null)
    {
        var tile = new Vector2Int(x, z);
        if (!HoldingTool(conn, hotbar, ToolBehaviour.Hoe, out PlayerInventory inv, out _)) return;
        if (!InReach(inv, tile, conn)) return;
        if (!serverTiles.TryGetValue(tile, out ServerTile t)) return;

        // Digging a crop up isn't free destruction: a ripe one is harvested, an
        // unripe one gives its seed back.
        if (t.crop != null)
        {
            if (t.growth >= 1f) GiveHarvest(inv, t.crop, conn);
            else if (t.crop.seedItem != null) inv.ServerAdd(t.crop.seedItem, 1);
        }

        serverTiles.Remove(tile);
        ObserversRemove(x, z);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcPlant(int x, int z, int hotbar, NetworkConnection conn = null)
    {
        var tile = new Vector2Int(x, z);
        PlayerInventory inv = InventoryOf(conn);
        if (inv == null || hotbar < 0 || hotbar >= PlayerInventory.HotbarSlots) return;

        ItemStack stack = inv.GetSlot(hotbar);
        CropDefinition crop = stack?.item != null ? stack.item.plantsCrop : null;
        if (crop == null) return;
        if (!InReach(inv, tile, conn)) return;

        if (!serverTiles.TryGetValue(tile, out ServerTile t)) { Tell(conn, "Till the ground first"); return; }
        if (t.crop != null) { Tell(conn, "Something is already growing here"); return; }
        if (!inv.ServerConsume(hotbar, 1)) return;

        t.crop = crop;
        t.growth = 0f;
        Broadcast(tile);
    }

    /// <summary>
    /// Server: something that grows landed here (a potato from the cannon). It
    /// rolls on a little the way it was flying and is planted in the first empty
    /// bed: shots come in flat, so one aimed at a bed often lands just before it.
    /// </summary>
    [Server]
    public bool ServerPlantShot(Vector3 at, Vector3 flying, CropDefinition crop)
    {
        if (crop == null) return false;
        flying.y = 0f;
        flying = flying.sqrMagnitude > 0.01f ? flying.normalized : Vector3.zero;
        for (float roll = 0f; roll <= 2.5f; roll += 0.5f)
        {
            Vector2Int tile = FarmGrid.WorldToTile(at + flying * roll);
            if (!serverTiles.TryGetValue(tile, out ServerTile t) || t.crop != null) continue;
            t.crop = crop;
            t.growth = 0f;
            Broadcast(tile);
            return true;
        }
        return false;
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcWater(int x, int z, int hotbar, NetworkConnection conn = null)
    {
        var tile = new Vector2Int(x, z);
        if (!HoldingTool(conn, hotbar, ToolBehaviour.WateringCan, out PlayerInventory inv, out ItemDefinition can)) return;
        if (!InReach(inv, tile, conn)) return;
        if (!serverTiles.TryGetValue(tile, out ServerTile t)) { Tell(conn, "Only tilled soil needs water"); return; }

        int key = KeyOf(conn);
        int charges = Charges(key, can);
        if (charges <= 0) { Tell(conn, "The can is empty — refill it at water"); SendCan(conn, 0, can); return; }

        canCharges[key] = charges - 1;
        t.wetSeconds = wetDurationSeconds;
        SendCan(conn, charges - 1, can);
        Broadcast(tile);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcRefill(Vector3 point, int hotbar, NetworkConnection conn = null)
    {
        if (!HoldingTool(conn, hotbar, ToolBehaviour.WateringCan, out PlayerInventory inv, out ItemDefinition can)) return;
        if (Vector3.Distance(inv.transform.position, point) > playerReach + 2f) return;
        if (!FarmGrid.IsWaterAt(point)) { Tell(conn, "No water there"); return; }

        int cap = Mathf.Max(1, can.wateringCanCapacity);
        canCharges[KeyOf(conn)] = cap;
        SendCan(conn, cap, can);
        Tell(conn, "Watering can filled");
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcHarvest(int x, int z, NetworkConnection conn = null)
    {
        var tile = new Vector2Int(x, z);
        PlayerInventory inv = InventoryOf(conn);
        if (inv == null || !InReach(inv, tile, conn)) return;
        if (!serverTiles.TryGetValue(tile, out ServerTile t) || t.crop == null) return;
        if (t.growth < 1f) { Tell(conn, $"{t.crop.cropName} isn't ripe yet"); return; }

        GiveHarvest(inv, t.crop, conn);
        ClearCrop(tile, t);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Server: drones
    // ══════════════════════════════════════════════════════════════════════════

    [ServerRpc(RequireOwnership = false)]
    private void RpcDroneHarvest(NetworkObject drone, int x, int z, int requestId,
                                 NetworkConnection conn = null)
    {
        var tile = new Vector2Int(x, z);
        if (!DroneValid(drone, conn, out string err)) { ReplyDrone(conn, requestId, 0, err, 0); return; }

        DroneCargo hold = drone.GetComponent<DroneCargo>();
        if (!DroneOverTile(drone, tile)) { ReplyDrone(conn, requestId, 0, null, hold.TotalItems); return; }

        if (!serverTiles.TryGetValue(tile, out ServerTile t) || t.crop == null || t.growth < 1f)
        { ReplyDrone(conn, requestId, 0, null, hold.TotalItems); return; }   // nothing ripe: 0, not an error

        RollHarvest(t.crop, out int produce, out int seeds);

        // All-or-nothing, so a full hold never eats half a crop.
        if (!hold.TryAddAll((t.crop.produce, produce), (t.crop.seedItem, seeds)))
        {
            ReplyDrone(conn, requestId, 0,
                "Cargo hold is full — fly to a chest and call unload()", hold.TotalItems);
            return;
        }

        ClearCrop(tile, t);
        ReplyDrone(conn, requestId, produce + seeds, null, hold.TotalItems);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcDronePlant(NetworkObject drone, int x, int z, string cropFilter, int requestId,
                               NetworkConnection conn = null)
    {
        var tile = new Vector2Int(x, z);
        if (!DroneValid(drone, conn, out string err)) { ReplyDrone(conn, requestId, 0, err, 0); return; }

        DroneCargo hold = drone.GetComponent<DroneCargo>();
        bool Matches(ItemDefinition i) =>
            i.plantsCrop != null && (string.IsNullOrEmpty(cropFilter) ||
            string.Equals(i.plantsCrop.cropName, cropFilter.Trim(), System.StringComparison.OrdinalIgnoreCase));

        if (hold.Count(Matches) == 0)
        {
            string what = string.IsNullOrEmpty(cropFilter) ? "seeds" : $"{cropFilter} seeds";
            ReplyDrone(conn, requestId, 0,
                $"No {what} in the cargo hold. Check first with seeds(), or press F on the drone and put some in", hold.TotalItems);
            return;
        }

        // Not over plantable soil is an answer (False), not a crash — so a
        // script can sweep a field and plant wherever it can.
        if (!DroneOverTile(drone, tile) || !serverTiles.TryGetValue(tile, out ServerTile t) || t.crop != null)
        { ReplyDrone(conn, requestId, 0, null, hold.TotalItems); return; }

        ItemDefinition seed = hold.TakeOne(Matches);
        t.crop = seed.plantsCrop;
        t.growth = 0f;
        Broadcast(tile);
        ReplyDrone(conn, requestId, 1, null, hold.TotalItems);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcDroneCargo(NetworkObject drone, int requestId, NetworkConnection conn = null)
    {
        if (!DroneValid(drone, conn, out string err)) { ReplyDrone(conn, requestId, 0, err, 0); return; }
        int n = drone.GetComponent<DroneCargo>().TotalItems;
        ReplyDrone(conn, requestId, n, null, n);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcDroneCount(NetworkObject drone, string what, bool seedsOfCrop, int requestId,
                               NetworkConnection conn = null)
    {
        if (!DroneValid(drone, conn, out string err)) { ReplyDrone(conn, requestId, 0, err, 0); return; }
        DroneCargo hold = drone.GetComponent<DroneCargo>();
        var match = seedsOfCrop ? DroneCargo.SeedsFor(what, out err) : DroneCargo.Matcher(what, out err);
        if (match == null) { ReplyDrone(conn, requestId, 0, err, hold.TotalItems); return; }
        ReplyDrone(conn, requestId, hold.Count(match), null, hold.TotalItems);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcDroneUnload(NetworkObject drone, string what, int amount, bool except, int requestId,
                                NetworkConnection conn = null)
    {
        if (!DroneValid(drone, conn, out string err)) { ReplyDrone(conn, requestId, 0, err, 0); return; }

        DroneCargo hold = drone.GetComponent<DroneCargo>();
        var match = DroneCargo.Matcher(what, out err);
        if (match == null) { ReplyDrone(conn, requestId, 0, err, hold.TotalItems); return; }
        if (hold.TotalItems == 0) { ReplyDrone(conn, requestId, 0, null, 0); return; }

        // Only from inside the pod, through its port.
        FarmOS.DroneController dc = drone.GetComponent<FarmOS.DroneController>();
        FarmOS.ChargingDock pod = dc.HomePod;
        if (pod == null || !dc.IsHome)
        {
            ReplyDrone(conn, requestId, 0, "unload() only works inside the drone's pod. Call home() first.", hold.TotalItems);
            return;
        }
        // Out through the port: into a chest/vault against it, or into the
        // item pipe joined to it (the pod then pushes until the hold is empty).
        int[] plan = hold.Plan(match, amount, except);
        if (DroneCargo.Total(plan) == 0) { ReplyDrone(conn, requestId, 0, null, hold.TotalItems); return; }   // nothing that matches: 0, not an error
        int moved = pod.ServerUnload(hold, plan, out string error);
        ReplyDrone(conn, requestId, Mathf.Max(0, moved), error, hold.TotalItems);
    }

    /// <summary>Is the drone (by its replicated position, not what the client claims) over this tile and low enough?</summary>
    [Server]
    private bool DroneOverTile(NetworkObject drone, Vector2Int tile)
    {
        Vector3 p = drone.transform.position;
        return FarmGrid.WorldToTile(p) == tile &&
               p.y - FarmGrid.GroundHeight(p.x, p.z) <= droneHarvestHeight;
    }

    [Server]
    private bool DroneValid(NetworkObject drone, NetworkConnection conn, out string error)
    {
        error = null;
        if (drone == null || drone.GetComponent<FarmOS.DroneController>() == null ||
            drone.GetComponent<DroneCargo>() == null)
        { error = "Not a drone"; return false; }
        if (drone.Owner != conn) { error = "This drone belongs to another player"; return false; }
        return true;
    }

    [TargetRpc]
    private void TargetDroneReply(NetworkConnection conn, int requestId, int result, string error, int cargo)
    {
        if (!pendingDrone.TryGetValue(requestId, out var cb)) return;
        pendingDrone.Remove(requestId);
        cb?.Invoke(result, string.IsNullOrEmpty(error) ? null : error, cargo);
    }

    private void ReplyDrone(NetworkConnection conn, int requestId, int result, string error, int cargo)
        => TargetDroneReply(conn, requestId, result, error ?? "", cargo);

    // ══════════════════════════════════════════════════════════════════════════
    //  Server: sprinklers
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Waters every tilled tile within <paramref name="radius"/> of a sprinkler
    /// head back to fully wet (0.5 L per spray + perTile per tile), until the water runs out. Returns litres used.
    /// </summary>
    [Server]
    public float ServerSprinkle(SprinklerBlock sprinkler, Vector3 head, float radius,
                                float litres, float perTile)
    {
        // A fed sprinkler RUNS: it sprays every cycle and keeps every soil tile
        // in reach topped up (not just the dry ones), so it keeps drawing water
        // and the line visibly flows. Spraying costs a little even over bare
        // ground; each soil tile it wets costs perTile on top.
        const float RunCost = 0.5f;
        if (perTile <= 0f || litres < RunCost) return 0f;

        int reach = Mathf.CeilToInt(radius / FarmGrid.TileSize) + 1;
        Vector2Int c = FarmGrid.WorldToTile(head);
        float used = RunCost;
        float r2 = radius * radius;

        for (int dz = -reach; dz <= reach; dz++)
        for (int dx = -reach; dx <= reach; dx++)
        {
            var tile = new Vector2Int(c.x + dx, c.y + dz);
            if (!serverTiles.TryGetValue(tile, out ServerTile t)) continue;
            if (t.wetSeconds >= wetDurationSeconds - 0.01f) continue;   // already soaked this cycle

            Vector3 tc = FarmGrid.TileCenter(tile);
            float fx = tc.x - head.x, fz = tc.z - head.z;
            if (fx * fx + fz * fz > r2) continue;
            if (used + perTile > litres + 0.0001f) break;

            t.wetSeconds = wetDurationSeconds;
            used += perTile;
            Broadcast(tile);
        }

        {
            NetworkObject nob = sprinkler.GetComponent<NetworkObject>();
            if (nob != null) ObserversSprinkle(nob);
        }
        return used;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Irrigation valves
    // ══════════════════════════════════════════════════════════════════════════

    // Server's list of CLOSED valves, so a joining client can be told.
    private readonly HashSet<NetworkObject> closedValves = new();

    public void RequestToggleValve(IrrigationValveBlock valve)
    {
        NetworkObject nob = valve != null ? valve.GetComponent<NetworkObject>() : null;
        if (nob != null) RpcToggleValve(nob);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcToggleValve(NetworkObject nob, NetworkConnection conn = null)
    {
        if (nob == null || !nob.TryGetComponent(out IrrigationValveBlock v)) return;
        PlayerInventory inv = InventoryOf(conn);
        if (inv == null || Vector3.Distance(inv.transform.position, v.transform.position) > playerReach + 2f) return;

        v.SetOpen(!v.open);
        ServerNoteValve(v);
        Tell(conn, v.open ? "Valve opened — the sprinkler on it gets water" : "Valve closed — the sprinkler on it is off");
    }

    /// <summary>Server: record a valve's state and tell every client.</summary>
    public void ServerNoteValve(IrrigationValveBlock v)
    {
        if (!IsServerInitialized || v == null) return;
        NetworkObject nob = v.GetComponent<NetworkObject>();
        if (nob == null) return;
        if (v.open) closedValves.Remove(nob); else closedValves.Add(nob);
        ObserversValve(nob, v.open);
    }

    [ObserversRpc(ExcludeServer = true)]
    private void ObserversValve(NetworkObject nob, bool open)
    {
        if (nob != null && nob.TryGetComponent(out IrrigationValveBlock v)) v.SetOpen(open);
    }

    // Client: valves the server says are closed but that haven't spawned here yet.
    private readonly HashSet<int> pendingClosed = new();

    [TargetRpc]
    private void TargetClosedValves(NetworkConnection conn, int[] closedIds)
    {
        if (closedIds == null) return;
        foreach (int id in closedIds)
        {
            if (ClientManager != null && ClientManager.Objects.Spawned.TryGetValue(id, out NetworkObject nob) &&
                nob.TryGetComponent(out IrrigationValveBlock v))
                v.SetOpen(false);
            else
                pendingClosed.Add(id);   // applied when the valve appears (IrrigationValveBlock.OnPlaced)
        }
    }

    /// <summary>Client: true (once) if the server said this valve is closed before it spawned.</summary>
    public bool ConsumePendingClosed(int objectId) => pendingClosed.Remove(objectId);

    [ObserversRpc]
    private void ObserversSprinkle(NetworkObject sprinkler)
    {
        if (sprinkler != null && sprinkler.TryGetComponent(out SprinklerBlock s)) s.PlaySpray();
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Server: growth tick
    // ══════════════════════════════════════════════════════════════════════════

    private void Update()
    {
        if (!IsServerInitialized) return;

        tickTimer += Time.deltaTime;
        if (tickTimer < TickInterval) return;
        float dt = tickTimer;
        tickTimer = 0f;

        List<Vector2Int> changed = null;
        foreach (var kv in serverTiles)
        {
            ServerTile t = kv.Value;
            bool wasWet = t.wetSeconds > 0f;

            if (t.crop != null && wasWet && t.growth < 1f && GameRules.Bool(GameRules.DoCropGrowth))
                t.growth = Mathf.Min(1f, t.growth + dt / Mathf.Max(1f, t.crop.secondsToGrow));

            if (wasWet) t.wetSeconds = Mathf.Max(0f, t.wetSeconds - dt);

            byte stage = t.crop != null ? (byte)t.crop.StageFor(t.growth) : (byte)0;
            bool wet = t.wetSeconds > 0f;
            if (stage != t.sentStage || wet != t.sentWet)
                (changed ??= new List<Vector2Int>()).Add(kv.Key);
        }

        if (changed != null)
            foreach (Vector2Int tile in changed) Broadcast(tile);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Server → clients
    // ══════════════════════════════════════════════════════════════════════════

    [Server]
    private FarmTileNet NetOf(Vector2Int tile, ServerTile t)
    {
        byte stage = t.crop != null ? (byte)t.crop.StageFor(t.growth) : (byte)0;
        bool wet = t.wetSeconds > 0f;
        t.sentStage = stage;
        t.sentWet = wet;
        return new FarmTileNet
        {
            x = tile.x, z = tile.y,
            crop = t.crop != null ? t.crop.name : "",
            stage = stage,
            wet = wet,
        };
    }

    [Server]
    private void Broadcast(Vector2Int tile)
    {
        if (serverTiles.TryGetValue(tile, out ServerTile t)) ObserversSet(NetOf(tile, t));
    }

    [ObserversRpc]
    private void ObserversSet(FarmTileNet t) => ClientApply(t);

    [ObserversRpc]
    private void ObserversRemove(int x, int z) => ClientRemove(new Vector2Int(x, z));

    [ObserversRpc]
    private void ObserversSnapshot(FarmTileNet[] all) => ClientSnapshot(all);

    [TargetRpc]
    private void TargetSnapshot(NetworkConnection conn, FarmTileNet[] all) => ClientSnapshot(all);

    [TargetRpc]
    private void TargetFeedback(NetworkConnection conn, string text) => Feedback?.Invoke(text);

    [TargetRpc]
    private void TargetCan(NetworkConnection conn, int charges, int capacity)
    {
        LocalCanCharges = charges;
        LocalCanCapacity = capacity;
    }

    public override void OnStartServer()
    {
        if (pendingRestore != null)
        {
            var p = pendingRestore;
            pendingRestore = null;
            ServerRestore(p);
        }
    }

    /// <summary>A client just started observing this object: give it the whole farm.</summary>
    public override void OnSpawnServer(NetworkConnection connection)
    {
        base.OnSpawnServer(connection);
        TargetSnapshot(connection, ServerSnapshot());

        closedValves.RemoveWhere(n => n == null);
        if (closedValves.Count > 0)
        {
            var ids = new List<int>();
            foreach (NetworkObject n in closedValves) ids.Add(n.ObjectId);
            TargetClosedValves(connection, ids.ToArray());
        }
    }

    [Server]
    private FarmTileNet[] ServerSnapshot()
    {
        var arr = new FarmTileNet[serverTiles.Count];
        int i = 0;
        foreach (var kv in serverTiles) arr[i++] = NetOf(kv.Key, kv.Value);
        return arr;
    }

    // ── Client side ───────────────────────────────────────────────────────────
    private void ClientApply(FarmTileNet t)
    {
        clientTiles[t.Tile] = t;
        visuals.SetTile(t);
    }

    private void ClientRemove(Vector2Int tile)
    {
        clientTiles.Remove(tile);
        visuals.RemoveTile(tile);
    }

    private void ClientSnapshot(FarmTileNet[] all)
    {
        clientTiles.Clear();
        visuals.ClearAll();
        if (all == null) return;
        foreach (FarmTileNet t in all) ClientApply(t);
    }

    public override void OnStopClient()
    {
        clientTiles.Clear();
        if (visuals != null) visuals.ClearAll();
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Save / load (host)
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>Every tilled tile, for WorldCapture.</summary>
    public List<SavedFarmTile> ServerCapture()
    {
        var list = new List<SavedFarmTile>(serverTiles.Count);
        foreach (var kv in serverTiles)
            list.Add(new SavedFarmTile
            {
                x = kv.Key.x, z = kv.Key.y,
                cropId = kv.Value.crop != null ? kv.Value.crop.name : "",
                growth = kv.Value.growth,
                wetSeconds = kv.Value.wetSeconds,
            });
        return list;
    }

    /// <summary>Replace the farm with a saved one. Safe to call before the server starts.</summary>
    public void ServerRestore(List<SavedFarmTile> tiles)
    {
        if (!IsServerInitialized)
        {
            pendingRestore = tiles ?? new List<SavedFarmTile>();
            return;
        }

        serverTiles.Clear();
        if (tiles != null)
            foreach (SavedFarmTile s in tiles)
            {
                CropDefinition crop = CropById(s.cropId);
                if (!string.IsNullOrEmpty(s.cropId) && crop == null)
                    Debug.LogWarning($"[Farm] Unknown crop '{s.cropId}' in save — tile kept as bare soil.");

                serverTiles[new Vector2Int(s.x, s.z)] = new ServerTile
                {
                    crop = crop,
                    growth = crop != null ? Mathf.Clamp01(s.growth) : 0f,
                    wetSeconds = Mathf.Max(0f, s.wetSeconds),
                };
            }

        ObserversSnapshot(ServerSnapshot());
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Helpers
    // ══════════════════════════════════════════════════════════════════════════

    // ── For raids ─────────────────────────────────────────────────────────────

    /// <summary>Is something planted on this tile (ripe or not)?</summary>
    public bool ServerHasCrop(Vector2Int tile) => serverTiles.TryGetValue(tile, out ServerTile t) && t.crop != null;

    /// <summary>
    /// The planted tile closest to a point, within range. Tiles <paramref name="taken"/>
    /// says are spoken for are only used when nothing else is left.
    /// </summary>
    public bool ServerNearestCrop(Vector3 from, float range, out Vector2Int best,
                                  System.Func<Vector2Int, bool> taken = null)
    {
        best = default;
        float bestSqr = float.MaxValue;
        bool found = false;
        const float TakenPenalty = 1e6f;
        foreach (var kv in serverTiles)
        {
            if (kv.Value.crop == null) continue;
            float dx = (kv.Key.x + 0.5f) * FarmGrid.TileSize - from.x;
            float dz = (kv.Key.y + 0.5f) * FarmGrid.TileSize - from.z;
            float d = dx * dx + dz * dz;
            if (d > range * range) continue;
            if (taken != null && d < bestSqr && taken(kv.Key)) d += TakenPenalty;
            if (d >= bestSqr) continue;
            bestSqr = d;
            best = kv.Key;
            found = true;
        }
        return found;
    }

    /// <summary>How many planted tiles are within range of a point, and the middle of them.</summary>
    public int ServerCropsNear(Vector3 from, float range, out Vector3 centre)
    {
        int n = 0;
        Vector2 sum = Vector2.zero;
        foreach (var kv in serverTiles)
        {
            if (kv.Value.crop == null) continue;
            var p = new Vector2((kv.Key.x + 0.5f) * FarmGrid.TileSize, (kv.Key.y + 0.5f) * FarmGrid.TileSize);
            if ((p - new Vector2(from.x, from.z)).sqrMagnitude > range * range) continue;
            sum += p;
            n++;
        }
        if (n == 0) { centre = from; return 0; }
        sum /= n;
        centre = new Vector3(sum.x, FarmGrid.GroundHeight(sum.x, sum.y), sum.y);
        return n;
    }

    /// <summary>A bot tears the crop out. Nothing is harvested; the soil stays tilled.</summary>
    [Server]
    public void ServerDestroyCrop(Vector2Int tile)
    {
        if (serverTiles.TryGetValue(tile, out ServerTile t) && t.crop != null) ClearCrop(tile, t);
    }

    [Server]
    private void ClearCrop(Vector2Int tile, ServerTile t)
    {
        t.crop = null;
        t.growth = 0f;
        Broadcast(tile);
    }

    private static void RollHarvest(CropDefinition crop, out int produce, out int seeds)
    {
        produce = crop.produce != null
            ? Random.Range(crop.produceMin, Mathf.Max(crop.produceMin, crop.produceMax) + 1) : 0;
        seeds = crop.seedItem != null
            ? Random.Range(crop.seedsMin, Mathf.Max(crop.seedsMin, crop.seedsMax) + 1) : 0;
    }

    [Server]
    private void GiveHarvest(PlayerInventory inv, CropDefinition crop, NetworkConnection conn)
    {
        RollHarvest(crop, out int produce, out int seeds);
        int lost = 0;
        if (produce > 0) lost += inv.ServerAdd(crop.produce, produce);
        if (seeds > 0)   lost += inv.ServerAdd(crop.seedItem, seeds);
        if (lost > 0) Tell(conn, $"Inventory full — {lost} item(s) dropped");
    }

    [Server]
    private bool HoldingTool(NetworkConnection conn, int hotbar, ToolBehaviour tool,
                             out PlayerInventory inv, out ItemDefinition item)
    {
        item = null;
        inv = InventoryOf(conn);
        if (inv == null || hotbar < 0 || hotbar >= PlayerInventory.HotbarSlots) return false;
        item = inv.GetSlot(hotbar)?.item;
        return item != null && item.toolBehaviour == tool;
    }

    [Server]
    private bool InReach(PlayerInventory inv, Vector2Int tile, NetworkConnection conn)
    {
        Vector3 c = FarmGrid.TileCenter(tile);
        Vector3 p = inv.transform.position;
        float flat = Vector2.Distance(new Vector2(p.x, p.z), new Vector2(c.x, c.z));
        if (flat <= playerReach) return true;
        Tell(conn, "Too far away");
        return false;
    }

    private int KeyOf(NetworkConnection conn) => conn != null ? conn.ClientId : -1;

    private int Charges(int key, ItemDefinition can)
    {
        // A can nobody has used yet starts full.
        if (!canCharges.TryGetValue(key, out int c)) c = Mathf.Max(1, can.wateringCanCapacity);
        return c;
    }

    private void SendCan(NetworkConnection conn, int charges, ItemDefinition can)
    {
        if (conn != null) TargetCan(conn, charges, Mathf.Max(1, can.wateringCanCapacity));
    }

    private void Tell(NetworkConnection conn, string text)
    {
        if (conn != null && !string.IsNullOrEmpty(text)) TargetFeedback(conn, text);
    }

    private static PlayerInventory InventoryOf(NetworkConnection conn)
    {
        if (conn == null) return null;
        foreach (NetworkObject nob in conn.Objects)
            if (nob != null && nob.TryGetComponent(out PlayerInventory inv)) return inv;
        return null;
    }

    /// <summary>The nearest chest or vault within range of a point (its container).</summary>
    public static IItemContainer FindContainerNear(Vector3 point, float range)
    {
        BaseBlock b = FindContainerBlockNear(point, range);
        return b != null ? StorageManager.ResolveContainer(b.GetComponent<NetworkObject>()) : null;
    }

    /// <summary>The nearest chest or vault BLOCK within range of a point. Works on clients too.</summary>
    public static BaseBlock FindContainerBlockNear(Vector3 point, float range)
    {
        BaseBlock best = null;
        float bestDist = float.MaxValue;
        var seen = new HashSet<Construct>();

        foreach (Collider col in Physics.OverlapSphere(point, range, LayerMask.GetMask("Block"),
                                                       QueryTriggerInteraction.Collide))
        {
            Construct c = Construct.FromCollider(col);
            if (c == null || !seen.Add(c)) continue;

            foreach (BaseBlock b in c.Blocks)
            {
                if (b == null || !(b is ChestBlock || b is StorageVaultBlock)) continue;
                float d = Vector3.Distance(point, b.transform.position);
                if (d > range + 0.5f || d >= bestDist) continue;

                if (b.GetComponent<NetworkObject>() == null) continue;
                best = b;
                bestDist = d;
            }
        }
        return best;
    }
}
