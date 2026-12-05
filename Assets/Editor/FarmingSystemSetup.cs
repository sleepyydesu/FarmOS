// Assets/Editor/FarmingSystemSetup.cs
//
// One-click setup for farming:  FarmOS ▸ Farming ▸ Setup Farming System
//
// Creates (idempotent — safe to run again):
//   • Held models in Assets/Prefabs/Farming (hoe, watering can, seed bags,
//     wheat sheaf, carrot) — also what the icon generator renders.
//   • Crops in Assets/ScriptableObjects/Data/Crops: Crop_Wheat, Crop_Carrot.
//   • Items in Assets/ScriptableObjects/Data/Items/Farming, registered in the
//     ItemRegistry: Hoe, Watering Can, Wheat Seeds, Wheat, Carrot Seeds, Carrot.
//   • Block prefabs + items: Irrigation Pipe (FarmPipeBlock) and Sprinkler.
//   • FarmManager + FarmVisuals next to VehicleManager, FarmToolController on
//     the BuildingSystem object.
//   • Icons for any of the above that don't have one yet.
//
// Re-running overwrites the tuning values below on the assets, so tweak crops
// in the inspector only if you won't run this again (or change them here).
using System.IO;
using System.Reflection;
using FishNet.Component.Transforming;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class FarmingSystemSetup
{
    const string PrefabDir = "Assets/Prefabs/Farming";
    const string MaterialDir = "Assets/Materials/Farming";
    const string ItemDir = "Assets/ScriptableObjects/Data/Items/Farming";
    const string CropDir = "Assets/ScriptableObjects/Data/Crops";
    const string ItemRegistryPath = "Assets/Resources/ItemRegistry.asset";
    const string ScenePath = "Assets/Scenes/GameWorld.unity";

    [MenuItem("FarmOS/Farming/Setup Farming System")]
    public static void Setup()
    {
        EnsureFolder("Assets/Prefabs", "Farming");
        EnsureFolder("Assets/Materials", "Farming");
        EnsureFolder("Assets/ScriptableObjects/Data/Items", "Farming");
        EnsureFolder("Assets/ScriptableObjects/Data", "Crops");

        Material wood   = Mat("Farm_Wood", new Color(0.50f, 0.34f, 0.19f));
        Material metal  = Mat("Farm_Metal", new Color(0.62f, 0.64f, 0.68f));
        Material green  = Mat("Farm_CanGreen", new Color(0.22f, 0.55f, 0.32f));
        Material burlap = Mat("Farm_Burlap", new Color(0.74f, 0.62f, 0.42f));
        Material wheatC = Mat("Farm_Wheat", new Color(0.90f, 0.76f, 0.32f));
        Material orange = Mat("Farm_Carrot", new Color(0.95f, 0.48f, 0.12f));
        Material leaf   = Mat("Farm_Leaf", new Color(0.30f, 0.62f, 0.22f));

        // ── Held models ───────────────────────────────────────────────────────
        GameObject hoeModel = Model("Hoe_Held", r =>
        {
            Part(r, "Handle", new Vector3(0f, 0f, 0f), new Vector3(0.06f, 1.1f, 0.06f), wood);
            Part(r, "Neck", new Vector3(0f, 0.53f, 0.06f), new Vector3(0.05f, 0.05f, 0.14f), metal);
            Part(r, "Blade", new Vector3(0f, 0.47f, 0.16f), new Vector3(0.28f, 0.16f, 0.03f), metal);
        });

        GameObject canModel = Model("WateringCan_Held", r =>
        {
            Part(r, "Body", Vector3.zero, new Vector3(0.32f, 0.34f, 0.22f), green);
            Part(r, "Handle", new Vector3(-0.12f, 0.24f, 0f), new Vector3(0.22f, 0.04f, 0.04f), green);
            var spout = Part(r, "Spout", new Vector3(0.27f, 0.08f, 0f), new Vector3(0.32f, 0.05f, 0.05f), green);
            spout.transform.localRotation = Quaternion.Euler(0f, 0f, 35f);
            Part(r, "Rose", new Vector3(0.40f, 0.18f, 0f), new Vector3(0.05f, 0.09f, 0.09f), metal);
        });

        GameObject wheatSeedModel = Model("WheatSeeds_Held", r =>
        {
            Part(r, "Bag", Vector3.zero, new Vector3(0.24f, 0.28f, 0.16f), burlap);
            Part(r, "Tie", new Vector3(0f, 0.16f, 0f), new Vector3(0.12f, 0.05f, 0.1f), wheatC);
        });

        GameObject carrotSeedModel = Model("CarrotSeeds_Held", r =>
        {
            Part(r, "Bag", Vector3.zero, new Vector3(0.24f, 0.28f, 0.16f), burlap);
            Part(r, "Tie", new Vector3(0f, 0.16f, 0f), new Vector3(0.12f, 0.05f, 0.1f), orange);
        });

        GameObject wheatModel = Model("Wheat_Held", r =>
        {
            for (int i = 0; i < 5; i++)
            {
                float a = (i - 2) * 8f;
                var s = Part(r, "Stalk" + i, new Vector3((i - 2) * 0.03f, 0f, 0f),
                             new Vector3(0.025f, 0.6f, 0.025f), leaf);
                s.transform.localRotation = Quaternion.Euler(0f, 0f, a);
                var h = Part(r, "Head" + i, s.transform.localRotation * Vector3.up * 0.34f +
                             new Vector3((i - 2) * 0.03f, 0f, 0f), new Vector3(0.05f, 0.14f, 0.05f), wheatC);
                h.transform.localRotation = Quaternion.Euler(0f, 0f, a);
            }
        });

        GameObject carrotModel = Model("Carrot_Held", r =>
        {
            var root = Part(r, "Root", Vector3.zero, new Vector3(0.07f, 0.26f, 0.07f), orange);
            root.transform.localRotation = Quaternion.Euler(0f, 0f, 10f);
            Part(r, "Leaves", new Vector3(-0.02f, 0.19f, 0f), new Vector3(0.1f, 0.14f, 0.03f), leaf);
        });

        // ── Items ─────────────────────────────────────────────────────────────
        ItemDefinition hoe = Item("Item_Hoe", "Hoe",
            "Tills grass into a 2x2 bed of soil. Aim at the ground to see where it will go " +
            "(green = OK), click to till, hold and sweep for a row. Right-click soil to turn " +
            "it back into grass.",
            ItemCategory.Tool, 1, 1.5f, hoeModel);
        hoe.toolBehaviour = ToolBehaviour.Hoe;

        ItemDefinition can = Item("Item_WateringCan", "Watering Can",
            "Click tilled soil to water it — crops only grow while their soil is wet. " +
            "Aim at a pond or the sea and click to refill.",
            ItemCategory.Tool, 1, 2f, canModel);
        can.toolBehaviour = ToolBehaviour.WateringCan;
        can.wateringCanCapacity = 8;

        ItemDefinition wheat = Item("Item_Wheat", "Wheat",
            "A sheaf of ripe wheat.", ItemCategory.Resource, 64, 0.2f, wheatModel);
        ItemDefinition carrot = Item("Item_Carrot", "Carrot",
            "Crunchy. Fresh from the soil.", ItemCategory.Resource, 64, 0.15f, carrotModel);

        ItemDefinition wheatSeeds = Item("Item_WheatSeeds", "Wheat Seeds",
            "Plant on tilled soil and keep it watered. Ripe in about 3 minutes of wet soil.",
            ItemCategory.Resource, 64, 0.05f, wheatSeedModel);
        ItemDefinition carrotSeeds = Item("Item_CarrotSeeds", "Carrot Seeds",
            "Plant on tilled soil and keep it watered. Ripe in about 2 minutes of wet soil.",
            ItemCategory.Resource, 64, 0.05f, carrotSeedModel);

        // ── Crops ─────────────────────────────────────────────────────────────
        CropDefinition cWheat = Crop("Crop_Wheat", "Wheat", stages: 4, seconds: 180f,
            produce: wheat, pMin: 2, pMax: 4, seed: wheatSeeds, sMin: 1, sMax: 2,
            stem: new Color(0.36f, 0.62f, 0.22f), ripe: new Color(0.90f, 0.76f, 0.32f),
            height: 0.8f, perRow: 3);
        CropDefinition cCarrot = Crop("Crop_Carrot", "Carrot", stages: 3, seconds: 120f,
            produce: carrot, pMin: 1, pMax: 3, seed: carrotSeeds, sMin: 1, sMax: 2,
            stem: new Color(0.28f, 0.60f, 0.20f), ripe: new Color(0.95f, 0.48f, 0.12f),
            height: 0.35f, perRow: 4);

        wheatSeeds.plantsCrop = cWheat;
        carrotSeeds.plantsCrop = cCarrot;
        foreach (var o in new Object[] { hoe, can, wheat, carrot, wheatSeeds, carrotSeeds })
            EditorUtility.SetDirty(o);

        // ── Irrigation blocks ─────────────────────────────────────────────────
        SetFishNetPostProcess(false);
        GameObject pipePrefab, sprinklerPrefab, valvePrefab;
        try
        {
            pipePrefab = BlockPrefab("FarmPipe", typeof(FarmPipeBlock), root =>
            {
                Part(root, "Placeholder", Vector3.down * 0.4f, new Vector3(0.9f, 0.12f, 0.12f), metal);
                var col = root.AddComponent<BoxCollider>();
                col.isTrigger = true;
                col.center = Vector3.down * 0.35f;
                col.size = new Vector3(0.9f, 0.3f, 0.9f);
                var fp = root.GetComponent<FarmPipeBlock>();
                fp.pipeColor = new Color(0.20f, 0.42f, 0.24f);
                fp.collarColor = new Color(0.16f, 0.18f, 0.2f);
                fp.throughput = 60f;
                fp.pipeRadius = 0.08f;
            });
            valvePrefab = BlockPrefab("IrrigationValve", typeof(IrrigationValveBlock), root =>
            {
                ArtChild(root, "FarmPipeSegment", "~ArtHose", new Vector3(0f, -0.37f, 0f), Quaternion.Euler(0f, 90f, 0f));
                ArtChild(root, "FarmPipeHub", "~ArtHub", new Vector3(0f, -0.37f, 0f), Quaternion.identity);
                var col = root.AddComponent<BoxCollider>();
                col.isTrigger = true;
                col.center = Vector3.down * 0.35f;
                col.size = new Vector3(1f, 0.3f, 0.3f);
                var v = root.GetComponent<IrrigationValveBlock>();
                v.pipeColor = new Color(0.20f, 0.42f, 0.24f);
                v.collarColor = new Color(0.16f, 0.18f, 0.2f);
                v.throughput = 60f;
                v.pipeRadius = 0.08f;
            });
            sprinklerPrefab = BlockPrefab("Sprinkler", typeof(SprinklerBlock), root =>
            {
                Part(root, "Placeholder", Vector3.zero, new Vector3(0.1f, 0.9f, 0.1f), metal);
                var col = root.AddComponent<BoxCollider>();
                col.isTrigger = true;
                col.size = new Vector3(0.5f, 1f, 0.5f);
            });
        }
        finally { SetFishNetPostProcess(true); }

        ItemDefinition iPipe = BlockItem("Item_FarmPipe", "Irrigation Pipe",
            "Plain garden hose on the building grid. Lay it along the seams between soil beds — it " +
            "lies flat on the ground, you walk over it, and you can till right up to it. It runs " +
            "along ONE axis (R to turn it; drag to lay a straight line) and joins tank Fluid Ports, " +
            "pumps, Irrigation Valves and Sprinklers. It does not join Fluid Vacuum Pipes.",
            pipePrefab, 2f, held: null);
        ItemDefinition iValve = BlockItem("Item_IrrigationValve", "Irrigation Valve",
            "A piece of irrigation hose with a valve on it. Press F to open or close it: open, water " +
            "passes straight through; closed, nothing gets past — shut off one field's sprinklers " +
            "without touching the rest. The red knob runs along the pipe when open, across it when closed.",
            valvePrefab, 3f, held: null);
        ItemDefinition iSprinkler = BlockItem("Item_Sprinkler", "Sprinkler",
            "Put it in an irrigation line fed by a water tank's Fluid Port (or a pump): water flows " +
            "through it to the next piece, and it waters every tilled tile within about 3 m — 12 " +
            "tiles where four beds meet. Uses 1 L per tile.",
            sprinklerPrefab, 4f, held: null);

        Register(hoe, can, wheatSeeds, wheat, carrotSeeds, carrot, iPipe, iValve, iSprinkler);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        if (!EditorApplication.ExecuteMenuItem("Tools/Fish-Networking/Utility/Refresh Default Prefabs"))
            Debug.LogWarning("[FarmingSetup] Run Tools ▸ Fish-Networking ▸ Utility ▸ Refresh Default Prefabs manually.");

        WireScene();

        try { ItemIconGenerator.GenerateMissing(); }
        catch (System.Exception e) { Debug.LogWarning("[FarmingSetup] Icon generation failed: " + e.Message); }

        AssetDatabase.SaveAssets();
        Debug.Log("[FarmingSetup] Done. Hoe, Watering Can, Wheat/Carrot seeds and crops are in the " +
                  "ItemRegistry (press G for creative to grab them). FarmManager is next to " +
                  "VehicleManager, FarmToolController on BuildingSystem.");
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Assets
    // ══════════════════════════════════════════════════════════════════════════

    static ItemDefinition Item(string asset, string name, string desc, ItemCategory cat,
                               int maxStack, float weight, GameObject held)
    {
        string path = $"{ItemDir}/{asset}.asset";
        var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(path);
        if (item == null)
        {
            item = ScriptableObject.CreateInstance<ItemDefinition>();
            AssetDatabase.CreateAsset(item, path);
        }
        item.itemName = name;
        item.description = desc;
        item.category = cat;
        item.maxStack = maxStack;
        item.weight = weight;
        item.heldPrefab = held;
        item.blockPrefab = null;
        item.deployablePrefab = null;
        EditorUtility.SetDirty(item);
        return item;
    }

    static GameObject BlockPrefab(string name, System.Type blockType, System.Action<GameObject> build)
    {
        string path = $"{PrefabDir}/{name}.prefab";
        var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (existing != null && existing.GetComponent(blockType) != null) return existing;

        var root = new GameObject(name);
        try
        {
            root.layer = LayerMask.NameToLayer("Block");
            root.AddComponent<NetworkObject>();
            var nt = root.AddComponent<NetworkTransform>();
            var so = new SerializedObject(nt);
            var prop = so.FindProperty("_clientAuthoritative");
            if (prop != null) { prop.boolValue = false; so.ApplyModifiedPropertiesWithoutUndo(); }
            root.AddComponent(blockType);
            build(root);
            foreach (Transform t in root.transform) t.gameObject.layer = root.layer;
            return PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally { Object.DestroyImmediate(root); }
    }

    /// <summary>A Blender model from Resources/FarmArt as a plain child (prefab placeholders, icons).</summary>
    static void ArtChild(GameObject root, string model, string name, Vector3 pos, Quaternion rot)
    {
        var art = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Resources/FarmArt/{model}.fbx");
        if (art == null) return;
        var g = Object.Instantiate(art);
        g.name = name;
        g.transform.SetParent(root.transform, false);
        g.transform.localPosition = pos;
        g.transform.localRotation = rot;
        foreach (var c in g.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);
    }

    static ItemDefinition BlockItem(string asset, string name, string desc, GameObject prefab,
                                    float weight, GameObject held)
    {
        ItemDefinition item = Item(asset, name, desc, ItemCategory.Block, 50, weight, held);
        item.blockPrefab = prefab;
        item.blockWeight = weight;
        item.blockDurability = 60;
        EditorUtility.SetDirty(item);
        return item;
    }

    static void SetFishNetPostProcess(bool enabled)
    {
        const string typeName = "FishNet.Editing.PrefabCollectionGenerator.Generator";
        System.Type type = System.Type.GetType($"{typeName}, FishNet.Runtime");
        if (type == null)
            foreach (Assembly asm in System.AppDomain.CurrentDomain.GetAssemblies())
            {
                type = asm.GetType(typeName, throwOnError: false);
                if (type != null) break;
            }
        type?.GetField("IgnorePostProcess", BindingFlags.Public | BindingFlags.Static)
            ?.SetValue(null, !enabled);
    }

    static CropDefinition Crop(string asset, string name, int stages, float seconds,
                               ItemDefinition produce, int pMin, int pMax,
                               ItemDefinition seed, int sMin, int sMax,
                               Color stem, Color ripe, float height, int perRow)
    {
        string path = $"{CropDir}/{asset}.asset";
        var c = AssetDatabase.LoadAssetAtPath<CropDefinition>(path);
        if (c == null)
        {
            c = ScriptableObject.CreateInstance<CropDefinition>();
            AssetDatabase.CreateAsset(c, path);
        }
        c.cropName = name;
        c.stages = stages;
        c.secondsToGrow = seconds;
        c.produce = produce; c.produceMin = pMin; c.produceMax = pMax;
        c.seedItem = seed;   c.seedsMin = sMin;   c.seedsMax = sMax;
        c.stemColor = stem;  c.ripeColor = ripe;
        c.ripeHeight = height;
        c.plantsPerRow = perRow;
        EditorUtility.SetDirty(c);
        return c;
    }

    static GameObject Model(string name, System.Action<GameObject> build)
    {
        string path = $"{PrefabDir}/{name}.prefab";
        var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (existing != null) return existing;

        var root = new GameObject(name);
        try
        {
            build(root);
            return PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally { Object.DestroyImmediate(root); }
    }

    static GameObject Part(GameObject parent, string name, Vector3 pos, Vector3 scale, Material mat)
    {
        var p = GameObject.CreatePrimitive(PrimitiveType.Cube);
        p.name = name;
        Object.DestroyImmediate(p.GetComponent<Collider>());
        p.transform.SetParent(parent.transform, false);
        p.transform.localPosition = pos;
        p.transform.localScale = scale;
        p.GetComponent<MeshRenderer>().sharedMaterial = mat;
        return p;
    }

    static Material Mat(string name, Color color)
    {
        string path = $"{MaterialDir}/{name}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, path);
        }
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        else if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static void Register(params ItemDefinition[] items)
    {
        var registry = AssetDatabase.LoadAssetAtPath<ItemRegistry>(ItemRegistryPath);
        if (registry == null)
        {
            Debug.LogError($"[FarmingSetup] No ItemRegistry at {ItemRegistryPath}.");
            return;
        }
        foreach (var item in items)
            if (item != null && !registry.items.Contains(item)) registry.items.Add(item);
        EditorUtility.SetDirty(registry);
    }

    static void EnsureFolder(string parent, string child)
    {
        if (!AssetDatabase.IsValidFolder(parent))
        {
            string grand = Path.GetDirectoryName(parent)?.Replace('\\', '/');
            string leaf = Path.GetFileName(parent);
            if (!string.IsNullOrEmpty(grand)) AssetDatabase.CreateFolder(grand, leaf);
        }
        if (!AssetDatabase.IsValidFolder($"{parent}/{child}"))
            AssetDatabase.CreateFolder(parent, child);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Scene
    // ══════════════════════════════════════════════════════════════════════════

    static void WireScene()
    {
        // Open GameWorld ADDITIVELY when it isn't loaded: switching scenes would
        // pop a modal "save your changes?" dialog, which blocks automation (and
        // nobody asked to close the scene they're editing).
        UnityEngine.SceneManagement.Scene opened = default;
        if (Object.FindFirstObjectByType<VehicleManager>() == null)
        {
            if (!File.Exists(ScenePath))
            {
                Debug.LogWarning("[FarmingSetup] GameWorld scene not found — add FarmManager next to " +
                                 "VehicleManager and FarmToolController to BuildingSystem manually.");
                return;
            }
            opened = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
        }

        VehicleManager vm = Object.FindFirstObjectByType<VehicleManager>();
        if (vm == null)
        {
            Debug.LogWarning("[FarmingSetup] No VehicleManager in the scene — run " +
                             "FarmOS ▸ Vehicles ▸ Setup Vehicle System first.");
            return;
        }

        if (vm.GetComponent<FarmVisuals>() == null) vm.gameObject.AddComponent<FarmVisuals>();
        if (vm.GetComponent<FarmManager>() == null) vm.gameObject.AddComponent<FarmManager>();

        var building = Object.FindFirstObjectByType<BuildingSystem>();
        GameObject host = building != null ? building.gameObject : vm.gameObject;
        if (host.GetComponent<FarmToolController>() == null) host.AddComponent<FarmToolController>();

        bool changed = EditorSceneManager.MarkSceneDirty(vm.gameObject.scene);
        if (changed) EditorSceneManager.SaveScene(vm.gameObject.scene);
        if (opened.IsValid()) EditorSceneManager.CloseScene(opened, true);
    }
}
