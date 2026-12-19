// Scripts/Combat/RaidBot.cs
//
// A raid bot. The server runs it; clients get its position through the
// NetworkTransform and work the animation out from how it moves.
//
// WHAT IT WANTS, in order
//   1. A player close by (or one that just hurt it).
//   2. The nearest planted crop. It stands on the bed and rips the crop out;
//      the soil stays.
//   3. Any player further away.
// Something built in the way gets smashed: walls slow a raid down, they don't
// stop it. Trees and rocks are walked around.
//
// MOVEMENT. There is no NavMesh — the world is generated and 8 km wide — so it
// walks straight at its target and steers around what a short sphere cast finds.
// It is a Rigidbody (not a CharacterController) so a car or a wall of blocks
// pushes it the way it would push anything else. Its height is also clamped to
// the HEIGHTMAP, because only chunks near the host have terrain colliders and a
// bot must not fall through the world outside them.
//
// HITBOXES. The body capsule stops at the shoulders and the head has its own
// sphere, so "was that a headshot" is simply which collider was hit.
using System.Collections.Generic;
using FishNet.Connection;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

[RequireComponent(typeof(Rigidbody))]
public class RaidBot : NetworkBehaviour
{
    public static readonly List<RaidBot> All = new();

    [Header("Stats")]
    [Min(1f)] public float maxHealth = 100f;
    [Min(0f)] public float walkSpeed = 2.6f;
    [Min(0f)] public float chaseSpeed = 4.4f;

    [Header("Attack")]
    [Min(0f)] public float playerDamage = 9f;
    [Min(0f)] public float blockDamage = 30f;
    [Min(0.1f)] public float attackRange = 1.7f;
    [Min(0.1f)] public float attackInterval = 1.3f;
    [Tooltip("Seconds between starting a swing and it landing.")]
    [Min(0f)] public float attackWindup = 0.4f;
    [Tooltip("Swings needed to rip out one crop tile.")]
    [Min(1)] public int hitsPerCrop = 4;

    [Header("Senses")]
    [Min(0f)] public float noticeRange = 13f;
    [Min(0f)] public float farmRange = 90f;

    [Header("Parts (set by the setup tool)")]
    public Collider headCollider;
    public Transform head, body, armL, armR, legL, legR;

    private readonly SyncVar<float> health = new(100f);
    /// <summary>Counts swings, so every client plays one animation per swing.</summary>
    private readonly SyncVar<int> swings = new(0);

    public float Health => health.Value;
    public bool IsDead { get; private set; }

    /// <summary>Set by RaidManager: multiplies the damage it deals (difficulty).</summary>
    [System.NonSerialized] public float damageScale = 1f;

    private Rigidbody rb;

    // ── Server brain ──────────────────────────────────────────────────────────
    private enum Goal { None, Player, Crop }
    private Goal goal;
    private PlayerHealth targetPlayer;
    private Vector2Int targetTile;
    private int cropHits;
    private PlayerHealth grudge;
    private float grudgeUntil;

    private float nextThink, nextAttack, hitLandsAt = -1f, staggerUntil;
    private BaseBlock hitBlock;                 // what the swing in progress is aimed at (null = the goal)
    private float sideStep, sideStepUntil;
    private Vector3 lastProgressPos;
    private float lastProgressTime;

    private void Awake()
    {
        rb = GetComponent<Rigidbody>();
        CacheRest();
    }

    private void OnEnable()  { if (!All.Contains(this)) All.Add(this); }
    private void OnDisable() { All.Remove(this); }

    public override void OnStartServer()
    {
        health.Value = maxHealth;
        lastProgressPos = transform.position;
        lastProgressTime = Time.time;
        nextThink = Time.time + Random.Range(0f, 0.4f);     // don't all think on the same frame
    }

    public override void OnStartClient()
    {
        swings.OnChange += OnSwing;
        if (!IsServerStarted) rb.isKinematic = true;        // the NetworkTransform moves it
    }

    public override void OnStopClient() => swings.OnChange -= OnSwing;

    // ══════════════════════════════════════════════════════════════════════════
    //  Damage
    // ══════════════════════════════════════════════════════════════════════════

    public bool IsHead(Collider c) => c != null && c == headCollider;

