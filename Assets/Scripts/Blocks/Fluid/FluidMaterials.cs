// Scripts/Blocks/Fluid/FluidMaterials.cs
//
// Runtime materials for procedurally built tank shells. Shared and cached by
// colour, because a base with forty tanks must not allocate forty copies of the
// same grey metal — and because every material instance is a separate draw call
// batch that never merges with the others.
//
// The fluid body is the one exception: it gets its own instance per tank, since
// it is tinted per fluid and a tank's fluid changes.
using System.Collections.Generic;
using UnityEngine;

public static class FluidMaterials
{
    private static readonly Dictionary<int, Material> opaqueCache = new();
    private static readonly Dictionary<int, Material> glassCache = new();

    private static Shader LitShader
    {
        get
        {
            Shader s = Shader.Find("Universal Render Pipeline/Lit");
            if (s == null) s = Shader.Find("Standard");
            return s;
        }
    }

    public static Material Opaque(Color color)
    {
        int key = ColorKey(color);
        if (opaqueCache.TryGetValue(key, out var m) && m != null) return m;

        m = new Material(LitShader) { name = $"~TankOpaque_{key:X8}" };
        SetColor(m, color);
        SetSmoothMetal(m, 0.35f, 0.75f);
        opaqueCache[key] = m;
        return m;
    }

    public static Material Glass(Color color)
    {
        int key = ColorKey(color);
        if (glassCache.TryGetValue(key, out var m) && m != null) return m;

        m = new Material(LitShader) { name = $"~TankGlass_{key:X8}" };
        MakeTransparent(m);
        SetColor(m, color);
        SetSmoothMetal(m, 0.95f, 0.0f);
        glassCache[key] = m;
        return m;
    }

    /// <summary>A fresh, per-tank material for the fluid body.</summary>
    public static Material NewFluid()
    {
        var m = new Material(LitShader) { name = "~TankFluid" };
        MakeTransparent(m);
        SetSmoothMetal(m, 0.8f, 0f);
        return m;
    }

    public static void TintFluid(Material m, FluidDefinition fluid)
    {
        if (m == null || fluid == null) return;
        SetColor(m, fluid.BodyColor);
    }

    // ── URP / Standard plumbing ───────────────────────────────────────────────

    private static void SetColor(Material m, Color c)
    {
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Color")) m.SetColor("_Color", c);
    }

    private static void SetSmoothMetal(Material m, float smoothness, float metallic)
    {
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
        if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smoothness);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
    }

    /// <summary>
    /// Flips a Lit material to alpha-blended. URP needs the keyword, the tag,
    /// the blend factors, the ZWrite flag AND the render queue — set only some
    /// of them and the material silently renders as opaque in a build while
    /// looking correct in the editor.
    /// </summary>
    private static void MakeTransparent(Material m)
    {
        m.SetOverrideTag("RenderType", "Transparent");

        if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);   // 1 = transparent
        if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 0f);       // 0 = alpha
        if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
        if (m.HasProperty("_SrcBlend"))
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        if (m.HasProperty("_DstBlend"))
            m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        if (m.HasProperty("_Mode")) m.SetFloat("_Mode", 3f);         // Standard: Transparent

        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.EnableKeyword("_ALPHABLEND_ON");
        m.DisableKeyword("_ALPHATEST_ON");
        m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
    }

    private static int ColorKey(Color c) =>
        (Mathf.RoundToInt(c.r * 255) << 24) |
        (Mathf.RoundToInt(c.g * 255) << 16) |
        (Mathf.RoundToInt(c.b * 255) << 8) |
        Mathf.RoundToInt(c.a * 255);
}
