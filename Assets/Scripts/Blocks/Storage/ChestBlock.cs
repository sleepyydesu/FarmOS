// Scripts/Blocks/Storage/ChestBlock.cs
//
// The small, honest container: a fixed number of slots, opened by walking up to
// it and pressing F. It is NOT a pipe endpoint — ChestAccessBlock is the variant
// that machines can reach, and keeping them separate is what makes "wire this
// one into the network" a decision.
//
// A VehiclePart rather than a plain BaseBlock, for the same reason the tank is:
// it keeps its own collider, so a raycast lands on THIS chest rather than on the
// construct's merged collision box.
//
// ── DOUBLE CHESTS ─────────────────────────────────────────────────────────────
//
// Two chests placed side by side become one 2x1x1 container, Minecraft style —
// but only when they face the same way and sit beside each other relative to
// that facing (left/right of the front, never behind or in front). Two chests
// back to back, or turned different ways, stay two chests.
//
// This is deliberately NOT built on MultiblockBlock the way the vault is. That
// system grows a box on every axis up to MaxExtent, so a cap of 2 would give you
// a 2x2x2 of eight chests — which is a vault, and we already have one. A chest
// pairs with exactly one neighbour, on X or Z only, and that rule is small
// enough to state directly.
//
// Pairing is a pure function of the construct's cell map, like the multiblock
// partition: every peer computes the same pairs from data they already have, so
// nothing about it is networked. The CONTENTS still only live on the server.
using System;
using System.Collections.Generic;
using UnityEngine;

public class ChestBlock : VehiclePart, IItemContainer
{
    [Header("Chest")]
    [Min(1)] public int slotCount = 18;

    [Tooltip("Chests placed side by side merge into one 2x1x1 container.")]
    public bool allowPairing = true;

    [NonSerialized] protected ItemStack[] slots;

    /// <summary>The chest this one is paired with, or null when it stands alone.</summary>
    [NonSerialized] public ChestBlock partner;

    public int SlotCount => slots != null ? slots.Length : Mathf.Max(1, slotCount);
    public event Action Changed;

    /// <summary>Name shown at the top of the container window.</summary>
    public virtual string ContainerName => "Chest";

    /// <summary>What the window actually says, once pairing is taken into account.</summary>
    public string DisplayName => IsPaired ? $"Large {ContainerName}" : ContainerName;

    public bool IsPaired => partner != null;

    /// <summary>
    /// The deterministic half of a pair — lower cell wins, by (y, x, z), the same
    /// ordering Multiblock uses to pick a controller. Both peers have to agree on
    /// which chest owns the combined view or they index its slots differently.
    /// </summary>
    public bool IsPrimary => !IsPaired || Before(cell, partner.cell);

    public ChestBlock Primary => IsPrimary ? this : partner;

    /// <summary>
    /// What the UI and the pipes should read: this chest, or the pair it is half
    /// of. Everything outside this file goes through here and never touches the
    /// two halves individually.
    /// </summary>
    public IItemContainer Container =>
        IsPaired ? (IItemContainer)PairContainer.For(Primary) : this;

    protected virtual void Awake() => EnsureSlots();

    protected void EnsureSlots()
    {
        if (slots != null && slots.Length == Mathf.Max(1, slotCount)) return;

        var old = slots;
        slots = new ItemStack[Mathf.Max(1, slotCount)];

        // Resizing in the inspector mid-play should not silently eat what is
        // already in the chest.
        if (old != null)
            for (int i = 0; i < old.Length && i < slots.Length; i++)
                slots[i] = old[i];
    }

    // ── IItemContainer (this chest's own slots) ───────────────────────────────

    public ItemStack GetSlot(int index)
    {
        EnsureSlots();
        return index >= 0 && index < slots.Length ? slots[index] : null;
    }

    public void SetSlot(int index, ItemStack stack)
    {
        EnsureSlots();
        if (index < 0 || index >= slots.Length) return;

        slots[index] = (stack == null || stack.item == null || stack.amount <= 0) ? null : stack;
        RaiseChanged();
    }

