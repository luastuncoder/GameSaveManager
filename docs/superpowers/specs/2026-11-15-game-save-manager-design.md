# GameSaveManager (`GameSaveManager.exe`) — Design Specification

**Date:** 2026-11-15  
**Target Platform:** Windows 10 / 11 x64 (`win-x64`), restricted non-admin user environment (`C:\Users\kiosk\...` on GeForce NOW / SalsaNOW)  
**Size Classification:** Project (Full Design)

---

## 1. Intent & Why

Cloud gaming sessions on services like GeForce NOW and SalsaNOW run inside ephemeral, locked-down Windows `kiosk` VMs that wipe all local state (`C:\Users\kiosk\...`) the moment a session ends. When a PC game lacks reliable cloud saves—or uses local launcher profiles—players have to hunt down deep save paths, manually zip folders, upload to Google Drive before shutdown, and reverse the process every session.

`GameSaveManager.exe` is a zero-install, zero-admin (`asInvoker`), single-file portable Windows desktop utility that reduces session-start restore and session-end backup to a couple of clicks, while making multi-game configuration effortless to carry across wiped VMs via auto-discovered `profiles.json` or a 1-second Base64 Sync Code.

---

## 2. Goals, Non-Goals, and Anti-Goals

### Goals
- **Single-File Portable `.exe`:** Compile into a standalone `GameSaveManager.exe` bundling its runtime and all dependencies (`SelfContained=true`, `PublishSingleFile=true`, `EnableCompressionInSingleFile=true`).
- **Zero-Setup Config Portability:** Auto-load `profiles.json` on launch from `AppContext.BaseDirectory` or `%USERPROFILE%\Downloads\profiles.json`, export `profiles.json` with Explorer file highlight, and copy/paste the entire config as a compact Base64 Sync Code.
- **One-Click Backup:** Compress the contents of the selected game's save folder into `<SanitizedGameName>_<yyyy-MM-dd_HH-mm>.zip` inside a writable `Backups\` directory, then run **Zero-Setup Hybrid Mode** (open Target Google Drive Folder URL in browser + highlight `.zip` in Explorer via `/select`) or **Optional Direct Google Drive API Upload** when `credentials.json` is present next to the `.exe`.
- **Optional In-Window Auto-Backup Timer (Crash/Disconnect Protection):** Provide an optional UI timer toggle (e.g., every 5 / 10 / 15 / 30 minutes while the app window remains open) that checks whether the selected game's save folder changed and, when Direct Google Drive API mode (`credentials.json`) is active, silently updates a single rolling `AutoBackup_<SanitizedGameName>.zip` locally and in-place on Google Drive (`PATCH` update on existing Drive file ID so Drive storage doesn't fill up).
- **One-Click Safe Restore:** Pick a `.zip` backup (defaulting to `%USERPROFILE%\Downloads`), snapshot any existing files in the target save directory to a rollback `.zip` in `Backups\`, clear the target save folder to eliminate stale autosave conflicts, extract cleanly (creating missing parent folders), and confirm completion.

### Non-Goals
- System-level background daemons, Windows Services, filesystem watcher hooks (`ReadDirectoryChangesW` hooks), Task Scheduler jobs, or auto-launch registry entries (the Auto-Backup Timer runs strictly as an in-process WinForms UI timer while the app window stays open).
- Multi-cloud backends beyond Google Drive.
- Inspecting or hooking running game processes.

### Anti-Goals (Failure Conditions Even If Functional)
- Triggering a Windows UAC elevation prompt (`requireAdministrator` or `highestAvailable`).
- Requiring `.NET Desktop Runtime`, `VC++ Redistributable`, or any external installer on a fresh VM.
- Touching `C:\Program Files`, `C:\Windows`, or `HKEY_LOCAL_MACHINE`.
- Using low-level hooks, WMI admin queries, or Python/PyInstaller packers prone to antivirus false positives.
- Deleting or corrupting user data during a failed restore or on a misconfigured root path (e.g., `Documents` itself).

---

## 3. Target Environment & Strict Constraints

1. **Execution Level:** Explicit embedded `app.manifest` setting `<requestedExecutionLevel level="asInvoker" uiAccess="false" />`.
2. **User-Space Only:** All file reads/writes stay within `AppContext.BaseDirectory`, `%USERPROFILE%\Downloads`, `%USERPROFILE%\Desktop`, and user-selected game save directories under `C:\Users\kiosk\...` (plus standard user `%TEMP%` runtime extraction).
3. **Allowed System Interfaces:**
   - Standard user-space File & Zip I/O (`System.IO`, `System.IO.Compression`)
   - Standard HTTPS REST calls (`System.Net.Http.HttpClient`) and ephemeral loopback `127.0.0.1` listener (`TcpListener`) solely during optional Google OAuth 2.0 PKCE login
   - Shell handoff via `ProcessStartInfo` (`UseShellExecute = true` for `https://` URLs; `explorer.exe /select,"<path>"` for local file highlight)
   - WinForms `Clipboard`, `FolderBrowserDialog`, and `OpenFileDialog`

