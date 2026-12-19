// Scripts/Commands/CommandManager.cs
//
// The network side of commands. Lives on the WorldSync object in GameWorld.
//
//   laptop Terminal ──RpcRun(line)──▶ server: who is it? op? cheats? → ServerCommands
//                   ◀─TargetOutput──  one call per printed line
//
// It also owns three small things commands need:
//   • player names — each client says who it is on join (its account name, or
//     "Guest"); the server makes them unique. Ops are stored by these names.
//   • the world clock — the server's time of day is sent to everyone every few
//     seconds and right after "time set", so all players see the same sky.
//   • game rules and the cheats switch, mirrored to clients through SyncVars.
//
// Who may run commands: the host (always), and players the host or the server
// console made operator with "op <name>". World-changing commands also need
// cheats to be on in that world.
using System;
using System.Collections.Generic;
using FishNet.Connection;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using FishNet.Transporting;
using UnityEngine;

public enum LineKind : byte { Info, Ok, Error, Muted, Echo }

public class CommandManager : NetworkBehaviour
{
    public static CommandManager Instance { get; private set; }

    // ── Mirrored to clients ──────────────────────────────────────────────────
    private readonly SyncVar<bool> cheats = new(true);
    private readonly SyncVar<string> rules = new("");

    // ── Client-side view ─────────────────────────────────────────────────────
    /// <summary>The name the server gave this player.</summary>
    public static string LocalName { get; private set; } = "";
    /// <summary>Whether this player is an operator (as last told by the server).</summary>
    public static bool LocalIsOp { get; private set; }
    public static bool CheatsOn => Instance != null ? Instance.cheats.Value : GameRules.AllowCheats;

    /// <summary>A line for the terminal.</summary>
    public static event Action<string, LineKind> Output;
    /// <summary>Name, op status or cheats changed.</summary>
    public static event Action StateChanged;

    // ── Server state ─────────────────────────────────────────────────────────
    private readonly Dictionary<NetworkConnection, string> names = new();

    [Tooltip("Seconds between clock updates to clients.")]
    public float clockSyncSeconds = 3f;
    private float nextClockSync;
    private bool dedicated;

    private void Awake() => Instance = this;
    private void OnDestroy() { if (Instance == this) Instance = null; }

    // ══════════════════════════════════════════════════════════════════════════
    //  Server
    // ══════════════════════════════════════════════════════════════════════════

    public override void OnStartServer()
    {
        dedicated = DedicatedServerBootstrap.IsServerMode();
        if (dedicated) GameRules.LoadServerFile();
        GameRules.Changed += ServerPublish;
        ServerManager.OnRemoteConnectionState += OnRemoteState;
        ServerPublish();
        ServerConsole.Begin();
    }

    public override void OnStopServer()
    {
        GameRules.Changed -= ServerPublish;
        if (ServerManager != null) ServerManager.OnRemoteConnectionState -= OnRemoteState;
        names.Clear();
    }

    private void OnRemoteState(NetworkConnection conn, RemoteConnectionStateArgs args)
    {
        if (args.ConnectionState == RemoteConnectionState.Stopped) names.Remove(conn);
    }

    private void ServerPublish()
    {
        if (!IsServerInitialized) return;
        cheats.Value = GameRules.AllowCheats;
        rules.Value = GameRules.Serialize();
        if (dedicated) GameRules.SaveServerFile();
        foreach (var kv in names) TargetState(kv.Key, kv.Value, IsOp(kv.Key));
        ApplyRulesLocally();
    }

    private void Update()
    {
        ApplyRulesLocally();

        if (!IsServerInitialized) return;
        if (Time.unscaledTime >= nextClockSync)
        {
            nextClockSync = Time.unscaledTime + Mathf.Max(0.5f, clockSyncSeconds);
            ServerSendClock();
        }
    }

    /// <summary>Rules that act on this machine: the day clock.</summary>
    private static void ApplyRulesLocally()
    {
        DayNightCycle day = DayNightCycle.Instance;
        if (day == null || WallpaperWorld.IsActive) return;
        day.play = GameRules.Bool(GameRules.DoDaylightCycle);
        day.dayLengthSeconds = GameRules.Get(GameRules.DayLength);
    }

