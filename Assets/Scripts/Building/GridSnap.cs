using UnityEngine;
using System.Collections.Generic;

public static class GridSnap
{
    public static float GridSize = 1f;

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