---

## 4. Build Approaches Considered

| Approach | Summary | Trade-offs | Outcome |
|---|---|---|---|
| **1. C# / .NET 8 WinForms (`net8.0-windows`, Self-Contained Single-File)** | Pure `.NET 8` WinForms + built-in `System.IO.Compression`, `System.Text.Json`, `HttpClient`, zero third-party NuGet packages, published with `SelfContained=true` & `PublishSingleFile=true`. | **~55–65 MB** compressed `.exe`; cleanest C# WinForms UI, native dialogs, direct API match with spec, minimal AV false-positive risk. | **Selected** |
| **2. Go + Native Win32 GUI (`GOOS=windows GOARCH=amd64`)** | Pure Go calling Win32 `user32`/`comdlg32`/`shell32` directly with embedded `asInvoker` resource. | **~5–7 MB** static `.exe` with zero unpack step, but verbose low-level Win32 UI code and occasionally stricter Defender heuristics on unsigned Go binaries. | Rejected |
| **3. C# / .NET Framework 4.8 WinForms (`net48`)** | WinForms relying on Windows 10/11's pre-installed `.NET Framework 4.8` runtime. | **~150 KB** `.exe`, fast download, but relies on OS runtime rather than `SelfContained=true` bundling and limits language/runtime APIs. | Rejected |

---

## 5. Architecture & Detailed Behavior

### 5.1 Project Layout
To keep business logic cleanly verifiable with automated tests while compiling into a single WinForms `.exe`:

