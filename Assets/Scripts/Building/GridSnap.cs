// Scripts/Building/GridSnap.cs
//
// Grid maths and placement resolution.
//
// The resolution half of this file was rewritten for the construct rework. It
// used to answer "where does the block go?" purely in world space, which meant
// the server then had to rediscover the target body with physics queries — and
// got it wrong whenever the creation moved between the click and the RPC.
// Now it answers with a CONSTRUCT plus an integer CELL, which is unambiguous,
// free to validate, and cheap to send over the wire.
//
// The rotation helpers below are unchanged.
using System.Collections.Generic;
using UnityEngine;

public static class GridSnap
{
    public static float GridSize = 1f;

    static int blockLayer = -1;

    /// <summary>Cached index of the "Block" layer.</summary>
    public static int BlockLayer
    {
        get
        {
            if (blockLayer < 0) blockLayer = LayerMask.NameToLayer("Block");
            return blockLayer;
        }
    }

    public static Vector3 Snap(Vector3 p)
    {
        return new Vector3(
            Mathf.Round(p.x / GridSize) * GridSize,
            Mathf.Round(p.y / GridSize) * GridSize,
            Mathf.Round(p.z / GridSize) * GridSize);
    }

    public static Vector3Int WorldToGrid(Vector3 p)
    {
        return new Vector3Int(
            Mathf.RoundToInt(p.x / GridSize),
            Mathf.RoundToInt(p.y / GridSize),
            Mathf.RoundToInt(p.z / GridSize));
    }

    public static Vector3 GridToWorld(Vector3Int g)
        => new Vector3(g.x * GridSize, g.y * GridSize, g.z * GridSize);

    // ══════════════════════════════════════════════════════════════════════════
    //  Placement resolution
    // ══════════════════════════════════════════════════════════════════════════

    public static PlacementInfo GetPlacementInfo(RaycastHit hit, int buildPlaneStep)
    {
        Construct construct = Construct.FromCollider(hit.collider);

        // ── Lift platform: build on the LIFT'S grid, at any height ────────────
        if (construct == null && hit.collider.gameObject.layer == BlockLayer)
        {
            LiftController lift = hit.collider.GetComponentInParent<LiftController>();
            if (lift != null && lift.IsBuildSurface(hit.collider))
                return LiftPlacement(hit, lift, buildPlaneStep);
        }

        if (construct != null)
            return ConstructPlacement(hit, construct, buildPlaneStep);

        // ── Open world: snap to the world grid ────────────────────────────────
        Vector3 dominantNormal = GetDominantWorldAxis(hit.normal);
        Vector3 snappedPos = Snap(hit.point + dominantNormal * (GridSize * 0.5f));
        GetWorldBuildPlaneAxes(buildPlaneStep, out Vector3 worldAxisA, out Vector3 worldAxisB);

        return new PlacementInfo
        {
            construct = null,
            cell = WorldToGrid(snappedPos),
            localRotation = Quaternion.identity,
            position = snappedPos,
            rotation = Quaternion.identity,
            faceNormal = dominantNormal,
            faceDir = WorldToGrid(dominantNormal),
            faceRight = worldAxisA,
            faceUp = worldAxisB,
            onBlock = false,
            hitBlock = null
        };
    }

    static PlacementInfo LiftPlacement(RaycastHit hit, LiftController lift, int buildPlaneStep)
    {
        Vector3 dominantNormal = GetDominantWorldAxis(hit.normal);
        Vector3 outward = hit.point + dominantNormal * (GridSize * 0.5f);
        GetWorldBuildPlaneAxes(buildPlaneStep,
                               out Vector3 liftAxisA, out Vector3 liftAxisB);

        Vector3 pos = lift.BuildCell(outward, dominantNormal);

        return new PlacementInfo
        {
            construct = null,
            cell = WorldToGrid(pos),
            localRotation = Quaternion.identity,
            position = pos,
            rotation = Quaternion.identity,
            faceNormal = dominantNormal,
            faceDir = WorldToGrid(dominantNormal),
            faceRight = liftAxisA,
            faceUp = liftAxisB,
            onBlock = true,
            hitBlock = null,
            lift = lift
        };
    }

