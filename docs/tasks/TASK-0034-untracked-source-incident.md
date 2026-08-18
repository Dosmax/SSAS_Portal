# TASK-0034 -- Incident: eight source files were never in the repository

> **Purpose:** Record how source code stayed out of version control undetected, what proved it, and what now prevents a recurrence.
> **Read when:** Editing `.gitignore`, adding a directory whose name resembles build output, or investigating a clone that does not build.
> **Related:** [README.md](README.md), [BACKLOG.md](BACKLOG.md), [TASK-0033-result-pipeline-profiling.md](TASK-0033-result-pipeline-profiling.md), [../../scripts/audit-repo-integrity.py](../../scripts/audit-repo-integrity.py)
> **Do not auto-load:** Unrelated tasks, archive, and source reference.

Status: Closed. Cause fixed (`1a3f1f9`), clean clone proved, automated audit added and proved
to fail against the pre-fix state.
Owner: Unassigned
Risk: high as found (a clean clone did not build); low as fixed
Classification: P0 incident
Created: 2026-08-18
Updated: 2026-08-18

## What happened

`.gitignore` carried two unanchored rules:

```
exports/
diagnostics/
```

A gitignore pattern ending in `/` matches a directory of that name **at any depth**, not just
at the repository root. This solution has four source folders called `Exports` or
`Diagnostics`. Eight source files were therefore never committed -- not once in the entire
history of the repository:

| File | Layer |
|---|---|
| `src/Api/Exports/ExportDtos.cs` | API |
| `src/Domain/Diagnostics/ISsasReferenceQueryService.cs` | Domain |
| `src/Domain/Diagnostics/ReferenceQueryResult.cs` | Domain |
| `src/Domain/Diagnostics/SsasErrorCode.cs` | Domain |
| `src/Domain/Diagnostics/SsasOperationException.cs` | Domain |
| `src/Infrastructure.Ssas/Diagnostics/AdomdReferenceQueryService.cs` | SSAS adapter |
| `src/Infrastructure.Ssas/Diagnostics/ReferenceDaxQueries.cs` | SSAS adapter |
| `src/Infrastructure.Ssas/Diagnostics/SsasErrorClassifier.cs` | SSAS adapter |

**A clean clone of this repository did not build.**

## Why nothing caught it

Every check this project runs -- build, four test suites, format, lint, type check, docs audit
-- reads the **working tree**, where the files are present on disk. All of them passed, every
time, for the entire period the files were missing from version control. A check that reads
the working tree cannot detect the absence of a file from the repository; only a checkout from
the repository can, and nobody makes one on every change.

It surfaced by accident: during TASK-0033, `git add src/Api/Diagnostics` silently added
nothing, and the question "why did that path not stage?" led to the rule.

## Blast radius

The worst part is not that a clone failed to build -- that is loud once anyone tries it. It is
what the missing files were.

`SsasErrorClassifier`, `SsasOperationException` and `SsasErrorCode` are the path that
sanitizes SSAS errors so that an OLS-restricted object or a stale snapshot does not become an
information oracle. **Three prior security reviews reasoned about that path.** They read it on
disk and concluded it was sound. The conclusions were correct about the code; they were about
code that was not in the repository. A reviewer working from a clone would have had nothing to
read.

No secret, credential, connection string, real server or domain name, or real user principal
was found in any of the eight files (verified by security review as an explicit gate). The
files are all genuinely referenced -- DI-registered in `Program.cs`, consumed by
`ModelsController` and `ExportsController`, and exercised by existing tests -- so none of this
was dead code that happened not to matter.

## Fixes

**1. The rules are anchored** (`1a3f1f9`). A leading `/` binds a pattern to the repository
root:

```
/exports/
/diagnostics/
```

The eight files were committed in the same change.

**2. The eight files were reviewed as new code**, because they had never been reviewed as
committed code. Code review and security review both ran. Results are recorded in
[BACKLOG.md](BACKLOG.md); the findings are follow-ups on pre-existing behavior, not defects
introduced by restoring the files, and none of them block.

