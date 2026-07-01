// Editor/FoliageBuilder.cs
// Loads the procedurally-modeled foliage meshes from Assets/Models/Environment/Foliage
// (grass tufts, ferns, flowers, mushrooms, driftwood, shells, pebbles — built in Blender),
// creates two WindFoliage material instances (one swaying for grass/ferns/flowers, one
// static for props), and wires a FoliageScatter component in the open scene so
// TerrainManager starts scattering ground detail as chunks generate.
//
// Run from the menu:  FarmOS ▸ Build Foliage
#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

public static class FoliageBuilder
{
    const string ModelsDir = "Assets/Models/Environment/Foliage";
    const string MatDir    = "Assets/Materials/Environment/Nature";

    static readonly string[] GrassMeshFiles =
    {
        "grass_tuft_a", "grass_tuft_b", "grass_tuft_c",
        "fern_clump", "flower_clump_yellow", "flower_clump_pink",
    };
    static readonly string[] BeachPropMeshFiles = { "driftwood", "seashell", "pebble_cluster" };
    static readonly string[] SparsePropMeshFiles = { "mushroom_cluster_red", "mushroom_cluster_brown" };

    [MenuItem("FarmOS/Build Foliage")]
    public static void Build()
    {
        var windShader = Shader.Find("FarmOS/WindFoliage");
        if (windShader == null)
        {
            Debug.LogError("[FoliageBuilder] Shader FarmOS/WindFoliage not found — make sure it compiled.");
            return;
        }

        // FoliageScatter combines these meshes at runtime (Mesh.CombineMeshes), which needs
        // CPU-side access — Unity strips that by default on import to save memory.
        EnsureReadable(GrassMeshFiles);
        EnsureReadable(BeachPropMeshFiles);
        EnsureReadable(SparsePropMeshFiles);

        Mesh[] grassMeshes      = LoadMeshes(GrassMeshFiles);
        Mesh[] beachPropMeshes  = LoadMeshes(BeachPropMeshFiles);
        Mesh[] sparsePropMeshes = LoadMeshes(SparsePropMeshFiles);

        var grassMat = GetOrCreateMaterial("M_FoliageGrass", windShader);
        grassMat.SetColor("_BaseColor", Color.white); // tint comes from baked vertex colours
        grassMat.SetFloat("_Smoothness", 0.05f);
        grassMat.SetFloat("_WindStrength", 0.14f);
        grassMat.SetFloat("_WindSpeed", 1.6f);
        grassMat.SetFloat("_WindScale", 0.09f);
        grassMat.SetFloat("_HeightFalloff", 2.5f);
        grassMat.SetFloat("_ColorVariation", 0.18f);
        EditorUtility.SetDirty(grassMat);

        var propMat = GetOrCreateMaterial("M_FoliageProp", windShader);
        propMat.SetColor("_BaseColor", Color.white);
        propMat.SetFloat("_Smoothness", 0.1f);
        propMat.SetFloat("_WindStrength", 0.0f); // props (shells/pebbles/mushrooms) stay put
        propMat.SetFloat("_ColorVariation", 0.10f);
        EditorUtility.SetDirty(propMat);

        var go = GameObject.Find("FoliageScatter");
        if (go == null) go = new GameObject("FoliageScatter");
        var scatter = go.GetComponent<FoliageScatter>();
        if (scatter == null) scatter = go.AddComponent<FoliageScatter>();

        scatter.grassMeshes      = grassMeshes;
        scatter.beachPropMeshes  = beachPropMeshes;
        scatter.sparsePropMeshes = sparsePropMeshes;
        scatter.grassMaterial    = grassMat;
        scatter.propMaterial     = propMat;

        EditorUtility.SetDirty(scatter);
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(go.scene);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log($"[FoliageBuilder] Wired FoliageScatter: {grassMeshes.Length} grass, " +
                  $"{beachPropMeshes.Length} beach props, {sparsePropMeshes.Length} sparse props.");
    }

    static void EnsureReadable(string[] fileNames)
    {
        foreach (var name in fileNames)
        {
            string path = $"{ModelsDir}/{name}.fbx";
            var importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer == null) continue;
            if (!importer.isReadable)
            {
                importer.isReadable = true;
                importer.SaveAndReimport();
            }
        }
    }

    static Mesh[] LoadMeshes(string[] fileNames)
    {
        var list = new System.Collections.Generic.List<Mesh>();
        foreach (var name in fileNames)
        {
            string path = $"{ModelsDir}/{name}.fbx";
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (asset == null)
            {
                Debug.LogWarning($"[FoliageBuilder] Could not find {path} — skipping.");
                continue;
            }
            var mf = asset.GetComponentInChildren<MeshFilter>();
            if (mf == null || mf.sharedMesh == null)
            {
                Debug.LogWarning($"[FoliageBuilder] {path} has no mesh — skipping.");
                continue;
            }
            list.Add(mf.sharedMesh);
        }
        return list.ToArray();
    }

    static Material GetOrCreateMaterial(string name, Shader shader)
    {
        string path = $"{MatDir}/{name}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, path);
        }
        else
        {
            mat.shader = shader;
        }
        return mat;
    }
}
#endif
