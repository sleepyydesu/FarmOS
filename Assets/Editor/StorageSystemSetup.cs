// Assets/Editor/StorageSystemSetup.cs
//
// One-click setup for item storage:  FarmOS ▸ Storage ▸ Setup Storage System
//
// Creates (idempotent — safe to run again, and silent on a re-run):
//   • Placeholder block prefabs in Assets/Prefabs/Storage:
//     Chest, ChestAccess, StorageVault, VaultPort, ItemPipe.
//   • ItemDefinitions in Assets/ScriptableObjects/Data/Items/Storage, registered
//     in the ItemRegistry.
//   • StorageManager + CreativeMode next to VehicleManager, and ContainerUI on
//     the BuildingSystem object.
//   • Swaps the retired DebugItemGiver in the scene for CreativeMode.
//
// The vault prefab is a plain cube on purpose: StorageVaultBlock draws the real
// shell at runtime from the merged box size, exactly like the fluid tank.
using System.IO;
using System.Reflection;
using FishNet.Component.Transforming;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class StorageSystemSetup
{
    const string PrefabDir = "Assets/Prefabs/Storage";
    const string MaterialDir = "Assets/Materials/Storage";
    const string ItemDir = "Assets/ScriptableObjects/Data/Items/Storage";
    const string ItemRegistryPath = "Assets/Resources/ItemRegistry.asset";
    const string ScenePath = "Assets/Scenes/GameWorld.unity";

    static bool forceRebuildPrefabs;

    [MenuItem("FarmOS/Storage/Setup Storage System")]
    public static void Setup()
    {
        EnsureFolders();

        GameObject chest, access, vault, vaultPort, pipe;

        // FishNet's prefab generator runs inside each SaveAsPrefabAsset and logs
        // "same assetPath hash of 0" while several freshly written NetworkObjects
        // are still unhashed. Muting it keeps a first run quiet; the full refresh
        // below is what actually assigns the hashes.
        SetFishNetPostProcess(false);
        try
        {
            chest = BuildChestPrefab();
            access = BuildChestAccessPrefab();
            vault = BuildVaultPrefab();
            vaultPort = BuildVaultPortPrefab();
            pipe = BuildItemPipePrefab();
        }
        finally
        {
            SetFishNetPostProcess(true);
        }

        ItemDefinition iChest = MakeBlockItem("Item_Chest", "Chest",
            "Holds items. Open it with F. Place two side by side and they become one " +
            "large chest. Machines cannot reach it — use a Hatch Chest for that.",
            chest, 12f);

        ItemDefinition iAccess = MakeBlockItem("Item_ChestAccess", "Hatch Chest",
            "A chest with hatches on all four sides, so item pipes can reach it from " +
            "any direction. Set it to Push to make it the chest being emptied; Auto " +
            "accepts deliveries without sending. Pairs into a large chest like the " +
            "plain one.", access, 16f);

        ItemDefinition iVault = MakeBlockItem("Item_StorageVault", "Storage Vault",
            "Place vaults against each other and they merge into one container, up to " +
            "8 blocks on every axis. Fit a Vault Hatch to connect it to pipes.", vault, 40f);

        ItemDefinition iVaultPort = MakeBlockItem("Item_VaultPort", "Vault Hatch",
            "A vault block with a hatch — the only part of a vault an item pipe can reach.",
            vaultPort, 42f);

        ItemDefinition iPipe = MakeBlockItem("Item_ItemPipe", "Item Vacuum Pipe",
            "Glass tube that carries items between hatch chests and vault hatches — you " +
            "can watch the goods move through it. Fluid pipes are a separate line and " +
            "never mix with these.", pipe, 6f);

        ItemDefinition iIron = MakeUpgradeItem("Item_BackpackIron", "Iron Upgrade",
            "Fit it in the Iron socket at the bottom of your backpack to unlock two more " +
            "rows — 50 slots in total. Take it back out and the rows lock again; anything " +
            "in them comes back to you first.");

        ItemDefinition iGold = MakeUpgradeItem("Item_BackpackGold", "Gold Upgrade",
            "Fit it alongside the Iron Upgrade to unlock two rows more — 70 slots in " +
            "total. Gold on its own does nothing: the tiers stack rather than replace.");

        RegisterItems(iChest, iAccess, iVault, iVaultPort, iPipe, iIron, iGold);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        if (!EditorApplication.ExecuteMenuItem("Tools/Fish-Networking/Utility/Refresh Default Prefabs"))
            Debug.LogWarning("[StorageSystemSetup] Could not run Tools ▸ Fish-Networking ▸ " +
                             "Utility ▸ Refresh Default Prefabs — please run it manually.");

        WireScene();

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[StorageSystemSetup] Done. Prefabs in Assets/Prefabs/Storage, items " +
                  "registered, StorageManager + CreativeMode wired. G now toggles creative " +
                  "mode instead of dumping items.");
    }

    /// <summary>Forces the five prefabs to be regenerated. Use after changing a builder below.</summary>
    [MenuItem("FarmOS/Storage/Rebuild Storage Prefabs")]
    public static void RebuildPrefabs()
    {
        forceRebuildPrefabs = true;
        try { Setup(); }
        finally { forceRebuildPrefabs = false; }
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Prefabs
    // ══════════════════════════════════════════════════════════════════════════

    static GameObject BuildChestPrefab() =>
        BuildBlockPrefab("Chest", typeof(ChestBlock), root =>
        {
            AddVisual(root, "Body", new Vector3(0f, -0.12f, 0f),
                      new Vector3(0.92f, 0.66f, 0.92f),
                      Mat("Storage_ChestBody", new Color(0.42f, 0.30f, 0.18f)));
            AddVisual(root, "Lid", new Vector3(0f, 0.3f, 0f),
                      new Vector3(0.96f, 0.2f, 0.96f),
                      Mat("Storage_ChestLid", new Color(0.55f, 0.40f, 0.24f)));
            AddVisual(root, "Latch", new Vector3(0f, 0.12f, 0.47f),
                      new Vector3(0.2f, 0.2f, 0.08f),
                      Mat("Storage_Trim", new Color(0.78f, 0.62f, 0.32f)));

            var col = root.AddComponent<BoxCollider>();
            col.size = Vector3.one;

            var chest = root.GetComponent<ChestBlock>();
            chest.slotCount = 18;
            chest.allowPairing = true;   // two side by side become one 2x1x1 chest
        });

    static GameObject BuildChestAccessPrefab() =>
        BuildBlockPrefab("ChestAccess", typeof(ChestAccessBlock), root =>
        {
            AddVisual(root, "Body", new Vector3(0f, -0.12f, 0f),
                      new Vector3(0.92f, 0.66f, 0.92f),
                      Mat("Storage_ChestBody", new Color(0.42f, 0.30f, 0.18f)));
            AddVisual(root, "Lid", new Vector3(0f, 0.3f, 0f),
                      new Vector3(0.96f, 0.2f, 0.96f),
                      Mat("Storage_ChestLid", new Color(0.55f, 0.40f, 0.24f)));

            // A hatch on ALL FOUR sides, Scrap-Mechanic style. A container you
            // have to rotate to plumb is a container you will rotate wrong, and
            // this variant exists precisely so you can put a pipe against it
            // without thinking about which way it is facing.
            Material brass = Mat("Storage_Coupler", new Color(0.78f, 0.62f, 0.32f));

            AddVisual(root, "HatchN", new Vector3(0f, -0.05f, 0.47f),
                      new Vector3(0.46f, 0.40f, 0.10f), brass);
            AddVisual(root, "HatchS", new Vector3(0f, -0.05f, -0.47f),
                      new Vector3(0.46f, 0.40f, 0.10f), brass);
            AddVisual(root, "HatchE", new Vector3(0.47f, -0.05f, 0f),
                      new Vector3(0.10f, 0.40f, 0.46f), brass);
            AddVisual(root, "HatchW", new Vector3(-0.47f, -0.05f, 0f),
                      new Vector3(0.10f, 0.40f, 0.46f), brass);

            // Couplers proud of each hatch, so the connection point reads from
            // across the base rather than only when you are standing on it.
            AddVisual(root, "CouplerN", new Vector3(0f, -0.05f, 0.545f),
                      new Vector3(0.22f, 0.22f, 0.09f), brass);
            AddVisual(root, "CouplerS", new Vector3(0f, -0.05f, -0.545f),
                      new Vector3(0.22f, 0.22f, 0.09f), brass);
            AddVisual(root, "CouplerE", new Vector3(0.545f, -0.05f, 0f),
                      new Vector3(0.09f, 0.22f, 0.22f), brass);
            AddVisual(root, "CouplerW", new Vector3(-0.545f, -0.05f, 0f),
                      new Vector3(0.09f, 0.22f, 0.22f), brass);

            var col = root.AddComponent<BoxCollider>();
            col.size = Vector3.one;

            var chest = root.GetComponent<ChestAccessBlock>();
            chest.slotCount = 18;
            chest.itemsPerSecond = 8f;
            chest.allowPairing = true;
        });

    static GameObject BuildVaultPrefab() =>
        BuildBlockPrefab("StorageVault", typeof(StorageVaultBlock), root =>
        {
            AddVisual(root, "Body", Vector3.zero, Vector3.one * 0.98f,
                      Mat("Storage_VaultBody", new Color(0.38f, 0.40f, 0.44f)));

            var col = root.AddComponent<BoxCollider>();
            col.size = Vector3.one;

            var vault = root.GetComponent<StorageVaultBlock>();
            vault.slotsPerBlock = 6;
            vault.maxVaultExtent = 8;
        });

    static GameObject BuildVaultPortPrefab() =>
        BuildBlockPrefab("VaultPort", typeof(VaultPortBlock), root =>
        {
            AddVisual(root, "Body", Vector3.zero, Vector3.one * 0.98f,
                      Mat("Storage_VaultBody", new Color(0.38f, 0.40f, 0.44f)));

            // Survives the merge — see StorageVaultBlock.alwaysVisible.
            var hatch = new GameObject("Hatch");
            hatch.transform.SetParent(root.transform, false);
            hatch.layer = root.layer;

            Material brass = Mat("Storage_Coupler", new Color(0.78f, 0.62f, 0.32f));
            Material dark  = Mat("Storage_HatchRecess", new Color(0.16f, 0.17f, 0.19f));

            // Recessed mouth, framed, with the coupler standing proud of it. The
            // recess is what makes it read as an OPENING — a flat plate on the
            // face of a vault just looks like a differently coloured panel.
            AddVisual(hatch, "Frame", new Vector3(0f, 0f, 0.5f),
                      new Vector3(0.64f, 0.64f, 0.10f), brass);
            AddVisual(hatch, "Mouth", new Vector3(0f, 0f, 0.53f),
                      new Vector3(0.42f, 0.42f, 0.08f), dark);
            AddVisual(hatch, "Coupler", new Vector3(0f, 0f, 0.60f),
                      new Vector3(0.28f, 0.28f, 0.14f), brass);

            var col = root.AddComponent<BoxCollider>();
            col.size = Vector3.one;

            var port = root.GetComponent<VaultPortBlock>();
            port.slotsPerBlock = 6;
            port.maxVaultExtent = 8;
            port.alwaysVisible = hatch.transform;
        },
        upToDate: go =>
        {
            var p = go.GetComponent<VaultPortBlock>();
            return p != null && p.alwaysVisible != null;
        });

    static GameObject BuildItemPipePrefab() =>
        BuildBlockPrefab("ItemPipe", typeof(ItemPipeBlock), root =>
        {
            AddVisual(root, "Body", Vector3.zero, new Vector3(0.44f, 0.44f, 0.44f),
                      Mat("Storage_PipeBody", new Color(0.78f, 0.62f, 0.32f)));

            var col = root.AddComponent<BoxCollider>();
            col.size = Vector3.one;

            var pipe = root.GetComponent<ItemPipeBlock>();
            pipe.pipeColor   = new Color(0.72f, 0.80f, 0.86f, 0.30f);
            pipe.tubeColor   = new Color(0.72f, 0.80f, 0.86f, 0.30f);
            pipe.collarColor = new Color(0.78f, 0.62f, 0.32f);
            pipe.moteColor   = new Color(0.86f, 0.70f, 0.36f);
            pipe.throughput  = 8f;
            pipe.pipeRadius  = 0.2f;
        });

    // ══════════════════════════════════════════════════════════════════════════
    //  Helpers
    // ══════════════════════════════════════════════════════════════════════════

    static GameObject BuildBlockPrefab(string name, System.Type blockType,
                                       System.Action<GameObject> build,
                                       System.Predicate<GameObject> upToDate = null)
    {
        string path = $"{PrefabDir}/{name}.prefab";

        if (!forceRebuildPrefabs)
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (existing != null && existing.GetComponent(blockType) != null &&
                (upToDate == null || upToDate(existing)))
                return existing;
        }

        var root = new GameObject(name);
        try
        {
            root.layer = LayerMask.NameToLayer("Block");
            root.AddComponent<NetworkObject>();
            AddNetworkTransform(root);
            root.AddComponent(blockType);
            build(root);
            return PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally { Object.DestroyImmediate(root); }
    }

    static void AddNetworkTransform(GameObject go)
    {
        var nt = go.AddComponent<NetworkTransform>();
        var so = new SerializedObject(nt);
        var prop = so.FindProperty("_clientAuthoritative");
        if (prop != null) { prop.boolValue = false; so.ApplyModifiedPropertiesWithoutUndo(); }
    }

    static void AddVisual(GameObject parent, string name, Vector3 localPos,
                          Vector3 localScale, Material mat)
    {
        GameObject v = GameObject.CreatePrimitive(PrimitiveType.Cube);
        v.name = name;
        Object.DestroyImmediate(v.GetComponent<Collider>());
        v.transform.SetParent(parent.transform, false);
        v.transform.localPosition = localPos;
        v.transform.localScale = localScale;
        v.layer = parent.layer;
        if (mat != null) v.GetComponent<MeshRenderer>().sharedMaterial = mat;
    }

    static ItemDefinition MakeBlockItem(string assetName, string itemName,
                                        string description, GameObject prefab,
                                        float blockWeight)
    {
        string path = $"{ItemDir}/{assetName}.asset";
        var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(path);
        if (item == null)
        {
            item = ScriptableObject.CreateInstance<ItemDefinition>();
            AssetDatabase.CreateAsset(item, path);
        }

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

    /// <summary>
    /// A backpack upgrade. Not a block — it is never placed, it goes in one of
    /// the two sockets on the inventory panel.
    ///
    /// The ASSET NAME is what BackpackUpgrades matches on (Item_BackpackIron /
    /// Item_BackpackGold), so renaming these assets silently turns them into
    /// ordinary junk items. That is why the ids are constants over there rather
    /// than strings typed in twice.
    /// </summary>
    static ItemDefinition MakeUpgradeItem(string assetName, string itemName, string description)
    {
        string path = $"{ItemDir}/{assetName}.asset";
        var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(path);
        if (item == null)
        {
            item = ScriptableObject.CreateInstance<ItemDefinition>();
            AssetDatabase.CreateAsset(item, path);
        }

        item.itemName = itemName;
        item.description = description;
        item.category = ItemCategory.Part;
        item.blockPrefab = null;
        item.maxStack = 4;
        item.weight = 2f;
        item.toolDurability = 0;
        EditorUtility.SetDirty(item);
        return item;
    }

    static void RegisterItems(params ItemDefinition[] items)
    {
        var registry = AssetDatabase.LoadAssetAtPath<ItemRegistry>(ItemRegistryPath);
        if (registry == null)
        {
            Debug.LogWarning($"[StorageSystemSetup] No ItemRegistry at {ItemRegistryPath} — creating one.");
            registry = ScriptableObject.CreateInstance<ItemRegistry>();
            AssetDatabase.CreateAsset(registry, ItemRegistryPath);
        }

        foreach (var item in items)
            if (item != null && !registry.items.Contains(item)) registry.items.Add(item);

        EditorUtility.SetDirty(registry);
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

    static void EnsureFolders()
    {
        EnsureFolder("Assets/Prefabs", "Storage");
        EnsureFolder("Assets/Materials", "Storage");
        EnsureFolder("Assets/ScriptableObjects/Data/Items", "Storage");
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

    /// <summary>Mutes FishNet's incremental prefab postprocessor. See FluidSystemSetup for the full note.</summary>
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

    // ══════════════════════════════════════════════════════════════════════════
    //  Scene wiring
    // ══════════════════════════════════════════════════════════════════════════

    static void WireScene()
    {
        if (Object.FindFirstObjectByType<VehicleManager>() == null)
        {
            if (!File.Exists(ScenePath))
            {
                Debug.LogWarning("[StorageSystemSetup] GameWorld scene not found — add " +
                                 "StorageManager and CreativeMode next to VehicleManager manually.");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene(ScenePath);
        }

        VehicleManager vm = Object.FindFirstObjectByType<VehicleManager>();
        if (vm == null)
        {
            Debug.LogWarning("[StorageSystemSetup] No VehicleManager in the scene — run " +
                             "FarmOS ▸ Vehicles ▸ Setup Vehicle System first.");
            return;
        }

        if (vm.GetComponent<StorageManager>() == null) vm.gameObject.AddComponent<StorageManager>();
        if (vm.GetComponent<CreativeMode>() == null) vm.gameObject.AddComponent<CreativeMode>();

        // ContainerUI is a plain client-side window; it belongs with the other
        // block UIs on the BuildingSystem object.
        var building = Object.FindFirstObjectByType<BuildingSystem>();
        GameObject uiHost = building != null ? building.gameObject : vm.gameObject;
        if (uiHost.GetComponent<ContainerUI>() == null) uiHost.AddComponent<ContainerUI>();

        // The retired item dumper has to go, or G is handled twice.
        foreach (var giver in Object.FindObjectsByType<DebugItemGiver>(FindObjectsSortMode.None))
        {
            Debug.Log($"[StorageSystemSetup] Removed retired DebugItemGiver from '{giver.name}'.");
            Object.DestroyImmediate(giver);
        }

        EditorSceneManager.MarkSceneDirty(vm.gameObject.scene);
        EditorSceneManager.SaveScene(vm.gameObject.scene);
    }
}
