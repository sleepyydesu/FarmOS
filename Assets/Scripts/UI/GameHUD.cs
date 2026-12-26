// Scripts/UI/GameHUD.cs
//
// The clock, the key hints in the corner, the creative badge, and the prompt under
// the crosshair that says what a key does to the thing you look at.
//
// The prompt has two sources: PlayerInteraction.DescribeTarget (F on a chest, a
// seat, a drone…) and the farming tools, which hand over their line every frame
// through SetToolLines. A line written "F — harvest" gets a key cap.
//
// The look is Resources/UI/GameHUD.prefab (FarmOS ▸ UI ▸ Build In-Game UI). It is
// put on the gameplay canvas by InventoryUI.Create.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class GameHUD : MonoBehaviour
{
    public static GameHUD Instance { get; private set; }

    [Header("Clock")]
    public Text clockText;
    public Image clockIcon;
    public Sprite sun;
    public Sprite moon;

    [Header("Corners")]
    public GameObject keyHints;
    public GameObject creativeBadge;

    [Header("Prompt")]
    public CanvasGroup promptGroup;
    public GameObject[] promptRows;
    public GameObject[] promptCaps;
    public Text[] promptKeys;
    public Text[] promptTexts;

    private static string toolLines, toast;
    private static float toastUntil;

    private readonly List<string> lines = new(), target = new();
    private float nextLook;
    private int shownMinutes = -1;

    public static GameHUD Ensure(Transform hudCanvas)
    {
        if (Instance != null) return Instance;
        var prefab = Resources.Load<GameHUD>("UI/GameHUD");
        if (prefab == null) { Debug.LogWarning("[GameHUD] Resources/UI/GameHUD.prefab is missing (FarmOS ▸ UI ▸ Build In-Game UI)."); return null; }
        GameHUD h = Instantiate(prefab, hudCanvas, false);
        h.name = "GameHUD";
        h.transform.SetAsFirstSibling();   // under the windows
        return h;
    }

    private void Awake()
    {
        Instance = this;
        promptGroup.alpha = 0f;
        toolLines = toast = null;
    }

    private void OnDestroy() { if (Instance == this) Instance = null; }

    /// <summary>What the held tool does here, one line each. Null for nothing.</summary>
    public static void SetToolLines(string text) => toolLines = text;

    /// <summary>A short message under the crosshair.</summary>
    public static void Toast(string text, float seconds)
    {
        toast = text;
        toastUntil = Time.time + seconds;
    }

    private void Update()
    {
        bool playing = !UICursorState.WantsPointer;
        bool wallpaper = WallpaperWorld.IsActive;

        UpdateClock();
        if (keyHints.activeSelf != playing) keyHints.SetActive(playing);
        bool creative = CreativeMode.IsActiveLocally && !wallpaper;
        if (creativeBadge.activeSelf != creative) creativeBadge.SetActive(creative);

        if (Time.unscaledTime >= nextLook)
        {
            nextLook = Time.unscaledTime + 0.1f;
            target.Clear();
            if (playing && PlayerInteraction.Instance != null) PlayerInteraction.Instance.DescribeTarget(target);
        }

        lines.Clear();
        if (playing)
        {
            lines.AddRange(target);
            if (!string.IsNullOrEmpty(toolLines)) lines.AddRange(toolLines.Split('\n'));
            if (toast != null && Time.time < toastUntil) lines.Add(toast);
        }
        ShowPrompt();
    }

    private void ShowPrompt()
    {
        promptGroup.alpha = Mathf.MoveTowards(promptGroup.alpha, lines.Count > 0 ? 1f : 0f, Time.unscaledDeltaTime * 12f);
        if (lines.Count == 0) return;   // keeps the last text while it fades

        // Text can measure short on the frame it first shows, so fit the bubble again as it fades in.
        if (promptGroup.alpha < 1f) LayoutRebuilder.MarkLayoutForRebuild((RectTransform)promptGroup.transform);

        bool changed = false;
        for (int i = 0; i < promptRows.Length; i++)
        {
            bool on = i < lines.Count;
            if (promptRows[i].activeSelf != on) promptRows[i].SetActive(on);
            if (!on) continue;

            string line = lines[i];
            int dash = line.IndexOf(" — ", System.StringComparison.Ordinal);
            string key = dash > 0 ? KeyName(line.Substring(0, dash)) : null;
            string text = key != null ? line.Substring(dash + 3) : line;
            if (text.Length > 0 && char.IsLower(text[0])) text = char.ToUpperInvariant(text[0]) + text.Substring(1);

            if (promptCaps[i].activeSelf != (key != null)) promptCaps[i].SetActive(key != null);
            if (key != null && promptKeys[i].text != key) promptKeys[i].text = key;
            if (promptTexts[i].text != text) { promptTexts[i].text = text; changed = true; }
        }
        if (changed) LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)promptGroup.transform);
    }

    private static string KeyName(string key) => key switch
    {
        "LMB" => "Left click",
        "RMB" => "Right click",
        "HOLD RMB" => "Hold right click",
        "F" => "F",
        _ => null,
    };

    private void UpdateClock()
    {
        DayNightCycle sky = DayNightCycle.Instance;
        if (sky == null) return;
        int minutes = MinutesOfDay(sky);
        if (minutes == shownMinutes) return;
        shownMinutes = minutes;
        clockText.text = $"{minutes / 60:00}:{minutes % 60:00}";
        clockIcon.sprite = IsDaytime(minutes) ? sun : moon;
    }

    /// <summary>Ten at a time: a day is only minutes long.</summary>
    public static int MinutesOfDay(DayNightCycle sky) => Mathf.FloorToInt(sky.timeOfDay * 144f) * 10 % 1440;
    public static bool IsDaytime(int minutes) => minutes >= 360 && minutes < 1080;
}
