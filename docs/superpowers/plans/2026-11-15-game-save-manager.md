# GameSaveManager Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build a zero-admin (`asInvoker`), self-contained single-file Windows desktop executable (`GameSaveManager.exe`) that manages portable multi-game profiles (`profiles.json` + Base64 Sync Code), backs up and restores PC game save folders to Google Drive (Zero-Setup Hybrid Mode + optional OAuth Direct API), and supports an optional in-window rolling Auto-Backup Timer.

**Architecture:** Business logic lives in a dependency-free `net8.0` library (`GameSaveManager.Core`) covered by automated xUnit tests (`GameSaveManager.Tests`), while the WinForms desktop client (`GameSaveManager.App`, `net8.0-windows` with `EnableWindowsTargeting=true` and an explicit `asInvoker` `app.manifest`) wires UI controls, `ShellExecute` handoff, and an in-process `System.Windows.Forms.Timer` into a single published `win-x64` executable.

**Tech Stack:** C# 12, .NET 8 (`net8.0` / `net8.0-windows`), WinForms, `System.IO.Compression`, `System.Text.Json`, `System.Net.Http`, `System.Security.Cryptography`, xUnit.

**Spec:** `docs/superpowers/specs/2026-11-15-game-save-manager-design.md`

## Global Constraints

- Execution manifest MUST specify `<requestedExecutionLevel level="asInvoker" uiAccess="false" />` — never `requireAdministrator` or `highestAvailable`.
- Zero writes to `C:\Program Files`, `C:\Program Files (x86)`, `C:\Windows`, or `HKEY_LOCAL_MACHINE`.
- Zero third-party NuGet packages in `GameSaveManager.Core` and `GameSaveManager.App` (standard .NET 8 BCL only).
- Publish output MUST be a single standalone `win-x64` executable (`SelfContained=true`, `PublishSingleFile=true`, `IncludeNativeLibrariesForSelfExtract=true`, `EnableCompressionInSingleFile=true`).
- Only standard user-space File/Zip I/O, HTTPS REST calls (+ ephemeral `127.0.0.1` loopback listener during OAuth login), and `ShellExecute` / `explorer.exe /select` are permitted — no global hooks, Windows Services, or Task Scheduler jobs.
- Auto-Backup Timer runs strictly inside the open WinForms window (`System.Windows.Forms.Timer`) and never opens popups, Explorer windows, or browser tabs during timer ticks.

## Review Focus

1. **Save files locked for writing by a running game during Backup / Auto-Backup:** `ZipFile.CreateFromDirectory` opens files with `FileShare.Read` and crashes when the active game holds a write handle; compression and fingerprinting MUST open files with `FileShare.ReadWrite | FileShare.Delete` (tested in Task 3).
2. **Corrupt or unrelated `Downloads\profiles.json` shadowing a valid config:** A broken JSON file in `Downloads\` must not crash startup or overwrite a valid `profiles.json`; loader skips invalid JSON with a warning and loads the valid candidate (tested in Task 2).
3. **Apostrophes, colons, trailing dots, or Windows reserved names (`Marvel's Spider-Man: Remastered`, `Baldur's Gate 3`, `CON`) in game names:** Must sanitize safely for Windows `.zip` paths AND properly escape `'` / `\` inside Google Drive `q=` API queries (tested in Task 1 and Task 5).
4. **Rolling `AutoBackup_<GameName>.zip` deleted manually in Google Drive (`404` on cached `fileId`):** `UpsertRollingFileAsync` must catch `404 Not Found` on `PATCH` media update, fall back to `POST multipart` creation, and update the cached `fileId` without failing the backup (tested in Task 5).
5. **Corrupt, empty, or Zip-Slip (`..\..\evil.dll`) archive selected during One-Click Restore:** Pre-flight check must reject before snapshotting or wiping existing save files, leaving the user's current save directory completely intact (tested in Task 4).

---

## File Structure

