/* Kings of Siege Admin Panel - phase 1
   Draft is kept in localStorage; "Publish" downloads liveops.json (GitHub commit comes in phase 2). */
(function () {
  "use strict";

  var DRAFT_KEY = "kos_admin_draft_v1";
  var PASS_KEY = "kos_admin_pass_hash_v1";
  var live = null;     // last published (loaded from liveops.json)
  var draft = null;    // working copy
  var page = "missions";

  var $ = function (s) { return document.querySelector(s); };
  function esc(v) {
    return String(v == null ? "" : v).replace(/[&<>"']/g, function (c) {
      return { "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c];
    });
  }
  function clone(o) { return JSON.parse(JSON.stringify(o)); }
  function nowIso() { return new Date().toISOString(); }

  // ---------- storage (every access guarded) ----------
  function store(key, val) {
    try { if (val === undefined) return localStorage.getItem(key); localStorage.setItem(key, val); }
    catch (e) { return null; }
    return val;
  }

  // ---------- passcode gate ----------
  async function sha256(text) {
    var buf = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(text));
    return Array.from(new Uint8Array(buf)).map(function (b) { return b.toString(16).padStart(2, "0"); }).join("");
  }
  function unlocked() { return sessionStorage.getItem("kos_admin_ok") === "1"; }

  $("#gateForm").addEventListener("submit", async function (e) {
    e.preventDefault();
    var pass = $("#gatePass").value;
    var h = await sha256(pass);
    var saved = store(PASS_KEY);
    if (!saved) {
      if (pass.length < 8) { $("#gateMsg").textContent = "Choose a passcode of at least 8 characters."; return; }
      store(PASS_KEY, h);
      $("#gateMsg").textContent = "Passcode set on this device.";
    } else if (h !== saved) {
      $("#gateMsg").textContent = "Wrong passcode.";
      return;
    }
    sessionStorage.setItem("kos_admin_ok", "1");
    showApp();
  });
  $("#lockBtn").addEventListener("click", function () {
    sessionStorage.removeItem("kos_admin_ok");
    location.reload();
  });

  function showApp() {
    $("#gate").classList.add("hidden");
    $("#app").classList.remove("hidden");
    loadData();
  }

  // ---------- data ----------
  function loadData() {
    fetch("liveops.json", { cache: "no-store" })
      .then(function (r) { return r.json(); })
      .catch(function () { return { version: 1, flags: {}, missions: [], store: { coinPacks: [], gemPacks: [], dailyOffers: [], cardPacks: [] }, cards: { starting: { units: [], powerups: [] }, copyPrices: {}, locks: {} }, dailyRewards: [], offers: [], ads: { kill: false, placements: [], networks: {} }, history: [] }; })
      .then(function (base) {
        live = base;
        var saved = store(DRAFT_KEY);
        try { draft = saved ? JSON.parse(saved) : clone(base); } catch (e) { draft = clone(base); }
        draft.history = draft.history || [];
        render();
      });
  }
  function saveDraft() {
    draft.updatedAt = nowIso();
    store(DRAFT_KEY, JSON.stringify(draft));
    render();
  }
  function log(text) {
    draft.history = draft.history || [];
    draft.history.unshift({ at: nowIso(), summary: text });
    draft.history = draft.history.slice(0, 200);
  }
  function isDirty() { return JSON.stringify(draft.missions) !== JSON.stringify(live.missions) || JSON.stringify(draft.store) !== JSON.stringify(live.store) || JSON.stringify(draft.cards) !== JSON.stringify(live.cards) || JSON.stringify(draft.dailyRewards) !== JSON.stringify(live.dailyRewards) || JSON.stringify(draft.offers) !== JSON.stringify(live.offers) || JSON.stringify(draft.ads) !== JSON.stringify(live.ads) || JSON.stringify(draft.flags) !== JSON.stringify(live.flags); }

  // ---------- field helpers ----------
  function field(label, html) { return '<div class="field"><label>' + esc(label) + '</label>' + html + '</div>'; }
  function input(type, value, attrs) { return '<input type="' + type + '" value="' + esc(value) + '" ' + (attrs || "") + '>'; }
  function check(value) { return '<input type="checkbox" ' + (value ? "checked" : "") + ' style="width:auto">'; }
  function select(options, value) {
    return '<select>' + options.map(function (o) { return '<option' + (o === value ? " selected" : "") + '>' + esc(o) + '</option>'; }).join("") + '</select>';
  }

  // ---------- generic list editor ----------
  // list: array in draft; fields: [{key,label,type,options}]; onChange logs the summary
  function listEditor(title, list, fields, newItem, path) {
    var rows = list.map(function (item, i) {
      var cells = fields.map(function (f) {
        var v = item[f.key];
        if (f.type === "check") return '<td>' + '<input type="checkbox" data-i="' + i + '" data-k="' + f.key + '" data-p="' + path + '" ' + (v ? "checked" : "") + '></td>';
        if (f.type === "select") return '<td><select data-i="' + i + '" data-k="' + f.key + '" data-p="' + path + '">' + f.options.map(function (o) { return '<option' + (o === v ? " selected" : "") + '>' + esc(o) + '</option>'; }).join("") + '</select></td>';
        return '<td><input data-i="' + i + '" data-k="' + f.key + '" data-p="' + path + '" data-t="' + (f.type || "text") + '" type="' + (f.type === "number" ? "number" : "text") + '" value="' + esc(v) + '"></td>';
      }).join("");
      return '<tr>' + cells + '<td class="item-actions"><button class="ghost" data-dup="' + i + '" data-p="' + path + '">Dup</button><button class="danger" data-del="' + i + '" data-p="' + path + '">Del</button></td></tr>';
    }).join("");
    var head = fields.map(function (f) { return '<th>' + esc(f.label) + '</th>'; }).join("");
    return '<section class="card"><div class="toolbar"><strong>' + esc(title) + ' (' + list.length + ')</strong>' +
      '<button data-add="' + path + '">+ Add</button></div>' +
      '<div style="overflow-x:auto"><table><thead><tr>' + head + '<th></th></tr></thead><tbody>' + (rows || '<tr><td class="muted">None yet</td></tr>') + '</tbody></table></div></section>';
  }
  var COMMON = [
    { key: "id", label: "ID" }, { key: "enabled", label: "On", type: "check" },
    { key: "startsAt", label: "Starts" }, { key: "endsAt", label: "Ends" }
  ];

  // ---------- pages ----------
  var PAGES = {
    missions: { title: "Missions", html: function () {
      return listEditor("Missions", draft.missions, COMMON.concat([
        { key: "goal", label: "Goal" },
        { key: "type", label: "Type", type: "select", options: ["daily", "weekly", "achievement"] },
        { key: "stat", label: "Stat", type: "select", options: ["matches", "wins", "draws", "threeStarWins", "trophiesGained", "towersDestroyed", "basesDestroyed"] },
        { key: "target", label: "Target", type: "number" },
        { key: "difficulty", label: "Difficulty", type: "select", options: ["easy", "medium", "hard"] },
        { key: "coinReward", label: "Coins", type: "number" },
        { key: "gemReward", label: "Gems", type: "number" },
        { key: "chest", label: "Chest" },
        { key: "seasonPoints", label: "Season pts", type: "number" }
      ]), newItem({ id: "mission_new", enabled: true, goal: "Win 1 battle", type: "daily", stat: "wins", target: 1, difficulty: "easy", coinReward: 100, gemReward: 0, chest: "", seasonPoints: 10 }), "missions");
    } },
    store: { title: "Store", html: function () {
      return listEditor("Coin packs", draft.store.coinPacks, COMMON.concat([{ key: "price", label: "Price (gems)", type: "number" }, { key: "amount", label: "Coins", type: "number" }, { key: "bonus", label: "Bonus %", type: "number" }, { key: "badge", label: "Badge" }, { key: "dailyLimit", label: "Daily limit", type: "number" }, { key: "adUnlock", label: "Watch-ad", type: "check" }, { key: "adCap", label: "Ad cap/day", type: "number" }]), newItem({ id: "coin_new", enabled: true, price: 100, amount: 5000, bonus: 0, badge: "", dailyLimit: 0, adUnlock: false, adCap: 3 }), "store.coinPacks") +
        listEditor("Gem packs", draft.store.gemPacks, COMMON.concat([{ key: "price", label: "Price", type: "number" }, { key: "amount", label: "Gems", type: "number" }, { key: "bonus", label: "Bonus %", type: "number" }, { key: "badge", label: "Badge" }, { key: "adUnlock", label: "Watch-ad", type: "check" }, { key: "adCap", label: "Ad cap/day", type: "number" }]), newItem({ id: "gem_new", enabled: true, price: 1, amount: 100, bonus: 0, badge: "", adUnlock: false, adCap: 3 }), "store.gemPacks") +
        listEditor("Daily offers", draft.store.dailyOffers, COMMON.concat([{ key: "price", label: "Price (gems)", type: "number" }, { key: "amount", label: "Reward", type: "number" }, { key: "dailyLimit", label: "Daily limit", type: "number" }, { key: "adUnlock", label: "Watch-ad", type: "check" }, { key: "adCap", label: "Ad cap/day", type: "number" }]), newItem({ id: "offer_new", enabled: true, price: 300, amount: 2000, dailyLimit: 1, adUnlock: false, adCap: 3 }), "store.dailyOffers") +
        listEditor("Card packs", draft.store.cardPacks, COMMON.concat([{ key: "price", label: "Price", type: "number" }, { key: "currency", label: "Currency", type: "select", options: ["coins", "gems"] }, { key: "cards", label: "Cards (csv)" }, { key: "adUnlock", label: "Watch-ad", type: "check" }, { key: "adCap", label: "Ad cap/day", type: "number" }]), newItem({ id: "pack_new", enabled: true, price: 500, currency: "coins", cards: "", adUnlock: false, adCap: 3 }), "store.cardPacks");
    } },
    cards: { title: "Cards", html: function () {
      var c = draft.cards;
      var starting = '<section class="card"><strong>Starting loadout (new saves)</strong><div class="row" style="margin-top:10px">' +
        field("Units (4, csv)", input("text", (c.starting.units || []).join(","), 'data-path="cards.starting.units" data-csv="1"')) +
        field("Basic powerups (4, csv)", input("text", (c.starting.powerups || []).join(","), 'data-path="cards.starting.powerups" data-csv="1"')) +
        '</div></section>';
      var copy = '<section class="card"><strong>Copy prices (owned cards, for upgrades)</strong><div class="row" style="margin-top:10px">' +
        field("Price per copy", input("number", c.copyPrices.perCopy || 0, 'data-path="cards.copyPrices.perCopy" data-num="1"')) +
        field("Currency", select(["coins", "gems"], c.copyPrices.currency || "coins").replace("<select", '<select data-path="cards.copyPrices.currency"')) +
        field("Copies per purchase", input("number", c.copyPrices.perPurchase || 1, 'data-path="cards.copyPrices.perPurchase" data-num="1"')) +
        field("Daily limit", input("number", c.copyPrices.dailyLimit || 0, 'data-path="cards.copyPrices.dailyLimit" data-num="1"')) +
        '</div></section>';
      return starting + copy + listEditor("Collection locks", Object.keys(c.locks).map(function (id) { return { id: id, unlock: c.locks[id] }; }), [{ key: "id", label: "Card id" }, { key: "unlock", label: "Unlock (store/chest/event/level)" }], newItem({ id: "card_id", unlock: "store" }), "cards.locksList");
    } },
    daily: { title: "Daily rewards", html: function () {
      var rows = draft.dailyRewards.map(function (d, i) {
        return '<tr><td>Day ' + (i + 1) + '</td><td>' + select(["coins", "gems", "chest", "card"], d.type).replace("<select", '<select data-day="' + i + '" data-k="type"') + '</td><td><input type="number" value="' + esc(d.amount) + '" data-day="' + i + '" data-k="amount"></td><td><input value="' + esc(d.item || "") + '" data-day="' + i + '" data-k="item" placeholder="chest or card id"></td></tr>';
      }).join("");
      return '<section class="card"><table><thead><tr><th>Day</th><th>Type</th><th>Amount</th><th>Item</th></tr></thead><tbody>' + rows + '</tbody></table>' +
        '<label style="display:flex;gap:8px;margin-top:12px"><input type="checkbox" data-flag="continueStreakOnMiss" ' + (draft.flags.continueStreakOnMiss ? "checked" : "") + ' style="width:auto"> Continue streak after a missed day</label></section>';
    } },
    offers: { title: "Offer packages", html: function () {
      return listEditor("Offer packages", draft.offers, COMMON.concat([{ key: "name", label: "Name" }, { key: "price", label: "Price", type: "number" }, { key: "contents", label: "Contents" }, { key: "repeatable", label: "Repeatable", type: "check" }, { key: "target", label: "Target", type: "select", options: ["all", "new", "lowCoins"] }]), newItem({ id: "offer_bundle", enabled: true, name: "Starter bundle", price: 99, contents: "", repeatable: false, target: "all" }), "offers");
    } },
    ads: { title: "Ads", html: function () {
      var kill = '<section class="card"><label style="display:flex;gap:8px;align-items:center"><input type="checkbox" data-kill="1" ' + (draft.ads.kill ? "checked" : "") + ' style="width:auto"> <strong>Kill switch: turn ALL ads off</strong></label></section>';
      var placements = listEditor("Placements", draft.ads.placements, COMMON.concat([{ key: "where", label: "Where", type: "select", options: ["missionReward", "storeGems", "dailyDouble", "afterMatch", "offerUnlock", "storeItem"] }, { key: "rewardType", label: "Reward", type: "select", options: ["coins", "gems", "chest", "card"] }, { key: "amount", label: "Amount", type: "number" }, { key: "cooldownMin", label: "Cooldown (min)", type: "number" }, { key: "dailyCap", label: "Daily cap", type: "number" }]), newItem({ id: "ad_new", enabled: true, where: "storeItem", rewardType: "coins", amount: 500, cooldownMin: 30, dailyCap: 3 }), "ads.placements");
      var net = draft.ads.networks;
      var networks = '<section class="card"><strong>Ad networks (IDs per platform)</strong><div class="row" style="margin-top:10px">' +
        ["android", "ios", "webgl"].map(function (p) { return field(p + " ad unit ID", input("text", (net[p] || ""), 'data-net="' + p + '"')); }).join("") +
        field("Test mode", '<input type="checkbox" data-net-test="1" ' + (net.testMode !== false ? "checked" : "") + ' style="width:auto">') +
        '</div></section>';
      return kill + placements + networks;
    } },
    publish: { title: "Publish", html: function () {
      var problems = validate(draft);
      var diff = isDirty() ? "<span class='pill'>Changed since last publish</span>" : "<span class='ok'>No changes since live</span>";
      var errs = problems.length ? '<ul class="errors">' + problems.map(function (p) { return '<li>' + esc(p) + '</li>'; }).join("") + '</ul>' : '<p class="ok">Validation passed.</p>';
      var hist = (draft.history || []).slice(0, 30).map(function (h) { return '<tr><td class="muted">' + esc(h.at) + '</td><td>' + esc(h.summary) + '</td></tr>'; }).join("");
      return '<section class="card"><strong>Draft status</strong><p>' + diff + '</p>' + errs +
        '<div class="toolbar" style="margin-top:10px"><button id="publishBtn" ' + (problems.length ? "disabled" : "") + '>Publish (download liveops.json)</button>' +
        '<button class="ghost" id="exportBtn">Export draft</button><button class="ghost danger" id="resetBtn">Discard draft</button></div></section>' +
        '<section class="card"><strong>Audit log</strong><div style="overflow-x:auto;margin-top:8px"><table><tbody>' + (hist || '<tr><td class="muted">No changes yet</td></tr>') + '</tbody></table></div></section>';
    } }
  };

  function validate(d) {
    var out = [];
    var seen = {};
    function checkList(name, list) {
      (list || []).forEach(function (it, i) {
        if (!it.id) out.push(name + " #" + (i + 1) + " has no ID");
        else if (seen[it.id]) out.push("Duplicate ID: " + it.id);
        seen[it.id] = true;
        if (it.startsAt && it.endsAt && it.endsAt <= it.startsAt) out.push(name + " " + it.id + ": end must be after start");
        ["price", "amount", "coinReward", "gemReward", "target", "amount"].forEach(function (k) {
          if (it[k] != null && it[k] !== "" && Number(it[k]) < 0) out.push(name + " " + it.id + ": " + k + " is negative");
        });
      });
    }
    checkList("Mission", d.missions);
    checkList("Coin pack", d.store.coinPacks);
    checkList("Gem pack", d.store.gemPacks);
    checkList("Daily offer", d.store.dailyOffers);
    checkList("Card pack", d.store.cardPacks);
    checkList("Offer", d.offers);
    checkList("Ad placement", d.ads.placements);
    if (d.dailyRewards.length !== 7) out.push("Daily rewards must have exactly 7 days");
    if ((d.cards.starting.units || []).length !== 4) out.push("Starting units must be exactly 4");
    if ((d.cards.starting.powerups || []).length !== 4) out.push("Starting powerups must be exactly 4");
    return out;
  }

  // ---------- rendering ----------
  function render() {
    if (!draft) return;
    document.querySelectorAll("#nav button").forEach(function (b) { b.classList.toggle("active", b.dataset.page === page); });
    $("#pageTitle").textContent = PAGES[page].title;
    $("#page").innerHTML = PAGES[page].html();
    $("#dirty").classList.toggle("hidden", !isDirty());
  }

  // ---------- event wiring (delegated) ----------
  document.querySelectorAll("#nav button").forEach(function (b) {
    b.addEventListener("click", function () { page = b.dataset.page; render(); });
  });

  $("#page").addEventListener("click", function (e) {
    var t = e.target;
    if (t.id === "publishBtn") { download("liveops.json", JSON.stringify(stripHistory(draft), null, 2)); log("Published draft (downloaded liveops.json)"); live = stripHistory(clone(draft)); saveDraft(); return; }
    if (t.id === "exportBtn") { download("liveops-draft.json", JSON.stringify(draft, null, 2)); return; }
    if (t.id === "resetBtn") { if (confirm("Discard draft and reload live config?")) { store(DRAFT_KEY, ""); draft = clone(live); saveDraft(); } return; }
    if (t.dataset.add) { addItem(t.dataset.add); return; }
    if (t.dataset.del != null && t.dataset.p) { removeItem(t.dataset.p, +t.dataset.del); return; }
    if (t.dataset.dup != null && t.dataset.p) { dupItem(t.dataset.p, +t.dataset.dup); return; }
  });

  $("#page").addEventListener("change", function (e) {
    var t = e.target;
    if (t.dataset.flag) { draft.flags[t.dataset.flag] = t.checked; log("Flag " + t.dataset.flag + " = " + t.checked); saveDraft(); return; }
    if (t.dataset.kill) { draft.ads.kill = t.checked; log("Ads kill switch = " + t.checked); saveDraft(); return; }
    if (t.dataset.netTest) { draft.ads.networks.testMode = t.checked; saveDraft(); return; }
    if (t.dataset.net) { draft.ads.networks[t.dataset.net] = t.value; log("Ad unit ID updated: " + t.dataset.net); saveDraft(); return; }
    if (t.dataset.day != null) { var d = draft.dailyRewards[+t.dataset.day]; d[t.dataset.k] = t.dataset.k === "amount" ? Number(t.value) : t.value; log("Daily day " + (+t.dataset.day + 1) + " " + t.dataset.k + " changed"); saveDraft(); return; }
    if (t.dataset.path) {
      var val = t.dataset.csv ? t.value.split(",").map(function (s) { return s.trim(); }).filter(Boolean) : (t.dataset.num ? Number(t.value) : t.value);
      setPath(draft, t.dataset.path, val); log("Changed " + t.dataset.path); saveDraft(); return;
    }
    if (t.dataset.p && t.dataset.i != null) {
      var list = getList(t.dataset.p);
      var item = list[+t.dataset.i];
      var v = t.type === "checkbox" ? t.checked : (t.dataset.t === "number" ? Number(t.value) : t.value);
      if (t.dataset.p === "cards.locksList") { delete draft.cards.locks[item.id]; item.id = t.value; }
      if (t.dataset.p === "cards.locksList" && t.dataset.k === "unlock") item.unlock = t.value;
      if (t.dataset.p === "cards.locksList") { draft.cards.locks[item.id] = item.unlock; }
      else item[t.dataset.k] = v;
      log("Edited " + (item.id || t.dataset.p) + " " + t.dataset.k); saveDraft();
    }
  });

  // ---------- helpers for lists ----------
  function setPath(obj, path, val) {
    var parts = path.split("."); var o = obj;
    for (var i = 0; i < parts.length - 1; i++) o = o[parts[i]];
    o[parts[parts.length - 1]] = val;
  }
  function getList(path) {
    if (path === "cards.locksList") return Object.keys(draft.cards.locks).map(function (id) { return { id: id, unlock: draft.cards.locks[id] }; });
    var parts = path.split("."); var o = draft;
    parts.forEach(function (p) { o = o[p]; });
    return o;
  }
  function addItem(path) {
    if (path === "cards.locksList") { draft.cards.locks["card_id_" + Date.now()] = "store"; }
    else getList(path).push(newTemplate(path));
    log("Added item to " + path); saveDraft();
  }
  function removeItem(path, i) {
    if (!confirm("Delete this item?")) return;
    if (path === "cards.locksList") { delete draft.cards.locks[getList(path)[i].id]; }
    else getList(path).splice(i, 1);
    log("Deleted item from " + path); saveDraft();
  }
  function dupItem(path, i) {
    if (path === "cards.locksList") return;
    var list = getList(path); var copy = clone(list[i]); copy.id = (copy.id || "item") + "_copy";
    list.splice(i + 1, 0, copy); log("Duplicated " + copy.id); saveDraft();
  }
  var TEMPLATES = {
    "missions": { id: "mission_new", enabled: true, goal: "Win 1 battle", type: "daily", stat: "wins", target: 1, difficulty: "easy", coinReward: 100, gemReward: 0, chest: "", seasonPoints: 10 },
    "store.coinPacks": { id: "coin_new", enabled: true, price: 100, amount: 5000, bonus: 0, badge: "", dailyLimit: 0, adUnlock: false, adCap: 3 },
    "store.gemPacks": { id: "gem_new", enabled: true, price: 1, amount: 100, bonus: 0, badge: "", adUnlock: false, adCap: 3 },
    "store.dailyOffers": { id: "offer_new", enabled: true, price: 300, amount: 2000, dailyLimit: 1, adUnlock: false, adCap: 3 },
    "store.cardPacks": { id: "pack_new", enabled: true, price: 500, currency: "coins", cards: "", adUnlock: false, adCap: 3 },
    "offers": { id: "offer_bundle", enabled: true, name: "Starter bundle", price: 99, contents: "", repeatable: false, target: "all" },
    "ads.placements": { id: "ad_new", enabled: true, where: "storeItem", rewardType: "coins", amount: 500, cooldownMin: 30, dailyCap: 3 }
  };
  function newTemplate(path) { return clone(TEMPLATES[path]); }
  function newItem(t) { return t; }
  function stripHistory(d) { var c = clone(d); delete c.history; return c; }

  function download(name, text) {
    var a = document.createElement("a");
    a.href = URL.createObjectURL(new Blob([text], { type: "application/json" }));
    a.download = name; a.click();
    setTimeout(function () { URL.revokeObjectURL(a.href); }, 1000);
  }

  $("#importBtn").addEventListener("click", function () { $("#importFile").click(); });
  $("#importFile").addEventListener("change", function (e) {
    var f = e.target.files[0]; if (!f) return;
    f.text().then(function (txt) {
      try { draft = JSON.parse(txt); draft.history = draft.history || []; log("Imported " + f.name); saveDraft(); }
      catch (err) { alert("Invalid JSON: " + err.message); }
    });
  });

  // ---------- start ----------
  if (unlocked()) showApp();
  else if (!store(PASS_KEY)) $("#gateMsg").textContent = "First run: set a passcode (8+ characters).";
})();
