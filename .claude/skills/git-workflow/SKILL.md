---
name: git-workflow
description: Safely review, stage explicit paths, and create one validated Conventional Commit; never push or rewrite history.
disable-model-invocation: true
allowed-tools: Read Grep Glob Bash(git status *) Bash(git diff *) Bash(git log *) Bash(git ls-files *) Bash(git add *) Bash(git commit *)
---
# Git Workflow

> **Purpose:** Create one coherent commit without including secrets, generated output, or unrelated user changes.  
> **Read when:** Only after explicit commit request or `/full-cycle` commit gate.  
> **Related:** [../../../docs/GIT_WORKFLOW.md](../../../docs/GIT_WORKFLOW.md), [../../../.vibe/commands.yaml](../../../.vibe/commands.yaml), [../../../docs/tasks/CURRENT.md](../../../docs/tasks/CURRENT.md)  
> **Do not auto-load:** Unrelated code contents and source reference.


## Inputs

Final diff, validation report, active task, and optional message hint.

## Context minimum

Git workflow, status/diff, validation gate, and task summary.

## Steps

1. Inspect status, unstaged/staged diff, and untracked files.
2. Separate pre-existing/unrelated user changes.
3. Scan intended paths for secret/local/generated artifacts.
4. Verify required checks pass or a user-authorized exception is documented.
5. Propose a Conventional Commit: `type(scope): imperative summary`.
6. Stage explicit paths only.
7. Re-check staged diff.
8. Commit once and report hash/message.
9. Show remaining working tree.

## Done when

The commit is narrow, validated, and leaves unrelated changes untouched.

## Forbidden

`git add .`, `git add -A`, push, PR, force, amend, rebase, reset, clean, branch deletion, discarding changes, or committing secrets.

## Output

Staged/excluded files, gate evidence, commit hash/message, and remaining status.

## May update

Git index and commit only.
