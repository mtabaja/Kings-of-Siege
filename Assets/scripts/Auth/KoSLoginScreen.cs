using System;
using System.Collections;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using G = Siege.Auth.KoSLoginGfx;

namespace Siege.Auth
{
    /// <summary>
    /// Kings of Siege login screen, built at runtime over the main menu in its own canvas.
    ///  - Gate: shown on launch until the player signs in (email or Google) or picks Play as Guest.
    ///  - Account: opened from Settings > ACCOUNT; shows who is signed in, cloud save status, Save Now, Sign Out.
    ///  - Save choice: when guest progress meets an existing cloud save, the player picks which one to keep.
    /// Fonts come from Resources/Auth/KoSLoginArt (Kings of Siege > Login > Build Login Art).
    /// </summary>
    public partial class KoSLoginScreen : MonoBehaviour
    {
        public static KoSLoginScreen Instance { get; private set; }

        /// <summary>True while the login gate covers the menu (the tutorial waits for it).</summary>
        public static bool IsBlocking => Instance != null && (Instance.gateOpen || Instance.nameOpen || Instance.linkOpen);

        private const string MenuScene = "MainMenu";
        private const float W = 1080f, H = 1920f;

        // palette
        private static readonly Color White = Color.white;
        private static readonly Color Cream = new Color(1f, 0.95f, 0.82f);
        private static readonly Color Gold = new Color(1f, 0.83f, 0.29f);
        private static readonly Color Dim = new Color(0.66f, 0.74f, 0.95f);
        private static readonly Color ErrorRed = new Color(1f, 0.45f, 0.4f);
        private static readonly Color OkGreen = new Color(0.45f, 0.95f, 0.5f);
        private static readonly Color FieldText = new Color(0.95f, 0.97f, 1f);
        private static readonly Color DarkBrown = new Color(0.3f, 0.13f, 0.01f);

        private KoSLoginArt art;
        private Canvas canvas;
        private GraphicRaycaster raycaster;
        private RectTransform root;
        private CanvasGroup rootGroup;
        private Image backdrop;

        // gate
        private RectTransform gate, content, card, crest, titleBlock;
        private CanvasGroup gateGroup;
        private bool gateOpen, gateClosable, createMode, busy;
        private RectTransform tabHighlight;
        private TextMeshProUGUI tabSignIn, tabCreate, primaryLabel, messageText, forgotLabel, closeHint;
        private TMP_InputField emailField, passwordField, confirmField, nameField;
        private RectTransform nameRow, confirmRow, formBody, forgotRow, gateClose;
        private RectTransform loading;
        private CanvasGroup loadingGroup;
        private TextMeshProUGUI loadingText;
        private RectTransform spinner;


        // conflict
        private RectTransform conflict;
        private TaskCompletionSource<bool> conflictTcs;

        // toast
        private RectTransform toast;
        private CanvasGroup toastGroup;
        private TextMeshProUGUI toastText;

        private static readonly Regex EmailRx = new Regex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$");

