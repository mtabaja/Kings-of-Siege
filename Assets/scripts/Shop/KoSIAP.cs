using System;
using System.Collections.Generic;
using Siege.LiveOps;
using LO = Siege.LiveOps.LiveOps;
using UnityEngine;
using UnityEngine.Purchasing;

namespace Siege.Shop
{
    /// <summary>
    /// Real-money purchases (Google Play Billing on Android, StoreKit on iOS) through Unity IAP 5.
    ///
    /// Everything is driven by the live-ops config (admin panel > In-app products):
    ///  - iap.products: a catalog of store products. Each has a key ("basic"), an App Store id and a
    ///    Google Play id (empty = same as the App Store id). Prices are set in the stores; the game shows
    ///    the store's localized price and only falls back to fallbackPrice until the store answers.
    ///  - store.gemPacks[].productId and offers[].productId (priceType "real") point at a catalog key.
    ///    The reward (gems or bundle contents) comes from the pack/offer, so it can change any time.
    ///
    /// Purchase flow: Buy() saves what the player tapped (an "intent") and opens the store sheet.
    /// When the store reports the payment, the reward is granted, the transaction id is remembered
    /// (no double grants, also after a restart) and only then the purchase is confirmed with the store.
    /// If the app dies mid-purchase, the store re-delivers it on the next launch and it is granted then.
    /// </summary>
    public static class KoSIAP
    {
        // Built-in catalog, used until a live-ops config with an iap section arrives.
        public struct DefaultPack { public string key; public int gems; public string price; public string badge; }
        public static readonly DefaultPack[] DefaultGemPacks =
        {
            new DefaultPack { key = "basic",  gems = 100,  price = "$0.99", badge = "" },
            new DefaultPack { key = "silver", gems = 750,  price = "$4.99", badge = "Popular" },
            new DefaultPack { key = "gold",   gems = 2000, price = "$9.99", badge = "Best value" },
        };
        private static readonly string[,] DefaultProducts =
        {
            { "basic",  "com.kingsofsiege.basic",  "$0.99" },
            { "silver", "com.kingsofsiege.silver", "$4.99" },
            { "gold",   "com.kingsofsiege.gold",   "$9.99" },
            { "bundle_small",  "com.kingsofsiege.bundle_small",  "$1.99" },
            { "bundle_medium", "com.kingsofsiege.bundle_medium", "$4.99" },
            { "bundle_large",  "com.kingsofsiege.bundle_large",  "$19.99" },
        };

        private const string GRANTED_KEY = "KoS_IAP_Granted";   // cloud-synced (KoS_ prefix): no double grants across devices
        private const string INTENTS_KEY = "KoSIAP_Intents";    // device only
        private const int GRANTED_KEEP = 300;

        /// <summary>Store prices arrived or changed (refresh price labels).</summary>
        public static event Action PricesChanged;
        /// <summary>A purchase was granted: (productKey, kind "gems"/"offer", itemId).</summary>
        public static event Action<string, string, string> OnGranted;

        /// <summary>
        /// Grants a bundle bought with real money. Set by ShopController (it owns chest rolls and card grants).
        /// Returns false if it can't grant right now; the purchase then stays pending and is retried later.
        /// </summary>
        public static Func<LiveOpsOffer, bool> OfferGrantHandler
        {
            get => offerGrantHandler;
            set { offerGrantHandler = value; if (value != null) RetryPending(); }
        }
        private static Func<LiveOpsOffer, bool> offerGrantHandler;

        private static StoreController store;
        private static bool connecting, connected;
        private static readonly HashSet<string> fetchedKeys = new HashSet<string>();
        private static readonly Dictionary<string, (Action ok, Action<string> fail)> waiting =
            new Dictionary<string, (Action, Action<string>)>();

        public static bool IsReady => connected && store != null;

        /// <summary>Master switch from the admin panel. Off = real-money gem packs and offers are hidden.</summary>
        public static bool RealMoneyEnabled => LO.Data == null || LO.Data.iap == null || LO.Data.iap.enabled;

        // ───────────────────────── catalog ─────────────────────────

