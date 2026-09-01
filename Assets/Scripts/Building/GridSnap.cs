using UnityEngine;
using System.Collections.Generic;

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

    public static PlacementInfo GetPlacementInfo(RaycastHit hit, int buildPlaneStep)
    {
        BaseBlock hitBlock = FindBlock(hit.collider.transform);
        Vector3 dominantNormal;
        Vector3 snappedPos;

        // ── Lift platform: build on the LIFT'S grid, at any height ────────────
        // The platform sits between world grid levels, so world snapping would
        // shove the block into (or above) it. Snapping in lift space puts the
        // first block flush on the surface and keeps everything on the lift
        // axis-aligned with a constant rotation.
        if (hitBlock == null && hit.collider.gameObject.layer == BlockLayer)
        {
            LiftController lift = hit.collider.GetComponentInParent<LiftController>();
            if (lift != null && lift.IsBuildSurface(hit.collider))
            {
                dominantNormal = GetDominantWorldAxis(hit.normal);
                Vector3 outward = hit.point + dominantNormal * (GridSize * 0.5f);
                GetWorldBuildPlaneAxes(buildPlaneStep,
                                       out Vector3 liftAxisA, out Vector3 liftAxisB);

                return new PlacementInfo
                {
                    position = lift.BuildCell(outward, dominantNormal),
                    rotation = Quaternion.identity,   // constant on the lift
                    faceNormal = dominantNormal,
                    faceRight = liftAxisA,
                    faceUp = liftAxisB,
                    onBlock = true,                   // lift-local grid: no world re-snap
                    hitBlock = null,
                    lift = lift
                };
            }
        }

        // ── Aiming at a flush mount (bearing) ────────────────────────────────
        // It lives on a face, so "one cell along the normal" would land off-grid.
        // Clicking a bearing means "put this on the bearing", so resolve straight
        // to its child cell, in the mount's (construct-derived) frame.
        if (hitBlock is MountJointBlock flush && flush.IsFlushMount)
        {
            GetConstructBuildPlaneAxes(flush.transform, buildPlaneStep,
                                       out Vector3 mountAxisA, out Vector3 mountAxisB);

            return new PlacementInfo
            {
                position = flush.ChildCellCenter,
                rotation = flush.transform.rotation,
                faceNormal = flush.MountAxis,
                faceRight = mountAxisA,
                faceUp = mountAxisB,
                onBlock = true,
                hitBlock = hitBlock
            };
        }

        if (hitBlock != null)
        {
            Vector3 localNormal = GetDominantLocalAxis(
                hitBlock.transform.InverseTransformDirection(hit.normal));
            dominantNormal = hitBlock.transform.TransformDirection(localNormal).normalized;
            snappedPos = hitBlock.transform.position
                       + dominantNormal * GridSize;
            GetConstructBuildPlaneAxes(hitBlock.transform, buildPlaneStep,
                                       out Vector3 axisA, out Vector3 axisB);

            return new PlacementInfo
            {
                position = snappedPos,
                rotation = hitBlock.transform.rotation,
                faceNormal = dominantNormal,
                faceRight = axisA,
                faceUp = axisB,
                onBlock = true,
                hitBlock = hitBlock
            };
        }

        dominantNormal = GetDominantWorldAxis(hit.normal);
        Vector3 rawPos = hit.point + dominantNormal * (GridSize * 0.5f);
        snappedPos = Snap(rawPos);
        GetWorldBuildPlaneAxes(buildPlaneStep, out Vector3 worldAxisA, out Vector3 worldAxisB);

        return new PlacementInfo
        {
            position = snappedPos,
            rotation = Quaternion.identity,
            faceNormal = dominantNormal,
            faceRight = worldAxisA,
            faceUp = worldAxisB,
            onBlock = false,
            hitBlock = null
        };
    }

    public static Vector3[] GetDragVolume(PlacementInfo info,
                                           Vector3 cursorPos,
                                           float maxExtent)
    {
        Vector3 diff = cursorPos - info.position;

        int stepsA = Mathf.RoundToInt(
            Mathf.Clamp(Vector3.Dot(diff, info.faceRight),
                        -maxExtent, maxExtent) / GridSize);
        int stepsB = Mathf.RoundToInt(
            Mathf.Clamp(Vector3.Dot(diff, info.faceUp),
                        -maxExtent, maxExtent) / GridSize);

        int minA = Mathf.Min(0, stepsA), maxA = Mathf.Max(0, stepsA);
        int minB = Mathf.Min(0, stepsB), maxB = Mathf.Max(0, stepsB);

        var list = new List<Vector3>();

        for (int i = minA; i <= maxA; i++)
            for (int j = minB; j <= maxB; j++)
            {
                Vector3 pos = info.position
                            + info.faceRight * (i * GridSize)
                            + info.faceUp * (j * GridSize);

                if (!info.onBlock)
                    pos = Snap(pos);

                list.Add(pos);
            }

        return list.ToArray();
    }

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
            // Spin 180° about an axis PERPENDICULAR to fromAxis. Rotating about
            // Cross(fromAxis, perp) instead would also flip the part's up axis —
            // that's what put wheels on a -X face upside down, raycasting for
            // ground above them and shoving the vehicle into the terrain.
            Vector3 perp = Mathf.Abs(fromAxis.y) < 0.9f ? Vector3.up : Vector3.right;
            return Quaternion.AngleAxis(180f, perp);
        }

        return Quaternion.FromToRotation(fromAxis, toAxis);
    }

    /// <summary>
    /// Rotation that points a part's <paramref name="localMountAxis"/> out of the
    /// face being aimed at, solved in the CONSTRUCT'S frame rather than the
    /// world's — so a bearing bolted to a tilted body stays square with that
    /// body instead of snapping to global axes. R spins around the face normal.
    /// </summary>
    public static Quaternion GetMountRotation(PlacementInfo info, Vector3 localMountAxis,
                                              int rotationStep)
    {
        // Frame the part is bolted to: the block's own rotation, the lift's
        // (always identity), or the world.
        Quaternion frame = info.hitBlock != null
            ? info.hitBlock.transform.rotation
            : Quaternion.identity;

        Vector3 localNormal = GetDominantWorldAxis(
            Quaternion.Inverse(frame) * info.faceNormal);

        Quaternion align = AxisAlign(localMountAxis, localNormal);
        Quaternion spin = Quaternion.AngleAxis(
            NormalizeRotationStep(rotationStep) * 90f, localNormal);

        return frame * spin * align;
    }

    /// <summary>
    /// Wheel orientation, solved in WORLD space.
    ///
    /// The axle (local X) points out of the face, so a wheel on a chassis side —
    /// or on a bearing bolted to one — stands up like a car wheel. "Up" is then
    /// the body axis perpendicular to the axle that points most skyward, which
    /// is what `WheelBlock` needs: it raycasts along -up for the ground.
    ///
    /// Note this CANNOT be decided in the host's local frame. Aiming at a
    /// bearing gives faceNormal == the bearing's own local +Y regardless of
    /// which way the bearing faces, so a local test always says "top face" and
    /// the wheel inherits the bearing's tipped-over rotation.
    /// </summary>
    public static Quaternion GetWheelRotation(PlacementInfo info, int rotationStep)
    {
        Quaternion frame = info.hitBlock != null
            ? info.hitBlock.transform.rotation
            : Quaternion.identity;

        Vector3 axle = info.faceNormal.sqrMagnitude > 0.0001f
            ? info.faceNormal.normalized
            : frame * Vector3.right;

        int step = NormalizeRotationStep(rotationStep);
        Vector3 up;

        if (Mathf.Abs(axle.y) > 0.85f)
        {
            // Face points straight up or down (under a chassis, on the ground,
            // on the lift deck). An axle along the vertical would aim the
            // suspension sideways and the wheel would never reach the ground —
            // stand it up on a horizontal axle instead and let R yaw it.
            axle = BodyAxisNearest(frame, Vector3.forward, Vector3.up);
            axle = Quaternion.AngleAxis(step * 90f, Vector3.up) * axle;
            up = BodyAxisNearest(frame, Vector3.up, axle);
        }
        else
        {
            up = BodyAxisNearest(frame, Vector3.up, axle);
            up = Quaternion.AngleAxis(step * 90f, axle) * up;   // R spins the wheel on its axle
        }

        // LookRotation(f, u) puts local X on Cross(u, f); Cross(axle, up) makes
        // that come out as the axle, which is the convention WheelBlock expects
        // (X = axle, Y = suspension up, Z = rolling direction).
        return Quaternion.LookRotation(Vector3.Cross(axle, up), up);
    }

    /// <summary>
    /// The body axis (one of frame's ±X/±Y/±Z) closest to <paramref name="preferred"/>
    /// while staying perpendicular to <paramref name="axle"/> — keeps parts square
    /// with the creation instead of drifting off-grid.
    /// </summary>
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
            if (Mathf.Abs(Vector3.Dot(world, axle)) > 0.5f) continue;   // not perpendicular

            float dot = Vector3.Dot(world, preferred);
            if (dot <= bestDot) continue;

            bestDot = dot;
            best = world;
        }

        if (best != Vector3.zero) return best.normalized;

        // Degenerate frame — fall back to whatever is perpendicular.
        Vector3 fallback = Vector3.ProjectOnPlane(preferred, axle);
        if (fallback.sqrMagnitude < 0.0001f)
            fallback = Vector3.ProjectOnPlane(Vector3.forward, axle);

        return fallback.normalized;
    }

    /// <summary>World-aligned variant — kept for callers without a construct frame.</summary>
    public static Quaternion GetFaceRotation(Vector3 faceNormal, int rotationStep)
    {
        Vector3 normal = faceNormal.sqrMagnitude > 0.0001f
            ? faceNormal.normalized
            : Vector3.up;
        Quaternion alignUpToFace = Quaternion.FromToRotation(Vector3.up, normal);
        Quaternion spinAroundFace = Quaternion.AngleAxis(
            NormalizeRotationStep(rotationStep) * 90f, normal);

        return spinAroundFace * alignUpToFace;
    }

    public static Quaternion GetWorldBuildRotation(int rotationStep)
        => Quaternion.Euler(0f, NormalizeRotationStep(rotationStep) * 90f, 0f);

    public static Quaternion GetConstructRotation(Quaternion constructRotation,
                                                  int rotationStep)
    {
        Quaternion localTurn = Quaternion.AngleAxis(
            NormalizeRotationStep(rotationStep) * 90f, Vector3.up);
        return constructRotation * localTurn;
    }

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
        BaseBlock hitBlock = FindBlock(hit.collider.transform);
        if (hitBlock == null)
        {
            GetWorldBuildPlaneAxes(buildPlaneStep, out axisA, out axisB);
            return;
        }

        GetConstructBuildPlaneAxes(hitBlock.transform, buildPlaneStep, out axisA, out axisB);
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

    static Vector3 GetDominantLocalAxis(Vector3 normal)
        => GetDominantWorldAxis(normal);

    public static Vector3 DominantAxis(Vector3 v)
        => GetDominantWorldAxis(v);

    public static Plane GetPlacementPlane(PlacementInfo info)
    {
        Vector3 normal = Vector3.Cross(info.faceRight, info.faceUp);
        if (normal.sqrMagnitude < 0.0001f)
            normal = info.faceNormal;

        return new Plane(normal.normalized, info.position);
    }

    public static BaseBlock FindBlock(Transform t)
    {
        while (t != null)
        {
            BaseBlock b = t.GetComponent<BaseBlock>();
            if (b != null) return b;
            t = t.parent;
        }
        return null;
    }

    public static Vector3 SnapToLocalGrid(Vector3 worldPos, BaseBlock block)
    {
        Transform t = block.transform;
        Vector3 localPos = t.InverseTransformPoint(worldPos);
        localPos.x = Mathf.Round(localPos.x / GridSize) * GridSize;
        localPos.y = Mathf.Round(localPos.y / GridSize) * GridSize;
        localPos.z = Mathf.Round(localPos.z / GridSize) * GridSize;
        return t.TransformPoint(localPos);
    }
}
