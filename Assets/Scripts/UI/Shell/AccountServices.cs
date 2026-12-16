// Scripts/UI/Shell/AccountServices.cs
// The seam between the OS shell (boot screen, login card, desktop) and whatever
// actually handles accounts and cloud saves.
//
// The shell only ever talks to IAuthService and IWorldSyncService. With a
// Resources/SupabaseConfig asset they are the real thing (FarmOS.Online:
// accounts + cloud saves on the launcher's Supabase project); without one they
// fall back to the OFFLINE stand-ins below, so the UI still works with no
// backend at all.
using System;
using System.Threading.Tasks;
using UnityEngine;

namespace FarmOS.Shell
{
    public sealed class AuthSession
    {
        public string Username;
        public bool   IsGuest;

        /// <summary>Account id and email (null for guests and the offline stand-in).</summary>
        public string UserId;
        public string Email;

        /// <summary>A remembered account restored while the server was unreachable: play locally, no sync.</summary>
        public bool   IsOffline;

        public static AuthSession Guest() => new AuthSession { Username = "Guest", IsGuest = true };
    }

    public readonly struct AuthResult
    {
        public readonly bool        Ok;
        public readonly string      Error;
        public readonly AuthSession Session;
        /// <summary>Not an error, not signed in either: "check your email to confirm".</summary>
        public readonly string      Info;

        private AuthResult(bool ok, string error, AuthSession session, string info = null)
        { Ok = ok; Error = error; Session = session; Info = info; }

        public static AuthResult Success(AuthSession s) => new AuthResult(true, null, s);
        public static AuthResult Fail(string error)     => new AuthResult(false, error, null);
        public static AuthResult Notice(string info)    => new AuthResult(false, null, null, info);
    }

    public readonly struct SyncResult
    {
        public readonly bool   Ok;
        public readonly int    Pushed, Pulled, Conflicts;
        public readonly string Error;

        public SyncResult(bool ok, int pushed, int pulled, int conflicts, string error = null)
        { Ok = ok; Pushed = pushed; Pulled = pulled; Conflicts = conflicts; Error = error; }
    }

    public interface IAuthService
    {
        /// <summary>The signed-in session, a guest session, or null before login.</summary>
        AuthSession Current { get; }

        /// <summary>Restores a remembered session (refresh token). Null when there is none.</summary>
        Task<AuthSession> RestoreSessionAsync();

        /// <summary>Signs in. With Supabase the first argument is the account's email.</summary>
        Task<AuthResult> SignInAsync(string username, string password);

        /// <summary>Creates an account and signs in (or returns a Notice when the email must be confirmed first).</summary>
        Task<AuthResult> SignUpAsync(string email, string username, string password);

        AuthSession ContinueAsGuest();

        void SignOut();

        // ── Forgotten password: emailed code → new password ─────────────────

        /// <summary>How many digits the emailed reset code has.</summary>
        int ResetCodeLength { get; }

        /// <summary>Emails a reset code. Returns a Notice on success.</summary>
        Task<AuthResult> RequestPasswordResetAsync(string email);

        /// <summary>Checks the code. Returns a Notice on success (not signed in until the new password is set).</summary>
        Task<AuthResult> VerifyResetCodeAsync(string email, string code);

        /// <summary>Sets the new password after a good code, and signs in.</summary>
        Task<AuthResult> SetNewPasswordAsync(string newPassword);
    }

    public interface IWorldSyncService
    {
        /// <summary>
        /// Brings local worlds and the account's cloud worlds in line.
        /// <paramref name="progress"/> gets (0..1, short status line) and is
        /// called on the main thread.
        /// </summary>
        Task<SyncResult> SyncAllAsync(AuthSession session, Action<float, string> progress);

        /// <summary>
        /// One world. Before it is opened (allowPull = true) the cloud copy wins
        /// if it is newer; after a save (allowPull = false) it is only uploaded.
        /// </summary>
        Task<SyncResult> SyncWorldAsync(AuthSession session, string slotId, bool allowPull);

        /// <summary>Called after every successful save; uploads in the background.</summary>
        void WorldSaved(string slotId);
    }

    public static class AccountServices
    {
        public static IAuthService      Auth;
        public static IWorldSyncService Sync;