    /// <summary>Adds what it can and returns the LEFTOVER — never assume it all fit.</summary>
    public int Add(ItemDefinition item, int amount)
    {
        if (item == null || amount <= 0) return amount;
        EnsureSlots();

        int remaining = amount;

        // Top up partial stacks first, so a chest fills densely instead of
        // opening a new slot for every delivery.
        for (int i = 0; i < slots.Length && remaining > 0; i++)
        {
            ItemStack s = slots[i];
            if (s == null || s.item != item || s.amount >= item.MaxStack) continue;

            int moved = Mathf.Min(item.MaxStack - s.amount, remaining);
            s.amount += moved;
            remaining -= moved;
        }

        for (int i = 0; i < slots.Length && remaining > 0; i++)
        {
            if (slots[i] != null) continue;
            int moved = Mathf.Min(item.MaxStack, remaining);
            slots[i] = new ItemStack(item, moved);
            remaining -= moved;
        }

        if (remaining != amount) RaiseChanged();
        return remaining;
    }

    protected void RaiseChanged()
    {
        Changed?.Invoke();
        if (partner != null) partner.Changed?.Invoke();
    }

    // Chests take no Connector wiring — they are reached by hand or by pipe.
    public override bool HasConnectionPoint => false;
    public override bool CanConnectTo(VehiclePart other) => false;

    // ══════════════════════════════════════════════════════════════════════════
    //  Pairing
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>Sideways only. A chest stacked on a chest is two chests.</summary>
    private static readonly Vector3Int[] PairDirs =
    {
        new(1, 0, 0), new(-1, 0, 0), new(0, 0, 1), new(0, 0, -1),
    };

    public override void OnPlaced()
    {
        base.OnPlaced();
        RefreshPairing();

        // A chest appearing next to a run of item pipe changes what that run
        // talks to, and the pipes have no way to notice on their own.
        PipeResolver.MarkEndpointsDirty(construct);
    }

    public override void OnRemoved()
    {
        ChestBlock hadPartner = partner;

        Unpair();
        // The neighbour may now be free to pair with someone else.
        if (hadPartner != null) hadPartner.RefreshPairing();

        PipeResolver.MarkEndpointsDirty(construct);
        base.OnRemoved();

        RefreshNeighbourPairing();
    }

    /// <summary>
    /// Works out who this chest is paired with, and tells the other half.
    ///
    /// A pair only forms when the choice is MUTUAL: this chest's best candidate
    /// picks this chest back. With three chests in a row that gives the left two
    /// a pair and leaves the third alone — which is what Minecraft does, and more
    /// importantly it is the same answer on every machine, with no tie to break.
    /// </summary>
    public void RefreshPairing()
    {
        if (!allowPairing || construct == null) { Unpair(); return; }

        ChestBlock best = BestCandidate();

        if (best == null || best.BestCandidate() != this)
        {
            Unpair();
            return;
        }

        if (partner == best) return;

        Unpair();
        best.Unpair();

        partner = best;
        best.partner = this;

        Changed?.Invoke();
        best.Changed?.Invoke();

        // Which faces have ports depends on the pair (see ChestAccessBlock).
        if (construct != null) PipeResolver.MarkEndpointsDirty(construct);
    }

    /// <summary>
    /// The neighbour this chest would most like to pair with: the first match in
    /// a FIXED direction order, so two peers asking the same question of the same
    /// cell map always get the same answer.
    /// </summary>
    private ChestBlock BestCandidate()
    {
        if (!allowPairing || construct == null) return null;

        // Sideways relative to the chest's own front: its local right, then
        // left. Fixed order, so two peers asking about the same cells agree.
        Vector3Int right = ItemPortArt.ConstructDir(this, Vector3.right);

        foreach (Vector3Int dir in new[] { right, -right })
        {
            if (construct.BlockAt(cell + dir) is not ChestBlock c) continue;
            if (!c.allowPairing) continue;

            // Only identical chests pair. A plain chest and an access chest sit
            // flush and stay separate, exactly like two different tank tiers.
            if (c.GetType() != GetType()) continue;

            // ...and only when they face the same way, so the pair has one front.
            if (Quaternion.Angle(c.transform.localRotation, transform.localRotation) > 1f) continue;

            return c;
        }
        return null;
    }

