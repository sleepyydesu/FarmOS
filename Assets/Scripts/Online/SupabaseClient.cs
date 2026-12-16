// Scripts/Online/SupabaseClient.cs
//
// A small Supabase client on UnityWebRequest — no SDK, no extra packages. It
// covers exactly what the game needs:
//
//   auth     sign in (email + password), sign up, refresh, sign out
//   rest     select from a table, call an RPC (PostgREST)
//   storage  upload / download a file in a private bucket
//
// Every call is a Task that completes on the main thread (UnityWebRequest only
// works there, and awaiting from the main thread resumes on it), so callers can
// touch Unity objects straight after an await.
//
// The session's refresh token is remembered in PlayerPrefs so the next launch
// signs straight back in. That is the same thing the launcher (and any browser
// using supabase-js) does with localStorage: the token only works for this
// project, can be revoked by signing out, and the password is never stored.
using System;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace FarmOS.Online
{
    public sealed class SupabaseSession
    {
        public string AccessToken;
        public string RefreshToken;
        public string UserId;
        public string Email;
        /// <summary>Unix seconds when the access token expires.</summary>
        public long ExpiresAt;
    }

    /// <summary>A request the server answered with an error (or that never reached it).</summary>
    public sealed class SupabaseException : Exception
    {
        /// <summary>HTTP status; 0 when the server was never reached.</summary>
        public readonly long Status;
        /// <summary>The server's error code (error_code / code), if it sent one.</summary>
        public readonly string Code;

        public bool IsNetwork => Status == 0;

        public SupabaseException(long status, string code, string message) : base(message)
        {
            Status = status;
            Code = code ?? "";
        }
    }

    public sealed class SupabaseClient
    {
        private const string PrefRefresh = "farmos.supabase.refresh";
        private const string PrefUser    = "farmos.supabase.user";
        private const string PrefEmail   = "farmos.supabase.email";
        private const int    TimeoutSeconds = 20;

        private static SupabaseClient instance;

        /// <summary>The client for the configured project, or null when there is no config.</summary>
        public static SupabaseClient Instance
        {
            get
            {
                if (instance != null) return instance;
                SupabaseConfig cfg = SupabaseConfig.Load();
                if (cfg == null) return null;
                instance = new SupabaseClient(cfg);
                return instance;
            }
        }

        public readonly SupabaseConfig Config;
        public SupabaseSession Session { get; private set; }
        public bool SignedIn => Session != null;

        private SupabaseClient(SupabaseConfig config) => Config = config;

        // ══════════════════════════════════════════════════════════════════
        //  Auth
        // ══════════════════════════════════════════════════════════════════

        public async Task SignInWithPassword(string email, string password)
        {
            var body = new JObject { ["email"] = email, ["password"] = password };
            JToken r = await Send("POST", "/auth/v1/token?grant_type=password", body, useSession: false);
            AdoptSession(r);
        }

        /// <summary>
        /// Creates the account. True when it is ready to use; false when the
        /// project wants the email confirmed first (no session yet).
        /// </summary>
        public async Task<bool> SignUp(string email, string password)
        {
            var body = new JObject { ["email"] = email, ["password"] = password };
            JToken r = await Send("POST", "/auth/v1/signup", body, useSession: false);
            if (r?["access_token"] == null) return false;
            AdoptSession(r);
            return true;
        }

        /// <summary>
        /// Signs back in with the remembered refresh token. Returns false when
        /// there is none, or when the server rejected it (it is then forgotten).
        /// Throws a network SupabaseException when the server can't be reached,
        /// so the caller can tell "signed out" from "offline".
        /// </summary>
        public async Task<bool> RestoreSession()
        {
            string token = PlayerPrefs.GetString(PrefRefresh, "");
            if (string.IsNullOrEmpty(token)) return false;
            try
            {
                await Refresh(token);
                return true;
            }
            catch (SupabaseException e) when (!e.IsNetwork)
            {
                Debug.LogWarning($"[Supabase] Saved session was rejected ({e.Message}) — signing out.");
                Forget();
                return false;
            }
        }

        /// <summary>The account that was last signed in on this PC, even while offline.</summary>
        public (string userId, string email) RememberedAccount =>
            (PlayerPrefs.GetString(PrefUser, ""), PlayerPrefs.GetString(PrefEmail, ""));

        public async Task SignOut()
        {
            SupabaseSession s = Session;
            Forget();
            if (s == null) return;
            try { await Send("POST", "/auth/v1/logout", null, bearerOverride: s.AccessToken); }
            catch (Exception e) { Debug.Log($"[Supabase] Sign-out request failed ({e.Message}); local session cleared anyway."); }
        }

        // ── Forgotten password: email a code, check it, set a new password ──

        /// <summary>
        /// Emails a password-reset code. The project's "Reset password" email
        /// template must show {{ .Token }} for there to be a code in it.
        /// Succeeds silently for unknown emails (no account enumeration).
        /// </summary>
        public Task RequestPasswordReset(string email) =>
            Send("POST", "/auth/v1/recover", new JObject { ["email"] = email }, useSession: false);

        /// <summary>Checks the emailed code; a right code signs the account in for the password change.</summary>
        public async Task VerifyPasswordResetCode(string email, string code)
        {
            var body = new JObject { ["type"] = "recovery", ["email"] = email, ["token"] = code };
            JToken r = await Send("POST", "/auth/v1/verify", body, useSession: false);
            AdoptSession(r);
        }

        /// <summary>Sets a new password for the signed-in account.</summary>
        public async Task UpdatePassword(string newPassword)
        {
            await EnsureFresh();
            await Send("PUT", "/auth/v1/user", new JObject { ["password"] = newPassword });
        }

        private async Task Refresh(string refreshToken)
        {
            var body = new JObject { ["refresh_token"] = refreshToken };
            JToken r = await Send("POST", "/auth/v1/token?grant_type=refresh_token", body, useSession: false);
            AdoptSession(r);
        }

        /// <summary>Refreshes the access token when it is about to run out.</summary>
        private async Task EnsureFresh()
        {
            if (Session == null) return;
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (Session.ExpiresAt - now > 60) return;
            await Refresh(Session.RefreshToken);
        }

        private void AdoptSession(JToken r)
        {
            if (r == null || r["access_token"] == null)
                throw new SupabaseException(500, "no_session", "The server didn't return a session.");

            long expiresAt = r.Value<long?>("expires_at")
                ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds() + (r.Value<long?>("expires_in") ?? 3600);

            Session = new SupabaseSession
            {
                AccessToken  = r.Value<string>("access_token"),
                RefreshToken = r.Value<string>("refresh_token"),
                UserId       = r["user"]?.Value<string>("id"),
                Email        = r["user"]?.Value<string>("email"),
                ExpiresAt    = expiresAt,
            };

            PlayerPrefs.SetString(PrefRefresh, Session.RefreshToken ?? "");
            PlayerPrefs.SetString(PrefUser, Session.UserId ?? "");
            PlayerPrefs.SetString(PrefEmail, Session.Email ?? "");
            PlayerPrefs.Save();
        }

        private void Forget()
        {
            Session = null;
            PlayerPrefs.DeleteKey(PrefRefresh);
            PlayerPrefs.Save();
        }

        // ══════════════════════════════════════════════════════════════════
        //  REST (PostgREST)
        // ══════════════════════════════════════════════════════════════════

        /// <summary>GET /rest/v1/{table}?{query} — returns the JSON array.</summary>
        public async Task<JArray> Select(string table, string query)
        {
            await EnsureFresh();
            JToken r = await Send("GET", $"/rest/v1/{table}?{query}", null);
            return r as JArray ?? new JArray();
        }

        /// <summary>POST /rest/v1/rpc/{function} with named arguments.</summary>
        public async Task<JToken> Rpc(string function, JObject args)
        {
            await EnsureFresh();
            return await Send("POST", $"/rest/v1/rpc/{function}", args ?? new JObject());
        }

        // ══════════════════════════════════════════════════════════════════
        //  Storage
        // ══════════════════════════════════════════════════════════════════

        public async Task Upload(string bucket, string path, byte[] bytes)
        {
            await EnsureFresh();
            using var req = new UnityWebRequest(Url($"/storage/v1/object/{bucket}/{path}"), "POST");
            req.uploadHandler = new UploadHandlerRaw(bytes) { contentType = "application/octet-stream" };
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/octet-stream");
            req.SetRequestHeader("x-upsert", "false");   // objects are immutable; a path is never reused
            await Run(req, useSession: true);
        }

        public async Task<byte[]> Download(string bucket, string path)
        {
            await EnsureFresh();
            using var req = UnityWebRequest.Get(Url($"/storage/v1/object/authenticated/{bucket}/{path}"));
            await Run(req, useSession: true);
            return req.downloadHandler.data;
        }

        // ══════════════════════════════════════════════════════════════════
        //  Diagnostics
        // ══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Read-only health check, as plain text: can the server be reached, is
        /// this game listed and free (so new accounts can claim it), and — when
        /// signed in — does the account own it and how many cloud worlds it has.
        /// </summary>
        public async Task<string> Diagnose()
        {
            var sb = new StringBuilder();
            sb.AppendLine($"project: {Config.BaseUrl}  game: {Config.gameId}");
            try
            {
                JArray g = await Select("games", $"id=eq.{Config.gameId}&select=id,price_cents,is_listed");
                sb.AppendLine(g.Count == 0 ? "game row: NOT FOUND (or not readable)" : $"game row: {g[0].ToString(Newtonsoft.Json.Formatting.None)}");
            }
            catch (SupabaseException e) { sb.AppendLine($"game row: error {e.Status} {e.Code} {e.Message}"); }

            if (Session == null) { sb.AppendLine("signed in: no"); return sb.ToString(); }
            sb.AppendLine($"signed in: {Session.Email} ({Session.UserId})");
            try
            {
                JArray e = await Select("entitlements", $"game_id=eq.{Config.gameId}&select=source");
                sb.AppendLine(e.Count > 0 ? $"owns game: yes ({e[0].Value<string>("source")})" : "owns game: NO — create_world will refuse");
                JArray w = await Select("worlds", $"game_id=eq.{Config.gameId}&deleted_at=is.null&select=name,revision");
                sb.AppendLine($"cloud worlds: {w.Count}");
                foreach (JToken row in w) sb.AppendLine($"  - {row.Value<string>("name")} (rev {row.Value<int>("revision")})");
            }
            catch (SupabaseException ex) { sb.AppendLine($"account check: error {ex.Status} {ex.Message}"); }
            return sb.ToString();
        }

        // ══════════════════════════════════════════════════════════════════
        //  Plumbing
        // ══════════════════════════════════════════════════════════════════

        private string Url(string path) => Config.BaseUrl + path;

        private async Task<JToken> Send(string method, string path, JObject body,
                                        bool useSession = true, string bearerOverride = null)
        {
            using var req = new UnityWebRequest(Url(path), method);
            if (body != null)
            {
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body.ToString(Newtonsoft.Json.Formatting.None)));
                req.SetRequestHeader("Content-Type", "application/json");
            }
            req.downloadHandler = new DownloadHandlerBuffer();
            await Run(req, useSession, bearerOverride);

            string text = req.downloadHandler.text;
            if (string.IsNullOrWhiteSpace(text)) return null;
            try { return JToken.Parse(text); }
            catch { return new JValue(text); }
        }

        private async Task Run(UnityWebRequest req, bool useSession, string bearerOverride = null)
        {
            req.timeout = TimeoutSeconds;
            req.SetRequestHeader("apikey", Config.anonKey);
            string bearer = bearerOverride ?? (useSession && Session != null ? Session.AccessToken : Config.anonKey);
            req.SetRequestHeader("Authorization", "Bearer " + bearer);

            var done = new TaskCompletionSource<bool>();
            req.SendWebRequest().completed += _ => done.TrySetResult(true);
            await done.Task;

            if (req.result == UnityWebRequest.Result.ConnectionError)
            {
                Debug.LogWarning($"[Supabase] {req.method} {req.url} — connection error: {req.error}");
                throw new SupabaseException(0, "network", $"Couldn't reach the server ({req.error}).");
            }

            if (req.result != UnityWebRequest.Result.Success)
                throw Describe(req);
        }

        /// <summary>Turns any of the three Supabase error shapes into one exception.</summary>
        private static SupabaseException Describe(UnityWebRequest req)
        {
            string text = req.downloadHandler?.text ?? "";
            string code = null, message = null;
            try
            {
                JObject o = JObject.Parse(text);
                code = o.Value<string>("error_code") ?? o.Value<string>("code") ?? o.Value<string>("error");
                message = o.Value<string>("msg") ?? o.Value<string>("message")
                       ?? o.Value<string>("error_description") ?? o.Value<string>("error");
            }
            catch { /* not JSON */ }

            if (string.IsNullOrEmpty(message)) message = string.IsNullOrEmpty(text) ? req.error : text;
            return new SupabaseException(req.responseCode, code, message);
        }
    }
}
