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
using System.Collections.Generic;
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

    // ── Choosing items by name: unload("wheat"), count("seeds"), seeds("tomato") ──

    private static string Norm(string s) => (s ?? "").Trim().ToLowerInvariant().Replace('_', ' ');

    /// <summary>
    /// An item's name as a script would write it: "wheat" for Wheat, "wheat seeds"
    /// for Wheat Seeds, plurals either way. "potato seeds" also finds the Potato,
    /// which is its own seed.
    /// </summary>
    public static bool NameMatches(ItemDefinition item, string what)
    {
        if (item == null || string.IsNullOrEmpty(item.itemName)) return false;
        string n = Norm(item.itemName), w = Norm(what);
        if (n == w || n + "s" == w || n == w + "s") return true;
        if (item.plantsCrop != null && (w.EndsWith(" seeds") || w.EndsWith(" seed")))
        {
            string crop = w.Substring(0, w.LastIndexOf(' '));
            string c = Norm(item.plantsCrop.cropName);
            return c == crop || c + "s" == crop;
        }
        return false;
    }

    /// <summary>
    /// A test for the items a script named. "" or "all" = everything, "seeds" =
    /// anything that plants a crop, "crops" = everything that doesn't, or an item
    /// name. Several, separated by '|', match any of them. A name no item has is
    /// an error, so a typo stops the script instead of quietly doing nothing.
    /// </summary>
    public static Func<ItemDefinition, bool> Matcher(string spec, out string error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(spec)) return _ => true;

        var tests = new List<Func<ItemDefinition, bool>>();
        foreach (string raw in spec.Split('|'))
        {
            string w = Norm(raw);
            if (w.Length == 0) continue;
            if (w is "all" or "everything" or "any") { tests.Add(_ => true); continue; }
            if (w is "seeds" or "seed") { tests.Add(i => i.plantsCrop != null); continue; }
            if (w is "crops" or "crop" or "produce") { tests.Add(i => i.plantsCrop == null); continue; }

            bool known = false;
            if (ItemRegistry.Instance != null)
                foreach (ItemDefinition i in ItemRegistry.Instance.items)
                    if (NameMatches(i, w)) { known = true; break; }
            if (!known)
            {
                error = $"There's no item called \"{raw.Trim()}\". Use an item's name such as \"wheat\" or \"wheat seeds\", or \"seeds\" / \"crops\"";
                return null;
            }
            tests.Add(i => NameMatches(i, w));
        }
        if (tests.Count == 0) return _ => true;
        return i => i != null && tests.Exists(t => t(i));
    }

    /// <summary>Items that plant this crop ("wheat" finds Wheat Seeds, "potato" the Potato). Empty = any seeds.</summary>
    public static Func<ItemDefinition, bool> SeedsFor(string crop, out string error)
    {
        error = null;
        string c = Norm(crop);
        if (c.Length == 0) return i => i != null && i.plantsCrop != null;

        bool Plants(ItemDefinition i)
        {
            if (i == null || i.plantsCrop == null) return false;
            string n = Norm(i.plantsCrop.cropName);
            return n == c || n + "s" == c || n == c + "s";
        }
        bool known = false;
        if (ItemRegistry.Instance != null)
            foreach (ItemDefinition i in ItemRegistry.Instance.items)
                if (Plants(i)) { known = true; break; }
        if (!known) { error = $"There's no crop called \"{crop.Trim()}\". Try \"wheat\", \"carrot\", \"potato\" or \"tomato\""; return null; }
        return Plants;
    }

    /// <summary>
    /// How many of each slot an unload() may take.
    ///   except = false: up to <paramref name="amount"/> of the matching items (-1 = all of them).
    ///   except = true:  everything that does NOT match, plus the matching items
    ///                   beyond the <paramref name="amount"/> to keep aboard (-1 = keep all of them).
    /// </summary>
    public int[] Plan(Func<ItemDefinition, bool> match, int amount, bool except)
    {
        var plan = new int[Slots];
        int budget = except ? (amount < 0 ? 0 : Mathf.Max(0, Count(match) - amount))
                            : amount < 0 ? int.MaxValue : amount;
        for (int i = 0; i < Slots; i++)
        {
            ItemStack s = slots[i];
            if (s?.item == null || s.amount <= 0) continue;
            bool m = match(s.item);
            if (except && !m) plan[i] = s.amount;
            else if (m)
            {
                int n = Mathf.Min(s.amount, budget);
                plan[i] = n;
                budget -= n;
            }
        }
        return plan;
    }

    public static int Total(int[] plan)
    {
        int n = 0;
        if (plan != null) foreach (int p in plan) n += p;
        return n;
    }

    /// <summary>Moves what the plan allows into a container. Returns how many moved; the plan is used up as it goes.</summary>
    public int MoveInto(IItemContainer target, int[] plan)
    {
        if (target == null || plan == null) return 0;
        int moved = 0;
        for (int i = 0; i < Slots; i++)
        {
            ItemStack s = slots[i];
            if (s?.item == null || s.amount <= 0 || plan[i] <= 0) continue;
            int want = Mathf.Min(s.amount, plan[i]);
            int accepted = want - target.Add(s.item, want);
            if (accepted <= 0) continue;
            plan[i] -= accepted;
            moved += accepted;
            int rest = s.amount - accepted;
            slots[i] = rest > 0 ? new ItemStack(s.item, rest) : null;
        }
        if (moved > 0) RaiseChanged();
        return moved;
    }

    /// <summary>
    /// The hold as a pipe sees it during a filtered unload(): only what the plan
    /// still allows, so the pod's port pushes exactly that and then stops.
    /// </summary>
    public IItemContainer View(int[] plan) => new PlannedView(this, plan);

    private sealed class PlannedView : IItemContainer
    {
        private readonly DroneCargo hold;
        private readonly int[] left;
        private readonly ItemDefinition[] item = new ItemDefinition[Slots];

        public PlannedView(DroneCargo hold, int[] plan)
        {
            this.hold = hold;
            left = (int[])plan.Clone();
            for (int i = 0; i < Slots; i++) item[i] = hold.slots[i]?.item;
        }

        public int SlotCount => Slots;
        public event Action Changed { add => hold.Changed += value; remove => hold.Changed -= value; }

        private int Shown(int i)
        {
            ItemStack s = hold.GetSlot(i);
            return s?.item != null && s.item == item[i] ? Mathf.Min(s.amount, left[i]) : 0;
        }

        public ItemStack GetSlot(int i)
        {
            if (i < 0 || i >= Slots) return null;
            int n = Shown(i);
            return n > 0 ? new ItemStack(item[i], n) : null;
        }

        public void SetSlot(int i, ItemStack stack)
        {
            if (i < 0 || i >= Slots) return;
            int shown = Shown(i);
            int now = stack?.item == item[i] ? stack.amount : 0;
            int taken = Mathf.Clamp(shown - now, 0, shown);
            if (taken == 0) return;
            ItemStack s = hold.GetSlot(i);
            left[i] -= taken;
            int rest = s.amount - taken;
            hold.SetSlot(i, rest > 0 ? new ItemStack(s.item, rest) : null);
        }

        public int Add(ItemDefinition what, int amount) => amount;    // nothing goes back in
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
