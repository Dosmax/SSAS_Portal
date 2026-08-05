---
name: automated-testing
description: Design focused unit, integration, end-to-end, accessibility, performance, resilience, and security tests from task risk.
allowed-tools: Read Grep Glob Edit Write Bash
---
# Automated Testing

> **Purpose:** Map behavioral and security risks to maintainable automated tests.  
> **Read when:** When behavior changes or regression coverage is missing.  
> **Related:** [../../../docs/TESTING.md](../../../docs/TESTING.md), [../../../docs/testing/TEST_MATRIX.md](../../../docs/testing/TEST_MATRIX.md), [../../../docs/testing/SECURITY_TESTS.md](../../../docs/testing/SECURITY_TESTS.md)  
> **Do not auto-load:** Unrelated modules and source reference.


## Inputs

Acceptance criteria, diff/plan, existing test patterns, and available environments.

## Context minimum

Nearest tests, relevant acceptance rows, and affected contract.

## Steps

1. Build a behavior-to-test map.
2. Prefer the lowest test layer that proves the behavior.
3. Add integration tests for SSAS, persistence, auth, cache, and API contracts.
4. Add end-to-end tests for primary build/filter/drill/save/export flows.
5. Include negative and limit cases.
6. Use controlled test models and identities; never production data.
7. Execute tests and report untestable assumptions.

## Required project cases

Unknown/cross-model IDs, special-character literals, OLS-hidden metadata, RLS differences, cross-user cache denial, non-additive totals, cancellation, timeout, stale response, optimistic concurrency, export authorization, and keyboard workflow.

## Done when

Changed behavior has meaningful assertions at appropriate layers and required tests run or have explicit environment blockers.

## Forbidden

Overusing snapshots, weakening assertions, production connections, or falsely marking manual intent as automated coverage.

## Output

Coverage map, tests added, results, environment gaps, and residual risk.

## May update

Tests, fixtures, test utilities, and task validation evidence.
