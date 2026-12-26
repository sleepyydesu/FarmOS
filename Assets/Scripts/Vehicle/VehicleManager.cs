// Scripts/Vehicle/VehicleManager.cs
//
// Central, server-authoritative gateway for everything vehicle-related:
//   • Connector tool wiring   (connect / disconnect parts)
//   • Seat enter / exit + drive input forwarding
//   • Lift placement / height / release / pickup
//
// Lives on the same scene GameObject as BlockPlacer (added by the
// FarmOS ▸ Setup Vehicle System editor menu). Mirrors BlockPlacer's pattern:
// clients call ServerRpcs, the server validates, applies, and replicates
// state changes to all clients via ObserversRpcs.
using System.Collections.Generic;
using FishNet.Connection;
using FishNet.Object;
using UnityEngine;

public class VehicleManager : NetworkBehaviour
{
    public static VehicleManager Instance { get; private set; }

    [Header("Prefabs")]
    [Tooltip("Lift prefab (needs NetworkObject + LiftController). Set by the setup menu.")]
    public NetworkObject liftPrefab;

    private void Awake() => Instance = this;

    // ══════════════════════════════════════════════════════════════════════════
    //  Connector tool
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>Client entry point. Connects two parts, or disconnects them if already wired.</summary>
    public void RequestToggleConnection(VehiclePart a, VehiclePart b)
    {
        if (TryGetNob(a, out var na) && TryGetNob(b, out var nb))
            RpcRequestToggleConnection(na, nb);
    }

