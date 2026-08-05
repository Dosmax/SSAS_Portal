---
description: Execute discovery through validated commit for one task
argument-hint: "[task-id or complete request]"
disable-model-invocation: true
---
# Full Cycle

> **Purpose:** Complete one task from discovery through a reviewed, documented commit.  
> **Read when:** When the user requests autonomous implementation and commit.  
> **Related:** [../agents/orchestrator.md](../agents/orchestrator.md), [../../docs/tasks/README.md](../../docs/tasks/README.md), [../../.vibe/risk-policy.yaml](../../.vibe/risk-policy.yaml)  
> **Do not auto-load:** Unrelated domains, archived tasks, full reference specification, or all screenshots.


For `$ARGUMENTS`, the orchestrator must:

1. read minimum project instructions;
2. inspect Git status and preserve user changes;
3. understand the request and acceptance criteria;
4. classify risk and choose agents/skills;
5. identify affected files and create a short plan;
6. implement in small changes;
7. add or update tests;
8. run configured lint, format check, type check, unit/integration/E2E tests, build, and security checks as applicable;
9. review the diff and fix valid findings;
10. update only affected documentation;
11. run documentation audit and re-check the diff;
12. stage explicit files and create one Conventional Commit only when mandatory validation passes;
13. return changed files, tests, validation results, documentation, commit hash/message, risks, and pending items.

Stop and request approval for high-risk destructive, production, migration, identity-strategy, or history-changing actions. Never push or create a pull request.
