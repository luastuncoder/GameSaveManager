# NEW-CHAT STARTING PROMPT (paste this into the fresh chat)

I'm continuing an existing project. Clone my repo and read `HANDOFF.md` at the root
before doing anything else:

```
git clone https://github.com/luastuncoder/GameSaveManager.git
cd GameSaveManager
git checkout feat/game-save-manager   # if not the default branch
```

Context in one paragraph: **GameSaveManager** is a portable, non-admin (`asInvoker`)
Windows **WPF (.NET 8)** game-save backup manager for Google Drive / cloud-gaming VMs,
built for a **kiosk** environment. Branch `feat/game-save-manager`, 96/96 tests green.
`HANDOFF.md` holds: every standing constraint (kiosk bans — NEVER
OpenFileDialog/SaveFileDialog/FolderBrowserDialog/Microsoft.Win32; never touch
`GameSaveManager.ico` or `app.manifest`; motion = transforms + opacity only, 150–250 ms,
property-element EasingFunction, NEVER animate `Effect.*`; chamfered Steam-library shape
language; Chakra Petch embedded OFL font), the crash-log forensics (including the
"vacuous regex sweep" lesson: a sweep is only valid after its pattern proves RED on a
known-bad file), sandbox pitfalls, and the full rebuild/publish toolchain.

**First task — the still-pending runtime verification (Windows):**
I will run `publish/GameSaveManager.exe` on my Windows PC and report evidence back to you.
Use `SMOKE-TEST-WINDOWS.md` as the script. The acceptance evidence I must collect:
custom title bar on all 3 windows (drag, resize every edge, maximize/restore,
double-click caption, Win+arrows snap, Alt+F4), window opens centered and fully
on-screen at 150% DPI, every dialog opens AND closes (Set Cover, every Browse…,
Open Folder, Open Drive, each dialog's own buttons), all 3 tabs switch with sliding
accent underline, card hover lift, BACKUP NOW shimmer, spinning progress ring during
backup, the 5 screenshots, and **ZERO new entries in `GameSaveManager-crash.log`**
(the log is the source of truth — the global handler dedupes repeat dialogs).
If I report a failure or paste a crash log: root-cause it, write a regression test
that fails first, then fix — never claim success from build output alone.
