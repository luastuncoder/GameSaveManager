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
