# Changelog

> **Purpose:** Record meaningful delivered user, operational, and documentation-system changes.  
> **Read when:** Release preparation or investigating when behavior changed.  
> **Related:** [STATE.md](STATE.md), [DECISION_LOG.md](DECISION_LOG.md), [tasks/COMPLETED.md](tasks/COMPLETED.md)  
> **Do not auto-load:** Normal implementation tasks and startup.


Numbered work (`TASK-0001` … `TASK-0017`) is not repeated here — each task's own file under
[tasks/](tasks/) carries its scope, design decisions, review findings, and evidence, and
[tasks/COMPLETED.md](tasks/COMPLETED.md) indexes them. This file records the delivered
changes that were NOT tied to a numbered task, which would otherwise have no home.

## Unreleased

### Environment

- **Dev SSAS target moved to the corporate server `SQDBSOPUS001`** (default instance, TCP
  2383, version 15.0.35.33). Seven Tabular catalogs registered in
  `src/Api/appsettings.Development.json`, all compatibility level 1500: `Budget_Opus`,
  `CompensationCube`, `ForecastandIssues_Cube`, `IncomeStatementsCube`,
  `PayrollEmploymentCube`, `SubledgerCube`, `db`. Replaces the previous
  `localhost / Adventure Works Internet Sales` entry, which existed only on the original
  dev machine. Connections still use `Integrated Security=SSPI` with no stored
  credentials. Verified end to end against the real server: connections list, model
  metadata (19 tables, 117 measures, 9 hierarchies on `Fiscal Period`), and a real query
  returning Fund × Budget with a Grand Total.
  Two consequences worth knowing: logs report `identitySource=ProcessIdentityFallback`,
  because local Negotiate resolves to NTLM (Impersonation, not Delegation) — SSAS sees the
  developer only because the API process runs as them; and `tests/Ssas.IntegrationTests`
  is still hardcoded to the old localhost catalog (`LocalSsasFixture.cs`), so its
  connection-dependent tests fail anywhere that instance is absent.

### Added

- **Whole-hierarchy insert.** The Model Explorer's hierarchy node was an expand/collapse
  container only, which forced adding levels one at a time. It is now draggable, carrying
  its own payload (`application/x-ssas-hierarchy`, all level object IDs outermost first),
  with keyboard parity through the row's action menu ("Add all N levels to Rows/Columns").
  Rows/Columns only — a hierarchy is an ordered drill path, so a drop elsewhere is refused
  with a stated reason instead of falling through to the generic batch path. One undo step
  for the whole insert, with per-level validation preserved so an already-present level is
  skipped and reported.
- **Compact (tree) row layout**, now the default for a nested row axis. The grid used to
  emit one row-header column per hierarchy level and repeat every ancestor value on every
  descendant row; it now renders the whole hierarchy in a single column, each member shown
  by only the label it adds, indented under its parent, with an expand control on members
  that actually have children. Measures stay in their own value columns and every total
  still comes from SSAS — nothing is re-aggregated in the browser.
  Investigated before implementing: this is presentation only. The `QueryResult` contract
  already carries the tree — `rolledUpFields` gives each member's depth, and the axis
  arrives as a depth-first pre-order walk (verified against the real server: grand total,
  then each parent immediately followed by its descendants). Expansion state was already
  keyed by the raw `values` prefix (stable member keys), never by captions, so no state
  change was needed either. Children are detected by value prefix rather than by "the next
  row is deeper", so a reordered or sorted axis cannot silently lose an expand control.
  A "Rows layout: Compact / Tabular" toggle keeps the previous per-level columns one click
  away. Two deliberate constraints: compact form needs `totals.subtotals` on (without
  rollup members there is no parent row to nest under) and falls back to per-level columns
  otherwise; and depth is stated in each row header's accessible name rather than with
  `aria-level`, because ARIA only supports that on a `treegrid`, whose keyboard model this
  table does not implement — claiming the role would promise navigation that does not exist.