    public void ServerSendClock()
    {
        DayNightCycle day = DayNightCycle.Instance;
        if (day != null && IsServerInitialized) ObserversClock(day.timeOfDay);
    }

    [Server]
    public void ServerSetTime(float time01)
    {
        DayNightCycle day = DayNightCycle.Instance;
        if (day == null) return;
        day.timeOfDay = Mathf.Repeat(time01, 1f);
        ServerSendClock();
    }

    // ── Names and permission ─────────────────────────────────────────────────

    public string NameOf(NetworkConnection conn)
    {
        if (conn == null) return "Server";
        return names.TryGetValue(conn, out string n) ? n : $"Player{conn.ClientId}";
    }

    public bool IsHost(NetworkConnection conn) => conn != null && conn.IsLocalClient;

    public bool IsOp(NetworkConnection conn) =>
        conn == null || IsHost(conn) || GameRules.Ops.Contains(NameOf(conn));

    public IEnumerable<KeyValuePair<NetworkConnection, string>> Players => names;

    /// <summary>Online player by name (exact first, then a unique prefix).</summary>
    public NetworkConnection FindPlayer(string name)
    {
        NetworkConnection prefix = null;
        int prefixCount = 0;
        foreach (var kv in names)
        {
            if (string.Equals(kv.Value, name, StringComparison.OrdinalIgnoreCase)) return kv.Key;
            if (kv.Value.StartsWith(name, StringComparison.OrdinalIgnoreCase)) { prefix = kv.Key; prefixCount++; }
        }
        return prefixCount == 1 ? prefix : null;
    }

