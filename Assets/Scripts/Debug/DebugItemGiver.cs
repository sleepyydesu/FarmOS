// Scripts/Debug/DebugItemGiver.cs
// Attach to any GameObject in the GameWorld scene (no NetworkObject needed).
// Press G (Get items) to give the local player a stack of every registered
// item. F stays free for world interaction (seats, lifts, engines, fuel).
// Remove before shipping.
using UnityEngine;
using UnityEngine.InputSystem;

public class DebugItemGiver : MonoBehaviour
{
    public int amount = 50;

    void Update()
    {
        if (Keyboard.current == null || !Keyboard.current.gKey.wasPressedThisFrame) return;
        if (LaptopUI.IsOpen || InventorySystem.IsSearchFocused) return;

        // Route through a ServerRpc so it also works for JOINING clients —
        // ServerAdd is a [Server] method and only works when called on the host.
        var placer = FarmOS.DronePlacer.LocalInstance;
        if (placer != null)
        {
            placer.RpcRequestDebugItems(amount);
            Debug.Log($"DebugItemGiver: requested items from server ({amount}x stackables, 1x non-stackables).");
            return;
        }

        PlayerInventory inv = PlayerInventory.LocalInstance;
        if (inv == null) { Debug.LogWarning("DebugItemGiver: no local PlayerInventory."); return; }

        if (ItemRegistry.Instance == null) { Debug.LogWarning("DebugItemGiver: no ItemRegistry."); return; }

        foreach (var item in ItemRegistry.Instance.items)
        {
            if (item == null) continue;

            // Non-stackable items (tools like the Connector/Lift, maxStack = 1)
            // would fill the whole inventory with 50 single-slot copies — give
            // exactly one, and skip it if the player already has one.
            if (item.MaxStack <= 1)
            {
                if (!HasItem(inv, item)) inv.ServerAdd(item, 1);
                continue;
            }

            inv.ServerAdd(item, amount);
        }

        Debug.Log($"DebugItemGiver: gave items ({amount}x stackables, 1x non-stackables).");
    }

    static bool HasItem(PlayerInventory inv, ItemDefinition item)
    {
        for (int i = 0; i < PlayerInventory.TotalSlots; i++)
        {
            ItemStack stack = inv.GetSlot(i);
            if (stack?.item == item && stack.amount > 0) return true;
        }
        return false;
    }
}
