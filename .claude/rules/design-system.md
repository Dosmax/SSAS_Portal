# Design System Rules

> **Purpose:** Enforce the executive teal/navy visual style as the strict default for all frontend UI work.  
> **Read when:** Editing or reviewing any CSS, or any TSX that adds/changes visible UI.  
> **Related:** [../../src/Web/src/index.css](../../src/Web/src/index.css), [../../docs/ux/WORKSPACE.md](../../docs/ux/WORKSPACE.md), [frontend.md](frontend.md)  
> **Do not auto-load:** Screenshots, reference DOCX, or backend files.


The approved style is the "executive teal/navy" system (source mockup: analysis-studio-teal-navy). Its single source of truth is the `:root` token block in `src/Web/src/index.css`. These rules are strict defaults — deviations need explicit user approval.

- **Tokens only.** Every color, radius, shadow, and type size in feature CSS comes from a `var(--token, fallback)`; the fallback must mirror the token's current value. No page-local palettes, no new raw hex values.
- **Palette roles.** Navy carries structure: masthead gradient (`--navy` → `--navy-deep`), status bar, field pills, `.button--navy`/Export. Teal (`--primary`) carries the single primary action per surface plus interactive accents: focus rings, active shelf strips, measure pills, links, switch-on state. `--canvas` gray is the page/workspace background; `--bg` white is the raised surface for panels, cards, dialogs, and the crosstab.
- **Button hierarchy.** Bare `<button>` = teal primary; at most ONE per surface (Run Query in the toolbar, the confirm action in a dialog). Everything else opts into `.button--secondary` (outlined), `.button--ghost` (quiet toolbar commands), `.button--navy`, or `.button--danger`. Never place two teal primaries on one surface.
- **Typography.** Body is `--fs-body` (13.5px). Every group/section/panel title is the 11px uppercase letter-spaced micro-label tier (`--fs-label` + `--tracking-label`); the product title alone uses `--fs-display`. Font stack is `"Inter", "Segoe UI Variable Text", "Segoe UI", system-ui` — never load fonts (or any asset) from an external host. Measured on the target machine: Inter is not installed and Segoe UI Variable Text (Windows 11's UI face) is what actually renders, so keep it ahead of plain Segoe UI.
- **Object-kind color.** Model Explorer kinds are tinted with the `--kind-*` / `--folder-*` tokens: teal for measures, amber for levels and dimension-table folders, plain for columns (the default majority). Tint the name's own background rather than adding a badge word beside it — a repeated badge costs panel width and truncates real field names. Color must never be the only carrier; the row's accessible name always states the kind.
- **Surfaces and elevation.** Cards and dialogs: `--radius-lg` + `--shadow-sm`/`--shadow-lg`; buttons/inputs/menus: `--radius-sm`. Shadows use the navy-tinted shadow tokens only.
- **Shell.** Navy masthead on top, navy-deep status bar on the bottom, white toolbar between them with `.app-shell__toolbar-divider` separating command groups. Collapsed side panels render as thin rails with a vertical uppercase label, never icon-only.
- **No frameworks.** Never introduce a CSS framework or component library (Bootstrap/Tailwind/MUI/etc.) — previously declined; build on the tokens.
- **Form controls.** Checkboxes/radios use `accent-color: var(--primary)`. The Auto-run switch stays a real `<input type="checkbox">` restyled via `appearance: none` — never a div-only fake control.
