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
    public StatChips status;
    [Tooltip("On the slider; explains what the levels do.")]
    public HoverTip sliderTip;

    [Header("Fuel (engines)")]
    public GameObject fuelBox;
    public RectTransform fuelFill;
    public Text fuelText;
    [Tooltip("A fuel drop, or a battery on an electric engine.")]
    public Image fuelIcon;
    public Button closeButton;
    [Tooltip("Opens the engine's slots: fuel canisters, or cells in an electric engine.")]
    public Button batteriesButton;
    public Text batteriesText;
    public Image batteriesIcon;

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
        sliderTip.text = p is EngineBlock ? "Drag to set the engine's power" : "Drag to set the stiffness. Higher is stiffer, 5 is the default.";
        fuelBox.SetActive(p is EngineBlock);
        bool electric = p is ElectricEngineBlock;
        fuelIcon.sprite = StatIcons.Of(electric ? Stat.Battery : Stat.Fuel);
        batteriesText.text = electric ? "Cells" : "Cans";
        StatChip.Centre(batteriesIcon, batteriesText, StatIcons.Of(electric ? Stat.Cell : Stat.Canister), 4f);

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

    private string LevelText(int l) => part is not EngineBlock ? $"Stiffness {l}" : l == 0 ? "Off" : $"Power {l}";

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

        status.Begin();
        if (part is EngineBlock e)
        {
            fuelFill.anchorMax = new Vector2(1f, e.InternalFuel01);
            fuelText.text = $"{Mathf.RoundToInt(e.InternalFuel01 * 100f)}%";
            if (e.IsOff) status.Add(Stat.Power, "Off", "Raise the slider to turn it on");
            else if (!e.ControlsAllow) status.Add(Stat.Switch, "Off", "Waiting for its switch", Tone.Warn);
            else if (e.HasDriverSeat) status.Add(Stat.Seat, "", "Driven from a seat", Tone.Good, StatIcons.Of(Stat.Check));
            else status.Add(Stat.Run, "", "Runs by itself", Tone.Good);
            ContainerUI.AddSource(status, e);
        }
        status.End();
    }
}