        private struct CatalogItem { public string key, storeId, fallbackPrice; }

        private static List<CatalogItem> Catalog()
        {
            var list = new List<CatalogItem>();
            var cfg = LO.Data != null ? LO.Data.iap : null;
            if (cfg != null && cfg.products != null && cfg.products.Count > 0)
            {
                foreach (var p in cfg.products)
                {
                    if (p == null || !p.enabled || string.IsNullOrEmpty(p.id)) continue;
                    string sid = StoreIdFor(p.iosId, p.androidId);
                    if (!string.IsNullOrEmpty(sid)) list.Add(new CatalogItem { key = p.id, storeId = sid, fallbackPrice = p.fallbackPrice });
                }
                return list;
            }
            for (int i = 0; i < DefaultProducts.GetLength(0); i++)
                list.Add(new CatalogItem { key = DefaultProducts[i, 0], storeId = DefaultProducts[i, 1], fallbackPrice = DefaultProducts[i, 2] });
            return list;
        }

        private static string StoreIdFor(string iosId, string androidId)
        {
#if UNITY_ANDROID
            return string.IsNullOrEmpty(androidId) ? iosId : androidId;
#else
            return string.IsNullOrEmpty(iosId) ? androidId : iosId;
#endif
        }

        /// <summary>The admin panel's fallback price (e.g. "$4.99") for a product key, or "" if unknown.</summary>
        public static string FallbackPrice(string key)
        {
            foreach (var c in Catalog()) if (c.key == key) return c.fallbackPrice ?? "";
            return "";
        }

        public static bool HasProduct(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            foreach (var c in Catalog()) if (c.key == key) return true;
            return false;
        }

        /// <summary>The price to show: the store's localized price, else the catalog fallback, else the given label.</summary>
        public static string PriceFor(string key, string fallback)
        {
            // Editor fake store reports $0.01, so show the admin panel price there.
            if (!Application.isEditor && !string.IsNullOrEmpty(key) && store != null)
            {
                try
                {
                    var p = store.GetProductById(key);
                    var s = p != null && p.metadata != null ? p.metadata.localizedPriceString : null;
                    if (!string.IsNullOrEmpty(s)) return s;
                }
                catch (Exception) { /* store not ready */ }
            }
            foreach (var c in Catalog()) if (c.key == key && !string.IsNullOrEmpty(c.fallbackPrice)) return c.fallbackPrice;
            return string.IsNullOrEmpty(fallback) ? "BUY" : fallback;
        }

        // ───────────────────────── init ─────────────────────────

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoInitialize()
        {
            LO.OnChanged -= OnLiveOpsChanged;
            LO.OnChanged += OnLiveOpsChanged;
            Initialize();
        }

        private static void OnLiveOpsChanged()
        {
            if (connected) FetchCatalogProducts();
            RaisePricesChanged();
        }

        public static async void Initialize()
        {
            if (connected || connecting) return;
            connecting = true;
            try
            {
                try { await Unity.Services.Core.UnityServices.InitializeAsync(); }
                catch (Exception e) { Debug.Log("[KoSIAP] Unity Services init skipped: " + e.Message); }

                if (store == null)
                {
                    store = UnityIAPServices.StoreController();
                    store.OnPurchasePending += HandlePending;
                    store.OnPurchaseFailed += HandleFailed;
                    store.OnPurchaseDeferred += HandleDeferred;
                    store.OnProductsFetched += HandleProductsFetched;
                    store.OnProductsFetchFailed += f => Debug.LogWarning("[KoSIAP] Products not found in the store: " + f.FailureReason + " (" + (f.FailedFetchProducts != null ? f.FailedFetchProducts.Count : 0) + ")");
                    store.OnPurchasesFetchFailed += f => Debug.LogWarning("[KoSIAP] Fetching purchases failed: " + f.Message);
                    store.OnStoreDisconnected += d => { connected = false; Debug.LogWarning("[KoSIAP] Store disconnected: " + d.Message); };
                    store.OnStoreConnected += () => { };
                    store.OnPurchasesFetched += _ => { };   // pending orders still arrive through OnPurchasePending
                    store.ProcessPendingOrdersOnPurchasesFetched(true);
                }
                await store.Connect();
                connected = true;
                Debug.Log("[KoSIAP] Store connected.");
                FetchCatalogProducts();
            }
            catch (Exception e)
            {
                connected = false;
                Debug.LogWarning("[KoSIAP] Store connection failed: " + e.Message);
            }
            finally { connecting = false; }
        }

