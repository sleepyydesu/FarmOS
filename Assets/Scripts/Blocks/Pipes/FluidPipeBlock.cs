// Scripts/Blocks/Pipes/FluidPipeBlock.cs
//
// Vacuum pipe for fluids — Scrap Mechanic style: a square GLASS tube with a
// chunky flange at the joints, so you can watch the fluid inside. Joins other
// fluid pipes (including irrigation pipe) into a network and talks to tank
// ports and pumps.
//
// Look, per cell:
//   • the tube is OPEN-ENDED glass (no end faces), and a straight piece is ONE
//     tube from edge to edge — so a run reads as one continuous pipe instead of
//     boxes with lines where they meet;
//   • a flange model (Resources/FarmArt/PipeFlange) once per joint and at open
//     ends / where it meets a port (irrigation pipe has none between pieces,
//     and rises to a vacuum pipe or port through an elbow);
//   • a junction box only at corners and T's;
//   • a fluid core inside, tinted with what the run carries, and bubbles that
//     travel the way the fluid actually flows — from the tank or pump toward
//     where it's going (FluidPipeNetwork.FlowThrough).
using System.Collections.Generic;
using UnityEngine;

public class FluidPipeBlock : PipeBlock
{
    public const string Key = "FluidPipe";

    [Header("Pipe look")]
    [Tooltip("Flange colour (used only if the Blender flange model is missing).")]
    public Color collarColor = new(0.98f, 0.60f, 0.12f);

    [Tooltip("Junction box at corners and T's.")]
    public Color hubColor = new(0.30f, 0.32f, 0.36f);

    [Header("Glass")]
    [Tooltip("Glass tint of the tube — see-through, so you can watch the fluid.")]
    public Color glassColor = new(0.70f, 0.84f, 0.92f, 0.28f);

    [Tooltip("Outer width of the square glass tube (m).")]
    public float tubeWidth = 0.28f;

    public override string PipeKey => Key;

    // Ports and pumps only. A pipe that is also an endpoint (an irrigation valve)
    // is reached as a pipe, never as an endpoint.
    public override bool IsEndpoint(BaseBlock neighbour) =>
        neighbour is IFluidPipeEndpoint && neighbour is not PipeBlock;

    private void Reset()
    {
        throughput = 300f;
        pipeRadius = 0.18f;
    }

    protected override Material BodyMaterial() => FluidMaterials.Glass(glassColor);

    // ── Overridable geometry (irrigation pipe lies on the ground) ─────────────
    protected virtual string FlangeModel => "PipeFlange";
    protected virtual float Width => tubeWidth;
    protected virtual float FlangeScale => 1f;

    /// <summary>The coloured fluid core and bubbles. Item pipes show their parcels instead.</summary>
    protected virtual bool ShowFluidCore => true;

    /// <summary>Where the pipe passes through the middle of its cell (world).</summary>
    protected virtual Vector3 CenterPoint() => transform.position;

    /// <summary>Where the pipe leaves the cell in direction d (world).</summary>
    protected virtual Vector3 EdgePoint(Vector3Int d) => transform.position + WorldDir(d) * GridSnap.GridSize * 0.5f;

    /// <summary>
    /// The path the tube takes from the centre toward direction d, as world
    /// points from the centre to the cell edge. Straight by default; irrigation
    /// pipe adds an elbow where it rises to meet a vacuum pipe or port.
    /// </summary>
    protected virtual void ArmPoints(Vector3Int d, Vector3 center, List<Vector3> into)
    {
        into.Add(center);
        into.Add(EdgePoint(d));
    }

    /// <summary>
    /// Flange at the end in direction d? Vacuum pipe: once per joint (drawn by
    /// the piece on the +X/+Y/+Z side of it), and at every open end or port.
    /// </summary>
    protected virtual bool FlangeAt(Vector3Int d)
    {
        bool joined = ConnectsTo(d);
        if (joined && Neighbour(d) is PipeBlock other)
            return other is FluidPipeBlock && !(other is FarmPipeBlock) && (d.x > 0 || d.y > 0 || d.z > 0);
        return true;
    }

