using System;

public interface IItemContainer
{
    int SlotCount { get; }
    event Action Changed;

    ItemStack GetSlot(int index);
    void SetSlot(int index, ItemStack stack);
    int Add(ItemDefinition item, int amount);
}
