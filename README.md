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
- **Modern Dark Theme:** Deep obsidian-slate canvas (`#0B0E14`), elevated cards (`#131822`/`#181F2C`), glowing accent borders, hardware-accelerated WPF rendering with 150ms hover animations, dark Windows title bar (`DwmSetWindowAttribute`), and a terminal-style `Cascadia Mono` activity log with color-coded lines (green success, cyan info, amber/red warnings).
- **Game Library Cards & Cover Art:** Visual cards with cover thumbnails (pick via the kiosk-safe browser or drag & drop a `.png`/`.jpg` onto a card; generated monogram fallback), game title, and last-backup status.
- **Live Save Stats & Progress:** Compact stats bar (`24.6 MB • 14 files • Last backed up 8m ago`) plus an accent progress bar during compression and Drive uploads.
- **Accent Theme Presets:** *GeForce Green*, *Cyber Blue*, *Crimson Spider*, *Violet Neon* — selectable in the top bar and saved in `profiles.json`.

### 6. WPF Gaming Launcher UI (ui-ux-pro-max design system)
- **.NET 8 WPF frontend** (`UseWPF`, hardware-accelerated rendering — zero WinForms/GDI+): deep obsidian-slate canvas `#0B0E14`, elevated glass cards `#131822`/`#181F2C`, glowing accent-gradient gaming buttons, `Segoe UI Variable` typography, and dark `DwmSetWindowAttribute` title bar. Radios/checkboxes are fully XAML-templated, so **disabled labels render in crisp muted silver `#94A3B8` — never black**.
- **Guaranteed-visible actions:** the hero banner pins `BACKUP NOW` (glowing accent gradient) and `RESTORE SAVE` (steel-blue) side-by-side with `MinWidth` 150 each inside an `820×540` minimum window, so they can never clip or disappear; `+ Add Game` is a full-width glowing button at the top of the `GAME LIBRARY` sidebar (240–280px responsive clamp).
- **Hardware-accelerated micro-animations:** 150ms hover/press glow + scale-lift on gaming buttons and game cards, 180ms ease-out fade transitions on tab/game switches, an animated accent progress bar during zip/Drive uploads, and a breathing pulse dot on the `Auto-Backup Active` pill (infinite loops reserved for status indicators only, per ui-ux-pro-max motion rules).
- **Responsive & DPI-safe:** fluid `Grid`/`DockPanel` layout, `UseLayoutRounding` + `TextFormattingMode=Display` for crisp per-monitor-DPI text, `ScrollViewer` on every tab's content, ellipsized card titles, and a dark terminal `Cascadia Mono` activity log that absorbs remaining height.
- **Custom App Icon (full-bleed transparent):** multi-resolution `GameSaveManager.ico` embedded via `<ApplicationIcon>`; the green squircle fills ~90% of the canvas with a 100% transparent (alpha=0) outer background so the exe icon renders bold and full-sized in Explorer, taskbar, and title bar.

### 7. Automatic `profiles.json` Drive Sync
- **App Config Drive Folder URL** (default `https://drive.google.com/drive/folders/1nI6OZAUm6HvOOBZ4HGKrtDN_wGCYyKMg`) stored inside `profiles.json`.
- While **Direct Google Drive API Upload** is active, **Save Profile Changes** and **Export Config** automatically upload/update `profiles.json` in place on Drive (`PATCH` if it already exists, `POST` to create), so config edits survive GeForce NOW session wipes without manual re-uploads.
- **Sync Config Now** button + top-bar sync status indicator (`Config synced to Drive • HH:mm`).