    /// <summary>What sits at the centre: nothing on a straight run, a junction box otherwise.</summary>
    protected virtual void DrawCenter(Vector3 center, List<Vector3Int> dirs)
    {
        if (IsStraight(dirs)) return;
        WorldBox("Junction", center, Quaternion.LookRotation(WorldDir(Axis)), Vector3.one * Width * 1.35f,
                 FluidMaterials.Opaque(hubColor));
    }

    /// <summary>Called after the visual is built (irrigation sets its trigger here).</summary>
    protected virtual void AfterBuild(Vector3 center) { }

    // ══════════════════════════════════════════════════════════════════════════
    //  Visual
    // ══════════════════════════════════════════════════════════════════════════

    protected override bool BuildCustomVisual(List<Vector3Int> dirs, float cellSize, float radius, Material body)
    {
        BeginFluidLook();
        Vector3 center = CenterPoint();
        armLocal.Clear();
        var arms = new Dictionary<Vector3Int, List<Vector3>>();
        foreach (Vector3Int d in dirs)
        {
            var pts = new List<Vector3>();
            ArmPoints(d, center, pts);
            arms[d] = pts;
            var local = new List<Vector3>(pts.Count);
            foreach (Vector3 w in pts) local.Add(VisualRoot.InverseTransformPoint(w));
            armLocal[d] = local;
        }
        centerLocal = VisualRoot.InverseTransformPoint(center);

        if (IsStraight(dirs) && arms[dirs[0]].Count == 2 && arms[dirs[1]].Count == 2 &&
            OnLine(arms[dirs[0]][1], arms[dirs[1]][1], center))
        {
            Tube(arms[dirs[0]][1], arms[dirs[1]][1]);        // one piece, edge to edge: no seam
        }
        else
        {
            foreach (Vector3Int d in dirs)
            {
                List<Vector3> pts = arms[d];
                for (int i = 0; i + 1 < pts.Count; i++) Tube(pts[i], pts[i + 1]);
                for (int i = 1; i + 1 < pts.Count; i++) Bend(pts[i]);   // elbow fitting
            }
        }

        foreach (Vector3Int d in dirs)
        {
            List<Vector3> pts = arms[d];
            if (FlangeAt(d)) Flange(pts[pts.Count - 2], pts[pts.Count - 1]);
        }

        DrawCenter(center, dirs);

        // Bubbles: travel the flow path in → centre → out (see LateUpdate).
        for (int i = 0; i < (ShowFluidCore ? 3 : 0); i++)
            bubbles.Add(WorldBox("Bubble", center, Quaternion.identity, Vector3.one * Width * 0.5f,
                                 FluidMaterials.Opaque(new Color(0.9f, 0.97f, 1f))).transform);

        AfterBuild(center);
        RefreshFluidLook(true);
        return true;
    }

    protected Vector3 WorldDir(Vector3Int d) =>
        construct != null ? construct.transform.TransformDirection((Vector3)d) : (Vector3)d;

    protected static bool IsStraight(List<Vector3Int> dirs) => dirs.Count == 2 && dirs[0] == -dirs[1];

