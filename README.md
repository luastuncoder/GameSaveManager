# GameSaveManager (`GameSaveManager.exe`)

A lightweight, portable, zero-admin (`asInvoker`) single-file Windows desktop application for universally backing up and restoring PC game save folders to **Google Drive**—purpose-built for ephemeral cloud gaming VMs (**GeForce NOW**, **SalsaNOW**, and restricted `C:\Users\kiosk\...` environments) as well as local Windows 10/11 PCs.

---

## Pre-Compiled Standalone Executable

A compiled single-file `win-x64` executable is already built in this workspace at:

- **`publish/GameSaveManager.exe`** *(self-contained `.NET 8` WinForms `win-x64` binary — no `.NET` or `VC++` installer required, `requestedExecutionLevel="asInvoker"`)*

---

## Exact CLI Build Command

From any machine with the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) installed (Windows, Linux, or macOS):

```bash
dotnet publish src/GameSaveManager.App/GameSaveManager.App.csproj \
  -c Release \
  -r win-x64 \
  --self-contained true \
  -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true \
  -p:DebugType=none \
  -p:DebugSymbols=false \
  -o publish
```

Output: **`publish/GameSaveManager.exe`** (single standalone portable executable, zero external `.dll` files).

*(Optional tiny ~220 KB build if your Windows 10/11 environment already has the .NET 8 Desktop Runtime installed: replace `--self-contained true` with `--self-contained false` and omit `-p:IncludeNativeLibrariesForSelfExtract=true`.)*

### Run Automated Test Suite

```bash
dotnet test GameSaveManager.sln
```

---

## Core Features

### 1. Wipe-Proof Multi-Game Profile Manager (`profiles.json`)
- **Multi-Game Profiles:** Manage unlimited game profiles storing **Game Display Name**, **Source Save Folder Path** (with `Browse Folder...` and 1-click **`Use %USERPROFILE%`** tokenization so paths resolve cleanly on `C:\Users\kiosk\...`), and **Target Google Drive Folder URL**.
- **Startup Auto-Discovery:** Automatically inspects both `<ExeDirectory>\profiles.json` AND `%USERPROFILE%\Downloads\profiles.json` on launch. If both exist, the newer timestamp wins—so downloading your updated `profiles.json` from Google Drive into `Downloads` loads automatically with zero manual browsing.
- **1-Click Export Config:** Saves `profiles.json` and highlights it in Windows Explorer (`explorer.exe /select`) for instant drag-and-drop into Google Drive.
- **1-Second Base64 Sync Code (`Copy Sync Code` / `Paste Sync Code`):** Compresses and Base64-encodes (`GSM1:...`) your entire `profiles.json` so you can paste it from Discord, Notepad, or Google Keep in 1 second on a fresh cloud VM.

