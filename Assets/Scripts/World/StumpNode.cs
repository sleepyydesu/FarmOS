// Scripts/World/StumpNode.cs
// The rooted base left behind once a tree's TreeNode (trunk) has fallen. Unlike
// the trunk — choppable with fists or any tool — the stump requires a proper
// axe (ItemDefinition.axeTier >= requiredAxeTier) to damage at all. Breaking it
// clears the stump and drops a bit more wood.
// Assign a ResourceDefinition with dropItem = Wood.
using UnityEngine;

public class StumpNode : HarvestableResource
{
    [Header("Stump Settings")]
    [Tooltip("Minimum ItemDefinition.axeTier the player's selected item must have to damage this stump. " +
             "1 = Wood Axe (or better).")]
    [Min(0)] public int requiredAxeTier = 1;

    protected override bool CanHit()
    {
        var item = PlayerInventory.LocalInstance != null ? PlayerInventory.LocalInstance.SelectedItem : null;
        int tier = item != null ? item.axeTier : 0;
        return tier >= requiredAxeTier;
    }

    protected override void OnHitRejected()
    {
        Debug.Log("[Stump] Need at least a Wood Axe to break this stump.");
    }

    protected override void OnDestroyResource()
    {
        NatureFX.Burst(transform.position + Vector3.up * 0.3f,
                       new Color(0.40f, 0.28f, 0.17f), count: 8, size: 0.3f, force: 3f);
        FinishDestroy();
    }

    protected override void OnDrawGizmosSelected()
    {
        base.OnDrawGizmosSelected();
        Gizmos.color = new Color(0.5f, 0.35f, 0.2f, 0.5f);
        Gizmos.DrawWireCube(transform.position, new Vector3(1f, 0.5f, 1f));
    }
}
