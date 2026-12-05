using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Siege.LiveOps
{
    /// <summary>A rewarded-ad network. Plug Unity Ads or AdMob in with KoSAds.SetProvider(...).</summary>
    public interface IRewardedAdProvider
    {
        string Name { get; }
        bool IsReady { get; }
        /// <summary>Show one rewarded ad. Call done(true) only when the player earned the reward.</summary>
        void Show(string placementId, Action<bool> done);
    }

    /// <summary>
    /// Rewarded ads for the whole game, controlled from the admin panel's Ads page:
    /// kill switch, per-placement on/off, cooldowns, daily caps, and per-item caps.
    ///
    /// No ad SDK is installed yet, so the default provider is a built-in TEST ad (a 3-second
    /// full-screen card). Swap it for a real SDK later with SetProvider; nothing else changes.
    /// </summary>
    public static class KoSAds
    {
        private static IRewardedAdProvider provider = new TestAdProvider();
        private static bool showing;

        public static void SetProvider(IRewardedAdProvider p) { if (p != null) provider = p; }

        /// <summary>
        /// AdMob is the game's ad network (the only SDK installed), so it is used whatever the panel's provider
        /// field says. Set provider to "test" to force the built-in test card instead. Use the kill switch to turn ads off.
        /// </summary>
        private static void EnsureProvider()
        {
            bool wantTestCard = LiveOps.Data.ads.network.provider == "test";
            if (wantTestCard) { if (!(provider is TestAdProvider)) provider = new TestAdProvider(); return; }
            if (!(provider is KoSAdMobProvider)) provider = new KoSAdMobProvider();
        }

        /// <summary>Loads the ad for a placement ahead of time, so it plays instantly when the player taps.</summary>
        public static void Prepare(string placementId)
        {
            if (!LiveOps.HasConfig || !LiveOps.Data.flags.ads || LiveOps.Data.ads.kill) return;
            var p = Placement(placementId);
            if (p == null || !p.enabled) return;
            EnsureProvider();
            if (provider is KoSAdMobProvider admob) admob.Prepare(placementId);
        }

        private static bool noFill;
        /// <summary>Called by the provider when no ad could be loaded or played (not when the player closed it).</summary>
        public static void ReportNoFill() => noFill = true;
        /// <summary>True when the last failed Show was "no ad available", not the player closing it early.</summary>
        public static bool LastFailWasNoFill { get; private set; }

        /// <summary>
        /// For rewards that sit behind an ad (every 2nd chest, daily streak days 5 and 7): plays the ad, then proceeds.
        /// Never locks the reward: when no ad may or can be shown (new player, tutorial, kill switch, cap, no fill,
        /// offline) it proceeds for free. Only a player closing the ad early stops it (onClosedEarly gets a message).
        /// </summary>
        public static void Gate(string placementId, Action proceed, Action<string> onClosedEarly)
        {
            string block = BlockReason(placementId);
            if (block != null)
            {
                Siege.Analytics.KoSAnalytics.AdBlocked(placementId, "gate_free: " + block);
                proceed?.Invoke();
                return;
            }
            Show(placementId, proceed, msg =>
            {
                if (LastFailWasNoFill) proceed?.Invoke();
                else onClosedEarly?.Invoke(msg);
            });
        }

        /// <summary>True when tapping this gated reward will play an ad first (for button labels).</summary>
        public static bool GateWillShowAd(string placementId) => CanShow(placementId);
        public static string ProviderName => provider.Name;

        // ---------------------------- Rules ----------------------------

        public static LiveOpsAdPlacement Placement(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (var p in LiveOps.Data.ads.placements) if (p != null && p.id == id) return p;
            // Placements the game ships with work before the admin panel lists them; the panel's entry wins once added.
            foreach (var d in Defaults) if (d.id == id) return d;
            return null;
        }

        /// <summary>Battle result screen: "x2 gold" rewarded ad.</summary>
        public const string MatchDoublePlacement = KoSAdUnits.BattleDouble;

        private static LiveOpsAdPlacement Def(string id, string where, string label, int dailyCap) =>
            new LiveOpsAdPlacement { id = id, enabled = true, where = where, label = label, cooldownMin = 0, dailyCap = dailyCap };

        private static readonly LiveOpsAdPlacement[] Defaults =
        {
            Def(KoSAdUnits.BattleDouble, "Battle result screen", "Double match gold", 0),
            Def(KoSAdUnits.StoreDaily, "Store, Daily Offers", "Free daily item", 0),
            Def(KoSAdUnits.Chest5Unlock, "Chests, every 2nd chest", "Open the 2nd chest", 0),
            Def(KoSAdUnits.ChestSpeed, "Chests, unlocking chest", "Double chest speed", 5),
            Def(KoSAdUnits.DailyStreak5, "Daily rewards, day 5", "Claim day 5", 1),
            Def(KoSAdUnits.DailyStreak7, "Daily rewards, day 7", "Claim day 7", 1),
            Def(KoSAdUnits.MissionDouble, "Missions, every claim", "Double mission reward", 20),
            Def("offer_unlock", "Store bundles", "Ad bundle", 0),
        };

        // Stamp the install time and create the ad network early so the first ad is preloaded.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            MinutesSinceFirstLaunch();
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += (s, m) => { if (LiveOps.HasConfig) EnsureProvider(); };
            if (LiveOps.HasConfig) EnsureProvider();
        }

        /// <summary>Why an ad can't be shown right now, or null when it can.</summary>
        public static string BlockReason(string placementId, string itemKey = null, int itemDailyCap = 0)
        {
            var ads = LiveOps.Data.ads;
            if (!LiveOps.HasConfig) return "Ads are not set up";
            EnsureProvider();
            if (!LiveOps.Data.flags.ads || ads.kill) return "Ads are off right now";
            var p = Placement(placementId);
            if (p == null || !p.enabled) return "This ad is off right now";
            if (p.dailyCap > 0 && TodayCount("p_" + p.id) >= p.dailyCap) return "No more ads here today";
            if (itemKey != null && itemDailyCap > 0 && TodayCount("i_" + itemKey) >= itemDailyCap) return "No more ads for this today";
            double sinceLast = SecondsSince("p_" + p.id);
            if (p.cooldownMin > 0 && sinceLast < p.cooldownMin * 60) return "Next ad in " + FormatWait(p.cooldownMin * 60 - sinceLast);
            // Store items are separate ads: they skip the shared pause (and don't start it for others).
            if (!IsStoreItem(itemKey))
            {
                double sinceAny = SecondsSince("any");
                if (ads.globalCooldownSec > 0 && sinceAny < ads.globalCooldownSec) return "Next ad in " + FormatWait(ads.globalCooldownSec - sinceAny);
            }
            if (MinutesSinceFirstLaunch() < ads.firstSessionGraceMin) return "Ads unlock after your first few minutes";
            if (Siege.Tutorial.KoSTutorial.IsRunning || !Siege.Tutorial.KoSTutorial.IsComplete) return "Finish the tutorial first";
            if (IsMatchRunning()) { lastBattleSeenUtc = DateTime.UtcNow; return "Ads are not shown during a battle"; }
            // The result screen's own offer is the reward for the battle, so the post-match pause doesn't apply to it.
            if (placementId != MatchDoublePlacement && lastBattleSeenUtc != DateTime.MinValue
                && (DateTime.UtcNow - lastBattleSeenUtc).TotalSeconds < ads.postMatchCooldownSec)
                return "Ads resume shortly after your battle";
            if (!provider.IsReady) return "No ad available, try again soon";
            return null;
        }

        /// <summary>Store ad items use keys "store_&lt;offerId&gt;"; they are exempt from the shared ad pause.</summary>
        private static bool IsStoreItem(string itemKey) => itemKey != null && itemKey.StartsWith("store_", StringComparison.Ordinal);

        public static bool CanShow(string placementId, string itemKey = null, int itemDailyCap = 0)
            => BlockReason(placementId, itemKey, itemDailyCap) == null;

        /// <summary>Remaining ads today for an item (or placement when itemKey is null). -1 = unlimited.</summary>
        public static int RemainingToday(string placementId, string itemKey = null, int itemDailyCap = 0)
        {
            var p = Placement(placementId);
            if (p == null) return 0;
            int left = p.dailyCap > 0 ? p.dailyCap - TodayCount("p_" + p.id) : -1;
            if (itemKey != null && itemDailyCap > 0)
            {
                int itemLeft = itemDailyCap - TodayCount("i_" + itemKey);
                left = left < 0 ? itemLeft : Mathf.Min(left, itemLeft);
            }
            return left < 0 ? -1 : Mathf.Max(0, left);
        }

        /// <summary>
        /// Shows a rewarded ad if the rules allow it. onReward runs only when the ad was watched to the end.
        /// onFail gets a short message for a toast.
        /// </summary>
        public static void Show(string placementId, Action onReward, Action<string> onFail = null, string itemKey = null, int itemDailyCap = 0)
        {
            if (showing) { onFail?.Invoke("An ad is already showing"); return; }
            string block = BlockReason(placementId, itemKey, itemDailyCap);
            if (block != null) { Siege.Analytics.KoSAnalytics.AdBlocked(placementId, block); onFail?.Invoke(block); return; }

            showing = true;
            noFill = false;
            LastFailWasNoFill = false;
            Siege.Analytics.KoSAnalytics.AdStarted(placementId, provider.Name);
            provider.Show(placementId, ok =>
            {
                showing = false;
                if (!ok)
                {
                    LastFailWasNoFill = noFill;
                    if (noFill)
                    {
                        Siege.Analytics.KoSAnalytics.AdBlocked(placementId, "no_fill");
                        onFail?.Invoke("No ad available right now, try again later");
                    }
                    else
                    {
                        Siege.Analytics.KoSAnalytics.AdClosedEarly(placementId);
                        onFail?.Invoke("Watch the whole ad to get the reward");
                    }
                    return;
                }
                Count("p_" + placementId);
                if (!IsStoreItem(itemKey)) Count("any");
                if (itemKey != null) Count("i_" + itemKey);
                PlayerPrefs.Save();
                Siege.Analytics.KoSAnalytics.AdRewarded(placementId);
                onReward?.Invoke();
            });
        }

        /// <summary>
        /// After a reward is granted, offers "Watch an ad to double it?". Does nothing when the
        /// placement is off, capped or cooling down, so callers can always call it.
        /// </summary>
        public static void OfferDouble(string placementId, string what, Action grantAgain)
        {
            if (!CanShow(placementId)) return;
            Siege.Analytics.KoSAnalytics.AdOfferShown(placementId, what);
            int left = RemainingToday(placementId);
            string hint = left < 0 ? "" : left + " ad" + (left == 1 ? "" : "s") + " left today";
            AdPromptUI.AskReward("DOUBLE IT", "Watch a short ad", what, hint, "WATCH AD", "NO THANKS", () =>
                Show(placementId, grantAgain, msg => AdPromptUI.Toast(msg)));
        }

        // ---------------------------- Counters (PlayerPrefs, per local day) ----------------------------

        private static string Today => DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        private static string CountKey(string k) => "KoS_Ads_" + k + "_" + Today;
        private static string LastKey(string k) => "KoS_AdsLast_" + k;

        private static int TodayCount(string k) => PlayerPrefs.GetInt(CountKey(k), 0);

        private static void Count(string k)
        {
            PlayerPrefs.SetInt(CountKey(k), TodayCount(k) + 1);
            PlayerPrefs.SetString(LastKey(k), DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
        }

        private static double SecondsSince(string k)
        {
            if (!long.TryParse(PlayerPrefs.GetString(LastKey(k), ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out long ticks)) return double.MaxValue;
            return (DateTime.UtcNow - new DateTime(ticks, DateTimeKind.Utc)).TotalSeconds;
        }

        /// <summary>Minutes since this install first ran ads logic (grace period for new players).</summary>
        private static double MinutesSinceFirstLaunch()
        {
            const string key = "KoS_Ads_FirstSeenUtc";
            string raw = PlayerPrefs.GetString(key, "");
            if (!long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long ticks))
            {
                PlayerPrefs.SetString(key, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
                PlayerPrefs.Save();
                return 0;
            }
            return (DateTime.UtcNow - new DateTime(ticks, DateTimeKind.Utc)).TotalMinutes;
        }

        // IsMatchStarted stays true after a match (even back in the menu), so also require a live, undecided battle.
        private static bool IsMatchRunning() =>
            MatchReadyScreen.Instance != null && MatchReadyScreen.IsMatchStarted && !GameManager.MatchDecided;

        // Last time a battle was seen running. Used for the post-match cooldown (in memory only).
        private static DateTime lastBattleSeenUtc = DateTime.MinValue;

        /// <summary>Called by GameManager.EndMatch so the post-match cooldown starts exactly at the end.</summary>
        public static void MarkBattleEnded()
        {
            lastBattleSeenUtc = DateTime.UtcNow;
            Prepare(MatchDoublePlacement);   // load the result-screen ad while the castle falls
        }

        private static string FormatWait(double seconds)
        {
            var t = TimeSpan.FromSeconds(Math.Max(1, Math.Ceiling(seconds)));
            if (t.TotalHours >= 1) return (int)t.TotalHours + "h " + t.Minutes + "m";
            if (t.TotalMinutes >= 1) return (int)t.TotalMinutes + "m " + t.Seconds + "s";
            return t.Seconds + "s";
        }

        // ---------------------------- Built-in test ad ----------------------------

        private class TestAdProvider : IRewardedAdProvider
        {
            public string Name => "Test ad (no SDK)";
            public bool IsReady => true;
            public void Show(string placementId, Action<bool> done) => AdPromptUI.ShowTestAd(placementId, done);
        }
    }

    /// <summary>Small self-contained overlay UI used by KoSAds (prompt, test ad, toast). Builds itself on demand.</summary>
    public static class AdPromptUI
    {
        private static Canvas canvas;

        private static RectTransform Root()
        {
            if (canvas == null)
            {
                var go = new GameObject("[KoSAdsUI]", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
                UnityEngine.Object.DontDestroyOnLoad(go);
                canvas = go.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 32000;
                var scaler = go.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1080, 1920);
                scaler.matchWidthOrHeight = 0.5f;
            }
            return (RectTransform)canvas.transform;
        }

        private static RectTransform Panel(string name, Color dim)
        {
            var layer = NewRect(name, Root());
            Stretch(layer);
            var img = layer.gameObject.AddComponent<Image>();
            img.color = dim;
            img.raycastTarget = true;
            return layer;
        }

        public static void Ask(string title, string body, string yes, Action onYes)
        {
            var layer = Panel("AdPrompt", new Color(0, 0, 0, 0.72f));
            var box = Box(layer, new Vector2(820, 560), new Color(0.11f, 0.16f, 0.36f, 0.98f));
            Text(box, title, 64, new Vector2(0, 170), new Vector2(760, 90), new Color(1f, 0.85f, 0.35f));
            Text(box, body, 44, new Vector2(0, 40), new Vector2(740, 160), Color.white);
            Button(box, yes, new Vector2(170, -170), new Color(0.2f, 0.65f, 0.25f), () => { Close(layer); onYes?.Invoke(); });
            Button(box, "NO THANKS", new Vector2(-170, -170), new Color(0.35f, 0.38f, 0.48f), () => Close(layer));
        }

        /// <summary>
        /// Reward-preview prompt for an optional rewarded ad: shows exactly what the player gets,
        /// how the ad works, and how many are left today. Both buttons are always visible.
        /// </summary>
        public static void AskReward(string title, string subtitle, string reward, string hint, string yes, string no, Action onYes)
        {
            var layer = Panel("AdPrompt", new Color(0, 0, 0, 0.72f));
            var box = Box(layer, new Vector2(860, 640), new Color(0.11f, 0.16f, 0.36f, 0.98f));
            Text(box, title, 62, new Vector2(0, 230), new Vector2(780, 90), new Color(1f, 0.85f, 0.35f));
            Text(box, subtitle, 38, new Vector2(0, 160), new Vector2(760, 70), new Color(0.8f, 0.85f, 1f));
            // Reward preview pill
            var pill = Box(box, new Vector2(640, 130), new Color(0.2f, 0.16f, 0.06f, 1f));
            pill.anchoredPosition = new Vector2(0, 30);
            Text(pill, "REWARD", 30, new Vector2(0, 38), new Vector2(600, 40), new Color(1f, 0.85f, 0.35f));
            Text(pill, reward, 44, new Vector2(0, -22), new Vector2(600, 60), Color.white);
            if (!string.IsNullOrEmpty(hint))
                Text(box, hint, 30, new Vector2(0, -90), new Vector2(760, 50), new Color(0.7f, 0.75f, 0.9f));
            Button(box, yes, new Vector2(180, -210), new Color(0.2f, 0.65f, 0.25f), () => { Close(layer); onYes?.Invoke(); });
            Button(box, no, new Vector2(-180, -210), new Color(0.35f, 0.38f, 0.48f), () => Close(layer));
        }

        public static void ShowTestAd(string placementId, Action<bool> done)
        {
            var layer = Panel("TestAd", new Color(0.02f, 0.02f, 0.05f, 0.97f));
            Text(layer, "TEST AD", 110, new Vector2(0, 260), new Vector2(1000, 140), new Color(1f, 0.85f, 0.35f));
            Text(layer, "AdMob could not load an ad right now.\nPlacement: " + placementId, 44, new Vector2(0, 80), new Vector2(1000, 160), new Color(0.8f, 0.85f, 1f));
            var count = Text(layer, "3", 160, new Vector2(0, -140), new Vector2(800, 200), Color.white);
            count.textWrappingMode = TextWrappingModes.NoWrap;
            bool finished = false;
            var close = Button(layer, "CLOSE (no reward)", new Vector2(0, -420), new Color(0.45f, 0.2f, 0.22f), () =>
            {
                if (finished) return;
                finished = true; Close(layer); done(false);
            });
            var runner = layer.gameObject.AddComponent<Countdown>();
            runner.seconds = 3f;
            runner.onTick = s => count.text = Mathf.CeilToInt(s).ToString();
            runner.onDone = () =>
            {
                if (finished) return;
                count.text = "DONE";
                close.GetComponentInChildren<TMP_Text>().text = "COLLECT REWARD";
                close.GetComponent<Image>().color = new Color(0.2f, 0.65f, 0.25f);
                var b = close.GetComponent<Button>();
                b.onClick.RemoveAllListeners();
                b.onClick.AddListener(() => { if (finished) return; finished = true; Close(layer); done(true); });
            };
        }

        public static void Toast(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            var layer = NewRect("AdToast", Root());
            layer.anchorMin = layer.anchorMax = new Vector2(0.5f, 0.18f);
            layer.sizeDelta = new Vector2(900, 120);
            var img = layer.gameObject.AddComponent<Image>();
            img.color = new Color(0.15f, 0.12f, 0.2f, 0.95f);
            img.raycastTarget = false;
            var t = Text(layer, message, 42, Vector2.zero, new Vector2(860, 110), Color.white);
            t.raycastTarget = false;
            UnityEngine.Object.Destroy(layer.gameObject, 2.2f);
        }

        // -- tiny UI helpers --
        private static void Close(RectTransform layer) { if (layer != null) UnityEngine.Object.Destroy(layer.gameObject); }

        private static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;
        }

        private static RectTransform Box(Transform parent, Vector2 size, Color color)
        {
            var rt = NewRect("Box", parent);
            rt.sizeDelta = size;
            rt.gameObject.AddComponent<Image>().color = color;
            return rt;
        }

        private static TMP_Text Text(Transform parent, string s, float size, Vector2 pos, Vector2 box, Color color)
        {
            var rt = NewRect("Text", parent);
            rt.anchoredPosition = pos; rt.sizeDelta = box;
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            if (TMP_Settings.defaultFontAsset != null) t.font = TMP_Settings.defaultFontAsset;
            t.text = s; t.fontSize = size; t.color = color;
            t.alignment = TextAlignmentOptions.Center;
            t.textWrappingMode = TextWrappingModes.Normal;
            t.raycastTarget = false;
            return t;
        }

        private static RectTransform Button(Transform parent, string label, Vector2 pos, Color color, Action onClick)
        {
            var rt = NewRect("Button", parent);
            rt.anchoredPosition = pos; rt.sizeDelta = new Vector2(320, 110);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = color;
            var b = rt.gameObject.AddComponent<Button>();
            b.onClick.AddListener(() => onClick?.Invoke());
            var t = Text(rt, label, 38, Vector2.zero, new Vector2(300, 100), Color.white);
            t.fontStyle = FontStyles.Bold;
            return rt;
        }

        private class Countdown : MonoBehaviour
        {
            public float seconds;
            public Action<float> onTick;
            public Action onDone;
            private bool done;

            private void Update()
            {
                if (done) return;
                seconds -= Time.unscaledDeltaTime;
                if (seconds > 0f) { onTick?.Invoke(seconds); return; }
                done = true;
                onDone?.Invoke();
            }
        }
    }
}
