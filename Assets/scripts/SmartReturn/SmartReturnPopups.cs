using System;
using DG.Tweening;
using Siege.Cards;
using Siege.League;
using Siege.Profile;
using Siege.Tutorial;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Siege.SmartReturn
{
    public enum ReturnPopupType { None, CardUpgrade, NewCard, ChestReady, LeagueReward, Nudge }

    /// <summary>
    /// Decides which single popup (if any) to show when the player returns to the MainMenu.
    /// All state lives in PlayerPrefs so the rules survive restarts.
    /// </summary>
    public static class SmartReturnRules
    {
        const string KEY_MATCH_ENDED = "SR_MatchJustEnded";
        const string KEY_MATCH_COUNT = "SR_MatchCount";
        const string KEY_LAST_TYPE = "SR_LastType";
        const string KEY_SEEN_CARDS = "SR_SeenCards";
        const string KEY_LAST_LEAGUE = "SR_LastLeague";
        const string KEY_CHEST_READY = "SR_ChestReady";
        const string KEY_COOLDOWN_PREFIX = "SR_Cooldown_";

        // Minimum number of matches between two showings of the same type.
        static int CooldownMatches(ReturnPopupType t) => t switch
        {
            ReturnPopupType.CardUpgrade => 1,
            ReturnPopupType.NewCard => 1,
            ReturnPopupType.ChestReady => 2,
            ReturnPopupType.LeagueReward => 3,
            ReturnPopupType.Nudge => 3,
            _ => 0
        };

        /// <summary>Call from GameManager when a match finishes, before the scene returns to the menu.</summary>
        public static void MarkMatchFinished()
        {
            PlayerPrefs.SetInt(KEY_MATCH_ENDED, 1);
            PlayerPrefs.SetInt(KEY_MATCH_COUNT, PlayerPrefs.GetInt(KEY_MATCH_COUNT, 0) + 1);
            PlayerPrefs.Save();
        }

        /// <summary>Call from the chest system when a chest finishes its timer.</summary>
        public static void SetChestReady(bool ready)
        {
            int value = ready ? 1 : 0;
            if (PlayerPrefs.GetInt(KEY_CHEST_READY, 0) == value) return; // only write on change
            PlayerPrefs.SetInt(KEY_CHEST_READY, value);
            PlayerPrefs.Save();
        }

        /// <summary>Returns the one popup to show on menu entry, or None. Consumes the match-ended flag.</summary>
        public static ReturnPopupType Evaluate()
        {
            bool justReturned = PlayerPrefs.GetInt(KEY_MATCH_ENDED, 0) == 1;
            PlayerPrefs.SetInt(KEY_MATCH_ENDED, 0);
            if (!justReturned) return ReturnPopupType.None;

            // Never during the first-time tutorial.
            if (KoSTutorial.IsRunning || !KoSTutorial.IsComplete) return ReturnPopupType.None;

            int matchCount = PlayerPrefs.GetInt(KEY_MATCH_COUNT, 0);
            int lastType = PlayerPrefs.GetInt(KEY_LAST_TYPE, 0);

            foreach (ReturnPopupType t in new[] {
                ReturnPopupType.CardUpgrade, ReturnPopupType.NewCard, ReturnPopupType.ChestReady,
                ReturnPopupType.LeagueReward, ReturnPopupType.Nudge })
            {
                if (lastType == (int)t) continue;                       // never the same type twice in a row
                if (IsOnCooldown(t, matchCount)) continue;
                if (t == ReturnPopupType.Nudge && matchCount % 3 != 0) continue;   // nudges at most every 3rd match
                if (!HasTrigger(t)) continue;

                PlayerPrefs.SetInt(KEY_LAST_TYPE, (int)t);
                PlayerPrefs.SetInt(KEY_COOLDOWN_PREFIX + (int)t, matchCount);
                PlayerPrefs.Save();
                return t;
            }

            PlayerPrefs.SetInt(KEY_LAST_TYPE, 0);
            PlayerPrefs.Save();
            return ReturnPopupType.None;
        }

        static bool IsOnCooldown(ReturnPopupType t, int matchCount)
        {
            if (!PlayerPrefs.HasKey(KEY_COOLDOWN_PREFIX + (int)t)) return false;
            int last = PlayerPrefs.GetInt(KEY_COOLDOWN_PREFIX + (int)t, 0);
            return matchCount - last < CooldownMatches(t);
        }

        static bool HasTrigger(ReturnPopupType t)
        {
            switch (t)
            {
                case ReturnPopupType.CardUpgrade:
                    return CardInventoryManager.Instance != null && CardInventoryManager.Instance.GetUpgradeableCardsCount() > 0;

                case ReturnPopupType.NewCard:
                    return FindNewCardId() != null;

                case ReturnPopupType.ChestReady:
                    return PlayerPrefs.GetInt(KEY_CHEST_READY, 0) == 1;

                case ReturnPopupType.LeagueReward:
                    int league = LeagueSystem.Get(PlayerProfileData.Trophies).leagueIndex;
                    int lastLeague = PlayerPrefs.GetInt(KEY_LAST_LEAGUE, league);
                    if (league > lastLeague)
                    {
                        PlayerPrefs.SetInt(KEY_LAST_LEAGUE, league);
                        PlayerPrefs.Save();
                        return true;
                    }
                    return false;

                case ReturnPopupType.Nudge:
                    return true;
            }
            return false;
        }

        /// <summary>First owned card the player has not been shown yet. Initialises the seen list on first run so old saves do not spam.</summary>
        public static string FindNewCardId()
        {
            var inv = CardInventoryManager.Instance;
            if (inv == null) return null;
            inv.EnsureLoaded();

            string raw = PlayerPrefs.GetString(KEY_SEEN_CARDS, null);
            bool firstRun = raw == null;
            var seen = new System.Collections.Generic.HashSet<string>((raw ?? "").Split('|'));

            string found = null;
            foreach (var e in inv.GetAllOwnedEntries())
            {
                if (e == null || string.IsNullOrEmpty(e.cardId)) continue;
                if (seen.Contains(e.cardId)) continue;
                if (firstRun) { seen.Add(e.cardId); continue; }
                found = e.cardId;
                break;
            }

            if (firstRun || found == null)
            {
                PlayerPrefs.SetString(KEY_SEEN_CARDS, string.Join("|", seen));
                PlayerPrefs.Save();
            }
            return found;
        }

        public static void MarkCardSeen(string cardId)
        {
            if (string.IsNullOrEmpty(cardId)) return;
            string raw = PlayerPrefs.GetString(KEY_SEEN_CARDS, "");
            PlayerPrefs.SetString(KEY_SEEN_CARDS, raw + "|" + cardId);
            PlayerPrefs.Save();
        }
    }

    /// <summary>
    /// Runtime popup UI. Builds its own overlay, animates with DOTween, and reports
    /// which screen the button wants via OnAction so the menu can route the player.
    /// </summary>
    public class SmartReturnPopupView : MonoBehaviour
    {
        public static event Action<ReturnPopupType, string> OnAction; // (type, targetScreen)

        public enum Target { Cards, Shop, Chests, KingdomRoad, Deck }

        RectTransform panel;
        TextMeshProUGUI titleText;
        CanvasGroup group;
        Button primary;
        ReturnPopupType current;
        Target target;

        public static SmartReturnPopupView Show(ReturnPopupType type, string title, string body, string button, Target target)
        {
            var go = new GameObject("SmartReturnPopup", typeof(RectTransform));
            var view = go.AddComponent<SmartReturnPopupView>();
            view.Build(type, title, body, button, target);
            view.Enter();
            return view;
        }

        void Build(ReturnPopupType type, string title, string body, string button, Target tgt)
        {
            current = type;
            target = tgt;

            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 500;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080, 1920);
            scaler.matchWidthOrHeight = 0.5f;
            gameObject.AddComponent<GraphicRaycaster>();
            group = gameObject.AddComponent<CanvasGroup>();

            // Full-screen dimmer; tapping outside the card dismisses.
            var dimmer = NewImage("Dimmer", transform, new Color(0f, 0f, 0.05f, 0.7f));
            Stretch(dimmer.rectTransform);
            var dimBtn = dimmer.gameObject.AddComponent<Button>();
            dimBtn.transition = Selectable.Transition.None;
            dimBtn.onClick.AddListener(Dismiss);

            // Art comes from the SmartReturnArt bank (UIPACK sprites), with a solid fallback.
            var art = LoadArt();

            // Panel: UIPACK league panel, or a deep navy card with a gold rim.
            panel = NewImage("Card", transform, new Color(0.05f, 0.09f, 0.24f, 0.97f)).rectTransform;
            panel.anchorMin = panel.anchorMax = new Vector2(0.5f, 0.5f);
            panel.sizeDelta = new Vector2(920, 840);
            if (art != null && art.panel != null)
            {
                var pImg = panel.GetComponent<Image>();
                pImg.sprite = art.panel;
                pImg.type = Image.Type.Sliced;
                pImg.color = Color.white;
            }
            else
            {
                var outline = panel.gameObject.AddComponent<Outline>();
                outline.effectColor = new Color(0.95f, 0.75f, 0.19f, 1f);
                outline.effectDistance = new Vector2(6, -6);
            }
            // Swallow taps on the card so they do not dismiss.
            panel.gameObject.AddComponent<Button>().transition = Selectable.Transition.None;

            // Type icon at the top of the card.
            var icon = art != null ? art.IconFor(type) : null;
            if (icon != null)
            {
                var iconImg = NewImage("Icon", panel, Color.white);
                iconImg.sprite = icon;
                iconImg.preserveAspect = true;
                var ir = iconImg.rectTransform;
                ir.anchorMin = ir.anchorMax = new Vector2(0.5f, 0.5f);
                ir.anchoredPosition = new Vector2(0, 300);
                ir.sizeDelta = new Vector2(130, 130);
            }

            // Title on a gold ribbon badge.
            var titleRt = NewImage("TitleBadge", panel, new Color(0.95f, 0.75f, 0.19f, 1f)).rectTransform;
            var badgeImg = titleRt.GetComponent<Image>();
            if (art != null && art.titleBadge != null) { badgeImg.sprite = art.titleBadge; badgeImg.type = Image.Type.Sliced; }
            titleRt.anchorMin = titleRt.anchorMax = new Vector2(0.5f, 0.5f);
            titleRt.anchoredPosition = new Vector2(0, 170);
            titleRt.sizeDelta = new Vector2(720, 120);
            titleText = Text(panel, "Title", title, 58, new Vector2(0, 170), new Vector2(660, 100), new Color(1f, 0.95f, 0.7f));

            Text(panel, "Body", body, 38, new Vector2(0, 20), new Vector2(780, 200), Color.white);

            primary = MakeButton(panel, button, new Vector2(0, -270), new Vector2(560, 130), art != null ? art.button : null);
            primary.onClick.AddListener(() =>
            {
                ButtonPunch(primary.transform);
                OnAction?.Invoke(current, target.ToString());
                Dismiss();
            });
        }

        void Enter()
        {
            group.alpha = 0f;
            panel.localScale = Vector3.one * 0.6f;
            group.DOFade(1f, 0.25f).SetUpdate(true);
            panel.DOScale(1f, 0.5f).SetEase(Ease.OutBack).SetUpdate(true);
            primary.transform.DOScale(1.04f, 0.9f).SetLoops(-1, LoopType.Yoyo).SetEase(Ease.InOutSine).SetUpdate(true);

            // New card: the card flips edge-on, then the title reveals with a pop.
            if (current == ReturnPopupType.NewCard && titleText != null)
            {
                var t = titleText.rectTransform;
                t.localScale = new Vector3(0f, 1f, 1f);
                DOTween.Sequence().SetUpdate(true)
                    .AppendInterval(0.35f)
                    .Append(t.DOScaleX(1f, 0.35f).SetEase(Ease.OutBack))
                    .Join(titleText.DOFade(1f, 0.2f).From(0f));
            }
            if (KoSAudio.HasLibrary("reward_pop")) KoSAudio.Play2D("reward_pop", 0.8f);
        }

        public void Dismiss()
        {
            if (group == null) return;
            DOTween.Kill(group);
            DOTween.Kill(panel);
            group.DOFade(0f, 0.2f).SetUpdate(true);
            panel.DOScale(0.85f, 0.2f).SetUpdate(true).OnComplete(() => Destroy(gameObject));
        }

        static void ButtonPunch(Transform t)
        {
            t.DOKill();
            t.localScale = Vector3.one;
            t.DOPunchScale(Vector3.one * -0.12f, 0.3f, 6, 0.6f).SetUpdate(true);
        }

        static Image NewImage(string name, Transform parent, Color c)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.color = c;
            return img;
        }

        static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }

        static TextMeshProUGUI Text(RectTransform parent, string name, string value, float size, Vector2 pos, Vector2 box, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = box;
            var tmp = go.GetComponent<TextMeshProUGUI>();
            tmp.text = value;
            tmp.fontSize = size;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = color;
            tmp.enableWordWrapping = true;
            return tmp;
        }

        /// <summary>
        /// Art comes from the SmartReturnArt asset in Resources, which holds direct references
        /// to the UIPACK sprites, so builds get the art too. Created by Kings of Siege > Smart Return > Build Art Bank.
        /// </summary>
        static SmartReturnArt LoadArt()
        {
            return Resources.Load<SmartReturnArt>("SmartReturn/SmartReturnArt");
        }

        static Button MakeButton(RectTransform parent, string label, Vector2 pos, Vector2 size, Sprite face)
        {
            // Chunky 3D button: UIPACK battle button when available, else a green slab with a bright face.
            if (face == null)
            {
                var slab = NewImage("PrimarySlab", parent, new Color(0.13f, 0.45f, 0.22f, 1f));
                var slabRt = slab.rectTransform;
                slabRt.anchorMin = slabRt.anchorMax = new Vector2(0.5f, 0.5f);
                slabRt.anchoredPosition = pos + new Vector2(0, -10);
                slabRt.sizeDelta = size;
            }

            var img = NewImage("Primary", parent, face != null ? Color.white : new Color(0.24f, 0.86f, 0.44f, 1f));
            if (face != null) { img.sprite = face; img.type = Image.Type.Sliced; }
            var rt = img.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var btn = img.gameObject.AddComponent<Button>();
            btn.transition = Selectable.Transition.None;
            Text(rt, "Label", label, 48, Vector2.zero, size, Color.white);
            return btn;
        }

    }
}

