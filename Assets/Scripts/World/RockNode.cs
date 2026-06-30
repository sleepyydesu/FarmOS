// Scripts/World/RockNode.cs
// A world rock that visually shrinks on each hit and crumbles on destruction.
// Assign a ResourceDefinition with dropItem = Stone, hitsToDestroy = 5.
using System.Collections;
using UnityEngine;

public class RockNode : HarvestableResource
{
    [Header("Rock Settings")]
    [Tooltip("Seconds the crumble animation takes.")]
    public float crumbleDuration = 0.4f;

    private Vector3 originalScale;

    void Awake()
    {
        originalScale = transform.localScale;
    }

    // Shrink slightly after each hit to hint at damage
    protected override void OnStageChanged(int hits, int total)
    {
        float remaining = 1f - (float)hits / total;           // 1 → 0 as hits accumulate
        float scaleFactor = Mathf.Lerp(0.6f, 1f, remaining); // never go below 60% while alive
        transform.localScale = originalScale * scaleFactor;
    }

    // On the killing hit: scale to zero then destroy
    protected override void OnDestroyResource()
    {
        StartCoroutine(CrumbleAnimation());
    }

    // ── Animation ─────────────────────────────────────────────────────────────

    private IEnumerator CrumbleAnimation()
    {
        Vector3 startScale = transform.localScale;
        float elapsed = 0f;

        while (elapsed < crumbleDuration)
        {
            float t = elapsed / crumbleDuration;
            transform.localScale = Vector3.Lerp(startScale, Vector3.zero, t);
            elapsed += Time.deltaTime;
            yield return null;
        }

        transform.localScale = Vector3.zero;

        // Shatter into stone chunks, then drop items.
        NatureFX.Burst(transform.position + Vector3.up * 0.5f,
                       new Color(0.42f, 0.41f, 0.40f), count: 9, size: 0.3f, force: 4f);
        FinishDestroy();
    }

    protected override void OnDrawGizmosSelected()
    {
        base.OnDrawGizmosSelected();
        Gizmos.color = new Color(0.6f, 0.6f, 0.6f, 0.5f);
        Gizmos.DrawWireCube(transform.position, originalScale == Vector3.zero
            ? Vector3.one * 1.5f
            : originalScale);
    }
}