- **Level-wise drill controls** above the crosstab, per nested axis: Collapse all / one
  level out / `Level N of M` / one level in / Expand all. New pure module
  `features/crosstab/drillLevels.ts` and a new canonical command `SetDrillCollapse` (one
  command, one undo step, however many members a level collapses). Two scope facts that
  are easy to get wrong: collapsing is client-side over an already-fetched result, so it
  does NOT make a deep hierarchy cheaper to query; and it requires `totals.subtotals` on,
  because without rollup members there is no parent row to collapse into — the controls
  render disabled with that reason rather than silently doing nothing.
- **Model Explorer multi-selection** (user report: "só dá pra arrastar 1 por 1"):
  Ctrl/Cmd+click toggles, Shift+click ranges, with Space/Shift+Arrow/Escape keyboard
  parity. Selection is homogeneous by family (objects vs member values) so a drop is never
  ambiguous. Introduced `historyStore.dispatchCommands` (an apply-many reducer action) so a
  multi-object gesture is ONE undo step instead of N — a 6-field drop no longer burns 6 of
  the 20 history slots — and `gestureId`, a per-gesture counter the announcement effects
  key on, so a repeated identical failure announces twice instead of being swallowed as
  "unchanged".
- **Truncation modal** (`TruncationDialog.tsx`): a truncated result now raises a modal
  naming how many rows are shown, which limit was hit, the server's own warning strings
  verbatim, and how to narrow the result. It states explicitly that totals stay correct,
  since SSAS evaluates them over the full set before truncation — the single most likely
  misreading of a partial grid. Fires only on the complete → truncated transition; with
  auto-run on, popping it per re-run would make the workspace unusable.
- **Model Explorer legibility**: object kind is now a tint behind the field name (teal
  measures, amber levels, plain columns) instead of a repeated badge word that cost ~50px
  of a 280px panel and truncated real field names. Inline-SVG folder icon per table, tinted
  by whether the table contributes measures. New kind filter (All/Columns/Measures/
  Hierarchies) as a radiogroup — one tab stop plus arrows rather than four. Font stack puts
  `Segoe UI Variable Text` ahead of `Segoe UI`: measured in-browser on the target machine,
  Inter is not installed and silently fell back.

### Changed

- **Executive teal/navy design system** adopted as the strict default from a user-supplied
  mockup: full retoken of `src/Web/src/index.css` (teal `--primary`, navy masthead pair,
  gray canvas vs white surfaces, navy-tinted shadows, 13.5px body / 11px uppercase
  micro-label scale, local-only font stack), a codified button hierarchy (exactly one bare
  teal `<button>` per surface; everything else opts into
  `--secondary`/`--ghost`/`--navy`/`--danger`), a restructured shell (navy gradient
  masthead, divider-separated toolbar groups, shelves as a raised "Query builder" card,
  NEW Model Explorer collapse, both side panels collapsing to labelled rails), and
  `.claude/rules/design-system.md` as the enforcing rule doc.
- **Visual modernization pass** preceding it: added elevation, radius, and 5-tier type
  scales, deepened panel surfaces, activated two tokens that existed but were applied
  nowhere, real shadows on dialogs, a genuinely distinct crosstab header band, zebra
  striping and row hover (both excluding subtotal/grand-total cells via `:not()` —
  exclusion, not a specificity race, is what keeps their shading intact), and tokenized
  native checkbox/radio `accent-color`.
