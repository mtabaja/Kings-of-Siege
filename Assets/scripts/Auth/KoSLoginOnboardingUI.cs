using System;
using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using Siege.Profile;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using G = Siege.Auth.KoSLoginGfx;

namespace Siege.Auth
{
    /// <summary>
    /// Guest-first onboarding screens (same look as the login card):
    ///  - Start view: PLAY NOW (anonymous account) + "Already have an account? Sign In".
    ///  - Providers view: Google / Apple, with email as a fallback.
    ///  - "Name Your King" after the tutorial (also used for Change Name).
    ///  - "Protect Your Kingdom!" link popup after 3 multiplayer battles (+25 gems once).
    ///  - Account card (Settings > ACCOUNT): name, Player ID, Guest / Linked, link, sign out, delete.
    /// Rules live in KoSOnboarding; logins in KoSAuth.
    /// </summary>
    public partial class KoSLoginScreen
    {
        private enum GateView { Start, Providers, Email }

        private GateView currentView = GateView.Start;
        private bool nameOpen, linkOpen, accountOpen, deleteArmed, signOutArmed;
        private TextMeshProUGUI subtitle;
        private RectTransform startPanel, providersPanel, backLink, playNow;

        // name
        private RectTransform namePanel, nameCard, nameClose, avatarGrid;
        private TextMeshProUGUI nameTitle, nameSub, nameMsg;
        private TMP_InputField kingNameField;
        private Image namePreview;
        private readonly List<Image> avatarFrames = new List<Image>();
        private int pendingAvatar;
        private bool renameMode;

        // link
        private RectTransform linkPanel, linkCard, linkReward, linkClose;
        private TextMeshProUGUI linkLater;
        private bool linkFromSettings;

        // account
        private RectTransform account;
        private CanvasGroup accountGroup;
        private Image accAvatar;
        private TextMeshProUGUI accName, accId, accStatus, accDetail, accCloud, accMainLabel, accNote, accDelete;
        private Image accMainBg;
        private Sprite goldPill, bluePill;

        private static Sprite appleIcon, gemIcon;

        // ───────────────────────────── views ─────────────────────────────

        private void ShowView(GateView view, bool animate)
        {
            currentView = view;
            EnsureOnboardingBuilt();
            bool email = view == GateView.Email;
            startPanel.gameObject.SetActive(view == GateView.Start);
            providersPanel.gameObject.SetActive(view == GateView.Providers);
            card.gameObject.SetActive(email);
            var or = formBody.Find("Or"); if (or != null) or.gameObject.SetActive(false);
            var gg = formBody.Find("Google"); if (gg != null) gg.gameObject.SetActive(false);
            backLink.gameObject.SetActive(email || (view == GateView.Providers && !gateClosable));

            subtitle.text = view == GateView.Start ? "Build your army. Defend your kingdom."
                : view == GateView.Providers ? "Sign in to load your kingdom"
                : "Sign in with your email";

            if (email) { SetMessage("", ErrorRed); Layout(false); }
            else FitContent(view == GateView.Start ? 560f : 760f);

            RectTransform shown = view == GateView.Start ? startPanel : view == GateView.Providers ? providersPanel : card;
            if (animate)
            {
                shown.DOKill(true);
                shown.localScale = Vector3.one * 0.94f;
                shown.DOScale(1f, 0.28f).SetEase(Ease.OutBack).SetUpdate(true);
            }

            playNow.DOKill();
            playNow.localScale = Vector3.one;
            if (view == GateView.Start)
                playNow.DOScale(1.045f, 0.8f).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetUpdate(true).SetLink(playNow.gameObject);
        }

        private void FitContent(float panelH)
        {
            float screenH = root.rect.height > 100f ? root.rect.height : H;
            float scale = Mathf.Clamp((screenH - 280f) / (630f + panelH + 20f), 0.6f, 1f);
            content.localScale = new Vector3(scale, scale, 1f);
        }

        private void OnBack()
        {
            if (busy) return;
            KoSHaptics.Click();
            if (currentView == GateView.Email) ShowView(GateView.Providers, true);
            else if (currentView == GateView.Providers && !gateClosable) ShowView(GateView.Start, true);
        }

        private void HideOnboardingPanels()
        {
            if (namePanel != null) namePanel.gameObject.SetActive(false);
            if (linkPanel != null) linkPanel.gameObject.SetActive(false);
            nameOpen = false;
            linkOpen = false;
        }

        private bool onboardingBuilt;

        private void EnsureOnboardingBuilt()
        {
            if (onboardingBuilt) return;
            onboardingBuilt = true;
            if (goldPill == null) goldPill = G.Pill(56, G.GoldTop, G.GoldBottom, G.GoldEdge, 4f, 0.6f);
            BuildStartPanel();
            BuildProvidersPanel();

            backLink = Rect(gate, "Back");
            Anchor(backLink, 0.5f, 0f, new Vector2(500, 100), new Vector2(0, 150));
            var bt = Text(backLink, "<u>Back</u>", 38, Cream, TextAlignmentOptions.Center, true);
            Stretch(bt.rectTransform);
            Clickable(backLink.gameObject, OnBack, 0.94f);

            BuildNamePanel();
            BuildLinkPanel();
        }

        // ───────────────────────────── start view ─────────────────────────────

