// Scripts/Save/WorldCapture.cs
//
// Running scene → WorldSave.
//
// The interesting part is what this DOESN'T look at. It never touches the
// terrain, the trees, the ore or the water, because all of that is a pure
// function of the seed and re-emerges on load for free. It only reads:
//
//   • the seed and the clock
//   • the player
//   • the constructs the player built, cell by cell
//   • which seeded things the player has since removed or drawn down
//
// CONSTRUCT ORDERING is the one subtlety. A construct hanging off a bearing is
// not created directly on load — the bearing creates it. So a child has to be
// written AFTER the construct whose bearing owns it, and every parent
// reference points backwards. The depth sort at the bottom is what guarantees
// that, and it is why the restore side can be a single forward pass.
using System.Collections.Generic;
using UnityEngine;

public static class WorldCapture
{
    /// <summary>
    /// Blocks the last capture could not save, and what they were.
    ///
    /// A save that silently drops part of the world is the worst failure this
    /// system can have — worse than refusing to save at all, because the player
    /// only finds out after reloading, by which point the original is gone. So
    /// the count is surfaced all the way to the pause menu rather than left as a
    /// warning in a log nobody reads.
    /// </summary>
    public static int LastSkippedBlocks { get; private set; }

    public static readonly List<string> LastSkippedNames = new();

