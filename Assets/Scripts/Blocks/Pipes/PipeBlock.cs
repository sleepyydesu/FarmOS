// Scripts/Blocks/Pipes/PipeBlock.cs
//
// One cell of pipe. Pipes join their own kind into a network and draw an arm
// toward every neighbour they connect to, so a run reads as a run.
//
// A plain BaseBlock, not a VehiclePart: pipes fold into the construct's merged
// collision like any structural block, which matters because a base can easily
// have hundreds of them. They are still resolvable from a raycast — merged
// collision means you find a block by the hit POINT, which GridSnap.FindBlock
// already does.
using System.Collections.Generic;
using UnityEngine;

public abstract class PipeBlock : BaseBlock
{
    /// <summary>Pipes only ever join a network with the same key. This is what keeps
    /// a fluid line and an item line from ever becoming one network.</summary>
    public abstract string PipeKey { get; }

    [Header("Pipe")]
    [Tooltip("Units per second this pipe can carry. The slowest pipe in a run sets " +
             "the whole run's rate.")]
    [Min(1f)] public float throughput = 200f;

    [Header("Look")]
    [Range(0.08f, 0.6f)] public float pipeRadius = 0.22f;
    public Color pipeColor = new(0.55f, 0.58f, 0.62f);

    [System.NonSerialized] public PipeNetwork network;

    /// <summary>
    /// Directional pipes run along their own local X axis (the rotation you placed
    /// them with) and only join along it — or where a neighbour's axis points
    /// straight into them, which is how corners and T-junctions are made. Placing
    /// two runs side by side therefore no longer welds them into one network.
    /// Item pipes keep the old join-everything behaviour.
    /// </summary>
    public virtual bool Directional => true;

    /// <summary>This pipe's axis in construct cells (±X, ±Y or ±Z).</summary>
    public Vector3Int Axis
    {
        get
        {
            Vector3 a = transform.localRotation * Vector3.right;
            return new Vector3Int(Mathf.RoundToInt(a.x), Mathf.RoundToInt(a.y), Mathf.RoundToInt(a.z));
        }
    }

    public bool AlongAxis(Vector3Int dir)
    {
        Vector3Int a = Axis;
        return dir == a || dir == -a;
    }

    /// <summary>Whether this pipe kind talks to <paramref name="neighbour"/> at all.</summary>
    public abstract bool IsEndpoint(BaseBlock neighbour);

    /// <summary>
    /// Whether this pipe talks to <paramref name="neighbour"/> through the face
    /// it shares with it (<paramref name="dirFromPipe"/> points from this pipe
    /// to the neighbour). Item pipes use this to join only faces with a port.
    /// </summary>
    public virtual bool IsEndpointToward(BaseBlock neighbour, Vector3Int dirFromPipe) => IsEndpoint(neighbour);

    /// <summary>
    /// True when this pipe should draw an arm toward, and network with, the block
    /// in the given construct-local direction.
    /// </summary>
    /// <summary>
    /// Lets a pipe veto (or force) connections — a closed valve says "no" to
    /// every direction. Checked on BOTH sides of a joint so the answer is
    /// symmetric, which the network flood fill relies on.
    /// </summary>
    public virtual bool ConnectsToOverride(Vector3Int dir, out bool result)
    {
        result = false;
        return false;
    }

    /// <summary>Rebuild the visual even if the connections didn't change (a valve's knob turned).</summary>
    public void ForceRefreshVisual()
    {
        ClearVisual();
        RefreshVisual();
    }

    public bool ConnectsTo(Vector3Int dir)
    {
        if (construct == null) return false;
        if (ConnectsToOverride(dir, out bool forced)) return forced;

        BaseBlock n = construct.BlockAt(cell + dir);
        if (n == null) return false;

        if (n is PipeBlock p)
        {
            if (p.PipeKey != PipeKey) return false;
            if (p.ConnectsToOverride(-dir, out bool theirs)) return theirs;
            if (!Directional && !p.Directional) return true;
            return (Directional ? AlongAxis(dir) : true) || (p.Directional && p.AlongAxis(dir));
        }
        return IsEndpointToward(n, dir) && (!Directional || AlongAxis(dir));
    }