        private void BuildStartPanel()
        {
            startPanel = Rect(content, "Start");
            startPanel.anchorMin = startPanel.anchorMax = new Vector2(0.5f, 1f);
            startPanel.pivot = new Vector2(0.5f, 1f);
            startPanel.sizeDelta = new Vector2(920, 560);
            startPanel.anchoredPosition = new Vector2(0, -660f);

            playNow = Rect(startPanel, "PlayNow");
            Anchor(playNow, 0.5f, 1f, new Vector2(780, 200), new Vector2(0, -150));
            var sh = Rect(playNow, "Shadow");
            Stretch(sh, -30, -30, -44, -14);
            Img(sh, G.Shadow(60, 30), new Color(0, 0, 0, 0.5f), true);
            Img(playNow, G.Pill(90, G.GoldTop, G.GoldBottom, G.GoldEdge, 5f, 0.6f), White, true);
            var pl = Text(playNow, "PLAY NOW", 84, DarkBrown, TextAlignmentOptions.Center, false);
            Stretch(pl.rectTransform, 0, 0, 10, 0);
            Clickable(playNow.gameObject, OnPlayNow, 0.93f);

            var hint = Text(startPanel, "No sign-up needed. Jump straight into battle!", 32, Dim, TextAlignmentOptions.Center, false);
            Anchor(hint.rectTransform, 0.5f, 1f, new Vector2(900, 60), new Vector2(0, -300));

            var signIn = Rect(startPanel, "SignIn");
            Anchor(signIn, 0.5f, 1f, new Vector2(860, 110), new Vector2(0, -450));
            Img(signIn, G.Pill(55, new Color(0.08f, 0.12f, 0.3f, 0.9f), new Color(0.03f, 0.05f, 0.15f, 0.9f), new Color(0.45f, 0.58f, 1f, 0.5f), 2.5f, 0.1f), White, true);
            var st = Text(signIn, "Already have an account?  <color=#FFD54A><u>Sign In</u></color>", 36, Cream, TextAlignmentOptions.Center, false);
            Stretch(st.rectTransform, 0, 0, 4, 0);
            Clickable(signIn.gameObject, () => { if (!busy) { KoSHaptics.Click(); ShowView(GateView.Providers, true); } }, 0.96f);
        }

        private async void OnPlayNow()
        {
            if (busy) return;
            KoSHaptics.Click();
            KoSOnboarding.EnsureTemporaryIdentity();
            SetBusy(true, "Preparing your kingdom...");
            string err = await KoSAuth.PlayAsGuest();
            if (this == null) return;
            if (err != null)
            {
                // No connection: play offline now; the guest account is created on the next launch.
                Debug.LogWarning("[KoSLogin] Guest account not created yet: " + err);
                KoSAuth.IsGuest = true;
                SetBusy(false);
                CloseAll();
                return;
            }
            ShowLoading("Preparing your kingdom...");
            await KoSCloudSave.EnsureSynced();
            if (this == null) return;
            SetBusy(false);
            CloseAll();   // the tutorial starts once the screen is closed
        }

        // ───────────────────────────── providers view ─────────────────────────────

        private void BuildProvidersPanel()
        {
            providersPanel = Rect(content, "Providers");
            providersPanel.anchorMin = providersPanel.anchorMax = new Vector2(0.5f, 1f);
            providersPanel.pivot = new Vector2(0.5f, 1f);
            providersPanel.sizeDelta = new Vector2(920, 740);
            providersPanel.anchoredPosition = new Vector2(0, -630f);
            CardBackground(providersPanel);

            var head = Text(providersPanel, "WELCOME BACK", 56, Gold, TextAlignmentOptions.Center, true);
            Anchor(head.rectTransform, 0.5f, 1f, new Vector2(840, 80), new Vector2(0, -80));
            var info = Text(providersPanel, "Sign in with the account you linked to load your kingdom on this device.", 32, Dim, TextAlignmentOptions.Center, false);
            Anchor(info.rectTransform, 0.5f, 1f, new Vector2(800, 100), new Vector2(0, -175));
            info.textWrappingMode = TextWrappingModes.Normal;

            ProviderButton(providersPanel, KoSAuth.Provider.Google, new Vector2(0, -305));
            ProviderButton(providersPanel, KoSAuth.Provider.Apple, new Vector2(0, -445));

            var orRow = Rect(providersPanel, "Or");
            Anchor(orRow, 0.5f, 1f, new Vector2(820, 40), new Vector2(0, -555));
            var l1 = Rect(orRow, "L"); l1.anchorMin = new Vector2(0f, 0.5f); l1.anchorMax = new Vector2(0.42f, 0.5f); l1.sizeDelta = new Vector2(0, 2); l1.anchoredPosition = Vector2.zero;
            Img(l1, null, new Color(1f, 1f, 1f, 0.18f));
            var l2 = Rect(orRow, "R"); l2.anchorMin = new Vector2(0.58f, 0.5f); l2.anchorMax = new Vector2(1f, 0.5f); l2.sizeDelta = new Vector2(0, 2); l2.anchoredPosition = Vector2.zero;
            Img(l2, null, new Color(1f, 1f, 1f, 0.18f));
            var orT = Text(orRow, "OR", 28, Dim, TextAlignmentOptions.Center, false);
            Stretch(orT.rectTransform);

            var mail = Rect(providersPanel, "Email");
            Anchor(mail, 0.5f, 1f, new Vector2(600, 90), new Vector2(0, -640));
            var mt = Text(mail, "<u>Use email instead</u>", 36, Gold, TextAlignmentOptions.Center, false);
            Stretch(mt.rectTransform);
            Clickable(mail.gameObject, () => { if (!busy) { KoSHaptics.Click(); ShowView(GateView.Email, true); } }, 0.95f);
        }

        private void CardBackground(RectTransform panel)
        {
            var shadow = Rect(panel, "Shadow");
            Stretch(shadow, -40, -40, -60, -20);
            Img(shadow, G.Shadow(40, 36), new Color(0, 0, 0, 0.55f), true);
            Img(panel, G.Rounded(40, new Color(0.11f, 0.17f, 0.42f, 0.99f), new Color(0.04f, 0.07f, 0.2f, 0.99f), new Color(0.95f, 0.74f, 0.28f), 4f, 0.08f), White, true).raycastTarget = true;
            var inner = Rect(panel, "InnerLine");
            Stretch(inner, 12, 12, 12, 12);
            Img(inner, G.Rounded(30, Color.clear, Color.clear, new Color(1f, 1f, 1f, 0.07f), 2f, 0f), White, true);
        }

