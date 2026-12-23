// Scripts/Network/StorageManager.cs
//
// Server-authoritative gateway for item containers — chests and storage vaults —
// mirroring VehicleManager and FluidManager: clients ask, the server decides.
//
// CONTENTS ARE SENT ONLY TO WHOEVER HAS THE CONTAINER OPEN, and only the slots
// that actually hold something. An 8x8x8 vault at 6 slots a block is over three
// thousand slots; broadcasting that to every observer on every change would be
// absurd, and broadcasting all of it even to one viewer would mostly be sending
// "empty" three thousand times. So the payload is (slotCount, indices, stacks)
// for the occupied slots, pushed with a TargetRpc to the one player looking.
//
// ── SLOT-LEVEL, NOT LIST-LEVEL ────────────────────────────────────────────────
//
// The window used to offer "take this whole stack" and "deposit my backpack".
// Now that it is a real grid, every gesture a grid affords has to exist on the
// server too: pick up, place, split, swap, and the shift-click quick move in
// both directions. They all live here because a client that could move items
// between a chest and its own inventory without asking is a client that can
// duplicate items.
using System.Collections.Generic;
using FishNet.Connection;
using FishNet.Object;
using UnityEngine;

public class StorageManager : NetworkBehaviour
{
    public static StorageManager Instance { get; private set; }

    private void Awake() => Instance = this;

    // Who has what open, so a change can be pushed without them asking again.
    private readonly Dictionary<NetworkConnection, NetworkObject> viewers = new();

    // ══════════════════════════════════════════════════════════════════════════
    //  Open / close
    // ══════════════════════════════════════════════════════════════════════════

    public void RequestOpen(Component container)
    {
        if (TryGetNob(container, out var nob)) RpcRequestOpen(nob);
    }

    public void RequestClose() => RpcRequestClose();

