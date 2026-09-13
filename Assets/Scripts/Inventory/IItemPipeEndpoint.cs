// Scripts/Inventory/IItemPipeEndpoint.cs
//
// Something an item pipe network is willing to talk to: a chest with an access
// point, or a storage vault's port. A plain chest is not one — you walk to it.
public interface IItemPipeEndpoint
{
    /// <summary>What actually holds the items, or null when this endpoint is not usable.</summary>
    IItemContainer ItemEndpoint { get; }

    bool ItemCanGive { get; }
    bool ItemCanTake { get; }

    /// <summary>Items per second this endpoint will move. The network takes the lower of the two.</summary>
    float ItemThroughput { get; }
}

public static class ItemContainerExtensions
{
    /// <summary>
    /// Moves up to <paramref name="maxItems"/> items from one container to
    /// another. Returns how many actually moved.
    ///
    /// Partial stacks are handled honestly: IItemContainer.Add returns the
    /// LEFTOVER, so what got in is what we asked for minus that, and only that
    /// much is taken off the source. Assuming a full stack landed is how items
    /// get deleted by a full destination.
    /// </summary>
    public static int Transfer(IItemContainer from, IItemContainer to, int maxItems)
    {
        if (from == null || to == null || from == to || maxItems <= 0) return 0;

        int moved = 0;

        for (int i = 0; i < from.SlotCount && moved < maxItems; i++)
        {
            ItemStack stack = from.GetSlot(i);
            if (stack == null || stack.item == null || stack.amount <= 0) continue;

            int want = System.Math.Min(stack.amount, maxItems - moved);
            int leftover = to.Add(stack.item, want);
            int accepted = want - leftover;
            if (accepted <= 0) continue;

            stack.amount -= accepted;
            from.SetSlot(i, stack.amount > 0 ? stack : null);
            moved += accepted;
        }

        return moved;
    }

    public static int CountItems(this IItemContainer c)
    {
        if (c == null) return 0;
        int total = 0;
        for (int i = 0; i < c.SlotCount; i++)
        {
            ItemStack s = c.GetSlot(i);
            if (s != null && s.item != null) total += s.amount;
        }
        return total;
    }

    public static int UsedSlots(this IItemContainer c)
    {
        if (c == null) return 0;
        int used = 0;
        for (int i = 0; i < c.SlotCount; i++)
        {
            ItemStack s = c.GetSlot(i);
            if (s != null && s.item != null && s.amount > 0) used++;
        }
        return used;
    }
}
