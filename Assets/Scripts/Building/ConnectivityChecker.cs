using UnityEngine;
using System.Collections.Generic;

public class ConnectivityChecker : MonoBehaviour
{
    public static ConnectivityChecker Instance { get; private set; }

    void Awake() => Instance = this;

    public void ResolveAll()
    {
        StopAllCoroutines();
        StartCoroutine(ResolveNextFrame());
    }

    System.Collections.IEnumerator ResolveNextFrame()
    {
        yield return new WaitForFixedUpdate();
        DoResolve();
    }

    void DoResolve()
    {
        var allBlocks = new List<BaseBlock>(
            FindObjectsByType<BaseBlock>(FindObjectsSortMode.None));

        allBlocks.RemoveAll(b => b == null);

        foreach (var block in allBlocks)
            block.connectedNeighbours.Clear();

        // Which blocks each flush bearing sits between — needed before adjacency
        // so SplitsLink can cut the link across it.
        MountJointBlock.RefreshFlushAttachments(allBlocks);

        foreach (var block in allBlocks)
            RebuildNeighbours(block);

        // Blocks sitting on a bearing/suspension's child face always belong to
        // a dynamic (jointed) body, even if they touch the ground.
        HashSet<BaseBlock> spinChildren = CollectMountChildren(allBlocks);

        var visited = new HashSet<BaseBlock>();

        foreach (var block in allBlocks)
        {
            if (visited.Contains(block)) continue;

            List<BaseBlock> cluster = FloodFill(block);
            foreach (var b in cluster) visited.Add(b);

            bool touchesGround = ClusterTouchesGround(cluster);
            bool wasDynamicConstruct = ClusterWasDynamic(cluster);
            bool hangsOnBearing = ClusterContainsAny(cluster, spinChildren);
            bool onLift = ClusterIsLiftHeld(cluster);

            if (touchesGround && !wasDynamicConstruct && !hangsOnBearing && !onLift)
                MakeStatic(cluster);
            else
                MakeDynamic(cluster);
        }

        CleanupEmptyBodies();

        // Re-freeze anything standing on a lift BEFORE joints are rebuilt: the
        // fresh rigidbodies are non-kinematic for a moment, and mount joints
        // must see the final held state to decide whether to make a joint.
        LiftController.ServerRefreshAllHolds();

        // Bodies may have been rebuilt — bearings/suspensions recreate joints.
        MountJointBlock.RefreshAllJoints();
    }

    /// <summary>Blocks a lift is holding are never treated as ground-anchored.</summary>
    static bool ClusterIsLiftHeld(List<BaseBlock> cluster)
    {
        foreach (var block in cluster)
            if (block != null && LiftController.IsHeld(block))
                return true;

        return false;
    }

    HashSet<BaseBlock> CollectMountChildren(List<BaseBlock> allBlocks)
    {
        var result = new HashSet<BaseBlock>();

        foreach (var block in allBlocks)
        {
            if (block is not MountJointBlock mount) continue;

            // CurrentChild (not FindMountChild) so a bearing that has already
            // rotated its child away from the rest cell keeps it split off.
            BaseBlock child = mount.CurrentChild();
            if (child != null) result.Add(child);
        }

        return result;
    }

    static bool ClusterContainsAny(List<BaseBlock> cluster, HashSet<BaseBlock> set)
    {
        if (set.Count == 0) return false;

        foreach (var block in cluster)
            if (block != null && set.Contains(block))
                return true;

        return false;
    }

    static readonly Vector3[] LocalDirs =
    {
        Vector3.right, Vector3.left,
        Vector3.up, Vector3.down,
        Vector3.forward, Vector3.back
    };