        private static void FetchCatalogProducts()
        {
            if (store == null) return;
            var defs = new List<ProductDefinition>();
            foreach (var c in Catalog())
            {
                if (fetchedKeys.Contains(c.key + "|" + c.storeId)) continue;
                fetchedKeys.Add(c.key + "|" + c.storeId);
                defs.Add(new ProductDefinition(c.key, c.storeId, ProductType.Consumable));
            }
            if (defs.Count > 0) store.FetchProducts(defs);
        }

        private static void RaisePricesChanged()
        {
            try { PricesChanged?.Invoke(); }
            catch (Exception e) { Debug.LogException(e); }
        }

        private static void HandleProductsFetched(List<Product> products)
        {
            Debug.Log("[KoSIAP] " + (products != null ? products.Count : 0) + " product(s) ready.");
            RaisePricesChanged();
            // Purchases the app never finished (closed during payment, crash, slow card) come back here.
            store.FetchPurchases();
        }

        private static void RetryPending()
        {
            if (IsReady) store.FetchPurchases();
        }

        // ───────────────────────── buying ─────────────────────────

        /// <summary>Buy a gem pack. onGranted runs after the gems were added; onFailed gets a short reason, or null if the player cancelled.</summary>
        public static void BuyGems(string productKey, string packId, int gems, Action onGranted, Action<string> onFailed)
        {
            Buy(new Intent { key = productKey, kind = "gems", itemId = packId, gems = gems }, onGranted, onFailed);
        }

        /// <summary>Buy a real-money offer. The bundle is granted through OfferGrantHandler.</summary>
        public static void BuyOffer(string productKey, LiveOpsOffer offer, Action onGranted, Action<string> onFailed)
        {
            Buy(new Intent { key = productKey, kind = "offer", itemId = offer.id, offerJson = JsonUtility.ToJson(offer) }, onGranted, onFailed);
        }

        private static void Buy(Intent intent, Action onGranted, Action<string> onFailed)
        {
            if (!RealMoneyEnabled) { onFailed?.Invoke("Purchases are paused right now"); return; }
            if (!IsReady)
            {
                Initialize();
                Fail(intent.key, "store_not_ready");
                onFailed?.Invoke("Store is not available. Check your connection and try again.");
                return;
            }
            Product product = null;
            try { product = store.GetProductById(intent.key); } catch (Exception) { }
            if (product == null || !product.availableToPurchase)
            {
                FetchCatalogProducts();
                Fail(intent.key, "not_available");
                onFailed?.Invoke("This item is not available right now");
                return;
            }
            intent.atMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            SaveIntent(intent);
            waiting[intent.key] = (onGranted, onFailed);
            store.PurchaseProduct(product);
        }

        // ───────────────────────── store callbacks ─────────────────────────

        private static void HandlePending(PendingOrder order)
        {
            try { ProcessPending(order); }
            catch (Exception e) { Debug.LogException(e); } // left unconfirmed: the store re-delivers it next launch
        }

