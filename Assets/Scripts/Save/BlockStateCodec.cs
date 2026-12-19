// Scripts/Save/BlockStateCodec.cs
//
// Per-block state: what a block holds, as opposed to what and where it is.
//
// A block's identity and pose are handled generically by the construct writer.
// What varies by TYPE is its contents — a chest's slots, a tank's fluid, a
// hatch chest's pipe mode. This is the one place that knows about those, so
// adding a stateful block type means one case here and nothing anywhere else.
//
// It reads and writes through each block's own public surface (GetSlot/SetSlot,
// storedFluid/storedAmount, mode) rather than reaching into private fields, so
// the containers keep their own invariants — pairing, multiblock grouping,
// glass panels — instead of having state dropped in behind their back.
using System.Collections.Generic;
using UnityEngine;

public static class BlockStateCodec
{
    // Flag bits packed into SavedBlock.flags. Zero means "nothing unusual",
    // which is the common case and therefore costs no bytes at all.
    private const int GlassCoveredBit = 1 << 0;
    private const int AccessModeShift = 1;      // 2 bits
    private const int AccessModeMask  = 0b11 << AccessModeShift;
    // Engines: power level + 1 (so level 0 = OFF still writes a non-zero
    // value). A file with no bits here predates this and keeps the default.
    private const int EngineLevelShift = 3;      // 3 bits
    private const int EngineLevelMask  = 0b111 << EngineLevelShift;
    // Suspensions: stiffness level (1..10). 0 = a file from before levels: default.
    private const int SuspensionShift = 3;      // 4 bits
    private const int SuspensionMask  = 0b1111 << SuspensionShift;
    // Switches: bit set = on.
    private const int SwitchOnBit = 1 << 0;
    // Irrigation valves: bit set = CLOSED (open is the default, costs nothing).
    private const int ValveClosedBit = 1 << 0;

    // ══════════════════════════════════════════════════════════════════════════
    //  Capture
    // ══════════════════════════════════════════════════════════════════════════

    public static void Capture(BaseBlock block, SavedBlock into)
    {
        if (block == null || into == null) return;

        switch (block)
        {
            // Order matters: ChestAccessBlock is a ChestBlock, and
            // StorageVaultBlock/FluidPortBlock are subclasses too, so the most
            // derived case has to be tested first.
            case ChestAccessBlock access:
                CaptureOwnSlots(access, into);
                into.flags |= ((int)access.mode << AccessModeShift) & AccessModeMask;
                break;

            case VaultPortBlock hatch:
                // An add-on since 2026-12-12: no slots of its own, just its mode.
                into.flags |= ((int)hatch.mode << AccessModeShift) & AccessModeMask;
                break;

            case ChestBlock chest:
                CaptureOwnSlots(chest, into);
                break;

            case StorageVaultBlock vault:
                CaptureVaultSlots(vault, into);
                break;

            case EngineBlock engine:
                into.flags |= ((engine.powerLevel + 1) << EngineLevelShift) & EngineLevelMask;
                break;

            case IrrigationValveBlock valve:
                if (!valve.open) into.flags |= ValveClosedBit;
                break;

            case SuspensionBlock suspension:
                into.flags |= (suspension.stiffnessLevel << SuspensionShift) & SuspensionMask;
                break;

            case ControlBlock control:
                if (!control.momentary && control.IsOn) into.flags |= SwitchOnBit;
                break;

            case FluidTankBlock tank:
                // Fluid is stored per BLOCK even though it is pooled per group,
                // which is exactly how FluidTankGroup.Insert distributes it. So
                // saving each block's share reproduces the group total on load
                // without having to reconstruct group membership first.
                if (tank.storedFluid != null && tank.storedAmount > 0.0001f)
                {
                    into.fluidId     = FluidRegistry.IdOf(tank.storedFluid);
                    into.fluidAmount = tank.storedAmount;
                }
                if (tank.glassCovered) into.flags |= GlassCoveredBit;
                break;
        }
    }

    private static void CaptureOwnSlots(ChestBlock chest, SavedBlock into)
    {
        // Deliberately this chest's OWN slots, not the paired view: each half of
        // a large chest saves its own half, and pairing re-forms on load from
        // ChestBlock.OnPlaced. Saving the merged view would double the contents
        // of every large chest.
        int count = chest.SlotCount;
        List<SavedStack> stacks = null;

        for (int i = 0; i < count; i++)
        {
            ItemStack s = chest.GetSlot(i);
            if (s?.item == null || s.amount <= 0) continue;

            stacks ??= NewSlotList(count);
            stacks[i] = ToSaved(s);
        }

        into.stacks = stacks;
    }

