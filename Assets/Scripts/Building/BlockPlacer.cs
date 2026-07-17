// Scripts/Building/BlockPlacer.cs
//
// Server-authoritative block placement and removal.
//
// Flow:
//   Client calls RpcRequestPlace / RpcRequestRemove (ServerRpc).
//   Server validates (item exists in inventory, position is free) then runs
//   PlaceSingle / RemoveBlock, which spawns/despawns the NetworkObject so all
//   clients see the change automatically via FishNet replication.
//
// Block prefab requirements:
//   Every block prefab needs a NetworkObject component added in the Inspector.
//   The prefab must also be registered in FishNet's NetworkManager prefab list.
using System.Collections.Generic;
using FishNet.Object;
using UnityEngine;

public class BlockPlacer : NetworkBehaviour
{
    public static BlockPlacer Instance { get; private set; }

    private HashSet<BaseBlock> allBlocks = new();

    private void Awake()
    {
        Instance = this;
    }

    public override void OnStartServer()
    {
        RegisterExistingBlocks();
    }

    // ── Client → Server RPCs ──────────────────────────────────────────────────

    /// <summary>Client requests placing one or more blocks.</summary>
    [ServerRpc(RequireOwnership = false)]
    public void RpcRequestPlace(Vector3[] positions, Quaternion rotation, int hotbarSlot,
                                FishNet.Connection.NetworkConnection sender = null)
    {
        // Validate: sender must have the item in the requested hotbar slot
        PlayerInventory inv = GetSenderInventory(sender);
        if (inv == null) return;

        ItemStack stack = inv.GetSlot(hotbarSlot);
        if (stack?.item == null || !stack.item.IsBlock) return;

        GameObject prefab = stack.item.blockPrefab;
        if (prefab == null) return;

        DynamicBody anchorBody = FindAnchorBody(positions);

        int placed = 0;
        foreach (var pos in positions)
        {
            if (IsOccupiedAt(pos)) continue;
            PlaceSingle(prefab, pos, rotation, anchorBody);
            placed++;
        }

        if (placed == 0) return;

        // Consume items from inventory
        // TODO: deduct placed count from inventory stack via a server-side method

        if (anchorBody != null)
        {
            anchorBody.RefreshMassFromChildren();
            anchorBody.EnsureBuoyancyIfNeeded();
        }

        if (ConnectivityChecker.Instance != null)
            ConnectivityChecker.Instance.ResolveAll();
    }

    /// <summary>Client requests removing a block at a world position.</summary>
    [ServerRpc(RequireOwnership = false)]
    public void RpcRequestRemove(Vector3 worldPos,
                                 FishNet.Connection.NetworkConnection sender = null)
    {
        BaseBlock b = GetBlockAt(worldPos);
        if (b != null) RemoveBlock(b);
    }

    // ── Server-only helpers ───────────────────────────────────────────────────

    [Server]
    public void PlaceAtPositions(GameObject prefab, Vector3[] positions, Quaternion rotation,
                                 BaseBlock anchorBlock = null)
    {
        DynamicBody anchorBody = anchorBlock != null
            ? anchorBlock.transform.parent?.GetComponent<DynamicBody>()
            : null;

        foreach (var pos in positions)
        {
            if (IsOccupiedAt(pos)) continue;
            PlaceSingle(prefab, pos, rotation, anchorBody);
        }

        if (anchorBody != null)
        {
            anchorBody.RefreshMassFromChildren();
            anchorBody.EnsureBuoyancyIfNeeded();
        }

        if (ConnectivityChecker.Instance != null)
            ConnectivityChecker.Instance.ResolveAll();
    }

    [Server]
    public void RemoveBlock(BaseBlock block)
    {
        if (block == null || !allBlocks.Contains(block)) return;

        Transform parent = block.transform.parent;
        block.OnRemoved();
        allBlocks.Remove(block);
        block.transform.SetParent(null);

        // Despawn via FishNet so all clients remove the object
        if (block.TryGetComponent<NetworkObject>(out var netObj))
            ServerManager.Despawn(netObj);
        else
            Destroy(block.gameObject);

        if (ConnectivityChecker.Instance != null)
            ConnectivityChecker.Instance.ResolveAll();

        if (parent != null && parent.childCount == 0 &&
            parent.GetComponent<DynamicBody>() != null)
        {
            if (parent.TryGetComponent<NetworkObject>(out var bodyNet))
                ServerManager.Despawn(bodyNet);
            else
                Destroy(parent.gameObject);
        }
    }

