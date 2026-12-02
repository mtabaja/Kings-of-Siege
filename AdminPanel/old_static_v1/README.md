# Kings of Siege Admin Panel (phase 1)

Static HTML/CSS/JS. No build step.

## Files
- `index.html`, `styles.css`, `app.js`: the panel.
- `liveops.json`: the live config the game will read.

## Run locally
Open `index.html` through a local server (crypto needs localhost or https):

    cd "D:\unity projects\SEIGE OLD\AdminPanel"
    python -m http.server 8080

Then open http://localhost:8080.

## Use
1. First run: set a passcode (8+ characters). It is stored on this device only.
2. Edit items on each page. Changes save to a draft in the browser.
3. Publish downloads `liveops.json`. Replace the file in this folder with the downloaded one.
4. The audit log on the Publish page records each change in the draft.

## Known limits (phase 1)
- The passcode is a deterrent only: the hash is in the browser. Real access control needs the backend (phase 2).
- Publish downloads the file; GitHub commit comes with the backend.
- Starting cards: `swordsman`, `archer`, `mace_warrior`, `pikeman` and `ArrowShower`, `Fence`, `WoodRolling`, `ArcherTower` are placeholders. Confirm the IDs against `CardLibrary` before shipping.
- Card upgrade tables (`CardInventoryManager`) are not yet read; copy price is a placeholder.
