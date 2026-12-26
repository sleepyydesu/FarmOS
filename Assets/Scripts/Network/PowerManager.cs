// Scripts/Network/PowerManager.cs
//
// The power network. Ten times a second the server:
//
//   1. finds the networks: every power block joined by wires, directly or
//      through others;
//   2. shares the power out in each one:
//        the machines come first, from sun and wind, then the diesel
//        generators, then the cells in the batteries;
//        whatever the machines leave over, all of it, charges cells;
//        if there still isn't enough, every machine gets the SAME fraction of
//        what it needs, so they all slow down together and none switches off.
//
// Clients get each block's PowerLink twice a second when it changed, and all of
// them every three seconds, which also covers players who joined late.
//
// Sits next to VehicleManager in GameWorld (FarmOS ▸ Power ▸ Setup Power System).
using System.Collections.Generic;
using FishNet.Connection;
using FishNet.Object;
using UnityEngine;

public class PowerManager : NetworkBehaviour
{
    public static PowerManager Instance { get; private set; }

    [Tooltip("What an item on the ground is made from.")]
    public DroppedItem droppedItemPrefab;

    private const float Step = 0.1f;

    private float nextStep, lastStep, nextSync, nextFullSync;

    private readonly HashSet<VehiclePart> visited = new();
    private readonly Queue<VehiclePart> open = new();
    private readonly List<VehiclePart> net = new();

    private struct Sent { public byte level; public short watts; public ushort supply, demand; public bool on; }
    private readonly Dictionary<VehiclePart, Sent> sent = new();

    private void Awake() => Instance = this;

