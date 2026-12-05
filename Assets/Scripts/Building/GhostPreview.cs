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

        // A sprinkler stands on its valve's outlet, well below its own cell —
        // let it draw itself where it will really be.
        var sprinkler = prefab != null ? prefab.GetComponent<SprinklerBlock>() : null;
        if (sprinkler != null)
        {
            var root = new GameObject("SprinklerGhost");
            ghosts.Add(root);
            foreach (var pos in positions) sprinkler.BuildGhost(root.transform, pos, mat);
            return;
        }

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

    /// <summary>
    /// Pipes: the prefab draws its own ghost per cell (a straight run along the
    /// axis it will be placed with, at the height it will really sit — on the
    /// ground for irrigation pipe).
    /// </summary>
    public void UpdatePipePreview(PipeBlock prefab, Vector3[] cellCenters, Vector3 axisWorld, bool isValid)
    {
        ClearGhosts();
        if (prefab == null || cellCenters == null) return;
        Material mat = isValid ? validMaterial : invalidMaterial;

        var root = new GameObject("PipeGhost");
        ghosts.Add(root);
        foreach (Vector3 c in cellCenters) prefab.BuildGhost(root.transform, c, axisWorld, mat);
    }

    // Deletion — a copy of each block's REAL shape (its visible meshes), slightly
    // enlarged so it shows over the block. Falls back to a cube for a block that
    // draws nothing itself (e.g. a tank wall whose shell lives on another block).
    public void UpdateDeletePreview(List<BaseBlock> blocks)
    {
        ClearGhosts();
        if (blocks == null || blocks.Count == 0) return;

        Material mat = deleteMaterial != null ? deleteMaterial : invalidMaterial;
        foreach (var block in blocks)
        {
            if (block == null) continue;
            // Multiblocks (tanks, vaults) draw one shell for the whole group from
            // one block — copying it would preview the whole tank for one cell.
            if (block is MultiblockBlock || !SpawnShapeCopy(block, mat))
                Spawn(null, block.transform.position, block.transform.rotation, mat, true);
        }
    }

    bool SpawnShapeCopy(BaseBlock block, Material mat)
    {
        Vector3 center = block.transform.position;
        bool any = false;
        foreach (var mr in block.GetComponentsInChildren<MeshRenderer>(false))
        {
            if (!mr.enabled) continue;
            var mf = mr.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;

            var g = new GameObject("DeleteGhost");
            Transform t = mr.transform;
            g.transform.SetPositionAndRotation(center + (t.position - center) * 1.03f, t.rotation);
            g.transform.localScale = t.lossyScale * 1.03f;
            g.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
            var r = g.AddComponent<MeshRenderer>();
            var mats = new Material[Mathf.Max(1, mf.sharedMesh.subMeshCount)];
            for (int i = 0; i < mats.Length; i++) mats[i] = mat;
            r.sharedMaterials = mats;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ghosts.Add(g);
            any = true;
        }
        return any;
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