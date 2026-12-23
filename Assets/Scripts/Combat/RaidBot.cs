// Scripts/Combat/RaidBot.cs
//
// A raid bot's BODY. There are two kinds, same script, different numbers:
//   Raider    rips out crops, smashes walls, lunges at players and hops back.
//   Shooter   only shoots: from far away, and at where you are going to be.
//
// The body is health, walking, hitting, shooting and animation. What it
// decides to do is in RaidBotBrain (a behaviour tree). The server runs both;
// clients get its position through the NetworkTransform and work the animation
// out from how it moves.
//
// MOVEMENT. The brain says where to; RaidNavMesh gives the A* path; the bot
// walks along its corners. It is a Rigidbody rather than a NavMeshAgent, so a
// car, a saw or an axe pushes it the way it would push anything else. Until a
// NavMesh is ready it walks straight at its goal. Its height is also clamped to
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
using UnityEngine.AI;

[RequireComponent(typeof(Rigidbody))]
public class RaidBot : NetworkBehaviour
{
    public static readonly List<RaidBot> All = new();

    public enum BotKind { Raider, Shooter }

    [Header("Kind")]
    public BotKind kind;
    [Tooltip("Height of its eyes (m).")]
    [Min(0.1f)] public float eyeHeight = 1.5f;

    [Header("Stats")]
    [Min(1f)] public float maxHealth = 100f;
    [Min(0f)] public float walkSpeed = 2.6f;
    [Min(0f)] public float chaseSpeed = 4.4f;

    [Header("Distance to a player")]
    [Tooltip("The distance it likes to keep (m). A raider only while it waits for its next lunge.")]
    [Min(1f)] public float preferredRange = 4.8f;
    [Tooltip("Closer than this it backs away (m).")]
    [Min(0f)] public float tooClose = 3.6f;

    [Header("Shooting (shooters)")]
    [Min(0f)] public float shotDamage = 8f;
    [Tooltip("Speed of the bolt (m/s). It aims ahead of a moving player by exactly this.")]
    [Min(1f)] public float boltSpeed = 36f;
    [Tooltip("Furthest it will shoot from (m).")]
    [Min(1f)] public float shootRange = 34f;
    [Min(0.1f)] public float shotInterval = 1.7f;
    [Tooltip("Seconds it stands still with its arm up before the bolt leaves: the player's cue to move.")]
    [Min(0f)] public float shotWindup = 0.5f;
    [Tooltip("How far off a shot can be (degrees).")]
    [Min(0f)] public float shotSpread = 0.4f;
    [Tooltip("Seconds between two shots at the same player, whichever bots fire them.")]
    [Min(0f)] public float groupShotGap = 0.45f;
    [Tooltip("End of the barrel while aiming, seen from the bot.")]
    public Vector3 muzzle = new(0.29f, 1.36f, 1.12f);
    [Tooltip("How far the gun arm hangs down while it isn't aiming (degrees).")]
    public float gunRestTilt = 42f;

    [Header("Hitting (crops, walls, and players who come too close)")]
    [Min(0f)] public float playerDamage = 9f;
    [Min(0f)] public float blockDamage = 30f;
    [Min(0.1f)] public float attackRange = 2.6f;
    [Min(0.1f)] public float attackInterval = 1.3f;
    [Tooltip("Seconds before it lunges at a player again.")]
    [Min(0.1f)] public float lungeInterval = 2.4f;
    [Tooltip("Speed of the lunge (m/s). It starts from attackRange away.")]
    [Min(0f)] public float lungeSpeed = 6f;
    [Tooltip("Seconds between starting a swing and it landing.")]
    [Min(0f)] public float attackWindup = 0.4f;
    [Tooltip("Swings needed to rip out one crop tile.")]
    [Min(1)] public int hitsPerCrop = 4;

    [Header("Senses")]
    [Min(0f)] public float sightRange = 24f;
    [Tooltip("Width of its view (degrees).")]
    [Range(10f, 360f)] public float sightAngle = 150f;
    [Tooltip("Closer than this it notices a player behind it too (m).")]
    [Min(0f)] public float hearRange = 7f;
    [Tooltip("Seconds it remembers a player it can't see any more.")]
    [Min(0f)] public float memorySeconds = 8f;
    [Min(0f)] public float farmRange = 90f;

