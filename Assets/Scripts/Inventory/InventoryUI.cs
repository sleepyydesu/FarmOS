// Scripts/Inventory/InventoryUI.cs
//
// The backpack window (Tab), the hotbar, and the thing stuck to your cursor.
//
// The look is Resources/UI/InventoryUI.prefab, built by FarmOS ▸ UI ▸ Build In-Game
// UI and editable in prefab mode. Only the slots are added at runtime (each one a
// copy of Resources/UI/Slot.prefab), because how many there are depends on the pack.
//
// The board fits itself to the rows it shows: the ones you have, plus the locked
// ones the next upgrade opens.
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

public class InventoryUI : MonoBehaviour
{
    public static InventoryUI Instance { get; private set; }

    /// <summary>True while the search InputField has keyboard focus.</summary>
    public static bool IsSearchFocused =>
        Instance != null && Instance.searchInput != null && Instance.searchInput.isFocused;

    private const int Columns = BackpackUpgrades.Columns;

    [Header("Backpack board")]
    public GameObject    shade;
    public RectTransform board;
    public Text          titleText;
    public Button        closeButton;
    public InputField    searchInput;
    public Button        sortButton;
    public Text          sortLabel;

    [Header("Tabs: All, Tools, Blocks, Gadgets, Parts, Supplies")]
    public Button[] tabs;
    public Image[]  tabImages;
    public Sprite   tabSprite;
    public Sprite   tabActiveSprite;

    [Header("Grids")]
    public UIKit.GridView backpackGrid;
    public UIKit.GridView creativeGrid;
    public float cell = 80f;
    public float gap  = 8f;
    [Tooltip("Board height around the grid.")]
    public float chrome = 232f;
    [Tooltip("Rows the creative catalogue shows before it scrolls.")]
    public int creativeRows = 6;
    [Tooltip("Height the board may use, from the top of the screen to the hotbar.")]
    public float roomForBoard = 926f;

    [Header("Beside the grid")]
    public RectTransform infoHolder;
    public GameObject    upgradeBox;
    public RectTransform upgradeHolder;
    public Text          upgradeHint;

    [Header("Hotbar")]
    public RectTransform hotbarRoot;
    public RectTransform hotbarSlots;
    public float         hotbarCell = 84f;

    [Header("Held on the cursor")]
    public RectTransform cursorItem;
    public Image         cursorIcon;
    public Text          cursorLabel;
    public Text          cursorAmount;

    /// <summary>What each tab shows. Null = everything.</summary>
    private static readonly ItemCategory[][] TabCategories =
    {
        null,
        new[] { ItemCategory.Tool },
        new[] { ItemCategory.Block },
        new[] { ItemCategory.Interactive },
        new[] { ItemCategory.Part },
        new[] { ItemCategory.Resource, ItemCategory.Consumable },
    };

    // ── Runtime references ────────────────────────────────────────────────────
    private InventorySystem   inventory;
    private InventorySlotUI[] slotUis;
    private InventorySlotUI   upgradeUi;
    private readonly List<InventorySlotUI> creativeUis = new();

    private int    builtSlots = -1;
    private int    activeTabIndex;
    private string filterText = "";

    private enum SortMode { None, NameAsc, NameDesc, CategoryAsc }
    private SortMode currentSort = SortMode.None;

    public bool IsOpen => board != null && board.gameObject.activeSelf;

    private bool CreativeBrowsing => CreativeMode.IsActiveLocally;

    // ── Factory ───────────────────────────────────────────────────────────────
    public static InventoryUI Create(InventorySystem inventorySystem)
    {
        EnsureEventSystem();

        var prefab = Resources.Load<InventoryUI>("UI/InventoryUI");
        if (prefab == null)
        {
            Debug.LogError("[InventoryUI] Resources/UI/InventoryUI.prefab is missing. Run FarmOS ▸ UI ▸ Build In-Game UI.");
            return null;
        }
        InventoryUI ui = Instantiate(prefab);
        ui.name = "Inventory UI";
        DontDestroyOnLoad(ui.gameObject);

        Transform root = ui.transform;
        Crosshair.Ensure(root);
        CombatHUD.Ensure(root);
        SeatControlsHUD.Ensure(root);
        GameHUD.Ensure(root);
        PartSettingsPanel.Ensure(root);
        PartMenuPanel.Ensure(root);

        ui.Bind(inventorySystem);
        return ui;
    }

