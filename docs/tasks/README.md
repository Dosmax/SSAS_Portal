# Task Management

> **Purpose:** Define task format, lifecycle, context hygiene, and archival rules.  
> **Read when:** Creating, updating, selecting, or completing tasks.  
> **Related:** [CURRENT.md](CURRENT.md), [BACKLOG.md](BACKLOG.md), [templates/TASK_TEMPLATE.md](templates/TASK_TEMPLATE.md)  
> **Do not auto-load:** Full archive and unrelated domain documents.

## Lifecycle

```text
backlog → planned → in-progress → validation → completed
```

Blocked is a flag, not a replacement for the primary state.

## Rules

- One task owns one coherent outcome.
- Task IDs are sequential `TASK-0001`.
- Current task file records only context needed to execute and evidence needed to close.
- Acceptance references stable AC IDs when applicable.
- Plans are short and updated when scope changes.
- Results state actual implementation and validation, not intent.
- On completion move the detailed task file to `archive/YYYY/` and add one line to `COMPLETED.md`.
- `CURRENT.md` contains links/pointers, not full duplicated task bodies.
- Never load the archive without a specific historical question.

Create with:

```bash
python scripts/create-task.py "Task title"
```
