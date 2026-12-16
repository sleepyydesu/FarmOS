// Assets/Editor/DronePodSetup.cs
//
// FarmOS ▸ Drones ▸ Rebuild Drone and Pod Prefabs
//
// Puts the Blender models (Resources/FarmArt/Drone.fbx, DronePod.fbx; source
// F:\Blender\FarmOS\Drone.blend) into Prefabs/Drone/Drone.prefab and
// ChargingDock.prefab, replacing the old cube placeholders, and renames the
// dock item to "Drone Pod". Safe to rerun after re-exporting the models.
using UnityEditor;
using UnityEngine;

public static class DronePodSetup
{
    const string DronePrefab = "Assets/Prefabs/Drone/Drone.prefab";
    const string PodPrefab   = "Assets/Prefabs/Drone/ChargingDock.prefab";
    const string DroneModel  = "Assets/Resources/FarmArt/Drone.fbx";
    const string PodModel    = "Assets/Resources/FarmArt/DronePod.fbx";
    const string GlowMatPath = "Assets/Materials/Drone/Drone_Glow.mat";

    [MenuItem("FarmOS/Drones/Rebuild Drone and Pod Prefabs")]
    public static void Build()
    {
        Material glow = GlowMaterial();
        RemapGlow(DroneModel, glow);
        RemapGlow(PodModel, glow);
        RemapGlow("Assets/Resources/FarmArt/ItemPort.fbx", glow, "PortLight");

        BuildDrone();
        BuildPod();
        UpdateItems();

        AssetDatabase.SaveAssets();
        Debug.Log("[DronePodSetup] Drone and pod prefabs rebuilt.");
    }

