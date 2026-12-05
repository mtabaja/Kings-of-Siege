/* Shared validation for liveops.json. Runs in the panel (browser) and in server.js (Node),
   so a config that passes in the panel also passes on publish. Returns a list of problems. */
(function (root) {
  "use strict";
  var catalog = typeof module === "object" && module.exports ? require("./catalog.js") : root.KOS_CATALOG;

  var ENUMS = {
    missionType: ["daily", "weekly", "achievement"],
    stat: ["matches", "wins", "draws", "threeStarWins", "trophiesGained", "towersDestroyed", "basesDestroyed"],
    difficulty: ["easy", "medium", "hard"],
    dailyKind: ["silverChest", "goldChest", "coins"],
    rewardKind: ["coins", "gems", "chestKey", "silverChest", "goldChest"],
    priceType: ["gems", "real", "ad", "free"],
    target: ["all", "new", "lowCoins"],
    provider: ["none", "unityads", "admob"]
  };

  function validate(c) {
    var out = [];
    if (!c || typeof c !== "object") return ["Config is empty"];
    var ids = {};
    var placements = {};
    ((c.ads && c.ads.placements) || []).forEach(function (p) { if (p && p.id) placements[p.id] = true; });

    function num(v) { return typeof v === "number" && isFinite(v); }
    function nonNeg(label, item, keys) {
      keys.forEach(function (k) {
        if (item[k] === undefined || item[k] === null || item[k] === "") return;
        if (!num(item[k])) out.push(label + ": " + k + " must be a number");
        else if (item[k] < 0) out.push(label + ": " + k + " can't be negative");
      });
    }
    function schedule(label, item) {
      var s = item.startsAt ? Date.parse(item.startsAt) : NaN;
      var e = item.endsAt ? Date.parse(item.endsAt) : NaN;
      if (item.startsAt && isNaN(s)) out.push(label + ": start time is not a valid date");
      if (item.endsAt && isNaN(e)) out.push(label + ": end time is not a valid date");
      if (!isNaN(s) && !isNaN(e) && e <= s) out.push(label + ": end time must be after start time");
    }
    function idOf(group, item, i) {
      var label = group + " #" + (i + 1);
      if (!item || typeof item !== "object") { out.push(label + " is empty"); return label; }
      if (!item.id) out.push(label + " has no ID");
      else {
        label = group + " '" + item.id + "'";
        if (!/^[a-z0-9_]+$/.test(item.id)) out.push(label + ": ID may only use a-z, 0-9 and _");
        if (ids[item.id]) out.push("Duplicate ID '" + item.id + "' (" + ids[item.id] + " and " + group + ")");
        ids[item.id] = group;
      }
      schedule(label, item);
      return label;
    }
    function oneOf(label, value, list, field) {
      if (list.indexOf(value) < 0) out.push(label + ": " + field + " must be one of " + list.join(", "));
    }
    function card(label, id, type) {
      if (!catalog) return;
      var d = catalog.byId[id];
      if (!d) out.push(label + ": unknown card '" + id + "'");
      else if (type && d.type !== type) out.push(label + ": '" + id + "' is not a" + (type === "army" ? " unit" : " powerup") + " card");
    }
    function ad(label, item) {
      if (!item.adUnlock) return;
      if (!item.adPlacement) out.push(label + ": watch-ad is on but no ad placement is chosen");
      else if (!placements[item.adPlacement]) out.push(label + ": ad placement '" + item.adPlacement + "' does not exist");
    }

    // In-app products: keys are referenced by gem packs and real-money offers.
    var iap = c.iap || { enabled: true, products: [] };
    var iapKeys = {}, storeIds = {};
    var STORE_ID = /^[a-z0-9][a-z0-9._]*$/;
    (iap.products || []).forEach(function (p, i) {
      var l = "In-app product " + (p && p.id ? "'" + p.id + "'" : "#" + (i + 1));
      if (!p || !p.id) { out.push(l + " has no key"); return; }
      if (!/^[a-z0-9_]+$/.test(p.id)) out.push(l + ": key may only use a-z, 0-9 and _");
      if (iapKeys[p.id]) out.push("Duplicate in-app product key '" + p.id + "'");
      iapKeys[p.id] = p;
      if (!p.iosId && !p.androidId) out.push(l + ": needs an App Store or Google Play product ID");
      [["iosId", "App Store ID"], ["androidId", "Google Play ID"]].forEach(function (f) {
        var v = p[f[0]]; if (!v) return;
        if (!STORE_ID.test(v)) out.push(l + ": " + f[1] + " '" + v + "' may only use lowercase a-z, 0-9, '.' and '_', and must start with a letter or number");
        var k = f[0] + ":" + v;
        if (storeIds[k]) out.push(l + ": " + f[1] + " '" + v + "' is also used by '" + storeIds[k] + "'");
        storeIds[k] = p.id;
      });
    });
    function iapRef(label, key) {
      if (!key) { out.push(label + ": pick an in-app product (it sets the real price)"); return; }
      var p = iapKeys[key];
      if (!p) out.push(label + ": in-app product '" + key + "' does not exist");
      else if (p.enabled === false) out.push(label + ": in-app product '" + key + "' is switched off");
    }

    (c.missions || []).forEach(function (m, i) {
      var l = idOf("Mission", m, i);
      if (!m.goal) out.push(l + ": goal text is empty");
      oneOf(l, m.type, ENUMS.missionType, "type");
      oneOf(l, m.stat, ENUMS.stat, "stat");
      oneOf(l, m.difficulty, ENUMS.difficulty, "difficulty");
      if (!(m.target >= 1)) out.push(l + ": target must be 1 or more");
      nonNeg(l, m, ["coinReward", "gemReward"]);
    });

    var st = c.store || {};
    if (!(st.refreshHours > 0)) out.push("Store: refresh hours must be more than 0");
    [["dailyOffers", "Daily offer"], ["cardOffers", "Card offer"], ["coinPacks", "Coin pack"], ["gemPacks", "Gem pack"]].forEach(function (g) {
      var list = st[g[0]] || [];
      if (list.length > 3) out.push("Store: " + g[1] + "s show 3 at a time, you have " + list.length);
      list.forEach(function (it, i) {
        var l = idOf(g[1], it, i);
        nonNeg(l, it, ["amount", "gemPrice", "copies", "unlockPrice", "copiesPrice", "adDailyCap"]);
        ad(l, it);
        if (g[0] === "dailyOffers") oneOf(l, it.kind, ENUMS.dailyKind, "kind");
        if (g[0] === "cardOffers" && it.cardId) card(l, it.cardId, "army");
        if (g[0] === "cardOffers" && !(it.copies >= 1)) out.push(l + ": copies must be 1 or more");
        if (g[0] === "gemPacks") iapRef(l, it.productId);
        if ((g[0] === "coinPacks" || g[0] === "gemPacks") && !(it.amount >= 1)) out.push(l + ": amount must be 1 or more");
      });
    });

    var cards = c.cards || {};
    var su = cards.startingUnits || [], sp = cards.startingPowerups || [];
    if (su.length !== 4) out.push("Starting deck: pick exactly 4 unit cards (now " + su.length + ")");
    if (sp.length !== 4) out.push("Starting deck: pick exactly 4 powerup cards (now " + sp.length + ")");
    su.forEach(function (id) { card("Starting units", id, "army"); });
    sp.forEach(function (id) { card("Starting powerups", id, "power"); });
    if (new Set(su.concat(sp)).size !== su.length + sp.length) out.push("Starting deck: a card is listed twice");
    (cards.locked || []).forEach(function (l, i) {
      card("Locked card #" + (i + 1), l.cardId);
      if (su.indexOf(l.cardId) >= 0 || sp.indexOf(l.cardId) >= 0) out.push("Locked card '" + l.cardId + "' is also in the starting deck");
    });

    var dr = c.dailyRewards || [];
    if (dr.length !== 7) out.push("Daily rewards: need exactly 7 days (now " + dr.length + ")");
    dr.forEach(function (d, i) {
      var l = "Daily reward day " + (i + 1);
      oneOf(l, d.kind, ENUMS.rewardKind, "kind");
      if (!(d.amount >= 1)) out.push(l + ": amount must be 1 or more");
      nonNeg(l, d, ["bonusGems"]);
    });

    (c.offers || []).forEach(function (o, i) {
      var l = idOf("Offer", o, i);
      if (!o.title) out.push(l + ": title is empty");
      oneOf(l, o.priceType, ENUMS.priceType, "price type");
      oneOf(l, o.target, ENUMS.target, "target");
      nonNeg(l, o, ["coins", "gems", "silverChests", "goldChests", "gemPrice", "newPlayerDays", "lowCoinsBelow"]);
      if (o.priceType === "gems" && !(o.gemPrice > 0)) out.push(l + ": gem price must be more than 0");
      if (o.priceType === "real") iapRef(l, o.productId);
      if (o.priceType === "ad" && !placements.offer_unlock) out.push(l + ": needs the 'offer_unlock' ad placement");
      (o.cards || []).forEach(function (cc) {
        card(l, cc.cardId);
        if (!(cc.copies >= 1)) out.push(l + ": card copies must be 1 or more");
      });
      if (!(o.coins || o.gems || o.silverChests || o.goldChests || (o.cards || []).length)) out.push(l + ": the bundle has nothing in it");

      // One main card, then up to 7 backups tried in order. No card may appear twice.
      var mainCards = o.cards || [];
      if (mainCards.length > 1) out.push(l + ": only one main card (put other cards in the backups)");
      var backupCards = o.backupCards || [];
      if (backupCards.length > 7) out.push(l + ": at most 7 backup cards (you have " + backupCards.length + ")");
      var seenCards = {};
      mainCards.concat(backupCards).forEach(function (cc, ci) {
        var cl = ci < mainCards.length ? l + " main card" : l + " backup " + (ci - mainCards.length + 1);
        if (!cc || !cc.cardId) { out.push(cl + " has no card"); return; }
        card(cl, cc.cardId);
        if (!(cc.copies >= 1)) out.push(cl + ": copies must be 1 or more");
        if (seenCards[cc.cardId]) out.push(l + ": card '" + cc.cardId + "' is listed more than once");
        seenCards[cc.cardId] = true;
      });
      if (backupCards.length && !mainCards.length) out.push(l + ": backups only work when the offer has a main card");
    });

    var a = c.ads || {};
    oneOf("Ads", (a.network || {}).provider || "none", ENUMS.provider, "provider");
    nonNeg("Ads", a, ["globalCooldownSec"]);
    var pids = {};
    (a.placements || []).forEach(function (p, i) {
      var l = "Ad placement '" + (p.id || "#" + (i + 1)) + "'";
      if (!p.id) out.push(l + " has no ID");
      if (pids[p.id]) out.push("Duplicate ad placement ID '" + p.id + "'");
      pids[p.id] = true;
      nonNeg(l, p, ["cooldownMin", "dailyCap"]);
    });
    if (a.network && a.network.provider !== "none" && !a.testMode &&
        !(a.network.androidRewardedUnit || a.network.iosRewardedUnit))
      out.push("Ads: live mode with a provider needs at least one rewarded ad unit ID");
    return out;
  }

  validate.ENUMS = ENUMS;
  if (typeof module === "object" && module.exports) module.exports = validate; else root.KOS_VALIDATE = validate;
})(this);
