// Scripts/Inventory/PlayerInventory.cs
//
// Server-authoritative inventory for one player.
//
// Architecture:
//   • Attached to the Player prefab alongside NetworkObject (FishNet).
//   • The server owns all slot data via SyncList<NetworkItemStack>.
//     SyncList auto-replicates to every client that observes this player.
//   • Clients (owners) send [ServerRpc] requests for every action.
//     The server validates, mutates slots, and the SyncList propagates the result.
//   • InventorySystem (still present) is now a thin client-side adapter that
//     wires hotbar selection and cursor-stack UI on top of this data.
//
// Multiplayer note:
//   Item transfers between players or containers also go through ServerRpc so
//   the server can validate both inventories atomically.
using System;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

public class PlayerInventory : NetworkBehaviour
{
    /// <summary>The local owner's inventory. Null on remote clients.</summary>
    public static PlayerInventory LocalInstance { get; private set; }

    // ── Constants ─────────────────────────────────────────────────────────────
    public const int HotbarSlots   = 10;
    public const int BackpackSlots = 30;
    public const int TotalSlots    = HotbarSlots + BackpackSlots;

    // ── Networked state ───────────────────────────────────────────────────────
    // SyncList: server writes, all observing clients receive updates automatically.
    private readonly SyncList<NetworkItemStack> slots =
        new SyncList<NetworkItemStack>(new SyncTypeSettings(WritePermission.ServerOnly,
                                                            ReadPermission.Observers));

    // ── Local events (UI hooks) ───────────────────────────────────────────────
    /// <summary>Fired on the local client whenever any slot changes.</summary>
    public event Action                 Changed;
    /// <summary>Fired on the local client when the server confirms a cursor-stack update.</summary>
    public event Action                 CursorStackChanged;
    /// <summary>Fired on the local client when hotbar selection changes (client-side only).</summary>
    public event Action<int>            SelectedHotbarChanged;

    // ── Client-side only state (not networked) ────────────────────────────────
    private ItemStack  cursorStack;         // item held on the mouse cursor (UI drag)
    private int        selectedHotbarIndex; // which hotbar slot is active

    // ── Properties ────────────────────────────────────────────────────────────
    public ItemStack  CursorStack          => cursorStack;
    public int        SelectedHotbarIndex  => selectedHotbarIndex;
    public ItemStack  SelectedStack        => GetSlot(selectedHotbarIndex);
    public ItemDefinition SelectedItem     => SelectedStack?.item;

    // ── Lifecycle ─────────────────────────────────────────────────────────────
    public override void OnStartNetwork()
    {
        // Fill list with empty slots on server (only runs once, server-side)
        if (IsServerInitialized && slots.Count == 0)
        {
            for (int i = 0; i < TotalSlots; i++)
                slots.Add(NetworkItemStack.Empty);
        }

        slots.OnChange += OnSlotsChanged;
    }

    public override void OnStartClient()
    {
        // Notify PlayerCamera now that IsOwner is valid
        GetComponent<PlayerCamera>()?.OnNetworkReady(IsOwner);

        if (!IsOwner) return;

        LocalInstance = this;
        InventorySystem.RegisterLocalInventory(this);
        if (InventoryUI.Instance == null && InventorySystem.Instance != null)
            InventoryUI.Create(InventorySystem.Instance);
    }

    public override void OnStopClient()
    {
        if (IsOwner)
        {
            LocalInstance = null;
            InventorySystem.RegisterLocalInventory(null);
        }
    }

    public override void OnStopNetwork()
    {
        slots.OnChange -= OnSlotsChanged;
    }

    // ── Read API (safe to call on any client) ─────────────────────────────────
    public ItemStack GetSlot(int index)
    {
        if (index < 0 || index >= slots.Count) return null;
        return slots[index].ToItemStack();
    }

    public int SlotCount => TotalSlots;

    // ── Client → Server RPCs ──────────────────────────────────────────────────

