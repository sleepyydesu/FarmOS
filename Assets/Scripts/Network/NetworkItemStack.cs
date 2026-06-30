// Scripts/Network/NetworkItemStack.cs
//
// A lightweight, network-serializable representation of an inventory slot.
// FishNet can serialize plain structs with primitive fields natively, so this
// travels inside SyncList<NetworkItemStack> without a custom serializer.
//
// Conversion to/from the richer ItemStack (which holds a ScriptableObject
// reference) is done locally using ItemRegistry.
using System;
using UnityEngine;

[Serializable]
public struct NetworkItemStack : IEquatable<NetworkItemStack>
{
    /// <summary>ItemRegistry asset name, e.g. "Item_WoodBlock". Empty = slot is empty.</summary>
    public string itemId;
    public int    amount;

    public bool IsEmpty => string.IsNullOrEmpty(itemId) || amount <= 0;

    public static readonly NetworkItemStack Empty = new NetworkItemStack { itemId = string.Empty, amount = 0 };

    // ── Conversion helpers ────────────────────────────────────────────────────
    /// <summary>Resolve to a full ItemStack using the ItemRegistry. Returns null if empty or unknown.</summary>
    public ItemStack ToItemStack()
    {
        if (IsEmpty) return null;
        ItemDefinition def = ItemRegistry.Instance?.Get(itemId);
        if (def == null)
        {
            Debug.LogWarning($"[NetworkItemStack] Unknown item ID '{itemId}'");
            return null;
        }
        return new ItemStack(def, amount);
    }

    /// <summary>Create from an ItemStack. Returns Empty if stack is null or item not registered.</summary>
    public static NetworkItemStack From(ItemStack stack)
    {
        if (stack?.item == null || stack.amount <= 0) return Empty;
        string id = ItemRegistry.Instance?.GetId(stack.item) ?? string.Empty;
        if (string.IsNullOrEmpty(id))
        {
            Debug.LogWarning($"[NetworkItemStack] Item '{stack.item.itemName}' is not in the ItemRegistry.");
            return Empty;
        }
        return new NetworkItemStack { itemId = id, amount = stack.amount };
    }

    // ── IEquatable ────────────────────────────────────────────────────────────
    public bool Equals(NetworkItemStack other) =>
        itemId == other.itemId && amount == other.amount;

    public override bool Equals(object obj) =>
        obj is NetworkItemStack other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(itemId, amount);

    public static bool operator ==(NetworkItemStack a, NetworkItemStack b) => a.Equals(b);
    public static bool operator !=(NetworkItemStack a, NetworkItemStack b) => !a.Equals(b);

    public override string ToString() =>
        IsEmpty ? "[empty]" : $"{itemId} ×{amount}";
}
