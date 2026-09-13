// Scripts/Debug/CreativeMode.cs
//
// Press G to toggle creative mode. Replaces DebugItemGiver, which dumped every
// registered item into your inventory once and had no way back.
//
// The difference that matters is REVERSIBILITY. The old G was a one-way door:
// after pressing it your inventory was forty slots of debug items and whatever
// you had been carrying was gone. This snapshots the inventory on the way in and
// puts it back on the way out, so it is a mode you can visit rather than a
// decision you have to reload a save to undo.
//
// Placing blocks is already free — BlockPlacer has never consumed the held item —
// so creative today means "every item, in infinite stacks". When placement does
// start costing, IsCreative(connection) is the flag to check.
using System.Collections.Generic;
using FishNet.Connection;
using FishNet.Object;
using UnityEngine;
using UnityEngine.InputSystem;

public class CreativeMode : NetworkBehaviour
{
    public static CreativeMode Instance { get; private set; }

    [Tooltip("Stack size handed out per item in creative. Topped back up as it is spent.")]
    [Min(1)] public int creativeStackSize = 999;

    [Tooltip("Show the CREATIVE badge on screen while it is on.")]
    public bool showBadge = true;

    /// <summary>True when the LOCAL player is in creative. Mirrored from the server.</summary>
    public static bool IsActiveLocally { get; private set; }

    // Server state: who is in creative, and what they were carrying before.
    private readonly Dictionary<NetworkConnection, NetworkItemStack[]> saved = new();

    private void Awake() => Instance = this;

    public bool IsCreative(NetworkConnection conn) => conn != null && saved.ContainsKey(conn);

    // ── Input (client) ────────────────────────────────────────────────────────

    private void Update()
    {
        if (!IsClientInitialized) return;
        if (Keyboard.current == null || !Keyboard.current.gKey.wasPressedThisFrame) return;

        // G is a normal letter: never steal it from a text field or the laptop.
        if (LaptopUI.IsOpen || InventorySystem.IsSearchFocused) return;

        RpcRequestToggle();
    }

    // ── Server ────────────────────────────────────────────────────────────────

    [ServerRpc(RequireOwnership = false)]
    private void RpcRequestToggle(NetworkConnection conn = null)
    {
        PlayerInventory inv = InventoryOf(conn);
        if (inv == null || conn == null) return;

        if (saved.ContainsKey(conn)) ServerExit(conn, inv);
        else ServerEnter(conn, inv);
    }

    [Server]
    private void ServerEnter(NetworkConnection conn, PlayerInventory inv)
    {
        saved[conn] = inv.ServerSnapshot();

        inv.ServerClearAll();
        int granted = FillWithEverything(inv);

        TargetSetCreative(conn, true, granted);
    }

    [Server]
    private void ServerExit(NetworkConnection conn, PlayerInventory inv)
    {
        if (saved.TryGetValue(conn, out var snapshot)) inv.ServerRestore(snapshot);
        saved.Remove(conn);

        TargetSetCreative(conn, false, 0);
    }

    /// <summary>
    /// One stack of every registered item, in registry order. Returns how many
    /// made it in — the inventory is forty slots, and if the registry outgrows
    /// that the player deserves to be told rather than left wondering which
    /// items are missing.
    /// </summary>
    [Server]
    private int FillWithEverything(PlayerInventory inv)
    {
        ItemRegistry registry = ItemRegistry.Instance;
        if (registry == null) return 0;

        int granted = 0, skipped = 0;

        foreach (ItemDefinition item in registry.items)
        {
            if (item == null) continue;

            // Non-stackables (the Connector and Lift tools) get exactly one.
            int want = item.MaxStack <= 1 ? 1 : Mathf.Min(creativeStackSize, item.MaxStack);

            if (inv.ServerAdd(item, want) == want) skipped++;
            else granted++;
        }

        if (skipped > 0)
            Debug.LogWarning($"[CreativeMode] Inventory is full — {skipped} item type(s) " +
                             $"did not fit. Raise PlayerInventory.BackpackSlots or trim the registry.");

        return granted;
    }

    /// <summary>Tops creative stacks back up. Harmless today; matters once placing costs.</summary>
    [Server]
    private void ServerTopUp()
    {
        foreach (var kv in saved)
        {
            PlayerInventory inv = InventoryOf(kv.Key);
            if (inv != null) FillWithEverything(inv);
        }
    }

    private float nextTopUp;

    private void FixedUpdate()
    {
        if (!IsServerInitialized || saved.Count == 0) return;
        if (Time.time < nextTopUp) return;

        nextTopUp = Time.time + 2f;
        ServerTopUp();
    }

    public override void OnStopServer()
    {
        base.OnStopServer();
        saved.Clear();
    }

    // ── Client mirror ─────────────────────────────────────────────────────────

    [TargetRpc]
    private void TargetSetCreative(NetworkConnection conn, bool active, int itemCount)
    {
        IsActiveLocally = active;
        Debug.Log(active
            ? $"[CreativeMode] ON — {itemCount} item types in your inventory. G to leave."
            : "[CreativeMode] OFF — your inventory is back as it was.");
    }

    private void OnGUI()
    {
        if (!showBadge || !IsActiveLocally) return;

        var style = new GUIStyle(GUI.skin.label)
        {
            fontSize = 16,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
        };

        var rect = new Rect(Screen.width * 0.5f - 90f, 8f, 180f, 24f);
        GUI.Box(rect, GUIContent.none);
        GUI.color = new Color(0.55f, 1f, 0.6f);
        GUI.Label(rect, "CREATIVE  (G)", style);
        GUI.color = Color.white;
    }

    // ══════════════════════════════════════════════════════════════════════════

    private static PlayerInventory InventoryOf(NetworkConnection conn)
    {
        if (conn == null) return null;
        foreach (NetworkObject nob in conn.Objects)
            if (nob != null && nob.TryGetComponent(out PlayerInventory inv)) return inv;
        return null;
    }
}
