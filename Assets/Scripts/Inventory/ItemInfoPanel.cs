// Scripts/Inventory/ItemInfoPanel.cs
//
// The item description, on the left edge of the screen.
//
// ── WHY IT LIVES ON ITS OWN CANVAS ────────────────────────────────────────────
//
// It used to be a column inside the backpack panel. That worked while the
// backpack was the only window with slots in it, and stopped working the moment
// the chest window existed: hovering a chest slot had nowhere to put the
// description, and giving the chest window its own copy would be two panels that
// drift apart.
//
// So it is its own object with its own canvas, it watches
// InventorySlotUI.HoveredSlot, and it shows whenever any slot-bearing window is
// open. Neither window knows it exists. A third window gets it for free.
//
// It is also anchored to the SCREEN rather than to a panel, which is what the
// left-hand placement is really about: the panel it used to live in moves and
// resizes as the backpack grows, and a description that shifts around while you
// scan a grid is a description you stop reading.
using UnityEngine;
using UnityEngine.UI;

public class ItemInfoPanel : MonoBehaviour
{
    public static ItemInfoPanel Instance { get; private set; }

    private const float PanelW = 320f;
    private const float PanelH = 430f;

    private RectTransform root;
    private RectTransform panel;

    private Image iconImage;
    private Text  iconFallback;
    private Text  nameText;
    private Text  categoryText;
    private Text  bodyText;
    private Text  statsText;
    private Image categoryBar;

    private ItemDefinition shown;
    private bool shownIsCreative;

    // ══════════════════════════════════════════════════════════════════════════

    public static ItemInfoPanel Create()
    {
        if (Instance != null) return Instance;

        InventoryUI.EnsureEventSystem();

        var go = new GameObject("Item Info Panel",
            typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        DontDestroyOnLoad(go);

        var canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        // Above both windows: it is an overlay that reads their hover state, and
        // it never needs to be clicked, so it has no GraphicRaycaster at all.
        canvas.sortingOrder = 55;

        var scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 1f;

        var p = go.AddComponent<ItemInfoPanel>();
        p.Build(go.GetComponent<RectTransform>());
        return p;
    }

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Layout
    // ══════════════════════════════════════════════════════════════════════════

    private void Build(RectTransform rootRect)
    {
        root = rootRect;

        // Pinned to the left edge, vertically centred. Fixed position, always —
        // a tooltip that follows the pointer is unreadable while you are moving
        // the pointer, which is the whole time you are comparing items.
        panel = UIKit.Img("Panel", root, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
            new Vector2(PanelW, PanelH), new Vector2(PanelW * 0.5f + 40f, 40f),
            UIKit.SubPanel, true);

        categoryBar = UIKit.Img("Accent", panel, UIKit.TL, UIKit.TL,
            new Vector2(4f, 46f), new Vector2(4f, -30f), UIKit.Gold, false).GetComponent<Image>();

        // Big preview of the thing itself. Now that items have real rendered
        // icons this is the fastest way to confirm you are hovering what you
        // think you are.
        var well = UIKit.Img("Preview", panel, UIKit.TL, UIKit.TL,
            new Vector2(96f, 96f), new Vector2(66f, -70f), UIKit.SlotWell, true);

        iconImage = UIKit.Icon("Icon", well, new Vector2(74f, 74f), Vector2.zero);
        iconFallback = UIKit.Txt("Fallback", well, string.Empty, 26, FontStyle.Bold,
            TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        iconFallback.color = UIKit.Muted;

        nameText = UIKit.Txt("Name", panel, string.Empty, 19, FontStyle.Bold, TextAnchor.UpperLeft,
            UIKit.TL, new Vector2(1f, 1f), new Vector2(-150f, 52f), new Vector2(76f, -42f));

        categoryText = UIKit.Txt("Category", panel, string.Empty, 11, FontStyle.Bold,
            TextAnchor.UpperLeft, UIKit.TL, new Vector2(1f, 1f),
            new Vector2(-150f, 18f), new Vector2(76f, -96f));

        UIKit.Img("Div", panel, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(-32f, 1f),
            new Vector2(0f, -134f), UIKit.Divider, false);

        bodyText = UIKit.Txt("Body", panel, string.Empty, 13, FontStyle.Normal, TextAnchor.UpperLeft,
            new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(-36f, 150f), new Vector2(0f, -218f));
        bodyText.color = new Color(0.74f, 0.74f, 0.76f);

        UIKit.Img("Div2", panel, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(-32f, 1f),
            new Vector2(0f, -300f), UIKit.Divider, false);

        statsText = UIKit.Txt("Stats", panel, string.Empty, 13, FontStyle.Normal, TextAnchor.UpperLeft,
            new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(-36f, 104f), new Vector2(0f, -318f));
        statsText.color = new Color(0.84f, 0.84f, 0.86f);

        panel.gameObject.SetActive(false);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Update
    // ══════════════════════════════════════════════════════════════════════════

    private void LateUpdate()
    {
        bool anyWindow = InventorySystem.IsInventoryOpen || ContainerUI.IsOpen;

        InventorySlotUI hovered = InventorySlotUI.HoveredSlot;
        ItemStack stack = hovered != null ? hovered.Stack : null;
        ItemDefinition item = stack?.item;

        // Nothing hovered falls back to whatever is on the cursor, so picking a
        // stack up does not blank the panel you were reading.
        if (item == null) { stack = InventorySystem.Instance?.CursorStack; item = stack?.item; }

        bool show = anyWindow && item != null;
        if (panel.gameObject.activeSelf != show) panel.gameObject.SetActive(show);
        if (!show) { shown = null; return; }

        bool creative = hovered != null && hovered.IsCreativeSlot;
        if (item == shown && creative == shownIsCreative) return;   // nothing changed

        shown = item;
        shownIsCreative = creative;
        Render(item, stack, creative);
    }

    private void Render(ItemDefinition item, ItemStack stack, bool creative)
    {
        Color accent = InventorySlotUI.GetCategoryColor(item.category);
        categoryBar.color = accent;

        if (item.icon != null)
        {
            iconImage.enabled = true;
            iconImage.sprite = item.icon;
            iconImage.type = Image.Type.Simple;
            iconImage.preserveAspect = true;
            iconImage.color = Color.white;
            iconFallback.text = string.Empty;
        }
        else
        {
            // Same coloured-chip fallback the slots use, so an item with no
            // rendered icon looks the same in both places.
            iconImage.enabled = true;
            iconImage.sprite = UIKit.Rounded;
            iconImage.type = Image.Type.Sliced;
            iconImage.preserveAspect = false;
            iconImage.color = new Color(accent.r * 0.42f, accent.g * 0.42f, accent.b * 0.42f, 0.95f);
            iconFallback.text = InventorySlotUI.GetFallbackLabel(item);
        }

        nameText.text = string.IsNullOrWhiteSpace(item.itemName) ? "Unnamed" : item.itemName;

        categoryText.text  = item.category.ToString().ToUpperInvariant();
        categoryText.color = accent;

        bodyText.text = string.IsNullOrWhiteSpace(item.description)
            ? "No description added." : item.description;

        statsText.text = BuildStats(item, stack, creative);
    }

    /// <summary>
    /// The properties worth knowing before you place the thing. Blocks and tools
    /// have different ones, and a line that does not apply is omitted rather than
    /// shown as zero — "DURABILITY 0" reads as broken, not as not-applicable.
    /// </summary>
    private static string BuildStats(ItemDefinition item, ItemStack stack, bool creative)
    {
        var sb = new System.Text.StringBuilder();

        if (!creative && stack != null)
            sb.Append($"STACK  {stack.amount} / {item.MaxStack}");
        else
            sb.Append($"STACK  up to {item.MaxStack}");

        sb.Append($"\nWEIGHT  {item.EffectiveWeight:0.##} kg");

        int dur = item.EffectiveDurability;
        if (dur > 0) sb.Append($"\nDURABILITY  {dur}");
        else if (item.IsBlock && item.blockDurability == 0) sb.Append("\nDURABILITY  Indestructible");

        float buoy = item.Buoyancy;
        if (buoy > 0f)
            sb.Append($"\nBUOYANCY  {(buoy >= 1f ? "Floats" : $"{buoy * 100f:0}%")}");

        if (item.axeTier > 0) sb.Append($"\nAXE TIER  {item.axeTier}");
        if (item.toolBehaviour != ToolBehaviour.None)
            sb.Append($"\nTOOL  {item.toolBehaviour}");

        BackpackTier? grants = BackpackUpgrades.TierGrantedBy(item);
        if (grants != null)
            sb.Append($"\nEXPANDS PACK TO  {BackpackUpgrades.SlotsFor(grants.Value)} slots");

        return sb.ToString();
    }
}
