// Scripts/UI/Shell/AccountServices.cs
// The seam between the OS shell (boot screen, login card, desktop) and whatever
// actually handles accounts and cloud saves.
//
// The shell only ever talks to IAuthService and IWorldSyncService. Today both are
// OFFLINE stand-ins so the UI can be built and tested without a backend; the
// Supabase versions (feature/in-game-accounts) replace the two assignments in
// AccountServices and nothing in the UI changes.
using System;
using System.Threading.Tasks;
using UnityEngine;

namespace FarmOS.Shell
{
    public sealed class AuthSession
    {
        public string Username;
        public bool   IsGuest;

        public static AuthSession Guest() => new AuthSession { Username = "Guest", IsGuest = true };
    }

    public readonly struct AuthResult
    {
        public readonly bool        Ok;
        public readonly string      Error;
        public readonly AuthSession Session;

        private AuthResult(bool ok, string error, AuthSession session)
        { Ok = ok; Error = error; Session = session; }

        public static AuthResult Success(AuthSession s) => new AuthResult(true, null, s);
        public static AuthResult Fail(string error)     => new AuthResult(false, error, null);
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

        Task<AuthResult> SignInAsync(string username, string password);

        AuthSession ContinueAsGuest();

        void SignOut();
    }

    public interface IWorldSyncService
    {
        /// <summary>
        /// Brings local worlds and the account's cloud worlds in line.
        /// <paramref name="progress"/> gets (0..1, short status line) and is
        /// called on the main thread.
        /// </summary>
        Task<SyncResult> SyncAllAsync(AuthSession session, Action<float, string> progress);
    }

    public static class AccountServices
    {
        public static IAuthService      Auth = new OfflineAuthService();
        public static IWorldSyncService Sync = new OfflineSyncService();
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
    }
}
