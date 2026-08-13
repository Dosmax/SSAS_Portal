# Documentation Index

> **Purpose:** Route agents and humans to the smallest relevant documentation set.  
> **Read when:** Always, immediately after the main router.  
> **Related:** [STATE.md](STATE.md), [../.vibe/context-budget.yaml](../.vibe/context-budget.yaml), [../.vibe/risk-policy.yaml](../.vibe/risk-policy.yaml)  
> **Do not auto-load:** Document bodies not required by the current task.


## Outside this repository

| Document | Contains | Read when |
|---|---|---|
| [PROJECT_BRIEF.md](PROJECT_BRIEF.md) | Self-contained one-page scope, invariants, stack, status | Briefing a person or an AI that cannot read this tree. Never the in-repo source of truth — it summarizes STATE.md and will lag it |

## Always read

| Document | Contains | Read when |
|---|---|---|
| [STATE.md](STATE.md) | Current phase, active work, blockers, verified commands | Every task |
| [PRODUCT_OWNER.md](PRODUCT_OWNER.md) | Decision authority, priorities, acceptance and evidence standards, autonomy limits | Choosing work, shaping a task, accepting a feature, or deciding whether to stop and ask |
| [../.vibe/context-budget.yaml](../.vibe/context-budget.yaml) | Context limits and exclusions | Every task |
| [../.vibe/risk-policy.yaml](../.vibe/risk-policy.yaml) | Risk routing and approval gates | Every task |

## Conditional: policy and workflow

| Document | Contains | Read when |
|---|---|---|
| [DEVELOPMENT.md](DEVELOPMENT.md) | Coding conventions and repository boundaries | Implementing or refactoring |
| [TESTING.md](TESTING.md) | Test layers and commit validation gates | Adding tests or validating |
| [SECURITY.md](SECURITY.md) | Safe development and agent operational rules | Security-sensitive or high-risk work |
| [GIT_WORKFLOW.md](GIT_WORKFLOW.md) | Staging and commit rules | Before any commit |
| [CUSTOMIZATION.md](CUSTOMIZATION.md) | Per-repository setup checklist | Installing or adapting this kit |

## Conditional: product

| Document | Contains | Read when |
|---|---|---|
| [project/PRODUCT.md](project/PRODUCT.md) | Product problem, users, principles, success metrics | Product scope or UX intent is unclear |
| [project/REQUIREMENTS.md](project/REQUIREMENTS.md) | MVP scope, priorities, non-goals | Planning or accepting a feature |
| [project/MVP_ACCEPTANCE.md](project/MVP_ACCEPTANCE.md) | AC-01 through AC-16 | Planning, testing, reviewing |
| [project/FEATURE_PARITY.md](project/FEATURE_PARITY.md) | Audited capability matrix against Analysis Studio and Excel PivotTables | Asking whether a capability already exists, or sizing a gap |
| [project/ROADMAP.md](project/ROADMAP.md) | P0–P3 milestones and exit gates; historical MVP phases | Sequencing work |
| [project/TECH_STACK.md](project/TECH_STACK.md) | Approved stack and selection constraints | Adding packages or infrastructure |

## Conditional: architecture

| Document | Contains | Read when |
|---|---|---|
| [architecture/SYSTEM_OVERVIEW.md](architecture/SYSTEM_OVERVIEW.md) | Boundaries and logical topology | Cross-layer or structural changes |
| [architecture/COMPONENTS.md](architecture/COMPONENTS.md) | Component responsibilities | Choosing code ownership |
| [architecture/DATA_FLOW.md](architecture/DATA_FLOW.md) | Metadata/query/save/export flows | Changing end-to-end behavior |
| [architecture/ANALYSIS_STATE.md](architecture/ANALYSIS_STATE.md) | Canonical semantic state and command model | Workspace state, undo/redo, persistence |
| [architecture/DAX_COMPILER.md](architecture/DAX_COMPILER.md) | Validation, query generation, totals, sorting, suppression | DAX/query behavior |
| [architecture/API_CONTRACTS.md](architecture/API_CONTRACTS.md) | Endpoint and error contracts | API or client integration |
| [architecture/FRONTEND.md](architecture/FRONTEND.md) | React component/state/query lifecycle | Frontend work |
| [architecture/BACKEND.md](architecture/BACKEND.md) | ASP.NET services and ADOMD execution | Backend work |
| [architecture/SECURITY.md](architecture/SECURITY.md) | Identity, RLS/OLS, caches, exports, logging | Auth/security/query/cache work |
| [architecture/DEPLOYMENT.md](architecture/DEPLOYMENT.md) | Windows/IIS MVP topology and configuration | Deployment/operations |

## Conditional: UX

| Document | Contains | Read when |
|---|---|---|
| [ux/WORKSPACE.md](ux/WORKSPACE.md) | Screen regions, empty/loading/error behavior | Workspace shell |
| [ux/INTERACTIONS.md](ux/INTERACTIONS.md) | Explorer, shelves, filters, grid, menus | Interaction work |
| [ux/ACCESSIBILITY.md](ux/ACCESSIBILITY.md) | Keyboard, focus, ARIA, announcements | Any interactive UI change |
| [ux/SCREEN_REFERENCE.md](ux/SCREEN_REFERENCE.md) | Screenshot-to-requirement mapping | Visual or command parity work |

## Conditional: testing and operations

| Document | Contains | Read when |
|---|---|---|
| [testing/TEST_MATRIX.md](testing/TEST_MATRIX.md) | Acceptance-to-test mapping | Test planning |
| [testing/SECURITY_TESTS.md](testing/SECURITY_TESTS.md) | Required identity/cache/DAX negative tests | High-risk work |
| [operations/OBSERVABILITY.md](operations/OBSERVABILITY.md) | Trace, logs, metrics, query diagnostics | Telemetry/error work |
| [operations/RUNBOOK.md](operations/RUNBOOK.md) | Operational diagnosis and recovery | Production readiness or incidents |

## Tasks and decisions

| Document | Contains | Read when |
|---|---|---|
| [tasks/CURRENT.md](tasks/CURRENT.md) | Active task pointers | Working on an existing task |
| [tasks/BACKLOG.md](tasks/BACKLOG.md) | Prioritized future work | Selecting next task |
| [tasks/COMPLETED.md](tasks/COMPLETED.md) | Compact archive index | Looking for completed work |
| [DECISION_LOG.md](DECISION_LOG.md) | Short durable decisions | Historical rationale matters |
| [decisions/ADR_TEMPLATE.md](decisions/ADR_TEMPLATE.md) | Detailed decision template | Creating an ADR |

## Historical/reference: never default

| Document/path | Read only when |
|---|---|
| [CHANGELOG.md](CHANGELOG.md) | Preparing release notes or investigating when behavior changed |
| `tasks/archive/` | A specific completed task is relevant |
| [reference/README.md](reference/README.md) | The modular docs do not answer a specification question |
| `assets/reference/` | Implementing or verifying screen behavior |
