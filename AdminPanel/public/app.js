/* Kings of Siege Live Ops panel. Talks to Firebase through backend.js; no build step. */
(function () {
  "use strict";

  var CAT = window.KOS_CATALOG, VALIDATE = window.KOS_VALIDATE, ENUMS = VALIDATE.ENUMS, B = window.KOS_BACKEND;
  var state = {
    me: null, draft: null, rev: 0, live: null, page: "overview",
    saving: false, dirtyTimer: null, pendingSummary: [],
    expanded: {}, search: {}, storeTab: "all"
  };

  // Crisp 16px Lucide-style inline SVG icons
  var ICONS = {
    overview: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><rect x="3" y="3" width="7" height="9" rx="1"/><rect x="14" y="3" width="7" height="5" rx="1"/><rect x="14" y="12" width="7" height="9" rx="1"/><rect x="3" y="16" width="7" height="5" rx="1"/></svg>',
    missions: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><circle cx="12" cy="12" r="9"/><circle cx="12" cy="12" r="5"/><circle cx="12" cy="12" r="1.5"/></svg>',
    store: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><path d="M6 2 3 6v14a2 2 0 0 0 2 2h14a2 2 0 0 0 2-2V6l-3-4z"/><line x1="3" y1="6" x2="21" y2="6"/><path d="M16 10a4 4 0 0 1-8 0"/></svg>',
    cards: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><rect x="4" y="3" width="12" height="16" rx="2"/><path d="M8 21h10a2 2 0 0 0 2-2V7"/></svg>',
    daily: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><rect x="3" y="8" width="18" height="4" rx="1"/><path d="M12 8v13"/><path d="M19 12v7a2 2 0 0 1-2 2H7a2 2 0 0 1-2-2v-7"/><path d="M7.5 8a2.5 2.5 0 0 1 0-5A4.8 8 0 0 1 12 8a4.8 8 0 0 1 4.5-5 2.5 2.5 0 0 1 0 5"/></svg>',
    offers: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><path d="M20.59 13.41l-7.17 7.17a2 2 0 0 1-2.83 0L2 12V2h10l8.59 8.59a2 2 0 0 1 0 2.82z"/><line x1="7" y1="7" x2="7.01" y2="7"/></svg>',
    iap: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><rect x="2" y="5" width="20" height="14" rx="2"/><line x1="2" y1="10" x2="22" y2="10"/><line x1="6" y1="15" x2="10" y2="15"/></svg>',
    ads: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><rect x="2" y="7" width="20" height="14" rx="2"/><polyline points="17 2 12 7 7 2"/></svg>',
    publish: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><path d="M4.5 16.5c-1.5 1.26-2 5-2 5s3.74-.5 5-2c.71-.84.7-2.13-.09-2.91a2.18 2.18 0 0 0-2.91-.09z"/><path d="m12 15-3-3a22 22 0 0 1 2-3.95A12.88 12.88 0 0 1 22 2c0 2.72-.78 7.5-6 11a22.35 22.35 0 0 1-4 2z"/></svg>',
    history: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><circle cx="12" cy="12" r="9"/><polyline points="12 7 12 12 15 15"/></svg>',
    audit: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/><polyline points="14 2 14 8 20 8"/><line x1="16" y1="13" x2="8" y2="13"/><line x1="16" y1="17" x2="8" y2="17"/></svg>',
    account: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><path d="M20 21v-2a4 4 0 0 0-4-4H8a4 4 0 0 0-4 4v2"/><circle cx="12" cy="7" r="4"/></svg>'
  };

  // ------------------------------------------------------------------ utils
  var $ = function (s) { return document.querySelector(s); };
  function esc(v) {
    return String(v == null ? "" : v).replace(/[&<>"']/g, function (c) {
      return { "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c];
    });
  }
  function clone(o) { return JSON.parse(JSON.stringify(o)); }
  function getPath(obj, path) { return path.split(".").reduce(function (o, k) { return o == null ? undefined : o[k]; }, obj); }
  function setPath(obj, path, val) {
    var parts = path.split("."), o = obj;
    for (var i = 0; i < parts.length - 1; i++) { if (o[parts[i]] == null) o[parts[i]] = {}; o = o[parts[i]]; }
    o[parts[parts.length - 1]] = val;
  }
  function can(role) { var r = ["viewer", "editor", "publisher", "admin"]; return state.me && r.indexOf(state.me.role) >= r.indexOf(role); }
  function toast(msg, bad) {
    var t = $("#toast"); t.textContent = msg; t.className = "toast" + (bad ? " bad" : "");
    clearTimeout(toast.t); toast.t = setTimeout(function () { t.className = "toast hidden"; }, 3200);
  }
  function fmtTime(iso) { if (!iso) return ""; var d = new Date(iso); return isNaN(d) ? iso : d.toLocaleString(); }
  function toLocalInput(iso) {
    if (!iso) return ""; var d = new Date(iso); if (isNaN(d)) return "";
    var p = function (n) { return String(n).padStart(2, "0"); };
    return d.getFullYear() + "-" + p(d.getMonth() + 1) + "-" + p(d.getDate()) + "T" + p(d.getHours()) + ":" + p(d.getMinutes());
  }
  function scheduleStatus(it) {
    if (!it.enabled) return ["off", "Off"];
    var now = Date.now(), s = it.startsAt ? Date.parse(it.startsAt) : NaN, e = it.endsAt ? Date.parse(it.endsAt) : NaN;
    if (!isNaN(s) && now < s) return ["soon", "Starts " + new Date(s).toLocaleDateString()];
    if (!isNaN(e) && now >= e) return ["ended", "Ended"];
    return ["on", "Live"];
  }
  function chip(text, kind) { return [String(text), kind || ""]; }

  // ------------------------------------------------------------------ auth
  $("#loginForm").addEventListener("submit", function (e) {
    e.preventDefault();
    $("#loginMsg").textContent = "";
    B.signIn($("#loginUser").value.trim(), $("#loginPass").value)
      .then(function () { $("#loginPass").value = ""; })
      .catch(function (err) { $("#loginMsg").textContent = err.message; });
  });
  $("#logoutBtn").addEventListener("click", function () { B.signOut(); });
  function signOut(expired) {
    state.me = null;
    $("#app").classList.add("hidden"); $("#login").classList.remove("hidden");
    if (expired) $("#loginMsg").textContent = "Your session ended. Sign in again.";
  }
  function start() {
    return B.me().then(function (me) {
      state.me = me;
      $("#whoName").textContent = me.email; $("#whoRole").textContent = me.role;
      $("#login").classList.add("hidden"); $("#app").classList.remove("hidden");
      var canSeed = me.role === "publisher" || me.role === "admin";
      return (canSeed ? B.seedIfMissing() : Promise.resolve()).then(loadAll);
    }).catch(function (err) {
      $("#loginMsg").textContent = err.message;
      B.signOut();
    });
  }
  function loadAll() {
    return Promise.all([B.loadDraft(), B.loadLive()]).then(function (r) {
      state.draft = r[0].config || {}; state.rev = r[0].rev; state.live = r[1] || { version: 0 };
      normalize(state.draft);
      render();
    });
  }
  function normalize(c) {
    c.flags = c.flags || {}; c.missions = c.missions || []; c.offers = c.offers || []; c.dailyRewards = c.dailyRewards || [];
    // One main card per offer. Older offers could list several: the first stays main, the rest become backups.
    c.offers.forEach(function (o) {
      if (!o) return;
      // Drop fields from the earlier backup-package design (whole packages and per-backup rules).
      delete o.backups; delete o.skipIfOwned; delete o.skipIfLocked; delete o.requireOwned;
      o.cards = o.cards || []; o.backupCards = o.backupCards || [];
      if (o.cards.length > 1) { o.backupCards = o.cards.slice(1).concat(o.backupCards); o.cards = o.cards.slice(0, 1); }
    });
    c.store = c.store || {}; ["dailyOffers", "cardOffers", "coinPacks", "gemPacks"].forEach(function (k) { c.store[k] = c.store[k] || []; });
    if (!(c.store.refreshHours > 0)) c.store.refreshHours = 24;
    c.cards = c.cards || {}; c.cards.startingUnits = c.cards.startingUnits || []; c.cards.startingPowerups = c.cards.startingPowerups || [];
    c.cards.locked = c.cards.locked || []; if (c.cards.startingCopies == null) c.cards.startingCopies = 0;
    c.ads = c.ads || {}; c.ads.placements = c.ads.placements || []; c.ads.network = c.ads.network || { provider: "none" };
    if (c.ads.testMode == null) c.ads.testMode = true;
    // In-app purchases. Older configs have no catalog: seed it with the App Store products and link
    // the gem packs to them by position, so the first publish carries a working setup.
    if (!c.iap) {
      c.iap = { enabled: true, products: clone(DEFAULT_IAP_PRODUCTS) };
      var oldDefaults = [500, 1200, 2500], newAmounts = [100, 750, 2000];
      c.store.gemPacks.forEach(function (p, i) {
        if (!p.productId && DEFAULT_IAP_PRODUCTS[i]) p.productId = DEFAULT_IAP_PRODUCTS[i].id;
        // The first gem packs were placeholders (500 / 1200 / 2500); move them to the App Store products' amounts.
        if (p.amount === oldDefaults[i]) p.amount = newAmounts[i];
        p.adUnlock = false; // real-money packs are never free via ads
      });
    }
    c.iap.products = c.iap.products || [];
    if (c.iap.enabled == null) c.iap.enabled = true;
    // Seed step 2 (once): the bundle products and three real-money offers that use them.
    if (!(c.iap.seeded >= 2)) {
      DEFAULT_IAP_PRODUCTS.forEach(function (p) {
        if (!c.iap.products.some(function (x) { return x.id === p.id; })) c.iap.products.push(clone(p));
      });
      DEFAULT_IAP_OFFERS.forEach(function (o) {
        if (!c.offers.some(function (x) { return x.id === o.id || (x.priceType === "real" && x.productId === o.productId); })) c.offers.push(clone(o));
      });
      c.iap.seeded = 2;
    }
  }
  var DEFAULT_IAP_PRODUCTS = [
    { id: "basic", enabled: true, iosId: "com.kingsofsiege.basic", androidId: "com.kingsofsiege.basic", fallbackPrice: "$0.99", note: "100 gems" },
    { id: "silver", enabled: true, iosId: "com.kingsofsiege.silver", androidId: "com.kingsofsiege.silver", fallbackPrice: "$4.99", note: "750 gems" },
    { id: "gold", enabled: true, iosId: "com.kingsofsiege.gold", androidId: "com.kingsofsiege.gold", fallbackPrice: "$9.99", note: "2000 gems" },
    {id: "bundle_small", enabled: true, iosId: "com.kingsofsiege.bundle_small", androidId: "com.kingsofsiege.bundle_small", fallbackPrice: "$1.99", note: "Small real-money bundle"},
    {id: "bundle_medium", enabled: true, iosId: "com.kingsofsiege.bundle_medium", androidId: "com.kingsofsiege.bundle_medium", fallbackPrice: "$4.99", note: "Medium real-money bundle"},
    {id: "bundle_large", enabled: true, iosId: "com.kingsofsiege.bundle_large", androidId: "com.kingsofsiege.bundle_large", fallbackPrice: "$19.99", note: "Large real-money bundle"}
  ];
  // Real-money bundles added with the bundle products (one time, see c.iap.seeded). Contents are editable.
  var DEFAULT_IAP_OFFERS = [{"id": "iap_starter_bundle", "enabled": true, "startsAt": "", "endsAt": "", "title": "Starter Bundle", "badge": "New player", "coins": 3000, "gems": 150, "silverChests": 1, "goldChests": 0, "cards": [], "priceType": "real", "gemPrice": 0, "priceLabel": "", "productId": "bundle_small", "target": "all", "newPlayerDays": 0, "lowCoinsBelow": 0, "repeatable": false}, {"id": "iap_knight_bundle", "enabled": true, "startsAt": "", "endsAt": "", "title": "Knight Bundle", "badge": "Popular", "coins": 10000, "gems": 500, "silverChests": 0, "goldChests": 1, "cards": [], "priceType": "real", "gemPrice": 0, "priceLabel": "", "productId": "bundle_medium", "target": "all", "newPlayerDays": 0, "lowCoinsBelow": 0, "repeatable": true}, {"id": "iap_royal_treasury", "enabled": true, "startsAt": "", "endsAt": "", "title": "Royal Treasury", "badge": "Best value", "coins": 50000, "gems": 2500, "silverChests": 0, "goldChests": 3, "cards": [], "priceType": "real", "gemPrice": 0, "priceLabel": "", "productId": "bundle_large", "target": "all", "newPlayerDays": 0, "lowCoinsBelow": 0, "repeatable": true}];
  function iapOptions() {
    var p = (state.draft.iap && state.draft.iap.products) || [];
    return { ids: [""].concat(p.map(function (x) { return x.id; })),
             labels: ["(none)"].concat(p.map(function (x) { return x.id + " · " + (x.fallbackPrice || "?") + (x.enabled === false ? " (off)" : ""); })) };
  }
  function iapProduct(id) { return ((state.draft.iap && state.draft.iap.products) || []).filter(function (x) { return x.id === id; })[0]; }
  function iapPrice(id, fallback) { var p = iapProduct(id); return p ? (p.fallbackPrice || fallback || "IAP") : (fallback || "No product"); }
  function iapUsedBy(id) {
    var d = state.draft, used = [];
    d.store.gemPacks.forEach(function (g) { if (g.productId === id) used.push("Gem pack " + g.id); });
    d.offers.forEach(function (o) { if (o.priceType === "real" && o.productId === id) used.push("Offer " + o.id); });
    return used;
  }

  // ------------------------------------------------------------------ saving (debounced autosave)
  function changed(summary) {
    if (summary) state.pendingSummary.push(summary);
    setSaveState("warn", "Unsaved");
    clearTimeout(state.dirtyTimer);
    state.dirtyTimer = setTimeout(save, 700);
    renderChrome();
  }
  function save() {
    if (state.saving) return state.saving.catch(function () {}).then(save);
    clearTimeout(state.dirtyTimer); state.dirtyTimer = null;
    setSaveState("warn", "Saving...");
    var summary = state.pendingSummary.splice(0).slice(-8).join("; ");
    state.saving = B.saveDraft(state.draft, state.rev, summary)
      .then(function (r) { state.rev = r.rev; setSaveState("ok", "Saved"); })
      .catch(function (err) {
        if (err.status === 409) { banner(esc(err.message) + ' <button type="button" class="small" id="reloadDraft">Reload draft</button>'); setSaveState("bad", "Conflict"); }
        else { setSaveState("bad", "Not saved"); toast(err.message, true); }
        throw err;
      })
      .finally(function () { state.saving = null; renderChrome(); });
    return state.saving;
  }
  function setSaveState(kind, text) { var s = $("#saveState"); s.className = "pill " + kind; s.textContent = text; }
  function banner(html, info) { var b = $("#banner"); b.innerHTML = html; b.className = "banner" + (info ? " info" : ""); }
  document.addEventListener("click", function (e) {
    if (e.target.id === "reloadDraft") { $("#banner").className = "banner hidden"; loadAll().then(function () { setSaveState("ok", "Reloaded"); }); }
  });

  // ------------------------------------------------------------------ diff
  var META_KEYS = { version: 1, publishedAt: 1, publishedBy: 1, publishNote: 1, schema: 1 };
  function diff(a, b, path, out) {
    out = out || [];
    if (Array.isArray(a) && Array.isArray(b) && (a.concat(b)).every(function (x) { return x && typeof x === "object" && (x.id || x.day); })) {
      var key = function (x) { return x.id || ("day" + x.day); };
      var am = {}, bm = {};
      a.forEach(function (x) { am[key(x)] = x; }); b.forEach(function (x) { bm[key(x)] = x; });
      Object.keys(bm).forEach(function (k) { if (!am[k]) out.push(["add", path + " › " + k, "added"]); else diff(am[k], bm[k], path + " › " + k, out); });
      Object.keys(am).forEach(function (k) { if (!bm[k]) out.push(["del", path + " › " + k, "removed"]); });
      var ao = a.map(key).filter(function (k) { return bm[k]; }).join(), bo = b.map(key).filter(function (k) { return am[k]; }).join();
      if (ao !== bo) out.push(["chg", path, "order changed"]);
      return out;
    }
    if (a && b && typeof a === "object" && typeof b === "object" && !Array.isArray(a) && !Array.isArray(b)) {
      var keys = {}; Object.keys(a).concat(Object.keys(b)).forEach(function (k) { keys[k] = 1; });
      Object.keys(keys).forEach(function (k) { if (!path && META_KEYS[k]) return; diff(a[k], b[k], path ? path + " › " + k : k, out); });
      return out;
    }
    if (JSON.stringify(a) !== JSON.stringify(b)) out.push(["chg", path, JSON.stringify(a === undefined ? null : a) + " → " + JSON.stringify(b === undefined ? null : b)]);
    return out;
  }
  function changes() { return state.live && state.draft ? diff(state.live, state.draft, "") : []; }

  // ------------------------------------------------------------------ field builders
  var ro = function () { return can("editor") ? "" : " disabled"; };
  function inp(path, type, cls, extra) {
    var v = getPath(state.draft, path);
    if (type === "check") return '<input type="checkbox" data-path="' + path + '" data-type="bool"' + (v ? " checked" : "") + ro() + '>';
    if (type === "switch") return '<label class="switch" title="Toggle on/off"><input type="checkbox" data-path="' + path + '" data-type="bool"' + (v ? " checked" : "") + ro() + '><span class="slider"></span></label>';
    if (type === "datetime") return '<input type="datetime-local" data-path="' + path + '" data-type="datetime" value="' + esc(toLocalInput(v)) + '"' + ro() + '>';
    if (type === "number") return '<input type="number" min="0" step="1" class="' + (cls || "") + '" data-path="' + path + '" data-type="number" value="' + esc(v) + '"' + ro() + '>';
    return '<input class="' + (cls || "") + '" data-path="' + path + '" data-type="text" value="' + esc(v) + '"' + (extra || "") + ro() + '>';
  }
  function sel(path, options, labels) {
    var v = getPath(state.draft, path);
    return '<select data-path="' + path + '" data-type="text"' + ro() + '>' + options.map(function (o, i) {
      return '<option value="' + esc(o) + '"' + (o === v ? " selected" : "") + '>' + esc(labels ? labels[i] : (o === "" ? "(none)" : o)) + '</option>';
    }).join("") + '</select>';
  }
  function placementOptions() { return [""].concat(state.draft.ads.placements.map(function (p) { return p.id; })); }
  function cardOptions(type, allowRotate) {
    var cards = CAT.cards.filter(function (c) { return !type || c.type === type; });
    return { ids: (allowRotate ? [""] : []).concat(cards.map(function (c) { return c.id; })),
             labels: (allowRotate ? ["Rotate daily"] : []).concat(cards.map(function (c) { return c.name; })) };
  }
  function cardName(id) {
    if (!id) return "Rotate daily";
    var found = CAT.cards.filter(function (c) { return c.id === id; })[0];
    return found ? found.name : id;
  }
  // Card rows: one card per row, each with its own copies. Used for the offer's cards and its backup cards.
  function cardRows(listPath, max) {
    var list = getPath(state.draft, listPath) || [];
    var opts = cardOptions("", false);
    var rows = list.map(function (c, i) {
      var base = listPath + "." + i + ".";
      var btns = can("editor") ? '<div class="card-row-btns">' +
        '<button type="button" class="ghost small" data-move="-1" data-list="' + listPath + '" data-i="' + i + '"' + (i === 0 ? " disabled" : "") + ' title="Move up">↑</button>' +
        '<button type="button" class="ghost small" data-move="1" data-list="' + listPath + '" data-i="' + i + '"' + (i === list.length - 1 ? " disabled" : "") + ' title="Move down">↓</button>' +
        '<button type="button" class="danger small" data-del data-list="' + listPath + '" data-i="' + i + '">Remove</button></div>' : "";
      return '<div class="card-row">' +
        '<span class="card-row-no">' + (i + 1) + '</span>' +
        '<div class="card-row-pick">' + sel(base + "cardId", opts.ids, opts.labels) + '</div>' +
        '<div class="card-row-amt"><span class="muted">Copies</span>' + inp(base + "copies", "number") + '</div>' +
        btns + '</div>';
    }).join("");
    var canAdd = can("editor") && (!max || list.length < max);
    var tpl = esc(JSON.stringify({ cardId: opts.ids[0] || "", copies: 1 }));
    var add = canAdd ? '<button type="button" class="small" data-add="' + listPath + '" data-tpl="' + tpl + '">+ Add card</button>' : "";
    var count = max ? '<span class="muted">' + list.length + " of " + max + '</span>' : "";
    return '<div class="card-rows">' + (rows || '<div class="muted">No cards yet.</div>') +
      '<div class="card-rows-foot">' + add + count + '</div></div>';
  }

  // The main card: exactly one card (or none) with its copies.
  function mainCardRow(listPath) {
    var list = getPath(state.draft, listPath) || [];
    var opts = cardOptions("", false);
    if (!list.length) {
      return '<div class="card-rows">' + (can("editor")
        ? '<button type="button" class="small" data-add="' + listPath + '" data-tpl="' + esc(JSON.stringify({ cardId: opts.ids[0] || "", copies: 1 })) + '">+ Set main card</button>'
        : '<div class="muted">No main card. The offer shows without a card.</div>') + '</div>';
    }
    var base = listPath + ".0.";
    var remove = can("editor") ? '<div class="card-row-btns"><button type="button" class="danger small" data-del data-list="' + listPath + '" data-i="0">Remove</button></div>' : "";
    return '<div class="card-rows"><div class="card-row card-row-main">' +
      '<span class="card-row-no">Main</span>' +
      '<div class="card-row-pick">' + sel(base + "cardId", opts.ids, opts.labels) + '</div>' +
      '<div class="card-row-amt"><span class="muted">Copies</span>' + inp(base + "copies", "number") + '</div>' +
      remove + '</div></div>';
  }

  function field(label, html, cls) { return '<label class="' + (cls || "") + '"><span>' + esc(label) + '</span>' + html + '</label>'; }
  function switchRow(path, label, bold) {
    return '<label class="switch-row">' + inp(path, "switch") + '<span>' + (bold ? '<b>' + esc(label) + '</b>' : esc(label)) + '</span></label>';
  }

  // Modern expandable card-list editor for rich items (missions, store, offers, ads)
  function itemList(listPath, cfg) {
    var list = getPath(state.draft, listPath) || [];
    var query = (state.search[listPath] || "").trim().toLowerCase();
    var filtered = list.map(function (item, i) { return { item: item, i: i }; }).filter(function (entry) {
      if (!query) return true;
      return JSON.stringify(entry.item).toLowerCase().indexOf(query) >= 0;
    });

    var cardsHtml = filtered.map(function (entry) {
      var item = entry.item, i = entry.i;
      var base = listPath + "." + i + ".";
      var expKey = listPath + ":" + i;
      var isOpen = !!state.expanded[expKey];
      var st = cfg.status === false ? null : scheduleStatus(item);
      var title = cfg.titleOf ? cfg.titleOf(item, i) : (item.title || item.label || item.id || "Item " + (i + 1));
      var chips = cfg.chipsOf ? cfg.chipsOf(item) : [];

      var bodyHtml = cfg.groups.map(function (g) {
        var fieldsHtml = g.fields.map(function (f) {
          if (f.render) return field(f.label, f.render(item, base, i), f.span ? "span-" + f.span : "");
          if (f.type === "switch" || f.type === "check") return '<div class="field-switch">' + switchRow(base + f.key, f.label) + '</div>';
          if (f.type === "select") return field(f.label, sel(base + f.key, typeof f.options === "function" ? f.options() : f.options, f.labelsFn ? f.labelsFn() : f.labels), f.span ? "span-" + f.span : "");
          return field(f.label, inp(base + f.key, f.type, f.cls), f.span ? "span-" + f.span : "");
        }).join("");
        return '<div class="form-group">' + (g.title ? '<div class="form-group-title">' + esc(g.title) + '</div>' : '') + '<div class="form-grid">' + fieldsHtml + '</div></div>';
      }).join("");

      var actions = can("editor") ? '<div class="item-actions">' +
        '<button type="button" class="ghost small" data-move="-1" data-list="' + listPath + '" data-i="' + i + '" title="Move up">↑ Move up</button>' +
        '<button type="button" class="ghost small" data-move="1" data-list="' + listPath + '" data-i="' + i + '" title="Move down">↓ Move down</button>' +
        '<button type="button" class="ghost small" data-dup data-list="' + listPath + '" data-i="' + i + '">Duplicate</button>' +
        '<button type="button" class="danger small" data-del data-list="' + listPath + '" data-i="' + i + '">Delete</button>' +
        '</div>' : '';

      var chipsHtml = chips.map(function (c) {
        var txt = Array.isArray(c) ? c[0] : c;
        var kind = Array.isArray(c) ? c[1] : "";
        return '<span class="chip' + (kind ? ' chip-' + kind : '') + '">' + esc(txt) + '</span>';
      }).join("");

      return '<div class="item-card' + (isOpen ? ' open' : '') + '">' +
        '<div class="item-head" data-toggle="' + esc(expKey) + '">' +
          '<div class="item-head-left">' +
            (st ? '<span class="status ' + st[0] + '">' + esc(st[1]) + '</span>' : '') +
            '<div class="item-title-wrap"><strong class="item-title">' + esc(title) + '</strong>' +
            (chips.length ? '<div class="chips">' + chipsHtml + '</div>' : '') +
            '</div>' +
          '</div>' +
          '<div class="item-head-right">' +
            (cfg.hasEnabled !== false ? inp(base + "enabled", "switch") : '') +
            '<button type="button" class="' + (isOpen ? 'primary-soft' : 'ghost') + ' small expand-btn" data-toggle="' + esc(expKey) + '">' + (isOpen ? 'Done ▴' : 'Edit ▾') + '</button>' +
          '</div>' +
        '</div>' +
        (isOpen ? '<div class="item-body">' + bodyHtml + actions + '</div>' : '') +
      '</div>';
    }).join("");

    var addBtn = can("editor") && (!cfg.max || list.length < cfg.max)
      ? '<button type="button" class="small" data-add="' + listPath + '" data-tpl="' + esc(JSON.stringify(cfg.template)) + '">+ Add ' + esc(cfg.singular || "item") + '</button>' : "";

    var searchHtml = cfg.searchable && list.length > 3
      ? '<input type="search" class="search-inp" data-search="' + listPath + '" placeholder="Search ' + esc((cfg.title || "items").toLowerCase()) + '..." value="' + esc(state.search[listPath] || "") + '">' : "";

    var expandCtrl = list.length > 1
      ? '<button type="button" class="ghost small" data-expand-all="' + listPath + '">Expand all</button><button type="button" class="ghost small" data-collapse-all="' + listPath + '">Collapse all</button>' : "";

    return '<div class="card">' +
      '<div class="card-head">' +
        '<div><h3>' + esc(cfg.title || "") + ' <span class="badge-count">' + list.length + (cfg.max ? " / " + cfg.max : "") + '</span></h3>' +
        (cfg.hint ? '<p class="muted">' + esc(cfg.hint) + '</p>' : "") + '</div>' +
        '<div class="row-actions">' + searchHtml + expandCtrl + addBtn + '</div>' +
      '</div>' +
      '<div class="item-list">' + (cardsHtml || '<div class="empty">No items found</div>') + '</div>' +
    '</div>';
  }

  // Compact table editor for simple tabular data (Daily rewards, Locked cards, History, Audit)
  function table(listPath, cols, template, opts) {
    opts = opts || {};
    var list = getPath(state.draft, listPath) || [];
    var head = cols.map(function (c) { return '<th>' + esc(c.label) + '</th>'; }).join("") + (opts.status === false ? "" : "<th>Status</th>") + "<th></th>";
    var rows = list.map(function (item, i) {
      var base = listPath + "." + i + ".";
      var cells = cols.map(function (c) {
        var lbl = ' data-label="' + esc(c.label) + '"';
        if (c.render) return "<td" + lbl + ">" + c.render(item, base, i) + "</td>";
        if (c.type === "select") return "<td" + lbl + ">" + sel(base + c.key, typeof c.options === "function" ? c.options() : c.options, c.labels) + "</td>";
        return "<td" + lbl + ">" + inp(base + c.key, c.type, c.cls) + "</td>";
      }).join("");
      var st = scheduleStatus(item);
      var status = opts.status === false ? "" : '<td data-label="Status"><span class="status ' + st[0] + '">' + esc(st[1]) + '</span></td>';
      var act = can("editor") ? '<td class="actions" data-label="Actions">' +
        '<button type="button" class="ghost small" data-move="-1" data-list="' + listPath + '" data-i="' + i + '" title="Move up">↑</button>' +
        '<button type="button" class="ghost small" data-move="1" data-list="' + listPath + '" data-i="' + i + '" title="Move down">↓</button>' +
        (opts.fixed ? "" : '<button type="button" class="ghost small" data-dup data-list="' + listPath + '" data-i="' + i + '">Copy</button>' +
        '<button type="button" class="danger small" data-del data-list="' + listPath + '" data-i="' + i + '">Delete</button>') + "</td>" : '<td class="actions-empty"></td>';
      return "<tr>" + cells + status + act + "</tr>";
    }).join("");
    var addBtn = can("editor") && !opts.fixed && (!opts.max || list.length < opts.max)
      ? '<button type="button" class="small" data-add="' + listPath + '" data-tpl="' + esc(JSON.stringify(template)) + '">+ Add</button>' : "";
    return '<div class="card"><div class="card-head"><div><h3>' + esc(opts.title || "") + ' <span class="badge-count">' + list.length + (opts.max ? " / " + opts.max : "") + '</span></h3>' +
      (opts.hint ? '<p class="muted">' + esc(opts.hint) + '</p>' : "") + '</div>' + addBtn + '</div>' +
      '<div class="table-wrap"><table><thead><tr>' + head + '</tr></thead><tbody>' + (rows || '<tr><td class="empty" colspan="' + (cols.length + 2) + '">Nothing here yet</td></tr>') + '</tbody></table></div></div>';
  }

  var SCHED_FIELDS = [
    { key: "startsAt", label: "Starts (your time)", type: "datetime" },
    { key: "endsAt", label: "Ends (your time)", type: "datetime" }
  ];
  var AD_FIELDS = [
    { key: "adUnlock", label: "Watch ad to unlock free", type: "switch" },
    { key: "adPlacement", label: "Ad placement", type: "select", options: placementOptions },
    { key: "adDailyCap", label: "Ad cap / day", type: "number" }
  ];

  // ------------------------------------------------------------------ pages
  var PAGES = [
    { id: "overview", group: "Live ops", title: "Overview", hint: "Live status, quick shortcuts, and feature switches." },
    { id: "missions", group: "Live ops", title: "Missions", hint: "Daily, weekly and achievement missions." },
    { id: "store", group: "Live ops", title: "Store", hint: "Shop offers, card deals, coin & gem packs." },
    { id: "cards", group: "Live ops", title: "Cards", hint: "Starting deck and store exclusions." },
    { id: "daily", group: "Live ops", title: "Daily rewards", hint: "The 7-day login streak." },
    { id: "offers", group: "Live ops", title: "Offer packages", hint: "Targeted bundles with time windows." },
    { id: "iap", group: "Live ops", title: "In-app products", hint: "Real-money products from the App Store and Google Play, reused by gem packs and offers." },
    { id: "ads", group: "Live ops", title: "Ads", hint: "Rewarded ad placements, limits & kill switch." },
    { id: "publish", group: "Release", title: "Review & publish", hint: "Inspect diff and push updates live to the game." },
    { id: "history", group: "Release", title: "History", hint: "Published versions & one-click revert." },
    { id: "audit", group: "Release", title: "Audit log", hint: "Who changed what, and when." },
    { id: "account", group: "Admin", title: "My account", hint: "Your sign-in and role." }
  ];

  var RENDER = {
    overview: function () {
      var d = state.draft, ch = changes(), problems = VALIDATE(d);
      var live = function (list) { return (list || []).filter(function (x) { return scheduleStatus(x)[0] === "on"; }).length; };
      var flags = [["store", "Store"], ["offers", "Offer packages"], ["missions", "Missions"], ["dailyRewards", "Daily rewards"], ["ads", "Ads"]];
      return '<div class="hero-card">' +
          '<div class="hero-left">' +
            '<span class="hero-eyebrow">Production Config · liveops/config</span>' +
            '<h3>Live Version v' + esc(state.live.version || 0) + '</h3>' +
            '<p class="muted">' + (state.live.publishedAt ? 'Last published ' + esc(fmtTime(state.live.publishedAt)) + (state.live.publishedBy ? ' by ' + esc(state.live.publishedBy) : '') : 'Not published yet') + '</p>' +
          '</div>' +
          '<div class="hero-actions">' +
            '<button type="button" class="ghost small" data-goto="missions">Edit Missions</button>' +
            '<button type="button" class="ghost small" data-goto="store">Edit Store</button>' +
            '<button type="button" class="ghost small" data-goto="offers">Edit Offers</button>' +
            '<button type="button" class="small" data-goto="publish">Publish (' + ch.length + ')</button>' +
          '</div>' +
        '</div>' +
        '<div class="stats">' +
        stat(ch.length, "Pending changes", ch.length ? "warn" : "ok") +
        stat(problems.length, problems.length ? "Problems to fix" : "Validation checks pass", problems.length ? "bad" : "ok") +
        stat(live(d.missions) + " / " + d.missions.length, "Missions active") +
        stat(live(d.offers) + " / " + d.offers.length, "Offers active") +
        stat(d.ads.kill ? "OFF" : d.ads.placements.filter(function (p) { return p.enabled; }).length, d.ads.kill ? "Ads killed" : "Ad placements on", d.ads.kill ? "bad" : "") +
        '</div>' +
        '<div class="card"><h3>Feature switches</h3><p class="muted">Toggle entire game features on or off without a new build. Takes effect after publishing.</p><div class="switch-grid" style="margin-top:14px">' +
        flags.map(function (f) { return switchRow("flags." + f[0], f[1]); }).join("") +
        switchRow("flags.continueStreakOnMiss", "Daily streak survives a missed day") +
        '</div></div>' +
        '<div class="card card-danger-tint"><h3>Emergency ads kill switch</h3><p class="muted">Immediately disables every ad in the game on next config load.</p><div style="margin-top:12px">' +
        switchRow("ads.kill", "Turn ALL ads off", true) + '</div></div>' +
        (problems.length ? '<div class="card"><h3>Problems (' + problems.length + ')</h3><ul class="problems">' + problems.slice(0, 12).map(function (p) { return "<li>" + esc(p) + "</li>"; }).join("") + '</ul></div>' : "");
    },

    missions: function () {
      return itemList("missions", {
        title: "Missions",
        singular: "mission",
        searchable: true,
        hint: "Click any mission card or Edit to change its goal, rewards, or schedule. Keep IDs stable once live.",
        template: { id: "mission_new", enabled: true, startsAt: "", endsAt: "", goal: "Win 1 battle", type: "daily", stat: "wins", target: 1, difficulty: "easy", coinReward: 100, gemReward: 0, chest: "", adDouble: false },
        titleOf: function (m) { return m.goal || m.id || "New mission"; },
        chipsOf: function (m) {
          var c = [chip(m.type), chip(m.difficulty), chip(m.id)];
          if (m.coinReward) c.push(chip(m.coinReward + " coins", "gold"));
          if (m.gemReward) c.push(chip(m.gemReward + " gems", "blue"));
          if (m.chest) c.push(chip(m.chest, "purple"));
          if (m.adDouble) c.push(chip("2x ad", "green"));
          return c;
        },
        groups: [
          {
            title: "Goal & Identity",
            fields: [
              { key: "id", label: "Mission ID" },
              { key: "goal", label: "Goal text", span: 2 },
              { key: "type", label: "Type", type: "select", options: ENUMS.missionType },
              { key: "stat", label: "Tracked stat", type: "select", options: ENUMS.stat },
              { key: "target", label: "Target count", type: "number" },
              { key: "difficulty", label: "Difficulty", type: "select", options: ENUMS.difficulty }
            ]
          },
          {
            title: "Rewards",
            fields: [
              { key: "coinReward", label: "Coins", type: "number" },
              { key: "gemReward", label: "Gems", type: "number" },
              { key: "chest", label: "Chest", type: "select", options: ["", "Silver Chest", "Gold Chest"] },
              { key: "adDouble", label: "Ad doubles reward", type: "switch" }
            ]
          },
          { title: "Schedule", fields: SCHED_FIELDS }
        ]
      });
    },

    store: function () {
      var cardIds = cardOptions("army", true);
      var tabs = [
        ["all", "All sections"],
        ["dailyOffers", "Daily (" + state.draft.store.dailyOffers.length + "/3)"],
        ["cardOffers", "Cards (" + state.draft.store.cardOffers.length + "/3)"],
        ["coinPacks", "Coins (" + state.draft.store.coinPacks.length + "/3)"],
        ["gemPacks", "Gems (" + state.draft.store.gemPacks.length + "/3)"]
      ];
      var tabBar = '<div class="subtabs">' + tabs.map(function (t) {
        return '<button type="button" class="subtab' + (state.storeTab === t[0] ? ' active' : '') + '" data-store-tab="' + t[0] + '">' + esc(t[1]) + '</button>';
      }).join("") + '</div>';

      var show = function (k) { return state.storeTab === "all" || state.storeTab === k; };

      var refreshCard = state.storeTab === "all"
        ? '<div class="card"><h3>Store refresh</h3><div class="grid" style="margin-top:10px">' + field("Hours between daily refreshes", inp("store.refreshHours", "number")) + '</div></div>'
        : "";

      var daily = show("dailyOffers") ? itemList("store.dailyOffers", {
        title: "Daily offers", singular: "daily offer", max: 3,
        hint: "One purchase each per refresh. Watch ad gives the item free, up to the ad cap.",
        template: { id: "daily_new", enabled: true, startsAt: "", endsAt: "", title: "Silver Chest", kind: "silverChest", amount: 1, gemPrice: 250, adUnlock: false, adPlacement: "store_item", adDailyCap: 1 },
        titleOf: function (it) { return it.title || it.id; },
        chipsOf: function (it) {
          var c = [chip(it.kind === "coins" ? (it.amount + " coins") : it.kind, it.kind === "coins" ? "gold" : "purple"), chip(it.gemPrice + " gems", "blue")];
          if (it.adUnlock) c.push(chip("Ad unlock", "green"));
          return c;
        },
        groups: [
          { title: "Item & Pricing", fields: [
            { key: "id", label: "ID" }, { key: "title", label: "Title" },
            { key: "kind", label: "Item type", type: "select", options: ENUMS.dailyKind, labels: ["Silver chest", "Gold chest", "Coins"] },
            { key: "amount", label: "Amount (if coins)", type: "number" },
            { key: "gemPrice", label: "Gem price", type: "number" }
          ]},
          { title: "Ad Unlock", fields: AD_FIELDS },
          { title: "Schedule", fields: SCHED_FIELDS }
        ]
      }) : "";

      var cards = show("cardOffers") ? itemList("store.cardOffers", {
        title: "Card offers", singular: "card offer", max: 3,
        hint: "Unlocks unowned cards or sells copies for owned cards. Locked cards never rotate in.",
        template: { id: "card_new", enabled: true, startsAt: "", endsAt: "", cardId: "", copies: 3, unlockPrice: 500, copiesPrice: 300, adUnlock: false, adPlacement: "store_card", adDailyCap: 1 },
        titleOf: function (it) { return cardName(it.cardId) + " (" + it.copies + "x)"; },
        chipsOf: function (it) {
          var c = [chip(it.id), chip("Unlock: " + it.unlockPrice + " gems", "blue"), chip("Copies: " + it.copiesPrice + " gems", "blue")];
          if (it.adUnlock) c.push(chip("Ad unlock", "green"));
          return c;
        },
        groups: [
          { title: "Card & Pricing", fields: [
            { key: "id", label: "ID" },
            { key: "cardId", label: "Card", type: "select", options: cardIds.ids, labels: cardIds.labels },
            { key: "copies", label: "Copies", type: "number" },
            { key: "unlockPrice", label: "Price if not owned", type: "number" },
            { key: "copiesPrice", label: "Price if owned", type: "number" }
          ]},
          { title: "Ad Unlock", fields: AD_FIELDS },
          { title: "Schedule", fields: SCHED_FIELDS }
        ]
      }) : "";

      var coins = show("coinPacks") ? itemList("store.coinPacks", {
        title: "Coin packs", singular: "coin pack", max: 3,
        template: { id: "coins_new", enabled: true, startsAt: "", endsAt: "", amount: 5000, gemPrice: 100, badge: "", adUnlock: false, adPlacement: "store_item", adDailyCap: 1 },
        titleOf: function (it) { return (it.amount || 0).toLocaleString() + " Coins"; },
        chipsOf: function (it) { var c = [chip(it.gemPrice + " gems", "blue")]; if (it.badge) c.push(chip(it.badge, "gold")); if (it.adUnlock) c.push(chip("Ad unlock", "green")); return c; },
        groups: [
          { title: "Pack & Pricing", fields: [
            { key: "id", label: "ID" }, { key: "amount", label: "Coins", type: "number" },
            { key: "gemPrice", label: "Gem price", type: "number" }, { key: "badge", label: "Badge" }
          ]},
          { title: "Ad Unlock", fields: AD_FIELDS },
          { title: "Schedule", fields: SCHED_FIELDS }
        ]
      }) : "";

      var gems = show("gemPacks") ? itemList("store.gemPacks", {
        title: "Gem packs", singular: "gem pack", max: 3,
        hint: "Real-money packs. Pick an in-app product: the player pays that product's store price and gets the gems set here. Change the gems any time without touching the stores.",
        template: { id: "gems_new", enabled: true, startsAt: "", endsAt: "", amount: 500, productId: "", priceLabel: "", badge: "", adUnlock: false, adPlacement: "store_gems", adDailyCap: 1 },
        titleOf: function (it) { return (it.amount || 0).toLocaleString() + " Gems"; },
        chipsOf: function (it) {
          var c = [chip(it.productId ? it.productId + " · " + iapPrice(it.productId, it.priceLabel) : "No product", it.productId ? "green" : "")];
          if (it.badge) c.push(chip(it.badge, "gold")); return c;
        },
        groups: [
          { title: "Pack & Pricing", fields: [
            { key: "id", label: "ID" }, { key: "amount", label: "Gems", type: "number" },
            { key: "productId", label: "In-app product (sets the price)", type: "select", options: function () { return iapOptions().ids; }, labelsFn: function () { return iapOptions().labels; } },
            { key: "badge", label: "Badge" }
          ]},
          { title: "Ad Unlock", fields: AD_FIELDS },
          { title: "Schedule", fields: SCHED_FIELDS }
        ]
      }) : "";

      return tabBar + refreshCard + daily + cards + coins + gems;
    },

    cards: function () {
      var c = state.draft.cards;
      function picker(listKey, type, max) {
        var chosen = c[listKey];
        return '<div class="cards-pick">' + CAT.cards.filter(function (x) { return x.type === type; }).map(function (x) {
          var on = chosen.indexOf(x.id) >= 0;
          return '<button type="button" class="pick ' + x.rarity + (on ? " on" : "") + '" data-pick="' + listKey + '" data-card="' + x.id + '" data-max="' + max + '"' + ro() + '>' +
            '<span class="pick-check">' + (on ? "✓" : "") + '</span>' +
            '<span class="pick-name">' + esc(x.name) + '</span>' +
            '<small>' + x.cost + '⚡ ' + x.rarity + '</small></button>';
        }).join("") + '</div>';
      }
      var lockedIds = c.locked.map(function (l) { return l.cardId; });
      var all = cardOptions(null, false);
      return '<div class="card"><div class="card-head"><div><h3>Starting units <span class="badge-count">' + c.startingUnits.length + ' / 4</span></h3><p class="muted">New players start with these 8 cards. All other cards stay locked until earned.</p></div></div>' + picker("startingUnits", "army", 4) + '</div>' +
        '<div class="card"><div class="card-head"><div><h3>Starting powerups <span class="badge-count">' + c.startingPowerups.length + ' / 4</span></h3></div></div>' + picker("startingPowerups", "power", 4) + '</div>' +
        '<div class="card"><h3>Starting copies</h3><p class="muted">Extra copies of each starting card so the first upgrade comes sooner.</p><div class="grid" style="margin-top:10px">' + field("Copies per starting card", inp("cards.startingCopies", "number")) + '</div></div>' +
        table("cards.locked", [
          { key: "cardId", label: "Card", type: "select", options: all.ids, labels: all.labels },
          { key: "reason", label: "Unlocks from", type: "select", options: ["event", "arena", "chest", "offer"], labels: ["Event", "Arena / level", "Chests only", "Offers only"] }
        ], { cardId: (CAT.cards.filter(function (x) { return lockedIds.indexOf(x.id) < 0; })[0] || CAT.cards[0]).id, reason: "event" },
        { title: "Held back from the store", status: false, hint: "These cards never appear in the store rotation." });
    },

    daily: function () {
      return table("dailyRewards", [
        { key: "day", label: "Day", render: function (it) { return "<b>Day " + esc(it.day) + "</b>"; } },
        { key: "kind", label: "Reward", type: "select", options: ENUMS.rewardKind, labels: ["Coins", "Gems", "Chest key", "Silver chest", "Gold chest"] },
        { key: "amount", label: "Amount", type: "number" },
        { key: "bonusGems", label: "Bonus gems", type: "number" },
        { key: "label", label: "Label", cls: "w-m" }
      ], {}, { title: "7-day streak", fixed: true, status: false, hint: "The 'daily_double' ad placement lets players double the reward after claiming." }) +
        '<div class="card">' + switchRow("flags.continueStreakOnMiss", "Streak survives a missed day (off = missed day restarts at day 1)") + '</div>';
    },

    offers: function () {
      return itemList("offers", {
        title: "Offer packages", singular: "offer", searchable: true,
        hint: "Shown in the Offers row at the top of the store. Non-repeatable offers disappear after one purchase.",
        template: { id: "offer_new", enabled: true, startsAt: "", endsAt: "", title: "New Bundle", badge: "", coins: 1000, gems: 0, silverChests: 0, goldChests: 0, cards: [], priceType: "gems", gemPrice: 100, priceLabel: "", productId: "", target: "all", newPlayerDays: 0, lowCoinsBelow: 0, repeatable: false, backupCards: [] },
        titleOf: function (o) { return o.title || o.id; },
        chipsOf: function (o) {
          var c = [chip(o.id)];
          if (o.priceType === "gems") c.push(chip(o.gemPrice + " gems", "blue"));
          else if (o.priceType === "real") c.push(chip(o.productId ? o.productId + " · " + iapPrice(o.productId, o.priceLabel) : "No product", "green"));
          else c.push(chip(o.priceType, "green"));
          if (o.coins) c.push(chip(o.coins + " coins", "gold"));
          if (o.badge) c.push(chip(o.badge, "purple"));
          if (o.target !== "all") c.push(chip("Target: " + o.target));
          return c;
        },
        groups: [
          { title: "Bundle Info", fields: [
            { key: "id", label: "ID" }, { key: "title", label: "Title" }, { key: "badge", label: "Badge" },
            { key: "repeatable", label: "Repeatable", type: "switch" }
          ]},
          { title: "Contents", fields: [
            { key: "coins", label: "Coins", type: "number" }, { key: "gems", label: "Gems", type: "number" },
            { key: "silverChests", label: "Silver chests", type: "number" }, { key: "goldChests", label: "Gold chests", type: "number" }
          ]},
          { title: "Card", fields: [
            { key: "cards", label: "Main card: the one card this offer gives, with its copies", span: 3, render: function (it, base) {
              return mainCardRow(base + "cards");
            }},
            { key: "backupCards", label: "Backups 1–7: tried in order when the main card doesn't fit (it must be unlocked by trophies and not owned yet). If none fits, the offer shows without a card.", span: 3, render: function (it, base) {
              return cardRows(base + "backupCards", 7);
            }}
          ]},
          { title: "Pricing & Targeting", fields: [
            { key: "priceType", label: "Paid with", type: "select", options: ENUMS.priceType, labels: ["Gems", "Real money", "Watch ad", "Free"] },
            { key: "gemPrice", label: "Gem price (if gems)", type: "number" },
            { key: "productId", label: "In-app product (if real money)", type: "select", options: function () { return iapOptions().ids; }, labelsFn: function () { return iapOptions().labels; } },
            { key: "target", label: "Who sees it", type: "select", options: ENUMS.target, labels: ["Everyone", "New players", "Low on coins"] },
            { key: "newPlayerDays", label: "New = first N days", type: "number" }, { key: "lowCoinsBelow", label: "Low = coins below", type: "number" }
          ]},
          { title: "Schedule", fields: SCHED_FIELDS }
        ]
      }) + '<datalist id="cardIds">' + CAT.cards.map(function (c) { return '<option value="' + c.id + ':1">' + esc(c.name) + '</option>'; }).join("") + '</datalist>';
    },

    iap: function () {
      var d = state.draft;
      var intro = '<div class="card"><div class="card-head"><div><h3>Real-money purchases</h3>' +
        '<p class="muted">Create each product <b>once</b> as a <b>Consumable</b> in App Store Connect and Google Play Console, with the same ID in both stores if you can. ' +
        'Its price is set in the store. Gem packs and offers pick a product here, so you can change gems, bundle contents, or which product an item uses, then publish. No new build and no new store product. ' +
        'You only need a new store product for a new price point.</p></div></div>' +
        '<div class="grid" style="margin-top:10px">' + switchRow("iap.enabled", "Real-money purchases on (off = real-money gem packs and offers are hidden)", true) + '</div></div>';
      var list = itemList("iap.products", {
        title: "Store products", singular: "product", searchable: true,
        hint: "The game shows the price from the player's store, in their currency. The fallback price shows only until the store answers.",
        template: { id: "product_new", enabled: true, iosId: "com.kingsofsiege.", androidId: "com.kingsofsiege.", fallbackPrice: "$0.99", note: "" },
        titleOf: function (p) { return p.id; },
        chipsOf: function (p) {
          var used = iapUsedBy(p.id);
          var c = [chip(p.fallbackPrice || "?", "green"), chip("iOS: " + (p.iosId || "missing"), p.iosId ? "blue" : "")];
          c.push(chip("Android: " + (p.androidId || p.iosId || "missing"), (p.androidId || p.iosId) ? "blue" : ""));
          c.push(chip(used.length ? "Used by " + used.length : "Not used", used.length ? "gold" : ""));
          return c;
        },
        groups: [
          { title: "Product", fields: [
            { key: "id", label: "Key (used by packs and offers)" },
            { key: "fallbackPrice", label: "Fallback price (store price wins)" },
            { key: "iosId", label: "App Store product ID" },
            { key: "androidId", label: "Google Play product ID (empty = same as iOS)" },
            { key: "note", label: "Note (what it's for)", span: 2 },
            { key: "used", label: "Used by", span: 2, render: function (p) { var u = iapUsedBy(p.id); return '<div class="muted">' + (u.length ? esc(u.join(", ")) : "Nothing uses this product yet.") + '</div>'; } }
          ]}
        ],
        status: false
      });
      var ids = d.iap.products.filter(function (p) { return p.enabled !== false; });
      var checklist = '<div class="card"><h3>Store checklist</h3><p class="muted">Each of these must exist as a Consumable and be approved / active in the store before players can buy it.</p>' +
        '<div class="table-wrap"><table><thead><tr><th>Key</th><th>App Store ID</th><th>Google Play ID</th><th>Price</th></tr></thead><tbody>' +
        (ids.map(function (p) { return '<tr><td data-label="Key"><b>' + esc(p.id) + '</b></td><td data-label="App Store ID"><code>' + esc(p.iosId) + '</code></td><td data-label="Google Play ID"><code>' + esc(p.androidId || p.iosId) + '</code></td><td data-label="Price">' + esc(p.fallbackPrice) + '</td></tr>'; }).join("") ||
         '<tr><td class="empty" colspan="4">No products yet</td></tr>') + '</tbody></table></div></div>';
      return intro + list + checklist;
    },

    ads: function () {
      var n = "ads.network.";
      return '<div class="card"><h3>Master settings</h3><div class="switch-grid" style="margin-top:12px">' +
        switchRow("ads.kill", "Kill switch: all ads off", true) +
        switchRow("ads.testMode", "Test mode (test ads only)") +
        field("Seconds between any two ads", inp("ads.globalCooldownSec", "number")) + '</div></div>' +
        '<div class="card"><h3>Ad network</h3><p class="muted">With provider "none", the game shows a built-in test ad so every placement can be tried before an SDK is added.</p><div class="grid" style="margin-top:12px">' +
        field("Provider", sel(n + "provider", ENUMS.provider, ["None (built-in test ad)", "Unity Ads", "Google AdMob"])) +
        field("Android app / game ID", inp(n + "androidAppId", "text")) + field("iOS app / game ID", inp(n + "iosAppId", "text")) +
        field("Android rewarded unit ID", inp(n + "androidRewardedUnit", "text")) + field("iOS rewarded unit ID", inp(n + "iosRewardedUnit", "text")) +
        '</div></div>' +
        itemList("ads.placements", {
          title: "Ad placements", singular: "placement", status: false,
          hint: "Game placements: store_item, store_card, store_gems, mission_double, daily_double, offer_unlock.",
          template: { id: "placement_new", enabled: true, label: "New placement", where: "store", cooldownMin: 5, dailyCap: 5 },
          titleOf: function (p) { return p.label || p.id; },
          chipsOf: function (p) { return [chip(p.id), chip(p.where, "blue"), chip(p.cooldownMin + "m cooldown"), chip(p.dailyCap + "/day", "gold"), chip(usedBy(p.id))]; },
          groups: [
            { fields: [
              { key: "id", label: "Placement ID" }, { key: "label", label: "Display name" },
              { key: "where", label: "Area", type: "select", options: ["store", "missions", "dailyRewards", "offers", "other"] },
              { key: "cooldownMin", label: "Cooldown (min)", type: "number" },
              { key: "dailyCap", label: "Max per day", type: "number" }
            ]}
          ]
        });
    },

    publish: function () {
      var ch = changes(), problems = VALIDATE(state.draft);
      var list = ch.length ? '<div class="diff">' + ch.map(function (c) { return '<div class="' + c[0] + '">' + (c[0] === "add" ? "+ " : c[0] === "del" ? "− " : "~ ") + esc(c[1]) + ": " + esc(c[2]) + '</div>'; }).join("") + '</div>' : '<p class="muted">The draft matches the live config. Nothing to publish.</p>';
      var canPub = can("publisher") && ch.length && !problems.length;
      return '<div class="card"><h3>' + ch.length + ' change' + (ch.length === 1 ? "" : "s") + ' since v' + esc(state.live.version) + '</h3>' + list + '</div>' +
        '<div class="card"><h3>Validation</h3>' + (problems.length ? '<ul class="problems">' + problems.map(function (p) { return "<li>" + esc(p) + "</li>"; }).join("") + '</ul>' : '<p style="color:var(--green);margin:0;font-weight:600">✓ All checks passed.</p>') + '</div>' +
        '<div class="card"><h3>Publish</h3><div class="grid" style="margin-top:10px">' + field("Release note (what and why)", '<input id="pubNote" placeholder="e.g. Weekend coin sale"' + (can("publisher") ? "" : " disabled") + '>') + '</div>' +
        '<div class="row-actions" style="margin-top:14px"><button type="button" id="publishBtn"' + (canPub ? "" : " disabled") + '>Publish to game</button>' +
        '<button type="button" class="ghost" id="discardBtn"' + (can("editor") && ch.length ? "" : " disabled") + '>Discard draft changes</button>' +
        '<button type="button" class="ghost" id="exportBtn">Download draft JSON</button>' +
        (can("editor") ? '<label class="btn-file ghost"><input type="file" id="importFile" accept="application/json" hidden>Import JSON</label>' : "") +
        '</div>' + (can("publisher") ? "" : '<p class="muted" style="margin-top:10px">Your role can\'t publish. Ask a publisher or admin.</p>') + '</div>';
    },

    history: function () { return '<div class="card" id="historyCard"><p class="muted">Loading...</p></div>'; },
    audit: function () { return '<div class="card" id="auditCard"><p class="muted">Loading...</p></div>'; },
    account: function () {
      var me = state.me || {};
      return '<div class="card"><h3>Your account</h3><p class="muted" style="margin-top:6px">Signed in as <b>' + esc(me.email || "") + '</b> <span class="role">' + esc(me.role || "") + '</span></p>' +
        '<p class="muted" style="margin-top:8px">Accounts and roles are managed in the Firebase console. You can also email yourself a password reset link.</p>' +
        '<div style="margin-top:14px"><button type="button" id="pwSave">Email me a reset link</button></div></div>';
    }
  };
  function stat(v, label, tone) {
    return '<div class="stat' + (tone ? ' tone-' + tone : '') + '"><b>' + esc(v) + '</b><span>' + esc(label) + '</span></div>';
  }
  function usedBy(pid) {
    var d = state.draft, n = 0;
    ["dailyOffers", "cardOffers", "coinPacks", "gemPacks"].forEach(function (k) { d.store[k].forEach(function (it) { if (it.adUnlock && it.adPlacement === pid) n++; }); });
    var extra = { mission_double: d.missions.filter(function (m) { return m.adDouble; }).length + " missions", daily_double: "daily claim", offer_unlock: d.offers.filter(function (o) { return o.priceType === "ad"; }).length + " offers" }[pid];
    return extra ? extra : n ? n + " store items" : "unused";
  }

  // Async page content
  var AFTER = {
    history: function () {
      B.history().then(function (list) {
        $("#historyCard").innerHTML = '<div class="table-wrap"><table><thead><tr><th>Version</th><th>Published</th><th>By</th><th>Note</th><th></th></tr></thead><tbody>' +
          list.map(function (h) {
            var isLive = h.version === state.live.version;
            return '<tr><td data-label="Version"><b>v' + h.version + '</b>' + (isLive ? ' <span class="status on">Live</span>' : "") + '</td><td data-label="Published">' + esc(fmtTime(h.publishedAt)) + '</td><td data-label="By">' + esc(h.publishedBy) + '</td><td data-label="Note">' + esc(h.note) + '</td><td class="actions" data-label="Actions">' +
              (!isLive && can("publisher") ? '<button type="button" class="ghost small" data-revert="' + h.version + '">Revert to this</button>' : "") + '</td></tr>';
          }).join("") + '</tbody></table></div>';
      }).catch(function (e) { $("#historyCard").textContent = e.message; });
    },
    audit: function () {
      B.auditLog().then(function (list) {
        $("#auditCard").innerHTML = '<div class="table-wrap"><table><thead><tr><th>When</th><th>Who</th><th>Action</th><th>Detail</th></tr></thead><tbody>' +
          list.map(function (a) { return '<tr><td data-label="When">' + esc(fmtTime(a.at)) + '</td><td data-label="Who">' + esc(a.user) + '</td><td data-label="Action">' + esc(a.action) + '</td><td data-label="Detail">' + esc(a.detail) + '</td></tr>'; }).join("") + '</tbody></table></div>';
      }).catch(function (e) { $("#auditCard").textContent = e.message; });
    }
  };

  // ------------------------------------------------------------------ rendering
  function renderChrome() {
    var ch = changes().length;
    $("#liveState").textContent = "Live v" + (state.live ? state.live.version : 0);
    var pubBtn = $("#goPublish");
    pubBtn.textContent = ch ? "Publish (" + ch + ")" : "Review & publish";
    pubBtn.className = ch ? "btn-publish-nav has-changes" : "btn-publish-nav ghost";
    $("#nav").innerHTML = (function () {
      var html = "", group = "";
      PAGES.forEach(function (p) {
        if (p.role && !can(p.role)) return;
        if (p.group !== group) { group = p.group; html += '<div class="group">' + esc(group) + '</div>'; }
        var badge = p.id === "publish" && ch ? '<span class="count">' + ch + '</span>' : "";
        html += '<button type="button" data-page="' + p.id + '" class="' + (state.page === p.id ? "active" : "") + '"><span class="nav-label"><span class="nav-ico">' + (ICONS[p.id] || "") + '</span>' + esc(p.title) + '</span>' + badge + '</button>';
      });
      return html;
    })();
  }
  function render() {
    var p = PAGES.filter(function (x) { return x.id === state.page; })[0] || PAGES[0];
    if (p.role && !can(p.role)) { state.page = "overview"; p = PAGES[0]; }
    $("#pageTitle").textContent = p.title;
    $("#pageHint").textContent = p.hint + (can("editor") ? "" : " (read only)");
    var scrollY = window.scrollY;
    $("#page").innerHTML = RENDER[p.id]();
    window.scrollTo(0, scrollY);
    if (AFTER[p.id]) AFTER[p.id]();
    renderChrome();
    if (!$("#saveState").textContent) setSaveState("ok", "Saved");
  }

  // ------------------------------------------------------------------ mobile drawer
  function setMenu(open) {
    var sb = $("#sidebar"), bd = $("#drawerBackdrop");
    if (!sb || !bd) return;
    sb.classList.toggle("open", open);
    bd.classList.toggle("hidden", !open);
    document.body.classList.toggle("menu-open", open);
  }
  $("#menuBtn") && $("#menuBtn").addEventListener("click", function () { setMenu(true); });
  $("#closeMenuBtn") && $("#closeMenuBtn").addEventListener("click", function () { setMenu(false); });
  $("#drawerBackdrop") && $("#drawerBackdrop").addEventListener("click", function () { setMenu(false); });
  document.addEventListener("keydown", function (e) { if (e.key === "Escape") setMenu(false); });

  // ------------------------------------------------------------------ events
  $("#nav").addEventListener("click", function (e) {
    var b = e.target.closest("button[data-page]"); if (!b) return;
    state.page = b.dataset.page; setMenu(false); render(); window.scrollTo(0, 0);
  });
  $("#goPublish").addEventListener("click", function () { state.page = "publish"; setMenu(false); render(); window.scrollTo(0, 0); });

  $("#page").addEventListener("input", function (e) {
    var t = e.target;
    if (t.dataset.search !== undefined) {
      var lp = t.dataset.search, pos = t.selectionStart;
      state.search[lp] = t.value;
      render();
      var inpEl = document.querySelector('input[data-search="' + lp + '"]');
      if (inpEl) { inpEl.focus(); inpEl.setSelectionRange(pos, pos); }
    }
  });

  $("#page").addEventListener("change", function (e) {
    var t = e.target, path = t.dataset.path;
    if (t.id === "importFile") return importFile(t.files[0]);
    if (!path || !can("editor")) return;
    var v;
    switch (t.dataset.type) {
      case "bool": v = t.checked; break;
      case "number": v = t.value === "" ? 0 : Math.max(0, Math.round(Number(t.value))); break;
      case "datetime": v = t.value ? new Date(t.value).toISOString() : ""; break;
      case "cardlist":
        v = t.value.split(",").map(function (s) { return s.trim(); }).filter(Boolean).map(function (s) {
          var p = s.split(":"); return { cardId: p[0].trim(), copies: Math.max(1, parseInt(p[1], 10) || 1) };
        });
        break;
      default: v = t.value.trim();
    }
    setPath(state.draft, path, v);
    changed(path.replace(/\.(\d+)\./g, function (m, i) { return "[" + i + "]."; }) + " = " + JSON.stringify(v).slice(0, 60));
    if (t.dataset.type === "text" && t.tagName === "INPUT" || t.dataset.type === "number" || t.dataset.type === "cardlist") renderChrome();
    else render();
  });

  $("#page").addEventListener("click", function (e) {
    // Never toggle accordion when clicking the inline On/Off switch
    if (e.target.closest(".switch")) return;

    // Clicking Edit/Done button or anywhere on the item card header expands/collapses it
    var tog = e.target.closest("[data-toggle]");
    if (tog) {
      var k = tog.dataset.toggle;
      state.expanded[k] = !state.expanded[k];
      return render();
    }

    var t = e.target.closest("button"); if (!t) return;
    var d = t.dataset;
    if (d.goto) { state.page = d.goto; render(); window.scrollTo(0, 0); return; }
    if (d.storeTab) { state.storeTab = d.storeTab; return render(); }
    if (d.expandAll) {
      var arrAll = getPath(state.draft, d.expandAll) || [];
      arrAll.forEach(function (_, idx) { state.expanded[d.expandAll + ":" + idx] = true; });
      return render();
    }
    if (d.collapseAll) {
      var arrCol = getPath(state.draft, d.collapseAll) || [];
      arrCol.forEach(function (_, idx) { delete state.expanded[d.collapseAll + ":" + idx]; });
      return render();
    }
    if (d.add !== undefined) {
      var list = getPath(state.draft, d.add); var item = JSON.parse(d.tpl);
      if (item.id) { var base = item.id, n = 2; while (list.some(function (x) { return x.id === item.id; })) item.id = base + "_" + n++; }
      list.push(item);
      state.expanded[d.add + ":" + (list.length - 1)] = true;
      changed("Added " + (item.id || item.cardId || "item") + " to " + d.add); return render();
    }
    if (d.del !== undefined) {
      var l = getPath(state.draft, d.list), it = l[+d.i];
      if (!confirm("Delete " + (it.id || it.cardId || "this item") + "?")) return;
      l.splice(+d.i, 1); delete state.expanded[d.list + ":" + d.i];
      changed("Deleted " + (it.id || it.cardId) + " from " + d.list); return render();
    }
    if (d.dup !== undefined) {
      var l2 = getPath(state.draft, d.list), copy = clone(l2[+d.i]);
      if (copy.id) { var b2 = copy.id + "_copy", k2 = 2; copy.id = b2; while (l2.some(function (x) { return x.id === copy.id; })) copy.id = b2 + k2++; }
      l2.splice(+d.i + 1, 0, copy);
      state.expanded[d.list + ":" + (+d.i + 1)] = true;
      changed("Copied " + copy.id); return render();
    }
    if (d.move !== undefined) {
      var l3 = getPath(state.draft, d.list), i = +d.i, j = i + +d.move;
      if (j < 0 || j >= l3.length) return;
      var tmp = l3[i]; l3[i] = l3[j]; l3[j] = tmp;
      var kA = d.list + ":" + i, kB = d.list + ":" + j, tmpExp = !!state.expanded[kA];
      state.expanded[kA] = !!state.expanded[kB]; state.expanded[kB] = tmpExp;
      if (d.list === "dailyRewards") l3.forEach(function (x, n) { x.day = n + 1; });
      changed("Reordered " + d.list); return render();
    }
    if (d.pick) {
      var arr = state.draft.cards[d.pick], at = arr.indexOf(d.card);
      if (at >= 0) arr.splice(at, 1);
      else if (arr.length >= +d.max) return toast("Already " + d.max + " cards. Remove one first.", true);
      else arr.push(d.card);
      changed((at >= 0 ? "Removed " : "Added ") + d.card + " " + d.pick); return render();
    }
    if (d.revert) {
      if (!confirm("Publish v" + d.revert + " again as a new version? The game picks it up on its next load.")) return;
      flush().then(function () { return B.revert(+d.revert); })
        .then(function (r) { toast("Reverted. Live is now v" + r.version); return loadAll(); })
        .catch(function (err) { toast(err.message, true); });
      return;
    }
    switch (t.id) {
      case "publishBtn":
        if (!confirm("Publish these changes to the game now?")) return;
        flush().then(function () { return B.publish(state.rev, $("#pubNote").value); })
          .then(function (r) { toast("Published v" + r.version + ". Players get it on their next load."); return loadAll(); })
          .catch(function (err) { toast(err.message, true); if (err.body && err.body.problems) render(); });
        return;
      case "discardBtn":
        if (!confirm("Throw away all draft changes and go back to live v" + state.live.version + "?")) return;
        flush().then(function () { return B.resetDraft(); })
          .then(function (r) { state.draft = r.config; state.rev = r.rev; normalize(state.draft); toast("Draft reset to live"); render(); })
          .catch(function (err) { toast(err.message, true); });
        return;
      case "exportBtn": return download("liveops-draft.json", JSON.stringify(state.draft, null, 2));
      case "pwSave":
        B.resetPassword(state.me.email).then(function () { toast("Reset email sent to " + state.me.email); })
          .catch(function (err) { toast(err.message, true); });
        return;
    }
  });

  function flush() {
    if (state.dirtyTimer) return save();
    if (state.saving) return state.saving;
    return Promise.resolve();
  }
  function importFile(f) {
    if (!f) return;
    f.text().then(function (txt) {
      var j = JSON.parse(txt);
      if (!j || typeof j !== "object" || !j.store) throw new Error("This doesn't look like a Kings of Siege config");
      state.draft = j; normalize(state.draft); changed("Imported " + f.name); render(); toast("Imported into the draft. Review, then publish.");
    }).catch(function (err) { toast("Import failed: " + err.message, true); });
  }
  function download(name, text) {
    var a = document.createElement("a");
    a.href = URL.createObjectURL(new Blob([text], { type: "application/json" }));
    a.download = name; document.body.appendChild(a); a.click(); a.remove();
    setTimeout(function () { URL.revokeObjectURL(a.href); }, 1000);
  }
  window.addEventListener("beforeunload", function (e) { if (state.dirtyTimer || state.saving) { e.preventDefault(); e.returnValue = ""; } });

  // ------------------------------------------------------------------ boot
  try {
    B.onAuth(function (u) {
      if (u) { if (!state.me) start(); }
      else signOut(false);
    });
  } catch (err) {
    $("#login").classList.remove("hidden");
    $("#loginMsg").textContent = err.message;
  }
})();
