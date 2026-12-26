// Scripts/Blocks/Power/CellStore.cs
//
// The cells inside a Battery or an Electric Engine.
//
// A CELL is the item that carries power: Charged Cell or Empty Cell, nothing in
// between, because items in a stack can't each remember their own charge. So a
// cell never leaves its slot while something happens to it:
//
//   charging   the cell stays an Empty Cell until it is full, and turns into a
//              Charged Cell in one go;
//   using      a Charged Cell turns into an Empty Cell the moment it is opened,
//              and the block keeps its energy (partial) and uses that up.
//
// Slots: the empties (one), and per COLUMN up to 20 charged cells. Each column
// has its own bit of kept energy. Charging fills every column at the same time,
// sharing the power evenly. Using power takes the kept energy first and then
// opens a cell from the fullest column.
//
// The limit is on cells: 20 per column in all. The empties slot can therefore
// hold 100 in an unused Battery, less as cells are charged, and a cell that is
// used up always has room.
//
// Server only, like every container's contents.
using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>A container whose slots each have their own rule and size.</summary>
public interface IItemRules
{
    bool Accepts(int slot, ItemDefinition item);
    /// <summary>Most of this item the slot can hold right now.</summary>
    int Limit(int slot, ItemDefinition item);
}

/// <summary>A block whose contents go back to the player with it (BlockPlacer).</summary>
public interface ISupplyHolder
{
    /// <summary>Server: empties it and lists what was inside.</summary>
    void TakeSupplies(List<(ItemDefinition item, int count)> into);
}

public sealed class CellStore : IItemContainer, IItemRules
{
    /// <summary>Watt-seconds in one Charged Cell.</summary>
    public const float EnergyPerCell = 1200f;
    public const int CellsPerColumn = 20;

    // Asset names from before the items were renamed: they are the save ids, never change them.
    public const string ChargedId = "Item_BatteryCharged";
    public const string EmptyId = "Item_BatteryEmpty";

    public static ItemDefinition Charged => ItemRegistry.Instance?.Get(ChargedId);
    public static ItemDefinition Empty => ItemRegistry.Instance?.Get(EmptyId);

    private readonly int[] full;
    private readonly float[] partial;      // energy kept in each column: a cell half charged or half used
    private int empties;
    private readonly bool emptiesFirst, takesEmpties;

    public event Action Changed;

    /// <param name="emptiesFirst">The empties slot comes before the columns' slots (else after).</param>
    /// <param name="takesEmpties">Players can put empties in. They can always take them out.</param>
    public CellStore(int columns, bool emptiesFirst, bool takesEmpties)
    {
        full = new int[columns];
        partial = new float[columns];
        picked = new bool[columns];
        this.emptiesFirst = emptiesFirst;
        this.takesEmpties = takesEmpties;
    }

    // ── Totals ────────────────────────────────────────────────────────────────

    public int Columns => full.Length;
    public int Capacity => full.Length * CellsPerColumn;
    public int EmptyCount => empties;

    public int ChargedCount { get { int n = 0; foreach (int f in full) n += f; return n; } }

    public int Total => ChargedCount + empties;

    public float Stored
    {
        get { float e = 0f; for (int i = 0; i < full.Length; i++) e += full[i] * EnergyPerCell + partial[i]; return e; }
    }

    /// <summary>Energy it could still take in with the empties that are here.</summary>
    public float Room
    {
        get
        {
            int n = PickForCharging();
            float r = Mathf.Min(empties, Capacity - ChargedCount) * EnergyPerCell;
            for (int i = 0; i < full.Length; i++) if (picked[i]) r -= partial[i];
            return n > 0 ? Mathf.Max(0f, r) : 0f;
        }
    }

    /// <summary>1 = every cell it can hold is here and full.</summary>
    public float Fill01 => Mathf.Clamp01(Stored / (Capacity * EnergyPerCell));

    /// <summary>How much of one more cell this column has, 0..1.</summary>
    public float Partial01(int column) => partial[column] / EnergyPerCell;

    // ── Energy ────────────────────────────────────────────────────────────────

    private readonly bool[] picked;

    /// <summary>
    /// Which columns charge now: one empty cell each. Not enough empties for all:
    /// the ones already on the way first, then the lowest.
    /// </summary>
    private int PickForCharging()
    {
        int n = 0;
        for (int i = 0; i < picked.Length; i++) picked[i] = false;
        while (n < empties)
        {
            int best = -1;
            for (int i = 0; i < full.Length; i++)
            {
                if (picked[i] || full[i] >= CellsPerColumn) continue;
                if (best < 0) { best = i; continue; }
                bool mine = partial[i] > 0f, theirs = partial[best] > 0f;
                if (mine != theirs ? mine : full[i] < full[best]) best = i;
            }
            if (best < 0) break;
            picked[best] = true;
            n++;
        }
        return n;
    }

    /// <summary>Puts up to <paramref name="energy"/> in, all columns together. Returns what fitted.</summary>
    public float Store(float energy)
    {
        float left = energy;
        bool moved = false;
        while (left > 0.0001f)
        {
            int busy = PickForCharging();
            if (busy == 0) break;
            float share = left / busy;
            for (int i = 0; i < full.Length; i++)
            {
                if (!picked[i]) continue;
                float t = Mathf.Min(share, Mathf.Max(0f, EnergyPerCell - partial[i]));
                partial[i] += t;
                left -= t;
                if (partial[i] >= EnergyPerCell - 0.01f) { partial[i] = 0f; empties--; full[i]++; moved = true; }
            }
        }
        if (moved) Changed?.Invoke();
        return energy - Mathf.Max(0f, left);
    }

