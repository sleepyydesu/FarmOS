// Scripts/Combat/RaidNavMesh.cs
//
// The NavMesh the raid bots find their way on. Server only.
//
// The world is generated and 8 km wide, so there is nothing to bake in the
// editor and far too much to bake at runtime. Instead a square ZONE (192 m) is
// built around where bots are, on background threads, and refreshed every
// couple of seconds while they are there. Unity only rebuilds the parts that
// changed. Bots ask FindPath; Unity runs A* over the zone's polygons.
//
// WHAT GOES IN
//   • Ground: a mesh made straight from the HEIGHTMAP, not from the terrain
//     colliders, because those only exist near the host. Deep water is left
//     out, so bots walk around ponds.
//   • Trees and rocks: cut out ("not walkable").
//   • Anything built: NOT cut out. The ground under it is marked BREAKABLE,
//     which costs BreakCost times as much to cross. A* therefore weighs "smash
//     through this wall" against "walk around it", and a gap or a gate in a
//     wall is found by itself. The bot smashes whatever its path crosses.
//
// Each zone has its own agent type. Two overlapping zones would otherwise look
// like one disconnected mesh to a query.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

public class RaidNavMesh : MonoBehaviour
{
    private static RaidNavMesh instance;

    /// <summary>Half the edge of a zone (m).</summary>
    public const float Half = 96f;
    /// <summary>A bot this close to the edge of its zone gets a new one (m).</summary>
    private const float EdgeMargin = 28f;
    private const int MaxZones = 4;
    private const float RefreshSeconds = 2f;
    private const float KeepSeconds = 20f;

    private const int AreaWalkable = 0, AreaBlocked = 1;
    /// <summary>Ground with something built on it. Named "Breakable" in the project's navigation areas.</summary>
    public const int AreaBreakable = 3;
    /// <summary>A metre of wall is worth walking this many metres to avoid: about the time it takes to smash it.</summary>
    public const float BreakCost = 12f;

    private const float BotRadius = 0.34f, BotHeight = 2f;
    private const float Cell = 2f;

    private sealed class Zone
    {
        public Vector3 centre;
        public NavMeshBuildSettings settings;
        public NavMeshData data;
        public NavMeshDataInstance placed;
        public NavMeshQueryFilter filter;
        public Mesh ground;
        public AsyncOperation building;
        public bool ready;
        public float nextRefresh, lastUsed;
        public readonly List<NavMeshBuildSource> sources = new();
    }

    private readonly List<Zone> zones = new();
    private static Collider[] found = new Collider[2048];
    private readonly Dictionary<Vector2Int, float> columns = new();

    // ══════════════════════════════════════════════════════════════════════════
    //  Queries
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>Make sure there is, or soon will be, a NavMesh here. True once it can be used.</summary>
    public static bool Prepare(Vector3 at) => Ensure().ZoneFor(at) != null;

    /// <summary>
    /// A* from one point to another. False = no NavMesh here (yet); walk straight.
    /// <paramref name="complete"/> false = the path only gets as close as it can.
    /// </summary>
    public static bool FindPath(Vector3 from, Vector3 to, NavMeshPath path, out bool complete)
    {
        complete = false;
        Zone z = Ensure().ZoneFor(from);
        if (z == null) return false;

        // Further than the zone reaches: head for the edge. The zone moves along with the bot.
        const float reach = Half - 6f;
        Vector3 d = to - z.centre;
        float over = Mathf.Max(Mathf.Abs(d.x), Mathf.Abs(d.z)) / reach;
        bool clipped = over > 1f;
        if (clipped) to = OnGround(z.centre + new Vector3(d.x, 0f, d.z) / over);

        if (!NavMesh.SamplePosition(OnGround(from), out NavMeshHit a, 3f, z.filter)) return false;
        if (!NavMesh.SamplePosition(OnGround(to), out NavMeshHit b, clipped ? 12f : 4f, z.filter)) return false;
        if (!NavMesh.CalculatePath(a.position, b.position, z.filter, path)) return false;
        complete = !clipped && path.status == NavMeshPathStatus.PathComplete;
        return path.status != NavMeshPathStatus.PathInvalid;
    }

    /// <summary>The closest point a bot can stand on without breaking anything.</summary>
    public static bool FindStandable(Vector3 near, float within, out Vector3 spot)
    {
        spot = near;
        Zone z = Ensure().ZoneFor(near);
        if (z == null) return false;
        NavMeshQueryFilter open = new() { agentTypeID = z.filter.agentTypeID, areaMask = 1 << AreaWalkable };
        if (!NavMesh.SamplePosition(OnGround(near), out NavMeshHit hit, within, open)) return false;
        spot = hit.position;
        return true;
    }

    /// <summary>Length of a path along the ground (m).</summary>
    public static float Length(NavMeshPath path)
    {
        float sum = 0f;
        Vector3[] c = path.corners;
        for (int i = 1; i < c.Length; i++) sum += Vector3.Distance(c[i - 1], c[i]);
        return sum;
    }

