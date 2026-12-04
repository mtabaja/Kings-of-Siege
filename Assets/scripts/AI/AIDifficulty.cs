using System;
using System.Text;
using UnityEngine;

/// <summary>AI opponent skill level. Difficulty only changes how well the AI plays, never its cards or stats.</summary>
public enum AIDifficultyLevel { Easy = 0, Medium = 1, Hard = 2 }

/// <summary>
/// Tunable skill values for one difficulty level. The AI uses the same cards, card levels and
/// elixir as the player; these numbers only change its decisions.
/// </summary>
[Serializable]
public class AIDifficultyPreset
{
    [Tooltip("Seconds between AI decisions. Lower = faster reactions.")]
    public float decisionInterval = 1f;
    [Tooltip("Minimum seconds between two unit deployments.")]
    public float deployCooldown = 3f;
    [Tooltip("Chance (0-1) to deploy a random affordable unit instead of the best one.")]
    public float mistakeChance = 0.2f;
    [Tooltip("How strongly the AI counter-picks (spears vs cavalry, cavalry vs archers...). 0 = ignores your units.")]
    public float counterWeight = 1f;
    [Tooltip("Chance (0-1) to pick a random lane instead of the best one.")]
    public float randomLaneChance = 0.2f;
    [Tooltip("Elixir the AI saves before starting a push when it is not defending. 0 = spends at once.")]
    public float pushElixir = 4f;
    [Tooltip("During double elixir, the elixir saved before a push is multiplied by this (lower = more aggressive).")]
    public float doubleElixirPushFactor = 0.75f;
    [Tooltip("Seconds between two AI powerup casts.")]
    public float powerupCooldown = 4f;
    [Tooltip("Chance (0-1) to skip a good powerup opportunity.")]
    public float powerupSkipChance = 0.3f;
    [Tooltip("Minimum clustered player units before the AI uses an area spell.")]
    public int minUnitsForAreaSpell = 3;
    [Tooltip("AI card level = player's card level + a random offset between these two values (clamped 1-10).")]
    public int cardLevelOffsetMin = 0;
    public int cardLevelOffsetMax = 0;

    public AIDifficultyPreset Copy() => (AIDifficultyPreset)MemberwiseClone();
}

/// <summary>
/// Picks the AI difficulty for the next vs-AI match: a base level from trophies, adjusted by the
/// player's recent results, plus a random "stronger opponent" chance so bots feel like a mix of
/// weaker and stronger real players. All values are tunable here and can be overridden by live ops.
/// </summary>
public static class AIDifficultyDirector
{
    // ── Presets (defaults; live ops can override) ──
    public static readonly AIDifficultyPreset Easy = new AIDifficultyPreset
    {
        decisionInterval = 1.6f, deployCooldown = 4.5f, mistakeChance = 0.45f, counterWeight = 0.3f,
        randomLaneChance = 0.5f, pushElixir = 0f, doubleElixirPushFactor = 1f, powerupCooldown = 7f,
        powerupSkipChance = 0.6f, minUnitsForAreaSpell = 4, cardLevelOffsetMin = -1, cardLevelOffsetMax = 0
    };
    public static readonly AIDifficultyPreset Medium = new AIDifficultyPreset
    {
        decisionInterval = 1.0f, deployCooldown = 3.0f, mistakeChance = 0.2f, counterWeight = 1f,
        randomLaneChance = 0.2f, pushElixir = 4f, doubleElixirPushFactor = 0.75f, powerupCooldown = 4.5f,
        powerupSkipChance = 0.3f, minUnitsForAreaSpell = 3, cardLevelOffsetMin = 0, cardLevelOffsetMax = 0
    };
    public static readonly AIDifficultyPreset Hard = new AIDifficultyPreset
    {
        decisionInterval = 0.5f, deployCooldown = 2.0f, mistakeChance = 0.05f, counterWeight = 1.6f,
        randomLaneChance = 0.05f, pushElixir = 6f, doubleElixirPushFactor = 0.5f, powerupCooldown = 3f,
        powerupSkipChance = 0.05f, minUnitsForAreaSpell = 2, cardLevelOffsetMin = 0, cardLevelOffsetMax = 1
    };

    // ── Selection rules ──
    /// <summary>Trophies at or above this start at Medium.</summary>
    public static int MediumTrophies = 300;
    /// <summary>Trophies at or above this start at Hard.</summary>
    public static int HardTrophies = 1200;
    /// <summary>This many losses in a row makes the next match one level easier.</summary>
    public static int LossStreakToEase = 2;
    /// <summary>This many wins in a row makes the next match one level harder.</summary>
    public static int WinStreakToRaise = 3;
    /// <summary>Random chance (0-1) that a match is one level harder ("about 1 in every 2-3 matches").</summary>
    public static float HarderMatchChance = 0.4f;
    /// <summary>Easy/Medium/Hard can only be raised by the random chance when not on a loss streak.</summary>
    public static bool NoRandomRaiseOnLossStreak = true;

