// Scripts/UI/Shell/BootScreen.cs
// The "power on" sequence: FarmOS logo on black → progress bar with real startup
// work → logo slides to the bottom → login card (only if no session) → done.
//
// Everything this script touches is prebuilt in the MainMenu scene by
// FarmOS ▸ UI ▸ Build OS Shell, so positions, fonts and colours are editable in
// the Inspector. The script only animates and fills in text.
//
// HOW THE BAR MOVES
// Each step has a weight. The bar's TARGET is the finished weight so far, but
// what is DRAWN is also capped by elapsed / minimumSeconds, so a fast machine
// still gets a readable boot instead of a one-frame flash. After the first ever
// boot, any key or click lifts that cap (skips the padding, never the work).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace FarmOS.Shell
{
    public class BootScreen : MonoBehaviour
    {
        [Header("Layers")]
        public CanvasGroup group;            // whole black boot layer
        public CanvasGroup logoGroup;
        public RectTransform logo;
        public CanvasGroup progressGroup;
        public RectTransform progressFill;   // anchored left; anchorMax.x is driven
        public Text statusText;
        public LoginCard loginCard;

        [Header("Login top bar (clock + power, shown with the login only)")]
        public CanvasGroup topBarGroup;
        public Text topBarClock;
        public Button powerButton;

        [Header("Logo positions")]
        public Vector2 logoCenterPosition = new Vector2(0f, 40f);
        public Vector2 logoBottomPosition = new Vector2(0f, -440f);
        [Range(0.2f, 1f)] public float logoBottomScale = 0.45f;

        [Header("Timing")]
        [Tooltip("Shortest the bar takes on a fast machine. Skippable after the first boot.")]
        public float minimumSeconds = 1.8f;
        public float logoSlideSeconds = 0.7f;

        private const string BootedOncePref = "farmos.shell.bootedOnce";

        private float shownProgress;
        private float targetProgress;
        private float startTime;
        private bool  skipPadding;
        private bool  canSkip;

        // ── Public entry points (driven by MainMenuManager) ─────────────────

        /// <summary>Full power-on. Calls <paramref name="onReady"/> once a session exists and worlds are synced.</summary>
        public IEnumerator RunBoot(Action<AuthSession> onReady)
        {
            ResetLayout();
            canSkip = PlayerPrefs.GetInt(BootedOncePref, 0) == 1;

            yield return ShellAnim.Fade(logoGroup, 1f, 0.6f);
            yield return ShellAnim.Wait(0.2f);
            yield return ShellAnim.Fade(progressGroup, 1f, 0.3f);

            AuthSession session = null;
            var steps = new List<(string label, float weight, Func<IEnumerator> run)>
            {
                ("Loading settings",      0.5f, () => Step(LoadSettings)),
                ("Starting save service", 0.5f, () => Step(() => SaveManager.Ensure())),
                ("Scanning worlds",       1f,   () => Step(ScanWorlds)),
                ("Checking session",      1f,   () => CheckSession(s => session = s)),
                ("Syncing worlds",        2f,   () => SyncIfSignedIn(() => session)),
            };

            yield return RunSteps(steps);

            PlayerPrefs.SetInt(BootedOncePref, 1);
            PlayerPrefs.Save();

            yield return ShellAnim.Fade(progressGroup, 0f, 0.25f);
            yield return SlideLogoDown();

            if (session != null) { onReady(session); yield break; }

            yield return RunLoginCard(onReady);
        }

        /// <summary>Log out from the desktop: straight to the login card, logo already at the bottom.</summary>
        public IEnumerator RunLogin(Action<AuthSession> onReady)
        {
            gameObject.SetActive(true);
            ShellAnim.SetVisible(group, true);
            group.alpha = 0f;
            ShellAnim.SetVisible(progressGroup, false);
            logoGroup.alpha = 1f;
            logo.anchoredPosition = logoBottomPosition;
            logo.localScale = Vector3.one * logoBottomScale;
            loginCard.HideInstant();
            SetTopBar(false);

            yield return ShellAnim.Fade(group, 1f, 0.35f);
            yield return RunLoginCard(onReady);
        }

        /// <summary>Fades the boot layer away to reveal the desktop underneath.</summary>
        public IEnumerator Hide()
        {
            group.blocksRaycasts = false;
            yield return ShellAnim.Fade(group, 0f, 0.45f);
            gameObject.SetActive(false);
        }

        public IEnumerator RunShutdown()
        {
            shuttingDown = true;
            gameObject.SetActive(true);
            SetTopBar(false);
            ShellAnim.SetVisible(group, true);
            group.alpha = 0f;
            loginCard.HideInstant();
            ShellAnim.SetVisible(progressGroup, false);
            logoGroup.alpha = 1f;
            logo.anchoredPosition = logoCenterPosition;
            logo.localScale = Vector3.one;
            yield return ShellAnim.Fade(group, 1f, 0.4f);

            statusText.text = "Shutting down…";
            progressGroup.alpha = 1f;
            SetFill(1f);
            yield return ShellAnim.Wait(0.8f);
            yield return ShellAnim.Fade(logoGroup, 0f, 0.4f);

#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        // ── Steps ────────────────────────────────────────────────────────────

        private static void LoadSettings()
        {
            // These read PlayerPrefs lazily; touching them here means the first
            // read happens behind the boot bar instead of on a button press.
            _ = GraphicsSettings.FoliageQuality;
            _ = ControlSettings.MouseSensitivity;
            _ = DifficultySettings.LastUsed;
        }

        private void ScanWorlds()
        {
            int n = SaveSlots.List().Count;
            statusText.text = n == 1 ? "Found 1 world" : $"Found {n} worlds";
        }

        private IEnumerator CheckSession(Action<AuthSession> result)
        {
            Task<AuthSession> t = AccountServices.Auth.RestoreSessionAsync();
            yield return ShellAnim.Await(t);
            AuthSession s = t.Status == TaskStatus.RanToCompletion ? t.Result : null;
            statusText.text = s != null ? $"Welcome back, {s.Username}" : "No saved session";
            result(s);
        }

        private IEnumerator SyncIfSignedIn(Func<AuthSession> session)
        {
            AuthSession s = session();
            if (s == null || s.IsGuest) yield break;   // synced after login instead
            yield return RunSync(s, msg => statusText.text = msg);
        }

        private static IEnumerator RunSync(AuthSession s, Action<string> status)
        {
            Task<SyncResult> t = AccountServices.Sync.SyncAllAsync(s, (_, msg) => status(msg));
            yield return ShellAnim.Await(t);
            if (t.Status != TaskStatus.RanToCompletion || !t.Result.Ok)
                status(t.Status == TaskStatus.RanToCompletion && !string.IsNullOrEmpty(t.Result.Error)
                    ? t.Result.Error
                    : "Couldn't sync. Your worlds are still on this PC.");
            else if (t.Result.Conflicts > 0)
                status($"{t.Result.Conflicts} world(s) need your attention");
        }

        private IEnumerator Step(Action work)
        {
            work();
            yield return null;
        }

        private IEnumerator RunSteps(List<(string label, float weight, Func<IEnumerator> run)> steps)
        {
            float total = 0f;
            foreach (var s in steps) total += s.weight;

            startTime = Time.unscaledTime;
            shownProgress = targetProgress = 0f;
            skipPadding = false;
            SetFill(0f);

            float done = 0f;
            foreach (var s in steps)
            {
                statusText.text = s.label + "…";
                yield return s.run();
                done += s.weight;
                targetProgress = done / total;
            }

            while (shownProgress < 0.999f) yield return null;
        }

        private bool shuttingDown;

        private void Awake()
        {
            if (powerButton != null)
                powerButton.onClick.AddListener(() =>
                {
                    if (shuttingDown) return;
                    StopAllCoroutines();
                    StartCoroutine(RunShutdown());
                });
        }

        private void Update()
        {
            if (topBarGroup != null && topBarGroup.alpha > 0f && topBarClock != null)
                topBarClock.text = System.DateTime.Now.ToString("MMM d  HH:mm");

            if (progressGroup == null || progressGroup.alpha <= 0f) return;

            if (canSkip && !skipPadding && AnyInput()) skipPadding = true;

            float timeCap = skipPadding || minimumSeconds <= 0f
                ? 1f
                : (Time.unscaledTime - startTime) / minimumSeconds;
            float goal = Mathf.Min(targetProgress, timeCap);
            shownProgress = Mathf.MoveTowards(shownProgress, goal, Time.unscaledDeltaTime * 2.5f);
            SetFill(shownProgress);
        }

        private static bool AnyInput()
        {
            return (Keyboard.current != null && Keyboard.current.anyKey.wasPressedThisFrame)
                || (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame);
        }

        // ── Login ────────────────────────────────────────────────────────────

        private IEnumerator RunLoginCard(Action<AuthSession> onReady)
        {
            AuthSession result = null;
            bool busy = false;

            void OnGuest()
            {
                if (busy) return;
                result = AccountServices.Auth.ContinueAsGuest();
            }

            void OnSignIn(string user, string pass)
            {
                if (busy) return;
                StartCoroutine(SignIn(user, pass));
            }

            IEnumerator SignIn(string user, string pass)
            {
                busy = true;
                loginCard.SetBusy(true, "Signing in…");
                Task<AuthResult> t = AccountServices.Auth.SignInAsync(user, pass);
                yield return ShellAnim.Await(t);

                if (t.Status != TaskStatus.RanToCompletion || !t.Result.Ok)
                {
                    loginCard.SetBusy(false, null);
                    loginCard.ShowError(t.Status == TaskStatus.RanToCompletion
                        ? t.Result.Error
                        : "Couldn't reach the server. Try again or continue as guest.");
                    busy = false;
                    yield break;
                }

                yield return RunSync(t.Result.Session, msg => loginCard.SetBusy(true, msg));
                result = t.Result.Session;
            }

            void OnSignUp(string email, string username, string pass)
            {
                if (busy) return;
                StartCoroutine(SignUp(email, username, pass));
            }

            IEnumerator SignUp(string email, string username, string pass)
            {
                busy = true;
                loginCard.SetBusy(true, "Creating your account…");
                Task<AuthResult> t = AccountServices.Auth.SignUpAsync(email, username, pass);
                yield return ShellAnim.Await(t);
                loginCard.SetBusy(false, null);
                busy = false;

                if (t.Status != TaskStatus.RanToCompletion)
                {
                    loginCard.ShowError("Couldn't reach the server. Try again or continue as guest.");
                    yield break;
                }
                if (!string.IsNullOrEmpty(t.Result.Info))
                {
                    // Email confirmation: back to signing in, email already filled in.
                    loginCard.SwitchToSignIn(email);
                    loginCard.ShowInfo(t.Result.Info);
                    yield break;
                }
                if (!t.Result.Ok)
                {
                    loginCard.ShowError(t.Result.Error);
                    yield break;
                }

                busy = true;
                yield return RunSync(t.Result.Session, msg => loginCard.SetBusy(true, msg));
                result = t.Result.Session;
            }

            // ── Forgot password: send code → check code → new password ──────

            void OnResetCode(string email)
            {
                if (busy) return;
                StartCoroutine(SendCode(email));
            }

            IEnumerator SendCode(string email)
            {
                busy = true;
                loginCard.SetBusy(true, "Sending a code…");
                Task<AuthResult> t = AccountServices.Auth.RequestPasswordResetAsync(email);
                yield return ShellAnim.Await(t);
                loginCard.SetBusy(false, null);
                busy = false;

                if (t.Status != TaskStatus.RanToCompletion) { loginCard.ShowError("Couldn't reach the server. Try again."); yield break; }
                if (!string.IsNullOrEmpty(t.Result.Error)) { loginCard.ShowError(t.Result.Error); yield break; }

                if (loginCard.OnCodeStep) loginCard.CodeResent(t.Result.Info);
                else loginCard.ShowCodeStep(AccountServices.Auth.ResetCodeLength, t.Result.Info);
            }

            void OnCodeEntered(string email, string code)
            {
                if (busy) return;
                StartCoroutine(CheckCode(email, code));
            }

            IEnumerator CheckCode(string email, string code)
            {
                busy = true;
                loginCard.SetBusy(true, "Checking the code…");
                Task<AuthResult> t = AccountServices.Auth.VerifyResetCodeAsync(email, code);
                yield return ShellAnim.Await(t);
                loginCard.SetBusy(false, null);
                busy = false;

                if (t.Status != TaskStatus.RanToCompletion) { loginCard.RejectCode("Couldn't reach the server. Try again."); yield break; }
                if (!string.IsNullOrEmpty(t.Result.Error)) { loginCard.RejectCode(t.Result.Error); yield break; }

                loginCard.ShowNewPasswordStep(t.Result.Info);
            }

            void OnNewPassword(string password)
            {
                if (busy) return;
                StartCoroutine(SetPassword(password));
            }

            IEnumerator SetPassword(string password)
            {
                busy = true;
                loginCard.SetBusy(true, "Saving your new password…");
                Task<AuthResult> t = AccountServices.Auth.SetNewPasswordAsync(password);
                yield return ShellAnim.Await(t);

                if (t.Status != TaskStatus.RanToCompletion || !t.Result.Ok)
                {
                    loginCard.SetBusy(false, null);
                    loginCard.ShowError(t.Status == TaskStatus.RanToCompletion ? t.Result.Error : "Couldn't reach the server. Try again.");
                    busy = false;
                    yield break;
                }

                yield return RunSync(t.Result.Session, msg => loginCard.SetBusy(true, msg));
                result = t.Result.Session;
            }

            loginCard.SignInRequested += OnSignIn;
            loginCard.SignUpRequested += OnSignUp;
            loginCard.GuestRequested  += OnGuest;
            loginCard.ResetCodeRequested   += OnResetCode;
            loginCard.ResetCodeEntered     += OnCodeEntered;
            loginCard.NewPasswordRequested += OnNewPassword;
            SetTopBar(true);
            StartCoroutine(ShellAnim.Fade(topBarGroup, 1f, 0.35f));
            yield return loginCard.Show();

            while (result == null) yield return null;

            loginCard.SignInRequested -= OnSignIn;
            loginCard.SignUpRequested -= OnSignUp;
            loginCard.GuestRequested  -= OnGuest;
            loginCard.ResetCodeRequested   -= OnResetCode;
            loginCard.ResetCodeEntered     -= OnCodeEntered;
            loginCard.NewPasswordRequested -= OnNewPassword;
            StartCoroutine(ShellAnim.Fade(topBarGroup, 0f, 0.25f));
            yield return loginCard.Hide();
            SetTopBar(false);
            onReady(result);
        }

        // ── Layout helpers ──────────────────────────────────────────────────

        private void SetTopBar(bool on)
        {
            if (topBarGroup == null) return;
            topBarGroup.interactable = topBarGroup.blocksRaycasts = on;
            if (!on) topBarGroup.alpha = 0f;
        }

        private void ResetLayout()
        {
            SetTopBar(false);
            gameObject.SetActive(true);
            ShellAnim.SetVisible(group, true);
            logoGroup.alpha = 0f;
            logo.anchoredPosition = logoCenterPosition;
            logo.localScale = Vector3.one;
            ShellAnim.SetVisible(progressGroup, true);
            progressGroup.alpha = 0f;
            statusText.text = "";
            SetFill(0f);
            loginCard.HideInstant();
        }

        private IEnumerator SlideLogoDown()
        {
            Vector2 from = logo.anchoredPosition;
            float fromScale = logo.localScale.x;
            yield return ShellAnim.Tween(logoSlideSeconds, k =>
            {
                logo.anchoredPosition = Vector2.LerpUnclamped(from, logoBottomPosition, k);
                float s = Mathf.Lerp(fromScale, logoBottomScale, k);
                logo.localScale = new Vector3(s, s, 1f);
            }, ShellAnim.EaseInOut);
        }

        private void SetFill(float t)
        {
            if (progressFill == null) return;
            Vector2 max = progressFill.anchorMax;
            max.x = Mathf.Clamp01(t);
            progressFill.anchorMax = max;
        }
    }
}
