// Scripts/World/HarvestableResource.cs
// Base class for manually harvestable world resources (trees, rocks).
// Subclasses override OnStageChanged() and OnDestroyed() for visual effects.
using System.Collections;
using UnityEngine;

public abstract class HarvestableResource : MonoBehaviour
{
    [Header("Resource")]
    public ResourceDefinition definition;

    // ── State ─────────────────────────────────────────────────────────────────
    protected int hitsTaken = 0;
    protected bool isDestroying = false;
    private PlayerInventory dropsTo;
    private Coroutine shake;
    private Vector3 shakeOrigin;

    // ── Public API ────────────────────────────────────────────────────────────

    /// <summary>True from the last hit until the object is gone (falling, crumbling).</summary>
    public bool IsDestroying => isDestroying;

    /// <summary>Hit points it takes to bring this down: a fist is 1, an axe its chopPower, a saw far more.</summary>
    public virtual int HitsNeeded => definition != null ? Mathf.Max(1, definition.hitsToDestroy) : 1;

    /// <summary>
    /// Damage the resource on THIS machine. Players go through
    /// CombatManager.RequestHarvest, which runs this on the server and then on
    /// every client; call it directly only from there.
    /// </summary>
    /// <param name="power">How many hits this one counts as (an axe swing is worth more than a fist).</param>
    /// <param name="toolTier">Axe tier doing the hitting, see ItemDefinition.axeTier.</param>
    /// <param name="dropTo">Whose inventory gets the drops. Null = the host's.</param>
    public void Hit(int power, int toolTier, PlayerInventory dropTo = null)
    {
        if (isDestroying || definition == null) return;

        if (!CanHitWith(toolTier))
        {
            OnHitRejected();
            return;
        }

        dropsTo = dropTo;
        hitsTaken = Mathf.Min(hitsTaken + Mathf.Max(1, power), HitsNeeded);
        if (shake != null) { StopCoroutine(shake); transform.localPosition = shakeOrigin; }
        shake = StartCoroutine(HitShake());

        if (hitsTaken >= HitsNeeded)
        {
            isDestroying = true;
            OnDestroyResource();
        }
        else
        {
            OnStageChanged(hitsTaken, HitsNeeded);
        }
    }

    /// <summary>
    /// Damage taken so far.
    ///
    /// Exposed for the save system: a half-chopped tree is worth two varints in
    /// a world file, and losing that on every load would make chopping anything
    /// big feel pointless across sessions.
    /// </summary>
    public int HitsTaken => hitsTaken;

    /// <summary>
    /// Reapplies saved damage without dropping anything or running the hit
    /// animation. Goes through OnStageChanged so the visual damage state matches
    /// the number — a tree restored to 4 of 6 hits should already be leaning.
    /// </summary>
    public void RestoreHits(int hits)
    {
        if (definition == null) return;

        hitsTaken = Mathf.Clamp(hits, 0, HitsNeeded - 1);
        if (hitsTaken > 0) OnStageChanged(hitsTaken, HitsNeeded);
    }

    /// <summary>Normalized hit progress 0→1.</summary>
    public float HitProgress => definition != null
        ? Mathf.Clamp01((float)hitsTaken / HitsNeeded)
        : 0f;

    // ── Overridables ──────────────────────────────────────────────────────────

    /// <summary>Called after each non-lethal hit. Apply visual damage indicators.</summary>
    protected virtual void OnStageChanged(int hits, int total) { }

    /// <summary>Called when hits reach the destroy threshold. Run destruction animation then call FinishDestroy().</summary>
    protected abstract void OnDestroyResource();

    /// <summary>
    /// Gate for whether a hit is allowed to register at all (e.g. requiring a
    /// minimum tool tier). Checked before anything else in Hit(). Defaults to
    /// always allowed — override to add a requirement.
    /// </summary>
    public virtual bool CanHitWith(int toolTier) => true;

    /// <summary>Feedback for a hit that can't count, without hitting.</summary>
    public void RejectHit() => OnHitRejected();

    /// <summary>Called instead of registering a hit when CanHitWith() returns false. Override for feedback.</summary>
    protected virtual void OnHitRejected() { }

    // ── Shared helpers ────────────────────────────────────────────────────────

    protected void FinishDestroy()
    {
        // Recorded BEFORE the object goes: the save's whole trick is storing
        // "the 412th thing the generator spawned is gone", and once this
        // GameObject is destroyed there is nothing left in the scene that knows
        // which of the seed's 700 trees this was.
        WorldDeltas.MarkHarvested(gameObject);

        SpawnDrops();
        Destroy(gameObject);
    }

    void SpawnDrops()
    {
        if (definition?.dropItem == null) return;

        int count = Random.Range(definition.dropMinCount, definition.dropMaxCount + 1);

        // Only the server hands out items; a guest's copy just disappears.
        if (FishNet.InstanceFinder.IsClientOnlyStarted) return;

        // Whoever chopped it, or the host if nobody in particular did.
        PlayerInventory receiver = dropsTo != null ? dropsTo : PlayerInventory.LocalInstance;
        if (receiver != null)
        {
            receiver.ServerAdd(definition.dropItem, count);
            return;
        }

        // Fallback: toss physics props on the ground
        for (int i = 0; i < count; i++)
        {
            GameObject prop = definition.dropItem.heldPrefab ?? definition.dropItem.blockPrefab;
            if (prop == null) break;

            Vector3 spawnPos = transform.position + Vector3.up * 0.5f
                               + Random.insideUnitSphere * 0.4f;
            GameObject drop = Instantiate(prop, spawnPos, Random.rotation);

            Rigidbody rb = drop.GetComponent<Rigidbody>();
            if (rb == null) rb = drop.AddComponent<Rigidbody>();
            rb.AddForce(
                (Vector3.up + Random.insideUnitSphere * 0.5f).normalized * 3f,
                ForceMode.VelocityChange);

            Destroy(drop, 60f);
        }
    }

    // Brief position shake on hit — runs as a coroutine so it doesn't block
    private IEnumerator HitShake()
    {
        // Remembered outside the coroutine: rapid hits (a sawblade) restart the
        // shake mid-wobble, and starting from the wobble would walk the tree away.
        Vector3 origin = shakeOrigin = transform.localPosition;
        float elapsed = 0f;
        const float duration = 0.18f;
        const float magnitude = 0.06f;

        while (elapsed < duration)
        {
            transform.localPosition = origin + Random.insideUnitSphere * magnitude;
            elapsed += Time.deltaTime;
            yield return null;
        }

        transform.localPosition = origin;
        shake = null;
    }

    // ── Gizmos ────────────────────────────────────────────────────────────────
    protected virtual void OnDrawGizmosSelected()
    {
        if (definition == null) return;
        Gizmos.color = definition.gizmoColor;
        Gizmos.DrawWireSphere(transform.position, 1f);
    }
}