    // ── Saved state ──
    private const string WinStreakKey = "ai_win_streak";
    private const string LossStreakKey = "ai_loss_streak";
    /// <summary>PlayerPrefs key for a dev override: -1 = automatic, 0 = Easy, 1 = Medium, 2 = Hard.</summary>
    public const string OverrideKey = "ai_difficulty_override";

    public static AIDifficultyLevel LastLevel { get; private set; } = AIDifficultyLevel.Medium;
    public static string LastReason { get; private set; } = "";

    public static int WinStreak => PlayerPrefs.GetInt(WinStreakKey, 0);
    public static int LossStreak => PlayerPrefs.GetInt(LossStreakKey, 0);

    public static AIDifficultyPreset GetPreset(AIDifficultyLevel level)
    {
        ApplyLiveOpsOverrides();
        switch (level)
        {
            case AIDifficultyLevel.Easy: return Easy.Copy();
            case AIDifficultyLevel.Hard: return Hard.Copy();
            default: return Medium.Copy();
        }
    }

    /// <summary>Chooses the difficulty for the match about to start and logs why.</summary>
    public static AIDifficultyLevel ChooseForNextMatch(int trophies)
    {
        ApplyLiveOpsOverrides();
        var why = new StringBuilder();

        int forced = PlayerPrefs.GetInt(OverrideKey, -1);
        if (forced >= 0 && forced <= 2)
        {
            LastLevel = (AIDifficultyLevel)forced;
            LastReason = "dev override";
            Debug.Log($"<color=#FFCC00>[AI Difficulty] {LastLevel} ({LastReason})</color>");
            return LastLevel;
        }

        int level = trophies >= HardTrophies ? 2 : trophies >= MediumTrophies ? 1 : 0;
        why.Append($"{trophies} trophies -> {(AIDifficultyLevel)level}");

        int losses = LossStreak, wins = WinStreak;
        if (losses >= LossStreakToEase) { level--; why.Append($"; {losses} losses in a row -> easier"); }
        else if (wins >= WinStreakToRaise) { level++; why.Append($"; {wins} wins in a row -> harder"); }

        bool onLossStreak = losses >= LossStreakToEase;
        if (!(onLossStreak && NoRandomRaiseOnLossStreak) && UnityEngine.Random.value < HarderMatchChance)
        {
            level++;
            why.Append($"; random stronger opponent ({Mathf.RoundToInt(HarderMatchChance * 100f)}% chance) -> harder");
        }

        LastLevel = (AIDifficultyLevel)Mathf.Clamp(level, 0, 2);
        LastReason = why.ToString();
        Debug.Log($"<color=#FFCC00>[AI Difficulty] {LastLevel} ({LastReason})</color>");
        return LastLevel;
    }

    /// <summary>Records a finished vs-AI match for the streak rules.</summary>
    public static void RecordResult(bool playerWon, bool draw)
    {
        if (draw) return;
        if (playerWon)
        {
            PlayerPrefs.SetInt(WinStreakKey, WinStreak + 1);
            PlayerPrefs.SetInt(LossStreakKey, 0);
        }
        else
        {
            PlayerPrefs.SetInt(LossStreakKey, LossStreak + 1);
            PlayerPrefs.SetInt(WinStreakKey, 0);
        }
        PlayerPrefs.Save();
    }

    public static void ResetStreaks()
    {
        PlayerPrefs.DeleteKey(WinStreakKey);
        PlayerPrefs.DeleteKey(LossStreakKey);
    }

    /// <summary>
    /// Optional hook that copies remote (live ops) tuning over the defaults before each use.
    /// Registered by AIDifficultyLiveOps when the live ops system is in the project.
    /// </summary>
    public static Action OverridesProvider;

    private static void ApplyLiveOpsOverrides() => OverridesProvider?.Invoke();

    /// <summary>Copies a remote preset over a default one (used by the live ops hook).</summary>
    public static void CopyPreset(AIDifficultyPreset src, AIDifficultyPreset dst) => CopyIfSet(src, dst);

    private static void CopyIfSet(AIDifficultyPreset src, AIDifficultyPreset dst)
    {
        if (src == null || src.decisionInterval <= 0f) return;
        JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(src), dst);
    }
}