    [Header("Group")]
    [Tooltip("How many go for the same player while there are crops left. The rest keep raiding.")]
    [Min(1)] public int maxAttackers = 4;
    [Tooltip("Bots this close to one that gets hurt come to help (m).")]
    [Min(0f)] public float alertRange = 18f;

    [Header("Retreat (once per bot)")]
    [Range(0f, 1f)] public float retreatBelow = 0.3f;
    [Range(0f, 1f)] public float repairTo = 0.6f;
    [Min(0.1f)] public float repairSeconds = 5f;

    [Header("Parts (set by the setup tool)")]
    public Collider headCollider;
    public Transform head, body, armL, armR, legL, legR;

    private readonly SyncVar<float> health = new(100f);
    /// <summary>Counts swings, so every client plays one animation per swing.</summary>
    private readonly SyncVar<int> swings = new(0);
    /// <summary>Arm up, about to shoot.</summary>
    private readonly SyncVar<bool> aiming = new(false);

    public float Health => health.Value;
    public bool IsDead { get; private set; }

    /// <summary>Set by RaidManager: multiplies the damage it deals (difficulty).</summary>
    [System.NonSerialized] public float damageScale = 1f;

    private Rigidbody rb;

    // ── Server ────────────────────────────────────────────────────────────────
    internal RaidBotBrain Brain { get; private set; }
    /// <summary>What the behaviour tree is doing right now. Server only; for testing.</summary>
    public string Doing => Brain != null ? Brain.Doing : "";

    private float nextThink, staggerUntil;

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
        Brain = new RaidBotBrain(this);
        lastProgressPos = transform.position;
        lastProgressTime = Time.time;
        nextThink = Time.time + Random.Range(0f, 0.1f);     // don't all think on the same frame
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
        if (who != null) Brain?.OnHurt(who);

        if (!rb.isKinematic && PhysicsSafety.IsFinite(push)) rb.AddForce(push, ForceMode.VelocityChange);
        staggerUntil = Mathf.Max(staggerUntil, Time.time + (headshot ? 0.45f : push.sqrMagnitude > 0.01f ? 0.2f : 0f));

        if (headshot) CancelShot();                 // a good hit spoils its aim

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

    /// <summary>Server: patch itself up towards an amount, over so many seconds.</summary>
    [Server]
    internal void ServerRepair(float upTo, float seconds)
    {
        if (IsDead || health.Value >= upTo) return;
        health.Value = Mathf.Min(upTo, health.Value + maxHealth * repairTo / Mathf.Max(0.1f, seconds) * ThinkEvery);
    }

    /// <summary>Server: destroy it now (the kill command).</summary>
    [Server]
    public void ServerKill() { if (!IsDead) Die(); }