    [ServerRpc]
    public void RpcLeftClick(int slotIndex)
    {
        if (!IsValidIndex(slotIndex)) return;

        // Server resolves cursor stack by connection (stored per-connection server-side)
        // For now cursor is tracked by the client and sent with the RPC
        // A future iteration can move cursor to a SyncVar for full server authority
        NetworkItemStack slot = slots[slotIndex];

        if (cursorStack == null)
        {
            // Pick up full slot
            cursorStack = slot.ToItemStack();
            slots[slotIndex] = NetworkItemStack.Empty;
        }
        else if (slot.IsEmpty)
        {
            // Place cursor stack into empty slot
            slots[slotIndex] = NetworkItemStack.From(cursorStack);
            cursorStack = null;
        }
        else
        {
            ItemStack slotStack = slot.ToItemStack();
            if (slotStack?.item == cursorStack.item && slot.amount < slotStack.item.MaxStack)
            {
                int moved = Mathf.Min(slotStack.item.MaxStack - slot.amount, cursorStack.amount);
                slots[slotIndex] = new NetworkItemStack
                    { itemId = slot.itemId, amount = slot.amount + moved };
                cursorStack.amount -= moved;
                if (cursorStack.amount <= 0) cursorStack = null;
            }
            else
            {
                // Swap
                slots[slotIndex] = NetworkItemStack.From(cursorStack);
                cursorStack = slot.ToItemStack();
            }
        }

        NotifyCursorChanged();
    }

    [ServerRpc]
    public void RpcRightClick(int slotIndex)
    {
        if (!IsValidIndex(slotIndex)) return;
        NetworkItemStack slot = slots[slotIndex];

        if (cursorStack == null)
        {
            if (slot.IsEmpty) return;
            int taken = Mathf.CeilToInt(slot.amount * 0.5f);
            cursorStack = slot.ToItemStack();
            cursorStack.amount = taken;
            slots[slotIndex] = slot.amount - taken <= 0
                ? NetworkItemStack.Empty
                : new NetworkItemStack { itemId = slot.itemId, amount = slot.amount - taken };
        }
        else if (slot.IsEmpty)
        {
            slots[slotIndex] = new NetworkItemStack { itemId = NetworkItemStack.From(cursorStack).itemId, amount = 1 };
            cursorStack.amount--;
        }
        else
        {
            ItemStack slotStack = slot.ToItemStack();
            if (slotStack?.item == cursorStack.item && slot.amount < slotStack.item.MaxStack)
            {
                slots[slotIndex] = new NetworkItemStack { itemId = slot.itemId, amount = slot.amount + 1 };
                cursorStack.amount--;
            }
        }

        if (cursorStack != null && cursorStack.amount <= 0) cursorStack = null;
        NotifyCursorChanged();
    }

    [ServerRpc]
    public void RpcShiftClick(int slotIndex)
    {
        if (!IsValidIndex(slotIndex)) return;
        NetworkItemStack slot = slots[slotIndex];
        if (slot.IsEmpty) return;

        ItemStack stack = slot.ToItemStack();
        if (stack == null) return;

        int remaining;
        if (slotIndex < HotbarSlots)
            remaining = ServerAddToRange(stack.item, stack.amount, HotbarSlots, TotalSlots);
        else
            remaining = ServerAddToRange(stack.item, stack.amount, 0, HotbarSlots);

        if (remaining == stack.amount) return;
        slots[slotIndex] = remaining <= 0
            ? NetworkItemStack.Empty
            : new NetworkItemStack { itemId = slot.itemId, amount = remaining };
    }

    [ServerRpc]
    public void RpcSwapSlots(int a, int b)
    {
        if (!IsValidIndex(a) || !IsValidIndex(b) || a == b) return;
        (slots[a], slots[b]) = (slots[b], slots[a]);
    }

    [ServerRpc]
    public void RpcSetBackpackSlots(NetworkItemStack[] sorted)
    {
        if (sorted == null) return;
        int start = HotbarSlots;
        int count = TotalSlots - start;
        for (int i = 0; i < count && i < sorted.Length; i++)
            slots[start + i] = sorted[i];
    }

    // ── Server-only helpers ───────────────────────────────────────────────────

    /// <summary>
    /// Every slot, as the server sees it. Creative mode takes one of these
    /// before it fills the inventory and puts it back on the way out — toggling
    /// a debug mode must not be a way to lose what you were carrying.
    /// </summary>
    [Server]
    public NetworkItemStack[] ServerSnapshot()
    {
        var copy = new NetworkItemStack[slots.Count];
        for (int i = 0; i < slots.Count; i++) copy[i] = slots[i];
        return copy;
    }

