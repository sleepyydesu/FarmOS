// Scripts/UI/PauseMenu.cs
//
// The Escape menu: Resume / Save / Options / Save & Quit.
//
// Built at runtime from UIKit like every other window in the project, so it
// needs no scene setup and picks up the same panel colours as the inventory
// and container windows.
//
// ESCAPE IS SHARED. ContainerUI already closes itself on Escape, and the
// inventory and the laptop are both windows a player expects Escape to back out
// of before it means "pause". So the key is handled as a stack, closing the
// topmost thing first (see HandleEscape) — which is why this checks the other
// windows instead of just toggling itself.
//
// PAUSING TIME is gated to solo play. Freezing Time.timeScale stops FishNet's
// tick along with everything else, which is exactly what you want when you are
// the only one in the world and precisely what you must not do to someone
// else's session. So a host with guests gets a menu that does not stop the
// clock, the same way Scrap Mechanic behaves.
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public class PauseMenu : MonoBehaviour
{
    public static PauseMenu Instance { get; private set; }

    /// <summary>True while the pause menu owns the screen. Read by input gates.</summary>
    public static bool IsOpen { get; private set; }

    private const string MainMenuScene = "MainMenu";

    private Canvas       canvas;
    private RectTransform root;
    private GameObject   mainPanel;
    private GameObject   optionsPanel;
    private Text         statusLabel;
    private Text         worldLabel;
    private Text         saveButtonLabel;

    private bool timeFrozen;
    private float statusClearAt;

    // ══════════════════════════════════════════════════════════════════════════
    //  Bootstrap
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Installs itself once a world is running.
    ///
    /// Driven from a RuntimeInitializeOnLoadMethod rather than a scene object so
    /// GameWorld needs no setup, and gated on the local player existing so the
    /// main menu — which is ordinary pointer UI where Escape means nothing —
    /// never gets one.
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        if (Object.FindFirstObjectByType<Installer>() != null) return;

        var go = new GameObject("~PauseMenuInstaller") { hideFlags = HideFlags.HideInHierarchy };
        go.AddComponent<Installer>();
        DontDestroyOnLoad(go);
    }

    private sealed class Installer : MonoBehaviour
    {
        private void Update()
        {
            if (Instance != null) return;
            if (PlayerInventory.LocalInstance == null) return;   // not in a world yet

            var go = new GameObject("PauseMenu");
            go.AddComponent<PauseMenu>();
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Lifecycle
    // ══════════════════════════════════════════════════════════════════════════

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;

        InventoryUI.EnsureEventSystem();
        BuildUI();
        SetOpen(false);

        ControlSettings.Apply();
        SaveManager.Ensure();
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        Thaw();
        IsOpen   = false;
        Instance = null;
    }

    private void Update()
    {
        // The player object going away means we left the world — the menu
        // belongs to a session, not to the app.
        if (PlayerInventory.LocalInstance == null) { Destroy(gameObject); return; }

        HandleEscape();

        if (statusClearAt > 0f && Time.unscaledTime > statusClearAt)
        {
            statusClearAt = 0f;
            SetStatus("");
        }
    }

    /// <summary>
    /// Escape closes the topmost thing. Only when nothing else is up does it
    /// mean "pause" — and ContainerUI is skipped entirely because it handles the
    /// key itself, so claiming it here would close the chest AND open the menu
    /// on one press.
    /// </summary>
    private void HandleEscape()
    {
        if (Keyboard.current == null) return;
        if (!Keyboard.current.escapeKey.wasPressedThisFrame) return;

        if (IsOpen) { SetOpen(false); return; }

        if (ContainerUI.IsOpen) return;                       // it closes itself

        if (LaptopUI.IsOpen)
        {
            FarmOS.OS.FarmDesktop.Instance?.Close();
            return;
        }

        if (PartMenuUI.IsOpen) { PartMenuUI.Instance.Close(); return; }

        if (InventorySystem.IsInventoryOpen)
        {
            InventoryUI.Instance?.SetInventoryOpen(false);
            return;
        }

        SetOpen(true);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Open / close
    // ══════════════════════════════════════════════════════════════════════════

    public void SetOpen(bool open)
    {
        IsOpen = open;
        if (canvas != null) canvas.enabled = open;

        if (open)
        {
            ShowPanel(mainPanel);
            RefreshLabels();
            Freeze();
        }
        else
        {
            Thaw();
            SetStatus("");
        }

        UICursorState.Refresh();
    }

    /// <summary>
    /// Stops the clock, but only when nobody else is connected.
    ///
    /// Time.timeScale = 0 halts FishNet's tick as well as gameplay. Solo, that
    /// is a true pause and exactly what is wanted. With guests in the world it
    /// would stall their session from your keyboard, so the menu simply doesn't
    /// stop time in multiplayer.
    /// </summary>
    private void Freeze()
    {
        if (timeFrozen || !IsSolo) return;
        timeFrozen = true;
        Time.timeScale = 0f;
    }

    private void Thaw()
    {
        if (!timeFrozen) return;
        timeFrozen = false;
        Time.timeScale = 1f;
    }

    private static bool IsSolo
    {
        get
        {
            var nm = FishNet.InstanceFinder.NetworkManager;
            if (nm == null) return true;                                   // offline test scene
            if (FishNet.InstanceFinder.IsClientOnlyStarted) return false;  // someone else's world
            if (!FishNet.InstanceFinder.IsServerStarted) return true;
            return nm.ServerManager.Clients.Count <= 1;                    // just us
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Buttons
    // ══════════════════════════════════════════════════════════════════════════

    private void OnSave()
    {
        SaveManager sm = SaveManager.Instance;
        if (sm == null) { SetStatus("No save session.", 3f); return; }

        if (!sm.CanSave)
        {
            SetStatus(FishNet.InstanceFinder.IsClientOnlyStarted
                ? "Only the host can save this world."
                : "Can't save right now.", 3f);
            return;
        }

        // Unfreeze for the capture: nothing here needs the clock, but a save
        // taken at timeScale 0 has produced odd interpolated transforms in
        // testing, and the freeze goes straight back on afterwards.
        bool wasFrozen = timeFrozen;
        Thaw();
        bool ok = sm.SaveNow();
        if (wasFrozen) Freeze();

        SetStatus(ok ? sm.LastSaveSummary : "Save failed — see the log.", 4f);
        RefreshLabels();
    }

    private void OnSaveAndQuit()
    {
        SaveManager sm = SaveManager.Instance;
        Thaw();
        IsOpen = false;

        if (sm != null && sm.CanSave) sm.SaveAndQuitToMenu(MainMenuScene);
        else if (sm != null)          sm.QuitToMenu(MainMenuScene);
        else                          UnityEngine.SceneManagement.SceneManager.LoadScene(MainMenuScene);
    }

    private void OnQuitWithoutSaving()
    {
        Thaw();
        IsOpen = false;

        if (SaveManager.Instance != null) SaveManager.Instance.QuitToMenu(MainMenuScene);
        else UnityEngine.SceneManagement.SceneManager.LoadScene(MainMenuScene);
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  UI
    // ══════════════════════════════════════════════════════════════════════════

    private void BuildUI()
    {
        var canvasGo = new GameObject("PauseCanvas");
        canvasGo.transform.SetParent(transform, false);

        canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 200;   // above every gameplay window

        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode         = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight  = 0.5f;

        canvasGo.AddComponent<GraphicRaycaster>();
        root = canvas.GetComponent<RectTransform>();

        // Dim the world behind, and swallow clicks so nothing underneath reacts.
        RectTransform shade = UIKit.Img("Shade", root, Vector2.zero, Vector2.one,
            Vector2.zero, Vector2.zero, new Color(0f, 0f, 0f, 0.72f), false);
        shade.offsetMin = Vector2.zero;
        shade.offsetMax = Vector2.zero;

        mainPanel    = BuildMainPanel();
        optionsPanel = BuildOptionsPanel();
    }

    private GameObject BuildMainPanel()
    {
        RectTransform panel = UIKit.Img("Main", root, UIKit.C, UIKit.C,
            new Vector2(420, 470), Vector2.zero, UIKit.PanelBg, true);

        UIKit.Txt("Title", panel, "Paused", 30, FontStyle.Bold, TextAnchor.MiddleCenter,
            UIKit.C, UIKit.C, new Vector2(380, 40), new Vector2(0, 186))
            .color = UIKit.Gold;

        worldLabel = UIKit.Txt("World", panel, "", 15, FontStyle.Normal, TextAnchor.MiddleCenter,
            UIKit.C, UIKit.C, new Vector2(380, 24), new Vector2(0, 152));
        worldLabel.color = UIKit.Muted;

        Divider(panel, 130);

        float y = 82f;
        Button(panel, "Resume",            new Vector2(0, y),        () => SetOpen(false));
        saveButtonLabel =
        Button(panel, "Save World",        new Vector2(0, y -  62f), OnSave);
        Button(panel, "Options",           new Vector2(0, y - 124f), () => ShowPanel(optionsPanel));
        Button(panel, "Save & Quit",       new Vector2(0, y - 186f), OnSaveAndQuit);
        Button(panel, "Quit without Saving", new Vector2(0, y - 244f), OnQuitWithoutSaving, 13,
               new Color(0.20f, 0.10f, 0.10f, 1f));

        statusLabel = UIKit.Txt("Status", panel, "", 14, FontStyle.Italic, TextAnchor.MiddleCenter,
            UIKit.C, UIKit.C, new Vector2(390, 22), new Vector2(0, -212));
        statusLabel.color = UIKit.Muted;

        return panel.gameObject;
    }

    private GameObject BuildOptionsPanel()
    {
        RectTransform panel = UIKit.Img("Options", root, UIKit.C, UIKit.C,
            new Vector2(480, 430), Vector2.zero, UIKit.PanelBg, true);

        UIKit.Txt("Title", panel, "Options", 28, FontStyle.Bold, TextAnchor.MiddleCenter,
            UIKit.C, UIKit.C, new Vector2(440, 40), new Vector2(0, 168))
            .color = UIKit.Gold;

        Divider(panel, 140);

        // ── Foliage quality ───────────────────────────────────────────────────
        Label(panel, "Foliage Quality", new Vector2(0, 100));
        Cycler(panel, new Vector2(0, 66),
            new[] { "Off", "Low", "Medium", "High", "Very High" },
            (int)GraphicsSettings.FoliageQuality,
            i => GraphicsSettings.FoliageQuality = (FoliageQuality)i);

        // ── Mouse sensitivity ─────────────────────────────────────────────────
        Label(panel, "Mouse Sensitivity", new Vector2(0, 20));
        var sensValue = Cycler(panel, new Vector2(0, -14),
            SensitivitySteps(), NearestSensitivityStep(),
            i => ControlSettings.MouseSensitivity = SensitivityValues[i]);

        // ── Autosave ──────────────────────────────────────────────────────────
        Label(panel, $"Autosave (every {Mathf.RoundToInt(SaveManager.AutosaveIntervalSeconds / 60f)} min)",
              new Vector2(0, -60));
        Cycler(panel, new Vector2(0, -94),
            new[] { "Off", "On" },
            SaveManager.AutosaveEnabled ? 1 : 0,
            i => SaveManager.AutosaveEnabled = i == 1);

        Button(panel, "Back", new Vector2(0, -164), () => ShowPanel(mainPanel));

        panel.gameObject.SetActive(false);
        return panel.gameObject;
    }

    // Sensitivity is offered as steps rather than a slider: the cycler is
    // already built and proven here, and a handful of named steps is easier to
    // land on than a 0.02-wide target on a drag bar.
    private static readonly float[] SensitivityValues = { 0.04f, 0.07f, 0.10f, 0.15f, 0.22f, 0.32f };

    private static string[] SensitivitySteps()
        => new[] { "Very Low", "Low", "Normal", "High", "Very High", "Extreme" };

    private static int NearestSensitivityStep()
    {
        float current = ControlSettings.MouseSensitivity;
        int best = 2;
        float bestDelta = float.MaxValue;
        for (int i = 0; i < SensitivityValues.Length; i++)
        {
            float d = Mathf.Abs(SensitivityValues[i] - current);
            if (d < bestDelta) { bestDelta = d; best = i; }
        }
        return best;
    }

    private void ShowPanel(GameObject panel)
    {
        mainPanel.SetActive(panel == mainPanel);
        optionsPanel.SetActive(panel == optionsPanel);
    }

    private void RefreshLabels()
    {
        SaveManager sm = SaveManager.Instance;

        if (worldLabel != null)
            worldLabel.text = sm != null && !string.IsNullOrEmpty(sm.ActiveSlotId)
                ? $"{sm.ActiveWorldName}   ·   {FormatPlayTime(sm.PlaySeconds)}"
                : "Unsaved session";

        if (saveButtonLabel != null)
        {
            bool canSave = sm != null && sm.CanSave;
            saveButtonLabel.text  = canSave ? "Save World" : "Save World (host only)";
            saveButtonLabel.color = canSave ? Color.white : UIKit.Dim;
        }
    }

    private static string FormatPlayTime(int seconds)
    {
        int h = seconds / 3600;
        int m = (seconds % 3600) / 60;
        return h > 0 ? $"{h}h {m}m played" : $"{m}m played";
    }

    private void SetStatus(string message, float seconds = 0f)
    {
        if (statusLabel != null) statusLabel.text = message;
        statusClearAt = seconds > 0f ? Time.unscaledTime + seconds : 0f;
    }

    // ── Small builders ────────────────────────────────────────────────────────

    private static void Divider(RectTransform parent, float y)
        => UIKit.Img("Divider", parent, UIKit.C, UIKit.C,
                     new Vector2(360, 1), new Vector2(0, y), UIKit.Divider, false);

    private static Text Label(RectTransform parent, string text, Vector2 pos)
    {
        Text t = UIKit.Txt("Label_" + text, parent, text, 15, FontStyle.Normal,
            TextAnchor.MiddleCenter, UIKit.C, UIKit.C, new Vector2(420, 22), pos);
        t.color = UIKit.Muted;
        return t;
    }

    private static Text Button(RectTransform parent, string label, Vector2 pos,
                               System.Action onClick, int fontSize = 17, Color? tint = null)
    {
        RectTransform rt = UIKit.Img("Btn_" + label, parent, UIKit.C, UIKit.C,
            new Vector2(300, 48), pos, tint ?? UIKit.SubPanel, true);

        Text text = UIKit.Txt("Label", rt, label, fontSize, FontStyle.Normal,
            TextAnchor.MiddleCenter, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        text.rectTransform.offsetMin = Vector2.zero;
        text.rectTransform.offsetMax = Vector2.zero;

        Hover(rt.gameObject, tint ?? UIKit.SubPanel);
        UIKit.AddClick(rt.gameObject, onClick);
        return text;
    }

    /// <summary>A "&lt; Value &gt;" row, mirroring the main menu's cycler.</summary>
    private static Text Cycler(RectTransform parent, Vector2 pos, string[] options,
                               int initialIndex, System.Action<int> onChanged)
    {
        int index = Mathf.Clamp(initialIndex, 0, options.Length - 1);

        Text value = UIKit.Txt("Cycler", parent, options[index], 17, FontStyle.Bold,
            TextAnchor.MiddleCenter, UIKit.C, UIKit.C, new Vector2(200, 34), pos);

        Arrow(parent, "<", pos + new Vector2(-124, 0), () =>
        {
            index = (index - 1 + options.Length) % options.Length;
            value.text = options[index];
            onChanged(index);
        });

        Arrow(parent, ">", pos + new Vector2(124, 0), () =>
        {
            index = (index + 1) % options.Length;
            value.text = options[index];
            onChanged(index);
        });

        return value;
    }

    private static void Arrow(RectTransform parent, string glyph, Vector2 pos, System.Action onClick)
    {
        RectTransform rt = UIKit.Img("Arrow_" + glyph, parent, UIKit.C, UIKit.C,
            new Vector2(38, 34), pos, UIKit.SubPanel, true);

        Text t = UIKit.Txt("Label", rt, glyph, 18, FontStyle.Bold, TextAnchor.MiddleCenter,
            Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        t.rectTransform.offsetMin = Vector2.zero;
        t.rectTransform.offsetMax = Vector2.zero;

        Hover(rt.gameObject, UIKit.SubPanel);
        UIKit.AddClick(rt.gameObject, onClick);
    }

    /// <summary>
    /// Pointer feedback without a Button component. UIKit.AddClick uses
    /// EventTrigger, and a Button's own transition would fight the sprite swap,
    /// so hover is two more EventTrigger entries on the same object.
    /// </summary>
    private static void Hover(GameObject go, Color normal)
    {
        var image = go.GetComponent<Image>();
        if (image == null) return;

        Color hot = new(
            Mathf.Min(1f, normal.r + 0.10f),
            Mathf.Min(1f, normal.g + 0.10f),
            Mathf.Min(1f, normal.b + 0.10f),
            normal.a);

        var trigger = go.GetComponent<EventTrigger>() ?? go.AddComponent<EventTrigger>();

        var enter = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
        enter.callback.AddListener(_ => image.color = hot);
        trigger.triggers.Add(enter);

        var exit = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
        exit.callback.AddListener(_ => image.color = normal);
        trigger.triggers.Add(exit);
    }
}