    // ── Drone ────────────────────────────────────────────────────────────
    static void BuildDrone()
    {
        GameObject root = PrefabUtility.LoadPrefabContents(DronePrefab);
        try
        {
            StripPlaceholder(root, "Top");
            root.transform.localScale = Vector3.one;

            var box = root.GetComponent<BoxCollider>() ?? root.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, -0.02f, 0f);
            box.size = new Vector3(0.34f, 0.2f, 0.40f);

            GameObject model = AddModel(root, DroneModel);
            // Rotors ride on their arms (nested pivots don't survive the FBX bake).
            for (int i = 0; i < 4; i++)
            {
                Transform arm = Find(model.transform, "Arm" + i), rotor = Find(model.transform, "Rotor" + i);
                if (arm != null && rotor != null) rotor.SetParent(arm, true);
            }
            PrefabUtility.SaveAsPrefabAsset(root, DronePrefab);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    // ── Pod (a 1x1x1 block) ──────────────────────────────────────────────
    static void BuildPod()
    {
        GameObject root = PrefabUtility.LoadPrefabContents(PodPrefab);
        try
        {
            StripPlaceholder(root, "Lamp", "Post0", "Post1", "Post2", "Post3");
            root.transform.localScale = Vector3.one;

            var box = root.GetComponent<BoxCollider>() ?? root.AddComponent<BoxCollider>();
            box.center = Vector3.zero;
            box.size = Vector3.one * 0.98f;

            var block = root.GetComponent<DronePodBlock>() ?? root.AddComponent<DronePodBlock>();
            if (root.GetComponent<FishNet.Component.Transforming.NetworkTransform>() == null)
                root.AddComponent<FishNet.Component.Transforming.NetworkTransform>();

            GameObject model = AddModel(root, PodModel);
            Transform lift = Find(model.transform, "Lift"), lamp = Find(model.transform, "Lamp");
            if (lift != null && lamp != null) lamp.SetParent(lift, true);   // the light rides the platform

            var pod = root.GetComponent<FarmOS.ChargingDock>();
            pod.doorL = Find(model.transform, "DoorL");
            pod.doorR = Find(model.transform, "DoorR");
            pod.lift = lift;
            pod.column = Find(model.transform, "Column");
            pod.lamp = lamp != null ? lamp.GetComponent<Renderer>() : null;
            if (pod.column != null)   // resting length, so the prefab (ghost, icon) looks right
            {
                Vector3 s = pod.column.localScale;
                s.y = Mathf.Max(0.02f, pod.liftRestY - 0.06f - pod.column.localPosition.y);
                pod.column.localScale = s;
            }

            var reg = AssetDatabase.LoadAssetAtPath<ItemRegistry>("Assets/Resources/ItemRegistry.asset");
            foreach (ItemDefinition it in reg.items) if (it != null && it.name == "Item_ChargingDock") block.definition = it;

            PrefabUtility.SaveAsPrefabAsset(root, PodPrefab);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    static void UpdateItems()
    {
        var reg = AssetDatabase.LoadAssetAtPath<ItemRegistry>("Assets/Resources/ItemRegistry.asset");
        var podPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PodPrefab);
        foreach (ItemDefinition it in reg.items)
        {
            if (it == null) continue;
            if (it.name == "Item_ChargingDock")
            {
                it.itemName = "Drone Pod";
                it.description = "A home for a drone: one block, with a lift inside and the standard item port on its front. " +
                                 "Right-click it while holding a drone to put the drone in. Inside, a script can charge() " +
                                 "and unload() — unload() sends the cargo out of the port into a chest against it or an item pipe. " +
                                 "One drone inside at a time.";
                it.category = ItemCategory.Block;
                it.blockPrefab = podPrefab;
                it.deployablePrefab = null;
                it.blockWeight = 40f;
                EditorUtility.SetDirty(it);
            }
            else if (it.name == "Item_Drone")
            {
                it.description = "A programmable farm drone. Drones live in a Drone Pod: right-click a pod while " +
                                 "holding this to put it in, then send it Python scripts from FarmIDE on your laptop.";
                EditorUtility.SetDirty(it);
            }
        }
    }

    // ── Helpers ──────────────────────────────────────────────────────────
    static void StripPlaceholder(GameObject root, params string[] children)
    {
        Object.DestroyImmediate(root.GetComponent<MeshRenderer>(), true);
        Object.DestroyImmediate(root.GetComponent<MeshFilter>(), true);
        foreach (string n in children)
        {
            Transform t = root.transform.Find(n);
            if (t != null) Object.DestroyImmediate(t.gameObject, true);
        }
        Transform old = root.transform.Find("Model");
        if (old != null) Object.DestroyImmediate(old.gameObject, true);
    }

    static GameObject AddModel(GameObject root, string modelPath)
    {
        var src = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
        var model = (GameObject)PrefabUtility.InstantiatePrefab(src, root.transform);
        PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        model.name = "Model";
        model.transform.localPosition = Vector3.zero;
        model.transform.localRotation = Quaternion.identity;
        model.transform.localScale = Vector3.one;
        foreach (Transform t in model.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = root.layer;
        foreach (Collider c in model.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c, true);
        return model;
    }

    static Transform Find(Transform t, string name)
    {
        if (t.name == name) return t;
        foreach (Transform c in t) { var f = Find(c, name); if (f != null) return f; }
        return null;
    }

    static Material GlowMaterial()
    {
        var m = AssetDatabase.LoadAssetAtPath<Material>(GlowMatPath);
        if (m != null) return m;
        System.IO.Directory.CreateDirectory("Assets/Materials/Drone");
        m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        Color c = new Color(0.35f, 0.9f, 1f);
        m.SetColor("_BaseColor", c);
        m.EnableKeyword("_EMISSION");
        m.SetColor("_EmissionColor", c * 1.6f);
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        AssetDatabase.CreateAsset(m, GlowMatPath);
        return m;
    }

    /// <summary>Use the emissive glow material wherever the model asks for "Drone_Glow".</summary>
    static void RemapGlow(string modelPath, Material glow, string source = "Drone_Glow")
    {
        var imp = AssetImporter.GetAtPath(modelPath) as ModelImporter;
        if (imp == null) return;
        imp.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), source), glow);
        imp.SaveAndReimport();
    }
}
