#!/usr/bin/env python3
"""Create the next task file from the project task conventions."""

from __future__ import annotations

import argparse
import re
import sys
from datetime import date
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
TASKS = ROOT / "docs" / "tasks"
ID_RE = re.compile(r"TASK-(\d{4})")


def slugify(text: str) -> str:
    text = text.lower()
    text = re.sub(r"[^a-z0-9]+", "-", text).strip("-")
    return text or "task"


def next_id() -> int:
    highest = 0
    for path in TASKS.rglob("TASK-*.md"):
        match = ID_RE.search(path.name)
        if match:
            highest = max(highest, int(match.group(1)))
    return highest + 1


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("title")
    parser.add_argument("--status", default="backlog",
                        choices=["backlog", "planned", "in-progress", "validation", "completed"])
    args = parser.parse_args()

    number = next_id()
    task_id = f"TASK-{number:04d}"
    filename = f"{task_id}-{slugify(args.title)}.md"
    path = TASKS / filename
    today = date.today().isoformat()

    content = f"""# {task_id} — {args.title}

> **Purpose:** Define one coherent task with execution context and completion evidence.  
> **Read when:** Working on {task_id}.  
> **Related:** [README.md](README.md), [CURRENT.md](CURRENT.md), [../project/MVP_ACCEPTANCE.md](../project/MVP_ACCEPTANCE.md)  
> **Do not auto-load:** Unrelated tasks, archive, and source reference.

Status: {args.status}  
Owner:  
Risk: low | medium | high  
Acceptance IDs:  
Created: {today}  
Updated: {today}

## Objective

## Context required

List only files/sections the task must load.

## Acceptance criteria

- [ ]

## Probable files or modules

## Risks

## Plan

1.

## Required validation

- [ ] Targeted tests
- [ ] Lint
- [ ] Type check
- [ ] Unit tests
- [ ] Integration/E2E/security as risk requires
- [ ] Build
- [ ] Documentation audit
- [ ] Diff review

## Result

## Validation evidence

| Check | Command | Result | Evidence |
|---|---|---|---|

## Documentation

## Commit

Hash:  
Message:
"""
    path.write_text(content, encoding="utf-8")
    print(path.relative_to(ROOT))
    print("Add a link to docs/tasks/CURRENT.md when the task becomes active.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
