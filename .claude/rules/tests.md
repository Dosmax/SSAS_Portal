---
paths:
  - "**/*test*.*"
  - "**/*spec*.*"
  - "tests/**/*"
  - "e2e/**/*"
---
# Test Rules

> **Purpose:** Apply project test conventions when test files are opened.  
> **Read when:** Creating, updating, or reviewing tests.  
> **Related:** [../../docs/TESTING.md](../../docs/TESTING.md), [../../docs/testing/TEST_MATRIX.md](../../docs/testing/TEST_MATRIX.md), [../../docs/project/MVP_ACCEPTANCE.md](../../docs/project/MVP_ACCEPTANCE.md)  
> **Do not auto-load:** Unrelated product history or source reference material.


- Test externally observable behavior, security boundaries, and failure states.
- Compiler tests must include special characters, typed literals, unknown IDs, totals, filters, sorting, and limits.
- Security tests must prove both positive access and negative denial for data and metadata.
- Avoid snapshots for large result payloads when focused assertions are clearer.
- Record unavailable integration environments as explicit limitations; never report unexecuted tests as passing.
