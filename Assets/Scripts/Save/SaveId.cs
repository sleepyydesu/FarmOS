// Scripts/Save/SaveId.cs
//
// The tag that makes "regenerate the world, then subtract what the player
// removed" possible.
//
// ResourceSpawner places every tree, rock and ore node from a System.Random
// seeded with the world seed, in a fixed phase order. That makes the Nth thing
// it spawns the SAME thing on every load of that seed — so a chopped tree can
// be saved as the number N rather than as a position, a prefab name and a
// rotation. Forty cleared trees cost about sixty bytes.
//
// This component carries that N. It is stamped at spawn time (see
// ResourceSpawner) and nowhere else: an id that came from anywhere but the
// deterministic spawn walk would point at a different object next load, which
// is the one way this scheme can go wrong.
using System.Collections.Generic;
using UnityEngine;

/// <summary>Stable per-world identity for a procedurally spawned object.</summary>
[DisallowMultipleComponent]
public sealed class SaveId : MonoBehaviour
{
    /// <summary>Index in the deterministic spawn order. -1 = not spawned by the generator.</summary>
    [System.NonSerialized] public int id = -1;

    /// <summary>Live index of every tagged object, so a delta can be applied by id.</summary>
    private static readonly Dictionary<int, SaveId> live = new();

    public static IReadOnlyDictionary<int, SaveId> Live => live;

    private void OnEnable()
    {
        if (id >= 0) live[id] = this;
    }

    private void OnDisable()
    {
        if (id >= 0 && live.TryGetValue(id, out SaveId at) && at == this) live.Remove(id);
    }

    public static SaveId Find(int id) => live.TryGetValue(id, out SaveId s) ? s : null;

    public static T Component<T>(int id) where T : Component
    {
        SaveId s = Find(id);
        return s != null ? s.GetComponent<T>() : null;
    }

    /// <summary>Tags an object and registers it. Returns the id used.</summary>
    public static int Tag(GameObject go, int id)
    {
        if (go == null) return id;
        SaveId tag = go.GetComponent<SaveId>() ?? go.AddComponent<SaveId>();
        tag.id = id;
        live[id] = tag;
        return id;
    }

    public static void ClearRegistry() => live.Clear();
}

/// <summary>
/// The running counter ResourceSpawner stamps ids from, and the live record of
/// which of those objects the player has since changed.
///
/// Harvesting is recorded HERE rather than scanned for at save time, because by
/// then the evidence is gone: a chopped tree is a destroyed GameObject, and
/// nothing in the scene says which of the seed's 700 trees it used to be.
/// </summary>
public static class WorldDeltas
{
    private static int nextId;

    /// <summary>Ids of harvestables the player has destroyed.</summary>
    public static readonly HashSet<int> Harvested = new();

    /// <summary>
    /// Set while WorldRestore is applying a save. Destroying a tree because the
    /// save says it is gone must not be recorded as the player chopping it —
    /// harmless today, but it would turn every load into a rewrite of the
    /// delta list.
    /// </summary>
    public static bool Restoring { get; set; }

    /// <summary>Called by ResourceSpawner at the start of a generation pass.</summary>
    public static void BeginGeneration()
    {
        nextId = 0;
        Harvested.Clear();
        SaveId.ClearRegistry();
    }

    /// <summary>
    /// Tags a spawned root and everything inside it that can be individually
    /// removed or depleted. A tree prefab is a Stump + Trunk pair, so it
    /// consumes two ids — assigned by walking the hierarchy in a fixed order,
    /// which is what keeps them stable across loads.
    /// </summary>
    public static void Stamp(GameObject root)
    {
        if (root == null) return;

        // Order here is the contract: GetComponentsInChildren walks the
        // hierarchy depth-first in a deterministic order for a given prefab, so
        // the same prefab always distributes the same ids to the same parts.
        foreach (var h in root.GetComponentsInChildren<HarvestableResource>(true))
            SaveId.Tag(h.gameObject, nextId++);

        foreach (var oil in root.GetComponentsInChildren<OilDeposit>(true))
            SaveId.Tag(oil.gameObject, nextId++);

        // Ore nodes and water sources hold no depletable state today, but they
        // take an id anyway so that adding state to them later does not shift
        // every id after them and invalidate existing saves.
        foreach (var ore in root.GetComponentsInChildren<OreNode>(true))
            SaveId.Tag(ore.gameObject, nextId++);

        foreach (var water in root.GetComponentsInChildren<WaterSource>(true))
            SaveId.Tag(water.gameObject, nextId++);
    }

    /// <summary>Called from HarvestableResource when something is chopped down.</summary>
    public static void MarkHarvested(GameObject go)
    {
        if (Restoring || go == null) return;
        var tag = go.GetComponent<SaveId>();
        if (tag != null && tag.id >= 0) Harvested.Add(tag.id);
    }

    public static int IdOf(GameObject go)
    {
        var tag = go != null ? go.GetComponent<SaveId>() : null;
        return tag != null ? tag.id : -1;
    }
}
