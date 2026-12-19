// Scripts/Combat/PotatoProjectile.cs
//
// One potato in flight. It follows the same simple arc on every machine, so it
// is not a network object: the server's copy deals the damage, the others are
// only there to be seen.
//
// The arc starts at the player's EYES, so the potato goes exactly where the
// crosshair points. The model starts at the muzzle and slides onto that line
// over the first few metres.
using FishNet.Connection;
using UnityEngine;

public class PotatoProjectile : MonoBehaviour
{
    private const float Radius = 0.09f;
    public const float Gravity = 11f;
    private const float Life = 4f;

    private Vector3 velocity;
    private Transform shooter;
    private ItemDefinition gun;
    private NetworkConnection attacker;
    private bool authoritative;
    private float age;

    private Transform model;
    private Vector3 muzzleOffset;
    private Vector3 spin;

    private static readonly RaycastHit[] hits = new RaycastHit[24];

    public static PotatoProjectile Launch(Vector3 origin, Vector3 velocity, Transform shooter, ItemDefinition gun,
                                          NetworkConnection attacker, bool authoritative, bool visible,
                                          Vector3? muzzle = null)
    {
        var go = new GameObject("Potato");
        go.transform.position = origin;
        var p = go.AddComponent<PotatoProjectile>();
        p.velocity = velocity;
        p.shooter = shooter;
        p.gun = gun;
        p.attacker = attacker;
        p.authoritative = authoritative;

        if (visible)
        {
            p.muzzleOffset = (muzzle ?? origin + velocity.normalized * 0.8f + Vector3.down * 0.25f) - origin;
            p.spin = Random.insideUnitSphere * 700f;
            GameObject m = FarmArt.Spawn("Potato_Held", go.transform, origin + p.muzzleOffset, Random.rotation, Vector3.one * 1.15f);
            if (m != null) p.model = m.transform;
        }
        return p;
    }

    private void FixedUpdate()
    {
        float dt = Time.fixedDeltaTime;
        age += dt;
        if (age > Life) { Destroy(gameObject); return; }

        velocity += Vector3.down * (Gravity * dt);
        Vector3 step = velocity * dt;

        if (FindHit(step, out RaycastHit hit)) { Land(hit); return; }
        transform.position += step;
    }

    private void Update()
    {
        if (model == null) return;
        // Between physics steps, carry on along the arc so it doesn't stutter.
        Vector3 at = transform.position + velocity * (Time.time - Time.fixedTime);
        model.position = at + muzzleOffset * Mathf.Clamp01(1f - age / 0.15f);
        model.Rotate(spin * Time.deltaTime, Space.World);
    }

    private bool FindHit(Vector3 step, out RaycastHit best)
    {
        best = default;
        bool found = false;
        int n = Physics.SphereCastNonAlloc(transform.position, Radius, step.normalized, hits, step.magnitude,
                                           CombatLayers.SolidMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            RaycastHit h = hits[i];
            if (shooter != null && h.collider.transform.IsChildOf(shooter)) continue;
            if (h.distance <= 0f) h.point = transform.position;      // started inside it: PhysX gives no point
            if (found && h.distance >= best.distance) continue;
            best = h;
            found = true;
        }
        return found;
    }

    private void Land(RaycastHit hit)
    {
        if (model != null) CombatManager.LocalBurst(hit.point, CombatManager.Debris.Potato, 5);

        if (authoritative && gun != null)
        {
            RaidBot bot = hit.collider.GetComponentInParent<RaidBot>();
            if (bot != null)
            {
                bool head = bot.IsHead(hit.collider);
                float damage = gun.attackDamage * (head ? gun.headshotMultiplier : 1f);
                Vector3 push = new Vector3(velocity.x, 0f, velocity.z).normalized * 2.2f;
                bot.ServerDamage(damage, hit.point, push, head, attacker);
            }
        }
        Destroy(gameObject);
    }
}
