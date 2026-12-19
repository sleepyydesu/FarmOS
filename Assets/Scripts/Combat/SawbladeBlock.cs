// Scripts/Combat/SawbladeBlock.cs
//
// A big circular blade for a BEARING. Wire an engine to the bearing and it
// spins; while it spins fast enough it cuts bots and fells trees.
//
//   • Base defence: bearing + blade on a wall or post, engine with no seat.
//   • On a car: bearing + blade on the front. Drive into a tree and it falls,
//     stump and all, without the log blocking the car.
//
// It takes its power from really spinning — the speed is read off the rigidbody
// — so a jammed, unpowered or out-of-fuel saw does nothing. It never cuts
// blocks or players.
//
// The blade is 2.3 m across, about the area of 2x2 blocks, centred on the bearing.
// It still counts as one cell for building, so blocks can be placed under its rim.
//
// The blade is SOLID over its whole disc (a thin convex collider, no friction),
// so bots, blocks and players bump into it. Two exceptions: the creation it is
// bolted to (Construct ignores parent/child collisions already), and trees and
// stumps, which it is told to ignore as it reaches them - it goes through them
// as it cuts instead of stopping the car on them.
//
// The axle is local +Y, the same as the bearing's axis, so the blade always
// lies flat on the disc whichever way the bearing faces.
using System.Collections.Generic;
using UnityEngine;

public class SawbladeBlock : VehiclePart
{
    [Header("Blade")]
    [Min(0.1f)] public float bladeRadius = 1.15f;
    [Tooltip("How far above and below the blade still counts as touching it (m).")]
    [Min(0.02f)] public float reach = 0.25f;

    [Header("Cutting")]
    [Tooltip("Damage per second to a bot at full speed.")]
    [Min(0f)] public float botDamagePerSecond = 160f;
    [Tooltip("Seconds between bites at a tree at full speed.")]
    [Min(0.02f)] public float treeHitInterval = 0.3f;
    [Tooltip("Bites to fell any tree. Independent of how many axe swings it takes.")]
    [Min(1)] public int bitesPerTree = 3;
    [Tooltip("Spin speed (deg/s) an engine at level 3 turns the bearing to.")]
    [Min(1f)] public float fullSpeed = 1080f;
    [Tooltip("Below this fraction of full speed it doesn't cut.")]
    [Range(0f, 1f)] public float minSpeed01 = 0.15f;

    private const float Tick = 0.1f;
    private float nextTick;
    private float treeCharge;

    private static readonly Collider[] found = new Collider[32];
    private static readonly Collider[] near = new Collider[32];
    private readonly HashSet<Collider> passing = new();
    private Collider blade;
    private float forgetPassing;
    private static readonly HashSet<Component> done = new();

    public override bool CanConnectTo(VehiclePart other) => false;
    public override bool HasConnectionPoint => false;

    /// <summary>How fast it is turning compared to what it's mounted on, 0..1 of full speed.</summary>
    public float Spin01
    {
        get
        {
            Rigidbody rb = BodyRb;
            if (rb == null || rb.isKinematic) return 0f;
            Vector3 w = rb.angularVelocity;
            Rigidbody parent = construct != null && construct.ParentMount != null ? construct.ParentMount.BodyRb : null;
            if (parent != null) w -= parent.angularVelocity;
            float deg = Mathf.Abs(Vector3.Dot(w, transform.up)) * Mathf.Rad2Deg;
            return PhysicsSafety.IsFinite(deg) ? Mathf.Clamp01(deg / fullSpeed) : 0f;
        }
    }

    private void FixedUpdate()
    {
        PassThroughTrees();
        if (!IsServer || Time.time < nextTick) return;
        nextTick = Time.time + Tick;

        float spin = Spin01;
        if (spin < minSpeed01) return;

        int n = Physics.OverlapBoxNonAlloc(transform.position, new Vector3(bladeRadius, reach, bladeRadius), found,
                                           transform.rotation, CombatLayers.BotMask | CombatLayers.ResourceMask,
                                           QueryTriggerInteraction.Ignore);
        done.Clear();
        HarvestableResource tree = null;
        Vector3 treePoint = default;

        for (int i = 0; i < n; i++)
        {
            Collider c = found[i];
            if (c == null || !Touches(c, out Vector3 point)) continue;

            RaidBot bot = c.GetComponentInParent<RaidBot>();
            if (bot != null)
            {
                if (done.Add(bot)) Cut(bot, point, spin);
                continue;
            }
            HarvestableResource res = c.GetComponentInParent<HarvestableResource>();
            bool wood = res is TreeNode || res is StumpNode;
            if (!wood || res.IsDestroying || (tree != null && res is not TreeNode)) continue;   // trunk before stump
            tree = res;
            treePoint = point;
        }

        if (tree == null) tree = LeaningTree(out treePoint);
        if (tree == null) { treeCharge = 0f; return; }
        treeCharge += Tick * spin;
        if (treeCharge < treeHitInterval) return;
        treeCharge = 0f;
        CombatManager.Instance?.ServerBurst(treePoint, CombatManager.Debris.Wood);
        CombatManager.Instance?.ServerSawTree(tree, Mathf.CeilToInt(tree.HitsNeeded / (float)bitesPerTree));
    }