        private RectTransform ProviderButton(RectTransform parent, KoSAuth.Provider p, Vector2 pos)
        {
            bool google = p == KoSAuth.Provider.Google;
            var b = Rect(parent, google ? "Google" : "Apple");
            Anchor(b, 0.5f, 1f, new Vector2(820, 118), pos);
            if (google) Img(b, G.Pill(56, Color.white, new Color(0.9f, 0.92f, 0.96f), new Color(0.75f, 0.78f, 0.85f), 3f, 0.3f), White, true);
            else Img(b, G.Pill(56, new Color(0.16f, 0.16f, 0.17f), new Color(0.02f, 0.02f, 0.02f), new Color(0.45f, 0.45f, 0.48f), 3f, 0.15f), White, true);

            var logo = Rect(b, "Logo");
            logo.anchorMin = logo.anchorMax = new Vector2(0f, 0.5f);
            logo.sizeDelta = new Vector2(64, 64);
            logo.anchoredPosition = new Vector2(90, 2);
            if (google)
            {
                if (art != null && art.googleLogo != null) Img(logo, art.googleLogo, White).preserveAspect = true;
                else
                {
                    Img(logo, G.Rounded(30, Color.white, Color.white, new Color(0.85f, 0.87f, 0.9f), 2f, 0f), White, true);
                    var gT = Text(logo, "<color=#4285F4>G</color>", 46, White, TextAlignmentOptions.Center, false, bold: true);
                    Stretch(gT.rectTransform, 0, 0, 2, 0);
                }
            }
            else Img(logo, AppleIcon(), White).preserveAspect = true;

            var label = Text(b, google ? "Continue with Google" : "Continue with Apple", 40,
                google ? new Color(0.18f, 0.2f, 0.25f) : Color.white, TextAlignmentOptions.Center, false, bold: true);
            Stretch(label.rectTransform, 90, 0, 4, 0);
            Clickable(b.gameObject, () => OnProvider(p), 0.95f);
            return b;
        }

        private void OnApple() => OnProvider(KoSAuth.Provider.Apple);

        /// <summary>Google / Apple from any screen: links a guest (same progress) or signs in.</summary>
        private async void OnProvider(KoSAuth.Provider p)
        {
            if (busy) return;
            KoSHaptics.Click();
            bool wasGuest = KoSAuth.IsAnonymous;
            bool hadReward = KoSOnboarding.LinkRewarded;
            SetBusy(true, p == KoSAuth.Provider.Google ? "Opening Google..." : "Opening Apple...");
            string err = await KoSAuth.SignInWith(p);
            if (this == null) return;
            if (err == null && (!KoSAuth.SignedIn || KoSAuth.IsAnonymous)) { SetBusy(false); return; }   // closed the picker
            if (!wasGuest) { await AfterAuth(err, null); return; }

            if (err != null) { SetBusy(false); Fail(err, null); return; }
            ShowLoading("Protecting your kingdom...");
            await KoSCloudSave.EnsureSynced();   // only does work when we switched to an existing account
            if (this == null) return;   // the menu reloaded with the chosen save
            SetBusy(false);
            bool rewarded = !hadReward && KoSOnboarding.LinkRewarded;
            bool fromAccount = linkFromSettings;
            CloseAll();
            Toast(rewarded ? "Kingdom protected! +" + KoSOnboarding.LinkReward + " gems" : "Account linked! Your kingdom is safe.");
            if (fromAccount) StartCoroutine(ReopenAccount());
        }

        private IEnumerator ReopenAccount()
        {
            yield return new WaitForSecondsRealtime(0.3f);
            ShowAccount();
        }

        // ───────────────────────────── Name Your King ─────────────────────────────

        private RectTransform Overlay(string name, out RectTransform panel, Vector2 size)
        {
            var o = Rect(root, name);
            Stretch(o);
            Img(o, null, new Color(0.01f, 0.02f, 0.07f, 0.82f)).raycastTarget = true;
            o.gameObject.AddComponent<CanvasGroup>();
            panel = Rect(o, "Panel");
            Anchor(panel, 0.5f, 0.5f, size, Vector2.zero);
            CardBackground(panel);
            o.gameObject.SetActive(false);
            return o;
        }

        private void PopIn(RectTransform overlay, RectTransform panel)
        {
            root.gameObject.SetActive(true);
            rootGroup.DOKill();
            rootGroup.alpha = 1f;
            overlay.gameObject.SetActive(true);
            overlay.SetAsLastSibling();
            toast.SetAsLastSibling();
            loading.SetAsLastSibling();
            var grp = overlay.GetComponent<CanvasGroup>();
            grp.DOKill();
            grp.alpha = 0f;
            grp.DOFade(1f, 0.2f).SetUpdate(true);
            panel.DOKill(true);
            panel.localScale = Vector3.one * 0.85f;
            panel.DOScale(FitScale(panel), 0.35f).SetEase(Ease.OutBack).SetUpdate(true);
        }

        private float FitScale(RectTransform panel)
        {
            float screenH = root.rect.height > 100f ? root.rect.height : H;
            return Mathf.Clamp((screenH - 160f) / panel.sizeDelta.y, 0.6f, 1f);
        }

        private Sprite[] AvatarSprites()
        {
            var pc = ProfileController.Instance;
            if (pc == null) pc = FindFirstObjectByType<ProfileController>(FindObjectsInactive.Include);
            return pc != null ? pc.avatarSprites : null;
        }

