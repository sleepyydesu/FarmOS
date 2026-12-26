// Scripts/Blocks/BlockHealth.cs
//
// Server-authoritative durability — probability + time-decay model:
//   • damage >= maxDurability  → instant break (one-shot rule).
//   • damage < maxDurability   → accumulates stress; break chance = stress / maxDurability.
//   • No hit for StressDecayTime seconds → stress resets (zero ongoing memory cost).
//
// All damage logic is guarded by IsServerInitialized so clients never break
// blocks locally. The server despawns the NetworkObject, which replicates to
// all clients automatically.
using System.Collections;
using FishNet;
using FishNet.Object;
using UnityEngine;

[RequireComponent(typeof(BaseBlock))]
public class BlockHealth : NetworkBehaviour
{
    private const float StressDecayTime = 4f;

    public int  MaxDurability    { get; private set; }
    public bool IsIndestructible => MaxDurability <= 0;

    private float     accumulatedDamage;
    private Coroutine decayRoutine;
    private BaseBlock block;

    private void Awake() => block = GetComponent<BaseBlock>();

    // ── Setup ─────────────────────────────────────────────────────────────────
    public void Initialise()
    {
        if (block?.definition == null) return;
        MaxDurability     = block.definition.blockDurability;
        accumulatedDamage = 0f;
    }

    // ── Public API ────────────────────────────────────────────────────────────
    /// <summary>
    /// Apply damage. Server only — clients call this via an RPC on the attacker.
    /// </summary>
    /// <param name="dropItem">False = the block is destroyed outright (raids) instead of dropping as a prop.</param>
    public void TakeDamage(float damage, bool dropItem = true)
    {
        // Guard: only the server runs damage resolution. Asked of FishNet directly,
        // not through IsServerInitialized: BlockPlacer adds this component at
        // runtime, so FishNet never registers it on the NetworkObject and every
        // NetworkBehaviour property on it throws.
        if (!InstanceFinder.IsServerStarted) return;
        if (IsIndestructible || damage <= 0f) return;

        if (damage >= MaxDurability) { BreakBlock(dropItem); return; }

        accumulatedDamage += damage;

        float breakChance = Mathf.Clamp01(accumulatedDamage / MaxDurability);
        if (Random.value < breakChance) { BreakBlock(dropItem); return; }

        if (decayRoutine != null) StopCoroutine(decayRoutine);
        decayRoutine = StartCoroutine(DecayAfterDelay());
    }

    // ── Internal ──────────────────────────────────────────────────────────────
    private IEnumerator DecayAfterDelay()
    {
        yield return new WaitForSeconds(StressDecayTime);
        accumulatedDamage = 0f;
        decayRoutine = null;
    }

    private void BreakBlock(bool dropItem)
    {
        if (decayRoutine != null) { StopCoroutine(decayRoutine); decayRoutine = null; }

        if (dropItem) DropItem();

        // Despawn via server → replicates removal to all clients
        if (BlockPlacer.Instance != null)
            BlockPlacer.Instance.RemoveBlock(block);
        else if (TryGetComponent<NetworkObject>(out var netObj))
            InstanceFinder.ServerManager.Despawn(netObj);
        else
        {
            block.OnRemoved();
            Destroy(gameObject);
        }
    }

    private void DropItem()
    {
        if (block?.definition == null) return;
        // The block's definition IS the ItemDefinition — drop it directly
        SpawnDrop(block.definition);
    }

    private void SpawnDrop(ItemDefinition item)
    {
        GameObject prop = item.heldPrefab != null ? item.heldPrefab : item.blockPrefab;
        if (prop == null) return;

        // A tower topples over: it starts leaning far enough not to right itself.
        Vector3 hinge = Quaternion.Euler(0f, Random.value * 360f, 0f) * Vector3.right;
        Quaternion rotation = block.CellsAbove > 0 ? Quaternion.AngleAxis(25f, hinge) * transform.rotation : Random.rotation;
        GameObject drop = Instantiate(prop, transform.position + Vector3.up * 0.4f, rotation);
        if (!drop.TryGetComponent<Rigidbody>(out var rb)) rb = drop.AddComponent<Rigidbody>();
        rb.AddForce(Vector3.up * 2f + Random.insideUnitSphere, ForceMode.VelocityChange);

        // Spawn so all clients see the dropped prop
        if (drop.TryGetComponent<NetworkObject>(out var netObj))
            InstanceFinder.ServerManager.Spawn(netObj);

        Destroy(drop, 30f);
    }
}
