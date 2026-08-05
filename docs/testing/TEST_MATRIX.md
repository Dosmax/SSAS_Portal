# Acceptance Test Matrix

> **Purpose:** Map MVP acceptance IDs to minimum automated/manual evidence.  
> **Read when:** Planning tests, reviewing coverage, or preparing a release gate.  
> **Related:** [../project/MVP_ACCEPTANCE.md](../project/MVP_ACCEPTANCE.md), [../TESTING.md](../TESTING.md), [SECURITY_TESTS.md](SECURITY_TESTS.md)  
> **Do not auto-load:** Implementation details unrelated to the tested acceptance criterion.

| AC | Minimum automated evidence | Manual/operational evidence |
|---|---|---|
| AC-01 | API integration for model catalog groups | Confirm two representative identities |
| AC-02 | OLS metadata and unknown-ID negative integration | Inspect Model Explorer absence |
| AC-03 | Component + E2E build-analysis flow | First-time usability run |
| AC-04 | Command reducer/store unit + component keyboard tests | Pointer/keyboard exploratory pass |
| AC-05 | Member API + picker component + E2E | High-cardinality search behavior |
| AC-06 | Validator/compiler negative unit/integration suite | Safe error text review |
| AC-07 | SSAS reference-query integration | Validate DAX Studio/SSMS baseline |
| AC-08 | Command/state + E2E hierarchy drill | Context preservation check |
| AC-09 | Compiler golden + integration result order | UI scope wording |
| AC-10 | Unit/golden/integration for BLANK vs zero | Grid display review |
| AC-11 | API cancellation/timeouts + component stale-state tests | Slow-network/browser check |
| AC-12 | Persistence integration for CRUD/ETag/migration | Reopen/dirty-state UX |
| AC-13 | Export integration and authorization | Open CSV/XLSX, inspect headers/formats |
| AC-14 | axe component/E2E | Keyboard + supported screen reader |
| AC-15 | Trace integration and sanitized log assertions | Correlation-ID support workflow |
| AC-16 | Two-user RLS/OLS and cross-cache isolation suite | Security review sign-off |

## Release rule

No P0 acceptance criterion is “complete” from unit tests alone when it crosses SSAS, identity, browser interaction, persistence, or export boundaries.