    /// <summary>Something was built or destroyed here: refresh now instead of at the next round.</summary>
    public static void Changed(Vector3 at)
    {
        if (instance == null) return;
        foreach (Zone z in instance.zones)
            if (Inside(z, at, 0f)) z.nextRefresh = Mathf.Min(z.nextRefresh, Time.time + 0.1f);
    }

    private static Vector3 OnGround(Vector3 p) => new(p.x, FarmGrid.GroundHeight(p.x, p.z), p.z);

    // ══════════════════════════════════════════════════════════════════════════
    //  Zones
    // ══════════════════════════════════════════════════════════════════════════

    private static RaidNavMesh Ensure()
    {
        // Destroyed with the scene, so every world starts with a clean one.
        if (instance == null) instance = new GameObject("Raid NavMesh").AddComponent<RaidNavMesh>();
        return instance;
    }

    private static bool Inside(Zone z, Vector3 p, float margin) =>
        Mathf.Abs(p.x - z.centre.x) <= Half - margin && Mathf.Abs(p.z - z.centre.z) <= Half - margin;

    private Zone ZoneFor(Vector3 p)
    {
        Zone good = null, edge = null;
        bool coming = false;
        foreach (Zone z in zones)
        {
            bool well = Inside(z, p, EdgeMargin);
            if (!z.ready) { if (well) { coming = true; z.lastUsed = Time.time; } continue; }
            if (well) { if (good == null || Flat(p - z.centre) < Flat(p - good.centre)) good = z; }
            else if (Inside(z, p, 2f)) edge = z;
        }
        if (good == null && !coming) Open(p);

        Zone use = good ?? edge;
        if (use != null) use.lastUsed = Time.time;
        return use;
    }

    private static float Flat(Vector3 v) => v.x * v.x + v.z * v.z;

    private void Open(Vector3 p)
    {
        if (TerrainManager.Instance == null || !TerrainManager.Instance.HeightMapReady) return;
        if (zones.Count >= MaxZones)
        {
            // Take over the one nobody has asked for the longest, if it really is idle.
            Zone oldest = null;
            foreach (Zone z in zones)
                if (z.building == null && (oldest == null || z.lastUsed < oldest.lastUsed)) oldest = z;
            if (oldest == null || Time.time - oldest.lastUsed < 3f) return;
            Close(oldest);
        }

        var zone = new Zone
        {
            // On the ground mesh's own grid, so the triangles match the terrain's.
            centre = new Vector3(Mathf.Round(p.x / 16f) * 16f, 0f, Mathf.Round(p.z / 16f) * 16f),
            settings = NavMesh.CreateSettings(),
            lastUsed = Time.time,
        };
        zone.settings.agentRadius = BotRadius;
        zone.settings.agentHeight = BotHeight;
        zone.settings.agentSlope = 48f;
        zone.settings.agentClimb = 0.5f;
        zone.settings.overrideVoxelSize = true;
        zone.settings.voxelSize = 0.16f;
        zone.settings.overrideTileSize = true;
        zone.settings.tileSize = 128;

        zone.filter = new NavMeshQueryFilter { agentTypeID = zone.settings.agentTypeID, areaMask = NavMesh.AllAreas };
        zone.filter.SetAreaCost(AreaBreakable, BreakCost);

        zone.data = new NavMeshData(zone.settings.agentTypeID) { position = zone.centre };
        zone.placed = NavMesh.AddNavMeshData(zone.data);
        zone.ground = GroundMesh(zone.centre);
        zones.Add(zone);
        Build(zone);
    }

    private void Close(Zone z)
    {
        if (z.building != null) NavMeshBuilder.Cancel(z.data);
        z.placed.Remove();
        NavMesh.RemoveSettings(z.settings.agentTypeID);
        Destroy(z.data);
        Destroy(z.ground);
        zones.Remove(z);
    }

    private void Update()
    {
        for (int i = zones.Count - 1; i >= 0; i--)
        {
            Zone z = zones[i];
            if (z.building != null)
            {
                if (!z.building.isDone) continue;
                z.building = null;
                z.ready = true;
            }
            if (Time.time - z.lastUsed > KeepSeconds) Close(z);
            else if (Time.time >= z.nextRefresh) Build(z);
        }
    }

