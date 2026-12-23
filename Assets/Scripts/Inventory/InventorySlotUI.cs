// Scripts/Inventory/InventorySlotUI.cs
//
// One slot, wherever it appears: the hotbar, the backpack, a chest, the creative
// catalogue, an upgrade socket.
//
// The look is one prefab, Resources/UI/Slot.prefab, so changing it there changes
// every slot in the game. A slot is told WHERE to read from by a delegate, so all
// the grids are the same widget and can't drift apart.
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

    [Header("Parts")]
    public Image background;
    public Image icon;
    public Text  labelText;      // initials, for an item with no icon
    public Text  amountText;
    public Text  numberText;     // hotbar key
    public GameObject lockIcon;
    public GameObject plusIcon;  // an empty upgrade socket

    [Header("Look")]
    public Sprite normalSprite;
    public Sprite hoverSprite;
    public Sprite selectedSprite;
    public Color lockedColor = new(1f, 1f, 1f, 0.38f);
    [Tooltip("The selected hotbar slot grows to this.")]
    public float selectedScale = 1.08f;

    private Func<int, ItemStack> provider;
    private bool isSelected;
    private bool isLocked;

    public int      SlotIndex { get; private set; }
    public SlotKind Kind      { get; private set; } = SlotKind.Player;

    public bool IsPlayerSlot    => Kind == SlotKind.Player;
    public bool IsContainerSlot => Kind == SlotKind.Container;
    public bool IsCreativeSlot  => Kind == SlotKind.Creative;
    public bool IsUpgradeSlot   => Kind == SlotKind.Upgrade;
    public bool IsLocked        => isLocked;

    public RectTransform RectTransform => transform as RectTransform;

    public ItemStack Stack => provider != null ? provider(SlotIndex) : null;

    /// <summary>Hidden by the backpack's tab or search: looks empty, still works.</summary>
    public bool IsFiltered { get; private set; }

    private static InventorySlotUI template;

    /// <summary>A new slot in <paramref name="parent"/>. A layout group there may override the size.</summary>
    public static InventorySlotUI Build(string name, RectTransform parent, float size,
                                        SlotKind kind, int index, Func<int, ItemStack> source)
    {
        if (template == null) template = Resources.Load<InventorySlotUI>("UI/Slot");
        InventorySlotUI slot = Instantiate(template, parent, false);
        slot.name = name;
        slot.RectTransform.sizeDelta = new Vector2(size, size);
        slot.Bind(kind, index, source);
        return slot;
    }

    public static void SetHoveredSlot(InventorySlotUI slot)
    {
        if (HoveredSlot == slot) return;

        InventorySlotUI previous = HoveredSlot;
        HoveredSlot = slot;

        if (previous != null)   previous.RefreshBackground();
        if (HoveredSlot != null) HoveredSlot.RefreshBackground();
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
        background.raycastTarget = !locked;
        Refresh();
    }

    /// <summary>
    /// When filtered out the slot appears empty (item content hidden) but remains
    /// interactive. Called by InventoryUI.ApplyFilter() on every tab/search change.
    /// </summary>
    public void SetFiltered(bool filtered)
    {
        IsFiltered = filtered;
        ItemStack stackData = Stack;
        bool hasItem = !filtered && stackData?.item != null && stackData.amount > 0;

        PaintIcon(hasItem ? stackData.item : null);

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
        icon.color = new Color(c.r * 0.6f, c.g * 0.6f, c.b * 0.6f, 1f);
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
            // The creative catalogue is an infinite tap, so no number there.
            amountText.text = !hasItem ? string.Empty
                : Kind == SlotKind.Creative ? string.Empty
                : stack.amount > 1 ? Abbreviate(stack.amount)
                : string.Empty;
        }

        if (lockIcon != null) lockIcon.SetActive(isLocked);
        if (plusIcon != null) plusIcon.SetActive(Kind == SlotKind.Upgrade && !isLocked && !hasItem);

        if (numberText != null)
        {
            numberText.text = Kind == SlotKind.Player && SlotIndex < InventorySystem.HotbarSlotCount
                ? (SlotIndex == 9 ? "0" : (SlotIndex + 1).ToString())
                : string.Empty;
        }

        RefreshBackground();
    }

    public void OnPointerEnter(PointerEventData eventData) { if (!isLocked) SetHoveredSlot(this); }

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
        background.sprite = isLocked ? normalSprite
                          : isSelected ? selectedSprite
                          : HoveredSlot == this ? hoverSprite
                          : normalSprite;
        background.color = isLocked ? lockedColor : Color.white;
        transform.localScale = Vector3.one * (isSelected ? selectedScale : 1f);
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
