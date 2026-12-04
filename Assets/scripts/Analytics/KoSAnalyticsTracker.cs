using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Siege.Auth;
using Siege.Cards;
using Siege.League;
using Siege.Profile;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace Siege.Analytics
{
    /// <summary>
    /// Watches the game and reports the player's journey through <see cref="KoSAnalytics"/>, without needing
    /// changes in other scripts: sessions, screens, coins/gems in and out, trophies, leagues, level, the tutorial
    /// stage, Name Your King, account sign-in / linking, card upgrades, deck edits, every match (start, cards,
    /// powerups, result) and errors. Boots itself before the first scene; there is nothing to place in a scene.
    /// </summary>
    [DefaultExecutionOrder(-500)]
    public class KoSAnalyticsTracker : MonoBehaviour
    {
        private static KoSAnalyticsTracker inst;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (inst != null) return;
            var go = new GameObject("[KoSAnalytics]");
            DontDestroyOnLoad(go);
            inst = go.AddComponent<KoSAnalyticsTracker>();
            KoSAnalytics.Init();
        }

        // ───────────────────────────── State ─────────────────────────────

        private const float TickSeconds = 0.5f;
        private float nextTick, nextSlowTick, nextPropsTick;

        // session
        private float sessionStart;
        private float pausedAt = -1f;
        private int sessionMatches, sessionScreens;
        private bool summarySent;

        // screen
        private string screen = "boot";
        private float screenSince;

        // economy
        private int lastCoins = int.MinValue, lastGems = int.MinValue;
        private float suppressEconomyUntil;

        // progression
        private int lastTrophies = int.MinValue;
        private string lastLeague;
        private int lastLevel = -1;
        private string lastDaily;
        private int lastNamed = -1;
        private string lastLinkDismiss;
        private string lastUid = "\u0000";
        private int lastTutorialStage = -1;
        private float tutorialBeganAt = -1f;
        private bool tutorialSkipFlag;
        private readonly Dictionary<string, string> propCache = new Dictionary<string, string>();

        // cards
        private CardInventoryManager hookedInventory;
        private float deckDirtyAt = -1f;

        // battle
        private GameManager gm;
        private PowerupManager pm;
        private float nextGmSearch;
        private bool matchActive, matchFinished;
        private float matchStartTime;
        private int trophiesAtStart;
        private string matchMode;
        private bool matchIsTutorial;
        private int unitsPlayed, powerupsUsed;
        private readonly Dictionary<string, int> unitCounts = new Dictionary<string, int>();
        private readonly Dictionary<string, int> powerCounts = new Dictionary<string, int>();

        // errors
        private int errorsThisSession;
        private readonly HashSet<string> errorKeys = new HashSet<string>();

        // menu battle button
        private MonoBehaviour hookedMenu;

        // ───────────────────────────── Unity ─────────────────────────────

        private void Awake()
        {
            sessionStart = Time.realtimeSinceStartup;
            screenSince = sessionStart;
            SceneManager.sceneLoaded += OnSceneLoaded;
            SceneManager.activeSceneChanged += OnActiveSceneChanged;
            Application.logMessageReceived += OnLog;
            KoSAuth.OnAuthChanged += OnAuthChanged;
            KoSAuth.OnLinked += OnLinked;
            KoSOnboarding.OnLinkRewarded += OnLinkRewarded;
            KoSCloudSave.OnStatusChanged += OnCloudStatus;
            ResolveProbes();
            Rebase();
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.activeSceneChanged -= OnActiveSceneChanged;
            Application.logMessageReceived -= OnLog;
            KoSAuth.OnAuthChanged -= OnAuthChanged;
            KoSAuth.OnLinked -= OnLinked;
            KoSOnboarding.OnLinkRewarded -= OnLinkRewarded;
            KoSCloudSave.OnStatusChanged -= OnCloudStatus;
            UnhookInventory();
            UnhookMatch();
        }

        private void Update()
        {
            float now = Time.realtimeSinceStartup;
            if (now < nextTick) return;
            nextTick = now + TickSeconds;

            KoSAnalytics.FlushPendingProps();
            KoSAnalytics.FlushPendingUserId();

            TrackBattle(now);
            TrackScreen(now);
            TrackProgression();
            TrackEconomy(now);
            HookInventory();
            HookMenuBattleButton();

            if (deckDirtyAt > 0 && now - deckDirtyAt > 2.5f) { deckDirtyAt = -1f; LogDeckChanged(); }

            if (now >= nextSlowTick)
            {
                nextSlowTick = now + 2f;
                TrackLevel();
                TrackUser();
            }
            if (now >= nextPropsTick)
            {
                nextPropsTick = now + 10f;
                RefreshUserProperties();
            }
        }

        private void OnApplicationPause(bool paused)
        {
            float now = Time.realtimeSinceStartup;
            if (paused)
            {
                pausedAt = now;
                SendSessionSummary("background");
            }
            else
            {
                // Firebase starts a new session after 30 min in the background; mirror that for our counters.
                if (pausedAt > 0 && now - pausedAt > 30 * 60) ResetSession(now);
                pausedAt = -1f;
                summarySent = false;
            }
        }

        private void OnApplicationQuit()
        {
            if (matchActive && !matchFinished) LogAbandon("app_quit");
            SendSessionSummary("quit");
        }

        // ───────────────────────────── Session ─────────────────────────────

        private void ResetSession(float now)
        {
            sessionStart = now;
            sessionMatches = 0;
            sessionScreens = 0;
            errorsThisSession = 0;
            errorKeys.Clear();
        }

        private void SendSessionSummary(string reason)
        {
            if (summarySent) return;
            summarySent = true;
            float now = Time.realtimeSinceStartup;
            KoSAnalytics.Log(KoSAnalytics.Ev.SessionSummary,
                "reason", reason,
                "session_sec", Mathf.RoundToInt(now - sessionStart),
                "matches", sessionMatches,
                "screens_viewed", sessionScreens,
                "in_match", matchActive && !matchFinished,
                "last_screen", screen,
                "errors", errorsThisSession);
        }

        // ───────────────────────────── Screens ─────────────────────────────

        private class Probe
        {
            public string typeName;
            public (string member, string screen)[] members;
            public Type type;
            public PropertyInfo instanceProp;
            public MemberInfo[] infos;
            public UnityEngine.Object cached;
            public float nextSearch;
        }

        // Highest priority first: popups that sit over pages come before the pages.
        private readonly Probe[] probes =
        {
            new Probe { typeName = "Siege.Auth.KoSLoginScreen", members = new[] { ("nameOpen", "name_your_king"), ("linkOpen", "link_account_popup"), ("conflictVisible", "save_choice"), ("accountOpen", "account"), ("gateOpen", "login") } },
            new Probe { typeName = "Siege.Settings.SettingsController", members = new[] { ("isOpen", "settings") } },
            new Probe { typeName = "Siege.Chests.ChestSystemController", members = new[] { ("isOpeningSequencePlaying", "chest_opening"), ("isModalOpen", "chests") } },
            new Probe { typeName = "Siege.DailyRewards.DailyRewardsScreenController", members = new[] { ("pageRoot", "daily_rewards") } },
            new Probe { typeName = "Siege.KingdomRoad.KingdomRoadManager", members = new[] { ("window", "kingdom_road") } },
            new Probe { typeName = "Siege.Missions.MissionsScreenController", members = new[] { ("isOpen", "missions") } },
            new Probe { typeName = "Siege.Shop.ShopController", members = new[] { ("isOpen", "shop") } },
            new Probe { typeName = "Siege.CardsScreen.CardsScreenController", members = new[] { ("isOpen", "cards") } },
            new Probe { typeName = "Siege.Profile.ProfileController", members = new[] { ("isOpen", "profile") } },
            new Probe { typeName = "Siege.Rankings.RankingsController", members = new[] { ("isOpen", "rankings") } },
        };

        private void ResolveProbes()
        {
            const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var asms = AppDomain.CurrentDomain.GetAssemblies();
            foreach (var p in probes)
            {
                foreach (var a in asms) { p.type = a.GetType(p.typeName); if (p.type != null) break; }
                if (p.type == null) continue;
                p.instanceProp = p.type.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public);
                p.infos = new MemberInfo[p.members.Length];
                for (int i = 0; i < p.members.Length; i++)
                {
                    p.infos[i] = (MemberInfo)p.type.GetField(p.members[i].member, F) ?? p.type.GetProperty(p.members[i].member, F);
                }
            }
        }

        private string DetectMenuScreen(float now)
        {
            foreach (var p in probes)
            {
                if (p.type == null) continue;
                var obj = p.cached as UnityEngine.Object;
                if (obj == null)
                {
                    obj = null;
                    try { if (p.instanceProp != null) obj = p.instanceProp.GetValue(null) as UnityEngine.Object; } catch { }
                    if (obj == null && now >= p.nextSearch)
                    {
                        p.nextSearch = now + 3f;
                        obj = FindFirstObjectByType(p.type, FindObjectsInactive.Include);
                    }
                    p.cached = obj;
                }
                if (obj == null) continue;
                for (int i = 0; i < p.infos.Length; i++)
                {
                    if (IsOn(p.infos[i], obj)) return p.members[i].screen;
                }
            }
            return "home";
        }

        private static bool IsOn(MemberInfo m, object target)
        {
            try
            {
                object v = m is FieldInfo f ? f.GetValue(target) : m is PropertyInfo pi ? pi.GetValue(target) : null;
                if (v is bool b) return b;
                if (v is GameObject go) return go != null && go.activeInHierarchy;
                if (v is Component c) return c != null && c.gameObject.activeInHierarchy;
            }
            catch { }
            return false;
        }

        private void TrackScreen(float now)
        {
            string s;
            if (gm != null)
            {
                if (gm.IsMatchOver) s = "match_result";
                else if (!MatchReadyScreen.IsMatchStarted) s = "battle_loading";
                else s = "battle";
            }
            else if (MainMenuController.Instance != null) s = DetectMenuScreen(now);
            else s = KoSAnalytics.CleanName(SceneManager.GetActiveScene().name) ?? "unknown";

            if (s == screen) return;
            string prev = screen;
            float prevSec = now - screenSince;
            screen = s;
            screenSince = now;
            sessionScreens++;
            KoSAnalytics.CurrentScreen = s;
            KoSAnalytics.Log(KoSAnalytics.Ev.ScreenView,
                "screen_name", s,
                "screen_class", "KoS",
                "previous_screen", prev,
                "previous_screen_sec", Mathf.RoundToInt(prevSec));
        }

        // ───────────────────────────── Scenes ─────────────────────────────

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            foreach (var p in probes) { p.cached = null; p.nextSearch = 0f; }
            nextGmSearch = 0f;
            hookedMenu = null;
        }

        private void OnActiveSceneChanged(Scene from, Scene to)
        {
            if (matchActive && !matchFinished) LogAbandon("left_scene");
            if (matchActive) UnhookMatch();
            gm = null;
            pm = null;
        }

        // ───────────────────────────── Battle ─────────────────────────────

        private void TrackBattle(float now)
        {
            if (gm == null && now >= nextGmSearch && MainMenuController.Instance == null)
            {
                nextGmSearch = now + 1f;
                gm = FindFirstObjectByType<GameManager>();
            }
            if (gm == null) return;
            if (!matchActive && MatchReadyScreen.IsMatchStarted && !gm.IsMatchOver) StartMatch(now);
        }

        private void StartMatch(float now)
        {
            matchActive = true;
            matchFinished = false;
            matchStartTime = now;
            unitsPlayed = 0;
            powerupsUsed = 0;
            unitCounts.Clear();
            powerCounts.Clear();
            sessionMatches++;
            trophiesAtStart = PlayerProfileData.Trophies;
            matchMode = GameModeManager.IsMultiplayer ? "pvp" : "vs_ai";
            matchIsTutorial = PlayerPrefs.GetInt("KoS_Tutorial_Stage", 0) == 1;

            gm.OnMatchFinished += OnMatchFinished;
            pm = FindFirstObjectByType<PowerupManager>();
            if (pm != null) pm.OnPowerupActivated += OnPowerupActivated;

            string units = "", powers = "";
            float avgLevel = 0f;
            var inv = CardInventoryManager.Instance;
            if (inv != null)
            {
                units = string.Join(",", inv.UnitDeck);
                powers = string.Join(",", inv.PowerupDeck);
                var ids = inv.BattleDeck;
                int n = 0, sum = 0;
                foreach (var id in ids) { var e = inv.GetEntry(id); if (e != null) { sum += e.level; n++; } }
                avgLevel = n > 0 ? (float)sum / n : 0f;
            }

            KoSAnalytics.Log(KoSAnalytics.Ev.MatchStart,
                "mode", matchMode,
                "is_tutorial", matchIsTutorial,
                "match_number", PlayerProfileData.Matches + 1,
                "trophies", trophiesAtStart,
                "league", LeagueSystem.Get(trophiesAtStart).label,
                "deck_units", units,
                "deck_powers", powers,
                "deck_avg_level", avgLevel,
                "time_limit_sec", Mathf.RoundToInt(gm.MatchDuration));
        }

        internal static void NoteUnitPlayed(int slot, string unit)
        {
            if (inst == null) return;
            inst.unitsPlayed++;
            inst.unitCounts.TryGetValue(unit, out int c);
            inst.unitCounts[unit] = c + 1;
            KoSAnalytics.Log(KoSAnalytics.Ev.CardPlayed,
                "card", unit,
                "card_kind", "unit",
                "slot", slot,
                "play_index", inst.unitsPlayed,
                "match_sec", inst.matchActive ? Mathf.RoundToInt(Time.realtimeSinceStartup - inst.matchStartTime) : 0);
        }

        private void OnPowerupActivated(PowerupType type)
        {
            powerupsUsed++;
            string t = type.ToString();
            powerCounts.TryGetValue(t, out int c);
            powerCounts[t] = c + 1;
            KoSAnalytics.Log(KoSAnalytics.Ev.PowerupUsed,
                "powerup", t,
                "use_index", powerupsUsed,
                "match_sec", Mathf.RoundToInt(Time.realtimeSinceStartup - matchStartTime));
        }

        private void OnMatchFinished(GameManager.MatchResult result, int stars)
        {
            if (matchFinished) return;
            matchFinished = true;
            int elapsed = 0, towers = 0;
            bool baseDestroyed = false;
            try { if (gm != null) gm.GetMatchStats(out elapsed, out towers, out baseDestroyed); } catch { }
            StartCoroutine(LogMatchEndSoon(result, stars, elapsed, towers, baseDestroyed));
        }

        /// <summary>Waits a moment so the trophy change written by the result screen is included.</summary>
        private IEnumerator LogMatchEndSoon(GameManager.MatchResult result, int stars, int elapsed, int towers, bool baseDestroyed)
        {
            float until = Time.realtimeSinceStartup + 2.5f;
            while (Time.realtimeSinceStartup < until) yield return null;
            int trophiesNow = PlayerProfileData.Trophies;
            KoSAnalytics.Log(KoSAnalytics.Ev.MatchEnd,
                "result", result.ToString().ToLowerInvariant(),
                "stars", stars,
                "mode", matchMode,
                "is_tutorial", matchIsTutorial,
                "duration_sec", elapsed,
                "towers_destroyed", towers,
                "base_destroyed", baseDestroyed,
                "units_played", unitsPlayed,
                "powerups_used", powerupsUsed,
                "top_unit", Top(unitCounts),
                "top_powerup", Top(powerCounts),
                "trophy_change", trophiesNow - trophiesAtStart,
                "trophies", trophiesNow,
                "league", LeagueSystem.Get(trophiesNow).label,
                "match_number", PlayerProfileData.Matches);
            UnhookMatch();
        }

        private void LogAbandon(string reason)
        {
            KoSAnalytics.Log(KoSAnalytics.Ev.MatchAbandon,
                "reason", reason,
                "mode", matchMode,
                "is_tutorial", matchIsTutorial,
                "match_sec", Mathf.RoundToInt(Time.realtimeSinceStartup - matchStartTime),
                "units_played", unitsPlayed,
                "powerups_used", powerupsUsed);
            matchFinished = true;
        }

        private void UnhookMatch()
        {
            if (gm != null) gm.OnMatchFinished -= OnMatchFinished;
            if (pm != null) pm.OnPowerupActivated -= OnPowerupActivated;
            matchActive = false;
        }

        private static string Top(Dictionary<string, int> d)
        {
            if (d.Count == 0) return "none";
            return d.OrderByDescending(kv => kv.Value).First().Key;
        }

        /// <summary>Logs match_search when the main menu BATTLE button is pressed (hooks its UnityEvent).</summary>
        private void HookMenuBattleButton()
        {
            var mmc = MainMenuController.Instance;
            if (mmc == null || ReferenceEquals(hookedMenu, mmc)) return;
            hookedMenu = mmc;
            try
            {
                const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
                var ev = typeof(MainMenuController).GetField("onBattleClicked", F)?.GetValue(mmc) as UnityEvent;
                var action = typeof(MainMenuController).GetField("battleAction", F);
                if (ev == null) return;
                ev.AddListener(() =>
                {
                    string a = action != null ? action.GetValue(mmc)?.ToString() : "unknown";
                    KoSAnalytics.Log(KoSAnalytics.Ev.MatchSearch,
                        "mode", a == "MultiplayerMatchmaking" ? "pvp" : a == "PlayVsAI" ? "vs_ai" : KoSAnalytics.CleanName(a),
                        "trophies", PlayerProfileData.Trophies);
                });
            }
            catch (Exception e) { Debug.LogWarning("[Analytics] battle button hook failed: " + e.Message); }
        }

        // ───────────────────────────── Economy ─────────────────────────────

        private void Rebase()
        {
            lastCoins = PlayerPrefs.GetInt("PlayerCoins", 0);
            lastGems = PlayerPrefs.GetInt("PlayerGems", 0);
            lastTrophies = PlayerProfileData.Trophies;
            lastLeague = LeagueSystem.Get(lastTrophies).label;
            lastDaily = PlayerPrefs.GetString("KoS_Daily_LastClaim", "");
            lastNamed = PlayerPrefs.GetInt(KoSOnboarding.NAMED_KEY, 0);
            lastLinkDismiss = PlayerPrefs.GetString(KoSOnboarding.LINK_DISMISS_TIME_KEY, "");
            if (lastTutorialStage < 0) lastTutorialStage = PlayerPrefs.GetInt("KoS_Tutorial_Stage", 0);
        }

        private void OnCloudStatus()
        {
            // A cloud restore rewrites PlayerPrefs; don't report that as earning / spending.
            if (KoSCloudSave.Status == KoSCloudSave.State.Loading) suppressEconomyUntil = Time.realtimeSinceStartup + 5f;
        }

        private void TrackEconomy(float now)
        {
            if (now < suppressEconomyUntil || KoSCloudSave.Status == KoSCloudSave.State.Loading)
            {
                lastCoins = PlayerPrefs.GetInt("PlayerCoins", 0);
                lastGems = PlayerPrefs.GetInt("PlayerGems", 0);
                return;
            }
            CheckCurrency("coins", "PlayerCoins", ref lastCoins);
            CheckCurrency("gems", "PlayerGems", ref lastGems);
        }

        private static void CheckCurrency(string currency, string key, ref int last)
        {
            int v = PlayerPrefs.GetInt(key, 0);
            if (last == int.MinValue) { last = v; return; }
            int d = v - last;
            if (d == 0) return;
            last = v;
            string source = KoSAnalytics.ConsumeSource();
            if (d > 0)
                KoSAnalytics.Log(KoSAnalytics.Ev.EarnCurrency,
                    "virtual_currency_name", currency, "value", d, "source", source, "balance", v);
            else
                KoSAnalytics.Log(KoSAnalytics.Ev.SpendCurrency,
                    "virtual_currency_name", currency, "value", -d, "item_name", source, "balance", v);
        }

        // ───────────────────────────── Progression ─────────────────────────────

        private void TrackProgression()
        {
            // Trophies + league
            int t = PlayerProfileData.Trophies;
            if (lastTrophies == int.MinValue) lastTrophies = t;
            if (t != lastTrophies && Now() >= suppressEconomyUntil)
            {
                KoSAnalytics.Log(KoSAnalytics.Ev.TrophiesChanged,
                    "from", lastTrophies, "to", t, "delta", t - lastTrophies,
                    "best", PlayerPrefs.GetInt(PlayerProfileData.BEST_TROPHIES_KEY, t));
                string league = LeagueSystem.Get(t).label;
                if (league != lastLeague)
                {
                    KoSAnalytics.Log(KoSAnalytics.Ev.LeagueChanged,
                        "from", lastLeague, "to", league, "trophies", t,
                        "direction", t > lastTrophies ? "up" : "down");
                    lastLeague = league;
                }
            }
            lastTrophies = t;
            if (Now() < suppressEconomyUntil) lastLeague = LeagueSystem.Get(t).label;

            // Daily login reward
            string daily = PlayerPrefs.GetString("KoS_Daily_LastClaim", "");
            if (daily != lastDaily)
            {
                lastDaily = daily;
                if (!string.IsNullOrEmpty(daily) && Now() >= suppressEconomyUntil)
                {
                    KoSAnalytics.TagSource("daily_reward");
                    KoSAnalytics.Log(KoSAnalytics.Ev.DailyRewardClaimed, "day", PlayerPrefs.GetInt("KoS_Daily_Claimed", 0));
                }
            }

            // Name Your King
            int named = PlayerPrefs.GetInt(KoSOnboarding.NAMED_KEY, 0);
            if (named != lastNamed)
            {
                if (named == 1 && lastNamed == 0 && Now() >= suppressEconomyUntil)
                    KoSAnalytics.Log(KoSAnalytics.Ev.KingNamed, "matches", PlayerProfileData.Matches);
                lastNamed = named;
            }

            // "Protect your kingdom" link popup: Maybe Later
            string dismiss = PlayerPrefs.GetString(KoSOnboarding.LINK_DISMISS_TIME_KEY, "");
            if (dismiss != lastLinkDismiss)
            {
                if (!string.IsNullOrEmpty(dismiss) && Now() >= suppressEconomyUntil)
                    KoSAnalytics.Log(KoSAnalytics.Ev.LinkPromptDismissed, "mp_battles", KoSOnboarding.MultiplayerBattles);
                lastLinkDismiss = dismiss;
            }
        }

        private static float Now() => Time.realtimeSinceStartup;

        private void TrackLevel()
        {
            var inv = CardInventoryManager.Instance;
            if (inv == null) return;
            int level;
            try { PlayerProfileData.ComputeLevel(inv, out level, out _, out _); } catch { return; }
            if (lastLevel < 0) { lastLevel = level; return; }
            if (level > lastLevel && Now() >= suppressEconomyUntil)
                KoSAnalytics.Log(KoSAnalytics.Ev.LevelUp, "level", level, "character", "king");
            lastLevel = level;
        }

        internal static void NoteTutorialStage(int stage)
        {
            if (inst == null) return;
            inst.OnTutorialStage(stage);
        }

        private void OnTutorialStage(int stage)
        {
            if (stage == lastTutorialStage) return;
            int prev = lastTutorialStage;
            lastTutorialStage = stage;
            if (stage == 0)
            {
                tutorialBeganAt = Now();
                tutorialSkipFlag = false;
                return;   // tutorial_begin is logged with its first step
            }
            int sec = tutorialBeganAt > 0 ? Mathf.RoundToInt(Now() - tutorialBeganAt) : -1;
            if (stage >= 3)
            {
                KoSAnalytics.Log(KoSAnalytics.Ev.TutorialComplete,
                    "skipped", tutorialSkipFlag,
                    "from_stage", KoSAnalytics.TutorialStageName(prev),
                    "tutorial_sec", sec);
                PlayerPrefs.SetInt("KoS_An_TutDoneOnce", 1);
                SetProp(KoSAnalytics.Prop.TutorialDone, "yes");
            }
            else
            {
                KoSAnalytics.Log(KoSAnalytics.Ev.TutorialStage,
                    "stage", stage,
                    "stage_name", KoSAnalytics.TutorialStageName(stage),
                    "finished", KoSAnalytics.TutorialStageName(prev),
                    "tutorial_sec", sec);
            }
        }

        internal static void NoteTutorialSkip()
        {
            if (inst != null) inst.tutorialSkipFlag = true;
        }

        internal static void NoteTutorialBegin()
        {
            if (inst == null) return;
            inst.tutorialBeganAt = Now();
            inst.tutorialSkipFlag = false;
            inst.lastTutorialStage = 0;
        }

        // ───────────────────────────── Account ─────────────────────────────

        private void TrackUser()
        {
            if (!KoSAuth.Ready) return;
            string uid = KoSAuth.Uid;
            if (uid == lastUid) return;
            lastUid = uid;
            KoSAnalytics.SetUserId(uid);
            SetProp(KoSAnalytics.Prop.AccountType, AccountType());
        }

        private static string AccountType()
        {
            if (!KoSAuth.SignedIn) return "offline";
            if (KoSAuth.IsAnonymous) return "guest";
            if (KoSAuth.IsGoogleUser) return "google";
            if (KoSAuth.IsAppleUser) return "apple";
            return "email";
        }

        private void OnAuthChanged()
        {
            // Sign-in, switch of account or sign-out rewrites PlayerPrefs: start fresh baselines.
            suppressEconomyUntil = Now() + 5f;
            lastLevel = -1;
            if (KoSAuth.SignedIn)
                KoSAnalytics.Log(KoSAnalytics.Ev.Login, "method", AccountType());
            else
                KoSAnalytics.Log(KoSAnalytics.Ev.SignOut);
            TrackUser();
        }

        private void OnLinked(string provider)
        {
            KoSAnalytics.Log(KoSAnalytics.Ev.AccountLinked,
                "provider", KoSAnalytics.CleanName(provider) ?? "unknown",
                "matches", PlayerProfileData.Matches,
                "mp_battles", KoSOnboarding.MultiplayerBattles);
            lastUid = "\u0000";
            TrackUser();
        }

        private void OnLinkRewarded(int gems) => KoSAnalytics.TagSource("link_reward");

        // ───────────────────────────── Cards ─────────────────────────────

        private void HookInventory()
        {
            var inv = CardInventoryManager.Instance;
            if (ReferenceEquals(inv, hookedInventory)) return;
            UnhookInventory();
            hookedInventory = inv;
            if (inv == null) return;
            inv.OnCardUpgraded += OnCardUpgraded;
            inv.OnDeckChanged += OnDeckChanged;
        }

        private void UnhookInventory()
        {
            if (hookedInventory == null) return;
            hookedInventory.OnCardUpgraded -= OnCardUpgraded;
            hookedInventory.OnDeckChanged -= OnDeckChanged;
            hookedInventory = null;
        }

        private void OnCardUpgraded(CardDefinition def, int newLevel)
        {
            string id = def != null ? def.cardId : "unknown";
            KoSAnalytics.TagSource("card_upgrade");
            KoSAnalytics.Log(KoSAnalytics.Ev.CardUpgraded,
                "card", id,
                "card_type", def != null ? def.cardType.ToString().ToLowerInvariant() : "unknown",
                "rarity", def != null ? def.rarity.ToString().ToLowerInvariant() : "unknown",
                "new_level", newLevel);
        }

        private void OnDeckChanged() => deckDirtyAt = Now();   // batch quick edits into one event

        private void LogDeckChanged()
        {
            var inv = CardInventoryManager.Instance;
            if (inv == null) return;
            KoSAnalytics.Log(KoSAnalytics.Ev.DeckChanged,
                "deck_units", string.Join(",", inv.UnitDeck),
                "deck_powers", string.Join(",", inv.PowerupDeck),
                "avg_elixir", inv.GetDeckElixirAverage());
        }

        // ───────────────────────────── User properties ─────────────────────────────

        private void RefreshUserProperties()
        {
            int t = PlayerProfileData.Trophies;
            int band = t / 100 * 100;
            SetProp(KoSAnalytics.Prop.League, LeagueSystem.Get(t).label);
            SetProp(KoSAnalytics.Prop.TrophyBand, band + "-" + (band + 99));
            if (lastLevel > 0) SetProp(KoSAnalytics.Prop.PlayerLevel, lastLevel.ToString());
            SetProp(KoSAnalytics.Prop.TutorialDone, PlayerPrefs.GetInt("KoS_Tutorial_Stage", 0) >= 3 ? "yes" : "no");
            SetProp(KoSAnalytics.Prop.MatchesBand, KoSAnalytics.Band(PlayerProfileData.Matches, 0, 1, 5, 20, 50, 100));
            SetProp(KoSAnalytics.Prop.KingNamed, PlayerPrefs.GetInt(KoSOnboarding.NAMED_KEY, 0) == 1 ? "yes" : "no");
            SetProp(KoSAnalytics.Prop.CoinsBand, KoSAnalytics.Band(PlayerPrefs.GetInt("PlayerCoins", 0), 0, 1000, 5000, 20000, 50000, 100000));
            SetProp(KoSAnalytics.Prop.GemsBand, KoSAnalytics.Band(PlayerPrefs.GetInt("PlayerGems", 0), 0, 100, 500, 1000, 2500, 5000));
        }

        private void SetProp(string name, string value)
        {
            if (propCache.TryGetValue(name, out var old) && old == value) return;
            propCache[name] = value;
            KoSAnalytics.SetUserProperty(name, value);
        }

        // ───────────────────────────── Errors ─────────────────────────────

        private void OnLog(string condition, string stackTrace, LogType type)
        {
            if (type != LogType.Exception && type != LogType.Error) return;
            if (condition != null && condition.StartsWith("[Analytics]")) return;
            if (errorsThisSession >= 15) return;
            string key = KoSAnalytics.Trim(condition ?? "", 80);
            if (!errorKeys.Add(key)) return;
            errorsThisSession++;
            string where = "";
            if (!string.IsNullOrEmpty(stackTrace))
            {
                int nl = stackTrace.IndexOf('\n');
                where = nl > 0 ? stackTrace.Substring(0, nl) : stackTrace;
            }
            KoSAnalytics.Log(KoSAnalytics.Ev.AppError,
                "type", type == LogType.Exception ? "exception" : "error",
                "message", KoSAnalytics.Trim(condition, 100),
                "where", KoSAnalytics.Trim(where, 100),
                "scene", SceneManager.GetActiveScene().name);
        }
    }
}
