#!/usr/bin/env node
/*
 * Kings of Siege Live Ops backend.
 * Zero dependencies: needs only Node.js 18 or newer.
 *
 *   node server.js            -> http://localhost:8080
 *   PORT=9000 node server.js  -> another port
 *
 * Public (for the game):  GET /liveops.json  (the published config, CORS open)
 * Admin panel:            GET /              (static files in ./public)
 * Admin API:              /api/*             (Bearer token from POST /api/login)
 *
 * Everything is stored as plain JSON files under ./data, so it can be backed up,
 * committed to git, or moved to any host (Render, Railway, a VPS) unchanged.
 */
"use strict";

const http = require("http");
const fs = require("fs");
const path = require("path");
const crypto = require("crypto");

const ROOT = __dirname;
const PUBLIC_DIR = path.join(ROOT, "public");
const DATA_DIR = process.env.KOS_DATA_DIR || path.join(ROOT, "data");
const HISTORY_DIR = path.join(DATA_DIR, "history");
const PORT = Number(process.env.PORT || 8080);
const HOST = process.env.HOST || "0.0.0.0";
const SESSION_HOURS = 12;

const FILES = {
  live: path.join(DATA_DIR, "live.json"),
  draft: path.join(DATA_DIR, "draft.json"),
  draftMeta: path.join(DATA_DIR, "draft.meta.json"),
  users: path.join(DATA_DIR, "users.json"),
  audit: path.join(DATA_DIR, "audit.jsonl"),
  seed: path.join(ROOT, "seed", "liveops.seed.json"),
  firstLogin: path.join(DATA_DIR, "FIRST_LOGIN.txt"),
};

// Role ladder. Each role can do everything the roles below it can.
const ROLES = ["viewer", "editor", "publisher", "admin"];
function roleAtLeast(role, needed) { return ROLES.indexOf(role) >= ROLES.indexOf(needed); }

// ---------------------------------------------------------------- storage
function readJson(file, fallback) {
  try { return JSON.parse(fs.readFileSync(file, "utf8")); } catch (e) { return fallback; }
}
function writeJson(file, value) {
  const tmp = file + ".tmp";
  fs.writeFileSync(tmp, JSON.stringify(value, null, 2));
  fs.renameSync(tmp, file); // atomic replace, so a crash never leaves half a file
}
function audit(user, action, detail) {
  const line = JSON.stringify({ at: new Date().toISOString(), user: user || "system", action, detail: detail || "" });
  fs.appendFileSync(FILES.audit, line + "\n");
}

function hashPassword(pass, salt) {
  salt = salt || crypto.randomBytes(16).toString("hex");
  const hash = crypto.scryptSync(pass, salt, 64).toString("hex");
  return { salt, hash };
}
function checkPassword(pass, rec) {
  const a = Buffer.from(hashPassword(pass, rec.salt).hash, "hex");
  const b = Buffer.from(rec.hash, "hex");
  return a.length === b.length && crypto.timingSafeEqual(a, b);
}

function boot() {
  fs.mkdirSync(HISTORY_DIR, { recursive: true });

  if (!fs.existsSync(FILES.live)) {
    const seed = readJson(FILES.seed, null);
    if (!seed) throw new Error("Missing seed file: " + FILES.seed);
    seed.version = 1;
    seed.publishedAt = new Date().toISOString();
    seed.publishedBy = "seed";
    writeJson(FILES.live, seed);
    writeJson(path.join(HISTORY_DIR, "v1.json"), seed);
    audit("system", "seed", "Created live config v1 from seed");
  }
  if (!fs.existsSync(FILES.draft)) writeJson(FILES.draft, readJson(FILES.live, {}));

  if (!fs.existsSync(FILES.users)) {
    const user = process.env.KOS_ADMIN_USER || "admin";
    const pass = process.env.KOS_ADMIN_PASS || crypto.randomBytes(9).toString("base64url");
    writeJson(FILES.users, { [user]: Object.assign({ role: "admin", createdAt: new Date().toISOString() }, hashPassword(pass)) });
    if (!process.env.KOS_ADMIN_PASS) {
      fs.writeFileSync(FILES.firstLogin,
        "First admin login for the Kings of Siege panel\n" +
        "User: " + user + "\nPassword: " + pass + "\n\n" +
        "Change it on the Users page after you sign in, then delete this file.\n");
    }
    console.log("\n  Created admin user '" + user + "'." +
      (process.env.KOS_ADMIN_PASS ? "" : "\n  Password: " + pass + "\n  (also saved to data/FIRST_LOGIN.txt)") + "\n");
    audit("system", "user.create", user + " (admin)");
  }
}

