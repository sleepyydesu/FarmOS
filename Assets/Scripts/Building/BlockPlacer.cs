// Scripts/Building/BlockPlacer.cs
//
// Server-authoritative block placement and removal, in CONSTRUCT SPACE.
//
// The client sends "this construct, these cells, this local rotation". The
// server no longer has to guess which body was meant or re-derive adjacency
// with physics queries — it looks the construct up by NetworkObject, checks the
// cells against that construct's map, and writes them in. That is both far
// cheaper and correct for a creation that is moving while you build on it.
//
// Block prefab requirements:
//   Every block prefab needs a NetworkObject component, registered in FishNet's
//   NetworkManager prefab list. Colliders on structural blocks are switched off
//   at runtime — the construct provides merged collision instead.
using System.Collections.Generic;
using FishNet.Object;
using UnityEngine;

public class BlockPlacer : NetworkBehaviour
{
    public static BlockPlacer Instance { get; private set; }

    private void Awake() => Instance = this;

    public override void OnStartServer() => AdoptSceneBlocks();

    // ── Client → Server RPCs ──────────────────────────────────────────────────

    /// <summary>
    /// Client requests placing one or more blocks.
    ///
    ///   constructNob — the construct being built on, or null for open terrain.
    ///   mountNob     — set when building onto a bearing/suspension: the block
    ///                  goes into that mount's CHILD construct, which is what
    ///                  makes it turn with the bearing.
    ///   cells        — target cells in the construct's grid (world grid when
    ///                  constructNob is null). For a flush mount, cells[0] is
    ///                  the HOST cell and faceDir is the face it bolts to.
    /// </summary>
    [ServerRpc(RequireOwnership = false)]
    public void RpcRequestPlace(NetworkObject constructNob,
                                NetworkObject mountNob,
                                Vector3Int[] cells,
                                Vector3Int faceDir,
                                Quaternion localRotation,
                                int hotbarSlot,
                                NetworkObject liftNob = null,
                                FishNet.Connection.NetworkConnection sender = null)
    {
        PlayerInventory inv = GetSenderInventory(sender);
        if (inv == null) return;

        ItemStack stack = inv.GetSlot(hotbarSlot);
        if (stack?.item == null || !stack.item.IsBlock) return;

        // Survival pays one item per block placed; creative is free.
        bool creative = IsCreative(sender);
        int budget = creative ? int.MaxValue : stack.amount;
        if (budget <= 0) return;

        GameObject prefab = stack.item.blockPrefab;
        if (prefab == null || cells == null || cells.Length == 0) return;

        LiftController lift = liftNob != null ? liftNob.GetComponent<LiftController>() : null;
        MountJointBlock mount = mountNob != null
            ? mountNob.GetComponent<MountJointBlock>() : null;

        Construct target = constructNob != null ? constructNob.GetComponent<Construct>() : null;

        // Building on a bearing: the target is the mount's own child construct.
        if (mount != null) target = mount.EnsureChildConstruct();

        if (IsFlushPrefab(prefab))
        {
            MountJointBlock placedMount = PlaceFlushMount(prefab, target, cells[0], faceDir, localRotation, lift);
            if (placedMount != null && !creative) inv.ServerConsume(hotbarSlot, 1);
            return;
        }

        int placed = 0;
        Construct settle = target;

        foreach (var cell in cells)
        {
            if (placed >= budget) break;   // ran out of blocks mid-drag

            Construct host = target;
            Vector3Int hostCell = cell;

            // Clear of towers, and room above for a tall block.
            Vector3 world = host != null ? host.CellToWorld(cell) : GridSnap.GridToWorld(cell);
            Quaternion worldRot = host != null ? host.transform.rotation * localRotation : localRotation;
            if (!Headroom.Fits(prefab, world, worldRot)) continue;

            // Open terrain: join whatever static construct we are touching, or
            // start a new one. This is where a base is born.
            if (host == null)
            {
                host = ResolveWorldHost(cell);
                hostCell = host.WorldToCell(GridSnap.GridToWorld(cell));
            }

            if (!host.IsCellFree(hostCell)) continue;

            // An item pipe laid against a port turns to run into it.
            Quaternion rotation = prefab.GetComponent<ItemPipeBlock>() != null
                ? ItemPipeBlock.AutoRotation(host, hostCell, localRotation)
                : localRotation;

            BaseBlock block = PlaceSingle(prefab, host, hostCell, rotation);
            if (block == null) continue;

            ConstructResolver.OnBlockAdded(block);
            if (lift != null) lift.ServerNoteBuiltOn(block);

            // OnBlockAdded may have merged `host` away into another construct.
            settle = block.construct != null ? block.construct : host;
            placed++;
        }

        if (placed == 0) return;

        if (!creative) inv.ServerConsume(hotbarSlot, placed);

        if (ConnectivityChecker.Instance != null)
            ConnectivityChecker.Instance.ResolveConstruct(settle);
    }