### 2. One-Click Backup (Shared-Read Zip + Cloud Handoff)
- Archives save folder contents into `<SanitizedGameName>_<YYYY-MM-DD_HH-mm>.zip` using `FileShare.ReadWrite | FileShare.Delete` (safe even if a launcher or game holds open read/write handles).
- Writes into `<ExeDirectory>\Backups\` with automatic writable fallback to `%USERPROFILE%\Desktop\Backups\` if the `.exe` folder is read-only.
- **Zero-Setup Hybrid Mode (Default):** Opens your configured Google Drive folder URL in the default browser (`UseShellExecute = true`) **and** opens Windows Explorer with the newly created `.zip` pre-selected (`explorer.exe /select,"<zip_path>"`).
- **Optional Direct Google Drive API Upload (`credentials.json`):** Drop a Google Cloud Desktop App OAuth `credentials.json` next to `GameSaveManager.exe` to enable 1-click direct Drive v3 uploads (`drive.file` scope, loopback `127.0.0.1` PKCE S256 auth).

### 3. Optional In-Window Auto-Backup Timer (Disconnect / Crash Protection)
- Toggleable **`Auto-Backup while window stays open`** timer (`5`, `10`, `15`, or `30` minutes) running strictly inside the open WinForms window (`System.Windows.Forms.Timer` — zero background services, zero Task Scheduler entries).
- Computes a SHA-256 fingerprint of the save folder on each tick and skips unchanged folders with zero disk or network traffic.
- When changes are detected and Direct API (`credentials.json`) is active, atomically updates `Backups\AutoBackup_<GameName>.zip` and updates **`AutoBackup_<GameName>.zip` in-place on Google Drive** (`PATCH .../upload/drive/v3/files/<fileId>?uploadType=media`) so Google Drive keeps one rolling auto-backup without filling up storage.
- Runs OAuth verification upfront when toggled ON and never pops up modal dialogs, browser tabs, or Explorer windows during gameplay ticks.

### 4. One-Click Safe Clean Replace Restore
- Defaults file picker to `%USERPROFILE%\Downloads` (`*.zip`).
- **Path & Zip-Slip Pre-Flight Guards:** Blocks accidental wipes of root/special directories (`C:\`, `C:\Users\kiosk`, `Documents`, `Desktop`, `Downloads`, `AppData`, `C:\Windows`, `C:\Program Files`) and validates archive integrity + Zip-Slip containment *before* touching existing saves.
- **Automatic Rollback Snapshot:** Compresses any existing files in the target save folder to `Backups\<GameName>_pre-restore_<timestamp>.zip`, clears stale autosaves (including `ReadOnly`-flagged files), creates any missing parent folders, and extracts cleanly.

### 5. Dark Gaming Launcher UI, Game Cards & Live Stats
- **Modern Dark Theme:** Deep charcoal base (`#111318`), elevated cards (`#1A1D26`), subtle borders (`#2A2F3D`), custom-painted rounded buttons/cards with hover/active transitions, dark Windows title bar (`DwmSetWindowAttribute`), and a terminal-style `Cascadia Mono` activity log with color-coded lines (green success, cyan info, amber/red warnings).
- **Game Library Cards & Cover Art:** Visual cards with cover thumbnails (pick via the kiosk-safe browser or drag & drop a `.png`/`.jpg` onto a card; generated monogram fallback), game title, and last-backup status.
- **Live Save Stats & Progress:** Compact stats bar (`24.6 MB • 14 files • Last backed up 8m ago`) plus an accent progress bar during compression and Drive uploads.
- **Accent Theme Presets:** *GeForce Green*, *Cyber Blue*, *Crimson Spider*, *Violet Neon* — selectable in the top bar and saved in `profiles.json`.

### 6. Single Cohesive Gaming Launcher UI & Embedded App Icon
- **One unified dark launcher** (Playnite / Steam / GeForce Experience inspired — no UI modes): header bar with `GAMESAVEMANAGER` wordmark, `CLOUD SAVE LAUNCHER` accent pill, live `Drive Sync: Active` / `Hybrid Mode` status pill, Accent Theme dropdown, and a quick `Config & Sync` button; left Game Library sidebar (~24% width, clamped 230–300px) with full-width `+ Add Game`, 76px cover cards (48×48 rounded thumbnails, `Last backup: 2m ago` / `Ready to backup` subtitles) and bottom `Duplicate`/`Delete` actions; right workspace with a pinned hero banner (72×72 cover, 15pt title, live stats badge, status pill, side-by-side `BACKUP NOW` / `RESTORE SAVE`) over three tabs — `Overview & Auto-Backup`, `Game Paths & Settings`, `Cloud Sync & Config`.
- **Zero-Overlap Guarantee:** radios/checkboxes are standard native WinForms controls (`Segoe UI` 9.5pt, clean light text) placed one-per-row in vertical `TableLayoutPanel` layouts — custom `OnPaint` on `CheckBox`/`RadioButton` was removed entirely (it caused the garbled double-drawn Backup rows). Absolute positioning is banned in layout code; overlap-freedom is verified by tests using real `Bounds.IntersectsWith` math across 100/125/150/200% DPI simulations.
- **Responsive & DPI-Safe:** `AutoScaleMode.Dpi`, proportional `TableLayoutPanel` + `Dock`/`Anchor` layouts, `MinimumSize` 820×540, `AutoScroll` on every tab content panel, and a clamped responsive sidebar — nothing clips or overlaps when shrinking the window or changing Windows DPI.
- **Custom App Icon (full-bleed transparent):** multi-resolution `GameSaveManager.ico` embedded via `<ApplicationIcon>`; the green squircle fills ~90% of the canvas with a 100% transparent (alpha=0) outer background so the exe icon renders bold and full-sized in Explorer, taskbar, and title bar.

### 7. Automatic `profiles.json` Drive Sync
- **App Config Drive Folder URL** (default `https://drive.google.com/drive/folders/1nI6OZAUm6HvOOBZ4HGKrtDN_wGCYyKMg`) stored inside `profiles.json`.
- While **Direct Google Drive API Upload** is active, **Save Profile Changes** and **Export Config** automatically upload/update `profiles.json` in place on Drive (`PATCH` if it already exists, `POST` to create), so config edits survive GeForce NOW session wipes without manual re-uploads.
- **Sync Config Now** button + top-bar sync status indicator (`Config synced to Drive • HH:mm`).
