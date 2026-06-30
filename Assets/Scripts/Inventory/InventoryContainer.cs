using System;
using UnityEngine;

public class InventoryContainer : MonoBehaviour, IItemContainer
{
    [Min(1)]
    [SerializeField] private int slotCount = 20;
    [SerializeField] private ItemStack[] startingSlots;

    private ItemStack[] slots;

    public int SlotCount => slots != null ? slots.Length : Mathf.Max(1, slotCount);
    public event Action Changed;

    private void Awake()
    {
        slots = new ItemStack[Mathf.Max(1, slotCount)];

        for (int i = 0; i < slots.Length; i++)
        {
            if (startingSlots == null || i >= startingSlots.Length || IsEmpty(startingSlots[i]))
                continue;

            slots[i] = startingSlots[i].Clone();
        }
    }

    public ItemStack GetSlot(int index)
    {
        return IsValidIndex(index) ? slots[index] : null;
    }

    public void SetSlot(int index, ItemStack stack)
    {
        if (!IsValidIndex(index)) return;

        slots[index] = IsEmpty(stack) ? null : stack;
        Changed?.Invoke();
    }

    public int Add(ItemDefinition item, int amount)
    {
        if (item == null || amount <= 0) return amount;

        int remaining = amount;

        for (int i = 0; i < slots.Length && remaining > 0; i++)
        {
            ItemStack stack = slots[i];
            if (IsEmpty(stack) || stack.item != item || stack.amount >= item.MaxStack)
                continue;

            int moved = Mathf.Min(item.MaxStack - stack.amount, remaining);
            stack.amount += moved;
            remaining -= moved;
        }

        for (int i = 0; i < slots.Length && remaining > 0; i++)
        {
            if (!IsEmpty(slots[i])) continue;

            int moved = Mathf.Min(item.MaxStack, remaining);
            slots[i] = new ItemStack(item, moved);
            remaining -= moved;
        }

        if (remaining != amount)
            Changed?.Invoke();

        return remaining;
    }

    private bool IsValidIndex(int index) =>
        slots != null && index >= 0 && index < slots.Length;

    private static bool IsEmpty(ItemStack stack) =>
        stack == null || stack.item == null || stack.amount <= 0;
}
