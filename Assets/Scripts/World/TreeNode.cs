// Scripts/World/TreeNode.cs
// The choppable trunk of a tree (branches + leaves are parented under it in the
// source model). Tilts progressively on each hit — fists or any tool works — and
// on the felling hit falls away from the stump (which is a separate sibling
// StumpNode left standing). Once down, it sheds its leaves, lingers for a bit,
// then disappears and drops wood.
// Assign a ResourceDefinition with dropItem = Wood.
using System.Collections;
using System.Linq;
using UnityEngine;

public class TreeNode : HarvestableResource
{
    [Header("Tree Settings")]
    [Tooltip("How far the trunk leans (degrees) just before the felling hit.")]
    public float maxLean = 22f;

    [Tooltip("Seconds the felling fall animation takes.")]
    public float fallDuration = 0.6f;

    [Tooltip("Seconds the fallen trunk lingers on the ground (leaves already shed) before it disappears and drops wood.")]
    public float decayDelay = 8f;

    [Tooltip("Renderers hidden when the leaves shed after falling. Leave empty to auto-find " +
             "any child renderer whose object name contains \"leaf\" or \"leaves\" (matches the " +
             "*_leaves mesh from the tree FBX).")]
    public Renderer[] leafRenderers;

    // accumulated tilt expressed as a world-space axis + total angle
    private Vector3 tiltAxis;
    private float   totalTilt = 0f;

    void Awake()
    {
        // pick a random tilt direction once — stays consistent across hits
        tiltAxis = new Vector3(Random.Range(-1f, 1f), 0f, Random.Range(-1f, 1f)).normalized;

        if (leafRenderers == null || leafRenderers.Length == 0)
        {
            leafRenderers = GetComponentsInChildren<Renderer>(true)
                .Where(r => r.name.ToLowerInvariant().Contains("leaf"))
                .ToArray();
        }
    }

    // After each non-lethal hit, tilt the trunk a little more
    protected override void OnStageChanged(int hits, int total)
    {
        totalTilt = maxLean * hits / Mathf.Max(1, total);   // from the share, so a tougher tree doesn't lie down early
        ApplyTilt(totalTilt);
    }

    // On the felling hit: fall away from the stump, shed leaves, then decay into drops.
    protected override void OnDestroyResource()
    {
        StartCoroutine(FallAndDecay());
    }

    // ── Visuals ───────────────────────────────────────────────────────────────

    private void ApplyTilt(float degrees)
    {
        // The trunk's local origin sits at the cut line (stump top), so rotating
        // around it here swings the whole trunk+branches+leaves group away from
        // the stump, which stays put as a separate, untouched sibling object.
        transform.rotation = Quaternion.AngleAxis(degrees, tiltAxis);
    }

    private IEnumerator FallAndDecay()
    {
        // ── Fall ─────────────────────────────────────────────────────────────
        float startAngle = totalTilt;
        float endAngle   = 90f;          // flat on the ground
        float elapsed    = 0f;

        while (elapsed < fallDuration)
        {
            float t = elapsed / fallDuration;
            // ease-in so the fall accelerates like gravity
            float eased = t * t;
            ApplyTilt(Mathf.Lerp(startAngle, endAngle, eased));
            elapsed += Time.deltaTime;
            yield return null;
        }
        ApplyTilt(endAngle);

        // ── Shed leaves ──────────────────────────────────────────────────────
        NatureFX.Burst(transform.position + Vector3.up * 0.6f,
                       new Color(0.30f, 0.55f, 0.20f), count: 16, size: 0.25f, force: 3f);
        foreach (var r in leafRenderers)
            if (r != null) r.enabled = false;

        // ── Linger on the ground, bare trunk + branches only ────────────────
        yield return new WaitForSeconds(decayDelay);

        // ── Decay into drops ─────────────────────────────────────────────────
        NatureFX.Burst(transform.position + Vector3.up * 0.4f,
                       new Color(0.36f, 0.25f, 0.16f), count: 14, size: 0.7f, force: 5f);
        FinishDestroy();
    }

    protected override void OnDrawGizmosSelected()
    {
        base.OnDrawGizmosSelected();
        // Draw a line showing current tilt direction
        Gizmos.color = Color.yellow;
        Gizmos.DrawLine(transform.position,
                        transform.position + transform.up * 4f);
    }
}
