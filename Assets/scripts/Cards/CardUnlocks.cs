using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using Siege.Profile;

namespace Siege.Cards
{
    /// <summary>
    /// Single place for card unlock rules.
    /// A card is unlocked when the player's HIGHEST-EVER trophy count reaches its threshold, and stays
    /// unlocked forever (dropping trophies later never locks it again). Cards a player already owns are
    /// always unlocked. The 4 starter powers unlock in random order, one after each of the first 4 matches.
    /// No source (chests, shop, offers, admin grants, AI deck) may give or use a locked card.
    /// </summary>
    public static class CardUnlocks
    {
        /// <summary>Units every new player starts with.</summary>
        public static readonly string[] StarterUnits = { "swordsman", "spearman", "archer", "axeman" };

        /// <summary>Powers given one per match (random order) during the first matches, win or lose.</summary>
        public static readonly string[] EarlyPowers = { "arrow_shower", "fire_arrows", "wood_rolling", "fence" };

        /// <summary>Trophy thresholds (highest-ever trophies). Edit here to retune unlocks.</summary>
        public static readonly Dictionary<string, int> TrophyThresholds = new Dictionary<string, int>
        {
            // Units
            { "mace_warrior", 100 },     { "crossbowman", 200 },     { "halberdier", 300 },
            { "rogue", 400 },            { "heavy_knight", 550 },    { "cleric", 700 },
            { "wizard", 850 },           { "greatsword_knight", 1000 }, { "sword_cavalry", 1200 },
            { "horse_archer", 1400 },    { "axe_cavalry", 1600 },    { "lancer", 1800 },
            { "ballista", 2000 },        { "mounted_cleric", 2200 }, { "mounted_wizard", 2400 },
            { "catapult", 2600 },        { "battering_ram", 2800 },  { "king", 3000 },
            { "mounted_king", 3200 },
            // Powers
            { "steel_trap", 800 },       { "shield_dome", 1000 },    { "archer_tower", 1300 },
            { "reinforcement_cart", 1600 }, { "stone_shower", 1900 }, { "big_fireball", 2200 },
        };

        private const string EarlyUnlockedKey = "unlock_early_powers";   // comma list
        private const string MatchesCountedKey = "unlock_matches_counted";

        public static int BestTrophies => PlayerProfileData.BestTrophies;

        /// <summary>Trophies needed, 0 for starters, -1 for early powers (unlocked by matches).</summary>
        public static int ThresholdFor(string cardId)
        {
            if (string.IsNullOrEmpty(cardId)) return 0;
            if (EarlyPowers.Contains(cardId)) return -1;
            return TrophyThresholds.TryGetValue(cardId, out int t) ? t : 0;
        }

        public static bool IsEarlyPowerUnlocked(string cardId) => EarlyUnlockedList().Contains(cardId);

        /// <summary>True when the player may own, receive, find or use this card.</summary>
        public static bool IsUnlocked(string cardId)
        {
            if (string.IsNullOrEmpty(cardId)) return false;
            var inv = CardInventoryManager.Instance;
            if (inv != null && inv.HasCard(cardId)) return true;          // never take away owned cards
            if (EarlyPowers.Contains(cardId)) return IsEarlyPowerUnlocked(cardId);
            return BestTrophies >= ThresholdFor(cardId);
        }

        /// <summary>Short label for locked cards, e.g. "Unlocks at 550 trophies".</summary>
        public static string LockLabel(string cardId)
        {
            int t = ThresholdFor(cardId);
            if (t < 0) return "Unlocks in your first matches";
            return $"Unlocks at {t} trophies";
        }

