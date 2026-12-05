using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DG.Tweening;
using Siege.Cards;
using Siege.Chests;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Siege.Shop
{
    public enum ShopRewardKind { Chest, Coins, CardCopies, GemPack, Bundle }

    [Serializable]
    public class ShopOffer
    {
        public string offerId;
        public string title;
        public ShopRewardKind kind;
        public int gemPrice;              // cost in gems (Chest / Coins / CardCopies)
        public string realMoneyLabel;     // GemPack price label, e.g. "$4.99"
        public int amount;                // coins / gems / card copies
        public ChestType chestType;
        public string cardId;
        public bool limitedDaily;         // one purchase per 24h cycle
        [NonSerialized] public Sprite icon;

        // Live Ops (admin panel) extras
        public int unlockPrice;           // CardCopies: gem price when the player doesn't own the card
        public int copiesPrice;           // CardCopies: gem price when they own it (copies for upgrades)
        public bool adUnlock;             // can also be taken by watching a rewarded ad
        public string adPlacement;
        public int adDailyCap;
        public string tagLabel;           // small ribbon, e.g. "Popular", "NEW"
        public string bundleId;           // Bundle: LiveOpsOffer id
        public string bundlePriceType;    // Bundle: gems | real | ad | free
        public bool repeatable;
        public string iapKey;             // GemPack / real-money Bundle: product key in the live-ops IAP catalog
    }

    /// <summary>Visible-area trim for a sprite with transparent padding (fractions 0..1, Unity UV space).</summary>
    [Serializable]
    public class ShopSpriteTrim
    {
        public Sprite sprite;
        public Rect visible = new Rect(0f, 0f, 1f, 1f);
    }

    /// <summary>
    /// Kings of Siege shop page (Daily Offers, Cards, Coins, Gems).
    /// The whole UI is generated at runtime from the sprites assigned in the inspector
    /// (Kings of Siege > Build Shop Page wires everything), sized from the live canvas so it
    /// fits any portrait resolution. All motion is DOTween.
    ///
    /// Integration (no edits to existing scripts):
    ///  - Currency: PlayerWallet (PlayerCoins / PlayerGems prefs keys).
    ///  - Cards: CardInventoryManager.AddCardCopies.
    ///  - Chests: rolled with the ChestSystemController's ChestConfig (coins range + copies).
    ///  - Bottom nav: listens to the existing "downpanel" tabs (tab 0 = Shop).
    /// </summary>
    public class ShopController : MonoBehaviour
    {
        public static ShopController Instance { get; private set; }

        // ───────────────────────────── Inspector ─────────────────────────────
        [Header("Sprites (auto-assigned by Kings of Siege > Build Shop Page)")]
        public Sprite backgroundSprite;
        public Sprite offerPanelSprite;
        public Sprite cardPanelSprite;
        public Sprite coinPanelSprite;
        public Sprite buyButtonSprite;
        public Sprite plusButtonSprite;
        public Sprite plusGlyphSprite;
        public Sprite chevronSprite;
        public Sprite coinSprite;
        public Sprite gemSprite;
        public Sprite shopIconSprite;
        public Sprite calendarSprite;
        public Sprite cardsIconSprite;
        public Sprite silverChestSprite;
        public Sprite goldChestSprite;
        public Sprite silverChestOpenSprite;
        public Sprite goldChestOpenSprite;
        public Sprite coinStackSprite;
        public Sprite coinBagSprite;
        public Sprite dividerSprite;
        public Sprite circleSprite;
        public Sprite roundedSprite;
        public Sprite popupPanelSprite;
        public Sprite closeSprite;
        public Sprite raysSprite;
        public Sprite glowSprite;
        public Sprite sparkleSprite;
        public TMP_FontAsset font;
        public List<ShopSpriteTrim> spriteTrims = new List<ShopSpriteTrim>();

        [Header("Daily Offers (gem prices)")]
        public int silverChestPrice = 250;
        public int goldChestPrice = 750;
        public int dailyCoinsAmount = 2000;
        public int dailyCoinsPrice = 300;
        [Tooltip("Hours between daily offer refreshes.")]
        public float refreshHours = 24f;

        [Header("Cards (rotate every refresh; day one shows these ids)")]
        public string[] firstCycleCardIds = { "swordsman", "archer", "mace_warrior" };
        public int[] cardOfferCopies = { 3, 3, 4 };
        public int[] cardOfferPrices = { 500, 700, 1000 };
        public CardLibrary cardLibraryOverride;

        [Header("Coins (amount for gem price)")]
        public int[] coinPackAmounts = { 5000, 15000, 50000 };
        public int[] coinPackPrices = { 100, 250, 800 };

        [Header("Gems (real-money packs)")]
        public int[] gemPackAmounts = { 500, 1200, 2500 };
        public string[] gemPackPriceLabels = { "$4.99", "$9.99", "$19.99" };
        [Tooltip("No store/IAP is connected yet: when ON, gem packs are granted straight away after the confirm popup. " +
                 "EDITOR ONLY: real-money gem packs and offers are granted without payment. Device builds always use the real store (KoSIAP).")]
        public bool grantGemPacksWithoutPayment = false;

        [Header("Scene Hooks")]
        [Tooltip("The main menu bottom navigation bar (auto-found by name 'downpanel').")]
        public RectTransform bottomNav;
        public int shopTabIndex = 0;
        public int cardsTabIndex = 1;
        public bool hookBottomNav = true;
        [Tooltip("Tapping the top-bar coin / gem counters on the home screen opens the shop.")]
        public bool hookHomeCurrencyCounters = true;

        [Header("Audio (optional; falls back to the chest system sounds)")]
        public AudioSource audioSource;
        public AudioClip clickSound;
        public AudioClip purchaseSound;
        public AudioClip coinSound;
        public AudioClip errorSound;
        public AudioClip chestOpenSound;

        // ───────────────────────────── Constants ─────────────────────────────
        private const float REF_W = 941f;                  // store reference layout width
        private const string PREF_CYCLE_START = "KoS_Shop_DailyCycleStartUtc";
        private const string PREF_CYCLE_INDEX = "KoS_Shop_DailyCycleIndex";
        private const string PREF_PURCHASED = "KoS_Shop_PurchasedThisCycle";

        private static readonly Color TitleWhite = new Color(1f, 0.98f, 0.92f, 1f);
        private static readonly Color PriceRed = new Color(1f, 0.55f, 0.55f, 1f);
        private static readonly Color SoldGrey = new Color(0.55f, 0.58f, 0.66f, 1f);
        private static readonly Color BadgePurple = new Color(0.56f, 0.22f, 0.86f, 1f);
        // Coin/gem pack cells: tall enough for a top tag row, the title, then the product art.
        private const float PackCellHeight = 304f;
        private static readonly Color BgBlue = new Color(0.07f, 0.17f, 0.47f, 1f);

        // ───────────────────────────── Runtime UI ─────────────────────────────
        private class OfferCellView
        {
            public ShopOffer offer;
            public RectTransform cell;
            public RectTransform visual;
            public CanvasGroup group;
            public Image panel;
            public TextMeshProUGUI title;
            public RectTransform productHolder;
            public Image product;
            public RectTransform rays;
            public Button button;
            public Image buttonImage;
            public ShopPressFeedback buttonFeedback;
            public Image priceGem;
            public TextMeshProUGUI priceText;
            public LayoutElement priceLayout;
            public RectTransform badge;
            public TextMeshProUGUI badgeText;
            public Vector2 productRestPos;
            public RectTransform adButton;
            public TextMeshProUGUI adText;
            public RectTransform tag;
            public TextMeshProUGUI tagText;
            // Bundle hero cards
            public RectTransform shine;
            public RectTransform sticker;
            public List<RectTransform> sparkles;
            public TextMeshProUGUI infoText;
            public string infoFallback;
            public bool hasEnd;
            public DateTime endsUtc;
            // Watch-ad look
            public RectTransform adShineClip;
            public RectTransform adShine;
            public Image adPlay;
            public bool adLook;
        }

        private class SectionView
        {
            public RectTransform row;
            public RectTransform inner;
            public CanvasGroup group;
            public RectTransform icon;
        }

        private RectTransform canvasRect;
        private Canvas rootCanvas;
        private RectTransform pageRoot;
        private CanvasGroup pageGroup;
        private RectTransform headerInner;
        private RectTransform scrollRectRT;
        private ScrollRect scrollRect;
        private RectTransform content;
        private RectTransform popupLayer;

        private TextMeshProUGUI coinText;
        private TextMeshProUGUI gemText;
        private RectTransform coinIconRT;
        private RectTransform gemIconRT;
        private TextMeshProUGUI timerText;

        private SectionView dailySection, cardsSection, coinsSection, gemsSection;
        private LayoutElement gemsBody;
        private RectTransform gemsRow;
        private RectTransform gemsChevron;
        private bool gemsExpanded;
        private float gemsBodyHeight;

        private readonly List<OfferCellView> cells = new List<OfferCellView>();
        private readonly List<SectionView> sections = new List<SectionView>();
        private readonly List<Tween> idleTweens = new List<Tween>();
        private readonly Dictionary<Sprite, Rect> trimLookup = new Dictionary<Sprite, Rect>();

        private Material outlineMaterial;
        private float u = 1f;            // reference px -> canvas units
        private float builtWidth = -1f;
        private bool isOpen;
        private bool isBusy;             // a purchase popup/sequence is running
        private float timerTick;

        private TMP_Text homeCoinText;
        private TMP_Text homeGemText;

        private int shownCoins;
        private int shownGems;
        private int coinDisplayHold;
        private int gemDisplayHold;
        private Tween coinCountTween;
        private Tween gemCountTween;

        // Daily cycle state
        private DateTime cycleStartUtc;
        private int cycleIndex;
        private readonly HashSet<string> purchased = new HashSet<string>();

        public bool IsOpen => isOpen;

        // ═════════════════════════════ Lifecycle ═════════════════════════════

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;

            PlayerWallet.EnsureSeeded();
            ApplyLiveOpsFields();
            Siege.LiveOps.LiveOps.OnChanged += OnLiveOpsChanged;
            KoSIAP.PricesChanged += OnStorePricesChanged;
            KoSIAP.OfferGrantHandler = GrantOfferFromStore;
            LoadDailyState();

            rootCanvas = GetComponentInParent<Canvas>();
            if (rootCanvas != null) rootCanvas = rootCanvas.rootCanvas;
            canvasRect = rootCanvas != null ? rootCanvas.transform as RectTransform : transform.parent as RectTransform;

            if (audioSource == null) audioSource = GetComponent<AudioSource>();
            if (audioSource == null)
            {
                audioSource = gameObject.AddComponent<AudioSource>();
                audioSource.playOnAwake = false;
            }

            foreach (var t in spriteTrims)
                if (t != null && t.sprite != null && !trimLookup.ContainsKey(t.sprite)) trimLookup.Add(t.sprite, t.visible);
        }

        private void OnEnable()
        {
            PlayerWallet.OnCoinsChanged += HandleCoinsChanged;
            PlayerWallet.OnGemsChanged += HandleGemsChanged;
        }

        private void OnDisable()
        {
            PlayerWallet.OnCoinsChanged -= HandleCoinsChanged;
            PlayerWallet.OnGemsChanged -= HandleGemsChanged;
        }

        private void Start()
        {
            shownCoins = PlayerWallet.Coins;
            shownGems = PlayerWallet.Gems;
            FindHomeCounters();
            SetHomeCounters(shownCoins, shownGems);
            StartCoroutine(HookSceneNextFrame());
        }

        private void OnDestroy()
        {
            Siege.LiveOps.LiveOps.OnChanged -= OnLiveOpsChanged;
            KoSIAP.PricesChanged -= OnStorePricesChanged;
            if (Instance == this) KoSIAP.OfferGrantHandler = null;
            KillIdle();
            coinCountTween?.Kill();
            gemCountTween?.Kill();
            if (popupLayer != null) Destroy(popupLayer.gameObject);
            if (outlineMaterial != null) Destroy(outlineMaterial);
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            CheckStorePurchaseTimeout();
            timerTick -= Time.unscaledDeltaTime;
            if (timerTick > 0f) return;
            timerTick = 0.5f;

            if (CheckCycleElapsed())
            {
                if (pageRoot != null) OnDailyRefresh(isOpen);
            }
            if (isOpen) { UpdateTimerText(); UpdateBundleTimers(); }
        }

        // ═════════════════════════════ Public API ═════════════════════════════

        public void Open() => OpenInternal(null);
        public void OpenAtCoins() => OpenInternal(() => coinsSection);
        public void OpenAtGems() => OpenInternal(() => gemsSection);

        public void Toggle()
        {
            if (isOpen) Close(); else Open();
        }

        public void Close()
        {
            if (!isOpen) return;
            isOpen = false;
            KillIdle();
            if (pageRoot == null) return;

            pageGroup.DOKill();
            pageGroup.interactable = false;
            pageGroup.blocksRaycasts = false;
            pageGroup.DOFade(0f, 0.18f).SetEase(Ease.InQuad).SetUpdate(true)
                .OnComplete(() => { if (!isOpen && pageRoot != null) pageRoot.gameObject.SetActive(false); });
        }

        /// <summary>Plays the gem-pack reward effect. The gems themselves are granted by KoSIAP.</summary>
        public void CompleteGemPackPurchase(string offerId)
        {
            var cell = cells.FirstOrDefault(c => c.offer.offerId == offerId);
            if (cell == null) return;
            GrantGemPack(cell, false); // currency was already granted by KoSIAP
        }

        // ═════════════════════════════ Open / Build ═════════════════════════════

        private void OpenInternal(Func<SectionView> focusSelector)
        {
            if (canvasRect == null) return;
            if (!Siege.LiveOps.LiveOpsBridge.FeatureOn("store"))
            {
                Siege.LiveOps.AdPromptUI.Toast("The store is closed right now");
                return;
            }
            Canvas.ForceUpdateCanvases();

            float w = canvasRect.rect.width;
            if (pageRoot == null || Mathf.Abs(w - builtWidth) > 1f) Build();

            EnsureSiblingBelowNav();
            pageRoot.gameObject.SetActive(true);
            UpdateViewportBottom();
            RefreshCountersInstant();
            RefreshAllCellStates();
            UpdateTimerText();

            bool wasOpen = isOpen;
            isOpen = true;
            SectionView focus = focusSelector != null ? focusSelector() : null;

            pageGroup.DOKill();
            pageGroup.interactable = true;
            pageGroup.blocksRaycasts = true;

            if (!wasOpen)
            {
                if (focus == null) scrollRect.verticalNormalizedPosition = 1f;
                PlayEntrance();
                Sfx(clickSound);
            }
            else
            {
                pageGroup.alpha = 1f;
            }

            if (focus != null) StartCoroutine(FocusSectionRoutine(focus, wasOpen ? 0f : 0.35f));
        }

        private void Build()
        {
            if (pageRoot != null)
            {
                KillTree(pageRoot);
                Destroy(pageRoot.gameObject);
            }
            cells.Clear();
            sections.Clear();
            KillIdle();
            ApplyLiveOpsFields();

            float W = canvasRect.rect.width;
            float H = canvasRect.rect.height;
            float contentW = Mathf.Min(W, H * 0.62f);
            u = contentW / REF_W;
            builtWidth = W;

            if (font == null) font = ResolveFont();
            if (outlineMaterial == null && font != null) outlineMaterial = CreateOutlineMaterial(font);

            // Root
            pageRoot = NewRect("Page", transform);
            Stretch(pageRoot);
            pageGroup = pageRoot.gameObject.AddComponent<CanvasGroup>();

            var solid = pageRoot.gameObject.AddComponent<Image>();
            solid.color = BgBlue;
            solid.raycastTarget = true;   // block clicks to the home screen underneath

            if (backgroundSprite != null)
            {
                var bg = NewImage("Background", pageRoot, backgroundSprite, Color.white, false);
                bg.rectTransform.anchorMin = bg.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
                bg.rectTransform.sizeDelta = new Vector2(W, H);
                var fit = bg.gameObject.AddComponent<AspectRatioFitter>();
                fit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
                fit.aspectRatio = backgroundSprite.rect.width / Mathf.Max(1f, backgroundSprite.rect.height);
            }

            float headerH = 128f * u;
            BuildHeader(headerH, contentW);
            BuildScroll(headerH, W, contentW);

            // Popup layer lives on the root canvas so it covers the bottom nav too.
            if (popupLayer == null)
            {
                popupLayer = NewRect("[ShopPopupLayer]", canvasRect);
                Stretch(popupLayer);
            }

            pageRoot.gameObject.SetActive(false);
        }

        private void BuildHeader(float headerH, float contentW)
        {
            var header = NewRect("Header", pageRoot);
            header.anchorMin = new Vector2(0f, 1f);
            header.anchorMax = new Vector2(1f, 1f);
            header.pivot = new Vector2(0.5f, 1f);
            header.sizeDelta = new Vector2(0f, headerH);
            header.anchoredPosition = Vector2.zero;
            var headerBg = header.gameObject.AddComponent<Image>();
            headerBg.color = new Color(0.03f, 0.08f, 0.28f, 0.55f);
            headerBg.raycastTarget = false;

            headerInner = NewRect("Inner", header);
            headerInner.anchorMin = headerInner.anchorMax = new Vector2(0.5f, 0.5f);
            headerInner.sizeDelta = new Vector2(contentW - 52f * u, headerH);

            var hl = headerInner.gameObject.AddComponent<HorizontalLayoutGroup>();
            hl.childAlignment = TextAnchor.MiddleLeft;
            hl.spacing = 10f * u;
            hl.childControlWidth = hl.childControlHeight = true;
            hl.childForceExpandWidth = hl.childForceExpandHeight = false;

            var shopIcon = NewIcon("ShopIcon", headerInner, shopIconSprite, new Vector2(84f, 72f) * u);
            AddLayout(shopIcon, 84f * u, 72f * u);
            IdleWiggle(shopIcon, 4.5f);

            var shopTitle = NewText("Title", headerInner, "SHOP", 52f * u, TitleWhite, TextAlignmentOptions.MidlineLeft);
            AddLayout(shopTitle.rectTransform, 150f * u, 70f * u);

            AddFlexibleSpacer(headerInner);

            var divider = NewImage("Divider", headerInner, dividerSprite, new Color(1f, 1f, 1f, 0.35f), false);
            AddLayout(divider.rectTransform, 4f * u, 64f * u);

            AddSpacer(headerInner, 6f * u);
            var coinPill = BuildCurrencyPill("Coins", coinSprite, out coinText, out coinIconRT, OpenAtCoinsFromHeader);
            AddLayout(coinPill, 262f * u, 72f * u);

            AddSpacer(headerInner, 4f * u);
            var gemPill = BuildCurrencyPill("Gems", gemSprite, out gemText, out gemIconRT, OpenAtGemsFromHeader);
            AddLayout(gemPill, 240f * u, 72f * u);
        }

        private RectTransform BuildCurrencyPill(string name, Sprite icon, out TextMeshProUGUI valueText,
                                                 out RectTransform iconRT, Action onPlus)
        {
            var pill = NewRect(name + "Pill", headerInner);

            iconRT = NewIcon(name + "Icon", pill, icon, new Vector2(62f, 62f) * u);
            iconRT.anchorMin = iconRT.anchorMax = new Vector2(0f, 0.5f);
            iconRT.anchoredPosition = new Vector2(33f * u, 0f);

            valueText = NewText(name + "Value", pill, "0", 40f * u, Color.white, TextAlignmentOptions.MidlineLeft);
            var vt = valueText.rectTransform;
            vt.anchorMin = new Vector2(0f, 0f);
            vt.anchorMax = new Vector2(1f, 1f);
            vt.offsetMin = new Vector2(70f * u, 0f);
            vt.offsetMax = new Vector2(-56f * u, 0f);
            valueText.enableAutoSizing = true;
            valueText.fontSizeMin = 22f * u;
            valueText.fontSizeMax = 40f * u;

            var plus = NewImage(name + "Plus", pill, plusButtonSprite, Color.white, true);
            var prt = plus.rectTransform;
            prt.anchorMin = prt.anchorMax = new Vector2(1f, 0.5f);
            prt.sizeDelta = new Vector2(50f, 50f) * u;
            prt.anchoredPosition = new Vector2(-26f * u, 0f);
            plus.raycastTarget = true;
            if (plusGlyphSprite != null)
            {
                var glyph = NewImage("Glyph", prt, plusGlyphSprite, Color.white, true);
                glyph.rectTransform.anchorMin = glyph.rectTransform.anchorMax = new Vector2(0.5f, 0.55f);
                glyph.rectTransform.sizeDelta = new Vector2(26f, 26f) * u;
            }
            else
            {
                var t = NewText("Glyph", prt, "+", 40f * u, Color.white, TextAlignmentOptions.Center);
                Stretch(t.rectTransform);
            }
            var btn = plus.gameObject.AddComponent<Button>();
            btn.transition = Selectable.Transition.None;
            plus.gameObject.AddComponent<ShopPressFeedback>();
            btn.onClick.AddListener(() => { Sfx(clickSound); onPlus?.Invoke(); });

            // Gentle attention pulse on the + button
            var pulse = DOTween.Sequence()
                .AppendInterval(2.2f + UnityEngine.Random.value)
                .Append(prt.DOPunchScale(Vector3.one * 0.18f, 0.5f, 6, 0.6f))
                .SetLoops(-1).SetUpdate(true);
            // Owned by the pill (not killed on close) – cheap and keeps the header alive.
            pulse.SetTarget(prt);
            return pill;
        }

        private void BuildScroll(float headerH, float W, float contentW)
        {
            scrollRectRT = NewRect("Scroll", pageRoot);
            Stretch(scrollRectRT);
            scrollRectRT.offsetMax = new Vector2(0f, -headerH);

            scrollRect = scrollRectRT.gameObject.AddComponent<ScrollRect>();
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Elastic;
            scrollRect.elasticity = 0.12f;
            scrollRect.inertia = true;
            scrollRect.decelerationRate = 0.135f;
            scrollRect.scrollSensitivity = 40f * u;

            var viewport = NewRect("Viewport", scrollRectRT);
            Stretch(viewport);
            var vpImg = viewport.gameObject.AddComponent<Image>();
            vpImg.color = new Color(0f, 0f, 0f, 0f);
            vpImg.raycastTarget = true;
            viewport.gameObject.AddComponent<RectMask2D>();
            scrollRect.viewport = viewport;

            content = NewRect("Content", viewport);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.sizeDelta = Vector2.zero;
            content.anchoredPosition = Vector2.zero;
            scrollRect.content = content;

            float side = (W - contentW) * 0.5f + 31f * u;
            var vl = content.gameObject.AddComponent<VerticalLayoutGroup>();
            vl.padding = new RectOffset(Mathf.RoundToInt(side), Mathf.RoundToInt(side),
                                        Mathf.RoundToInt(8f * u), Mathf.RoundToInt(240f * u));
            vl.spacing = 12f * u;
            vl.childAlignment = TextAnchor.UpperCenter;
            vl.childControlWidth = true;
            vl.childControlHeight = true;
            vl.childForceExpandWidth = true;
            vl.childForceExpandHeight = false;
            var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;

            // ── Daily Offers ──
            // Offer packages (admin panel)
            var bundles = Siege.LiveOps.LiveOpsBridge.VisibleOffers();
            if (bundles.Count > 0)
            {
                RectTransform offersSlot;
                BuildSectionHeader("Offers", shopIconSprite != null ? shopIconSprite : calendarSprite, new Vector2(92f, 92f), out offersSlot);
                BuildBundleCards(bundles);
            }

            RectTransform timerSlot;
            dailySection = BuildSectionHeader("Daily Offers", calendarSprite, new Vector2(92f, 92f), out timerSlot);
            timerText = NewText("Timer", timerSlot, "", 28f * u, new Color(0.78f, 0.88f, 1f, 1f), TextAlignmentOptions.MidlineRight);
            Stretch(timerText.rectTransform);
            var dailyRow = BuildRow(274f);
            var lo = Siege.LiveOps.LiveOps.Data;
            bool useCfg = Siege.LiveOps.LiveOps.HasConfig;
            var nowUtc = DateTime.UtcNow;
            if (useCfg && lo.store.dailyOffers.Count > 0)
            {
                var daily = new List<ShopOffer>();
                foreach (var d in lo.store.dailyOffers)
                {
                    if (d == null || !d.IsActive(nowUtc) || daily.Count >= 3) continue;
                    daily.Add(MakeDailyOffer(d));
                }
                // RV_Store_Daily: there is always one free-with-an-ad item in Daily Offers
                if (daily.Count > 0 && !daily.Exists(o => o.adUnlock)) MakeStoreDailyAdOffer(daily[0]);
                foreach (var o in daily) BuildOfferCell(dailyRow, offerPanelSprite, 274f, o);
            }
            else
            {
                // RV_Store_Daily: the Silver Chest is free once a day for watching an ad (or buy it with gems)
                BuildOfferCell(dailyRow, offerPanelSprite, 274f, MakeStoreDailyAdOffer(
                    MakeChestOffer("daily_silver", "Silver Chest", ChestType.Silver, silverChestPrice, silverChestSprite)));
                BuildOfferCell(dailyRow, offerPanelSprite, 274f, MakeChestOffer("daily_gold", "Gold Chest", ChestType.Gold, goldChestPrice, goldChestSprite));
                BuildOfferCell(dailyRow, offerPanelSprite, 274f, new ShopOffer
                {
                    offerId = "daily_coins", title = "Coins x" + dailyCoinsAmount.ToString("N0"), kind = ShopRewardKind.Coins,
                    gemPrice = dailyCoinsPrice, amount = dailyCoinsAmount, limitedDaily = true, icon = coinStackSprite
                });
            }

            // ── Cards ──
            RectTransform cardsSlot;
            cardsSection = BuildSectionHeader("Cards", cardsIconSprite, new Vector2(92f, 92f), out cardsSlot);
            var cardsRow = BuildRow(338f);
            var cardOffers = BuildCardOffersForCycle();
            foreach (var offer in cardOffers) BuildCardCell(cardsRow, offer);

            // ── Coins ──
            RectTransform coinsSlot;
            coinsSection = BuildSectionHeader("Coins", coinStackSprite, new Vector2(92f, 80f), out coinsSlot);
            var coinsRow = BuildRow(PackCellHeight);
            if (Siege.LiveOps.LiveOps.HasConfig && Siege.LiveOps.LiveOps.Data.store.coinPacks.Count > 0)
            {
                int shown = 0;
                foreach (var p in Siege.LiveOps.LiveOps.Data.store.coinPacks)
                {
                    if (p == null || !p.IsActive(DateTime.UtcNow) || shown >= 3) continue;
                    BuildOfferCell(coinsRow, coinPanelSprite, PackCellHeight, new ShopOffer
                    {
                        offerId = p.id, title = p.amount.ToString("N0") + " Coins", kind = ShopRewardKind.Coins,
                        gemPrice = p.gemPrice, amount = p.amount, tagLabel = p.badge,
                        adUnlock = p.adUnlock, adPlacement = p.adPlacement, adDailyCap = p.adDailyCap,
                        icon = shown == 2 && coinBagSprite != null ? coinBagSprite : coinStackSprite
                    }, shown == 0 ? 0.78f : 1f);
                    shown++;
                }
            }
            else for (int i = 0; i < 3 && i < coinPackAmounts.Length; i++)
            {
                BuildOfferCell(coinsRow, coinPanelSprite, PackCellHeight, new ShopOffer
                {
                    offerId = "coins_" + i, title = coinPackAmounts[i].ToString("N0") + " Coins", kind = ShopRewardKind.Coins,
                    gemPrice = SafeGet(coinPackPrices, i, 100), amount = coinPackAmounts[i],
                    icon = i == 2 && coinBagSprite != null ? coinBagSprite : coinStackSprite
                }, i == 0 ? 0.78f : 1f);
            }

            // ── Gems (collapsible) ──
            RectTransform gemsSlot;
            gemsSection = BuildSectionHeader("Gems", gemSprite, new Vector2(84f, 84f), out gemsSlot);
            var chev = NewImage("Chevron", gemsSlot, chevronSprite, Color.white, true);
            gemsChevron = chev.rectTransform;
            gemsChevron.anchorMin = gemsChevron.anchorMax = new Vector2(1f, 0.5f);
            gemsChevron.pivot = new Vector2(0.5f, 0.5f);
            gemsChevron.sizeDelta = new Vector2(40f, 30f) * u;
            gemsChevron.anchoredPosition = new Vector2(-24f * u, 0f);

            // Gems section is always open (no collapse toggle); the chevron is hidden.
            gemsChevron.gameObject.SetActive(false);

            var body = NewRect("GemsBody", content);
            body.gameObject.AddComponent<RectMask2D>();
            gemsBody = body.gameObject.AddComponent<LayoutElement>();
            gemsBodyHeight = (PackCellHeight + 14f) * u;
            gemsBody.minHeight = 0f;
            gemsBody.preferredHeight = gemsBodyHeight;

            gemsRow = NewRect("Row", body);
            gemsRow.anchorMin = new Vector2(0f, 1f);
            gemsRow.anchorMax = new Vector2(1f, 1f);
            gemsRow.pivot = new Vector2(0.5f, 1f);
            gemsRow.sizeDelta = new Vector2(0f, PackCellHeight * u);
            gemsRow.anchoredPosition = new Vector2(0f, -6f * u);
            ConfigureRowLayout(gemsRow);
            // Gem packs are real-money purchases (never ad-unlockable). The admin panel links each pack to an
            // in-app product; configs without that link fall back to the built-in packs (KoSIAP.DefaultGemPacks).
            bool cfgPacks = Siege.LiveOps.LiveOps.HasConfig &&
                            Siege.LiveOps.LiveOps.Data.store.gemPacks.Any(p => p != null && !string.IsNullOrEmpty(p.productId));
            if (!KoSIAP.RealMoneyEnabled) { }
            else if (cfgPacks)
            {
                int shown = 0;
                foreach (var p in Siege.LiveOps.LiveOps.Data.store.gemPacks)
                {
                    if (p == null || !p.IsActive(DateTime.UtcNow) || shown >= 3 || p.amount <= 0 || !KoSIAP.HasProduct(p.productId)) continue;
                    BuildOfferCell(gemsRow, coinPanelSprite, PackCellHeight, new ShopOffer
                    {
                        offerId = p.id, title = p.amount.ToString("N0") + " Gems", kind = ShopRewardKind.GemPack,
                        amount = p.amount, iapKey = p.productId, realMoneyLabel = p.priceLabel, tagLabel = p.badge,
                        adUnlock = false, adPlacement = null, adDailyCap = 0, icon = gemSprite
                    }, 0.62f + 0.19f * shown);
                    shown++;
                }
            }
            else for (int i = 0; i < KoSIAP.DefaultGemPacks.Length && i < 3; i++)
            {
                var d = KoSIAP.DefaultGemPacks[i];
                BuildOfferCell(gemsRow, coinPanelSprite, PackCellHeight, new ShopOffer
                {
                    offerId = "gems_" + i, title = d.gems.ToString("N0") + " Gems", kind = ShopRewardKind.GemPack,
                    amount = d.gems, iapKey = d.key, realMoneyLabel = d.price, tagLabel = d.badge, icon = gemSprite
                }, 0.62f + 0.19f * i);
            }
            gemsExpanded = true;
        }

        private SectionView BuildSectionHeader(string title, Sprite icon, Vector2 iconSize, out RectTransform rightSlot)
        {
            var row = NewRect(title.Replace(" ", "") + "Header", content);
            var le = row.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = 104f * u;
            le.minHeight = 104f * u;

            var inner = NewRect("Inner", row);
            Stretch(inner);
            var group = inner.gameObject.AddComponent<CanvasGroup>();
            var hl = inner.gameObject.AddComponent<HorizontalLayoutGroup>();
            hl.childAlignment = TextAnchor.MiddleLeft;
            hl.spacing = 16f * u;
            hl.padding = new RectOffset(Mathf.RoundToInt(4f * u), 0, Mathf.RoundToInt(8f * u), 0);
            hl.childControlWidth = hl.childControlHeight = true;
            hl.childForceExpandWidth = hl.childForceExpandHeight = false;

            var iconRT = NewIcon("Icon", inner, icon, iconSize * u);
            AddLayout(iconRT, iconSize.x * u, iconSize.y * u);
            IdleWiggle(iconRT, 5f + sections.Count * 0.7f);

            // Left-aligned so the title sits right against its icon (a centered title drifted away from it).
            var t = NewText("Title", inner, title, 58f * u, TitleWhite, TextAlignmentOptions.MidlineLeft);
            AddLayout(t.rectTransform, 430f * u, 80f * u);

            AddFlexibleSpacer(inner);

            rightSlot = NewRect("Right", inner);
            AddLayout(rightSlot, 300f * u, 60f * u);

            var view = new SectionView { row = row, inner = inner, group = group, icon = iconRT };
            sections.Add(view);
            return view;
        }

        private RectTransform BuildRow(float refHeight)
        {
            var row = NewRect("Row", content);
            var le = row.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = refHeight * u;
            le.minHeight = refHeight * u;
            ConfigureRowLayout(row);
            return row;
        }

        private void ConfigureRowLayout(RectTransform row)
        {
            var hl = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            hl.childAlignment = TextAnchor.UpperCenter;
            hl.spacing = 13f * u;
            hl.childControlWidth = hl.childControlHeight = true;
            hl.childForceExpandWidth = hl.childForceExpandHeight = false;
        }

        private OfferCellView CreateCellShell(RectTransform row, Sprite panelSprite, float refHeight, ShopOffer offer)
        {
            var cell = NewRect("Offer_" + offer.offerId, row);
            AddLayout(cell, 284f * u, refHeight * u);

            var visual = NewRect("Visual", cell);
            Stretch(visual);
            var group = visual.gameObject.AddComponent<CanvasGroup>();

            var panel = NewImage("Panel", visual, panelSprite, Color.white, false);
            Stretch(panel.rectTransform);

            var view = new OfferCellView { offer = offer, cell = cell, visual = visual, group = group, panel = panel };
            cells.Add(view);
            return view;
        }

        private void BuildOfferCell(RectTransform row, Sprite panelSprite, float refHeight, ShopOffer offer, float productScale = 1f)
        {
            var v = CreateCellShell(row, panelSprite, refHeight, offer);

            v.title = NewText("Title", v.visual, offer.title, 32f * u, TitleWhite, TextAlignmentOptions.Center);
            var tr = v.title.rectTransform;
            tr.anchorMin = new Vector2(0f, 1f);
            tr.anchorMax = new Vector2(1f, 1f);
            tr.pivot = new Vector2(0.5f, 1f);
            tr.sizeDelta = new Vector2(-20f * u, 46f * u);
            tr.anchoredPosition = new Vector2(0f, -64f * u);
            v.title.enableAutoSizing = true;
            v.title.fontSizeMin = 18f * u;
            v.title.fontSizeMax = 32f * u;

            // Product art area between title and button
            float top = 116f * u;
            float bottom = 84f * u;
            float areaH = refHeight * u - top - bottom;
            v.productHolder = NewRect("ProductHolder", v.visual);
            v.productHolder.anchorMin = v.productHolder.anchorMax = new Vector2(0.5f, 1f);
            v.productHolder.pivot = new Vector2(0.5f, 0.5f);
            v.productHolder.sizeDelta = new Vector2(240f * u, areaH);
            v.productHolder.anchoredPosition = new Vector2(0f, -top - areaH * 0.5f);
            v.productRestPos = v.productHolder.anchoredPosition;

            if (offer.kind == ShopRewardKind.Chest && raysSprite != null)
            {
                var rays = NewImage("Rays", v.productHolder, raysSprite, new Color(1f, 0.93f, 0.6f, 0.28f), true);
                v.rays = rays.rectTransform;
                v.rays.anchorMin = v.rays.anchorMax = new Vector2(0.5f, 0.5f);
                v.rays.sizeDelta = new Vector2(areaH * 1.45f, areaH * 1.45f);
            }

            var productRT = NewIcon("Product", v.productHolder, offer.icon, new Vector2(230f * u, areaH * 1.05f) * productScale);
            productRT.anchorMin = productRT.anchorMax = new Vector2(0.5f, 0.5f);
            v.product = productRT.GetComponentInChildren<Image>();

            BuildBuyButton(v);
        }

        private void BuildCardCell(RectTransform row, ShopOffer offer)
        {
            var v = CreateCellShell(row, cardPanelSprite, 338f, offer);

            // Card art
            v.productHolder = NewRect("ProductHolder", v.visual);
            v.productHolder.anchorMin = v.productHolder.anchorMax = new Vector2(0.5f, 1f);
            v.productHolder.pivot = new Vector2(0.5f, 0.5f);
            v.productHolder.sizeDelta = new Vector2(200f * u, 196f * u);
            v.productHolder.anchoredPosition = new Vector2(0f, -12f * u - 98f * u);
            v.productRestPos = v.productHolder.anchoredPosition;
            var art = NewIcon("Product", v.productHolder, offer.icon, new Vector2(200f, 196f) * u);
            art.anchorMin = art.anchorMax = new Vector2(0.5f, 0.5f);
            v.product = art.GetComponentInChildren<Image>();

            // Copies badge (purple circle, top-left)
            v.badge = NewRect("CopiesBadge", v.visual);
            v.badge.anchorMin = v.badge.anchorMax = new Vector2(0f, 1f);
            v.badge.sizeDelta = new Vector2(64f, 64f) * u;
            v.badge.anchoredPosition = new Vector2(38f * u, -30f * u);
            var ring = NewImage("Ring", v.badge, circleSprite, Color.white, true);
            Stretch(ring.rectTransform);
            var fill = NewImage("Fill", v.badge, circleSprite, BadgePurple, true);
            Stretch(fill.rectTransform, 4f * u, 4f * u, 4f * u, 4f * u);
            v.badgeText = NewText("Count", v.badge, offer.amount.ToString(), 38f * u, Color.white, TextAlignmentOptions.Center);
            Stretch(v.badgeText.rectTransform);

            // Name
            v.title = NewText("Name", v.visual, offer.title, 32f * u, TitleWhite, TextAlignmentOptions.Center);
            var tr = v.title.rectTransform;
            tr.anchorMin = new Vector2(0f, 1f);
            tr.anchorMax = new Vector2(1f, 1f);
            tr.pivot = new Vector2(0.5f, 1f);
            tr.sizeDelta = new Vector2(-16f * u, 44f * u);
            tr.anchoredPosition = new Vector2(0f, -208f * u);
            v.title.enableAutoSizing = true;
            v.title.fontSizeMin = 18f * u;
            v.title.fontSizeMax = 32f * u;

            BuildBuyButton(v);
        }

        private void BuildBuyButton(OfferCellView v)
        {
            v.buttonImage = NewImage("BuyButton", v.visual, buyButtonSprite, Color.white, false);
            var br = v.buttonImage.rectTransform;
            br.anchorMin = br.anchorMax = new Vector2(0.5f, 0f);
            br.pivot = new Vector2(0.5f, 0f);
            br.sizeDelta = new Vector2(236f * u, 66f * u);
            br.anchoredPosition = new Vector2(0f, 14f * u);
            v.buttonImage.raycastTarget = true;

            v.button = v.buttonImage.gameObject.AddComponent<Button>();
            v.button.transition = Selectable.Transition.None;
            v.buttonFeedback = v.buttonImage.gameObject.AddComponent<ShopPressFeedback>();
            var captured = v;
            v.button.onClick.AddListener(() => OnBuyPressed(captured));

            var inner = NewRect("Content", br);
            Stretch(inner, 0f, 6f * u, 0f, 0f);
            var hl = inner.gameObject.AddComponent<HorizontalLayoutGroup>();
            hl.childAlignment = TextAnchor.MiddleCenter;
            hl.spacing = 6f * u;
            hl.childControlWidth = hl.childControlHeight = true;
            hl.childForceExpandWidth = hl.childForceExpandHeight = false;

            var gem = NewIcon("Gem", inner, gemSprite, new Vector2(44f, 44f) * u);
            AddLayout(gem, 44f * u, 44f * u);
            v.priceGem = gem.GetComponentInChildren<Image>();

            v.priceText = NewText("Price", inner, "", 38f * u, Color.white, TextAlignmentOptions.Center);
            v.priceText.enableAutoSizing = false;
            v.priceText.rectTransform.anchorMin = v.priceText.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            v.priceText.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            v.priceLayout = v.priceText.gameObject.AddComponent<LayoutElement>();

            // Also make the whole card tappable (forwards to the buy button)
            var cellBtn = v.panel.gameObject.AddComponent<Button>();
            cellBtn.transition = Selectable.Transition.None;
            v.panel.raycastTarget = true;
            cellBtn.onClick.AddListener(() => { v.buttonFeedback.Punch(0.12f); OnBuyPressed(captured); });

            BuildAdButtonAndTag(v);
            RefreshCellState(v);
        }

        // ═════════════════════════════ Offers data ═════════════════════════════

        private ShopOffer MakeChestOffer(string id, string title, ChestType type, int price, Sprite icon)
        {
            var cfg = ResolveChestConfig(type);
            Sprite closed = icon != null ? icon : cfg?.closedSprite;
            return new ShopOffer
            {
                offerId = id, title = title, kind = ShopRewardKind.Chest, chestType = type,
                gemPrice = price, limitedDaily = true, icon = closed
            };
        }

        private List<ShopOffer> BuildCardOffersForCycle()
        {
            if (Siege.LiveOps.LiveOps.HasConfig && Siege.LiveOps.LiveOps.Data.store.cardOffers.Count > 0)
                return BuildCardOffersFromLiveOps();
            var list = new List<ShopOffer>();
            var lib = ResolveLibrary();
            var ids = new List<string>();

            if (cycleIndex == 0 && firstCycleCardIds != null)
            {
                foreach (var id in firstCycleCardIds)
                    if ((lib == null || lib.GetCard(id) != null) && CardUnlocks.IsUnlocked(id)) ids.Add(id);
            }

            if (ids.Count < 3 && lib != null)
            {
                var pool = lib.GetCardsByType(CardType.Army).Select(c => c.cardId).Where(c => !ids.Contains(c) && CardUnlocks.IsUnlocked(c)).ToList();
                var rng = new System.Random(cycleIndex * 7919 + 17);
                for (int i = pool.Count - 1; i > 0; i--)
                {
                    int j = rng.Next(i + 1);
                    var tmp = pool[i]; pool[i] = pool[j]; pool[j] = tmp;
                }
                foreach (var id in pool)
                {
                    if (ids.Count >= 3) break;
                    ids.Add(id);
                }
            }

            string[] starters = CardUnlocks.StarterUnits;
            while (ids.Count < 3) ids.Add(starters[ids.Count % starters.Length]);

            for (int i = 0; i < 3; i++)
            {
                var def = lib != null ? lib.GetCard(ids[i]) : null;
                list.Add(new ShopOffer
                {
                    offerId = "card_" + i,
                    title = def != null ? def.displayName : PrettyName(ids[i]),
                    kind = ShopRewardKind.CardCopies,
                    cardId = ids[i],
                    amount = SafeGet(cardOfferCopies, i, 3),
                    gemPrice = SafeGet(cardOfferPrices, i, 500),
                    limitedDaily = true,
                    icon = def != null ? def.cardSprite : null
                });
            }
            return list;
        }

        // ═════════════════════════════ Cell state ═════════════════════════════

        private bool IsSoldOut(ShopOffer o) =>
            (o.limitedDaily && purchased.Contains(o.offerId)) ||
            (o.kind == ShopRewardKind.Bundle && !o.repeatable && Siege.LiveOps.LiveOpsBridge.OfferBought(o.bundleId));

        // ---------------------------- Live Ops (admin panel) ----------------------------

        private void OnLiveOpsChanged()
        {
            ApplyLiveOpsFields();
            builtWidth = -1f;   // rebuild with the new config the next time the store opens
        }

        /// <summary>Copies simple values from the config onto the inspector fields the shop already uses.</summary>
        private void ApplyLiveOpsFields()
        {
            if (!Siege.LiveOps.LiveOps.HasConfig) return;
            var st = Siege.LiveOps.LiveOps.Data.store;
            if (st.refreshHours > 0f) refreshHours = st.refreshHours;
        }

        private ShopOffer MakeDailyOffer(Siege.LiveOps.LiveOpsDailyOffer d)
        {
            ShopOffer o;
            switch (d.kind)
            {
                case "goldChest": o = MakeChestOffer(d.id, string.IsNullOrEmpty(d.title) ? "Gold Chest" : d.title, ChestType.Gold, d.gemPrice, goldChestSprite); break;
                case "coins":
                    o = new ShopOffer
                    {
                        offerId = d.id, title = string.IsNullOrEmpty(d.title) ? "Coins x" + d.amount.ToString("N0") : d.title,
                        kind = ShopRewardKind.Coins, gemPrice = d.gemPrice, amount = d.amount, limitedDaily = true, icon = coinStackSprite
                    };
                    break;
                default: o = MakeChestOffer(d.id, string.IsNullOrEmpty(d.title) ? "Silver Chest" : d.title, ChestType.Silver, d.gemPrice, silverChestSprite); break;
            }
            o.adUnlock = d.adUnlock; o.adPlacement = d.adPlacement; o.adDailyCap = d.adDailyCap;
            if (o.adUnlock && string.IsNullOrEmpty(o.adPlacement)) o.adPlacement = Siege.LiveOps.KoSAdUnits.StoreDaily;
            return o;
        }

        /// <summary>RV_Store_Daily: makes a daily offer free for one rewarded ad per day, with a "FREE" ribbon.</summary>
        private static ShopOffer MakeStoreDailyAdOffer(ShopOffer o)
        {
            o.adUnlock = true;
            o.adPlacement = Siege.LiveOps.KoSAdUnits.StoreDaily;
            o.adDailyCap = 1;
            o.limitedDaily = true;
            if (string.IsNullOrEmpty(o.tagLabel)) o.tagLabel = "FREE";
            return o;
        }

        private ShopOffer MakeBundleOffer(Siege.LiveOps.LiveOpsOffer b)
        {
            Sprite icon = b.goldChests > 0 ? goldChestSprite : b.silverChests > 0 ? silverChestSprite
                : b.gems > 0 && b.coins <= 0 ? gemSprite : coinBagSprite != null ? coinBagSprite : coinStackSprite;
            string label;
            switch (b.priceType)
            {
                case "real": label = KoSIAP.PriceFor(b.productId, b.priceLabel); break;
                case "ad": label = "WATCH AD"; break;
                case "free": label = "FREE"; break;
                default: label = ""; break;
            }
            return new ShopOffer
            {
                offerId = "bundle_" + b.id, bundleId = b.id, title = b.title, kind = ShopRewardKind.Bundle,
                gemPrice = b.priceType == "gems" ? b.gemPrice : 0, realMoneyLabel = label, bundlePriceType = b.priceType,
                repeatable = b.repeatable, tagLabel = b.badge, icon = icon,
                iapKey = b.priceType == "real" ? b.productId : null
            };
        }

        private bool OwnsCard(string cardId)
        {
            var inv = ResolveInventory();
            return inv != null && inv.HasCard(cardId);
        }

        private List<ShopOffer> BuildCardOffersFromLiveOps()
        {
            var list = new List<ShopOffer>();
            var lib = ResolveLibrary();
            var now = DateTime.UtcNow;
            var active = Siege.LiveOps.LiveOps.Data.store.cardOffers.Where(c => c != null && c.IsActive(now)).Take(3).ToList();

            // Fixed cards first, then fill "rotate" slots from unit cards that aren't held back.
            var used = new HashSet<string>(active.Where(c => !string.IsNullOrEmpty(c.cardId)).Select(c => c.cardId));
            var pool = new List<string>();
            if (lib != null)
            {
                pool = lib.GetCardsByType(CardType.Army).Select(c => c.cardId)
                    .Where(id => !used.Contains(id) && !Siege.LiveOps.LiveOps.IsCardLocked(id) && CardUnlocks.IsUnlocked(id)).ToList();
                var rng = new System.Random(cycleIndex * 7919 + 17);
                for (int i = pool.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); var t = pool[i]; pool[i] = pool[j]; pool[j] = t; }
            }

            int next = 0;
            foreach (var c in active)
            {
                string id = c.cardId;
                if (!string.IsNullOrEmpty(id) && !CardUnlocks.IsUnlocked(id)) id = null;   // never sell a locked card
                if (string.IsNullOrEmpty(id)) id = next < pool.Count ? pool[next++] : "swordsman";
                var def = lib != null ? lib.GetCard(id) : null;
                list.Add(new ShopOffer
                {
                    offerId = c.id, title = def != null ? def.displayName : PrettyName(id), kind = ShopRewardKind.CardCopies,
                    cardId = id, amount = Mathf.Max(1, c.copies), unlockPrice = c.unlockPrice, copiesPrice = c.copiesPrice,
                    gemPrice = c.unlockPrice, limitedDaily = true, icon = def != null ? def.cardSprite : null,
                    adUnlock = c.adUnlock, adPlacement = c.adPlacement, adDailyCap = c.adDailyCap
                });
            }
            return list;
        }

        /// <summary>Card offers cost less once the player owns the card (they're then buying copies for upgrades).</summary>
        private void UpdateDynamicPrice(OfferCellView v)
        {
            var o = v.offer;
            if (o.kind != ShopRewardKind.CardCopies || (o.unlockPrice <= 0 && o.copiesPrice <= 0)) return;
            bool owned = OwnsCard(o.cardId);
            o.gemPrice = owned && o.copiesPrice > 0 ? o.copiesPrice : o.unlockPrice;
            string tag = owned ? "+" + o.amount + " COPIES" : "NEW CARD";
            if (v.tagText != null) { v.tagText.text = tag; v.tag.gameObject.SetActive(true); }
        }

        private void BuildAdButtonAndTag(OfferCellView v)
        {
            var o = v.offer;
            bool cardCell = o.kind == ShopRewardKind.CardCopies;
            string tagText = cardCell ? "" : o.tagLabel;
            if (cardCell || !string.IsNullOrEmpty(tagText))
            {
                v.tag = NewRect("Tag", v.visual);
                v.tag.anchorMin = v.tag.anchorMax = new Vector2(0.5f, 1f);
                v.tag.pivot = new Vector2(0.5f, 0.5f);
                v.tag.sizeDelta = new Vector2(200f, 40f) * u;
                if (cardCell) v.tag.anchoredPosition = new Vector2(0f, 2f * u);
                else
                {
                    v.tag.anchorMin = v.tag.anchorMax = new Vector2(0f, 1f);
                    v.tag.pivot = new Vector2(0f, 1f);
                    v.tag.sizeDelta = new Vector2(150f, 38f) * u;
                    v.tag.anchoredPosition = new Vector2(10f * u, -10f * u);
                }
                var bg = NewImage("Bg", v.tag, roundedSprite, cardCell ? BadgePurple : new Color(0.86f, 0.25f, 0.2f, 1f), false);
                if (roundedSprite != null && roundedSprite.border != Vector4.zero) bg.type = Image.Type.Sliced;
                Stretch(bg.rectTransform);
                v.tagText = NewText("Text", v.tag, tagText.ToUpperInvariant(), 24f * u, Color.white, TextAlignmentOptions.Center);
                Stretch(v.tagText.rectTransform, 6f * u, 0f, 6f * u, 0f);
                v.tagText.enableAutoSizing = true;
                v.tagText.fontSizeMin = 14f * u;
                v.tagText.fontSizeMax = 24f * u;
            }

            if (!o.adUnlock || string.IsNullOrEmpty(o.adPlacement)) return;
            v.adButton = NewRect("AdButton", v.visual);
            v.adButton.anchorMin = v.adButton.anchorMax = new Vector2(1f, 1f);
            v.adButton.pivot = new Vector2(1f, 1f);
            v.adButton.sizeDelta = new Vector2(92f, 52f) * u;
            v.adButton.anchoredPosition = new Vector2(-8f * u, -8f * u);
            var img = NewImage("Bg", v.adButton, roundedSprite, new Color(0.18f, 0.62f, 0.26f, 1f), false);
            if (roundedSprite != null && roundedSprite.border != Vector4.zero) img.type = Image.Type.Sliced;
            Stretch(img.rectTransform);
            img.raycastTarget = true;
            v.adText = NewText("Text", v.adButton, "AD", 28f * u, Color.white, TextAlignmentOptions.Center);
            Stretch(v.adText.rectTransform);
            var btn = img.gameObject.AddComponent<Button>();
            btn.transition = Selectable.Transition.None;
            var captured = v;
            btn.onClick.AddListener(() => OnWatchAdPressed(captured));
        }

        // True when this gem-priced offer can be taken by watching an ad right now.
        // In that case the main buy button becomes the WATCH AD button instead of showing gems.
        private bool IsAdBuyNow(OfferCellView v)
        {
            var o = v.offer;
            if (o == null || !o.adUnlock || string.IsNullOrEmpty(o.adPlacement)) return false;
            if (o.kind == ShopRewardKind.GemPack) return false;
            if (o.kind == ShopRewardKind.Bundle && o.bundlePriceType != "gems") return false;
            if (IsSoldOut(o)) return false;
            bool adsOn = Siege.LiveOps.LiveOpsBridge.FeatureOn("ads") && !Siege.LiveOps.LiveOps.Data.ads.kill;
            var p = Siege.LiveOps.KoSAds.Placement(o.adPlacement);
            if (!adsOn || p == null || !p.enabled) return false;
            bool can = Siege.LiveOps.KoSAds.RemainingToday(o.adPlacement, "store_" + o.offerId, o.adDailyCap) != 0; // -1 = no cap
            if (can) Siege.LiveOps.KoSAds.Prepare(o.adPlacement);   // load the ad now so it plays instantly
            return can;
        }

        private void RefreshAdButton(OfferCellView v)
        {
            if (v.adButton == null) return;
            var o = v.offer;
            bool adsOn = Siege.LiveOps.LiveOpsBridge.FeatureOn("ads") && !Siege.LiveOps.LiveOps.Data.ads.kill;
            var p = Siege.LiveOps.KoSAds.Placement(o.adPlacement);
            bool show = adsOn && p != null && p.enabled && !IsSoldOut(o) && !IsAdBuyNow(v);
            v.adButton.gameObject.SetActive(show);
            if (!show) return;
            int left = Siege.LiveOps.KoSAds.RemainingToday(o.adPlacement, "store_" + o.offerId, o.adDailyCap);
            v.adText.text = left == 0 ? "0 LEFT" : "AD";
            v.adText.color = left == 0 ? new Color(1f, 1f, 1f, 0.5f) : Color.white;
        }

        private void OnWatchAdPressed(OfferCellView v)
        {
            if (isBusy || v == null) return;
            Sfx(clickSound);
            Siege.LiveOps.KoSAds.Show(v.offer.adPlacement,
                () =>
                {
                    // Watched ad = claimed for this daily cycle: the item greys out until the 24h cycle refreshes.
                    if (v.offer.limitedDaily && purchased.Add(v.offer.offerId)) SaveDailyState();
                    GrantOffer(v);
                    RefreshAllCellStates();
                },
                msg => { v.buttonFeedback.Deny(); ShowToast(msg, new Color(0.25f, 0.3f, 0.45f, 0.95f)); RefreshCellState(v); },
                "store_" + v.offer.offerId, v.offer.adDailyCap);
        }

        private void OnBundleSpecialBuy(OfferCellView v)
        {
            var o = v.offer;
            switch (o.bundlePriceType)
            {
                case "ad":
                    Siege.LiveOps.KoSAds.Show("offer_unlock", () => GrantOffer(v),
                        msg => ShowToast(msg, new Color(0.25f, 0.3f, 0.45f, 0.95f)), "offer_" + o.bundleId, 0);
                    break;
                case "free":
                    GrantOffer(v);
                    break;
                default: // real money through the App Store / Google Play
                    ShowConfirm(v, "Buy " + o.title + "?", DisplayPrice(o), false, () =>
                    {
                        if (FreeTestPurchases) GrantOffer(v);
                        else BuyOfferWithStore(v);
                    });
                    break;
            }
        }

        private void GrantBundle(OfferCellView v)
        {
            var b = Siege.LiveOps.LiveOpsBridge.FindOffer(v.offer.bundleId);
            if (b == null) { ShowToast("This offer has ended", new Color(0.45f, 0.2f, 0.25f, 0.95f)); return; }
            GrantBundleContents(b, v);
        }

        /// <summary>KoSIAP hands over a paid offer (snapshot from purchase time). Works with the shop page closed too.</summary>
        private bool GrantOfferFromStore(Siege.LiveOps.LiveOpsOffer b)
        {
            if (b == null) return false;
            var v = cells.FirstOrDefault(c => c != null && c.offer != null && c.offer.bundleId == b.id && c.visual != null);
            if (v != null)
            {
                Sfx(purchaseSound);
                v.buttonFeedback.Punch();
                v.visual.DOPunchScale(Vector3.one * 0.08f, 0.4f, 6, 0.6f).SetUpdate(true);
                SpawnSparkles(v.visual, Vector2.zero, 10, null);
            }
            GrantBundleContents(b, v);
            RefreshAllCellStates(); // a one-time offer now shows as sold out
            return true;
        }

        private void GrantBundleContents(Siege.LiveOps.LiveOpsOffer b, OfferCellView v)
        {
            if (!b.repeatable) Siege.LiveOps.LiveOpsBridge.MarkOfferBought(b.id);

            int coins = Mathf.Max(0, b.coins);
            var rolls = new List<ChestRoll>();
            for (int i = 0; i < b.silverChests + b.goldChests; i++)
            {
                var roll = RollChest(i < b.silverChests ? ChestType.Silver : ChestType.Gold);
                rolls.Add(roll);
                coins += roll.coins;
                if (roll.army != null) GrantCardCopies(roll.army.cardId, roll.armyCopies);
                if (roll.power != null) GrantCardCopies(roll.power.cardId, roll.powerCopies);
            }
            if (b.cards != null) foreach (var c in b.cards) if (c != null && !string.IsNullOrEmpty(c.cardId)) GrantCardCopies(c.cardId, Mathf.Max(1, c.copies));

            // Shop open: big reward reveal (wallet counters wait until COLLECT flies the coins/gems in).
            if (isOpen && popupLayer != null && pageRoot != null)
            {
                bool holdC = coins > 0, holdG = b.gems > 0;
                if (holdC) coinDisplayHold++;
                if (holdG) gemDisplayHold++;
                if (b.gems > 0) PlayerWallet.AddGems(b.gems);
                if (coins > 0) PlayerWallet.AddCoins(coins);
                try { ShowBundleReward(b, rolls, coins, holdC, holdG); }
                catch (Exception e)
                {
                    Debug.LogWarning("[Shop] bundle reveal: " + e.Message);
                    if (holdC) ReleaseCoinHold();
                    if (holdG) ReleaseGemHold();
                    isBusy = false;
                    ShowToast(b.title + " claimed!", new Color(0.15f, 0.45f, 0.2f, 0.95f));
                }
                return;
            }

            bool fx = v != null && v.visual != null && isOpen;
            if (b.gems > 0)
            {
                if (fx) gemDisplayHold++;
                PlayerWallet.AddGems(b.gems);
                if (fx) FlyIcons(gemSprite, v.productHolder != null ? v.productHolder : v.visual, gemIconRT, 10, 58f * u, () => ReleaseGemHold());
            }
            if (coins > 0)
            {
                if (fx) coinDisplayHold++;
                PlayerWallet.AddCoins(coins);
                if (fx) FlyIcons(coinSprite, v.productHolder != null ? v.productHolder : v.visual, coinIconRT, 12, 64f * u, () => ReleaseCoinHold());
            }
            ShowToast(b.title + " claimed!", new Color(0.15f, 0.45f, 0.2f, 0.95f));
        }

        private void RefreshAllCellStates()
        {
            foreach (var c in cells) RefreshCellState(c);
        }

        private void RefreshCellState(OfferCellView v)
        {
            if (v == null || v.priceText == null) return;
            UpdateDynamicPrice(v);
            RefreshCellStateCore(v);
            RefreshAdButton(v);
        }

        private void RefreshCellStateCore(OfferCellView v)
        {
            bool sold = IsSoldOut(v.offer);

            if (sold)
            {
                v.buttonImage.color = SoldGrey;
                v.priceGem.gameObject.SetActive(false);
                v.priceText.text = v.offer.adUnlock ? "CLAIMED" : "PURCHASED";
                v.priceText.fontSize = 26f * u;
                v.priceLayout.ignoreLayout = true;
                Stretch(v.priceText.rectTransform);
                var soldGemRoot = v.priceText.rectTransform.parent.Find("Gem");
                if (soldGemRoot != null) soldGemRoot.gameObject.SetActive(false);
                v.priceText.color = Color.white;
                if (v.product != null) v.product.color = new Color(0.62f, 0.62f, 0.7f, 1f);
                SetAdLook(v, false);
                return;
            }

            v.buttonImage.color = Color.white;
            if (v.product != null) v.product.color = Color.white;
            v.priceText.fontSize = 38f * u;
            v.priceLayout.ignoreLayout = false;
            bool labelPrice = v.offer.kind == ShopRewardKind.GemPack || (v.offer.kind == ShopRewardKind.Bundle && v.offer.bundlePriceType != "gems");
            var activeGemRoot = v.priceText.rectTransform.parent.Find("Gem");
            if (activeGemRoot != null) activeGemRoot.gameObject.SetActive(!labelPrice);

            bool adLabel = labelPrice && v.offer.kind == ShopRewardKind.Bundle && v.offer.bundlePriceType == "ad";
            bool adNow = adLabel || (!labelPrice && IsAdBuyNow(v));
            SetAdLook(v, adNow);
            if (adNow)
            {
                // Video-ad button: play icon + FREE, with a shine sweep and pulse (see StartIdle)
                if (activeGemRoot != null) activeGemRoot.gameObject.SetActive(true);
                v.priceGem.gameObject.SetActive(true);
                v.priceText.text = "FREE";
                v.priceText.fontSize = 40f * u;
                v.priceText.color = Color.white;
            }
            else if (labelPrice)
            {
                v.priceGem.gameObject.SetActive(false);
                string price = DisplayPrice(v.offer);
                v.priceText.text = price;
                v.priceText.color = Color.white;
                if (price != null && price.Length > 6) v.priceText.fontSize = price.Length > 9 ? 24f * u : 30f * u;
            }
            else
            {
                v.priceGem.gameObject.SetActive(true);
                v.priceText.text = v.offer.gemPrice.ToString("N0");
                v.priceText.color = PlayerWallet.CanAffordGems(v.offer.gemPrice) ? Color.white : PriceRed;
            }
        }

        private void ApplyOfferToCell(OfferCellView v, ShopOffer offer)
        {
            v.offer = offer;
            if (v.title != null) v.title.text = offer.title;
            if (v.badgeText != null) v.badgeText.text = offer.amount.ToString();
            if (v.product != null && offer.icon != null) v.product.sprite = offer.icon;
            RefreshCellState(v);
        }

        // ═════════════════════════════ Animations ═════════════════════════════

        private void PlayEntrance()
        {
            KillIdle();
            pageGroup.alpha = 0f;
            pageGroup.DOFade(1f, 0.22f).SetEase(Ease.OutQuad).SetUpdate(true);

            headerInner.DOKill();
            headerInner.anchoredPosition = new Vector2(0f, 150f * u);
            headerInner.DOAnchorPos(Vector2.zero, 0.5f).SetEase(Ease.OutBack, 1.3f).SetUpdate(true);

            for (int i = 0; i < sections.Count; i++)
            {
                var s = sections[i];
                s.inner.DOKill();
                s.group.DOKill();
                s.inner.anchoredPosition = new Vector2(-90f * u, 0f);
                s.group.alpha = 0f;
                float d = 0.08f + i * 0.12f;
                s.inner.DOAnchorPos(Vector2.zero, 0.45f).SetDelay(d).SetEase(Ease.OutCubic).SetUpdate(true);
                s.group.DOFade(1f, 0.3f).SetDelay(d).SetUpdate(true);
            }

            int idx = 0;
            foreach (var c in cells)
            {
                if (c.offer.kind == ShopRewardKind.GemPack && !gemsExpanded) { ResetCellVisual(c); continue; }
                AnimateCellIn(c, 0.16f + idx * 0.05f);
                idx++;
            }

            float startIdleAt = 0.16f + idx * 0.05f + 0.4f;
            var starter = DOVirtual.DelayedCall(startIdleAt, StartIdle).SetUpdate(true);
            idleTweens.Add(starter);
        }

        private void AnimateCellIn(OfferCellView c, float delay)
        {
            c.visual.DOKill();
            c.group.DOKill();
            c.visual.localScale = Vector3.one * 0.6f;
            c.visual.anchoredPosition = new Vector2(0f, -60f * u);
            c.group.alpha = 0f;
            c.visual.DOScale(1f, 0.5f).SetDelay(delay).SetEase(Ease.OutBack, 1.7f).SetUpdate(true);
            c.visual.DOAnchorPos(Vector2.zero, 0.42f).SetDelay(delay).SetEase(Ease.OutCubic).SetUpdate(true);
            c.group.DOFade(1f, 0.25f).SetDelay(delay).SetUpdate(true);
        }

        private void ResetCellVisual(OfferCellView c)
        {
            c.visual.DOKill();
            c.group.DOKill();
            c.visual.localScale = Vector3.one;
            c.visual.anchoredPosition = Vector2.zero;
            c.group.alpha = 1f;
        }

        private void StartIdle()
        {
            if (!isOpen) return;
            int i = 0;
            foreach (var c in cells)
            {
                if (c.offer.kind == ShopRewardKind.Bundle && c.shine != null)
                {
                    StartBundleIdle(c, i);
                    i++;
                }
                if (c.adLook) StartAdButtonIdle(c, i);
                bool daily = c.offer.offerId.StartsWith("daily_");
                if (daily && c.productHolder != null)
                {
                    c.productHolder.DOKill();
                    c.productHolder.anchoredPosition = c.productRestPos;
                    var t = c.productHolder.DOAnchorPosY(c.productRestPos.y + 9f * u, 1.25f)
                        .SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetDelay(i * 0.3f).SetUpdate(true);
                    idleTweens.Add(t);

                    var r = c.productHolder.DOScale(1.035f, 1.25f)
                        .SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetDelay(i * 0.3f + 0.6f).SetUpdate(true);
                    idleTweens.Add(r);
                    i++;
                }
                if (c.rays != null)
                {
                    c.rays.DOKill();
                    var spin = c.rays.DOLocalRotate(new Vector3(0f, 0f, -360f), 9f, RotateMode.FastBeyond360)
                        .SetEase(Ease.Linear).SetLoops(-1, LoopType.Restart).SetUpdate(true);
                    idleTweens.Add(spin);
                }
            }
        }

        private void IdleWiggle(RectTransform target, float interval)
        {
            if (target == null) return;
            var seq = DOTween.Sequence()
                .AppendInterval(interval)
                .Append(target.DOPunchRotation(new Vector3(0f, 0f, 10f), 0.6f, 8, 0.6f))
                .SetLoops(-1).SetUpdate(true);
            seq.SetTarget(target);
        }

        private void KillIdle()
        {
            foreach (var t in idleTweens) if (t != null && t.IsActive()) t.Kill();
            idleTweens.Clear();
            foreach (var c in cells)
            {
                if (c.productHolder != null)
                {
                    c.productHolder.DOKill();
                    c.productHolder.anchoredPosition = c.productRestPos;
                    c.productHolder.localScale = Vector3.one;
                }
            }
        }

        private void SetGemsExpanded(bool expand, bool animate)
        {
            gemsExpanded = expand;
            float target = expand ? gemsBodyHeight : 0f;
            DOTween.Kill(gemsBody);
            gemsChevron.DOKill();

            if (!animate)
            {
                gemsBody.preferredHeight = target;
                gemsChevron.localEulerAngles = new Vector3(0f, 0f, expand ? 180f : 0f);
                return;
            }

            DOTween.To(() => gemsBody.preferredHeight, h => gemsBody.preferredHeight = h, target, expand ? 0.42f : 0.3f)
                .SetEase(expand ? Ease.OutBack : Ease.InOutCubic, 1.1f)
                .SetTarget(gemsBody).SetUpdate(true)
                .OnUpdate(() => LayoutRebuilder.MarkLayoutForRebuild(content))
                .OnComplete(() =>
                {
                    if (expand) ScrollToBottom();
                });
            gemsChevron.DOLocalRotate(new Vector3(0f, 0f, expand ? 180f : 0f), 0.35f).SetEase(Ease.OutBack).SetUpdate(true);
            gemsSection.icon.DOPunchScale(Vector3.one * 0.2f, 0.4f, 6, 0.6f).SetUpdate(true);

            if (expand)
            {
                int i = 0;
                foreach (var c in cells.Where(x => x.offer.kind == ShopRewardKind.GemPack))
                    AnimateCellIn(c, 0.06f + 0.07f * i++);
            }
        }

        private void ScrollToBottom()
        {
            DOTween.Kill(scrollRect);
            DOTween.To(() => scrollRect.verticalNormalizedPosition, p => scrollRect.verticalNormalizedPosition = p, 0f, 0.45f)
                .SetEase(Ease.OutCubic).SetTarget(scrollRect).SetUpdate(true);
        }

        private IEnumerator FocusSectionRoutine(SectionView section, float delay)
        {
            if (delay > 0f) yield return new WaitForSecondsRealtime(delay);
            if (section == gemsSection && !gemsExpanded)
            {
                SetGemsExpanded(true, true);
                yield break;   // expanding scrolls to the bottom on its own
            }
            Canvas.ForceUpdateCanvases();
            float contentH = content.rect.height;
            float viewH = scrollRect.viewport.rect.height;
            if (contentH <= viewH) yield break;
            float y = -section.row.anchoredPosition.y - section.row.rect.height * 0.5f; // distance from top
            float normalized = 1f - Mathf.Clamp01(y / (contentH - viewH));
            DOTween.Kill(scrollRect);
            DOTween.To(() => scrollRect.verticalNormalizedPosition, p => scrollRect.verticalNormalizedPosition = p, normalized, 0.45f)
                .SetEase(Ease.OutCubic).SetTarget(scrollRect).SetUpdate(true);
            section.icon.DOPunchScale(Vector3.one * 0.25f, 0.45f, 6, 0.6f).SetUpdate(true);
        }

        // ═════════════════════════════ Purchasing ═════════════════════════════

        private void OnBuyPressed(OfferCellView v)
        {
            if (isBusy || v == null) return;
            var offer = v.offer;

            if (IsSoldOut(offer))
            {
                v.buttonFeedback.Deny();
                Sfx(errorSound);
                ShowToast("Sold out! New offers in " + FormatRemaining(), new Color(0.25f, 0.3f, 0.45f, 0.95f));
                return;
            }

            Sfx(clickSound);

            if (offer.kind == ShopRewardKind.Bundle && offer.bundlePriceType != "gems")
            {
                OnBundleSpecialBuy(v);
                return;
            }

            if (offer.kind == ShopRewardKind.GemPack)
            {
                ShowConfirm(v, "Get " + offer.amount.ToString("N0") + " Gems?", DisplayPrice(offer), false, () =>
                {
                    if (FreeTestPurchases) GrantGemPack(v);
                    else BuyGemPackWithStore(v);
                });
                return;
            }

            // Ad-buyable offers take the ad path instead of gems.
            if (IsAdBuyNow(v))
            {
                OnWatchAdPressed(v);
                return;
            }

            if (!PlayerWallet.CanAffordGems(offer.gemPrice))
            {
                NotEnoughGems(v);
                return;
            }

            string question;
            switch (offer.kind)
            {
                case ShopRewardKind.Chest: question = "Buy " + offer.title + "?"; break;
                case ShopRewardKind.CardCopies: question = (OwnsCard(offer.cardId) ? "Buy " + offer.amount + "x " : "Unlock ") + offer.title + "?"; break;
                case ShopRewardKind.Bundle: question = "Buy " + offer.title + "?"; break;
                default: question = "Buy " + offer.amount.ToString("N0") + " Coins?"; break;
            }

            ShowConfirm(v, question, offer.gemPrice.ToString("N0"), true, () => ExecutePurchase(v));
        }

        private void NotEnoughGems(OfferCellView v)
        {
            v.buttonFeedback.Deny();
            Sfx(errorSound);
            if (gemText != null)
            {
                gemText.DOKill();
                gemText.color = PriceRed;
                gemText.DOColor(Color.white, 0.6f).SetDelay(0.25f).SetUpdate(true);
                gemText.rectTransform.DOKill();
                gemText.rectTransform.DOShakeAnchorPos(0.45f, 10f * u, 18, 90f, false, true).SetUpdate(true);
            }
            if (gemIconRT != null) gemIconRT.DOPunchScale(Vector3.one * 0.35f, 0.45f, 8, 0.5f).SetUpdate(true);
            ShowToast("Not enough gems!", new Color(0.55f, 0.12f, 0.2f, 0.95f));
            StartCoroutine(FocusSectionRoutine(gemsSection, 0.55f));
        }

        private void ExecutePurchase(OfferCellView v)
        {
            var offer = v.offer;
            if (!PlayerWallet.TrySpendGems(offer.gemPrice))
            {
                Siege.Analytics.KoSAnalytics.ShopPurchaseFailed(offer.offerId, "not_enough_gems", offer.gemPrice);
                NotEnoughGems(v);
                return;
            }

            if (offer.limitedDaily)
            {
                purchased.Add(offer.offerId);
                SaveDailyState();
            }
            GrantOffer(v);
        }

        /// <summary>Gives the player what the offer contains. Payment (gems, ad, ...) is handled by the caller.</summary>
        private void GrantOffer(OfferCellView v)
        {
            var offer = v.offer;
            Siege.Analytics.KoSAnalytics.ShopPurchase(offer.offerId, offer.kind.ToString().ToLowerInvariant(), offer.gemPrice, offer.amount,
                offer.kind == ShopRewardKind.Chest ? offer.chestType.ToString() :
                offer.kind == ShopRewardKind.Bundle ? offer.bundleId : offer.cardId);
            Sfx(purchaseSound);
            v.buttonFeedback.Punch();
            v.visual.DOPunchScale(Vector3.one * 0.08f, 0.4f, 6, 0.6f).SetUpdate(true);
            SpawnSparkles(v.visual, Vector2.zero, 10, null);

            switch (offer.kind)
            {
                case ShopRewardKind.Coins:
                    // Commit now, animate the counter once the coins land.
                    coinDisplayHold++;
                    PlayerWallet.AddCoins(offer.amount);
                    FlyIcons(coinSprite, v.productHolder != null ? v.productHolder : v.visual, coinIconRT, 12, 64f * u,
                        () => ReleaseCoinHold());
                    break;

                case ShopRewardKind.CardCopies:
                    GrantCardCopies(offer.cardId, offer.amount);
                    ShowCardReward(offer);
                    break;

                case ShopRewardKind.Chest:
                    var reward = RollChest(offer.chestType);
                    // Commit everything immediately so nothing is lost if the app closes mid-animation.
                    coinDisplayHold++;
                    PlayerWallet.AddCoins(reward.coins);
                    if (reward.army != null) GrantCardCopies(reward.army.cardId, reward.armyCopies);
                    if (reward.power != null) GrantCardCopies(reward.power.cardId, reward.powerCopies);
                    ShowChestReward(offer, reward);
                    break;

                case ShopRewardKind.Bundle:
                    GrantBundle(v);
                    break;

                case ShopRewardKind.GemPack: // free gems from a rewarded ad
                    GrantGemPack(v);
                    break;
            }

            RefreshAllCellStates();
        }

        // ═════════════════════════════ Real money (KoSIAP) ═════════════════════════════

        /// <summary>Only in the editor, and only when the inspector box is ticked. Device builds always pay.</summary>
        private bool FreeTestPurchases => Application.isEditor && grantGemPacksWithoutPayment;

        /// <summary>Store price in the player's currency once the store answers, else the catalog fallback.</summary>
        private static string DisplayPrice(ShopOffer o)
        {
            if (o == null) return "";
            return string.IsNullOrEmpty(o.iapKey) ? (string.IsNullOrEmpty(o.realMoneyLabel) ? "BUY" : o.realMoneyLabel)
                                                  : KoSIAP.PriceFor(o.iapKey, o.realMoneyLabel);
        }

        private void OnStorePricesChanged()
        {
            if (this == null) return;
            RefreshAllCellStates();
        }

        private float storePurchaseStartedAt = -1f;

        private void BeginStorePurchase()
        {
            isBusy = true;
            storePurchaseStartedAt = Time.unscaledTime;
        }

        private void EndStorePurchase()
        {
            if (this == null) return;
            isBusy = false;
            storePurchaseStartedAt = -1f;
        }

        // Safety net: if the store never answers (killed sheet, lost connection), unlock the shop after 2 minutes.
        // A payment that still goes through is granted by KoSIAP whenever the store delivers it.
        private void CheckStorePurchaseTimeout()
        {
            if (storePurchaseStartedAt >= 0f && Time.unscaledTime - storePurchaseStartedAt > 120f) EndStorePurchase();
        }

        private void PurchaseFailed(OfferCellView v, string msg)
        {
            if (this == null) return;
            EndStorePurchase();
            if (v != null && v.buttonFeedback != null && v.visual != null) v.buttonFeedback.Deny();
            if (!string.IsNullOrEmpty(msg)) ShowToast(msg, new Color(0.45f, 0.2f, 0.25f, 0.95f));
        }

        private void BuyGemPackWithStore(OfferCellView v)
        {
            BeginStorePurchase();
            KoSIAP.BuyGems(v.offer.iapKey, v.offer.offerId, v.offer.amount,
                () => { EndStorePurchase(); if (this != null) GrantGemPack(v, false); },
                msg => PurchaseFailed(v, msg));
        }

        private void BuyOfferWithStore(OfferCellView v)
        {
            var b = Siege.LiveOps.LiveOpsBridge.FindOffer(v.offer.bundleId);
            if (b == null) { ShowToast("This offer has ended", new Color(0.45f, 0.2f, 0.25f, 0.95f)); return; }
            BeginStorePurchase();
            // The bundle is granted by GrantOfferFromStore (KoSIAP calls it once the payment is confirmed).
            KoSIAP.BuyOffer(v.offer.iapKey, b, () => EndStorePurchase(), msg => PurchaseFailed(v, msg));
        }

        private void GrantGemPack(OfferCellView v, bool addCurrency = true)
        {
            if (addCurrency) PlayerWallet.AddGems(v.offer.amount);
            // A store purchase can finish after the page was rebuilt or the scene changed: skip the effects then.
            if (this == null || v == null || v.visual == null) return;
            gemDisplayHold++;
            Sfx(purchaseSound);
            v.buttonFeedback.Punch();
            SpawnSparkles(v.visual, Vector2.zero, 12, new Color(1f, 0.6f, 1f, 1f));
            FlyIcons(gemSprite, v.productHolder != null ? v.productHolder : v.visual, gemIconRT, 12, 58f * u,
                () => ReleaseGemHold());
            RefreshAllCellStates();
        }

        private void GrantCardCopies(string cardId, int copies)
        {
            var inv = ResolveInventory();
            if (inv == null)
            {
                Debug.LogWarning("[Shop] CardInventoryManager not found – card copies could not be granted.");
                return;
            }
            inv.AddCardCopies(cardId, copies);
            Debug.Log($"<color=#2ECC71>[Shop] +{copies}x '{cardId}' added to collection.</color>");
        }

        private class ChestRoll
        {
            public ChestType type;
            public int coins;
            public CardDefinition army;
            public int armyCopies;
            public CardDefinition power;
            public int powerCopies;
        }

        private ChestRoll RollChest(ChestType type)
        {
            var cfg = ResolveChestConfig(type);
            var roll = new ChestRoll
            {
                type = type,
                coins = UnityEngine.Random.Range(cfg.minCoins, cfg.maxCoins + 1),
                armyCopies = Mathf.Max(1, cfg.armyCopies),
                powerCopies = Mathf.Max(1, cfg.powerCopies)
            };
            var lib = ResolveLibrary();
            if (lib != null)
            {
                // Only cards the player has unlocked (trophy rules in CardUnlocks) can drop.
                var army = CardUnlocks.FilterUnlocked(lib.GetCardsByType(CardType.Army)).ToList();
                var power = CardUnlocks.FilterUnlocked(lib.GetCardsByType(CardType.Power)).ToList();
                if (army.Count > 0) roll.army = army[UnityEngine.Random.Range(0, army.Count)];
                if (power.Count > 0) roll.power = power[UnityEngine.Random.Range(0, power.Count)];
            }
            return roll;
        }

        // ═════════════════════════════ Popups ═════════════════════════════

        private RectTransform CreatePopupRoot(string name, out Image dim, float dimAlpha = 0.72f)
        {
            popupLayer.SetAsLastSibling();
            var root = NewRect(name, popupLayer);
            Stretch(root);
            dim = root.gameObject.AddComponent<Image>();
            dim.color = new Color(0.01f, 0.02f, 0.08f, 0f);
            dim.raycastTarget = true;
            dim.DOFade(dimAlpha, 0.22f).SetUpdate(true);
            return root;
        }

        private void ClosePopup(RectTransform root, Image dim, RectTransform panel, Action after = null)
        {
            if (root == null) return;
            var buttons = root.GetComponentsInChildren<Button>();
            foreach (var b in buttons) b.interactable = false;
            if (panel != null)
            {
                panel.DOKill();
                panel.DOScale(0.6f, 0.2f).SetEase(Ease.InBack).SetUpdate(true);
                var cg = panel.GetComponent<CanvasGroup>();
                if (cg == null) cg = panel.gameObject.AddComponent<CanvasGroup>();
                cg.DOFade(0f, 0.2f).SetUpdate(true);
            }
            dim.DOKill();
            dim.DOFade(0f, 0.22f).SetUpdate(true).OnComplete(() =>
            {
                KillTree(root);
                Destroy(root.gameObject);
                after?.Invoke();
            });
        }

        private void ShowConfirm(OfferCellView v, string question, string priceLabel, bool gemPrice, Action onConfirm)
        {
            isBusy = true;
            Image dim;
            var root = CreatePopupRoot("ConfirmPopup", out dim);

            var panel = NewRect("Panel", root);
            panel.anchorMin = panel.anchorMax = new Vector2(0.5f, 0.5f);
            panel.sizeDelta = new Vector2(740f, 560f) * u;
            var panelImg = NewImage("Bg", panel, popupPanelSprite != null ? popupPanelSprite : offerPanelSprite, Color.white, false);
            Stretch(panelImg.rectTransform);
            panelImg.raycastTarget = true;

            var title = NewText("Title", panel, question, 42f * u, TitleWhite, TextAlignmentOptions.Center);
            var tr = title.rectTransform;
            tr.anchorMin = new Vector2(0f, 1f);
            tr.anchorMax = new Vector2(1f, 1f);
            tr.pivot = new Vector2(0.5f, 1f);
            tr.sizeDelta = new Vector2(-120f * u, 110f * u);
            tr.anchoredPosition = new Vector2(0f, -26f * u);
            title.enableAutoSizing = true;
            title.fontSizeMin = 24f * u;
            title.fontSizeMax = 42f * u;
            title.textWrappingMode = TextWrappingModes.Normal;

            // Item preview with rotating rays
            var holder = NewRect("Item", panel);
            holder.anchorMin = holder.anchorMax = new Vector2(0.5f, 0.5f);
            holder.sizeDelta = new Vector2(300f, 210f) * u;
            holder.anchoredPosition = new Vector2(0f, 10f * u);
            if (raysSprite != null)
            {
                var rays = NewImage("Rays", holder, raysSprite, new Color(1f, 0.95f, 0.7f, 0.35f), true);
                rays.rectTransform.sizeDelta = new Vector2(380f, 380f) * u;
                rays.rectTransform.DOLocalRotate(new Vector3(0, 0, -360f), 8f, RotateMode.FastBeyond360)
                    .SetEase(Ease.Linear).SetLoops(-1).SetUpdate(true);
            }
            var icon = NewIcon("Icon", holder, v.offer.icon, new Vector2(300f, 210f) * u);
            icon.DOAnchorPosY(10f * u, 1.1f).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetUpdate(true);

            if (v.offer.kind == ShopRewardKind.CardCopies)
            {
                var amt = NewText("Amount", holder, "x" + v.offer.amount, 52f * u, Color.white, TextAlignmentOptions.Center);
                amt.rectTransform.anchorMin = amt.rectTransform.anchorMax = new Vector2(1f, 0f);
                amt.rectTransform.sizeDelta = new Vector2(120f, 70f) * u;
                amt.rectTransform.anchoredPosition = new Vector2(-10f * u, 20f * u);
            }

            // Buy button
            var buy = NewImage("Buy", panel, buyButtonSprite, Color.white, false);
            var br = buy.rectTransform;
            br.anchorMin = br.anchorMax = new Vector2(0.5f, 0f);
            br.pivot = new Vector2(0.5f, 0f);
            br.sizeDelta = new Vector2(330f, 92f) * u;
            br.anchoredPosition = new Vector2(0f, 40f * u);
            buy.raycastTarget = true;
            var buyContent = NewRect("Content", br);
            Stretch(buyContent, 0f, 8f * u, 0f, 0f);
            var hl = buyContent.gameObject.AddComponent<HorizontalLayoutGroup>();
            hl.childAlignment = TextAnchor.MiddleCenter;
            hl.spacing = 8f * u;
            hl.childControlWidth = hl.childControlHeight = true;
            hl.childForceExpandWidth = hl.childForceExpandHeight = false;
            if (gemPrice)
            {
                var g = NewIcon("Gem", buyContent, gemSprite, new Vector2(58f, 58f) * u);
                AddLayout(g, 58f * u, 58f * u);
            }
            NewText("Price", buyContent, priceLabel, 50f * u, Color.white, TextAlignmentOptions.Center);
            var buyBtn = buy.gameObject.AddComponent<Button>();
            buyBtn.transition = Selectable.Transition.None;
            buy.gameObject.AddComponent<ShopPressFeedback>();
            br.DOScale(1.05f, 0.7f).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetDelay(0.45f).SetUpdate(true);

            // Close (X)
            var close = NewImage("Close", panel, closeSprite, Color.white, true);
            var cr = close.rectTransform;
            cr.anchorMin = cr.anchorMax = new Vector2(1f, 1f);
            cr.sizeDelta = new Vector2(76f, 76f) * u;
            cr.anchoredPosition = new Vector2(-20f * u, -20f * u);
            close.raycastTarget = true;
            var closeBtn = close.gameObject.AddComponent<Button>();
            closeBtn.transition = Selectable.Transition.None;
            close.gameObject.AddComponent<ShopPressFeedback>();

            bool done = false;
            Action cancel = () =>
            {
                if (done) return;
                done = true;
                Sfx(clickSound);
                ClosePopup(root, dim, panel, () => isBusy = false);
            };
            closeBtn.onClick.AddListener(() => cancel());
            var dimBtn = dim.gameObject.AddComponent<Button>();
            dimBtn.transition = Selectable.Transition.None;
            dimBtn.onClick.AddListener(() => cancel());

            buyBtn.onClick.AddListener(() =>
            {
                if (done) return;
                done = true;
                ClosePopup(root, dim, panel, () =>
                {
                    isBusy = false;
                    onConfirm?.Invoke();
                });
            });

            // Entrance
            panel.localScale = Vector3.one * 0.5f;
            panel.DOScale(1f, 0.4f).SetEase(Ease.OutBack, 1.6f).SetUpdate(true);
            holder.localScale = Vector3.zero;
            holder.DOScale(1f, 0.45f).SetDelay(0.12f).SetEase(Ease.OutBack, 2f).SetUpdate(true);
        }

        private void ShowCardReward(ShopOffer offer)
        {
            isBusy = true;
            Image dim;
            var root = CreatePopupRoot("CardReward", out dim, 0.8f);
            var stage = NewRect("Stage", root);
            stage.anchorMin = stage.anchorMax = new Vector2(0.5f, 0.5f);
            stage.sizeDelta = new Vector2(700f, 900f) * u;

            AddGlowAndRays(stage, new Vector2(0f, 60f * u), 620f * u);

            var title = NewText("Title", stage, "NEW CARDS!", 64f * u, new Color(1f, 0.86f, 0.3f, 1f), TextAlignmentOptions.Center);
            title.rectTransform.anchorMin = title.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            title.rectTransform.sizeDelta = new Vector2(700f, 100f) * u;
            title.rectTransform.anchoredPosition = new Vector2(0f, -40f * u);

            var card = NewIcon("Card", stage, offer.icon, new Vector2(330f, 440f) * u);
            card.anchoredPosition = new Vector2(0f, 60f * u);

            var count = NewText("Count", stage, "x" + offer.amount, 72f * u, Color.white, TextAlignmentOptions.Center);
            count.rectTransform.sizeDelta = new Vector2(400f, 100f) * u;
            count.rectTransform.anchoredPosition = new Vector2(0f, -220f * u);
            var nameText = NewText("Name", stage, offer.title, 44f * u, TitleWhite, TextAlignmentOptions.Center);
            nameText.rectTransform.sizeDelta = new Vector2(600f, 70f) * u;
            nameText.rectTransform.anchoredPosition = new Vector2(0f, -290f * u);

            var collect = BuildCollectButton(stage);

            // Sequence: title drop, card flip-in, count pop, collect
            title.rectTransform.localScale = Vector3.zero;
            card.localScale = new Vector3(0f, 1.2f, 1f);
            count.rectTransform.localScale = Vector3.zero;
            nameText.alpha = 0f;
            collect.localScale = Vector3.zero;

            var seq = DOTween.Sequence().SetUpdate(true).SetTarget(root);
            seq.Append(title.rectTransform.DOScale(1f, 0.35f).SetEase(Ease.OutBack, 2f));
            seq.Append(card.DOScale(1f, 0.45f).SetEase(Ease.OutBack, 1.8f));
            seq.AppendCallback(() =>
            {
                Sfx(chestOpenSound != null ? chestOpenSound : purchaseSound);
                SpawnSparkles(stage, card.anchoredPosition, 22, null);
            });
            seq.Append(count.rectTransform.DOScale(1f, 0.3f).SetEase(Ease.OutBack, 3f));
            seq.Join(DOTween.To(() => nameText.alpha, a => nameText.alpha = a, 1f, 0.3f));
            seq.Append(collect.DOScale(1f, 0.3f).SetEase(Ease.OutBack, 2f));
            seq.AppendCallback(() => collect.DOScale(1.06f, 0.6f).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetUpdate(true));
            card.DOAnchorPosY(card.anchoredPosition.y + 12f * u, 1.2f).SetDelay(0.8f).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetUpdate(true);

            var btn = collect.GetComponent<Button>();
            bool done = false;
            btn.onClick.AddListener(() =>
            {
                if (done) return;
                done = true;
                Sfx(clickSound);
                // Card flies toward the Cards tab of the bottom nav
                var target = GetNavTab(cardsTabIndex);
                if (target != null) FlyIcons(offer.icon, card, target, 1, 160f * u, null);
                card.gameObject.SetActive(false);
                ClosePopup(root, dim, stage, () => isBusy = false);
            });
        }

        private void ShowChestReward(ShopOffer offer, ChestRoll roll)
        {
            isBusy = true;
            Image dim;
            var root = CreatePopupRoot("ChestReward", out dim, 0.82f);
            var stage = NewRect("Stage", root);
            stage.anchorMin = stage.anchorMax = new Vector2(0.5f, 0.5f);
            stage.sizeDelta = new Vector2(860f, 1100f) * u;

            var glowGroup = AddGlowAndRays(stage, new Vector2(0f, 150f * u), 700f * u);
            glowGroup.alpha = 0f;

            var title = NewText("Title", stage, offer.title.ToUpperInvariant(), 64f * u, new Color(1f, 0.86f, 0.3f, 1f), TextAlignmentOptions.Center);
            title.rectTransform.anchorMin = title.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            title.rectTransform.sizeDelta = new Vector2(820f, 100f) * u;
            title.rectTransform.anchoredPosition = new Vector2(0f, -40f * u);

            var chest = NewIcon("Chest", stage, offer.icon, new Vector2(460f, 330f) * u);
            chest.anchoredPosition = new Vector2(0f, 150f * u);
            var chestImg = chest.GetComponentInChildren<Image>();
            Sprite openSprite = ResolveChestOpenSprite(offer.chestType);

            var tapHint = NewText("Tap", stage, "Tap to open!", 40f * u, Color.white, TextAlignmentOptions.Center);
            tapHint.rectTransform.sizeDelta = new Vector2(600f, 70f) * u;
            tapHint.rectTransform.anchoredPosition = new Vector2(0f, -60f * u);
            tapHint.alpha = 0f;

            // Rewards row
            var items = new List<RectTransform>();
            var itemSprites = new List<Sprite>();
            var row = NewRect("Rewards", stage);
            row.sizeDelta = new Vector2(820f, 300f) * u;
            row.anchoredPosition = new Vector2(0f, -170f * u);
            items.Add(BuildRewardItem(row, coinStackSprite != null ? coinStackSprite : coinSprite, "+" + roll.coins.ToString("N0"), "Coins", new Vector2(-270f * u, 0f), false));
            itemSprites.Add(coinSprite);
            if (roll.army != null)
            {
                items.Add(BuildRewardItem(row, roll.army.cardSprite, "x" + roll.armyCopies, roll.army.displayName, new Vector2(0f, 0f), true));
                itemSprites.Add(roll.army.cardSprite);
            }
            if (roll.power != null)
            {
                items.Add(BuildRewardItem(row, roll.power.cardSprite, "x" + roll.powerCopies, roll.power.displayName, new Vector2(270f * u, 0f), true));
                itemSprites.Add(roll.power.cardSprite);
            }
            foreach (var it in items) it.localScale = Vector3.zero;

            var collect = BuildCollectButton(stage);
            collect.localScale = Vector3.zero;

            // Entrance: chest drops in, then wobbles until tapped (or auto-opens)
            title.rectTransform.localScale = Vector3.zero;
            chest.localScale = Vector3.zero;
            var intro = DOTween.Sequence().SetUpdate(true).SetTarget(root);
            intro.Append(title.rectTransform.DOScale(1f, 0.35f).SetEase(Ease.OutBack, 2f));
            intro.Append(chest.DOScale(1f, 0.5f).SetEase(Ease.OutBounce));
            intro.Join(DOTween.To(() => tapHint.alpha, a => tapHint.alpha = a, 1f, 0.3f).SetDelay(0.3f));

            var wobble = DOTween.Sequence().SetUpdate(true).SetTarget(root)
                .PrependInterval(0.9f)
                .Append(chest.DOPunchRotation(new Vector3(0, 0, 8f), 0.5f, 10, 0.5f))
                .Join(chest.DOPunchScale(new Vector3(0.06f, -0.06f, 0f), 0.5f, 8, 0.5f))
                .AppendInterval(0.6f)
                .SetLoops(-1);

            bool opened = false;
            bool collected = false;

            Action open = () =>
            {
                if (opened) return;
                opened = true;
                wobble.Kill();
                chest.localRotation = Quaternion.identity;
                DOTween.To(() => tapHint.alpha, a => tapHint.alpha = a, 0f, 0.15f).SetUpdate(true);

                var seq = DOTween.Sequence().SetUpdate(true).SetTarget(root);
                // three escalating shakes
                for (int i = 0; i < 3; i++)
                {
                    float s = 0.08f + i * 0.05f;
                    seq.Append(chest.DOPunchScale(new Vector3(s, -s, 0f), 0.22f, 10, 0.4f));
                    seq.Join(chest.DOShakeAnchorPos(0.22f, (6f + i * 6f) * u, 30, 90f, false, false));
                    seq.AppendInterval(0.05f);
                }
                seq.AppendCallback(() =>
                {
                    Sfx(chestOpenSound != null ? chestOpenSound : purchaseSound);
                    PlayChestSystemSound(c => c.PlayOpenChestSound());
                    if (openSprite != null && chestImg != null)
                    {
                        chestImg.sprite = openSprite;
                        chestImg.preserveAspect = true;
                    }
                    SpawnFlash(root);
                    SpawnSparkles(stage, chest.anchoredPosition, 28, null);
                    chest.localScale = Vector3.one;
                    chest.DOPunchScale(Vector3.one * 0.3f, 0.5f, 6, 0.6f).SetUpdate(true);
                    glowGroup.DOFade(1f, 0.3f).SetUpdate(true);
                });
                seq.AppendInterval(0.35f);
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    seq.Append(it.DOScale(1f, 0.38f).SetEase(Ease.OutBack, 2.4f));
                    seq.Join(it.DOPunchRotation(new Vector3(0, 0, 12f), 0.38f, 8, 0.6f));
                    int idx = i;
                    seq.AppendCallback(() =>
                    {
                        PlayChestSystemSound(c => c.PlayCardFlipSound());
                        SpawnSparkles(row, items[idx].anchoredPosition, 8, null);
                    });
                    seq.AppendInterval(0.08f);
                }
                seq.Append(collect.DOScale(1f, 0.3f).SetEase(Ease.OutBack, 2f));
                seq.AppendCallback(() => collect.DOScale(1.06f, 0.6f).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetUpdate(true));
            };

            // Tap anywhere to open
            var dimBtn = dim.gameObject.AddComponent<Button>();
            dimBtn.transition = Selectable.Transition.None;
            dimBtn.onClick.AddListener(() => open());
            var chestBtn = chestImg.gameObject.AddComponent<Button>();
            chestBtn.transition = Selectable.Transition.None;
            chestImg.raycastTarget = true;
            chestBtn.onClick.AddListener(() => open());
            DOVirtual.DelayedCall(2.6f, () => open()).SetUpdate(true).SetTarget(root);

            collect.GetComponent<Button>().onClick.AddListener(() =>
            {
                if (collected || !opened) return;
                collected = true;
                Sfx(clickSound);
                PlayChestSystemSound(c => c.PlayCollectSound());
                // coins to header, cards to the Cards tab
                FlyIcons(coinSprite, items[0], coinIconRT, 14, 60f * u, () => ReleaseCoinHold());
                var cardsTab = GetNavTab(cardsTabIndex);
                for (int i = 1; i < items.Count; i++)
                {
                    var img = items[i].Find("Icon") as RectTransform;
                    Sprite s = itemSprites[i];
                    if (cardsTab != null && s != null) FlyIcons(s, img != null ? img : items[i], cardsTab, 1, 120f * u, null);
                }
                foreach (var it in items) it.gameObject.SetActive(false);
                ClosePopup(root, dim, stage, () => isBusy = false);
            });
        }

        private RectTransform BuildRewardItem(RectTransform row, Sprite sprite, string amount, string label, Vector2 pos, bool isCard)
        {
            var item = NewRect("Reward", row);
            item.sizeDelta = new Vector2(240f, 300f) * u;
            item.anchoredPosition = pos;

            var icon = NewIcon("Icon", item, sprite, isCard ? new Vector2(150f, 200f) * u : new Vector2(190f, 150f) * u);
            icon.anchoredPosition = new Vector2(0f, 40f * u);

            var amt = NewText("Amount", item, amount, 46f * u, Color.white, TextAlignmentOptions.Center);
            amt.rectTransform.sizeDelta = new Vector2(240f, 60f) * u;
            amt.rectTransform.anchoredPosition = new Vector2(0f, -88f * u);

            var lbl = NewText("Label", item, label, 28f * u, new Color(0.8f, 0.88f, 1f, 1f), TextAlignmentOptions.Center);
            lbl.rectTransform.sizeDelta = new Vector2(240f, 44f) * u;
            lbl.rectTransform.anchoredPosition = new Vector2(0f, -132f * u);
            lbl.enableAutoSizing = true;
            lbl.fontSizeMin = 16f * u;
            lbl.fontSizeMax = 28f * u;
            return item;
        }

        private RectTransform BuildCollectButton(RectTransform parent)
        {
            var img = NewImage("Collect", parent, buyButtonSprite, Color.white, false);
            var rt = img.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.sizeDelta = new Vector2(360f, 100f) * u;
            rt.anchoredPosition = new Vector2(0f, 30f * u);
            img.raycastTarget = true;
            var t = NewText("Label", rt, "COLLECT", 48f * u, Color.white, TextAlignmentOptions.Center);
            Stretch(t.rectTransform, 0f, 8f * u, 0f, 0f);
            var b = img.gameObject.AddComponent<Button>();
            b.transition = Selectable.Transition.None;
            img.gameObject.AddComponent<ShopPressFeedback>();
            return rt;
        }

        private CanvasGroup AddGlowAndRays(RectTransform parent, Vector2 center, float size)
        {
            var holder = NewRect("GlowRays", parent);
            holder.anchoredPosition = center;
            holder.sizeDelta = new Vector2(size, size);
            var cg = holder.gameObject.AddComponent<CanvasGroup>();
            cg.blocksRaycasts = false;
            if (glowSprite != null)
            {
                var glow = NewImage("Glow", holder, glowSprite, new Color(1f, 0.85f, 0.4f, 0.9f), true);
                glow.rectTransform.sizeDelta = new Vector2(size * 1.1f, size * 1.1f);
                glow.rectTransform.DOScale(1.08f, 1.2f).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetUpdate(true);
            }
            if (raysSprite != null)
            {
                var rays = NewImage("Rays", holder, raysSprite, new Color(1f, 0.95f, 0.7f, 0.45f), true);
                rays.rectTransform.sizeDelta = new Vector2(size * 1.3f, size * 1.3f);
                rays.rectTransform.DOLocalRotate(new Vector3(0, 0, -360f), 10f, RotateMode.FastBeyond360)
                    .SetEase(Ease.Linear).SetLoops(-1).SetUpdate(true);
                var rays2 = NewImage("Rays2", holder, raysSprite, new Color(1f, 1f, 1f, 0.2f), true);
                rays2.rectTransform.sizeDelta = new Vector2(size * 1.05f, size * 1.05f);
                rays2.rectTransform.DOLocalRotate(new Vector3(0, 0, 360f), 14f, RotateMode.FastBeyond360)
                    .SetEase(Ease.Linear).SetLoops(-1).SetUpdate(true);
            }
            return cg;
        }

        // ═════════════════════════════ FX ═════════════════════════════

        private void ShowToast(string message, Color bg)
        {
            if (popupLayer == null) return;
            popupLayer.SetAsLastSibling();
            var toast = NewRect("Toast", popupLayer);
            toast.anchorMin = toast.anchorMax = new Vector2(0.5f, 1f);
            toast.pivot = new Vector2(0.5f, 1f);
            toast.sizeDelta = new Vector2(640f, 96f) * u;
            toast.anchoredPosition = new Vector2(0f, -200f * u);
            var img = toast.gameObject.AddComponent<Image>();
            img.sprite = roundedSprite;
            img.type = roundedSprite != null && roundedSprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
            img.color = bg;
            img.raycastTarget = false;
            var cg = toast.gameObject.AddComponent<CanvasGroup>();
            cg.blocksRaycasts = false;
            var t = NewText("Text", toast, message, 38f * u, Color.white, TextAlignmentOptions.Center);
            Stretch(t.rectTransform, 20f * u, 0f, 20f * u, 0f);
            t.enableAutoSizing = true;
            t.fontSizeMin = 20f * u;
            t.fontSizeMax = 38f * u;

            toast.localScale = Vector3.one * 0.6f;
            cg.alpha = 0f;
            var seq = DOTween.Sequence().SetUpdate(true);
            seq.Append(toast.DOScale(1f, 0.3f).SetEase(Ease.OutBack, 2f));
            seq.Join(cg.DOFade(1f, 0.15f));
            seq.AppendInterval(1.4f);
            seq.Append(cg.DOFade(0f, 0.3f));
            seq.Join(toast.DOAnchorPosY(toast.anchoredPosition.y + 40f * u, 0.3f));
            seq.OnComplete(() => { if (toast != null) Destroy(toast.gameObject); });
        }

        private void SpawnFlash(RectTransform parent)
        {
            var flash = NewRect("Flash", parent);
            Stretch(flash);
            var img = flash.gameObject.AddComponent<Image>();
            img.color = new Color(1f, 1f, 0.92f, 0.85f);
            img.raycastTarget = false;
            img.DOFade(0f, 0.4f).SetEase(Ease.OutQuad).SetUpdate(true).OnComplete(() => Destroy(flash.gameObject));
        }

        private void SpawnSparkles(RectTransform parent, Vector2 at, int count, Color? tint)
        {
            if (sparkleSprite == null || parent == null) return;
            for (int i = 0; i < count; i++)
            {
                var sp = NewImage("Sparkle", parent, sparkleSprite, tint ?? new Color(1f, 0.92f, 0.55f, 1f), true);
                var rt = sp.rectTransform;
                float size = UnityEngine.Random.Range(26f, 58f) * u;
                rt.sizeDelta = new Vector2(size, size);
                rt.anchoredPosition = at;
                rt.localScale = Vector3.zero;
                float ang = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
                float dist = UnityEngine.Random.Range(90f, 260f) * u;
                Vector2 to = at + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * dist;
                float dur = UnityEngine.Random.Range(0.45f, 0.8f);
                var seq = DOTween.Sequence().SetUpdate(true);
                seq.Append(rt.DOScale(1f, dur * 0.3f).SetEase(Ease.OutBack));
                seq.Join(rt.DOAnchorPos(to, dur).SetEase(Ease.OutCubic));
                seq.Join(rt.DOLocalRotate(new Vector3(0, 0, UnityEngine.Random.Range(-180f, 180f)), dur));
                seq.Insert(dur * 0.55f, sp.DOFade(0f, dur * 0.45f));
                seq.OnComplete(() => { if (sp != null) Destroy(sp.gameObject); });
            }
        }

        /// <summary>Spawns icons that burst out of <paramref name="from"/> and home in on <paramref name="target"/>.</summary>
        private void FlyIcons(Sprite sprite, RectTransform from, RectTransform target, int count, float size, Action onAllArrived)
        {
            if (popupLayer == null || sprite == null || from == null || target == null)
            {
                onAllArrived?.Invoke();
                return;
            }
            popupLayer.SetAsLastSibling();
            Vector2 start = popupLayer.InverseTransformPoint(from.TransformPoint(from.rect.center));
            Vector2 end = popupLayer.InverseTransformPoint(target.TransformPoint(target.rect.center));
            int remaining = count;

            for (int i = 0; i < count; i++)
            {
                var holder = NewIcon("Fly", popupLayer, sprite, new Vector2(size, size));
                holder.anchorMin = holder.anchorMax = new Vector2(0.5f, 0.5f);
                // popupLayer is stretched: convert local point (relative to pivot) into anchored position
                holder.anchoredPosition = start - (Vector2)popupLayer.rect.center;
                holder.localScale = Vector3.zero;
                Vector2 scatter = holder.anchoredPosition + UnityEngine.Random.insideUnitCircle * (count > 1 ? 130f * u : 0f);
                Vector2 dest = end - (Vector2)popupLayer.rect.center;

                var seq = DOTween.Sequence().SetUpdate(true);
                seq.AppendInterval(i * 0.045f);
                seq.Append(holder.DOScale(1f, 0.2f).SetEase(Ease.OutBack));
                seq.Join(holder.DOAnchorPos(scatter, 0.28f).SetEase(Ease.OutCubic));
                seq.AppendInterval(0.06f);
                seq.Append(holder.DOAnchorPos(dest, 0.48f).SetEase(Ease.InCubic));
                seq.Join(holder.DOScale(0.55f, 0.48f).SetEase(Ease.InQuad));
                seq.OnComplete(() =>
                {
                    Destroy(holder.gameObject);
                    if (target != null)
                    {
                        target.DOKill(true);
                        target.DOPunchScale(Vector3.one * 0.28f, 0.25f, 6, 0.6f).SetUpdate(true);
                    }
                    if (coinSound != null) Sfx(coinSound); else PlayChestSystemSound(c => c.PlayCoinTickSound());
                    remaining--;
                    if (remaining == 0) onAllArrived?.Invoke();
                });
            }
        }

        // ═════════════════════════════ Counters ═════════════════════════════

        private void HandleCoinsChanged(int oldValue, int newValue)
        {
            if (coinDisplayHold > 0) return;
            AnimateCoins(newValue);
            RefreshAllCellStates();
        }

        private void HandleGemsChanged(int oldValue, int newValue)
        {
            if (gemDisplayHold > 0) { RefreshAllCellStates(); return; }
            AnimateGems(newValue);
            RefreshAllCellStates();
        }

        private void ReleaseCoinHold()
        {
            coinDisplayHold = Mathf.Max(0, coinDisplayHold - 1);
            if (coinDisplayHold == 0) AnimateCoins(PlayerWallet.Coins);
        }

        private void ReleaseGemHold()
        {
            gemDisplayHold = Mathf.Max(0, gemDisplayHold - 1);
            if (gemDisplayHold == 0) AnimateGems(PlayerWallet.Gems);
            RefreshAllCellStates();
        }

        private void AnimateCoins(int to)
        {
            coinCountTween?.Kill();
            int from = shownCoins;
            bool up = to > from;
            coinCountTween = DOTween.To(() => shownCoins, x =>
            {
                shownCoins = x;
                SetCounterTexts(shownCoins, shownGems);
            }, to, up ? 0.9f : 0.5f).SetEase(Ease.OutCubic).SetUpdate(true)
            .OnComplete(() => BounceCounter(coinText, coinIconRT, up));
        }

        private void AnimateGems(int to)
        {
            gemCountTween?.Kill();
            int from = shownGems;
            bool up = to > from;
            gemCountTween = DOTween.To(() => shownGems, x =>
            {
                shownGems = x;
                SetCounterTexts(shownCoins, shownGems);
            }, to, up ? 0.9f : 0.5f).SetEase(Ease.OutCubic).SetUpdate(true)
            .OnComplete(() => BounceCounter(gemText, gemIconRT, up));
        }

        private void BounceCounter(TextMeshProUGUI text, RectTransform icon, bool up)
        {
            if (text != null)
            {
                text.rectTransform.DOKill(true);
                text.rectTransform.DOPunchScale(Vector3.one * (up ? 0.32f : 0.15f), 0.45f, 7, 0.6f).SetUpdate(true);
            }
            if (icon != null)
            {
                icon.DOKill(true);
                icon.DOPunchScale(Vector3.one * (up ? 0.35f : 0.15f), 0.45f, 7, 0.6f).SetUpdate(true);
            }
        }

        private void RefreshCountersInstant()
        {
            coinCountTween?.Kill();
            gemCountTween?.Kill();
            if (coinDisplayHold == 0) shownCoins = PlayerWallet.Coins;
            if (gemDisplayHold == 0) shownGems = PlayerWallet.Gems;
            SetCounterTexts(shownCoins, shownGems);
        }

        private void SetCounterTexts(int coins, int gems)
        {
            if (coinText != null) coinText.text = coins.ToString("N0");
            if (gemText != null) gemText.text = gems.ToString("N0");
            SetHomeCounters(coins, gems);
        }

        private void FindHomeCounters()
        {
            if (canvasRect == null) return;
            var top = FindDeep(canvasRect, "toppanel");
            if (top == null) return;
            var c = FindDeep(top, "coinCounter");
            var g = FindDeep(top, "gemsCounter");
            if (c != null) homeCoinText = c.GetComponentInChildren<TMP_Text>(true);
            if (g != null) homeGemText = g.GetComponentInChildren<TMP_Text>(true);

            if (hookHomeCurrencyCounters)
            {
                HookCounterButton(c, () => OpenViaNav(() => coinsSection));
                HookCounterButton(g, () => OpenViaNav(() => gemsSection));
            }
        }

        private void HookCounterButton(Transform t, Action action)
        {
            if (t == null || t.GetComponent<Graphic>() == null) return;
            var btn = t.GetComponent<Button>();
            if (btn == null)
            {
                btn = t.gameObject.AddComponent<Button>();
                btn.transition = Selectable.Transition.None;
            }
            btn.onClick.AddListener(() => action());
        }

        /// <summary>Opens the shop through the Shop nav tab (keeps the nav highlight in sync), then focuses a section.</summary>
        private void OpenViaNav(Func<SectionView> section)
        {
            if (isOpen) { StartCoroutine(FocusSectionRoutine(section(), 0f)); return; }
            var tab = GetNavTab(shopTabIndex);
            var btn = tab != null ? tab.GetComponent<Button>() : null;
            if (btn != null && hookBottomNav)
            {
                btn.onClick.Invoke();   // MainMenuController highlight + our Open()
                StartCoroutine(FocusSectionRoutine(section(), 0.35f));
            }
            else OpenInternal(section);
        }

        private void SetHomeCounters(int coins, int gems)
        {
            if (homeCoinText != null) homeCoinText.text = coins.ToString("N0");
            if (homeGemText != null) homeGemText.text = gems.ToString("N0");
        }

        private void OpenAtCoinsFromHeader() => StartCoroutine(FocusSectionRoutine(coinsSection, 0f));
        private void OpenAtGemsFromHeader() => StartCoroutine(FocusSectionRoutine(gemsSection, 0f));

        // ═════════════════════════════ Daily cycle ═════════════════════════════

        private void LoadDailyState()
        {
            long ticks;
            if (long.TryParse(PlayerPrefs.GetString(PREF_CYCLE_START, ""), out ticks) && ticks > 0)
                cycleStartUtc = new DateTime(ticks, DateTimeKind.Utc);
            else
            {
                cycleStartUtc = DateTime.UtcNow;
                PlayerPrefs.SetString(PREF_CYCLE_START, cycleStartUtc.Ticks.ToString());
            }
            cycleIndex = PlayerPrefs.GetInt(PREF_CYCLE_INDEX, 0);
            purchased.Clear();
            foreach (var id in PlayerPrefs.GetString(PREF_PURCHASED, "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                purchased.Add(id);
            CheckCycleElapsed();
        }

        private void SaveDailyState()
        {
            PlayerPrefs.SetString(PREF_CYCLE_START, cycleStartUtc.Ticks.ToString());
            PlayerPrefs.SetInt(PREF_CYCLE_INDEX, cycleIndex);
            PlayerPrefs.SetString(PREF_PURCHASED, string.Join(",", purchased));
            PlayerPrefs.Save();
        }

        private TimeSpan Period => TimeSpan.FromHours(Mathf.Max(0.01f, refreshHours));

        /// <summary>Returns true when a new 24h cycle started (and resets the purchased flags).</summary>
        private bool CheckCycleElapsed()
        {
            var now = DateTime.UtcNow;
            if (now < cycleStartUtc) { cycleStartUtc = now; SaveDailyState(); return false; } // clock moved back
            var elapsed = now - cycleStartUtc;
            if (elapsed < Period) return false;

            long cyclesPassed = elapsed.Ticks / Period.Ticks;
            cycleStartUtc = cycleStartUtc.AddTicks(cyclesPassed * Period.Ticks);
            cycleIndex += (int)Mathf.Min(cyclesPassed, 10000);
            purchased.Clear();
            SaveDailyState();
            return true;
        }

        private string FormatRemaining()
        {
            var remaining = (cycleStartUtc + Period) - DateTime.UtcNow;
            if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;
            if (remaining.TotalHours >= 1) return $"{(int)remaining.TotalHours}h {remaining.Minutes:00}m";
            return $"{remaining.Minutes}m {remaining.Seconds:00}s";
        }

        private void UpdateTimerText()
        {
            if (timerText != null) timerText.text = "New in " + FormatRemaining();
        }

        private void OnDailyRefresh(bool animate)
        {
            // Rotate the card offers in place
            var newCards = BuildCardOffersForCycle();
            var cardCells = cells.Where(c => c.offer.kind == ShopRewardKind.CardCopies).ToList();
            for (int i = 0; i < cardCells.Count && i < newCards.Count; i++) ApplyOfferToCell(cardCells[i], newCards[i]);
            RefreshAllCellStates();

            if (!animate) return;
            int k = 0;
            foreach (var c in cells.Where(x => x.offer.limitedDaily))
            {
                var vis = c.visual;
                vis.DOKill(true);
                DOTween.Sequence().SetUpdate(true)
                    .AppendInterval(k++ * 0.06f)
                    .Append(vis.DOScaleX(0f, 0.15f).SetEase(Ease.InQuad))
                    .Append(vis.DOScaleX(1f, 0.3f).SetEase(Ease.OutBack, 2f));
            }
            ShowToast("New daily offers!", new Color(0.15f, 0.45f, 0.2f, 0.95f));
        }

        // ═════════════════════════════ Scene hooks ═════════════════════════════

        private IEnumerator HookSceneNextFrame()
        {
            yield return null;   // let MainMenuController finish wiring its own tab listeners
            if (bottomNav == null && canvasRect != null)
            {
                var nav = FindDeep(canvasRect, "downpanel");
                if (nav != null) bottomNav = nav as RectTransform;
            }
            EnsureSiblingBelowNav();
            if (!hookBottomNav || bottomNav == null) yield break;

            for (int i = 0; i < bottomNav.childCount; i++)
            {
                var tab = bottomNav.GetChild(i);
                var btn = tab.GetComponent<Button>();
                if (btn == null)
                {
                    if (tab.GetComponent<Graphic>() == null)
                    {
                        var hit = tab.gameObject.AddComponent<Image>();
                        hit.color = new Color(0f, 0f, 0f, 0f);
                    }
                    btn = tab.gameObject.AddComponent<Button>();
                    btn.transition = Selectable.Transition.None;
                }
                int idx = i;
                btn.onClick.AddListener(() => OnNavTabClicked(idx));
            }
        }

        private void OnNavTabClicked(int index)
        {
            if (index == shopTabIndex) Open();
            else Close();
        }

        private RectTransform GetNavTab(int index)
        {
            if (bottomNav == null || index < 0 || index >= bottomNav.childCount) return null;
            return bottomNav.GetChild(index) as RectTransform;
        }

        private void EnsureSiblingBelowNav()
        {
            if (bottomNav == null || bottomNav.parent != transform.parent) return;
            int navIndex = bottomNav.GetSiblingIndex();
            if (transform.GetSiblingIndex() > navIndex) transform.SetSiblingIndex(navIndex);
        }

        private void UpdateViewportBottom()
        {
            if (scrollRectRT == null) return;
            float bottom = 0f;
            if (bottomNav != null && bottomNav.gameObject.activeInHierarchy)
            {
                var corners = new Vector3[4];
                bottomNav.GetWorldCorners(corners);
                float navTop = Mathf.Max(corners[1].y, corners[2].y);
                Vector3 local = pageRoot.InverseTransformPoint(new Vector3(corners[1].x, navTop, corners[1].z));
                // Let the shop scroll under the bottom nav (drawn on top); content keeps bottom padding to clear it.
                bottom = 0f;
            }
            scrollRectRT.offsetMin = new Vector2(0f, bottom);
        }

        // ═════════════════════════════ Resolvers ═════════════════════════════

        private CardInventoryManager ResolveInventory()
        {
            if (CardInventoryManager.Instance != null) return CardInventoryManager.Instance;
            return FindFirstObjectByType<CardInventoryManager>(FindObjectsInactive.Include);
        }

        private CardLibrary ResolveLibrary()
        {
            if (cardLibraryOverride != null) return cardLibraryOverride;
            var inv = ResolveInventory();
            return inv != null ? inv.Library : null;
        }

        private ChestSystemController ResolveChestSystem()
        {
            if (ChestSystemController.Instance != null) return ChestSystemController.Instance;
            return FindFirstObjectByType<ChestSystemController>(FindObjectsInactive.Include);
        }

        private ChestConfig ResolveChestConfig(ChestType type)
        {
            ChestConfig cfg = null;
            var chest = ResolveChestSystem();
            if (chest != null) cfg = chest.GetConfig(type);
            if (cfg == null || cfg.maxCoins <= 0) cfg = ChestConfig.CreateDefault(type);
            return cfg;
        }

        private Sprite ResolveChestOpenSprite(ChestType type)
        {
            var cfg = ResolveChestConfig(type);
            Sprite mine = type == ChestType.Gold ? goldChestOpenSprite : silverChestOpenSprite;
            if (mine != null) return mine;
            return cfg != null ? cfg.openSprite : null;
        }

        private void PlayChestSystemSound(Action<ChestSystemController> play)
        {
            var c = ResolveChestSystem();
            if (c != null && c.isActiveAndEnabled) play(c);
        }

        private void Sfx(AudioClip clip)
        {
            if (clip != null && audioSource != null) KoSAudio.PlayOneShot(audioSource, clip, 1f, "shop");
        }

        private TMP_FontAsset ResolveFont()
        {
            if (canvasRect != null)
            {
                var top = FindDeep(canvasRect, "toppanel");
                if (top != null)
                {
                    var t = top.GetComponentInChildren<TMP_Text>(true);
                    if (t != null && t.font != null) return t.font;
                }
                foreach (var t in canvasRect.GetComponentsInChildren<TMP_Text>(true))
                    if (t.font != null) return t.font;
            }
            return TMP_Settings.defaultFontAsset;
        }

        private static Material CreateOutlineMaterial(TMP_FontAsset f)
        {
            if (f == null || f.material == null) return null;
            var m = new Material(f.material) { name = f.name + " (Shop Outline)" };
            m.EnableKeyword("OUTLINE_ON");
            if (m.HasProperty("_OutlineWidth")) m.SetFloat("_OutlineWidth", 0.22f);
            if (m.HasProperty("_OutlineColor")) m.SetColor("_OutlineColor", new Color(0.06f, 0.08f, 0.24f, 1f));
            if (m.HasProperty("_FaceDilate")) m.SetFloat("_FaceDilate", 0.12f);
            m.EnableKeyword("UNDERLAY_ON");
            if (m.HasProperty("_UnderlayColor")) m.SetColor("_UnderlayColor", new Color(0f, 0f, 0.05f, 0.6f));
            if (m.HasProperty("_UnderlayOffsetY")) m.SetFloat("_UnderlayOffsetY", -0.9f);
            if (m.HasProperty("_UnderlaySoftness")) m.SetFloat("_UnderlaySoftness", 0.15f);
            return m;
        }

        // ═════════════════════════════ Watch-ad button look ═════════════════════════════

        private Sprite playIconSprite;

        /// <summary>White round badge with a green play triangle, drawn once at runtime (no extra art needed).</summary>
        private Sprite PlayIcon
        {
            get
            {
                if (playIconSprite != null) return playIconSprite;
                const int N = 96, SS = 3;
                var tex = new Texture2D(N, N, TextureFormat.RGBA32, false);
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Bilinear;
                var px = new Color32[N * N];
                Color ring = new Color(0.10f, 0.42f, 0.12f, 1f), fill = Color.white, tri = new Color(0.16f, 0.62f, 0.18f, 1f);
                float c = N * 0.5f, rOut = N * 0.48f, rIn = N * 0.42f;
                // triangle pointing right, optically centred
                Vector2 a = new Vector2(N * 0.38f, N * 0.27f), b = new Vector2(N * 0.38f, N * 0.73f), d = new Vector2(N * 0.74f, N * 0.5f);
                for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float r = 0, g = 0, bl = 0, al = 0;
                    for (int sy = 0; sy < SS; sy++)
                    for (int sx = 0; sx < SS; sx++)
                    {
                        var p = new Vector2(x + (sx + 0.5f) / SS, y + (sy + 0.5f) / SS);
                        float dist = Vector2.Distance(p, new Vector2(c, c));
                        Color col = new Color(0, 0, 0, 0);
                        if (dist <= rOut) col = ring;
                        if (dist <= rIn) col = fill;
                        if (dist <= rIn && InTri(p, a, b, d)) col = tri;
                        r += col.r * col.a; g += col.g * col.a; bl += col.b * col.a; al += col.a;
                    }
                    float n = SS * SS;
                    al /= n;
                    px[y * N + x] = al > 0f ? new Color(r / n / al, g / n / al, bl / n / al, al) : new Color(0, 0, 0, 0);
                }
                tex.SetPixels32(px);
                tex.Apply(false, true);
                playIconSprite = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), 100f);
                playIconSprite.name = "PlayIcon";
                return playIconSprite;
            }
        }

        private static bool InTri(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = (p.x - b.x) * (a.y - b.y) - (a.x - b.x) * (p.y - b.y);
            float d2 = (p.x - c.x) * (b.y - c.y) - (b.x - c.x) * (p.y - c.y);
            float d3 = (p.x - a.x) * (c.y - a.y) - (c.x - a.x) * (p.y - a.y);
            bool neg = d1 < 0 || d2 < 0 || d3 < 0, pos = d1 > 0 || d2 > 0 || d3 > 0;
            return !(neg && pos);
        }

        private void SetAdLook(OfferCellView v, bool on)
        {
            if (v == null || v.priceGem == null) return;
            bool was = v.adLook;
            v.adLook = on;
            var gemHolder = v.priceGem.transform.parent != null ? v.priceGem.transform.parent.parent as RectTransform : null;
            if (on && v.adPlay == null && gemHolder != null)
            {
                v.adPlay = NewImage("Play", gemHolder, PlayIcon, Color.white, true);
                Stretch(v.adPlay.rectTransform, -4f * u, -4f * u, -4f * u, -4f * u);
            }
            if (v.adPlay != null) v.adPlay.gameObject.SetActive(on);
            v.priceGem.enabled = !on;
            if (on && v.adShineClip == null && v.buttonImage != null)
            {
                v.adShineClip = NewRect("AdShine", v.buttonImage.rectTransform);
                Stretch(v.adShineClip, 8f * u, 12f * u, 8f * u, 6f * u);
                v.adShineClip.gameObject.AddComponent<RectMask2D>();
                v.adShineClip.SetSiblingIndex(0);
                var bar = NewImage("Bar", v.adShineClip, null, new Color(1f, 1f, 1f, 0.38f), false);
                v.adShine = bar.rectTransform;
                v.adShine.anchorMin = v.adShine.anchorMax = new Vector2(0f, 0.5f);
                v.adShine.sizeDelta = new Vector2(30f * u, 220f * u);
                v.adShine.anchoredPosition = new Vector2(-60f * u, 0f);
                v.adShine.localRotation = Quaternion.Euler(0f, 0f, -24f);
            }
            if (v.adShineClip != null) v.adShineClip.gameObject.SetActive(on);
            if (!on && was && v.priceText != null)
            {
                var inner = v.priceText.rectTransform.parent as RectTransform;
                if (inner != null) { inner.DOKill(); inner.localScale = Vector3.one; }
            }
            if (on && !was && isOpen && v.visual != null) StartAdButtonIdle(v, 0);
        }

        private void StartAdButtonIdle(OfferCellView c, int i)
        {
            if (c == null || c.priceText == null) return;
            var inner = c.priceText.rectTransform.parent as RectTransform;
            if (inner != null)
            {
                inner.DOKill();
                inner.localScale = Vector3.one;
                idleTweens.Add(inner.DOScale(1.08f, 0.55f).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetDelay(i * 0.15f).SetUpdate(true));
            }
            if (c.adShine != null)
            {
                var sh = c.adShine;
                sh.DOKill();
                var seq = DOTween.Sequence()
                    .AppendInterval(0.4f + i * 0.35f)
                    .AppendCallback(() => { if (sh != null) sh.anchoredPosition = new Vector2(-60f * u, 0f); })
                    .Append(sh.DOAnchorPosX(320f * u, 0.55f).SetEase(Ease.InOutSine))
                    .AppendInterval(1.8f)
                    .SetLoops(-1).SetUpdate(true);
                idleTweens.Add(seq);
            }
        }

        // ═════════════════════════════ Bundle reward reveal ═════════════════════════════
        // Full-screen celebration after a bundle purchase: banner + confetti, every chest is shaken
        // and opened one by one, then all rewards pop in (coins/gems count up) and COLLECT flies them
        // to the wallet / Cards tab. Rewards are already granted before this runs.

        private class RevealState { public bool tap; public bool done; }

        private static readonly Color RevealGold = new Color(1f, 0.84f, 0.25f, 1f);

        private void ShowBundleReward(Siege.LiveOps.LiveOpsOffer b, List<ChestRoll> rolls, int totalCoins, bool holdCoins, bool holdGems)
        {
            isBusy = true;
            Image dim;
            var root = CreatePopupRoot("BundleReward", out dim, 0.9f);
            // extra dark backing so the shop underneath doesn't compete with the rewards
            var back = NewImage("Backing", root, null, new Color(0.02f, 0.03f, 0.1f, 0f), false);
            Stretch(back.rectTransform);
            back.DOFade(0.75f, 0.25f).SetUpdate(true);
            var st = new RevealState();
            var dimBtn = dim.gameObject.AddComponent<Button>();
            dimBtn.transition = Selectable.Transition.None;
            dimBtn.onClick.AddListener(() => st.tap = true);
            StartCoroutine(BundleRevealRoutine(b, rolls, totalCoins, holdCoins, holdGems, root, dim, st));
        }

        private IEnumerator WaitOrTap(float seconds, RevealState st)
        {
            st.tap = false;
            float end = Time.unscaledTime + seconds;
            while (Time.unscaledTime < end && !st.tap) yield return null;
            st.tap = false;
        }

        private IEnumerator BundleRevealRoutine(Siege.LiveOps.LiveOpsOffer b, List<ChestRoll> rolls, int totalCoins,
                                                bool holdCoins, bool holdGems, RectTransform root, Image dim, RevealState st)
        {
            var stage = NewRect("Stage", root);
            stage.anchorMin = stage.anchorMax = new Vector2(0.5f, 0.5f);
            stage.sizeDelta = new Vector2(900f, 1560f) * u;

            var glow = AddGlowAndRays(stage, new Vector2(0f, 300f * u), 760f * u);
            glow.alpha = 0f;

            var banner = NewText("Banner", stage, "BUNDLE UNLOCKED!", 76f * u, RevealGold, TextAlignmentOptions.Center);
            banner.rectTransform.anchorMin = banner.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            banner.rectTransform.sizeDelta = new Vector2(880f, 110f) * u;
            banner.rectTransform.anchoredPosition = new Vector2(0f, -70f * u);
            banner.enableAutoSizing = true;
            banner.fontSizeMin = 40f * u;
            banner.fontSizeMax = 76f * u;

            var sub = NewText("Title", stage, (b.title ?? "").ToUpperInvariant(), 46f * u, Color.white, TextAlignmentOptions.Center);
            sub.rectTransform.anchorMin = sub.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            sub.rectTransform.sizeDelta = new Vector2(860f, 70f) * u;
            sub.rectTransform.anchoredPosition = new Vector2(0f, -160f * u);
            sub.alpha = 0f;

            Sprite heroSprite;
            if (!bundleHeroSprites.TryGetValue(b.id ?? "", out heroSprite) || heroSprite == null) heroSprite = MakeBundleOffer(b).icon;
            float heroBox = heroSprite != null && heroSprite == RoyalChest ? 1.45f : 1f; // Master chest PNG has wide margins
            var hero = NewIcon("Hero", stage, heroSprite, new Vector2(440f, 340f) * u * heroBox);
            hero.anchoredPosition = new Vector2(0f, 300f * u);
            var heroImg = hero.GetComponentInChildren<Image>();
            var heroFit = hero.Find("Fit");

            var hint = NewText("Hint", stage, "", 34f * u, new Color(0.85f, 0.9f, 1f, 1f), TextAlignmentOptions.Center);
            hint.rectTransform.anchorMin = hint.rectTransform.anchorMax = new Vector2(0.5f, 0f);
            hint.rectTransform.sizeDelta = new Vector2(800f, 60f) * u;
            hint.rectTransform.anchoredPosition = new Vector2(0f, 190f * u);
            hint.alpha = 0f;

            // ── Intro ──
            Sfx(purchaseSound);
            SpawnFlash(root);
            SpawnConfetti(root, 60);
            banner.rectTransform.localScale = Vector3.zero;
            hero.localScale = Vector3.zero;
            hero.anchoredPosition = new Vector2(0f, 700f * u);
            var intro = DOTween.Sequence().SetUpdate(true).SetTarget(root);
            intro.Append(banner.rectTransform.DOScale(1f, 0.45f).SetEase(Ease.OutBack, 2.6f));
            intro.Join(banner.rectTransform.DOPunchRotation(new Vector3(0f, 0f, 6f), 0.6f, 8, 0.5f));
            intro.Append(DOTween.To(() => sub.alpha, a => sub.alpha = a, 1f, 0.25f));
            intro.Join(hero.DOScale(1f, 0.35f).SetEase(Ease.OutBack));
            intro.Join(hero.DOAnchorPosY(300f * u, 0.55f).SetEase(Ease.OutBounce));
            intro.Join(glow.DOFade(1f, 0.4f));
            intro.AppendCallback(() => { if (stage != null) SpawnSparkles(stage, new Vector2(0f, 300f * u), 18, null); });
            var bannerPulse = banner.rectTransform.DOScale(1.05f, 0.7f).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo)
                .SetDelay(0.9f).SetUpdate(true).SetTarget(root);
            yield return WaitOrTap(1.3f, st);
            if (root == null) yield break;

            // ── Chests, one by one ──
            for (int i = 0; i < rolls.Count; i++)
            {
                var roll = rolls[i];
                bool gold = roll.type == ChestType.Gold;
                Sprite closed = gold ? goldChestSprite : silverChestSprite;
                Sprite open = ResolveChestOpenSprite(roll.type);
                if (open == null) open = gold ? goldChestOpenSprite : silverChestOpenSprite;

                hero.DOKill();
                hero.localRotation = Quaternion.identity;
                hero.localScale = Vector3.zero;
                if (heroImg != null && closed != null) { heroImg.sprite = closed; heroImg.preserveAspect = true; }
                if (heroFit != null) heroFit.localScale = Vector3.one / heroBox;
                hint.text = (gold ? "GOLD CHEST " : "SILVER CHEST ") + (i + 1) + "/" + rolls.Count;
                hint.alpha = 1f;
                hint.rectTransform.DOKill();
                hint.rectTransform.localScale = Vector3.one * 0.6f;
                hint.rectTransform.DOScale(1f, 0.3f).SetEase(Ease.OutBack).SetUpdate(true);

                yield return TweenWait(hero.DOScale(1f, 0.45f).SetEase(Ease.OutBounce).SetUpdate(true));
                if (root == null) yield break;
                // three escalating shakes
                for (int k = 0; k < 3; k++)
                {
                    float s = 0.08f + k * 0.06f;
                    hero.DOPunchScale(new Vector3(s, -s, 0f), 0.2f, 10, 0.4f).SetUpdate(true);
                    yield return TweenWait(hero.DOShakeAnchorPos(0.2f, (6f + k * 7f) * u, 30, 90f, false, false).SetUpdate(true));
                    if (root == null) yield break;
                    hero.anchoredPosition = new Vector2(0f, 300f * u);
                }
                Sfx(chestOpenSound != null ? chestOpenSound : purchaseSound);
                PlayChestSystemSound(c => c.PlayOpenChestSound());
                if (heroImg != null && open != null) heroImg.sprite = open;
                SpawnFlash(root);
                SpawnSparkles(stage, hero.anchoredPosition, 26, null);
                hero.localScale = Vector3.one;
                hero.DOPunchScale(Vector3.one * 0.3f, 0.5f, 6, 0.6f).SetUpdate(true);

                // what came out of this chest
                var row = NewRect("ChestRow", stage);
                row.sizeDelta = new Vector2(860f, 300f) * u;
                row.anchoredPosition = new Vector2(0f, -120f * u);
                var popped = new List<RectTransform>();
                var entries = new List<KeyValuePair<Sprite, string[]>>();
                entries.Add(new KeyValuePair<Sprite, string[]>(coinStackSprite != null ? coinStackSprite : coinSprite, new[] { "+" + roll.coins.ToString("N0"), "Coins", "0" }));
                if (roll.army != null) entries.Add(new KeyValuePair<Sprite, string[]>(roll.army.cardSprite, new[] { "x" + roll.armyCopies, roll.army.displayName, "1" }));
                if (roll.power != null) entries.Add(new KeyValuePair<Sprite, string[]>(roll.power.cardSprite, new[] { "x" + roll.powerCopies, roll.power.displayName, "1" }));
                float gap = 270f * u;
                for (int e = 0; e < entries.Count; e++)
                {
                    var item = BuildRewardItem(row, entries[e].Key, entries[e].Value[0], entries[e].Value[1],
                        new Vector2((e - (entries.Count - 1) * 0.5f) * gap, 0f), entries[e].Value[2] == "1");
                    item.localScale = Vector3.zero;
                    popped.Add(item);
                }
                foreach (var it in popped)
                {
                    it.DOScale(1f, 0.35f).SetEase(Ease.OutBack, 2.4f).SetUpdate(true);
                    it.DOPunchRotation(new Vector3(0f, 0f, 12f), 0.35f, 8, 0.6f).SetUpdate(true);
                    PlayChestSystemSound(c => c.PlayCardFlipSound());
                    SpawnSparkles(row, it.anchoredPosition, 8, null);
                    yield return WaitOrTap(0.22f, st);
                    if (root == null) yield break;
                }
                hint.text = "Tap to continue";
                yield return WaitOrTap(1.4f, st);
                if (root == null) yield break;
                var rowCg = row.gameObject.AddComponent<CanvasGroup>();
                rowCg.DOFade(0f, 0.2f).SetUpdate(true);
                row.DOScale(0.8f, 0.2f).SetUpdate(true);
                yield return WaitOrTap(0.2f, st);
                if (row != null) { KillTree(row); Destroy(row.gameObject); }
            }
            if (root == null) yield break;

            // ── Summary of everything ──
            hint.alpha = 0f;
            if (heroImg != null && heroSprite != null) heroImg.sprite = heroSprite;
            if (heroFit != null) heroFit.localScale = Vector3.one;
            hero.DOKill();
            hero.localRotation = Quaternion.identity;
            hero.DOScale(0.62f, 0.35f).SetEase(Ease.OutBack).SetUpdate(true);
            hero.DOAnchorPosY(340f * u, 0.35f).SetEase(Ease.OutCubic).SetUpdate(true);
            banner.text = "YOU GOT";

            var summary = new List<RewardLine>();
            if (totalCoins > 0) summary.Add(new RewardLine { sprite = coinStackSprite != null ? coinStackSprite : coinSprite, amount = totalCoins, label = "Coins", kind = 1 });
            if (b.gems > 0) summary.Add(new RewardLine { sprite = gemSprite, amount = b.gems, label = "Gems", kind = 2 });
            var cardTotals = new Dictionary<string, RewardLine>();
            Action<CardDefinition, int> addCard = (def, n) =>
            {
                if (def == null || n <= 0) return;
                if (cardTotals.TryGetValue(def.cardId, out var line)) line.amount += n;
                else { line = new RewardLine { sprite = def.cardSprite, amount = n, label = def.displayName, kind = 3 }; cardTotals[def.cardId] = line; summary.Add(line); }
            };
            foreach (var r in rolls) { addCard(r.army, r.armyCopies); addCard(r.power, r.powerCopies); }
            if (b.cards != null)
            {
                var lib = ResolveLibrary();
                foreach (var cg in b.cards) if (cg != null && lib != null) addCard(lib.GetCard(cg.cardId), Mathf.Max(1, cg.copies));
            }
            if (summary.Count > 9) summary.RemoveRange(9, summary.Count - 9);

            var grid = NewRect("Summary", stage);
            grid.sizeDelta = new Vector2(880f, 760f) * u;
            grid.anchoredPosition = new Vector2(0f, -200f * u);
            int cols = summary.Count <= 3 ? Mathf.Max(1, summary.Count) : summary.Count == 4 ? 2 : 3;
            int rowsN = Mathf.CeilToInt(summary.Count / (float)cols);
            float scale = rowsN >= 3 ? 0.74f : rowsN == 2 ? 0.9f : 1f;
            float cw = 280f * u * scale, rh = 340f * u * scale;
            var counterRT = new RectTransform[summary.Count];
            for (int idx = 0; idx < summary.Count; idx++)
            {
                var line = summary[idx];
                int r = idx / cols, c = idx % cols;
                int inRow = Mathf.Min(cols, summary.Count - r * cols);
                var pos = new Vector2((c - (inRow - 1) * 0.5f) * cw, ((rowsN - 1) * 0.5f - r) * rh);
                var item = BuildRewardItem(grid, line.sprite, line.kind == 3 ? "x" + line.amount : "+0", line.label, pos, line.kind == 3);
                item.localScale = Vector3.zero;
                counterRT[idx] = item;
                line.item = item;
            }
            for (int idx = 0; idx < summary.Count; idx++)
            {
                var line = summary[idx];
                var item = line.item;
                item.DOScale(scale, 0.35f).SetEase(Ease.OutBack, 2.4f).SetUpdate(true);
                item.DOPunchRotation(new Vector3(0f, 0f, 10f), 0.35f, 8, 0.6f).SetUpdate(true);
                SpawnSparkles(grid, item.anchoredPosition, 8, null);
                if (line.kind == 3) PlayChestSystemSound(c => c.PlayCardFlipSound());
                else
                {
                    var amt = item.Find("Amount") != null ? item.Find("Amount").GetComponent<TextMeshProUGUI>() : null;
                    if (amt != null)
                    {
                        int target = line.amount;
                        int shown = 0;
                        DOTween.To(() => shown, x => { shown = x; if (amt != null) amt.text = "+" + x.ToString("N0"); }, target, 0.8f)
                            .SetEase(Ease.OutCubic).SetUpdate(true).SetTarget(root)
                            .OnComplete(() => { if (amt != null) amt.rectTransform.DOPunchScale(Vector3.one * 0.25f, 0.3f, 6, 0.6f).SetUpdate(true); });
                    }
                    if (coinSound != null) Sfx(coinSound); else PlayChestSystemSound(c => c.PlayCoinTickSound());
                }
                yield return WaitOrTap(0.16f, st);
                if (root == null) yield break;
            }

            var collect = BuildCollectButton(stage);
            collect.localScale = Vector3.zero;
            collect.DOScale(1f, 0.3f).SetEase(Ease.OutBack, 2f).SetUpdate(true)
                .OnComplete(() => { if (collect != null) collect.DOScale(1.06f, 0.6f).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetUpdate(true); });
            SpawnConfetti(root, 30);

            bool collected = false;
            Action doCollect = () =>
            {
                if (collected || root == null) return;
                collected = true;
                bannerPulse.Kill();
                Sfx(clickSound);
                PlayChestSystemSound(c => c.PlayCollectSound());
                var cardsTab = GetNavTab(cardsTabIndex);
                bool coinFly = false, gemFly = false;
                foreach (var line in summary)
                {
                    if (line.item == null) continue;
                    var from = line.item.Find("Icon") as RectTransform ?? line.item;
                    if (line.kind == 1 && holdCoins) { coinFly = true; FlyIcons(coinSprite, from, coinIconRT, 14, 60f * u, () => ReleaseCoinHold()); }
                    else if (line.kind == 2 && holdGems) { gemFly = true; FlyIcons(gemSprite, from, gemIconRT, 12, 58f * u, () => ReleaseGemHold()); }
                    else if (line.kind == 3 && cardsTab != null && line.sprite != null) FlyIcons(line.sprite, from, cardsTab, 1, 110f * u, null);
                    line.item.gameObject.SetActive(false);
                }
                if (holdCoins && !coinFly) ReleaseCoinHold();
                if (holdGems && !gemFly) ReleaseGemHold();
                st.done = true;
                ClosePopup(root, dim, stage, () => { isBusy = false; RefreshAllCellStates(); });
            };
            collect.GetComponent<Button>().onClick.AddListener(() => doCollect());
            // Tapping the background once the summary is up also collects.
            st.tap = false;
            while (root != null && !st.done)
            {
                if (st.tap) { st.tap = false; doCollect(); }
                yield return null;
            }
        }

        private class RewardLine
        {
            public Sprite sprite;
            public int amount;
            public string label;
            public int kind; // 1 coins, 2 gems, 3 card
            public RectTransform item;
        }

        private IEnumerator TweenWait(Tween t)
        {
            if (t == null) yield break;
            yield return t.WaitForCompletion();
        }

        private void SpawnConfetti(RectTransform parent, int count)
        {
            if (parent == null) return;
            Color[] palette =
            {
                new Color(1f, 0.84f, 0.25f), new Color(0.35f, 0.85f, 1f), new Color(1f, 0.38f, 0.45f),
                new Color(0.5f, 1f, 0.55f), new Color(0.8f, 0.55f, 1f), Color.white
            };
            float w = parent.rect.width > 1f ? parent.rect.width : 1080f * u;
            float h = parent.rect.height > 1f ? parent.rect.height : 1920f * u;
            for (int i = 0; i < count; i++)
            {
                var img = NewImage("Confetti", parent, roundedSprite, palette[UnityEngine.Random.Range(0, palette.Length)], false);
                var rt = img.rectTransform;
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(UnityEngine.Random.Range(14f, 24f), UnityEngine.Random.Range(26f, 42f)) * u;
                Vector2 start = new Vector2(UnityEngine.Random.Range(-0.15f, 0.15f) * w, h * 0.18f);
                rt.anchoredPosition = start;
                rt.localRotation = Quaternion.Euler(0f, 0f, UnityEngine.Random.Range(0f, 360f));
                Vector2 burst = start + new Vector2(UnityEngine.Random.Range(-0.5f, 0.5f) * w, UnityEngine.Random.Range(0.1f, 0.38f) * h);
                Vector2 fall = new Vector2(burst.x + UnityEngine.Random.Range(-120f, 120f) * u, -h * 0.6f);
                float dur = UnityEngine.Random.Range(1.6f, 2.6f);
                var seq = DOTween.Sequence().SetUpdate(true);
                seq.Append(rt.DOAnchorPos(burst, 0.45f).SetEase(Ease.OutCubic));
                seq.Append(rt.DOAnchorPos(fall, dur).SetEase(Ease.InQuad));
                seq.Insert(0f, rt.DOLocalRotate(new Vector3(0f, 0f, UnityEngine.Random.Range(360f, 1080f)), 0.45f + dur, RotateMode.FastBeyond360).SetEase(Ease.Linear));
                seq.Insert(0.45f, rt.DOScaleX(-1f, 0.3f).SetLoops(Mathf.CeilToInt(dur / 0.3f), LoopType.Yoyo).SetEase(Ease.InOutSine));
                seq.Insert(0.45f + dur * 0.7f, img.DOFade(0f, dur * 0.3f));
                seq.OnComplete(() => { if (img != null) Destroy(img.gameObject); });
                seq.SetTarget(rt);
            }
        }

        // ═════════════════════════════ Bundle hero cards ═════════════════════════════
        // Offer packages are shown as full-width "hero" cards: tier colours, rotating rays behind the
        // reward art, a contents strip, a value sticker, a ribbon, a shine sweep and an end timer.

        private static readonly Color[] BundleBase =
        {
            new Color(0.07f, 0.40f, 0.30f, 1f),   // tier 0: emerald
            new Color(0.27f, 0.15f, 0.58f, 1f),   // tier 1: royal purple
            new Color(0.58f, 0.24f, 0.05f, 1f)    // tier 2: gold / amber
        };
        private static readonly Color[] BundleEdge =
        {
            new Color(0.42f, 1f, 0.66f, 1f),
            new Color(0.80f, 0.62f, 1f, 1f),
            new Color(1f, 0.83f, 0.28f, 1f)
        };

        private const float BundleCardHeight = 340f;

        private void BuildBundleCards(List<Siege.LiveOps.LiveOpsOffer> bundles)
        {
            // Tier by cost (cheapest = emerald, most expensive = gold), whatever the admin panel order is.
            var ranked = bundles.OrderBy(BundleCostGems).ToList();
            foreach (var b in bundles)
            {
                int rank = ranked.IndexOf(b);
                int tier = bundles.Count == 1 ? 2 : Mathf.Clamp(Mathf.RoundToInt(2f * rank / Mathf.Max(1, bundles.Count - 1)), 0, 2);
                try { BuildBundleCard(b, tier); }
                catch (Exception e) { Debug.LogWarning("[Shop] bundle card " + b.id + ": " + e.Message); }
            }
        }

        private Image RoundedImage(string name, Transform parent, Color color)
        {
            var img = NewImage(name, parent, roundedSprite, color, false);
            if (roundedSprite != null && roundedSprite.border != Vector4.zero) img.type = Image.Type.Sliced;
            return img;
        }

        private void BuildBundleCard(Siege.LiveOps.LiveOpsOffer b, int tier)
        {
            var offer = MakeBundleOffer(b);
            Color baseCol = BundleBase[tier], edge = BundleEdge[tier];

            var row = BuildRow(BundleCardHeight);
            var cell = NewRect("Bundle_" + b.id, row);
            var cle = cell.gameObject.AddComponent<LayoutElement>();
            cle.flexibleWidth = 1f;
            cle.minHeight = cle.preferredHeight = BundleCardHeight * u;

            var visual = NewRect("Visual", cell);
            Stretch(visual);
            var group = visual.gameObject.AddComponent<CanvasGroup>();

            // Frame + body
            var glowBack = NewImage("OuterGlow", visual, glowSprite, new Color(edge.r, edge.g, edge.b, 0.35f), false);
            Stretch(glowBack.rectTransform, -26f * u, -26f * u, -26f * u, -26f * u);
            if (glowSprite == null) glowBack.gameObject.SetActive(false);
            var frame = RoundedImage("Frame", visual, edge);
            Stretch(frame.rectTransform);
            var panel = RoundedImage("Panel", visual, baseCol);
            Stretch(panel.rectTransform, 6f * u, 6f * u, 6f * u, 6f * u);

            var clip = NewRect("Clip", panel.rectTransform);
            Stretch(clip, 4f * u, 4f * u, 4f * u, 4f * u);
            clip.gameObject.AddComponent<RectMask2D>();
            var hi = NewImage("Highlight", clip, null, new Color(1f, 1f, 1f, 0.09f), false);
            hi.rectTransform.anchorMin = new Vector2(0f, 0.56f); hi.rectTransform.anchorMax = Vector2.one;
            hi.rectTransform.offsetMin = hi.rectTransform.offsetMax = Vector2.zero;
            var shade = NewImage("Shade", clip, null, new Color(0f, 0f, 0f, 0.22f), false);
            shade.rectTransform.anchorMin = Vector2.zero; shade.rectTransform.anchorMax = new Vector2(1f, 0.30f);
            shade.rectTransform.offsetMin = shade.rectTransform.offsetMax = Vector2.zero;
            // Diagonal stripes for texture
            for (int s = 0; s < 6; s++)
            {
                var stripe = NewImage("Stripe", clip, null, new Color(1f, 1f, 1f, 0.035f), false);
                var srt = stripe.rectTransform;
                srt.anchorMin = srt.anchorMax = new Vector2(0f, 0.5f);
                srt.sizeDelta = new Vector2(46f * u, 900f * u);
                srt.anchoredPosition = new Vector2((360f + s * 110f) * u, 0f);
                srt.localRotation = Quaternion.Euler(0f, 0f, -28f);
            }
            // Shine sweep (animated in StartIdle)
            var shine = NewImage("Shine", clip, null, new Color(1f, 1f, 1f, 0.20f), false);
            var shrt = shine.rectTransform;
            shrt.anchorMin = shrt.anchorMax = new Vector2(0f, 0.5f);
            shrt.sizeDelta = new Vector2(70f * u, 900f * u);
            shrt.anchoredPosition = new Vector2(-200f * u, 0f);
            shrt.localRotation = Quaternion.Euler(0f, 0f, -28f);

            var v = new OfferCellView { offer = offer, cell = cell, visual = visual, group = group, panel = panel, shine = shrt };
            cells.Add(v);

            // Hero art (left)
            float heroX = 168f * u;
            v.productHolder = NewRect("ProductHolder", visual);
            v.productHolder.anchorMin = v.productHolder.anchorMax = new Vector2(0f, 0.5f);
            v.productHolder.pivot = new Vector2(0.5f, 0.5f);
            v.productHolder.sizeDelta = new Vector2(280f, 280f) * u;
            v.productHolder.anchoredPosition = new Vector2(heroX, 4f * u);
            v.productRestPos = v.productHolder.anchoredPosition;
            if (glowSprite != null)
            {
                var g = NewImage("Glow", v.productHolder, glowSprite, new Color(edge.r, edge.g, edge.b, 0.75f), true);
                g.rectTransform.anchorMin = g.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
                g.rectTransform.sizeDelta = new Vector2(300f, 300f) * u;
            }
            if (raysSprite != null)
            {
                var rays = NewImage("Rays", v.productHolder, raysSprite, new Color(1f, 0.95f, 0.7f, 0.40f), true);
                v.rays = rays.rectTransform;
                v.rays.anchorMin = v.rays.anchorMax = new Vector2(0.5f, 0.5f);
                v.rays.sizeDelta = new Vector2(400f, 400f) * u;
            }
            // Top tier uses the royal (Master) chest art so it never looks like the gold-chest bundle.
            if (tier >= 2 && RoyalChest != null) offer.icon = RoyalChest;
            bundleHeroSprites[b.id] = offer.icon;
            var heroRT = NewIcon("Product", v.productHolder, offer.icon, new Vector2(240f, 220f) * u);
            heroRT.anchorMin = heroRT.anchorMax = new Vector2(0.5f, 0.5f);
            v.product = heroRT.GetComponentInChildren<Image>();
            DecorateBundleHero(v.productHolder, heroRT, tier, b);

            // Sparkles around the hero
            v.sparkles = new List<RectTransform>();
            if (sparkleSprite != null)
            {
                Vector2[] sp = { new Vector2(-104f, 92f), new Vector2(110f, 70f), new Vector2(96f, -96f) };
                for (int s = 0; s < sp.Length; s++)
                {
                    var spark = NewImage("Sparkle", v.productHolder, sparkleSprite, Color.white, true);
                    spark.rectTransform.anchorMin = spark.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
                    spark.rectTransform.sizeDelta = Vector2.one * (s == 0 ? 46f : 36f) * u;
                    spark.rectTransform.anchoredPosition = sp[s] * u;
                    v.sparkles.Add(spark.rectTransform);
                }
            }

            // Value sticker (only when the bundle is clearly better than buying the items one by one)
            int bonus = BundleBonusPercent(b);
            if (bonus >= 20 && circleSprite != null)
            {
                v.sticker = NewRect("ValueSticker", visual);
                v.sticker.anchorMin = v.sticker.anchorMax = new Vector2(0f, 1f);
                v.sticker.sizeDelta = new Vector2(118f, 118f) * u;
                v.sticker.anchoredPosition = new Vector2(72f * u, -70f * u);
                v.sticker.localRotation = Quaternion.Euler(0f, 0f, 14f);
                var ring = NewImage("Ring", v.sticker, circleSprite, new Color(0.75f, 0.1f, 0.12f, 1f), true);
                Stretch(ring.rectTransform);
                var fill = NewImage("Fill", v.sticker, circleSprite, new Color(1f, 0.84f, 0.18f, 1f), true);
                Stretch(fill.rectTransform, 6f * u, 6f * u, 6f * u, 6f * u);
                var st = NewText("Text", v.sticker, "+" + bonus + "%\n<size=60%>VALUE</size>", 36f * u, Color.white, TextAlignmentOptions.Center);
                Stretch(st.rectTransform, 8f * u, 8f * u, 8f * u, 8f * u);
                st.lineSpacing = -18f;
            }

            // Title
            float left = 330f * u;
            v.title = NewText("Title", visual, offer.title.ToUpperInvariant(), 50f * u, TitleWhite, TextAlignmentOptions.MidlineLeft);
            var tr = v.title.rectTransform;
            tr.anchorMin = new Vector2(0f, 1f); tr.anchorMax = new Vector2(1f, 1f);
            tr.pivot = new Vector2(0f, 1f);
            tr.offsetMin = new Vector2(left, -84f * u);
            tr.offsetMax = new Vector2(-210f * u, -22f * u);
            v.title.enableAutoSizing = true;
            v.title.fontSizeMin = 28f * u;
            v.title.fontSizeMax = 50f * u;

            // Contents strip
            var strip = NewRect("Contents", visual);
            strip.anchorMin = new Vector2(0f, 1f); strip.anchorMax = new Vector2(1f, 1f);
            strip.pivot = new Vector2(0f, 1f);
            strip.offsetMin = new Vector2(left, -206f * u);
            strip.offsetMax = new Vector2(-22f * u, -94f * u);
            var shl = strip.gameObject.AddComponent<HorizontalLayoutGroup>();
            shl.childAlignment = TextAnchor.MiddleLeft;
            shl.spacing = 10f * u;
            shl.childControlWidth = shl.childControlHeight = true;
            shl.childForceExpandWidth = shl.childForceExpandHeight = false;

            var items = new List<KeyValuePair<Sprite, string>>();
            if (b.coins > 0) items.Add(new KeyValuePair<Sprite, string>(coinStackSprite != null ? coinStackSprite : coinSprite, ShortNum(b.coins)));
            if (b.gems > 0) items.Add(new KeyValuePair<Sprite, string>(gemSprite, ShortNum(b.gems)));
            if (b.silverChests > 0) items.Add(new KeyValuePair<Sprite, string>(silverChestSprite, "x" + b.silverChests));
            if (b.goldChests > 0) items.Add(new KeyValuePair<Sprite, string>(goldChestSprite, "x" + b.goldChests));
            if (b.cards != null)
            {
                var lib = ResolveLibrary();
                foreach (var cg in b.cards)
                {
                    if (cg == null || string.IsNullOrEmpty(cg.cardId)) continue;
                    var def = lib != null ? lib.GetCard(cg.cardId) : null;
                    items.Add(new KeyValuePair<Sprite, string>(def != null ? def.cardSprite : cardsIconSprite, "x" + Mathf.Max(1, cg.copies)));
                }
            }
            float avail = 520f * u;
            float chipW = Mathf.Min(128f * u, (avail - shl.spacing * Mathf.Max(0, items.Count - 1)) / Mathf.Max(1, items.Count));
            foreach (var it in items)
            {
                var chip = RoundedImage("Chip", strip, new Color(0f, 0f, 0f, 0.30f));
                AddLayout(chip.rectTransform, chipW, 112f * u);
                var ic = NewIcon("Icon", chip.rectTransform, it.Key, new Vector2(chipW * 0.62f, 60f * u));
                ic.anchorMin = ic.anchorMax = new Vector2(0.5f, 1f);
                ic.anchoredPosition = new Vector2(0f, -38f * u);
                var amt = NewText("Amount", chip.rectTransform, it.Value, 32f * u, Color.white, TextAlignmentOptions.Center);
                amt.rectTransform.anchorMin = new Vector2(0f, 0f); amt.rectTransform.anchorMax = new Vector2(1f, 0f);
                amt.rectTransform.pivot = new Vector2(0.5f, 0f);
                amt.rectTransform.sizeDelta = new Vector2(-6f * u, 40f * u);
                amt.rectTransform.anchoredPosition = new Vector2(0f, 4f * u);
                amt.enableAutoSizing = true;
                amt.fontSizeMin = 18f * u;
                amt.fontSizeMax = 32f * u;
            }

            // Info line (timer / one-time) bottom-left
            v.infoText = NewText("Info", visual, "", 28f * u, edge, TextAlignmentOptions.MidlineLeft);
            var ir = v.infoText.rectTransform;
            ir.anchorMin = ir.anchorMax = new Vector2(0f, 0f);
            ir.pivot = new Vector2(0f, 0f);
            ir.sizeDelta = new Vector2(250f * u, 84f * u);
            ir.anchoredPosition = new Vector2(left, 22f * u);
            v.infoText.enableAutoSizing = true;
            v.infoText.fontSizeMin = 18f * u;
            v.infoText.fontSizeMax = 28f * u;
            v.hasEnd = Siege.LiveOps.LiveOps.TryParseUtc(b.endsAt, out v.endsUtc);
            v.infoFallback = !b.repeatable ? "ONE TIME OFFER" : "LIMITED OFFER";
            UpdateBundleInfo(v);

            // Buy button (shared logic) moved to the bottom-right and made bigger
            BuildBuyButton(v);
            var br = v.buttonImage.rectTransform;
            br.anchorMin = br.anchorMax = new Vector2(1f, 0f);
            br.pivot = new Vector2(1f, 0f);
            br.sizeDelta = new Vector2(270f, 86f) * u;
            br.anchoredPosition = new Vector2(-24f * u, 22f * u);

            // Ribbon (badge from the admin panel) top-right
            if (v.tag != null)
            {
                v.tag.anchorMin = v.tag.anchorMax = new Vector2(1f, 1f);
                v.tag.pivot = new Vector2(1f, 1f);
                v.tag.sizeDelta = new Vector2(190f, 46f) * u;
                v.tag.anchoredPosition = new Vector2(-18f * u, -20f * u);
                v.tag.localRotation = Quaternion.Euler(0f, 0f, -4f);
            }
            RefreshCellState(v);
        }

        // Higher tiers get a richer pile around the chest so bundles never look alike.
        private readonly Dictionary<string, Sprite> bundleHeroSprites = new Dictionary<string, Sprite>();
        private Sprite royalChest, royalChestOpen;
        private bool royalLoaded;
        private Sprite RoyalChest { get { LoadRoyalArt(); return royalChest; } }
        private Sprite RoyalChestOpen { get { LoadRoyalArt(); return royalChestOpen; } }
        private void LoadRoyalArt()
        {
            if (royalLoaded) return;
            royalLoaded = true;
            royalChest = Resources.Load<Sprite>("ShopArt/RoyalChest_Closed");
            royalChestOpen = Resources.Load<Sprite>("ShopArt/RoyalChest_Open");
        }

        private void DecorateBundleHero(RectTransform holder, RectTransform hero, int tier, Siege.LiveOps.LiveOpsOffer b)
        {
            if (holder == null || hero == null || tier <= 0) return;
            Func<string, Sprite, Vector2, float, bool, RectTransform> add = (name, sprite, pos, size, behind) =>
            {
                if (sprite == null) return null;
                var rt = NewIcon(name, holder, sprite, new Vector2(size, size) * u);
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.anchoredPosition = pos * u;
                if (behind) rt.SetSiblingIndex(hero.GetSiblingIndex());
                return rt;
            };
            if (tier >= 2)
            {
                // Royal pile: coin bag behind, chest in the middle, gems and a coin stack in front.
                bool royalArt = RoyalChest != null && hero.GetComponentInChildren<Image>() != null && hero.GetComponentInChildren<Image>().sprite == RoyalChest;
                // The Master chest PNG has wide transparent margins, so it needs a bigger scale.
                hero.localScale = Vector3.one * (royalArt ? 1.42f : 0.86f);
                hero.anchoredPosition = new Vector2(6f, royalArt ? 26f : 18f) * u;
                var bag = add("CoinBag", coinBagSprite, new Vector2(-88f, 22f), 150f, true);
                if (bag != null) bag.localRotation = Quaternion.Euler(0f, 0f, 10f);
                add("CoinStack", coinStackSprite != null ? coinStackSprite : coinSprite, new Vector2(-104f, -92f), 96f, false);
                var g1 = add("Gem", gemSprite, new Vector2(106f, -84f), 86f, false);
                if (g1 != null) g1.localRotation = Quaternion.Euler(0f, 0f, -12f);
                var g2 = add("Gem2", gemSprite, new Vector2(112f, 6f), 64f, true);
                if (g2 != null) g2.localRotation = Quaternion.Euler(0f, 0f, 18f);
                add("Coin", coinSprite, new Vector2(-40f, -112f), 48f, false);
            }
            else
            {
                // Middle tier: chest with a gem and a few coins.
                hero.localScale = Vector3.one * 0.93f;
                hero.anchoredPosition = new Vector2(-8f, 10f) * u;
                var g = add("Gem", gemSprite, new Vector2(92f, -72f), 92f, false);
                if (g != null) g.localRotation = Quaternion.Euler(0f, 0f, -10f);
                add("Coin", coinSprite, new Vector2(-92f, -82f), 64f, false);
            }
        }

        private static string ShortNum(int n)
        {
            if (n >= 1000000) return (n / 1000000f).ToString(n % 1000000 == 0 ? "0" : "0.#") + "M";
            if (n >= 10000) return (n / 1000f).ToString(n % 1000 == 0 ? "0" : "0.#") + "K";
            return n.ToString("N0");
        }

        private void UpdateBundleInfo(OfferCellView v)
        {
            if (v == null || v.infoText == null) return;
            if (v.hasEnd)
            {
                var left = v.endsUtc - DateTime.UtcNow;
                if (left.TotalSeconds < 0) left = TimeSpan.Zero;
                string t = left.TotalDays >= 1 ? (int)left.TotalDays + "d " + left.Hours + "h"
                         : left.TotalHours >= 1 ? left.Hours + "h " + left.Minutes + "m"
                         : left.Minutes + "m " + left.Seconds + "s";
                v.infoText.text = "ENDS IN\n<size=130%>" + t + "</size>";
            }
            else v.infoText.text = v.infoFallback;
        }

        private void UpdateBundleTimers()
        {
            foreach (var c in cells) if (c != null && c.hasEnd && c.infoText != null) UpdateBundleInfo(c);
        }

        // Rough gem value of a bundle, using the shop's own prices (conservative: best coin and gem pack rates).
        private static float BundleContentGems(Siege.LiveOps.LiveOpsOffer b)
        {
            return b.coins / 62.5f + b.gems + b.silverChests * 250f + b.goldChests * 750f;
        }

        private static float BundleCostGems(Siege.LiveOps.LiveOpsOffer b)
        {
            if (b == null) return 0f;
            if (b.priceType == "gems") return b.gemPrice;
            if (b.priceType == "real") return ParseUsd(KoSIAP.FallbackPrice(b.productId)) * 200f; // 2000 gems / $9.99
            return 0f;
        }

        private static int BundleBonusPercent(Siege.LiveOps.LiveOpsOffer b)
        {
            float cost = BundleCostGems(b);
            if (cost <= 0f) return 0;
            float ratio = BundleContentGems(b) / cost;
            return Mathf.FloorToInt((ratio - 1f) * 10f) * 10;
        }

        private static float ParseUsd(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0f;
            var sb = new System.Text.StringBuilder();
            foreach (char ch in s) if (char.IsDigit(ch) || ch == '.') sb.Append(ch);
            float.TryParse(sb.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float f);
            return f;
        }

        private void StartBundleIdle(OfferCellView c, int i)
        {
            if (c.productHolder != null)
            {
                c.productHolder.DOKill();
                c.productHolder.anchoredPosition = c.productRestPos;
                idleTweens.Add(c.productHolder.DOAnchorPosY(c.productRestPos.y + 10f * u, 1.3f)
                    .SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetDelay(i * 0.25f).SetUpdate(true));
                idleTweens.Add(c.productHolder.DOScale(1.04f, 1.3f)
                    .SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetDelay(i * 0.25f + 0.65f).SetUpdate(true));
            }
            if (c.shine != null)
            {
                var sh = c.shine;
                sh.DOKill();
                var seq = DOTween.Sequence()
                    .AppendInterval(0.6f + i * 0.7f)
                    .AppendCallback(() => { if (sh != null) sh.anchoredPosition = new Vector2(-200f * u, 0f); })
                    .Append(sh.DOAnchorPosX(1200f * u, 1.0f).SetEase(Ease.InOutSine))
                    .AppendInterval(2.2f)
                    .SetLoops(-1).SetUpdate(true);
                idleTweens.Add(seq);
            }
            if (c.sticker != null)
            {
                c.sticker.DOKill();
                c.sticker.localScale = Vector3.one;
                idleTweens.Add(c.sticker.DOScale(1.1f, 0.55f).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetUpdate(true));
            }
            if (c.tag != null)
            {
                c.tag.DOKill();
                c.tag.localScale = Vector3.one;
                idleTweens.Add(c.tag.DOScale(1.07f, 0.7f).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetDelay(0.3f).SetUpdate(true));
            }
            if (c.sparkles != null)
            {
                for (int s = 0; s < c.sparkles.Count; s++)
                {
                    var sp = c.sparkles[s];
                    if (sp == null) continue;
                    sp.DOKill();
                    sp.localScale = Vector3.one * 0.2f;
                    idleTweens.Add(sp.DOScale(1f, 0.6f).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetDelay(s * 0.4f).SetUpdate(true));
                    idleTweens.Add(sp.DOLocalRotate(new Vector3(0f, 0f, 180f), 1.2f, RotateMode.FastBeyond360)
                        .SetEase(Ease.Linear).SetLoops(-1, LoopType.Incremental).SetUpdate(true));
                }
            }
        }

        // ═════════════════════════════ UI helpers ═════════════════════════════

        private static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 5; // UI
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        private static void Stretch(RectTransform rt, float left = 0f, float bottom = 0f, float right = 0f, float top = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        private Image NewImage(string name, Transform parent, Sprite sprite, Color color, bool preserveAspect)
        {
            var rt = NewRect(name, parent);
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.preserveAspect = preserveAspect;
            img.raycastTarget = false;
            return img;
        }

        /// <summary>
        /// Creates an icon whose VISIBLE pixels fill <paramref name="box"/> (compensates transparent padding
        /// using the trims baked by the editor tool), centred, keeping aspect ratio.
        /// Returns the holder rect (size = box); the Image is a grandchild.
        /// </summary>
        private RectTransform NewIcon(string name, Transform parent, Sprite sprite, Vector2 box)
        {
            var holder = NewRect(name, parent);
            Rect vis = new Rect(0f, 0f, 1f, 1f);
            if (sprite != null && trimLookup.TryGetValue(sprite, out var t) && t.width > 0.01f && t.height > 0.01f) vis = t;

            Vector2 fitted = box;
            if (sprite != null)
            {
                float visAspect = (vis.width * sprite.rect.width) / Mathf.Max(1f, vis.height * sprite.rect.height);
                float boxAspect = box.x / Mathf.Max(0.001f, box.y);
                fitted = visAspect > boxAspect ? new Vector2(box.x, box.x / visAspect) : new Vector2(box.y * visAspect, box.y);
            }
            holder.sizeDelta = box;

            var fitRT = NewRect("Fit", holder);
            fitRT.anchorMin = fitRT.anchorMax = new Vector2(0.5f, 0.5f);
            fitRT.sizeDelta = fitted;

            var imgRT = NewRect("Image", fitRT);
            imgRT.anchorMin = new Vector2(-vis.xMin / vis.width, -vis.yMin / vis.height);
            imgRT.anchorMax = new Vector2((1f - vis.xMin) / vis.width, (1f - vis.yMin) / vis.height);
            imgRT.offsetMin = imgRT.offsetMax = Vector2.zero;
            var img = imgRT.gameObject.AddComponent<Image>();
            img.sprite = sprite;
            img.preserveAspect = false;
            img.raycastTarget = false;
            if (sprite == null) img.color = new Color(1f, 1f, 1f, 0f);
            return holder;
        }

        private TextMeshProUGUI NewText(string name, Transform parent, string text, float size, Color color, TextAlignmentOptions align)
        {
            var rt = NewRect(name, parent);
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            if (font != null) t.font = font;
            if (outlineMaterial != null) t.fontSharedMaterial = outlineMaterial;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.alignment = align;
            t.fontStyle = FontStyles.Bold;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Overflow;
            t.raycastTarget = false;
            return t;
        }

        private static void AddLayout(RectTransform rt, float w, float h)
        {
            var le = rt.gameObject.GetComponent<LayoutElement>();
            if (le == null) le = rt.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = w;
            le.preferredHeight = h;
            le.minWidth = w;
            le.minHeight = h;
        }

        private static void AddFlexibleSpacer(Transform parent)
        {
            var rt = NewRect("Spacer", parent);
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.flexibleWidth = 1f;
        }

        private static void AddSpacer(Transform parent, float width)
        {
            var rt = NewRect("Gap", parent);
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.preferredWidth = width;
            le.minWidth = width;
        }

        private static Transform FindDeep(Transform parent, string name)
        {
            if (parent == null) return null;
            if (string.Equals(parent.name, name, StringComparison.OrdinalIgnoreCase)) return parent;
            for (int i = 0; i < parent.childCount; i++)
            {
                var r = FindDeep(parent.GetChild(i), name);
                if (r != null) return r;
            }
            return null;
        }

        private static void KillTree(Transform root)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                t.DOKill();
                var g = t.GetComponent<Graphic>();
                if (g != null) g.DOKill();
                var cg = t.GetComponent<CanvasGroup>();
                if (cg != null) cg.DOKill();
            }
            DOTween.Kill(root);
        }

        private static T SafeGet<T>(T[] arr, int i, T fallback) => arr != null && i >= 0 && i < arr.Length ? arr[i] : fallback;

        private static string PrettyName(string id)
        {
            if (string.IsNullOrEmpty(id)) return "Card";
            var parts = id.Split('_');
            for (int i = 0; i < parts.Length; i++)
                if (parts[i].Length > 0) parts[i] = char.ToUpperInvariant(parts[i][0]) + parts[i].Substring(1);
            return string.Join(" ", parts);
        }
    }
}
