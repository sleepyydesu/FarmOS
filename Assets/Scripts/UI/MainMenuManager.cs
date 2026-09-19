// Scripts/UI/MainMenuManager.cs
// Builds the main menu UI entirely at runtime — no scene setup needed.
// Just attach this script to any GameObject in the MainMenu scene.
//
// Two ways into a world now: New World (pick a seed, get a fresh island) and
// Load World (pick one of your saves). Continue is a shortcut for "load the one
// I played last", which is what you want ninety-nine times out of a hundred and
// is why it sits at the top.
//
// Loading happens in TWO STEPS, and the order matters. The save file is decoded
// HERE, in the menu, before anything is hosted — so a corrupt or
// newer-than-this-build file fails while there is still a menu to show the error
// on, instead of dropping the player into a world that cannot be finished. Only
// once the decode succeeds does the host start and the scene load.
using FishNet;
using FishNet.Managing.Scened;
using FishNet.Transporting;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

public class MainMenuManager : MonoBehaviour
{
    [Header("Settings")]
    [SerializeField] private string gameSceneName = "GameWorld";
    [SerializeField] private ushort port          = 7777;

    // ── UI roots ──────────────────────────────────────────────────────────────
    private GameObject mainPanel;
    private GameObject multiPanel;
    private GameObject joinPanel;
    private GameObject settingsPanel;
    private GameObject newWorldPanel;
    private GameObject loadPanel;
    private GameObject newWorldReturnPanel; // panel Back returns to (mainPanel or multiPanel)
    private Text       statusText;
    private Text       loadStatusText;
    private InputField ipInput;
    private InputField seedInput;
    private InputField nameInput;
    private Difficulty newWorldDifficulty;
    private bool       _hosting;

    // Scroll content the world rows are rebuilt into every time the panel opens.
    private RectTransform worldListContent;

    /// <summary>Slot awaiting a second click on Delete, so one misclick can't wipe a world.</summary>
    private string deleteArmedSlot;

    private void Start()
    {
        // The menu is where a session's save slot is chosen, so the manager that
        // holds it has to exist before any button is pressed. It survives the
        // scene load into GameWorld and back out again.
        SaveManager.Ensure();

        BuildUI();

        if (InstanceFinder.ClientManager != null)
            InstanceFinder.ClientManager.OnClientConnectionState += OnClientState;
    }

    private void OnDestroy()
    {
        if (InstanceFinder.ClientManager != null)
            InstanceFinder.ClientManager.OnClientConnectionState -= OnClientState;
    }

