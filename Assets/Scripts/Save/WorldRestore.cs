// Scripts/Save/WorldRestore.cs
//
// WorldSave → running scene.
//
// This runs AFTER the world has been generated from the seed, and its whole job
// is to subtract and add the player's changes:
//
//   1. remove the seeded things the player removed
//   2. rebuild the constructs the player built
//   3. put the player, their inventory and the clock back
//
// Constructs are rebuilt by REPLAYING PLACEMENT rather than by deserialising
// object state. Every block goes in through the same BlockPlacer path a player
// click uses, so pairing, multiblock grouping, collider merging, mass and
// joints are all established by the systems that own them instead of being
// reconstructed here. That is the difference between a save format that keeps
// working as the building system grows and one that quietly rots.
//
// Order within a construct matters twice:
//   • ordinary blocks before flush mounts, because a bearing needs something
//     to bolt to and PlaceFlushMount refuses an empty host cell;
//   • parents before children, which WorldCapture already guaranteed by
//     writing them in dependency order.
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public static class WorldRestore
{
    /// <summary>0-1 progress of the restore pass, for the loading screen.</summary>
    public static float Progress01 { get; private set; }

    /// <summary>
    /// Applies a save to the freshly generated world. Runs as a coroutine so a
    /// large base doesn't stall the frame — a 5000-block restore is thousands
    /// of Instantiate calls and would otherwise look like a hang.
    /// </summary>
    public static IEnumerator Apply(WorldSave save)
    {
        if (save == null) { Progress01 = 1f; yield break; }

        Progress01 = 0f;
        WorldDeltas.Restoring = true;

        ApplyClock(save);
        yield return null;

        ApplyHarvestDeltas(save);
        Progress01 = 0.15f;
        yield return null;

        yield return ApplyConstructs(save);

        // Strictly after every construct is built: a wire can span a bearing,
        // so both endpoints only exist once the whole creation is back.
        ApplyConnections(save);
        Progress01 = 0.85f;

        yield return ApplyPlayer(save);
        ApplyFarmOS(save);

        // Farmland is independent of blocks; applied with the rest of the deltas.
        if (FarmManager.Instance != null) FarmManager.Instance.ServerRestore(save.farmTiles);

        // After the player: deployables are handed to the host's connection.
        ApplyDeployables(save);

        // The delta set becomes the live one: the next save must still know
        // about trees cleared in an earlier session.
        WorldDeltas.Harvested.Clear();
        foreach (int id in save.harvestedIds) WorldDeltas.Harvested.Add(id);

        WorldDeltas.Restoring = false;

        // One settle to anchor everything, refresh joints and rebuild colliders.
        if (ConnectivityChecker.Instance != null) ConnectivityChecker.Instance.ResolveAll();

        Progress01 = 1f;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Clock
    // ══════════════════════════════════════════════════════════════════════════

    private static void ApplyClock(WorldSave save)
    {
        var clock = Object.FindFirstObjectByType<DayNightCycle>();
        if (clock != null) clock.timeOfDay = Mathf.Repeat(save.timeOfDay, 1f);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Seeded-world deltas
    // ══════════════════════════════════════════════════════════════════════════

    private static void ApplyHarvestDeltas(WorldSave save)
    {
        foreach (int id in save.harvestedIds)
        {
            SaveId tag = SaveId.Find(id);
            if (tag == null) continue;

            // A tree is a Stump + Trunk pair with an id each, so destroying the
            // trunk's object correctly leaves a chopped-but-not-dug stump.
            Object.Destroy(tag.gameObject);
        }

        foreach (SavedHits h in save.partialHits)
        {
            var res = SaveId.Component<HarvestableResource>(h.id);
            if (res != null) res.RestoreHits(h.hits);
        }

        foreach (SavedOil o in save.oilLevels)
        {
            var oil = SaveId.Component<OilDeposit>(o.id);
            if (oil != null) oil.currentOilAmount = Mathf.Clamp(o.remaining, 0f, oil.totalOilAmount);
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Constructs
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>Blocks placed between yields. Small enough to keep the loading bar moving.</summary>
    private const int BlocksPerFrame = 64;

    private static IEnumerator ApplyConstructs(WorldSave save)
    {
        restored.Clear();
        if (save.constructs.Count == 0) yield break;

        BlockPlacer placer = BlockPlacer.Instance;
        if (placer == null)
        {
            Debug.LogError("[Save] No BlockPlacer in the scene — constructs cannot be restored.");
            yield break;
        }

        ClearExistingConstructs();
        yield return null;

        restored.Clear();
        List<Construct> built = restored;
        int totalBlocks = Mathf.Max(1, save.BlockCount);
        int placed = 0;

        foreach (SavedConstruct saved in save.constructs)
        {
            Construct construct = CreateConstruct(saved, built);
            built.Add(construct);
            if (construct == null) continue;

            // Ordinary blocks first — a flush mount refuses to bolt to nothing.
            foreach (SavedBlock b in saved.blocks)
            {
                if (b.flushMount) continue;
                PlaceRestoredBlock(placer, construct, b);

                if (++placed % BlocksPerFrame == 0)
                {
                    Progress01 = 0.15f + 0.70f * placed / totalBlocks;
                    yield return null;
                }
            }

            foreach (SavedBlock b in saved.blocks)
            {
                if (!b.flushMount) continue;
                PlaceRestoredMount(placer, construct, b);

                if (++placed % BlocksPerFrame == 0)
                {
                    Progress01 = 0.15f + 0.70f * placed / totalBlocks;
                    yield return null;
                }
            }
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Wiring
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Replays the Connector-tool graph.
    ///
    /// Rebuilding the blocks restores a vehicle's shape; this restores what
    /// makes it a vehicle. Without it every creation loads visually intact and
    /// completely inert, needing the engine re-wired to its bearings by hand —
    /// which is exactly what the first play-test found.
    /// </summary>
    private static void ApplyConnections(WorldSave save)
    {
        if (save.connections.Count == 0) return;

        VehicleManager vm = VehicleManager.Instance;
        if (vm == null)
        {
            Debug.LogError("[Save] No VehicleManager in the scene — vehicle wiring was not restored.");
            return;
        }

        int wired = 0, missing = 0;

        foreach (SavedConnection c in save.connections)
        {
            VehiclePart a = ResolvePart(c.a);
            VehiclePart b = ResolvePart(c.b);

            if (a == null || b == null) { missing++; continue; }

            vm.ServerRestoreConnection(a, b);
            wired++;
        }

        if (missing > 0)
            Debug.LogWarning($"[Save] {missing} of {save.connections.Count} connection(s) could not be " +
                              "restored because one end is missing — those parts will need re-wiring.");

        if (wired > 0) Debug.Log($"[Save] Restored {wired} vehicle connection(s).");
    }

    /// <summary>
    /// Resolves a saved reference against the constructs just rebuilt. The face
    /// is what disambiguates a bearing from the block it is bolted to, which
    /// share a cell.
    /// </summary>
    private static VehiclePart ResolvePart(SavedPartRef r)
    {
        if (r.construct < 0 || r.construct >= restored.Count) return null;

        Construct c = restored[r.construct];
        if (c == null) return null;

        if (r.face != Vector3Int.zero) return c.MountOnFace(r.cell, r.face) as VehiclePart;
        return c.BlockAt(r.cell) as VehiclePart;
    }

    /// <summary>
    /// The constructs built by the last ApplyConstructs pass, indexed as the
    /// save indexes them. Entries can be null where a construct was dropped.
    /// </summary>
    private static readonly List<Construct> restored = new();

    /// <summary>
    /// A save is authoritative about what exists, so anything already standing
    /// — blocks authored into GameWorld and adopted at server start — has to go
    /// first. Otherwise loading a world in which the player demolished the
    /// starter structure would put it straight back.
    /// </summary>
    private static void ClearExistingConstructs()
    {
        for (int i = Construct.All.Count - 1; i >= 0; i--)
        {
            Construct c = Construct.All[i];
            if (c != null) c.ServerDespawn();
        }
        ConstructRegistry.Clear();
    }

    private static Construct CreateConstruct(SavedConstruct saved, List<Construct> built)
    {
        // A construct on a bearing is not created directly: the bearing creates
        // it, exactly as it does when a player first builds on one.
        if (saved.parentConstruct >= 0)
        {
            if (saved.parentConstruct >= built.Count)
            {
                Debug.LogWarning("[Save] Construct references a parent that comes later in the file — skipped.");
                return null;
            }

            Construct parent = built[saved.parentConstruct];
            if (parent == null) return null;

            MountJointBlock mount = FindMount(parent, saved.parentMountCell, saved.parentMountFace);
            if (mount == null)
            {
                Debug.LogWarning($"[Save] Mount at {saved.parentMountCell} is missing — " +
                                  "the parts attached to it were dropped.");
                return null;
            }

            return mount.EnsureChildConstruct();
        }

        if (saved.isDynamic)
            return Construct.ServerCreate(saved.originPosition, saved.originRotation, true);

        // ServerCreate re-snaps a static origin to the grid anyway; passing the
        // cell centre just means it has nothing to correct.
        return Construct.ServerCreate(GridSnap.GridToWorld(saved.originCell), Quaternion.identity, false);
    }

    /// <summary>
    /// A flush mount shares its cell with the block it is bolted to, so the cell
    /// alone cannot identify it — the face does.
    /// </summary>
    private static MountJointBlock FindMount(Construct parent, Vector3Int cell, Vector3Int face)
    {
        if (face != Vector3Int.zero) return parent.MountOnFace(cell, face);
        return parent.BlockAt(cell) as MountJointBlock;
    }

    private static void PlaceRestoredBlock(BlockPlacer placer, Construct construct, SavedBlock saved)
    {
        GameObject prefab = PrefabFor(saved.itemId);
        if (prefab == null) return;

        BaseBlock block = placer.ServerRestoreBlock(prefab, construct, saved.cell, saved.rotation);
        if (block != null) BlockStateCodec.Apply(block, saved);
    }

    private static void PlaceRestoredMount(BlockPlacer placer, Construct construct, SavedBlock saved)
    {
        GameObject prefab = PrefabFor(saved.itemId);
        if (prefab == null) return;

        MountJointBlock mount = placer.ServerRestoreFlushMount(
            prefab, construct, saved.cell, saved.faceDir, saved.rotation);

        if (mount != null) BlockStateCodec.Apply(mount, saved);
    }

    private static GameObject PrefabFor(string itemId)
    {
        ItemDefinition def = ItemRegistry.Instance?.Get(itemId);
        if (def == null)
        {
            Debug.LogWarning($"[Save] Unknown item '{itemId}' — a block was dropped. " +
                              "Was it removed from the ItemRegistry?");
            return null;
        }
        if (def.blockPrefab == null)
        {
            Debug.LogWarning($"[Save] Item '{itemId}' has no blockPrefab — a block was dropped.");
            return null;
        }
        return def.blockPrefab;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Player
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// How long to wait for the local player object before giving up on the
    /// inventory. FishNet spawns it while the world is still generating, so it
    /// is normally already there — but "normally" is not a guarantee on a slow
    /// machine, and silently dropping someone's inventory is the worst possible
    /// failure for a save system.
    /// </summary>
    private const float PlayerWaitSeconds = 15f;

    private static IEnumerator ApplyPlayer(WorldSave save)
    {
        // The pose is handed over first and unconditionally: it is stored on the
        // TYPE, so it is waiting for whichever player object spawns rather than
        // needing one to exist now.
        PlayerController.SetRestoredSpawn(save.playerPosition, save.playerYaw);

        float waited = 0f;
        while (PlayerInventory.LocalInstance == null && waited < PlayerWaitSeconds)
        {
            waited += Time.unscaledDeltaTime;
            yield return null;
        }

        PlayerInventory inv = PlayerInventory.LocalInstance;
        if (inv == null)
        {
            Debug.LogError("[Save] The local player never spawned — inventory was not restored. " +
                           "Nothing has been written, so quitting without saving keeps the old file.");
            yield break;
        }

        inv.ServerSetTier((BackpackTier)save.backpackTier);

        var slots = new NetworkItemStack[save.inventory.Count];
        for (int i = 0; i < slots.Length; i++)
        {
            SavedStack s = save.inventory[i];
            slots[i] = s == null || s.IsEmpty
                ? NetworkItemStack.Empty
                : new NetworkItemStack { itemId = s.itemId, amount = s.amount };
        }
        inv.ServerRestore(slots);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  FarmOS laptop
    // ══════════════════════════════════════════════════════════════════════════

    // ══════════════════════════════════════════════════════════════════════════
    //  Drones and docks
    // ══════════════════════════════════════════════════════════════════════════

    private static void ApplyDeployables(WorldSave save)
    {
        if (save.deployables == null || save.deployables.Count == 0) return;

        var server = FishNet.InstanceFinder.ServerManager;
        var owner = PlayerInventory.LocalInstance != null ? PlayerInventory.LocalInstance.Owner : null;
        if (server == null || !server.Started) return;

        // Pods are blocks, already rebuilt with the constructs.
        var pods = new List<FarmOS.ChargingDock>(FarmOS.ChargingDock.All);

        foreach (SavedDeployable d in save.deployables)
        {
            ItemDefinition item = ItemRegistry.Instance?.Get(d.itemId);
            if (item == null || item.deployablePrefab == null)
            {
                Debug.LogWarning($"[Save] Deployable '{d.itemId}' is not in the ItemRegistry — skipped.");
                continue;
            }
            if (item.deployablePrefab.GetComponent<FarmOS.ChargingDock>() != null) continue;   // old deployable pod: pods are blocks now

            ItemStack[] stacks = null;
            if (d.cargo != null)
            {
                stacks = new ItemStack[DroneCargo.Slots];
                for (int i = 0; i < stacks.Length && i < d.cargo.Count; i++)
                {
                    SavedStack s = d.cargo[i];
                    ItemDefinition def = s != null && !s.IsEmpty ? ItemRegistry.Instance.Get(s.itemId) : null;
                    stacks[i] = def != null ? new ItemStack(def, s.amount) : null;
                }
            }

            bool isDrone = item.deployablePrefab.GetComponent<FarmOS.DroneController>() != null;
            FarmOS.ChargingDock home = null;
            if (isDrone && d.hasPod)
            {
                float best = 0.75f;
                foreach (FarmOS.ChargingDock p in pods)
                    if (p != null && Vector3.Distance(p.transform.position, d.podPosition) < best)
                    { best = Vector3.Distance(p.transform.position, d.podPosition); home = p; }
            }

            // Drones from before pods were blocks: give them the first free pod.
            bool legacy = isDrone && home == null && d.podUnknown;
            if (legacy)
                foreach (FarmOS.ChargingDock p in pods)
                    if (p != null && p.IsEmpty) { home = p; break; }

            if (home != null && (d.housed || legacy) && home.IsEmpty)
            {
                FarmOS.DroneController inside = home.ServerSpawnDroneInside(item.deployablePrefab, owner, d.name, d.energy, stacks);
                if (inside != null) inside.LoadScript(d.script);
                continue;
            }

            GameObject go = Object.Instantiate(item.deployablePrefab, d.position,
                                               Quaternion.Euler(0f, d.yaw, 0f));

            var drone = go.GetComponent<FarmOS.DroneController>();
            if (drone != null && d.energy >= 0f) drone.energy = Mathf.Clamp(d.energy, 0f, drone.maxEnergy);
            if (stacks != null) go.GetComponent<DroneCargo>()?.Restore(stacks);

            var nob = go.GetComponent<FishNet.Object.NetworkObject>();
            if (nob == null) { Object.Destroy(go); continue; }
            server.Spawn(nob, owner);

            if (drone != null)
            {
                if (home != null) drone.ServerSetHome(home);
                if (!string.IsNullOrEmpty(d.name)) drone.ServerSetName(d.name);
                if (d.origin.HasValue) drone.RestoreOrigin(d.origin.Value);
                drone.LoadScript(d.script);
            }
        }
    }

    private static void ApplyFarmOS(WorldSave save)
    {
        FarmOS.UnlockManager.ResetAll();
        foreach (string id in save.unlockIds) FarmOS.UnlockManager.Unlock(id);

        // Files are MERGED, not replaced. The laptop's filesystem is shared
        // across worlds today, and silently deleting scripts the player wrote
        // in another world would be a much worse bug than a stale file.
        var fs = FarmOS.VirtualFileSystem.Instance;
        if (fs == null) return;

        foreach (SavedFile f in save.files)
        {
            if (string.IsNullOrEmpty(f.path)) continue;

            if (f.folder) fs.CreateFolder(f.path);
            else if (!fs.WriteFile(f.path, f.content ?? "")) fs.CreateFile(f.path, f.content ?? "");
        }
    }
}