- `src/GameSaveManager.Core/` (`net8.0` library, zero external NuGet packages) — profile schema, auto-discovery, Base64 Sync Code codec, filename sanitization, writable `Backups\` probing, zip backup, Safe Clean Replace restore + Zip-Slip/path guards, and Google Drive OAuth 2.0 PKCE + multipart v3 upload.
- `src/GameSaveManager.App/` (`net8.0-windows` WinForms executable, `app.manifest` with `asInvoker`) — single-window high-DPI GUI wiring `GameSaveManager.Core` to WinForms controls and shell handoff.
- `tests/GameSaveManager.Tests/` (`net8.0` xUnit test project) — automated unit & integration tests covering all `Core` workflows.

At `dotnet publish` time, `GameSaveManager.Core` compiles into the single `GameSaveManager.exe` output artifact.

### 5.2 Multi-Game Profile Schema & Auto-Discovery (`profiles.json`)

```json
{
  "schemaVersion": 1,
  "updatedAtUtc": "2026-11-15T06:45:00Z",
  "selectedProfileId": "b6d9...",
  "preferDirectDriveUpload": true,
  "autoBackupEnabled": false,
  "autoBackupIntervalMinutes": 10,
  "profiles": [
    {
      "id": "b6d9...",
      "displayName": "Spider-Man Remastered",
      "sourceSaveFolderPath": "%USERPROFILE%\\Documents\\Marvel's Spider-Man Remastered\\76561197960287930",
      "googleDriveFolderUrl": "https://drive.google.com/drive/folders/1AbCdEfGhIjKlMnOpQrStUvWxYz"
    }
  ]
}
```

- **Environment Variable Expansion *(Builder Call)*:** `sourceSaveFolderPath` accepts both literal paths (`C:\Users\kiosk\Documents\...`) and environment variables (`%USERPROFILE%`, `%LOCALAPPDATA%`, `%APPDATA%`), expanded at runtime via `Environment.ExpandEnvironmentVariables`. When browsing for a folder under the current user's profile, the UI includes a 1-click **"Use `%USERPROFILE%` portable path"** helper so profiles created on a personal PC also work immediately on `C:\Users\kiosk\`.
- **Startup Auto-Discovery Order *(Builder Call)*:**
  1. Check `<AppContext.BaseDirectory>\profiles.json` and `%USERPROFILE%\Downloads\profiles.json`.
  2. If only one valid file exists, load it. If loaded from `Downloads\profiles.json` and `<BaseDirectory>` is writable, save a working copy to `<BaseDirectory>\profiles.json` and display `"Auto-loaded config from Downloads\profiles.json"` in the status bar.
  3. If **both** exist, compare `updatedAtUtc` (falling back to file `LastWriteTimeUtc`) and load the newer valid config—so downloading an updated `profiles.json` from Google Drive into `Downloads` automatically supersedes an older or empty local file.
  4. If `<BaseDirectory>` is read-only when saving profile changes, fall back to `%USERPROFILE%\Desktop\profiles.json` and show the active path clearly.
- **Export Config:** Writes the latest `profiles.json` and invokes `explorer.exe /select,"<profiles_json_path>"` so the user can drag it straight into Google Drive.
- **Base64 Sync Code (`Copy Sync Code` / `Paste Sync Code`):**
  - **Encode:** Serializes `profiles.json` as compact UTF-8 JSON, GZip-compresses it when smaller (`GSM1:<Base64>`), and copies to the Windows Clipboard.
  - **Decode:** Trims whitespace/linebreaks and accepts both `GSM1:<Base64-GZip>` and plain `<Base64-UTF8-JSON>`, validates the schema, saves to `profiles.json`, and refreshes the profile list immediately.

### 5.3 One-Click Backup Workflow
1. **Validation:** Verify a profile is selected, expand `sourceSaveFolderPath`, and check that the folder exists and contains at least one file (if the folder exists but has 0 files, warn the user before proceeding so an empty `.zip` isn't mistaken for a real save backup *(Builder Call)*).
2. **Filename Formatting:** Build `<SanitizedGameName>_<yyyy-MM-dd_HH-mm>.zip` by stripping/replacing `Path.GetInvalidFileNameChars()`, control characters, and Windows reserved device names (`CON`, `NUL`, `PRN`, `AUX`, `COM1`–`COM9`, `LPT1`–`LPT9`). If a backup from the same minute already exists, append `_-ss` (or `(2)`) so existing archives are never silently overwritten *(Builder Call)*.
3. **Writable Destination Resolution:** Test writability of `<AppContext.BaseDirectory>\Backups\` using a temporary probe file; if read-only or unauthorized, fall back automatically to `%USERPROFILE%\Desktop\Backups\`.
4. **Zip Creation:** Archive the **contents** of `sourceSaveFolderPath` at the zip root (preserving relative subdirectories, `CompressionLevel.Optimal`), reading source files with `FileShare.ReadWrite` to avoid lock errors if a launcher still holds a read handle.
5. **Cloud Handoff:**
   - **Zero-Setup Hybrid Mode (Default):**
     - Validate that `googleDriveFolderUrl` is a valid `https://` or `http://` URI, then launch it in the default browser via `Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true })`.
     - Launch `explorer.exe /select,"<zipPath>"` so the newly created `.zip` is highlighted for immediate drag-and-drop.
   - **Optional Direct Google Drive API Upload (`credentials.json`):**
     - Detect `<AppContext.BaseDirectory>\credentials.json` (Google Cloud Desktop/Installed OAuth client JSON).
     - Expose a mode toggle in the UI *(Builder Call)*: defaults to **Zero-Setup Hybrid Mode** when `credentials.json` is absent; enables **Direct API Upload** when `credentials.json` is present (with automatic fallback option to Hybrid Mode if OAuth is cancelled or fails).
     - Authenticate via OAuth 2.0 Loopback + PKCE (`S256`) on `http://127.0.0.1:<ephemeral_port>/` with least-privilege scope `https://www.googleapis.com/auth/drive.file`, caching tokens locally in `<WritableConfigDir>\drive_token.json`.
     - Parse the target Google Drive Folder ID from `googleDriveFolderUrl` (`.../folders/<ID>`, `?id=<ID>`, or raw ID) and upload via `POST https://www.googleapis.com/upload/drive/v3/files?uploadType=multipart` with progress reporting in the UI.