        private static void ProcessPending(PendingOrder order)
        {
            if (order == null || order.CartOrdered == null) return;
            string tx = order.Info != null ? order.Info.TransactionID : null;
            foreach (var item in order.CartOrdered.Items())
            {
                var product = item.Product;
                if (product == null || product.definition == null) continue;
                string key = product.definition.id;

                if (!string.IsNullOrEmpty(tx) && IsGranted(tx)) { store.ConfirmPurchase(order); return; }

                if (!ValidateReceipt(order))
                {
                    Fail(key, "receipt_invalid");
                    Callback(key, false, "Purchase could not be verified");
                    return; // left unconfirmed: Google refunds it automatically, Apple keeps it pending
                }

                var intent = TakeIntent(key) ?? IntentFromConfig(key);
                if (intent == null)
                {
                    Debug.LogWarning("[KoSIAP] No pack or offer uses '" + key + "' right now; purchase left pending.");
                    return;
                }

                bool granted;
                if (intent.kind == "offer")
                {
                    var offer = !string.IsNullOrEmpty(intent.offerJson) ? JsonUtility.FromJson<LiveOpsOffer>(intent.offerJson) : LiveOpsBridge.FindOffer(intent.itemId);
                    granted = false;
                    if (offer != null && offerGrantHandler != null)
                    {
                        try { granted = offerGrantHandler(offer); }
                        catch (Exception e)
                        {
                            // The grant started (wallet / cards may already be updated). Treat it as granted so
                            // the store does not re-deliver it and the player is not rewarded twice.
                            Debug.LogException(e);
                            granted = true;
                        }
                    }
                    if (!granted)
                    {
                        SaveIntent(intent); // keep it for the retry when the shop is loaded again
                        Debug.Log("[KoSIAP] Offer '" + intent.itemId + "' waits for the shop to grant it.");
                        return;
                    }
                }
                else
                {
                    PlayerWallet.AddGems(intent.gems);
                    granted = true;
                }

                if (!string.IsNullOrEmpty(tx)) MarkGranted(tx);
                try
                {
                    Siege.Analytics.KoSAnalytics.ShopPurchase("iap_" + intent.itemId, intent.kind == "offer" ? "iap_offer" : "iap_gems", 0,
                        intent.gems, product.definition.storeSpecificId);
                }
                catch (Exception e) { Debug.LogWarning("[KoSIAP] analytics: " + e.Message); }

                store.ConfirmPurchase(order);
                try { OnGranted?.Invoke(key, intent.kind, intent.itemId); } catch (Exception e) { Debug.LogException(e); }
                Callback(key, true, null);
                return; // one product per order
            }
        }

        private static void HandleFailed(FailedOrder failed)
        {
            if (failed == null) return;
            string key = KeyOf(failed.CartOrdered);
            var reason = failed.FailureReason;
            Debug.Log("[KoSIAP] Purchase failed (" + key + "): " + reason + " " + failed.Details);
            if (reason == PurchaseFailureReason.DuplicateTransaction || reason == PurchaseFailureReason.ExistingPurchasePending)
            {
                // An earlier payment for this product is still open: it is granted when the store re-delivers it.
                RetryPending();
                Callback(key, false, "A purchase is still being processed. It will arrive shortly.");
                return;
            }
            TakeIntent(key);
            Fail(key, reason.ToString().ToLowerInvariant());
            bool cancelled = reason == PurchaseFailureReason.UserCancelled || reason == PurchaseFailureReason.OrderCancelled;
            Callback(key, false, cancelled ? null :
                reason == PurchaseFailureReason.ExistingPurchasePending ? "A purchase is still being processed" :
                reason == PurchaseFailureReason.PaymentDeclined ? "Payment was declined" : "Purchase did not go through");
        }

        private static void HandleDeferred(DeferredOrder deferred)
        {
            // Ask to Buy (iOS) or a slow payment method (Android). The intent stays saved: the reward is
            // granted automatically when the store approves it, even after a restart.
            if (deferred == null) return;
            string key = KeyOf(deferred.CartOrdered);
            Callback(key, false, "Payment pending. You'll get it as soon as it's approved.");
        }

        private static string KeyOf(ICart cart)
        {
            if (cart == null) return "";
            foreach (var it in cart.Items()) if (it.Product != null && it.Product.definition != null) return it.Product.definition.id;
            return "";
        }

        private static void Callback(string key, bool ok, string message)
        {
            if (key == null || !waiting.TryGetValue(key, out var cb)) return;
            waiting.Remove(key);
            try { if (ok) cb.ok?.Invoke(); else cb.fail?.Invoke(message); }
            catch (Exception e) { Debug.LogException(e); } // a UI callback must never break the store flow
        }

        // ───────────────────────── intents ─────────────────────────