        private void BuildNamePanel()
        {
            var sprites = AvatarSprites();
            int count = sprites != null ? Mathf.Min(sprites.Length, 15) : 0;
            int rows = Mathf.CeilToInt(count / 5f);
            float gridH = rows * 160f;
            float h = 690f + (count > 0 ? 70f + gridH : 0f) + 220f;

            namePanel = Overlay("NameYourKing", out nameCard, new Vector2(960, h));

            var glow = Rect(nameCard, "Glow");
            Anchor(glow, 0.5f, 1f, new Vector2(700, 500), new Vector2(0, -120));
            Img(glow, G.Glow(), new Color(1f, 0.75f, 0.3f, 0.22f));
            var ring = Rect(nameCard, "Portrait");
            Anchor(ring, 0.5f, 1f, new Vector2(210, 210), new Vector2(0, -150));
            Img(ring, G.Rounded(105, G.GoldTop, G.GoldBottom, G.GoldEdge, 4f, 0.4f), White, true);
            var pic = Rect(ring, "Pic");
            Stretch(pic, 12, 12, 12, 12);
            namePreview = Img(pic, art != null && art.crest != null ? art.crest : G.Shield(), White);
            namePreview.preserveAspect = true;

            nameTitle = Text(nameCard, "NAME YOUR KING", 66, Gold, TextAlignmentOptions.Center, true);
            Anchor(nameTitle.rectTransform, 0.5f, 1f, new Vector2(900, 90), new Vector2(0, -320));
            nameTitle.enableVertexGradient = true;
            nameTitle.colorGradient = new VertexGradient(new Color(1f, 0.96f, 0.62f), new Color(1f, 0.96f, 0.62f), new Color(1f, 0.68f, 0.14f), new Color(1f, 0.68f, 0.14f));
            nameTitle.color = White;
            nameSub = Text(nameCard, "Your legend begins here.", 34, Dim, TextAlignmentOptions.Center, false);
            Anchor(nameSub.rectTransform, 0.5f, 1f, new Vector2(900, 50), new Vector2(0, -385));

            var row = Field(nameCard, G.IconPerson(), "King name", TMP_InputField.ContentType.Standard, KoSOnboarding.NameMax, out kingNameField);
            Anchor(row, 0.5f, 1f, new Vector2(820, 110), new Vector2(0, -490));
            kingNameField.onSubmit.AddListener(_ => OnConfirmName());

            nameMsg = Text(nameCard, "", 29, ErrorRed, TextAlignmentOptions.Center, false);
            Anchor(nameMsg.rectTransform, 0.5f, 1f, new Vector2(860, 50), new Vector2(0, -575));
            nameMsg.textWrappingMode = TextWrappingModes.Normal;

            avatarFrames.Clear();
            if (count > 0)
            {
                var lbl = Text(nameCard, "CHOOSE YOUR PORTRAIT", 34, Cream, TextAlignmentOptions.Center, true);
                Anchor(lbl.rectTransform, 0.5f, 1f, new Vector2(860, 50), new Vector2(0, -640));
                avatarGrid = Rect(nameCard, "Avatars");
                Anchor(avatarGrid, 0.5f, 1f, new Vector2(800, gridH), new Vector2(0, -690f - gridH / 2f));
                for (int i = 0; i < count; i++)
                {
                    int idx = i;
                    int r = i / 5, c = i % 5;
                    int inRow = Mathf.Min(5, count - r * 5);
                    float x = (c - (inRow - 1) / 2f) * 160f;
                    var cell = Rect(avatarGrid, "Avatar" + i);
                    cell.anchorMin = cell.anchorMax = new Vector2(0.5f, 1f);
                    cell.sizeDelta = new Vector2(140, 140);
                    cell.anchoredPosition = new Vector2(x, -80f - r * 160f);
                    var frame = Img(cell, G.Rounded(28, new Color(0.08f, 0.12f, 0.3f), new Color(0.03f, 0.05f, 0.15f), new Color(0.45f, 0.58f, 1f, 0.5f), 3f, 0f), White, true);
                    var p = Rect(cell, "Pic");
                    Stretch(p, 10, 10, 10, 10);
                    Img(p, sprites[i], White).preserveAspect = true;
                    avatarFrames.Add(frame);
                    Clickable(cell.gameObject, () => SelectAvatar(idx), 0.92f);
                }
            }

            var ok = Rect(nameCard, "Confirm");
            Anchor(ok, 0.5f, 0f, new Vector2(620, 130), new Vector2(0, 110));
            Img(ok, goldPill, White, true);
            var okT = Text(ok, "CONFIRM", 52, DarkBrown, TextAlignmentOptions.Center, false);
            Stretch(okT.rectTransform, 0, 0, 6, 0);
            Clickable(ok.gameObject, OnConfirmName, 0.94f);

            nameClose = CloseButton(nameCard, new Vector2(-40, -40), () => { if (!busy) { nameOpen = false; namePanel.gameObject.SetActive(false); ShowAccount(); } });
        }

        private void SelectAvatar(int idx)
        {
            pendingAvatar = idx;
            var sprites = AvatarSprites();
            if (sprites != null && idx < sprites.Length && sprites[idx] != null) namePreview.sprite = sprites[idx];
            for (int i = 0; i < avatarFrames.Count; i++)
            {
                bool on = i == idx;
                avatarFrames[i].sprite = on
                    ? G.Rounded(28, new Color(0.2f, 0.3f, 0.65f), new Color(0.06f, 0.1f, 0.3f), new Color(1f, 0.82f, 0.3f), 6f, 0f)
                    : G.Rounded(28, new Color(0.08f, 0.12f, 0.3f), new Color(0.03f, 0.05f, 0.15f), new Color(0.45f, 0.58f, 1f, 0.5f), 3f, 0f);
                avatarFrames[i].transform.DOKill(true);
                if (on) avatarFrames[i].transform.DOPunchScale(Vector3.one * 0.12f, 0.3f, 6, 0.6f).SetUpdate(true);
            }
        }

