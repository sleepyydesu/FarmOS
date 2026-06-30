// Editor/TerrainTextureSetup.cs
// Points the terrain material at the FarmOS/TerrainTriplanar shader and assigns the
// generated grass + sand textures. Run after generating textures / editing the shader.
//   FarmOS ▸ Setup Terrain Textures
#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

public static class TerrainTextureSetup
{
    const string GrassPath = "Assets/Textures/Environment/Terrain/T_Grass.png";
    const string SandPath  = "Assets/Textures/Environment/Terrain/T_Sand.png";
    const string MatPath   = "Assets/Materials/Environment/TerrainMaterial.mat";

    [MenuItem("FarmOS/Setup Terrain Textures")]
    public static void Setup()
    {
        var grass = AssetDatabase.LoadAssetAtPath<Texture2D>(GrassPath);
        var sand  = AssetDatabase.LoadAssetAtPath<Texture2D>(SandPath);
        if (grass == null || sand == null)
        {
            Debug.LogError("[TerrainTextureSetup] Grass/Sand textures not found under " +
                           "Assets/Textures/Environment/Terrain/.");
            return;
        }

        var shader = Shader.Find("FarmOS/TerrainTriplanar");
        if (shader == null) { Debug.LogError("[TerrainTextureSetup] Shader 'FarmOS/TerrainTriplanar' not found / not compiled."); return; }

        // Prefer the material actually used by the scene's TerrainManager.
        Material mat = null;
        var tm = Object.FindFirstObjectByType<TerrainManager>();
        if (tm != null && tm.terrainMaterial != null) mat = tm.terrainMaterial;
        if (mat == null) mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
        if (mat == null) { Debug.LogError("[TerrainTextureSetup] TerrainMaterial not found."); return; }

        mat.shader = shader;
        mat.SetTexture("_GrassTex", grass);
        mat.SetTexture("_SandTex",  sand);
        mat.SetFloat("_Tiling", 0.12f);
        mat.SetFloat("_Smoothness", 0.05f);
        mat.SetFloat("_TintStrength", 0.55f);

        EditorUtility.SetDirty(mat);
        AssetDatabase.SaveAssets();
        Debug.Log($"[TerrainTextureSetup] '{mat.name}' now uses FarmOS/TerrainTriplanar with grass + sand textures.");
    }
}
#endif
