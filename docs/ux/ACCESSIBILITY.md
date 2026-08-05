# Accessibility and Keyboard Contract

> **Purpose:** Define keyboard parity, focus, semantics, announcements, and WCAG-oriented acceptance.  
> **Read when:** Any interactive frontend change.  
> **Related:** [WORKSPACE.md](WORKSPACE.md), [INTERACTIONS.md](INTERACTIONS.md), [../testing/TEST_MATRIX.md](../testing/TEST_MATRIX.md)  
> **Do not auto-load:** Backend implementation and historical reference.

## Keyboard parity

- Every drag/drop operation has context-menu and button/keyboard alternatives.
- Users can insert into a named shelf, move between shelves, reorder, replace, and remove without a pointer.
- Proposed movement: Alt+Arrow or explicit Move Up/Down/To Rows/To Columns commands; final key map must not conflict with browser/assistive technology.
- Delete removes selected eligible item after clear focus/selection.
- Escape closes menus/dialogs and returns focus to invoker.
- Shortcuts navigate to Model Explorer, shelves, grid, Properties, and status.

## Focus

- Visible focus indicator on every control.
- Roving tab index for tree, shelf chips, and grid where practical.
- Focus does not disappear during query refresh.
- Dialog close returns focus.
- After command/undo/redo, announce outcome without disruptive focus moves.

## Semantics

- Tree/treeitem for Model Explorer where behavior matches.
- Accessible names include object type, caption, location, and action state.
- Grid semantics for crosstab where virtualization permits, with row/column/header relationships exposed.
- Total/subtotal, blank, error, selected, expanded/collapsed, sort, and stale states are not color-only.

## Announcements

Polite live region announces query start, refresh, completion counts, cancellation, timeout, error, stale result, and major workspace command results.

## Validation

Automated axe checks in component/E2E tests plus manual keyboard and at least one supported screen reader for tree, shelves, member picker, menus, crosstab, properties, save, and export.
