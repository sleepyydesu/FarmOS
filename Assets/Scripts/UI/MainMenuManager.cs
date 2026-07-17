// Scripts/UI/MainMenuManager.cs
// Builds the main menu UI entirely at runtime — no scene setup needed.
// Just attach this script to any GameObject in the MainMenu scene.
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
    private GameObject newWorldReturnPanel; // panel Back returns to (mainPanel or multiPanel)
    private Text       statusText;
    private InputField ipInput;
    private InputField seedInput;
    private Difficulty newWorldDifficulty;
    private bool       _hosting;

    private void Start()
    {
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

        // ── Main panel ────────────────────────────────────────────────────────
        var title = MakeText(mainPanel.GetComponent<RectTransform>(), "FarmOS",
            48, TextAnchor.UpperCenter, new Vector2(0, 150));

        MakeButton(mainPanel.GetComponent<RectTransform>(), "Singleplayer",
            new Vector2(0, 40),  () => OpenNewWorldPanel(mainPanel));
        MakeButton(mainPanel.GetComponent<RectTransform>(), "Multiplayer",
            new Vector2(0, -30), () => Show(multiPanel));
        MakeButton(mainPanel.GetComponent<RectTransform>(), "Settings",
            new Vector2(0, -100), () => Show(settingsPanel));
        MakeButton(mainPanel.GetComponent<RectTransform>(), "Quit",
            new Vector2(0, -170), Application.Quit);

        // ── New World panel ───────────────────────────────────────────────────
        // Reached from both Singleplayer and Multiplayer ▸ Host Game — those two flows
        // converge on the same StartHost() call, they only differ in which panel Back
        // returns to. There's no "Load World" option yet — that arrives with the save
        // system; for now this is the only way into a game.
        MakeText(newWorldPanel.GetComponent<RectTransform>(), "New World",
            36, TextAnchor.UpperCenter, new Vector2(0, 150));

        MakeText(newWorldPanel.GetComponent<RectTransform>(), "Seed (leave blank for random)",
            16, TextAnchor.MiddleCenter, new Vector2(0, 70));
        seedInput = MakeInputField(newWorldPanel.GetComponent<RectTransform>(),
            "Random", new Vector2(0, 30));

        MakeText(newWorldPanel.GetComponent<RectTransform>(), "Difficulty",
            16, TextAnchor.MiddleCenter, new Vector2(0, -25));
        newWorldDifficulty = DifficultySettings.LastUsed;
        MakeCycler(newWorldPanel.GetComponent<RectTransform>(), new Vector2(0, -65),
            new[] { "Easy", "Normal", "Hard" },
            (int)newWorldDifficulty,
            i => newWorldDifficulty = (Difficulty)i);

        MakeButton(newWorldPanel.GetComponent<RectTransform>(), "Start",
            new Vector2(0, -130), OnStartNewWorld);
        MakeButton(newWorldPanel.GetComponent<RectTransform>(), "Back",
            new Vector2(0, -195), () => Show(newWorldReturnPanel));

        // ── Settings panel ────────────────────────────────────────────────────
        MakeText(settingsPanel.GetComponent<RectTransform>(), "Settings",
            36, TextAnchor.UpperCenter, new Vector2(0, 120));

        MakeText(settingsPanel.GetComponent<RectTransform>(), "Foliage Quality",
            18, TextAnchor.MiddleCenter, new Vector2(0, 20));
        MakeCycler(settingsPanel.GetComponent<RectTransform>(), new Vector2(0, -25),
            new[] { "Off", "Low", "Medium", "High", "Very High" },
            (int)GraphicsSettings.FoliageQuality,
            i => GraphicsSettings.FoliageQuality = (FoliageQuality)i);

        MakeButton(settingsPanel.GetComponent<RectTransform>(), "Back",
            new Vector2(0, -100), () => Show(mainPanel));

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
        Show(newWorldPanel);
    }

    private void OnStartNewWorld()
    {
        int seed = ParseSeed(seedInput != null ? seedInput.text : "");
        DifficultySettings.LastUsed = newWorldDifficulty;
        PendingWorldSettings.Set(seed, newWorldDifficulty);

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

    // ── UI helpers ────────────────────────────────────────────────────────────
    private void Show(GameObject panel)
    {
        mainPanel    .SetActive(panel == mainPanel);
        multiPanel   .SetActive(panel == multiPanel);
        joinPanel    .SetActive(panel == joinPanel);
        settingsPanel.SetActive(panel == settingsPanel);
        newWorldPanel.SetActive(panel == newWorldPanel);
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

