// Scripts/Fluids/FluidRegistry.cs
//
// Maps stable string IDs → FluidDefinition, exactly like ItemRegistry does for
// items and for the same reason: a ScriptableObject reference cannot travel
// over the network, so every fluid message sends the asset name instead.
//
// Setup:
//   1. Create → Game → Fluid Registry
//   2. Place it at Assets/Resources/FluidRegistry.asset  (exact path)
//   3. Drag every FluidDefinition into the list.
// The FarmOS ▸ Fluids ▸ Setup Fluid System menu does all of this for you.
using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(fileName = "FluidRegistry", menuName = "Game/Fluid Registry")]
public class FluidRegistry : ScriptableObject
{
    private static FluidRegistry _instance;
    public static FluidRegistry Instance
    {
        get
        {
            if (_instance == null) _instance = Resources.Load<FluidRegistry>("FluidRegistry");
            if (_instance == null)
                Debug.LogError("[FluidRegistry] No asset at Assets/Resources/FluidRegistry.asset");
            return _instance;
        }
    }

    [Tooltip("Every FluidDefinition in the game. Order does not matter.")]
    public List<FluidDefinition> fluids = new();

    private Dictionary<string, FluidDefinition> _byId;

    private void Build()
    {
        if (_byId != null) return;
        _byId = new Dictionary<string, FluidDefinition>(fluids.Count);
        foreach (var f in fluids)
        {
            if (f == null) continue;
            if (_byId.ContainsKey(f.Id))
            {
                Debug.LogWarning($"[FluidRegistry] Duplicate fluid id '{f.Id}' — only the first is used.");
                continue;
            }
            _byId[f.Id] = f;
        }
    }

    public FluidDefinition Get(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        Build();
        return _byId.TryGetValue(id, out var f) ? f : null;
    }

    public static string IdOf(FluidDefinition f) => f != null ? f.Id : string.Empty;

    /// <summary>Resolve an id without going through Instance (null-safe for headless tests).</summary>
    public static FluidDefinition Resolve(string id)
        => string.IsNullOrEmpty(id) ? null : (Instance != null ? Instance.Get(id) : null);

    private void OnEnable() => _byId = null;
}
