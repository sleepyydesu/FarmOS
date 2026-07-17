// Scripts/Settings/PendingWorldSettings.cs
// Bridge for the "New World" choices made in the MainMenu scene (seed, difficulty) to reach
// WorldGenerator once the GameWorld scene loads. Plain static fields are enough — they
// survive the scene load same as any other static state, no DontDestroyOnLoad GameObject
// needed since there's no MonoBehaviour here, just data.
//
// Set by MainMenuManager right before hosting; read by WorldGenerator.Start().
public static class PendingWorldSettings
{
    /// <summary>0 = let WorldGenerator pick a random seed (its existing behaviour).</summary>
    public static int Seed = 0;

    public static Difficulty Difficulty = Difficulty.Normal;

    // Set true whenever MainMenuManager populates the fields above from the New World panel,
    // so WorldGenerator can tell "a menu explicitly configured this" apart from "nobody set
    // anything, fall back to my own inspector defaults" (e.g. when testing GameWorld directly
    // in the Editor without going through the menu at all).
    public static bool HasPendingSettings = false;

    public static void Set(int seed, Difficulty difficulty)
    {
        Seed = seed;
        Difficulty = difficulty;
        HasPendingSettings = true;
    }

    /// <summary>Consume the pending settings — clears the flag so a second scene load
    /// (e.g. quitting to menu and starting again) doesn't accidentally reuse stale values.</summary>
    public static bool TryConsume(out int seed, out Difficulty difficulty)
    {
        seed = Seed;
        difficulty = Difficulty;
        bool had = HasPendingSettings;
        HasPendingSettings = false;
        return had;
    }
}