        /// <summary>After the tutorial (rename = false) or from the account card (rename = true).</summary>
        private void ShowName(bool rename)
        {
            EnsureOnboardingBuilt();
            renameMode = rename;
            accountOpen = false;
            account.gameObject.SetActive(false);
            nameOpen = true;
            nameTitle.text = rename ? "CHANGE NAME" : "NAME YOUR KING";
            nameSub.text = rename ? "Pick a new name and portrait." : "Your legend begins here.";
            nameClose.gameObject.SetActive(rename);
            nameMsg.text = "";
            kingNameField.text = PlayerProfileData.PlayerName;
            var sprites = AvatarSprites();
            int avatar = PlayerProfileData.AvatarIndex;
            if (sprites == null || sprites.Length == 0) avatar = 0;
            else avatar = Mathf.Clamp(avatar, 0, Mathf.Min(sprites.Length, 15) - 1);
            SelectAvatar(avatar);
            backdrop.DOKill();
            backdrop.color = new Color(1, 1, 1, 0);
            PopIn(namePanel, nameCard);
        }

        private void OnConfirmName()
        {
            if (busy || !nameOpen) return;
            string err = KoSOnboarding.ValidateName(kingNameField.text, out string clean);
            if (err == null && !PlayerProfileData.TrySetPlayerName(clean, out string e2)) err = e2;
            if (err != null)
            {
                nameMsg.text = err;
                nameCard.DOKill(true);
                nameCard.DOShakeAnchorPos(0.35f, new Vector2(22f, 0f), 18, 0f, false, true).SetUpdate(true);
                KoSHaptics.Tap();
                return;
            }
            PlayerProfileData.AvatarIndex = pendingAvatar;
            KoSOnboarding.Named = true;
            KoSHaptics.Click();
            bool rename = renameMode;
            nameOpen = false;
            if (rename) { namePanel.gameObject.SetActive(false); ShowAccount(); Toast("Name changed to " + clean + "."); }
            else { CloseAll(); Toast("All hail King " + clean + "!"); }
            _ = KoSCloudSave.SaveNow("name");
        }

        // ───────────────────────────── link popup ─────────────────────────────

        private void BuildLinkPanel()
        {
            linkPanel = Overlay("ProtectKingdom", out linkCard, new Vector2(960, 1120));

            var glow = Rect(linkCard, "Glow");
            Anchor(glow, 0.5f, 1f, new Vector2(760, 560), new Vector2(0, -130));
            Img(glow, G.Glow(), new Color(0.35f, 0.5f, 1f, 0.35f));
            var crestR = Rect(linkCard, "Crest");
            bool hasLogo = art != null && art.logo != null;
            Anchor(crestR, 0.5f, 1f, hasLogo ? new Vector2(290, 290) : new Vector2(190, 222), new Vector2(0, hasLogo ? -145 : -150));
            Img(crestR, hasLogo ? art.logo : art != null && art.crest != null ? art.crest : G.Shield(), White).preserveAspect = true;

            var head = Text(linkCard, "PROTECT YOUR KINGDOM!", 60, Gold, TextAlignmentOptions.Center, true);
            Anchor(head.rectTransform, 0.5f, 1f, new Vector2(900, 90), new Vector2(0, -320));
            head.enableAutoSizing = true;
            head.fontSizeMin = 38;
            head.fontSizeMax = 60;
            head.enableVertexGradient = true;
            head.colorGradient = new VertexGradient(new Color(1f, 0.96f, 0.62f), new Color(1f, 0.96f, 0.62f), new Color(1f, 0.68f, 0.14f), new Color(1f, 0.68f, 0.14f));
            head.color = White;

            var body = Text(linkCard, "Link your account to protect your progress and continue playing on another device.", 34, Dim, TextAlignmentOptions.Center, false);
            Anchor(body.rectTransform, 0.5f, 1f, new Vector2(820, 120), new Vector2(0, -425));
            body.textWrappingMode = TextWrappingModes.Normal;

            linkReward = Rect(linkCard, "Reward");
            Anchor(linkReward, 0.5f, 1f, new Vector2(380, 96), new Vector2(0, -555));
            Img(linkReward, G.Pill(48, new Color(0.35f, 0.15f, 0.55f), new Color(0.15f, 0.05f, 0.3f), new Color(1f, 0.82f, 0.35f), 3f, 0.25f), White, true);
            var gem = Rect(linkReward, "Gem");
            gem.anchorMin = gem.anchorMax = new Vector2(0f, 0.5f);
            gem.sizeDelta = new Vector2(70, 70);
            gem.anchoredPosition = new Vector2(70, 2);
            Img(gem, GemIcon(), White).preserveAspect = true;
            var rt = Text(linkReward, "+" + KoSOnboarding.LinkReward + " GEMS", 44, White, TextAlignmentOptions.Center, true);
            Stretch(rt.rectTransform, 80, 0, 4, 0);

            ProviderButton(linkCard, KoSAuth.Provider.Google, new Vector2(0, -700));
            ProviderButton(linkCard, KoSAuth.Provider.Apple, new Vector2(0, -840));

            var later = Rect(linkCard, "Later");
            Anchor(later, 0.5f, 0f, new Vector2(600, 90), new Vector2(0, 90));
            linkLater = Text(later, "<u>Maybe Later</u>", 38, Cream, TextAlignmentOptions.Center, false);
            Stretch(linkLater.rectTransform);
            Clickable(later.gameObject, OnMaybeLater, 0.95f);

            linkClose = CloseButton(linkCard, new Vector2(-40, -40), OnMaybeLater);
        }