- **Query limits raised from 250 to 100,000 visible axis members**, after measuring the
  real end-to-end cost rather than guessing (the model has ~15M rows at the lowest grain).
  Measured by replaying a real request at increasing cardinalities: 250 rows / 0.05 MB /
  49 ms; 18,485 / 3.15 MB / 216 ms; 46,144 / 8.8 MB / 559 ms; 88,058 / 15.58 MB / 1,087 ms
  — linear at ~186 bytes per row. Browser side at 88k rows: first paint ~1.4 s, 30 DOM rows,
  flat 117 MB heap; the existing virtualization held without change, so the 250 cap was the
  only thing limiting scale. 500,000 was rejected on the same evidence (~93 MB payload,
  ~6 s on localhost, ~660 MB projected heap). New values, kept in sync between
  `QueryLimits` and `appsettings.json`: `MaxVisibleAxisItems` 100,000, `MaxRenderedCells`
  500,000, `MaxSourceRows` 300,000, `QueryTimeoutSeconds` 120. `MaxRenderedCells` is the
  real payload governor once the axis cap is high, so the two must move together.
  Known and accepted: exports share the same limits instance, so this raises the export
  ceiling identically — there is still no separate bulk-extraction budget.
- **`MaxFieldsPerAxis` raised 6 → 12** so a whole hierarchy fits on one axis. The deepest
  hierarchies on the target server are 11 levels (Department/Project/Responsibility/
  Account Admin), 9 (Account IS) and 6 (Account OCG), so the previous cap rejected them
  outright. Measured first (`IncomeStatementsCube`, one measure): 3 levels = 104 rows /
  1.5 s; 6 = 2,242 rows / 3.7 s; 11 without subtotals = 2,114 rows / 1.2 MB / 10 s; 11 with
  subtotals = 14,408 rows / 7.1 MB / 17 s (Department) and 40,088 rows / 16.0 MB / 29 s
  (Project). Because that cost is real, inserting a hierarchy of 7+ levels suspends
  Auto-run instead of firing the query as a side effect of the drop, and collapses the axis
  to level 1 once the result arrives.

### Fixed

- **Blank rows in the Compact layout** (user-reported, in `Account OCG Hierarchy`). Rows
  rendered with no caption but a working expand control and a measure value, some repeating
  the subtotal of the named row below them. Investigation against the live server found
  three causes, none of them suppression-related (every affected row had `isBlank=false`
  and a real value):
  1. **The row axis is not ordered.** `SUMMARIZECOLUMNS` + `ROLLUPADDISSUBTOTAL` with no
     `ORDER BY` returns rollup and detail rows interleaved arbitrarily — measured depths in
     arrival order were `6 4 0 2 3 1 5 1 2 4 5 3 6 …`. The first Compact implementation
     walked the array directly, on the strength of a sample hierarchy that happened to come
     back looking pre-ordered. It is not guaranteed and generally is not. Rows are now
     arranged into a real depth-first pre-order, with sibling order left as the server sent
     it so an explicit sort still decides it.
  2. **Ragged hierarchies are padded with blank levels.** An account that really sits at L3
     still returns six levels, the unused ones blank, with the leaf repeating the L3
     caption. Those padding levels are structural, so they are now compressed out of the
     visual tree and their descendants promoted to the nearest named ancestor; indentation
     comes from visible depth, never the physical level index. 265 of 2,242 rows on the
     reported model.
  3. **One blank member is real** — blank at every level, carrying its own data. It is a
     genuine SSAS unknown member, is not padding, and now renders as `(Blank)` rather than
     an empty row. The discriminator between 2 and 3 is descendants, not captions.
  Also fixed while proving this: `[null]` and the grand total both encoded to the empty
  collapse key, so a genuine blank member and the grand total shared one key. Null values
  now encode to their own sentinel.
  Nothing about the DAX, the totals, or the member keys changed — only which rows are drawn
  and how deep they sit. Collapsing a visible parent still hides every semantic descendant,
  including those reached through compressed levels, because collapse remains keyed on the
  full value prefix.
