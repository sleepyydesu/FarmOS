// Scripts/Blocks/Farming/FarmArt.cs
//
// Optional hand-made models for farming (and a few other blocks), loaded from
// Assets/Resources/FarmArt/<name>. Every caller has a procedural fallback, so a
// missing model just means the old placeholder look — never a broken block.
//
// The models are made in Blender and exported as FBX into that folder; see
// the "Art" section of claude/farming-system.md for the names and pivots.
using System.Collections.Generic;
using UnityEngine;

public static class FarmArt
{
    private static readonly Dictionary<string, GameObject> cache = new();

    /// <summary>The model, or null if it hasn't been made/imported.</summary>
    public static GameObject Get(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        if (!cache.TryGetValue(name, out GameObject go))
        {
            go = Resources.Load<GameObject>("FarmArt/" + name);
            cache[name] = go;
        }
        return go;
    }

    /// <summary>
    /// Instantiates a model as pure visuals (no colliders) under a parent.
    /// Returns null when the model doesn't exist.
    /// </summary>
    public static GameObject Spawn(string name, Transform parent, Vector3 worldPos, Quaternion worldRot,
                                   Vector3 scale, int layer = -1)
    {
        GameObject prefab = Get(name);
        if (prefab == null) return null;

        GameObject g = Object.Instantiate(prefab, worldPos, worldRot, parent);
        g.transform.localScale = Vector3.Scale(g.transform.localScale, scale);
        foreach (var c in g.GetComponentsInChildren<Collider>()) Object.Destroy(c);
        if (layer >= 0) SetLayer(g, layer);
        return g;
    }

    public static void SetLayer(GameObject g, int layer)
    {
        g.layer = layer;
        foreach (Transform t in g.transform) SetLayer(t.gameObject, layer);
    }
}