    // ── Structural hooks ──────────────────────────────────────────────────────

    public override void OnPlaced()
    {
        base.OnPlaced();
        PipeResolver.MarkDirty(this);
        MarkNeighboursDirty();
    }

    public override void OnRemoved()
    {
        PipeResolver.MarkDirty(construct, PipeKey);
        MarkNeighboursDirty();
        PipeResolver.Detach(this);
        base.OnRemoved();
    }

    /// <summary>
    /// A pipe's own arms depend on what is NEXT to it, so placing or removing a
    /// block changes the look of up to six other pipes. Without this a run grows
    /// new segments that are visually disconnected from the ones already there.
    /// </summary>
    private void MarkNeighboursDirty()
    {
        if (construct == null) return;

        foreach (Vector3Int dir in Construct.CellDirs)
            if (construct.BlockAt(cell + dir) is PipeBlock p && p.PipeKey == PipeKey)
                p.RefreshVisual();
    }

    /// <summary>Called after the network is rebuilt.</summary>
    public virtual void OnNetworkChanged() => RefreshVisual();

    // ══════════════════════════════════════════════════════════════════════════
    //  Procedural look — a hub plus one arm per connection
    // ══════════════════════════════════════════════════════════════════════════

    private Transform visualRoot;
    private readonly List<Vector3Int> builtDirs = new();

    private static readonly List<Vector3Int> scratchDirs = new();

    public void RefreshVisual()
    {
        if (!Application.isPlaying) return;

        scratchDirs.Clear();
        foreach (Vector3Int dir in Construct.CellDirs)
            if (ConnectsTo(dir) || (Directional && AlongAxis(dir))) scratchDirs.Add(dir);
        // ^ a directional pipe always shows both ends of its own axis, so a lone
        //   piece still tells you which way it runs.

        if (SameAsBuilt(scratchDirs)) return;

        builtDirs.Clear();
        builtDirs.AddRange(scratchDirs);
        BuildVisual(builtDirs);
    }

    private bool SameAsBuilt(List<Vector3Int> dirs)
    {
        if (visualRoot == null) return false;
        if (dirs.Count != builtDirs.Count) return false;
        for (int i = 0; i < dirs.Count; i++)
            if (dirs[i] != builtDirs[i]) return false;
        return true;
    }

    /// <summary>The arm directions currently drawn. Read by subclasses that animate them.</summary>
    public IReadOnlyList<Vector3Int> BuiltDirections => builtDirs;

    /// <summary>Root of the generated geometry, in CONSTRUCT space. Null before the first build.</summary>
    protected Transform VisualRoot => visualRoot;

    /// <summary>
    /// What the tube itself is made of. Overridden by the item pipe, which is
    /// translucent so you can watch goods move through it.
    /// </summary>
    protected virtual Material BodyMaterial() => FluidMaterials.Opaque(pipeColor);

    /// <summary>
    /// Called once the hub and arms exist, with everything a subclass needs to
    /// hang its own detail off them. This is where the two pipe kinds stop being
    /// the same object: fluid pipes get banded collars, item pipes get the motes
    /// that make the flow visible.
    /// </summary>
    protected virtual void OnVisualBuilt(List<Vector3Int> dirs, float cellSize, float radius) { }

    /// <summary>
    /// Draw a completely different shape under <see cref="VisualRoot"/>. Return
    /// true to skip the standard hub-and-arms (and <see cref="OnVisualBuilt"/>).
    /// </summary>
    protected virtual bool BuildCustomVisual(List<Vector3Int> dirs, float cellSize, float radius, Material body) => false;

