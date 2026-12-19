// Scripts/Debug/CreativeMode.cs
//
// Press G to toggle creative mode.
//
// ── WHAT CHANGED, AND WHY ─────────────────────────────────────────────────────
//
// The first version dumped the whole registry into your inventory. The second
// snapshotted your inventory first so it was at least reversible. Both were the
// same mistake: they treated "every item in the game" as something that has to
// physically occupy inventory slots.
//
// It does not fit (the registry is already bigger than forty slots), and the
// top-up tick that kept the stacks full would refill the first EMPTY slot from
// the top of the registry — so the moment you dragged something out, a wood
// block appeared where your empty slot should have been. That bug was not a
// tuning problem; it was the design.
//
// Creative is now a FLAG. The catalogue lives in the inventory window as a
// scrollable list (see CreativeCatalog / InventoryUI), the player's own slots are
// left exactly as they were, and taking an item is a request for a stack rather
// than a side effect of a refill loop. Turning creative off leaves whatever you
// took — which is what you wanted, or you would not have taken it.
using System.Collections.Generic;
using FishNet.Connection;
using FishNet.Object;
using UnityEngine;
using UnityEngine.InputSystem;

public class CreativeMode : NetworkBehaviour
{
    public static CreativeMode Instance { get; private set; }

    [Tooltip("Show the CREATIVE badge on screen while it is on.")]
    public bool showBadge = true;

    /// <summary>True when the LOCAL player is in creative. Mirrored from the server.</summary>
    public static bool IsActiveLocally { get; private set; }

    /// <summary>Raised on the local client when creative is switched on or off.</summary>
    public static event System.Action LocalStateChanged;

    // Server state: who is in creative.
    private readonly HashSet<NetworkConnection> active = new();

    private void Awake() => Instance = this;

    public bool IsCreative(NetworkConnection conn) => conn != null && active.Contains(conn);

    // ── Input (client) ────────────────────────────────────────────────────────

    private bool wallpaperRequested;

    private void Update()
    {
        if (!IsClientInitialized) return;

        // The wallpaper world is always creative: ask once when the player is
        // in, and don't let G turn it off there.
        if (WallpaperWorld.IsActive)
        {
            if (!IsActiveLocally && !wallpaperRequested && PlayerInventory.LocalInstance != null)
            {
                wallpaperRequested = true;
                RpcRequestToggle();
            }
            return;
        }

        if (Keyboard.current == null || !Keyboard.current.gKey.wasPressedThisFrame) return;

        // G is a normal letter: never steal it from a text field or the laptop.
        if (LaptopUI.IsOpen || InventorySystem.IsSearchFocused) return;

        RpcRequestToggle();
    }

    // ── Server ────────────────────────────────────────────────────────────────

    [ServerRpc(RequireOwnership = false)]
    private void RpcRequestToggle(NetworkConnection conn = null)
    {
        if (conn == null) return;

        bool nowActive;
        if (active.Contains(conn)) { active.Remove(conn); nowActive = false; }
        else                       { active.Add(conn);    nowActive = true;  }

        TargetSetCreative(conn, nowActive);
    }

    /// <summary>Server: put a player in or out of creative (the gamemode command).</summary>
    [Server]
    public void ServerSetCreative(NetworkConnection conn, bool on)
    {
        if (conn == null) return;
        if (on) active.Add(conn); else active.Remove(conn);
        TargetSetCreative(conn, on);
    }

    /// <summary>
    /// Hands the player a stack from the catalogue, onto their cursor.
    ///
    /// Validated server-side against the registry AND against creative actually
    /// being on for that connection — a client asking for a free stack is exactly
    /// the request you would expect someone to try sending by hand.
    /// </summary>
    public void RequestGrant(ItemDefinition item)
    {
        string id = ItemRegistry.Instance?.GetId(item);
        if (!string.IsNullOrEmpty(id)) RpcRequestGrant(id);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcRequestGrant(string itemId, NetworkConnection conn = null)
    {
        if (conn == null || !active.Contains(conn)) return;

        ItemDefinition item = ItemRegistry.Instance?.Get(itemId);
        if (item == null) return;

        PlayerInventory inv = InventoryOf(conn);
        if (inv == null) return;

        // Straight onto the cursor, so picking from the catalogue behaves like
        // picking up a stack: you are holding it, and you put it where you want.
        // If something is already on the cursor it goes home first rather than
        // being overwritten — losing a stack to a misclick is not acceptable
        // even in creative.
        if (inv.ServerGetCursor() != null) inv.ServerReturnCursor();
        inv.ServerSetCursor(item, item.MaxStack);
    }

    /// <summary>
    /// Puts the stack on the cursor back into the catalogue, which in creative
    /// just means it goes away (the catalogue has infinite of everything).
    /// </summary>
    public void RequestDiscardCursor() => RpcRequestDiscardCursor();

    [ServerRpc(RequireOwnership = false)]
    private void RpcRequestDiscardCursor(NetworkConnection conn = null)
    {
        if (conn == null || !active.Contains(conn)) return;
        PlayerInventory inv = InventoryOf(conn);
        if (inv != null) inv.ServerSetCursor(null, 0);
    }

    public override void OnStopServer()
    {
        base.OnStopServer();
        active.Clear();
    }

    // ── Client mirror ─────────────────────────────────────────────────────────

    [TargetRpc]
    private void TargetSetCreative(NetworkConnection conn, bool isActive)
    {
        IsActiveLocally = isActive;
        LocalStateChanged?.Invoke();

        Debug.Log(isActive
            ? "[CreativeMode] ON — open the inventory (Tab) for the full item list. G to leave."
            : "[CreativeMode] OFF");
    }

    public override void OnStopClient()
    {
        base.OnStopClient();

        // Creative is a per-connection flag held on the server; leaving the
        // server ends it. Clearing the mirror here is what stops the inventory
        // window from coming back up showing a catalogue on the next join.
        IsActiveLocally = false;
        LocalStateChanged?.Invoke();
    }

    private void OnGUI()
    {
        if (!showBadge || !IsActiveLocally) return;
        if (WallpaperWorld.IsActive) return;   // always creative there; the badge would only get in the way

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