    /// <summary>Client requests removing a block at a world position.</summary>
    [ServerRpc(RequireOwnership = false)]
    public void RpcRequestRemove(Vector3 worldPos,
                                 FishNet.Connection.NetworkConnection sender = null)
    {
        BaseBlock b = GetBlockOrMountAt(worldPos);
        if (b != null) RemoveForPlayer(b, sender);
    }

    /// <summary>Client requests removing a specific block by construct + cell.</summary>
    [ServerRpc(RequireOwnership = false)]
    public void RpcRequestRemoveCell(NetworkObject constructNob, Vector3Int cell,
                                     FishNet.Connection.NetworkConnection sender = null)
    {
        Construct c = constructNob != null ? constructNob.GetComponent<Construct>() : null;
        BaseBlock b = c != null ? c.BlockAt(cell) : null;
        if (b != null) RemoveForPlayer(b, sender);
    }

    /// <summary>
    /// A player picking a block up. In survival the block goes back into their
    /// inventory (and anything bolted to it with it); if there's no room for
    /// it, it stays where it is. Creative just deletes it.
    /// </summary>
    [Server]
    private void RemoveForPlayer(BaseBlock block, FishNet.Connection.NetworkConnection sender)
    {
        // A pod with a drone inside can't be picked up: the drone would have nowhere to be.
        if (block is DronePodBlock pod && pod.Dock != null && !pod.Dock.IsEmpty)
        {
            pod.Dock.ServerTell(sender, "Take the drone out of the pod first.");
            return;
        }
        if (block is DronePodBlock emptyPod && emptyPod.Dock != null) emptyPod.Dock.ServerOrphanDrones();

        PlayerInventory refund = IsCreative(sender) ? null : GetSenderInventory(sender);

        if (refund != null && block.definition != null && refund.ServerAdd(block.definition, 1) > 0)
            return;   // inventory full: leave the block in place

        // Its cells or canisters come along, in creative too: they are contents, not the block.
        PowerManager.ServerEmptySupplies(block, GetSenderInventory(sender));

        RemoveBlock(block, refund, alreadyRefunded: true);
    }

    /// <summary>Creative is per player and lives on the server; the host calling directly has no connection.</summary>
    private static bool IsCreative(FishNet.Connection.NetworkConnection conn)
    {
        if (CreativeMode.Instance == null) return false;
        if (conn == null) return CreativeMode.IsActiveLocally;
        return CreativeMode.Instance.IsCreative(conn);
    }

    // ── Placement internals ───────────────────────────────────────────────────

    /// <summary>True when this prefab is a flush "ghost" mount (a bearing).</summary>
    private static bool IsFlushPrefab(GameObject prefab)
    {
        BaseBlock proto = prefab != null ? prefab.GetComponent<BaseBlock>() : null;
        return proto != null && !proto.OccupiesGridCell;
    }

