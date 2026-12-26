// Scripts/Save/WorldSave.cs
//
// THE SAVE MODEL — and the reason a FarmOS world fits in a few kilobytes.
//
// A save does not contain the world. It contains the SEED plus everything the
// player changed about the world, which is a tiny fraction of it:
//
//   the terrain               → regenerated from the seed (0 bytes)
//   700 trees, 280 rocks, ore → regenerated from the seed (0 bytes)
//   the 40 trees you chopped  → 40 varint ids (~60 bytes)
//   your base                 → one entry per block you placed
//
// This is the same bargain Scrap Mechanic makes, and it is why the file stays
// small no matter how big the island is: world size costs nothing, only your
// own work does.
//
// Everything here is plain data with string ids — no ScriptableObject
// references, no Unity objects. SaveCodec turns it into bytes, WorldCapture
// fills it from a running scene, WorldRestore plays it back into one. Keeping
// the model dumb is what lets those three be tested and changed separately.
using System.Collections.Generic;
using UnityEngine;

public sealed class WorldSave
{
    /// <summary>
    /// Bumped whenever the byte layout changes. Newer files are refused, not
    /// misread; older ones are still read, with the sections they predate left
    /// at their defaults.
    ///
    /// v2 added <see cref="connections"/> — the Connector-tool wiring graph.
    /// v3 added <see cref="farmTiles"/> — tilled soil and the crops on it.
    /// v4 added <see cref="deployables"/> — drones (with their cargo) and charging docks.
    /// v5 added <see cref="allowCheats"/>, <see cref="ops"/> and <see cref="gameRules"/>.
    /// v6 added each drone's name, home pod and running script (before, the pod was lost).
    /// v7 added the point each drone's position() measures from.
    /// </summary>
    public const int Version = 7;

    // ── Identity / meta (written UNCOMPRESSED so the menu can list worlds) ────
    public string     worldName  = "New World";
    public int        seed;
    public Difficulty difficulty = Difficulty.Normal;
    public long       savedAtUtcTicks;
    public int        playSeconds;

    // ── World clock ───────────────────────────────────────────────────────────
    public float timeOfDay = 0.3f;

    // ── Player ────────────────────────────────────────────────────────────────
    public Vector3 playerPosition;
    public float   playerYaw;
    public int     backpackTier;
    /// <summary>One entry per inventory slot, in slot order. Empty slots are null.</summary>
    public List<SavedStack> inventory = new();

    // ── Deltas against the seeded world ───────────────────────────────────────
    /// <summary>Ids of harvestables (trees, stumps, rocks) that are gone.</summary>
    public List<int> harvestedIds = new();
    /// <summary>Harvestables that are damaged but still standing.</summary>
    public List<SavedHits> partialHits = new();
    /// <summary>Oil deposits that have been drawn down.</summary>
    public List<SavedOil> oilLevels = new();

    // ── Player-built structures ───────────────────────────────────────────────
    public List<SavedConstruct> constructs = new();

    /// <summary>
    /// The Connector-tool wiring between vehicle parts.
    ///
    /// Kept separate from the constructs because it IS separate: an engine
    /// driving a bearing is a logical edge in VehiclePart.connections, with no
    /// relationship to where either block sits. Rebuilding every block in the
    /// right cell therefore restores the vehicle's SHAPE and none of its
    /// wiring — which is exactly what the first play-test showed.
    /// </summary>
    public List<SavedConnection> connections = new();

    /// <summary>Every tilled 2x2 farm tile, with its crop, growth and wetness.</summary>
    public List<SavedFarmTile> farmTiles = new();

    /// <summary>Drones and charging docks placed from the hotbar.</summary>
    public List<SavedDeployable> deployables = new();

    // ── FarmOS laptop ─────────────────────────────────────────────────────────
    public List<string>   unlockIds = new();
    public List<SavedFile> files    = new();

    // ── Admin (v5) ────────────────────────────────────────────────────────────
    /// <summary>Whether world-changing Terminal commands may run. Worlds saved before v5 load with cheats off.</summary>
    public bool allowCheats;
    /// <summary>Players (by name) who may use the Terminal besides the host.</summary>
    public List<string> ops = new();
    /// <summary>GameRules.Serialize(): only rules that differ from their default.</summary>
    public string gameRules = "";

    /// <summary>Total blocks across every construct — shown in the world list.</summary>
    public int BlockCount
    {
        get
        {
            int n = 0;
            foreach (var c in constructs) n += c.blocks.Count;
            return n;
        }
    }
}

/// <summary>An inventory/container slot. Null in a list means "empty slot".</summary>
public sealed class SavedStack
{
    public string itemId;
    public int    amount;

    public SavedStack() { }
    public SavedStack(string itemId, int amount) { this.itemId = itemId; this.amount = amount; }

    public bool IsEmpty => string.IsNullOrEmpty(itemId) || amount <= 0;
}

/// <summary>
/// Points at one placed block, for referring to it from outside its construct.
///
/// A cell alone is not enough: a flush mount (a bearing) SHARES its cell with
/// the block it is bolted to, so the face is what tells the two apart. Same
/// shape as the parent-mount reference on SavedConstruct, and resolved the same
/// way on load.
/// </summary>
public struct SavedPartRef
{
    public int        construct;
    public Vector3Int cell;
    /// <summary>The flush mount's face, or zero for an ordinary cell-filling block.</summary>
    public Vector3Int face;
}

/// <summary>One undirected wire between two vehicle parts. Written once per pair.</summary>
public struct SavedConnection
{
    public SavedPartRef a;
    public SavedPartRef b;
}

