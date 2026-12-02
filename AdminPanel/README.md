# Kings of Siege - Admin Panel and Live Ops Server

One small Node.js server (no npm packages needed) that gives you:

- **Admin panel** at `http://localhost:8080/` with these pages: missions, store and prices, cards (starting deck, locked cards), daily rewards, offer packages, ads, review and publish, history and revert, audit log, users.
- **Game config** at `http://localhost:8080/liveops.json`. The game downloads it on start and whenever the app comes back to the foreground.

## Run it on your laptop

Port on this laptop: **9000**, because another local server already uses 8080. `start-server.bat` sets `PORT=9000`, and Unity's `liveops_url.txt` points at `http://localhost:9000/liveops.json`. Where this README says 8080, use 9000 on this laptop.

1. Install Node.js 18 or newer (https://nodejs.org) if `node -v` doesn't work.
2. Double-click `start-server.bat`, or run `node server.js` in this folder.
3. Open http://localhost:8080 and sign in as `admin`.
   The first start creates a random password and saves it to `data/FIRST_LOGIN.txt`.
   Change it under **My account** after you sign in, then delete that file.

Everything you save lives in `data/` as plain JSON:

- `draft.json` is your work in progress. It autosaves.
- `live.json` is what the game sees.
- `history/vN.json` holds every published version, so you can revert.
- `audit.jsonl` records who changed what.
- `users.json` holds the users, with hashed passwords.

Back up `data/` and you've backed up everything.

## How a change reaches the game

1. Edit on any page. The draft autosaves, and the game doesn't see it yet.
2. Open **Review & publish**. It shows a diff against live and runs the validation checks. Add a note and publish (publisher or admin only).
3. The game picks up the new version on its next start or resume. The server sends it with `max-age=60`.

If the server can't be reached, the game uses the last config it downloaded. On a fresh install it uses the copy bundled in the build (`Assets/Resources/LiveOps/liveops_default.json`). Each system also keeps its own built-in values as a last fallback.

## Roles

| Role | Can do |
|---|---|
| viewer | look at everything |
| editor | edit the draft |
| publisher | publish and revert |
| admin | everything, plus manage users |

## Game side (Unity)

- Scripts: `Assets/scripts/LiveOps/` (`LiveOps.cs`, `LiveOpsData.cs`, `LiveOpsBridge.cs`, `KoSAds.cs`).
- Server address: `Assets/Resources/LiveOps/liveops_url.txt`, one line.
  - Editor on the same laptop: `http://localhost:8080/liveops.json`.
  - Phone on the same Wi-Fi: `http://<laptop IP>:8080/liveops.json`. Find the IP with `ipconfig`, and allow Node through Windows Firewall when it asks.
  - Production: `https://your-host/liveops.json`.
- Plain `http://` only works in development builds. Release builds need `https://`.
- Unity menu **Kings of Siege > Live Ops** has these items:
  - Open Admin Panel
  - Reset Cards To New Player (start with the 4 + 4 starting deck)
  - Clear Downloaded Config
  - Show Config Status
- Ads: no ad SDK is installed yet, so every rewarded ad shows a 3-second **TEST AD**. To use a real network, implement `IRewardedAdProvider` (Unity Ads or AdMob) and call `KoSAds.SetProvider(...)` at startup. The kill switch, caps and cooldowns from the panel keep working.

## Going to production

The server is a single process with file storage, so any host that runs Node works.

- **Render / Railway:**
  1. Push this folder to GitHub.
  2. Create a Web Service with start command `node server.js`.
  3. Add a persistent disk mounted at `/data` and set `KOS_DATA_DIR=/data`.
  4. Set `KOS_ADMIN_USER` and `KOS_ADMIN_PASS` for the first admin.
  5. The host provides HTTPS and sets `PORT` for you.
- **VPS:**
  1. Run `node server.js` under pm2 or systemd.
  2. Put Caddy or nginx in front for HTTPS.

Then change `liveops_url.txt` in Unity to `https://<your-host>/liveops.json` and make a new build.

Environment variables:

- `PORT` (default 8080)
- `HOST` (default 0.0.0.0)
- `KOS_DATA_DIR` (default ./data)
- `KOS_ADMIN_USER` and `KOS_ADMIN_PASS` (first admin, used only when there are no users yet)