    private static string Clean(string raw)
    {
        var sb = new System.Text.StringBuilder();
        foreach (char c in raw ?? "")
            if (char.IsLetterOrDigit(c) || c == '_' || c == '-') sb.Append(c);
        string s = sb.ToString();
        if (s.Length > 16) s = s.Substring(0, 16);
        return s.Length == 0 ? "Player" : s;
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcHello(string wanted, NetworkConnection conn = null)
    {
        if (conn == null) return;
        string baseName = Clean(wanted), name = baseName;
        for (int i = 2; ; i++)
        {
            bool taken = false;
            foreach (var kv in names)
                if (kv.Key != conn && string.Equals(kv.Value, name, StringComparison.OrdinalIgnoreCase)) { taken = true; break; }
            if (!taken) break;
            name = baseName + i;
        }
        names[conn] = name;
        TargetState(conn, name, IsOp(conn));
        DayNightCycle day = DayNightCycle.Instance;
        if (day != null) TargetClock(conn, day.timeOfDay);
        Debug.Log($"[Commands] {name} joined{(IsOp(conn) ? " (op)" : "")}.");
    }

    /// <summary>Tell a player their op status changed (after op / deop).</summary>
    [Server]
    public void ServerRefresh(NetworkConnection conn)
    {
        if (conn != null && names.ContainsKey(conn)) TargetState(conn, NameOf(conn), IsOp(conn));
    }

    // ── Running a line ───────────────────────────────────────────────────────

    [ServerRpc(RequireOwnership = false)]
    private void RpcRun(string line, NetworkConnection conn = null)
    {
        if (conn == null || string.IsNullOrWhiteSpace(line)) return;
        if (line.Length > 400) line = line.Substring(0, 400);
        if (!names.ContainsKey(conn)) RpcHelloFallback(conn);

        var ctx = new CommandContext(this, conn, (text, kind) => TargetOutput(conn, text, kind));
        Debug.Log($"[Commands] {ctx.Name}: {line}");
        ServerCommands.Run(ctx, line);
    }

    private void RpcHelloFallback(NetworkConnection conn) => names[conn] = $"Player{conn.ClientId}";

    // ══════════════════════════════════════════════════════════════════════════
    //  Client
    // ══════════════════════════════════════════════════════════════════════════

    public override void OnStartClient()
    {
        cheats.OnChange += OnCheatsChanged;
        rules.OnChange += OnRulesChanged;
        if (!IsServerInitialized) GameRules.ApplyFromServer(rules.Value);
        RpcHello(WantedName());
    }

    public override void OnStopClient()
    {
        cheats.OnChange -= OnCheatsChanged;
        rules.OnChange -= OnRulesChanged;
        LocalName = "";
        LocalIsOp = false;
    }

    private static string WantedName()
    {
        var s = FarmOS.Shell.AccountServices.Auth?.Current;
        return s != null && !string.IsNullOrWhiteSpace(s.Username) ? s.Username : "Guest";
    }

    private void OnCheatsChanged(bool prev, bool next, bool asServer) { if (!asServer) StateChanged?.Invoke(); }

    private void OnRulesChanged(string prev, string next, bool asServer)
    {
        if (asServer) return;
        if (!IsServerInitialized) GameRules.ApplyFromServer(next);   // the host already has the truth
        StateChanged?.Invoke();
    }

    /// <summary>Client: send a line to the server.</summary>
    public void Run(string line)
    {
        if (!IsClientInitialized) { Output?.Invoke("Not connected to a world.", LineKind.Error); return; }
        RpcRun(line);
    }

    [TargetRpc]
    private void TargetOutput(NetworkConnection conn, string text, LineKind kind) => Output?.Invoke(text, kind);

    [TargetRpc]
    private void TargetState(NetworkConnection conn, string name, bool isOp)
    {
        LocalName = name;
        LocalIsOp = isOp;
        StateChanged?.Invoke();
    }

    [ObserversRpc]
    private void ObserversClock(float time01) => ApplyClock(time01);

    [TargetRpc]
    private void TargetClock(NetworkConnection conn, float time01) => ApplyClock(time01);

    private void ApplyClock(float time01)
    {
        if (IsServerInitialized) return;   // the host's clock is the source
        DayNightCycle day = DayNightCycle.Instance;
        if (day == null || WallpaperWorld.IsActive) return;
        float diff = Mathf.Abs(Mathf.DeltaAngle(day.timeOfDay * 360f, time01 * 360f)) / 360f;
        if (diff > 0.002f) day.timeOfDay = Mathf.Repeat(time01, 1f);
    }

    // ── Effects that have to happen on the player's own machine ──────────────

    [TargetRpc]
    public void TargetTeleport(NetworkConnection conn, Vector3 position)
    {
        PlayerController pc = PlayerHealth.Local != null ? PlayerHealth.Local.GetComponent<PlayerController>() : null;
        if (pc == null) return;
        if (pc.IsSeated) { Output?.Invoke("Get out of the seat to be teleported.", LineKind.Error); return; }
        pc.Teleport(position, pc.transform.eulerAngles.y);
    }

    [TargetRpc]
    public void TargetUnlockAll(NetworkConnection conn)
    {
        foreach (FarmOS.UnlockDef d in FarmOS.UnlockManager.Definitions) FarmOS.UnlockManager.Unlock(d.Id);
    }

    [TargetRpc]
    public void TargetCharge(NetworkConnection conn) => FarmOS.LaptopBattery.Set(1f);
}

/// <summary>Who ran a command and where its output goes.</summary>
public sealed class CommandContext
{
    public readonly CommandManager Manager;
    /// <summary>null when the command came from the server console.</summary>
    public readonly NetworkConnection Conn;
    private readonly Action<string, LineKind> write;

    public CommandContext(CommandManager manager, NetworkConnection conn, Action<string, LineKind> write)
    { Manager = manager; Conn = conn; this.write = write; }

    public bool IsConsole => Conn == null;
    public string Name => Manager != null ? Manager.NameOf(Conn) : "Server";
    public bool IsOp => Manager == null || Manager.IsOp(Conn);
    public bool IsHostOrConsole => Conn == null || (Manager != null && Manager.IsHost(Conn));

    public void Reply(string text) => write(text, LineKind.Info);
    public void Ok(string text)    => write(text, LineKind.Ok);
    public void Error(string text) => write(text, LineKind.Error);
    public void Muted(string text) => write(text, LineKind.Muted);
}
