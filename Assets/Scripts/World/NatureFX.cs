// Scripts/World/NatureFX.cs
// Lightweight "explode into chunks" burst used when trees fall and rocks break.
// Spawns short-lived primitive debris with physics. Placeholder VFX — swap for a
// particle system / real chunk meshes later.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public static class NatureFX
{
    private static readonly Dictionary<Color, Material> _mats = new();

    /// <summary>Spawn a burst of physics debris chunks at a point.</summary>
    public static void Burst(Vector3 center, Color color,
                             int count = 8, float size = 0.35f,
                             float force = 4.5f, float life = 4f)
    {
        Material mat = GetMat(color);
        int ignoreRaycast = LayerMask.NameToLayer("Ignore Raycast");

        for (int i = 0; i < count; i++)
        {
            var chunk = GameObject.CreatePrimitive(PrimitiveType.Cube);
            chunk.name  = "DebrisChunk";
            chunk.layer = ignoreRaycast; // don't block the interaction raycast

            float s = size * Random.Range(0.6f, 1.3f);
            chunk.transform.localScale = Vector3.one * s;
            chunk.transform.position   = center + Random.insideUnitSphere * 0.5f;
            chunk.transform.rotation   = Random.rotation;

            var rend = chunk.GetComponent<MeshRenderer>();
            rend.sharedMaterial    = mat;
            rend.shadowCastingMode = ShadowCastingMode.Off;

            var rb = chunk.AddComponent<Rigidbody>();
            rb.mass = 0.2f;
            Vector3 dir = (Vector3.up * 0.8f + Random.insideUnitSphere).normalized;
            rb.AddForce(dir * force, ForceMode.VelocityChange);
            rb.AddTorque(Random.insideUnitSphere * force, ForceMode.VelocityChange);

            Object.Destroy(chunk, life * Random.Range(0.7f, 1f));
        }
    }

    private static Material GetMat(Color c)
    {
        if (_mats.TryGetValue(c, out var m) && m != null) return m;

        Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        m = new Material(shader);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Color"))     m.SetColor("_Color", c);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.1f);
        _mats[c] = m;
        return m;
    }
}