    /// <summary>
    /// Placement against an existing construct. Everything here is solved in
    /// the construct's own integer grid, so a moving, rotated vehicle behaves
    /// exactly like a base sitting still.
    /// </summary>
    static PlacementInfo ConstructPlacement(RaycastHit hit, Construct construct,
                                            int buildPlaneStep)
    {
        BaseBlock hitBlock = construct.BlockFromHit(hit);

        // ── Aiming at a flush mount (bearing) ────────────────────────────────
        // Clicking a bearing means "put this on the bearing": the target is the
        // mount's own child construct, cell (0,0,0). That is the placement-time
        // split that makes the thing on the disc genuinely turn with it.
        if (hitBlock is MountJointBlock flush && flush.IsFlushMount)
            return MountPlacement(flush, buildPlaneStep);

        Vector3Int faceDir;
        Vector3Int targetCell;

        if (hitBlock != null)
        {
            Vector3 localNormal = construct.transform.InverseTransformDirection(hit.normal);
            faceDir = WorldToGrid(GetDominantWorldAxis(localNormal));
            targetCell = hitBlock.cell + faceDir;
        }
        else
        {
            // Hit the construct's merged collision but not a known cell (an edge
            // case at seams). Fall back to the cell the ray is pointing into.
            targetCell = construct.EmptyCellFromHit(hit);
            Vector3 localNormal = construct.transform.InverseTransformDirection(hit.normal);
            faceDir = WorldToGrid(GetDominantWorldAxis(localNormal));
        }

        // A mount already owns this face — route the block onto it instead of
        // into the chassis, so it ends up on the moving side of the joint.
        if (hitBlock != null)
        {
            MountJointBlock onFace = construct.MountOnFace(hitBlock.cell, faceDir);
            if (onFace != null) return MountPlacement(onFace, buildPlaneStep);
        }

        Quaternion worldRot = construct.transform.rotation;
        GetConstructBuildPlaneAxes(construct.transform, buildPlaneStep,
                                   out Vector3 axisA, out Vector3 axisB);

        return new PlacementInfo
        {
            construct = construct,
            cell = targetCell,
            localRotation = Quaternion.identity,
            position = construct.CellToWorld(targetCell),
            rotation = worldRot,
            faceNormal = construct.transform.TransformDirection(faceDir).normalized,
            faceDir = faceDir,
            faceRight = axisA,
            faceUp = axisB,
            onBlock = true,
            hitBlock = hitBlock
        };
    }

