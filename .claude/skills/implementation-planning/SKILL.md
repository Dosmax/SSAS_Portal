---
name: implementation-planning
description: Turn a discovered task into a short executable plan with explicit validation and documentation impact.
allowed-tools: Read Grep Glob
---
# Implementation Planning

> **Purpose:** Create a narrow implementation plan that preserves architecture and makes completion testable.  
> **Read when:** After discovery and before code changes for medium/large tasks.  
> **Related:** [../../../docs/project/MVP_ACCEPTANCE.md](../../../docs/project/MVP_ACCEPTANCE.md), [../../../docs/architecture/SYSTEM_OVERVIEW.md](../../../docs/architecture/SYSTEM_OVERVIEW.md), [../../../docs/TESTING.md](../../../docs/TESTING.md)  
> **Do not auto-load:** Unrelated modules, historical changelog, and source reference.


## Inputs

Discovery summary, acceptance criteria, risk level, affected contracts, and known commands.

## Context minimum

Task file, nearest architecture contract, relevant acceptance rows, and validation policy.

## Steps

1. Define the behavioral delta in one sentence.
2. Split work into small vertical changes, each independently reviewable.
3. Name files/modules likely to change; avoid speculative lists.
4. State contract, data/state, security, compatibility, and migration impact.
5. Map tests and validation commands to each behavior.
6. Name documentation that must change and documents intentionally unaffected.
7. Add a stop condition for unknown/high-risk actions.

## Done when

A developer can execute the plan without inventing requirements, and a reviewer can determine completion from evidence.

## Forbidden

Long design essays, implementation code, unrelated refactors, or unverified dependency choices.

## Output

```markdown
## Plan
1. ...
## Tests
- ...
## Validation
- ...
## Documentation
- ...
## Risks / stop conditions
- ...
```

## May update

The Plan and Required Validations sections of the active task.