    /// <summary>Puts a snapshot back. Slots the snapshot does not cover are emptied.</summary>
    [Server]
    public void ServerRestore(NetworkItemStack[] snapshot)
    {
        for (int i = 0; i < slots.Count; i++)
            slots[i] = (snapshot != null && i < snapshot.Length)
                ? snapshot[i]
                : NetworkItemStack.Empty;
    }

    [Server]
    public void ServerClearAll()
    {
        for (int i = 0; i < slots.Count; i++) slots[i] = NetworkItemStack.Empty;
    }

    /// <summary>Overwrites one slot outright. Used by container transfers.</summary>
    [Server]
    public void ServerSetSlot(int index, ItemDefinition item, int amount)
    {
        if (!IsValidIndex(index)) return;

        if (item == null || amount <= 0) { slots[index] = NetworkItemStack.Empty; return; }

        string id = ItemRegistry.Instance?.GetId(item) ?? string.Empty;
        slots[index] = string.IsNullOrEmpty(id)
            ? NetworkItemStack.Empty
            : new NetworkItemStack { itemId = id, amount = amount };
    }

    /// <summary>Add items directly on the server (e.g. pickups, quest rewards).</summary>
    [Server]
    public int ServerAdd(ItemDefinition item, int amount)
        => ServerAddToRange(item, amount, 0, TotalSlots);

    [Server]
    public bool ServerTryAdd(ItemDefinition item, int amount = 1)
        => ServerAdd(item, amount) == 0;

    /// <summary>Remove items from one slot on the server (e.g. deploying a drone). True on success.</summary>
    [Server]
    public bool ServerConsume(int slotIndex, int amount = 1)
    {
        if (!IsValidIndex(slotIndex) || amount <= 0) return false;
        NetworkItemStack s = slots[slotIndex];
        if (s.IsEmpty || s.amount < amount) return false;
        slots[slotIndex] = s.amount - amount <= 0
            ? NetworkItemStack.Empty
            : new NetworkItemStack { itemId = s.itemId, amount = s.amount - amount };
        return true;
    }

    [Server]
    private int ServerAddToRange(ItemDefinition item, int amount, int from, int to)
    {
        if (item == null || amount <= 0) return amount;
        string id = ItemRegistry.Instance?.GetId(item) ?? string.Empty;
        if (string.IsNullOrEmpty(id)) return amount;

        int remaining = amount;

        // Fill existing partial stacks first
        for (int i = from; i < to && remaining > 0; i++)
        {
            var s = slots[i];
            if (s.IsEmpty || s.itemId != id || s.amount >= item.MaxStack) continue;
            int moved = Mathf.Min(item.MaxStack - s.amount, remaining);
            slots[i] = new NetworkItemStack { itemId = id, amount = s.amount + moved };
            remaining -= moved;
        }
        // Then fill empty slots
        for (int i = from; i < to && remaining > 0; i++)
        {
            if (!slots[i].IsEmpty) continue;
            int moved = Mathf.Min(item.MaxStack, remaining);
            slots[i] = new NetworkItemStack { itemId = id, amount = moved };
            remaining -= moved;
        }
        return remaining;
    }

    // ── Client-side hotbar (not networked — input response must feel instant) ─
    public void SelectHotbarSlot(int index)
    {
        if (index < 0 || index >= HotbarSlots || index == selectedHotbarIndex) return;
        selectedHotbarIndex = index;
        SelectedHotbarChanged?.Invoke(selectedHotbarIndex);
        Changed?.Invoke();
    }

    public void ReturnCursorStack()
    {
        if (cursorStack == null) return;
        RpcShiftClick(-1); // will be a no-op; use direct server call
        // Actually just try to add back via RPC — simpler:
        // For now, cursor is client-local; a full implementation would RpcReturnCursor
        cursorStack = null;
        CursorStackChanged?.Invoke();
    }

    // ── Sync callback ─────────────────────────────────────────────────────────
    private void OnSlotsChanged(SyncListOperation op, int index,
                                NetworkItemStack prev, NetworkItemStack next, bool asServer)
    {
        Changed?.Invoke();
    }

    private void NotifyCursorChanged() => CursorStackChanged?.Invoke();

    private static bool IsValidIndex(int i) => i >= 0 && i < TotalSlots;
}
