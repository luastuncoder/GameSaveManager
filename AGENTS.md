# Workspace Agent Instructions — Superpowers (`obra/superpowers` v7.0.2)

Superpowers is installed in this workspace under `.agents/skills/` (and `.claude/skills/`), locked via `skills-lock.json`.

## Bootstrap (`using-superpowers`)

<EXTREMELY-IMPORTANT>
Before responding to or acting on any task — including asking clarifying questions, exploring files, writing plans, debugging, or writing code — check whether one of the installed skills below applies.

If there is even a 1% chance a skill applies:
1. Load its full instructions by reading `.agents/skills/<skill-name>/SKILL.md` with `read_file`.
2. Announce `"Using <skill-name> to <purpose>"` and follow the skill workflow strictly.
3. Process skills (`brainstorming`, `systematic-debugging`) take priority before implementation skills.
</EXTREMELY-IMPORTANT>

## Installed Skills (`.agents/skills/<name>/SKILL.md`)

| Skill | When to Invoke |
|---|---|
| `using-superpowers` | Session start — establishes how to find and invoke skills before acting |
| `brainstorming` | Before any creative work — creating features, building apps/components, adding functionality, or planning anything new |
| `using-git-worktrees` | When starting feature work needing branch/worktree isolation or before executing plans |
| `writing-plans` | When you have an approved spec or requirements for a multi-step task, before touching code |
| `executing-plans` | When executing an implementation plan inline in the current session |
| `subagent-driven-development` | When executing implementation plans with independent tasks (falls back to `executing-plans` when no subagent tool is available) |
| `dispatching-parallel-agents` | When facing 2+ independent tasks without shared state |
| `test-driven-development` | Before writing implementation code for any feature or bugfix (RED-GREEN-REFACTOR) |
| `systematic-debugging` | When encountering any bug, test failure, or unexpected behavior, before proposing fixes |
| `verification-before-completion` | Before claiming work is complete, fixed, or passing — run verification commands first |
| `requesting-code-review` | When completing tasks, implementing major features, or before merging |
| `receiving-code-review` | When receiving code review feedback, before implementing suggestions |
| `finishing-a-development-branch` | When implementation is complete and all tests pass, to decide merge/PR/cleanup |
| `writing-skills` | When creating, editing, or testing agent skills |
| `diagnosing-superpowers` | When diagnosing why a Superpowers session misbehaved |

## Tool Mapping (Arena Agent Mode)

Skills speak in harness-agnostic actions. Resolve them to workspace tools as follows:

| Skill Action | Tool / Equivalent |
|---|---|
| Invoke / load a skill | `read_file` on `.agents/skills/<skill-name>/SKILL.md` |
| Ask clarifying questions | `ask_user` (structured options + custom input) or concise direct question |
| Read / create / edit files | `read_file`, `write_file`, `edit_file` |
| Run one-shot shell commands / tests / git | `bash` |
| Run long-lived servers / watchers | `start_process`, `get_process_output`, `stop_process` |
| Fetch web pages / search web | `fetch_page`, `web_search` |
| Task / checklist tracking | Maintain a markdown checklist in the plan file or `TODO.md` using `write_file` / `edit_file` |
| Subagent dispatch | No separate subagent spawn tool — execute inline following `executing-plans` and run independent shell/tool calls in parallel where supported |
