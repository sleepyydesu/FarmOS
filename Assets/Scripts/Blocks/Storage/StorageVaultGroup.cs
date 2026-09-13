// Scripts/Blocks/Storage/StorageVaultGroup.cs
//
// The merged vault — the item-side twin of FluidTankGroup, on the same generic
// multiblock core. Place vault blocks against each other and they become one
// container whose slot count is the sum of theirs.
//
// SLOTS LIVE ON THE BLOCKS, exactly as fluid lives on the tank blocks, and for
// exactly the same reason: merging and splitting then conserve items for free.
// Break a block out of a vault and it leaves with its own slots and whatever was
// in them — no migration pass, no chance to duplicate or delete a stack.
using System;
using System.Collections.Generic;

public class StorageVaultGroup : Multiblock, IItemContainer
{
    public event Action Changed;

    /// <summary>Total slots across every block in the box.</summary>
    public int SlotCount
    {
        get
        {
            int total = 0;
            foreach (var m in members)
                if (m is StorageVaultBlock v) total += v.SlotsPerBlock;
            return total;
        }
    }

    /// <summary>
    /// Maps a group slot index onto the member that owns it.
    ///
    /// Members are sorted (y, x, z), so index 0 is the bottom corner's first
    /// slot on every machine — the same determinism the shell and the controller
    /// rely on. Get this wrong and two players see the same vault with its
    /// contents in different places.
    /// </summary>
    private bool Resolve(int index, out StorageVaultBlock block, out int local)
    {
        block = null;
        local = 0;
        if (index < 0) return false;

        int cursor = index;
        foreach (var m in members)
        {
            if (m is not StorageVaultBlock v) continue;

            int n = v.SlotsPerBlock;
            if (cursor < n) { block = v; local = cursor; return true; }
            cursor -= n;
        }
        return false;
    }

    public ItemStack GetSlot(int index) =>
        Resolve(index, out var block, out int local) ? block.GetLocalSlot(local) : null;

    public void SetSlot(int index, ItemStack stack)
    {
        if (!Resolve(index, out var block, out int local)) return;
        block.SetLocalSlot(local, stack);
        Changed?.Invoke();
    }

    public int Add(ItemDefinition item, int amount)
    {
        if (item == null || amount <= 0) return amount;

        int remaining = amount;
        int count = SlotCount;

        // Partial stacks first, then empties — same density rule as a chest, so
        // a vault does not open a fresh slot for every delivery.
        for (int i = 0; i < count && remaining > 0; i++)
        {
            ItemStack s = GetSlot(i);
            if (s == null || s.item != item || s.amount >= item.MaxStack) continue;

            int moved = Math.Min(item.MaxStack - s.amount, remaining);
            s.amount += moved;
            remaining -= moved;
            SetSlot(i, s);
        }

        for (int i = 0; i < count && remaining > 0; i++)
        {
            if (GetSlot(i) != null) continue;
            int moved = Math.Min(item.MaxStack, remaining);
            SetSlot(i, new ItemStack(item, moved));
            remaining -= moved;
        }

        return remaining;
    }

    // ── Lifecycle ─────────────────────────────────────────────────────────────

    public override void OnFormed()
    {
        if (Controller is StorageVaultBlock c) c.RefreshShell();

        // A vault that just changed shape may have just become reachable by a
        // pipe run, or stopped being.
        PipeResolver.MarkEndpointsDirty(construct);
    }

    public override void OnDisbanded()
    {
        if (Controller is StorageVaultBlock c) c.ClearShell();
    }

    /// <summary>Every port block fitted to this vault. What pipes actually talk to.</summary>
    public void CollectPorts(List<VaultPortBlock> into)
    {
        into.Clear();
        foreach (var m in members)
            if (m is VaultPortBlock p) into.Add(p);
    }

    public void NotifyChanged() => Changed?.Invoke();

    /// <summary>
    /// Pushes the contents to any player with this vault open. Called after a
    /// pipe moves something — a window that silently goes stale the moment a
    /// machine touches the vault is worse than no window.
    /// </summary>
    public void NotifyViewers()
    {
        if (Controller is not StorageVaultBlock c) return;
        var nob = c.GetComponent<FishNet.Object.NetworkObject>();
        if (nob != null) StorageManager.Instance?.ServerNotifyChanged(nob);
    }
}