    [ServerRpc(RequireOwnership = false)]
    private void RpcRequestOpen(NetworkObject nob, NetworkConnection conn = null)
    {
        IItemContainer c = ResolveContainer(nob);
        if (c == null || conn == null) return;

        viewers.TryGetValue(conn, out NetworkObject before);
        viewers[conn] = nob;
        PushSnapshot(conn, nob, c);

        if (before != null && before != nob) BroadcastViewerCount(before);
        BroadcastViewerCount(nob);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcRequestClose(NetworkConnection conn = null)
    {
        if (conn == null || !viewers.TryGetValue(conn, out NetworkObject was)) return;
        viewers.Remove(conn);
        BroadcastViewerCount(was);
    }

    // ── Who has a chest open: drives the lid on every machine ───────────────────

    public override void OnStartServer()
    {
        base.OnStartServer();
        ServerManager.OnRemoteConnectionState += OnRemoteConnectionState;
    }

    public override void OnStopServer()
    {
        base.OnStopServer();
        if (ServerManager != null) ServerManager.OnRemoteConnectionState -= OnRemoteConnectionState;
    }

    /// <summary>A player who leaves with a chest open must not leave its lid up forever.</summary>
    private void OnRemoteConnectionState(NetworkConnection conn, FishNet.Transporting.RemoteConnectionStateArgs args)
    {
        if (args.ConnectionState != FishNet.Transporting.RemoteConnectionState.Stopped) return;
        if (!viewers.TryGetValue(conn, out NetworkObject was)) return;
        viewers.Remove(conn);
        BroadcastViewerCount(was);
    }

    [Server]
    private void BroadcastViewerCount(NetworkObject nob)
    {
        if (nob == null || !nob.TryGetComponent(out ChestBlock _)) return;
        int n = 0;
        foreach (var kv in viewers) if (kv.Value == nob) n++;
        ObserversChestViewers(nob, n);
    }

    [ObserversRpc(BufferLast = false)]
    private void ObserversChestViewers(NetworkObject nob, int count)
    {
        if (nob != null && nob.TryGetComponent(out ChestBlock chest)) chest.remoteViewers = count;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Grid gestures
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>Left or right click on a container slot, with the cursor stack.</summary>
    public void RequestContainerClick(NetworkObject nob, int slotIndex, bool rightClick)
    {
        if (nob != null) RpcContainerClick(nob, slotIndex, rightClick);
    }

    /// <summary>Shift + click a container slot: send the whole stack to the player.</summary>
    public void RequestQuickMoveToPlayer(NetworkObject nob, int slotIndex)
    {
        if (nob != null) RpcQuickMoveToPlayer(nob, slotIndex);
    }

    /// <summary>Shift + click one of the player's slots: send the whole stack to the container.</summary>
    public void RequestQuickMoveToContainer(NetworkObject nob, int playerSlotIndex)
    {
        if (nob != null) RpcQuickMoveToContainer(nob, playerSlotIndex);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcContainerClick(NetworkObject nob, int slotIndex, bool rightClick,
                                   NetworkConnection conn = null)
    {
        IItemContainer c = ResolveContainer(nob);
        PlayerInventory inv = InventoryOf(conn);
        if (c == null || inv == null) return;
        if (slotIndex < 0 || slotIndex >= c.SlotCount) return;

        ItemStack slot = c.GetSlot(slotIndex);
        ItemStack held = inv.ServerGetCursor();

        if (c is IItemRules rules) RulesClick(c, rules, inv, slotIndex, slot, held, rightClick);
        else if (rightClick) ContainerRightClick(c, inv, slotIndex, slot, held);
        else            ContainerLeftClick(c, inv, slotIndex, slot, held);

        PushSnapshot(conn, nob, c);
    }

    /// <summary>
    /// A click on a slot that only takes one thing and has its own size (cells,
    /// canisters). Never swaps, and never puts more than one stack on the cursor.
    /// </summary>
    [Server]
    private static void RulesClick(IItemContainer c, IItemRules rules, PlayerInventory inv, int index,
                                   ItemStack slot, ItemStack held, bool one)
    {
        int here = slot?.item != null ? slot.amount : 0;
        if (held?.item == null)
        {
            if (here <= 0) return;
            int take = Mathf.Min(here, slot.item.MaxStack);
            if (one) take = Mathf.CeilToInt(take * 0.5f);
            ItemDefinition item = slot.item;
            c.SetSlot(index, here > take ? new ItemStack(item, here - take) : null);
            inv.ServerSetCursor(item, take);
            return;
        }

        if (!rules.Accepts(index, held.item)) return;
        int put = Mathf.Min(one ? 1 : held.amount, rules.Limit(index, held.item) - here);
        if (put <= 0) return;
        c.SetSlot(index, new ItemStack(held.item, here + put));
        int left = held.amount - put;
        inv.ServerSetCursor(left > 0 ? held.item : null, left);
    }

    [Server]
    private static void ContainerLeftClick(IItemContainer c, PlayerInventory inv,
                                           int slotIndex, ItemStack slot, ItemStack held)
    {
        bool slotEmpty = slot?.item == null || slot.amount <= 0;

        if (held == null)
        {
            if (slotEmpty) return;
            inv.ServerSetCursor(slot.item, slot.amount);
            c.SetSlot(slotIndex, null);
            return;
        }

        if (slotEmpty)
        {
            c.SetSlot(slotIndex, new ItemStack(held.item, held.amount));
            inv.ServerSetCursor(null, 0);
            return;
        }

        if (slot.item == held.item && slot.amount < slot.item.MaxStack)
        {
            int moved = Mathf.Min(slot.item.MaxStack - slot.amount, held.amount);
            c.SetSlot(slotIndex, new ItemStack(slot.item, slot.amount + moved));
            int left = held.amount - moved;
            inv.ServerSetCursor(left > 0 ? held.item : null, left);
            return;
        }

        // Swap. Both stacks are copied rather than handed over by reference —
        // container slots hand out live ItemStack objects, and writing one back
        // into the other side would make two slots share one stack.
        c.SetSlot(slotIndex, new ItemStack(held.item, held.amount));
        inv.ServerSetCursor(slot.item, slot.amount);
    }

    [Server]
    private static void ContainerRightClick(IItemContainer c, PlayerInventory inv,
                                            int slotIndex, ItemStack slot, ItemStack held)
    {
        bool slotEmpty = slot?.item == null || slot.amount <= 0;

        if (held == null)
        {
            if (slotEmpty) return;
            int taken = Mathf.CeilToInt(slot.amount * 0.5f);
            inv.ServerSetCursor(slot.item, taken);
            int left = slot.amount - taken;
            c.SetSlot(slotIndex, left > 0 ? new ItemStack(slot.item, left) : null);
            return;
        }

        if (slotEmpty)
        {
            c.SetSlot(slotIndex, new ItemStack(held.item, 1));
            int left = held.amount - 1;
            inv.ServerSetCursor(left > 0 ? held.item : null, left);
            return;
        }

        if (slot.item == held.item && slot.amount < slot.item.MaxStack)
        {
            c.SetSlot(slotIndex, new ItemStack(slot.item, slot.amount + 1));
            int left = held.amount - 1;
            inv.ServerSetCursor(left > 0 ? held.item : null, left);
        }
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcQuickMoveToPlayer(NetworkObject nob, int slotIndex, NetworkConnection conn = null)
    {
        IItemContainer c = ResolveContainer(nob);
        PlayerInventory inv = InventoryOf(conn);
        if (c == null || inv == null) return;
        if (slotIndex < 0 || slotIndex >= c.SlotCount) return;

        ItemStack stack = c.GetSlot(slotIndex);
        if (stack?.item == null || stack.amount <= 0) return;

        // Take only what fits. ServerAdd returns the LEFTOVER, and putting the
        // remainder back is the difference between a full backpack being a
        // gentle "nothing happened" and it silently eating a stack.
        int leftover = inv.ServerAdd(stack.item, stack.amount);
        if (leftover >= stack.amount) return;

        c.SetSlot(slotIndex, leftover > 0 ? new ItemStack(stack.item, leftover) : null);
        PushSnapshot(conn, nob, c);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcQuickMoveToContainer(NetworkObject nob, int playerSlotIndex,
                                         NetworkConnection conn = null)
    {
        IItemContainer c = ResolveContainer(nob);
        PlayerInventory inv = InventoryOf(conn);
        if (c == null || inv == null) return;

        ItemStack s = inv.GetSlot(playerSlotIndex);
        if (s?.item == null || s.amount <= 0) return;
        if (!inv.IsSlotUnlocked(playerSlotIndex)) return;

        int leftover = c.Add(s.item, s.amount);
        if (leftover == s.amount) return;

        inv.ServerSetSlot(playerSlotIndex, leftover > 0 ? s.item : null, leftover);
        PushSnapshot(conn, nob, c);
    }

    /// <summary>Put everything in the player's backpack into the container.</summary>
    public void RequestDepositAll(Component container)
    {
        if (TryGetNob(container, out var nob)) RpcRequestDepositAll(nob);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcRequestDepositAll(NetworkObject nob, NetworkConnection conn = null)
    {
        IItemContainer c = ResolveContainer(nob);
        PlayerInventory inv = InventoryOf(conn);
        if (c == null || inv == null) return;

        // Backpack only — emptying the hotbar out from under someone mid-build
        // is never what "deposit all" was meant to do.
        foreach (int i in inv.ServerBackpackIndices())
        {
            ItemStack s = inv.GetSlot(i);
            if (s?.item == null || s.amount <= 0) continue;

            int leftover = c.Add(s.item, s.amount);
            if (leftover == s.amount) continue;

            inv.ServerSetSlot(i, leftover > 0 ? s.item : null, leftover);
        }

        PushSnapshot(conn, nob, c);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Access mode
    // ══════════════════════════════════════════════════════════════════════════

    public void RequestSetAccessMode(Component block, ChestAccessBlock.AccessMode mode)
    {
        if (TryGetNob(block, out var nob)) RpcRequestSetAccessMode(nob, (int)mode);
    }

    public void RequestSetAccessMode(NetworkObject nob, ChestAccessBlock.AccessMode mode)
    {
        if (nob != null) RpcRequestSetAccessMode(nob, (int)mode);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcRequestSetAccessMode(NetworkObject nob, int mode, NetworkConnection conn = null)
    {
        if (nob == null) return;
        ApplyAccessMode(nob, mode);
        ObserversSetAccessMode(nob, mode);
    }

    [ObserversRpc(ExcludeServer = true)]
    private void ObserversSetAccessMode(NetworkObject nob, int mode) => ApplyAccessMode(nob, mode);

    private static void ApplyAccessMode(NetworkObject nob, int mode)
    {
        if (nob == null) return;
        var value = (ChestAccessBlock.AccessMode)mode;

        if (nob.TryGetComponent(out VaultPortBlock port)) port.mode = value;
        else if (nob.TryGetComponent(out ChestAccessBlock chest)) chest.mode = value;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Snapshots
    // ══════════════════════════════════════════════════════════════════════════

    [Server]
    private void PushSnapshot(NetworkConnection conn, NetworkObject nob, IItemContainer c)
    {
        if (conn == null || c == null) return;

        var indices = new List<int>();
        var stacks = new List<NetworkItemStack>();

        for (int i = 0; i < c.SlotCount; i++)
        {
            ItemStack s = c.GetSlot(i);
            if (s == null || s.item == null || s.amount <= 0) continue;

            indices.Add(i);
            stacks.Add(NetworkItemStack.From(s));
        }

        TargetSnapshot(conn, nob, c.SlotCount, indices.ToArray(), stacks.ToArray());
        if (c is CellStore cells) SendCells(conn, nob, cells);
    }

    // ── The energy between two cells: it is in no slot, but the charge bars show it ───

    private float nextCells;

    private void Update()
    {
        if (!IsServerInitialized || viewers.Count == 0 || Time.time < nextCells) return;
        nextCells = Time.time + 0.25f;
        foreach (var kv in viewers)
            if (kv.Value != null && ResolveContainer(kv.Value) is CellStore cells) SendCells(kv.Key, kv.Value, cells);
    }

    [Server]
    private void SendCells(NetworkConnection conn, NetworkObject nob, CellStore cells)
    {
        var inUse = new byte[cells.Columns];
        for (int i = 0; i < inUse.Length; i++) inUse[i] = (byte)Mathf.CeilToInt(Mathf.Clamp01(cells.Partial01(i)) * 254f);
        TargetCells(conn, nob, inUse);
    }

    [TargetRpc]
    private void TargetCells(NetworkConnection conn, NetworkObject nob, byte[] inUse) =>
        ContainerUI.Instance?.ApplyCells(nob, inUse);

    [TargetRpc]
    private void TargetSnapshot(NetworkConnection conn, NetworkObject nob,
                                int slotCount, int[] indices, NetworkItemStack[] stacks)
    {
        ContainerUI.Instance?.ApplySnapshot(nob, slotCount, indices, stacks);
    }

    /// <summary>Server: show an item travelling down the pipes between two blocks (see ItemPipeTraffic).</summary>
    [Server]
    public void ServerPipeParcel(NetworkObject constructNob, Vector3Int fromCell, Vector3Int toCell, string itemId)
    {
        if (constructNob != null) ObserversPipeParcel(constructNob, fromCell, toCell, itemId);
    }

    [ObserversRpc]
    private void ObserversPipeParcel(NetworkObject constructNob, Vector3Int fromCell, Vector3Int toCell, string itemId)
    {
        Construct c = constructNob != null ? constructNob.GetComponent<Construct>() : null;
        ItemPipeTraffic.Spawn(c, fromCell, toCell, ItemRegistry.Instance?.Get(itemId));
    }

    /// <summary>Server-side: push a container's contents to anyone currently looking at it.</summary>
    [Server]
    public void ServerNotifyChanged(NetworkObject nob)
    {
        if (nob == null || viewers.Count == 0) return;

        IItemContainer c = ResolveContainer(nob);
        if (c == null) return;

        // Everyone looking at the SAME container, through whichever block they
        // opened it from: either half of a large chest, a vault or one of its
        // hatches all show one inventory.
        foreach (var kv in viewers)
        {
            if (kv.Value == nob) { PushSnapshot(kv.Key, nob, c); continue; }
            if (kv.Value != null && ReferenceEquals(ResolveContainer(kv.Value), c))
                PushSnapshot(kv.Key, kv.Value, c);
        }
    }

    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// The container behind a networked block: a chest (or the PAIR it forms with
    /// the chest beside it), or a vault block's whole group.
    /// </summary>
    public static IItemContainer ResolveContainer(NetworkObject nob)
    {
        if (nob == null) return null;
        if (nob.TryGetComponent(out ChestBlock chest)) return chest.Container;
        if (nob.TryGetComponent(out VaultPortBlock hatch)) return hatch.Vault;   // the vault it is stuck to
        if (nob.TryGetComponent(out StorageVaultBlock vault)) return vault.Vault;
        if (nob.TryGetComponent(out BatteryBlock battery)) return battery.Cells;
        if (nob.TryGetComponent(out EngineBlock engine)) return engine.Supplies;
        if (nob.TryGetComponent(out DroneCargo cargo)) return cargo;   // drone cargo hold
        return null;
    }

    public static string ContainerNameOf(NetworkObject nob)
    {
        if (nob == null) return "Container";
        if (nob.TryGetComponent(out ChestBlock chest)) return chest.DisplayName;
        if (nob.TryGetComponent(out VaultPortBlock _)) return "Storage Vault  ·  Hatch";
        if (nob.TryGetComponent(out StorageVaultBlock _)) return "Storage Vault";
        if (nob.TryGetComponent(out BatteryBlock _)) return "Battery";
        if (nob.TryGetComponent(out EngineBlock engine)) return engine is ElectricEngineBlock ? "Electric Engine" : "Engine";
        if (nob.TryGetComponent(out FarmOS.DroneController drone)) return drone.droneName;
        return "Container";
    }

    private static PlayerInventory InventoryOf(NetworkConnection conn)
    {
        if (conn == null) return null;
        foreach (NetworkObject nob in conn.Objects)
            if (nob != null && nob.TryGetComponent(out PlayerInventory inv)) return inv;
        return null;
    }

    private static bool TryGetNob(Component c, out NetworkObject nob)
    {
        nob = c != null ? c.GetComponent<NetworkObject>() : null;
        if (nob == null && c != null) nob = c.GetComponentInParent<NetworkObject>();
        return nob != null;
    }
}
