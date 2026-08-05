---
description: Review, stage selected files, and create one validated Conventional Commit
argument-hint: "[optional commit scope or message hint]"
disable-model-invocation: true
---
# Commit

> **Purpose:** Create a small, coherent commit after mandatory checks pass.  
> **Read when:** Only when the user explicitly requests a commit.  
> **Related:** [../agents/git-agent.md](../agents/git-agent.md), [../skills/git-workflow/SKILL.md](../skills/git-workflow/SKILL.md), [../../docs/GIT_WORKFLOW.md](../../docs/GIT_WORKFLOW.md)  
> **Do not auto-load:** Reference documents and unrelated source files.


Use the `git-agent` for `$ARGUMENTS`.

Required sequence:
1. inspect `git status`, staged/unstaged diff, and untracked files;
2. confirm mandatory validation status;
3. scan for secrets, generated output, and unrelated changes;
4. stage explicit paths only; never `git add .`;
5. show proposed Conventional Commit message;
6. create one commit;
7. report hash, message, files, and validation evidence.

Never push, amend, force, reset, or discard user changes.