    // ── UI builder ────────────────────────────────────────────────────────────
    private void BuildUI()
    {
        // EventSystem (required for button clicks)
        if (FindFirstObjectByType<EventSystem>() == null)
        {
            var es = new GameObject("EventSystem");
            es.AddComponent<EventSystem>();
            es.AddComponent<InputSystemUIInputModule>();
        }

        // Canvas
        var canvasGo = new GameObject("MenuCanvas");
        var canvas   = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 10;
        canvasGo.AddComponent<CanvasScaler>().uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        canvasGo.AddComponent<GraphicRaycaster>();

        var root = canvas.GetComponent<RectTransform>();

        // Background
        var bg = MakeImage(root, "Background", Color.black);
        Fill(bg.rectTransform);

        // Panels
        mainPanel     = MakePanel(root, "MainPanel");
        multiPanel    = MakePanel(root, "MultiPanel");
        joinPanel     = MakePanel(root, "JoinPanel");
        settingsPanel = MakePanel(root, "SettingsPanel");
        newWorldPanel = MakePanel(root, "NewWorldPanel");
        loadPanel     = MakePanel(root, "LoadPanel");

        // ── Main panel ────────────────────────────────────────────────────────
        var title = MakeText(mainPanel.GetComponent<RectTransform>(), "FarmOS",
            48, TextAnchor.UpperCenter, new Vector2(0, 190));

        // Continue is built only when there is something to continue — an
        // always-present button that reports "no worlds yet" on click is worse
        // than no button, and on a fresh install there is nothing to point at.
        SaveHeader recent = SaveSlots.MostRecent();
        float y = recent != null ? 90f : 55f;

        if (recent != null)
        {
            MakeButton(mainPanel.GetComponent<RectTransform>(), "Continue",
                new Vector2(0, y), () => LoadWorld(recent.slotId));

            MakeText(mainPanel.GetComponent<RectTransform>(),
                $"{recent.worldName}  ·  {recent.PlayTimeShort}  ·  {recent.SizeShort}",
                13, TextAnchor.MiddleCenter, new Vector2(0, y - 34f))
                .color = new Color(0.55f, 0.55f, 0.55f);

            y -= 72f;
        }

        MakeButton(mainPanel.GetComponent<RectTransform>(), "New World",
            new Vector2(0, y),         () => OpenNewWorldPanel(mainPanel));
        MakeButton(mainPanel.GetComponent<RectTransform>(), "Load World",
            new Vector2(0, y -  65f),  OpenLoadPanel);
        MakeButton(mainPanel.GetComponent<RectTransform>(), "Multiplayer",
            new Vector2(0, y - 130f),  () => Show(multiPanel));
        MakeButton(mainPanel.GetComponent<RectTransform>(), "Settings",
            new Vector2(0, y - 195f),  () => Show(settingsPanel));
        MakeButton(mainPanel.GetComponent<RectTransform>(), "Quit",
            new Vector2(0, y - 260f),  Application.Quit);

        // ── New World panel ───────────────────────────────────────────────────
        // Reached from both New World and Multiplayer ▸ Host Game — those two flows
        // converge on the same StartHost() call, they only differ in which panel Back
        // returns to.
        MakeText(newWorldPanel.GetComponent<RectTransform>(), "New World",
            36, TextAnchor.UpperCenter, new Vector2(0, 175));

        // The name is what the world is called in the list AND what its file is
        // called on disk (see SaveSlots.NewSlotId) — so a player's save folder
        // reads as their worlds rather than as a pile of ids.
        MakeText(newWorldPanel.GetComponent<RectTransform>(), "World name",
            16, TextAnchor.MiddleCenter, new Vector2(0, 100));
        nameInput = MakeInputField(newWorldPanel.GetComponent<RectTransform>(),
            "New World", new Vector2(0, 62));

        MakeText(newWorldPanel.GetComponent<RectTransform>(), "Seed (leave blank for random)",
            16, TextAnchor.MiddleCenter, new Vector2(0, 14));
        seedInput = MakeInputField(newWorldPanel.GetComponent<RectTransform>(),
            "Random", new Vector2(0, -24));

        MakeText(newWorldPanel.GetComponent<RectTransform>(), "Difficulty",
            16, TextAnchor.MiddleCenter, new Vector2(0, -72));
        newWorldDifficulty = DifficultySettings.LastUsed;
        MakeCycler(newWorldPanel.GetComponent<RectTransform>(), new Vector2(0, -110),
            new[] { "Easy", "Normal", "Hard" },
            (int)newWorldDifficulty,
            i => newWorldDifficulty = (Difficulty)i);

        MakeButton(newWorldPanel.GetComponent<RectTransform>(), "Start",
            new Vector2(0, -175), OnStartNewWorld);
        MakeButton(newWorldPanel.GetComponent<RectTransform>(), "Back",
            new Vector2(0, -240), () => Show(newWorldReturnPanel));

        BuildLoadPanel();

        // ── Settings panel ────────────────────────────────────────────────────
        MakeText(settingsPanel.GetComponent<RectTransform>(), "Settings",
            36, TextAnchor.UpperCenter, new Vector2(0, 120));

        MakeText(settingsPanel.GetComponent<RectTransform>(), "Foliage Quality",
            18, TextAnchor.MiddleCenter, new Vector2(0, 20));
        MakeCycler(settingsPanel.GetComponent<RectTransform>(), new Vector2(0, -25),
            new[] { "Off", "Low", "Medium", "High", "Very High" },
            (int)GraphicsSettings.FoliageQuality,
            i => GraphicsSettings.FoliageQuality = (FoliageQuality)i);

        MakeText(settingsPanel.GetComponent<RectTransform>(),
            $"Autosave (every {Mathf.RoundToInt(SaveManager.AutosaveIntervalSeconds / 60f)} min)",
            18, TextAnchor.MiddleCenter, new Vector2(0, -80));
        MakeCycler(settingsPanel.GetComponent<RectTransform>(), new Vector2(0, -118),
            new[] { "Off", "On" },
            SaveManager.AutosaveEnabled ? 1 : 0,
            i => SaveManager.AutosaveEnabled = i == 1);

        MakeText(settingsPanel.GetComponent<RectTransform>(), "Mouse Sensitivity",
            18, TextAnchor.MiddleCenter, new Vector2(0, -170));
        MakeCycler(settingsPanel.GetComponent<RectTransform>(), new Vector2(0, -208),
            SensitivityNames,
            NearestSensitivityStep(),
            i => ControlSettings.MouseSensitivity = SensitivityValues[i]);

        MakeButton(settingsPanel.GetComponent<RectTransform>(), "Back",
            new Vector2(0, -275), () => Show(mainPanel));

        // ── Multi panel ───────────────────────────────────────────────────────
        MakeText(multiPanel.GetComponent<RectTransform>(), "Multiplayer",
            36, TextAnchor.UpperCenter, new Vector2(0, 120));
        MakeButton(multiPanel.GetComponent<RectTransform>(), "Host Game",
            new Vector2(0,  40), () => OpenNewWorldPanel(multiPanel));
        MakeButton(multiPanel.GetComponent<RectTransform>(), "Join Game",
            new Vector2(0, -30), () => Show(joinPanel));
        MakeButton(multiPanel.GetComponent<RectTransform>(), "Back",
            new Vector2(0,-100), () => Show(mainPanel));

        // ── Join panel ────────────────────────────────────────────────────────
        MakeText(joinPanel.GetComponent<RectTransform>(), "Join Game",
            36, TextAnchor.UpperCenter, new Vector2(0, 120));

        ipInput = MakeInputField(joinPanel.GetComponent<RectTransform>(),
            "Enter IP Address...", new Vector2(0, 30));

        MakeButton(joinPanel.GetComponent<RectTransform>(), "Connect",
            new Vector2(0, -50), OnJoin);

        statusText = MakeText(joinPanel.GetComponent<RectTransform>(), "",
            18, TextAnchor.MiddleCenter, new Vector2(0, -120));
        statusText.color = Color.yellow;

        MakeButton(joinPanel.GetComponent<RectTransform>(), "Back",
            new Vector2(0, -180), () => Show(multiPanel));

        Show(mainPanel);
    }