- `GameSaveManager.sln` — Solution linking `Core`, `App`, and `Tests`.
- `src/GameSaveManager.Core/GameSaveManager.Core.csproj` — `net8.0` library (zero external packages).
- `src/GameSaveManager.Core/Models/GameProfile.cs` — Single game profile model (`Id`, `DisplayName`, `SourceSaveFolderPath`, `GoogleDriveFolderUrl`).
- `src/GameSaveManager.Core/Models/ProfileStoreData.cs` — Root `profiles.json` schema (`SchemaVersion`, `UpdatedAtUtc`, `SelectedProfileId`, `PreferDirectDriveUpload`, `AutoBackupEnabled`, `AutoBackupIntervalMinutes`, `Profiles`).
- `src/GameSaveManager.Core/Services/PathPortabilityHelper.cs` — Environment expansion, `%USERPROFILE%` tokenization, Windows filename sanitization, writable folder probing, and dangerous restore target guard.
- `src/GameSaveManager.Core/Services/ProfileStoreService.cs` — Auto-discovery (`BaseDirectory` + `Downloads`), timestamp tie-breaking, corrupt-file resilience, read-only fallback save, and explicit import/export.
- `src/GameSaveManager.Core/Services/SyncCodeService.cs` — `GSM1:` GZip+Base64 encoder and dual GZip/plain Base64 decoder.
- `src/GameSaveManager.Core/Services/SaveFolderChangeDetector.cs` — Shared-read SHA-256 directory state fingerprinting for Auto-Backup change detection.
- `src/GameSaveManager.Core/Services/BackupService.cs` — Shared-read `ZipArchive` builder for timestamped manual backups and atomic `.tmp` rolling `AutoBackup_<Game>.zip` archives.
- `src/GameSaveManager.Core/Services/RestoreService.cs` — Safe Clean Replace restore with path guard, Zip-Slip pre-flight validation, rollback snapshot creation, read-only attribute clearing, and extraction.
- `src/GameSaveManager.Core/Services/GoogleDriveUrlParser.cs` — Folder ID extractor from Google Drive URLs and safe `http`/`https` browser URL validator.
- `src/GameSaveManager.Core/Services/GoogleDriveClient.cs` — `credentials.json` loader, loopback OAuth 2.0 PKCE (`drive.file` scope) + `drive_token.json` persistence, multipart upload, and rolling in-place `UpsertRollingFileAsync` (`GET` + `PATCH` + `404` fallback).
- `src/GameSaveManager.Core/Services/AutoBackupCoordinator.cs` — Session-scoped timer tick orchestrator with `SemaphoreSlim` concurrency guard and per-profile fingerprint tracking.
- `src/GameSaveManager.App/GameSaveManager.App.csproj` — `net8.0-windows` WinForms executable (`EnableWindowsTargeting=true`, `ApplicationManifest=app.manifest`, single-file publish properties).
- `src/GameSaveManager.App/app.manifest` — Embedded Win32 manifest enforcing `requestedExecutionLevel level="asInvoker"` and `PerMonitorV2` DPI awareness.
- `src/GameSaveManager.App/Program.cs` — `[STAThread]` WinForms bootstrap.
- `src/GameSaveManager.App/Services/WindowsShellLauncher.cs` — Safe `UseShellExecute = true` URL launcher and `explorer.exe /select,"<path>"` file highlighter.
- `src/GameSaveManager.App/Forms/MainForm.cs` — Main desktop GUI (profile list/editor, `%USERPROFILE%` helper, Config Export/Import, Copy/Paste Sync Code, Hybrid vs Direct API toggle, Auto-Backup Timer toggle + interval dropdown, One-Click Backup/Restore, Activity Log).
- `tests/GameSaveManager.Tests/GameSaveManager.Tests.csproj` — `net8.0` xUnit test suite + published binary/manifest verification tests.
- `README.md` & `VERIFICATION_CHECKLIST.md` — Build command, usage guide, and non-admin verification checklist.

---

### Task 1: Solution Scaffolding, Models, & Path/Filename Safety (`PathPortabilityHelper`)

**Files:**
- Create: `GameSaveManager.sln`
- Create: `src/GameSaveManager.Core/GameSaveManager.Core.csproj`
- Create: `src/GameSaveManager.Core/Models/GameProfile.cs`
- Create: `src/GameSaveManager.Core/Models/ProfileStoreData.cs`
- Create: `src/GameSaveManager.Core/Services/PathPortabilityHelper.cs`
- Test: `tests/GameSaveManager.Tests/GameSaveManager.Tests.csproj`
- Test: `tests/GameSaveManager.Tests/PathPortabilityHelperTests.cs`

