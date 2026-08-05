---
name: security-review
description: Review high-risk changes for identity, authorization, DAX injection, secret exposure, cache isolation, exports, limits, and dependencies.
allowed-tools: Read Grep Glob Bash
---
# Security Review

> **Purpose:** Assess project-specific trust boundaries and exploitable failure modes.  
> **Read when:** High-risk changes or explicit security review.  
> **Related:** [../../../docs/architecture/SECURITY.md](../../../docs/architecture/SECURITY.md), [../../../docs/testing/SECURITY_TESTS.md](../../../docs/testing/SECURITY_TESTS.md), [../../../docs/SECURITY.md](../../../docs/SECURITY.md)  
> **Do not auto-load:** Secret files and unrelated low-risk code.


## Inputs

Task/diff, data flow, identity strategy, tests, and dependency report.

## Context minimum

Affected security/data-flow documents, code/tests at trust boundaries, and API/DAX/cache contracts.

## Steps

1. Identify attacker-controlled input and privileged operations.
2. Check authentication, authorization, connection/model catalog, ownership, and export access.
3. Check semantic ID validation, literal serialization, diagnostics, and arbitrary query exposure.
4. Verify RLS/OLS is enforced by SSAS under the effective identity.
5. Verify cache keys isolate security context and metadata.
6. Review secrets/logging/telemetry, file downloads, limits, timeout, cancellation, and dependency findings.
7. Require tests for denial and cross-user isolation.
8. Rank findings and state residual risk.

## Done when

High-risk paths are reviewed with test evidence or explicit gaps.

## Forbidden

Reading secrets, approving app-layer security trimming, deep review of irrelevant files, or vague fear-based findings.

## Output

Threat boundaries, findings, required tests, dependency status, and residual risk.

## May update

None unless explicitly assigned security tests.