    /// <summary>Placement onto a bearing/suspension's child side.</summary>
    static PlacementInfo MountPlacement(MountJointBlock mount, int buildPlaneStep)
    {
        Construct frame = mount.construct;
        Transform frameT = frame != null ? frame.transform : mount.transform;

        GetConstructBuildPlaneAxes(frameT, buildPlaneStep,
                                   out Vector3 axisA, out Vector3 axisB);

        return new PlacementInfo
        {
            construct = null,          // resolved to the child construct on the server
            mount = mount,
            cell = Vector3Int.zero,    // the child construct's origin IS the disc cell
            localRotation = Quaternion.identity,
            position = mount.ChildCellCenter,
            rotation = frameT.rotation,
            faceNormal = mount.MountAxis,
            faceDir = Vector3Int.up,
            faceRight = axisA,
            faceUp = axisB,
            onBlock = true,
            hitBlock = mount
        };
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Drag volumes
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// The rectangle of CELLS a drag covers, in the target construct's grid (or
    /// the world grid when building on terrain). Integer maths throughout —
    /// there is no float drift to re-snap away afterwards.
    /// </summary>
    public static Vector3Int[] GetDragCells(PlacementInfo info, Vector3 cursorPos,
                                            float maxExtent)
    {
        // A mount's child cell is a single slot; dragging across it is meaningless.
        if (info.mount != null) return new[] { info.cell };

        Vector3 diff = cursorPos - info.position;

        int stepsA = Mathf.RoundToInt(
            Mathf.Clamp(Vector3.Dot(diff, info.faceRight), -maxExtent, maxExtent) / GridSize);
        int stepsB = Mathf.RoundToInt(
            Mathf.Clamp(Vector3.Dot(diff, info.faceUp), -maxExtent, maxExtent) / GridSize);

        // The world-space plane axes, expressed as integer grid directions.
        Vector3Int dirA = LocalCellDir(info, info.faceRight);
        Vector3Int dirB = LocalCellDir(info, info.faceUp);

        int minA = Mathf.Min(0, stepsA), maxA = Mathf.Max(0, stepsA);
        int minB = Mathf.Min(0, stepsB), maxB = Mathf.Max(0, stepsB);

        var list = new List<Vector3Int>((maxA - minA + 1) * (maxB - minB + 1));

        for (int i = minA; i <= maxA; i++)
            for (int j = minB; j <= maxB; j++)
                list.Add(info.cell + dirA * i + dirB * j);

        return list.ToArray();
    }

    /// <summary>A world direction as an integer step in the target's grid.</summary>
    static Vector3Int LocalCellDir(PlacementInfo info, Vector3 worldDir)
    {
        Vector3 local = info.construct != null
            ? info.construct.transform.InverseTransformDirection(worldDir)
            : worldDir;

        return WorldToGrid(GetDominantWorldAxis(local));
    }

    /// <summary>World centre of a cell in the target's frame — for ghost previews.</summary>
    public static Vector3 CellToWorld(PlacementInfo info, Vector3Int cell)
        => info.construct != null ? info.construct.CellToWorld(cell) : GridToWorld(cell);

    /// <summary>Legacy world-space drag volume, kept for tools that still want points.</summary>
    public static Vector3[] GetDragVolume(PlacementInfo info, Vector3 cursorPos,
                                          float maxExtent)
    {
        Vector3Int[] cells = GetDragCells(info, cursorPos, maxExtent);
        var pts = new Vector3[cells.Length];

        for (int i = 0; i < cells.Length; i++)
            pts[i] = info.mount != null ? info.position : CellToWorld(info, cells[i]);

        return pts;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Rotation helpers (unchanged)
    // ══════════════════════════════════════════════════════════════════════════

    public static int NormalizeRotationStep(int rotationStep)
    {
        rotationStep %= 4;
        return rotationStep < 0 ? rotationStep + 4 : rotationStep;
    }

    public static int NormalizePlaneStep(int planeStep)
    {
        planeStep %= 3;
        return planeStep < 0 ? planeStep + 3 : planeStep;
    }

    /// <summary>
    /// Shortest axis-aligned rotation taking one unit axis onto another. Unlike
    /// Quaternion.FromToRotation this stays deterministic (and axis-aligned) for
    /// the 180° case, so parts never pick up an arbitrary roll.
    /// </summary>
    public static Quaternion AxisAlign(Vector3 fromAxis, Vector3 toAxis)
    {
        float d = Vector3.Dot(fromAxis, toAxis);

        if (d > 0.999f) return Quaternion.identity;

        if (d < -0.999f)
        {
            Vector3 perp = Mathf.Abs(fromAxis.y) < 0.9f ? Vector3.up : Vector3.right;
            return Quaternion.AngleAxis(180f, perp);
        }

        return Quaternion.FromToRotation(fromAxis, toAxis);
    }

    /// <summary>
    /// Rotation that points a part's <paramref name="localMountAxis"/> out of the
    /// face being aimed at, solved in the CONSTRUCT'S frame rather than the
    /// world's. R spins around the face normal.
    /// </summary>
    public static Quaternion GetMountRotation(PlacementInfo info, Vector3 localMountAxis,
                                              int rotationStep)
    {
        Quaternion frame = info.construct != null
            ? info.construct.transform.rotation
            : (info.hitBlock != null ? info.hitBlock.transform.rotation : Quaternion.identity);

        Vector3 localNormal = GetDominantWorldAxis(
            Quaternion.Inverse(frame) * info.faceNormal);

        Quaternion align = AxisAlign(localMountAxis, localNormal);
        Quaternion spin = Quaternion.AngleAxis(
            NormalizeRotationStep(rotationStep) * 90f, localNormal);

        return frame * spin * align;
    }

    /// <summary>
    /// Wheel orientation, solved in WORLD space. The axle (local X) points out
    /// of the face, so a wheel on a chassis side — or on a bearing bolted to
    /// one — stands up like a car wheel.
    /// </summary>
    public static Quaternion GetWheelRotation(PlacementInfo info, int rotationStep)
    {
        Quaternion frame = info.construct != null
            ? info.construct.transform.rotation
            : (info.hitBlock != null ? info.hitBlock.transform.rotation : Quaternion.identity);

        Vector3 axle = info.faceNormal.sqrMagnitude > 0.0001f
            ? info.faceNormal.normalized
            : frame * Vector3.right;

        int step = NormalizeRotationStep(rotationStep);
        Vector3 up;

        if (Mathf.Abs(axle.y) > 0.85f)
        {
            axle = BodyAxisNearest(frame, Vector3.forward, Vector3.up);
            axle = Quaternion.AngleAxis(step * 90f, Vector3.up) * axle;
            up = BodyAxisNearest(frame, Vector3.up, axle);
        }
        else
        {
            up = BodyAxisNearest(frame, Vector3.up, axle);
            up = Quaternion.AngleAxis(step * 90f, axle) * up;
        }

        return Quaternion.LookRotation(Vector3.Cross(axle, up), up);
    }

    static Vector3 BodyAxisNearest(Quaternion frame, Vector3 preferred, Vector3 axle)
    {
        Vector3[] locals =
        {
            Vector3.right, Vector3.left,
            Vector3.up, Vector3.down,
            Vector3.forward, Vector3.back
        };

        Vector3 best = Vector3.zero;
        float bestDot = float.NegativeInfinity;

        foreach (var local in locals)
        {
            Vector3 world = frame * local;
            if (Mathf.Abs(Vector3.Dot(world, axle)) > 0.5f) continue;

            float dot = Vector3.Dot(world, preferred);
            if (dot <= bestDot) continue;

            bestDot = dot;
            best = world;
        }

        if (best != Vector3.zero) return best.normalized;

        Vector3 fallback = Vector3.ProjectOnPlane(preferred, axle);
        if (fallback.sqrMagnitude < 0.0001f)
            fallback = Vector3.ProjectOnPlane(Vector3.forward, axle);

        return fallback.normalized;
    }

    public static Quaternion GetFaceRotation(Vector3 faceNormal, int rotationStep)
    {
        Vector3 normal = faceNormal.sqrMagnitude > 0.0001f
            ? faceNormal.normalized
            : Vector3.up;

        return Quaternion.AngleAxis(NormalizeRotationStep(rotationStep) * 90f, normal)
             * Quaternion.FromToRotation(Vector3.up, normal);
    }

    public static Quaternion GetWorldBuildRotation(int rotationStep)
        => Quaternion.Euler(0f, NormalizeRotationStep(rotationStep) * 90f, 0f);

    public static Quaternion GetConstructRotation(Quaternion constructRotation,
                                                  int rotationStep)
        => constructRotation *
           Quaternion.AngleAxis(NormalizeRotationStep(rotationStep) * 90f, Vector3.up);

    public static void GetWorldBuildPlaneAxes(int buildPlaneStep,
                                              out Vector3 axisA, out Vector3 axisB)
    {
        switch (NormalizePlaneStep(buildPlaneStep))
        {
            case 1:
                axisA = Vector3.right;
                axisB = Vector3.up;
                break;
            case 2:
                axisA = Vector3.forward;
                axisB = Vector3.up;
                break;
            default:
                axisA = Vector3.right;
                axisB = Vector3.forward;
                break;
        }
    }

    public static void GetConstructBuildPlaneAxes(Transform construct,
                                                  int buildPlaneStep,
                                                  out Vector3 axisA,
                                                  out Vector3 axisB)
    {
        GetWorldBuildPlaneAxes(buildPlaneStep, out Vector3 localA, out Vector3 localB);
        axisA = construct.TransformDirection(localA).normalized;
        axisB = construct.TransformDirection(localB).normalized;
    }

    public static void GetHitFaceAxes(RaycastHit hit, int buildPlaneStep,
                                      out Vector3 axisA, out Vector3 axisB)
    {
        Construct construct = Construct.FromCollider(hit.collider);

        if (construct == null)
        {
            GetWorldBuildPlaneAxes(buildPlaneStep, out axisA, out axisB);
            return;
        }

        GetConstructBuildPlaneAxes(construct.transform, buildPlaneStep, out axisA, out axisB);
    }

    public static Vector3 GetDominantWorldAxis(Vector3 normal)
    {
        float ax = Mathf.Abs(normal.x);
        float ay = Mathf.Abs(normal.y);
        float az = Mathf.Abs(normal.z);

        if (ax >= ay && ax >= az) return new Vector3(Mathf.Sign(normal.x), 0f, 0f);
        if (ay >= ax && ay >= az) return new Vector3(0f, Mathf.Sign(normal.y), 0f);
        return new Vector3(0f, 0f, Mathf.Sign(normal.z));
    }

    public static Vector3 DominantAxis(Vector3 v) => GetDominantWorldAxis(v);

    public static Plane GetPlacementPlane(PlacementInfo info)
    {
        Vector3 normal = Vector3.Cross(info.faceRight, info.faceUp);
        if (normal.sqrMagnitude < 0.0001f)
            normal = info.faceNormal;

        return new Plane(normal.normalized, info.position);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Block lookup
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// The block a raycast hit. Colliders are merged per construct now, so the
    /// collider itself no longer identifies a block — the hit POINT does.
    /// </summary>
    public static BaseBlock FindBlock(RaycastHit hit)
    {
        Construct construct = Construct.FromCollider(hit.collider);
        if (construct != null) return construct.BlockFromHit(hit);

        return FindBlockComponent(hit.collider.transform);
    }

    /// <summary>
    /// Walks up the hierarchy for a BaseBlock component. Only finds blocks that
    /// still own their collider (wheels, mounts) — everything else goes through
    /// the RaycastHit overload above.
    /// </summary>
    public static BaseBlock FindBlockComponent(Transform t)
    {
        while (t != null)
        {
            BaseBlock b = t.GetComponent<BaseBlock>();
            if (b != null) return b;
            t = t.parent;
        }
        return null;
    }

    /// <summary>Legacy transform-based lookup.</summary>
    public static BaseBlock FindBlock(Transform t) => FindBlockComponent(t);
}
