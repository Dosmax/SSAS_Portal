#!/usr/bin/env python3
"""Validate relative Markdown links inside the repository."""

from __future__ import annotations

import argparse
import re
import sys
from pathlib import Path
from urllib.parse import unquote

LINK_RE = re.compile(r"(?<!!)\[[^\]]+\]\(([^)]+)\)|!\[[^\]]*\]\(([^)]+)\)")
EXTERNAL_PREFIXES = ("http://", "https://", "mailto:", "tel:", "data:", "sandbox:")


def iter_markdown(root: Path):
    for path in root.rglob("*.md"):
        if any(part in {".git", "node_modules", "bin", "obj", "dist"} for part in path.parts):
            continue
        yield path


def strip_fenced_code(text: str) -> str:
    lines = []
    in_fence = False
    fence = None
    for line in text.splitlines():
        match = re.match(r"^\s*(```+|~~~+)", line)
        if match:
            token = match.group(1)[0]
            if not in_fence:
                in_fence, fence = True, token
            elif token == fence:
                in_fence, fence = False, None
            continue
        if not in_fence:
            lines.append(line)
    return "\n".join(lines)


def validate(root: Path) -> list[str]:
    errors: list[str] = []
    for md in iter_markdown(root):
        text = strip_fenced_code(md.read_text(encoding="utf-8"))
        for match in LINK_RE.finditer(text):
            raw = next(group for group in match.groups() if group is not None).strip()
            # Markdown titles: path "title"
            target = raw.split(' "', 1)[0].split(" '", 1)[0].strip("<>")
            if not target or target.startswith("#") or target.startswith(EXTERNAL_PREFIXES):
                continue
            target = unquote(target.split("#", 1)[0].split("?", 1)[0])
            if not target:
                continue
            resolved = (md.parent / target).resolve()
            try:
                resolved.relative_to(root.resolve())
            except ValueError:
                errors.append(f"{md.relative_to(root)}: link escapes repository: {raw}")
                continue
            if not resolved.exists():
                errors.append(f"{md.relative_to(root)}: missing target: {raw}")
    return errors


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("root", nargs="?", default=".", help="Repository root")
    args = parser.parse_args()
    root = Path(args.root).resolve()
    errors = validate(root)
    if errors:
        print("Markdown link check failed:")
        for error in errors:
            print(f"  - {error}")
        return 1
    print(f"Markdown link check passed for {sum(1 for _ in iter_markdown(root))} files.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