#### 5.3.1 Optional In-Window Auto-Backup Timer (Rolling Cloud Protection)
To protect against sudden GeForce NOW / SalsaNOW session crashes or network drops without background services or scheduled tasks:
1. **In-Process UI Timer Only:** Runs strictly inside the open WinForms `MainForm` (`System.Windows.Forms.Timer`), gated by a shared `SemaphoreSlim(1, 1)` operation lock so timer ticks never overlap with manual Backup/Restore runs.
2. **Configuration & Pre-Flight Auth:** Exposes an `[ ] Auto-Backup while window stays open` checkbox and interval dropdown (`5`, `10`, `15`, `30` minutes; default `10`), enabled when **Direct Google Drive API (`credentials.json`)** mode is active. When the user checks the toggle ON, if no valid `drive_token.json` exists yet, OAuth login runs immediately so the timer never pops open a browser window mid-game later.
3. **Modification Fingerprint Check:** On each interval tick, computes a deterministic SHA-256 fingerprint over sorted `(normalizedRelativePath, fileLengthBytes, lastWriteTimeUtcTicks)` across all files in `sourceSaveFolderPath`. If the folder is missing, empty, or matches the last backed-up fingerprint for that profile in this session, the tick logs `"Auto-backup check: no changes"` quietly and skips compression/upload.
4. **Atomic Local Rolling Zip:** Compresses `sourceSaveFolderPath` contents to `<BackupsDir>\.AutoBackup_<SanitizedGameName>.<guid>.tmp.zip` (`FileShare.ReadWrite`) and atomically replaces `<BackupsDir>\AutoBackup_<SanitizedGameName>.zip` via `File.Move(..., overwrite: true)`.
5. **Silent Rolling Google Drive Upsert (`AutoBackup_<SanitizedGameName>.zip`):**
   - Queries Drive API v3 (`GET https://www.googleapis.com/drive/v3/files`) for an existing non-trashed `AutoBackup_<SanitizedGameName>.zip` created by this app inside the target Drive folder (caching the resolved `fileId` per `(folderId, fileName)` in memory).
   - If found, updates the file **in place** via `PATCH https://www.googleapis.com/upload/drive/v3/files/<fileId>?uploadType=media` (automatically falling back to `POST .../files?uploadType=multipart` if `PATCH` returns `404` because the file was deleted in Drive) so Google Drive retains a single rolling `AutoBackup_<SanitizedGameName>.zip` instead of filling up with periodic copies.
   - Never opens Explorer, browser tabs, or modal `MessageBox` popups during timer ticks so fullscreen gameplay is never interrupted; all outcomes and errors write quietly to the Activity Log and status bar.

