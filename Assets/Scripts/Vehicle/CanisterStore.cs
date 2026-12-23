// Scripts/Vehicle/CanisterStore.cs
//
// The diesel engine's fuel slot: up to 20 Fuel Canisters. The engine opens the
// next one when its own small tank runs dry.
using System;
using UnityEngine;

public sealed class CanisterStore : IItemContainer, IItemRules
{
    public const int Max = 20;

    private ItemStack slot;
    public event Action Changed;

    public int SlotCount => 1;
    public int Count => slot != null ? slot.amount : 0;

    public static bool IsFuelCan(ItemDefinition item) =>
        item != null && item.toolBehaviour == ToolBehaviour.FuelCanister && item.containsFluid != null && item.containsFluid.isFuel;

    public bool Accepts(int index, ItemDefinition item) => index == 0 && IsFuelCan(item) && (slot == null || slot.item == item);
    public int Limit(int index, ItemDefinition item) => index == 0 ? Max : 0;

    public ItemStack GetSlot(int index) => index == 0 ? slot : null;

    public void SetSlot(int index, ItemStack stack)
    {
        if (index != 0) return;
        slot = stack == null || stack.item == null || stack.amount <= 0 ? null : new ItemStack(stack.item, Mathf.Min(stack.amount, Max));
        Changed?.Invoke();
    }

    public int Add(ItemDefinition item, int amount)
    {
        if (amount <= 0 || !Accepts(0, item)) return amount;
        int n = Mathf.Min(amount, Max - Count);
        if (n <= 0) return amount;
        slot = new ItemStack(item, Count + n);
        Changed?.Invoke();
        return amount - n;
    }

    /// <summary>Uses one up. Returns the fuel energy in it, 0 when there is none.</summary>
    public float OpenOne()
    {
        if (slot == null) return 0f;
        float energy = slot.item.containsFluid.EnergyIn(slot.item.fluidAmount);
        SetSlot(0, new ItemStack(slot.item, slot.amount - 1));
        return energy;
    }
}
