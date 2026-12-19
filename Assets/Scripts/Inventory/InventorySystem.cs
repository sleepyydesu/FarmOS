// Scripts/Inventory/InventorySystem.cs
//
// Thin client-side adapter — no longer owns slot data.
// All slot state lives in PlayerInventory (NetworkBehaviour, server-authoritative).
//
// Responsibilities kept here:
//   • Static accessor to the local player's PlayerInventory
//   • Forwarding UI events (clicks, hotbar keys, scroll) to PlayerInventory RPCs
//   • Tracking IsInventoryOpen (local UI state only)
using System;
using UnityEngine;
using UnityEngine.InputSystem;

public class InventorySystem : MonoBehaviour
{
    public static InventorySystem Instance { get; private set; }

    // ── Local player's networked inventory ────────────────────────────────────
    private static PlayerInventory _localInventory;

    /// <summary>The local player's inventory, or null before they spawn.</summary>
    public static PlayerInventory Local => _localInventory;

    /// <summary>Called by PlayerInventory.OnStartClient when the owning client spawns.</summary>
    public static void RegisterLocalInventory(PlayerInventory inv)
    {
        _localInventory = inv;
        if (inv != null)
        {
            inv.Changed               += () => Instance?.Changed?.Invoke();
            inv.CursorStackChanged    += () => Instance?.CursorStackChanged?.Invoke();
            inv.SelectedHotbarChanged += i  => Instance?.SelectedHotbarChanged?.Invoke(i);
            inv.CapacityChanged       += () => Instance?.CapacityChanged?.Invoke();
        }
    }

    // ── Public events (InventoryUI subscribes here) ───────────────────────────
    public event Action      Changed;
    public event Action      CursorStackChanged;
    public event Action<int> SelectedHotbarChanged;
    /// <summary>Backpack got bigger or smaller — the grid has to be rebuilt.</summary>
    public event Action      CapacityChanged;

    // ── Inspector ─────────────────────────────────────────────────────────────
    [Header("Offline / solo testing only")]
    [SerializeField] private bool createUiOnStart = false;

    [Header("Hotbar scrolling")]
    [Tooltip("Invert scroll-wheel direction for hotbar selection.")]
    [SerializeField] private bool invertHotbarScroll = false;

    /// <summary>
    /// Wheel UP selects the slot to the LEFT.
    ///
    /// That is backwards from the raw axis — up is +1 — but it is what every game
    /// with a hotbar does, because the bar reads as a strip you are scrolling
    /// PAST rather than a cursor you are pushing along it. The sign lives here
    /// rather than in InputManager so the gamepad binding, which has no "natural"
    /// direction, still gets the same behaviour.
    /// </summary>
    private const int ScrollSign = -1;

    // ── State ─────────────────────────────────────────────────────────────────
    public static bool IsInventoryOpen { get; private set; }
    public static bool IsSearchFocused =>
        (InventoryUI.Instance != null && InventoryUI.IsSearchFocused) || ContainerUI.IsTextFocused;

    /// <summary>True while ANY inventory-family window owns the mouse.</summary>
    public static bool IsAnyInventoryOpen => IsInventoryOpen || ContainerUI.IsOpen;

    // ── Passthrough properties ────────────────────────────────────────────────
    // Static so InventoryUI, InventorySlotUI etc. can access without Instance ref
    public static int HotbarSlotCount => PlayerInventory.HotbarSlots;
    public static int TotalSlotCount  => PlayerInventory.TotalSlots;

    /// <summary>Slots the player can actually reach right now — grows with upgrades.</summary>
    public static int UnlockedSlotCount =>
        _localInventory?.UnlockedSlotCount ?? (PlayerInventory.HotbarSlots + BackpackUpgrades.BaseSlots);

    public static int UnlockedBackpackSlots =>
        _localInventory?.UnlockedBackpackSlots ?? BackpackUpgrades.BaseSlots;

    public static BackpackTier Tier => _localInventory?.Tier ?? BackpackTier.Base;

    public int SelectedHotbarIndex => _localInventory?.SelectedHotbarIndex ?? 0;

    public ItemStack      CursorStack  => _localInventory?.CursorStack;
    public ItemStack      SelectedStack => _localInventory?.SelectedStack;
    public ItemDefinition SelectedItem  => _localInventory?.SelectedItem;

    public GameObject SelectedBlockPrefab =>
        SelectedItem != null && SelectedItem.IsBlock ? SelectedItem.blockPrefab : null;

    public ItemStack GetSlot(int index)   => _localInventory?.GetSlot(index);
    public bool IsSlotUnlocked(int index) => _localInventory?.IsSlotUnlocked(index) ?? false;

    // ── Lifecycle ─────────────────────────────────────────────────────────────
    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    private void Start()
    {
        // Offline / editor testing: create UI if no network player exists yet
        if (createUiOnStart && InventoryUI.Instance == null && _localInventory == null)
            InventoryUI.Create(this);
    }

