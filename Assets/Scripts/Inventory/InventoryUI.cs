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

    // ── Layout constants (reference resolution 1920×1080) ─────────────────────
    private const float PW = 1220f;   // panel width
    private const float PH = 690f;    // panel height

    // Helper anchors
    private static readonly Vector2 AncTL = new Vector2(0f, 1f); // top-left
    private static readonly Vector2 AncTR = new Vector2(1f, 1f); // top-right
    private static readonly Vector2 AncC  = new Vector2(0.5f, 0.5f);

    // ── Tab → category mapping ────────────────────────────────────────────────
    private static readonly string[] TabLabels =
        { "ALL", "TOOLS", "BLOCKS", "INTERACTIVE", "PARTS", "CONSUMABLE" };

    // x-center of each tab in panel-space (measured from panel LEFT edge)
    private static readonly float[] TabCenterX  = { 90f, 216f, 350f, 506f, 654f, 799f };
    private static readonly float[] TabWidths    = { 108f, 128f, 132f, 172f, 116f, 166f };

    private static readonly ItemCategory?[] TabCategories =
    {
        null,                     // ALL
        ItemCategory.Tool,
        ItemCategory.Block,
        ItemCategory.Interactive,
        ItemCategory.Part,
        ItemCategory.Consumable,
    };

    // ── Runtime references ────────────────────────────────────────────────────
    private InventorySystem  inventory;
    private InventorySlotUI[] slotUis;
    private GameObject        screenShade;
    private RectTransform     inventoryPanel;
    private RectTransform     cursorItem;
    private Image             cursorIcon;
    private Text              cursorLabel;
    private Text              cursorAmount;
    private Text              descriptionName;
    private Text              descriptionCategory;
    private Text              descriptionBody;
    private Text              descriptionStats;

    // Filter / sort
    private int         activeTabIndex = 0;
    private string      filterText     = "";
    private Image[]     tabImages;
    private Text[]      tabTexts;
    private Text        sortIconText;
    private InputField  searchInput;

    private enum SortMode { None, NameAsc, NameDesc, CategoryAsc }
    private SortMode currentSort = SortMode.None;

    // Sprites
    private Sprite roundedSprite;
    private Sprite panelBgSprite;
    private Sprite slotNormalSprite;
    private Sprite slotHoverSprite;
    private Sprite slotSelectedSprite;

    public bool IsOpen => inventoryPanel != null && inventoryPanel.gameObject.activeSelf;

    // ── Factory ───────────────────────────────────────────────────────────────
    public static InventoryUI Create(InventorySystem inventorySystem)
    {
        EnsureEventSystem();

        GameObject root = new GameObject("Inventory UI",
            typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));

        Canvas canvas = root.GetComponent<Canvas>();
        canvas.renderMode  = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 50;

        CanvasScaler scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode        = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight  = 1f; // match height → consistent on all aspect ratios

        InventoryUI ui = root.AddComponent<InventoryUI>();
        ui.Bind(inventorySystem);
        DontDestroyOnLoad(root);
        return ui;
    }

    private static void EnsureEventSystem()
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
        Instance      = this;
        roundedSprite  = CreateRoundedSprite(64, 15);
        panelBgSprite      = LoadSprite("UI/InventoryBackground");
        slotNormalSprite   = LoadSprite("UI/SlotNormal");
        slotHoverSprite    = LoadSprite("UI/SlotHover");
        slotSelectedSprite = LoadSprite("UI/SlotSelected");
    }

    private void OnDestroy()
    {
        if (inventory != null)
        {
            inventory.Changed              -= RefreshAll;
            inventory.CursorStackChanged   -= RefreshCursorItem;
            inventory.SelectedHotbarChanged -= RefreshSelection;
        }
        if (Instance == this) Instance = null;
    }

    private void Update()
    {
        if (WasTogglePressed()) SetInventoryOpen(!IsOpen);
        if (!IsOpen) return;

        RefreshHoveredSlot();
        HandlePointerActions();
        RefreshCursorPosition();
        RefreshDescription();

        if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            if (searchInput != null && searchInput.isFocused)
                searchInput.DeactivateInputField();
            else
                SetInventoryOpen(false);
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

        SetInventoryOpen(false);
        RefreshAll();
    }

    // ── Layout ────────────────────────────────────────────────────────────────
    private void BuildLayout()
    {
        RectTransform root = transform as RectTransform;

        // Full-screen dim
        screenShade = Img("Shade", root, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero,
            new Color(0f, 0f, 0f, 0.28f), false).gameObject;

        // Main panel
        if (panelBgSprite != null)
        {
            inventoryPanel = Rect("Backpack", root, AncC, AncC, new Vector2(PW, PH), new Vector2(0f, 25f));
            var bg   = inventoryPanel.gameObject.AddComponent<Image>();
            bg.sprite = panelBgSprite;
            bg.type   = Image.Type.Sliced;
            bg.pixelsPerUnitMultiplier = 1f;
        }
        else
        {
            inventoryPanel = Img("Backpack", root, AncC, AncC, new Vector2(PW, PH), new Vector2(0f, 25f),
                new Color(0.075f, 0.078f, 0.082f, 0.985f), true);
        }

        BuildHeader(inventoryPanel);
        BuildTabs(inventoryPanel);
        BuildGridArea(inventoryPanel);
        BuildDescriptionPanel(inventoryPanel);
        BuildHotbar(root);
        BuildCursorItem(root);
    }

    // ── Header ────────────────────────────────────────────────────────────────
    // Positions measured from panel edges so they align with the background image.
    // anchoredPosition.x with anchor TL = distance from panel LEFT  to child CENTER
    // anchoredPosition.x with anchor TR = -(distance from panel RIGHT to child CENTER)
    // anchoredPosition.y (both)         = -(distance from panel TOP  to child CENTER)
    private void BuildHeader(RectTransform p)
    {
        // Gold icon mark
        Txt("Mark", p, "[]", 26, FontStyle.Bold, TextAnchor.MiddleCenter,
            AncTL, AncTL, new Vector2(42f, 42f), new Vector2(36f, -40f))
            .color = new Color(1f, 0.72f, 0.08f);

        // Title
        Txt("Title", p, "BACKPACK", 28, FontStyle.Bold, TextAnchor.MiddleLeft,
            AncTL, AncTL, new Vector2(260f, 56f), new Vector2(200f, -40f))
            .color = Color.white;

        // Sort button – LEFT of search bar
        // Image has sort at [740,802], center=771 from left → from right: 1220-771=449
        var sortRect = Img("Sort Button", p, AncTR, AncTR, new Vector2(62f, 44f), new Vector2(-449f, -40f),
            new Color(0.105f, 0.108f, 0.112f, 1f), true);

        sortIconText = Txt("Sort Icon", sortRect, "↕", 20, FontStyle.Bold, TextAnchor.MiddleCenter,
            Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        sortIconText.color = new Color(0.68f, 0.68f, 0.70f);
        sortIconText.raycastTarget = false;

        AddClick(sortRect.gameObject, OnSortClicked);

        // Search bar – RIGHT of sort button
        // Image has search at [810,1140], center=975 from left → from right: 1220-975=245
        BuildSearchBar(p);
    }

    private void BuildSearchBar(RectTransform p)
    {
        var searchRect = Img("Search", p, AncTR, AncTR, new Vector2(330f, 44f), new Vector2(-245f, -40f),
            new Color(0.055f, 0.057f, 0.06f, 1f), true);

        // Magnifier icon (right side, non-interactive)
        Txt("SearchIcon", searchRect, "O", 20, FontStyle.Normal, TextAnchor.MiddleCenter,
            new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(36f, 36f), new Vector2(-20f, 0f))
            .color = new Color(0.60f, 0.60f, 0.62f);

        // Placeholder
        var phRect = Rect("Placeholder", searchRect, Vector2.zero, Vector2.one, new Vector2(-46f, -6f), new Vector2(-4f, 0f));
        var ph     = phRect.gameObject.AddComponent<Text>();
        ph.font        = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        ph.text        = "Search...";
        ph.fontSize    = 16;
        ph.fontStyle   = FontStyle.Italic;
        ph.color       = new Color(0.50f, 0.50f, 0.52f);
        ph.alignment   = TextAnchor.MiddleLeft;
        ph.raycastTarget = false;

        // Input text
        var txtRect = Rect("Text", searchRect, Vector2.zero, Vector2.one, new Vector2(-46f, -6f), new Vector2(-4f, 0f));
        var txt     = txtRect.gameObject.AddComponent<Text>();
        txt.font           = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        txt.fontSize       = 16;
        txt.color          = Color.white;
        txt.alignment      = TextAnchor.MiddleLeft;
        txt.supportRichText = false;

        // InputField drives the search
        searchInput                = searchRect.gameObject.AddComponent<InputField>();
        searchInput.textComponent  = txt;
        searchInput.placeholder    = ph;
        searchInput.targetGraphic  = searchRect.GetComponent<Image>();
        searchInput.transition     = Selectable.Transition.None;
        searchInput.onValueChanged.AddListener(OnSearchChanged);
    }

    // ── Tabs ──────────────────────────────────────────────────────────────────
    private void BuildTabs(RectTransform p)
    {
        tabImages = new Image[TabLabels.Length];
        tabTexts  = new Text[TabLabels.Length];

        for (int i = 0; i < TabLabels.Length; i++)
        {
            int captured = i;
            Color bgCol = i == 0
                ? new Color(1f, 0.72f, 0.10f, 1f)
                : new Color(0.105f, 0.108f, 0.112f, 1f);

            // Tab rect: anchor TL, center at TabCenterX from left, 110px below top
            var tab = Img($"Tab {TabLabels[i]}", p, AncTL, AncTL,
                new Vector2(TabWidths[i], 40f), new Vector2(TabCenterX[i], -110f), bgCol, true);

            tabImages[i] = tab.GetComponent<Image>();

            tabTexts[i] = Txt("Label", tab, TabLabels[i], 13, FontStyle.Bold, TextAnchor.MiddleCenter,
                Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            tabTexts[i].color = i == 0
                ? new Color(0.08f, 0.08f, 0.08f)
                : new Color(0.72f, 0.72f, 0.74f);

            AddClick(tab.gameObject, () => SetActiveTab(captured));
        }
    }

    // ── Grid ──────────────────────────────────────────────────────────────────
    private void BuildGridArea(RectTransform p)
    {
        // Dark recess (matches image: [36,148,916,640] → size 880×492, center (476,394))
        if (panelBgSprite == null)
        {
            Img("Grid Recess", p, AncTL, AncTL, new Vector2(880f, 492f), new Vector2(476f, -394f),
                new Color(0.058f, 0.062f, 0.070f, 1f), true);
        }

        // Grid container
        // 10 cols×3 rows: total 841×266. Start (44,156) → center (464,289)
        var grid = Rect("Backpack Slots", p, AncTL, AncTL, new Vector2(841f, 266f), new Vector2(464f, -289f));

        var layout = grid.gameObject.AddComponent<GridLayoutGroup>();
        layout.cellSize        = new Vector2(76f, 82f);
        layout.spacing         = new Vector2(9f, 10f);
        layout.constraint      = GridLayoutGroup.Constraint.FixedColumnCount;
        layout.constraintCount = 10;
        layout.childAlignment  = TextAnchor.UpperLeft;
        layout.padding         = new RectOffset(0, 0, 0, 0);

        for (int i = InventorySystem.HotbarSlotCount; i < InventorySystem.TotalSlotCount; i++)
            slotUis[i] = CreateSlot(grid, i, new Vector2(76f, 82f));
    }

    // ── Description panel ─────────────────────────────────────────────────────
    private void BuildDescriptionPanel(RectTransform p)
    {
        // Always opaque – covers the image's description zone, ensuring text is always readable.
        // Image draws [930,148,1196,640] → size 266×492, center (1063,394) → from right: 157, below top: 394
        var panel = Img("Item Details", p, AncTR, AncTR, new Vector2(266f, 492f), new Vector2(-157f, -394f),
            new Color(0.090f, 0.094f, 0.102f, 1f), true);

        // Gold accent bar (left edge)
        Img("Accent", panel, AncTL, AncTL, new Vector2(4f, 44f), new Vector2(2f, -30f),
            new Color(1f, 0.72f, 0.10f, 1f), false);

        // "ITEM DETAILS" heading – full-width stretch, offset right of accent bar
        Txt("Heading", panel, "ITEM DETAILS", 11, FontStyle.Bold, TextAnchor.MiddleLeft,
            new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(-36f, 28f), new Vector2(20f, -18f))
            .color = new Color(1f, 0.72f, 0.10f);

        // Horizontal divider
        Img("Div0", panel, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(0f, -44f),
            new Color(0.20f, 0.21f, 0.23f, 1f), false);

        // Item name
        descriptionName = Txt("Item Name", panel, "Hover an item", 18, FontStyle.Bold, TextAnchor.UpperLeft,
            new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(-32f, 44f), new Vector2(16f, -66f));

        // Category
        descriptionCategory = Txt("Category", panel, string.Empty, 12, FontStyle.Bold, TextAnchor.UpperLeft,
            new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(-32f, 22f), new Vector2(16f, -112f));

        Img("Div1", panel, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(0f, -134f),
            new Color(0.20f, 0.21f, 0.23f, 1f), false);

        // Description body
        descriptionBody = Txt("Description", panel, "Item information appears here.",
            13, FontStyle.Normal, TextAnchor.UpperLeft,
            new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(-32f, 170f), new Vector2(16f, -220f));
        descriptionBody.color = new Color(0.74f, 0.74f, 0.76f);

        Img("Div2", panel, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(0f, -306f),
            new Color(0.20f, 0.21f, 0.23f, 1f), false);

        // Stats
        descriptionStats = Txt("Stats", panel, string.Empty, 13, FontStyle.Normal, TextAnchor.UpperLeft,
            new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(-32f, 56f), new Vector2(16f, -330f));
        descriptionStats.color = new Color(0.84f, 0.84f, 0.86f);

        // Controls hint (anchored to bottom)
        Txt("Controls", panel, "LMB pick up   RMB split/place one\nShift+LMB  quick transfer",
            11, FontStyle.Normal, TextAnchor.LowerLeft,
            Vector2.zero, new Vector2(1f, 0f), new Vector2(-32f, 44f), new Vector2(16f, 28f))
            .color = new Color(0.48f, 0.48f, 0.50f);
    }

    // ── Hotbar ────────────────────────────────────────────────────────────────
    private void BuildHotbar(RectTransform root)
    {
        var hotbar = Rect("Hotbar", root,
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(870f, 88f), new Vector2(0f, 22f));
        hotbar.pivot = new Vector2(0.5f, 0f);

        var layout = hotbar.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.spacing              = 8f;
        layout.childAlignment       = TextAnchor.MiddleCenter;
        layout.childControlWidth    = layout.childControlHeight    = false;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;

        for (int i = 0; i < InventorySystem.HotbarSlotCount; i++)
            slotUis[i] = CreateSlot(hotbar, i, new Vector2(79f, 84f));
    }

    // ── Cursor item ───────────────────────────────────────────────────────────
    private void BuildCursorItem(RectTransform root)
    {
        cursorItem = Img("Cursor Item", root, Vector2.zero, Vector2.zero, new Vector2(64f, 64f), Vector2.zero,
            new Color(0.08f, 0.08f, 0.09f, 0.94f), true);
        cursorItem.pivot = new Vector2(0.2f, 0.8f);
        cursorItem.SetAsLastSibling();

        cursorIcon   = CImg("Icon",   cursorItem, new Vector2(46f, 46f), Vector2.zero);
        cursorLabel  = Txt("Label",  cursorItem, string.Empty, 15, FontStyle.Bold, TextAnchor.MiddleCenter,
            Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        cursorAmount = Txt("Amount", cursorItem, string.Empty, 16, FontStyle.Bold, TextAnchor.LowerRight,
            Vector2.zero, Vector2.one, new Vector2(-8f, -6f), Vector2.zero);
        cursorItem.gameObject.SetActive(false);
    }

    // ── Slot factory ──────────────────────────────────────────────────────────
    private InventorySlotUI CreateSlot(RectTransform parent, int index, Vector2 size)
    {
        var slot = Rect($"Slot {index + 1}", parent, Vector2.zero, Vector2.zero, size, Vector2.zero);

        Image bg = slot.gameObject.AddComponent<Image>();
        if (slotNormalSprite != null)
        {
            bg.sprite = slotNormalSprite;
            bg.type   = Image.Type.Simple;
            bg.color  = Color.white;
        }
        else
        {
            bg.sprite = roundedSprite;
            bg.type   = Image.Type.Sliced;
            bg.color  = new Color(0.12f, 0.12f, 0.13f, 0.96f);
        }

        Image icon   = CImg("Icon",   slot, new Vector2(48f, 48f), new Vector2(0f, 4f));
        Text  label  = Txt("Label",   slot, string.Empty, 16, FontStyle.Bold, TextAnchor.MiddleCenter,
            Vector2.zero, Vector2.one, Vector2.zero, new Vector2(0f, 3f));
        Text  amount = Txt("Amount",  slot, string.Empty, 16, FontStyle.Bold, TextAnchor.LowerRight,
            Vector2.zero, Vector2.one, new Vector2(-7f, -5f), Vector2.zero);
        Text  number = Txt("Number",  slot, string.Empty, 13, FontStyle.Bold, TextAnchor.LowerCenter,
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(28f, 18f), new Vector2(0f, -5f));
        number.color = Color.white;

        Image dot = CImg("Category", slot, new Vector2(11f, 11f), new Vector2(-27f, -29f));
        dot.sprite = roundedSprite;
        dot.type   = Image.Type.Sliced;

        var slotUi = slot.gameObject.AddComponent<InventorySlotUI>();
        slotUi.Configure(bg, icon, dot, label, amount, number);
        slotUi.SetSlotSprites(slotNormalSprite, slotHoverSprite, slotSelectedSprite);
        slotUi.Bind(inventory, index);
        return slotUi;
    }

    // ── Open / close ──────────────────────────────────────────────────────────
    private void SetInventoryOpen(bool open)
    {
        inventoryPanel.gameObject.SetActive(open);
        screenShade.SetActive(open);
        inventory.SetInventoryOpen(open);

        Cursor.lockState = open ? CursorLockMode.None : CursorLockMode.Locked;
        Cursor.visible   = open;

        if (!open)
        {
            InventorySlotUI.SetHoveredSlot(null);
            // Reset filter state on close
            if (searchInput != null) searchInput.SetTextWithoutNotify("");
            filterText = "";
            SetActiveTab(0);
        }

        RefreshCursorItem();
        RefreshDescription();
        if (open) ApplyFilter();
    }

    // ── Tab / search / sort ───────────────────────────────────────────────────
    private void SetActiveTab(int index)
    {
        activeTabIndex = index;
        for (int i = 0; i < tabImages.Length; i++)
        {
            bool active = i == index;
            tabImages[i].color = active
                ? new Color(1f, 0.72f, 0.10f, 1f)
                : new Color(0.105f, 0.108f, 0.112f, 1f);
            tabTexts[i].color  = active
                ? new Color(0.08f, 0.08f, 0.08f)
                : new Color(0.72f, 0.72f, 0.74f);
        }
        ApplyFilter();
    }

    private void OnSearchChanged(string value)
    {
        filterText = value;
        ApplyFilter();
    }

    /// <summary>
    /// Show/hide item content on each backpack slot based on active tab + search text.
    /// The slot itself stays visible (empty-looking) when filtered out.
    /// </summary>
    private void ApplyFilter()
    {
        if (slotUis == null) return;

        string lower     = filterText.ToLowerInvariant();
        ItemCategory? cat = TabCategories[activeTabIndex];

        for (int i = InventorySystem.HotbarSlotCount; i < InventorySystem.TotalSlotCount; i++)
        {
            if (slotUis[i] == null) continue;

            ItemStack stack   = inventory.GetSlot(i);
            bool hasItem      = stack?.item != null && stack.amount > 0;
            bool passesTab    = !hasItem || cat == null || stack.item.category == cat;
            bool passesSearch = !hasItem || string.IsNullOrEmpty(lower)
                || stack.item.itemName.ToLowerInvariant().Contains(lower);

            slotUis[i].SetFiltered(!passesTab || !passesSearch);
        }
    }

    // ── Sort / consolidate ────────────────────────────────────────────────────
    private void OnSortClicked()
    {
        // Always consolidate first (merge partial stacks of same item)
        ConsolidateBackpack();

        // Advance sort mode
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
        sortIconText.color = currentSort == SortMode.None
            ? new Color(0.68f, 0.68f, 0.70f)
            : new Color(1f, 0.72f, 0.08f);

        if (currentSort != SortMode.None) ApplySort();
    }

    /// <summary>
    /// Merge all partial stacks of the same item into full stacks, push empties to the end.
    /// </summary>
    private void ConsolidateBackpack()
    {
        int start = InventorySystem.HotbarSlotCount;
        int count = InventorySystem.TotalSlotCount - start;

        // Tally totals per item type
        var totals = new Dictionary<ItemDefinition, int>();
        for (int i = 0; i < count; i++)
        {
            ItemStack s = inventory.GetSlot(start + i);
            if (s?.item == null || s.amount <= 0) continue;
            if (!totals.ContainsKey(s.item)) totals[s.item] = 0;
            totals[s.item] += s.amount;
        }

        // Pack into max-size stacks, preserving order of first encounter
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

        // Pad with null to fill all backpack slots
        while (consolidated.Count < count) consolidated.Add(null);

        inventory.SetBackpackSlots(consolidated.ToArray());
    }

    /// <summary>Sort the (already consolidated) backpack by the current SortMode.</summary>
    private void ApplySort()
    {
        int start = InventorySystem.HotbarSlotCount;
        int count = InventorySystem.TotalSlotCount - start;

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

    // ── Interactions ──────────────────────────────────────────────────────────
    private void HandlePointerActions()
    {
        if (Mouse.current == null || InventorySlotUI.HoveredSlot == null) return;

        int idx = InventorySlotUI.HoveredSlot.SlotIndex;

        if (Mouse.current.leftButton.wasPressedThisFrame)
        {
            bool shift = Keyboard.current != null &&
                (Keyboard.current.leftShiftKey.isPressed || Keyboard.current.rightShiftKey.isPressed);
            if (shift) inventory.HandleShiftClick(idx);
            else       inventory.HandleLeftClick(idx);
        }

        if (Mouse.current.rightButton.wasPressedThisFrame)
            inventory.HandleRightClick(idx);
    }

    // ── Refresh ───────────────────────────────────────────────────────────────
    private void RefreshAll()
    {
        if (slotUis == null) return;
        foreach (var s in slotUis) s?.Refresh();
        RefreshSelection(inventory.SelectedHotbarIndex);
        RefreshCursorItem();
        ApplyFilter();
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
            if (RectTransformUtility.RectangleContainsScreenPoint(slot.RectTransform, mp))
            { hovered = slot; break; }
        }
        InventorySlotUI.SetHoveredSlot(hovered);
    }

    private void RefreshCursorPosition()
    {
        if (cursorItem == null || Mouse.current == null) return;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(
            transform as RectTransform, Mouse.current.position.ReadValue(), null, out Vector2 lp);
        cursorItem.anchoredPosition = lp + new Vector2(18f, -18f);
    }

    private void RefreshCursorItem()
    {
        if (cursorItem == null) return;
        ItemStack stack = inventory.CursorStack;
        bool visible = IsOpen && stack?.item != null && stack.amount > 0;
        cursorItem.gameObject.SetActive(visible);
        if (!visible) return;
        cursorIcon.enabled  = stack.item.icon != null;
        cursorIcon.sprite   = stack.item.icon;
        cursorLabel.text    = stack.item.icon == null ? InventorySlotUI.GetFallbackLabel(stack.item) : string.Empty;
        cursorAmount.text   = stack.amount > 1 ? stack.amount.ToString() : string.Empty;
        cursorItem.SetAsLastSibling();
    }

    private void RefreshDescription()
    {
        if (descriptionName == null) return;

        ItemStack stack = InventorySlotUI.HoveredSlot != null
            ? InventorySlotUI.HoveredSlot.Stack
            : inventory.CursorStack;

        if (stack?.item == null)
        {
            descriptionName.text     = "Hover an item";
            descriptionCategory.text = string.Empty;
            descriptionBody.text     = "Item information appears here.";
            descriptionStats.text    = string.Empty;
            return;
        }

        ItemDefinition item = stack.item;
        descriptionName.text     = string.IsNullOrWhiteSpace(item.itemName) ? "Unnamed" : item.itemName;
        descriptionCategory.text = item.category.ToString().ToUpperInvariant();
        descriptionCategory.color = InventorySlotUI.GetCategoryColor(item.category);
        descriptionBody.text     = string.IsNullOrWhiteSpace(item.description)
            ? "No description added." : item.description;

        // ── Stats panel ───────────────────────────────────────────────────────
        var sb = new System.Text.StringBuilder();

        sb.Append($"STACK  {stack.amount} / {item.MaxStack}");

        float w = item.EffectiveWeight;
        sb.Append($"\nWEIGHT  {w:0.##} kg");

        // Durability
        int dur = item.EffectiveDurability;
        if (dur > 0)
            sb.Append($"\nDURABILITY  {dur}");
        else if (item.IsBlock && item.blockDurability == 0)
            sb.Append("\nDURABILITY  Indestructible");

        // Buoyancy (only for block items with buoyancy > 0)
        float buoy = item.Buoyancy;
        if (buoy > 0f)
        {
            string buoyLabel = buoy >= 1f ? "Floats" : $"{buoy * 100f:0}%";
            sb.Append($"\nBUOYANCY  {buoyLabel}");
        }

        descriptionStats.text = sb.ToString();
    }

    private bool WasTogglePressed()
    {
        if (Keyboard.current == null || LaptopUI.IsOpen) return false;
        if (searchInput != null && searchInput.isFocused)  return false;
        return Keyboard.current.iKey.wasPressedThisFrame;
    }

    // ── Primitive builders ────────────────────────────────────────────────────
    private RectTransform Rect(string name, RectTransform parent,
        Vector2 ancMin, Vector2 ancMax, Vector2 size, Vector2 pos)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var r = go.GetComponent<RectTransform>();
        r.anchorMin = ancMin; r.anchorMax = ancMax;
        r.pivot = AncC; r.sizeDelta = size; r.anchoredPosition = pos;
        return r;
    }

    private RectTransform Img(string name, RectTransform parent,
        Vector2 ancMin, Vector2 ancMax, Vector2 size, Vector2 pos, Color color, bool rounded)
    {
        var r   = Rect(name, parent, ancMin, ancMax, size, pos);
        var img = r.gameObject.AddComponent<Image>();
        img.color = color;
        if (rounded) { img.sprite = roundedSprite; img.type = Image.Type.Sliced; }
        return r;
    }

    private Image CImg(string name, RectTransform parent, Vector2 size, Vector2 pos)
    {
        var r   = Rect(name, parent, AncC, AncC, size, pos);
        var img = r.gameObject.AddComponent<Image>();
        img.preserveAspect = true;
        img.raycastTarget  = false;
        return img;
    }

    private Text Txt(string name, RectTransform parent, string value,
        int fontSize, FontStyle style, TextAnchor alignment,
        Vector2 ancMin, Vector2 ancMax, Vector2 size, Vector2 pos)
    {
        var r = Rect(name, parent, ancMin, ancMax, size, pos);
        var t = r.gameObject.AddComponent<Text>();
        t.font               = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        t.text               = value;
        t.fontSize           = fontSize;
        t.fontStyle          = style;
        t.alignment          = alignment;
        t.color              = Color.white;
        t.raycastTarget      = false;
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow   = VerticalWrapMode.Truncate;
        return t;
    }

    private static void AddClick(GameObject go, System.Action action)
    {
        var trigger = go.AddComponent<EventTrigger>();
        var entry   = new EventTrigger.Entry { eventID = EventTriggerType.PointerClick };
        entry.callback.AddListener(_ => action());
        trigger.triggers.Add(entry);
    }

    private static Sprite LoadSprite(string path)
    {
        Texture2D tex = Resources.Load<Texture2D>(path);
        if (tex == null) return null;
        return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), AncC, 100f);
    }

    private static Sprite CreateRoundedSprite(int size, int radius)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        { name = "RoundedUI", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };

        var pixels = new Color[size * size];
        float L = radius - 0.5f, R = size - radius - 0.5f;
        float B = radius - 0.5f, T = size - radius - 0.5f;
        float r2 = radius * radius;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float nx = Mathf.Clamp(x, L, R), ny = Mathf.Clamp(y, B, T);
                float dx = x - nx, dy = y - ny;
                pixels[y * size + x] = new Color(1, 1, 1, dx * dx + dy * dy <= r2 ? 1f : 0f);
            }
        tex.SetPixels(pixels);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), AncC, 100f, 0,
            SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
    }
}
