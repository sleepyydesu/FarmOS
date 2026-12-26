// Scripts/UI/Shell/DesktopShell.cs
// Every full-screen menu, in two modes:
//
//   MENU  The main menu: the FarmOS sign, the big buttons and the account pill
//         over the wallpaper world's picture.
//   GAME  Hidden while playing. Then one of:
//           Pause   (Esc) the wooden pause board over the game.
//           Laptop  (`) the game shrinks into a wooden frame (GameWindow) and
//                   keeps running; the apps open from the buttons below it.
//
// Worlds, New world, Play together and Settings are boards in boardLayer, used by
// both the main menu and the pause board. Laptop app windows live in windowLayer.
//
// Pure presentation: every action is raised as an event. MainMenuManager handles
// the menu ones, PauseMenu the game ones, FarmDesktop opens the apps.
//
// This object stays ACTIVE when hidden (alpha 0, no raycasts) so laptop apps keep
// updating while the player is in the game.
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace FarmOS.Shell
{
    public enum ShellMode { Menu, Game }
    public enum GameView { None, Pause, Laptop }

    public class DesktopShell : MonoBehaviour
    {
        public CanvasGroup group;

        [Header("Main menu")]
        public GameObject menuScreen;
        public Image wallpaperImage;
        public AspectRatioFitter wallpaperFitter;
        public ContinueWidget continueWidget;
        public Button worldsButton;
        public Button togetherButton;
        public Button settingsButton;
        public Button quitGameButton;
        public Button wallpaperButton;
        [Space]
        public Text accountName;
        public Text accountStatus;
        public Button accountButton;
        public Text accountButtonLabel;
        public Color syncedColor = new Color(0.18f, 0.42f, 0.08f);
        public Color guestColor = new Color(0.48f, 0.32f, 0.19f);

        [Header("Boards (main menu and pause)")]
        public RectTransform boardLayer;
        public CanvasGroup boardShade;      // dims what's behind an open board; click = close it
        public Button boardShadeButton;
        public WorldsWindow worldsWindow;
        public NewWorldWindow newWorldWindow;
        public SettingsWindow settingsWindow;
        public MultiplayerWindow multiplayerWindow;

        [Header("Pause")]
        public PauseBoard pauseBoard;

        [Header("Game")]
        public GameWindow gameWindow;

        [Header("Laptop")]
        public CanvasGroup topBarGroup;
        public Text clockText;              // the game's time of day
        public Image clockIcon;
        public Sprite sunIcon, moonIcon;
        public RectTransform batteryFill;   // anchorMax.x driven
        public Image batteryFillImage;
        public Sprite batteryFine, batteryLow;
        public Text batteryText;
        public CanvasGroup gameDockGroup;
        public Button ideIcon;
        public Button browserIcon;
        public Button upgradesIcon;
        public Button terminalIcon;
        [Tooltip("Shown on an app's button while it is open.")]
        public GameObject ideIndicator;
        public GameObject browserIndicator;
        public GameObject upgradesIndicator;
        public GameObject terminalIndicator;
        public Button backButton;           // back to the game
        public RectTransform windowLayer;   // the laptop apps' windows
        public CanvasGroup windowLayerGroup;
        [Tooltip("Windows tucking into the dock when the laptop closes.")]
        public float tuckSeconds = 0.26f;

        // menu
        public event Action<string> PlayWorldRequested;
        public event Action<string, string, Difficulty, bool> CreateWorldRequested;
        public event Action<string> JoinRequested;
        public event Action LogOutRequested;
        public event Action ShutDownRequested;
        public event Action WallpaperRequested;      // open the wallpaper world
        // game
        public event Action<string> AppRequested;    // "ide", "browser", "upgrades", "terminal"
        public event Action ResumeRequested;         // Resume, or a click on the framed game
        public event Action SaveRequested;
        public event Action LaptopRequested;
        public event Action SaveAndQuitRequested;
        public event Action QuitRequested;

        public ShellMode Mode { get; private set; } = ShellMode.Menu;
        public GameView View { get; private set; } = GameView.None;
        public bool IsVisible => group.alpha > 0.01f && group.blocksRaycasts;

        /// <summary>Lets the dock show which apps are open. Set by FarmDesktop.</summary>
        public static Func<string, bool> IsAppOpen = _ => false;

        /// <summary>Which app ("ide", "browser", "upgrades") a window belongs to, or null. Set by FarmDesktop.</summary>
        public static Func<GameObject, string> AppIdForWindow = _ => null;

        private float nextClockUpdate;
        private bool enterGamePending;

        private void Awake()
        {
            worldsButton.onClick.AddListener(worldsWindow.Open);
            togetherButton.onClick.AddListener(multiplayerWindow.Open);
            settingsButton.onClick.AddListener(settingsWindow.Open);
            quitGameButton.onClick.AddListener(() => ShutDownRequested?.Invoke());
            wallpaperButton.onClick.AddListener(() => WallpaperRequested?.Invoke());
            accountButton.onClick.AddListener(() => LogOutRequested?.Invoke());

            worldsWindow.PlayRequested += slot => PlayWorldRequested?.Invoke(slot);
            worldsWindow.NewWorldRequested += OpenNewWorld;
            newWorldWindow.CreateRequested += (n, s, d, c) => CreateWorldRequested?.Invoke(n, s, d, c);
            multiplayerWindow.HostRequested += OpenNewWorld;
            multiplayerWindow.JoinRequested += ip => JoinRequested?.Invoke(ip);
            boardShadeButton.onClick.AddListener(() => CloseTopBoard());

            pauseBoard.resumeButton.onClick.AddListener(() => ResumeRequested?.Invoke());
            pauseBoard.saveButton.onClick.AddListener(() => SaveRequested?.Invoke());
            pauseBoard.laptopButton.onClick.AddListener(() => LaptopRequested?.Invoke());
            pauseBoard.settingsButton.onClick.AddListener(settingsWindow.Open);
            pauseBoard.saveAndQuitButton.onClick.AddListener(() => SaveAndQuitRequested?.Invoke());
            pauseBoard.quitButton.onClick.AddListener(() => { if (pauseBoard.ConfirmQuit()) QuitRequested?.Invoke(); });

            ideIcon.onClick.AddListener(() => AppRequested?.Invoke("ide"));
            browserIcon.onClick.AddListener(() => AppRequested?.Invoke("browser"));
            upgradesIcon.onClick.AddListener(() => AppRequested?.Invoke("upgrades"));
            terminalIcon.onClick.AddListener(() => AppRequested?.Invoke("terminal"));

            backButton.onClick.AddListener(() => ResumeRequested?.Invoke());

            gameWindow.Entered += OnGameWindowEntered;
            gameWindow.GameClicked += () => ResumeRequested?.Invoke();
        }

        private void OpenNewWorld()
        {
            worldsWindow.window.Close();
            multiplayerWindow.window.Close();
            newWorldWindow.Open();
        }

        // ── Main menu ──────────────────────────────────────────────────────

        public void Show(AuthSession session)
        {
            SetMode(ShellMode.Menu);
            CloseAllBoards();
            ApplyWallpaper();

            bool guest = session == null || session.IsGuest;
            accountName.text = guest ? "Guest" : session.Username;
            accountStatus.text = guest ? "Worlds stay on this PC" : "Worlds synced";
            accountStatus.color = guest ? guestColor : syncedColor;
            accountButtonLabel.text = guest ? "Sign in" : "Log out";

            RefreshContinue();
            SetVisible(true);
        }

        private Sprite defaultWallpaper;

        /// <summary>
        /// The picture saved from the wallpaper world, or the built-in farm if the
        /// player hasn't saved one yet.
        /// </summary>
        public void ApplyWallpaper()
        {
            if (defaultWallpaper == null) defaultWallpaper = wallpaperImage.sprite;
            Sprite snap = WallpaperSnapshot.Load();
            Sprite s = snap != null ? snap : defaultWallpaper;
            wallpaperImage.sprite = s;
            if (s != null) wallpaperFitter.aspectRatio = s.rect.width / Mathf.Max(1f, s.rect.height);
        }

        public void RefreshContinue()
        {
            SaveHeader recent = SaveSlots.MostRecent();
            continueWidget.Bind(recent,
                resume: () => PlayWorldRequested?.Invoke(recent.slotId),
                newWorld: OpenNewWorld);
        }

        // ── Entering a world ───────────────────────────────────────────────

        /// <summary>The loading screen covers the menu while the world loads behind it.</summary>
        public void BeginWorldLoad(string title, string subtitle)
        {
            CloseAllBoards();
            SetVisible(true);
            gameWindow.BeginLoading(title, subtitle);
        }

        public void AbortWorldLoad()
        {
            if (gameWindow.Current == GameWindow.State.Loading) gameWindow.Abort();
        }

        /// <summary>The world is ready: take the menu away so the loading screen fades onto the game.</summary>
        public void HideMenuScreen() => menuScreen.SetActive(false);

        /// <summary>
        /// Called when a world starts (by PauseMenu, once the local player exists):
        /// switch to game mode, hidden. If the loading screen is still up, this waits
        /// until it has gone.
        /// </summary>
        public void EnterGame()
        {
            if (gameWindow.IsBusy) { enterGamePending = true; return; }
            ApplyEnterGame();
        }

        private void OnGameWindowEntered()
        {
            if (enterGamePending) ApplyEnterGame();
            else SetVisible(false);
        }

        private void ApplyEnterGame()
        {
            enterGamePending = false;
            SetMode(ShellMode.Game);
            CloseAllBoards();
            SetVisible(false);
        }

        // ── Pause ──────────────────────────────────────────────────────────

        public void ShowPause(string title, string status)
        {
            if (gameWindow.IsBusy) return;
            SetView(GameView.Pause);
            pauseBoard.SetStatus(status);
            SetVisible(true);
            pauseBoard.Show(title);
        }

        public void HidePause()
        {
            if (View != GameView.Pause) return;
            CloseAllBoards();
            SetVisible(false);
            SetView(GameView.None);
        }

        public void SetPauseStatus(string message) => pauseBoard.SetStatus(message);

        // ── Laptop ─────────────────────────────────────────────────────────

        /// <summary>The game zooms out into its window; open apps pop out of the dock.</summary>
        public void ShowLaptop(string worldName)
        {
            if (gameWindow.IsBusy) return;
            CloseAllBoards();
            SetView(GameView.Laptop);
            UpdateClock();
            SetChromeAlpha(0f);
            SetVisible(true);
            gameWindow.titleText.text = worldName;
            gameWindow.ZoomOut();
            StartCoroutine(CoTuck(toDock: false));
        }

        /// <summary>Open apps tuck into their dock icons while the game zooms back to full screen.</summary>
        public void HideLaptop()
        {
            if (gameWindow.IsBusy || View != GameView.Laptop) return;
            StartCoroutine(CoTuck(toDock: true));
            gameWindow.ZoomIn(() =>
            {
                SetVisible(false);
                RestoreTucked();   // back in place, ready for the next time
                SetView(GameView.None);
            });
        }

        // ── Tuck / untuck windows ──────────────────────────────────────────

        private struct Tucked
        {
            public RectTransform rt;
            public CanvasGroup group;
            public Vector3 pos, scale;
            public float alpha;
        }

        private readonly List<Tucked> tucked = new List<Tucked>();

        private IEnumerator CoTuck(bool toDock)
        {
            RestoreTucked();

            foreach (Transform child in windowLayer)
            {
                if (!child.gameObject.activeInHierarchy) continue;
                var g = child.GetComponent<CanvasGroup>();
                if (g == null || g.alpha < 0.01f) continue;
                var rt = (RectTransform)child;
                tucked.Add(new Tucked { rt = rt, group = g, pos = rt.localPosition, scale = rt.localScale, alpha = g.alpha });
            }
            if (tucked.Count == 0) yield break;

            Canvas.ForceUpdateCanvases();   // dock layout settled, so icon positions are right
            var targets = new Vector3[tucked.Count];
            for (int i = 0; i < tucked.Count; i++)
                targets[i] = windowLayer.InverseTransformPoint(DockTargetFor(tucked[i].rt.gameObject).position);

            yield return ShellAnim.Tween(tuckSeconds, k =>
            {
                // toDock: k 0→1 squeezes in; from the dock it runs backwards.
                float t = toDock ? k : 1f - k;
                for (int i = 0; i < tucked.Count; i++)
                {
                    Tucked w = tucked[i];
                    if (w.rt == null) continue;
                    // Squash from the bottom first, then pull toward the icon.
                    float sy = Mathf.Lerp(1f, 0.06f, Mathf.Clamp01(t * 1.4f));
                    float sx = Mathf.Lerp(1f, 0.12f, t * t);
                    w.rt.localScale = new Vector3(w.scale.x * sx, w.scale.y * sy, 1f);
                    w.rt.localPosition = Vector3.LerpUnclamped(w.pos, targets[i], t * t);
                    w.group.alpha = Mathf.Lerp(w.alpha, 0f, Mathf.Clamp01((t - 0.55f) / 0.45f));
                }
            }, k => k);

            if (!toDock) RestoreTucked();   // landed exactly where they were
        }

        private void RestoreTucked()
        {
            foreach (Tucked w in tucked)
            {
                if (w.rt == null) continue;
                w.rt.localPosition = w.pos;
                w.rt.localScale = w.scale;
                w.group.alpha = w.alpha;
            }
            tucked.Clear();
        }

        private Transform DockTargetFor(GameObject window)
        {
            switch (AppIdForWindow(window))
            {
                case "ide": return ideIcon.transform;
                case "browser": return browserIcon.transform;
                case "upgrades": return upgradesIcon.transform;
                case "terminal": return terminalIcon.transform;
                default: return gameDockGroup.transform;
            }
        }

        // ── Shared ─────────────────────────────────────────────────────────

        /// <summary>Leaving a world: drop everything at once.</summary>
        public void LeaveGame()
        {
            enterGamePending = false;
            StopAllCoroutines();
            RestoreTucked();
            gameWindow.ResetToHidden();
            CloseAllBoards();
            SetView(GameView.None);
            HideInstant();
        }

        public void SetChromeAlpha(float a)
        {
            topBarGroup.alpha = a;
            gameDockGroup.alpha = a;
        }

        public void HideInstant() => SetVisible(false);

        /// <summary>Closes the board on top (Esc, or a click beside it). False if none was open.</summary>
        public bool CloseTopBoard()
        {
            ShellWindow top = null;
            foreach (ShellWindow w in Boards())
                if (w.IsOpen && (top == null || w.transform.GetSiblingIndex() > top.transform.GetSiblingIndex())) top = w;
            if (top == null) return false;
            top.Close();
            return true;
        }

        private IEnumerable<ShellWindow> Boards()
        {
            yield return worldsWindow.window;
            yield return newWorldWindow.window;
            yield return settingsWindow.window;
            yield return multiplayerWindow.window;
        }

        private void CloseAllBoards()
        {
            foreach (ShellWindow w in Boards()) w.CloseInstant();
            ShellAnim.SetVisible(boardShade, false);
        }

        private void SetMode(ShellMode mode)
        {
            Mode = mode;
            menuScreen.SetActive(mode == ShellMode.Menu);
            SetView(GameView.None);
        }

        private void SetView(GameView view)
        {
            View = view;
            bool laptop = view == GameView.Laptop;
            topBarGroup.gameObject.SetActive(laptop);
            gameDockGroup.gameObject.SetActive(laptop);
            ShellAnim.SetVisible(windowLayerGroup, laptop);
            if (view != GameView.Pause) pauseBoard.Hide();
        }

        private void SetVisible(bool visible)
        {
            gameObject.SetActive(true);
            ShellAnim.SetVisible(group, visible);
        }

        private void Update()
        {
            if (!IsVisible) return;

            bool boardOpen = false;
            foreach (ShellWindow w in Boards()) boardOpen |= w.IsOpen;
            boardShade.alpha = Mathf.MoveTowards(boardShade.alpha, boardOpen ? 1f : 0f, Time.unscaledDeltaTime * 7f);
            boardShade.blocksRaycasts = boardShade.interactable = boardOpen;

            if (Mode == ShellMode.Menu)
            {
                if (!gameWindow.IsBusy && boardOpen && UIEscape.TryConsume()) CloseTopBoard();
                return;
            }

            if (View != GameView.Laptop) return;
            if (Time.unscaledTime >= nextClockUpdate) UpdateClock();
            ideIndicator.SetActive(IsAppOpen("ide"));
            browserIndicator.SetActive(IsAppOpen("browser"));
            upgradesIndicator.SetActive(IsAppOpen("upgrades"));
            terminalIndicator.SetActive(IsAppOpen("terminal"));
            UpdateBattery();
        }

        private void UpdateBattery()
        {
            float level = FarmOS.LaptopBattery.Level01;
            Vector2 max = batteryFill.anchorMax;
            max.x = level;
            batteryFill.anchorMax = max;
            batteryFillImage.sprite = level > 0.2f ? batteryFine : batteryLow;
            batteryFillImage.enabled = level > 0.02f;
            batteryText.text = FarmOS.LaptopBattery.IsCharging
                ? $"Charging {FarmOS.LaptopBattery.Percent}%"
                : $"{FarmOS.LaptopBattery.Percent}%";
        }

        private void UpdateClock()
        {
            nextClockUpdate = Time.unscaledTime + 1f;
            DayNightCycle sky = DayNightCycle.Instance;
            if (sky == null) return;
            int minutes = GameHUD.MinutesOfDay(sky);
            clockText.text = $"{minutes / 60:00}:{minutes % 60:00}";
            clockIcon.sprite = GameHUD.IsDaytime(minutes) ? sunIcon : moonIcon;
        }
    }
}
