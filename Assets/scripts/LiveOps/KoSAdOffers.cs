using System;
using UnityEngine;
using UnityEngine.UI;

namespace Siege.LiveOps
{
    /// <summary>
    /// The popup every menu-side rewarded ad uses (chests, missions). It is the Cards screen's premium popup
    /// (same one as the Smart Return popups), raised above whatever page opened it, with an "AD" tag
    /// and a WATCH AD button. Falls back to the simple AdPromptUI card outside the main menu.
    /// </summary>
    public static class KoSAdOffers
    {
        public static readonly Color Green = new Color(0.30f, 0.85f, 0.35f, 1f);
        public static readonly Color Gold = new Color(1f, 0.78f, 0.25f, 1f);
        public static readonly Color Blue = new Color(0.30f, 0.65f, 1f, 1f);

        private const int PopupSortingOrder = 30000;   // above every menu page; the ad toast canvas is 32000

        /// <summary>
        /// Shows an ad offer. onWatch runs when the player taps WATCH AD (the popup closes first);
        /// onClosed when they dismiss it.
        /// </summary>
        public static void Show(Sprite icon, Color accent, string tag, string title, string body,
            Action onWatch, Action onClosed = null, string button = "WATCH AD")
        {
            var cards = Siege.CardsScreen.CardsScreenController.Instance;
            if (cards != null && cards.ShowReturnPopup(null, icon, accent, tag, title, body, button, false, false, onWatch, onClosed))
            {
                RaiseAboveEverything(cards.ReturnPopupRoot);
                return;
            }
            AdPromptUI.AskReward(title, body, tag, "", button, "NO THANKS", onWatch);
        }

        private static void RaiseAboveEverything(RectTransform root)
        {
            if (root == null) return;
            var c = root.GetComponent<Canvas>();
            if (c == null) c = root.gameObject.AddComponent<Canvas>();
            c.overrideSorting = true;
            c.sortingOrder = PopupSortingOrder;
            if (root.GetComponent<GraphicRaycaster>() == null) root.gameObject.AddComponent<GraphicRaycaster>();
        }
    }
}