    // ── Button handlers ───────────────────────────────────────────────────────
    private void OpenNewWorldPanel(GameObject returnPanel)
    {
        newWorldReturnPanel = returnPanel;
        if (seedInput != null) seedInput.text = "";
        if (nameInput != null) nameInput.text = "";
        Show(newWorldPanel);
    }

    private void OnStartNewWorld()
    {
        int seed = ParseSeed(seedInput != null ? seedInput.text : "");
        DifficultySettings.LastUsed = newWorldDifficulty;

        string name = nameInput != null && !string.IsNullOrWhiteSpace(nameInput.text)
            ? nameInput.text.Trim()
            : "New World";

        // BeginNewWorld allocates the save slot AND pushes the seed/difficulty
        // through PendingWorldSettings, so WorldGenerator reads it exactly as
        // before — the save system did not need a second channel into it.
        SaveManager.Ensure().BeginNewWorld(name, seed, newWorldDifficulty);

        LoadingScreenController.Show();
        StartHost();
    }

    /// <summary>Blank → 0 (WorldGenerator picks a random seed). A plain integer is used
    /// as-is. Anything else (a word, a phrase) is hashed to an int so players can type a
    /// memorable seed instead of only accepting numbers.</summary>
    private static int ParseSeed(string text)
    {
        text = text?.Trim() ?? "";
        if (text.Length == 0) return 0;
        if (int.TryParse(text, out int n)) return n;
        int hash = text.GetHashCode();
        if (hash == int.MinValue) hash = int.MaxValue; // Math.Abs(int.MinValue) overflows
        return hash == 0 ? 1 : System.Math.Abs(hash);  // WorldGenerator treats 0 as "random"
    }

    private void OnJoin()
    {
        string ip = string.IsNullOrWhiteSpace(ipInput?.text) ? "127.0.0.1" : ipInput.text.Trim();
        SetStatus($"Connecting to {ip}…");
        LoadingScreenController.Show(); // shown now; hides itself once the synced scene finishes loading
        InstanceFinder.NetworkManager.ClientManager.StartConnection(ip, port);
    }

