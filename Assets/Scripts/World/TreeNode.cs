// Scripts/World/TreeNode.cs
// A world tree that tilts progressively on each hit and falls on destruction.
// Assign a ResourceDefinition with dropItem = Wood, hitsToDestroy = 3 (or more).
using System.Collections;
using UnityEngine;

public class TreeNode : HarvestableResource
{
    [Header("Tree Settings")]
    [Tooltip("Degrees the tree tilts per hit.")]
    public float tiltPerHit = 12f;

    [Tooltip("Seconds the fall animation takes.")]
    public float fallDuration = 0.6f;

    // accumulated tilt expressed as a world-space axis + total angle
    private Vector3 tiltAxis;
    private float   totalTilt = 0f;

    void Awake()
    {
        // pick a random tilt direction once — stays consistent across hits
        tiltAxis = new Vector3(Random.Range(-1f, 1f), 0f, Random.Range(-1f, 1f)).normalized;
    }

    // After each non-lethal hit, tilt the trunk a little more
    protected override void OnStageChanged(int hits, int total)
    {
        totalTilt += tiltPerHit;
        ApplyTilt(totalTilt);
    }

    // On the killing hit: fall fully (90°) then destroy
    protected override void OnDestroyResource()
    {
        StartCoroutine(FallAnimation());
    }

    // ── Visuals ───────────────────────────────────────────────────────────────

    private void ApplyTilt(float degrees)
    {
        // Keep the tree grounded at its origin while tilting around tiltAxis
        transform.rotation = Quaternion.AngleAxis(degrees, tiltAxis);
    }

    private IEnumerator FallAnimation()
    {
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

        // Explode into wood chunks where the trunk hits the ground, then drop items.
        NatureFX.Burst(transform.position + transform.up * 4f,
                       new Color(0.36f, 0.25f, 0.16f), count: 18, size: 0.8f, force: 7f);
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
