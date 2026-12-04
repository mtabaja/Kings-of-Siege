using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Firebase;
using Firebase.Firestore;
using UnityEngine;

namespace Siege.LiveOps
{
    /// <summary>
    /// Loads the live config published from the Kings of Siege admin panel (Firebase Hosting app).
    /// The panel writes the config to the Firestore document liveops/config, field "json" (a string).
    ///
    /// Read budget: one Firestore read per app start, and at most one more per 10 minutes when the
    /// app returns to the foreground. Everything else comes from the PlayerPrefs cache or the
    /// Firestore offline cache, so a normal session costs about one read.
    ///
    /// Order on start-up (first one that works wins, nothing ever blocks the game):
    ///   1. The last config downloaded on this device (PlayerPrefs cache, works fully offline).
    ///   2. The config bundled in the build: Resources/LiveOps/liveops_default.json.
    ///   3. Each system's own built-in values (missions, shop, daily rewards keep working without any config).
    /// Raises OnChanged when a newly read config differs from the one in use.
    /// </summary>
    public static class LiveOps
    {
        public const string CONFIG_COLLECTION = "liveops";
        public const string CONFIG_DOC = "config";
        public const string CONFIG_FIELD = "json";
        private const string CACHE_KEY = "KoS_LiveOps_Cache_v3";
        private const string FIRST_LAUNCH_KEY = "KoS_FirstLaunchUtc";
        /// <summary>Minimum time between Firestore reads triggered by returning to the app.</summary>
        private const double MIN_REFRESH_SECONDS = 600;

        /// <summary>Current config. Never null.</summary>
        public static LiveOpsData Data { get; private set; } = new LiveOpsData();
        /// <summary>True once a real config (cache, bundled or downloaded) is loaded.</summary>
        public static bool HasConfig { get; private set; }
        public static string Source { get; private set; } = "none";
        public static string LastError { get; private set; } = "";
        public static event Action OnChanged;

        private static Runner runner;
        private static bool fetching;
        private static bool settingsApplied;
        private static DateTime lastFetchUtc = DateTime.MinValue;

