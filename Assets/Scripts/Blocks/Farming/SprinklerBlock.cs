// Scripts/Blocks/Farming/SprinklerBlock.cs
//
// Sprinkler: its own block, placed ON TOP of an Irrigation Valve (in the cell
// above it). The valve feeds it from the irrigation line; the sprinkler keeps a
// small reservoir and waters every tilled tile within `radius`.
//
//     [Tank][Port] = = = [Valve] = = = [Valve] = =      ← irrigation line
//                          [S]           [S]            ← sprinklers on top
//
// HOW OFTEN IT SPRINKLES: every `interval` (3 s) while it has water. Each
// spray costs 0.5 L, plus 1 L for every soil tile in range it tops back up to
// fully wet (one watering keeps soil wet for 120 s). So a fed sprinkler runs
// continuously and keeps drawing from the line; close its valve to stop it.
//
// Not on a valve → it just stands there dry (the ghost turns red to say so).
using UnityEngine;

public class SprinklerBlock : BaseBlock, IFluidContainer
{
    [Header("Sprinkler")]
    [Tooltip("Tiles whose centre is within this distance get watered (m). 3.2 = a ring of " +
             "12 tiles around a seam corner, or 3x3 tiles when placed mid-tile.")]
    public float radius = 3.2f;
    [Tooltip("Seconds between watering passes.")]
    public float interval = 3f;
    [Tooltip("Litres of water used per tile watered.")]
    public float litresPerTile = 1f;
    [Tooltip("Litres the sprinkler holds.")]
    public float capacity = 30f;
    [Tooltip("Height of the spray head above its foot (m).")]
    public float headHeight = 0.85f;

    private FluidDefinition stored;
    private float amount;
    private float timer;
    private float sprayUntil;
    private Transform visual, head;
    private ParticleSystem spray;

    /// <summary>Own trigger collider: you walk past a sprinkler, you don't climb it.</summary>
    public override bool MergesCollider => false;

    public float StoredLitres => amount;

    /// <summary>The valve this sprinkler stands on, or null.</summary>
    public IrrigationValveBlock Valve =>
        construct != null ? construct.BlockAt(cell + Vector3Int.down) as IrrigationValveBlock : null;

    // ── IFluidContainer (filled through the valve) ───────────────────────────
    public FluidDefinition Fluid => amount > 0.0001f ? stored : null;
    public float Amount => amount;
    public float Capacity => capacity;

    public bool Accepts(FluidDefinition fluid) => IsWater(fluid);

    public float Insert(FluidDefinition fluid, float amt, bool simulate)
    {
        if (!IsWater(fluid) || amt <= 0f) return 0f;
        float take = Mathf.Min(amt, capacity - amount);
        if (take <= 0f) return 0f;
        if (!simulate) { amount += take; stored = fluid; }
        return take;
    }

    public float Extract(FluidDefinition fluid, float amt, bool simulate) => 0f;   // never gives water back

    public static bool IsWater(FluidDefinition f) =>
        f != null && (f.Id == "Fluid_Water" ||
                      (f.fluidName != null && f.fluidName.ToLowerInvariant().Contains("water")));

    // ── Lifecycle ─────────────────────────────────────────────────────────────
    public override void OnPlaced()
    {
        base.OnPlaced();
        BuildVisual();
    }

    private void Update()
    {
        AnimateClient();

        if (FarmManager.Instance == null || !FarmManager.Instance.IsServerInitialized) return;

        timer += Time.deltaTime;
        if (timer < interval) return;
        timer = 0f;

        if (amount < 0.5f) return;   // dry: nothing to spray
        float used = FarmManager.Instance.ServerSprinkle(this, HeadWorldPos, radius, amount, litresPerTile);
        amount = Mathf.Max(0f, amount - used);
    }

    /// <summary>Where the sprinkler's foot stands: on the valve's outlet, else on the ground.</summary>
    public static Vector3 FootFor(Vector3 cellCenter, IrrigationValveBlock valve)
    {
        if (valve != null) return valve.OutletPoint;
        float? g = FarmPipeBlock.GroundNear(cellCenter + Vector3.down, cellCenter);
        return new Vector3(cellCenter.x, g ?? (cellCenter.y - GridSnap.GridSize * 0.5f), cellCenter.z);
    }

    public Vector3 HeadWorldPos => FootFor(transform.position, Valve) + Vector3.up * headHeight;

    // ── Visuals ───────────────────────────────────────────────────────────────

    /// <summary>Called on every client when the server waters something with this sprinkler.</summary>
    public void PlaySpray()
    {
        sprayUntil = Time.time + 2.2f;
        if (spray != null && !spray.isPlaying) spray.Play();
    }

    private void AnimateClient()
    {
        bool on = Time.time < sprayUntil;
        if (head != null && on) head.Rotate(0f, 240f * Time.deltaTime, 0f, Space.World);
        if (spray != null && !on && spray.isPlaying) spray.Stop();
    }

