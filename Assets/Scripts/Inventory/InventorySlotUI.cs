using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class InventorySlotUI : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    public static InventorySlotUI HoveredSlot { get; private set; }

    private Image background;
    private Image icon;
    private Image categoryDot;
    private Text labelText;
    private Text amountText;
    private Text numberText;
    private InventorySystem inventory;
    private bool isSelected;

    private readonly Color normalColor = new Color(0.12f, 0.12f, 0.13f, 0.96f);
    private readonly Color hoverColor = new Color(0.20f, 0.20f, 0.21f, 1f);
    private readonly Color selectedColor = new Color(1f, 0.62f, 0.08f, 1f);

    // Optional sprite overrides loaded from Resources/UI/
    private Sprite spriteNormal;
    private Sprite spriteHover;
    private Sprite spriteSelected;
    private bool useSprites;

    public int SlotIndex { get; private set; }
    public RectTransform RectTransform => transform as RectTransform;
    public ItemStack Stack => inventory != null ? inventory.GetSlot(SlotIndex) : null;

    public static void SetHoveredSlot(InventorySlotUI slot)
    {
        if (HoveredSlot == slot) return;

        InventorySlotUI previous = HoveredSlot;
        HoveredSlot = slot;

        if (previous != null)
            previous.RefreshBackground();

        if (HoveredSlot != null)
            HoveredSlot.RefreshBackground();
    }

    public void Configure(
        Image backgroundImage,
        Image iconImage,
        Image dotImage,
        Text label,
        Text amount,
        Text number)
    {
        background = backgroundImage;
        icon = iconImage;
        categoryDot = dotImage;
        labelText = label;
        amountText = amount;
        numberText = number;
    }

    /// <summary>
    /// Provide sprite overrides for each slot state. Call before Bind().
    /// </summary>
    public void SetSlotSprites(Sprite normal, Sprite hover, Sprite selected)
    {
        spriteNormal   = normal;
        spriteHover    = hover;
        spriteSelected = selected;
        useSprites = normal != null;
    }

    public void Bind(InventorySystem source, int slotIndex)
    {
        inventory = source;
        SlotIndex = slotIndex;
        Refresh();
    }

    public void SetSelected(bool selected)
    {
        isSelected = selected;
        RefreshBackground();
    }

    /// <summary>
    /// When filtered out the slot appears empty (item content hidden) but remains interactive.
    /// Called by InventoryUI.ApplyFilter() on every tab/search change.
    /// </summary>
    public void SetFiltered(bool filtered)
    {
        if (icon        != null) icon.enabled        = !filtered && icon.sprite  != null;
        if (categoryDot != null) categoryDot.enabled = !filtered && categoryDot.enabled;
        // label / amount text
        var stackData = Stack;
        bool hasItem = stackData?.item != null && stackData.amount > 0;
        if (labelText  != null) labelText.text  = !filtered && hasItem && stackData.item.icon == null
            ? GetFallbackLabel(stackData.item) : string.Empty;
        if (amountText != null) amountText.text = !filtered && hasItem && stackData.amount > 1
            ? stackData.amount.ToString() : string.Empty;
    }

    public void Refresh()
    {
        if (inventory == null) return;

        ItemStack stack = inventory.GetSlot(SlotIndex);
        bool hasItem = stack != null && stack.item != null && stack.amount > 0;

        icon.enabled = hasItem && stack.item.icon != null;
        icon.sprite = hasItem ? stack.item.icon : null;
        labelText.text = hasItem && stack.item.icon == null ? GetFallbackLabel(stack.item) : string.Empty;
        amountText.text = hasItem && stack.amount > 1 ? stack.amount.ToString() : string.Empty;
        categoryDot.enabled = hasItem;
        categoryDot.color = hasItem ? GetCategoryColor(stack.item.category) : Color.clear;

        if (SlotIndex < InventorySystem.HotbarSlotCount)
            numberText.text = SlotIndex == 9 ? "0" : (SlotIndex + 1).ToString();
        else
            numberText.text = string.Empty;

        RefreshBackground();
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        SetHoveredSlot(this);
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (HoveredSlot == this)
            SetHoveredSlot(null);
    }

    private void RefreshBackground()
    {
        if (background == null) return;

        if (useSprites)
        {
            if (isSelected)
            {
                background.sprite = spriteSelected ?? spriteNormal;
                background.color  = Color.white;
            }
            else if (HoveredSlot == this)
            {
                background.sprite = spriteHover ?? spriteNormal;
                background.color  = Color.white;
            }
            else
            {
                background.sprite = spriteNormal;
                background.color  = Color.white;
            }
        }
        else
        {
            if (isSelected)
                background.color = selectedColor;
            else if (HoveredSlot == this)
                background.color = hoverColor;
            else
                background.color = normalColor;
        }
    }

    public static Color GetCategoryColor(ItemCategory category)
    {
        return category switch
        {
            ItemCategory.Tool => new Color(1f, 0.82f, 0.10f),
            ItemCategory.Block => new Color(0.38f, 0.72f, 0.95f),
            ItemCategory.Interactive => new Color(1f, 0.42f, 0.12f),
            ItemCategory.Part => new Color(0.48f, 0.75f, 0.22f),
            ItemCategory.Consumable => new Color(0.92f, 0.34f, 0.68f),
            _ => new Color(0.72f, 0.72f, 0.72f)
        };
    }

    public static string GetFallbackLabel(ItemDefinition item)
    {
        if (item == null || string.IsNullOrWhiteSpace(item.itemName))
            return "?";

        string[] words = item.itemName.Split(' ');
        if (words.Length > 1)
            return $"{words[0][0]}{words[1][0]}".ToUpperInvariant();

        return item.itemName.Length <= 2
            ? item.itemName.ToUpperInvariant()
            : item.itemName.Substring(0, 2).ToUpperInvariant();
    }
}
