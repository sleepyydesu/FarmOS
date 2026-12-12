// Scripts/Blocks/Storage/ItemPortArt.cs
//
// THE item port. One model (Resources/FarmArt/ItemPort, from Farm.blend) used
// everywhere items go in or out through a pipe: the Hatch Chest's four sides,
// the Vault Hatch, and the Drone Pod. A player learns one shape: blue square
// collar, dark socket the 0.28 m glass tube fits into, a light underneath that
// shows what the port is doing.
//
// Blocks that only have ports on SOME faces implement IItemPortFaces, and an
// item pipe only joins a face that actually has a port on it. That is what
// makes the port mean something: no more pipes connecting to the blank side of
// a vault, or to a drone pod whose port is facing the other way.
using UnityEngine;

/// <summary>Blocks whose item ports are only on certain faces.</summary>
public interface IItemPortFaces
{
    /// <summary>True when this block has an item port on the face pointing along <paramref name="constructDir"/> (construct cells).</summary>
    bool HasItemPortToward(Vector3Int constructDir);
}

public static class ItemPortArt
{
    public const string Model = "ItemPort";

    /// <summary>How far in from the cell boundary the port's origin sits, so its front is flush with the boundary.</summary>
    public const float FaceInset = 0.03f;

    static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");
    static readonly int BaseId = Shader.PropertyToID("_BaseColor");

    /// <summary>
    /// Puts a port on a block face. <paramref name="localOutward"/> is the face
    /// normal in the block's local space; the port sits on that face, centred.
    /// Returns null if the model is missing (the caller keeps its placeholder).
    /// </summary>
    public static GameObject Spawn(Transform block, Vector3 localOutward, float scale = 1f, Vector3 localOffset = default)
    {
        Vector3 n = localOutward.normalized;
        Vector3 localPos = n * (GridSnap.GridSize * 0.5f - FaceInset) + localOffset;
        Quaternion localRot = Quaternion.LookRotation(n, Mathf.Abs(n.y) > 0.9f ? Vector3.forward : Vector3.up);

        GameObject g = FarmArt.Spawn(Model, block, block.TransformPoint(localPos), block.rotation * localRot,
                                     Vector3.one * scale, block.gameObject.layer);
        if (g != null) g.name = "~Port";
        return g;
    }

    /// <summary>
    /// Tints the status light: blue = accepting (Auto/Pull), orange = sending
    /// (Push), dim red = closed.
    /// </summary>
    public static void SetMode(GameObject port, ChestAccessBlock.AccessMode mode)
    {
        if (port == null) return;
        Transform light = port.transform.Find("Light");
        if (light == null) return;
        var r = light.GetComponent<Renderer>();
        if (r == null) return;

        Color c = mode switch
        {
            ChestAccessBlock.AccessMode.Push   => new Color(1f, 0.55f, 0.15f),
            ChestAccessBlock.AccessMode.Closed => new Color(0.5f, 0.08f, 0.06f),
            _                                  => new Color(0.30f, 0.80f, 1f),
        };
        var mpb = new MaterialPropertyBlock();
        r.GetPropertyBlock(mpb);
        mpb.SetColor(BaseId, c);
        mpb.SetColor(EmissionId, mode == ChestAccessBlock.AccessMode.Closed ? Color.black : c * 1.8f);
        r.SetPropertyBlock(mpb);   // the light's material is the emissive Drone_Glow (remapped on import)
    }

    /// <summary>A block's local face normal, as a direction in its construct's cells.</summary>
    public static Vector3Int ConstructDir(BaseBlock block, Vector3 localNormal)
    {
        Vector3 d = block.transform.localRotation * localNormal;
        return new Vector3Int(Mathf.RoundToInt(d.x), Mathf.RoundToInt(d.y), Mathf.RoundToInt(d.z));
    }
}
