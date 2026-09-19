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
//   • InventorySystem is a thin client-side adapter that wires hotbar selection
//     and cursor-stack UI on top of this data.
//
// ── THE CURSOR STACK IS SYNCED, NOT LOCAL ─────────────────────────────────────
//
// It used to be a plain field mutated inside [ServerRpc] bodies. Those bodies
// only ever run on the SERVER, so on a host it happened to work and on a real
// client the field was never written: you clicked a slot, the item vanished from
// it, and nothing appeared on your cursor. It is now a SyncVar with OwnerOnly
// read permission — server writes, only the player it belongs to receives it,
// and nobody pays for replicating forty other people's mouse contents.
//
// ── THE BACKPACK GROWS ────────────────────────────────────────────────────────
//
// Slot storage is always MaxSlots long; how much of it is REACHABLE comes from
// `tier`. Sizing the array to the tier would mean resizing a SyncList at runtime
// and re-indexing every open UI; gating a fixed array is the same feature with
// none of that.
//
// The tier is STORED, not derived. Applying an upgrade consumes the item (see
// BackpackUpgrades), so there is nothing left sitting in a socket to read it back
// off — which also means the pack can never shrink, and no slot ever has to be
// emptied because the player moved something.
using System;
using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

public class PlayerInventory : NetworkBehaviour
{
    /// <summary>The local owner's inventory. Null on remote clients.</summary>
    public static PlayerInventory LocalInstance { get; private set; }

    // ── Constants ─────────────────────────────────────────────────────────────
    public const int HotbarSlots   = 10;

    /// <summary>Backpack slots that physically exist. Only some are unlocked.</summary>
    public const int BackpackSlots = BackpackUpgrades.MaxSlots;
    public const int TotalSlots    = HotbarSlots + BackpackSlots;

    /// <summary>One socket, and only while there is still a tier left to apply.</summary>
    public const int UpgradeSlots = 1;

    // ── Networked state ───────────────────────────────────────────────────────
    // SyncList: server writes, all observing clients receive updates automatically.
    private readonly SyncList<NetworkItemStack> slots =
        new SyncList<NetworkItemStack>(new SyncTypeSettings(WritePermission.ServerOnly,
                                                            ReadPermission.Observers));

    /// <summary>How far the pack has been upgraded. Permanent — upgrades are spent.</summary>
    private readonly SyncVar<int> tier =
        new SyncVar<int>(new SyncTypeSettings(WritePermission.ServerOnly,
                                              ReadPermission.Observers));

    /// <summary>
    /// What is stuck to this player's mouse pointer. Owner-only: it is UI state
    /// for exactly one person, and broadcasting it to the whole server would be
    /// bandwidth spent on something nobody else can see.
    /// </summary>
    private readonly SyncVar<NetworkItemStack> cursor =
        new SyncVar<NetworkItemStack>(new SyncTypeSettings(WritePermission.ServerOnly,
                                                           ReadPermission.OwnerOnly));

    // ── Local events (UI hooks) ───────────────────────────────────────────────
    /// <summary>Fired on the local client whenever any slot changes.</summary>
    public event Action      Changed;
    /// <summary>Fired on the local client when the server confirms a cursor-stack update.</summary>
    public event Action      CursorStackChanged;
    /// <summary>Fired on the local client when hotbar selection changes (client-side only).</summary>
    public event Action<int> SelectedHotbarChanged;
    /// <summary>Fired when an upgrade is applied — the grid has to grow.</summary>
    public event Action      CapacityChanged;

    // ── Client-side only state (not networked) ────────────────────────────────
    private int selectedHotbarIndex; // which hotbar slot is active

    // ── Properties ────────────────────────────────────────────────────────────
    public ItemStack      CursorStack         => cursor.Value.ToItemStack();
    public int            SelectedHotbarIndex => selectedHotbarIndex;
    public ItemStack      SelectedStack       => GetSlot(selectedHotbarIndex);
    public ItemDefinition SelectedItem        => SelectedStack?.item;

    public int SlotCount => TotalSlots;

    /// <summary>How far the pack has been upgraded.</summary>
    public BackpackTier Tier => (BackpackTier)Mathf.Clamp(tier.Value, 0, (int)BackpackUpgrades.MaxTier);

    /// <summary>The tier the socket is waiting for, or null when the pack is maxed.</summary>
    public BackpackTier? PendingUpgrade => BackpackUpgrades.NextTierAfter(Tier);

    /// <summary>False once the pack is fully upgraded — the socket is not drawn at all.</summary>
    public bool HasUpgradeSocket => PendingUpgrade != null;

    /// <summary>Backpack slots the player can actually use. Everything past this is locked.</summary>
    public int UnlockedBackpackSlots => BackpackUpgrades.SlotsFor(Tier);