    private static bool OnLine(Vector3 a, Vector3 b, Vector3 p)
    {
        Vector3 ab = b - a;
        float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(1e-5f, ab.sqrMagnitude));
        return Vector3.Distance(a + ab * t, p) < 0.035f;
    }

    /// <summary>Open-ended glass tube from a to b (world), with a fluid core inside.</summary>
    protected void Tube(Vector3 a, Vector3 b)
    {
        Vector3 seg = b - a;
        float len = seg.magnitude;
        if (len < 0.01f) return;
        Vector3 dir = seg / len;
        Quaternion rot = Quaternion.LookRotation(dir, Mathf.Abs(dir.y) > 0.9f ? Vector3.forward : Vector3.up);
        Vector3 mid = a + seg * 0.5f;

        GameObject g = WorldBox("Glass", mid, rot, new Vector3(Width, Width, len), BodyMaterial());
        g.GetComponent<MeshFilter>().sharedMesh = OpenTubeMesh;
        g.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        if (!ShowFluidCore) return;
        GameObject core = WorldBox("Core", mid, rot, new Vector3(Width * 0.55f, Width * 0.55f, len), coreMat);
        core.GetComponent<MeshFilter>().sharedMesh = OpenTubeMesh;
        core.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        cores.Add(core.GetComponent<MeshRenderer>());
    }

    /// <summary>Flange at the end of the arm center→edge, sitting just inside the cell boundary.</summary>
    protected void Flange(Vector3 center, Vector3 edge)
    {
        Vector3 seg = edge - center;
        if (seg.sqrMagnitude < 1e-4f) return;
        Vector3 dir = seg.normalized;
        Quaternion rot = Quaternion.LookRotation(dir, Mathf.Abs(dir.y) > 0.9f ? Vector3.forward : Vector3.up);
        Vector3 pos = edge - dir * 0.03f;
        float s = FlangeScale * (Width / 0.28f);
        if (FarmArt.Spawn(FlangeModel, VisualRoot, pos, rot, Vector3.one * s, gameObject.layer) == null)
            WorldBox("Flange", pos, rot, new Vector3(Width * 1.6f, Width * 1.6f, 0.06f), FluidMaterials.Opaque(collarColor));
    }

    /// <summary>Elbow fitting where an arm changes direction.</summary>
    protected void Bend(Vector3 at) =>
        WorldBox("Bend", at, Quaternion.identity, Vector3.one * Width * 1.18f, FluidMaterials.Opaque(hubColor));

    /// <summary>A cube under the visual root, placed in world space.</summary>
    protected GameObject WorldBox(string name, Vector3 worldPos, Quaternion worldRot, Vector3 worldScale, Material mat)
    {
        GameObject g = AddPart(name, Vector3.zero, Vector3.one, mat);
        g.transform.SetPositionAndRotation(worldPos, worldRot);
        Vector3 ps = g.transform.parent.lossyScale;
        g.transform.localScale = new Vector3(worldScale.x / ps.x, worldScale.y / ps.y, worldScale.z / ps.z);
        return g;
    }

    // ── Open-ended, double-sided square tube along Z (unit size) ─────────────
    private static Mesh openTube;
    private static Mesh OpenTubeMesh
    {
        get
        {
            if (openTube != null) return openTube;
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var t = new List<int>();
            Vector3[] faceNormals = { Vector3.up, Vector3.down, Vector3.right, Vector3.left };
            foreach (Vector3 fn in faceNormals)
            {
                Vector3 u = fn == Vector3.up || fn == Vector3.down ? Vector3.right : Vector3.up;
                Vector3 c = fn * 0.5f;
                Vector3[] q = { c - u * 0.5f + Vector3.back * 0.5f, c + u * 0.5f + Vector3.back * 0.5f,
                                c + u * 0.5f + Vector3.forward * 0.5f, c - u * 0.5f + Vector3.forward * 0.5f };
                for (int side = 0; side < 2; side++)           // outside, then inside (double-sided glass)
                {
                    int b = v.Count;
                    Vector3 nn = side == 0 ? fn : -fn;
                    foreach (Vector3 p in q) { v.Add(p); n.Add(nn); }
                    bool flip = Vector3.Dot(Vector3.Cross(q[1] - q[0], q[2] - q[0]), nn) > 0f;
                    if (flip) { t.Add(b); t.Add(b + 2); t.Add(b + 1); t.Add(b); t.Add(b + 3); t.Add(b + 2); }
                    else      { t.Add(b); t.Add(b + 1); t.Add(b + 2); t.Add(b); t.Add(b + 2); t.Add(b + 3); }
                }
            }
            openTube = new Mesh { name = "~OpenTube" };
            openTube.SetVertices(v);
            openTube.SetNormals(n);
            openTube.SetTriangles(t, 0);
            openTube.RecalculateBounds();
            return openTube;
        }
    }

    // ── Fluid inside ─────────────────────────────────────────────────────────
    private readonly List<MeshRenderer> cores = new();
    private readonly List<Transform> bubbles = new();
    private readonly Dictionary<Vector3Int, List<Vector3>> armLocal = new();
    private readonly List<Vector3> path = new();      // in-edge → centre → out-edge, visual-root space
    private Vector3 centerLocal;
    private Material coreMat;
    private float nextCheck;
    private FluidDefinition shownFluid;
    private bool flowing, hasPath;
    private float pathLength;

    protected void BeginFluidLook()
    {
        cores.Clear();
        bubbles.Clear();
        coreMat = FluidMaterials.NewFluid();
    }

    protected override void OnVisualCleared() { cores.Clear(); bubbles.Clear(); armLocal.Clear(); path.Clear(); }

    private void LateUpdate()
    {
        if (cores.Count == 0) return;
        if (Time.time >= nextCheck) { nextCheck = Time.time + 0.3f; RefreshFluidLook(false); }

        bool show = flowing && hasPath && pathLength > 1e-4f;
        for (int i = 0; i < bubbles.Count; i++)
        {
            Transform t = bubbles[i];
            if (t == null) continue;
            if (t.gameObject.activeSelf != show) t.gameObject.SetActive(show);
            if (!show) continue;

            // ~1.5 m/s, evenly spaced; continuous across pieces because every
            // piece's path runs edge to edge in the same direction.
            float s = Mathf.Repeat(Time.time * 1.5f + i * pathLength / bubbles.Count, pathLength);
            t.localPosition = PointAlong(s);
        }
    }

    private Vector3 PointAlong(float s)
    {
        for (int i = 0; i + 1 < path.Count; i++)
        {
            float len = Vector3.Distance(path[i], path[i + 1]);
            if (s <= len || i + 2 == path.Count) return Vector3.Lerp(path[i], path[i + 1], len > 1e-4f ? s / len : 0f);
            s -= len;
        }
        return centerLocal;
    }

    private void BuildPath(Vector3Int inDir, Vector3Int outDir)
    {
        path.Clear();
        if (armLocal.TryGetValue(inDir, out var inArm))
            for (int i = inArm.Count - 1; i >= 1; i--) path.Add(inArm[i]);
        path.Add(centerLocal);
        if (armLocal.TryGetValue(outDir, out var outArm))
            for (int i = 1; i < outArm.Count; i++) path.Add(outArm[i]);
        pathLength = 0f;
        for (int i = 0; i + 1 < path.Count; i++) pathLength += Vector3.Distance(path[i], path[i + 1]);
    }

    /// <summary>
    /// Reads the run's endpoints (state every peer has: tank contents are synced)
    /// to decide what colour the core is, whether anything is moving, and which way.
    /// </summary>
    protected void RefreshFluidLook(bool force)
    {
        FluidDefinition fluid = null;
        bool giver = false, taker = false;
        if (network is FluidPipeNetwork net)
        {
            foreach (IFluidPipeEndpoint ep in net.Endpoints)
            {
                IFluidContainer c = ep?.FluidEndpoint;
                if (c == null) continue;
                if (c.Fluid != null && !c.IsEmpty())
                {
                    fluid ??= c.Fluid;
                    if (ep.PipeCanGive) giver = true;
                }
                // A dedicated taker (an open valve feeding a sprinkler) counts as
                // drawing even while its buffer is momentarily full: it empties
                // every few seconds, so the line reads as steadily flowing.
                if (ep.PipeCanTake && !ep.PipeCanGive) taker = true;
                else if (ep.PipeCanTake && ep.PipeCanGive && c.Room() > 0.01f && (c.Fluid == null || c.IsEmpty())) taker = true;
            }

            hasPath = net.FlowThrough(this, out Vector3Int inDir, out Vector3Int outDir);
            if (hasPath) BuildPath(inDir, outDir);
        }
        else hasPath = false;

        flowing = fluid != null && giver && taker;
        if (!force && fluid == shownFluid) return;
        shownFluid = fluid;
        // SetActive, not .enabled: FishNet switches renderers back on for the host.
        foreach (var r in cores) if (r != null) r.gameObject.SetActive(fluid != null);
        if (fluid != null && coreMat != null) FluidMaterials.TintFluid(coreMat, fluid);
    }

    // ── Placement ghost (on the prefab) ──────────────────────────────────────
    public override void BuildGhost(Transform parent, Vector3 cellCenter, Vector3 axis, Material mat)
    {
        Quaternion rot = Quaternion.LookRotation(axis, Mathf.Abs(axis.y) > 0.9f ? Vector3.forward : Vector3.up);
        GhostBox(parent, cellCenter, rot, new Vector3(tubeWidth, tubeWidth, GridSnap.GridSize), mat);
        for (int s = -1; s <= 1; s += 2)
            GhostBox(parent, cellCenter + axis * s * 0.47f, rot, new Vector3(tubeWidth * 1.6f, tubeWidth * 1.6f, 0.06f), mat);
    }
}
