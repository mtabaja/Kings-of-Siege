"""
Kings of Siege - LiveOps backend (phase 2, local).

Stdlib only, no install needed.

  GET  /api/health                 -> {"ok": true}
  GET  /api/liveops                -> current liveops.json (public, read-only for the game)
  PUT  /api/liveops                -> replace liveops.json (admin; needs X-Admin-Token)
  GET  /                           -> serves AdminPanel/ static files

Admin token: set env KOS_ADMIN_TOKEN (min 8 chars). Defaults to a dev token printed at start
if unset, so local testing works. Never expose this server publicly without setting it.

Run:  python backend/server.py            (port 8080, override with KOS_PORT)
"""
import hmac
import json
import os
import secrets
import sys
import threading
from datetime import datetime, timezone
from http.server import ThreadingHTTPServer, SimpleHTTPRequestHandler
from urllib.parse import urlparse

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
PANEL_DIR = os.path.join(ROOT, "AdminPanel")
LIVEOPS_PATH = os.path.join(PANEL_DIR, "liveops.json")
HISTORY_PATH = os.path.join(os.path.dirname(__file__), "publish_history.jsonl")
MAX_BODY = 1024 * 1024  # 1 MB

_lock = threading.Lock()
ADMIN_TOKEN = os.environ.get("KOS_ADMIN_TOKEN") or ""
if len(ADMIN_TOKEN) < 8:
    ADMIN_TOKEN = secrets.token_urlsafe(16)
    print(f"[backend] KOS_ADMIN_TOKEN not set. Dev admin token: {ADMIN_TOKEN}", flush=True)


def read_liveops():
    with open(LIVEOPS_PATH, "r", encoding="utf-8") as f:
        return json.load(f)


def validate(doc):
    if not isinstance(doc, dict):
        return "body must be a JSON object"
    if not isinstance(doc.get("version"), int):
        return "'version' must be an integer"
    for key in ("flags", "missions", "store", "cards", "dailyRewards", "offers", "ads"):
        if key not in doc:
            return f"missing '{key}'"
    return None


class Handler(SimpleHTTPRequestHandler):
    def __init__(self, *a, **kw):
        super().__init__(*a, directory=PANEL_DIR, **kw)

    def _json(self, code, obj):
        body = json.dumps(obj).encode("utf-8")
        self.send_response(code)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self):
        path = urlparse(self.path).path
        if path == "/api/health":
            return self._json(200, {"ok": True})
        if path == "/api/liveops":
            with _lock:
                try:
                    return self._json(200, read_liveops())
                except (OSError, json.JSONDecodeError) as e:
                    return self._json(500, {"error": f"cannot read liveops.json: {e}"})
        return super().do_GET()

    def do_PUT(self):
        if urlparse(self.path).path != "/api/liveops":
            return self._json(404, {"error": "not found"})
        token = self.headers.get("X-Admin-Token", "")
        if not hmac.compare_digest(token, ADMIN_TOKEN):
            return self._json(401, {"error": "bad or missing admin token"})
        try:
            length = int(self.headers.get("Content-Length", "0"))
        except ValueError:
            return self._json(400, {"error": "bad Content-Length"})
        if length <= 0 or length > MAX_BODY:
            return self._json(413, {"error": "body empty or too large"})
        try:
            doc = json.loads(self.rfile.read(length).decode("utf-8"))
        except (UnicodeDecodeError, json.JSONDecodeError):
            return self._json(400, {"error": "invalid JSON"})
        err = validate(doc)
        if err:
            return self._json(422, {"error": err})

        doc["updatedAt"] = datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
        with _lock:
            tmp = LIVEOPS_PATH + ".tmp"
            with open(tmp, "w", encoding="utf-8", newline="\n") as f:
                json.dump(doc, f, indent=2, ensure_ascii=False)
                f.write("\n")
            os.replace(tmp, LIVEOPS_PATH)
            with open(HISTORY_PATH, "a", encoding="utf-8") as f:
                f.write(json.dumps({"at": doc["updatedAt"], "version": doc["version"]}) + "\n")
        return self._json(200, {"ok": True, "updatedAt": doc["updatedAt"]})

    def log_message(self, fmt, *args):
        sys.stderr.write("[backend] " + (fmt % args) + "\n")


def main():
    port = int(os.environ.get("KOS_PORT", "8080"))
    host = os.environ.get("KOS_HOST", "127.0.0.1")
    srv = ThreadingHTTPServer((host, port), Handler)
    print(f"[backend] serving AdminPanel + API on http://{host}:{port}", flush=True)
    srv.serve_forever()


if __name__ == "__main__":
    main()