### 5.4 One-Click Restore Workflow (Safe Clean Replace)
1. **File Selection:** Open `OpenFileDialog` (`Filter = "Zip Archives (*.zip)|*.zip"`, `InitialDirectory = %USERPROFILE%\Downloads` if present).
2. **Dangerous Path Guard *(Confirmed)*:** Refuse to clear/extract if the expanded `sourceSaveFolderPath` points to a drive root (`C:\`), `C:\Windows`, `C:\Program Files*`, `%USERPROFILE%` itself, or a bare top-level special folder (`Documents`, `Desktop`, `Downloads`, `Saved Games`, `AppData`, `LocalAppData`) rather than a game-specific subfolder underneath.
3. **Archive Pre-Flight & Zip-Slip Protection *(Builder Call)*:** Before modifying anything on disk, open the `.zip`, verify it is readable and non-empty, and verify every entry's canonical destination path remains strictly underneath the target save directory (blocking `..\` traversal).
4. **Pre-Restore Rollback Snapshot *(Confirmed)*:**
   - Create `sourceSaveFolderPath` (and any missing parent directories) if not yet present.
   - If `sourceSaveFolderPath` already contains any files or subfolders, compress its current contents to `<BackupsDir>\<SanitizedGameName>_pre-restore_<yyyy-MM-dd_HH-mm-ss>.zip`. Abort the restore without deleting anything if snapshot creation fails.
5. **Clean Wipe & Extraction:** Clear `ReadOnly` attributes if present, delete existing files/subfolders inside `sourceSaveFolderPath`, and extract all `.zip` entries preserving relative subfolder structure.
6. **Confirmation:** Show a clear completion dialog and log message reporting the number of restored files, destination folder, and rollback snapshot path (if one was created).

### 5.5 WinForms GUI Layout

```text
+-----------------------------------------------------------------------------------+
| GameSaveManager                                 [Config: Downloads\profiles.json] |
| [Export Config]  [Import Config...]  [Copy Sync Code]  [Paste Sync Code]          |
+----------------------------+------------------------------------------------------+
| Game Profiles              | Profile Settings                                     |
| +------------------------+ | Game Display Name:                                   |
| | > Spider-Man Remastered| | [ Spider-Man Remastered                            ] |
| |   Cyberpunk 2077       | |                                                      |
| |   Baldur's Gate 3      | | Source Save Folder Path:                             |
| |                        | | [ %USERPROFILE%\Documents\Marvel's Spider-Man...   ] |
| |                        | | [Browse Folder...] [Open Folder] [Use %USERPROFILE%] |
| |                        | |                                                      |
| +------------------------+ | Target Google Drive Folder URL:                      |
| [+ New]  [Duplicate] [Del] | [ https://drive.google.com/drive/folders/...       ] |
|                            | [Open Drive Folder]                 [Save Profile]   |
|                            +------------------------------------------------------+
|                            | Backup & Restore                                     |
|                            | Upload Mode: (o) Zero-Setup Hybrid (Browser+Explorer)|
|                            |              ( ) Direct Google Drive API (OAuth)     |
|                            | [ ] Auto-Backup every [10 min v] (Direct API rolling)|
|                            |                                                      |
|                            | [  ONE-CLICK BACKUP (.ZIP + DRIVE)  ]                |
|                            | [  ONE-CLICK RESTORE (FROM .ZIP)... ]                |
+----------------------------+------------------------------------------------------+
| Activity Log: Ready. Auto-loaded 3 profiles from Downloads\profiles.json.         |
+-----------------------------------------------------------------------------------+
```

---

## 6. Deliverables & Verification Plan

1. **Source & Build Files:** Complete `.sln`, `GameSaveManager.Core`, `GameSaveManager.App` (with explicit `app.manifest`), and `GameSaveManager.Tests`.
2. **Compiled Portable Binary + Exact CLI Build Command:**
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
   Producing standalone `publish/GameSaveManager.exe`.
3. **Verification Checklist:** Automated xUnit tests verifying all core behaviors + PE/manifest inspection confirming `requestedExecutionLevel level="asInvoker"`, single-file self-contained output, and zero admin/registry/system-folder writes.
