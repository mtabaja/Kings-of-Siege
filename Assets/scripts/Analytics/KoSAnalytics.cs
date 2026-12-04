using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using Firebase.Analytics;
using UnityEngine;

namespace Siege.Analytics
{
    /// <summary>
    /// Kings of Siege analytics: the ONE place every analytics event goes through.
    ///
    /// Game code calls the small typed helpers below (KoSAnalytics.UnitPlayed(...), ShopPurchase(...), ...).
    /// Everything that can be observed without touching other scripts (screens, sessions, currency, trophies,
    /// leagues, level, matches, auth, errors) is tracked automatically by <see cref="KoSAnalyticsTracker"/>.
    ///
    /// - Waits for Firebase (shares KoSAuth.InitAsync, so Firebase is only initialised once) and queues
    ///   events until it is ready.
    /// - Cleans event / parameter names and trims values to Firebase limits (40 / 40 / 100 chars, 25 params).
    /// - Prints every event to the Console as [Analytics] in the Editor and development builds.
    /// - Crashlytics is picked up automatically (by reflection) once the Firebase Crashlytics package is
    ///   imported: user id, custom keys and breadcrumbs are mirrored there. Nothing to change in code.
    ///
    /// The full event list is in the "Kings of Siege - Analytics Event Dictionary" document.
    /// </summary>
    public static class KoSAnalytics
    {
        // ───────────────────────────── Event names ─────────────────────────────
        public static class Ev
        {
            // Session / app
            public const string SessionSummary = "session_summary";
            public const string ScreenView = "screen_view";               // GA standard
            public const string AppError = "app_error";
            // Onboarding / tutorial
            public const string TutorialBegin = "tutorial_begin";         // GA standard
            public const string TutorialStep = "tutorial_step";
            public const string TutorialStage = "tutorial_stage";
            public const string TutorialSkip = "tutorial_skip";
            public const string TutorialComplete = "tutorial_complete";   // GA standard
            public const string KingNamed = "king_named";
            // Account
            public const string Login = "login";                          // GA standard
            public const string AccountLinked = "account_linked";
            public const string LinkPromptDismissed = "link_prompt_dismissed";
            public const string SignOut = "sign_out";
            // Battle
            public const string MatchSearch = "match_search";
            public const string MatchStart = "match_start";
            public const string MatchEnd = "match_end";
            public const string MatchAbandon = "match_abandon";
            public const string CardPlayed = "card_played";
            public const string PowerupUsed = "powerup_used";
            // Economy
            public const string EarnCurrency = "earn_virtual_currency";   // GA standard
            public const string SpendCurrency = "spend_virtual_currency"; // GA standard
            public const string ShopPurchase = "shop_purchase";
            public const string ShopPurchaseFailed = "shop_purchase_failed";
            public const string ChestOpened = "chest_opened";
            public const string DailyRewardClaimed = "daily_reward_claimed";
            // Cards / progression
            public const string CardUpgraded = "card_upgraded";
            public const string DeckChanged = "deck_changed";
            public const string LevelUp = "level_up";                     // GA standard
            public const string TrophiesChanged = "trophies_changed";
            public const string LeagueChanged = "league_changed";
            // Ads
            public const string AdOfferShown = "ad_offer_shown";
            public const string AdBlocked = "ad_blocked";
            public const string AdStarted = "ad_started";
            public const string AdRewarded = "ad_rewarded";
            public const string AdClosedEarly = "ad_closed_early";
        }

        // ───────────────────────────── User properties (max 25, value ≤ 36 chars) ─────────────────────────────
        public static class Prop
        {
            public const string AccountType = "account_type";     // guest | google | apple | email | offline
            public const string League = "league";               // "Silver II"
            public const string TrophyBand = "trophy_band";       // "300-399"
            public const string PlayerLevel = "player_level";     // "7"
            public const string TutorialDone = "tutorial_done";   // yes | no
            public const string MatchesBand = "matches_band";     // 0 | 1-4 | 5-19 | 20-49 | 50-99 | 100+
            public const string KingNamed = "king_named";         // yes | no
            public const string GemsBand = "gems_band";
            public const string CoinsBand = "coins_band";
            public const string Platform = "platform_build";      // android | ios | editor | other
        }