/// <summary>A deployed drone or dock. Restored owned by the host.</summary>
public sealed class SavedDeployable
{
    /// <summary>The ItemDefinition whose deployablePrefab this is.</summary>
    public string  itemId;
    public Vector3 position;
    public float   yaw;
    /// <summary>Drones: battery. Ignored for docks.</summary>
    public float   energy = -1f;
    /// <summary>Drones: cargo hold, one entry per slot (null = empty).</summary>
    public List<SavedStack> cargo;
    /// <summary>Drones: the name typed in the pod window (empty = default).</summary>
    public string name;
    /// <summary>Drones: index (among the saved pods, in save order) of its home pod; -1 = none.</summary>
    public int podIndex = -1;
    /// <summary>Drones: inside its home pod when saved.</summary>
    public bool housed;
    /// <summary>Drones: world position of its home pod (pods are blocks, saved with the constructs).</summary>
    public bool hasPod;
    public Vector3 podPosition;
    /// <summary>What the drone's position() measures from. Null in saves before v7.</summary>
    public Vector3? origin;
    /// <summary>Drones: the running script and where it is (DroneController.SaveScript); null = none.</summary>
    public byte[] script;
    /// <summary>From a save older than v6, which didn't store the pod.</summary>
    public bool podUnknown;
}

/// <summary>One tilled farm tile (FarmGrid coordinates).</summary>
public struct SavedFarmTile
{
    public int    x, z;
    /// <summary>CropDefinition asset name, or empty for bare soil.</summary>
    public string cropId;
    /// <summary>0..1, 1 = ripe.</summary>
    public float  growth;
    public float  wetSeconds;
}

public struct SavedHits
{
    public int id;
    public int hits;
}

public struct SavedOil
{
    public int   id;
    public float remaining;
}

public sealed class SavedFile
{
    public string path;
    public bool   folder;
    public string content;
}

/// <summary>
/// One construct — a base, a vehicle chassis, or one body of a jointed
/// creation.
///
/// A STATIC construct is grid-aligned by invariant (see Construct.ServerCreate),
/// so its whole world pose is three integers. A DYNAMIC one needs a real pose.
/// A construct that hangs off a bearing needs neither: it is recreated by the
/// mount it belongs to, which is what <see cref="parentConstruct"/> records.
/// </summary>
public sealed class SavedConstruct
{
    public bool isDynamic;

    /// <summary>Static constructs: world grid cell of the construct origin.</summary>
    public Vector3Int originCell;

    /// <summary>Dynamic constructs: world pose. Ignored when this is a mount child.</summary>
    public Vector3    originPosition;
    public Quaternion originRotation = Quaternion.identity;

    /// <summary>Index of the construct whose mount owns this one, or -1.</summary>
    public int parentConstruct = -1;

    /// <summary>Cell of the owning mount inside the parent construct.</summary>
    public Vector3Int parentMountCell;

    /// <summary>
    /// Face the owning mount is bolted to, when it is a FLUSH mount (a bearing).
    /// Flush mounts share a cell with the block they are bolted to, so the cell
    /// alone is ambiguous — the face is what tells the two apart on restore.
    /// Zero means the mount is an ordinary cell-filling block.
    /// </summary>
    public Vector3Int parentMountFace;

    public List<SavedBlock> blocks = new();
}

public sealed class SavedBlock
{
    public string     itemId;
    public Vector3Int cell;
    public Quaternion rotation = Quaternion.identity;

    /// <summary>
    /// True for a flush mount (a bearing): it lives ON the face between two
    /// cells rather than filling one, so it is restored through the mount path
    /// with <see cref="faceDir"/> rather than as an ordinary block.
    /// </summary>
    public bool       flushMount;
    public Vector3Int faceDir;

    // ── Optional per-block state ──────────────────────────────────────────────
    /// <summary>Container contents (chest, vault). Null when the block holds none.</summary>
    public List<SavedStack> stacks;

    /// <summary>Fluid contents (tank, port, pump). Null when empty or not a tank.</summary>
    public string fluidId;
    public float  fluidAmount;

    /// <summary>Block-type-specific bits. See <see cref="BlockStateCodec"/>.</summary>
    public int flags;

    public bool HasStacks => stacks != null && stacks.Count > 0;
    public bool HasFluid  => !string.IsNullOrEmpty(fluidId) && fluidAmount > 0.0001f;
    public bool HasState  => HasStacks || HasFluid || flags != 0;
}

/// <summary>
/// Header read from a save file WITHOUT decompressing it — the world list needs
/// a name and a timestamp, not a hundred kilobytes of blocks.
/// </summary>
public sealed class SaveHeader
{
    public string     slotId;
    public string     worldName;
    public int        seed;
    public Difficulty difficulty;
    public long       savedAtUtcTicks;
    public int        playSeconds;
    public int        blockCount;
    public int        fileBytes;

    public System.DateTime SavedAtLocal =>
        new System.DateTime(savedAtUtcTicks, System.DateTimeKind.Utc).ToLocalTime();

    public string PlayTimeShort
    {
        get
        {
            int h = playSeconds / 3600;
            int m = (playSeconds % 3600) / 60;
            return h > 0 ? $"{h}h {m}m" : $"{m}m";
        }
    }

    public string SizeShort =>
        fileBytes >= 1024 * 1024 ? $"{fileBytes / (1024f * 1024f):0.0} MB"
      : fileBytes >= 1024        ? $"{fileBytes / 1024f:0.0} KB"
                                 : $"{fileBytes} B";
}