// ---------------------------------------------------------------- sessions
const sessions = new Map(); // token -> { user, role, expires }
function newSession(user, role) {
  const token = crypto.randomBytes(32).toString("hex");
  sessions.set(token, { user, role, expires: Date.now() + SESSION_HOURS * 3600e3 });
  return token;
}
function sessionFrom(req) {
  const h = req.headers.authorization || "";
  const token = h.startsWith("Bearer ") ? h.slice(7) : "";
  const s = sessions.get(token);
  if (!s) return null;
  if (s.expires < Date.now()) { sessions.delete(token); return null; }
  // Role may have changed since login.
  const users = readJson(FILES.users, {});
  if (!users[s.user]) { sessions.delete(token); return null; }
  s.role = users[s.user].role;
  s.token = token;
  return s;
}

// Simple login throttle: 10 failures per IP per 15 minutes.
const failures = new Map();
function tooManyFailures(ip) {
  const f = failures.get(ip);
  if (!f) return false;
  if (Date.now() - f.first > 15 * 60e3) { failures.delete(ip); return false; }
  return f.count >= 10;
}
function noteFailure(ip) {
  const f = failures.get(ip) || { count: 0, first: Date.now() };
  f.count++; failures.set(ip, f);
}

// ---------------------------------------------------------------- validation
// Shared with the panel (public/validate.js) so both sides agree.
const validate = require("./public/validate.js");

// ---------------------------------------------------------------- http helpers
function send(res, status, body, headers) {
  const isBuf = Buffer.isBuffer(body);
  const data = isBuf || typeof body === "string" ? body : JSON.stringify(body);
  res.writeHead(status, Object.assign({
    "Content-Type": isBuf || typeof body === "string" ? "text/plain; charset=utf-8" : "application/json; charset=utf-8",
    "Cache-Control": "no-store",
    "X-Content-Type-Options": "nosniff",
  }, headers || {}));
  res.end(data);
}
function readBody(req, limit) {
  return new Promise((resolve, reject) => {
    let size = 0; const chunks = [];
    req.on("data", (c) => {
      size += c.length;
      if (size > (limit || 2e6)) { reject(Object.assign(new Error("Body too large"), { status: 413 })); req.destroy(); return; }
      chunks.push(c);
    });
    req.on("end", () => {
      if (!chunks.length) return resolve({});
      try { resolve(JSON.parse(Buffer.concat(chunks).toString("utf8"))); }
      catch (e) { reject(Object.assign(new Error("Invalid JSON"), { status: 400 })); }
    });
    req.on("error", reject);
  });
}
const MIME = { ".html": "text/html; charset=utf-8", ".css": "text/css; charset=utf-8", ".js": "application/javascript; charset=utf-8", ".json": "application/json; charset=utf-8", ".png": "image/png", ".svg": "image/svg+xml", ".ico": "image/x-icon" };

function serveStatic(req, res, urlPath) {
  let rel = decodeURIComponent(urlPath.split("?")[0]);
  if (rel === "/") rel = "/index.html";
  const file = path.normalize(path.join(PUBLIC_DIR, rel));
  if (!file.startsWith(PUBLIC_DIR)) return send(res, 403, "Forbidden");
  fs.readFile(file, (err, buf) => {
    if (err) return send(res, 404, "Not found");
    res.writeHead(200, {
      "Content-Type": MIME[path.extname(file)] || "application/octet-stream",
      "Cache-Control": "no-cache",
      "X-Content-Type-Options": "nosniff",
      "X-Frame-Options": "DENY",
      "Referrer-Policy": "no-referrer",
    });
    res.end(buf);
  });
}

// The game reads this. Keep it public, cacheable, and small.
function serveLiveConfig(req, res) {
  let buf;
  try { buf = fs.readFileSync(FILES.live); } catch (e) { return send(res, 503, { error: "No live config" }); }
  const etag = '"' + crypto.createHash("sha1").update(buf).digest("hex") + '"';
  const headers = {
    "Content-Type": "application/json; charset=utf-8",
    "Access-Control-Allow-Origin": "*",
    "Cache-Control": "public, max-age=60",
    "ETag": etag,
  };
  if (req.headers["if-none-match"] === etag) { res.writeHead(304, headers); return res.end(); }
  res.writeHead(200, headers);
  res.end(buf);
}

// ---------------------------------------------------------------- api
function need(s, role, res) {
  if (!s) { send(res, 401, { error: "Sign in required" }); return false; }
  if (!roleAtLeast(s.role, role)) { send(res, 403, { error: "Your role (" + s.role + ") cannot do this. Needs " + role + "." }); return false; }
  return true;
}
function listHistory() {
  return fs.readdirSync(HISTORY_DIR)
    .filter((f) => /^v\d+\.json$/.test(f))
    .map((f) => {
      const d = readJson(path.join(HISTORY_DIR, f), {});
      return { version: d.version, publishedAt: d.publishedAt, publishedBy: d.publishedBy, note: d.publishNote || "" };
    })
    .sort((a, b) => b.version - a.version);
}
function draftMeta() { return readJson(FILES.draftMeta, { rev: 0, by: "seed", at: "" }); }
function setDraftMeta(user) {
  const m = { rev: draftMeta().rev + 1, by: user, at: new Date().toISOString() };
  writeJson(FILES.draftMeta, m);
  return m;
}