    private void OnDestroy()
    {
        for (int i = zones.Count - 1; i >= 0; i--) Close(zones[i]);
        if (instance == this) instance = null;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Building
    // ══════════════════════════════════════════════════════════════════════════

    private void Build(Zone z)
    {
        z.nextRefresh = Time.time + RefreshSeconds;
        z.sources.Clear();
        z.sources.Add(new NavMeshBuildSource
        {
            shape = NavMeshBuildSourceShape.Mesh,
            sourceObject = z.ground,
            transform = Matrix4x4.Translate(z.centre),
            area = AreaWalkable,
        });
        AddObstacles(z);
        AddConstructs(z);

        var bounds = new Bounds(new Vector3(0f, 45f, 0f), new Vector3(Half * 2f, 130f, Half * 2f));
        z.building = NavMeshBuilder.UpdateNavMeshDataAsync(z.data, z.settings, z.sources, bounds);
    }

    /// <summary>Trees, stumps, rocks, and machines that stand on their own (not part of a construct).</summary>
    private void AddObstacles(Zone z)
    {
        int mask = LayerMask.GetMask("Resource", "Block");
        Vector3 mid = z.centre + Vector3.up * 45f, half = new(Half, 70f, Half);
        int n = Physics.OverlapBoxNonAlloc(mid, half, found, Quaternion.identity, mask, QueryTriggerInteraction.Ignore);
        while (n == found.Length)
        {
            found = new Collider[found.Length * 2];
            n = Physics.OverlapBoxNonAlloc(mid, half, found, Quaternion.identity, mask, QueryTriggerInteraction.Ignore);
        }

        for (int i = 0; i < n; i++)
        {
            Collider c = found[i];
            found[i] = null;
            if (c.gameObject.layer == GridSnap.BlockLayer)
            {
                if (Construct.FromCollider(c) != null) continue;        // AddConstructs has it
            }
            else
            {
                HarvestableResource r = c.GetComponentInParent<HarvestableResource>();
                if (r != null && r.IsDestroying) continue;
            }

            Bounds b = c.bounds;
            float g = FarmGrid.GroundHeight(b.center.x, b.center.z);
            if (b.min.y > g + BotHeight || b.max.y < g + 0.2f) continue;
            // Modifiers are not widened by the bot's radius the way real geometry is, so do it here.
            Mark(z, new Vector3(b.center.x, g, b.center.z), Quaternion.identity,
                 b.size.x + BotRadius * 2f, b.size.z + BotRadius * 2f, AreaBlocked);
        }
    }

    /// <summary>Everything built: one mark per column of blocks that is low enough to be in a bot's way.</summary>
    private void AddConstructs(Zone z)
    {
        foreach (Construct con in Construct.All)
        {
            if (con == null) continue;
            // Something driving past is no use to plan around. Parked cars count.
            if (con.Rb != null && !con.Rb.isKinematic && con.Rb.linearVelocity.sqrMagnitude > 0.5f) continue;

            columns.Clear();
            bool flat = Vector3.Dot(con.transform.up, Vector3.up) > 0.95f;
            foreach (BaseBlock b in con.Blocks)
            {
                // Bots don't see a saw as something to plan around; that is what makes it a trap.
                if (b == null || b is SawbladeBlock) continue;
                Vector3 p = b.transform.position;
                if (!Inside(z, p, 0f)) continue;
                float g = FarmGrid.GroundHeight(p.x, p.z);
                if (p.y - 0.5f > g + BotHeight - 0.1f || p.y + 0.5f < g + 0.25f) continue;

                if (flat && !columns.TryAdd(new Vector2Int(b.cell.x, b.cell.z), g)) continue;
                Mark(z, new Vector3(p.x, g, p.z), Quaternion.Euler(0f, con.transform.eulerAngles.y, 0f),
                     1f + BotRadius * 1.8f, 1f + BotRadius * 1.8f, AreaBreakable);
            }
        }
    }

    private static void Mark(Zone z, Vector3 ground, Quaternion rot, float sizeX, float sizeZ, int area) =>
        z.sources.Add(new NavMeshBuildSource
        {
            shape = NavMeshBuildSourceShape.ModifierBox,
            transform = Matrix4x4.TRS(ground, rot, Vector3.one),
            size = new Vector3(sizeX, 6f, sizeZ),
            area = area,
        });

    /// <summary>The ground of a zone, relative to its centre, split into triangles the way TerrainChunk does it.</summary>
    private static Mesh GroundMesh(Vector3 centre)
    {
        int n = Mathf.RoundToInt(Half * 2f / Cell);
        float water = TerrainManager.Instance.terrainSettings.waterLevel - 0.5f;    // wading is fine
        var v = new Vector3[(n + 1) * (n + 1)];
        for (int z = 0; z <= n; z++)
        for (int x = 0; x <= n; x++)
        {
            float lx = x * Cell - Half, lz = z * Cell - Half;
            v[z * (n + 1) + x] = new Vector3(lx, FarmGrid.GroundHeight(centre.x + lx, centre.z + lz), lz);
        }

        var t = new List<int>(n * n * 6);
        void Tri(int a, int b, int c)
        {
            if (Mathf.Min(v[a].y, Mathf.Min(v[b].y, v[c].y)) < water) return;
            t.Add(a); t.Add(b); t.Add(c);
        }
        for (int z = 0; z < n; z++)
        for (int x = 0; x < n; x++)
        {
            int a = z * (n + 1) + x, b = a + 1, c = a + n + 1, d = c + 1;
            Tri(a, c, b);
            Tri(b, c, d);
        }

        var m = new Mesh { name = "RaidGround" };
        m.vertices = v;
        m.SetTriangles(t, 0);
        m.RecalculateBounds();
        return m;
    }
}
