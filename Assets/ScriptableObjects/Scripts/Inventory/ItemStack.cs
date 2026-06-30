// Scripts/Inventory/ItemStack.cs
// not a MonoBehaviour - just a data class
[System.Serializable]
public class ItemStack
{
    public ItemDefinition item;
    public int amount;

    public ItemStack() { }

    public ItemStack(ItemDefinition item, int amount)
    {
        this.item = item;
        this.amount = amount;
    }

    public ItemStack Clone(int newAmount = -1)
    {
        return new ItemStack(item, newAmount >= 0 ? newAmount : amount);
    }
}