        [Serializable]
        private class Intent
        {
            public string key;
            public string kind;      // gems | offer
            public string itemId;    // gem pack id or offer id
            public int gems;
            public string offerJson; // snapshot of the offer at purchase time
            public long atMs;
        }

        [Serializable] private class IntentList { public List<Intent> items = new List<Intent>(); }

        private static IntentList LoadIntents()
        {
            try { return JsonUtility.FromJson<IntentList>(PlayerPrefs.GetString(INTENTS_KEY, "")) ?? new IntentList(); }
            catch (Exception) { return new IntentList(); }
        }

        private static void SaveIntent(Intent intent)
        {
            var list = LoadIntents();
            list.items.RemoveAll(i => i == null || i.key == intent.key);
            list.items.Add(intent);
            PlayerPrefs.SetString(INTENTS_KEY, JsonUtility.ToJson(list));
            PlayerPrefs.Save();
        }

        private static Intent TakeIntent(string key)
        {
            var list = LoadIntents();
            var found = list.items.Find(i => i != null && i.key == key);
            if (found == null) return null;
            list.items.Remove(found);
            PlayerPrefs.SetString(INTENTS_KEY, JsonUtility.ToJson(list));
            PlayerPrefs.Save();
            return found;
        }

        /// <summary>No saved intent (other device, reinstall): use what the current config sells with this product.</summary>
        private static Intent IntentFromConfig(string key)
        {
            var d = LO.Data;
            if (d != null && d.store != null)
                foreach (var g in d.store.gemPacks)
                    if (g != null && g.productId == key && g.amount > 0) return new Intent { key = key, kind = "gems", itemId = g.id, gems = g.amount };
            if (d != null)
                foreach (var parent in d.offers)
                    if (parent != null && parent.priceType == "real" && parent.productId == key)
                    {
                        var o = Siege.LiveOps.LiveOpsBridge.ResolvedFor(parent);
                        return new Intent { key = key, kind = "offer", itemId = o.id, offerJson = JsonUtility.ToJson(o) };
                    }
            foreach (var p in DefaultGemPacks)
                if (p.key == key) return new Intent { key = key, kind = "gems", itemId = "default_" + key, gems = p.gems };
            return null;
        }

        // ───────────────────────── bookkeeping ─────────────────────────

        private static bool IsGranted(string tx) =>
            ("," + PlayerPrefs.GetString(GRANTED_KEY, "") + ",").Contains("," + tx + ",");

        private static void MarkGranted(string tx)
        {
            var list = new List<string>(PlayerPrefs.GetString(GRANTED_KEY, "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
            list.Add(tx.Replace(",", "_"));
            if (list.Count > GRANTED_KEEP) list.RemoveRange(0, list.Count - GRANTED_KEEP);
            PlayerPrefs.SetString(GRANTED_KEY, string.Join(",", list));
            PlayerPrefs.Save();
        }

        private static void Fail(string key, string reason)
        {
            try { Siege.Analytics.KoSAnalytics.ShopPurchaseFailed("iap_" + key, reason, 0); }
            catch (Exception e) { Debug.LogWarning("[KoSIAP] analytics: " + e.Message); }
        }

        /// <summary>
        /// Local receipt check. Off until you run Services > In-App Purchasing > Receipt Validation Obfuscator
        /// (it generates GooglePlayTangle / AppleTangle) and add the define KOS_IAP_RECEIPT_VALIDATION.
        /// </summary>
        private static bool ValidateReceipt(PendingOrder order)
        {
#if KOS_IAP_RECEIPT_VALIDATION && !UNITY_EDITOR && (UNITY_ANDROID || UNITY_IOS)
            try
            {
                var validator = new UnityEngine.Purchasing.Security.CrossPlatformValidator(
                    GooglePlayTangle.Data(), AppleTangle.Data(), Application.identifier);
                validator.Validate(order.Info.Receipt);
                return true;
            }
            catch (UnityEngine.Purchasing.Security.IAPSecurityException e)
            {
                Debug.LogWarning("[KoSIAP] Invalid receipt: " + e.Message);
                return false;
            }
#else
            return true;
#endif
        }
    }
}
