// Editor/BiomeSetupTool.cs
// Run once:  FarmOS → Generate Biome Assets
// Creates all 9 BiomeDefinition .asset files and assigns them to BiomeTable in the open scene.
using UnityEngine;
using UnityEditor;

public static class BiomeSetupTool
{
    private const string OutputFolder = "Assets/ScriptableObjects/Biomes";

    [MenuItem("FarmOS/Generate Biome Assets")]
    public static void GenerateBiomes()
    {
        EnsureFolder("Assets/ScriptableObjects", "Biomes");

        // ── Create all 9 biomes ───────────────────────────────────────────────
        //  Temperature axis: HOT → MILD → COLD
        //  Humidity axis:    DRY → MID  → WET

        // HOT row
        var hotDry  = Make("Desert",     BiomeType.Desert,
            low:  new Color(0.91f, 0.78f, 0.48f),   // sandy beach
            mid:  new Color(0.83f, 0.66f, 0.26f),   // tan dune
            high: new Color(0.69f, 0.47f, 0.19f),   // burnt rock
            heightScale: 0.50f, trees: 0.05f, rocks: 0.35f);

        var hotMid  = Make("Savanna",    BiomeType.Savanna,
            low:  new Color(0.83f, 0.72f, 0.25f),   // golden grass
            mid:  new Color(0.60f, 0.66f, 0.20f),   // warm olive
            high: new Color(0.55f, 0.41f, 0.16f),   // brown dust
            heightScale: 0.70f, trees: 0.25f, rocks: 0.20f);

        var hotWet  = Make("Jungle",     BiomeType.Jungle,
            low:  new Color(0.30f, 0.78f, 0.25f),   // bright lime
            mid:  new Color(0.16f, 0.47f, 0.16f),   // deep jungle green
            high: new Color(0.10f, 0.31f, 0.09f),   // dark canopy
            heightScale: 0.90f, trees: 0.90f, rocks: 0.10f);

        // MILD row
        var mildDry = Make("Grassland",  BiomeType.Grassland,
            low:  new Color(0.55f, 0.85f, 0.25f),   // bright yellow-green
            mid:  new Color(0.34f, 0.63f, 0.19f),   // medium green
            high: new Color(0.25f, 0.44f, 0.16f),   // olive
            heightScale: 0.85f, trees: 0.45f, rocks: 0.20f);

        var mildMid = Make("Forest",     BiomeType.Forest,
            low:  new Color(0.29f, 0.53f, 0.25f),   // moss green
            mid:  new Color(0.19f, 0.41f, 0.16f),   // forest green
            high: new Color(0.12f, 0.29f, 0.09f),   // dark pine
            heightScale: 1.00f, trees: 0.80f, rocks: 0.30f);

        var mildWet = Make("Wetlands",   BiomeType.Wetlands,
            low:  new Color(0.36f, 0.47f, 0.19f),   // murky marsh
            mid:  new Color(0.25f, 0.38f, 0.16f),   // dark swamp
            high: new Color(0.16f, 0.24f, 0.09f),   // very dark moss
            heightScale: 0.60f, trees: 0.40f, rocks: 0.10f);

        // COLD row
        var coldDry = Make("RockyFlats", BiomeType.RockyFlats,
            low:  new Color(0.56f, 0.44f, 0.38f),   // brown-grey gravel
            mid:  new Color(0.47f, 0.41f, 0.35f),   // medium rock
            high: new Color(0.75f, 0.72f, 0.69f),   // light grey cliff
            heightScale: 1.50f, trees: 0.05f, rocks: 0.90f);

        var coldMid = Make("Tundra",     BiomeType.Tundra,
            low:  new Color(0.53f, 0.50f, 0.47f),   // brown-grey tundra
            mid:  new Color(0.50f, 0.56f, 0.63f),   // blue-grey
            high: new Color(0.85f, 0.88f, 0.91f),   // near-white snow cap
            heightScale: 0.80f, trees: 0.10f, rocks: 0.50f);

        var coldWet = Make("FrozenLake", BiomeType.FrozenLake,
            low:  new Color(0.66f, 0.78f, 0.86f),   // pale ice blue
            mid:  new Color(0.75f, 0.85f, 0.91f),   // light ice
            high: new Color(0.91f, 0.94f, 0.96f),   // snow white
            heightScale: 0.40f, trees: 0.00f, rocks: 0.15f);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        // ── Wire into BiomeTable in the open scene ────────────────────────────
        var table = Object.FindFirstObjectByType<BiomeTable>();
        if (table == null)
        {
            Debug.LogWarning("[BiomeSetupTool] No BiomeTable found in the open scene. " +
                             "Open your World scene, then run this again, or drag the assets manually.");
        }
        else
        {
            var so = new SerializedObject(table);
            so.FindProperty("hotDry" ).objectReferenceValue = hotDry;
            so.FindProperty("hotMid" ).objectReferenceValue = hotMid;
            so.FindProperty("hotWet" ).objectReferenceValue = hotWet;
            so.FindProperty("mildDry").objectReferenceValue = mildDry;
            so.FindProperty("mildMid").objectReferenceValue = mildMid;
            so.FindProperty("mildWet").objectReferenceValue = mildWet;
            so.FindProperty("coldDry").objectReferenceValue = coldDry;
            so.FindProperty("coldMid").objectReferenceValue = coldMid;
            so.FindProperty("coldWet").objectReferenceValue = coldWet;
            so.ApplyModifiedProperties();
            EditorUtility.SetDirty(table);
            Debug.Log("[BiomeSetupTool] BiomeTable wired up successfully.");
        }

        Debug.Log($"[BiomeSetupTool] Done — 9 BiomeDefinition assets saved to {OutputFolder}");
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static BiomeDefinition Make(
        string name, BiomeType type,
        Color low, Color mid, Color high,
        float heightScale, float trees, float rocks)
    {
        string path = $"{OutputFolder}/{name}.asset";

        // Overwrite if it already exists
        var existing = AssetDatabase.LoadAssetAtPath<BiomeDefinition>(path);
        if (existing != null)
        {
            existing.biomeName   = name;
            existing.biomeType   = type;
            existing.lowColor    = low;
            existing.midColor    = mid;
            existing.highColor   = high;
            existing.heightScale = heightScale;
            existing.treeDensity = trees;
            existing.rockDensity = rocks;
            EditorUtility.SetDirty(existing);
            return existing;
        }

        var def = ScriptableObject.CreateInstance<BiomeDefinition>();
        def.biomeName   = name;
        def.biomeType   = type;
        def.lowColor    = low;
        def.midColor    = mid;
        def.highColor   = high;
        def.heightScale = heightScale;
        def.treeDensity = trees;
        def.rockDensity = rocks;

        AssetDatabase.CreateAsset(def, path);
        return def;
    }

    private static void EnsureFolder(string parent, string child)
    {
        string full = $"{parent}/{child}";
        if (!AssetDatabase.IsValidFolder(full))
            AssetDatabase.CreateFolder(parent, child);
    }
}