    private void BuildVisual()
    {
        if (visual != null) Destroy(visual.gameObject);

        // Prefab placeholders off — deactivated, so FishNet can't switch them back on.
        foreach (var r in GetComponentsInChildren<Renderer>(true)) BlockVisuals.Hide(r, transform);

        var root = new GameObject("~SprinklerVisual");
        visual = root.transform;
        visual.SetParent(transform, false);
        visual.rotation = Quaternion.identity;

        Vector3 foot = FootFor(transform.position, Valve);
        head = BuildModel(visual, foot, headHeight, gameObject.layer, null).transform;
        spray = BuildSpray(visual, foot + Vector3.up * headHeight);

        var box = GetComponent<BoxCollider>();
        if (box != null)
        {
            box.isTrigger = true;
            box.enabled = true;
            box.center = transform.InverseTransformPoint(foot + Vector3.up * headHeight * 0.5f);
            box.size = new Vector3(0.4f, headHeight + 0.1f, 0.4f);
        }
    }

    /// <summary>
    /// Builds the sprinkler (Blender base + head, or cubes) standing on <paramref name="foot"/>.
    /// Returns the head (which spins). With <paramref name="overrideMat"/> it's a ghost.
    /// </summary>
    public static GameObject BuildModel(Transform parent, Vector3 foot, float height, int layer, Material overrideMat)
    {
        GameObject body = FarmArt.Spawn("SprinklerBase", parent, foot, Quaternion.identity,
                                        new Vector3(0.8f, height / 0.92f, 0.8f), layer);
        GameObject headGo = FarmArt.Spawn("SprinklerHead", parent, foot + Vector3.up * height, Quaternion.identity, Vector3.one, layer);

        if (body == null)
        {
            body = new GameObject("Base");
            body.transform.SetParent(parent, false);
            Cube(body.transform, foot + Vector3.up * 0.05f, new Vector3(0.2f, 0.1f, 0.2f), FluidMaterials.Opaque(new Color(0.78f, 0.62f, 0.32f)), layer);
            Cube(body.transform, foot + Vector3.up * height * 0.5f, new Vector3(0.06f, height, 0.06f), FluidMaterials.Opaque(new Color(0.55f, 0.58f, 0.62f)), layer);
        }
        if (headGo == null)
        {
            headGo = new GameObject("Head");
            headGo.transform.SetParent(parent, false);
            Vector3 h = foot + Vector3.up * height;
            headGo.transform.position = h;
            Cube(headGo.transform, h, new Vector3(0.18f, 0.08f, 0.18f), FluidMaterials.Opaque(new Color(0.78f, 0.62f, 0.32f)), layer);
            Cube(headGo.transform, h + new Vector3(0.14f, 0.02f, 0f), new Vector3(0.22f, 0.035f, 0.035f), FluidMaterials.Opaque(new Color(0.18f, 0.2f, 0.22f)), layer);
            Cube(headGo.transform, h + new Vector3(-0.14f, 0.02f, 0f), new Vector3(0.22f, 0.035f, 0.035f), FluidMaterials.Opaque(new Color(0.18f, 0.2f, 0.22f)), layer);
        }

        if (overrideMat != null)
            foreach (var g in new[] { body, headGo })
                foreach (var r in g.GetComponentsInChildren<MeshRenderer>())
                {
                    var mats = new Material[r.sharedMaterials.Length];
                    for (int i = 0; i < mats.Length; i++) mats[i] = overrideMat;
                    r.sharedMaterials = mats;
                }
        return headGo;
    }

    private static void Cube(Transform parent, Vector3 worldPos, Vector3 scale, Material mat, int layer)
    {
        var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Destroy(g.GetComponent<Collider>());
        g.transform.SetParent(parent, true);
        g.transform.position = worldPos;
        g.transform.localScale = scale;
        g.layer = layer;
        g.GetComponent<MeshRenderer>().sharedMaterial = mat;
    }

    private ParticleSystem BuildSpray(Transform parent, Vector3 at)
    {
        var go = new GameObject("Spray");
        go.transform.SetParent(parent, false);
        go.transform.position = at + Vector3.up * 0.05f;
        go.transform.rotation = Quaternion.Euler(-90f, 0f, 0f);   // emit upward cone

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.loop = true;
        main.playOnAwake = false;
        main.startLifetime = 0.9f;
        main.startSpeed = new ParticleSystem.MinMaxCurve(3.2f, 4.4f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.1f);
        main.startColor = new Color(0.65f, 0.82f, 1f, 0.75f);
        main.gravityModifier = 1.1f;
        main.maxParticles = 400;
        main.simulationSpace = ParticleSystemSimulationSpace.World;

        var em = ps.emission;
        em.rateOverTime = 160f;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 62f;
        shape.radius = 0.05f;

        var rend = go.GetComponent<ParticleSystemRenderer>();
        Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (sh == null) sh = Shader.Find("Particles/Standard Unlit");
        if (sh != null)
        {
            var m = new Material(sh);
            m.SetColor("_BaseColor", new Color(0.7f, 0.85f, 1f, 0.7f));
            m.SetFloat("_Surface", 1f);
            m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetInt("_ZWrite", 0);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = 3000;
            rend.sharedMaterial = m;
        }
        return ps;
    }

    // ── Placement ghost (called on the prefab via ICustomGhost) ──────────────
    public void BuildGhost(Transform parent, Vector3 cellCenter, Material mat)
    {
        Vector3Int below = GridSnap.WorldToGrid(cellCenter + Vector3.down);
        var valve = ConstructRegistry.BlockAt(below) as IrrigationValveBlock;
        BuildModel(parent, FootFor(cellCenter, valve), headHeight, -1, mat);
    }
}
