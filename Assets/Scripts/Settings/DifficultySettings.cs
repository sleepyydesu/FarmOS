// Scripts/Settings/DifficultySettings.cs
// Difficulty is a pure stub for now — nothing in the codebase reads it yet (no hunger,
// damage scaling, or resource-drain systems exist to plug it into). It's exposed on the
// New World panel and persisted per-save so those systems have somewhere to read from
// once they're built, without needing another menu/save-format change later.
using UnityEngine;

public enum Difficulty
{
    Easy = 0,
    Normal = 1,
    Hard = 2,
}

public static class DifficultySettings
{
    const string LastUsedKey = "Settings.LastDifficulty";

    // Remembers the last difficulty picked on the New World panel, purely as a UI
    // convenience (pre-selects it next time) — the value that actually matters for a
    // given world is whatever gets saved into that world's save file later.
    public static Difficulty LastUsed
    {
        get => (Difficulty)PlayerPrefs.GetInt(LastUsedKey, (int)Difficulty.Normal);
        set { PlayerPrefs.SetInt(LastUsedKey, (int)value); PlayerPrefs.Save(); }
    }
}
