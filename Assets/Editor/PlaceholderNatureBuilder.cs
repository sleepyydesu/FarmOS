// Editor/PlaceholderNatureBuilder.cs
// One-click generator for placeholder nature content so the world has cuttable
// trees and mineable rocks immediately. Everything it makes is plain primitives +
// materials you can swap for Blender models later (just replace the child meshes
// inside the generated prefabs, or drop new prefabs into the ResourceSpawner arrays).
//
// Run from the menu:  FarmOS ▸ Build Placeholder Nature
#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;

public static class PlaceholderNatureBuilder
{
    const string NatureDir = "Assets/Prefabs/World/Nature";
    const string DefDir    = "Assets/ScriptableObjects/Data/Resources";
    const string ItemDir   = "Assets/ScriptableObjects/Data/Items/Resources";
    const string MatDir     = "Assets/Materials/Environment/Nature";
    const string WoodItemPath = "Assets/ScriptableObjects/Data/Items/Blocks/Item_WoodBlock.asset";

    [MenuItem("FarmOS/Build Placeholder Nature")]
    public static void Build()
    {
        EnsureDir(NatureDir); EnsureDir(DefDir); EnsureDir(ItemDir); EnsureDir(MatDir);

        // ── Materials ─────────────────────────────────────────────────────────
        Material bark  = MakeMat("M_Bark",  new Color(0.36f, 0.25f, 0.16f));
        Material leaf  = MakeMat("M_Leaf",  new Color(0.20f, 0.42f, 0.18f));
        Material leaf2 = MakeMat("M_Leaf2", new Color(0.27f, 0.52f, 0.23f));
        Material rockM = MakeMat("M_Rock",  new Color(0.43f, 0.42f, 0.40f));

        // ── Items ─────────────────────────────────────────────────────────────
        var wood  = AssetDatabase.LoadAssetAtPath<ItemDefinition>(WoodItemPath);
        var stone = GetOrCreateItem("Item_Stone", "Stone",
                                    "Rough stone gathered from rocks.", ItemCategory.Resource);

        // ── Resource definitions ──────────────────────────────────────────────
        var treeDef = GetOrCreateDef("TreeResource", "Tree", wood, 20, 2, 4,
                                     new Color(0.20f, 0.80f, 0.25f));
        var rockDef = GetOrCreateDef("RockResource", "Rock", stone, 5, 2, 3,
                                     new Color(0.65f, 0.65f, 0.65f));

        // ── Prefabs ───────────────────────────────────────────────────────────
        GameObject tree = BuildTree(bark, leaf, leaf2, treeDef);
        GameObject rock = BuildRock(rockM, rockDef);

        // ── Wire the spawner in the open scene ────────────────────────────────
        var spawner = Object.FindFirstObjectByType<ResourceSpawner>();
        if (spawner != null)
        {
            spawner.treePrefabs    = new[] { tree };
            spawner.rockPrefabs    = new[] { rock };
            spawner.treeDefinition = treeDef;
            spawner.rockDefinition = rockDef;
            EditorUtility.SetDirty(spawner);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(spawner.gameObject.scene);
            Debug.Log("[PlaceholderNatureBuilder] Wired ResourceSpawner (trees, rocks, definitions).");
        }
        else
        {
            Debug.LogWarning("[PlaceholderNatureBuilder] No ResourceSpawner in the open scene — " +
                             "assign the generated prefabs/definitions manually.");
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[PlaceholderNatureBuilder] Done. Trees & rocks ready.");
    }

    // ── Tree prefab ───────────────────────────────────────────────────────────
    static GameObject BuildTree(Material bark, Material leaf, Material leaf2, ResourceDefinition def)
    {
        var root = new GameObject("Tree_Placeholder");
        root.layer = LayerMask.NameToLayer("Resource");

        // Big, Scrap-Mechanic-scale tree (~15 m tall).
        var trunk = Primitive(PrimitiveType.Cylinder, root.transform, bark,
                              new Vector3(0f, 4.2f, 0f), new Vector3(0.9f, 4.2f, 0.9f));
        trunk.name = "Trunk";

        AddSphere(root.transform, leaf,  new Vector3( 0.0f, 10.0f,  0.0f), 6.4f);
        AddSphere(root.transform, leaf2, new Vector3( 2.1f, 11.6f,  0.8f), 4.8f);
        AddSphere(root.transform, leaf,  new Vector3(-1.9f, 11.1f, -1.3f), 4.5f);
        AddSphere(root.transform, leaf2, new Vector3( 0.3f, 13.2f, -0.5f), 3.8f);

        var col = root.AddComponent<CapsuleCollider>();
        col.center = new Vector3(0f, 7f, 0f);
        col.height = 15f;
        col.radius = 3.8f;

        root.AddComponent<TreeNode>().definition = def;

        return SavePrefab(root, NatureDir + "/Tree_Placeholder.prefab");
    }

    // ── Rock prefab ───────────────────────────────────────────────────────────
    static GameObject BuildRock(Material rockMat, ResourceDefinition def)
    {
        var root = new GameObject("Rock_Placeholder");
        root.layer = LayerMask.NameToLayer("Resource");

        var b0 = Primitive(PrimitiveType.Sphere, root.transform, rockMat,
                           new Vector3(0f, 0.55f, 0f), new Vector3(1.7f, 1.1f, 1.5f));
        b0.name = "Boulder";
        b0.transform.localRotation = Quaternion.Euler(8f, 24f, 6f);

        AddRockChunk(root.transform, rockMat, new Vector3( 0.9f, 0.35f,  0.4f), 0.8f);
        AddRockChunk(root.transform, rockMat, new Vector3(-0.7f, 0.30f, -0.6f), 0.7f);

        var col = root.AddComponent<SphereCollider>();
        col.center = new Vector3(0f, 0.55f, 0f);
        col.radius = 1.1f;

        root.AddComponent<RockNode>().definition = def;

        return SavePrefab(root, NatureDir + "/Rock_Placeholder.prefab");
    }

    // ── Primitive helpers ─────────────────────────────────────────────────────
    static GameObject Primitive(PrimitiveType type, Transform parent, Material mat,
                                Vector3 localPos, Vector3 localScale)
    {
        var go = GameObject.CreatePrimitive(type);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale    = localScale;
        go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        var c = go.GetComponent<Collider>();
        if (c != null) Object.DestroyImmediate(c); // single collider lives on the root
        return go;
    }

    static void AddSphere(Transform parent, Material mat, Vector3 pos, float diameter)
        => Primitive(PrimitiveType.Sphere, parent, mat, pos, Vector3.one * diameter).name = "Foliage";

    static void AddRockChunk(Transform parent, Material mat, Vector3 pos, float size)
    {
        var go = Primitive(PrimitiveType.Cube, parent, mat, pos, Vector3.one * size);
        go.name = "Chunk";
        go.transform.localRotation = Random.rotation;
    }

    static GameObject SavePrefab(GameObject root, string path)
    {
        var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
        Object.DestroyImmediate(root);
        return prefab;
    }

    // ── Asset helpers ─────────────────────────────────────────────────────────
    static Material MakeMat(string name, Color c, float smoothness = 0.08f)
    {
        string path = MatDir + "/" + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        if (m == null) { m = new Material(sh); AssetDatabase.CreateAsset(m, path); }
        m.shader = sh;
        if (m.HasProperty("_BaseColor"))  m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Color"))      m.SetColor("_Color", c);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
        EditorUtility.SetDirty(m);
        return m;
    }

    static ItemDefinition GetOrCreateItem(string file, string display, string desc, ItemCategory cat)
    {
        string path = ItemDir + "/" + file + ".asset";
        var it = AssetDatabase.LoadAssetAtPath<ItemDefinition>(path);
        if (it == null) { it = ScriptableObject.CreateInstance<ItemDefinition>(); AssetDatabase.CreateAsset(it, path); }
        it.itemName = display; it.description = desc; it.category = cat;
        it.maxStack = 256; it.weight = 1f;
        EditorUtility.SetDirty(it);
        return it;
    }

    static ResourceDefinition GetOrCreateDef(string file, string name, ItemDefinition drop,
                                             int hits, int min, int max, Color gizmo)
    {
        string path = DefDir + "/" + file + ".asset";
        var d = AssetDatabase.LoadAssetAtPath<ResourceDefinition>(path);
        if (d == null) { d = ScriptableObject.CreateInstance<ResourceDefinition>(); AssetDatabase.CreateAsset(d, path); }
        d.resourceName = name; d.dropItem = drop;
        d.hitsToDestroy = hits; d.dropMinCount = min; d.dropMaxCount = max; d.gizmoColor = gizmo;
        EditorUtility.SetDirty(d);
        return d;
    }

    static void EnsureDir(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        string leaf   = Path.GetFileName(path);
        if (!AssetDatabase.IsValidFolder(parent)) EnsureDir(parent);
        AssetDatabase.CreateFolder(parent, leaf);
    }
}
#endif
