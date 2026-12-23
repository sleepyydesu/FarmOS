// Assets/Editor/PowerSystemSetup.cs
//
// FarmOS ▸ Power ▸ Setup Power System   (safe to run again)
//
//   • Prefabs in Assets/Prefabs/Power: SolarPanel, WindTurbine, DieselGenerator,
//     BatteryBox, LaptopCharger, DroppedItem; Assets/Prefabs/Vehicle/ElectricEngine.
//     Models: Resources/FarmArt (F:\Blender\FarmOS\Power.blend, power_models.py).
//     Existing prefabs are edited in place, so network ids stay valid.
//   • Their items, plus Charged Cell and Empty Cell, in the ItemRegistry.
//   • The slots button on Resources/UI/PartSettingsPanel.prefab, and
//     Resources/UI/BatteryPanel.prefab if it doesn't exist yet.
//   • PowerManager next to VehicleManager in GameWorld.
using System.IO;
using System.Reflection;
using FishNet.Component.Transforming;
using FishNet.Object;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

public static class PowerSystemSetup
{
    const string Art = "Assets/Resources/FarmArt/";
    const string PrefabDir = "Assets/Prefabs/Power";
    const string EnginePath = "Assets/Prefabs/Vehicle/ElectricEngine.prefab";
    const string ItemDir = "Assets/ScriptableObjects/Data/Items/Power";
    const string MatDir = "Assets/Materials/Power";
    const string PanelPath = "Assets/Resources/UI/PartSettingsPanel.prefab";
    const string BatteryPanelPath = "Assets/Resources/UI/BatteryPanel.prefab";
    const string ScenePath = "Assets/Scenes/GameWorld.unity";

    static readonly string[] Models =
    {
        "SolarPanel", "WindTurbine", "DieselGenerator", "BatteryBox", "LaptopCharger",
        "ElectricEngine", "BatteryCharged_Held", "BatteryEmpty_Held",
    };