        // ───────────────────────────── Settings ─────────────────────────────

        /// <summary>PlayerPrefs key for the player's analytics consent. 1 (default) = on, 0 = off.</summary>
        public const string EnabledKey = "KoS_Analytics_Enabled";

        /// <summary>Print events to the Console (Editor and development builds only by default).</summary>
        public static bool Verbose
        {
            get { if (verbose < 0) verbose = (Application.isEditor || Debug.isDebugBuild) ? 1 : 0; return verbose == 1; }
            set => verbose = value ? 1 : 0;
        }
        private static int verbose = -1;

        public static bool Ready { get; private set; }
        public static bool Failed { get; private set; }
        public static bool Enabled => PlayerPrefs.GetInt(EnabledKey, 1) == 1;

        /// <summary>Last event names sent this session (newest last), for the debug menu.</summary>
        public static readonly List<string> Recent = new List<string>();

        private struct Pending { public string name; public Dictionary<string, object> p; }
        private static readonly Queue<Pending> queue = new Queue<Pending>();
        private const int MaxQueue = 300;
        private static bool initStarted;

        // ───────────────────────────── Init ─────────────────────────────

        internal static async void Init()
        {
            if (initStarted) return;
            initStarted = true;
            try
            {
                await Siege.Auth.KoSAuth.InitAsync();   // same Firebase init the login uses
                if (!Siege.Auth.KoSAuth.Available)
                {
                    Failed = true;
                    Debug.LogWarning("[Analytics] Firebase not available (" + Siege.Auth.KoSAuth.InitError + "). Events are only printed.");
                    queue.Clear();
                    return;
                }
                FirebaseAnalytics.SetAnalyticsCollectionEnabled(Enabled);
                FirebaseAnalytics.SetSessionTimeoutDuration(TimeSpan.FromMinutes(30));
                Ready = true;
                Crash.Init();
                FlushPendingProps();
                FlushPendingUserId();
                SetUserProperty(Prop.Platform,
                    Application.isEditor ? "editor" :
                    Application.platform == RuntimePlatform.Android ? "android" :
                    Application.platform == RuntimePlatform.IPhonePlayer ? "ios" : "other");
                while (queue.Count > 0)
                {
                    var e = queue.Dequeue();
                    Send(e.name, e.p);
                }
                if (Verbose) Debug.Log("[Analytics] Firebase Analytics ready. Collection " + (Enabled ? "ON" : "OFF") + ".");
            }
            catch (Exception ex)
            {
                Failed = true;
                Debug.LogWarning("[Analytics] Init failed: " + ex.Message);
            }
        }

        /// <summary>Turns analytics collection on/off (e.g. from a privacy toggle). Saved in PlayerPrefs.</summary>
        public static void SetEnabled(bool on)
        {
            PlayerPrefs.SetInt(EnabledKey, on ? 1 : 0);
            PlayerPrefs.Save();
            if (Ready) FirebaseAnalytics.SetAnalyticsCollectionEnabled(on);
        }

        // ───────────────────────────── Core API ─────────────────────────────

        /// <summary>
        /// Logs an event. Pass parameters as name/value pairs: Log("x", "mode", "pvp", "stars", 3).
        /// Values may be string, bool, int, long, float or double.
        /// </summary>
        public static void Log(string eventName, params object[] nameValuePairs)
        {
            var p = new Dictionary<string, object>();
            if (nameValuePairs != null)
                for (int i = 0; i + 1 < nameValuePairs.Length; i += 2)
                    if (nameValuePairs[i] is string k && nameValuePairs[i + 1] != null) p[k] = nameValuePairs[i + 1];
            LogDict(eventName, p);
        }

