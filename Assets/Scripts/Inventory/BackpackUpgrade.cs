// Scripts/Inventory/BackpackUpgrade.cs
//
// How big the backpack is, and what makes it bigger.
//
// ── ONE SOCKET, AND THE UPGRADE IS SPENT ──────────────────────────────────────
//
// There is a single upgrade socket beside the grid. Drop the right upgrade into
// it and the item is CONSUMED: the rows unlock and the socket moves on to the
// next tier, or disappears entirely once the pack is fully upgraded.
//
// An earlier version kept two sockets and derived the tier from what was sitting
// in them, so pulling an upgrade back out shrank the pack again. Reversible is a
// nice property but it is the wrong one here: it makes the upgrade a key you
// leave in a lock rather than a thing you did, it needs a rule for what happens
// to items in rows that are about to vanish, and it spends two permanent slots
// of panel on a decision the player makes twice in a playthrough.
//
// Spending the item means the tier is real state and has to be stored and synced
// — see PlayerInventory.tier — rather than recomputed from slot contents.
using UnityEngine;

public enum BackpackTier
{
    /// <summary>No upgrades applied. Three rows.</summary>
    Base = 0,
    /// <summary>Iron applied. Five rows.</summary>
    Iron = 1,
    /// <summary>Gold applied. Seven rows, and the socket is gone.</summary>
    Gold = 2,
}

public static class BackpackUpgrades
{
    /// <summary>Columns in the backpack grid. Rows are slots / this.</summary>
    public const int Columns = 10;

    public const int BaseSlots = 30;   // 3 rows
    public const int IronSlots = 50;   // 5 rows
    public const int GoldSlots = 70;   // 7 rows

    /// <summary>The largest the backpack can ever be. Slot arrays are sized to this.</summary>
    public const int MaxSlots = GoldSlots;

    public const BackpackTier MaxTier = BackpackTier.Gold;

    public const string IronItemId = "Item_BackpackIron";
    public const string GoldItemId = "Item_BackpackGold";

    /// <summary>How many backpack slots a tier unlocks.</summary>
    public static int SlotsFor(BackpackTier tier) => tier switch
    {
        BackpackTier.Gold => GoldSlots,
        BackpackTier.Iron => IronSlots,
        _                 => BaseSlots,
    };

    public static int RowsFor(BackpackTier tier) => SlotsFor(tier) / Columns;

    /// <summary>Which tier an upgrade item grants, or null when it is not an upgrade.</summary>
    public static BackpackTier? TierGrantedBy(ItemDefinition item)
    {
        if (item == null) return null;

        string id = ItemRegistry.Instance?.GetId(item);
        if (string.IsNullOrEmpty(id)) return null;

        if (id == IronItemId) return BackpackTier.Iron;
        if (id == GoldItemId) return BackpackTier.Gold;
        return null;
    }

    public static bool IsUpgrade(ItemDefinition item) => TierGrantedBy(item) != null;

    /// <summary>
    /// The tier the socket is waiting for, or null when the pack is maxed and the
    /// socket should not be drawn at all.
    ///
    /// Strictly the NEXT one up. Gold cannot be applied to a base pack — the
    /// tiers are a ladder, and letting Gold skip Iron would make the Iron upgrade
    /// something you regret picking up.
    /// </summary>
    public static BackpackTier? NextTierAfter(BackpackTier current) => current switch
    {
        BackpackTier.Base => BackpackTier.Iron,
        BackpackTier.Iron => BackpackTier.Gold,
        _                 => null,
    };

    /// <summary>True when this item is exactly what the socket wants right now.</summary>
    public static bool CanApply(ItemDefinition item, BackpackTier current)
    {
        BackpackTier? granted = TierGrantedBy(item);
        BackpackTier? wanted  = NextTierAfter(current);
        return granted != null && wanted != null && granted.Value == wanted.Value;
    }

    public static string NameFor(BackpackTier tier) => tier switch
    {
        BackpackTier.Iron => "Iron Upgrade",
        BackpackTier.Gold => "Gold Upgrade",
        _                 => "Upgrade",
    };

    /// <summary>Short label drawn in the empty socket, so it is obvious what fits.</summary>
    public static string HintFor(BackpackTier current)
    {
        BackpackTier? next = NextTierAfter(current);
        return next == null ? string.Empty : next.Value.ToString().ToUpperInvariant();
    }

    public static Color ColorFor(BackpackTier tier) => tier switch
    {
        BackpackTier.Iron => new Color(0.80f, 0.82f, 0.86f),
        BackpackTier.Gold => new Color(1f,    0.78f, 0.22f),
        _                 => new Color(0.62f, 0.62f, 0.64f),
    };
}