    /// <summary>Server: hurt the bot. Returns true if this killed it.</summary>
    [Server]
    public bool ServerDamage(float amount, Vector3 point, Vector3 push, bool headshot,
                             NetworkConnection attacker = null)
    {
        if (IsDead || amount <= 0f) return false;

        health.Value = Mathf.Max(0f, health.Value - amount);

        PlayerHealth who = CombatLayers.PlayerComponent<PlayerHealth>(attacker);
        if (who != null) { grudge = who; grudgeUntil = Time.time + 12f; nextThink = 0f; }

        if (!rb.isKinematic && PhysicsSafety.IsFinite(push)) rb.AddForce(push, ForceMode.VelocityChange);
        staggerUntil = Mathf.Max(staggerUntil, Time.time + (headshot ? 0.45f : push.sqrMagnitude > 0.01f ? 0.2f : 0f));

        bool killed = health.Value <= 0f;
        CombatManager.Instance?.ServerReportBotHit(point, headshot, killed, attacker);
        if (killed) Die();
        return killed;
    }

    /// <summary>Server: something has hold of it (a sawblade). It can't walk on through.</summary>
    [Server]
    public void ServerSnag()
    {
        if (IsDead || rb.isKinematic) return;
        rb.linearVelocity = new Vector3(0f, Mathf.Min(0f, rb.linearVelocity.y), 0f);
        staggerUntil = Mathf.Max(staggerUntil, Time.time + 0.2f);
    }

    /// <summary>Server: destroy it now (the kill command).</summary>
    [Server]
    public void ServerKill() { if (!IsDead) Die(); }