    private void Update()
    {
        if (LaptopUI.IsOpen || IsSearchFocused) return;
        if (_localInventory == null) return;

        HandleHotbarNumbers();
        HandleHotbarScroll();
    }

    private void HandleHotbarNumbers()
    {
        if (Keyboard.current == null) return;

        // In a seat with switches wired to it, the number keys are the seat's.
        if (SeatControlsHUD.Active) return;

        int pressed = ReadHotbarNumberPressed();
        if (pressed < 0) return;

        InventorySlotUI hovered = InventorySlotUI.HoveredSlot;
        if (IsInventoryOpen && hovered != null && hovered.IsPlayerSlot)
            _localInventory.RpcSwapSlots(hovered.SlotIndex, pressed);
        else if (!IsAnyInventoryOpen)
            _localInventory.SelectHotbarSlot(pressed);
    }

    /// <summary>
    /// Scroll wheel steps the hotbar, the way every game with a hotbar works.
    ///
    /// Read through InputManager rather than off Mouse.current directly, so the
    /// binding lives in the Input Action asset — when a gamepad is added, the
    /// d-pad binds to the same HotbarScroll action and none of this changes.
    /// </summary>
    private void HandleHotbarScroll()
    {
        // While a window is open the wheel belongs to that window's scroll view.
        if (IsAnyInventoryOpen || PartMenuUI.IsOpen) return;
        if (InputManager.Instance == null) return;

        int step = InputManager.Instance.HotbarStep;
        if (step == 0) return;

        _localInventory.CycleHotbar(step * ScrollSign * (invertHotbarScroll ? -1 : 1));
    }

    // ── UI action forwarding (InventoryUI calls these) ────────────────────────
    public void HandleLeftClick(int slotIndex)  => _localInventory?.RpcLeftClick(slotIndex);
    public void HandleRightClick(int slotIndex) => _localInventory?.RpcRightClick(slotIndex);
    public void SwapSlots(int a, int b)         => _localInventory?.RpcSwapSlots(a, b);
    /// <summary>Drop the cursor stack into the upgrade socket. Spends one upgrade.</summary>
    public void HandleUpgradeClick(int slot)    => _localInventory?.RpcClickUpgradeSlot(slot);

    /// <summary>
    /// Shift + click on one of the player's own slots. Routed to the container
    /// when one is open, so the gesture means "send it over there" — which is
    /// what it means in every game that has both a chest and a hotbar.
    /// </summary>
    public void HandleShiftClick(int slotIndex)
    {
        if (_localInventory == null) return;

        if (ContainerUI.IsOpen)
        {
            ContainerUI.Instance.QuickMoveToContainer(slotIndex);
            return;
        }

        _localInventory.RpcShiftClick(slotIndex);
    }

    public void SetInventoryOpen(bool open)
    {
        IsInventoryOpen = open;
        if (!open) _localInventory?.ReturnCursorStack();
        UICursorState.Refresh();
    }

    /// <summary>
    /// Replaces the backpack portion of the inventory with a sorted array.
    /// Used by the sort button in InventoryUI.
    /// </summary>
    public void SetBackpackSlots(ItemStack[] sorted)
    {
        if (_localInventory == null || sorted == null) return;
        var net = new NetworkItemStack[sorted.Length];
        for (int i = 0; i < sorted.Length; i++)
            net[i] = NetworkItemStack.From(sorted[i]);
        _localInventory.RpcSetBackpackSlots(net);
    }

    // ── Hotbar number key reading ─────────────────────────────────────────────
    private static int ReadHotbarNumberPressed()
    {
        var k = Keyboard.current;
        if (k.digit1Key.wasPressedThisFrame || k.numpad1Key.wasPressedThisFrame) return 0;
        if (k.digit2Key.wasPressedThisFrame || k.numpad2Key.wasPressedThisFrame) return 1;
        if (k.digit3Key.wasPressedThisFrame || k.numpad3Key.wasPressedThisFrame) return 2;
        if (k.digit4Key.wasPressedThisFrame || k.numpad4Key.wasPressedThisFrame) return 3;
        if (k.digit5Key.wasPressedThisFrame || k.numpad5Key.wasPressedThisFrame) return 4;
        if (k.digit6Key.wasPressedThisFrame || k.numpad6Key.wasPressedThisFrame) return 5;
        if (k.digit7Key.wasPressedThisFrame || k.numpad7Key.wasPressedThisFrame) return 6;
        if (k.digit8Key.wasPressedThisFrame || k.numpad8Key.wasPressedThisFrame) return 7;
        if (k.digit9Key.wasPressedThisFrame || k.numpad9Key.wasPressedThisFrame) return 8;
        if (k.digit0Key.wasPressedThisFrame || k.numpad0Key.wasPressedThisFrame) return 9;
        return -1;
    }
}
