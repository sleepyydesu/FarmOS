// Scripts/Combat/CombatManager.cs
//
// Every combat message that crosses the network, in one place. Sits next to
// FarmManager; same shape: clients ask, the server checks and decides, everyone
// is told.
//
//   Axe swing on a bot      → RequestMelee
//   Axe / F on a tree, rock → RequestHarvest   (the server applies it and tells the others)
//   Potato cannon           → RequestFire
//   Sawblade                → ServerSawTree (it only runs on the server)
//
// HARVESTING goes through here so that a tree falls for everybody. Trees are
// not network objects, but they have the same SaveId on every machine because
// every machine generates them from the same seed, so the id is enough.
using System.Collections.Generic;
using FishNet.Connection;
using FishNet.Object;
using UnityEngine;

public class CombatManager : NetworkBehaviour
{
    public static CombatManager Instance { get; private set; }

    public enum Debris : byte { Metal, Wood, Leaves, Potato }

    private static readonly Color MetalColor  = new(0.35f, 0.38f, 0.37f);
    private static readonly Color WoodColor   = new(0.45f, 0.31f, 0.18f);
    private static readonly Color LeafColor   = new(0.28f, 0.52f, 0.18f);
    private static readonly Color PotatoColor = new(0.88f, 0.78f, 0.50f);

    private void Awake() => Instance = this;
    private void OnDestroy() { if (Instance == this) Instance = null; }

    private bool Online => IsSpawned && IsClientInitialized;

    // ══════════════════════════════════════════════════════════════════════════
    //  Axe on bots
    // ══════════════════════════════════════════════════════════════════════════

    private readonly Dictionary<int, float> nextMelee = new();
    private readonly Dictionary<int, float> nextShot = new();
    private const float PunchInterval = 0.5f;      // seconds between F presses that count on a tree

