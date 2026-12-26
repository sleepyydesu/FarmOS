// Scripts/Vehicle/PartMenuPanel.cs
//
// The board PartMenuUI fills for tanks, valves, pumps and power blocks: a row of
// pictures with values, a level bar, a row of choices and up to two buttons. Rows that aren't used
// are hidden and the board shrinks to fit.
//
// The look is Resources/UI/PartMenuPanel.prefab (FarmOS ▸ UI ▸ Build In-Game UI).
using System;
using UnityEngine;
using UnityEngine.UI;

public class PartMenuPanel : MonoBehaviour
{
    public static PartMenuPanel Instance { get; private set; }

    public CanvasGroup group;
    public Text title;
    public Image icon;
    public Button closeButton;
    public StatChips chips;

    [Header("Level bar")]
    public GameObject barRow;
    public RectTransform barFill;
    public Image barIcon;
    public Text barText;

    [Header("Choices")]
    public GameObject choiceRow;
    public Button[] choices;
    public Image[] choiceImages;
    public Image[] choiceIcons;
    public HoverTip[] choiceTips;
    public Sprite choiceOn;
    public Sprite choiceOff;

    [Header("Buttons")]
    public GameObject actionRow;
    public Button[] actions;
    public Text[] actionTexts;
    public Image[] actionIcons;
    public HoverTip[] actionTips;

    private Action<int> onChoice;
    private readonly Action[] onAction = new Action[2];

    public static PartMenuPanel Ensure(Transform hudCanvas)
    {
        if (Instance != null) return Instance;
        var prefab = Resources.Load<PartMenuPanel>("UI/PartMenuPanel");
        if (prefab == null) { Debug.LogWarning("[PartMenu] Resources/UI/PartMenuPanel.prefab is missing (FarmOS ▸ UI ▸ Build In-Game UI)."); return null; }
        PartMenuPanel p = Instantiate(prefab, hudCanvas, false);
        p.name = "PartMenuPanel";
        p.transform.SetAsLastSibling();
        return p;
    }

    private void Awake()
    {
        Instance = this;
        closeButton.onClick.AddListener(() => PartMenuUI.Instance?.Close());
        for (int i = 0; i < choices.Length; i++) { int n = i; choices[i].onClick.AddListener(() => onChoice?.Invoke(n)); }
        for (int i = 0; i < actions.Length; i++) { int n = i; actions[i].onClick.AddListener(() => onAction[n]?.Invoke()); }
        Hide();
    }

    private void OnDestroy() { if (Instance == this) Instance = null; }

    public void Show(string name, Sprite sprite)
    {
        title.text = name;
        icon.sprite = sprite;
        icon.enabled = sprite != null;
        transform.SetAsLastSibling();
        group.alpha = 1f;
        group.interactable = group.blocksRaycasts = true;
    }

    public void Hide()
    {
        group.alpha = 0f;
        group.interactable = group.blocksRaycasts = false;
    }

    /// <summary>Clears the optional rows; call before filling the board each time.</summary>
    public void Begin()
    {
        chips.Begin();
        usedBar = usedChoices = false;
        usedActions = 0;
    }

    private bool usedBar, usedChoices;
    private int usedActions;

    public void Bar(float level01, Stat icon, string text)
    {
        usedBar = true;
        barFill.anchorMax = new Vector2(Mathf.Clamp01(level01), 1f);
        Set(barText, text);
        StatChip.Centre(barIcon, barText, StatIcons.Of(icon));
    }

    public void Choices(Stat[] icons, string[] tips, int current, Action<int> pick)
    {
        usedChoices = true;
        onChoice = pick;
        for (int i = 0; i < choices.Length; i++)
        {
            bool on = i < icons.Length;
            if (choices[i].gameObject.activeSelf != on) choices[i].gameObject.SetActive(on);
            if (!on) continue;
            choiceIcons[i].sprite = StatIcons.Of(icons[i]);
            choiceTips[i].text = tips[i];
            choiceImages[i].sprite = i == current ? choiceOn : choiceOff;
        }
    }

    public void Action(Stat icon, string label, Action click, string tip = null)
    {
        if (usedActions >= actions.Length) return;
        Set(actionTexts[usedActions], label);
        StatChip.Centre(actionIcons[usedActions], actionTexts[usedActions], StatIcons.Of(icon));
        actionTips[usedActions].text = tip;
        onAction[usedActions++] = click;
    }

    public void End()
    {
        chips.End();
        if (barRow.activeSelf != usedBar) barRow.SetActive(usedBar);
        if (choiceRow.activeSelf != usedChoices) choiceRow.SetActive(usedChoices);
        if (actionRow.activeSelf != usedActions > 0) actionRow.SetActive(usedActions > 0);
        for (int i = 0; i < actions.Length; i++)
            if (actions[i].gameObject.activeSelf != i < usedActions) actions[i].gameObject.SetActive(i < usedActions);
    }

    private static void Set(Text t, string value)
    {
        value ??= "";
        if (t.text != value) t.text = value;
    }
}
