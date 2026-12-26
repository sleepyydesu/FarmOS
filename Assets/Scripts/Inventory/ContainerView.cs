// Scripts/Inventory/ContainerView.cs
//
// The parts of the chest / pod / battery / engine window, for ContainerUI to fill.
// Lives on Resources/UI/ContainerWindow.prefab (FarmOS ▸ UI ▸ Build In-Game UI).
using UnityEngine;
using UnityEngine.UI;

public class ContainerView : MonoBehaviour
{
    [Header("The opened thing")]
    public RectTransform board;
    public Text title;
    public Button closeButton;
    [Tooltip("Slots; its top edge moves down to make room for the rows below.")]
    public UIKit.GridView grid;

    [Header("Read-out (drones, batteries, engines)")]
    public RectTransform info;
    public StatChips infoChips;

    [Header("Drone pod")]
    public RectTransform podRow;
    public Button podSlot;
    public Image podSlotIcon;
    public InputField nameField;
    public StatChips podChips;
    [Tooltip("Takes the chips' place for a few seconds when the pod has something to say.")]
    public Text podStatus;
    public Button pickUpButton;

    [Header("Pipe access (hatches)")]
    public GameObject accessRow;
    [Tooltip("One per ChestAccessBlock.AccessMode, in order.")]
    public Button[] accessButtons;
    public Image[] accessImages;
    public Sprite accessOn;
    public Sprite accessOff;

    [Header("Your backpack")]
    public RectTransform playerBoard;
    public UIKit.GridView playerGrid;

    [Header("Item card")]
    public GameObject infoBoard;
    public RectTransform infoHolder;

    [Header("Sizes")]
    public float cell = 76f;
    public float gap = 8f;
    [Tooltip("Board height around the grid.")]
    public float chrome = 138f;
    [Tooltip("Sheet edge to the first row.")]
    public float sheetPad = 16f;
    public float betweenBoards = 12f;
    [Tooltip("Height the two boards share, from the top of the screen to the hotbar.")]
    public float roomForBoards = 916f;
    public float topMargin = 12f;
}
