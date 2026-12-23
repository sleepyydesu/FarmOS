// Assets/Editor/VehicleUpgradeSetup.cs
//
// FarmOS ▸ Vehicles ▸ Setup Switches, Fuel and Part Models   (safe to run again)
//
//   • Engine and Suspension prefabs get their Blender models (F:\Blender\FarmOS\Vehicle.blend,
//     exported to Resources/FarmArt/Engine.fbx and Suspension.fbx). Edited in place,
//     so their network ids and every placed copy stay valid.
//   • Switch and Button blocks (ControlBlock) and their items.
//   • Fuel Canister item (20 L of Diesel).
//   • Glowing materials for the cyan strips and the control lamps.
//   • Resources/UI/PartSettingsPanel.prefab and Resources/UI/SeatControls.prefab,
//     if they don't exist yet (FarmOS ▸ UI ▸ … rebuilds them).
using System.IO;
using System.Reflection;
using FishNet.Component.Transforming;
using FishNet.Object;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

public static class VehicleUpgradeSetup
{
    const string Art        = "Assets/Resources/FarmArt/";
    const string PrefabDir  = "Assets/Prefabs/Vehicle";
    const string ItemDir    = "Assets/ScriptableObjects/Data/Items/Vehicle";
    const string MatDir     = "Assets/Materials/Vehicle";
    const string PanelPath  = "Assets/Resources/UI/PartSettingsPanel.prefab";
    const string BarPath    = "Assets/Resources/UI/SeatControls.prefab";