    /// <summary>
    /// The static construct a world cell should join: the first one it touches,
    /// or a brand new one. Merging with any OTHER constructs it also touches is
    /// handled by ConstructResolver.OnBlockAdded once the block exists.
    /// </summary>
    [Server]
    private Construct ResolveWorldHost(Vector3Int worldCell)
    {
        neighbourScratch.Clear();
        ConstructResolver.NeighbouringConstructs(worldCell, neighbourScratch);

        // A static neighbour always wins: building on the ground extends the
        // base, and a block laid next to a parked vehicle joins the ground
        // rather than silently welding itself to the vehicle.
        foreach (var c in neighbourScratch)
            if (c != null && c.IsStatic) return c;

        Vector3 world = GridSnap.GridToWorld(worldCell);
        bool grounded = ConstructResolver.CellTouchesGround(world);

        // Off the ground — a lift deck, or mid-air — join whatever creation we
        // are actually touching. Without this every block placed straight onto
        // a lift deck started its own body, because a lift-held creation is
        // dynamic and therefore not in the static world index.
        if (!grounded)
        {
            foreach (var c in neighbourScratch)
            {
                if (c == null || c.IsStatic) continue;
                if (c.ParentMount != null) continue;   // never absorb a bearing's child
                return c;
            }
        }

        return Construct.ServerCreate(world, Quaternion.identity, !grounded);
    }

    private static readonly List<Construct> neighbourScratch = new();

    /// <summary>
    /// Bolts a flush mount (a bearing) onto a face. It takes no cell of its
    /// own: it sits half a grid unit out from the host, and it records the
    /// host cell + face so the structure is known from the moment of placement
    /// rather than probed for afterwards.
    /// </summary>
    [Server]
    private MountJointBlock PlaceFlushMount(GameObject prefab, Construct host, Vector3Int hostCell,
                                 Vector3Int faceDir, Quaternion localRotation,
                                 LiftController lift)
    {
        if (host == null || faceDir == Vector3Int.zero) return null;
        if (host.BlockAt(hostCell) == null) return null;              // needs something to bolt to
        if (host.MountOnFace(hostCell, faceDir) != null) return null;  // one mount per face

        GameObject obj = Instantiate(prefab);
        obj.layer = GridSnap.BlockLayer;

        BaseBlock block = obj.GetComponent<BaseBlock>();
        if (block is not MountJointBlock mount)
        {
            Debug.LogError($"{prefab.name} is flush but has no MountJointBlock");
            Destroy(obj);
            return null;
        }

        InitBlock(obj, prefab);

        if (obj.TryGetComponent<NetworkObject>(out var netObj))
            ServerManager.Spawn(netObj);

        // Half a cell out from the host centre, along the face.
        host.AddBlock(mount, hostCell, localRotation);
        mount.transform.localPosition =
            host.CellToLocal(hostCell) + (Vector3)faceDir * (GridSnap.GridSize * 0.5f);

        mount.BindToHost(host, hostCell, faceDir);
        mount.OnPlaced();

        if (lift != null) lift.ServerNoteBuiltOn(mount);

        if (ConnectivityChecker.Instance != null)
            ConnectivityChecker.Instance.ResolveConstruct(host);

        return mount;
    }

    // ── Save restore ──────────────────────────────────────────────────────────
    //
    // WorldRestore rebuilds a saved base by REPLAYING placement rather than by
    // deserialising block state, so it needs the same two entry points a player
    // click uses. They are thin wrappers on purpose: everything that makes a
    // placed block work — BlockHealth, the network spawn, construct membership,
    // collider merging, OnPlaced — stays in one code path, so a change to
    // placement cannot silently stop applying to loaded worlds.
    //
    // What they deliberately DON'T do is call ConstructResolver.OnBlockAdded.
    // That is the "which construct does this block join, and have two bases
    // just been bridged?" pass, and a restore already knows the answer: the save
    // records the exact construct partition. Re-deriving it would merge bodies
    // the player had separate.

    /// <summary>Places one saved block into a construct being rebuilt.</summary>
    [Server]
    public BaseBlock ServerRestoreBlock(GameObject prefab, Construct host,
                                       Vector3Int cell, Quaternion localRotation)
    {
        if (prefab == null || host == null) return null;
        if (!host.IsCellFree(cell))
        {
            Debug.LogWarning($"[Save] Cell {cell} was already occupied while restoring — block skipped.");
            return null;
        }
        BaseBlock block = PlaceSingle(prefab, host, cell, localRotation);

        // Live placement indexes the block through ConstructResolver.OnBlockAdded;
        // a restore skips that (the saved layout is already merged), so index it
        // here. Without it every loaded block was invisible to position lookups
        // and could not be removed, built against or merged with.
        if (block != null) ConstructRegistry.Register(block);
        return block;
    }

