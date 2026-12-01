# HANDOFF — GameSaveManager (read this first in any new chat)

This file distills the entire working session. The git history carries the code; this
document carries the context, constraints, and unfinished verification.

## What this project is
Portable, non-admin (**asInvoker**) Windows game-save backup manager for Google Drive and
cloud-gaming VMs. UI layer: **.NET 8 WPF** (`src/GameSaveManager.App`), Core backend 1:1
port (`src/GameSaveManager.Core`), xUnit tests (`tests/GameSaveManager.Tests`).
Branch: `feat/game-save-manager`.

## State at handoff
- HEAD: `e4005d1` — Phase-2 "Steam library" gaming identity (see commit message).
- Before it: `a2f926e` — Color→Brush audit + WindowChrome custom title bars + work-area clamp.
- Test suite: **96/96 GREEN** (`dotnet test GameSaveManager.sln`).
- Published exe rebuilt at every step: `publish/GameSaveManager.exe` (single-file, win-x64).
- **UNFINISHED: Windows runtime smoke test** — this was developed on Linux; WPF cannot be
  executed there. `SMOKE-TEST-WINDOWS.md` is the script: chrome checks, every dialog opens
  AND closes, tab switching, backup run, screenshots (main/3 tabs/picker/ring), and the
  gate: **zero new entries in `GameSaveManager-crash.log`** (the log is the source of
  truth because the global handler dedupes repeat dialogs).
- `uploads/` holds the user's crash logs #1–#3 (root-cause evidence for past fixes).

## Crash-log forensics (all fixed, contract-tested)
1. `'#FF181F2C' invalid for 'Background'` — Color resources on Brush slots (App.xaml).
2. `'BackEase' invalid for 'EasingFunction'` ×38 — attribute syntax; must be property-element.
3. `'#FF131822' invalid for 'Background'` ×16 at `KioskPathPickerWindow.InitializeComponent`
   — `Background="{StaticResource CardColor}"`. THE LESSON: earlier "sweeps" were vacuous
   because their regexes anchored to the closing quote and ignored the `}` between key and
   quote. The fixed contract test (`XamlResourceReferences_NeverAssignColorResourcesToBrushTypedSlots`)
   anchors on the key and reports file:line. Never trust a sweep whose regex was never
   proven RED on a known-bad file.
4. Off-screen chrome (no crash log): 1080×700 DIP = 1620×1050 px at 150% DPI exceeded the
   monitor; caption buttons/resize borders were off-screen. Fixed with explicit
   `WindowChrome` + custom title bars on ALL THREE windows + `ClampWindowToWorkArea()`
   (WorkArea size clamp + VirtualScreen position clamp) before show.

## Standing constraints (do not violate)
- Kiosk environment: NEVER `OpenFileDialog`/`SaveFileDialog`/`FolderBrowserDialog`/
  `Microsoft.Win32` — only the WPF `KioskPathPickerWindow`/`SyncCodePromptWindow`.
- Do NOT touch `GameSaveManager.ico` (95,377 bytes, final) or `app.manifest` (asInvoker).
- Motion rules: animate transforms + opacity ONLY, 150–250 ms, property-element
  `EasingFunction`; NEVER animate `Effect.*` (hover = brush swap). Loops allowed only for
  functional indicators — whitelist `Pulse|RingSpin|Shimmer` (contract-tested).
- Shape language: chamfered/angular (no pill buttons); cover-first cards; Steam-library
  is the chosen reference direction.
- Typography: Chakra Petch Bold/SemiBold embedded as WPF `<Resource>` TTFs
  (`pack://application:,,,/Fonts/#Chakra Petch`, SIL OFL 1.1, `Fonts/OFL.txt`) — survives
  single-file publish. Body: Segoe UI.
- Tab headers escaped with `&amp;`; terminal log severity colors kept; auto-sync of
  profiles.json to Drive kept; drag-and-drop kept.
- Never claim success from build output alone; runtime evidence on Windows required.

## Rebuild toolchain (sandbox loses the SDK every session)

> **Toolchain note (2026-12-01 session — IMPORTANT):** the sandbox egress allowlist was
> tightened to ONLY `github.com`, `codeload.github.com`, `api.github.com`,
> `registry.npmjs.org`, `pypi.org`, `files.pythonhosted.org`. Blocked now: `dot.net`,
> `builds.dotnet.microsoft.com`, `download.visualstudio.microsoft.com`, `api.nuget.org`
> (restore impossible), `release-assets.githubusercontent.com` (GitHub release assets),
> `raw.githubusercontent.com` / `media.githubusercontent.com` (raw + LFS). The .NET SDK
> can no longer be installed in-sandbox, and even with one, NuGet restore and the
> win-x64 runtime packs would fail. Verified mirror attempts (dotnetdev-kr/cbodotnet
> community SDK builds, in-tree vendored SDK tarballs, `speakeasy-api/binaries-cache`,
> npm/pypi bundles) all dead-end on the blocked hosts — every in-tree tarball is an LFS
> pointer. **Fallback: build on Windows via `scripts/publish-windows.ps1`** — it runs
> the exact commands below plus the binary gate checks, on the same machine that runs
> the smoke test. Also note: `origin/main` is now a single squashed commit; the
> historical hashes (`e4005d1`, `a2f926e`, `5817b21`) no longer exist upstream.

