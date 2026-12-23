// Scripts/Vehicle/PartSettingsPanel.cs
//
// The settings window for an ENGINE (power level) and a SUSPENSION (stiffness):
// part icon on the left, a tall slider with its levels marked on the right.
// Opened by PartMenuUI when the player presses F on one of them.
//
// The look lives in Resources/UI/PartSettingsPanel.prefab, built by
// FarmOS ▸ UI ▸ Build Part Settings Panel and editable in the editor. Changes
// go through VehicleManager, like the old menu.
using UnityEngine;
using UnityEngine.UI;

public class PartSettingsPanel : MonoBehaviour
{
    public static PartSettingsPanel Instance { get; private set; }

    public CanvasGroup group;
    public Text title;
    public Text level;
    public Image icon;
    public Slider slider;
    [Tooltip("Level marks beside the slider, from the bottom up. Unused ones are hidden.")]
    public Text[] tickLabels;
    public RectTransform[] tickLines;
    public RectTransform tickArea;
    public Text hint;
    public Text status;

    [Header("Fuel (engines)")]
    public GameObject fuelBox;
    public RectTransform fuelFill;
    public Text fuelText;
    [Tooltip("The word over the percentage: FUEL, or CHARGE on an electric engine.")]
    public Text fuelName;
    public Button closeButton;
    [Tooltip("Opens the engine's slots: fuel canisters, or cells in an electric engine.")]
    public Button batteriesButton;

    private VehiclePart part;
    private float lastSent = -10f;

    public static PartSettingsPanel Ensure(Transform hudCanvas)
    {
        if (Instance != null) return Instance;
        var prefab = Resources.Load<PartSettingsPanel>("UI/PartSettingsPanel");
        if (prefab == null) { Debug.LogWarning("[PartSettings] Resources/UI/PartSettingsPanel.prefab is missing (FarmOS ▸ UI ▸ Build Part Settings Panel)."); return null; }
        PartSettingsPanel p = Instantiate(prefab, hudCanvas, false);
        p.name = "PartSettingsPanel";
        p.transform.SetAsLastSibling();
        return p;
    }

    private void Awake()
    {
        Instance = this;
        slider.onValueChanged.AddListener(OnSlider);
        if (batteriesButton != null) batteriesButton.onClick.AddListener(OpenBatteries);
        closeButton.onClick.AddListener(() => PartMenuUI.Instance?.Close());
        SetVisible(false);
    }

    private void OpenBatteries()
    {
        VehiclePart p = part;
        if (p is not EngineBlock) return;
        PartMenuUI.Instance?.Close();
        ContainerUI.Instance?.Open(p);
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void SetVisible(bool on)
    {
        group.alpha = on ? 1f : 0f;
        group.blocksRaycasts = group.interactable = on;
    }

    /// <summary>Shows the panel for this part, if it is one the panel handles.</summary>
    public bool Show(VehiclePart p)
    {
        int min, max;
        switch (p)
        {
            case EngineBlock: min = EngineBlock.MinPowerLevel; max = EngineBlock.MaxPowerLevel; break;
            case SuspensionBlock: min = SuspensionBlock.MinLevel; max = SuspensionBlock.MaxLevel; break;
            default: return false;
        }
        part = p;
        transform.SetAsLastSibling();

        string name = p is EngineBlock ? "Engine" : "Suspension";
        if (p.definition != null && !string.IsNullOrEmpty(p.definition.itemName)) name = p.definition.itemName;
        title.text = name;
        icon.sprite = p.definition != null ? p.definition.icon : null;
        icon.enabled = icon.sprite != null;
        hint.text = p is EngineBlock ? "Drag to adjust engine power" : "Drag to adjust stiffness";
        fuelBox.SetActive(p is EngineBlock);
        bool electric = p is ElectricEngineBlock;
        if (fuelName != null) fuelName.text = electric ? "Charge" : "Fuel";
        if (batteriesButton != null)
        {
            batteriesButton.gameObject.SetActive(p is EngineBlock);
            Text word = batteriesButton.GetComponentInChildren<Text>(true);
            if (word != null) word.text = electric ? "Cells" : "Fuel cans";
        }

        slider.minValue = min;
        slider.maxValue = max;
        slider.wholeNumbers = true;
        slider.SetValueWithoutNotify(Current());

        float h = tickArea.rect.height;
        for (int i = 0; i < tickLabels.Length; i++)
        {
            int l = min + i;
            bool used = l <= max;
            tickLabels[i].gameObject.SetActive(used);
            if (i < tickLines.Length) tickLines[i].gameObject.SetActive(used);
            if (!used) continue;
            float y = (l - min) / (float)(max - min) * h - h * 0.5f;
            tickLabels[i].rectTransform.anchoredPosition = new Vector2(tickLabels[i].rectTransform.anchoredPosition.x, y);
            if (i < tickLines.Length) tickLines[i].anchoredPosition = new Vector2(tickLines[i].anchoredPosition.x, y);
            tickLabels[i].text = l == max ? "Max" : (l == 0 ? "Off" : l.ToString());
        }

        lastSent = -10f;
        SetVisible(true);
        Refresh();
        return true;
    }

    public void Hide()
    {
        part = null;
        SetVisible(false);
    }

    private int Current() => part switch
    {
        EngineBlock e => e.powerLevel,
        SuspensionBlock s => s.stiffnessLevel,
        _ => 0,
    };

    private void OnSlider(float v)
    {
        int l = Mathf.RoundToInt(v);
        lastSent = Time.unscaledTime;
        switch (part)
        {
            case EngineBlock e: VehicleManager.Instance?.RequestSetEnginePower(e, l); break;
            case SuspensionBlock s: VehicleManager.Instance?.RequestSetSuspension(s, l); break;
        }
        level.text = LevelText(l);
    }

    private string LevelText(int l) => part is EngineBlock && l == 0 ? "Off" : $"Level {l}";

    private void Update()
    {
        if (part == null) return;
        Refresh();
    }

    private void Refresh()
    {
        // While dragging, the slider leads; the server's answer catches up after.
        if (Time.unscaledTime - lastSent > 0.6f)
        {
            slider.SetValueWithoutNotify(Current());
            level.text = LevelText(Current());
        }

        if (part is EngineBlock e)
        {
            fuelFill.anchorMax = new Vector2(1f, e.InternalFuel01);
            fuelText.text = $"{Mathf.RoundToInt(e.InternalFuel01 * 100f)}%";
            status.text = e.IsOff ? "Off"
                        : !e.ControlsAllow ? "Waiting for its switch"
                        : !e.HasFuel && e.internalFuel <= 0f ? (e.BurnsFluid ? "Out of fuel" : "Out of charged cells")
                        : (e.HasDriverSeat ? "Driven by a seat, " : "Running by itself, ") + "on " + e.CurrentFuelName;
        }
        else if (part is SuspensionBlock)
        {
            status.text = "Higher is stiffer. 5 is the default.";
        }
    }
}
