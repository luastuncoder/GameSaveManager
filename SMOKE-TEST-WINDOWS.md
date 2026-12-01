# Runtime Smoke Test — run on Windows (proof of work)

Publish artifact: `publish/GameSaveManager.exe` (commits `a2f926e` + `e4005d1`, 96/96 tests green).

## Build first (Windows machine — required from 2026-12-01 sessions onward)

The build sandbox can no longer reach `dot.net` / `nuget.org` / GitHub release assets
(egress allowlist tightened — see HANDOFF.md "Toolchain note"), so the artifact is now
built **on Windows**, on the same box that runs the smoke test:

```powershell
powershell -ExecutionPolicy Bypass -File scripts\publish-windows.ps1
```

The script runs the exact HANDOFF publish command, then the binary gate checks
(PE `0x8664`, whole-file `asInvoker` scan, ICO payload). When it prints
`PUBLISH + BINARY GATE: ALL OK`, continue below. Then run `dotnet test GameSaveManager.sln`
(publish-before-test order still applies: 95/96 until the exe exists, 96/96 after).

## 0. Crash-log baseline
Note the line count of `GameSaveManager-crash.log` (exe dir → Desktop → Downloads fallback chain).
After the whole smoke test, the file must have **zero new entries**. Repeats are deduped into one
dialog per session, so the LOG is the source of truth, not your memory of dialogs.

## 1. Window chrome (all three windows)
- [ ] Launches **centered**, fully on-screen even at 150% DPI (clamped to work area before show)
- [ ] Custom caption: icon + "GameSaveManager — Cloud Save Launcher" left; ─ □ ✕ right
- [ ] Drag by caption moves; double-click caption maximizes/restores (glyph flips to ❐)
- [ ] Every resize edge works (6px invisible border); maximize respects taskbar
- [ ] Win+Left / Win+Right snap; Alt+F4 closes; taskbar right-click → Move works
- [ ] Open **Set Cover** and **Browse…** (kiosk picker): own caption works, ✕ closes, Esc behavior intact
- [ ] Open **Paste Sync Code** dialog: same caption checks

## 2. Every dialog opens AND closes
Set Cover → picker opens → Cancel closes. Every Browse… (save folder, drive URLs, import/export,
zip restore) → opens AND closes via Cancel / ✕ / its own confirm. Open Folder / Open Drive / Open
App Config → shell opens (not a dialog, verify no crash entry).

## 3. Tabs + motion
- [ ] All 3 tabs switch; content fades in (180 ms); accent underline **slides** (200 ms)
- [ ] Card hover: lifts −2px, scales 1.02, accent border (no glow blur)
- [ ] BACKUP NOW: idle shimmer sweeps every ~5 s (250 ms sweep), hover brightens (brush swap)
- [ ] Run a backup: spinning ring + % label appears; frozen horizontal bar must NOT appear
- [ ] Accent dropdown: switch theme → buttons, underline, ring, selected card, focus borders all follow

## 4. Typography + layout
- [ ] Headers/buttons/caption render in **Chakra Petch** (technical squared glyphs — if it looks like
      plain Segoe UI, the pack-URI font failed; report it, don't shrug)
- [ ] No "Spider-…" / "New Ga…" / "Ready to ba…" clipping: long titles ellipsize WITH full-text
      tooltips on cards, hero title, save stats, resolved path, sync-summary config path
- [ ] Tab 3 lower half: SYNC SUMMARY card fills the dead space
- [ ] No clipped edges at 820×540 (minimum) and at 1600×900

## 5. Screenshots to capture (attach to the reply thread)
1. Main window, Overview tab (card hover on one card — hover state visible)
2. Game Paths tab
3. Cloud Sync tab (Sync Summary visible)
4. Kiosk picker dialog open
5. Backup running (progress ring visible)

## 6. Final gate
`GameSaveManager-crash.log` — zero new lines vs step 0. Any entry = failure; paste the full log.
