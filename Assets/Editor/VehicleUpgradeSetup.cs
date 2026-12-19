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

        if (AssetDatabase.LoadAssetAtPath<GameObject>(PanelPath) == null) BuildPanel();
        if (AssetDatabase.LoadAssetAtPath<GameObject>(BarPath) == null) BuildSeatBar();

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

    static Font font;
    static Sprite Rounded(int r) => AssetDatabase.LoadAssetAtPath<Sprite>($"Assets/Art/UI/Shell/Rounded{r}.png");
    static readonly Color Gold = new(0.98f, 0.78f, 0.25f);
    static readonly Color Panel = new(0.16f, 0.16f, 0.17f, 0.97f);

    [MenuItem("FarmOS/UI/Build Part Settings Panel")]
    public static void BuildPanel()
    {
        font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        Vector2 mid = new(0.5f, 0.5f), top = new(0.5f, 1f);

        var root = new GameObject("PartSettingsPanel", typeof(RectTransform));
        var rt = (RectTransform)root.transform;
        rt.anchorMin = rt.anchorMax = rt.pivot = mid;
        rt.sizeDelta = new Vector2(520f, 560f);
        var panel = root.AddComponent<PartSettingsPanel>();
        panel.group = root.AddComponent<CanvasGroup>();

        Image bg = root.AddComponent<Image>();
        bg.sprite = Rounded(14); bg.type = Image.Type.Sliced; bg.pixelsPerUnitMultiplier = 0.45f; bg.color = Panel;
        root.AddComponent<Mask>().showMaskGraphic = true;

        var stripes = Rect(root.transform, "Stripes", top, top, Vector2.zero, new Vector2(520f, 150f)).gameObject.AddComponent<RawImage>();
        stripes.texture = StripeTexture();
        stripes.uvRect = new Rect(0f, 0f, 520f / 24f, 150f / 24f);
        stripes.color = new Color(1f, 1f, 1f, 0.07f);
        stripes.raycastTarget = false;

        panel.title = Label(root.transform, "Title", "E N G I N E", 40, top, new Vector2(0f, -62f), new Vector2(500f, 54f), Color.white, TextAnchor.MiddleCenter);
        panel.level = Label(root.transform, "Level", "LEVEL 3", 24, top, new Vector2(0f, -106f), new Vector2(400f, 34f), Gold, TextAnchor.MiddleCenter);

        panel.icon = Img(root.transform, "Icon", mid, new Vector2(-125f, 40f), new Vector2(170f, 170f), Color.white, null);
        panel.icon.preserveAspect = true;

        // Fuel: a slot-like box under the icon with a level bar.
        Image fuel = Img(root.transform, "Fuel", mid, new Vector2(-125f, -110f), new Vector2(120f, 104f), new Color(0.10f, 0.10f, 0.11f, 0.9f), Rounded(10));
        panel.fuelBox = fuel.gameObject;
        Image well = Img(fuel.transform, "Bar", new Vector2(0f, 0.5f), new Vector2(26f, 0f), new Vector2(20f, 78f), new Color(0.04f, 0.04f, 0.05f), Rounded(6));
        RectTransform fill = Img(well.transform, "Fill", mid, Vector2.zero, Vector2.zero, new Color(0.95f, 0.55f, 0.08f), Rounded(6)).rectTransform;
        fill.anchorMin = Vector2.zero; fill.anchorMax = new Vector2(1f, 0.7f); fill.offsetMin = new Vector2(3f, 3f); fill.offsetMax = new Vector2(-3f, -3f);
        panel.fuelFill = fill;
        Label(fuel.transform, "Name", "FUEL", 14, mid, new Vector2(18f, 16f), new Vector2(70f, 22f), new Color(0.7f, 0.7f, 0.72f), TextAnchor.MiddleCenter);
        panel.fuelText = Label(fuel.transform, "Value", "70%", 22, mid, new Vector2(18f, -10f), new Vector2(70f, 30f), Color.white, TextAnchor.MiddleCenter);

        // The slider: dark track, orange fill, gold handle.
        var sl = Rect(root.transform, "Slider", mid, mid, new Vector2(45f, -10f), new Vector2(54f, 290f));
        Image track = sl.gameObject.AddComponent<Image>();
        track.sprite = Rounded(10); track.type = Image.Type.Sliced; track.color = new Color(0.07f, 0.07f, 0.08f);
        Slider slider = sl.gameObject.AddComponent<Slider>();
        slider.direction = Slider.Direction.BottomToTop;
        slider.transition = Selectable.Transition.None;
        var fillArea = Rect(sl, "Fill Area", mid, mid, Vector2.zero, Vector2.zero);
        fillArea.anchorMin = Vector2.zero; fillArea.anchorMax = Vector2.one; fillArea.offsetMin = new Vector2(5f, 5f); fillArea.offsetMax = new Vector2(-5f, -5f);
        Image sfill = Img(fillArea, "Fill", mid, Vector2.zero, Vector2.zero, new Color(0.95f, 0.55f, 0.08f), Rounded(6));
        sfill.rectTransform.sizeDelta = Vector2.zero;
        var handleArea = Rect(sl, "Handle Slide Area", mid, mid, Vector2.zero, Vector2.zero);
        handleArea.anchorMin = Vector2.zero; handleArea.anchorMax = Vector2.one; handleArea.offsetMin = new Vector2(0f, 18f); handleArea.offsetMax = new Vector2(0f, -18f);
        Image handle = Img(handleArea, "Handle", mid, Vector2.zero, new Vector2(10f, 34f), Gold, Rounded(6));
        handle.rectTransform.sizeDelta = new Vector2(12f, 34f);
        Image notch = Img(handle.transform, "Pointer", new Vector2(1f, 0.5f), new Vector2(4f, 0f), new Vector2(10f, 10f), Gold, null);
        notch.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
        panel.slider = slider;
        slider.fillRect = sfill.rectTransform;
        slider.handleRect = handle.rectTransform;
        slider.targetGraphic = handle;
        slider.minValue = 0; slider.maxValue = 5; slider.wholeNumbers = true; slider.value = 3;

        // Level marks: a pool of 11, laid out by the panel for the part it shows.
        var ticks = Rect(root.transform, "Ticks", mid, mid, new Vector2(140f, -10f), new Vector2(110f, 254f));
        panel.tickArea = ticks;
        panel.tickLabels = new Text[11];
        panel.tickLines = new RectTransform[11];
        for (int i = 0; i < 11; i++)
        {
            RectTransform line = Img(ticks, "Line" + i, new Vector2(0f, 0.5f), new Vector2(-26f, 0f), new Vector2(22f, 2f), new Color(1f, 1f, 1f, 0.22f), null).rectTransform;
            line.pivot = new Vector2(0f, 0.5f);
            panel.tickLines[i] = line;
            Text t = Label(ticks, "Label" + i, i.ToString(), 17, new Vector2(0f, 0.5f), new Vector2(26f, 0f), new Vector2(60f, 22f), new Color(0.92f, 0.92f, 0.92f), TextAnchor.MiddleLeft);
            t.rectTransform.pivot = new Vector2(0f, 0.5f);
            panel.tickLabels[i] = t;
        }

        panel.hint = Label(root.transform, "Hint", "Drag to adjust engine power", 21, new Vector2(0.5f, 0f), new Vector2(0f, 58f), new Vector2(480f, 30f), Color.white, TextAnchor.MiddleCenter);
        panel.hint.fontStyle = FontStyle.Normal;
        panel.status = Label(root.transform, "Status", "", 15, new Vector2(0.5f, 0f), new Vector2(0f, 30f), new Vector2(480f, 24f), new Color(0.65f, 0.65f, 0.68f), TextAnchor.MiddleCenter);
        panel.status.fontStyle = FontStyle.Normal;

        PrefabUtility.SaveAsPrefabAsset(root, PanelPath);
        Object.DestroyImmediate(root);
        Debug.Log("[VehicleUpgrade] Built " + PanelPath);
    }

    [MenuItem("FarmOS/UI/Build Seat Controls Bar")]
    public static void BuildSeatBar()
    {
        font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        Sprite slotSprite = Resources.Load<Sprite>("UI/SlotNormal");
        Sprite circle = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Art/UI/Shell/Circle.png");
        Vector2 mid = new(0.5f, 0.5f), bottom = new(0.5f, 0f);

        var root = new GameObject("SeatControls", typeof(RectTransform));
        var rt = (RectTransform)root.transform;
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;
        var hud = root.AddComponent<SeatControlsHUD>();
        hud.group = root.AddComponent<CanvasGroup>();
        hud.group.blocksRaycasts = false; hud.group.interactable = false;

        const int n = DriverSeatBlock.MaxControls;
        const float cell = 74f, gap = 8f;
        float width = n * cell + (n - 1) * gap;
        var bar = Rect(root.transform, "Bar", bottom, bottom, new Vector2(0f, 26f), new Vector2(width, cell));
        Label(bar, "Title", "SEAT CONTROLS", 15, new Vector2(0.5f, 1f), new Vector2(0f, 16f), new Vector2(300f, 22f), new Color(1f, 1f, 1f, 0.8f), TextAnchor.MiddleCenter);

        hud.slots = new CanvasGroup[n];
        hud.icons = new Image[n];
        hud.lamps = new Image[n];
        hud.names = new Text[n];
        for (int i = 0; i < n; i++)
        {
            Image slot = Img(bar, "Slot" + i, new Vector2(0f, 0.5f), new Vector2(cell / 2f + i * (cell + gap), 0f), new Vector2(cell, cell),
                             slotSprite != null ? Color.white : new Color(0.1f, 0.1f, 0.11f, 0.85f), slotSprite);
            hud.slots[i] = slot.gameObject.AddComponent<CanvasGroup>();
            hud.icons[i] = Img(slot.transform, "Icon", mid, new Vector2(0f, 4f), new Vector2(50f, 50f), Color.white, null);
            hud.icons[i].preserveAspect = true;
            hud.lamps[i] = Img(slot.transform, "Lamp", new Vector2(1f, 1f), new Vector2(-11f, -11f), new Vector2(12f, 12f), Color.red, circle);
            Label(slot.transform, "Key", ((i + 1) % 10).ToString(), 16, new Vector2(0f, 1f), new Vector2(11f, -12f), new Vector2(20f, 20f), Color.white, TextAnchor.MiddleCenter);
            hud.names[i] = Label(slot.transform, "Name", "", 12, new Vector2(0.5f, 0f), new Vector2(0f, 9f), new Vector2(70f, 16f), new Color(0.85f, 0.85f, 0.85f), TextAnchor.MiddleCenter);
            hud.names[i].fontStyle = FontStyle.Normal;
        }

        PrefabUtility.SaveAsPrefabAsset(root, BarPath);
        Object.DestroyImmediate(root);
        Debug.Log("[VehicleUpgrade] Built " + BarPath);
    }

    static Texture2D StripeTexture()
    {
        const string path = "Assets/Art/UI/Shell/Stripes.png";
        var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        if (tex != null) return tex;
        const int s = 32;
        var t = new Texture2D(s, s, TextureFormat.RGBA32, false);
        for (int y = 0; y < s; y++)
        for (int x = 0; x < s; x++)
        {
            float d = Mathf.Repeat(x + y, 16f);
            float a = Mathf.Clamp01(Mathf.Min(d, 8f - d) + 0.5f) * (d < 8f ? 1f : 0f);
            t.SetPixel(x, y, new Color(1f, 1f, 1f, a));
        }
        t.Apply();
        File.WriteAllBytes(path, t.EncodeToPNG());
        Object.DestroyImmediate(t);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        var imp = (TextureImporter)AssetImporter.GetAtPath(path);
        imp.textureType = TextureImporterType.Default;
        imp.wrapMode = TextureWrapMode.Repeat;
        imp.alphaIsTransparency = true;
        imp.mipmapEnabled = false;
        imp.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static RectTransform Rect(Transform parent, string name, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size)
    {
        var r = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        r.SetParent(parent, false);
        r.anchorMin = r.anchorMax = anchor;
        r.pivot = pivot;
        r.sizeDelta = size;
        r.anchoredPosition = pos;
        return r;
    }

    static Image Img(Transform parent, string name, Vector2 anchor, Vector2 pos, Vector2 size, Color color, Sprite sprite)
    {
        RectTransform r = Rect(parent, name, anchor, new Vector2(0.5f, 0.5f), pos, size);
        var img = r.gameObject.AddComponent<Image>();
        img.color = color;
        img.sprite = sprite;
        if (sprite != null && sprite.border != Vector4.zero) img.type = Image.Type.Sliced;
        img.raycastTarget = false;
        return img;
    }

    static Text Label(Transform parent, string name, string text, int size, Vector2 anchor, Vector2 pos, Vector2 box, Color color, TextAnchor align)
    {
        RectTransform r = Rect(parent, name, anchor, anchor, pos, box);
        var t = r.gameObject.AddComponent<Text>();
        t.font = font;
        t.text = text;
        t.fontSize = size;
        t.fontStyle = FontStyle.Bold;
        t.alignment = align;
        t.color = color;
        t.raycastTarget = false;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        return t;
    }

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
