// Assets/Editor/RuntimeShaderIncludes.cs
//
// WHY THIS EXISTS: a build only contains the shaders — and the keyword
// variants of them — that some material IN THE BUILD uses. Several systems
// make their materials in code with Shader.Find (sprinkler spray, fluids, crop
// beds, pipe parcels, lamps). In the editor every shader is available, so they
// look right; in a build the shader or the variant they ask for was stripped,
// and they render PINK (shader missing) or wrong (e.g. opaque instead of
// transparent).
//
// The fix is a small set of reference materials in Resources/RuntimeShaders,
// one per shader + keyword combination the code asks for. Resources are always
// in the build, so their shaders and variants are too.
//
// They are (re)made automatically before every build, and from the menu
// FarmOS ▸ Build ▸ Refresh Runtime Shader Materials.
//
// Adding a code-made material elsewhere? Add the same combination here.
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;

public class RuntimeShaderIncludes : IPreprocessBuildWithReport
{
    private const string Folder = "Assets/Resources/RuntimeShaders";

    public int callbackOrder => 0;

    public void OnPreprocessBuild(BuildReport report) => Refresh();

    [MenuItem("FarmOS/Build/Refresh Runtime Shader Materials")]
    public static void Refresh()
    {
        Directory.CreateDirectory(Folder);
        int made = 0;

        const string lit = "Universal Render Pipeline/Lit";
        const string particles = "Universal Render Pipeline/Particles/Unlit";
        const string unlit = "Universal Render Pipeline/Unlit";

        // URP Lit: FarmVisuals, FluidMaterials, ItemPipeTraffic, NatureFX, lamps.
        made += Make("Lit_Opaque", lit, m => { });
        made += Make("Lit_Transparent", lit, Transparent);
        made += Make("Lit_AlphaClip", lit, m =>
        {
            m.SetFloat("_AlphaClip", 1f);
            m.SetFloat("_Cull", 0f);
            m.EnableKeyword("_ALPHATEST_ON");
        });
        made += Make("Lit_Emission", lit, m => { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", Color.white); });

        // URP Particles/Unlit: sprinkler spray.
        made += Make("Particles_Transparent", particles, Transparent);
        made += Make("Particles_Opaque", particles, m => { });

        // URP Unlit: Connector tool overlay fallback.
        made += Make("Unlit_Opaque", unlit, m => { });
        made += Make("Unlit_Transparent", unlit, Transparent);

        AssetDatabase.SaveAssets();
        Debug.Log($"[RuntimeShaderIncludes] {made} reference material(s) in {Folder} — code-made materials will keep their shaders in builds.");
    }

    /// <summary>The same settings the game's code uses to make a URP material transparent.</summary>
    private static void Transparent(Material m)
    {
        m.SetOverrideTag("RenderType", "Transparent");
        if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
        if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 0f);
        if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
        if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = (int)RenderQueue.Transparent;
    }

    /// <summary>Creates or updates one reference material. Returns 1 if the shader exists.</summary>
    private static int Make(string name, string shaderName, System.Action<Material> setup)
    {
        Shader shader = Shader.Find(shaderName);
        if (shader == null)
        {
            Debug.LogWarning($"[RuntimeShaderIncludes] Shader \"{shaderName}\" not found — {name} skipped.");
            return 0;
        }

        string path = $"{Folder}/{name}.mat";
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        bool isNew = m == null;
        if (isNew) m = new Material(shader) { name = name };
        else
        {
            m.shader = shader;
            m.shaderKeywords = new string[0];
        }

        setup(m);
        if (isNew) AssetDatabase.CreateAsset(m, path);
        else EditorUtility.SetDirty(m);
        return 1;
    }
}
