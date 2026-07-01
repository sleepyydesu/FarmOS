// Editor/NatureShaderUpgrade.cs
// Swaps the flat, untextured placeholder materials (rock/bark/leaves) over to the
// new custom shaders: StylizedTriplanar (rock, bark — triplanar-textured, per-instance
// colour variation, fake crevice AO) and WindFoliage (leaves — wind sway, two-sided,
// per-instance colour variation). Run after the new .shader files and T_Rock/T_Bark
// textures have been imported (open Unity once so it picks them up), then run this.
//
// Run from the menu:  FarmOS ▸ Upgrade Nature Shaders
#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

public static class NatureShaderUpgrade
{
    const string RockMatPath = "Assets/Materials/Environment/Nature/M_Rock.mat";
    const string BarkMatPath = "Assets/Materials/Environment/Nature/M_Bark.mat";
    const string LeafMatPath  = "Assets/Materials/Environment/Nature/M_Leaf.mat";
    const string Leaf2MatPath = "Assets/Materials/Environment/Nature/M_Leaf2.mat";

    const string RockTexPath = "Assets/Textures/Environment/Nature/T_Rock.png";
    const string BarkTexPath = "Assets/Textures/Environment/Nature/T_Bark.png";

    [MenuItem("FarmOS/Upgrade Nature Shaders")]
    public static void Upgrade()
    {
        var triplanarShader = Shader.Find("FarmOS/StylizedTriplanar");
        var windShader      = Shader.Find("FarmOS/WindFoliage");

        if (triplanarShader == null) { Debug.LogError("[NatureShaderUpgrade] Shader FarmOS/StylizedTriplanar not found — make sure it compiled (check Console for shader errors)."); return; }
        if (windShader == null)      { Debug.LogError("[NatureShaderUpgrade] Shader FarmOS/WindFoliage not found — make sure it compiled (check Console for shader errors)."); return; }

        UpgradeRock(RockMatPath, RockTexPath, triplanarShader, tiling: 0.35f, smoothness: 0.18f);
        UpgradeRock(BarkMatPath, BarkTexPath, triplanarShader, tiling: 0.5f,  smoothness: 0.12f);

        UpgradeLeaf(LeafMatPath,  windShader, new Color(0.20f, 0.42f, 0.18f));
        UpgradeLeaf(Leaf2MatPath, windShader, new Color(0.27f, 0.52f, 0.23f));

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[NatureShaderUpgrade] Done. Rock/Bark → StylizedTriplanar, Leaf/Leaf2 → WindFoliage.");
    }

    static void UpgradeRock(string matPath, string texPath, Shader shader, float tiling, float smoothness)
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
        var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
        if (mat == null) { Debug.LogWarning($"[NatureShaderUpgrade] Material not found: {matPath}"); return; }
        if (tex == null) { Debug.LogWarning($"[NatureShaderUpgrade] Texture not found: {texPath} — did the PNG get imported?"); }

        mat.shader = shader;
        if (tex != null) mat.SetTexture("_MainTex", tex);
        mat.SetFloat("_Tiling", tiling);
        mat.SetFloat("_Smoothness", smoothness);
        mat.SetFloat("_ColorVariation", 0.12f);
        mat.SetFloat("_AOStrength", 0.35f);
        mat.SetColor("_BaseTint", Color.white);
        EditorUtility.SetDirty(mat);
    }

    static void UpgradeLeaf(string matPath, Shader shader, Color baseColor)
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
        if (mat == null) { Debug.LogWarning($"[NatureShaderUpgrade] Material not found: {matPath}"); return; }

        mat.shader = shader;
        mat.SetColor("_BaseColor", baseColor);
        mat.SetFloat("_Smoothness", 0.08f);
        mat.SetFloat("_WindStrength", 0.16f);
        mat.SetFloat("_WindSpeed", 1.3f);
        mat.SetFloat("_WindScale", 0.06f);
        mat.SetFloat("_HeightFalloff", 1.4f);
        mat.SetFloat("_ColorVariation", 0.15f);
        EditorUtility.SetDirty(mat);
    }
}
#endif
