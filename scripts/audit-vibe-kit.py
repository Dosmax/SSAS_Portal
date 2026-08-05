#!/usr/bin/env python3
"""Audit required structure, links, JSON, frontmatter, context headers, and duplication."""

from __future__ import annotations

import json
import re
import subprocess
import sys
from collections import defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
REQUIRED = [
    "README.md", "AGENTS.md", ".claude/CLAUDE.md", ".claude/settings.json",
    ".vibe/project.yaml", ".vibe/commands.yaml", ".vibe/context-budget.yaml",
    ".vibe/risk-policy.yaml", "docs/INDEX.md", "docs/STATE.md",
    "docs/DEVELOPMENT.md", "docs/TESTING.md", "docs/GIT_WORKFLOW.md",
    "docs/SECURITY.md", "docs/project/PRODUCT.md",
    "docs/project/REQUIREMENTS.md", "docs/project/MVP_ACCEPTANCE.md",
    "docs/architecture/SYSTEM_OVERVIEW.md",
    "docs/architecture/DAX_COMPILER.md",
    "docs/architecture/SECURITY.md",
    "docs/tasks/templates/TASK_TEMPLATE.md",
]
HEADER_MARKERS = [
    "> **Purpose:**",
    "> **Read when:**",
    "> **Related:**",
    "> **Do not auto-load:**",
]


def parse_frontmatter(text: str) -> dict[str, str]:
    if not text.startswith("---\n"):
        return {}
    end = text.find("\n---\n", 4)
    if end < 0:
        return {}
    result = {}
    for line in text[4:end].splitlines():
        if ":" in line and not line.startswith(" "):
            key, value = line.split(":", 1)
            result[key.strip()] = value.strip()
    return result


MARKDOWN_SKIP_DIRS = {".git", "node_modules", "bin", "obj", "dist", "coverage", "TestResults"}


def markdown_files():
    for path in ROOT.rglob("*.md"):
        if not MARKDOWN_SKIP_DIRS.intersection(path.parts):
            yield path


def paragraph_duplicates():
    locations = defaultdict(list)
    for path in markdown_files():
        text = path.read_text(encoding="utf-8")
        for para in re.split(r"\n\s*\n", text):
            normalized = re.sub(r"\s+", " ", para.strip())
            if len(normalized) >= 240 and not normalized.startswith("```"):
                locations[normalized].append(path.relative_to(ROOT).as_posix())
    return {p: locs for p, locs in locations.items() if len(set(locs)) > 1}


def main() -> int:
    errors = []
    warnings = []

    for rel in REQUIRED:
        if not (ROOT / rel).exists():
            errors.append(f"Missing required path: {rel}")

    try:
        json.loads((ROOT / ".claude/settings.json").read_text(encoding="utf-8"))
    except Exception as exc:
        errors.append(f"Invalid .claude/settings.json: {exc}")

    names = {}
    for path in sorted((ROOT / ".claude/agents").rglob("*.md")):
        fm = parse_frontmatter(path.read_text(encoding="utf-8"))
        for key in ("name", "description", "tools", "model"):
            if not fm.get(key):
                errors.append(f"{path.relative_to(ROOT)} missing agent frontmatter: {key}")
        name = fm.get("name")
        if name in names:
            errors.append(f"Duplicate agent name {name}: {names[name]} and {path.relative_to(ROOT)}")
        names[name] = path.relative_to(ROOT)

    for path in sorted((ROOT / ".claude/skills").rglob("SKILL.md")):
        fm = parse_frontmatter(path.read_text(encoding="utf-8"))
        for key in ("name", "description"):
            if not fm.get(key):
                errors.append(f"{path.relative_to(ROOT)} missing skill frontmatter: {key}")

    for path in markdown_files():
        text = path.read_text(encoding="utf-8")
        for marker in HEADER_MARKERS:
            if marker not in text:
                errors.append(f"{path.relative_to(ROOT)} missing context marker: {marker}")

    claude_lines = len((ROOT / ".claude/CLAUDE.md").read_text(encoding="utf-8").splitlines())
    if claude_lines > 80:
        errors.append(f".claude/CLAUDE.md is too long ({claude_lines} lines; max 80)")
    state_lines = len((ROOT / "docs/STATE.md").read_text(encoding="utf-8").splitlines())
    if state_lines > 120:
        warnings.append(f"docs/STATE.md is growing ({state_lines} lines)")

    command_text = (ROOT / ".vibe/commands.yaml").read_text(encoding="utf-8")
    for key in ("install", "lint", "format_check", "type_check", "test_unit",
                "test_integration", "build", "security_check", "docs_check"):
        if not re.search(rf"^\s{{2}}{re.escape(key)}:", command_text, flags=re.M):
            errors.append(f".vibe/commands.yaml missing command key: {key}")

    result = subprocess.run(
        [sys.executable, str(ROOT / "scripts/check-doc-links.py"), str(ROOT)],
        cwd=ROOT, text=True, capture_output=True
    )
    if result.returncode:
        errors.append(result.stdout.strip() or result.stderr.strip())

    duplicates = paragraph_duplicates()
    for paragraph, locations in list(duplicates.items())[:10]:
        warnings.append(
            "Long repeated paragraph in " + ", ".join(sorted(set(locations))) +
            f": {paragraph[:90]}..."
        )

    if warnings:
        print("Warnings:")
        for warning in warnings:
            print(f"  - {warning}")

    if errors:
        print("Audit failed:")
        for error in errors:
            print(f"  - {error}")
        return 1

    print(f"Audit passed: {sum(1 for _ in markdown_files())} Markdown files, "
          f"{len(names)} agents, and "
          f"{sum(1 for _ in (ROOT / '.claude/skills').rglob('SKILL.md'))} skills.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
