# Live Ops on Firebase: setup and deploy

The panel is a static web app (public/) that reads and writes Firestore directly.
The game reads the same Firestore document (liveops/config). No server runs on your laptop.

## Data layout (Firestore)
| Document / collection | Who reads | Who writes |
|---|---|---|
| `liveops/config` (`json`, `version`, `publishedAt`, `publishedBy`, `publishNote`) | everyone (game + panel) | publisher, admin |
| `liveops/draft` (`json`, `rev`, `by`, `at`) | admins | editor and above |
| `liveops_history/v{n}` | admins | publisher and above (never edited) |
| `liveops_audit/{id}` | admins | editor and above (append only) |
| `admins/{uid}` (`role`: viewer, editor, publisher, admin) | the admin themself | console only |

## One-time setup
1. **Create the admin account.** Firebase console > Authentication > Users > Add user. Use the admin's email and a strong password.
2. **Give it a role.** Firestore > Start collection `admins`. Document ID = the new user's UID (copy it from the Users list). Field `role` (string) = `admin`.
3. **Web config.** Project settings > Your apps > Web app (</>). Register it if it is missing. Copy the config values into `public/firebase-config.js`. Enable Email/Password sign-in in Authentication if it is not on yet.
4. **Install the CLI (once).** `npm install -g firebase-tools`, then `firebase login`.

## Deploy the panel and the rules
From `D:\unity projects\SEIGE OLD\AdminPanel`:
```
firebase deploy --only firestore:rules,hosting
```
The panel opens at `https://kings-of-siege.web.app` (sign in with the admin email).

## First run
Sign in as a publisher or admin. If `liveops/config` is missing, the panel copies `public/initial-config.json` (the current live config, v3) into `liveops/config`, `liveops/draft` and `liveops_history/v3` in one batch. This happens once.

## Read budget
- Game: one read at app start, plus at most one read per 10 minutes when the app returns to the foreground. Firestore offline cache and a PlayerPrefs cache cover the rest.
- Panel: one read each for draft and live on page load. History (30 rows) and audit (100 rows) are read only when those pages open. Nothing listens live.

## Notes
- `server.js`, `start-server.bat` and `data/` are no longer used. Keep them or delete them.
- The client checks the config before publish. The rules check the document shape and the role, not every game rule.
- Users are managed in the Firebase console, not in the panel.
