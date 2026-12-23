// Scripts/Vehicle/PartMenuPanel.cs
//
// The board PartMenuUI fills for tanks, valves, pumps and power blocks: some text, a
// level bar, a row of choices, up to two buttons and a note. Rows that aren't used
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
    public Text info;

    [Header("Level bar")]
    public GameObject barRow;
    public RectTransform barFill;
    public Text barText;

    [Header("Choices")]
    public GameObject choiceRow;
    public Text choiceLabel;
    public Button[] choices;
    public Image[] choiceImages;
    public Text[] choiceTexts;
    public Sprite choiceOn;
    public Sprite choiceOff;

    [Header("Buttons")]
    public GameObject actionRow;
    public Button[] actions;
    public Text[] actionTexts;

    public Text note;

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
    public void Begin(string infoText, string noteText = null)
    {
        Set(info, infoText);
        Set(note, noteText);
        if (note.gameObject.activeSelf != !string.IsNullOrEmpty(noteText)) note.gameObject.SetActive(!string.IsNullOrEmpty(noteText));
        usedBar = usedChoices = false;
        usedActions = 0;
    }

    private bool usedBar, usedChoices;
    private int usedActions;

    public void Bar(float level01, string text)
    {
        usedBar = true;
        barFill.anchorMax = new Vector2(Mathf.Clamp01(level01), 1f);
        Set(barText, text);
    }

    public void Choices(string label, string[] names, int current, Action<int> pick)
    {
        usedChoices = true;
        onChoice = pick;
        Set(choiceLabel, label);
        for (int i = 0; i < choices.Length; i++)
        {
            bool on = i < names.Length;
            if (choices[i].gameObject.activeSelf != on) choices[i].gameObject.SetActive(on);
            if (!on) continue;
            Set(choiceTexts[i], names[i]);
            choiceImages[i].sprite = i == current ? choiceOn : choiceOff;
        }
    }

    public void Action(string label, Action click)
    {
        if (usedActions >= actions.Length) return;
        Set(actionTexts[usedActions], label);
        onAction[usedActions++] = click;
    }

    public void End()
    {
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
