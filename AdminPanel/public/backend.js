/* Kings of Siege Live Ops: Firebase data layer for the admin panel.
   Replaces the old Node API. Uses Firebase Auth (email + password) and Firestore.
   Read budget: each page load reads the draft and live docs once; history and audit are
   read only when their page opens (capped at 30 and 100 rows). Nothing listens live. */
(function (root) {
  "use strict";

  var ROLES = ["viewer", "editor", "publisher", "admin"];
  var DOC_LIVE = "liveops/config", DOC_DRAFT = "liveops/draft";
  var app = null, auth = null, db = null;
  var roleCache = null; // { uid, role, email }

  function err(msg, status) { var e = new Error(msg); e.status = status || 0; return e; }
  function fail(e) {
    if (e && e.code === "permission-denied") return err("Your account is not allowed to do this.", 403);
    if (e && e.code && /auth\//.test(e.code)) return err(friendlyAuth(e.code), 401);
    return e instanceof Error ? e : err(String(e));
  }
  function friendlyAuth(code) {
    return {
      "auth/invalid-credential": "Email or password is wrong.",
      "auth/wrong-password": "Email or password is wrong.",
      "auth/user-not-found": "Email or password is wrong.",
      "auth/invalid-email": "That email address is not valid.",
      "auth/too-many-requests": "Too many attempts. Wait a few minutes and try again.",
      "auth/network-request-failed": "No connection. Check the internet and try again."
    }[code] || "Sign-in failed.";
  }

  function init() {
    var cfg = root.KOS_FIREBASE_CONFIG;
    if (!cfg || !cfg.apiKey || /PASTE/.test(cfg.apiKey)) throw err("Set your Firebase web config in public/firebase-config.js first.");
    if (!root.firebase) throw err("Firebase SDK did not load. Check your internet connection.");
    app = root.firebase.apps.length ? root.firebase.app() : root.firebase.initializeApp(cfg);
    auth = root.firebase.auth(app);
    db = root.firebase.firestore(app);
    // Offline cache: panel reads hit the local cache when the network is down.
    db.enablePersistence && db.enablePersistence({ synchronizeTabs: true }).catch(function () {});
  }

  function ensure() { if (!app) init(); }

  var KOS = {
    ROLES: ROLES,
    isSignedIn: function () { return !!(auth && auth.currentUser); },

    onAuth: function (cb) { ensure(); return auth.onAuthStateChanged(cb); },

    signIn: function (email, pass) {
      ensure();
      return auth.signInWithEmailAndPassword(email, pass).catch(function (e) { throw fail(e); });
    },
    signOut: function () { ensure(); roleCache = null; return auth.signOut(); },
    resetPassword: function (email) {
      ensure();
      return auth.sendPasswordResetEmail(email).catch(function (e) { throw fail(e); });
    },

    // Role comes from admins/{uid}. Accounts without that doc are signed out right away.
    me: function () {
      ensure();
      var u = auth.currentUser;
      if (!u) return Promise.reject(err("Sign in required", 401));
      if (roleCache && roleCache.uid === u.uid) return Promise.resolve(roleCache);
      return db.collection("admins").doc(u.uid).get().then(function (snap) {
        var role = snap.exists ? snap.data().role : null;
        if (ROLES.indexOf(role) < 0) throw err("This account is not an admin of Kings of Siege.", 403);
        roleCache = { uid: u.uid, email: u.email, role: role };
        return roleCache;
      }).catch(function (e) { throw fail(e); });
    },

    // Reads the live config. Returns { config, version, publishedAt, publishedBy }.
    loadLive: function () {
      return db.doc(DOC_LIVE).get().then(function (snap) {
        if (!snap.exists) return { config: null, version: 0 };
        var d = snap.data();
        var cfg = JSON.parse(d.json);
        cfg.version = d.version || cfg.version || 0;
        return cfg;
      }).catch(function (e) { throw fail(e); });
    },

    // Reads the draft. Returns { config, rev, by, at }.
    loadDraft: function () {
      return db.doc(DOC_DRAFT).get().then(function (snap) {
        if (!snap.exists) return { config: null, rev: 0, by: "", at: "" };
        var d = snap.data();
        return { config: JSON.parse(d.json), rev: d.rev || 0, by: d.by || "", at: d.at || "" };
      }).catch(function (e) { throw fail(e); });
    },

    // Optimistic lock: refuses when someone else saved since `rev` was read.
    saveDraft: function (config, rev, summary) {
      var me = roleCache ? roleCache.email : "";
      return db.runTransaction(function (tx) {
        return tx.get(db.doc(DOC_DRAFT)).then(function (snap) {
          var cur = snap.exists ? (snap.data().rev || 0) : 0;
          if (cur !== rev) {
            var by = snap.exists ? snap.data().by : "";
            var e = err("The draft was changed by " + by + " since you loaded it. Reload to get their changes.", 409);
            throw e;
          }
          var next = { json: JSON.stringify(config), rev: cur + 1, by: me, at: new Date().toISOString() };
          tx.set(db.doc(DOC_DRAFT), next);
          return next;
        });
      }).then(function (next) {
        KOS.audit("draft.save", String(summary || "").slice(0, 300));
        return { rev: next.rev };
      }).catch(function (e) { throw e.status ? e : fail(e); });
    },

    // Publishes the draft as the next version. Writes live + history in one transaction.
    publish: function (rev, note) {
      var me = roleCache ? roleCache.email : "";
      return db.runTransaction(function (tx) {
        return Promise.all([tx.get(db.doc(DOC_DRAFT)), tx.get(db.doc(DOC_LIVE))]).then(function (s) {
          var draft = s[0], live = s[1];
          if (draft.exists && (draft.data().rev || 0) !== rev) {
            throw err("The draft changed since you reviewed it. Reload and check the changes before publishing.", 409);
          }
          var cfg = JSON.parse(draft.data().json);
          var version = (live.exists ? (live.data().version || 0) : 0) + 1;
          cfg.version = version;
          cfg.publishedAt = new Date().toISOString();
          cfg.publishedBy = me;
          cfg.publishNote = String(note || "").slice(0, 300);
          var json = JSON.stringify(cfg);
          var meta = { version: version, json: json, publishedAt: cfg.publishedAt, publishedBy: me, publishNote: cfg.publishNote };
          tx.set(db.doc(DOC_LIVE), meta);
          tx.set(db.collection("liveops_history").doc("v" + version), meta);
          return version;
        });
      }).then(function (version) {
        KOS.audit("publish", "v" + version + (note ? ": " + note : ""));
        return { version: version };
      }).catch(function (e) { throw e.status ? e : fail(e); });
    },

    // Replaces the draft with the live config.
    resetDraft: function () {
      return KOS.loadLive().then(function (live) {
        return KOS.loadDraft().then(function (d) {
          var next = { json: JSON.stringify(live), rev: d.rev + 1, by: roleCache ? roleCache.email : "", at: new Date().toISOString() };
          return db.doc(DOC_DRAFT).set(next).then(function () {
            KOS.audit("draft.reset", "Draft replaced with live");
            return { config: live, rev: next.rev };
          });
        });
      }).catch(function (e) { throw fail(e); });
    },

    // Publishes an old version again as a new version.
    revert: function (version) {
      return db.collection("liveops_history").doc("v" + version).get().then(function (snap) {
        if (!snap.exists) throw err("No version " + version, 404);
        var old = JSON.parse(snap.data().json);
        return KOS.loadDraft().then(function (d) {
          var nextDraft = { json: JSON.stringify(old), rev: d.rev + 1, by: roleCache.email, at: new Date().toISOString() };
          return db.runTransaction(function (tx) {
            return tx.get(db.doc(DOC_LIVE)).then(function (live) {
              var v = (live.exists ? (live.data().version || 0) : 0) + 1;
              old.version = v; old.publishedAt = new Date().toISOString(); old.publishedBy = roleCache.email;
              old.publishNote = "Revert to v" + version;
              var meta = { version: v, json: JSON.stringify(old), publishedAt: old.publishedAt, publishedBy: old.publishedBy, publishNote: old.publishNote };
              tx.set(db.doc(DOC_LIVE), meta);
              tx.set(db.collection("liveops_history").doc("v" + v), meta);
              tx.set(db.doc(DOC_DRAFT), nextDraft);
              return v;
            });
          }).then(function (v) {
            KOS.audit("revert", "v" + version + " republished as v" + v);
            return { version: v };
          });
        });
      }).catch(function (e) { throw e.status ? e : fail(e); });
    },

    history: function () {
      return db.collection("liveops_history").orderBy("version", "desc").limit(30).get().then(function (qs) {
        return qs.docs.map(function (d) {
          var x = d.data();
          return { version: x.version, publishedAt: x.publishedAt, publishedBy: x.publishedBy, note: x.publishNote || "" };
        });
      }).catch(function (e) { throw fail(e); });
    },

    audit: function (action, detail) {
      if (!db) return Promise.resolve();
      return db.collection("liveops_audit").add({
        at: new Date().toISOString(), user: roleCache ? roleCache.email : "?", action: action, detail: detail || ""
      }).catch(function () { /* audit is best effort */ });
    },
    auditLog: function () {
      return db.collection("liveops_audit").orderBy("at", "desc").limit(100).get().then(function (qs) {
        return qs.docs.map(function (d) { return d.data(); });
      }).catch(function (e) { throw fail(e); });
    },

    // First run only: if liveops/config does not exist, copy the bundled initial config into it.
    seedIfMissing: function () {
      return db.doc(DOC_LIVE).get().then(function (snap) {
        if (snap.exists) return false;
        return fetch("initial-config.json", { cache: "no-store" }).then(function (r) { return r.json(); }).then(function (cfg) {
          var v = cfg.version || 1;
          var meta = { version: v, json: JSON.stringify(cfg), publishedAt: cfg.publishedAt || new Date().toISOString(),
            publishedBy: "seed", publishNote: "Initial copy from the old local config" };
          var draft = { json: meta.json, rev: 1, by: "seed", at: meta.publishedAt };
          var batch = db.batch();
          batch.set(db.doc(DOC_LIVE), meta);
          batch.set(db.collection("liveops_history").doc("v" + v), meta);
          batch.set(db.doc(DOC_DRAFT), draft);
          return batch.commit().then(function () { KOS.audit("seed", "Created live config v" + v + " from the initial copy"); return true; });
        });
      }).catch(function (e) { throw fail(e); });
    }
  };

  root.KOS_BACKEND = KOS;
})(window);