    /// <summary>Places one saved flush mount (a bearing) onto its host face.</summary>
    [Server]
    public MountJointBlock ServerRestoreFlushMount(GameObject prefab, Construct host,
                                                   Vector3Int hostCell, Vector3Int faceDir,
                                                   Quaternion localRotation)
    {
        if (prefab == null || host == null) return null;
        return PlaceFlushMount(prefab, host, hostCell, faceDir, localRotation, null);
    }

    [Server]
    private BaseBlock PlaceSingle(GameObject prefab, Construct host, Vector3Int cell,
                                  Quaternion localRotation)
    {
        GameObject obj = Instantiate(prefab);
        obj.layer = GridSnap.BlockLayer;

        BaseBlock block = obj.GetComponent<BaseBlock>();
        if (block == null)
        {
            Debug.LogError($"{prefab.name} missing BaseBlock");
            Destroy(obj);
            return null;
        }

        InitBlock(obj, prefab);

        // Spawn over the network FIRST, then nest — FishNet replicates the
        // parenting, so blocks built on vehicles show up on every client.
        if (obj.TryGetComponent<NetworkObject>(out var netObj))
            ServerManager.Spawn(netObj);

        host.AddBlock(block, cell, localRotation);
        block.OnPlaced();
        return block;
    }

    /// <summary>
    /// Common setup for a freshly instantiated block, whichever path placed it.
    ///
    /// The definition back-fill is the important part. BaseBlock.definition is
    /// what lets a block in the world say which ITEM it is — which the save
    /// system needs, because at save time the hotbar stack that placed it is
    /// long gone. Several block prefabs (Bearing, Wheel, Engine, DriverSeat,
    /// Suspension) shipped with that field left null: nothing read it before, so
    /// nothing complained, and then every vehicle silently failed to save.
    ///
    /// Filling it in HERE rather than fixing the prefabs means it cannot regress
    /// — a new block prefab with an unassigned field still saves correctly, as
    /// long as its item is in the registry. The prefabs are fixed too, but this
    /// is the guarantee.
    /// </summary>
    private static void InitBlock(GameObject obj, GameObject prefab)
    {
        if (!obj.TryGetComponent<BlockHealth>(out var health))
            health = obj.AddComponent<BlockHealth>();

        if (obj.TryGetComponent<BaseBlock>(out var block) && block.definition == null)
        {
            block.definition = ItemRegistry.Instance?.ForBlockPrefab(prefab);

            if (block.definition == null)
                Debug.LogError($"[BlockPlacer] '{prefab.name}' has no ItemDefinition on the prefab " +
                               "and no registry entry pointing at it. Blocks placed from it CANNOT " +
                               "be saved — add its item to Assets/Resources/ItemRegistry.asset.");
        }

        // After the back-fill: durability is read off the definition, and a block
        // initialised without one counts as indestructible.
        health.Initialise();
    }

    /// <summary>Server-side placement helper for tools and world generation.</summary>
    [Server]
    public void PlaceAtPositions(GameObject prefab, Vector3[] positions, Quaternion rotation,
                                 BaseBlock anchorBlock = null, LiftController lift = null)
    {
        if (prefab == null || positions == null) return;

        Construct host = anchorBlock != null ? anchorBlock.construct : null;

        foreach (var pos in positions)
        {
            Construct target = host;
            Vector3Int cell;

            if (target == null)
            {
                Vector3Int worldCell = GridSnap.WorldToGrid(pos);
                target = ResolveWorldHost(worldCell);
                cell = target.WorldToCell(pos);
            }
            else
            {
                cell = target.WorldToCell(pos);
            }

            if (!target.IsCellFree(cell)) continue;

            Quaternion localRot = Quaternion.Inverse(target.transform.rotation) * rotation;
            BaseBlock block = PlaceSingle(prefab, target, cell, localRot);
            if (block == null) continue;

            ConstructResolver.OnBlockAdded(block);
            if (lift != null) lift.ServerNoteBuiltOn(block);
        }

        if (ConnectivityChecker.Instance != null)
            ConnectivityChecker.Instance.ResolveAll();
    }

