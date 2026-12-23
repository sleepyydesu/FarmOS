// Scripts/FarmOS/Drone/DronePodBlock.cs
//
// The Drone Pod as a BLOCK: one 1x1x1 cell on the build grid, placed and
// rotated like any other block, so it lines up with chests, vaults and pipes,
// and nothing else can be built into its space. Its networked behaviour (who
// is inside, the doors and lift, the RPCs) lives on the ChargingDock component
// on the same object; this is the part the building system and the pipes see.
//
// The standard Item Port is on its FRONT face (the block's forward). What the
// port touches decides where unload() sends the drone's cargo:
//   • a chest or vault block right against it  → straight in;
//   • an item pipe joined to it               → the pod pushes into that pipe
//     network until the hold is empty, like a chest set to Push.
//
// It needs power to charge a drone (nothing while idle): it is a part on the
// power network, wired with the Connector like a pump.
using UnityEngine;

public class DronePodBlock : VehiclePart, IItemPipeEndpoint, IItemPortFaces, IPowerUser
{
    [Tooltip("Watts it needs while a drone charges in it. With less, it charges slower.")]
    [Min(0f)] public float chargeWatts = 30f;

    public PowerLink Power { get; } = new();
    public float WantedWatts => Dock != null && Dock.ServerCharging ? chargeWatts : 0f;

    /// <summary>Wired with the Connector, to anything on the power network.</summary>
    public override bool CanConnectTo(VehiclePart other) => base.CanConnectTo(other) && other is IPowerNode;

    [Tooltip("Items per second the pod pushes into a pipe while unloading.")]
    [Min(0.5f)] public float itemsPerSecond = 12f;

    /// <summary>Keeps its own collider (not the construct's merged one), so aiming at the pod finds the pod.</summary>
    public override bool MergesCollider => false;

    private FarmOS.ChargingDock dock;
    public FarmOS.ChargingDock Dock => dock != null ? dock : (dock = GetComponent<FarmOS.ChargingDock>());

    /// <summary>Server: an unload() into a pipe is in progress.</summary>
    [System.NonSerialized] public bool pushing;

    /// <summary>Server: during a filtered unload() into a pipe, what the pipe may take.</summary>
    [System.NonSerialized] public IItemContainer pushView;

    // ── Port ─────────────────────────────────────────────────────────────

    /// <summary>The port's direction in construct cells.</summary>
    public Vector3Int PortDir => ItemPortArt.ConstructDir(this, Vector3.forward);

    public bool HasItemPortToward(Vector3Int constructDir) => constructDir == PortDir;

    /// <summary>The block right in front of the port, or null.</summary>
    public BaseBlock BlockAtPort => construct != null ? construct.BlockAt(cell + PortDir) : null;

    /// <summary>A chest or vault plugged straight into the port.</summary>
    public IItemContainer DirectContainer
    {
        get
        {
            BaseBlock b = BlockAtPort;
            if (b is ChestBlock || b is StorageVaultBlock)
                return StorageManager.ResolveContainer(b.GetComponent<FishNet.Object.NetworkObject>());
            return null;
        }
    }

    /// <summary>An item pipe joined to the port.</summary>
    public bool PortHasPipe => BlockAtPort is ItemPipeBlock p && p.ConnectsTo(-PortDir);

    // ── As a pipe endpoint: gives the drone's cargo while unloading ───────

    public IItemContainer ItemEndpoint
    {
        get
        {
            var d = Dock != null ? Dock.Housed : null;
            if (d == null) return null;
            if (pushing && pushView != null) return pushView;
            return d.GetComponent<DroneCargo>();
        }
    }

    public bool ItemCanGive => pushing && ItemEndpoint != null && ItemEndpoint.UsedSlots() > 0;
    public bool ItemCanTake => false;
    public float ItemThroughput => itemsPerSecond;

    // ── Structure ────────────────────────────────────────────────────────

    private GameObject port;

    public override void OnPlaced()
    {
        base.OnPlaced();
        if (port == null) port = ItemPortArt.Spawn(transform, Vector3.forward, 0.86f);
        if (port != null) ItemPortArt.SetMode(port, ChestAccessBlock.AccessMode.Auto);
        PipeResolver.MarkEndpointsDirty(construct);
    }

    public override void OnRemoved()
    {
        PipeResolver.MarkEndpointsDirty(construct);
        base.OnRemoved();
    }

    private void LateUpdate()
    {
        if (port == null) return;
        bool sending = ItemCanGive;
        if (sending != shownSending)
        {
            shownSending = sending;
            ItemPortArt.SetMode(port, sending ? ChestAccessBlock.AccessMode.Push : ChestAccessBlock.AccessMode.Auto);
        }
        if (pushing && !sending) pushing = false;   // hold empty (or drone gone): done
        if (!pushing) pushView = null;
    }

    private bool shownSending;
}