        // ---------------------------- Boot ----------------------------

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Boot()
        {
            // Silence the harmless "Database URL not set" warning (this project uses Firestore, not Realtime Database).
            Firebase.FirebaseApp.LogLevel = Firebase.LogLevel.Error;

            if (!PlayerPrefs.HasKey(FIRST_LAUNCH_KEY))
            {
                PlayerPrefs.SetString(FIRST_LAUNCH_KEY, DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
                PlayerPrefs.Save();
            }

            if (!TryApply(PlayerPrefs.GetString(CACHE_KEY, ""), "cache", false))
            {
                var bundled = Resources.Load<TextAsset>("LiveOps/liveops_default");
                if (bundled != null) TryApply(bundled.text, "bundled", false);
            }

            var go = new GameObject("[LiveOps]");
            go.hideFlags = HideFlags.HideInHierarchy;
            UnityEngine.Object.DontDestroyOnLoad(go);
            runner = go.AddComponent<Runner>();
            runner.StartCoroutine(Fetch());
        }

        /// <summary>Where the config comes from (for logs and the editor menu).</summary>
        public static string Url => "Firestore " + CONFIG_COLLECTION + "/" + CONFIG_DOC;

        /// <summary>
        /// Reads the config again, at most once per 10 minutes unless force is true.
        /// Called when the app returns to the foreground.
        /// </summary>
        public static void Refresh(bool force = false)
        {
            if (runner == null) return;
            if (!force && (DateTime.UtcNow - lastFetchUtc).TotalSeconds < MIN_REFRESH_SECONDS) return;
            runner.StartCoroutine(Fetch());
        }

        /// <summary>Forgets the downloaded config on this device (editor/QA tool).</summary>
        public static void ClearCache()
        {
            PlayerPrefs.DeleteKey(CACHE_KEY);
            PlayerPrefs.Save();
        }

        private static IEnumerator Fetch()
        {
            if (fetching) yield break;
            fetching = true;
            lastFetchUtc = DateTime.UtcNow;

            Task<DependencyStatus> dep = FirebaseApp.CheckAndFixDependenciesAsync();
            yield return new WaitUntil(() => dep.IsCompleted);
            if (dep.IsFaulted || dep.Result != DependencyStatus.Available)
            {
                LastError = "Firebase is not available on this device";
                Debug.Log("[LiveOps] " + LastError + ". Using " + Source + " config.");
                fetching = false;
                yield break;
            }

            var db = FirebaseFirestore.DefaultInstance;
            if (!settingsApplied)
            {
                settingsApplied = true;
                try
                {
                    db.Settings.PersistenceEnabled = true; // offline cache of the config document
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[LiveOps] Could not enable the Firestore offline cache: " + e.Message);
                }
            }

            Task<DocumentSnapshot> read = db.Collection(CONFIG_COLLECTION).Document(CONFIG_DOC).GetSnapshotAsync(Firebase.Firestore.Source.Default);
            yield return new WaitUntil(() => read.IsCompleted);
            fetching = false;

            if (read.IsFaulted)
            {
                LastError = read.Exception != null ? read.Exception.GetBaseException().Message : "read failed";
                Debug.Log("[LiveOps] Could not read " + Url + " (" + LastError + "). Using " + Source + " config.");
                yield break;
            }

            DocumentSnapshot snap = read.Result;
            if (snap == null || !snap.Exists || !snap.ContainsField(CONFIG_FIELD))
            {
                LastError = "No live config published yet";
                Debug.Log("[LiveOps] " + LastError + ". Using " + Source + " config.");
                yield break;
            }

            string text = snap.GetValue<string>(CONFIG_FIELD);
            if (TryApply(text, "server", true))
            {
                PlayerPrefs.SetString(CACHE_KEY, text);
                PlayerPrefs.Save();
            }
        }

        private static bool TryApply(string json, string source, bool notify)
        {
            if (string.IsNullOrEmpty(json)) return false;
            LiveOpsData parsed;
            try { parsed = JsonUtility.FromJson<LiveOpsData>(json); }
            catch (Exception e) { LastError = e.Message; Debug.LogWarning("[LiveOps] Bad config from " + source + ": " + e.Message); return false; }
            if (parsed == null) return false;
            Normalize(parsed);

            bool changed = !HasConfig || parsed.version != Data.version || parsed.publishedAt != Data.publishedAt;
            Data = parsed;
            HasConfig = true;
            Source = source;
            ApplyGlobals();
            Debug.Log("[LiveOps] Config v" + parsed.version + " loaded from " + source + ".");
            if (notify && changed) OnChanged?.Invoke();
            return true;
        }

        private static void Normalize(LiveOpsData d)
        {
            if (d.flags == null) d.flags = new LiveOpsFlags();
            if (d.missions == null) d.missions = new List<LiveOpsMission>();
            if (d.store == null) d.store = new LiveOpsStore();
            if (d.store.dailyOffers == null) d.store.dailyOffers = new List<LiveOpsDailyOffer>();
            if (d.store.cardOffers == null) d.store.cardOffers = new List<LiveOpsCardOffer>();
            if (d.store.coinPacks == null) d.store.coinPacks = new List<LiveOpsCoinPack>();
            if (d.store.gemPacks == null) d.store.gemPacks = new List<LiveOpsGemPack>();
            if (d.store.refreshHours <= 0f) d.store.refreshHours = 24f;
            if (d.cards == null) d.cards = new LiveOpsCards();
            if (d.cards.startingUnits == null) d.cards.startingUnits = new List<string>();
            if (d.cards.startingPowerups == null) d.cards.startingPowerups = new List<string>();
            if (d.cards.locked == null) d.cards.locked = new List<LiveOpsLockedCard>();
            if (d.dailyRewards == null) d.dailyRewards = new List<LiveOpsDailyReward>();
            if (d.offers == null) d.offers = new List<LiveOpsOffer>();
            if (d.ads == null) d.ads = new LiveOpsAds();
            if (d.ads.placements == null) d.ads.placements = new List<LiveOpsAdPlacement>();
            if (d.ads.network == null) d.ads.network = new LiveOpsAdNetwork();
        }

        private static void ApplyGlobals()
        {
            Siege.DailyRewards.DailyRewardsManager.ContinueStreakOnMiss = Data.flags.continueStreakOnMiss;
        }

        // ---------------------------- Helpers ----------------------------

        public static DateTime UtcNow => DateTime.UtcNow;

        public static bool TryParseUtc(string iso, out DateTime utc)
        {
            utc = default(DateTime);
            if (string.IsNullOrEmpty(iso)) return false;
            return DateTime.TryParse(iso, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out utc);
        }

        public static DateTime FirstLaunchUtc
        {
            get
            {
                return TryParseUtc(PlayerPrefs.GetString(FIRST_LAUNCH_KEY, ""), out var t) ? t : DateTime.UtcNow;
            }
        }

        public static bool IsCardLocked(string cardId)
        {
            if (string.IsNullOrEmpty(cardId)) return false;
            foreach (var l in Data.cards.locked) if (l != null && l.cardId == cardId) return true;
            return false;
        }

        public static LiveOpsMission FindMission(string id)
        {
            foreach (var m in Data.missions) if (m != null && m.id == id) return m;
            return null;
        }

        /// <summary>Daily rewards from the config, or null to use the scene's own list.</summary>
        public static List<LiveOpsDailyReward> DailyRewardsOrNull()
        {
            return HasConfig && Data.flags.dailyRewards && Data.dailyRewards.Count == 7 ? Data.dailyRewards : null;
        }

        private class Runner : MonoBehaviour
        {
            private void OnApplicationPause(bool paused)
            {
                if (!paused) Refresh(); // throttled: at most one read per 10 minutes
            }
        }
    }
}
