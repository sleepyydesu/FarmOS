// Scripts/Combat/BotBolt.cs
//
// A shooter bot's shot: a glowing bolt that flies straight. Works like PotatoProjectile: not a network object, every machine
// flies the same bolt, and only the server's copy does damage.
//
// Bolts pass through other bots and stop at anything solid, so a wall or a tree
// is cover. They don't damage blocks: a bot that wants through a wall has to
// walk up and smash it.
using UnityEngine;

public class BotBolt : MonoBehaviour
{
    private const float Radius = 0.11f, Life = 2f;
    private const float PlayerRadius = 0.5f, PlayerHalfHeight = 1f;     // pivot in the middle

    public static readonly Color Colour = new(0.05f, 0.85f, 1f);
    private static Material glow, trail;

    private Vector3 velocity;
    private float damage, age;
    private bool authoritative;

    public static void Launch(Vector3 origin, Vector3 velocity, float damage, bool authoritative)
    {
        GameObject go = Ball(null, Radius * 2f);
        go.name = "BotBolt";
        go.transform.position = origin;

        var line = go.AddComponent<TrailRenderer>();
        line.sharedMaterial = trail;
        line.time = 0.12f;
        line.startWidth = Radius * 1.5f;
        line.endWidth = 0f;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        var b = go.AddComponent<BotBolt>();
        b.velocity = velocity;
        b.damage = damage;
        b.authoritative = authoritative;
    }

    /// <summary>A glowing ball without a collider. Also the charge at the muzzle before a shot.</summary>
    public static GameObject Ball(Transform parent, float size)
    {
        if (glow == null)
        {
            glow = new Material(Resources.Load<Material>("RuntimeShaders/Lit_Emission"));
            glow.SetColor("_BaseColor", Colour);
            glow.SetColor("_EmissionColor", Colour * 5f);
            trail = new Material(Resources.Load<Material>("RuntimeShaders/Unlit_Opaque"));
            trail.SetColor("_BaseColor", Colour);
        }
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        DestroyImmediate(go.GetComponent<Collider>());
        go.layer = LayerMask.NameToLayer("Ignore Raycast");
        go.transform.SetParent(parent, false);
        go.transform.localScale = Vector3.one * size;
        MeshRenderer r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = glow;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return go;
    }

    private void FixedUpdate()
    {
        float dt = Time.fixedDeltaTime;
        age += dt;
        if (age > Life) { Destroy(gameObject); return; }

        Vector3 from = transform.position, step = velocity * dt;
        float length = step.magnitude;

        // Whatever solid thing is first, players not included...
        float stop = float.MaxValue;
        foreach (RaycastHit h in Physics.SphereCastAll(from, Radius, step / length, length,
                                                       CombatLayers.SolidMask & ~CombatLayers.BotMask, QueryTriggerInteraction.Ignore))
        {
            if (h.distance < stop && h.collider.GetComponentInParent<PlayerHealth>() == null) stop = h.distance;
        }

        // ...then players in front of that. Measured, not cast: it works the same for
        // a guest, whose colliders on the server depend on what they are doing.
        foreach (PlayerHealth p in PlayerHealth.All)
        {
            if (p == null || p.IsKnockedOut) continue;
            Vector3 mid = p.transform.position;
            Vector3 at = from + step * Mathf.Clamp01(Vector3.Dot(mid - from, step) / (length * length));
            if ((at - from).magnitude > stop) continue;
            Vector3 d = at - mid;
            d.y = Mathf.Max(0f, Mathf.Abs(d.y) - (PlayerHalfHeight - PlayerRadius));
            if (d.sqrMagnitude > (PlayerRadius + Radius) * (PlayerRadius + Radius)) continue;

            if (authoritative) p.ServerDamage(damage);
            Burst(at);
            return;
        }

        if (stop <= length) { Burst(from + step / length * stop); return; }
        transform.position = from + step;
    }

    private void Burst(Vector3 at)
    {
        NatureFX.Burst(at, Colour, 4, 0.05f, 2f, 0.5f);
        Destroy(gameObject);
    }
}
