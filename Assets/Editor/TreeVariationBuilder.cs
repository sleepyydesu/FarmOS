// Editor/TreeVariationBuilder.cs
// Builds one tree prefab per real tree model in Assets/Models/Environment/Trees
// and wires all of them into the open scene's ResourceSpawner.treePrefabs array,
// replacing the single primitive Tree_Placeholder.
//
// Each source FBX (e.g. oak_adult.fbx) contains a 4-part hierarchy built for the
// chop mechanic:
//   oak_adult_stump                 — stays rooted in the ground
//   oak_adult_trunk                 — the fellable bole, cut face matches the stump top
//     ├─ oak_adult_branches
//     └─ oak_adult_leaves
// This builder splits stump and trunk into two sibling GameObjects under the
// prefab root: the stump gets a StumpNode (requires an axe), the trunk gets a
// TreeNode (fists/any tool — falls, sheds leaves, decays into drops). Branches
// and leaves stay parented under the trunk exactly as imported, so they fall
// with it automatically.
//
// Run from the menu:  FarmOS ▸ Build Tree Variations
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public static class TreeVariationBuilder
{
    const string ModelsDir = "Assets/Models/Environment/Trees";
    const string NatureDir = "Assets/Prefabs/World/Nature";
    const string DefPath   = "Assets/ScriptableObjects/Data/Resources/TreeResource.asset";
    const string ToolItemDir = "Assets/ScriptableObjects/Data/Items/Tools";

    // Real tree models: 3 species x 3 growth-stage sizes.
    static readonly string[] TreeMeshFiles =
    {
        "oak_sapling",   "oak_young",   "oak_adult",
        "birch_sapling", "birch_young", "birch_adult",
        "pine_sapling",  "pine_young",  "pine_adult",
    };

    // Target total height (stump base to canopy top) in metres, per growth stage.
    // The source models import at whatever scale Blender exported — this is what
    // actually makes them Scrap-Mechanic-scale instead of shrub-sized. Pine reads
    // taller/narrower than oak/birch at the same stage, matching a conifer.
    static readonly Dictionary<string, float> TargetHeight = new()
    {
        { "oak_sapling",   2.2f }, { "oak_young",   7.0f }, { "oak_adult",   13.0f },
        { "birch_sapling", 2.5f }, { "birch_young", 8.0f }, { "birch_adult", 15.0f },
        { "pine_sapling",  2.0f }, { "pine_young",  7.5f }, { "pine_adult",  16.0f },
    };

    [MenuItem("FarmOS/Build Tree Variations")]
    public static void Build()
    {
        EnsureDir(ToolItemDir);
        GetOrCreateWoodAxe(); // make sure the stump-gate has something to check against

        var def = AssetDatabase.LoadAssetAtPath<ResourceDefinition>(DefPath);
        if (def == null) Debug.LogWarning("[TreeVariationBuilder] TreeResource definition not found — prefabs will need it assigned manually.");

        if (!AssetDatabase.IsValidFolder(NatureDir))
            Debug.LogError("[TreeVariationBuilder] Missing folder: " + NatureDir);

        var prefabs = new List<GameObject>();

        foreach (string fileName in TreeMeshFiles)
        {
            string fbxPath = $"{ModelsDir}/{fileName}.fbx";
            var fbxAsset = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (fbxAsset == null)
            {
                Debug.LogWarning($"[TreeVariationBuilder] Could not find {fbxPath} — " +
                                  "make sure the FBX has been imported (open Unity so it picks it up), then re-run.");
                continue;
            }

            GameObject prefab = BuildTreePrefab(fileName, fbxAsset, def);
            if (prefab != null) prefabs.Add(prefab);
        }

        if (prefabs.Count == 0)
        {
            Debug.LogWarning("[TreeVariationBuilder] No tree prefabs were built. Nothing to wire.");
            return;
        }

        var spawner = Object.FindFirstObjectByType<ResourceSpawner>();
        if (spawner != null)
        {
            spawner.treePrefabs = prefabs.ToArray();
            if (def != null) spawner.treeDefinition = def;
            EditorUtility.SetDirty(spawner);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(spawner.gameObject.scene);
            Debug.Log($"[TreeVariationBuilder] Wired {prefabs.Count} tree variations into ResourceSpawner.treePrefabs.");
        }
        else
        {
            Debug.LogWarning("[TreeVariationBuilder] No ResourceSpawner in the open scene — " +
                              "assign the generated prefabs to its treePrefabs array manually.");
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log($"[TreeVariationBuilder] Done. Built {prefabs.Count}/{TreeMeshFiles.Length} tree variations.");
    }

    // ── Prefab construction ──────────────────────────────────────────────────
    static GameObject BuildTreePrefab(string fileName, GameObject fbxAsset, ResourceDefinition def)
    {
        string prefabName = "Tree_" + ToPascalCase(fileName);

        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(fbxAsset);
        instance.name = prefabName;
        instance.transform.position = Vector3.zero;
        instance.transform.rotation = Quaternion.identity;

        int resourceLayer = LayerMask.NameToLayer("Resource");
        if (resourceLayer >= 0) SetLayerRecursive(instance, resourceLayer);

        Transform stumpT = FindDeep(instance.transform, fileName + "_stump");
        Transform trunkT = FindDeep(instance.transform, fileName + "_trunk");

        if (stumpT == null || trunkT == null)
        {
            Debug.LogError($"[TreeVariationBuilder] {fileName}: couldn't find " +
                            $"'{fileName}_stump' / '{fileName}_trunk' in the imported FBX hierarchy — skipping.");
            Object.DestroyImmediate(instance);
            return null;
        }

        // ── Stump: stays rooted, requires an axe. Collider = stump's own mesh only. ──
        FitCapsuleColliderSelfOnly(stumpT.gameObject);
        var stump = stumpT.gameObject.AddComponent<StumpNode>();
        stump.definition = def;
        stump.requiredAxeTier = 1; // Wood Axe or better

        // ── Trunk (+ branches + leaves nested under it, visual only): fists/any tool ─
        // Collider is fit to the trunk's OWN mesh only — branches/leaves render but
        // have no collision, so they don't block movement or bloat the hitbox.
        FitCapsuleColliderSelfOnly(trunkT.gameObject);
        var tree = trunkT.gameObject.AddComponent<TreeNode>();
        tree.definition = def;

        // ── Scale the whole tree (stump+trunk+branches+leaves together) up to its
        // target height for this growth stage. Colliders are defined in the trunk/
        // stump's own local space, so they scale correctly along with the visuals
        // automatically via the parent's transform — no need to redo the fit after.
        if (TargetHeight.TryGetValue(fileName, out float targetH))
        {
            float currentH = CombinedHeight(instance);
            if (currentH > 0.0001f)
                instance.transform.localScale = Vector3.one * (targetH / currentH);
        }

        string path = $"{NatureDir}/{prefabName}.prefab";
        var prefab = PrefabUtility.SaveAsPrefabAsset(instance, path);
        Object.DestroyImmediate(instance);
        return prefab;
    }

    /// <summary>Fits a Y-axis capsule collider on <paramref name="go"/> to ITS OWN render
    /// bounds only (not children) — used so trunk/stump colliders don't balloon out to
    /// cover branches or leaves.</summary>
    static void FitCapsuleColliderSelfOnly(GameObject go)
    {
        var renderer = go.GetComponent<Renderer>();
        if (renderer == null)
        {
            Debug.LogWarning($"[TreeVariationBuilder] {go.name}: no renderer on this object — skipping collider fit.");
            return;
        }

        Bounds b = renderer.bounds;
        Vector3 localCenter = go.transform.InverseTransformPoint(b.center);

        var col = go.AddComponent<CapsuleCollider>();
        col.direction = 1; // Y axis
        col.center = localCenter;
        col.height = Mathf.Max(b.size.y, 0.3f);
        col.radius = Mathf.Max(Mathf.Max(b.size.x, b.size.z) * 0.5f * 0.7f, 0.1f);
    }

    /// <summary>Total render-bounds height (Y) across the whole instance — stump base to canopy top.</summary>
    static float CombinedHeight(GameObject instance)
    {
        var renderers = instance.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0) return 0f;
        Bounds b = renderers[0].bounds;
        foreach (var r in renderers) b.Encapsulate(r.bounds);
        return b.size.y;
    }

    static Transform FindDeep(Transform root, string name)
    {
        if (root.name == name) return root;
        foreach (Transform child in root)
        {
            var found = FindDeep(child, name);
            if (found != null) return found;
        }
        return null;
    }

    static void SetLayerRecursive(GameObject go, int layer)
    {
        go.layer = layer;
        foreach (Transform child in go.transform)
            SetLayerRecursive(child.gameObject, layer);
    }

    // ── Wood Axe item ─────────────────────────────────────────────────────────
    static ItemDefinition GetOrCreateWoodAxe()
    {
        string path = ToolItemDir + "/Item_WoodAxe.asset";
        var it = AssetDatabase.LoadAssetAtPath<ItemDefinition>(path);
        if (it == null)
        {
            it = ScriptableObject.CreateInstance<ItemDefinition>();
            AssetDatabase.CreateAsset(it, path);
        }
        it.itemName = "Wood Axe";
        it.description = "A basic axe. Required to break tree stumps; also chops trunks faster than fists.";
        it.category = ItemCategory.Tool;
        it.maxStack = 1;
        it.weight = 2f;
        it.toolDurability = 120;
        it.axeTier = 1;
        EditorUtility.SetDirty(it);
        return it;
    }

    static void EnsureDir(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
        string leaf   = System.IO.Path.GetFileName(path);
        if (!AssetDatabase.IsValidFolder(parent)) EnsureDir(parent);
        AssetDatabase.CreateFolder(parent, leaf);
    }

    static string ToPascalCase(string s)
    {
        var parts = s.Split('_');
        for (int i = 0; i < parts.Length; i++)
            if (parts[i].Length > 0)
                parts[i] = char.ToUpperInvariant(parts[i][0]) + parts[i].Substring(1);
        return string.Join("", parts);
    }
}
#endif