        /// <summary>fromSettings: opened by the player (no "later" counters, offers a close button).</summary>
        private void ShowLink(bool fromSettings)
        {
            EnsureOnboardingBuilt();
            linkFromSettings = fromSettings;
            accountOpen = false;
            account.gameObject.SetActive(false);
            linkOpen = true;
            linkReward.gameObject.SetActive(!KoSOnboarding.LinkRewarded);
            linkLater.text = fromSettings ? "<u>Not now</u>" : "<u>Maybe Later</u>";
            linkClose.gameObject.SetActive(fromSettings);
            backdrop.DOKill();
            backdrop.color = new Color(1, 1, 1, 0);
            PopIn(linkPanel, linkCard);
            linkReward.DOKill(true);
            linkReward.DOPunchScale(Vector3.one * 0.12f, 0.5f, 5, 0.5f).SetDelay(0.35f).SetUpdate(true);
        }

        private void OnMaybeLater()
        {
            if (busy) return;
            KoSHaptics.Click();
            bool fromSettings = linkFromSettings;
            if (!fromSettings) KoSOnboarding.DismissLink();
            linkOpen = false;
            if (fromSettings) { linkPanel.gameObject.SetActive(false); ShowAccount(); }
            else CloseAll();
        }

        // ───────────────────────────── watcher ─────────────────────────────

        /// <summary>Opens "Name Your King" after the tutorial and the link popup when its rules say so.</summary>
        private IEnumerator OnboardingWatch()
        {
            var wait = new WaitForSecondsRealtime(0.5f);
            float idle = 0f;
            if (pendingRestartToast != null) { Toast(pendingRestartToast); pendingRestartToast = null; }
            while (true)
            {
                yield return wait;
                bool tutorial;
                try { tutorial = Siege.Tutorial.KoSTutorial.IsRunning; } catch (Exception) { tutorial = false; }
                if (Interactive || conflictVisible || KoSCloudSave.Syncing || tutorial || SceneManager.GetActiveScene().name != MenuScene)
                {
                    idle = 0f;
                    continue;
                }
                idle += 0.5f;
                if (idle < 1.5f) continue;
                if (!KoSAuth.SignedIn && !KoSAuth.IsGuest) continue;

                bool askName = false, offerLink = false;
                try
                {
                    askName = KoSOnboarding.ShouldAskName();
                    offerLink = !askName && KoSAuth.Available && KoSOnboarding.ShouldOfferLink();
                }
                catch (Exception e) { Debug.LogWarning("[KoSLogin] Onboarding check: " + e.Message); }
                if (askName) { ShowName(false); idle = 0f; }
                else if (offerLink) { ShowLink(false); idle = 0f; }
            }
        }

        // ───────────────────────────── account card ─────────────────────────────

        private void BuildAccount()
        {
            if (goldPill == null)
            {
                goldPill = G.Pill(56, G.GoldTop, G.GoldBottom, G.GoldEdge, 4f, 0.6f);
                bluePill = G.Pill(56, new Color(0.38f, 0.66f, 1f), new Color(0.12f, 0.36f, 0.9f), new Color(0.03f, 0.12f, 0.4f), 4f, 0.55f);
            }
            RectTransform panel;
            account = Overlay("Account", out panel, new Vector2(960, 1120));
            accountGroup = account.GetComponent<CanvasGroup>();
            account.gameObject.SetActive(false);

            var head = Text(panel, "ACCOUNT", 62, Gold, TextAlignmentOptions.Center, true);
            Anchor(head.rectTransform, 0.5f, 1f, new Vector2(800, 90), new Vector2(0, -80));
            CloseButton(panel, new Vector2(-40, -40), () => { if (!busy) CloseAll(); });

            // profile row
            var ring = Rect(panel, "Avatar");
            Anchor(ring, 0.5f, 1f, new Vector2(170, 170), new Vector2(-330, -245));
            Img(ring, G.Rounded(40, G.GoldTop, G.GoldBottom, G.GoldEdge, 4f, 0.4f), White, true);
            var pic = Rect(ring, "Pic");
            Stretch(pic, 10, 10, 10, 10);
            accAvatar = Img(pic, G.Shield(), White);
            accAvatar.preserveAspect = true;

            accName = Text(panel, "", 50, White, TextAlignmentOptions.Left, true);
            Anchor(accName.rectTransform, 0.5f, 1f, new Vector2(420, 70), new Vector2(15, -205));
            accName.enableAutoSizing = true;
            accName.fontSizeMin = 30;
            accName.fontSizeMax = 50;
            accId = Text(panel, "", 30, Dim, TextAlignmentOptions.Left, false);
            Anchor(accId.rectTransform, 0.5f, 1f, new Vector2(420, 50), new Vector2(15, -275));

            SmallPill(panel, "EDIT", new Vector2(330, -205), () => { if (!busy) ShowName(true); });
            SmallPill(panel, "COPY ID", new Vector2(330, -280), () =>
            {
                GUIUtility.systemCopyBuffer = PlayerProfileData.PlayerTag;
                Toast("Player ID copied.");
            });

            // status box
            var box = Rect(panel, "Status");
            Anchor(box, 0.5f, 1f, new Vector2(840, 250), new Vector2(0, -480));
            Img(box, G.Rounded(26, new Color(0.02f, 0.035f, 0.11f, 0.9f), new Color(0.05f, 0.08f, 0.21f, 0.9f), new Color(0.45f, 0.58f, 1f, 0.35f), 2f, 0f), White, true);
            var stLbl = Text(box, "ACCOUNT STATUS", 26, Dim, TextAlignmentOptions.Left, false);
            Anchor(stLbl.rectTransform, 0.5f, 1f, new Vector2(780, 40), new Vector2(0, -38));
            accStatus = Text(box, "", 44, OkGreen, TextAlignmentOptions.Left, true);
            Anchor(accStatus.rectTransform, 0.5f, 1f, new Vector2(780, 60), new Vector2(0, -88));
            accDetail = Text(box, "", 28, Dim, TextAlignmentOptions.Left, false, body: true);
            Anchor(accDetail.rectTransform, 0.5f, 1f, new Vector2(780, 70), new Vector2(0, -150));
            accDetail.textWrappingMode = TextWrappingModes.Normal;
            var cl = Rect(box, "CloudIcon");
            Anchor(cl, 0f, 0f, new Vector2(40, 40), new Vector2(50, 36));
            Img(cl, G.IconCloud(), Dim);
            accCloud = Text(box, "", 28, Dim, TextAlignmentOptions.Left, false, body: true);
            Anchor(accCloud.rectTransform, 0f, 0f, new Vector2(720, 44), new Vector2(440, 36));

            // main action
            var main = Rect(panel, "Main");
            Anchor(main, 0.5f, 1f, new Vector2(700, 130), new Vector2(0, -720));
            accMainBg = Img(main, goldPill, White, true);
            accMainLabel = Text(main, "", 48, DarkBrown, TextAlignmentOptions.Center, false);
            Stretch(accMainLabel.rectTransform, 0, 0, 6, 0);
            Clickable(main.gameObject, OnAccountMain, 0.94f);

            accNote = Text(panel, "", 29, ErrorRed, TextAlignmentOptions.Center, false);
            Anchor(accNote.rectTransform, 0.5f, 1f, new Vector2(840, 110), new Vector2(0, -850));
            accNote.textWrappingMode = TextWrappingModes.Normal;

            var del = Rect(panel, "Delete");
            Anchor(del, 0.5f, 0f, new Vector2(840, 80), new Vector2(0, 80));
            accDelete = Text(del, "", 32, ErrorRed, TextAlignmentOptions.Center, false);
            Stretch(accDelete.rectTransform);
            accDelete.textWrappingMode = TextWrappingModes.Normal;
            Clickable(del.gameObject, OnDeleteAccount, 0.96f);
        }