function publish(config, user, note) {
  const live = readJson(FILES.live, { version: 0 });
  const next = JSON.parse(JSON.stringify(config));
  next.version = (live.version || 0) + 1;
  next.publishedAt = new Date().toISOString();
  next.publishedBy = user;
  next.publishNote = note || "";
  writeJson(path.join(HISTORY_DIR, "v" + next.version + ".json"), next);
  writeJson(FILES.live, next);
  return next;
}

async function api(req, res, url) {
  const s = sessionFrom(req);
  const route = req.method + " " + url.pathname;
  const ip = req.socket.remoteAddress || "";

  switch (route) {
    case "GET /api/health":
      return send(res, 200, { ok: true, liveVersion: readJson(FILES.live, {}).version || 0 });

    case "POST /api/login": {
      if (tooManyFailures(ip)) return send(res, 429, { error: "Too many failed sign-ins. Try again in 15 minutes." });
      const b = await readBody(req, 10e3);
      const users = readJson(FILES.users, {});
      const rec = users[String(b.user || "")];
      if (!rec || !checkPassword(String(b.pass || ""), rec)) {
        noteFailure(ip);
        audit(String(b.user || "?"), "login.fail", ip);
        return send(res, 401, { error: "Wrong user name or password" });
      }
      failures.delete(ip);
      audit(b.user, "login", ip);
      return send(res, 200, { token: newSession(b.user, rec.role), user: b.user, role: rec.role });
    }

    case "POST /api/logout":
      if (s) sessions.delete(s.token);
      return send(res, 200, { ok: true });

    case "GET /api/me":
      if (!need(s, "viewer", res)) return;
      return send(res, 200, { user: s.user, role: s.role });

    case "POST /api/me/password": {
      if (!need(s, "viewer", res)) return;
      const b = await readBody(req, 10e3);
      const users = readJson(FILES.users, {});
      if (!checkPassword(String(b.current || ""), users[s.user])) return send(res, 400, { error: "Current password is wrong" });
      if (String(b.next || "").length < 8) return send(res, 400, { error: "New password needs 8 or more characters" });
      Object.assign(users[s.user], hashPassword(String(b.next)));
      writeJson(FILES.users, users);
      try { fs.unlinkSync(FILES.firstLogin); } catch (e) { /* already gone */ }
      audit(s.user, "password.change", "");
      return send(res, 200, { ok: true });
    }

    case "GET /api/draft":
      if (!need(s, "viewer", res)) return;
      return send(res, 200, Object.assign({ config: readJson(FILES.draft, {}) }, draftMeta()));

    case "PUT /api/draft": {
      if (!need(s, "editor", res)) return;
      const b = await readBody(req);
      if (!b || typeof b.config !== "object" || Array.isArray(b.config)) return send(res, 400, { error: "Send { config, rev, summary }" });
      const meta = draftMeta();
      // Optimistic lock: refuse to overwrite someone else's newer save.
      if (b.rev !== meta.rev) return send(res, 409, Object.assign({ error: "The draft was changed by " + meta.by + " since you loaded it. Reload to get their changes." }, meta));
      writeJson(FILES.draft, b.config);
      const next = setDraftMeta(s.user);
      audit(s.user, "draft.save", String(b.summary || "").slice(0, 300));
      return send(res, 200, Object.assign({ ok: true, problems: validate(b.config) }, next));
    }

    case "POST /api/draft/reset": {
      if (!need(s, "editor", res)) return;
      writeJson(FILES.draft, readJson(FILES.live, {}));
      const next = setDraftMeta(s.user);
      audit(s.user, "draft.reset", "Draft replaced with live");
      return send(res, 200, Object.assign({ config: readJson(FILES.draft, {}) }, next));
    }

    case "GET /api/live":
      if (!need(s, "viewer", res)) return;
      return send(res, 200, readJson(FILES.live, {}));

    case "POST /api/publish": {
      if (!need(s, "publisher", res)) return;
      const b = await readBody(req, 10e3);
      const draft = readJson(FILES.draft, {});
      if (b.rev !== undefined && b.rev !== draftMeta().rev)
        return send(res, 409, { error: "The draft changed since you reviewed it. Reload and check the changes before publishing." });
      const problems = validate(draft);
      if (problems.length) return send(res, 400, { error: "Fix the validation errors first", problems });
      const next = publish(draft, s.user, String(b.note || "").slice(0, 300));
      writeJson(FILES.draft, next);
      setDraftMeta(s.user);
      audit(s.user, "publish", "v" + next.version + (b.note ? ": " + b.note : ""));
      return send(res, 200, { ok: true, version: next.version });
    }

    case "GET /api/history":
      if (!need(s, "viewer", res)) return;
      return send(res, 200, listHistory());

    case "POST /api/revert": {
      if (!need(s, "publisher", res)) return;
      const b = await readBody(req, 10e3);
      const v = parseInt(b.version, 10);
      const old = readJson(path.join(HISTORY_DIR, "v" + v + ".json"), null);
      if (!old) return send(res, 404, { error: "No version " + v });
      const next = publish(old, s.user, "Revert to v" + v);
      writeJson(FILES.draft, next);
      setDraftMeta(s.user);
      audit(s.user, "revert", "v" + v + " republished as v" + next.version);
      return send(res, 200, { ok: true, version: next.version });
    }

    case "GET /api/audit": {
      if (!need(s, "viewer", res)) return;
      let lines = [];
      try { lines = fs.readFileSync(FILES.audit, "utf8").trim().split("\n").filter(Boolean); } catch (e) { /* empty */ }
      return send(res, 200, lines.slice(-500).reverse().map((l) => { try { return JSON.parse(l); } catch (e) { return null; } }).filter(Boolean));
    }

    case "GET /api/users": {
      if (!need(s, "admin", res)) return;
      const users = readJson(FILES.users, {});
      return send(res, 200, Object.keys(users).map((u) => ({ user: u, role: users[u].role, createdAt: users[u].createdAt })));
    }

    case "POST /api/users": {
      if (!need(s, "admin", res)) return;
      const b = await readBody(req, 10e3);
      const name = String(b.user || "").trim();
      if (!/^[a-zA-Z0-9_.-]{3,32}$/.test(name)) return send(res, 400, { error: "User name: 3-32 letters, digits, _ . -" });
      if (!ROLES.includes(b.role)) return send(res, 400, { error: "Role must be one of " + ROLES.join(", ") });
      const users = readJson(FILES.users, {});
      const existing = users[name];
      if (!existing && String(b.pass || "").length < 8) return send(res, 400, { error: "Password needs 8 or more characters" });
      if (existing && existing.role === "admin" && b.role !== "admin" && Object.values(users).filter((u) => u.role === "admin").length === 1)
        return send(res, 400, { error: "Keep at least one admin" });
      users[name] = Object.assign(existing || { createdAt: new Date().toISOString() }, { role: b.role },
        b.pass ? hashPassword(String(b.pass)) : {});
      writeJson(FILES.users, users);
      audit(s.user, existing ? "user.update" : "user.create", name + " (" + b.role + ")");
      return send(res, 200, { ok: true });
    }

    case "DELETE /api/users": {
      if (!need(s, "admin", res)) return;
      const name = url.searchParams.get("user") || "";
      const users = readJson(FILES.users, {});
      if (!users[name]) return send(res, 404, { error: "No such user" });
      if (name === s.user) return send(res, 400, { error: "You can't delete yourself" });
      delete users[name];
      writeJson(FILES.users, users);
      for (const [t, sess] of sessions) if (sess.user === name) sessions.delete(t);
      audit(s.user, "user.delete", name);
      return send(res, 200, { ok: true });
    }
  }
  return send(res, 404, { error: "Unknown API route " + route });
}

