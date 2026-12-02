using System;
using System.Globalization;
using Siege.Profile;
using Siege.Shop;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Siege.Auth
{
    /// <summary>
    /// Guest-first onboarding rules (all values are PlayerPrefs, so they travel with the cloud save):
    ///  - after the tutorial: "Name Your King" once;
    ///  - after 3 multiplayer battles: optional account-linking popup (+25 gems, once);
    ///  - "Maybe Later": ask again after 5 more battles AND at least 24 hours.
    /// Also counts multiplayer battles (GameManager.OnMatchFinished while not vs AI).
    /// </summary>
    public class KoSOnboarding : MonoBehaviour
    {
        public const string NAMED_KEY = "KoS_Onboard_Named";
        public const string MP_BATTLES_KEY = "KoS_Onboard_MpBattles";
        public const string LINK_REWARDED_KEY = "KoS_Link_Rewarded";
        public const string LINK_DISMISS_BATTLES_KEY = "KoS_Link_DismissBattles";
        public const string LINK_DISMISS_TIME_KEY = "KoS_Link_DismissUtcMs";

        public const int LinkReward = 25;
        public const int BattlesBeforeFirstAsk = 3;
        public const int BattlesBetweenAsks = 5;
        public const double HoursBetweenAsks = 24;

        public const int NameMin = 3, NameMax = 14;   // PlayerProfileData.MAX_NAME_LENGTH

        private static KoSOnboarding instance;
        private GameManager hooked;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (instance != null) return;
            var go = new GameObject("[KoSOnboarding]");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<KoSOnboarding>();
        }

        private void Awake()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
            KoSAuth.OnLinked += OnLinked;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            KoSAuth.OnLinked -= OnLinked;
            if (hooked != null) hooked.OnMatchFinished -= OnMatchFinished;
        }

        private void Start() => Hook();
        private void OnSceneLoaded(Scene s, LoadSceneMode m) => Hook();

        private void Hook()
        {
            var gm = FindFirstObjectByType<GameManager>();
            if (gm == hooked) return;
            if (hooked != null) hooked.OnMatchFinished -= OnMatchFinished;
            hooked = gm;
            if (hooked != null) hooked.OnMatchFinished += OnMatchFinished;
        }

        private void OnMatchFinished(GameManager.MatchResult result, int stars)
        {
            bool multiplayer;
            try { multiplayer = !GameModeManager.IsVsAI; } catch (Exception) { multiplayer = false; }
            if (!multiplayer) return;
            PlayerPrefs.SetInt(MP_BATTLES_KEY, MultiplayerBattles + 1);
            PlayerPrefs.Save();
        }

        // ───────────────────────────── name ─────────────────────────────

        public static bool Named
        {
            get => PlayerPrefs.GetInt(NAMED_KEY, 0) == 1;
            set { PlayerPrefs.SetInt(NAMED_KEY, value ? 1 : 0); PlayerPrefs.Save(); }
        }

        public static bool LooksGenerated(string name)
            => string.IsNullOrWhiteSpace(name) || name.StartsWith("Commander_", StringComparison.Ordinal) || name.StartsWith("King_", StringComparison.Ordinal);

        /// <summary>Gives a brand-new guest a temporary "King_1234" name and the default avatar.</summary>
        public static void EnsureTemporaryIdentity()
        {
            string cur = PlayerPrefs.GetString(PlayerProfileData.NAME_KEY, "");
            // The menu may already have made a "Commander_123" placeholder; new players get a King_ name.
            if (string.IsNullOrWhiteSpace(cur) || (cur.StartsWith("Commander_", StringComparison.Ordinal) && !Named))
                PlayerProfileData.TrySetPlayerName("King_" + UnityEngine.Random.Range(1000, 10000), out _);
            if (!PlayerPrefs.HasKey(PlayerProfileData.AVATAR_KEY)) PlayerProfileData.AvatarIndex = 0;
            _ = PlayerProfileData.PlayerTag;   // creates the player id
        }

        /// <summary>Should "Name Your King" open now? (tutorial done, never named).</summary>
        public static bool ShouldAskName()
        {
            if (Named) return false;
            if (!Siege.Tutorial.KoSTutorial.IsComplete || Siege.Tutorial.KoSTutorial.IsRunning) return false;
            if (!LooksGenerated(PlayerProfileData.PlayerName))
            {
                Named = true;   // existing players who already picked a name
                return false;
            }
            return true;
        }

        private static readonly string[] Blocked =
        {
            "fuck", "shit", "bitch", "cunt", "dick", "pussy", "whore", "slut", "fag", "nigg", "nigger", "rape",
            "nazi", "hitler", "porn", "asshole", "bastard", "retard", "penis", "vagina", "boob", "kys",
            "madarchod", "bhenchod", "chutiya", "gandu", "randi", "bsdk", "mc", "bc",
        };

        /// <summary>Returns null if the name is fine, otherwise a message.</summary>
        public static string ValidateName(string raw, out string clean)
        {
            clean = (raw ?? "").Trim();
            while (clean.Contains("  ")) clean = clean.Replace("  ", " ");
            if (clean.Length < NameMin) return "Use at least " + NameMin + " characters.";
            if (clean.Length > NameMax) return "Use at most " + NameMax + " characters.";
            foreach (char c in clean)
                if (!(char.IsLetterOrDigit(c) || c == ' ' || c == '_' || c == '-' || c == '.'))
                    return "Use letters, numbers, spaces, _ - or . only.";
            string flat = new string(Array.FindAll(clean.ToLowerInvariant().Replace('0', 'o').Replace('1', 'i').Replace('3', 'e').Replace('4', 'a').Replace('5', 's').ToCharArray(), char.IsLetter));
            string spaced = " " + clean.ToLowerInvariant().Replace('_', ' ').Replace('-', ' ').Replace('.', ' ') + " ";
            foreach (var w in Blocked)
            {
                bool hit = w.Length <= 2 ? spaced.Contains(" " + w + " ") : flat.Contains(w);
                if (hit) return "That name isn't allowed. Please choose another.";
            }
            return null;
        }

        // ───────────────────────────── account linking ─────────────────────────────

        public static int MultiplayerBattles => PlayerPrefs.GetInt(MP_BATTLES_KEY, 0);
        public static bool LinkRewarded => PlayerPrefs.GetInt(LINK_REWARDED_KEY, 0) == 1;

        public static bool ShouldOfferLink()
        {
            if (!KoSAuth.IsAnonymous) return false;
            int mp = MultiplayerBattles;
            if (mp < BattlesBeforeFirstAsk) return false;
            if (!PlayerPrefs.HasKey(LINK_DISMISS_BATTLES_KEY)) return true;
            int since = mp - PlayerPrefs.GetInt(LINK_DISMISS_BATTLES_KEY, 0);
            long ms;
            long.TryParse(PlayerPrefs.GetString(LINK_DISMISS_TIME_KEY, "0"), NumberStyles.Integer, CultureInfo.InvariantCulture, out ms);
            double hours = (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - ms) / 3600000.0;
            return since >= BattlesBetweenAsks && hours >= HoursBetweenAsks;
        }

        public static void DismissLink()
        {
            PlayerPrefs.SetInt(LINK_DISMISS_BATTLES_KEY, MultiplayerBattles);
            PlayerPrefs.SetString(LINK_DISMISS_TIME_KEY, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture));
            PlayerPrefs.Save();
        }

        /// <summary>Raised when the link reward was granted (amount).</summary>
        public static event Action<int> OnLinkRewarded;

        private void OnLinked(string provider)
        {
            if (LinkRewarded) return;
            PlayerPrefs.SetInt(LINK_REWARDED_KEY, 1);
            PlayerPrefs.Save();
            PlayerWallet.AddGems(LinkReward);
            OnLinkRewarded?.Invoke(LinkReward);
        }
    }
}

// bust7
