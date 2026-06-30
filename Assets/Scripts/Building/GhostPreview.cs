// Scripts/Building/GhostPreview.cs
using UnityEngine;
using System.Collections.Generic;

public class GhostPreview : MonoBehaviour
{
    public static GhostPreview Instance { get; private set; }

    [Header("Materials")]
    public Material validMaterial;
    public Material invalidMaterial;
    public Material deleteMaterial;

    private List<GameObject> ghosts = new();

    void Awake() => Instance = this;

    // placement — uniform rotation
    public void UpdatePreview(GameObject prefab,
                              Vector3[] positions,
                              Quaternion rotation,
                              bool isValid)
    {
        ClearGhosts();
        Material mat = isValid ? validMaterial : invalidMaterial;
        foreach (var pos in positions)
            Spawn(prefab, pos, rotation, mat, false);
    }

    public void UpdateSinglePreview(GameObject prefab,
                                    Vector3 pos,
                                    Quaternion rot,
                                    bool isValid)
    {
        UpdatePreview(prefab, new[] { pos }, rot, isValid);
    }

    // deletion — each block uses its own rotation
    // ghost is slightly scaled down so it's visible on top of existing blocks
    public void UpdateDeletePreview(List<BaseBlock> blocks)
    {
        ClearGhosts();
        if (blocks == null || blocks.Count == 0) return;

        Material mat = deleteMaterial != null ? deleteMaterial : invalidMaterial;
        foreach (var block in blocks)
        {
            if (block == null) continue;
            Spawn(null,
                  block.transform.position,
                  block.transform.rotation,
                  mat,
                  true);  // isDelete = true → scale slightly larger so visible
        }
    }

    void Spawn(GameObject prefab, Vector3 pos, Quaternion rot,
               Material mat, bool isDelete)
    {
        GameObject g;

        if (prefab != null && !isDelete)
        {
            g = Instantiate(prefab, pos, rot);
        }
        else
        {
            g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.transform.SetPositionAndRotation(pos, rot);
            // scale slightly LARGER than GridSize so it's visible through the block
            g.transform.localScale = Vector3.one
                                   * GridSnap.GridSize
                                   * (isDelete ? 1.02f : 0.99f);
        }

        // strip physics and scripts — purely visual
        foreach (var c in g.GetComponentsInChildren<Collider>())
            c.enabled = false;
        foreach (var r in g.GetComponentsInChildren<Rigidbody>())
            Destroy(r);
        foreach (var s in g.GetComponentsInChildren<MonoBehaviour>())
            Destroy(s);

        // apply material to every renderer
        foreach (var mr in g.GetComponentsInChildren<MeshRenderer>())
        {
            var mats = new Material[mr.materials.Length];
            for (int i = 0; i < mats.Length; i++) mats[i] = mat;
            mr.materials = mats;
        }

        ghosts.Add(g);
    }

    public void ClearGhosts()
    {
        foreach (var g in ghosts)
            if (g != null) Destroy(g);
        ghosts.Clear();
    }

    void OnDisable() => ClearGhosts();
}