// Scripts/Network/StorageManager.cs
//
// Server-authoritative gateway for item containers — chests and storage vaults —
// mirroring VehicleManager and FluidManager: clients ask, the server decides.
//
// CONTENTS ARE SENT ONLY TO WHOEVER HAS THE CONTAINER OPEN, and only the slots
// that actually hold something. A 8x8x8 vault at 6 slots a block is over three
// thousand slots; broadcasting that to every observer on every change would be
// absurd, and broadcasting all of it even to one viewer would mostly be sending
// "empty" three thousand times. So the payload is (slotCount, indices, stacks)
// for the occupied slots, pushed with a TargetRpc to the one player looking.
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

    public void RequestClose()
    {
        RpcRequestClose();
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcRequestOpen(NetworkObject nob, NetworkConnection conn = null)
    {
        IItemContainer c = ResolveContainer(nob);
        if (c == null || conn == null) return;

        viewers[conn] = nob;
        PushSnapshot(conn, nob, c);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcRequestClose(NetworkConnection conn = null)
    {
        if (conn != null) viewers.Remove(conn);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Transfers
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>Take one container slot into the player's inventory.</summary>
    public void RequestTake(Component container, int slotIndex)
    {
        if (TryGetNob(container, out var nob)) RpcRequestTake(nob, slotIndex);
    }

    /// <summary>Put everything in the player's backpack into the container.</summary>
    public void RequestDepositAll(Component container)
    {
        if (TryGetNob(container, out var nob)) RpcRequestDepositAll(nob);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcRequestTake(NetworkObject nob, int slotIndex, NetworkConnection conn = null)
    {
        IItemContainer c = ResolveContainer(nob);
        PlayerInventory inv = InventoryOf(conn);
        if (c == null || inv == null) return;

        ItemStack stack = c.GetSlot(slotIndex);
        if (stack == null || stack.item == null || stack.amount <= 0) return;

        // Take only what fits. ServerAdd returns the LEFTOVER, and putting the
        // remainder back is the difference between a full backpack being a
        // gentle "nothing happened" and it silently eating a stack.
        int leftover = inv.ServerAdd(stack.item, stack.amount);
        if (leftover >= stack.amount) return;

        stack.amount = leftover;
        c.SetSlot(slotIndex, leftover > 0 ? stack : null);

        PushSnapshot(conn, nob, c);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcRequestDepositAll(NetworkObject nob, NetworkConnection conn = null)
    {
        IItemContainer c = ResolveContainer(nob);
        PlayerInventory inv = InventoryOf(conn);
        if (c == null || inv == null) return;

        // Backpack only — emptying the hotbar out from under someone mid-build
        // is never what "deposit all" was meant to do.
        for (int i = PlayerInventory.HotbarSlots; i < PlayerInventory.TotalSlots; i++)
        {
            ItemStack s = inv.GetSlot(i);
            if (s == null || s.item == null || s.amount <= 0) continue;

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
    }

    [TargetRpc]
    private void TargetSnapshot(NetworkConnection conn, NetworkObject nob,
                                int slotCount, int[] indices, NetworkItemStack[] stacks)
    {
        ContainerUI.Instance?.ApplySnapshot(nob, slotCount, indices, stacks);
    }

    /// <summary>Server-side: push a container's contents to anyone currently looking at it.</summary>
    [Server]
    public void ServerNotifyChanged(NetworkObject nob)
    {
        if (nob == null || viewers.Count == 0) return;

        IItemContainer c = ResolveContainer(nob);
        if (c == null) return;

        foreach (var kv in viewers)
            if (kv.Value == nob) PushSnapshot(kv.Key, nob, c);
    }

    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>The container behind a networked block: a chest, or a vault block's whole group.</summary>
    public static IItemContainer ResolveContainer(NetworkObject nob)
    {
        if (nob == null) return null;
        if (nob.TryGetComponent(out ChestBlock chest)) return chest;
        if (nob.TryGetComponent(out StorageVaultBlock vault)) return vault.Vault;
        return null;
    }

    public static string ContainerNameOf(NetworkObject nob)
    {
        if (nob == null) return "Container";
        if (nob.TryGetComponent(out ChestBlock chest)) return chest.ContainerName;
        if (nob.TryGetComponent(out VaultPortBlock _)) return "Storage Vault (port)";
        if (nob.TryGetComponent(out StorageVaultBlock _)) return "Storage Vault";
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