        // ───────────────────────────── boot ─────────────────────────────

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Additive || scene.name != MenuScene) return;
            if (Instance != null) return;
            var go = new GameObject("[KoSLoginScreen]");
            SceneManager.MoveGameObjectToScene(go, scene);
            go.AddComponent<KoSLoginScreen>();
        }

        /// <summary>Settings > ACCOUNT: account card when signed in, otherwise the (closable) sign-in screen.</summary>
        public static void OpenAccount()
        {
            if (Instance == null)
            {
                var go = new GameObject("[KoSLoginScreen]");
                go.AddComponent<KoSLoginScreen>();
            }
            Instance.StartCoroutine(Instance.OpenAccountRoutine());
        }

        private IEnumerator OpenAccountRoutine()
        {
            yield return null;   // let Awake/Start finish
            if (KoSAuth.SignedIn) ShowAccount();
            else ShowGate(closable: true, GateView.Providers);
        }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            art = Resources.Load<KoSLoginArt>("Auth/KoSLoginArt");
            if (art != null && !string.IsNullOrEmpty(art.webClientId)) KoSAuth.WebClientIdOverride = art.webClientId.Trim();
            EnsureEventSystem();
            BuildCanvas();
            BuildGate();
            BuildAccount();
            BuildToast();
            KoSCloudSave.ConflictResolver = AskWhichSave;
            KoSCloudSave.OnStatusChanged += RefreshAccount;
            KoSAuth.OnAuthChanged += OnAuthChanged;
            root.gameObject.SetActive(false);
        }

        private void OnDestroy()
        {
            KoSCloudSave.OnStatusChanged -= RefreshAccount;
            KoSAuth.OnAuthChanged -= OnAuthChanged;
            if (KoSCloudSave.ConflictResolver == (Func<KoSCloudSave.SaveSummary, KoSCloudSave.SaveSummary, Task<bool>>)AskWhichSave)
                KoSCloudSave.ConflictResolver = null;
            conflictTcs?.TrySetResult(true);
            DOTween.Kill(this);
            if (Instance == this) Instance = null;
        }

        private IEnumerator Start()
        {
            // Block the menu until we know whether a player is signed in.
            gateOpen = true;
            root.gameObject.SetActive(true);
            gate.gameObject.SetActive(false);
            backdrop.color = new Color(0, 0, 0, 0);
            float t = 0f;
            var init = KoSAuth.InitAsync();
            while (!init.IsCompleted && t < 6f) { t += Time.unscaledDeltaTime; if (t > 0.35f) ShowLoading("Connecting..."); yield return null; }

            if (!KoSAuth.SignedIn && KoSAuth.Available)
            {
                // Guest-first: no screen on launch. New players (and offline guests from before) quietly get an
                // anonymous account; signing in / linking is offered later (link popup, Settings > ACCOUNT).
                if (!KoSAuth.IsGuest) KoSOnboarding.EnsureTemporaryIdentity();
                var g = KoSAuth.PlayAsGuest();
                t = 0f;
                while (!g.IsCompleted && t < 5f) { t += Time.unscaledDeltaTime; yield return null; }
            }

            if (KoSAuth.SignedIn)
            {
                var sync = KoSCloudSave.EnsureSynced();
                t = 0f;
                while (!sync.IsCompleted && t < 10f && !conflictVisible)
                {
                    t += Time.unscaledDeltaTime;
                    if (t > 0.35f) ShowLoading("Loading your kingdom...");
                    yield return null;
                }
                while (conflictVisible) yield return null;
                HideLoading();
                CloseAll();
            }
            else
            {
                // No connection (or the guest login failed): play offline now, the account is made next launch.
                if (!KoSAuth.IsGuest) { KoSOnboarding.EnsureTemporaryIdentity(); KoSAuth.IsGuest = true; }
                HideLoading();
                CloseAll();
            }
            StartCoroutine(OnboardingWatch());
        }

        /// <summary>True while something of ours should take touches; otherwise the menu below gets every tap.</summary>
        private bool Interactive =>
            gateOpen || accountOpen || nameOpen || linkOpen || conflictVisible || busy || (loadingGroup != null && loadingGroup.blocksRaycasts);

        private void LateUpdate()
        {
            // Safety net: once the login screen is closed nothing on this canvas may block the main menu
            // (the toast and fade-outs are visual only).
            bool on = Interactive;
            if (raycaster != null && raycaster.enabled != on) raycaster.enabled = on;
            if (!on && root != null && root.gameObject.activeSelf && !toastVisible && rootGroup.alpha >= 0.99f && backdrop.color.a <= 0.01f)
                root.gameObject.SetActive(false);
        }

        private void Update()
        {
            if (spinner != null && loadingGroup != null && loadingGroup.alpha > 0.01f)
                spinner.Rotate(0f, 0f, -360f * Time.unscaledDeltaTime);

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (conflictVisible) return;
                if (accountOpen) CloseAll();
                else if (gate != null && gate.gameObject.activeSelf && gateClosable && !busy) CloseAll();
            }
        }

        private void OnAuthChanged()
        {
            if (accountOpen) RefreshAccount();
        }

        // ───────────────────────────── canvas ─────────────────────────────

        private void BuildCanvas()
        {
            var go = new GameObject("LoginCanvas", typeof(RectTransform));
            go.transform.SetParent(transform, false);
            canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1100;   // above the tutorial overlay (1000)
            canvas.overrideSorting = true;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(W, H);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.35f;
            raycaster = go.AddComponent<GraphicRaycaster>();

            root = Rect(go.transform, "Root");
            Stretch(root);
            rootGroup = root.gameObject.AddComponent<CanvasGroup>();

            var bg = Rect(root, "Backdrop");
            Stretch(bg);
            backdrop = bg.gameObject.AddComponent<Image>();
            backdrop.sprite = G.Gradient(new Color(0.05f, 0.08f, 0.22f, 0.93f), new Color(0.01f, 0.015f, 0.05f, 0.97f));
            backdrop.raycastTarget = true;
        }

        private static void EnsureEventSystem()
        {
            // Only add one when the scene has none at all (never a second, never DontDestroyOnLoad).
            if (EventSystem.current != null || FindFirstObjectByType<EventSystem>(FindObjectsInactive.Include) != null) return;
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
        }

        // ───────────────────────────── gate ─────────────────────────────

        private void BuildGate()
        {
            gate = Rect(root, "Gate");
            Stretch(gate);
            gateGroup = gate.gameObject.AddComponent<CanvasGroup>();

            // crest, title and card scale down together on short screens
            content = Rect(gate, "Content");
            Stretch(content);
            content.pivot = new Vector2(0.5f, 1f);

            // soft light behind the crest
            var glow = Rect(content, "Glow");
            Anchor(glow, 0.5f, 1f, new Vector2(1100, 900), new Vector2(0, -330));
            Img(glow, G.Glow(), new Color(0.35f, 0.5f, 1f, 0.28f));

            // crest + title
            titleBlock = Rect(content, "Title");
            Anchor(titleBlock, 0.5f, 1f, new Vector2(1000, 560), new Vector2(0, -320));
            crest = Rect(titleBlock, "Crest");
            Anchor(crest, 0.5f, 1f, new Vector2(230, 268), new Vector2(0, -150));
            var crestImg = Img(crest, art != null && art.crest != null ? art.crest : G.Shield(), White);
            crestImg.preserveAspect = true;
            var mono = Text(crest, "KS", 74, Cream, TextAlignmentOptions.Center, true);
            Stretch(mono.rectTransform, 0, 40, 0, 0);
            mono.characterSpacing = -4f;
            if (art != null && art.crest != null) mono.gameObject.SetActive(false);

            var title = Text(titleBlock, "KINGS OF SIEGE", 92, Gold, TextAlignmentOptions.Center, true);
            Anchor(title.rectTransform, 0.5f, 1f, new Vector2(1000, 130), new Vector2(0, -360));
            title.enableVertexGradient = true;
            title.colorGradient = new VertexGradient(new Color(1f, 0.96f, 0.62f), new Color(1f, 0.96f, 0.62f), new Color(1f, 0.68f, 0.14f), new Color(1f, 0.68f, 0.14f));
            title.color = White;
            var sub = subtitle = Text(titleBlock, "Build your army. Defend your kingdom.", 34, Dim, TextAlignmentOptions.Center, false);
            Anchor(sub.rectTransform, 0.5f, 1f, new Vector2(960, 60), new Vector2(0, -445));
            if (art != null && art.logo != null)
            {
                // the game logo already has the crest and the name
                crest.sizeDelta = new Vector2(540, 540);
                crest.anchoredPosition = new Vector2(0, -250);
                crestImg.sprite = art.logo;
                mono.gameObject.SetActive(false);
                title.gameObject.SetActive(false);
                sub.rectTransform.anchoredPosition = new Vector2(0, -548);
            }

            // card
            card = Rect(content, "Card");
            Anchor(card, 0.5f, 0.5f, new Vector2(920, 1040), new Vector2(0, -150));
            var shadow = Rect(card, "Shadow");
            Stretch(shadow, -40, -40, -60, -20);
            Img(shadow, G.Shadow(40, 36), new Color(0, 0, 0, 0.55f), true);
            Img(card, G.Rounded(40, new Color(0.11f, 0.17f, 0.42f, 0.98f), new Color(0.04f, 0.07f, 0.2f, 0.98f), new Color(0.95f, 0.74f, 0.28f), 4f, 0.08f), White, true);
            var inner = Rect(card, "InnerLine");
            Stretch(inner, 12, 12, 12, 12);
            Img(inner, G.Rounded(30, Color.clear, Color.clear, new Color(1f, 1f, 1f, 0.07f), 2f, 0f), White, true).raycastTarget = false;

            // tabs
            var tabs = Rect(card, "Tabs");
            Anchor(tabs, 0.5f, 1f, new Vector2(820, 96), new Vector2(0, -78));
            Img(tabs, G.Pill(48, new Color(0.02f, 0.04f, 0.13f, 0.95f), new Color(0.03f, 0.06f, 0.18f, 0.95f), new Color(0.4f, 0.55f, 1f, 0.35f), 2f, 0f), White, true);
            tabHighlight = Rect(tabs, "Highlight");
            tabHighlight.anchorMin = new Vector2(0f, 0f);
            tabHighlight.anchorMax = new Vector2(0.5f, 1f);
            tabHighlight.offsetMin = new Vector2(6, 6);
            tabHighlight.offsetMax = new Vector2(-3, -6);
            Img(tabHighlight, G.Pill(42, G.GoldTop, G.GoldBottom, G.GoldEdge, 3f, 0.5f), White, true);
            tabSignIn = TabButton(tabs, 0f, 0.5f, "SIGN IN", () => SetMode(false, true));
            tabCreate = TabButton(tabs, 0.5f, 1f, "CREATE ACCOUNT", () => SetMode(true, true));

            // form
            formBody = Rect(card, "Form");
            formBody.anchorMin = new Vector2(0f, 1f);
            formBody.anchorMax = new Vector2(1f, 1f);
            formBody.pivot = new Vector2(0.5f, 1f);
            formBody.sizeDelta = new Vector2(0, 900);
            formBody.anchoredPosition = new Vector2(0, -150);

            nameRow = Field(formBody, G.IconPerson(), "Commander name", TMP_InputField.ContentType.Name, 16, out nameField);
            emailField = null;
            var emailRow = Field(formBody, G.IconMail(), "Email", TMP_InputField.ContentType.EmailAddress, 80, out emailField);
            var passRow = Field(formBody, G.IconLock(), "Password", TMP_InputField.ContentType.Password, 64, out passwordField);
            confirmRow = Field(formBody, G.IconLock(), "Confirm password", TMP_InputField.ContentType.Password, 64, out confirmField);
            ShowToggle(passRow, passwordField);
            emailField.text = PlayerPrefs.GetString(KoSAuth.LAST_EMAIL_KEY, "");
            emailField.onSubmit.AddListener(_ => passwordField.Select());
            passwordField.onSubmit.AddListener(_ => { if (!createMode) OnPrimary(); else confirmField.Select(); });
            confirmField.onSubmit.AddListener(_ => OnPrimary());
            nameRow.name = "NameRow"; emailRow.name = "EmailRow"; passRow.name = "PasswordRow"; confirmRow.name = "ConfirmRow";

            forgotRow = Rect(formBody, "Forgot");
            forgotLabel = Text(forgotRow, "<u>Forgot password?</u>", 30, Gold, TextAlignmentOptions.Right, false);
            Stretch(forgotLabel.rectTransform);
            forgotLabel.raycastTarget = true;
            Clickable(forgotRow.gameObject, OnForgot, 0.96f);

            var msg = Rect(formBody, "Message");
            messageText = Text(msg, "", 29, ErrorRed, TextAlignmentOptions.Center, false);
            Stretch(messageText.rectTransform);
            messageText.textWrappingMode = TextWrappingModes.Normal;
            messageText.overflowMode = TextOverflowModes.Overflow;
            msg.name = "Message";

            var primary = Rect(formBody, "Primary");
            Img(primary, G.Pill(56, G.GoldTop, G.GoldBottom, G.GoldEdge, 4f, 0.6f), White, true);
            primaryLabel = Text(primary, "SIGN IN", 48, DarkBrown, TextAlignmentOptions.Center, false);
            Stretch(primaryLabel.rectTransform, 0, 0, 6, 0);
            Clickable(primary.gameObject, OnPrimary, 0.94f);

            var orRow = Rect(formBody, "Or");
            var l1 = Rect(orRow, "L"); l1.anchorMin = new Vector2(0f, 0.5f); l1.anchorMax = new Vector2(0.42f, 0.5f); l1.sizeDelta = new Vector2(0, 2); l1.anchoredPosition = Vector2.zero;
            Img(l1, null, new Color(1f, 1f, 1f, 0.18f));
            var l2 = Rect(orRow, "R"); l2.anchorMin = new Vector2(0.58f, 0.5f); l2.anchorMax = new Vector2(1f, 0.5f); l2.sizeDelta = new Vector2(0, 2); l2.anchoredPosition = Vector2.zero;
            Img(l2, null, new Color(1f, 1f, 1f, 0.18f));
            var orT = Text(orRow, "OR", 28, Dim, TextAlignmentOptions.Center, false);
            Stretch(orT.rectTransform);

            var google = Rect(formBody, "Google");
            Img(google, G.Pill(56, Color.white, new Color(0.9f, 0.92f, 0.96f), new Color(0.75f, 0.78f, 0.85f), 3f, 0.3f), White, true);
            var gLogo = Rect(google, "Logo");
            gLogo.anchorMin = gLogo.anchorMax = new Vector2(0f, 0.5f);
            gLogo.sizeDelta = new Vector2(64, 64);
            gLogo.anchoredPosition = new Vector2(90, 2);
            if (art != null && art.googleLogo != null) Img(gLogo, art.googleLogo, White).preserveAspect = true;
            else
            {
                Img(gLogo, G.Rounded(30, Color.white, Color.white, new Color(0.85f, 0.87f, 0.9f), 2f, 0f), White, true);
                var gT = Text(gLogo, "<color=#4285F4>G</color>", 46, White, TextAlignmentOptions.Center, false, bold: true);
                Stretch(gT.rectTransform, 0, 0, 2, 0);
            }
            var gLabel = Text(google, "Continue with Google", 40, new Color(0.18f, 0.2f, 0.25f), TextAlignmentOptions.Center, false, bold: true);
            Stretch(gLabel.rectTransform, 90, 0, 4, 0);
            Clickable(google.gameObject, OnGoogle, 0.95f);

            // guest + close
            var guest = Rect(gate, "Guest");
            Anchor(guest, 0.5f, 0f, new Vector2(700, 100), new Vector2(0, 190));
            var guestT = Text(guest, "Play as Guest", 38, Cream, TextAlignmentOptions.Center, true);
            Stretch(guestT.rectTransform);
            guestT.raycastTarget = true;
            Clickable(guest.gameObject, OnGuest, 0.95f);
            guest.gameObject.SetActive(false);   // replaced by PLAY NOW on the start view
            closeHint = Text(gate, "", 26, new Color(Dim.r, Dim.g, Dim.b, 0.8f), TextAlignmentOptions.Center, false);
            Anchor(closeHint.rectTransform, 0.5f, 0f, new Vector2(900, 80), new Vector2(0, 110));
            closeHint.textWrappingMode = TextWrappingModes.Normal;

            gateClose = CloseButton(gate, new Vector2(-70, -110), () => { if (!busy) CloseAll(); });

            // loading overlay (covers everything)
            loading = Rect(root, "Loading");
            Stretch(loading);
            loadingGroup = loading.gameObject.AddComponent<CanvasGroup>();
            Img(loading, null, new Color(0.01f, 0.02f, 0.07f, 0.72f));
            spinner = Rect(loading, "Spinner");
            Anchor(spinner, 0.5f, 0.5f, new Vector2(140, 140), new Vector2(0, 60));
            Img(spinner, G.Spinner(), Gold);
            loadingText = Text(loading, "", 38, Cream, TextAlignmentOptions.Center, true);
            Anchor(loadingText.rectTransform, 0.5f, 0.5f, new Vector2(900, 80), new Vector2(0, -60));
            loadingGroup.alpha = 0f;
            loadingGroup.blocksRaycasts = false;

            SetMode(false, false);
            gate.gameObject.SetActive(false);
        }

        private TextMeshProUGUI TabButton(RectTransform tabs, float x0, float x1, string label, Action onClick)
        {
            var b = Rect(tabs, label);
            b.anchorMin = new Vector2(x0, 0f);
            b.anchorMax = new Vector2(x1, 1f);
            b.offsetMin = b.offsetMax = Vector2.zero;
            var hit = Img(b, null, new Color(0, 0, 0, 0));
            hit.raycastTarget = true;
            var t = Text(b, label, 34, White, TextAlignmentOptions.Center, false, bold: true);
            Stretch(t.rectTransform, 0, 0, 4, 0);
            Clickable(b.gameObject, onClick, 0.97f);
            return t;
        }

        private RectTransform Field(RectTransform parent, Sprite icon, string placeholder, TMP_InputField.ContentType type, int limit, out TMP_InputField input)
        {
            var row = Rect(parent, placeholder);
            var frame = Img(row, G.Rounded(26, new Color(0.02f, 0.035f, 0.11f, 0.96f), new Color(0.05f, 0.08f, 0.21f, 0.96f), new Color(0.45f, 0.58f, 1f, 0.45f), 2.5f, 0f), White, true);
            frame.raycastTarget = true;

            var ic = Rect(row, "Icon");
            ic.anchorMin = ic.anchorMax = new Vector2(0f, 0.5f);
            ic.sizeDelta = new Vector2(46, 46);
            ic.anchoredPosition = new Vector2(52, 0);
            var icImg = Img(ic, icon, new Color(Dim.r, Dim.g, Dim.b, 0.9f));
            icImg.preserveAspect = true;

            var area = Rect(row, "TextArea");
            Stretch(area, 96, 28, 8, 8);
            area.gameObject.AddComponent<RectMask2D>();

            var ph = Text(area, placeholder, 36, new Color(0.6f, 0.67f, 0.85f, 0.55f), TextAlignmentOptions.Left, false, body: true);
            Stretch(ph.rectTransform);
            ph.fontStyle = FontStyles.Italic;
            var tx = Text(area, "", 38, FieldText, TextAlignmentOptions.Left, false, body: true);
            Stretch(tx.rectTransform);

            input = row.gameObject.AddComponent<TMP_InputField>();
            input.targetGraphic = frame;
            input.textViewport = area;
            input.textComponent = tx;
            input.placeholder = ph;
            input.fontAsset = tx.font;
            input.pointSize = 38;
            input.contentType = type;
            input.lineType = TMP_InputField.LineType.SingleLine;
            input.characterLimit = limit;
            input.customCaretColor = true;
            input.caretColor = Gold;
            input.caretWidth = 3;
            input.selectionColor = new Color(1f, 0.8f, 0.3f, 0.35f);
            input.richText = false;
            var colors = input.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = Color.white;
            colors.selectedColor = new Color(1f, 0.92f, 0.7f);
            colors.pressedColor = new Color(0.9f, 0.9f, 0.9f);
            input.colors = colors;

            var focus = row.gameObject.AddComponent<KoSFieldFocus>();
            focus.frame = frame;
            focus.icon = icImg;
            return row;
        }

        private void ShowToggle(RectTransform row, TMP_InputField field)
        {
            var b = Rect(row, "Show");
            b.anchorMin = b.anchorMax = new Vector2(1f, 0.5f);
            b.sizeDelta = new Vector2(120, 64);
            b.anchoredPosition = new Vector2(-78, 0);
            Img(b, G.Pill(32, new Color(0.18f, 0.26f, 0.55f), new Color(0.1f, 0.15f, 0.36f), new Color(0.5f, 0.62f, 1f, 0.6f), 2f, 0.3f), White, true);
            var t = Text(b, "SHOW", 26, White, TextAlignmentOptions.Center, false, bold: true);
            Stretch(t.rectTransform, 0, 0, 2, 0);
            var area = row.Find("TextArea") as RectTransform;
            area.offsetMax = new Vector2(-150, area.offsetMax.y);
            Clickable(b.gameObject, () =>
            {
                bool hidden = field.contentType == TMP_InputField.ContentType.Password;
                field.contentType = hidden ? TMP_InputField.ContentType.Standard : TMP_InputField.ContentType.Password;
                field.ForceLabelUpdate();
                t.text = hidden ? "HIDE" : "SHOW";
                if (confirmField != null && field == passwordField)
                {
                    confirmField.contentType = field.contentType;
                    confirmField.ForceLabelUpdate();
                }
            }, 0.93f);
        }

        /// <summary>Switches between Sign In and Create Account and lays out the form.</summary>
        private void SetMode(bool create, bool animate)
        {
            if (busy) return;
            createMode = create;
            SetMessage("", ErrorRed);
            float dur = animate ? 0.22f : 0f;
            tabHighlight.DOKill();
            Vector2 aMin = create ? new Vector2(0.5f, 0f) : new Vector2(0f, 0f);
            Vector2 aMax = create ? new Vector2(1f, 1f) : new Vector2(0.5f, 1f);
            if (animate)
            {
                DOTween.To(() => tabHighlight.anchorMin, v => tabHighlight.anchorMin = v, aMin, dur).SetEase(Ease.OutCubic).SetUpdate(true).SetTarget(tabHighlight);
                DOTween.To(() => tabHighlight.anchorMax, v => tabHighlight.anchorMax = v, aMax, dur).SetEase(Ease.OutCubic).SetUpdate(true).SetTarget(tabHighlight);
            }
            else { tabHighlight.anchorMin = aMin; tabHighlight.anchorMax = aMax; }
            tabHighlight.offsetMin = new Vector2(create ? 3 : 6, 6);
            tabHighlight.offsetMax = new Vector2(create ? -6 : -3, -6);
            tabSignIn.color = create ? Dim : DarkBrown;
            tabCreate.color = create ? DarkBrown : Dim;
            primaryLabel.text = create ? "CREATE ACCOUNT" : "SIGN IN";

            nameRow.gameObject.SetActive(create);
            confirmRow.gameObject.SetActive(create);
            forgotRow.gameObject.SetActive(!create);
            passwordField.text = "";
            confirmField.text = "";
            Layout(animate);
        }

        private void Layout(bool animate)
        {
            const float side = 50f, rowH = 106f, gap = 20f;
            float y = 0f;
            void Place(RectTransform r, float h, float extraGap = 0f)
            {
                if (!r.gameObject.activeSelf) return;
                r.anchorMin = new Vector2(0f, 1f);
                r.anchorMax = new Vector2(1f, 1f);
                r.pivot = new Vector2(0.5f, 1f);
                r.offsetMin = new Vector2(side, 0);
                r.offsetMax = new Vector2(-side, 0);
                r.sizeDelta = new Vector2(-side * 2f, h);
                r.anchoredPosition = new Vector2(0, -y);
                y += h + gap + extraGap;
            }
            Place(nameRow, rowH);
            Place(formBody.Find("EmailRow") as RectTransform, rowH);
            Place(formBody.Find("PasswordRow") as RectTransform, rowH);
            Place(confirmRow, rowH);
            if (forgotRow.gameObject.activeSelf) { y -= gap * 0.6f; Place(forgotRow, 44f); }
            var msg = formBody.Find("Message") as RectTransform;
            bool hasMsg = !string.IsNullOrEmpty(messageText.text);
            msg.gameObject.SetActive(true);
            Place(msg, hasMsg ? 80f : 14f, -gap * 0.5f);
            Place(formBody.Find("Primary") as RectTransform, 128f, 4f);
            Place(formBody.Find("Or") as RectTransform, 40f);
            Place(formBody.Find("Google") as RectTransform, 118f);

            float cardH = 150f + y + 26f;
            card.DOKill();
            if (animate) card.DOSizeDelta(new Vector2(920, cardH), 0.22f).SetEase(Ease.OutCubic).SetUpdate(true);
            else card.sizeDelta = new Vector2(920, cardH);
            // keep the card's top edge under the title
            card.anchorMin = card.anchorMax = new Vector2(0.5f, 1f);
            card.pivot = new Vector2(0.5f, 1f);
            card.anchoredPosition = new Vector2(0, -630f);
            float screenH = root.rect.height > 100f ? root.rect.height : H;
            float scale = Mathf.Clamp((screenH - 280f) / (630f + cardH + 20f), 0.6f, 1f);
            if (currentView == GateView.Email) content.localScale = new Vector3(scale, scale, 1f);
        }

        private void ShowGate(bool closable, GateView view = GateView.Start)
        {
            gateClosable = closable;
            gateOpen = true;
            accountOpen = false;
            account.gameObject.SetActive(false);
            HideOnboardingPanels();
            root.gameObject.SetActive(true);
            gate.gameObject.SetActive(true);
            gateClose.gameObject.SetActive(closable);
            SetMode(createMode, false);
            ShowView(view, false);

            backdrop.DOKill();
            backdrop.color = new Color(1, 1, 1, 0);
            backdrop.DOFade(1f, 0.3f).SetUpdate(true);
            gateGroup.alpha = 0f;
            gateGroup.DOFade(1f, 0.3f).SetUpdate(true);
            crest.DOKill(false);
            crest.localRotation = Quaternion.identity;
            crest.localScale = Vector3.one * 0.4f;
            crest.DOScale(1f, 0.55f).SetEase(Ease.OutBack, 1.8f).SetUpdate(true).SetDelay(0.08f);
            crest.DOPunchRotation(new Vector3(0, 0, 6f), 0.7f, 6, 0.6f).SetUpdate(true).SetDelay(0.5f);
            titleBlock.localScale = Vector3.one * 0.92f;
            titleBlock.DOScale(1f, 0.45f).SetEase(Ease.OutBack).SetUpdate(true);
        }

        // ───────────────────────────── gate actions ─────────────────────────────

        private async void OnPrimary()
        {
            if (busy) return;
            string email = emailField.text.Trim();
            string pass = passwordField.text;
            if (!EmailRx.IsMatch(email)) { Fail("Enter a valid email address.", emailField); return; }
            if (pass.Length < 6) { Fail("Password needs at least 6 characters.", passwordField); return; }
            if (createMode)
            {
                if (confirmField.text != pass) { Fail("Passwords don't match.", confirmField); return; }
                string n = nameField.text.Trim();
                if (n.Length > 0 && n.Length < 3) { Fail("Commander name needs at least 3 letters.", nameField); return; }
            }

            string err;
            SetBusy(true, createMode ? "Creating your account..." : "Signing in...");
            if (createMode)
            {
                string n = nameField.text.Trim();
                if (n.Length >= 3) Siege.Profile.PlayerProfileData.TrySetPlayerName(n, out _);
                err = await KoSAuth.CreateAccount(email, pass, n);
            }
            else err = await KoSAuth.SignInEmail(email, pass);
            if (this == null) return;
            await AfterAuth(err, createMode ? "Account created!" : null);
        }

        private void OnGoogle() => OnProvider(KoSAuth.Provider.Google);

        private async Task AfterAuth(string err, string successToast)
        {
            if (err != null)
            {
                SetBusy(false);
                Fail(err, null);
                return;
            }
            ShowLoading("Loading your kingdom...");
            await KoSCloudSave.EnsureSynced();
            if (this == null) return;   // the menu reloaded with the cloud save
            SetBusy(false);
            CloseAll();
            Toast(successToast ?? "Welcome back, " + Siege.Profile.PlayerProfileData.PlayerName + "!");
        }

        private async void OnForgot()
        {
            if (busy) return;
            string email = emailField.text.Trim();
            if (!EmailRx.IsMatch(email)) { Fail("Type your email above, then tap Forgot password.", emailField); return; }
            SetBusy(true, "Sending reset email...");
            string err = await KoSAuth.SendPasswordReset(email);
            if (this == null) return;
            SetBusy(false);
            if (err != null) Fail(err, null);
            else SetMessage("Reset link sent to " + email + ". Check your inbox.", OkGreen);
        }

        private void OnGuest()
        {
            if (busy) return;
            KoSAuth.IsGuest = true;
            CloseAll();
        }

        private void Fail(string message, TMP_InputField focus)
        {
            if (!card.gameObject.activeInHierarchy) { Toast(message); KoSHaptics.Tap(); return; }
            SetMessage(message, ErrorRed);
            card.DOKill(true);
            card.DOShakeAnchorPos(0.35f, new Vector2(22f, 0f), 18, 0f, false, true).SetUpdate(true);
            if (focus != null) focus.Select();
            KoSHaptics.Tap();
        }

        private void SetMessage(string text, Color color)
        {
            if (messageText == null) return;
            messageText.text = text ?? "";
            messageText.color = color;
            if (gate != null && gate.gameObject.activeInHierarchy) Layout(false);
        }

        private void SetBusy(bool on, string label = null)
        {
            busy = on;
            if (on) ShowLoading(label);
            else HideLoading();
        }

        private void ShowLoading(string label)
        {
            root.gameObject.SetActive(true);
            loading.SetAsLastSibling();
            loadingText.text = label ?? "";
            if (loadingGroup.alpha < 0.99f)
            {
                loadingGroup.DOKill();
                loadingGroup.DOFade(1f, 0.18f).SetUpdate(true);
            }
            loadingGroup.blocksRaycasts = true;
        }

        private void HideLoading()
        {
            loadingGroup.DOKill();
            loadingGroup.DOFade(0f, 0.18f).SetUpdate(true);
            loadingGroup.blocksRaycasts = false;
        }

        private void CloseAll()
        {
            gateOpen = false;
            accountOpen = false;
            nameOpen = false;
            linkOpen = false;
            signOutArmed = false;
            deleteArmed = false;
            rootGroup.DOKill();
            rootGroup.DOFade(0f, 0.25f).SetUpdate(true).OnComplete(() =>
            {
                if (this == null) return;
                if (gateOpen || accountOpen || nameOpen || linkOpen) { rootGroup.alpha = 1f; return; }   // something reopened
                HideOnboardingPanels();
                gate.gameObject.SetActive(false);
                account.gameObject.SetActive(false);
                if (!toastVisible && !conflictVisible) root.gameObject.SetActive(false);
                rootGroup.alpha = 1f;
                backdrop.color = new Color(1, 1, 1, 0);
            });
        }

        // ───────────────────────────── save choice ─────────────────────────────

        private bool conflictVisible => conflict != null && conflict.gameObject.activeSelf;

        private Task<bool> AskWhichSave(KoSCloudSave.SaveSummary cloud, KoSCloudSave.SaveSummary device)
        {
            conflictTcs?.TrySetResult(true);
            conflictTcs = new TaskCompletionSource<bool>();
            HideLoading();
            BuildConflict(cloud, device);
            return conflictTcs.Task;
        }

        private void BuildConflict(KoSCloudSave.SaveSummary cloud, KoSCloudSave.SaveSummary device)
        {
            if (conflict != null) Destroy(conflict.gameObject);
            root.gameObject.SetActive(true);
            conflict = Rect(root, "SaveChoice");
            Stretch(conflict);
            Img(conflict, null, new Color(0.01f, 0.02f, 0.07f, 0.8f));
            var grp = conflict.gameObject.AddComponent<CanvasGroup>();

            var panel = Rect(conflict, "Panel");
            Anchor(panel, 0.5f, 0.5f, new Vector2(1000, 1180), Vector2.zero);
            Img(panel, G.Rounded(40, new Color(0.11f, 0.17f, 0.42f, 0.99f), new Color(0.04f, 0.07f, 0.2f, 0.99f), new Color(0.95f, 0.74f, 0.28f), 4f, 0.08f), White, true);
            var head = Text(panel, "CHOOSE YOUR SAVE", 58, Gold, TextAlignmentOptions.Center, true);
            Anchor(head.rectTransform, 0.5f, 1f, new Vector2(900, 90), new Vector2(0, -75));
            var info = Text(panel, "This account already has progress in the cloud, and this phone has guest progress. Which kingdom do you want to keep?", 32, Dim, TextAlignmentOptions.Center, false);
            Anchor(info.rectTransform, 0.5f, 1f, new Vector2(880, 120), new Vector2(0, -175));
            info.textWrappingMode = TextWrappingModes.Normal;

            SaveCard(panel, -235f, "CLOUD SAVE", "Your account", cloud, true, () => ResolveConflict(true));
            SaveCard(panel, 235f, "THIS PHONE", "Guest progress", device, false, () => ResolveConflict(false));

            var warn = Text(panel, "The save you don't keep will be replaced.", 30, ErrorRed, TextAlignmentOptions.Center, false);
            Anchor(warn.rectTransform, 0.5f, 0f, new Vector2(880, 60), new Vector2(0, 60));

            grp.alpha = 0f;
            grp.DOFade(1f, 0.2f).SetUpdate(true);
            panel.localScale = Vector3.one * 0.85f;
            panel.DOScale(1f, 0.35f).SetEase(Ease.OutBack).SetUpdate(true);
        }

        private void SaveCard(RectTransform panel, float x, string title, string subtitle, KoSCloudSave.SaveSummary s, bool recommended, Action onPick)
        {
            var c = Rect(panel, title);
            Anchor(c, 0.5f, 1f, new Vector2(440, 760), new Vector2(x, -300 - 380));
            c.pivot = new Vector2(0.5f, 0.5f);
            c.anchoredPosition = new Vector2(x, -300 - 380);
            Color top = recommended ? new Color(0.16f, 0.26f, 0.62f) : new Color(0.12f, 0.17f, 0.36f);
            Img(c, G.Rounded(30, top, new Color(0.04f, 0.07f, 0.2f), recommended ? new Color(1f, 0.82f, 0.35f) : new Color(0.45f, 0.58f, 1f, 0.6f), 3f, 0.1f), White, true);

            var icon = Rect(c, "Icon");
            Anchor(icon, 0.5f, 1f, new Vector2(84, 84), new Vector2(0, -70));
            Img(icon, recommended ? G.IconCloud() : G.IconPerson(), recommended ? Gold : Dim);
            var t = Text(c, title, 40, White, TextAlignmentOptions.Center, true);
            Anchor(t.rectTransform, 0.5f, 1f, new Vector2(420, 60), new Vector2(0, -150));
            var st = Text(c, subtitle + (s.savedMs > 0 ? "\n<size=80%>saved " + Ago(DateTimeOffset.FromUnixTimeMilliseconds(s.savedMs).UtcDateTime) + "</size>" : ""), 28, Dim, TextAlignmentOptions.Center, false);
            Anchor(st.rectTransform, 0.5f, 1f, new Vector2(420, 80), new Vector2(0, -210));
            st.textWrappingMode = TextWrappingModes.Normal;

            string[] labels = { "Name", "Trophies", "Wins", "Cards", "Coins", "Gems" };
            string[] values =
            {
                string.IsNullOrEmpty(s.name) ? "-" : s.name,
                Siege.Profile.PlayerProfileData.Format(s.trophies),
                Siege.Profile.PlayerProfileData.Format(s.wins),
                s.cards.ToString(),
                Siege.Profile.PlayerProfileData.Format(s.coins),
                Siege.Profile.PlayerProfileData.Format(s.gems),
            };
            for (int i = 0; i < labels.Length; i++)
            {
                var row = Rect(c, labels[i]);
                Anchor(row, 0.5f, 1f, new Vector2(380, 52), new Vector2(0, -290 - i * 56));
                if (i % 2 == 0) Img(row, G.Rounded(14, new Color(1, 1, 1, 0.06f), new Color(1, 1, 1, 0.06f), Color.clear, 0f, 0f), White, true);
                var l = Text(row, labels[i], 28, Dim, TextAlignmentOptions.Left, false);
                Stretch(l.rectTransform, 18, 0, 0, 0);
                var v = Text(row, values[i], 30, White, TextAlignmentOptions.Right, false, bold: true);
                Stretch(v.rectTransform, 0, 18, 0, 0);
            }

            var b = Rect(c, "Keep");
            Anchor(b, 0.5f, 0f, new Vector2(380, 110), new Vector2(0, 80));
            if (recommended) Img(b, G.Pill(52, G.GoldTop, G.GoldBottom, G.GoldEdge, 4f, 0.6f), White, true);
            else Img(b, G.Pill(52, new Color(0.38f, 0.66f, 1f), new Color(0.12f, 0.36f, 0.9f), new Color(0.03f, 0.12f, 0.4f), 4f, 0.55f), White, true);
            var bt = Text(b, "KEEP THIS", 40, recommended ? DarkBrown : White, TextAlignmentOptions.Center, !recommended, bold: recommended);
            Stretch(bt.rectTransform, 0, 0, 6, 0);
            Clickable(b.gameObject, onPick, 0.94f);
        }

        private void ResolveConflict(bool useCloud)
        {
            var tcs = conflictTcs;
            conflictTcs = null;
            if (conflict != null) Destroy(conflict.gameObject);
            conflict = null;
            ShowLoading(useCloud ? "Loading your cloud kingdom..." : "Uploading this phone's progress...");
            tcs?.TrySetResult(useCloud);
        }

        // ───────────────────────────── toast ─────────────────────────────

        private bool toastVisible;

        private void BuildToast()
        {
            toast = Rect(root, "Toast");
            Anchor(toast, 0.5f, 1f, new Vector2(820, 96), new Vector2(0, -180));
            Img(toast, G.Pill(48, new Color(0.1f, 0.14f, 0.32f, 0.97f), new Color(0.04f, 0.06f, 0.16f, 0.97f), new Color(1f, 0.8f, 0.3f, 0.9f), 3f, 0.1f), White, true).raycastTarget = false;
            toastGroup = toast.gameObject.AddComponent<CanvasGroup>();
            toastGroup.blocksRaycasts = false;
            toastGroup.alpha = 0f;
            toastText = Text(toast, "", 34, White, TextAlignmentOptions.Center, false);
            Stretch(toastText.rectTransform, 30, 30, 0, 0);
            toastText.enableAutoSizing = true;
            toastText.fontSizeMin = 22;
            toastText.fontSizeMax = 34;
        }

        public void Toast(string text)
        {
            if (toast == null) return;
            // Toasts live on their own so they stay visible after the screen closes.
            root.gameObject.SetActive(true);
            toastVisible = true;
            toast.SetAsLastSibling();
            toastText.text = text;
            toast.DOKill();
            toastGroup.DOKill();
            toast.anchoredPosition = new Vector2(0, -120);
            toast.DOAnchorPos(new Vector2(0, -180), 0.3f).SetEase(Ease.OutBack).SetUpdate(true);
            toastGroup.DOFade(1f, 0.2f).SetUpdate(true);
            toastGroup.DOFade(0f, 0.3f).SetDelay(2.4f).SetUpdate(true).OnComplete(() =>
            {
                toastVisible = false;
                if (this != null && !gateOpen && !accountOpen && !conflictVisible && loadingGroup.alpha < 0.01f) root.gameObject.SetActive(false);
            });
        }

        // ───────────────────────────── UI helpers ─────────────────────────────

        private RectTransform CloseButton(RectTransform parent, Vector2 pos, Action onClick)
        {
            var b = Rect(parent, "Close");
            b.anchorMin = b.anchorMax = new Vector2(1f, 1f);
            b.sizeDelta = new Vector2(92, 92);
            b.anchoredPosition = pos;
            Img(b, G.Rounded(46, new Color(1f, 0.45f, 0.38f), new Color(0.78f, 0.14f, 0.1f), new Color(0.3f, 0.04f, 0.02f), 4f, 0.5f), White);
            var x = Rect(b, "X");
            Stretch(x, 22, 22, 22, 22);
            Img(x, G.IconClose(), White);
            Clickable(b.gameObject, onClick, 0.9f);
            return b;
        }

        private static RectTransform Rect(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 5;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        private static void Stretch(RectTransform rt, float left = 0, float right = 0, float bottom = 0, float top = 0)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        private static void Anchor(RectTransform rt, float ax, float ay, Vector2 size, Vector2 pos)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(ax, ay);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = size;
            rt.anchoredPosition = pos;
        }

        private static Image Img(RectTransform rt, Sprite sprite, Color color, bool sliced = false)
        {
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.raycastTarget = false;
            if (sliced && sprite != null) { img.type = Image.Type.Sliced; img.pixelsPerUnitMultiplier = 1f; }
            return img;
        }

        private TextMeshProUGUI Text(RectTransform parent, string text, float size, Color color, TextAlignmentOptions align, bool outline, bool bold = false, bool body = false)
        {
            var rt = Rect(parent, "Text");
            Stretch(rt);
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            TMP_FontAsset f = null;
            if (art != null)
            {
                if (body) f = art.bodyFont;
                else if (outline) f = art.outlineFont != null ? art.outlineFont : art.titleFont;
                else f = art.titleFont != null ? art.titleFont : art.outlineFont;
            }
            if (f == null) f = TMP_Settings.defaultFontAsset;
            if (f != null) t.font = f;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.alignment = align;
            t.raycastTarget = false;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Overflow;
            if (bold && (art == null || art.titleFont == null)) t.fontStyle = FontStyles.Bold;
            if (outline && (art == null || art.outlineFont == null))
            {
                t.outlineWidth = 0.18f;
                t.outlineColor = new Color32(20, 12, 4, 255);
            }
            return t;
        }

        private static void Clickable(GameObject go, Action onClick, float pressScale)
        {
            var img = go.GetComponent<Image>();
            if (img != null) img.raycastTarget = true;
            else
            {
                img = go.AddComponent<Image>();
                img.color = new Color(0, 0, 0, 0);
            }
            var p = go.AddComponent<KoSPressable>();
            p.onClick = onClick;
            p.pressScale = pressScale;
        }

        private static string Ago(DateTime utc)
        {
            var d = DateTime.UtcNow - utc;
            if (d.TotalSeconds < 45) return "just now";
            if (d.TotalMinutes < 60) return Mathf.Max(1, (int)d.TotalMinutes) + " min ago";
            if (d.TotalHours < 24) return (int)d.TotalHours + " h ago";
            return (int)d.TotalDays + " d ago";
        }
    }

    /// <summary>Press-to-squash button with click sound and haptic.</summary>
    internal class KoSPressable : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler, IPointerExitHandler
    {
        public Action onClick;
        public float pressScale = 0.94f;
        private bool down;

        public void OnPointerDown(PointerEventData e)
        {
            down = true;
            transform.DOKill(true);
            transform.DOScale(pressScale, 0.08f).SetUpdate(true);
        }

        public void OnPointerUp(PointerEventData e) => Release();
        public void OnPointerExit(PointerEventData e) { if (down) Release(); }

        private void Release()
        {
            down = false;
            transform.DOKill(true);
            transform.DOScale(1f, 0.25f).SetEase(Ease.OutBack, 3f).SetUpdate(true);
        }

        public void OnPointerClick(PointerEventData e)
        {
            if (e.dragging) return;
            KoSHaptics.Click();
            onClick?.Invoke();
        }

        private void OnDisable()
        {
            transform.DOKill();
            transform.localScale = Vector3.one;
        }
    }

    /// <summary>Gold border + bright icon while an input field is focused.</summary>
    internal class KoSFieldFocus : MonoBehaviour, ISelectHandler, IDeselectHandler
    {
        public Image frame, icon;
        private static readonly Color Focus = new Color(1f, 0.85f, 0.4f);

        public void OnSelect(BaseEventData e)
        {
            if (icon != null) icon.DOColor(Focus, 0.15f).SetUpdate(true);
            transform.DOKill(true);
            transform.DOScale(1.015f, 0.12f).SetUpdate(true);
            if (frame != null) frame.DOColor(new Color(1f, 0.93f, 0.75f), 0.15f).SetUpdate(true);
        }

        public void OnDeselect(BaseEventData e)
        {
            if (icon != null) icon.DOColor(new Color(0.66f, 0.74f, 0.95f, 0.9f), 0.15f).SetUpdate(true);
            transform.DOKill(true);
            transform.DOScale(1f, 0.12f).SetUpdate(true);
            if (frame != null) frame.DOColor(Color.white, 0.15f).SetUpdate(true);
        }
    }

    /// <summary>Click sound + short vibration through the game's own systems, when present.</summary>
    internal static class KoSHaptics
    {
        public static void Click()
        {
            try { KoSAudio.Play2D("card_select", 0.8f); } catch (Exception) { }
            try { KoSSettings.Haptic(10); } catch (Exception) { }
        }

        public static void Tap()
        {
            try { KoSSettings.Haptic(25); } catch (Exception) { }
        }
    }
}


// bust7

// bust8
