using System;
using System.Collections.Generic;
using Siege.DailyRewards;
using Siege.Missions;
using Siege.Shop;
using UnityEngine;

namespace Siege.LiveOps
{
    /// <summary>
    /// Turns the admin panel config into the types the existing game systems already use.
    /// The game scripts call into here with one-line hooks, so each system keeps working
    /// exactly as before when there is no config.
    /// </summary>
    public static class LiveOpsBridge
    {
        public static bool FeatureOn(string feature)
        {
            if (!LiveOps.HasConfig) return true;
            var f = LiveOps.Data.flags;
            switch (feature)
            {
                case "store": return f.store;
                case "offers": return f.offers;
                case "ads": return f.ads;
                case "missions": return f.missions;
                case "dailyRewards": return f.dailyRewards;
                default: return true;
            }
        }

        // ---------------------------- Missions ----------------------------

        private static List<MissionData> missionCache;
        private static string missionCacheKey;
        private static float missionCacheTime = -999f;

        /// <summary>
        /// Missions from the panel, already filtered by on/off and schedule.
        /// Returns false when there is no config (the game then uses its own catalog).
        /// </summary>
        public static bool TryGetMissions(out List<MissionData> list)
        {
            list = null;
            if (!LiveOps.HasConfig || LiveOps.Data.missions.Count == 0) return false;

            string key = LiveOps.Data.version + "|" + LiveOps.Data.publishedAt;
            // Rebuild when a new config arrives, and once a minute so schedules start/end on time.
            if (missionCache != null && key == missionCacheKey && Time.realtimeSinceStartup - missionCacheTime < 60f)
            {
                list = missionCache;
                return true;
            }

            if (missionCache != null)
                foreach (var old in missionCache) if (old != null) UnityEngine.Object.Destroy(old);

            var result = new List<MissionData>();
            if (LiveOps.Data.flags.missions)
            {
                var now = DateTime.UtcNow;
                foreach (var m in LiveOps.Data.missions)
                {
                    if (m == null || string.IsNullOrEmpty(m.id) || !m.IsActive(now)) continue;
                    var d = ScriptableObject.CreateInstance<MissionData>();
                    d.hideFlags = HideFlags.DontSave;
                    d.name = m.id;
                    d.id = m.id;
                    d.goal = m.goal;
                    d.type = ParseEnum(m.type, MissionType.Daily);
                    d.stat = ParseEnum(m.stat, MissionStat.Wins);
                    d.target = Mathf.Max(1, m.target);
                    d.difficulty = ParseEnum(m.difficulty, MissionDifficulty.Easy);
                    d.coinReward = Mathf.Max(0, m.coinReward);
                    d.gemReward = Mathf.Max(0, m.gemReward);
                    d.chestName = m.chest ?? "";
                    result.Add(d);
                }
            }

            missionCache = result;
            missionCacheKey = key;
            missionCacheTime = Time.realtimeSinceStartup;
            list = result;
            return true;
        }

        /// <summary>Called by MissionsManager.Claim after paying out.</summary>
        private const string MissionClaimsKey = "KoS_Ads_MissionClaims";
        private static float lastMissionOfferTime = -10f;

        /// <summary>
        /// RV_Mission_Double: every mission the player claims can be doubled by watching an ad
        /// (also any mission the admin panel marks "adDouble"). Opt-in popup; "Claim All" shows at most one.
        /// </summary>
        public static void AfterMissionClaim(MissionData m)
        {
            if (m == null) return;
            int claims = PlayerPrefs.GetInt(MissionClaimsKey, 0) + 1;
            PlayerPrefs.SetInt(MissionClaimsKey, claims);
            PlayerPrefs.Save();

            var cfg = LiveOps.FindMission(m.Id);
            const int OfferEvery = 1;   // 1 = every claim, 2 = every 2nd claim...
            bool due = claims % OfferEvery == 0;
            if (!due && (cfg == null || !cfg.adDouble)) return;
            if (m.coinReward <= 0 && m.gemReward <= 0) return;

            string placement = KoSAdUnits.MissionDouble;
            if (Time.unscaledTime - lastMissionOfferTime < 1.5f || !KoSAds.CanShow(placement)) return;
            lastMissionOfferTime = Time.unscaledTime;

            string what = m.coinReward > 0 ? m.coinReward.ToString("N0") + " coins" : m.gemReward + " gems";
            if (m.coinReward > 0 && m.gemReward > 0) what += " and " + m.gemReward + " gems";
            int coins = m.coinReward, gems = m.gemReward;

            KoSAds.Prepare(placement);
            KoSAdOffers.Show(m.icon, KoSAdOffers.Green, "DOUBLE REWARD", "Double It!",
                "Mission complete: " + m.goal + "\nWatch a short ad to get " + what + " again.",
                () => KoSAds.Show(placement, () =>
                {
                    if (coins > 0) PlayerWallet.AddCoins(coins);
                    if (gems > 0) PlayerWallet.AddGems(gems);
                    AdPromptUI.Toast("Reward doubled! +" + what);
                }, msg => AdPromptUI.Toast(msg)));
        }

        // ---------------------------- Daily rewards ----------------------------