    void RebuildNeighbours(BaseBlock block)
    {
        // A flush mount (bearing) lives on a face, half a cell from anything —
        // the normal 6-direction scan can't see its host. It belongs to the body
        // it's bolted to and to nothing else; its child side is the joint.
        if (block is MountJointBlock flush && flush.IsFlushMount)
        {
            if (flush.flushHost != null)
                block.connectedNeighbours.Add(flush.flushHost);
            else if (flush.flushChild != null)
                block.connectedNeighbours.Add(flush.flushChild);   // host gone: ride the child
            return;
        }

        float checkR = GridSnap.GridSize * 0.49f;

        foreach (var localDir in LocalDirs)
        {
            Vector3 worldDir = block.transform.rotation * localDir;
            Vector3 checkPos = block.transform.position
                             + worldDir * GridSnap.GridSize;

            Collider[] hits = Physics.OverlapSphere(
                checkPos, checkR, LayerMask.GetMask("Block"));

            foreach (var hit in hits)
            {
                BaseBlock neighbour = GridSnap.FindBlock(hit.transform);
                if (neighbour == null || neighbour == block) continue;
                if (!neighbour.OccupiesGridCell) continue;   // handled below

                // A bearing/suspension child face is a joint, not a rigid link.
                if (MountJointBlock.SplitsLink(block, neighbour)) continue;

                if (!block.connectedNeighbours.Contains(neighbour))
                    block.connectedNeighbours.Add(neighbour);
            }

        }

        // A flush bearing belongs to the body it's bolted to (the other half of
        // the link the mount itself made above).
        foreach (var mount in block.attachedFlushMounts)
            if (mount != null && mount.flushHost == block &&
                !block.connectedNeighbours.Contains(mount))
                block.connectedNeighbours.Add(mount);
    }

    bool ClusterTouchesGround(List<BaseBlock> cluster)
    {
        foreach (var block in cluster)
        {
            if (block == null) continue;

            Ray ray = new Ray(
                block.transform.position + Vector3.up * 0.2f,
                Vector3.down);

            if (Physics.Raycast(ray, GridSnap.GridSize * 0.8f,
                    LayerMask.GetMask("Terrain")))
                return true;

            float half = GridSnap.GridSize * 0.5f;
            Vector3 bottom = block.transform.position + Vector3.down * half;

            if (Physics.CheckBox(
                    bottom,
                    new Vector3(half * 0.8f, 0.15f, half * 0.8f),
                    Quaternion.identity,
                    LayerMask.GetMask("Terrain")))
                return true;
        }

        return false;
    }

    bool ClusterWasDynamic(List<BaseBlock> cluster)
    {
        foreach (var block in cluster)
        {
            if (block == null) continue;
            if (!block.isStatic) return true;
            if (block.transform.parent?.GetComponent<DynamicBody>() != null)
                return true;
        }

        return false;
    }

    void MakeStatic(List<BaseBlock> cluster)
    {
        foreach (var block in cluster)
        {
            if (block == null) continue;

            if (block.transform.parent?.GetComponent<DynamicBody>() != null)
                DetachKeepWorldPose(block.transform);

            block.SetStatic(true);
        }
    }

    void MakeDynamic(List<BaseBlock> cluster)
    {
        DynamicBody existing = GetSingleExistingBody(cluster);

        if (existing != null && BodyContainsOnlyCluster(existing, cluster))
        {
            RecenterBody(existing, cluster);
            existing.RefreshMassFromChildren();

            foreach (var block in cluster)
                if (block != null)
                    block.SetStatic(false);

            return;
        }

        CreateDynamicBody(cluster, existing);
    }

    DynamicBody GetSingleExistingBody(List<BaseBlock> cluster)
    {
        DynamicBody existing = null;

        foreach (var block in cluster)
        {
            if (block == null) continue;

            DynamicBody body = block.transform.parent?.GetComponent<DynamicBody>();
            if (body == null)
                return null;

            if (existing == null)
                existing = body;
            else if (existing != body)
                return null;
        }

        return existing;
    }