        private void SmallPill(RectTransform parent, string label, Vector2 pos, Action onClick)
        {
            var b = Rect(parent, label);
            Anchor(b, 0.5f, 1f, new Vector2(190, 66), pos);
            Img(b, G.Pill(32, new Color(0.18f, 0.26f, 0.55f), new Color(0.1f, 0.15f, 0.36f), new Color(0.5f, 0.62f, 1f, 0.6f), 2f, 0.3f), White, true);
            var t = Text(b, label, 28, White, TextAlignmentOptions.Center, false, bold: true);
            Stretch(t.rectTransform, 0, 0, 3, 0);
            Clickable(b.gameObject, onClick, 0.93f);
        }

        private void ShowAccount()
        {
            EnsureOnboardingBuilt();
            HideOnboardingPanels();
            gateOpen = false;
            gate.gameObject.SetActive(false);
            accountOpen = true;
            signOutArmed = false;
            deleteArmed = false;
            accNote.text = "";
            RefreshAccount();
            backdrop.DOKill();
            backdrop.color = new Color(1, 1, 1, 0);
            var panel = (RectTransform)account.Find("Panel");
            PopIn(account, panel);
        }

        private void RefreshAccount()
        {
            if (account == null || accName == null) return;
            accName.text = PlayerProfileData.PlayerName;
            accId.text = "Player ID  " + PlayerProfileData.PlayerTag;
            var sprites = AvatarSprites();
            if (sprites != null && sprites.Length > 0)
            {
                var sp = sprites[Mathf.Clamp(PlayerProfileData.AvatarIndex, 0, sprites.Length - 1)];
                if (sp != null) accAvatar.sprite = sp;
            }

            bool linked = KoSAuth.IsLinked;
            if (linked)
            {
                accStatus.text = "LINKED  •  " + KoSAuth.ProviderLabel.ToUpperInvariant();
                accStatus.color = OkGreen;
                accDetail.text = (string.IsNullOrEmpty(KoSAuth.Email) ? "" : KoSAuth.Email + "\n") + "Your kingdom is safe. Sign in on any device to play.";
            }
            else
            {
                accStatus.text = "GUEST";
                accStatus.color = new Color(1f, 0.7f, 0.3f);
                accDetail.text = "Progress lives on this device only. Link Google or Apple to keep it safe, or to load a kingdom you already have.";
            }

            string cloud;
            switch (KoSCloudSave.Status)
            {
                case KoSCloudSave.State.Saving: cloud = "Saving..."; break;
                case KoSCloudSave.State.Pending: cloud = "Saving soon..."; break;
                case KoSCloudSave.State.Loading: cloud = "Loading..."; break;
                case KoSCloudSave.State.Offline: cloud = "Offline: saves when you're back online"; break;
                case KoSCloudSave.State.Error: cloud = "Couldn't save. Retrying..."; break;
                default:
                    cloud = !KoSAuth.SignedIn ? "Not connected to the cloud yet"
                        : KoSCloudSave.HasSynced ? "Cloud save: " + Ago(KoSCloudSave.LastSyncUtc) : "Cloud save on";
                    break;
            }
            accCloud.text = cloud;

            if (linked)
            {
                accMainBg.sprite = bluePill;
                accMainLabel.text = signOutArmed ? "TAP TO CONFIRM" : "SIGN OUT";
                accMainLabel.color = White;
            }
            else
            {
                accMainBg.sprite = goldPill;
                accMainLabel.text = "LINK ACCOUNT";
                accMainLabel.color = DarkBrown;
            }
            accDelete.text = deleteArmed ? "<u>Tap again to delete your account and all progress</u>" : "<u>Delete account</u>";
        }