**Interfaces:**
- Consumes: none (foundation task; ensure `.NET 8 SDK` is installed in build environment).
- Produces:
  - `GameProfile` (`string Id`, `string DisplayName`, `string SourceSaveFolderPath`, `string GoogleDriveFolderUrl`)
  - `ProfileStoreData` (`int SchemaVersion = 1`, `DateTimeOffset UpdatedAtUtc`, `string? SelectedProfileId`, `bool PreferDirectDriveUpload = true`, `bool AutoBackupEnabled = false`, `int AutoBackupIntervalMinutes = 10`, `List<GameProfile> Profiles`)
  - `EnvironmentPaths` record (`string UserProfile`, `string Documents`, `string Desktop`, `string Downloads`, `string AppData`, `string LocalAppData`, `string SavedGames`, `string WindowsDir`, `string ProgramFiles`, `string ProgramFilesX86`) with `EnvironmentPaths.FromCurrentEnvironment()`
  - `PathPortabilityHelper.ExpandPath(string rawPath, IDictionary<string, string>? envOverrides = null) -> string`
  - `PathPortabilityHelper.ConvertToPortableUserProfilePath(string rawPath, string userProfilePath) -> string`
  - `PathPortabilityHelper.SanitizeFileNameSegment(string rawName) -> string`
  - `PathPortabilityHelper.IsDangerousRestoreTarget(string expandedTargetPath, EnvironmentPaths envPaths, out string reason) -> bool`
  - `PathPortabilityHelper.ResolveWritableDirectory(string preferredDir, string fallbackDir) -> (string DirectoryPath, bool UsedFallback)`

- [ ] **Step 1: Bootstrap `.NET 8` solution and write failing tests in `tests/GameSaveManager.Tests/PathPortabilityHelperTests.cs`**

