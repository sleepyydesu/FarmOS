// Editor/RockVariationBuilder.cs
// Builds one rock prefab per Blender-modeled mesh in Assets/Models/Environment/Rocks
// and wires all of them into the open scene's ResourceSpawner.rockPrefabs array so
// spawned rocks are visually non-repetitive. Run after the FBX files have been
// imported (open Unity once so it can import them, then run this).
//
// Run from the menu:  FarmOS ▸ Build Rock Variations
#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class RockVariationBuilder
{
    const string ModelsDir = "Assets/Models/Environment/Rocks";
    const string NatureDir = "Assets/Prefabs/World/Nature";
    const string MatPath   = "Assets/Materials/Environment/Nature/M_Rock.mat";
    const string DefPath   = "Assets/ScriptableObjects/Data/Resources/RockResource.asset";

    // FBX files produced by the Blender rock generator, in Assets/Models/Environment/Rocks.
    static readonly string[] RockMeshFiles =
    {
        "rock_boulder_a", "rock_boulder_b", "rock_boulder_c",
        "rock_spire_d", "rock_cluster_e", "rock_small_f",
    };

    // Extra size multiplier on top of the mesh's baked-in scale — the original
    // meshes were sized to "roughly character height", which reads as small next
    // to the now much taller trees. This makes them properly imposing boulders.
    static readonly Dictionary<string, float> SizeMultiplier = new()
    {
        { "rock_boulder_a", 1.6f }, { "rock_boulder_b", 1.7f }, { "rock_boulder_c", 1.5f },
        { "rock_spire_d",   1.6f }, { "rock_cluster_e", 1.4f }, { "rock_small_f",   1.3f },
    };

    [MenuItem("FarmOS/Build Rock Variations")]
    public static void Build()
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
        var def = AssetDatabase.LoadAssetAtPath<ResourceDefinition>(DefPath);
        if (mat == null) { Debug.LogError("[RockVariationBuilder] M_Rock material not found at " + MatPath); return; }
        if (def == null) Debug.LogWarning("[RockVariationBuilder] RockResource definition not found — prefabs will need it assigned manually.");

        if (!AssetDatabase.IsValidFolder(NatureDir))
            Debug.LogError("[RockVariationBuilder] Missing folder: " + NatureDir);

        var prefabs = new List<GameObject>();

        foreach (string fileName in RockMeshFiles)
        {
            string fbxPath = $"{ModelsDir}/{fileName}.fbx";
            Mesh mesh = LoadMeshFromFbx(fbxPath);
            if (mesh == null)
            {
                Debug.LogWarning($"[RockVariationBuilder] Could not find a mesh in {fbxPath} — " +
                                  "make sure the FBX has been imported (open Unity so it picks it up), then re-run.");
                continue;
            }

            GameObject prefab = BuildRockPrefab(fileName, mesh, mat, def);
            if (prefab != null) prefabs.Add(prefab);
        }

        if (prefabs.Count == 0)
        {
            Debug.LogWarning("[RockVariationBuilder] No rock prefabs were built. Nothing to wire.");
            return;
        }

        var spawner = Object.FindFirstObjectByType<ResourceSpawner>();
        if (spawner != null)
        {
            spawner.rockPrefabs = prefabs.ToArray();
            if (def != null) spawner.rockDefinition = def;
            EditorUtility.SetDirty(spawner);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(spawner.gameObject.scene);
            Debug.Log($"[RockVariationBuilder] Wired {prefabs.Count} rock variations into ResourceSpawner.rockPrefabs.");
        }
        else
        {
            Debug.LogWarning("[RockVariationBuilder] No ResourceSpawner in the open scene — " +
                              "assign the generated prefabs to its rockPrefabs array manually.");
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log($"[RockVariationBuilder] Done. Built {prefabs.Count}/{RockMeshFiles.Length} rock variations.");
    }

    // ── Mesh extraction ───────────────────────────────────────────────────────
    static Mesh LoadMeshFromFbx(string path)
    {
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (asset == null) return null;

        var mf = asset.GetComponent<MeshFilter>();
        if (mf != null && mf.sharedMesh != null) return mf.sharedMesh;

        mf = asset.GetComponentInChildren<MeshFilter>();
        return mf != null ? mf.sharedMesh : null;
    }

    // ── Prefab construction ──────────────────────────────────────────────────
    static GameObject BuildRockPrefab(string fileName, Mesh mesh, Material mat, ResourceDefinition def)
    {
        string prefabName = "Rock_" + ToPascalCase(fileName.Replace("rock_", ""));
        var root = new GameObject(prefabName);
        int resourceLayer = LayerMask.NameToLayer("Resource");
        if (resourceLayer >= 0) root.layer = resourceLayer;

        var mfComp = root.AddComponent<MeshFilter>();
        mfComp.sharedMesh = mesh;

        var mrComp = root.AddComponent<MeshRenderer>();
        mrComp.sharedMaterial = mat;

        // Exact collision matching the visual mesh. Static (no Rigidbody), so a
        // non-convex MeshCollider is fine and gives pixel-accurate mining raycasts.
        var col = root.AddComponent<MeshCollider>();
        col.sharedMesh = mesh;
        col.convex = false;

        var rock = root.AddComponent<RockNode>();
        rock.definition = def;
        rock.crumbleDuration = 0.4f;

        if (SizeMultiplier.TryGetValue(fileName, out float mult))
            root.transform.localScale = Vector3.one * mult;

        string path = $"{NatureDir}/{prefabName}.prefab";
        var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
        Object.DestroyImmediate(root);
        return prefab;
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