    [Server]
    private void Die()
    {
        IsDead = true;
        CombatManager.Instance?.ServerReportBotWreck(transform.position, transform.eulerAngles.y, kind);
        ServerManager.Despawn(NetworkObject);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  The server's step
    // ══════════════════════════════════════════════════════════════════════════

    private const float ThinkEvery = 0.1f;

    private void FixedUpdate()
    {
        if (!IsServerInitialized || IsDead) return;

        StayOnTheGround();
        if (IsDead) return;

        if (hitLandsAt > 0f && Time.time >= hitLandsAt) LandHit();
        if (fireAt > 0f && Time.time >= fireAt) Fire();
        if (Time.time >= nextThink) { nextThink = Time.time + ThinkEvery; Brain.Tick(); }

        if (IsStaggered) return;                                // knocked back: let physics have it
        if (moving && !IsAttacking) Follow();
        else if (hitLandsAt > 0f && hitPlayer != null) Lunge();
        else SetVelocity(Vector3.zero);
        if (lookAt.HasValue) Face(lookAt.Value - transform.position);
    }

    /// <summary>During the windup of a hit on a player: jump the last metres, so it hits from out of arm's reach.</summary>
    private void Lunge()
    {
        Vector3 d = Flat(hitPlayer.transform.position - transform.position);
        SetVelocity(d.magnitude > 1.2f ? d.normalized * lungeSpeed : Vector3.zero);
    }

    internal bool IsStaggered => Time.time < staggerUntil;

    // ══════════════════════════════════════════════════════════════════════════
    //  Walking
    // ══════════════════════════════════════════════════════════════════════════

    private bool moving;
    private Vector3 moveTo, pathedTo;
    private float moveSpeed, moveStop;
    private Vector3? lookAt;

    private NavMeshPath path;
    private Vector3[] corners = System.Array.Empty<Vector3>();
    private int corner;
    private bool onMesh, pathComplete;
    private float nextPath;

    private BaseBlock wall;
    private float wallUntil;

    private Vector3 lastProgressPos;
    private float lastProgressTime, sideStep, sideStepUntil;

    internal bool HasArrived => !moving || Flat(moveTo - transform.position).magnitude <= moveStop;
    /// <summary>It got as close as the path goes, but that isn't all the way.</summary>
    internal bool PathEnded { get; private set; }
    /// <summary>The block its path wants to go through, while it is standing in front of it.</summary>
    internal BaseBlock Wall => wall != null && Time.time < wallUntil ? wall : null;
    /// <summary>Where it is going, or where it is.</summary>
    internal Vector3 Destination => moving ? moveTo : transform.position;

    /// <summary>Walk to a point. With <paramref name="look"/> it keeps facing that instead of the way it walks.</summary>
    internal void MoveTo(Vector3 to, float speed, float stopAt, Vector3? look = null)
    {
        if (!moving || Flat(to - pathedTo).sqrMagnitude > 1.5f * 1.5f) { nextPath = 0f; PathEnded = false; }
        if (!moving) { lastProgressPos = transform.position; lastProgressTime = Time.time; }
        moving = true;
        moveTo = to;
        moveSpeed = speed;
        moveStop = stopAt;
        lookAt = look;
    }

    internal void Halt(Vector3? look)
    {
        moving = false;
        lookAt = look;
    }

    private void Follow()
    {
        Vector3 pos = transform.position;
        if (Flat(moveTo - pos).magnitude <= moveStop) { SetVelocity(Vector3.zero); return; }

        if (Time.time >= nextPath)
        {
            nextPath = Time.time + Random.Range(0.5f, 0.8f);
            pathedTo = moveTo;
            path ??= new NavMeshPath();
            onMesh = RaidNavMesh.FindPath(pos, moveTo, path, out pathComplete);
            corners = onMesh ? path.corners : System.Array.Empty<Vector3>();
            corner = 1;
        }

        Vector3 next = moveTo;
        if (onMesh && corners.Length > 0)
        {
            while (corner < corners.Length - 1 && Flat(corners[corner] - pos).magnitude < 0.35f) corner++;
            next = corners[Mathf.Min(corner, corners.Length - 1)];
            if (corner >= corners.Length - 1 && Flat(next - pos).magnitude < 0.5f)
            {
                PathEnded = !pathComplete;
                SetVelocity(Vector3.zero);
                return;
            }
        }

        Vector3 want = Flat(next - pos).normalized;
        LookForWall(want, next);
        Vector3 dir = Steer(want);
        SetVelocity(dir * moveSpeed);
        if (!lookAt.HasValue) Face(dir);
        CheckStuck();
    }

    /// <summary>A block right in front, on a path that means to go through it.</summary>
    private void LookForWall(Vector3 want, Vector3 next)
    {
        for (int i = 0; i < 2; i++)
        {
            Vector3 from = transform.position + Vector3.up * (i == 0 ? 0.6f : 1.5f);
            if (!Physics.SphereCast(from, 0.28f, want, out RaycastHit hit, 0.6f, 1 << GridSnap.BlockLayer,
                                    QueryTriggerInteraction.Ignore)) continue;
            BaseBlock b = GridSnap.FindBlock(hit);
            if (b == null) continue;

            // Does the path really go through this block, or only close by it? Around
            // something it keeps at least 0.8 m from the middle of any block.
            Vector3 to = Flat(b.transform.position - transform.position);
            float along = Mathf.Clamp(Vector3.Dot(to, want), 0f, Flat(next - transform.position).magnitude);
            if (onMesh && (to - want * along).magnitude > 0.7f) continue;
            SetWall(b);
            return;
        }
    }

    private void SetWall(BaseBlock b)
    {
        if (b == null) return;
        wall = b;
        wallUntil = Time.time + 0.5f;
    }

    /// <summary>Along the path, keeping clear of other bots. Without a NavMesh, also around trees and rocks.</summary>
    private Vector3 Steer(Vector3 want)
    {
        Vector3 dir = want;
        if (!onMesh && Time.time > sideStepUntil &&
            Physics.SphereCast(transform.position + Vector3.up * 0.75f, 0.35f, want, out RaycastHit hit, 1.6f,
                               CombatLayers.ResourceMask, QueryTriggerInteraction.Ignore))
        {
            // Round the side that is already closer to the way we want to go.
            Vector3 away = Flat(hit.collider.bounds.center - transform.position);
            sideStep = Vector3.Cross(want, away).y > 0f ? -1f : 1f;
            sideStepUntil = Time.time + 0.7f;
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

    /// <summary>Not getting anywhere: go for whatever block we're pressed against, or slide off sideways.</summary>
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
        nextPath = 0f;

        Vector3 chest = transform.position + Vector3.up * 0.9f;
        foreach (Collider c in Physics.OverlapSphere(chest, 1.1f, 1 << GridSnap.BlockLayer, QueryTriggerInteraction.Ignore))
        {
            Construct con = Construct.FromCollider(c);
            BaseBlock b = con != null ? con.NearestBlock(chest + transform.forward * 0.5f) : null;
            if (b != null) { SetWall(b); return; }
        }
        sideStep = Random.value < 0.5f ? -1f : 1f;
        sideStepUntil = Time.time + 0.8f;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Hitting
    // ══════════════════════════════════════════════════════════════════════════

    private float nextAttack, hitLandsAt = -1f;
    private BaseBlock hitBlock;
    private PlayerHealth hitPlayer;
    private Vector2Int hitTile;
    private int cropHits;

    internal bool CanAttack => Time.time >= nextAttack && !IsAttacking;
    internal bool IsAttacking => hitLandsAt > 0f || fireAt > 0f;
    /// <summary>What the attack in progress is aimed at.</summary>
    internal Vector3? AttackPoint => fireAt > 0f && shotAt != null ? shotAt.transform.position : lookAt;

    internal void ResetCropHits() => cropHits = 0;

    internal void SwingAt(BaseBlock block)       { if (StartSwing()) hitBlock = block; }
    internal void SwingAt(PlayerHealth player)
    {
        if (!StartSwing()) return;
        hitPlayer = player;
        nextAttack = Time.time + lungeInterval;
    }
    internal void SwingAtCrop(Vector2Int tile)   { if (StartSwing()) hitTile = tile; }

    private bool StartSwing()
    {
        if (!CanAttack) return false;
        nextAttack = Time.time + attackInterval;
        hitLandsAt = Time.time + attackWindup;
        hitBlock = null;
        hitPlayer = null;
        swings.Value++;
        return true;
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
                RaidNavMesh.Changed(at);
                nextPath = 0f;
            }
        }
        else if (hitPlayer != null)
        {
            // Players are 2 m tall with the pivot in the middle.
            Vector3 d = hitPlayer.transform.position - Vector3.up - transform.position;
            if (Flat(d).magnitude <= 1.9f && Mathf.Abs(d.y) < 2f)
                hitPlayer.ServerDamage(playerDamage * damageScale);
        }
        else if (FarmManager.Instance != null && FarmManager.Instance.ServerHasCrop(hitTile) &&
                 Flat(FarmGrid.TileCenter(hitTile) - transform.position).magnitude < 2f)
        {
            CombatManager.Instance?.ServerBurst(FarmGrid.TileCenter(hitTile) + Vector3.up * 0.3f, CombatManager.Debris.Leaves);
            if (++cropHits >= hitsPerCrop)
            {
                FarmManager.Instance.ServerDestroyCrop(hitTile);
                cropHits = 0;
            }
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Shooting
    // ══════════════════════════════════════════════════════════════════════════

    private float nextShot, fireAt = -1f;
    private PlayerHealth shotAt;

    internal bool CanShoot => Time.time >= nextShot && !IsAttacking;
    internal bool IsShooter => kind == BotKind.Shooter;
    internal Vector3 ChestPoint => transform.position + Vector3.up * (eyeHeight - 0.35f);

    internal void ShootAt(PlayerHealth player)
    {
        if (!CanShoot) return;
        shotAt = player;
        fireAt = Time.time + shotWindup;
        nextShot = Time.time + shotInterval * Random.Range(0.85f, 1.25f);
        aiming.Value = true;
    }

    private void CancelShot()
    {
        fireAt = -1f;
        shotAt = null;
        aiming.Value = false;
    }

    private void Fire()
    {
        PlayerHealth target = shotAt;
        CancelShot();
        if (target == null || !target.IsTargetable) return;

        // Not from inside a wall it happens to be hugging.
        Vector3 from = transform.TransformPoint(muzzle);
        if (Physics.Linecast(ChestPoint, from, CombatLayers.SolidMask & ~CombatLayers.BotMask, QueryTriggerInteraction.Ignore))
            from = ChestPoint;

        Vector3 dir = (Brain.Lead(from, target) - from).normalized;
        dir = Quaternion.LookRotation(dir) * Quaternion.Euler(Random.insideUnitCircle * shotSpread) * Vector3.forward;
        Vector3 v = dir * boltSpeed;
        BotBolt.Launch(from, v, shotDamage * damageScale, authoritative: true);
        ObserversFire(from, v);
    }

    [ObserversRpc(ExcludeServer = true)]
    private void ObserversFire(Vector3 from, Vector3 velocity) => BotBolt.Launch(from, velocity, 0f, authoritative: false);

    // ══════════════════════════════════════════════════════════════════════════
    //  Physics
    // ══════════════════════════════════════════════════════════════════════════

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
    private Quaternion bodyTurn;
    private Vector3 bodyRest, headPosRest;
    private Vector3 lastPos;
    private float speed, stride, swingT = 1f;
    private bool leftSwing;
    private float aim;
    private Transform charge;

    private void CacheRest()
    {
        if (armL != null) armLRest = armL.localRotation;
        if (armR != null) armRRest = armR.localRotation;
        if (legL != null) legLRest = legL.localRotation;
        if (legR != null) legRRest = legR.localRotation;
        if (head != null) { headRest = head.localRotation; headPosRest = head.localPosition; }
        if (body != null) { bodyRest = body.localPosition; bodyTurn = body.localRotation; }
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

        // Cartoon walk: a good bounce, and a waddle from foot to foot.
        float bob = Mathf.Abs(Mathf.Cos(stride)) * 0.075f * amount;
        Quaternion waddle = Quaternion.AngleAxis(s * 5f * amount, Vector3.forward);
        body.localRotation = waddle * bodyTurn;
        body.localPosition = bodyRest + Vector3.up * bob;
        head.localPosition = headPosRest + Vector3.up * bob * 0.7f;
        head.localRotation = Quaternion.AngleAxis(Mathf.Sin(Time.time * 1.3f + headPosRest.y) * 9f * (1f - amount), Vector3.up) * waddle * headRest;

        // Swing: arm up during the windup, then slammed down.
        swingT = Mathf.Min(1f, swingT + dt / 0.75f);
        float lift = swingT < 0.45f ? Mathf.SmoothStep(0f, -105f, swingT / 0.45f)
                   : swingT < 0.62f ? Mathf.Lerp(-105f, 38f, (swingT - 0.45f) / 0.17f)
                                    : Mathf.SmoothStep(38f, 0f, (swingT - 0.62f) / 0.38f);

        // Shot: the gun arm comes up level and a charge grows at the muzzle.
        aim = Mathf.MoveTowards(aim, aiming.Value ? 1f : 0f, dt / (aiming.Value ? 0.2f : 0.35f));
        ShowCharge(dt);

        armL.localRotation = Tilt(armLRest, -s * 20f * amount + (leftSwing ? lift : lift * 0.35f));
        armR.localRotation = Tilt(armRRest, IsShooter
            ? (gunRestTilt + s * 6f * amount) * (1f - aim)                              // the gun: hangs, comes up to aim
            : s * 20f * amount + (leftSwing ? lift * 0.35f : lift));
    }

    private void ShowCharge(float dt)
    {
        if (!aiming.Value)
        {
            if (charge != null && charge.gameObject.activeSelf) charge.gameObject.SetActive(false);
            return;
        }
        if (charge == null)
        {
            charge = BotBolt.Ball(transform, 0f).transform;
            charge.localPosition = muzzle;
        }
        if (!charge.gameObject.activeSelf) { charge.gameObject.SetActive(true); charge.localScale = Vector3.zero; }
        charge.localScale = Vector3.MoveTowards(charge.localScale, Vector3.one * 0.16f, dt * 0.16f * 1.73f / Mathf.Max(0.05f, shotWindup));
    }

    private static Quaternion Tilt(Quaternion rest, float degrees) => Quaternion.AngleAxis(degrees, Vector3.right) * rest;
}