    [MenuItem("FarmOS/Vehicles/Setup Switches, Fuel and Part Models")]
    public static void Setup()
    {
        Directory.CreateDirectory(MatDir);
        AssetDatabase.Refresh();

        Material glow = Emissive($"{MatDir}/Vehicle_Glow.mat", new Color(0.25f, 0.85f, 1f), 2.5f);
        Material lamp = Emissive($"{MatDir}/Control_Lamp.mat", Color.white, 1f);
        foreach (string m in new[] { "Engine", "Suspension" }) Remap(Art + m + ".fbx", "Vehicle_Glow", glow);
        foreach (string m in new[] { "ControlSwitch", "ControlButton" }) Remap(Art + m + ".fbx", "Ctl_Lamp", lamp);

        GameObject sw, bt;
        SetFishNetPostProcess(false);
        try
        {
            EnginePrefab();
            SuspensionPrefab();
            sw = ControlPrefab("Switch", "ControlSwitch", false);
            bt = ControlPrefab("Button", "ControlButton", true);
        }
        finally { SetFishNetPostProcess(true); }

        ItemDefinition swItem = Item("Item_Switch", "Switch",
            "Wire it to an Engine with the Connector: the engine only runs while the switch is on. Wire it to a Driver Seat too and it gets a number key in the seat's bar. F flips it by hand.",
            ItemCategory.Block, 50, 2f, null);
        swItem.blockPrefab = sw; swItem.blockWeight = 2f; swItem.blockDurability = 60;
        ItemDefinition btItem = Item("Item_Button", "Button",
            "Like a Switch, but only on while it's held down: its key in the seat's bar, or F by hand.",
            ItemCategory.Block, 50, 2f, null);
        btItem.blockPrefab = bt; btItem.blockWeight = 2f; btItem.blockDurability = 60;
        ItemDefinition can = Item("Item_FuelCanister", "Fuel Canister",
            "20 L of Diesel. Click a Fluid Tank (any block of it) or an Engine to pour it in. A tank holds one fluid at a time, so it must be empty or already hold diesel.",
            ItemCategory.Tool, 10, 4f, Art + "FuelCanister_Held.fbx");
        can.toolBehaviour = ToolBehaviour.FuelCanister;
        can.containsFluid = AssetDatabase.LoadAssetAtPath<FluidDefinition>("Assets/ScriptableObjects/Data/Fluids/Fluid_Diesel.asset");
        can.fluidAmount = 20f;

        foreach ((string path, ItemDefinition item) in new[] { ($"{PrefabDir}/Switch.prefab", swItem), ($"{PrefabDir}/Button.prefab", btItem) })
            using (var e = new PrefabUtility.EditPrefabContentsScope(path))
                e.prefabContentsRoot.GetComponent<ControlBlock>().definition = item;

        var registry = AssetDatabase.LoadAssetAtPath<ItemRegistry>("Assets/Resources/ItemRegistry.asset");
        foreach (ItemDefinition i in new[] { swItem, btItem, can })
        {
            EditorUtility.SetDirty(i);
            if (!registry.items.Contains(i)) registry.items.Add(i);
        }
        EditorUtility.SetDirty(registry);

        // New models: new icons for the two remodelled parts.
        foreach (string n in new[] { "Item_Engine", "Item_Suspension" })
        {
            var it = AssetDatabase.LoadAssetAtPath<ItemDefinition>($"{ItemDir}/{n}.asset");
            if (it == null) continue;
            it.icon = null;
            EditorUtility.SetDirty(it);
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        if (!EditorApplication.ExecuteMenuItem("Tools/Fish-Networking/Utility/Refresh Default Prefabs"))
            Debug.LogWarning("[VehicleUpgrade] Run Tools ▸ Fish-Networking ▸ Utility ▸ Refresh Default Prefabs manually.");

        if (AssetDatabase.LoadAssetAtPath<GameObject>(PanelPath) == null) GameUIBuilder.BuildPartSettings();
        if (AssetDatabase.LoadAssetAtPath<GameObject>(BarPath) == null) GameUIBuilder.BuildSeatBar();

        try { ItemIconGenerator.GenerateMissing(); }
        catch (System.Exception ex) { Debug.LogWarning("[VehicleUpgrade] Icon generation failed: " + ex.Message); }
        AssetDatabase.SaveAssets();
        Debug.Log("[VehicleUpgrade] Done.");
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Prefabs
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>Puts Resources/FarmArt/&lt;art&gt;.fbx under the root as "Model" (replacing one). Null if the model is missing.</summary>
    public static Transform AddModel(GameObject root, string art)
    {
        var src = AssetDatabase.LoadAssetAtPath<GameObject>($"{Art}{art}.fbx");
        if (src == null) return null;
        Transform old = root.transform.Find("Model");
        if (old != null) Object.DestroyImmediate(old.gameObject, true);

        GameObject m = Object.Instantiate(src, root.transform);
        m.name = "Model";
        m.transform.localPosition = Vector3.zero;
        m.transform.localRotation = Quaternion.identity;
        foreach (Collider c in m.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
        foreach (Transform t in m.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = root.layer;
        return m.transform;
    }

    static void RemoveChildren(GameObject root, params string[] names)
    {
        foreach (string n in names)
        {
            Transform t = root.transform.Find(n);
            if (t != null) Object.DestroyImmediate(t.gameObject, true);
        }
    }

    static void EnginePrefab()
    {
        string path = $"{PrefabDir}/Engine.prefab";
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            RemoveChildren(root, "Body", "Exhaust");
            AddModel(root, "Engine");
            PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    static void SuspensionPrefab()
    {
        string path = $"{PrefabDir}/Suspension.prefab";
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            RemoveChildren(root, "Barrel", "Piston");
            Transform model = AddModel(root, "Suspension");
            if (model != null) root.GetComponent<SuspensionBlock>().piston = model.Find("Piston");
            PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    static GameObject ControlPrefab(string name, string art, bool momentary)
    {
        string path = $"{PrefabDir}/{name}.prefab";
        bool exists = AssetDatabase.LoadAssetAtPath<GameObject>(path) != null;
        GameObject root = exists ? PrefabUtility.LoadPrefabContents(path) : new GameObject(name);
        try
        {
            root.layer = LayerMask.NameToLayer("Block");
            Ensure<NetworkObject>(root);
            var nt = Ensure<NetworkTransform>(root);
            var so = new SerializedObject(nt);
            SerializedProperty p = so.FindProperty("_clientAuthoritative");
            if (p != null) { p.boolValue = false; so.ApplyModifiedPropertiesWithoutUndo(); }

            ControlBlock c = Ensure<ControlBlock>(root);
            c.momentary = momentary;
            Transform model = AddModel(root, art);
            if (model != null)
            {
                c.lever = model.Find("Lever");
                c.cap = model.Find("Cap");
                Transform l = model.Find("Lamp") ?? c.cap;
                c.lamp = l != null ? l.GetComponent<Renderer>() : null;
            }

            // The plate and what sticks out of it. Solid, like any part.
            BoxCollider box = Ensure<BoxCollider>(root);
            box.isTrigger = false;
            box.center = new Vector3(0f, momentary ? -0.37f : -0.3f, 0f);
            box.size = new Vector3(0.52f, momentary ? 0.26f : 0.4f, 0.52f);
            return PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally
        {
            if (exists) PrefabUtility.UnloadPrefabContents(root);
            else Object.DestroyImmediate(root);
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  UI
    // ══════════════════════════════════════════════════════════════════════════

    // ══════════════════════════════════════════════════════════════════════════
    //  Helpers
    // ══════════════════════════════════════════════════════════════════════════

    static ItemDefinition Item(string asset, string name, string desc, ItemCategory cat, int stack, float weight, string held)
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
        item.maxStack = stack;
        item.weight = weight;
        item.heldPrefab = held != null ? AssetDatabase.LoadAssetAtPath<GameObject>(held) : null;
        EditorUtility.SetDirty(item);
        return item;
    }

    static T Ensure<T>(GameObject g) where T : Component
    {
        T c = g.GetComponent<T>();
        return c != null ? c : g.AddComponent<T>();
    }

    static Material Emissive(string path, Color c, float strength)
    {
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(m, path);
        }
        m.SetColor("_BaseColor", c);
        m.EnableKeyword("_EMISSION");
        m.SetColor("_EmissionColor", c * strength);
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        EditorUtility.SetDirty(m);
        return m;
    }

    static void Remap(string modelPath, string source, Material to)
    {
        var imp = AssetImporter.GetAtPath(modelPath) as ModelImporter;
        if (imp == null) { Debug.LogError("[VehicleUpgrade] Missing model " + modelPath); return; }
        imp.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), source), to);
        imp.SaveAndReimport();
    }

    static void SetFishNetPostProcess(bool enabled)
    {
        foreach (Assembly asm in System.AppDomain.CurrentDomain.GetAssemblies())
        {
            System.Type t = asm.GetType("FishNet.Editing.PrefabCollectionGenerator.Generator", false);
            if (t == null) continue;
            t.GetField("IgnorePostProcess", BindingFlags.Public | BindingFlags.Static)?.SetValue(null, !enabled);
            return;
        }
    }
}
