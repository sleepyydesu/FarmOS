// Assets/Editor/VehicleSystemSetup.cs
//
// One-click setup for the vehicle system:  FarmOS ▸ Vehicles ▸ Setup Vehicle System
//
// Creates (idempotent — safe to run again):
//   • Placeholder part prefabs (primitive meshes) in Assets/Prefabs/Vehicle:
//     DriverSeat, Engine, Bearing, Wheel — each with
//     NetworkObject + NetworkTransform + part script, layer "Block".
//   • Lift prefab (NetworkObject + LiftController, platform on Block layer).
//   • ItemDefinition assets (incl. Connector & Lift tools) in
//     Assets/ScriptableObjects/Data/Items/Vehicle.
//   • Registers all items in Assets/Resources/ItemRegistry.asset.
//   • Scene wiring in GameWorld: VehicleManager on the BlockPlacer object
//     (liftPrefab assigned), VehicleToolController on the BuildingSystem object.
//
// FishNet note: prefabs with NetworkObject are auto-added to
// DefaultPrefabObjects when assets refresh. If spawning fails, use
// Fish-Networking ▸ Refresh Default Prefabs.
using System.IO;
using FishNet.Component.Transforming;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class VehicleSystemSetup
{
    const string PrefabDir = "Assets/Prefabs/Vehicle";
    const string MaterialDir = "Assets/Materials/Vehicle";
    const string ItemDir = "Assets/ScriptableObjects/Data/Items/Vehicle";
    const string RegistryPath = "Assets/Resources/ItemRegistry.asset";
    const string ScenePath = "Assets/Scenes/GameWorld.unity";

    [MenuItem("FarmOS/Vehicles/Setup Vehicle System")]
    public static void Setup()
    {
        EnsureFolders();

        // ── 1. Prefabs ────────────────────────────────────────────────────────
        GameObject seat = BuildSeatPrefab();
        GameObject engine = BuildEnginePrefab();
        GameObject bearing = BuildBearingPrefab();
        GameObject suspension = BuildSuspensionPrefab();
        GameObject wheel = BuildWheelPrefab();
        GameObject lift = BuildLiftPrefab();

        // ── 2. Items ──────────────────────────────────────────────────────────
        ItemDefinition iSeat = MakeBlockItem("Item_DriverSeat", "Driver Seat",
            "Sit here (E) to drive a creation. Wire it to an engine with the Connector tool.",
            seat, 30f);
        ItemDefinition iEngine = MakeBlockItem("Item_Engine", "Engine",
            "Drives connected wheels. Burns any fuel fluid from a wired Fluid Tank.",
            engine, 80f);
        ItemDefinition iBearing = MakeBlockItem("Item_Bearing", "Bearing",
            "Rotating mount: the block placed on its disc spins around the bearing axis. " +
            "Wire an engine to it to drive the spin. (Wheels on bearings stay rigid.)",
            bearing, 5f);
        ItemDefinition iSuspension = MakeBlockItem("Item_Suspension", "Suspension",
            "Spring piston: the block placed on it can compress/extend along the piston axis.",
            suspension, 8f);
        ItemDefinition iWheel = MakeBlockItem("Item_Wheel", "Wheel",
            "Suspension wheel. Wire to an engine (or via a bearing) to drive it.",
            wheel, 20f);
        ItemDefinition iConnector = MakeToolItem("Item_ConnectorTool", "Connector",
            "Click two vehicle parts to wire them together. Right-click clears wiring.",
            ToolBehaviour.Connector);
        ItemDefinition iLift = MakeToolItem("Item_LiftTool", "Lift",
            "Click a creation or the ground to place a build lift. R / Shift+R adjust height.",
            ToolBehaviour.Lift);

        // ── 3. Registry ───────────────────────────────────────────────────────
        RegisterItems(iSeat, iEngine, iBearing, iSuspension, iWheel, iConnector, iLift);

        // Fuel containers were replaced by the fluid system. Run
        // FarmOS ▸ Fluids ▸ Setup Fluid System to clean up the old prefab and
        // item — this menu deliberately does not delete assets on its own.

        // ── 4. FishNet spawnable prefabs ──────────────────────────────────────
        // Newly created/replaced NetworkObject prefabs need their AssetPathHash
        // regenerated in DefaultPrefabObjects, otherwise NetworkManager.Awake
        // throws ("AssetPathHash is not set for GameObject ...").
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        if (!EditorApplication.ExecuteMenuItem("Tools/Fish-Networking/Utility/Refresh Default Prefabs"))
            Debug.LogWarning("[VehicleSystemSetup] Could not run Tools ▸ Fish-Networking ▸ " +
                             "Utility ▸ Refresh Default Prefabs — please run it manually.");

        // ── 5. Scene wiring ───────────────────────────────────────────────────
        WireScene(lift);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[VehicleSystemSetup] Done. Prefabs in Assets/Prefabs/Vehicle, " +
                  "items registered, GameWorld scene wired.");
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Prefab builders
    // ══════════════════════════════════════════════════════════════════════════

    static GameObject BuildSeatPrefab() =>
        BuildPartPrefab("DriverSeat", typeof(DriverSeatBlock), root =>
        {
            AddVisual(root, PrimitiveType.Cube, "Base",
                new Vector3(0f, -0.3f, 0f), Quaternion.identity,
                new Vector3(0.95f, 0.4f, 0.95f), Mat("Vehicle_Seat", new Color(0.65f, 0.15f, 0.15f)));
            AddVisual(root, PrimitiveType.Cube, "Backrest",
                new Vector3(0f, 0.1f, -0.38f), Quaternion.identity,
                new Vector3(0.95f, 0.9f, 0.2f), Mat("Vehicle_Seat", new Color(0.65f, 0.15f, 0.15f)));

            var col = root.AddComponent<BoxCollider>();
            col.size = Vector3.one;
        });

    static GameObject BuildEnginePrefab() =>
        BuildPartPrefab("Engine", typeof(EngineBlock), root =>
        {
            var col0 = root.AddComponent<BoxCollider>();
            col0.size = Vector3.one;
            if (VehicleUpgradeSetup.AddModel(root, "Engine") != null) return;     // Blender model (F:\Blender\FarmOS\Vehicle.blend)
            Object.DestroyImmediate(col0);
            AddVisual(root, PrimitiveType.Cube, "Body",
                Vector3.zero, Quaternion.identity,
                new Vector3(0.95f, 0.8f, 0.95f), Mat("Vehicle_Engine", new Color(0.2f, 0.2f, 0.22f)));
            AddVisual(root, PrimitiveType.Cylinder, "Exhaust",
                new Vector3(0.25f, 0.55f, 0f), Quaternion.identity,
                new Vector3(0.15f, 0.15f, 0.15f), Mat("Vehicle_Metal", new Color(0.5f, 0.5f, 0.55f)));

            var col = root.AddComponent<BoxCollider>();
            col.size = Vector3.one;
        });

    static GameObject BuildBearingPrefab() =>
        BuildPartPrefab("Bearing", typeof(BearingBlock), root =>
        {
            // GHOST / flush mount (Scrap Mechanic style): the bearing's origin
            // sits ON the face between two cells and takes no grid space, so the
            // host block and the block on the bearing end up directly adjacent.
            // Everything is modelled around y = 0 and made slightly WIDER than a
            // block so a rim shows in the seam and can still be aimed at.
            // The ring is deliberately WIDER than a 1 m block so a visible collar
            // sticks out all the way round the seam — otherwise a flush mount
            // sandwiched between two blocks would be completely invisible. A big
            // enough tyre or block still covers it, which is the intent.
            AddVisual(root, PrimitiveType.Cylinder, "Base",
                new Vector3(0f, -0.05f, 0f), Quaternion.identity,
                new Vector3(1.15f, 0.05f, 1.15f), Mat("Vehicle_Metal", new Color(0.5f, 0.5f, 0.55f)));
            AddVisual(root, PrimitiveType.Cylinder, "Disc",
                new Vector3(0f, 0.05f, 0f), Quaternion.identity,
                new Vector3(1.3f, 0.06f, 1.3f), Mat("Vehicle_Bearing", new Color(0.15f, 0.4f, 0.9f)));

            // TRIGGER: keeps aiming/adjacency working without physical collision.
            // Matches the ring so the visible rim is what you actually click, and
            // stays thin enough never to reach into either neighbouring cell.
            var col = root.AddComponent<BoxCollider>();
            col.center = Vector3.zero;
            col.size = new Vector3(1.3f, 0.22f, 1.3f);
            col.isTrigger = true;
        });

    static GameObject BuildSuspensionPrefab() =>
        BuildPartPrefab("Suspension", typeof(SuspensionBlock), root =>
        {
            // Mounts on local -Y; the piston extends up (+Y) toward the sprung cell.
            Transform model = VehicleUpgradeSetup.AddModel(root, "Suspension");
            if (model != null)
            {
                var c = root.AddComponent<BoxCollider>();
                c.size = new Vector3(0.8f, 0.95f, 0.8f);
                c.isTrigger = true;
                root.GetComponent<SuspensionBlock>().piston = model.Find("Piston");
                return;
            }
            AddVisual(root, PrimitiveType.Cylinder, "Barrel",
                new Vector3(0f, -0.25f, 0f), Quaternion.identity,
                new Vector3(0.5f, 0.25f, 0.5f), Mat("Vehicle_Suspension", new Color(0.2f, 0.65f, 0.25f)));

            var piston = new GameObject("Piston");
            piston.transform.SetParent(root.transform, false);
            AddVisual(piston, PrimitiveType.Cylinder, "PistonMesh",
                new Vector3(0f, 0.15f, 0f), Quaternion.identity,
                new Vector3(0.26f, 0.35f, 0.26f), Mat("Vehicle_Metal", new Color(0.5f, 0.5f, 0.55f)));

            // TRIGGER: the joint carries the load, not this collider
            var col = root.AddComponent<BoxCollider>();
            col.size = new Vector3(0.8f, 0.95f, 0.8f);
            col.isTrigger = true;

            var suspension = root.GetComponent<SuspensionBlock>();
            suspension.piston = piston.transform;
        });

    static GameObject BuildWheelPrefab() =>
        BuildPartPrefab("Wheel", typeof(WheelBlock), root =>
        {
            // Visual pivot (steer + spin applied here by WheelBlock)
            var visual = new GameObject("Visual");
            visual.transform.SetParent(root.transform, false);

            // Bigger than one cell (1.5 m across) so the chassis actually clears
            // the ground and the car is drivable. The cylinder's own axis is Y,
            // so the 90° Z rotation puts the axle on local X.
            AddVisual(visual, PrimitiveType.Cylinder, "Tire",
                Vector3.zero, Quaternion.Euler(0f, 0f, 90f),
                new Vector3(1.5f, 0.25f, 1.5f), Mat("Vehicle_Tire", new Color(0.1f, 0.1f, 0.1f)));
            AddVisual(visual, PrimitiveType.Cylinder, "Hub",
                Vector3.zero, Quaternion.Euler(0f, 0f, 90f),
                new Vector3(0.6f, 0.26f, 0.6f), Mat("Vehicle_Metal", new Color(0.5f, 0.5f, 0.55f)));

            // TRIGGER: suspension raycast carries the vehicle, not this collider.
            // Kept inside one cell so grid placement stays predictable even
            // though the tyre visual overhangs it.
            var col = root.AddComponent<BoxCollider>();
            col.size = new Vector3(0.9f, 0.9f, 0.9f);
            col.isTrigger = true;

            var wheelBlock = root.GetComponent<WheelBlock>();
            wheelBlock.visual = visual.transform;
            wheelBlock.wheelRadius = 0.75f;      // matches the 1.5 m tyre
            wheelBlock.suspensionRest = 0.5f;
        });

    static GameObject BuildLiftPrefab()
    {
        string path = $"{PrefabDir}/Lift.prefab";
        GameObject root = new GameObject("Lift");

        try
        {
            root.AddComponent<NetworkObject>();
            AddNetworkTransform(root);
            var lift = root.AddComponent<LiftController>();

            // Base (solid, Default layer, sits on terrain)
            AddVisual(root, PrimitiveType.Cube, "BasePlate",
                new Vector3(0f, 0.1f, 0f), Quaternion.identity,
                new Vector3(1.8f, 0.2f, 1.8f), Mat("Vehicle_Lift", new Color(0.9f, 0.55f, 0.1f)));
            var baseCol = root.AddComponent<BoxCollider>();
            baseCol.center = new Vector3(0f, 0.1f, 0f);
            baseCol.size = new Vector3(1.8f, 0.2f, 1.8f);

            // Pillar (stretches with height — LiftController scales it)
            var pillar = new GameObject("Pillar");
            pillar.transform.SetParent(root.transform, false);
            AddVisual(pillar, PrimitiveType.Cylinder, "PillarMesh",
                Vector3.zero, Quaternion.identity,
                new Vector3(0.25f, 1f, 0.25f), Mat("Vehicle_Metal", new Color(0.5f, 0.5f, 0.55f)));

            // Platform (solid, Block layer so BlockPlacer raycasts can build on it)
            var platform = new GameObject("Platform");
            platform.transform.SetParent(root.transform, false);
            platform.transform.localPosition = new Vector3(0f, 1.85f, 0f);
            platform.layer = LayerMask.NameToLayer("Block");
            AddVisual(platform, PrimitiveType.Cube, "PlatformMesh",
                Vector3.zero, Quaternion.identity,
                new Vector3(1.8f, 0.15f, 1.8f), Mat("Vehicle_Lift", new Color(0.9f, 0.55f, 0.1f)));
            var platCol = platform.AddComponent<BoxCollider>();
            platCol.size = new Vector3(1.8f, 0.15f, 1.8f);

            lift.platform = platform.transform;
            lift.pillar = pillar.transform;

            return PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally { Object.DestroyImmediate(root); }
    }

    static GameObject BuildPartPrefab(string name, System.Type partType,
                                      System.Action<GameObject> build)
    {
        string path = $"{PrefabDir}/{name}.prefab";
        GameObject root = new GameObject(name);

        try
        {
            root.layer = LayerMask.NameToLayer("Block");
            root.AddComponent<NetworkObject>();
            AddNetworkTransform(root);
            root.AddComponent(partType);
            build(root);

            return PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally { Object.DestroyImmediate(root); }
    }

    static void AddNetworkTransform(GameObject go)
    {
        var nt = go.AddComponent<NetworkTransform>();

        // server-authoritative movement (physics runs on the server)
        var so = new SerializedObject(nt);
        var prop = so.FindProperty("_clientAuthoritative");
        if (prop != null) { prop.boolValue = false; so.ApplyModifiedPropertiesWithoutUndo(); }
    }

    static void AddVisual(GameObject parent, PrimitiveType type, string name,
                          Vector3 localPos, Quaternion localRot, Vector3 localScale,
                          Material mat)
    {
        GameObject v = GameObject.CreatePrimitive(type);
        v.name = name;
        Object.DestroyImmediate(v.GetComponent<Collider>());
        v.transform.SetParent(parent.transform, false);
        v.transform.localPosition = localPos;
        v.transform.localRotation = localRot;
        v.transform.localScale = localScale;
        v.layer = parent.layer;
        if (mat != null) v.GetComponent<MeshRenderer>().sharedMaterial = mat;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Materials / Items / Registry
    // ══════════════════════════════════════════════════════════════════════════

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

    static ItemDefinition MakeBlockItem(string assetName, string itemName,
                                        string description, GameObject prefab,
                                        float blockWeight)
    {
        ItemDefinition item = LoadOrCreateItem(assetName);
        item.itemName = itemName;
        item.description = description;
        item.category = ItemCategory.Block;
        item.blockPrefab = prefab;
        item.blockWeight = blockWeight;
        item.blockDurability = 100;
        item.maxStack = 50;
        EditorUtility.SetDirty(item);
        return item;
    }

    static ItemDefinition MakeToolItem(string assetName, string itemName,
                                       string description, ToolBehaviour behaviour)
    {
        ItemDefinition item = LoadOrCreateItem(assetName);
        item.itemName = itemName;
        item.description = description;
        item.category = ItemCategory.Tool;
        item.toolBehaviour = behaviour;
        item.maxStack = 1;
        EditorUtility.SetDirty(item);
        return item;
    }

    static ItemDefinition LoadOrCreateItem(string assetName)
    {
        string path = $"{ItemDir}/{assetName}.asset";
        var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(path);
        if (item == null)
        {
            item = ScriptableObject.CreateInstance<ItemDefinition>();
            AssetDatabase.CreateAsset(item, path);
        }
        return item;
    }

    static void RegisterItems(params ItemDefinition[] items)
    {
        var registry = AssetDatabase.LoadAssetAtPath<ItemRegistry>(RegistryPath);
        if (registry == null)
        {
            Debug.LogWarning($"[VehicleSystemSetup] No ItemRegistry at {RegistryPath} — creating one. " +
                             "Make sure your existing items are added to it too!");
            registry = ScriptableObject.CreateInstance<ItemRegistry>();
            AssetDatabase.CreateAsset(registry, RegistryPath);
        }

        foreach (var item in items)
            if (item != null && !registry.items.Contains(item))
                registry.items.Add(item);

        EditorUtility.SetDirty(registry);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Scene wiring
    // ══════════════════════════════════════════════════════════════════════════

    static void WireScene(GameObject liftPrefab)
    {
        var active = EditorSceneManager.GetActiveScene();
        bool openedHere = false;

        if (Object.FindFirstObjectByType<BlockPlacer>() == null)
        {
            if (!File.Exists(ScenePath))
            {
                Debug.LogWarning("[VehicleSystemSetup] GameWorld scene not found — add " +
                                 "VehicleManager (BlockPlacer object) and VehicleToolController " +
                                 "(BuildingSystem object) manually.");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            active = EditorSceneManager.OpenScene(ScenePath);
            openedHere = true;
        }

        BlockPlacer placer = Object.FindFirstObjectByType<BlockPlacer>();
        BuildingSystem building = Object.FindFirstObjectByType<BuildingSystem>();

        if (placer != null)
        {
            var vm = placer.GetComponent<VehicleManager>();
            if (vm == null) vm = placer.gameObject.AddComponent<VehicleManager>();
            vm.liftPrefab = liftPrefab != null ? liftPrefab.GetComponent<NetworkObject>() : null;
            EditorUtility.SetDirty(placer.gameObject);
        }
        else Debug.LogWarning("[VehicleSystemSetup] No BlockPlacer in scene — VehicleManager not added.");

        if (building != null)
        {
            if (building.GetComponent<VehicleToolController>() == null)
                building.gameObject.AddComponent<VehicleToolController>();
            if (building.GetComponent<PartMenuUI>() == null)
                building.gameObject.AddComponent<PartMenuUI>();

            // PlayerInteraction (F to interact: seats, lifts, engines, fuel,
            // harvestables) was never present in the scene — add it here.
            if (Object.FindFirstObjectByType<PlayerInteraction>() == null)
            {
                var interaction = building.gameObject.AddComponent<PlayerInteraction>();
                interaction.interactRange = 5f;
                interaction.interactMask = LayerMask.GetMask("Resource", "OreNode", "Block");
            }
            EditorUtility.SetDirty(building.gameObject);
        }
        else Debug.LogWarning("[VehicleSystemSetup] No BuildingSystem in scene — VehicleToolController not added.");

        EditorSceneManager.MarkSceneDirty(active);
        EditorSceneManager.SaveScene(active);
        if (openedHere)
            Debug.Log("[VehicleSystemSetup] GameWorld scene was opened and saved.");
    }

    static void EnsureFolders()
    {
        CreateFolder("Assets/Prefabs", "Vehicle");
        CreateFolder("Assets/Materials", "Vehicle");
        CreateFolder("Assets/ScriptableObjects/Data/Items", "Vehicle");
        CreateFolder("Assets", "Resources");
    }

    static void CreateFolder(string parent, string name)
    {
        if (!AssetDatabase.IsValidFolder($"{parent}/{name}"))
            AssetDatabase.CreateFolder(parent, name);
    }
}
