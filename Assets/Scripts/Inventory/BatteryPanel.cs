// Scripts/Inventory/BatteryPanel.cs
//
// The inside of a Battery's window: the slot for empty cells on the left, then
// five charge bars with the slot for full cells under each. A bar is ten boxes,
// two cells a box, that light up from the bottom.
//
// The look is Resources/UI/BatteryPanel.prefab, built by FarmOS ▸ UI ▸ Build
// Battery Panel and editable in the editor. ContainerUI puts the prefab in its
// window, fills the slot holders and calls Show.
using UnityEngine;
using UnityEngine.UI;

public class BatteryPanel : MonoBehaviour
{
    public const int BoxesPerColumn = 10;
    public const float CellsPerBox = CellStore.CellsPerColumn / (float)BoxesPerColumn;

    [Header("Slots go in here")]
    public RectTransform emptyHolder;
    public RectTransform[] chargedHolders;

    [Header("Texts")]
    public Text emptyCount;
    public Text[] percents;

    [Header("Boxes, column by column, each from the bottom up")]
    public Image[] boxes;

    [Header("Colours")]
    public Color off = new(0.15f, 0.15f, 0.16f);
    [Tooltip("Up to a quarter full.")]
    public Color low = new(0.95f, 0.28f, 0.18f);
    [Tooltip("Up to 60 % full.")]
    public Color middle = new(1f, 0.72f, 0.10f);
    public Color high = new(0.30f, 0.88f, 0.40f);

    /// <param name="full">Full cells in each column.</param>
    /// <param name="extra">How much of one more cell each column has, 0..1.</param>
    public void Show(int[] full, float[] extra, int empties)
    {
        int charged = 0;
        for (int c = 0; c < full.Length; c++)
        {
            float cells = full[c] + extra[c];
            charged += full[c];

            float level = Mathf.Min(1f, cells / CellStore.CellsPerColumn);
            Color on = level <= 0.25f ? low : level <= 0.6f ? middle : high;
            for (int b = 0; b < BoxesPerColumn; b++)
                boxes[c * BoxesPerColumn + b].color = Color.Lerp(off, on, Mathf.Clamp01(cells / CellsPerBox - b));
            percents[c].text = $"{Mathf.FloorToInt(level * 100f + 0.01f)}%";
        }
        emptyCount.text = $"{empties} / {full.Length * CellStore.CellsPerColumn - charged}";
    }
}
