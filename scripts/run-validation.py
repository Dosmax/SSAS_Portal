#!/usr/bin/env python3
"""Run configured validation commands from the simple .vibe/commands.yaml schema."""

from __future__ import annotations

import argparse
import ast
import subprocess
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
CONFIG = ROOT / ".vibe" / "commands.yaml"
DEFAULT = ["lint", "format_check", "type_check", "test_unit", "build", "docs_check", "repo_integrity"]


def scalar(text: str) -> str:
    text = text.strip()
    if not text:
        return ""
    if text[0:1] in {"'", '"'}:
        try:
            return str(ast.literal_eval(text))
        except (ValueError, SyntaxError):
            pass
    return text


def load_commands() -> dict[str, str]:
    commands: dict[str, str] = {}
    in_commands = False
    for raw in CONFIG.read_text(encoding="utf-8").splitlines():
        if raw == "commands:":
            in_commands = True
            continue
        if in_commands and raw and not raw.startswith(" "):
            break
        if in_commands:
            stripped = raw.strip()
            if not stripped or stripped.startswith("#") or ":" not in stripped:
                continue
            key, value = stripped.split(":", 1)
            commands[key.strip()] = scalar(value)
    return commands


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("checks", nargs="*", help="Named checks; default is commit gate")
    parser.add_argument("--all", action="store_true", help="Run every configured command")
    parser.add_argument("--continue-on-failure", action="store_true")
    parser.add_argument("--timeout", type=int, default=1800)
    args = parser.parse_args()

    commands = load_commands()
    names = list(commands) if args.all else (args.checks or DEFAULT)
    failed = False

    for name in names:
        command = commands.get(name, "")
        if not command:
            print(f"[NOT CONFIGURED] {name}")
            continue
        print(f"\n[RUN] {name}: {command}", flush=True)
        started = time.monotonic()
        try:
            completed = subprocess.run(
                command,
                cwd=ROOT,
                shell=True,
                timeout=args.timeout,
                text=True,
            )
            elapsed = time.monotonic() - started
            if completed.returncode == 0:
                print(f"[PASSED] {name} ({elapsed:.1f}s)")
            else:
                print(f"[FAILED] {name} exit={completed.returncode} ({elapsed:.1f}s)")
                failed = True
                if not args.continue_on_failure:
                    break
        except subprocess.TimeoutExpired:
            elapsed = time.monotonic() - started
            print(f"[FAILED] {name} timed out after {elapsed:.1f}s")
            failed = True
            if not args.continue_on_failure:
                break

    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
