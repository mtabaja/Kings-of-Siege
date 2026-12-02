using DG.Tweening;
using Siege.Cards;
using Siege.CardsScreen;
using Siege.League;
using Siege.Profile;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Siege.SmartReturn
{
    /// <summary>
    /// Runs once when the MainMenu scene loads. Shows at most one return popup,
    /// chosen by SmartReturnRules, built with the Cards screen's own UI (hero card, rarity panel,
    /// 3D buttons), and routes the button straight to the matching screen.
    /// </summary>
    public static class SmartReturnPopupHost
    {
        private const float MenuSettleDelay = 0.9f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void OnSceneLoaded()
        {
            if (SceneManager.GetActiveScene().name != "MainMenu") return;

            var type = SmartReturnRules.Evaluate();
            if (type == ReturnPopupType.None) return;
            // Let the menu finish its own entrance before the popup lands on top.
            DOVirtual.DelayedCall(MenuSettleDelay, () => ShowPreview(type), true);
        }

        /// <summary>Shows one popup with the real content and routing. Used by the menu and the editor preview.</summary>
        public static void ShowPreview(ReturnPopupType type)
        {
            if (!Application.isPlaying) return;   // never build popup objects into the edit-mode scene
            var cards = CardsScreenController.Instance;
            var inv = CardInventoryManager.Instance;
            if (inv != null) inv.EnsureLoaded();
            var art = Resources.Load<SmartReturnArt>("SmartReturn/SmartReturnArt");

            string cardId = null, tag, title, body, button;
            Sprite icon = null;
            Color accent;
            bool gold = false, flip = false;
            System.Action go;

            switch (type)
            {
                case ReturnPopupType.CardUpgrade:
                {
                    cardId = FindUpgradeableCardId(inv) ?? FirstOwnedCardId(inv);
                    var def = DefOf(inv, cardId);
                    var entry = inv != null && cardId != null ? inv.GetEntry(cardId) : null;
                    int lvl = entry != null ? entry.level : 1;
                    string name = def != null ? def.displayName : "Your card";
                    tag = "UPGRADE READY";
                    title = name + " can reach Level " + (lvl + 1) + "!";
                    body = "You have enough cards and coins. Level it up to make it stronger in battle.";
                    button = "Upgrade";
                    gold = true;
                    accent = new Color(0.62f, 1f, 0.42f);
                    string id = cardId;
                    go = () => { if (cards != null) cards.OpenCardDetail(id); else OpenScreen("Cards"); };
                    break;
                }
                case ReturnPopupType.NewCard:
                {
                    cardId = SmartReturnRules.FindNewCardId() ?? FirstOwnedCardId(inv);
                    var def = DefOf(inv, cardId);
                    string name = def != null ? def.displayName : "A new card";
                    tag = "NEW CARD";
                    title = "New Card Unlocked!";
                    body = name + " joined your collection. Put it in your battle deck!";
                    button = "Use in Deck";
                    flip = true;
                    accent = new Color(0.98f, 0.45f, 0.95f);
                    string id = cardId;
                    go = () =>
                    {
                        SmartReturnRules.MarkCardSeen(id);
                        if (cards != null) cards.OpenAndPlaceCard(id); else OpenScreen("Deck");
                    };
                    break;
                }
                case ReturnPopupType.ChestReady:
                    icon = art != null ? art.chest : null;
                    tag = "CHEST READY";
                    title = "Your chest is ready!";
                    body = "The timer has finished. Open it now to grab your rewards.";
                    button = "Open";
                    gold = true;
                    accent = new Color(1f, 0.80f, 0.22f);
                    go = () => OpenScreen("Chests");
                    break;

                case ReturnPopupType.LeagueReward:
                {
                    var info = LeagueSystem.Get(PlayerProfileData.Trophies);
                    icon = art != null ? art.LeagueBadge(info.leagueIndex) : null;
                    tag = info.league.ToUpperInvariant() + " LEAGUE";
                    title = "New League Reached!";
                    body = "You climbed to " + info.league + ". Claim your reward on the Kingdom Road.";
                    button = "Claim";
                    gold = true;
                    accent = new Color(0.30f, 0.62f, 1f);
                    go = () => OpenScreen("KingdomRoad");
                    break;
                }
                default:
                    icon = art != null ? art.IconFor(ReturnPopupType.Nudge) : null;
                    tag = "DAILY DEAL";
                    title = "Fresh offers in the Shop";
                    body = "Today's deals refresh every 24 hours. Take a look before they're gone!";
                    button = "Visit Shop";
                    accent = new Color(0.20f, 0.72f, 1f);
                    go = () => OpenScreen("Shop");
                    break;
            }

            if (KoSAudio.HasLibrary("reward_pop")) KoSAudio.Play2D("reward_pop", 0.8f);

            System.Action onPrimary = () =>
            {
                SmartReturnNavigation.Request(type.ToString());
                go();
            };
            System.Action onClosed = () =>
            {
                if (type == ReturnPopupType.NewCard) SmartReturnRules.MarkCardSeen(cardId);
            };

            if (cards != null && cards.ShowReturnPopup(cardId, icon, accent, tag, title, body, button, gold, flip, onPrimary, onClosed))
                return;

            // Fallback (no Cards screen in this scene): the simple built-in popup.
            SmartReturnPopupView.OnAction -= LegacyRoute;
            SmartReturnPopupView.OnAction += LegacyRoute;
            pendingPrimary = onPrimary;
            SmartReturnPopupView.Show(type, title, body, button, SmartReturnPopupView.Target.Cards);
        }

        private static System.Action pendingPrimary;
        private static void LegacyRoute(ReturnPopupType type, string _)
        {
            var a = pendingPrimary;
            pendingPrimary = null;
            a?.Invoke();
        }

        private static CardDefinition DefOf(CardInventoryManager inv, string id)
        {
            if (inv == null || inv.Library == null || string.IsNullOrEmpty(id)) return null;
            return inv.Library.GetCard(id);
        }

        private static string FindUpgradeableCardId(CardInventoryManager inv)
        {
            if (inv == null) return null;
            foreach (var e in inv.GetFoundCards())
            {
                if (e == null || string.IsNullOrEmpty(e.cardId)) continue;
                if (inv.CanUpgradeCard(e.cardId, out _, out _, out _)) return e.cardId;
            }
            return null;
        }

        private static string FirstOwnedCardId(CardInventoryManager inv)
        {
            if (inv == null) return null;
            foreach (var e in inv.GetFoundCards())
                if (e != null && !string.IsNullOrEmpty(e.cardId)) return e.cardId;
            return null;
        }

        /// <summary>Opens the real screen for a popup button, using the existing menu controllers.</summary>
        private static void OpenScreen(string targetScreen)
        {
            switch (targetScreen)
            {
                case "Cards":
                case "Deck":
                    var cards = CardsScreenController.Instance;
                    if (cards != null) cards.Open();
                    break;

                case "Chests":
                    var chests = Siege.Chests.ChestSystemController.Instance;
                    if (chests != null) chests.OpenChestsMenu();
                    break;

                case "KingdomRoad":
                    var road = Object.FindFirstObjectByType<Siege.KingdomRoad.KingdomRoadManager>();
                    if (road != null) road.Open();
                    break;

                case "Shop":
                    var shop = Siege.Shop.ShopController.Instance;
                    if (shop != null) shop.Open();
                    break;
            }
        }
    }

    /// <summary>Broadcast when a return popup's button is pressed (type name), for anything else that wants to react.</summary>
    public static class SmartReturnNavigation
    {
        public static event System.Action<string> OnRequest;
        public static void Request(string screen) => OnRequest?.Invoke(screen);
    }
}
