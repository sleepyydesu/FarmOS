// Scripts/UI/Shell/LoginCard.cs
// Minimal, Ubuntu-style sign-in: avatar, ONE field at a time.
//   Step 1  Username  [›]        Enter / › → step 2
//   Step 2  [‹] Password [›]     Enter / › → sign in, ‹ / Esc → back
// "Continue as guest" sits under the field on both steps.
// Raises events only; BootScreen decides what signing in means.
using System;
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace FarmOS.Shell
{
    public class LoginCard : MonoBehaviour
    {
        public CanvasGroup group;
        public CanvasGroup formGroup;        // field row + guest link, dimmed while busy

        [Header("Fields")]
        public InputField usernameField;
        public InputField passwordField;
        public Graphic usernameFocusRing;    // shown while the field has focus
        public Graphic passwordFocusRing;
        public Text usernameLabel;           // shown under the avatar on step 2

        [Header("Buttons")]
        public Button backButton;
        public Button nextButton;
        public Button guestButton;

        [Header("Messages")]
        public Text errorText;
        public Text busyText;

        public event Action<string, string> SignInRequested;
        public event Action GuestRequested;

        private bool onPasswordStep;

        private void Awake()
        {
            nextButton.onClick.AddListener(Advance);
            backButton.onClick.AddListener(() => SetStep(password: false));
            guestButton.onClick.AddListener(() => { if (formGroup.interactable) GuestRequested?.Invoke(); });
            usernameField.onValueChanged.AddListener(_ => ClearError());
            passwordField.onValueChanged.AddListener(_ => ClearError());
        }

        private void Update()
        {
            if (usernameFocusRing != null) usernameFocusRing.enabled = usernameField.isFocused;
            if (passwordFocusRing != null) passwordFocusRing.enabled = passwordField.isFocused;

            if (!group.interactable || !formGroup.interactable || Keyboard.current == null) return;

            if (Keyboard.current.enterKey.wasPressedThisFrame || Keyboard.current.numpadEnterKey.wasPressedThisFrame)
                Advance();
            else if (onPasswordStep && Keyboard.current.escapeKey.wasPressedThisFrame)
                SetStep(password: false);
        }

        private void Advance()
        {
            if (!formGroup.interactable) return;

            if (!onPasswordStep)
            {
                if (string.IsNullOrWhiteSpace(usernameField.text)) { ShowError("Enter your username."); return; }
                SetStep(password: true);
                return;
            }

            if (string.IsNullOrEmpty(passwordField.text)) { passwordField.Select(); return; }
            SignInRequested?.Invoke(usernameField.text.Trim(), passwordField.text);
        }

        private void SetStep(bool password)
        {
            onPasswordStep = password;
            usernameField.gameObject.SetActive(!password);
            passwordField.gameObject.SetActive(password);
            backButton.gameObject.SetActive(password);
            usernameLabel.gameObject.SetActive(password);
            usernameLabel.text = usernameField.text.Trim();
            passwordField.text = "";
            ClearError();
            (password ? passwordField : usernameField).Select();
            (password ? passwordField : usernameField).ActivateInputField();
        }

        public IEnumerator Show()
        {
            gameObject.SetActive(true);
            SetBusy(false, null);
            SetStep(password: false);
            group.interactable = group.blocksRaycasts = true;

            var rt = (RectTransform)transform;
            Vector2 end = rt.anchoredPosition;
            Vector2 start = end + new Vector2(0f, -20f);
            float from = group.alpha;
            yield return ShellAnim.Tween(0.35f, k =>
            {
                group.alpha = Mathf.Lerp(from, 1f, k);
                rt.anchoredPosition = Vector2.LerpUnclamped(start, end, k);
            });
            usernameField.Select();
            usernameField.ActivateInputField();
        }

        public IEnumerator Hide()
        {
            group.interactable = group.blocksRaycasts = false;
            yield return ShellAnim.Fade(group, 0f, 0.25f);
            gameObject.SetActive(false);
        }

        public void HideInstant()
        {
            ShellAnim.SetVisible(group, false);
            gameObject.SetActive(false);
        }

        public void SetBusy(bool busy, string message)
        {
            formGroup.interactable = !busy;
            formGroup.alpha = busy ? 0.4f : 1f;
            busyText.gameObject.SetActive(busy);
            busyText.text = message ?? "";
            if (busy) ClearError();
        }

        /// <summary>A failed sign-in: stay on the password step with the field cleared.</summary>
        public void ShowError(string message)
        {
            if (onPasswordStep)
            {
                passwordField.text = "";   // before the message: clearing fires onValueChanged → ClearError
                passwordField.Select();
                passwordField.ActivateInputField();
            }
            errorText.text = message;
        }

        private void ClearError() => errorText.text = "";
    }
}