    [Server]
    private void Die()
    {
        IsDead = true;
        CombatManager.Instance?.ServerReportBotWreck(transform.position, transform.eulerAngles.y);
        ServerManager.Despawn(NetworkObject);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Thinking (server)
    // ══════════════════════════════════════════════════════════════════════════

    private void Think()
    {
        nextThink = Time.time + 0.4f;

        if (grudge != null && (Time.time > grudgeUntil || !grudge.IsTargetable)) grudge = null;

        // gamerule botsAggro false: players are left alone, crops are still fair game.
        bool aggro = GameRules.Bool(GameRules.BotsAggro);
        if (!aggro) grudge = null;

        PlayerHealth near = NearestPlayer(out float dist);
        if (!aggro) { near = null; dist = float.MaxValue; }
        PlayerHealth chase = grudge != null ? grudge : dist <= noticeRange ? near : null;
        if (chase != null) { SetGoal(Goal.Player, chase); return; }

        // Keep ripping at the same tile until it's gone instead of wandering between equally close ones.
        FarmManager farm = FarmManager.Instance;
        if (farm != null)
        {
            if (goal == Goal.Crop && farm.ServerHasCrop(targetTile)) return;
            if (farm.ServerNearestCrop(transform.position, farmRange, out Vector2Int tile, SomeoneElseHas))
            {
                targetTile = tile;
                cropHits = 0;
                SetGoal(Goal.Crop, null);
                return;
            }
        }
        SetGoal(near != null && dist < farmRange ? Goal.Player : Goal.None, near);
    }

    /// <summary>Another bot is already on this bed (so a group spreads over the field).</summary>
    private bool SomeoneElseHas(Vector2Int tile)
    {
        foreach (RaidBot b in All)
            if (b != null && b != this && b.goal == Goal.Crop && b.targetTile == tile) return true;
        return false;
    }

    private void SetGoal(Goal g, PlayerHealth p)
    {
        if (g != goal || p != targetPlayer) { lastProgressPos = transform.position; lastProgressTime = Time.time; }
        goal = g;
        targetPlayer = p;
    }

    private PlayerHealth NearestPlayer(out float best)
    {
        best = float.MaxValue;
        PlayerHealth found = null;
        foreach (PlayerHealth p in PlayerHealth.All)
        {
            if (p == null || !p.IsTargetable) continue;
            float d = Flat(p.transform.position - transform.position).magnitude;
            if (d < best) { best = d; found = p; }
        }
        return found;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Moving and hitting (server)
    // ══════════════════════════════════════════════════════════════════════════

    private void FixedUpdate()
    {
        if (!IsServerInitialized || IsDead) return;

        StayOnTheGround();
        if (IsDead) return;
        if (Time.time >= nextThink) Think();
        if (hitLandsAt > 0f && Time.time >= hitLandsAt) LandHit();

        if (Time.time < staggerUntil) return;                  // knocked back: let physics have it

        Vector3 to = goal switch
        {
            Goal.Player when targetPlayer != null => Flat(targetPlayer.transform.position - transform.position),
            Goal.Crop => Flat(FarmGrid.TileCenter(targetTile) - transform.position),
            _ => Vector3.zero,
        };
        float dist = to.magnitude;
        float stopAt = goal == Goal.Player ? attackRange * 0.8f : 0.9f;
        bool arrived = goal == Goal.None || dist <= stopAt;

        if (hitLandsAt > 0f || arrived)
        {
            SetVelocity(Vector3.zero);
            if (dist > 0.05f) Face(to);
            if (arrived && goal != Goal.None) TrySwing(null);
            lastProgressPos = transform.position;
            lastProgressTime = Time.time;
            return;
        }

        Vector3 dir = Steer(to / dist);
        SetVelocity(dir * (goal == Goal.Player ? chaseSpeed : walkSpeed));
        Face(dir);
        CheckStuck();
    }

    /// <summary>Straight at the target, bent around trees, rocks and other bots. Blocks in the way get hit.</summary>
    private Vector3 Steer(Vector3 want)
    {
        Vector3 dir = want;

        if (Physics.SphereCast(transform.position + Vector3.up * 0.75f, 0.35f, want, out RaycastHit hit, 1.6f,
                               CombatLayers.SolidMask & ~CombatLayers.BotMask, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider.gameObject.layer == GridSnap.BlockLayer)
            {
                if (hit.distance < 0.75f) TrySwing(GridSnap.FindBlock(hit));
            }
            else if (hit.collider.gameObject.layer == LayerMask.NameToLayer("Resource") && Time.time > sideStepUntil)
            {
                // Round the side that is already closer to the way we want to go.
                Vector3 away = Flat(hit.collider.bounds.center - transform.position);
                sideStep = Vector3.Cross(want, away).y > 0f ? -1f : 1f;
                sideStepUntil = Time.time + 0.7f;
            }
        }

        if (Time.time < sideStepUntil)
            dir = (Vector3.Cross(Vector3.up, want) * sideStep + want * 0.35f).normalized;

        Vector3 apart = Vector3.zero;
        foreach (RaidBot other in All)
        {
            if (other == null || other == this) continue;
            Vector3 d = Flat(transform.position - other.transform.position);
            float m = d.magnitude;
            if (m > 0.01f && m < 1.3f) apart += d / m * (1.3f - m);
        }
        dir += apart * 0.9f;
        return dir.sqrMagnitude > 0.001f ? dir.normalized : want;
    }

    /// <summary>Not getting anywhere: hit whatever block we're pressed against, or slide off sideways.</summary>
    private void CheckStuck()
    {
        if (Flat(transform.position - lastProgressPos).magnitude > 0.6f)
        {
            lastProgressPos = transform.position;
            lastProgressTime = Time.time;
            return;
        }
        if (Time.time - lastProgressTime < 1.2f) return;
        lastProgressTime = Time.time;

        Vector3 chest = transform.position + Vector3.up * 0.9f;
        foreach (Collider c in Physics.OverlapSphere(chest, 1.1f, 1 << GridSnap.BlockLayer, QueryTriggerInteraction.Ignore))
        {
            Construct con = Construct.FromCollider(c);
            BaseBlock b = con != null ? con.NearestBlock(chest + transform.forward * 0.5f) : null;
            if (b != null) { TrySwing(b); return; }
        }
        sideStep = Random.value < 0.5f ? -1f : 1f;
        sideStepUntil = Time.time + 1.1f;
    }

    private void TrySwing(BaseBlock block)
    {
        if (Time.time < nextAttack || hitLandsAt > 0f) return;
        nextAttack = Time.time + attackInterval;
        hitLandsAt = Time.time + attackWindup;
        hitBlock = block;
        swings.Value++;
    }

    private void LandHit()
    {
        hitLandsAt = -1f;

        if (hitBlock != null)
        {
            Vector3 at = hitBlock.transform.position;
            if (hitBlock.TryGetComponent(out BlockHealth bh) && (at - transform.position).magnitude < 3.2f)
            {
                CombatManager.Instance?.ServerBurst(at, CombatManager.Debris.Wood);
                bh.TakeDamage(blockDamage * damageScale, dropItem: false);
            }
            hitBlock = null;
            return;
        }

        if (goal == Goal.Player && targetPlayer != null)
        {
            // Players are 2 m tall with the pivot in the middle.
            Vector3 d = targetPlayer.transform.position - Vector3.up - transform.position;
            if (Flat(d).magnitude <= attackRange + 0.4f && Mathf.Abs(d.y) < 2f)
                targetPlayer.ServerDamage(playerDamage * damageScale);
        }
        else if (goal == Goal.Crop && FarmManager.Instance != null)
        {
            CombatManager.Instance?.ServerBurst(FarmGrid.TileCenter(targetTile) + Vector3.up * 0.3f, CombatManager.Debris.Leaves);
            if (++cropHits >= hitsPerCrop)
            {
                FarmManager.Instance.ServerDestroyCrop(targetTile);
                cropHits = 0;
                nextThink = 0f;
            }
        }
    }

    private void SetVelocity(Vector3 flat)
    {
        Vector3 v = rb.linearVelocity;
        Vector3 now = Vector3.MoveTowards(Flat(v), flat, 22f * Time.fixedDeltaTime);
        rb.linearVelocity = new Vector3(now.x, Mathf.Min(v.y, 3f), now.z);
    }

    private void Face(Vector3 dir)
    {
        dir = Flat(dir);
        if (dir.sqrMagnitude < 0.0001f) return;
        rb.MoveRotation(Quaternion.RotateTowards(rb.rotation, Quaternion.LookRotation(dir), 420f * Time.fixedDeltaTime));
    }

    private void StayOnTheGround()
    {
        Vector3 p = rb.position;
        if (!PhysicsSafety.IsFinite(p)) { IsDead = true; ServerManager.Despawn(NetworkObject); return; }

        float ground = FarmGrid.GroundHeight(p.x, p.z);
        if (p.y >= ground - 0.02f) return;
        rb.position = new Vector3(p.x, ground, p.z);
        Vector3 v = rb.linearVelocity;
        if (v.y < 0f) rb.linearVelocity = new Vector3(v.x, 0f, v.z);
    }

    private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

    // ══════════════════════════════════════════════════════════════════════════
    //  Animation (everyone)
    // ══════════════════════════════════════════════════════════════════════════

    private Quaternion armLRest, armRRest, legLRest, legRRest, headRest;
    private Vector3 bodyRest, headPosRest;
    private Vector3 lastPos;
    private float speed, stride, swingT = 1f;
    private bool leftSwing;

    private void CacheRest()
    {
        if (armL != null) armLRest = armL.localRotation;
        if (armR != null) armRRest = armR.localRotation;
        if (legL != null) legLRest = legL.localRotation;
        if (legR != null) legRRest = legR.localRotation;
        if (head != null) { headRest = head.localRotation; headPosRest = head.localPosition; }
        if (body != null) bodyRest = body.localPosition;
        lastPos = transform.position;
    }

    private void OnSwing(int prev, int next, bool asServer)
    {
        if (asServer && IsHostStarted) return;
        swingT = 0f;
        leftSwing = next % 2 == 0;
    }

    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f || legL == null) return;

        speed = Mathf.Lerp(speed, Mathf.Min(8f, Flat(transform.position - lastPos).magnitude / dt), dt * 8f);
        lastPos = transform.position;
        stride += speed * 2.9f * dt;

        float amount = Mathf.Clamp01(speed / 3f);
        float s = Mathf.Sin(stride);
        legL.localRotation = Tilt(legLRest, s * 34f * amount);
        legR.localRotation = Tilt(legRRest, -s * 34f * amount);

        float bob = Mathf.Abs(Mathf.Cos(stride)) * 0.045f * amount;
        body.localPosition = bodyRest + Vector3.up * bob;
        head.localPosition = headPosRest + Vector3.up * bob * 0.7f;
        head.localRotation = Quaternion.AngleAxis(Mathf.Sin(Time.time * 1.3f + headPosRest.y) * 9f * (1f - amount), Vector3.up) * headRest;

        // Swing: arm up during the windup, then slammed down.
        swingT = Mathf.Min(1f, swingT + dt / 0.75f);
        float lift = swingT < 0.45f ? Mathf.SmoothStep(0f, -105f, swingT / 0.45f)
                   : swingT < 0.62f ? Mathf.Lerp(-105f, 38f, (swingT - 0.45f) / 0.17f)
                                    : Mathf.SmoothStep(38f, 0f, (swingT - 0.62f) / 0.38f);
        armL.localRotation = Tilt(armLRest, -s * 20f * amount + (leftSwing ? lift : lift * 0.35f));
        armR.localRotation = Tilt(armRRest, s * 20f * amount + (leftSwing ? lift * 0.35f : lift));
    }

    private static Quaternion Tilt(Quaternion rest, float degrees) => Quaternion.AngleAxis(degrees, Vector3.right) * rest;
}