    [MenuItem("FarmOS/Power/Setup Power System")]
    public static void Setup()
    {
        foreach (string d in new[] { PrefabDir, ItemDir, MatDir }) Directory.CreateDirectory(d);
        AssetDatabase.Refresh();

        Material lamp = Emissive($"{MatDir}/Power_Lamp.mat", Color.white, 1f);
        Material charge = Emissive($"{MatDir}/Power_Charge.mat", new Color(0.3f, 1f, 0.35f), 1.6f);
        foreach (string m in Models)
        {
            Remap(Art + m + ".fbx", "Pow_Lamp", lamp);
            Remap(Art + m + ".fbx", "Pow_Charge", charge);
        }

        GameObject solar, wind, gen, box, charger, engine, dropped;
        SetFishNetPostProcess(false);
        try
        {
            solar = Block<SolarPanelBlock>($"{PrefabDir}/SolarPanel.prefab", "SolarPanel");
            wind = Block<WindTurbineBlock>($"{PrefabDir}/WindTurbine.prefab", "WindTurbine");
            gen = Block<DieselGeneratorBlock>($"{PrefabDir}/DieselGenerator.prefab", "DieselGenerator");
            box = Block<BatteryBlock>($"{PrefabDir}/BatteryBox.prefab", "BatteryBox");
            charger = Block<LaptopChargerBlock>($"{PrefabDir}/LaptopCharger.prefab", "LaptopCharger");
            engine = Block<ElectricEngineBlock>(EnginePath, "ElectricEngine", e =>
            {
                e.fuelPerSecond = 20f;   // watts at full throttle: a minute a cell
                e.internalFuel = 0f;
            });
            dropped = Dropped();
        }
        finally { SetFishNetPostProcess(true); }

        var items = new[]
        {
            BlockItem("Item_SolarPanel", "Solar Panel", solar, 12f,
                "Free power from sunrise to sunset: up to 20 W at noon, nothing at night. Wire it to a Battery with the Connector."),
            BlockItem("Item_WindTurbine", "Wind Turbine", wind, 14f,
                "Free power day and night, up to 16 W, but the wind comes and goes. Wire it to a Battery with the Connector."),
            BlockItem("Item_DieselGenerator", "Diesel Generator", gen, 40f,
                "60 W at any hour, for diesel. Pour a Fuel Canister in or wire a Fluid Tank to it, and wire it to a Battery. F switches it on and off."),
            BlockItem("Item_BatteryBox", "Battery", box, 25f,
                "Wire power sources and machines to it. The machines go first; everything they leave over charges the cells inside, up to 100. F opens it. Take charged cells out to carry power anywhere."),
            BlockItem("Item_LaptopCharger", "Laptop Charger", charger, 8f,
                "Stand within 5 m and your laptop charges, as long as this has power. Uses 10 W per laptop."),
            BlockItem("Item_ElectricEngine", "Electric Engine", engine, 25f,
                "Like the diesel engine, but it runs on Charged Cells: put up to 20 in (F, then Cells), or wire it to a Battery in the same build."),
            Item(CellStore.ChargedId, "Charged Cell", "BatteryCharged_Held",
                "A cell full of power. Use it in an Electric Engine or a Battery; it comes back as an Empty Cell."),
            Item(CellStore.EmptyId, "Empty Cell", "BatteryEmpty_Held",
                "A flat cell. Put it in a Battery that is wired to a power source and it charges."),
        };

        foreach (ItemDefinition i in items)
        {
            if (i.blockPrefab == null) continue;
            using var e = new PrefabUtility.EditPrefabContentsScope(AssetDatabase.GetAssetPath(i.blockPrefab));
            e.prefabContentsRoot.GetComponent<BaseBlock>().definition = i;
        }

        var registry = AssetDatabase.LoadAssetAtPath<ItemRegistry>("Assets/Resources/ItemRegistry.asset");
        foreach (ItemDefinition i in items)
        {
            EditorUtility.SetDirty(i);
            if (!registry.items.Contains(i)) registry.items.Add(i);
        }
        EditorUtility.SetDirty(registry);

        PanelButton();
        if (AssetDatabase.LoadAssetAtPath<GameObject>(BatteryPanelPath) == null) BuildBatteryPanel();

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        if (!EditorApplication.ExecuteMenuItem("Tools/Fish-Networking/Utility/Refresh Default Prefabs"))
            Debug.LogWarning("[PowerSetup] Run Tools ▸ Fish-Networking ▸ Utility ▸ Refresh Default Prefabs manually.");

        WireScene(dropped.GetComponent<DroppedItem>());

        try { ItemIconGenerator.GenerateMissing(); }
        catch (System.Exception ex) { Debug.LogWarning("[PowerSetup] Icon generation failed: " + ex.Message); }
        AssetDatabase.SaveAssets();
        Debug.Log("[PowerSetup] Done.");
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Prefabs
    // ══════════════════════════════════════════════════════════════════════════

    static GameObject Block<T>(string path, string art, System.Action<T> firstTime = null) where T : BaseBlock
    {
        bool exists = AssetDatabase.LoadAssetAtPath<GameObject>(path) != null;
        GameObject root = exists ? PrefabUtility.LoadPrefabContents(path) : new GameObject(art);
        try
        {
            root.layer = LayerMask.NameToLayer("Block");
            Ensure<NetworkObject>(root);
            ServerMoves(Ensure<NetworkTransform>(root));

            bool had = root.GetComponent<T>() != null;
            T block = Ensure<T>(root);
            if (!had) firstTime?.Invoke(block);

            VehicleUpgradeSetup.AddModel(root, art);
            BoxCollider box = Ensure<BoxCollider>(root);
            box.center = Vector3.zero;
            box.size = Vector3.one;
            return PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally
        {
            if (exists) PrefabUtility.UnloadPrefabContents(root);
            else Object.DestroyImmediate(root);
        }
    }

    static GameObject Dropped()
    {
        string path = $"{PrefabDir}/DroppedItem.prefab";
        bool exists = AssetDatabase.LoadAssetAtPath<GameObject>(path) != null;
        GameObject root = exists ? PrefabUtility.LoadPrefabContents(path) : new GameObject("DroppedItem");
        try
        {
            // Never in the way of aiming or building.
            root.layer = LayerMask.NameToLayer("Ignore Raycast");
            Ensure<NetworkObject>(root);
            ServerMoves(Ensure<NetworkTransform>(root));
            Ensure<DroppedItem>(root);
            BoxCollider box = Ensure<BoxCollider>(root);
            box.size = new Vector3(0.24f, 0.34f, 0.24f);
            Rigidbody rb = Ensure<Rigidbody>(root);
            rb.mass = 2f;
            rb.constraints = RigidbodyConstraints.FreezeRotation;
            rb.linearDamping = 0.5f;
            return PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally
        {
            if (exists) PrefabUtility.UnloadPrefabContents(root);
            else Object.DestroyImmediate(root);
        }
    }

    static void ServerMoves(NetworkTransform nt)
    {
        var so = new SerializedObject(nt);
        SerializedProperty p = so.FindProperty("_clientAuthoritative");
        if (p != null) { p.boolValue = false; so.ApplyModifiedPropertiesWithoutUndo(); }
    }

    // ── The engine window's Batteries button ──────────────────────────────────

    static void PanelButton()
    {
        GameObject root = PrefabUtility.LoadPrefabContents(PanelPath);
        try
        {
            var panel = root.GetComponent<PartSettingsPanel>();
            Transform name = panel.fuelBox != null ? panel.fuelBox.transform.Find("Name") : null;
            if (name != null) panel.fuelName = name.GetComponent<Text>();

            if (panel.batteriesButton == null)
            {
                var b = new GameObject("Batteries", typeof(RectTransform), typeof(Image), typeof(Button));
                var rt = (RectTransform)b.transform;
                rt.SetParent(root.transform, false);
                rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
                rt.anchoredPosition = new Vector2(-125f, -181f);
                rt.sizeDelta = new Vector2(130f, 28f);
                Image img = b.GetComponent<Image>();
                img.sprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Art/UI/Shell/Rounded10.png");
                img.type = Image.Type.Sliced;
                img.color = new Color(0.98f, 0.78f, 0.25f);

                var t = new GameObject("Text", typeof(RectTransform), typeof(Text));
                var tr = (RectTransform)t.transform;
                tr.SetParent(rt, false);
                tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one; tr.offsetMin = tr.offsetMax = Vector2.zero;
                Text text = t.GetComponent<Text>();
                text.font = panel.title.font;
                text.text = "CELLS";
                text.fontSize = 16;
                text.fontStyle = FontStyle.Bold;
                text.alignment = TextAnchor.MiddleCenter;
                text.color = new Color(0.10f, 0.10f, 0.11f);
                text.raycastTarget = false;
                panel.batteriesButton = b.GetComponent<Button>();
            }
            PrefabUtility.SaveAsPrefabAsset(root, PanelPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    // ── The battery window's insides ──────────────────────────────────────────

    [MenuItem("FarmOS/UI/Build Battery Panel")]
    public static void BuildBatteryPanel()
    {
        // Sizes match ContainerUI: slots 74 x 74, content 812 wide and 300 high.
        const float W = 812f, H = 300f, Slot = 74f, BoxH = 14f, BoxGap = 4f, BarW = 84f, Step = 112f, FirstBar = 252f;
        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        Sprite round = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Art/UI/Shell/Rounded6.png");
        Color dim = new(0.60f, 0.63f, 0.65f), well = new(0.05f, 0.05f, 0.055f, 1f);

        // Everything is placed from the bottom left corner; positions are centres.
        RectTransform Rect(Transform parent, string name, float x, float y, float w, float h)
        {
            var r = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            r.SetParent(parent, false);
            r.anchorMin = r.anchorMax = Vector2.zero;
            r.pivot = new Vector2(0.5f, 0.5f);
            r.sizeDelta = new Vector2(w, h);
            r.anchoredPosition = new Vector2(x, y);
            return r;
        }
        Image Img(Transform parent, string name, float x, float y, float w, float h, Color c)
        {
            Image i = Rect(parent, name, x, y, w, h).gameObject.AddComponent<Image>();
            i.sprite = round; i.type = Image.Type.Sliced; i.color = c; i.raycastTarget = false;
            return i;
        }
        Text Label(Transform parent, string name, string text, int size, float x, float y, float w, Color c)
        {
            Text t = Rect(parent, name, x, y, w, 20f).gameObject.AddComponent<Text>();
            t.font = font; t.text = text; t.fontSize = size; t.fontStyle = FontStyle.Bold; t.color = c;
            t.alignment = TextAnchor.MiddleCenter; t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Overflow; t.verticalOverflow = VerticalWrapMode.Overflow;
            return t;
        }

        var root = new GameObject("BatteryPanel", typeof(RectTransform));
        var rt = (RectTransform)root.transform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
        rt.sizeDelta = new Vector2(W, H);
        var panel = root.AddComponent<BatteryPanel>();

        // Left: the empties.
        const float slotY = Slot * 0.5f + 4f;
        Label(root.transform, "Empty Title", "EMPTY CELLS", 12, Slot * 0.5f + 14f, slotY + 74f, 110f, dim);
        panel.emptyCount = Label(root.transform, "Empty Count", "0 / 100", 14, Slot * 0.5f + 14f, slotY + 53f, 110f, Color.white);
        panel.emptyHolder = Rect(root.transform, "Empty Slot", Slot * 0.5f + 14f, slotY, Slot, Slot);
        Label(root.transform, "Arrow", "►", 22, 160f, slotY, 40f, dim);

        // Five bars of ten boxes, each over its slot.
        int columns = BatteryBlock.Columns, n = BatteryPanel.BoxesPerColumn;
        panel.chargedHolders = new RectTransform[columns];
        panel.percents = new Text[columns];
        panel.boxes = new Image[columns * n];
        float barH = n * BoxH + (n - 1) * BoxGap + 12f, barY = slotY + Slot * 0.5f + 8f + barH * 0.5f;
        for (int c = 0; c < columns; c++)
        {
            float x = FirstBar + c * Step;
            Image bar = Img(root.transform, "Bar " + (c + 1), x, barY, BarW, barH, well);
            for (int b = 0; b < n; b++)
                panel.boxes[c * n + b] = Img(bar.transform, "Box " + (b + 1), BarW * 0.5f, 6f + BoxH * 0.5f + b * (BoxH + BoxGap), BarW - 12f, BoxH, panel.off);
            panel.percents[c] = Label(root.transform, "Percent " + (c + 1), "0%", 13, x, barY + barH * 0.5f + 12f, BarW, Color.white);
            panel.chargedHolders[c] = Rect(root.transform, "Charged Slot " + (c + 1), x, slotY, Slot, Slot);
        }

        PrefabUtility.SaveAsPrefabAsset(root, BatteryPanelPath);
        Object.DestroyImmediate(root);
        Debug.Log("[PowerSetup] Built " + BatteryPanelPath);
    }

    // ── Items ─────────────────────────────────────────────────────────────────

    static ItemDefinition Asset(string asset)
    {
        string path = $"{ItemDir}/{asset}.asset";
        var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(path);
        if (item != null) return item;
        item = ScriptableObject.CreateInstance<ItemDefinition>();
        AssetDatabase.CreateAsset(item, path);
        return item;
    }

    static ItemDefinition BlockItem(string asset, string name, GameObject prefab, float weight, string desc)
    {
        ItemDefinition i = Asset(asset);
        i.itemName = name;
        i.description = desc;
        i.category = ItemCategory.Block;
        i.blockPrefab = prefab;
        i.blockWeight = weight;
        i.blockDurability = 100;
        i.maxStack = 50;
        return i;
    }

    static ItemDefinition Item(string asset, string name, string held, string desc)
    {
        ItemDefinition i = Asset(asset);
        i.itemName = name;
        i.description = desc;
        i.category = ItemCategory.Resource;
        i.maxStack = 20;
        i.weight = 2f;
        i.heldPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{Art}{held}.fbx");
        return i;
    }

    // ── Scene ─────────────────────────────────────────────────────────────────

    static void WireScene(DroppedItem dropped)
    {
        // Additive when it isn't open, so whatever scene is being edited stays open.
        UnityEngine.SceneManagement.Scene opened = default;
        if (Object.FindFirstObjectByType<VehicleManager>() == null)
            opened = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);

        VehicleManager vm = Object.FindFirstObjectByType<VehicleManager>();
        if (vm == null) { Debug.LogError("[PowerSetup] GameWorld has no VehicleManager."); return; }

        PowerManager pm = Ensure<PowerManager>(vm.gameObject);
        pm.droppedItemPrefab = dropped;
        EditorUtility.SetDirty(pm);
        EditorSceneManager.MarkSceneDirty(vm.gameObject.scene);
        EditorSceneManager.SaveScene(vm.gameObject.scene);
        if (opened.IsValid()) EditorSceneManager.CloseScene(opened, true);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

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
        if (imp == null) { Debug.LogError("[PowerSetup] Missing model " + modelPath); return; }
        var id = new AssetImporter.SourceAssetIdentifier(typeof(Material), source);
        if (imp.GetExternalObjectMap().TryGetValue(id, out Object was) && was == to) return;
        imp.AddRemap(id, to);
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
