// Scripts/UI/Shell/MultiplayerWindow.cs
// Host = start a new world others can join (same path as single-player, which
// is already a local host). Join = connect by IP.
using System;
using UnityEngine;
using UnityEngine.UI;

namespace FarmOS.Shell
{
    public class MultiplayerWindow : MonoBehaviour
    {
        public ShellWindow window;
        public Button hostButton;
        public InputField ipField;
        public Button joinButton;
        public Text statusText;

        public event Action HostRequested;
        public event Action<string> JoinRequested;

        private void Awake()
        {
            hostButton.onClick.AddListener(() => HostRequested?.Invoke());
            joinButton.onClick.AddListener(() =>
            {
                string ip = string.IsNullOrWhiteSpace(ipField.text) ? "127.0.0.1" : ipField.text.Trim();
                JoinRequested?.Invoke(ip);
            });
        }

        public void Open()
        {
            SetStatus("");
            window.Open();
        }

        public void SetStatus(string message) => statusText.text = message ?? "";
    }
}