    // ══════════════════════════════════════════════════════════════════════════
    //  Placement ghost — called on the PREFAB, so it may only use its arguments
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Draws what this pipe will look like in a cell, under <paramref name="parent"/>,
    /// all in world space: a straight run along <paramref name="axis"/>.
    /// </summary>
    public virtual void BuildGhost(Transform parent, Vector3 cellCenter, Vector3 axis, Material mat)
    {
        float r = Mathf.Clamp(pipeRadius, 0.08f, 0.6f) * GridSnap.GridSize;
        GhostBox(parent, cellCenter, Quaternion.LookRotation(axis, Mathf.Abs(axis.y) > 0.9f ? Vector3.forward : Vector3.up),
                 new Vector3(r, r, GridSnap.GridSize), mat);
        GhostBox(parent, cellCenter, Quaternion.LookRotation(axis, Mathf.Abs(axis.y) > 0.9f ? Vector3.forward : Vector3.up),
                 Vector3.one * (r * 1.4f), mat);
    }

    public static GameObject GhostBox(Transform parent, Vector3 pos, Quaternion rot, Vector3 size, Material mat)
    {
        var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Object.Destroy(g.GetComponent<Collider>());
        g.transform.SetParent(parent, false);
        g.transform.SetPositionAndRotation(pos, rot);
        g.transform.localScale = size;
        g.GetComponent<MeshRenderer>().sharedMaterial = mat;
        return g;
    }

    private void BuildVisual(List<Vector3Int> dirs)
    {
        ClearVisual();
        HidePrefabVisuals();

        float cellSize = GridSnap.GridSize;
        float r = Mathf.Clamp(pipeRadius, 0.08f, 0.6f) * cellSize;

        var root = new GameObject("~PipeVisual");
        visualRoot = root.transform;
        visualRoot.SetParent(transform, false);
        root.layer = gameObject.layer;

        // Arms are laid out in CONSTRUCT space — the cell directions are, so a
        // pipe placed rotated would otherwise sprout arms at an angle to the run.
        Quaternion inv = Quaternion.Inverse(transform.localRotation);
        visualRoot.localRotation = inv;

        Material mat = BodyMaterial();

        // A subclass with its own shape (the ground-hugging farm pipe) draws it
        // here and skips the standard hub-and-arms.
        if (BuildCustomVisual(dirs, cellSize, r, mat)) return;

        // Hub: always drawn, so a lone pipe is still a visible object.
        AddPart("Hub", Vector3.zero, Vector3.one * (r * 1.35f), mat);

        foreach (Vector3Int d in dirs)
        {
            Vector3 axis = new(d.x, d.y, d.z);
            float len = cellSize * 0.5f;

            Vector3 scale = new(
                d.x != 0 ? len : r,
                d.y != 0 ? len : r,
                d.z != 0 ? len : r);

            AddPart($"Arm{d.x}{d.y}{d.z}", axis * (len * 0.5f), scale, mat);
        }

        OnVisualBuilt(dirs, cellSize, r);
    }

    protected GameObject AddPart(string name, Vector3 localPos, Vector3 scale, Material mat)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;

        var col = go.GetComponent<Collider>();   // the construct provides collision
        if (col != null) Destroy(col);

        go.transform.SetParent(visualRoot, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = scale;
        go.layer = gameObject.layer;
        go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        return go;
    }

    /// <summary>
    /// The prefab's own placeholder mesh is switched off the first time the real
    /// pipe is drawn. Same deal as the tank shell: one generated look at every
    /// shape beats a prefab mesh that can only ever be right for one of them.
    /// </summary>
    private void HidePrefabVisuals()
    {
        foreach (var r in GetComponentsInChildren<Renderer>(true))
        {
            if (r == null) continue;
            if (visualRoot != null && r.transform.IsChildOf(visualRoot)) continue;
            BlockVisuals.Hide(r, transform);   // deactivates too: FishNet re-enables renderers on spawn
        }
    }

    /// <summary>Called before the generated geometry is destroyed. Drop cached references here.</summary>
    protected virtual void OnVisualCleared() { }

    private void ClearVisual()
    {
        OnVisualCleared();
        if (visualRoot == null) return;
        if (Application.isPlaying) Destroy(visualRoot.gameObject);
        else DestroyImmediate(visualRoot.gameObject);
        visualRoot = null;
    }

    private void OnDestroy() => ClearVisual();
}