Create `GameSaveManager.sln`, `src/GameSaveManager.Core/GameSaveManager.Core.csproj`, `tests/GameSaveManager.Tests/GameSaveManager.Tests.csproj`, model classes, and tests asserting:
- `SanitizeFileNameSegment("Marvel's Spider-Man: Miles Morales?..")` returns `"Marvel's_Spider-Man_Miles_Morales"` (illegal chars `<>:"/\|?*` stripped/replaced, trailing dots/spaces removed).
- `SanitizeFileNameSegment("CON")` and `SanitizeFileNameSegment("   ")` return safe non-empty non-device names (`"_CON"`, `"GameSave"`).
- `ConvertToPortableUserProfilePath(@"C:\Users\Alex\Documents\Spider-Man\123", @"C:\Users\Alex")` returns @"%USERPROFILE%\Documents\Spider-Man\123", and `ExpandPath` with `USERPROFILE=/tmp/kiosk` resolves it cleanly.
- `IsDangerousRestoreTarget` returns `true` for filesystem root (`/` or `C:\`), `UserProfile` itself, `Documents` itself, `Desktop` itself, `Downloads` itself, `AppData`, `WindowsDir`, and `ProgramFiles`, and `false` for a game subfolder like `Documents/Spider-Man/76561197`.
- `ResolveWritableDirectory` picks `preferredDir` when writable and falls back to `fallbackDir` when `preferredDir` is read-only (`chmod 0555` in test).

- [ ] **Step 2: Run tests to verify failure**

Run: `dotnet test tests/GameSaveManager.Tests/GameSaveManager.Tests.csproj --filter PathPortabilityHelperTests`
Expected: FAIL (missing `PathPortabilityHelper` methods / not implemented).

- [ ] **Step 3: Implement models and `PathPortabilityHelper`**

Implement cross-platform Windows+POSIX path normalization for `%VAR%` expansion (expanding `%KEY%` case-insensitively across `envOverrides ?? Environment.GetEnvironmentVariables()` in addition to `Environment.ExpandEnvironmentVariables` so Windows-style `%USERPROFILE%\...` expands identically in Linux unit tests and Windows runtime), reserved Win32 device name detection (`CON`, `PRN`, `AUX`, `NUL`, `COM1`..`COM9`, `LPT1`..`LPT9`), dangerous path canonical comparison, and probe-file writability testing.

- [ ] **Step 4: Run tests to verify pass**

Run: `dotnet test tests/GameSaveManager.Tests/GameSaveManager.Tests.csproj --filter PathPortabilityHelperTests`
Expected: PASS (all `PathPortabilityHelperTests` green).

- [ ] **Step 5: Commit**

```bash
git add GameSaveManager.sln src/GameSaveManager.Core tests/GameSaveManager.Tests
git commit -m "feat(core): add profile models and path/filename safety helpers"
```

---

### Task 2: Wipe-Proof Profile Store Auto-Discovery & Base64 Sync Code

**Files:**
- Create: `src/GameSaveManager.Core/Services/ProfileStoreService.cs`
- Create: `src/GameSaveManager.Core/Services/SyncCodeService.cs`
- Test: `tests/GameSaveManager.Tests/ProfileStoreAndSyncCodeTests.cs`

**Interfaces:**
- Consumes: `GameProfile`, `ProfileStoreData`, `PathPortabilityHelper.ResolveWritableDirectory` from Task 1.
- Produces:
  - `ProfileLoadResult` record (`ProfileStoreData Data`, `string ActiveFilePath`, `string SourceDescription`, `string? WarningMessage`)
  - `ProfileStoreService.DiscoverAndLoad(string baseDir, string downloadsDir, string desktopFallbackDir) -> ProfileLoadResult`
  - `ProfileStoreService.Save(ProfileStoreData data, string preferredDir, string fallbackDir) -> string` (updates `UpdatedAtUtc`, writes formatted JSON atomically, returns saved `profiles.json` path)
  - `ProfileStoreService.ExportToFile(ProfileStoreData data, string destinationFilePath) -> string`
  - `ProfileStoreService.ImportFromFile(string sourceFilePath) -> ProfileStoreData`
  - `SyncCodeService.Encode(ProfileStoreData data) -> string`
  - `SyncCodeService.Decode(string syncCode) -> ProfileStoreData`

- [ ] **Step 1: Write failing tests in `tests/GameSaveManager.Tests/ProfileStoreAndSyncCodeTests.cs`**

Assert:
- Startup with neither file returns empty default `ProfileStoreData` targeting `<baseDir>/profiles.json`.
- Startup with only `<downloadsDir>/profiles.json` loads all profiles, copies working `profiles.json` into writable `<baseDir>/profiles.json`, and sets `SourceDescription` mentioning `Downloads`.
- Startup with BOTH `<baseDir>/profiles.json` (older `UpdatedAtUtc`) and `<downloadsDir>/profiles.json` (newer `UpdatedAtUtc`) selects the newer `Downloads` config.
- Startup where `<downloadsDir>/profiles.json` contains corrupt/truncated JSON (`"{broken"`) does NOT throw—loads valid `<baseDir>/profiles.json` and populates `WarningMessage`.
- `Save` falls back to `<desktopFallbackDir>/profiles.json` when `<baseDir>` is read-only.
- `SyncCodeService.Encode` produces a compact `GSM1:` Base64 string; `SyncCodeService.Decode` restores identical profiles/settings even with leading/trailing spaces and embedded line breaks; `Decode` also accepts plain uncompressed Base64 UTF-8 JSON and throws `FormatException` with a clear message on invalid text.

- [ ] **Step 2: Run tests to verify failure**

Run: `dotnet test tests/GameSaveManager.Tests/GameSaveManager.Tests.csproj --filter ProfileStoreAndSyncCodeTests`
Expected: FAIL.

- [ ] **Step 3: Implement `ProfileStoreService` and `SyncCodeService`**

Use camelCase `JsonSerializerOptions` (`PropertyNameCaseInsensitive = true`, `WriteIndented = true` for disk files, compact for Sync Code). In `SyncCodeService.Encode`, GZip UTF-8 JSON bytes and prefix `"GSM1:" + Convert.ToBase64String(...)`. In `Decode`, strip all whitespace (`\r`, `\n`, `' '`, `\t`), inspect `"GSM1:"` prefix (decompress GZip with a 4 MB safety cap to prevent zip-bomb paste attacks), otherwise decode plain Base64 UTF-8 JSON.

- [ ] **Step 4: Run tests to verify pass**

Run: `dotnet test tests/GameSaveManager.Tests/GameSaveManager.Tests.csproj --filter ProfileStoreAndSyncCodeTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/GameSaveManager.Core/Services/ProfileStoreService.cs src/GameSaveManager.Core/Services/SyncCodeService.cs tests/GameSaveManager.Tests/ProfileStoreAndSyncCodeTests.cs
git commit -m "feat(core): add wipe-proof profiles.json auto-discovery and Base64 sync codes"
```

---

### Task 3: Save Folder Fingerprinting, Timestamped Backup, & Atomic Rolling Auto-Backup

**Files:**
- Create: `src/GameSaveManager.Core/Services/SaveFolderChangeDetector.cs`
- Create: `src/GameSaveManager.Core/Services/BackupService.cs`
- Test: `tests/GameSaveManager.Tests/BackupAndFingerprintTests.cs`

**Interfaces:**
- Consumes: `GameProfile`, `PathPortabilityHelper` from Task 1.
- Produces:
  - `FolderFingerprintResult` record (`bool FolderExists`, `int FileCount`, `string? FingerprintHex`)
  - `SaveFolderChangeDetector.ComputeFingerprint(string expandedFolderPath) -> FolderFingerprintResult`
  - `BackupResult` record (`string ZipFilePath`, `int FileCount`, `long ZipSizeBytes`, `bool UsedFallbackDirectory`, `string FolderFingerprintHex`)
  - `BackupService.CreateTimestampedBackup(GameProfile profile, string preferredBackupsDir, string fallbackBackupsDir, DateTime timestampLocal, bool allowEmptyFolder = false, IDictionary<string, string>? envOverrides = null) -> BackupResult`
  - `BackupService.CreateRollingAutoBackup(GameProfile profile, string preferredBackupsDir, string fallbackBackupsDir, IDictionary<string, string>? envOverrides = null) -> BackupResult`

- [ ] **Step 1: Write failing tests in `tests/GameSaveManager.Tests/BackupAndFingerprintTests.cs`**

Assert:
- `ComputeFingerprint` returns identical SHA-256 hex across repeated calls on unchanged files, and changes immediately when a nested file's bytes or `LastWriteTimeUtc` changes or a file is added/deleted.
- `CreateTimestampedBackup` for `"Spider-Man: Remastered"` at `2026-11-15 14:30:05` creates `Backups/Spider-Man_Remastered_2026-11-15_14-30.zip` with archive entries rooted directly inside the save folder (`slot0.sav`, `config/settings.ini`, forward-slash normalized zip entry paths).
- Calling `CreateTimestampedBackup` twice in the same minute creates `..._2026-11-15_14-30_05.zip` (or `_2`) instead of overwriting the existing backup.
- `CreateTimestampedBackup` throws `InvalidOperationException` on missing folder or 0-file folder when `allowEmptyFolder == false`.
- **Live-lock test (Review Focus #1):** While a test holds an open `new FileStream(saveFile, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite)` on `slot0.sav`, both `ComputeFingerprint` and `CreateRollingAutoBackup` succeed without `IOException` and archive the exact bytes of `slot0.sav`.
- `CreateRollingAutoBackup` writes `Backups/AutoBackup_Spider-Man_Remastered.zip`, overwrites it atomically on subsequent saves leaving zero leftover `.tmp` files, and falls back to `fallbackBackupsDir` when `preferredBackupsDir` parent is read-only.

- [ ] **Step 2: Run tests to verify failure**

Run: `dotnet test tests/GameSaveManager.Tests/GameSaveManager.Tests.csproj --filter BackupAndFingerprintTests`
Expected: FAIL.

- [ ] **Step 3: Implement `SaveFolderChangeDetector` and `BackupService`**

Walk files deterministically (`Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)` sorted ordinal by normalized relative forward-slash path), skipping temporary artifacts if deleted mid-scan. Stream each file into `ZipArchive` using `new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)`. Build zip into a `.<name>.<guid>.tmp` file in target `Backups` folder first, then `File.Move(tmpPath, finalZipPath, overwrite: true)`.

- [ ] **Step 4: Run tests to verify pass**

Run: `dotnet test tests/GameSaveManager.Tests/GameSaveManager.Tests.csproj --filter BackupAndFingerprintTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/GameSaveManager.Core/Services/SaveFolderChangeDetector.cs src/GameSaveManager.Core/Services/BackupService.cs tests/GameSaveManager.Tests/BackupAndFingerprintTests.cs
git commit -m "feat(core): add shared-read zip backup, rolling auto-backup, and folder fingerprinting"
```

---

### Task 4: Safe Clean Replace Restore with Zip-Slip Guard & Pre-Restore Snapshot

**Files:**
- Create: `src/GameSaveManager.Core/Services/RestoreService.cs`
- Test: `tests/GameSaveManager.Tests/RestoreServiceTests.cs`

**Interfaces:**
- Consumes: `GameProfile`, `EnvironmentPaths`, `PathPortabilityHelper` from Task 1; shared zip builder logic from Task 3.
- Produces:
  - `RestoreResult` record (`int RestoredFileCount`, `string TargetSaveFolderPath`, `string? PreRestoreSnapshotZipPath`)
  - `RestoreService.RestoreCleanReplace(string zipFilePath, GameProfile profile, string preferredBackupsDir, string fallbackBackupsDir, EnvironmentPaths envPaths, DateTime timestampLocal, IDictionary<string, string>? envOverrides = null) -> RestoreResult`

- [ ] **Step 1: Write failing tests in `tests/GameSaveManager.Tests/RestoreServiceTests.cs`**

Assert:
- Restoring into a non-existent nested save path (`%USERPROFILE%/Documents/MyGame/76561197`) creates all missing parent directories, extracts all files/subfolders, and sets `PreRestoreSnapshotZipPath == null`.
- Restoring into an existing save folder containing a stale file (`stale_autosave.sav` marked `FileAttributes.ReadOnly`) plus `slot1.sav` first snapshots those existing files into `Backups/MyGame_pre-restore_2026-11-15_14-35-10.zip`, deletes `stale_autosave.sav`, and extracts the clean archive contents.
- **Dangerous path guard:** Attempting to restore when `profile.SourceSaveFolderPath` points to `envPaths.Documents` or `envPaths.UserProfile` throws `InvalidOperationException` before touching any file.
- **Pre-flight Zip-Slip & corrupt zip guard (Review Focus #5):** Attempting to restore a corrupt `.zip`, an empty 0-file `.zip`, or a crafted `.zip` containing `../outside.txt` throws `InvalidDataException` and leaves existing files in the target save folder untouched (and creates no orphan partial extractions).

- [ ] **Step 2: Run tests to verify failure**

Run: `dotnet test tests/GameSaveManager.Tests/GameSaveManager.Tests.csproj --filter RestoreServiceTests`
Expected: FAIL.

- [ ] **Step 3: Implement `RestoreService`**

Validate `IsDangerousRestoreTarget` first, then open the `.zip` and verify >= 1 file entry and canonical path prefix containment (`Path.GetFullPath(Path.Combine(fullTargetDir, normalizedEntry)).StartsWith(fullTargetDirWithSep, StringComparison)`), then snapshot existing target folder if non-empty, strip `FileAttributes.ReadOnly` recursively, clear target folder contents, and extract entries cleanly preserving entry modification timestamps.

- [ ] **Step 4: Run tests to verify pass**

Run: `dotnet test tests/GameSaveManager.Tests/GameSaveManager.Tests.csproj --filter RestoreServiceTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/GameSaveManager.Core/Services/RestoreService.cs tests/GameSaveManager.Tests/RestoreServiceTests.cs
git commit -m "feat(core): add Safe Clean Replace restore with rollback snapshot and Zip-Slip guard"
```

---

### Task 5: Google Drive URL Parser, Direct Drive API Client (Multipart + Rolling Upsert), & Auto-Backup Coordinator

**Files:**
- Create: `src/GameSaveManager.Core/Services/GoogleDriveUrlParser.cs`
- Create: `src/GameSaveManager.Core/Services/GoogleDriveClient.cs`
- Create: `src/GameSaveManager.Core/Services/AutoBackupCoordinator.cs`
- Test: `tests/GameSaveManager.Tests/GoogleDriveAndAutoBackupTests.cs`

**Interfaces:**
- Consumes: `GameProfile`, `BackupService`, `SaveFolderChangeDetector`, `BackupResult` from Tasks 1 & 3.
- Produces:
  - `GoogleDriveUrlParser.TryExtractFolderId(string? urlOrId) -> string?`
  - `GoogleDriveUrlParser.IsSafeBrowserHttpUrl(string? url) -> bool`
  - `GoogleOAuthCredentials` (`string ClientId`, `string? ClientSecret`, `string AuthUri`, `string TokenUri`) with `GoogleOAuthCredentials.LoadFromFile(string credentialsJsonPath)` & `HasCredentialsFile(string baseDir, out string path)`
  - `GoogleOAuthToken` (`string AccessToken`, `string? RefreshToken`, `DateTimeOffset ExpiresAtUtc`)
  - `GoogleDriveUploadResult` record (`string FileId`, `string FileName`, `string? WebViewLink`, `bool UpdatedExistingFile`)
  - `IGoogleDriveUploader` interface (`Task EnsureAuthenticatedAsync(CancellationToken ct)`, `Task<GoogleDriveUploadResult> UploadNewFileAsync(string zipPath, string? folderId, IProgress<long>? progress, CancellationToken ct)`, `Task<GoogleDriveUploadResult> UpsertRollingFileAsync(string zipPath, string remoteFileName, string? folderId, CancellationToken ct)`)
  - `GoogleDriveClient : IGoogleDriveUploader` (accepts injectable `HttpClient`, `credentialsPath`, `tokenCachePath`, and `Func<string, Task> openBrowserCallback`)
  - `AutoBackupTickOutcome` enum (`SkippedFolderMissingOrEmpty`, `SkippedNoChanges`, `SkippedBusy`, `UploadedRollingBackup`)
  - `AutoBackupTickResult` record (`AutoBackupTickOutcome Outcome`, `string? LocalZipPath`, `string? RemoteFileId`, `bool UpdatedExistingRemoteFile`, `string Message`)
  - `AutoBackupCoordinator` (`SemaphoreSlim OperationLock`, `void RecordCompletedBackupFingerprint(string profileId, string fingerprintHex)`, `Task<AutoBackupTickResult> RunTickAsync(GameProfile profile, string preferredBackupsDir, string fallbackBackupsDir, IGoogleDriveUploader uploader, IDictionary<string, string>? envOverrides = null, CancellationToken ct = default)`)

- [ ] **Step 1: Write failing tests in `tests/GameSaveManager.Tests/GoogleDriveAndAutoBackupTests.cs`**

Assert:
- `TryExtractFolderId` extracts folder IDs from `https://drive.google.com/drive/folders/1AbC_dEf-123?usp=drive_link`, `https://drive.google.com/drive/u/2/folders/1AbC_dEf-123`, `https://drive.google.com/open?id=1AbC_dEf-123`, and returns `null` for generic `https://drive.google.com/drive/my-drive`.
- `IsSafeBrowserHttpUrl` accepts `https://drive.google.com/...` and rejects `cmd.exe`, `file:///C:/Windows/System32/calc.exe`, and `javascript:alert(1)`.
- `GoogleOAuthCredentials.LoadFromFile` parses standard Google Cloud `"installed"` (and `"web"`) `credentials.json` files.
- Using a fake `HttpMessageHandler`:
  - Expired `drive_token.json` refreshes automatically via `refresh_token` before uploading.
  - `UploadNewFileAsync` sends `POST https://www.googleapis.com/upload/drive/v3/files?uploadType=multipart&fields=id,name,webViewLink` with parent folder ID and zip payload.
  - **Rolling upsert & quote-escaping test (Review Focus #3 & #4):** `UpsertRollingFileAsync` for `"AutoBackup_Baldur's_Gate_3.zip"` escapes the apostrophe in the `GET /drive/v3/files?q=` query (`name = 'AutoBackup_Baldur\'s_Gate_3.zip'`), uses `PATCH /upload/drive/v3/files/<id>?uploadType=media` when an existing file ID is returned, and when a cached file ID returns `404 Not Found` on `PATCH`, automatically retries with `POST multipart` to recreate the rolling file and caches the new ID.
- `AutoBackupCoordinator.RunTickAsync`:
  - First tick with modified files creates `AutoBackup_<Game>.zip` and uploads (`UploadedRollingBackup`).
  - Second tick with no save changes returns `SkippedNoChanges` and makes zero Drive HTTP calls.
  - Modifying a save file triggers `UploadedRollingBackup` updating the same rolling Drive file (`UpdatedExistingRemoteFile == true`).
  - Returns `SkippedBusy` immediately without blocking when `OperationLock` is already held by a manual backup/restore.

- [ ] **Step 2: Run tests to verify failure**

Run: `dotnet test tests/GameSaveManager.Tests/GameSaveManager.Tests.csproj --filter GoogleDriveAndAutoBackupTests`
Expected: FAIL.

- [ ] **Step 3: Implement `GoogleDriveUrlParser`, `GoogleDriveClient`, and `AutoBackupCoordinator`**

Implement loopback OAuth 2.0 PKCE (`S256` code challenge, `TcpListener(IPAddress.Loopback, 0)`, HTML success response page in browser, token exchange & refresh saved to `drive_token.json`), Drive v3 multipart upload & rolling query+`PATCH` media update with `404` fallback, and `AutoBackupCoordinator` using `OperationLock.WaitAsync(0)` on timer ticks so ticks skip gracefully if a manual operation is active.

- [ ] **Step 4: Run tests to verify pass**

Run: `dotnet test tests/GameSaveManager.Tests/GameSaveManager.Tests.csproj --filter GoogleDriveAndAutoBackupTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/GameSaveManager.Core/Services/GoogleDriveUrlParser.cs src/GameSaveManager.Core/Services/GoogleDriveClient.cs src/GameSaveManager.Core/Services/AutoBackupCoordinator.cs tests/GameSaveManager.Tests/GoogleDriveAndAutoBackupTests.cs
git commit -m "feat(core): add Google Drive OAuth PKCE uploader, rolling upsert, and auto-backup coordinator"
```

---

### Task 6: WinForms Desktop Application (`GameSaveManager.App`), `asInvoker` Single-File `.exe` Build, & Verification Deliverables

**Files:**
- Create: `src/GameSaveManager.App/GameSaveManager.App.csproj`
- Create: `src/GameSaveManager.App/app.manifest`
- Create: `src/GameSaveManager.App/Program.cs`
- Create: `src/GameSaveManager.App/Services/WindowsShellLauncher.cs`
- Create: `src/GameSaveManager.App/Forms/MainForm.cs`
- Create: `README.md`
- Create: `VERIFICATION_CHECKLIST.md`
- Test: `tests/GameSaveManager.Tests/PublishedExecutableVerificationTests.cs`

**Interfaces:**
- Consumes: All models and services from `GameSaveManager.Core` (Tasks 1–5).
- Produces:
  - Standalone `publish/GameSaveManager.exe` (`win-x64`, self-contained, single-file, embedded `asInvoker` manifest)
  - `README.md` & `VERIFICATION_CHECKLIST.md`

- [ ] **Step 1: Write failing binary/manifest compliance test in `tests/GameSaveManager.Tests/PublishedExecutableVerificationTests.cs`**

Write tests inspecting `src/GameSaveManager.App/app.manifest`, `src/GameSaveManager.App/GameSaveManager.App.csproj`, and (when present at `<repoRoot>/publish/GameSaveManager.exe`) verifying:
- `app.manifest` contains `requestedExecutionLevel` with `level="asInvoker"` and `uiAccess="false"`, and does NOT contain `requireAdministrator` or `highestAvailable`.
- `GameSaveManager.App.csproj` has zero `<PackageReference>` items, sets `ApplicationManifest` to `app.manifest`, `OutputType` to `WinExe`, `EnableWindowsTargeting` to `true`.
- Source scan across `src/` confirms zero references to `HKEY_LOCAL_MACHINE`, `Registry.LocalMachine`, `SpecialFolder.ProgramFiles`, `SpecialFolder.Windows`, `SetWindowsHookEx`, or `schtasks`.
- Published `publish/GameSaveManager.exe` exists as a single `.exe` file in `publish/` (no loose `.dll` files alongside it), starts with valid `MZ` / PE32+ (`0x8664` x64) headers, and embeds the UTF-8 manifest bytes containing `level="asInvoker"`.

- [ ] **Step 2: Run test to verify failure**

Run: `dotnet test tests/GameSaveManager.Tests/GameSaveManager.Tests.csproj --filter PublishedExecutableVerificationTests`
Expected: FAIL (`app.manifest` / `GameSaveManager.App` / `publish/GameSaveManager.exe` not created yet).

- [ ] **Step 3: Implement `GameSaveManager.App` (`app.manifest`, `WindowsShellLauncher`, `MainForm`, `Program`), publish `GameSaveManager.exe`, and write `README.md` + `VERIFICATION_CHECKLIST.md`**

Implement `MainForm` cleanly in code (high-DPI `AutoScaleMode.Dpi`, split layout with Profile List + CRUD on left; Game Name, Save Folder Path + `Browse Folder...` + `Open Folder` + `Use %USERPROFILE%`, Google Drive Folder URL + `Open Drive` + `Save Profile` on top-right; Upload Mode radio toggle (`Zero-Setup Hybrid` vs `Direct Google Drive API` auto-detecting `credentials.json`), `[ ] Auto-Backup while window is open` checkbox + `5 / 10 / 15 / 30 min` dropdown wired to `System.Windows.Forms.Timer` + upfront `EnsureAuthenticatedAsync` check when toggled on, large `One-Click Backup` and `One-Click Restore (.zip)...` buttons, top Config bar with `Export Config`, `Import Config...`, `Copy Sync Code`, `Paste Sync Code`, and bottom timestamped Activity Log).

Add `GameSaveManager.App` to `GameSaveManager.sln`, then publish standalone single-file `GameSaveManager.exe`:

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

Document the exact build command, workflow instructions, OAuth `credentials.json` setup, Auto-Backup Timer usage, and security/non-admin checklist in `README.md` and `VERIFICATION_CHECKLIST.md`.

- [ ] **Step 4: Run full test suite including binary/manifest verification**

Run: `dotnet test GameSaveManager.sln -v normal`
Expected: PASS (all unit, integration, and published `.exe` PE/manifest verification tests pass with 0 warnings/errors).

- [ ] **Step 5: Commit**

```bash
git add GameSaveManager.sln src/GameSaveManager.App README.md VERIFICATION_CHECKLIST.md tests/GameSaveManager.Tests/PublishedExecutableVerificationTests.cs .gitignore
git commit -m "feat(app): implement WinForms GUI, auto-backup timer, single-file win-x64 build, and verification docs"
```