**3. A clean clone is the proof.** Compiling in the working tree proves nothing here, so a
clone was taken from the local `HEAD` and built and tested on its own:

| Check | Clean clone | Working tree |
|---|---|---|
| `dotnet build SsasStudio.slnx` | succeeded, 0 warnings, 0 errors | same |
| Api.IntegrationTests | 101 passed | 101 passed |
| Sql.IntegrationTests | 27 passed | 27 passed |
| Ssas.IntegrationTests (all) | 329 passed, 24 failed, 2 skipped | identical |
| Ssas.IntegrationTests (`Category!=RequiresSsas`) | 325 passed, 2 skipped | identical |
| Frontend (`vitest run`) | 365 passed | 365 passed |
| Code files under `src/` and `tests/` | 206 | 206 |

The clone and the working tree agree exactly, which is the point: there is no longer any
behavior that depends on a file only one of them has.

The 24 failures are the `RequiresSsas` tests. They fail identically in both places, for one
reason -- `No connection could be made because the target machine actively refused it.
[::ffff:127.0.0.1]:2383` -- because no local SSAS instance is running. They are unrelated to
this incident. **A correction to earlier reporting:** those runs were previously reported as
"325/327, 2 skipped" without stating that the run was filtered with
`Category!=RequiresSsas`. The unfiltered total is 355. The filtered number was accurate;
omitting the filter made the suite look complete when 28 tests had not been considered.

**4. An automated audit now asks the question the build cannot**
(`scripts/audit-repo-integrity.py`, wired into `.vibe/commands.yaml` as `repo_integrity` and
into the commit gate and `scripts/run-validation.py`). It walks `src/` and `tests/` for
`.cs`, `.ts`, `.tsx`, `.css`, `.csproj`, `.slnx` and `.sln`, plus an explicit list of
essential project files, and fails on two distinct conditions:

- **UNTRACKED** -- the file is on disk and git does not have it. This is the failure that
  happened.
- **TRACKED BUT IGNORED** -- git has the file, so every clone is fine today, but an ignore
  rule matches it. This is the trap still armed: one `git rm --cached` or one re-add and the
  file silently leaves the repository. Reporting it while it is still harmless is the point.

Each finding names the exact rule (`.gitignore:37:diagnostics/`) rather than only the file, so
the fix is obvious rather than a search.

**The audit was proved able to fail.** A test that cannot fail is worth nothing -- the lesson
from TASK-0032's bounded-count test. A scratch repository was built with the **pre-fix**
`.gitignore` and the same directory layout:

- With the files on disk but not added, the audit reported five `UNTRACKED`, each naming the
  rule that caused it, exit 1.
- After `git add -f` (which is what recovering them looks like), the audit reported five
  `TRACKED BUT IGNORED`, exit 1 -- catching the still-armed rule that a tracked-file check
  alone would have declared clean.
- Against the repository as it stands: 201 files, passed, exit 0.

Two defects in the audit itself were found by that exercise and fixed: on Windows, text-mode
`subprocess` translates `\n` to `\r\n` on the way into git's stdin, so every path came back
with a trailing carriage return, matched nothing, and each file was reported twice. It now
uses bytes and `-z` on both ends.

## What remains latent, and why anchoring is not the answer for it

`bin/`, `obj/`, `dist/`, `coverage/` and `TestResults/` are still unanchored, and cannot be
anchored: they legitimately occur at every project level. Probing confirms the same class of
trap is live for a source folder named `Bin`, `Coverage` or `Dist` -- and `Bin` is not far
fetched in an analytics product that does histogram binning.

That is precisely why the fix is the audit rather than more anchoring. Anchoring fixes the two
rules already known to be wrong; the audit catches the next one, whatever it turns out to be,
on the change that introduces it.

## Lesson

Green checks describe the working tree. The repository is a separate artifact and needs its
own check.