    /// <summary>One past the last usable slot index.</summary>
    public int UnlockedSlotCount => HotbarSlots + UnlockedBackpackSlots;

    public bool IsSlotUnlocked(int index) => index >= 0 && index < UnlockedSlotCount;

    /// <summary>
    /// The socket is always empty: an upgrade dropped into it is spent on the
    /// spot. Kept so the socket can render through the same slot widget as
    /// everything else rather than needing a second one that draws nothing.
    /// </summary>
    public ItemStack GetUpgrade(int upgradeSlot) => null;

    // ── Lifecycle ─────────────────────────────────────────────────────────────
    public override void OnStartNetwork()
    {
        if (IsServerInitialized)
        {
            if (slots.Count == 0)
                for (int i = 0; i < TotalSlots; i++) slots.Add(NetworkItemStack.Empty);
        }

        slots.OnChange  += OnSlotsChanged;
        tier.OnChange   += OnTierChanged;
        cursor.OnChange += OnCursorChanged;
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

            // Symmetric with OnStartClient above, which created the UI. The
            // hotbar and backpack window belong to THIS player and are
            // DontDestroyOnLoad, so without this they outlive the world — which
            // is exactly what happened once quitting to the menu became
            // possible: the hotbar stayed on screen over the main menu.
            InventoryUI.DestroyUI();
        }
    }

    public override void OnStopNetwork()
    {
        slots.OnChange  -= OnSlotsChanged;
        tier.OnChange   -= OnTierChanged;
        cursor.OnChange -= OnCursorChanged;
    }

    // ── Read API (safe to call on any client) ─────────────────────────────────
    public ItemStack GetSlot(int index)
    {
        if (index < 0 || index >= slots.Count) return null;
        return slots[index].ToItemStack();
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Client → Server RPCs
    // ══════════════════════════════════════════════════════════════════════════

    [ServerRpc]
    public void RpcLeftClick(int slotIndex)
    {
        if (!IsUsableIndex(slotIndex)) return;

        NetworkItemStack slot = slots[slotIndex];
        ItemStack held = cursor.Value.ToItemStack();

        if (held == null)
        {
            // Pick up full slot
            cursor.Value = slot;
            slots[slotIndex] = NetworkItemStack.Empty;
        }
        else if (slot.IsEmpty)
        {
            slots[slotIndex] = NetworkItemStack.From(held);
            cursor.Value = NetworkItemStack.Empty;
        }
        else
        {
            ItemStack slotStack = slot.ToItemStack();
            if (slotStack?.item == held.item && slot.amount < slotStack.item.MaxStack)
            {
                int moved = Mathf.Min(slotStack.item.MaxStack - slot.amount, held.amount);
                slots[slotIndex] = new NetworkItemStack
                    { itemId = slot.itemId, amount = slot.amount + moved };
                held.amount -= moved;
                cursor.Value = held.amount > 0 ? NetworkItemStack.From(held) : NetworkItemStack.Empty;
            }
            else
            {
                // Swap
                slots[slotIndex] = NetworkItemStack.From(held);
                cursor.Value = slot;
            }
        }
    }

    [ServerRpc]
    public void RpcRightClick(int slotIndex)
    {
        if (!IsUsableIndex(slotIndex)) return;

        NetworkItemStack slot = slots[slotIndex];
        ItemStack held = cursor.Value.ToItemStack();

        if (held == null)
        {
            if (slot.IsEmpty) return;
            int taken = Mathf.CeilToInt(slot.amount * 0.5f);
            cursor.Value = new NetworkItemStack { itemId = slot.itemId, amount = taken };
            slots[slotIndex] = slot.amount - taken <= 0
                ? NetworkItemStack.Empty
                : new NetworkItemStack { itemId = slot.itemId, amount = slot.amount - taken };
        }
        else if (slot.IsEmpty)
        {
            slots[slotIndex] = new NetworkItemStack
                { itemId = NetworkItemStack.From(held).itemId, amount = 1 };
            held.amount--;
            cursor.Value = held.amount > 0 ? NetworkItemStack.From(held) : NetworkItemStack.Empty;
        }
        else
        {
            ItemStack slotStack = slot.ToItemStack();
            if (slotStack?.item == held.item && slot.amount < slotStack.item.MaxStack)
            {
                slots[slotIndex] = new NetworkItemStack { itemId = slot.itemId, amount = slot.amount + 1 };
                held.amount--;
                cursor.Value = held.amount > 0 ? NetworkItemStack.From(held) : NetworkItemStack.Empty;
            }
        }
    }

    /// <summary>
    /// Shift + click. Where it sends the stack depends on what is open, which is
    /// the whole point of the gesture: one key that always means "put this where
    /// it obviously goes".
    ///
    ///   • A container open → into the container.
    ///   • From the backpack → the first free HOTBAR slot, so gearing up is one
    ///     click per item rather than a drag each.
    ///   • From the hotbar  → back into the backpack.
    /// </summary>
    [ServerRpc]
    public void RpcShiftClick(int slotIndex)
    {
        ServerShiftMove(slotIndex);
    }

    [Server]
    private void ServerShiftMove(int slotIndex)
    {
        if (!IsUsableIndex(slotIndex)) return;

        NetworkItemStack slot = slots[slotIndex];
        if (slot.IsEmpty) return;

        ItemStack stack = slot.ToItemStack();
        if (stack == null) return;

        int remaining = slotIndex < HotbarSlots
            ? ServerAddToRange(stack.item, stack.amount, HotbarSlots, UnlockedSlotCount)
            : ServerAddToHotbarPreferringEmpty(stack.item, stack.amount);

        if (remaining == stack.amount) return;

        slots[slotIndex] = remaining <= 0
            ? NetworkItemStack.Empty
            : new NetworkItemStack { itemId = slot.itemId, amount = remaining };
    }

    /// <summary>
    /// Backpack → hotbar. Empty slots FIRST, then partial stacks.
    ///
    /// The plain fill order (top up partials, then take an empty) is wrong here:
    /// shift-clicking a stack of planks when the hotbar already holds three
    /// planks would quietly add to that slot and the player would swear nothing
    /// happened. "Put it on my bar" means give it a place on the bar.
    /// </summary>
    [Server]
    private int ServerAddToHotbarPreferringEmpty(ItemDefinition item, int amount)
    {
        if (item == null || amount <= 0) return amount;

        string id = ItemRegistry.Instance?.GetId(item) ?? string.Empty;
        if (string.IsNullOrEmpty(id)) return amount;

        int remaining = amount;

        for (int i = 0; i < HotbarSlots && remaining > 0; i++)
        {
            if (!slots[i].IsEmpty) continue;
            int moved = Mathf.Min(item.MaxStack, remaining);
            slots[i] = new NetworkItemStack { itemId = id, amount = moved };
            remaining -= moved;
        }

        // Only once the bar is full do we fall back to topping up what is there.
        if (remaining > 0) remaining = ServerAddToRange(item, remaining, 0, HotbarSlots);
        return remaining;
    }

    [ServerRpc]
    public void RpcSwapSlots(int a, int b)
    {
        if (!IsUsableIndex(a) || !IsUsableIndex(b) || a == b) return;
        (slots[a], slots[b]) = (slots[b], slots[a]);
    }

    [ServerRpc]
    public void RpcSetBackpackSlots(NetworkItemStack[] sorted)
    {
        if (sorted == null) return;
        int start = HotbarSlots;
        int count = UnlockedSlotCount - start;
        for (int i = 0; i < count && i < sorted.Length; i++)
            slots[start + i] = sorted[i];
    }

    /// <summary>Puts whatever is on the cursor back into the inventory. Called when the UI closes.</summary>
    [ServerRpc]
    public void RpcReturnCursor()
    {
        ServerReturnCursor();
    }

    [Server]
    public void ServerReturnCursor()
    {
        ItemStack held = cursor.Value.ToItemStack();
        if (held == null) { cursor.Value = NetworkItemStack.Empty; return; }

        int leftover = ServerAdd(held.item, held.amount);

        // If it truly does not fit, it stays on the cursor rather than being
        // deleted — a full inventory should never be a way to lose a stack.
        cursor.Value = leftover > 0
            ? new NetworkItemStack { itemId = cursor.Value.itemId, amount = leftover }
            : NetworkItemStack.Empty;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Upgrade socket
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Drop whatever is on the cursor into the upgrade socket.
    ///
    /// If it is the upgrade the pack is waiting for, ONE is spent and the rows
    /// unlock. Anything else is refused and stays on the cursor — the socket is
    /// not a slot you can park things in, and letting it hold an unrelated item
    /// would make it a one-slot inventory with a confusing name.
    /// </summary>
    [ServerRpc]
    public void RpcClickUpgradeSlot(int upgradeSlot)
    {
        ItemStack held = cursor.Value.ToItemStack();
        if (held?.item == null || held.amount <= 0) return;

        BackpackTier current = Tier;
        if (!BackpackUpgrades.CanApply(held.item, current)) return;

        BackpackTier? next = BackpackUpgrades.NextTierAfter(current);
        if (next == null) return;

        // Spend exactly one. The rest of the stack stays where it is, so a player
        // carrying two Gold upgrades does not lose the spare to a single click.
        held.amount--;
        cursor.Value = held.amount > 0 ? NetworkItemStack.From(held) : NetworkItemStack.Empty;

        tier.Value = (int)next.Value;
    }

    /// <summary>Grants a tier outright — for loot, commands and tests.</summary>
    [Server]
    public void ServerSetTier(BackpackTier value)
    {
        tier.Value = Mathf.Clamp((int)value, 0, (int)BackpackUpgrades.MaxTier);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Server-only helpers
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>Every slot, as the server sees it.</summary>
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
        if (index < 0 || index >= TotalSlots) return;

        if (item == null || amount <= 0) { slots[index] = NetworkItemStack.Empty; return; }

        string id = ItemRegistry.Instance?.GetId(item) ?? string.Empty;
        slots[index] = string.IsNullOrEmpty(id)
            ? NetworkItemStack.Empty
            : new NetworkItemStack { itemId = id, amount = amount };
    }

    /// <summary>Sets the cursor stack directly. Used by creative mode and container windows.</summary>
    [Server]
    public void ServerSetCursor(ItemDefinition item, int amount)
    {
        cursor.Value = (item == null || amount <= 0)
            ? NetworkItemStack.Empty
            : NetworkItemStack.From(new ItemStack(item, amount));
    }

    [Server]
    public ItemStack ServerGetCursor() => cursor.Value.ToItemStack();

    /// <summary>Add items directly on the server (e.g. pickups, quest rewards).</summary>
    [Server]
    public int ServerAdd(ItemDefinition item, int amount)
        => ServerAddToRange(item, amount, 0, UnlockedSlotCount);

    [Server]
    public bool ServerTryAdd(ItemDefinition item, int amount = 1)
        => ServerAdd(item, amount) == 0;

    /// <summary>Remove items from one slot on the server (e.g. deploying a drone). True on success.</summary>
    [Server]
    public bool ServerConsume(int slotIndex, int amount = 1)
    {
        if (slotIndex < 0 || slotIndex >= TotalSlots || amount <= 0) return false;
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

        to = Mathf.Min(to, slots.Count);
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

    /// <summary>
    /// Every reachable backpack slot, for "deposit everything" style transfers.
    ///
    /// No [Server] attribute: FishNet weaves that into a guard clause at the top
    /// of the method, and an iterator's "top" is the MoveNext of a generated
    /// state machine rather than this body. Callers are already inside a
    /// ServerRpc, which is where the authority check belongs anyway.
    /// </summary>
    public IEnumerable<int> ServerBackpackIndices()
    {
        for (int i = HotbarSlots; i < UnlockedSlotCount; i++) yield return i;
    }

    // ── Client-side hotbar (not networked — input response must feel instant) ─
    public void SelectHotbarSlot(int index)
    {
        if (index < 0 || index >= HotbarSlots || index == selectedHotbarIndex) return;
        selectedHotbarIndex = index;
        SelectedHotbarChanged?.Invoke(selectedHotbarIndex);
        Changed?.Invoke();
    }

    /// <summary>Step the hotbar selection, wrapping at both ends. Scroll wheel and d-pad.</summary>
    public void CycleHotbar(int delta)
    {
        if (delta == 0) return;
        int next = (selectedHotbarIndex + delta) % HotbarSlots;
        if (next < 0) next += HotbarSlots;
        SelectHotbarSlot(next);
    }

    public void ReturnCursorStack()
    {
        if (cursor.Value.IsEmpty) return;
        RpcReturnCursor();
    }

    // ── Sync callbacks ────────────────────────────────────────────────────────
    private void OnSlotsChanged(SyncListOperation op, int index,
                                NetworkItemStack prev, NetworkItemStack next, bool asServer)
    {
        if (asServer && IsHostStarted) return;   // host would fire twice otherwise
        Changed?.Invoke();
    }

    private void OnTierChanged(int prev, int next, bool asServer)
    {
        if (asServer && IsHostStarted) return;
        RaiseCapacityChanged();
    }

    private void OnCursorChanged(NetworkItemStack prev, NetworkItemStack next, bool asServer)
    {
        if (asServer && IsHostStarted) return;
        CursorStackChanged?.Invoke();
    }

    private void RaiseCapacityChanged()
    {
        CapacityChanged?.Invoke();
        Changed?.Invoke();
    }

    /// <summary>
    /// A slot the player is allowed to touch. Locked backpack rows are inside the
    /// array but out of bounds for every interaction, which is what keeps the
    /// upgrade from being bypassable by clicking where a row WOULD be.
    /// </summary>
    private bool IsUsableIndex(int i) => i >= 0 && i < UnlockedSlotCount;
}