    public static WorldSave Capture(string worldName, int playSeconds)
    {
        LastSkippedBlocks = 0;
        LastSkippedNames.Clear();

        var save = new WorldSave
        {
            worldName       = string.IsNullOrWhiteSpace(worldName) ? "World" : worldName.Trim(),
            savedAtUtcTicks = System.DateTime.UtcNow.Ticks,
            playSeconds     = Mathf.Max(0, playSeconds),
        };

        WorldGenerator wg = WorldGenerator.Instance;
        if (wg != null)
        {
            save.seed       = wg.ActiveSeed;
            save.difficulty = wg.ActiveDifficulty;
        }

        var clock = Object.FindFirstObjectByType<DayNightCycle>();
        if (clock != null) save.timeOfDay = clock.timeOfDay;

        CapturePlayer(save);
        CaptureDeltas(save);
        CaptureConstructs(save);
        CaptureConnections(save);
        CaptureFarmOS(save);

        if (FarmManager.Instance != null) save.farmTiles = FarmManager.Instance.ServerCapture();
        CaptureDeployables(save);

        if (LastSkippedBlocks > 0)
            Debug.LogError($"[Save] {LastSkippedBlocks} block(s) could NOT be saved and will be " +
                           $"MISSING when this world is loaded:\n  " +
                           string.Join("\n  ", LastSkippedNames) +
                           "\nEvery block needs an ItemDefinition that is present in " +
                           "Assets/Resources/ItemRegistry.asset.");

        return save;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Player
    // ══════════════════════════════════════════════════════════════════════════

    private static void CapturePlayer(WorldSave save)
    {
        PlayerController pc = PlayerController.Instance;
        if (pc != null)
        {
            save.playerPosition = pc.transform.position;
            save.playerYaw      = pc.transform.eulerAngles.y;
        }

        PlayerInventory inv = PlayerInventory.LocalInstance;
        if (inv == null) return;

        save.backpackTier = (int)inv.Tier;

        NetworkItemStack[] slots = inv.ServerSnapshot();
        save.inventory = new List<SavedStack>(slots.Length);
        foreach (NetworkItemStack slot in slots)
            save.inventory.Add(slot.IsEmpty ? null : new SavedStack(slot.itemId, slot.amount));
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Deltas against the seeded world
    // ══════════════════════════════════════════════════════════════════════════

    private static void CaptureDeltas(WorldSave save)
    {
        // Destroyed harvestables were recorded as they happened — the object is
        // gone by now, so there is nothing left in the scene to scan for.
        save.harvestedIds = new List<int>(WorldDeltas.Harvested);

        // Damaged-but-standing ones, and drawn-down oil, ARE still in the scene.
        save.partialHits = new List<SavedHits>();
        save.oilLevels   = new List<SavedOil>();

        foreach (var kv in SaveId.Live)
        {
            SaveId tag = kv.Value;
            if (tag == null) continue;

            if (tag.TryGetComponent(out HarvestableResource h) && h.HitsTaken > 0)
                save.partialHits.Add(new SavedHits { id = kv.Key, hits = h.HitsTaken });

            if (tag.TryGetComponent(out OilDeposit oil) &&
                oil.currentOilAmount < oil.totalOilAmount - 0.01f)
                save.oilLevels.Add(new SavedOil { id = kv.Key, remaining = oil.currentOilAmount });
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Constructs
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Where each vehicle part ended up, so the wiring pass can refer to it.
    /// Filled during the block walk — the only place that already knows both the
    /// part and its construct index.
    /// </summary>
    private static readonly Dictionary<VehiclePart, SavedPartRef> partRefs = new();

    /// <summary>
    /// The same parts in CAPTURE order.
    ///
    /// Deliberately a list and not the dictionary's enumeration: Dictionary
    /// ordering is implementation-defined, and the wiring dedupe below uses
    /// "lower index writes the edge" as its tie-break. An order that is merely
    /// usually-stable would make a world encode to different bytes on different
    /// runs, which is the determinism the format works hard to keep.
    /// </summary>
    private static readonly List<VehiclePart> partOrder = new();

    private static void CaptureConstructs(WorldSave save)
    {
        partRefs.Clear();
        partOrder.Clear();

        List<Construct> ordered = OrderByDependency(Construct.All);

        var indexOf = new Dictionary<Construct, int>(ordered.Count);
        for (int i = 0; i < ordered.Count; i++) indexOf[ordered[i]] = i;

        save.constructs = new List<SavedConstruct>(ordered.Count);

        foreach (Construct c in ordered)
        {
            var saved = new SavedConstruct { isDynamic = !c.IsStatic };

            MountJointBlock parentMount = c.ParentMount;
            if (parentMount != null && parentMount.construct != null &&
                indexOf.TryGetValue(parentMount.construct, out int parentIndex))
            {
                saved.parentConstruct = parentIndex;
                saved.parentMountCell = parentMount.cell;
                saved.parentMountFace = parentMount.IsFlushMount
                    ? parentMount.faceDir
                    : Vector3Int.zero;
            }
            else if (saved.isDynamic)
            {
                saved.originPosition = c.transform.position;
                saved.originRotation = c.transform.rotation;
            }
            else
            {
                // Static constructs are grid-aligned by invariant, so the whole
                // pose collapses to one cell.
                saved.originCell = GridSnap.WorldToGrid(c.transform.position);
            }

            CaptureBlocks(c, saved, save.constructs.Count);
            save.constructs.Add(saved);
        }
    }

    private static void CaptureBlocks(Construct c, SavedConstruct into, int constructIndex)
    {
        // Construct.Blocks is the cell map, so it does NOT include flush mounts
        // (they sit between cells and are tracked in .mounts instead). Both
        // lists have to be walked or every bearing in the world vanishes.
        foreach (BaseBlock block in c.Blocks)
        {
            if (block == null) continue;
            SavedBlock saved = CaptureBlock(block);
            if (saved == null) continue;

            into.blocks.Add(saved);
            NotePart(block, constructIndex, saved.cell, Vector3Int.zero);
        }

        foreach (MountJointBlock mount in c.mounts)
        {
            if (mount == null || !mount.IsFlushMount) continue;
            SavedBlock saved = CaptureBlock(mount);
            if (saved == null) continue;

            saved.flushMount = true;
            saved.cell       = mount.hostCell;
            saved.faceDir    = mount.faceDir;
            into.blocks.Add(saved);

            // A bearing shares its cell with the block it is bolted to, so its
            // reference carries the face as well.
            NotePart(mount, constructIndex, mount.hostCell, mount.faceDir);
        }
    }

    private static void NotePart(BaseBlock block, int constructIndex, Vector3Int cell, Vector3Int face)
    {
        if (block is not VehiclePart part) return;
        if (partRefs.ContainsKey(part)) return;

        partRefs[part] = new SavedPartRef
        {
            construct = constructIndex,
            cell      = cell,
            face      = face,
        };
        partOrder.Add(part);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Wiring
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// The Connector-tool graph, as one entry per wire.
    ///
    /// Connections are two-way (VehiclePart.AddConnection writes both sides), so
    /// walking every part's list would emit each wire twice. Ordering by the
    /// index each part was captured at gives a stable, cheap dedupe — and a
    /// stable one matters, because identical worlds must still encode to
    /// identical bytes.
    /// </summary>
    private static void CaptureConnections(WorldSave save)
    {
        save.connections = new List<SavedConnection>();
        if (partOrder.Count == 0) return;

        var index = new Dictionary<VehiclePart, int>(partOrder.Count);
        for (int i = 0; i < partOrder.Count; i++) index[partOrder[i]] = i;

        for (int i = 0; i < partOrder.Count; i++)
        {
            VehiclePart part = partOrder[i];
            if (part == null) continue;

            foreach (VehiclePart other in part.connections)
            {
                if (other == null) continue;
                if (!index.TryGetValue(other, out int j)) continue;  // its block wasn't saved
                if (i >= j) continue;                                // the other end writes this edge

                save.connections.Add(new SavedConnection
                {
                    a = partRefs[part],
                    b = partRefs[other],
                });
            }
        }
    }

    private static SavedBlock CaptureBlock(BaseBlock block)
    {
        string itemId = ItemRegistry.Instance?.GetId(block.definition);
        if (string.IsNullOrEmpty(itemId))
        {
            LastSkippedBlocks++;

            string name = block.definition == null
                ? $"{block.name} (no ItemDefinition on the block)"
                : $"{block.name} (item '{block.definition.name}' is not in the ItemRegistry)";

            if (!LastSkippedNames.Contains(name)) LastSkippedNames.Add(name);
            return null;
        }

        var saved = new SavedBlock
        {
            itemId   = itemId,
            cell     = block.cell,
            rotation = block.transform.localRotation,
        };

        BlockStateCodec.Capture(block, saved);
        return saved;
    }

    /// <summary>
    /// Parents before children.
    ///
    /// Depth is the number of bearings between a construct and the chassis it
    /// ultimately hangs off, so sorting by it puts every construct after the one
    /// that will create it. The guard on the walk is there because a corrupt
    /// joint graph must not hang the save.
    /// </summary>
    private static List<Construct> OrderByDependency(List<Construct> all)
    {
        var kept  = new List<Construct>(all.Count);
        var depth = new Dictionary<Construct, int>(all.Count);

        foreach (Construct c in all)
        {
            if (c == null) continue;
            // A construct with no blocks and no mounts is a husk mid-despawn.
            if (c.BlockCount == 0 && c.mounts.Count == 0) continue;

            int d = 0;
            Construct walk = c;
            while (walk != null && walk.ParentMount != null && d < 64)
            {
                walk = walk.ParentMount.construct;
                if (walk == c) break; // cycle
                d++;
            }

            depth[c] = d;
            kept.Add(c);
        }

        kept.Sort((a, b) => depth[a].CompareTo(depth[b]));
        return kept;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  FarmOS laptop
    // ══════════════════════════════════════════════════════════════════════════

    // ══════════════════════════════════════════════════════════════════════════
    //  Drones and docks
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>The item that deploys a prefab carrying component T (Drone, Dock).</summary>
    public static string DeployItemFor<T>() where T : Component
    {
        ItemRegistry reg = ItemRegistry.Instance;
        if (reg == null) return null;
        foreach (ItemDefinition item in reg.items)
            if (item != null && item.deployablePrefab != null && item.deployablePrefab.GetComponent<T>() != null)
                return reg.GetId(item);
        return null;
    }

    private static void CaptureDeployables(WorldSave save)
    {
        save.deployables = new List<SavedDeployable>();

        // Pods are blocks now and save with their construct; a drone names its
        // pod by position.

        string droneId = DeployItemFor<FarmOS.DroneController>();
        if (droneId != null)
            foreach (FarmOS.DroneController d in FarmOS.DroneController.All)
            {
                if (d == null) continue;
                var saved = new SavedDeployable
                {
                    itemId = droneId,
                    script = d.SaveScript(),   // first: the rest has to match where it stopped
                    position = d.RestPosition,
                    yaw = d.transform.eulerAngles.y,
                    energy = d.Energy,
                    name = d.CustomName,
                    hasPod = d.HomePod != null,
                    podPosition = d.HomePod != null ? d.HomePod.transform.position : Vector3.zero,
                    housed = d.IsHome,
                    origin = d.Origin,
                };
                DroneCargo cargo = d.GetComponent<DroneCargo>();
                if (cargo != null && cargo.TotalItems > 0)
                {
                    saved.cargo = new List<SavedStack>();
                    foreach (ItemStack s in cargo.Snapshot())
                    {
                        string id = s?.item != null ? ItemRegistry.Instance.GetId(s.item) : null;
                        saved.cargo.Add(string.IsNullOrEmpty(id) ? null : new SavedStack(id, s.amount));
                    }
                }
                save.deployables.Add(saved);
            }
    }

    private static void CaptureFarmOS(WorldSave save)
    {
        save.unlockIds = new List<string>();
        foreach (FarmOS.UnlockDef def in FarmOS.UnlockManager.Definitions)
            if (FarmOS.UnlockManager.IsUnlocked(def.Id)) save.unlockIds.Add(def.Id);

        GameRules.WriteTo(save);

        save.files = new List<SavedFile>();
        CollectFiles(FarmOS.VirtualFileSystem.Instance, "/", save.files, 0);
    }

    private static void CollectFiles(FarmOS.VirtualFileSystem fs, string folder,
                                     List<SavedFile> into, int depth)
    {
        if (fs == null || depth > 16) return;

        foreach ((string path, bool isFolder) in fs.ListChildren(folder))
        {
            if (isFolder)
            {
                into.Add(new SavedFile { path = path, folder = true });
                CollectFiles(fs, path, into, depth + 1);
            }
            else
            {
                into.Add(new SavedFile { path = path, folder = false, content = fs.ReadFile(path) });
            }
        }
    }
}