        private async void OnAccountMain()
        {
            if (busy) return;
            KoSHaptics.Click();
            deleteArmed = false;
            if (!KoSAuth.IsLinked)
            {
                if (!KoSAuth.SignedIn) { ShowGate(closable: true, GateView.Providers); return; }   // offline guest
                ShowLink(true);
                return;
            }
            if (!signOutArmed)
            {
                signOutArmed = true;
                accNote.color = Dim;
                accNote.text = "Your progress is saved to your account. You can sign in again any time.";
                RefreshAccount();
                return;
            }
            SetBusy(true, "Saving and signing out...");
            string err = await KoSAuth.SignOutAndClear();
            if (this == null) return;
            SetBusy(false);
            signOutArmed = false;
            if (err != null) { accNote.color = ErrorRed; accNote.text = err; RefreshAccount(); return; }
            RestartAsNewPlayer();
        }

        private async void OnDeleteAccount()
        {
            if (busy) return;
            KoSHaptics.Tap();
            signOutArmed = false;
            if (!deleteArmed)
            {
                deleteArmed = true;
                accNote.color = ErrorRed;
                accNote.text = "This permanently deletes your kingdom, cards, gems and login. It can't be undone.";
                RefreshAccount();
                return;
            }
            if (!KoSAuth.SignedIn)
            {
                // offline guest: there is nothing in the cloud, just clear this phone
                KoSCloudSave.Suspend();
                KoSAuth.IsGuest = false;
                KoSPrefsIndex.Wipe();
                KoSCloudSave.ForgetDevice();
                RestartAsNewPlayer();
                return;
            }
            SetBusy(true, "Deleting account...");
            string res = await KoSAuth.DeleteAccount();
            if (this == null) return;
            SetBusy(false);
            deleteArmed = false;
            if (res != null && !res.StartsWith("!", StringComparison.Ordinal))
            {
                accNote.color = ErrorRed;
                accNote.text = res;
                RefreshAccount();
                return;
            }
            pendingRestartToast = res != null ? res.Substring(1) : "Account deleted.";
            RestartAsNewPlayer();
        }

        private static string pendingRestartToast;

        /// <summary>After sign out / delete: reload the menu with a clean slate (the start view shows).</summary>
        private void RestartAsNewPlayer()
        {
            gateOpen = accountOpen = nameOpen = linkOpen = false;
            KoSCloudSave.ReloadGame();
        }

        // ───────────────────────────── procedural icons ─────────────────────────────

        private static Sprite AppleIcon()
        {
            if (appleIcon != null) return appleIcon;
            const int S = 96;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float a = 0f;
                    // 3x3 supersampling for smooth edges
                    for (int sy = 0; sy < 3; sy++)
                        for (int sx = 0; sx < 3; sx++)
                        {
                            float fx = (x + (sx + 0.5f) / 3f) / S, fy = (y + (sy + 0.5f) / 3f) / S;
                            if (InApple(fx, fy)) a += 1f / 9f;
                        }
                    px[y * S + x] = new Color32(255, 255, 255, (byte)(a * 255));
                }
            tex.SetPixels32(px);
            tex.Apply();
            appleIcon = Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), 100f);
            return appleIcon;
        }

        private static bool InApple(float x, float y)
        {
            bool In(float cx, float cy, float r) => (x - cx) * (x - cx) + (y - cy) * (y - cy) <= r * r;
            // body: two lobes plus a lower fill, with a dip at the top and a bite on the right
            bool body = In(0.37f, 0.45f, 0.27f) || In(0.6f, 0.45f, 0.27f) || In(0.485f, 0.33f, 0.24f);
            body &= !In(0.485f, 0.82f, 0.09f);
            body &= !In(0.93f, 0.52f, 0.13f);
            body &= y > 0.1f || In(0.485f, 0.33f, 0.24f);
            // leaf: intersection of two circles, tilted
            bool leaf = In(0.47f, 0.88f, 0.14f) && In(0.63f, 0.98f, 0.14f) && y > 0.76f;
            return body || leaf;
        }

        private static Sprite GemIcon()
        {
            if (gemIcon != null) return gemIcon;
            const int S = 96;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[S * S];
            var light = new Color(0.75f, 1f, 1f);
            var mid = new Color(0.2f, 0.85f, 0.95f);
            var dark = new Color(0.05f, 0.45f, 0.75f);
            var edge = new Color(0.02f, 0.15f, 0.3f);
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float fx = (x + 0.5f) / S * 2f - 1f, fy = (y + 0.5f) / S * 2f - 1f;
                    // crown (top band) + pavilion (point at the bottom)
                    bool top = fy >= 0.2f && fy <= 0.62f && Mathf.Abs(fx) <= 0.85f - (fy - 0.2f) * 0.55f;
                    bool bottom = fy < 0.2f && fy >= -0.85f && Mathf.Abs(fx) <= (fy + 0.85f) / 1.05f * 0.85f;
                    float d;
                    Color c;
                    if (top)
                    {
                        d = Mathf.Min(0.62f - fy, fy - 0.2f, (0.85f - (fy - 0.2f) * 0.55f) - Mathf.Abs(fx));
                        c = Mathf.Abs(fx) < 0.3f ? light : mid;
                    }
                    else if (bottom)
                    {
                        d = Mathf.Min(0.2f - fy, (fy + 0.85f) / 1.05f * 0.85f - Mathf.Abs(fx));
                        c = fx < 0 ? mid : dark;
                        if (Mathf.Abs(fx) < 0.12f) c = Color.Lerp(c, light, 0.35f);
                    }
                    else { px[y * S + x] = new Color32(0, 0, 0, 0); continue; }
                    if (d < 0.07f) c = edge;
                    px[y * S + x] = c;
                }
            tex.SetPixels32(px);
            tex.Apply();
            gemIcon = Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), 100f);
            return gemIcon;
        }
    }
}

// bust7

// bust8
