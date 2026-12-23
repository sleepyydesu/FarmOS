// Scripts/Combat/RaidManager.cs
//
// Decides when bots come. Sits next to FarmManager; runs on the server.
//
// Every few nights, if there are enough crops planted near a player, a raid
// comes at nightfall: a group of bots walks in from one direction. The bigger
// the farm, the bigger the group. The players get a warning shortly before.
// A raid is over when every bot is scrap, or after a few minutes, when the
// leftovers lose the signal and shut down.
//
// Which night it is comes from the world's saved play time, so quitting and
// loading doesn't reset the countdown.
using System.Collections;
using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

public class RaidManager : NetworkBehaviour
{
    public static RaidManager Instance { get; private set; }

    [Header("Bot")]
    public NetworkObject botPrefab;
    [Tooltip("The bot that only shoots.")]
    public NetworkObject shooterPrefab;

    [Header("When")]
    [Tooltip("A raid comes every this many nights.")]
    [Min(1)] public int nightsBetweenRaids = 3;
    [Tooltip("Planted tiles needed near a player before bots take an interest.")]
    [Min(1)] public int minCropTiles = 4;
    [Tooltip("Time of day the warning goes out and the raid starts (0.75 = sunset).")]
    [Range(0f, 1f)] public float warnAt = 0.70f;
    [Range(0f, 1f)] public float startAt = 0.78f;

    [Header("How many")]
    [Min(1)] public int baseBots = 2;
    [Tooltip("One more bot for every this many planted tiles.")]
    [Min(1)] public int tilesPerExtraBot = 6;
    [Min(1)] public int maxBots = 12;
    [Tooltip("In a raid, every this-many-th bot is a shooter. Raids smaller than this have none.")]
    [Min(2)] public int shooterEvery = 4;

    [Header("Where")]
    [Min(5f)] public float spawnDistanceMin = 42f;
    [Min(5f)] public float spawnDistanceMax = 55f;
    [Tooltip("Farms further than this from every player are left alone (m).")]
    [Min(10f)] public float farmNearPlayer = 150f;
    [Tooltip("Seconds before the leftovers of a raid shut down.")]
    [Min(30f)] public float raidTimeLimit = 300f;

    /// <summary>Bots of the current raid still standing or on their way. 0 = no raid.</summary>
    private readonly SyncVar<int> remaining = new(0);
    public int Remaining => remaining.Value;
    public bool IsRaidRunning => running;

    private readonly List<RaidBot> raid = new();
    private int toSpawn;
    private bool running;
    private float raidEnds;

    private int night = -1;
    private float lastTime = -1f;

    private void Awake() => Instance = this;
    private void OnDestroy() { if (Instance == this) Instance = null; }

    private void Update()
    {
        if (!IsServerInitialized || WallpaperWorld.IsActive) return;
        if (WorldGenerator.Instance == null || !WorldGenerator.Instance.IsComplete) return;

        WatchClock();
        if (running) WatchRaid();
    }

    // ── Clock ─────────────────────────────────────────────────────────────────

    private void WatchClock()
    {
        DayNightCycle day = DayNightCycle.Instance;
        if (day == null) return;

        if (night < 0)
        {
            int played = SaveManager.Instance != null ? SaveManager.Instance.PlaySeconds : 0;
            night = Mathf.FloorToInt(played / Mathf.Max(10f, day.dayLengthSeconds));
        }

        float now = day.timeOfDay, before = lastTime;
        lastTime = now;
        if (before < 0f) return;

        bool raidNight = (night + 1) % nightsBetweenRaids == 0;
        if (Crossed(before, now, warnAt) && raidNight && !running && GameRules.Bool(GameRules.DoRaids) && FindFarm(out _, out _))
            ObserversWarn();
        if (Crossed(before, now, startAt))
        {
            if (raidNight && !running && GameRules.Bool(GameRules.DoRaids) && FindFarm(out Vector3 farm, out int tiles))
                ServerStartRaid(farm, BotsFor(tiles));
            night++;
        }
    }