    public void RequestMelee(RaidBot bot, Vector3 point, int hotbar)
    {
        if (Online && bot != null) RpcMelee(bot.NetworkObject, point, hotbar);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcMelee(NetworkObject botNob, Vector3 point, int hotbar, NetworkConnection conn = null)
    {
        if (botNob == null || !botNob.TryGetComponent(out RaidBot bot)) return;
        if (!Holding(conn, hotbar, ToolBehaviour.Axe, out PlayerInventory inv, out ItemDefinition axe)) return;

        Vector3 d = bot.transform.position - inv.transform.position;
        if (d.magnitude > axe.attackRange + 2.5f) return;
        if (!Ready(nextMelee, conn, axe.attackInterval)) return;

        d.y = 0f;
        Vector3 push = d.normalized * 4.5f + Vector3.up * 1.2f;
        bot.ServerDamage(axe.attackDamage, point, push, false, conn);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Trees, stumps and rocks
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// The local player hits a tree or rock. A swing with an axe counts for the
    /// axe's chop power; pressing F counts as one hit, whatever is in hand.
    /// </summary>
    public void RequestHarvest(HarvestableResource target, int hotbar, bool swing)
    {
        if (target == null) return;

        ItemDefinition held = InventorySystem.Instance != null ? InventorySystem.Instance.SelectedItem : null;
        int tier = held != null ? held.axeTier : 0;
        if (!target.CanHitWith(tier)) { target.RejectHit(); return; }

        int id = WorldDeltas.IdOf(target.gameObject);
        if (id < 0 || !Online) { target.Hit(swing && held != null ? held.chopPower : 1, tier); return; }
        RpcHarvest(id, hotbar, swing);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcHarvest(int id, int hotbar, bool swing, NetworkConnection conn = null)
    {
        PlayerInventory inv = CombatLayers.PlayerComponent<PlayerInventory>(conn);
        HarvestableResource target = SaveId.Component<HarvestableResource>(id);
        if (inv == null || target == null) return;

        Vector3 flat = target.transform.position - inv.transform.position;
        flat.y = 0f;
        if (flat.magnitude > 12f) return;

        ItemDefinition held = hotbar >= 0 && hotbar < PlayerInventory.HotbarSlots ? inv.GetSlot(hotbar)?.item : null;
        int tier = held != null ? held.axeTier : 0;
        if (!target.CanHitWith(tier)) return;

        int power = 1;
        if (swing)
        {
            if (held == null || held.toolBehaviour != ToolBehaviour.Axe) return;
            if (!Ready(nextMelee, conn, held.attackInterval)) return;
            power = Mathf.Max(1, held.chopPower);
        }
        // Mashing F must not beat the axe. Shared timer, so doing both at once doesn't either.
        else if (target is TreeNode or StumpNode && !Ready(nextMelee, conn, PunchInterval)) return;
        target.Hit(power, tier, inv);
        ObserversHarvest(id, power, false);
    }

    /// <summary>
    /// A sawblade bites a tree. When the trunk goes, its stump goes with it and
    /// the falling log stops being solid, so the car behind the saw drives on.
    /// </summary>
    [Server]
    public void ServerSawTree(HarvestableResource target, int power)
    {
        int id = WorldDeltas.IdOf(target.gameObject);
        ApplySaw(target, power, NearestInventory(target.transform.position));
        if (id >= 0) ObserversHarvest(id, power, true);
    }

    private static void ApplySaw(HarvestableResource target, int power, PlayerInventory dropTo)
    {
        target.Hit(power, int.MaxValue, dropTo);
        if (!target.IsDestroying || target is not TreeNode) return;

        foreach (Collider c in target.GetComponentsInChildren<Collider>()) c.enabled = false;
        Transform tree = target.transform.parent;
        StumpNode stump = tree != null ? tree.GetComponentInChildren<StumpNode>() : null;
        if (stump != null) stump.Hit(9999, int.MaxValue, dropTo);
    }

    [ObserversRpc(ExcludeServer = true)]
    private void ObserversHarvest(int id, int power, bool saw)
    {
        HarvestableResource target = SaveId.Component<HarvestableResource>(id);
        if (target == null) return;
        if (saw) ApplySaw(target, power, null);
        else target.Hit(power, int.MaxValue);
    }

    /// <summary>A saw's wood goes to whoever is closest — the driver, for a saw on a car.</summary>
    private static PlayerInventory NearestInventory(Vector3 at)
    {
        PlayerInventory best = null;
        float bestSqr = 60f * 60f;
        foreach (PlayerHealth p in PlayerHealth.All)
        {
            if (p == null) continue;
            float d = (p.transform.position - at).sqrMagnitude;
            if (d < bestSqr && p.TryGetComponent(out PlayerInventory inv)) { bestSqr = d; best = inv; }
        }
        return best;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Potato cannon
    // ══════════════════════════════════════════════════════════════════════════

    public void RequestFire(Vector3 origin, Vector3 direction, int hotbar)
    {
        if (Online) RpcFire(origin, direction, hotbar);
    }

    [ServerRpc(RequireOwnership = false)]
    private void RpcFire(Vector3 origin, Vector3 direction, int hotbar, NetworkConnection conn = null)
    {
        if (!PhysicsSafety.IsFinite(origin) || !PhysicsSafety.IsFinite(direction) || direction.sqrMagnitude < 0.01f) return;
        if (!Holding(conn, hotbar, ToolBehaviour.PotatoCannon, out PlayerInventory inv, out ItemDefinition gun)) return;
        if (Vector3.Distance(origin, inv.transform.position) > 3.5f) return;
        if (!Ready(nextShot, conn, gun.attackInterval)) return;

        bool free = CreativeMode.Instance != null && CreativeMode.Instance.IsCreative(conn);
        if (!free && !ConsumeOne(inv, gun.ammoItem)) return;

        Vector3 v = direction.normalized * gun.projectileSpeed;
        PotatoProjectile.Launch(origin, v, inv.transform, gun, conn, authoritative: true, visible: conn != LocalConnection);
        ObserversFire(inv.NetworkObject, origin, v, ItemRegistry.Instance.GetId(gun));
    }

    /// <summary>Everyone but the shooter (who already drew their own) and the server sees the potato fly.</summary>
    [ObserversRpc(ExcludeServer = true)]
    private void ObserversFire(NetworkObject shooter, Vector3 origin, Vector3 velocity, string gunId)
    {
        if (shooter != null && shooter.IsOwner) return;
        PotatoProjectile.Launch(origin, velocity, shooter != null ? shooter.transform : null,
                                ItemRegistry.Instance?.Get(gunId), null, authoritative: false, visible: true);
    }

    private static bool ConsumeOne(PlayerInventory inv, ItemDefinition ammo)
    {
        if (ammo == null) return false;
        for (int i = 0; i < inv.UnlockedSlotCount; i++)
            if (inv.GetSlot(i)?.item == ammo) return inv.ServerConsume(i, 1);
        return false;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Effects
    // ══════════════════════════════════════════════════════════════════════════

    [Server]
    public void ServerReportBotHit(Vector3 point, bool headshot, bool killed, NetworkConnection attacker)
    {
        ObserversBurst(point, Debris.Metal, headshot ? (byte)7 : (byte)3);
        if (attacker != null && attacker.IsActive) TargetHitMarker(attacker, headshot, killed);
    }

    /// <summary>The say command: a banner on every screen.</summary>
    [Server] public void ServerBanner(string from, string text) => ObserversBanner(from, text);

    [ObserversRpc]
    private void ObserversBanner(string from, string text) => CombatHUD.Banner(from, text, 6f);

    [Server] public void ServerReportBotWreck(Vector3 pos, float yaw, RaidBot.BotKind kind) =>
        ObserversWreck(pos, yaw, kind);
    [Server] public void ServerBurst(Vector3 at, Debris kind) => ObserversBurst(at, kind, 4);

    [TargetRpc]
    private void TargetHitMarker(NetworkConnection conn, bool headshot, bool killed) => CombatHUD.ShowHit(headshot, killed);

    [ObserversRpc]
    private void ObserversBurst(Vector3 at, Debris kind, byte count) => LocalBurst(at, kind, count);

    public static void LocalBurst(Vector3 at, Debris kind, int count)
    {
        Color c = kind switch { Debris.Wood => WoodColor, Debris.Leaves => LeafColor, Debris.Potato => PotatoColor, _ => MetalColor };
        NatureFX.Burst(at, c, count, kind == Debris.Leaves ? 0.12f : 0.07f, 3f, 1.6f);
    }

    /// <summary>The bot comes apart: its own model's parts, thrown around for a few seconds.</summary>
    [ObserversRpc]
    private void ObserversWreck(Vector3 pos, float yaw, RaidBot.BotKind kind)
    {
        LocalBurst(pos + Vector3.up, Debris.Metal, 10);
        GameObject wreck = FarmArt.Spawn(kind == RaidBot.BotKind.Shooter ? "ShooterBot" : "RaidBot", null, pos, Quaternion.Euler(0f, yaw, 0f), Vector3.one,
                                         LayerMask.NameToLayer("Ignore Raycast"));
        if (wreck == null) return;

        foreach (MeshRenderer r in wreck.GetComponentsInChildren<MeshRenderer>())
        {
            GameObject part = r.gameObject;
            part.AddComponent<BoxCollider>();
            Rigidbody rb = part.AddComponent<Rigidbody>();
            rb.mass = 3f;
            Vector3 outward = (r.bounds.center - (pos + Vector3.up * 0.9f)).normalized;
            rb.AddForce(outward * 2.6f + Vector3.up * 3f + Random.insideUnitSphere, ForceMode.VelocityChange);
            rb.AddTorque(Random.insideUnitSphere * 7f, ForceMode.VelocityChange);
        }
        Destroy(wreck, 7f);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Helpers
    // ══════════════════════════════════════════════════════════════════════════

    private static bool Holding(NetworkConnection conn, int hotbar, ToolBehaviour tool,
                                out PlayerInventory inv, out ItemDefinition item)
    {
        item = null;
        inv = CombatLayers.PlayerComponent<PlayerInventory>(conn);
        if (inv == null || hotbar < 0 || hotbar >= PlayerInventory.HotbarSlots) return false;
        if (inv.TryGetComponent(out PlayerHealth hp) && hp.IsKnockedOut) return false;
        item = inv.GetSlot(hotbar)?.item;
        return item != null && item.toolBehaviour == tool;
    }

    /// <summary>Server-side rate limit, with a little slack for network jitter.</summary>
    private static bool Ready(Dictionary<int, float> next, NetworkConnection conn, float interval)
    {
        int key = conn != null ? conn.ClientId : -1;
        if (next.TryGetValue(key, out float t) && Time.time < t) return false;
        next[key] = Time.time + interval * 0.8f;
        return true;
    }
}