        /// <summary>Reward for a day: from the panel when set, otherwise the scene's own list. Icons come from the scene.</summary>
        public static DailyReward DailyReward(List<DailyReward> scene, int index)
        {
            DailyReward sceneReward = scene != null && index >= 0 && index < scene.Count ? scene[index] : null;
            var cfg = LiveOps.DailyRewardsOrNull();
            if (cfg == null || index < 0 || index >= cfg.Count || cfg[index] == null) return sceneReward;

            var c = cfg[index];
            var kind = ParseEnum(c.kind, DailyRewardKind.Coins);
            var r = new DailyReward
            {
                kind = kind,
                amount = Mathf.Max(1, c.amount),
                bonusGems = Mathf.Max(0, c.bonusGems),
                label = string.IsNullOrEmpty(c.label) ? kind.ToString() : c.label,
                icon = sceneReward != null && sceneReward.kind == kind ? sceneReward.icon : null
            };
            // Borrow an icon from any scene day with the same reward type.
            if (r.icon == null && scene != null)
                foreach (var s in scene) if (s != null && s.kind == kind && s.icon != null) { r.icon = s.icon; break; }
            if (r.icon == null && sceneReward != null) r.icon = sceneReward.icon;
            return r;
        }

        // ---------------------------- Cards ----------------------------

        public static List<string> StartingUnits(string[] fallback) => Starting(LiveOps.Data.cards.startingUnits, fallback);
        public static List<string> StartingPowerups(string[] fallback) => Starting(LiveOps.Data.cards.startingPowerups, fallback);
        public static int StartingCopies => LiveOps.HasConfig ? Mathf.Max(0, LiveOps.Data.cards.startingCopies) : 0;

        private static List<string> Starting(List<string> cfg, string[] fallback)
        {
            if (LiveOps.HasConfig && cfg != null && cfg.Count > 0) return new List<string>(cfg);
            return new List<string>(fallback);
        }

        // ---------------------------- Offer packages ----------------------------

        private const string OFFER_BOUGHT = "KoS_Offer_Bought_";

        public static bool OfferBought(string id) => PlayerPrefs.GetInt(OFFER_BOUGHT + id, 0) == 1;

        public static void MarkOfferBought(string id)
        {
            PlayerPrefs.SetInt(OFFER_BOUGHT + id, 1);
            PlayerPrefs.Save();
        }

        /// <summary>Offers this player should see now (on, in its time window, matching its target group).</summary>
        public static List<LiveOpsOffer> VisibleOffers()
        {
            var list = new List<LiveOpsOffer>();
            if (!LiveOps.HasConfig || !LiveOps.Data.flags.offers) return list;
            var now = DateTime.UtcNow;
            foreach (var o in LiveOps.Data.offers)
            {
                if (o == null || string.IsNullOrEmpty(o.id) || !o.IsActive(now)) continue;
                if (!o.repeatable && OfferBought(o.id)) continue;
                if (o.target == "new" && o.newPlayerDays > 0 && (now - LiveOps.FirstLaunchUtc).TotalDays > o.newPlayerDays) continue;
                if (o.target == "lowCoins" && o.lowCoinsBelow > 0 && PlayerWallet.Coins >= o.lowCoinsBelow) continue;
                // Real-money offers need a store product and real-money purchases switched on.
                if (o.priceType == "real" && (!Siege.Shop.KoSIAP.RealMoneyEnabled || !Siege.Shop.KoSIAP.HasProduct(o.productId))) continue;
                list.Add(ResolvedFor(o));
            }
            return list;
        }

        /// <summary>The offer as this player sees it now, or null if the offer isn't available.</summary>
        public static LiveOpsOffer FindOffer(string id)
        {
            foreach (var o in LiveOps.Data.offers) if (o != null && o.id == id) return ResolvedFor(o);
            return null;
        }

        public const int MaxBackupCards = 7;

        /// <summary>
        /// The offer with the card this player should get. The main card is tried first, then the
        /// backup cards in order. A card fits when it is unlocked by trophies and not owned yet.
        /// If no card fits, the offer is returned without a card (same price, coins and gems).
        /// Keeps the offer's id, so purchases and one-time tracking are unchanged.
        /// </summary>
        public static LiveOpsOffer ResolvedFor(LiveOpsOffer parent)
        {
            if (parent.cards == null || parent.cards.Count == 0) return WithCards(parent, null);
            if (CardsFit(parent.cards)) return WithCards(parent, parent.cards);
            if (parent.backupCards != null)
            {
                int n = 0;
                foreach (var b in parent.backupCards)
                {
                    if (n++ >= MaxBackupCards) break;
                    if (b == null || string.IsNullOrEmpty(b.cardId)) continue;
                    var one = new List<LiveOpsCardGrant> { b };
                    if (CardsFit(one)) return WithCards(parent, one);
                }
            }
            return WithCards(parent, null);
        }

        private static LiveOpsOffer WithCards(LiveOpsOffer parent, List<LiveOpsCardGrant> cards)
        {
            var c = JsonUtility.FromJson<LiveOpsOffer>(JsonUtility.ToJson(parent));
            c.cards = cards != null ? new List<LiveOpsCardGrant>(cards) : new List<LiveOpsCardGrant>();
            c.backupCards = new List<LiveOpsCardGrant>();
            return c;
        }

        /// <summary>True when every card is unlocked by trophies and not owned yet.</summary>
        private static bool CardsFit(List<LiveOpsCardGrant> cards)
        {
            var inv = Siege.Cards.CardInventoryManager.Instance;
            bool any = false;
            foreach (var cg in cards)
            {
                if (cg == null || string.IsNullOrEmpty(cg.cardId)) continue;
                any = true;
                bool owned = inv != null && inv.HasCard(cg.cardId);
                // IsUnlocked is also true for owned cards, so "unlocked and not owned" is the rule.
                if (owned || !Siege.Cards.CardUnlocks.IsUnlocked(cg.cardId)) return false;
            }
            return any;
        }

        // ---------------------------- Util ----------------------------

        public static T ParseEnum<T>(string value, T fallback) where T : struct
        {
            if (string.IsNullOrEmpty(value)) return fallback;
            return Enum.TryParse(value, true, out T parsed) ? parsed : fallback;
        }
    }
}
