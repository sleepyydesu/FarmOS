// Scripts/Building/CreationRoot.cs
//
// One hierarchy node per CREATION.
//
// A creation is not one rigidbody — it is a root construct plus every construct
// jointed to it through a bearing or suspension. Those all have to be separate
// Rigidbodies (that is what makes a bearing turn), so before this they sat at
// the scene root as unrelated siblings: a vehicle with three bearings was four
// top-level objects with nothing tying them together.
//
// This groups them under a single container so a creation reads as one thing in
// the hierarchy and can be walked in one place — which is what saving and
// loading a contraption will need.
//
// WHY A CONTAINER AND NOT ACTUAL NESTING
// ──────────────────────────────────────
// Parenting a Rigidbody under another Rigidbody looks like the obvious answer
// and is a trap. Unity simulates them independently, but the child's transform
// is still expressed relative to the parent — so when the parent body moves,
// Unity drags the child along, PhysX writes the child's real pose back on the
// next step, and Physics.SyncTransforms pushes the dragged pose in between.
// The result is the two fighting every frame: exactly the bearing/wheel shaking
// the construct rework removed.
//
// So the container carries NO Rigidbody and NEVER MOVES. It stays at the origin
// with identity rotation and unit scale, which means:
//   • reparenting into it cannot change any member's world pose,
//   • local space == world space for every member, so the networked transforms
//     keep meaning exactly what they meant when they sat at the scene root.
// It is pure organisation, with no effect on physics or replication.
using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
public class CreationRoot : MonoBehaviour
{
    private readonly List<Construct> members = new();

    /// <summary>Constructs currently grouped under this creation.</summary>
    public IReadOnlyList<Construct> Members => members;

    /// <summary>Live list of every creation container.</summary>
    public static readonly List<CreationRoot> All = new();

    private void OnEnable()  { if (!All.Contains(this)) All.Add(this); }
    private void OnDisable() { All.Remove(this); }

    private void Awake() => Pin();

    /// <summary>
    /// Holds the container at the origin. If it ever drifted, every member's
    /// world pose would shift with it — so this is an invariant, not a tidy-up.
    /// </summary>
    private void Pin()
    {
        transform.SetParent(null);
        transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        transform.localScale = Vector3.one;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Membership
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// The container for the assembly <paramref name="root"/> belongs to,
    /// creating one if this is the assembly's first joint.
    /// </summary>
    public static CreationRoot EnsureFor(Construct root)
    {
        if (root == null) return null;

        if (root.creation != null) return root.creation;

        var go = new GameObject("Creation");
        CreationRoot creation = go.AddComponent<CreationRoot>();
        creation.Add(root);
        return creation;
    }

    /// <summary>Puts a construct in this creation, preserving its world pose.</summary>
    public void Add(Construct c)
    {
        if (c == null || members.Contains(c)) return;

        if (c.creation != null && c.creation != this) c.creation.Remove(c);

        members.Add(c);
        c.creation = this;

        // worldPositionStays: the container is pinned at the origin, so this is
        // a no-op numerically — but being explicit means a future change to the
        // container's transform cannot silently teleport a creation.
        c.transform.SetParent(transform, true);

        Rename();
    }

    public void Remove(Construct c)
    {
        if (c == null || !members.Remove(c)) return;

        if (c.creation == this) c.creation = null;
        if (c != null && c.transform.parent == transform) c.transform.SetParent(null, true);

        if (members.Count == 0)
        {
            Dissolve();
            return;
        }

        Rename();
    }

    /// <summary>Drops destroyed members and dissolves the container when empty.</summary>
    public void Prune()
    {
        for (int i = members.Count - 1; i >= 0; i--)
            if (members[i] == null) members.RemoveAt(i);

        if (members.Count == 0) { Dissolve(); return; }

        Rename();
    }

    /// <summary>
    /// Detaches anything still parented here before the container goes. The
    /// members are spawned NetworkObjects — destroying the container with them
    /// inside would take them down outside FishNet's despawn path.
    /// </summary>
    private void Dissolve()
    {
        for (int i = transform.childCount - 1; i >= 0; i--)
            transform.GetChild(i).SetParent(null, true);

        Destroy(gameObject);
    }

    private void Rename() =>
        gameObject.name = members.Count > 1
            ? $"Creation ({members.Count} bodies)"
            : "Creation";

    // ══════════════════════════════════════════════════════════════════════════
    //  Assembly walking
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Walks up through bearings/suspensions to the construct everything hangs
    /// off. The guard is there because a malformed joint graph must not hang the
    /// server.
    /// </summary>
    public static Construct RootConstructOf(Construct c)
    {
        int guard = 0;

        while (c != null && c.ParentMount != null && guard++ < 64)
        {
            Construct up = c.ParentMount.construct;
            if (up == null || up == c) break;
            c = up;
        }

        return c;
    }

    /// <summary>
    /// Groups a construct and its new jointed child into one creation. Called
    /// when a mount takes ownership of a child construct.
    /// </summary>
    public static void Join(Construct host, Construct child)
    {
        if (host == null || child == null) return;

        // Hierarchy grouping is organisation, not game state: it exists so the
        // server (and whatever eventually saves a contraption) sees a creation
        // as one thing. Clients receive the bodies and their joints' effects
        // either way, and reparenting a spawned NetworkObject under a plain
        // GameObject on a client would only confuse FishNet's own nesting.
        if (!FishNet.InstanceFinder.IsServerStarted) return;

        Construct root = RootConstructOf(host);
        CreationRoot creation = EnsureFor(root);
        if (creation == null) return;

        creation.Add(host);
        creation.Add(child);
    }
}
