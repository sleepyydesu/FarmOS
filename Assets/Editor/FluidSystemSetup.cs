// Assets/Editor/FluidSystemSetup.cs
//
// One-click setup for the fluid system:  FarmOS ▸ Fluids ▸ Setup Fluid System
//
// Creates (idempotent — safe to run again):
//   • FluidDefinition assets in Assets/ScriptableObjects/Data/Fluids:
//     Water, Oil (crude), Diesel.
//   • Assets/Resources/FluidRegistry.asset with all three registered.
//   • Placeholder block prefabs in Assets/Prefabs/Fluid:
//     FluidTank, FluidPort, VacuumPump — NetworkObject + NetworkTransform +
//     the block script, on layer "Block".
//   • ItemDefinitions in Assets/ScriptableObjects/Data/Items/Fluid, registered
//     in the ItemRegistry.
//   • FluidManager on the same scene object as VehicleManager.
//   • Removes the retired Fuel Container prefab and item, and unregisters it.
//
// The tank prefab is deliberately a plain grey cube: the real look is built at
// runtime from the merged box size (see FluidTankBlock.BuildShell), so there is
// nothing here to author per size.
using System.IO;
using System.Reflection;
using FishNet.Component.Transforming;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class FluidSystemSetup
{
    const string PrefabDir = "Assets/Prefabs/Fluid";
    const string MaterialDir = "Assets/Materials/Fluid";
    const string FluidDir = "Assets/ScriptableObjects/Data/Fluids";
    const string ItemDir = "Assets/ScriptableObjects/Data/Items/Fluid";
    const string FluidRegistryPath = "Assets/Resources/FluidRegistry.asset";
    const string ItemRegistryPath = "Assets/Resources/ItemRegistry.asset";
    const string ScenePath = "Assets/Scenes/GameWorld.unity";

    // Retired by this system.
    const string OldFuelPrefab = "Assets/Prefabs/Vehicle/FuelContainer.prefab";
    const string OldFuelItem = "Assets/ScriptableObjects/Data/Items/Vehicle/Item_FuelContainer.asset";

    /// <summary>
    /// Set by the "Rebuild Fluid Prefabs" menu. Normally false: an existing,
    /// correct prefab is LEFT ALONE rather than rewritten.
    ///
    /// This is what makes a second run of this menu silent. Rewriting a prefab
    /// resets its NetworkObject's AssetPathHash to 0 until FishNet's generator
    /// reassigns it, and while several sit at 0 the generator logs "have the
    /// same assetPath hash of 0" for every pair. The hashes always come out
    /// right (the refresh at the end sees to that), but re-running a setup menu
    /// should not produce a wall of red that means nothing.
    /// </summary>
    static bool forceRebuildPrefabs;

    [MenuItem("FarmOS/Fluids/Setup Fluid System")]
    public static void Setup()
    {
        EnsureFolders();

        // ── 1. Fluids ─────────────────────────────────────────────────────────
        FluidDefinition water = MakeFluid("Fluid_Water", "Water",
            "Drawn from rivers, lakes and open sea with a vacuum pump. Not burnable.",
            new Color(0.22f, 0.55f, 0.95f), opacity: 0.35f, massPerUnit: 0.001f,
            isFuel: false, energy: 0f);

        FluidDefinition diesel = MakeFluid("Fluid_Diesel", "Diesel",
            "Refined from crude oil. What an engine actually wants to drink.",
            new Color(0.95f, 0.82f, 0.35f), opacity: 0.7f, massPerUnit: 0.00085f,
            isFuel: true, energy: 1f);

        FluidDefinition oil = MakeFluid("Fluid_Oil", "Crude Oil",
            "Pumped from a deposit. Burns badly — refine it into Diesel.",
            new Color(0.10f, 0.09f, 0.07f), opacity: 0.95f, massPerUnit: 0.00092f,
            isFuel: true, energy: 0.35f);

        oil.refinesInto = diesel;
        oil.refineYield = 0.6f;
        EditorUtility.SetDirty(oil);

        RegisterFluids(water, oil, diesel);

        // ── 2. Prefabs ────────────────────────────────────────────────────────
        //
        // FishNet's prefab generator runs as an AssetPostprocessor, INSIDE each
        // SaveAsPrefabAsset call. A NetworkObject that has just been written has
        // an AssetPathHash of 0 until the generator assigns one — so writing
        // three of them in a row makes it see several prefabs all claiming hash
        // 0 at once and log "have the same assetPath hash of 0" for every pair.
        //
        // The hashes come out correct either way (the full refresh below fixes
        // them), but five red errors are indistinguishable from a real problem,
        // and a setup menu that cries wolf every run trains you to ignore it.
        // So the incremental pass is switched off while we write, and one full
        // regeneration is run afterwards instead.
        GameObject tank, port, pump, pipe;

        SetFishNetPostProcess(false);
        try
        {
            tank = BuildTankPrefab();
            port = BuildPortPrefab();
            pump = BuildPumpPrefab(water);
            pipe = BuildFluidPipePrefab();
        }
        finally
        {
            // Always put it back, even if a prefab build threw — leaving the
            // generator muted would break every later prefab in the project.
            SetFishNetPostProcess(true);
        }

        // ── 3. Items ──────────────────────────────────────────────────────────
        ItemDefinition iTank = MakeBlockItem("Item_FluidTank", "Fluid Tank",
            "Stores any one fluid. Place tanks against each other and they merge into " +
            "one bigger tank, up to 8 blocks tall. Crouch + F to close the glass panels.",
            tank, 35f);

        ItemDefinition iPort = MakeBlockItem("Item_FluidPort", "Fluid Valve",
            "Fills and empties the tank it is bolted to — the only part of a tank a " +
            "pipe can reach. Wire two valves together with the Connector tool and the " +
            "vehicle docks itself and transfers.",
            port, 20f);

        ItemDefinition iPump = MakeBlockItem("Item_VacuumPump", "Vacuum Pump",
            "Draws from the nearest water source or oil deposit into the tank it serves, " +
            "or into a fluid pipe. Works in any orientation.",
            pump, 45f);

        ItemDefinition iPipe = MakeBlockItem("Item_FluidPipe", "Fluid Vacuum Pipe",
            "Carries fluid between ports and pumps. Joins other fluid pipes automatically; " +
            "item pipes are a separate line.",
            pipe, 6f);

        RegisterItems(iTank, iPort, iPump, iPipe);

        // ── 4. World sources ──────────────────────────────────────────────────
        EnsureWorldSources(water, oil);

        // ── 5. Retire the fuel container ──────────────────────────────────────
        RetireFuelContainer();

        // ── 6. FishNet spawnable prefabs ──────────────────────────────────────
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        if (!EditorApplication.ExecuteMenuItem("Tools/Fish-Networking/Utility/Refresh Default Prefabs"))
            Debug.LogWarning("[FluidSystemSetup] Could not run Tools ▸ Fish-Networking ▸ " +
                             "Utility ▸ Refresh Default Prefabs — please run it manually.");

        // ── 7. Scene wiring ───────────────────────────────────────────────────
        WireScene(water);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[FluidSystemSetup] Done. Prefabs in Assets/Prefabs/Fluid, fluids registered, " +
                  "FluidManager wired, Fuel Container retired.\n" +
                  "If FishNet logged 'same assetPath hash of 0' above, that is its prefab " +
                  "generator seeing freshly written NetworkObjects before it has hashed them. " +
                  "The Refresh Default Prefabs step in this run resolves it — check a prefab's " +
                  "NetworkObject to confirm the hashes are distinct and non-zero.");
    }

    /// <summary>
    /// Regenerates the fluid prefabs from scratch — use after changing a prefab
    /// builder below. Expect a few "same assetPath hash of 0" errors while the
    /// prefabs are written; they are resolved by the refresh at the end.
    /// </summary>
    [MenuItem("FarmOS/Fluids/Rebuild Fluid Prefabs")]
    public static void RebuildPrefabs()
    {
        forceRebuildPrefabs = true;
        try { Setup(); }
        finally { forceRebuildPrefabs = false; }
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Prefabs
    // ══════════════════════════════════════════════════════════════════════════

    static GameObject BuildFluidPipePrefab() =>
        BuildBlockPrefab("FluidPipe", typeof(FluidPipeBlock), root =>
        {
            // Placeholder only — PipeBlock draws the real hub-and-arms shape at
            // runtime from which neighbours it actually connects to.
            AddVisual(root, "Body", Vector3.zero, new Vector3(0.44f, 0.44f, 0.44f),
                      Mat("Fluid_PipeBody", new Color(0.35f, 0.62f, 0.78f)));

            var col = root.AddComponent<BoxCollider>();
            col.size = Vector3.one;

            var pipe = root.GetComponent<FluidPipeBlock>();
            pipe.pipeColor = new Color(0.35f, 0.62f, 0.78f);
            pipe.throughput = 300f;
            pipe.pipeRadius = 0.22f;
        });

    static GameObject BuildTankPrefab() =>
        BuildBlockPrefab("FluidTank", typeof(FluidTankBlock), root =>
        {
            // Placeholder only — FluidTankBlock draws the real shell at runtime
            // from the merged box size and switches this renderer off.
            AddVisual(root, "Body", Vector3.zero, Vector3.one * 0.98f,
                      Mat("Fluid_TankBody", new Color(0.42f, 0.45f, 0.5f)));

            var col = root.AddComponent<BoxCollider>();
            col.size = Vector3.one;

            var tank = root.GetComponent<FluidTankBlock>();
            tank.capacityPerBlock = 1000f;
            tank.maxTankExtent = 8;
        });

    // A port is a TANK BLOCK with a nozzle, so the tank shell draws over it and
    // only the nozzle survives the merge. That is what `alwaysVisible` is for.
    static GameObject BuildPortPrefab() =>
        BuildBlockPrefab("FluidPort", typeof(FluidPortBlock), root =>
        {
            AddVisual(root, "Body", Vector3.zero, new Vector3(0.9f, 0.9f, 0.9f),
                      Mat("Fluid_PortBody", new Color(0.30f, 0.34f, 0.38f)));

            // Everything under here stays visible after the tank shell is built.
            var nozzle = new GameObject("Nozzle");
            nozzle.transform.SetParent(root.transform, false);
            nozzle.layer = root.layer;

            // Points along +Z — FluidPortBlock.Outward is transform.forward, and
            // docking lines two of them up nose to nose.
            AddVisual(nozzle, "Spout", new Vector3(0f, 0f, 0.58f),
                      new Vector3(0.36f, 0.36f, 0.28f),
                      Mat("Fluid_PortNozzle", new Color(0.2f, 0.9f, 0.85f)));
            AddVisual(nozzle, "Collar", new Vector3(0f, 0f, 0.46f),
                      new Vector3(0.62f, 0.62f, 0.12f),
                      Mat("Fluid_PortNozzle", new Color(0.2f, 0.9f, 0.85f)));

            var col = root.AddComponent<BoxCollider>();
            col.size = Vector3.one;

            var port = root.GetComponent<FluidPortBlock>();
            port.capacityPerBlock = 1000f;
            port.maxTankExtent = 8;
            port.alwaysVisible = nozzle.transform;
        },
        upToDate: go =>
        {
            // Rebuild any port prefab from before the port became a tank block —
            // it has no `alwaysVisible`, so its nozzle would vanish into the shell.
            var p = go.GetComponent<FluidPortBlock>();
            return p != null && p.alwaysVisible != null;
        });

    static GameObject BuildPumpPrefab(FluidDefinition water) =>
        BuildBlockPrefab("VacuumPump", typeof(FluidPumpBlock), root =>
        {
            AddVisual(root, "Body", new Vector3(0f, -0.15f, 0f),
                      new Vector3(0.92f, 0.7f, 0.92f),
                      Mat("Fluid_PumpBody", new Color(0.35f, 0.37f, 0.4f)));
            AddVisual(root, "Head", new Vector3(0f, 0.35f, 0f),
                      new Vector3(0.55f, 0.3f, 0.55f),
                      Mat("Fluid_PumpHead", new Color(0.95f, 0.85f, 0.3f)));

            var col = root.AddComponent<BoxCollider>();
            col.size = Vector3.one;

            var pump = root.GetComponent<FluidPumpBlock>();
            pump.ambientWaterFluid = water;
        });

    /// <summary>
    /// Mutes or unmutes FishNet's incremental prefab postprocessor.
    ///
    /// Reflection because <c>Generator</c> is internal to FishNet.Runtime, but
    /// <c>IgnorePostProcess</c> is a public static field that exists precisely
    /// for this — batch work that would otherwise trip the generator once per
    /// written asset. If the field ever moves, this degrades to the old noisy
    /// behaviour rather than failing: a warning, not an exception.
    /// </summary>
    static void SetFishNetPostProcess(bool enabled)
    {
        FieldInfo field = FindIgnorePostProcessField();
        if (field == null)
        {
            if (!enabled)
                Debug.LogWarning("[FluidSystemSetup] Could not mute FishNet's prefab generator — " +
                                 "expect a few 'same assetPath hash of 0' errors while the prefabs " +
                                 "are written. They are cleared by the prefab refresh that follows.");
            return;
        }

        field.SetValue(null, !enabled);
    }

    static FieldInfo FindIgnorePostProcessField()
    {
        const string typeName = "FishNet.Editing.PrefabCollectionGenerator.Generator";

        System.Type type = System.Type.GetType($"{typeName}, FishNet.Runtime");

        if (type == null)
        {
            foreach (Assembly asm in System.AppDomain.CurrentDomain.GetAssemblies())
            {
                type = asm.GetType(typeName, throwOnError: false);
                if (type != null) break;
            }
        }

        return type?.GetField("IgnorePostProcess", BindingFlags.Public | BindingFlags.Static);
    }

    static GameObject BuildBlockPrefab(string name, System.Type blockType,
                                       System.Action<GameObject> build,
                                       System.Predicate<GameObject> upToDate = null)
    {
        string path = $"{PrefabDir}/{name}.prefab";

        // Already there, still carrying its block script, and still wired the way
        // this version expects: leave it alone. Idempotent should mean "does not
        // rewrite what is already right", not "writes the same bytes again and
        // makes the console shout about it".
        //
        // `upToDate` is how a prefab whose REQUIREMENTS changed gets rebuilt
        // anyway — without it, an old prefab keeps a stale layout forever and the
        // only clue is that something looks wrong in game.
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

        // Server-authoritative, matching the vehicle parts: physics runs on the
        // server and clients receive motion.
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

    // ══════════════════════════════════════════════════════════════════════════
    //  Assets
    // ══════════════════════════════════════════════════════════════════════════

    static FluidDefinition MakeFluid(string assetName, string display, string description,
                                     Color color, float opacity, float massPerUnit,
                                     bool isFuel, float energy)
    {
        string path = $"{FluidDir}/{assetName}.asset";
        var fluid = AssetDatabase.LoadAssetAtPath<FluidDefinition>(path);
        if (fluid == null)
        {
            fluid = ScriptableObject.CreateInstance<FluidDefinition>();
            AssetDatabase.CreateAsset(fluid, path);
        }

        fluid.fluidName = display;
        fluid.description = description;
        fluid.color = color;
        fluid.opacity = opacity;
        fluid.massPerUnit = massPerUnit;
        fluid.isFuel = isFuel;
        fluid.energyPerUnit = energy;
        EditorUtility.SetDirty(fluid);
        return fluid;
    }

    static void RegisterFluids(params FluidDefinition[] fluids)
    {
        var registry = AssetDatabase.LoadAssetAtPath<FluidRegistry>(FluidRegistryPath);
        if (registry == null)
        {
            registry = ScriptableObject.CreateInstance<FluidRegistry>();
            AssetDatabase.CreateAsset(registry, FluidRegistryPath);
        }

        foreach (var f in fluids)
            if (f != null && !registry.fluids.Contains(f)) registry.fluids.Add(f);

        EditorUtility.SetDirty(registry);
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

    static void RegisterItems(params ItemDefinition[] items)
    {
        var registry = AssetDatabase.LoadAssetAtPath<ItemRegistry>(ItemRegistryPath);
        if (registry == null)
        {
            Debug.LogWarning($"[FluidSystemSetup] No ItemRegistry at {ItemRegistryPath} — creating one.");
            registry = ScriptableObject.CreateInstance<ItemRegistry>();
            AssetDatabase.CreateAsset(registry, ItemRegistryPath);
        }

        foreach (var item in items)
            if (item != null && !registry.items.Contains(item)) registry.items.Add(item);

        EditorUtility.SetDirty(registry);
    }

    /// <summary>
    /// Makes the world's water and oil markers into real fluid sources.
    ///
    /// ResourceSpawner has always scattered Water.prefab and Oil.prefab around
    /// the map, but neither prefab ever actually had a WaterSource / OilDeposit
    /// component on it — the scripts existed and nothing used them. So the world
    /// was full of markers a pump could never draw from, which would have read
    /// as "the pump is broken" rather than "the deposit is not a deposit".
    ///
    /// This adds the missing component where it belongs and points every source
    /// in the project at its fluid. A source with a null fluid yields nothing,
    /// silently, so that second half matters as much as the first.
    /// </summary>
    static void EnsureWorldSources(FluidDefinition water, FluidDefinition oil)
    {
        AddSourceComponent<WaterSource>("Assets/Prefabs/World/Water.prefab");
        AddSourceComponent<OilDeposit>("Assets/Prefabs/World/Oil.prefab");

        // Whatever the spawner is actually pointed at, in case those prefabs
        // were renamed or moved.
        var spawner = Object.FindFirstObjectByType<ResourceSpawner>();
        if (spawner != null)
        {
            AddSourceComponent<WaterSource>(AssetDatabase.GetAssetPath(spawner.waterSourcePrefab));
            AddSourceComponent<OilDeposit>(AssetDatabase.GetAssetPath(spawner.oilDepositPrefab));
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        int assigned = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab"))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (go == null) continue;

            bool dirty = false;

            foreach (var src in go.GetComponentsInChildren<WaterSource>(true))
                if (src.fluid == null) { src.fluid = water; dirty = true; }

            foreach (var dep in go.GetComponentsInChildren<OilDeposit>(true))
                if (dep.fluid == null) { dep.fluid = oil; dirty = true; }

            if (!dirty) continue;
            EditorUtility.SetDirty(go);
            assigned++;
        }

        if (assigned > 0)
            Debug.Log($"[FluidSystemSetup] Assigned fluids to {assigned} world-source prefab(s).");
    }

    /// <summary>Adds <typeparamref name="T"/> to a prefab's root if it isn't already somewhere on it.</summary>
    static void AddSourceComponent<T>(string prefabPath) where T : Component
    {
        if (string.IsNullOrEmpty(prefabPath)) return;

        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (asset == null) return;
        if (asset.GetComponentInChildren<T>(true) != null) return;

        using (var scope = new PrefabUtility.EditPrefabContentsScope(prefabPath))
            scope.prefabContentsRoot.AddComponent<T>();

        Debug.Log($"[FluidSystemSetup] Added {typeof(T).Name} to {prefabPath}.");
    }

    /// <summary>
    /// Deletes the Fuel Container prefab and item and unregisters it. Without
    /// this the prefab keeps a reference to a script that no longer exists,
    /// which shows up as a "missing MonoBehaviour" every time the project loads.
    /// </summary>
    static void RetireFuelContainer()
    {
        var registry = AssetDatabase.LoadAssetAtPath<ItemRegistry>(ItemRegistryPath);
        var oldItem = AssetDatabase.LoadAssetAtPath<ItemDefinition>(OldFuelItem);

        if (registry != null && oldItem != null && registry.items.Remove(oldItem))
            EditorUtility.SetDirty(registry);

        if (oldItem != null)
        {
            AssetDatabase.DeleteAsset(OldFuelItem);
            Debug.Log("[FluidSystemSetup] Removed retired item: Item_FuelContainer.");
        }

        if (AssetDatabase.LoadAssetAtPath<GameObject>(OldFuelPrefab) != null)
        {
            AssetDatabase.DeleteAsset(OldFuelPrefab);
            Debug.Log("[FluidSystemSetup] Removed retired prefab: FuelContainer.");
        }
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
        EnsureFolder("Assets/Prefabs", "Fluid");
        EnsureFolder("Assets/Materials", "Fluid");
        EnsureFolder("Assets/ScriptableObjects/Data", "Fluids");
        EnsureFolder("Assets/ScriptableObjects/Data/Items", "Fluid");
        EnsureFolder("Assets", "Resources");
    }

    static void EnsureFolder(string parent, string child)
    {
        if (!AssetDatabase.IsValidFolder(parent))
        {
            string grand = Path.GetDirectoryName(parent).Replace('\\', '/');
            string leaf = Path.GetFileName(parent);
            if (!string.IsNullOrEmpty(grand) && !AssetDatabase.IsValidFolder(parent))
                AssetDatabase.CreateFolder(grand, leaf);
        }
        if (!AssetDatabase.IsValidFolder($"{parent}/{child}"))
            AssetDatabase.CreateFolder(parent, child);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Scene wiring
    // ══════════════════════════════════════════════════════════════════════════

    static void WireScene(FluidDefinition debugFill)
    {
        if (Object.FindFirstObjectByType<VehicleManager>() == null)
        {
            if (!File.Exists(ScenePath))
            {
                Debug.LogWarning("[FluidSystemSetup] GameWorld scene not found — add FluidManager " +
                                 "to the same object as VehicleManager manually.");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene(ScenePath);
        }

        VehicleManager vm = Object.FindFirstObjectByType<VehicleManager>();
        if (vm == null)
        {
            Debug.LogWarning("[FluidSystemSetup] No VehicleManager in the scene — run " +
                             "FarmOS ▸ Vehicles ▸ Setup Vehicle System first.");
            return;
        }

        var fm = vm.GetComponent<FluidManager>();
        if (fm == null) fm = vm.gameObject.AddComponent<FluidManager>();
        fm.debugFillFluid = debugFill;

        EditorUtility.SetDirty(fm);
        EditorSceneManager.MarkSceneDirty(vm.gameObject.scene);
        EditorSceneManager.SaveScene(vm.gameObject.scene);
    }
}
