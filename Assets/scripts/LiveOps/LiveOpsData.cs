using System;
using System.Collections.Generic;

namespace Siege.LiveOps
{
    // Mirrors liveops.json written by the admin panel (AdminPanel/seed/liveops.seed.json).
    // JsonUtility needs [Serializable] classes with public fields named exactly like the JSON keys.
    // Unknown keys are ignored and missing keys keep the defaults below, so older configs still load.

    [Serializable]
    public class LiveOpsData
    {
        public int schema;
        public int version;
        public string publishedAt = "";
        public LiveOpsFlags flags = new LiveOpsFlags();
        public List<LiveOpsMission> missions = new List<LiveOpsMission>();
        public LiveOpsStore store = new LiveOpsStore();
        public LiveOpsCards cards = new LiveOpsCards();
        public List<LiveOpsDailyReward> dailyRewards = new List<LiveOpsDailyReward>();
        public List<LiveOpsOffer> offers = new List<LiveOpsOffer>();
        public LiveOpsAds ads = new LiveOpsAds();
        public LiveOpsIap iap = new LiveOpsIap();
        public LiveOpsAi ai = new LiveOpsAi();
    }

    /// <summary>Optional AI opponent tuning ("ai" block). Values of 0 / -1 / an empty preset keep the game defaults.</summary>
    [Serializable]
    public class LiveOpsAi
    {
        public bool enabled;
        public int mediumTrophies;
        public int hardTrophies;
        public int lossStreakToEase;
        public int winStreakToRaise;
        public float harderMatchChance = -1f;
        public bool overrideEasy, overrideMedium, overrideHard; // set true to use the preset below
        public AIDifficultyPreset easy;
        public AIDifficultyPreset medium;
        public AIDifficultyPreset hard;
    }

    [Serializable]
    public class LiveOpsFlags
    {
        public bool store = true;
        public bool offers = true;
        public bool ads = true;
        public bool missions = true;
        public bool dailyRewards = true;
        public bool continueStreakOnMiss;
    }

    /// <summary>Shared by everything that can be switched on/off or scheduled.</summary>
    [Serializable]
    public class LiveOpsScheduled
    {
        public string id = "";
        public bool enabled = true;
        public string startsAt = "";
        public string endsAt = "";

        public bool IsActive(DateTime utcNow)
        {
            if (!enabled) return false;
            if (LiveOps.TryParseUtc(startsAt, out var s) && utcNow < s) return false;
            if (LiveOps.TryParseUtc(endsAt, out var e) && utcNow >= e) return false;
            return true;
        }
    }

    [Serializable]
    public class LiveOpsMission : LiveOpsScheduled
    {
        public string goal = "";
        public string type = "daily";        // daily | weekly | achievement
        public string stat = "wins";         // matches | wins | draws | threeStarWins | trophiesGained | towersDestroyed | basesDestroyed
        public int target = 1;
        public string difficulty = "easy";   // easy | medium | hard
        public int coinReward;
        public int gemReward;
        public string chest = "";
        public bool adDouble;
    }

    [Serializable]
    public class LiveOpsAdItem : LiveOpsScheduled
    {
        public bool adUnlock;
        public string adPlacement = "";
        public int adDailyCap;
    }

    [Serializable]
    public class LiveOpsDailyOffer : LiveOpsAdItem
    {
        public string title = "";
        public string kind = "silverChest";  // silverChest | goldChest | coins
        public int amount = 1;
        public int gemPrice;
    }

    [Serializable]
    public class LiveOpsCardOffer : LiveOpsAdItem
    {
        public string cardId = "";           // empty = rotate daily
        public int copies = 3;
        public int unlockPrice;              // gems when the player doesn't own the card yet
        public int copiesPrice;              // gems when they already own it (copies for upgrades)
    }

    [Serializable]
    public class LiveOpsCoinPack : LiveOpsAdItem
    {
        public int amount;
        public int gemPrice;
        public string badge = "";
    }

    [Serializable]
    public class LiveOpsGemPack : LiveOpsAdItem
    {
        public int amount;
        public string productId = "";        // key in iap.products (sets the real price)
        public string priceLabel = "";       // old configs only; the store price is shown instead
        public string badge = "";
    }

