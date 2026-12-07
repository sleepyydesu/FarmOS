// Scripts/UI/Shell/DesktopShell.cs
// The main menu as a minimal GNOME/Ubuntu-style desktop:
//   top bar  — brand, clock, sync state, power icon → system menu (account, Log out, Shut down)
//   dock     — Worlds / Multiplayer / Settings, with a dot under apps whose window is open
//   centre   — the Continue card
// Pure presentation: every action is raised as an event for MainMenuManager.
using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace FarmOS.Shell
{
    public class DesktopShell : MonoBehaviour
    {
        public CanvasGroup group;

        [Header("Top bar")]
        public Text clockText;
        public Text syncText;
        public Button systemMenuButton;     // power icon

        [Header("System menu")]
        public GameObject systemMenu;
        public Button systemMenuBlocker;    // full-screen, closes the menu on outside click
        public Text systemMenuName;
        public Text systemMenuHint;
        public Button logOutButton;
        public Text logOutLabel;
        public Button shutDownButton;

        [Header("Desktop")]
        public ContinueWidget continueWidget;

        [Header("Dock")]
        public Button worldsIcon;
        public Button multiplayerIcon;
        public Button settingsIcon;
        public Graphic worldsIndicator;
        public Graphic multiplayerIndicator;
        public Graphic settingsIndicator;

        [Header("Windows")]
        public WorldsWindow worldsWindow;
        public NewWorldWindow newWorldWindow;
        public SettingsWindow settingsWindow;
        public MultiplayerWindow multiplayerWindow;

        public event Action<string> PlayWorldRequested;
        public event Action<string, string, Difficulty> CreateWorldRequested;
        public event Action<string> JoinRequested;
        public event Action LogOutRequested;
        public event Action ShutDownRequested;

        private float nextClockUpdate;

        private void Awake()
        {
            systemMenuButton.onClick.AddListener(() => SetSystemMenu(!systemMenu.activeSelf));
            systemMenuBlocker.onClick.AddListener(() => SetSystemMenu(false));
            logOutButton.onClick.AddListener(() => { SetSystemMenu(false); LogOutRequested?.Invoke(); });
            shutDownButton.onClick.AddListener(() => { SetSystemMenu(false); ShutDownRequested?.Invoke(); });

            worldsIcon.onClick.AddListener(() => Toggle(worldsWindow.window, worldsWindow.Open));
            multiplayerIcon.onClick.AddListener(() => Toggle(multiplayerWindow.window, multiplayerWindow.Open));
            settingsIcon.onClick.AddListener(() => Toggle(settingsWindow.window, settingsWindow.Open));

            worldsWindow.PlayRequested += slot => PlayWorldRequested?.Invoke(slot);
            worldsWindow.NewWorldRequested += newWorldWindow.Open;
            newWorldWindow.CreateRequested += (n, s, d) => CreateWorldRequested?.Invoke(n, s, d);
            multiplayerWindow.HostRequested += newWorldWindow.Open;
            multiplayerWindow.JoinRequested += ip => JoinRequested?.Invoke(ip);
        }

        /// <summary>Dock click: open the app, or bring it forward / close it if it is already up front.</summary>
        private static void Toggle(ShellWindow window, Action open)
        {
            if (window.IsOpen && window.transform.GetSiblingIndex() == window.transform.parent.childCount - 1)
                window.Close();
            else
                open();
        }

        public void Show(AuthSession session)
        {
            gameObject.SetActive(true);
            ShellAnim.SetVisible(group, true);

            SetSystemMenu(false);
            worldsWindow.window.CloseInstant();
            newWorldWindow.window.CloseInstant();
            settingsWindow.window.CloseInstant();
            multiplayerWindow.window.CloseInstant();

            bool guest = session == null || session.IsGuest;
            systemMenuName.text = guest ? "Guest" : session.Username;
            systemMenuHint.text = guest ? "Worlds stay on this PC" : "Worlds back up to your account";
            logOutLabel.text = guest ? "Sign in…" : "Log out";
            syncText.text = guest ? "Not backed up" : "Synced";
            syncText.color = guest ? FarmOS.OS.FarmUI.Amber : FarmOS.OS.FarmUI.TextMuted;

            RefreshContinue();
            UpdateClock();
        }

        public IEnumerator Hide()
        {
            group.interactable = group.blocksRaycasts = false;
            yield return ShellAnim.Fade(group, 0f, 0.3f);
            gameObject.SetActive(false);
        }

        public void HideInstant()
        {
            ShellAnim.SetVisible(group, false);
            gameObject.SetActive(false);
        }

        public void RefreshContinue()
        {
            SaveHeader recent = SaveSlots.MostRecent();
            continueWidget.Bind(recent,
                resume: () => { if (recent != null) PlayWorldRequested?.Invoke(recent.slotId); },
                newWorld: newWorldWindow.Open,
                allWorlds: worldsWindow.Open);
        }

        private void SetSystemMenu(bool open)
        {
            systemMenu.SetActive(open);
            systemMenuBlocker.gameObject.SetActive(open);
            if (open) systemMenu.transform.SetAsLastSibling();
        }

        private void Update()
        {
            if (Time.unscaledTime >= nextClockUpdate) UpdateClock();

            if (worldsIndicator != null)      worldsIndicator.enabled      = worldsWindow.window.IsOpen || newWorldWindow.window.IsOpen;
            if (multiplayerIndicator != null) multiplayerIndicator.enabled = multiplayerWindow.window.IsOpen;
            if (settingsIndicator != null)    settingsIndicator.enabled    = settingsWindow.window.IsOpen;
        }

        private void UpdateClock()
        {
            nextClockUpdate = Time.unscaledTime + 1f;
            clockText.text = DateTime.Now.ToString("MMM d  HH:mm");
        }
    }
}