// ---------------------------------------------------------------- server
function createServer() {
  return http.createServer(async (req, res) => {
    const url = new URL(req.url, "http://localhost");
    try {
      if (req.method === "OPTIONS" && url.pathname === "/liveops.json") {
        res.writeHead(204, { "Access-Control-Allow-Origin": "*", "Access-Control-Allow-Methods": "GET", "Access-Control-Allow-Headers": "If-None-Match" });
        return res.end();
      }
      if (url.pathname === "/liveops.json" && (req.method === "GET" || req.method === "HEAD")) return serveLiveConfig(req, res);
      if (url.pathname.startsWith("/api/")) return await api(req, res, url);
      if (req.method === "GET") return serveStatic(req, res, url.pathname);
      send(res, 405, "Method not allowed");
    } catch (e) {
      send(res, e.status || 500, { error: e.status ? e.message : "Server error" });
      if (!e.status) console.error(e);
    }
  });
}

if (require.main === module) {
  boot();
  createServer().listen(PORT, HOST, () => {
    console.log("  Kings of Siege Live Ops running");
    console.log("  Admin panel : http://localhost:" + PORT + "/");
    console.log("  Game config : http://localhost:" + PORT + "/liveops.json\n");
  });
}

module.exports = { createServer, boot, FILES };