    /// <summary>Client entry point. Removes every connection on a part.</summary>
    public void RequestClearConnections(VehiclePart part)
    {
        if (TryGetNob(part, out var nob))
            RpcRequestClearConnections(nob);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcRequestToggleConnection(NetworkObject a, NetworkObject b,
                                            NetworkConnection conn = null)
    {
        VehiclePart pa = GetPart(a);
        VehiclePart pb = GetPart(b);
        if (pa == null || pb == null || pa == pb) return;

        if (pa.IsConnectedTo(pb))
        {
            // Disconnecting is always allowed, whatever the wire spans.
            pa.RemoveConnection(pb);

            // A port wire IS the dock: cutting it has to let the vehicle go, or
            // the FixedJoint outlives the thing that justified it.
            if (pa is FluidPortBlock fa && pb is FluidPortBlock fb) FluidDock.Drop(fa, fb);

            ObserversApplyDisconnect(a, b);
        }
        // Connecting: any two parts of the same creation, no distance limit —
        // plus the one deliberate exception, two fluid ports on DIFFERENT
        // creations, which is what a dock link means.
        else if ((VehiclePart.SameCreation(pa, pb) || FluidPortBlock.IsDockPair(pa, pb))
                 && pa.CanConnectTo(pb) && pb.CanConnectTo(pa))
        {
            pa.AddConnection(pb);
            ObserversApplyConnect(a, b);
        }
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcRequestClearConnections(NetworkObject nob, NetworkConnection conn = null)
    {
        VehiclePart part = GetPart(nob);
        if (part == null) return;

        if (part is FluidPortBlock port) FluidDock.DropAllInvolving(port);

        part.ClearConnections();
        ObserversApplyClearConnections(nob);
    }

    /// <summary>
    /// Wires two parts server-side, for the save system.
    ///
    /// Goes through the same AddConnection + ObserversApplyConnect pair the
    /// Connector tool uses, so a loaded vehicle is wired on every client exactly
    /// as a hand-built one is — rather than only on the host, which would look
    /// like it worked right up until someone else joined.
    ///
    /// It does NOT re-run the SameCreation check. The saved graph was already
    /// validated when the player built it, and at restore time the joints that
    /// define creation membership have not been refreshed yet, so the check
    /// would reject wires that are perfectly legitimate.
    /// </summary>
    [Server]
    public void ServerRestoreConnection(VehiclePart a, VehiclePart b)
    {
        if (a == null || b == null || a == b) return;
        if (a.IsConnectedTo(b)) return;

        // The rules changed since some worlds were saved (solar panel to solar panel).
        if (!a.CanConnectTo(b) || !b.CanConnectTo(a)) return;

        a.AddConnection(b);

        if (TryGetNob(a, out var na) && TryGetNob(b, out var nb))
            ObserversApplyConnect(na, nb);
    }

    // ── Wires whose two ends have come apart ──────────────────────────────────

    private float nextWireCheck;
    private HashSet<(VehiclePart, VehiclePart)> looseBefore = new(), looseNow = new();

    /// <summary>
    /// Server, twice a second: a wire only exists inside one creation, so when a
    /// block is removed, a bearing breaks or a piece is smashed off, the wires
    /// between the two halves come out. A wire has to be loose on two checks in
    /// a row, so a build that is being re-sorted for a moment keeps its wiring.
    /// Fluid port to fluid port is the docking link between two vehicles and stays.
    /// </summary>
    private void Update()
    {
        if (!IsServerInitialized || Time.time < nextWireCheck || WorldDeltas.Restoring) return;
        nextWireCheck = Time.time + 0.5f;

        looseNow.Clear();
        foreach (VehiclePart p in VehiclePart.All)
        {
            if (p == null || p.construct == null) continue;
            foreach (VehiclePart c in p.connections)
            {
                if (c == null || c.construct == null || c.construct == p.construct || looseNow.Contains((c, p))) continue;
                if (p is FluidPortBlock && c is FluidPortBlock) continue;
                if (!VehiclePart.SameCreation(p, c)) looseNow.Add((p, c));
            }
        }
        foreach (var (a, b) in looseNow)
            if (looseBefore.Contains((a, b)) || looseBefore.Contains((b, a))) ServerDisconnect(a, b);
        (looseBefore, looseNow) = (looseNow, looseBefore);
    }

    /// <summary>Server: cut one wire.</summary>
    [Server]
    public void ServerDisconnect(VehiclePart a, VehiclePart b)
    {
        if (a == null || b == null || !a.IsConnectedTo(b)) return;
        a.RemoveConnection(b);
        if (TryGetNob(a, out var na) && TryGetNob(b, out var nb)) ObserversApplyDisconnect(na, nb);
    }

    [ObserversRpc(ExcludeServer = true)]
    private void ObserversApplyConnect(NetworkObject a, NetworkObject b)
    {
        VehiclePart pa = GetPart(a), pb = GetPart(b);
        if (pa != null && pb != null) pa.AddConnection(pb);
    }

    [ObserversRpc(ExcludeServer = true)]
    private void ObserversApplyDisconnect(NetworkObject a, NetworkObject b)
    {
        VehiclePart pa = GetPart(a), pb = GetPart(b);
        if (pa != null && pb != null) pa.RemoveConnection(pb);
    }

    [ObserversRpc(ExcludeServer = true)]
    private void ObserversApplyClearConnections(NetworkObject nob) =>
        GetPart(nob)?.ClearConnections();

    // ══════════════════════════════════════════════════════════════════════════
    //  Driver seat
    // ══════════════════════════════════════════════════════════════════════════

    public void RequestEnterSeat(DriverSeatBlock seat)
    {
        if (TryGetNob(seat, out var nob)) RpcRequestEnterSeat(nob);
    }

    public void RequestExitSeat(DriverSeatBlock seat)
    {
        if (TryGetNob(seat, out var nob)) RpcRequestExitSeat(nob);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcRequestEnterSeat(NetworkObject seatNob, NetworkConnection conn = null)
    {
        DriverSeatBlock seat = GetSeat(seatNob);
        NetworkObject player = GetPlayerObject(conn);
        if (seat == null || player == null) return;
        if (seat.IsOccupied) return;

        seat.SetOccupant(player);
        ObserversApplySeatOccupant(seatNob, player);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcRequestExitSeat(NetworkObject seatNob, NetworkConnection conn = null)
    {
        DriverSeatBlock seat = GetSeat(seatNob);
        NetworkObject player = GetPlayerObject(conn);
        if (seat == null || player == null) return;
        if (seat.Occupant != player) return;   // only the sitter may exit themselves

        seat.ClearOccupant();
        ObserversApplySeatOccupant(seatNob, null);
        ServerReleaseButtons(seat);
    }

    /// <summary>Server-side: kick the occupant out (seat destroyed, etc.).</summary>
    [Server]
    public void ServerForceExit(DriverSeatBlock seat)
    {
        if (seat == null || !seat.IsOccupied) return;
        if (!TryGetNob(seat, out var nob)) return;

        seat.ClearOccupant();
        ObserversApplySeatOccupant(nob, null);
        ServerReleaseButtons(seat);
    }

    [ObserversRpc(ExcludeServer = true)]
    private void ObserversApplySeatOccupant(NetworkObject seatNob, NetworkObject player)
    {
        DriverSeatBlock seat = GetSeat(seatNob);
        if (seat == null) return;

        if (player != null) seat.SetOccupant(player);
        else seat.ClearOccupant();
    }

    // ── Drive input ───────────────────────────────────────────────────────────

    private Vector2 lastSentInput;
    private bool lastSentBrake;
    private float lastSendTime;

    /// <summary>Owner client: forward drive input to the server (only when it changes, plus a heartbeat).</summary>
    public void SendDriveInput(DriverSeatBlock seat, Vector2 input, bool brake)
    {
        if (seat == null || !TryGetNob(seat, out var nob)) return;

        bool changed = (input - lastSentInput).sqrMagnitude > 0.0004f || brake != lastSentBrake;
        if (!changed && Time.unscaledTime - lastSendTime < 0.25f) return;

        lastSentInput = input;
        lastSentBrake = brake;
        lastSendTime = Time.unscaledTime;
        RpcDriveInput(nob, input, brake);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcDriveInput(NetworkObject seatNob, Vector2 input, bool brake,
                               NetworkConnection conn = null)
    {
        DriverSeatBlock seat = GetSeat(seatNob);
        NetworkObject player = GetPlayerObject(conn);
        if (seat == null || player == null || seat.Occupant != player) return;

        seat.SetDriveInput(input, brake);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Engine settings & fuel (F-menu)
    // ══════════════════════════════════════════════════════════════════════════

    public void RequestSetEnginePower(EngineBlock engine, int level)
    {
        if (TryGetNob(engine, out var nob)) RpcRequestSetEnginePower(nob, level);
    }

    /// <summary>Top up an engine's own onboard tank (F-menu).</summary>
    public void RequestRefillEngine(EngineBlock engine)
    {
        if (TryGetNob(engine, out var nob)) RpcRequestRefillEngine(nob);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcRequestSetEnginePower(NetworkObject engineNob, int level,
                                          NetworkConnection conn = null)
    {
        if (engineNob == null || !engineNob.TryGetComponent(out EngineBlock engine)) return;

        engine.SetPowerLevel(level);
        ObserversApplyEnginePower(engineNob, engine.powerLevel);
    }

    /// <summary>Server: tell every client an engine's level (used after loading a save).</summary>
    public void ServerSyncEnginePower(EngineBlock engine)
    {
        if (!IsServerInitialized || engine == null) return;
        if (TryGetNob(engine, out var nob)) ObserversApplyEnginePower(nob, engine.powerLevel);
    }

    [ObserversRpc(ExcludeServer = true)]
    private void ObserversApplyEnginePower(NetworkObject engineNob, int level)
    {
        if (engineNob != null && engineNob.TryGetComponent(out EngineBlock engine))
            engine.SetPowerLevel(level);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcRequestRefillEngine(NetworkObject engineNob, NetworkConnection conn = null)
    {
        if (engineNob == null || !engineNob.TryGetComponent(out EngineBlock engine) || !engine.BurnsFluid) return;

        // Placeholder: free refill. Later: this should cost fuel from a tank.
        engine.AddInternalFuel(engine.internalFuelCapacity);
        ObserversSetEngineFuel(engineNob, engine.internalFuel);
    }

    // Fuel containers are gone — a tank is a FluidTankBlock now and its contents
    // sync through FluidManager, which sends one payload per merged tank instead
    // of one per block.

    /// <summary>Server-side: mirror an engine's onboard fuel to all clients.</summary>
    [Server]
    public void ServerBroadcastEngineFuel(EngineBlock engine)
    {
        if (TryGetNob(engine, out var nob)) ObserversSetEngineFuel(nob, engine.internalFuel);
    }

    [ObserversRpc(ExcludeServer = true)]
    private void ObserversSetEngineFuel(NetworkObject engineNob, float value)
    {
        if (engineNob != null && engineNob.TryGetComponent(out EngineBlock engine))
            engine.SetInternalFuelClient(value);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Switches & buttons
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>Client: a key or F went down (pressed = true) or came up (false) on a control.</summary>
    public void RequestControl(ControlBlock control, bool pressed)
    {
        if (TryGetNob(control, out var nob)) RpcRequestControl(nob, pressed);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcRequestControl(NetworkObject nob, bool pressed, NetworkConnection conn = null)
    {
        if (nob == null || !nob.TryGetComponent(out ControlBlock control)) return;
        NetworkObject player = GetPlayerObject(conn);
        if (player == null) return;

        // From the seat it's wired to, or standing next to it.
        bool seated = false;
        foreach (VehiclePart p in control.connections)
            if (p is DriverSeatBlock seat && seat.Occupant == player) { seated = true; break; }
        bool near = Vector3.Distance(player.transform.position, control.transform.position) < 8f;
        if (!seated && !near) return;

        bool on = control.momentary ? pressed : pressed ? !control.IsOn : control.IsOn;
        ServerSetControl(control, on);
    }

    /// <summary>Server: set a control and tell everyone.</summary>
    [Server]
    public void ServerSetControl(ControlBlock control, bool on)
    {
        if (control == null) return;
        control.SetOn(on);
        if (TryGetNob(control, out var nob)) ObserversApplyControl(nob, on);
    }

    /// <summary>Getting up lets go of every button the seat's keys were holding.</summary>
    [Server]
    private void ServerReleaseButtons(DriverSeatBlock seat)
    {
        if (seat == null) return;
        foreach (VehiclePart p in seat.connections)
            if (p is ControlBlock c && c.momentary && c.IsOn) ServerSetControl(c, false);
    }

    [ObserversRpc(ExcludeServer = true)]
    private void ObserversApplyControl(NetworkObject nob, bool on)
    {
        if (nob != null && nob.TryGetComponent(out ControlBlock control)) control.SetOn(on);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Suspension stiffness (F-menu)
    // ══════════════════════════════════════════════════════════════════════════

    public void RequestSetSuspension(SuspensionBlock suspension, int level)
    {
        if (TryGetNob(suspension, out var nob)) RpcRequestSetSuspension(nob, level);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcRequestSetSuspension(NetworkObject nob, int level, NetworkConnection conn = null)
    {
        if (nob == null || !nob.TryGetComponent(out SuspensionBlock s)) return;
        s.SetStiffnessLevel(level);
        ObserversApplySuspension(nob, s.stiffnessLevel);
    }

    /// <summary>Server: tell every client a suspension's level (used after loading a save).</summary>
    public void ServerSyncSuspension(SuspensionBlock s)
    {
        if (!IsServerInitialized || s == null) return;
        if (TryGetNob(s, out var nob)) ObserversApplySuspension(nob, s.stiffnessLevel);
    }

    [ObserversRpc(ExcludeServer = true)]
    private void ObserversApplySuspension(NetworkObject nob, int level)
    {
        if (nob != null && nob.TryGetComponent(out SuspensionBlock s)) s.SetStiffnessLevel(level);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Lift
    // ══════════════════════════════════════════════════════════════════════════

    public void RequestPlaceLift(Vector3 groundPos, BaseBlock targetBlock)
    {
        NetworkObject targetNob = null;
        if (targetBlock != null) targetBlock.TryGetComponent(out targetNob);
        RpcRequestPlaceLift(groundPos, targetNob);
    }

    public void RequestLiftInteract(LiftController lift)
    {
        if (TryGetNob(lift, out var nob)) RpcRequestLiftInteract(nob);
    }

    public void RequestAdjustLift(LiftController lift, int delta)
    {
        if (TryGetNob(lift, out var nob)) RpcRequestAdjustLift(nob, delta);
    }

    public void RequestRemoveLift(LiftController lift)
    {
        if (TryGetNob(lift, out var nob)) RpcRequestRemoveLift(nob);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcRequestPlaceLift(Vector3 groundPos, NetworkObject targetNob,
                                     NetworkConnection conn = null)
    {
        if (liftPrefab == null)
        {
            Debug.LogError("[VehicleManager] liftPrefab not assigned.");
            return;
        }

        // One lift per player: the old one is released and despawned first.
        NetworkObject player = GetPlayerObject(conn);
        ServerRemoveLiftsOwnedBy(player);

        // snap to terrain height so the lift always stands on the ground
        if (TerrainManager.Instance != null)
            groundPos.y = TerrainManager.Instance.SampleHeight(groundPos.x, groundPos.z);

        NetworkObject nob = Instantiate(liftPrefab, groundPos, Quaternion.identity);
        ServerManager.Spawn(nob);

        if (!nob.TryGetComponent(out LiftController lift)) return;

        lift.OwnerPlayer = player;

        if (targetNob != null && targetNob.TryGetComponent(out BaseBlock block))
            lift.ServerCapture(block);
    }

    /// <summary>Releases and despawns every lift belonging to this player.</summary>
    [Server]
    private void ServerRemoveLiftsOwnedBy(NetworkObject player)
    {
        if (player == null) return;

        foreach (var lift in FindObjectsByType<LiftController>(FindObjectsSortMode.None))
        {
            if (lift == null || lift.OwnerPlayer != player) continue;

            lift.ServerRelease();

            if (lift.TryGetComponent(out NetworkObject nob) && nob.IsSpawned)
                ServerManager.Despawn(nob);
        }
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcRequestLiftInteract(NetworkObject liftNob, NetworkConnection conn = null)
    {
        if (liftNob != null && liftNob.TryGetComponent(out LiftController lift))
            lift.ServerToggleHold();
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcRequestAdjustLift(NetworkObject liftNob, int delta,
                                      NetworkConnection conn = null)
    {
        if (liftNob != null && liftNob.TryGetComponent(out LiftController lift))
            lift.ServerAdjustLevel(delta);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcRequestRemoveLift(NetworkObject liftNob, NetworkConnection conn = null)
    {
        if (liftNob == null || !liftNob.TryGetComponent(out LiftController lift)) return;

        lift.ServerRelease();
        ServerManager.Despawn(liftNob);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Helpers
    // ══════════════════════════════════════════════════════════════════════════

    private static bool TryGetNob(Component c, out NetworkObject nob)
    {
        nob = null;
        return c != null && c.TryGetComponent(out nob);
    }

    private static VehiclePart GetPart(NetworkObject nob) =>
        nob != null ? nob.GetComponent<VehiclePart>() : null;

    private static DriverSeatBlock GetSeat(NetworkObject nob) =>
        nob != null ? nob.GetComponent<DriverSeatBlock>() : null;

    /// <summary>The player object of the sending connection (host calls have conn == null).</summary>
    private static NetworkObject GetPlayerObject(NetworkConnection conn)
    {
        if (conn == null)
        {
            PlayerController local = PlayerController.Instance;
            return local != null ? local.GetComponent<NetworkObject>() : null;
        }

        foreach (var obj in conn.Objects)
            if (obj.GetComponent<PlayerController>() != null)
                return obj;
        return null;
    }
}
