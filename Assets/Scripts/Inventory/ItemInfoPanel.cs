// Scripts/Inventory/ItemInfoPanel.cs
//
// The card that describes the item you point at. There is one card, on the
// InventoryUI prefab. It sits beside the backpack grid, and moves next to the
// chest window while one of those is open, so neither window needs its own copy.
//
// It watches InventorySlotUI.HoveredSlot; no window has to tell it anything.
using UnityEngine;
using UnityEngine.UI;

public class ItemInfoPanel : MonoBehaviour
{
    public RectTransform card;
    [Tooltip("Shown while an item is described.")]
    public GameObject content;
    [Tooltip("Shown while nothing is.")]
    public GameObject emptyHint;

    public Image iconImage;
    public Text  iconFallback;
    public Text  nameText;
    public Image categoryTag;
    public Text  categoryText;
    public Text  bodyText;
    public StatChips stats;

    private ItemDefinition shown;
    private int shownAmount;
    private bool shownIsCreative;

    private void LateUpdate()
    {
        bool backpack = InventorySystem.IsInventoryOpen;
        if (!backpack && !ContainerUI.IsOpen) return;

        RectTransform home = backpack ? InventoryUI.Instance.infoHolder : ContainerUI.InfoHolder;
        if (home != null && card.parent != home)
        {
            card.SetParent(home, false);
            card.anchorMin = Vector2.zero;
            card.anchorMax = Vector2.one;
            card.offsetMin = card.offsetMax = Vector2.zero;
        }

        InventorySlotUI hovered = InventorySlotUI.HoveredSlot;
        ItemStack stack = hovered != null && !hovered.IsFiltered ? hovered.Stack : null;

        // Nothing hovered falls back to whatever is on the cursor, so picking a
        // stack up does not blank the card you were reading.
        if (stack?.item == null) stack = InventorySystem.Instance?.CursorStack;
        ItemDefinition item = stack?.item;

        if (!backpack) ContainerUI.ShowInfoBoard(item != null);
        if (content.activeSelf != (item != null)) content.SetActive(item != null);
        if (emptyHint.activeSelf != (item == null)) emptyHint.SetActive(item == null);
        if (item == null) { shown = null; return; }

        bool creative = hovered != null && hovered.IsCreativeSlot;
        if (item == shown && creative == shownIsCreative && stack.amount == shownAmount) return;

        shown = item;
        shownIsCreative = creative;
        shownAmount = stack.amount;
        Render(item, stack, creative);
    }

    private void Render(ItemDefinition item, ItemStack stack, bool creative)
    {
        Color accent = InventorySlotUI.GetCategoryColor(item.category);

        bool hasIcon = item.icon != null;
        iconImage.sprite = hasIcon ? item.icon : UIKit.Rounded;
        iconImage.type = hasIcon ? Image.Type.Simple : Image.Type.Sliced;
        iconImage.preserveAspect = hasIcon;
        iconImage.color = hasIcon ? Color.white : accent * 0.6f + new Color(0f, 0f, 0f, 0.4f);
        iconFallback.text = hasIcon ? string.Empty : InventorySlotUI.GetFallbackLabel(item);

        nameText.text = string.IsNullOrWhiteSpace(item.itemName) ? "Unnamed" : item.itemName;
        categoryText.text = item.category.ToString();
        categoryTag.color = new Color(accent.r * 0.55f, accent.g * 0.55f, accent.b * 0.55f, 1f);
        bodyText.text = string.IsNullOrWhiteSpace(item.description) ? "No description yet." : item.description;
        ShowStats(item, stack, creative);
    }

    /// <summary>
    /// The properties worth knowing before you place the thing. A line that does not
    /// apply is left out: "Durability 0" reads as broken, not as not-applicable.
    /// </summary>
    private void ShowStats(ItemDefinition item, ItemStack stack, bool creative)
    {
        stats.Begin();
        stats.Add(Stat.Stack, creative ? item.MaxStack.ToString() : $"{stack.amount} / {item.MaxStack}", "Stack size");
        stats.Add(Stat.Weight, $"{item.EffectiveWeight:0.##} kg", "Weight");

        int dur = item.EffectiveDurability;
        if (dur > 0) stats.Add(Stat.Shield, dur.ToString(), "Durability");
        else if (item.IsBlock && item.blockDurability == 0) stats.Add(Stat.Shield, "Unbreakable", "Durability");

        float buoy = item.Buoyancy;
        if (buoy > 0f) stats.Add(Stat.Float, $"{Mathf.Min(1f, buoy) * 100f:0}%", "How well it floats");
        if (item.axeTier > 0) stats.Add(Stat.Axe, item.axeTier.ToString(), "Axe tier");

        BackpackTier? grants = BackpackUpgrades.TierGrantedBy(item);
        if (grants != null) stats.Add(Stat.Backpack, $"{BackpackUpgrades.SlotsFor(grants.Value)}", "Backpack slots");
        stats.End();
    }
}
