# Per-Project Customization

> **Purpose:** List the exact fields and files that must be adapted after copying this kit into a repository.  
> **Read when:** Initial installation or when repository structure/tooling changes.  
> **Related:** [../.vibe/project.yaml](../.vibe/project.yaml), [../.vibe/commands.yaml](../.vibe/commands.yaml), [STATE.md](STATE.md)  
> **Do not auto-load:** Detailed product/architecture documents unless the project itself changes.


## Required

1. Update `.vibe/project.yaml`:
   - owners;
   - solution/frontend/backend/test/deployment paths;
   - current stage;
   - any approved deviations from the implementation specification.
2. Run:
   ```bash
   python scripts/detect-project-commands.py
   ```
3. Review `.vibe/commands.detected.yaml`; copy only verified commands into `.vibe/commands.yaml`.
4. Update `docs/STATE.md` with actual bootstrap status and blockers.
5. Update `docs/project/TECH_STACK.md` with exact versions only after manifests exist.
6. Replace placeholder task ownership and dates.
7. Review `.claude/settings.json` against organizational policy and OS shell.
8. Confirm secret file patterns and add organization-specific credential paths to deny rules and `.gitignore`.
9. Adjust path-scoped rules if source directories differ.
10. Run `python scripts/audit-vibe-kit.py`.

## Conditional

- Update deployment documentation after the identity/security spike.
- Create an ADR when changing the recommended Windows/IIS MVP decision, state schema, security authority, or query adapter boundary.
- Add repository-specific commands or agents only when repeated work justifies them.
- Remove irrelevant language/framework detection from scripts only after the repository standard is stable.

## Do not customize casually

- SSAS authority for RLS/OLS.
- No arbitrary standard-user DAX.
- Server-authoritative totals.
- Security-context cache isolation.
- Semantic saved analysis instead of stored DAX/result data.
- No destructive Git or production actions without approval.
