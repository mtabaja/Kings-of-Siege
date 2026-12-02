using UnityEngine;

namespace Siege.LiveOps
{
    /// <summary>
    /// AdMob rewarded ad units, one per placement, per platform.
    /// App IDs live in Assets/GoogleMobileAds/Resources/GoogleMobileAdsSettings.asset.
    ///
    /// Safety: the Unity editor and Development builds always use Google's official test units,
    /// so testing never serves real ads (clicking your own real ads can get an AdMob account banned).
    /// Release builds use the real units below, unless the admin panel's Ads "test mode" is on.
    /// A placement in the admin panel can override its unit with androidUnit / iosUnit.
    /// </summary>
    public static class KoSAdUnits
    {
        // Placement ids used in code
        public const string BattleDouble = "match_double";      // RV_Battle_Double
        public const string StoreDaily = "store_daily";         // RV_Store_Daily
        public const string Chest5Unlock = "chest_5_unlock";    // RV_Chest_5_Unlock
        public const string ChestSpeed = "chest_speed";         // RV_Chest_Speed
        public const string DailyStreak5 = "daily_streak_5";    // RV_Daily_Streak_5
        public const string DailyStreak7 = "daily_streak_7";    // RV_Daily_Streak_7
        public const string MissionDouble = "mission_double";   // RV_Mission_Double

        public const string AndroidAppId = "ca-app-pub-4602749200736051~3116585988";
        public const string IosAppId = "ca-app-pub-4602749200736051~5990548376";

        private const string TestRewardedAndroid = "ca-app-pub-3940256099942544/5224354917";
        private const string TestRewardedIos = "ca-app-pub-3940256099942544/1712485313";

        private struct Unit { public string android, ios; public Unit(string a, string i) { android = a; ios = i; } }

        private static Unit Real(string placementId)
        {
            switch (placementId)
            {
                case BattleDouble: return new Unit("ca-app-pub-4602749200736051/7334373457", "ca-app-pub-4602749200736051/6441762489");
                case Chest5Unlock: return new Unit("ca-app-pub-4602749200736051/5184346122", "ca-app-pub-4602749200736051/2119374093");
                case ChestSpeed: return new Unit("ca-app-pub-4602749200736051/5522810364", "ca-app-pub-4602749200736051/4553965749");
                case DailyStreak5: return new Unit("ca-app-pub-4602749200736051/2968587187", "ca-app-pub-4602749200736051/6988557392");
                case DailyStreak7: return new Unit("ca-app-pub-4602749200736051/4373380221", "ca-app-pub-4602749200736051/3488296082");
                case MissionDouble: return new Unit("ca-app-pub-4602749200736051/4434371231", "ca-app-pub-4602749200736051/6713225226");
                // Store Daily, plus any other store/offer placement the admin panel adds
                default: return new Unit("ca-app-pub-4602749200736051/3053006809", "ca-app-pub-4602749200736051/2310945786");
            }
        }

        /// <summary>True when this build must only request Google test ads.</summary>
        public static bool UseTestUnits => Application.isEditor || Debug.isDebugBuild || LiveOps.Data.ads.testMode;

        /// <summary>The ad unit to request for a placement on the current platform.</summary>
        public static string UnitFor(string placementId)
        {
            bool ios = Application.platform == RuntimePlatform.IPhonePlayer;
            if (UseTestUnits) return ios ? TestRewardedIos : TestRewardedAndroid;

            var p = KoSAds.Placement(placementId);
            string over = p == null ? null : (ios ? p.iosUnit : p.androidUnit);
            if (!string.IsNullOrEmpty(over)) return over;

            var u = Real(placementId);
            return ios ? u.ios : u.android;
        }
    }
}