    private static bool Crossed(float a, float b, float mark) => a < mark && b >= mark;

    private int BotsFor(int tiles)
    {
        float n = baseBots + tiles / (float)tilesPerExtraBot;
        n *= CurrentDifficulty switch { Difficulty.Easy => 0.6f, Difficulty.Hard => 1.5f, _ => 1f };
        return Mathf.Clamp(Mathf.RoundToInt(n), 1, maxBots);
    }

    private static Difficulty CurrentDifficulty =>
        WorldGenerator.Instance != null ? WorldGenerator.Instance.ActiveDifficulty : Difficulty.Normal;

    /// <summary>The biggest planted patch near any player, if it's big enough to raid.</summary>
    private bool FindFarm(out Vector3 centre, out int tiles)
    {
        centre = default;
        tiles = 0;
        FarmManager farm = FarmManager.Instance;
        if (farm == null) return false;

        foreach (PlayerHealth p in PlayerHealth.All)
        {
            if (p == null) continue;
            int n = farm.ServerCropsNear(p.transform.position, farmNearPlayer, out Vector3 c);
            if (n > tiles) { tiles = n; centre = c; }
        }
        return tiles >= minCropTiles;
    }

    // ── Raid ──────────────────────────────────────────────────────────────────

    [Server]
    public void ServerStartRaid(Vector3 farm, int bots)
    {
        if (botPrefab == null) { Debug.LogError("[Raid] No bot prefab — run FarmOS ▸ Combat ▸ Setup Combat System."); return; }
        if (running) return;

        running = true;
        raid.Clear();
        toSpawn = bots;
        remaining.Value = bots;
        raidEnds = Time.time + raidTimeLimit;
        ObserversStarted(bots);
        spawning = StartCoroutine(SpawnRaid(farm, bots));
        Debug.Log($"[Raid] {bots} bots are heading for the farm at {farm}.");
    }

    private Coroutine spawning;
    private UnityEngine.AI.NavMeshPath route;

    private IEnumerator SpawnRaid(Vector3 farm, int bots)
    {
        // The bots need something to find their way on before they set off.
        float giveUp = Time.time + 8f;
        while (!RaidNavMesh.Prepare(farm) && Time.time < giveUp) yield return null;

        float from = Random.Range(0f, 360f);       // the whole group comes from one side
        for (int i = 0; i < bots; i++)
        {
            if (FindSpawn(farm, from, out Vector3 pos)) ServerSpawnBot(pos, farm, true, shooter: (i + 1) % shooterEvery == 0);
            toSpawn--;
            yield return new WaitForSeconds(0.5f);
        }
    }

    /// <summary>Dry, not too steep ground around the farm, preferring the raid's own side.</summary>
    private bool FindSpawn(Vector3 farm, float from, out Vector3 pos)
    {
        pos = farm;
        route ??= new UnityEngine.AI.NavMeshPath();
        TerrainManager tm = TerrainManager.Instance;
        if (tm == null) return false;

        for (int i = 0; i < 60; i++)
        {
            float spread = Mathf.Lerp(25f, 180f, i / 40f);
            float a = (from + Random.Range(-spread, spread)) * Mathf.Deg2Rad;
            float d = Random.Range(spawnDistanceMin, spawnDistanceMax) * (i < 40 ? 1f : 0.6f);
            float x = farm.x + Mathf.Sin(a) * d, z = farm.z + Mathf.Cos(a) * d;

            if (tm.IsOcean(x, z) || tm.IsUnderwater(x, z) || tm.SampleSlope(x, z) > 0.7f) continue;
            pos = new Vector3(x, FarmGrid.GroundHeight(x, z) + 0.1f, z);
            if (Physics.CheckSphere(pos + Vector3.up, 0.6f, CombatLayers.SolidMask & ~LayerMask.GetMask("Terrain"),
                                    QueryTriggerInteraction.Ignore)) continue;
            // Not on the far side of the water.
            if (i < 40 && RaidNavMesh.FindPath(pos, farm, route, out bool complete) && !complete) continue;
            return true;
        }
        return false;
    }