        public static void LogDict(string eventName, Dictionary<string, object> p)
        {
            string name = CleanName(eventName);
            if (string.IsNullOrEmpty(name)) return;
            p ??= new Dictionary<string, object>();

            // Context every event carries, so any event can be split by where it happened.
            if (!p.ContainsKey("screen") && !string.IsNullOrEmpty(CurrentScreen)) p["screen"] = CurrentScreen;

            Recent.Add(name);
            if (Recent.Count > 40) Recent.RemoveAt(0);

            if (Verbose) Debug.Log("[Analytics] " + name + Describe(p));
            Crash.Breadcrumb(name);

            if (Failed) return;
            if (!Ready)
            {
                if (queue.Count < MaxQueue) queue.Enqueue(new Pending { name = name, p = p });
                return;
            }
            Send(name, p);
        }

        private static void Send(string name, Dictionary<string, object> p)
        {
            try
            {
                var list = new List<Parameter>(p.Count);
                foreach (var kv in p)
                {
                    if (list.Count >= 25) break;
                    string k = CleanName(kv.Key);
                    if (string.IsNullOrEmpty(k)) continue;
                    switch (kv.Value)
                    {
                        case string s: list.Add(new Parameter(k, Trim(s, 100))); break;
                        case bool b: list.Add(new Parameter(k, b ? 1L : 0L)); break;
                        case int i: list.Add(new Parameter(k, (long)i)); break;
                        case long l: list.Add(new Parameter(k, l)); break;
                        case float f: list.Add(new Parameter(k, Math.Round((double)f, 2))); break;
                        case double d: list.Add(new Parameter(k, Math.Round(d, 2))); break;
                        default: list.Add(new Parameter(k, Trim(kv.Value.ToString(), 100))); break;
                    }
                }
                FirebaseAnalytics.LogEvent(name, list.ToArray());
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Analytics] LogEvent " + name + " failed: " + e.Message);
            }
        }

        public static void SetUserProperty(string name, string value)
        {
            name = CleanName(name);
            if (string.IsNullOrEmpty(name)) return;
            value = value == null ? null : Trim(value, 36);
            if (Verbose) Debug.Log("[Analytics] user property " + name + " = " + value);
            Crash.Key(name, value ?? "");
            if (!Ready) { pendingProps[name] = value; return; }
            try { FirebaseAnalytics.SetUserProperty(name, value); }
            catch (Exception e) { Debug.LogWarning("[Analytics] SetUserProperty failed: " + e.Message); }
        }

        private static readonly Dictionary<string, string> pendingProps = new Dictionary<string, string>();

        internal static void FlushPendingProps()
        {
            if (!Ready || pendingProps.Count == 0) return;
            foreach (var kv in pendingProps)
                try { FirebaseAnalytics.SetUserProperty(kv.Key, kv.Value); } catch { }
            pendingProps.Clear();
        }

        public static void SetUserId(string uid)
        {
            if (Verbose) Debug.Log("[Analytics] user id = " + (uid ?? "(none)"));
            Crash.UserId(uid ?? "");
            if (!Ready) { pendingUserId = uid; hasPendingUserId = true; return; }
            try { FirebaseAnalytics.SetUserId(uid); } catch { }
        }

        private static string pendingUserId;
        private static bool hasPendingUserId;

        internal static void FlushPendingUserId()
        {
            if (!Ready || !hasPendingUserId) return;
            hasPendingUserId = false;
            try { FirebaseAnalytics.SetUserId(pendingUserId); } catch { }
        }

        // ───────────────────────────── Shared context ─────────────────────────────

        /// <summary>Screen the player is looking at right now (kept up to date by the tracker).</summary>
        public static string CurrentScreen { get; internal set; } = "boot";

        private static string sourceTag;
        private static float sourceTagTime = -999f;

        /// <summary>
        /// Says where the NEXT coin/gem change comes from ("shop_gold_chest", "chest_silver", "card_upgrade").
        /// The tracker sees currency changes by watching the balance; this labels them. Valid for 3 seconds.
        /// </summary>
        public static void TagSource(string source)
        {
            sourceTag = source;
            sourceTagTime = Time.realtimeSinceStartup;
        }

        internal static string ConsumeSource()
        {
            if (!string.IsNullOrEmpty(sourceTag) && Time.realtimeSinceStartup - sourceTagTime <= 3f) return sourceTag;
            return CurrentScreen == "battle" || CurrentScreen == "match_result" ? "match_reward" : CurrentScreen;
        }

