// Scripts/Network/ItemRegistry.cs
//
// Maps stable string IDs → ItemDefinition ScriptableObjects.
// Because ScriptableObjects cannot travel over the network, all inventory
// messages send the item's string ID instead.  Every client loads the same
// registry from Resources and resolves IDs to full definitions locally.
//
// Setup:
//   1. Create the asset:  right-click in Project → Create → Game → Item Registry
//   2. Place it at:       Assets/Resources/ItemRegistry.asset   (exact path)
//   3. Drag every ItemDefinition asset into the "Items" list.
//   4. The ID for each item defaults to its asset name (e.g. "Item_WoodBlock").
//      Never rename an asset after players have saved data referencing it.
using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(fileName = "ItemRegistry", menuName = "Game/Item Registry")]
public class ItemRegistry : ScriptableObject
{
    // ── Singleton ─────────────────────────────────────────────────────────────
    private static ItemRegistry _instance;
    public static ItemRegistry Instance
    {
        get
        {
            if (_instance == null)
                _instance = Resources.Load<ItemRegistry>("ItemRegistry");
            if (_instance == null)
                Debug.LogError("[ItemRegistry] No ItemRegistry asset found at Assets/Resources/ItemRegistry.asset");
            return _instance;
        }
    }

    // ── Editor data ───────────────────────────────────────────────────────────
    [Tooltip("Every ItemDefinition asset in the game. Order does not matter.")]
    public List<ItemDefinition> items = new();

    // ── Runtime lookup tables (built on first use) ────────────────────────────
    private Dictionary<string, ItemDefinition> _byId;
    private Dictionary<ItemDefinition, string> _toId;

    private void Build()
    {
        if (_byId != null) return;
        _byId = new Dictionary<string, ItemDefinition>(items.Count);
        _toId = new Dictionary<ItemDefinition, string>(items.Count);
        foreach (var item in items)
        {
            if (item == null) continue;
            string id = item.name;   // asset name is the stable network ID
            if (_byId.ContainsKey(id))
            {
                Debug.LogWarning($"[ItemRegistry] Duplicate item ID '{id}' – only the first will be used.");
                continue;
            }
            _byId[id] = item;
            _toId[item] = id;
        }
    }

    // ── Public API ────────────────────────────────────────────────────────────
    /// <summary>Get an ItemDefinition by its network ID. Returns null if not found.</summary>
    public ItemDefinition Get(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        Build();
        return _byId.TryGetValue(id, out var def) ? def : null;
    }

    /// <summary>Get the network ID for an ItemDefinition. Returns "" if not registered.</summary>
    public string GetId(ItemDefinition item)
    {
        if (item == null) return string.Empty;
        Build();
        return _toId.TryGetValue(item, out var id) ? id : string.Empty;
    }

    /// <summary>True if the item is registered in this registry.</summary>
    public bool Contains(ItemDefinition item) => !string.IsNullOrEmpty(GetId(item));

    private void OnEnable() => _byId = null; // force rebuild after domain reload
}
