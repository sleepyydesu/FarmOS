// Scripts/Online/SupabaseAuthService.cs
//
// IAuthService on the real backend. Sign in is email + password (Supabase auth
// is email-based; looking an email up from a username would need a server
// function, so it is not offered yet). The username shown in the shell is the
// account's profile username (public.profiles), which every account gets the
// moment it signs up.
//
// After every sign-in the game claims itself for the account (claim_game — free
// games are granted instantly, and it is a no-op when the account already owns
// it). Without that, create_world refuses to make a cloud world for a brand new
// account. A failed claim does not block playing: the worlds stay local and the
// sync reports why.
using System;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FarmOS.Shell;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace FarmOS.Online
{
    public sealed class SupabaseAuthService : IAuthService
    {
        private const string PrefUsername = "farmos.supabase.username";
        private const string PrefPendingName = "farmos.supabase.pendingUsername.";   // + email

        private static readonly Regex UsernameRule = new Regex("^[A-Za-z0-9_]{3,20}$");

        private readonly SupabaseClient client;

        public AuthSession Current { get; private set; }

        public SupabaseAuthService(SupabaseClient client) => this.client = client;

        // ── Remembered session ──────────────────────────────────────────────

        public async Task<AuthSession> RestoreSessionAsync()
        {
            try
            {
                if (!await client.RestoreSession()) { Current = null; return null; }
                Current = await FinishSignIn();
                return Current;
            }
            catch (SupabaseException e) when (e.IsNetwork)
            {
                // Offline with a remembered account: let them in to play locally.
                // Sync will fail politely and catch up next time they're online.
                var (userId, email) = client.RememberedAccount;
                if (string.IsNullOrEmpty(userId)) { Current = null; return null; }
                Current = new AuthSession
                {
                    UserId = userId, Email = email, IsOffline = true,
                    Username = PlayerPrefs.GetString(PrefUsername, NameFromEmail(email)),
                };
                return Current;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Auth] Couldn't restore the session: {e.Message}");
                Current = null;
                return null;
            }
        }

        // ── Sign in ─────────────────────────────────────────────────────────

        public async Task<AuthResult> SignInAsync(string email, string password)
        {
            email = email?.Trim() ?? "";
            if (!email.Contains("@")) return AuthResult.Fail("Sign in with your email address.");

            try
            {
                await client.SignInWithPassword(email, password);
                Current = await FinishSignIn();
                return AuthResult.Success(Current);
            }
            catch (SupabaseException e)
            {
                return AuthResult.Fail(Friendly(e));
            }
        }

        // ── Sign up ─────────────────────────────────────────────────────────

        public async Task<AuthResult> SignUpAsync(string email, string username, string password)
        {
            email = email?.Trim() ?? "";
            username = username?.Trim() ?? "";

            if (!email.Contains("@") || email.Length < 5) return AuthResult.Fail("Enter a valid email address.");
            if (!UsernameRule.IsMatch(username)) return AuthResult.Fail("Usernames are 3–20 letters, numbers or _.");
            if (string.IsNullOrEmpty(password) || password.Length < 6) return AuthResult.Fail("Use at least 6 characters for the password.");

            try
            {
                bool ready = await client.SignUp(email, password);
                if (!ready)
                {
                    // Email confirmation is on: no session until they click the
                    // link. Keep the username they chose for their first sign-in.
                    PlayerPrefs.SetString(PrefPendingName + email.ToLowerInvariant(), username);
                    PlayerPrefs.Save();
                    return AuthResult.Notice("Account created. Check your email to confirm it, then sign in.");
                }

                PlayerPrefs.SetString(PrefPendingName + email.ToLowerInvariant(), username);
                Current = await FinishSignIn();
                return AuthResult.Success(Current);
            }
            catch (SupabaseException e)
            {
                return AuthResult.Fail(Friendly(e));
            }
        }

        // ── Forgotten password ──────────────────────────────────────────────

        public int ResetCodeLength => Mathf.Clamp(client.Config.otpLength, 6, 8);

        public async Task<AuthResult> RequestPasswordResetAsync(string email)
        {
            email = email?.Trim() ?? "";
            if (!email.Contains("@")) return AuthResult.Fail("Enter your email first.");
            try
            {
                await client.RequestPasswordReset(email);
                string a = ResetCodeLength == 8 ? "an" : "a";
                return AuthResult.Notice($"We sent {a} {ResetCodeLength}-digit code to {email}.");
            }
            catch (SupabaseException e) { return AuthResult.Fail(Friendly(e)); }
        }

        public async Task<AuthResult> VerifyResetCodeAsync(string email, string code)
        {
            try
            {
                await client.VerifyPasswordResetCode(email?.Trim() ?? "", code?.Trim() ?? "");
                // Signed in, but not "done" until a new password is set: no Current yet.
                return AuthResult.Notice("Code accepted. Choose a new password.");
            }
            catch (SupabaseException e)
            {
                string c = e.Code ?? "";
                if (c == "otp_expired" || (e.Message ?? "").Contains("expired") || (e.Message ?? "").Contains("invalid"))
                    return AuthResult.Fail("That code is wrong or has expired. Check it, or send a new one.");
                return AuthResult.Fail(Friendly(e));
            }
        }

        public async Task<AuthResult> SetNewPasswordAsync(string newPassword)
        {
            if (string.IsNullOrEmpty(newPassword) || newPassword.Length < 6)
                return AuthResult.Fail("Use at least 6 characters for the password.");
            if (!client.SignedIn)
                return AuthResult.Fail("The reset code timed out. Send a new one.");
            try
            {
                await client.UpdatePassword(newPassword);
                Current = await FinishSignIn();
                return AuthResult.Success(Current);
            }
            catch (SupabaseException e)
            {
                if ((e.Code ?? "") == "same_password")
                    return AuthResult.Fail("That's your current password. Pick a different one.");
                return AuthResult.Fail(Friendly(e));
            }
        }

        // ── Guest / sign out ────────────────────────────────────────────────

        public AuthSession ContinueAsGuest()
        {
            Current = AuthSession.Guest();
            return Current;
        }

        public void SignOut()
        {
            Current = null;
            _ = client.SignOut();
        }

        // ── Helpers ─────────────────────────────────────────────────────────

        /// <summary>Profile username (applying a pending one), the free claim, and the session object.</summary>
        private async Task<AuthSession> FinishSignIn()
        {
            SupabaseSession s = client.Session;
            string username = null;

            string pendingKey = PrefPendingName + (s.Email ?? "").ToLowerInvariant();
            string pending = PlayerPrefs.GetString(pendingKey, "");
            if (!string.IsNullOrEmpty(pending))
            {
                try { await client.Rpc("set_username", new JObject { ["p_username"] = pending }); }
                catch (SupabaseException e) { Debug.LogWarning($"[Auth] Couldn't set username '{pending}': {e.Message}"); }
                PlayerPrefs.DeleteKey(pendingKey);
            }

            try
            {
                JArray rows = await client.Select("profiles", $"id=eq.{s.UserId}&select=username");
                if (rows.Count > 0) username = rows[0].Value<string>("username");
            }
            catch (SupabaseException e) { Debug.LogWarning($"[Auth] Couldn't read the profile: {e.Message}"); }

            try { await client.Rpc("claim_game", new JObject { ["p_game_id"] = client.Config.gameId }); }
            catch (SupabaseException e) { Debug.LogWarning($"[Auth] claim_game('{client.Config.gameId}') failed: {e.Message}"); }

            username ??= NameFromEmail(s.Email);
            PlayerPrefs.SetString(PrefUsername, username);
            PlayerPrefs.Save();

            return new AuthSession { Username = username, UserId = s.UserId, Email = s.Email };
        }

        private static string NameFromEmail(string email) =>
            string.IsNullOrEmpty(email) ? "player" : email.Split('@')[0];

        /// <summary>Server errors as something a player can act on.</summary>
        private static string Friendly(SupabaseException e)
        {
            if (e.IsNetwork) return "Couldn't reach the server. Try again or continue as guest.";

            string code = e.Code ?? "", msg = e.Message ?? "";
            if (code == "invalid_credentials" || msg.Contains("Invalid login credentials"))
                return "Wrong email or password.";
            if (code == "email_not_confirmed" || msg.Contains("Email not confirmed"))
                return "Confirm your email first — check your inbox for the link.";
            if (code == "user_already_exists" || msg.Contains("already registered"))
                return "There's already an account with that email. Sign in instead.";
            if (code == "weak_password" || msg.Contains("Password should"))
                return msg;
            if (code == "over_email_send_rate_limit" || code == "over_request_rate_limit" || e.Status == 429)
                return "Too many attempts. Wait a minute and try again.";
            if (code == "email_address_invalid" || msg.Contains("invalid") && msg.Contains("mail"))
                return "That email address isn't valid.";
            return msg.Length > 0 ? msg : "Something went wrong. Try again.";
        }
    }
}
