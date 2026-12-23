// Assets/Editor/IconModels.cs
//
// Small stand-in models for items that have nothing to photograph: the two
// tools that only change what the player's hands do (Connector, Lift) and the
// backpack upgrades. ItemIconGenerator renders these exactly like a prefab, so
// their icons match the rest of the inventory instead of being two letters.
//
// Built from primitives with plain URP Lit colours, only for the length of one
// render. To give an item real art later, assign a held/block prefab or an
// icon by hand; the generator only falls back to this when there's neither.
using System.Collections.Generic;
using UnityEngine;

public static class IconModels
{
    static readonly List<Material> made = new List<Material>();

    /// <summary>A model for this item, or null if there's no stand-in for it.</summary>
    public static GameObject Build(ItemDefinition item)
    {
        switch (item.name)
        {
            case "Item_ConnectorTool": return Connector();
            case "Item_LiftTool":      return Lift();
            case "Item_BackpackIron":  return Backpack(new Color(0.74f, 0.77f, 0.80f));
            case "Item_BackpackGold":  return Backpack(new Color(0.95f, 0.74f, 0.22f));
            case "Item_ChestAccess":   return HatchChest();
            case "Item_StorageVault":  return Vault(hatch: false);
            case "Item_VaultPort":     return Vault(hatch: true);
            case "Item_ItemPipe":      return Pipe("ItemPipeFlange", new Color(0.74f, 0.84f, 0.95f, 0.30f), null);
            case "Item_FluidPipe":     return Pipe("PipeFlange", new Color(0.80f, 0.90f, 0.95f, 0.25f), new Color(0.20f, 0.55f, 0.95f));
            case "Item_FluidTank":
            case "Item_FluidPort":     return Tank(item);
            // Power blocks and batteries: the icon camera looks from behind, so turn the front round.
            case "Item_SolarPanel": case "Item_WindTurbine": case "Item_DieselGenerator":
            case "Item_BatteryBox": case "Item_LaptopCharger": case "Item_ElectricEngine":
                return Turned(item.blockPrefab);
            case "Item_BatteryCharged": case "Item_BatteryEmpty":
                return Turned(item.heldPrefab);
            default:                   return null;
        }
    }

    /// <summary>The item's own Blender model, facing the icon camera.</summary>
    static GameObject Turned(GameObject prefab)
    {
        GameObject art = prefab != null ? FarmArt.Get(prefab.name) : null;
        if (art == null) return null;
        var root = new GameObject("Icon");
        GameObject g = Object.Instantiate(art, root.transform);
        g.transform.localRotation = Quaternion.Euler(0f, 180f, 0f) * g.transform.localRotation;
        return root;
    }

    /// <summary>Drop the materials the last models used. Called once the icons are saved.</summary>
    public static void ReleaseMaterials()
    {
        foreach (Material m in made) if (m != null) Object.DestroyImmediate(m);
        made.Clear();
    }

    // ── Models ────────────────────────────────────────────────────────────────
    // The icon camera looks down at 30° from the -x/-z corner, so the "front"
    // of each model faces -z.

    // A handheld connector: dark body, grip, glowing cyan emitter, yellow band.
    static GameObject Connector()
    {
        var root = new GameObject("ConnectorIcon");
        Color dark = new Color(0.22f, 0.24f, 0.26f);
        Box(root, "Body",    new Vector3(0f, 0f, 0f),        new Vector3(1.0f, 0.34f, 0.30f), dark);
        Box(root, "Grip",    new Vector3(0.28f, -0.30f, 0f), new Vector3(0.22f, 0.50f, 0.24f), new Color(0.15f, 0.16f, 0.17f), new Vector3(0f, 0f, -14f));
        Box(root, "Band",    new Vector3(-0.12f, 0f, 0f),    new Vector3(0.12f, 0.36f, 0.32f), new Color(0.98f, 0.78f, 0.20f));
        Cyl(root, "Emitter", new Vector3(-0.58f, 0f, 0f),    new Vector3(0.20f, 0.10f, 0.20f), new Color(0.35f, 0.92f, 1.00f), new Vector3(0f, 0f, 90f));
        Ball(root, "Tip",    new Vector3(-0.70f, 0f, 0f),    0.16f, new Color(0.55f, 0.98f, 1.00f));
        return root;
    }

