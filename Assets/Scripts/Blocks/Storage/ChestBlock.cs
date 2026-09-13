// Scripts/Blocks/Storage/ChestBlock.cs
//
// The small, honest container: a fixed number of slots, opened by walking up to
// it and pressing F. It is NOT a pipe endpoint — ChestAccessBlock is the variant
// that machines can reach, and keeping them separate is what makes "wire this
// one into the network" a decision.
//
// A VehiclePart rather than a plain BaseBlock, for the same reason the tank is:
// it keeps its own collider, so a raycast lands on THIS chest rather than on the
// construct's merged collision box.
using System;
using UnityEngine;

public class ChestBlock : VehiclePart, IItemContainer
{
    [Header("Chest")]
    [Min(1)] public int slotCount = 18;

    [NonSerialized] protected ItemStack[] slots;

    public int SlotCount => slots != null ? slots.Length : Mathf.Max(1, slotCount);
    public event Action Changed;

    /// <summary>Name shown at the top of the container window.</summary>
    public virtual string ContainerName => "Chest";

    protected virtual void Awake() => EnsureSlots();

    protected void EnsureSlots()
    {
        if (slots != null && slots.Length == Mathf.Max(1, slotCount)) return;

        var old = slots;
        slots = new ItemStack[Mathf.Max(1, slotCount)];

        // Resizing in the inspector mid-play should not silently eat what is
        // already in the chest.
        if (old != null)
            for (int i = 0; i < old.Length && i < slots.Length; i++)
                slots[i] = old[i];
    }

    public ItemStack GetSlot(int index)
    {
        EnsureSlots();
        return index >= 0 && index < slots.Length ? slots[index] : null;
    }

    public void SetSlot(int index, ItemStack stack)
    {
        EnsureSlots();
        if (index < 0 || index >= slots.Length) return;

        slots[index] = (stack == null || stack.item == null || stack.amount <= 0) ? null : stack;
        RaiseChanged();
    }

    /// <summary>Adds what it can and returns the LEFTOVER — never assume it all fit.</summary>
    public int Add(ItemDefinition item, int amount)
    {
        if (item == null || amount <= 0) return amount;
        EnsureSlots();

        int remaining = amount;

        // Top up partial stacks first, so a chest fills densely instead of
        // opening a new slot for every delivery.
        for (int i = 0; i < slots.Length && remaining > 0; i++)
        {
            ItemStack s = slots[i];
            if (s == null || s.item != item || s.amount >= item.MaxStack) continue;

            int moved = Mathf.Min(item.MaxStack - s.amount, remaining);
            s.amount += moved;
            remaining -= moved;
        }

        for (int i = 0; i < slots.Length && remaining > 0; i++)
        {
            if (slots[i] != null) continue;
            int moved = Mathf.Min(item.MaxStack, remaining);
            slots[i] = new ItemStack(item, moved);
            remaining -= moved;
        }

        if (remaining != amount) RaiseChanged();
        return remaining;
    }

    protected void RaiseChanged() => Changed?.Invoke();

    // Chests take no Connector wiring — they are reached by hand or by pipe.
    public override bool HasConnectionPoint => false;
    public override bool CanConnectTo(VehiclePart other) => false;

    public override void OnPlaced()
    {
        base.OnPlaced();
        // A chest appearing next to a run of item pipe changes what that run
        // talks to, and the pipes have no way to notice on their own.
        PipeResolver.MarkEndpointsDirty(construct);
    }

    public override void OnRemoved()
    {
        PipeResolver.MarkEndpointsDirty(construct);
        base.OnRemoved();
    }
}