    /// <summary>
    /// Trees and stumps a little ahead of the blade stop colliding with it, every
    /// physics step on every machine, so a car's saw slices on through them.
    /// </summary>
    private void PassThroughTrees()
    {
        if (blade == null)
        {
            foreach (Collider c in GetComponents<Collider>()) if (!c.isTrigger) { blade = c; break; }
            if (blade == null) return;
        }
        // IgnoreCollision is forgotten when a collider is switched off and on
        // (the construct going static, say), so the list is redone now and then.
        if (Time.time > forgetPassing) { passing.Clear(); forgetPassing = Time.time + 2f; }

        float r = bladeRadius + 0.8f;
        int n = Physics.OverlapBoxNonAlloc(transform.position, new Vector3(r, reach + 0.8f, r), near,
                                           transform.rotation, CombatLayers.ResourceMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Collider c = near[i];
            if (c == null || passing.Contains(c)) continue;
            HarvestableResource res = c.GetComponentInParent<HarvestableResource>();
            if (res is not TreeNode && res is not StumpNode) continue;
            Physics.IgnoreCollision(blade, c, true);
            passing.Add(c);
        }
    }

    /// <summary>
    /// A tree leans away as it is cut (by this saw or an axe earlier), which takes
    /// the trunk out of the blade while the stump still holds the car back. So a
    /// tree also counts as reached when the blade is where its trunk would be
    /// standing upright, as thick as its stump: a wide stump stops the car before
    /// the blade gets to the thinner trunk above it.
    /// </summary>
    private TreeNode LeaningTree(out Vector3 at)
    {
        at = default;
        Vector3 blade = transform.position;
        int n = Physics.OverlapCapsuleNonAlloc(blade, blade + Vector3.down * 3.5f, bladeRadius, found,
                                               CombatLayers.ResourceMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            HarvestableResource res = found[i].GetComponentInParent<HarvestableResource>();
            if (res == null || res is RockNode || res.transform.parent == null) continue;
            TreeNode tree = res.transform.parent.GetComponentInChildren<TreeNode>();
            if (tree == null || tree.IsDestroying) continue;

            StumpNode stump = tree.transform.parent.GetComponentInChildren<StumpNode>();
            Collider wide = stump != null ? stump.GetComponent<Collider>() : null;
            float thick = wide != null ? Mathf.Clamp(Mathf.Max(wide.bounds.extents.x, wide.bounds.extents.z), 0.2f, 1.2f) : 0.3f;

            Vector3 foot = tree.transform.position;
            at = new Vector3(foot.x, Mathf.Clamp(blade.y, foot.y, foot.y + 5f), foot.z);
            Vector3 p = transform.InverseTransformPoint(at);
            if (new Vector2(p.x, p.z).magnitude <= bladeRadius + thick && Mathf.Abs(p.y) <= reach + thick) return tree;
        }
        return null;
    }

    private void Cut(RaidBot bot, Vector3 point, float spin)
    {
        bot.ServerSnag();      // the teeth hold on: without this a running bot slides past with half its health left
        bot.ServerDamage(botDamagePerSecond * spin * Tick, point, Vector3.zero, false);
    }

    /// <summary>The box query is square; this keeps only what is really inside the round blade.</summary>
    private bool Touches(Collider c, out Vector3 point)
    {
        point = c.ClosestPoint(transform.position);
        Vector3 p = transform.InverseTransformPoint(point);
        return p.x * p.x + p.z * p.z <= bladeRadius * bladeRadius && Mathf.Abs(p.y) <= reach + 0.05f;
    }
}
