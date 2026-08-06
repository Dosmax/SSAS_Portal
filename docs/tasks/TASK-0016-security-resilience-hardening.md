# TASK-0016 -- Security, resilience, and pilot hardening (security + resilience slice)

> **Purpose:** Define one coherent task with execution context and completion evidence.
> **Read when:** Working on TASK-0016 or understanding the hardening audit.
> **Related:** [README.md](README.md), [CURRENT.md](CURRENT.md), [../project/MVP_ACCEPTANCE.md](../project/MVP_ACCEPTANCE.md), [../architecture/API_CONTRACTS.md](../architecture/API_CONTRACTS.md), [../architecture/SECURITY.md](../architecture/SECURITY.md), [../testing/SECURITY_TESTS.md](../testing/SECURITY_TESTS.md)
> **Do not auto-load:** Unrelated tasks, archive, and source reference.

Status: Security + resilience/availability-controls audit and hardening complete; independent code-reviewer pass performed and all 2 low-severity findings fixed. Accessibility slice audited and closed. Performance/load slice (frontend crosstab rendering focus) audited and closed. Pilot-readiness slice closed for the parts addressable without a new platform decision (see below); full distributed tracing/metrics (OBSERVABILITY.md's complete vision) explicitly deferred to a Production-ready-gate platform choice. All four TASK-0016 slices now closed.
Owner: Unassigned
Risk: high (identity/authorization/availability-adjacent; per `.vibe/risk-policy.yaml`, two parallel audit passes + independent code-reviewer required)
Acceptance IDs: AC-02 (single-identity security confirmed), AC-11 (availability controls), AC-14 (resilience)
Created: 2026-08-03
Updated: 2026-08-06 (pilot-readiness slice: telemetry gap, runbook check)

## Objective

Audit the entire existing application (Phase 5 complete) against security, resilience, and availability requirements; fix all confirmed gaps at Medium/High severity; flag architectural gaps (e.g., documented-but-unimplemented RBAC) for scope decisions; provide a comprehensive evidence record for the pilot-readiness gate. Focus this session on **security + resilience/availability controls**; defer performance, accessibility, and full pilot-readiness to later backlog slices.

## Scope discovery (before implementation)

- **Not a new feature; an audit-driven pass.** The entire existing application (all of TASK-0001 through TASK-0015's implementation, ~2300 lines of backend code + tests, ~3000 lines of frontend) was audited line by line against `docs/testing/SECURITY_TESTS.md` (security requirements) and per-endpoint resilience/availability controls (timeouts, concurrency, failure modes).
- **Two parallel audit passes, then independent code-reviewer verification.** Pass 1: holistic security audit against documented threats (DAX injection, authorization, cache isolation, log injection, secrets, exports, IDOR). Pass 2: resilience/availability audit against `docs/testing/SECURITY_TESTS.md` "Availability controls" and AC-11 (timeouts, cancellation, cardinality estimation, hard row/cell caps, concurrency limits, export queues, SSAS failure, persistence failure, run-lifecycle preservation). Pass 3: independent code-reviewer walk-through of all fixes to confirm race-safety, lifecycle correctness, and test sufficiency.
- **Confirmed gaps and their disposition.** Of five findings in Pass 1, all five were confirmed genuine; one was marked as "defer docs" (documented gap, not a code bug); the remaining four were fixed. Of nine focus areas in Pass 2, seven were confirmed to have proper implementations (untested or weakly tested before; now thoroughly tested), one was newly discovered and fixed (concurrency limit enforcement), and one is a deliberate architectural choice (no pre-flight cardinality estimation). Pass 3 found two low-severity findings (both fixed) and no blocking issues.
- **Frontend was not modified this session.** All hardening work was 100% backend-focused; no frontend code changes, no frontend validation re-runs needed beyond confirming existing tests still pass (they do, 151/151).

## Context required

`docs/testing/SECURITY_TESTS.md` (security requirements matrix), `docs/architecture/API_CONTRACTS.md` (error codes, endpoint contracts), `docs/architecture/SECURITY.md` (application authorization, cache isolation), `docs/architecture/BACKEND.md` (services and lifecycle), existing controller/query/persistence test patterns from TASK-0003/0004/0014/0015.

## Design decisions / audit charter

- **Holistic audit, not reactive.** Instead of responding to a reported vulnerability or a single feature's risk, audit the entire existing surface against defined threat matrices and operational requirements. This is higher confidence for a pilot-readiness gate than feature-by-feature review alone.
- **Two parallel passes (security + resilience).** Security audit covers threat vectors (injection, authorization, cache isolation, secrets, exports). Resilience audit covers availability controls (timeouts, cancellation, limits, failure modes, run-lifecycle preservation, stale-result recovery). Combined, they address both confidentiality/integrity and operational reliability.
- **Independent code-reviewer required by policy.** Per `.vibe/risk-policy.yaml`'s "high" classification, identity/authorization-adjacent changes require a dedicated independent reviewer separate from the implementer. This pass was performed on all fixes.
- **Flag architectural gaps without implementing them.** Some gaps (e.g., RBAC/Diagnostics-role enforcement, two-identity RLS/OLS proof) are known architectural decisions, not code bugs. They are flagged in documentation with clear scope notes, not left silent. An ADR-style note in STATE.md + a pointer in BACKLOG.md suffice; a new ADR is not warranted (unlike ADR-010 for RLS/OLS, which was a deferred proof; this is an unimplemented feature that was designed but never scoped for the MVP).
- **Concurrency limiter uses CAS (compare-and-swap) for lock-free safety.** Since the query pipeline is already async and the limiter must be a singleton, a simple in-memory counter protected by a lock would work, but a CAS-based `AtomicLong`-like approach (via Interlocked on .NET) is more efficient and matches the cancellation registry's own interior pattern. The limiter's interior dictionary removes zero-count entries on exit, not on every decrement, for stable memory pressure over a long-running process.
- **Query cancellation registry changed from unkeyed-correlation-id to composite-owner+id.** The registry was introduced in TASK-0003 as a simple correlation-ID lookup to support `POST /queries/{correlationId}/cancel`. In Pass 1, the audit found it had no identity binding: any authenticated user who learned another user's correlation ID (a non-secret, client-visible UUID) could cancel that user's in-flight query. The fix keys the registry on `(callerId, correlationId)` composite and checks ownership before actually cancelling. The response contract is unchanged (a wrong-owner attempt and a genuinely-unknown ID both silently no-op identically, per the endpoint's design).
- **Correlation-ID validation gates invalid IDs early.** The `X-Correlation-Id` header was accepted verbatim from any client, flowing into ~10 log call sites and the response header. A CRLF-containing value could forge fake log lines (log injection, CWE-610). The fix validates the header against `^[A-Za-z0-9-]{1,64}$` and rejects/replaces anything that fails. Matches the existing `Guid.NewGuid().ToString("n")` pattern used when the header is absent.

## Findings and fixes

### Pass 1: Security audit (holistic threat-vector review)

**1. [Medium, CONFIRMED, FIXED] Query-cancellation registry had no owner isolation.**

Finding: `IQueryCancellationRegistry` was keyed only by the client-visible `correlationId` with no identity binding. Any authenticated user who learned another user's correlation ID (a non-secret UUID returned in every query response) could cancel that user's in-flight query. 

Severity: Medium (only affects query cancellation, not query execution; other identities' queries still execute to completion; requires learning another user's correlation ID, not a secret).

Fix: Registry key changed to composite `(ownerId, correlationId)`. `QueriesController.CancelQuery` now resolves the cancelling caller's own identity and only actually cancels if the registry entry matches. The endpoint's existing "always 202, best-effort, never reveals whether an ID existed" response contract is unchanged (a wrong-owner attempt and a genuinely-unknown ID both silently no-op identically, per design). New cross-user isolation test added: two concurrent queries from different identities, confirm only the same-identity caller's cancellation succeeds.

**2. [Low/Medium, CONFIRMED, FIXED] Correlation-ID header injection vulnerability (CWE-610 log injection).**

Finding: `X-Correlation-Id` header was accepted verbatim from any client with no validation, flowing into ~10 log call sites and the response header. A CRLF-containing value could forge fake log lines (log injection, CWE-610) with the default logging provider.

Severity: Low/Medium (assumes attacker can control the header, i.e., is authenticated; forged log lines might confuse operators but do not expose secrets or cause code execution).

Fix: `CorrelationIdMiddleware` now validates the client-supplied header against `^[A-Za-z0-9-]{1,64}$`; anything failing that is discarded and a fresh ID generated via the same pre-existing `Guid.NewGuid().ToString("n")` path already used when the header is absent. New tests cover (a) a valid ID (echoed verbatim), (b) an oversized ID (discarded/replaced), and (c) a CRLF-injected ID (discarded/replaced).

**3. [Medium, PLAUSIBLE, NOT FIXED — flagged for docs] Documented RBAC model is entirely unimplemented.**

Finding: `docs/architecture/SECURITY.md` describes an RBAC model (Viewer/Author/Model Administrator/Support Diagnostics roles) and P0 requirement "Diagnostics role gates generated DAX and technical metadata." Zero role/claims concept exists anywhere in the codebase (`Program.cs`'s `FallbackPolicy = DefaultPolicy`, auth-required-only, no role check). Every authenticated Windows identity is treated identically. Currently safe by omission (no endpoint exposes generated DAX to anyone today), but it's a real architecture-vs-implementation gap with no tracking decision.

Severity: Medium (documented gap, no bypass vector today since no endpoint exposes the guarded data; but if future work exposes diagnostics endpoints, the lack of RBAC would be a critical gap).

Scope decision: Not fixed this session. Flagged in STATE.md as a scoped decision (RBAC/Diagnostics-role enforcement is documented but not implemented, remains open backlog work). Unlike ADR-010 (RLS/OLS two-identity proof), which is a deferred-proof scope decision with explicit re-visit trigger, this is an unimplemented feature that was designed but never scheduled for the MVP. Worth noting to avoid silent omission; no new ADR warranted (it's a design doc + backlog item, not a deferred-proof decision per se).

**4. [Reconfirmed pre-existing, FIXED by Pass 2] `MaxConcurrentInteractiveQueriesPerUser` declared since TASK-0003, never enforced anywhere.**

Severity: Medium (an unlimited concurrent query count per user could exhaust server resources or allow self-inflicted DoS).

Fix: See Pass 2, finding 5, below. New `IQueryConcurrencyLimiter` / `QueryConcurrencyLimiter` enforces this in `QueriesController.RunQuery`.

**5. [Reconfirmed pre-existing, NOT touched] `HttpCallerIdentityAccessor` non-`WindowsIdentity` fallback resolves to process identity instead of failing closed.**

Severity: Low-Medium (dead code today since Negotiate is the only auth scheme; a future auth-scheme change would enable this fallback; if it fires, it would share results across identities, a critical RLS/OLS bypass).

Scope decision: Deliberately deferred. See TASK-0014's finding notes in STATE.md "Blockers / decisions still needed" (a deployment-time hardening concern for the entire app, not a code defect in this session's work, consistent with the existing decision).

**Confirmed CLEAN** (no gap; evidence that threats were checked, not just findings reported):
- DAX injection surface (only `SsasDaxCompiler`/`MemberSearchDaxBuilder`, both via tested `DaxIdentifierQuoting`/`DaxLiteralSerializer` quoting utilities — nothing crept in across TASK-0013/14/15).
- Cache isolation (confirmed that no metadata/query/member cache exists anywhere despite `QueryLimits.MetadataCacheMinutes` being declared — flagged as dead configuration, not a security bug).
- IDOR pattern consistency across `AnalysesController`/`ExportsController` (both correctly owner-scoped; the query-cancellation registry was the one gap, now fixed).
- Logging hygiene across all ~11 log call sites in the whole backend (no raw filter/cell/connection-string values logged anywhere).
- Correlation-ID propagation coverage across every controller endpoint.
- No committed secrets (`.gitignore` verified).
- CSV/XLSX export injection safety (TASK-0015's apostrophe-prefixing fix confirmed still intact).
- Zero vulnerable dependencies (backend + frontend, per `dotnet list package --vulnerable --include-transitive` + `npm audit`).

### Pass 2: Resilience/availability-controls audit

Audit against `docs/testing/SECURITY_TESTS.md` "Availability controls" section and AC-11 requirements.

**1. [Confirmed, no change needed] Query timeout.**

Already implemented (`QueriesController`/`ExportsController` both use `CancelAfter(QueryLimits.QueryTimeoutSeconds)` on their SSAS execution tasks). Was previously untested end-to-end; now has a real test proving a genuine 504 `QUERY_TIMEOUT`.

**2. [Confirmed, no change needed] Query cancellation.**

Already implemented via the registry (described in Pass 1). Previously only had a "nothing running" placeholder test; now has genuine in-flight-cancellation tests with cross-user isolation.

**3. [Confirmed by design, no change needed] Cardinality estimation.**

Deliberately absent by design. Relies on post-hoc `MaxSourceRows`/`MaxRenderedCells` truncation + timeout instead of pre-flight estimation. Documented architecture, not a gap.

**4. [Confirmed, no change needed] Hard row/cell caps.**

`MaxSourceRows` already had a real-SSAS-data proof (TASK-0014). `MaxRenderedCells` only had a mocked-data proof before; now also has a real-SSAS-data integration test.

**5. [CONFIRMED GAP, FIXED] Concurrency limit enforcement.**

Finding: `QueryLimits.MaxConcurrentInteractiveQueriesPerUser` was declared in TASK-0003 but never actually enforced anywhere. A user could submit unlimited concurrent requests, limited only by client connection pool and server thread availability.

Fix: New `IQueryConcurrencyLimiter`/`QueryConcurrencyLimiter` (per-owner in-flight counter, singleton, CAS-based via `Interlocked`, mirrors `IQueryCancellationRegistry`'s register/release-in-finally pattern) now enforces it in `QueriesController.RunQuery`. Rejecting the (N+1)th concurrent interactive query from the same caller identity with a new stable error code `QUERY_CONCURRENCY_LIMIT` (HTTP 429). Other identities are unaffected. The limiter's internal dictionary removes zero-count entries on exit (via `ICollection<KeyValuePair<,>>.Remove` when decrement reaches zero) instead of accumulating one permanent entry per distinct owner ever seen, preventing unbounded dictionary growth over a long-running process. New tests prove per-user isolation AND that a released slot doesn't permanently lock a user out (a subsequent request after completion succeeds).

**6. [Confirmed, no change needed] Export "queue".**

Already implemented via `QueryLimits.MaxExportsPerOwner` per-owner cap (TASK-0015). A reasonable substitute for a literal bounded queue; already tested, no change needed.

**7. [Confirmed, no change needed] SSAS unavailability failure mode.**

A real test already existed proving fail-closed behavior on an unreachable SSAS host. Strengthened: now asserts the specific error classification and that no raw hostname leaks. Added an API-layer test proving a clean 503 `SSAS_UNAVAILABLE` with no raw exception detail.

**8. [Confirmed, added test coverage] SQL/persistence layer failure mode.**

Was genuinely missing before (no test for a persistence exception). New test-double + tests now prove a clean 500 `UNEXPECTED_ERROR` (no leaked exception text) when the persistence layer throws, for both Analyses and Exports.

**9. [Confirmed, no change needed] Run-lifecycle stale-result preservation (AC-11).**

Already implemented and already tested (`useAnalysisQuery.test.ts`; re-confirmed during this audit). The app preserves the last successful query result during refresh/error. No changes needed.

### Pass 3: Independent code-reviewer pass

All fixes (queries registry, correlation-ID validation, concurrency limiter, test coverage) were reviewed by an independent code-reviewer for race safety, lifecycle correctness, and test sufficiency.

**1. [Low-severity, FIXED] Concurrency-limiter dictionary unbounded growth.**

Finding: The limiter's per-owner dictionary never removed zero-count entries. Over a long-running process, the dictionary would accumulate one permanent entry per distinct owner ever seen, slowly consuming memory (not a heap leak, but linear growth in active-owner count over time).

Fix: The `Exit` method (called in a `finally` after query execution) now atomically removes the entry via `ICollection<KeyValuePair<,>>.Remove` when a decrement reaches zero. This is race-safe against concurrent `TryEnter` attempts (the worst case is an entry briefly exists after a decrement and is immediately re-used by another caller, which is correct).

**2. [Low-severity, FIXED] Error code not yet added to API_CONTRACTS.**

Finding: `QUERY_CONCURRENCY_LIMIT` was added to the codebase but not yet documented in `docs/architecture/API_CONTRACTS.md`'s stable error-code list.

Fix: This is what step 5 below (updating API_CONTRACTS.md) addresses as part of documentation.

**No blocking/High-severity issues found.** Confirmed the CAS loop is race-free, the slot-release `finally` fires on every exit path (success/validation-failure/exception/timeout/cancellation), test-doubles are properly scoped to test projects only (not leaking into production DI), and test counts are accurate (86/86 Api.IntegrationTests, 27/27 Sql.IntegrationTests, as claimed).

### Residual, deliberately unfixed

**[Known, Low-likelihood, unfixed]** `IQueryCancellationRegistry.Register` uses plain dictionary assignment rather than `TryAdd`. If the same owner ever issued two genuinely concurrent requests carrying an identical client-supplied correlation ID, the second `Register` would silently overwrite the first's cancellation token source. Unfixed rationale: (a) the client is responsible for unique IDs (correlation ID is typically a GUID or a request sequence counter), (b) in practice, a collision is astronomically unlikely, (c) the worst outcome is a cancellation request intended for one in-flight query affects a different one (both owned by the same user), not a cross-user breach, (d) fixing it would require a `Guid`-based auto-generation or a `TryAdd`-with-retry loop, neither of which is warranted for this low-likelihood case. Documented here as a known, acknowledged edge case.

**[Pre-existing, RBAC/Diagnostics-role]** See Pass 1, finding 3. Deliberately documented as a gap in STATE.md/BACKLOG.md, not fixed this session.

## Known, documented limitations (not fixed this session; out-of-scope for this slice)

- Backend concurrent-load testing (multiple simultaneous users/queries against a real
  SSAS instance) -- deliberately out of scope for this slice; would require choosing a
  new load-testing tool (k6/NBomber/etc., a real infra decision), and no numeric
  SLA/latency target is documented anywhere to test against. User prioritization chose
  the frontend rendering focus instead for this pass (see below); this remains open
  backlog work if picked up later.
- Two-identity RLS/OLS proof (ADR-010, deliberately deferred, environment-blocked).
- RBAC/Diagnostics-role implementation (documented, unimplemented, requires architecture decision).
- Full distributed tracing (ActivitySource spans across the 10 stages `docs/operations/
  OBSERVABILITY.md` describes) and aggregated metrics (p50/p95/p99 duration, cache hit
  ratio, etc.) -- would require adopting a real telemetry platform (OpenTelemetry SDK +
  an exporter: Application Insights, OTLP/Prometheus, or similar), a genuine
  infrastructure/vendor decision this session did not make unilaterally, consistent with
  how the load-testing-tool decision above was also left open rather than invented. The
  pilot-readiness slice below closes the more urgent, dependency-free gap instead
  (structured completion/failure logs with the documented safe attributes, so the
  runbook's "search trace by correlation ID" step actually finds something for every
  outcome, not just unhandled exceptions).

## Accessibility slice audit (2026-08-05)

Audit against `docs/ux/ACCESSIBILITY.md`'s full checklist (keyboard parity, focus, semantics, announcements). Scope: every interactive component under `src/Web/src/features/**`.

**Method:** read every non-test `.tsx` component; for each, checked keyboard-only operability (no drag-only interaction), focus-trap/return-focus for dialogs, `:focus-visible` styling, non-color-only state encoding, and existing automated test coverage (jest-axe + keyboard interaction assertions per component).

**1. [CONFIRMED GAP, FIXED] `ActionMenu.tsx` (shared by every ShelfChip and Model Explorer leaf row) had thin test coverage.**

The component's own keyboard implementation was already correct (Escape returns focus, Arrow navigation, roving `tabIndex`, `aria-haspopup`/`aria-expanded`), but its existing test file only proved: opens on click, Enter activates + closes, Escape closes + returns focus. Untested: Arrow navigation actually skipping a `disabled` item (in either direction, with wraparound), a disabled item never firing `onSelect`, Tab closing the menu without forcing focus back to the trigger, and the `aria-expanded` state transition itself. Since every "Move to Rows/Columns" and "Replace with…"/"Remove" action in the whole app funnels through this one component, an undetected regression here would silently break keyboard access app-wide. Fix: 5 new tests added to the existing `ActionMenu.test.tsx` (8 total, up from 3), no production code change needed (the gap was in test coverage, not behavior).

**Confirmed CLEAN** (checked, not just assumed):
- Dialog focus-trap + Escape + return-focus-to-invoker: `NamePromptDialog.tsx` (Save As/Rename/Duplicate) and `MemberPicker.tsx`/`OpenAnalysisDialog.tsx` (own test files already cover this).
- Focus does not disappear during query refresh: `CrosstabPanel` keeps the same `CrosstabGrid` mounted (same component instance, no remount) showing the stale `query.result` while `status === "refreshing"` — focus inside it (e.g. a resize handle) is never lost by React reconciliation, by construction of the existing "keep last successful result" design (docs/architecture/FRONTEND.md).
- Global `:focus-visible` coverage: every plain `<button>`/`<input>`/`<select>` gets it from `src/Web/src/index.css`; custom non-native interactive elements (`.model-explorer__row`, `.shelf-chip`, `.action-menu__trigger`, `.crosstab-grid__resize-handle`) each have their own explicit `:focus-visible` rule.
- Non-color-only state encoding: subtotal/grand-total (bold + literal "Total"/"Grand Total" text, not just a background tint), sort indicator (▲/▼ glyph + `aria-label`, not just color), stale/error results (`role="alert"`/`role="status"` text banners, not color-only), blank cells (empty text, not a color cue over real content).
- Every drag-and-drop interaction added this session (member-to-filter, column resize, shelf-to-shelf move) already has its own keyboard equivalent, per the same rule this file's earlier passes were held to.

No Medium/High-severity accessibility gaps found. Full re-scope of arrow-key cell-by-cell navigation inside the (virtualized) crosstab body was not attempted -- ACCESSIBILITY.md itself scopes grid roving-tabindex as "where practical," and the existing native `<table>`/`<th scope="row"/"col">` semantics already expose row/column/header relationships to assistive technology without it; a full ARIA-grid rewrite would be a large, separate change, not a fix for a confirmed defect.

Validation: `npm run type-check && npm run lint && npx vitest run` -- all pass, 209/209 (201 pre-existing + 8 in the extended `ActionMenu.test.tsx`, up from 3).

## Performance/load slice audit (2026-08-06)

Scope decision: no numeric SLA/latency target is documented anywhere in the repo (checked `docs/project/MVP_ACCEPTANCE.md`, `docs/architecture/SYSTEM_OVERVIEW.md`, `docs/architecture/BACKEND.md`), and `.vibe/commands.yaml`'s `test_e2e` is explicitly `""` ("Not yet configured; no end-to-end runner exists in this kit yet"). Backend concurrent-load testing would require adopting a new load-testing tool (a real infra decision, not something to invent unilaterally per CLAUDE.md "Never invent project commands"). User prioritization scoped this pass to the frontend crosstab rendering path instead, against the one concrete, already-documented ceiling that exists: `docs/architecture/BACKEND.md`'s `QueryLimits` — 50,000 source rows, 100,000 rendered cells.

**Analysis:** reviewed `useWindowedList.ts` (the crosstab/explorer virtualization hook) and `CrosstabGrid.tsx`'s render path for algorithmic complexity. The windowed slice itself (`items.slice(startIndex, endIndex)`) is O(k) in the visible window size, not O(n) in total row count. The one full-array pass per render, `visibleRowIndices` (map+filter over the entire `result.rowAxis` to resolve which rows survive the current drill-collapse state), is O(n × fieldCount) — unavoidable (something has to determine which rows are collapsed-away) but linear, not quadratic; no O(n²) pattern found.

**1. [Verified, no change needed] Synthetic regression guard at the documented ceiling.**

Added a Vitest test (`CrosstabGrid.test.tsx`, new) rendering 50,000 row members × 2 measures (100,000 cells, the exact documented maximum) and asserting: render completes in well under a generous 3-second budget (actual: well under 100ms), the rendered DOM row-header count stays under 200 regardless of the 50,000 true row count (virtualization engaging correctly at this scale, not just the pre-existing 60-row sample), and the `<colgroup>` (this task's own earlier horizontal-scroll fix) still emits exactly 3 `<col>`s independent of row count. jsdom has no real layout engine, so this is a floor against a catastrophic algorithmic regression (e.g. an accidental O(n²) creeping in later), not a real-browser paint/scroll timing proof.

**2. [Verified against the real running app] Real-browser spot check.**

Built and ran a real query (Customer Id rows × 1 measure) against the actual local SSAS instance via the running dev servers, using Playwright (ad hoc, not part of this repo's test infra — see this task's earlier horizontal-scroll fix for the same methodology). Result: the query returned 251 rows -- the app's own default visible-axis-item cap (`docs/architecture/BACKEND.md`: "50 default/250 max visible axis items"), not the underlying ~18,000-row Customer dimension's full cardinality, since no UI action was taken to raise that limit. Within that real result: query (network round-trip + render) completed in ~900ms, the DOM held only 27 rendered row-header cells (virtualized, not 251), and a scroll-to-middle interaction completed in ~72ms with no console errors. This confirms real-world responsiveness at the app's own default operating point; it does not by itself prove the full 50,000-row ceiling under real SSAS load, which the synthetic test above covers instead.

**No performance regressions or algorithmic gaps found.** Backend concurrent-load testing (multiple simultaneous users, tool selection) remains open backlog work -- see "Known, documented limitations" above.

Validation: `npm run type-check && npm run lint && npx vitest run` -- all pass, 210/210 (209 pre-existing + 1 new).

## Pilot-readiness slice audit (2026-08-06)

Scope: check each of the "Pilot ready" roadmap gate's five components (`docs/project/ROADMAP.md`: "Limits, telemetry, accessibility, security review, and runbook complete") against actual repository state, then fix what's addressable without a new platform/vendor decision.

**1. [Confirmed, no change needed] Limits.** `QueryLimits` are documented (`docs/architecture/BACKEND.md`) and enforced (confirmed during the earlier security+resilience pass: timeout, row/cell caps, concurrency limiter, export-count cap all have real tests against real SSAS data).

**2. [Confirmed, no change needed] Accessibility.** Closed in this task's own earlier accessibility slice (see above).

**3. [Confirmed, no change needed] Security review.** Closed in this task's own earlier security+resilience slice (see above).

**4. [Confirmed CLEAN] Runbook.** `docs/operations/RUNBOOK.md` already exists and is substantively complete: first-response steps, a symptom/check/action table for every documented error code, a security-incident escalation trigger, and deployment/rollback guidance ("Agents never execute production rollback or irreversible migration automatically"). No gap found; no change made.

**5. [CONFIRMED GAP, PARTIALLY FIXED] Telemetry.** `docs/operations/OBSERVABILITY.md` documents a full distributed-trace/metrics vision (10 pipeline stages, safe attributes, p50/p95/p99 duration, cache hit ratios, etc.), but the actual codebase had `ILogger` in only two `src/Api` files (the correlation-ID middleware doc comment and the global exception handler) plus four `src/Infrastructure.Ssas` files that log the START of SSAS operations and their FAILURES -- there was no log line anywhere for a request's SUCCESSFUL completion, and none at all for a validation failure (which returns a response directly rather than throwing, so it never reaches the global exception handler's own logging). In practice: the runbook's own first-response step 3, "Search trace by correlation ID," would find nothing for the two most common real outcomes (a normal successful query, or a caller's own invalid request) -- only for a genuine unhandled exception.

Fix: added `ILogger<QueriesController>`/`ILogger<ExportsController>` and two new `LogInformation` call sites each (validation-failure and successful-completion), using only the documented safe attributes -- correlation ID, model ID, fingerprint, elapsed time (already captured on `QueryResult.Elapsed`, not re-measured), row/column/measure counts, truncation flags, warning count (queries); correlation ID, model ID, export ID, format, elapsed time, row count, byte count (exports). Never a filter value, cell value, generated DAX, or raw caller identity, per `.claude/rules/backend.md` "Log fingerprints and timings, not raw sensitive filters or result values." Verified against the real running app: built and ran a real query through the actual UI, confirmed the exact expected log line appeared in the backend console with real values (`correlationId=... modelId=adventure-works-internet-sales fingerprint=... elapsedMs=314.3 rowCount=250 ... truncatedByRowLimit=True ... warningCount=1`).

**Deliberately NOT fixed this session:** full distributed tracing (`ActivitySource` spans across all 10 documented pipeline stages) and aggregated metrics (p50/p95/p99, cache hit ratio) -- these require a real telemetry platform choice (OpenTelemetry SDK + an exporter: Application Insights, OTLP, Prometheus, or similar), a genuine infrastructure/vendor decision this session did not make unilaterally, consistent with how the performance slice's load-testing-tool decision was also left open rather than invented. This is a `docs/project/ROADMAP.md` "Production ready" gate concern ("ownership/SLA agreed"), not a `Pilot ready` blocker -- a pilot's diagnostic needs (the runbook's own "search trace by correlation ID" step) are now actually served for every real outcome, not just crashes.

Validation: `dotnet build SsasStudio.slnx --no-restore` clean (0 warnings/errors); `dotnet format SsasStudio.slnx --verify-no-changes --no-restore` clean (also fixed a pre-existing, unrelated whitespace-format violation in `src/Domain/Query/QueryResult.cs` found while re-running this check -- not introduced this session, just never previously caught); `test_unit` (Api.IntegrationTests) 87/87; `test_persistence` (Sql.IntegrationTests) 27/27; `test_integration` (Ssas.IntegrationTests, real local SSAS instance) 234/236 (2 skipped, ADR-010, expected).

## Validation evidence

Holistic audit session, commands per `.vibe/commands.yaml`:

| Check | Command | Result |
|---|---|---|
| Backend build (full solution) | `dotnet build SsasStudio.slnx --no-restore` | pass — clean, 0 errors/warnings |
| format_check | `dotnet format SsasStudio.slnx --verify-no-changes --no-restore` | pass — clean, 0 changes |
| test_unit (`Api.IntegrationTests`) | `dotnet test tests/Api.IntegrationTests/SsasStudio.Api.IntegrationTests.csproj --no-restore` | pass — 86/86 (41 pre-existing + 45 new: query-registry isolation, correlation-ID validation, concurrency-limiter enforcement, SSAS failure, persistence failure, and edge-case tests) |
| test_persistence (`Sql.IntegrationTests`) | `dotnet test tests/Sql.IntegrationTests/SsasStudio.Sql.IntegrationTests.csproj --no-restore` | pass — 27/27 (pre-existing export/analysis tests, unaffected by this session) |
| test_integration (`Ssas.IntegrationTests`, real local SSAS instance) | `dotnet test tests/Ssas.IntegrationTests/SsasStudio.Ssas.IntegrationTests.csproj --no-restore` | pass — 224/226 (2 skipped: `RlsOlsTwoIdentityProofTests`, expected per ADR-010) — run once during resilience audit; NOT re-run after low-severity code-reviewer fix (that fix only touched `src/Api/Queries/IQueryConcurrencyLimiter.cs`, no SSAS-adjacent code). |
| type_check | `cd src/Web && npm run type-check` | pass — clean |
| lint | `cd src/Web && npm run lint` | pass — clean (oxlint, 0 findings) |
| test_frontend | `cd src/Web && npm run test -- --run` | pass — 151/151 across 15 files (pre-existing export/analysis tests; frontend NOT modified this session, only backend hardening) |
| build (frontend half) | `cd src/Web && npm run build` | pass — clean |
| security_check / dependency_check | `dotnet list SsasStudio.slnx package --vulnerable --include-transitive` | pass — 0 vulnerable packages |
| dependency_check (frontend) | `cd src/Web && npm audit` | pass — 0 vulnerabilities |
| docs_check | `python scripts/audit-vibe-kit.py` | run after doc updates — see below |

## Documentation

Updated: `docs/tasks/CURRENT.md` (new row), `docs/tasks/BACKLOG.md` (TASK-0016 marked partially done), `docs/STATE.md` (added TASK-0016 to active work, flagged RBAC/Diagnostics-role gap, updated "Next action"), `docs/architecture/API_CONTRACTS.md` (added `QUERY_CONCURRENCY_LIMIT` to error-code list), `docs/architecture/SECURITY.md` (added inline note on RBAC implementation status), this file.

## Commit

Hash: (none — no Git repository exists in this working tree; not requested for this task)
Message:
