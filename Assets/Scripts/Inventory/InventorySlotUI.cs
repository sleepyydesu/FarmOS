// Scripts/Inventory/InventorySlotUI.cs
//
// One slot, wherever it appears: the hotbar, the backpack, a chest, the creative
// catalogue, an upgrade socket.
//
// It used to read straight out of InventorySystem, which meant a chest slot
// could not be one of these and the chest window had to draw its own. Now a slot
// is told WHERE to read from by a delegate, so every grid in the game is the
// same widget and they cannot drift apart visually.
using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Which grid a slot belongs to. Decides what a click means.</summary>
public enum SlotKind
{
    /// <summary>The player's own hotbar + backpack.</summary>
    Player,
    /// <summary>A chest or vault currently open.</summary>
    Container,
    /// <summary>The creative catalogue. Infinite source, never a destination.</summary>
    Creative,
    /// <summary>An Iron / Gold backpack upgrade socket.</summary>
    Upgrade,
}

public class InventorySlotUI : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    public static InventorySlotUI HoveredSlot { get; private set; }

    private Image background;
    private Image rim;
    private Image icon;
    private Image categoryDot;
    private Text  labelText;
    private Text  amountText;
    private Text  numberText;

    private Func<int, ItemStack> provider;
    private bool isSelected;
    private bool isLocked;

    // Optional sprite overrides loaded from Resources/UI/
    private Sprite spriteNormal;
    private Sprite spriteHover;
    private Sprite spriteSelected;
    private bool   useSprites;

    public int      SlotIndex { get; private set; }
    public SlotKind Kind      { get; private set; } = SlotKind.Player;

    public bool IsPlayerSlot    => Kind == SlotKind.Player;
    public bool IsContainerSlot => Kind == SlotKind.Container;
    public bool IsCreativeSlot  => Kind == SlotKind.Creative;
    public bool IsUpgradeSlot   => Kind == SlotKind.Upgrade;
    public bool IsLocked        => isLocked;

    public RectTransform RectTransform => transform as RectTransform;

    public ItemStack Stack => provider != null ? provider(SlotIndex) : null;

    public static void SetHoveredSlot(InventorySlotUI slot)
    {
        if (HoveredSlot == slot) return;

        InventorySlotUI previous = HoveredSlot;
        HoveredSlot = slot;

        if (previous != null)   previous.RefreshBackground();
        if (HoveredSlot != null) HoveredSlot.RefreshBackground();
    }

    /// <summary>Drops the hover when the slot it points at is destroyed or hidden.</summary>
    public static void ClearHoverIfStale()
    {
        if (HoveredSlot == null) return;
        if (HoveredSlot.gameObject == null || !HoveredSlot.gameObject.activeInHierarchy)
            HoveredSlot = null;
    }

    public void Configure(Image backgroundImage, Image iconImage, Image dotImage,
                          Text label, Text amount, Text number, Image rimImage = null)
    {
        background  = backgroundImage;
        icon        = iconImage;
        categoryDot = dotImage;
        labelText   = label;
        amountText  = amount;
        numberText  = number;
        rim         = rimImage;
    }

    /// <summary>Builds a slot from UIKit's shared parts and binds it in one call.</summary>
    public static InventorySlotUI Build(string name, RectTransform parent, Vector2 size,
                                        SlotKind kind, int index, Func<int, ItemStack> source,
                                        Sprite normal = null, Sprite hover = null, Sprite selected = null)
    {
        UIKit.SlotParts parts = UIKit.MakeSlot(name, parent, size, normal);

        var slot = parts.root.gameObject.AddComponent<InventorySlotUI>();
        slot.Configure(parts.background, parts.icon, parts.categoryDot,
                       parts.label, parts.amount, parts.number, parts.rim);
        slot.SetSlotSprites(normal, hover, selected);
        slot.Bind(kind, index, source);
        return slot;
    }

    /// <summary>Provide sprite overrides for each slot state. Call before Bind().</summary>
    public void SetSlotSprites(Sprite normal, Sprite hover, Sprite selected)
    {
        spriteNormal   = normal;
        spriteHover    = hover;
        spriteSelected = selected;
        useSprites     = normal != null;
    }

    /// <summary>
    /// Point this slot at a data source. The delegate is called every Refresh,
    /// so the slot never holds a stale copy of a stack — which is what kept the
    /// old chest window showing items that a pipe had already taken away.
    /// </summary>
    public void Bind(SlotKind kind, int slotIndex, Func<int, ItemStack> source)
    {
        Kind      = kind;
        SlotIndex = slotIndex;
        provider  = source;
        Refresh();
    }

    public void SetSelected(bool selected)
    {
        isSelected = selected;
        RefreshBackground();
    }

    /// <summary>A backpack row the player has not unlocked yet. Dim, and inert.</summary>
    public void SetLocked(bool locked)
    {
        if (isLocked == locked) return;
        isLocked = locked;
        Refresh();
    }

    /// <summary>
    /// When filtered out the slot appears empty (item content hidden) but remains
    /// interactive. Called by InventoryUI.ApplyFilter() on every tab/search change.
    /// </summary>
    public void SetFiltered(bool filtered)
    {
        ItemStack stackData = Stack;
        bool hasItem = !filtered && stackData?.item != null && stackData.amount > 0;

        PaintIcon(hasItem ? stackData.item : null);

        if (categoryDot != null) categoryDot.enabled = hasItem;
        if (labelText  != null)
            labelText.text = hasItem && stackData.item.icon == null
                ? GetFallbackLabel(stackData.item) : string.Empty;
        if (amountText != null)
            amountText.text = hasItem && stackData.amount > 1
                ? Abbreviate(stackData.amount) : string.Empty;
    }

    /// <summary>
    /// Draws an item into the icon slot.
    ///
    /// An item WITH a rendered icon shows it. An item without one — the two tool
    /// items and the upgrades have no prefab to photograph — gets a coloured chip
    /// in its category colour with its initials over it, rather than two grey
    /// letters on a dark well. That was the state that made the inventory look
    /// empty: the letters were technically drawn and technically invisible.
    /// </summary>
    private void PaintIcon(ItemDefinition item)
    {
        if (icon == null) return;

        if (item == null) { icon.enabled = false; icon.sprite = null; return; }

        icon.enabled = true;

        if (item.icon != null)
        {
            icon.sprite = item.icon;
            icon.type = Image.Type.Simple;
            icon.color = Color.white;
            icon.preserveAspect = true;
            return;
        }

        Color c = GetCategoryColor(item.category);
        icon.sprite = UIKit.Rounded;
        icon.type = Image.Type.Sliced;
        icon.preserveAspect = false;
        icon.color = new Color(c.r * 0.42f, c.g * 0.42f, c.b * 0.42f, 0.95f);
    }

    public void Refresh()
    {
        ItemStack stack = Stack;
        bool hasItem = !isLocked && stack != null && stack.item != null && stack.amount > 0;

        PaintIcon(hasItem ? stack.item : null);

        if (labelText != null)
            labelText.text = hasItem && stack.item.icon == null
                ? GetFallbackLabel(stack.item) : string.Empty;

        if (amountText != null)
        {
            // The creative catalogue is an infinite tap, so a number there would
            // be a lie. It gets a bar instead of a count.
            amountText.text = !hasItem ? string.Empty
                : Kind == SlotKind.Creative ? "∞"
                : stack.amount > 1 ? Abbreviate(stack.amount)
                : string.Empty;
        }

        if (categoryDot != null)
        {
            categoryDot.enabled = hasItem;
            categoryDot.color   = hasItem ? GetCategoryColor(stack.item.category) : Color.clear;
        }

        if (numberText != null)
        {
            numberText.text = Kind == SlotKind.Player && SlotIndex < InventorySystem.HotbarSlotCount
                ? (SlotIndex == 9 ? "0" : (SlotIndex + 1).ToString())
                : string.Empty;
        }

        RefreshBackground();
    }

    public void OnPointerEnter(PointerEventData eventData) => SetHoveredSlot(this);

    public void OnPointerExit(PointerEventData eventData)
    {
        if (HoveredSlot == this) SetHoveredSlot(null);
    }

    private void OnDisable()
    {
        if (HoveredSlot == this) HoveredSlot = null;
    }

    private void RefreshBackground()
    {
        if (background == null) return;

        bool hovered = HoveredSlot == this;

        // The rim is what shows state. Recolouring the WELL for hover was the old
        // way and it fights the recessed look — a lit edge reads as "this one",
        // a lighter floor just reads as a different slot.
        if (rim != null)
        {
            rim.enabled = !isLocked && (hovered || isSelected);
            rim.color   = isSelected
                ? new Color(1f, 0.72f, 0.10f, 0.95f)
                : new Color(1f, 1f, 1f, 0.34f);
        }

        if (isLocked)
        {
            background.sprite = useSprites ? spriteNormal : UIKit.Rounded;
            background.type   = useSprites ? Image.Type.Simple : Image.Type.Sliced;
            background.color  = useSprites ? new Color(1f, 1f, 1f, 0.22f) : UIKit.SlotLock;
            return;
        }

        if (useSprites)
        {
            background.type  = Image.Type.Simple;
            background.color = Color.white;
            background.sprite = isSelected          ? (spriteSelected ?? spriteNormal)
                              : hovered             ? (spriteHover    ?? spriteNormal)
                              :                        spriteNormal;
        }
        else
        {
            background.sprite = UIKit.Rounded;
            background.type   = Image.Type.Sliced;
            background.color  = hovered ? UIKit.SlotHover : UIKit.SlotWell;
        }
    }

    // ── Shared formatting ─────────────────────────────────────────────────────

    /// <summary>
    /// Stack counts are drawn in a corner about eighteen pixels wide. "1200"
    /// there is unreadable mush, so anything past three digits is abbreviated.
    /// </summary>
    public static string Abbreviate(int amount)
    {
        if (amount < 1000) return amount.ToString();
        if (amount < 10000) return (amount / 1000f).ToString("0.#") + "k";
        return (amount / 1000) + "k";
    }

    public static Color GetCategoryColor(ItemCategory category) => category switch
    {
        ItemCategory.Tool        => new Color(1f, 0.82f, 0.10f),
        ItemCategory.Block       => new Color(0.38f, 0.72f, 0.95f),
        ItemCategory.Interactive => new Color(1f, 0.42f, 0.12f),
        ItemCategory.Part        => new Color(0.48f, 0.75f, 0.22f),
        ItemCategory.Consumable  => new Color(0.92f, 0.34f, 0.68f),
        _                        => new Color(0.72f, 0.72f, 0.72f)
    };

    public static string GetFallbackLabel(ItemDefinition item)
    {
        if (item == null || string.IsNullOrWhiteSpace(item.itemName)) return "?";

        string[] words = item.itemName.Split(' ');
        if (words.Length > 1 && words[0].Length > 0 && words[1].Length > 0)
            return $"{words[0][0]}{words[1][0]}".ToUpperInvariant();

        return item.itemName.Length <= 2
            ? item.itemName.ToUpperInvariant()
            : item.itemName.Substring(0, 2).ToUpperInvariant();
    }
}
