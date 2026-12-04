using UnityEngine;

/// <summary>Lets the live ops "ai" block (LiveOpsData.ai) tune AI difficulty remotely.</summary>
public static class AIDifficultyLiveOps
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Register() => AIDifficultyDirector.OverridesProvider = Apply;

    private static void Apply()
    {
        var ai = Siege.LiveOps.LiveOps.Data != null ? Siege.LiveOps.LiveOps.Data.ai : null;
        if (ai == null || !ai.enabled) return;
        if (ai.mediumTrophies > 0) AIDifficultyDirector.MediumTrophies = ai.mediumTrophies;
        if (ai.hardTrophies > 0) AIDifficultyDirector.HardTrophies = ai.hardTrophies;
        if (ai.lossStreakToEase > 0) AIDifficultyDirector.LossStreakToEase = ai.lossStreakToEase;
        if (ai.winStreakToRaise > 0) AIDifficultyDirector.WinStreakToRaise = ai.winStreakToRaise;
        if (ai.harderMatchChance >= 0f) AIDifficultyDirector.HarderMatchChance = Mathf.Clamp01(ai.harderMatchChance);
        if (ai.overrideEasy) AIDifficultyDirector.CopyPreset(ai.easy, AIDifficultyDirector.Easy);
        if (ai.overrideMedium) AIDifficultyDirector.CopyPreset(ai.medium, AIDifficultyDirector.Medium);
        if (ai.overrideHard) AIDifficultyDirector.CopyPreset(ai.hard, AIDifficultyDirector.Hard);
    }
}
