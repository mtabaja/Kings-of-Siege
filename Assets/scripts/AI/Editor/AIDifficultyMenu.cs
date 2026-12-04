using UnityEditor;
using UnityEngine;

/// <summary>Dev menu: force the AI difficulty for testing, or go back to automatic.</summary>
public static class AIDifficultyMenu
{
    private const string Root = "Kings of Siege/AI Difficulty/";

    [MenuItem(Root + "Automatic (trophies + results)")] private static void Auto() => Set(-1);
    [MenuItem(Root + "Force Easy")] private static void ForceEasy() => Set(0);
    [MenuItem(Root + "Force Medium")] private static void ForceMedium() => Set(1);
    [MenuItem(Root + "Force Hard")] private static void ForceHard() => Set(2);

    [MenuItem(Root + "Reset Win-Loss Streaks")]
    private static void ResetStreaks()
    {
        AIDifficultyDirector.ResetStreaks();
        Debug.Log("[AI Difficulty] Streaks reset.");
    }

    [MenuItem(Root + "Show Current Choice")]
    private static void Show()
    {
        int o = PlayerPrefs.GetInt(AIDifficultyDirector.OverrideKey, -1);
        Debug.Log($"[AI Difficulty] Mode: {(o < 0 ? "Automatic" : "Forced " + (AIDifficultyLevel)o)}. " +
                  $"Last match: {AIDifficultyDirector.LastLevel} ({AIDifficultyDirector.LastReason}). " +
                  $"Win streak {AIDifficultyDirector.WinStreak}, loss streak {AIDifficultyDirector.LossStreak}.");
    }

    private static void Set(int value)
    {
        PlayerPrefs.SetInt(AIDifficultyDirector.OverrideKey, value);
        PlayerPrefs.Save();
        Debug.Log("[AI Difficulty] " + (value < 0 ? "Automatic" : "Forced " + (AIDifficultyLevel)value));
    }
}
