# MVP Acceptance Criteria

> **Purpose:** Provide stable, testable acceptance IDs for planning, implementation, review, and release gates.  
> **Read when:** Every medium/high-risk task and any MVP completion review.  
> **Related:** [REQUIREMENTS.md](REQUIREMENTS.md), [../testing/TEST_MATRIX.md](../testing/TEST_MATRIX.md), [../testing/SECURITY_TESTS.md](../testing/SECURITY_TESTS.md)  
> **Do not auto-load:** Detailed source specification unless criteria need formal amendment.


| ID | Area | Criterion |
|---|---|---|
| AC-01 | Model access | Authenticated users see only application-authorized connections/models. |
| AC-02 | OLS metadata | Hidden tables/columns are absent and cannot be referenced by ID. |
| AC-03 | Build analysis | User adds a measure plus row/column field by pointer or keyboard and receives a result. |
| AC-04 | Axis editing | Reorder, move, replace, remove, undo, and redo work. |
| AC-05 | Filters | Search/select include/exclude member values and clear filters. |
| AC-06 | Query safety | Reject unknown/cross-model IDs, incompatible values, invalid duplicates, and limit violations. |
| AC-07 | Result fidelity | Raw values, formats, totals, and subtotals match validated SSAS reference queries. |
| AC-08 | Drill | Expand/collapse hierarchy while preserving context and undoability. |
| AC-09 | Sort/Top N | Sort labels/by measure and apply explicit-scope overall Top/Bottom N. |
| AC-10 | Suppression | Blank and zero suppression follow distinct documented semantics. |
| AC-11 | Run lifecycle | Running, cancel requested, complete, stale, empty, timeout, and failure preserve prior result. |
| AC-12 | Save/open | Save, reopen, rename, duplicate, delete; stale update returns concurrency conflict. |
| AC-13 | Export | CSV/XLSX reflect authorized visible crosstab, filters, totals, formats, and limits. |
| AC-14 | Accessibility | Primary workflow is keyboard operable and meets agreed automated/manual checks. |
| AC-15 | Observability | Each query has correlation ID and spans validation through response. |
| AC-16 | Security enforcement | Automated tests prove RLS/OLS differences originate from SSAS effective identity. |

## Usage

Each task lists affected AC IDs. Tests and review reports map evidence to those IDs. Changing a criterion requires product/architecture review and a decision entry when the change affects a non-negotiable boundary.