    [Server]
    public RaidBot ServerSpawnBot(Vector3 pos, Vector3 lookAt, bool partOfRaid = false, bool shooter = false)
    {
        Vector3 look = lookAt - pos; look.y = 0f;
        NetworkObject nob = Instantiate(shooter && shooterPrefab != null ? shooterPrefab : botPrefab, pos,
            look.sqrMagnitude > 0.01f ? Quaternion.LookRotation(look) : Quaternion.identity);
        RaidBot bot = nob.GetComponent<RaidBot>();
        bot.damageScale = CurrentDifficulty switch { Difficulty.Easy => 0.7f, Difficulty.Hard => 1.35f, _ => 1f };
        ServerManager.Spawn(nob);
        if (partOfRaid) raid.Add(bot);
        return bot;
    }

    private void WatchRaid()
    {
        raid.RemoveAll(b => b == null || b.IsDead || !b.IsSpawned);

        if (Time.time > raidEnds && toSpawn == 0)
        {
            foreach (RaidBot b in raid) ServerManager.Despawn(b.NetworkObject);
            raid.Clear();
        }

        int left = raid.Count + toSpawn;
        if (remaining.Value != left) remaining.Value = left;
        if (left > 0) return;

        running = false;
        ObserversOver();
    }

    // ── Announcements ─────────────────────────────────────────────────────────

    [ObserversRpc] private void ObserversWarn() =>
        CombatHUD.Banner("SIGNAL DETECTED", "Bots are coming for your crops at nightfall", 7f);
    [ObserversRpc] private void ObserversStarted(int bots) =>
        CombatHUD.Banner("RAID", bots == 1 ? "1 bot is heading for your farm" : $"{bots} bots are heading for your farm", 6f);
    [ObserversRpc] private void ObserversOver() =>
        CombatHUD.Banner("RAID OVER", "The signal is gone. For now.", 5f);

    /// <summary>For the editor menu: raid the nearest farm (or the host, if nothing is planted) right now.</summary>
    [Server]
    public void ServerForceRaid() => ServerForceRaid(0, null);

    /// <summary>
    /// The raid command: the nearest farm, else <paramref name="near"/>, else the
    /// host. bots 0 = as many as the farm would normally get. Returns the bot count, 0 if it couldn't start.
    /// </summary>
    [Server]
    public int ServerForceRaid(int bots, Vector3? near)
    {
        if (running) return 0;
        if (!FindFarm(out Vector3 farm, out int tiles) && tiles == 0)
        {
            if (near.HasValue) farm = near.Value;
            else if (PlayerHealth.Local != null) farm = PlayerHealth.Local.transform.position;
            else if (PlayerHealth.All.Count > 0 && PlayerHealth.All[0] != null) farm = PlayerHealth.All[0].transform.position;
            else return 0;
        }
        int n = bots > 0 ? bots : BotsFor(tiles);
        ServerStartRaid(farm, n);
        return running ? n : 0;
    }

    /// <summary>The raid stop command: removes the raid's bots. Returns how many, or -1 if there was no raid.</summary>
    [Server]
    public int ServerStopRaid()
    {
        if (!running) return -1;
        if (spawning != null) StopCoroutine(spawning);
        spawning = null;
        toSpawn = 0;
        int n = 0;
        foreach (RaidBot b in raid)
            if (b != null && !b.IsDead && b.IsSpawned) { ServerManager.Despawn(b.NetworkObject); n++; }
        raid.Clear();
        remaining.Value = 0;
        running = false;
        ObserversOver();
        return n;
    }
}