    // A scissor lift: base, crossed yellow arms, platform on top.
    static GameObject Lift()
    {
        var root = new GameObject("LiftIcon");
        Color yellow = new Color(0.98f, 0.76f, 0.18f);
        Box(root, "Base",     new Vector3(0f, 0f, 0f),     new Vector3(1.2f, 0.16f, 1.0f), new Color(0.25f, 0.27f, 0.29f));
        Box(root, "ArmA",     new Vector3(0f, 0.48f, -0.32f), new Vector3(1.15f, 0.08f, 0.08f), yellow, new Vector3(0f, 0f, 38f));
        Box(root, "ArmB",     new Vector3(0f, 0.48f, -0.32f), new Vector3(1.15f, 0.08f, 0.08f), yellow, new Vector3(0f, 0f, -38f));
        Box(root, "ArmC",     new Vector3(0f, 0.48f, 0.32f),  new Vector3(1.15f, 0.08f, 0.08f), yellow, new Vector3(0f, 0f, 38f));
        Box(root, "ArmD",     new Vector3(0f, 0.48f, 0.32f),  new Vector3(1.15f, 0.08f, 0.08f), yellow, new Vector3(0f, 0f, -38f));
        Box(root, "Platform", new Vector3(0f, 0.94f, 0f),  new Vector3(1.25f, 0.12f, 1.05f), new Color(0.88f, 0.42f, 0.16f));
        return root;
    }

    // A backpack with a metal plate in the upgrade's colour.
    static GameObject Backpack(Color metal)
    {
        var root = new GameObject("BackpackIcon");
        Color leather = new Color(0.52f, 0.36f, 0.22f);
        Color darker  = new Color(0.42f, 0.28f, 0.17f);
        Box(root, "Body",   new Vector3(0f, 0f, 0f),        new Vector3(0.80f, 0.90f, 0.45f), leather);
        Box(root, "Flap",   new Vector3(0f, 0.40f, -0.02f), new Vector3(0.84f, 0.14f, 0.50f), darker);
        Box(root, "Pocket", new Vector3(0f, -0.14f, -0.27f), new Vector3(0.60f, 0.42f, 0.12f), darker);
        Box(root, "Plate",  new Vector3(0f, -0.10f, -0.34f), new Vector3(0.34f, 0.22f, 0.04f), metal);
        Box(root, "StrapL", new Vector3(-0.42f, 0f, 0.05f), new Vector3(0.06f, 0.80f, 0.10f), darker);
        Box(root, "StrapR", new Vector3(0.42f, 0f, 0.05f),  new Vector3(0.06f, 0.80f, 0.10f), darker);
        Box(root, "Trim",   new Vector3(0f, 0.47f, -0.02f), new Vector3(0.86f, 0.03f, 0.52f), metal);
        return root;
    }

    // ── Blocks whose look is built at runtime ─────────────────────────────────
    // These return null when their Blender art is missing, and the generator
    // falls back to photographing the prefab.

    // The Hatch Chest: chest front to the camera, ports on the back and sides.
    static GameObject HatchChest()
    {
        if (FarmArt.Get("HatchChest") == null) return null;
        var root = new GameObject("HatchChestIcon");
        FarmArt.Spawn("HatchChest", root.transform, Vector3.zero, Quaternion.Euler(0f, 180f, 0f), Vector3.one, 0);
        foreach (Vector3 n in new[] { Vector3.forward, Vector3.right, Vector3.left })
            ItemPortArt.Spawn(root.transform, n, 0.78f, n * -0.005f);
        return root;
    }

    // One vault block, or the Vault Hatch: a slightly smaller housing with its port facing the camera.
    static GameObject Vault(bool hatch)
    {
        if (!StorageVaultBlock.HasTileArt) return null;
        var root = new GameObject(hatch ? "VaultHatchIcon" : "VaultIcon");
        var body = new GameObject("Body");
        body.transform.SetParent(root.transform, false);
        if (hatch) body.transform.localScale = Vector3.one * 0.9f;
        StorageVaultBlock.BuildLook(body.transform, Vector3Int.one, 0);
        if (hatch) ItemPortArt.Spawn(root.transform, Vector3.back);
        return root;
    }

