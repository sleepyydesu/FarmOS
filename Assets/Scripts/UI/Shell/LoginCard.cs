// Scripts/UI/Shell/LoginCard.cs
// Minimal, Ubuntu-style sign-in: avatar, ONE field at a time.
//
//   Sign in          Email [›]  →  [‹] Password [›]  →  sign in
//   Create account   Email [›]  →  [‹] Username [›]  →  [‹] Password [›]  →  create
//
// Enter / › moves forward, ‹ / Esc goes back. "Continue as guest" sits under the
// field on every step, and the link under it switches between signing in and
// creating an account. The first field is reused for the email and username
// steps (its placeholder changes), so the prefab needs no extra fields.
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
        public InputField usernameField;     // the email step, and the username step when creating an account
        public InputField passwordField;
        public Graphic usernameFocusRing;    // shown while the field has focus
        public Graphic passwordFocusRing;
        public Text usernameLabel;           // what was typed so far, shown under the avatar

        [Header("Buttons")]
        public Button backButton;
        public Button nextButton;
        public Button guestButton;
        [Tooltip("\"Create an account\" / \"I already have an account\". Optional.")]
        public Button modeButton;
        public Text modeLabel;

        [Header("Messages")]
        public Text errorText;
        public Text busyText;
        public Color errorColor = new Color(0.94f, 0.36f, 0.33f);
        public Color infoColor  = new Color(0.62f, 0.86f, 0.62f);

        /// <summary>(email, password)</summary>
        public event Action<string, string> SignInRequested;
        /// <summary>(email, username, password)</summary>
        public event Action<string, string, string> SignUpRequested;
        public event Action GuestRequested;

        private enum Step { Email, Username, Password }

        private bool creating;
        private Step step;
        private string email = "", username = "";

        private void Awake()
        {
            nextButton.onClick.AddListener(Advance);
            backButton.onClick.AddListener(Back);
            guestButton.onClick.AddListener(() => { if (formGroup.interactable) GuestRequested?.Invoke(); });
            if (modeButton != null) modeButton.onClick.AddListener(() => { if (formGroup.interactable) SetMode(!creating); });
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
            else if (step != Step.Email && Keyboard.current.escapeKey.wasPressedThisFrame)
                Back();
        }

        // ── Steps ────────────────────────────────────────────────────────────

        private void Advance()
        {
            if (!formGroup.interactable) return;

            switch (step)
            {
                case Step.Email:
                    string e = usernameField.text.Trim();
                    if (e.Length == 0) { ShowError("Enter your email."); return; }
                    if (!e.Contains("@")) { ShowError("That doesn't look like an email address."); return; }
                    email = e;
                    SetStep(creating ? Step.Username : Step.Password);
                    return;

                case Step.Username:
                    string u = usernameField.text.Trim();
                    if (u.Length < 3) { ShowError("Pick a username (3–20 letters, numbers or _)."); return; }
                    username = u;
                    SetStep(Step.Password);
                    return;

                case Step.Password:
                    if (string.IsNullOrEmpty(passwordField.text)) { passwordField.Select(); return; }
                    if (creating) SignUpRequested?.Invoke(email, username, passwordField.text);
                    else SignInRequested?.Invoke(email, passwordField.text);
                    return;
            }
        }

        private void Back()
        {
            if (!formGroup.interactable) return;
            if (step == Step.Password) SetStep(creating ? Step.Username : Step.Email);
            else if (step == Step.Username) SetStep(Step.Email);
        }

        private void SetStep(Step s)
        {
            step = s;
            bool password = s == Step.Password;

            usernameField.gameObject.SetActive(!password);
            passwordField.gameObject.SetActive(password);
            backButton.gameObject.SetActive(s != Step.Email);

            // The shared first field: email or username.
            if (!password)
            {
                usernameField.text = s == Step.Email ? email : username;
                usernameField.contentType = s == Step.Email ? InputField.ContentType.EmailAddress : InputField.ContentType.Alphanumeric;
                usernameField.characterLimit = s == Step.Email ? 120 : 20;
                if (usernameField.placeholder is Text ph) ph.text = s == Step.Email ? "Email" : "Choose a username";
            }

            usernameLabel.gameObject.SetActive(s != Step.Email);
            usernameLabel.text = creating && s == Step.Password ? $"{username}  ·  {email}" : email;

            passwordField.text = "";
            if (passwordField.placeholder is Text pp) pp.text = creating ? "Choose a password (6+)" : "Password";

            ClearError();
            InputField focus = password ? passwordField : usernameField;
            focus.Select();
            focus.ActivateInputField();
        }

        private void SetMode(bool create)
        {
            creating = create;
            if (modeLabel != null) modeLabel.text = create ? "I already have an account" : "Create an account";
            SetStep(Step.Email);
        }

        /// <summary>Back to signing in with this email filled in (after "check your email").</summary>
        public void SwitchToSignIn(string withEmail)
        {
            creating = false;
            email = withEmail ?? "";
            if (modeLabel != null) modeLabel.text = "Create an account";
            SetStep(Step.Email);
        }

        // ── Show / hide ──────────────────────────────────────────────────────

        public IEnumerator Show()
        {
            gameObject.SetActive(true);
            SetBusy(false, null);
            SetMode(false);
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
            if (step == Step.Password)
            {
                passwordField.text = "";   // before the message: clearing fires onValueChanged → ClearError
                passwordField.Select();
                passwordField.ActivateInputField();
            }
            errorText.color = errorColor;
            errorText.text = message;
        }

        /// <summary>Good news that isn't a sign-in (e.g. "check your email").</summary>
        public void ShowInfo(string message)
        {
            errorText.color = infoColor;
            errorText.text = message;
        }

        private void ClearError() => errorText.text = "";
    }
}
