# SSAS Web Analysis Studio — Vibe Coding Kit

> **Purpose:** Install and operate the agent, skill, documentation, task, validation, and Git workflow for this project.  
> **Read when:** First setup, onboarding, or when the automation structure changes.  
> **Related:** [AGENTS.md](AGENTS.md), [.claude/CLAUDE.md](.claude/CLAUDE.md), [docs/INDEX.md](docs/INDEX.md), [docs/CUSTOMIZATION.md](docs/CUSTOMIZATION.md)  
> **Do not auto-load:** Detailed architecture or archived tasks unless a current task needs them.


This repository kit is tailored to the **SSAS Web Analysis Studio MVP**: a clean-room, browser-based exploration client for **Microsoft SSAS Tabular**, with a React + TypeScript frontend and an ASP.NET Core + ADOMD.NET backend.

The kit is intentionally split into small files. Claude Code is the primary adapter, while the source of truth remains tool-independent under `docs/` and `.vibe/`.

## Install

Copy every item in this package to the root of the target Git repository:

```text
.claude/
.vibe/
docs/
scripts/
AGENTS.md
README.md
.gitignore
```

Then:

1. Review [docs/CUSTOMIZATION.md](docs/CUSTOMIZATION.md).
2. Update `.vibe/project.yaml`.
3. Run `python scripts/detect-project-commands.py`.
4. Copy accepted suggestions into `.vibe/commands.yaml`.
5. Run `python scripts/audit-vibe-kit.py`.
6. Start Claude Code from the repository root.

## Minimum startup context

The default reading order is:

1. `.claude/CLAUDE.md` or `AGENTS.md`;
2. `docs/INDEX.md`;
3. `docs/STATE.md`;
4. only the domain documents directly needed by the task.

Never load the entire documentation tree without a documented reason.

## Start a task

Create a task file:

```bash
python scripts/create-task.py "Implement model explorer search"
```

Then run one of:

```text
/discover TASK-0002
/develop TASK-0002
/full-cycle TASK-0002
```

A direct natural-language prompt also works:

```text
Implement TASK-0002 using the project workflow. Keep context within the medium-task budget.
```

## Full development cycle

`/full-cycle` performs discovery, planning, implementation, tests, validation, review, documentation, Git review, and a Conventional Commit. It never pushes, creates a pull request, deletes branches, runs destructive resets, or changes production infrastructure without explicit authorization.

## Project-specific safety boundaries

- The browser never accepts or generates arbitrary user-supplied DAX for standard users.
- The API receives semantic object IDs and structured values, resolves metadata server-side, and compiles deterministic DAX.
- SSAS remains authoritative for Row-Level Security and Object-Level Security.
- Metadata and query caches include the effective security context.
- Totals and subtotals are evaluated by SSAS, not reconstructed by summing visible cells in JavaScript.
- MDX is post-MVP; interfaces must remain adapter-friendly without implementing an MDX engine now.

## Important files

| File | Role |
|---|---|
| `.claude/CLAUDE.md` | Small Claude Code router |
| `AGENTS.md` | Tool-independent router |
| `.vibe/project.yaml` | Project identity, scope, modules, and constraints |
| `.vibe/commands.yaml` | Canonical validation commands |
| `.vibe/context-budget.yaml` | Context loading limits |
| `.vibe/risk-policy.yaml` | Low/medium/high-risk routing |
| `docs/INDEX.md` | Documentation map |
| `docs/STATE.md` | Current state only |
| `docs/tasks/CURRENT.md` | Active task pointers |
| `docs/DECISION_LOG.md` | Compact numbered decisions |
| `scripts/audit-vibe-kit.py` | Structure, link, JSON, and frontmatter audit |

## Compatibility note

The Claude-specific layer uses project-scoped `CLAUDE.md`, settings, path-scoped rules, skills, commands, and subagents. Other coding agents can use `AGENTS.md`, `.vibe/`, and `docs/` without needing the Claude-specific files.
