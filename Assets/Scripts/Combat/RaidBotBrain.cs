// Scripts/Combat/RaidBotBrain.cs
//
// What a raid bot decides. Runs on the server, ten times a second.
//
// Two steps per tick: Sense() works out what the bot knows, then the behaviour
// tree picks one action. The brain only gives orders (MoveTo, Halt, Swing,
// Shoot); RaidBot is the body that carries them out.
//
// THE TREE, highest priority first
//   Stunned        knocked back: nothing to decide
//   Attack going   a swing or a shot has started: see it through
//   Retreat        badly hurt, once per bot: run for cover, patch itself up
//   Fight          Raider:  lunge, hop back out of reach, circle, lunge again
//                  Shooter: shoot from range, back off, circle, close in if
//                           there is no clear shot
//   Investigate    lost sight of a player, or an ally was hit: go and look
//   Raid crops     walk to the nearest free bed and rip it out (raiders only)
//   Hunt           nothing planted, or a shooter: come for whoever is around
//   Wander         nothing to do
//
// WHAT IT KNOWS. A bot only reacts to a player it can see (in front of it, with
// nothing in between), hear (very close) or was hurt by. It remembers where it
// last saw them and goes there, not to where they really are.
//
// A GROUP doesn't all chase the same player: past maxAttackers the rest carry on
// with the crops.
using System.Collections.Generic;
using FarmOS.AI;
using UnityEngine;
using UnityEngine.AI;

internal sealed class RaidBotBrain
{
    private readonly RaidBot bot;
    private readonly BehaviourTree tree;

    public string Doing => tree.Doing;
    public PlayerHealth Target { get; private set; }

    private Vector3 Pos => bot.transform.position;

    public RaidBotBrain(RaidBot bot)
    {
        this.bot = bot;
        home = bot.transform.position;
        tree = new BehaviourTree(Build());
    }

    private BTNode Build() =>
        new Selector("Bot",
            new Sequence("Stunned?", new Condition("Knocked back", () => bot.IsStaggered), new Act("Stunned", () => BTStatus.Running)),
            new Sequence("Mid-attack?", new Condition("Attack started", () => bot.IsAttacking), new Act("Attacking", FinishAttack)),

            new Sequence("Retreat",
                new Condition("Badly hurt", ShouldRetreat),
                new Selector("Get away",
                    new Sequence("Run", new Condition("Not safe yet", () => escape == Escape.Running), new Act("Running for cover", Flee, PickFleeSpot)),
                    new Act("Repairing", Repair, () => repairUntil = Time.time + bot.repairSeconds))),

            new Sequence("Fight",
                new Condition("Sees a player", () => Target != null && inSight),
                new Selector("How",
                    new Sequence("Too close to miss", new Condition("In reach", InReach), new Act("Hitting", Hit)),
                    new Sequence("Shoot", new Condition("Clear shot", ClearShot), new Act("Shooting", Shoot)),
                    new Sequence("Give ground", new Condition("Too close", TooClose), new Act("Backing off", BackOff, ForgetSpot)),
                    new Sequence("Hold range", new Condition("In range", InRange), new Act("Circling", Circle, ForgetSpot)),
                    ThroughWalls(new Act("Closing in", CloseIn, ForgetSpot)))),

            new Sequence("Investigate",
                new Condition("Remembers a player", () => Time.time - lastSeenAt < bot.memorySeconds),
                ThroughWalls(new Act("Investigating", Investigate, () => lookedSince = -1f))),

            new Sequence("Raid crops",
                new Condition("Crops left", () => hasCrop),
                ThroughWalls(
                    new Sequence("At the bed", new Condition("Close enough", AtCrop), new Act("Ripping out crops", RipCrop)),
                    new Act("Walking to crops", () => Go(FarmGrid.TileCenter(Tile), bot.walkSpeed, 0.9f)))),

            new Sequence("Hunt",
                new Condition("Someone around", FindPrey),
                ThroughWalls(new Act("Hunting", () => Go(prey.transform.position, bot.walkSpeed, bot.preferredRange)))),

            new Act("Wandering", Wander, () => wanderAt = 0f));

