using System.Collections.Generic;
using DG.Tweening;
using Siege.Cards;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Siege.CardsScreen
{
    /// <summary>
    /// Text the Cards screen shows about a card: what the unit is, its special powers
    /// (from UnitPowers), or what a power card does on the battlefield.
    /// </summary>
    public static class CardInfoCatalog
    {
        public struct Entry
        {
            public string title;
            public string text;
            public Color color;
            public string stats;   // optional small line under the text (power cards)
        }

        public class Info
        {
            public string role;
            public string sectionTitle;
            public readonly List<Entry> entries = new List<Entry>();
        }

        // Same mapping BattleDeckLoader uses to spawn the unit.
        private static readonly Dictionary<string, string> UnitPrefab = new Dictionary<string, string>
        {
            { "swordsman", "TT_Swordman" },          { "heavy_knight", "TT_HeavySwordman" },
            { "greatsword_knight", "TT_Paladin" },   { "spearman", "TT_Spearman" },
            { "halberdier", "TT_Halberdier" },       { "axeman", "TT_Commander" },
            { "mace_warrior", "TT_HighPriest" },     { "hammer_warrior", "TT_Knight" },
            { "archer", "TT_Archer" },               { "crossbowman", "TT_Crossbowman" },
            { "rogue", "TT_Scout" },                 { "worker", "TT_Settler" },
            { "king", "TT_King" },                   { "wizard", "TT_Mage" },
            { "cleric", "TT_Priest" },               { "sword_cavalry", "TT_Light_Cavalry" },
            { "axe_cavalry", "TT_Heavy_Cavalry" },   { "lancer", "TT_Mounted_Knight" },
            { "horse_archer", "TT_Mounted_Scout" },  { "mounted_king", "TT_Mounted_King" },
            { "mounted_wizard", "TT_Mounted_Mage" }, { "mounted_cleric", "TT_Mounted_Priest" },
            { "battering_ram", "ram" },              { "ballista", "ballista" },
            { "catapult", "catapult" },              { "supply_wagon", "TroopWagon_Adjustable" }
        };

        private static readonly HashSet<string> Machines = new HashSet<string> { "battering_ram", "ballista", "catapult" };

        private static readonly Dictionary<string, string> UnitRole = new Dictionary<string, string>
        {
            { "swordsman", "Reliable foot soldier with sword and shield." },
            { "heavy_knight", "Armoured swordsman built to hold the line." },
            { "greatsword_knight", "Holy knight who makes nearby allies stronger." },
            { "spearman", "Spear fighter. The natural answer to cavalry." },
            { "halberdier", "Long polearm fighter, great against cavalry and crowds." },
            { "axeman", "Battle commander who leads and inspires the army." },
            { "mace_warrior", "Battle priest who keeps the army alive." },
            { "hammer_warrior", "Heavy hitter in thick armour." },
            { "archer", "Shoots from behind your lines." },
            { "crossbowman", "Ranged fighter with powerful bolts." },
            { "rogue", "Quick skirmisher who cuts through groups." },
            { "worker", "A humble worker. Cheap and simple." },
            { "king", "The king himself, rallying his army." },
            { "wizard", "Spellcaster who zaps enemies from far away." },
            { "cleric", "Healer who restores nearby allies." },
            { "sword_cavalry", "Fast rider who crashes into enemy lines." },
            { "axe_cavalry", "Heavy rider who tramples through crowds." },
            { "lancer", "Armoured lance knight on horseback." },
            { "horse_archer", "Swift mounted skirmisher." },
            { "mounted_king", "The king on horseback, leading the charge." },
            { "mounted_wizard", "Mounted spellcaster who freezes enemies." },
            { "mounted_cleric", "Mounted healer who rides with the army." },
            { "battering_ram", "Siege machine built to smash towers." },
            { "ballista", "Siege machine that fires giant bolts from range." },
            { "catapult", "Siege machine that hurls boulders from far away." },
            { "supply_wagon", "Sturdy wagon that rolls toward the enemy." }
        };

        public static Info Get(CardDefinition def)
        {
            if (def == null) return null;
            return def.cardType == CardType.Army ? ForUnit(def) : ForPower(def);
        }

        // ───────────────────────────── Units ─────────────────────────────

        private static Info ForUnit(CardDefinition def)
        {
            string id = def.cardId ?? "";
            var info = new Info();
            info.role = UnitRole.TryGetValue(id, out var r) ? r : null;

            string prefab = UnitPrefab.TryGetValue(id, out var p) ? p : def.displayName;
            bool machine = Machines.Contains(id);
            var powers = ResolvePowers(prefab, machine);
            info.sectionTitle = powers.Count > 1 ? "SPECIAL POWERS" : "SPECIAL POWER";

            bool isMage = Key(prefab).Contains("mage") && !Key(prefab).Contains("mounted");
            foreach (var pw in powers)
                info.entries.Add(new Entry { title = PowerName(pw), text = PowerText(pw, isMage), color = PowerColor(pw) });

            if (powers.Count == 0)
                info.entries.Add(new Entry
                {
                    title = "No special power",
                    text = "Fights with a plain basic attack. Cheap and handy to fill out the army.",
                    color = new Color(0.7f, 0.76f, 0.88f)
                });
            return info;
        }

        private static string Key(string s)
        {
            return (s ?? "").ToLowerInvariant().Replace("(clone)", "").Replace("_", "").Replace(" ", "").Replace("-", "");
        }

        /// <summary>Mirror of UnitPowers.ResolveFromName, working from the prefab name. Keep in sync.</summary>
        public static List<UnitPowerType> ResolvePowers(string prefabName, bool isMachine)
        {
            var list = new List<UnitPowerType>(3);
            if (isMachine) { list.Add(UnitPowerType.SiegeCrew); return list; }

            string k = Key(prefabName);
            if      (k.Contains("mountedknight"))  { list.Add(UnitPowerType.Charge); list.Add(UnitPowerType.Overrun); }
            else if (k.Contains("heavycavalry"))   { list.Add(UnitPowerType.Charge); list.Add(UnitPowerType.Overrun); }
            else if (k.Contains("lightcavalry"))   { list.Add(UnitPowerType.Charge); }
            else if (k.Contains("mountedpaladin")) { list.Add(UnitPowerType.Blessing); }
            else if (k.Contains("mountedpriest"))  { list.Add(UnitPowerType.HealAura); }
            else if (k.Contains("mountedmage"))    { list.Add(UnitPowerType.FrostTouch); }
            else if (k.Contains("mountedking"))    { list.Add(UnitPowerType.BattleCry); }
            else if (k.Contains("highpriest"))     { list.Add(UnitPowerType.HealAura); }
            else if (k.Contains("priest"))         { list.Add(UnitPowerType.HealAura); }
            else if (k.Contains("paladin"))        { list.Add(UnitPowerType.Blessing); }
            else if (k.Contains("commander"))      { list.Add(UnitPowerType.BattleCry); list.Add(UnitPowerType.Rally); list.Add(UnitPowerType.ChainLightning); }
            else if (k.Contains("mage") || k.Contains("wizard")) { list.Add(UnitPowerType.FrostTouch); list.Add(UnitPowerType.ChainLightning); }
            else if (k.Contains("king"))           { list.Add(UnitPowerType.BattleCry); }
            else if (k.Contains("halberd"))        { list.Add(UnitPowerType.Brace); list.Add(UnitPowerType.Sweep); }
            else if (k.Contains("spear"))          { list.Add(UnitPowerType.Brace); }
            else if (k.Contains("heavyinfantry") || k.Contains("knight")) { list.Add(UnitPowerType.ShieldWall); }
            else if (k.Contains("heavyswordman") || k.Contains("heavyswordsman")) { list.Add(UnitPowerType.ShieldWall); }
            else if (k.Contains("swordman") || k.Contains("swordsman")) { list.Add(UnitPowerType.Sweep); }
            else if (k.Contains("crossbow"))       { list.Add(UnitPowerType.Volley); }
            else if (k.Contains("archer"))         { list.Add(UnitPowerType.Volley); }
            else if (k.Contains("scout"))          { list.Add(UnitPowerType.Sweep); }
            else if (k.Contains("lightinfantry"))  { list.Add(UnitPowerType.Rally); }
            return list;
        }

        public static string PowerName(UnitPowerType t)
        {
            switch (t)
            {
                case UnitPowerType.Charge:         return "Charge";
                case UnitPowerType.Brace:          return "Brace";
                case UnitPowerType.ShieldWall:     return "Shield Wall";
                case UnitPowerType.Volley:         return "Piercing Volley";
                case UnitPowerType.Sweep:          return "Sweep";
                case UnitPowerType.HealAura:       return "Healing Aura";
                case UnitPowerType.Blessing:       return "Blessing";
                case UnitPowerType.FrostTouch:     return "Frost Touch";
                case UnitPowerType.ChainLightning: return "Chain Lightning";
                case UnitPowerType.BattleCry:      return "Battle Cry";
                case UnitPowerType.Rally:          return "Rally";
                case UnitPowerType.Overrun:        return "Overrun";
                case UnitPowerType.SiegeCrew:      return "Siege Crew";
                default:                           return t.ToString();
            }
        }

        // Numbers are the UnitPowers.cs defaults. Update here if you retune them.
        public static string PowerText(UnitPowerType t, bool mageZap)
        {
            switch (t)
            {
                case UnitPowerType.Charge:
                    return "Runs 50% faster while the charge is ready. The first hit deals 2.5x damage. Ready again after 2.5s without attacking.";
                case UnitPowerType.Brace:
                    return "Deals 60% more damage to cavalry and takes 40% less damage from them.";
                case UnitPowerType.ShieldWall:
                    return "When hit, raises shields for 4s: 50% less melee damage and 65% less arrow damage, but moves slower. Every 12s.";
                case UnitPowerType.Volley:
                    return "Every 3rd shot pierces through a line of enemies, dealing 80% damage to each.";
                case UnitPowerType.Sweep:
                    return "Every hit also cleaves one enemy beside the target for 70% damage.";
                case UnitPowerType.HealAura:
                    return "Heals nearby friendly units for 8 health every second.";
                case UnitPowerType.Blessing:
                    return "Every 9s, blesses nearby friends: +40% damage for 4s.";
                case UnitPowerType.FrostTouch:
                    return "Hits freeze the target, slowing it down for 2s.";
                case UnitPowerType.ChainLightning:
                    return mageZap
                        ? "Zaps enemies from long range. Every 2nd hit, lightning jumps to 3 more enemies nearby (70% damage)."
                        : "Every 2nd hit, lightning jumps to 3 more enemies nearby (70% damage).";
                case UnitPowerType.BattleCry:
                    return "Every 12s, a war cry gives nearby friends +40% damage and +25% speed for 5s.";
                case UnitPowerType.Rally:
                    return "Nearby friends move 35% faster.";
                case UnitPowerType.Overrun:
                    return "Barges through small units, knocking them aside and dealing 50% damage.";
                case UnitPowerType.SiegeCrew:
                    return "With a friendly unit beside it, hits 25% harder and slowly repairs itself.";
                default:
                    return "";
            }
        }

        public static Color PowerColor(UnitPowerType t)
        {
            switch (t)
            {
                case UnitPowerType.Charge:         return UnitPowers.ChargeColor;
                case UnitPowerType.Brace:          return new Color(0.85f, 0.9f, 1f);
                case UnitPowerType.ShieldWall:     return new Color(0.45f, 0.72f, 1f);
                case UnitPowerType.Volley:         return new Color(0.75f, 1f, 0.55f);
                case UnitPowerType.Sweep:          return new Color(1f, 0.7f, 0.5f);
                case UnitPowerType.HealAura:       return UnitPowers.HealColor;
                case UnitPowerType.Blessing:       return UnitPowers.BlessColor;
                case UnitPowerType.FrostTouch:     return UnitPowers.FrostColor;
                case UnitPowerType.ChainLightning: return UnitPowers.LightningColor;
                case UnitPowerType.BattleCry:      return UnitPowers.CryColor;
                case UnitPowerType.Rally:          return UnitPowers.RallyColor;
                case UnitPowerType.Overrun:        return new Color(1f, 0.6f, 0.35f);
                case UnitPowerType.SiegeCrew:      return UnitPowers.CrewColor;
                default:                           return Color.white;
            }
        }

        // ───────────────────────────── Power cards ─────────────────────────────

        // Numbers are the PowerupManager default presets.
        private static Info ForPower(CardDefinition def)
        {
            var info = new Info { sectionTitle = "BATTLE EFFECT" };
            string id = def.cardId ?? "";
            string text, stats;
            Color c;
            switch (id)
            {
                case "arrow_shower":
                    text = "Rains 35 arrows over a wide area, hitting every enemy under it.";
                    stats = "24 damage per arrow  |  Wide area"; c = new Color(0f, 0.88f, 1f); break;
                case "fire_arrows":
                    text = "A storm of 40 burning arrows that hit hard and keep enemies burning.";
                    stats = "35 damage per arrow  |  Burn over time"; c = new Color(1f, 0.5f, 0.15f); break;
                case "big_fireball":
                    text = "A giant fireball smashes down, blasting and knocking back everything it hits.";
                    stats = "180 damage  |  Knockback"; c = new Color(1f, 0.35f, 0.1f); break;
                case "archer_tower":
                    text = "Builds a watchtower with an archer that shoots at incoming enemies. Enemies can destroy it.";
                    stats = "32 damage per shot  |  Lasts 30s"; c = new Color(0.9f, 0.75f, 0.45f); break;
                case "reinforcement_cart":
                    text = "A horse wagon races to the spot, drops 4 soldiers to fight for you, then rides away.";
                    stats = "4 soldiers"; c = new Color(1f, 0.85f, 0.4f); break;
                case "wood_rolling":
                    text = "Rolls a spiked log forward, crushing and knocking back every enemy in its path.";
                    stats = "95 damage  |  Knockback"; c = new Color(0.85f, 0.6f, 0.35f); break;
                case "steel_trap":
                    text = "Hides a spike trap that snaps up when enemies step on it, badly hurting and slowing them.";
                    stats = "Hidden  |  Slows enemies"; c = new Color(0.8f, 0.85f, 0.9f); break;
                case "stone_shower":
                    text = "Catapult boulders crash down, crushing enemies and stunning the survivors.";
                    stats = "Huge damage  |  Stun"; c = new Color(0.8f, 0.75f, 0.65f); break;
                case "fence":
                    text = "Builds 2 spiked fence sections that block the enemy's path and hurt anyone who touches them.";
                    stats = "Lasts 25s  |  12 contact damage"; c = new Color(0f, 0.95f, 0.6f); break;
                case "shield_dome":
                    text = "A magic dome that protects your units inside and heals them.";
                    stats = "Heals 12 per second  |  Lasts 12s"; c = new Color(0.45f, 0.7f, 1f); break;
                default:
                    text = "A battlefield power. Drag it onto the arena to use it.";
                    stats = null; c = new Color(0.7f, 0.76f, 0.88f); break;
            }
            info.entries.Add(new Entry { title = def.displayName, text = text, color = c, stats = stats });
            return info;
        }
    }

    public partial class CardsScreenController
    {
        private float detailInfoH;
        private TextMeshProUGUI infoMeasurer;

        private const float InfoHeaderH = 46f;
        private const float InfoRoleSize = 28f;
        private const float InfoTitleSize = 33f;
        private const float InfoTextSize = 26f;
        private const float InfoStatsSize = 24f;
        private const float InfoIcon = 66f;

        private float InfoTextH(string text, float size, float width)
        {
            if (string.IsNullOrEmpty(text)) return 0f;
            if (infoMeasurer == null)
            {
                infoMeasurer = NewText("[InfoMeasure]", popupLayer != null ? popupLayer : transform, "", size, Color.clear, TextAlignmentOptions.TopLeft);
                infoMeasurer.textWrappingMode = TextWrappingModes.Normal;
                infoMeasurer.fontStyle = FontStyles.Normal;
                infoMeasurer.rectTransform.anchoredPosition = new Vector2(-100000f, -100000f);
            }
            infoMeasurer.fontSize = size;
            return infoMeasurer.GetPreferredValues(text, width, 0f).y;
        }

        private float InfoBoxInnerW(float panelW) => panelW - 70f * u - InfoIcon * u - 52f * u;

        private float InfoEntryH(CardInfoCatalog.Entry e, float panelW)
        {
            float w = InfoBoxInnerW(panelW);
            float h = 14f * u + InfoTitleSize * 1.15f * u + 4f * u + InfoTextH(e.text, InfoTextSize * u, w);
            if (!string.IsNullOrEmpty(e.stats)) h += 8f * u + InfoStatsSize * 1.3f * u;
            h += 16f * u;
            return Mathf.Max(h, (InfoIcon + 28f) * u);
        }

        /// <summary>Height the description section adds to the card popup.</summary>
        private float MeasureInfoSection(CardDefinition def, float panelW)
        {
            var info = CardInfoCatalog.Get(def);
            if (info == null) return 0f;
            float h = 10f * u + InfoHeaderH * u;
            if (!string.IsNullOrEmpty(info.role))
                h += InfoTextH(info.role, InfoRoleSize * u, panelW - 90f * u) + 10f * u;
            foreach (var e in info.entries) h += InfoEntryH(e, panelW) + 12f * u;
            return h + 10f * u;
        }

        /// <summary>Builds the "what does this card do" block inside the popup panel.</summary>
        private void BuildInfoSection(CardDefinition def, RectTransform p, float top, float pw, Color rc, bool found)
        {
            var info = CardInfoCatalog.Get(def);
            if (info == null) return;

            var root = NewRect("Info", p);
            PlaceTop(root, 0f, top, pw, detailInfoH);
            var group = root.gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.alpha = 0f;
            group.DOFade(1f, 0.3f).SetDelay(0.3f).SetUpdate(true);

            float y = 10f * u;

            // Header: line - TITLE - line
            var header = NewText("Header", root, info.sectionTitle, 27f * u, new Color(rc.r, rc.g, rc.b, 1f), TextAlignmentOptions.Center);
            header.characterSpacing = 6f;
            PlaceTop(header.rectTransform, 0f, y, pw - 70f * u, InfoHeaderH * u);
            float tw = header.GetPreferredValues(info.sectionTitle).x;
            float lineW = Mathf.Max(0f, (pw - 70f * u - tw) / 2f - 24f * u);
            for (int s = -1; s <= 1; s += 2)
            {
                var line = NewRounded("Line", root, new Color(rc.r, rc.g, rc.b, 0.45f), 2f);
                line.rectTransform.anchorMin = line.rectTransform.anchorMax = new Vector2(0.5f, 1f);
                line.rectTransform.pivot = new Vector2(0.5f, 0.5f);
                line.rectTransform.sizeDelta = new Vector2(lineW, 3f * u);
                line.rectTransform.anchoredPosition = new Vector2(s * (tw / 2f + 24f * u + lineW / 2f), -(y + InfoHeaderH * u / 2f));
            }
            y += InfoHeaderH * u;

            if (!string.IsNullOrEmpty(info.role))
            {
                float rh = InfoTextH(info.role, InfoRoleSize * u, pw - 90f * u);
                var role = NewText("Role", root, info.role, InfoRoleSize * u, TextDim, TextAlignmentOptions.Top);
                role.textWrappingMode = TextWrappingModes.Normal;
                role.fontStyle = FontStyles.Italic;
                PlaceTop(role.rectTransform, 0f, y, pw - 90f * u, rh + 4f * u);
                y += rh + 10f * u;
            }

            int i = 0;
            foreach (var e in info.entries)
            {
                float bh = InfoEntryH(e, pw);
                var box = NewRect("Entry" + i, root);
                PlaceTop(box, 0f, y, pw - 70f * u, bh);

                Color ec = found ? e.color : Color.Lerp(e.color, new Color(0.6f, 0.62f, 0.7f), 0.6f);
                var bg = NewRounded("Bg", box, new Color(0.01f, 0.04f, 0.15f, 0.85f), 22f);
                Stretch(bg.rectTransform);
                var accent = NewRounded("Accent", box, new Color(ec.r, ec.g, ec.b, 0.9f), 6f);
                accent.rectTransform.anchorMin = new Vector2(0f, 0f);
                accent.rectTransform.anchorMax = new Vector2(0f, 1f);
                accent.rectTransform.pivot = new Vector2(0f, 0.5f);
                accent.rectTransform.sizeDelta = new Vector2(7f * u, -24f * u);
                accent.rectTransform.anchoredPosition = new Vector2(8f * u, 0f);
                var gloss = NewRounded("Gloss", box, new Color(1f, 1f, 1f, 0.05f), 20f);
                gloss.rectTransform.anchorMin = new Vector2(0f, 0.5f);
                gloss.rectTransform.anchorMax = Vector2.one;
                gloss.rectTransform.offsetMin = new Vector2(4f * u, 0f);
                gloss.rectTransform.offsetMax = new Vector2(-4f * u, -4f * u);

                // Round power badge with the power's initial
                var badge = NewRect("Badge", box);
                badge.anchorMin = badge.anchorMax = new Vector2(0f, 1f);
                badge.pivot = new Vector2(0.5f, 0.5f);
                badge.sizeDelta = new Vector2(InfoIcon, InfoIcon) * u;
                badge.anchoredPosition = new Vector2(26f * u + InfoIcon * u / 2f, -(14f * u + InfoIcon * u / 2f));
                if (glowSprite != null)
                {
                    var halo = NewImage("Glow", badge, glowSprite, new Color(ec.r, ec.g, ec.b, 0.55f), false);
                    Stretch(halo.rectTransform, -22f * u, -22f * u, -22f * u, -22f * u);
                    if (found) halo.DOFade(0.2f, 1.1f).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo).SetUpdate(true);
                }
                Image rim = circleSprite != null ? NewImage("Rim", badge, circleSprite, ec, true) : NewRounded("Rim", badge, ec, InfoIcon / 2f);
                Stretch(rim.rectTransform);
                Image face = circleSprite != null
                    ? NewImage("Face", badge, circleSprite, new Color(0.03f, 0.08f, 0.24f), true)
                    : NewRounded("Face", badge, new Color(0.03f, 0.08f, 0.24f), InfoIcon / 2f - 5f);
                Stretch(face.rectTransform, 5f * u, 5f * u, 5f * u, 5f * u);
                string initial = string.IsNullOrEmpty(e.title) ? "?" : e.title.Substring(0, 1).ToUpperInvariant();
                var letter = NewText("Letter", badge, initial, 36f * u, ec, TextAlignmentOptions.Center);
                Stretch(letter.rectTransform, 0f, 2f * u, 0f, 0f);

                float tx = 26f * u + InfoIcon * u + 22f * u;
                float tw2 = InfoBoxInnerW(pw);
                var title = NewText("Title", box, e.title, InfoTitleSize * u, ec, TextAlignmentOptions.TopLeft);
                title.rectTransform.anchorMin = title.rectTransform.anchorMax = new Vector2(0f, 1f);
                title.rectTransform.pivot = new Vector2(0f, 1f);
                title.rectTransform.sizeDelta = new Vector2(tw2, InfoTitleSize * 1.15f * u);
                title.rectTransform.anchoredPosition = new Vector2(tx, -12f * u);
                title.enableAutoSizing = true;
                title.fontSizeMin = 22f * u;
                title.fontSizeMax = InfoTitleSize * u;

                float th = InfoTextH(e.text, InfoTextSize * u, tw2);
                var body = NewText("Text", box, e.text, InfoTextSize * u, TextWhite, TextAlignmentOptions.TopLeft);
                body.textWrappingMode = TextWrappingModes.Normal;
                body.fontStyle = FontStyles.Normal;
                body.rectTransform.anchorMin = body.rectTransform.anchorMax = new Vector2(0f, 1f);
                body.rectTransform.pivot = new Vector2(0f, 1f);
                body.rectTransform.sizeDelta = new Vector2(tw2, th + 4f * u);
                float by = 14f * u + InfoTitleSize * 1.15f * u + 4f * u;
                body.rectTransform.anchoredPosition = new Vector2(tx, -by);

                if (!string.IsNullOrEmpty(e.stats))
                {
                    var stats = NewText("Stats", box, e.stats, InfoStatsSize * u, new Color(ec.r, ec.g, ec.b, 0.95f), TextAlignmentOptions.TopLeft);
                    stats.rectTransform.anchorMin = stats.rectTransform.anchorMax = new Vector2(0f, 1f);
                    stats.rectTransform.pivot = new Vector2(0f, 1f);
                    stats.rectTransform.sizeDelta = new Vector2(tw2, InfoStatsSize * 1.3f * u);
                    stats.rectTransform.anchoredPosition = new Vector2(tx, -(by + th + 8f * u));
                    stats.enableAutoSizing = true;
                    stats.fontSizeMin = 18f * u;
                    stats.fontSizeMax = InfoStatsSize * u;
                }

                box.localScale = new Vector3(0.92f, 0.92f, 1f);
                box.DOScale(1f, 0.35f).SetDelay(0.35f + i * 0.08f).SetEase(Ease.OutBack, 1.6f).SetUpdate(true);
                badge.DOPunchScale(Vector3.one * 0.25f, 0.45f, 6, 0.6f).SetDelay(0.55f + i * 0.08f).SetUpdate(true);

                y += bh + 12f * u;
                i++;
            }
        }
    }
}