```bash
curl -sSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
bash /tmp/dotnet-install.sh --channel 8.0 --install-dir /home/user/.local/dotnet
export PATH="/home/user/.local/dotnet:$PATH" DOTNET_ROOT=/home/user/.local/dotnet \
  DOTNET_CLI_HOME=/home/user/.cache/dotnet_home DOTNET_CLI_TELEMETRY_OPTOUT=1 \
  DOTNET_NOLOGO=1 NUGET_PACKAGES=/home/user/.cache/nuget TMPDIR=/home/user/.cache/tmp
dotnet build src/GameSaveManager.App/GameSaveManager.App.csproj -c Release -warnaserror

# IMPORTANT ORDER: publish BEFORE running the full suite.
# PublishedExecutableVerificationTests asserts publish/GameSaveManager.exe exists
# (the 69 MB artifact is gitignored by design), so on a fresh clone the suite is
# 95/96 until the publish step below has run. That failure is EXPECTED, not a bug.
rm -f publish/GameSaveManager.exe
dotnet publish src/GameSaveManager.App/GameSaveManager.App.csproj -c Release -r win-x64 \
  --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:DebugSymbols=false -o publish

dotnet test GameSaveManager.sln   # now 96/96
```
Binary checks: PE machine `0x8664`; search `asInvoker` across the WHOLE file (compressed
layout puts it past ~9 MB — a 400 KB prefix probe gives a false negative); ICO bytes in
first 200 KB. `dotnet test` builds only the tests project — always build the App first.

## Sandbox pitfalls learned
- Set git identity per session: `git config user.name "Agent"; git config user.email agent@arena.ai`.
- `.agents`/`.claude` get env-modified every turn → `git checkout -- .agents .claude`.
- Snapshot cap ~128 MB: keep `bin/`, `obj/` deleted and `publish/` small (artifacts are
  rebuildable; `publish/GameSaveManager.exe` is ~69–72 MB and is the largest allowed file).
- Writing C# regex via python/shell heredocs mangles backslashes — use `write_file` with
  verbatim strings (`@"..."`, quotes doubled) or `string.Format`/concatenation, never
  interpolated braces.
- XAML traps: TextBox uses Margin not Padding; `Drop=` not `DragDrop=`; keyed (never
  implicit) ScrollViewer style; per-template inline DropShadowEffect (shared Freezable is
  illegal); StackPanel.Triggers must be INSIDE the StackPanel.

## Key architecture facts
- `App.xaml.cs`: global Dispatcher/AppDomain handlers → `WriteCrashLog` (exe dir → Desktop
  → Downloads chain, never throws); `_recentDialogErrors` dedupe (one dialog per unique
  type+message; repeats logged-only; always `e.Handled=true`).
- `MainWindow.xaml.cs`: ctor = WireEvents + InitializeControlState only; config loads in
  `OnSourceInitialized` via `RunStartupStep` fault isolation; `ClampWindowToWorkArea`;
  `MoveTabUnderline` (shared sliding underline); `RefreshSyncSummary` (Tab-3 dashboard);
  `AccentThemeService` re-tints accent + hover gradients (all new chrome uses
  `DynamicResource AccentBrush`).
- `Theme/WindowChromeBehaviors.cs`: caption buttons + DragMove/dbl-click fallback shared
  by all windows. `Theme/WpfDarkTitleBarHelper.cs`: DWM dark caption. `Theme/CoverImageLoader.cs`.
- Core: `HexColorParser` (UI-free), `CustomFileSystemBrowserService.ResolveInitialDirectory`,
  `ProfileStoreService.Save(data, preferredDir, fallbackDir)`, `GoogleDriveClient(HttpClient,
  credentialsPath, tokenCachePath, Func<string,Task>)`.
- Test helpers: `WpfStartupResilienceTests` (13), `GamingIdentityTests` (5),
  `WpfLauncherContractTests` (11) — they glob all `.xaml` and assert the contracts above.

## Continuing in a new chat
1. Restore the repo (git bundle `GameSaveManager-5817b21.bundle` → `git clone` from it, or
   clone `https://github.com/luastuncoder/GameSaveManager.git` once pushed) — full history included.
2. Re-read `VERIFICATION_CHECKLIST.md` (rows 1–16) and run `SMOKE-TEST-WINDOWS.md` on a
   real Windows box; capture the 5 screenshots; verify zero new crash-log lines.
3. Reinstall the .NET SDK (commands above) before any build/test/publish.
4. `NEW-CHAT-PROMPT.md` is the ready-made opening prompt for the fresh chat.