    bool BodyContainsOnlyCluster(DynamicBody body, List<BaseBlock> cluster)
    {
        if (body == null) return false;

        var clusterSet = new HashSet<BaseBlock>(cluster);
        BaseBlock[] bodyBlocks = body.GetComponentsInChildren<BaseBlock>();

        if (bodyBlocks.Length != clusterSet.Count)
            return false;

        foreach (var block in bodyBlocks)
            if (!clusterSet.Contains(block))
                return false;

        return true;
    }

    void CreateDynamicBody(List<BaseBlock> cluster, DynamicBody inheritedBody)
    {
        Vector3 center = GetClusterCenter(cluster);
        if (float.IsNaN(center.x)) return;

        GameObject container = new GameObject("DynamicBody");
        container.transform.position = center;

        DynamicBody dynBody = container.AddComponent<DynamicBody>();
        Rigidbody rb = container.AddComponent<Rigidbody>();
        ConfigureRigidbody(rb, cluster.Count);
        CopyBodyVelocity(inheritedBody, rb);
        dynBody.Rb = rb;

        foreach (var block in cluster)
        {
            if (block == null) continue;

            if (block.transform.parent?.GetComponent<DynamicBody>() != null)
                DetachKeepWorldPose(block.transform);

            block.transform.SetParent(container.transform, true);
            block.SetStatic(false);
        }

        dynBody.RefreshMassFromChildren();
    }

    void ConfigureRigidbody(Rigidbody rb, int blockCount)
    {
        rb.mass = Mathf.Max(1, blockCount) * 2f;
        rb.linearDamping = 0.05f;
        rb.angularDamping = 0.3f;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.Continuous;
        rb.isKinematic = false;
    }

    void CopyBodyVelocity(DynamicBody source, Rigidbody target)
    {
        if (source == null || source.Rb == null || target == null) return;

        target.linearVelocity = source.Rb.linearVelocity;
        target.angularVelocity = source.Rb.angularVelocity;
    }

    void RecenterBody(DynamicBody body, List<BaseBlock> cluster)
    {
        if (body == null) return;

        Vector3 center = GetClusterCenter(cluster);
        if (float.IsNaN(center.x)) return;

        var poses = new List<BlockPose>();

        foreach (var block in cluster)
        {
            if (block == null) continue;
            poses.Add(new BlockPose(block.transform));
        }

        body.transform.position = center;

        foreach (var pose in poses)
            pose.Restore();
    }

    Vector3 GetClusterCenter(List<BaseBlock> cluster)
    {
        Vector3 center = Vector3.zero;
        int count = 0;

        foreach (var block in cluster)
        {
            if (block == null) continue;
            center += block.transform.position;
            count++;
        }

        return count > 0
            ? center / count
            : new Vector3(float.NaN, float.NaN, float.NaN);
    }

    void DetachKeepWorldPose(Transform target)
    {
        Vector3 wp = target.position;
        Quaternion wr = target.rotation;
        target.SetParent(null);
        target.SetPositionAndRotation(wp, wr);
    }

    List<BaseBlock> FloodFill(BaseBlock start)
    {
        var result = new List<BaseBlock>();
        var queue = new Queue<BaseBlock>();
        var seen = new HashSet<BaseBlock>();

        queue.Enqueue(start);
        seen.Add(start);

        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            if (cur == null) continue;
            result.Add(cur);

            foreach (var n in cur.connectedNeighbours)
            {
                if (n != null && !seen.Contains(n))
                {
                    seen.Add(n);
                    queue.Enqueue(n);
                }
            }
        }

        return result;
    }

    void CleanupEmptyBodies()
    {
        foreach (var body in FindObjectsByType<DynamicBody>(FindObjectsSortMode.None))
            if (body.transform.childCount == 0)
                Destroy(body.gameObject);
    }

    readonly struct BlockPose
    {
        readonly Transform transform;
        readonly Vector3 position;
        readonly Quaternion rotation;

        public BlockPose(Transform transform)
        {
            this.transform = transform;
            position = transform.position;
            rotation = transform.rotation;
        }

        public void Restore()
        {
            if (transform != null)
                transform.SetPositionAndRotation(position, rotation);
        }
    }
}
