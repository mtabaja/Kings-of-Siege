using System;
using Siege.LiveOps;
using UnityEngine;

namespace Siege.Chests
{
    /// <summary>
    /// Rewarded ads on chests:
    ///  - RV_Chest_5_Unlock: every 2nd chest (AdEveryNth), once its timer has finished, opens after a short ad.
    ///    Never locks the chest: if no ad may or can play, it opens for free.
    ///  - RV_Chest_Speed: up to 5 times a day, tapping an unlocking chest offers an ad that doubles its speed
    ///    (the remaining time is halved).
    /// </summary>
    public static class KoSChestAds
    {
        private const string OpenedKey = "KoS_Chests_OpenedCount";
        public const int AdEveryNth = 2;

        public static int OpenedCount => PlayerPrefs.GetInt(OpenedKey, 0);

        /// <summary>True when the next chest the player opens is a 5th one.</summary>
        public static bool NextIsAdChest => (OpenedCount + 1) % AdEveryNth == 0;

        /// <summary>True when the Ready button should say "Watch Ad" (5th chest and an ad can play).</summary>
        public static bool ReadyNeedsAd => NextIsAdChest && KoSAds.GateWillShowAd(KoSAdUnits.Chest5Unlock);

        /// <summary>Called when a chest actually starts opening.</summary>
        public static void MarkOpened()
        {
            PlayerPrefs.SetInt(OpenedKey, OpenedCount + 1);
            PlayerPrefs.Save();
        }

        /// <summary>Ready chest tapped: opens it, with the ad first when it is a 5th chest.</summary>
        public static void Open(ChestSlotUI slot)
        {
            var ctl = ChestSystemController.Instance;
            if (ctl == null || slot == null) return;
            string placement = KoSAdUnits.Chest5Unlock;
            if (!ReadyNeedsAd) { ctl.StartChestOpening(slot); return; }

            KoSAds.Prepare(placement);
            Sprite icon = slot.Config != null ? slot.Config.closedSprite : null;
            string count = Ordinal(OpenedCount + 1) + " chest";
            KoSAdOffers.Show(icon, KoSAdOffers.Gold, "BONUS CHEST", slot.Type + " Chest",
                "This is your " + count + "! Every " + Ordinal(AdEveryNth) + " chest opens with a short ad. Watch it and open your chest right away.",
                () => KoSAds.Gate(placement,
                    () => { if (slot != null && slot.CurrentState == ChestSlotState.Ready) ctl.StartChestOpening(slot); },
                    msg => AdPromptUI.Toast(msg)),
                null, "WATCH & OPEN");
        }

        /// <summary>Unlocking chest tapped: offers the once-a-day 2x speed ad.</summary>
        public static void OfferSpeedUp(ChestSlotUI slot)
        {
            if (slot == null || slot.CurrentState != ChestSlotState.Unlocking) return;
            string placement = KoSAdUnits.ChestSpeed;
            string left = slot.GetCountdownText();
            string block = KoSAds.BlockReason(placement);
            if (block != null)
            {
                AdPromptUI.Toast(KoSAds.RemainingToday(placement) == 0
                    ? "No speed-ups left today. Opens in " + left
                    : "Opens in " + left);
                return;
            }

            KoSAds.Prepare(placement);
            TimeSpan remaining = slot.UnlockEndTime - DateTime.UtcNow;
            string after = Format(TimeSpan.FromSeconds(Math.Max(0, remaining.TotalSeconds * 0.5)));
            Sprite icon = slot.Config != null ? slot.Config.closedSprite : null;
            KoSAdOffers.Show(icon, KoSAdOffers.Blue, "2X SPEED", "Speed Up Chest",
                "Watch a short ad to make this chest open twice as fast.\nTime left: " + left + "   After the ad: " + after + "\n" + (KoSAds.RemainingToday(placement) > 0 ? KoSAds.RemainingToday(placement) + " left today." : ""),
                () => KoSAds.Show(placement, () => { if (slot != null) slot.ApplySpeedUp(); }, msg => AdPromptUI.Toast(msg)),
                null, "WATCH AD");
        }

        private static string Ordinal(int n)
        {
            int t = n % 100;
            if (t >= 11 && t <= 13) return n + "th";
            switch (n % 10) { case 1: return n + "st"; case 2: return n + "nd"; case 3: return n + "rd"; default: return n + "th"; }
        }

        private static string Format(TimeSpan t)
        {
            if (t.TotalHours >= 1) return $"{(int)t.TotalHours:D2}:{t.Minutes:D2}:{t.Seconds:D2}";
            return $"{t.Minutes:D2}:{t.Seconds:D2}";
        }
    }
}