- **Redundant ragged leaf drawn twice in the Compact layout.** A ragged branch can end with
  a leaf that repeats its parent's caption and values exactly, drawing the same caption
  twice, nested, for what reads as one thing. Such a pair now draws as ONE row: the leaf, at
  the parent's depth. This is **visual compression of a redundant ragged leaf, not semantic
  deduplication** — both members still exist, keep their own keys and paths, and the
  surviving row carries the LEAF's identity because it is the more specific member. The
  conditions are strict and all must hold: after structural levels are removed the parent
  has exactly one visible child; that child is terminal; captions are equal once normalized;
  every displayed measure value is equivalent cell for cell (compared on raw value and blank
  flag, never the formatted string); and neither is a real `(Blank)` member. Tabular layout,
  exports, DAX, totals, and subtotals are all untouched.
  Verified against the real payload: 2,242 members render 1,977 rows before leaf
  compression and 1,211 after (766 redundant pairs), zero empty captions, exactly one
  `(Blank)`, zero parent-before-child violations, 9 ms.
  Known and deliberately left open: sibling order is still whatever the server returned,
  which DAX does not guarantee without an `ORDER BY` — see TASK-0018 in
  [tasks/BACKLOG.md](tasks/BACKLOG.md).
- **Silently truncated results.** The backend had always produced `QueryResult.warnings`
  for axis, source-row, and rendered-cell truncation and for suppression-hidden rows, and
  the field existed on the frontend type — but nothing rendered it, so a result cut at 250
  members looked identical to a complete one. `CrosstabPanel` now renders every warning as
  an amber advisory banner (advisory, not the red error treatment: the result is usable,
  just not the whole picture). Also removed a duplicated `font-family` in `.app-shell`'s
  `font:` shorthand that silently pinned the shell to an older stack, so `:root` is again
  the single source of truth for the family.
- **Member-value search silently ignored non-string columns.** `MemberSearchDaxBuilder`
  only added `CONTAINSSTRING` for `dataType == "string"`; every other type returned the
  full unfiltered page, indistinguishable from a broken search. Fixed for
  int64/double/decimal/datetime by wrapping the column in DAX's own `FORMAT(...)` before
  `CONTAINSSTRING`, giving the same substring semantics as a string column. No new
  injection surface: the search text still crosses the same `DaxLiteralSerializer`
  boundary, and the format strings are hardcoded, never request-derived. `boolean` remains
  a documented exception (two possible members, no standard boolean-to-text format).
- **Empty result was indistinguishable from a stuck query.** A structurally valid result
  with genuinely zero matching rows rendered as a blank grid body with no message; now
  shows "No results for the current filters.", keyed on "this axis has fields but returned
  no members" rather than on emptiness alone.
- **Subtotal and Grand Total shading was silently no-op.** The modifier classes lost the
  cascade to a more specific generic rule — the same specificity bug class as the earlier
  sticky-corner fix, now fixed for rows, columns, and value cells.
- **Model Explorer search dumped every child** of a table whose NAME matched, unfiltered;
  it now narrows to children that also match, falling back to all children only when the
  table name is the sole match.
- **Toolbar and dialog affordances** from a UX/UI review pass: Export gained a visible text
  label (was an icon-only action-menu trigger reused at toolbar level); the Properties panel
  gained a visible heading and a two-state collapse toggle; default crosstab column widths
  were raised to fit typical captions; Model Explorer captions ellipsis-truncate instead of
  wrapping to uneven two-line rows; Open-analysis Rename/Duplicate/Delete stopped looking
  identical to the primary Open action.

### Documentation

- Added [PROJECT_BRIEF.md](PROJECT_BRIEF.md), a self-contained one-page scope/stack/status
  summary for briefing people or AI assistants that cannot read this tree.
- `.claude/agents/ux-reviewer.md` and `.claude/agents/ui-reviewer.md` added as read-only,
  recommendation-only reviewer agents, matching the existing architect/security-reviewer
  pattern.
- Modular Claude Code and tool-independent vibe-coding workflow.
- Project-specific product, UX, architecture, security, testing, operations, task, and
  decision documentation.
- Command detection, validation runner, task creation, link checking, and kit audit scripts.
- Original screenshot references and archived implementation specification.
