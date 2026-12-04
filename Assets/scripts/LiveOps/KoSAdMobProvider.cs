using System;
using System.Collections;
using System.Collections.Generic;
using GoogleMobileAds.Api;
using UnityEngine;

namespace Siege.LiveOps
{
    /// <summary>
    /// Google AdMob rewarded ads for KoSAds. Each placement has its own ad unit (KoSAdUnits).
    /// Ads are loaded ahead of time with Prepare(placement) so they play instantly; if one is still
    /// loading when the player taps, we wait a few seconds for it.
    /// In the Unity editor AdMob shows Google's placeholder ad; real ads only show on a phone.
    /// </summary>
    public class KoSAdMobProvider : IRewardedAdProvider
    {
        private const float WaitForLoadSeconds = 4f;

        private readonly Dictionary<string, RewardedAd> loaded = new Dictionary<string, RewardedAd>();
        private readonly HashSet<string> loading = new HashSet<string>();
        private readonly HashSet<string> failed = new HashSet<string>();
        private readonly List<string> pendingLoads = new List<string>();
        private bool initialized;

        public string Name => KoSAdUnits.UseTestUnits ? "AdMob (test units)" : "AdMob";
        // KoSAds.Show reaches Show(), which handles loading, waiting and no-fill.
        public bool IsReady => true;

        public KoSAdMobProvider()
        {
            // Ad callbacks touch Unity UI and grant rewards, so run them on the main thread.
            MobileAds.RaiseAdEventsOnUnityMainThread = true;
            MobileAds.Initialize(_ =>
            {
                initialized = true;
                foreach (var unit in pendingLoads) Load(unit);
                pendingLoads.Clear();
            });
        }

        /// <summary>Starts loading the ad for a placement so it's ready when the player taps.</summary>
        public void Prepare(string placementId) => Load(KoSAdUnits.UnitFor(placementId));

        private bool IsLoaded(string unit) => loaded.TryGetValue(unit, out var ad) && ad != null && ad.CanShowAd();

        private void Load(string unit)
        {
            if (string.IsNullOrEmpty(unit) || IsLoaded(unit) || loading.Contains(unit)) return;
            if (!initialized) { if (!pendingLoads.Contains(unit)) pendingLoads.Add(unit); return; }
            loading.Add(unit);
            RewardedAd.Load(unit, new AdRequest(), (ad, error) =>
            {
                loading.Remove(unit);
                if (error != null || ad == null)
                {
                    failed.Add(unit);
                    Debug.LogWarning("[AdMob] load failed for " + unit + ": " + error);
                    return;
                }
                failed.Remove(unit);
                loaded[unit] = ad;
            });
        }

        public void Show(string placementId, Action<bool> done)
        {
            string unit = KoSAdUnits.UnitFor(placementId);
            if (IsLoaded(unit)) { Play(unit, done); return; }

            // Not ready yet: (re)load and wait a moment, so a slow network doesn't cost the player the offer.
            failed.Remove(unit);
            Load(unit);
            AdPromptUI.Toast("Loading ad...");
            Runner.Instance.StartCoroutine(WaitThenPlay(unit, done));
        }

        private IEnumerator WaitThenPlay(string unit, Action<bool> done)
        {
            float until = Time.realtimeSinceStartup + WaitForLoadSeconds;
            while (Time.realtimeSinceStartup < until && !IsLoaded(unit) && !failed.Contains(unit)) yield return null;
            if (IsLoaded(unit)) { Play(unit, done); yield break; }

            // No ad available (no fill, offline, slow network). KoSAds tells the caller, who can skip the gate.
            KoSAds.ReportNoFill();
            done(false);
        }

        private void Play(string unit, Action<bool> done)
        {
            var ad = loaded[unit];
            loaded.Remove(unit);
            bool earned = false, reported = false;
            Action<bool> finish = ok =>
            {
                if (reported) return;
                reported = true;
                Load(unit);                       // get the next one ready
                done(ok);
            };
            ad.OnAdFullScreenContentClosed += () => finish(earned);
            ad.OnAdFullScreenContentFailed += _ => { KoSAds.ReportNoFill(); finish(false); };
            ad.Show(reward => earned = true);
        }

        /// <summary>Hidden object that runs the provider's short waits.</summary>
        private class Runner : MonoBehaviour
        {
            private static Runner instance;
            public static Runner Instance
            {
                get
                {
                    if (instance == null)
                    {
                        var go = new GameObject("[KoSAdMob]");
                        UnityEngine.Object.DontDestroyOnLoad(go);
                        go.hideFlags = HideFlags.HideInHierarchy;
                        instance = go.AddComponent<Runner>();
                    }
                    return instance;
                }
            }
        }
    }
}
