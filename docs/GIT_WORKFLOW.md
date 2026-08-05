# Git Workflow

> **Purpose:** Define safe inspection, staging, commit, and prohibited Git operations.  
> **Read when:** Before staging or committing.  
> **Related:** [tasks/CURRENT.md](tasks/CURRENT.md), [../.vibe/commands.yaml](../.vibe/commands.yaml), [SECURITY.md](SECURITY.md)  
> **Do not auto-load:** Product/architecture details unrelated to the commit.


## Before editing

Run `git status --short` and inspect existing staged, unstaged, and untracked changes. Treat them as user-owned unless the task clearly includes them.

## Before commit

1. Review `git diff` and `git diff --staged`.
2. Verify task acceptance and required validation.
3. Scan intended files for secrets, local configuration, generated output, exports, logs, large binaries, and unrelated changes.
4. Stage explicit paths only:
   ```bash
   git add path/to/file1 path/to/file2
   ```
5. Re-run `git diff --staged`.
6. Create one coherent Conventional Commit.

## Message format

```text
type(scope): imperative summary
```

Allowed common types: `feat`, `fix`, `test`, `docs`, `refactor`, `perf`, `build`, `ci`, `chore`.

Examples:

```text
feat(workspace): add keyboard axis insertion
fix(query): reject cross-model object identifiers
test(security): cover OLS metadata isolation
docs(architecture): record effective identity decision
```

## Never

- `git add .` or `git add -A`;
- commit `.env`, credentials, keys, local settings, exports, logs, or unrelated user changes;
- push, create a PR, delete branches, force, amend, rebase, reset, clean, or discard changes without explicit authorization;
- commit with mandatory failures unless the user authorizes and the task records the exception;
- mix unrelated refactoring with a feature/fix.

## Commit report

Return staged files, excluded changes, validation gate, commit message/hash, and remaining working-tree status.
