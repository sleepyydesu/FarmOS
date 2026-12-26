// Scripts/Inventory/CreativeCatalog.cs
//
// Every item in the game, as a browsable list.
//
// This replaces the old creative mode, which POURED the registry into the
// player's forty slots. That had two problems and the second one is the reason
// this file exists:
//
//   1. The registry outgrows the backpack the moment you add a dozen blocks, and
//      the items that did not fit were simply missing with a warning in a log
//      nobody reads.
//   2. The top-up tick refilled from the registry every two seconds, in registry
//      order, into the first EMPTY slot. So the instant you pulled a stack out of
//      a slot, the top-up put the first registry item — the wood block — straight
//      back into the hole you had just made. That is the "why is there a wood
//      block where my empty slot should be" bug, and no amount of tuning the
//      refill fixes it: the inventory is the wrong place to keep the catalogue.
//
// So the catalogue is now its own list that the player takes FROM and never puts
// back INTO, exactly like Minecraft's creative tab or Scrap Mechanic's build
// menu, and the actual inventory is left alone.
using System.Collections.Generic;
using UnityEngine;

public static class CreativeCatalog
{
    private static readonly List<ItemDefinition> all = new();
    private static readonly List<ItemDefinition> filtered = new();
    private static bool built;

    /// <summary>Items matching the last Filter() call. Rebuilt in place, never reallocated.</summary>
    public static IReadOnlyList<ItemDefinition> Visible => filtered;

    public static int Count => filtered.Count;

    public static ItemDefinition At(int index) =>
        index >= 0 && index < filtered.Count ? filtered[index] : null;

    /// <summary>Reads the registry once. Call Invalidate() if items are added at runtime.</summary>
    public static void Build()
    {
        if (built) return;
        built = true;

        all.Clear();
        ItemRegistry registry = ItemRegistry.Instance;
        if (registry == null) return;

        foreach (ItemDefinition item in registry.items)
            if (item != null) all.Add(item);

        // Grouped by category, then alphabetical inside it. Registry order is
        // whatever order the setup scripts happened to run in — meaningless to
        // look at, and it changes whenever someone adds a system.
        all.Sort((a, b) =>
        {
            int byCat = ((int)a.category).CompareTo((int)b.category);
            if (byCat != 0) return byCat;
            return string.Compare(a.itemName, b.itemName, System.StringComparison.OrdinalIgnoreCase);
        });

        filtered.Clear();
        filtered.AddRange(all);
    }

    public static void Invalidate()
    {
        built = false;
        all.Clear();
        filtered.Clear();
    }

    /// <summary>Narrow the visible list by category tab and search text.</summary>
    public static void Filter(ItemCategory[] categories, string search)
    {
        Build();

        filtered.Clear();
        string lower = string.IsNullOrEmpty(search) ? null : search.ToLowerInvariant();

        foreach (ItemDefinition item in all)
        {
            if (categories != null && System.Array.IndexOf(categories, item.category) < 0) continue;

            if (lower != null)
            {
                string name = item.itemName ?? item.name;
                if (string.IsNullOrEmpty(name) || !name.ToLowerInvariant().Contains(lower))
                    continue;
            }

            filtered.Add(item);
        }
    }

    /// <summary>
    /// What a catalogue slot hands you. A full stack, because in creative the
    /// only reason to take fewer is to put some back, and there is nowhere to
    /// put them back TO.
    /// </summary>
    public static ItemStack StackFor(ItemDefinition item) =>
        item == null ? null : new ItemStack(item, item.MaxStack);

    /// <summary>The stack a catalogue slot at this index displays.</summary>
    public static ItemStack StackAt(int index) => StackFor(At(index));
}
