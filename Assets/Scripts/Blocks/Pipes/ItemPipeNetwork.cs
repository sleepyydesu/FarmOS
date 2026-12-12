// Scripts/Blocks/Pipes/ItemPipeNetwork.cs
//
// Moves items between the access chests and vault ports on one run of item pipe.
//
// THE FLOW RULE IS NOT THE FLUID ONE, on purpose.
//
// Fluid endpoints on Auto LEVEL, because that is what liquid in a pipe does and
// "both tanks end up half full" is a sane outcome. Items have no such intuition:
// spreading forty planks evenly across six chests is not what anybody wanted,
// and worse, two Auto chests would shuffle stacks back and forth forever trying
// to agree on a balance that means nothing.
//
// So an item endpoint only SENDS when it is explicitly set to Push. Auto means
// "accept, but don't send" — a sink. You mark the chest you are emptying, and
// everything else quietly receives. Predictable, and it never loops.
using System.Collections.Generic;
using UnityEngine;

public class ItemPipeNetwork : PipeNetwork
{
    private readonly List<IItemPipeEndpoint> endpoints = new();

    /// <summary>Items still owed from the last partial tick. Pipes are slow, ticks are short.</summary>
    private float carry;

    /// <summary>
    /// True when at least one endpoint on this run is set to Push.
    ///
    /// Computed from block state every peer already has, so CLIENTS can answer
    /// it too — which is what lets the pipes show themselves as running without
    /// the transfers (server-only) having to be replicated just to drive a
    /// visual. See ItemPipeBlock's motes.
    /// </summary>
    public bool HasSender { get; private set; }

    public override void CollectEndpoints()
    {
        GatherNeighbours(endpoints);
        RefreshHasSender();
    }

    /// <summary>
    /// Re-asks whether anything is pushing. Cheap — a run has a handful of
    /// endpoints — and called on the shared tick so flipping a chest to Push
    /// starts the pipes moving without anyone having to replace a block.
    /// </summary>
    public void RefreshHasSender()
    {
        bool sender = false;
        bool taker = false;

        foreach (var e in endpoints)
        {
            if (e == null) continue;
            if (e.ItemCanGive) sender = true;
            if (e.ItemCanTake) taker = true;
        }

        // A sender with nowhere to send is not flowing either.
        HasSender = sender && taker && endpoints.Count >= 2;
    }

    public override void ServerTick(float dt)
    {
        RefreshHasSender();
        if (endpoints.Count < 2) return;

        // At 8 items/sec and a 50 Hz tick a pipe owes 0.16 of an item per step,
        // which truncates to zero and the network moves nothing forever. Carry
        // the fraction instead.
        carry += Throughput * dt;
        int budget = Mathf.FloorToInt(carry);
        if (budget <= 0) return;
        carry -= budget;

        for (int i = 0; i < endpoints.Count && budget > 0; i++)
        {
            IItemPipeEndpoint from = endpoints[i];
            if (from == null || !from.ItemCanGive) continue;

            IItemContainer src = from.ItemEndpoint;
            if (src == null || src.UsedSlots() == 0) continue;

            for (int j = 0; j < endpoints.Count && budget > 0; j++)
            {
                if (i == j) continue;

                IItemPipeEndpoint to = endpoints[j];
                if (to == null || !to.ItemCanTake) continue;

                IItemContainer dst = to.ItemEndpoint;
                if (dst == null || dst == src) continue;

                int allowance = Mathf.Max(1, Mathf.FloorToInt(
                    Mathf.Min(from.ItemThroughput, to.ItemThroughput) * dt + carry));
                allowance = Mathf.Min(allowance, budget);

                ItemDefinition first = FirstItem(src);
                int moved = ItemContainerExtensions.Transfer(src, dst, allowance);
                budget -= moved;

                if (moved > 0)
                {
                    NotifyViewers(from); NotifyViewers(to);
                    ItemPipeTraffic.ServerReport(this, from as BaseBlock, to as BaseBlock, first);
                }
            }
        }
    }

    /// <summary>
    /// Push the new contents to anyone with that container open. A window that
    /// silently goes stale the moment a machine touches the chest is worse than
    /// no window — you would be looking at items that are no longer there.
    /// </summary>
    /// <summary>What Transfer will move first (it walks the slots in order).</summary>
    private static ItemDefinition FirstItem(IItemContainer c)
    {
        for (int i = 0; i < c.SlotCount; i++)
        {
            ItemStack s = c.GetSlot(i);
            if (s != null && s.item != null && s.amount > 0) return s.item;
        }
        return null;
    }

    private static void NotifyViewers(IItemPipeEndpoint endpoint)
    {
        if (endpoint is not Component comp) return;

        var nob = comp.GetComponent<FishNet.Object.NetworkObject>();
        if (nob != null) StorageManager.Instance?.ServerNotifyChanged(nob);
    }
}