    // ── Removal ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Removes a block. With a refund inventory (a survival player picking it
    /// up) the block, and any bearing bolted to it, is given back as items.
    /// </summary>
    [Server]
    public void RemoveBlock(BaseBlock block, PlayerInventory refund = null, bool alreadyRefunded = false)
    {
        if (block == null) return;

        if (refund != null && !alreadyRefunded && block.definition != null)
            refund.ServerAdd(block.definition, 1);

        // Smashed by a bot, or anything else that isn't a player picking it up.
        PowerManager.ServerEmptySupplies(block, refund);

        Construct host = block.construct;
        Vector3Int cell = block.cell;

        // A flush bearing bolted to this block has nothing left to hold on to.
        RemoveDependentMounts(block, refund);

        block.OnRemoved();

        if (block.TryGetComponent<NetworkObject>(out var netObj) && netObj.IsSpawned)
            ServerManager.Despawn(netObj);
        else
            Destroy(block.gameObject);

        if (host != null)
        {
            ConstructResolver.OnBlockRemoved(host, cell);

            if (ConnectivityChecker.Instance != null)
                ConnectivityChecker.Instance.ResolveConstruct(host);
        }
    }

    public void RemoveAtPosition(Vector3 worldPos)
    {
        BaseBlock b = GetBlockOrMountAt(worldPos);
        if (b != null) RemoveBlock(b);
    }

    [Server]
    private void RemoveDependentMounts(BaseBlock host, PlayerInventory refund = null)
    {
        if (host?.construct == null) return;

        var dependents = new List<MountJointBlock>();

        foreach (var mount in host.construct.mounts)
            if (mount != null && mount.HostBlock == host) dependents.Add(mount);

        foreach (var mount in dependents) RemoveBlock(mount, refund);
    }

    // ── Queries (dictionary lookups, not physics) ─────────────────────────────

    /// <summary>
    /// The block filling a world cell. Static constructs answer from the world
    /// index in O(1); dynamic ones are asked directly, and there are only ever
    /// a handful of those near the player.
    /// </summary>
    public BaseBlock GetBlockAt(Vector3 worldPos)
    {
        BaseBlock staticBlock = ConstructRegistry.BlockAt(worldPos);
        if (staticBlock != null) return staticBlock;

        foreach (var construct in Construct.All)
        {
            if (construct == null || construct.IsStatic) continue;

            BaseBlock b = construct.BlockAt(construct.WorldToCell(worldPos));
            if (b != null) return b;
        }

        return null;
    }

    /// <summary>Cell block at this position, or the flush mount sitting on that face.</summary>
    public BaseBlock GetBlockOrMountAt(Vector3 worldPos)
    {
        MountJointBlock mount = MountJointBlock.FlushMountAt(worldPos);
        if (mount != null) return mount;

        return GetBlockAt(worldPos);
    }

    public bool IsOccupiedAt(Vector3 worldPos) => GetBlockAt(worldPos) != null;
    public bool IsOccupied(Vector3Int gridPos) => IsOccupiedAt(GridSnap.GridToWorld(gridPos));

    // ── Startup ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Folds blocks that were placed in the scene by hand (or by world
    /// generation) into constructs, so everything obeys the same rules.
    /// </summary>
    [Server]
    private void AdoptSceneBlocks()
    {
        ConstructRegistry.Clear();

        foreach (var block in FindObjectsByType<BaseBlock>(FindObjectsSortMode.None))
        {
            if (block == null || block.construct != null) continue;

            block.gameObject.layer = GridSnap.BlockLayer;

            Vector3Int worldCell = GridSnap.WorldToGrid(block.transform.position);
            Construct host = ResolveWorldHost(worldCell);

            host.AddBlock(block,
                          host.WorldToCell(block.transform.position),
                          Quaternion.Inverse(host.transform.rotation) * block.transform.rotation);

            ConstructResolver.OnBlockAdded(block);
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