        /// <summary>Finds the library card for a chest reward sprite/name (same matching as the inventory). Null if none.</summary>
        public static CardDefinition ResolveCard(string rawName, Sprite sprite)
        {
            var lib = CardInventoryManager.Instance != null && CardInventoryManager.Instance.Library != null
                ? CardInventoryManager.Instance.Library : Resources.Load<CardLibrary>("CardLibrary");
            if (lib == null) return null;
            CardDefinition m = null;
            if (sprite != null) m = lib.Cards.FirstOrDefault(c => c.cardSprite == sprite);
            if (m == null && !string.IsNullOrEmpty(rawName))
            {
                string n = rawName.Trim();
                if (n.Length > 3 && char.IsDigit(n[0]) && char.IsDigit(n[1]) && n[2] == '_') n = n.Substring(3);
                string id = n.ToLower().Replace(" ", "_");
                m = lib.Cards.FirstOrDefault(c => string.Equals(c.displayName, n.Replace('_', ' '), System.StringComparison.OrdinalIgnoreCase)
                                               || string.Equals(c.cardId, id, System.StringComparison.OrdinalIgnoreCase));
            }
            return m;
        }

        /// <summary>Two-line label for a card the player has not found: where/when it can be got.</summary>
        public static void CollectionLabel(string cardId, out string line1, out string line2)
        {
            if (IsUnlocked(cardId)) { line1 = "Find it in"; line2 = "chests & shop"; return; }
            int t = ThresholdFor(cardId);
            if (t < 0) { line1 = "Unlocks after"; line2 = "your first battles"; return; }
            line1 = "Unlocks at"; line2 = $"{t} trophies";
        }

        /// <summary>Short value for stat tiles: "Start", "Early" or the trophy number.</summary>
        public static string ThresholdShort(string cardId)
        {
            int t = ThresholdFor(cardId);
            return t < 0 ? "Early" : t == 0 ? "Start" : t.ToString();
        }

        public static IEnumerable<CardDefinition> FilterUnlocked(IEnumerable<CardDefinition> cards)
            => cards.Where(c => c != null && IsUnlocked(c.cardId));

        // ── Early powers: one per match for the first 4 matches ──

        private static List<string> EarlyUnlockedList()
        {
            string raw = PlayerPrefs.GetString(EarlyUnlockedKey, "");
            return raw.Split(',').Where(s => !string.IsNullOrEmpty(s)).ToList();
        }

        /// <summary>Called after any finished match. Unlocks one random remaining early power. Returns its id or null.</summary>
        public static string OnMatchCompleted()
        {
            int counted = PlayerPrefs.GetInt(MatchesCountedKey, 0);
            if (counted >= EarlyPowers.Length) return null;
            PlayerPrefs.SetInt(MatchesCountedKey, counted + 1);

            var inv = CardInventoryManager.Instance;
            var list = EarlyUnlockedList();
            var remaining = EarlyPowers.Where(p => !list.Contains(p) && (inv == null || !inv.HasCard(p))).ToList();
            if (remaining.Count == 0) { PlayerPrefs.Save(); return null; }

            string pick = remaining[Random.Range(0, remaining.Count)];
            list.Add(pick);
            PlayerPrefs.SetString(EarlyUnlockedKey, string.Join(",", list));
            PlayerPrefs.Save();

            if (inv != null)
            {
                inv.AddCardCopies(pick, 1);
                inv.AddPowerToDeckIfRoom(pick);
            }
            Debug.Log($"<color=#7CFC00>[CardUnlocks] Match {counted + 1}: unlocked power '{pick}'</color>");
            return pick;
        }

        /// <summary>Dev/test helper: forgets early power progress (does not remove owned cards).</summary>
        public static void ResetEarlyProgress()
        {
            PlayerPrefs.DeleteKey(EarlyUnlockedKey);
            PlayerPrefs.DeleteKey(MatchesCountedKey);
        }

        // ── Hook into every battle's GameManager ──

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Init()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            Hook();
        }

        private static void OnSceneLoaded(Scene s, LoadSceneMode m) => Hook();

        private static GameManager hooked;

        private static void Hook()
        {
            var gm = Object.FindFirstObjectByType<GameManager>();   // never create one
            if (gm == null || gm == hooked) return;
            hooked = gm;
            gm.OnMatchFinished += (result, stars) => OnMatchCompleted();
        }
    }
}