    public void RemoveAtPosition(Vector3 worldPos)
    {
        BaseBlock b = GetBlockAt(worldPos);
        if (b != null) RemoveBlock(b);
    }

    // ── Internal ──────────────────────────────────────────────────────────────

    private void PlaceSingle(GameObject prefab, Vector3 worldPos, Quaternion rotation,
                              DynamicBody parentBody)
    {
        GameObject obj = Instantiate(prefab, worldPos, rotation);
        obj.layer = LayerMask.NameToLayer("Block");

        BaseBlock block = obj.GetComponent<BaseBlock>();
        if (block == null)
        {
            Debug.LogError($"{prefab.name} missing BaseBlock");
            Destroy(obj);
            return;
        }

        block.gridPosition = GridSnap.WorldToGrid(worldPos);
        allBlocks.Add(block);

        if (parentBody != null)
        {
            obj.transform.SetParent(parentBody.transform, true);
            block.SetStatic(false);
        }

        // Initialise block health
        if (!obj.TryGetComponent<BlockHealth>(out var health))
            health = obj.AddComponent<BlockHealth>();
        health.Initialise();

        // Spawn over network so all clients see the block
        if (obj.TryGetComponent<NetworkObject>(out var netObj))
            ServerManager.Spawn(netObj);

        LinkNeighbours(block, worldPos, rotation);
        block.OnPlaced();
    }

    private DynamicBody FindAnchorBody(Vector3[] positions)
    {
        foreach (var pos in positions)
        {
            BaseBlock nearby = GetBlockAt(pos);
            if (nearby?.transform.parent?.GetComponent<DynamicBody>() is DynamicBody db)
                return db;
        }
        return null;
    }

    public BaseBlock GetBlockAt(Vector3 worldPos)
    {
        float r = GridSnap.GridSize * 0.49f;
        Collider[] hits = Physics.OverlapSphere(worldPos, r, LayerMask.GetMask("Block"));
        foreach (var hit in hits)
        {
            BaseBlock b = GridSnap.FindBlock(hit.transform);
            if (b != null && allBlocks.Contains(b)) return b;
        }
        return null;
    }

    public bool IsOccupiedAt(Vector3 worldPos) => GetBlockAt(worldPos) != null;
    public bool IsOccupied(Vector3Int gridPos)  => IsOccupiedAt(GridSnap.GridToWorld(gridPos));

    private void LinkNeighbours(BaseBlock block, Vector3 worldPos, Quaternion rotation)
    {
        Vector3[] localDirs = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
        float checkR = GridSnap.GridSize * 0.35f;

        foreach (var dir in localDirs)
        {
            Vector3 checkPos = worldPos + rotation * dir * GridSnap.GridSize;
            Collider[] hits = Physics.OverlapSphere(checkPos, checkR, LayerMask.GetMask("Block"));
            foreach (var hit in hits)
            {
                BaseBlock nb = GridSnap.FindBlock(hit.transform);
                if (nb == null || nb == block || !allBlocks.Contains(nb)) continue;

                // A bearing/suspension child face is a joint, not a rigid link.
                if (MountJointBlock.SplitsLink(block, nb)) continue;

                if (!block.connectedNeighbours.Contains(nb)) block.connectedNeighbours.Add(nb);
                if (!nb.connectedNeighbours.Contains(block)) nb.connectedNeighbours.Add(block);
            }
        }
    }

    private void RegisterExistingBlocks()
    {
        allBlocks.Clear();
        foreach (var block in FindObjectsByType<BaseBlock>(FindObjectsSortMode.None))
        {
            if (block == null) continue;
            block.gameObject.layer = LayerMask.NameToLayer("Block");
            block.gridPosition = GridSnap.WorldToGrid(block.transform.position);
            allBlocks.Add(block);
        }
    }

    private static PlayerInventory GetSenderInventory(FishNet.Connection.NetworkConnection conn)
    {
        // conn is null when the host calls the RPC directly (not over the network)
        if (conn == null) return PlayerInventory.LocalInstance;
        foreach (var obj in conn.Objects)
            if (obj.TryGetComponent<PlayerInventory>(out var inv)) return inv;
        return null;
    }
}
