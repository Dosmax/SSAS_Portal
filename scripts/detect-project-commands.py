#!/usr/bin/env python3
"""Detect candidate repository commands without executing or accepting them."""

from __future__ import annotations

import json
import os
import shlex
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
OUTPUT = ROOT / ".vibe" / "commands.detected.yaml"
SKIP = {".git", ".claude", ".vibe", "node_modules", "bin", "obj", "dist", "coverage", "docs"}


def rel(path: Path) -> str:
    return path.relative_to(ROOT).as_posix() or "."


def quote(value: str) -> str:
    return json.dumps(value)


def package_candidates() -> dict[str, list[str]]:
    result: dict[str, list[str]] = {}
    package_files = []
    for path in ROOT.rglob("package.json"):
        if any(part in SKIP for part in path.relative_to(ROOT).parts[:-1]):
            continue
        package_files.append(path)

    for package in sorted(package_files):
        cwd = package.parent
        data = json.loads(package.read_text(encoding="utf-8"))
        scripts = data.get("scripts", {})
        if (cwd / "pnpm-lock.yaml").exists():
            pm, install = "pnpm", "pnpm install --frozen-lockfile"
        elif (cwd / "yarn.lock").exists():
            pm, install = "yarn", "yarn install --frozen-lockfile"
        elif (cwd / "package-lock.json").exists():
            pm, install = "npm", "npm ci"
        else:
            pm, install = "npm", "npm install"

        prefix = "" if cwd == ROOT else f"cd {shlex.quote(rel(cwd))} && "
        result.setdefault("install", []).append(prefix + install)

        aliases = {
            "lint": ["lint"],
            "format_check": ["format:check", "format-check", "prettier:check"],
            "type_check": ["type-check", "typecheck", "check-types"],
            "test_unit": ["test:unit", "test"],
            "test_integration": ["test:integration", "integration"],
            "test_e2e": ["test:e2e", "e2e"],
            "build": ["build"],
            "security_check": ["security", "audit"],
        }
        for key, names in aliases.items():
            script = next((name for name in names if name in scripts), None)
            if script:
                result.setdefault(key, []).append(prefix + f"{pm} run {script}")
        # Dependency audit is a candidate even without a package script.
        audit = "pnpm audit" if pm == "pnpm" else ("yarn audit" if pm == "yarn" else "npm audit")
        result.setdefault("dependency_check", []).append(prefix + audit)
    return result


def dotnet_candidates() -> dict[str, list[str]]:
    result: dict[str, list[str]] = {}
    solutions = sorted(
        p for p in ROOT.rglob("*.sln")
        if not any(part in SKIP for part in p.relative_to(ROOT).parts[:-1])
    )
    target = solutions[0] if solutions else None
    if not target:
        projects = sorted(
            p for p in ROOT.rglob("*.csproj")
            if not any(part in SKIP for part in p.relative_to(ROOT).parts[:-1])
        )
        target = projects[0] if projects else None
    if not target:
        return result

    q = shlex.quote(rel(target))
    result["install"] = [f"dotnet restore {q}"]
    result["format_check"] = [f"dotnet format {q} --verify-no-changes --no-restore"]
    result["test_unit"] = [f"dotnet test {q} --no-restore"]
    result["build"] = [f"dotnet build {q} --no-restore"]
    result["dependency_check"] = [f"dotnet list {q} package --vulnerable --include-transitive"]
    return result


def other_candidates() -> dict[str, list[str]]:
    result: dict[str, list[str]] = {}
    if (ROOT / "pyproject.toml").exists():
        result.setdefault("install", []).append("python -m pip install -e .")
        result.setdefault("test_unit", []).append("python -m pytest")
    elif (ROOT / "requirements.txt").exists():
        result.setdefault("install", []).append("python -m pip install -r requirements.txt")
        result.setdefault("test_unit", []).append("python -m pytest")
    if (ROOT / "Cargo.toml").exists():
        result.setdefault("install", []).append("cargo fetch")
        result.setdefault("lint", []).append("cargo clippy --all-targets --all-features -- -D warnings")
        result.setdefault("format_check", []).append("cargo fmt --all -- --check")
        result.setdefault("test_unit", []).append("cargo test --all")
        result.setdefault("build", []).append("cargo build --all")
    if (ROOT / "go.mod").exists():
        result.setdefault("install", []).append("go mod download")
        result.setdefault("test_unit", []).append("go test ./...")
        result.setdefault("build", []).append("go build ./...")
    if (ROOT / "Makefile").exists():
        result.setdefault("notes", []).append("Inspect Makefile targets before accepting candidates.")
    return result


def merge(*maps: dict[str, list[str]]) -> dict[str, list[str]]:
    merged: dict[str, list[str]] = {}
    for mapping in maps:
        for key, values in mapping.items():
            for value in values:
                if value not in merged.setdefault(key, []):
                    merged[key].append(value)
    return merged


def main() -> int:
    candidates = merge(package_candidates(), dotnet_candidates(), other_candidates())
    keys = [
        "install", "lint", "format_check", "type_check", "test_unit",
        "test_integration", "test_e2e", "build", "security_check",
        "dependency_check"
    ]
    lines = [
        "version: 1",
        "status: suggestions-only",
        "warning: \"Review every command; copy only verified commands to .vibe/commands.yaml.\"",
        "candidates:",
    ]
    for key in keys:
        lines.append(f"  {key}:")
        values = candidates.get(key, [])
        if not values:
            lines.append("    - \"\"")
        else:
            for value in values:
                lines.append(f"    - {quote(value)}")
    notes = candidates.get("notes", [])
    if notes:
        lines.append("notes:")
        lines.extend(f"  - {quote(note)}" for note in notes)
    OUTPUT.write_text("\n".join(lines) + "\n", encoding="utf-8")
    print(f"Wrote command suggestions to {OUTPUT.relative_to(ROOT)}")
    print("No command was executed and the canonical config was not changed.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
