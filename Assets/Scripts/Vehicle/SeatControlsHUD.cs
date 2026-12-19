// Scripts/Vehicle/SeatControlsHUD.cs
//
// Sitting in a seat that has switches or buttons wired to it, the hotbar is
// swapped for the seat's bar (Scrap Mechanic style): one slot per control, in
// the order they were wired, keys 1 to 0. A switch flips on each press, a
// button is on while its key is held. The lamp in each slot shows the state.
//
// Also lets go of a button held down by hand (F) when F comes up.
//
// The look lives in Resources/UI/SeatControls.prefab, built by
// FarmOS ▸ UI ▸ Build Seat Controls Bar and editable in the editor. It is put
// on the gameplay HUD canvas by InventoryUI.Create.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public class SeatControlsHUD : MonoBehaviour
{
    public static SeatControlsHUD Instance { get; private set; }

    /// <summary>The seat's bar is up, so the number keys belong to it.</summary>
    public static bool Active => Instance != null && Instance.active;

    public CanvasGroup group;
    [Tooltip("One per key, 1 to 0.")]
    public CanvasGroup[] slots;
    public Image[] icons;
    public Image[] lamps;
    public Text[] names;

    public Color lampOn = new(0.30f, 1f, 0.40f);
    public Color lampOff = new(0.35f, 0.10f, 0.08f);

    private readonly List<ControlBlock> controls = new();
    private readonly bool[] keyHeld = new bool[DriverSeatBlock.MaxControls];
    private bool active;
    private ControlBlock heldByHand;

    public static SeatControlsHUD Ensure(Transform hudCanvas)
    {
        if (Instance != null) return Instance;
        var prefab = Resources.Load<SeatControlsHUD>("UI/SeatControls");
        if (prefab == null) { Debug.LogWarning("[SeatControls] Resources/UI/SeatControls.prefab is missing (FarmOS ▸ UI ▸ Build Seat Controls Bar)."); return null; }
        SeatControlsHUD h = Instantiate(prefab, hudCanvas, false);
        h.name = "SeatControls";
        h.transform.SetAsFirstSibling();
        return h;
    }

    private void Awake()
    {
        Instance = this;
        group.alpha = 0f;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    /// <summary>F on a control while standing: a switch flips, a button stays down until F comes up.</summary>
    public static void PressByHand(ControlBlock control)
    {
        if (control == null || VehicleManager.Instance == null) return;
        VehicleManager.Instance.RequestControl(control, true);
        if (control.momentary && Instance != null) Instance.heldByHand = control;
    }

    private void Update()
    {
        // A button held by hand comes up with F.
        if (heldByHand != null && (InputManager.Instance == null || !InputManager.Instance.InteractHeld))
        {
            VehicleManager.Instance?.RequestControl(heldByHand, false);
            heldByHand = null;
        }

        PlayerController player = PlayerController.Instance;
        DriverSeatBlock seat = player != null ? player.CurrentSeat : null;
        if (seat != null) seat.GetControls(controls);
        else controls.Clear();

        bool wasActive = active;
        active = controls.Count > 0;
        if (active != wasActive)
        {
            InventoryUI.Instance?.SetHotbarVisible(!active);
            if (!active) System.Array.Clear(keyHeld, 0, keyHeld.Length);
        }
        group.alpha = Mathf.MoveTowards(group.alpha, active ? 1f : 0f, Time.unscaledDeltaTime * 8f);
        if (!active) return;

        for (int i = 0; i < slots.Length; i++)
        {
            ControlBlock c = i < controls.Count ? controls[i] : null;
            slots[i].alpha = c != null ? 1f : 0.35f;
            icons[i].enabled = c != null && c.definition != null && c.definition.icon != null;
            if (icons[i].enabled) icons[i].sprite = c.definition.icon;
            lamps[i].enabled = c != null;
            if (c != null) lamps[i].color = c.IsOn ? lampOn : lampOff;
            if (names != null && i < names.Length && names[i] != null)
                names[i].text = c == null ? "" : c.momentary ? "Button" : "Switch";
        }

        if (UICursorState.WantsPointer || Keyboard.current == null || VehicleManager.Instance == null) return;
        for (int i = 0; i < controls.Count && i < keyHeld.Length; i++)
        {
            bool down = Keyboard.current[i == 9 ? Key.Digit0 : Key.Digit1 + i].isPressed;
            if (down == keyHeld[i]) continue;
            keyHeld[i] = down;
            ControlBlock c = controls[i];
            if (down) VehicleManager.Instance.RequestControl(c, true);
            else if (c.momentary) VehicleManager.Instance.RequestControl(c, false);
        }
    }
}