    private void StartHost()
    {
        _hosting = true;
        InstanceFinder.NetworkManager.ServerManager.StartConnection(port);
        InstanceFinder.NetworkManager.ClientManager.StartConnection("localhost", port);
        // LoadGame() is called in OnClientState once the local client is connected
    }

    private void LoadGame()
    {
        var sld = new SceneLoadData(gameSceneName) { ReplaceScenes = ReplaceOption.All };
        InstanceFinder.NetworkManager.SceneManager.LoadGlobalScenes(sld);
    }

    private void OnClientState(ClientConnectionStateArgs args)
    {
        if (args.ConnectionState == LocalConnectionState.Started)
        {
            if (_hosting)
                LoadGame();   // host loads scene once local client is ready
            else
                SetStatus("Connected! Loading world…"); // joining: server sends scene
        }
        else if (args.ConnectionState == LocalConnectionState.Stopped)
        {
            _hosting = false;
            LoadingScreenController.Hide(); // in case a join attempt failed before any scene load started
            SetStatus("Connection failed. Check the IP and try again.");
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    //  Load World
    // ══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// The saved-worlds panel: a scrolling list of rows, rebuilt every time it
    /// opens.
    ///
    /// Rebuilt rather than updated because the list is short and the sources of
    /// change are many — a save written by the session you just left, a file the
    /// player dropped in from a cloud folder, a world deleted from this very
    /// panel. Diffing rows against a directory listing would be more code and
    /// more ways to show a world that isn't there.
    /// </summary>
    private void BuildLoadPanel()
    {
        RectTransform panel = loadPanel.GetComponent<RectTransform>();

        MakeText(panel, "Load World", 36, TextAnchor.UpperCenter, new Vector2(0, 190));

        loadStatusText = MakeText(panel, "", 15, TextAnchor.MiddleCenter, new Vector2(0, 150));
        loadStatusText.color = Color.yellow;

        // ── Scroll view ───────────────────────────────────────────────────────
        var viewportGo = new GameObject("Viewport", typeof(RectTransform));
        viewportGo.transform.SetParent(panel, false);
        var viewport = viewportGo.GetComponent<RectTransform>();
        viewport.anchorMin = viewport.anchorMax = new Vector2(0.5f, 0.5f);
        viewport.sizeDelta = new Vector2(620, 290);
        viewport.anchoredPosition = new Vector2(0, -10);

        var viewportBg = viewportGo.AddComponent<Image>();
        viewportBg.color = new Color(0.07f, 0.07f, 0.08f, 1f);
        viewportGo.AddComponent<Mask>().showMaskGraphic = true;

        var contentGo = new GameObject("Content", typeof(RectTransform));
        contentGo.transform.SetParent(viewportGo.transform, false);
        worldListContent = contentGo.GetComponent<RectTransform>();
        // Top-anchored: rows are laid out downward from y = 0, so the content
        // height is just (rows × pitch) and no layout group is needed.
        worldListContent.anchorMin = new Vector2(0f, 1f);
        worldListContent.anchorMax = new Vector2(1f, 1f);
        worldListContent.pivot     = new Vector2(0.5f, 1f);
        worldListContent.sizeDelta = new Vector2(0, 0);
        worldListContent.anchoredPosition = Vector2.zero;

        var scroll = viewportGo.AddComponent<ScrollRect>();
        scroll.content    = worldListContent;
        scroll.viewport   = viewport;
        scroll.horizontal = false;
        scroll.vertical   = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 24f;

        MakeButton(panel, "Back", new Vector2(0, -200), () => Show(mainPanel));
    }

    private void OpenLoadPanel()
    {
        deleteArmedSlot = null;
        SetLoadStatus("");
        RefreshWorldList();
        Show(loadPanel);
    }

    /// <summary>Row pitch, in pixels. Height plus the gap below it.</summary>
    private const float WorldRowPitch = 82f;

    private void RefreshWorldList()
    {
        if (worldListContent == null) return;

        // Detached BEFORE Destroy, which is deferred to the end of the frame:
        // leaving the old rows parented would have them draw on top of the new
        // ones for a frame, and be counted by childCount if this ran twice.
        for (int i = worldListContent.childCount - 1; i >= 0; i--)
        {
            Transform old = worldListContent.GetChild(i);
            old.SetParent(null, false);
            Destroy(old.gameObject);
        }

        System.Collections.Generic.List<SaveHeader> worlds = SaveSlots.List();

        if (worlds.Count == 0)
        {
            worldListContent.sizeDelta = new Vector2(0, 0);
            MakeText(worldListContent, "No saved worlds yet.", 17,
                     TextAnchor.MiddleCenter, new Vector2(0, -40))
                .color = new Color(0.55f, 0.55f, 0.55f);
            return;
        }

        worldListContent.sizeDelta = new Vector2(0, worlds.Count * WorldRowPitch + 8f);

        for (int i = 0; i < worlds.Count; i++)
            MakeWorldRow(worlds[i], -(i * WorldRowPitch) - WorldRowPitch * 0.5f - 4f);
    }

    private void MakeWorldRow(SaveHeader world, float y)
    {
        var rowGo = new GameObject("World_" + world.slotId, typeof(RectTransform));
        rowGo.transform.SetParent(worldListContent, false);
        var row = rowGo.GetComponent<RectTransform>();
        row.anchorMin = new Vector2(0.5f, 1f);
        row.anchorMax = new Vector2(0.5f, 1f);
        row.pivot     = new Vector2(0.5f, 0.5f);
        row.sizeDelta = new Vector2(600, 74);
        row.anchoredPosition = new Vector2(0, y);

        var bg = rowGo.AddComponent<Image>();
        bg.color = new Color(0.13f, 0.13f, 0.14f, 1f);

        var open = rowGo.AddComponent<Button>();
        var colors = open.colors;
        colors.highlightedColor = new Color(0.20f, 0.20f, 0.21f);
        colors.pressedColor     = new Color(0.09f, 0.09f, 0.10f);
        open.colors = colors;
        open.onClick.AddListener(() => LoadWorld(world.slotId));

        MakeRowText(row, world.worldName, 20, TextAnchor.MiddleLeft,
                    new Vector2(-284, 16), new Vector2(360, 26), Color.white);

        // Size is on the row on purpose: "12.4 KB" next to a world you have
        // played for six hours is the clearest possible statement that these
        // files are cloud-sync friendly.
        MakeRowText(row,
            $"{world.SavedAtLocal:d MMM yyyy, HH:mm}   ·   {world.PlayTimeShort}   ·   " +
            $"{world.blockCount} blocks   ·   {world.SizeShort}",
            13, TextAnchor.MiddleLeft,
            new Vector2(-284, -12), new Vector2(420, 20), new Color(0.58f, 0.58f, 0.60f));

        MakeRowText(row, $"Seed {world.seed}   {world.difficulty}",
                    12, TextAnchor.MiddleRight,
                    new Vector2(212, 16), new Vector2(160, 20), new Color(0.45f, 0.45f, 0.47f));

        // Two-step delete: the first click arms this row, the second does it.
        // A save is the only copy of someone's world, so a single misclick next
        // to a row you meant to open must not be able to destroy it.
        MakeRowButton(row, "Delete", new Vector2(250, -14), () =>
        {
            if (deleteArmedSlot != world.slotId)
            {
                deleteArmedSlot = world.slotId;
                SetLoadStatus($"Click Delete again to permanently remove \"{world.worldName}\".");
                return;
            }

            deleteArmedSlot = null;
            if (SaveSlots.Delete(world.slotId)) SetLoadStatus($"Deleted \"{world.worldName}\".");
            else                                SetLoadStatus("Couldn't delete that world.");
            RefreshWorldList();
        });
    }

    /// <summary>
    /// Decodes the save, then hosts. In that order — see the note at the top of
    /// the file for why a bad file must fail here rather than after the scene
    /// load.
    /// </summary>
    private void LoadWorld(string slotId)
    {
        if (!SaveManager.Ensure().BeginLoadWorld(slotId))
        {
            SetLoadStatus("That world couldn't be read. Check the log for details.");
            Show(loadPanel);
            return;
        }

        LoadingScreenController.Show();
        StartHost();
    }

    private void SetLoadStatus(string message)
    {
        if (loadStatusText != null) loadStatusText.text = message;
    }

    // ── Row helpers (left/right aligned, unlike the centred menu text) ────────

    private static Text MakeRowText(RectTransform parent, string content, int size,
                                    TextAnchor anchor, Vector2 pos, Vector2 sizeDelta, Color color)
    {
        var go = new GameObject("Text", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = sizeDelta;
        rt.anchoredPosition = pos;

        var txt = go.AddComponent<Text>();
        txt.text      = content;
        txt.font      = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        txt.fontSize  = size;
        txt.alignment = anchor;
        txt.color     = color;
        txt.raycastTarget = false;   // clicks belong to the row behind it
        txt.horizontalOverflow = HorizontalWrapMode.Overflow;
        return txt;
    }

    private static void MakeRowButton(RectTransform parent, string label,
                                      Vector2 pos, UnityEngine.Events.UnityAction action)
    {
        var go = new GameObject("Btn_" + label, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(84, 28);
        rt.anchoredPosition = pos;

        var img = go.AddComponent<Image>();
        img.color = new Color(0.26f, 0.12f, 0.12f);

        var btn = go.AddComponent<Button>();
        var colors = btn.colors;
        colors.highlightedColor = new Color(0.40f, 0.16f, 0.16f);
        colors.pressedColor     = new Color(0.18f, 0.08f, 0.08f);
        btn.colors = colors;
        btn.onClick.AddListener(action);

        var textGo = new GameObject("Label", typeof(RectTransform));
        textGo.transform.SetParent(go.transform, false);
        Fill(textGo.GetComponent<RectTransform>());
        var txt = textGo.AddComponent<Text>();
        txt.text      = label;
        txt.font      = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        txt.fontSize  = 14;
        txt.alignment = TextAnchor.MiddleCenter;
        txt.color     = new Color(0.95f, 0.85f, 0.85f);
        txt.raycastTarget = false;
    }

    // ── Mouse sensitivity steps (shared shape with PauseMenu) ─────────────────

    private static readonly float[] SensitivityValues = { 0.04f, 0.07f, 0.10f, 0.15f, 0.22f, 0.32f };
    private static readonly string[] SensitivityNames =
        { "Very Low", "Low", "Normal", "High", "Very High", "Extreme" };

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

    // ── UI helpers ────────────────────────────────────────────────────────────
    private void Show(GameObject panel)
    {
        mainPanel    .SetActive(panel == mainPanel);
        multiPanel   .SetActive(panel == multiPanel);
        joinPanel    .SetActive(panel == joinPanel);
        settingsPanel.SetActive(panel == settingsPanel);
        newWorldPanel.SetActive(panel == newWorldPanel);
        loadPanel    .SetActive(panel == loadPanel);
    }

    private void SetStatus(string msg)
    {
        if (statusText != null) statusText.text = msg;
    }

    private static GameObject MakePanel(RectTransform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        Fill(go.GetComponent<RectTransform>());
        go.SetActive(false);
        return go;
    }

    private static Image MakeImage(RectTransform parent, string name, Color color)
    {
        var go  = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var img = go.AddComponent<Image>();
        img.color = color;
        return img;
    }

    private static void MakeButton(RectTransform parent, string label,
                                   Vector2 pos, UnityEngine.Events.UnityAction action)
    {
        var go  = new GameObject(label, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt  = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(260, 55);
        rt.anchoredPosition = pos;

        var img = go.AddComponent<Image>();
        img.color = new Color(0.15f, 0.15f, 0.15f);

        var btn = go.AddComponent<Button>();
        var colors = btn.colors;
        colors.highlightedColor = new Color(0.25f, 0.25f, 0.25f);
        colors.pressedColor     = new Color(0.08f, 0.08f, 0.08f);
        btn.colors = colors;
        btn.onClick.AddListener(action);

        var textGo = new GameObject("Label", typeof(RectTransform));
        textGo.transform.SetParent(go.transform, false);
        Fill(textGo.GetComponent<RectTransform>());
        var txt = textGo.AddComponent<Text>();
        txt.text      = label;
        txt.font      = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        txt.fontSize  = 22;
        txt.alignment = TextAnchor.MiddleCenter;
        txt.color     = Color.white;
    }

    private static Text MakeText(RectTransform parent, string content,
                                 int size, TextAnchor anchor, Vector2 pos)
    {
        var go = new GameObject("Text_" + content, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(400, 60);
        rt.anchoredPosition = pos;
        var txt = go.AddComponent<Text>();
        txt.text      = content;
        txt.font      = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        txt.fontSize  = size;
        txt.alignment = anchor;
        txt.color     = Color.white;
        return txt;
    }

    private static InputField MakeInputField(RectTransform parent,
                                             string placeholder, Vector2 pos)
    {
        var go = new GameObject("IPInput", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(300, 45);
        rt.anchoredPosition = pos;

        var bg = go.AddComponent<Image>();
        bg.color = new Color(0.1f, 0.1f, 0.1f);

        var field = go.AddComponent<InputField>();

        // Placeholder
        var phGo = new GameObject("Placeholder", typeof(RectTransform));
        phGo.transform.SetParent(go.transform, false);
        Fill(phGo.GetComponent<RectTransform>(), new Vector2(-8, 0));
        var ph = phGo.AddComponent<Text>();
        ph.text      = placeholder;
        ph.font      = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        ph.fontSize  = 18;
        ph.alignment = TextAnchor.MiddleCenter;
        ph.color     = new Color(0.5f, 0.5f, 0.5f);
        ph.fontStyle = FontStyle.Italic;
        field.placeholder = ph;

        // Text
        var txtGo = new GameObject("Text", typeof(RectTransform));
        txtGo.transform.SetParent(go.transform, false);
        Fill(txtGo.GetComponent<RectTransform>(), new Vector2(-8, 0));
        var txt = txtGo.AddComponent<Text>();
        txt.font      = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        txt.fontSize  = 18;
        txt.alignment = TextAnchor.MiddleCenter;
        txt.color     = Color.white;
        field.textComponent = txt;

        return field;
    }

    /// <summary>
    /// A "&lt; Value &gt;" row that cycles through <paramref name="options"/> — used instead of
    /// Unity's built-in Dropdown because that component needs a fiddly Template/Viewport/Content/
    /// Mask hierarchy to render its popup list correctly; a hand-built one silently showed an
    /// empty list in testing. This is simpler and has no failure mode beyond "text doesn't update".
    /// </summary>
    private static Text MakeCycler(RectTransform parent, Vector2 pos,
                                   string[] options, int initialIndex,
                                   UnityEngine.Events.UnityAction<int> onChanged)
    {
        int index = Mathf.Clamp(initialIndex, 0, options.Length - 1);

        var valueText = MakeText(parent, options[index], 20, TextAnchor.MiddleCenter, pos);
        valueText.rectTransform.sizeDelta = new Vector2(180, 45);

        MakeArrowButton(parent, "<", pos + new Vector2(-130, 0), () =>
        {
            index = (index - 1 + options.Length) % options.Length;
            valueText.text = options[index];
            onChanged(index);
        });
        MakeArrowButton(parent, ">", pos + new Vector2(130, 0), () =>
        {
            index = (index + 1) % options.Length;
            valueText.text = options[index];
            onChanged(index);
        });

        return valueText;
    }

    private static void MakeArrowButton(RectTransform parent, string label,
                                        Vector2 pos, UnityEngine.Events.UnityAction action)
    {
        var go = new GameObject("Arrow_" + label, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(45, 45);
        rt.anchoredPosition = pos;

        var img = go.AddComponent<Image>();
        img.color = new Color(0.15f, 0.15f, 0.15f);

        var btn = go.AddComponent<Button>();
        var colors = btn.colors;
        colors.highlightedColor = new Color(0.25f, 0.25f, 0.25f);
        colors.pressedColor     = new Color(0.08f, 0.08f, 0.08f);
        btn.colors = colors;
        btn.onClick.AddListener(action);

        var textGo = new GameObject("Label", typeof(RectTransform));
        textGo.transform.SetParent(go.transform, false);
        Fill(textGo.GetComponent<RectTransform>());
        var txt = textGo.AddComponent<Text>();
        txt.text      = label;
        txt.font      = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        txt.fontSize  = 24;
        txt.alignment = TextAnchor.MiddleCenter;
        txt.color     = Color.white;
    }

    private static void Fill(RectTransform rt, Vector2 padding = default)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(padding.x, padding.y);
        rt.offsetMax = new Vector2(-padding.x, -padding.y);
    }
}

