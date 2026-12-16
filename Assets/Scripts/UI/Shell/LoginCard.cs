// Scripts/UI/Shell/LoginCard.cs
// Minimal, Ubuntu-style sign-in: avatar, ONE field at a time.
//
//   Sign in          Email [›]  →  [‹] Password [›]  →  sign in
//   Create account   Email [›]  →  [‹] Username [›]  →  [‹] Password [›]  →  create
//   Forgot password  (on the password step) → code emailed →
//                    [‹] [8 digit boxes]  →  New password [›]  →  signed in
//
// Enter / › moves forward, ‹ / Esc goes back. "Continue as guest" sits under the
// field on every step, and the link under it switches between signing in and
// creating an account. The first field is reused for the email and username
// steps (its placeholder changes), and the password field for the new password.
//
// The code boxes are just pictures: one invisible InputField spans the row and
// takes the typing, so backspace, arrow keys and pasting a whole code all work
// without juggling focus between eight fields. The card submits the code by
// itself once the last digit is in.
//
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
        public CanvasGroup formGroup;        // field row + links, dimmed while busy

        [Header("Fields")]
        public InputField usernameField;     // the email step, and the username step when creating an account
        public InputField passwordField;     // password, or the new password after a reset code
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

        [Header("Forgot password")]
        [Tooltip("\"Forgot password?\" — shown on the password step when signing in.")]
        public Button forgotButton;
        [Tooltip("\"Send a new code\" — shown on the code step.")]
        public Button resendButton;
        [Tooltip("The row of digit boxes.")]
        public RectTransform codeRow;
        [Tooltip("Invisible field over the boxes that takes the typing.")]
        public InputField codeInput;
        public Image[] codeBoxes;
        public Text[] codeDigits;
        public Color codeBoxColor  = new Color(0.17f, 0.19f, 0.20f);
        public Color codeBoxActive = new Color(0.48f, 0.85f, 0.56f);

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
        /// <summary>(email) — send a reset code. Also raised by "Send a new code".</summary>
        public event Action<string> ResetCodeRequested;
        /// <summary>(email, code) — all digits typed.</summary>
        public event Action<string, string> ResetCodeEntered;
        /// <summary>(new password) — after a good code.</summary>
        public event Action<string> NewPasswordRequested;

        private enum Step { Email, Username, Password, Code, NewPassword }

        private bool creating;
        private Step step;
        private string email = "", username = "";
        private int codeLength = 8;
        private string submittedCode;

        /// <summary>True while the digit boxes are showing.</summary>
        public bool OnCodeStep => step == Step.Code;

        public bool HasResetUI => forgotButton != null && codeRow != null && codeInput != null;

        private void Awake()
        {
            nextButton.onClick.AddListener(Advance);
            backButton.onClick.AddListener(Back);
            guestButton.onClick.AddListener(() => { if (formGroup.interactable) GuestRequested?.Invoke(); });
            if (modeButton != null) modeButton.onClick.AddListener(() => { if (formGroup.interactable) SetMode(!creating); });
            if (forgotButton != null) forgotButton.onClick.AddListener(() => { if (formGroup.interactable) ResetCodeRequested?.Invoke(email); });
            if (resendButton != null) resendButton.onClick.AddListener(() => { if (formGroup.interactable) ResetCodeRequested?.Invoke(email); });
            if (codeInput != null) codeInput.onValueChanged.AddListener(OnCodeChanged);
            usernameField.onValueChanged.AddListener(_ => ClearErrorOnly());
            passwordField.onValueChanged.AddListener(_ => ClearErrorOnly());
        }

        private void Update()
        {
            if (usernameFocusRing != null) usernameFocusRing.enabled = usernameField.isFocused;
            if (passwordFocusRing != null) passwordFocusRing.enabled = passwordField.isFocused;
            if (step == Step.Code) PaintCode();

            if (!group.interactable || !formGroup.interactable || Keyboard.current == null) return;

            if (Keyboard.current.enterKey.wasPressedThisFrame || Keyboard.current.numpadEnterKey.wasPressedThisFrame)
                Advance();
            else if (step != Step.Email && step != Step.NewPassword && Keyboard.current.escapeKey.wasPressedThisFrame)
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

                case Step.Code:
                    if (CurrentCode.Length == codeLength) SubmitCode();
                    else { codeInput.Select(); codeInput.ActivateInputField(); }
                    return;

                case Step.NewPassword:
                    if (string.IsNullOrEmpty(passwordField.text)) { passwordField.Select(); return; }
                    NewPasswordRequested?.Invoke(passwordField.text);
                    return;
            }
        }

        private void Back()
        {
            if (!formGroup.interactable) return;
            switch (step)
            {
                case Step.Password: SetStep(creating ? Step.Username : Step.Email); break;
                case Step.Username: SetStep(Step.Email); break;
                case Step.Code:     SetStep(Step.Password); break;
            }
        }

        private void SetStep(Step s)
        {
            step = s;
            bool pwField = s == Step.Password || s == Step.NewPassword;
            bool code = s == Step.Code;

            usernameField.gameObject.SetActive(!pwField && !code);
            passwordField.gameObject.SetActive(pwField);
            if (codeRow != null) codeRow.gameObject.SetActive(code);
            backButton.gameObject.SetActive(s != Step.Email && s != Step.NewPassword);

            // The links that belong to each step.
            if (forgotButton != null) forgotButton.gameObject.SetActive(s == Step.Password && !creating);
            if (resendButton != null) resendButton.gameObject.SetActive(code);
            if (modeButton != null) modeButton.gameObject.SetActive(s != Step.Code && s != Step.NewPassword && !(s == Step.Password && !creating && forgotButton != null));

            // The shared first field: email or username.
            if (s == Step.Email || s == Step.Username)
            {
                usernameField.text = s == Step.Email ? email : username;
                usernameField.contentType = s == Step.Email ? InputField.ContentType.EmailAddress : InputField.ContentType.Alphanumeric;
                usernameField.characterLimit = s == Step.Email ? 120 : 20;
                if (usernameField.placeholder is Text ph) ph.text = s == Step.Email ? "Email" : "Choose a username";
            }

            usernameLabel.gameObject.SetActive(s != Step.Email);
            usernameLabel.text = creating && s == Step.Password ? $"{username}  ·  {email}" : email;

            passwordField.text = "";
            if (passwordField.placeholder is Text pp)
                pp.text = s == Step.NewPassword ? "New password (6+)" : creating ? "Choose a password (6+)" : "Password";

            if (code)
            {
                submittedCode = null;
                codeInput.text = "";
                codeInput.characterLimit = codeLength;
                for (int i = 0; i < codeBoxes.Length; i++)
                    codeBoxes[i].gameObject.SetActive(i < codeLength);
                PaintCode();
            }

            ClearError();
            Selectable focus = code ? codeInput : pwField ? passwordField : usernameField;
            focus.Select();
            if (focus is InputField f) f.ActivateInputField();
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

        // ── Reset code ───────────────────────────────────────────────────────

        private string CurrentCode => codeInput != null ? codeInput.text : "";

        /// <summary>The code was sent: show the digit boxes.</summary>
        public void ShowCodeStep(int length, string info)
        {
            codeLength = Mathf.Clamp(length, 1, codeBoxes != null ? codeBoxes.Length : 8);
            SetStep(Step.Code);
            if (!string.IsNullOrEmpty(info)) ShowInfo(info);
        }

        /// <summary>A new code was sent while already on the code step.</summary>
        public void CodeResent(string info)
        {
            codeInput.text = "";
            submittedCode = null;
            codeInput.Select();
            codeInput.ActivateInputField();
            ShowInfo(info);
        }

        /// <summary>The code was wrong: clear the boxes, keep the step.</summary>
        public void RejectCode(string message)
        {
            codeInput.text = "";   // before the message: clearing fires onValueChanged → ClearError
            submittedCode = null;
            codeInput.Select();
            codeInput.ActivateInputField();
            errorText.color = errorColor;
            errorText.text = message;
        }

        /// <summary>The code was right: ask for the new password.</summary>
        public void ShowNewPasswordStep(string info)
        {
            SetStep(Step.NewPassword);
            if (!string.IsNullOrEmpty(info)) ShowInfo(info);
        }

        private void OnCodeChanged(string text)
        {
            // Digits only (a pasted "1234 5678" or "Your code: 12345678" still works).
            var digits = new System.Text.StringBuilder();
            foreach (char c in text) if (c >= '0' && c <= '9' && digits.Length < codeLength) digits.Append(c);
            if (digits.ToString() != text) { codeInput.SetTextWithoutNotify(digits.ToString()); codeInput.caretPosition = digits.Length; }

            ClearErrorOnly();
            PaintCode();
            if (digits.Length == codeLength && formGroup.interactable) SubmitCode();
        }

        private void SubmitCode()
        {
            string code = CurrentCode;
            if (code == submittedCode) return;   // the same code twice (Enter after the auto-submit)
            submittedCode = code;
            ResetCodeEntered?.Invoke(email, code);
        }

        private void PaintCode()
        {
            if (codeBoxes == null) return;
            string code = CurrentCode;
            bool focused = codeInput.isFocused;
            for (int i = 0; i < codeBoxes.Length && i < codeLength; i++)
            {
                if (codeDigits != null && i < codeDigits.Length) codeDigits[i].text = i < code.Length ? code[i].ToString() : "";
                bool active = focused && (i == code.Length || (code.Length == codeLength && i == codeLength - 1));
                codeBoxes[i].color = active ? codeBoxActive : codeBoxColor;
            }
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
            if (step == Step.Password || step == Step.NewPassword)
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

        /// <summary>Typing clears a red error, but not a hint like "we sent a code to…".</summary>
        private void ClearErrorOnly()
        {
            if (errorText.color == errorColor) errorText.text = "";
        }
    }
}