        // ───────────────────────────── Typed helpers called from game code ─────────────────────────────

        // Tutorial (KoSTutorial)
        private static int tutorialStepIndex;
        private static int tutorialStepStage = -1;

        /// <summary>Called by KoSTutorial when it writes a new stage (0 tour, 1 battle, 2 gift, 3 done).</summary>
        public static void TutorialStageChanged(int stage)
        {
            KoSAnalyticsTracker.NoteTutorialStage(stage);
        }

        /// <summary>Called by KoSTutorial for every dialog / tap step shown.</summary>
        public static void TutorialStep(int stage, string text)
        {
            if (stage != tutorialStepStage) { tutorialStepStage = stage; tutorialStepIndex = 0; }
            tutorialStepIndex++;
            if (stage == 0 && tutorialStepIndex == 1)
            {
                Log(Ev.TutorialBegin, "replay", PlayerPrefs.GetInt("KoS_An_TutDoneOnce", 0) == 1);
                KoSAnalyticsTracker.NoteTutorialBegin();
            }
            Log(Ev.TutorialStep,
                "stage", stage,
                "stage_name", TutorialStageName(stage),
                "step", tutorialStepIndex,
                "step_id", TutorialStageName(stage) + "_" + tutorialStepIndex.ToString("00", CultureInfo.InvariantCulture),
                "step_text", Trim(StripRichText(text), 60));
        }

        public static void TutorialSkipped(int stage)
        {
            KoSAnalyticsTracker.NoteTutorialSkip();
            Log(Ev.TutorialSkip, "stage", stage, "stage_name", TutorialStageName(stage),
                "step", stage == tutorialStepStage ? tutorialStepIndex : 0);
        }

        public static string TutorialStageName(int stage)
        {
            switch (stage)
            {
                case 0: return "menu_tour";
                case 1: return "first_battle";
                case 2: return "gift";
                case 3: return "done";
                default: return "stage_" + stage;
            }
        }

        // Battle (PeasantButtonSpawner)
        public static void UnitPlayed(int slot, string unitName)
        {
            KoSAnalyticsTracker.NoteUnitPlayed(slot, CleanValue(unitName));
        }

        // Shop (ShopController)
        public static void ShopPurchase(string offerId, string kind, int gemPrice, int amount, string item)
        {
            TagSource("shop_" + CleanValue(offerId));
            Log(Ev.ShopPurchase,
                "offer_id", CleanValue(offerId),
                "offer_kind", kind,
                "price_gems", gemPrice,
                "amount", amount,
                "item", CleanValue(item));
        }

        public static void ShopPurchaseFailed(string offerId, string reason, int gemPrice)
        {
            Log(Ev.ShopPurchaseFailed, "offer_id", CleanValue(offerId), "reason", reason, "price_gems", gemPrice,
                "gems_balance", PlayerPrefs.GetInt("PlayerGems", 0));
        }

        // Chests (ChestSystemController)
        public static void ChestOpened(string chestType, int coins, string armyCard, int armyCopies)
        {
            string t = CleanValue(chestType).ToLowerInvariant();
            TagSource("chest_" + t);
            Log(Ev.ChestOpened, "chest_type", t, "coins", coins, "army_card", CleanValue(armyCard), "army_copies", armyCopies);
        }

        // Ads (KoSAds)
        public static void AdOfferShown(string placement, string what) =>
            Log(Ev.AdOfferShown, "placement", placement, "reward", what);
        public static void AdBlocked(string placement, string reason) =>
            Log(Ev.AdBlocked, "placement", placement, "reason", reason);
        public static void AdStarted(string placement, string provider) =>
            Log(Ev.AdStarted, "placement", placement, "provider", provider);
        public static void AdRewarded(string placement)
        {
            TagSource("ad_" + CleanValue(placement));
            Log(Ev.AdRewarded, "placement", placement);
        }
        public static void AdClosedEarly(string placement) =>
            Log(Ev.AdClosedEarly, "placement", placement);

        // ───────────────────────────── Helpers ─────────────────────────────

