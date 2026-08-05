---
paths:
  - "src/**/*.ts"
  - "src/**/*.tsx"
  - "apps/**/*.ts"
  - "apps/**/*.tsx"
  - "frontend/**/*.ts"
  - "frontend/**/*.tsx"
---
# Frontend Rules

> **Purpose:** Apply SSAS workspace frontend constraints only when TypeScript or React files are opened.  
> **Read when:** Frontend implementation or review.  
> **Related:** [../../docs/architecture/FRONTEND.md](../../docs/architecture/FRONTEND.md), [../../docs/ux/WORKSPACE.md](../../docs/ux/WORKSPACE.md), [../../docs/ux/ACCESSIBILITY.md](../../docs/ux/ACCESSIBILITY.md)  
> **Do not auto-load:** Backend, deployment, source DOCX, or all UX screenshots unless the task is visual.


- Keep generated DAX and SSAS connection details out of browser state.
- Store semantic analysis state separately from query results and transient UI state.
- Preserve the last successful result while a refresh runs or fails.
- Every drag action requires a keyboard-accessible equivalent.
- Use virtualization for crosstab body and large metadata/member lists.
- Do not add a generic flat grid that cannot represent hierarchical row and column axes.
- Add component tests for stateful interactions and accessibility behavior.
