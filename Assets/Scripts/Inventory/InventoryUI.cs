// Scripts/Inventory/InventoryUI.cs
//
// The backpack window (I), the hotbar, and the thing stuck to your cursor.
//
// ── THE GRID FITS ITSELF ──────────────────────────────────────────────────────
//
// Every unlocked slot is on screen at once whenever they fit. The panel and the
// scroll viewport are both sized from the row count, and the scrollbar only
// exists past MaxVisibleRows. A fixed three-row viewport meant a 30-slot pack
// scrolled to show slots it had room for, which is the one thing a scrollbar
// should never do.
//
// ── ONE UPGRADE SOCKET, ON THE RIGHT ──────────────────────────────────────────
//
// Sits beside the grid, is spent when used, and disappears entirely once the
// pack is maxed. See BackpackUpgrades for why it consumes the item.
//
// ── THE DESCRIPTION IS NOT IN HERE ────────────────────────────────────────────
//
// It is ItemInfoPanel, on its own canvas, pinned to the left of the screen, and
// it reads InventorySlotUI.HoveredSlot rather than being told anything. That is
// what lets the chest window have a description without owning one.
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

    // ── Grid metrics ──────────────────────────────────────────────────────────
    private const int   Columns = BackpackUpgrades.Columns;
    private const float CellW   = 74f;
    private const float CellH   = 74f;
    private const float GapX    = 8f;
    private const float GapY    = 8f;

    /// <summary>Past this the grid scrolls. Seven rows is the fully upgraded pack.</summary>
    private const int MaxVisibleRows = 7;

    /// <summary>Rows the creative catalogue shows before scrolling.</summary>
    private const int CreativeRows = 6;

    private const float PadX      = 34f;   // panel edge → grid
    private const float HeaderH   = 108f;  // panel top → grid
    private const float FooterH   = 30f;   // grid bottom → panel bottom
    private const float SocketGap = 22f;   // grid right → upgrade socket

    private static readonly Vector2 AncTL = UIKit.TL;
    private static readonly Vector2 AncTR = UIKit.TR;
    private static readonly Vector2 AncC  = UIKit.C;

    // ── Tab → category mapping ────────────────────────────────────────────────
    private static readonly string[] TabLabels =
        { "ALL", "TOOLS", "BLOCKS", "INTERACTIVE", "PARTS", "CONSUMABLE" };

    private static readonly ItemCategory?[] TabCategories =
    {
        null,
        ItemCategory.Tool,
        ItemCategory.Block,
        ItemCategory.Interactive,
        ItemCategory.Part,
        ItemCategory.Consumable,
    };

    // ── Runtime references ────────────────────────────────────────────────────
    private InventorySystem   inventory;
    private InventorySlotUI[] slotUis;
    private InventorySlotUI   upgradeUi;
    private RectTransform     upgradeHolder;
    private Text              upgradeHint;
    private readonly List<InventorySlotUI> creativeUis = new();

    private GameObject    screenShade;
    private RectTransform inventoryPanel;
    private RectTransform cursorItem;
    private Image         cursorIcon;
    private Text          cursorLabel;
    private Text          cursorAmount;

    private UIKit.GridView backpackGrid;
    private UIKit.GridView creativeGrid;
    private Text           creativeHeading;

    private RectTransform backpackContent => backpackGrid.content;
    private RectTransform creativeContent => creativeGrid.content;

    private int builtRows = -1;

    // Filter / sort
    private int        activeTabIndex = 0;
    private string     filterText     = "";
    private Image[]    tabImages;
    private Text[]     tabTexts;
    private Text       sortIconText;
    private InputField searchInput;

    private enum SortMode { None, NameAsc, NameDesc, CategoryAsc }
    private SortMode currentSort = SortMode.None;

    private Sprite slotNormalSprite;
    private Sprite slotHoverSprite;
    private Sprite slotSelectedSprite;

    public bool IsOpen => inventoryPanel != null && inventoryPanel.gameObject.activeSelf;

    private bool CreativeBrowsing => CreativeMode.IsActiveLocally;

    private static float GridW => UIKit.GridWidth(Columns, CellW, GapX);

    // ── Factory ───────────────────────────────────────────────────────────────
    public static InventoryUI Create(InventorySystem inventorySystem)
    {
        EnsureEventSystem();

        GameObject root = new GameObject("Inventory UI",
            typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));

        Canvas canvas = root.GetComponent<Canvas>();
        canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 50;

        CanvasScaler scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode         = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight  = 1f;

        InventoryUI ui = root.AddComponent<InventoryUI>();
        ui.Bind(inventorySystem);
        DontDestroyOnLoad(root);

        Crosshair.Ensure(root.transform);
        CombatHUD.Ensure(root.transform);
        SeatControlsHUD.Ensure(root.transform);
        PartSettingsPanel.Ensure(root.transform);

        ItemInfoPanel.Create();
        return ui;
    }

    /// <summary>
    /// Tears down the whole persistent gameplay UI. The counterpart of
    /// <see cref="Create"/>, called from PlayerInventory.OnStopClient when the
    /// owning player leaves the world.
    ///
    /// This exists because Create marks the canvas DontDestroyOnLoad — correct,
    /// since the UI has to survive FishNet's scene swaps mid-session — and until
    /// there was a way to LEAVE a world, nothing ever needed to take it down
    /// again. Quitting to the main menu therefore left the hotbar floating over
    /// the menu, and re-entering a world reused a stale window still bound to
    /// the previous player.
    ///
    /// The EventSystem is deliberately left alone: it is also
    /// DontDestroyOnLoad, but the main menu needs it to receive clicks.
    /// </summary>
    public static void DestroyUI()
    {
        if (Instance != null) Destroy(Instance.gameObject);
        Instance = null;

        // Created alongside this window (and by ContainerUI), so it goes with it.
        if (ItemInfoPanel.Instance != null) Destroy(ItemInfoPanel.Instance.gameObject);

        // The chest window is its own DontDestroyOnLoad canvas and would
        // otherwise come back into the next world still pointing at a container
        // that no longer exists.
        if (ContainerUI.Instance != null) Destroy(ContainerUI.Instance.gameObject);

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

        slotNormalSprite   = UIKit.LoadSprite("UI/SlotNormal");
        slotHoverSprite    = UIKit.LoadSprite("UI/SlotHover");
        slotSelectedSprite = UIKit.LoadSprite("UI/SlotSelected");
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

        BuildLayout();

        inventory.Changed               += RefreshAll;
        inventory.CursorStackChanged    += RefreshCursorItem;
        inventory.SelectedHotbarChanged += RefreshSelection;
        inventory.CapacityChanged       += OnCapacityChanged;

        SetInventoryOpen(false);
        RefreshAll();
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Layout
    // ══════════════════════════════════════════════════════════════════════════

    private void BuildLayout()
    {
        RectTransform root = transform as RectTransform;

        screenShade = UIKit.Img("Shade", root, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero,
            new Color(0f, 0f, 0f, 0.42f), false).gameObject;

        inventoryPanel = UIKit.Img("Backpack", root, AncC, AncC,
            new Vector2(PanelWidth(), 400f), new Vector2(0f, 40f), UIKit.PanelBg, true);

        BuildHeader(inventoryPanel);
        BuildTabs(inventoryPanel);
        BuildGridArea(inventoryPanel);
        BuildUpgradeSocket(inventoryPanel);
        BuildHotbar(root);
        BuildCursorItem(root);

        ResizePanel();
    }

    /// <summary>Grid, gutters, and room for the socket column on the right.</summary>
    private static float PanelWidth() =>
        GridW + UIKit.BarSpace + PadX * 2f + SocketGap + CellW;

    /// <summary>
    /// Sizes the panel and the scroll viewport to the rows actually unlocked.
    ///
    /// This is the whole "show them all at once" rule: viewport height is the
    /// real row count, capped, so the scrollbar appears only when the rows will
    /// genuinely not fit.
    /// </summary>
    private void ResizePanel()
    {
        int slots = CreativeBrowsing ? CreativeRows * Columns : InventorySystem.UnlockedBackpackSlots;
        int rows  = Mathf.Max(1, Mathf.CeilToInt(slots / (float)Columns));
        int shown = Mathf.Min(rows, CreativeBrowsing ? CreativeRows : MaxVisibleRows);

        float gridH  = UIKit.GridHeight(shown * Columns, Columns, CellH, GapY);
        float panelH = HeaderH + gridH + FooterH;

        inventoryPanel.sizeDelta = new Vector2(PanelWidth(), panelH);

        // Sizing the AREA moves the viewport and its bar together.
        Vector2 gridSize = new Vector2(GridW, gridH);
        Vector2 gridPos  = new Vector2(PadX + (GridW + UIKit.BarSpace) * 0.5f, -HeaderH - gridH * 0.5f);

        backpackGrid.SetGridSize(gridSize);
        backpackGrid.SetPosition(gridPos);
        creativeGrid.SetGridSize(gridSize);
        creativeGrid.SetPosition(gridPos);
        if (upgradeHolder != null)
            upgradeHolder.anchoredPosition = new Vector2(-(PadX + CellW * 0.5f), -HeaderH - CellH * 0.5f);
    }

    // ── Header ────────────────────────────────────────────────────────────────
    private void BuildHeader(RectTransform p)
    {
        UIKit.Img("Accent", p, AncTL, AncTL, new Vector2(4f, 30f), new Vector2(PadX, -34f),
            UIKit.Gold, false);

        UIKit.Txt("Title", p, "BACKPACK", 22, FontStyle.Bold, TextAnchor.MiddleLeft,
            AncTL, AncTL, new Vector2(300f, 34f), new Vector2(PadX + 162f, -34f)).color = Color.white;

        var sortRect = UIKit.Img("Sort Button", p, AncTR, AncTR, new Vector2(54f, 36f),
            new Vector2(-(PadX + 300f), -34f), new Color(0.13f, 0.13f, 0.14f, 1f), true);

        sortIconText = UIKit.Txt("Sort Icon", sortRect, "↕", 18, FontStyle.Bold, TextAnchor.MiddleCenter,
            Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        sortIconText.color = UIKit.Muted;

        UIKit.AddClick(sortRect.gameObject, OnSortClicked);

        BuildSearchBar(p);
    }

    private void BuildSearchBar(RectTransform p)
    {
        var searchRect = UIKit.Img("Search", p, AncTR, AncTR, new Vector2(260f, 36f),
            new Vector2(-(PadX + 130f), -34f), new Color(0.05f, 0.05f, 0.055f, 1f), true);

        var phRect = UIKit.Rect("Placeholder", searchRect, Vector2.zero, Vector2.one,
            new Vector2(-24f, -6f), Vector2.zero);
        var ph = phRect.gameObject.AddComponent<Text>();
        ph.font = UIKit.Font;
        ph.text = "Search...";
        ph.fontSize = 15;
        ph.fontStyle = FontStyle.Italic;
        ph.color = new Color(0.45f, 0.45f, 0.47f);
        ph.alignment = TextAnchor.MiddleLeft;
        ph.raycastTarget = false;

        var txtRect = UIKit.Rect("Text", searchRect, Vector2.zero, Vector2.one,
            new Vector2(-24f, -6f), Vector2.zero);
        var txt = txtRect.gameObject.AddComponent<Text>();
        txt.font = UIKit.Font;
        txt.fontSize = 15;
        txt.color = Color.white;
        txt.alignment = TextAnchor.MiddleLeft;
        txt.supportRichText = false;

        searchInput = searchRect.gameObject.AddComponent<InputField>();
        searchInput.textComponent = txt;
        searchInput.placeholder   = ph;
        searchInput.targetGraphic = searchRect.GetComponent<Image>();
        searchInput.transition    = Selectable.Transition.None;
        searchInput.onValueChanged.AddListener(OnSearchChanged);
    }

    // ── Tabs ──────────────────────────────────────────────────────────────────
    private void BuildTabs(RectTransform p)
    {
        tabImages = new Image[TabLabels.Length];
        tabTexts  = new Text[TabLabels.Length];

        // Laid out by a layout group rather than by the hand-measured x-offsets
        // the old version used. Those were tuned to a background image that the
        // panel no longer has a fixed size for, so they drifted the moment the
        // panel started resizing itself.
        var row = UIKit.Rect("Tabs", p, AncTL, AncTL,
            new Vector2(GridW, 30f), new Vector2(PadX + GridW * 0.5f, -74f));

        var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 6f;
        layout.childAlignment = TextAnchor.MiddleLeft;
        layout.childControlWidth = layout.childControlHeight = false;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;

        for (int i = 0; i < TabLabels.Length; i++)
        {
            int captured = i;
            float w = 26f + TabLabels[i].Length * 8.4f;

            var tab = UIKit.Img($"Tab {TabLabels[i]}", row, AncC, AncC,
                new Vector2(w, 28f), Vector2.zero,
                i == 0 ? UIKit.Gold : new Color(0.13f, 0.13f, 0.14f, 1f), true);

            tabImages[i] = tab.GetComponent<Image>();

            tabTexts[i] = UIKit.Txt("Label", tab, TabLabels[i], 12, FontStyle.Bold,
                TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            tabTexts[i].color = i == 0 ? new Color(0.08f, 0.08f, 0.08f) : new Color(0.70f, 0.70f, 0.72f);

            UIKit.AddClick(tab.gameObject, () => SetActiveTab(captured));
        }
    }

    // ── Grid ──────────────────────────────────────────────────────────────────
    private void BuildGridArea(RectTransform p)
    {
        backpackGrid = UIKit.ScrollGrid("Backpack Slots", p, AncTL, AncTL,
            new Vector2(GridW, CellH), Vector2.zero,
            new Vector2(CellW, CellH), new Vector2(GapX, GapY), Columns);

        creativeGrid = UIKit.ScrollGrid("Creative Slots", p, AncTL, AncTL,
            new Vector2(GridW, CellH), Vector2.zero,
            new Vector2(CellW, CellH), new Vector2(GapX, GapY), Columns);

        creativeHeading = UIKit.Txt("Creative Heading", p, "ALL ITEMS", 12, FontStyle.Bold,
            TextAnchor.MiddleRight, AncTR, AncTR, new Vector2(240f, 20f),
            new Vector2(-(PadX + 120f), -74f));
        creativeHeading.color = new Color(0.55f, 1f, 0.6f);

        creativeGrid.area.gameObject.SetActive(false);
        creativeHeading.gameObject.SetActive(false);

        RebuildBackpackSlots();
    }

    /// <summary>
    /// (Re)creates the player's backpack slots. Only the UNLOCKED ones exist —
    /// locked rows are not drawn dimmed any more, because the pack no longer
    /// shrinks and an upgrade adds rows rather than revealing them.
    /// </summary>
    private void RebuildBackpackSlots()
    {
        int unlocked = InventorySystem.UnlockedBackpackSlots;
        int rows = Mathf.CeilToInt(unlocked / (float)Columns);
        if (builtRows == rows && backpackContent.childCount > 0) return;
        builtRows = rows;

        for (int i = backpackContent.childCount - 1; i >= 0; i--)
            Destroy(backpackContent.GetChild(i).gameObject);

        int start = InventorySystem.HotbarSlotCount;
        for (int i = start; i < start + unlocked && i < slotUis.Length; i++)
            slotUis[i] = InventorySlotUI.Build($"Slot {i}", backpackContent, new Vector2(CellW, CellH),
                SlotKind.Player, i, idx => inventory.GetSlot(idx),
                slotNormalSprite, slotHoverSprite, slotSelectedSprite);

        // Anything past the unlocked range has no widget at all.
        for (int i = start + unlocked; i < slotUis.Length; i++) slotUis[i] = null;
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
            creativeUis.Add(InventorySlotUI.Build($"Cat {index}", creativeContent,
                new Vector2(CellW, CellH), SlotKind.Creative, index, CreativeCatalog.StackAt,
                slotNormalSprite, slotHoverSprite, slotSelectedSprite));
        }

        for (int i = 0; i < creativeUis.Count; i++)
        {
            bool used = i < want;
            creativeUis[i].gameObject.SetActive(used);
            if (used) creativeUis[i].Refresh();
        }
    }

    // ── Upgrade socket ────────────────────────────────────────────────────────
    private void BuildUpgradeSocket(RectTransform p)
    {
        upgradeHolder = UIKit.Rect("Upgrade", p, AncTR, AncTR,
            new Vector2(CellW, CellH + 26f), Vector2.zero);

        var layout = upgradeHolder.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.spacing = 4f;
        layout.childAlignment = TextAnchor.UpperCenter;
        layout.childControlWidth = layout.childControlHeight = false;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;

        upgradeUi = InventorySlotUI.Build("Upgrade Socket", upgradeHolder, new Vector2(CellW, CellH),
            SlotKind.Upgrade, 0, _ => null, slotNormalSprite, slotHoverSprite, slotSelectedSprite);

        upgradeHint = UIKit.Txt("Hint", upgradeHolder, string.Empty, 10, FontStyle.Bold,
            TextAnchor.UpperCenter, AncC, AncC, new Vector2(CellW, 18f), Vector2.zero);
        upgradeHint.color = UIKit.Dim;

        // A glyph in the empty socket, so it reads as "something goes here"
        // rather than as a slot that refuses everything for no stated reason.
        var mark = UIKit.Txt("Mark", upgradeUi.RectTransform, "+", 30, FontStyle.Bold,
            TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        mark.color = new Color(1f, 1f, 1f, 0.16f);
    }

    private void RefreshUpgradeSocket()
    {
        if (upgradeHolder == null) return;

        BackpackTier? pending = InventorySystem.Local?.PendingUpgrade;
        bool show = pending != null;

        if (upgradeHolder.gameObject.activeSelf != show)
            upgradeHolder.gameObject.SetActive(show);

        if (!show) return;

        upgradeHint.text  = BackpackUpgrades.HintFor(InventorySystem.Tier);
        upgradeHint.color = BackpackUpgrades.ColorFor(pending.Value) * new Color(1f, 1f, 1f, 0.85f);
    }

    // ── Hotbar ────────────────────────────────────────────────────────────────
    private RectTransform hotbarRoot;

    /// <summary>Hidden while a seat's switches take over the number keys.</summary>
    public void SetHotbarVisible(bool visible)
    {
        if (hotbarRoot != null && hotbarRoot.gameObject.activeSelf != visible) hotbarRoot.gameObject.SetActive(visible);
    }

    private void BuildHotbar(RectTransform root)
    {
        var hotbar = hotbarRoot = UIKit.Rect("Hotbar", root,
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(GridW, CellH + 8f), new Vector2(0f, 22f));
        hotbar.pivot = new Vector2(0.5f, 0f);

        var layout = hotbar.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = GapX;
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.childControlWidth = layout.childControlHeight = false;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;

        for (int i = 0; i < InventorySystem.HotbarSlotCount; i++)
            slotUis[i] = InventorySlotUI.Build($"Hotbar {i}", hotbar, new Vector2(CellW, CellH),
                SlotKind.Player, i, idx => inventory.GetSlot(idx),
                slotNormalSprite, slotHoverSprite, slotSelectedSprite);
    }

    // ── Cursor item ───────────────────────────────────────────────────────────
    private void BuildCursorItem(RectTransform root)
    {
        // Anchored at the CENTRE, matching ScreenPointToLocalPointInRectangle,
        // which measures from the rect's pivot. Anchoring bottom-left and
        // positioning from the centre is what made the ghost trail half a screen
        // behind the pointer.
        cursorItem = UIKit.Img("Cursor Item", root, AncC, AncC, new Vector2(62f, 62f), Vector2.zero,
            new Color(0.08f, 0.08f, 0.09f, 0.92f), true);

        cursorItem.pivot = new Vector2(0.15f, 0.85f);
        cursorItem.SetAsLastSibling();
        cursorItem.GetComponent<Image>().raycastTarget = false;

        cursorIcon  = UIKit.Icon("Icon", cursorItem, new Vector2(46f, 46f), Vector2.zero);
        cursorLabel = UIKit.Txt("Label", cursorItem, string.Empty, 15, FontStyle.Bold,
            TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        cursorAmount = UIKit.Txt("Amount", cursorItem, string.Empty, 15, FontStyle.Bold,
            TextAnchor.LowerRight, Vector2.zero, Vector2.one, new Vector2(-6f, -4f), Vector2.zero);

        cursorItem.gameObject.SetActive(false);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Open / close
    // ══════════════════════════════════════════════════════════════════════════

    public void SetInventoryOpen(bool open)
    {
        // The chest window owns the screen while it is up; opening the backpack
        // on top of it would be two grids sharing one cursor stack.
        if (open && ContainerUI.IsOpen) return;

        inventoryPanel.gameObject.SetActive(open);
        screenShade.SetActive(open);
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
        if (creativeHeading  != null) creativeHeading.gameObject.SetActive(creative);
        if (upgradeHolder    != null) upgradeHolder.gameObject.SetActive(!creative);

        InventorySlotUI.SetHoveredSlot(null);

        if (creative) RebuildCreativeSlots();
        else          { RefreshUpgradeSocket(); ApplyFilter(); }

        ResizePanel();
    }

    private void OnCapacityChanged()
    {
        RebuildBackpackSlots();
        ResizePanel();
        RefreshAll();
    }

    // ── Tab / search / sort ───────────────────────────────────────────────────
    private void SetActiveTab(int index)
    {
        activeTabIndex = index;
        for (int i = 0; i < tabImages.Length; i++)
        {
            bool active = i == index;
            tabImages[i].color = active ? UIKit.Gold : new Color(0.13f, 0.13f, 0.14f, 1f);
            tabTexts[i].color  = active ? new Color(0.08f, 0.08f, 0.08f)
                                        : new Color(0.70f, 0.70f, 0.72f);
        }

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
        ItemCategory? cat = TabCategories[activeTabIndex];

        for (int i = InventorySystem.HotbarSlotCount; i < slotUis.Length; i++)
        {
            if (slotUis[i] == null) continue;

            ItemStack stack = inventory.GetSlot(i);
            bool hasItem = stack?.item != null && stack.amount > 0;
            bool passesTab = !hasItem || cat == null || stack.item.category == cat;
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

        sortIconText.text = currentSort switch
        {
            SortMode.NameAsc     => "A↓",
            SortMode.NameDesc    => "Z↓",
            SortMode.CategoryAsc => "▦",
            _                    => "↕"
        };
        sortIconText.color = currentSort == SortMode.None ? UIKit.Muted : UIKit.Gold;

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
            cursorIcon.color = new Color(c.r * 0.42f, c.g * 0.42f, c.b * 0.42f, 0.95f);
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
        return Keyboard.current.tabKey.wasPressedThisFrame;   // Tab = inventory (Esc is the desktop)
    }
}