        /// <summary>Firebase names: letters, digits, underscore; must start with a letter; ≤ 40 chars.</summary>
        public static string CleanName(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            var sb = new StringBuilder(s.Length);
            foreach (char c in s.ToLowerInvariant())
            {
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_') sb.Append(c);
                else if (c == ' ' || c == '-' || c == '.') sb.Append('_');
            }
            while (sb.Length > 0 && !(sb[0] >= 'a' && sb[0] <= 'z')) sb.Remove(0, 1);
            string r = sb.ToString();
            if (r.StartsWith("firebase_") || r.StartsWith("google_") || r.StartsWith("ga_")) r = "kos_" + r;
            return r.Length > 40 ? r.Substring(0, 40) : r;
        }

        /// <summary>Removes "(Clone)", rich text and odd characters from object names used as values.</summary>
        public static string CleanValue(string s)
        {
            if (string.IsNullOrEmpty(s)) return "none";
            s = s.Replace("(Clone)", "").Trim();
            return Trim(StripRichText(s), 100);
        }

        private static string StripRichText(string s)
        {
            if (string.IsNullOrEmpty(s) || s.IndexOf('<') < 0) return s ?? "";
            var sb = new StringBuilder(s.Length);
            bool tag = false;
            foreach (char c in s)
            {
                if (c == '<') { tag = true; continue; }
                if (c == '>') { tag = false; continue; }
                if (!tag) sb.Append(c);
            }
            return sb.ToString();
        }

        public static string Trim(string s, int max) => s == null ? null : (s.Length <= max ? s : s.Substring(0, max));

        public static string Band(int v, params int[] edges)
        {
            // Band(37, 0,1,5,20,50,100) -> "20-49"
            for (int i = edges.Length - 1; i >= 0; i--)
            {
                if (v >= edges[i])
                {
                    if (i == edges.Length - 1) return edges[i] + "+";
                    int hi = edges[i + 1] - 1;
                    return hi == edges[i] ? edges[i].ToString(CultureInfo.InvariantCulture) : edges[i] + "-" + hi;
                }
            }
            return "0";
        }

        private static string Describe(Dictionary<string, object> p)
        {
            if (p.Count == 0) return "";
            var sb = new StringBuilder(" {");
            bool first = true;
            foreach (var kv in p)
            {
                if (!first) sb.Append(", ");
                first = false;
                sb.Append(kv.Key).Append('=').Append(kv.Value);
            }
            return sb.Append('}').ToString();
        }

        // ───────────────────────────── Crashlytics (optional, by reflection) ─────────────────────────────

        /// <summary>
        /// Uses Firebase Crashlytics when its package is imported (Firebase.Crashlytics.dll), without a
        /// compile-time reference, so the project builds with or without it.
        /// </summary>
        public static class Crash
        {
            private static Type type;
            private static MethodInfo setKey, setUser, log;
            public static bool Available => type != null;

            internal static void Init()
            {
                try
                {
                    foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        type = asm.GetType("Firebase.Crashlytics.Crashlytics");
                        if (type != null) break;
                    }
                    if (type == null) return;
                    setKey = type.GetMethod("SetCustomKey", new[] { typeof(string), typeof(string) });
                    setUser = type.GetMethod("SetUserId", new[] { typeof(string) });
                    log = type.GetMethod("Log", new[] { typeof(string) });
                    var fatal = type.GetProperty("ReportUncaughtExceptionsAsFatal", BindingFlags.Public | BindingFlags.Static);
                    if (fatal != null && fatal.CanWrite) fatal.SetValue(null, true);
                    if (Verbose) Debug.Log("[Analytics] Crashlytics found and enabled.");
                }
                catch (Exception e) { type = null; Debug.LogWarning("[Analytics] Crashlytics init failed: " + e.Message); }
            }

            internal static void Key(string k, string v) { try { setKey?.Invoke(null, new object[] { k, v }); } catch { } }
            internal static void UserId(string id) { try { setUser?.Invoke(null, new object[] { id }); } catch { } }
            internal static void Breadcrumb(string msg) { try { log?.Invoke(null, new object[] { msg }); } catch { } }
        }
    }
}
