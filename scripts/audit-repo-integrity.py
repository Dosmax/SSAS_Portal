#!/usr/bin/env python3
"""Fail when source or essential project files are untracked or matched by an ignore rule.

Why this exists (TASK-0034): ".gitignore" carried unanchored "exports/" and "diagnostics/"
rules. A pattern ending in "/" matches a directory of that name at ANY depth, and this
solution has four source folders called Exports or Diagnostics. Eight source files were
therefore never committed -- not once in the whole history -- and a clean clone did not
build. Nothing caught it, because everything compiles and every suite passes on a machine
that already has the files on disk. Only a checkout from the repository itself can tell the
difference, and nobody makes one on every change.

So this audit asks the question that build and test cannot: is what is on disk actually in
the repository? It checks two distinct failures, because they are not the same thing:

  1. UNTRACKED -- the file exists on disk but git does not have it. This is the failure that
     already happened.
  2. TRACKED BUT IGNORED -- git has the file, so the working tree and every clone are fine
     today, but an ignore rule matches it. This is the trap still armed: the moment anyone
     runs "git rm --cached" or re-adds the path, the file silently leaves the repository and
     the first failure returns. Reporting it while it is still harmless is the whole point.
"""

from __future__ import annotations

import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]

# Directories that legitimately hold generated output. Everything under them is expected to
# be ignored, so walking into them would only produce noise.
BUILD_OUTPUT = {"bin", "obj", "node_modules", "dist", "coverage", "TestResults", ".git", ".vs"}

# Source that a clean clone must contain to build.
SOURCE_SUFFIXES = {".cs", ".ts", ".tsx", ".css", ".csproj", ".slnx", ".sln"}
SOURCE_ROOTS = ("src", "tests")

# Project files without which a clean clone cannot restore, build or run, listed explicitly
# rather than by suffix -- ".json" as a blanket rule would sweep in local settings that are
# ignored on purpose.
ESSENTIAL = (
    "SsasStudio.slnx",
    "src/Web/package.json",
    "src/Web/package-lock.json",
    "src/Web/tsconfig.json",
    "src/Web/vite.config.ts",
    "src/Web/index.html",
    "src/Api/appsettings.json",
    # Deployment-shaped, and exactly the kind of single file whose absence nothing else would
    # notice: without it IIS falls back to whatever the target server was configured with,
    # which for TASK-0035 means dynamic compression running on top of the application's own.
    "src/Api/web.config",
)


def tracked_files() -> set[str]:
    out = subprocess.run(
        ["git", "ls-files"], cwd=ROOT, capture_output=True, text=True, check=True
    )
    return set(out.stdout.splitlines())


def ignore_rule_for(paths: list[str]) -> dict[str, str]:
    """Return {path: "file:line:pattern"} for each path some ignore rule matches.

    git check-ignore normally skips tracked files, which is exactly the case worth reporting
    here, so --no-index is required: it asks "would this path be ignored?" rather than "is it
    ignored right now?".
    """
    if not paths:
        return {}
    # Bytes rather than text mode, and -z on both ends. Text mode translates "\n" into
    # "\r\n" on the way into the pipe on Windows, so git echoed every path back with a
    # trailing carriage return; those paths then matched nothing, and each offending file was
    # reported twice instead of once. -z also stops git quoting paths it considers unusual.
    separator = b"\x00"
    out = subprocess.run(
        ["git", "check-ignore", "--no-index", "-z", "-v", "--stdin"],
        cwd=ROOT,
        input=separator.join(p.encode("utf-8") for p in paths),
        capture_output=True,
    )
    # "-z -v" emits four NUL-terminated fields per match: source, line, pattern, pathname.
    fields = out.stdout.decode("utf-8").split("\x00")
    matched: dict[str, str] = {}
    for i in range(0, len(fields) - 3, 4):
        source, line, pattern, path = fields[i : i + 4]
        if path:
            matched[path] = f"{source}:{line}:{pattern}"
    return matched


def discover() -> list[str]:
    found: list[str] = []
    for root_name in SOURCE_ROOTS:
        root = ROOT / root_name
        if not root.is_dir():
            continue
        for path in root.rglob("*"):
            if not path.is_file() or path.suffix not in SOURCE_SUFFIXES:
                continue
            if BUILD_OUTPUT & set(path.relative_to(ROOT).parts):
                continue
            found.append(path.relative_to(ROOT).as_posix())
    for essential in ESSENTIAL:
        if (ROOT / essential).is_file():
            found.append(essential)
    return sorted(set(found))


def main() -> int:
    files = discover()
    tracked = tracked_files()

    untracked = [f for f in files if f not in tracked]
    ignored = ignore_rule_for(files)

    # A file that is both untracked and ignored is one problem, not two; report it once, in
    # the more serious category, with the rule that caused it.
    errors: list[str] = []
    for path in untracked:
        rule = ignored.get(path)
        because = f" -- ignored by {rule}" if rule else ""
        errors.append(f"UNTRACKED: {path}{because}")
    for path, rule in sorted(ignored.items()):
        if path not in untracked:
            errors.append(f"TRACKED BUT IGNORED: {path} -- matched by {rule}")

    missing = [e for e in ESSENTIAL if not (ROOT / e).is_file()]
    for path in missing:
        errors.append(f"MISSING ESSENTIAL FILE: {path}")

    if errors:
        print("Repository integrity audit FAILED:")
        for error in errors:
            print(f"  - {error}")
        print(
            "\nA clean clone of this repository may not build. Do not rely on the working\n"
            "tree to tell you otherwise: it has the files on disk either way.\n"
            "Anchor the offending rule to the repository root (a leading '/'), or add an\n"
            "explicit un-ignore ('!path'), then re-run this audit."
        )
        return 1

    print(
        f"Repository integrity audit passed: {len(files)} source and project files, "
        "all tracked and none matched by an ignore rule."
    )
    return 0


if __name__ == "__main__":
    sys.exit(main())
