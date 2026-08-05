# Product Definition

> **Purpose:** Define the business problem, product proposition, personas, principles, and success measures.  
> **Read when:** Product intent, prioritization, or UX rationale is unclear.  
> **Related:** [REQUIREMENTS.md](REQUIREMENTS.md), [MVP_ACCEPTANCE.md](MVP_ACCEPTANCE.md), [../ux/WORKSPACE.md](../ux/WORKSPACE.md)  
> **Do not auto-load:** Implementation detail, command policy, and historical source.


## Problem

Enterprise SSAS models contain governed measures, hierarchies, relationships, formats, and security, but business users often face technical or desktop-heavy tools. They need a lightweight browser experience for ad hoc analysis without writing DAX, MDX, or report definitions.

## Proposition

Provide a governed semantic exploration client. User gestures create a structured analysis definition; the backend validates authorized model objects, compiles DAX, executes SSAS, and renders a hierarchical crosstab.

The product is **not** a model editor, dashboard designer, generic SQL/DAX console, or writeback/planning tool.

## Primary personas

| Persona | Primary outcome |
|---|---|
| Financial/operational analyst | Build period-by-organization comparisons, filter, drill, and export |
| Manager/consumer | Open a saved analysis, adjust one filter, understand totals, export |
| BI model owner | Register approved models, diagnose generated queries, preserve security |
| Support administrator | Trace correlation IDs and sanitized failures without seeing sensitive values |

## Design principles

1. Business language first.
2. Progressive disclosure around Rows, Columns, Filters, and Measures.
3. Safe by construction through semantic IDs and typed values.
4. Preserve analytical context across drill, swap, sort, and replacement.
5. Large-model awareness through search, limits, lazy retrieval, and virtualization.
6. Original accessible design; screenshots are functional evidence only.
7. Server-authoritative totals and security.

## MVP success targets

- Median first useful result under 3 minutes for a first-time user.
- At least 95% of valid reference-model queries complete within 10 seconds.
- At least 85% usability-task completion without help.
- Zero known RLS/OLS metadata or data exposure defects.
- Undo/redo for at least 20 workspace actions.
- WCAG 2.2 AA target for primary keyboard, focus, contrast, and labeling behavior.