    /// <summary>Do these, but if the path leads through something built, smash that first.</summary>
    private BTNode ThroughWalls(params BTNode[] then)
    {
        var all = new List<BTNode>
        {
            new Sequence("Wall in the way?", new Condition("Path is blocked", () => bot.Wall != null), new Act("Smashing", Smash)),
        };
        all.AddRange(then);
        return new Selector("Get there", all.ToArray());
    }

    public void Tick()
    {
        Sense();
        tree.Tick();
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Senses and memory
    // ══════════════════════════════════════════════════════════════════════════

    private bool inSight;
    private float distance;
    private Vector3 lastSeen, targetVelocity, targetWas;
    private float lastSeenAt = -999f, targetWasAt;

    private PlayerHealth grudge;
    private float grudgeUntil;

    private void Sense()
    {
        // gamerule botsAggro false: players are left alone, crops are still fair game.
        bool aggro = GameRules.Bool(GameRules.BotsAggro);
        if (grudge != null && (!aggro || Time.time > grudgeUntil || !grudge.IsTargetable)) grudge = null;
        if (Target != null && (!aggro || !Target.IsTargetable)) { Target = null; lastSeenAt = -999f; }

        LookForCrops();

        PlayerHealth best = null;
        float bestScore = float.MaxValue, bestDistance = 0f;
        if (aggro)
            foreach (PlayerHealth p in PlayerHealth.All)
            {
                if (p == null || !p.IsTargetable) continue;
                Vector3 to = Flat(p.transform.position - Pos);
                float d = to.magnitude;
                if (d > bot.sightRange) continue;

                bool known = p == Target || p == grudge;
                bool heard = d < bot.hearRange;
                if (!known && !heard && Vector3.Angle(bot.transform.forward, to) > bot.sightAngle * 0.5f) continue;
                if (d > 2.5f && !CanSee(Pos + Vector3.up * bot.eyeHeight, p)) continue;
                // Enough of the group are on this one: leave them to it and take the crops.
                if (!known && !heard && hasCrop && OthersOn(p) >= bot.maxAttackers) continue;

                float score = d - (p == grudge ? 8f : 0f) - (p == Target ? 3f : 0f);
                if (score < bestScore) { bestScore = score; best = p; bestDistance = d; }
            }

        inSight = best != null;
        if (inSight)
        {
            Vector3 now = best.transform.position;
            float dt = Time.time - targetWasAt;
            targetVelocity = best == Target && dt > 0.01f && dt < 0.5f
                ? Vector3.Lerp(targetVelocity, Vector3.ClampMagnitude((now - targetWas) / dt, 30f), 0.6f)
                : Vector3.zero;
            targetWas = now;
            targetWasAt = Time.time;

            Target = best;
            distance = bestDistance;
            lastSeen = now;
            lastSeenAt = Time.time;
        }
        else if (Time.time - lastSeenAt >= bot.memorySeconds) Target = null;
    }

    /// <summary>Someone hurt this bot: it knows where from, and tells the bots around it.</summary>
    public void OnHurt(PlayerHealth by)
    {
        if (by == null || !by.IsTargetable || !GameRules.Bool(GameRules.BotsAggro)) return;
        grudge = by;
        grudgeUntil = Time.time + 12f;
        lastHurtAt = Time.time;
        Hear(by);
        foreach (RaidBot b in RaidBot.All)
            if (b != null && b != bot && b.Brain != null && Flat(b.transform.position - Pos).magnitude < bot.alertRange &&
                OthersOn(by) < bot.maxAttackers) b.Brain.Hear(by);
    }

    private void Hear(PlayerHealth p)
    {
        if (Target != null && inSight) return;
        Target = p;
        lastSeen = p.transform.position;
        lastSeenAt = Time.time;
    }

    private int OthersOn(PlayerHealth p)
    {
        int n = 0;
        foreach (RaidBot b in RaidBot.All)
            if (b != null && b != bot && b.Brain != null && b.Brain.Target == p) n++;
        return n;
    }

    /// <summary>Nothing solid between a point and a player's head or chest. Other bots don't block the view.</summary>
    private static bool CanSee(Vector3 from, PlayerHealth p)
    {
        Vector3 mid = p.transform.position;
        return Clear(from, mid + Vector3.up * 0.7f) || Clear(from, mid);
    }

    private static bool Clear(Vector3 from, Vector3 to)
    {
        Vector3 d = to - from;
        return !Physics.Raycast(from, d.normalized, out RaycastHit hit, d.magnitude,
                                CombatLayers.SolidMask & ~CombatLayers.BotMask, QueryTriggerInteraction.Ignore)
               || hit.collider.GetComponentInParent<PlayerHealth>() != null;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Retreat
    // ══════════════════════════════════════════════════════════════════════════

    private enum Escape { NotYet, Running, Repairing, Done }
    private Escape escape;
    private Vector3 fleeTo;
    private float fleeUntil, repairUntil, lastHurtAt = -999f;

    private bool ShouldRetreat()
    {
        if (escape == Escape.NotYet && bot.Health <= bot.maxHealth * bot.retreatBelow &&
            (Target != null || Time.time - lastHurtAt < 5f)) escape = Escape.Running;
        return escape == Escape.Running || escape == Escape.Repairing;
    }

    /// <summary>Somewhere further from the player, out of their sight if possible.</summary>
    private void PickFleeSpot()
    {
        fleeUntil = Time.time + 8f;
        Vector3 threat = Time.time - lastSeenAt < 10f ? lastSeen : Pos - bot.transform.forward;
        Vector3 away = Flat(Pos - threat);
        away = away.sqrMagnitude > 0.01f ? away.normalized : -bot.transform.forward;

        float best = float.MinValue;
        for (int i = 0; i < 12; i++)
        {
            float a = (i % 2 == 0 ? 1f : -1f) * (i / 2) * 20f;
            Vector3 at = Pos + Quaternion.Euler(0f, a, 0f) * away * Random.Range(14f, 22f);
            if (!RaidNavMesh.FindStandable(at, 3f, out Vector3 spot)) continue;
            if (!RaidNavMesh.FindPath(Pos, spot, scratch, out bool complete) || !complete) continue;
            bool hidden = Target == null || !CanSee(spot + Vector3.up * 1.4f, Target);
            float score = Flat(spot - threat).magnitude - RaidNavMesh.Length(scratch) * 0.5f + (hidden ? 12f : 0f);
            if (score > best) { best = score; fleeTo = spot; }
        }
        if (best == float.MinValue) escape = Escape.Done;       // cornered: fight it out
    }

    private BTStatus Flee()
    {
        if (escape == Escape.Running &&
            (Time.time >= fleeUntil || Go(fleeTo, bot.chaseSpeed, 1f) != BTStatus.Running || bot.PathEnded))
            escape = Escape.Repairing;
        return BTStatus.Running;
    }

    private BTStatus Repair()
    {
        bot.Halt(lastSeen);
        bot.ServerRepair(bot.maxHealth * bot.repairTo, bot.repairSeconds);
        // Found again, or patched up: back into it. Only one retreat per bot.
        if (Time.time >= repairUntil || (inSight && distance < bot.tooClose)) escape = Escape.Done;
        return BTStatus.Running;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Fighting
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>When the next bolt may be fired at each player, so a group doesn't fire as one.</summary>
    private static readonly Dictionary<PlayerHealth, float> nextAt = new();

    private readonly NavMeshPath scratch = new();
    private Vector3 spot;
    private bool haveSpot;
    private float newSpotAt;

    private void ForgetSpot() => newSpotAt = 0f;

    private BTStatus FinishAttack()
    {
        bot.Halt(bot.AttackPoint);
        return BTStatus.Running;
    }

    private bool InReach() => distance <= bot.attackRange && bot.CanAttack &&
                              Mathf.Abs(Target.transform.position.y - 1f - Pos.y) < 2f;

    private BTStatus Hit()
    {
        bot.Halt(Target.transform.position);
        bot.SwingAt(Target);
        return BTStatus.Running;
    }

    /// <summary>A raider that is ready to lunge doesn't keep any distance.</summary>
    private bool Ready => !bot.IsShooter && bot.CanAttack;
    private bool TooClose() => distance < bot.tooClose && !Ready;
    private bool InRange() => distance <= bot.preferredRange + (bot.IsShooter ? 5f : 1.5f) && !Ready;

    private bool ClearShot()
    {
        if (!bot.IsShooter || distance > bot.shootRange || !bot.CanShoot) return false;
        if (nextAt.TryGetValue(Target, out float t) && Time.time < t) return false;
        return CanSee(bot.ChestPoint, Target);
    }

    private BTStatus Shoot()
    {
        nextAt[Target] = Time.time + bot.groupShotGap;
        bot.Halt(Target.transform.position);
        bot.ShootAt(Target);
        return BTStatus.Running;
    }

    /// <summary>
    /// Where to put the bolt so it meets a player who keeps moving the same way.
    /// The flight time depends on where they will be and the other way round, so
    /// go back and forth a few times; it settles at once. Changing direction
    /// after the shot is what beats it.
    /// </summary>
    public Vector3 Lead(Vector3 from, PlayerHealth p)
    {
        Vector3 now = p.transform.position + Vector3.up * 0.2f, at = now;
        if (p != Target) return at;
        for (int i = 0; i < 4; i++)
            at = now + Flat(targetVelocity) * (Vector3.Distance(from, at) / bot.boltSpeed);
        return at;
    }

    private BTStatus BackOff()
    {
        if (Time.time >= newSpotAt || bot.HasArrived || bot.Wall != null) PickSpot(bot.preferredRange, 1.2f);
        if (haveSpot) bot.MoveTo(spot, bot.IsShooter ? bot.walkSpeed * 1.15f : bot.chaseSpeed, 0.5f, Target.transform.position);
        else bot.Halt(Target.transform.position);
        return BTStatus.Running;
    }

    private BTStatus Circle()
    {
        if (Time.time >= newSpotAt || bot.Wall != null) PickSpot(bot.preferredRange, Random.Range(1.8f, 3.2f), bot.IsShooter ? 3f : 1.5f);
        if (haveSpot) bot.MoveTo(spot, bot.walkSpeed, 0.5f, Target.transform.position);
        else bot.Halt(Target.transform.position);
        return BTStatus.Running;
    }

    private BTStatus CloseIn()
    {
        if (!bot.IsShooter)
        {
            bot.MoveTo(Target.transform.position, bot.chaseSpeed, 1.1f);
            return BTStatus.Running;
        }
        if (Time.time >= newSpotAt) PickSpot(bot.preferredRange, 1.5f);
        bot.MoveTo(haveSpot ? spot : Target.transform.position, bot.chaseSpeed, 0.6f);
        return BTStatus.Running;
    }

    /// <summary>
    /// A place on a ring around the target: with a clear shot, not far to walk, and
    /// away from the other bots. That last part is what makes a group surround
    /// a player instead of queueing up in front of them. Spots closer than
    /// <paramref name="minWalk"/> don't count, so a bot that circles keeps moving.
    /// </summary>
    private void PickSpot(float radius, float keepSeconds, float minWalk = 0f)
    {
        newSpotAt = Time.time + keepSeconds;
        haveSpot = false;
        Vector3 centre = Target.transform.position;
        Vector3 from = Flat(Pos - centre);
        if (from.sqrMagnitude < 0.01f) from = -bot.transform.forward;
        from.Normalize();

        float best = float.MinValue;
        for (int i = 0; i < 11; i++)
        {
            float a = (i % 2 == 0 ? 1f : -1f) * ((i + 1) / 2) * 24f + Random.Range(-8f, 8f);
            Vector3 at = centre + Quaternion.Euler(0f, a, 0f) * from * (radius * Random.Range(0.85f, 1.15f));
            if (!RaidNavMesh.FindStandable(at, 2f, out Vector3 p)) continue;
            if (Flat(p - Pos).magnitude < minWalk) continue;

            float room = 6f;
            foreach (RaidBot b in RaidBot.All)
                if (b != null && b != bot) room = Mathf.Min(room, Flat(b.Destination - p).magnitude);

            float score = room - Flat(p - Pos).magnitude * 0.5f + (CanSee(p + Vector3.up * 1.3f, Target) ? 10f : 0f);
            if (score > best) { best = score; spot = p; haveSpot = true; }
        }
    }

    private float lookedSince;

    private BTStatus Investigate()
    {
        if (lookedSince < 0f)
        {
            if (Go(lastSeen, bot.chaseSpeed, 1.5f) == BTStatus.Running && !bot.PathEnded) return BTStatus.Running;
            lookedSince = Time.time;
        }
        // There, and nobody in sight: look around, then give up.
        float t = Time.time - lookedSince;
        bot.Halt(Pos + Quaternion.Euler(0f, t * 170f, 0f) * Vector3.forward * 3f);
        if (t > 2f) { lastSeenAt = -999f; Target = null; }
        return BTStatus.Running;
    }

    private BTStatus Smash()
    {
        bot.Halt(bot.Wall.transform.position);
        bot.SwingAt(bot.Wall);
        return BTStatus.Running;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Crops, hunting, wandering
    // ══════════════════════════════════════════════════════════════════════════

    public bool HasCropGoal => hasCrop && Target == null;
    public Vector2Int Tile { get; private set; }
    private bool hasCrop;
    private float nextCropLook;
    private readonly Dictionary<Vector2Int, float> outOfReach = new();

    private void LookForCrops()
    {
        FarmManager farm = FarmManager.Instance;
        if (farm == null || bot.IsShooter) { hasCrop = false; return; }
        // Keep at the same bed until it's gone instead of wandering between equally close ones.
        if (hasCrop && farm.ServerHasCrop(Tile) && !Unreachable(Tile)) return;
        if (hasCrop) nextCropLook = 0f;
        if (Time.time < nextCropLook) return;
        nextCropLook = Time.time + 0.5f;
        hasCrop = farm.ServerNearestCrop(Pos, bot.farmRange, out Vector2Int tile, t => Unreachable(t) || SomeoneElseHas(t))
                  && !Unreachable(tile);
        Tile = tile;
        bot.ResetCropHits();
    }

    private bool Unreachable(Vector2Int t) => outOfReach.TryGetValue(t, out float until) && Time.time < until;

    /// <summary>Another bot is already on this bed (so a group spreads over the field).</summary>
    private bool SomeoneElseHas(Vector2Int t)
    {
        foreach (RaidBot b in RaidBot.All)
            if (b != null && b != bot && b.Brain != null && b.Brain.HasCropGoal && b.Brain.Tile == t) return true;
        return false;
    }

    private bool AtCrop()
    {
        if (Flat(FarmGrid.TileCenter(Tile) - Pos).magnitude <= 1f) return true;
        if (bot.PathEnded) outOfReach[Tile] = Time.time + 20f;      // on an island, say: try another
        return false;
    }

    private BTStatus RipCrop()
    {
        bot.Halt(FarmGrid.TileCenter(Tile));
        bot.SwingAtCrop(Tile);
        return BTStatus.Running;
    }

    private PlayerHealth prey;

    private bool FindPrey()
    {
        prey = null;
        if (!GameRules.Bool(GameRules.BotsAggro)) return false;
        float best = bot.farmRange;
        foreach (PlayerHealth p in PlayerHealth.All)
        {
            if (p == null || !p.IsTargetable) continue;
            float d = Flat(p.transform.position - Pos).magnitude;
            if (d < best) { best = d; prey = p; }
        }
        return prey != null;
    }

    private readonly Vector3 home;
    private float wanderAt;
    private Vector3 wanderTo;

    private BTStatus Wander()
    {
        if (Time.time >= wanderAt)
        {
            wanderAt = Time.time + Random.Range(4f, 8f);
            Vector2 r = Random.insideUnitCircle * 9f;
            if (!RaidNavMesh.FindStandable(home + new Vector3(r.x, 0f, r.y), 3f, out wanderTo)) wanderTo = Pos;
        }
        return Go(wanderTo, bot.walkSpeed * 0.6f, 0.8f);
    }

    /// <summary>Walk somewhere. Success once there.</summary>
    private BTStatus Go(Vector3 to, float speed, float stopAt)
    {
        if (Flat(to - Pos).magnitude <= stopAt) { bot.Halt(null); return BTStatus.Success; }
        bot.MoveTo(to, speed, stopAt);
        return BTStatus.Running;
    }

    private static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
}
