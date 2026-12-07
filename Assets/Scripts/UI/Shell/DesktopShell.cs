// Scripts/UI/Shell/DesktopShell.cs
// The desktop, in two modes:
//
//   MENU  — main menu. Wallpaper, Continue card, dock: Worlds / Multiplayer /
//           Settings. Power menu: Log out, Shut down.
//   GAME  — Esc in a world. The game keeps running behind a dark overlay; dock:
//           IDE / Browser / Upgrades | Settings; battery in the top bar. Power
//           menu: Save world, Save & quit, Quit without saving.
//
// Pure presentation: every action is raised as an event. MainMenuManager
// handles the menu ones, PauseMenu the game ones, FarmDesktop opens the apps.
//
// The desktop stays ACTIVE when hidden (alpha 0, no raycasts) so laptop apps
// whose windows live here keep updating while the player is in the game.
using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace FarmOS.Shell
{
    public enum ShellMode { Menu, Game }

    public class DesktopShell : MonoBehaviour
    {
        public CanvasGroup group;

        [Header("Top bar")]
        public Text clockText;
        public Text syncText;
        public Button systemMenuButton;     // power icon
        public GameObject batteryRoot;      // game mode only
        public RectTransform batteryFill;   // anchorMax.x driven
        public Image batteryFillImage;
        public Text batteryText;

        [Header("System menu")]
        public RectTransform systemMenu;
        public Button systemMenuBlocker;    // full-screen, closes the menu on outside click
        public Text systemMenuName;
        public Text systemMenuHint;
        public float systemMenuHeightMenu = 190f;
        public float systemMenuHeightGame = 284f;
        [Space]
        public GameObject menuModeRows;
        public Button logOutButton;
        public Text logOutLabel;
        public Button shutDownButton;
        [Space]
        public GameObject gameModeRows;
        public Button saveButton;
        public Button saveAndQuitButton;
        public Button quitButton;
        public Text systemStatusText;

        [Header("Background")]
        public GameObject wallpaper;        // menu mode
        public GameObject gameDim;          // game mode: dark overlay over the running game
        public ContinueWidget continueWidget;

        [Header("Dock (menu)")]
        public GameObject menuDock;
        public Button worldsIcon;
        public Button multiplayerIcon;
        public Button settingsIcon;
        public Graphic worldsIndicator;
        public Graphic multiplayerIndicator;
        public Graphic settingsIndicator;

        [Header("Dock (game)")]
        public GameObject gameDock;
        public Button ideIcon;
        public Button browserIcon;
        public Button upgradesIcon;
        public Button gameSettingsIcon;
        public Graphic ideIndicator;
        public Graphic browserIndicator;
        public Graphic upgradesIndicator;
        public Graphic gameSettingsIndicator;

        [Header("Windows")]
        public RectTransform windowLayer;   // shell windows AND laptop app windows
        public WorldsWindow worldsWindow;
        public NewWorldWindow newWorldWindow;
        public SettingsWindow settingsWindow;
        public MultiplayerWindow multiplayerWindow;

        // menu
        public event Action<string> PlayWorldRequested;
        public event Action<string, string, Difficulty> CreateWorldRequested;
        public event Action<string> JoinRequested;
        public event Action LogOutRequested;
        public event Action ShutDownRequested;
        // game
        public event Action<string> AppRequested;   // "ide", "browser", "upgrades"
        public event Action SaveRequested;
        public event Action SaveAndQuitRequested;
        public event Action QuitRequested;

        public ShellMode Mode { get; private set; } = ShellMode.Menu;
        public bool IsVisible => group.alpha > 0.01f && group.blocksRaycasts;
        public bool IsSystemMenuOpen => systemMenu.gameObject.activeSelf;

        /// <summary>Lets the game dock show which apps are open. Set by FarmDesktop.</summary>
        public static Func<string, bool> IsAppOpen = _ => false;

        private float nextClockUpdate;
        private Coroutine fade;

        private void Awake()
        {
            systemMenuButton.onClick.AddListener(() => SetSystemMenu(!IsSystemMenuOpen));
            systemMenuBlocker.onClick.AddListener(CloseSystemMenu);

            logOutButton.onClick.AddListener(() => { CloseSystemMenu(); LogOutRequested?.Invoke(); });
            shutDownButton.onClick.AddListener(() => { CloseSystemMenu(); ShutDownRequested?.Invoke(); });
            saveButton.onClick.AddListener(() => SaveRequested?.Invoke());
            saveAndQuitButton.onClick.AddListener(() => { CloseSystemMenu(); SaveAndQuitRequested?.Invoke(); });
            quitButton.onClick.AddListener(() => { CloseSystemMenu(); QuitRequested?.Invoke(); });

            worldsIcon.onClick.AddListener(() => Toggle(worldsWindow.window, worldsWindow.Open));
            multiplayerIcon.onClick.AddListener(() => Toggle(multiplayerWindow.window, multiplayerWindow.Open));
            settingsIcon.onClick.AddListener(() => Toggle(settingsWindow.window, settingsWindow.Open));
            gameSettingsIcon.onClick.AddListener(() => Toggle(settingsWindow.window, settingsWindow.Open));

            ideIcon.onClick.AddListener(() => AppRequested?.Invoke("ide"));
            browserIcon.onClick.AddListener(() => AppRequested?.Invoke("browser"));
            upgradesIcon.onClick.AddListener(() => AppRequested?.Invoke("upgrades"));

            worldsWindow.PlayRequested += slot => PlayWorldRequested?.Invoke(slot);
            worldsWindow.NewWorldRequested += newWorldWindow.Open;
            newWorldWindow.CreateRequested += (n, s, d) => CreateWorldRequested?.Invoke(n, s, d);
            multiplayerWindow.HostRequested += newWorldWindow.Open;
            multiplayerWindow.JoinRequested += ip => JoinRequested?.Invoke(ip);
        }

        /// <summary>Dock click: open the window, or close it if it's already up front.</summary>
        private static void Toggle(ShellWindow window, Action open)
        {
            if (window.IsOpen && window.transform.GetSiblingIndex() == window.transform.parent.childCount - 1)
                window.Close();
            else
                open();
        }

        // ── Menu mode ──────────────────────────────────────────────────────

        public void Show(AuthSession session)
        {
            SetMode(ShellMode.Menu);
            CloseAllShellWindows();

            bool guest = session == null || session.IsGuest;
            systemMenuName.text = guest ? "Guest" : session.Username;
            systemMenuHint.text = guest ? "Worlds stay on this PC" : "Worlds back up to your account";
            logOutLabel.text = guest ? "Sign in…" : "Log out";
            syncText.text = guest ? "Not backed up" : "Synced";
            syncText.color = guest ? FarmOS.OS.FarmUI.Amber : FarmOS.OS.FarmUI.TextMuted;

            RefreshContinue();
            UpdateClock();
            SetVisible(true, 0f);
        }

        public void RefreshContinue()
        {
            SaveHeader recent = SaveSlots.MostRecent();
            continueWidget.Bind(recent,
                resume: () => { if (recent != null) PlayWorldRequested?.Invoke(recent.slotId); },
                newWorld: newWorldWindow.Open,
                allWorlds: worldsWindow.Open);
        }

        // ── Game mode ──────────────────────────────────────────────────────

        /// <summary>Called when a world starts: switch to game mode, hidden.</summary>
        public void EnterGame(string worldName)
        {
            SetMode(ShellMode.Game);
            CloseAllShellWindows();
            AuthSession s = AccountServices.Auth.Current;
            systemMenuName.text = string.IsNullOrEmpty(worldName) ? "This world" : worldName;
            systemMenuHint.text = s == null || s.IsGuest ? "Playing as guest" : $"Signed in as {s.Username}";
            SetSystemStatus("");
            SetVisible(false, 0f);
        }

        public void ShowInGame()  { UpdateClock(); SetVisible(true, 0.15f); }
        public void HideInGame()  { CloseSystemMenu(); SetVisible(false, 0.12f); }

        public void SetSystemStatus(string message) => systemStatusText.text = message ?? "";

        // ── Shared ─────────────────────────────────────────────────────────

        public IEnumerator Hide()
        {
            SetVisible(false, 0.3f);
            yield return ShellAnim.Wait(0.3f);
        }

        public void HideInstant() => SetVisible(false, 0f);

        public void CloseSystemMenu() => SetSystemMenu(false);

        private void SetMode(ShellMode mode)
        {
            Mode = mode;
            bool game = mode == ShellMode.Game;

            wallpaper.SetActive(!game);
            gameDim.SetActive(game);
            continueWidget.gameObject.SetActive(!game);
            menuDock.SetActive(!game);
            gameDock.SetActive(game);
            menuModeRows.SetActive(!game);
            gameModeRows.SetActive(game);
            batteryRoot.SetActive(game);
            syncText.gameObject.SetActive(!game);
            systemMenu.sizeDelta = new Vector2(systemMenu.sizeDelta.x, game ? systemMenuHeightGame : systemMenuHeightMenu);
            CloseSystemMenu();
        }

        private void CloseAllShellWindows()
        {
            worldsWindow.window.CloseInstant();
            newWorldWindow.window.CloseInstant();
            settingsWindow.window.CloseInstant();
            multiplayerWindow.window.CloseInstant();
        }

        private void SetVisible(bool visible, float seconds)
        {
            gameObject.SetActive(true);
            group.interactable = group.blocksRaycasts = visible;
            if (fade != null) StopCoroutine(fade);
            if (seconds <= 0f) group.alpha = visible ? 1f : 0f;
            else fade = StartCoroutine(ShellAnim.Fade(group, visible ? 1f : 0f, seconds));
        }

        private void SetSystemMenu(bool open)
        {
            systemMenu.gameObject.SetActive(open);
            systemMenuBlocker.gameObject.SetActive(open);
            if (open) systemMenu.SetAsLastSibling();
        }

        private void Update()
        {
            if (!IsVisible) return;

            if (Time.unscaledTime >= nextClockUpdate) UpdateClock();

            if (Mode == ShellMode.Menu)
            {
                worldsIndicator.enabled      = worldsWindow.window.IsOpen || newWorldWindow.window.IsOpen;
                multiplayerIndicator.enabled = multiplayerWindow.window.IsOpen;
                settingsIndicator.enabled    = settingsWindow.window.IsOpen;
            }
            else
            {
                ideIndicator.enabled          = IsAppOpen("ide");
                browserIndicator.enabled      = IsAppOpen("browser");
                upgradesIndicator.enabled     = IsAppOpen("upgrades");
                gameSettingsIndicator.enabled = settingsWindow.window.IsOpen;
                UpdateBattery();
            }
        }

        private void UpdateBattery()
        {
            float level = FarmOS.LaptopBattery.Level01;
            Vector2 max = batteryFill.anchorMax;
            max.x = level;
            batteryFill.anchorMax = max;
            batteryFillImage.color = level > 0.2f ? FarmOS.OS.FarmUI.Text
                                   : level > 0f ? FarmOS.OS.FarmUI.Red
                                   : new Color(0f, 0f, 0f, 0f);
            batteryText.text = FarmOS.LaptopBattery.IsCharging
                ? $"{FarmOS.LaptopBattery.Percent}%  charging"
                : $"{FarmOS.LaptopBattery.Percent}%";
        }

        private void UpdateClock()
        {
            nextClockUpdate = Time.unscaledTime + 1f;
            clockText.text = DateTime.Now.ToString("MMM d  HH:mm");
        }
    }
}