    private void Unpair()
    {
        if (partner == null) return;

        ChestBlock other = partner;
        partner = null;
        if (other.partner == this) other.partner = null;

        Changed?.Invoke();
        other.Changed?.Invoke();
        if (construct != null && isActiveAndEnabled) PipeResolver.MarkEndpointsDirty(construct);
    }

    /// <summary>Re-asks every sideways neighbour, since this block moving changes their options.</summary>
    private void RefreshNeighbourPairing()
    {
        if (construct == null) return;
        foreach (Vector3Int dir in PairDirs)
            if (construct.BlockAt(cell + dir) is ChestBlock c) c.RefreshPairing();
    }

    private static bool Before(Vector3Int a, Vector3Int b)
    {
        if (a.y != b.y) return a.y < b.y;
        if (a.x != b.x) return a.x < b.x;
        return a.z < b.z;
    }

    protected override void OnDisable()
    {
        base.OnDisable();
        Unpair();
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Look: the chest model and its lid
    // ══════════════════════════════════════════════════════════════════════════
    //
    // With a model in Resources/FarmArt the prefab's placeholder boxes are hidden
    // and the model drawn instead. A pair draws ONE wide chest, owned by the
    // primary half and centred between the two cells; the other half draws
    // nothing. The lid swings open while anyone has the chest open.

    /// <summary>FarmArt model for a lone chest (null = keep the prefab's boxes).</summary>
    protected virtual string ArtModel => null;

    /// <summary>FarmArt model for a pair, 2 cells wide along the chest's local X.</summary>
    protected virtual string WideArtModel => null;

    /// <summary>How many players have this half open, as last told by the server.</summary>
    [NonSerialized] public int remoteViewers;

    /// <summary>The spawned model, if this half draws one.</summary>
    protected GameObject art;
    private Transform lid;
    private Quaternion lidRest;
    private float lidAmount;
    private bool artBuilt;
    private ChestBlock artPartner;
    private bool artPrimary;

    [Header("Lid")]
    [Range(30f, 130f)] public float lidOpenAngle = 105f;
    [Min(0.05f)] public float lidSeconds = 0.35f;

    private bool OpenByAnyone =>
        remoteViewers > 0 || ContainerUI.IsViewing(this);

    public bool LidOpen => OpenByAnyone || (partner != null && partner.OpenByAnyone);

    protected virtual void LateUpdate()
    {
        if (!artBuilt || artPartner != partner || (partner != null && artPrimary != IsPrimary))
            RebuildArt();

        if (lid == null) return;
        float target = LidOpen ? 1f : 0f;
        if (Mathf.Approximately(lidAmount, target)) return;
        lidAmount = Mathf.MoveTowards(lidAmount, target, Time.deltaTime / lidSeconds);
        float e = lidAmount * lidAmount * (3f - 2f * lidAmount);
        lid.localRotation = lidRest * Quaternion.Euler(-lidOpenAngle * e, 0f, 0f);
    }

    private void RebuildArt()
    {
        artBuilt = true;
        artPartner = partner;
        artPrimary = IsPrimary;

        if (art != null) Destroy(art);
        art = null;
        lid = null;

        string single = ArtModel, wide = WideArtModel;
        if (string.IsNullOrEmpty(single) || FarmArt.Get(single) == null) { OnArtRebuilt(); return; }

        // The placeholder boxes from the prefab go for good.
        foreach (Transform t in transform)
        {
            if (t.name.StartsWith("~")) continue;
            foreach (var r in t.GetComponentsInChildren<Renderer>(true)) BlockVisuals.Hide(r, transform);
        }

        bool paired = partner != null && !string.IsNullOrEmpty(wide) && FarmArt.Get(wide) != null;
        if (paired && !IsPrimary) { OnArtRebuilt(); return; }   // the other half draws the pair

        Vector3 localPos = Vector3.zero;
        if (paired) localPos = transform.InverseTransformPoint(partner.transform.position) * 0.5f;

        art = FarmArt.Spawn(paired ? wide : single, transform, transform.TransformPoint(localPos),
                            transform.rotation, Vector3.one, gameObject.layer);
        if (art != null)
        {
            art.name = "~Chest";
            foreach (Transform t in art.transform)
                if (t.name.StartsWith("Lid")) { lid = t; break; }
            if (lid != null)
            {
                lidRest = lid.localRotation;
                float e = lidAmount * lidAmount * (3f - 2f * lidAmount);
                lid.localRotation = lidRest * Quaternion.Euler(-lidOpenAngle * e, 0f, 0f);
            }
        }
        OnArtRebuilt();
    }

    /// <summary>Called after the model is (re)built — the access chest adds its ports here.</summary>
    protected virtual void OnArtRebuilt() { }

    // ══════════════════════════════════════════════════════════════════════════
    //  Pair container
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Two chests presented as one. Slots 0..n-1 are the primary's, n..2n-1 the
    /// partner's, so the combined index space is stable as long as the pair is.
    ///
    /// Items stay on the chest that holds them, exactly as fluid stays on the
    /// tank blocks: separating a pair then conserves items for free, with no
    /// migration pass and no chance to duplicate a stack.
    /// </summary>
    public sealed class PairContainer : IItemContainer
    {
        private static readonly Dictionary<ChestBlock, PairContainer> cache = new();

        private readonly ChestBlock primary;

        private PairContainer(ChestBlock primary) => this.primary = primary;

        /// <summary>
        /// One view per primary chest, reused. A fresh object every call would be
        /// fine functionally, but StorageManager compares containers by reference
        /// to decide whether a transfer is a no-op.
        /// </summary>
        public static PairContainer For(ChestBlock primary)
        {
            if (primary == null) return null;

            if (cache.TryGetValue(primary, out var existing) && existing != null)
                return existing;

            // Cheap sweep of chests that have been destroyed since. The cache is
            // only ever a handful of entries, so this never needs to be clever.
            if (cache.Count > 64)
            {
                var dead = new List<ChestBlock>();
                foreach (var kv in cache) if (kv.Key == null) dead.Add(kv.Key);
                foreach (var k in dead) cache.Remove(k);
            }

            var made = new PairContainer(primary);
            cache[primary] = made;
            return made;
        }

        private ChestBlock Second => primary != null ? primary.partner : null;

        public int SlotCount
        {
            get
            {
                if (primary == null) return 0;
                return primary.SlotCount + (Second != null ? Second.SlotCount : 0);
            }
        }

        public event Action Changed
        {
            add    { if (primary != null) primary.Changed += value; }
            remove { if (primary != null) primary.Changed -= value; }
        }

        private bool Resolve(int index, out ChestBlock block, out int local)
        {
            block = null;
            local = 0;
            if (primary == null || index < 0) return false;

            if (index < primary.SlotCount) { block = primary; local = index; return true; }

            ChestBlock second = Second;
            if (second == null) return false;

            int offset = index - primary.SlotCount;
            if (offset >= second.SlotCount) return false;

            block = second;
            local = offset;
            return true;
        }

        public ItemStack GetSlot(int index) =>
            Resolve(index, out var b, out int local) ? b.GetSlot(local) : null;

        public void SetSlot(int index, ItemStack stack)
        {
            if (Resolve(index, out var b, out int local)) b.SetSlot(local, stack);
        }

        public int Add(ItemDefinition item, int amount)
        {
            if (primary == null || item == null || amount <= 0) return amount;

            int remaining = primary.Add(item, amount);
            ChestBlock second = Second;
            if (second != null && remaining > 0) remaining = second.Add(item, remaining);
            return remaining;
        }
    }
}