    private static void CaptureVaultSlots(StorageVaultBlock vault, SavedBlock into)
    {
        int count = vault.SlotsPerBlock;
        List<SavedStack> stacks = null;

        for (int i = 0; i < count; i++)
        {
            ItemStack s = vault.GetLocalSlot(i);
            if (s?.item == null || s.amount <= 0) continue;

            stacks ??= NewSlotList(count);
            stacks[i] = ToSaved(s);
        }

        into.stacks = stacks;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Apply
    // ══════════════════════════════════════════════════════════════════════════

    public static void Apply(BaseBlock block, SavedBlock from)
    {
        if (block == null || from == null) return;

        switch (block)
        {
            case ChestAccessBlock access:
                ApplyChestSlots(access, from);
                access.mode = (ChestAccessBlock.AccessMode)
                    ((from.flags & AccessModeMask) >> AccessModeShift);
                break;

            case VaultPortBlock hatch:
                hatch.mode = (ChestAccessBlock.AccessMode)((from.flags & AccessModeMask) >> AccessModeShift);
                // Saves from when a hatch was a vault cell hold its own slots.
                // They go into the vault it links to, rather than vanishing.
                if (from.stacks != null)
                    foreach (SavedStack st in from.stacks)
                    {
                        ItemStack stack = FromSaved(st);
                        if (stack?.item == null) continue;
                        (hatch.legacyStacks ??= new List<ItemStack>()).Add(stack);
                    }
                break;

            case ChestBlock chest:
                ApplyChestSlots(chest, from);
                break;

            case StorageVaultBlock vault:
                if (from.stacks != null)
                    for (int i = 0; i < from.stacks.Count; i++)
                        vault.SetLocalSlot(i, FromSaved(from.stacks[i]));
                break;

            case IrrigationValveBlock valve:
                bool open = (from.flags & ValveClosedBit) == 0;
                valve.SetOpen(open);
                FarmManager.Instance?.ServerNoteValve(valve);
                break;

            case SuspensionBlock suspension:
                int level = (from.flags & SuspensionMask) >> SuspensionShift;
                if (level > 0)
                {
                    suspension.SetStiffnessLevel(level);
                    VehicleManager.Instance?.ServerSyncSuspension(suspension);
                }
                break;

            case ControlBlock control:
                if (!control.momentary && (from.flags & SwitchOnBit) != 0)
                {
                    if (VehicleManager.Instance != null) VehicleManager.Instance.ServerSetControl(control, true);
                    else control.SetOn(true);
                }
                break;

            case EngineBlock engine:
                int stored = (from.flags & EngineLevelMask) >> EngineLevelShift;
                if (stored > 0)
                {
                    engine.SetPowerLevel(stored - 1);
                    VehicleManager.Instance?.ServerSyncEnginePower(engine);
                }
                break;

            case FluidTankBlock tank:
                FluidDefinition fluid = FluidRegistry.Resolve(from.fluidId);
                if (fluid != null && from.fluidAmount > 0.0001f)
                {
                    tank.storedFluid  = fluid;
                    tank.storedAmount = Mathf.Min(from.fluidAmount, tank.capacityPerBlock);
                }
                tank.glassCovered = (from.flags & GlassCoveredBit) != 0;
                // The group redraws itself on the next multiblock resolve; ask
                // for it explicitly so a loaded tank shows its fluid straight
                // away rather than on the first change.
                tank.Tank?.MarkChanged();
                break;
        }
    }

    private static void ApplyChestSlots(ChestBlock chest, SavedBlock from)
    {
        if (from.stacks == null) return;
        for (int i = 0; i < from.stacks.Count; i++)
            chest.SetSlot(i, FromSaved(from.stacks[i]));
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Helpers
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>True when this block type has anything worth a payload.</summary>
    public static bool IsStateful(BaseBlock block) =>
        block is ChestBlock || block is StorageVaultBlock || block is VaultPortBlock || block is FluidTankBlock ||
        block is EngineBlock || block is IrrigationValveBlock || block is SuspensionBlock || block is ControlBlock;

    private static List<SavedStack> NewSlotList(int count)
    {
        var list = new List<SavedStack>(count);
        for (int i = 0; i < count; i++) list.Add(null);
        return list;
    }

    private static SavedStack ToSaved(ItemStack s)
    {
        string id = ItemRegistry.Instance?.GetId(s.item);
        return string.IsNullOrEmpty(id) ? null : new SavedStack(id, s.amount);
    }

    private static ItemStack FromSaved(SavedStack s)
    {
        if (s == null || s.IsEmpty) return null;
        ItemDefinition def = ItemRegistry.Instance?.Get(s.itemId);
        return def != null ? new ItemStack(def, s.amount) : null;
    }
}