    // A straight run of vacuum pipe: glass tube, a flange at each end, and the
    // fluid core for the fluid pipe.
    static GameObject Pipe(string flange, Color glass, Color? core)
    {
        if (FarmArt.Get(flange) == null) return null;
        var root = new GameObject("PipeIcon");
        const float w = 0.28f;

        GameObject tube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        tube.name = "Glass";
        Object.DestroyImmediate(tube.GetComponent<Collider>());
        tube.transform.SetParent(root.transform, false);
        tube.transform.localScale = new Vector3(0.94f, w, w);
        Material g = FluidMaterials.Glass(glass);
        tube.GetComponent<Renderer>().sharedMaterial = g;

        if (core.HasValue)
            Box(root, "Core", Vector3.zero, new Vector3(0.94f, w * 0.55f, w * 0.55f), core.Value);
        else
            for (int i = -1; i <= 1; i += 2)   // a couple of crates in transit
                Box(root, "Parcel", new Vector3(i * 0.17f, -0.02f, 0f), new Vector3(0.12f, 0.12f, 0.12f), new Color(0.78f, 0.58f, 0.32f));

        foreach (int s in new[] { -1, 1 })
        {
            Vector3 dir = new Vector3(s, 0f, 0f);
            FarmArt.Spawn(flange, root.transform, dir * (0.5f - 0.03f), Quaternion.LookRotation(dir, Vector3.up), Vector3.one, 0);
        }
        // Turned so the run crosses the slot diagonally rather than end-on.
        root.transform.rotation = Quaternion.Euler(0f, 45f, 0f);
        var wrap = new GameObject("PipeIconRoot");
        root.transform.SetParent(wrap.transform, true);
        return wrap;
    }

    // The tank (or the valve, which is a tank cell with a hatch): the block's own
    // shell drawn as it would be for a lone block, placeholder boxes removed.
    static GameObject Tank(ItemDefinition item)
    {
        if (item.blockPrefab == null || FarmArt.Get("TankLidTile") == null) return null;
        GameObject go = Object.Instantiate(item.blockPrefab);
        go.name = item.name + "Icon";
        var tank = go.GetComponent<FluidTankBlock>();
        if (tank == null) { Object.DestroyImmediate(go); return null; }
        tank.BuildIconPreview();
        StripPlaceholders(go.transform);
        // An empty tank's fluid is a flat sliver that photographs as a white slab.
        foreach (Transform t in go.GetComponentsInChildren<Transform>(true))
            if (t.name == "Fluid") { Object.DestroyImmediate(t.gameObject); break; }
        return go;
    }

    /// <summary>Deletes the prefab's placeholder boxes, keeping runtime art ("~" objects) and their parents.</summary>
    static void StripPlaceholders(Transform t)
    {
        for (int i = t.childCount - 1; i >= 0; i--)
        {
            Transform c = t.GetChild(i);
            if (c.name.StartsWith("~")) continue;
            if (HasArt(c)) StripPlaceholders(c);
            else Object.DestroyImmediate(c.gameObject);
        }
        var own = t.GetComponent<Renderer>();
        if (own != null && !t.name.StartsWith("~") && t.parent != null) own.enabled = false;
    }

    static bool HasArt(Transform t)
    {
        foreach (Transform c in t.GetComponentsInChildren<Transform>(true))
            if (c != t && c.name.StartsWith("~")) return true;
        return false;
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    static void Box(GameObject root, string name, Vector3 pos, Vector3 size, Color c, Vector3 euler = default)
        => Part(root, PrimitiveType.Cube, name, pos, size, c, euler);

    static void Cyl(GameObject root, string name, Vector3 pos, Vector3 size, Color c, Vector3 euler = default)
        => Part(root, PrimitiveType.Cylinder, name, pos, size, c, euler);

    static void Ball(GameObject root, string name, Vector3 pos, float d, Color c)
        => Part(root, PrimitiveType.Sphere, name, pos, Vector3.one * d, c, Vector3.zero);

    static void Part(GameObject root, PrimitiveType type, string name, Vector3 pos, Vector3 size, Color c, Vector3 euler)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;
        go.transform.SetParent(root.transform, false);
        go.transform.localPosition = pos;
        go.transform.localRotation = Quaternion.Euler(euler);
        go.transform.localScale = size;
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.GetComponent<Renderer>().sharedMaterial = Mat(c);
    }

    static Material Mat(Color c)
    {
        Shader sh = Shader.Find("Universal Render Pipeline/Lit");
        var m = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
        m.SetColor("_BaseColor", c);
        m.SetFloat("_Smoothness", 0.35f);
        made.Add(m);
        return m;
    }
}