    [Serializable]
    public class LiveOpsStore
    {
        public float refreshHours = 24f;
        public List<LiveOpsDailyOffer> dailyOffers = new List<LiveOpsDailyOffer>();
        public List<LiveOpsCardOffer> cardOffers = new List<LiveOpsCardOffer>();
        public List<LiveOpsCoinPack> coinPacks = new List<LiveOpsCoinPack>();
        public List<LiveOpsGemPack> gemPacks = new List<LiveOpsGemPack>();
    }

    [Serializable]
    public class LiveOpsLockedCard
    {
        public string cardId = "";
        public string reason = "event";
    }

    [Serializable]
    public class LiveOpsCards
    {
        public List<string> startingUnits = new List<string>();
        public List<string> startingPowerups = new List<string>();
        public int startingCopies;
        public List<LiveOpsLockedCard> locked = new List<LiveOpsLockedCard>();
    }

    [Serializable]
    public class LiveOpsDailyReward
    {
        public int day;
        public string kind = "coins";        // coins | gems | chestKey | silverChest | goldChest
        public int amount = 1;
        public int bonusGems;
        public string label = "";
    }

    [Serializable]
    public class LiveOpsCardGrant
    {
        public string cardId = "";
        public int copies = 1;
    }

    [Serializable]
    public class LiveOpsOffer : LiveOpsScheduled
    {
        public string title = "";
        public string badge = "";
        public int coins;
        public int gems;
        public int silverChests;
        public int goldChests;
        public List<LiveOpsCardGrant> cards = new List<LiveOpsCardGrant>();
        public string priceType = "gems";    // gems | real | ad | free
        public int gemPrice;
        public string priceLabel = "";
        public string productId = "";        // priceType "real": key in iap.products
        public string target = "all";        // all | new | lowCoins
        public int newPlayerDays;
        public int lowCoinsBelow;
        public bool repeatable;

        // Up to 7 backup cards, tried in order when the card in `cards` doesn't fit the player.
        // A card fits when it is unlocked by trophies and not owned yet. If none fits, the offer
        // is shown without a card (same price, coins and gems).
        public List<LiveOpsCardGrant> backupCards = new List<LiveOpsCardGrant>();
    }

    /// <summary>A real-money product. Create it as a Consumable in App Store Connect and Google Play Console.</summary>
    [Serializable]
    public class LiveOpsIapProduct
    {
        public string id = "";               // key used by gem packs and offers, e.g. "basic"
        public bool enabled = true;
        public string iosId = "";            // App Store product id
        public string androidId = "";        // Google Play product id (empty = same as iosId)
        public string fallbackPrice = "";    // shown until the store returns the real localized price
        public string note = "";
    }

    [Serializable]
    public class LiveOpsIap
    {
        public bool enabled = true;          // off = real-money gem packs and offers are hidden
        public List<LiveOpsIapProduct> products = new List<LiveOpsIapProduct>();
    }

    [Serializable]
    public class LiveOpsAdNetwork
    {
        public string provider = "admob";     // none | unityads | admob
        public string androidAppId = "";
        public string iosAppId = "";
        public string androidRewardedUnit = "";
        public string iosRewardedUnit = "";
    }

    [Serializable]
    public class LiveOpsAdPlacement
    {
        public string id = "";
        public bool enabled = true;
        public string where = "";
        public string label = "";
        public int cooldownMin;
        public int dailyCap;
        public string androidUnit = "";      // optional AdMob unit override (KoSAdUnits has the defaults)
        public string iosUnit = "";
    }

    [Serializable]
    public class LiveOpsAds
    {
        public bool kill;
        public bool testMode = true;
        public int globalCooldownSec = 0;
        public int firstSessionGraceMin = 1;    // no ads in the first N minutes after install
        public int postMatchCooldownSec = 10;   // no ads for N seconds after a battle ends
        public LiveOpsAdNetwork network = new LiveOpsAdNetwork();
        public List<LiveOpsAdPlacement> placements = new List<LiveOpsAdPlacement>();
    }
}