    /// <summary>
    /// Tears down the whole gameplay UI when the owning player leaves the world. It
    /// survives scene swaps, so nothing else would.
    ///
    /// The EventSystem is deliberately left alone: the main menu needs it.
    /// </summary>
    public static void DestroyUI()
    {
        if (Instance != null) Destroy(Instance.gameObject);
        Instance = null;

        // The chest window is its own canvas and would otherwise come back into the
        // next world still pointing at a container that no longer exists.
        if (ContainerUI.Instance != null) ContainerUI.Instance.DestroyWindow();

        InventorySlotUI.SetHoveredSlot(null);
    }

    public static void EnsureEventSystem()
    {
        if (FindFirstObjectByType<EventSystem>() == null)
        {
            GameObject go = new GameObject("EventSystem",
                typeof(EventSystem), typeof(InputSystemUIInputModule));
            DontDestroyOnLoad(go);
        }
    }

    // ── Lifecycle ─────────────────────────────────────────────────────────────
    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;

        closeButton.onClick.AddListener(() => SetInventoryOpen(false));
        sortButton.onClick.AddListener(OnSortClicked);
        searchInput.onValueChanged.AddListener(OnSearchChanged);
        for (int i = 0; i < tabs.Length; i++) { int n = i; tabs[i].onClick.AddListener(() => SetActiveTab(n)); }
    }

    private void OnEnable()  => CreativeMode.LocalStateChanged += OnCreativeChanged;
    private void OnDisable() => CreativeMode.LocalStateChanged -= OnCreativeChanged;

    private void OnDestroy()
    {
        if (inventory != null)
        {
            inventory.Changed               -= RefreshAll;
            inventory.CursorStackChanged    -= RefreshCursorItem;
            inventory.SelectedHotbarChanged -= RefreshSelection;
            inventory.CapacityChanged       -= OnCapacityChanged;
        }
        if (Instance == this) Instance = null;
    }

    private void Update()
    {
        if (WasTogglePressed()) SetInventoryOpen(!IsOpen);

        // The cursor ghost outlives this window: the chest window can be open
        // while this one is not, and the stack has to stay under the pointer.
        RefreshCursorPosition();

        if (!IsOpen) return;

        RefreshHoveredSlot();
        HandlePointerActions();

        if (UIEscape.TryConsume())
        {
            if (searchInput != null && searchInput.isFocused) searchInput.DeactivateInputField();
            else SetInventoryOpen(false);
        }
    }

    private void Bind(InventorySystem source)
    {
        inventory = source;
        slotUis   = new InventorySlotUI[InventorySystem.TotalSlotCount];

        BuildSlots();

        inventory.Changed               += RefreshAll;
        inventory.CursorStackChanged    += RefreshCursorItem;
        inventory.SelectedHotbarChanged += RefreshSelection;
        inventory.CapacityChanged       += OnCapacityChanged;

        SetInventoryOpen(false);
        RefreshAll();
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Slots
    // ══════════════════════════════════════════════════════════════════════════

    private void BuildSlots()
    {
        for (int i = 0; i < InventorySystem.HotbarSlotCount; i++)
            slotUis[i] = InventorySlotUI.Build($"Hotbar {i}", hotbarSlots, hotbarCell,
                SlotKind.Player, i, idx => inventory.GetSlot(idx));

        upgradeUi = InventorySlotUI.Build("Upgrade Socket", upgradeHolder, cell, SlotKind.Upgrade, 0, _ => null);
        upgradeUi.RectTransform.anchorMin = Vector2.zero;
        upgradeUi.RectTransform.anchorMax = Vector2.one;
        upgradeUi.RectTransform.offsetMin = upgradeUi.RectTransform.offsetMax = Vector2.zero;

        RebuildBackpackSlots();
        ResizeBoard();
    }

    /// <summary>Slots the grid shows as locked: the rows the next upgrade opens.</summary>
    private static int LockedSlots
    {
        get
        {
            BackpackTier? next = BackpackUpgrades.NextTierAfter(InventorySystem.Tier);
            return next == null ? 0 : Mathf.Max(0, BackpackUpgrades.SlotsFor(next.Value) - InventorySystem.UnlockedBackpackSlots);
        }
    }

    /// <summary>Board height follows the number of rows; everything inside is anchored to it.</summary>
    private void ResizeBoard()
    {
        int rows = CreativeBrowsing ? creativeRows
                 : Mathf.CeilToInt((InventorySystem.UnlockedBackpackSlots + LockedSlots) / (float)Columns);
        float height = Mathf.Min(roomForBoard, chrome + UIKit.RowsHeight(rows, cell, gap));
        board.sizeDelta = new Vector2(board.sizeDelta.x, height);
        board.anchoredPosition = new Vector2(board.anchoredPosition.x, -Mathf.Max(30f, (roomForBoard - height) * 0.5f));
    }

    private void RebuildBackpackSlots()
    {
        int unlocked = InventorySystem.UnlockedBackpackSlots;
        if (builtSlots == unlocked) return;
        builtSlots = unlocked;

        RectTransform content = backpackGrid.content;
        for (int i = content.childCount - 1; i >= 0; i--)
        {
            // Out of the grid now, not at the end of the frame, or it is laid out twice.
            GameObject old = content.GetChild(i).gameObject;
            old.transform.SetParent(null, false);
            Destroy(old);
        }

        int start = InventorySystem.HotbarSlotCount;
        for (int i = start; i < slotUis.Length; i++)
            slotUis[i] = i < start + unlocked
                ? InventorySlotUI.Build($"Slot {i}", content, cell, SlotKind.Player, i, idx => inventory.GetSlot(idx))
                : null;

        for (int i = 0; i < LockedSlots; i++)
            InventorySlotUI.Build($"Locked {i}", content, cell, SlotKind.Upgrade, -1, null).SetLocked(true);
    }

    private void RebuildCreativeSlots()
    {
        CreativeCatalog.Filter(TabCategories[activeTabIndex], filterText);
        int want = CreativeCatalog.Count;

        // Grow the pool; never shrink it. Destroying and recreating a hundred
        // slots on every keystroke in the search box is what makes a filter feel
        // laggy — extra slots just get switched off.
        while (creativeUis.Count < want)
        {
            int index = creativeUis.Count;
            creativeUis.Add(InventorySlotUI.Build($"Cat {index}", creativeGrid.content, cell,
                SlotKind.Creative, index, CreativeCatalog.StackAt));
        }

        for (int i = 0; i < creativeUis.Count; i++)
        {
            bool used = i < want;
            creativeUis[i].gameObject.SetActive(used);
            if (used) creativeUis[i].Refresh();
        }
    }

    private void RefreshUpgradeSocket()
    {
        BackpackTier? pending = CreativeBrowsing ? null : InventorySystem.Local?.PendingUpgrade;
        bool show = pending != null;
        if (upgradeBox.activeSelf != show) upgradeBox.SetActive(show);
        if (!show) return;

        int more = (BackpackUpgrades.SlotsFor(pending.Value) - InventorySystem.UnlockedBackpackSlots) / Columns;
        upgradeHint.text = $"Drop {(pending == BackpackTier.Iron ? "an" : "a")} {BackpackUpgrades.NameFor(pending.Value)} here for {more} more rows";
    }

    /// <summary>Hidden while a seat's switches take over the number keys.</summary>
    public void SetHotbarVisible(bool visible)
    {
        if (hotbarRoot != null && hotbarRoot.gameObject.activeSelf != visible) hotbarRoot.gameObject.SetActive(visible);
    }

    /// <summary>The hotbar slot under the pointer. The chest window uses it: the hotbar stays on screen there.</summary>
    public InventorySlotUI HotbarSlotAt(Vector2 screenPoint)
    {
        if (slotUis == null) return null;
        for (int i = 0; i < InventorySystem.HotbarSlotCount; i++)
            if (slotUis[i] != null && slotUis[i].gameObject.activeInHierarchy &&
                RectTransformUtility.RectangleContainsScreenPoint(slotUis[i].RectTransform, screenPoint))
                return slotUis[i];
        return null;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Open / close
    // ══════════════════════════════════════════════════════════════════════════

    public void SetInventoryOpen(bool open)
    {
        // The chest window owns the screen while it is up; opening the backpack
        // on top of it would be two grids sharing one cursor stack.
        if (open && ContainerUI.IsOpen) return;

        board.gameObject.SetActive(open);
        shade.SetActive(open);
        inventory.SetInventoryOpen(open);

        if (!open)
        {
            InventorySlotUI.SetHoveredSlot(null);
            if (searchInput != null) searchInput.SetTextWithoutNotify("");
            filterText = "";
            SetActiveTab(0);
        }
        else
        {
            ApplyCreativeMode();
        }

        RefreshCursorItem();
        if (open) ApplyFilter();
    }

    private void OnCreativeChanged()
    {
        if (IsOpen) ApplyCreativeMode();
    }

    private void ApplyCreativeMode()
    {
        bool creative = CreativeBrowsing;

        backpackGrid.area.gameObject.SetActive(!creative);
        creativeGrid.area.gameObject.SetActive(creative);
        titleText.text = creative ? "Creative" : "Backpack";
        sortButton.gameObject.SetActive(!creative);
        RefreshUpgradeSocket();

        InventorySlotUI.SetHoveredSlot(null);

        if (creative) RebuildCreativeSlots();
        else          ApplyFilter();

        ResizeBoard();
    }

    private void OnCapacityChanged()
    {
        RebuildBackpackSlots();
        ResizeBoard();
        RefreshAll();
    }

    // ── Tab / search / sort ───────────────────────────────────────────────────
    private void SetActiveTab(int index)
    {
        activeTabIndex = index;
        for (int i = 0; i < tabImages.Length; i++)
            tabImages[i].sprite = i == index ? tabActiveSprite : tabSprite;

        if (CreativeBrowsing) RebuildCreativeSlots();
        else                  ApplyFilter();
    }

    private void OnSearchChanged(string value)
    {
        filterText = value;
        if (CreativeBrowsing) RebuildCreativeSlots();
        else                  ApplyFilter();
    }

    private void ApplyFilter()
    {
        if (slotUis == null || CreativeBrowsing) return;

        string lower = filterText.ToLowerInvariant();
        ItemCategory[] cats = TabCategories[activeTabIndex];

        for (int i = InventorySystem.HotbarSlotCount; i < slotUis.Length; i++)
        {
            if (slotUis[i] == null) continue;

            ItemStack stack = inventory.GetSlot(i);
            bool hasItem = stack?.item != null && stack.amount > 0;
            bool passesTab = !hasItem || cats == null || System.Array.IndexOf(cats, stack.item.category) >= 0;
            bool passesSearch = !hasItem || string.IsNullOrEmpty(lower)
                || (stack.item.itemName ?? "").ToLowerInvariant().Contains(lower);

            slotUis[i].SetFiltered(!passesTab || !passesSearch);
        }
    }

    // ── Sort / consolidate ────────────────────────────────────────────────────
    private void OnSortClicked()
    {
        if (CreativeBrowsing) return;

        ConsolidateBackpack();

        currentSort = currentSort switch
        {
            SortMode.None        => SortMode.NameAsc,
            SortMode.NameAsc     => SortMode.NameDesc,
            SortMode.NameDesc    => SortMode.CategoryAsc,
            SortMode.CategoryAsc => SortMode.None,
            _                    => SortMode.None
        };

        sortLabel.text = currentSort switch
        {
            SortMode.NameAsc     => "A to Z",
            SortMode.NameDesc    => "Z to A",
            SortMode.CategoryAsc => "By kind",
            _                    => "Sort"
        };

        if (currentSort != SortMode.None) ApplySort();
    }

    private void ConsolidateBackpack()
    {
        int start = InventorySystem.HotbarSlotCount;
        int count = InventorySystem.UnlockedSlotCount - start;
        if (count <= 0) return;

        var totals = new Dictionary<ItemDefinition, int>();
        for (int i = 0; i < count; i++)
        {
            ItemStack s = inventory.GetSlot(start + i);
            if (s?.item == null || s.amount <= 0) continue;
            totals.TryGetValue(s.item, out int had);
            totals[s.item] = had + s.amount;
        }

        var consolidated = new List<ItemStack>();
        foreach (var kv in totals)
        {
            int remaining = kv.Value;
            while (remaining > 0)
            {
                int take = Mathf.Min(kv.Key.MaxStack, remaining);
                consolidated.Add(new ItemStack(kv.Key, take));
                remaining -= take;
            }
        }

        while (consolidated.Count < count) consolidated.Add(null);
        inventory.SetBackpackSlots(consolidated.ToArray());
    }

    private void ApplySort()
    {
        int start = InventorySystem.HotbarSlotCount;
        int count = InventorySystem.UnlockedSlotCount - start;
        if (count <= 0) return;

        ItemStack[] stacks = new ItemStack[count];
        for (int i = 0; i < count; i++) stacks[i] = inventory.GetSlot(start + i);

        IEnumerable<ItemStack> ordered = currentSort switch
        {
            SortMode.NameAsc     => stacks.OrderBy(s => s?.item == null ? 1 : 0)
                                          .ThenBy(s => s?.item?.itemName),
            SortMode.NameDesc    => stacks.OrderBy(s => s?.item == null ? 1 : 0)
                                          .ThenByDescending(s => s?.item?.itemName),
            SortMode.CategoryAsc => stacks.OrderBy(s => s?.item == null ? 1 : 0)
                                          .ThenBy(s => (int)(s?.item?.category ?? 0))
                                          .ThenBy(s => s?.item?.itemName),
            _                    => stacks
        };

        inventory.SetBackpackSlots(ordered.ToArray());
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Interactions
    // ══════════════════════════════════════════════════════════════════════════

    private void HandlePointerActions()
    {
        if (Mouse.current == null) return;

        InventorySlotUI hovered = InventorySlotUI.HoveredSlot;
        if (hovered == null || hovered.IsLocked) return;

        bool left  = Mouse.current.leftButton.wasPressedThisFrame;
        bool right = Mouse.current.rightButton.wasPressedThisFrame;
        if (!left && !right) return;

        bool shift = Keyboard.current != null &&
            (Keyboard.current.leftShiftKey.isPressed || Keyboard.current.rightShiftKey.isPressed);

        switch (hovered.Kind)
        {
            case SlotKind.Creative:
                // Holding something: clicking the catalogue puts it back,
                // instead of swapping it for the item that was clicked.
                if (inventory.CursorStack?.item != null) CreativeMode.Instance?.RequestDiscardCursor();
                else CreativeMode.Instance?.RequestGrant(CreativeCatalog.At(hovered.SlotIndex));
                break;

            case SlotKind.Upgrade:
                if (left) inventory.HandleUpgradeClick(0);
                break;

            case SlotKind.Player:
                if (left && shift) inventory.HandleShiftClick(hovered.SlotIndex);
                else if (left)     inventory.HandleLeftClick(hovered.SlotIndex);
                else if (right)    inventory.HandleRightClick(hovered.SlotIndex);
                break;
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Refresh
    // ══════════════════════════════════════════════════════════════════════════

    private void RefreshAll()
    {
        if (slotUis == null) return;
        foreach (var s in slotUis) s?.Refresh();

        RefreshUpgradeSocket();
        RefreshSelection(inventory.SelectedHotbarIndex);
        RefreshCursorItem();

        if (CreativeBrowsing) { if (IsOpen) RebuildCreativeSlots(); }
        else                  ApplyFilter();
    }

    private void RefreshSelection(int sel)
    {
        if (slotUis == null) return;
        for (int i = 0; i < InventorySystem.HotbarSlotCount; i++)
            slotUis[i]?.SetSelected(i == sel);
    }

    private void RefreshHoveredSlot()
    {
        if (slotUis == null || Mouse.current == null) return;

        Vector2 mp = Mouse.current.position.ReadValue();
        InventorySlotUI hovered = null;

        foreach (var slot in slotUis)
        {
            if (slot == null || !slot.gameObject.activeInHierarchy) continue;
            if (!RectTransformUtility.RectangleContainsScreenPoint(slot.RectTransform, mp)) continue;

            // A scrolled-away slot's rect can still contain the pointer even
            // though the mask has clipped it off screen.
            bool inBackpack = slot.SlotIndex >= InventorySystem.HotbarSlotCount;
            if (inBackpack && backpackGrid.area != null
                && backpackGrid.area.gameObject.activeInHierarchy
                && !backpackGrid.Contains(mp))
                continue;

            hovered = slot;
            break;
        }

        if (hovered == null && upgradeUi != null && upgradeUi.gameObject.activeInHierarchy &&
            RectTransformUtility.RectangleContainsScreenPoint(upgradeUi.RectTransform, mp))
            hovered = upgradeUi;

        if (hovered == null && CreativeBrowsing && creativeGrid.Contains(mp))
        {
            foreach (var slot in creativeUis)
            {
                if (slot == null || !slot.gameObject.activeInHierarchy) continue;
                if (RectTransformUtility.RectangleContainsScreenPoint(slot.RectTransform, mp))
                { hovered = slot; break; }
            }
        }

        InventorySlotUI.SetHoveredSlot(hovered);
    }

    private void RefreshCursorPosition()
    {
        if (cursorItem == null || Mouse.current == null) return;
        if (!cursorItem.gameObject.activeSelf) return;

        RectTransformUtility.ScreenPointToLocalPointInRectangle(
            transform as RectTransform, Mouse.current.position.ReadValue(), null, out Vector2 lp);

        cursorItem.anchoredPosition = lp + new Vector2(14f, -14f);
    }

    private void RefreshCursorItem()
    {
        if (cursorItem == null) return;

        ItemStack stack = inventory.CursorStack;
        bool visible = (IsOpen || ContainerUI.IsOpen) && stack?.item != null && stack.amount > 0;

        cursorItem.gameObject.SetActive(visible);
        if (!visible) return;

        if (stack.item.icon != null)
        {
            cursorIcon.enabled = true;
            cursorIcon.sprite = stack.item.icon;
            cursorIcon.type = Image.Type.Simple;
            cursorIcon.preserveAspect = true;
            cursorIcon.color = Color.white;
            cursorLabel.text = string.Empty;
        }
        else
        {
            Color c = InventorySlotUI.GetCategoryColor(stack.item.category);
            cursorIcon.enabled = true;
            cursorIcon.sprite = UIKit.Rounded;
            cursorIcon.type = Image.Type.Sliced;
            cursorIcon.preserveAspect = false;
            cursorIcon.color = new Color(c.r * 0.6f, c.g * 0.6f, c.b * 0.6f, 1f);
            cursorLabel.text = InventorySlotUI.GetFallbackLabel(stack.item);
        }
        cursorAmount.text  = stack.amount > 1 ? InventorySlotUI.Abbreviate(stack.amount) : string.Empty;

        cursorItem.SetAsLastSibling();
        RefreshCursorPosition();
    }

    private bool WasTogglePressed()
    {
        if (Keyboard.current == null || LaptopUI.IsOpen) return false;
        if (searchInput != null && searchInput.isFocused) return false;
        if (ContainerUI.IsOpen) return false;
        if (PauseMenu.IsOpen) return false;
        return Keyboard.current.tabKey.wasPressedThisFrame;
    }
}
