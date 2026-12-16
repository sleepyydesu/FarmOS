// Scripts/Online/SupabaseConfig.cs
//
// Where the game finds its Supabase project: Resources/SupabaseConfig.asset.
// Same project as the launcher had (accounts, the `worlds` table, the private
// `saves` bucket), so an account made in either works in both.
//
// Only the PUBLIC anon key belongs here. It is designed to ship inside clients:
// everything it can reach is guarded by row-level security in the database.
// Never put the service-role key, R2 keys or any other secret in this asset.
//
// No asset (or an empty one) = the game runs fully offline with the dev
// stand-ins in AccountServices, exactly as before.
using UnityEngine;

namespace FarmOS.Online
{
    [CreateAssetMenu(menuName = "FarmOS/Supabase Config", fileName = "SupabaseConfig")]
    public sealed class SupabaseConfig : ScriptableObject
    {
        [Tooltip("Project URL, e.g. https://abcd1234.supabase.co")]
        public string url = "";

        [Tooltip("The project's PUBLIC anon key. Never the service-role key.")]
        [TextArea(2, 6)] public string anonKey = "";

        [Tooltip("Row id of this game in public.games.")]
        public string gameId = "farmos";

        [Tooltip("Private storage bucket worlds are uploaded to.")]
        public string savesBucket = "saves";

        [Tooltip("Digits in the emailed password-reset code. Must match Authentication → Providers → Email → " +
                 "\"Email OTP Length\" in the Supabase dashboard. The login card has boxes for up to 8.")]
        [Range(6, 8)] public int otpLength = 8;

        public bool IsValid => !string.IsNullOrWhiteSpace(url) && !string.IsNullOrWhiteSpace(anonKey);

        public string BaseUrl => url.Trim().TrimEnd('/');

        private static SupabaseConfig cached;
        private static bool looked;

        /// <summary>The config in Resources, or null when there isn't a usable one.</summary>
        public static SupabaseConfig Load()
        {
            if (!looked)
            {
                cached = Resources.Load<SupabaseConfig>("SupabaseConfig");
                looked = true;
            }
            return cached != null && cached.IsValid ? cached : null;
        }
    }
}
