// Scripts/Inventory/InventorySystem.cs
//
// Thin client-side adapter — no longer owns slot data.
// All slot state lives in PlayerInventory (NetworkBehaviour, server-authoritative).
//
// Responsibilities kept here:
//   • Static accessor to the local player's PlayerInventory
//   • Forwarding UI events (clicks, hotbar keys) to PlayerInventory RPCs
//   • Tracking IsInventoryOpen (local UI state only)
using System;
using UnityEngine;
using UnityEngine.InputSystem;

public class InventorySystem : MonoBehaviour
{
    public static InventorySystem Instance { get; private set; }

    // ── Local player's networked inventory ────────────────────────────────────
    private static PlayerInventory _localInventory;

    /// <summary>Called by PlayerInventory.OnStartClient when the owning client spawns.</summary>
    public static void RegisterLocalInventory(PlayerInventory inv)
    {
        _localInventory = inv;
        if (inv != null)
        {
            inv.Changed              += () => Instance?.Changed?.Invoke();
            inv.CursorStackChanged   += () => Instance?.CursorStackChanged?.Invoke();
            inv.SelectedHotbarChanged += i => Instance?.SelectedHotbarChanged?.Invoke(i);
        }
    }

    // ── Public events (InventoryUI subscribes here) ───────────────────────────
    public event Action      Changed;
    public event Action      CursorStackChanged;
    public event Action<int> SelectedHotbarChanged;

    // ── Inspector ─────────────────────────────────────────────────────────────
    [Header("Offline / solo testing only")]
    [SerializeField] private bool createUiOnStart = false;

    // ── State ─────────────────────────────────────────────────────────────────
    public static bool IsInventoryOpen { get; private set; }
    public static bool IsSearchFocused =>
        InventoryUI.Instance != null && InventoryUI.IsSearchFocused;

    // ── Passthrough properties ────────────────────────────────────────────────
    // Static so InventoryUI, InventorySlotUI etc. can access without Instance ref
    public static int HotbarSlotCount => PlayerInventory.HotbarSlots;
    public static int TotalSlotCount  => PlayerInventory.TotalSlots;
    public int  SelectedHotbarIndex  => _localInventory?.SelectedHotbarIndex ?? 0;

    public ItemStack      CursorStack         => _localInventory?.CursorStack;
    public ItemStack      SelectedStack        => _localInventory?.SelectedStack;
    public ItemDefinition SelectedItem         => _localInventory?.SelectedItem;

    public GameObject SelectedBlockPrefab =>
        SelectedItem != null && SelectedItem.IsBlock ? SelectedItem.blockPrefab : null;

    public ItemStack GetSlot(int index) => _localInventory?.GetSlot(index);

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
        if (Keyboard.current == null || LaptopUI.IsOpen || IsSearchFocused) return;
        if (_localInventory == null) return;

        int pressed = ReadHotbarNumberPressed();
        if (pressed < 0) return;

        InventorySlotUI hovered = InventorySlotUI.HoveredSlot;
        if (IsInventoryOpen && hovered != null)
            _localInventory.RpcSwapSlots(hovered.SlotIndex, pressed);
        else if (!IsInventoryOpen)
            _localInventory.SelectHotbarSlot(pressed);
    }

    // ── UI action forwarding (InventoryUI calls these) ────────────────────────
    public void HandleLeftClick(int slotIndex)  => _localInventory?.RpcLeftClick(slotIndex);
    public void HandleRightClick(int slotIndex) => _localInventory?.RpcRightClick(slotIndex);
    public void HandleShiftClick(int slotIndex) => _localInventory?.RpcShiftClick(slotIndex);
    public void SwapSlots(int a, int b)          => _localInventory?.RpcSwapSlots(a, b);

    public void SetInventoryOpen(bool open)
    {
        IsInventoryOpen = open;
        if (!open) _localInventory?.ReturnCursorStack();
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