    private void Update()
    {
        if (!IsServerInitialized || Time.time < nextStep) return;
        float dt = Mathf.Clamp(Time.time - lastStep, 0f, 0.5f);
        lastStep = Time.time;
        nextStep = Time.time + Step;

        visited.Clear();
        List<VehiclePart> all = VehiclePart.All;
        for (int i = 0; i < all.Count; i++)
        {
            VehiclePart p = all[i];
            if (p == null || p is not IPowerNode || p.construct == null || visited.Contains(p)) continue;
            Collect(p);
            Share(dt);
        }

        if (Time.time >= nextSync) Sync();
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Networks
    // ══════════════════════════════════════════════════════════════════════════

    private void Collect(VehiclePart from)
    {
        net.Clear();
        open.Clear();
        open.Enqueue(from);
        visited.Add(from);
        while (open.Count > 0)
        {
            VehiclePart p = open.Dequeue();
            net.Add(p);
            foreach (VehiclePart c in p.connections)
                if (c != null && c is IPowerNode && visited.Add(c)) open.Enqueue(c);
        }
    }

    private readonly Dictionary<VehiclePart, float> canGive = new(), canTake = new();

    private void Share(float dt)
    {
        float free = 0f, burned = 0f, want = 0f, chargeRoom = 0f, batteryOut = 0f;
        float perSecond = 1f / Mathf.Max(dt, 0.02f);
        canGive.Clear();
        canTake.Clear();

        foreach (VehiclePart p in net)
        {
            if (p is IPowerSource s)
            {
                float w = canGive[p] = s.AvailableWatts;
                if (s.BurnsFuel) burned += w; else free += w;
            }
            else if (p is IPowerUser u) want += u.WantedWatts;
            else if (p is BatteryBlock b)
            {
                chargeRoom += canTake[p] = b.Cells.Room * perSecond;
                batteryOut += canGive[p] = b.Cells.Stored * perSecond;
            }
        }

        float fromFree = Mathf.Min(free, want + chargeRoom);
        float fromBurned = Mathf.Min(burned, want + chargeRoom - fromFree);
        float made = fromFree + fromBurned;
        float fromBatteries = Mathf.Min(batteryOut, Mathf.Max(0f, want - made));
        float toBatteries = Mathf.Max(0f, made - want);

        float share = want > 0.001f ? Mathf.Clamp01((made + fromBatteries) / want)
                    : free + burned + batteryOut > 0.1f ? 1f : 0f;

        foreach (VehiclePart p in net)
        {
            PowerLink link = ((IPowerNode)p).Power;
            link.netSupply = free + burned;
            link.netDemand = want;

            if (p is IPowerSource s)
            {
                float pool = s.BurnsFuel ? burned : free, used = s.BurnsFuel ? fromBurned : fromFree;
                link.watts = pool > 0.001f ? used * canGive[p] / pool : 0f;
                if (link.watts > 0f) s.Deliver(link.watts, dt);
                link.level = s.ShownLevel;
            }
            else if (p is IPowerUser u)
            {
                link.level = share;
                link.watts = u.WantedWatts * share;
            }
            else if (p is BatteryBlock b)
            {
                link.watts = 0f;
                if (fromBatteries > 0f && batteryOut > 0f)
                    link.watts = b.Cells.Draw(fromBatteries * canGive[p] / batteryOut * dt) * perSecond;
                else if (toBatteries > 0f && chargeRoom > 0f)
                    link.watts = -b.Cells.Store(toBatteries * canTake[p] / chargeRoom * dt) * perSecond;
                link.level = b.Cells.Fill01;
            }
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Telling the clients
    // ══════════════════════════════════════════════════════════════════════════

    private readonly List<NetworkObject> nobs = new();
    private readonly List<byte> levels = new();
    private readonly List<short> watts = new();
    private readonly List<ushort> supplies = new(), demands = new();
    private readonly List<bool> ons = new();

    private void Sync()
    {
        nextSync = Time.time + 0.5f;
        bool full = Time.time >= nextFullSync;
        if (full) { nextFullSync = Time.time + 3f; sent.Clear(); }

        foreach (VehiclePart p in VehiclePart.All)
        {
            if (p is not IPowerNode n || p.construct == null || !p.TryGetComponent(out NetworkObject nob) || !nob.IsSpawned) continue;
            PowerLink l = n.Power;
            // Anything above nothing shows as something: 0 means "no power" to the reader.
            var now = new Sent
            {
                level = (byte)Mathf.CeilToInt(Mathf.Clamp01(l.level) * 255f - 0.01f),
                watts = (short)Mathf.Clamp(l.watts * 10f, -32000f, 32000f),
                supply = (ushort)Mathf.Clamp(l.netSupply * 10f, 0f, 65000f),
                demand = (ushort)Mathf.Clamp(l.netDemand * 10f, 0f, 65000f),
                on = l.on,
            };
            if (sent.TryGetValue(p, out Sent was) && was.Equals(now)) continue;
            sent[p] = now;
            nobs.Add(nob); levels.Add(now.level); watts.Add(now.watts);
            supplies.Add(now.supply); demands.Add(now.demand); ons.Add(now.on);
            if (nobs.Count >= 60) Flush();
        }
        Flush();
    }

    private void Flush()
    {
        if (nobs.Count == 0) return;
        ObserversPower(nobs.ToArray(), levels.ToArray(), watts.ToArray(), supplies.ToArray(), demands.ToArray(), ons.ToArray());
        nobs.Clear(); levels.Clear(); watts.Clear(); supplies.Clear(); demands.Clear(); ons.Clear();
    }

    [ObserversRpc(ExcludeServer = true)]
    private void ObserversPower(NetworkObject[] blocks, byte[] level, short[] watt, ushort[] supply, ushort[] demand, bool[] on)
    {
        for (int i = 0; i < blocks.Length; i++)
        {
            if (blocks[i] == null || !blocks[i].TryGetComponent(out VehiclePart p) || p is not IPowerNode n) continue;
            n.Power.level = level[i] / 255f;
            n.Power.watts = watt[i] * 0.1f;
            n.Power.netSupply = supply[i] * 0.1f;
            n.Power.netDemand = demand[i] * 0.1f;
            n.Power.on = on[i];
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Requests
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>Client: switch a generator on or off.</summary>
    public void RequestSetRunning(DieselGeneratorBlock generator, bool on)
    {
        if (generator != null && generator.TryGetComponent(out NetworkObject nob)) RpcSetRunning(nob, on);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcSetRunning(NetworkObject nob, bool on, NetworkConnection conn = null)
    {
        if (nob != null && nob.TryGetComponent(out DieselGeneratorBlock g)) g.Power.on = on;
        nextSync = 0f;
    }

    /// <summary>Client, every second while near a charger with a laptop that isn't full.</summary>
    public void RequestLaptopCharge(LaptopChargerBlock charger)
    {
        if (charger != null && charger.TryGetComponent(out NetworkObject nob)) RpcLaptop(nob);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcLaptop(NetworkObject nob, NetworkConnection conn = null)
    {
        PlayerInventory who = CombatLayers.PlayerComponent<PlayerInventory>(conn);
        if (who != null && nob != null && nob.TryGetComponent(out LaptopChargerBlock charger))
            charger.NoteLaptop(conn, who.transform.position);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Contents of a block that is going away
    // ══════════════════════════════════════════════════════════════════════════

    private static readonly List<(ItemDefinition item, int count)> taken = new();

    /// <summary>
    /// Server: hands the cells or canisters in a block to <paramref name="to"/>.
    /// What doesn't fit, or everything when nobody took the block down, drops
    /// where it stood.
    /// </summary>
    public static void ServerEmptySupplies(BaseBlock block, PlayerInventory to)
    {
        if (block is not ISupplyHolder holder) return;
        taken.Clear();
        holder.TakeSupplies(taken);
        foreach (var (item, count) in taken) ServerHand(item, count, to, block.transform.position);
    }

    public static void ServerHand(ItemDefinition item, int count, PlayerInventory to, Vector3 at)
    {
        if (item == null || count <= 0) return;
        if (to != null) count = to.ServerAdd(item, count);
        if (count > 0 && Instance != null) DroppedItem.ServerDrop(Instance.droppedItemPrefab, item, count, at);
    }
}
