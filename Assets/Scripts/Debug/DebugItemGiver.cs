// Scripts/Debug/DebugItemGiver.cs
// Attach to any GameObject in the GameWorld scene (no NetworkObject needed).
// Press F (Interact) to give the local player a stack of every registered item.
// Remove before shipping.
using UnityEngine;

public class DebugItemGiver : MonoBehaviour
{
    public int amount = 50;

    void Update()
    {
        if (InputManager.Instance == null) return;
        if (!InputManager.Instance.InteractPressed) return;

        PlayerInventory inv = PlayerInventory.LocalInstance;
        if (inv == null) { Debug.LogWarning("DebugItemGiver: no local PlayerInventory."); return; }

        if (ItemRegistry.Instance == null) { Debug.LogWarning("DebugItemGiver: no ItemRegistry."); return; }

        foreach (var item in ItemRegistry.Instance.items)
            inv.ServerAdd(item, amount);

        Debug.Log($"DebugItemGiver: gave {amount}x of each item.");
    }
}
