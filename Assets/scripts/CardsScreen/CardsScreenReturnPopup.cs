using System;
using DG.Tweening;
using Siege.Cards;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Siege.CardsScreen
{
    /// <summary>
    /// Post-match "Smart Return" popup, built with the Cards screen's own building blocks
    /// (premium rarity panel, hero card, light burst, capsule progress bar, 3D buttons, outlined font),
    /// so it looks exactly like the card detail popup.
    /// </summary>
    public partial class CardsScreenController
    {
        private RectTransform returnRoot;

        /// <summary>Root of the open return popup (null when closed). Used by KoSAdOffers to raise it above other pages.</summary>
        public RectTransform ReturnPopupRoot => returnRoot;

        /// <summary>
        /// Shows the return popup. Pass a cardId to show that card as the hero (with its level and copies bar),
        /// or leave it empty and pass an icon (chest, league badge, shop) instead.
        /// Returns false when the Cards screen cannot build (no canvas), so the caller can fall back.
        /// </summary>
        public bool ShowReturnPopup(string cardId, Sprite icon, Color accent, string tag, string title, string body,
            string primaryLabel, bool goldPrimary, bool flipReveal, Action onPrimary, Action onClosed)
        {
            if (canvasRect == null) return false;
            ResolveData();
            Canvas.ForceUpdateCanvases();
            float w = canvasRect.rect.width;
            if (pageRoot == null || Mathf.Abs(w - builtWidth) > 1f) Build();
            if (popupLayer == null) return false;
            CloseReturnPopup(true, null);

            CardDefinition def = null;
            PlayerCardEntry entry = null;
            if (!string.IsNullOrEmpty(cardId) && library != null)
            {
                def = library.GetCard(cardId);
                entry = EntryOf(cardId);
            }
            Color rc = def != null ? RarityMain(def.rarity) : accent;
            bool showBar = def != null && IsFound(entry);

            popupLayer.SetAsLastSibling();
            var root = NewRect("ReturnPopup", popupLayer);
            Stretch(root);
            returnRoot = root;
            var dim = root.gameObject.AddComponent<Image>();
            dim.color = new Color(0.01f, 0.02f, 0.08f, 0f);
            dim.raycastTarget = true;
            dim.DOFade(0.86f, 0.25f).SetUpdate(true);
            var dimBtn = root.gameObject.AddComponent<Button>();
            dimBtn.transition = Selectable.Transition.None;
            dimBtn.onClick.AddListener(() => CloseReturnPopup(false, onClosed));

            // ── Geometry: hero (card or icon) overhangs the top of the panel, like the detail popup ──
            float panelW = Mathf.Min(contentW - 48f * u, 820f * u);
            float heroW, heroH, heroVisH;
            if (def != null)
            {
                heroW = cardW * 1.5f;
                heroH = CardHeightFor(heroW);
                heroVisH = heroW * 1.521f;
            }
            else
            {
                heroW = heroH = heroVisH = 330f * u;
            }
            float overhang = heroVisH * 0.45f;
            float contentTop = heroVisH - overhang + 26f * u;
            float panelH = contentTop + (showBar ? 560f : 450f) * u;
            float totalH = panelH + overhang;
            float panelCenterY = 10f * u - totalH / 2f + panelH / 2f;
            float panelTopY = panelCenterY + panelH / 2f;
            Vector2 heroTarget = new Vector2(0f, panelTopY + overhang - heroH / 2f);
            Vector2 heroVisCenter = new Vector2(0f, panelTopY + overhang - heroVisH / 2f);

            // ── Light burst behind the hero ──
            var fx = NewRect("HeroFX", root);
            fx.anchorMin = fx.anchorMax = new Vector2(0.5f, 0.5f);
            fx.anchoredPosition = heroVisCenter;
            fx.sizeDelta = new Vector2(heroW * 2f, heroW * 2f);
            var fxGroup = fx.gameObject.AddComponent<CanvasGroup>();
            fxGroup.blocksRaycasts = false;
            fxGroup.alpha = 0f;
            if (raysSprite != null)
            {
                var rays = NewImage("Rays", fx, raysSprite, new Color(rc.r, rc.g, rc.b, 0.5f), true);
                rays.rectTransform.sizeDelta = new Vector2(heroW * 3f, heroW * 3f);
                rays.rectTransform.DOLocalRotate(new Vector3(0f, 0f, -360f), 18f, RotateMode.FastBeyond360)
                    .SetEase(Ease.Linear).SetLoops(-1).SetUpdate(true);
                var rays2 = NewImage("Rays2", fx, raysSprite, new Color(1f, 1f, 1f, 0.18f), true);
                rays2.rectTransform.sizeDelta = new Vector2(heroW * 2.3f, heroW * 2.3f);
                rays2.rectTransform.DOLocalRotate(new Vector3(0f, 0f, 360f), 26f, RotateMode.FastBeyond360)
                    .SetEase(Ease.Linear).SetLoops(-1).SetUpdate(true);
            }
            if (glowSprite != null)
            {
                var g = NewImage("Glow", fx, glowSprite, new Color(rc.r, rc.g, rc.b, 0.8f), true);
                g.rectTransform.sizeDelta = new Vector2(heroW * 2.1f, heroW * 2.1f);
                g.rectTransform.DOScale(1.1f, 1.2f).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetUpdate(true);
            }
            fxGroup.DOFade(1f, 0.4f).SetDelay(0.15f).SetUpdate(true);

            // ── Panel ──
            var panel = NewRect("Panel", root);
            panel.anchorMin = panel.anchorMax = new Vector2(0.5f, 0.5f);
            panel.sizeDelta = new Vector2(panelW, panelH);
            panel.anchoredPosition = new Vector2(0f, panelCenterY);
            BuildPremiumPanel(panel, rc);
            var panelGroup = panel.gameObject.AddComponent<CanvasGroup>();
            panelGroup.alpha = 0f;
            panel.localScale = new Vector3(0.9f, 0.6f, 1f);
            panelGroup.DOFade(1f, 0.22f).SetDelay(0.12f).SetUpdate(true);
            panel.DOScale(1f, 0.45f).SetDelay(0.12f).SetEase(Ease.OutBack, 1.4f).SetUpdate(true);

            float pw = panelW;

            // Tag pill (e.g. "UPGRADE READY", "NEW CARD")
            if (!string.IsNullOrEmpty(tag))
            {
                var pill = NewRect("Tag", panel);
                float pillW = Mathf.Clamp(tag.Length * 22f + 90f, 240f, 520f) * u;
                PlaceTop(pill, 0f, contentTop, pillW, 52f * u);
                var pBg = NewRounded("Bg", pill, new Color(rc.r * 0.55f, rc.g * 0.55f, rc.b * 0.55f, 1f), 24f);
                Stretch(pBg.rectTransform);
                var pRim = NewRounded("Rim", pill, rc, 24f);
                pRim.fillCenter = false;
                Stretch(pRim.rectTransform);
                var pGloss = NewRounded("Gloss", pill, new Color(1f, 1f, 1f, 0.22f), 22f);
                pGloss.rectTransform.anchorMin = new Vector2(0f, 0.5f);
                pGloss.rectTransform.anchorMax = Vector2.one;
                pGloss.rectTransform.offsetMin = pGloss.rectTransform.offsetMax = Vector2.zero;
                var pText = NewText("Text", pill, tag, 30f * u, Color.white, TextAlignmentOptions.Center);
                Stretch(pText.rectTransform, 12f * u, 0f, 12f * u, 0f);
                pText.enableAutoSizing = true;
                pText.fontSizeMin = 20f * u;
                pText.fontSizeMax = 30f * u;
                pill.localScale = Vector3.zero;
                pill.DOScale(1f, 0.35f).SetDelay(0.25f).SetEase(Ease.OutBack, 2f).SetUpdate(true);
            }

            // Title
            var titleText = NewText("Title", panel, title, 60f * u, TextWhite, TextAlignmentOptions.Top);
            PlaceTop(titleText.rectTransform, 0f, contentTop + 66f * u, pw - 100f * u, 76f * u);
            titleText.enableAutoSizing = true;
            titleText.fontSizeMin = 34f * u;
            titleText.fontSizeMax = 60f * u;

            // Body
            var bodyText = NewText("Body", panel, body, 34f * u, TextDim, TextAlignmentOptions.Top);
            PlaceTop(bodyText.rectTransform, 0f, contentTop + 150f * u, pw - 110f * u, 110f * u);
            bodyText.textWrappingMode = TextWrappingModes.Normal;
            bodyText.fontStyle = FontStyles.Normal;
            bodyText.enableAutoSizing = true;
            bodyText.fontSizeMin = 24f * u;
            bodyText.fontSizeMax = 34f * u;

            // Copies bar (card popups)
            if (showBar) BuildReturnCopiesBar(panel, def, entry, contentTop + 280f * u, pw);

            // Primary 3D button
            var primary = BuildButton3D(panel, "Primary", primaryLabel, goldPrimary ? GoldBtn : GreenBtn,
                new Vector2(430f * u, 132f * u), 56f * u, out _);
            primary.anchorMin = primary.anchorMax = new Vector2(0.5f, 0f);
            primary.pivot = new Vector2(0.5f, 0f);
            primary.anchoredPosition = new Vector2(0f, 44f * u);
            primary.localScale = Vector3.zero;
            primary.DOScale(1f, 0.4f).SetDelay(0.35f).SetEase(Ease.OutBack, 2f).SetUpdate(true)
                .OnComplete(() =>
                {
                    if (primary != null)
                        primary.DOScale(1.05f, 0.7f).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetUpdate(true);
                });
            primary.GetComponent<Button>().onClick.AddListener(() =>
            {
                Sfx(clickSound);
                CloseReturnPopup(false, null);
                onPrimary?.Invoke();
            });

            // Close button on the panel corner
            var close = NewRect("Close", panel);
            close.anchorMin = close.anchorMax = new Vector2(1f, 1f);
            close.sizeDelta = new Vector2(84f, 84f) * u;
            close.anchoredPosition = new Vector2(-14f * u, -14f * u);
            var cImg = closeSprite != null
                ? NewImage("Icon", close, closeSprite, Color.white, true)
                : NewRounded("Icon", close, BadgeRed, 20f);
            Stretch(cImg.rectTransform);
            cImg.raycastTarget = true;
            if (closeSprite == null)
            {
                var xText = NewText("X", close, "X", 46f * u, Color.white, TextAlignmentOptions.Center);
                Stretch(xText.rectTransform);
            }
            var cBtn = close.gameObject.AddComponent<Button>();
            cBtn.transition = Selectable.Transition.None;
            close.gameObject.AddComponent<Siege.Shop.ShopPressFeedback>();
            cBtn.onClick.AddListener(() => CloseReturnPopup(false, onClosed));

            // ── Hero ──
            var heroHolder = NewRect("Hero", root);
            heroHolder.anchorMin = heroHolder.anchorMax = new Vector2(0.5f, 0.5f);
            heroHolder.sizeDelta = new Vector2(heroW, heroH);
            heroHolder.anchoredPosition = heroTarget;
            if (def != null)
            {
                var hero = BuildHeroCard(heroHolder, def, heroW, rc);
                if (hero.levelBand != null) hero.levelBand.gameObject.SetActive(IsFound(entry));
            }
            else
            {
                var ic = NewIcon("Icon", heroHolder, icon, new Vector2(heroW, heroH));
                ic.anchorMin = ic.anchorMax = new Vector2(0.5f, 0.5f);
                ic.anchoredPosition = Vector2.zero;
            }

            if (flipReveal && def != null) PlayFlipReveal(heroHolder, heroW, heroVisH, rc, heroTarget);
            else
            {
                heroHolder.localScale = Vector3.one * 0.4f;
                var seq = DOTween.Sequence().SetUpdate(true).SetTarget(heroHolder);
                seq.Append(heroHolder.DOScale(1.08f, 0.36f).SetEase(Ease.OutQuad));
                seq.Join(heroHolder.DOLocalRotate(new Vector3(0f, 360f, 0f), 0.5f, RotateMode.FastBeyond360).SetEase(Ease.OutCubic));
                seq.Append(heroHolder.DOScale(1f, 0.22f).SetEase(Ease.OutBack, 3f));
                seq.OnComplete(() => StartHeroFloat(heroHolder, heroTarget));
            }

            return true;
        }

        /// <summary>Card back pops in, wobbles, then flips edge-on to reveal the real card with sparkles.</summary>
        private void PlayFlipReveal(RectTransform holder, float heroW, float heroVisH, Color rc, Vector2 heroTarget)
        {
            var back = NewRect("CardBack", holder);
            back.anchorMin = back.anchorMax = new Vector2(0.5f, 1f);
            back.pivot = new Vector2(0.5f, 1f);
            back.sizeDelta = new Vector2(heroW, heroVisH);
            back.anchoredPosition = Vector2.zero;
            var bRim = NewRounded("Rim", back, GoldRim, 22f);
            Stretch(bRim.rectTransform);
            var bBody = NewRounded("Body", back, Color.white, 18f);
            Stretch(bBody.rectTransform, 8f * u, 8f * u, 8f * u, 8f * u);
            AddGradient(bBody, new Color(0.16f, 0.34f, 0.86f), new Color(0.04f, 0.09f, 0.30f));
            if (cardsIconSprite != null)
            {
                var emblem = NewIcon("Emblem", back, cardsIconSprite, new Vector2(heroW * 0.55f, heroW * 0.55f));
                emblem.anchorMin = emblem.anchorMax = new Vector2(0.5f, 0.5f);
                emblem.anchoredPosition = Vector2.zero;
            }
            var q = NewText("Q", back, "?", 120f * u, Color.white, TextAlignmentOptions.Center);
            Stretch(q.rectTransform);
            if (cardsIconSprite != null) q.gameObject.SetActive(false);

            holder.localScale = Vector3.zero;
            var seq = DOTween.Sequence().SetUpdate(true).SetTarget(holder);
            seq.Append(holder.DOScale(1f, 0.35f).SetEase(Ease.OutBack, 2f));
            seq.Append(holder.DOShakeRotation(0.45f, new Vector3(0f, 0f, 9f), 14, 90f, false));
            seq.Append(holder.DOScale(1.12f, 0.12f).SetEase(Ease.OutQuad));
            seq.Append(holder.DOLocalRotate(new Vector3(0f, 90f, 0f), 0.16f).SetEase(Ease.InQuad));
            seq.AppendCallback(() =>
            {
                if (back != null) back.gameObject.SetActive(false);
                holder.localRotation = Quaternion.Euler(0f, -90f, 0f);
                Sfx(upgradeSound != null ? upgradeSound : clickSound);
                SpawnSparkles(holder, 14, new Color(rc.r, rc.g, rc.b));
            });
            seq.Append(holder.DOLocalRotate(Vector3.zero, 0.24f).SetEase(Ease.OutBack, 1.6f));
            seq.Append(holder.DOScale(1f, 0.2f).SetEase(Ease.OutBack, 3f));
            seq.OnComplete(() => StartHeroFloat(holder, heroTarget));
        }

        private void StartHeroFloat(RectTransform holder, Vector2 heroTarget)
        {
            if (holder == null) return;
            holder.localRotation = Quaternion.identity;
            holder.DOAnchorPosY(heroTarget.y + 10f * u, 1.6f).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetUpdate(true);
        }

        /// <summary>Compact version of the detail popup's copies bar: capsule frame, gradient fill, count.</summary>
        private void BuildReturnCopiesBar(RectTransform p, CardDefinition def, PlayerCardEntry entry, float barTop, float pw)
        {
            bool max = def.IsMaxLevel(entry.level);
            int need = max ? 0 : def.CopiesToUpgrade(entry.level);
            bool copiesOk = !max && entry.copiesOwned >= need;
            Color fillA = copiesOk ? new Color(0.62f, 1f, 0.42f) : new Color(0.20f, 0.92f, 0.95f);
            Color fillB = copiesOk ? new Color(0.16f, 0.80f, 0.26f) : new Color(0.22f, 0.46f, 1f);

            float barW = pw - 140f * u;
            float barH = 58f * u;

            var caption = NewText("Caption", p, "Level " + entry.level, 30f * u, TextDim, TextAlignmentOptions.BottomLeft);
            PlaceTop(caption.rectTransform, 0f, barTop, barW, 40f * u);
            string statusStr = max ? "Max level" : copiesOk ? "Ready to upgrade!" : "Collect " + (need - entry.copiesOwned) + " more";
            var status = NewText("Status", p, statusStr, 28f * u,
                max ? BarGold : copiesOk ? new Color(0.62f, 1f, 0.5f) : new Color(0.66f, 0.76f, 0.98f, 0.9f), TextAlignmentOptions.BottomRight);
            PlaceTop(status.rectTransform, 0f, barTop, barW, 40f * u);
            if (copiesOk) status.rectTransform.DOScale(1.06f, 0.6f).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetUpdate(true);

            var barRow = NewRect("Copies", p);
            PlaceTop(barRow, 0f, barTop + 48f * u, barW, barH);

            if (copiesOk && glowSprite != null)
            {
                var halo = NewImage("Halo", barRow, glowSprite, new Color(fillB.r, fillB.g, fillB.b, 0.35f), false);
                Stretch(halo.rectTransform, -60f * u, -45f * u, -60f * u, -45f * u);
                halo.DOFade(0.85f, 0.75f).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetUpdate(true);
            }
            var frame = NewCapsule("Frame", barRow, new Color(0.01f, 0.02f, 0.09f, 1f), barH + 10f * u);
            Stretch(frame.rectTransform, -5f * u, -5f * u, -5f * u, -5f * u);
            var track = NewCapsule("Track", barRow, Color.white, barH);
            Stretch(track.rectTransform);
            AddGradient(track, new Color(0.02f, 0.05f, 0.16f), new Color(0.07f, 0.15f, 0.36f));

            var fillArea = NewRect("FillArea", barRow);
            Stretch(fillArea, 5f * u, 5f * u, 5f * u, 5f * u);
            float innerW = barW - 10f * u;
            float innerH = barH - 10f * u;
            var fill = NewCapsule("Fill", fillArea, Color.white, innerH);
            AddGradient(fill, fillA, fillB, true);
            var frt = fill.rectTransform;
            frt.anchorMin = new Vector2(0f, 0f);
            frt.anchorMax = new Vector2(0f, 1f);
            frt.pivot = new Vector2(0f, 0.5f);
            frt.anchoredPosition = Vector2.zero;
            var gloss = NewCapsule("Gloss", frt, Color.white, innerH * 0.45f);
            gloss.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            gloss.rectTransform.anchorMax = Vector2.one;
            gloss.rectTransform.offsetMin = new Vector2(innerH * 0.3f, 0f);
            gloss.rectTransform.offsetMax = new Vector2(-innerH * 0.3f, -4f * u);
            AddGradient(gloss, new Color(1f, 1f, 1f, 0.6f), new Color(1f, 1f, 1f, 0.06f));

            float target = max ? 1f : need > 0 ? Mathf.Clamp01(entry.copiesOwned / (float)need) : 1f;
            float targetW = target <= 0f ? 0f : Mathf.Max(innerH, innerW * target);
            if (targetW <= 0f) frt.gameObject.SetActive(false);
            else
            {
                frt.sizeDelta = new Vector2(innerH, 0f);
                DOTween.To(() => frt.sizeDelta.x, x => frt.sizeDelta = new Vector2(x, 0f), targetW, 0.8f)
                    .SetDelay(0.45f).SetEase(Ease.OutCubic).SetTarget(frt).SetUpdate(true);
                AddBarSweep(frt);
            }

            var ct = NewText("Count", barRow, max ? "MAX" : entry.copiesOwned + " / " + need, 36f * u, Color.white, TextAlignmentOptions.Center);
            Stretch(ct.rectTransform, 0f, 2f * u, 0f, 0f);
            if (copiesOk) ct.rectTransform.DOPunchScale(Vector3.one * 0.25f, 0.45f, 6, 0.6f).SetDelay(1.2f).SetUpdate(true);
        }

        public void CloseReturnPopup(bool instant, Action after)
        {
            if (returnRoot == null) { after?.Invoke(); return; }
            var root = returnRoot;
            returnRoot = null;
            if (instant)
            {
                KillTree(root);
                Destroy(root.gameObject);
                after?.Invoke();
                return;
            }
            foreach (var b in root.GetComponentsInChildren<Button>()) b.interactable = false;
            var panel = root.Find("Panel") as RectTransform;
            if (panel != null)
            {
                panel.DOKill();
                panel.DOScale(0.7f, 0.18f).SetEase(Ease.InBack).SetUpdate(true);
                var cg = panel.GetComponent<CanvasGroup>();
                if (cg != null) { cg.DOKill(); cg.DOFade(0f, 0.16f).SetUpdate(true); }
            }
            var hero = root.Find("Hero") as RectTransform;
            if (hero != null) { DOTween.Kill(hero); hero.DOKill(); hero.DOScale(0f, 0.2f).SetEase(Ease.InBack).SetUpdate(true); }
            var fx = root.Find("HeroFX");
            if (fx != null) { var cg = fx.GetComponent<CanvasGroup>(); if (cg != null) { cg.DOKill(); cg.DOFade(0f, 0.15f).SetUpdate(true); } }
            var dim = root.GetComponent<Image>();
            if (dim != null) { dim.DOKill(); dim.DOFade(0f, 0.22f).SetUpdate(true); }
            DOVirtual.DelayedCall(0.24f, () =>
            {
                if (root != null) { KillTree(root); Destroy(root.gameObject); }
                after?.Invoke();
            }, true);
        }

        /// <summary>Opens the Collection and pops that card's detail popup (with its Upgrade button).</summary>
        public void OpenCardDetail(string cardId)
        {
            Open(Tab.Collection);
            DOVirtual.DelayedCall(0.45f, () =>
            {
                foreach (var v in collectionViews)
                {
                    if (v != null && v.Def != null && v.Def.cardId == cardId && v.gameObject.activeInHierarchy)
                    {
                        ShowDetail(v);
                        return;
                    }
                }
            }, true);
        }

        /// <summary>Opens the Decks tab with that card ready to be placed into a slot.</summary>
        public void OpenAndPlaceCard(string cardId)
        {
            Open(Tab.Decks);
            var def = library != null ? library.GetCard(cardId) : null;
            if (def == null || InDeck(cardId)) return;
            DOVirtual.DelayedCall(0.4f, () => StartPlaceMode(def), true);
        }
    }
}