    /// <summary>Takes up to <paramref name="energy"/> out. Returns what it got.</summary>
    public float Draw(float energy)
    {
        float left = energy;
        bool moved = false;
        while (left > 0.0001f)
        {
            int busy = 0;
            foreach (float p in partial) if (p > 0f) busy++;
            if (busy == 0)
            {
                int top = 0;
                for (int i = 1; i < full.Length; i++) if (full[i] > full[top]) top = i;
                if (full[top] == 0) break;
                full[top]--;      // opened: an empty cell from now on, its energy stays here
                empties++;
                partial[top] = EnergyPerCell;
                busy = 1;
                moved = true;
            }

            float share = left / busy;
            for (int i = 0; i < full.Length; i++)
            {
                if (partial[i] <= 0f) continue;
                float t = Mathf.Min(share, partial[i]);
                partial[i] -= t;
                left -= t;
                if (partial[i] <= 0.01f) partial[i] = 0f;
            }
        }
        if (moved) Changed?.Invoke();
        return energy - Mathf.Max(0f, left);
    }

    // ── Slots ─────────────────────────────────────────────────────────────────

    public int SlotCount => full.Length + 1;
    public int EmptySlot => emptiesFirst ? 0 : full.Length;
    /// <summary>The slot that holds this column's full cells.</summary>
    public int SlotOf(int column) => emptiesFirst ? column + 1 : column;
    private int ColumnOf(int slot) => emptiesFirst ? slot - 1 : slot;
    private bool Valid(int slot) => slot >= 0 && slot < SlotCount;

    public bool Accepts(int slot, ItemDefinition item) =>
        Valid(slot) && item != null && (slot == EmptySlot ? takesEmpties && item == Empty : item == Charged);

    public int Limit(int slot, ItemDefinition item)
    {
        if (!Valid(slot)) return 0;
        if (slot == EmptySlot) return Capacity - ChargedCount;
        int c = ColumnOf(slot);
        return Mathf.Min(CellsPerColumn, full[c] + Capacity - Total);
    }

    public ItemStack GetSlot(int index)
    {
        if (!Valid(index)) return null;
        int n = index == EmptySlot ? empties : full[ColumnOf(index)];
        ItemDefinition item = index == EmptySlot ? Empty : Charged;
        return n > 0 && item != null ? new ItemStack(item, n) : null;
    }

    public void SetSlot(int index, ItemStack stack)
    {
        if (!Valid(index)) return;
        int n = stack == null || stack.item == null ? 0 : Mathf.Max(0, stack.amount);
        if (index == EmptySlot) empties = n; else full[ColumnOf(index)] = n;
        Changed?.Invoke();
    }

    /// <summary>Shift-click and the like: empties to their slot, charged ones to the lowest columns.</summary>
    public int Add(ItemDefinition item, int amount)
    {
        if (item == null || amount <= 0) return amount;
        int left = item == Empty && !takesEmpties ? amount : AddAny(item, amount);
        if (left != amount) Changed?.Invoke();
        return left;
    }

    private int AddAny(ItemDefinition item, int amount)
    {
        if (item == Empty)
        {
            int n = Mathf.Clamp(Capacity - Total, 0, amount);
            empties += n;
            return amount - n;
        }
        if (item != Charged) return amount;
        while (amount > 0 && Total < Capacity)
        {
            int low = -1;
            for (int i = 0; i < full.Length; i++)
                if (full[i] < CellsPerColumn && (low < 0 || full[i] < full[low])) low = i;
            if (low < 0) break;
            full[low]++;
            amount--;
        }
        return amount;
    }

    // ── Taking it apart, saving ───────────────────────────────────────────────

    /// <summary>Empties it. The kept energy is lost: only full or empty cells exist as items.</summary>
    public void TakeAll(List<(ItemDefinition item, int count)> into)
    {
        int charged = ChargedCount, empty = empties;
        for (int i = 0; i < full.Length; i++) { full[i] = 0; partial[i] = 0f; }
        empties = 0;
        if (charged > 0) into.Add((Charged, charged));
        if (empty > 0) into.Add((Empty, empty));
        Changed?.Invoke();
    }

    /// <summary>The kept energy, <paramref name="bits"/> bits a column.</summary>
    public int PackPartials(int bits)
    {
        int max = (1 << bits) - 1, r = 0;
        for (int i = 0; i < partial.Length; i++)
            if (partial[i] > 0f) r |= Mathf.Clamp(Mathf.RoundToInt(Partial01(i) * max), 1, max) << (i * bits);
        return r;
    }

    /// <param name="cellsHidden">From a save in which the half-charged cells were in no slot: give them back.</param>
    public void UnpackPartials(int packed, int bits, bool cellsHidden)
    {
        int max = (1 << bits) - 1;
        for (int i = 0; i < partial.Length; i++) partial[i] = (packed >> (i * bits) & max) / (float)max * EnergyPerCell;
        if (cellsHidden)
            foreach (float p in partial) if (p > 0f && Total < Capacity) empties++;
        Changed?.Invoke();
    }

    /// <summary>
    /// Cells from a save made before 2026-12-23 evening, when a Battery Box had
    /// ten mixed slots. Returns what no longer fits.
    /// </summary>
    public void LoadLoose(int charged, int empty, out int chargedLeft, out int emptyLeft)
    {
        chargedLeft = AddAny(Charged, charged);
        emptyLeft = AddAny(Empty, empty);
        Changed?.Invoke();
    }
}
