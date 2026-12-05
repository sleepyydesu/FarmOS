// Scripts/FarmOS/Drone/DroneCargo.cs
//
// A drone's cargo hold — a real item container, so the same window that opens
// a chest opens a drone (right-click it), and the same StorageManager gestures
// move items in and out. Contents live on the SERVER only, exactly like a
// chest: clients see them through StorageManager snapshots.
//
// Drone scripts use it too: harvest() fills it, plant() takes seeds from it,
// unload() empties it into a chest.
using System;
using FishNet.Object;
using UnityEngine;

[DisallowMultipleComponent]
public class DroneCargo : MonoBehaviour, IItemContainer
{
    /// <summary>Slots in the hold — one row of the container window.</summary>
    public const int Slots = 10;

    private readonly ItemStack[] slots = new ItemStack[Slots];
    private NetworkObject nob;

    public event Action Changed;

    public int SlotCount => Slots;

    private void Awake() => nob = GetComponent<NetworkObject>();

    public ItemStack GetSlot(int index) =>
        index >= 0 && index < Slots ? slots[index] : null;

    public void SetSlot(int index, ItemStack stack)
    {
        if (index < 0 || index >= Slots) return;
        slots[index] = stack?.item != null && stack.amount > 0 ? stack : null;
        RaiseChanged();
    }

    /// <summary>Adds what fits; returns the leftover.</summary>
    public int Add(ItemDefinition item, int amount)
    {
        int left = AddInternal(item, amount);
        if (left != amount) RaiseChanged();
        return left;
    }

    /// <summary>Adds every (item, amount) pair, or nothing at all if they don't all fit.</summary>
    public bool TryAddAll(params (ItemDefinition item, int amount)[] items)
    {
        var backup = Snapshot();
        foreach (var (item, amount) in items)
            if (AddInternal(item, amount) > 0)
            {
                Restore(backup);
                return false;
            }
        RaiseChanged();
        return true;
    }

    /// <summary>Removes one item matching the filter. Returns the item, or null if none.</summary>
    public ItemDefinition TakeOne(Func<ItemDefinition, bool> match)
    {
        for (int i = 0; i < Slots; i++)
        {
            ItemStack s = slots[i];
            if (s?.item == null || s.amount <= 0 || !match(s.item)) continue;

            ItemDefinition item = s.item;
            s.amount--;
            if (s.amount <= 0) slots[i] = null;
            RaiseChanged();
            return item;
        }
        return null;
    }

    public int TotalItems
    {
        get
        {
            int n = 0;
            foreach (ItemStack s in slots) if (s?.item != null) n += s.amount;
            return n;
        }
    }

    public int Count(Func<ItemDefinition, bool> match)
    {
        int n = 0;
        foreach (ItemStack s in slots) if (s?.item != null && match(s.item)) n += s.amount;
        return n;
    }

    /// <summary>Empties the hold into a container. Returns how many items moved.</summary>
    public int MoveAllInto(IItemContainer target)
    {
        if (target == null) return 0;
        int moved = 0;
        for (int i = 0; i < Slots; i++)
        {
            ItemStack s = slots[i];
            if (s?.item == null || s.amount <= 0) continue;
            int left = target.Add(s.item, s.amount);
            moved += s.amount - left;
            slots[i] = left > 0 ? new ItemStack(s.item, left) : null;
        }
        if (moved > 0) RaiseChanged();
        return moved;
    }

    // ── Save support ──────────────────────────────────────────────────────────
    public ItemStack[] Snapshot()
    {
        var copy = new ItemStack[Slots];
        for (int i = 0; i < Slots; i++) copy[i] = slots[i]?.Clone();
        return copy;
    }

    public void Restore(ItemStack[] from)
    {
        for (int i = 0; i < Slots; i++)
            slots[i] = from != null && i < from.Length && from[i]?.item != null ? from[i].Clone() : null;
        RaiseChanged();
    }

    // ── Internals ─────────────────────────────────────────────────────────────
    private int AddInternal(ItemDefinition item, int amount)
    {
        if (item == null || amount <= 0) return 0;
        int max = item.MaxStack;

        for (int i = 0; i < Slots && amount > 0; i++)
        {
            ItemStack s = slots[i];
            if (s?.item != item || s.amount >= max) continue;
            int m = Mathf.Min(max - s.amount, amount);
            s.amount += m;
            amount -= m;
        }
        for (int i = 0; i < Slots && amount > 0; i++)
        {
            if (slots[i] != null) continue;
            int m = Mathf.Min(max, amount);
            slots[i] = new ItemStack(item, m);
            amount -= m;
        }
        return amount;
    }

    private void RaiseChanged()
    {
        Changed?.Invoke();
        // Anyone with the drone's window open sees it update live — e.g. while
        // a script is harvesting into it.
        if (nob != null && nob.IsServerInitialized)
            StorageManager.Instance?.ServerNotifyChanged(nob);
    }
}