        /// <summary>True when the real backend is in use (a SupabaseConfig asset exists).</summary>
        public static bool IsOnline { get; private set; }

        static AccountServices()
        {
            var client = FarmOS.Online.SupabaseClient.Instance;
            if (client != null)
            {
                Auth = new FarmOS.Online.SupabaseAuthService(client);
                Sync = new FarmOS.Online.SupabaseWorldSync(client);
                IsOnline = true;
            }
            else
            {
                Auth = new OfflineAuthService();
                Sync = new OfflineSyncService();
            }
        }
    }

    // ══════════════════════════════════════════════════════════════════════
    //  Offline stand-ins — DEVELOPMENT ONLY
    // ══════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Accepts any username with a password of 4+ characters and remembers the
    /// username so the next launch skips the login card, the way a real refresh
    /// token would. No password is stored anywhere.
    /// Guest sessions are deliberately not remembered: the login card comes back
    /// next launch, which keeps "Sign in to back up your worlds" in front of
    /// guests without nagging them in-game.
    /// </summary>
    public sealed class OfflineAuthService : IAuthService
    {
        private const string PrefKey = "farmos.dev.session.username";

        public AuthSession Current { get; private set; }

        public async Task<AuthSession> RestoreSessionAsync()
        {
            await Task.Delay(250);
            string user = PlayerPrefs.GetString(PrefKey, "");
            Current = string.IsNullOrEmpty(user) ? null : new AuthSession { Username = user };
            return Current;
        }

        public async Task<AuthResult> SignInAsync(string username, string password)
        {
            username = username?.Trim() ?? "";
            await Task.Delay(600);

            if (username.Length == 0)
                return AuthResult.Fail("Enter your username.");
            if (string.IsNullOrEmpty(password) || password.Length < 4)
                return AuthResult.Fail("Wrong username or password.");

            PlayerPrefs.SetString(PrefKey, username);
            PlayerPrefs.Save();
            Current = new AuthSession { Username = username };
            return AuthResult.Success(Current);
        }

        public Task<AuthResult> SignUpAsync(string email, string username, string password) =>
            SignInAsync(username, password);

        // Dev stand-in: any email gets "sent" a code; the code is 12345678.
        public int ResetCodeLength => 8;
        private string resetEmail;

        public async Task<AuthResult> RequestPasswordResetAsync(string email)
        {
            await Task.Delay(400);
            resetEmail = email;
            return AuthResult.Notice($"(offline) Your code is 12345678.");
        }

        public async Task<AuthResult> VerifyResetCodeAsync(string email, string code)
        {
            await Task.Delay(300);
            return code == "12345678" ? AuthResult.Notice("Code accepted. Choose a new password.")
                                      : AuthResult.Fail("That code is wrong or has expired.");
        }

        public Task<AuthResult> SetNewPasswordAsync(string newPassword) =>
            SignInAsync(resetEmail?.Split('@')[0] ?? "player", newPassword);

        public AuthSession ContinueAsGuest()
        {
            Current = AuthSession.Guest();
            return Current;
        }

        public void SignOut()
        {
            PlayerPrefs.DeleteKey(PrefKey);
            PlayerPrefs.Save();
            Current = null;
        }
    }

    /// <summary>Pretends to sync so the boot bar and login card have something to show.</summary>
    public sealed class OfflineSyncService : IWorldSyncService
    {
        public async Task<SyncResult> SyncAllAsync(AuthSession session, Action<float, string> progress)
        {
            if (session == null || session.IsGuest)
                return new SyncResult(true, 0, 0, 0);

            int local = SaveSlots.List().Count;
            progress?.Invoke(0.2f, "Contacting cloud…");
            await Task.Delay(300);
            progress?.Invoke(0.6f, local == 1 ? "Checking 1 world…" : $"Checking {local} worlds…");
            await Task.Delay(300);
            progress?.Invoke(1f, "Worlds up to date");
            return new SyncResult(true, 0, 0, 0);
        }

        public Task<SyncResult> SyncWorldAsync(AuthSession session, string slotId, bool allowPull) =>
            Task.FromResult(new SyncResult(true, 0, 0, 0));

        public void WorldSaved(string slotId) { }
    }
}
